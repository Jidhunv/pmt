using DailyTracker.Api.Config;
using DailyTracker.Api.Data;
using DailyTracker.Api.Security;
using DailyTracker.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace DailyTracker.Api.Endpoints;

// Projects: deadline, team and responsibilities, stages with questionnaires, the timeline, and the project report.
public static class ProjectEndpoints
{
    public sealed record ProjectRequest(string? Name, string? Description, string? Deadline, Guid? ProductId, bool? ClearProduct, Guid? ClientId, decimal? PlannedHours = null);
    public sealed record MemberRequest(Guid? UserId, string? Role, string? Responsibility);
    public sealed record StageRequest(Guid? OwnerId, string? PlannedStart, string? PlannedEnd, string? Status);
    public sealed record AnswerRequest(string? Value);

    public static void MapProjectEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api/projects").RequireAuthorization();

        api.MapGet("/", ListProjects);
        api.MapPost("/", CreateProject);
        api.MapGet("/{id:guid}", GetProject);
        api.MapPatch("/{id:guid}", UpdateProject);
        api.MapPost("/{id:guid}/members", SetMember);
        api.MapDelete("/{id:guid}/members/{userId:guid}", RemoveMember);
        api.MapPost("/{id:guid}/customers", AddCustomer);
        api.MapDelete("/{id:guid}/customers/{userId:guid}", RemoveCustomer);
        api.MapGet("/{id:guid}/timeline", Timeline);
        api.MapGet("/{id:guid}/forecast", Forecast);     // when the project will finish, from real staff effort
        api.MapGet("/{id:guid}/report", Report);
        api.MapGet("/{id:guid}/hours", ProjectHoursHealth);        // planned against spent hours: healthy or bleeding
        api.MapPatch("/{id:guid}/hours", SetProjectHours);          // pre- and post-implementation hours

        app.MapPatch("/api/stages/{id:guid}", UpdateStage).RequireAuthorization();
        app.MapGet("/api/stages/{id:guid}/check", CheckStage).RequireAuthorization();
        app.MapPut("/api/stages/{id:guid}/answers/{key}", SaveAnswer).RequireAuthorization();
    }

    // ---------- Projects ----------

    private static async Task<IResult> ListProjects(HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, null);
        if (deny is not null) return deny;

        var projects = me!.Role == BuiltInRoles.Customer
            ? await db.Projects.Where(p => Common.VisibleProjectIds(db, me).Contains(p.Id)).OrderBy(p => p.Name).ToListAsync()
            : await db.Projects.OrderBy(p => p.Name).ToListAsync();
        if (!await Common.HasPermission(db, me, Perm.ViewTeam) && me.Role != BuiltInRoles.Customer)
            return Results.Json(new { error = "Your role does not allow this." }, statusCode: 403);

        var stages = await db.Stages.ToListAsync();
        var items = await db.Items.Where(i => i.ProjectId != null).ToListAsync();
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        // The team can filter work by client. A portal login is never told about other clients on its project.
        var links = me.Role == BuiltInRoles.Customer ? [] : await db.ClientProjects.ToListAsync();
        var clients = links.Count == 0 ? [] : await db.Clients.ToDictionaryAsync(c => c.Id, c => c.Name);

        // The tech stack is shown under each project for the team. A portal login is not given it.
        var techStacks = me.Role == BuiltInRoles.Customer
            ? new Dictionary<Guid, string>()
            : await db.ProjectDocuments.ToDictionaryAsync(d => d.ProjectId, d => d.TechStack);

        return Results.Ok(new
        {
            projects = projects.Select(p =>
            {
                var s = stages.Where(x => x.ProjectId == p.Id).ToList();
                var mine = items.Where(i => i.ProjectId == p.Id && i.Type == ItemTypes.Task).ToList();
                return new
                {
                    p.Id, p.Name, p.Description, p.Deadline,
                    techStack = techStacks.GetValueOrDefault(p.Id, ""),
                    productId = me.Role == BuiltInRoles.Customer ? null : p.ProductId,
                    clients = links.Where(l => l.ProjectId == p.Id && clients.ContainsKey(l.ClientId))
                        .Select(l => new { id = l.ClientId, name = clients[l.ClientId] }),
                    daysLeft = p.Deadline is { } d ? d.DayNumber - today.DayNumber : (int?)null,
                    stagesDone = s.Count(x => x.Status == StageStatus.Completed),
                    stagesTotal = s.Count,
                    tasksOpen = mine.Count(t => !ItemStatus.IsResolved(t.Status)),
                    tasksOverdue = mine.Count(t => !ItemStatus.IsResolved(t.Status) && t.DueDate is { } due && due < today),
                };
            }),
        });
    }

    private static async Task<IResult> CreateProject(ProjectRequest req, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.ManageProjects);
        if (deny is not null) return deny;

        var name = (req.Name ?? "").Trim();
        if (name.Length is 0 or > 160) return Results.BadRequest(new { error = "Project name is required (up to 160 characters)." });
        if (!Common.TryParseOptionalDate(req.Deadline, out var deadline))
            return Results.BadRequest(new { error = "Deadline must be yyyy-MM-dd." });
        // Every new project names the product it delivers. (Existing projects without one can still be edited.)
        if (req.ProductId is null)
            return Results.BadRequest(new { error = "Choose the product this project delivers." });
        if (!await db.Products.AnyAsync(x => x.Id == req.ProductId.Value))
            return Results.BadRequest(new { error = "That product is not on the product list." });
        // Onboarding: the project manager enters the hours the project is planned for.
        if (req.PlannedHours is not > 0 or > MaxProjectHours)
            return Results.BadRequest(new { error = $"Enter the hours this project is planned for (more than 0, up to {MaxProjectHours})." });

        var project = new Project
        {
            Id = Guid.NewGuid(),
            Name = name,
            Description = (req.Description ?? "").Trim(),
            Deadline = deadline,
            ProductId = req.ProductId,
            PlannedMinutes = (int)Math.Round(req.PlannedHours.Value * 60),
            CreatedAt = DateTimeOffset.UtcNow,
        };
        db.Projects.Add(project);

        // Starting a project names its client, so the client is known from the first day.
        if (req.ClientId is { } clientId && await db.Clients.AnyAsync(c => c.Id == clientId))
        {
            db.ClientProjects.Add(new ClientProject { ClientId = clientId, ProjectId = project.Id });
            await CommitteeEndpoints.CopyClientContacts(db, project.Id, clientId);
        }

        // Every project starts with the same eight stages, each with its procedure and questionnaire.
        for (var i = 0; i < StageTemplates.Stages.Length; i++)
        {
            db.Stages.Add(new ProjectStage
            {
                Id = Guid.NewGuid(), ProjectId = project.Id, Order = i + 1, Key = StageTemplates.Stages[i].Key,
                Status = StageStatus.NotStarted,
            });
        }

        Common.Audit(db, ctx, me!.Id, "project.created", "project", project.Id.ToString(), name);
        await db.SaveChangesAsync();
        return Results.Created((string?)null, new { project.Id, project.Name, project.Deadline });
    }

    // One project with its team, stages, sprints and customers.
    // Hours only, never money: anyone who can see the project sees whether it is healthy or bleeding.
    private static async Task<IResult> ProjectHoursHealth(Guid id, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, null);
        if (deny is not null) return deny;
        if (!await Common.CanSeeProject(db, me!, id)) return Results.NotFound();
        var health = await ProjectHours.ComputeAsync(db, id, DateTimeOffset.UtcNow);
        if (health is null) return Results.NotFound();
        return Results.Ok(new
        {
            plannedHours = health.PlannedHours,
            actualHours = health.ActualHours,
            percent = health.Percent,
            remainingHours = Math.Round(health.PlannedHours - health.ActualHours, 2),
            status = health.Bleeding ? "bleeding" : "healthy",
        });
    }

    public const int MaxProjectHours = 10000;
    public sealed record ProjectHoursRequest(decimal? PlannedHours);

    // The project manager sets the hours the project is planned for.
    private static async Task<IResult> SetProjectHours(Guid id, ProjectHoursRequest req, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.ManageProjects);
        if (deny is not null) return deny;
        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == id);
        if (project is null) return Results.NotFound();
        if (req.PlannedHours is not > 0 or > MaxProjectHours)
            return Results.BadRequest(new { error = $"Planned hours must be more than 0 and up to {MaxProjectHours}." });

        project.PlannedMinutes = (int)Math.Round(req.PlannedHours!.Value * 60);
        Common.Audit(db, ctx, me!.Id, "project.hours", "project", project.Id.ToString(), $"planned {req.PlannedHours:0.##} h");
        await db.SaveChangesAsync();
        return await ProjectHoursHealth(id, ctx, db);
    }

    private static async Task<IResult> GetProject(Guid id, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, null);
        if (deny is not null) return deny;
        if (!await Common.CanSeeProject(db, me!, id)) return Results.NotFound();

        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == id);
        if (project is null) return Results.NotFound();

        var stages = await db.Stages.Where(s => s.ProjectId == id).OrderBy(s => s.Order).ToListAsync();
        var members = await db.ProjectMembers.Where(m => m.ProjectId == id).ToListAsync();
        var customers = await db.ProjectCustomers.Where(c => c.ProjectId == id).ToListAsync();
        var people = await db.Users.Select(u => new { u.Id, u.Name, u.Role, u.IsActive }).ToListAsync();
        var sprints = await db.Sprints.Where(s => s.ProjectId == id).OrderBy(s => s.StartDate).ToListAsync();

        if (me!.Role == BuiltInRoles.Customer)
        {
            // Customers see stage names and dates only, not the team's internal assignments.
            return Results.Ok(new
            {
                project = new { project.Id, project.Name, project.Description, project.Deadline },
                stages = stages.Select(s => new
                {
                    s.Id, s.Order, s.Status, s.PlannedStart, s.PlannedEnd,
                    name = StageTemplates.FindStage(s.Key)?.Name,
                    nature = StageTemplates.FindStage(s.Key)?.Nature,
                }),
            });
        }

        // Client records linked to this project (the Clients page), with the period and short description.
        var clientLinks = await db.ClientProjects.Where(l => l.ProjectId == id).ToListAsync();
        var clientIds = clientLinks.Select(l => l.ClientId).ToList();
        var clientRecords = await db.Clients.Where(c => clientIds.Contains(c.Id)).ToListAsync();
        var stageIds = stages.Select(s => s.Id).ToList();
        var answers = await db.StageAnswers.Where(a => stageIds.Contains(a.StageId)).ToListAsync();

        var techStack = await db.ProjectDocuments.Where(d => d.ProjectId == id).Select(d => d.TechStack).FirstOrDefaultAsync() ?? "";

        return Results.Ok(new
        {
            project,
            techStack, // shown under the project name, on the project page
            members = members.Select(m => new
            {
                m.UserId, m.Role, m.Responsibility,
                name = people.FirstOrDefault(p => p.Id == m.UserId)?.Name ?? "Former member",
            }),
            clients = clientLinks.Select(l =>
            {
                var c = clientRecords.FirstOrDefault(x => x.Id == l.ClientId);
                return new
                {
                    clientId = l.ClientId,
                    name = c?.Name ?? "Former client",
                    mainContact = c?.MainContact ?? "",
                    l.StartDate,
                    l.EndDate,
                    l.ShortDescription,
                };
            }),
            customers = customers.Select(c => new
            {
                c.UserId,
                name = people.FirstOrDefault(p => p.Id == c.UserId)?.Name ?? "Former client",
            }),
            sprints,
            stages = stages.Select(s => new
            {
                s.Id, s.Order, s.Key, s.Status, s.PlannedStart, s.PlannedEnd, s.OwnerId,
                s.StartedAt, s.CompletedAt,
                answers = answers.Where(a => a.StageId == s.Id).ToDictionary(a => a.QuestionKey, a => a.Value),
                name = StageTemplates.FindStage(s.Key)?.Name,
                procedure = StageTemplates.FindStage(s.Key)?.Procedure,
                requiresAcceptance = StageTemplates.FindStage(s.Key)?.RequiresAcceptance ?? false,
                prerequisites = StagePrerequisites.For(s.Key).Select(p => new { p.Key, p.Label, p.Kind, p.Guidance }),
            }),
            people = people.Where(p => p.IsActive && p.Role != BuiltInRoles.Customer).Select(p => new { p.Id, p.Name }),
        });
    }

    private static async Task<IResult> UpdateProject(Guid id, ProjectRequest req, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.ManageProjects);
        if (deny is not null) return deny;

        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == id);
        if (project is null) return Results.NotFound();

        if (req.Name is not null)
        {
            var name = req.Name.Trim();
            if (name.Length is 0 or > 160) return Results.BadRequest(new { error = "Invalid project name." });
            project.Name = name;
        }
        if (req.Description is not null) project.Description = req.Description.Trim();
        if (req.ClearProduct == true) project.ProductId = null;
        if (req.ProductId is { } productId && productId != project.ProductId)
        {
            if (!await db.Products.AnyAsync(x => x.Id == productId)) return Results.BadRequest(new { error = "That product is not on the product list." });
            project.ProductId = productId;
        }
        if (req.Deadline is not null)
        {
            if (!Common.TryParseOptionalDate(req.Deadline, out var deadline)) return Results.BadRequest(new { error = "Deadline must be yyyy-MM-dd." });
            project.Deadline = deadline;
        }

        Common.Audit(db, ctx, me!.Id, "project.updated", "project", id.ToString(), $"deadline {req.Deadline}");
        await db.SaveChangesAsync();
        return Results.Ok(new { project.Id, project.Name, project.Deadline });
    }

    // ---------- Team, roles and responsibilities ----------

    private static async Task<IResult> SetMember(Guid id, MemberRequest req, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.ManageProjects);
        if (deny is not null) return deny;

        if (req.UserId is not { } userId || !await db.Users.AnyAsync(u => u.Id == userId && u.IsActive && u.Role != BuiltInRoles.Customer))
            return Results.BadRequest(new { error = "Choose an active team member." });
        if (!await db.Projects.AnyAsync(p => p.Id == id)) return Results.NotFound();
        var role = ProjectRoles.All.Contains(req.Role) ? req.Role! : ProjectRoles.Developer;
        var responsibility = (req.Responsibility ?? "").Trim();
        if (responsibility.Length > 1000) return Results.BadRequest(new { error = "Responsibility is too long." });

        var member = await db.ProjectMembers.FirstOrDefaultAsync(m => m.ProjectId == id && m.UserId == userId);
        if (member is null)
        {
            member = new ProjectMember { ProjectId = id, UserId = userId, AddedAt = DateTimeOffset.UtcNow };
            db.ProjectMembers.Add(member);
        }
        member.Role = role;
        member.Responsibility = responsibility;

        Common.Audit(db, ctx, me!.Id, "project.member", "project", id.ToString(), $"{userId} as {role}");
        await db.SaveChangesAsync();
        return Results.Ok(new { ok = true });
    }

    private static async Task<IResult> RemoveMember(Guid id, Guid userId, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.ManageProjects);
        if (deny is not null) return deny;
        var member = await db.ProjectMembers.FirstOrDefaultAsync(m => m.ProjectId == id && m.UserId == userId);
        if (member is not null)
        {
            db.ProjectMembers.Remove(member);
            Common.Audit(db, ctx, me!.Id, "project.member.removed", "project", id.ToString(), userId.ToString());
            await db.SaveChangesAsync();
        }
        return Results.Ok(new { ok = true });
    }

    private static async Task<IResult> AddCustomer(Guid id, MemberRequest req, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.ManageProjects);
        if (deny is not null) return deny;
        if (req.UserId is not { } userId || !await db.Users.AnyAsync(u => u.Id == userId && u.Role == BuiltInRoles.Customer))
            return Results.BadRequest(new { error = "Choose a user with the Client role." });
        if (!await db.ProjectCustomers.AnyAsync(c => c.ProjectId == id && c.UserId == userId))
        {
            db.ProjectCustomers.Add(new ProjectCustomer { ProjectId = id, UserId = userId });
            Common.Audit(db, ctx, me!.Id, "project.customer.added", "project", id.ToString(), userId.ToString());
            await db.SaveChangesAsync();
        }
        return Results.Ok(new { ok = true });
    }

    private static async Task<IResult> RemoveCustomer(Guid id, Guid userId, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.ManageProjects);
        if (deny is not null) return deny;
        var link = await db.ProjectCustomers.FirstOrDefaultAsync(c => c.ProjectId == id && c.UserId == userId);
        if (link is not null)
        {
            db.ProjectCustomers.Remove(link);
            Common.Audit(db, ctx, me!.Id, "project.customer.removed", "project", id.ToString(), userId.ToString());
            await db.SaveChangesAsync();
        }
        return Results.Ok(new { ok = true });
    }

    // ---------- Stages: procedure and questionnaire ----------

    private static async Task<IResult> UpdateStage(Guid id, StageRequest req, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.ManageProjects);
        if (deny is not null) return deny;

        var stage = await db.Stages.FirstOrDefaultAsync(s => s.Id == id);
        if (stage is null) return Results.NotFound();
        var now = DateTimeOffset.UtcNow;

        if (req.OwnerId is { } owner)
        {
            if (!await db.Users.AnyAsync(u => u.Id == owner && u.IsActive && u.Role != BuiltInRoles.Customer))
                return Results.BadRequest(new { error = "The stage owner must be an active team member." });
            stage.OwnerId = owner;
        }
        if (req.PlannedStart is not null)
        {
            if (!Common.TryParseOptionalDate(req.PlannedStart, out var s)) return Results.BadRequest(new { error = "Start must be yyyy-MM-dd." });
            stage.PlannedStart = s;
        }
        if (req.PlannedEnd is not null)
        {
            if (!Common.TryParseOptionalDate(req.PlannedEnd, out var e)) return Results.BadRequest(new { error = "End must be yyyy-MM-dd." });
            stage.PlannedEnd = e;
        }

        if (req.Status is not null && req.Status != stage.Status)
        {
            if (!StageStatus.All.Contains(req.Status)) return Results.BadRequest(new { error = "Unknown status." });

            // A stage cannot start until the one before it is complete, so no step is skipped.
            if (req.Status == StageStatus.InProgress && !await PreviousComplete(db, stage))
                return Results.BadRequest(new { error = "Complete the previous stage before starting this one." });
            if (req.Status == StageStatus.InProgress && await TechStackMissing(db, stage))
                return Results.BadRequest(new { error = TechStackMessage });

            if (req.Status == StageStatus.Completed)
            {
                if (!await Common.HasPermission(db, me!, Perm.CompleteStages))
                    return Results.Json(new { error = "Your role cannot complete stages." }, statusCode: 403);
                var missing = await MissingFor(db, stage);
                if (missing.Count > 0) return Results.BadRequest(new { error = "This stage cannot be completed yet.", missing });
                stage.CompletedAt = now;
            }
            if (req.Status == StageStatus.InProgress) stage.StartedAt ??= now;
            if (req.Status == StageStatus.NotStarted) { stage.StartedAt = null; stage.CompletedAt = null; }
            if (req.Status != StageStatus.Completed) stage.CompletedAt = null;
            stage.Status = req.Status;
            Common.Audit(db, ctx, me!.Id, "stage.status", "stage", id.ToString(), req.Status);
        }

        await db.SaveChangesAsync();
        return Results.Ok(new { ok = true });
    }

    // What still stands between this stage and "completed". Shown to the team before they try.
    private static async Task<IResult> CheckStage(Guid id, HttpContext ctx, AppDbContext db)
    {
        var (_, deny) = await Common.Require(ctx, db, Perm.ViewTeam);
        if (deny is not null) return deny;
        var stage = await db.Stages.FirstOrDefaultAsync(s => s.Id == id);
        if (stage is null) return Results.NotFound();
        var missing = await MissingFor(db, stage);
        return Results.Ok(new { ready = missing.Count == 0, missing });
    }

    // True if this is the first stage, or the stage before it is complete.
    private static async Task<bool> PreviousComplete(AppDbContext db, ProjectStage stage)
    {
        if (stage.Order <= 1) return true;
        var previous = await db.Stages.FirstOrDefaultAsync(s => s.ProjectId == stage.ProjectId && s.Order == stage.Order - 1);
        return previous is null || previous.Status == StageStatus.Completed;
    }

    private static async Task<List<string>> MissingFor(AppDbContext db, ProjectStage stage)
    {
        var def = StageTemplates.FindStage(stage.Key);
        if (def is null) return ["Unknown stage"];
        var answers = await db.StageAnswers.Where(a => a.StageId == stage.Id)
            .ToDictionaryAsync(a => a.QuestionKey, a => a.Value);
        var openSevere = await db.Items.CountAsync(i => i.StageId == stage.Id && i.Type == ItemTypes.Bug
            && (i.Severity == "critical" || i.Severity == "high")
            && i.Status != ItemStatus.Fixed && i.Status != ItemStatus.Done);
        var missing = StageRules.Missing(def, answers, openSevere, StagePrerequisites.For(stage.Key)).ToList();
        if (await TechStackMissing(db, stage)) missing.Insert(0, TechStackMessage);
        return missing;
    }

    private const string TechStackMessage = "Record the tech stack for this project on the project page before development starts.";

    // Development cannot start until the tech stack the project will be built on is written down.
    private static async Task<bool> TechStackMissing(AppDbContext db, ProjectStage stage)
    {
        if (stage.Key != "development") return false;
        var techStack = await db.ProjectDocuments.Where(d => d.ProjectId == stage.ProjectId).Select(d => d.TechStack).FirstOrDefaultAsync();
        return string.IsNullOrWhiteSpace(techStack);
    }

    private static async Task<IResult> SaveAnswer(Guid id, string key, AnswerRequest req, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.AnswerStages);
        if (deny is not null) return deny;

        var stage = await db.Stages.FirstOrDefaultAsync(s => s.Id == id);
        if (stage is null) return Results.NotFound();
        var question = StageTemplates.FindQuestion(key);
        var prerequisite = StagePrerequisites.Find(stage.Key, key);
        if (question is null && prerequisite is not null)
            question = new QuestionDef(key, prerequisite.Label, prerequisite.Guidance, "text", null, true);
        if (question is null) return Results.NotFound();

        var value = (req.Value ?? "").Trim();
        if (value.Length > 0 && !StageRules.ValidAnswer(question, value))
            return Results.BadRequest(new { error = $"'{value}' is not a valid answer for this question." });

        var answer = await db.StageAnswers.FirstOrDefaultAsync(a => a.StageId == id && a.QuestionKey == key);
        var now = DateTimeOffset.UtcNow;
        if (answer is null)
        {
            answer = new StageAnswer { Id = Guid.NewGuid(), StageId = id, QuestionKey = key };
            db.StageAnswers.Add(answer);
        }
        answer.Value = value;
        answer.AnsweredBy = me!.Id;
        answer.AnsweredAt = now;

        // Answering a question starts the stage if it has not started yet, but only once the stage before it is complete.
        if (stage.Status == StageStatus.NotStarted && await PreviousComplete(db, stage) && !await TechStackMissing(db, stage))
        {
            stage.Status = StageStatus.InProgress;
            stage.StartedAt = now;
        }

        Common.Audit(db, ctx, me.Id, "stage.answer", "stage", id.ToString(), key);
        await db.SaveChangesAsync();
        return Results.Ok(new { key, value, answeredAt = now });
    }

    // ---------- Timeline ----------

    // Stages with their planned dates, tasks with their dates and people, sprints, and the deadline.
    private static async Task<IResult> Timeline(Guid id, HttpContext ctx, AppDbContext db, AttendanceRules rules)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.ViewTeam);
        if (deny is not null) return deny;

        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == id);
        if (project is null) return Results.NotFound();

        var stages = await db.Stages.Where(s => s.ProjectId == id).OrderBy(s => s.Order).ToListAsync();
        var tasks = await db.Items.Where(i => i.ProjectId == id && i.Type == ItemTypes.Task).OrderBy(i => i.StartDate).ToListAsync();
        var sprints = await db.Sprints.Where(s => s.ProjectId == id).OrderBy(s => s.StartDate).ToListAsync();

        return Results.Ok(new
        {
            project = new { project.Id, project.Name, project.Deadline },
            today = Common.Today(rules).ToString("yyyy-MM-dd"),
            stages = stages.Select(s => new
            {
                s.Id, s.Status,
                name = StageTemplates.FindStage(s.Key)?.Name,
                start = s.PlannedStart?.ToString("yyyy-MM-dd") ?? s.StartedAt?.ToString("yyyy-MM-dd"),
                end = s.PlannedEnd?.ToString("yyyy-MM-dd") ?? s.CompletedAt?.ToString("yyyy-MM-dd"),
            }),
            sprints = sprints.Select(s => new { s.Id, s.Name, start = s.StartDate.ToString("yyyy-MM-dd"), end = s.EndDate.ToString("yyyy-MM-dd"), s.Status }),
            tasks = await WorkEndpoints.Views(db, tasks),
        });
    }

    // ---------- Forecast: when the project will finish, from how long finished work of each type has taken ----------

    private static readonly string[] ForecastFinished = [ItemStatus.Fixed, ItemStatus.Done];

    private static async Task<IResult> Forecast(Guid id, HttpContext ctx, AppDbContext db, AttendanceRules rules)
    {
        var (_, deny) = await Common.Require(ctx, db, Perm.ViewTeam);
        if (deny is not null) return deny;

        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == id);
        if (project is null) return Results.NotFound();

        // Work still to do in this project. Titles are encrypted, so only the type and status are read here.
        var open = await db.Items.Where(i => i.ProjectId == id && !ForecastFinished.Contains(i.Status)
            && ProjectForecast.BuildTypes.Contains(i.Type)).Select(i => i.Type).ToListAsync();

        // Finished work from the last year, in every project, measured from start to finish.
        var cutoff = DateTimeOffset.UtcNow.AddDays(-ProjectForecast.HistoryDays);
        var done = await db.Items.Where(i => ForecastFinished.Contains(i.Status) && ProjectForecast.BuildTypes.Contains(i.Type))
            .Select(i => new { i.Id, i.Type }).ToListAsync();
        var doneIds = done.Select(d => d.Id).ToHashSet();
        var steps = await db.WorkflowEvents.Where(e => e.At >= cutoff
            && (e.Kind == WorkflowKinds.Started || e.Kind == WorkflowKinds.Finished)).Select(e => new { e.ItemId, e.Kind, e.At }).ToListAsync();

        var samples = new List<ProjectForecast.Sample>();
        foreach (var item in done.Where(d => doneIds.Contains(d.Id)))
        {
            var mine = steps.Where(s => s.ItemId == item.Id).ToList();
            var started = mine.Where(s => s.Kind == WorkflowKinds.Started).Select(s => (DateTimeOffset?)s.At).Min();
            var finished = mine.Where(s => s.Kind == WorkflowKinds.Finished && (started is null || s.At >= started)).Select(s => (DateTimeOffset?)s.At).Min();
            if (ProjectForecast.Duration(started, finished) is { } days) samples.Add(new ProjectForecast.Sample(item.Type, days));
        }

        var team = await db.ProjectMembers.CountAsync(m => m.ProjectId == id && (m.Role == ProjectRoles.Developer || m.Role == ProjectRoles.Lead));
        var today = Common.Today(rules);
        var result = ProjectForecast.Build(open, samples, team, today, project.Deadline);

        return Results.Ok(new
        {
            project = new { project.Id, project.Name, project.Deadline },
            today = today.ToString("yyyy-MM-dd"),
            status = result.Status,
            slackDays = result.SlackDays,
            finish = result.Status == "nothing-to-forecast" ? null : result.Finish.ToString("yyyy-MM-dd"),
            remainingDays = Math.Round(result.RemainingDays, 1),
            team = result.Team,
            workingDaysNeeded = result.WorkingDaysNeeded,
            historyItems = samples.Count,
            byType = result.ByType.Select(r => new { r.Type, r.Open, typicalDays = Math.Round(r.TypicalDays, 1), basedOn = r.BasedOn }),
        });
    }

    // ---------- Project report: every task and bug, with its timestamped steps and how long each took ----------

    private static async Task<IResult> Report(Guid id, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.ReportTeam);
        if (deny is not null) return deny;

        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == id);
        if (project is null) return Results.NotFound();

        var items = await db.Items.Where(i => i.ProjectId == id && i.Type != ItemTypes.Feature).OrderBy(i => i.CreatedAt).ToListAsync();
        var events = await db.WorkflowEvents.Where(e => e.ProjectId == id).ToListAsync();
        var views = await WorkEndpoints.Views(db, items);

        var rows = views.Select(v =>
        {
            var phases = Calc.Phases(events.Where(e => e.ItemId == v.Id).ToList());
            var first = phases.FirstOrDefault()?.At;
            var last = phases.LastOrDefault()?.At;
            return new
            {
                item = v,
                timeline = phases,
                reworks = phases.Count(p => p.Kind == WorkflowKinds.Reworked),
                testingRounds = phases.Count(p => p.Kind == WorkflowKinds.GivenForTesting),
                clientConfirmed = phases.Any(p => p.Kind == WorkflowKinds.ClientConfirmed),
                clientFeedback = phases.Where(p => p.Kind == WorkflowKinds.ClientFeedback).Select(p => new { p.At, p.Note }),
                totalMinutes = first is { } f && last is { } l ? Math.Round((l - f).TotalMinutes, 0) : (double?)null,
            };
        }).ToList();

        return Results.Ok(new
        {
            project = new { project.Id, project.Name, project.Deadline },
            tasks = rows.Where(r => r.item.Type == ItemTypes.Task),
            bugs = rows.Where(r => r.item.Type == ItemTypes.Bug),
        });
    }
}

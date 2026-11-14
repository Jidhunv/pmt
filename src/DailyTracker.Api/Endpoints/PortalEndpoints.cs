using DailyTracker.Api.Config;
using DailyTracker.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace DailyTracker.Api.Endpoints;

// The customer's view. Customers see only the projects they were given, and never internal notes or team assignments.
public static class PortalEndpoints
{
    public sealed record IssueRequest(string? Text, string? Severity, Guid? StageId);
    public sealed record AcceptanceRequest(string? Decision, string? SignedBy, string? Comment);
    public sealed record FeedbackRequest(string? Note, bool? Confirm);

    public static void MapPortalEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api/portal").RequireAuthorization();

        api.MapGet("/projects", Projects);
        api.MapGet("/projects/{id:guid}", ProjectView);
        api.MapPost("/projects/{id:guid}/issues", RaiseIssue);
        api.MapPost("/stages/{id:guid}/acceptance", Accept);
        api.MapPost("/items/{id:guid}/feedback", Feedback);
    }

    private static async Task<AppUser?> Customer(HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.UsePortal);
        return deny is null ? me : null;
    }

    private static async Task<IResult> Projects(HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.UsePortal);
        if (deny is not null) return deny;

        var projects = await db.Projects
            .Where(p => Common.VisibleProjectIds(db, me!).Contains(p.Id))
            .OrderBy(p => p.Name).ToListAsync();
        var stages = await db.Stages.ToListAsync();
        var issues = await db.Items.Where(i => i.Type == ItemTypes.Bug && (i.Source == "customer" || i.Source == "client")).ToListAsync();

        return Results.Ok(new
        {
            projects = projects.Select(p => new
            {
                p.Id, p.Name, p.Description, p.Deadline,
                stagesDone = stages.Count(s => s.ProjectId == p.Id && s.Status == StageStatus.Completed),
                stagesTotal = stages.Count(s => s.ProjectId == p.Id),
                issuesOpen = issues.Count(i => i.ProjectId == p.Id && !ItemStatus.IsResolved(i.Status)),
            }),
        });
    }

    // One project: its stages in plain language, the acceptance decision for each, and the issues and their progress.
    private static async Task<IResult> ProjectView(Guid id, HttpContext ctx, AppDbContext db)
    {
        var me = await Customer(ctx, db);
        if (me is null || !await Common.CanSeeProject(db, me, id)) return Results.NotFound();

        var project = await db.Projects.FirstAsync(p => p.Id == id);
        var stages = await db.Stages.Where(s => s.ProjectId == id).OrderBy(s => s.Order).ToListAsync();
        var acceptance = await db.StageAnswers
            .Where(a => a.QuestionKey == "acceptance" && stages.Select(s => s.Id).Contains(a.StageId))
            .ToDictionaryAsync(a => a.StageId, a => a.Value);
        var issues = await db.Items.Where(i => i.ProjectId == id && i.Type == ItemTypes.Bug).OrderBy(i => i.CreatedAt).ToListAsync();
        var events = await db.WorkflowEvents.Where(e => e.ProjectId == id).ToListAsync();

        return Results.Ok(new
        {
            project = new { project.Id, project.Name, project.Description, project.Deadline },
            stages = stages.Select(s =>
            {
                var def = StageTemplates.FindStage(s.Key);
                return new
                {
                    s.Id, s.Order, s.Status, s.PlannedStart, s.PlannedEnd,
                    name = def?.Name,
                    nature = def?.Nature,
                    needsYourAcceptance = def?.RequiresAcceptance ?? false,
                    acceptance = acceptance.GetValueOrDefault(s.Id, "pending"),
                };
            }),
            issues = issues.Select(i => new
            {
                i.Id, i.Title, i.Status, i.Severity, i.CreatedAt, i.FixedAt,
                mine = i.ReportedBy == me.Id,
                // Only the customer's own descriptions are shown. Team descriptions stay internal.
                description = i.ReportedBy == me.Id ? i.Description : null,
                steps = events.Where(e => e.ItemId == i.Id && e.Kind != WorkflowKinds.Assigned)
                    .OrderBy(e => e.At)
                    .Select(e => new { e.Kind, label = WorkflowKinds.Labels.GetValueOrDefault(e.Kind, e.Kind), e.At })
                    .ToList(),
            }),
        });
    }

    // An issue from the customer becomes a bug on the project. The text can be typed or spoken in the browser.
    private static async Task<IResult> RaiseIssue(Guid id, IssueRequest req, HttpContext ctx, AppDbContext db)
    {
        var me = await Customer(ctx, db);
        if (me is null || !await Common.CanSeeProject(db, me, id)) return Results.NotFound();

        var text = (req.Text ?? "").Trim();
        if (text.Length is 0) return Results.BadRequest(new { error = "Describe the issue, by typing or by speaking." });
        if (text.Length > Common.MaxDescription) return Results.BadRequest(new { error = "The description is too long." });
        if (req.StageId is { } sid && !await db.Stages.AnyAsync(s => s.Id == sid && s.ProjectId == id))
            return Results.BadRequest(new { error = "That stage is not on this project." });

        var now = DateTimeOffset.UtcNow;
        var issue = new WorkItem
        {
            Id = Guid.NewGuid(),
            Type = ItemTypes.Bug,
            Title = text.Length > 80 ? text[..80] + "…" : text,
            Description = text,
            ProjectId = id,
            StageId = req.StageId,
            Severity = Severities.All.Contains(req.Severity) ? req.Severity : "medium",
            Status = ItemStatus.Open,
            Source = "customer",
            ReportedBy = me.Id,
            CreatedBy = me.Id,
            CreatedAt = now,
            UpdatedAt = now,
        };
        db.Items.Add(issue);
        db.WorkflowEvents.Add(new WorkflowEvent { ItemId = issue.Id, ProjectId = id, Kind = WorkflowKinds.Assigned, At = now, ActorId = me.Id, Note = "Raised by the client" });
        Common.Audit(db, ctx, me.Id, "portal.issue", "item", issue.Id.ToString(), $"project {id}");
        await db.SaveChangesAsync();
        return Results.Created((string?)null, new { issue.Id });
    }

    // The customer accepts or rejects a stage. The name of the person who signed is required.
    private static async Task<IResult> Accept(Guid id, AcceptanceRequest req, HttpContext ctx, AppDbContext db)
    {
        var me = await Customer(ctx, db);
        if (me is null) return Results.NotFound();
        var stage = await db.Stages.FirstOrDefaultAsync(s => s.Id == id);
        if (stage is null || !await Common.CanSeeProject(db, me, stage.ProjectId)) return Results.NotFound();

        if (req.Decision is not ("accepted" or "rejected")) return Results.BadRequest(new { error = "Choose accepted or rejected." });
        var signedBy = (req.SignedBy ?? "").Trim();
        if (signedBy.Length is 0 or > 120) return Results.BadRequest(new { error = "Type the name of the person who is signing." });

        var now = DateTimeOffset.UtcNow;
        await SetAnswer(db, stage.Id, "acceptance", req.Decision!, me.Id, now);
        await SetAnswer(db, stage.Id, "acceptance_name", $"{signedBy} ({now:yyyy-MM-dd HH:mm} UTC)", me.Id, now);
        if (!string.IsNullOrWhiteSpace(req.Comment))
            await SetAnswer(db, stage.Id, "acceptance_comment", req.Comment.Trim(), me.Id, now);

        if (stage.Status == StageStatus.NotStarted) { stage.Status = StageStatus.InProgress; stage.StartedAt = now; }
        Common.Audit(db, ctx, me.Id, "portal.acceptance", "stage", id.ToString(), req.Decision!);
        await db.SaveChangesAsync();
        return Results.Ok(new { ok = true });
    }

    private static async Task SetAnswer(AppDbContext db, Guid stageId, string key, string value, Guid by, DateTimeOffset at)
    {
        var answer = await db.StageAnswers.FirstOrDefaultAsync(a => a.StageId == stageId && a.QuestionKey == key);
        if (answer is null)
        {
            answer = new StageAnswer { Id = Guid.NewGuid(), StageId = stageId, QuestionKey = key };
            db.StageAnswers.Add(answer);
        }
        answer.Value = value;
        answer.AnsweredBy = by;
        answer.AnsweredAt = at;
    }

    // The customer's own feedback on a piece of work. Ticking "confirm" records client confirmation as well.
    private static async Task<IResult> Feedback(Guid id, FeedbackRequest req, HttpContext ctx, AppDbContext db)
    {
        var me = await Customer(ctx, db);
        if (me is null) return Results.NotFound();
        var item = await db.Items.FirstOrDefaultAsync(i => i.Id == id);
        if (item?.ProjectId is not { } projectId || !await Common.CanSeeProject(db, me, projectId)) return Results.NotFound();

        var now = DateTimeOffset.UtcNow;
        var note = (req.Note ?? "").Trim();
        if (note.Length > Common.MaxText) return Results.BadRequest(new { error = "The feedback is too long." });
        if (note.Length > 0)
            db.WorkflowEvents.Add(new WorkflowEvent { ItemId = id, ProjectId = projectId, Kind = WorkflowKinds.ClientFeedback, At = now, ActorId = me.Id, Note = note });
        if (req.Confirm == true)
        {
            db.WorkflowEvents.Add(new WorkflowEvent { ItemId = id, ProjectId = projectId, Kind = WorkflowKinds.ClientConfirmed, At = now, ActorId = me.Id, Note = "Confirmed by the client" });
            item.Status = ItemStatus.Done;
            item.FixedAt ??= now;
            item.UpdatedAt = now;
            await TimerEndpoints.StopRunning(db, id, now, "Accepted by the client");
        }
        if (note.Length is 0 && req.Confirm != true) return Results.BadRequest(new { error = "Write your feedback, or confirm the work." });

        Common.Audit(db, ctx, me.Id, "portal.feedback", "item", id.ToString(), req.Confirm == true ? "confirmed" : "feedback");
        await db.SaveChangesAsync();
        return Results.Ok(new { ok = true });
    }
}

using DailyTracker.Api.Config;
using DailyTracker.Api.Data;
using DailyTracker.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace DailyTracker.Api.Endpoints;

// Features, bugs and tasks: their assignees, their timestamped steps, follow-ups, and sprints with backlog.
public static class WorkEndpoints
{
    public sealed record ItemRequest(
        string? Type, string? Title, string? Description, Guid? ProjectId, Guid? ParentId, string? Severity,
        Guid? StageId, Guid[]? AssigneeIds, Guid? SprintId, int? StoryPoints, string? StartDate, string? DueDate,
        bool? RequestedByClient,
        string? Reason, string? FixNeeded, string? BusinessCase, string? AcceptanceCriteria,
        string? StepsToReproduce, string? ExpectedResult, string? ActualResult, string? Environment, string? Priority,
        int? EstimateMinutes = null, bool? IsAdditional = null, Guid? BuildsOnId = null);

    public sealed record ItemUpdateRequest(
        string? Title, string? Description, string? Status, string? Severity,
        Guid? SprintId, bool? ClearSprint, int? StoryPoints, string? StartDate, string? DueDate, Guid[]? AssigneeIds,
        string? Reason, string? FixNeeded, string? BusinessCase, string? AcceptanceCriteria,
        string? StepsToReproduce, string? ExpectedResult, string? ActualResult, string? Environment, string? Priority,
        int? EstimateMinutes = null, string? ChangeReason = null);

    public sealed record StepRequest(string? Kind, string? Note, string? At);
    public sealed record FollowUpRequest(string? Note, string? NextDate);
    public sealed record SprintRequest(Guid? ProjectId, string? Name, string? Goal, string? StartDate, string? EndDate);
    public sealed record SprintUpdateRequest(string? Status, string? Goal, string? Name);
    public sealed record RetroRequest(string? WentWell, string? NotWorked, string? Actions);

    public sealed record AssigneeView(Guid UserId, string Name, Guid AssignedBy, string AssignedByName, DateTimeOffset AssignedAt);

    public sealed record ItemView(
        Guid Id, string Type, string Title, string Description, Guid? ProjectId, Guid? ParentId, Guid? StageId,
        Guid? SprintId, string Status, string? Severity, int? StoryPoints, string? StartDate, string? DueDate,
        Guid CreatedBy, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, DateTimeOffset? FixedAt,
        string Source, Guid? ReportedBy, IReadOnlyList<AssigneeView> Assignees,
        string Reason, string FixNeeded, string BusinessCase, string AcceptanceCriteria,
        string StepsToReproduce, string ExpectedResult, string ActualResult, string Environment, string? Priority,
        int? EstimateMinutes, long SpentSeconds, int Running, int Round, bool IsAdditional, Guid? BuildsOnId,
        DateTimeOffset? OnHoldSince, string HoldReason, int Attachments);

    public static void MapWorkEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api").RequireAuthorization();

        api.MapGet("/items", ListItems);
        api.MapGet("/items/{id:guid}", GetItem);
        api.MapPost("/items", CreateItem);
        api.MapGet("/items/search", Search);
        api.MapGet("/items/{id:guid}/activity", Activity);
        api.MapPatch("/items/{id:guid}", UpdateItem);
        api.MapPost("/items/{id:guid}/steps", AddStep);
        api.MapPost("/items/{id:guid}/follow-ups", AddFollowUp);

        api.MapGet("/sprints", ListSprints);
        api.MapPost("/sprints", CreateSprint);
        api.MapPatch("/sprints/{id:guid}", UpdateSprint);
        api.MapGet("/sprints/{id:guid}/burndown", Burndown);
        api.MapGet("/sprints/{id:guid}/retro", GetRetro);
        api.MapPost("/sprints/{id:guid}/retro", SaveRetro);
        api.MapGet("/backlog", Backlog);
    }

    // ---------- Shared helpers ----------

    public static async Task<List<ItemView>> Views(AppDbContext db, IReadOnlyList<WorkItem> items)
    {
        var ids = items.Select(i => i.Id).ToList();
        var assignees = await db.ItemAssignees.Where(a => ids.Contains(a.ItemId)).ToListAsync();
        var names = await db.Users.ToDictionaryAsync(u => u.Id, u => u.Name);
        var now = DateTimeOffset.UtcNow;
        var timers = (await db.WorkTimers.AsNoTracking().Where(t => ids.Contains(t.ItemId)).ToListAsync()).ToLookup(t => t.ItemId);
        var reworks = await db.WorkflowEvents.Where(e => ids.Contains(e.ItemId) && e.Kind == WorkflowKinds.Reworked)
            .GroupBy(e => e.ItemId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count);
        var files = await db.Attachments.Where(a => ids.Contains(a.ItemId))
            .GroupBy(a => a.ItemId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count);
        return items.Select(i => new ItemView(
            i.Id, i.Type, i.Title, i.Description, i.ProjectId, i.ParentId, i.StageId, i.SprintId, i.Status, i.Severity,
            i.StoryPoints, i.StartDate?.ToString("yyyy-MM-dd"), i.DueDate?.ToString("yyyy-MM-dd"),
            i.CreatedBy, i.CreatedAt, i.UpdatedAt, i.FixedAt, i.Source, i.ReportedBy,
            assignees.Where(a => a.ItemId == i.Id)
                .OrderBy(a => names.GetValueOrDefault(a.UserId, "")).Select(a => new AssigneeView(
                    a.UserId, names.GetValueOrDefault(a.UserId, "Former member"),
                    a.AssignedBy, names.GetValueOrDefault(a.AssignedBy, "Former member"), a.AssignedAt))
                .ToList(),
            i.Reason, i.FixNeeded, i.BusinessCase, i.AcceptanceCriteria,
            i.StepsToReproduce, i.ExpectedResult, i.ActualResult, i.Environment, i.Priority,
            i.EstimateMinutes, WorkTime.Seconds(timers[i.Id], now), timers[i.Id].Count(t => t.StoppedAt == null),
            1 + reworks.GetValueOrDefault(i.Id), i.IsAdditional, i.BuildsOnId,
            i.OnHoldSince, i.HoldReason, files.GetValueOrDefault(i.Id)))
            .ToList();
    }

    internal static void Record(AppDbContext db, WorkItem item, string kind, Guid? actor, DateTimeOffset at, string note = "")
    {
        db.WorkflowEvents.Add(new WorkflowEvent
        {
            ItemId = item.Id,
            ProjectId = item.ProjectId,
            Kind = kind,
            At = at,
            ActorId = actor,
            Note = note.Length > 2000 ? note[..2000] : note,
        });
    }

    // Each lifecycle step moves the item's status, so the board and the timeline never disagree.
    internal static void ApplyStep(WorkItem item, string kind, DateTimeOffset at)
    {
        switch (kind)
        {
            case WorkflowKinds.Started:
                item.Status = ItemStatus.InProgress;
                item.FixedAt = null;
                break;
            case WorkflowKinds.Reworked:
                item.Status = ItemStatus.InProgress;
                item.FixedAt = null;
                break;
            case WorkflowKinds.Finished:
                item.Status = ItemStatus.Fixed;
                item.FixedAt = at;
                break;
            case WorkflowKinds.MovedToProduction:
                item.Status = ItemStatus.Done;
                item.FixedAt ??= at;
                break;
            case WorkflowKinds.ClientConfirmed:
                item.Status = ItemStatus.Done;
                item.FixedAt ??= at;
                break;
        }
        if (kind is not (WorkflowKinds.GivenForTesting or WorkflowKinds.PreProduction or WorkflowKinds.UserAcceptance))
        {
            item.OnHoldSince = null;
            item.HoldReason = "";
        }
        item.UpdatedAt = at;
    }

    private const int MaxEstimateMinutes = 60 * 1000;

    // Hours on a task need "Set task hours". Hours on a feature or enhancement also come from project managers,
    // because they add to the project's hours.
    private static async Task<bool> CanSetEstimate(AppDbContext db, AppUser me, string type)
    {
        if (await Common.HasPermission(db, me, Perm.SetHours)) return true;
        return type is ItemTypes.Feature or ItemTypes.Enhancement && await Common.HasPermission(db, me, Perm.ManageProjects);
    }

    // Work needs a from date and a to date, so everyone can see whether it is still running to plan.
    private static string? DateProblem(string type, DateOnly? start, DateOnly? due)
    {
        if (type is ItemTypes.Task or ItemTypes.Subtask && (start is null || due is null))
            return "A task needs a from date and a to date.";
        return start is { } s && due is { } d && d < s ? "The to date is before the from date." : null;
    }

    private static async Task<IResult> Forbid(string message) =>
        Results.BadRequest(new { error = message });

    // ---------- Items ----------

    private static async Task<IResult> ListItems(string? type, Guid? projectId, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.ViewTeam);
        if (deny is not null) return deny;

        var query = db.Items.AsQueryable();
        if (!string.IsNullOrEmpty(type)) query = query.Where(i => i.Type == type);
        if (projectId is { } p) query = query.Where(i => i.ProjectId == p);
        var items = await query.OrderBy(i => i.Type).ThenBy(i => i.Title).ToListAsync();
        items = await SelfScope.VisibleItems(db, me!, items);
        return Results.Ok(new { items = await Views(db, items) });
    }

    // One item with everything about it: assignees, the timestamped timeline, follow-ups, and linked bugs.
    private static async Task<IResult> GetItem(Guid id, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.ViewTeam);
        if (deny is not null) return deny;
        if (await SelfScope.HidesItem(db, me!, id)) return Results.NotFound();

        var item = await db.Items.FirstOrDefaultAsync(i => i.Id == id);
        if (item is null) return Results.NotFound();

        var events = await db.WorkflowEvents.Where(e => e.ItemId == id).ToListAsync();
        var followUps = await db.FollowUps.Where(f => f.ItemId == id).OrderByDescending(f => f.CreatedAt).ToListAsync();
        var bugs = item.Type == ItemTypes.Feature
            ? await db.Items.Where(b => b.ParentId == id).OrderBy(b => b.Title).ToListAsync()
            : new List<WorkItem>();
        var names = await db.Users.ToDictionaryAsync(u => u.Id, u => u.Name);

        return Results.Ok(new
        {
            item = (await Views(db, [item]))[0],
            timeline = Calc.Phases(events),
            followUps = followUps.Select(f => new
            {
                f.Id, f.OnDate, f.Note, f.NextFollowUpDate, f.CreatedAt,
                by = names.GetValueOrDefault(f.UserId, "Former member"),
            }),
            bugs = await Views(db, bugs),
        });
    }

    private static async Task<IResult> CreateItem(ItemRequest req, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.EditWork);
        if (deny is not null) return deny;

        var type = ItemTypes.All.Contains(req.Type) ? req.Type! : ItemTypes.Task;
        var title = (req.Title ?? "").Trim();
        if (title.Length is 0 or > Common.MaxTitle)
            return Results.BadRequest(new { error = $"Title is required (up to {Common.MaxTitle} characters)." });
        var description = req.Description ?? "";
        if (description.Length > Common.MaxDescription)
            return Results.BadRequest(new { error = $"Description is too long (max {Common.MaxDescription})." });
        if (!Common.TryParseOptionalDate(req.StartDate, out var start) || !Common.TryParseOptionalDate(req.DueDate, out var due))
            return Results.BadRequest(new { error = "Dates must be yyyy-MM-dd." });
        if (DateProblem(type, start, due) is { } dateProblem) return Results.BadRequest(new { error = dateProblem });
        if (req.EstimateMinutes is < 0 or > MaxEstimateMinutes)
            return Results.BadRequest(new { error = "The estimate must be between 0 and 1000 hours." });
        if (req.EstimateMinutes is > 0 && !await CanSetEstimate(db, me!, type))
            return Results.Json(new { error = "Only the supervisor can set the hours on a task." }, statusCode: StatusCodes.Status403Forbidden);
        // A feature or enhancement adds its build hours to the project's hours, so it must say how long it takes to build.
        if (type is ItemTypes.Feature or ItemTypes.Enhancement && req.EstimateMinutes is not > 0)
            return Results.BadRequest(new { error = "Enter the hours to build this feature (more than 0)." });
        if (req.BuildsOnId is { } earlier && !await db.Items.AnyAsync(i => i.Id == earlier && i.Type == ItemTypes.Feature))
            return Results.BadRequest(new { error = "An additional feature can only build on another feature." });
        if (AnyTooLong(req.Reason, req.FixNeeded, req.BusinessCase, req.AcceptanceCriteria, req.StepsToReproduce, req.ExpectedResult, req.ActualResult, req.Environment))
            return Results.BadRequest(new { error = $"Each text field can be up to {Common.MaxText} characters." });
        if (!string.IsNullOrEmpty(req.Priority) && !ItemPriorities.All.Contains(req.Priority))
            return Results.BadRequest(new { error = "Unknown priority." });

        if (type is ItemTypes.Task or ItemTypes.Spike or ItemTypes.TechDebt && req.ProjectId is null)
            return Results.BadRequest(new { error = type == ItemTypes.Task ? "Choose a project for this task." : "Choose a project for this item." });
        if (req.ProjectId is { } pid && !await db.Projects.AnyAsync(p => p.Id == pid))
            return Results.BadRequest(new { error = "Project not found." });
        if (req.StageId is { } sid && !await db.Stages.AnyAsync(s => s.Id == sid && s.ProjectId == req.ProjectId))
            return Results.BadRequest(new { error = "That stage does not belong to this project." });
        // The written case a standard item needs: a feature says how everyone knows it is finished; a bug says how to see it.
        if (type == ItemTypes.Feature && string.IsNullOrWhiteSpace(req.AcceptanceCriteria))
            return Results.BadRequest(new { error = "Acceptance criteria are needed for a feature." });
        if (type == ItemTypes.Bug)
        {
            if (req.ParentId is null)
                return Results.BadRequest(new { error = "Choose the feature this bug is in. Every bug belongs to a feature." });
            if (new[] { req.StepsToReproduce, req.ExpectedResult, req.ActualResult, req.Environment }.Any(string.IsNullOrWhiteSpace))
                return Results.BadRequest(new { error = "A bug needs its steps to reproduce, the expected and actual results, and the environment." });
        }

        // Bugs and enhancements attach to a feature. The feature's column then shows them.
        if ((type is ItemTypes.Bug or ItemTypes.Enhancement) && req.ParentId is { } parent)
        {
            var feature = await db.Items.FirstOrDefaultAsync(i => i.Id == parent);
            if (feature is null || feature.Type != ItemTypes.Feature)
                return Results.BadRequest(new { error = "A bug can only belong to a feature." });
        }

        // Epic > story (feature) > subtask or task. An epic and an announcement stand on their own.
        if (type is ItemTypes.Epic or ItemTypes.Announcement && req.ParentId is not null)
            return Results.BadRequest(new { error = "An epic or an announcement cannot belong to another item." });
        if (type == ItemTypes.Subtask && req.ParentId is null)
            return Results.BadRequest(new { error = "A subtask must belong to a story or a task." });
        if (type is ItemTypes.Feature or ItemTypes.Subtask && req.ParentId is { } above)
        {
            var parentItem = await db.Items.FirstOrDefaultAsync(i => i.Id == above);
            var allowedParents = type == ItemTypes.Feature ? new[] { ItemTypes.Epic }
                : new[] { ItemTypes.Feature, ItemTypes.Bug, ItemTypes.Task, ItemTypes.Spike, ItemTypes.TechDebt };
            if (parentItem is null || !allowedParents.Contains(parentItem.Type))
                return Results.BadRequest(new { error = type == ItemTypes.Feature ? "A story can only belong to an epic." : "A subtask can only belong to a feature, a bug, a task, a spike or tech debt." });
        }

        // Assigning someone other than yourself needs the assign permission.
        var assignees = (req.AssigneeIds ?? []).Distinct().ToList();
        if (assignees.Any(a => a != me!.Id) && !await Common.HasPermission(db, me!, Perm.AssignTasks))
            return Results.Json(new { error = "Your role cannot assign work to other people." }, statusCode: 403);
        if (assignees.Count == 0 && type == ItemTypes.Task) assignees.Add(me!.Id);

        var now = DateTimeOffset.UtcNow;
        var item = new WorkItem
        {
            Id = Guid.NewGuid(),
            Type = type,
            Title = title,
            Description = description,
            Reason = req.Reason ?? "",
            FixNeeded = req.FixNeeded ?? "",
            BusinessCase = req.BusinessCase ?? "",
            AcceptanceCriteria = req.AcceptanceCriteria ?? "",
            StepsToReproduce = req.StepsToReproduce ?? "",
            ExpectedResult = req.ExpectedResult ?? "",
            ActualResult = req.ActualResult ?? "",
            Environment = req.Environment ?? "",
            Priority = string.IsNullOrEmpty(req.Priority) ? null : req.Priority,
            ProjectId = req.ProjectId,
            ParentId = type is ItemTypes.Bug or ItemTypes.Enhancement or ItemTypes.Feature or ItemTypes.Subtask ? req.ParentId : null,
            Source = req.RequestedByClient == true ? "customer" : "team",
            StageId = req.StageId,
            SprintId = req.SprintId,
            StoryPoints = req.StoryPoints is { } pts ? Math.Clamp(pts, 0, 100) : null,
            StartDate = start,
            DueDate = due,
            EstimateMinutes = req.EstimateMinutes is > 0 ? req.EstimateMinutes : null,
            IsAdditional = type == ItemTypes.Feature && (req.IsAdditional == true || req.BuildsOnId is not null),
            BuildsOnId = type == ItemTypes.Feature ? req.BuildsOnId : null,
            Status = ItemStatus.Open,
            Severity = type == ItemTypes.Bug ? (Severities.All.Contains(req.Severity) ? req.Severity : "medium") : null,
            CreatedBy = me!.Id,
            CreatedAt = now,
            UpdatedAt = now,
        };
        db.Items.Add(item);
        foreach (var userId in assignees) AddAssignee(db, item, userId, me.Id, now);
        Record(db, item, WorkflowKinds.Assigned, me.Id, now, type == ItemTypes.Bug ? "Raised" : "Created");

        Common.Audit(db, ctx, me.Id, "item.created", "item", item.Id.ToString(), $"{type}: {title.Length} chars");
        await db.SaveChangesAsync();
        return Results.Created((string?)null, (await Views(db, [item]))[0]);
    }

    private static bool AnyTooLong(params string?[] values) => values.Any(v => v?.Length > Common.MaxText);

    internal static void AddAssignee(AppDbContext db, WorkItem item, Guid userId, Guid assignedBy, DateTimeOffset at)
    {
        db.ItemAssignees.Add(new ItemAssignee { ItemId = item.Id, UserId = userId, AssignedBy = assignedBy, AssignedAt = at });
    }

    private static async Task<IResult> UpdateItem(Guid id, ItemUpdateRequest req, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.EditWork);
        if (deny is not null) return deny;
        if (await SelfScope.HidesItem(db, me!, id)) return Results.NotFound();

        var item = await db.Items.FirstOrDefaultAsync(i => i.Id == id);
        if (item is null) return Results.NotFound();
        var now = DateTimeOffset.UtcNow;
        var changes = new List<string>();

        if (req.Title is not null)
        {
            var title = req.Title.Trim();
            if (title.Length is 0 or > Common.MaxTitle) return Results.BadRequest(new { error = "Invalid title." });
            if (title != item.Title) { item.Title = title; changes.Add("title"); }
        }
        if (req.Description is not null)
        {
            if (req.Description.Length > Common.MaxDescription) return Results.BadRequest(new { error = "Description is too long." });
            if (req.Description != item.Description) { item.Description = req.Description; changes.Add("description"); }
        }
        if (AnyTooLong(req.Reason, req.FixNeeded, req.BusinessCase, req.AcceptanceCriteria, req.StepsToReproduce, req.ExpectedResult, req.ActualResult, req.Environment))
            return Results.BadRequest(new { error = $"Each text field can be up to {Common.MaxText} characters." });
        void SetText(string? value, string current, Action<string> assign, string name)
        {
            if (value is null || value == current) return;
            assign(value);
            changes.Add(name);
        }
        SetText(req.Reason, item.Reason, v => item.Reason = v, "reason");
        SetText(req.FixNeeded, item.FixNeeded, v => item.FixNeeded = v, "what needs fixing");
        SetText(req.BusinessCase, item.BusinessCase, v => item.BusinessCase = v, "business case");
        SetText(req.AcceptanceCriteria, item.AcceptanceCriteria, v => item.AcceptanceCriteria = v, "acceptance criteria");
        SetText(req.StepsToReproduce, item.StepsToReproduce, v => item.StepsToReproduce = v, "steps to reproduce");
        SetText(req.ExpectedResult, item.ExpectedResult, v => item.ExpectedResult = v, "expected result");
        SetText(req.ActualResult, item.ActualResult, v => item.ActualResult = v, "actual result");
        SetText(req.Environment, item.Environment, v => item.Environment = v, "environment");
        if (req.Priority is not null)
        {
            var priority = req.Priority.Length == 0 ? null : req.Priority;
            if (priority is not null && !ItemPriorities.All.Contains(priority)) return Results.BadRequest(new { error = "Unknown priority." });
            if (priority != item.Priority) { item.Priority = priority; changes.Add($"priority {priority ?? "cleared"}"); }
        }
        if (req.Severity is not null && item.Type == ItemTypes.Bug && Severities.All.Contains(req.Severity) && req.Severity != item.Severity)
        {
            changes.Add($"severity {item.Severity} -> {req.Severity}");
            item.Severity = req.Severity;
        }
        if (req.ClearSprint == true) { item.SprintId = null; changes.Add("removed from sprint"); }
        if (req.SprintId is { } sprint && sprint != item.SprintId)
        {
            if (!await db.Sprints.AnyAsync(s => s.Id == sprint && s.ProjectId == item.ProjectId))
                return Results.BadRequest(new { error = "That sprint is not on this project." });
            item.SprintId = sprint;
            changes.Add("added to sprint");
        }
        if (req.StoryPoints is { } pts) { item.StoryPoints = Math.Clamp(pts, 0, 100); changes.Add($"points {pts}"); }
        if (req.StartDate is not null)
        {
            if (!Common.TryParseOptionalDate(req.StartDate, out var s)) return Results.BadRequest(new { error = "Start date must be yyyy-MM-dd." });
            item.StartDate = s;
        }
        if (req.DueDate is not null)
        {
            if (!Common.TryParseOptionalDate(req.DueDate, out var d)) return Results.BadRequest(new { error = "Due date must be yyyy-MM-dd." });
            item.DueDate = d;
            changes.Add($"due {req.DueDate}");
        }
        if ((req.StartDate is not null || req.DueDate is not null) && DateProblem(item.Type, item.StartDate, item.DueDate) is { } dateProblem)
            return Results.BadRequest(new { error = dateProblem });
        if (req.EstimateMinutes is { } estimate)
        {
            if (estimate is < 0 or > MaxEstimateMinutes) return Results.BadRequest(new { error = "The estimate must be between 0 and 1000 hours." });
            int? wantedEstimate = estimate == 0 ? null : estimate;
            if (wantedEstimate != item.EstimateMinutes && !await CanSetEstimate(db, me!, item.Type))
                return Results.Json(new { error = "Only the supervisor can change the hours on a task." }, statusCode: StatusCodes.Status403Forbidden);
            if (wantedEstimate != item.EstimateMinutes) { item.EstimateMinutes = wantedEstimate; changes.Add($"estimate {estimate} min"); }
        }
        if (req.ChangeReason is { } reason)
        {
            if (reason.Length > 2000) return Results.BadRequest(new { error = "The reason can be up to 2000 characters." });
            db.ChangeNote = reason.Trim();
        }

        // Changing who works on it is an assignment, so it needs the assign permission and leaves a timeline entry.
        if (req.AssigneeIds is not null)
        {
            var wanted = req.AssigneeIds.Distinct().ToHashSet();
            var current = await db.ItemAssignees.Where(a => a.ItemId == id).ToListAsync();
            var toAdd = wanted.Except(current.Select(c => c.UserId)).ToList();
            var toRemove = current.Where(c => !wanted.Contains(c.UserId)).ToList();
            if ((toAdd.Count > 0 || toRemove.Count > 0) && !await Common.HasPermission(db, me!, Perm.AssignTasks))
                return Results.Json(new { error = "Your role cannot assign work." }, statusCode: 403);
            if ((toAdd.Count > 0 || toRemove.Count > 0) && !await MayReassign(db, me!, item))
                return Results.Json(new { error = "Only the person working on this, their supervisor, the person who created it, or an administrator can reassign it." }, statusCode: 403);

            var names = await db.Users.ToDictionaryAsync(u => u.Id, u => u.Name);
            foreach (var userId in toAdd)
            {
                AddAssignee(db, item, userId, me!.Id, now);
                Record(db, item, WorkflowKinds.Assigned, me.Id, now, $"Assigned to {names.GetValueOrDefault(userId, "a team member")}");
                changes.Add($"assigned {names.GetValueOrDefault(userId, "")}");
            }
            foreach (var r in toRemove)
            {
                db.ItemAssignees.Remove(r);
                changes.Add($"unassigned {names.GetValueOrDefault(r.UserId, "")}");
            }
        }

        // Status is never set here. A move goes through the lifecycle endpoint, so each stage's checklist is answered.
        if (req.Status is not null && req.Status != item.Status)
            return Results.BadRequest(new { error = "Move this item with its checklist, so the questions for that stage are answered." });

        if (changes.Count > 0)
        {
            item.UpdatedAt = now;
            Common.Audit(db, ctx, me!.Id, "item.updated", "item", id.ToString(), string.Join("; ", changes));
        }
        await db.SaveChangesAsync();
        return Results.Ok((await Views(db, [item]))[0]);
    }

    // Who may change the people on an item: an administrator; anyone assigned to it or who created it (their own work);
    // or a supervisor of anyone assigned to it, through the reporting line.
    private static async Task<bool> MayReassign(AppDbContext db, AppUser me, WorkItem item)
    {
        if (me.Role == BuiltInRoles.Admin) return true;
        var assigned = await db.ItemAssignees.Where(a => a.ItemId == item.Id).Select(a => a.UserId).ToListAsync();
        if (assigned.Contains(me.Id) || item.CreatedBy == me.Id) return true;
        var users = await db.Users.ToListAsync();
        var scope = DailyTracker.Api.Services.Dashboard.Scope(me.Id, false, users);
        return assigned.Any(a => scope.Contains(a));
    }

    // Everything recorded against one item, newest first: its timeline steps and every audited change.
    private static async Task<IResult> Activity(Guid id, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.ViewTeam);
        if (deny is not null) return deny;
        if (await SelfScope.HidesItem(db, me!, id)) return Results.NotFound();

        var people = await db.Users.ToDictionaryAsync(u => u.Id, u => u.Name);
        var steps = await db.WorkflowEvents.Where(e => e.ItemId == id).ToListAsync();
        var audits = await db.Audit.Where(a => a.EntityId == id.ToString()).ToListAsync();
        var rows = steps
            .Select(e => new { at = e.At, who = e.ActorId is { } a ? people.GetValueOrDefault(a, "") : "", what = WorkflowKinds.Labels.GetValueOrDefault(e.Kind, e.Kind), detail = e.Note })
            .Concat(audits.Select(a => new { at = a.At, who = a.ActorId is { } b ? people.GetValueOrDefault(b, "") : "", what = a.Action, detail = a.Detail }))
            .OrderByDescending(r => r.at).Take(15).ToList();
        return Results.Ok(new { rows });
    }

    internal static List<string> SplitList(string? csv) =>
        (csv ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct().ToList();

    // Search across every feature, bug, enhancement and task. Text is decrypted when read, so it is matched in memory.
    // type and status are comma-separated lists; an empty list matches everything.
    private static async Task<IResult> Search(string? q, string? type, string? status, Guid? projectId, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.ViewTeam);
        if (deny is not null) return deny;

        var term = (q ?? "").Trim();
        var types = SplitList(type);
        var statuses = SplitList(status);
        var items = await db.Items
            .Where(i => (types.Count == 0 || types.Contains(i.Type)) && (statuses.Count == 0 || statuses.Contains(i.Status))
                && (projectId == null || i.ProjectId == projectId))
            .ToListAsync();
        items = await SelfScope.VisibleItems(db, me!, items);
        bool Has(string? text) => text is not null && text.Contains(term, StringComparison.OrdinalIgnoreCase);
        var matches = items
            .Where(i => term.Length == 0 || Has(i.Title) || Has(i.Description) || Has(i.AcceptanceCriteria) || Has(i.Reason)
                || Has(i.FixNeeded) || Has(i.BusinessCase) || Has(i.StepsToReproduce) || Has(i.ExpectedResult) || Has(i.ActualResult) || Has(i.Environment))
            .OrderBy(i => i.Title).ToList();

        var page = matches.Take(200).ToList();
        var people = await db.Users.ToDictionaryAsync(u => u.Id, u => u.Name);
        var projects = await db.Projects.ToDictionaryAsync(p => p.Id, p => p.Name);
        var ids = page.Select(i => i.Id).ToHashSet();
        var assignees = (await db.ItemAssignees.ToListAsync()).Where(a => ids.Contains(a.ItemId)).ToLookup(a => a.ItemId, a => a.UserId);

        return Results.Ok(new
        {
            total = matches.Count,
            rows = page.Select(i => new
            {
                i.Id, i.Type, i.Title, i.Status, i.Severity, i.DueDate, i.Source,
                project = i.ProjectId is { } p ? projects.GetValueOrDefault(p, "") : "",
                assignees = string.Join(", ", assignees[i.Id].Select(u => people.GetValueOrDefault(u, "Former member"))),
            }),
        });
    }

    // A timestamped step in the item's life: started, finished, given for testing, reworked, and so on.
    // The time defaults to now. A past time can be entered (not in the future) so late updates still record correctly.
    private static async Task<IResult> AddStep(Guid id, StepRequest req, HttpContext ctx, AppDbContext db, AttendanceRules rules)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.EditWork);
        if (deny is not null) return deny;
        if (await SelfScope.HidesItem(db, me!, id)) return Results.NotFound();

        var item = await db.Items.FirstOrDefaultAsync(i => i.Id == id);
        if (item is null) return Results.NotFound();
        if (req.Kind is null || !WorkflowKinds.Order.Contains(req.Kind) || req.Kind == WorkflowKinds.Assigned)
            return Results.BadRequest(new { error = "Unknown step." });
        // Production is reached only through a release, which has the approval, rollback plan and customer notice.
        if (req.Kind == WorkflowKinds.MovedToProduction)
            return Results.BadRequest(new { error = "Use the release process to move work to production." });

        var note = (req.Note ?? "").Trim();
        if (note.Length > Common.MaxText) return Results.BadRequest(new { error = "Note is too long." });
        if (req.Kind is WorkflowKinds.ClientFeedback && note.Length is 0)
            return Results.BadRequest(new { error = "Write the client's feedback." });

        var now = DateTimeOffset.UtcNow;
        var at = now;
        if (!string.IsNullOrWhiteSpace(req.At))
        {
            if (!DateTimeOffset.TryParse(req.At, System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.AssumeLocal, out at))
                return Results.BadRequest(new { error = "The time is not valid." });
            at = at.ToUniversalTime();
            if (at > now) return Results.BadRequest(new { error = "A step cannot be in the future." });
        }

        db.ChangeNote = note.Length > 2000 ? note[..2000] : note;
        Record(db, item, req.Kind, me!.Id, at, note);
        if (req.Kind != WorkflowKinds.ClientFeedback) ApplyStep(item, req.Kind, at);
        if (ItemStatus.IsResolved(item.Status)) await TimerEndpoints.StopRunning(db, item.Id, at, "Work finished");
        // Starting work now starts the timer. A step entered for an earlier time is a record only.
        if (req.Kind == WorkflowKinds.Started && at == now) await TimerEndpoints.TryStart(db, item, me.Id, now, rules);
        Common.Audit(db, ctx, me.Id, "item.step", "item", id.ToString(), $"{req.Kind} at {at:u}");
        await db.SaveChangesAsync();
        return Results.Ok(new { ok = true });
    }

    private static async Task<IResult> AddFollowUp(Guid id, FollowUpRequest req, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.EditWork);
        if (deny is not null) return deny;
        if (await SelfScope.HidesItem(db, me!, id)) return Results.NotFound();

        if (!await db.Items.AnyAsync(i => i.Id == id)) return Results.NotFound();
        var note = (req.Note ?? "").Trim();
        if (note.Length is 0 or > Common.MaxText) return Results.BadRequest(new { error = "Write the follow-up note." });
        if (!Common.TryParseOptionalDate(req.NextDate, out var next)) return Results.BadRequest(new { error = "Next date must be yyyy-MM-dd." });

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        db.FollowUps.Add(new TaskFollowUp
        {
            Id = Guid.NewGuid(), ItemId = id, UserId = me!.Id, OnDate = today, Note = note,
            NextFollowUpDate = next, CreatedAt = DateTimeOffset.UtcNow,
        });
        Common.Audit(db, ctx, me!.Id, "item.follow-up", "item", id.ToString(), next is null ? "follow-up note" : $"next follow-up {next:yyyy-MM-dd}");
        await db.SaveChangesAsync();
        return Results.Created((string?)null, new { ok = true });
    }

    // ---------- Sprints and backlog ----------

    private static async Task<IResult> ListSprints(Guid? projectId, HttpContext ctx, AppDbContext db)
    {
        var (_, deny) = await Common.Require(ctx, db, Perm.ViewTeam);
        if (deny is not null) return deny;
        var q = db.Sprints.AsQueryable();
        if (projectId is { } p) q = q.Where(s => s.ProjectId == p);
        var sprints = await q.OrderBy(s => s.StartDate).ToListAsync();
        return Results.Ok(new { sprints });
    }

    private static async Task<IResult> CreateSprint(SprintRequest req, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.ManageSprints);
        if (deny is not null) return deny;

        if (req.ProjectId is not { } projectId || !await db.Projects.AnyAsync(p => p.Id == projectId))
            return Results.BadRequest(new { error = "Choose a project." });
        var name = (req.Name ?? "").Trim();
        if (name.Length is 0 or > 120) return Results.BadRequest(new { error = "Sprint name is required." });
        if (!DateOnly.TryParseExact(req.StartDate, "yyyy-MM-dd", out var start) || !DateOnly.TryParseExact(req.EndDate, "yyyy-MM-dd", out var end))
            return Results.BadRequest(new { error = "Start and end dates are required (yyyy-MM-dd)." });
        if (end < start) return Results.BadRequest(new { error = "The sprint must end after it starts." });

        var sprint = new Sprint
        {
            Id = Guid.NewGuid(), ProjectId = projectId, Name = name, Goal = (req.Goal ?? "").Trim(),
            StartDate = start, EndDate = end, Status = SprintStatus.Planned, CreatedAt = DateTimeOffset.UtcNow,
        };
        db.Sprints.Add(sprint);
        Common.Audit(db, ctx, me!.Id, "sprint.created", "sprint", sprint.Id.ToString(), name);
        await db.SaveChangesAsync();
        return Results.Created((string?)null, sprint);
    }

    // Starting a sprint makes it the only active one for its project. Closing it does not delete its work.
    private static async Task<IResult> UpdateSprint(Guid id, SprintUpdateRequest req, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.ManageSprints);
        if (deny is not null) return deny;

        var sprint = await db.Sprints.FirstOrDefaultAsync(s => s.Id == id);
        if (sprint is null) return Results.NotFound();
        if (req.Goal is not null) sprint.Goal = req.Goal.Trim();
        if (req.Name is not null && req.Name.Trim().Length > 0) sprint.Name = req.Name.Trim();

        if (req.Status is not null)
        {
            if (req.Status == SprintStatus.Active)
            {
                var other = await db.Sprints.AnyAsync(s => s.ProjectId == sprint.ProjectId && s.Status == SprintStatus.Active && s.Id != id);
                if (other) return Results.BadRequest(new { error = "Another sprint on this project is already active. Close it first." });
            }
            if (req.Status is not (SprintStatus.Planned or SprintStatus.Active or SprintStatus.Closed))
                return Results.BadRequest(new { error = "Unknown sprint status." });
            sprint.Status = req.Status;
        }

        Common.Audit(db, ctx, me!.Id, "sprint.updated", "sprint", id.ToString(), req.Status ?? "details");
        await db.SaveChangesAsync();
        return Results.Ok(sprint);
    }

    // Burndown: points still open at the end of each day, against an ideal straight line.
    private static async Task<IResult> Burndown(Guid id, HttpContext ctx, AppDbContext db, AttendanceRules rules)
    {
        var (_, deny) = await Common.Require(ctx, db, Perm.ViewTeam);
        if (deny is not null) return deny;

        var sprint = await db.Sprints.FirstOrDefaultAsync(s => s.Id == id);
        if (sprint is null) return Results.NotFound();

        var committed = await db.Items.Where(i => i.SprintId == id).ToListAsync();
        var total = committed.Sum(i => i.StoryPoints ?? 0);
        var today = Common.Today(rules);
        var days = (sprint.EndDate.DayNumber - sprint.StartDate.DayNumber) + 1;

        var points = new List<object>();
        for (var i = 0; i < days; i++)
        {
            var day = sprint.StartDate.AddDays(i);
            var ideal = days <= 1 ? 0 : Math.Round(total * (1.0 - (double)i / (days - 1)), 1);
            double? actual = null;
            if (day <= today)
            {
                var doneByEndOfDay = committed.Where(c => c.FixedAt is { } f && DateOnly.FromDateTime(f.UtcDateTime) <= day)
                    .Sum(c => c.StoryPoints ?? 0);
                actual = total - doneByEndOfDay;
            }
            points.Add(new { date = day.ToString("yyyy-MM-dd"), ideal, actual });
        }

        return Results.Ok(new { sprint, totalPoints = total, donePoints = committed.Where(c => ItemStatus.IsResolved(c.Status)).Sum(c => c.StoryPoints ?? 0), points });
    }

    private static async Task<IResult> GetRetro(Guid id, HttpContext ctx, AppDbContext db)
    {
        var (_, deny) = await Common.Require(ctx, db, Perm.ViewTeam);
        if (deny is not null) return deny;
        var retro = await db.Retrospectives.FirstOrDefaultAsync(r => r.SprintId == id);
        return Results.Ok(new { retro });
    }

    private static async Task<IResult> SaveRetro(Guid id, RetroRequest req, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.ManageSprints);
        if (deny is not null) return deny;
        if (!await db.Sprints.AnyAsync(s => s.Id == id)) return Results.NotFound();

        var retro = await db.Retrospectives.FirstOrDefaultAsync(r => r.SprintId == id);
        if (retro is null)
        {
            retro = new Retrospective { Id = Guid.NewGuid(), SprintId = id, CreatedAt = DateTimeOffset.UtcNow, FacilitatedBy = me!.Id };
            db.Retrospectives.Add(retro);
        }
        retro.WentWell = (req.WentWell ?? "").Trim();
        retro.NotWorked = (req.NotWorked ?? "").Trim();
        retro.Actions = (req.Actions ?? "").Trim();
        Common.Audit(db, ctx, me!.Id, "retro.saved", "sprint", id.ToString());
        await db.SaveChangesAsync();
        return Results.Ok(new { retro });
    }

    // Backlog: open work on the project that is not in any sprint, ordered for planning.
    private static async Task<IResult> Backlog(Guid? projectId, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.ViewTeam);
        if (deny is not null) return deny;
        var q = db.Items.Where(i => i.SprintId == null && i.Type != ItemTypes.Bug);
        if (projectId is { } p) q = q.Where(i => i.ProjectId == p);
        var items = await q.Where(i => !(i.Status == ItemStatus.Fixed || i.Status == ItemStatus.Done))
            .OrderBy(i => i.CreatedAt).ToListAsync();
        items = await SelfScope.VisibleItems(db, me!, items);
        return Results.Ok(new { items = await Views(db, items) });
    }
}

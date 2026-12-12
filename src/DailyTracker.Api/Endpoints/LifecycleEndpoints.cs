using DailyTracker.Api.Config;
using DailyTracker.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace DailyTracker.Api.Endpoints;

// Moving features, bugs, enhancements and tasks through the agile life cycle, one at a time or in a batch.
// Each move asks the checklist for the stage it moves into. Every question must be answered, and the procedure
// confirmation must be ticked, before anything moves.
public static class LifecycleEndpoints
{
    public sealed record MoveRequest(Guid[]? ItemIds, string? To, Dictionary<string, bool>? Answers, bool? Confirm, string? Note = null);

    public static void MapLifecycleEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api").RequireAuthorization();
        api.MapGet("/lifecycle", Stages);
        api.MapPost("/items/move", Move);
        api.MapPost("/items/{id:guid}/accept", RecordAcceptance);
    }

    public sealed record AcceptRequest(string? By, string? How, string? Note);

    // The client's acceptance, recorded by the team: who accepted and how. Only delivered work can be accepted.
    private static async Task<IResult> RecordAcceptance(Guid id, AcceptRequest req, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.EditWork);
        if (deny is not null) return deny;
        if (await SelfScope.HidesItem(db, me!, id)) return Results.NotFound();
        var item = await db.Items.FirstOrDefaultAsync(i => i.Id == id);
        if (item is null) return Results.NotFound();
        if (item.Status != ItemStatus.Fixed)
            return Results.BadRequest(new { error = "Only delivered work can be accepted. Deliver it first." });
        var by = (req.By ?? "").Trim();
        var how = (req.How ?? "").Trim();
        if (by.Length is 0 or > 200 || how.Length is 0 or > 200)
            return Results.BadRequest(new { error = "Name who accepted it, and how (for example: in writing, by email, in the meeting of 3 Dec)." });
        var note = (req.Note ?? "").Trim();
        if (note.Length > Common.MaxText) return Results.BadRequest(new { error = "The note is too long." });

        var now = DateTimeOffset.UtcNow;
        WorkEndpoints.Record(db, item, WorkflowKinds.Accepted, me!.Id, now, $"Accepted by {by}, {how}" + (note.Length > 0 ? $". {note}" : ""));
        Common.Audit(db, ctx, me.Id, "item.accepted", "item", id.ToString(), $"by {by}, {how}");
        await db.SaveChangesAsync();
        return Results.Ok(new { ok = true });
    }

    // What the test cases and the client's acceptance must show before a move. Null when the move may go ahead.
    private static async Task<string?> MoveGate(AppDbContext db, List<WorkItem> items, string to)
    {
        var ids = items.Select(i => i.Id).ToList();
        if (to == ItemStatus.ReadyForTest)
        {
            var withCases = (await db.TestCases.Where(t => t.ItemId != null && ids.Contains(t.ItemId.Value))
                .Select(t => t.ItemId!.Value).ToListAsync()).ToHashSet();
            var bare = items.Where(i => !withCases.Contains(i.Id)).Select(i => i.Title).ToList();
            return bare.Count == 0 ? null : $"Add at least one test case before it goes to the sandbox: {string.Join(", ", bare)}.";
        }
        if (to == ItemStatus.Fixed)
        {
            var cases = await db.TestCases.Where(t => t.ItemId != null && ids.Contains(t.ItemId.Value)).ToListAsync();
            var problems = items.Select(i =>
            {
                var mine = cases.Where(t => t.ItemId == i.Id).ToList();
                return (i.Title, Total: mine.Count, Open: mine.Count(t => t.Status != TestStatus.Pass));
            }).Where(p => p.Total == 0 || p.Open > 0).ToList();
            return problems.Count == 0 ? null
                : "Every test case must pass before it is certified for production: "
                  + string.Join("; ", problems.Select(p => p.Total == 0 ? $"{p.Title} has no test cases" : $"{p.Title} has {p.Open} not passed"));
        }
        if (to == ItemStatus.Done)
        {
            var accepted = (await db.WorkflowEvents.Where(e => ids.Contains(e.ItemId) && e.Kind == WorkflowKinds.Accepted)
                .Select(e => e.ItemId).ToListAsync()).ToHashSet();
            var none = items.Where(i => !accepted.Contains(i.Id)).Select(i => i.Title).ToList();
            return none.Count == 0 ? null : $"Record the client's acceptance first (who accepted it, and how): {string.Join(", ", none)}.";
        }
        return null;
    }

    private static IResult Stages()
    {
        return Results.Ok(new
        {
            stages = ItemStatus.All.Select(s => new
            {
                key = s,
                label = StatusLabel(s),
                checklist = Lifecycle.ChecklistFor.TryGetValue(s, out var q) ? q.Select(x => new { x.Key, x.Text }) : [],
            }),
            procedureConfirmation = Lifecycle.ProcedureConfirmation,
        });
    }

    public static string StatusLabel(string status) => status switch
    {
        ItemStatus.Open => "To do",
        ItemStatus.InProgress => "In development",
        ItemStatus.ReadyForTest => "Sandbox",
        ItemStatus.InTest => "Testing",
        ItemStatus.Fixed => "Delivered",
        ItemStatus.Done => "Accepted by client",
        _ => status,
    };

    private static async Task<IResult> Move(MoveRequest req, HttpContext ctx, AppDbContext db, AttendanceRules rules)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.EditWork);
        if (deny is not null) return deny;

        var to = req.To ?? "";
        if (!ItemStatus.All.Contains(to) || to == ItemStatus.Open)
            return Results.BadRequest(new { error = "Choose the stage to move to." });
        var ids = (req.ItemIds ?? []).Distinct().ToList();
        if (ids.Count == 0) return Results.BadRequest(new { error = "Choose at least one item to move." });

        var items = await db.Items.Where(i => ids.Contains(i.Id)).ToListAsync();
        if (items.Count != ids.Count) return Results.NotFound();
        foreach (var it in items)
            if (await SelfScope.HidesItem(db, me!, it.Id)) return Results.NotFound();

        // Every item must be allowed to make this move from where it is now.
        var blocked = items.Where(i => !Lifecycle.AllowedMove(i.Status, to)).Select(i => i.Title).ToList();
        if (blocked.Count > 0)
            return Results.BadRequest(new { error = $"These items cannot move to {StatusLabel(to)} from where they are: {string.Join(", ", blocked)}. Move one step at a time." });

        // The test cases decide some moves: sandbox needs them, delivery needs every one passed, acceptance needs the client's sign-off.
        var gate = await MoveGate(db, items, to);
        if (gate is not null) return Results.BadRequest(new { error = gate });

        var note = (req.Note ?? "").Trim();
        if (note.Length > 2000) return Results.BadRequest(new { error = "The reason can be up to 2000 characters." });
        // Sending work back needs the reason, so the developer knows what to fix. The checklist is for moving forward.
        var sendBack = items.All(i => Lifecycle.IsSendBack(i.Status, to));
        if (items.Any(i => Lifecycle.IsSendBack(i.Status, to)) && note.Length == 0)
            return Results.BadRequest(new { error = "Write what went wrong, so the developer knows what to fix." });

        // Every checklist question for the stage must be answered yes, and the procedure must be confirmed.
        var questions = !sendBack && Lifecycle.ChecklistFor.TryGetValue(to, out var list) ? list : [];
        var answers = req.Answers ?? new Dictionary<string, bool>();
        var unanswered = questions.Where(q => !answers.TryGetValue(q.Key, out var a) || !a).Select(q => q.Text).ToList();
        if (unanswered.Count > 0)
            return Results.BadRequest(new { error = "Answer every question for this stage first.", missing = unanswered });
        if (!sendBack && req.Confirm != true)
            return Results.BadRequest(new { error = "Tick the confirmation that you have gone through every procedure and checklist for this stage." });

        var now = DateTimeOffset.UtcNow;
        db.ChangeNote = note;
        foreach (var item in items)
        {
            var from = item.Status;
            item.Status = to;
            item.OnHoldSince = null;
            item.HoldReason = "";
            // The timeline shows each move as a step, so it always agrees with the board.
            var step = to switch
            {
                ItemStatus.InProgress => Lifecycle.IsSendBack(from, to) ? WorkflowKinds.Reworked : WorkflowKinds.Started,
                ItemStatus.ReadyForTest => WorkflowKinds.GivenForTesting,
                ItemStatus.Fixed => WorkflowKinds.Finished,
                ItemStatus.Done => WorkflowKinds.ClientConfirmed,
                _ => null, // the tester picking it up is in the stage history, not a separate step
            };
            if (step is not null) WorkEndpoints.Record(db, item, step, me!.Id, now, note);
            if (to == ItemStatus.Fixed)
                WorkEndpoints.Record(db, item, WorkflowKinds.Certified, me!.Id, now, $"Certified for production by {me!.Name}: every test case passed");
            if (ItemStatus.IsResolved(to)) item.FixedAt ??= now;
            else item.FixedAt = null;
            item.UpdatedAt = now;
            // Leaving a stage ends the work of that stage, so its timers stop. The next person starts their own.
            await TimerEndpoints.StopRunning(db, item.Id, now, ItemStatus.IsResolved(to) ? "Work finished" : $"Moved to {StatusLabel(to)}");

            foreach (var q in questions)
            {
                db.LifecycleAnswers.Add(new LifecycleAnswer
                {
                    ItemId = item.Id, ToStatus = to, Question = q.Key, Answer = true, AnsweredBy = me!.Id, At = now,
                });
            }
            Common.Audit(db, ctx, me!.Id, "item.moved", "item", item.Id.ToString(), $"{from} -> {to}");
        }
        // Taking one item into development starts its timer, for someone who is assigned to it.
        if (items.Count == 1 && to == ItemStatus.InProgress && !sendBack)
            await TimerEndpoints.TryStart(db, items[0], me!.Id, now, rules);
        await db.SaveChangesAsync();
        return Results.Ok(new { moved = items.Count, to = StatusLabel(to) });
    }
}

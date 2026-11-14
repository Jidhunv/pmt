using DailyTracker.Api.Config;
using DailyTracker.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace DailyTracker.Api.Endpoints;

// Moving features, bugs, enhancements and tasks through the agile life cycle, one at a time or in a batch.
// Each move asks the checklist for the stage it moves into. Every question must be answered, and the procedure
// confirmation must be ticked, before anything moves.
public static class LifecycleEndpoints
{
    public sealed record MoveRequest(Guid[]? ItemIds, string? To, Dictionary<string, bool>? Answers, bool? Confirm);

    public static void MapLifecycleEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api").RequireAuthorization();
        api.MapGet("/lifecycle", Stages);
        api.MapPost("/items/move", Move);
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
        ItemStatus.Open => "Requested",
        ItemStatus.InProgress => "In development",
        ItemStatus.ReadyForTest => "Ready for test",
        ItemStatus.InTest => "In test",
        ItemStatus.Fixed => "Delivered",
        ItemStatus.Done => "Accepted by client",
        _ => status,
    };

    private static async Task<IResult> Move(MoveRequest req, HttpContext ctx, AppDbContext db)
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

        // Every item must be allowed to make this move from where it is now.
        var blocked = items.Where(i => !Lifecycle.AllowedMove(i.Status, to)).Select(i => i.Title).ToList();
        if (blocked.Count > 0)
            return Results.BadRequest(new { error = $"These items cannot move to {StatusLabel(to)} from where they are: {string.Join(", ", blocked)}. Move one step at a time." });

        // Every checklist question for the stage must be answered yes, and the procedure must be confirmed.
        var questions = Lifecycle.ChecklistFor.TryGetValue(to, out var list) ? list : [];
        var answers = req.Answers ?? new Dictionary<string, bool>();
        var unanswered = questions.Where(q => !answers.TryGetValue(q.Key, out var a) || !a).Select(q => q.Text).ToList();
        if (unanswered.Count > 0)
            return Results.BadRequest(new { error = "Answer every question for this stage first.", missing = unanswered });
        if (req.Confirm != true)
            return Results.BadRequest(new { error = "Tick the confirmation that you have gone through every procedure and checklist for this stage." });

        var now = DateTimeOffset.UtcNow;
        foreach (var item in items)
        {
            var from = item.Status;
            item.Status = to;
            if (ItemStatus.IsResolved(to)) item.FixedAt ??= now;
            else item.FixedAt = null;
            item.UpdatedAt = now;
            if (ItemStatus.IsResolved(to)) await TimerEndpoints.StopRunning(db, item.Id, now, "Work finished");

            foreach (var q in questions)
            {
                db.LifecycleAnswers.Add(new LifecycleAnswer
                {
                    ItemId = item.Id, ToStatus = to, Question = q.Key, Answer = true, AnsweredBy = me!.Id, At = now,
                });
            }
            Common.Audit(db, ctx, me!.Id, "item.moved", "item", item.Id.ToString(), $"{from} -> {to}");
        }
        await db.SaveChangesAsync();
        return Results.Ok(new { moved = items.Count, to = StatusLabel(to) });
    }
}

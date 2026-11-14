using DailyTracker.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace DailyTracker.Api.Endpoints;

// Time spent on work. Each developer assigned to a task, feature or bug starts their own timer when they take it,
// and stops it themselves. A timer is also stopped for everyone when the work is finished or accepted.
public static class TimerEndpoints
{
    public sealed record PersonTime(Guid UserId, string Name, long Seconds, int Sessions, bool Running);

    public static void MapTimerEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api").RequireAuthorization();
        api.MapGet("/items/{id:guid}/timer", GetTimer);
        api.MapPost("/items/{id:guid}/timer/start", Start);
        api.MapPost("/items/{id:guid}/timer/stop", Stop);
    }

    // Stops every open timer on this work. Called when the work is finished, accepted or released.
    public static async Task StopRunning(AppDbContext db, Guid itemId, DateTimeOffset at, string reason)
    {
        var open = await db.WorkTimers.Where(t => t.ItemId == itemId && t.StoppedAt == null).ToListAsync();
        foreach (var t in open)
        {
            t.StoppedAt = at;
            t.StopReason = reason;
        }
    }

    private static async Task<IResult> GetTimer(Guid id, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.ViewTeam);
        if (deny is not null) return deny;

        var item = await db.Items.FirstOrDefaultAsync(i => i.Id == id);
        if (item is null) return Results.NotFound();

        var now = DateTimeOffset.UtcNow;
        var timers = await db.WorkTimers.Where(t => t.ItemId == id).ToListAsync();
        var assignees = await db.ItemAssignees.Where(a => a.ItemId == id).Select(a => a.UserId).ToListAsync();
        var userIds = timers.Select(t => t.UserId).Concat(assignees).Distinct().ToList();
        var names = await db.Users.Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name);

        var people = userIds.Select(uid =>
        {
            var mine = timers.Where(t => t.UserId == uid).ToList();
            var seconds = mine.Sum(t => Math.Max(0, (long)((t.StoppedAt ?? now) - t.StartedAt).TotalSeconds));
            return new PersonTime(uid, names.GetValueOrDefault(uid, "Former member"), seconds, mine.Count,
                mine.Any(t => t.StoppedAt == null));
        })
        .OrderBy(p => p.Name).ToList();

        var myOpen = timers.FirstOrDefault(t => t.UserId == me!.Id && t.StoppedAt == null);
        var isAssigned = assignees.Contains(me!.Id);
        return Results.Ok(new
        {
            canStart = isAssigned && !ItemStatus.IsResolved(item.Status),
            myRunningSince = myOpen?.StartedAt,
            totalSeconds = people.Sum(p => p.Seconds),
            people,
        });
    }

    private static async Task<IResult> Start(Guid id, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.EditWork);
        if (deny is not null) return deny;

        var item = await db.Items.FirstOrDefaultAsync(i => i.Id == id);
        if (item is null) return Results.NotFound();
        if (ItemStatus.IsResolved(item.Status))
            return Results.BadRequest(new { error = "This work is finished, so its timer is closed." });
        if (!await db.ItemAssignees.AnyAsync(a => a.ItemId == id && a.UserId == me!.Id))
            return Results.BadRequest(new { error = "Only someone assigned to this work can start its timer." });

        var running = await db.WorkTimers.Where(t => t.UserId == me!.Id && t.StoppedAt == null)
            .Select(t => new { t.ItemId }).FirstOrDefaultAsync();
        if (running is not null)
        {
            if (running.ItemId == id)
                return Results.BadRequest(new { error = "Your timer is already running on this work." });
            var other = await db.Items.Where(i => i.Id == running.ItemId).Select(i => i.Title).FirstOrDefaultAsync();
            return Results.BadRequest(new { error = $"Stop your running timer on \"{other}\" first. Only one timer can run at a time." });
        }

        var now = DateTimeOffset.UtcNow;
        db.WorkTimers.Add(new WorkTimer { ItemId = id, UserId = me!.Id, StartedAt = now });
        Common.Audit(db, ctx, me.Id, "timer.started", "item", id.ToString(), item.Title);
        await db.SaveChangesAsync();
        return Results.Ok(new { ok = true, startedAt = now });
    }

    private static async Task<IResult> Stop(Guid id, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.EditWork);
        if (deny is not null) return deny;

        var open = await db.WorkTimers.FirstOrDefaultAsync(t => t.ItemId == id && t.UserId == me!.Id && t.StoppedAt == null);
        if (open is null) return Results.BadRequest(new { error = "Your timer is not running on this work." });

        var now = DateTimeOffset.UtcNow;
        open.StoppedAt = now;
        open.StopReason = "Stopped by the developer";
        var title = await db.Items.Where(i => i.Id == id).Select(i => i.Title).FirstOrDefaultAsync() ?? "";
        Common.Audit(db, ctx, me!.Id, "timer.stopped", "item", id.ToString(), title);
        await db.SaveChangesAsync();
        return Results.Ok(new { ok = true, stoppedAt = now });
    }
}

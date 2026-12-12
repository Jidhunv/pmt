using DailyTracker.Api.Config;
using DailyTracker.Api.Data;
using DailyTracker.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace DailyTracker.Api.Endpoints;

// Time spent on work. Starting a task starts its timer, and a person has one timer running at a time: starting
// another task pauses the first. The timer counts down from the estimate and goes negative when the work runs over.
public static class TimerEndpoints
{
    public sealed record PersonTime(Guid UserId, string Name, long Seconds, int Sessions, bool Running);
    public sealed record CorrectRequest(string? Time);

    // The running timer asks "still working?" every two hours. An unanswered check does not stop the timer: it is
    // shown again every two hours. The timer stops at the end of the day it started (CloseDay), or when its owner signs out.
    public static readonly TimeSpan CheckEvery = TimeSpan.FromHours(2);
    // WarnedAt is when the person was last warned (null until the first warning); the next warning is two hours later.
    public sealed record TimerCheck(Guid ItemId, DateTimeOffset DueAt, DateTimeOffset? WarnedAt);
    public sealed record TimerCheckRequest(bool? Continue);

    public static void MapTimerEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api").RequireAuthorization();
        api.MapGet("/items/{id:guid}/timer", GetTimer);
        api.MapPost("/items/{id:guid}/timer/start", Start);
        api.MapPost("/items/{id:guid}/timer/stop", Stop);
        api.MapPost("/items/{id:guid}/timer/correct", Correct);
        api.MapPost("/timers/check", AnswerCheck);
    }

    // The state of this person's running timer against its two-hour check. When the check is due and has not been
    // shown yet, or was last shown two or more hours ago, it is recorded as a warning now. Nothing is stopped here:
    // a timer runs until the person stops it, signs out, or its day ends (see CloseDay). Returns null when nothing is running.
    public static async Task<TimerCheck?> EnforceCheck(AppDbContext db, Guid userId, DateTimeOffset now)
    {
        var timer = await db.WorkTimers.FirstOrDefaultAsync(t => t.UserId == userId && t.StoppedAt == null);
        if (timer is null) return null;

        var due = (timer.CheckedAt ?? timer.StartedAt) + CheckEvery;
        if (now >= due && (timer.PromptedAt is null || now >= timer.PromptedAt.Value + CheckEvery))
        {
            timer.PromptedAt = now;
            await db.SaveChangesAsync();
        }
        return new TimerCheck(timer.ItemId, due, timer.PromptedAt);
    }

    // The person answers the check: "continue" starts the next two hours; "stop" stops the timer now.
    private static async Task<IResult> AnswerCheck(TimerCheckRequest req, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.EditWork);
        if (deny is not null) return deny;

        var now = DateTimeOffset.UtcNow;
        var timer = await db.WorkTimers.FirstOrDefaultAsync(t => t.UserId == me!.Id && t.StoppedAt == null);
        if (timer is not null)
        {
            if (req.Continue == true)
            {
                timer.CheckedAt = now;
                timer.PromptedAt = null; // the next check is two hours from now
            }
            else if (req.Continue == false)
            {
                timer.StoppedAt = now > timer.StartedAt ? now : timer.StartedAt;
                timer.StopReason = "Stopped by the person at the two-hour check.";
            }
        }
        await db.SaveChangesAsync(); // save the answer first, so the check below reads the timer as it now is
        var check = await EnforceCheck(db, me!.Id, now); // a plain check-in only starts or closes the window
        return Results.Ok(new { running = check is not null, check });
    }

    // Stops every open timer on this work. Called when the work moves on, is finished, accepted, released or kept aside.
    public static async Task StopRunning(AppDbContext db, Guid itemId, DateTimeOffset at, string reason) =>
        Close(await db.WorkTimers.Where(t => t.ItemId == itemId && t.StoppedAt == null).ToListAsync(), at, reason);

    // Closes timers that were left running from an earlier day, at 23:59 of the day they started, so the night is never
    // counted as work. The person can correct the stop time afterwards. Used by the sign-in path and the timer sweep.
    public static void CloseDay(AppDbContext db, IEnumerable<WorkTimer> timers, AttendanceRules rules)
    {
        foreach (var t in timers)
        {
            var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(t.StartedAt, rules.Zone).DateTime);
            var end = Services.Insights.DayStartUtc(day.AddDays(1), rules.Zone).AddMinutes(-1);
            t.StoppedAt = end > t.StartedAt ? end : t.StartedAt;
            t.StopReason = "Closed automatically at the end of the day";
            t.AutoClosed = true;
        }
    }

    // Stops whatever this person has running.
    public static async Task StopMine(AppDbContext db, Guid userId, DateTimeOffset at, string reason) =>
        Close(await db.WorkTimers.Where(t => t.UserId == userId && t.StoppedAt == null).ToListAsync(), at, reason);

    private static void Close(List<WorkTimer> open, DateTimeOffset at, string reason)
    {
        foreach (var t in open)
        {
            t.StoppedAt = at > t.StartedAt ? at : t.StartedAt;
            t.StopReason = reason;
        }
    }

    // Starts this person's timer if they are assigned to the work, pausing anything else they had running.
    // Returns false when they are not assigned. The item also joins their list for today.
    public static async Task<bool> TryStart(AppDbContext db, WorkItem item, Guid userId, DateTimeOffset now, AttendanceRules rules)
    {
        if (!await db.ItemAssignees.AnyAsync(a => a.ItemId == item.Id && a.UserId == userId)) return false;
        // Anything left over from an earlier day is closed at the end of that day first, not now.
        await Common.CloseStaleSessions(db, rules);
        var open = (await db.WorkTimers.Where(t => t.UserId == userId && t.StoppedAt == null).ToListAsync())
            .Where(t => t.StoppedAt is null).ToList();
        if (!open.Any(t => t.ItemId == item.Id))
            db.WorkTimers.Add(new WorkTimer { ItemId = item.Id, UserId = userId, StartedAt = now });
        Close(open.Where(t => t.ItemId != item.Id).ToList(), now, "Switched to other work");

        item.OnHoldSince = null;
        item.HoldReason = "";
        var today = Common.Today(rules);
        if (!await db.DayPlans.AnyAsync(p => p.UserId == userId && p.Date == today && p.ItemId == item.Id))
            db.DayPlans.Add(new DayPlan { UserId = userId, Date = today, ItemId = item.Id, AddedAt = now });
        return true;
    }

    private static async Task<IResult> GetTimer(Guid id, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.ViewTeam);
        if (deny is not null) return deny;
        if (await SelfScope.HidesItem(db, me!, id)) return Results.NotFound();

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
            return new PersonTime(uid, names.GetValueOrDefault(uid, "Former member"), WorkTime.Seconds(mine, now), mine.Count,
                mine.Any(t => t.StoppedAt == null));
        })
        .OrderBy(p => p.Name).ToList();

        var myOpen = timers.FirstOrDefault(t => t.UserId == me!.Id && t.StoppedAt == null);
        var total = people.Sum(p => p.Seconds);
        return Results.Ok(new
        {
            canStart = assignees.Contains(me!.Id) && !ItemStatus.IsResolved(item.Status),
            myRunningSince = myOpen?.StartedAt,
            totalSeconds = total,
            estimateMinutes = item.EstimateMinutes,
            remainingSeconds = WorkTime.RemainingSeconds(item.EstimateMinutes, total),
            people,
        });
    }

    // Starting the timer is starting the work: an item that nobody had begun moves into development.
    private static async Task<IResult> Start(Guid id, HttpContext ctx, AppDbContext db, AttendanceRules rules)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.EditWork);
        if (deny is not null) return deny;
        if (await SelfScope.HidesItem(db, me!, id)) return Results.NotFound();

        var item = await db.Items.FirstOrDefaultAsync(i => i.Id == id);
        if (item is null) return Results.NotFound();
        if (ItemStatus.IsResolved(item.Status))
            return Results.BadRequest(new { error = "This work is finished, so its timer is closed." });

        var now = DateTimeOffset.UtcNow;
        if (!await TryStart(db, item, me!.Id, now, rules))
            return Results.BadRequest(new { error = "Only someone assigned to this work can start its timer." });
        if (item.Status == ItemStatus.Open)
        {
            WorkEndpoints.Record(db, item, WorkflowKinds.Started, me.Id, now);
            WorkEndpoints.ApplyStep(item, WorkflowKinds.Started, now);
        }
        Common.Audit(db, ctx, me.Id, "timer.started", "item", id.ToString());
        await db.SaveChangesAsync();
        return Results.Ok(new { ok = true, startedAt = now });
    }

    private static async Task<IResult> Stop(Guid id, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.EditWork);
        if (deny is not null) return deny;
        if (await SelfScope.HidesItem(db, me!, id)) return Results.NotFound();

        var open = await db.WorkTimers.Where(t => t.ItemId == id && t.UserId == me!.Id && t.StoppedAt == null).ToListAsync();
        if (open.Count == 0) return Results.BadRequest(new { error = "Your timer is not running on this work." });

        var now = DateTimeOffset.UtcNow;
        Close(open, now, "Paused");
        Common.Audit(db, ctx, me!.Id, "timer.stopped", "item", id.ToString());
        await db.SaveChangesAsync();
        return Results.Ok(new { ok = true, stoppedAt = now });
    }

    // A timer that was forgotten overnight was closed at 23:59. Its owner can give the time they really stopped.
    // Only those timers can be corrected, and only to an earlier time, so recorded time cannot be added this way.
    private static async Task<IResult> Correct(Guid id, CorrectRequest req, HttpContext ctx, AppDbContext db, AttendanceRules rules)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.EditWork);
        if (deny is not null) return deny;
        if (await SelfScope.HidesItem(db, me!, id)) return Results.NotFound();

        var timer = await db.WorkTimers.Where(t => t.ItemId == id && t.UserId == me!.Id && t.AutoClosed)
            .OrderBy(t => t.StartedAt).FirstOrDefaultAsync();
        if (timer is null) return Results.NotFound();
        if (!TimeOnly.TryParseExact(req.Time, "HH:mm", out var time))
            return Results.BadRequest(new { error = "Enter the time you stopped, for example 18:30." });

        var started = TimeZoneInfo.ConvertTime(timer.StartedAt, rules.Zone).DateTime;
        var local = DateOnly.FromDateTime(started).ToDateTime(time, DateTimeKind.Unspecified);
        // The start time is shown in minutes, so stopping in the same minute is accepted as no time at all.
        if (local < started && local >= started.AddMinutes(-1)) local = started;
        var stopped = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), rules.Zone), TimeSpan.Zero);
        if (stopped < timer.StartedAt || stopped > timer.StoppedAt)
            return Results.BadRequest(new { error = $"The time must be after you started, {started:HH:mm}." });

        timer.StoppedAt = stopped;
        timer.AutoClosed = false;
        timer.StopReason = "Stop time corrected by the person";
        Common.Audit(db, ctx, me!.Id, "timer.corrected", "item", id.ToString(), $"stopped at {stopped:u}");
        await db.SaveChangesAsync();
        return Results.Ok(new { ok = true });
    }
}

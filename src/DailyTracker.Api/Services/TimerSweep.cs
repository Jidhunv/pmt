using DailyTracker.Api.Config;
using DailyTracker.Api.Data;
using DailyTracker.Api.Endpoints;
using Microsoft.EntityFrameworkCore;

namespace DailyTracker.Api.Services;

// Closes work timers that were left running past the end of their day. Before this, the close only happened when
// someone next signed in or used a timer, so a timer left running could show as running for weeks.
// A timer runs for one sitting. Signing out stops it, and starting again on the same day adds a new run to that day's
// total. The next day counts from zero again.
public sealed class TimerSweep(IServiceScopeFactory scopes, AttendanceRules rules, ILogger<TimerSweep> log) : BackgroundService
{
    private static readonly TimeSpan Every = TimeSpan.FromMinutes(5);

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        // The first sweep waits one period, so it never runs before the database is migrated at startup.
        using var timer = new PeriodicTimer(Every);
        while (await timer.WaitForNextTickAsync(stop))
        {
            try { await SweepOnce(stop); }
            catch (Exception ex) when (ex is not OperationCanceledException) { log.LogWarning(ex, "Timer sweep failed; it will try again."); }
        }
    }

    public async Task SweepOnce(CancellationToken stop)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var today = Common.Today(rules);
        var todayStart = Insights.DayStartUtc(today, rules.Zone);
        var stale = await db.WorkTimers.Where(t => t.StoppedAt == null && t.StartedAt < todayStart).ToListAsync(stop);
        if (stale.Count > 0)
        {
            TimerEndpoints.CloseDay(db, stale, rules);
            await db.SaveChangesAsync(stop);
            log.LogInformation("Closed {Count} timer(s) left running past their day.", stale.Count);
        }

        // Timers whose owner is away still get their two-hour warning recorded, so it is shown when they return.
        // A missed warning does not stop a timer; only the end of the day does.
        var owners = await db.WorkTimers.Where(t => t.StoppedAt == null).Select(t => t.UserId).Distinct().ToListAsync(stop);
        var now = DateTimeOffset.UtcNow;
        foreach (var owner in owners) await TimerEndpoints.EnforceCheck(db, owner, now);
    }
}

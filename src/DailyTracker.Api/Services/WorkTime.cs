using DailyTracker.Api.Data;

namespace DailyTracker.Api.Services;

// Arithmetic on work timers: time spent, time left against the estimate, and efficiency.
public static class WorkTime
{
    public static long Seconds(IEnumerable<WorkTimer> timers, DateTimeOffset now) =>
        Seconds(timers, DateTimeOffset.MinValue, DateTimeOffset.MaxValue, now);

    // Only the part of each timer inside the period counts, so a timer across midnight is split between the days.
    public static long Seconds(IEnumerable<WorkTimer> timers, DateTimeOffset from, DateTimeOffset to, DateTimeOffset now)
    {
        long total = 0;
        foreach (var t in timers)
        {
            var start = t.StartedAt > from ? t.StartedAt : from;
            var end = t.StoppedAt ?? now;
            if (end > to) end = to;
            if (end > start) total += (long)(end - start).TotalSeconds;
        }
        return total;
    }

    // Negative once the work has gone past its estimate. Null when nobody estimated it.
    public static long? RemainingSeconds(int? estimateMinutes, long spentSeconds) =>
        estimateMinutes is { } m ? m * 60L - spentSeconds : null;

    // Estimated time as a percentage of the time taken: 100 is exactly on estimate, above is faster, below is slower.
    public static double? EfficiencyPct(long estimateSeconds, long spentSeconds) =>
        estimateSeconds <= 0 || spentSeconds <= 0 ? null : Math.Round(100.0 * estimateSeconds / spentSeconds, 0);
}

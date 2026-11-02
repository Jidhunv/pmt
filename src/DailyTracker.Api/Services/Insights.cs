using DailyTracker.Api.Data;

namespace DailyTracker.Api.Services;

public sealed record PersonInsight(
    Guid UserId,
    string Name,
    int WorkingDays,
    int PresentDays,
    int LateDays,
    double AttendancePct,
    decimal Hours,
    decimal HoursPerPresentDay,
    int DaysWithoutLog,
    int ItemsFinished,
    int BugsFixed,
    int PointsDelivered,
    double? OnTimePct,
    int Reworked,
    int Blockers,
    int OpenItems,
    int OverdueItems,
    double PresentationPct,
    IReadOnlyList<string> Observations);

public sealed record DayPoint(string Date, decimal Hours, int Finished);

public sealed record ShareRow(string Label, decimal Hours);

// Measures of each person's work over a period. Every figure comes from a logged entry or a recorded step.
// There is deliberately no single productivity score: a blend would hide what actually changed.
public static class Insights
{
    // The morning meeting looks back at the last working day: Friday when it is Saturday, Sunday or Monday.
    public static DateOnly PreviousWorkingDay(DateOnly today)
    {
        var day = today.AddDays(-1);
        while (day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) day = day.AddDays(-1);
        return day;
    }

    public static DateTimeOffset DayStartUtc(DateOnly date, TimeZoneInfo zone) =>
        new(TimeZoneInfo.ConvertTimeToUtc(date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified), zone), TimeSpan.Zero);

    // What a supervisor should raise about one person's day.
    public static List<string> TalkingPoints(string status, int entries, int blockers, int overdue, bool presented)
    {
        var points = new List<string>();
        if (status == "absent") points.Add("No attendance recorded");
        else if (status == "late") points.Add("Started late");
        if (entries == 0 && status != "absent") points.Add("Present, but nothing logged");
        if (blockers > 0) points.Add($"{blockers} blocker(s) to clear");
        if (overdue > 0) points.Add($"{overdue} overdue item(s)");
        if (entries > 0 && !presented) points.Add("Day not presented");
        return points;
    }

    public static IReadOnlyList<PersonInsight> People(
        IReadOnlyList<StaffRow> staff,
        IReadOnlyList<LogEntry> logs,
        IReadOnlyList<WorkItem> items,
        IReadOnlyList<ItemAssignee> assignees,
        IReadOnlyList<WorkflowEvent> events,
        DateOnly from,
        DateOnly to,
        DateOnly today,
        TimeZoneInfo zone)
    {
        var itemIdsByUser = assignees.ToLookup(a => a.UserId, a => a.ItemId);
        DateOnly LocalDate(DateTimeOffset at) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(at, zone).DateTime);

        return staff.Select(s =>
        {
            var mineIds = itemIdsByUser[s.UserId].ToHashSet();
            var mine = items.Where(i => mineIds.Contains(i.Id)).ToList();
            // Shared work counts in full for each person on it.
            var finished = mine.Where(i => ItemStatus.IsResolved(i.Status) && i.FixedAt is { } f && LocalDate(f) >= from && LocalDate(f) <= to).ToList();
            var dated = finished.Where(i => i.DueDate is not null).ToList();
            double? onTime = dated.Count == 0
                ? null
                : Math.Round(100.0 * dated.Count(i => LocalDate(i.FixedAt!.Value) <= i.DueDate) / dated.Count, 1);
            var open = mine.Where(i => !ItemStatus.IsResolved(i.Status)).ToList();
            var overdue = open.Count(i => i.DueDate is { } d && d < today);
            var reworked = events.Count(e => e.Kind == WorkflowKinds.Reworked && mineIds.Contains(e.ItemId));
            var loggedDays = logs.Where(l => l.UserId == s.UserId).Select(l => l.Date).Distinct().Count();
            var daysWithoutLog = Math.Max(0, s.PresentDays - loggedDays);

            var observations = new List<string>();
            if (s.WorkingDays > 0 && s.AttendancePct < 80) observations.Add($"Attendance is {s.AttendancePct}%.");
            if (s.PresentDays > 0 && s.LateDays * 2 > s.PresentDays) observations.Add("Late on more than half of the days present.");
            if (daysWithoutLog > 0) observations.Add($"Present on {daysWithoutLog} day(s) with nothing logged.");
            if (overdue > 0) observations.Add($"{overdue} open item(s) past their due date.");
            if (s.BlockerEntries > 0) observations.Add($"Raised {s.BlockerEntries} blocker(s).");
            if (finished.Count > 0 && reworked * 2 > finished.Count) observations.Add("High rework compared with items finished.");
            if (onTime < 70) observations.Add($"{onTime}% of dated items were finished on time.");
            if (s.Hours > 0 && finished.Count == 0) observations.Add("Hours logged, but no item finished in this period.");

            return new PersonInsight(
                s.UserId, s.Name, s.WorkingDays, s.PresentDays, s.LateDays, s.AttendancePct, s.Hours,
                s.PresentDays == 0 ? 0 : Math.Round(s.Hours / s.PresentDays, 1),
                daysWithoutLog,
                finished.Count,
                finished.Count(i => i.Type == ItemTypes.Bug),
                finished.Sum(i => i.StoryPoints ?? 0),
                onTime,
                reworked,
                s.BlockerEntries,
                open.Count,
                overdue,
                s.PresentationPct,
                observations);
        }).OrderByDescending(p => p.ItemsFinished).ThenByDescending(p => p.Hours).ThenBy(p => p.Name).ToList();
    }

    public static IReadOnlyList<DayPoint> Days(
        IReadOnlyList<LogEntry> logs, IReadOnlyList<WorkItem> finishedItems, DateOnly from, DateOnly to, TimeZoneInfo zone)
    {
        var finishedByDay = finishedItems.GroupBy(i => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(i.FixedAt!.Value, zone).DateTime))
            .ToDictionary(g => g.Key, g => g.Count());
        var points = new List<DayPoint>();
        for (var d = from; d <= to; d = d.AddDays(1))
            points.Add(new DayPoint(d.ToString("yyyy-MM-dd"), logs.Where(l => l.Date == d).Sum(l => l.Hours), finishedByDay.GetValueOrDefault(d)));
        return points;
    }

    public static IReadOnlyList<ShareRow> Shares(IEnumerable<(string Label, decimal Hours)> rows) =>
        rows.GroupBy(r => r.Label).Select(g => new ShareRow(g.Key, g.Sum(r => r.Hours)))
            .Where(r => r.Hours > 0).OrderByDescending(r => r.Hours).ToList();
}

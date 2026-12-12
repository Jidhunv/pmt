using DailyTracker.Api.Data;

namespace DailyTracker.Api.Services;

public sealed record AttendanceDay(
    Guid UserId,
    string Status,                 // present | late | absent
    DateTimeOffset? FirstLogin,
    DateTimeOffset? LastLogout,
    bool StillLoggedIn,
    Guid? OpenSessionId,
    int Minutes);

public sealed record StaffRow(
    Guid UserId,
    string Name,
    int WorkingDays,
    int PresentDays,
    int LateDays,
    double AttendancePct,
    decimal Hours,
    int Entries,
    int BugFixEntries,
    int TasksDone,
    int FeaturesTouched,
    int PresentedDays,
    double PresentationPct,
    int BlockerEntries);

public sealed record BugSummary(
    int Total,
    int Open,
    int Resolved,
    double? MeanHoursToFix,
    IReadOnlyDictionary<string, int> OpenBySeverity,
    IReadOnlyList<WorkItem> OpenCritical);

public sealed record FeatureStatusRow(
    Guid FeatureId,
    string Title,
    Guid? ProjectId,
    string Status,
    int Bugs,
    int BugsOpen,
    int BugsFixed,
    double PercentFixed);

// One step of a task's life: how long it lasted before the next step, measured from its timestamp.
public sealed record PhaseRow(string Kind, string Label, DateTimeOffset At, string Note, double? MinutesToNext);

public static class Calc
{
    // Attendance comes only from login and logout events. A day's status uses the first login;
    // minutes are the total of all that day's sessions.
    public static AttendanceDay Attendance(
        Guid userId,
        IReadOnlyList<AttendanceSession> sessions,
        DateOnly date,
        DateOnly today,
        DateTimeOffset now,
        TimeZoneInfo tz,
        TimeOnly lateAfter)
    {
        var mine = sessions.Where(s => s.UserId == userId && s.Date == date).OrderBy(s => s.LoginAt).ToList();
        if (mine.Count == 0)
            return new AttendanceDay(userId, "absent", null, null, false, null, 0);

        var first = mine[0].LoginAt;
        var logouts = mine.Where(s => s.LogoutAt.HasValue).Select(s => s.LogoutAt!.Value).OrderBy(x => x).ToList();
        var open = mine.FirstOrDefault(s => !s.LogoutAt.HasValue);

        double minutes = 0;
        foreach (var s in mine)
        {
            var end = s.LogoutAt ?? (date == today ? now : s.LoginAt);
            minutes += Math.Max(0, (end - s.LoginAt).TotalMinutes);
        }

        var localFirst = TimeZoneInfo.ConvertTime(first, tz).TimeOfDay;
        var status = localFirst > lateAfter.ToTimeSpan() ? "late" : "present";

        return new AttendanceDay(
            userId,
            status,
            first,
            logouts.Count == 0 ? null : logouts[^1],
            open is not null,
            open?.Id,
            (int)Math.Round(minutes));
    }

    // Business days (Mon-Fri) between two dates, inclusive.
    public static int WorkingDays(DateOnly from, DateOnly to)
    {
        var count = 0;
        for (var d = from; d <= to; d = d.AddDays(1))
            if (d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday)) count++;
        return count;
    }

    public static IReadOnlyList<StaffRow> Staff(
        IEnumerable<AppUser> users,
        IReadOnlyList<AttendanceSession> sessions,
        IReadOnlyList<LogEntry> logs,
        IReadOnlyList<WorkItem> items,
        IReadOnlyList<ItemAssignee> assignees,
        IReadOnlyList<PresentationRecord> presentations,
        DateOnly from,
        DateOnly to,
        DateOnly today,
        DateTimeOffset now,
        TimeZoneInfo tz,
        TimeOnly lateAfter)
    {
        var working = WorkingDays(from, to);
        var itemById = items.ToDictionary(i => i.Id);

        return users.Where(u => u.IsActive && u.Role != BuiltInRoles.Customer).Select(u =>
        {
            var presentDates = sessions.Where(s => s.UserId == u.Id && s.Date >= from && s.Date <= to)
                .Select(s => s.Date).Distinct().ToList();
            var late = presentDates.Count(d => Attendance(u.Id, sessions, d, today, now, tz, lateAfter).Status == "late");

            var userLogs = logs.Where(l => l.UserId == u.Id && l.Date >= from && l.Date <= to).ToList();
            var myTasks = assignees.Where(a => a.UserId == u.Id).Select(a => a.ItemId).ToHashSet();
            var tasksDone = items.Count(i => i.Type == ItemTypes.Task && myTasks.Contains(i.Id) && ItemStatus.IsResolved(i.Status));
            var presentedDays = presentations.Count(p => p.UserId == u.Id && p.Date >= from && p.Date <= to);
            var touched = userLogs.Where(l => l.ItemId.HasValue).Select(l => l.ItemId!.Value).Distinct()
                .Count(id => itemById.TryGetValue(id, out var it) && it.Type == ItemTypes.Feature);

            return new StaffRow(
                u.Id,
                u.Name,
                working,
                presentDates.Count,
                late,
                working == 0 ? 0 : Math.Round(100.0 * presentDates.Count / working, 1),
                userLogs.Sum(l => l.Hours),
                userLogs.Count,
                userLogs.Count(l => l.Kind == LogKinds.Fix),
                tasksDone,
                touched,
                presentedDays,
                presentDates.Count == 0 ? 0 : Math.Round(100.0 * presentedDays / presentDates.Count, 1),
                userLogs.Count(l => l.Kind == LogKinds.Blocker));
        }).OrderBy(r => r.Name).ToList();
    }

    public static BugSummary Bugs(IReadOnlyList<WorkItem> items, Guid? projectId, DateOnly from, DateOnly to)
    {
        var bugs = items.Where(i => i.Type == ItemTypes.Bug
            && (projectId is null || i.ProjectId == projectId)
            && DateOnly.FromDateTime(i.CreatedAt.UtcDateTime) >= from
            && DateOnly.FromDateTime(i.CreatedAt.UtcDateTime) <= to).ToList();

        var resolved = bugs.Where(b => ItemStatus.IsResolved(b.Status) && b.FixedAt.HasValue).ToList();
        double? mean = resolved.Count == 0
            ? null
            : Math.Round(resolved.Average(b => (b.FixedAt!.Value - b.CreatedAt).TotalHours), 1);

        var open = bugs.Where(b => !ItemStatus.IsResolved(b.Status)).ToList();
        var bySeverity = Severities.All.ToDictionary(s => s, s => open.Count(b => b.Severity == s));

        return new BugSummary(
            bugs.Count,
            open.Count,
            resolved.Count,
            mean,
            bySeverity,
            open.Where(b => b.Severity is "critical" or "high").OrderBy(b => b.CreatedAt).ToList());
    }

    // The one rule for a feature's progress, used by the Feature progress report and the project's Features tab:
    // the share of its own bugs and enhancements that are finished, to a whole percent. No bugs or enhancements is 100%.
    public static double FeatureProgress(int total, int done) => total == 0 ? 100 : Math.Round(100.0 * done / total, 0);

    public static IReadOnlyList<FeatureStatusRow> Features(IReadOnlyList<WorkItem> items, Guid? projectId)
    {
        var bugs = items.Where(i => i.Type == ItemTypes.Bug && i.ParentId.HasValue).ToLookup(i => i.ParentId!.Value);
        var enhancements = items.Where(i => i.Type == ItemTypes.Enhancement && i.ParentId.HasValue).ToLookup(i => i.ParentId!.Value);
        return items
            .Where(i => i.Type == ItemTypes.Feature && (projectId is null || i.ProjectId == projectId))
            .Select(f =>
            {
                var fb = bugs[f.Id].ToList();
                var fe = enhancements[f.Id].ToList();
                var fixedCount = fb.Count(b => ItemStatus.IsResolved(b.Status));
                var doneCount = fixedCount + fe.Count(e => ItemStatus.IsResolved(e.Status));
                return new FeatureStatusRow(
                    f.Id,
                    f.Title,
                    f.ProjectId,
                    f.Status,
                    fb.Count,
                    fb.Count - fixedCount,
                    fixedCount,
                    FeatureProgress(fb.Count + fe.Count, doneCount));
            })
            .OrderBy(r => r.Title)
            .ToList();
    }

    // Turns a task's timestamped steps into a timeline. Each step lasts until the next one.
    public static IReadOnlyList<PhaseRow> Phases(IReadOnlyList<WorkflowEvent> events)
    {
        var ordered = events.OrderBy(e => e.At).ThenBy(e => e.Id).ToList();
        var rows = new List<PhaseRow>();
        for (var i = 0; i < ordered.Count; i++)
        {
            var e = ordered[i];
            double? minutes = i + 1 < ordered.Count ? (ordered[i + 1].At - e.At).TotalMinutes : null;
            rows.Add(new PhaseRow(e.Kind, WorkflowKinds.Labels.GetValueOrDefault(e.Kind, e.Kind), e.At, e.Note, minutes));
        }
        return rows;
    }
}

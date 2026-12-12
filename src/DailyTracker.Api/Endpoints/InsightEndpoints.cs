using DailyTracker.Api.Config;
using DailyTracker.Api.Data;
using DailyTracker.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace DailyTracker.Api.Endpoints;

// The morning meeting report and productivity analytics. Both show individuals, so both follow the
// reporting line: you see yourself and everyone below you. Management report access and admins see everyone.
public static class InsightEndpoints
{
    public static void MapInsightEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api/reports").RequireAuthorization();
        api.MapGet("/morning", Morning);    // reports.team, scoped
        api.MapGet("/insights", Analytics); // reports.team, scoped
    }

    internal static async Task<List<AppUser>> PeopleInView(AppDbContext db, AppUser me)
    {
        var users = await db.Users.ToListAsync();
        // Managers, and anyone who can compare staff, see everyone. Others see their reporting line.
        var everyone = await Common.HasPermission(db, me, Perm.ReportManagement) || await Common.HasPermission(db, me, Perm.ReportCompare);
        var scope = Dashboard.Scope(me.Id, everyone, users);
        return users.Where(u => scope.Contains(u.Id) && u.IsActive && u.Role != BuiltInRoles.Customer).OrderBy(u => u.Name).ToList();
    }

    // The morning report for one day, or for a range of days (up to 31). Optionally narrowed to one person.
    // Only people the viewer can already see are ever included.
    // scope: "self" (only the viewer), "team" (the reporting line, the default), or "all" (everyone, managers only).
    private static async Task<IResult> Morning(string? date, string? from, string? to, string? userId, string? scope, HttpContext ctx, AppDbContext db, AttendanceRules rules)
    {
        var (me, deny) = await Common.Require(ctx, db, null);
        if (deny is not null) return deny;
        var canSeeOthers = await Common.HasPermission(db, me!, Perm.ReportTeam) || await Common.HasPermission(db, me!, Perm.ReportCompare);
        if (!canSeeOthers && !await Common.HasPermission(db, me!, Perm.ReportOwn))
            return Results.Json(new { error = "Your role does not allow this." }, statusCode: 403);

        var today = Common.Today(rules);
        var filter = ParsePeople(userId);
        var canSeeAll = await Common.HasPermission(db, me!, Perm.ReportManagement);
        // Someone who only has their own performance sees only themselves, whatever they ask for.
        var pool = !canSeeOthers ? MorningScope.Self : scope switch
        {
            "self" => MorningScope.Self,
            "all" when canSeeAll => MorningScope.All,
            _ => MorningScope.Team,
        };
        if (string.IsNullOrEmpty(from) && string.IsNullOrEmpty(to))
            return Results.Ok(await MorningDay(db, me!, Common.ParseDate(date, Insights.PreviousWorkingDay(today)), filter, pool, today, rules));

        var end = Common.ParseDate(to, today);
        var start = Common.ParseDate(from, end.AddDays(-6));
        if (start > end) (start, end) = (end, start);
        if (end.DayNumber - start.DayNumber > 30) start = end.AddDays(-30);
        var days = new List<object>();
        for (var d = start; d <= end; d = d.AddDays(1))
            days.Add(await MorningDay(db, me!, d, filter, pool, today, rules));
        return Results.Ok(new { from = start, to = end, days });
    }

    private enum MorningScope { Self, Team, All }

    // One day's morning report for the chosen scope, optionally narrowed to one person.
    // A comma-separated list of people. Empty or missing means everyone in the view.
    internal static HashSet<Guid>? ParsePeople(string? csv)
    {
        var ids = (csv ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(s => Guid.TryParse(s, out var g) ? g : (Guid?)null).Where(g => g is not null).Select(g => g!.Value).ToHashSet();
        return ids.Count == 0 ? null : ids;
    }

    private static async Task<object> MorningDay(AppDbContext db, AppUser me, DateOnly day, HashSet<Guid>? filter, MorningScope pool, DateOnly today, AttendanceRules rules)
    {
        var inScope = pool switch
        {
            MorningScope.Self => new List<AppUser> { me },
            MorningScope.All => await db.Users.Where(u => u.IsActive && u.Role != BuiltInRoles.Customer).OrderBy(u => u.Name).ToListAsync(),
            _ => await PeopleInView(db, me),
        };
        var people = inScope.Where(p => filter is null || filter.Contains(p.Id)).ToList();
        var ids = people.Select(p => p.Id).ToList();

        var sessions = await db.Attendance.Where(a => a.Date == day && ids.Contains(a.UserId)).ToListAsync();
        var logs = await db.Logs.Where(l => l.Date == day && ids.Contains(l.UserId)).OrderBy(l => l.CreatedAt).ToListAsync();
        var presented = await db.Presentations.Where(p => p.Date == day && ids.Contains(p.UserId)).Select(p => p.UserId).ToListAsync();
        var start = Insights.DayStartUtc(day, rules.Zone);
        var end = Insights.DayStartUtc(day.AddDays(1), rules.Zone);
        var steps = await db.WorkflowEvents
            .Where(e => e.At >= start && e.At < end && e.ActorId != null && ids.Contains(e.ActorId.Value) && e.Kind != WorkflowKinds.Assigned)
            .OrderBy(e => e.At).ToListAsync();
        var items = await db.Items.ToDictionaryAsync(i => i.Id);
        var assigned = (await db.ItemAssignees.Where(a => ids.Contains(a.UserId)).ToListAsync()).ToLookup(a => a.UserId, a => a.ItemId);
        var now = DateTimeOffset.UtcNow;

        object? Brief(Guid? id) => id is { } i && items.TryGetValue(i, out var it) ? new { it.Id, it.Type, it.Title, it.Status } : null;

        var rows = people.Select(u =>
        {
            var a = Calc.Attendance(u.Id, sessions, day, today, now, rules.Zone, rules.LateAfter);
            var mine = logs.Where(l => l.UserId == u.Id).ToList();
            var blockers = mine.Where(l => l.Kind == LogKinds.Blocker).Select(l => l.Text).ToList();
            var open = assigned[u.Id].Where(items.ContainsKey).Select(id => items[id]).Where(i => !ItemStatus.IsResolved(i.Status)).ToList();
            var overdue = open.Count(i => i.DueDate is { } d && d < today);
            var didPresent = presented.Contains(u.Id);
            return new
            {
                userId = u.Id,
                name = u.Name,
                attendance = new { a.Status, a.FirstLogin, a.LastLogout, a.Minutes },
                presented = didPresent,
                hours = mine.Sum(l => l.Hours),
                entries = mine.Select(l => new { l.Id, l.Kind, l.Hours, l.Text, item = Brief(l.ItemId) }),
                steps = steps.Where(e => e.ActorId == u.Id).Select(e => new
                {
                    label = WorkflowKinds.Labels.GetValueOrDefault(e.Kind, e.Kind),
                    e.At, e.Note, item = Brief(e.ItemId),
                }),
                blockers,
                nextUp = open.OrderBy(i => i.DueDate is null).ThenBy(i => i.DueDate).Take(8).Select(i => new
                {
                    i.Id, i.Type, i.Title, i.Status,
                    dueDate = i.DueDate?.ToString("yyyy-MM-dd"),
                    overdue = i.DueDate is { } d && d < today,
                }),
                openItems = open.Count,
                overdue,
                talkingPoints = Insights.TalkingPoints(a.Status, mine.Count, blockers.Count, overdue, didPresent),
            };
        }).ToList();

        return new
        {
            date = day.ToString("yyyy-MM-dd"),
            people = rows,
            summary = new
            {
                team = rows.Count,
                present = rows.Count(r => r.attendance.Status != "absent"),
                logged = rows.Count(r => r.entries.Any()),
                hours = rows.Sum(r => r.hours),
                blockers = rows.Sum(r => r.blockers.Count),
                overdue = rows.Sum(r => r.overdue),
            },
        };
    }

    private static async Task<IResult> Analytics(string? from, string? to, string? userId, HttpContext ctx, AppDbContext db, AttendanceRules rules)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.ReportTeam);
        if (deny is not null) return deny;

        var today = Common.Today(rules);
        var end = Common.ParseDate(to, today);
        var start = Common.ParseDate(from, end.AddDays(-29));
        if (start > end) (start, end) = (end, start);
        if (end.DayNumber - start.DayNumber > 366) start = end.AddDays(-366);

        var everyoneInView = await PeopleInView(db, me!);
        var people = everyoneInView;
        if (ParsePeople(userId) is { } chosen)
        {
            people = everyoneInView.Where(u => chosen.Contains(u.Id)).ToList();
            if (people.Count == 0) return Results.NotFound();
        }
        var ids = people.Select(p => p.Id).ToList();

        var sessions = await db.Attendance.Where(a => a.Date >= start && a.Date <= end && ids.Contains(a.UserId)).ToListAsync();
        var logs = await db.Logs.Where(l => l.Date >= start && l.Date <= end && ids.Contains(l.UserId)).ToListAsync();
        var presentations = await db.Presentations.Where(p => p.Date >= start && p.Date <= end && ids.Contains(p.UserId)).ToListAsync();
        var items = await db.Items.ToListAsync();
        var assignees = await db.ItemAssignees.Where(a => ids.Contains(a.UserId)).ToListAsync();
        var periodStart = Insights.DayStartUtc(start, rules.Zone);
        var periodEnd = Insights.DayStartUtc(end.AddDays(1), rules.Zone);
        var events = await db.WorkflowEvents.Where(e => e.At >= periodStart && e.At < periodEnd).ToListAsync();
        var projects = await db.Projects.ToDictionaryAsync(p => p.Id, p => p.Name);

        var staff = Calc.Staff(people, sessions, logs, items, assignees, presentations, start, end,
            today, DateTimeOffset.UtcNow, rules.Zone, rules.LateAfter);
        var rows = Insights.People(staff, logs, items, assignees, events, start, end, today, rules.Zone);

        var assignedIds = assignees.Select(a => a.ItemId).ToHashSet();
        var finished = items.Where(i => assignedIds.Contains(i.Id) && ItemStatus.IsResolved(i.Status)
            && i.FixedAt is { } f && f >= periodStart && f < periodEnd).ToList();
        var itemById = items.ToDictionary(i => i.Id);
        string ProjectOf(LogEntry l) =>
            l.ItemId is { } id && itemById.TryGetValue(id, out var it) && it.ProjectId is { } p
                ? projects.GetValueOrDefault(p, "Other") : "No project";

        return Results.Ok(new
        {
            from = start.ToString("yyyy-MM-dd"),
            to = end.ToString("yyyy-MM-dd"),
            choices = everyoneInView.Select(u => new { u.Id, u.Name }),
            rows,
            totals = new
            {
                people = rows.Count,
                hours = rows.Sum(r => r.Hours),
                finished = finished.Count,
                bugsFixed = finished.Count(i => i.Type == ItemTypes.Bug),
                points = finished.Sum(i => i.StoryPoints ?? 0),
                overdue = rows.Sum(r => r.OverdueItems),
                blockers = rows.Sum(r => r.Blockers),
                attendancePct = rows.Count == 0 ? 0 : Math.Round(rows.Average(r => r.AttendancePct), 1),
            },
            days = Insights.Days(logs, finished, start, end, rules.Zone),
            byKind = Insights.Shares(logs.Select(l => (l.Kind, l.Hours))),
            byProject = Insights.Shares(logs.Select(l => (ProjectOf(l), l.Hours))),
        });
    }
}

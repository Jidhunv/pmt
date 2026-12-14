using DailyTracker.Api.Config;
using DailyTracker.Api.Data;
using System.Text;
using DailyTracker.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace DailyTracker.Api.Endpoints;

// A person's working day built from their tasks: what they ticked for today, what they did last time, what needs
// attention, and, for leads and management, how the time spent compares with the estimates.
public static class MyDayEndpoints
{
    public sealed record PlanRequest(Guid? ItemId, bool? Planned);

    // The kinds of work a person picks for the day (epics and announcements are not built by one person).
    private static readonly string[] PickTypes = [ItemTypes.Feature, ItemTypes.Bug, ItemTypes.Enhancement, ItemTypes.Task, ItemTypes.Subtask, ItemTypes.Spike, ItemTypes.TechDebt];

    public static void MapMyDayEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api").RequireAuthorization();
        api.MapGet("/my-day", MyDay);
        api.MapPost("/my-day/plan", Plan);
        api.MapPost("/my-day/take", Take);
        api.MapGet("/attention", Attention);
        api.MapGet("/reports/time", TimeReport);
        api.MapGet("/my-day/tracker", Tracker);
        api.MapGet("/my-day/tracker.csv", TrackerCsv);
    }

    // ---------- Day tracker: any period, yesterday by default ----------

    public sealed record TrackerLine(Guid ItemId, string Title, string Type, string Status, string Project, Guid? ProjectId,
        int? EstimateMinutes, bool Planned, long Seconds);
    public sealed record TrackerDay(DateOnly Date, long Seconds, List<TrackerLine> Lines);
    private sealed record TrackerScope(AppUser? Subject, DateOnly Start, DateOnly End, IResult? Deny);

    // Your own record by default. A person from your view (the reporting line, or everyone for comparers) can be
    // chosen; exporting also needs the Export permission. Periods are capped at a year.
    private static async Task<TrackerScope> ResolveTrackerScope(AppDbContext db, AppUser me, Guid? person,
        string? from, string? to, bool export, AttendanceRules rules)
    {
        var end = Common.ParseDate(to, Common.Today(rules).AddDays(-1));
        var start = Common.ParseDate(from, end);
        if (start > end) (start, end) = (end, start);
        if (end.DayNumber - start.DayNumber > 366) start = end.AddDays(-366);

        var subject = me;
        if (person is { } pid && pid != me.Id)
        {
            var canSeeOthers = await Common.HasPermission(db, me, Perm.ReportTeam) || await Common.HasPermission(db, me, Perm.ReportCompare);
            var visible = canSeeOthers && (await InsightEndpoints.PeopleInView(db, me)).Any(p => p.Id == pid);
            if (!visible) return new TrackerScope(null, start, end, Results.Json(new { error = "Your role does not allow this." }, statusCode: 403));
            subject = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == pid);
            if (subject is null) return new TrackerScope(null, start, end, Results.NotFound());
        }
        if (export && !await Common.HasPermission(db, me, Perm.Export))
            return new TrackerScope(null, start, end, Results.Json(new { error = "Your role does not allow this." }, statusCode: 403));
        return new TrackerScope(subject, start, end, null);
    }

    // Each working day in the period with the items worked or ticked that day, and the time on each.
    private static async Task<List<TrackerDay>> BuildTracker(AppDbContext db, AppUser subject, DateOnly start, DateOnly end, AttendanceRules rules)
    {
        var now = DateTimeOffset.UtcNow;
        var periodStart = Insights.DayStartUtc(start, rules.Zone);
        var periodEnd = Insights.DayStartUtc(end.AddDays(1), rules.Zone);
        var timers = await db.WorkTimers.AsNoTracking()
            .Where(t => t.UserId == subject.Id && t.StartedAt < periodEnd && (t.StoppedAt == null || t.StoppedAt > periodStart)).ToListAsync();
        var plans = await db.DayPlans.AsNoTracking().Where(p => p.UserId == subject.Id && p.Date >= start && p.Date <= end).ToListAsync();
        var ids = timers.Select(t => t.ItemId).Concat(plans.Select(p => p.ItemId)).Distinct().ToList();
        var items = (await db.Items.AsNoTracking().Where(i => ids.Contains(i.Id)).ToListAsync()).ToDictionary(i => i.Id);
        var projects = await db.Projects.AsNoTracking().ToDictionaryAsync(p => p.Id, p => p.Name);
        var timersByItem = timers.ToLookup(t => t.ItemId);
        var plansByDay = plans.ToLookup(p => p.Date);

        var days = new List<TrackerDay>();
        for (var d = start; d <= end; d = d.AddDays(1))
        {
            var dayStart = Insights.DayStartUtc(d, rules.Zone);
            var dayEnd = Insights.DayStartUtc(d.AddDays(1), rules.Zone);
            var planned = plansByDay[d].Select(p => p.ItemId).ToHashSet();
            var worked = ids.Where(id => timersByItem[id].Any(t => t.StartedAt < dayEnd && (t.StoppedAt ?? now) > dayStart));
            var lines = planned.Concat(worked).Distinct().Where(items.ContainsKey).Select(id =>
            {
                var i = items[id];
                return new TrackerLine(id, i.Title, i.Type, i.Status, i.ProjectId is { } pj ? projects.GetValueOrDefault(pj, "") : "",
                    i.ProjectId, i.EstimateMinutes, planned.Contains(id), WorkTime.Seconds(timersByItem[id], dayStart, dayEnd, now));
            }).OrderByDescending(l => l.Seconds).ThenBy(l => l.Title).ToList();
            if (lines.Count == 0) continue;
            days.Add(new TrackerDay(d, lines.Sum(l => l.Seconds), lines));
        }
        return days;
    }

    private static async Task<IResult> Tracker(string? from, string? to, Guid? person, HttpContext ctx, AppDbContext db, AttendanceRules rules)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.ViewTeam);
        if (deny is not null) return deny;
        var scope = await ResolveTrackerScope(db, me!, person, from, to, false, rules);
        if (scope.Deny is not null) return scope.Deny;

        var subject = scope.Subject!;
        var days = await BuildTracker(db, subject, scope.Start, scope.End, rules);
        return Results.Ok(new
        {
            person = new { id = subject.Id, name = subject.Name },
            from = scope.Start,
            to = scope.End,
            totalSeconds = days.Sum(d => d.Seconds),
            days,
        });
    }

    private static async Task<IResult> TrackerCsv(string? from, string? to, Guid? person, HttpContext ctx, AppDbContext db, AttendanceRules rules)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.ViewTeam);
        if (deny is not null) return deny;
        var scope = await ResolveTrackerScope(db, me!, person, from, to, true, rules);
        if (scope.Deny is not null) return scope.Deny;
        var subject = scope.Subject!;

        var days = await BuildTracker(db, subject, scope.Start, scope.End, rules);
        var sb = new StringBuilder("date,person,project,work,item_type,status,planned,minutes_worked,estimate_minutes\n");
        foreach (var day in days)
            foreach (var l in day.Lines)
                sb.Append(string.Join(',',
                    ReportEndpoints.Csv(day.Date.ToString("yyyy-MM-dd")),
                    ReportEndpoints.Csv(subject.Name),
                    ReportEndpoints.Csv(l.Project),
                    ReportEndpoints.Csv(l.Title),
                    ReportEndpoints.Csv(l.Type),
                    ReportEndpoints.Csv(l.Status),
                    ReportEndpoints.Csv(l.Planned ? "yes" : "no"),
                    ReportEndpoints.Csv((l.Seconds / 60.0).ToString("0.0")),
                    ReportEndpoints.Csv(l.EstimateMinutes?.ToString() ?? ""))).Append('\n');

        Common.Audit(db, ctx, me!.Id, "export.tracker", "export", $"{scope.Start:yyyy-MM-dd}..{scope.End:yyyy-MM-dd}", $"{days.Count} days");
        await db.SaveChangesAsync();
        return Results.File(Encoding.UTF8.GetBytes(sb.ToString()), "text/csv; charset=utf-8", $"day-tracker-{scope.Start:yyyy-MM-dd}-{scope.End:yyyy-MM-dd}.csv");
    }

    // ---------- Today and yesterday ----------

    private static async Task<IResult> MyDay(HttpContext ctx, AppDbContext db, AttendanceRules rules)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.ViewTeam);
        if (deny is not null) return deny;
        await Common.CloseStaleSessions(db, rules);
        await db.SaveChangesAsync();

        var now = DateTimeOffset.UtcNow;
        var today = Common.Today(rules);
        var todayStart = Insights.DayStartUtc(today, rules.Zone);
        var mine = await db.WorkTimers.AsNoTracking().Where(t => t.UserId == me!.Id).ToListAsync();
        DateOnly DayOf(DateTimeOffset at) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(at, rules.Zone).DateTime);

        // "Yesterday" is the last day this person planned or timed work, so Monday shows Friday.
        var lastPlan = await db.DayPlans.Where(p => p.UserId == me!.Id && p.Date < today).MaxAsync(p => (DateOnly?)p.Date);
        var lastTimer = mine.Where(t => t.StartedAt < todayStart).Select(t => (DateOnly?)DayOf(t.StartedAt)).Max();
        var last = new[] { lastPlan, lastTimer }.Max() ?? Insights.PreviousWorkingDay(today);
        var lastStart = Insights.DayStartUtc(last, rules.Zone);
        var lastEnd = Insights.DayStartUtc(last.AddDays(1), rules.Zone);

        var planned = await db.DayPlans.Where(p => p.UserId == me!.Id && (p.Date == today || p.Date == last)).OrderBy(p => p.AddedAt).ToListAsync();
        var todayIds = planned.Where(p => p.Date == today).Select(p => p.ItemId).ToList();
        var lastIds = planned.Where(p => p.Date == last).Select(p => p.ItemId)
            .Concat(mine.Where(t => t.StartedAt < lastEnd && (t.StoppedAt ?? now) > lastStart).Select(t => t.ItemId)).Distinct().ToList();

        var assigned = await db.ItemAssignees.Where(a => a.UserId == me!.Id).Select(a => a.ItemId).ToListAsync();
        // What can be picked for today: open features, bugs, enhancements and tasks that are either yours or nobody's.
        // Ticking an unassigned one assigns it to you.
        var openIds = await db.Items.AsNoTracking()
            .Where(i => PickTypes.Contains(i.Type) && (i.Status == ItemStatus.Open || i.Status == ItemStatus.InProgress))
            .Select(i => i.Id).ToListAsync();
        // Everything given for testing (sandbox and testing), so any tester can see the whole list that needs checking.
        var testIds = await db.Items.AsNoTracking()
            .Where(i => (i.Status == ItemStatus.ReadyForTest || i.Status == ItemStatus.InTest)
                && i.Type != ItemTypes.Epic && i.Type != ItemTypes.Announcement)
            .Select(i => i.Id).ToListAsync();
        var poolAssignees = (await db.ItemAssignees.AsNoTracking().Where(a => openIds.Contains(a.ItemId)).ToListAsync())
            .ToLookup(a => a.ItemId, a => a.UserId);
        var pickable = openIds.Where(id => assigned.Contains(id) || !poolAssignees[id].Any()).ToList();
        var wanted = assigned.Concat(pickable).Concat(testIds).Concat(todayIds).Concat(lastIds).Concat(mine.Where(t => t.AutoClosed).Select(t => t.ItemId)).Distinct().ToList();
        var items = (await db.Items.AsNoTracking().Where(i => wanted.Contains(i.Id)).ToListAsync()).ToDictionary(i => i.Id);
        var timers = mine.ToLookup(t => t.ItemId);

        object Row(Guid id, DateTimeOffset from, DateTimeOffset to) => new
        {
            itemId = id,
            daySeconds = WorkTime.Seconds(timers[id], from, to, now),
            mySeconds = WorkTime.Seconds(timers[id], now),
            running = timers[id].Any(t => t.StoppedAt == null),
        };

        // Still open and not ticked for today: the last day's unfinished work first, then by due date.
        // Announcements and epics are not work a person sits down to do.
        // Carried over first (open work from the last day), then yours, then unassigned, then by due date.
        var choose = pickable.Where(id => items.TryGetValue(id, out var i) && !ItemStatus.IsResolved(i.Status) && !todayIds.Contains(id))
            .OrderBy(id => items[id].OnHoldSince is not null).ThenBy(id => !lastIds.Contains(id))
            .ThenBy(id => !assigned.Contains(id)).ThenBy(id => items[id].DueDate ?? DateOnly.MaxValue)
            .Select(id => new { itemId = id, carriedOver = lastIds.Contains(id), mine = assigned.Contains(id), mySeconds = WorkTime.Seconds(timers[id], now) }).ToList();

        // Mine first, then the sandbox, then testing, then by due date.
        var toTest = testIds.Where(items.ContainsKey)
            .OrderBy(id => !assigned.Contains(id)).ThenBy(id => items[id].Status == ItemStatus.ReadyForTest ? 0 : 1)
            .ThenBy(id => items[id].DueDate ?? DateOnly.MaxValue)
            .Select(id => new { itemId = id, mine = assigned.Contains(id) }).ToList();

        var forgotten = mine.Where(t => t.AutoClosed && items.ContainsKey(t.ItemId)).OrderBy(t => t.StartedAt).Select(t => new
        {
            itemId = t.ItemId, title = items[t.ItemId].Title, t.StartedAt, date = DayOf(t.StartedAt),
        }).ToList();

        return Results.Ok(new
        {
            today,
            yesterday = last,
            todaySeconds = WorkTime.Seconds(mine, todayStart, DateTimeOffset.MaxValue, now),
            yesterdaySeconds = WorkTime.Seconds(mine, lastStart, lastEnd, now),
            plan = todayIds.Where(items.ContainsKey).Select(id => Row(id, todayStart, DateTimeOffset.MaxValue)),
            last = lastIds.Where(items.ContainsKey).Select(id => Row(id, lastStart, lastEnd)),
            choose,
            toTest,
            forgotten,
        });
    }

    // Ticking a task puts it on today's list. Unticking takes it off; time already recorded stays.
    private static async Task<IResult> Plan(PlanRequest req, HttpContext ctx, AppDbContext db, AttendanceRules rules)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.LogWork);
        if (deny is not null) return deny;
        if (req.ItemId is not { } itemId)
            return Results.BadRequest(new { error = "Choose a task first." });

        // Ticking work nobody has takes it on for you. Work that belongs to someone else stays theirs.
        var now = DateTimeOffset.UtcNow;
        var assignees = await db.ItemAssignees.Where(a => a.ItemId == itemId).Select(a => a.UserId).ToListAsync();
        var isMine = assignees.Contains(me!.Id);
        if (req.Planned != false && !isMine)
        {
            if (assignees.Count > 0)
                return Results.BadRequest(new { error = "This is already assigned to someone else. Ask them or your supervisor to reassign it." });
            var item = await db.Items.FirstOrDefaultAsync(i => i.Id == itemId);
            if (item is null) return Results.NotFound();
            WorkEndpoints.AddAssignee(db, item, me.Id, me.Id, now);
            WorkEndpoints.Record(db, item, WorkflowKinds.Assigned, me.Id, now, $"Taken on by {me.Name} for today");
            Common.Audit(db, ctx, me.Id, "item.assigned", "item", itemId.ToString(), "taken on for today");
        }

        var today = Common.Today(rules);
        var row = await db.DayPlans.FirstOrDefaultAsync(p => p.UserId == me!.Id && p.Date == today && p.ItemId == itemId);
        if (req.Planned != false && row is null)
            db.DayPlans.Add(new DayPlan { UserId = me!.Id, Date = today, ItemId = itemId, AddedAt = DateTimeOffset.UtcNow });
        if (req.Planned == false && row is not null)
        {
            if (await db.WorkTimers.AnyAsync(t => t.ItemId == itemId && t.UserId == me!.Id && t.StoppedAt == null))
                return Results.BadRequest(new { error = "Pause the timer before taking this off today's list." });
            db.DayPlans.Remove(row);
        }
        await db.SaveChangesAsync();
        return Results.Ok(new { ok = true });
    }

    // Taking an item to test adds you to it while it is in the sandbox or in testing. Several testers can share one.
    private static async Task<IResult> Take(PlanRequest req, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.LogWork);
        if (deny is not null) return deny;
        if (req.ItemId is not { } itemId) return Results.BadRequest(new { error = "Choose an item first." });
        var item = await db.Items.FirstOrDefaultAsync(i => i.Id == itemId);
        if (item is null) return Results.NotFound();
        if (item.Status is not (ItemStatus.ReadyForTest or ItemStatus.InTest))
            return Results.BadRequest(new { error = "This is not waiting for testing." });
        if (!await db.ItemAssignees.AnyAsync(a => a.ItemId == itemId && a.UserId == me!.Id))
        {
            var now = DateTimeOffset.UtcNow;
            WorkEndpoints.AddAssignee(db, item, me!.Id, me.Id, now);
            WorkEndpoints.Record(db, item, WorkflowKinds.Assigned, me.Id, now, $"{me.Name} takes it to test");
            Common.Audit(db, ctx, me.Id, "item.assigned", "item", itemId.ToString(), "taken to test");
        }
        await db.SaveChangesAsync();
        return Results.Ok(new { ok = true });
    }

    // ---------- What needs attention ----------

    // Due is the due date as yyyy-MM-dd, or null when the item has no date. Lists are sorted by it, undated last.
    public sealed record AttentionRow(string Kind, bool Urgent, Guid? ItemId, Guid? ProjectId, string Title, string Detail, string People, string? Due = null);

    // Late, over the estimate, sent back, kept aside or not picked up. Yours by default; scope=team adds the people
    // below you in the reporting line (everyone, for an administrator).
    private static async Task<IResult> Attention(string? scope, HttpContext ctx, AppDbContext db, AttendanceRules rules)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.ViewTeam);
        if (deny is not null) return deny;

        var now = DateTimeOffset.UtcNow;
        var today = Common.Today(rules);
        var users = await db.Users.AsNoTracking().ToListAsync();
        var names = users.ToDictionary(u => u.Id, u => u.Name);
        HashSet<Guid> people = scope == "team" ? Dashboard.Scope(me!.Id, me.Role == BuiltInRoles.Admin, users) : [me!.Id];
        // An administrator also sees late work that nobody has been assigned to.
        var all = scope == "team" && me.Role == BuiltInRoles.Admin;

        var assignees = await db.ItemAssignees.AsNoTracking().ToListAsync();
        var mine = assignees.Where(a => people.Contains(a.UserId)).Select(a => a.ItemId).ToHashSet();
        var byItem = assignees.ToLookup(a => a.ItemId, a => a.UserId);
        var items = (await db.Items.AsNoTracking().Where(i => i.Status != ItemStatus.Fixed && i.Status != ItemStatus.Done).ToListAsync())
            .Where(i => all || mine.Contains(i.Id)).ToList();
        var ids = items.Select(i => i.Id).ToList();
        var timers = (await db.WorkTimers.AsNoTracking().Where(t => ids.Contains(t.ItemId)).ToListAsync()).ToLookup(t => t.ItemId);
        var sentBack = (await db.WorkflowEvents.AsNoTracking().Where(e => ids.Contains(e.ItemId) && e.Kind == WorkflowKinds.Reworked).ToListAsync())
            .GroupBy(e => e.ItemId).ToDictionary(g => g.Key, g => g.MaxBy(e => e.At)!);

        var rows = new List<AttentionRow>();
        foreach (var i in items)
        {
            var who = string.Join(", ", byItem[i.Id].Select(u => names.GetValueOrDefault(u, "Former member")).Order());
            void Add(string kind, bool urgent, string detail) => rows.Add(new AttentionRow(kind, urgent, i.Id, i.ProjectId, i.Title, detail, who, i.DueDate?.ToString("yyyy-MM-dd")));

            if (i.DueDate is { } due && due < today)
            {
                var days = today.DayNumber - due.DayNumber;
                Add("overdue", true, $"{days} day{(days == 1 ? "" : "s")} past its date");
            }
            var left = WorkTime.RemainingSeconds(i.EstimateMinutes, WorkTime.Seconds(timers[i.Id], now));
            if (left < 0) Add("over-time", true, $"{Span(-left.Value)} over the estimate");
            if (i.OnHoldSince is { } held)
            {
                Add("on-hold", false, $"Kept aside {Days((now - held).Days)}: {i.HoldReason}");
                continue; // being kept aside explains why it has not moved
            }
            // Returned work stays here until someone starts on it again.
            if (i.Status == ItemStatus.InProgress && sentBack.TryGetValue(i.Id, out var back) && !timers[i.Id].Any(t => t.StartedAt > back.At))
                Add("sent-back", true, back.Note.Length > 0 ? $"Sent back: {back.Note}" : "Sent back to development");
            if (i.DueDate == today) Add("due-today", false, "Due today");
            if (i.Status == ItemStatus.Open && i.StartDate is { } s && s < today && i.DueDate >= today)
                Add("not-started", false, $"Should have started {Days(today.DayNumber - s.DayNumber)}");
        }

        var soon = now.AddDays(1);
        var reminders = (await db.Reminders.AsNoTracking().Where(r => !r.Done && r.DueAt <= soon && r.OwnerId != null).ToListAsync())
            .Where(r => people.Contains(r.OwnerId!.Value));
        rows.AddRange(reminders.Select(r => new AttentionRow("reminder", r.DueAt < now, null, r.ProjectId, r.Title,
            $"{(r.DueAt < now ? "Was due" : "Due")} {TimeZoneInfo.ConvertTime(r.DueAt, rules.Zone):d MMM HH:mm}", names.GetValueOrDefault(r.OwnerId!.Value, ""))));
        var milestones = (await db.Milestones.AsNoTracking().Where(m => m.Status == "open" && m.DueDate <= today && m.OwnerId != null).ToListAsync())
            .Where(m => people.Contains(m.OwnerId!.Value));
        rows.AddRange(milestones.Select(m => new AttentionRow("milestone", m.DueDate < today, null, m.ProjectId, m.Title,
            m.DueDate < today ? $"Milestone was due {m.DueDate:d MMM}" : "Milestone due today", names.GetValueOrDefault(m.OwnerId!.Value, ""), m.DueDate.ToString("yyyy-MM-dd"))));

        return Results.Ok(new { urgent = rows.Count(r => r.Urgent), rows = rows.OrderByDescending(r => r.Urgent).ThenBy(r => r.Due is null).ThenBy(r => r.Due, StringComparer.Ordinal).ThenBy(r => r.Title) });
    }

    private static string Days(int days) => days <= 0 ? "today" : days == 1 ? "1 day ago" : $"{days} days ago";

    private static string Span(long seconds) =>
        seconds < 3600 ? $"{Math.Max(1, seconds / 60)} min" : $"{seconds / 3600} h {seconds % 3600 / 60} min";

    // ---------- Time and efficiency ----------

    // Time taken against the estimate. Everyone with "my performance" sees themselves and the team average.
    // The reporting line sees their people (reports of my team), and comparers see everyone.
    private static async Task<IResult> TimeReport(string? from, string? to, HttpContext ctx, AppDbContext db, AttendanceRules rules)
    {
        var (me, deny) = await Common.Require(ctx, db, null);
        if (deny is not null) return deny;
        var canSeeOthers = await Common.HasPermission(db, me!, Perm.ReportTeam) || await Common.HasPermission(db, me!, Perm.ReportCompare);
        if (!canSeeOthers && !await Common.HasPermission(db, me!, Perm.ReportOwn))
            return Results.Json(new { error = "Your role does not allow this." }, statusCode: 403);

        var today = Common.Today(rules);
        var end = Common.ParseDate(to, today);
        var start = Common.ParseDate(from, end.AddDays(-6));
        if (start > end) (start, end) = (end, start);
        if (end.DayNumber - start.DayNumber > 366) start = end.AddDays(-366);
        var periodStart = Insights.DayStartUtc(start, rules.Zone);
        var periodEnd = Insights.DayStartUtc(end.AddDays(1), rules.Zone);
        var now = DateTimeOffset.UtcNow;

        // The average is over everyone, so a person can compare with the team even when they cannot see the others' rows.
        var people = await db.Users.AsNoTracking().Where(u => u.IsActive && u.Role != BuiltInRoles.Customer).OrderBy(u => u.Name).ToListAsync();
        var viewIds = canSeeOthers ? (await InsightEndpoints.PeopleInView(db, me!)).Select(p => p.Id).ToHashSet() : [me!.Id];
        var ids = people.Select(p => p.Id).ToList();
        // Whole-item totals need everyone's time, including people outside this view. Only the totals are shown.
        var touched = await db.WorkTimers.Where(t => ids.Contains(t.UserId) && t.StartedAt < periodEnd && (t.StoppedAt == null || t.StoppedAt > periodStart))
            .Select(t => t.ItemId).Distinct().ToListAsync();
        var timers = await db.WorkTimers.AsNoTracking().Where(t => touched.Contains(t.ItemId)).ToListAsync();
        var items = (await db.Items.AsNoTracking().Where(i => touched.Contains(i.Id)).ToListAsync()).ToDictionary(i => i.Id);
        var projects = await db.Projects.ToDictionaryAsync(p => p.Id, p => p.Name);
        var total = timers.GroupBy(t => t.ItemId).ToDictionary(g => g.Key, g => WorkTime.Seconds(g, now));

        var rows = people.Select(u =>
        {
            var work = timers.Where(t => t.UserId == u.Id && items.ContainsKey(t.ItemId)).GroupBy(t => t.ItemId)
                .Select(g => (Item: items[g.Key], Mine: WorkTime.Seconds(g, now), Period: WorkTime.Seconds(g, periodStart, periodEnd, now),
                    Running: g.Any(t => t.StoppedAt == null)))
                .Where(w => w.Period > 0 || w.Running).OrderByDescending(w => w.Period).ToList();
            // Efficiency compares finished, estimated work only. On shared work, each person carries their share of the estimate.
            var judged = work.Where(w => ItemStatus.IsResolved(w.Item.Status) && w.Item.EstimateMinutes is not null && total[w.Item.Id] > 0).ToList();
            var estimated = (long)judged.Sum(w => w.Item.EstimateMinutes!.Value * 60.0 * w.Mine / total[w.Item.Id]);
            var taken = judged.Sum(w => w.Mine);
            return new
            {
                userId = u.Id,
                name = u.Name,
                seconds = work.Sum(w => w.Period),
                worked = work.Count,
                finished = work.Count(w => ItemStatus.IsResolved(w.Item.Status)),
                overEstimate = work.Count(w => WorkTime.RemainingSeconds(w.Item.EstimateMinutes, total[w.Item.Id]) < 0),
                judged = judged.Count,
                estimatedSeconds = estimated,
                takenSeconds = taken,
                efficiencyPct = WorkTime.EfficiencyPct(estimated, taken),
                now = work.Where(w => w.Running).Select(w => new { w.Item.Id, w.Item.Title }).FirstOrDefault(),
                items = work.Select(w => new
                {
                    w.Item.Id, w.Item.Title, w.Item.Type, w.Item.Status,
                    projectId = w.Item.ProjectId,
                    project = w.Item.ProjectId is { } p ? projects.GetValueOrDefault(p, "") : "",
                    estimateMinutes = w.Item.EstimateMinutes,
                    periodSeconds = w.Period,
                    totalSeconds = total[w.Item.Id],
                    remainingSeconds = WorkTime.RemainingSeconds(w.Item.EstimateMinutes, total[w.Item.Id]),
                }),
            };
        }).ToList();

        var worked = rows.Where(r => r.worked > 0).ToList();
        var average = new
        {
            people = worked.Count,
            seconds = worked.Count == 0 ? 0L : (long)worked.Average(r => r.seconds),
            finished = worked.Count == 0 ? 0.0 : worked.Average(r => r.finished),
            overEstimate = worked.Count == 0 ? 0.0 : worked.Average(r => r.overEstimate),
            efficiencyPct = WorkTime.EfficiencyPct(rows.Sum(r => r.estimatedSeconds), rows.Sum(r => r.takenSeconds)),
        };
        return Results.Ok(new { from = start, to = end, rows = rows.Where(r => viewIds.Contains(r.userId)), average, canCompare = canSeeOthers, meId = me!.Id });
    }
}

using System.Text;
using DailyTracker.Api.Config;
using DailyTracker.Api.Data;
using DailyTracker.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace DailyTracker.Api.Endpoints;

// Every report is gated by its own permission. What a person sees depends on their role.
public static class ReportEndpoints
{
    public static void MapReportEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api/reports").RequireAuthorization();

        api.MapGet("/staff", Staff);                  // reports.team
        api.MapGet("/bugs", Bugs);                    // reports.team
        api.MapGet("/features", Features);            // reports.team
        api.MapGet("/daily", Daily);                  // reports.team
        api.MapGet("/velocity", Velocity);            // reports.team
        api.MapGet("/lead-briefing", LeadBriefingReport); // reports.team
        api.MapGet("/management", Management);        // reports.management
        api.MapGet("/stages", Stages);                // reports.management
        api.MapGet("/customers", Customers);          // reports.management
        api.MapGet("/export/logs.csv", ExportLogs);   // reports.export
        api.MapGet("/export/attendance.csv", ExportAttendance); // reports.export
    }

    private static (DateOnly from, DateOnly to) Range(string? from, string? to, AttendanceRules rules)
    {
        var today = Common.Today(rules);
        var end = Common.ParseDate(to, today);
        var start = Common.ParseDate(from, end.AddDays(-6));
        if (start > end) (start, end) = (end, start);
        if (end.DayNumber - start.DayNumber > 366) start = end.AddDays(-366);
        return (start, end);
    }

    private static async Task<IResult> Staff(string? from, string? to, HttpContext ctx, AppDbContext db, AttendanceRules rules)
    {
        var (_, deny) = await Common.Require(ctx, db, Perm.ReportTeam);
        if (deny is not null) return deny;
        var (start, end) = Range(from, to, rules);

        var users = await db.Users.ToListAsync();
        var sessions = await db.Attendance.Where(a => a.Date >= start && a.Date <= end).ToListAsync();
        var logs = await db.Logs.Where(l => l.Date >= start && l.Date <= end).ToListAsync();
        var items = await db.Items.ToListAsync();
        var assignees = await db.ItemAssignees.ToListAsync();
        var presentations = await db.Presentations.Where(p => p.Date >= start && p.Date <= end).ToListAsync();

        var rows = Calc.Staff(users, sessions, logs, items, assignees, presentations, start, end,
            Common.Today(rules), DateTimeOffset.UtcNow, rules.Zone, rules.LateAfter);
        return Results.Ok(new { from = start, to = end, rows });
    }

    private static async Task<IResult> Bugs(string? from, string? to, Guid? projectId, HttpContext ctx, AppDbContext db, AttendanceRules rules)
    {
        var (_, deny) = await Common.Require(ctx, db, Perm.ReportTeam);
        if (deny is not null) return deny;
        var (start, end) = Range(from, to, rules);
        var summary = Calc.Bugs(await db.Items.ToListAsync(), projectId, start, end);
        var critical = await WorkEndpoints.Views(db, summary.OpenCritical);

        return Results.Ok(new
        {
            from = start, to = end,
            total = summary.Total,
            open = summary.Open,
            resolved = summary.Resolved,
            meanHoursToFix = summary.MeanHoursToFix,
            openBySeverity = summary.OpenBySeverity,
            openCritical = critical,
        });
    }

    private static async Task<IResult> Features(Guid? projectId, HttpContext ctx, AppDbContext db)
    {
        var (_, deny) = await Common.Require(ctx, db, Perm.ReportTeam);
        if (deny is not null) return deny;
        return Results.Ok(new { rows = Calc.Features(await db.Items.ToListAsync(), projectId) });
    }

    // One day for the whole team: attendance, what was logged, blockers, and presentation.
    private static async Task<IResult> Daily(string? date, HttpContext ctx, AppDbContext db, AttendanceRules rules)
    {
        var (_, deny) = await Common.Require(ctx, db, Perm.ReportTeam);
        if (deny is not null) return deny;
        var day = Common.ParseDate(date, Common.Today(rules));

        var users = await db.Users.Where(u => u.IsActive && u.Role != BuiltInRoles.Customer).OrderBy(u => u.Name).ToListAsync();
        var sessions = await db.Attendance.Where(a => a.Date == day).ToListAsync();
        var logs = await db.Logs.Where(l => l.Date == day).OrderBy(l => l.CreatedAt).ToListAsync();
        var presented = await db.Presentations.Where(p => p.Date == day).Select(p => p.UserId).ToListAsync();
        var items = await db.Items.ToDictionaryAsync(i => i.Id);
        var now = DateTimeOffset.UtcNow;

        var people = users.Select(u =>
        {
            var a = Calc.Attendance(u.Id, sessions, day, Common.Today(rules), now, rules.Zone, rules.LateAfter);
            var mine = logs.Where(l => l.UserId == u.Id).ToList();
            return new
            {
                userId = u.Id,
                name = u.Name,
                attendance = new { a.Status, a.FirstLogin, a.LastLogout, a.StillLoggedIn, a.Minutes },
                presented = presented.Contains(u.Id),
                hours = mine.Sum(l => l.Hours),
                bugFixes = mine.Count(l => l.Kind == LogKinds.Fix),
                blockers = mine.Where(l => l.Kind == LogKinds.Blocker).Select(l => l.Text),
                entries = mine.Select(l => new
                {
                    l.Id, l.Kind, l.Hours, l.Text, l.CreatedAt,
                    item = l.ItemId is { } iid && items.TryGetValue(iid, out var it)
                        ? new { it.Id, it.Type, it.Title, it.Status }
                        : null,
                }),
            };
        });

        return Results.Ok(new { date = day, people });
    }

    // Velocity: story points finished per closed sprint, so the team can plan realistically.
    private static async Task<IResult> Velocity(Guid? projectId, HttpContext ctx, AppDbContext db)
    {
        var (_, deny) = await Common.Require(ctx, db, Perm.ReportTeam);
        if (deny is not null) return deny;

        var sprints = await db.Sprints.Where(s => s.Status == SprintStatus.Closed && (projectId == null || s.ProjectId == projectId))
            .OrderBy(s => s.EndDate).ToListAsync();
        var items = await db.Items.Where(i => i.SprintId != null).ToListAsync();
        var rows = sprints.Select(s =>
        {
            var committed = items.Where(i => i.SprintId == s.Id).ToList();
            return new
            {
                sprintId = s.Id, s.Name, end = s.EndDate,
                committed = committed.Sum(i => i.StoryPoints ?? 0),
                done = committed.Where(i => ItemStatus.IsResolved(i.Status)).Sum(i => i.StoryPoints ?? 0),
            };
        }).ToList();
        var average = rows.Count == 0 ? 0 : Math.Round(rows.Average(r => (double)r.done), 1);
        return Results.Ok(new { rows, averageVelocity = average });
    }

    // The lead's briefing for the Development Head: yesterday, today, QA, critical bugs, blockers and the ten controls.
    private static async Task<IResult> LeadBriefingReport(string? date, Guid? userId, HttpContext ctx, AppDbContext db, AttendanceRules rules)
    {
        var (_, deny) = await Common.Require(ctx, db, Perm.ReportTeam);
        if (deny is not null) return deny;

        var today = Common.ParseDate(date, Common.Today(rules));
        var yesterday = today.AddDays(-1); // the calendar day before today
        var people = await db.Users.ToDictionaryAsync(u => u.Id, u => u.Name);
        var names = await db.Projects.ToDictionaryAsync(p => p.Id, p => p.Name);
        var data = new LeadBriefing.Data(
            today, yesterday, Insights.DayStartUtc(yesterday, rules.Zone), Insights.DayStartUtc(today, rules.Zone),
            await db.Items.ToListAsync(), await db.ItemAssignees.ToListAsync(), await db.WorkflowEvents.ToListAsync(),
            await db.Logs.Where(l => l.Date >= yesterday).ToListAsync(), await db.Projects.ToListAsync(),
            await db.ProjectMembers.ToListAsync(), await db.Milestones.ToListAsync(), await db.TestCases.ToListAsync(),
            await db.Releases.ToListAsync(), people, names);
        return Results.Ok(LeadBriefing.Build(data, userId, userId is { } uid ? people.GetValueOrDefault(uid, "") : null));
    }

    private static async Task<IResult> Management(string? from, string? to, HttpContext ctx, AppDbContext db, AttendanceRules rules)
    {
        var (_, deny) = await Common.Require(ctx, db, Perm.ReportManagement);
        if (deny is not null) return deny;
        var (start, end) = Range(from, to, rules);

        var users = await db.Users.ToListAsync();
        var sessions = await db.Attendance.Where(a => a.Date >= start && a.Date <= end).ToListAsync();
        var logs = await db.Logs.Where(l => l.Date >= start && l.Date <= end).ToListAsync();
        var items = await db.Items.ToListAsync();
        var assignees = await db.ItemAssignees.ToListAsync();
        var presentations = await db.Presentations.Where(p => p.Date >= start && p.Date <= end).ToListAsync();

        var staff = Calc.Staff(users, sessions, logs, items, assignees, presentations, start, end,
            Common.Today(rules), DateTimeOffset.UtcNow, rules.Zone, rules.LateAfter);
        var bugs = Calc.Bugs(items, null, start, end);
        var features = Calc.Features(items, null);
        var escalations = await db.Escalations.ToListAsync();
        var projectsLate = await db.Projects.Where(p => p.Deadline != null && p.Deadline < Common.Today(rules)).CountAsync();

        return Results.Ok(new
        {
            from = start, to = end,
            people = staff.Count,
            averageAttendancePct = staff.Count == 0 ? 0 : Math.Round(staff.Average(s => s.AttendancePct), 1),
            averagePresentationPct = staff.Count == 0 ? 0 : Math.Round(staff.Average(s => s.PresentationPct), 1),
            totalHours = staff.Sum(s => s.Hours),
            bugsRaised = bugs.Total,
            bugsResolved = bugs.Resolved,
            bugsOpen = bugs.Open,
            meanHoursToFix = bugs.MeanHoursToFix,
            openCritical = bugs.OpenCritical.Count,
            features = features.Count,
            featuresFullyFixed = features.Count(f => f.BugsOpen == 0),
            blockersRaised = logs.Count(l => l.Kind == LogKinds.Blocker),
            escalationsOpen = escalations.Count(e => e.ResolvedAt is null),
            escalationsTotal = escalations.Count,
            projectsPastDeadline = projectsLate,
        });
    }

    // Each project's stages, what was agreed, and what is blocking completion.
    private static async Task<IResult> Stages(Guid? projectId, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.ReportManagement);
        if (deny is not null) return deny;

        // Same projects as the Dashboard's stage table for this person's scope.
        var users = await db.Users.AsNoTracking().ToListAsync();
        var scope = Dashboard.Scope(me!.Id, me.Role == BuiltInRoles.Admin, users);
        var visible = Dashboard.VisibleProjectIds(scope, await db.Items.AsNoTracking().ToListAsync(),
            await db.ItemAssignees.AsNoTracking().ToListAsync(), await db.ProjectMembers.AsNoTracking().ToListAsync(),
            await db.Projects.AsNoTracking().ToListAsync(), me.Role == BuiltInRoles.Admin);
        var stages = await db.Stages.Where(s => visible.Contains(s.ProjectId) && (projectId == null || s.ProjectId == projectId)).OrderBy(s => s.Order).ToListAsync();
        var answers = await db.StageAnswers.ToListAsync();
        var projects = await db.Projects.ToDictionaryAsync(p => p.Id, p => p.Name);
        var rows = stages.Select(s =>
        {
            var def = Config.StageTemplates.FindStage(s.Key);
            var mine = answers.Where(a => a.StageId == s.Id).ToDictionary(a => a.QuestionKey, a => a.Value);
            return new
            {
                stageId = s.Id,
                project = projects.GetValueOrDefault(s.ProjectId, ""),
                stage = def?.Name,
                s.Status,
                s.PlannedStart, s.PlannedEnd, s.StartedAt, s.CompletedAt,
                consultedCustomer = mine.GetValueOrDefault("consulted_customer", ""),
                timingAgreed = mine.GetValueOrDefault("timing_agreed", ""),
                acceptance = mine.GetValueOrDefault("acceptance", "pending"),
                answeredPct = Math.Round(100.0 * mine.Count / StageTemplates.Questions.Length, 0),
            };
        });
        return Results.Ok(new { rows });
    }

    // Customer responsibility map: who is responsible for what, how often they were contacted,
    // how fast their issues got a first response, and how their escalations went.
    private static async Task<IResult> Customers(Guid? projectId, HttpContext ctx, AppDbContext db, AttendanceRules rules)
    {
        var (_, deny) = await Common.Require(ctx, db, Perm.CustomerMetrics);
        if (deny is not null) return deny;

        var links = await db.ProjectCustomers.Where(l => projectId == null || l.ProjectId == projectId).ToListAsync();
        var contacts = await db.CustomerContacts.ToListAsync();
        var issues = await db.Items.Where(i => i.Source == "customer" || i.Source == "client").ToListAsync();
        var events = await db.WorkflowEvents.ToListAsync();
        var escalations = await db.Escalations.ToListAsync();
        var acceptance = await db.StageAnswers.Where(a => a.QuestionKey == "acceptance").ToListAsync();
        var today = Common.Today(rules);
        var people = await db.Users.ToDictionaryAsync(u => u.Id, u => u.Name);
        var projects = await db.Projects.ToDictionaryAsync(p => p.Id, p => p.Name);

        var metrics = links.Select(l => CustomerMetrics.Compute(l, contacts, issues, events, escalations, acceptance, today)).ToList();
        return Results.Ok(new
        {
            cadenceDays = CustomerMetrics.ContactCadenceDays,
            rows = metrics.Select(m => new
            {
                customerId = m.CustomerId,
                customer = people.GetValueOrDefault(m.CustomerId, "Former client"),
                projectId = m.ProjectId,
                project = projects.GetValueOrDefault(m.ProjectId, ""),
                responsibility = m.Responsibility,
                contactOwner = m.ContactOwnerId is { } o ? people.GetValueOrDefault(o, "") : "",
                contactsLast30Days = m.ContactsLast30Days,
                lastContact = m.LastContact,
                daysSinceContact = m.DaysSinceContact,
                contactOverdue = m.ContactOverdue,
                issuesRaised = m.IssuesRaised,
                issuesOpen = m.IssuesOpen,
                averageHoursToFirstResponse = m.AverageHoursToFirstResponse,
                escalationsTotal = m.EscalationsTotal,
                escalationsOpen = m.EscalationsOpen,
                highestEscalationLevel = m.HighestEscalationLevel,
                averageHoursToResolveEscalation = m.AverageHoursToResolveEscalation,
                stagesAccepted = m.StagesAccepted,
                stagesRejected = m.StagesRejected,
            }),
        });
    }

    private static async Task<IResult> ExportLogs(string? from, string? to, HttpContext ctx, AppDbContext db, AttendanceRules rules)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.Export);
        if (deny is not null) return deny;

        var (start, end) = Range(from, to, rules);
        var users = await db.Users.ToDictionaryAsync(u => u.Id);
        var items = await db.Items.ToDictionaryAsync(i => i.Id);
        var logs = await db.Logs.Where(l => l.Date >= start && l.Date <= end).OrderBy(l => l.Date).ThenBy(l => l.CreatedAt).ToListAsync();

        var sb = new StringBuilder("date,person,kind,item_type,item_title,hours,text,created_at_utc\n");
        foreach (var l in logs)
        {
            items.TryGetValue(l.ItemId ?? Guid.Empty, out var it);
            sb.Append(string.Join(',',
                Csv(l.Date.ToString("yyyy-MM-dd")),
                Csv(users.TryGetValue(l.UserId, out var u) ? u.Name : ""),
                Csv(l.Kind),
                Csv(it?.Type ?? ""),
                Csv(it?.Title ?? ""),
                Csv(l.Hours.ToString("0.00")),
                Csv(l.Text),
                Csv(l.CreatedAt.UtcDateTime.ToString("u")))).Append('\n');
        }

        Common.Audit(db, ctx, me!.Id, "export.logs", "export", $"{start:yyyy-MM-dd}..{end:yyyy-MM-dd}", $"{logs.Count} rows");
        await db.SaveChangesAsync();
        return Results.File(Encoding.UTF8.GetBytes(sb.ToString()), "text/csv; charset=utf-8", $"logs-{start:yyyy-MM-dd}-{end:yyyy-MM-dd}.csv");
    }

    private static async Task<IResult> ExportAttendance(string? from, string? to, HttpContext ctx, AppDbContext db, AttendanceRules rules)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.Export);
        if (deny is not null) return deny;

        var (start, end) = Range(from, to, rules);
        var users = await db.Users.Where(u => u.Role != BuiltInRoles.Customer).OrderBy(u => u.Name).ToListAsync();
        var sessions = await db.Attendance.Where(a => a.Date >= start && a.Date <= end).ToListAsync();
        var now = DateTimeOffset.UtcNow;
        var today = Common.Today(rules);

        var sb = new StringBuilder("date,person,status,first_login_utc,last_logout_utc,minutes\n");
        for (var d = start; d <= end; d = d.AddDays(1))
        {
            foreach (var u in users)
            {
                var a = Calc.Attendance(u.Id, sessions, d, today, now, rules.Zone, rules.LateAfter);
                sb.Append(string.Join(',',
                    Csv(d.ToString("yyyy-MM-dd")),
                    Csv(u.Name),
                    Csv(a.Status),
                    Csv(a.FirstLogin?.UtcDateTime.ToString("u") ?? ""),
                    Csv(a.LastLogout?.UtcDateTime.ToString("u") ?? ""),
                    Csv(a.Minutes.ToString()))).Append('\n');
            }
        }

        Common.Audit(db, ctx, me!.Id, "export.attendance", "export", $"{start:yyyy-MM-dd}..{end:yyyy-MM-dd}");
        await db.SaveChangesAsync();
        return Results.File(Encoding.UTF8.GetBytes(sb.ToString()), "text/csv; charset=utf-8", $"attendance-{start:yyyy-MM-dd}-{end:yyyy-MM-dd}.csv");
    }

    // Quotes a CSV cell and neutralises spreadsheet formulas (=, +, -, @) so exported text cannot run in Excel.
    internal static string Csv(string? value)
    {
        var v = value ?? "";
        if (v.Length > 0 && "=+-@\t\r".Contains(v[0])) v = "'" + v;
        return "\"" + v.Replace("\"", "\"\"") + "\"";
    }
}

using DailyTracker.Api.Config;
using DailyTracker.Api.Data;
using DailyTracker.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace DailyTracker.Api.Endpoints;

// The home page. Shows only what is assigned to the person, or to someone below them in the reporting line.
public static class DashboardEndpoints
{
    public static void MapDashboardEndpoints(this WebApplication app)
    {
        app.MapGet("/api/dashboard", Dashboard).RequireAuthorization();
        app.MapGet("/api/me/work", MyWork).RequireAuthorization();
    }

    // A person's own work: what is pending, what they finished yesterday (with the time), and what today's tasks are.
    private static async Task<IResult> MyWork(HttpContext ctx, AppDbContext db, AttendanceRules rules)
    {
        var (me, deny) = await Common.Require(ctx, db, null);
        if (deny is not null) return deny;
        if (me!.Role == BuiltInRoles.Customer)
            return Results.Json(new { error = "Clients use the portal." }, statusCode: StatusCodes.Status403Forbidden);

        var today = Common.Today(rules);
        var yesterday = Insights.PreviousWorkingDay(today);
        var yesterdayStart = Insights.DayStartUtc(yesterday, rules.Zone);
        var todayStart = Insights.DayStartUtc(today, rules.Zone);

        var ids = await db.ItemAssignees.Where(a => a.UserId == me.Id).Select(a => a.ItemId).ToListAsync();
        var items = await db.Items.Where(i => ids.Contains(i.Id)).ToListAsync();
        var projects = await db.Projects.ToDictionaryAsync(p => p.Id, p => p.Name);
        var finishedAt = (await db.WorkflowEvents
                .Where(e => e.Kind == WorkflowKinds.Finished && ids.Contains(e.ItemId) && e.At >= yesterdayStart && e.At < todayStart)
                .ToListAsync())
            .GroupBy(e => e.ItemId).ToDictionary(g => g.Key, g => g.Max(e => e.At));

        object Row(WorkItem i, DateTimeOffset? at = null) => new
        {
            i.Id, i.Type, i.Title, i.Status, i.StartDate, i.DueDate, i.AcceptanceCriteria, at,
            project = i.ProjectId is { } p && projects.TryGetValue(p, out var name) ? name : "",
        };

        var open = items.Where(i => !ItemStatus.IsResolved(i.Status)).OrderBy(i => i.DueDate ?? DateOnly.MaxValue).ThenBy(i => i.Title).ToList();
        var pending = open.Select(i => Row(i)).ToList();
        var todayTasks = open.Where(i => i.StartDate == today || i.DueDate == today || i.Status == ItemStatus.InProgress).Select(i => Row(i)).ToList();
        var completed = items.Where(i => finishedAt.ContainsKey(i.Id)).OrderBy(i => finishedAt[i.Id])
            .Select(i => Row(i, finishedAt[i.Id])).ToList();

        return Results.Ok(new
        {
            today = today.ToString("yyyy-MM-dd"),
            yesterday = yesterday.ToString("yyyy-MM-dd"),
            pending,
            completedYesterday = completed,
            todayTasks,
        });
    }

    private static async Task<IResult> Dashboard(HttpContext ctx, AppDbContext db, AttendanceRules rules)
    {
        var (me, deny) = await Common.Require(ctx, db, null);
        if (deny is not null) return deny;
        if (me!.Role == BuiltInRoles.Customer)
            return Results.Json(new { error = "Clients use the portal." }, statusCode: StatusCodes.Status403Forbidden);

        var users = await db.Users.ToListAsync();
        var scope = Services.Dashboard.Scope(me.Id, me.Role == BuiltInRoles.Admin, users);
        var today = Common.Today(rules);

        var items = await db.Items.ToListAsync();
        var assignees = await db.ItemAssignees.ToListAsync();
        var projects = await db.Projects.ToListAsync();
        var members = await db.ProjectMembers.ToListAsync();
        var stages = await db.Stages.ToListAsync();

        var result = Services.Dashboard.Build(scope, users, items, assignees, projects, members, stages, today, me.Role == BuiltInRoles.Admin);
        var scopedUsers = users.Where(u => scope.Contains(u.Id)).ToList();

        return Results.Ok(new
        {
            today = today.ToString("yyyy-MM-dd"),
            you = new { me.Id, me.Name },
            // Only people below you are shown as separate rows. Your own numbers appear in the totals.
            teamSize = scopedUsers.Count - 1,
            achievement = result.Achievement,
            projectStages = result.ProjectStages,
            taskStages = result.TaskStages,
            people = result.People.Where(p => p.UserId != me.Id),
            everyone = result.Everyone,
            overdue = result.Overdue,
        });
    }
}

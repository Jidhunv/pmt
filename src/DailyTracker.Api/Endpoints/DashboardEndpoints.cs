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

        var result = Services.Dashboard.Build(scope, users, items, assignees, projects, members, stages, today);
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
            overdue = result.Overdue,
        });
    }
}

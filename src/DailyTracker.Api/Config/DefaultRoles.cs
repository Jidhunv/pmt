using DailyTracker.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace DailyTracker.Api.Config;

// The four starting roles. Admins can edit the permissions of the others, and create new roles.
// The Admin role always keeps every permission.
public static class DefaultRoles
{
    public static readonly (string Key, string Name, string Description, string[] Permissions)[] All =
    [
        (BuiltInRoles.Admin, "Super admin", "Everything, including users, roles, the hourly cost of each person and the cost of each project. Keep to one or two people.", Perm.All),
        (BuiltInRoles.Manager, "Manager", "Runs projects and sees management reports. Cannot manage users or roles.",
            [Perm.LogWork, Perm.ViewTeam, Perm.ManageAttendance, Perm.EditWork, Perm.AssignTasks, Perm.ManageProjects,
             Perm.AnswerStages, Perm.CompleteStages, Perm.ManageSprints, Perm.ReportOwn, Perm.ReportTeam, Perm.ReportCompare, Perm.ReportManagement,
             Perm.Export, Perm.ManageCosts, Perm.ViewAudit, Perm.AnswerOps, Perm.ApproveReleases]),
        (BuiltInRoles.Member, "Team member", "Logs their own work and works on tasks and bugs. Sees their own performance and the team average.",
            [Perm.LogWork, Perm.ViewTeam, Perm.EditWork, Perm.AssignTasks, Perm.AnswerStages, Perm.ReportOwn]),
        (BuiltInRoles.Customer, "Client", "Uses the client portal for their own projects only.",
            [Perm.UsePortal]),
    ];

    public static async Task EnsureAsync(AppDbContext db)
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var (key, name, description, permissions) in All)
        {
            var role = await db.Roles.FirstOrDefaultAsync(r => r.Key == key);
            if (role is null)
            {
                db.Roles.Add(new AppRole
                {
                    Key = key,
                    Name = name,
                    Description = description,
                    Permissions = string.Join(',', permissions),
                    IsBuiltIn = true,
                    CreatedAt = now,
                });
            }
            else
            {
                // Built-in names and descriptions follow the code, so a renamed role shows its new name on existing databases.
                role.Name = name;
                role.Description = description;
                if (key == BuiltInRoles.Admin) role.Permissions = string.Join(',', Perm.All);
            }
        }
        await ApplyReportDefaultsOnce(db, now);
        await db.SaveChangesAsync();
    }

    // Staff see only their own reports from now on, and managers get the comparison. Existing databases are changed once,
    // and the change is recorded in the audit trail. After that, an administrator's choices are left alone.
    private const string ReportDefaultsMarker = "roles.report-defaults";

    private static async Task ApplyReportDefaultsOnce(AppDbContext db, DateTimeOffset now)
    {
        if (await db.Audit.AnyAsync(a => a.Action == ReportDefaultsMarker)) return;
        var member = await db.Roles.FirstOrDefaultAsync(r => r.Key == BuiltInRoles.Member);
        var manager = await db.Roles.FirstOrDefaultAsync(r => r.Key == BuiltInRoles.Manager);
        if (member is not null) member.Permissions = Adjust(member.Permissions, add: [Perm.ReportOwn], remove: [Perm.ReportTeam]);
        if (manager is not null) manager.Permissions = Adjust(manager.Permissions, add: [Perm.ReportOwn, Perm.ReportCompare], remove: []);
        db.Audit.Add(new AuditEvent
        {
            At = now, Action = ReportDefaultsMarker, EntityType = "role", EntityId = "",
            Detail = "Team members see their own reports; managers also get the staff comparison",
        });
    }

    private static string Adjust(string permissions, string[] add, string[] remove)
    {
        var set = permissions.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet();
        foreach (var r in remove) set.Remove(r);
        foreach (var a in add) set.Add(a);
        return string.Join(',', set.OrderBy(x => x));
    }
}

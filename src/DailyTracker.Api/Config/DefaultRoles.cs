using DailyTracker.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace DailyTracker.Api.Config;

// The four starting roles. Admins can edit the permissions of the others, and create new roles.
// The Admin role always keeps every permission.
public static class DefaultRoles
{
    public static readonly (string Key, string Name, string Description, string[] Permissions)[] All =
    [
        (BuiltInRoles.Admin, "Administrator", "Everything, including users and roles.", Perm.All),
        (BuiltInRoles.Manager, "Manager", "Runs projects and sees management reports. Cannot manage users or roles.",
            [Perm.LogWork, Perm.ViewTeam, Perm.ManageAttendance, Perm.EditWork, Perm.AssignTasks, Perm.ManageProjects,
             Perm.AnswerStages, Perm.CompleteStages, Perm.ManageSprints, Perm.ReportTeam, Perm.ReportManagement,
             Perm.Export, Perm.ManageCosts, Perm.ViewAudit, Perm.AnswerOps, Perm.ApproveReleases]),
        (BuiltInRoles.Member, "Team member", "Logs their own work, works on tasks and bugs, and sees team reports.",
            [Perm.LogWork, Perm.ViewTeam, Perm.EditWork, Perm.AssignTasks, Perm.AnswerStages, Perm.ReportTeam]),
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
        await db.SaveChangesAsync();
    }
}

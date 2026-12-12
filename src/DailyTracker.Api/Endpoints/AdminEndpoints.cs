using System.Text.RegularExpressions;
using DailyTracker.Api.Config;
using DailyTracker.Api.Data;
using DailyTracker.Api.Security;
using DailyTracker.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace DailyTracker.Api.Endpoints;

// Two separate pages: Users (people and their role) and Roles (what each role may do).
public static class AdminEndpoints
{
    public sealed record UserRequest(string? Name, string? Username, string? Password, string? Role, Guid? SupervisorId);
    public sealed record UserUpdateRequest(string? Name, string? Role, bool? IsActive, Guid? SupervisorId, bool? ClearSupervisor, decimal? HourlyCost = null);
    public sealed record ResetRequest(string? NewPassword);
    public sealed record RoleRequest(string? Key, string? Name, string? Description, string[]? Permissions, AccessRequest? Access = null);
    // The grid: the actions granted for each area, and the scope (self or all) for each area.
    public sealed record AccessRequest(Dictionary<string, string[]>? Grants, Dictionary<string, string>? Scopes);

    // Plain-language labels for the permission picker.
    public static readonly (string Key, string Label, string Explanation)[] PermissionCatalog =
    [
        (Perm.LogWork, "Log own work", "Write the daily log, and present own day"),
        (Perm.ViewTeam, "View the team", "See the team's day, attendance, tasks, projects and sprints"),
        (Perm.ManageAttendance, "Manage attendance", "Close sessions and backdate logs"),
        (Perm.EditWork, "Edit features and bugs", "Create and update features, bugs and tasks"),
        (Perm.AssignTasks, "Assign tasks", "Give tasks to one or several people"),
        (Perm.ManageProjects, "Manage projects", "Projects, deadlines, team roles, stage owners, customers"),
        (Perm.AnswerStages, "Answer stage questionnaires", "Fill in what was agreed, said and raised at each stage"),
        (Perm.CompleteStages, "Complete stages", "Mark a stage completed once its procedure is met"),
        (Perm.ManageSprints, "Manage sprints", "Sprints, backlog, burndown and retrospectives"),
        (Perm.ReportOwn, "My performance", "See your own time, efficiency and work, and how it compares with the team average"),
        (Perm.ReportTeam, "Reports of my team", "See the reports of the people in your reporting line"),
        (Perm.ReportCompare, "Compare staff and incentives", "See every person side by side with each other and the team average, including incentives"),
        (Perm.ReportManagement, "Management reports", "Management summary and stage reports"),
        (Perm.Export, "Export data", "Download CSV files (contains decrypted content)"),
        (Perm.ManageCosts, "Manage costs and suppliers", "Record project costs with custom categories, and add suppliers"),
        (Perm.CustomerMetrics, "Client metrics", "See contact, issue and escalation metrics for each client. Sensitive: granted separately from management reports"),
        (Perm.ViewAudit, "View audit trail", "See who changed what and when"),
        (Perm.ManageUsers, "Manage users", "Create, edit, deactivate and reset people"),
        (Perm.ManageRoles, "Manage roles", "Create roles and change what they can do"),
        (Perm.UsePortal, "Client portal", "Use the portal for assigned projects only"),
        (Perm.AnswerOps, "Answer operations checks", "Answer the daily operations, security, backup and DR questions and the standing controls"),
        (Perm.ApproveReleases, "Approve releases", "Approve a production release. Cannot approve a release you requested or are assigned to"),
        (Perm.ViewCost, "See project cost", "See each project's cost in money: hours times each person's hourly cost, and the cost report. Only the super admin role should have it"),
        (Perm.ManageCost, "Set hourly costs", "Set each person's hourly cost in Settings. Only the super admin role should have it"),
        (Perm.SetHours, "Set task hours", "Set or change the planned hours on a task. Only the supervisor role should have it"),
    ];

    // The modules the permissions are grouped into on the Roles page, each with a short brief for the "i" icon.
    public static readonly (string Module, string Brief, string[] Keys)[] PermissionModules =
    [
        ("My work", "Your own daily log, your performance, and the work you have been given.", [Perm.LogWork, Perm.ReportOwn]),
        ("Team", "Seeing the people around you: attendance, the team day, and the reports of others.", [Perm.ViewTeam, Perm.ManageAttendance, Perm.ReportTeam, Perm.ReportCompare]),
        ("Features, bugs and tasks", "Creating and changing features, bugs and tasks, and who they are given to.", [Perm.EditWork, Perm.AssignTasks, Perm.ManageSprints, Perm.SetHours]),
        ("Projects and stages", "Running projects, their stages and their release approvals.", [Perm.ManageProjects, Perm.AnswerStages, Perm.CompleteStages, Perm.ApproveReleases]),
        ("Reports and export", "Management summaries, stage reports, and downloading data.", [Perm.ReportManagement, Perm.Export]),
        ("Clients", "Client records, their metrics, and the client portal.", [Perm.CustomerMetrics, Perm.UsePortal]),
        ("Money", "Project costs, payments and suppliers, and the cost of each project in money.", [Perm.ManageCosts, Perm.ViewCost, Perm.ManageCost]),
        ("Operations", "The daily operations, security and backup checks.", [Perm.AnswerOps]),
        ("Administration", "People, roles, the audit trail and the AI model. Keep these to a few trusted people.", [Perm.ManageUsers, Perm.ManageRoles, Perm.ViewAudit, Perm.ManageAi]),
    ];

    public static void MapAdminEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api/admin").RequireAuthorization();

        api.MapGet("/project-cost", ProjectCost);
        api.MapGet("/key-rotation", KeyRotationStatus);
        api.MapPost("/key-rotation", RunKeyRotation);

        api.MapGet("/users", ListUsers);
        api.MapPost("/users", CreateUser);
        api.MapPatch("/users/{id:guid}", UpdateUser);
        api.MapPost("/users/{id:guid}/reset-password", ResetPassword);

        api.MapGet("/roles", ListRoles);
        api.MapGet("/permissions", Permissions);
        api.MapPost("/roles", CreateRole);
        api.MapPatch("/roles/{key}", UpdateRole);
        api.MapDelete("/roles/{key}", DeleteRole);

        api.MapGet("/audit", ListAudit);
    }

    // ---------- Data key rotation ----------

    // The status of the data key: whether an admin must re-encrypt (never done, 30 days passed, or the key changed).
    private static async Task<IResult> KeyRotationStatus(HttpContext ctx, AppDbContext db, FieldCipher cipher)
    {
        var (_, deny) = await Common.Require(ctx, db, Perm.ManageUsers);
        if (deny is not null) return deny;
        var status = await KeyRotationService.CheckAsync(db, cipher, DateTimeOffset.UtcNow);
        return Results.Ok(new { status.CurrentKeyId, lastAt = status.LastAt, status.LastKeyId, status.Due, status.Reason });
    }

    // Re-encrypts all stored data under the current key and records the run. Audited with the admin who ran it.
    private static async Task<IResult> RunKeyRotation(HttpContext ctx, AppDbContext db, FieldCipher cipher)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.ManageUsers);
        if (deny is not null) return deny;
        var now = DateTimeOffset.UtcNow;
        Common.Audit(db, ctx, me!.Id, "keys.reencrypted", "keys", cipher.CurrentKeyId, "all encrypted data re-encrypted under the current data key");
        var rows = await KeyRotationService.ReEncryptAsync(db, cipher, me.Id, now, ctx.RequestAborted);
        return Results.Ok(new { rows, keyId = cipher.CurrentKeyId, at = now });
    }

    // ---------- Users ----------

    // The cost of each project in money: hours times each person's hourly cost. Only the cost permission (the super admin) sees it.
    private static async Task<IResult> ProjectCost(HttpContext ctx, AppDbContext db)
    {
        var (_, deny) = await Common.Require(ctx, db, Perm.ViewCost);
        if (deny is not null) return deny;

        var now = DateTimeOffset.UtcNow;
        var people = await db.Users.OrderBy(u => u.Name).Select(u => new { u.Id, u.Name, u.HourlyCost }).ToListAsync();
        var projects = await db.Projects.OrderBy(p => p.Name).Select(p => new { p.Id, p.Name }).ToListAsync();
        var rows = new List<object>();
        decimal total = 0;
        foreach (var p in projects)
        {
            var health = await Services.ProjectHours.ComputeAsync(db, p.Id, now);
            if (health is null) continue;
            var spent = health.People.Select(x =>
            {
                var person = people.FirstOrDefault(u => u.Id == x.UserId);
                var hours = Math.Round(x.Seconds / 3600m, 2);
                var rate = person?.HourlyCost ?? 0;
                return new { name = person?.Name ?? "Removed person", hours, rate, cost = Math.Round(hours * rate, 2) };
            }).OrderByDescending(x => x.cost).ToList();
            var cost = spent.Sum(x => x.cost);
            total += cost;
            rows.Add(new
            {
                id = p.Id, name = p.Name, plannedHours = health.PlannedHours, actualHours = health.ActualHours,
                status = health.Bleeding ? "bleeding" : "healthy", cost, people = spent,
            });
        }
        return Results.Ok(new
        {
            totalCost = total,
            projects = rows,
            rates = people.Select(u => new { id = u.Id, name = u.Name, rate = u.HourlyCost }),
        });
    }

    private static async Task<IResult> ListUsers(HttpContext ctx, AppDbContext db)
    {
        var (_, deny) = await Common.Require(ctx, db, Perm.ManageUsers);
        if (deny is not null) return deny;
        var users = await db.Users.OrderBy(u => u.Name).ToListAsync();
        return Results.Ok(new { users = users.Select(Dto.User) });
    }

    private static async Task<IResult> CreateUser(UserRequest req, HttpContext ctx, AppDbContext db, PasswordService passwords)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.ManageUsers);
        if (deny is not null) return deny;

        var name = (req.Name ?? "").Trim();
        var username = (req.Username ?? "").Trim().ToLowerInvariant();
        if (name.Length is 0 or > 120) return Results.BadRequest(new { error = "Name is required (up to 120 characters)." });
        if (!Regex.IsMatch(username, "^[a-z0-9._-]{3,64}$"))
            return Results.BadRequest(new { error = "Username must be 3-64 characters: letters, digits, dot, dash or underscore." });
        if (await db.Users.AnyAsync(u => u.Username == username)) return Results.Conflict(new { error = "That username already exists." });
        if (!await db.Roles.AnyAsync(r => r.Key == req.Role)) return Results.BadRequest(new { error = "Choose a role." });

        var user = new AppUser
        {
            Id = Guid.NewGuid(), Name = name, Username = username, Role = req.Role!, CreatedAt = DateTimeOffset.UtcNow,
        };
        if (req.SupervisorId is { } boss)
        {
            var bossUser = await db.Users.FirstOrDefaultAsync(u => u.Id == boss && u.IsActive);
            if (bossUser is null) return Results.BadRequest(new { error = "The supervisor must be an active person." });
            user.SupervisorId = boss;
        }
        var error = PasswordPolicy.Validate(req.Password, username);
        if (error is not null) return Results.BadRequest(new { error });
        user.PasswordHash = passwords.Hash(user, req.Password!);
        user.SecurityStamp = Guid.NewGuid();

        db.Users.Add(user);
        Common.Audit(db, ctx, me!.Id, "user.created", "user", user.Id.ToString(), $"role {user.Role}");
        await db.SaveChangesAsync();
        return Results.Created((string?)null, Dto.User(user));
    }

    private static async Task<IResult> UpdateUser(Guid id, UserUpdateRequest req, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.ManageUsers);
        if (deny is not null) return deny;

        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == id);
        if (user is null) return Results.NotFound();

        // Nobody can lock themselves out: no self-demotion and no self-deactivation.
        if (user.Id == me!.Id && (req.IsActive == false || (req.Role is not null && req.Role != user.Role)))
            return Results.BadRequest(new { error = "You cannot change your own role or deactivate your own account." });

        var changes = new List<string>();
        if (req.HourlyCost is { } rate)
        {
            // The hourly cost is set only by a role with the cost permission (the super admin). The amount is not put in the audit trail.
            var (_, costDeny) = await Common.Require(ctx, db, Perm.ManageCost);
            if (costDeny is not null) return costDeny;
            if (rate < 0 || rate > 100000) return Results.BadRequest(new { error = "The hourly cost must be between 0 and 100000." });
            if (rate != user.HourlyCost)
            {
                user.HourlyCost = rate;
                changes.Add("hourly cost");
            }
        }
        if (req.ClearSupervisor == true && user.SupervisorId is not null)
        {
            user.SupervisorId = null;
            changes.Add("no supervisor");
        }
        if (req.SupervisorId is { } boss && boss != user.SupervisorId)
        {
            var users = await db.Users.ToListAsync();
            if (!users.Any(u => u.Id == boss && u.IsActive)) return Results.BadRequest(new { error = "The supervisor must be an active person." });
            if (boss == user.Id || Services.Dashboard.CreatesLoop(user.Id, boss, users))
                return Results.BadRequest(new { error = "That would make someone report to themselves through a chain of supervisors." });
            user.SupervisorId = boss;
            changes.Add("supervisor changed");
        }
        if (req.Name is not null && req.Name.Trim().Length is > 0 and <= 120 && req.Name.Trim() != user.Name)
        {
            user.Name = req.Name.Trim();
            changes.Add("name");
        }
        if (req.Role is not null && req.Role != user.Role)
        {
            if (!await db.Roles.AnyAsync(r => r.Key == req.Role)) return Results.BadRequest(new { error = "Unknown role." });
            changes.Add($"role {user.Role} -> {req.Role}");
            user.Role = req.Role;
        }
        if (req.IsActive is { } active && active != user.IsActive)
        {
            changes.Add(active ? "activated" : "deactivated");
            user.IsActive = active;
            user.FailedLogins = 0;
            user.LockedUntil = null;
        }

        if (changes.Count > 0)
        {
            Common.Audit(db, ctx, me.Id, "user.updated", "user", id.ToString(), string.Join("; ", changes));
            await db.SaveChangesAsync();
        }
        return Results.Ok(Dto.User(user));
    }

    // Sets a new password for someone else. They should change it at their next login.
    private static async Task<IResult> ResetPassword(Guid id, ResetRequest req, HttpContext ctx, AppDbContext db, PasswordService passwords)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.ManageUsers);
        if (deny is not null) return deny;

        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == id);
        if (user is null) return Results.NotFound();
        var error = PasswordPolicy.Validate(req.NewPassword, user.Username);
        if (error is not null) return Results.BadRequest(new { error });

        user.PasswordHash = passwords.Hash(user, req.NewPassword!);
        user.SecurityStamp = Guid.NewGuid();
        user.FailedLogins = 0;
        user.LockedUntil = null;
        Common.Audit(db, ctx, me!.Id, "user.password.reset", "user", id.ToString());
        await db.SaveChangesAsync();
        return Results.Ok(new { ok = true });
    }

    // ---------- Roles ----------

    private static async Task<IResult> ListRoles(HttpContext ctx, AppDbContext db)
    {
        var (_, deny) = await Common.Require(ctx, db, Perm.ManageRoles);
        if (deny is not null) return deny;

        var roles = await db.Roles.OrderBy(r => r.Name).ToListAsync();
        var counts = await db.Users.GroupBy(u => u.Role).Select(g => new { Role = g.Key, Count = g.Count() }).ToListAsync();
        return Results.Ok(new
        {
            roles = roles.Select(r => new
            {
                r.Key, r.Name, r.Description, r.IsBuiltIn,
                permissions = Common.PermissionList(r.Permissions).OrderBy(p => p).ToList(),
                access = AccessModel.Derive(Common.PermissionList(r.Permissions), r.Scopes).Select(g => new { area = g.Area, granted = g.Granted, scope = g.Scope }),
                users = counts.FirstOrDefault(c => c.Role == r.Key)?.Count ?? 0,
            }),
        });
    }

    private static Task<IResult> Permissions(HttpContext ctx, AppDbContext db) => PermissionsAsync(ctx, db);

    private static async Task<IResult> PermissionsAsync(HttpContext ctx, AppDbContext db)
    {
        var (_, deny) = await Common.Require(ctx, db, Perm.ManageRoles);
        if (deny is not null) return deny;
        var moduleOf = PermissionModules.SelectMany(m => m.Keys.Select(k => (k, m.Module))).ToDictionary(x => x.k, x => x.Module);
        return Results.Ok(new
        {
            permissions = PermissionCatalog.Select(p => new { p.Key, p.Label, p.Explanation, module = moduleOf.GetValueOrDefault(p.Key, "Other") }),
            modules = PermissionModules.Select(m => new { name = m.Module, brief = m.Brief }),
            areas = AccessModel.Areas.Select(a => new
            {
                a.Key, a.Label, scopes = a.Scopes,
                actions = AccessModel.Actions.Select(act => new { action = act, keys = a.Grants.GetValueOrDefault(act) ?? Array.Empty<string>() }),
            }),
        });
    }

    private static async Task<IResult> CreateRole(RoleRequest req, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.ManageRoles);
        if (deny is not null) return deny;

        var key = (req.Key ?? "").Trim().ToLowerInvariant();
        var name = (req.Name ?? "").Trim();
        if (!Regex.IsMatch(key, "^[a-z0-9-]{3,64}$")) return Results.BadRequest(new { error = "Role key: 3-64 letters, digits or dashes." });
        if (name.Length is 0 or > 120) return Results.BadRequest(new { error = "Role name is required." });
        if (await db.Roles.AnyAsync(r => r.Key == key)) return Results.Conflict(new { error = "That role already exists." });

        string permissionText, scopeText;
        if (req.Access is not null)
        {
            try { (permissionText, scopeText) = AccessModel.Compile(req.Access.Grants ?? new(), req.Access.Scopes ?? new()); }
            catch (ArgumentException ex) { return Results.BadRequest(new { error = ex.Message }); }
        }
        else
        {
            var permissions = ValidPermissions(req.Permissions);
            if (permissions is null) return Results.BadRequest(new { error = "One of the permissions is not recognised." });
            permissionText = string.Join(',', permissions);
            scopeText = "";
        }

        db.Roles.Add(new AppRole
        {
            Key = key, Name = name, Description = (req.Description ?? "").Trim(),
            Permissions = permissionText, Scopes = scopeText, IsBuiltIn = false, CreatedAt = DateTimeOffset.UtcNow,
        });
        Common.Audit(db, ctx, me!.Id, "role.created", "role", key, permissionText);
        await db.SaveChangesAsync();
        return Results.Created((string?)null, new { key });
    }

    private static async Task<IResult> UpdateRole(string key, RoleRequest req, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.ManageRoles);
        if (deny is not null) return deny;

        var role = await db.Roles.FirstOrDefaultAsync(r => r.Key == key);
        if (role is null) return Results.NotFound();

        if (req.Name is not null && req.Name.Trim().Length is > 0 and <= 120) role.Name = req.Name.Trim();
        if (req.Description is not null) role.Description = req.Description.Trim();

        // The Administrator role always keeps every permission, so the system can always be managed.
        if (req.Access is not null && key != BuiltInRoles.Admin)
        {
            try
            {
                (role.Permissions, role.Scopes) = AccessModel.Compile(req.Access.Grants ?? new(), req.Access.Scopes ?? new());
            }
            catch (ArgumentException ex) { return Results.BadRequest(new { error = ex.Message }); }
        }
        else if (req.Permissions is not null && key != BuiltInRoles.Admin)
        {
            var permissions = ValidPermissions(req.Permissions);
            if (permissions is null) return Results.BadRequest(new { error = "One of the permissions is not recognised." });
            role.Permissions = string.Join(',', permissions);
        }

        Common.Audit(db, ctx, me!.Id, "role.updated", "role", key, role.Permissions);
        await db.SaveChangesAsync();
        return Results.Ok(new { key = role.Key });
    }

    private static async Task<IResult> DeleteRole(string key, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.ManageRoles);
        if (deny is not null) return deny;

        var role = await db.Roles.FirstOrDefaultAsync(r => r.Key == key);
        if (role is null) return Results.NotFound();
        if (role.IsBuiltIn) return Results.BadRequest(new { error = "Built-in roles cannot be deleted." });
        if (await db.Users.AnyAsync(u => u.Role == key))
            return Results.BadRequest(new { error = "Move everyone out of this role before deleting it." });

        db.Roles.Remove(role);
        Common.Audit(db, ctx, me!.Id, "role.deleted", "role", key);
        await db.SaveChangesAsync();
        return Results.Ok(new { ok = true });
    }

    private static string[]? ValidPermissions(string[]? requested)
    {
        var list = (requested ?? []).Distinct().ToArray();
        return list.All(p => Perm.All.Contains(p)) ? list : null;
    }

    // ---------- Audit ----------

    private static readonly Regex AnyGuid = new(
        "[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}", RegexOptions.Compiled);

    // Days are counted in the configured timezone, then converted to UTC for the database.
    private static async Task<IResult> ListAudit(
        string? entityType, string? entityId, DateOnly? from, DateOnly? to,
        HttpContext ctx, AppDbContext db, AttendanceRules rules, SecureIds ids)
    {
        var (_, deny) = await Common.Require(ctx, db, Perm.ViewAudit);
        if (deny is not null) return deny;

        static DateTimeOffset StartOf(DateOnly d, TimeZoneInfo zone) =>
            new(TimeZoneInfo.ConvertTimeToUtc(d.ToDateTime(TimeOnly.MinValue), zone), TimeSpan.Zero);

        var query = db.Audit.AsQueryable();
        var entityTypes = WorkEndpoints.SplitList(entityType);
        if (entityTypes.Count > 0) query = query.Where(a => entityTypes.Contains(a.EntityType));
        if (!string.IsNullOrEmpty(entityId)) query = query.Where(a => a.EntityId == entityId);
        if (from is { } f)
        {
            var fromUtc = StartOf(f, rules.Zone);
            query = query.Where(a => a.At >= fromUtc);
        }
        if (to is { } t)
        {
            var toUtc = StartOf(t.AddDays(1), rules.Zone);
            query = query.Where(a => a.At < toUtc);
        }

        var rows = await query.OrderByDescending(a => a.At).Take(500)
            .Select(a => new { a.At, a.ActorId, a.Action, a.EntityType, a.EntityId, a.Detail, a.Ip })
            .ToListAsync();

        // Raw GUIDs in ids and details are replaced with their encrypted tokens, like everywhere else.
        string Scrub(string text) => AnyGuid.Replace(text, m => Guid.TryParse(m.Value, out var g) ? ids.Encode(g) : m.Value);

        return Results.Ok(new
        {
            events = rows.Select(r => new
            {
                r.At,
                r.ActorId,
                r.Action,
                r.EntityType,
                entityId = Scrub(r.EntityId),
                detail = Scrub(r.Detail),
                r.Ip,
            }),
        });
    }
}

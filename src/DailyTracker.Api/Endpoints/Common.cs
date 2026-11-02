using System.Security.Claims;
using DailyTracker.Api.Config;
using DailyTracker.Api.Data;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace DailyTracker.Api.Endpoints;

internal static class Common
{
    public const int MaxTitle = 200;
    public const int MaxDescription = 5000;
    public const int MaxText = 5000;

    // The active user behind the token, or null if the account is gone or deactivated.
    // Checked on every request, so deactivating someone takes effect immediately.
    public static async Task<AppUser?> Me(ClaimsPrincipal principal, AppDbContext db)
    {
        if (!Guid.TryParse(principal.FindFirstValue("sub"), out var id)) return null;
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == id);
        return user is { IsActive: true } ? user : null;
    }

    // The single access check every endpoint uses. Returns the user, or the response to send instead.
    public static async Task<(AppUser? User, IResult? Deny)> Require(HttpContext ctx, AppDbContext db, string? permission)
    {
        var me = await Me(ctx.User, db);
        if (me is null) return (null, Results.Unauthorized());
        if (permission is null) return (me, null);
        if (await HasPermission(db, me, permission)) return (me, null);
        return (null, Results.Json(new { error = "Your role does not allow this." }, statusCode: StatusCodes.Status403Forbidden));
    }

    public static async Task<bool> HasPermission(AppDbContext db, AppUser me, string permission)
    {
        if (me.Role == BuiltInRoles.Admin) return true; // admins can never be locked out by editing roles
        var role = await db.Roles.AsNoTracking().FirstOrDefaultAsync(r => r.Key == me.Role);
        return role is not null && PermissionList(role.Permissions).Contains(permission);
    }

    public static HashSet<string> PermissionList(string csv) =>
        csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet();

    // Customers see only projects they were given directly, or projects linked to the client whose portal login they are.
    // Staff with team.view see all projects.
    public static IQueryable<Guid> VisibleProjectIds(AppDbContext db, AppUser me)
    {
        if (me.Role != BuiltInRoles.Customer) return db.Projects.Select(p => p.Id);
        var direct = db.ProjectCustomers.Where(pc => pc.UserId == me.Id).Select(pc => pc.ProjectId);
        var viaClient = db.ClientProjects.Where(cp => db.Clients.Any(c => c.Id == cp.ClientId && c.PortalUserId == me.Id))
            .Select(cp => cp.ProjectId);
        return direct.Union(viaClient);
    }

    public static async Task<bool> CanSeeProject(AppDbContext db, AppUser me, Guid projectId) =>
        await VisibleProjectIds(db, me).AnyAsync(id => id == projectId);

    public static DateOnly Today(AttendanceRules rules) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, rules.Zone).DateTime);

    public static DateOnly ParseDate(string? value, DateOnly fallback) =>
        DateOnly.TryParseExact(value, "yyyy-MM-dd", out var d) ? d : fallback;

    // Empty or missing means "no date". Anything else must be yyyy-MM-dd. Returns false only for a malformed value.
    public static bool TryParseOptionalDate(string? value, out DateOnly? date)
    {
        date = null;
        if (string.IsNullOrWhiteSpace(value)) return true;
        if (!DateOnly.TryParseExact(value, "yyyy-MM-dd", out var d)) return false;
        date = d;
        return true;
    }

    // A login left open from an earlier day is closed at the end of that day and marked as automatic.
    public static async Task CloseStaleSessions(AppDbContext db, AttendanceRules rules)
    {
        var today = Today(rules);
        var stale = await db.Attendance.Where(a => a.LogoutAt == null && a.Date < today).ToListAsync();
        foreach (var s in stale)
        {
            var endOfDay = s.Date.ToDateTime(new TimeOnly(23, 59), DateTimeKind.Unspecified);
            // Stored in UTC: PostgreSQL rejects other offsets for timestamp with time zone.
            s.LogoutAt = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(endOfDay, rules.Zone), TimeSpan.Zero);
            s.AutoClosed = true;
        }
    }

    public static void Audit(AppDbContext db, HttpContext ctx, Guid? actor, string action, string type, string id, string detail = "")
    {
        db.Audit.Add(new AuditEvent
        {
            At = DateTimeOffset.UtcNow,
            ActorId = actor,
            Action = action,
            EntityType = type,
            EntityId = id,
            Detail = detail.Length > 2000 ? detail[..2000] : detail,
            Ip = ctx.Connection.RemoteIpAddress?.ToString(),
        });
    }

    public static string Name(AppUser u) => u.Name;
}

public sealed record UserDto(Guid Id, string Name, string Username, string Role, bool IsActive, Guid? SupervisorId);

public static class Dto
{
    public static UserDto User(AppUser u) => new(u.Id, u.Name, u.Username, u.Role, u.IsActive, u.SupervisorId);
}

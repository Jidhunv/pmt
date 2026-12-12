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
        if (user is not { IsActive: true }) return null;
        // A token from before logout, a password change or a reset no longer matches the stamp, so it is refused.
        return principal.FindFirstValue("stamp") == user.SecurityStamp.ToString() ? user : null;
    }

    // The single access check every endpoint uses. Returns the user, or the response to send instead.
    public static async Task<(AppUser? User, IResult? Deny)> Require(HttpContext ctx, AppDbContext db, string? permission)
    {
        var me = await Me(ctx.User, db);
        if (me is null) return (null, Results.Unauthorized());
        db.Actor = me.Id; // every change saved in this request is recorded against this person
        await EnsureTodaysSession(ctx, db, me);
        if (permission is null) return (me, null);
        if (await HasPermission(db, me, permission)) return (me, null);
        return (null, Results.Json(new { error = "Your role does not allow this." }, statusCode: StatusCodes.Status403Forbidden));
    }

    // Someone who signed in yesterday and is still working after midnight has no session for the new day, because
    // sign-in is the only other place one is started. Team day would show them absent. A request from a valid
    // login (a logout ends every token, so a logged-out person cannot reach this) starts today's session.
    // A session already dated today, open or closed, is left alone, so a manager's correction is not undone.
    private static async Task EnsureTodaysSession(HttpContext ctx, AppDbContext db, AppUser me)
    {
        if (me.Role == BuiltInRoles.Customer) return;
        var rules = ctx.RequestServices.GetRequiredService<AttendanceRules>();
        var today = Today(rules);
        if (await db.Attendance.AnyAsync(a => a.UserId == me.Id && a.Date == today)) return;
        db.Attendance.Add(new AttendanceSession { Id = Guid.NewGuid(), UserId = me.Id, Date = today, LoginAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();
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

        // A work timer left running is closed the same way, so a forgotten timer never counts the night as work.
        var todayStart = Services.Insights.DayStartUtc(today, rules.Zone);
        TimerEndpoints.CloseDay(db, await db.WorkTimers.Where(t => t.StoppedAt == null && t.StartedAt < todayStart).ToListAsync(), rules);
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

    // A file sent as the raw request body. Null when it is empty or over the limit.
    public static async Task<byte[]?> ReadBody(HttpRequest request, int maxBytes)
    {
        if (request.ContentLength > maxBytes) return null;
        using var body = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = await request.Body.ReadAsync(buffer)) > 0)
        {
            if (body.Length + read > maxBytes) return null;
            body.Write(buffer, 0, read);
        }
        return body.Length == 0 ? null : body.ToArray();
    }

    public static string Name(AppUser u) => u.Name;
}

public sealed record UserDto(Guid Id, string Name, string Username, string Role, bool IsActive, Guid? SupervisorId);

public static class Dto
{
    public static UserDto User(AppUser u) => new(u.Id, u.Name, u.Username, u.Role, u.IsActive, u.SupervisorId);
}

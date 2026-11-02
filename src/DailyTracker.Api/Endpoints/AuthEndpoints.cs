using DailyTracker.Api.Config;
using DailyTracker.Api.Data;
using DailyTracker.Api.Security;
using Microsoft.EntityFrameworkCore;

namespace DailyTracker.Api.Endpoints;

public static class AuthEndpoints
{
    private const int MaxFailedLogins = 5;
    private static readonly TimeSpan LockoutPeriod = TimeSpan.FromMinutes(15);

    public static void MapAuthEndpoints(this WebApplication app)
    {
        app.MapPost("/api/auth/login", Login).AllowAnonymous().RequireRateLimiting("login");
        app.MapPost("/api/auth/logout", Logout).RequireAuthorization();
        app.MapPost("/api/auth/change-password", ChangePassword).RequireAuthorization();
        app.MapGet("/api/me", Me).RequireAuthorization();
    }

    public sealed record LoginRequest(string? Username, string? Password);
    public sealed record PasswordRequest(string? Current, string? Next);

    private static async Task<IResult> Login(
        LoginRequest req, AppDbContext db, PasswordService passwords, TokenService tokens, AttendanceRules rules, HttpContext ctx)
    {
        var now = DateTimeOffset.UtcNow;
        var username = (req.Username ?? "").Trim().ToLowerInvariant();
        var user = await db.Users.FirstOrDefaultAsync(u => u.Username == username);

        // One answer for unknown user, wrong password, locked and inactive, so the response reveals nothing about accounts.
        var refused = Results.Json(new { error = "Wrong username or password" }, statusCode: StatusCodes.Status401Unauthorized);

        if (user is null)
        {
            await Task.Delay(300); // slow down name guessing
            return refused;
        }

        if (!user.IsActive || user.LockedUntil is { } until && until > now)
        {
            Common.Audit(db, ctx, user.Id, "auth.login.blocked", "user", user.Id.ToString());
            await db.SaveChangesAsync();
            return refused;
        }

        if (!passwords.Verify(user, req.Password ?? ""))
        {
            user.FailedLogins++;
            if (user.FailedLogins >= MaxFailedLogins)
            {
                user.LockedUntil = now.Add(LockoutPeriod);
                user.FailedLogins = 0;
            }
            Common.Audit(db, ctx, user.Id, "auth.login.failed", "user", user.Id.ToString());
            await db.SaveChangesAsync();
            return refused;
        }

        user.FailedLogins = 0;
        user.LockedUntil = null;
        await Common.CloseStaleSessions(db, rules);

        // Attendance is for team members. Customers sign in to the portal and do not check in.
        if (user.Role != BuiltInRoles.Customer
            && !await db.Attendance.AnyAsync(a => a.UserId == user.Id && a.LogoutAt == null))
        {
            db.Attendance.Add(new AttendanceSession
            {
                Id = Guid.NewGuid(),
                UserId = user.Id,
                Date = Common.Today(rules),
                LoginAt = now,
            });
        }

        Common.Audit(db, ctx, user.Id, "auth.login", "user", user.Id.ToString());
        await db.SaveChangesAsync();
        return Results.Ok(new { token = tokens.Issue(user), user = Dto.User(user) });
    }

    private static async Task<IResult> Logout(HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, null);
        if (deny is not null) return deny;

        var now = DateTimeOffset.UtcNow;
        var open = await db.Attendance.Where(a => a.UserId == me!.Id && a.LogoutAt == null).ToListAsync();
        foreach (var s in open) s.LogoutAt = now;
        Common.Audit(db, ctx, me!.Id, "auth.logout", "user", me.Id.ToString());
        await db.SaveChangesAsync();
        return Results.Ok(new { ok = true });
    }

    private static async Task<IResult> ChangePassword(PasswordRequest req, HttpContext ctx, AppDbContext db, PasswordService passwords)
    {
        var (me, deny) = await Common.Require(ctx, db, null);
        if (deny is not null) return deny;

        if (!passwords.Verify(me!, req.Current ?? ""))
            return Results.BadRequest(new { error = "Current password is wrong" });

        var error = PasswordPolicy.Validate(req.Next, me!.Username);
        if (error is not null) return Results.BadRequest(new { error });

        me.PasswordHash = passwords.Hash(me, req.Next!);
        Common.Audit(db, ctx, me.Id, "auth.password.changed", "user", me.Id.ToString());
        await db.SaveChangesAsync();
        return Results.Ok(new { ok = true });
    }

    // The front end uses the permission list to show only the pages this person may use.
    private static async Task<IResult> Me(HttpContext ctx, AppDbContext db, AttendanceRules rules)
    {
        var (me, deny) = await Common.Require(ctx, db, null);
        if (deny is not null) return deny;

        var permissions = me!.Role == BuiltInRoles.Admin
            ? Perm.All.ToList()
            : (await db.Roles.AsNoTracking().FirstOrDefaultAsync(r => r.Key == me.Role))?.Permissions is { } csv
                ? Common.PermissionList(csv).ToList()
                : [];

        var openSession = await db.Attendance.AnyAsync(a => a.UserId == me.Id && a.LogoutAt == null);
        return Results.Ok(new
        {
            me = Dto.User(me),
            permissions,
            today = Common.Today(rules).ToString("yyyy-MM-dd"),
            lateAfter = rules.LateAfter.ToString("HH:mm"),
            timeZone = rules.Zone.Id,
            openSession,
        });
    }
}

using DailyTracker.Api.Config;
using DailyTracker.Api.Data;
using DailyTracker.Api.Security;
using DailyTracker.Api.Services;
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
        // A session dated today is needed for Team day to show the person as present. An open session from an
        // earlier day does not count for today, so it does not stop today's session being created.
        var sessionDay = Common.Today(rules);
        if (user.Role != BuiltInRoles.Customer
            && !await db.Attendance.AnyAsync(a => a.UserId == user.Id && a.LogoutAt == null && a.Date == sessionDay))
        {
            db.Attendance.Add(new AttendanceSession
            {
                Id = Guid.NewGuid(),
                UserId = user.Id,
                Date = sessionDay,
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
        await TimerEndpoints.StopMine(db, me!.Id, now, "Logged out");
        me!.SecurityStamp = Guid.NewGuid(); // ends this session and every other one of this person's
        Common.Audit(db, ctx, me.Id, "auth.logout", "user", me.Id.ToString());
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
        me.SecurityStamp = Guid.NewGuid(); // every other session ends; this one needs a fresh login too
        Common.Audit(db, ctx, me.Id, "auth.password.changed", "user", me.Id.ToString());
        await db.SaveChangesAsync();
        return Results.Ok(new { ok = true });
    }

    // The front end uses the permission list to show only the pages this person may use.
    private static async Task<IResult> Me(HttpContext ctx, AppDbContext db, AttendanceRules rules, FieldCipher cipher)
    {
        var (me, deny) = await Common.Require(ctx, db, null);
        if (deny is not null) return deny;

        var permissions = me!.Role == BuiltInRoles.Admin
            ? Perm.All.ToList()
            : (await db.Roles.AsNoTracking().FirstOrDefaultAsync(r => r.Key == me.Role))?.Permissions is { } csv
                ? Common.PermissionList(csv).ToList()
                : [];

        var openSession = await db.Attendance.AnyAsync(a => a.UserId == me.Id && a.LogoutAt == null);
        // When the open attendance session began. The header shows it as a live timer.
        var attendanceSince = await db.Attendance.Where(a => a.UserId == me.Id && a.LogoutAt == null)
            .OrderBy(a => a.LoginAt).Select(a => (DateTimeOffset?)a.LoginAt).FirstOrDefaultAsync();
        // A running timer due for its two-hour check is recorded as warned here; it is not stopped by a missed check.
        var timerCheck = await TimerEndpoints.EnforceCheck(db, me.Id, DateTimeOffset.UtcNow);
        var runningItemId = await db.WorkTimers.Where(t => t.UserId == me.Id && t.StoppedAt == null)
            .Select(t => (Guid?)t.ItemId).FirstOrDefaultAsync();
        return Results.Ok(new
        {
            me = Dto.User(me),
            permissions,
            today = Common.Today(rules).ToString("yyyy-MM-dd"),
            lateAfter = rules.LateAfter.ToString("HH:mm"),
            timeZone = rules.Zone.Id,
            openSession,
            attendanceSince,
            runningItemId, // the work this person's timer is running on, shown in the header of every page
            timerCheck,    // when the running timer is due for its two-hour check, and when it was last warned
            // Admins only: whether the stored data must be re-encrypted under the current key (drives the admin alert).
            keyRotation = permissions.Contains(Perm.ManageUsers)
                ? await KeyRotationService.CheckAsync(db, cipher, DateTimeOffset.UtcNow) : null,
        });
    }
}

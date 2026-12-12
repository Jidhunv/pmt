using DailyTracker.Api.Config;
using DailyTracker.Api.Data;
using DailyTracker.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace DailyTracker.Api.Endpoints;

// Attendance, daily logs and presentations. The team's day is one connected view.
public static class DayEndpoints
{
    public sealed record LogRequest(string? Kind, Guid? ItemId, decimal? Hours, string? Text, string? Date);

    public sealed record LogDto(Guid Id, Guid UserId, string Date, string Kind, Guid? ItemId, decimal Hours, string Text, DateTimeOffset CreatedAt);

    public static void MapDayEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api").RequireAuthorization();

        api.MapGet("/day", GetDay);
        api.MapPost("/attendance/{id:guid}/close", CloseSession);

        api.MapGet("/logs", ListLogs);
        api.MapPost("/logs", CreateLog);
        api.MapDelete("/logs/{id:guid}", DeleteLog);

        api.MapPost("/day/{date}/presented", MarkPresented);
        api.MapDelete("/day/{date}/presented", UnmarkPresented);

        api.MapGet("/people", ListPeople);
    }

    private static LogDto ToDto(LogEntry l) =>
        new(l.Id, l.UserId, l.Date.ToString("yyyy-MM-dd"), l.Kind, l.ItemId, l.Hours, l.Text, l.CreatedAt);

    private static async Task<bool> IsPresented(AppDbContext db, Guid userId, DateOnly date) =>
        await db.Presentations.AnyAsync(p => p.UserId == userId && p.Date == date);

    // Team view of one day: everyone's attendance, logs and presentation status.
    private static async Task<IResult> GetDay(string? date, HttpContext ctx, AppDbContext db, AttendanceRules rules)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.ViewTeam);
        if (deny is not null) return deny;

        var day = Common.ParseDate(date, Common.Today(rules));
        await Common.CloseStaleSessions(db, rules);
        await db.SaveChangesAsync();

        // Self scope on the team area: the day shows only this person's own row, logs and presentation mark.
        var selfOnly = await SelfScope.IsSelf(db, me!, SelfScope.Team);
        var users = await db.Users.Where(u => u.IsActive && u.Role != BuiltInRoles.Customer).OrderBy(u => u.Name).ToListAsync();
        if (selfOnly) users = users.Where(u => u.Id == me!.Id).ToList();
        var sessions = await db.Attendance.Where(a => a.Date == day).ToListAsync();
        var logs = await db.Logs.Where(l => l.Date == day).OrderBy(l => l.CreatedAt).ToListAsync();
        if (selfOnly) logs = logs.Where(l => l.UserId == me!.Id).ToList();
        var presented = await db.Presentations.Where(p => p.Date == day).ToListAsync();
        if (selfOnly) presented = presented.Where(p => p.UserId == me!.Id).ToList();
        var names = users.ToDictionary(u => u.Id, u => u.Name);
        var now = DateTimeOffset.UtcNow;

        var attendance = users.Select(u =>
        {
            var a = Calc.Attendance(u.Id, sessions, day, Common.Today(rules), now, rules.Zone, rules.LateAfter);
            return new
            {
                userId = u.Id,
                name = u.Name,
                status = a.Status,
                firstLogin = a.FirstLogin,
                lastLogout = a.LastLogout,
                stillLoggedIn = a.StillLoggedIn,
                openSessionId = a.OpenSessionId,
                minutes = a.Minutes,
            };
        });

        return Results.Ok(new
        {
            date = day.ToString("yyyy-MM-dd"),
            names,
            attendance,
            logs = logs.Select(ToDto),
            presented = presented.Select(p => new { p.UserId, p.MarkedBy, p.MarkedAt }),
        });
    }

    private static async Task<IResult> CloseSession(Guid id, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.ManageAttendance);
        if (deny is not null) return deny;

        var session = await db.Attendance.FirstOrDefaultAsync(a => a.Id == id);
        if (session is null) return Results.NotFound();
        if (await SelfScope.IsSelf(db, me!, SelfScope.Team) && session.UserId != me!.Id) return Results.NotFound();
        if (session.LogoutAt is null)
        {
            session.LogoutAt = DateTimeOffset.UtcNow;
            Common.Audit(db, ctx, me!.Id, "attendance.closed", "attendance", id.ToString(), $"user {session.UserId}");
            await db.SaveChangesAsync();
        }
        return Results.Ok(new { ok = true });
    }

    private static async Task<IResult> ListLogs(Guid? itemId, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.ViewTeam);
        if (deny is not null) return deny;
        if (itemId is null) return Results.BadRequest(new { error = "itemId is required" });
        if (await SelfScope.HidesItem(db, me!, itemId.Value)) return Results.NotFound();

        var logs = await db.Logs.Where(l => l.ItemId == itemId).OrderByDescending(l => l.CreatedAt).Take(500).ToListAsync();
        return Results.Ok(new { logs = logs.Select(ToDto) });
    }

    private static async Task<IResult> CreateLog(LogRequest req, HttpContext ctx, AppDbContext db, AttendanceRules rules)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.LogWork);
        if (deny is not null) return deny;

        var today = Common.Today(rules);
        var date = Common.ParseDate(req.Date, today);
        var canBackdate = await Common.HasPermission(db, me!, Perm.ManageAttendance);

        // Only people with attendance rights can backdate. Everyone else logs for today.
        if (date != today && !canBackdate)
            return Results.BadRequest(new { error = "You can only log work for today." });

        if (await IsPresented(db, me!.Id, date)) // the lock applies to everyone; a manager can undo the presentation first
            return Results.BadRequest(new { error = "This day has been presented and is locked." });

        var text = (req.Text ?? "").Trim();
        if (text.Length is 0)
            return Results.BadRequest(new { error = "Describe what you did. This field cannot be empty." });
        if (text.Length > Common.MaxText)
            return Results.BadRequest(new { error = $"Keep it to {Common.MaxText} characters or fewer." });

        if (req.ItemId is { } itemId && !await db.Items.AnyAsync(i => i.Id == itemId))
            return Results.BadRequest(new { error = "Linked item not found." });

        var log = new LogEntry
        {
            Id = Guid.NewGuid(),
            UserId = me!.Id,
            Date = date,
            Kind = req.Kind is { } kind && LogKinds.All.Contains(kind) ? kind : LogKinds.Work,
            ItemId = req.ItemId,
            Hours = Math.Clamp(req.Hours ?? 0, 0, 24),
            Text = text,
            CreatedAt = DateTimeOffset.UtcNow,
        };
        db.Logs.Add(log);
        Common.Audit(db, ctx, me.Id, "log.created", "log", log.Id.ToString(), $"{log.Kind} on {date:yyyy-MM-dd}");
        await db.SaveChangesAsync();
        return Results.Created((string?)null, ToDto(log));
    }

    private static async Task<IResult> DeleteLog(Guid id, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.LogWork);
        if (deny is not null) return deny;

        var log = await db.Logs.FirstOrDefaultAsync(l => l.Id == id && l.UserId == me!.Id);
        if (log is null) return Results.NotFound();
        if (await IsPresented(db, me!.Id, log.Date))
            return Results.BadRequest(new { error = "This day has been presented and is locked." });

        db.Logs.Remove(log);
        Common.Audit(db, ctx, me!.Id, "log.deleted", "log", id.ToString());
        await db.SaveChangesAsync();
        return Results.Ok(new { ok = true });
    }

    // Presenting your day locks your logs for that day. Anyone can present themselves; others need attendance rights.
    private static async Task<IResult> MarkPresented(string date, Guid? userId, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.LogWork);
        if (deny is not null) return deny;
        if (!DateOnly.TryParseExact(date, "yyyy-MM-dd", out var day)) return Results.BadRequest(new { error = "Bad date." });

        var target = await ResolveTarget(db, me!, userId);
        if (target is null) return Results.Forbid();
        if (!await db.Users.AnyAsync(u => u.Id == target)) return Results.NotFound();

        if (!await db.Presentations.AnyAsync(p => p.UserId == target && p.Date == day))
        {
            db.Presentations.Add(new PresentationRecord
            {
                Id = Guid.NewGuid(), UserId = target.Value, Date = day, MarkedBy = me!.Id, MarkedAt = DateTimeOffset.UtcNow,
            });
            Common.Audit(db, ctx, me.Id, "presentation.marked", "presentation", $"{target}:{day:yyyy-MM-dd}");
            await db.SaveChangesAsync();
        }
        return Results.Ok(new { ok = true });
    }

    private static async Task<IResult> UnmarkPresented(string date, Guid? userId, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.LogWork);
        if (deny is not null) return deny;
        if (!DateOnly.TryParseExact(date, "yyyy-MM-dd", out var day)) return Results.BadRequest(new { error = "Bad date." });

        var target = await ResolveTarget(db, me!, userId);
        if (target is null) return Results.Forbid();

        var record = await db.Presentations.FirstOrDefaultAsync(p => p.UserId == target && p.Date == day);
        if (record is not null)
        {
            db.Presentations.Remove(record);
            Common.Audit(db, ctx, me!.Id, "presentation.unmarked", "presentation", $"{target}:{day:yyyy-MM-dd}");
            await db.SaveChangesAsync();
        }
        return Results.Ok(new { ok = true });
    }

    // Returns whose presentation is being changed. Null means the caller is not allowed to change it.
    private static async Task<Guid?> ResolveTarget(AppDbContext db, AppUser me, Guid? requested)
    {
        if (requested is null || requested == me.Id) return me.Id;
        return await Common.HasPermission(db, me, Perm.ManageAttendance) ? requested : null;
    }

    // Everyone who is active, with their role, so pickers can offer team members or customers as needed.
    private static async Task<IResult> ListPeople(HttpContext ctx, AppDbContext db)
    {
        var (_, deny) = await Common.Require(ctx, db, Perm.ViewTeam);
        if (deny is not null) return deny;
        var people = await db.Users.Where(u => u.IsActive).OrderBy(u => u.Name)
            .Select(u => new { u.Id, u.Name, u.Role }).ToListAsync();
        return Results.Ok(new { people });
    }
}

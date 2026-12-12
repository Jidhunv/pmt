using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DailyTracker.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DailyTracker.Tests.Integration;

// Team day shows a person present only when a session is dated that day. Someone who signed in yesterday and keeps
// working after midnight must not show as absent just because they did not sign in again.
public class TeamPresenceTests(AppFixture app) : IClassFixture<AppFixture>
{
    private static async Task<JsonElement> Json(HttpResponseMessage r)
    {
        var text = await r.Content.ReadAsStringAsync();
        Assert.True(r.IsSuccessStatusCode, $"{(int)r.StatusCode}: {text}");
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    [Fact]
    public async Task PersonStillWorkingAfterMidnightIsPresentOnTheNewDay()
    {
        var admin = app.Factory.CreateClient();
        admin = admin.As(await admin.LoginToken(app.AdminUsername, app.AdminPassword));

        var username = "rollover" + Guid.NewGuid().ToString("N")[..8];
        const string password = "Rollover-Check-2026-x";
        var created = await admin.PostAsJsonAsync("/api/admin/users", new { name = "Rollover Check", username, password, role = "member" });
        Assert.True(created.IsSuccessStatusCode, await created.Content.ReadAsStringAsync());

        var c = app.Factory.CreateClient();
        var person = c.As(await c.LoginToken(username, password));

        // Today's date as the server sees it, and the person's id.
        var today = DateOnly.Parse((await Json(await person.GetAsync("/api/day"))).GetProperty("date").GetString()!);
        Guid userId;
        using (var scope = app.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            userId = (await db.Users.FirstAsync(u => u.Username == username)).Id;

            // Put the person in the state of a login from yesterday: no session for today, one closed session for yesterday.
            db.Attendance.RemoveRange(await db.Attendance.Where(a => a.UserId == userId).ToListAsync());
            var yesterdayLogin = DateTimeOffset.UtcNow.AddDays(-1);
            db.Attendance.Add(new DailyTracker.Api.Data.AttendanceSession
            {
                Id = Guid.NewGuid(), UserId = userId, Date = today.AddDays(-1),
                LoginAt = yesterdayLogin, LogoutAt = yesterdayLogin.AddHours(1),
            });
            await db.SaveChangesAsync();
        }

        // Still working: a request from the same login starts today's session.
        var day = await Json(await person.GetAsync("/api/day"));
        var row = day.GetProperty("attendance").EnumerateArray().First(r => r.GetProperty("name").GetString() == "Rollover Check");
        Assert.NotEqual("absent", row.GetProperty("status").GetString());

        using (var scope = app.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.True(await db.Attendance.AnyAsync(a => a.UserId == userId && a.Date == today));
        }
    }

    // TM-B01: a plain sign-in on the day must show the person present on Team day (not absent) with a session for today.
    [Fact]
    public async Task SigningInTodayShowsThePersonPresentOnTeamDay()
    {
        var admin = app.Factory.CreateClient();
        admin = admin.As(await admin.LoginToken(app.AdminUsername, app.AdminPassword));

        var username = "signin" + Guid.NewGuid().ToString("N")[..8];
        const string password = "Sign-In-Check-2026-x";
        var created = await admin.PostAsJsonAsync("/api/admin/users", new { name = "Sign In Check", username, password, role = "member" });
        Assert.True(created.IsSuccessStatusCode, await created.Content.ReadAsStringAsync());

        var c = app.Factory.CreateClient();
        var person = c.As(await c.LoginToken(username, password));

        var day = await Json(await person.GetAsync("/api/day"));
        var row = day.GetProperty("attendance").EnumerateArray().First(r => r.GetProperty("name").GetString() == "Sign In Check");
        Assert.NotEqual("absent", row.GetProperty("status").GetString());

        using var scope = app.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var userId = (await db.Users.FirstAsync(u => u.Username == username)).Id;
        Assert.True(await db.Attendance.AnyAsync(a => a.UserId == userId && a.LogoutAt == null));
    }
}

using System.Net.Http.Json;
using System.Text.Json;
using DailyTracker.Api.Data;
using DailyTracker.Api.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DailyTracker.Tests.Integration;

// The two-hour check on a running timer. A timer keeps running while the app is closed or the sign-in has expired.
// An unanswered check is recorded as a warning every two hours; it never stops the timer.
public class TimerCheckTests(AppFixture app) : IClassFixture<AppFixture>
{
    private static async Task<JsonElement> Json(HttpResponseMessage r)
    {
        var text = await r.Content.ReadAsStringAsync();
        Assert.True(r.IsSuccessStatusCode, $"{(int)r.StatusCode}: {text}");
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    // Sets the stored times of this person's open timer, the way the clock would have moved on.
    private async Task SetTimer(string userToken, Action<WorkTimer> change)
    {
        using var scope = app.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var uid = scope.ServiceProvider.GetRequiredService<SecureIds>().Decode(userToken)!.Value;
        foreach (var t in await db.WorkTimers.Where(t => t.UserId == uid && t.StoppedAt == null).ToListAsync())
            change(t);
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task AnUnansweredCheckWarnsAgainAndNeverStopsTheTimer()
    {
        var admin = app.Factory.CreateClient();
        admin = admin.As(await admin.LoginToken(app.AdminUsername, app.AdminPassword));

        var username = "chk" + Guid.NewGuid().ToString("N")[..8];
        var password = Secret.New();
        await Json(await admin.PostAsJsonAsync("/api/admin/users", new { name = "Check " + username, username, password, role = "member" }));
        var member = app.Factory.CreateClient();
        member = member.As(await member.LoginToken(username, password));
        var me = await Json(await member.GetAsync("/api/me"));
        var meToken = me.GetProperty("me").GetProperty("id").GetString()!;

        var project = await Json(await admin.PostAsJsonAsync("/api/projects", new { productId = await admin.NewProduct(), plannedHours = 100, name = "Check " + username, deadline = "2099-12-31" }));
        var item = await Json(await admin.PostAsJsonAsync("/api/items", new
        {
            type = "task", title = "Check work", projectId = project.GetProperty("id").GetString(),
            startDate = "2026-01-05", dueDate = "2099-01-06", assigneeIds = new[] { meToken },
        }));
        var itemId = item.GetProperty("id").GetString();
        await Json(await member.PostAsync($"/api/items/{itemId}/timer/start", null));

        // Three hours have passed while the app was closed. The first check is due and is recorded as a warning now.
        await SetTimer(meToken, t => t.StartedAt = DateTimeOffset.UtcNow.AddHours(-3));
        var away = await Json(await member.GetAsync("/api/me"));
        Assert.Equal(itemId, away.GetProperty("runningItemId").GetString());
        var warned = away.GetProperty("timerCheck").GetProperty("warnedAt").GetDateTimeOffset();
        Assert.True(warned > DateTimeOffset.UtcNow.AddMinutes(-5));

        // Nobody answered for five hours. The timer is still running; the warning is recorded again now.
        await SetTimer(meToken, t => t.PromptedAt = DateTimeOffset.UtcNow.AddHours(-5));
        var unanswered = await Json(await member.GetAsync("/api/me"));
        Assert.Equal(itemId, unanswered.GetProperty("runningItemId").GetString());
        Assert.True(unanswered.GetProperty("timerCheck").GetProperty("warnedAt").GetDateTimeOffset() > DateTimeOffset.UtcNow.AddMinutes(-5));

        // A warning less than two hours ago is not repeated yet.
        var repeatedAt = DateTimeOffset.UtcNow.AddMinutes(-30);
        await SetTimer(meToken, t => t.PromptedAt = repeatedAt);
        var soon = await Json(await member.GetAsync("/api/me"));
        var kept = soon.GetProperty("timerCheck").GetProperty("warnedAt").GetDateTimeOffset();
        Assert.True(Math.Abs((kept - repeatedAt).TotalSeconds) < 1);

        // Answering "continue" keeps it running for another two hours and clears the warning.
        var answered = await Json(await member.PostAsJsonAsync("/api/timers/check", new { @continue = true }));
        Assert.True(answered.GetProperty("running").GetBoolean());
        var next = await Json(await member.GetAsync("/api/me"));
        Assert.Equal(JsonValueKind.Null, next.GetProperty("timerCheck").GetProperty("warnedAt").ValueKind);
        Assert.True(next.GetProperty("timerCheck").GetProperty("dueAt").GetDateTimeOffset() > DateTimeOffset.UtcNow.AddHours(1));
    }
}

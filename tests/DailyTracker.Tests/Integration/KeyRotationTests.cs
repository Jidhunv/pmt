using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DailyTracker.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DailyTracker.Tests.Integration;

// Data key rotation: admins are alerted when the stored data has not been re-encrypted under the current key
// (never, after 30 days, or after the key changed), and can run the re-encrypt from the banner.
public class KeyRotationTests(AppFixture app) : IClassFixture<AppFixture>
{
    private static async Task<JsonElement> Json(HttpResponseMessage r)
    {
        var text = await r.Content.ReadAsStringAsync();
        Assert.True(r.IsSuccessStatusCode, $"{(int)r.StatusCode}: {text}");
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    // Moves the latest recorded rotation back in time, the way the calendar would have moved on.
    private async Task AgeLatestRotation(TimeSpan age)
    {
        using var scope = app.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var latest = await db.KeyRotations.OrderByDescending(r => r.At).FirstAsync();
        latest.At = DateTimeOffset.UtcNow - age;
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task AdminIsAlertedUntilReEncryptedAndAgainAfterThirtyDays()
    {
        var admin = app.Factory.CreateClient();
        admin = admin.As(await admin.LoginToken(app.AdminUsername, app.AdminPassword));

        // Run the re-encrypt once so there is a recorded rotation to age.
        var run = await Json(await admin.PostAsync("/api/admin/key-rotation", null));
        Assert.True(run.GetProperty("rows").GetInt32() >= 0);

        var ok = await Json(await admin.GetAsync("/api/admin/key-rotation"));
        Assert.False(ok.GetProperty("due").GetBoolean());
        Assert.Equal("ok", ok.GetProperty("reason").GetString());

        var me = await Json(await admin.GetAsync("/api/me"));
        Assert.False(me.GetProperty("keyRotation").GetProperty("due").GetBoolean());

        // Thirty days later the admin is alerted again.
        await AgeLatestRotation(TimeSpan.FromDays(31));
        var overdue = await Json(await admin.GetAsync("/api/admin/key-rotation"));
        Assert.True(overdue.GetProperty("due").GetBoolean());
        Assert.Equal("overdue", overdue.GetProperty("reason").GetString());
        var meOverdue = await Json(await admin.GetAsync("/api/me"));
        Assert.True(meOverdue.GetProperty("keyRotation").GetProperty("due").GetBoolean());

        // Running the re-encrypt clears the alert.
        await Json(await admin.PostAsync("/api/admin/key-rotation", null));
        var cleared = await Json(await admin.GetAsync("/api/admin/key-rotation"));
        Assert.False(cleared.GetProperty("due").GetBoolean());
    }

    [Fact]
    public async Task OnlyAdminsSeeOrRunTheRotation()
    {
        var admin = app.Factory.CreateClient();
        admin = admin.As(await admin.LoginToken(app.AdminUsername, app.AdminPassword));
        var username = "kr" + Guid.NewGuid().ToString("N")[..8];
        var password = Secret.New();
        await Json(await admin.PostAsJsonAsync("/api/admin/users", new { name = "Rotation " + username, username, password, role = "member" }));
        var member = app.Factory.CreateClient();
        member = member.As(await member.LoginToken(username, password));

        Assert.Equal(HttpStatusCode.Forbidden, (await member.GetAsync("/api/admin/key-rotation")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await member.PostAsync("/api/admin/key-rotation", null)).StatusCode);

        var me = await Json(await member.GetAsync("/api/me"));
        Assert.Equal(JsonValueKind.Null, me.GetProperty("keyRotation").ValueKind);
    }
}

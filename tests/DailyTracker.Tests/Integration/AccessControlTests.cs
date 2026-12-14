using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Npgsql;
using DailyTracker.Tests;
using Xunit;

namespace DailyTracker.Tests.Integration;

public class AccessControlTests(AppFixture app) : IClassFixture<AppFixture>
{
    private static readonly string MemberPassword = Secret.New();

    private async Task<(string memberToken, string memberId)> CreateMemberAsync()
    {
        using var admin = app.Factory.CreateClient();
        admin.As(await admin.LoginToken(app.AdminUsername, app.AdminPassword));
        var username = "member" + Guid.NewGuid().ToString("N")[..8];
        var created = await admin.PostAsJsonAsync("/api/admin/users",
            new { name = "Team Member", username, password = MemberPassword, role = "member" });
        created.EnsureSuccessStatusCode();
        var memberId = JsonDocument.Parse(await created.Content.ReadAsStringAsync()).RootElement.GetProperty("id").GetString()!;

        using var login = app.Factory.CreateClient();
        var memberToken = await login.LoginToken(username, MemberPassword);
        return (memberToken, memberId);
    }

    [Fact]
    public async Task MemberCannotUseAdminEndpointsOrExports()
    {
        var (token, _) = await CreateMemberAsync();
        using var member = app.Factory.CreateClient().As(token);

        Assert.Equal(HttpStatusCode.Forbidden, (await member.GetAsync("/api/admin/users")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await member.GetAsync("/api/admin/audit")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await member.GetAsync("/api/reports/export/logs.csv")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await member.GetAsync("/api/reports/export/attendance.csv")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await member.PostAsJsonAsync("/api/projects", new { name = "Sneaky" })).StatusCode);
    }

    [Fact]
    public async Task MemberCannotBackdateLogs()
    {
        var (token, _) = await CreateMemberAsync();
        using var member = app.Factory.CreateClient().As(token);
        var r = await member.PostAsJsonAsync("/api/logs", new { kind = "work", text = "Yesterday's work", date = "2020-01-01" });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task PresentedDayLocksMemberLogs()
    {
        var (token, _) = await CreateMemberAsync();
        using var member = app.Factory.CreateClient().As(token);
        var today = DateOnly.FromDateTime(DateTime.UtcNow).ToString("yyyy-MM-dd");

        var logged = await member.PostAsJsonAsync("/api/logs", new { kind = "work", text = "Before presenting" });
        Assert.Equal(HttpStatusCode.Created, logged.StatusCode);

        var presented = await member.PostAsync($"/api/day/{today}/presented", null);
        Assert.Equal(HttpStatusCode.OK, presented.StatusCode);

        var after = await member.PostAsJsonAsync("/api/logs", new { kind = "work", text = "After presenting" });
        Assert.Equal(HttpStatusCode.BadRequest, after.StatusCode);
    }

    [Fact]
    public async Task MemberCannotMarkSomeoneElsePresented()
    {
        var (token, _) = await CreateMemberAsync();
        using var member = app.Factory.CreateClient().As(token);
        var today = DateOnly.FromDateTime(DateTime.UtcNow).ToString("yyyy-MM-dd");
        using var admin = app.Factory.CreateClient();
        admin.As(await admin.LoginToken(app.AdminUsername, app.AdminPassword));
        var adminId = JsonDocument.Parse(await (await admin.GetAsync("/api/me")).Content.ReadAsStringAsync())
            .RootElement.GetProperty("me").GetProperty("id").GetString()!;

        // Members may only present themselves, so naming the admin does not change the admin's status.
        await member.PostAsync($"/api/day/{today}/presented?userId={adminId}", null);

        var day = JsonDocument.Parse(await (await admin.GetAsync($"/api/day?date={today}")).Content.ReadAsStringAsync());
        var marked = day.RootElement.GetProperty("presented").EnumerateArray()
            .Select(p => p.GetProperty("userId").GetString()).ToList();
        Assert.DoesNotContain(adminId, marked);
    }

    [Fact]
    public async Task LogTextIsEncryptedInTheDatabase()
    {
        var (token, _) = await CreateMemberAsync();
        using var member = app.Factory.CreateClient().As(token);
        const string secret = "Confidential-Customer-Detail-XYZ";
        (await member.PostAsJsonAsync("/api/logs", new { kind = "note", text = secret })).EnsureSuccessStatusCode();

        await using var conn = app.RawConnection();
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(
            "SELECT \"Text\" FROM logs WHERE \"Text\" LIKE @p ORDER BY \"CreatedAt\" DESC LIMIT 1", conn);
        cmd.Parameters.AddWithValue("p", "enc:v2:%");
        var stored = (string?)await cmd.ExecuteScalarAsync();
        Assert.NotNull(stored);
        Assert.DoesNotContain("Confidential", stored);
    }

    [Fact]
    public async Task InvalidAndOversizedInputIsRejected()
    {
        var (token, _) = await CreateMemberAsync();
        using var member = app.Factory.CreateClient().As(token);
        Assert.Equal(HttpStatusCode.BadRequest, (await member.PostAsJsonAsync("/api/logs", new { kind = "work", text = new string('x', 6000) })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await member.PostAsJsonAsync("/api/items", new { type = "feature", acceptanceCriteria = "Done when the owner agrees.", estimateMinutes = 60, title = "" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await member.PostAsJsonAsync("/api/items", new { type = "bug", stepsToReproduce = "Open the page.", expectedResult = "It loads.", actualResult = "It hangs.", environment = "Chrome", title = "orphan", parentId = Guid.NewGuid() })).StatusCode);
    }

    [Fact]
    public async Task DeactivatedUserIsShutOutImmediately()
    {
        var (token, memberId) = await CreateMemberAsync();
        using var member = app.Factory.CreateClient().As(token);
        Assert.Equal(HttpStatusCode.OK, (await member.GetAsync("/api/me")).StatusCode);

        using var admin = app.Factory.CreateClient();
        admin.As(await admin.LoginToken(app.AdminUsername, app.AdminPassword));
        (await admin.PatchAsJsonAsync($"/api/admin/users/{memberId}", new { isActive = false })).EnsureSuccessStatusCode();

        // The token is still valid by signature, but the account check refuses it straight away.
        Assert.Equal(HttpStatusCode.Unauthorized, (await member.GetAsync("/api/me")).StatusCode);
    }

    [Fact]
    public async Task AdminCannotDemoteOwnAccount()
    {
        using var admin = app.Factory.CreateClient();
        admin.As(await admin.LoginToken(app.AdminUsername, app.AdminPassword));
        var me = JsonDocument.Parse(await (await admin.GetAsync("/api/me")).Content.ReadAsStringAsync());
        var myId = me.RootElement.GetProperty("me").GetProperty("id").GetString()!;
        var r = await admin.PatchAsJsonAsync($"/api/admin/users/{myId}", new { role = "member" });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }
}

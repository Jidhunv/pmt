using System.Net;
using System.Net.Http.Json;
using DailyTracker.Tests;
using Xunit;

namespace DailyTracker.Tests.Integration;

public class AuthTests(AppFixture app) : IClassFixture<AppFixture>
{
    [Fact]
    public async Task HealthIsAnonymousButApiDataIsNot()
    {
        using var http = app.Factory.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/api/health")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.GetAsync("/api/day")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.GetAsync("/api/reports/management")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.GetAsync("/api/admin/users")).StatusCode);
    }

    [Fact]
    public async Task SecurityHeadersArePresent()
    {
        using var http = app.Factory.CreateClient();
        var r = await http.GetAsync("/api/health");
        Assert.Equal("nosniff", r.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("DENY", r.Headers.GetValues("X-Frame-Options").Single());
        Assert.Contains("default-src 'self'", r.Headers.GetValues("Content-Security-Policy").Single());
        Assert.Equal("no-store", r.Headers.GetValues("Cache-Control").Single());
    }

    [Fact]
    public async Task WrongPasswordAndUnknownUserGiveTheSameAnswer()
    {
        using var http = app.Factory.CreateClient();
        var wrongPassword = await http.LoginRaw(app.AdminUsername, Secret.New());
        var unknownUser = await http.LoginRaw("nobody-here", Secret.New());
        Assert.Equal(HttpStatusCode.Unauthorized, wrongPassword.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, unknownUser.StatusCode);
        Assert.Equal(await wrongPassword.Content.ReadAsStringAsync(), await unknownUser.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task AccountLocksAfterFiveFailures()
    {
        using var http = app.Factory.CreateClient();
        var user = "lockme" + Guid.NewGuid().ToString("N")[..6];
        var userPassword = Secret.New();

        using var admin = app.Factory.CreateClient();
        admin.As(await admin.LoginToken(app.AdminUsername, app.AdminPassword));
        var created = await admin.PostAsJsonAsync("/api/admin/users",
            new { name = "Lock Test", username = user, password = userPassword, role = "member" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        for (var i = 0; i < 5; i++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await http.LoginRaw(user, "wrong-password-x")).StatusCode);

        // Even the correct password is refused while the lockout is active.
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.LoginRaw(user, userPassword)).StatusCode);
    }

    [Fact]
    public async Task ChangedPasswordMustMeetPolicy()
    {
        using var admin = app.Factory.CreateClient();
        admin.As(await admin.LoginToken(app.AdminUsername, app.AdminPassword));
        var r = await admin.PostAsJsonAsync("/api/auth/change-password", new { current = app.AdminPassword, next = "short" });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }
}

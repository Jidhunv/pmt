using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DailyTracker.Api.Data;
using DailyTracker.Api.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DailyTracker.Tests.Integration;

// Hours: a project is planned for the hours its project manager enters, plus the build hours of each feature and
// enhancement. Its actual hours are the timer time of every team member. Anyone who can see the project sees whether
// it is healthy or bleeding; only the cost permission sees money.
public class HoursHealthTests(AppFixture app) : IClassFixture<AppFixture>
{
    private static async Task<JsonElement> Json(HttpResponseMessage r)
    {
        var text = await r.Content.ReadAsStringAsync();
        Assert.True(r.IsSuccessStatusCode, $"{(int)r.StatusCode}: {text}");
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    // Moves every open timer of this person back by the given hours, the way the clock would have moved on.
    private async Task RunFor(string userToken, TimeSpan ago)
    {
        using var scope = app.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var uid = scope.ServiceProvider.GetRequiredService<SecureIds>().Decode(userToken)!.Value;
        foreach (var t in await db.WorkTimers.Where(t => t.UserId == uid && t.StoppedAt == null).ToListAsync())
            t.StartedAt = DateTimeOffset.UtcNow - ago;
        await db.SaveChangesAsync();
    }

    private static async Task<HttpClient> NewMember(AppFixture app, HttpClient admin, string prefix, string role = "member")
    {
        var username = prefix + Guid.NewGuid().ToString("N")[..8];
        var password = Secret.New();
        await Json(await admin.PostAsJsonAsync("/api/admin/users", new { name = "Hours " + username, username, password, role }));
        var member = app.Factory.CreateClient();
        return member.As(await member.LoginToken(username, password));
    }

    private static async Task<string> MyId(HttpClient http) =>
        (await Json(await http.GetAsync("/api/me"))).GetProperty("me").GetProperty("id").GetString()!;

    [Fact]
    public async Task ProjectNeedsPlannedHoursAndFeaturesNeedBuildHours()
    {
        var admin = app.Factory.CreateClient();
        admin = admin.As(await admin.LoginToken(app.AdminUsername, app.AdminPassword));
        var productId = await admin.NewProduct();

        var noHours = await admin.PostAsJsonAsync("/api/projects", new { name = "No hours " + Guid.NewGuid().ToString("N")[..6], productId });
        Assert.Equal(HttpStatusCode.BadRequest, noHours.StatusCode);
        Assert.Contains("planned", await noHours.Content.ReadAsStringAsync());

        var project = await Json(await admin.PostAsJsonAsync("/api/projects", new { name = "Hours " + Guid.NewGuid().ToString("N")[..6], productId, plannedHours = 10 }));
        var projectId = project.GetProperty("id").GetString();

        var noEstimate = await admin.PostAsJsonAsync("/api/items", new { type = "feature", acceptanceCriteria = "Done when the owner agrees.", title = "No estimate", projectId });
        Assert.Equal(HttpStatusCode.BadRequest, noEstimate.StatusCode);
        Assert.Contains("hours to build", await noEstimate.Content.ReadAsStringAsync());

        var withEstimate = await admin.PostAsJsonAsync("/api/items", new { type = "feature", acceptanceCriteria = "Done when the owner agrees.", title = "With estimate", projectId, estimateMinutes = 60 });
        Assert.Equal(HttpStatusCode.Created, withEstimate.StatusCode);
    }

    [Fact]
    public async Task PlannedHoursGrowWithFeaturesAndActualCountsEveryTeamMemberThenBleeds()
    {
        var admin = app.Factory.CreateClient();
        admin = admin.As(await admin.LoginToken(app.AdminUsername, app.AdminPassword));
        var developer = await NewMember(app, admin, "dev");
        var tester = await NewMember(app, admin, "tst");
        var devId = await MyId(developer);
        var testerId = await MyId(tester);

        var project = await Json(await admin.PostAsJsonAsync("/api/projects", new { name = "Team " + Guid.NewGuid().ToString("N")[..6], productId = await admin.NewProduct(), plannedHours = 10 }));
        var projectId = project.GetProperty("id").GetString();
        // One feature of two hours: planned becomes ten plus two = twelve hours.
        var feature = await Json(await admin.PostAsJsonAsync("/api/items", new
        {
            type = "feature", acceptanceCriteria = "Done when the owner agrees.", title = "Build it", projectId, estimateMinutes = 120,
            assigneeIds = new[] { devId, testerId }, startDate = "2026-01-05", dueDate = "2099-01-06",
        }));
        var itemId = feature.GetProperty("id").GetString();

        await Json(await developer.PostAsync($"/api/items/{itemId}/timer/start", null));
        await Json(await tester.PostAsync($"/api/items/{itemId}/timer/start", null));
        await RunFor(devId, TimeSpan.FromHours(3));
        await RunFor(testerId, TimeSpan.FromHours(2));

        var healthy = await Json(await developer.GetAsync($"/api/projects/{projectId}/hours"));
        Assert.Equal(12m, healthy.GetProperty("plannedHours").GetDecimal());
        Assert.Equal(5m, healthy.GetProperty("actualHours").GetDecimal()); // developer 3 h + tester 2 h
        Assert.Equal("healthy", healthy.GetProperty("status").GetString());
        // The people on the project see hours only, never money.
        Assert.DoesNotContain("cost", healthy.GetRawText(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("rate", healthy.GetRawText(), StringComparison.OrdinalIgnoreCase);

        await RunFor(devId, TimeSpan.FromHours(10));
        await RunFor(testerId, TimeSpan.FromHours(10));
        var bleeding = await Json(await admin.GetAsync($"/api/projects/{projectId}/hours"));
        Assert.Equal("bleeding", bleeding.GetProperty("status").GetString());

        // Money is for the super admin only: a team member is refused the cost report.
        Assert.Equal(HttpStatusCode.Forbidden, (await developer.GetAsync("/api/admin/project-cost")).StatusCode);
        var cost = await Json(await admin.GetAsync("/api/admin/project-cost"));
        Assert.True(cost.GetProperty("projects").GetArrayLength() >= 1);
    }
}

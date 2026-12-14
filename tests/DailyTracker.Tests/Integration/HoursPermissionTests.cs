using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace DailyTracker.Tests.Integration;

// Hours on a task need "Set task hours" (supervisor). Hours on a feature or enhancement also come from project managers.
public class HoursPermissionTests(AppFixture app) : IClassFixture<AppFixture>
{
    private async Task<HttpClient> SignedInAs(string role)
    {
        using var admin = app.Factory.CreateClient();
        var adminClient = admin.As(await admin.LoginToken(app.AdminUsername, app.AdminPassword));
        var username = role + Guid.NewGuid().ToString("N")[..8];
        var password = Secret.New();
        var created = await adminClient.PostAsJsonAsync("/api/admin/users", new { name = "Hours " + role, username, password, role });
        created.EnsureSuccessStatusCode();
        var c = app.Factory.CreateClient();
        return c.As(await c.LoginToken(username, password));
    }

    private static async Task<string> NewProjectId(HttpClient client)
    {
        var r = await client.PostAsJsonAsync("/api/projects", new { productId = await client.NewProduct(), plannedHours = 100, name = "Hours project " + Guid.NewGuid().ToString("N")[..6] });
        r.EnsureSuccessStatusCode();
        return JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.GetProperty("id").GetString()!;
    }

    [Fact]
    public async Task MemberCannotSetHoursOnATask_ButCanCreateOneWithoutHours()
    {
        var member = await SignedInAs("member");
        var admin = app.Factory.CreateClient();
        var projectId = await NewProjectId(admin.As(await admin.LoginToken(app.AdminUsername, app.AdminPassword)));

        var withHours = await member.PostAsJsonAsync("/api/items", new { type = "task", title = "Hours task", projectId, startDate = "2026-12-01", dueDate = "2026-12-05", estimateMinutes = 120 });
        Assert.Equal(HttpStatusCode.Forbidden, withHours.StatusCode);

        var withoutHours = await member.PostAsJsonAsync("/api/items", new { type = "task", title = "No hours task", projectId, startDate = "2026-12-01", dueDate = "2026-12-05" });
        Assert.True(withoutHours.IsSuccessStatusCode, await withoutHours.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task ManagerCanSetHoursOnAFeature_ButNotOnATask()
    {
        var manager = await SignedInAs("manager");
        var projectId = await NewProjectId(manager);

        var feature = await manager.PostAsJsonAsync("/api/items", new { type = "feature", acceptanceCriteria = "Done when the owner agrees.", title = "Manager feature", projectId, estimateMinutes = 480 });
        Assert.True(feature.IsSuccessStatusCode, await feature.Content.ReadAsStringAsync());

        var task = await manager.PostAsJsonAsync("/api/items", new { type = "task", title = "Manager task", projectId, startDate = "2026-12-01", dueDate = "2026-12-05", estimateMinutes = 60 });
        Assert.Equal(HttpStatusCode.Forbidden, task.StatusCode);
    }

    [Fact]
    public async Task MemberCannotCreateAFeature()
    {
        var member = await SignedInAs("member");
        var projectId = await NewProjectId(await SignedInAs("manager"));
        var feature = await member.PostAsJsonAsync("/api/items", new { type = "feature", acceptanceCriteria = "Done when the owner agrees.", title = "Member feature", projectId, estimateMinutes = 480 });
        Assert.Equal(HttpStatusCode.Forbidden, feature.StatusCode);
    }
}

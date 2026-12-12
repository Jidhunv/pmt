using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DailyTracker.Api.Security;
using DailyTracker.Tests;
using Xunit;

namespace DailyTracker.Tests.Integration;

public class WorkflowTests(AppFixture app) : IClassFixture<AppFixture>
{
    private async Task<HttpClient> AdminAsync()
    {
        var admin = app.Factory.CreateClient();
        admin.As(await admin.LoginToken(app.AdminUsername, app.AdminPassword));
        return admin;
    }

    private static string Id(JsonElement root) => root.GetProperty("id").GetString()!;

    [Fact]
    public async Task ResponsesNeverCarryRawGuids()
    {
        using var admin = await AdminAsync();
        var projects = await admin.GetStringAsync("/api/projects");
        var me = await admin.GetStringAsync("/api/me");
        Assert.DoesNotMatch("[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}", projects);
        Assert.DoesNotMatch("[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}", me);
    }

    [Fact]
    public async Task CustomRoleOnlyGetsItsPermissions()
    {
        using var admin = await AdminAsync();
        var roleKey = "viewer-" + Guid.NewGuid().ToString("N")[..6];
        var role = await admin.PostAsJsonAsync("/api/admin/roles",
            new { key = roleKey, name = "Viewer", description = "Look only", permissions = new[] { "team.view" } });
        Assert.Equal(HttpStatusCode.Created, role.StatusCode);

        var username = "viewer" + Guid.NewGuid().ToString("N")[..6];
        var password = Secret.New();
        (await admin.PostAsJsonAsync("/api/admin/users",
            new { name = "Viewer Person", username, password, role = roleKey })).EnsureSuccessStatusCode();

        using var viewer = app.Factory.CreateClient();
        viewer.As(await viewer.LoginToken(username, password));
        Assert.Equal(HttpStatusCode.OK, (await viewer.GetAsync("/api/projects")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsJsonAsync("/api/projects", new { name = "Not allowed" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.GetAsync("/api/admin/roles")).StatusCode);
    }

    [Fact]
    public async Task TaskCanHaveSeveralAssigneesAndKeepsItsTimeline()
    {
        using var admin = await AdminAsync();
        var adminMe = JsonDocument.Parse(await (await admin.GetAsync("/api/me")).Content.ReadAsStringAsync());
        var adminId = adminMe.RootElement.GetProperty("me").GetProperty("id").GetString()!;

        var username = "second" + Guid.NewGuid().ToString("N")[..6];
        var created = await admin.PostAsJsonAsync("/api/admin/users",
            new { name = "Second Person", username, password = Secret.New(), role = "member" });
        created.EnsureSuccessStatusCode();
        var secondId = Id(JsonDocument.Parse(await created.Content.ReadAsStringAsync()).RootElement);

        var projectId = JsonDocument.Parse(await (await admin.PostAsJsonAsync("/api/projects", new { productId = await admin.NewProduct(), plannedHours = 100, name = "Shared project " + Guid.NewGuid().ToString("N")[..6] })).Content.ReadAsStringAsync())
            .RootElement.GetProperty("id").GetString();
        var task = await admin.PostAsJsonAsync("/api/items", new
        {
            type = "task", title = "Shared task", startDate = "2026-01-05", dueDate = "2026-01-06", projectId, assigneeIds = new[] { adminId, secondId }, storyPoints = 3,
        });
        task.EnsureSuccessStatusCode();
        var taskId = Id(JsonDocument.Parse(await task.Content.ReadAsStringAsync()).RootElement);

        var step = await admin.PostAsJsonAsync($"/api/items/{taskId}/steps", new { kind = "started" });
        Assert.Equal(HttpStatusCode.OK, step.StatusCode);

        var detail = JsonDocument.Parse(await (await admin.GetAsync($"/api/items/{taskId}")).Content.ReadAsStringAsync()).RootElement;
        Assert.Equal(2, detail.GetProperty("item").GetProperty("assignees").GetArrayLength());
        Assert.True(detail.GetProperty("timeline").GetArrayLength() >= 2); // assigned, then started
    }
}

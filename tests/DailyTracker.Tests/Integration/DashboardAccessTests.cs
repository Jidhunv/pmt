using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DailyTracker.Tests;
using Xunit;

namespace DailyTracker.Tests.Integration;

public class DashboardAccessTests(AppFixture app) : IClassFixture<AppFixture>
{
    private async Task<(string id, string token)> PersonAsync(HttpClient admin, string name, string? supervisorId = null)
    {
        var username = "dash" + Guid.NewGuid().ToString("N")[..8];
        var password = Secret.New();
        var created = await admin.PostAsJsonAsync("/api/admin/users",
            new { name, username, password, role = "member", supervisorId });
        created.EnsureSuccessStatusCode();
        var id = JsonDocument.Parse(await created.Content.ReadAsStringAsync()).RootElement.GetProperty("id").GetString()!;
        using var login = app.Factory.CreateClient();
        return (id, await login.LoginToken(username, password));
    }

    private static async Task<int> PendingTasksAsync(HttpClient client)
    {
        var doc = JsonDocument.Parse(await (await client.GetAsync("/api/dashboard")).Content.ReadAsStringAsync());
        return doc.RootElement.GetProperty("achievement").EnumerateArray()
            .Single(r => r.GetProperty("kind").GetString() == "task").GetProperty("pending").GetInt32();
    }

    [Fact]
    public async Task SupervisorSeesWorkOfThePeopleBelowThem()
    {
        using var admin = app.Factory.CreateClient();
        admin.As(await admin.LoginToken(app.AdminUsername, app.AdminPassword));

        var (bossId, bossToken) = await PersonAsync(admin, "Boss");
        var (_, reportToken) = await PersonAsync(admin, "Report", bossId);
        var (_, outsiderToken) = await PersonAsync(admin, "Outsider");

        // Give the report a task. The report's own id is needed in the assignee list.
        var reportId = JsonDocument.Parse(await (await admin.GetAsync("/api/admin/users")).Content.ReadAsStringAsync())
            .RootElement.GetProperty("users").EnumerateArray().Single(u => u.GetProperty("name").GetString() == "Report")
            .GetProperty("id").GetString()!;
        var projectId = JsonDocument.Parse(await (await admin.PostAsJsonAsync("/api/projects", new { productId = await admin.NewProduct(), plannedHours = 100, name = "Report project " + Guid.NewGuid().ToString("N")[..6] })).Content.ReadAsStringAsync())
            .RootElement.GetProperty("id").GetString();
        (await admin.PostAsJsonAsync("/api/items", new { type = "task", title = "Report's task", startDate = "2026-01-05", dueDate = "2026-01-06", projectId, assigneeIds = new[] { reportId } })).EnsureSuccessStatusCode();

        using var report = app.Factory.CreateClient().As(reportToken);
        using var boss = app.Factory.CreateClient().As(bossToken);
        using var outsider = app.Factory.CreateClient().As(outsiderToken);

        Assert.Equal(1, await PendingTasksAsync(report));
        Assert.Equal(1, await PendingTasksAsync(boss));
        Assert.Equal(0, await PendingTasksAsync(outsider));
    }

    [Fact]
    public async Task CustomersCannotOpenTheDashboard()
    {
        using var admin = app.Factory.CreateClient();
        admin.As(await admin.LoginToken(app.AdminUsername, app.AdminPassword));
        var username = "cust" + Guid.NewGuid().ToString("N")[..8];
        var password = Secret.New();
        (await admin.PostAsJsonAsync("/api/admin/users", new { name = "Cust", username, password, role = "customer" })).EnsureSuccessStatusCode();
        using var login = app.Factory.CreateClient();
        using var customer = app.Factory.CreateClient().As(await login.LoginToken(username, password));
        Assert.Equal(HttpStatusCode.Forbidden, (await customer.GetAsync("/api/dashboard")).StatusCode);
    }

    [Fact]
    public async Task ReportingLoopIsRefusedByTheApi()
    {
        using var admin = app.Factory.CreateClient();
        admin.As(await admin.LoginToken(app.AdminUsername, app.AdminPassword));
        var (aId, _) = await PersonAsync(admin, "Loop A");
        var (bId, _) = await PersonAsync(admin, "Loop B", aId);

        // A already reports to nobody; making B the boss of A would close a loop.
        var r = await admin.PatchAsJsonAsync($"/api/admin/users/{aId}", new { supervisorId = bId });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }
}

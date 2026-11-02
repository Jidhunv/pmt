using System.Net;
using System.Net.Http.Json;
using DailyTracker.Tests;
using Xunit;

namespace DailyTracker.Tests.Integration;

public class CustomerMetricsAccessTests(AppFixture app) : IClassFixture<AppFixture>
{
    private async Task<HttpClient> AdminAsync()
    {
        var admin = app.Factory.CreateClient();
        admin.As(await admin.LoginToken(app.AdminUsername, app.AdminPassword));
        return admin;
    }

    // Creates a role with the given permissions and a person who has it. Returns that person's token.
    private async Task<string> PersonWithRoleAsync(HttpClient admin, params string[] permissions)
    {
        var roleKey = "tester-" + Guid.NewGuid().ToString("N")[..8];
        (await admin.PostAsJsonAsync("/api/admin/roles",
            new { key = roleKey, name = "Tester role", description = "test", permissions })).EnsureSuccessStatusCode();

        var username = "person" + Guid.NewGuid().ToString("N")[..8];
        var password = Secret.New();
        (await admin.PostAsJsonAsync("/api/admin/users",
            new { name = "Test Person", username, password, role = roleKey })).EnsureSuccessStatusCode();

        using var login = app.Factory.CreateClient();
        return await login.LoginToken(username, password);
    }

    [Fact]
    public async Task ManagementReportsDoNotGiveCustomerMetrics()
    {
        using var admin = await AdminAsync();
        var token = await PersonWithRoleAsync(admin, "reports.management");
        using var person = app.Factory.CreateClient().As(token);

        Assert.Equal(HttpStatusCode.Forbidden, (await person.GetAsync("/api/reports/customers")).StatusCode);
        // The rest of the management summary is still available to them.
        Assert.Equal(HttpStatusCode.OK, (await person.GetAsync("/api/reports/management")).StatusCode);
    }

    [Fact]
    public async Task CustomerMetricsNeedTheirOwnPermission()
    {
        using var admin = await AdminAsync();
        var token = await PersonWithRoleAsync(admin, "customers.metrics");
        using var person = app.Factory.CreateClient().As(token);

        Assert.Equal(HttpStatusCode.OK, (await person.GetAsync("/api/reports/customers")).StatusCode);
    }

    [Fact]
    public async Task MembersAndManagersHaveNoCustomerMetricsByDefault()
    {
        using var admin = await AdminAsync();
        var roles = await admin.GetFromJsonAsync<System.Text.Json.JsonElement>("/api/admin/roles");
        foreach (var role in roles.GetProperty("roles").EnumerateArray())
        {
            var key = role.GetProperty("key").GetString();
            var perms = role.GetProperty("permissions").EnumerateArray().Select(p => p.GetString()).ToList();
            if (key == "admin") Assert.Contains("customers.metrics", perms);
            else if (key is "manager" or "member" or "customer") Assert.DoesNotContain("customers.metrics", perms);
        }
    }
}

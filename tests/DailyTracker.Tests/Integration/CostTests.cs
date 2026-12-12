using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DailyTracker.Tests;
using Xunit;

namespace DailyTracker.Tests.Integration;

public class CostTests(AppFixture app) : IClassFixture<AppFixture>
{
    private async Task<HttpClient> AdminAsync()
    {
        var admin = app.Factory.CreateClient();
        admin.As(await admin.LoginToken(app.AdminUsername, app.AdminPassword));
        return admin;
    }

    private static string IdOf(string json) => JsonDocument.Parse(json).RootElement.GetProperty("id").GetString()!;

    private async Task<string> ProjectAsync(HttpClient admin)
    {
        var r = await admin.PostAsJsonAsync("/api/projects", new { productId = await admin.NewProduct(), plannedHours = 100, name = "Cost project " + Guid.NewGuid().ToString("N")[..6] });
        r.EnsureSuccessStatusCode();
        return IdOf(await r.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task ManagerCanRecordCostsButMembersCannot()
    {
        using var admin = await AdminAsync();
        var project = await ProjectAsync(admin);

        var memberUser = "costmem" + Guid.NewGuid().ToString("N")[..6];
        var password = Secret.New();
        (await admin.PostAsJsonAsync("/api/admin/users", new { name = "Plain Member", username = memberUser, password, role = "member" })).EnsureSuccessStatusCode();
        using var login = app.Factory.CreateClient();
        using var member = app.Factory.CreateClient().As(await login.LoginToken(memberUser, password));

        var body = new { category = "Travel", amount = 100 };
        Assert.Equal(HttpStatusCode.Forbidden, (await member.PostAsJsonAsync($"/api/projects/{project}/costs", body)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await member.GetAsync($"/api/projects/{project}/costs")).StatusCode);

        // The default Manager role includes cost management in a fresh database.
        var managerUser = "costmgr" + Guid.NewGuid().ToString("N")[..6];
        (await admin.PostAsJsonAsync("/api/admin/users", new { name = "Cost Manager", username = managerUser, password, role = "manager" })).EnsureSuccessStatusCode();
        using var manager = app.Factory.CreateClient().As(await login.LoginToken(managerUser, password));
        Assert.Equal(HttpStatusCode.Created, (await manager.PostAsJsonAsync($"/api/projects/{project}/costs", body)).StatusCode);
    }

    [Fact]
    public async Task AmountMustBePositiveAndCurrencyValid()
    {
        using var admin = await AdminAsync();
        var project = await ProjectAsync(admin);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync($"/api/projects/{project}/costs", new { category = "Hosting", amount = -5 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync($"/api/projects/{project}/costs", new { category = "Hosting", amount = 5, currency = "RUPEE" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync($"/api/projects/{project}/costs", new { category = "", amount = 5 })).StatusCode);
    }

    [Fact]
    public async Task NewSupplierNamesAreAddedOnceAndReused()
    {
        using var admin = await AdminAsync();
        var project = await ProjectAsync(admin);
        var name = "Supplier " + Guid.NewGuid().ToString("N")[..6];

        (await admin.PostAsJsonAsync($"/api/projects/{project}/costs", new { category = "Software", amount = 10, supplierName = name })).EnsureSuccessStatusCode();
        (await admin.PostAsJsonAsync($"/api/projects/{project}/costs", new { category = "Software", amount = 20, supplierName = name.ToUpperInvariant() })).EnsureSuccessStatusCode();

        var suppliers = JsonDocument.Parse(await (await admin.GetAsync("/api/suppliers")).Content.ReadAsStringAsync())
            .RootElement.GetProperty("suppliers").EnumerateArray().Where(s => s.GetProperty("name").GetString()!.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
        Assert.Single(suppliers);

        var list = JsonDocument.Parse(await (await admin.GetAsync($"/api/projects/{project}/costs")).Content.ReadAsStringAsync()).RootElement;
        Assert.Equal(30m, list.GetProperty("totals").EnumerateArray().Single().GetProperty("amount").GetDecimal());
    }

    [Fact]
    public async Task CostTextIsEncryptedInTheDatabase()
    {
        using var admin = await AdminAsync();
        var project = await ProjectAsync(admin);
        const string secret = "Confidential-Invoice-Note-QZ";
        (await admin.PostAsJsonAsync($"/api/projects/{project}/costs", new { category = "Legal", amount = 1, description = secret })).EnsureSuccessStatusCode();

        await using var conn = app.RawConnection();
        await conn.OpenAsync();
        await using var cmd = new Npgsql.NpgsqlCommand("SELECT \"Description\" FROM project_costs WHERE \"Description\" LIKE @p LIMIT 1", conn);
        cmd.Parameters.AddWithValue("p", "enc:v2:%");
        var stored = (string?)await cmd.ExecuteScalarAsync();
        Assert.NotNull(stored);
        Assert.DoesNotContain("Confidential", stored);
    }
}

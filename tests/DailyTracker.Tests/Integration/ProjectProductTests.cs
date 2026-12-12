using System.Net;
using System.Net.Http.Json;
using DailyTracker.Tests;
using Xunit;

namespace DailyTracker.Tests.Integration;

// PR-B01: a new project must name the product it delivers.
public class ProjectProductTests(AppFixture app) : IClassFixture<AppFixture>
{
    private async Task<HttpClient> AdminAsync()
    {
        var admin = app.Factory.CreateClient();
        admin.As(await admin.LoginToken(app.AdminUsername, app.AdminPassword));
        return admin;
    }

    [Fact]
    public async Task ProjectWithoutProductIsRefused()
    {
        var admin = await AdminAsync();
        var r = await admin.PostAsJsonAsync("/api/projects", new { name = "No product " + Guid.NewGuid().ToString("N")[..6], deadline = "2099-01-01" });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains("product", await r.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task ProjectWithUnknownProductIsRefused()
    {
        var admin = await AdminAsync();
        var r = await admin.PostAsJsonAsync("/api/projects", new { name = "Bad product", productId = Guid.NewGuid() });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task ProjectWithProductIsCreated()
    {
        var admin = await AdminAsync();
        var productId = await admin.NewProduct();
        var r = await admin.PostAsJsonAsync("/api/projects", new { name = "With product " + Guid.NewGuid().ToString("N")[..6], productId, plannedHours = 100 });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
    }
}

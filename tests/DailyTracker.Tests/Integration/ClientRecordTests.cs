using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DailyTracker.Tests;
using Npgsql;
using Xunit;

namespace DailyTracker.Tests.Integration;

public class ClientRecordTests(AppFixture app) : IClassFixture<AppFixture>
{
    private async Task<HttpClient> AdminAsync()
    {
        var admin = app.Factory.CreateClient();
        admin.As(await admin.LoginToken(app.AdminUsername, app.AdminPassword));
        return admin;
    }

    private static string IdOf(string json) => JsonDocument.Parse(json).RootElement.GetProperty("id").GetString()!;

    [Fact]
    public async Task ClientCanBeCreatedWithContactsAndLinkedToProjects()
    {
        using var admin = await AdminAsync();
        var created = await admin.PostAsJsonAsync("/api/clients", new
        {
            name = "Test Client " + Guid.NewGuid().ToString("N")[..6],
            mainContact = "Lead Person", phone = "+91 90000 00001", email = "lead@client.example",
            website = "https://client.example", about = "Makes things",
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var clientId = IdOf(await created.Content.ReadAsStringAsync());

        var contact = await admin.PostAsJsonAsync($"/api/clients/{clientId}/contacts",
            new { name = "Escalation Person", role = "Director", phone = "+91 90000 00002", email = "esc@client.example", escalationLevel = 3 });
        Assert.Equal(HttpStatusCode.Created, contact.StatusCode);

        var project = await admin.PostAsJsonAsync("/api/projects", new { productId = await admin.NewProduct(), plannedHours = 100, name = "Client project", deadline = "2027-03-01" });
        var projectId = IdOf(await project.Content.ReadAsStringAsync());
        var link = await admin.PostAsJsonAsync($"/api/clients/{clientId}/projects",
            new { projectId, startDate = "2026-11-01", endDate = "2027-02-01", shortDescription = "Rollout" });
        Assert.Equal(HttpStatusCode.OK, link.StatusCode);

        var detail = JsonDocument.Parse(await (await admin.GetAsync($"/api/clients/{clientId}")).Content.ReadAsStringAsync()).RootElement;
        Assert.Equal(1, detail.GetProperty("contacts").GetArrayLength());
        Assert.Equal(1, detail.GetProperty("projects").GetArrayLength());
    }

    [Fact]
    public async Task InvalidEmailAndEscalationLevelAreRefused()
    {
        using var admin = await AdminAsync();
        var bad = await admin.PostAsJsonAsync("/api/clients", new { name = "Bad Email Client", email = "not-an-email" });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);

        var created = await admin.PostAsJsonAsync("/api/clients", new { name = "Level Client " + Guid.NewGuid().ToString("N")[..6] });
        var clientId = IdOf(await created.Content.ReadAsStringAsync());
        var level = await admin.PostAsJsonAsync($"/api/clients/{clientId}/contacts", new { name = "Too High", escalationLevel = 9 });
        Assert.Equal(HttpStatusCode.BadRequest, level.StatusCode);
    }

    [Fact]
    public async Task MembersCanViewButNotChangeClients()
    {
        using var admin = await AdminAsync();
        var created = await admin.PostAsJsonAsync("/api/clients", new { name = "Read Only Client " + Guid.NewGuid().ToString("N")[..6] });
        var clientId = IdOf(await created.Content.ReadAsStringAsync());

        var username = "clientmem" + Guid.NewGuid().ToString("N")[..6];
        var password = Secret.New();
        (await admin.PostAsJsonAsync("/api/admin/users", new { name = "Member", username, password, role = "member" })).EnsureSuccessStatusCode();
        using var login = app.Factory.CreateClient();
        using var member = app.Factory.CreateClient().As(await login.LoginToken(username, password));

        Assert.Equal(HttpStatusCode.OK, (await member.GetAsync($"/api/clients/{clientId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await member.PostAsJsonAsync("/api/clients", new { name = "Nope" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await member.DeleteAsync($"/api/clients/{clientId}")).StatusCode);
    }

    [Fact]
    public async Task ClientContactDetailsAreEncryptedInTheDatabase()
    {
        using var admin = await AdminAsync();
        const string phone = "+91 77777 12345";
        var created = await admin.PostAsJsonAsync("/api/clients", new { name = "Encrypted Client " + Guid.NewGuid().ToString("N")[..6], phone });
        created.EnsureSuccessStatusCode();

        await using var conn = app.RawConnection();
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand("SELECT \"Phone\" FROM clients WHERE \"Phone\" LIKE 'enc:v2:%' LIMIT 1", conn);
        var stored = (string?)await cmd.ExecuteScalarAsync();
        Assert.NotNull(stored);
        Assert.DoesNotContain("77777", stored);
    }

    [Fact]
    public async Task ProjectDocumentAndMilestonesAreSaved()
    {
        using var admin = await AdminAsync();
        var project = await admin.PostAsJsonAsync("/api/projects", new { productId = await admin.NewProduct(), plannedHours = 100, name = "Doc project", deadline = "2027-01-10" });
        var projectId = IdOf(await project.Content.ReadAsStringAsync());

        var doc = await admin.PutAsJsonAsync($"/api/projects/{projectId}/document",
            new { requirements = "Offline sales", approach = "Two-week sprints" });
        Assert.Equal(HttpStatusCode.OK, doc.StatusCode);

        var milestone = await admin.PostAsJsonAsync($"/api/projects/{projectId}/milestones", new { title = "UAT", dueDate = "2026-12-15" });
        Assert.Equal(HttpStatusCode.Created, milestone.StatusCode);
        var milestoneId = IdOf(await milestone.Content.ReadAsStringAsync());
        (await admin.PatchAsJsonAsync($"/api/milestones/{milestoneId}", new { status = "done" })).EnsureSuccessStatusCode();

        var read = JsonDocument.Parse(await (await admin.GetAsync($"/api/projects/{projectId}/document")).Content.ReadAsStringAsync()).RootElement;
        Assert.Equal("Offline sales", read.GetProperty("requirements").GetString());
        Assert.Equal("done", read.GetProperty("milestones")[0].GetProperty("status").GetString());
    }
}

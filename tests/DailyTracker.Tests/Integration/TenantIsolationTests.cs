using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DailyTracker.Tests;
using Xunit;

namespace DailyTracker.Tests.Integration;

// Automated tenant-isolation check, in the spirit of a VAPT broken-access-control test.
// Two clients, each with its own portal login, project, issues and records. Client A's login is then tried against
// every customer and staff route using Client B's identifiers. Any route that gives B's data to A is listed.
public class TenantIsolationTests(AppFixture app) : IClassFixture<AppFixture>
{
    private static string Str(JsonElement e, string name) => e.GetProperty(name).GetString()!;

    private static JsonElement Json(string body) => JsonDocument.Parse(body).RootElement;

    private async Task<HttpClient> AdminAsync()
    {
        var admin = app.Factory.CreateClient();
        admin.As(await admin.LoginToken(app.AdminUsername, app.AdminPassword));
        return admin;
    }

    private async Task<(string userId, HttpClient client)> CustomerAsync(HttpClient admin, string label)
    {
        var username = "tenant" + label + Guid.NewGuid().ToString("N")[..6];
        var password = Secret.New();
        var r = await admin.PostAsJsonAsync("/api/admin/users", new { name = "Client " + label, username, password, role = "customer" });
        r.EnsureSuccessStatusCode();
        var id = Str(Json(await r.Content.ReadAsStringAsync()), "id");
        var login = app.Factory.CreateClient();
        var token = await login.LoginToken(username, password);
        return (id, app.Factory.CreateClient().As(token));
    }

    private async Task<string> ClientAsync(HttpClient admin, string name, string portalUserId)
    {
        var r = await admin.PostAsJsonAsync("/api/clients", new { name, portalUserId });
        r.EnsureSuccessStatusCode();
        return Str(Json(await r.Content.ReadAsStringAsync()), "id");
    }

    private async Task<string> ProjectAsync(HttpClient admin, string name, string clientId)
    {
        var r = await admin.PostAsJsonAsync("/api/projects", new { productId = await admin.NewProduct(), plannedHours = 100, name, deadline = "2027-06-30" });
        r.EnsureSuccessStatusCode();
        var id = Str(Json(await r.Content.ReadAsStringAsync()), "id");
        (await admin.PostAsJsonAsync($"/api/clients/{clientId}/projects", new { projectId = id, shortDescription = name })).EnsureSuccessStatusCode();
        return id;
    }

    [Fact]
    public async Task ClientCannotReachAnotherClientsDataAnywhere()
    {
        using var admin = await AdminAsync();
        var (aUser, a) = await CustomerAsync(admin, "A");
        var (bUser, b) = await CustomerAsync(admin, "B");
        var clientA = await ClientAsync(admin, "Client A " + Guid.NewGuid().ToString("N")[..5], aUser);
        var clientB = await ClientAsync(admin, "Client B " + Guid.NewGuid().ToString("N")[..5], bUser);
        var projectA = await ProjectAsync(admin, "Project A", clientA);
        var projectB = await ProjectAsync(admin, "Project B", clientB);

        // Data that belongs to B: an issue, a bug, a cost, a document, a milestone, a contact and a responsibility.
        var bIssue = await b.PostAsJsonAsync($"/api/portal/projects/{projectB}/issues", new { text = "B-only issue text", severity = "high" });
        Assert.Equal(HttpStatusCode.Created, bIssue.StatusCode);
        var bIssueId = Str(Json(await bIssue.Content.ReadAsStringAsync()), "id");
        var bFeature = await admin.PostAsJsonAsync("/api/items", new { type = "feature", acceptanceCriteria = "Done when the owner agrees.", estimateMinutes = 60, title = "B feature", projectId = projectB });
        var bFeatureId = Str(Json(await bFeature.Content.ReadAsStringAsync()), "id");
        var bItem = await admin.PostAsJsonAsync("/api/items", new { type = "bug", stepsToReproduce = "Open the page.", expectedResult = "It loads.", actualResult = "It hangs.", environment = "Chrome", title = "B internal bug", projectId = projectB, parentId = bFeatureId });
        var bItemId = Str(Json(await bItem.Content.ReadAsStringAsync()), "id");
        (await admin.PostAsJsonAsync($"/api/projects/{projectB}/costs", new { category = "Travel", amount = 500, description = "B cost" })).EnsureSuccessStatusCode();
        (await admin.PutAsJsonAsync($"/api/projects/{projectB}/document", new { requirements = "B secret requirements", approach = "B approach" })).EnsureSuccessStatusCode();
        (await admin.PostAsJsonAsync($"/api/projects/{projectB}/milestones", new { title = "B milestone", dueDate = "2027-01-01" })).EnsureSuccessStatusCode();
        (await admin.PostAsJsonAsync($"/api/clients/{clientB}/contacts", new { name = "B contact", escalationLevel = 1 })).EnsureSuccessStatusCode();
        (await admin.PostAsJsonAsync($"/api/projects/{projectB}/responsibilities", new { area = "B area", clientOwner = "B owner" })).EnsureSuccessStatusCode();
        var bProject = Json(await (await admin.GetAsync($"/api/projects/{projectB}")).Content.ReadAsStringAsync());
        var bStageId = Str(bProject.GetProperty("stages")[0], "id");

        // A's own data, so the positive checks have something to find.
        var aIssue = await a.PostAsJsonAsync($"/api/portal/projects/{projectA}/issues", new { text = "A-only issue text" });
        Assert.Equal(HttpStatusCode.Created, aIssue.StatusCode);

        var leaks = new List<string>();
        void Check(string route, HttpResponseMessage r, bool mustBeDenied = true)
        {
            var ok = r.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound or HttpStatusCode.BadRequest;
            if (mustBeDenied && !ok) leaks.Add($"{route} -> {(int)r.StatusCode}");
        }

        // Customer A against Client B's project, its stage, issue, item and records.
        Check("GET portal project B", await a.GetAsync($"/api/portal/projects/{projectB}"));
        Check("GET project B", await a.GetAsync($"/api/projects/{projectB}"));
        Check("GET project B document", await a.GetAsync($"/api/projects/{projectB}/document"));
        Check("GET project B timeline", await a.GetAsync($"/api/projects/{projectB}/timeline"));
        Check("GET project B report", await a.GetAsync($"/api/projects/{projectB}/report"));
        Check("GET project B costs", await a.GetAsync($"/api/projects/{projectB}/costs"));
        Check("POST issue on project B", await a.PostAsJsonAsync($"/api/portal/projects/{projectB}/issues", new { text = "injected" }));
        Check("POST acceptance on B stage", await a.PostAsJsonAsync($"/api/portal/stages/{bStageId}/acceptance", new { decision = "accepted", signedBy = "A" }));
        Check("POST feedback on B item", await a.PostAsJsonAsync($"/api/portal/items/{bIssueId}/feedback", new { note = "injected", confirm = true }));
        Check("GET B item", await a.GetAsync($"/api/items/{bItemId}"));
        Check("PATCH B item", await a.PatchAsJsonAsync($"/api/items/{bItemId}", new { status = "done" }));
        Check("GET B item logs", await a.GetAsync($"/api/logs?itemId={bItemId}"));
        Check("PUT B stage answer", await a.PutAsJsonAsync($"/api/stages/{bStageId}/answers/consulted_customer", new { value = "yes" }));
        Check("GET B stage check", await a.GetAsync($"/api/stages/{bStageId}/check"));
        Check("PATCH B stage", await a.PatchAsJsonAsync($"/api/stages/{bStageId}", new { status = "completed" }));

        // Customer A against Client B's records and the team's views.
        Check("GET client B", await a.GetAsync($"/api/clients/{clientB}"));
        Check("GET all clients", await a.GetAsync("/api/clients"));
        Check("PATCH client B", await a.PatchAsJsonAsync($"/api/clients/{clientB}", new { name = "Hijacked" }));
        Check("GET dashboard", await a.GetAsync("/api/dashboard"));
        Check("GET team day", await a.GetAsync("/api/day"));
        Check("GET people", await a.GetAsync("/api/people"));
        Check("GET all items", await a.GetAsync("/api/items"));
        Check("GET staff reports", await a.GetAsync("/api/reports/staff"));
        Check("GET customer metrics", await a.GetAsync("/api/reports/customers"));
        Check("GET client list (contacts)", await a.GetAsync("/api/contacts"));
        Check("GET audit", await a.GetAsync("/api/admin/audit"));
        Check("GET admin users", await a.GetAsync("/api/admin/users"));
        Check("GET suppliers", await a.GetAsync("/api/suppliers"));

        // Timers, history, attachments and the working day belong to the team.
        (await admin.PostAsync($"/api/items/{bItemId}/attachments?name=b.png", new ByteArrayContent([1, 2, 3]))).EnsureSuccessStatusCode();
        var bFiles = Json(await (await admin.GetAsync($"/api/items/{bItemId}/attachments")).Content.ReadAsStringAsync());
        var bFileId = Str(bFiles.GetProperty("files")[0], "id");
        Check("GET B item history", await a.GetAsync($"/api/items/{bItemId}/history"));
        Check("GET B item files", await a.GetAsync($"/api/items/{bItemId}/attachments"));
        Check("GET B file", await a.GetAsync($"/api/attachments/{bFileId}"));
        Check("DELETE B file", await a.DeleteAsync($"/api/attachments/{bFileId}"));
        Check("POST B file", await a.PostAsync($"/api/items/{bItemId}/attachments?name=a.png", new ByteArrayContent([1])));
        Check("POST hold on B item", await a.PostAsJsonAsync($"/api/items/{bItemId}/hold", new { hold = true, reason = "x" }));
        Check("POST timer on B item", await a.PostAsync($"/api/items/{bItemId}/timer/start", null));
        Check("GET B stage history", await a.GetAsync($"/api/projects/{projectB}/stage-history?stage=open"));
        Check("GET my day", await a.GetAsync("/api/my-day"));
        Check("GET attention", await a.GetAsync("/api/attention"));
        Check("GET time report", await a.GetAsync("/api/reports/time"));

        // Raw identifiers are refused outright.
        Check("raw GUID project route", await a.GetAsync($"/api/projects/{Guid.NewGuid()}"));

        // Access is by login, not by URL: Client B's login cannot be attached to Client A, and vice versa.
        var steal = await admin.PatchAsJsonAsync($"/api/clients/{clientA}", new { portalUserId = bUser });
        Check("attach B's login to client A", steal);

        Assert.True(leaks.Count == 0, "Cross-client access found:\n" + string.Join("\n", leaks));

        // Positive checks: A still sees A's own work.
        var aList = Json(await (await a.GetAsync("/api/portal/projects")).Content.ReadAsStringAsync()).GetProperty("projects");
        Assert.Equal(1, aList.GetArrayLength());
        Assert.Equal(projectA, Str(aList[0], "id"));
        var aView = Json(await (await a.GetAsync($"/api/portal/projects/{projectA}")).Content.ReadAsStringAsync());
        Assert.Contains(aView.GetProperty("issues").EnumerateArray(), i => Str(i, "title").Contains("A-only"));
        var bLeak = await (await a.GetAsync($"/api/portal/projects/{projectA}")).Content.ReadAsStringAsync();
        Assert.DoesNotContain("B-only", bLeak);

        // The team sees which clients a project belongs to. A client's login is not told.
        async Task<JsonElement> Listed(HttpClient http) =>
            Json(await (await http.GetAsync("/api/projects")).Content.ReadAsStringAsync()).GetProperty("projects")
                .EnumerateArray().Single(p => Str(p, "name") == "Project A").GetProperty("clients");
        Assert.StartsWith("Client A", Str((await Listed(admin))[0], "name"));
        Assert.Equal(0, (await Listed(a)).GetArrayLength());

        // Client B's own login still sees B's issue text.
        var bView = await (await b.GetAsync($"/api/portal/projects/{projectB}")).Content.ReadAsStringAsync();
        Assert.Contains("B-only issue text", bView);
    }
}

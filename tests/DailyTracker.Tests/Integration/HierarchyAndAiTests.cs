using System.Net;
using System.Net.Http.Json;
using System.Net.Http.Headers;
using System.Text.Json;
using DailyTracker.Api.Services;
using DailyTracker.Tests;
using Xunit;

namespace DailyTracker.Tests.Integration;

// Epic > story > subtask, announcements, the CSV template and import, and the AI drafts.
public class HierarchyAndAiTests(AppFixture app) : IClassFixture<AppFixture>
{
    private async Task<HttpClient> AdminAsync()
    {
        var admin = app.Factory.CreateClient();
        admin.As(await admin.LoginToken(app.AdminUsername, app.AdminPassword));
        return admin;
    }

    private static string IdOf(string json) => JsonDocument.Parse(json).RootElement.GetProperty("id").GetString()!;

    private static async Task<string> ProjectAsync(HttpClient admin)
    {
        var r = await admin.PostAsJsonAsync("/api/projects", new { productId = await admin.NewProduct(), plannedHours = 100, name = "Hierarchy " + Guid.NewGuid().ToString("N")[..6] });
        r.EnsureSuccessStatusCode();
        return IdOf(await r.Content.ReadAsStringAsync());
    }

    private static async Task<string> ItemAsync(HttpClient admin, object body)
    {
        var r = await admin.PostAsJsonAsync("/api/items", body);
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return IdOf(await r.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task EpicHoldsStoriesAndStoriesHoldSubtasks()
    {
        using var admin = await AdminAsync();
        var project = await ProjectAsync(admin);

        var epic = await ItemAsync(admin, new { type = "epic", title = "Billing module", projectId = project });
        var story = await ItemAsync(admin, new { type = "feature", acceptanceCriteria = "Done when the owner agrees.", estimateMinutes = 60, title = "Invoice export", projectId = project, parentId = epic });
        var subtask = await ItemAsync(admin, new { type = "subtask", title = "CSV column order", startDate = "2026-01-05", dueDate = "2026-01-06", projectId = project, parentId = story });

        var child = JsonDocument.Parse(await (await admin.GetAsync($"/api/items/{subtask}")).Content.ReadAsStringAsync()).RootElement.GetProperty("item");
        Assert.Equal("subtask", child.GetProperty("type").GetString());
        Assert.Equal(story, child.GetProperty("parentId").GetString());
    }

    [Fact]
    public async Task HierarchyRulesRefuseWrongParents()
    {
        using var admin = await AdminAsync();
        var project = await ProjectAsync(admin);
        var epic = await ItemAsync(admin, new { type = "epic", title = "Search module", projectId = project });
        var story = await ItemAsync(admin, new { type = "feature", acceptanceCriteria = "Done when the owner agrees.", estimateMinutes = 60, title = "Fare search", projectId = project, parentId = epic });
        var bug = await ItemAsync(admin, new { type = "bug", stepsToReproduce = "Open the page.", expectedResult = "It loads.", actualResult = "It hangs.", environment = "Chrome", title = "Search times out", projectId = project, parentId = story, severity = "high" });

        // A subtask needs a parent.
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/items", new { type = "subtask", title = "Loose", startDate = "2026-01-05", dueDate = "2026-01-06", projectId = project })).StatusCode);
        // A subtask cannot sit under an epic, but it can sit under a bug (a bug has steps to fix).
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/items", new { type = "subtask", title = "Under epic", startDate = "2026-01-05", dueDate = "2026-01-06", projectId = project, parentId = epic })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await admin.PostAsJsonAsync("/api/items", new { type = "subtask", title = "Under bug", startDate = "2026-01-05", dueDate = "2026-01-06", projectId = project, parentId = bug })).StatusCode);
        // A story can only sit under an epic.
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/items", new { type = "feature", acceptanceCriteria = "Done when the owner agrees.", estimateMinutes = 60, title = "Under story", projectId = project, parentId = story })).StatusCode);
        // An epic and an announcement stand alone.
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/items", new { type = "epic", title = "Nested epic", projectId = project, parentId = epic })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/items", new { type = "announcement", title = "Nested news", projectId = project, parentId = story })).StatusCode);
    }

    [Fact]
    public async Task AnnouncementIsAnItemTypeOfItsOwn()
    {
        using var admin = await AdminAsync();
        var project = await ProjectAsync(admin);
        var id = await ItemAsync(admin, new { type = "announcement", title = "Release on Friday", projectId = project });
        var item = JsonDocument.Parse(await (await admin.GetAsync($"/api/items/{id}")).Content.ReadAsStringAsync()).RootElement.GetProperty("item");
        Assert.Equal("announcement", item.GetProperty("type").GetString());
    }

    [Fact]
    public async Task CsvTemplateIsServedAndAnAnnouncementRowImports()
    {
        using var admin = await AdminAsync();
        var project = await ProjectAsync(admin);
        var projectName = (await admin.GetStringAsync($"/api/projects/{project}"));
        var name = JsonDocument.Parse(projectName).RootElement.GetProperty("project").GetProperty("name").GetString()!;

        var template = await admin.GetStringAsync("/api/items/template?format=csv");
        Assert.Contains("Type,", template);
        Assert.Contains(ItemSheet.BusinessCase, template);

        var title = "CSV news " + Guid.NewGuid().ToString("N")[..6];
        var values = ItemSheet.Columns.Select(c => c.Header switch
        {
            ItemSheet.Type => "Announcement",
            ItemSheet.Project => name,
            ItemSheet.Title => title,
            ItemSheet.Reason => "Clients asked to be told",
            ItemSheet.FixNeeded => "Publish the release note",
            ItemSheet.BusinessCase => "Keeps clients informed before go-live",
            _ => "",
        }).Select(v => v.Contains(',') ? "\"" + v + "\"" : v);
        var csv = string.Join(",", ItemSheet.Columns.Select(c => c.Header)) + "\r\n" + string.Join(",", values) + "\r\n";

        using var content = new ByteArrayContent(System.Text.Encoding.UTF8.GetBytes(csv));
        content.Headers.ContentType = new MediaTypeHeaderValue("text/csv");
        var r = await admin.PostAsync("/api/items/import?format=csv", content);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var result = JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal(1, result.GetProperty("announcements").GetInt32());
    }

    [Fact]
    public async Task ProjectDocumentKeepsBusinessCaseTechStackAndArchitecture()
    {
        using var admin = await AdminAsync();
        var project = await ProjectAsync(admin);
        var save = await admin.PutAsJsonAsync($"/api/projects/{project}/document", new
        {
            requirements = "", approach = "", workflow = "",
            businessCase = "Travel agents lose time re-keying bookings.",
            techStack = ".NET 10, PostgreSQL 18",
            architecture = "Api project with EF Core; one database per environment.",
        });
        Assert.Equal(HttpStatusCode.OK, save.StatusCode);

        var doc = JsonDocument.Parse(await admin.GetStringAsync($"/api/projects/{project}/document")).RootElement;
        Assert.Equal("Travel agents lose time re-keying bookings.", doc.GetProperty("businessCase").GetString());
        Assert.Equal(".NET 10, PostgreSQL 18", doc.GetProperty("techStack").GetString());
        Assert.Contains("EF Core", doc.GetProperty("architecture").GetString());
    }

    [Fact]
    public async Task ForecastRecalculatesForAProjectWithOpenWork()
    {
        using var admin = await AdminAsync();
        var project = await ProjectAsync(admin);
        await ItemAsync(admin, new { type = "feature", acceptanceCriteria = "Done when the owner agrees.", estimateMinutes = 60, title = "Forecast story", projectId = project, reason = "r", fixNeeded = "f" });

        var r = await admin.GetAsync($"/api/projects/{project}/forecast");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var f = JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal("no-deadline", f.GetProperty("status").GetString());
        Assert.True(f.GetProperty("remainingDays").GetDouble() >= 1);
        Assert.Equal(ProjectForecast.DefaultDays, f.GetProperty("byType").EnumerateArray()
            .Single(t => t.GetProperty("type").GetString() == "feature").GetProperty("typicalDays").GetDouble());
    }

    [Fact]
    public async Task AiDraftsAreRefusedForItemsTheUserCannotSee()
    {
        using var admin = await AdminAsync();
        var unknown = Guid.NewGuid();
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsync($"/api/ai/items/{unknown}/test-cases", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsync($"/api/ai/items/{unknown}/business-case", null)).StatusCode);
    }

    [Fact]
    public async Task AiDraftsEitherComeBackOrSayTheModelIsOff()
    {
        // The local model may or may not be running on the machine running the tests. Either answer is correct;
        // what must not happen is a crash or a draft saved without the person accepting it.
        using var admin = await AdminAsync();
        var project = await ProjectAsync(admin);
        var id = await ItemAsync(admin, new { type = "feature", acceptanceCriteria = "Done when the owner agrees.", estimateMinutes = 60, title = "Draft target", projectId = project, reason = "r", fixNeeded = "f" });

        var r = await admin.PostAsync($"/api/ai/items/{id}/business-case", null);
        Assert.Contains(r.StatusCode, new[] { HttpStatusCode.OK, HttpStatusCode.ServiceUnavailable });
        var item = JsonDocument.Parse(await (await admin.GetAsync($"/api/items/{id}")).Content.ReadAsStringAsync()).RootElement.GetProperty("item");
        Assert.Equal("", item.GetProperty("businessCase").GetString());
    }
}

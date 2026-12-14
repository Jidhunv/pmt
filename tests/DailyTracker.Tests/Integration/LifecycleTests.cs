using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace DailyTracker.Tests.Integration;

// The agile life cycle: one step at a time, every checklist question answered, the procedure confirmed,
// and status changed only through the move path.
public class LifecycleTests(AppFixture app) : IClassFixture<AppFixture>
{
    private async Task<HttpClient> AdminAsync()
    {
        var admin = app.Factory.CreateClient();
        admin.As(await admin.LoginToken(app.AdminUsername, app.AdminPassword));
        return admin;
    }

    private static string IdOf(string json) => JsonDocument.Parse(json).RootElement.GetProperty("id").GetString()!;

    private static readonly string[] InProgressAnswers = ["requirement-agreed", "assigned"];

    private static Dictionary<string, bool> Answers(params string[] keys) => keys.ToDictionary(k => k, _ => true);

    private async Task<string> FeatureAsync(HttpClient admin, string title)
    {
        var project = await admin.PostAsJsonAsync("/api/projects", new { productId = await admin.NewProduct(), plannedHours = 100, name = "Lifecycle " + Guid.NewGuid().ToString("N")[..6] });
        var projectId = IdOf(await project.Content.ReadAsStringAsync());
        var item = await admin.PostAsJsonAsync("/api/items", new { type = "feature", acceptanceCriteria = "Done when the owner agrees.", estimateMinutes = 60, title, projectId, requestedByClient = true });
        item.EnsureSuccessStatusCode();
        return IdOf(await item.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task MoveNeedsEveryChecklistAnswerAndTheConfirmation()
    {
        using var admin = await AdminAsync();
        var feature = await FeatureAsync(admin, "Needs answers");

        var missing = await admin.PostAsJsonAsync("/api/items/move",
            new { itemIds = new[] { feature }, to = "in-progress", answers = Answers("requirement-agreed"), confirm = true });
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);

        var noConfirm = await admin.PostAsJsonAsync("/api/items/move",
            new { itemIds = new[] { feature }, to = "in-progress", answers = Answers(InProgressAnswers), confirm = false });
        Assert.Equal(HttpStatusCode.BadRequest, noConfirm.StatusCode);

        var ok = await admin.PostAsJsonAsync("/api/items/move",
            new { itemIds = new[] { feature }, to = "in-progress", answers = Answers(InProgressAnswers), confirm = true });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
    }

    [Fact]
    public async Task StagesCannotBeSkipped()
    {
        using var admin = await AdminAsync();
        var feature = await FeatureAsync(admin, "No skipping");
        var skip = await admin.PostAsJsonAsync("/api/items/move",
            new { itemIds = new[] { feature }, to = "in-test", answers = Answers("tester-assigned", "environment-ready"), confirm = true });
        Assert.Equal(HttpStatusCode.BadRequest, skip.StatusCode);
    }

    [Fact]
    public async Task StatusCannotBeChangedDirectly()
    {
        using var admin = await AdminAsync();
        var feature = await FeatureAsync(admin, "No direct status");
        var direct = await admin.PatchAsJsonAsync($"/api/items/{feature}", new { status = "done" });
        Assert.Equal(HttpStatusCode.BadRequest, direct.StatusCode);
    }

    [Fact]
    public async Task SeveralItemsMoveTogetherAndEachIsRecorded()
    {
        using var admin = await AdminAsync();
        var first = await FeatureAsync(admin, "Batch one");
        var project = JsonDocument.Parse(await (await admin.GetAsync("/api/items")).Content.ReadAsStringAsync());
        var projectId = project.RootElement.GetProperty("items").EnumerateArray()
            .Single(i => i.GetProperty("id").GetString() == first).GetProperty("projectId").GetString()!;
        var second = IdOf(await (await admin.PostAsJsonAsync("/api/items",
            new { type = "enhancement", estimateMinutes = 60, title = "Batch two", projectId, parentId = first })).Content.ReadAsStringAsync());

        var batch = await admin.PostAsJsonAsync("/api/items/move",
            new { itemIds = new[] { first, second }, to = "in-progress", answers = Answers(InProgressAnswers), confirm = true });
        var body = JsonDocument.Parse(await batch.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal(HttpStatusCode.OK, batch.StatusCode);
        Assert.Equal(2, body.GetProperty("moved").GetInt32());
    }
}

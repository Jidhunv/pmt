using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace DailyTracker.Tests.Integration;

// The stage gate: a stage cannot be completed until its prerequisites are recorded, and a stage cannot start
// until the one before it is complete.
public class StageGateTests(AppFixture app) : IClassFixture<AppFixture>
{
    private async Task<HttpClient> AdminAsync()
    {
        var admin = app.Factory.CreateClient();
        admin.As(await admin.LoginToken(app.AdminUsername, app.AdminPassword));
        return admin;
    }

    private static JsonElement Stages(string json) =>
        JsonDocument.Parse(json).RootElement.GetProperty("stages");

    [Fact]
    public async Task StageCannotCompleteUntilItsPrerequisitesAreRecorded()
    {
        using var admin = await AdminAsync();
        var project = await admin.PostAsJsonAsync("/api/projects", new { productId = await admin.NewProduct(), plannedHours = 100, name = "Gate " + Guid.NewGuid().ToString("N")[..6] });
        var projectId = JsonDocument.Parse(await project.Content.ReadAsStringAsync()).RootElement.GetProperty("id").GetString()!;
        var stages = Stages(await (await admin.GetAsync($"/api/projects/{projectId}")).Content.ReadAsStringAsync());
        var first = stages[0].GetProperty("id").GetString()!;

        // The questionnaire is answered, but the email and approval prerequisites are not.
        // Timing is "no" here, so no separate dates are needed. "yes" would require the agreed dates to be written down.
        foreach (var (key, value) in new[] { ("consulted_customer", "yes"), ("timing_agreed", "no"), ("acceptance", "accepted"), ("customer_statements", "Wants it fast") })
            (await admin.PutAsJsonAsync($"/api/stages/{first}/answers/{key}", new { value })).EnsureSuccessStatusCode();
        (await admin.PutAsJsonAsync($"/api/stages/{first}/answers/acceptance_name", new { value = "Signed Person" })).EnsureSuccessStatusCode();

        var refused = await admin.PatchAsJsonAsync($"/api/stages/{first}", new { status = "completed" });
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        var body = await refused.Content.ReadAsStringAsync();
        Assert.Contains("Prerequisite", body);

        // Record both prerequisites, and the stage can now be completed.
        (await admin.PutAsJsonAsync($"/api/stages/{first}/answers/requirements-email", new { value = "Sent to Priya on 2026-10-30" })).EnsureSuccessStatusCode();
        (await admin.PutAsJsonAsync($"/api/stages/{first}/answers/requirements-approval", new { value = "Approved by Priya on 2026-10-30" })).EnsureSuccessStatusCode();
        var done = await admin.PatchAsJsonAsync($"/api/stages/{first}", new { status = "completed" });
        Assert.Equal(HttpStatusCode.OK, done.StatusCode);
    }

    [Fact]
    public async Task LaterStageCannotStartBeforeTheEarlierOne()
    {
        using var admin = await AdminAsync();
        var project = await admin.PostAsJsonAsync("/api/projects", new { productId = await admin.NewProduct(), plannedHours = 100, name = "Order " + Guid.NewGuid().ToString("N")[..6] });
        var projectId = JsonDocument.Parse(await project.Content.ReadAsStringAsync()).RootElement.GetProperty("id").GetString()!;
        var stages = Stages(await (await admin.GetAsync($"/api/projects/{projectId}")).Content.ReadAsStringAsync());
        var second = stages[1].GetProperty("id").GetString()!;

        var start = await admin.PatchAsJsonAsync($"/api/stages/{second}", new { status = "in-progress" });
        Assert.Equal(HttpStatusCode.BadRequest, start.StatusCode);
    }
}

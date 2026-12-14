using System.Linq;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DailyTracker.Api.Security;
using Xunit;

namespace DailyTracker.Tests.Integration;

// Regression checks for the High-priority bug sheet, and the input checks applied to every text field.
public class HighPriorityFixTests(AppFixture app) : IClassFixture<AppFixture>
{
    private async Task<HttpClient> AdminAsync()
    {
        var admin = app.Factory.CreateClient();
        return admin.As(await admin.LoginToken(app.AdminUsername, app.AdminPassword));
    }

    private static async Task<string> ErrorOf(HttpResponseMessage r)
    {
        var text = await r.Content.ReadAsStringAsync();
        return JsonDocument.Parse(text).RootElement.TryGetProperty("error", out var e) ? e.GetString() ?? "" : text;
    }

    // TK-B01: a task whose to date is before its from date is refused.
    [Fact]
    public async Task ATaskDueBeforeItStartsIsRefused()
    {
        var admin = await AdminAsync();
        var r = await admin.PostAsJsonAsync("/api/items", new
        {
            type = "task", title = "Due before start", startDate = "2099-12-10", dueDate = "2099-12-06",
        });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains("before the from date", await ErrorOf(r));
    }

    // TK-B02: a task with no project is refused, with a message that says what to choose.
    [Fact]
    public async Task ATaskWithoutAProjectIsRefused()
    {
        var admin = await AdminAsync();
        var r = await admin.PostAsJsonAsync("/api/items", new
        {
            type = "task", title = "No project", startDate = "2099-01-05", dueDate = "2099-01-06",
        });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal("Choose a project for this task.", await ErrorOf(r));
    }

    // Spikes and tech debt are project work too, so they are refused without a project, like a task.
    [Theory]
    [InlineData("spike")]
    [InlineData("tech_debt")]
    public async Task ASpikeOrTechDebtWithoutAProjectIsRefused(string type)
    {
        var admin = await AdminAsync();
        var r = await admin.PostAsJsonAsync("/api/items", new { type, title = "No project" });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal("Choose a project for this item.", await ErrorOf(r));
    }

    // Input checks: a control character anywhere in a JSON value is refused.
    [Fact]
    public async Task AControlCharacterInAnyTextFieldIsRefused()
    {
        var admin = await AdminAsync();
        var r = await admin.PostAsJsonAsync("/api/items", new
        {
            type = "task", title = "Bad\u0001title", startDate = "2099-01-05", dueDate = "2099-01-06",
        });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains("not allowed", await ErrorOf(r));
    }

    // Input checks: a value longer than the cap is refused even in a field with no limit of its own.
    [Fact]
    public async Task AnOverlongStringInAnyFieldIsRefused()
    {
        var admin = await AdminAsync();
        var r = await admin.PostAsJsonAsync("/api/items", new
        {
            type = "task", title = "Long", startDate = "2099-01-05", dueDate = "2099-01-06",
            acceptanceCriteria = new string('a', InputGuardMiddleware.MaxStringLength + 1),
        });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains("too long", await ErrorOf(r));
    }

    // Input checks: tabs and line breaks are normal text and still pass the guard.
    [Fact]
    public async Task LineBreaksInTextAreasAreStillAccepted()
    {
        var admin = await AdminAsync();
        var r = await admin.PostAsJsonAsync("/api/items", new
        {
            type = "announcement", title = "Line\nbreak\tand tab", description = "Step one.\r\nStep two.",
        });
        Assert.NotEqual(HttpStatusCode.BadRequest, r.StatusCode);
    }

    // DB-B01: the header overdue count and the team table footer come from the same count.
    [Fact]
    public async Task TheDashboardOverdueTotalMatchesItsTeamFooter()
    {
        var admin = await AdminAsync();
        var d = JsonDocument.Parse(await (await admin.GetAsync("/api/dashboard")).Content.ReadAsStringAsync()).RootElement;
        Assert.Equal(d.GetProperty("overdue").GetInt32(), d.GetProperty("everyone").GetProperty("overdue").GetInt32());
    }

    // DB-B03: every visible project counts all template stages, so the grid is projects x stages.
    [Fact]
    public async Task EveryStageRowCountsEveryVisibleProject()
    {
        var admin = await AdminAsync();
        var d = JsonDocument.Parse(await (await admin.GetAsync("/api/dashboard")).Content.ReadAsStringAsync()).RootElement;
        var stageTotal = d.GetProperty("projectStages").EnumerateArray()
            .Sum(s => s.GetProperty("notStarted").GetInt32() + s.GetProperty("inProgress").GetInt32() + s.GetProperty("completed").GetInt32());
        var projectRow = d.GetProperty("achievement").EnumerateArray().Single(r => r.GetProperty("kind").GetString() == "project");
        Assert.Equal(stageTotal, projectRow.GetProperty("achieved").GetInt32() + projectRow.GetProperty("pending").GetInt32());
        Assert.Equal(0, stageTotal % 8); // eight template stages for each project
    }
}

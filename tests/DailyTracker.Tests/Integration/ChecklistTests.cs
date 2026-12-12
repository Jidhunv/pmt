using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DailyTracker.Tests;
using Xunit;

namespace DailyTracker.Tests.Integration;

// The checklist master (questions held as documents) and the answers per project and per day.
public class ChecklistTests(AppFixture app) : IClassFixture<AppFixture>
{
    private async Task<HttpClient> AdminAsync()
    {
        var admin = app.Factory.CreateClient();
        admin.As(await admin.LoginToken(app.AdminUsername, app.AdminPassword));
        return admin;
    }

    private static string IdOf(string json) => JsonDocument.Parse(json).RootElement.GetProperty("id").GetString()!;

    private static JsonElement Rows(string json, string list) => JsonDocument.Parse(json).RootElement.GetProperty(list);

    [Fact]
    public async Task MasterStartsWithTheAgreedQuestionsAndAdminCanAddOne()
    {
        using var admin = await AdminAsync();
        var list = await admin.GetStringAsync("/api/checklists/questions");
        var questions = Rows(list, "questions");
        var texts = questions.EnumerateArray().Select(q => q.GetProperty("text").GetString()!).ToList();
        Assert.Contains(texts, t => t.Contains("business case"));
        Assert.Contains(texts, t => t.Contains("rollback"));
        Assert.Contains(texts, t => t.Contains("Morning brief") || t.Contains("morning brief"));

        var add = await admin.PostAsJsonAsync("/api/checklists/questions", new
        {
            area = "before-production",
            text = "Has the go-live date been agreed with the client? " + Guid.NewGuid().ToString("N")[..6],
            hint = "Attach the email.",
        });
        Assert.Equal(HttpStatusCode.OK, add.StatusCode);
    }

    [Fact]
    public async Task QuestionCannotBeAddedToAnUnknownArea()
    {
        using var admin = await AdminAsync();
        var r = await admin.PostAsJsonAsync("/api/checklists/questions", new { area = "nonsense", text = "A question that should be refused" });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task SwitchedOffQuestionLeavesTheChecklistButKeepsTheMaster()
    {
        using var admin = await AdminAsync();
        var add = await admin.PostAsJsonAsync("/api/checklists/questions", new { area = "project-setup", text = "Is the switch-off test question present? " + Guid.NewGuid().ToString("N")[..6] });
        add.EnsureSuccessStatusCode();
        var key = JsonDocument.Parse(await add.Content.ReadAsStringAsync()).RootElement.GetProperty("key").GetString()!;

        var project = IdOf(await (await admin.PostAsJsonAsync("/api/projects", new { productId = await admin.NewProduct(), plannedHours = 100, name = "Checklist project " + Guid.NewGuid().ToString("N")[..6] })).Content.ReadAsStringAsync());
        var before = await admin.GetStringAsync($"/api/checklists/projects/{project}/answers");
        Assert.Contains(Rows(before, "rows").EnumerateArray(), r => r.GetProperty("key").GetString() == key);

        (await admin.PatchAsJsonAsync($"/api/checklists/questions/{key}", new { active = false })).EnsureSuccessStatusCode();
        var after = await admin.GetStringAsync($"/api/checklists/projects/{project}/answers");
        Assert.DoesNotContain(Rows(after, "rows").EnumerateArray(), r => r.GetProperty("key").GetString() == key);

        var master = await admin.GetStringAsync("/api/checklists/questions");
        Assert.Contains(Rows(master, "questions").EnumerateArray(), q => q.GetProperty("key").GetString() == key && !q.GetProperty("active").GetBoolean());
    }

    [Fact]
    public async Task ProjectAnswerIsSavedAndNeedsFollowUpWhenNo()
    {
        using var admin = await AdminAsync();
        var project = IdOf(await (await admin.PostAsJsonAsync("/api/projects", new { productId = await admin.NewProduct(), plannedHours = 100, name = "Answer project " + Guid.NewGuid().ToString("N")[..6] })).Content.ReadAsStringAsync());

        var put = await admin.PutAsJsonAsync($"/api/checklists/projects/{project}/answers/prod-rollback", new { answer = "no", notes = "Rollback script not written yet." });
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);

        var rows = Rows(await admin.GetStringAsync($"/api/checklists/projects/{project}/answers"), "rows").EnumerateArray().ToList();
        var row = rows.Single(r => r.GetProperty("key").GetString() == "prod-rollback");
        Assert.Equal("no", row.GetProperty("answer").GetString());
        Assert.Equal("attention", row.GetProperty("status").GetString());
        Assert.Equal("Rollback script not written yet.", row.GetProperty("notes").GetString());
    }

    [Fact]
    public async Task AnswerMustBeYesNoOrNaAndMatchTheScope()
    {
        using var admin = await AdminAsync();
        var project = IdOf(await (await admin.PostAsJsonAsync("/api/projects", new { productId = await admin.NewProduct(), plannedHours = 100, name = "Scope project " + Guid.NewGuid().ToString("N")[..6] })).Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync($"/api/checklists/projects/{project}/answers/prod-trained", new { answer = "maybe" })).StatusCode);
        // A morning-brief question cannot be answered against a project.
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync($"/api/checklists/projects/{project}/answers/brief-blockers", new { answer = "yes" })).StatusCode);
        // A project question cannot be answered on the morning brief.
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync("/api/checklists/day/answers/prod-trained", new { answer = "yes" })).StatusCode);
    }

    [Fact]
    public async Task MorningBriefAnswersAreKeptPerDay()
    {
        using var admin = await AdminAsync();
        var day = "2026-10-02";
        var put = await admin.PutAsJsonAsync($"/api/checklists/day/answers/brief-overdue?date={day}", new { answer = "yes", notes = "Covered." });
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);

        var rows = Rows(await admin.GetStringAsync($"/api/checklists/day/answers?date={day}"), "rows").EnumerateArray().ToList();
        var row = rows.Single(r => r.GetProperty("key").GetString() == "brief-overdue");
        Assert.Equal("ok", row.GetProperty("status").GetString());
        Assert.Equal(day, JsonDocument.Parse(await admin.GetStringAsync($"/api/checklists/day/answers?date={day}")).RootElement.GetProperty("date").GetString());
    }
}

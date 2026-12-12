using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ClosedXML.Excel;
using DailyTracker.Api.Services;
using DailyTracker.Tests;
using Xunit;

namespace DailyTracker.Tests.Integration;

// The Excel template and import, the morning report, and productivity analytics with their reporting-line scope.
public class ImportAndInsightTests(AppFixture app) : IClassFixture<AppFixture>
{
    private async Task<HttpClient> AdminAsync()
    {
        var admin = app.Factory.CreateClient();
        admin.As(await admin.LoginToken(app.AdminUsername, app.AdminPassword));
        return admin;
    }

    private static JsonElement Json(string body) => JsonDocument.Parse(body).RootElement;
    private static string Unique(string label) => label + " " + Guid.NewGuid().ToString("N")[..6];

    private static async Task<string> ProjectAsync(HttpClient admin, string name)
    {
        var r = await admin.PostAsJsonAsync("/api/projects", new { productId = await admin.NewProduct(), plannedHours = 100, name });
        r.EnsureSuccessStatusCode();
        return Json(await r.Content.ReadAsStringAsync()).GetProperty("id").GetString()!;
    }

    private async Task<(string Id, HttpClient Client)> PersonAsync(HttpClient admin, string role, string? supervisorId = null)
    {
        var username = "person" + Guid.NewGuid().ToString("N")[..8];
        var password = Secret.New();
        var r = await admin.PostAsJsonAsync("/api/admin/users", new { name = username, username, password, role, supervisorId });
        r.EnsureSuccessStatusCode();
        var client = app.Factory.CreateClient();
        client.As(await client.LoginToken(username, password));
        return (Json(await r.Content.ReadAsStringAsync()).GetProperty("id").GetString()!, client);
    }

    private static async Task<byte[]> TemplateAsync(HttpClient client)
    {
        var r = await client.GetAsync("/api/items/template");
        r.EnsureSuccessStatusCode();
        return await r.Content.ReadAsByteArrayAsync();
    }

    // Fills rows into the downloaded template, as a person would in Excel.
    private static byte[] Fill(byte[] template, params Dictionary<string, object>[] rows)
    {
        using var book = new XLWorkbook(new MemoryStream(template));
        var sheet = book.Worksheet(ItemSheet.ItemsSheet);
        var columns = sheet.Row(1).CellsUsed().ToDictionary(c => c.GetString(), c => c.Address.ColumnNumber);
        for (var i = 0; i < rows.Length; i++)
            foreach (var (header, value) in rows[i])
                sheet.Cell(i + 2, columns[header]).Value = value switch
                {
                    DateTime d => d,
                    int n => n,
                    _ => value.ToString(),
                };
        using var output = new MemoryStream();
        book.SaveAs(output);
        return output.ToArray();
    }

    private static Task<HttpResponseMessage> ImportAsync(HttpClient client, byte[] file)
    {
        var content = new ByteArrayContent(file);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        return client.PostAsync("/api/items/import", content);
    }

    private static Dictionary<string, object> FeatureRow(string project, string title) => new()
    {
        [ItemSheet.Type] = "Feature", [ItemSheet.Project] = project, [ItemSheet.Title] = title,
        [ItemSheet.Reason] = "Clients keep asking", [ItemSheet.FixNeeded] = "Add an export",
        [ItemSheet.BusinessCase] = "Saves two hours a week",
    };

    private static Dictionary<string, object> BugRow(string project, string title, string feature) => new()
    {
        [ItemSheet.Type] = "Bug", [ItemSheet.Project] = project, [ItemSheet.Title] = title,
        [ItemSheet.Feature] = feature, [ItemSheet.Severity] = "High", [ItemSheet.Priority] = "Urgent",
        [ItemSheet.Reason] = "Totals are wrong", [ItemSheet.FixNeeded] = "Correct the rounding",
        [ItemSheet.StepsToReproduce] = "Open the report", [ItemSheet.ExpectedResult] = "100", [ItemSheet.ActualResult] = "99",
        [ItemSheet.DueDate] = new DateTime(2027, 3, 31), [ItemSheet.StoryPoints] = 5,
    };

    [Fact]
    public async Task TemplateHasDropdownsFilledFromLiveData()
    {
        using var admin = await AdminAsync();
        var project = Unique("Template");
        await ProjectAsync(admin, project);

        using var book = new XLWorkbook(new MemoryStream(await TemplateAsync(admin)));
        var items = book.Worksheet(ItemSheet.ItemsSheet);
        Assert.Equal(ItemSheet.Columns.Select(c => c.Header), items.Row(1).CellsUsed().Select(c => c.GetString()));
        for (var column = 1; column <= ItemSheet.Columns.Length; column++)
            Assert.True(items.Cell(ItemSheet.MaxRows + 1, column).GetDataValidation().IsDirty(), ItemSheet.Columns[column - 1].Header);
        Assert.Contains(items.DataValidations, v => v.AllowedValues == XLAllowedValues.List && v.Value.Contains(ItemSheet.ListsSheet));
        Assert.Contains(book.Worksheet(ItemSheet.ListsSheet).CellsUsed(), c => c.GetString() == project);
        Assert.Contains(book.Worksheet(ItemSheet.ListsSheet).CellsUsed(), c => c.GetString() == "Enhancement");
    }

    [Fact]
    public async Task ImportCreatesEveryFieldAndLinksABugToAFeatureInTheSameSheet()
    {
        using var admin = await AdminAsync();
        var project = Unique("Import");
        var projectId = await ProjectAsync(admin, project);
        var feature = Unique("Export");
        var bug = Unique("Bad totals");

        // The bug sits above its feature on purpose: order in the sheet must not matter.
        var file = Fill(await TemplateAsync(admin), BugRow(project, bug, feature), FeatureRow(project, feature),
            new Dictionary<string, object>
            {
                [ItemSheet.Type] = "Enhancement", [ItemSheet.Project] = project, [ItemSheet.Title] = Unique("Faster"),
                [ItemSheet.Reason] = "Slow", [ItemSheet.FixNeeded] = "Cache it", [ItemSheet.BusinessCase] = "Fewer complaints",
                [ItemSheet.RequestedByClient] = "Yes", [ItemSheet.AcceptanceCriteria] = "Under one second",
            });

        var r = await ImportAsync(admin, file);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var body = Json(await r.Content.ReadAsStringAsync());
        Assert.Equal(3, body.GetProperty("created").GetInt32());

        var list = Json(await admin.GetStringAsync($"/api/items?projectId={projectId}")).GetProperty("items").EnumerateArray().ToList();
        var savedBug = list.Single(i => i.GetProperty("type").GetString() == "bug");
        var savedFeature = list.Single(i => i.GetProperty("type").GetString() == "feature");
        var savedEnhancement = list.Single(i => i.GetProperty("type").GetString() == "enhancement");
        Assert.Equal(savedFeature.GetProperty("id").GetString(), savedBug.GetProperty("parentId").GetString());
        Assert.Equal("high", savedBug.GetProperty("severity").GetString());
        Assert.Equal("urgent", savedBug.GetProperty("priority").GetString());
        Assert.Equal("Correct the rounding", savedBug.GetProperty("fixNeeded").GetString());
        Assert.Equal("Open the report", savedBug.GetProperty("stepsToReproduce").GetString());
        Assert.Equal("2027-03-31", savedBug.GetProperty("dueDate").GetString());
        Assert.Equal(5, savedBug.GetProperty("storyPoints").GetInt32());
        Assert.Equal("Saves two hours a week", savedFeature.GetProperty("businessCase").GetString());
        Assert.Equal("client", savedEnhancement.GetProperty("source").GetString());
    }

    [Fact]
    public async Task OneBadRowSavesNothingAndEveryProblemIsListedByRow()
    {
        using var admin = await AdminAsync();
        var project = Unique("Bad rows");
        var projectId = await ProjectAsync(admin, project);

        var missingFields = BugRow(project, Unique("Half filled"), "No such feature");
        missingFields.Remove(ItemSheet.Reason);
        var r = await ImportAsync(admin, Fill(await TemplateAsync(admin), FeatureRow(project, Unique("Good")), missingFields));

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        var problems = Json(await r.Content.ReadAsStringAsync()).GetProperty("rows").EnumerateArray().ToList();
        Assert.Contains(problems, p => p.GetProperty("row").GetInt32() == 3 && p.GetProperty("column").GetString() == ItemSheet.Reason);
        Assert.Contains(problems, p => p.GetProperty("row").GetInt32() == 3 && p.GetProperty("column").GetString() == ItemSheet.Feature);
        Assert.Empty(Json(await admin.GetStringAsync($"/api/items?projectId={projectId}")).GetProperty("items").EnumerateArray());
    }

    [Fact]
    public async Task ImportingTheSameFileTwiceIsRefused()
    {
        using var admin = await AdminAsync();
        var project = Unique("Twice");
        await ProjectAsync(admin, project);
        var file = Fill(await TemplateAsync(admin), FeatureRow(project, Unique("Once")));

        (await ImportAsync(admin, file)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.BadRequest, (await ImportAsync(admin, file)).StatusCode);
    }

    [Fact]
    public async Task SomethingThatIsNotAWorkbookIsRefusedCleanly()
    {
        using var admin = await AdminAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await ImportAsync(admin, "not a workbook"u8.ToArray())).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await ImportAsync(admin, new byte[ItemSheet.MaxUploadBytes + 1])).StatusCode);
    }

    [Fact]
    public async Task ClientsAndAnonymousCallersCannotUseTheTemplateOrImport()
    {
        using var admin = await AdminAsync();
        var (_, customer) = await PersonAsync(admin, "customer");
        Assert.Equal(HttpStatusCode.Forbidden, (await customer.GetAsync("/api/items/template")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ImportAsync(customer, [1])).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await customer.GetAsync("/api/reports/morning")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await customer.GetAsync("/api/reports/insights")).StatusCode);

        var anonymous = app.Factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/items/template")).StatusCode);
    }

    [Fact]
    public async Task PolishNeedsALoginAndRefusesEmptyOrOversizedText()
    {
        var anonymous = app.Factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsJsonAsync("/api/text/polish", new { text = "x" })).StatusCode);

        using var admin = await AdminAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/text/polish", new { text = "  " })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/text/polish", new { text = new string('a', 5001) })).StatusCode);
    }

    [Fact]
    public async Task ImportedTextIsEncryptedInTheDatabase()
    {
        using var admin = await AdminAsync();
        var project = Unique("Encrypted");
        await ProjectAsync(admin, project);
        var row = FeatureRow(project, Unique("Secret"));
        row[ItemSheet.BusinessCase] = "Findable business case";
        (await ImportAsync(admin, Fill(await TemplateAsync(admin), row))).EnsureSuccessStatusCode();

        await using var conn = app.RawConnection();
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT \"BusinessCase\" FROM items WHERE \"BusinessCase\" <> ''";
        await using var reader = await cmd.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        do Assert.StartsWith("enc:v2:", reader.GetString(0)); while (await reader.ReadAsync());
    }

    [Fact]
    public async Task SupervisorSeesTheirLineAndAMemberSeesOnlyThemselves()
    {
        using var admin = await AdminAsync();
        // A lead who sees the reports of their reporting line, and nobody else's (managers see everyone).
        (await admin.PostAsJsonAsync("/api/admin/roles", new
        {
            key = "lead-test", name = "Lead test", description = "reporting line only",
            permissions = new[] { "team.view", "reports.own", "reports.team" },
        })).EnsureSuccessStatusCode();
        var (bossId, boss) = await PersonAsync(admin, "lead-test");
        var (reportId, report) = await PersonAsync(admin, "member", bossId);
        var (outsiderId, _) = await PersonAsync(admin, "member");

        var date = DateTime.UtcNow.ToString("yyyy-MM-dd");
        (await report.PostAsJsonAsync("/api/logs", new { kind = "blocker", hours = 2, text = "Waiting for access", date })).EnsureSuccessStatusCode();

        var morning = Json(await boss.GetStringAsync($"/api/reports/morning?date={date}"));
        var names = morning.GetProperty("people").EnumerateArray().Select(p => p.GetProperty("userId").GetString()).ToList();
        Assert.Contains(bossId, names);
        Assert.Contains(reportId, names);
        Assert.DoesNotContain(outsiderId, names);
        var row = morning.GetProperty("people").EnumerateArray().Single(p => p.GetProperty("userId").GetString() == reportId);
        Assert.Equal("Waiting for access", row.GetProperty("blockers")[0].GetString());
        Assert.Contains(row.GetProperty("talkingPoints").EnumerateArray(), t => t.GetString()!.Contains("blocker"));

        var own = Json(await report.GetStringAsync($"/api/reports/morning?date={date}")).GetProperty("people");
        Assert.Equal(reportId, own.EnumerateArray().Single().GetProperty("userId").GetString());

        // The analytics follow the same line: someone outside it cannot be asked for by ID.
        Assert.Equal(HttpStatusCode.NotFound, (await boss.GetAsync($"/api/reports/insights?userId={outsiderId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await report.GetAsync($"/api/reports/insights?userId={bossId}")).StatusCode);
        var insight = Json(await boss.GetStringAsync($"/api/reports/insights?userId={reportId}"));
        Assert.Equal(2m, insight.GetProperty("totals").GetProperty("hours").GetDecimal());

        var all = Json(await admin.GetStringAsync($"/api/reports/morning?date={date}")).GetProperty("people");
        Assert.Contains(all.EnumerateArray(), p => p.GetProperty("userId").GetString() == outsiderId);
    }
}

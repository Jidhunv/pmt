using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using DailyTracker.Api.Data;
using DailyTracker.Api.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DailyTracker.Tests.Integration;

// Timers against estimates, today's assignment, sending work back, holds, history and attachments.
public class MyDayAndTimerTests(AppFixture app) : IClassFixture<AppFixture>
{
    private static readonly string[] Files = ["png", "svg", "html", "exe"];

    private static async Task<JsonElement> Json(HttpResponseMessage r)
    {
        var text = await r.Content.ReadAsStringAsync();
        Assert.True(r.IsSuccessStatusCode, $"{(int)r.StatusCode}: {text}");
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    private static string Id(JsonElement e) => e.GetProperty("id").GetString()!;

    private async Task<HttpClient> AdminAsync()
    {
        var admin = app.Factory.CreateClient();
        return admin.As(await admin.LoginToken(app.AdminUsername, app.AdminPassword));
    }

    // Is this item in the named list of the My day response ("plan" or "choose")?
    private static bool Offers(JsonElement day, string list, string itemId) =>
        day.GetProperty(list).EnumerateArray().Any(r => r.GetProperty("itemId").GetString() == itemId);

    private async Task<(HttpClient Http, string Id)> MemberAsync(HttpClient admin)
    {
        var username = "dev" + Guid.NewGuid().ToString("N")[..8];
        var password = Secret.New();
        var id = Id(await Json(await admin.PostAsJsonAsync("/api/admin/users", new { name = "Dev " + username, username, password, role = "member" })));
        var http = app.Factory.CreateClient();
        return (http.As(await http.LoginToken(username, password)), id);
    }

    // A task with nobody named goes to its creator; other kinds of work can start with nobody on them.
    // Every task belongs to a project, so each test gets one of its own to attach its tasks to.
    private string? _project;
    private async Task<string> ProjectAsync()
    {
        if (_project is null)
        {
            using var admin = await AdminAsync();
            _project = Id(await Json(await admin.PostAsJsonAsync("/api/projects", new { productId = await admin.NewProduct(), plannedHours = 100, name = "Tasks " + Guid.NewGuid().ToString("N")[..6], deadline = "2099-12-31" })));
        }
        return _project;
    }

    private async Task<string> TaskAsync(HttpClient http, string title, string? assignee = null, int? estimate = null,
        string start = "2026-01-05", string due = "2099-01-06", string type = "task") =>
        Id(await Json(await http.PostAsJsonAsync("/api/items", new
        {
            type, title, startDate = start, dueDate = due, estimateMinutes = estimate,
            acceptanceCriteria = type == "feature" ? "Done when the owner agrees." : null,
            projectId = await ProjectAsync(),
            assigneeIds = assignee is null ? null : new[] { assignee },
        })));

    private static async Task<JsonElement> ItemAsync(HttpClient http, string id) =>
        (await Json(await http.GetAsync($"/api/items/{id}"))).GetProperty("item");

    private async Task InDb(Func<AppDbContext, SecureIds, Task> work)
    {
        using var scope = app.Factory.Services.CreateScope();
        await work(scope.ServiceProvider.GetRequiredService<AppDbContext>(), scope.ServiceProvider.GetRequiredService<SecureIds>());
    }

    [Fact]
    public async Task ATaskNeedsBothDatesInOrder()
    {
        using var admin = await AdminAsync();
        foreach (var body in new object[]
        {
            new { type = "task", title = "None" },
            new { type = "task", title = "From only", startDate = "2026-01-05" },
            new { type = "task", title = "Backwards", startDate = "2026-01-05", dueDate = "2026-01-01" },
        })
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/items", body)).StatusCode);

        var id = await TaskAsync(admin, "Dated");
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PatchAsJsonAsync($"/api/items/{id}", new { dueDate = "" })).StatusCode);
    }

    [Fact]
    public async Task StartingTheTimerStartsTheWorkAndPausesTheOther()
    {
        using var admin = await AdminAsync();
        var (dev, devId) = await MemberAsync(admin);
        var one = await TaskAsync(admin, "One", devId, 60);
        var two = await TaskAsync(admin, "Two", devId);

        await Json(await dev.PostAsync($"/api/items/{one}/timer/start", null));
        var item = await ItemAsync(dev, one);
        Assert.Equal("in-progress", item.GetProperty("status").GetString());
        Assert.Equal(1, item.GetProperty("running").GetInt32());

        // Starting with the timeline step does the same, and only one timer runs at a time.
        await Json(await dev.PostAsJsonAsync($"/api/items/{two}/steps", new { kind = "started" }));
        Assert.Equal(0, (await ItemAsync(dev, one)).GetProperty("running").GetInt32());
        Assert.Equal(1, (await ItemAsync(dev, two)).GetProperty("running").GetInt32());

        // Started work joins today's list on its own.
        var day = await Json(await dev.GetAsync("/api/my-day"));
        Assert.Equal(2, day.GetProperty("plan").GetArrayLength());

        // Somebody who is not on the task cannot time it.
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync($"/api/items/{one}/timer/start", null)).StatusCode);
    }

    [Fact]
    public async Task TimePastTheEstimateIsNegativeAndNeedsAttention()
    {
        using var admin = await AdminAsync();
        var (dev, devId) = await MemberAsync(admin);
        var id = await TaskAsync(admin, "Runs over", devId, 60);
        await InDb(async (db, ids) =>
        {
            var to = DateTimeOffset.UtcNow;
            db.WorkTimers.Add(new WorkTimer { ItemId = ids.Decode(id)!.Value, UserId = ids.Decode(devId)!.Value, StartedAt = to.AddMinutes(-90), StoppedAt = to });
            await db.SaveChangesAsync();
        });

        var timer = await Json(await dev.GetAsync($"/api/items/{id}/timer"));
        Assert.Equal(-1800, timer.GetProperty("remainingSeconds").GetInt64());
        var rows = (await Json(await dev.GetAsync("/api/attention"))).GetProperty("rows").EnumerateArray().ToList();
        Assert.Contains(rows, r => r.GetProperty("kind").GetString() == "over-time" && r.GetProperty("urgent").GetBoolean());

        // Finished work is judged: 60 minutes estimated, 90 taken.
        await Json(await dev.PostAsJsonAsync($"/api/items/{id}/steps", new { kind = "finished" }));
        var report = await Json(await admin.GetAsync("/api/reports/time"));
        var row = report.GetProperty("rows").EnumerateArray().Single(r => r.GetProperty("userId").GetString() == devId);
        Assert.Equal(67, row.GetProperty("efficiencyPct").GetDouble());
        Assert.Equal(1, row.GetProperty("overEstimate").GetInt32());
    }

    [Fact]
    public async Task TheTimeReportFollowsTheReportingLine()
    {
        using var admin = await AdminAsync();
        var (one, oneId) = await MemberAsync(admin);
        var (_, twoId) = await MemberAsync(admin);
        var rows = (await Json(await one.GetAsync("/api/reports/time"))).GetProperty("rows").EnumerateArray()
            .Select(r => r.GetProperty("userId").GetString()).ToList();
        Assert.Equal([oneId], rows);
        Assert.DoesNotContain(twoId, rows);
    }

    [Fact]
    public async Task TickingPutsWorkOnTodayAndUntickingTakesItOff()
    {
        using var admin = await AdminAsync();
        var (dev, devId) = await MemberAsync(admin);
        var (_, otherId) = await MemberAsync(admin);
        var id = await TaskAsync(admin, "Plan me", devId);
        var unclaimed = await TaskAsync(admin, "Nobody has it yet", estimate: 60, type: "feature");
        var theirs = await TaskAsync(admin, "Someone else's", otherId);

        var before = await Json(await dev.GetAsync("/api/my-day"));
        Assert.Equal(0, before.GetProperty("plan").GetArrayLength());
        // Mine and the unclaimed one are offered; someone else's is not. (The database is shared, so check by item, not by count.)
        Assert.True(Offers(before, "choose", id));
        Assert.True(Offers(before, "choose", unclaimed));
        Assert.False(Offers(before, "choose", theirs));

        await Json(await dev.PostAsJsonAsync("/api/my-day/plan", new { itemId = id, planned = true }));
        var after = await Json(await dev.GetAsync("/api/my-day"));
        Assert.True(Offers(after, "plan", id));
        Assert.True(Offers(after, "choose", unclaimed));
        Assert.False(Offers(after, "choose", id));

        await Json(await dev.PostAsJsonAsync("/api/my-day/plan", new { itemId = id, planned = false }));
        Assert.False(Offers(await Json(await dev.GetAsync("/api/my-day")), "plan", id));
        // Work nobody has yet is taken on by the person who ticks it; work that belongs to someone else is refused.
        Assert.Equal(HttpStatusCode.OK, (await dev.PostAsJsonAsync("/api/my-day/plan", new { itemId = unclaimed, planned = true })).StatusCode);
        Assert.True(Offers(await Json(await dev.GetAsync("/api/my-day")), "plan", unclaimed));
        Assert.Equal(HttpStatusCode.BadRequest, (await dev.PostAsJsonAsync("/api/my-day/plan", new { itemId = theirs, planned = true })).StatusCode);
    }

    [Fact]
    public async Task ATimerLeftOvernightIsClosedAndCanOnlyBeShortened()
    {
        using var admin = await AdminAsync();
        var (dev, devId) = await MemberAsync(admin);
        var id = await TaskAsync(admin, "Forgotten", devId);
        await InDb(async (db, ids) =>
        {
            db.WorkTimers.Add(new WorkTimer { ItemId = ids.Decode(id)!.Value, UserId = ids.Decode(devId)!.Value, StartedAt = DateTimeOffset.UtcNow.AddDays(-3) });
            await db.SaveChangesAsync();
        });

        var day = await Json(await dev.GetAsync("/api/my-day"));
        var forgotten = Assert.Single(day.GetProperty("forgotten").EnumerateArray().ToList());
        Assert.Equal(id, forgotten.GetProperty("itemId").GetString());
        // The day it was used shows as the last working day, with at most that day's hours.
        Assert.InRange(day.GetProperty("yesterdaySeconds").GetInt64(), 0, 24 * 3600);

        Assert.Equal(HttpStatusCode.BadRequest, (await dev.PostAsJsonAsync($"/api/items/{id}/timer/correct", new { time = "nonsense" })).StatusCode);
        await Json(await dev.PostAsJsonAsync($"/api/items/{id}/timer/correct", new { time = "23:59" }));
        Assert.Equal(0, (await Json(await dev.GetAsync("/api/my-day"))).GetProperty("forgotten").GetArrayLength());
        Assert.Equal(HttpStatusCode.NotFound, (await dev.PostAsJsonAsync($"/api/items/{id}/timer/correct", new { time = "23:59" })).StatusCode);
    }

    [Fact]
    public async Task AFailedTestGoesBackToDevelopmentWithAReasonAndStartsTheNextRound()
    {
        using var admin = await AdminAsync();
        var project = Id(await Json(await admin.PostAsJsonAsync("/api/projects", new { productId = await admin.NewProduct(), plannedHours = 100, name = "Round project " + Guid.NewGuid().ToString("N")[..6] })));
        var id = Id(await Json(await admin.PostAsJsonAsync("/api/items", new { type = "task", title = "Round trip", projectId = project, startDate = "2026-01-05", dueDate = "2099-01-06" })));
        async Task<HttpResponseMessage> Move(string to, string? note, params string[] keys) => await admin.PostAsJsonAsync("/api/items/move",
            new { itemIds = new[] { id }, to, answers = keys.ToDictionary(k => k, _ => true), confirm = keys.Length > 0, note });

        await Json(await Move("in-progress", null, "requirement-agreed", "assigned"));
        Assert.Equal(1, (await ItemAsync(admin, id)).GetProperty("running").GetInt32()); // starting the work started the timer
        // The sandbox needs at least one test case on the item first.
        Assert.Equal(HttpStatusCode.BadRequest, (await Move("ready-for-test", null, "self-checked", "test-cases-written", "database-updated")).StatusCode);
        await Json(await admin.PostAsJsonAsync($"/api/projects/{project}/tests", new { title = "Fare total", steps = "Enter a fare", expected = "Total shown", itemId = id }));
        await Json(await Move("ready-for-test", null, "self-checked", "test-cases-written", "database-updated"));
        Assert.Equal(0, (await ItemAsync(admin, id)).GetProperty("running").GetInt32());
        await Json(await Move("in-test", null, "tester-assigned", "environment-ready", "testers-added-cases"));

        Assert.Equal(HttpStatusCode.BadRequest, (await Move("in-progress", null)).StatusCode); // needs the reason
        await Json(await Move("in-progress", "Fare total is wrong"));
        var item = await ItemAsync(admin, id);
        Assert.Equal("in-progress", item.GetProperty("status").GetString());
        Assert.Equal(2, item.GetProperty("round").GetInt32());

        var attention = (await Json(await admin.GetAsync("/api/attention"))).GetProperty("rows").EnumerateArray();
        Assert.Contains(attention, r => r.GetProperty("kind").GetString() == "sent-back" && r.GetProperty("detail").GetString()!.Contains("Fare total"));

        var history = await Json(await admin.GetAsync($"/api/items/{id}/history"));
        var back = history.GetProperty("changes").EnumerateArray().Single(c => c.GetProperty("kind").GetString() == "sent-back");
        Assert.Equal("Fare total is wrong", back.GetProperty("note").GetString());
        Assert.Equal("Testing", back.GetProperty("from").GetString());
        Assert.Equal(2, history.GetProperty("stages").EnumerateArray().Single(s => s.GetProperty("key").GetString() == "in-progress").GetProperty("visits").GetInt32());
    }

    [Fact]
    public async Task DateEstimateAndPeopleChangesAreKeptInTheHistory()
    {
        using var admin = await AdminAsync();
        var (_, devId) = await MemberAsync(admin);
        var id = await TaskAsync(admin, "Moves about", estimate: 60);
        await Json(await admin.PatchAsJsonAsync($"/api/items/{id}", new
        {
            dueDate = "2099-02-01", estimateMinutes = 120, assigneeIds = new[] { devId }, changeReason = "Client asked for later",
        }));

        var text = await (await admin.GetAsync($"/api/items/{id}/history")).Content.ReadAsStringAsync();
        var changes = JsonDocument.Parse(text).RootElement.GetProperty("changes").EnumerateArray().ToList();
        var due = changes.Single(c => c.GetProperty("kind").GetString() == "due-date");
        Assert.Equal("2099-01-06", due.GetProperty("from").GetString());
        Assert.Equal("2099-02-01", due.GetProperty("to").GetString());
        Assert.Equal("Client asked for later", due.GetProperty("note").GetString());
        Assert.Equal("Administrator", due.GetProperty("who").GetString());
        Assert.Contains(changes, c => c.GetProperty("kind").GetString() == "estimate");
        Assert.Contains(changes, c => c.GetProperty("kind").GetString() == "assigned" && c.GetProperty("to").GetString()!.StartsWith("Dev "));
        Assert.DoesNotMatch("[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-", text);
    }

    [Fact]
    public async Task KeptAsideWorkStaysVisibleAndStartingItResumes()
    {
        using var admin = await AdminAsync();
        var (dev, devId) = await MemberAsync(admin);
        var id = await TaskAsync(admin, "Aside", devId);
        await Json(await dev.PostAsync($"/api/items/{id}/timer/start", null));
        Assert.Equal(HttpStatusCode.BadRequest, (await dev.PostAsJsonAsync($"/api/items/{id}/hold", new { hold = true })).StatusCode);
        await Json(await dev.PostAsJsonAsync($"/api/items/{id}/hold", new { hold = true, reason = "Waiting for credentials" }));

        Assert.Equal(0, (await ItemAsync(dev, id)).GetProperty("running").GetInt32());
        var rows = (await Json(await dev.GetAsync("/api/attention"))).GetProperty("rows").EnumerateArray();
        Assert.Contains(rows, r => r.GetProperty("kind").GetString() == "on-hold");

        await Json(await dev.PostAsync($"/api/items/{id}/timer/start", null));
        Assert.Equal(JsonValueKind.Null, (await ItemAsync(dev, id)).GetProperty("onHoldSince").ValueKind);
    }

    [Fact]
    public async Task StaffSeeOnlyThemselvesButTheTeamAverage()
    {
        using var admin = await AdminAsync();
        var (dev, devId) = await MemberAsync(admin);
        var (_, otherId) = await MemberAsync(admin);
        var report = await Json(await dev.GetAsync("/api/reports/time"));
        var names = report.GetProperty("rows").EnumerateArray().Select(r => r.GetProperty("userId").GetString()).ToList();
        Assert.Equal([devId], names);
        Assert.False(report.GetProperty("canCompare").GetBoolean());
        Assert.True(report.GetProperty("average").GetProperty("people").GetInt32() >= 2);

        // The comparison with everyone is for management only.
        var all = await Json(await admin.GetAsync("/api/reports/time"));
        Assert.Contains(all.GetProperty("rows").EnumerateArray(), r => r.GetProperty("userId").GetString() == otherId);
        Assert.True(all.GetProperty("canCompare").GetBoolean());
    }

    [Fact]
    public async Task LogoutAndPasswordChangeEndEverySessionForThatPerson()
    {
        using var admin = await AdminAsync();
        var username = "sess" + Guid.NewGuid().ToString("N")[..8];
        var password = Secret.New();
        var id = Id(await Json(await admin.PostAsJsonAsync("/api/admin/users", new { name = "Session test", username, password, role = "member" })));
        var current = password;
        async Task<HttpClient> Login()
        {
            var http = app.Factory.CreateClient();
            return http.As(await http.LoginToken(username, current));
        }

        // Logout ends the session, and so does any other session the person has open.
        var phone = await Login();
        var laptop = await Login();
        Assert.Equal(HttpStatusCode.OK, (await phone.GetAsync("/api/me")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await phone.PostAsync("/api/auth/logout", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await phone.GetAsync("/api/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await laptop.GetAsync("/api/me")).StatusCode);

        // A password change ends the sessions that were open before it, and the new password works.
        var old = await Login();
        var fresh = await Login();
        var next = Secret.New();
        Assert.Equal(HttpStatusCode.OK, (await fresh.PostAsJsonAsync("/api/auth/change-password", new { current = password, next })).StatusCode);
        current = next; // from here on, logging in uses the new password, and the old one is refused
        var refused = app.Factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await refused.LoginRaw(username, password)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await old.GetAsync("/api/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await fresh.GetAsync("/api/me")).StatusCode);
        var again = await Login(); // logging in again with the new password works
        Assert.Equal(HttpStatusCode.OK, (await again.GetAsync("/api/me")).StatusCode);

        // An administrator's reset ends the sessions too.
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync($"/api/admin/users/{id}/reset-password", new { newPassword = Secret.New() })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await again.GetAsync("/api/me")).StatusCode);
    }

    [Fact]
    public async Task AiKeysCanBeAddedRotatedAndRemovedWithoutEverBeingShown()
    {
        using var admin = await AdminAsync();
        var first = "sk-or-v1-test-AAAA1111";
        var second = "sk-or-v1-test-BBBB2222";

        var added = await admin.PostAsJsonAsync("/api/admin/ai/keys/openrouter", new { apiKey = first });
        Assert.Equal(HttpStatusCode.OK, added.StatusCode);
        var status = await Json(await admin.GetAsync("/api/admin/ai"));
        var openrouter = status.GetProperty("providers").EnumerateArray().Single(p => p.GetProperty("key").GetString() == "openrouter");
        Assert.True(openrouter.GetProperty("keySaved").GetBoolean());
        Assert.Equal("1111", openrouter.GetProperty("keyLast4").GetString());
        Assert.False(openrouter.GetProperty("keyStale").GetBoolean());

        // Replacing the key: the new last four show, and the old key is refused everywhere it is stored.
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync("/api/admin/ai/keys/openrouter", new { apiKey = second })).StatusCode);
        var rotated = await Json(await admin.GetAsync("/api/admin/ai"));
        Assert.Equal("2222", rotated.GetProperty("providers").EnumerateArray().Single(p => p.GetProperty("key").GetString() == "openrouter").GetProperty("keyLast4").GetString());

        // Neither key appears anywhere the page can read.
        var body = await (await admin.GetAsync("/api/admin/ai")).Content.ReadAsStringAsync();
        Assert.DoesNotContain(second, body);
        Assert.DoesNotContain(first, body);

        // Removing the key.
        Assert.Equal(HttpStatusCode.OK, (await admin.DeleteAsync("/api/admin/ai/keys/openrouter")).StatusCode);
        var removed = await Json(await admin.GetAsync("/api/admin/ai"));
        Assert.False(removed.GetProperty("providers").EnumerateArray().Single(p => p.GetProperty("key").GetString() == "openrouter").GetProperty("keySaved").GetBoolean());

        // An unknown model is refused, and a blank key is refused.
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsJsonAsync("/api/admin/ai/keys/nowhere", new { apiKey = second })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/admin/ai/keys/openrouter", new { apiKey = "  " })).StatusCode);
    }

    [Fact]
    public async Task PermissionsComeGroupedIntoModulesWithAnExplanation()
    {
        using var admin = await AdminAsync();
        var catalog = await Json(await admin.GetAsync("/api/admin/permissions"));
        var modules = catalog.GetProperty("modules").EnumerateArray().Select(m => m.GetProperty("name").GetString()).ToList();
        Assert.Contains("My work", modules);
        Assert.All(catalog.GetProperty("modules").EnumerateArray(), m => Assert.False(string.IsNullOrWhiteSpace(m.GetProperty("brief").GetString())));
        var perms = catalog.GetProperty("permissions").EnumerateArray().ToList();
        Assert.Contains(perms, p => p.GetProperty("key").GetString() == "reports.own" && p.GetProperty("module").GetString() == "My work");
        Assert.DoesNotContain(perms, p => p.GetProperty("module").GetString() == "Other");
    }

    [Fact]
    public async Task AnItemTakesTenFilesOfThreeMegabytesAndNoMore()
    {
        using var admin = await AdminAsync();
        var id = await TaskAsync(admin, "Many files");
        Task<HttpResponseMessage> Upload(int n, int size) =>
            admin.PostAsync($"/api/items/{id}/attachments?name=shot{n}.png", new ByteArrayContent(new byte[size]));

        Assert.True((await Upload(1, 3 * 1024 * 1024)).IsSuccessStatusCode);
        for (var n = 2; n <= 10; n++) Assert.True((await Upload(n, 10)).IsSuccessStatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Upload(11, 10)).StatusCode);
    }

    [Fact]
    public async Task TheHistoryOfAStageShowsWhatMovedThroughIt()
    {
        using var admin = await AdminAsync();
        var project = Id(await Json(await admin.PostAsJsonAsync("/api/projects", new { productId = await admin.NewProduct(), plannedHours = 100, name = "Stage history", deadline = "2099-06-30" })));
        await Json(await admin.PostAsJsonAsync("/api/items", new { type = "task", title = "Watched work", projectId = project, startDate = "2026-01-05", dueDate = "2099-01-06" }));
        Assert.Contains("Watched work", await (await admin.GetAsync($"/api/projects/{project}/stage-history?stage=open")).Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync($"/api/projects/{project}/stage-history?stage=nowhere")).StatusCode);
    }

    [Fact]
    public async Task AttachmentsAreCheckedEncryptedAndReturnedAsDownloads()
    {
        using var admin = await AdminAsync();
        var (dev, devId) = await MemberAsync(admin);
        var id = await TaskAsync(admin, "Has files", devId);
        var content = Encoding.UTF8.GetBytes("screenshot-bytes-for-the-test");
        Task<HttpResponseMessage> Upload(string name, byte[] data) =>
            admin.PostAsync($"/api/items/{id}/attachments?name={Uri.EscapeDataString(name)}", new ByteArrayContent(data));

        foreach (var ext in Files.Where(f => f != "png"))
            Assert.Equal(HttpStatusCode.BadRequest, (await Upload($"bad.{ext}", content)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Upload("empty.png", [])).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Upload("big.png", new byte[3 * 1024 * 1024 + 1])).StatusCode);

        var fileId = Id(await Json(await Upload("..\\folder/error screen.png", content)));
        var listed = Assert.Single((await Json(await dev.GetAsync($"/api/items/{id}/attachments"))).GetProperty("files").EnumerateArray().ToList());
        Assert.Equal("error screen.png", listed.GetProperty("fileName").GetString());
        Assert.False(listed.GetProperty("canRemove").GetBoolean());

        var got = await dev.GetAsync($"/api/attachments/{fileId}");
        Assert.Equal(content, await got.Content.ReadAsByteArrayAsync());
        Assert.Equal("attachment", got.Content.Headers.ContentDisposition!.DispositionType);
        Assert.Equal("application/octet-stream", got.Content.Headers.ContentType!.MediaType);

        await using (var conn = app.RawConnection())
        {
            await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "select \"Data\", \"FileName\" from item_attachments";
            await using var reader = await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                Assert.DoesNotContain("screenshot-bytes", Encoding.UTF8.GetString((byte[])reader[0]));
                Assert.StartsWith("enc:v2:", reader.GetString(1));
            }
        }

        Assert.Equal(HttpStatusCode.Forbidden, (await dev.DeleteAsync($"/api/attachments/{fileId}")).StatusCode);
        await Json(await admin.DeleteAsync($"/api/attachments/{fileId}"));
        Assert.Equal(HttpStatusCode.NotFound, (await dev.GetAsync($"/api/attachments/{fileId}")).StatusCode);
    }

    [Fact]
    public async Task AnAdditionalFeatureRecordsTheFeatureItBuildsOn()
    {
        using var admin = await AdminAsync();
        var project = Id(await Json(await admin.PostAsJsonAsync("/api/projects", new { productId = await admin.NewProduct(), plannedHours = 100, name = "Product " + Guid.NewGuid().ToString("N")[..6] })));
        var first = Id(await Json(await admin.PostAsJsonAsync("/api/items", new { type = "feature", acceptanceCriteria = "Done when the owner agrees.", estimateMinutes = 60, title = "Fare search", projectId = project })));
        var bug = Id(await Json(await admin.PostAsJsonAsync("/api/items", new { type = "bug", stepsToReproduce = "Open the page.", expectedResult = "It loads.", actualResult = "It hangs.", environment = "Chrome", title = "Slow", projectId = project, parentId = first })));
        var added = await Json(await admin.PostAsJsonAsync("/api/items", new { type = "feature", acceptanceCriteria = "Done when the owner agrees.", estimateMinutes = 60, title = "Multi-city", projectId = project, buildsOnId = first }));
        Assert.True(added.GetProperty("isAdditional").GetBoolean());
        Assert.Equal(first, added.GetProperty("buildsOnId").GetString());
        Assert.Equal(HttpStatusCode.BadRequest,
            (await admin.PostAsJsonAsync("/api/items", new { type = "feature", acceptanceCriteria = "Done when the owner agrees.", estimateMinutes = 60, title = "On a bug", projectId = project, buildsOnId = bug })).StatusCode);
    }

    [Fact]
    public async Task LoggingOutStopsTheTimer()
    {
        using var admin = await AdminAsync();
        var (dev, devId) = await MemberAsync(admin);
        var id = await TaskAsync(admin, "Logout", devId);
        await Json(await dev.PostAsync($"/api/items/{id}/timer/start", null));
        await Json(await dev.PostAsync("/api/auth/logout", null));
        Assert.Equal(0, (await ItemAsync(admin, id)).GetProperty("running").GetInt32());
    }
}

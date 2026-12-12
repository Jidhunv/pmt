using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace DailyTracker.Tests.Integration;

// Self scope: a role with the work and team areas set to "own records only" sees and changes only its own items,
// and sees only its own row on Team day. The Administrator and All-scope roles are unaffected.
public class SelfScopeTests(AppFixture app) : IClassFixture<AppFixture>
{
    private static async Task<JsonElement> Json(HttpResponseMessage r)
    {
        var text = await r.Content.ReadAsStringAsync();
        Assert.True(r.IsSuccessStatusCode, $"{(int)r.StatusCode}: {text}");
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    private async Task<HttpClient> AdminClient()
    {
        var admin = app.Factory.CreateClient();
        return admin.As(await admin.LoginToken(app.AdminUsername, app.AdminPassword));
    }

    // A custom role: work view/read/update and team view, with work and team set to own records only.
    private async Task<string> CreateSelfRole(HttpClient admin)
    {
        var key = "self" + Guid.NewGuid().ToString("N")[..8];
        var r = await admin.PostAsJsonAsync("/api/admin/roles", new
        {
            key,
            name = "Own records " + key,
            description = "Self scope test",
            access = new
            {
                grants = new Dictionary<string, string[]>
                {
                    ["work"] = ["view", "read", "update"],
                    ["team"] = ["view"],
                },
                scopes = new Dictionary<string, string> { ["work"] = "self", ["team"] = "self" },
            },
        });
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return key;
    }

    private async Task<HttpClient> SignedInWithRole(HttpClient admin, string role)
    {
        var username = "scope" + Guid.NewGuid().ToString("N")[..8];
        const string password = "Scope-Check-2026-x";
        (await admin.PostAsJsonAsync("/api/admin/users", new { name = "Scope " + username, username, password, role })).EnsureSuccessStatusCode();
        var c = app.Factory.CreateClient();
        return c.As(await c.LoginToken(username, password));
    }

    private static async Task<string> ProjectId(HttpClient admin)
    {
        var r = await admin.PostAsJsonAsync("/api/projects", new { productId = await admin.NewProduct(), plannedHours = 10, name = "Scope project " + Guid.NewGuid().ToString("N")[..6] });
        return (await Json(r)).GetProperty("id").GetString()!;
    }

    private static async Task<string> TaskId(HttpClient client, string projectId, string title)
    {
        var r = await client.PostAsJsonAsync("/api/items", new { type = "task", title, projectId, startDate = "2026-12-01", dueDate = "2026-12-05" });
        return (await Json(r)).GetProperty("id").GetString()!;
    }

    private static async Task<List<string>> VisibleTitles(HttpClient client, string projectId)
    {
        var items = (await Json(await client.GetAsync($"/api/items?projectId={projectId}"))).GetProperty("items");
        return items.EnumerateArray().Select(i => i.GetProperty("title").GetString()!).ToList();
    }

    [Fact]
    public async Task OwnScopeSeesOnlyItemsThePersonOwns_AndAllScopeSeesEverything()
    {
        var admin = await AdminClient();
        var role = await CreateSelfRole(admin);
        var scoped = await SignedInWithRole(admin, role);
        var projectId = await ProjectId(admin);

        var mine = "Mine " + Guid.NewGuid().ToString("N")[..6];
        var theirs = "Theirs " + Guid.NewGuid().ToString("N")[..6];
        var mineId = await TaskId(scoped, projectId, mine);
        var theirsId = await TaskId(admin, projectId, theirs);

        var scopedTitles = await VisibleTitles(scoped, projectId);
        Assert.Contains(mine, scopedTitles);
        Assert.DoesNotContain(theirs, scopedTitles);

        // Someone else's item is not found, the same as an item that does not exist.
        Assert.Equal(HttpStatusCode.NotFound, (await scoped.GetAsync($"/api/items/{theirsId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await scoped.PatchAsJsonAsync($"/api/items/{theirsId}", new { title = "Changed" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await scoped.GetAsync($"/api/items/{mineId}")).StatusCode);

        // The Administrator is never narrowed by a role's scope.
        var adminTitles = await VisibleTitles(admin, projectId);
        Assert.Contains(mine, adminTitles);
        Assert.Contains(theirs, adminTitles);
    }

    [Fact]
    public async Task OwnScopeTeamDayShowsOnlyThePersonsOwnRow()
    {
        var admin = await AdminClient();
        var role = await CreateSelfRole(admin);
        var scoped = await SignedInWithRole(admin, role);

        var day = await Json(await scoped.GetAsync("/api/day"));
        var rows = day.GetProperty("attendance").EnumerateArray().ToList();
        Assert.Single(rows);

        var everyone = await Json(await admin.GetAsync("/api/day"));
        Assert.True(everyone.GetProperty("attendance").GetArrayLength() > 1);
    }
}

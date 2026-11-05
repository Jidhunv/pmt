using System.Net;
using System.Net.Http.Json;
using DailyTracker.Api.Data;
using DailyTracker.Api.Services;
using DailyTracker.Tests;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DailyTracker.Tests.Integration;

// The AI models page: who can open it, that keys are stored encrypted and never returned, and that cloud use is refused
// until an administrator allows it.
public class AiSettingsTests(AppFixture app) : IClassFixture<AppFixture>
{
    private const string TestKey = "sk-TEST-SECRET-9f2c71ab";

    private async Task<HttpClient> AdminAsync()
    {
        var admin = app.Factory.CreateClient();
        admin.As(await admin.LoginToken(app.AdminUsername, app.AdminPassword));
        return admin;
    }

    private static object Settings(string provider, bool allowCloud, string? model = "test-model", string? baseUrl = null, string? apiKey = null) => new
    {
        provider,
        allowCloud,
        providers = new Dictionary<string, object>
        {
            [provider] = new { model, baseUrl = baseUrl ?? "", apiKey = apiKey ?? "" },
        },
    };

    [Fact]
    public async Task OnlyPeopleWithTheAiPermissionCanOpenThePage()
    {
        using var admin = await AdminAsync();
        var user = "aiplain" + Guid.NewGuid().ToString("N")[..6];
        var password = Secret.New();
        (await admin.PostAsJsonAsync("/api/admin/users", new { name = "Plain Member", username = user, password, role = "member" })).EnsureSuccessStatusCode();
        using var login = app.Factory.CreateClient();
        using var member = app.Factory.CreateClient().As(await login.LoginToken(user, password));

        Assert.Equal(HttpStatusCode.Forbidden, (await member.GetAsync("/api/admin/ai")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await member.PutAsJsonAsync("/api/admin/ai", Settings(LlmProviders.Ollama, false))).StatusCode);
    }

    [Fact]
    public async Task ASavedKeyIsStoredEncryptedAndNeverReturned()
    {
        using var admin = await AdminAsync();
        var save = await admin.PutAsJsonAsync("/api/admin/ai", Settings(LlmProviders.OpenAi, false, "gpt-test", null, TestKey));
        Assert.Equal(HttpStatusCode.OK, save.StatusCode);

        var page = await admin.GetStringAsync("/api/admin/ai");
        Assert.DoesNotContain("TEST-SECRET", page);
        Assert.Contains("\"keySaved\":true", page.Replace(" ", ""));

        using var scope = app.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var stored = await db.Documents.AsNoTracking().FirstAsync(d => d.Collection == "ai-settings" && d.Key == "active");
        Assert.DoesNotContain("TEST-SECRET", stored.Body);
    }

    [Fact]
    public async Task AddressesAreCheckedBeforeSaving()
    {
        using var admin = await AdminAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync("/api/admin/ai", Settings(LlmProviders.OpenAi, false, "gpt", "http://api.openai.com", TestKey))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync("/api/admin/ai", Settings(LlmProviders.Anthropic, false, "claude", "http://169.254.169.254", TestKey))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync("/api/admin/ai", Settings(LlmProviders.Gemini, false, "bad model name!", null, TestKey))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync("/api/admin/ai", new { provider = "unknown", allowCloud = false })).StatusCode);
    }

    [Fact]
    public async Task ACloudModelNeedsItsKeyBeforeItCanBeChosen()
    {
        using var admin = await AdminAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync("/api/admin/ai", Settings(LlmProviders.Anthropic, true, "claude-haiku-5-5"))).StatusCode);
    }

    [Fact]
    public async Task ACloudModelIsRefusedByTheTestUntilCloudUseIsAllowed()
    {
        using var admin = await AdminAsync();
        (await admin.PutAsJsonAsync("/api/admin/ai", Settings(LlmProviders.Gemini, false, "gemini-test", null, TestKey))).EnsureSuccessStatusCode();

        var refused = await admin.PostAsync("/api/admin/ai/test", null);
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.DoesNotContain("TEST-SECRET", await refused.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task TheLocalModelTestAnswersWithOkOrSaysItIsNotReachable()
    {
        // The local model may or may not be running where the tests run. Either answer is valid; a crash is not.
        using var admin = await AdminAsync();
        (await admin.PutAsJsonAsync("/api/admin/ai", Settings(LlmProviders.Ollama, false, "gemma4:latest", "http://localhost:11434"))).EnsureSuccessStatusCode();

        var r = await admin.PostAsync("/api/admin/ai/test", null);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var body = await r.Content.ReadAsStringAsync();
        Assert.Contains("\"ok\":", body.Replace(" ", ""));
    }
}

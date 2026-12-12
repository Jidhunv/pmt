using System.Text.RegularExpressions;
using DailyTracker.Api.Config;
using DailyTracker.Api.Data;
using DailyTracker.Api.Security;
using DailyTracker.Api.Services;

namespace DailyTracker.Api.Endpoints;

// Back office: choose the language model for the whole app, its address and key, and whether client text may go to
// a cloud service. Keys are encrypted before they are stored and are never sent back to the browser.
public static class AiSettingsEndpoints
{
    public sealed record ProviderRequest(string? Model, string? BaseUrl, string? ApiKey, bool? ClearKey);
    public sealed record AiSettingsRequest(string? Provider, bool? AllowCloud, Dictionary<string, ProviderRequest>? Providers);
    public sealed record KeyRequest(string? ApiKey);

    // Keys older than this are flagged on the AI models page, so they get replaced on a schedule.
    public const int KeyRotationDays = 90;

    private static readonly Regex ModelName = new(@"^[A-Za-z0-9._:/\-]{1,120}$", RegexOptions.Compiled);

    public static void MapAiSettingsEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api/admin/ai").RequireAuthorization();

        api.MapGet("/", Get);                                  // ai.manage
        api.MapPut("/", Save);                                 // ai.manage
        api.MapPost("/test", Test).RequireRateLimiting("polish"); // ai.manage, sends one harmless word
        api.MapPost("/keys/{provider}", RotateKey);           // ai.manage: add or replace one model's key, recorded as a rotation
        api.MapDelete("/keys/{provider}", RevokeKey);         // ai.manage: remove one model's key now
    }

    private static (string Model, string BaseUrl) Effective(LlmProviders.Info p, AiProviderSettings? saved, AppSettings settings)
    {
        var isOllama = p.Key == LlmProviders.Ollama;
        var model = string.IsNullOrWhiteSpace(saved?.Model) ? (isOllama ? settings.OllamaModel : p.DefaultModel) : saved!.Model;
        var baseUrl = string.IsNullOrWhiteSpace(saved?.BaseUrl) ? (isOllama ? settings.OllamaUrl : p.DefaultBaseUrl) : saved!.BaseUrl;
        return (model, baseUrl);
    }

    private static async Task<IResult> Get(HttpContext ctx, AppDbContext db, AppSettings settings)
    {
        var (_, deny) = await Common.Require(ctx, db, Perm.ManageAi);
        if (deny is not null) return deny;

        var (row, doc) = await DocumentStore.GetAsync<AiSettingsDoc>(db, DbLlmConfigSource.Collection, DbLlmConfigSource.Key);
        return Results.Ok(new
        {
            provider = doc?.Provider ?? LlmProviders.Ollama,
            allowCloud = doc?.AllowCloud ?? false,
            updatedAt = row?.UpdatedAt,
            providers = LlmProviders.All.Select(p =>
            {
                var saved = doc?.Providers.GetValueOrDefault(p.Key);
                var (model, baseUrl) = Effective(p, saved, settings);
                var age = saved?.KeySetAt is { } set ? DateTimeOffset.UtcNow - set : (TimeSpan?)null;
                return new
                {
                    key = p.Key, label = p.Label, needsKey = p.NeedsKey,
                    model, baseUrl, defaultBaseUrl = p.DefaultBaseUrl,
                    keySaved = !string.IsNullOrEmpty(saved?.ApiKeyEnc),   // only whether a key is saved, never the key
                    keyLast4 = saved?.KeyLast4 ?? "",
                    keySetAt = saved?.KeySetAt,
                    keyAgeDays = age is null ? (int?)null : (int)age.Value.TotalDays,
                    keyStale = age is { } a && a > TimeSpan.FromDays(KeyRotationDays),
                    cloud = LlmPolicy.IsCloud(p.Key, model, baseUrl),
                };
            }),
        });
    }

    private static async Task<IResult> Save(AiSettingsRequest req, HttpContext ctx, AppDbContext db, FieldCipher cipher, AppSettings settings)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.ManageAi);
        if (deny is not null) return deny;

        var active = LlmProviders.Find(req.Provider);
        if (active is null) return Results.BadRequest(new { error = "Choose which model to use." });

        var (_, doc) = await DocumentStore.GetAsync<AiSettingsDoc>(db, DbLlmConfigSource.Collection, DbLlmConfigSource.Key);
        var result = new Dictionary<string, AiProviderSettings>();
        var keysChanged = new List<string>();

        foreach (var p in LlmProviders.All)
        {
            var saved = doc?.Providers.GetValueOrDefault(p.Key);
            var input = req.Providers?.GetValueOrDefault(p.Key);

            var model = (input?.Model ?? saved?.Model ?? "").Trim();
            var baseUrl = (input?.BaseUrl ?? saved?.BaseUrl ?? "").Trim();
            if (baseUrl.Length == 0) baseUrl = p.DefaultBaseUrl;
            if (model.Length > 0 && !ModelName.IsMatch(model))
                return Results.BadRequest(new { error = $"{p.Label}: model names use letters, digits and . _ : / - only." });
            if (baseUrl.Length > 0 && LlmPolicy.ValidateBaseUrl(baseUrl) is { } urlError)
                return Results.BadRequest(new { error = $"{p.Label}: {urlError}" });

            var keyEnc = saved?.ApiKeyEnc ?? "";
            DateTimeOffset? keySetAt = saved?.KeySetAt;
            var keyLast4 = saved?.KeyLast4 ?? "";
            if (input?.ClearKey == true)
            {
                keyEnc = "";
                keySetAt = null;
                keyLast4 = "";
                keysChanged.Add(p.Key + " (removed)");
            }
            else if (!string.IsNullOrEmpty(input?.ApiKey))
            {
                var key = input.ApiKey.Trim();
                if (key.Length > 300 || key.Any(char.IsControl) || key.Any(char.IsWhiteSpace))
                    return Results.BadRequest(new { error = $"{p.Label}: the key has characters that are not allowed." });
                keysChanged.Add(p.Key + (keyEnc.Length > 0 ? " (replaced)" : " (added)"));
                keyEnc = cipher.Encrypt(key);
                keySetAt = DateTimeOffset.UtcNow;
                keyLast4 = Last4(key);
            }

            // The model that is chosen must be complete before it is saved.
            if (p.Key == active.Key)
            {
                if (model.Length == 0) return Results.BadRequest(new { error = $"Enter the model name for {p.Label}." });
                if (baseUrl.Length == 0) return Results.BadRequest(new { error = $"Enter the address for {p.Label}." });
                if (p.NeedsKey && keyEnc.Length == 0) return Results.BadRequest(new { error = $"Enter the API key for {p.Label}." });
            }

            result[p.Key] = new AiProviderSettings(model, baseUrl, keyEnc, keySetAt, keyLast4);
        }

        var allowCloud = req.AllowCloud ?? false;
        DocumentStore.Put(db, DbLlmConfigSource.Collection, DbLlmConfigSource.Key,
            new AiSettingsDoc(active.Key, allowCloud, result, DateTimeOffset.UtcNow), me!.Id);
        Common.Audit(db, ctx, me.Id, "ai.settings", "ai-settings", DbLlmConfigSource.Key,
            $"model={active.Key}; cloud use={allowCloud}; keys changed: {(keysChanged.Count == 0 ? "none" : string.Join(", ", keysChanged))}");
        await db.SaveChangesAsync();
        return Results.Ok(new { ok = true });
    }

    private static string Last4(string key) => key.Length >= 4 ? key[^4..] : "";

    // Replaces one model's key at once: the old key stops working here the moment the new one is saved.
    private static async Task<IResult> RotateKey(string provider, KeyRequest req, HttpContext ctx, AppDbContext db, FieldCipher cipher)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.ManageAi);
        if (deny is not null) return deny;
        if (LlmProviders.Find(provider) is null) return Results.NotFound();

        var key = (req.ApiKey ?? "").Trim();
        if (key.Length == 0) return Results.BadRequest(new { error = "Paste the new key first." });
        if (key.Length > 300 || key.Any(char.IsControl) || key.Any(char.IsWhiteSpace))
            return Results.BadRequest(new { error = "The key has characters that are not allowed." });

        var (_, doc) = await DocumentStore.GetAsync<AiSettingsDoc>(db, DbLlmConfigSource.Collection, DbLlmConfigSource.Key);
        var providers = doc is null ? new Dictionary<string, AiProviderSettings>() : new Dictionary<string, AiProviderSettings>(doc.Providers);
        var before = providers.GetValueOrDefault(provider);
        var now = DateTimeOffset.UtcNow;
        providers[provider] = new AiProviderSettings(before?.Model ?? "", before?.BaseUrl ?? "", cipher.Encrypt(key), now, Last4(key));
        DocumentStore.Put(db, DbLlmConfigSource.Collection, DbLlmConfigSource.Key,
            new AiSettingsDoc(doc?.Provider ?? LlmProviders.Ollama, doc?.AllowCloud ?? false, providers, now), me!.Id);
        Common.Audit(db, ctx, me.Id, "ai.key.rotated", "ai-settings", provider,
            $"{(string.IsNullOrEmpty(before?.ApiKeyEnc) ? "added" : "replaced")}; ends {Last4(key)}");
        await db.SaveChangesAsync();
        return Results.Ok(new { ok = true, keyLast4 = Last4(key), keySetAt = now });
    }

    private static async Task<IResult> RevokeKey(string provider, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.ManageAi);
        if (deny is not null) return deny;
        if (LlmProviders.Find(provider) is null) return Results.NotFound();

        var (_, doc) = await DocumentStore.GetAsync<AiSettingsDoc>(db, DbLlmConfigSource.Collection, DbLlmConfigSource.Key);
        if (doc is null || !doc.Providers.TryGetValue(provider, out var before) || string.IsNullOrEmpty(before.ApiKeyEnc))
            return Results.NotFound(new { error = "No key is saved for that model." });

        var providers = new Dictionary<string, AiProviderSettings>(doc.Providers)
        {
            [provider] = before with { ApiKeyEnc = "", KeySetAt = null, KeyLast4 = "" },
        };
        var now = DateTimeOffset.UtcNow;
        DocumentStore.Put(db, DbLlmConfigSource.Collection, DbLlmConfigSource.Key,
            new AiSettingsDoc(doc.Provider, doc.AllowCloud, providers, now), me!.Id);
        Common.Audit(db, ctx, me.Id, "ai.key.revoked", "ai-settings", provider, $"ended {before.KeyLast4}");
        await db.SaveChangesAsync();
        return Results.Ok(new { ok = true });
    }

    private static async Task<IResult> Test(HttpContext ctx, AppDbContext db, ILlmConfigSource source, LlmClient llm, CancellationToken cancel)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.ManageAi);
        if (deny is not null) return deny;

        var config = await source.CurrentAsync(cancel);
        if (!LlmPolicy.MayUse(config))
            return Results.Json(new { error = "This model is a cloud service. Turn on cloud use and save first." }, statusCode: StatusCodes.Status409Conflict);

        // One fixed, harmless question. No client text is sent by the test.
        var reply = await llm.CompleteAsync(config, "You check a connection.", "Reply with the single word OK.", 10, cancel);
        Common.Audit(db, ctx, me!.Id, "ai.test", "ai-settings", DbLlmConfigSource.Key, config.Provider + (reply is null ? " failed" : " ok"));
        await db.SaveChangesAsync(cancel);

        return Results.Ok(new
        {
            ok = reply is not null,
            provider = config.Provider,
            model = config.Model,
            cloud = config.IsCloud,
            message = reply is null
                ? "No reply. Check the address, the model name and the key, and that the service is running."
                : "The model replied.",
        });
    }
}

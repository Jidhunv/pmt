using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using DailyTracker.Api.Config;
using DailyTracker.Api.Data;
using DailyTracker.Api.Security;

namespace DailyTracker.Api.Services;

// The language models the back office can use. Only one is active at a time, chosen on the AI models page.
public static class LlmProviders
{
    public const string Ollama = "ollama";
    public const string OpenAi = "openai";
    public const string Anthropic = "anthropic";
    public const string Gemini = "gemini";
    public const string OpenRouter = "openrouter";
    public const string Ifm = "ifm";

    public sealed record Info(string Key, string Label, string DefaultBaseUrl, string DefaultModel, bool NeedsKey);

    public static readonly Info[] All =
    [
        new(Ollama, "Ollama (on this machine)", "http://localhost:11434", "gemma4:latest", false),
        new(OpenAi, "OpenAI GPT", "https://api.openai.com", "", true),
        new(Anthropic, "Anthropic Claude", "https://api.anthropic.com", "claude-haiku-5-5", true),
        new(Gemini, "Google Gemini", "https://generativelanguage.googleapis.com", "", true),
        new(OpenRouter, "OpenRouter (one key, many models)", "https://openrouter.ai/api", "openai/gpt-4o-mini", true),
        new(Ifm, "IFM (OpenAI-compatible endpoint)", "", "", false),
    ];

    public static Info? Find(string? key) => All.FirstOrDefault(p => p.Key == key);
}

// What the client needs to call the active model. The key is decrypted here and goes nowhere else.
public sealed record LlmConfig(string Provider, bool AllowCloud, string Model, string BaseUrl, string ApiKey)
{
    public bool IsCloud => LlmPolicy.IsCloud(Provider, Model, BaseUrl);
}

public static class LlmPolicy
{
    // A cloud service receives client and project text. It is used only when an administrator has turned that on.
    public static bool IsCloud(string provider, string model, string baseUrl)
    {
        // Ollama models named "...-cloud" run on Ollama's servers, even though the address is local.
        if (provider == LlmProviders.Ollama && model.Contains("cloud", StringComparison.OrdinalIgnoreCase)) return true;
        return !IsPrivateHost(baseUrl);
    }

    public static bool MayUse(LlmConfig config) => !config.IsCloud || config.AllowCloud;

    public static bool IsPrivateHost(string baseUrl)
    {
        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri)) return false;
        var host = uri.Host.ToLowerInvariant();
        if (host == "localhost") return true;
        if (!IPAddress.TryParse(host, out var ip)) return false;
        if (IPAddress.IsLoopback(ip)) return true;
        if (ip.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork) return false;
        var b = ip.GetAddressBytes();
        return b[0] == 10 || (b[0] == 172 && b[1] is >= 16 and <= 31) || (b[0] == 192 && b[1] == 168);
    }

    // Checks an address an administrator types in. Cloud addresses must use https; a private address may use http.
    // Link-local addresses (including the cloud metadata address 169.254.169.254) are refused.
    public static string? ValidateBaseUrl(string url)
    {
        if (url.Length > 300) return "The address is too long.";
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
            return "The address must start with https:// (or http:// for a machine on this network).";
        if (uri.UserInfo.Length > 0 || uri.Query.Length > 0 || uri.Fragment.Length > 0)
            return "The address cannot contain a user name, a query or a fragment.";
        if (IPAddress.TryParse(uri.Host, out var ip) && ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork
            && ip.GetAddressBytes()[0] == 169 && ip.GetAddressBytes()[1] == 254)
            return "Link-local addresses are not allowed.";
        if (uri.Scheme == "http" && !IsPrivateHost(url))
            return "Only a machine on this network can use http://. Cloud services must use https://.";
        return null;
    }
}

// Calls the active model. Every provider returns null on failure, so the caller keeps the original text.
public sealed class LlmClient(HttpClient http, ILogger<LlmClient> logger)
{
    public async Task<string?> CompleteAsync(LlmConfig config, string system, string user, int maxTokens, CancellationToken cancel)
    {
        if (!LlmPolicy.MayUse(config))
        {
            logger.LogWarning("AI call refused: {Provider} is a cloud service and cloud use is off.", config.Provider);
            return null;
        }

        try
        {
            using var request = Build(config, system, user, maxTokens);
            using var response = await http.SendAsync(request, cancel);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("{Provider} answered {Status}.", config.Provider, (int)response.StatusCode);
                return null;
            }

            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancel));
            var reply = Read(config.Provider, doc.RootElement, out var cutOff);
            if (cutOff || string.IsNullOrWhiteSpace(reply)) return null; // half an answer is worse than none
            return reply.Trim();
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException
                                    or InvalidOperationException or UriFormatException or IndexOutOfRangeException)
        {
            // The type only: an exception message could carry part of the request.
            logger.LogWarning("{Provider} could not be used: {Error}.", config.Provider, e.GetType().Name);
            return null;
        }
    }

    private static HttpRequestMessage Build(LlmConfig c, string system, string user, int maxTokens)
    {
        var baseUrl = c.BaseUrl.TrimEnd('/');
        switch (c.Provider)
        {
            case LlmProviders.Ollama:
                return WithBearer(Post($"{baseUrl}/api/chat", new
                {
                    model = c.Model,
                    stream = false,
                    think = false,
                    keep_alive = "30m", // loading the model takes far longer than using it
                    options = new { temperature = 0.2, num_predict = maxTokens },
                    messages = new object[] { new { role = "system", content = system }, new { role = "user", content = user } },
                }), c.ApiKey); // the key is optional: only for an Ollama server behind a password proxy

            case LlmProviders.OpenRouter:
            case LlmProviders.OpenAi:
                return WithBearer(Post($"{baseUrl}/v1/chat/completions", new
                {
                    model = c.Model,
                    max_completion_tokens = maxTokens,
                    messages = new object[] { new { role = "system", content = system }, new { role = "user", content = user } },
                }), c.ApiKey);

            case LlmProviders.Ifm:
                return WithBearer(Post($"{baseUrl}/v1/chat/completions", new
                {
                    model = c.Model,
                    max_tokens = maxTokens,
                    messages = new object[] { new { role = "system", content = system }, new { role = "user", content = user } },
                }), c.ApiKey);

            case LlmProviders.Anthropic:
            {
                var r = Post($"{baseUrl}/v1/messages", new
                {
                    model = c.Model,
                    max_tokens = maxTokens,
                    system,
                    messages = new object[] { new { role = "user", content = user } },
                });
                r.Headers.Add("x-api-key", c.ApiKey);
                r.Headers.Add("anthropic-version", "2023-06-01");
                return r;
            }

            case LlmProviders.Gemini:
            {
                var r = Post($"{baseUrl}/v1beta/models/{Uri.EscapeDataString(c.Model)}:generateContent", new
                {
                    systemInstruction = new { parts = new[] { new { text = system } } },
                    contents = new[] { new { role = "user", parts = new[] { new { text = user } } } },
                    generationConfig = new { maxOutputTokens = maxTokens },
                });
                r.Headers.Add("x-goog-api-key", c.ApiKey);
                return r;
            }

            default:
                throw new InvalidOperationException("Unknown provider.");
        }
    }

    private static HttpRequestMessage Post(string url, object body) =>
        new(HttpMethod.Post, url) { Content = JsonContent.Create(body) };

    private static HttpRequestMessage WithBearer(HttpRequestMessage request, string key)
    {
        if (key.Length > 0) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        return request;
    }

    // Reads the answer text. cutOff is true when the model stopped because it ran out of room.
    private static string Read(string provider, JsonElement root, out bool cutOff)
    {
        cutOff = false;
        switch (provider)
        {
            case LlmProviders.Ollama:
                cutOff = root.TryGetProperty("done_reason", out var done) && done.GetString() == "length";
                return root.GetProperty("message").GetProperty("content").GetString() ?? "";

            case LlmProviders.OpenRouter:
            case LlmProviders.OpenAi:
            case LlmProviders.Ifm:
            {
                var choice = root.GetProperty("choices")[0];
                cutOff = choice.TryGetProperty("finish_reason", out var f) && f.GetString() == "length";
                return choice.GetProperty("message").GetProperty("content").GetString() ?? "";
            }

            case LlmProviders.Anthropic:
            {
                cutOff = root.TryGetProperty("stop_reason", out var s) && s.GetString() == "max_tokens";
                return string.Concat(root.GetProperty("content").EnumerateArray()
                    .Where(b => b.TryGetProperty("type", out var t) && t.GetString() == "text")
                    .Select(b => b.GetProperty("text").GetString()));
            }

            case LlmProviders.Gemini:
            {
                var candidate = root.GetProperty("candidates")[0];
                cutOff = candidate.TryGetProperty("finishReason", out var fr) && fr.GetString() == "MAX_TOKENS";
                return string.Concat(candidate.GetProperty("content").GetProperty("parts").EnumerateArray()
                    .Select(p => p.TryGetProperty("text", out var t) ? t.GetString() : ""));
            }

            default:
                throw new InvalidOperationException("Unknown provider.");
        }
    }
}

// Where the active model's settings come from. The database holds them; tests supply their own.
public interface ILlmConfigSource
{
    Task<LlmConfig> CurrentAsync(CancellationToken cancel);
}

// What is stored for the AI models page. The key is stored encrypted, never in clear.
public sealed record AiSettingsDoc(string Provider, bool AllowCloud, Dictionary<string, AiProviderSettings> Providers, DateTimeOffset UpdatedAt);

// KeySetAt and KeyLast4 record when the key was last set and its last four characters, so rotation can be tracked.
// The key itself is only ever stored encrypted.
public sealed record AiProviderSettings(string Model, string BaseUrl, string ApiKeyEnc, DateTimeOffset? KeySetAt = null, string KeyLast4 = "");

public sealed class DbLlmConfigSource(AppDbContext db, FieldCipher cipher, AppSettings settings) : ILlmConfigSource
{
    public const string Collection = "ai-settings";
    public const string Key = "active";

    public async Task<LlmConfig> CurrentAsync(CancellationToken cancel)
    {
        var (_, doc) = await DocumentStore.GetAsync<AiSettingsDoc>(db, Collection, Key);
        if (doc is null)
        {
            // Nothing saved yet: use the environment settings, as the app always did.
            return new LlmConfig(LlmProviders.Ollama, false, settings.OllamaModel, settings.OllamaUrl, "");
        }

        var info = LlmProviders.Find(doc.Provider) ?? LlmProviders.All[0];
        var saved = doc.Providers.GetValueOrDefault(info.Key);
        var baseUrl = string.IsNullOrWhiteSpace(saved?.BaseUrl) ? info.DefaultBaseUrl : saved!.BaseUrl;
        var model = string.IsNullOrWhiteSpace(saved?.Model) ? info.DefaultModel : saved!.Model;
        return new LlmConfig(info.Key, doc.AllowCloud, model, baseUrl, cipher.Decrypt(saved?.ApiKeyEnc));
    }
}

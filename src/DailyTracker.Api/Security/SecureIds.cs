using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;

namespace DailyTracker.Api.Security;

// Every record ID leaves the server as an opaque token, and comes back as a token.
// A token is one 16-byte block of the GUID encrypted with AES-256 under the ID key (DT_ID_KEY).
// Without that key, a token reveals nothing about the record and cannot be guessed or enumerated.
// The ID key is separate from the data key, so rotating the data key never changes an ID.
public sealed class SecureIds
{
    private static readonly Regex RawGuid = new(
        "^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$", RegexOptions.Compiled);
    private static readonly Regex TokenShape = new("^[A-Za-z0-9_-]{22}$", RegexOptions.Compiled);

    private readonly byte[] _key;

    public SecureIds(string base64IdKey)
    {
        _key = Convert.FromBase64String(base64IdKey);
        if (_key.Length != 32) throw new InvalidOperationException("DT_ID_KEY must be a base64-encoded 32-byte key.");
    }

    // The ID key that matches the IDs issued before DT_ID_KEY existed: derived from the data key that was in use then.
    public static string IdKeyFromDataKey(string base64DataKey)
    {
        var raw = Convert.FromBase64String(base64DataKey);
        return Convert.ToBase64String(HMACSHA256.HashData(raw, Encoding.UTF8.GetBytes("dt-id-token-v1")));
    }

    public string Encode(Guid id)
    {
        using var aes = Aes.Create();
        aes.Key = _key;
        var block = aes.EncryptEcb(id.ToByteArray(), PaddingMode.None);
        return Base64Url(block);
    }

    // Returns null for anything that is not a valid token. Raw GUIDs are deliberately not accepted.
    public Guid? Decode(string token)
    {
        if (!TokenShape.IsMatch(token)) return null;
        try
        {
            var block = Convert.FromBase64String(token.Replace('-', '+').Replace('_', '/') + "==");
            using var aes = Aes.Create();
            aes.Key = _key;
            return new Guid(aes.DecryptEcb(block, PaddingMode.None));
        }
        catch (FormatException)
        {
            return null;
        }
    }

    public static bool LooksLikeRawGuid(string value) => RawGuid.IsMatch(value);

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}

// Converts every Guid in JSON bodies and responses to and from tokens.
public sealed class SecureGuidJsonConverter(SecureIds ids) : JsonConverter<Guid>
{
    public override Guid Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var text = reader.GetString() ?? "";
        return ids.Decode(text) ?? throw new JsonException("Invalid identifier.");
    }

    public override void Write(Utf8JsonWriter writer, Guid value, JsonSerializerOptions options) =>
        writer.WriteStringValue(ids.Encode(value));
}

// Turns tokens in /api paths and query strings into real IDs before routing, and refuses raw GUIDs.
// Endpoints keep working with plain IDs internally; only what crosses the wire is encrypted.
public sealed class SecureIdMiddleware(RequestDelegate next, SecureIds ids)
{
    public async Task InvokeAsync(HttpContext ctx)
    {
        var path = ctx.Request.Path.Value ?? "";
        if (path.StartsWith("/api/", StringComparison.Ordinal))
        {
            var segments = path.Split('/');
            for (var i = 0; i < segments.Length; i++)
            {
                if (SecureIds.LooksLikeRawGuid(segments[i]))
                {
                    ctx.Response.StatusCode = StatusCodes.Status404NotFound;
                    return;
                }
                if (segments[i].Length == 22 && ids.Decode(segments[i]) is { } id)
                    segments[i] = id.ToString();
            }
            ctx.Request.Path = string.Join('/', segments);

            if (ctx.Request.QueryString.HasValue)
            {
                var pairs = ctx.Request.Query.ToDictionary(kv => kv.Key, kv => kv.Value.ToString());
                var rewritten = new Dictionary<string, string>();
                foreach (var (key, value) in pairs)
                {
                    // A list is comma-separated (for example stage=a,b). Each part is checked and decoded on its own.
                    var parts = new List<string>();
                    foreach (var part in value.Split(','))
                    {
                        if (SecureIds.LooksLikeRawGuid(part))
                        {
                            ctx.Response.StatusCode = StatusCodes.Status404NotFound;
                            return;
                        }
                        parts.Add(part.Length == 22 && ids.Decode(part) is { } q ? q.ToString() : part);
                    }
                    rewritten[key] = string.Join(',', parts);
                }
                ctx.Request.QueryString = QueryString.Create(rewritten.Select(kv => new KeyValuePair<string, string?>(kv.Key, kv.Value)));
            }
        }
        await next(ctx);
    }
}

using System.Text.Json;

namespace DailyTracker.Api.Security;

// Checks every piece of text that arrives at /api before an endpoint sees it.
// Every string value in a JSON body and every query value is checked, so a field added later is covered by default.
//  - Control characters are refused, except tab and line breaks (which text areas need).
//  - Each string is capped at MaxStringLength characters, and a body at MaxBodyBytes.
// Output is HTML-encoded in the browser as well, and the Content-Security-Policy blocks inline script.
// This guard stops bad input at the door; it does not replace encoding on the way out.
public sealed class InputGuardMiddleware(RequestDelegate next)
{
    public const int MaxStringLength = 20000;
    public const int MaxBodyBytes = 2 * 1024 * 1024;

    public async Task InvokeAsync(HttpContext ctx)
    {
        if (!ctx.Request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase))
        {
            await next(ctx);
            return;
        }

        if (ctx.Request.QueryString.HasValue)
        {
            foreach (var kv in ctx.Request.Query)
                if (!TextOk(kv.Key) || kv.Value.Any(v => !TextOk(v ?? "")))
                {
                    await Refuse(ctx, StatusCodes.Status400BadRequest, "The link contains characters that are not allowed.");
                    return;
                }
        }

        var isJson = ctx.Request.ContentType?.StartsWith("application/json", StringComparison.OrdinalIgnoreCase) == true;
        if (isJson)
        {
            var body = await ReadBounded(ctx.Request.Body);
            if (body is null)
            {
                await Refuse(ctx, StatusCodes.Status413PayloadTooLarge, "The request is too large.");
                return;
            }
            if (body.Length > 0)
            {
                JsonDocument? doc;
                try { doc = JsonDocument.Parse(body); }
                catch (JsonException) { doc = null; } // the endpoint reports malformed JSON itself
                if (doc is not null)
                {
                    using (doc)
                    {
                        if (!Clean(doc.RootElement))
                        {
                            await Refuse(ctx, StatusCodes.Status400BadRequest, "Some text contains characters that are not allowed, or is too long.");
                            return;
                        }
                    }
                }
            }
            ctx.Request.Body = new MemoryStream(body);
        }

        await next(ctx);
    }

    // True when every string in the JSON value is acceptable. Property names are checked too.
    public static bool Clean(JsonElement e) => e.ValueKind switch
    {
        JsonValueKind.String => TextOk(e.GetString() ?? ""),
        JsonValueKind.Object => e.EnumerateObject().All(p => TextOk(p.Name) && Clean(p.Value)),
        JsonValueKind.Array => e.EnumerateArray().All(Clean),
        _ => true,
    };

    public static bool TextOk(string s)
    {
        if (s.Length > MaxStringLength) return false;
        foreach (var c in s)
            if (char.IsControl(c) && c is not ('\t' or '\r' or '\n')) return false;
        return true;
    }

    // Reads the body up to the limit. Returns null when it is larger, so nothing huge is held in memory.
    private static async Task<byte[]?> ReadBounded(Stream body)
    {
        using var ms = new MemoryStream();
        var buffer = new byte[16 * 1024];
        int read;
        while ((read = await body.ReadAsync(buffer)) > 0)
        {
            if (ms.Length + read > MaxBodyBytes) return null;
            ms.Write(buffer, 0, read);
        }
        return ms.ToArray();
    }

    private static async Task Refuse(HttpContext ctx, int status, string message)
    {
        ctx.Response.StatusCode = status;
        await ctx.Response.WriteAsJsonAsync(new { error = message });
    }
}

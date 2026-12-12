using DailyTracker.Api.Data;
using DailyTracker.Api.Services;

namespace DailyTracker.Api.Endpoints;

public static class Limits
{
    public const int MaxText = Common.MaxText;
}

// Polishes text with the local model. Nothing is saved: the person reviews the result in the box before saving.
public static class TextEndpoints
{
    public sealed record PolishRequest(string? Text, string? Field);

    public static void MapTextEndpoints(this WebApplication app)
    {
        app.MapPost("/api/text/polish", Polish).RequireAuthorization().RequireRateLimiting("polish");
    }

    private static async Task<IResult> Polish(PolishRequest req, HttpContext ctx, AppDbContext db, TextPolisher polisher)
    {
        var (me, deny) = await Common.Require(ctx, db, null);
        if (deny is not null) return deny;

        var text = (req.Text ?? "").Trim();
        if (text.Length == 0) return Results.BadRequest(new { error = "Write something first." });
        if (text.Length > Common.MaxText) return Results.BadRequest(new { error = $"Text can be up to {Common.MaxText} characters." });

        // Every use is recorded (who, which field, how long), never the text itself. Client text can leave the machine
        // only when the administrator has allowed a cloud model, so each use must be traceable.
        Common.Audit(db, ctx, me!.Id, "text.polished", "text", req.Field ?? "", $"{text.Length} characters");
        await db.SaveChangesAsync();
        var polished = await polisher.PolishAsync(text, req.Field, ctx.RequestAborted);
        return polished is null
            ? Results.Json(new { error = "The writing assistant is not available." }, statusCode: StatusCodes.Status503ServiceUnavailable)
            : Results.Ok(new { text = polished });
    }
}

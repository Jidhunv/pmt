using DailyTracker.Api.Config;
using DailyTracker.Api.Data;
using DailyTracker.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace DailyTracker.Api.Endpoints;

// Daily operations and security checks, answered by the product and delivery head for the previous working day.
public static class OpsEndpoints
{
    public sealed record AnswerBody(string Answer, string? Notes);

    public static void MapOpsEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api/ops").RequireAuthorization();

        api.MapGet("/checks", Checks);                // reports.management
        api.MapPut("/checks/{key}", Answer);          // ops.answer
    }

    // The checks for one day. Defaults to the previous working day, which is what the questions ask about.
    private static async Task<IResult> Checks(string? date, HttpContext ctx, AppDbContext db, AttendanceRules rules)
    {
        var (_, deny) = await Common.Require(ctx, db, Perm.ReportManagement);
        if (deny is not null) return deny;

        var day = Common.ParseDate(date, Insights.PreviousWorkingDay(Common.Today(rules)));
        var answers = await db.OpsChecks.Where(c => c.Date == day).ToListAsync();
        var people = await db.Users.ToDictionaryAsync(u => u.Id, u => u.Name);

        var rows = OpsChecks.All.Select(item =>
        {
            var a = answers.FirstOrDefault(x => x.Key == item.Key);
            var status = a is null ? "not-answered"
                : a.Answer == OpsAnswers.Unknown ? "unknown"
                : a.Answer == item.Attention ? "attention"
                : "ok";
            return new
            {
                item.Key, item.Section, item.Text, item.Attention,
                answer = a?.Answer ?? "",
                notes = a?.Notes ?? "",
                answeredBy = a is null ? "" : people.GetValueOrDefault(a.AnsweredBy, "Former member"),
                answeredAt = a?.AnsweredAt,
                status,
            };
        }).ToList();

        return Results.Ok(new
        {
            date = day,
            rows,
            attention = rows.Count(r => r.status == "attention"),
            notAnswered = rows.Count(r => r.status == "not-answered"),
        });
    }

    private static async Task<IResult> Answer(string key, string? date, AnswerBody body, HttpContext ctx, AppDbContext db, AttendanceRules rules)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.AnswerOps);
        if (deny is not null) return deny;

        if (OpsChecks.Find(key) is null) return Results.NotFound(new { error = "Unknown check." });
        if (!OpsAnswers.All.Contains(body.Answer)) return Results.BadRequest(new { error = "Answer must be yes, no or unknown." });
        var notes = (body.Notes ?? "").Trim();
        if (notes.Length > 2000) return Results.BadRequest(new { error = "Notes must be 2000 characters or fewer." });

        var day = Common.ParseDate(date, Insights.PreviousWorkingDay(Common.Today(rules)));
        var row = await db.OpsChecks.FirstOrDefaultAsync(c => c.Date == day && c.Key == key);
        if (row is null)
        {
            row = new OpsCheck { Date = day, Key = key };
            db.OpsChecks.Add(row);
        }
        row.Answer = body.Answer;
        row.Notes = notes;
        row.AnsweredBy = me!.Id;
        row.AnsweredAt = DateTimeOffset.UtcNow;

        Common.Audit(db, ctx, me.Id, "ops.check", "ops-check", $"{day:yyyy-MM-dd}:{key}", body.Answer);
        await db.SaveChangesAsync();
        return Results.Ok(new { key, answer = row.Answer, notes = row.Notes });
    }
}

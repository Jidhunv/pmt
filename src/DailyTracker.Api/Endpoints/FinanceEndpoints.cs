using DailyTracker.Api.Config;
using DailyTracker.Api.Data;
using Microsoft.EntityFrameworkCore;

// Payment schedules for finance: what each client owes on each project, when, and whether it has been paid.
// Visible to people with the costs and suppliers permission only.
namespace DailyTracker.Api.Endpoints;

public static class FinanceEndpoints
{
    public sealed record PaymentRequest(string? Title, decimal? Amount, string? Currency, string? DueDate, Guid? ClientId, string? Notes);
    public sealed record PaidRequest(string? PaidOn);

    public static void MapFinanceEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api").RequireAuthorization();

        api.MapGet("/projects/{id:guid}/payments", ListPayments);
        api.MapPost("/projects/{id:guid}/payments", AddPayment);
        api.MapPost("/payments/{id:guid}/paid", MarkPaid);
        api.MapDelete("/payments/{id:guid}", DeletePayment);
        api.MapGet("/payments/summary", Summary);
    }

    private static string Status(DateOnly due, DateOnly? paid, DateOnly today) =>
        paid is not null ? "paid" : due < today ? "overdue" : "due";

    private static async Task<IResult> ListPayments(Guid id, HttpContext ctx, AppDbContext db, AttendanceRules rules)
    {
        var (_, deny) = await Common.Require(ctx, db, Perm.ManageCosts);
        if (deny is not null) return deny;
        var today = Common.Today(rules);
        var rows = await db.Payments.Where(p => p.ProjectId == id).OrderBy(p => p.DueDate).ToListAsync();
        var clients = await db.Clients.ToDictionaryAsync(c => c.Id, c => c.Name);
        return Results.Ok(new
        {
            payments = rows.Select(p => new
            {
                p.Id, p.Title, p.Amount, p.Currency,
                dueDate = p.DueDate.ToString("yyyy-MM-dd"),
                paidOn = p.PaidOn?.ToString("yyyy-MM-dd"),
                status = Status(p.DueDate, p.PaidOn, today),
                p.Notes,
                client = p.ClientId is { } c ? clients.GetValueOrDefault(c, "") : "",
                clientId = p.ClientId,
            }),
            totals = rows.GroupBy(p => p.Currency).Select(g => new
            {
                currency = g.Key,
                scheduled = g.Sum(p => p.Amount),
                paid = g.Where(p => p.PaidOn is not null).Sum(p => p.Amount),
                overdue = g.Where(p => p.PaidOn is null && p.DueDate < today).Sum(p => p.Amount),
            }),
        });
    }

    private static async Task<IResult> AddPayment(Guid id, PaymentRequest req, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.ManageCosts);
        if (deny is not null) return deny;
        if (!await db.Projects.AnyAsync(p => p.Id == id)) return Results.NotFound();
        var title = (req.Title ?? "").Trim();
        if (title.Length is 0 or > 200) return Results.BadRequest(new { error = "Give the payment a name, for example Advance." });
        if (req.Amount is not { } amount || amount <= 0 || amount > 1_000_000_000m) return Results.BadRequest(new { error = "The amount must be more than zero." });
        var currency = string.IsNullOrWhiteSpace(req.Currency) ? "INR" : req.Currency!.Trim().ToUpperInvariant();
        if (currency.Length != 3 || !currency.All(char.IsLetter)) return Results.BadRequest(new { error = "Currency must be a three-letter code." });
        if (!DateOnly.TryParseExact(req.DueDate, "yyyy-MM-dd", out var due)) return Results.BadRequest(new { error = "Choose the due date." });
        if (req.ClientId is { } client && !await db.Clients.AnyAsync(c => c.Id == client)) return Results.BadRequest(new { error = "That client does not exist." });
        var notes = (req.Notes ?? "").Trim();
        if (notes.Length > Common.MaxText) return Results.BadRequest(new { error = "The notes are too long." });

        var payment = new PaymentSchedule
        {
            Id = Guid.NewGuid(), ProjectId = id, ClientId = req.ClientId, Title = title, Amount = decimal.Round(amount, 2),
            Currency = currency, DueDate = due, Notes = notes, CreatedAt = DateTimeOffset.UtcNow,
        };
        db.Payments.Add(payment);
        Common.Audit(db, ctx, me!.Id, "payment.scheduled", "project", id.ToString(), $"{title} {payment.Amount} {currency}");
        await db.SaveChangesAsync();
        return Results.Created((string?)null, new { payment.Id });
    }

    private static async Task<IResult> MarkPaid(Guid id, PaidRequest req, HttpContext ctx, AppDbContext db, AttendanceRules rules)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.ManageCosts);
        if (deny is not null) return deny;
        var payment = await db.Payments.FirstOrDefaultAsync(p => p.Id == id);
        if (payment is null) return Results.NotFound();
        var paidOn = Common.ParseDate(req.PaidOn, Common.Today(rules));
        if (paidOn > Common.Today(rules)) return Results.BadRequest(new { error = "The payment date cannot be in the future." });
        payment.PaidOn = paidOn;
        Common.Audit(db, ctx, me!.Id, "payment.paid", "project", payment.ProjectId.ToString(), $"{payment.Title} on {paidOn:yyyy-MM-dd}");
        await db.SaveChangesAsync();
        return Results.Ok(new { ok = true });
    }

    private static async Task<IResult> DeletePayment(Guid id, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.ManageCosts);
        if (deny is not null) return deny;
        var payment = await db.Payments.FirstOrDefaultAsync(p => p.Id == id);
        if (payment is null) return Results.NotFound();
        db.Payments.Remove(payment);
        Common.Audit(db, ctx, me!.Id, "payment.deleted", "project", payment.ProjectId.ToString(), payment.Title);
        await db.SaveChangesAsync();
        return Results.Ok(new { ok = true });
    }

    // What finance needs at a glance: overdue, due in the next 30 days, and paid, per currency.
    private static async Task<IResult> Summary(HttpContext ctx, AppDbContext db, AttendanceRules rules)
    {
        var (_, deny) = await Common.Require(ctx, db, Perm.ManageCosts);
        if (deny is not null) return deny;
        var today = Common.Today(rules);
        var horizon = today.AddDays(30);
        var all = await db.Payments.ToListAsync();
        var projects = await db.Projects.ToDictionaryAsync(p => p.Id, p => p.Name);
        var open = all.Where(p => p.PaidOn is null).ToList();
        return Results.Ok(new
        {
            today = today.ToString("yyyy-MM-dd"),
            currencies = all.Select(p => p.Currency).Distinct().Select(cur => new
            {
                currency = cur,
                overdue = open.Where(p => p.Currency == cur && p.DueDate < today).Sum(p => p.Amount),
                dueNext30Days = open.Where(p => p.Currency == cur && p.DueDate >= today && p.DueDate <= horizon).Sum(p => p.Amount),
                paid = all.Where(p => p.Currency == cur && p.PaidOn is not null).Sum(p => p.Amount),
            }),
            upcoming = open.Where(p => p.DueDate <= horizon).OrderBy(p => p.DueDate).Select(p => new
            {
                p.Id, p.Title, p.Amount, p.Currency,
                dueDate = p.DueDate.ToString("yyyy-MM-dd"),
                status = Status(p.DueDate, p.PaidOn, today),
                project = projects.GetValueOrDefault(p.ProjectId, ""),
                projectId = p.ProjectId,
            }),
        });
    }
}

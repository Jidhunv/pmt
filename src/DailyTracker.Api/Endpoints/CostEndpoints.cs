using DailyTracker.Api.Config;
using DailyTracker.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace DailyTracker.Api.Endpoints;

// Project costs and the suppliers they are paid to. Both are custom: any category and any supplier can be added.
public static class CostEndpoints
{
    public sealed record CostRequest(Guid? SupplierId, string? SupplierName, string? Category, string? Description,
        decimal? Amount, string? Currency, string? IncurredOn);

    public sealed record SupplierRequest(string? Name, string? Contact);

    public static void MapCostEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api").RequireAuthorization();

        api.MapGet("/suppliers", ListSuppliers);
        api.MapPost("/suppliers", CreateSupplier);
        api.MapGet("/projects/{projectId:guid}/costs", ListCosts);
        api.MapPost("/projects/{projectId:guid}/costs", AddCost);
        api.MapDelete("/costs/{id:guid}", DeleteCost);
    }

    private static async Task<IResult> ListSuppliers(HttpContext ctx, AppDbContext db)
    {
        var (_, deny) = await Common.Require(ctx, db, Perm.ManageCosts);
        if (deny is not null) return deny;
        var suppliers = await db.Suppliers.OrderBy(s => s.Name).Select(s => new { s.Id, s.Name }).ToListAsync();
        return Results.Ok(new { suppliers });
    }

    // Adds a supplier by name. If the name already exists, the existing supplier is returned, not duplicated.
    private static async Task<IResult> CreateSupplier(SupplierRequest req, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.ManageCosts);
        if (deny is not null) return deny;

        var name = (req.Name ?? "").Trim();
        if (name.Length is 0 or > 160) return Results.BadRequest(new { error = "Supplier name is required (up to 160 characters)." });
        var contact = (req.Contact ?? "").Trim();
        if (contact.Length > 500) return Results.BadRequest(new { error = "Contact details are too long (max 500)." });

        var existing = await db.Suppliers.FirstOrDefaultAsync(s => s.Name.ToLower() == name.ToLower());
        if (existing is not null) return Results.Ok(new { existing.Id, existing.Name });

        var supplier = new Supplier { Id = Guid.NewGuid(), Name = name, Contact = contact, CreatedAt = DateTimeOffset.UtcNow };
        db.Suppliers.Add(supplier);
        Common.Audit(db, ctx, me!.Id, "supplier.created", "supplier", supplier.Id.ToString(), name);
        await db.SaveChangesAsync();
        return Results.Created((string?)null, new { supplier.Id, supplier.Name });
    }

    // All costs for a project, with totals by category and currency, and the categories already in use across projects.
    private static async Task<IResult> ListCosts(Guid projectId, HttpContext ctx, AppDbContext db)
    {
        var (_, deny) = await Common.Require(ctx, db, Perm.ManageCosts);
        if (deny is not null) return deny;
        if (!await db.Projects.AnyAsync(p => p.Id == projectId)) return Results.NotFound();

        var costs = await db.Costs.Where(c => c.ProjectId == projectId).OrderByDescending(c => c.IncurredOn).ToListAsync();
        var suppliers = await db.Suppliers.ToDictionaryAsync(s => s.Id, s => s.Name);
        var categories = await db.Costs.Select(c => c.Category).Distinct().OrderBy(c => c).ToListAsync();

        return Results.Ok(new
        {
            costs = costs.Select(c => new
            {
                c.Id, c.Category, c.Description, c.Amount, c.Currency, incurredOn = c.IncurredOn.ToString("yyyy-MM-dd"),
                supplierId = c.SupplierId,
                supplier = c.SupplierId is { } s ? suppliers.GetValueOrDefault(s, "") : "",
            }),
            totals = costs.GroupBy(c => c.Currency).Select(g => new { currency = g.Key, amount = g.Sum(c => c.Amount) }),
            byCategory = costs.GroupBy(c => new { c.Category, c.Currency })
                .Select(g => new { category = g.Key.Category, currency = g.Key.Currency, amount = g.Sum(c => c.Amount) })
                .OrderByDescending(x => x.amount),
            categories,
        });
    }

    // Records a cost. Either pick an existing supplier, or type a new name and it is added to the supplier list.
    private static async Task<IResult> AddCost(Guid projectId, CostRequest req, HttpContext ctx, AppDbContext db, AttendanceRules rules)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.ManageCosts);
        if (deny is not null) return deny;
        if (!await db.Projects.AnyAsync(p => p.Id == projectId)) return Results.NotFound();

        var category = (req.Category ?? "").Trim();
        if (category.Length is 0 or > 80) return Results.BadRequest(new { error = "Give the cost a category (up to 80 characters), for example Travel or Software." });
        var amount = req.Amount ?? 0;
        if (amount <= 0 || amount > 1_000_000_000m) return Results.BadRequest(new { error = "The amount must be more than zero." });
        var description = (req.Description ?? "").Trim();
        if (description.Length > Common.MaxText) return Results.BadRequest(new { error = "The description is too long." });
        var currency = string.IsNullOrWhiteSpace(req.Currency) ? "INR" : req.Currency!.Trim().ToUpperInvariant();
        if (currency.Length != 3 || !currency.All(char.IsLetter)) return Results.BadRequest(new { error = "Currency must be a three-letter code, such as INR or USD." });
        if (!Common.TryParseOptionalDate(req.IncurredOn, out var incurred))
            return Results.BadRequest(new { error = "The date must be yyyy-MM-dd." });

        Guid? supplierId = null;
        if (req.SupplierId is { } chosen)
        {
            if (!await db.Suppliers.AnyAsync(s => s.Id == chosen)) return Results.BadRequest(new { error = "That supplier does not exist." });
            supplierId = chosen;
        }
        else if (!string.IsNullOrWhiteSpace(req.SupplierName))
        {
            var name = req.SupplierName!.Trim();
            if (name.Length > 160) return Results.BadRequest(new { error = "Supplier name is too long (max 160)." });
            var supplier = await db.Suppliers.FirstOrDefaultAsync(s => s.Name.ToLower() == name.ToLower());
            if (supplier is null)
            {
                supplier = new Supplier { Id = Guid.NewGuid(), Name = name, CreatedAt = DateTimeOffset.UtcNow };
                db.Suppliers.Add(supplier);
            }
            supplierId = supplier.Id;
        }

        var cost = new ProjectCost
        {
            Id = Guid.NewGuid(),
            ProjectId = projectId,
            SupplierId = supplierId,
            Category = category,
            Description = description,
            Amount = decimal.Round(amount, 2),
            Currency = currency,
            IncurredOn = incurred ?? Common.Today(rules),
            RecordedBy = me!.Id,
            RecordedAt = DateTimeOffset.UtcNow,
        };
        db.Costs.Add(cost);
        Common.Audit(db, ctx, me.Id, "cost.added", "project", projectId.ToString(), $"{category} {cost.Amount} {currency}");
        await db.SaveChangesAsync();
        return Results.Created((string?)null, new { cost.Id });
    }

    private static async Task<IResult> DeleteCost(Guid id, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.ManageCosts);
        if (deny is not null) return deny;
        var cost = await db.Costs.FirstOrDefaultAsync(c => c.Id == id);
        if (cost is null) return Results.NotFound();
        db.Costs.Remove(cost);
        Common.Audit(db, ctx, me!.Id, "cost.deleted", "project", cost.ProjectId.ToString(), $"{cost.Category} {cost.Amount} {cost.Currency}");
        await db.SaveChangesAsync();
        return Results.Ok(new { ok = true });
    }
}

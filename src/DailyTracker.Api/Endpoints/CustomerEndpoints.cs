using DailyTracker.Api.Config;
using DailyTracker.Api.Data;
using DailyTracker.Api.Security;
using Microsoft.EntityFrameworkCore;

namespace DailyTracker.Api.Endpoints;

// Who in the customer side is responsible for what, who keeps in touch with them, and how it is going.
public static class CustomerEndpoints
{
    public sealed record CustomerLinkRequest(string? Responsibility, Guid? ContactOwnerId);
    public sealed record ContactRequest(Guid? ProjectId, Guid? CustomerId, string? Channel, string? At, string? Summary);
    public sealed record EscalationRequest(Guid? ProjectId, Guid? CustomerId, Guid? ItemId, int? Level, string? Reason, Guid? OwnerId);
    public sealed record ResolveRequest(string? Resolution);

    private static readonly string[] Channels = ["call", "email", "meeting", "visit", "portal"];

    public static void MapCustomerEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api").RequireAuthorization();

        api.MapGet("/customers", ListCustomers);
        api.MapPost("/customers", CreateCustomer);
        api.MapPatch("/projects/{projectId:guid}/customers/{userId:guid}", UpdateLink);
        api.MapGet("/contacts", ListContacts);
        api.MapPost("/contacts", LogContact);
        api.MapGet("/escalations", ListEscalations);
        api.MapPost("/escalations", Raise);
        api.MapPost("/escalations/{id:guid}/resolve", Resolve);
    }

    private static async Task<IResult> ListCustomers(HttpContext ctx, AppDbContext db)
    {
        var (_, deny) = await Common.Require(ctx, db, Perm.ViewTeam);
        if (deny is not null) return deny;

        var links = await db.ProjectCustomers.ToListAsync();
        var people = await db.Users.ToDictionaryAsync(u => u.Id, u => u.Name);
        var projects = await db.Projects.ToDictionaryAsync(p => p.Id, p => p.Name);
        return Results.Ok(new
        {
            customers = links.GroupBy(l => l.UserId).Select(g => new
            {
                customerId = g.Key,
                name = people.GetValueOrDefault(g.Key, "Former client"),
                projects = g.Select(l => new
                {
                    projectId = l.ProjectId,
                    project = projects.GetValueOrDefault(l.ProjectId, ""),
                    l.Responsibility,
                    contactOwnerId = l.ContactOwnerId,
                    contactOwner = l.ContactOwnerId is { } o ? people.GetValueOrDefault(o, "") : "",
                }),
            }).OrderBy(c => c.name),
        });
    }

    public sealed record NewCustomerRequest(string? Name, string? Username, string? Password, Guid? ProjectId,
        string? Responsibility, Guid? ContactOwnerId);

    // Creates the customer's login and links them to a project in one step.
    private static async Task<IResult> CreateCustomer(NewCustomerRequest req, HttpContext ctx, AppDbContext db, PasswordService passwords)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.ManageProjects);
        if (deny is not null) return deny;

        var name = (req.Name ?? "").Trim();
        if (name.Length is 0 or > 120) return Results.BadRequest(new { error = "Client name is required (up to 120 characters)." });
        var username = (req.Username ?? "").Trim().ToLowerInvariant();
        if (!System.Text.RegularExpressions.Regex.IsMatch(username, "^[a-z0-9._-]{3,64}$"))
            return Results.BadRequest(new { error = "Username must be 3-64 characters: letters, digits, dot, dash or underscore." });
        if (await db.Users.AnyAsync(u => u.Username == username)) return Results.Conflict(new { error = "That username already exists." });
        if (req.ProjectId is not { } projectId || !await db.Projects.AnyAsync(p => p.Id == projectId))
            return Results.BadRequest(new { error = "Choose the project this client belongs to." });
        var responsibility = (req.Responsibility ?? "").Trim();
        if (responsibility.Length > 500) return Results.BadRequest(new { error = "Responsibility is too long (max 500)." });
        if (req.ContactOwnerId is { } owner && !await db.Users.AnyAsync(u => u.Id == owner && u.IsActive && u.Role != BuiltInRoles.Customer))
            return Results.BadRequest(new { error = "The contact owner must be an active team member." });

        var customer = new AppUser
        {
            Id = Guid.NewGuid(), Name = name, Username = username, Role = BuiltInRoles.Customer, CreatedAt = DateTimeOffset.UtcNow,
        };
        var error = DailyTracker.Api.Security.PasswordPolicy.Validate(req.Password, username);
        if (error is not null) return Results.BadRequest(new { error });
        customer.PasswordHash = passwords.Hash(customer, req.Password!);
        customer.SecurityStamp = Guid.NewGuid();
        db.Users.Add(customer);
        db.ProjectCustomers.Add(new ProjectCustomer
        {
            ProjectId = projectId, UserId = customer.Id, Responsibility = responsibility, ContactOwnerId = req.ContactOwnerId,
        });
        Common.Audit(db, ctx, me!.Id, "customer.created", "user", customer.Id.ToString(), $"linked to project {projectId}");
        await db.SaveChangesAsync();
        return Results.Created((string?)null, Dto.User(customer));
    }

    // Set what this customer is responsible for on the project, and which team member keeps in touch with them.
    private static async Task<IResult> UpdateLink(Guid projectId, Guid userId, CustomerLinkRequest req, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.ManageProjects);
        if (deny is not null) return deny;

        var link = await db.ProjectCustomers.FirstOrDefaultAsync(l => l.ProjectId == projectId && l.UserId == userId);
        if (link is null) return Results.NotFound();

        if (req.ContactOwnerId is { } owner)
        {
            if (!await db.Users.AnyAsync(u => u.Id == owner && u.IsActive && u.Role != BuiltInRoles.Customer))
                return Results.BadRequest(new { error = "The contact owner must be an active team member." });
            link.ContactOwnerId = owner;
        }
        if (req.Responsibility is not null)
        {
            var text = req.Responsibility.Trim();
            if (text.Length > 500) return Results.BadRequest(new { error = "Responsibility is too long (max 500)." });
            link.Responsibility = text;
        }

        Common.Audit(db, ctx, me!.Id, "customer.responsibility", "project", projectId.ToString(), userId.ToString());
        await db.SaveChangesAsync();
        return Results.Ok(new { ok = true });
    }

    private static async Task<IResult> ListContacts(Guid? projectId, Guid? customerId, HttpContext ctx, AppDbContext db)
    {
        var (_, deny) = await Common.Require(ctx, db, Perm.ViewTeam);
        if (deny is not null) return deny;

        var q = db.CustomerContacts.AsQueryable();
        if (projectId is { } p) q = q.Where(c => c.ProjectId == p);
        if (customerId is { } c) q = q.Where(x => x.CustomerId == c);
        var contacts = await q.OrderByDescending(x => x.At).Take(300).ToListAsync();
        var people = await db.Users.ToDictionaryAsync(u => u.Id, u => u.Name);
        return Results.Ok(new
        {
            contacts = contacts.Select(x => new
            {
                x.Id, x.ProjectId, x.CustomerId, x.StaffId, x.At, x.Channel, x.Summary,
                staff = people.GetValueOrDefault(x.StaffId, "Former member"),
                customer = people.GetValueOrDefault(x.CustomerId, "Former client"),
            }),
        });
    }

    // Logs a conversation with a customer: who, when, how, and what was said.
    private static async Task<IResult> LogContact(ContactRequest req, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.EditWork);
        if (deny is not null) return deny;

        if (req.ProjectId is not { } projectId || req.CustomerId is not { } customerId
            || !await db.ProjectCustomers.AnyAsync(l => l.ProjectId == projectId && l.UserId == customerId))
            return Results.BadRequest(new { error = "Choose a project and a client on that project." });

        var channel = Channels.Contains(req.Channel) ? req.Channel! : "call";
        var summary = (req.Summary ?? "").Trim();
        if (summary.Length is 0 or > Common.MaxText) return Results.BadRequest(new { error = "Write a short summary of the contact." });

        var at = DateTimeOffset.UtcNow;
        if (!string.IsNullOrWhiteSpace(req.At))
        {
            if (!DateTimeOffset.TryParse(req.At, System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.AssumeLocal, out at))
                return Results.BadRequest(new { error = "The time is not valid." });
            at = at.ToUniversalTime();
            if (at > DateTimeOffset.UtcNow) return Results.BadRequest(new { error = "A contact cannot be in the future." });
        }

        var contact = new CustomerContact
        {
            Id = Guid.NewGuid(), ProjectId = projectId, CustomerId = customerId, StaffId = me!.Id,
            At = at, Channel = channel, Summary = summary,
        };
        db.CustomerContacts.Add(contact);
        Common.Audit(db, ctx, me.Id, "customer.contact", "project", projectId.ToString(), $"{channel} with {customerId}");
        await db.SaveChangesAsync();
        return Results.Created((string?)null, new { contact.Id });
    }

    private static async Task<IResult> ListEscalations(Guid? projectId, HttpContext ctx, AppDbContext db)
    {
        var (_, deny) = await Common.Require(ctx, db, Perm.ViewTeam);
        if (deny is not null) return deny;

        var q = db.Escalations.AsQueryable();
        if (projectId is { } p) q = q.Where(e => e.ProjectId == p);
        var list = await q.OrderByDescending(e => e.RaisedAt).Take(300).ToListAsync();
        var people = await db.Users.ToDictionaryAsync(u => u.Id, u => u.Name);
        return Results.Ok(new
        {
            escalations = list.Select(e => new
            {
                e.Id, e.ProjectId, e.CustomerId, e.ItemId, e.Level, e.Reason, e.RaisedAt, e.ResolvedAt, e.Resolution,
                raisedBy = people.GetValueOrDefault(e.RaisedBy, "Former member"),
                owner = e.OwnerId is { } o ? people.GetValueOrDefault(o, "") : "",
                open = e.ResolvedAt is null,
            }),
        });
    }

    // Escalation levels: 1 team lead, 2 manager, 3 executive. Raising one records the time it started.
    private static async Task<IResult> Raise(EscalationRequest req, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.EditWork);
        if (deny is not null) return deny;

        if (req.ProjectId is not { } projectId || !await db.Projects.AnyAsync(p => p.Id == projectId))
            return Results.BadRequest(new { error = "Choose a project." });
        if (req.CustomerId is { } cust && !await db.ProjectCustomers.AnyAsync(l => l.ProjectId == projectId && l.UserId == cust))
            return Results.BadRequest(new { error = "That client is not on this project." });
        if (req.ItemId is { } item && !await db.Items.AnyAsync(i => i.Id == item && i.ProjectId == projectId))
            return Results.BadRequest(new { error = "That item is not on this project." });

        var reason = (req.Reason ?? "").Trim();
        if (reason.Length is 0 or > Common.MaxText) return Results.BadRequest(new { error = "Say why this is being escalated." });
        var level = req.Level is >= 1 and <= 3 ? req.Level!.Value : 1;

        var escalation = new Escalation
        {
            Id = Guid.NewGuid(), ProjectId = projectId, CustomerId = req.CustomerId, ItemId = req.ItemId,
            Level = level, Reason = reason, RaisedBy = me!.Id, RaisedAt = DateTimeOffset.UtcNow, OwnerId = req.OwnerId,
        };
        db.Escalations.Add(escalation);
        Common.Audit(db, ctx, me.Id, "escalation.raised", "project", projectId.ToString(), $"level {level}");
        await db.SaveChangesAsync();
        return Results.Created((string?)null, new { escalation.Id });
    }

    private static async Task<IResult> Resolve(Guid id, ResolveRequest req, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.EditWork);
        if (deny is not null) return deny;

        var escalation = await db.Escalations.FirstOrDefaultAsync(e => e.Id == id);
        if (escalation is null) return Results.NotFound();
        var resolution = (req.Resolution ?? "").Trim();
        if (resolution.Length is 0 or > Common.MaxText) return Results.BadRequest(new { error = "Write how it was resolved." });

        escalation.ResolvedAt ??= DateTimeOffset.UtcNow;
        escalation.Resolution = resolution;
        Common.Audit(db, ctx, me!.Id, "escalation.resolved", "escalation", id.ToString());
        await db.SaveChangesAsync();
        return Results.Ok(new { ok = true });
    }
}

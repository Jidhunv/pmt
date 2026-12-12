using DailyTracker.Api.Config;
using DailyTracker.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace DailyTracker.Api.Endpoints;

// Client organisations, their contacts and escalation matrix, the projects they are linked to,
// and each project's document (requirements, approach), milestones and responsibility matrix.
public static class ClientRecordEndpoints
{
    public sealed record ClientRequest(string? Name, string? Phone, string? Email, string? Website, string? About, string? MainContact,
        Guid? PortalUserId, bool? ClearPortalAccess);
    public sealed record ContactRequest(string? Name, string? Role, string? Phone, string? Email, int? EscalationLevel);
    public sealed record LinkRequest(Guid? ProjectId, string? StartDate, string? EndDate, string? ShortDescription);
    public sealed record DocumentRequest(string? Requirements, string? Approach, string? Workflow,
        string? BusinessCase, string? TechStack, string? Architecture);
    public sealed record MilestoneRequest(string? Title, string? DueDate, Guid? OwnerId, string? Status);
    public sealed record ResponsibilityRequest(string? Area, Guid? TeamOwnerId, string? ClientOwner, string? Notes);

    private const int MaxLong = 5000;

    public static void MapClientRecordEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api").RequireAuthorization();

        api.MapGet("/clients", ListClients);
        api.MapPost("/clients", CreateClient);
        api.MapGet("/clients/{id:guid}", GetClient);
        api.MapPatch("/clients/{id:guid}", UpdateClient);
        api.MapDelete("/clients/{id:guid}", DeleteClient);
        api.MapPost("/clients/{id:guid}/contacts", AddContact);
        api.MapDelete("/clients/{id:guid}/contacts/{contactId:guid}", DeleteContact);
        api.MapPost("/clients/{id:guid}/projects", LinkProject);
        api.MapDelete("/clients/{id:guid}/projects/{projectId:guid}", UnlinkProject);

        api.MapGet("/projects/{id:guid}/document", GetDocument);
        api.MapPut("/projects/{id:guid}/document", SaveDocument);
        api.MapPost("/projects/{id:guid}/milestones", AddMilestone);
        api.MapPatch("/milestones/{id:guid}", UpdateMilestone);
        api.MapDelete("/milestones/{id:guid}", DeleteMilestone);
        api.MapPost("/projects/{id:guid}/responsibilities", AddResponsibility);
        api.MapDelete("/responsibilities/{id:guid}", DeleteResponsibility);
    }

    private static string Clean(string? value, int max, string field, out string? error)
    {
        var v = (value ?? "").Trim();
        error = v.Length > max ? $"{field} is too long (max {max} characters)." : null;
        return v;
    }

    // A portal login must be an active customer account, and may belong to only one client.
    private static async Task<string?> PortalError(AppDbContext db, Guid userId, Guid? clientId)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId);
        if (user is null || user.Role != BuiltInRoles.Customer) return "Portal access needs a customer login.";
        if (!user.IsActive) return "That customer login is inactive.";
        if (await db.Clients.AnyAsync(c => c.PortalUserId == userId && c.Id != clientId))
            return "That login already belongs to another client.";
        return null;
    }

    private static bool ValidEmail(string v) => v.Length == 0 || System.Text.RegularExpressions.Regex.IsMatch(v, @"^[^@\s]+@[^@\s]+\.[^@\s]+$");

    // A phone number: optional leading +, digits with spaces, brackets, dashes or dots, and 7 to 15 digits in all.
    private static bool ValidPhone(string v)
    {
        if (v.Length == 0) return true;
        if (!System.Text.RegularExpressions.Regex.IsMatch(v, @"^\+?[0-9 ()\-.]+$")) return false;
        var digits = v.Count(char.IsDigit);
        return digits is >= 7 and <= 15;
    }

    // A website: an absolute http or https address with a dotted host name.
    private static bool ValidWebsite(string v) =>
        v.Length == 0 || (Uri.TryCreate(v, UriKind.Absolute, out var u) && (u.Scheme == "http" || u.Scheme == "https") && u.Host.Contains('.'));

    private const string PhoneMessage = "That phone number does not look right. Use 7 to 15 digits, with an optional + at the start.";
    private const string WebsiteMessage = "The website must start with https:// (or http://) and include the domain, for example https://example.com.";

    private static async Task<IResult> ListClients(HttpContext ctx, AppDbContext db)
    {
        var (_, deny) = await Common.Require(ctx, db, Perm.ViewTeam);
        if (deny is not null) return deny;
        var clients = await db.Clients.OrderBy(c => c.Name).ToListAsync();
        var links = await db.ClientProjects.ToListAsync();
        return Results.Ok(new
        {
            clients = clients.Select(c => new
            {
                c.Id, c.Name, c.MainContact,
                projects = links.Count(l => l.ClientId == c.Id),
            }),
        });
    }

    private static async Task<IResult> CreateClient(ClientRequest req, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.ManageProjects);
        if (deny is not null) return deny;

        var name = (req.Name ?? "").Trim();
        if (name.Length is 0 or > 160) return Results.BadRequest(new { error = "Client name is required (up to 160 characters)." });
        var email = Clean(req.Email, 200, "Email", out var e1);
        if (e1 is not null) return Results.BadRequest(new { error = e1 });
        if (!ValidEmail(email)) return Results.BadRequest(new { error = "That email address does not look right." });
        var phone = Clean(req.Phone, 40, "Phone", out var e2);
        if (e2 is not null) return Results.BadRequest(new { error = e2 });
        if (!ValidPhone(phone)) return Results.BadRequest(new { error = PhoneMessage });
        var website = Clean(req.Website, 200, "Website", out var e3);
        if (e3 is not null) return Results.BadRequest(new { error = e3 });
        if (!ValidWebsite(website)) return Results.BadRequest(new { error = WebsiteMessage });
        var about = Clean(req.About, MaxLong, "About", out var e4);
        if (e4 is not null) return Results.BadRequest(new { error = e4 });
        var main = Clean(req.MainContact, 160, "Main contact", out var e5);
        if (e5 is not null) return Results.BadRequest(new { error = e5 });

        var client = new Client
        {
            Id = Guid.NewGuid(), Name = name, Phone = phone, Email = email, Website = website,
            About = about, MainContact = main, CreatedAt = DateTimeOffset.UtcNow,
        };
        if (req.PortalUserId is { } portal)
        {
            var error = await PortalError(db, portal, null);
            if (error is not null) return Results.BadRequest(new { error });
            client.PortalUserId = portal;
        }
        db.Clients.Add(client);
        Common.Audit(db, ctx, me!.Id, "client.created", "client", client.Id.ToString(), name);
        await db.SaveChangesAsync();
        return Results.Created((string?)null, new { client.Id, client.Name });
    }

    // One client: details, the contact and escalation matrix, and every project they are linked to with its own
    // period, short description and responsibilities.
    private static async Task<IResult> GetClient(Guid id, HttpContext ctx, AppDbContext db)
    {
        var (_, deny) = await Common.Require(ctx, db, Perm.ViewTeam);
        if (deny is not null) return deny;

        var client = await db.Clients.FirstOrDefaultAsync(c => c.Id == id);
        if (client is null) return Results.NotFound();
        var contacts = await db.ClientContacts.Where(c => c.ClientId == id).OrderBy(c => c.EscalationLevel).ThenBy(c => c.Name).ToListAsync();
        var links = await db.ClientProjects.Where(l => l.ClientId == id).ToListAsync();
        var projects = await db.Projects.Where(p => links.Select(l => l.ProjectId).Contains(p.Id)).ToListAsync();
        var responsibilities = await db.Responsibilities.ToListAsync();
        var people = await db.Users.ToDictionaryAsync(u => u.Id, u => u.Name);

        return Results.Ok(new
        {
            client = new
            {
                client.Id, client.Name, client.Phone, client.Email, client.Website, client.About, client.MainContact,
                portalUserId = client.PortalUserId,
                portalUserName = client.PortalUserId is { } pu ? people.GetValueOrDefault(pu, "") : "",
            },
            contacts,
            projects = links.Select(l =>
            {
                var p = projects.FirstOrDefault(x => x.Id == l.ProjectId);
                return new
                {
                    projectId = l.ProjectId,
                    name = p?.Name ?? "Former project",
                    deadline = p?.Deadline,
                    startDate = l.StartDate,
                    endDate = l.EndDate,
                    l.ShortDescription,
                    responsibilities = responsibilities.Where(r => r.ProjectId == l.ProjectId).Select(r => new
                    {
                        r.Id, r.Area, r.ClientOwner, r.Notes,
                        teamOwner = r.TeamOwnerId is { } o ? people.GetValueOrDefault(o, "") : "",
                    }),
                };
            }),
        });
    }

    private static async Task<IResult> UpdateClient(Guid id, ClientRequest req, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.ManageProjects);
        if (deny is not null) return deny;
        var client = await db.Clients.FirstOrDefaultAsync(c => c.Id == id);
        if (client is null) return Results.NotFound();

        if (req.Name is not null)
        {
            var name = req.Name.Trim();
            if (name.Length is 0 or > 160) return Results.BadRequest(new { error = "Client name is required." });
            client.Name = name;
        }
        if (req.Phone is not null)
        {
            var phone = Clean(req.Phone, 40, "Phone", out var p);
            if (p is not null) return Results.BadRequest(new { error = p });
            if (!ValidPhone(phone)) return Results.BadRequest(new { error = PhoneMessage });
            client.Phone = phone;
        }
        if (req.Email is not null)
        {
            var email = Clean(req.Email, 200, "Email", out _);
            if (!ValidEmail(email)) return Results.BadRequest(new { error = "That email address does not look right." });
            client.Email = email;
        }
        if (req.Website is not null)
        {
            var website = Clean(req.Website, 200, "Website", out var w);
            if (w is not null) return Results.BadRequest(new { error = w });
            if (!ValidWebsite(website)) return Results.BadRequest(new { error = WebsiteMessage });
            client.Website = website;
        }
        if (req.About is not null)
        {
            var about = Clean(req.About, MaxLong, "About", out var e);
            if (e is not null) return Results.BadRequest(new { error = e });
            client.About = about;
        }
        if (req.MainContact is not null) client.MainContact = Clean(req.MainContact, 160, "Main contact", out _);
        if (req.ClearPortalAccess == true) client.PortalUserId = null;
        if (req.PortalUserId is { } portal && portal != client.PortalUserId)
        {
            var error = await PortalError(db, portal, id);
            if (error is not null) return Results.BadRequest(new { error });
            client.PortalUserId = portal;
        }

        Common.Audit(db, ctx, me!.Id, "client.updated", "client", id.ToString());
        await db.SaveChangesAsync();
        return Results.Ok(new { ok = true });
    }

    private static async Task<IResult> DeleteClient(Guid id, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.ManageProjects);
        if (deny is not null) return deny;
        var client = await db.Clients.FirstOrDefaultAsync(c => c.Id == id);
        if (client is null) return Results.NotFound();
        db.ClientContacts.RemoveRange(db.ClientContacts.Where(c => c.ClientId == id));
        db.ClientProjects.RemoveRange(db.ClientProjects.Where(l => l.ClientId == id));
        db.Clients.Remove(client);
        Common.Audit(db, ctx, me!.Id, "client.deleted", "client", id.ToString(), client.Name);
        await db.SaveChangesAsync();
        return Results.Ok(new { ok = true });
    }

    private static async Task<IResult> AddContact(Guid id, ContactRequest req, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.ManageProjects);
        if (deny is not null) return deny;
        if (!await db.Clients.AnyAsync(c => c.Id == id)) return Results.NotFound();

        var name = (req.Name ?? "").Trim();
        if (name.Length is 0 or > 160) return Results.BadRequest(new { error = "Contact name is required." });
        var email = Clean(req.Email, 200, "Email", out _);
        if (!ValidEmail(email)) return Results.BadRequest(new { error = "That email address does not look right." });
        if (req.EscalationLevel is { } lvl && (lvl < 1 || lvl > 3))
            return Results.BadRequest(new { error = "Escalation level must be 1, 2 or 3." });

        var contactPhone = Clean(req.Phone, 40, "Phone", out var cp);
        if (cp is not null) return Results.BadRequest(new { error = cp });
        if (!ValidPhone(contactPhone)) return Results.BadRequest(new { error = PhoneMessage });

        var contact = new ClientContact
        {
            Id = Guid.NewGuid(), ClientId = id, Name = name,
            Role = Clean(req.Role, 120, "Role", out _),
            Phone = contactPhone,
            Email = email,
            EscalationLevel = req.EscalationLevel,
        };
        db.ClientContacts.Add(contact);
        Common.Audit(db, ctx, me!.Id, "client.contact.added", "client", id.ToString(), name);
        await db.SaveChangesAsync();
        return Results.Created((string?)null, new { contact.Id });
    }

    private static async Task<IResult> DeleteContact(Guid id, Guid contactId, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.ManageProjects);
        if (deny is not null) return deny;
        var contact = await db.ClientContacts.FirstOrDefaultAsync(c => c.Id == contactId && c.ClientId == id);
        if (contact is null) return Results.NotFound();
        db.ClientContacts.Remove(contact);
        Common.Audit(db, ctx, me!.Id, "client.contact.removed", "client", id.ToString());
        await db.SaveChangesAsync();
        return Results.Ok(new { ok = true });
    }

    // Links a project to this client, with its period and a short description. Linking again updates the link.
    private static async Task<IResult> LinkProject(Guid id, LinkRequest req, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.ManageProjects);
        if (deny is not null) return deny;
        if (!await db.Clients.AnyAsync(c => c.Id == id)) return Results.NotFound();
        if (req.ProjectId is not { } projectId || !await db.Projects.AnyAsync(p => p.Id == projectId))
            return Results.BadRequest(new { error = "Choose a project." });
        if (!Common.TryParseOptionalDate(req.StartDate, out var start) || !Common.TryParseOptionalDate(req.EndDate, out var end))
            return Results.BadRequest(new { error = "Dates must be yyyy-MM-dd." });
        if (start is { } s && end is { } e && e < s) return Results.BadRequest(new { error = "The period must end after it starts." });
        var description = Clean(req.ShortDescription, 1000, "Short description", out var err);
        if (err is not null) return Results.BadRequest(new { error = err });

        var link = await db.ClientProjects.FirstOrDefaultAsync(l => l.ClientId == id && l.ProjectId == projectId);
        if (link is null)
        {
            link = new ClientProject { ClientId = id, ProjectId = projectId };
            db.ClientProjects.Add(link);
        }
        link.StartDate = start;
        link.EndDate = end;
        link.ShortDescription = description;
        // A newly linked client's contacts become the project's committee, to be amended per project.
        if (db.Entry(link).State == Microsoft.EntityFrameworkCore.EntityState.Added)
            await CommitteeEndpoints.CopyClientContacts(db, projectId, id);
        Common.Audit(db, ctx, me!.Id, "client.project.linked", "client", id.ToString(), projectId.ToString());
        await db.SaveChangesAsync();
        return Results.Ok(new { ok = true });
    }

    private static async Task<IResult> UnlinkProject(Guid id, Guid projectId, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.ManageProjects);
        if (deny is not null) return deny;
        var link = await db.ClientProjects.FirstOrDefaultAsync(l => l.ClientId == id && l.ProjectId == projectId);
        if (link is not null)
        {
            db.ClientProjects.Remove(link);
            Common.Audit(db, ctx, me!.Id, "client.project.unlinked", "client", id.ToString(), projectId.ToString());
            await db.SaveChangesAsync();
        }
        return Results.Ok(new { ok = true });
    }

    // ---------- Project document, milestones and responsibility matrix ----------

    private static async Task<IResult> GetDocument(Guid id, HttpContext ctx, AppDbContext db)
    {
        var (_, deny) = await Common.Require(ctx, db, Perm.ViewTeam);
        if (deny is not null) return deny;
        if (!await db.Projects.AnyAsync(p => p.Id == id)) return Results.NotFound();

        var doc = await db.ProjectDocuments.FirstOrDefaultAsync(d => d.ProjectId == id);
        var milestones = await db.Milestones.Where(m => m.ProjectId == id).OrderBy(m => m.DueDate).ToListAsync();
        var responsibilities = await db.Responsibilities.Where(r => r.ProjectId == id).OrderBy(r => r.Area).ToListAsync();
        var people = await db.Users.ToDictionaryAsync(u => u.Id, u => u.Name);

        return Results.Ok(new
        {
            requirements = doc?.Requirements ?? "",
            approach = doc?.Approach ?? "",
            workflow = doc?.Workflow ?? "",
            businessCase = doc?.BusinessCase ?? "",
            techStack = doc?.TechStack ?? "",
            architecture = doc?.Architecture ?? "",
            updatedAt = doc?.UpdatedAt,
            milestones = milestones.Select(m => new
            {
                m.Id, m.Title, dueDate = m.DueDate.ToString("yyyy-MM-dd"), m.Status, m.CompletedAt,
                owner = m.OwnerId is { } o ? people.GetValueOrDefault(o, "") : "",
                ownerId = m.OwnerId,
                overdue = m.Status != "done" && m.DueDate < DateOnly.FromDateTime(DateTime.UtcNow),
            }),
            responsibilities = responsibilities.Select(r => new
            {
                r.Id, r.Area, r.ClientOwner, r.Notes, r.TeamOwnerId,
                teamOwner = r.TeamOwnerId is { } o ? people.GetValueOrDefault(o, "") : "",
            }),
        });
    }

    private static async Task<IResult> SaveDocument(Guid id, DocumentRequest req, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.ManageProjects);
        if (deny is not null) return deny;
        if (!await db.Projects.AnyAsync(p => p.Id == id)) return Results.NotFound();

        var requirements = Clean(req.Requirements, MaxLong, "Requirements", out var e1);
        if (e1 is not null) return Results.BadRequest(new { error = e1 });
        var approach = Clean(req.Approach, MaxLong, "Approach", out var e2);
        if (e2 is not null) return Results.BadRequest(new { error = e2 });
        var workflow = Clean(req.Workflow, MaxLong, "Workflow", out var e3);
        if (e3 is not null) return Results.BadRequest(new { error = e3 });
        var businessCase = Clean(req.BusinessCase, MaxLong, "Business case", out var e5);
        if (e5 is not null) return Results.BadRequest(new { error = e5 });
        var techStack = Clean(req.TechStack, MaxLong, "Tech stack", out var e6);
        if (e6 is not null) return Results.BadRequest(new { error = e6 });
        var architecture = Clean(req.Architecture, MaxLong, "Architecture", out var e7);
        if (e7 is not null) return Results.BadRequest(new { error = e7 });

        var doc = await db.ProjectDocuments.FirstOrDefaultAsync(d => d.ProjectId == id);
        if (doc is null)
        {
            doc = new ProjectDocument { ProjectId = id };
            db.ProjectDocuments.Add(doc);
        }
        doc.Requirements = requirements;
        doc.Approach = approach;
        doc.Workflow = workflow;
        doc.BusinessCase = businessCase;
        doc.TechStack = techStack;
        doc.Architecture = architecture;
        doc.UpdatedAt = DateTimeOffset.UtcNow;
        doc.UpdatedBy = me!.Id;
        Common.Audit(db, ctx, me.Id, "project.document.saved", "project", id.ToString());
        await db.SaveChangesAsync();
        return Results.Ok(new { ok = true });
    }

    private static async Task<IResult> AddMilestone(Guid id, MilestoneRequest req, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.ManageProjects);
        if (deny is not null) return deny;
        if (!await db.Projects.AnyAsync(p => p.Id == id)) return Results.NotFound();

        var title = (req.Title ?? "").Trim();
        if (title.Length is 0 or > 200) return Results.BadRequest(new { error = "Milestone title is required (up to 200 characters)." });
        if (!DateOnly.TryParseExact(req.DueDate, "yyyy-MM-dd", out var due)) return Results.BadRequest(new { error = "A due date is required (yyyy-MM-dd)." });
        if (req.OwnerId is { } owner && !await db.Users.AnyAsync(u => u.Id == owner && u.IsActive && u.Role != BuiltInRoles.Customer))
            return Results.BadRequest(new { error = "The owner must be an active team member." });

        var milestone = new ProjectMilestone { Id = Guid.NewGuid(), ProjectId = id, Title = title, DueDate = due, OwnerId = req.OwnerId, Status = "open" };
        db.Milestones.Add(milestone);
        Common.Audit(db, ctx, me!.Id, "milestone.added", "project", id.ToString(), title);
        await db.SaveChangesAsync();
        return Results.Created((string?)null, new { milestone.Id });
    }

    private static async Task<IResult> UpdateMilestone(Guid id, MilestoneRequest req, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.ManageProjects);
        if (deny is not null) return deny;
        var m = await db.Milestones.FirstOrDefaultAsync(x => x.Id == id);
        if (m is null) return Results.NotFound();

        if (req.Title is not null)
        {
            var title = req.Title.Trim();
            if (title.Length is 0 or > 200) return Results.BadRequest(new { error = "Milestone title is required." });
            m.Title = title;
        }
        if (req.DueDate is not null)
        {
            if (!DateOnly.TryParseExact(req.DueDate, "yyyy-MM-dd", out var due)) return Results.BadRequest(new { error = "Due date must be yyyy-MM-dd." });
            m.DueDate = due;
        }
        if (req.Status is not null)
        {
            if (req.Status is not ("open" or "done")) return Results.BadRequest(new { error = "Status must be open or done." });
            m.Status = req.Status;
            m.CompletedAt = req.Status == "done" ? m.CompletedAt ?? DateTimeOffset.UtcNow : null;
        }
        Common.Audit(db, ctx, me!.Id, "milestone.updated", "project", m.ProjectId.ToString(), m.Status);
        await db.SaveChangesAsync();
        return Results.Ok(new { ok = true });
    }

    private static async Task<IResult> DeleteMilestone(Guid id, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.ManageProjects);
        if (deny is not null) return deny;
        var m = await db.Milestones.FirstOrDefaultAsync(x => x.Id == id);
        if (m is null) return Results.NotFound();
        db.Milestones.Remove(m);
        Common.Audit(db, ctx, me!.Id, "milestone.deleted", "project", m.ProjectId.ToString(), m.Title);
        await db.SaveChangesAsync();
        return Results.Ok(new { ok = true });
    }

    private static async Task<IResult> AddResponsibility(Guid id, ResponsibilityRequest req, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.ManageProjects);
        if (deny is not null) return deny;
        if (!await db.Projects.AnyAsync(p => p.Id == id)) return Results.NotFound();

        var area = (req.Area ?? "").Trim();
        if (area.Length is 0 or > 200) return Results.BadRequest(new { error = "Say what this responsibility is for (up to 200 characters)." });
        var clientOwner = Clean(req.ClientOwner, 160, "Client owner", out var e1);
        if (e1 is not null) return Results.BadRequest(new { error = e1 });
        var notes = Clean(req.Notes, MaxLong, "Notes", out var e2);
        if (e2 is not null) return Results.BadRequest(new { error = e2 });
        if (req.TeamOwnerId is { } owner && !await db.Users.AnyAsync(u => u.Id == owner && u.IsActive && u.Role != BuiltInRoles.Customer))
            return Results.BadRequest(new { error = "The team owner must be an active team member." });

        var item = new ResponsibilityItem
        {
            Id = Guid.NewGuid(), ProjectId = id, Area = area, TeamOwnerId = req.TeamOwnerId, ClientOwner = clientOwner, Notes = notes,
        };
        db.Responsibilities.Add(item);
        Common.Audit(db, ctx, me!.Id, "responsibility.added", "project", id.ToString(), area);
        await db.SaveChangesAsync();
        return Results.Created((string?)null, new { item.Id });
    }

    private static async Task<IResult> DeleteResponsibility(Guid id, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.ManageProjects);
        if (deny is not null) return deny;
        var item = await db.Responsibilities.FirstOrDefaultAsync(r => r.Id == id);
        if (item is null) return Results.NotFound();
        db.Responsibilities.Remove(item);
        Common.Audit(db, ctx, me!.Id, "responsibility.removed", "project", item.ProjectId.ToString(), item.Area);
        await db.SaveChangesAsync();
        return Results.Ok(new { ok = true });
    }
}

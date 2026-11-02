using DailyTracker.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace DailyTracker.Api.Endpoints;

// The client-side committee of each project. It can be copied from the client's contacts, then changed per project.
public static class CommitteeEndpoints
{
    public sealed record MemberRequest(string? Role, string? Name, string? Phone, string? Email, Guid? ContactId);

    public static void MapCommitteeEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api").RequireAuthorization();

        api.MapGet("/projects/{id:guid}/committee", List);
        api.MapPost("/projects/{id:guid}/committee", Add);
        api.MapPost("/projects/{id:guid}/committee/import", Import);
        api.MapPatch("/committee/{id:guid}", Update);
        api.MapDelete("/committee/{id:guid}", Remove);
    }

    // Guesses the committee role from the words a client contact used for their job title.
    public static string RoleFromTitle(string? title)
    {
        var t = (title ?? "").ToLowerInvariant();
        if (t.Contains("sponsor")) return CommitteeRoles.Sponsor;
        if (t.Contains("beneficiar")) return CommitteeRoles.Beneficiary;
        if (t.Contains("end user") || t.Contains("end-user") || (t.Contains("end") && t.Contains("manager"))) return CommitteeRoles.EndUserManager;
        if (t.Contains("project") && t.Contains("manager")) return CommitteeRoles.ProjectManager;
        return CommitteeRoles.Other;
    }

    private static async Task<IResult> List(Guid id, HttpContext ctx, AppDbContext db)
    {
        var (_, deny) = await Common.Require(ctx, db, Perm.ViewTeam);
        if (deny is not null) return deny;
        var members = await db.Committee.Where(m => m.ProjectId == id).ToListAsync();
        var ordered = members.OrderBy(m => Array.IndexOf(CommitteeRoles.All, m.Role)).ThenBy(m => m.Name).ToList();
        return Results.Ok(new
        {
            members = ordered.Select(m => new { m.Id, m.Role, roleLabel = CommitteeRoles.Labels.GetValueOrDefault(m.Role, m.Role), m.Name, m.Phone, m.Email, m.ContactId }),
            roles = CommitteeRoles.All.Select(r => new { key = r, label = CommitteeRoles.Labels[r] }),
        });
    }

    private static async Task<IResult> Add(Guid id, MemberRequest req, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.EditWork);
        if (deny is not null) return deny;
        if (!await db.Projects.AnyAsync(p => p.Id == id)) return Results.NotFound();
        var name = (req.Name ?? "").Trim();
        if (name.Length is 0 or > 160) return Results.BadRequest(new { error = "Name is required (up to 160 characters)." });
        var role = CommitteeRoles.All.Contains(req.Role) ? req.Role! : CommitteeRoles.Other;
        var email = (req.Email ?? "").Trim();
        if (email.Length > 200 || (email.Length > 0 && !System.Text.RegularExpressions.Regex.IsMatch(email, @"^[^@\s]+@[^@\s]+\.[^@\s]+$")))
            return Results.BadRequest(new { error = "That email address does not look right." });
        var member = new CommitteeMember
        {
            Id = Guid.NewGuid(), ProjectId = id, ContactId = req.ContactId, Role = role, Name = name,
            Phone = (req.Phone ?? "").Trim(), Email = email, AddedAt = DateTimeOffset.UtcNow,
        };
        db.Committee.Add(member);
        Common.Audit(db, ctx, me!.Id, "committee.added", "project", id.ToString(), $"{role}: {name}");
        await db.SaveChangesAsync();
        return Results.Created((string?)null, new { member.Id });
    }

    // Copies one client's contacts into a project's committee. Called when a client is linked, so the committee starts filled in.
    public static async Task<int> CopyClientContacts(AppDbContext db, Guid projectId, Guid clientId)
    {
        var contacts = await db.ClientContacts.Where(c => c.ClientId == clientId).ToListAsync();
        var already = await db.Committee.Where(m => m.ProjectId == projectId && m.ContactId != null).Select(m => m.ContactId).ToListAsync();
        var added = 0;
        foreach (var c in contacts.Where(c => !already.Contains(c.Id)))
        {
            db.Committee.Add(new CommitteeMember
            {
                Id = Guid.NewGuid(), ProjectId = projectId, ContactId = c.Id, Role = RoleFromTitle(c.Role), Name = c.Name,
                Phone = c.Phone, Email = c.Email, AddedAt = DateTimeOffset.UtcNow,
            });
            added++;
        }
        return added;
    }

    // Copies the contacts of every client linked to this project into the committee. People already there are skipped.
    private static async Task<IResult> Import(Guid id, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.EditWork);
        if (deny is not null) return deny;
        if (!await db.Projects.AnyAsync(p => p.Id == id)) return Results.NotFound();
        var clientIds = await db.ClientProjects.Where(l => l.ProjectId == id).Select(l => l.ClientId).ToListAsync();
        var contacts = await db.ClientContacts.Where(c => clientIds.Contains(c.ClientId)).ToListAsync();
        var already = await db.Committee.Where(m => m.ProjectId == id && m.ContactId != null).Select(m => m.ContactId).ToListAsync();
        var added = 0;
        foreach (var c in contacts.Where(c => !already.Contains(c.Id)))
        {
            db.Committee.Add(new CommitteeMember
            {
                Id = Guid.NewGuid(), ProjectId = id, ContactId = c.Id, Role = RoleFromTitle(c.Role), Name = c.Name,
                Phone = c.Phone, Email = c.Email, AddedAt = DateTimeOffset.UtcNow,
            });
            added++;
        }
        Common.Audit(db, ctx, me!.Id, "committee.imported", "project", id.ToString(), $"{added} from client contacts");
        await db.SaveChangesAsync();
        return Results.Ok(new { added });
    }

    private static async Task<IResult> Update(Guid id, MemberRequest req, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.EditWork);
        if (deny is not null) return deny;
        var m = await db.Committee.FirstOrDefaultAsync(x => x.Id == id);
        if (m is null) return Results.NotFound();
        if (req.Role is not null)
        {
            if (!CommitteeRoles.All.Contains(req.Role)) return Results.BadRequest(new { error = "Unknown committee role." });
            m.Role = req.Role;
        }
        if (req.Name is not null && req.Name.Trim().Length is > 0 and <= 160) m.Name = req.Name.Trim();
        if (req.Phone is not null) m.Phone = req.Phone.Trim();
        if (req.Email is not null) m.Email = req.Email.Trim();
        Common.Audit(db, ctx, me!.Id, "committee.updated", "project", m.ProjectId.ToString(), m.Role);
        await db.SaveChangesAsync();
        return Results.Ok(new { ok = true });
    }

    private static async Task<IResult> Remove(Guid id, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.EditWork);
        if (deny is not null) return deny;
        var m = await db.Committee.FirstOrDefaultAsync(x => x.Id == id);
        if (m is null) return Results.NotFound();
        db.Committee.Remove(m);
        Common.Audit(db, ctx, me!.Id, "committee.removed", "project", m.ProjectId.ToString(), m.Name);
        await db.SaveChangesAsync();
        return Results.Ok(new { ok = true });
    }
}

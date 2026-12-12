using DailyTracker.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace DailyTracker.Api.Endpoints;

// Production releases. Work reaches production only through a release that has its documentation, a rollback plan,
// the customer notified, pre-production and user acceptance recorded, and approval by someone other than the developer.
public static class ReleaseEndpoints
{
    public sealed record ReleaseRequest(
        string? DocumentationRef, string? RollbackPlan, bool? RollbackTested,
        bool? DbUpdateFirst, bool? RunsOnLinux, string? FrontendFeatures, string? ProjectFeatures,
        string? ClientChanges, string? ThirdPartyIntegrations);
    public sealed record NoticeBody(string? Notice);
    public sealed record PostCheckBody(string? Note);

    public static void MapReleaseEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api").RequireAuthorization();

        api.MapGet("/items/{id:guid}/releases", ListForItem);
        api.MapPost("/items/{id:guid}/releases", Request);
        api.MapPost("/releases/{id:guid}/notify-customer", NotifyCustomer);
        api.MapPost("/releases/{id:guid}/approve", Approve);
        api.MapPost("/releases/{id:guid}/release", ToProduction);
        api.MapPost("/releases/{id:guid}/post-check", PostCheck);
    }

    private static async Task<IResult> ListForItem(Guid id, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.ViewTeam);
        if (deny is not null) return deny;
        if (await SelfScope.HidesItem(db, me!, id)) return Results.NotFound();

        var people = await db.Users.ToDictionaryAsync(u => u.Id, u => u.Name);
        var rows = await db.Releases.Where(r => r.ItemId == id).OrderByDescending(r => r.RequestedAt).ToListAsync();
        return Results.Ok(new { rows = rows.Select(r => View(r, people)) });
    }

    private static async Task<IResult> Request(Guid id, ReleaseRequest req, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.EditWork);
        if (deny is not null) return deny;
        if (await SelfScope.HidesItem(db, me!, id)) return Results.NotFound();

        var item = await db.Items.FirstOrDefaultAsync(i => i.Id == id);
        if (item is null) return Results.NotFound();
        if (!ItemStatus.IsResolved(item.Status))
            return Results.BadRequest(new { error = "Only delivered work can be released. Finish it and get it to QA first." });

        var docs = (req.DocumentationRef ?? "").Trim();
        var plan = (req.RollbackPlan ?? "").Trim();
        if (docs.Length is 0) return Results.BadRequest(new { error = "Give the link or reference where this change is documented." });
        if (plan.Length is 0) return Results.BadRequest(new { error = "Write the rollback plan: how to undo this release." });
        if (docs.Length > 500 || plan.Length > 2000) return Results.BadRequest(new { error = "The documentation reference or rollback plan is too long." });

        // Pre-release checklist: the database update goes first, and the .NET app runs on Linux. Both must be ticked.
        var checklistMissing = new List<string>();
        if (req.DbUpdateFirst != true) checklistMissing.Add("database update goes first");
        if (req.RunsOnLinux != true) checklistMissing.Add(".NET runs on Linux");
        if (checklistMissing.Count > 0)
            return Results.BadRequest(new { error = "Tick the pre-release checklist before requesting this release.", missing = checklistMissing });
        var texts = new[] { req.FrontendFeatures, req.ProjectFeatures, req.ClientChanges, req.ThirdPartyIntegrations }
            .Select(t => (t ?? "").Trim()).ToArray();
        if (texts.Any(t => t.Length > 2000)) return Results.BadRequest(new { error = "One of the checklist entries is too long." });

        var release = new Release
        {
            Id = Guid.NewGuid(), ItemId = id, DocumentationRef = docs, RollbackPlan = plan,
            RollbackTested = req.RollbackTested == true, RequestedBy = me!.Id, RequestedAt = DateTimeOffset.UtcNow,
            DbUpdateFirst = true, RunsOnLinux = true,
            FrontendFeatures = texts[0], ProjectFeatures = texts[1], ClientChanges = texts[2], ThirdPartyIntegrations = texts[3],
        };
        db.Releases.Add(release);
        Common.Audit(db, ctx, me.Id, "release.requested", "release", release.Id.ToString(), item.Title);
        await db.SaveChangesAsync();
        return Results.Ok(new { id = release.Id });
    }

    private static async Task<IResult> NotifyCustomer(Guid id, NoticeBody req, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.EditWork);
        if (deny is not null) return deny;

        var release = await db.Releases.FirstOrDefaultAsync(r => r.Id == id);
        if (release is not null && await SelfScope.HidesItem(db, me!, release.ItemId)) return Results.NotFound();
        if (release is null) return Results.NotFound();
        if (release.ReleasedAt is not null) return Results.BadRequest(new { error = "This release has already gone to production." });
        var notice = (req.Notice ?? "").Trim();
        if (notice.Length is 0) return Results.BadRequest(new { error = "Write what the customer was told about this release." });
        if (notice.Length > 2000) return Results.BadRequest(new { error = "The customer notice is too long." });

        release.CustomerNotice = notice;
        release.CustomerNotifiedAt = DateTimeOffset.UtcNow;
        Common.Audit(db, ctx, me!.Id, "release.customer-notified", "release", id.ToString(), "Customer notified");
        await db.SaveChangesAsync();
        return Results.Ok(new { ok = true });
    }

    private static async Task<IResult> Approve(Guid id, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.ApproveReleases);
        if (deny is not null) return deny;

        var release = await db.Releases.FirstOrDefaultAsync(r => r.Id == id);
        if (release is not null && await SelfScope.HidesItem(db, me!, release.ItemId)) return Results.NotFound();
        if (release is null) return Results.NotFound();
        if (release.ReleasedAt is not null) return Results.BadRequest(new { error = "This release has already gone to production." });
        if (release.ApprovedAt is not null) return Results.BadRequest(new { error = "This release is already approved." });
        if (release.RequestedBy == me!.Id)
            return Results.BadRequest(new { error = "Someone other than the person who requested the release must approve it." });
        if (await db.ItemAssignees.AnyAsync(a => a.ItemId == release.ItemId && a.UserId == me.Id))
            return Results.BadRequest(new { error = "A person assigned to this work cannot approve its release." });

        release.ApprovedBy = me.Id;
        release.ApprovedAt = DateTimeOffset.UtcNow;
        Common.Audit(db, ctx, me.Id, "release.approved", "release", id.ToString(), "Approved");
        await db.SaveChangesAsync();
        return Results.Ok(new { ok = true });
    }

    // Puts the work into production. Every earlier step must be recorded first, so a release cannot skip a check.
    private static async Task<IResult> ToProduction(Guid id, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.EditWork);
        if (deny is not null) return deny;

        var release = await db.Releases.FirstOrDefaultAsync(r => r.Id == id);
        if (release is not null && await SelfScope.HidesItem(db, me!, release.ItemId)) return Results.NotFound();
        if (release is null) return Results.NotFound();
        if (release.ReleasedAt is not null) return Results.BadRequest(new { error = "This release has already gone to production." });

        var missing = new List<string>();
        if (release.ApprovedAt is null) missing.Add("approval by someone other than the developer");
        if (release.CustomerNotifiedAt is null) missing.Add("customer notified");
        if (!release.RollbackTested) missing.Add("rollback plan tested");
        if (release.DocumentationRef.Length is 0) missing.Add("documentation reference");
        var steps = await db.WorkflowEvents.Where(e => e.ItemId == release.ItemId).Select(e => e.Kind).ToListAsync();
        if (!steps.Contains(WorkflowKinds.PreProduction)) missing.Add("pre-production testing recorded");
        if (!steps.Contains(WorkflowKinds.UserAcceptance)) missing.Add("user acceptance recorded");
        if (missing.Count > 0)
            return Results.BadRequest(new { error = "This release is not ready.", missing });

        var item = await db.Items.FirstAsync(i => i.Id == release.ItemId);
        var now = DateTimeOffset.UtcNow;
        WorkEndpoints.Record(db, item, WorkflowKinds.MovedToProduction, me!.Id, now, $"Released (release {id})");
        WorkEndpoints.ApplyStep(item, WorkflowKinds.MovedToProduction, now);
        await TimerEndpoints.StopRunning(db, item.Id, now, "Released to production");
        release.ReleasedBy = me.Id;
        release.ReleasedAt = now;
        Common.Audit(db, ctx, me.Id, "release.released", "release", id.ToString(), item.Title);
        await db.SaveChangesAsync();
        return Results.Ok(new { ok = true, releasedAt = now });
    }

    private static async Task<IResult> PostCheck(Guid id, PostCheckBody req, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.EditWork);
        if (deny is not null) return deny;

        var release = await db.Releases.FirstOrDefaultAsync(r => r.Id == id);
        if (release is not null && await SelfScope.HidesItem(db, me!, release.ItemId)) return Results.NotFound();
        if (release is null) return Results.NotFound();
        if (release.ReleasedAt is null) return Results.BadRequest(new { error = "Check after the release has gone to production." });
        var note = (req.Note ?? "").Trim();
        if (note.Length > 2000) return Results.BadRequest(new { error = "The post-production note is too long." });

        release.PostCheckedBy = me!.Id;
        release.PostCheckedAt = DateTimeOffset.UtcNow;
        release.PostCheckNote = note;
        Common.Audit(db, ctx, me.Id, "release.post-checked", "release", id.ToString(), "Post-production check");
        await db.SaveChangesAsync();
        return Results.Ok(new { ok = true });
    }

    public static object View(Release r, IReadOnlyDictionary<Guid, string> people) => new
    {
        r.Id, r.ItemId, r.DocumentationRef, r.RollbackPlan, r.RollbackTested,
        r.DbUpdateFirst, r.RunsOnLinux, r.FrontendFeatures, r.ProjectFeatures, r.ClientChanges, r.ThirdPartyIntegrations,
        requestedBy = people.GetValueOrDefault(r.RequestedBy, "Former member"), r.RequestedAt,
        r.CustomerNotice, r.CustomerNotifiedAt,
        approvedBy = r.ApprovedBy is { } a ? people.GetValueOrDefault(a, "") : "", r.ApprovedAt,
        releasedBy = r.ReleasedBy is { } rb ? people.GetValueOrDefault(rb, "") : "", r.ReleasedAt,
        postCheckedBy = r.PostCheckedBy is { } pc ? people.GetValueOrDefault(pc, "") : "", r.PostCheckedAt, r.PostCheckNote,
        stage = r.ReleasedAt is null ? (r.ApprovedAt is null ? "awaiting-approval" : "ready-to-release")
            : r.PostCheckedAt is null ? "awaiting-post-check" : "complete",
    };
}

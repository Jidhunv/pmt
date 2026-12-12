using DailyTracker.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace DailyTracker.Api.Endpoints;

// What surrounds an item: its history stage by stage, the files attached to it, and keeping it aside.
public static class ItemRecordEndpoints
{
    public const int MaxFileBytes = 3 * 1024 * 1024;
    public const int MaxFilesPerItem = 10;

    // Only these types are accepted. Files are always sent back as a download, never opened by the browser as a page.
    private static readonly HashSet<string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".gif", ".webp", ".pdf", ".txt", ".csv", ".log", ".docx", ".xlsx", ".pptx",
    };

    public sealed record HoldRequest(bool? Hold, string? Reason);

    public static void MapItemRecordEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api").RequireAuthorization();
        api.MapGet("/items/{id:guid}/history", History);
        api.MapGet("/projects/{id:guid}/stage-history", StageHistory);
        api.MapPost("/items/{id:guid}/hold", Hold);
        api.MapGet("/items/{id:guid}/attachments", ListFiles);
        api.MapPost("/items/{id:guid}/attachments", AddFile);
        api.MapGet("/attachments/{id:guid}", GetFile);
        api.MapDelete("/attachments/{id:guid}", RemoveFile);
    }

    // ---------- History ----------

    private static async Task<IResult> History(Guid id, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.ViewTeam);
        if (deny is not null) return deny;
        if (await SelfScope.HidesItem(db, me!, id)) return Results.NotFound();
        var item = await db.Items.FirstOrDefaultAsync(i => i.Id == id);
        if (item is null) return Results.NotFound();

        var names = await db.Users.ToDictionaryAsync(u => u.Id, u => u.Name);
        string Who(Guid? u) => u is { } x ? names.GetValueOrDefault(x, "Former member") : "";
        var changes = await db.ItemChanges.Where(c => c.ItemId == id).OrderBy(c => c.At).ThenBy(c => c.Id).ToListAsync();

        string Show(ItemChange c, string value) => c.Kind switch
        {
            ChangeKinds.Assigned or ChangeKinds.Unassigned => Guid.TryParse(value, out var u) ? Who(u) : "",
            ChangeKinds.Created or ChangeKinds.Moved or ChangeKinds.SentBack => value.Length == 0 ? "" : LifecycleEndpoints.StatusLabel(value),
            _ => value,
        };

        // How long the item has spent in each stage, over every visit. A visit ends when it moves to another stage.
        // Items older than this record start with the first move that was recorded.
        var now = DateTimeOffset.UtcNow;
        var moves = changes.Where(c => c.Kind is ChangeKinds.Created or ChangeKinds.Moved or ChangeKinds.SentBack).ToList();
        var visits = moves.Select((m, i) => (m.Stage, Minutes: ((i + 1 < moves.Count ? moves[i + 1].At : now) - m.At).TotalMinutes)).ToList();

        // What was recorded before this history existed, so older items do not look empty.
        var since = changes.Count > 0 ? changes[0].At : now;
        var steps = changes.Any(c => c.Kind == ChangeKinds.Created) ? []
            : await db.WorkflowEvents.Where(e => e.ItemId == id && e.At < since).ToListAsync();

        return Results.Ok(new
        {
            stages = ItemStatus.All.Select(s => new
            {
                key = s,
                label = LifecycleEndpoints.StatusLabel(s),
                current = item.Status == s,
                visits = visits.Count(v => v.Stage == s),
                minutes = Math.Round(visits.Where(v => v.Stage == s).Sum(v => v.Minutes)),
            }),
            changes = changes.AsEnumerable().Reverse().Select(c => new
            {
                c.At, who = Who(c.ActorId), c.Stage, c.Kind, from = Show(c, c.From), to = Show(c, c.To), c.Note,
            }),
            earlier = steps.OrderByDescending(e => e.At).Select(e => new
            {
                e.At, who = Who(e.ActorId), what = WorkflowKinds.Labels.GetValueOrDefault(e.Kind, e.Kind), e.Note,
            }),
        });
    }

    // What recently came into and left one stage of a project's board, newest first.
    private static async Task<IResult> StageHistory(Guid id, string? stage, HttpContext ctx, AppDbContext db)
    {
        var (_, deny) = await Common.Require(ctx, db, Perm.ViewTeam);
        if (deny is not null) return deny;
        if (stage is null || !ItemStatus.All.Contains(stage)) return Results.BadRequest(new { error = "Unknown stage." });

        string[] kinds = [ChangeKinds.Created, ChangeKinds.Moved, ChangeKinds.SentBack];
        // Where an item came from is encrypted, so leaving the stage is matched after loading.
        var recent = await (from c in db.ItemChanges
                            join i in db.Items on c.ItemId equals i.Id
                            where i.ProjectId == id && kinds.Contains(c.Kind)
                            orderby c.At descending
                            select new { c, i.Title }).Take(500).ToListAsync();
        var names = await db.Users.ToDictionaryAsync(u => u.Id, u => u.Name);
        return Results.Ok(new
        {
            rows = recent.Where(r => r.c.Stage == stage || r.c.From == stage).Take(50).Select(r => new
            {
                r.c.At, r.c.ItemId, r.Title, r.c.Kind, r.c.Note,
                entered = r.c.Stage == stage,
                from = r.c.From.Length == 0 ? "" : LifecycleEndpoints.StatusLabel(r.c.From),
                to = LifecycleEndpoints.StatusLabel(r.c.To),
                who = r.c.ActorId is { } a ? names.GetValueOrDefault(a, "Former member") : "",
            }),
        });
    }

    // ---------- Kept aside ----------

    private static async Task<IResult> Hold(Guid id, HoldRequest req, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.EditWork);
        if (deny is not null) return deny;
        if (await SelfScope.HidesItem(db, me!, id)) return Results.NotFound();
        var item = await db.Items.FirstOrDefaultAsync(i => i.Id == id);
        if (item is null) return Results.NotFound();

        var now = DateTimeOffset.UtcNow;
        if (req.Hold == false)
        {
            item.OnHoldSince = null;
            item.HoldReason = "";
        }
        else
        {
            if (ItemStatus.IsResolved(item.Status)) return Results.BadRequest(new { error = "This work is already finished." });
            var reason = (req.Reason ?? "").Trim();
            if (reason.Length is 0 or > 2000) return Results.BadRequest(new { error = "Write why this is being kept aside." });
            item.OnHoldSince ??= now;
            item.HoldReason = reason;
            await TimerEndpoints.StopRunning(db, id, now, "Kept aside");
        }
        item.UpdatedAt = now;
        Common.Audit(db, ctx, me!.Id, req.Hold == false ? "item.resumed" : "item.held", "item", id.ToString());
        await db.SaveChangesAsync();
        return Results.Ok(new { ok = true });
    }

    // ---------- Attachments ----------

    private static async Task<IResult> ListFiles(Guid id, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.ViewTeam);
        if (deny is not null) return deny;
        if (await SelfScope.HidesItem(db, me!, id)) return Results.NotFound();
        if (!await db.Items.AnyAsync(i => i.Id == id)) return Results.NotFound();

        var manager = await Common.HasPermission(db, me!, Perm.ManageProjects);
        var names = await db.Users.ToDictionaryAsync(u => u.Id, u => u.Name);
        // The content is left out of the query: it is only read when someone opens the file.
        var files = await db.Attachments.Where(a => a.ItemId == id).OrderBy(a => a.UploadedAt)
            .Select(a => new { a.Id, a.FileName, a.Size, a.UploadedBy, a.UploadedAt }).ToListAsync();
        return Results.Ok(new
        {
            files = files.Select(f => new
            {
                f.Id, f.FileName, f.Size, f.UploadedAt, by = names.GetValueOrDefault(f.UploadedBy, "Former member"),
                canRemove = manager || f.UploadedBy == me!.Id,
            }),
        });
    }

    // The file is the raw request body, and its name is in the query string.
    private static async Task<IResult> AddFile(Guid id, string? name, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.EditWork);
        if (deny is not null) return deny;
        if (await SelfScope.HidesItem(db, me!, id)) return Results.NotFound();
        if (!await db.Items.AnyAsync(i => i.Id == id)) return Results.NotFound();

        var fileName = CleanName(name);
        if (fileName.Length is 0 or > 200) return Results.BadRequest(new { error = "The file needs a name of up to 200 characters." });
        if (!AllowedExtensions.Contains(Path.GetExtension(fileName)))
            return Results.BadRequest(new { error = "Attach an image, PDF, text, CSV, Word, Excel or PowerPoint file." });
        if (await db.Attachments.CountAsync(a => a.ItemId == id) >= MaxFilesPerItem)
            return Results.BadRequest(new { error = $"An item can have up to {MaxFilesPerItem} files." });
        var data = await Common.ReadBody(ctx.Request, MaxFileBytes);
        if (data is null) return Results.BadRequest(new { error = $"The file must be between 1 byte and {MaxFileBytes / (1024 * 1024)} MB." });

        var file = new ItemAttachment
        {
            Id = Guid.NewGuid(), ItemId = id, FileName = fileName, Size = data.Length, Data = data,
            UploadedBy = me!.Id, UploadedAt = DateTimeOffset.UtcNow,
        };
        db.Attachments.Add(file);
        Common.Audit(db, ctx, me.Id, "attachment.added", "item", id.ToString(), $"{data.Length} bytes");
        await db.SaveChangesAsync();
        return Results.Created((string?)null, new { file.Id });
    }

    private static string CleanName(string? name)
    {
        var last = (name ?? "").Split('/', '\\')[^1];
        return new string(last.Where(c => !char.IsControl(c)).ToArray()).Trim();
    }

    private static async Task<IResult> GetFile(Guid id, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.ViewTeam);
        if (deny is not null) return deny;
        var file = await db.Attachments.AsNoTracking().FirstOrDefaultAsync(a => a.Id == id);
        if (file is not null && await SelfScope.HidesItem(db, me!, file.ItemId)) return Results.NotFound();
        return file is null ? Results.NotFound() : Results.File(file.Data, "application/octet-stream", file.FileName);
    }

    private static async Task<IResult> RemoveFile(Guid id, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.EditWork);
        if (deny is not null) return deny;
        var file = await db.Attachments.FirstOrDefaultAsync(a => a.Id == id);
        if (file is null) return Results.NotFound();
        if (await SelfScope.HidesItem(db, me!, file.ItemId)) return Results.NotFound();
        if (file.UploadedBy != me!.Id && !await Common.HasPermission(db, me, Perm.ManageProjects))
            return Results.Json(new { error = "Only the person who added this file, or a project manager, can remove it." }, statusCode: 403);

        db.Attachments.Remove(file);
        Common.Audit(db, ctx, me.Id, "attachment.removed", "item", file.ItemId.ToString());
        await db.SaveChangesAsync();
        return Results.Ok(new { ok = true });
    }
}

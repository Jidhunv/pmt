using DailyTracker.Api.Config;
using DailyTracker.Api.Data;
using DailyTracker.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace DailyTracker.Api.Endpoints;

// Features, bugs and enhancements raised in bulk from an Excel template.
// An import is all or nothing: every row is checked first, and one bad row saves nothing.
public static class ItemImportEndpoints
{
    public sealed record RowError(int Row, string Column, string Message);

    public static void MapItemImportEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api").RequireAuthorization();
        api.MapGet("/items/template", Template);
        api.MapPost("/items/import", Import);
    }

    private static async Task<IResult> Template(string? format, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.EditWork);
        if (deny is not null) return deny;
        if (format == "csv") return Results.File(ItemSheet.BuildCsvTemplate(), ItemSheet.CsvContentType, "items-template.csv");

        var lookups = await Lookups.LoadAsync(db, me!);
        var choices = new ItemSheet.Choices(
            lookups.Projects.Select(p => p.Name).Distinct().Order().ToList(),
            lookups.Features.Select(f => f.Title).Distinct().Order().ToList(),
            lookups.Stages.Select(s => s.Name).Distinct().ToList(),
            lookups.Sprints.Select(s => s.Name).Distinct().Order().ToList(),
            lookups.People.OrderBy(p => p.Name).Select(p => new ItemSheet.Person(p.Name, p.Username)).ToList());

        return Results.File(ItemSheet.BuildTemplate(choices), ItemSheet.ContentType, "items-template.xlsx");
    }

    // The file is the raw request body. Authentication is a bearer token, so there is no form to forge.
    private static async Task<IResult> Import(string? format, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.EditWork);
        if (deny is not null) return deny;

        var file = await ReadBody(ctx.Request);
        if (file is null)
            return Results.BadRequest(new { error = $"The file must be between 1 byte and {ItemSheet.MaxUploadBytes / (1024 * 1024)} MB." });

        List<ItemSheet.Row> rows;
        try { rows = format == "csv" ? ItemSheet.ReadCsv(file) : ItemSheet.Read(file); }
        catch (ItemSheet.UnreadableSheet e) { return Results.BadRequest(new { error = e.Message }); }
        if (rows.Count == 0) return Results.BadRequest(new { error = "The Items sheet has no rows to import." });

        var lookups = await Lookups.LoadAsync(db, me!);
        var canAssign = await Common.HasPermission(db, me!, Perm.AssignTasks);
        var errors = new List<RowError>();
        var plans = Plan(rows, lookups, me!.Id, canAssign, errors);
        if (errors.Count > 0)
            return Results.BadRequest(new { error = $"Nothing was imported. {errors.Count} problem(s) to fix.", rows = errors });

        var now = DateTimeOffset.UtcNow;
        foreach (var (item, assignees) in plans)
        {
            item.CreatedBy = me.Id;
            item.CreatedAt = now;
            item.UpdatedAt = now;
            db.Items.Add(item);
            foreach (var userId in assignees) WorkEndpoints.AddAssignee(db, item, userId, me.Id, now);
            WorkEndpoints.Record(db, item, WorkflowKinds.Assigned, me.Id, now, "Imported from a spreadsheet");
        }

        var counts = plans.GroupBy(p => p.Item.Type).ToDictionary(g => g.Key, g => g.Count());
        Common.Audit(db, ctx, me.Id, "items.imported", "item", "", string.Join(", ", counts.Select(c => $"{c.Value} {c.Key}")));
        await db.SaveChangesAsync();

        return Results.Ok(new
        {
            created = plans.Count,
            features = counts.GetValueOrDefault(ItemTypes.Feature),
            bugs = counts.GetValueOrDefault(ItemTypes.Bug),
            enhancements = counts.GetValueOrDefault(ItemTypes.Enhancement),
            announcements = counts.GetValueOrDefault(ItemTypes.Announcement),
        });
    }

    private static async Task<byte[]?> ReadBody(HttpRequest request)
    {
        if (request.ContentLength > ItemSheet.MaxUploadBytes) return null;
        using var body = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = await request.Body.ReadAsync(buffer)) > 0)
        {
            if (body.Length + read > ItemSheet.MaxUploadBytes) return null;
            body.Write(buffer, 0, read);
        }
        return body.Length == 0 ? null : body.ToArray();
    }

    // ---------- What the rows can refer to ----------

    private sealed record ProjectRef(Guid Id, string Name);
    private sealed record FeatureRef(Guid Id, Guid? ProjectId, string Title);
    private sealed record ExistingRef(string Type, Guid? ProjectId, string Title);
    private sealed record StageRef(Guid Id, Guid ProjectId, string Name);
    private sealed record SprintRef(Guid Id, Guid ProjectId, string Name);
    private sealed record PersonRef(Guid Id, string Name, string Username);

    private sealed record Lookups(
        List<ProjectRef> Projects, List<FeatureRef> Features, List<ExistingRef> Existing,
        List<StageRef> Stages, List<SprintRef> Sprints, List<PersonRef> People)
    {
        public static async Task<Lookups> LoadAsync(AppDbContext db, AppUser me)
        {
            var visible = await Common.VisibleProjectIds(db, me).ToListAsync();
            var projects = await db.Projects.Where(p => visible.Contains(p.Id)).ToListAsync();
            // Titles are encrypted, so matching happens here rather than in the database.
            var items = await db.Items.Where(i => i.ProjectId != null && visible.Contains(i.ProjectId.Value)).ToListAsync();
            var stages = await db.Stages.Where(s => visible.Contains(s.ProjectId)).OrderBy(s => s.Order).ToListAsync();
            var sprints = await db.Sprints.Where(s => visible.Contains(s.ProjectId) && s.Status != SprintStatus.Closed).ToListAsync();
            var people = await db.Users.Where(u => u.IsActive && u.Role != BuiltInRoles.Customer).ToListAsync();

            return new Lookups(
                projects.Select(p => new ProjectRef(p.Id, p.Name)).ToList(),
                items.Where(i => i.Type == ItemTypes.Feature).Select(i => new FeatureRef(i.Id, i.ProjectId, i.Title)).ToList(),
                items.Select(i => new ExistingRef(i.Type, i.ProjectId, i.Title)).ToList(),
                stages.Select(s => new StageRef(s.Id, s.ProjectId, StageTemplates.FindStage(s.Key)?.Name ?? s.Key)).ToList(),
                sprints.Select(s => new SprintRef(s.Id, s.ProjectId, s.Name)).ToList(),
                people.Select(p => new PersonRef(p.Id, p.Name, p.Username)).ToList());
        }
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    // ---------- Checking the rows ----------

    private static List<(WorkItem Item, List<Guid> Assignees)> Plan(
        List<ItemSheet.Row> rows, Lookups lookups, Guid me, bool canAssign, List<RowError> errors)
    {
        var plans = new List<(WorkItem Item, List<Guid> Assignees)>();
        var features = lookups.Features.ToList();
        var seen = new HashSet<(string Type, Guid Project, string Title)>();

        // Features first, so a bug can name a feature wherever it sits in the sheet.
        var ordered = rows.OrderBy(r => Same(r[ItemSheet.Type], "Feature") ? 0 : 1).ThenBy(r => r.Number);
        foreach (var row in ordered)
        {
            void Fail(string column, string message) => errors.Add(new RowError(row.Number, column, message));
            void Require(string column)
            {
                if (row[column].Length == 0) Fail(column, "This is required.");
            }

            var type = row[ItemSheet.Type].ToLowerInvariant();
            if (row[ItemSheet.Type].Length == 0) Fail(ItemSheet.Type, "This is required.");
            else if (type is not (ItemTypes.Feature or ItemTypes.Bug or ItemTypes.Enhancement or ItemTypes.Announcement))
                Fail(ItemSheet.Type, "Must be Feature, Bug, Enhancement or Announcement.");
            var isBug = type == ItemTypes.Bug;

            Require(ItemSheet.Title);
            Require(ItemSheet.Reason);
            Require(ItemSheet.FixNeeded);
            if (isBug)
            {
                Require(ItemSheet.Feature);
                Require(ItemSheet.Severity);
                Require(ItemSheet.StepsToReproduce);
                Require(ItemSheet.ExpectedResult);
                Require(ItemSheet.ActualResult);
            }
            else if (type is ItemTypes.Feature or ItemTypes.Enhancement or ItemTypes.Announcement)
            {
                Require(ItemSheet.BusinessCase);
            }

            var title = row[ItemSheet.Title];
            if (title.Length > Common.MaxTitle) Fail(ItemSheet.Title, $"Up to {Common.MaxTitle} characters.");
            foreach (var column in ItemSheet.Columns.Where(c => c.Header != ItemSheet.Title))
                if (row[column.Header].Length > Common.MaxText) Fail(column.Header, $"Up to {Common.MaxText} characters.");

            var severity = row[ItemSheet.Severity].ToLowerInvariant();
            if (severity.Length > 0 && !isBug) Fail(ItemSheet.Severity, "Only bugs have a severity.");
            else if (severity.Length > 0 && !Severities.All.Contains(severity)) Fail(ItemSheet.Severity, "Must be Low, Medium, High or Critical.");

            var priority = row[ItemSheet.Priority].ToLowerInvariant();
            if (priority.Length > 0 && !ItemPriorities.All.Contains(priority)) Fail(ItemSheet.Priority, "Must be Low, Medium, High or Urgent.");

            var client = row[ItemSheet.RequestedByClient].ToLowerInvariant();
            if (client is not ("" or "yes" or "no")) Fail(ItemSheet.RequestedByClient, "Must be Yes or No.");

            int? points = null;
            if (row[ItemSheet.StoryPoints].Length > 0)
            {
                if (int.TryParse(row[ItemSheet.StoryPoints], out var p) && p is >= 0 and <= 100) points = p;
                else Fail(ItemSheet.StoryPoints, "Must be a whole number from 0 to 100.");
            }

            if (!Common.TryParseOptionalDate(row[ItemSheet.StartDate], out var start)) Fail(ItemSheet.StartDate, "Enter a real date, for example 2026-11-30.");
            if (!Common.TryParseOptionalDate(row[ItemSheet.DueDate], out var due)) Fail(ItemSheet.DueDate, "Enter a real date, for example 2026-11-30.");
            if (start is { } s && due is { } d && d < s) Fail(ItemSheet.DueDate, "The due date is before the start date.");

            // Everything below is found by name inside the row's project, so the project has to resolve first.
            Guid? projectId = null;
            var projectName = row[ItemSheet.Project];
            var projectMatches = lookups.Projects.Where(p => Same(p.Name, projectName)).ToList();
            if (projectName.Length == 0) Fail(ItemSheet.Project, "This is required.");
            else if (projectMatches.Count == 0) Fail(ItemSheet.Project, "No project has this name.");
            else if (projectMatches.Count > 1) Fail(ItemSheet.Project, "Two projects have this name. Rename one first.");
            else projectId = projectMatches[0].Id;

            Guid? parentId = null;
            Guid? stageId = null;
            Guid? sprintId = null;
            if (projectId is { } project)
            {
                if (title.Length > 0 && !string.IsNullOrEmpty(type))
                {
                    if (lookups.Existing.Any(e => e.Type == type && e.ProjectId == project && Same(e.Title, title)))
                        Fail(ItemSheet.Title, $"This project already has a {type} with this title.");
                    else if (!seen.Add((type, project, title.ToLowerInvariant())))
                        Fail(ItemSheet.Title, $"This {type} is in the sheet twice.");
                }

                var featureName = row[ItemSheet.Feature];
                if (type == ItemTypes.Feature && featureName.Length > 0)
                    Fail(ItemSheet.Feature, "A feature cannot belong to another feature.");
                else if (featureName.Length > 0)
                {
                    var matches = features.Where(f => f.ProjectId == project && Same(f.Title, featureName)).ToList();
                    if (matches.Count == 0) Fail(ItemSheet.Feature, "This project has no feature with this title, and none is added in this sheet.");
                    else if (matches.Count > 1) Fail(ItemSheet.Feature, "Two features on this project have this title.");
                    else parentId = matches[0].Id;
                }

                var stageName = row[ItemSheet.Stage];
                if (stageName.Length > 0)
                {
                    stageId = lookups.Stages.FirstOrDefault(x => x.ProjectId == project && Same(x.Name, stageName))?.Id;
                    if (stageId is null) Fail(ItemSheet.Stage, "This project has no stage with this name.");
                }

                var sprintName = row[ItemSheet.Sprint];
                if (sprintName.Length > 0)
                {
                    var matches = lookups.Sprints.Where(x => x.ProjectId == project && Same(x.Name, sprintName)).ToList();
                    if (matches.Count == 0) Fail(ItemSheet.Sprint, "This project has no open sprint with this name.");
                    else if (matches.Count > 1) Fail(ItemSheet.Sprint, "Two open sprints on this project have this name.");
                    else sprintId = matches[0].Id;
                }
            }

            var assignees = new List<Guid>();
            foreach (var name in row[ItemSheet.Assignees].Split([';', ',', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var byUsername = lookups.People.Where(p => Same(p.Username, name)).ToList();
                var matches = byUsername.Count > 0 ? byUsername : lookups.People.Where(p => Same(p.Name, name)).ToList();
                if (matches.Count == 0) Fail(ItemSheet.Assignees, $"Nobody active is called {name}.");
                else if (matches.Count > 1) Fail(ItemSheet.Assignees, $"More than one person is called {name}. Use the username.");
                else if (matches[0].Id != me && !canAssign) Fail(ItemSheet.Assignees, "Your role cannot assign work to other people.");
                else if (!assignees.Contains(matches[0].Id)) assignees.Add(matches[0].Id);
            }

            var item = new WorkItem
            {
                Id = Guid.NewGuid(),
                Type = type,
                Title = title,
                Description = row[ItemSheet.Description],
                Reason = row[ItemSheet.Reason],
                FixNeeded = row[ItemSheet.FixNeeded],
                BusinessCase = row[ItemSheet.BusinessCase],
                AcceptanceCriteria = row[ItemSheet.AcceptanceCriteria],
                StepsToReproduce = row[ItemSheet.StepsToReproduce],
                ExpectedResult = row[ItemSheet.ExpectedResult],
                ActualResult = row[ItemSheet.ActualResult],
                Environment = row[ItemSheet.Environment],
                Priority = priority.Length == 0 ? null : priority,
                Severity = isBug && severity.Length > 0 ? severity : null,
                ProjectId = projectId,
                ParentId = parentId,
                StageId = stageId,
                SprintId = sprintId,
                StoryPoints = points,
                StartDate = start,
                DueDate = due,
                Source = client == "yes" ? "client" : "team",
                Status = ItemStatus.Open,
            };
            plans.Add((item, assignees));
            if (type == ItemTypes.Feature && projectId is not null) features.Add(new FeatureRef(item.Id, projectId, title));
        }

        errors.Sort((a, b) => a.Row.CompareTo(b.Row));
        return plans;
    }
}

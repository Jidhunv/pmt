using DailyTracker.Api.Config;
using DailyTracker.Api.Data;
using DailyTracker.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace DailyTracker.Api.Endpoints;

// The product list, test cases with tester results and comment threads, dated reminders,
// the reminders that are due for each person, and the workflow check for a project.
public static class DeliveryEndpoints
{
    public sealed record ProductRequest(string? Name, string? Description);
    public sealed record TestRequest(string? Title, string? Steps, string? Expected, Guid? ItemId);
    public sealed record ResultRequest(string? Status, string? Note);
    public sealed record CommentRequest(string? Text, Guid? ParentId);
    public sealed record ReminderRequest(string? Title, string? Kind, string? DueAt, Guid? OwnerId, Guid? ClientId);
    public sealed record ReminderUpdateRequest(bool? Done, string? DueAt, string? Title);

    private const int DueSoonDays = 14;

    // NotApplicable: there is no data for the check yet (no bugs, no milestones). It is shown as such, and does not block the project.
    private sealed record WorkflowCheck(string Label, bool Ok, string Detail, bool NotApplicable = false);

    public static void MapDeliveryEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api").RequireAuthorization();

        api.MapGet("/products", ListProducts);
        api.MapPost("/products", CreateProduct);
        api.MapPatch("/products/{id:guid}", UpdateProduct);

        api.MapGet("/projects/{id:guid}/tests", ListTests);
        api.MapPost("/projects/{id:guid}/tests", CreateTest);
        api.MapPost("/tests/{id:guid}/result", RecordResult);
        api.MapGet("/items/{id:guid}/test-cases", ListItemTests);
        api.MapPatch("/tests/{id:guid}", UpdateTest);
        api.MapDelete("/tests/{id:guid}", DeleteTest);
        api.MapGet("/tests/{id:guid}/comments", ListComments);
        api.MapPost("/tests/{id:guid}/comments", AddComment);

        api.MapGet("/projects/{id:guid}/reminders", ListReminders);
        api.MapPost("/projects/{id:guid}/reminders", AddReminder);
        api.MapPatch("/reminders/{id:guid}", UpdateReminder);
        api.MapDelete("/reminders/{id:guid}", DeleteReminder);
        api.MapGet("/reminders/mine", MyReminders);

        api.MapGet("/projects/{id:guid}/workflow", Workflow);
        api.MapGet("/projects/{id:guid}/feature-summary", FeatureSummary);
    }

    // A summary of what the project is building: each feature with its bugs and enhancements, and its status.
    private static async Task<IResult> FeatureSummary(Guid id, HttpContext ctx, AppDbContext db)
    {
        var (_, deny) = await Common.Require(ctx, db, Perm.ViewTeam);
        if (deny is not null) return deny;
        var items = await db.Items.Where(i => i.ProjectId == id).ToListAsync();
        var features = items.Where(i => i.Type == ItemTypes.Feature).OrderBy(i => i.Title).ToList();
        var bugs = items.Where(i => i.Type == ItemTypes.Bug).ToList();
        var enhancements = items.Where(i => i.Type == ItemTypes.Enhancement).ToList();
        return Results.Ok(new
        {
            totals = new
            {
                features = features.Count,
                featuresDone = features.Count(f => ItemStatus.IsResolved(f.Status)),
                enhancements = enhancements.Count,
                enhancementsDone = enhancements.Count(e => ItemStatus.IsResolved(e.Status)),
                bugs = bugs.Count,
                bugsOpen = bugs.Count(b => !ItemStatus.IsResolved(b.Status)),
            },
            features = features.Select(f =>
            {
                var own = bugs.Where(b => b.ParentId == f.Id).ToList();
                var enh = enhancements.Where(e => e.ParentId == f.Id).ToList();
                return new
                {
                    f.Id, f.Title, f.Status, f.Description,
                    bugs = own.Count,
                    bugsOpen = own.Count(b => !ItemStatus.IsResolved(b.Status)),
                    enhancements = enh.Count,
                    progress = Calc.FeatureProgress(own.Count + enh.Count,
                        own.Count(b => ItemStatus.IsResolved(b.Status)) + enh.Count(e => ItemStatus.IsResolved(e.Status))),
                };
            }),
        });
    }

    // ---------- Products ----------

    private static async Task<IResult> ListProducts(HttpContext ctx, AppDbContext db)
    {
        var (_, deny) = await Common.Require(ctx, db, Perm.ViewTeam);
        if (deny is not null) return deny;
        var products = await db.Products.OrderBy(p => p.Name).ToListAsync();
        var projects = await db.Projects.Where(p => p.ProductId != null).ToListAsync();
        var links = await db.ClientProjects.ToListAsync();
        var clientNames = await db.Clients.ToDictionaryAsync(c => c.Id, c => c.Name);

        // The clients using a product are worked out from its projects: product -> project -> linked client.
        return Results.Ok(new
        {
            products = products.Select(p =>
            {
                var mine = projects.Where(x => x.ProductId == p.Id).ToList();
                return new
                {
                    p.Id, p.Name, p.Description,
                    projects = mine.Count,
                    projectList = mine.Select(x => new
                    {
                        x.Id, x.Name, deadline = x.Deadline,
                        clients = links.Where(l => l.ProjectId == x.Id)
                            .Select(l => new { id = l.ClientId, name = clientNames.GetValueOrDefault(l.ClientId, "") }),
                    }),
                    clients = mine.SelectMany(x => links.Where(l => l.ProjectId == x.Id).Select(l => l.ClientId))
                        .Distinct()
                        .Select(cid => new { id = cid, name = clientNames.GetValueOrDefault(cid, "") })
                        .OrderBy(c => c.name),
                };
            }),
        });
    }

    private static async Task<IResult> CreateProduct(ProductRequest req, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.ManageProjects);
        if (deny is not null) return deny;
        var name = (req.Name ?? "").Trim();
        if (name.Length is 0 or > 160) return Results.BadRequest(new { error = "Product name is required (up to 160 characters)." });
        if (await db.Products.AnyAsync(p => p.Name.ToLower() == name.ToLower())) return Results.Conflict(new { error = "That product is already on the list." });
        var product = new Product { Id = Guid.NewGuid(), Name = name, Description = (req.Description ?? "").Trim(), CreatedAt = DateTimeOffset.UtcNow };
        db.Products.Add(product);
        Common.Audit(db, ctx, me!.Id, "product.created", "product", product.Id.ToString(), name);
        await db.SaveChangesAsync();
        return Results.Created((string?)null, new { product.Id, product.Name });
    }

    private static async Task<IResult> UpdateProduct(Guid id, ProductRequest req, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.ManageProjects);
        if (deny is not null) return deny;
        var product = await db.Products.FirstOrDefaultAsync(p => p.Id == id);
        if (product is null) return Results.NotFound();
        if (req.Name is not null)
        {
            var name = req.Name.Trim();
            if (name.Length is 0 or > 160) return Results.BadRequest(new { error = "Product name is required." });
            if (await db.Products.AnyAsync(p => p.Id != id && p.Name.ToLower() == name.ToLower()))
                return Results.Conflict(new { error = "Another product already has that name." });
            product.Name = name;
        }
        if (req.Description is not null) product.Description = req.Description.Trim();
        Common.Audit(db, ctx, me!.Id, "product.updated", "product", id.ToString());
        await db.SaveChangesAsync();
        return Results.Ok(new { ok = true });
    }

    // ---------- Test cases ----------

    private static async Task<IResult> ListTests(Guid id, HttpContext ctx, AppDbContext db)
    {
        var (_, deny) = await Common.Require(ctx, db, Perm.ViewTeam);
        if (deny is not null) return deny;
        var tests = await db.TestCases.Where(t => t.ProjectId == id).OrderBy(t => t.CreatedAt).ToListAsync();
        var counts = await db.TestComments.Where(c => tests.Select(t => t.Id).Contains(c.TestCaseId))
            .GroupBy(c => c.TestCaseId).Select(g => new { g.Key, Count = g.Count() }).ToListAsync();
        var people = await db.Users.ToDictionaryAsync(u => u.Id, u => u.Name);
        var items = await db.Items.ToDictionaryAsync(i => i.Id, i => i.Title);
        return Results.Ok(new
        {
            summary = new
            {
                total = tests.Count,
                passed = tests.Count(t => t.Status == TestStatus.Pass),
                failed = tests.Count(t => t.Status == TestStatus.Fail),
                blocked = tests.Count(t => t.Status == TestStatus.Blocked),
                notRun = tests.Count(t => t.Status == TestStatus.NotRun),
            },
            tests = tests.Select(t => new
            {
                t.Id, t.Title, t.Steps, t.Expected, t.Status, t.ItemId,
                item = t.ItemId is { } i ? items.GetValueOrDefault(i, "") : "",
                tester = t.TestedBy is { } tb ? people.GetValueOrDefault(tb, "") : "",
                t.TestedAt,
                comments = counts.FirstOrDefault(c => c.Key == t.Id)?.Count ?? 0,
            }),
        });
    }

    private static async Task<IResult> CreateTest(Guid id, TestRequest req, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.EditWork);
        if (deny is not null) return deny;
        if (!await db.Projects.AnyAsync(p => p.Id == id)) return Results.NotFound();
        var title = (req.Title ?? "").Trim();
        if (title.Length is 0 or > 200) return Results.BadRequest(new { error = "Test case title is required (up to 200 characters)." });
        var steps = (req.Steps ?? "").Trim();
        var expected = (req.Expected ?? "").Trim();
        if (steps.Length > Common.MaxText || expected.Length > Common.MaxText) return Results.BadRequest(new { error = "Steps or expected result is too long." });
        if (req.ItemId is { } item && !await db.Items.AnyAsync(i => i.Id == item && i.ProjectId == id))
            return Results.BadRequest(new { error = "That feature, bug or enhancement is not on this project." });
        var test = new TestCase
        {
            Id = Guid.NewGuid(), ProjectId = id, ItemId = req.ItemId, Title = title, Steps = steps, Expected = expected,
            Status = TestStatus.NotRun, CreatedBy = me!.Id, CreatedAt = DateTimeOffset.UtcNow,
        };
        db.TestCases.Add(test);
        Common.Audit(db, ctx, me.Id, "test.created", "project", id.ToString(), title);
        await db.SaveChangesAsync();
        return Results.Created((string?)null, new { test.Id });
    }

    // The tester records the outcome. The outcome is also posted to the thread, so the history reads as one conversation.
    private static async Task<IResult> RecordResult(Guid id, ResultRequest req, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.EditWork);
        if (deny is not null) return deny;
        var test = await db.TestCases.FirstOrDefaultAsync(t => t.Id == id);
        if (test is null) return Results.NotFound();
        if (req.Status is null || !TestStatus.All.Contains(req.Status) || req.Status == TestStatus.NotRun)
            return Results.BadRequest(new { error = "Choose pass, fail or blocked." });
        var note = (req.Note ?? "").Trim();
        if (note.Length > Common.MaxText) return Results.BadRequest(new { error = "The note is too long." });
        if (req.Status is TestStatus.Fail or TestStatus.Blocked && note.Length is 0)
            return Results.BadRequest(new { error = "Say what went wrong, so the developer can act on it." });

        test.Status = req.Status;
        test.TestedBy = me!.Id;
        test.TestedAt = DateTimeOffset.UtcNow;
        db.TestComments.Add(new TestComment
        {
            Id = Guid.NewGuid(), TestCaseId = id, UserId = me.Id, CreatedAt = DateTimeOffset.UtcNow,
            Text = $"Result: {req.Status}." + (note.Length > 0 ? " " + note : ""),
        });
        Common.Audit(db, ctx, me.Id, "test.result", "project", test.ProjectId.ToString(), $"{test.Title}: {req.Status}");
        await db.SaveChangesAsync();
        return Results.Ok(new { ok = true });
    }

    // The test cases of one feature, bug, enhancement or task: the developer's, the AI's and the testers' together.
    private static async Task<IResult> ListItemTests(Guid id, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.ViewTeam);
        if (deny is not null) return deny;
        if (await SelfScope.HidesItem(db, me!, id)) return Results.NotFound();
        var tests = await db.TestCases.Where(t => t.ItemId == id).OrderBy(t => t.CreatedAt).ToListAsync();
        var people = await db.Users.ToDictionaryAsync(u => u.Id, u => u.Name);
        return Results.Ok(new
        {
            summary = new
            {
                total = tests.Count,
                passed = tests.Count(t => t.Status == TestStatus.Pass),
                failed = tests.Count(t => t.Status == TestStatus.Fail),
                blocked = tests.Count(t => t.Status == TestStatus.Blocked),
                notRun = tests.Count(t => t.Status == TestStatus.NotRun),
            },
            tests = tests.Select(t => new
            {
                t.Id, t.Title, t.Steps, t.Expected, t.Status,
                tester = t.TestedBy is { } tb ? people.GetValueOrDefault(tb, "") : "",
                t.TestedAt,
                addedBy = people.GetValueOrDefault(t.CreatedBy, ""),
                t.CreatedAt,
            }),
        });
    }

    public sealed record TestEditRequest(string? Title, string? Steps, string? Expected);

    // Editing a test case means it has to be run again, so its result is cleared.
    private static async Task<IResult> UpdateTest(Guid id, TestEditRequest req, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.EditWork);
        if (deny is not null) return deny;
        var test = await db.TestCases.FirstOrDefaultAsync(t => t.Id == id);
        if (test is null) return Results.NotFound();
        var title = (req.Title ?? test.Title).Trim();
        var steps = (req.Steps ?? test.Steps).Trim();
        var expected = (req.Expected ?? test.Expected).Trim();
        if (title.Length is 0 or > 200) return Results.BadRequest(new { error = "Test case title is required (up to 200 characters)." });
        if (steps.Length > Common.MaxText || expected.Length > Common.MaxText) return Results.BadRequest(new { error = "Steps or expected result is too long." });

        test.Title = title;
        test.Steps = steps;
        test.Expected = expected;
        test.Status = TestStatus.NotRun;
        test.TestedBy = null;
        test.TestedAt = null;
        Common.Audit(db, ctx, me!.Id, "test.edited", "project", test.ProjectId.ToString(), title);
        await db.SaveChangesAsync();
        return Results.Ok(new { ok = true });
    }

    private static async Task<IResult> DeleteTest(Guid id, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.EditWork);
        if (deny is not null) return deny;
        var test = await db.TestCases.FirstOrDefaultAsync(t => t.Id == id);
        if (test is null) return Results.NotFound();
        db.TestComments.RemoveRange(db.TestComments.Where(c => c.TestCaseId == id));
        db.TestCases.Remove(test);
        Common.Audit(db, ctx, me!.Id, "test.deleted", "project", test.ProjectId.ToString(), test.Title);
        await db.SaveChangesAsync();
        return Results.Ok(new { ok = true });
    }

    private static async Task<IResult> ListComments(Guid id, HttpContext ctx, AppDbContext db)
    {
        var (_, deny) = await Common.Require(ctx, db, Perm.ViewTeam);
        if (deny is not null) return deny;
        var comments = await db.TestComments.Where(c => c.TestCaseId == id).OrderBy(c => c.CreatedAt).ToListAsync();
        var people = await db.Users.ToDictionaryAsync(u => u.Id, u => u.Name);
        return Results.Ok(new
        {
            comments = comments.Select(c => new
            {
                c.Id, c.ParentId, c.Text, c.CreatedAt,
                by = people.GetValueOrDefault(c.UserId, "Former member"),
            }),
        });
    }

    // A post or a reply. A reply must point at a post on the same test case.
    private static async Task<IResult> AddComment(Guid id, CommentRequest req, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.ViewTeam);
        if (deny is not null) return deny;
        if (!await db.TestCases.AnyAsync(t => t.Id == id)) return Results.NotFound();
        var text = (req.Text ?? "").Trim();
        if (text.Length is 0 or > Common.MaxText) return Results.BadRequest(new { error = "Write a comment (up to 5000 characters)." });
        if (req.ParentId is { } parent && !await db.TestComments.AnyAsync(c => c.Id == parent && c.TestCaseId == id))
            return Results.BadRequest(new { error = "That comment is not on this test case." });
        var comment = new TestComment { Id = Guid.NewGuid(), TestCaseId = id, ParentId = req.ParentId, UserId = me!.Id, Text = text, CreatedAt = DateTimeOffset.UtcNow };
        db.TestComments.Add(comment);
        Common.Audit(db, ctx, me.Id, "test.comment", "test", id.ToString(), text.Length > 60 ? text[..60] : text);
        await db.SaveChangesAsync();
        return Results.Created((string?)null, new { comment.Id });
    }

    // ---------- Reminders ----------

    private static async Task<IResult> ListReminders(Guid id, HttpContext ctx, AppDbContext db)
    {
        var (_, deny) = await Common.Require(ctx, db, Perm.ViewTeam);
        if (deny is not null) return deny;
        var reminders = await db.Reminders.Where(r => r.ProjectId == id).OrderBy(r => r.DueAt).ToListAsync();
        var people = await db.Users.ToDictionaryAsync(u => u.Id, u => u.Name);
        var clients = await db.Clients.ToDictionaryAsync(c => c.Id, c => c.Name);
        var now = DateTimeOffset.UtcNow;
        return Results.Ok(new
        {
            reminders = reminders.Select(r => new
            {
                r.Id, r.Title, r.Kind, r.DueAt, r.Done,
                overdue = !r.Done && r.DueAt < now,
                owner = r.OwnerId is { } o ? people.GetValueOrDefault(o, "") : "",
                client = r.ClientId is { } c ? clients.GetValueOrDefault(c, "") : "",
            }),
        });
    }

    private static async Task<IResult> AddReminder(Guid id, ReminderRequest req, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.EditWork);
        if (deny is not null) return deny;
        if (!await db.Projects.AnyAsync(p => p.Id == id)) return Results.NotFound();
        var title = (req.Title ?? "").Trim();
        if (title.Length is 0 or > 200) return Results.BadRequest(new { error = "Reminder title is required (up to 200 characters)." });
        var kind = ReminderKinds.All.Contains(req.Kind) ? req.Kind! : ReminderKinds.Other;
        if (!DateTimeOffset.TryParse(req.DueAt, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AssumeLocal, out var due))
            return Results.BadRequest(new { error = "Choose the date and time for this reminder." });
        if (req.OwnerId is { } owner && !await db.Users.AnyAsync(u => u.Id == owner && u.IsActive && u.Role != BuiltInRoles.Customer))
            return Results.BadRequest(new { error = "The owner must be an active team member." });
        if (req.ClientId is { } client && !await db.Clients.AnyAsync(c => c.Id == client))
            return Results.BadRequest(new { error = "That client does not exist." });

        var reminder = new Reminder
        {
            Id = Guid.NewGuid(), ProjectId = id, ClientId = req.ClientId, Title = title, Kind = kind,
            DueAt = due.ToUniversalTime(), OwnerId = req.OwnerId, CreatedBy = me!.Id, CreatedAt = DateTimeOffset.UtcNow,
        };
        db.Reminders.Add(reminder);
        Common.Audit(db, ctx, me.Id, "reminder.added", "project", id.ToString(), $"{kind}: {title}");
        await db.SaveChangesAsync();
        return Results.Created((string?)null, new { reminder.Id });
    }

    private static async Task<IResult> UpdateReminder(Guid id, ReminderUpdateRequest req, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.EditWork);
        if (deny is not null) return deny;
        var reminder = await db.Reminders.FirstOrDefaultAsync(r => r.Id == id);
        if (reminder is null) return Results.NotFound();
        if (req.Done is { } done) reminder.Done = done;
        if (req.Title is not null && req.Title.Trim().Length is > 0 and <= 200) reminder.Title = req.Title.Trim();
        if (req.DueAt is not null)
        {
            if (!DateTimeOffset.TryParse(req.DueAt, System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.AssumeLocal, out var due))
                return Results.BadRequest(new { error = "The date and time is not valid." });
            reminder.DueAt = due.ToUniversalTime();
        }
        Common.Audit(db, ctx, me!.Id, "reminder.updated", "project", reminder.ProjectId.ToString(), reminder.Title);
        await db.SaveChangesAsync();
        return Results.Ok(new { ok = true });
    }

    private static async Task<IResult> DeleteReminder(Guid id, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.EditWork);
        if (deny is not null) return deny;
        var reminder = await db.Reminders.FirstOrDefaultAsync(r => r.Id == id);
        if (reminder is null) return Results.NotFound();
        db.Reminders.Remove(reminder);
        Common.Audit(db, ctx, me!.Id, "reminder.deleted", "project", reminder.ProjectId.ToString(), reminder.Title);
        await db.SaveChangesAsync();
        return Results.Ok(new { ok = true });
    }

    // Everything due for me in the next two weeks, or already overdue: my reminders, my milestones,
    // my open tasks with a due date, and the follow-ups I set.
    private static async Task<IResult> MyReminders(HttpContext ctx, AppDbContext db, AttendanceRules rules)
    {
        var (me, deny) = await Common.Require(ctx, db, null);
        if (deny is not null) return deny;
        var now = DateTimeOffset.UtcNow;
        var today = Common.Today(rules);
        var horizon = today.AddDays(DueSoonDays);
        var list = new List<object>();

        var reminders = await db.Reminders.Where(r => r.OwnerId == me!.Id && !r.Done && r.DueAt <= now.AddDays(DueSoonDays)).ToListAsync();
        list.AddRange(reminders.Select(r => (object)new
        {
            source = "reminder", r.Id, title = r.Title, kind = r.Kind, dueDate = r.DueAt.UtcDateTime.ToString("yyyy-MM-dd HH:mm"),
            projectId = r.ProjectId, overdue = r.DueAt < now,
        }));

        var milestones = await db.Milestones.Where(m => m.OwnerId == me!.Id && m.Status == "open" && m.DueDate <= horizon).ToListAsync();
        list.AddRange(milestones.Select(m => (object)new
        {
            source = "milestone", m.Id, title = m.Title, kind = "milestone", dueDate = m.DueDate.ToString("yyyy-MM-dd"),
            projectId = m.ProjectId, overdue = m.DueDate < today,
        }));

        var myTaskIds = await db.ItemAssignees.Where(a => a.UserId == me!.Id).Select(a => a.ItemId).ToListAsync();
        var tasks = await db.Items.Where(i => myTaskIds.Contains(i.Id) && i.DueDate != null && i.DueDate <= horizon
            && i.Status != ItemStatus.Fixed && i.Status != ItemStatus.Done).ToListAsync();
        list.AddRange(tasks.Select(t => (object)new
        {
            source = "task", t.Id, title = t.Title, kind = "task", dueDate = t.DueDate!.Value.ToString("yyyy-MM-dd"),
            projectId = t.ProjectId, overdue = t.DueDate < today,
        }));

        var followUps = await db.FollowUps.Where(f => f.UserId == me!.Id && f.NextFollowUpDate != null && f.NextFollowUpDate <= horizon).ToListAsync();
        list.AddRange(followUps.Select(f => (object)new
        {
            source = "follow-up", f.Id, title = "Follow-up on a task", kind = ReminderKinds.FollowUp,
            dueDate = f.NextFollowUpDate!.Value.ToString("yyyy-MM-dd"), projectId = (Guid?)null, overdue = f.NextFollowUpDate < today,
        }));

        return Results.Ok(new { today = today.ToString("yyyy-MM-dd"), reminders = list });
    }

    // ---------- Workflow check: is this project ready to move on? ----------

    private static async Task<IResult> Workflow(Guid id, HttpContext ctx, AppDbContext db, AttendanceRules rules)
    {
        var (_, deny) = await Common.Require(ctx, db, Perm.ViewTeam);
        if (deny is not null) return deny;
        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == id);
        if (project is null) return Results.NotFound();

        var doc = await db.ProjectDocuments.FirstOrDefaultAsync(d => d.ProjectId == id);
        var stages = await db.Stages.Where(s => s.ProjectId == id).ToListAsync();
        var items = await db.Items.Where(i => i.ProjectId == id).ToListAsync();
        var tests = await db.TestCases.Where(t => t.ProjectId == id).ToListAsync();
        var milestones = await db.Milestones.Where(m => m.ProjectId == id).ToListAsync();
        var reminders = await db.Reminders.Where(r => r.ProjectId == id).ToListAsync();
        var clientLinked = await db.ClientProjects.AnyAsync(l => l.ProjectId == id);
        var today = Common.Today(rules);
        var now = DateTimeOffset.UtcNow;

        var openSevere = items.Count(i => i.Type == ItemTypes.Bug && (i.Severity is "critical" or "high") && !ItemStatus.IsResolved(i.Status));
        var completedStages = stages.Count(s => s.Status == StageStatus.Completed);
        var failingTests = tests.Count(t => t.Status is TestStatus.Fail or TestStatus.Blocked);
        var untestedTests = tests.Count(t => t.Status == TestStatus.NotRun);
        var overdueMilestones = milestones.Count(m => m.Status == "open" && m.DueDate < today);
        var meetingAhead = reminders.Any(r => r.Kind == ReminderKinds.ClientMeeting && !r.Done && r.DueAt >= now);
        var bugCount = items.Count(i => i.Type == ItemTypes.Bug);

        var checks = new List<WorkflowCheck>
        {
            new("Product chosen", project.ProductId is not null, project.ProductId is null ? "Link the product this project delivers." : ""),
            new("Client linked", clientLinked, clientLinked ? "" : "Link the client on the Clients page."),
            new("Requirements and approach written", !string.IsNullOrWhiteSpace(doc?.Requirements), "Fill in the project document."),
            new("Features, bugs and enhancements recorded", items.Any(i => i.Type is ItemTypes.Feature or ItemTypes.Bug or ItemTypes.Enhancement), ""),
            new("Test cases written", tests.Count > 0, tests.Count > 0 ? $"{tests.Count} test case(s)" : "Add test cases for each feature."),
            tests.Count == 0
                ? new("No test case failing or blocked", false, "No test cases yet.", NotApplicable: true)
                : new("No test case failing or blocked", failingTests == 0, failingTests == 0 ? "" : $"{failingTests} failing or blocked"),
            new("Every test case has been run", untestedTests == 0 && tests.Count > 0, untestedTests == 0 ? "" : $"{untestedTests} not run yet"),
            bugCount == 0
                ? new("No open critical or high bugs", false, "No bugs recorded yet.", NotApplicable: true)
                : new("No open critical or high bugs", openSevere == 0, openSevere == 0 ? "" : $"{openSevere} open"),
            stages.Count == 0
                ? new("Stages completed", false, "No stages set up yet.", NotApplicable: true)
                : new("Stages completed", completedStages == stages.Count, $"{completedStages} of {stages.Count} complete"),
            milestones.Count == 0
                ? new("No milestone overdue", false, "No milestones set yet.", NotApplicable: true)
                : new("No milestone overdue", overdueMilestones == 0, overdueMilestones == 0 ? "" : $"{overdueMilestones} overdue"),
            new("Client meeting scheduled", meetingAhead, meetingAhead ? "" : "Add a client meeting reminder."),
        };

        return Results.Ok(new { ready = checks.All(c => c.Ok || c.NotApplicable), checks });
    }
}

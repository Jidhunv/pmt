using DailyTracker.Api.Data;

namespace DailyTracker.Api.Services;

// The lead's briefing for the Development Head: what was finished yesterday, what is planned today, where work is
// behind, and whether the team meets the delivery controls. Every figure comes from recorded work, workflow steps,
// test cases, releases and logs. A control the app does not record is reported as not tracked, never as passed.
public static class LeadBriefing
{
    public const string Pass = "pass";
    public const string Fail = "fail";
    // Nothing in the data for this check, so it cannot pass or fail. Shown as "No data", never as "In place".
    public const string NoData = "no-data";
    public const string NotTracked = "not-tracked";
    public const string ByDesign = "by-design";

    public sealed record Data(
        DateOnly Today, DateOnly Yesterday, DateTimeOffset YesterdayStart, DateTimeOffset TodayStart,
        IReadOnlyList<WorkItem> Items, IReadOnlyList<ItemAssignee> Assignees, IReadOnlyList<WorkflowEvent> Events,
        IReadOnlyList<LogEntry> Logs, IReadOnlyList<Project> Projects, IReadOnlyList<ProjectMember> Members,
        IReadOnlyList<ProjectMilestone> Milestones, IReadOnlyList<TestCase> Tests, IReadOnlyList<Release> Releases,
        IReadOnlyDictionary<Guid, string> People, IReadOnlyDictionary<Guid, string> ProjectNames);

    public sealed record ItemRow(Guid Id, string Type, string Title, string Status, string? Severity, DateOnly? StartDate,
        DateOnly? DueDate, string Source, string Project, string Assignees, int TestCases, int TestsPassed, int TestsNotRun,
        DateTimeOffset? At);

    public sealed record Check(int No, string Title, string Status, IReadOnlyList<string> Issues);

    public static object Build(Data d, Guid? userId, string? userName)
    {
        // Items the report covers: everything, or only those this person is assigned to.
        var scoped = d.Items.Where(i => userId is null || d.Assignees.Any(a => a.ItemId == i.Id && a.UserId == userId)).ToList();
        var byId = scoped.ToDictionary(i => i.Id);
        var unresolved = scoped.Where(i => !ItemStatus.IsResolved(i.Status)).ToList();
        var unresolvedIds = unresolved.Select(i => i.Id).ToHashSet();

        ItemRow Row(WorkItem i, DateTimeOffset? at = null)
        {
            var tests = d.Tests.Where(t => t.ItemId == i.Id).ToList();
            var who = d.Assignees.Where(a => a.ItemId == i.Id).Select(a => d.People.GetValueOrDefault(a.UserId, "Former member"));
            return new ItemRow(i.Id, i.Type, i.Title, i.Status, i.Severity, i.StartDate, i.DueDate, i.Source,
                i.ProjectId is { } p ? d.ProjectNames.GetValueOrDefault(p, "") : "",
                string.Join(", ", who), tests.Count, tests.Count(t => t.Status == TestStatus.Pass),
                tests.Count(t => t.Status == TestStatus.NotRun), at);
        }

        // What did the team complete yesterday: work finished in the previous working day, with the time it was finished.
        var completed = d.Events
            .Where(e => e.Kind == WorkflowKinds.Finished && e.At >= d.YesterdayStart && e.At < d.TodayStart && byId.ContainsKey(e.ItemId))
            .OrderBy(e => e.At)
            .Select(e => Row(byId[e.ItemId], e.At)).ToList();

        // What is planned for today: unfinished work that starts or is due today, or is in progress.
        var planned = unresolved
            .Where(i => i.StartDate == d.Today || i.DueDate == d.Today || i.Status == ItemStatus.InProgress)
            .Select(i => Row(i)).ToList();

        // Which projects are behind schedule: past the deadline with work still open, or a milestone overdue.
        var behind = d.Projects
            .Where(p => userId is null || scoped.Any(i => i.ProjectId == p.Id))
            .Select(p => new
            {
                project = p.Name,
                deadline = p.Deadline,
                pastDeadline = p.Deadline is { } dl && dl < d.Today,
                openItems = unresolved.Count(i => i.ProjectId == p.Id),
                overdueMilestones = d.Milestones
                    .Where(m => m.ProjectId == p.Id && m.Status != "done" && m.DueDate < d.Today)
                    .Select(m => new { m.Title, m.DueDate, owner = m.OwnerId is { } o ? d.People.GetValueOrDefault(o, "") : "" })
                    .ToList(),
            })
            .Where(p => (p.pastDeadline && p.openItems > 0) || p.overdueMilestones.Count > 0)
            .ToList();

        // Which deliverables are awaiting QA.
        var awaitingQa = scoped.Where(i => i.Status is ItemStatus.ReadyForTest or ItemStatus.InTest).Select(i => Row(i)).ToList();

        // What critical bugs are open, and which open bugs were reported by customers in production.
        var criticalBugs = unresolved.Where(i => i.Type == ItemTypes.Bug && i.Severity == "critical").Select(i => Row(i)).ToList();
        var productionIssues = unresolved.Where(i => i.Type == ItemTypes.Bug && (i.Source == "customer" || i.Source == "client")).Select(i => Row(i)).ToList();

        // Dependencies and resource constraints: blockers logged since yesterday, and open work per person.
        var blockers = d.Logs
            .Where(l => l.Kind == LogKinds.Blocker && (userId is null || l.UserId == userId))
            .Select(l => new { person = d.People.GetValueOrDefault(l.UserId, ""), at = l.CreatedAt, l.Text }).ToList();
        var workload = d.Assignees
            .Where(a => unresolvedIds.Contains(a.ItemId))
            .GroupBy(a => a.UserId)
            .Select(g => new { person = d.People.GetValueOrDefault(g.Key, ""), open = g.Count() })
            .OrderByDescending(w => w.open).ToList();

        var checks = Checks(d, scoped, byId.Keys.ToHashSet());

        return new
        {
            date = d.Today,
            yesterday = d.Yesterday,
            userId,
            userName,
            questions = new object[]
            {
                new { question = "What did the team complete yesterday?", answer = completed },
                new { question = "What is planned for today?", answer = planned },
                new { question = "Which projects are behind schedule?", answer = behind },
                new { question = "Which deliverables are awaiting QA?", answer = awaitingQa },
                new { question = "What critical bugs are open?", answer = criticalBugs },
                new { question = "Are there any production issues?", answer = productionIssues },
                new { question = "Are developers following coding and documentation standards?", answer = checks.Where(c => c.No is 2 or 3 or 4) },
                new { question = "Have all changes been tested before deployment?", answer = checks.Where(c => c.No is 5 or 6 or 8) },
                new { question = "Are there any changes deployed without customer notification?", answer = checks.Where(c => c.No == 7) },
                new { question = "Are there any dependencies or resource constraints?", answer = new { blockers, workload } },
            },
            controls = checks,
        };
    }

    // The ten delivery controls, checked against the recorded data.
    private static List<Check> Checks(Data d, List<WorkItem> scoped, HashSet<Guid> scopedIds)
    {
        var checks = new List<Check>();
        var releases = d.Releases.Where(r => scopedIds.Contains(r.ItemId)).ToList();
        string TitleOf(Guid itemId) => scoped.FirstOrDefault(i => i.Id == itemId)?.Title ?? "Unknown item";
        bool Has(Guid itemId, string kind) => d.Events.Any(e => e.ItemId == itemId && e.Kind == kind);

        // 1. Every project has a delivery plan, milestones, owners and deadlines.
        var projectGaps = new List<string>();
        foreach (var p in d.Projects)
        {
            var gaps = new List<string>();
            if (p.Deadline is null) gaps.Add("no deadline");
            var milestones = d.Milestones.Where(m => m.ProjectId == p.Id).ToList();
            if (milestones.Count == 0) gaps.Add("no milestones");
            else if (milestones.Any(m => m.OwnerId is null)) gaps.Add("milestone without owner");
            if (!d.Members.Any(m => m.ProjectId == p.Id && (m.Role == ProjectRoles.Owner || m.Role == ProjectRoles.Lead)))
                gaps.Add("no owner or lead");
            if (gaps.Count > 0) projectGaps.Add($"{p.Name}: {string.Join(", ", gaps)}");
        }
        checks.Add(new Check(1, "Every project has a delivery plan, milestones, owners and deadlines", Status(projectGaps), projectGaps));

        // 2. Every task has a clear description and acceptance criteria (bugs are checked by their steps instead).
        var taskGaps = new List<string>();
        foreach (var i in scoped.Where(i => i.Type != ItemTypes.Bug))
        {
            var gaps = new List<string>();
            if (string.IsNullOrWhiteSpace(i.Description)) gaps.Add("no description");
            if (string.IsNullOrWhiteSpace(i.AcceptanceCriteria)) gaps.Add("no acceptance criteria");
            if (gaps.Count > 0) taskGaps.Add($"{i.Title}: {string.Join(", ", gaps)}");
        }
        checks.Add(new Check(2, "Every task has a clear description and acceptance criteria", Status(taskGaps), taskGaps));

        // 3. Bugs and enhancements are classified separately: bugs carry a severity, enhancements do not.
        var classGaps = new List<string>();
        classGaps.AddRange(scoped.Where(i => i.Type == ItemTypes.Bug && i.Severity is null).Select(i => $"{i.Title}: bug without severity"));
        classGaps.AddRange(scoped.Where(i => i.Type == ItemTypes.Enhancement && i.Severity is not null).Select(i => $"{i.Title}: enhancement carries a severity"));
        checks.Add(new Check(3, "Bugs and enhancements are classified separately", Status(classGaps), classGaps));

        // 4. All code changes are documented: every release has its documentation reference, and every completed item has a description.
        var docGaps = releases.Where(r => string.IsNullOrWhiteSpace(r.DocumentationRef))
            .Select(r => $"{TitleOf(r.ItemId)}: release without documentation reference").ToList();
        docGaps.AddRange(scoped.Where(i => ItemStatus.IsResolved(i.Status) && string.IsNullOrWhiteSpace(i.Description))
            .Select(i => $"{i.Title}: completed without a description"));
        checks.Add(new Check(4, "All code changes are documented", Status(docGaps), docGaps));

        // 5. QA has actual test cases and test evidence, for every item that reached QA or was delivered.
        var qaGaps = new List<string>();
        foreach (var i in scoped.Where(i => i.Status is ItemStatus.ReadyForTest or ItemStatus.InTest or ItemStatus.Fixed or ItemStatus.Done))
        {
            var tests = d.Tests.Where(t => t.ItemId == i.Id).ToList();
            if (tests.Count == 0) { qaGaps.Add($"{i.Title}: no test cases"); continue; }
            if (i.Status is ItemStatus.Fixed or ItemStatus.Done && tests.Any(t => t.Status == TestStatus.NotRun))
                qaGaps.Add($"{i.Title}: delivered with test cases not run");
            if (tests.Any(t => t.Status != TestStatus.NotRun && (t.TestedBy is null || t.TestedAt is null)))
                qaGaps.Add($"{i.Title}: test result without tester or date");
        }
        var qaScope = scoped.Count(i => i.Status is ItemStatus.ReadyForTest or ItemStatus.InTest or ItemStatus.Fixed or ItemStatus.Done);
        checks.Add(new Check(5, "QA has actual test cases and test evidence", qaScope == 0 ? NoData : Status(qaGaps), qaGaps));

        // 6. Production releases follow formal change management: pre-production testing, user acceptance and approval
        // by someone other than the developer, all recorded before the release went out.
        var changeGaps = new List<string>();
        foreach (var r in releases.Where(r => r.ReleasedAt is not null))
        {
            var title = TitleOf(r.ItemId);
            if (r.ApprovedAt is null) changeGaps.Add($"{title}: released without approval");
            else if (r.ApprovedBy == r.RequestedBy) changeGaps.Add($"{title}: approved by the person who requested the release");
            if (!Has(r.ItemId, WorkflowKinds.PreProduction)) changeGaps.Add($"{title}: released without pre-production testing");
            if (!Has(r.ItemId, WorkflowKinds.UserAcceptance)) changeGaps.Add($"{title}: released without user acceptance");
        }
        var released = releases.Count(r => r.ReleasedAt is not null);
        checks.Add(new Check(6, "Production releases follow formal change management", released == 0 ? NoData : Status(changeGaps), changeGaps));

        // 7. Customers are notified before each release, and each release has a post-production check.
        var notifyGaps = new List<string>();
        foreach (var r in releases.Where(r => r.ReleasedAt is not null))
        {
            var title = TitleOf(r.ItemId);
            if (r.CustomerNotifiedAt is null) notifyGaps.Add($"{title}: released without customer notification");
            if (r.PostCheckedAt is null) notifyGaps.Add($"{title}: no post-production check recorded");
        }
        checks.Add(new Check(7, "Customer notification and pre- and post-production checks are recorded for every release", released == 0 ? NoData : Status(notifyGaps), notifyGaps));

        // 8. Every production release has a rollback plan that has been tested.
        var rollbackGaps = releases.Where(r => r.ReleasedAt is not null && (string.IsNullOrWhiteSpace(r.RollbackPlan) || !r.RollbackTested))
            .Select(r => $"{TitleOf(r.ItemId)}: released without a tested rollback plan").ToList();
        checks.Add(new Check(8, "Production deployments have a tested rollback arrangement", released == 0 ? NoData : Status(rollbackGaps), rollbackGaps));

        // 9. PII is protected by encryption and access controls. These are enforced in the code.
        checks.Add(new Check(9, "PII is protected by encryption and access controls", ByDesign,
            ["Titles, descriptions, notes, logs and test steps are encrypted at rest.", "Access follows role permissions and the reporting line."]));

        // 10. No developer pushes unapproved changes to production: every production move goes through a release,
        // and no release is approved by someone assigned to the work.
        var pushGaps = new List<string>();
        foreach (var e in d.Events.Where(e => e.Kind == WorkflowKinds.MovedToProduction && scopedIds.Contains(e.ItemId)))
        {
            if (!releases.Any(r => r.ItemId == e.ItemId && r.ReleasedAt is not null))
                pushGaps.Add($"{TitleOf(e.ItemId)}: moved to production outside the release process");
        }
        foreach (var r in releases.Where(r => r.ApprovedBy is { } a && d.Assignees.Any(x => x.ItemId == r.ItemId && x.UserId == a)))
            pushGaps.Add($"{TitleOf(r.ItemId)}: release approved by a person assigned to the work");
        checks.Add(new Check(10, "No developer pushes unapproved changes to production", Status(pushGaps), pushGaps));

        return checks;
    }

    private static string Status(IReadOnlyCollection<string> issues) => issues.Count == 0 ? Pass : Fail;
}

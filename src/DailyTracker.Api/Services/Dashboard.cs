using DailyTracker.Api.Config;
using DailyTracker.Api.Data;

namespace DailyTracker.Api.Services;

public sealed record KindRow(string Kind, string Label, int Achieved, int Pending, double PercentAchieved);

public sealed record StageCountRow(string Stage, int NotStarted, int InProgress, int Completed);

public sealed record TaskStatusRow(string Status, string Label, int Count);

public sealed record PersonRow(Guid UserId, string Name, int PendingTasks, int PendingBugs, int PendingFeatures, int Overdue);

public sealed record DashboardResult(
    IReadOnlyList<KindRow> Achievement,
    IReadOnlyList<StageCountRow> ProjectStages,
    IReadOnlyList<TaskStatusRow> TaskStages,
    IReadOnlyList<PersonRow> People,
    PersonRow Everyone,
    int Overdue);

public static class Dashboard
{
    // The people this person may see: themselves and everyone below them in the reporting line.
    // An admin sees everyone. Cycles in the data are cut so a bad link cannot loop forever.
    // The projects the dashboard counts for a scope: those with someone in scope as a member, or with work assigned
    // to someone in scope. The stage report uses the same rule, so the two show the same projects.
    // A super admin sees every project on the Projects page, so for them (everyProject) the stage counts cover all of them.
    public static HashSet<Guid> VisibleProjectIds(HashSet<Guid> scope, IReadOnlyList<WorkItem> items,
        IReadOnlyList<ItemAssignee> assignees, IReadOnlyList<ProjectMember> members, IReadOnlyList<Project> projects, bool everyProject = false)
    {
        if (everyProject) return projects.Select(p => p.Id).ToHashSet();
        var myItemIds = assignees.Where(a => scope.Contains(a.UserId)).Select(a => a.ItemId).ToHashSet();
        return members.Where(m => scope.Contains(m.UserId)).Select(m => m.ProjectId)
            .Concat(items.Where(i => myItemIds.Contains(i.Id) && i.ProjectId != null).Select(i => i.ProjectId!.Value))
            .ToHashSet();
    }

    public static HashSet<Guid> Scope(Guid me, bool isAdmin, IReadOnlyList<AppUser> users)
    {
        if (isAdmin) return users.Select(u => u.Id).ToHashSet();

        var scope = new HashSet<Guid> { me };
        var queue = new Queue<Guid>();
        queue.Enqueue(me);
        while (queue.Count > 0)
        {
            var boss = queue.Dequeue();
            foreach (var report in users.Where(u => u.SupervisorId == boss && !scope.Contains(u.Id)))
            {
                scope.Add(report.Id);
                queue.Enqueue(report.Id);
            }
        }
        return scope;
    }

    // Would making `supervisor` the boss of `user` create a loop? True if the supervisor already reports to the user.
    public static bool CreatesLoop(Guid user, Guid supervisor, IReadOnlyList<AppUser> users)
    {
        var current = supervisor;
        for (var hops = 0; hops < 100; hops++)
        {
            if (current == user) return true;
            var next = users.FirstOrDefault(u => u.Id == current)?.SupervisorId;
            if (next is null) return false;
            current = next.Value;
        }
        return true;
    }

    public static DashboardResult Build(
        HashSet<Guid> scope,
        IReadOnlyList<AppUser> users,
        IReadOnlyList<WorkItem> items,
        IReadOnlyList<ItemAssignee> assignees,
        IReadOnlyList<Project> projects,
        IReadOnlyList<ProjectMember> members,
        IReadOnlyList<ProjectStage> stages,
        DateOnly today,
        bool everyProject = false)
    {
        // Work I can see: items with at least one assignee in my scope.
        var myItemIds = assignees.Where(a => scope.Contains(a.UserId)).Select(a => a.ItemId).ToHashSet();
        var myItems = items.Where(i => myItemIds.Contains(i.Id)).ToList();
        bool Resolved(WorkItem i) => ItemStatus.IsResolved(i.Status);
        bool Overdue(WorkItem i) => i.DueDate is { } d && d < today && !Resolved(i);

        KindRow Row(string kind, string label, IEnumerable<WorkItem> list)
        {
            var all = list.ToList();
            var achieved = all.Count(Resolved);
            var pending = all.Count - achieved;
            return new KindRow(kind, label, achieved, pending,
                all.Count == 0 ? 0 : Math.Round(100.0 * achieved / all.Count, 1));
        }

        var tasks = myItems.Where(i => i.Type == ItemTypes.Task);
        var bugs = myItems.Where(i => i.Type == ItemTypes.Bug);
        var features = myItems.Where(i => i.Type == ItemTypes.Feature);

        // Projects I can see: ones where someone in my scope is a member, or where I have assigned work.
        var myProjectIds = everyProject
            ? projects.Select(p => p.Id).ToHashSet()
            : members.Where(m => scope.Contains(m.UserId)).Select(m => m.ProjectId)
                .Concat(myItems.Where(i => i.ProjectId != null).Select(i => i.ProjectId!.Value))
                .ToHashSet();
        var myProjects = projects.Where(p => myProjectIds.Contains(p.Id)).ToList();
        var myStages = stages.Where(s => myProjectIds.Contains(s.ProjectId)).ToList();

        // Stage view: every template stage of each visible project, counted by its status.
        // A project with no stored row for a stage counts that stage as not started, so the grid is always projects x stages.
        var storedStatus = myStages.GroupBy(s => (s.ProjectId, s.Key)).ToDictionary(g => g.Key, g => g.First().Status);
        string StatusOf(Guid projectId, string key) =>
            storedStatus.TryGetValue((projectId, key), out var status) ? status : StageStatus.NotStarted;

        var projectStages = StageTemplates.Stages.Select(def =>
        {
            var statuses = myProjects.Select(p => StatusOf(p.Id, def.Key)).ToList();
            return new StageCountRow(def.Name,
                statuses.Count(s => s == StageStatus.NotStarted),
                statuses.Count(s => s == StageStatus.InProgress),
                statuses.Count(s => s == StageStatus.Completed));
        }).ToList();

        // Projects are measured by their stages: a project is achieved one completed stage at a time.
        var stageDone = projectStages.Sum(r => r.Completed);
        var stageTotal = projectStages.Sum(r => r.NotStarted + r.InProgress + r.Completed);
        var projectRow = new KindRow("project", "Project stages", stageDone, stageTotal - stageDone,
            stageTotal == 0 ? 0 : Math.Round(100.0 * stageDone / stageTotal, 1));

        var achievement = new List<KindRow>
        {
            Row(ItemTypes.Task, "Tasks", tasks),
            Row(ItemTypes.Bug, "Bugs", bugs),
            Row(ItemTypes.Feature, "Features", features),
            projectRow,
        };

        // Task stage view: how many tasks are in each status.
        var taskStages = ItemStatus.All.Select(status => new TaskStatusRow(status,
            status switch
            {
                ItemStatus.Open => "Requested, not started",
                ItemStatus.InProgress => "In progress",
                ItemStatus.ReadyForTest => "Waiting for a tester (sandbox)",
                ItemStatus.InTest => "Being tested",
                ItemStatus.Fixed => "Delivered, awaiting client acceptance",
                _ => "Accepted (done)",
            },
            tasks.Count(t => t.Status == status))).ToList();

        // Per person, for everyone in my scope who is not a customer.
        var names = users.ToDictionary(u => u.Id, u => u.Name);
        var assigneeByItem = assignees.GroupBy(a => a.ItemId).ToDictionary(g => g.Key, g => g.Select(x => x.UserId).ToList());
        var people = users
            .Where(u => scope.Contains(u.Id) && u.Role != BuiltInRoles.Customer && u.IsActive)
            .Select(u =>
            {
                var mine = myItems.Where(i => assigneeByItem.TryGetValue(i.Id, out var who) && who.Contains(u.Id)).ToList();
                return new PersonRow(u.Id, names[u.Id],
                    mine.Count(i => i.Type == ItemTypes.Task && !Resolved(i)),
                    mine.Count(i => i.Type == ItemTypes.Bug && !Resolved(i)),
                    mine.Count(i => i.Type == ItemTypes.Feature && !Resolved(i)),
                    mine.Count(Overdue));
            })
            .OrderBy(p => p.Name)
            .ToList();

        // Everyone in view, each item counted once. The overdue total in the header comes from the same count,
        // so the team table can show it as its footer and the two numbers always agree.
        var everyone = new PersonRow(Guid.Empty, "Everyone in view (each item counted once)",
            myItems.Count(i => i.Type == ItemTypes.Task && !Resolved(i)),
            myItems.Count(i => i.Type == ItemTypes.Bug && !Resolved(i)),
            myItems.Count(i => i.Type == ItemTypes.Feature && !Resolved(i)),
            myItems.Count(Overdue));

        return new DashboardResult(achievement, projectStages, taskStages, people, everyone, myItems.Count(Overdue));
    }
}

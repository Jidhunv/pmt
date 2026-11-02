using DailyTracker.Api.Data;
using DailyTracker.Api.Services;
using Xunit;
using Dash = DailyTracker.Api.Services.Dashboard;

namespace DailyTracker.Tests.Unit;

public class DashboardTests
{
    private static AppUser Person(string name, Guid? boss = null, string role = BuiltInRoles.Member) =>
        new() { Id = Guid.NewGuid(), Name = name, Role = role, SupervisorId = boss, IsActive = true };

    [Fact]
    public void SupervisorSeesTheWholeReportingLineBelowThem()
    {
        var a = Person("Ana");
        var b = Person("Ben", a.Id);
        var c = Person("Cara", b.Id);
        var users = new[] { a, b, c };

        Assert.Equal(new HashSet<Guid> { a.Id, b.Id, c.Id }, Dash.Scope(a.Id, false, users));
        Assert.Equal(new HashSet<Guid> { b.Id, c.Id }, Dash.Scope(b.Id, false, users));
        Assert.Equal(new HashSet<Guid> { c.Id }, Dash.Scope(c.Id, false, users));
    }

    [Fact]
    public void PeopleDoNotSeeTheirPeersOrTheirBoss()
    {
        var boss = Person("Boss");
        var peer = Person("Peer", boss.Id);
        var me = Person("Me", boss.Id);
        var scope = Dash.Scope(me.Id, false, new[] { boss, peer, me });
        Assert.DoesNotContain(boss.Id, scope);
        Assert.DoesNotContain(peer.Id, scope);
        Assert.Contains(me.Id, scope);
    }

    [Fact]
    public void AdminSeesEveryone()
    {
        var users = new[] { Person("A"), Person("B"), Person("C") };
        Assert.Equal(3, Dash.Scope(users[0].Id, true, users).Count);
    }

    [Fact]
    public void CircularReportingIsRefused()
    {
        var a = Person("A");
        var b = Person("B", a.Id);
        var users = new[] { a, b };
        // Making B the boss of A would close a loop: A reports to B, and B already reports to A.
        Assert.True(Dash.CreatesLoop(a.Id, b.Id, users));
        Assert.False(Dash.CreatesLoop(b.Id, a.Id, users)); // A is already B's boss, so this is fine
    }

    [Fact]
    public void DashboardCountsOnlyWhatIsInScope()
    {
        var boss = Person("Boss");
        var report = Person("Report", boss.Id);
        var stranger = Person("Stranger");
        var users = new[] { boss, report, stranger };
        var today = new DateOnly(2026, 11, 10);

        var taskForReport = new WorkItem { Id = Guid.NewGuid(), Type = ItemTypes.Task, Status = ItemStatus.Open, DueDate = new DateOnly(2026, 11, 5) };
        var taskForStranger = new WorkItem { Id = Guid.NewGuid(), Type = ItemTypes.Task, Status = ItemStatus.Open };
        var doneForReport = new WorkItem { Id = Guid.NewGuid(), Type = ItemTypes.Task, Status = ItemStatus.Done };
        var items = new[] { taskForReport, taskForStranger, doneForReport };
        var assignees = new[]
        {
            new ItemAssignee { ItemId = taskForReport.Id, UserId = report.Id },
            new ItemAssignee { ItemId = taskForStranger.Id, UserId = stranger.Id },
            new ItemAssignee { ItemId = doneForReport.Id, UserId = report.Id },
        };

        var result = Dash.Build(Dash.Scope(boss.Id, false, users), users, items, assignees,
            [], [], [], today);

        var tasks = result.Achievement.Single(r => r.Kind == ItemTypes.Task);
        Assert.Equal(1, tasks.Achieved);   // the done one
        Assert.Equal(1, tasks.Pending);    // the open one
        Assert.Equal(1, result.Overdue);   // due 5 Nov and still open on 10 Nov
        Assert.DoesNotContain(result.People, p => p.UserId == stranger.Id);
    }
}

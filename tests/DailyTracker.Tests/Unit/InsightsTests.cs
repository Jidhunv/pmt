using DailyTracker.Api.Data;
using DailyTracker.Api.Services;
using Xunit;

namespace DailyTracker.Tests.Unit;

public class InsightsTests
{
    private static readonly DateOnly From = new(2026, 10, 1);
    private static readonly DateOnly To = new(2026, 10, 30);

    private static StaffRow Staff(Guid id, int present = 20, decimal hours = 100) =>
        new(id, "Sam", 22, present, 0, Math.Round(100.0 * present / 22, 1), hours, 20, 0, 0, 0, 20, 100, 0);

    private static WorkItem Finished(string type, int points, DateOnly? due, DateTimeOffset at) => new()
    {
        Id = Guid.NewGuid(), Type = type, Status = ItemStatus.Fixed, StoryPoints = points, DueDate = due, FixedAt = at,
    };

    [Theory]
    [InlineData("2026-11-02", "2026-10-30")] // Monday looks back to Friday
    [InlineData("2026-11-01", "2026-10-30")] // Sunday
    [InlineData("2026-10-31", "2026-10-30")] // Saturday
    [InlineData("2026-10-29", "2026-10-28")] // Thursday looks back to Wednesday
    public void MorningReportLooksBackToTheLastWorkingDay(string today, string expected) =>
        Assert.Equal(DateOnly.Parse(expected), Insights.PreviousWorkingDay(DateOnly.Parse(today)));

    [Fact]
    public void TalkingPointsNameWhatNeedsRaising()
    {
        var points = Insights.TalkingPoints("late", 0, 1, 2, false);
        Assert.Contains("Started late", points);
        Assert.Contains("Present, but nothing logged", points);
        Assert.Contains(points, p => p.StartsWith("1 blocker"));
        Assert.Contains(points, p => p.StartsWith("2 overdue"));
        Assert.Empty(Insights.TalkingPoints("present", 3, 0, 0, true));
    }

    [Fact]
    public void FinishedWorkOnTimeRateAndReworkAreCountedForThePeopleOnIt()
    {
        var sam = Guid.NewGuid();
        var inPeriod = new DateTimeOffset(2026, 10, 10, 6, 0, 0, TimeSpan.Zero);
        var onTime = Finished(ItemTypes.Bug, 3, new DateOnly(2026, 10, 12), inPeriod);
        var late = Finished(ItemTypes.Feature, 5, new DateOnly(2026, 10, 5), inPeriod);
        var outside = Finished(ItemTypes.Bug, 8, null, new DateTimeOffset(2026, 9, 1, 6, 0, 0, TimeSpan.Zero));
        var overdue = new WorkItem { Id = Guid.NewGuid(), Type = ItemTypes.Task, Status = ItemStatus.Open, DueDate = new DateOnly(2026, 10, 1) };
        var items = new[] { onTime, late, outside, overdue };
        var assignees = items.Select(i => new ItemAssignee { ItemId = i.Id, UserId = sam }).ToList();
        var events = new[] { new WorkflowEvent { ItemId = late.Id, Kind = WorkflowKinds.Reworked, At = inPeriod } };

        var row = Insights.People([Staff(sam)], [], items, assignees, events, From, To, To, TimeZoneInfo.Utc).Single();

        Assert.Equal(2, row.ItemsFinished);
        Assert.Equal(1, row.BugsFixed);
        Assert.Equal(8, row.PointsDelivered);
        Assert.Equal(50, row.OnTimePct);
        Assert.Equal(1, row.Reworked);
        Assert.Equal(1, row.OpenItems);
        Assert.Equal(1, row.OverdueItems);
        Assert.Contains(row.Observations, o => o.Contains("past their due date"));
    }

    [Fact]
    public void DaysPresentWithoutALogAreFlagged()
    {
        var sam = Guid.NewGuid();
        var logs = new[] { new LogEntry { UserId = sam, Date = From, Hours = 4 }, new LogEntry { UserId = sam, Date = From, Hours = 3 } };
        var row = Insights.People([Staff(sam, present: 5, hours: 7)], logs, [], [], [], From, To, To, TimeZoneInfo.Utc).Single();
        Assert.Equal(4, row.DaysWithoutLog);
        Assert.Contains(row.Observations, o => o.Contains("nothing logged"));
        Assert.Contains(row.Observations, o => o.Contains("no item finished"));
    }

    [Fact]
    public void NoDatedWorkMeansNoOnTimeRate()
    {
        var row = Insights.People([Staff(Guid.NewGuid())], [], [], [], [], From, To, To, TimeZoneInfo.Utc).Single();
        Assert.Null(row.OnTimePct);
    }
}

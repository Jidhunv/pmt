using DailyTracker.Api.Data;
using DailyTracker.Api.Services;
using Xunit;

namespace DailyTracker.Tests.Unit;

public class CalcTests
{
    private static readonly TimeZoneInfo Utc = TimeZoneInfo.Utc;
    private static readonly TimeOnly Late = new(10, 0);

    [Fact]
    public void LoginAfterCutoffIsLate()
    {
        var user = Guid.NewGuid();
        var day = new DateOnly(2026, 10, 26);
        var sessions = new List<AttendanceSession>
        {
            new() { Id = Guid.NewGuid(), UserId = user, Date = day, LoginAt = new DateTimeOffset(2026, 10, 26, 10, 30, 0, TimeSpan.Zero), LogoutAt = new DateTimeOffset(2026, 10, 26, 18, 0, 0, TimeSpan.Zero) },
        };
        var result = Calc.Attendance(user, sessions, day, day.AddDays(3), DateTimeOffset.UtcNow, Utc, Late);
        Assert.Equal("late", result.Status);
        Assert.Equal(450, result.Minutes);
    }

    [Fact]
    public void MultipleSessionsAddUpMinutesAndStatusUsesFirstLogin()
    {
        var user = Guid.NewGuid();
        var day = new DateOnly(2026, 10, 27);
        var sessions = new List<AttendanceSession>
        {
            new() { Id = Guid.NewGuid(), UserId = user, Date = day, LoginAt = new DateTimeOffset(2026, 10, 27, 9, 0, 0, TimeSpan.Zero), LogoutAt = new DateTimeOffset(2026, 10, 27, 12, 0, 0, TimeSpan.Zero) },
            new() { Id = Guid.NewGuid(), UserId = user, Date = day, LoginAt = new DateTimeOffset(2026, 10, 27, 13, 0, 0, TimeSpan.Zero), LogoutAt = new DateTimeOffset(2026, 10, 27, 17, 30, 0, TimeSpan.Zero) },
        };
        var result = Calc.Attendance(user, sessions, day, day.AddDays(3), DateTimeOffset.UtcNow, Utc, Late);
        Assert.Equal("present", result.Status);
        Assert.Equal(450, result.Minutes);
        Assert.False(result.StillLoggedIn);
    }

    [Fact]
    public void NoLoginMeansAbsent()
    {
        var result = Calc.Attendance(Guid.NewGuid(), [], new DateOnly(2026, 10, 27), new DateOnly(2026, 10, 29), DateTimeOffset.UtcNow, Utc, Late);
        Assert.Equal("absent", result.Status);
        Assert.Equal(0, result.Minutes);
    }

    [Fact]
    public void OpenSessionTodayCountsUntilNow()
    {
        var user = Guid.NewGuid();
        var today = new DateOnly(2026, 10, 27);
        var login = new DateTimeOffset(2026, 10, 27, 9, 0, 0, TimeSpan.Zero);
        var sessions = new List<AttendanceSession> { new() { Id = Guid.NewGuid(), UserId = user, Date = today, LoginAt = login } };
        var result = Calc.Attendance(user, sessions, today, today, login.AddMinutes(95), Utc, Late);
        Assert.True(result.StillLoggedIn);
        Assert.Equal(95, result.Minutes);
    }

    [Fact]
    public void WorkingDaysSkipsWeekends()
    {
        // 26 Oct 2026 is a Monday. Monday to Sunday contains five working days.
        Assert.Equal(5, Calc.WorkingDays(new DateOnly(2026, 10, 26), new DateOnly(2026, 11, 1)));
    }

    [Fact]
    public void BugSummaryMeasuresHoursToFixForResolvedBugs()
    {
        var created = new DateTimeOffset(2026, 10, 26, 9, 0, 0, TimeSpan.Zero);
        var items = new List<WorkItem>
        {
            new() { Id = Guid.NewGuid(), Type = ItemTypes.Bug, Status = ItemStatus.Fixed, Severity = "high", CreatedAt = created, FixedAt = created.AddHours(4) },
            new() { Id = Guid.NewGuid(), Type = ItemTypes.Bug, Status = ItemStatus.Open, Severity = "critical", CreatedAt = created },
        };
        var summary = Calc.Bugs(items, null, new DateOnly(2026, 10, 26), new DateOnly(2026, 10, 26));
        Assert.Equal(2, summary.Total);
        Assert.Equal(1, summary.Resolved);
        Assert.Equal(1, summary.Open);
        Assert.Equal(4.0, summary.MeanHoursToFix);
        Assert.Single(summary.OpenCritical);
    }

    [Fact]
    public void FeatureProgressCountsOnlyItsOwnBugs()
    {
        var feature = new WorkItem { Id = Guid.NewGuid(), Type = ItemTypes.Feature, Title = "Import" };
        var items = new List<WorkItem>
        {
            feature,
            new() { Id = Guid.NewGuid(), Type = ItemTypes.Bug, ParentId = feature.Id, Status = ItemStatus.Done },
            new() { Id = Guid.NewGuid(), Type = ItemTypes.Bug, ParentId = feature.Id, Status = ItemStatus.Open },
            new() { Id = Guid.NewGuid(), Type = ItemTypes.Bug, ParentId = null, Status = ItemStatus.Open },
        };
        var row = Assert.Single(Calc.Features(items, null));
        Assert.Equal(2, row.Bugs);
        Assert.Equal(1, row.BugsOpen);
        Assert.Equal(50.0, row.PercentFixed);
    }

    [Fact]
    public void FeatureProgressCountsEnhancementsToo_AndIsWholePercent()
    {
        var feature = new WorkItem { Id = Guid.NewGuid(), Type = ItemTypes.Feature, Title = "Export" };
        var items = new List<WorkItem>
        {
            feature,
            new() { Id = Guid.NewGuid(), Type = ItemTypes.Bug, ParentId = feature.Id, Status = ItemStatus.Done },
            new() { Id = Guid.NewGuid(), Type = ItemTypes.Enhancement, ParentId = feature.Id, Status = ItemStatus.Open },
            new() { Id = Guid.NewGuid(), Type = ItemTypes.Enhancement, ParentId = feature.Id, Status = ItemStatus.Done },
        };
        var row = Assert.Single(Calc.Features(items, null));
        Assert.Equal(1, row.Bugs);
        Assert.Equal(67.0, row.PercentFixed); // 2 of 3 finished (1 bug, 1 enhancement), 66.7 rounded to a whole percent
        Assert.Equal(100.0, Calc.FeatureProgress(0, 0));
        Assert.Equal(33.0, Calc.FeatureProgress(3, 1));
    }
}

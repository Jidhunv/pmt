using DailyTracker.Api.Services;
using Xunit;

namespace DailyTracker.Tests.Unit;

// The project finish forecast from real effort. Pure arithmetic, so it is checked directly.
public class ProjectForecastTests
{
    // Monday 2 November 2026.
    private static readonly DateOnly Monday = new(2026, 11, 2);

    [Fact]
    public void MedianOfOddAndEvenCounts()
    {
        Assert.Equal(3, ProjectForecast.Median([5, 1, 3]));
        Assert.Equal(2.5, ProjectForecast.Median([1, 2, 3, 4]));
    }

    [Fact]
    public void WorkingDaysSkipWeekends()
    {
        // Friday 6 Nov + 1 working day is Monday 9 Nov; + 5 working days is Friday 13 Nov.
        Assert.Equal(new DateOnly(2026, 11, 9), ProjectForecast.AddWorkingDays(new DateOnly(2026, 11, 6), 1));
        Assert.Equal(new DateOnly(2026, 11, 13), ProjectForecast.AddWorkingDays(new DateOnly(2026, 11, 6), 5));
    }

    [Fact]
    public void DurationCountsWorkingDaysAndIsAtLeastOne()
    {
        var start = new DateTimeOffset(2026, 11, 2, 9, 0, 0, TimeSpan.Zero);   // Monday
        var sameDay = new DateTimeOffset(2026, 11, 2, 17, 0, 0, TimeSpan.Zero);
        var nextFriday = new DateTimeOffset(2026, 11, 6, 17, 0, 0, TimeSpan.Zero);
        Assert.Equal(1, ProjectForecast.Duration(start, sameDay));
        Assert.Equal(5, ProjectForecast.Duration(start, nextFriday));
        Assert.Null(ProjectForecast.Duration(start, null));
        Assert.Null(ProjectForecast.Duration(nextFriday, start));
    }

    [Fact]
    public void OnTrackWhenTheHistoryFitsBeforeTheDeadline()
    {
        // Two stories take 4 working days each: 8 days of work, one developer: finish in 8 working days.
        var history = new[] { new ProjectForecast.Sample("feature", 4), new ProjectForecast.Sample("feature", 4) };
        var r = ProjectForecast.Build(["feature", "feature"], history, 1, Monday, new DateOnly(2026, 11, 30));
        Assert.Equal(8, r.RemainingDays);
        Assert.Equal(8, r.WorkingDaysNeeded);
        Assert.Equal("on-track", r.Status);
        Assert.Equal(new DateOnly(2026, 11, 12), r.Finish);
        Assert.True(r.SlackDays > 0);
    }

    [Fact]
    public void AtRiskWhenTheForecastPassesTheDeadline()
    {
        var history = new[] { new ProjectForecast.Sample("feature", 4) };
        var r = ProjectForecast.Build(["feature", "feature", "feature"], history, 1, Monday, new DateOnly(2026, 11, 6));
        Assert.Equal("at-risk", r.Status);
        Assert.True(r.SlackDays < 0);
    }

    [Fact]
    public void MoreDevelopersShortenTheForecast()
    {
        var history = new[] { new ProjectForecast.Sample("task", 2) };
        var alone = ProjectForecast.Build(["task", "task", "task", "task"], history, 1, Monday, null);
        var pair = ProjectForecast.Build(["task", "task", "task", "task"], history, 2, Monday, null);
        Assert.Equal(8, alone.WorkingDaysNeeded);
        Assert.Equal(4, pair.WorkingDaysNeeded);
        Assert.Equal("no-deadline", pair.Status);
    }

    [Fact]
    public void TypesWithoutHistoryUseTheDefaultAndSayNothingIsBasedOnHistory()
    {
        var r = ProjectForecast.Build(["bug"], [], 1, Monday, null);
        var row = Assert.Single(r.ByType);
        Assert.Equal(ProjectForecast.DefaultDays, row.TypicalDays);
        Assert.Equal(0, row.BasedOn);
    }

    [Fact]
    public void NothingOpenIsNotForecast()
    {
        // No open work: nothing to forecast, so the status says so (the endpoint then gives no finish date).
        var r = ProjectForecast.Build([], [], 1, Monday, new DateOnly(2026, 11, 30));
        Assert.Equal("nothing-to-forecast", r.Status);
    }
}

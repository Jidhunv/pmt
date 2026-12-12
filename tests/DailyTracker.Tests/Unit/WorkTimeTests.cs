using DailyTracker.Api.Data;
using DailyTracker.Api.Services;
using Xunit;

namespace DailyTracker.Tests.Unit;

public class WorkTimeTests
{
    private static readonly DateTimeOffset Noon = new(2026, 1, 5, 12, 0, 0, TimeSpan.Zero);

    private static WorkTimer Timer(double fromHours, double? toHours) =>
        new() { StartedAt = Noon.AddHours(fromHours), StoppedAt = toHours is { } h ? Noon.AddHours(h) : null };

    [Fact]
    public void ARunningTimerCountsUpToNow() =>
        Assert.Equal(3 * 3600, WorkTime.Seconds([Timer(-4, -2), Timer(-1, null)], Noon));

    [Fact]
    public void OnlyTimeInsideThePeriodCounts() =>
        Assert.Equal(2 * 3600, WorkTime.Seconds([Timer(-3, 1)], Noon.AddHours(-2), Noon, Noon.AddHours(5)));

    [Fact]
    public void RemainingTimeGoesNegative()
    {
        Assert.Equal(600, WorkTime.RemainingSeconds(60, 3000));
        Assert.Equal(-600, WorkTime.RemainingSeconds(60, 4200));
        Assert.Null(WorkTime.RemainingSeconds(null, 4200));
    }

    [Fact]
    public void EfficiencyComparesTheEstimateWithTheTimeTaken()
    {
        Assert.Equal(100, WorkTime.EfficiencyPct(3600, 3600));
        Assert.Equal(50, WorkTime.EfficiencyPct(3600, 7200));
        Assert.Equal(200, WorkTime.EfficiencyPct(3600, 1800));
        Assert.Null(WorkTime.EfficiencyPct(0, 100));
        Assert.Null(WorkTime.EfficiencyPct(100, 0));
    }
}

using DailyTracker.Api.Config;
using Xunit;

namespace DailyTracker.Tests.Unit;

// The app's timezone setting works with either the IANA name or the Windows name, so an older server does not stop at startup.
public class TimeZoneTests
{
    [Theory]
    [InlineData("Asia/Kolkata")]
    [InlineData("India Standard Time")]
    public void BothNamesForIndiaResolve(string id)
    {
        var zone = AppSettings.FindZone(id);
        Assert.Equal(TimeSpan.FromHours(5.5), zone.BaseUtcOffset);
    }

    [Fact]
    public void AnUnknownTimezoneGivesAClearMessage()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => AppSettings.FindZone("Not/AZone"));
        Assert.Contains("DT_TIMEZONE", ex.Message);
    }
}

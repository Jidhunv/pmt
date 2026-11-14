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

    // A server with no timezone data at all (the production failure) must still start with India time.
    [Theory]
    [InlineData("Asia/Kolkata")]
    [InlineData("India Standard Time")]
    [InlineData("  \"Asia/Kolkata\" ")]
    public void IndiaStillResolvesWhenTheServerHasNoZoneData(string id)
    {
        static TimeZoneInfo NoZones(string _) => throw new TimeZoneNotFoundException();
        var zone = AppSettings.FindZone(id, NoZones);
        Assert.Equal(TimeSpan.FromHours(5.5), zone.BaseUtcOffset);
        Assert.False(zone.SupportsDaylightSavingTime);
        Assert.Equal(new DateTime(2026, 11, 8, 15, 30, 0), TimeZoneInfo.ConvertTimeFromUtc(new DateTime(2026, 11, 8, 10, 0, 0, DateTimeKind.Utc), zone));
    }

    [Theory]
    [InlineData(" Asia/Kolkata ")]
    [InlineData("'India Standard Time'")]
    public void StraySpacesAndQuotesFromEnvAreIgnored(string id)
    {
        Assert.Equal(TimeSpan.FromHours(5.5), AppSettings.FindZone(id).BaseUtcOffset);
    }
}

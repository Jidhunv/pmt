using System.Net;
using System.Net.Http.Json;
using DailyTracker.Tests;
using Xunit;

namespace DailyTracker.Tests.Integration;

public class RateLimitTests(RateLimitFixture app) : IClassFixture<RateLimitFixture>
{
    [Fact]
    public async Task LoginIsRateLimitedPerAddress()
    {
        using var http = app.Factory.CreateClient();
        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 11; i++)
        {
            var r = await http.PostAsJsonAsync("/api/auth/login", new { username = "nobody", password = Secret.New() });
            statuses.Add(r.StatusCode);
        }
        Assert.All(statuses.Take(10), s => Assert.Equal(HttpStatusCode.Unauthorized, s));
        Assert.Equal(HttpStatusCode.TooManyRequests, statuses[10]);
    }
}

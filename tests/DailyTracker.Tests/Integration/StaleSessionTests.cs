using System.Net;
using System.Net.Http.Json;
using Npgsql;
using Xunit;

namespace DailyTracker.Tests.Integration;

// Regression: a session left open from an earlier day used to be closed with a local timezone offset,
// which PostgreSQL rejects, so the next login failed with a server error.
public class StaleSessionTests(AppFixture app) : IClassFixture<AppFixture>
{
    [Fact]
    public async Task LoginSucceedsAfterAnOpenSessionFromAnEarlierDay()
    {
        await using (var conn = app.RawConnection())
        {
            await conn.OpenAsync();
            await using var insert = new NpgsqlCommand(
                "INSERT INTO attendance (\"Id\", \"UserId\", \"Date\", \"LoginAt\", \"LogoutAt\", \"AutoClosed\") " +
                "SELECT gen_random_uuid(), \"Id\", CURRENT_DATE - 2, now() - interval '2 days', NULL, false " +
                "FROM users WHERE \"Username\" = @u", conn);
            insert.Parameters.AddWithValue("u", app.AdminUsername);
            await insert.ExecuteNonQueryAsync();
        }

        using var http = app.Factory.CreateClient();
        var response = await http.PostAsJsonAsync("/api/auth/login", new { username = app.AdminUsername, password = app.AdminPassword });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}

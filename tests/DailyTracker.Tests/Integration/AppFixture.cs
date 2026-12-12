using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Npgsql;
using Xunit;

// Integration tests share process-wide environment variables, so they must not run in parallel.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace DailyTracker.Tests.Integration;

// Each test class gets its own freshly created PostgreSQL database, dropped afterwards.
// Connection details come from the same .env file as the app. Only the throwaway admin password is generated here.
public class AppFixture : IAsyncLifetime
{
    private readonly string _dbName = "dt_test_" + Guid.NewGuid().ToString("N")[..12];
    private readonly string _adminConn = Environment.GetEnvironmentVariable("DT_TEST_PG_ADMIN")
        ?? "Host=localhost;Port=5432;Username=postgres;Database=postgres";

    // Functional tests log in many times from one address, so they get a high limit. The rate-limit test overrides it.
    protected virtual int LoginRatePerMinute => 1000;

    public WebApplicationFactory<Program> Factory { get; private set; } = null!;
    public string AdminUsername => "admin";
    public string AdminPassword { get; } = "Adm-" + Convert.ToBase64String(RandomNumberGenerator.GetBytes(18));

    public async Task InitializeAsync()
    {
        await using (var conn = new NpgsqlConnection(_adminConn))
        {
            await conn.OpenAsync();
            await using var cmd = new NpgsqlCommand($"CREATE DATABASE \"{_dbName}\" OWNER dailytracker", conn);
            await cmd.ExecuteNonQueryAsync();
        }

        Environment.SetEnvironmentVariable("DT_DB_NAME", _dbName);
        Environment.SetEnvironmentVariable("DT_ADMIN_USERNAME", AdminUsername);
        Environment.SetEnvironmentVariable("DT_ADMIN_PASSWORD", AdminPassword);
        Environment.SetEnvironmentVariable("DT_LOGIN_RATE_PER_MIN", LoginRatePerMinute.ToString());

        Factory = new WebApplicationFactory<Program>();
        using var warmup = Factory.CreateClient(); // starts the host: runs migrations and creates the admin
        await warmup.GetAsync("/api/health");
    }

    public async Task DisposeAsync()
    {
        Factory.Dispose();
        await using var conn = new NpgsqlConnection(_adminConn);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{_dbName}\" WITH (FORCE)", conn);
        await cmd.ExecuteNonQueryAsync();
    }

    // Raw connection to this fixture's database, used to check what is actually stored on disk.
    public NpgsqlConnection RawConnection()
    {
        var builder = new NpgsqlConnectionStringBuilder
        {
            Host = Environment.GetEnvironmentVariable("DT_DB_HOST"),
            Port = int.Parse(Environment.GetEnvironmentVariable("DT_DB_PORT") ?? "5432"),
            Database = _dbName,
            Username = Environment.GetEnvironmentVariable("DT_DB_USER"),
            Password = Environment.GetEnvironmentVariable("DT_DB_PASSWORD"),
        };
        return new NpgsqlConnection(builder.ConnectionString);
    }
}

public static class ApiClient
{
    // A new product for a test project. Projects need one now, so the tests make one each time.
    public static async Task<string> NewProduct(this HttpClient http)
    {
        var r = await http.PostAsJsonAsync("/api/products", new { name = "Product " + Guid.NewGuid().ToString("N")[..8] });
        r.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await r.Content.ReadAsStringAsync());
        return doc.RootElement.GetProperty("id").GetString()!;
    }

    public static Task<HttpResponseMessage> LoginRaw(this HttpClient http, string username, string password) =>
        http.PostAsJsonAsync("/api/auth/login", new { username, password });

    public static async Task<string> LoginToken(this HttpClient http, string username, string password)
    {
        var r = await http.LoginRaw(username, password);
        r.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await r.Content.ReadAsStringAsync());
        return doc.RootElement.GetProperty("token").GetString()!;
    }

    public static HttpClient As(this HttpClient http, string token)
    {
        http.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        return http;
    }
}

public sealed class RateLimitFixture : AppFixture
{
    protected override int LoginRatePerMinute => 10;
}

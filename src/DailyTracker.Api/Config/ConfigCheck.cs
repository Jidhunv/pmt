using Npgsql;

namespace DailyTracker.Api.Config;

// "dotnet DailyTracker.Api.dll --check-config" prints the settings the app really loaded and tries the database
// with the app's own connection code, then exits. Secret values are never printed, only whether they are set.
public static class ConfigCheck
{
    private static readonly string[] PlainSettings =
        ["DT_DB_HOST", "DT_DB_PORT", "DT_DB_NAME", "DT_DB_USER", "DT_DB_SSLMODE", "DT_TIMEZONE", "DT_LATE_AFTER", "DT_ADMIN_USERNAME"];

    private static readonly string[] SecretSettings = ["DT_DB_PASSWORD", "DT_DATA_KEY", "DT_DATA_KEY_PREVIOUS", "DT_ID_KEY", "DT_JWT_KEY", "DT_ADMIN_PASSWORD"];

    public static async Task<int> RunAsync(EnvLoadResult env)
    {
        var ok = true;
        Console.WriteLine("DailyTracker configuration check (secret values are never printed)");
        Console.WriteLine($"  Working folder : {Directory.GetCurrentDirectory()}");
        Console.WriteLine($"  App folder     : {AppContext.BaseDirectory}");
        Console.WriteLine($"  Running as     : {Environment.UserDomainName}\\{Environment.UserName}");
        Console.WriteLine();
        Console.WriteLine(".env search (first one found is used):");
        foreach (var path in env.Searched)
            Console.WriteLine($"  {path}{(path == env.LoadedPath ? "   <- LOADED" : "   (not there)")}");
        if (env.LoadedPath is null)
        {
            Console.WriteLine("FAIL  No .env file found.");
            ok = false;
        }
        else
        {
            Console.WriteLine($"  Last changed   : {File.GetLastWriteTime(env.LoadedPath):yyyy-MM-dd HH:mm}");
            Console.WriteLine($"  Encoding       : {DescribeEncoding(env.LoadedPath)}");
        }

        Console.WriteLine();
        Console.WriteLine("Settings the app is using:");
        foreach (var name in PlainSettings)
        {
            var value = Environment.GetEnvironmentVariable(name);
            Console.WriteLine($"  {name,-18} {(string.IsNullOrEmpty(value) ? "(not set)" : value),-30} [{Source(env, name, value)}]");
        }
        foreach (var name in SecretSettings)
        {
            var value = Environment.GetEnvironmentVariable(name);
            var shown = string.IsNullOrEmpty(value) ? "(not set)" : $"set, {value.Length} characters";
            Console.WriteLine($"  {name,-18} {shown,-30} [{Source(env, name, value)}]");
        }

        Console.WriteLine();
        AppSettings settings;
        try
        {
            settings = AppSettings.FromEnvironment();
            Console.WriteLine("OK    All required settings are present.");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"FAIL  {ex.Message}");
            return 1;
        }

        // On an empty database the first start creates the admin from these values, and stops if the password is too weak.
        var adminError = DailyTracker.Api.Security.PasswordPolicy.Validate(settings.AdminPassword, settings.AdminUsername);
        if (adminError is null) Console.WriteLine("OK    DT_ADMIN_PASSWORD meets the password rules.");
        else Console.WriteLine($"WARN  DT_ADMIN_PASSWORD: {adminError} (the first start on an empty database will stop on this)");

        try
        {
            var zone = AppSettings.FindZone(settings.TimeZoneId);
            Console.WriteLine($"OK    Timezone '{settings.TimeZoneId}' -> {zone.Id}, UTC offset {zone.BaseUtcOffset}");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"FAIL  {ex.Message}");
            ok = false;
        }

        try
        {
            await using var conn = new NpgsqlConnection(settings.ConnectionString);
            await conn.OpenAsync();
            await using var cmd = new NpgsqlCommand(
                "select current_user, current_database(), to_regclass('\"__EFMigrationsHistory\"') is not null", conn);
            await using var reader = await cmd.ExecuteReaderAsync();
            await reader.ReadAsync();
            var hasSchema = reader.GetBoolean(2);
            Console.WriteLine($"OK    Database login as '{reader.GetString(0)}' on '{reader.GetString(1)}'" +
                              (hasSchema ? " (tables exist)" : " (empty: tables are created on first start)"));
        }
        catch (PostgresException ex)
        {
            Console.WriteLine($"FAIL  Database: {ex.SqlState} {ex.MessageText}");
            if (ex.SqlState == "28P01")
                Console.WriteLine("      PostgreSQL rejects DT_DB_PASSWORD for DT_DB_USER shown above. Set the same password on that role.");
            ok = false;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"FAIL  Database: {ex.GetBaseException().Message}");
            ok = false;
        }

        Console.WriteLine();
        Console.WriteLine(ok ? "Result: OK. The app should start." : "Result: problems found (see FAIL lines).");
        return ok ? 0 : 1;
    }

    private static string Source(EnvLoadResult env, string name, string? value)
    {
        if (env.PreExisting.Contains(name)) return "Windows environment variable (overrides .env)";
        if (!string.IsNullOrEmpty(value) && env.LoadedPath is not null) return $"from {env.LoadedPath}";
        return "not set, app default";
    }

    private static string DescribeEncoding(string path)
    {
        var head = new byte[3];
        using (var fs = File.OpenRead(path)) _ = fs.Read(head, 0, 3);
        if (head[0] == 0xFF && head[1] == 0xFE) return "UTF-16 LE (works, but UTF-8 is safer)";
        if (head[0] == 0xFE && head[1] == 0xFF) return "UTF-16 BE (works, but UTF-8 is safer)";
        if (head[0] == 0xEF && head[1] == 0xBB && head[2] == 0xBF) return "UTF-8 with BOM";
        return "UTF-8 / ANSI";
    }
}

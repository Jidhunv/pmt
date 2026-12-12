using Npgsql;

namespace DailyTracker.Api.Config;

// Attendance rules configured from .env (DT_TIMEZONE, DT_LATE_AFTER).
public sealed record AttendanceRules(TimeZoneInfo Zone, TimeOnly LateAfter);

// Every secret comes from the .env file (or real environment variables). Nothing secret is stored in code or appsettings.
// Missing values stop the app at startup with a message naming the variable, never the value.
public sealed record AppSettings(
    string ConnectionString,
    string DataKey,
    IReadOnlyList<string> PreviousDataKeys,
    string IdKey,
    string JwtKey,
    string AdminUsername,
    string AdminPassword,
    string TimeZoneId,
    string LateAfter,
    int LoginRatePerMinute,
    string OllamaUrl,
    string OllamaModel)
{
    public static AppSettings FromEnvironment()
    {
        var builder = new NpgsqlConnectionStringBuilder
        {
            Host = Required("DT_DB_HOST"),
            Port = int.Parse(Optional("DT_DB_PORT", "5432")),
            Database = Required("DT_DB_NAME"),
            Username = Required("DT_DB_USER"),
            Password = Required("DT_DB_PASSWORD"),
            SslMode = Enum.Parse<SslMode>(Optional("DT_DB_SSLMODE", "Prefer"), ignoreCase: true),
        };

        var jwtKey = Required("DT_JWT_KEY");
        if (jwtKey.Length < 32) throw new InvalidOperationException("DT_JWT_KEY must be at least 32 characters.");

        return new AppSettings(
            ConnectionString: builder.ConnectionString,
            DataKey: Required("DT_DATA_KEY"),
            // Older data keys, kept only so their values can be read until they are re-encrypted (comma separated).
            PreviousDataKeys: Optional("DT_DATA_KEY_PREVIOUS", "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            // Derives the record ID tokens. Separate from the data key, so rotating the data key does not change any ID.
            IdKey: Required("DT_ID_KEY"),
            JwtKey: jwtKey,
            AdminUsername: Optional("DT_ADMIN_USERNAME", "admin"),
            AdminPassword: Required("DT_ADMIN_PASSWORD"),
            TimeZoneId: Optional("DT_TIMEZONE", "Asia/Kolkata"),
            LateAfter: Optional("DT_LATE_AFTER", "10:00"),
            LoginRatePerMinute: int.Parse(Optional("DT_LOGIN_RATE_PER_MIN", "10")),
            OllamaUrl: Optional("DT_OLLAMA_URL", "http://localhost:11434"),
            OllamaModel: Optional("DT_OLLAMA_MODEL", "gemma4:latest"));
    }

    // Used when the server cannot convert between IANA and Windows names (for example when ICU data is missing).
    private static readonly Dictionary<string, string> KnownWindowsIds = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Asia/Kolkata"] = "India Standard Time",
        ["Asia/Calcutta"] = "India Standard Time",
        ["Asia/Dubai"] = "Arabian Standard Time",
        ["Asia/Singapore"] = "Singapore Standard Time",
        ["Europe/London"] = "GMT Standard Time",
        ["Europe/Berlin"] = "W. Europe Standard Time",
        ["America/New_York"] = "Eastern Standard Time",
        ["UTC"] = "UTC",
    };

    // Zones with no daylight saving can be built from their fixed offset when the server has no data for them at all.
    private static readonly Dictionary<string, (TimeSpan Offset, string Name)> FixedOffsetZones = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Asia/Kolkata"] = (new TimeSpan(5, 30, 0), "India Standard Time"),
        ["Asia/Calcutta"] = (new TimeSpan(5, 30, 0), "India Standard Time"),
        ["India Standard Time"] = (new TimeSpan(5, 30, 0), "India Standard Time"),
        ["Asia/Dubai"] = (new TimeSpan(4, 0, 0), "Arabian Standard Time"),
        ["Arabian Standard Time"] = (new TimeSpan(4, 0, 0), "Arabian Standard Time"),
        ["Asia/Singapore"] = (new TimeSpan(8, 0, 0), "Singapore Standard Time"),
        ["Singapore Standard Time"] = (new TimeSpan(8, 0, 0), "Singapore Standard Time"),
        ["UTC"] = (TimeSpan.Zero, "UTC"),
    };

    // Older Windows servers may not recognise IANA names such as Asia/Kolkata (or the reverse), so both forms are tried.
    public static TimeZoneInfo FindZone(string id) => FindZone(id, TimeZoneInfo.FindSystemTimeZoneById);

    // The lookup is passed in so tests can stand in for a server that has no timezone data.
    public static TimeZoneInfo FindZone(string id, Func<string, TimeZoneInfo> lookup)
    {
        // A value copied into .env can carry stray spaces or quotes.
        id = (id ?? "").Trim().Trim('"', '\'').Trim();

        var candidates = new List<string> { id };
        if (TimeZoneInfo.TryConvertIanaIdToWindowsId(id, out var windows)) candidates.Add(windows);
        if (TimeZoneInfo.TryConvertWindowsIdToIanaId(id, out var iana)) candidates.Add(iana);
        if (KnownWindowsIds.TryGetValue(id, out var known)) candidates.Add(known);
        foreach (var candidate in candidates)
        {
            try { return lookup(candidate); }
            catch (TimeZoneNotFoundException) { }
            catch (InvalidTimeZoneException) { }
        }

        // Last resort: these zones never change their clocks, so a fixed offset gives the same times.
        if (FixedOffsetZones.TryGetValue(id, out var fixedZone))
            return TimeZoneInfo.CreateCustomTimeZone(fixedZone.Name, fixedZone.Offset, fixedZone.Name, fixedZone.Name);

        throw new InvalidOperationException(
            $"DT_TIMEZONE '{id}' is not a timezone on this server. Use an IANA name such as Asia/Kolkata, or a Windows name such as India Standard Time.");
    }

    private static string Required(string name)
    {
        var value = Environment.GetEnvironmentVariable(name);
        if (string.IsNullOrWhiteSpace(value))
            throw new InvalidOperationException($"Missing {name}. Set it in the .env file (see .env.example).");
        return value;
    }

    private static string Optional(string name, string fallback) =>
        Environment.GetEnvironmentVariable(name) is { Length: > 0 } v ? v : fallback;
}

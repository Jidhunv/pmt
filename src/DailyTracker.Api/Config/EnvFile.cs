namespace DailyTracker.Api.Config;

// What happened when the .env file was loaded: which file, where it looked, and which settings were already
// set as real environment variables (those win over the file).
public sealed record EnvLoadResult(string? LoadedPath, IReadOnlyList<string> Searched, IReadOnlySet<string> PreExisting);

public static class EnvFile
{
    // IIS starts the app in a folder of its own choosing, so the search starts from the working folder, then from
    // the app's own folder, and walks up from each. The first .env found is loaded. Real environment variables
    // take precedence over the file.
    public static EnvLoadResult Load()
    {
        var preExisting = Environment.GetEnvironmentVariables().Keys.Cast<string>()
            .Where(k => k.StartsWith("DT_", StringComparison.OrdinalIgnoreCase))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var searched = new List<string>();
        foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            for (var dir = new DirectoryInfo(start); dir is not null; dir = dir.Parent)
            {
                var candidate = Path.Combine(dir.FullName, ".env");
                searched.Add(candidate);
                if (!File.Exists(candidate)) continue;
                DotNetEnv.Env.Load(candidate, new DotNetEnv.LoadOptions(clobberExistingVars: false));
                return new EnvLoadResult(candidate, searched, preExisting);
            }
        }
        return new EnvLoadResult(null, searched, preExisting);
    }
}

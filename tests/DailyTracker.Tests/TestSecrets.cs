using System.Security.Cryptography;

namespace DailyTracker.Tests;

// Credentials used by tests are generated for each run, so no password is ever written into source.
public static class Secret
{
    public static string New() => "T-" + Convert.ToBase64String(RandomNumberGenerator.GetBytes(18));
}

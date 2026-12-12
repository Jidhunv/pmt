using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using DailyTracker.Api.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.IdentityModel.Tokens;

namespace DailyTracker.Api.Security;

public static class PasswordPolicy
{
    // NIST SP 800-63B style: length matters more than composition; block trivially short passwords.
    public static string? Validate(string? password, string username)
    {
        if (string.IsNullOrEmpty(password) || password.Length < 12) return "Password must be at least 12 characters.";
        if (password.Length > 128) return "Password must be at most 128 characters.";
        if (string.Equals(password, username, StringComparison.OrdinalIgnoreCase)) return "Password cannot equal the username.";
        return null;
    }
}

// ASP.NET Core's PasswordHasher: PBKDF2-HMAC-SHA512, per-user random salt, high iteration count, versioned format.
public sealed class PasswordService(PasswordHasher<AppUser> hasher)
{
    public string Hash(AppUser user, string password) => hasher.HashPassword(user, password);

    public bool Verify(AppUser user, string password) =>
        hasher.VerifyHashedPassword(user, user.PasswordHash, password) != PasswordVerificationResult.Failed;
}

public sealed class TokenService(Config.AppSettings settings)
{
    public const string Issuer = "dailytracker";
    public const string Audience = "dailytracker-web";
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(8);

    public string Issue(AppUser user)
    {
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(settings.JwtKey));
        var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
        var claims = new[]
        {
            new Claim(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
            new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
            new Claim(ClaimTypes.Role, user.Role),
            new Claim("name", user.Name),
            new Claim("stamp", user.SecurityStamp.ToString()),
        };
        var token = new JwtSecurityToken(Issuer, Audience, claims, expires: DateTime.UtcNow.Add(Lifetime), signingCredentials: creds);
        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    public static TokenValidationParameters Parameters(string jwtKey) => new()
    {
        ValidateIssuer = true,
        ValidIssuer = Issuer,
        ValidateAudience = true,
        ValidAudience = Audience,
        ValidateIssuerSigningKey = true,
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey)),
        ValidateLifetime = true,
        ClockSkew = TimeSpan.FromMinutes(1),
        ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
        RoleClaimType = ClaimTypes.Role,
        NameClaimType = "name",
    };
}

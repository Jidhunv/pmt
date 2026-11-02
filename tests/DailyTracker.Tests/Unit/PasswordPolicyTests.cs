using DailyTracker.Api.Security;
using DailyTracker.Tests;
using Xunit;

namespace DailyTracker.Tests.Unit;

public class PasswordPolicyTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("short")]
    [InlineData("elevenchars")]
    public void RejectsShortPasswords(string? password) =>
        Assert.NotNull(PasswordPolicy.Validate(password, "someone"));

    [Fact]
    public void RejectsPasswordEqualToUsername() =>
        Assert.NotNull(PasswordPolicy.Validate("Jidhun.Varghese", "jidhun.varghese"));

    [Fact]
    public void RejectsOverlongPasswords() =>
        Assert.NotNull(PasswordPolicy.Validate(new string('a', 129), "someone"));

    [Fact]
    public void AcceptsLongEnoughPassword() =>
        Assert.Null(PasswordPolicy.Validate(Secret.New(), "someone"));
}

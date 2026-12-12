using DailyTracker.Api.Config;
using DailyTracker.Api.Data;
using Xunit;

namespace DailyTracker.Tests.Unit;

// The role grid is a view over the permission keys. These tests make sure no key is lost, built-in roles convert
// exactly, and the grid cannot grant anything an area does not allow.
public class AccessModelTests
{
    private static Dictionary<string, string[]> GrantsOf(IEnumerable<AccessModel.GridRow> rows) =>
        rows.Where(r => r.Granted.Length > 0).ToDictionary(r => r.Area, r => r.Granted);

    [Fact]
    public void EveryPermissionKeyIsCoveredByAnArea()
    {
        var covered = AccessModel.Areas.SelectMany(a => a.Grants.Values).SelectMany(k => k).ToHashSet();
        Assert.Equal(Perm.All.OrderBy(x => x), covered.OrderBy(x => x));
    }

    [Fact]
    public void BuiltInRolesConvertToTheGridAndBackExactly()
    {
        foreach (var (key, _, _, permissions) in DefaultRoles.All.Where(r => r.Key != BuiltInRoles.Admin))
        {
            var rows = AccessModel.Derive(permissions, null);
            var (back, _) = AccessModel.Compile(GrantsOf(rows), new Dictionary<string, string>());
            Assert.True(
                permissions.OrderBy(x => x).SequenceEqual(back.Split(',').OrderBy(x => x)),
                $"Role {key} does not survive the grid: had {string.Join(',', permissions.OrderBy(x => x))}, got {back}");
        }
    }

    [Fact]
    public void UnavailableActionCannotBeGranted()
    {
        // Projects has no permission behind Delete yet.
        Assert.Throws<ArgumentException>(() => AccessModel.Compile(
            new Dictionary<string, string[]> { ["projects"] = ["delete"] }, new Dictionary<string, string>()));
    }

    [Fact]
    public void UnknownAreaAndActionAreRefused()
    {
        Assert.Throws<ArgumentException>(() => AccessModel.Compile(new Dictionary<string, string[]> { ["nope"] = ["view"] }, new Dictionary<string, string>()));
        Assert.Throws<ArgumentException>(() => AccessModel.Compile(new Dictionary<string, string[]> { ["projects"] = ["print"] }, new Dictionary<string, string>()));
        Assert.Throws<ArgumentException>(() => AccessModel.Compile(new Dictionary<string, string[]>(), new Dictionary<string, string> { ["nope"] = "all" }));
    }

    [Fact]
    public void SelfScopeIsRefusedForAnAreaThatIsAllOnly()
    {
        Assert.Throws<ArgumentException>(() => AccessModel.Compile(
            new Dictionary<string, string[]>(), new Dictionary<string, string> { ["users"] = "self" }));
    }

    [Fact]
    public void ScopeDefaultsToAllAndIsStoredPerArea()
    {
        var (_, scopes) = AccessModel.Compile(new Dictionary<string, string[]>(), new Dictionary<string, string> { ["work"] = "self" });
        var parsed = AccessModel.ParseScopes(scopes);
        Assert.Equal("self", parsed["work"]);
        Assert.Equal("all", parsed["projects"]);
        Assert.Equal(AccessModel.Areas.Length, parsed.Count);
    }

    [Fact]
    public void ActionNeedsEveryKeyItRequires()
    {
        // Work update needs both work.edit and tasks.assign. With only work.edit, Update is not granted.
        var rows = AccessModel.Derive(["work.edit"], null);
        var work = rows.Single(r => r.Area == "work");
        Assert.DoesNotContain("update", work.Granted);
        Assert.Contains("read", work.Granted);
    }
}

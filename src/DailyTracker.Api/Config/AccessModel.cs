using DailyTracker.Api.Data;

namespace DailyTracker.Api.Config;

// The role grid: each area, the actions it has, and the permission keys each action needs.
// A role stores the same permission keys as before, so enforcement is unchanged. The grid is a view over those keys.
// An action with no keys yet is "not available": it shows in the editor but cannot be granted.
// Scope (Self or All) is stored per area. Self is offered only where the server enforces it (SelfScope: work and team).
// Every other area is All only and cannot be set to Self.
public static class AccessModel
{
    public const string Self = "self";
    public const string All = "all";
    public static readonly string[] Actions = ["view", "read", "update", "delete", "export"];

    public sealed record Area(string Key, string Label, string[] Scopes, IReadOnlyDictionary<string, string[]> Grants);

    public sealed record GridRow(string Area, string[] Granted, string Scope);

    private static readonly string[] BothScopes = [Self, All];
    private static readonly string[] AllOnly = [All];

    private static IReadOnlyDictionary<string, string[]> G(params (string Action, string[] Keys)[] pairs) =>
        pairs.ToDictionary(p => p.Action, p => p.Keys);

    private static string[] K(params string[] keys) => keys;

    public static readonly Area[] Areas =
    [
        new("my-day", "My day (daily log)", AllOnly, G(
            ("view", K(Perm.LogWork)), ("read", K(Perm.LogWork)), ("update", K(Perm.LogWork)), ("export", K(Perm.Export)))),
        new("team", "Team and attendance", BothScopes, G(
            ("view", K(Perm.ViewTeam)), ("read", K(Perm.ViewTeam)), ("update", K(Perm.ManageAttendance)), ("delete", K(Perm.ManageAttendance)), ("export", K(Perm.Export)))),
        new("work", "Work (tasks, bugs, features, epics)", BothScopes, G(
            ("view", K(Perm.ViewTeam)), ("read", K(Perm.EditWork)), ("update", K(Perm.EditWork, Perm.AssignTasks)), ("export", K(Perm.Export)))),
        new("sprints", "Sprints", AllOnly, G(
            ("view", K(Perm.ViewTeam)), ("read", K(Perm.ManageSprints)), ("update", K(Perm.ManageSprints)))),
        new("projects", "Projects", AllOnly, G(
            ("view", K(Perm.ViewTeam)), ("read", K(Perm.ManageProjects)), ("update", K(Perm.ManageProjects)), ("export", K(Perm.Export)))),
        new("stages", "Stages", AllOnly, G(
            ("view", K(Perm.ViewTeam)), ("read", K(Perm.AnswerStages)), ("update", K(Perm.CompleteStages)))),
        new("reports", "Reports (own and team)", AllOnly, G(
            ("view", K(Perm.ReportOwn)), ("read", K(Perm.ReportTeam)), ("export", K(Perm.Export)))),
        new("staff-compare", "Staff comparison and incentives", AllOnly, G(
            ("read", K(Perm.ReportCompare)))),
        new("management", "Management reports", AllOnly, G(
            ("read", K(Perm.ReportManagement)), ("export", K(Perm.Export)))),
        new("clients", "Clients (customer metrics)", AllOnly, G(
            ("view", K(Perm.CustomerMetrics)), ("read", K(Perm.CustomerMetrics)), ("update", K(Perm.CustomerMetrics)))),
        new("costs", "Project costs and suppliers", AllOnly, G(
            ("view", K(Perm.ViewCost)), ("read", K(Perm.ViewCost)), ("update", K(Perm.ManageCosts)), ("delete", K(Perm.ManageCosts)))),
        new("hourly-cost", "Hourly cost of each person", AllOnly, G(
            ("read", K(Perm.ManageCost)), ("update", K(Perm.ManageCost)))),
        new("task-hours", "Task hours (planned time)", AllOnly, G(
            ("read", K(Perm.SetHours)), ("update", K(Perm.SetHours)))),
        new("users", "Users", AllOnly, G(
            ("view", K(Perm.ManageUsers)), ("read", K(Perm.ManageUsers)), ("update", K(Perm.ManageUsers)), ("delete", K(Perm.ManageUsers)))),
        new("roles", "Roles", AllOnly, G(
            ("view", K(Perm.ManageRoles)), ("read", K(Perm.ManageRoles)), ("update", K(Perm.ManageRoles)), ("delete", K(Perm.ManageRoles)))),
        new("audit", "Audit trail", AllOnly, G(
            ("view", K(Perm.ViewAudit)), ("read", K(Perm.ViewAudit)), ("export", K(Perm.Export)))),
        new("ai", "AI settings", AllOnly, G(
            ("view", K(Perm.ManageAi)), ("read", K(Perm.ManageAi)), ("update", K(Perm.ManageAi)))),
        new("releases", "Releases", AllOnly, G(
            ("read", K(Perm.ApproveReleases)), ("update", K(Perm.ApproveReleases)))),
        new("ops", "Operations checks", AllOnly, G(
            ("read", K(Perm.AnswerOps)), ("update", K(Perm.AnswerOps)))),
        new("portal", "Client portal", AllOnly, G(
            ("view", K(Perm.UsePortal)), ("read", K(Perm.UsePortal)), ("update", K(Perm.UsePortal)))),
    ];

    public static Area? Find(string key) => Areas.FirstOrDefault(a => a.Key == key);

    // Which actions an area has at all, and which of them are available now (have keys).
    public static bool IsAvailable(Area area, string action) =>
        area.Grants.TryGetValue(action, out var keys) && keys.Length > 0;

    // An action is granted when every key it needs is on the role.
    public static IReadOnlyList<GridRow> Derive(IEnumerable<string> permissions, string? scopesText)
    {
        var have = permissions.ToHashSet();
        var scopes = ParseScopes(scopesText);
        return Areas.Select(a =>
        {
            var granted = Actions.Where(act => IsAvailable(a, act) && a.Grants[act].All(have.Contains)).ToArray();
            var scope = scopes.GetValueOrDefault(a.Key, All);
            if (!a.Scopes.Contains(scope)) scope = All;
            return new GridRow(a.Key, granted, scope);
        }).ToList();
    }

    // Turns the grid back into permission keys and a scope text. Anything not allowed by the area is refused.
    public static (string Permissions, string Scopes) Compile(IReadOnlyDictionary<string, string[]> grants, IReadOnlyDictionary<string, string> scopes)
    {
        var keys = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var (areaKey, actions) in grants)
        {
            var area = Find(areaKey) ?? throw new ArgumentException($"Unknown area: {areaKey}");
            foreach (var act in actions)
            {
                if (!Actions.Contains(act)) throw new ArgumentException($"Unknown action: {act}");
                if (!IsAvailable(area, act)) throw new ArgumentException($"{area.Label}: {act} is not available yet.");
                foreach (var k in area.Grants[act]) keys.Add(k);
            }
        }
        var scopeParts = new List<string>();
        foreach (var area in Areas)
        {
            var scope = scopes.GetValueOrDefault(area.Key, All);
            if (!area.Scopes.Contains(scope)) throw new ArgumentException($"{area.Label}: scope {scope} is not allowed.");
            scopeParts.Add($"{area.Key}={scope}");
        }
        foreach (var areaKey in scopes.Keys)
            if (Find(areaKey) is null) throw new ArgumentException($"Unknown area: {areaKey}");
        return (string.Join(',', keys), string.Join(';', scopeParts));
    }

    public static Dictionary<string, string> ParseScopes(string? text)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var part in (text ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var kv = part.Split('=', 2);
            if (kv.Length == 2) result[kv[0]] = kv[1];
        }
        return result;
    }
}

using DailyTracker.Api.Data;

namespace DailyTracker.Api.Config;

// The checklist asked each time an item moves into a stage. Every question must be answered yes before the move happens.
public static class Lifecycle
{
    public sealed record Question(string Key, string Text);

    public static readonly Dictionary<string, Question[]> ChecklistFor = new()
    {
        [ItemStatus.InProgress] =
        [
            new("requirement-agreed", "Has the client's requirement for this item been discussed and agreed?"),
            new("assigned", "Is someone on the team assigned to it?"),
        ],
        [ItemStatus.ReadyForTest] =
        [
            new("self-checked", "Has the developer checked the work against the requirement?"),
            new("test-cases-written", "Are the test cases for this item written?"),
        ],
        [ItemStatus.InTest] =
        [
            new("tester-assigned", "Is a tester assigned to check it?"),
            new("environment-ready", "Is the test environment ready?"),
        ],
        [ItemStatus.Fixed] =
        [
            new("tests-pass", "Do all of its test cases pass?"),
            new("no-critical-bugs", "Are there no open critical or high bugs on it?"),
        ],
        [ItemStatus.Done] =
        [
            new("client-informed", "Has the client been told it is delivered?"),
            new("client-accepted", "Has the client accepted it or confirmed it in writing?"),
        ],
    };

    // The general question that closes every move: the person confirms they have followed the procedure for the stage.
    public const string ProcedureConfirmation = "I confirm I have gone through every procedure and checklist for this stage.";

    // A move is one step forward, or any step back to in development (rework).
    public static bool AllowedMove(string from, string to)
    {
        var a = ItemStatus.Order(from);
        var b = ItemStatus.Order(to);
        if (a < 0 || b < 0 || a == b) return false;
        if (b == a + 1) return true;
        return b == ItemStatus.Order(ItemStatus.InProgress) && b < a;
    }
}

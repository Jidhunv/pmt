using System.Security.Cryptography;
using DailyTracker.Api.Config;
using DailyTracker.Api.Data;
using DailyTracker.Api.Security;
using DailyTracker.Api.Services;
using Xunit;

namespace DailyTracker.Tests.Unit;

public class NewRulesTests
{
    private static string NewKey() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    [Fact]
    public void IdTokenRoundTripsAndHidesTheGuid()
    {
        var ids = new SecureIds(NewKey());
        var id = Guid.NewGuid();
        var token = ids.Encode(id);
        Assert.Equal(22, token.Length);
        Assert.DoesNotContain(id.ToString("N")[..8], token);
        Assert.Equal(id, ids.Decode(token));
    }

    [Fact]
    public void IdTokenIsStableForTheSameKey()
    {
        var key = NewKey();
        var id = Guid.NewGuid();
        Assert.Equal(new SecureIds(key).Encode(id), new SecureIds(key).Encode(id));
    }

    [Fact]
    public void IdTokenFromAnotherKeyDoesNotDecodeToTheSameId()
    {
        var id = Guid.NewGuid();
        var token = new SecureIds(NewKey()).Encode(id);
        Assert.NotEqual(id, new SecureIds(NewKey()).Decode(token));
    }

    [Fact]
    public void RawGuidsAreNotAcceptedAsTokens()
    {
        var ids = new SecureIds(NewKey());
        Assert.Null(ids.Decode(Guid.NewGuid().ToString()));
        Assert.True(SecureIds.LooksLikeRawGuid(Guid.NewGuid().ToString()));
    }

    private static StageDef Stage(bool acceptance) =>
        new("test", "Test stage", "procedure", acceptance, "nature");

    private static Dictionary<string, string> CompleteAnswers(string acceptance = "accepted") => new()
    {
        ["consulted_customer"] = "yes",
        ["timing_agreed"] = "no",
        ["acceptance"] = acceptance,
        ["acceptance_name"] = "Signed Person",
        ["customer_statements"] = "They said it must export PDF.",
    };

    [Fact]
    public void StageWithAllAnswersIsReady()
    {
        Assert.Empty(StageRules.Missing(Stage(true), CompleteAnswers(), 0));
    }

    [Fact]
    public void StageNeedsAcceptanceWhenProcedureRequiresIt()
    {
        var missing = StageRules.Missing(Stage(true), CompleteAnswers("pending"), 0);
        Assert.Contains(missing, m => m.Contains("Customer acceptance is required"));
    }

    [Fact]
    public void OpenCriticalBugsBlockCompletion()
    {
        var missing = StageRules.Missing(Stage(false), CompleteAnswers(), 2);
        Assert.Contains(missing, m => m.Contains("2 open critical or high bug"));
    }

    [Fact]
    public void AgreedTimingMustHaveDetails()
    {
        var answers = CompleteAnswers();
        answers["timing_agreed"] = "yes";
        Assert.Contains(StageRules.Missing(Stage(false), answers, 0), m => m.Contains("agreed dates"));
    }

    [Fact]
    public void MissingRequiredAnswersAreListed()
    {
        var missing = StageRules.Missing(Stage(false), new Dictionary<string, string>(), 0);
        Assert.Contains(missing, m => m.Contains("consulted"));
        Assert.Contains(missing, m => m.Contains("explicitly say"));
    }

    [Fact]
    public void ChoiceAnswersAreCheckedAgainstTheirOptions()
    {
        var acceptance = StageTemplates.FindQuestion("acceptance")!;
        Assert.True(StageRules.ValidAnswer(acceptance, "accepted"));
        Assert.False(StageRules.ValidAnswer(acceptance, "maybe"));
    }

    [Fact]
    public void TimelineStepsLastUntilTheNextStep()
    {
        var item = Guid.NewGuid();
        var start = new DateTimeOffset(2026, 11, 2, 9, 0, 0, TimeSpan.Zero);
        var events = new List<WorkflowEvent>
        {
            new() { Id = 1, ItemId = item, Kind = WorkflowKinds.Started, At = start },
            new() { Id = 2, ItemId = item, Kind = WorkflowKinds.Finished, At = start.AddHours(3) },
            new() { Id = 3, ItemId = item, Kind = WorkflowKinds.GivenForTesting, At = start.AddHours(4) },
        };
        var phases = Calc.Phases(events);
        Assert.Equal(3, phases.Count);
        Assert.Equal(180, phases[0].MinutesToNext);
        Assert.Equal(60, phases[1].MinutesToNext);
        Assert.Null(phases[2].MinutesToNext);
        Assert.Equal("Given for testing", phases[2].Label);
    }
}

using DailyTracker.Api.Config;

namespace DailyTracker.Api.Services;

public static class StageRules
{
    // The reasons a stage cannot be completed yet. An empty list means the procedure is satisfied.
    public static IReadOnlyList<string> Missing(
        StageDef stage,
        IReadOnlyDictionary<string, string> answers,
        int openSevereBugs,
        IReadOnlyList<Config.PrerequisiteDef>? prerequisites = null)
    {
        var missing = new List<string>();
        string Answer(string key) => answers.TryGetValue(key, out var v) ? v.Trim() : "";

        // Every prerequisite of the stage must be recorded: the email sent, the approval received, the check done.
        foreach (var p in prerequisites ?? [])
        {
            if (Answer(p.Key).Length == 0) missing.Add($"Prerequisite: {p.Label}");
        }

        foreach (var q in StageTemplates.Questions.Where(q => q.Required))
        {
            if (Answer(q.Key).Length == 0) missing.Add($"Answer: {q.Label}");
        }

        if (Answer("timing_agreed") == StageTemplates.Yes && Answer("timing_detail").Length == 0)
            missing.Add("Enter the agreed dates and constraints");

        if (Answer("consulted_customer") == StageTemplates.No && stage.RequiresAcceptance)
            missing.Add("The customer must be consulted before acceptance can be sought");

        var acceptance = Answer("acceptance");
        if (stage.RequiresAcceptance && acceptance != "accepted")
            missing.Add($"Customer acceptance is required (currently: {(acceptance.Length == 0 ? "not recorded" : acceptance)})");

        if (acceptance == "accepted" && Answer("acceptance_name").Length == 0)
            missing.Add("Record who gave the acceptance");

        if (openSevereBugs > 0)
            missing.Add($"Fix or close {openSevereBugs} open critical or high bug(s) linked to this stage");

        return missing;
    }

    public static bool ValidAnswer(QuestionDef question, string value) =>
        question.Type == "choice"
            ? question.Options!.Contains(value)
            : value.Length <= 5000;
}

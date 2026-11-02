namespace DailyTracker.Api.Config;

// What must be done, and recorded, before a project stage can be completed.
// Kinds: "email" (an email was sent: record to whom and when), "approval" (the client's approval was received:
// record who approved and when), "verification" (a mandatory check was done: record who checked and when),
// "confirm" (a plain yes-or-no prerequisite).
public sealed record PrerequisiteDef(string Key, string Label, string Kind, string Guidance);

public static class StagePrerequisites
{
    public static readonly Dictionary<string, PrerequisiteDef[]> ByStage = new()
    {
        ["requirements"] =
        [
            new("requirements-email", "Email with the requirements sent to the client", "email", "Record the recipient and the date sent."),
            new("requirements-approval", "Client approval of the requirements received", "approval", "Record the name of the approver and the date."),
        ],
        ["design"] =
        [
            new("plan-email", "Plan and timeline emailed to the client", "email", "Record the recipient and the date sent."),
            new("plan-approval", "Client approval of the plan received", "approval", "Record the name of the approver and the date."),
        ],
        ["development"] =
        [
            new("self-verification", "Developer verified the work against the requirements", "verification", "Record who verified it and the date."),
        ],
        ["internal-testing"] =
        [
            new("test-cases-run", "All test cases run by the testers", "verification", "Record who ran them and the date."),
        ],
        ["uat"] =
        [
            new("uat-email", "UAT invitation emailed to the client", "email", "Record the recipient and the date sent."),
            new("uat-approval", "Client UAT sign-off received", "approval", "Record the name of the signatory and the date."),
        ],
        ["pre-production"] =
        [
            new("rehearsal-verified", "Deployment rehearsal verified", "verification", "Record who verified it and the date."),
            new("go-live-approval", "Client go-live approval requested and received", "approval", "Record the name of the approver and the date."),
        ],
        ["production"] =
        [
            new("deployment-checklist", "Production deployment checklist verified", "verification", "Record who verified it and the date."),
            new("go-live-email", "Go-live notice emailed to the client", "email", "Record the recipient and the date sent."),
        ],
        ["hypercare"] =
        [
            new("closure-email", "Closure notice emailed to the client", "email", "Record the recipient and the date sent."),
            new("closure-approval", "Client confirms closure", "approval", "Record the name of the approver and the date."),
        ],
    };

    public static PrerequisiteDef[] For(string stageKey) =>
        ByStage.TryGetValue(stageKey, out var list) ? list : [];

    public static PrerequisiteDef? Find(string stageKey, string key) =>
        For(stageKey).FirstOrDefault(p => p.Key == key);
}

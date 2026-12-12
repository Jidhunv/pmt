namespace DailyTracker.Api.Config;

public sealed record QuestionDef(
    string Key,
    string Label,
    string Guidance,
    string Type,              // choice | text
    string[]? Options,
    bool Required);

public sealed record StageDef(
    string Key,
    string Name,
    string Procedure,         // what this stage is for, and what "done" means
    bool RequiresAcceptance,  // the client must accept in writing before the stage can be completed
    string Nature);           // used in the portal to explain the stage to a client

public static class StageTemplates
{
    public const string Yes = "yes";
    public const string Partly = "partly";
    public const string No = "no";

    public static readonly QuestionDef[] Questions =
    [
        new("consulted_customer", "Have you consulted the client for this stage?",
            "Record the real conversation: who you spoke to, when, and by which channel. Choose 'no' if the client was not consulted.",
            "choice", [Yes, Partly, No], true),
        new("timing_agreed", "Has the timing for this stage been agreed with the client?",
            "Timing means the start date, the delivery date, and any constraints the client gave.",
            "choice", [Yes, No], true),
        new("timing_detail", "Agreed dates and constraints",
            "Write the agreed dates in full, for example: start 05 Nov 2026, delivery 19 Nov 2026 10:00 IST, no changes after 15 Nov.",
            "text", null, false),
        new("acceptance", "Has the client given acceptance for this stage?",
            "Accepted means the client agreed in writing. Pending means no decision yet. Rejected means the client disagreed.",
            "choice", ["accepted", "pending", "rejected"], true),
        new("acceptance_name", "Name of the person who accepted, and the date",
            "Use the name of the person the client authorised to accept.",
            "text", null, false),
        new("acceptance_comment", "Client's comment on the acceptance",
            "Record any condition or remark the client attached to the decision.",
            "text", null, false),
        new("customer_statements", "What did the client explicitly say?",
            "Quote the client where you can. Explicit statements are requirements, decisions, or complaints in their own words.",
            "text", null, true),
        new("customer_mentions", "What else did the client mention or hint at?",
            "Include concerns, comparisons with other systems, budget or deadline pressure, and anything said in passing.",
            "text", null, false),
        new("bug_notes", "Notes on the bugs raised in this stage",
            "The bug list is shown automatically. Add context here: what the client saw, and what is still unclear.",
            "text", null, false),
    ];

    public static readonly StageDef[] Stages =
    [
        new("requirements", "Requirements gathering",
            "Confirm scope, users, and must-have features with the client. Done when the client has confirmed the requirements in writing.",
            false, "Agreeing what to build."),
        new("design", "Design and planning",
            "Agree the plan, milestones and dates with the client. Done when the timing is agreed and recorded.",
            false, "Agreeing how and when it will be built."),
        new("development", "Development",
            "Build against the agreed requirements. Log daily work and link it to the feature or bug. Done when all planned features are built.",
            false, "The work is being built."),
        new("internal-testing", "Internal testing",
            "Test every feature against its acceptance criteria. Done when every critical and high bug is fixed or closed.",
            false, "Our own testers check the work."),
        new("uat", "User acceptance testing",
            "The client tests real workflows. Done only when the client has accepted in writing.",
            true, "The client tries it and decides whether it is acceptable."),
        new("pre-production", "Pre-production",
            "Rehearse deployment, data migration and performance on a production-like environment. Done when the client agrees the rehearsal results.",
            false, "A full rehearsal before go-live."),
        new("production", "Production release",
            "Release on the agreed date with a rollback plan. Done only when the client has accepted the release in writing.",
            true, "Going live."),
        new("hypercare", "Post-implementation support",
            "Watch the live system for the agreed period and fix issues quickly. Done when the client confirms closure in writing.",
            true, "The first weeks after go-live."),
    ];

    public static StageDef? FindStage(string key) => Stages.FirstOrDefault(s => s.Key == key);
    public static QuestionDef? FindQuestion(string key) => Questions.FirstOrDefault(q => q.Key == key);
}

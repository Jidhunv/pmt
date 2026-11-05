namespace DailyTracker.Api.Config;

// The checklist master. These are the starting questions; the delivery and developer leads add more in the app.
// A question belongs to one area, and the area decides whether it is answered per project or per day.
public static class ChecklistAreas
{
    public const string Scope_Project = "project";
    public const string Scope_Day = "day";

    public const string Setup = "project-setup";
    public const string Development = "development";
    public const string Production = "before-production";
    public const string MorningBrief = "morning-brief";

    public sealed record Area(string Key, string Label, string Scope);

    public static readonly Area[] All =
    [
        new(Setup, "Project set-up", Scope_Project),
        new(Development, "Development and security", Scope_Project),
        new(Production, "Before going to the customer", Scope_Project),
        new(MorningBrief, "Morning brief and daily control", Scope_Day),
    ];

    public static Area? Find(string key) => All.FirstOrDefault(a => a.Key == key);
}

public sealed record ChecklistQuestion(string Key, string Area, string Text, string Hint, int Order, bool Active);

public static class ChecklistDefaults
{
    public static readonly ChecklistQuestion[] Questions =
    [
        // Project set-up
        new("setup-business-case", ChecklistAreas.Setup, "Is the business case entered: why this project is done and what the client needs?", "Record it before the design starts.", 1, true),
        new("setup-requirements", ChecklistAreas.Setup, "Are the basic and special requirements imported?", "Use the requirements import or attach the signed requirement document.", 2, true),
        new("setup-stack", ChecklistAreas.Setup, "Is the technology stack recorded, and has its owner been named?", "The project creator states which stack must be built.", 3, true),
        new("setup-dotnet-architecture", ChecklistAreas.Setup, "For .NET Core code and databases, is the architecture for these technologies attached to the project?", "Include the solution layout, database design and hosting.", 4, true),
        new("setup-dfd", ChecklistAreas.Setup, "Is the workflow (data flow diagram) of the project entered?", "Show where personal and payment data enters, moves and is stored.", 5, true),

        // Development and security
        new("dev-secure-coding", ChecklistAreas.Development, "Has the code followed the secure coding method, with input checks and no unsafe queries?", "Review against the team's secure coding standard.", 1, true),
        new("dev-no-hardcoded-secrets", ChecklistAreas.Development, "Are there no hard-coded passwords, keys or connection strings in the code?", "Secrets come from the environment or the secret store.", 2, true),
        new("dev-pia-encrypted", ChecklistAreas.Development, "Is personal data (PIA) encrypted at rest and in transit?", "List each field that holds personal data and how it is protected.", 3, true),

        // Before going to the customer
        new("prod-trained", ChecklistAreas.Production, "Has the customer been trained?", "Record who was trained, when, and on what.", 1, true),
        new("prod-uat", ChecklistAreas.Production, "Has user acceptance been obtained in writing?", "Attach the signed acceptance or the approval email.", 2, true),
        new("prod-manuals", ChecklistAreas.Production, "Have the post-production manuals been checked?", "Users' manual and support runbook.", 3, true),
        new("prod-audit-log", ChecklistAreas.Production, "Is an audit log in place, so issues can be monitored clearly?", "Confirm who can read the log and how long it is kept.", 4, true),
        new("prod-rollback", ChecklistAreas.Production, "Is there a rollback system, and has it been tested?", "Write down the steps and the time needed to roll back.", 5, true),

        // Morning brief and daily control (answered per day)
        new("brief-blockers", ChecklistAreas.MorningBrief, "Were yesterday's blockers raised in the morning brief?", "Any blocker not raised needs a follow-up today.", 1, true),
        new("brief-overdue", ChecklistAreas.MorningBrief, "Were the overdue items discussed in the morning brief?", "Check the overdue list on the dashboard.", 2, true),
        new("brief-today-assigned", ChecklistAreas.MorningBrief, "Is today's work assigned to each person?", "Use My day to see who has nothing assigned.", 3, true),
        new("brief-release-check", ChecklistAreas.MorningBrief, "Were the releases due this week checked against the production checklist?", "Open the release records for each item due.", 4, true),
    ];
}

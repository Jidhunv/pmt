namespace DailyTracker.Api.Config;

// The checklist master. These are the starting questions; the delivery and developer leads add more in the app.
// A question belongs to one area, and the area decides whether it is answered per project or per day.
// The areas follow the software development life cycle and the audit view of it: set-up, design, build, test,
// continuity (backup, disaster recovery, rollback), go-live, and what happens after go-live. Each question asks for
// a record, because an auditor accepts a recorded answer and not a remembered one.
public static class ChecklistAreas
{
    public const string Scope_Project = "project";
    public const string Scope_Day = "day";

    public const string Setup = "project-setup";
    public const string Design = "design-architecture";
    public const string Development = "development";
    public const string Testing = "testing-quality";
    public const string Continuity = "backup-dr";
    public const string Production = "before-production";
    public const string PostGoLive = "post-go-live-audit";
    public const string MorningBrief = "morning-brief";

    public sealed record Area(string Key, string Label, string Scope);

    public static readonly Area[] All =
    [
        new(Setup, "Project set-up and requirements", Scope_Project),
        new(Design, "Design and architecture", Scope_Project),
        new(Development, "Development and secure coding", Scope_Project),
        new(Testing, "Testing and quality assurance", Scope_Project),
        new(Continuity, "Backup, disaster recovery and rollback", Scope_Project),
        new(Production, "Deployment, go-live and customer sign-off", Scope_Project),
        new(PostGoLive, "After go-live: monitoring, access and audit", Scope_Project),
        new(MorningBrief, "Morning brief and daily control", Scope_Day),
    ];

    public static Area? Find(string key) => All.FirstOrDefault(a => a.Key == key);
}

public sealed record ChecklistQuestion(string Key, string Area, string Text, string Hint, int Order, bool Active);

public static class ChecklistDefaults
{
    public static readonly ChecklistQuestion[] Questions =
    [
        // ---- Project set-up and requirements ----
        new("setup-business-case", ChecklistAreas.Setup, "Is the business case entered: why this project is done and what the client needs?", "Record it before the design starts.", 1, true),
        new("setup-requirements", ChecklistAreas.Setup, "Are the basic and special requirements imported?", "Use the requirements import or attach the signed requirement document.", 2, true),
        new("setup-stack", ChecklistAreas.Setup, "Is the technology stack recorded, and has its owner been named?", "The project creator states which stack must be built.", 3, true),
        new("setup-dotnet-architecture", ChecklistAreas.Setup, "Is the architecture for the code and the databases attached to the project?", "Include the solution layout, database design and hosting.", 4, true),
        new("setup-dfd", ChecklistAreas.Setup, "Is the workflow (data flow diagram) of the project entered?", "Show where personal and payment data enters, moves and is stored.", 5, true),
        new("setup-scope-signoff", ChecklistAreas.Setup, "Is the scope signed off by the client, with the items that are out of scope written down?", "Attach the signed scope or the approval email. List what is not included.", 6, true),
        new("setup-roles-named", ChecklistAreas.Setup, "Has every role been given to a named person: owner, developer, tester, approver, and the person who holds the backups?", "Use the Users and Roles pages. A role with no named person is a gap.", 7, true),
        new("setup-data-classified", ChecklistAreas.Setup, "Has the data been classified (personal, payment, confidential, public), with the place each class is stored?", "Say who may see each class of data.", 8, true),
        new("setup-privacy-retention", ChecklistAreas.Setup, "Are the privacy and retention rules recorded for this project, with a keep-for period for each type of personal data?", "Name the law or the client contract that sets each period.", 9, true),
        new("setup-risk-register", ChecklistAreas.Setup, "Is a risk register started, with each risk, its owner and the planned response?", "Include the risks that could stop the project, the data or the go-live.", 10, true),

        // ---- Design and architecture ----
        new("design-architecture-approved", ChecklistAreas.Design, "Is the solution architecture for the code and the databases written down and approved?", "Solution layout, database design, integrations and hosting. Name who approved it and when.", 1, true),
        new("design-dfd-complete", ChecklistAreas.Design, "Does the data-flow diagram show every system, integration and backup copy that personal or payment data touches?", "Missing a copy is the usual gap an auditor finds.", 2, true),
        new("design-access-model", ChecklistAreas.Design, "Is the access model designed: roles, least privilege, and multi-factor sign-in for privileged accounts?", "List who can read, change and delete each kind of data.", 3, true),
        new("design-audit-logging", ChecklistAreas.Design, "Is audit logging designed: what is logged, who can read the log, and how long it is kept?", "The log records who did what and when, and never holds passwords or keys.", 4, true),
        new("design-recovery-targets", ChecklistAreas.Design, "Are the recovery targets agreed: how long the system may be down (recovery time) and how much data may be lost (recovery point)?", "Write both numbers down and get the client to agree them.", 5, true),
        new("design-third-party", ChecklistAreas.Design, "Are the third-party services and API integrations listed, each with its contract, its owner and its own backup or fallback?", "Include every external service the project relies on.", 6, true),

        // ---- Development and secure coding ----
        new("dev-secure-coding", ChecklistAreas.Development, "Has the code followed the secure coding method, with input checks and no unsafe queries?", "Review against the team's secure coding standard.", 1, true),
        new("dev-no-hardcoded-secrets", ChecklistAreas.Development, "Are there no hard-coded passwords, keys or connection strings in the code?", "Secrets come from the environment or the secret store.", 2, true),
        new("dev-pia-encrypted", ChecklistAreas.Development, "Is personal data (PIA) encrypted at rest and in transit?", "List each field that holds personal data and how it is protected.", 3, true),
        new("dev-input-output", ChecklistAreas.Development, "Is every input validated and every output encoded, so that injection and cross-site scripting are blocked?", "Check text boxes, file uploads and query strings.", 4, true),
        new("dev-dependency-scan", ChecklistAreas.Development, "Have the libraries and packages been scanned for known vulnerabilities, and are they current?", "Record the scan date, the findings and the fixes.", 5, true),
        new("dev-code-review", ChecklistAreas.Development, "Has every change been reviewed by someone other than its author?", "Record the reviewer and the date. Checking your own work is not a review.", 6, true),
        new("dev-error-handling", ChecklistAreas.Development, "Do error messages show users no internal detail, while the team still gets a log entry?", "Check that stack traces and connection strings never reach the browser.", 7, true),
        new("dev-environment-separation", ChecklistAreas.Development, "Do development, test and production each have their own settings, keys and database?", "Production data must never be used in development or test.", 8, true),
        new("dev-version-control", ChecklistAreas.Development, "Is the code in version control, with a tag or commit recorded for what is deployed?", "Record the version that is live.", 9, true),

        // ---- Testing and quality assurance ----
        new("test-plan-written", ChecklistAreas.Testing, "Is a test plan written, with at least one test case for each requirement?", "Each requirement should trace to a test case.", 1, true),
        new("test-cases-executed", ChecklistAreas.Testing, "Have all test cases been run, with the result of each recorded?", "Record who ran them, the date and the result. Each failure needs a bug.", 2, true),
        new("test-bugs-closed", ChecklistAreas.Testing, "Are all critical and high bugs fixed and retested before release?", "Medium and low bugs need an agreed decision and a date.", 3, true),
        new("test-performance", ChecklistAreas.Testing, "Has the system been load-tested against the agreed targets?", "Record the measured numbers beside the target.", 4, true),
        new("test-security", ChecklistAreas.Testing, "Has a security test been run (sign-in, permissions, input attacks), and are its findings closed?", "Attach the scan report or the list of tests run.", 5, true),
        new("test-restore-data", ChecklistAreas.Testing, "Has a backup been restored into a test environment, with the data checked afterwards?", "This is the proof that the backup works. Record the date and who checked the data.", 6, true),

        // ---- Backup, disaster recovery and rollback ----
        new("dr-backup-schedule", ChecklistAreas.Continuity, "Are backups scheduled for the database, the files and the configuration, with the frequency written down?", "Record the schedule and where each backup is kept.", 1, true),
        new("dr-backup-offsite", ChecklistAreas.Continuity, "Is at least one backup copy kept off the main server, in a separate place or account?", "Name the place and who can reach it.", 2, true),
        new("dr-backup-encrypted", ChecklistAreas.Continuity, "Are backups encrypted, with the key kept apart from the backup?", "Record where the key is kept and who can use it.", 3, true),
        new("dr-restore-tested", ChecklistAreas.Continuity, "Has a full restore been tested in the last quarter, within the recovery time target?", "Record the date, the time taken and the result.", 4, true),
        new("dr-plan-written", ChecklistAreas.Continuity, "Is a written disaster recovery plan in place, with the steps, the contacts and the order of recovery?", "Attach the plan and the date it was last reviewed.", 5, true),
        new("dr-drill-run", ChecklistAreas.Continuity, "Has a disaster recovery drill been run, and were its findings fixed?", "Record the scenario, the people involved and the gaps found.", 6, true),
        new("dr-rollback-tested", ChecklistAreas.Continuity, "Is there a tested rollback for this release, with its steps and the longest time it takes?", "Write the steps and time them during the rehearsal.", 7, true),
        new("dr-failover", ChecklistAreas.Continuity, "Is there a standby server or site, and has failover been tested?", "Say what happens when the main server fails, and how long the switch takes.", 8, true),

        // ---- Deployment, go-live and customer sign-off ----
        new("prod-trained", ChecklistAreas.Production, "Has the customer been trained?", "Record who was trained, when, and on what.", 1, true),
        new("prod-uat", ChecklistAreas.Production, "Has user acceptance been obtained in writing?", "Attach the signed acceptance or the approval email.", 2, true),
        new("prod-manuals", ChecklistAreas.Production, "Have the post-production manuals been checked?", "Users' manual and support runbook.", 3, true),
        new("prod-audit-log", ChecklistAreas.Production, "Is an audit log in place, so issues can be monitored clearly?", "Confirm who can read the log and how long it is kept.", 4, true),
        new("prod-rollback", ChecklistAreas.Production, "Is there a rollback system, and has it been tested?", "Write down the steps and the time needed to roll back.", 5, true),
        new("prod-change-approved", ChecklistAreas.Production, "Is the release approved in a change record, with the approver, the date and the risk?", "No release goes live without an approved change.", 6, true),
        new("prod-rehearsed", ChecklistAreas.Production, "Has the deployment been rehearsed on a copy of production, with each step timed?", "Record the rehearsal date and any issue found.", 7, true),
        new("prod-backup-before-release", ChecklistAreas.Production, "Was a fresh backup taken just before the release, and was it confirmed restorable?", "Record the backup name and the time.", 8, true),
        new("prod-secrets-expiry", ChecklistAreas.Production, "Are the production secrets (passwords, keys, certificates) held outside the code, with their expiry dates recorded?", "Record when each certificate expires and who renews it.", 9, true),
        new("prod-https-headers", ChecklistAreas.Production, "Is HTTPS on, the certificate valid for more than 30 days, and the security headers set?", "Check the certificate expiry and the response headers.", 10, true),
        new("prod-go-live-notice", ChecklistAreas.Production, "Has the client been told the go-live date, the downtime window and who to call?", "Record the notice and the date sent.", 11, true),

        // ---- After go-live: monitoring, access and audit ----
        new("post-monitoring", ChecklistAreas.PostGoLive, "Are all production systems monitored, with alerts going to a named person?", "Name the alert recipient for each system.", 1, true),
        new("post-incident-procedure", ChecklistAreas.PostGoLive, "Is an incident response procedure in place, with severity levels and who is called for each?", "Record where the procedure is kept and when it was last tested.", 2, true),
        new("post-access-review", ChecklistAreas.PostGoLive, "Is access reviewed each quarter, with leavers removed on their last day?", "Record the review date and who approved it.", 3, true),
        new("post-vulnerability-scan", ChecklistAreas.PostGoLive, "Are vulnerability scans run on schedule, with each finding tracked to closure?", "Record the scan date and the findings still open.", 4, true),
        new("post-audit-trail", ChecklistAreas.PostGoLive, "Can the audit trail show who changed what, and is it kept unchanged for the agreed time?", "Check the Audit trail page for a recent change.", 5, true),
        new("post-lessons", ChecklistAreas.PostGoLive, "Have the lessons learned been recorded: what went well, what went wrong, and what changes next time?", "Record them at closure.", 6, true),
        new("post-closure", ChecklistAreas.PostGoLive, "Has the client confirmed closure in writing, and has the project been archived with its records?", "Attach the closure record.", 7, true),

        // ---- Morning brief and daily control (answered per day) ----
        new("brief-blockers", ChecklistAreas.MorningBrief, "Were yesterday's blockers raised in the morning brief?", "Any blocker not raised needs a follow-up today.", 1, true),
        new("brief-overdue", ChecklistAreas.MorningBrief, "Were the overdue items discussed in the morning brief?", "Check the overdue list on the dashboard.", 2, true),
        new("brief-today-assigned", ChecklistAreas.MorningBrief, "Is today's work assigned to each person?", "Use My day to see who has nothing assigned.", 3, true),
        new("brief-release-check", ChecklistAreas.MorningBrief, "Were the releases due this week checked against the production checklist?", "Open the release records for each item due.", 4, true),
        new("brief-backups", ChecklistAreas.MorningBrief, "Did last night's backups complete, and was the result checked?", "Record the result of the backup job for each system.", 5, true),
        new("brief-incidents", ChecklistAreas.MorningBrief, "Were there any incidents, security alerts or failed sign-ins since the last brief?", "Record each one and who is handling it.", 6, true),
    ];
}

namespace DailyTracker.Api.Data;

// ---------- People and access ----------

public class AppUser
{
    public Guid Id { get; set; }
    // Changes on logout, password change and password reset. A token carries the stamp it was issued with,
    // so those actions end every session the person already has.
    public Guid SecurityStamp { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public string Username { get; set; } = "";
    public string Role { get; set; } = BuiltInRoles.Member;   // key of an AppRole
    public Guid? SupervisorId { get; set; }                   // the person this one reports to; null for the top
    public string PasswordHash { get; set; } = "";
    public bool IsActive { get; set; } = true;
    public int FailedLogins { get; set; }
    public DateTimeOffset? LockedUntil { get; set; }
    // What one hour of this person's time costs. Set by the top level only; never shown to anyone else.
    public decimal HourlyCost { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

// A role is a named set of permissions. Admins can create roles and choose their permissions.
public class AppRole
{
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string Permissions { get; set; } = "";     // comma-separated permission keys
    public string Scopes { get; set; } = "";          // area=self|all;... (see AccessModel); empty means all
    public bool IsBuiltIn { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public static class BuiltInRoles
{
    public const string Admin = "admin";
    public const string Manager = "manager";
    public const string Member = "member";
    public const string Customer = "customer";
}

public static class Perm
{
    public const string LogWork = "log.work";                // write own daily log and present own day
    public const string ViewTeam = "team.view";             // see the team's day, attendance, tasks and projects
    public const string ManageAttendance = "attendance.manage"; // close sessions, backdate logs
    public const string EditWork = "work.edit";             // create and update features, bugs and tasks
    public const string AssignTasks = "tasks.assign";       // assign tasks to one or more people
    public const string ManageProjects = "projects.manage"; // projects, deadlines, members, stage owners
    public const string AnswerStages = "stages.answer";     // fill in a stage questionnaire
    public const string CompleteStages = "stages.complete"; // mark a stage completed
    public const string ManageSprints = "sprints.manage";   // sprints, backlog, retrospectives
    public const string ReportOwn = "reports.own";          // see my own performance and how it compares with the team average
    public const string ReportTeam = "reports.team";        // see the reports of the people in my reporting line
    public const string ReportCompare = "reports.compare";  // compare every person with each other and with the average, incl. incentives
    public const string ReportManagement = "reports.management"; // management summary and stage reports
    public const string Export = "reports.export";          // CSV downloads
    public const string CustomerMetrics = "customers.metrics"; // customer contact, issue and escalation metrics, granted separately
    public const string ManageCosts = "costs.manage";        // record project costs and manage suppliers
    public const string ViewAudit = "audit.view";
    public const string ManageUsers = "users.manage";
    public const string ManageRoles = "roles.manage";
    public const string UsePortal = "portal.use";           // customer portal
    public const string AnswerOps = "ops.answer";           // answer the daily operations and security checks
    public const string ApproveReleases = "releases.approve"; // approve a production release (never for the release's own developer)
    public const string ManageAi = "ai.manage";              // choose the AI model, its address and key, and allow cloud use
    public const string ViewCost = "cost.view";              // see project cost in money, and the cost report (never shown to others)
    public const string ManageCost = "cost.manage";          // set each person's hourly cost in Settings
    public const string SetHours = "hours.update";           // set or change the planned hours on a task (supervisor only)

    public static readonly string[] All =
    [
        LogWork, ViewTeam, ManageAttendance, EditWork, AssignTasks, ManageProjects, AnswerStages, CompleteStages,
        ManageSprints, ReportOwn, ReportTeam, ReportCompare, ReportManagement, Export, CustomerMetrics, ManageCosts, ViewAudit, ManageUsers, ManageRoles, UsePortal,
        AnswerOps, ApproveReleases, ManageAi, ViewCost, ManageCost, SetHours,
    ];
}

// ---------- Projects ----------

public class Project
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public DateOnly? Deadline { get; set; }
    public Guid? ProductId { get; set; }              // the product this project delivers
    // The hours the project is planned for, entered by its project manager at onboarding. Each feature or enhancement
    // added later adds its own build hours on top (see ProjectHours).
    public int PlannedMinutes { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public static class ProjectRoles
{
    public const string Owner = "owner";
    public const string Lead = "lead";
    public const string Developer = "developer";
    public const string Tester = "tester";
    public const string UatApprover = "uat-approver";
    public const string Observer = "observer";
    public static readonly string[] All = [Owner, Lead, Developer, Tester, UatApprover, Observer];
}

// The product list: what the company builds or sells. Projects deliver a product for a client.
public class Product
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
}

// A test case the testers run. Its result and its forum-style comments are kept in full.
public class TestCase
{
    public Guid Id { get; set; }
    public Guid ProjectId { get; set; }
    public Guid? ItemId { get; set; }                 // the feature, bug or enhancement it checks
    public string Title { get; set; } = "";
    public string Steps { get; set; } = "";           // encrypted
    public string Expected { get; set; } = "";        // encrypted
    public string Status { get; set; } = TestStatus.NotRun;
    public Guid? TestedBy { get; set; }
    public DateTimeOffset? TestedAt { get; set; }
    public Guid CreatedBy { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public static class TestStatus
{
    public const string NotRun = "not-run";
    public const string Pass = "pass";
    public const string Fail = "fail";
    public const string Blocked = "blocked";
    public static readonly string[] All = [NotRun, Pass, Fail, Blocked];
}

// One post in a test case's comment thread. A reply points at the post it answers.
public class TestComment
{
    public Guid Id { get; set; }
    public Guid TestCaseId { get; set; }
    public Guid? ParentId { get; set; }
    public Guid UserId { get; set; }
    public string Text { get; set; } = "";            // encrypted
    public DateTimeOffset CreatedAt { get; set; }
}

// A dated reminder: a deadline, a follow-up, a client meeting, or anything else that needs a date.
public class Reminder
{
    public Guid Id { get; set; }
    public Guid ProjectId { get; set; }
    public Guid? ClientId { get; set; }
    public string Title { get; set; } = "";
    public string Kind { get; set; } = ReminderKinds.Other;
    public DateTimeOffset DueAt { get; set; }         // stored in UTC
    public Guid? OwnerId { get; set; }
    public bool Done { get; set; }
    public Guid CreatedBy { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public static class ReminderKinds
{
    public const string Deadline = "deadline";
    public const string Milestone = "milestone";
    public const string FollowUp = "follow-up";
    public const string ClientMeeting = "client-meeting";
    public const string Other = "other";
    public static readonly string[] All = [Deadline, Milestone, FollowUp, ClientMeeting, Other];
}

// A payment the client owes for a project, on a due date. Finance records when it is paid.
public class PaymentSchedule
{
    public Guid Id { get; set; }
    public Guid ProjectId { get; set; }
    public Guid? ClientId { get; set; }
    public string Title { get; set; } = "";           // for example "Advance" or "Milestone 2 payment"
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "INR";
    public DateOnly DueDate { get; set; }
    public DateOnly? PaidOn { get; set; }
    public string Notes { get; set; } = "";           // encrypted
    public DateTimeOffset CreatedAt { get; set; }
}

// The client-side committee of one project: who the project manager, end-user manager, beneficiary and sponsor are.
// It starts as a copy of the client's contacts and can be changed for each project.
public class CommitteeMember
{
    public Guid Id { get; set; }
    public Guid ProjectId { get; set; }
    public Guid? ContactId { get; set; }              // the client contact it was copied from, if any
    public string Role { get; set; } = CommitteeRoles.Other;
    public string Name { get; set; } = "";
    public string Phone { get; set; } = "";           // encrypted
    public string Email { get; set; } = "";           // encrypted
    public DateTimeOffset AddedAt { get; set; }
}

public static class CommitteeRoles
{
    public const string ProjectManager = "project-manager";
    public const string EndUserManager = "end-user-manager";
    public const string Beneficiary = "beneficiary";
    public const string Sponsor = "sponsor";
    public const string Other = "other";
    public static readonly string[] All = [ProjectManager, EndUserManager, Beneficiary, Sponsor, Other];

    public static readonly Dictionary<string, string> Labels = new()
    {
        [ProjectManager] = "Project manager",
        [EndUserManager] = "End-user manager",
        [Beneficiary] = "Beneficiary",
        [Sponsor] = "Sponsor",
        [Other] = "Other",
    };
}

// A person's responsibility on one project (RACI-style role).
public class ProjectMember
{
    public Guid ProjectId { get; set; }
    public Guid UserId { get; set; }
    public string Role { get; set; } = ProjectRoles.Developer;
    public string Responsibility { get; set; } = "";
    public DateTimeOffset AddedAt { get; set; }
}

// Customer users who may open the portal for a project, and what each one is responsible for.
public class ProjectCustomer
{
    public Guid ProjectId { get; set; }
    public Guid UserId { get; set; }
    public string Responsibility { get; set; } = "";   // e.g. "Signs off UAT", "Raises day-to-day issues"
    public Guid? ContactOwnerId { get; set; }          // the team member who keeps in touch with this customer
}

// Every time the team talks to a customer (call, email, meeting, visit). Summary is encrypted.
public class CustomerContact
{
    public Guid Id { get; set; }
    public Guid ProjectId { get; set; }
    public Guid CustomerId { get; set; }
    public Guid StaffId { get; set; }
    public DateTimeOffset At { get; set; }
    public string Channel { get; set; } = "call";      // call | email | meeting | visit | portal
    public string Summary { get; set; } = "";          // encrypted at rest
}

// Raised when something needs more than the normal team to handle it. Levels: 1 team lead, 2 manager, 3 executive.
public class Escalation
{
    public Guid Id { get; set; }
    public Guid ProjectId { get; set; }
    public Guid? CustomerId { get; set; }
    public Guid? ItemId { get; set; }                  // the bug or task it is about, if any
    public int Level { get; set; } = 1;
    public string Reason { get; set; } = "";           // encrypted at rest
    public Guid RaisedBy { get; set; }
    public DateTimeOffset RaisedAt { get; set; }
    public Guid? OwnerId { get; set; }
    public DateTimeOffset? ResolvedAt { get; set; }
    public string? Resolution { get; set; }            // encrypted at rest
}

public class ProjectStage
{
    public Guid Id { get; set; }
    public Guid ProjectId { get; set; }
    public int Order { get; set; }
    public string Key { get; set; } = "";             // matches a StageTemplates entry
    public string Status { get; set; } = StageStatus.NotStarted;
    public DateOnly? PlannedStart { get; set; }
    public DateOnly? PlannedEnd { get; set; }
    public Guid? OwnerId { get; set; }
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
}

public static class StageStatus
{
    public const string NotStarted = "not-started";
    public const string InProgress = "in-progress";
    public const string Completed = "completed";
    public static readonly string[] All = [NotStarted, InProgress, Completed];
}

// One answer to one question of a stage's questionnaire. Text is encrypted at rest.
public class StageAnswer
{
    public Guid Id { get; set; }
    public Guid StageId { get; set; }
    public string QuestionKey { get; set; } = "";
    public string Value { get; set; } = "";
    public Guid AnsweredBy { get; set; }
    public DateTimeOffset AnsweredAt { get; set; }
}

// ---------- Work: features, bugs, tasks ----------

public static class ItemTypes
{
    public const string Feature = "feature";
    public const string Bug = "bug";
    public const string Task = "task";
    public const string Enhancement = "enhancement";  // a requested improvement to something already built
    public const string Epic = "epic";                // the bigger picture of a module; holds stories
    public const string Subtask = "subtask";          // a piece of a story or a task
    public const string Announcement = "announcement"; // news to the team or client; no build work
    public const string Spike = "spike";               // time-boxed research that answers a question and makes a decision
    public const string TechDebt = "tech_debt";        // refactoring or cleanup with a clear payoff for the team

    // The hierarchy: an epic holds stories (features); a story sits under an epic and holds subtasks, tasks and bugs.
    // Spikes and tech debt are work items of their own, like tasks: they belong to a project and can hold subtasks.
    public static readonly string[] All = [Feature, Bug, Task, Enhancement, Epic, Subtask, Announcement, Spike, TechDebt];
}

// The agile life cycle of a feature, bug, enhancement or task, in order:
// to do -> in development -> sandbox -> testing -> delivered -> accepted by the client.
// A failed test sends the item back to development, and the next round starts.
public static class ItemStatus
{
    public const string Open = "open";                  // requested
    public const string InProgress = "in-progress";     // in development
    public const string ReadyForTest = "ready-for-test";  // in the sandbox, waiting for a tester
    public const string InTest = "in-test";
    public const string Fixed = "fixed";                // delivered, awaiting client
    public const string Done = "done";                  // accepted by the client
    public static readonly string[] All = [Open, InProgress, ReadyForTest, InTest, Fixed, Done];
    public static bool IsResolved(string status) => status is Fixed or Done;
    public static int Order(string status) => Array.IndexOf(All, status);
}

// A record that the person moving an item answered the checklist for the stage it moved into.
public class LifecycleAnswer
{
    public long Id { get; set; }
    public Guid ItemId { get; set; }
    public string ToStatus { get; set; } = "";
    public string Question { get; set; } = "";
    public bool Answer { get; set; }
    public Guid AnsweredBy { get; set; }
    public DateTimeOffset At { get; set; }
}

public static class Severities
{
    public static readonly string[] All = ["low", "medium", "high", "critical"];
}

public static class ItemPriorities
{
    public static readonly string[] All = ["low", "medium", "high", "urgent"];
}

public class WorkItem
{
    public Guid Id { get; set; }
    public string Type { get; set; } = ItemTypes.Task;
    public string Title { get; set; } = "";            // encrypted at rest
    public string Description { get; set; } = "";      // encrypted at rest
    public string Reason { get; set; } = "";           // encrypted at rest: why this is being raised
    public string FixNeeded { get; set; } = "";        // encrypted at rest: what needs to be fixed or changed
    public string BusinessCase { get; set; } = "";     // encrypted at rest: the value of doing it
    public string AcceptanceCriteria { get; set; } = ""; // encrypted at rest: how we know it is finished
    public string StepsToReproduce { get; set; } = ""; // encrypted at rest
    public string ExpectedResult { get; set; } = "";   // encrypted at rest
    public string ActualResult { get; set; } = "";     // encrypted at rest
    public string Environment { get; set; } = "";      // encrypted at rest: where it was seen
    public string? Priority { get; set; }
    public Guid? ProjectId { get; set; }
    public Guid? ParentId { get; set; }                // bug -> feature
    public Guid? StageId { get; set; }                 // stage the bug was raised in
    public Guid? SprintId { get; set; }                // null = product backlog
    public string Status { get; set; } = ItemStatus.Open;
    public string? Severity { get; set; }
    public int? StoryPoints { get; set; }
    public DateOnly? StartDate { get; set; }
    public DateOnly? DueDate { get; set; }
    public string Source { get; set; } = "team";       // team | customer
    public Guid? ReportedBy { get; set; }
    public Guid CreatedBy { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public DateTimeOffset? FixedAt { get; set; }
    public int? EstimateMinutes { get; set; }          // how long the work should take; timers count down from this
    public bool IsAdditional { get; set; }             // a feature added to the product after its first set of features
    public Guid? BuildsOnId { get; set; }              // the earlier feature an additional feature extends
    public DateTimeOffset? OnHoldSince { get; set; }   // kept aside: not being worked on, but not finished
    public string HoldReason { get; set; } = "";       // encrypted at rest
}

// One recorded change to an item: a stage move, a date or estimate change, a hold, or a change of people.
// Written by AppDbContext whenever an item is saved, so no endpoint can change an item without leaving a trace.
public class ItemChange
{
    public long Id { get; set; }
    public Guid ItemId { get; set; }
    public DateTimeOffset At { get; set; }
    public Guid? ActorId { get; set; }
    public string Stage { get; set; } = "";            // the stage the item was in after the change
    public string Kind { get; set; } = "";
    public string From { get; set; } = "";             // encrypted at rest
    public string To { get; set; } = "";               // encrypted at rest
    public string Note { get; set; } = "";             // encrypted at rest
}

public static class ChangeKinds
{
    public const string Created = "created";
    public const string Moved = "moved";
    public const string SentBack = "sent-back";        // returned to development, for example after a failed test
    public const string StartDate = "start-date";
    public const string DueDate = "due-date";
    public const string Estimate = "estimate";
    public const string Held = "held";
    public const string Resumed = "resumed";
    public const string Assigned = "assigned";         // To holds the user's ID; it is shown as a name
    public const string Unassigned = "unassigned";
    public const string FileAdded = "file-added";
    public const string FileRemoved = "file-removed";
}

// A file attached to an item. The name and the content are encrypted at rest.
public class ItemAttachment
{
    public Guid Id { get; set; }
    public Guid ItemId { get; set; }
    public string FileName { get; set; } = "";
    public int Size { get; set; }
    public byte[] Data { get; set; } = [];
    public Guid UploadedBy { get; set; }
    public DateTimeOffset UploadedAt { get; set; }
}

// Work a person ticked to do on one day.
public class DayPlan
{
    public Guid UserId { get; set; }
    public DateOnly Date { get; set; }
    public Guid ItemId { get; set; }
    public DateTimeOffset AddedAt { get; set; }
}

// A task can have several people working on it. Each assignment records who gave it and when.
public class ItemAssignee
{
    public Guid ItemId { get; set; }
    public Guid UserId { get; set; }
    public Guid AssignedBy { get; set; }
    public DateTimeOffset AssignedAt { get; set; }
}

// One timestamped step in a task's or bug's life. Every step is recorded, so the report can show
// how long each stage of the work took. Notes (for example, the client's feedback) are encrypted.
public class WorkflowEvent
{
    public long Id { get; set; }
    public Guid ItemId { get; set; }
    public Guid? ProjectId { get; set; }
    public string Kind { get; set; } = "";
    public DateTimeOffset At { get; set; }
    public Guid? ActorId { get; set; }
    public string Note { get; set; } = "";
}

// One run of a developer's timer on a task, feature or bug. A session is open while StoppedAt is null.
// The developer starts it when they take the work and stops it themselves, or it is stopped when the work finishes.
public class WorkTimer
{
    public long Id { get; set; }
    public Guid ItemId { get; set; }
    public Guid UserId { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset? StoppedAt { get; set; }
    public string StopReason { get; set; } = "";
    public bool AutoClosed { get; set; }               // left running overnight and closed at 23:59; the person can correct it
    public DateTimeOffset? CheckedAt { get; set; }     // last time the person confirmed "continue" at the two-hour check
    public DateTimeOffset? PromptedAt { get; set; }    // when the person was last warned at the two-hour check; repeated every two hours until answered
}

public static class WorkflowKinds
{
    public const string Assigned = "assigned";
    public const string Started = "started";
    public const string Finished = "finished";
    public const string GivenForTesting = "given-for-testing";
    public const string Reworked = "reworked";
    public const string PreProduction = "pre-production";
    public const string UserAcceptance = "user-acceptance";
    public const string MovedToProduction = "moved-to-production";
    public const string ClientConfirmed = "client-confirmed";
    public const string ClientFeedback = "client-feedback";
    public const string Certified = "certified";  // the tester certified it for production (every test case passed)
    public const string Accepted = "accepted";    // the client's acceptance was recorded: who, and how

    // The order the steps normally happen in. Used to draw the timeline.
    public static readonly string[] Order =
    [
        Assigned, Started, Finished, GivenForTesting, Reworked, PreProduction, UserAcceptance,
        MovedToProduction, ClientConfirmed, ClientFeedback, Certified, Accepted,
    ];

    public static readonly Dictionary<string, string> Labels = new()
    {
        [Assigned] = "Assigned",
        [Started] = "Started",
        [Finished] = "Finished",
        [GivenForTesting] = "Given for testing",
        [Reworked] = "Reworked",
        [PreProduction] = "Pre-production testing",
        [UserAcceptance] = "User acceptance",
        [MovedToProduction] = "Moved to production",
        [ClientConfirmed] = "Client confirmed",
        [ClientFeedback] = "Client feedback",
        [Certified] = "Certified for production",
        [Accepted] = "Accepted by the client",
    };
}

// A dated follow-up note on a task: what was checked, what was agreed, and what happens next.
public class TaskFollowUp
{
    public Guid Id { get; set; }
    public Guid ItemId { get; set; }
    public Guid UserId { get; set; }
    public DateOnly OnDate { get; set; }
    public string Note { get; set; } = "";             // encrypted at rest
    public DateOnly? NextFollowUpDate { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

// ---------- Sprints ----------

public class Sprint
{
    public Guid Id { get; set; }
    public Guid ProjectId { get; set; }
    public string Name { get; set; } = "";
    public string Goal { get; set; } = "";             // encrypted at rest
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    public string Status { get; set; } = SprintStatus.Planned;
    public DateTimeOffset CreatedAt { get; set; }
}

public static class SprintStatus
{
    public const string Planned = "planned";
    public const string Active = "active";
    public const string Closed = "closed";
}

public class Retrospective
{
    public Guid Id { get; set; }
    public Guid SprintId { get; set; }
    public string WentWell { get; set; } = "";         // encrypted at rest
    public string NotWorked { get; set; } = "";        // encrypted at rest
    public string Actions { get; set; } = "";          // encrypted at rest
    public Guid FacilitatedBy { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

// ---------- Clients (client organisations) ----------

// A client organisation. Phone, email, website and the description are encrypted at rest.
public class Client
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public string Phone { get; set; } = "";           // encrypted
    public string Email { get; set; } = "";           // encrypted
    public string Website { get; set; } = "";         // encrypted
    public string About { get; set; } = "";           // encrypted: what they do
    public string MainContact { get; set; } = "";     // name of the leader or main contact person
    public Guid? PortalUserId { get; set; }           // optional: a customer login that sees only this client's projects and issues
    public DateTimeOffset CreatedAt { get; set; }
}

// A person at the client: the contacts and the escalation matrix. Level 1 is the first call, 3 the last.
public class ClientContact
{
    public Guid Id { get; set; }
    public Guid ClientId { get; set; }
    public string Name { get; set; } = "";
    public string Role { get; set; } = "";
    public string Phone { get; set; } = "";           // encrypted
    public string Email { get; set; } = "";           // encrypted
    public int? EscalationLevel { get; set; }         // 1-3, null if not part of the escalation matrix
}

// A client's link to a project: the period, a short description, and who the project is for.
public class ClientProject
{
    public Guid ClientId { get; set; }
    public Guid ProjectId { get; set; }
    public DateOnly? StartDate { get; set; }
    public DateOnly? EndDate { get; set; }
    public string ShortDescription { get; set; } = "";
}

// The project document: what is required, how it will be done. Encrypted at rest.
public class ProjectDocument
{
    public Guid ProjectId { get; set; }
    public string Requirements { get; set; } = "";
    public string Approach { get; set; } = "";
    public string Workflow { get; set; } = "";        // the agreed workflow document, encrypted
    public string BusinessCase { get; set; } = "";    // why the project is done and what the client needs: encrypted at rest
    public string TechStack { get; set; } = "";       // the stack the project must build, named by the creator: encrypted at rest
    public string Architecture { get; set; } = "";    // architecture for .NET Core code and databases: encrypted at rest
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid UpdatedBy { get; set; }
}

// A dated milestone on the project timeline, with an owner and a status.
public class ProjectMilestone
{
    public Guid Id { get; set; }
    public Guid ProjectId { get; set; }
    public string Title { get; set; } = "";
    public DateOnly DueDate { get; set; }
    public Guid? OwnerId { get; set; }
    public string Status { get; set; } = "open";      // open | done
    public DateTimeOffset? CompletedAt { get; set; }
}

// Who is responsible for what on a project: the team side and the client side.
public class ResponsibilityItem
{
    public Guid Id { get; set; }
    public Guid ProjectId { get; set; }
    public string Area { get; set; } = "";            // what it is, for example "Payments integration"
    public Guid? TeamOwnerId { get; set; }
    public string ClientOwner { get; set; } = "";     // the client-side person responsible
    public string Notes { get; set; } = "";           // encrypted
}

// ---------- Costs and suppliers ----------

// A supplier is any outside party a cost can be paid to. Suppliers are created as they are needed, or in advance.
public class Supplier
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public string Contact { get; set; } = "";         // encrypted at rest
    public DateTimeOffset CreatedAt { get; set; }
}

// A cost against a project. The category is free text, so each project can use its own names.
public class ProjectCost
{
    public Guid Id { get; set; }
    public Guid ProjectId { get; set; }
    public Guid? SupplierId { get; set; }
    public string Category { get; set; } = "";
    public string Description { get; set; } = "";     // encrypted at rest
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "INR";
    public DateOnly IncurredOn { get; set; }
    public Guid RecordedBy { get; set; }
    public DateTimeOffset RecordedAt { get; set; }
}

// ---------- Daily work and attendance ----------

public class LogEntry
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public DateOnly Date { get; set; }
    public string Kind { get; set; } = "work";
    public Guid? ItemId { get; set; }
    public decimal Hours { get; set; }
    public string Text { get; set; } = "";             // encrypted at rest
    public DateTimeOffset CreatedAt { get; set; }
}

public static class LogKinds
{
    public const string Work = "work";
    public const string Fix = "fix";
    public const string Feature = "feature";
    public const string Note = "note";
    public const string Blocker = "blocker";
    public static readonly string[] All = [Work, Fix, Feature, Note, Blocker];
}

public class AttendanceSession
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public DateOnly Date { get; set; }
    public DateTimeOffset LoginAt { get; set; }
    public DateTimeOffset? LogoutAt { get; set; }
    public bool AutoClosed { get; set; }
}

public class PresentationRecord
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public DateOnly Date { get; set; }
    public Guid MarkedBy { get; set; }
    public DateTimeOffset MarkedAt { get; set; }
}

// A production release of one delivered item. The release record holds the documentation, rollback plan, customer
// notice, approval and post-production check. An item reaches production only through a release, never as a plain step.
public class Release
{
    public Guid Id { get; set; }
    public Guid ItemId { get; set; }
    public string DocumentationRef { get; set; } = "";  // where the code change is documented (ticket, wiki page, pull request)
    public string RollbackPlan { get; set; } = "";      // how to undo this release
    public bool RollbackTested { get; set; }
    // Pre-release checklist, ticked before the release is requested.
    public bool DbUpdateFirst { get; set; }             // the database update runs before the build is deployed
    public bool RunsOnLinux { get; set; }               // the .NET app runs on Linux in the target environment
    public string FrontendFeatures { get; set; } = "";  // additional features added to the frontend in this build
    public string ProjectFeatures { get; set; } = "";   // additional features added to each project in this build
    public string ClientChanges { get; set; } = "";     // changes the client requested, and what was delivered for this customer
    public string ThirdPartyIntegrations { get; set; } = ""; // third-party integrations added in this release (not the Suppliers list)
    public Guid RequestedBy { get; set; }
    public DateTimeOffset RequestedAt { get; set; }
    public string CustomerNotice { get; set; } = "";    // what the customer was told
    public DateTimeOffset? CustomerNotifiedAt { get; set; }
    public Guid? ApprovedBy { get; set; }
    public DateTimeOffset? ApprovedAt { get; set; }
    public Guid? ReleasedBy { get; set; }
    public DateTimeOffset? ReleasedAt { get; set; }
    public Guid? PostCheckedBy { get; set; }
    public DateTimeOffset? PostCheckedAt { get; set; }
    public string PostCheckNote { get; set; } = "";
}

// One answer to a daily operations or security check, for one day. Answers are yes, no or unknown, with optional notes.
public class OpsCheck
{
    public DateOnly Date { get; set; }
    public string Key { get; set; } = "";              // a key from Config.OpsChecks
    public string Answer { get; set; } = OpsAnswers.Unknown;
    public string Notes { get; set; } = "";
    public Guid AnsweredBy { get; set; }
    public DateTimeOffset AnsweredAt { get; set; }
}

public static class OpsAnswers
{
    public const string Yes = "yes";
    public const string No = "no";
    public const string Unknown = "unknown";
    public static readonly string[] All = [Yes, No, Unknown];
}

public class AuditEvent
{
    public long Id { get; set; }
    public DateTimeOffset At { get; set; }
    public Guid? ActorId { get; set; }
    public string Action { get; set; } = "";
    public string EntityType { get; set; } = "";
    public string EntityId { get; set; } = "";
    public string Detail { get; set; } = "";           // never contains secrets or passwords
    public string? Ip { get; set; }
}

// ---------- Key rotation ----------

// One record each time the stored data is re-encrypted under the current data key. The app compares the latest record
// with the key in use: a rotation older than 30 days, or a key that changed since the last re-encrypt, is an alert.
public class KeyRotation
{
    public Guid Id { get; set; }
    public DateTimeOffset At { get; set; }
    public string KeyId { get; set; } = "";     // fingerprint of the key the data was re-encrypted under (never the key)
    public int Rows { get; set; }               // rows rewritten by this run
    public Guid? ActorId { get; set; }
}

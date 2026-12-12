using DailyTracker.Api.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace DailyTracker.Api.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options, FieldCipher cipher) : DbContext(options)
{
    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<AppRole> Roles => Set<AppRole>();
    public DbSet<Project> Projects => Set<Project>();
    public DbSet<ProjectMember> ProjectMembers => Set<ProjectMember>();
    public DbSet<ProjectCustomer> ProjectCustomers => Set<ProjectCustomer>();
    public DbSet<ProjectStage> Stages => Set<ProjectStage>();
    public DbSet<StageAnswer> StageAnswers => Set<StageAnswer>();
    public DbSet<WorkItem> Items => Set<WorkItem>();
    public DbSet<ItemAssignee> ItemAssignees => Set<ItemAssignee>();
    public DbSet<TaskFollowUp> FollowUps => Set<TaskFollowUp>();
    public DbSet<WorkflowEvent> WorkflowEvents => Set<WorkflowEvent>();
    public DbSet<WorkTimer> WorkTimers => Set<WorkTimer>();
    public DbSet<ItemChange> ItemChanges => Set<ItemChange>();
    public DbSet<ItemAttachment> Attachments => Set<ItemAttachment>();
    public DbSet<DayPlan> DayPlans => Set<DayPlan>();
    public DbSet<CustomerContact> CustomerContacts => Set<CustomerContact>();
    public DbSet<Supplier> Suppliers => Set<Supplier>();
    public DbSet<Client> Clients => Set<Client>();
    public DbSet<ClientContact> ClientContacts => Set<ClientContact>();
    public DbSet<ClientProject> ClientProjects => Set<ClientProject>();
    public DbSet<ProjectDocument> ProjectDocuments => Set<ProjectDocument>();
    public DbSet<ProjectMilestone> Milestones => Set<ProjectMilestone>();
    public DbSet<ResponsibilityItem> Responsibilities => Set<ResponsibilityItem>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<TestCase> TestCases => Set<TestCase>();
    public DbSet<TestComment> TestComments => Set<TestComment>();
    public DbSet<Reminder> Reminders => Set<Reminder>();
    public DbSet<PaymentSchedule> Payments => Set<PaymentSchedule>();
    public DbSet<CommitteeMember> Committee => Set<CommitteeMember>();
    public DbSet<LifecycleAnswer> LifecycleAnswers => Set<LifecycleAnswer>();
    public DbSet<ProjectCost> Costs => Set<ProjectCost>();
    public DbSet<Escalation> Escalations => Set<Escalation>();
    public DbSet<Sprint> Sprints => Set<Sprint>();
    public DbSet<Retrospective> Retrospectives => Set<Retrospective>();
    public DbSet<KeyRotation> KeyRotations => Set<KeyRotation>();
    public DbSet<LogEntry> Logs => Set<LogEntry>();
    public DbSet<AttendanceSession> Attendance => Set<AttendanceSession>();
    public DbSet<PresentationRecord> Presentations => Set<PresentationRecord>();
    public DbSet<OpsCheck> OpsChecks => Set<OpsCheck>();
    public DbSet<Release> Releases => Set<Release>();
    public DbSet<DocumentRecord> Documents => Set<DocumentRecord>();
    public DbSet<AuditEvent> Audit => Set<AuditEvent>();

    // Who is making the changes in this request, and why. Set by Common.Require and by endpoints that take a reason.
    public Guid? Actor { get; set; }
    public string ChangeNote { get; set; } = "";

    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken ct = default)
    {
        await RecordItemChanges(ct);
        return await base.SaveChangesAsync(acceptAllChangesOnSuccess, ct);
    }

    // Compares each item with what was loaded and records the differences people ask about later.
    private async Task RecordItemChanges(CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var changes = new List<ItemChange>();
        void Add(Guid item, string stage, string kind, string from, string to, string note = "") => changes.Add(new ItemChange
        {
            ItemId = item, At = now, ActorId = Actor, Stage = stage, Kind = kind, From = from, To = to, Note = note,
        });
        static string Day(object? d) => d is DateOnly date ? date.ToString("yyyy-MM-dd") : "";

        foreach (var e in ChangeTracker.Entries<WorkItem>().ToList())
        {
            var i = e.Entity;
            if (e.State == EntityState.Added)
            {
                Add(i.Id, i.Status, ChangeKinds.Created, "", i.Status);
                continue;
            }
            if (e.State != EntityState.Modified) continue;

            var was = e.Property(x => x.Status).OriginalValue;
            if (was != i.Status)
            {
                var back = ItemStatus.Order(i.Status) < ItemStatus.Order(was);
                Add(i.Id, i.Status, back ? ChangeKinds.SentBack : ChangeKinds.Moved, was, i.Status, ChangeNote);
            }
            var start = e.Property(x => x.StartDate);
            if (start.OriginalValue != start.CurrentValue)
                Add(i.Id, i.Status, ChangeKinds.StartDate, Day(start.OriginalValue), Day(start.CurrentValue), ChangeNote);
            var due = e.Property(x => x.DueDate);
            if (due.OriginalValue != due.CurrentValue)
                Add(i.Id, i.Status, ChangeKinds.DueDate, Day(due.OriginalValue), Day(due.CurrentValue), ChangeNote);
            var estimate = e.Property(x => x.EstimateMinutes);
            if (estimate.OriginalValue != estimate.CurrentValue)
                Add(i.Id, i.Status, ChangeKinds.Estimate, $"{estimate.OriginalValue}", $"{estimate.CurrentValue}", ChangeNote);
            var hold = e.Property(x => x.OnHoldSince);
            if (hold.OriginalValue is null != hold.CurrentValue is null)
                Add(i.Id, i.Status, i.OnHoldSince is null ? ChangeKinds.Resumed : ChangeKinds.Held, "", "", i.HoldReason);
        }

        // People and files change on their own rows, so the item's stage is looked up.
        async Task<string> StageOf(Guid id) => (await Items.FindAsync([id], ct))?.Status ?? "";
        foreach (var e in ChangeTracker.Entries<ItemAssignee>().Where(x => x.State is EntityState.Added or EntityState.Deleted).ToList())
            Add(e.Entity.ItemId, await StageOf(e.Entity.ItemId),
                e.State == EntityState.Added ? ChangeKinds.Assigned : ChangeKinds.Unassigned, "", e.Entity.UserId.ToString());
        foreach (var e in ChangeTracker.Entries<ItemAttachment>().Where(x => x.State is EntityState.Added or EntityState.Deleted).ToList())
            Add(e.Entity.ItemId, await StageOf(e.Entity.ItemId),
                e.State == EntityState.Added ? ChangeKinds.FileAdded : ChangeKinds.FileRemoved, "", e.Entity.FileName);

        if (changes.Count > 0) ItemChanges.AddRange(changes);
    }

    protected override void OnModelCreating(ModelBuilder b)
    {
        var encrypted = new ValueConverter<string, string>(
            plain => cipher.Encrypt(plain),
            stored => cipher.Decrypt(stored));

        b.Entity<AppUser>(e =>
        {
            e.ToTable("users");
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.Username).IsUnique();
            e.Property(x => x.Username).HasMaxLength(64);
            e.Property(x => x.Name).HasMaxLength(120);
            e.Property(x => x.Role).HasMaxLength(64);
            e.Property(x => x.PasswordHash).HasMaxLength(512);
            e.Property(x => x.HourlyCost).HasPrecision(12, 2);
            e.HasIndex(x => x.SupervisorId);
        });

        b.Entity<AppRole>(e =>
        {
            e.ToTable("roles");
            e.HasKey(x => x.Key);
            e.Property(x => x.Key).HasMaxLength(64);
            e.Property(x => x.Name).HasMaxLength(120);
            e.Property(x => x.Description).HasMaxLength(500);
            e.Property(x => x.Permissions).HasMaxLength(2000);
        });

        b.Entity<Project>(e =>
        {
            e.ToTable("projects");
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(160);
            e.Property(x => x.Description).HasMaxLength(2000);
        });

        b.Entity<ProjectMember>(e =>
        {
            e.ToTable("project_members");
            e.HasKey(x => new { x.ProjectId, x.UserId });
            e.Property(x => x.Role).HasMaxLength(24);
            e.Property(x => x.Responsibility).HasMaxLength(1000);
        });

        b.Entity<ProjectCustomer>(e =>
        {
            e.ToTable("project_customers");
            e.HasKey(x => new { x.ProjectId, x.UserId });
            e.Property(x => x.Responsibility).HasMaxLength(500);
        });

        b.Entity<Client>(e =>
        {
            e.ToTable("clients");
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(160);
            e.Property(x => x.MainContact).HasMaxLength(160);
            e.Property(x => x.Phone).HasColumnType("text").HasConversion(encrypted);
            e.Property(x => x.Email).HasColumnType("text").HasConversion(encrypted);
            e.Property(x => x.Website).HasColumnType("text").HasConversion(encrypted);
            e.Property(x => x.About).HasColumnType("text").HasConversion(encrypted);
            // A customer login belongs to at most one client, so one client can never see another client's work.
            e.HasIndex(x => x.PortalUserId).IsUnique();
        });

        b.Entity<ClientContact>(e =>
        {
            e.ToTable("client_contacts");
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(160);
            e.Property(x => x.Role).HasMaxLength(120);
            e.Property(x => x.Phone).HasColumnType("text").HasConversion(encrypted);
            e.Property(x => x.Email).HasColumnType("text").HasConversion(encrypted);
            e.HasIndex(x => x.ClientId);
        });

        b.Entity<ClientProject>(e =>
        {
            e.ToTable("client_projects");
            e.HasKey(x => new { x.ClientId, x.ProjectId });
            e.Property(x => x.ShortDescription).HasMaxLength(1000);
        });

        b.Entity<ProjectDocument>(e =>
        {
            e.ToTable("project_documents");
            e.HasKey(x => x.ProjectId);
            e.Property(x => x.Requirements).HasColumnType("text").HasConversion(encrypted);
            e.Property(x => x.Approach).HasColumnType("text").HasConversion(encrypted);
            e.Property(x => x.BusinessCase).HasColumnType("text").HasConversion(encrypted);
            e.Property(x => x.TechStack).HasColumnType("text").HasConversion(encrypted);
            e.Property(x => x.Architecture).HasColumnType("text").HasConversion(encrypted);
        });

        b.Entity<ProjectMilestone>(e =>
        {
            e.ToTable("milestones");
            e.HasKey(x => x.Id);
            e.Property(x => x.Title).HasMaxLength(200);
            e.Property(x => x.Status).HasMaxLength(16);
            e.HasIndex(x => x.ProjectId);
        });

        b.Entity<ResponsibilityItem>(e =>
        {
            e.ToTable("responsibilities");
            e.HasKey(x => x.Id);
            e.Property(x => x.Area).HasMaxLength(200);
            e.Property(x => x.ClientOwner).HasMaxLength(160);
            e.Property(x => x.Notes).HasColumnType("text").HasConversion(encrypted);
            e.HasIndex(x => x.ProjectId);
        });

        b.Entity<Product>(e =>
        {
            e.ToTable("products");
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(160);
            e.Property(x => x.Description).HasMaxLength(5000);
            e.HasIndex(x => x.Name).IsUnique();
        });

        b.Entity<TestCase>(e =>
        {
            e.ToTable("test_cases");
            e.HasKey(x => x.Id);
            e.Property(x => x.Title).HasMaxLength(200);
            e.Property(x => x.Steps).HasColumnType("text").HasConversion(encrypted);
            e.Property(x => x.Expected).HasColumnType("text").HasConversion(encrypted);
            e.Property(x => x.Status).HasMaxLength(16);
            e.HasIndex(x => x.ProjectId);
            e.HasIndex(x => x.ItemId);
        });

        b.Entity<TestComment>(e =>
        {
            e.ToTable("test_comments");
            e.HasKey(x => x.Id);
            e.Property(x => x.Text).HasColumnType("text").HasConversion(encrypted);
            e.HasIndex(x => x.TestCaseId);
        });

        b.Entity<LifecycleAnswer>(e =>
        {
            e.ToTable("lifecycle_answers");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).UseIdentityByDefaultColumn();
            e.Property(x => x.ToStatus).HasMaxLength(24);
            e.Property(x => x.Question).HasMaxLength(64);
            e.HasIndex(x => x.ItemId);
        });

        b.Entity<CommitteeMember>(e =>
        {
            e.ToTable("project_committee");
            e.HasKey(x => x.Id);
            e.Property(x => x.Role).HasMaxLength(24);
            e.Property(x => x.Name).HasMaxLength(160);
            e.Property(x => x.Phone).HasColumnType("text").HasConversion(encrypted);
            e.Property(x => x.Email).HasColumnType("text").HasConversion(encrypted);
            e.HasIndex(x => x.ProjectId);
        });

        b.Entity<PaymentSchedule>(e =>
        {
            e.ToTable("payment_schedule");
            e.HasKey(x => x.Id);
            e.Property(x => x.Title).HasMaxLength(200);
            e.Property(x => x.Amount).HasPrecision(14, 2);
            e.Property(x => x.Currency).HasMaxLength(3);
            e.Property(x => x.Notes).HasColumnType("text").HasConversion(encrypted);
            e.HasIndex(x => x.ProjectId);
            e.HasIndex(x => x.DueDate);
        });

        b.Entity<Reminder>(e =>
        {
            e.ToTable("reminders");
            e.HasKey(x => x.Id);
            e.Property(x => x.Title).HasMaxLength(200);
            e.Property(x => x.Kind).HasMaxLength(24);
            e.HasIndex(x => x.ProjectId);
            e.HasIndex(x => x.DueAt);
        });

        b.Entity<Supplier>(e =>
        {
            e.ToTable("suppliers");
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(160);
            e.Property(x => x.Contact).HasColumnType("text").HasConversion(encrypted);
            e.HasIndex(x => x.Name).IsUnique();
        });

        b.Entity<ProjectCost>(e =>
        {
            e.ToTable("project_costs");
            e.HasKey(x => x.Id);
            e.Property(x => x.Category).HasMaxLength(80);
            e.Property(x => x.Description).HasColumnType("text").HasConversion(encrypted);
            e.Property(x => x.Amount).HasPrecision(14, 2);
            e.Property(x => x.Currency).HasMaxLength(3);
            e.HasIndex(x => x.ProjectId);
        });

        b.Entity<CustomerContact>(e =>
        {
            e.ToTable("customer_contacts");
            e.HasKey(x => x.Id);
            e.Property(x => x.Channel).HasMaxLength(16);
            e.Property(x => x.Summary).HasColumnType("text").HasConversion(encrypted);
            e.HasIndex(x => new { x.ProjectId, x.CustomerId, x.At });
        });

        b.Entity<Escalation>(e =>
        {
            e.ToTable("escalations");
            e.HasKey(x => x.Id);
            var encryptedNullable = new ValueConverter<string?, string>(
                plain => cipher.Encrypt(plain ?? ""),
                stored => cipher.Decrypt(stored));
            e.Property(x => x.Reason).HasColumnType("text").HasConversion(encrypted);
            e.Property(x => x.Resolution).HasColumnType("text").HasConversion(encryptedNullable);
            e.HasIndex(x => x.ProjectId);
        });

        b.Entity<ProjectStage>(e =>
        {
            e.ToTable("stages");
            e.HasKey(x => x.Id);
            e.Property(x => x.Key).HasMaxLength(64);
            e.Property(x => x.Status).HasMaxLength(16);
            e.HasIndex(x => new { x.ProjectId, x.Key }).IsUnique();
        });

        b.Entity<StageAnswer>(e =>
        {
            e.ToTable("stage_answers");
            e.HasKey(x => x.Id);
            e.Property(x => x.QuestionKey).HasMaxLength(64);
            e.Property(x => x.Value).HasColumnType("text").HasConversion(encrypted);
            e.HasIndex(x => new { x.StageId, x.QuestionKey }).IsUnique();
        });

        b.Entity<WorkItem>(e =>
        {
            e.ToTable("items");
            e.HasKey(x => x.Id);
            // Encrypted columns are text: ciphertext is longer than the plain value.
            e.Property(x => x.Title).HasColumnType("text").HasConversion(encrypted);
            e.Property(x => x.Description).HasColumnType("text").HasConversion(encrypted);
            e.Property(x => x.Reason).HasColumnType("text").HasConversion(encrypted);
            e.Property(x => x.FixNeeded).HasColumnType("text").HasConversion(encrypted);
            e.Property(x => x.BusinessCase).HasColumnType("text").HasConversion(encrypted);
            e.Property(x => x.AcceptanceCriteria).HasColumnType("text").HasConversion(encrypted);
            e.Property(x => x.StepsToReproduce).HasColumnType("text").HasConversion(encrypted);
            e.Property(x => x.ExpectedResult).HasColumnType("text").HasConversion(encrypted);
            e.Property(x => x.ActualResult).HasColumnType("text").HasConversion(encrypted);
            e.Property(x => x.Environment).HasColumnType("text").HasConversion(encrypted);
            e.Property(x => x.HoldReason).HasColumnType("text").HasConversion(encrypted);
            e.Property(x => x.Type).HasMaxLength(16);
            e.Property(x => x.Status).HasMaxLength(16);
            e.Property(x => x.Severity).HasMaxLength(16);
            e.Property(x => x.Priority).HasMaxLength(16);
            e.Property(x => x.Source).HasMaxLength(16);
            e.HasIndex(x => new { x.Type, x.Status });
            e.HasIndex(x => x.ParentId);
            e.HasIndex(x => x.ProjectId);
            e.HasIndex(x => x.StageId);
            e.HasIndex(x => x.SprintId);
        });

        b.Entity<ItemAssignee>(e =>
        {
            e.ToTable("item_assignees");
            e.HasKey(x => new { x.ItemId, x.UserId });
        });

        b.Entity<ItemChange>(e =>
        {
            e.ToTable("item_changes");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).UseIdentityByDefaultColumn();
            e.Property(x => x.Stage).HasMaxLength(16);
            e.Property(x => x.Kind).HasMaxLength(16);
            e.Property(x => x.From).HasColumnType("text").HasConversion(encrypted);
            e.Property(x => x.To).HasColumnType("text").HasConversion(encrypted);
            e.Property(x => x.Note).HasColumnType("text").HasConversion(encrypted);
            e.HasIndex(x => new { x.ItemId, x.At });
        });

        b.Entity<ItemAttachment>(e =>
        {
            e.ToTable("item_attachments");
            e.HasKey(x => x.Id);
            e.Property(x => x.FileName).HasColumnType("text").HasConversion(encrypted);
            e.Property(x => x.Data).HasConversion(
                new ValueConverter<byte[], byte[]>(plain => cipher.EncryptBytes(plain), stored => cipher.DecryptBytes(stored)),
                // A stored file is never edited, so comparing references is enough.
                new ValueComparer<byte[]>((a, b) => ReferenceEquals(a, b), v => v.Length));
            e.HasIndex(x => x.ItemId);
            e.HasOne<WorkItem>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<DayPlan>(e =>
        {
            e.ToTable("day_plans");
            e.HasKey(x => new { x.UserId, x.Date, x.ItemId });
        });

        b.Entity<WorkTimer>(e =>
        {
            e.ToTable("work_timers");
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.ItemId, x.UserId });
            e.HasIndex(x => new { x.UserId, x.StoppedAt });
        });

        b.Entity<TaskFollowUp>(e =>
        {
            e.ToTable("task_followups");
            e.HasKey(x => x.Id);
            e.Property(x => x.Note).HasColumnType("text").HasConversion(encrypted);
            e.HasIndex(x => x.ItemId);
        });

        b.Entity<WorkflowEvent>(e =>
        {
            e.ToTable("workflow_events");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).UseIdentityByDefaultColumn();
            e.Property(x => x.Kind).HasMaxLength(32);
            e.Property(x => x.Note).HasColumnType("text").HasConversion(encrypted);
            e.HasIndex(x => new { x.ItemId, x.At });
            e.HasIndex(x => x.ProjectId);
        });

        b.Entity<KeyRotation>(e =>
        {
            e.ToTable("key_rotations");
            e.HasKey(x => x.Id);
            e.Property(x => x.KeyId).HasMaxLength(16);
            e.HasIndex(x => x.At);
        });

        b.Entity<Sprint>(e =>
        {
            e.ToTable("sprints");
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(120);
            e.Property(x => x.Goal).HasColumnType("text").HasConversion(encrypted);
            e.Property(x => x.Status).HasMaxLength(16);
            e.HasIndex(x => x.ProjectId);
        });

        b.Entity<Retrospective>(e =>
        {
            e.ToTable("retrospectives");
            e.HasKey(x => x.Id);
            e.Property(x => x.WentWell).HasColumnType("text").HasConversion(encrypted);
            e.Property(x => x.NotWorked).HasColumnType("text").HasConversion(encrypted);
            e.Property(x => x.Actions).HasColumnType("text").HasConversion(encrypted);
            e.HasIndex(x => x.SprintId).IsUnique();
        });

        b.Entity<LogEntry>(e =>
        {
            e.ToTable("logs");
            e.HasKey(x => x.Id);
            e.Property(x => x.Text).HasColumnType("text").HasConversion(encrypted);
            e.Property(x => x.Kind).HasMaxLength(16);
            e.Property(x => x.Hours).HasPrecision(5, 2);
            e.HasIndex(x => new { x.UserId, x.Date });
            e.HasIndex(x => x.ItemId);
        });

        b.Entity<Release>(e =>
        {
            e.ToTable("releases");
            e.HasKey(x => x.Id);
            e.Property(x => x.DocumentationRef).HasMaxLength(500);
            e.Property(x => x.RollbackPlan).HasMaxLength(2000);
            e.Property(x => x.CustomerNotice).HasMaxLength(2000);
            e.Property(x => x.PostCheckNote).HasMaxLength(2000);
            e.HasIndex(x => x.ItemId);
        });

        // Document store: one JSON document per (collection, key), held as jsonb in PostgreSQL.
        b.Entity<DocumentRecord>(e =>
        {
            e.ToTable("documents");
            e.HasKey(x => x.Id);
            e.Property(x => x.Collection).HasMaxLength(64);
            e.Property(x => x.Key).HasMaxLength(160);
            e.Property(x => x.Body).HasColumnType("jsonb");
            e.HasIndex(x => new { x.Collection, x.Key }).IsUnique();
        });

        b.Entity<OpsCheck>(e =>
        {
            e.ToTable("ops_checks");
            e.HasKey(x => new { x.Date, x.Key });
            e.Property(x => x.Key).HasMaxLength(64);
            e.Property(x => x.Answer).HasMaxLength(16);
            e.Property(x => x.Notes).HasMaxLength(2000);
        });

        b.Entity<AttendanceSession>(e =>
        {
            e.ToTable("attendance");
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.UserId, x.Date });
        });

        b.Entity<PresentationRecord>(e =>
        {
            e.ToTable("presentations");
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.UserId, x.Date }).IsUnique();
        });

        b.Entity<AuditEvent>(e =>
        {
            e.ToTable("audit");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).UseIdentityByDefaultColumn();
            e.Property(x => x.Action).HasMaxLength(64);
            e.Property(x => x.EntityType).HasMaxLength(32);
            e.Property(x => x.EntityId).HasMaxLength(64);
            e.Property(x => x.Detail).HasMaxLength(2000);
            e.Property(x => x.Ip).HasMaxLength(64);
            e.HasIndex(x => new { x.EntityType, x.EntityId });
            e.HasIndex(x => x.At);
        });
    }
}

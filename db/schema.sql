-- Daily Tracker database schema (PostgreSQL), version 2
--
-- Brings a database to the current schema, creating only what is missing. Safe to run on an empty
-- database, on an older one, or on one that is already current. Nothing is dropped and existing data
-- is not changed. Every statement is "if not exists" (or checked first), so it can be run again.
--
-- Order: tables, then missing columns, then indexes, keys and identity settings, then the migration history.
--
-- Columns added here to an older database are nullable unless they have a default, so the statement can
-- run on tables that already have rows.
--
-- Run (the database must already exist, and a backup should be taken first):
--   psql -h <host> -p <port> -U <user> -d <database> -v ON_ERROR_STOP=1 -f db/schema.sql

BEGIN;

-- Tables
CREATE TABLE IF NOT EXISTS public."__EFMigrationsHistory" (
    "MigrationId" character varying(150) NOT NULL,
    "ProductVersion" character varying(32) NOT NULL
);

CREATE TABLE IF NOT EXISTS public.attendance (
    "Id" uuid NOT NULL,
    "UserId" uuid NOT NULL,
    "Date" date NOT NULL,
    "LoginAt" timestamp with time zone NOT NULL,
    "LogoutAt" timestamp with time zone,
    "AutoClosed" boolean NOT NULL
);

CREATE TABLE IF NOT EXISTS public.audit (
    "Id" bigint NOT NULL,
    "At" timestamp with time zone NOT NULL,
    "ActorId" uuid,
    "Action" character varying(64) NOT NULL,
    "EntityType" character varying(32) NOT NULL,
    "EntityId" character varying(64) NOT NULL,
    "Detail" character varying(2000) NOT NULL,
    "Ip" character varying(64)
);

CREATE TABLE IF NOT EXISTS public.client_contacts (
    "Id" uuid NOT NULL,
    "ClientId" uuid NOT NULL,
    "Name" character varying(160) NOT NULL,
    "Role" character varying(120) NOT NULL,
    "Phone" text NOT NULL,
    "Email" text NOT NULL,
    "EscalationLevel" integer
);

CREATE TABLE IF NOT EXISTS public.client_projects (
    "ClientId" uuid NOT NULL,
    "ProjectId" uuid NOT NULL,
    "StartDate" date,
    "EndDate" date,
    "ShortDescription" character varying(1000) NOT NULL
);

CREATE TABLE IF NOT EXISTS public.clients (
    "Id" uuid NOT NULL,
    "Name" character varying(160) NOT NULL,
    "Phone" text NOT NULL,
    "Email" text NOT NULL,
    "Website" text NOT NULL,
    "About" text NOT NULL,
    "MainContact" character varying(160) NOT NULL,
    "CreatedAt" timestamp with time zone NOT NULL,
    "PortalUserId" uuid
);

CREATE TABLE IF NOT EXISTS public.customer_contacts (
    "Id" uuid NOT NULL,
    "ProjectId" uuid NOT NULL,
    "CustomerId" uuid NOT NULL,
    "StaffId" uuid NOT NULL,
    "At" timestamp with time zone NOT NULL,
    "Channel" character varying(16) NOT NULL,
    "Summary" text NOT NULL
);

CREATE TABLE IF NOT EXISTS public.day_plans (
    "UserId" uuid NOT NULL,
    "Date" date NOT NULL,
    "ItemId" uuid NOT NULL,
    "AddedAt" timestamp with time zone NOT NULL
);

CREATE TABLE IF NOT EXISTS public.documents (
    "Id" uuid NOT NULL,
    "Collection" character varying(64) NOT NULL,
    "Key" character varying(160) NOT NULL,
    "Body" jsonb NOT NULL,
    "Version" integer NOT NULL,
    "UpdatedAt" timestamp with time zone NOT NULL,
    "UpdatedBy" uuid
);

CREATE TABLE IF NOT EXISTS public.escalations (
    "Id" uuid NOT NULL,
    "ProjectId" uuid NOT NULL,
    "CustomerId" uuid,
    "ItemId" uuid,
    "Level" integer NOT NULL,
    "Reason" text NOT NULL,
    "RaisedBy" uuid NOT NULL,
    "RaisedAt" timestamp with time zone NOT NULL,
    "OwnerId" uuid,
    "ResolvedAt" timestamp with time zone,
    "Resolution" text
);

CREATE TABLE IF NOT EXISTS public.item_assignees (
    "ItemId" uuid NOT NULL,
    "UserId" uuid NOT NULL,
    "AssignedBy" uuid NOT NULL,
    "AssignedAt" timestamp with time zone NOT NULL
);

CREATE TABLE IF NOT EXISTS public.item_attachments (
    "Id" uuid NOT NULL,
    "ItemId" uuid NOT NULL,
    "FileName" text NOT NULL,
    "Size" integer NOT NULL,
    "Data" bytea NOT NULL,
    "UploadedBy" uuid NOT NULL,
    "UploadedAt" timestamp with time zone NOT NULL
);

CREATE TABLE IF NOT EXISTS public.item_changes (
    "Id" bigint NOT NULL,
    "ItemId" uuid NOT NULL,
    "At" timestamp with time zone NOT NULL,
    "ActorId" uuid,
    "Stage" character varying(16) NOT NULL,
    "Kind" character varying(16) NOT NULL,
    "From" text NOT NULL,
    "To" text NOT NULL,
    "Note" text NOT NULL
);

CREATE TABLE IF NOT EXISTS public.items (
    "Id" uuid NOT NULL,
    "Type" character varying(16) NOT NULL,
    "Title" text NOT NULL,
    "Description" text NOT NULL,
    "ProjectId" uuid,
    "ParentId" uuid,
    "StageId" uuid,
    "SprintId" uuid,
    "Status" character varying(16) NOT NULL,
    "Severity" character varying(16),
    "StoryPoints" integer,
    "StartDate" date,
    "DueDate" date,
    "Source" character varying(16) NOT NULL,
    "ReportedBy" uuid,
    "CreatedBy" uuid NOT NULL,
    "CreatedAt" timestamp with time zone NOT NULL,
    "UpdatedAt" timestamp with time zone NOT NULL,
    "FixedAt" timestamp with time zone,
    "AcceptanceCriteria" text DEFAULT ''::text NOT NULL,
    "ActualResult" text DEFAULT ''::text NOT NULL,
    "BusinessCase" text DEFAULT ''::text NOT NULL,
    "Environment" text DEFAULT ''::text NOT NULL,
    "ExpectedResult" text DEFAULT ''::text NOT NULL,
    "FixNeeded" text DEFAULT ''::text NOT NULL,
    "Priority" character varying(16),
    "Reason" text DEFAULT ''::text NOT NULL,
    "StepsToReproduce" text DEFAULT ''::text NOT NULL,
    "BuildsOnId" uuid,
    "EstimateMinutes" integer,
    "HoldReason" text DEFAULT ''::text NOT NULL,
    "IsAdditional" boolean DEFAULT false NOT NULL,
    "OnHoldSince" timestamp with time zone
);

CREATE TABLE IF NOT EXISTS public.key_rotations (
    "Id" uuid NOT NULL,
    "At" timestamp with time zone NOT NULL,
    "KeyId" character varying(16) NOT NULL,
    "Rows" integer NOT NULL,
    "ActorId" uuid
);

CREATE TABLE IF NOT EXISTS public.lifecycle_answers (
    "Id" bigint NOT NULL,
    "ItemId" uuid NOT NULL,
    "ToStatus" character varying(24) NOT NULL,
    "Question" character varying(64) NOT NULL,
    "Answer" boolean NOT NULL,
    "AnsweredBy" uuid NOT NULL,
    "At" timestamp with time zone NOT NULL
);

CREATE TABLE IF NOT EXISTS public.logs (
    "Id" uuid NOT NULL,
    "UserId" uuid NOT NULL,
    "Date" date NOT NULL,
    "Kind" character varying(16) NOT NULL,
    "ItemId" uuid,
    "Hours" numeric(5,2) NOT NULL,
    "Text" text NOT NULL,
    "CreatedAt" timestamp with time zone NOT NULL
);

CREATE TABLE IF NOT EXISTS public.milestones (
    "Id" uuid NOT NULL,
    "ProjectId" uuid NOT NULL,
    "Title" character varying(200) NOT NULL,
    "DueDate" date NOT NULL,
    "OwnerId" uuid,
    "Status" character varying(16) NOT NULL,
    "CompletedAt" timestamp with time zone
);

CREATE TABLE IF NOT EXISTS public.ops_checks (
    "Date" date NOT NULL,
    "Key" character varying(64) NOT NULL,
    "Answer" character varying(16) NOT NULL,
    "Notes" character varying(2000) NOT NULL,
    "AnsweredBy" uuid NOT NULL,
    "AnsweredAt" timestamp with time zone NOT NULL
);

CREATE TABLE IF NOT EXISTS public.payment_schedule (
    "Id" uuid NOT NULL,
    "ProjectId" uuid NOT NULL,
    "ClientId" uuid,
    "Title" character varying(200) NOT NULL,
    "Amount" numeric(14,2) NOT NULL,
    "Currency" character varying(3) NOT NULL,
    "DueDate" date NOT NULL,
    "PaidOn" date,
    "Notes" text NOT NULL,
    "CreatedAt" timestamp with time zone NOT NULL
);

CREATE TABLE IF NOT EXISTS public.presentations (
    "Id" uuid NOT NULL,
    "UserId" uuid NOT NULL,
    "Date" date NOT NULL,
    "MarkedBy" uuid NOT NULL,
    "MarkedAt" timestamp with time zone NOT NULL
);

CREATE TABLE IF NOT EXISTS public.products (
    "Id" uuid NOT NULL,
    "Name" character varying(160) NOT NULL,
    "Description" character varying(5000) NOT NULL,
    "CreatedAt" timestamp with time zone NOT NULL
);

CREATE TABLE IF NOT EXISTS public.project_committee (
    "Id" uuid NOT NULL,
    "ProjectId" uuid NOT NULL,
    "ContactId" uuid,
    "Role" character varying(24) NOT NULL,
    "Name" character varying(160) NOT NULL,
    "Phone" text NOT NULL,
    "Email" text NOT NULL,
    "AddedAt" timestamp with time zone NOT NULL
);

CREATE TABLE IF NOT EXISTS public.project_costs (
    "Id" uuid NOT NULL,
    "ProjectId" uuid NOT NULL,
    "SupplierId" uuid,
    "Category" character varying(80) NOT NULL,
    "Description" text NOT NULL,
    "Amount" numeric(14,2) NOT NULL,
    "Currency" character varying(3) NOT NULL,
    "IncurredOn" date NOT NULL,
    "RecordedBy" uuid NOT NULL,
    "RecordedAt" timestamp with time zone NOT NULL
);

CREATE TABLE IF NOT EXISTS public.project_customers (
    "ProjectId" uuid NOT NULL,
    "UserId" uuid NOT NULL,
    "Responsibility" character varying(500) NOT NULL,
    "ContactOwnerId" uuid
);

CREATE TABLE IF NOT EXISTS public.project_documents (
    "ProjectId" uuid NOT NULL,
    "Requirements" text NOT NULL,
    "Approach" text NOT NULL,
    "UpdatedAt" timestamp with time zone NOT NULL,
    "UpdatedBy" uuid NOT NULL,
    "Workflow" text DEFAULT ''::text NOT NULL,
    "Architecture" text DEFAULT ''::text NOT NULL,
    "BusinessCase" text DEFAULT ''::text NOT NULL,
    "TechStack" text DEFAULT ''::text NOT NULL
);

CREATE TABLE IF NOT EXISTS public.project_members (
    "ProjectId" uuid NOT NULL,
    "UserId" uuid NOT NULL,
    "Role" character varying(24) NOT NULL,
    "Responsibility" character varying(1000) NOT NULL,
    "AddedAt" timestamp with time zone NOT NULL
);

CREATE TABLE IF NOT EXISTS public.projects (
    "Id" uuid NOT NULL,
    "Name" character varying(160) NOT NULL,
    "Description" character varying(2000) NOT NULL,
    "Deadline" date,
    "CreatedAt" timestamp with time zone NOT NULL,
    "ProductId" uuid,
    "PlannedMinutes" integer DEFAULT 0 NOT NULL
);

CREATE TABLE IF NOT EXISTS public.releases (
    "Id" uuid NOT NULL,
    "ItemId" uuid NOT NULL,
    "DocumentationRef" character varying(500) NOT NULL,
    "RollbackPlan" character varying(2000) NOT NULL,
    "RollbackTested" boolean NOT NULL,
    "RequestedBy" uuid NOT NULL,
    "RequestedAt" timestamp with time zone NOT NULL,
    "CustomerNotice" character varying(2000) NOT NULL,
    "CustomerNotifiedAt" timestamp with time zone,
    "ApprovedBy" uuid,
    "ApprovedAt" timestamp with time zone,
    "ReleasedBy" uuid,
    "ReleasedAt" timestamp with time zone,
    "PostCheckedBy" uuid,
    "PostCheckedAt" timestamp with time zone,
    "PostCheckNote" character varying(2000) NOT NULL,
    "ClientChanges" text DEFAULT ''::text NOT NULL,
    "DbUpdateFirst" boolean DEFAULT false NOT NULL,
    "FrontendFeatures" text DEFAULT ''::text NOT NULL,
    "ProjectFeatures" text DEFAULT ''::text NOT NULL,
    "RunsOnLinux" boolean DEFAULT false NOT NULL,
    "ThirdPartyIntegrations" text DEFAULT ''::text CONSTRAINT "releases_SuppliesAdded_not_null" NOT NULL
);

CREATE TABLE IF NOT EXISTS public.reminders (
    "Id" uuid NOT NULL,
    "ProjectId" uuid NOT NULL,
    "ClientId" uuid,
    "Title" character varying(200) NOT NULL,
    "Kind" character varying(24) NOT NULL,
    "DueAt" timestamp with time zone NOT NULL,
    "OwnerId" uuid,
    "Done" boolean NOT NULL,
    "CreatedBy" uuid NOT NULL,
    "CreatedAt" timestamp with time zone NOT NULL
);

CREATE TABLE IF NOT EXISTS public.responsibilities (
    "Id" uuid NOT NULL,
    "ProjectId" uuid NOT NULL,
    "Area" character varying(200) NOT NULL,
    "TeamOwnerId" uuid,
    "ClientOwner" character varying(160) NOT NULL,
    "Notes" text NOT NULL
);

CREATE TABLE IF NOT EXISTS public.retrospectives (
    "Id" uuid NOT NULL,
    "SprintId" uuid NOT NULL,
    "WentWell" text NOT NULL,
    "NotWorked" text NOT NULL,
    "Actions" text NOT NULL,
    "FacilitatedBy" uuid NOT NULL,
    "CreatedAt" timestamp with time zone NOT NULL
);

CREATE TABLE IF NOT EXISTS public.roles (
    "Key" character varying(64) NOT NULL,
    "Name" character varying(120) NOT NULL,
    "Description" character varying(500) NOT NULL,
    "Permissions" character varying(2000) NOT NULL,
    "IsBuiltIn" boolean NOT NULL,
    "CreatedAt" timestamp with time zone NOT NULL,
    "Scopes" text DEFAULT ''::text NOT NULL
);

CREATE TABLE IF NOT EXISTS public.sprints (
    "Id" uuid NOT NULL,
    "ProjectId" uuid NOT NULL,
    "Name" character varying(120) NOT NULL,
    "Goal" text NOT NULL,
    "StartDate" date NOT NULL,
    "EndDate" date NOT NULL,
    "Status" character varying(16) NOT NULL,
    "CreatedAt" timestamp with time zone NOT NULL
);

CREATE TABLE IF NOT EXISTS public.stage_answers (
    "Id" uuid NOT NULL,
    "StageId" uuid NOT NULL,
    "QuestionKey" character varying(64) NOT NULL,
    "Value" text NOT NULL,
    "AnsweredBy" uuid NOT NULL,
    "AnsweredAt" timestamp with time zone NOT NULL
);

CREATE TABLE IF NOT EXISTS public.stages (
    "Id" uuid NOT NULL,
    "ProjectId" uuid NOT NULL,
    "Order" integer NOT NULL,
    "Key" character varying(64) NOT NULL,
    "Status" character varying(16) NOT NULL,
    "PlannedStart" date,
    "PlannedEnd" date,
    "OwnerId" uuid,
    "StartedAt" timestamp with time zone,
    "CompletedAt" timestamp with time zone
);

CREATE TABLE IF NOT EXISTS public.suppliers (
    "Id" uuid NOT NULL,
    "Name" character varying(160) NOT NULL,
    "Contact" text NOT NULL,
    "CreatedAt" timestamp with time zone NOT NULL
);

CREATE TABLE IF NOT EXISTS public.task_followups (
    "Id" uuid NOT NULL,
    "ItemId" uuid NOT NULL,
    "UserId" uuid NOT NULL,
    "OnDate" date NOT NULL,
    "Note" text NOT NULL,
    "NextFollowUpDate" date,
    "CreatedAt" timestamp with time zone NOT NULL
);

CREATE TABLE IF NOT EXISTS public.test_cases (
    "Id" uuid NOT NULL,
    "ProjectId" uuid NOT NULL,
    "ItemId" uuid,
    "Title" character varying(200) NOT NULL,
    "Steps" text NOT NULL,
    "Expected" text NOT NULL,
    "Status" character varying(16) NOT NULL,
    "TestedBy" uuid,
    "TestedAt" timestamp with time zone,
    "CreatedBy" uuid NOT NULL,
    "CreatedAt" timestamp with time zone NOT NULL
);

CREATE TABLE IF NOT EXISTS public.test_comments (
    "Id" uuid NOT NULL,
    "TestCaseId" uuid NOT NULL,
    "ParentId" uuid,
    "UserId" uuid NOT NULL,
    "Text" text NOT NULL,
    "CreatedAt" timestamp with time zone NOT NULL
);

CREATE TABLE IF NOT EXISTS public.users (
    "Id" uuid NOT NULL,
    "Name" character varying(120) NOT NULL,
    "Username" character varying(64) NOT NULL,
    "Role" character varying(64) NOT NULL,
    "PasswordHash" character varying(512) NOT NULL,
    "IsActive" boolean NOT NULL,
    "FailedLogins" integer NOT NULL,
    "LockedUntil" timestamp with time zone,
    "CreatedAt" timestamp with time zone NOT NULL,
    "SupervisorId" uuid,
    "SecurityStamp" uuid DEFAULT '00000000-0000-0000-0000-000000000000'::uuid NOT NULL,
    "HourlyCost" numeric(12,2) DEFAULT 0.0 NOT NULL
);

CREATE TABLE IF NOT EXISTS public.work_timers (
    "Id" bigint NOT NULL,
    "ItemId" uuid NOT NULL,
    "UserId" uuid NOT NULL,
    "StartedAt" timestamp with time zone NOT NULL,
    "StoppedAt" timestamp with time zone,
    "StopReason" text NOT NULL,
    "AutoClosed" boolean DEFAULT false NOT NULL,
    "CheckedAt" timestamp with time zone,
    "PromptedAt" timestamp with time zone
);

CREATE TABLE IF NOT EXISTS public.workflow_events (
    "Id" bigint NOT NULL,
    "ItemId" uuid NOT NULL,
    "ProjectId" uuid,
    "Kind" character varying(32) NOT NULL,
    "At" timestamp with time zone NOT NULL,
    "ActorId" uuid,
    "Note" text NOT NULL
);

-- Columns added to older databases
ALTER TABLE public.attendance ADD COLUMN IF NOT EXISTS "Id" uuid;
ALTER TABLE public.attendance ADD COLUMN IF NOT EXISTS "UserId" uuid;
ALTER TABLE public.attendance ADD COLUMN IF NOT EXISTS "Date" date;
ALTER TABLE public.attendance ADD COLUMN IF NOT EXISTS "LoginAt" timestamp with time zone;
ALTER TABLE public.attendance ADD COLUMN IF NOT EXISTS "LogoutAt" timestamp with time zone;
ALTER TABLE public.attendance ADD COLUMN IF NOT EXISTS "AutoClosed" boolean;
ALTER TABLE public.audit ADD COLUMN IF NOT EXISTS "At" timestamp with time zone;
ALTER TABLE public.audit ADD COLUMN IF NOT EXISTS "ActorId" uuid;
ALTER TABLE public.audit ADD COLUMN IF NOT EXISTS "Action" character varying(64);
ALTER TABLE public.audit ADD COLUMN IF NOT EXISTS "EntityType" character varying(32);
ALTER TABLE public.audit ADD COLUMN IF NOT EXISTS "EntityId" character varying(64);
ALTER TABLE public.audit ADD COLUMN IF NOT EXISTS "Detail" character varying(2000);
ALTER TABLE public.audit ADD COLUMN IF NOT EXISTS "Ip" character varying(64);
ALTER TABLE public.client_contacts ADD COLUMN IF NOT EXISTS "Id" uuid;
ALTER TABLE public.client_contacts ADD COLUMN IF NOT EXISTS "ClientId" uuid;
ALTER TABLE public.client_contacts ADD COLUMN IF NOT EXISTS "Name" character varying(160);
ALTER TABLE public.client_contacts ADD COLUMN IF NOT EXISTS "Role" character varying(120);
ALTER TABLE public.client_contacts ADD COLUMN IF NOT EXISTS "Phone" text;
ALTER TABLE public.client_contacts ADD COLUMN IF NOT EXISTS "Email" text;
ALTER TABLE public.client_contacts ADD COLUMN IF NOT EXISTS "EscalationLevel" integer;
ALTER TABLE public.client_projects ADD COLUMN IF NOT EXISTS "ClientId" uuid;
ALTER TABLE public.client_projects ADD COLUMN IF NOT EXISTS "ProjectId" uuid;
ALTER TABLE public.client_projects ADD COLUMN IF NOT EXISTS "StartDate" date;
ALTER TABLE public.client_projects ADD COLUMN IF NOT EXISTS "EndDate" date;
ALTER TABLE public.client_projects ADD COLUMN IF NOT EXISTS "ShortDescription" character varying(1000);
ALTER TABLE public.clients ADD COLUMN IF NOT EXISTS "Id" uuid;
ALTER TABLE public.clients ADD COLUMN IF NOT EXISTS "Name" character varying(160);
ALTER TABLE public.clients ADD COLUMN IF NOT EXISTS "Phone" text;
ALTER TABLE public.clients ADD COLUMN IF NOT EXISTS "Email" text;
ALTER TABLE public.clients ADD COLUMN IF NOT EXISTS "Website" text;
ALTER TABLE public.clients ADD COLUMN IF NOT EXISTS "About" text;
ALTER TABLE public.clients ADD COLUMN IF NOT EXISTS "MainContact" character varying(160);
ALTER TABLE public.clients ADD COLUMN IF NOT EXISTS "CreatedAt" timestamp with time zone;
ALTER TABLE public.clients ADD COLUMN IF NOT EXISTS "PortalUserId" uuid;
ALTER TABLE public.customer_contacts ADD COLUMN IF NOT EXISTS "Id" uuid;
ALTER TABLE public.customer_contacts ADD COLUMN IF NOT EXISTS "ProjectId" uuid;
ALTER TABLE public.customer_contacts ADD COLUMN IF NOT EXISTS "CustomerId" uuid;
ALTER TABLE public.customer_contacts ADD COLUMN IF NOT EXISTS "StaffId" uuid;
ALTER TABLE public.customer_contacts ADD COLUMN IF NOT EXISTS "At" timestamp with time zone;
ALTER TABLE public.customer_contacts ADD COLUMN IF NOT EXISTS "Channel" character varying(16);
ALTER TABLE public.customer_contacts ADD COLUMN IF NOT EXISTS "Summary" text;
ALTER TABLE public.day_plans ADD COLUMN IF NOT EXISTS "UserId" uuid;
ALTER TABLE public.day_plans ADD COLUMN IF NOT EXISTS "Date" date;
ALTER TABLE public.day_plans ADD COLUMN IF NOT EXISTS "ItemId" uuid;
ALTER TABLE public.day_plans ADD COLUMN IF NOT EXISTS "AddedAt" timestamp with time zone;
ALTER TABLE public.documents ADD COLUMN IF NOT EXISTS "Id" uuid;
ALTER TABLE public.documents ADD COLUMN IF NOT EXISTS "Collection" character varying(64);
ALTER TABLE public.documents ADD COLUMN IF NOT EXISTS "Key" character varying(160);
ALTER TABLE public.documents ADD COLUMN IF NOT EXISTS "Body" jsonb;
ALTER TABLE public.documents ADD COLUMN IF NOT EXISTS "Version" integer;
ALTER TABLE public.documents ADD COLUMN IF NOT EXISTS "UpdatedAt" timestamp with time zone;
ALTER TABLE public.documents ADD COLUMN IF NOT EXISTS "UpdatedBy" uuid;
ALTER TABLE public.escalations ADD COLUMN IF NOT EXISTS "Id" uuid;
ALTER TABLE public.escalations ADD COLUMN IF NOT EXISTS "ProjectId" uuid;
ALTER TABLE public.escalations ADD COLUMN IF NOT EXISTS "CustomerId" uuid;
ALTER TABLE public.escalations ADD COLUMN IF NOT EXISTS "ItemId" uuid;
ALTER TABLE public.escalations ADD COLUMN IF NOT EXISTS "Level" integer;
ALTER TABLE public.escalations ADD COLUMN IF NOT EXISTS "Reason" text;
ALTER TABLE public.escalations ADD COLUMN IF NOT EXISTS "RaisedBy" uuid;
ALTER TABLE public.escalations ADD COLUMN IF NOT EXISTS "RaisedAt" timestamp with time zone;
ALTER TABLE public.escalations ADD COLUMN IF NOT EXISTS "OwnerId" uuid;
ALTER TABLE public.escalations ADD COLUMN IF NOT EXISTS "ResolvedAt" timestamp with time zone;
ALTER TABLE public.escalations ADD COLUMN IF NOT EXISTS "Resolution" text;
ALTER TABLE public.item_assignees ADD COLUMN IF NOT EXISTS "ItemId" uuid;
ALTER TABLE public.item_assignees ADD COLUMN IF NOT EXISTS "UserId" uuid;
ALTER TABLE public.item_assignees ADD COLUMN IF NOT EXISTS "AssignedBy" uuid;
ALTER TABLE public.item_assignees ADD COLUMN IF NOT EXISTS "AssignedAt" timestamp with time zone;
ALTER TABLE public.item_attachments ADD COLUMN IF NOT EXISTS "Id" uuid;
ALTER TABLE public.item_attachments ADD COLUMN IF NOT EXISTS "ItemId" uuid;
ALTER TABLE public.item_attachments ADD COLUMN IF NOT EXISTS "FileName" text;
ALTER TABLE public.item_attachments ADD COLUMN IF NOT EXISTS "Size" integer;
ALTER TABLE public.item_attachments ADD COLUMN IF NOT EXISTS "Data" bytea;
ALTER TABLE public.item_attachments ADD COLUMN IF NOT EXISTS "UploadedBy" uuid;
ALTER TABLE public.item_attachments ADD COLUMN IF NOT EXISTS "UploadedAt" timestamp with time zone;
ALTER TABLE public.item_changes ADD COLUMN IF NOT EXISTS "ItemId" uuid;
ALTER TABLE public.item_changes ADD COLUMN IF NOT EXISTS "At" timestamp with time zone;
ALTER TABLE public.item_changes ADD COLUMN IF NOT EXISTS "ActorId" uuid;
ALTER TABLE public.item_changes ADD COLUMN IF NOT EXISTS "Stage" character varying(16);
ALTER TABLE public.item_changes ADD COLUMN IF NOT EXISTS "Kind" character varying(16);
ALTER TABLE public.item_changes ADD COLUMN IF NOT EXISTS "From" text;
ALTER TABLE public.item_changes ADD COLUMN IF NOT EXISTS "To" text;
ALTER TABLE public.item_changes ADD COLUMN IF NOT EXISTS "Note" text;
ALTER TABLE public.items ADD COLUMN IF NOT EXISTS "Id" uuid;
ALTER TABLE public.items ADD COLUMN IF NOT EXISTS "Type" character varying(16);
ALTER TABLE public.items ADD COLUMN IF NOT EXISTS "Title" text;
ALTER TABLE public.items ADD COLUMN IF NOT EXISTS "Description" text;
ALTER TABLE public.items ADD COLUMN IF NOT EXISTS "ProjectId" uuid;
ALTER TABLE public.items ADD COLUMN IF NOT EXISTS "ParentId" uuid;
ALTER TABLE public.items ADD COLUMN IF NOT EXISTS "StageId" uuid;
ALTER TABLE public.items ADD COLUMN IF NOT EXISTS "SprintId" uuid;
ALTER TABLE public.items ADD COLUMN IF NOT EXISTS "Status" character varying(16);
ALTER TABLE public.items ADD COLUMN IF NOT EXISTS "Severity" character varying(16);
ALTER TABLE public.items ADD COLUMN IF NOT EXISTS "StoryPoints" integer;
ALTER TABLE public.items ADD COLUMN IF NOT EXISTS "StartDate" date;
ALTER TABLE public.items ADD COLUMN IF NOT EXISTS "DueDate" date;
ALTER TABLE public.items ADD COLUMN IF NOT EXISTS "Source" character varying(16);
ALTER TABLE public.items ADD COLUMN IF NOT EXISTS "ReportedBy" uuid;
ALTER TABLE public.items ADD COLUMN IF NOT EXISTS "CreatedBy" uuid;
ALTER TABLE public.items ADD COLUMN IF NOT EXISTS "CreatedAt" timestamp with time zone;
ALTER TABLE public.items ADD COLUMN IF NOT EXISTS "UpdatedAt" timestamp with time zone;
ALTER TABLE public.items ADD COLUMN IF NOT EXISTS "FixedAt" timestamp with time zone;
ALTER TABLE public.items ADD COLUMN IF NOT EXISTS "AcceptanceCriteria" text DEFAULT ''::text NOT NULL;
ALTER TABLE public.items ADD COLUMN IF NOT EXISTS "ActualResult" text DEFAULT ''::text NOT NULL;
ALTER TABLE public.items ADD COLUMN IF NOT EXISTS "BusinessCase" text DEFAULT ''::text NOT NULL;
ALTER TABLE public.items ADD COLUMN IF NOT EXISTS "Environment" text DEFAULT ''::text NOT NULL;
ALTER TABLE public.items ADD COLUMN IF NOT EXISTS "ExpectedResult" text DEFAULT ''::text NOT NULL;
ALTER TABLE public.items ADD COLUMN IF NOT EXISTS "FixNeeded" text DEFAULT ''::text NOT NULL;
ALTER TABLE public.items ADD COLUMN IF NOT EXISTS "Priority" character varying(16);
ALTER TABLE public.items ADD COLUMN IF NOT EXISTS "Reason" text DEFAULT ''::text NOT NULL;
ALTER TABLE public.items ADD COLUMN IF NOT EXISTS "StepsToReproduce" text DEFAULT ''::text NOT NULL;
ALTER TABLE public.items ADD COLUMN IF NOT EXISTS "BuildsOnId" uuid;
ALTER TABLE public.items ADD COLUMN IF NOT EXISTS "EstimateMinutes" integer;
ALTER TABLE public.items ADD COLUMN IF NOT EXISTS "HoldReason" text DEFAULT ''::text NOT NULL;
ALTER TABLE public.items ADD COLUMN IF NOT EXISTS "IsAdditional" boolean DEFAULT false NOT NULL;
ALTER TABLE public.items ADD COLUMN IF NOT EXISTS "OnHoldSince" timestamp with time zone;
ALTER TABLE public.key_rotations ADD COLUMN IF NOT EXISTS "Id" uuid;
ALTER TABLE public.key_rotations ADD COLUMN IF NOT EXISTS "At" timestamp with time zone;
ALTER TABLE public.key_rotations ADD COLUMN IF NOT EXISTS "KeyId" character varying(16);
ALTER TABLE public.key_rotations ADD COLUMN IF NOT EXISTS "Rows" integer;
ALTER TABLE public.key_rotations ADD COLUMN IF NOT EXISTS "ActorId" uuid;
ALTER TABLE public.lifecycle_answers ADD COLUMN IF NOT EXISTS "ItemId" uuid;
ALTER TABLE public.lifecycle_answers ADD COLUMN IF NOT EXISTS "ToStatus" character varying(24);
ALTER TABLE public.lifecycle_answers ADD COLUMN IF NOT EXISTS "Question" character varying(64);
ALTER TABLE public.lifecycle_answers ADD COLUMN IF NOT EXISTS "Answer" boolean;
ALTER TABLE public.lifecycle_answers ADD COLUMN IF NOT EXISTS "AnsweredBy" uuid;
ALTER TABLE public.lifecycle_answers ADD COLUMN IF NOT EXISTS "At" timestamp with time zone;
ALTER TABLE public.logs ADD COLUMN IF NOT EXISTS "Id" uuid;
ALTER TABLE public.logs ADD COLUMN IF NOT EXISTS "UserId" uuid;
ALTER TABLE public.logs ADD COLUMN IF NOT EXISTS "Date" date;
ALTER TABLE public.logs ADD COLUMN IF NOT EXISTS "Kind" character varying(16);
ALTER TABLE public.logs ADD COLUMN IF NOT EXISTS "ItemId" uuid;
ALTER TABLE public.logs ADD COLUMN IF NOT EXISTS "Hours" numeric(5,2);
ALTER TABLE public.logs ADD COLUMN IF NOT EXISTS "Text" text;
ALTER TABLE public.logs ADD COLUMN IF NOT EXISTS "CreatedAt" timestamp with time zone;
ALTER TABLE public.milestones ADD COLUMN IF NOT EXISTS "Id" uuid;
ALTER TABLE public.milestones ADD COLUMN IF NOT EXISTS "ProjectId" uuid;
ALTER TABLE public.milestones ADD COLUMN IF NOT EXISTS "Title" character varying(200);
ALTER TABLE public.milestones ADD COLUMN IF NOT EXISTS "DueDate" date;
ALTER TABLE public.milestones ADD COLUMN IF NOT EXISTS "OwnerId" uuid;
ALTER TABLE public.milestones ADD COLUMN IF NOT EXISTS "Status" character varying(16);
ALTER TABLE public.milestones ADD COLUMN IF NOT EXISTS "CompletedAt" timestamp with time zone;
ALTER TABLE public.ops_checks ADD COLUMN IF NOT EXISTS "Date" date;
ALTER TABLE public.ops_checks ADD COLUMN IF NOT EXISTS "Key" character varying(64);
ALTER TABLE public.ops_checks ADD COLUMN IF NOT EXISTS "Answer" character varying(16);
ALTER TABLE public.ops_checks ADD COLUMN IF NOT EXISTS "Notes" character varying(2000);
ALTER TABLE public.ops_checks ADD COLUMN IF NOT EXISTS "AnsweredBy" uuid;
ALTER TABLE public.ops_checks ADD COLUMN IF NOT EXISTS "AnsweredAt" timestamp with time zone;
ALTER TABLE public.payment_schedule ADD COLUMN IF NOT EXISTS "Id" uuid;
ALTER TABLE public.payment_schedule ADD COLUMN IF NOT EXISTS "ProjectId" uuid;
ALTER TABLE public.payment_schedule ADD COLUMN IF NOT EXISTS "ClientId" uuid;
ALTER TABLE public.payment_schedule ADD COLUMN IF NOT EXISTS "Title" character varying(200);
ALTER TABLE public.payment_schedule ADD COLUMN IF NOT EXISTS "Amount" numeric(14,2);
ALTER TABLE public.payment_schedule ADD COLUMN IF NOT EXISTS "Currency" character varying(3);
ALTER TABLE public.payment_schedule ADD COLUMN IF NOT EXISTS "DueDate" date;
ALTER TABLE public.payment_schedule ADD COLUMN IF NOT EXISTS "PaidOn" date;
ALTER TABLE public.payment_schedule ADD COLUMN IF NOT EXISTS "Notes" text;
ALTER TABLE public.payment_schedule ADD COLUMN IF NOT EXISTS "CreatedAt" timestamp with time zone;
ALTER TABLE public.presentations ADD COLUMN IF NOT EXISTS "Id" uuid;
ALTER TABLE public.presentations ADD COLUMN IF NOT EXISTS "UserId" uuid;
ALTER TABLE public.presentations ADD COLUMN IF NOT EXISTS "Date" date;
ALTER TABLE public.presentations ADD COLUMN IF NOT EXISTS "MarkedBy" uuid;
ALTER TABLE public.presentations ADD COLUMN IF NOT EXISTS "MarkedAt" timestamp with time zone;
ALTER TABLE public.products ADD COLUMN IF NOT EXISTS "Id" uuid;
ALTER TABLE public.products ADD COLUMN IF NOT EXISTS "Name" character varying(160);
ALTER TABLE public.products ADD COLUMN IF NOT EXISTS "Description" character varying(5000);
ALTER TABLE public.products ADD COLUMN IF NOT EXISTS "CreatedAt" timestamp with time zone;
ALTER TABLE public.project_committee ADD COLUMN IF NOT EXISTS "Id" uuid;
ALTER TABLE public.project_committee ADD COLUMN IF NOT EXISTS "ProjectId" uuid;
ALTER TABLE public.project_committee ADD COLUMN IF NOT EXISTS "ContactId" uuid;
ALTER TABLE public.project_committee ADD COLUMN IF NOT EXISTS "Role" character varying(24);
ALTER TABLE public.project_committee ADD COLUMN IF NOT EXISTS "Name" character varying(160);
ALTER TABLE public.project_committee ADD COLUMN IF NOT EXISTS "Phone" text;
ALTER TABLE public.project_committee ADD COLUMN IF NOT EXISTS "Email" text;
ALTER TABLE public.project_committee ADD COLUMN IF NOT EXISTS "AddedAt" timestamp with time zone;
ALTER TABLE public.project_costs ADD COLUMN IF NOT EXISTS "Id" uuid;
ALTER TABLE public.project_costs ADD COLUMN IF NOT EXISTS "ProjectId" uuid;
ALTER TABLE public.project_costs ADD COLUMN IF NOT EXISTS "SupplierId" uuid;
ALTER TABLE public.project_costs ADD COLUMN IF NOT EXISTS "Category" character varying(80);
ALTER TABLE public.project_costs ADD COLUMN IF NOT EXISTS "Description" text;
ALTER TABLE public.project_costs ADD COLUMN IF NOT EXISTS "Amount" numeric(14,2);
ALTER TABLE public.project_costs ADD COLUMN IF NOT EXISTS "Currency" character varying(3);
ALTER TABLE public.project_costs ADD COLUMN IF NOT EXISTS "IncurredOn" date;
ALTER TABLE public.project_costs ADD COLUMN IF NOT EXISTS "RecordedBy" uuid;
ALTER TABLE public.project_costs ADD COLUMN IF NOT EXISTS "RecordedAt" timestamp with time zone;
ALTER TABLE public.project_customers ADD COLUMN IF NOT EXISTS "ProjectId" uuid;
ALTER TABLE public.project_customers ADD COLUMN IF NOT EXISTS "UserId" uuid;
ALTER TABLE public.project_customers ADD COLUMN IF NOT EXISTS "Responsibility" character varying(500);
ALTER TABLE public.project_customers ADD COLUMN IF NOT EXISTS "ContactOwnerId" uuid;
ALTER TABLE public.project_documents ADD COLUMN IF NOT EXISTS "ProjectId" uuid;
ALTER TABLE public.project_documents ADD COLUMN IF NOT EXISTS "Requirements" text;
ALTER TABLE public.project_documents ADD COLUMN IF NOT EXISTS "Approach" text;
ALTER TABLE public.project_documents ADD COLUMN IF NOT EXISTS "UpdatedAt" timestamp with time zone;
ALTER TABLE public.project_documents ADD COLUMN IF NOT EXISTS "UpdatedBy" uuid;
ALTER TABLE public.project_documents ADD COLUMN IF NOT EXISTS "Workflow" text DEFAULT ''::text NOT NULL;
ALTER TABLE public.project_documents ADD COLUMN IF NOT EXISTS "Architecture" text DEFAULT ''::text NOT NULL;
ALTER TABLE public.project_documents ADD COLUMN IF NOT EXISTS "BusinessCase" text DEFAULT ''::text NOT NULL;
ALTER TABLE public.project_documents ADD COLUMN IF NOT EXISTS "TechStack" text DEFAULT ''::text NOT NULL;
ALTER TABLE public.project_members ADD COLUMN IF NOT EXISTS "ProjectId" uuid;
ALTER TABLE public.project_members ADD COLUMN IF NOT EXISTS "UserId" uuid;
ALTER TABLE public.project_members ADD COLUMN IF NOT EXISTS "Role" character varying(24);
ALTER TABLE public.project_members ADD COLUMN IF NOT EXISTS "Responsibility" character varying(1000);
ALTER TABLE public.project_members ADD COLUMN IF NOT EXISTS "AddedAt" timestamp with time zone;
ALTER TABLE public.projects ADD COLUMN IF NOT EXISTS "Id" uuid;
ALTER TABLE public.projects ADD COLUMN IF NOT EXISTS "Name" character varying(160);
ALTER TABLE public.projects ADD COLUMN IF NOT EXISTS "Description" character varying(2000);
ALTER TABLE public.projects ADD COLUMN IF NOT EXISTS "Deadline" date;
ALTER TABLE public.projects ADD COLUMN IF NOT EXISTS "CreatedAt" timestamp with time zone;
ALTER TABLE public.projects ADD COLUMN IF NOT EXISTS "ProductId" uuid;
ALTER TABLE public.projects ADD COLUMN IF NOT EXISTS "PlannedMinutes" integer DEFAULT 0 NOT NULL;
ALTER TABLE public.releases ADD COLUMN IF NOT EXISTS "Id" uuid;
ALTER TABLE public.releases ADD COLUMN IF NOT EXISTS "ItemId" uuid;
ALTER TABLE public.releases ADD COLUMN IF NOT EXISTS "DocumentationRef" character varying(500);
ALTER TABLE public.releases ADD COLUMN IF NOT EXISTS "RollbackPlan" character varying(2000);
ALTER TABLE public.releases ADD COLUMN IF NOT EXISTS "RollbackTested" boolean;
ALTER TABLE public.releases ADD COLUMN IF NOT EXISTS "RequestedBy" uuid;
ALTER TABLE public.releases ADD COLUMN IF NOT EXISTS "RequestedAt" timestamp with time zone;
ALTER TABLE public.releases ADD COLUMN IF NOT EXISTS "CustomerNotice" character varying(2000);
ALTER TABLE public.releases ADD COLUMN IF NOT EXISTS "CustomerNotifiedAt" timestamp with time zone;
ALTER TABLE public.releases ADD COLUMN IF NOT EXISTS "ApprovedBy" uuid;
ALTER TABLE public.releases ADD COLUMN IF NOT EXISTS "ApprovedAt" timestamp with time zone;
ALTER TABLE public.releases ADD COLUMN IF NOT EXISTS "ReleasedBy" uuid;
ALTER TABLE public.releases ADD COLUMN IF NOT EXISTS "ReleasedAt" timestamp with time zone;
ALTER TABLE public.releases ADD COLUMN IF NOT EXISTS "PostCheckedBy" uuid;
ALTER TABLE public.releases ADD COLUMN IF NOT EXISTS "PostCheckedAt" timestamp with time zone;
ALTER TABLE public.releases ADD COLUMN IF NOT EXISTS "PostCheckNote" character varying(2000);
ALTER TABLE public.releases ADD COLUMN IF NOT EXISTS "ClientChanges" text DEFAULT ''::text NOT NULL;
ALTER TABLE public.releases ADD COLUMN IF NOT EXISTS "DbUpdateFirst" boolean DEFAULT false NOT NULL;
ALTER TABLE public.releases ADD COLUMN IF NOT EXISTS "FrontendFeatures" text DEFAULT ''::text NOT NULL;
ALTER TABLE public.releases ADD COLUMN IF NOT EXISTS "ProjectFeatures" text DEFAULT ''::text NOT NULL;
ALTER TABLE public.releases ADD COLUMN IF NOT EXISTS "RunsOnLinux" boolean DEFAULT false NOT NULL;
ALTER TABLE public.releases ADD COLUMN IF NOT EXISTS "ThirdPartyIntegrations" text DEFAULT ''::text NOT NULL;
ALTER TABLE public.reminders ADD COLUMN IF NOT EXISTS "Id" uuid;
ALTER TABLE public.reminders ADD COLUMN IF NOT EXISTS "ProjectId" uuid;
ALTER TABLE public.reminders ADD COLUMN IF NOT EXISTS "ClientId" uuid;
ALTER TABLE public.reminders ADD COLUMN IF NOT EXISTS "Title" character varying(200);
ALTER TABLE public.reminders ADD COLUMN IF NOT EXISTS "Kind" character varying(24);
ALTER TABLE public.reminders ADD COLUMN IF NOT EXISTS "DueAt" timestamp with time zone;
ALTER TABLE public.reminders ADD COLUMN IF NOT EXISTS "OwnerId" uuid;
ALTER TABLE public.reminders ADD COLUMN IF NOT EXISTS "Done" boolean;
ALTER TABLE public.reminders ADD COLUMN IF NOT EXISTS "CreatedBy" uuid;
ALTER TABLE public.reminders ADD COLUMN IF NOT EXISTS "CreatedAt" timestamp with time zone;
ALTER TABLE public.responsibilities ADD COLUMN IF NOT EXISTS "Id" uuid;
ALTER TABLE public.responsibilities ADD COLUMN IF NOT EXISTS "ProjectId" uuid;
ALTER TABLE public.responsibilities ADD COLUMN IF NOT EXISTS "Area" character varying(200);
ALTER TABLE public.responsibilities ADD COLUMN IF NOT EXISTS "TeamOwnerId" uuid;
ALTER TABLE public.responsibilities ADD COLUMN IF NOT EXISTS "ClientOwner" character varying(160);
ALTER TABLE public.responsibilities ADD COLUMN IF NOT EXISTS "Notes" text;
ALTER TABLE public.retrospectives ADD COLUMN IF NOT EXISTS "Id" uuid;
ALTER TABLE public.retrospectives ADD COLUMN IF NOT EXISTS "SprintId" uuid;
ALTER TABLE public.retrospectives ADD COLUMN IF NOT EXISTS "WentWell" text;
ALTER TABLE public.retrospectives ADD COLUMN IF NOT EXISTS "NotWorked" text;
ALTER TABLE public.retrospectives ADD COLUMN IF NOT EXISTS "Actions" text;
ALTER TABLE public.retrospectives ADD COLUMN IF NOT EXISTS "FacilitatedBy" uuid;
ALTER TABLE public.retrospectives ADD COLUMN IF NOT EXISTS "CreatedAt" timestamp with time zone;
ALTER TABLE public.roles ADD COLUMN IF NOT EXISTS "Key" character varying(64);
ALTER TABLE public.roles ADD COLUMN IF NOT EXISTS "Name" character varying(120);
ALTER TABLE public.roles ADD COLUMN IF NOT EXISTS "Description" character varying(500);
ALTER TABLE public.roles ADD COLUMN IF NOT EXISTS "Permissions" character varying(2000);
ALTER TABLE public.roles ADD COLUMN IF NOT EXISTS "IsBuiltIn" boolean;
ALTER TABLE public.roles ADD COLUMN IF NOT EXISTS "CreatedAt" timestamp with time zone;
ALTER TABLE public.roles ADD COLUMN IF NOT EXISTS "Scopes" text DEFAULT ''::text NOT NULL;
ALTER TABLE public.sprints ADD COLUMN IF NOT EXISTS "Id" uuid;
ALTER TABLE public.sprints ADD COLUMN IF NOT EXISTS "ProjectId" uuid;
ALTER TABLE public.sprints ADD COLUMN IF NOT EXISTS "Name" character varying(120);
ALTER TABLE public.sprints ADD COLUMN IF NOT EXISTS "Goal" text;
ALTER TABLE public.sprints ADD COLUMN IF NOT EXISTS "StartDate" date;
ALTER TABLE public.sprints ADD COLUMN IF NOT EXISTS "EndDate" date;
ALTER TABLE public.sprints ADD COLUMN IF NOT EXISTS "Status" character varying(16);
ALTER TABLE public.sprints ADD COLUMN IF NOT EXISTS "CreatedAt" timestamp with time zone;
ALTER TABLE public.stage_answers ADD COLUMN IF NOT EXISTS "Id" uuid;
ALTER TABLE public.stage_answers ADD COLUMN IF NOT EXISTS "StageId" uuid;
ALTER TABLE public.stage_answers ADD COLUMN IF NOT EXISTS "QuestionKey" character varying(64);
ALTER TABLE public.stage_answers ADD COLUMN IF NOT EXISTS "Value" text;
ALTER TABLE public.stage_answers ADD COLUMN IF NOT EXISTS "AnsweredBy" uuid;
ALTER TABLE public.stage_answers ADD COLUMN IF NOT EXISTS "AnsweredAt" timestamp with time zone;
ALTER TABLE public.stages ADD COLUMN IF NOT EXISTS "Id" uuid;
ALTER TABLE public.stages ADD COLUMN IF NOT EXISTS "ProjectId" uuid;
ALTER TABLE public.stages ADD COLUMN IF NOT EXISTS "Order" integer;
ALTER TABLE public.stages ADD COLUMN IF NOT EXISTS "Key" character varying(64);
ALTER TABLE public.stages ADD COLUMN IF NOT EXISTS "Status" character varying(16);
ALTER TABLE public.stages ADD COLUMN IF NOT EXISTS "PlannedStart" date;
ALTER TABLE public.stages ADD COLUMN IF NOT EXISTS "PlannedEnd" date;
ALTER TABLE public.stages ADD COLUMN IF NOT EXISTS "OwnerId" uuid;
ALTER TABLE public.stages ADD COLUMN IF NOT EXISTS "StartedAt" timestamp with time zone;
ALTER TABLE public.stages ADD COLUMN IF NOT EXISTS "CompletedAt" timestamp with time zone;
ALTER TABLE public.suppliers ADD COLUMN IF NOT EXISTS "Id" uuid;
ALTER TABLE public.suppliers ADD COLUMN IF NOT EXISTS "Name" character varying(160);
ALTER TABLE public.suppliers ADD COLUMN IF NOT EXISTS "Contact" text;
ALTER TABLE public.suppliers ADD COLUMN IF NOT EXISTS "CreatedAt" timestamp with time zone;
ALTER TABLE public.task_followups ADD COLUMN IF NOT EXISTS "Id" uuid;
ALTER TABLE public.task_followups ADD COLUMN IF NOT EXISTS "ItemId" uuid;
ALTER TABLE public.task_followups ADD COLUMN IF NOT EXISTS "UserId" uuid;
ALTER TABLE public.task_followups ADD COLUMN IF NOT EXISTS "OnDate" date;
ALTER TABLE public.task_followups ADD COLUMN IF NOT EXISTS "Note" text;
ALTER TABLE public.task_followups ADD COLUMN IF NOT EXISTS "NextFollowUpDate" date;
ALTER TABLE public.task_followups ADD COLUMN IF NOT EXISTS "CreatedAt" timestamp with time zone;
ALTER TABLE public.test_cases ADD COLUMN IF NOT EXISTS "Id" uuid;
ALTER TABLE public.test_cases ADD COLUMN IF NOT EXISTS "ProjectId" uuid;
ALTER TABLE public.test_cases ADD COLUMN IF NOT EXISTS "ItemId" uuid;
ALTER TABLE public.test_cases ADD COLUMN IF NOT EXISTS "Title" character varying(200);
ALTER TABLE public.test_cases ADD COLUMN IF NOT EXISTS "Steps" text;
ALTER TABLE public.test_cases ADD COLUMN IF NOT EXISTS "Expected" text;
ALTER TABLE public.test_cases ADD COLUMN IF NOT EXISTS "Status" character varying(16);
ALTER TABLE public.test_cases ADD COLUMN IF NOT EXISTS "TestedBy" uuid;
ALTER TABLE public.test_cases ADD COLUMN IF NOT EXISTS "TestedAt" timestamp with time zone;
ALTER TABLE public.test_cases ADD COLUMN IF NOT EXISTS "CreatedBy" uuid;
ALTER TABLE public.test_cases ADD COLUMN IF NOT EXISTS "CreatedAt" timestamp with time zone;
ALTER TABLE public.test_comments ADD COLUMN IF NOT EXISTS "Id" uuid;
ALTER TABLE public.test_comments ADD COLUMN IF NOT EXISTS "TestCaseId" uuid;
ALTER TABLE public.test_comments ADD COLUMN IF NOT EXISTS "ParentId" uuid;
ALTER TABLE public.test_comments ADD COLUMN IF NOT EXISTS "UserId" uuid;
ALTER TABLE public.test_comments ADD COLUMN IF NOT EXISTS "Text" text;
ALTER TABLE public.test_comments ADD COLUMN IF NOT EXISTS "CreatedAt" timestamp with time zone;
ALTER TABLE public.users ADD COLUMN IF NOT EXISTS "Id" uuid;
ALTER TABLE public.users ADD COLUMN IF NOT EXISTS "Name" character varying(120);
ALTER TABLE public.users ADD COLUMN IF NOT EXISTS "Username" character varying(64);
ALTER TABLE public.users ADD COLUMN IF NOT EXISTS "Role" character varying(64);
ALTER TABLE public.users ADD COLUMN IF NOT EXISTS "PasswordHash" character varying(512);
ALTER TABLE public.users ADD COLUMN IF NOT EXISTS "IsActive" boolean;
ALTER TABLE public.users ADD COLUMN IF NOT EXISTS "FailedLogins" integer;
ALTER TABLE public.users ADD COLUMN IF NOT EXISTS "LockedUntil" timestamp with time zone;
ALTER TABLE public.users ADD COLUMN IF NOT EXISTS "CreatedAt" timestamp with time zone;
ALTER TABLE public.users ADD COLUMN IF NOT EXISTS "SupervisorId" uuid;
ALTER TABLE public.users ADD COLUMN IF NOT EXISTS "SecurityStamp" uuid DEFAULT '00000000-0000-0000-0000-000000000000'::uuid NOT NULL;
ALTER TABLE public.users ADD COLUMN IF NOT EXISTS "HourlyCost" numeric(12,2) DEFAULT 0.0 NOT NULL;
ALTER TABLE public.work_timers ADD COLUMN IF NOT EXISTS "ItemId" uuid;
ALTER TABLE public.work_timers ADD COLUMN IF NOT EXISTS "UserId" uuid;
ALTER TABLE public.work_timers ADD COLUMN IF NOT EXISTS "StartedAt" timestamp with time zone;
ALTER TABLE public.work_timers ADD COLUMN IF NOT EXISTS "StoppedAt" timestamp with time zone;
ALTER TABLE public.work_timers ADD COLUMN IF NOT EXISTS "StopReason" text;
ALTER TABLE public.work_timers ADD COLUMN IF NOT EXISTS "AutoClosed" boolean DEFAULT false NOT NULL;
ALTER TABLE public.work_timers ADD COLUMN IF NOT EXISTS "CheckedAt" timestamp with time zone;
ALTER TABLE public.work_timers ADD COLUMN IF NOT EXISTS "PromptedAt" timestamp with time zone;
ALTER TABLE public.workflow_events ADD COLUMN IF NOT EXISTS "ItemId" uuid;
ALTER TABLE public.workflow_events ADD COLUMN IF NOT EXISTS "ProjectId" uuid;
ALTER TABLE public.workflow_events ADD COLUMN IF NOT EXISTS "Kind" character varying(32);
ALTER TABLE public.workflow_events ADD COLUMN IF NOT EXISTS "At" timestamp with time zone;
ALTER TABLE public.workflow_events ADD COLUMN IF NOT EXISTS "ActorId" uuid;
ALTER TABLE public.workflow_events ADD COLUMN IF NOT EXISTS "Note" text;

-- Indexes, keys and identity settings
DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_attribute WHERE attrelid = 'public.audit'::regclass AND attname = 'Id' AND attidentity <> '') THEN
    ALTER TABLE public.audit ALTER COLUMN "Id" ADD GENERATED BY DEFAULT AS IDENTITY (
    SEQUENCE NAME public."audit_Id_seq"
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1
);
  END IF;
END $$;

DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_attribute WHERE attrelid = 'public.item_changes'::regclass AND attname = 'Id' AND attidentity <> '') THEN
    ALTER TABLE public.item_changes ALTER COLUMN "Id" ADD GENERATED BY DEFAULT AS IDENTITY (
    SEQUENCE NAME public."item_changes_Id_seq"
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1
);
  END IF;
END $$;

DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_attribute WHERE attrelid = 'public.lifecycle_answers'::regclass AND attname = 'Id' AND attidentity <> '') THEN
    ALTER TABLE public.lifecycle_answers ALTER COLUMN "Id" ADD GENERATED BY DEFAULT AS IDENTITY (
    SEQUENCE NAME public."lifecycle_answers_Id_seq"
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1
);
  END IF;
END $$;

DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_attribute WHERE attrelid = 'public.work_timers'::regclass AND attname = 'Id' AND attidentity <> '') THEN
    ALTER TABLE public.work_timers ALTER COLUMN "Id" ADD GENERATED BY DEFAULT AS IDENTITY (
    SEQUENCE NAME public."work_timers_Id_seq"
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1
);
  END IF;
END $$;

DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_attribute WHERE attrelid = 'public.workflow_events'::regclass AND attname = 'Id' AND attidentity <> '') THEN
    ALTER TABLE public.workflow_events ALTER COLUMN "Id" ADD GENERATED BY DEFAULT AS IDENTITY (
    SEQUENCE NAME public."workflow_events_Id_seq"
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1
);
  END IF;
END $$;

DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'PK___EFMigrationsHistory') THEN
    ALTER TABLE ONLY public."__EFMigrationsHistory"
    ADD CONSTRAINT "PK___EFMigrationsHistory" PRIMARY KEY ("MigrationId");
  END IF;
END $$;

DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'PK_attendance') THEN
    ALTER TABLE ONLY public.attendance
    ADD CONSTRAINT "PK_attendance" PRIMARY KEY ("Id");
  END IF;
END $$;

DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'PK_audit') THEN
    ALTER TABLE ONLY public.audit
    ADD CONSTRAINT "PK_audit" PRIMARY KEY ("Id");
  END IF;
END $$;

DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'PK_client_contacts') THEN
    ALTER TABLE ONLY public.client_contacts
    ADD CONSTRAINT "PK_client_contacts" PRIMARY KEY ("Id");
  END IF;
END $$;

DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'PK_client_projects') THEN
    ALTER TABLE ONLY public.client_projects
    ADD CONSTRAINT "PK_client_projects" PRIMARY KEY ("ClientId", "ProjectId");
  END IF;
END $$;

DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'PK_clients') THEN
    ALTER TABLE ONLY public.clients
    ADD CONSTRAINT "PK_clients" PRIMARY KEY ("Id");
  END IF;
END $$;

DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'PK_customer_contacts') THEN
    ALTER TABLE ONLY public.customer_contacts
    ADD CONSTRAINT "PK_customer_contacts" PRIMARY KEY ("Id");
  END IF;
END $$;

DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'PK_day_plans') THEN
    ALTER TABLE ONLY public.day_plans
    ADD CONSTRAINT "PK_day_plans" PRIMARY KEY ("UserId", "Date", "ItemId");
  END IF;
END $$;

DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'PK_documents') THEN
    ALTER TABLE ONLY public.documents
    ADD CONSTRAINT "PK_documents" PRIMARY KEY ("Id");
  END IF;
END $$;

DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'PK_escalations') THEN
    ALTER TABLE ONLY public.escalations
    ADD CONSTRAINT "PK_escalations" PRIMARY KEY ("Id");
  END IF;
END $$;

DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'PK_item_assignees') THEN
    ALTER TABLE ONLY public.item_assignees
    ADD CONSTRAINT "PK_item_assignees" PRIMARY KEY ("ItemId", "UserId");
  END IF;
END $$;

DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'PK_item_attachments') THEN
    ALTER TABLE ONLY public.item_attachments
    ADD CONSTRAINT "PK_item_attachments" PRIMARY KEY ("Id");
  END IF;
END $$;

DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'PK_item_changes') THEN
    ALTER TABLE ONLY public.item_changes
    ADD CONSTRAINT "PK_item_changes" PRIMARY KEY ("Id");
  END IF;
END $$;

DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'PK_items') THEN
    ALTER TABLE ONLY public.items
    ADD CONSTRAINT "PK_items" PRIMARY KEY ("Id");
  END IF;
END $$;

DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'PK_key_rotations') THEN
    ALTER TABLE ONLY public.key_rotations
    ADD CONSTRAINT "PK_key_rotations" PRIMARY KEY ("Id");
  END IF;
END $$;

DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'PK_lifecycle_answers') THEN
    ALTER TABLE ONLY public.lifecycle_answers
    ADD CONSTRAINT "PK_lifecycle_answers" PRIMARY KEY ("Id");
  END IF;
END $$;

DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'PK_logs') THEN
    ALTER TABLE ONLY public.logs
    ADD CONSTRAINT "PK_logs" PRIMARY KEY ("Id");
  END IF;
END $$;

DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'PK_milestones') THEN
    ALTER TABLE ONLY public.milestones
    ADD CONSTRAINT "PK_milestones" PRIMARY KEY ("Id");
  END IF;
END $$;

DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'PK_ops_checks') THEN
    ALTER TABLE ONLY public.ops_checks
    ADD CONSTRAINT "PK_ops_checks" PRIMARY KEY ("Date", "Key");
  END IF;
END $$;

DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'PK_payment_schedule') THEN
    ALTER TABLE ONLY public.payment_schedule
    ADD CONSTRAINT "PK_payment_schedule" PRIMARY KEY ("Id");
  END IF;
END $$;

DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'PK_presentations') THEN
    ALTER TABLE ONLY public.presentations
    ADD CONSTRAINT "PK_presentations" PRIMARY KEY ("Id");
  END IF;
END $$;

DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'PK_products') THEN
    ALTER TABLE ONLY public.products
    ADD CONSTRAINT "PK_products" PRIMARY KEY ("Id");
  END IF;
END $$;

DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'PK_project_committee') THEN
    ALTER TABLE ONLY public.project_committee
    ADD CONSTRAINT "PK_project_committee" PRIMARY KEY ("Id");
  END IF;
END $$;

DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'PK_project_costs') THEN
    ALTER TABLE ONLY public.project_costs
    ADD CONSTRAINT "PK_project_costs" PRIMARY KEY ("Id");
  END IF;
END $$;

DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'PK_project_customers') THEN
    ALTER TABLE ONLY public.project_customers
    ADD CONSTRAINT "PK_project_customers" PRIMARY KEY ("ProjectId", "UserId");
  END IF;
END $$;

DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'PK_project_documents') THEN
    ALTER TABLE ONLY public.project_documents
    ADD CONSTRAINT "PK_project_documents" PRIMARY KEY ("ProjectId");
  END IF;
END $$;

DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'PK_project_members') THEN
    ALTER TABLE ONLY public.project_members
    ADD CONSTRAINT "PK_project_members" PRIMARY KEY ("ProjectId", "UserId");
  END IF;
END $$;

DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'PK_projects') THEN
    ALTER TABLE ONLY public.projects
    ADD CONSTRAINT "PK_projects" PRIMARY KEY ("Id");
  END IF;
END $$;

DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'PK_releases') THEN
    ALTER TABLE ONLY public.releases
    ADD CONSTRAINT "PK_releases" PRIMARY KEY ("Id");
  END IF;
END $$;

DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'PK_reminders') THEN
    ALTER TABLE ONLY public.reminders
    ADD CONSTRAINT "PK_reminders" PRIMARY KEY ("Id");
  END IF;
END $$;

DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'PK_responsibilities') THEN
    ALTER TABLE ONLY public.responsibilities
    ADD CONSTRAINT "PK_responsibilities" PRIMARY KEY ("Id");
  END IF;
END $$;

DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'PK_retrospectives') THEN
    ALTER TABLE ONLY public.retrospectives
    ADD CONSTRAINT "PK_retrospectives" PRIMARY KEY ("Id");
  END IF;
END $$;

DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'PK_roles') THEN
    ALTER TABLE ONLY public.roles
    ADD CONSTRAINT "PK_roles" PRIMARY KEY ("Key");
  END IF;
END $$;

DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'PK_sprints') THEN
    ALTER TABLE ONLY public.sprints
    ADD CONSTRAINT "PK_sprints" PRIMARY KEY ("Id");
  END IF;
END $$;

DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'PK_stage_answers') THEN
    ALTER TABLE ONLY public.stage_answers
    ADD CONSTRAINT "PK_stage_answers" PRIMARY KEY ("Id");
  END IF;
END $$;

DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'PK_stages') THEN
    ALTER TABLE ONLY public.stages
    ADD CONSTRAINT "PK_stages" PRIMARY KEY ("Id");
  END IF;
END $$;

DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'PK_suppliers') THEN
    ALTER TABLE ONLY public.suppliers
    ADD CONSTRAINT "PK_suppliers" PRIMARY KEY ("Id");
  END IF;
END $$;

DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'PK_task_followups') THEN
    ALTER TABLE ONLY public.task_followups
    ADD CONSTRAINT "PK_task_followups" PRIMARY KEY ("Id");
  END IF;
END $$;

DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'PK_test_cases') THEN
    ALTER TABLE ONLY public.test_cases
    ADD CONSTRAINT "PK_test_cases" PRIMARY KEY ("Id");
  END IF;
END $$;

DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'PK_test_comments') THEN
    ALTER TABLE ONLY public.test_comments
    ADD CONSTRAINT "PK_test_comments" PRIMARY KEY ("Id");
  END IF;
END $$;

DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'PK_users') THEN
    ALTER TABLE ONLY public.users
    ADD CONSTRAINT "PK_users" PRIMARY KEY ("Id");
  END IF;
END $$;

DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'PK_work_timers') THEN
    ALTER TABLE ONLY public.work_timers
    ADD CONSTRAINT "PK_work_timers" PRIMARY KEY ("Id");
  END IF;
END $$;

DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'PK_workflow_events') THEN
    ALTER TABLE ONLY public.workflow_events
    ADD CONSTRAINT "PK_workflow_events" PRIMARY KEY ("Id");
  END IF;
END $$;

CREATE INDEX IF NOT EXISTS "IX_attendance_UserId_Date" ON public.attendance USING btree ("UserId", "Date");

CREATE INDEX IF NOT EXISTS "IX_audit_At" ON public.audit USING btree ("At");

CREATE INDEX IF NOT EXISTS "IX_audit_EntityType_EntityId" ON public.audit USING btree ("EntityType", "EntityId");

CREATE INDEX IF NOT EXISTS "IX_client_contacts_ClientId" ON public.client_contacts USING btree ("ClientId");

CREATE UNIQUE INDEX IF NOT EXISTS "IX_clients_PortalUserId" ON public.clients USING btree ("PortalUserId");

CREATE INDEX IF NOT EXISTS "IX_customer_contacts_ProjectId_CustomerId_At" ON public.customer_contacts USING btree ("ProjectId", "CustomerId", "At");

CREATE UNIQUE INDEX IF NOT EXISTS "IX_documents_Collection_Key" ON public.documents USING btree ("Collection", "Key");

CREATE INDEX IF NOT EXISTS "IX_escalations_ProjectId" ON public.escalations USING btree ("ProjectId");

CREATE INDEX IF NOT EXISTS "IX_item_attachments_ItemId" ON public.item_attachments USING btree ("ItemId");

CREATE INDEX IF NOT EXISTS "IX_item_changes_ItemId_At" ON public.item_changes USING btree ("ItemId", "At");

CREATE INDEX IF NOT EXISTS "IX_items_ParentId" ON public.items USING btree ("ParentId");

CREATE INDEX IF NOT EXISTS "IX_items_ProjectId" ON public.items USING btree ("ProjectId");

CREATE INDEX IF NOT EXISTS "IX_items_SprintId" ON public.items USING btree ("SprintId");

CREATE INDEX IF NOT EXISTS "IX_items_StageId" ON public.items USING btree ("StageId");

CREATE INDEX IF NOT EXISTS "IX_items_Type_Status" ON public.items USING btree ("Type", "Status");

CREATE INDEX IF NOT EXISTS "IX_key_rotations_At" ON public.key_rotations USING btree ("At");

CREATE INDEX IF NOT EXISTS "IX_lifecycle_answers_ItemId" ON public.lifecycle_answers USING btree ("ItemId");

CREATE INDEX IF NOT EXISTS "IX_logs_ItemId" ON public.logs USING btree ("ItemId");

CREATE INDEX IF NOT EXISTS "IX_logs_UserId_Date" ON public.logs USING btree ("UserId", "Date");

CREATE INDEX IF NOT EXISTS "IX_milestones_ProjectId" ON public.milestones USING btree ("ProjectId");

CREATE INDEX IF NOT EXISTS "IX_payment_schedule_DueDate" ON public.payment_schedule USING btree ("DueDate");

CREATE INDEX IF NOT EXISTS "IX_payment_schedule_ProjectId" ON public.payment_schedule USING btree ("ProjectId");

CREATE UNIQUE INDEX IF NOT EXISTS "IX_presentations_UserId_Date" ON public.presentations USING btree ("UserId", "Date");

CREATE UNIQUE INDEX IF NOT EXISTS "IX_products_Name" ON public.products USING btree ("Name");

CREATE INDEX IF NOT EXISTS "IX_project_committee_ProjectId" ON public.project_committee USING btree ("ProjectId");

CREATE INDEX IF NOT EXISTS "IX_project_costs_ProjectId" ON public.project_costs USING btree ("ProjectId");

CREATE INDEX IF NOT EXISTS "IX_releases_ItemId" ON public.releases USING btree ("ItemId");

CREATE INDEX IF NOT EXISTS "IX_reminders_DueAt" ON public.reminders USING btree ("DueAt");

CREATE INDEX IF NOT EXISTS "IX_reminders_ProjectId" ON public.reminders USING btree ("ProjectId");

CREATE INDEX IF NOT EXISTS "IX_responsibilities_ProjectId" ON public.responsibilities USING btree ("ProjectId");

CREATE UNIQUE INDEX IF NOT EXISTS "IX_retrospectives_SprintId" ON public.retrospectives USING btree ("SprintId");

CREATE INDEX IF NOT EXISTS "IX_sprints_ProjectId" ON public.sprints USING btree ("ProjectId");

CREATE UNIQUE INDEX IF NOT EXISTS "IX_stage_answers_StageId_QuestionKey" ON public.stage_answers USING btree ("StageId", "QuestionKey");

CREATE UNIQUE INDEX IF NOT EXISTS "IX_stages_ProjectId_Key" ON public.stages USING btree ("ProjectId", "Key");

CREATE UNIQUE INDEX IF NOT EXISTS "IX_suppliers_Name" ON public.suppliers USING btree ("Name");

CREATE INDEX IF NOT EXISTS "IX_task_followups_ItemId" ON public.task_followups USING btree ("ItemId");

CREATE INDEX IF NOT EXISTS "IX_test_cases_ItemId" ON public.test_cases USING btree ("ItemId");

CREATE INDEX IF NOT EXISTS "IX_test_cases_ProjectId" ON public.test_cases USING btree ("ProjectId");

CREATE INDEX IF NOT EXISTS "IX_test_comments_TestCaseId" ON public.test_comments USING btree ("TestCaseId");

CREATE INDEX IF NOT EXISTS "IX_users_SupervisorId" ON public.users USING btree ("SupervisorId");

CREATE UNIQUE INDEX IF NOT EXISTS "IX_users_Username" ON public.users USING btree ("Username");

CREATE INDEX IF NOT EXISTS "IX_work_timers_ItemId_UserId" ON public.work_timers USING btree ("ItemId", "UserId");

CREATE INDEX IF NOT EXISTS "IX_work_timers_UserId_StoppedAt" ON public.work_timers USING btree ("UserId", "StoppedAt");

CREATE INDEX IF NOT EXISTS "IX_workflow_events_ItemId_At" ON public.workflow_events USING btree ("ItemId", "At");

CREATE INDEX IF NOT EXISTS "IX_workflow_events_ProjectId" ON public.workflow_events USING btree ("ProjectId");

DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'FK_item_attachments_items_ItemId') THEN
    ALTER TABLE ONLY public.item_attachments
    ADD CONSTRAINT "FK_item_attachments_items_ItemId" FOREIGN KEY ("ItemId") REFERENCES public.items("Id") ON DELETE CASCADE;
  END IF;
END $$;

-- Migration history: so `dotnet ef database update` treats these migrations as applied.
CREATE TABLE IF NOT EXISTS "__EFMigrationsHistory" (
    "MigrationId" character varying(150) NOT NULL,
    "ProductVersion" character varying(32) NOT NULL,
    CONSTRAINT "PK___EFMigrationsHistory" PRIMARY KEY ("MigrationId")
);
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20261029092505_InitialCreate', '10.0.14') ON CONFLICT DO NOTHING;
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20261029103136_AddSupervisor', '10.0.14') ON CONFLICT DO NOTHING;
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20261029151435_AddCosts', '10.0.14') ON CONFLICT DO NOTHING;
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20261029173105_AddClientRecords', '10.0.14') ON CONFLICT DO NOTHING;
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20261029174126_AddClientPortalAccess', '10.0.14') ON CONFLICT DO NOTHING;
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20261030041311_AddDeliveryAndPayments', '10.0.14') ON CONFLICT DO NOTHING;
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20261030055815_AddCommittee', '10.0.14') ON CONFLICT DO NOTHING;
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20261030062215_AddLifecycleAndWorkflow', '10.0.14') ON CONFLICT DO NOTHING;
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20261031133149_AddItemBrief', '10.0.14') ON CONFLICT DO NOTHING;
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20261103050452_AddOpsChecks', '10.0.14') ON CONFLICT DO NOTHING;
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20261103051233_AddReleases', '10.0.14') ON CONFLICT DO NOTHING;
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20261105130601_AddDocumentStore', '10.0.14') ON CONFLICT DO NOTHING;
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20261105133107_AddProjectBrief', '10.0.14') ON CONFLICT DO NOTHING;
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20261114053925_AddWorkTimers', '10.0.14') ON CONFLICT DO NOTHING;
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20261114054208_AddReleaseChecklist', '10.0.14') ON CONFLICT DO NOTHING;
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20261114054541_RenameSuppliesToThirdPartyIntegrations', '10.0.14') ON CONFLICT DO NOTHING;
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20261212020355_AddMyDayHistoryAndAttachments', '10.0.14') ON CONFLICT DO NOTHING;
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20261212030211_RevokeSessions', '10.0.14') ON CONFLICT DO NOTHING;
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20261212041806_AddTimerCheckIn', '10.0.14') ON CONFLICT DO NOTHING;
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20261212081951_AddKeyRotations', '10.0.14') ON CONFLICT DO NOTHING;
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20261212083821_AddHoursAndCost', '10.0.14') ON CONFLICT DO NOTHING;
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20261212140432_AddRoleScopes', '10.0.14') ON CONFLICT DO NOTHING;

COMMIT;

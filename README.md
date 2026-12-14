# Project Management Tracker

One place for the team's daily work: attendance, what each person did, tasks and who has them, projects with
deadlines and timelines, stages with questionnaires, sprints, bugs, clients and escalations, and reports.

- **Backend:** ASP.NET Core (.NET 10), Entity Framework Core, PostgreSQL
- **Frontend:** plain HTML, CSS and JavaScript in `src/DailyTracker.Api/wwwroot` (no external scripts)
- **Secrets:** only in `.env` (never committed, never in source)

## Set up on a normal Windows install

1. Install the **.NET 10 SDK** and **PostgreSQL 18**.
2. Create a database role and database. In `psql` as the `postgres` superuser:

   ```sql
   CREATE ROLE dailytracker LOGIN PASSWORD '<choose a strong password>';
   CREATE DATABASE dailytracker OWNER dailytracker;
   REVOKE ALL ON DATABASE dailytracker FROM PUBLIC;
   ```

3. Copy `.env.example` to `.env` at the repo root and fill in every value:

   ```powershell
   Copy-Item .env.example .env
   ```

   Generate the data key with:

   ```powershell
   [Convert]::ToBase64String([System.Security.Cryptography.RandomNumberGenerator]::GetBytes(32))   # DT_DATA_KEY
   ```

   `DT_JWT_KEY` must be at least 32 characters. `DT_ADMIN_PASSWORD` must be at least 12 characters.

4. Run the app:

   ```powershell
   dotnet run --project src/DailyTracker.Api --launch-profile http
   ```

   The first run applies the database migrations, creates the default roles, and creates the admin account from `.env`.
   Open the address shown in the console (by default http://localhost:5258) and log in with `DT_ADMIN_USERNAME` and `DT_ADMIN_PASSWORD`.

5. Run the tests. They create and drop their own throwaway databases:

   ```powershell
   dotnet test DailyTracker.slnx
   ```

## Who sees what: roles

A **role** is a named set of permissions. Every page, button and report checks the permission, so people only see
what their role allows. There are four built-in roles:

| Role | What it is for |
|---|---|
| Administrator | Everything, including users and roles. Always keeps every permission. |
| Manager | Runs projects, completes stages, sees management reports and the audit trail. Cannot manage users or roles. |
| Team member | Logs their own work, works on tasks and bugs, sees team reports. Cannot set task hours or create features. |
| Client | Uses the client portal for the projects they were given. Nothing internal. |

Admins create more roles on the **Roles** page. Each role is a grid: one row per area (for example Work, Projects or
Reports) and one column per action: **View** (see what is already there), **Read** (add and read), **Update**,
**Delete** and **Export**. Areas that a role does not use are hidden, and **Show all areas** reveals them. The
Administrator role always keeps everything. **Users** is a separate page for people: create them, assign one role,
deactivate them, or reset their password.

**Hours on tasks.** Only the supervisor (the `hours.update` permission) sets the hours on a task. A project manager can
also set hours on features and enhancements. Everyone else creates tasks without hours, and the field is locked for them.

**Scope (own or all records).** For the **Work** and **Team** areas a role can be set to *Own records only*. That person
then sees and changes only the items they created, reported, are assigned to, or logged time or changes on, and on
Team day only their own row. Every other area is always all records. The Administrator is never narrowed.

## Dashboard and reporting line

After sign-in you land on the **Dashboard**. It shows:

- **Pending and achieved** for tasks, bugs, features, and project stages, each with a percentage achieved.
- **Which stage the work is in:** project stages (not started, in progress, completed) and tasks by status.
- **Overdue** work and the totals.
- **People reporting to you**, with their pending tasks, bugs, features, and overdue items.

Everything is limited to what is assigned to you, or to someone below you in the reporting line. Set that line on the
**Users** page under **Reports to**. A supervisor sees their own work and the work of everyone below them. An admin
sees everyone. Clients use the portal and do not see the dashboard. The line cannot loop back on itself.

## Day to day

- **Today:** check-in happens when you log in. Write what you did, link it to a task, feature or bug, and present
  your day when you are done. A presented day is locked.
- **Team day:** who was in, what each person logged, and who has presented. Admins and managers can close a stuck session.
- **Tasks:** everyone can see every task, who has it, who assigned it, and when it is due. A task can have several
  people; tick them when you create or change it.
- **Features and bugs:** a bug belongs to a feature. Every fix is a timestamped step on the bug's timeline.
- **Import from Excel:** on *Features & bugs*, download the template, fill in one row per feature, bug or enhancement,
  and import it. Dropdowns come from your live projects, features, stages, sprints and people. The Instructions sheet
  lists what each type needs. If any row has a problem nothing is saved, and each problem is listed by row and column.
  A title already on that project is refused, so importing the same file twice creates no duplicates.
- **Morning report:** the last working day for each person: attendance, work logged, steps recorded, blockers, what is
  next, and what to raise in the meeting.
- **Insights:** each person's finished items, bugs fixed, points, on-time rate, rework, hours, attendance and overdue
  work over any period, with charts and observations worth a conversation. There is no single score.

The morning report and Insights follow the reporting line: you see yourself and everyone below you. People with
*Management reports* and administrators see everyone. A member with nobody reporting to them sees only themselves.

## Projects

Each project has:

- **A deadline.** The project page shows days left, or how many days late.
- **A timeline chart.** Stages and tasks drawn against the deadline, with today marked.
- **Team and responsibilities.** Each person has a role on the project (owner, lead, developer, tester, UAT approver,
  observer) and a written responsibility.
- **Clients and responsibilities.** Each client has what they are responsible for (for example, "signs off UAT")
  and which team member keeps in touch with them.
- **Eight stages**, each with its procedure and a questionnaire: consulted the client, timing agreed and its
  details, acceptance and who gave it, what the client explicitly said, what they hinted at, and notes on bugs.
  A stage cannot be completed until its questions are answered, and while critical or high bugs in it are open. The
  stages that need written acceptance (user acceptance, production, post-release) also need the client's acceptance.
  The **Check** button lists what is still missing.
- **A project report.** Every task and bug, collapsible. Open one to see each step with its time and how long it lasted
  before the next step: assigned or started, finished, given for testing, reworked, pre-production, user acceptance,
  moved to production, client confirmed, and client feedback.

## Sprints and backlog

Plan work in sprints with a goal and dates. Starting a sprint makes it the active one for its project. The sprint page
shows a burndown (ideal pace against what is actually left), the work in the sprint, a backlog of work not yet planned,
and a retrospective: what went well, what did not, and what to change next time. The **Reports** page shows velocity
across closed sprints.

## Clients and escalations

- **Contacts:** log each conversation with a client, by call, email, meeting, visit, or the portal, with a summary.
- **Escalations:** raise one at level 1 (team lead), 2 (manager) or 3 (executive), with the reason. Resolve it with
  how it was closed.
- **The client map** shows, for each client and project: responsibility, who keeps in touch, contacts in the last
  30 days, days since last contact (flagged overdue after 7 days), issues raised and open, average time to first
  response, escalations open and resolved, and average time to resolve an escalation.

## Clients and project documents

**Clients** (the Clients tab) are client organisations, separate from the portal logins under *Client access*.

1. **Add a client:** name, main contact (the leader), phone, email, website, and what they do. Contact details are
   encrypted at rest.
2. **Contacts and escalation matrix:** add each person the team should call. Level 1 is the first call, then 2, then 3.
3. **Link a project:** pick a project, set the period of work for this client, and write a short description. One client
   can be linked to many projects.
4. **Responsibility matrix:** for each linked project, record what is covered, the team owner, and the client-side owner.

**Project document** (on each project page) holds the requirements, how the work will be done, and the timeline
milestones. Each milestone has a due date and an owner, can be marked done, and is flagged when it is overdue.

## Costs and suppliers

Each project has a **Costs and suppliers** section, for people with the *Manage costs and suppliers* permission
(Administrator and Manager by default). Record each cost with:

- **A category you choose.** Type any name, such as Travel, Software, or Hosting. Earlier categories are offered as suggestions.
- **An amount and currency.** The default currency is INR. Amounts must be above zero.
- **A supplier.** Pick one from the list, or type a new name and it is added to the supplier list. A name that already
  exists is reused, not duplicated. Suppliers can also be added in advance.
- **A date and a note.** The note is a text area with speech-to-text, and it is encrypted at rest.

The section shows the total in each currency, the totals by category, and every cost with a remove button.
Removing a cost is recorded in the audit trail.

## Client portal

Clients sign in and see only their own projects: each stage in plain language, and their decision on the stages that
need acceptance (they type the name of the person signing). They can raise an issue by typing or speaking, and follow
its steps. They can also send feedback and confirm when a piece of work is resolved to their satisfaction.

## Reports

Each report is shown only to people whose role allows it:

- **Management summary:** attendance, presentation rate, hours, bugs raised, fixed and open, mean time to fix,
  features fully fixed, blockers, escalations, and projects past their deadline.
- **Stages:** each stage's status and questionnaire answers, across projects.
- **Clients:** the client map with all metrics. This needs the separate **Client metrics** permission, which only
  the Administrator has by default. Management reports alone do not show it.
- **Staff performance, bugs, feature progress, velocity:** for the team.
- **Exports:** daily logs and attendance as CSV, for people with the export permission.

## Menu

The header shows the main areas, and three submenus so it stays on one line:

- **Work**: Epics, stories and bugs; Sprints; Search items.
- **Team**: Team day; Morning report; Insights.
- **Admin**: Products; Client access; Checklists; Users; Roles; Audit trail.

Only the pages a person's role allows are shown.

## Epics, stories, subtasks and announcements

Work is kept in four levels:

- **Epic**: the bigger picture of one module. It holds stories.
- **Story**: what gets built. A story sits under an epic (optional) and holds subtasks, tasks and bugs.
- **Subtask**: a piece of a story or a task. It must belong to one.
- **Bug** and **Enhancement**: attach to a story, as before.
- **Announcement**: news for the team or the client. It stands alone and has no build work.

The Work page has a tab for each. Stories show their epic, and their subtask and bug counts. Each project page has an
**Epics, stories and subtasks** tree.

Items can be brought in from a file. Download the **Excel** template (with drop-down lists) or the **CSV** template
(plain text, with a header row only), fill in one row per item, and import it. If any row has a problem, nothing is
saved and every problem is listed. Business case is required for stories, enhancements and announcements.

## AI models (Admin)

The **AI models** page (Admin, needs `ai.manage`) chooses the one language model the whole app uses. The choices are:

- **Ollama (on this machine)**: stays on this network.
- **OpenAI GPT**, **Anthropic Claude**, **Google Gemini**, **OpenRouter** (one key for many models): cloud services; they need a key.
- **IFM (OpenAI-compatible endpoint)**: enter its address. It is treated as cloud unless the address is on this network.

For each choice you set the model name and the address. Keys are encrypted before they are stored and are never shown again; the page shows only the last four characters and the date set. A key is replaced or removed from the same page, and a key older than 90 days is flagged for rotation. **Cloud use is off by default.** While it is off, a cloud model is never called and the writing assistant keeps the original text. Turning it on is a deliberate choice, recorded in the audit trail. Ollama models named "...-cloud" count as cloud even on this machine.

"Test the active model" sends one fixed word, not client text, and reports whether the model replied. Save before testing.

## AI drafts

Two drafts can be written by the local model (the same Ollama server as Polish text):

- **Business case** for a work item, from its details, its related items and the other stories in the project. Use
  the draft only after you have edited it; nothing is saved until you accept it.
- **Test cases** for testers: up to 12 cases, each with steps and the expected result. Tick the ones to keep; each is
  saved as a test case on the project, linked to the item.

Drafts are checked by a person before use. If Ollama is not running, the page says so and nothing is changed.

## Project set-up: business case, stack and architecture

The **Project document** on each project holds:

- **Business case**: why the project is done and what the client needs.
- **Tech stack**: what the project must be built with, and who set it.
- **Architecture**: for .NET Core code and databases.
- **Workflow and data-flow diagram (DFD)**: the steps the work goes through and where data enters, moves and is stored.
- Requirements, approach and milestones, as before.

The business case, stack and architecture are encrypted at rest.

## Forecast from real effort

Each project page has a **Forecast from real effort** block. It takes the typical working days each type of work
has taken (from the first "started" step to the first "finished" step, over the last year, across all projects),
applies that to the open work, and shares it across the project's developers and leads. It gives a forecast finish
date, and says whether that is on track or at risk against the deadline. It is worked out again each time the page
opens, so it moves as work is finished, added or delayed. A type with no finished history yet is given 3 working
days.

## Checklists

The **Checklists** page (Admin) holds the questions people answer at each stage. The master can be added to at any time.

- **Project set-up**: business case, requirements, tech stack, .NET architecture, data-flow diagram.
- **Development and security**: secure coding, no hard-coded secrets, personal data encrypted.
- **Before going to the customer**: training, written user acceptance, manuals, audit log, rollback.
- **Morning brief and daily control** (answered per day): blockers, overdue items, today's assignments, release checks.

Each question is answered Yes, No or N/A with notes, per project or per day. "No" is flagged for follow-up. A question
can be reworded, moved to another area, or switched off. Questions are never deleted, so past answers stay readable.

The checklist is kept in a document store: each question and each answer is a JSON document in a `documents` table in
the same PostgreSQL database (`jsonb`). This keeps one database to run and back up, and lets the questions change
without a code change.

## Polish text

Every multi-line text box has a **Polish text** button. It rewrites the text clearly in the language of travel
technology, travel agents and corporate travel: PNRs, GDS and NDC, reissues, policy compliance and so on. It keeps the
facts, and keeps codes, names and numbers exactly as written. Nothing is saved until you press Save, and **Undo** puts
your words back. Always read the result: a model can still misjudge a term.

It uses [Ollama](https://ollama.com) on this machine, set by `DT_OLLAMA_URL` and `DT_OLLAMA_MODEL` in `.env`. The default
model is `gemma4:latest`. Install Ollama and run `ollama pull gemma4` to enable it. The first polish after a while waits
up to a minute for the model to load. Cloud models are refused. If Ollama is not running, the button
does basic spelling and punctuation tidying in the browser instead.

## Voice to text

Every text box has a **Speak** button. It uses the browser's built-in speech recognition, which works in **Chrome** and
**Edge**. Chrome sends the audio to Google's speech service, so do not use voice for confidential content if your
policy forbids that.

## How attendance works

- Logging in opens an attendance session. Logging out closes it.
- A person is **Present** on a day when they log in, and **Late** if their first login is after `DT_LATE_AFTER`.
- Minutes are the total of all sessions that day.
- A session left open overnight is closed automatically at 23:59 of its own day and marked as automatic.
- Clients do not check in.

## Encrypted links

Every record ID in a link or a response is an opaque token, not the record's real identifier. A token is the
record's ID encrypted with a key derived from `DT_DATA_KEY`. Links cannot be guessed or enumerated, and an ID in the
address bar reveals nothing about the record. Requests that use a raw GUID are refused. See
[docs/SECURITY.md](docs/SECURITY.md).

## Migrations

Schema changes are EF Core migrations. To add one:

```powershell
dotnet ef migrations add <Name> --project src/DailyTracker.Api --output-dir Data/Migrations
```

The app applies pending migrations at startup.

See [docs/SECURITY.md](docs/SECURITY.md) for the security controls, what has been tested, and what still needs a
third-party VAPT before go-live.

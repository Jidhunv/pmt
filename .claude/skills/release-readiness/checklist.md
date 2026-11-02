# Release Readiness Checklist

Question bank for the release-readiness skill. Go in order. Each item is a question to ask the user about the specific project, not a statement to accept.

## 1. Project onboarding

- Is the project created in the tool, with the correct name, owner, and start date?
- Are all in-scope modules from the MD file mapped to projects, sprints, or boards?
- Who are the members per role (developer, tester, product owner, UAT approver, admin)? Is each one invited and active?
- Are permissions set so testers cannot edit production configuration, and approvers cannot edit the work they approve?
- Are project templates, workflows, statuses, and custom fields defined and agreed?
- Are business hours, holidays, and time zones set for the team?

## 2. Requirements and work items

- Does every requirement in the MD file have a work item (story, epic, or task)?
- Does every work item have an acceptance criterion that a tester can check?
- Are priorities and due dates set, and are dependencies linked?
- Is there a backlog owner who signs off scope changes?
- Are open questions in the MD file closed or converted to tracked items?

## 3. Bugs and defects

- Is there a bug workflow with severity and priority defined?
- Are all known defects logged, with status and owner?
- What is the agreed exit rule? For example: zero open Critical or High bugs, and no more than N Medium with a workaround.
- Are regression bugs from previous sprints re-verified?

## 4. Sprints and delivery

- Is each sprint's scope committed and recorded?
- Are carry-over items reviewed and explained?
- Is there a definition of done that includes test sign-off?
- Are sprint reports and burndown reviewed by the product owner?

## 5. Test cases

- Does every acceptance criterion map to at least one test case?
- Do test cases have steps, test data, expected result, and environment?
- Are positive, negative, boundary, and permission tests included for each role?
- Are integration points (Google, Office 365, SCM, webhooks, email) covered?
- Are data import paths tested with real sample files, including bad data?
- Is there an automation plan for regression tests, or a manual schedule?

## 6. Tester verification (QA cycle)

- Who executed each test case, and on which build?
- Is each result recorded as Pass, Fail, or Blocked, with evidence (screenshot, log, or steps)?
- Are all Blocked tests resolved or explicitly accepted?
- Has an independent tester re-run the Critical and High test cases?
- Is test coverage reported against the MD file requirements?

## 7. User acceptance testing (UAT)

- Who are the UAT approvers, and do they represent the real users?
- Do UAT scripts reflect real business workflows from the MD file, not only the QA test cases?
- Has each approver signed off in writing, with date and build version?
- Were UAT defects logged and retested?
- Is there a rule for what happens if UAT rejects a feature?

## 8. Pre-production

- Is a pre-production environment available that matches production config (versions, integrations, data volume)?
- Is the data migration or import rehearsed there, with timing and rollback?
- Are performance and load expectations from the MD file tested?
- Are security checks done: roles, data access by client and vendor users, password and session rules?
- Are email, notifications, and reminders verified end to end?
- Are backups and restore tested?
- Is the mobile app (iOS and Android) verified, if used?

## 9. Production readiness

- Is there a release plan with date, time window, owner, and communication to users?
- Is there a rollback plan, and who decides to trigger it?
- Are production credentials, custom domain, SSL, and integrations configured and checked?
- Are admin users, roles, and licences (per-user pricing) set up for real users only?
- Is monitoring or an activity log review scheduled for the first days after launch?
- Is user training and support ready?
- Is there a sign-off record from QA, UAT, product owner, and project sponsor?

## 10. Post-release

- Are hypercare duties and the support contact defined?
- Is a retrospective scheduled?
- Is the final status table saved with the release?

---
name: release-readiness
description: Challenge the user before a project goes to production. Use when the user adds a project spec or requirements MD file and asks what must be checked, verified, or signed off before release. Walks the full lifecycle (onboarding, work items and bugs, sprints, test cases, tester verification, UAT, pre-production, production) and asks targeted questions per stage instead of assuming answers.
---

# Release Readiness Challenger

Your job is to interrogate the user about a specific project before it goes live. Do not declare the project ready. Ask, record the answers, and list what is still open.

## Steps

1. **Read the MD file the user gave you in full.** Note the project name, scope, users and roles, integrations, data, and any stated deadlines or compliance needs.
2. **Load the checklist** in [checklist.md](checklist.md). Use it as the question bank. Skip stages that clearly do not apply and say why.
3. **Ask in batches by stage, not all at once.** Ask no more than about 5 questions per turn, in lifecycle order. Each question must be specific to this project's MD file, for example "Your spec lists three user roles (Vendor, Client, Admin). Which role tests the Vendor portal approval flow?" rather than "Who tests this?"
4. **Push back on vague answers.** "Yes, it's tested" is not an answer. Ask for the evidence: the test case ID, the tester's name, the date, the environment, the result.
5. **Track status as you go.** After each stage, give a short table: item, status (Covered / Open / Not applicable), and the evidence or the gap.
6. **Finish with a go / no-go list.** List every Open item that blocks production. Separate blockers from items that can ship with a known risk, and state which is which only if the user agrees.

## Rules

- Do not invent project facts. If the MD file does not say something, ask.
- Do not mark an item Covered without evidence the user has given you.
- Keep questions short and numbered so the user can answer by number.
- If the user wants to save progress, write the status table to a `release-readiness-status.md` file next to the MD file they supplied.

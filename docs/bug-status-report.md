# Bug status report: "All bugs - Project Management Tracker"

Status key:
- **Fixed (in code)**: the fix is in the code and the reason is given. A browser check is still needed to see it on screen, unless noted.
- **Partly fixed**: some of the bug is fixed, and the rest is listed.
- **Open**: the code was checked and the problem is still there.
- **Not verified**: needs a browser check, or data that is not available to me.
- **Not yet checked**: no code check or browser check has been done for this item.

No browser checks have been done. The admin password was not used, so screens behind the login have not been seen.

## Summary

Counts cover the bug rows only (52 items). The UI/UX rows (111 items) are not counted as fixed yet, because none has been checked as a whole. Some UI/UX items were touched in passing, such as the project search and the list and card views, but they were not checked against their rows.

| Status | Bugs | Items |
|---|---|---|
| Fixed (in code) | 10 | MD-B01, DB-B01, DB-B03, TK-B01, TK-B02, WK-B01, CL-F01, CL-F03, CL-F04, PR-B02 |
| Partly fixed | 2 | TK-B03, PR-B01 |
| Open | 1 | CL-F05 |
| Not verified (needs browser or data) | 3 | DB-B02, CL-F02, TM-B01 |
| Not yet checked | 36 | the rest of the bug rows |
| **Total bugs** | **52** | |

## Fixed (in code)

| ID | Priority | Bug | What was done |
|---|---|---|---|
| MD-B01 | High | Logs saved after the day is presented | The server refuses log changes on a presented day, for everyone (`DayEndpoints`). The page disables the form. |
| DB-B01 | High | Overdue total does not match | Both places use the same overdue figure (`everyone.overdue`). A test checks it. |
| DB-B03 | High | Project stage counts look wrong | Counts every visible project against every stage. A test checks the total. |
| TK-B01 | High | Task saved with a due date before its start | The server refuses a to-date before the from-date (`DateProblem`). |
| TK-B02 | High | Task saved with no project | The server refuses a task with no project. |
| WK-B01 | High | Operations and controls report crashes | The page checks the form exists before it attaches the handler. |
| CL-F01 | High | Link a project saves nothing when the end date is before the start date | The link dialog now checks the dates before it sends the request, and shows the server's message inside the dialog. The dialog no longer depends on a toast, which sat behind it. *Browser check needed.* |
| CL-F03 | High | Client phone and website are not validated | The server checks the phone (7 to 15 digits, optional leading +) and the website (must start with http:// or https://, with a domain). Applies to create and update. |
| CL-F04 | Medium | Contact phone is not validated | The same phone check applies to contacts. |
| PR-B02 | High | Deadline in the past accepted without a warning | The deadline field shows a warning as soon as a past date is entered. The project can still be saved, because some projects are legitimately late when added. *Browser check needed.* |

## Partly fixed

| ID | Priority | Bug | Fixed | Still open |
|---|---|---|---|---|
| TK-B03 | High | No status control; Done cannot be reached | The item page has next-step buttons for each stage: Start work (To do), Send to sandbox, Start testing, Test passed or Test failed, and Client accepted (Delivered to Accepted). A To do item gets a Start work button, which was missing before. | The status pill in the task list still does nothing when clicked (TK-U02). |
| PR-B01 | High | Project saves with no product | The create form marks the API integration as required, and the label says so. | The server still accepts a project with no product. Many tests create projects without one, so making the server require it needs those tests updated first. |

## Open

| ID | Priority | Bug | What the code shows |
|---|---|---|---|
| CL-F05 | Medium | Unlink project uses a browser confirm box | Still a native `confirm()`. The page has 15 native confirm calls in total, and the bugs ask for in-page confirmations. |

## Not verified (needs a browser or data)

| ID | Priority | Bug | Why it is not verified |
|---|---|---|---|
| DB-B02 | High | Pending totals do not add up | The totals depend on the live data for the team, which I cannot see without the login. |
| CL-F02 | High | Opening the Clients page by its address shows the last project | I could not reproduce it from the code. It depends on how the browser loads the page, so it needs a browser check. |
| TM-B01 | High | Signed-in Administrator is shown as Absent on Team day | The database has an open attendance session for the administrator today (12 Dec 2026), which Team day counts as present. No attendance row exists for 7 Dec 2026, although the audit trail records a login that day. The cause is not found; it needs a live check on Team day. |

## Not yet checked

The remaining 36 bug rows have not been checked. They are: MD-B02 to MD-B06, DB-B04 to DB-B08, TK-B04 to TK-B07, PR-B03 to PR-B06, PD-B01 to PD-B06, CL-F06, PT-B01, PT-B02, WK-B02 to WK-B05, RP-B01 to RP-B05.

Three of these look likely to be open from the code search, and are not counted as open until checked:
- MD-B03: the blank-description message still says "Write what you did".
- MD-B02: no field-level message for a work log with no linked item was found.
- WK-B02: no handling of the `show` address parameter was found on the Work page.

## What is still needed

1. Check the remaining 36 bug rows in the code, and mark each one Fixed, Open or Not verified.
2. Browser checks for the screen items (the fixes marked "browser check needed", plus the items not verified above), once a login is available.
3. The remaining High item: PR-B01's server-side check, which needs the tests that create projects without a product updated first.
4. The UI/UX rows, which have not been checked individually.

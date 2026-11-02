# Security

This document lists what the application does about security, what has been verified, and what still needs independent
testing. It is not a penetration test report. A VAPT (vulnerability assessment and penetration test) by a qualified
third party is still required before production.

## Controls in place

| Area | Control | Where |
|---|---|---|
| Secrets | Every secret comes from `.env` or the process environment. Nothing secret is in source, `appsettings` or git. `.env` is in `.gitignore`. Missing secrets stop startup and name the variable, never its value. | `Config/AppSettings.cs`, `.gitignore` |
| Encrypted links | Every record ID in a URL or response is an opaque token: the GUID encrypted as one AES-256 block with a key derived from `DT_DATA_KEY`. The middleware decrypts tokens in URLs before routing and refuses raw GUIDs. The JSON converter encrypts IDs on the way out. | `Security/SecureIds.cs` |
| Encryption at rest | Free text (item titles and descriptions, log text, stage answers, follow-ups, contact summaries, escalation reasons, sprint goals, retrospectives) is encrypted with AES-256-GCM before it is written. The tag detects tampering. | `Security/FieldCipher.cs`, `Data/AppDbContext.cs` |
| Passwords | ASP.NET Core `PasswordHasher` (PBKDF2-HMAC-SHA512, per-user salt, versioned). Minimum 12 characters, maximum 128, cannot equal the username. | `Security/Auth.cs` |
| Brute force | Per-IP rate limit on login (`DT_LOGIN_RATE_PER_MIN`, default 10 per minute). Account lockout for 15 minutes after 5 failures. | `Program.cs`, `Endpoints/AuthEndpoints.cs` |
| User enumeration | Unknown user, wrong password, locked and inactive accounts all return the same 401 message. Failed lookups are slowed down. | `Endpoints/AuthEndpoints.cs` |
| Sessions | JWT (HS256), 8-hour lifetime, issuer and audience checked, algorithm pinned. The account is checked on every request, so deactivation takes effect at once. | `Security/Auth.cs`, `Endpoints/Common.cs` |
| Authorisation | One access check on every endpoint, by named permission. Roles are permission sets; admins always pass. Clients see only projects they were linked to. Members cannot backdate, cannot change a presented day, and cannot present other people. Nobody can demote or deactivate themselves. | `Endpoints/Common.cs`, `Config/DefaultRoles.cs`, `Endpoints/*.cs` |
| Input validation | Length limits on every free-text field, enumerations checked against allow-lists, date format checked, malformed bodies answered with 400 and no internal detail. | `Endpoints/*.cs`, `Program.cs` |
| CSV export | Permission-gated. Cells starting with `=`, `+`, `-`, `@` or a tab are prefixed to block spreadsheet formula injection. | `Endpoints/ReportEndpoints.cs` |
| XSS | All values rendered by the front end are escaped. Content-Security-Policy allows scripts and styles from the same origin only, and blocks framing. | `wwwroot/app.js`, `Program.cs` |
| Headers | `X-Content-Type-Options`, `X-Frame-Options`, `Referrer-Policy`, `Permissions-Policy`, `Cross-Origin-Opener-Policy`, `Cache-Control: no-store`, HSTS in production, HTTPS redirect. | `Program.cs` |
| Errors | Unhandled errors return a generic message, and the detail is written to the server log only. Malformed requests return 400. | `Program.cs` |
| Database | Dedicated least-privilege role that owns only its own database. Queries are parameterised through EF Core. | `.env`, migrations |
| Audit | Logins (success, failure, blocked), logouts, every item, step, log and assignment change, presentation marks, exports, user, role, project, stage, contact and escalation changes, with actor, time and IP. | `Data/Entities.cs`, `Endpoints/*.cs` |
| Dependencies | `dotnet list package --vulnerable --include-transitive` reports no known vulnerable packages at the time of writing. Run it again before each release. | project files |

## About the encrypted links

- Tokens are deterministic: the same record always has the same token, so bookmarks work.
- A token is a single AES-256 block (ECB mode). That is safe here because every value is a unique random GUID and each
  token is one block. It is not a general-purpose encryption scheme and must not be used for anything longer.
- The key is derived from `DT_DATA_KEY` with HMAC-SHA256, using a fixed label, so the ID scheme never shares a key with
  field encryption.
- Changing `DT_DATA_KEY` changes every token, so every bookmark breaks. This is the same restriction as for encrypted
  fields.

## Verified by automated tests

`dotnet test DailyTracker.slnx` runs 49 tests against a real PostgreSQL database:

- Encryption round-trip, random nonces, tampering rejected, wrong key rejected.
- Encrypted ID tokens: round-trip, stable for one key, different under another key, raw GUIDs refused.
- Responses never carry raw GUIDs.
- Password policy rules.
- Attendance rules (late, multiple sessions, absent, open session).
- Bug and feature calculations.
- Stage completion rules (missing answers, acceptance, critical bugs, agreed timing details).
- Timeline steps last until the next step.
- Anonymous access refused on data and admin endpoints.
- Security headers present.
- Generic login error (no user enumeration).
- Account lockout after five failures.
- Login rate limit returns 429.
- Members and custom roles refused what their permissions do not allow.
- Members cannot backdate or log after presentation.
- Members cannot present other people.
- Log text is stored encrypted in the database.
- Oversized and invalid input rejected.
- Polish text: needs a login, 30 requests a minute per address, up to 5000 characters. Text goes only to the Ollama server in `DT_OLLAMA_URL`, is not stored or logged, and is treated as data in the prompt. Model names containing "cloud" are refused. Keep `DT_OLLAMA_URL` on this machine or the private network.
- Excel import: needs `work.edit`, takes up to 5 MB, 1000 rows and 100 MB unpacked, reads cached cell values and never runs formulas, and saves nothing if any row fails. Templates carry names, never record IDs.
- Morning report and Insights scoped to the reporting line; a person outside it returns 404.
- Deactivated users refused immediately.
- Admin cannot demote their own account.
- A task can have several assignees, and its timeline is kept.
- Client metrics are refused to a role that has management reports but not `customers.metrics`, and allowed to one that has it.
- **Tenant isolation** (`TenantIsolationTests`): two clients, each with its own portal login. The first login is tried against about 40 routes with the second client's identifiers (projects, issues, stages, items, documents, costs, contacts, clients, staff reports, audit, users, raw identifiers). Every route must refuse it, and the first login must still see its own issue. The test also refuses attaching the second login to the first client.

**What the isolation test is and is not.** It is an automated broken-access-control test run against the application, which is one part of a VAPT. It is not a penetration test. It does not check the network, the host, TLS, the browser, or attacks the test author did not think of. It has to be repeated when new routes are added.

## Known limits and recommendations

- **TLS:** The app enforces HTTPS redirection and HSTS, but certificate setup depends on the host. Use a trusted certificate in production.
- **Database TLS:** `DT_DB_SSLMODE` defaults to `Prefer`. Set it to `Require` (or `VerifyFull`) in production.
- **Session token storage:** the token is kept in `sessionStorage`, so it is cleared when the tab closes but is readable by script. The CSP and output escaping reduce this risk. An HttpOnly cookie design would remove it, at the cost of adding CSRF protection.
- **Key management:** there is no key rotation yet. Rotating `DT_DATA_KEY` requires re-encrypting the stored fields and re-issuing every link, which is not automated. Keep a secure backup of `.env`, because losing the key makes encrypted content and existing links unusable.
- **Encrypted fields are not searchable** in the database. Search on titles and descriptions must be done in the application.
- **Audit trail** is append-only through the application, but a database administrator can still change it. Forward it to a write-once store if you need tamper evidence.
- **Browser voice input** sends audio to the browser vendor's speech service (Google in Chrome, Microsoft in Edge), so it is outside this application's encryption.
- **Password change and tokens:** tokens already issued are not revoked when a password changes. They expire within 8 hours, and deactivation takes effect at once.
- **Client metrics** (contact, issue and escalation figures per client) need the separate `customers.metrics` permission. Only the Administrator has it by default. Granting it is an explicit choice on the Roles page.

## Before production: VAPT checklist

These tests are not done by this project. A qualified tester should cover at least:

1. Authentication: brute force, lockout bypass, session fixation, token forgery (algorithm confusion, weak keys), token reuse after logout and after password change.
2. Authorisation: horizontal and vertical privilege escalation on every endpoint, IDOR on items, logs, days, projects, stages, contacts and escalations, and clients reaching other clients' projects through the portal.
3. Encrypted links: whether tokens can be enumerated, whether a token from one key or environment works in another, and whether any response leaks a raw identifier, including Location headers and error messages.
4. Injection: SQL (should be parameterised), CSV formula injection in exports, header injection.
5. Client side: XSS in every rendered field, CSP bypass, clickjacking, open redirect.
6. Transport: TLS configuration, HSTS, certificate chain, cipher suites.
7. Data protection: confirm that encrypted columns cannot be read without the key, check backups, check logs for secrets.
8. Business logic: backdating, double presentation, log tampering after presentation, attendance manipulation through timing, stage completion without the procedure, client acceptance recorded on another client's behalf.
9. Configuration: default credentials, verbose errors, exposed health or debug endpoints, file permissions on `.env`.

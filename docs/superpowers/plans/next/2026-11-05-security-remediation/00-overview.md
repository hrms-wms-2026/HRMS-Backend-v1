# Security remediation, 2026-11-05 audit: overview

**Status:** pending. F-01 is done (`8acf7097`). Nothing else has been started.
**Source audit:** `docs/reports/security/2026-11-05-security-audit/` (findings, test coverage, remediation order).
**Scope:** every open audit finding except F-01. Each part below is self-contained, so one cloud session can take one part.

**Out of scope, by product decision (2026-11-05):** a Google sign-in button for the admin console. The admin console stays email + password + MFA. The `google-callback` endpoint stays hardened by F-01; do not extend it.

## Order of work

| Part | Repo | Findings | Effort | Blocked by |
|---|---|---|---|---|
| [1](part-1-admin-mfa-backend.md) | Backend | F-02 mandatory admin MFA | M | none (D1, D2 decided) |
| [2](part-2-admin-console.md) | Admin console | F-09 Angular, F-10 legal preview, F-02 UI | S + M | F-02 UI ships with Part 1 |
| [3](part-3-session-lifetime.md) | Backend | F-03 admin limits; tenant limits | S; M | Tenant half: D3 |
| [4](part-4-audit-logging.md) | Backend | F-07 privileged-action audit log | M-L | none |
| [5](part-5-tenant-login.md) | Backend | F-05 lockout and proxy check; F-04 tenant MFA policy | M; S-M | F-04: D4 |
| [6](part-6-backend-hardening.md) | Backend | F-08, F-12, F-11, F-13, checklist rich text, F-14 | S each | F-14: D5 |
| [7](part-7-file-safety.md) | Backend | Leave attachment bug, `Content-Disposition`, F-06 scanner | S; S; M-L | Scanner: D6 |
| [8](part-8-authorization-matrix.md) | Backend | F-16 matrix tests, runtime checks N2, N3, N5, N13, N14 | L | Needs Docker |
| [9](part-9-tenant-frontend.md) | Tenant frontend | F-15 CSRF scoping | S | none |

Parts 1 + 2 + the admin half of Part 3 are audit Phase 0: do them before UAT or any customer data. Parts 4-6 and 8-9 are Phase 1 and Phase 2 work. In Part 7, do the leave bug and `Content-Disposition` early; the scanner follows D6.

**Do not run two sessions on the same files at once.** Parts 1 and 3 both touch `AdminDatabaseTicketStore.cs`. Parts 1, 3 and 5 all touch auth code, so run them one after another. Part 2 can run alongside any backend part. Part 9 can run alongside anything.

**Deferred, no part yet:** F-17 tray JWT moving to ES256/RS256 (`TrayTokenService.cs`, `AuthenticationExtensions.cs`). It needs a coordinated tray app release from a separate repo, and it is rated Info.

## Decisions needed from the product owner

Each is a proposal until confirmed. A session must not guess; it stops and reports.

| ID | Question | Proposed answer |
|---|---|---|
| D1 | Admin MFA method: TOTP only, or WebAuthn too? | **Decided 2026-11-05:** TOTP only. Enrollment and verification already exist. |
| D2 | How does an admin recover from a lost authenticator? **Today there is no recovery path.** Once MFA is mandatory, a lost device means a manual database edit. | **Decided 2026-11-05:** another admin with account-management permission can reset it, never their own. Audited, and revokes the target's sessions. |
| D3 | Tenant sessions: keep 30-day sliding with no real cap (documented UX choice), or add an absolute cap and step-up re-auth? | Add a 30-day absolute cap. Step-up for bank-detail reveal, MFA disable and password change. |
| D4 | Tenant `MfaRequired`: **nothing can turn it on today** (see corrections). Build it or remove it? | Remove the field for now; build it when a customer asks. Enforcement needs a settings surface, tenant UI and an enrollment flow. |
| D5 | CI changes in the shared workflow: does the team agree? | Yes, in a separate PR. |
| D6 | Which malware scanner, and are unscanned files blocked or served during rollout? | ClamAV sidecar, fail closed after a backfill. |

## Corrections to the audit

These came from re-reading the code on 2026-11-05. They are static reads, not runtime results. Where a part relies on one, it says so.

1. **New, likely live bug, leave attachments.** `LeaveRequestSubmissionEvaluator.cs:237` requires `FileRecordStatus.Available`, but nothing in `src/` ever sets that status; every file stays `PendingScan`. So a leave request with an attachment should always fail with `FileNotAvailable`. The unit tests mock the check to `true`, which hides it. See Part 7.
2. **New, no MFA recovery path.** Nothing resets `MfaStatus` for an enrolled admin, and `MfaLocked` is never set. See D2.
3. **F-04 is narrower than reported.** The audit says a tenant can set "MFA required" and get a false sense of security. Only the dev seeder assigns `MfaRequired`, and it assigns `false`. No endpoint or UI writes it. See D4.
4. **F-10 is narrower than reported.** The notification template preview already renders in `<iframe sandbox="">`, so it is fine. Only `legal-document-detail` uses `[innerHTML]` with `bypassSecurityTrustHtml`. See Part 2.
5. **F-09 CI gate.** The audit asks for a gate in both frontends, but the tenant frontend has no `.github/workflows`. Only the admin console can take it as written.
6. **Carried open from 2026-10-27, not numbered in the audit.** Checklist template task descriptions skip `RichTextRules` on write. See Part 6.

## Before a cloud session can start

A cloud session only sees what is pushed. On 2026-11-05 these were local only:

- Backend `development` is 39 commits ahead of `origin/development`, including F-01 (`8acf7097`).
- `docs/reports/security/2026-11-05-security-audit/` and this plan folder are not committed.
- Tenant frontend `Development` is 39 commits ahead of `origin/Development`.
- Admin console `development` matches its remote (`a6d3ee9`).

Backend and tenant parts start with an ancestor check for this reason. The audit documents describe open vulnerabilities in detail, so confirm the repositories are private before pushing them.

## Limits of a cloud session

- No access to the local Postgres, and it must not be pointed at any shared or cloud database.
- Docker may not be available. Integration tests use Testcontainers. If they cannot run, report them as NOT RUN.
- `../dev-env/scripts` does not exist, so the `verify.ps1` commands in `CLAUDE.md` will not work. Use the raw commands in each part.
- It cannot deploy or inspect staging or production. Deployment items in each part are for a person to do.

## Prompt to start a session

> Read `docs/superpowers/plans/next/2026-11-05-security-remediation/part-N-<name>.md` and `CLAUDE.md`, then carry out that part on its own branch using TDD. Run the precondition check first. Stop and report if the code disagrees with the plan or if a listed decision is still open. Do not merge, deploy or apply migrations. End with what changed, the exact test results and anything not run.

For Parts 2 and 9, the plan file lives in the backend repo, so paste the part's contents into the prompt.

## When a part finishes

Update this table's part in `docs/superpowers/plans/SUMMARY.md` and `next/SUMMARY.md`. When all parts finish, move this folder to `finished/<date>/`. A finding counts as fixed only with a passing test that exercises it, never because a scan was quiet.

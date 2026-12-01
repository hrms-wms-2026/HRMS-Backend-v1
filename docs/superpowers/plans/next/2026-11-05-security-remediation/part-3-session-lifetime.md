# Part 3: session lifetime (F-03)

**Repo:** `HRMS-Backend-v1`. **Severity:** Medium.
**Task A (admin):** do now, effort S, branch `fix/sec-f03-admin-session-limits`.
**Task B (tenant):** effort M, separate branch. **Blocked until D3 is decided:** it reverses a documented UX choice. Stop after Task A if D3 is open.

## Precondition

```bash
git merge-base --is-ancestor 8acf7097 HEAD && echo ok
```

If this fails, stop and report. Do not run alongside Part 1, which also edits `AdminDatabaseTicketStore.cs`.

## Ground rules

- Read `CLAUDE.md`. TDD: write the failing test first and watch it fail for the right reason.
- Never use a shared or cloud database. Do not apply migrations. Do not deploy.
- Never weaken or skip tests, analyzers or architecture tests.
- Work on your own branch and do not merge it. Stop and report if the code disagrees with this plan.

## Why

`SessionPolicy.cs`: `SlidingWindow` = 30 days, `AbsoluteLifetime` = 3650 days, shared by tenant and admin. A stolen or left-open admin session, which can read every tenant, stays valid as long as it is used once a month.

## Task A: admin limits

**Targets:** 30-minute idle timeout, 12-hour absolute cap, from the audit. Name them in a new `AdminSessionPolicy` next to `SessionPolicy`.

**Every place admin code uses `SessionPolicy` today:**

| File | Use |
|---|---|
| `Api/Extensions/AuthenticationExtensions.cs:82` | `AdminScheme` `ExpireTimeSpan` (line 36 is tenant, leave it) |
| `Infrastructure/Identity/Sessions/AdminDatabaseTicketStore.cs:68,100,104,126` | store, renew, retrieve |
| `AdminLoginCommandHandler.cs` | `ExpiresAt` on login |
| `AdminGoogleLoginCommandHandler.cs` | `ExpiresAt` on login |
| `VerifyAdminMfaCommandHandler.cs` | `ExpiresAt` after MFA |
| `GetAdminSessionContextQueryHandler.cs` | `ExpiresAt` in `/me` |

### Gotcha: changing the constants is not enough

`AdminDatabaseTicketStore.RetrieveAsync` builds the ticket with `IssuedUtc = session.CreatedAt` and `ExpiresUtc = session.ExpiresAt`. As I read ASP.NET Core's `CookieAuthenticationHandler`, a sliding refresh computes the new expiry as `now + (ExpiresUtc - IssuedUtc)`. `RenewAsync` then stores `ticket.Properties.ExpiresUtc`.

Because `IssuedUtc` stays at session creation, that span grows with each renewal. A session could end up idling well past 30 minutes, up to the absolute cap. Refresh also triggers when elapsed exceeds remaining, measured from `CreatedAt`, so it would fire on nearly every request once a session is more than 15 minutes old.

Prove or disprove this with a test first. If it holds, the likely fix:
- `RenewAsync`: compute `newExpiry = now + AdminSessionPolicy.IdleTimeout`, ignoring the ticket's value, then clamp to `CreatedAt + AbsoluteLifetime`.
- `RetrieveAsync`: set `IssuedUtc` from `session.LastActivityAt`, so the span equals the idle window. Keep `CreatedAt` for the absolute check. Check nothing else reads `IssuedUtc` as the session start.

### Tests to write first

Extend `tests/ONEVO.Tests.Unit/Features/Auth/AdminDatabaseTicketStoreTests.cs`, using a controllable clock:
- A session idle past the idle timeout is rejected.
- A session at `CreatedAt + 12h` is rejected even if recently active.
- Renewal at minute 20 sets `ExpiresAt` to exactly `now + 30 min`, not more.
- Repeated renewals never extend past `CreatedAt + 12h`, and the expiry does not grow.
- A login handler returns `ExpiresAt` of `now + 30 min`.

### Check in the admin console (read only; report, do not change)

- `core/services/error-handler.service.ts:22` handles 401. Confirm an expired session lands on login rather than a broken screen.
- A background poll would keep a session alive forever. A search on 2026-11-05 found no `setInterval` and only a retry `timer` in `error.interceptor.ts`. Re-check.

## Task B: tenant limits (only after D3)

Proposed: absolute cap of 30 days, configurable per tenant, and step-up re-authentication for bank-detail reveal, MFA disable and password change.

- `TenantDatabaseTicketStore.cs:103,153,157,207` has the same pattern as admin, using `session.StartedAt`. Check it for the same renewal gotcha first. `LoginSessionMaterialFactory.cs:60` sets the login expiry.
- Update the `SessionPolicy` doc comment, which records the old decision ("matching Jira/ClickUp"), and record the new decision under `docs/`.
- Per-tenant configuration via `TenantAuthPolicy` needs a migration. Create it but do not apply it. A stale checkout can corrupt `ApplicationDbContextModelSnapshot.cs`, so review the snapshot diff.
- Step-up design needs a short written proposal before coding: what proves recent auth, and how the frontend prompts. Stop and ask if unclear.

## Verify

Baseline at `8acf7097`: architecture 755/755, unit 7665/7665. Run long jobs in the background.

```bash
dotnet build src/ONEVO.Api/ONEVO.Api.csproj -c Release
```

```bash
dotnet test tests/ONEVO.Tests.Architecture/ONEVO.Tests.Architecture.csproj -c Release
```

```bash
dotnet test tests/ONEVO.Tests.Unit/ONEVO.Tests.Unit.csproj -c Release
```

Integration suite (needs Docker, run alone; otherwise report NOT RUN):

```bash
dotnet test tests/ONEVO.Tests.Integration/ONEVO.Tests.Integration.csproj -c Release
```

## Done when

- Task A: ticket-store tests prove idle and absolute expiry, and that renewal does not extend the window. Tenant behaviour is unchanged.
- Task B: tests pass and the decision is recorded.

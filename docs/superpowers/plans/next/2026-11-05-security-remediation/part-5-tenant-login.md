# Part 5: tenant login hardening (F-05, F-04)

**Repo:** `HRMS-Backend-v1`. **Severity:** Medium. **One branch per task.**
- **Task A:** F-05 persistent lockout, effort M, branch `fix/sec-f05-tenant-login-lockout`.
- **Task B:** F-05 proxy startup check, effort S, branch `fix/sec-f05-forwarded-headers-check`.
- **Task C:** F-04, effort S-M. **Blocked until D4 is decided.**

## Precondition

```bash
git merge-base --is-ancestor 8acf7097 HEAD && echo ok
```

If this fails, stop and report.

## Ground rules

- Read `CLAUDE.md`. TDD: write the failing test first and watch it fail for the right reason.
- Never use a shared or cloud database. **Create migrations; do not apply them to a shared database.** Do not deploy.
- Never weaken or skip tests, analyzers or architecture tests. Tenant isolation is the top security property.
- Work on your own branch and do not merge it. Stop and report if the code disagrees with this plan.

## Task A: persistent lockout

**Why:** tenant `User` has no failed-attempt fields. Protection is `AuthRateLimitingMiddleware`, using `IMemoryCache` buckets (5 per email and 20 per IP, per 5 minutes). They reset on restart and are not shared between instances, so slow password spraying is effectively unlimited. Platform admins already lock after 5 failures for 15 minutes (`AdminLoginCommandHandler.cs`).

**Current flow:** `BaseLoginCommandHandler` gets candidates with `_candidates.GetCandidatesAsync(normalizedEmail)` (a `SECURITY DEFINER` lookup, since the base host runs in `system` mode where RLS shows no tenant rows). `_verifier.VerifyAsync` does fixed BCrypt work to prevent timing enumeration. One email can match users in several tenants.

**Recommended design, which differs from the audit:** the audit suggests fields on `User`. That fits poorly here, for two reasons:
- The check runs before a tenant is known, in `system` mode, so RLS blocks reads and writes on `User` rows.
- One email maps to many users across tenants, and a lock on matched rows would behave differently for known and unknown emails, which leaks account existence.

Instead, add a table keyed by a hash of the normalized email, for example `auth_login_throttles` (`email_hash`, `failed_count`, `window_started_at`, `locked_until`). It is **not** tenant-owned and holds no plaintext email. Known and unknown emails behave the same.

If you find a reason this does not work, stop and report rather than falling back quietly.

**Behaviour:**
- Check the lock before verifying, in `BaseLoginCommandHandler`. A locked email returns the **same generic 401** as a wrong password, and should still do the fixed verification work so timing does not reveal the lock.
- Failure increments. At threshold 5, lock for 15 minutes, matching admin. Consider growing the lock on repeat lockouts, with a cap.
- Success clears the row. A completed password reset also clears it, so a locked-out person has a way back.
- Attackers can use this to lock out a known victim. That is why the lock is temporary and password reset keeps working. State the trade-off in the PR.
- Increment must be atomic under concurrency (`UPDATE ... SET failed_count = failed_count + 1` or equivalent).

**Check:** that the runtime role can write this table in `system` mode, and whether the architecture tests need the table declared as non-tenant. Other password checks are worth a look: `SelectWorkspace`, `ForcePasswordChange`. `ChangePassword` runs under an authenticated session.

**Tests first:**
- Unit: 5 failures lock, and the 6th attempt fails even with the correct password.
- Unit: the lock survives a new handler instance, because it lives in the repository.
- Unit: the locked response is identical to a wrong-password response.
- Unit: an unknown email is counted the same way.
- Unit: success clears; lock expiry allows login again.
- Integration, if Docker is available: `system` mode reads and writes the table as the runtime role.

**Not in this task:** moving rate limiters to a shared store (Redis). The limiter and `MemoryPlatformMfaChallengeStore` are documented as single-instance only. List in the PR that both must change before running more than one API instance.

## Task B: forwarded headers startup check

**Why:** `ForwardedHeadersExtensions.cs` honours `X-Forwarded-*` only from loopback plus `ForwardedHeaders:KnownProxies/KnownNetworks`, and both are empty in `appsettings.json`. Behind an unconfigured load balancer, every client shares the proxy's IP, so the 20-per-IP login limit applies to the whole platform.

**Do:** a static validator beside `ConfigurationStartupValidator.ValidateTrayJwtSecret`, called from `Program.cs:16-22`. Add a config flag such as `ForwardedHeaders:BehindProxy`. Outside local environments, when it is true and both lists are empty, throw at startup. The flag exists because the app cannot detect a proxy by itself.

**Tests first:** Production + flag true + empty lists throws. Lists set, or flag false, or Development, does not throw.

**Deployment (for a person):** set the flag and the real proxy list in staging and production. Confirm in logs that `RemoteIpAddress` shows client IPs.

## Task C: F-04 tenant MFA policy (only after D4)

**Fact check:** `TenantAuthPolicy.MfaRequired` has no reader, and the only code that assigns it is `DevSmokeTestTenantSeeder`, which sets `false`. No endpoint or UI writes it. So no tenant can turn this on today. The audit's "false sense of security" only applies if someone edited the database, or was told it works.

**If D4 = remove (proposed):** remove the property, its configuration and any mappings, with a migration dropping the column. Created, not applied. Confirm with a search that nothing reads it, including the tenant and admin frontends.

**If D4 = enforce:** this is larger than the audit's estimate. It needs:
- A way to set it: an admin route, audited under Part 4.
- Enforcement in `LoginContinuationService.ContinueAsync`, near the `_userMfas.GetTotpAsync` check. **Also check entry points that reach `FinishAuthenticatedLoginAsync` without `ContinueAsync`:** post-MFA, post-legal, invite acceptance and forced password change.
- Enrollment before full access. `mfa/enable` needs `TenantPolicy`, so use a restricted session as in Part 1. The tenant frontend's only enrollment code is in `modules/profile`, so it needs a forced-enrollment route too.
- `DisableMfaCommandHandler` must refuse while the policy requires MFA.
- Tests across password, Google and invite flows.

Write that up and confirm scope before building it.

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

- A lock survives restart and cannot be used to tell whether an email exists.
- Startup fails on a bad proxy configuration.
- F-04 resolved per D4, with no field that looks like a control but does nothing. Migrations are listed in the report and not applied.

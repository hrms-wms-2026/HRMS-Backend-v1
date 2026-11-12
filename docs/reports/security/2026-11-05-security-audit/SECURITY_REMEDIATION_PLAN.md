# ONEXSO Security Remediation Plan (2026-11-05)

Fixes are ordered by risk to cross-tenant data, authorization and sensitive employee data. Effort uses S (half a day or less), M (1–3 days) and L (a week or more). No item has been implemented. This plan is for review and prioritisation only.

Repository rules that apply to every fix: TDD, never weaken the architecture tests, migrations are created but never applied to a shared database, and each change gets its own branch.

## Phase 0 — Before UAT or any customer data (this week)

| Order | Finding | Fix | Effort | Owner area | Done when |
|---|---|---|---|---|---|
| 0.1 | **F-01** Admin Google SSO bypasses MFA | Send Google admin login through the `MfaEnrolled` challenge. Reject `email_verified=false`. Stop auto-linking by email. Add a `google-callback` rate-limit rule. | S–M | Backend auth | Unit tests for MFA-required, unverified email and email-only match all pass. An enrolled admin signing in with Google sees the TOTP prompt. |
| 0.2 | **F-02** Admin MFA optional | Mandatory MFA enrollment for every platform user. Issue an enrollment-only session until enrolled. | M | Backend auth + admin FE | No non-enrolled admin can call any `admin/v1` endpoint except MFA enrollment (integration test). |
| 0.3 | **F-09** Admin console Angular advisories | Upgrade admin `@angular/*` to ≥ 21.2.25. Add an `npm audit --omit=dev --audit-level=high` CI step to both frontends. | S | Admin FE | `npm audit --omit=dev` shows 0 high. Smoke/E2E pass. |
| 0.4 | **F-03 (admin part)** | Admin scheme: 30-minute idle timeout and 12-hour absolute cap. | S | Backend auth | Ticket-store unit tests for idle and absolute expiry pass. |

**Why first:** admin sessions run with RLS bypass across every tenant. Until 0.1–0.4 ship, the strongest isolation layer (RLS) can be sidestepped by one weak login.

## Phase 1 — Next sprint

| Order | Finding | Fix | Effort | Done when |
|---|---|---|---|---|
| 1.1 | **F-07** Admin and role audit logging | Append-only `platform_audit_log`. `IAuditedCommand` marker + MediatR behavior (actor, action, target, redacted before/after, IP, user agent, correlation id). Architecture test that every `DevPlatform` and `Auth/Roles` command is audited. Read-only admin console view. | M–L | Architecture test is green. Integration test: a role-permission change writes exactly one row with no secrets in it. |
| 1.2 | **F-04** Tenant MFA policy not enforced | Enforce `TenantAuthPolicy.MfaRequired` in `LoginContinuationService` (enrollment step), for both password and Google login. | S–M | Unit + integration tests for policy-on / no-TOTP users pass. |
| 1.3 | **F-05** Brute-force and limiter durability | Persistent tenant lockout/backoff (fields on `User` + migration). Fail fast when `KnownProxies/KnownNetworks` are unset in Production behind a proxy. Plan a distributed limiter (Redis or `RateLimiter` + shared store) before running more than one instance. | M | Lockout survives restart (test). Startup fails on a bad proxy config (test). |
| 1.4 | **F-08** CORS subdomain wildcard | Allow only the request host's own origin, plus the admin origin for `/admin/v1`. Add a DNS/subdomain-takeover review. | S | Integration tests for allowed and denied origins pass. |
| 1.5 | **F-03 (tenant part)** | Add a configurable absolute cap (for example 30 days) and re-authentication for bank-detail reveal, MFA disable and password change. Needs a product decision because it changes the documented UX choice. | M | Tests pass and the decision is recorded in `docs/`. |
| 1.6 | **F-16** Authorization-matrix tests | Generate cross-tenant and peer IDOR tests from the endpoint inventory. Start with CoreHr, Files, Conversations, Planner, Meetings and Leave. | L (incremental) | Every handler-authorized route has a matrix entry. CI fails when a new route lacks one. |

## Phase 2 — Before general availability

| Order | Finding | Fix | Effort | Decision needed |
|---|---|---|---|---|
| 2.1 | **F-06** Malware scanning | Pick a scanner (ClamAV sidecar or a cloud AV API). Scan on upload (sync or async). Set `Available`/`Quarantined`. Gate all reads on `Available`. Backfill existing files. Add `Content-Disposition: attachment` for non-images now, independent of the scanner. | M–L | Scanner product and fail-open vs fail-closed policy (SEC-13 decision gate). |
| 2.2 | **F-12** Fail-fast production config | Throw at startup for missing `RequiredInProd` keys, `Tenancy:RootDomain`, `ForwardedHeaders` and `AllowedOrigins`. | S | — |
| 2.3 | **F-10** Admin HTML previews | Sandboxed `iframe srcdoc` (no `allow-scripts`) or DOMPurify. Server-side template HTML allowlist. | S | — |
| 2.4 | **F-13** Purpose-aware `employee` owner policy | Avatars are tenant-wide. Any other purpose requires `IEmployeeViewAccess`. Architecture test. | S | — |
| 2.5 | **F-11** Permission-version fail-open | Return 503 on error for token callers. | S | — |
| 2.6 | **F-14** CI hardening | `permissions: contents: read`, SHA-pinned actions, `persist-credentials: false`. | S | Team agreement (shared CI). |
| 2.7 | **F-15** CSRF header scoping | Add the header only for API-origin URLs. | S | — |
| 2.8 | **F-17** Tray JWT | ES256/RS256 with `kid` rotation. Proxy log redaction of `access_token`. | M | Tray release coordination. |

## Verification gates (run after each phase)

1. `dotnet test tests/ONEVO.Tests.Architecture -c Release` and `dotnet test tests/ONEVO.Tests.Unit -c Release`: all green.
2. `dotnet test tests/ONEVO.Tests.Integration -c Release` with Docker running, one suite at a time.
3. `dotnet list package --vulnerable --include-transitive` shows 0. `npm audit --omit=dev --audit-level=high` shows 0 in both frontends.
4. Endpoint scanner: 0 actions without an auth decision. 0 `admin/` actions without `AdminPolicy` + `RequirePlatformPermission`.
5. Restore and run `security-scan.ps1` (Semgrep, gitleaks, Trivy, OSV, DevSkim). No new findings against the baseline.
6. Run the NOT TESTED procedures N2–N5 from `SECURITY_TEST_COVERAGE.md` on an isolated stack with the test tenants `sec-a` and `sec-b`.
7. Re-issue this report with updated statuses. A finding moves to "fixed" only with a passing test that exercises it, never because a scan was quiet.

## Decisions needed from the product owner

- **F-03:** keep 30-day sliding tenant sessions, or add an absolute cap and step-up re-authentication? The admin limits are recommended regardless.
- **F-06:** which malware scanner, and whether unscanned files are blocked (fail closed) or served with a warning during rollout.
- **F-02:** MFA method for platform admins (TOTP only, or WebAuthn as well).
- **F-14:** CI changes need the team's agreement because the workflow is shared.

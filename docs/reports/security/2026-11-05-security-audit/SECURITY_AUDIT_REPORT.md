# ONEXSO Security Audit Report (investigation only)

**Date:** 2026-11-05
**Type:** Evidence-based static review plus safe automated checks. No application code changed, nothing committed, pushed or deployed. No production data accessed.
**Companion documents:** `SECURITY_FINDINGS.md` (every finding in full), `SECURITY_TEST_COVERAGE.md` (what was and was not tested), `SECURITY_REMEDIATION_PLAN.md` (fix order and verification).

## 1. Scope and revisions audited

| Component | Repository (local clone) | Branch | Commit |
|---|---|---|---|
| ASP.NET Core API (.NET 10) | `onexso/HRMS-Backend-v1` | `development` | `8da7331c` (2026-11-04) |
| Tenant web app (Angular 21.2.25) | `onexso/front end-org/Hrms--Web-application---front-end---v1` | `Development` | `164eb95f` (2026-11-04) |
| Platform admin console (Angular 21.2.18) | `onexso/platform-administration` | `development` | `a6d3ee9` (2026-10-27) |

Out of scope or not reachable: the Windows tray app (only its server-side API was reviewed), staging and production infrastructure, cloud configuration (Cloudflare R2, DNS, load balancer), and third-party providers (Google, Microsoft, Zoom, Stripe, AWS Rekognition).

**Scope correction.** The brief names SQL Server. The platform actually runs on **PostgreSQL** (Npgsql + EF Core) and enforces tenant isolation with PostgreSQL row-level security (RLS). This report evaluates the real stack.

**Standards used:** OWASP ASVS 4.0.3, OWASP API Security Top 10 (2023), OWASP Top 10 (2021), CWE, Microsoft ASP.NET Core security guidance.

## 2. Executive summary

The platform's core multi-tenant design is strong. Tenant data is isolated in the database itself: RLS is forced on tenant tables, the runtime database role cannot bypass it, and unknown or "system" contexts see no tenant rows (fail closed). An architecture test fails the build if a new tenant table lacks an RLS policy. Every one of the 735 controller actions has an explicit authentication decision. Object-level checks were present in every handler sampled. Sessions use HttpOnly, SameSite=Strict cookies backed by a server-side store, CSRF tokens are bound to the session, and all raw SQL is parameterized.

No cross-tenant data leak was found in the code that was reviewed. That is a static result: runtime cross-tenant and IDOR tests against dedicated test tenants were **not run** (no running stack and Docker was down), so tenant isolation is rated PARTIAL until those tests exist.

The most important problems are in **authentication strength and accountability for the platform admin console**. Admin sessions bypass RLS for every tenant, so they carry the highest privilege in the system:

1. **High (confirmed):** Google sign-in to the admin console skips the MFA step that password sign-in enforces. It also does not check that Google verified the email address, and it links accounts by email address alone (F-01).
2. **Medium:** MFA is optional for platform admins (F-02). Sessions slide for 30 days with no real absolute limit (F-03). A tenant's "MFA required" setting is stored but never enforced (F-04).
3. **Medium:** 44 of 49 admin mutation handlers write no audit record. This includes platform role and permission changes, credential rotation and tenant creation (F-07).
4. **Medium:** Uploaded files are never scanned for malware (F-06). Tenant users have no persistent account lockout; brute-force protection is in-memory and per process (F-05).
5. **Medium:** CORS trusts every subdomain of the root domain with credentials. A single XSS or subdomain takeover anywhere under that domain could read authenticated API responses (F-08). The admin console runs an Angular version with known high-severity advisories (F-09).

### Findings by severity

| Severity | Confirmed | Suspected | Improvement | Total |
|---|---|---|---|---|
| Critical | 0 | 0 | 0 | 0 |
| High | 1 | 0 | 0 | 1 |
| Medium | 7 | 1 | 0 | 8 |
| Low | 2 | 1 | 4 | 7 |
| Info | 0 | 0 | 1 | 1 |

"Confirmed" means the defect is visible directly in the code. "Suspected" means the defect is plausible but depends on configuration or behaviour that was not observed. "Improvement" means hardening, not a defect.

## 3. Results of the 15 required checks

| # | Control | Status | Basis (details in `SECURITY_FINDINGS.md`) |
|---|---|---|---|
| 1 | Secure token storage and JWT validation | **PASS** | Browser sessions use opaque cookies (`HttpOnly`, `Secure` outside dev, `SameSite=Strict`) backed by a database ticket store, with no tokens in `localStorage` (`AuthenticationExtensions.cs:26-36,64-82`). The tray JWT validates issuer, audience, lifetime and signing key, with 30s skew and a 32-byte minimum key that is rejected at boot outside dev (`AuthenticationExtensions.cs:110-131`, `ConfigurationStartupValidator.cs:96-110`). The CSRF token is hashed and compared in fixed time against the session row (`CsrfProtectionMiddleware.cs:91-122`). |
| 2 | Tenant isolation and database authorization | **PARTIAL** | Static PASS: forced RLS, a fail-closed `system` mode, the `NOBYPASSRLS` runtime role (`ops/postgres/local-bootstrap-roles.sql:35-40`), a host-to-session tenant match (`TenantEnforcementMiddleware.cs:55-62`) and the architecture-test gate. Runtime cross-tenant tests: NOT TESTED. |
| 3 | Authentication on every protected endpoint | **PASS** | Static scan: 735 actions, 0 without an `[Authorize]`/`[AllowAnonymous]` decision. All 32 anonymous actions are login, invitation, password, legal, OAuth-callback, tray-activation, release or webhook flows that authenticate another way. |
| 4 | Server-side validation and trust boundaries | **PARTIAL** | A FluentValidation pipeline exists, and tenant and user identity always come from the server-side session, never the request body. Gaps: admin Google login trusts an unverified email (F-01), and the production configuration check only warns (F-12). |
| 5 | Rate limiting and abuse protection | **PARTIAL** | Auth and public API limits exist, but they are in-memory, per process and keyed by IP (F-05). Tenant users have no persistent lockout. `admin/v1/auth/google-callback` is not rate-limited. |
| 6 | XSS, injection and unsafe input | **PARTIAL** | `RichTextRules.HasActiveContent` checks messages, tasks and comments, the frontend uses DOMPurify, and Angular templates are auto-sanitized. Open: Angular advisories in the admin console (F-09), `bypassSecurityTrustHtml` on admin previews (F-10), and checklist template descriptions (carried open from 2026-10-27). |
| 7 | Parameterized database queries | **PASS** | Every `SqlQuery`/`SqlQueryRaw`/`ExecuteSqlRaw` call outside migrations uses `FormattableString` or explicit `NpgsqlParameter`s (for example `EfMeetingOccurrenceWriter.cs:136-165`, `EfBaseLoginCandidateRepository.cs:29-35`). No concatenated user input was found. |
| 8 | File upload validation and malware scanning | **FAIL** | Validation passes: a per-purpose allowlist, size caps and a magic-byte signature check. Malware scanning fails: `NullMalwareScanner` always returns `NotScanned`, is not called by `FileStorageService`, and no read path is gated on scan status (F-06). |
| 9 | Private file storage and access controls | **PASS** | Files are served only through `GET /api/v1/files/{id}`, which resolves an owner-type policy and denies unknown owner types. Unlinked files can be read only by their uploader (`GetFileQueryHandler.cs:41-67`). Notes: F-13 (broad `employee` owner policy) and F-06 (inline serving). |
| 10 | Vulnerable dependencies | **PARTIAL** | NuGet: 0 vulnerable packages, including transitive ones, in all 4 source projects. Tenant frontend production dependencies: 0. Admin console production dependencies: 6 (4 high, all Angular framework packages, F-09). Development-only: tenant 35, admin 69 (4 critical). |
| 11 | Administrative audit logging | **FAIL** | Platform authentication events and bank-detail reveals are audited, but 44 of 49 admin command handlers and all tenant role/permission handlers have no audit write (F-07). |
| 12 | Admin route and endpoint authorization | **PARTIAL** | Endpoint authorization passes: every `admin/` action uses `AdminPolicy`, every non-auth admin action has `[RequirePlatformPermission]`, and hosts are separated in both directions (`TenantEnforcementMiddleware.cs:24-34`). Admin authentication is weak: F-01 and F-02. |
| 13 | Production debug and error exposure | **PASS** | 500s return a generic message plus a correlation id with no stack trace (`ExceptionHandlerMiddleware.cs:70-78`). Swagger is off outside dev unless `Swagger:Enabled` is set (`SwaggerExtensions.cs:43-45`). HSTS and HTTPS redirection are on outside dev. Migrations never run automatically outside dev (`Program.cs:42-45`). |
| 14 | IDOR/BOLA and object-level authorization | **PARTIAL** | 169 authenticated actions authorize inside the handler. All 12 sampled high-risk handlers enforce ownership, management chain or visibility scope. There is no automated authorization-matrix test, and no runtime IDOR tests were run. |
| 15 | Security configuration and architecture | **PARTIAL** | Strong: security headers, forwarded-header trust list, host allowlist, encrypted secrets at rest. Open: credentialed CORS for all subdomains (F-08), session lifetime (F-03), single-instance limiter (F-05), config validation that only warns (F-12), CI hardening (F-14). |

## 4. Architecture as observed

```
Browser (tenant app, acme.<root>) ──cookie onevo_session──▶  API  (same host per tenant)
Browser (admin console, admin.<root>) ──cookie admin_session──▶  API  (admin/v1 only)
Tray app ──Bearer device JWT (HS256)──▶  API  (root host, "system" mode, then switches to the JWT's tenant)

API pipeline: ForwardedHeaders → ExceptionHandler → SecurityHeaders → HSTS → CORS → Routing
  → PublicApiRateLimit → HostTenantResolution → AuthRateLimit → Authentication → CSRF
  → TenantEnforcement (session tenant must equal host tenant) → TrayPresence → PermissionVersion → Authorization

Database: PostgreSQL. A connection interceptor sets app.current_tenant_id and app.tenant_context_mode
  on every open. RLS policy: admin = all rows, tenant = matching tenant_id, system = nothing
  (except 3 tray-activation tables). Runtime role: NOSUPERUSER NOBYPASSRLS.
```

**Trust boundaries that matter most:**

- **Host to tenant.** The subdomain picks the tenant, and an authenticated session for a different tenant is rejected with 403 and the cookie is cleared.
- **Admin mode = RLS bypass.** Any request authenticated by `AdminScheme` runs handlers in admin mode (`AdminTenantContextBehavior.cs:30-33`). The platform identity is read only from an `AdminScheme`-authenticated identity (`CurrentPlatformUserContext.cs:44-46`), so a tenant cookie cannot trigger admin mode. Because admin mode can read every tenant, **admin authentication is the single most valuable target**. That is why F-01, F-02, F-03 and F-07 are prioritised.
- **Tray devices** are authenticated by a signed JWT. The tenant comes from the token claim, never from the request.

## 5. Strengths worth preserving

- Tenant isolation is enforced in the database (RLS + `FORCE` + `NOBYPASSRLS`) and guarded by an architecture test that fails the build on a new uncovered table.
- Contexts fail closed: "system" mode sees no tenant rows, unknown file owner types are denied, and the malware scanner abstraction can never report "Clean".
- CSRF is bound to the session hash, not to cookie/header equality.
- Login does fixed BCrypt work for unknown accounts (`BaseLoginFixedWorkVerifier.cs`), which prevents user enumeration by timing.
- Bank-detail reveal requires `employees:read:sensitive`, writes an audit record and sends `Cache-Control: no-store`.
- Sessions are revoked on password change and reset.
- Separate database roles for runtime, migration and the one `SECURITY DEFINER` login lookup.

## 6. Limitations

- This is a static review with targeted sampling. Of the 169 handler-authorized endpoints, 12 high-risk ones were read in full. The rest were not, so the absence of a finding there is not evidence of safety.
- No dynamic testing was done: no DAST, no runtime authorization tests, no penetration testing. See `SECURITY_TEST_COVERAGE.md` for every NOT TESTED item and the procedure to run it.
- Semgrep, gitleaks, Trivy, OSV-Scanner and DevSkim are not installed on this machine, so they were not re-run. The previous run is documented in `docs/reports/security/2026-10-27-uat-hardening-report.md`.
- Deployment configuration (KnownProxies, `AdminCookieDomain`, `Tenancy:RootDomain`, `Swagger:Enabled`, secret store) could not be inspected for staging or production.

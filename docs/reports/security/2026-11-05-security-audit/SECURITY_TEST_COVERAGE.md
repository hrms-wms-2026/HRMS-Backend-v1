# ONEXSO Security Test Coverage (2026-11-05)

What was actually executed, what it proves, and what was **not** tested. A PASS here means "no defect found by this method". It does not mean the control has been proven secure.

## 1. Automated checks executed

| # | Check | Command / method | Result | What it proves | What it does not prove |
|---|---|---|---|---|---|
| A1 | Endpoint authorization inventory | Custom static scanner over `src/ONEVO.Api/Controllers` (class and action attributes) | 735 actions. 0 with no auth decision. 32 `[AllowAnonymous]`. 0 `admin/` routes without `AdminPolicy`. 169 authenticated tenant actions without a permission attribute (handler-authorized). | Every action is authenticated or explicitly anonymous. Admin routes are policy-gated. | Handler-level object checks, minimal APIs and hubs outside `Controllers/`. Attribute-parsing edge cases. |
| A2 | Architecture tests | `dotnet test tests/ONEVO.Tests.Architecture -c Release` | **755 / 755 passed** | RLS coverage for tenant tables, controller and auth contract rules enforced by the suite. | Runtime behaviour. |
| A3 | Unit tests | `dotnet test tests/ONEVO.Tests.Unit -c Release` (rebuilt) | **7477 / 7477 passed** | Existing unit-level security logic still holds: CSRF, `RichTextRules`, upload signatures, login flows, permission gates. | Integration paths. Untested areas such as admin Google MFA (F-01). |
| A4 | NuGet vulnerability scan | `dotnet list <proj> package --vulnerable --include-transitive` for Api, Infrastructure, Application, Domain | 0 vulnerable packages | No known advisories in shipped .NET dependencies as of today's feed. | Zero-days. Test-only projects (not scanned this run; 2026-10-27 listed SSH.NET and SQLitePCLRaw test-only CVEs). |
| A5 | npm audit, tenant frontend | `npm audit --omit=dev` / `npm audit` | Production 0. All dependencies 35 (34 moderate, 1 high `undici`, dev/build only). | Production bundle dependencies are clean. | Runtime XSS patterns in app code. |
| A6 | npm audit, admin console | `npm audit --omit=dev` / `npm audit` | Production **6 (4 high)**: Angular 21.2.18. All dependencies 69 (4 critical, 18 high; mostly dev). | F-09 | Whether the vulnerable Angular code paths are reachable. |
| A7 | Secret pattern grep (tracked files) | `git grep` for private keys, AWS, Stripe live, SendGrid, Slack, GitHub, Google API key patterns, in backend and tenant frontend | 0 hits. One tracked dev-only tray JWT placeholder in `appsettings.Development.json`, which is blocked at boot outside dev. | No high-signal secrets in the current tree. | Git history (gitleaks not installed; the 2026-10-27 gitleaks run found 17 false positives). Entropy-based secrets. |
| A8 | Raw SQL review | grep for `FromSqlRaw/ExecuteSqlRaw/SqlQueryRaw/SqlQuery<` outside migrations, then manual read of each | All parameterized | Check 7 PASS | Dynamic SQL built in PL/pgSQL functions (not reviewed). |
| A9 | XSS sink grep (frontends) | grep `innerHTML`, `bypassSecurityTrust*`, `outerHTML`, `document.write` | Tenant: editor writes go through `sanitizeEditableHtml`, and the template `[innerHTML]` is Angular-sanitized. Admin: 4 `bypassSecurityTrustHtml` uses (F-10). | Sink inventory | Reachability and payload behaviour (no browser test). |
| A10 | Database role review | Read `ops/postgres/local-bootstrap-roles.sql`, RLS migrations, `TenantRlsInterceptor` | Runtime role `NOSUPERUSER NOBYPASSRLS`. Policies `FORCE`d. System mode fails closed. | Design-level isolation | That staging and production use these roles (not observable). |

## 2. Manual code review coverage

| Area | Depth | Files reviewed |
|---|---|---|
| Middleware pipeline | Full | `Program.cs` and all 11 middleware classes, 5 `Extensions/*` |
| Authentication | Full for flows listed | Tenant/admin cookie schemes, tray JWT, CSRF, `TenantDatabaseTicketStore`, `AdminDatabaseTicketStore` (expiry), `SessionPolicy`, `LoginContinuationService`, `BaseGoogleLoginCommandHandler`, `AdminGoogleLoginCommandHandler`, `AdminLoginCommandHandler` (MFA/lockout), `GoogleIdTokenValidator`, `BCryptPasswordHasher`, `TenantSessionExchangeService` |
| Tenant isolation | Full design, sampled usage | `HostTenantResolutionMiddleware`, `TenantEnforcementMiddleware`, `TenantRlsInterceptor`, `TenantContextSwitcher`, `AdminTenantContextBehavior`, `CurrentPlatformUserContext`, RLS migrations |
| Object-level authorization | 12 handlers sampled | `GetEmployeeDetail`, `GetEmployeePositionHistory`, `ListEmployeeDocuments`, `RequireVisibleEmployee`, `PlannerService.GetDayAsync`, `TeamPlannerService.GetTeamAsync`, `EmployeeMeetingAttendanceService`, `GetFileQueryHandler` + 4 asset policies, `ConversationEntityAssetAccessPolicy`, `InboxHub`, `AgentCommandsHub`, `RevealEmployeeBankDetails` |
| File handling | Full for shared path | `FilesController`, `GetFileQueryHandler`, `UploadPurposeCatalog`, `NullMalwareScanner`, DI wiring |
| Audit logging | Coverage count | All 49 `DevPlatform` command handlers and 4 tenant role commands (keyword scan + interceptor read) |
| Configuration | Full | `appsettings*.json` (secrets redacted in review), `.gitignore`, `ConfigurationStartupValidator`, CORS, forwarded headers, Swagger, security headers |
| Frontends | Targeted | Storage usage, CSRF interceptor, environment files, XSS sinks, package versions |

## 3. NOT TESTED

Each item below was not tested. The reason and the procedure to close the gap are given. None of these can be assumed secure.

| # | Item | Status | Reason | Procedure to test |
|---|---|---|---|---|
| N1 | Integration suite (Testcontainers) | NOT TESTED | Docker daemon not running. Low disk on C: (each run grows Docker's VHDX by about 11 GB). | Start Docker, then `dotnet test tests/ONEVO.Tests.Integration -c Release`, run alone (not in parallel). |
| N2 | Runtime cross-tenant isolation | NOT TESTED | No running stack, and no dedicated test tenants provisioned. The shared dev DB must not be used. | Provision tenants `sec-a` and `sec-b` on an isolated DB, each with an admin, a manager and an employee. As `sec-a` users, request every `GET/PUT/DELETE` route with `sec-b` object ids, on both the `sec-a` host and the `sec-b` host. Expect 403/404 and no `sec-b` data. Also call `sec-b.<root>/api/v1/*` with a `sec-a` cookie and expect 403 with the cookie cleared. |
| N3 | Runtime IDOR / BOLA within a tenant | NOT TESTED | Same as N2 | Using the A1 endpoint inventory (169 handler-authorized routes), run as an employee against a peer's objects and as a manager against a non-report. Expected results: see F-16. |
| N4 | Admin Google SSO MFA bypass (F-01) live reproduction | NOT TESTED (confirmed statically) | Needs a Google OAuth test app and an enrolled test admin | On a test admin with TOTP enrolled, sign in with Google and observe that no TOTP prompt appears. |
| N5 | RLS under the real runtime role | NOT TESTED | Needs a database | As `onevo_app`, `SET app.tenant_context_mode='tenant'; SET app.current_tenant_id='<A>'; SELECT count(*) FROM employees WHERE tenant_id='<B>'` should return 0. With mode `system`, should return 0. |
| N6 | Malware upload (EICAR) | NOT TESTED | No scanner exists (F-06). The test would only reconfirm the failure. | After the fix: upload EICAR through each purpose, expect `Quarantined` and that it cannot be downloaded. |
| N7 | DAST (OWASP ZAP) | NOT TESTED | No running staging or local stack with test accounts | Authenticated ZAP baseline + API scan against the OpenAPI document on an isolated stack. |
| N8 | Semgrep / gitleaks (history) / Trivy / OSV / DevSkim | NOT TESTED this run | Tools not installed on this machine (the `dev-env` folder is absent) | Re-run `dev-env/scripts/security-scan.ps1 backend` once the tooling is restored. Compare to the 2026-10-27 baselines. |
| N9 | Staging / production configuration | NOT TESTED | No access, and must not touch production | Check `ForwardedHeaders:KnownProxies`, `AdminCookieDomain`, `Swagger:Enabled=false`, `Tenancy:RootDomain`, DB role names, and that the secret store supplies all `RequiredInProd` keys. |
| N10 | TLS / HSTS / headers at the edge | NOT TESTED | No deployed endpoint reviewed | `testssl.sh` and a header check against staging. |
| N11 | Tray app client security (token storage, update signing) | NOT TESTED | Out of scope (separate repo) | Separate audit of the tray repo. Verify release signature checks and secure token storage (DPAPI). |
| N12 | Stripe webhook signature and calendar OAuth `state` | NOT TESTED this run | Spot-checked on 2026-10-27 (signature verified, `state` is data-protected and expiring) | Unit/integration replay test with a bad signature and an expired `state`. |
| N13 | Rate-limit behaviour across restarts and instances | NOT TESTED | Needs a running stack | See F-05 verification. |
| N14 | Session expiry behaviour | NOT TESTED dynamically | Needs a running stack | See F-03 verification. |
| N15 | Notification-template HTML validation | NOT TESTED | Validator not located during this review | Post a template containing `<img onerror>` through the admin API and expect rejection. |

## 4. Existing automated security tests (keyword inventory, `tests/`)

These counts show how many test files mention each concept. They indicate breadth, not completeness.

| Keyword | Files |
|---|---|
| `Rls` | 62 |
| `Csrf` | 51 |
| `OtherTenant` / `CrossTenant` / `TenantIsolation` | 24 / 8 / 7 |
| `Forbidden` | 223 |
| `Unauthorized` | 31 |
| `RateLimit` | 12 |
| `Signature` (upload magic bytes) | 5 |
| `HasActiveContent` | 1 |
| `MalwareScanner` | 1 |
| `AdminGoogle` | 1 (OAuth app selection only; no MFA or email-verified cases) |

## 5. Note on test execution

The first unit-test run used `--no-build` against a stale binary from 2026-09-10 and reported 3817 tests. That result was discarded. The suite was rebuilt and re-run, giving the 7477/7477 above. Only the rebuilt result is reported.

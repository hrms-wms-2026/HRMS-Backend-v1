# ONEXSO Security Findings (2026-11-05)

Revisions: backend `8da7331c`, tenant frontend `164eb95f`, admin console `a6d3ee9`. Paths are relative to each repository root. Backend paths start with `src/`, tenant frontend with `fe:`, admin console with `admin-fe:`.

**Classification**

- **CONFIRMED**: the defect is directly visible in code, and the exploit path needs no unverified assumption.
- **SUSPECTED**: plausible, but depends on deployment configuration or behaviour that was not observed.
- **IMPROVEMENT**: hardening or defence in depth, not a present defect.

| ID | Severity | Class | Title |
|---|---|---|---|
| F-01 | High | CONFIRMED | Admin Google SSO bypasses enrolled MFA and trusts unverified emails |
| F-02 | Medium | CONFIRMED | MFA is optional for platform admins, whose sessions bypass tenant RLS |
| F-03 | Medium | CONFIRMED | 30-day sliding sessions with no effective absolute or idle limit (tenant and admin) |
| F-04 | Medium | CONFIRMED | Tenant "MFA required" policy is stored but never enforced |
| F-05 | Medium | CONFIRMED | No persistent account lockout for tenant users; rate limits are in-memory and per process |
| F-06 | Medium | CONFIRMED | Uploaded files are never malware-scanned and are served inline |
| F-07 | Medium | CONFIRMED | Privileged admin and role/permission changes are not audit-logged |
| F-08 | Medium | SUSPECTED | Credentialed CORS trusts every subdomain of the root domain |
| F-09 | Medium | CONFIRMED | Admin console runs Angular 21.2.18 with high-severity framework advisories |
| F-10 | Low | SUSPECTED | Admin console renders server HTML with `bypassSecurityTrustHtml` |
| F-11 | Low | CONFIRMED | Permission-version check fails open on errors |
| F-12 | Low | CONFIRMED | Production configuration validation warns instead of failing |
| F-13 | Low | IMPROVEMENT | `employee` file owner policy lets any tenant user read any linked employee file |
| F-14 | Low | IMPROVEMENT | CI workflow lacks `permissions:` and SHA-pinned actions |
| F-15 | Low | IMPROVEMENT | Frontend attaches the CSRF token to every unsafe request, whatever the destination |
| F-16 | Low | IMPROVEMENT | No automated cross-tenant / IDOR authorization-matrix tests |
| F-17 | Info | IMPROVEMENT | Tray device JWT is HS256 with a shared secret and is accepted in the query string for the hub |

---

## F-01 — Admin Google SSO bypasses enrolled MFA and trusts unverified emails

- **Severity:** High
- **Class:** CONFIRMED
- **Mapping:** CWE-308 (single-factor authentication), CWE-287 (improper authentication), CWE-290 (spoofing-based authentication bypass). OWASP A07:2021 Identification and Authentication Failures. API2:2023 Broken Authentication. ASVS 2.8 / 2.2.1.
- **Affected:**
  - `src/ONEVO.Application/Features/Auth/Login/Commands/AdminGoogleLogin/AdminGoogleLoginCommandHandler.cs:64-110`
  - `src/ONEVO.Api/Controllers/Admin/DevPlatform/Auth/AdminAuthController.cs:54-70`
  - `src/ONEVO.Api/Middleware/AuthRateLimitingMiddleware.cs:45-58` (no rule for `google-callback`)
- **Evidence:**
  - Password login sends any admin with `MfaStatus == MfaEnrolled` to a TOTP challenge (`AdminLoginCommandHandler.cs:140-158`). The Google handler never reads `MfaStatus`. After resolving the user, it signs in directly with a full session and CSRF token (`AdminGoogleLoginCommandHandler.cs:101-110`, controller `SignInAsync` at line 67).
  - The handler never checks `payload.EmailVerified`. The validator returns it (`GoogleIdTokenValidator.cs`), and the tenant flow does reject unverified emails (`BaseGoogleLoginCommandHandler.cs:49`).
  - The user is matched by `GoogleSub`, or else **by email** (lines 75-76). On a first email match, the Google subject is permanently bound to that platform account (lines 94-95).
  - `POST /admin/v1/auth/google-callback` has no entry in `AuthRateLimitingMiddleware`. Only the general 120/min `/admin/v1` bucket applies.
  - The unit tests for this handler (`AdminGoogleLoginPlatformOAuthAppTests.cs`) cover only OAuth app selection. Nothing tests MFA or email verification.
- **Exploitability:** Anyone holding a valid Google ID token for an allow-listed admin's email can open a platform admin session without the second factor. That covers a phished or compromised Google account, a stolen ID token, or a Google account whose email Google has not verified. Admin sessions run in RLS admin mode, which reads and writes every tenant. Preconditions: the Google OAuth app is configured and active, and the attacker controls a Google identity that matches an admin's email.
- **Business impact:** Full cross-tenant compromise of all employee, payroll, attendance and monitoring data through the most privileged interface. MFA is defeated for exactly the accounts it is meant to protect.
- **Recommended fix:**
  1. Route Google admin login through the same MFA gate as password login. If `MfaEnrolled`, issue the `admin_mfa` challenge instead of a session.
  2. Reject tokens where `email_verified` is not true.
  3. Do not auto-link by email. Require an existing `GoogleSub` binding created from an authenticated, MFA-verified session (or an invite-acceptance flow). Optionally restrict to an `hd` (hosted domain) allowlist.
  4. Add `google-callback` IP and token rules to `AuthRateLimitingMiddleware`.
  5. Add unit tests for each case.
- **Verification:**
  - Unit: an enrolled admin plus a valid Google token returns `RequiresMfa=true` and no session cookie. `EmailVerified=false` returns 401. An email match with no `GoogleSub` returns 403.
  - Integration: `POST /admin/v1/auth/google-callback` with a stubbed validator never sets `admin_session` for an enrolled user.
  - Manual: an enrolled test admin signing in with Google must see the TOTP prompt.

## F-02 — MFA is optional for platform admins, whose sessions bypass tenant RLS

- **Severity:** Medium
- **Class:** CONFIRMED
- **Mapping:** CWE-308. OWASP A07:2021. ASVS 2.2.1 / 1.2.
- **Affected:**
  - `src/ONEVO.Application/Features/Auth/Login/Commands/AdminLogin/AdminLoginCommandHandler.cs:140`
  - `src/ONEVO.Application/Common/Behaviors/AdminTenantContextBehavior.cs:30-33`
- **Evidence:** MFA is applied only `if (user.MfaStatus == PlatformUser.MfaEnrolled)`. An admin who never enrolled signs in with a password alone. Every `AdminScheme` request then switches the database context to admin mode, where the RLS policies allow all rows (`Migrations/20260520000000_UpdateRlsTenantContextMode.cs`).
- **Exploitability:** Credential stuffing or phishing of any non-enrolled platform user. A per-account DB lockout (5 attempts / 15 min) slows guessing but does not stop a reused password.
- **Business impact:** Same blast radius as F-01: every tenant.
- **Recommended fix:** Make TOTP (or WebAuthn) enrollment mandatory for every platform user. Block session issuance until enrollment completes, and allow only an enrollment-only session in the meantime. Consider step-up re-authentication for the highest-risk permissions (credential rotation, role and permission changes, tenant status).
- **Verification:** Unit test: a non-enrolled admin logging in gets an enrollment-required response and no full session. Integration test: no `admin/v1` endpoint other than MFA enrollment accepts such a session.

## F-03 — 30-day sliding sessions with no effective absolute or idle limit

- **Severity:** Medium
- **Class:** CONFIRMED
- **Mapping:** CWE-613 (insufficient session expiration). OWASP A07:2021. ASVS 3.3.1 / 3.3.2.
- **Affected:**
  - `src/ONEVO.Application/Common/Models/Auth/SessionPolicy.cs:12,17`
  - `src/ONEVO.Api/Extensions/AuthenticationExtensions.cs:35-36,81-82`
  - `src/ONEVO.Infrastructure/Identity/Sessions/AdminDatabaseTicketStore.cs:100,126`
- **Evidence:** `SlidingWindow = 30 days`, `AbsoluteLifetime = 3650 days`. The admin scheme uses the same policy as tenants. The design note calls it a deliberate UX choice ("matching Jira/ClickUp").
- **Exploitability:** A stolen or left-open session (shared kiosk, unlocked laptop, malware cookie theft) stays valid for as long as it is used at least once every 30 days, effectively forever. Server-side revocation exists but needs someone to notice.
- **Business impact:** Prolonged unauthorized access to HR and payroll data. This is especially serious for the admin console.
- **Recommended fix:** Keep the tenant UX choice only with an explicit risk sign-off. For the **admin scheme**, use a short idle timeout (for example 30 minutes) and an absolute cap (for example 12 hours). For tenants, add an absolute cap (for example 30 days) and re-authentication for sensitive actions (bank-detail reveal, MFA disable, payroll). Make both configurable per tenant through `TenantAuthPolicy`.
- **Verification:** Unit tests on the ticket stores: a session older than the absolute cap is rejected, and an admin session idle beyond the idle limit is rejected. Manual: an admin cookie becomes invalid after the configured idle time.

## F-04 — Tenant "MFA required" policy is stored but never enforced

- **Severity:** Medium
- **Class:** CONFIRMED
- **Mapping:** CWE-308. CWE-1188 (insecure default / ineffective control). ASVS 2.2.1.
- **Affected:**
  - `src/ONEVO.Domain/Features/Auth/Login/Entities/TenantAuthPolicy.cs:21`
  - `src/ONEVO.Application/Features/Auth/Login/Services/LoginContinuationService.cs:88-97`
- **Evidence:** `TenantAuthPolicy.MfaRequired` has no reader anywhere in Application, Infrastructure or Api. Login asks for TOTP only when the user already has a verified TOTP record. A tenant that sets "MFA required" still allows password-only login for unenrolled users.
- **Exploitability:** Password compromise of any unenrolled user in a tenant that believes it enforces MFA.
- **Business impact:** A false sense of security and possible contractual or compliance exposure (customers told MFA is enforced).
- **Recommended fix:** Enforce it in `LoginContinuationService`. When the tenant policy requires MFA and the user has none, return an enrollment-required step instead of `FinishAuthenticatedLoginAsync`. Otherwise remove the field until it is implemented.
- **Verification:** Unit test: a tenant with `MfaRequired=true` and a user without TOTP gets an enrollment step and no session. Integration test across password and Google login.

## F-05 — No persistent account lockout for tenant users; rate limits are in-memory and per process

- **Severity:** Medium
- **Class:** CONFIRMED (the in-memory and per-process part). SUSPECTED (the proxy-IP part, which depends on deployment).
- **Mapping:** CWE-307 (improper restriction of excessive authentication attempts). CWE-770. API4:2023 Unrestricted Resource Consumption. ASVS 2.2.1 / 11.1.4.
- **Affected:**
  - `src/ONEVO.Api/Middleware/AuthRateLimitingMiddleware.cs:8-11,22-68,201-202`
  - `src/ONEVO.Api/Middleware/PublicApiRateLimitingMiddleware.cs:9-13,39`
  - `src/ONEVO.Api/appsettings.json:5-8`
  - `src/ONEVO.Api/Extensions/ForwardedHeadersExtensions.cs:20-41`
- **Evidence:**
  - Tenant `User` has no failed-attempt or lock fields. Admin credentials do (`AdminLoginCommandHandler.cs:22-23,89,104`).
  - Tenant brute-force protection is `IMemoryCache` buckets (5 per email per 5 minutes, 20 per IP per 5 minutes). The class comment states it is valid only for a single API instance.
  - Buckets reset on restart and are not shared across instances.
  - IP keys use `RemoteIpAddress`. `KnownProxies`/`KnownNetworks` are empty by default, so behind an unconfigured load balancer every client shares the proxy's IP. 20 logins per 5 minutes would then apply to the whole platform, a self-inflicted lockout and DoS.
- **Exploitability:**
  - Distributed password spraying: N instances × 5 attempts per email per 5 minutes, unlimited over time, with no account-level lock.
  - With a misconfigured proxy list, a login DoS on all tenants.
- **Business impact:** Account takeover through slow brute force, or platform-wide login outage.
- **Recommended fix:**
  - Persist tenant failed-login counts with exponential backoff or a temporary lock, mirroring `PlatformUserCredential`. Notify the user on lock.
  - Move both limiters to a distributed store (Redis) or ASP.NET Core `RateLimiter` with a shared backend before running more than one instance.
  - Make the API fail to start in Production when `ForwardedHeaders:KnownProxies/KnownNetworks` are empty and the app sits behind a proxy (explicit config flag).
- **Verification:** Unit tests: lockout after N failures survives a new service instance. Integration test: two `WebApplicationFactory` instances share the counter. Deployment checklist: inspect staging `RemoteIpAddress` in logs to confirm it shows client IPs.

## F-06 — Uploaded files are never malware-scanned and are served inline

- **Severity:** Medium
- **Class:** CONFIRMED (carried forward from SEC-13, still open)
- **Mapping:** CWE-434 (unrestricted upload of dangerous file type), CWE-509. OWASP A04:2021 Insecure Design. ASVS 12.2 / 12.5.2.
- **Affected:**
  - `src/ONEVO.Infrastructure/Services/Storage/File/NullMalwareScanner.cs:15`
  - `src/ONEVO.Infrastructure/DependencyInjection.cs:750-755`
  - `src/ONEVO.Api/Controllers/Tenant/Storage/FilesController.cs:66-67`
  - Upload allowlists in `src/ONEVO.Application/Features/Storage/File/Helpers/UploadPurposeCatalog.cs` (ZIP, DOC/DOCX, XLS/XLSX, PDF, `application/octet-stream`)
- **Evidence:**
  - The registered scanner always returns `NotScanned`. `FileStorageService` has no reference to `IMalwareScanner`.
  - `FileRecord.Status` is created as `PendingScan` and never gated on, except for `Quarantined`, which nothing ever sets.
  - Downloads use `File(stream, contentType)` with no `Content-Disposition: attachment`, so browsers render PDFs and images inline. The API's `default-src 'none'` CSP and `nosniff` limit script execution.
- **Exploitability:** An authenticated user uploads a macro-laden DOCX/XLSX, a malicious PDF or a ZIP to a task, chat, leave request or employee document. Colleagues and HR download and open it. File-type checks (extension + MIME + magic bytes) do not detect malicious content inside valid formats.
- **Business impact:** Malware distribution inside customer organisations through a trusted HR platform, and reputational and contractual damage.
- **Recommended fix:**
  - Choose and deploy a scanner (ClamAV sidecar or a cloud AV API). Call it in the upload flow (or asynchronously right after upload) and set `Available` or `Quarantined`. Gate every read path on `Status == Available`. Backfill existing files.
  - Add `Content-Disposition: attachment` for all non-image types.
  - Consider dropping `application/octet-stream` from allowlists where possible.
- **Verification:**
  - Unit: `FileStorageService` calls the scanner. Reads of `PendingScan` or `Quarantined` files return 404 or 409.
  - Integration: uploading the EICAR test string to every upload purpose ends `Quarantined` and cannot be downloaded.
  - Manual: response headers for a PDF download include `Content-Disposition: attachment`.

## F-07 — Privileged admin and role/permission changes are not audit-logged

- **Severity:** Medium
- **Class:** CONFIRMED
- **Mapping:** CWE-778 (insufficient logging). OWASP A09:2021 Security Logging and Monitoring Failures. ASVS 7.1.3 / 7.2.2.
- **Affected:**
  - 44 of 49 handlers under `src/ONEVO.Application/Features/DevPlatform/**/Commands/`, including:
    - `PlatformAccess/Commands/UpdatePlatformRolePermissions/UpdatePlatformRolePermissionsCommandHandler.cs`
    - `PlatformAccess/Commands/UpdatePlatformUserRoles/UpdatePlatformUserRolesCommandHandler.cs`
    - `SystemConfig/PlatformOAuthApps/Commands/RotatePlatformOAuthAppSecret/RotatePlatformOAuthAppSecretCommandHandler.cs`
    - `SystemConfig/PaymentGateway/Commands/RotatePaymentGatewayCredential/RotatePaymentGatewayCredentialCommandHandler.cs`
    - `SystemConfig/PlatformServiceKeys/Commands/*`
    - `Tenancy/Commands/AdminAssignTenantRolePermissions/AdminAssignTenantRolePermissionsCommandHandler.cs`
    - `Tenancy/Commands/CreateTenant/CreateTenantCommandHandler.cs`
    - `Tenancy/Commands/RevokeTenantSession/RevokeTenantSessionCommandHandler.cs`
  - Tenant-side `src/ONEVO.Application/Features/Auth/Roles/Commands/{CreateRole,UpdateRole,ArchiveRole,AssignRolePermissions}`
- **Evidence:**
  - A keyword scan for any audit write in each handler found 5 of 49 DevPlatform handlers with an audit reference (billing invoices and the like). Tenant role commands had 0 of 4.
  - `AuditableEntityInterceptor` only stamps `CreatedById`/`UpdatedById`. It keeps no history, no before/after values and no record of deletes.
  - Login events for platform users are recorded (`PlatformAuthEvent`), and bank-detail reveals are audited.
- **Exploitability:** A malicious or compromised admin can grant themselves or others permissions, rotate provider secrets or create tenants, leaving no attributable trail beyond a last-modified stamp.
- **Business impact:** No forensic reconstruction after an incident, and failure of SOC 2 / ISO 27001 style "privileged action logging" expectations that HR customers require.
- **Recommended fix:** Add an append-only `platform_audit_log`, or reuse `audit_logs` in admin mode, with actor, action, target, before/after (secrets redacted), IP, user agent and correlation id. Write it from a MediatR behavior keyed on a marker interface (`IAuditedCommand`) so new commands cannot forget it. Add an architecture test asserting every `DevPlatform` and role/permission command implements it. Expose it read-only in the admin console.
- **Verification:** Architecture test: every `*Command` under `DevPlatform` and `Auth/Roles` implements `IAuditedCommand`. Integration test: updating platform role permissions writes exactly one audit row with redacted values.

## F-08 — Credentialed CORS trusts every subdomain of the root domain

- **Severity:** Medium
- **Class:** SUSPECTED. Exploitation needs XSS or a takeover on some subdomain.
- **Mapping:** CWE-942 (permissive cross-domain policy). CWE-346. OWASP A05:2021 Security Misconfiguration. ASVS 14.5.3.
- **Affected:** `src/ONEVO.Api/Extensions/CorsExtensions.cs:12-17,29-40`
- **Evidence:** `SetIsOriginAllowed` accepts any `*.{RootDomain}` origin together with `AllowCredentials()`. Session cookies are `SameSite=Strict`, but SameSite treats all subdomains of one registrable domain as the same site, so cookies are sent on those cross-origin requests.
- **Exploitability:** If any host under the root domain serves attacker-controlled script, it can `fetch(…, {credentials:'include'})` against `acme.<root>/api/v1/...` and read the JSON. That includes marketing (`www`), `assets`, a forgotten DNS record pointing to a released cloud resource, or a future tenant-customisable page. Mutations still need the session-bound CSRF token, which is not readable cross-origin, so this is limited to reading data.
- **Business impact:** Bulk exfiltration of employee data for any logged-in victim from one weak subdomain.
- **Recommended fix:** Allow an origin only when it equals the request host's own origin (the tenant app is same-origin with its API), plus the explicit admin console origin for `admin/v1`. Drop the generic suffix match. Add DNS hygiene and subdomain-takeover monitoring.
- **Verification:** Integration test: a request to `acme.<root>` with `Origin: https://other.<root>` gets no `Access-Control-Allow-Origin`. The same origin is allowed. The admin origin is allowed only on `/admin/v1`.

## F-09 — Admin console runs Angular 21.2.18 with high-severity framework advisories

- **Severity:** Medium
- **Class:** CONFIRMED (vulnerable versions present). Exploitability not demonstrated.
- **Mapping:** CWE-1395 (dependency on vulnerable third-party component). CWE-79. OWASP A06:2021 Vulnerable and Outdated Components.
- **Affected:** `admin-fe:package.json` (`@angular/core|common|compiler|router|forms|platform-browser` 21.2.18)
- **Evidence:** `npm audit --omit=dev` reports 6 production advisories (4 high), including:
  - Angular sanitization bypass via directive host bindings
  - Angular i18n XSS via event-handler attributes
  - HttpTransferCache cache-key ambiguity

  Fixed versions are 21.2.20 and later (router 21.2.25 and later). The tenant frontend is already on 21.2.25, with 0 production advisories.
- **Exploitability:** Depends on whether the vulnerable patterns (i18n attributes, host-binding sanitization, SSR transfer cache) are used. Combined with F-10, it lowers the bar for admin-console XSS.
- **Business impact:** XSS in the most privileged UI.
- **Recommended fix:** Upgrade the admin console Angular packages to the same version as the tenant app (21.2.25 or later). Add `npm audit --omit=dev --audit-level=high` as a CI gate in both frontends.
- **Verification:** Re-run `npm audit --omit=dev` and get 0 high. Run admin console smoke and Playwright tests.

## F-10 — Admin console renders server HTML with `bypassSecurityTrustHtml`

- **Severity:** Low
- **Class:** SUSPECTED
- **Mapping:** CWE-79. OWASP A03:2021 Injection.
- **Affected:**
  - `admin-fe:src/app/modules/notification-templates/feature/notification-template-editor/notification-template-editor.ts:278`
  - `admin-fe:src/app/modules/legal-compliance/feature/legal-document-detail/legal-document-detail.ts:77,105,132`
- **Evidence:** The server-returned HTML is marked as trusted, so Angular sanitization is skipped. Legal documents pass the backend `LegalHtmlValidator` on create and update. Server-side validation of notification-template HTML was not verified.
- **Exploitability:** An admin with template-edit permission stores script that runs in another admin's session (admin-to-admin privilege escalation).
- **Recommended fix:** Render previews in a sandboxed `<iframe sandbox srcdoc>` with no `allow-scripts`, or sanitize with DOMPurify before trusting. Validate template HTML server-side with an allowlist.
- **Verification:** Unit test: a preview of `<img src=x onerror=alert(1)>` does not execute (spy on `window.alert`). Backend validator test that rejects active content.

## F-11 — Permission-version check fails open on errors

- **Severity:** Low
- **Class:** CONFIRMED
- **Mapping:** CWE-636 (not failing securely).
- **Affected:** `src/ONEVO.Api/Middleware/PermissionVersionMiddleware.cs:65-67`
- **Evidence:** If `GetCurrentVersionAsync` throws, the middleware logs "failed open" and continues. It applies only to non-cookie tokens that carry `perm_ver`. Tenant cookie sessions rebuild permissions on every request.
- **Recommended fix:** Fail closed with 503 for token-based callers, or document why availability is preferred here.
- **Verification:** Unit test: when the version service throws, the response is 503, not passthrough.

## F-12 — Production configuration validation warns instead of failing

- **Severity:** Low
- **Class:** CONFIRMED
- **Mapping:** CWE-1188. ASVS 14.1.
- **Affected:** `src/ONEVO.Infrastructure/Configuration/ConfigurationStartupValidator.cs:37-45,116-160`
- **Evidence:** Outside Development/Test, a missing `Encryption:MasterKey`, connection string or base URLs only log `[CONFIG]` warnings. The API boots and fails later at first use (`AesEncryptionService` throws then). Only the tray JWT secret is checked fatally at boot.
- **Recommended fix:** Fail fast in Production/Staging for every `RequiredInProd` key, and for `Tenancy:RootDomain`, `ForwardedHeaders` (see F-05) and a non-empty `AllowedOrigins`.
- **Verification:** Unit test: Production with a missing `Encryption:MasterKey` throws at startup.

## F-13 — `employee` file owner policy lets any tenant user read any linked employee file

- **Severity:** Low
- **Class:** IMPROVEMENT
- **Mapping:** CWE-639 (authorization bypass through user-controlled key). API1:2023 BOLA (latent).
- **Affected:** `src/ONEVO.Application/Features/Storage/EntityAssets/Services/EmployeeEntityAssetAccessPolicy.cs:17-21`
- **Evidence:** `CanReadAsync` returns true whenever the employee exists in the tenant. Today every `owner_type = employee` link is an avatar, which is intended to be tenant-visible, so there is no present leak. The policy ignores `AssetPurpose`, so linking any future sensitive file (ID scan, contract) under this owner type would expose it to the whole tenant.
- **Recommended fix:** Make the policy purpose-aware: avatars are tenant-wide, everything else requires `IEmployeeViewAccess`. Add an architecture test that only `EmployeeAvatar` may link under `employee`.
- **Verification:** Unit test: a non-avatar purpose under `employee` is denied for a non-manager.

## F-14 — CI workflow lacks `permissions:` and SHA-pinned actions

- **Severity:** Low
- **Class:** IMPROVEMENT (carried forward from 2026-10-27, still open)
- **Mapping:** CWE-829 (inclusion of functionality from an untrusted control sphere). OWASP CI/CD-SEC-8.
- **Affected:** `.github/workflows/ci.yml` (`actions/checkout@v4`, `setup-dotnet@v4`, `upload-artifact@v4` at lines 17, 20, 59, 84, 111, 125, 128, 141; no `permissions:` block)
- **Recommended fix:** Add a top-level `permissions: contents: read`, pin actions to commit SHAs, and set `persist-credentials: false`.
- **Verification:** zizmor/actionlint report 0 high.

## F-15 — Frontend attaches the CSRF token to every unsafe request, whatever the destination

- **Severity:** Low
- **Class:** IMPROVEMENT
- **Mapping:** CWE-201 (insertion of sensitive information into sent data).
- **Affected:** `fe:src/app/core/interceptors/csrf.interceptor.ts:20-33`
- **Evidence:** The interceptor adds `X-CSRF-Token` to every non-GET `HttpClient` request without checking that the URL is the API origin. Today all calls appear to target the API, but any future direct POST to a third party (presigned upload, analytics) would leak the token.
- **Recommended fix:** Add the header only when `req.url` starts with `environment.apiUrl` or is relative.
- **Verification:** Unit test: a POST to `https://example.com` carries no `X-CSRF-Token`.

## F-16 — No automated cross-tenant / IDOR authorization-matrix tests

- **Severity:** Low
- **Class:** IMPROVEMENT (carried forward from 2026-10-27)
- **Mapping:** API1:2023 BOLA, API5:2023 BFLA. ASVS 4.2.1.
- **Evidence:** 169 authenticated tenant actions have no attribute-level permission and rely on handler checks. The 12 handlers sampled in this audit were correct:
  - employee detail, position history, documents
  - planner day and team
  - meeting attendance
  - file download, conversation attachments
  - work graph
  - session exchange
  - SignalR group joins
  - bank-detail reveal

  Nothing automated stops a future handler from shipping without a check.
- **Recommended fix:** Generate a test per route from the endpoint inventory, run as user A of tenant 1 against an object of tenant 2 and against a peer in the same tenant, and expect 403/404. Fail CI when a new route has no matrix entry.
- **Verification:** The matrix suite runs in the integration job, with route coverage = 100%.

## F-17 — Tray device JWT is HS256 with a shared secret and is accepted in the query string for the hub

- **Severity:** Info
- **Class:** IMPROVEMENT
- **Affected:** `src/ONEVO.Api/Extensions/AuthenticationExtensions.cs:110-145`
- **Evidence:** One symmetric key both signs and validates every tenant's device tokens. The query-string token is accepted only on `/hubs/agent-commands`, as SignalR requires. The Serilog request log records the path, not the query.
- **Recommended fix:** Move to asymmetric signing (RS256/ES256) with key rotation (`kid`). Make sure reverse-proxy access logs redact `access_token`.
- **Verification:** Token header shows `alg=ES256` with a `kid`. Proxy log sample contains no `access_token=` values.

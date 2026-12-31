# ONEVO Authentication — End-to-End Workflow

Source of truth: actual code in `HRMS-Backend-v1` (ASP.NET Core) and
`Hrms--Web-application---front-end---v1` (Angular 21). No invented endpoints,
classes, or behaviour. Gaps are marked **Not currently implemented**.

Last checked against the code: 2026-12-23 (backend `development` at `fe4efaf76`).

## 1. Authentication Overview

ONEVO browsers use **server-side cookie sessions only** — no JWT/access/refresh tokens
are ever sent to the browser. (The tray app is separate: it uses device JWTs under
`TrayDeviceScheme`, see `docs/deployment/tray-device-jwt.md`.) Two independent cookie schemes exist:
`TenantScheme` (cookie `crownus_session`) and `AdminScheme` (cookie
`admin_session`), each backed by a custom `ITicketStore` that persists the
session in SQL Server (`sessions` / `platform_user_sessions`) and rebuilds the
user's claims (permissions included) **from the database** —
the cookie itself only carries an opaque, encrypted session key. A rebuilt ticket is reused from an in-process cache for up
to 30 seconds (`Auth:SessionTicketCache`); changes to sessions, roles and permissions evict it.

- **Authentication** = proving identity (login, MFA, Google SSO) → a session row is created.
- **Session validation** = on every request, `ITicketStore.RetrieveAsync` re-checks revocation/expiry and reloads claims.
- **Authorization** = permission-code checks (`[RequirePermission]` / `[RequirePlatformPermission]`) against those freshly-loaded claims.
- **Tenant isolation** = host-based tenant resolution + claim-vs-host cross-check + SQL Server RLS, independent of the above.

End-to-end: browser submits credentials on the base/system host → backend
validates and (if multi-tenant match, legal docs pending, or MFA enrolled)
returns an intermediate state → once fully cleared, a **one-time exchange
code** hands the browser off to the tenant's own subdomain, where the real
`crownus_session`/`crownus_csrf` cookies are finally set → every subsequent
request carries these cookies plus a mirrored CSRF header for mutations.

## 2. Authentication Components

| Layer | Component | Responsibility |
|---|---|---|
| Frontend | `core/auth/data-access/auth-api.service.ts` | Typed HTTP calls: login, acceptLegalDocuments, sessionExchange, me, logout |
| Frontend | `core/auth/state/auth.store.ts` (Signal Store) | Holds `authenticated`, `permissions`, `activeModules`, legal/redirect flags, `loading`/`error` |
| Frontend | `core/auth/feature/{login,legal-consent,session-exchange}` | Login form, legal-consent acceptance, one-time-code exchange landing page |
| Frontend | `core/guards/auth.guard.ts` | Route guard; calls `checkSession()` → `GET /auth/me` |
| Frontend | `core/interceptors/{auth,csrf,correlation,error}.interceptor.ts` | `withCredentials`, CSRF header mirroring, correlation ID, 401/403/etc. handling |
| API | `Controllers/Tenant/Auth/*`, `Controllers/Admin/DevPlatform/Auth/AdminAuthController` | Auth endpoints (see §4) |
| API | `HostTenantResolutionMiddleware`, `TenantEnforcementMiddleware`, `CsrfProtectionMiddleware`, `AuthRateLimitingMiddleware`, `PermissionVersionMiddleware` | Pipeline security stages (§5) |
| Application | `BaseLoginCommand(Handler/Validator)`, `LoginContinuationService`, `TenantSessionExchangeService`, MFA/legal commands | Use-case orchestration |
| Infrastructure | `TenantDatabaseTicketStore` / `AdminDatabaseTicketStore` | DB-backed `ITicketStore` implementations |
| Infrastructure | `SessionTicketCache`, `SessionTicketCacheInvalidationInterceptor` | Short in-process ticket cache and its eviction |
| Infrastructure | `BCryptPasswordHasher`, `BaseLoginFixedWorkVerifier`, `OtpNetTotpService` | Password hashing, timing-safe candidate check, TOTP MFA |
| DB | `sessions`, `platform_user_sessions`, `tenant_session_exchange_challenges`, `mfa_challenges`, `users`, `roles`, `permissions`, `tenants` | Persistent auth state; the tenant-owned tables are RLS-protected |
| Cookies | `crownus_session`, `crownus_csrf`, `crownus_mfa`, `crownus_legal_pending`, `crownus_legal_csrf`, `crownus_last_tenant` (hint only), `admin_session`, `admin_csrf`, `admin_mfa` | See §6/§10 |

## 3. Complete Login Workflow

1. User opens `/auth/login` (Angular, unguarded route). Form: `email` (required, email format), `password` (required) — `LoginComponent`.
2. Frontend does **not** resolve tenant/host explicitly; `environment.apiUrl` always targets `window.location.hostname`, and `AuthApiService.login()` additionally rewrites to the root/system host via `getSystemApiUrl`.
3. `POST {systemHost}/api/v1/auth/login` → `AuthLoginController.Login` (`[AllowAnonymous]`) → `BaseLoginCommand(Email, Password)` → `BaseLoginCommandValidator` (email format, both required, ≤254/128 chars).
4. `BaseLoginCommandHandler`: normalizes email, fetches **all** tenant/user candidates for that email across tenants, verifies password via `BaseLoginFixedWorkVerifier` (always exactly 8 BCrypt checks, padded with a dummy hash, to avoid timing leaks about candidate count).
5. Zero/overflow matches → generic 401. Multiple matches → `BaseLoginWorkspaceSelectionRequiredDto` (workspace picker, 5-min challenge). Exactly one match → `LoginContinuationService.ContinueAsync`.
6. Continuation: tenant must be Active/Trial; user must be active. Branches in order: `must_change_password` → MFA challenge (if verified TOTP exists) → legal-acceptance gate (`ILegalAcceptanceChecker`) → finalize.
7. Finalization mode is explicit, not host-inferred: `BaseDomainExchange` (base-host login) issues a 2-minute opaque exchange code and **does not** set any cookie; `TenantHostDirect` sets the real session immediately.
8. Response (`AuthSessionResponseDto`) never includes tenant/user GUIDs or tokens — only `authenticated`, `user.email`, `permissions[]`, flags, and (for the exchange case) `redirect_required: true` + `continue_url`.
9. Frontend `AuthStore.login()` patches state; `LoginComponent` reacts: `legalAcceptanceRequired` → navigate to `/auth/legal-consent`; `redirectRequired` → hard `window.location.href = continue_url` to the tenant subdomain's `/auth/continue`.
10. `SessionExchangeComponent` (route `/auth/continue`) reads `?code=`, calls `sessionExchange(code)` → `POST {tenantHost}/api/v1/auth/session-exchange` → `ConsumeAsync` re-validates and finally sets `crownus_session` + `crownus_csrf` via `ILoginSessionMaterialFactory`. Navigates to `/dashboard`.
11. Failure paths: invalid credentials → 401 generic message (enumeration-safe); missing legal docs → `legal_acceptance_required` branch; MFA enrolled → `mfa_required` branch with `crownus_mfa` cookie; rate limit → 429; expired/invalid exchange code → 401 shown as "sign-in link invalid or expired."

```mermaid
sequenceDiagram
  participant B as Browser
  participant Sys as API (system host)
  participant Ten as API (tenant host)
  B->>Sys: POST /auth/login (email, password)
  Sys-->>B: redirect_required, continue_url (no cookies yet)
  B->>Ten: GET /auth/continue?code=...  (hard navigation)
  Ten->>Ten: session-exchange consumes code
  Ten-->>B: Set-Cookie crownus_session, crownus_csrf
  B->>B: navigate /dashboard
```

## 4. API-by-API Authentication Behaviour

Format: **METHOD /route** — purpose · auth · CSRF · request → handler · response/failure · source.

**POST /api/v1/auth/login** — base-domain credential login; tenant-host rejected (400). AllowAnonymous · CSRF-exempt · `BaseLoginCommand(Email,Password)` → `BaseLoginCommandHandler` · returns session/workspace-selection/mfa/legal/password-change branch · 401 generic, 429. `Controllers/Tenant/Auth/AuthLoginController.cs`.

**POST /api/v1/auth/login/select-workspace** — resolves multi-tenant email ambiguity. AllowAnonymous · CSRF-exempt · `SelectWorkspaceCommand(login_challenge, workspace)` · continues into `LoginContinuationService` · 401 on expired/invalid challenge. `AuthLoginController.cs`.

**POST /api/v1/auth/login/google** — Google ID-token login, base-host only. AllowAnonymous · CSRF-exempt · `BaseGoogleLoginCommand` · same continuation branches as password login. `AuthLoginController.cs`.

**POST /api/v1/auth/session-exchange** — consumes one-time code, sets real session cookies. AllowAnonymous · CSRF-exempt · `TenantSessionExchangeRequest(Code)` → `ITenantSessionExchangeService.ConsumeAsync` · sets `crownus_session`/`crownus_csrf` · 401 if code invalid/expired/reused. `Controllers/Tenant/Auth/AuthSessionController.cs`.

**GET /api/v1/auth/google-config** — public Google client configuration for the login page. AllowAnonymous. `AuthLoginController.cs`.

**GET /api/v1/auth/me** — current-session bootstrap, used by `authGuard`. `[Authorize(TenantPolicy)]` · n/a (GET) · `GetCurrentSessionQuery` · returns same `AuthSessionResponseDto` shape · 401 if no/expired session. `AuthSessionController.cs`.

**POST /api/v1/auth/logout** — revokes DB session, clears cookies. `[Authorize(TenantPolicy)]` · CSRF required · direct `SignOutAsync("TenantScheme")` → `TenantDatabaseTicketStore.RemoveAsync` sets `IsRevoked=true` · deletes `crownus_csrf/mfa/legal_pending/legal_csrf` · 204. `AuthSessionController.cs`.

**POST /api/v1/auth/mfa/enable** — begins TOTP setup. `[Authorize(TenantPolicy)]` · CSRF required · `EnableMfaCommand` → stores unverified `UserMfa` row · returns `MfaSetupDto(secret, qrCodeUri)` · 409 if already enabled. `AuthMfaController.cs`.

**POST /api/v1/auth/mfa/confirm-setup** — verifies first TOTP code, flips `IsVerified=true`. `[Authorize(TenantPolicy)]` · CSRF required · `ConfirmMfaSetupCommand`. `AuthMfaController.cs`.

**POST /api/v1/auth/mfa/verify** — completes login when MFA required. AllowAnonymous, requires `crownus_mfa` cookie · CSRF-exempt · `VerifyMfaCommand(Code)` → decrypt secret, verify TOTP (±90s window), 5-attempt lockout · success calls `FinishAuthenticatedLoginAsync` · 401 invalid code. `AuthMfaController.cs`.

**POST /api/v1/auth/mfa/disable** — turns the user's own TOTP off. `[Authorize(TenantPolicy)]` · CSRF required. `AuthMfaController.cs`.

**POST /api/v1/auth/forgot-password** — always generic response (enumeration-safe). AllowAnonymous · CSRF-exempt · `ForgotPasswordRequest(Email)` → `RequestPasswordResetCommand`/`BaseForgotPasswordCommand`. `AuthPasswordController.cs`.

**POST /api/v1/auth/reset-password** — consumes the reset token once, then revokes all the user's sessions and refresh tokens (force re-login). AllowAnonymous · CSRF-exempt · `ResetPasswordCommand(Token, NewPassword)` · 401/400 on invalid/expired token. `AuthPasswordController.cs`.

**POST /api/v1/auth/force-change-password** — required-password-change path. AllowAnonymous · CSRF-exempt · `ForcePasswordChangeCommand(Email, CurrentPassword, NewPassword)`. Works on a tenant host only; ends every older session of the user first. **Known gap**: it cannot finish a forced change that started from a base-domain login (§12). `AuthPasswordController.cs`.

**POST /api/v1/auth/change-password** — a signed-in user changes their own password. `[Authorize(TenantPolicy)]` · CSRF required · revokes the user's other sessions and keeps the current one. `AuthPasswordController.cs`.

**GET /api/v1/auth/invitations/{token}** / **POST .../accept-password** / **POST .../accept-employee** / **POST .../accept-google** — invite acceptance, sets password or links Google identity, then behaves like login. AllowAnonymous · CSRF-exempt (whole prefix) · `GetInvitationByTokenQuery` / `AcceptInvitationPasswordCommand` / `AcceptInvitationGoogleCommand`. `AuthInvitationController.cs`.

**POST /api/v1/legal/acceptances/complete-login** — accepts pending legal docs mid-login. AllowAnonymous, requires `crownus_legal_pending` cookie · CSRF required manually (`crownus_legal_csrf` + `X-CSRF-Token`, validated in-action since middleware exempts this path) · `AcceptPendingLegalDocumentsCommand` · continues to finalize login. `AuthPendingLegalController.cs`.

**GET /api/v1/legal/pending** / **POST /api/v1/legal/acceptances** — post-login legal document check/acceptance for already-authenticated users. `[Authorize(TenantPolicy)]` · CSRF required for POST · `ILegalAcceptanceChecker.CheckAsync` / `SubmitLegalAcceptanceCommand`. `LegalController.cs`.

**GET /api/v1/session/companies** / **POST /api/v1/session/active-company** — lists the companies (legal entities) the user can work in and switches the active one. `[Authorize(TenantPolicy)]` · CSRF required for POST. `SessionController.cs`.

**/api/v1/users** — account administration: list accounts, `suspend`, `reactivate`, `sign-out`, list `sessions`, revoke one session, revoke one device. `[Authorize(TenantPolicy)]` + `users:read` for reads, `users:manage` for changes · CSRF required for POST. `UserAccountsController.cs`.

**GET /admin/v1/auth/google-config**, **POST /admin/v1/auth/google-callback**, **POST /admin/v1/auth/login** — platform-admin login (password or Google SSO), 5-failure/15-min lockout, no hardcoded admin identity (fully DB-backed). AllowAnonymous · CSRF-exempt · `AdminLoginCommand`/`AdminGoogleLoginCommand` · writes `PlatformAuthEvent` audit row every attempt · 401/423-style lock message. `AdminAuthController.cs`.

**POST /admin/v1/auth/forgot-password**, **reset-password**, **accept-invite** — platform-user password reset and invitation acceptance. AllowAnonymous · CSRF-exempt. `AdminAuthController.cs`.

**POST /admin/v1/auth/mfa/enable|confirm-setup|verify** — mirrors tenant MFA, backed by `PlatformUser.MfaSecret/MfaStatus` directly (no join table). MFA is mandatory for admins: until it is confirmed, `AdminPolicy` refuses every other admin endpoint. `enable` and `confirm-setup` use `AdminMfaEnrollmentPolicy`; `verify` is anonymous with the `admin_mfa` cookie. `AdminAuthController.cs`.

**GET /admin/v1/auth/me** — current admin session. `[Authorize(AdminMfaEnrollmentPolicy)]`. `AdminAuthController.cs`.

**POST /admin/v1/auth/logout** — `[Authorize(AdminMfaEnrollmentPolicy)]` · CSRF required · `SignOutAsync("AdminScheme")` → revokes `platform_user_sessions` row + writes `PlatformAuthEvent(SessionRevoked)` · deletes `admin_csrf`. `AdminAuthController.cs`.

## 5. Authenticated Request Workflow

1. Browser sends request with `withCredentials: true` (forced by `auth.interceptor.ts`) so `crownus_session`/`crownus_csrf` cookies are included automatically.
2. For POST/PUT/PATCH/DELETE, `csrf.interceptor.ts` reads `crownus_csrf` (fallback `crownus_legal_csrf`) from `document.cookie` and mirrors it into header `X-CSRF-Token`.
3. Backend: `HostTenantResolutionMiddleware` resolves tenant from the `Host` header (cached, slug-pattern validated) → `AuthRateLimitingMiddleware` (POST auth routes only) → `UseAuthentication()` runs `TenantDatabaseTicketStore.RetrieveAsync`: looks up session by key hash, rejects if revoked/expired/absolute-lifetime exceeded, else **rebuilds permission claims from the DB** (or reuses a cached ticket up to 30 seconds old).
4. `CsrfProtectionMiddleware` (unsafe methods, `/api/v1`+`/admin/v1` only, minus an exempt-path list): re-authenticates the relevant scheme, compares `SHA256(header token)` against the session's `csrf_token_hash` claim in constant time. Mismatch → 403.
5. `TenantEnforcementMiddleware`: cross-checks host-resolved tenant vs. session's `tenant_id` claim (mismatch → cookies deleted, 403); checks tenant status (Suspended/Cancelled/Provisioning → 403).
6. `PermissionVersionMiddleware`: **not applicable to normal `TenantScheme` cookie sessions** (their claims come from the ticket store); only relevant to a non-browser token contract carrying `perm_ver` (see §12).
7. `UseAuthorization()` + `[RequirePermission("code")]`/`[RequirePlatformPermission("code")]` filters check the resolved permission claims → 403 if missing, 401 if unauthenticated.
8. Controller → MediatR → Application handler → Infrastructure (tenant-scoped repository, SQL Server RLS enforces isolation even if application-level scoping were bypassed) → response.

```mermaid
sequenceDiagram
  participant B as Browser
  participant MW as Middleware chain
  participant TS as TicketStore (DB)
  participant H as Handler/DB
  B->>MW: request + cookies + X-CSRF-Token
  MW->>TS: RetrieveAsync (validate + reload claims)
  TS-->>MW: ticket or reject (401)
  MW->>MW: CSRF check, tenant check, permission check
  MW->>H: authorized request
  H-->>B: response / structured error
```

## 6. Session Lifecycle

| Stage | Tenant (`sessions`) | Admin (`platform_user_sessions`) |
|---|---|---|
| Creation | `TenantDatabaseTicketStore.StoreAsync`; only `SHA-256(key)` persisted | Same pattern |
| Sliding window | 30 days (`SessionPolicy.SlidingWindow`) | Same policy |
| Renewal threshold | 15 min (declared, not currently read anywhere) | Same |
| Absolute lifetime | 3650 days — effectively unbounded, sized only to keep `DateTimeOffset` arithmetic from overflowing; the sliding window (30 days of inactivity) is what actually ends a session | Same |
| Last-activity | Written by `RenewAsync`, at most once every 60 seconds per session | Same |
| Revocation | `RemoveAsync` sets `IsRevoked=true` | Same + writes `PlatformAuthEvent(SessionRevoked)` |
| Password-change invalidation | Reset and forced change revoke all the user's sessions; a normal change keeps only the current session | Not traced |
| Account lock | Not applicable (tenant); Admin: 5 failed logins → 15-min lock | 5-attempt lockout |
| Multi-device/session | An administrator can list and revoke a user's sessions and devices (`UserAccountsController`). No concurrent-session limit | Not currently implemented |

## 7. Logout Workflow

1. Frontend: `DashboardHomeComponent.signOut()` → `AuthStore.logout()`.
2. `POST /api/v1/auth/logout` with CSRF header; any API error is swallowed client-side.
3. Backend: `SignOutAsync("TenantScheme")` → `TenantDatabaseTicketStore.RemoveAsync` (`IsRevoked=true`); explicitly deletes `crownus_csrf`, `crownus_mfa`, `crownus_legal_pending`, `crownus_legal_csrf`; `crownus_session` cleared by the sign-out itself. Returns 204.
4. Frontend `finally` block always resets `AuthState` to initial values and navigates to `/auth/login`, regardless of API outcome.

```mermaid
sequenceDiagram
  participant B as Browser
  participant A as API
  participant TS as TicketStore
  B->>A: POST /auth/logout (+ X-CSRF-Token)
  A->>TS: RemoveAsync (IsRevoked=true)
  A-->>B: 204, Set-Cookie clears (session/csrf/mfa/legal)
  B->>B: reset AuthState, navigate /auth/login
```

## 8. Authorization and Permissions

The frontend hides screens and actions the user may not use (`permission.guard.ts`,
`PermissionService`, the `has-permission` directive), but only for usability. The backend is
the sole authority: `[RequirePermission]` (tenant) and `[RequirePlatformPermission]`
(admin) filters check claims built by `PermissionResolver`
(superuser shortcut, module entitlement filtering, role + per-user override
resolution, derived permissions). Unauthenticated → 401; authenticated but
missing permission → 403. `AdminPolicy` additionally requires a `platform_role`
claim and confirmed MFA, but the doc comment is explicit that role name is never itself
an authorization rule — only permission codes are. Endpoints with no attribute fall back to
"signed in" (`FallbackPolicy`), so nothing is public by accident.

## 9. Authentication Error Behaviour

| Condition | Status | Frontend behaviour |
|---|---|---|
| Invalid credentials | 401 (generic, enumeration-safe) | Shown as `store.error()` inline on login/legal forms |
| Validation failure | 400 | Inline field errors |
| Missing/expired session (mid-session) | 401 | `error.interceptor.ts`: `clearSession()` + redirect to `/auth/login` |
| Missing/expired session (`/auth/login`, `/auth/me`) | 401 | Re-thrown only — no forced redirect (guard/login page handle it) |
| Revoked session | 401 | Same as expired |
| Missing/invalid CSRF | 403 | Banner via `ErrorHandlerService` |
| Tenant/host mismatch | 403 | Banner |
| Permission denied | 403 | Banner ("You don't have access to this.") |
| Locked/disabled account (admin) | 401 + lock message | Banner |
| Rate limit exceeded | 429, `Retry-After` header | Banner ("Too many requests...") |
| Unexpected server error | 500 (generic, no stack trace) | Banner |

## 10. Security Controls

| Control | Value |
|---|---|
| HttpOnly | `crownus_session`, `admin_session`, `crownus_mfa`, `crownus_legal_pending`, `admin_mfa` = true; CSRF cookies = false (by design, double-submit) |
| Secure | `SameAsRequest` in Development, `Always` otherwise (session cookies); CSRF cookies always secure outside Development |
| SameSite | `Strict` on all session, CSRF, MFA and legal cookies; `Lax` on the `crownus_last_tenant` hint |
| CSRF | Header token hashed and compared to session-bound `csrf_token_hash` claim (not a plain cookie/header string match) |
| Password hashing | BCrypt work factor 12 |
| Rate limiting | Per-IP + per-identity (email/token/challenge), through `IAttemptCounter` (`AuthRateLimitingMiddleware`): shared in Redis when it is configured, in-process otherwise. The global limiter is described in `docs/deployment/rate-limits.md` |
| Tenant isolation | Host resolution → claim cross-check → EF query filters → SQL Server RLS (defense in depth) |
| Session revocation | DB flag, which also evicts the cached ticket in that API instance, and in the other instances through Redis when Redis is configured |
| Sensitive-data logging | Not verified in this pass (out of scope of code read) |
| Correlation ID | `X-Correlation-ID`, generated per-request both sides |
| CORS | Configured in `Program.cs` (not detailed in this pass) |
| HTTPS/HSTS | `Secure=Always` outside Development; `app.UseHsts()` and `UseHttpsRedirection()` run outside Development (`Program.cs`, verified 2026-10-27) |
| No frontend token storage | Confirmed — no localStorage/sessionStorage/JWT anywhere in `core/auth` |

### 10.1 CSRF in integration tests (verified 2026-10-27)

Integration tests exercise the real `CsrfProtectionMiddleware`; there is no test-only bypass. Every test class that calls mutating endpoints:

1. Creates its client with `HandleCookies = false` and logs in over real HTTP (tenant: base-domain login → session exchange; admin: `POST /admin/v1/auth/login`).
2. Parses `Set-Cookie` from the login response and keeps the session cookie (`crownus_session` / `admin_session`) and the CSRF cookie value (`crownus_csrf` / `admin_csrf`).
3. Sends `Cookie: <session cookie>` on every request and `X-CSRF-Token: <csrf cookie value>` on POST/PUT/PATCH/DELETE.

The middleware hashes the header and compares it with the `csrf_token_hash` stored on that session, so a test that reuses a CSRF value from a different login, or sends the header without the matching session cookie, gets 403. Paths in the middleware's `ExemptPaths` set (login, password reset, MFA verify, session exchange, invitation acceptance, ...) need no header.

The integration jobs in `ci.yml` were long labelled as having a "CSRF-handling issue". That was never a CSRF bug: see `docs/reports/build-and-ci/2026-10-27-integration-csrf-label-investigation.md` (full suite 560/560 locally, CI green on `development` and nightly).

## 11. Code Path Reference

**Frontend**: `login.component.ts` → `auth.store.ts:login()` → `auth-api.service.ts:login()` → (redirect) `session-exchange.component.ts` → `auth.store.ts:exchangeSession()` → `dashboard-home.component.ts`.

**Backend**: `AuthLoginController.Login` → `BaseLoginCommand` → `BaseLoginCommandHandler` → `LoginContinuationService.ContinueAsync` → (`ITenantSessionExchangeService.CreateAsync` or `ILoginSessionMaterialFactory.PrepareAsync`) → `AuthSessionController.SessionExchange` → `TenantDatabaseTicketStore.StoreAsync` → `sessions` table → cookie set → every later request → `TenantDatabaseTicketStore.RetrieveAsync` → `PermissionResolver` → `permissions`/`roles`/`tenants` tables.

## 12. Current Gaps and Risks

- **Frontend/backend contract mismatch (partial)**: the auth plan doc (`Hrms--Web-application---front-end---v1/docs/superpowers/plans/finished/2026-07-28/2026-07-28-core-auth-login-legal-consent.md`) predates the `workspace`/`redirect_required`/`continue_url`/session-exchange mechanism entirely — no design doc covers the currently-implemented flow.
- **Legacy table, narrow use**: `RefreshToken`/`IRefreshTokenRepository` exist and are only ever revoked — no login path issues one. Confirms cookie-only sessions but leaves unused infrastructure in place.
- **Forced password change from the base domain**: `ForcePasswordChangeCommandHandler` requires tenant-host context, so a forced change that starts from a base-domain login gets a 401 there.
- **Session management is for administrators only**: users cannot list or revoke their own sessions, and platform-admin sessions cannot be listed at all.
- **`PermissionVersionMiddleware` scope**: explicitly bypasses normal tenant cookie sessions; only guards a non-browser `perm_ver`-claim contract that isn't otherwise documented as built yet.
- **Missing tests observed**: no frontend test found exercising the full login → legal-consent → session-exchange → dashboard chain end-to-end (only unit specs per file); backend has strong architecture-test coverage for the login retirement/tenant-isolation guarantees but no test was found covering the base-domain `force-change-password` gap above.
- **Correlation-ID generation**: frontend `correlation.interceptor.ts` builds its UUID manually via `Math.random()` rather than `crypto.randomUUID()` — not a security-critical value, but non-standard.

## 13. Authentication Working Summary

ONEVO authenticates browsers purely through backend-controlled, database-backed
cookie sessions — never JWTs or client-stored tokens. A base-domain login
validates credentials (with timing-safe multi-tenant candidate checking),
clears MFA/legal-acceptance gates, then hands the browser to the correct
tenant subdomain via a short-lived one-time code so that session and CSRF
cookies can be set on the right host. Every subsequent request revalidates
the session and takes permissions from the database (cached for at most 30 seconds) — nothing about
authorization is cached in the cookie itself. CSRF is enforced by hashing a
mirrored header value against a claim on that same session, not a simple
cookie/header string match. Logout and password reset revoke the underlying
DB session record, not just the cookie. The design is deliberately mid-migration
away from tenant-host password login and an older JWT/refresh-token model,
with architecture tests actively guarding against regressions to the retired
flow; the unused refresh-token table and the base-domain forced password change
remain as known, unresolved technical debt.

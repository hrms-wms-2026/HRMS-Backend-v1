# ONEVO Backend Architecture Document

> Last checked against the code: 2026-12-23 (`development` at `fe4efaf76`). Sections that state targets or rules describe what is required; where the code differs, the text says so.

## 1. Introduction

ONEVO backend is designed as a production-ready, multi-tenant SaaS backend for HRMS and Work Management modules. The architecture must protect tenant isolation, security, privacy, maintainability, and long-term scalability while keeping the development model clear for the backend team.

This document explains what the backend architecture is, how requests flow through the system, how code must be placed, how non-functional requirements are handled, how the system is tested, and how production operations such as deployment, monitoring, and disaster recovery should work.

### 1.1 Goals

- Keep controllers thin and business logic inside application use cases.
- Keep Domain independent from API, Infrastructure, and external providers.
- Enforce tenant isolation at multiple levels, not only at the UI.
- Support secure authentication, authorization, CSRF protection, and session control.
- Provide a clear folder structure for new features and subfeatures.
- Define production-level NFRs for performance, security, availability, reliability, privacy, deployment, monitoring, and disaster recovery.
- Make the backend easy to review, test, extend, and operate.

### 1.2 Technology Stack

| Area | Technology / Approach |
|---|---|
| Backend framework | ASP.NET Core Web API on .NET 10 |
| Architecture | Clean Architecture, CQRS, MediatR |
| Database | SQL Server (moved from PostgreSQL on 2026-11-07) |
| ORM / DB driver | EF Core 10 with the SQL Server provider, snake_case names |
| Tenant isolation | Host tenant resolution, application tenant context, EF filters, SQL Server row-level security (RLS) |
| Authentication | Tenant secure cookies, admin secure cookies; JWT bearer for the tray app and its service |
| Authorization | Server-side roles, policies, permissions, and tenant/business scope checks |
| Validation | FluentValidation |
| Logging and telemetry | Serilog with correlation ID; OpenTelemetry traces and metrics (`docs/deployment/observability.md`) |
| API documentation | OpenAPI documents generated at build time and committed in `docs/api/openapi`. There is no Swagger UI and no runtime OpenAPI endpoint |
| Cache and shared state | In-memory cache; optional Redis (`Redis:ConnectionString`) for state shared between instances |
| Object storage | Cloudflare R2 for private files and documents |
| Email | Resend, SendGrid or Brevo, chosen from the platform's service keys |
| Meetings and calendars | Google Calendar, Microsoft Graph (Outlook, Teams), Zoom |
| Realtime | SignalR hubs: `/hubs/inbox` (InboxHub), `/hubs/agent-commands` (AgentCommandsHub) |
| Background processing | Hosted `BackgroundService` jobs, including `OutboxProcessor` and scheduled jobs (calendar sync/reminders, leave credit, project monitor, attendance/wellness/location rules, Teams/Zoom attendance sync) |
| Payments | Stripe (webhooks verified with the `Stripe-Signature` header) |
| Identity verification | AWS Rekognition + STS |
| Testing | Unit tests, integration tests, architecture tests, Testcontainers for SQL Server |
| CI/CD | GitHub Actions: build + unit + architecture tests (blocking); integration tests (non-blocking); App Service deployment (see §6.1) |

### 1.3 Main Architecture Decision

ONEVO backend uses **Clean Architecture with CQRS through MediatR**.

```text
HTTP Request
  -> ONEVO.Api middleware
  -> Tenant/Auth/Security checks
  -> Controller
  -> MediatR Command or Query
  -> Application pipeline behaviors
  -> Application handler
  -> Application-owned interface
  -> Infrastructure implementation
  -> EF Core/SQL Server or external dependency
  -> Result/DTO
  -> HTTP response
```

Every backend change must fit into this flow. If a new feature cannot be placed cleanly into this flow, the design is incomplete and must be reviewed before implementation.

---

## 2. Functional Requirements

### 2.1 Modules

ONEVO backend is organized into layers and feature/subfeature folders. New work must reuse an existing feature/subfeature when the capability belongs there.

#### 2.1.1 ONEVO.Api

`ONEVO.Api` is the HTTP boundary.

**Responsible for:**

- App startup and dependency registration.
- Middleware pipeline ordering.
- HTTP routing and versioned endpoints.
- Request and response translation.
- Authentication and authorization enforcement.
- Tenant, admin, and system route enforcement.
- CSRF protection.
- Rate limiting.
- Build-time OpenAPI documents.
- Health check endpoints.

**Not responsible for:**

- Business workflow decisions.
- Database access.
- Entity persistence.
- Cross-feature orchestration outside HTTP concerns.

**Canonical folder structure:**

```text
src/ONEVO.Api/
  Auth/
  Configuration/
  Contracts/
    {Feature}/
      {SubFeature}/
  Controllers/
    Admin/
      {Feature}/
        {SubFeature}/
    Tenant/
      {Feature}/
        {SubFeature}/
    Public/
    Webhooks/
  Dashboard/
  Errors/
  Extensions/
  Filters/
  Hubs/
  Middleware/
  Properties/
  RateLimiting/
  Program.cs
```

Folder purpose:

| Folder | Why it exists |
|---|---|
| `Auth/` | Cookie names, authorization policy definitions and the fallback authentication scheme. |
| `Configuration/` | API-specific configuration models and setup helpers live here. |
| `Contracts/` | The API's own HTTP-boundary request and response models — see §2.1.1.1 View Model Convention below. |
| `Controllers/Admin/` | Platform/admin endpoints live here. These endpoints use `/admin/v1/...` routes and admin policies. |
| `Controllers/Tenant/` | Tenant/customer endpoints. These use `/api/v1/...` routes and tenant policies. |
| `Controllers/Public/` | Endpoints called without a session, such as OAuth provider callbacks. Each is `[AllowAnonymous]` and authenticates by other means (see §4.2.1). |
| `Controllers/Webhooks/` | Inbound provider webhooks (Stripe), authenticated by request signature. |
| `Dashboard/` | API-side wiring for the customizable dashboard widgets. |
| `Errors/` | Problem `type` values (`ProblemTypes`) and error-response helpers. |
| `Extensions/` | Startup registrations are grouped here, such as authentication, authorization, CORS and rate limiting. This keeps `Program.cs` small. |
| `Filters/` | Controller/action-level HTTP checks live here when middleware is too broad for the rule. |
| `Hubs/` | SignalR hubs (`InboxHub`, `AgentCommandsHub`). |
| `Middleware/` | Request pipeline checks live here, such as exception handling, correlation ID, tenant resolution, CSRF, rate limiting, permission version checks, and tenant enforcement. |
| `Properties/` | ASP.NET launch/runtime project properties live here. |
| `RateLimiting/` | The global API rate limiter: partitions, limits and database overrides (see §4.5). |
| `Program.cs` | API host startup, middleware ordering, dependency registration, and endpoint mapping live here. |

#### 2.1.1.1 View Model Convention

`Contracts/` holds both request models (already established) and **response view models** (added 2026-08-03). A controller action must never serialize an Application-layer response DTO (anything from `ONEVO.Application.Features.*.DTOs.Responses`) directly to the client — it maps that DTO into a view model defined under `Contracts/{Feature}/{SubFeature}/` first.

Rules:
- View model type names end in `ViewModel` (e.g. `ProjectViewModel`, `AuthSessionViewModel`) — this is what disambiguates them from same-shaped Application DTOs that sometimes have a name ending in `Response`/`Dto` (e.g. `LegalEntityGeneralSettingsResponse`, `ProjectCreationResponse` are Application types despite the name, not Contracts types).
- Mapping lives in a static `{Feature}ViewModelMapper` class under `Contracts/{Feature}/`, as extension methods named `ToViewModel()` — one overload per Application DTO being converted. Controllers call `result.Value.ToViewModel()`, never construct a view model inline.
- **A retrofit must not change the JSON actually sent over the wire.** When adding a view model for an endpoint that previously serialized the Application DTO directly, the new view model must reproduce the exact same property names, `JsonPropertyName` values, casing, and nesting the endpoint already emits — this is a structural relocation (separating the API boundary's contract from the Application layer's internal shape), not a wire-format change. A deliberate wire-format change is a separate, explicitly-scoped decision.
- This was retrofitted incrementally starting 2026-08-03 (Work Management's `ProjectsController` and the shared tenant Auth session-response path via `TenantAuthResponseWriter`) — most existing tenant controllers still return Application DTOs directly and are queued for the same treatment; see `docs/superpowers/plans/` for the tracking plan. Do not treat "some controllers already do this" as optional for new work — new controllers/actions always get a view model from the start.

Current code note (2026-12-23): controllers live only under `Controllers/Admin`, `Controllers/Tenant`, `Controllers/Public` and `Controllers/Webhooks`. Admin controllers are grouped under `Controllers/Admin/DevPlatform/{SubFeature}/`.

Controller rules:
- Use `[ApiController]`.
- Use versioned routes such as `/api/v1/...` and `/admin/v1/...`.
- Admin controllers must live under `Controllers/Admin/{Feature}/{SubFeature}/`.
- Tenant (customer) controllers must live under `Controllers/Tenant/{Feature}/{SubFeature}/`.
- Admin routes use `/admin/v1/...`.
- Customer routes use `/api/v1/...`.
- Accept request DTOs or route/query parameters.
- Create a command or query.
- Call `await _mediator.Send(...)`.
- Convert `Result` into the correct HTTP response.
- Keep permission requirements visible through policy attributes or permission filters.
- Do not inject or use `ApplicationDbContext` inside controllers.

#### 2.1.2 ONEVO.Application

`ONEVO.Application` is the use-case layer. Most business behavior belongs here.

**Responsible for:**

- Commands and command handlers.
- Queries and query handlers.
- FluentValidation validators.
- DTOs.
- Mappers.
- Pure application helpers.
- Repository interfaces.
- Service interfaces.
- MediatR pipeline behaviors.
- Application-level security rules.

**Not responsible for:**

- EF Core implementation.
- HTTP middleware.
- Concrete email, payment, storage, or external providers.
- Database migrations.
- ASP.NET-specific request handling.

**Canonical folder structure:**

```text
src/ONEVO.Application/
  Common/
    Auditing/
    Authorization/        (PermissionCatalog)
    Behaviors/
    Configuration/
    Constants/
    Exceptions/
    Helpers/              (shared pure helpers, e.g. RichTextRules, DeterministicGuid)
    Json/
    Models/
    Observability/
    RepositoryInterfaces/
    Security/
    ServiceInterfaces/
    Services/
    Tenancy/
    Validation/
  Features/
    {Feature}/
      {SubFeature}/
        Commands/
          {UseCase}/
        Queries/
          {UseCase}/
        DTOs/
          Requests/
          Responses/
        Mappers/
        Helpers/
        RepositoryInterfaces/
        ServiceInterfaces/
  DependencyInjection.cs
```

Folder purpose:

| Folder | Why it exists |
|---|---|
| `Common/Behaviors/` | MediatR pipeline behaviors live here. See §3.2 for the list and order. |
| `Common/Authorization/` | `PermissionCatalog`: the tenant permission codes, their modules and lifecycle. |
| `Common/Auditing/` | Contracts for the audit pipeline behavior. |
| `Common/Exceptions/` | Shared application exceptions live here. |
| `Common/Models/` | Shared application models live here, such as result/auth/session-related models. |
| `Common/RepositoryInterfaces/` | Shared repository contracts live here. Application defines the contract; Infrastructure implements it. |
| `Common/Security/` | Application-level security contracts/rules live here when they are not tied to ASP.NET or EF implementation. |
| `Common/ServiceInterfaces/` | Shared service contracts live here for email, auth, encryption, tenant context, and other system services. |
| `Features/{Feature}/{SubFeature}/Commands/` | Mutating use cases live here, such as create, update, delete, login, logout, assign, approve, or revoke. |
| `Features/{Feature}/{SubFeature}/Queries/` | Read-only use cases live here. Queries must not change database state. |
| `DTOs/Requests/` | Request objects used by API/application use cases live here. |
| `DTOs/Responses/` | Response objects returned to API clients live here. |
| `Mappers/` | Entity-to-DTO or result mapping lives here so handlers stay focused on use-case flow. |
| `Helpers/` | Pure reusable application logic lives here. It must not contain EF, HTTP, or provider code. |
| `RepositoryInterfaces/` | Feature-specific data access contracts live here. |
| `ServiceInterfaces/` | Feature-specific system/external service contracts live here. |
| `DependencyInjection.cs` | Application services, MediatR, validators, and pipeline behaviors are registered here. |

Application rules:
- Commands mutate state and may call `IUnitOfWork.SaveChangesAsync`.
- Queries are read-only and must not mutate state.
- Queries should return DTOs, not tracked EF entities.
- Repeated or non-trivial mapping belongs in `Mappers/`.
- Helpers must be pure calculations or reusable logic only.
- Repository and service contracts are owned by Application and implemented in Infrastructure.

#### 2.1.3 ONEVO.Domain

`ONEVO.Domain` contains the business model.

**Responsible for:**

- Entities.
- Domain events.
- Domain errors/exceptions.
- Base entity types.
- Tenant-owned entity markers.

**Not responsible for:**

- EF Core configuration.
- Repository implementation.
- HTTP concerns.
- External providers.
- Application DTOs.

**Canonical folder structure:**

```text
src/ONEVO.Domain/
  Common/
  Errors/
  Features/
    {Feature}/
      {SubFeature}/
        Entities/
        Events/
  Lookups/
```

Folder purpose:

| Folder | Why it exists |
|---|---|
| `Common/` | Shared domain primitives live here. The current backend uses this for `BaseEntity`, `IDomainEvent`, and `ITenantOwnedEntity`. |
| `Errors/` | Domain/business error definitions live here. |
| `Features/{Feature}/{SubFeature}/Entities/` | Business entities live here, grouped by feature and subfeature. |
| `Features/{Feature}/{SubFeature}/Events/` | Domain events live here when a business action needs a domain-level event. |
| `Lookups/` | Shared lookup/master data domain objects live here. |

Domain rules:
- Domain must not reference Application, Infrastructure, or API.
- Tenant-scoped entities must be reviewed for `ITenantOwnedEntity`.
- Domain exceptions should represent business rule violations, not infrastructure failures.

#### 2.1.4 ONEVO.Infrastructure

`ONEVO.Infrastructure` implements persistence and external integrations.

**Responsible for:**

- `ApplicationDbContext`.
- EF Core configurations and migrations.
- Repository implementations.
- Unit of Work implementation.
- Identity, token, and session implementations.
- Email, payment, storage, and external service adapters.
- Security implementations.
- Cache implementation.
- Seeders.
- Health check dependency registrations.

**Not responsible for:**

- API endpoint definitions.
- Business use-case orchestration.
- Controller behavior.

**Canonical folder structure:**

```text
src/ONEVO.Infrastructure/
  Configuration/
  ExternalServices/
    Calendar/
    Email/
    GitHub/
    Messaging/
    Storage/
  Identity/
  Migrations/
  Observability/
  Persistence/
    Configurations/
      {Feature}/
        {SubFeature}/
    Integrity/
    Interceptors/
    Repositories/
      {Feature}/
        {SubFeature}/
    Rls/
    Seeders/
    SqlServer/
  Registration/
  Security/
  Services/
    {Feature}/
      {SubFeature}/
  SharedState/
  DependencyInjection.cs
```

Folder purpose:

| Folder | Why it exists |
|---|---|
| `SharedState/` | Attempt counters and other state shared between instances: Redis when configured, in-process otherwise. |
| `Observability/` | OpenTelemetry and health-check support. |
| `Registration/` | Dependency registration, one file per area, called from `DependencyInjection.cs`. |
| `Configuration/` | Infrastructure-specific options and configuration classes live here. |
| `ExternalServices/` | Third-party provider adapters live here, such as email, storage, payment, calendar, messaging, or Teams integrations. |
| `Identity/` | Authentication implementation details live here, such as session/token handling, password hashing, MFA, current user, and external identity validation. |
| `Migrations/` | EF Core database migration files live here. Schema changes must be tracked here. |
| `Persistence/Configurations/` | EF Core entity mapping, table names, relationships, constraints, and indexes live here. This keeps database mapping outside Domain entities. |
| `Persistence/Interceptors/` | EF Core/database interceptors live here for cross-cutting persistence behavior. The current backend uses this for audit fields, soft delete, domain event dispatch, meeting integrity, session-ticket cache eviction, and the tenant session context for RLS. |
| `Persistence/Rls/` | `RlsTableRegistry` and `RlsSql`: which tables have row-level security and the T-SQL behind it (see §3.3.1). |
| `Persistence/SqlServer/` | SQL Server provider conventions, such as the `rowversion` token. |
| `Persistence/Repositories/` | EF Core repository implementations live here. These implement Application repository interfaces. |
| `Persistence/Seeders/` | Default or initial data seeding logic lives here. |
| `Security/` | Infrastructure security implementations live here, such as encryption and security helper implementations. |
| `Services/` | Infrastructure implementations of Application service interfaces live here. |
| `DependencyInjection.cs` | Entry point for registration; it calls the files in `Registration/`. |

Infrastructure rules:
- Repository implementations go under `Persistence/Repositories/{Feature}/{SubFeature}`.
- EF configurations go under `Persistence/Configurations/{Feature}/{SubFeature}`.
- Non-EF feature service implementations go under `Services/{Feature}/{SubFeature}`.
- External provider adapters go under `ExternalServices/{ProviderArea}`.
- Raw SQL touching tenant-owned data must be reviewed for tenant filtering and RLS behavior.

### 2.2 API Specifications

- Public APIs must be versioned.
- Prefer URL-based versioning:

```text
/api/v1/...
/api/v2/...
/admin/v1/...
```

- Breaking changes require a new API version.
- Existing API versions must have a support window.
- Minimum support window target is 12 months.
- Deprecation notice target is at least 90 days.
- API contracts are documented by the build-time OpenAPI documents in `docs/api/openapi`; CI fails when they are out of date.

Admin and customer APIs must be separated:

| API area | Route pattern | Auth scheme | Policy |
|---|---|---|---|
| Customer API | `/api/v1/...` | `TenantScheme` | `TenantPolicy` |
| Admin API | `/admin/v1/...` | `AdminScheme` | `AdminPolicy`; `AdminMfaEnrollmentPolicy` for the few MFA-setup and session endpoints |
| Tray app API | tray endpoints under `/api/v1/...` | `TrayDeviceScheme` (JWT) | `TrayDevicePolicy` |

Rules:

- Customer users access customer APIs through secure session/cookie authentication.
- Admin users access admin APIs through secure session/cookie authentication.
- Tenant host must not access admin routes.
- Admin host must not access customer API routes.
- Tenant token `tenant_id` must match the resolved request host tenant.

### 2.3 Error Handling

All errors must use structured responses with correlation IDs. Stack traces must not be leaked to clients.

Required error shape:

```json
{
  "type": "urn:crownus:error:example",
  "title": "Error title",
  "status": 400,
  "detail": "Human-readable detail",
  "correlationId": "..."
}
```

The `type` value comes from `ProblemTypes.For(...)` (`src/ONEVO.Api/Errors`). The web app matches some of them exactly, such as `urn:crownus:error:csrf` and `urn:crownus:error:concurrency-conflict`.

Validation failures must include field-level details. Business rule failures must return clear domain/application errors. Unexpected failures must return safe generic messages.

---

## 3. Development Architecture

### 3.1 Layer Structure

```text
Client / Browser / Admin Console
        |
        v
ONEVO.Api
HTTP host, controllers, middleware, auth, CORS, rate limiting, health endpoints
        |
        v
ONEVO.Application
Use cases, commands, queries, handlers, validators, DTOs, mappers, interfaces
        |
        v
ONEVO.Infrastructure
EF Core, SQL Server, repositories, identity, security, external service adapters
        |
        v
ONEVO.Domain
Entities, domain contracts, shared domain primitives
```

Dependency direction:

```text
ONEVO.Api
  -> ONEVO.Application
  -> ONEVO.Domain

ONEVO.Infrastructure
  -> ONEVO.Application
  -> ONEVO.Domain
```

Rules:

- Domain must not reference Application, Infrastructure, or API.
- Application must not reference Infrastructure implementations.
- Application owns repository and service interfaces.
- Infrastructure implements Application interfaces.
- API calls business use cases through MediatR.
- Controllers must not contain business workflows.
- Handlers must not depend on controllers, middleware, or `HttpContext`.

### 3.2 Request Processing Pattern

Current request flow (order as registered in `src/ONEVO.Api/Program.cs`, verified 2026-12-23):

```text
1. Client sends request
2. ONEVO.Api receives request
3. Forwarded headers (trusted proxies only)
4. ExceptionHandlerMiddleware
5. CorrelationIdMiddleware
6. SecurityHeadersMiddleware
7. HSTS outside Development
8. Serilog request logging
9. HTTPS redirection outside Development
10. SPA hosting (only when Hosting:ServeSpas is on)
11. CORS ("AllowFrontend")
12. Routing
13. RequestBodySizeLimitMiddleware
14. Pre-authentication rate limiting (per IP)
15. HostTenantResolutionMiddleware
16. AuthRateLimitingMiddleware
17. Authentication
18. Global rate limiter (per user, device and tenant)
19. CsrfProtectionMiddleware
20. TenantEnforcementMiddleware
21. RequestDbConnectionMiddleware
22. Web activity tracking
23. TrayPresenceEnforcementMiddleware
24. PermissionVersionMiddleware
25. Authorization
26. Controller action (or SignalR hub, or /health endpoints)
27. IMediator.Send(...)
28. MediatR behaviors
29. Command/Query handler
30. Application interface
31. Infrastructure implementation
32. EF Core / SQL Server / external service
33. Result/DTO returned
34. HTTP response returned
```

MediatR pipeline (registration order in `ONEVO.Application` DI):

```text
Controller
  -> IMediator.Send(command/query)
    -> UnhandledExceptionBehavior
    -> AdminTenantContextBehavior
    -> ValidationBehavior
    -> RateLimitReloadBehavior
    -> AuditingBehavior
    -> LoggingBehavior
    -> PerformanceBehavior
    -> Handler
```

Every behavior passes the request's `CancellationToken` on with `next(ct)`.

| Behavior | Required purpose |
|---|---|
| UnhandledExceptionBehavior | Log unexpected use-case errors and allow API middleware to shape the response |
| AdminTenantContextBehavior | Switch the tenant context to admin mode for requests authenticated by the Dev Platform admin cookie, so admin handlers can reach RLS-protected rows without depending on the request host |
| ValidationBehavior | Run FluentValidation before handlers |
| RateLimitReloadBehavior | Reload the rate limit overrides after a command that changes them |
| AuditingBehavior | Write a `platform_audit_logs` row for audited admin commands |
| LoggingBehavior | Log request execution with user and tenant context |
| PerformanceBehavior | Warn on slow application requests |

### 3.3 Tenant Isolation Pattern

Tenant isolation must be layered. ONEVO must not rely on only one layer.

```text
Host / Subdomain
  -> HostTenantResolutionMiddleware
  -> TenantContextAccessor
  -> TenantEnforcementMiddleware
  -> Session/Auth tenant claim check
  -> Application handlers use current tenant
  -> EF Core query filter on ITenantOwnedEntity
  -> TenantRlsInterceptor sets SESSION_CONTEXT on the connection
  -> SQL Server security policy enforces the tenant_id boundary
```

Tenant context modes:

| Mode | Meaning |
|---|---|
| tenant | Tenant API request. Tenant data must be scoped |
| admin | Platform/admin context. Admin routes are allowed |
| system | Root/system host context |

`Tenancy:Mode` = `SingleHost` (test environments only) resolves the tenant from the `X-Crownus-Tenant` header instead of the host name.

Rules:

- Tenant APIs must run under tenant context.
- Admin APIs must run under admin context.
- Tenant host must not access admin routes.
- Admin host must not access customer API routes.
- Tenant authenticated requests must match the resolved host tenant.
- Tenant-owned entities must implement `ITenantOwnedEntity`.
- Raw SQL must preserve tenant boundaries.

#### 3.3.1 RLS Policy Coverage Convention (mandatory)

Every migration that creates a table for an entity implementing `ITenantOwnedEntity` must create its SQL Server security policy **in the same migration**, and the table must be listed in `RlsTableRegistry` (`src/ONEVO.Infrastructure/Persistence/Rls/`):

1. Add the table to `RlsTableRegistry.AddedAfterBaseline` with its predicate. Never add to the baseline list: the baseline migration runs before new tables exist on a fresh database.
2. Call `RlsSql.CreatePolicy` for it in the migration, after `CreateTable`:

```csharp
migrationBuilder.Sql(RlsSql.CreatePolicy("your_new_table", RlsPredicate.Tenant));
```

The policy (`rls.policy_<table>`) has a FILTER predicate for reads and BLOCK predicates for insert, update and delete.

| Predicate | Who sees a row |
|---|---|
| `Tenant` (the normal choice) | Admin mode, or tenant mode with a matching `tenant_id` |
| `TenantOrSystem` | As `Tenant`, plus system mode (for example anonymous tray activation) |
| `TenantStrict` | A matching `tenant_id` only, no admin exception |
| `Sessions` | As `Tenant`, plus a read by the session key being looked up |
| `Users` | As `Tenant`, plus reads by the locked login lookup procedures |
| `PlatformShared` | Tables with a nullable `tenant_id` written by anonymous paths; a tenant can insert an unowned row but never read it back |

Rules:

- The predicates read `SESSION_CONTEXT`, which `TenantRlsInterceptor` sets. They fail closed: no context means no rows.
- Unlike PostgreSQL, SQL Server applies the policy to every login, `sa` included. A `COUNT(*)` without a session context returns 0.
- To change `tenant_id` on a table, drop the policy (`RlsSql.DropPolicy`), alter the table and create the policy again in the same migration.
- `TenantIsolationArchitectureTests` enforces this without a live database: `EveryTenantOwnedEntityTable_HasRlsPolicyCoverage` compares the model with `RlsTableRegistry`, and `MigrationsCreatingATenantTable_CreateItsPolicy` checks the migration. Run `dotnet test tests/ONEVO.Tests.Architecture` before adding the migration to a PR.
- The older PostgreSQL convention (a `TenantTables` array with `CREATE POLICY tenant_isolation`) ended with the move to SQL Server on 2026-11-07. Do not copy it from old plans.

### 3.4 Authentication and Authorization

#### Tenant User Authentication

Tenant users use secure cookies.

```text
Login request
  -> tenant resolved from host
  -> email/password validated
  -> optional MFA challenge
  -> ASP.NET Core Cookie Authentication signs in the user
  -> database-backed session state is created through ITicketStore
  -> crownus_session HttpOnly cookie set
  -> crownus_csrf readable cookie set
```

Implementation mechanism: browser authentication uses ASP.NET Core Cookie Authentication with `ITicketStore`. The cookie is protected by ASP.NET Core's cookie/data-protection system and acts as opaque session material. The authoritative session record remains server-side in the database.

**Verified end-to-end flow (code-verified, see `docs/superpowers/workflow/authentication.md`):**

Tenant browser login is base-domain credential-first, not tenant-host password login:

```text
1. Browser submits email/password to the base/system host: POST /api/v1/auth/login
2. BaseLoginCommandHandler fetches all tenant/user candidates for that email across
   every tenant and verifies the password with a fixed-work-factor timing-safe check
   (always exactly 8 BCrypt comparisons, padded with a dummy hash)
3. Zero/overflow matches -> generic 401 (enumeration-safe)
   Multiple matches (2-8) -> workspace-selection challenge (5-minute, single-use)
   Exactly one match -> LoginContinuationService.ContinueAsync
4. Continuation order: must_change_password -> MFA challenge (if verified TOTP exists)
   -> legal-acceptance gate -> finalize
5. Finalization is explicit, not host-inferred:
     BaseDomainExchange  -> issues a 2-minute opaque one-time exchange code, no cookie set yet
     TenantHostDirect    -> sets the real crownus_session/crownus_csrf cookies immediately
6. Browser follows continue_url to the tenant subdomain's /auth/continue?code=...
   -> POST /api/v1/auth/session-exchange consumes the code and finally sets
      crownus_session + crownus_csrf on the correct tenant host
```

Session lifecycle values (tenant `sessions` table and admin `platform_user_sessions`, same policy for both): `SessionPolicy`: a 30-day sliding window and an absolute lifetime of 3650 days, which is effectively no cap. Revocation is a database flag (`IsRevoked=true`). The built ticket, with its claims, may be reused from an in-process cache for up to 30 seconds (`Auth:SessionTicketCache`); role, permission and session changes evict it.

Rules:

- Tenant web auth uses HttpOnly secure session cookies.
- Admin web auth uses separate HttpOnly secure admin/platform session cookies.
- Tenant/admin frontend JSON responses must not contain accessToken, refreshToken, jwt, tokenType, or bearer token fields.
- Session cookies must be HttpOnly.
- CSRF token may be frontend-readable only so the frontend can send X-CSRF-Token.
- CSRF token must be bound to the server-side session or otherwise validated against server-side session state.
- JWTs are allowed only for separately documented non-browser device/agent/IDE/API-token flows. They are not used for tenant/admin browser sessions.
- Browser session renewal is handled by ASP.NET Core Cookie Authentication sliding expiration and the database-backed `ITicketStore` session store. The frontend does not call a refresh endpoint and never receives token renewal material.
- Passwords must be hashed with BCrypt or a reviewed stronger replacement.
- MFA state must come from MFA records, not a loose user profile flag.

#### Admin Authentication

Admin users use secure cookies through the `AdminScheme`. Admin authentication must create an admin session and set secure admin cookies.

| Policy | Requirement |
|---|---|
| AdminPolicy | Authenticated admin with a `platform_role` claim and confirmed MFA |
| AdminMfaEnrollmentPolicy | Authenticated admin with a `platform_role` claim; used only by MFA setup, `me` and logout, so a new admin can enroll |

What an admin may do is decided by `[RequirePlatformPermission]`, not by role name.

Authorization rules:

- Do not authorize based on frontend state.
- Do not rely only on profile fields for roles.
- Roles and permissions must be checked server-side.
- Tenant-facing permission checks should use permission claims/resolver patterns.

#### Permission Handling

Permission handling is defined in `permission-handling.md` and must be followed by backend features.

Purpose:

- The backend must make the final permission decision.
- Frontend button visibility is only for user experience.
- Hidden buttons must never be treated as security.
- Protected APIs must return `403 Forbidden` when the authenticated user does not have the required permission.
- APIs must return `401 Unauthorized` when the user is not authenticated or the session is expired.

Permission flow:

```text
API request
  -> resolve tenant or admin context
  -> validate tenant if tenant user request
  -> set tenant context
  -> authenticate user/admin using secure cookie session
  -> validate CSRF token where required
  -> apply tenant isolation and SQL Server RLS for tenant data
  -> read trusted identity from validated session/claims
  -> resolve tenant user permissions or admin policy
  -> compare required permission/policy
  -> allow or return 403 Forbidden
```

Tenant user permission model:

```text
User
  -> Position
  -> Role
  -> RolePermissions
  -> Permissions
  -> Feature
```

Rules:

- Tenant permission checks must include `tenant_id`.
- Do not find roles, positions, or permissions by ID only when tenant scope is required.
- Correct tenant queries must include the current tenant context.
- Permission resolver must calculate final permissions after tenant, module, role, and permission rules.
- Permissions use the codes in `PermissionCatalog`, in the form `resource:action`, such as `employees:read`. `PermissionCatalogSynchronizer` applies catalog changes at startup and records them in `permission_changes`.
- Each protected endpoint should declare the required permission or policy through authorization policy/filter attributes.
- Admin APIs use `AdminPolicy` plus `[RequirePlatformPermission]`.
- Tenant user cookies and admin cookies must be separate.

Cookie separation:

```text
Tenant browser cookies:
  crownus_session
  crownus_csrf
  crownus_mfa, crownus_legal_pending, crownus_legal_csrf   (during sign-in)
  crownus_last_tenant                                      (hint: last tenant used)

Admin/platform browser cookies:
  admin_session
  admin_csrf
  admin_mfa                                                (during sign-in)
```

Frontend rule:

```text
Frontend:
  -> show or hide actions for user experience
  -> call backend API

Backend:
  -> validate session, CSRF, tenant, RLS, and permission
  -> allow request or return 401/403
```

#### Documented Gaps (verified against code, see `docs/superpowers/workflow/authentication.md` §12)

These are known, unresolved items — not proposed changes:

- The legacy `refresh_tokens` table is only revoked (password reset, account actions) — no path ever issues one. Tray devices use `tray_device_refresh_tokens`.
- `ForcePasswordChangeCommandHandler` works only on a tenant host. A forced password change that starts from a base-domain login cannot be completed there (401).
- Session management covers tenant users only: an administrator can list and revoke a user's sessions and devices (`UserAccountsController`). Users have no such screen for their own sessions, and platform admin sessions have none.

Per [[PROCESS_RULES]] rule 4, this list is sourced from the code-verified report and must be kept in sync with it — update both together if either changes.

### 3.5 Database Architecture

Persistence flow:

```text
Application Handler
  -> Repository/Service Interface
  -> Infrastructure EF Repository/Service
  -> ApplicationDbContext
  -> EF Core Configuration
  -> EF Core SQL Server provider
  -> SQL Server
```

Rules:

- Application defines interfaces.
- Infrastructure implements interfaces.
- `ApplicationDbContext` stays in Infrastructure.
- Database changes require migrations.
- Mutating use cases should call `IUnitOfWork.SaveChangesAsync` once at the end where practical.
- Queries should return DTOs, not tracked EF entities.
- Tenant-owned tables must be covered by tenant query filters and a row-level security policy (§3.3.1).

### 3.6 Outbox Pattern

Some HRMWS actions update database data and also need a side effect, such as sending a notification, revoking access, generating a report, or informing another module. For those workflows, ONEVO must use the Outbox Pattern.

Required cases:

- Employee lifecycle changes that trigger access, payroll, leave, or notification actions.
- Leave, document, and workflow events that trigger notifications or background processing (also expense and payroll events, once those modules exist; neither is built).
- Data export, retention purge, compliance deletion, and integration events.
- Email, notification, calendar, Teams, payment, and future integration events.

Architecture approach:

- The business data change and outbox event are saved in the same database transaction.
- A background worker reads pending outbox events and publishes them.
- Failed events are retried safely.
- Events must not contain secrets, raw tokens, or unnecessary personal data.
- Consumers must handle duplicate delivery safely.

Code-level foundation:

```text
Application command handler
  -> update business data
  -> add outbox event
  -> save transaction once

Background worker
  -> read pending events
  -> publish notification/integration/background action
  -> mark event as published or failed
```

Rule:

- If a committed database change needs an external side effect, the side effect must not be published directly from the controller.

### 3.7 Caching

Caching is used to reduce repeated database reads for stable, read-heavy data. ONEVO uses the in-memory cache by default. When `Redis:ConnectionString` is set, state that must be shared between instances (attempt counters, rate limits, SignalR backplane) goes through Redis.

Caching is not the source of truth. The SQL Server database remains the source of truth.

#### Why We Use Caching

| Purpose | Explanation |
|---|---|
| Reduce repeated database reads | Same stable data can be read many times, so cache avoids repeated database calls. |
| Improve API response time | Read-heavy endpoints can return faster when cached data is available. |
| Support permission checks | Permission, role, and module lookups are used often during authorization. |
| Reduce load during peak usage | Cache helps reduce database pressure for stable lookup and configuration data. |

#### What We Cache

| Data | Why cache it |
|---|---|
| Tenant basic profile/settings | Used often during tenant resolution and request validation. |
| Tenant enabled modules/features | Used for module access and authorization checks. |
| Permission catalog | System permission list changes rarely and is read often. |
| Role/permission lookup result | Used during permission checks; cache with tenant-aware keys and short TTL. |
| Subscription plans/module catalog | Platform-level data that changes rarely. |
| Reference/lookups | Countries, enum-backed statuses, dropdown values, and stable configuration lookups. |

#### What We Do Not Cache

| Data | Reason |
|---|---|
| Passwords | Security risk. |
| Raw tokens or refresh tokens | Must never be exposed or stored in cache. |
| Bank details, NIC/passport, national identifiers | Sensitive PII. |
| Medical, biometric, grievance, or investigation data | Restricted personal data. |
| Payroll/salary details | Confidential and high-risk. |
| Screenshots or verification photos | Sensitive file data; use secure object storage rules. |
| Large employee lists | Use pagination, filtering, and indexing instead. |
| Frequently changing workflow states | Stale cache can cause wrong decisions. |

#### Cache Key Rules

Cache keys must be predictable and tenant-aware.

Examples:

```text
tenant:{tenantId}:settings
tenant:{tenantId}:modules
tenant:{tenantId}:permissions:user:{userId}
tenant:{tenantId}:role:{roleId}:permissions
platform:subscription-plans
platform:permission-catalog
lookup:{tenantId}:job-levels
```

Rules:

- Include `tenantId` for tenant-specific data.
- Use `platform:` prefix only for global platform data.
- Do not include raw secrets, tokens, email addresses, NIC/passport numbers, or other sensitive values in cache keys.
- User-specific permission cache must include both tenant and user identity.
- Cache key format must be consistent across features.

#### Cache Expiry and Invalidation

Cache must expire automatically and must also be invalidated when related data changes.

Suggested TTL:

| Data | Suggested TTL |
|---|---:|
| Tenant settings | 5-15 minutes |
| Tenant enabled modules/features | 5-15 minutes |
| User permission result | 2-5 minutes |
| Role permission result | 5-15 minutes |
| Permission catalog | 30-60 minutes |
| Subscription plans/module catalog | 30-60 minutes |
| Reference/lookups | 30-60 minutes |

Invalidation rules:

- When tenant settings change, clear `tenant:{tenantId}:settings`.
- When tenant modules/subscription changes, clear `tenant:{tenantId}:modules`.
- When role permissions change, clear role and affected user permission cache.
- When user position/role changes, clear that user's permission cache.
- When platform permission catalog changes, clear `platform:permission-catalog`.
- When lookup data changes, clear the related lookup cache.

#### Code-Level Foundation

```text
Application handler/query
  -> check cache using tenant-aware key
  -> if cache hit, return cached DTO/result
  -> if cache miss, read from repository/database
  -> store safe result in cache with TTL
  -> return result
```

Rules:

- Cache DTOs/read models, not tracked EF entities.
- Cache only data that is safe to reuse.
- Do not use cache to bypass authorization or tenant isolation.
- Permission cache must still be scoped by tenant and user.
- In-memory cache is acceptable for early/single-instance deployment.

### 3.8 New Feature Build Checklist

1. Identify `{Feature}` and `{SubFeature}`.
2. Confirm whether Domain entity/event/lookup is needed.
3. Add Application command/query folders.
4. Add request/response DTOs.
5. Add validators for non-trivial input.
6. Add handlers.
7. Add mappers for repeated or non-trivial mapping.
8. Add repository/service interfaces only when needed.
9. Add Infrastructure implementations under matching feature/subfeature path.
10. Add EF configurations and migrations for schema changes. If the new/changed entity implements `ITenantOwnedEntity`, add it to `RlsTableRegistry` and call `RlsSql.CreatePolicy` in the same migration — see §3.3.1. Update `phase1-table-inventory.md` too.
11. Add or update controller endpoints.
12. Add authorization policy or permission filter.
13. Check tenant context and tenant isolation.
14. Check error response behavior.
15. Add rate limiting, health/readiness, idempotency, or file rules when relevant.
16. Add unit tests.
17. Add integration tests if API, DB, auth, tenant, file, or idempotency behavior is involved.
18. Commit the regenerated `docs/api/openapi` documents when endpoint behavior changes.

---

## 4. Non Functional Requirements

### 4.1 Performance

Targets:

| Metric | Target |
|---|---:|
| p50 latency | <= 150 ms |
| p95 latency | <= 400 ms |
| p99 latency | <= 800 ms |
| Warm-cache end-to-end interaction | <= 1.5 s p95 |

Rules:

- Use async database and external service calls.
- Avoid N+1 database queries.
- Add indexes for new query patterns.
- Use pagination for list endpoints.
- Cache read-heavy stable data where appropriate.
- Use background jobs for long-running operations.
- Use read replicas later for reporting/read-heavy queries only when primary DB read load becomes a bottleneck.

### 4.2 Security

Rules:

- HTTPS only in production.
- TLS 1.2 or later.
- HSTS enabled in production.
- CORS must use allow-listed frontend domains.
- Add security headers such as Content-Security-Policy, X-Frame-Options, and Referrer-Policy.
- Do not log secrets, raw tokens, payment data, or excessive PII.
- Log access to sensitive audit/security logs.

#### 4.2.1 Endpoint authorization is explicit

A global fallback policy denies by default: an endpoint with no authorization attribute requires a signed-in tenant user, admin or tray device (`AuthorizationExtensions.BuildFallbackPolicy`). It is a safety net, not a declaration. Every action must still say what it needs, and `ControllerAuthorizationCoverageArchitectureTests` enforces it:

- `[Authorize(Policy = "TenantPolicy")]` or `[Authorize(Policy = "AdminPolicy")]` at class or action level, plus `[RequirePermission]` / `[RequirePlatformPermission]` where a permission gates the action. Work Management endpoints mostly authorize inside the handler (project/milestone membership through `ITaskAccessResolver` and similar), returning `Forbidden` when the caller has no access.
- Public endpoints carry an explicit `[AllowAnonymous]` and authenticate some other way: Stripe webhooks by signature, the tray release ingest by a constant-time `X-Release-Token` check, OAuth callbacks by a data-protected, expiring `state`.
- `pwsh ../dev-env/scripts/find-unauthorized-endpoints.ps1 backend` lists any action with no authorization attribute at all; the expected result is zero.

#### 4.2.2 User-authored rich text

Chat messages, task descriptions and task comments are HTML. `RichTextRules.HasActiveContent` (`ONEVO.Application/Common/Helpers`) rejects script-capable tags, inline event handlers and script/data URLs on write, so active content is never stored. The frontend also sanitizes with DOMPurify before writing stored HTML into its editor, because `innerHTML` bypasses Angular's sanitizer. Any new rich-text field must use the same write-side check.

### 4.3 Scalability

Capacity targets:

| Scenario | Concurrent users | Sustained traffic | Burst traffic |
|---|---:|---:|---:|
| Baseline | 200 | 10 req/s | 30 req/s |
| Peak | 2,000 | 50 req/s | 150 req/s |

Architecture approach:

- API instances must be stateless for horizontal scaling.
- Use async database and external dependency calls.
- Use pagination for all list endpoints.
- Use tenant-aware caching for stable read-heavy data.
- Use background jobs for payroll, imports, exports, reports, and retention cleanup.
- Use database connection pooling with explicit production sizing.
- Use read replicas only for reporting/read-heavy queries when primary DB read load becomes a bottleneck.

### 4.4 Availability

Target: production API availability is **99.9% per month**, unless a stricter customer contract applies.

Architecture approach:

- Run API instances behind a load balancer or platform router.
- Keep `/health` for lightweight liveness.
- Keep `/health/ready` for dependency readiness.
- Use logs and health checks to monitor availability and errors.
- Planned maintenance must be announced at least 48 hours before the maintenance window when customer impact is expected.
- Dependency failures must return structured error responses with correlation IDs.

### 4.5 Reliability and Resilience

#### Rate Limiting

| Endpoint type | Limit |
|---|---|
| Before authentication | 6,000 requests/minute/IP |
| Anonymous | 300 requests/minute/IP |
| Signed-in user | bursts of 100, 600 requests/minute |
| Tray device | bursts of 60, 300 requests/minute |
| Admin, anonymous | 120 requests/minute/IP |
| Sign-in, MFA and token endpoints | stricter endpoint rules in `AuthRateLimitingMiddleware`, per IP and per identity |

Rules:

- The defaults are in `appsettings` and explained in `docs/deployment/rate-limits.md`, which also covers the per-tenant ceiling. Platform admins can override them for the platform, a plan or a tenant (`rate_limit_settings`).
- Counts are shared between instances only when Redis is configured.
- Keep auth-specific limits stricter.

#### Idempotency

Critical mutating endpoints must accept a client-generated idempotency key. In the code this is the `[Idempotent]` filter, backed by `idempotency_records`.

Recommended header:

```text
Idempotency-Key: <client-generated-guid-or-random-key>
```

Use cases:

- Payments.
- Subscription upgrades/renewals.
- Payroll runs.
- Booking or allocation flows if introduced.
- Webhooks and critical external callbacks.

Rules:

- Duplicate requests with same key and same body return the original response.
- Same key with a different body returns `409 Conflict`.
- Keys must be scoped by tenant and user where applicable.

#### Session Timeout and Invalidation

Current values (`SessionPolicy`):

| Item | Value |
|---|---|
| Session sliding window (ends after this much inactivity) | 30 days |
| Absolute session lifetime | 3650 days (effectively none) |

The original targets were a 30-minute inactivity timeout and an 8-hour absolute lifetime. The code deliberately uses long sessions, so users are not signed out over a break, a weekend or leave.

Browser sessions do not use frontend refresh tokens or browser refresh endpoints. Session renewal is server-controlled through Cookie Authentication sliding expiration and the database-backed session store.

Rules:

- Sessions must track start time, last activity, inactive expiry, absolute expiry, and revoked state.
- Authentication/session middleware must validate session status on every authenticated request.
- Password change, account lock, manual logout, and security events must revoke active sessions.
- Expired or revoked sessions must return `401 Unauthorized` and clear auth cookies where applicable.

### 4.6 Privacy and Data Protection

HRMWS stores employee, payroll, identity, document, monitoring, and compliance data. These areas must be protected at architecture level before feature implementation.

#### Data Retention Policy

Retention must be defined by data category, not as one global setting.

Rules:

- Active employee data is kept while the employee is active.
- Former employee, payroll, tax, compensation, and audit records must follow legal retention requirements; default architecture minimum is 7 years where applicable.
- Short-lived files such as compliance exports, screenshots, verification photos, and session records must have shorter retention rules.
- Legal holds override deletion and anonymization.
- Retention jobs must be auditable.
- When a file is deleted, both database metadata and object storage data must be handled.

#### Personal Data Privacy Rules

Rules:

- Classify data as public, internal, confidential, sensitive PII, restricted, or secret.
- Enforce tenant isolation through application checks, EF query filters, and SQL Server RLS.
- Enforce access with RBAC and business scope checks.
- Do not log secrets, tokens, bank details, national identifiers, medical data, biometric data, photos, screenshots, or excessive PII.
- Sensitive exports require explicit permission.
- Consent must be captured where PDPA/GDPR processing requires it.

#### File and Document Storage Security

Rules:

- Store HRMS files in private object storage such as Cloudflare R2.
- Store only file metadata in the database.
- Do not expose permanent public URLs for HR, payroll, identity, monitoring, report, or compliance files.
- File downloads must be authorized by tenant and domain permission.
- Private file access must use signed URLs or authorized API streaming.
- Uploads must validate size, MIME/content type, extension, and generated storage name.
- Uploaded files must be scanned before download availability.
- Unsafe files must stay quarantined.

Required file states:

```text
pending_scan
available
quarantined
deleted
```

#### Storage Quota and File Storage Handling

Storage quota management controls how much file storage each tenant can use. The backend must enforce quota; the frontend may only display usage.

> **What the code does today (2026-12-23):** `StorageQuotaService` resolves the limit from the modules of the active subscription, then from the platform default (`DefaultStorageLimitGb`), and otherwise denies. Files are `file_records`, in-flight uploads are `file_upload_reservations`, and usage is read from `tenant_storage_stats`. Nothing writes `tenant_storage_stats` yet, so usage always reads as zero. There is no `tenant_storage_addons` table, no storage add-on, no warning notification and no sync job. The rest of this section is the required design.

Core calculation:

```text
Total Allowed Storage = Plan Storage + Extra Purchased Storage
Total Used Storage = Used R2 Storage + Counted DB Storage + Reserved R2 Storage
Remaining Storage = Total Allowed Storage - Total Used Storage
```

What counts as storage:

| Storage type | Rule |
|---|---|
| R2 file storage | Count exact file size for active tenant files. |
| Generated files | Count reports, exports, imports, and attachments stored in R2. |
| Normal database rows | Do not count normal relational rows such as employees, roles, permissions, settings, and attendance rows. |
| Large/generated DB records | Count only if strict billing or large payload storage requires it. |

Default architecture decision:

- Enforce tenant storage quota mainly on Cloudflare R2 file storage.
- Store file metadata and quota statistics in the database.
- Keep normal database storage as monitoring unless billing requires strict DB-size accounting.
- Do not call Cloudflare R2 `ListObjects` during every upload.
- Use the database quota/stat tables for upload-time quota checks.

Required data concepts:

```text
subscription_plans.feature_limits_json
tenant_subscriptions
tenant_storage_addons        (planned, not in the code)
tenant_storage_stats
file_records
file_upload_reservations
```

Required quota fields:

```text
tenant_id
plan_storage_bytes
extra_storage_bytes
used_r2_bytes
used_db_bytes
reserved_r2_bytes
last_calculated_at
updated_at
```

Required file metadata fields:

```text
id
tenant_id
storage_key
original_file_name
content_type
file_size_bytes
uploaded_by_user_id
status
created_at
deleted_at
```

Storage key rule:

```text
tenants/{tenantId}/files/{fileId}/{safeFileName}
```

Rules:

- Every file metadata row must include `tenant_id`.
- Every file query must filter by `tenant_id`.
- R2 object keys must include tenant partitioning.
- Backend must generate storage keys; never trust client-provided storage paths.
- Upload, download, and delete must check tenant access and domain permission.
- Quota exceeded responses must use a structured error such as `storage_quota_exceeded`.

Upload quota flow:

```text
Upload request
  -> resolve tenant context
  -> validate upload permission
  -> read uploaded file size
  -> lock tenant_storage_stats row
  -> check allowed storage
  -> reserve R2 bytes
  -> upload file to Cloudflare R2
  -> save file metadata in the database
  -> move reserved bytes to used_r2_bytes
  -> return success
```

Concurrency rule:

- Quota validation and reservation must happen inside a database transaction.
- Use a row lock on `tenant_storage_stats` for the tenant before reserving storage.
- `reserved_r2_bytes` prevents simultaneous uploads from exceeding tenant limits.

Failure handling:

| Failure point | Required action |
|---|---|
| R2 upload fails | Release reserved storage and do not create file metadata. |
| DB save fails after R2 upload | Try to delete the uploaded R2 object, release reserved storage, and write an audit/failure log. |
| R2 delete fails | Retry or let background sync reconcile usage later. |

Delete flow:

```text
Delete request
  -> validate tenant owns file
  -> validate delete permission
  -> mark file as deleting/deleted
  -> delete R2 object
  -> decrease used_r2_bytes
  -> write audit log
```

Plan and add-on handling:

- Plan storage can be stored in `subscription_plans.feature_limits_json` as `storage_gb` or converted into `plan_storage_bytes` on subscription.
- Extra purchased storage must be stored in `tenant_storage_addons` (planned).
- Upload checks must use `plan_storage_bytes + extra_storage_bytes`.
- Downgrades must not automatically delete existing files; new uploads should be blocked until usage is within the new limit.

Warning thresholds:

| Usage | Action |
|---|---|
| 80% | Show warning notification. |
| 90% | Show stronger warning notification. |
| 100% | Block new uploads. |

Background sync:

- A background sync job should recalculate tenant storage usage daily or weekly.
- The job should compare `file_records` metadata with `tenant_storage_stats`.
- R2 object listing may be used by sync jobs, not by normal upload requests.
- Sync corrections must be audited.

Code-level foundation:

```text
ONEVO.Application
  Common/ServiceInterfaces/IStorageQuotaService
  Features/Storage/File/Commands/UploadFile
  Features/Storage/File/Commands/DeleteFile
  Features/Storage/File/Queries/GetFile
  Features/Storage/EntityAssets/Services   (who may read a file, by owner type)

ONEVO.Domain
  Features/Storage/File/Entities/FileRecord, FileUploadReservation
  Features/Storage/EntityAssets/Entities/EntityAsset
  Features/Storage/Quota/Entities/TenantStorageStats

ONEVO.Infrastructure
  ExternalServices/Storage/CloudflareR2
  Services/Storage/Quota/StorageQuotaService
  Persistence/Configurations/Storage/File
  Persistence/Configurations/Storage/Quota
  Persistence/Repositories/Storage/File
  Persistence/Repositories/Storage/Quota
```

Main rule:

```text
Frontend shows usage.
Backend enforces quota.
Cloudflare R2 stores files.
The database stores metadata and quota statistics.
```
#### Encryption at Rest

Rules:

- Database storage must be encrypted at rest by the hosting/storage layer.
- Object storage must be encrypted at rest.
- Backups must be encrypted at rest.
- Production keys must be stored in an approved secrets manager.
- Integration secrets must never be returned raw through APIs or logs.

#### Field-Level Protection

High-risk fields need protection beyond normal database encryption.

Protected field groups:

- NIC, passport, national identifiers, and tax IDs.
- Bank account and payment details.
- Salary, compensation, pension, and tax values.
- Medical, grievance, disciplinary, and investigation data.
- Biometric hashes, verification photos, and screenshots.
- SSO, OAuth, SMTP, payment, terminal, and integration secrets.
- Emergency contacts, dependents, addresses, and personal phone/email.

Rules:

- Sensitive fields must be masked, encrypted, restricted, or audited based on risk.
- Field protection must be enforced in API query/DTO shaping, not only in the UI.
- Export endpoints must follow the same field-level rules as normal API reads unless stronger export permission is granted.

#### Data Export and Deletion Workflow

Export and deletion must be controlled compliance workflows, not ad hoc endpoint behavior.

Architecture approach:

```text
Request received
  -> Verify requester identity and permission
  -> Determine scope and legal basis
  -> Check retention and legal hold rules
  -> Queue export/delete/anonymize job
  -> Execute through auditable background process
  -> Store export privately if needed
  -> Provide short-lived authorized access
  -> Audit every state change
```

Rules:

- Export files must not be public.
- Deletion must cover database records, object storage files, generated exports, caches, and integration-linked data where applicable.
- Legal holds must block deletion or anonymization until released.

### 4.7 Concurrency Control

Mutable HRMWS aggregates must define concurrency behavior.

Default model:

- Use EF Core optimistic concurrency with a SQL Server `rowversion` column, configured with `HasRowVersionToken()`. The column is named `xmin` for historical reasons. The tables that have one are marked in `phase1-table-inventory.md`; the rules are in `docs/development/architecture-rules.md`.
- The client sends back the `version` it read; without one, the last save wins.
- Return HTTP `409 Conflict` for stale writes or state-transition conflicts.
- The 409 has `type: urn:crownus:error:concurrency-conflict`.
- Conflict responses must tell the client to refresh and retry.
- State transitions must be validated in the same transaction that writes the change.
- Background jobs must be safe to retry.

Required coverage:

- Employee profile and employment status.
- Salary, compensation, payroll, tax, and pension records.
- Leave approval, rejection, cancellation, and balance adjustment.
- Expense approval and reimbursement state.
- Workflow step approval/rejection.
- Role, permission, and policy assignment.
- Document version number increments.
- Retention policy updates.
- Payroll run execution.

### 4.8 Database Indexing Strategy

Rules:

- Tenant-scoped tables must include tenant-aware indexes for common lookups.
- Foreign keys used in joins must be indexed where query volume justifies it.
- Date-range tables such as attendance, payroll, activity, leave, audit, and reports must have date-supporting indexes or partitions.
- Workflow/status-heavy tables must index tenant plus status and assigned user/employee where used by dashboards.
- New list endpoints must define pagination and supported sort/filter columns.
- New high-volume queries must be checked with the actual execution plan before production release.
- Avoid over-indexing write-heavy ingestion tables.

### 4.9 Accessibility Backend Support

Backend APIs must support accessible frontend experiences through predictable API behavior.

Rules:

- Validation failures must return structured field-level errors.
- Error responses must use consistent status codes and problem details.
- Backend error messages must be clear enough for UI display without exposing internal details.
- APIs must provide metadata required by accessible UI flows where backend-driven forms or workflows are used.

### 4.10 Internationalisation and Localisation

Backend business logic must not assume one locale, timezone, or currency format.

Rules:

- Store timestamps in UTC.
- Store tenant timezone, locale, and currency settings as tenant configuration.
- Return machine-readable date/time values from APIs.
- Presentation formatting belongs to UI or a dedicated localization layer.
- Business rules that depend on local dates must use tenant timezone explicitly.
- Do not use server local time for tenant business rules.
- Do not hardcode currency symbols or date formats in backend business logic.

---

## 5. Testing Strategy

### 5.1 Current Testing Foundation

Current backend test project structure:

```text
tests/
  ONEVO.Tests.Unit/
  ONEVO.Tests.Integration/
  ONEVO.Tests.Architecture/
```

Current implemented testing foundation:

- Unit testing.
- Integration testing.
- Architecture testing.

### 5.2 Unit Testing

Unit tests must cover:

- Command handlers.
- Query handlers.
- Validators.
- Mappers.
- Helpers.
- Pure business logic.

### 5.3 Integration Testing

Integration tests must cover:

- API behavior.
- Database behavior.
- Authentication/session behavior.
- Tenant isolation.
- Authorization.
- File/quota/idempotency behavior when applicable.

Integration tests for critical persistence and tenant isolation use a real SQL Server through Testcontainers.

### 5.4 Architecture Testing

Architecture tests must protect:

- Dependency direction.
- Clean Architecture boundaries.
- Module boundaries.
- Tenant-isolation rules, including RLS coverage — see §3.3.1.
- No controller-to-DbContext access.
- No Application dependency on Infrastructure implementations.
- Retirement of removed Domain fields (e.g. the legacy `Employee.ManagerId`/`JobTitleId` guard in `EmployeeLegacyFieldRetirementArchitectureTests`), so a retired field cannot silently come back through Application/Infrastructure code.

Coverage target: at least 70% on business logic, with higher coverage expected for critical backend modules.

**Writing source-text-scanning guard tests (e.g. retired-field or forbidden-API checks):** match on identifier word boundaries (`\bManagerId\b`), not `string.Contains`. A plain substring check also matches inside unrelated, legitimately-named identifiers that merely contain the same characters — e.g. a check for `ManagerId` (guarding the retired `Employee.ManagerId`) previously false-matched `Objective.ReportingManagerId`, an unrelated field with its own meaning. This blocked CI until the check was changed to `Regex.IsMatch(text, @"\b(ManagerId|JobTitleId)\b")`. When adding a new field, a name that happens to end with a retired/forbidden identifier's exact spelling (e.g. anything ending in `...ManagerId`) will still not trip a word-boundary check, but would trip a naive `Contains` one — keep guard tests on word boundaries so future field names aren't accidentally constrained by old substring collisions.

---

## 6. Deployment Architecture

### 6.1 CI/CD

Backend changes should pass the basic CI checks before merge or deployment.

Current CI gate scope (`.github/workflows/ci.yml`, runs on PRs and pushes to `main`, `testing`, `development`):

- `build-and-test` (blocking): restore, build `ONEVO.Api` in Release, unit tests, architecture tests.
- `integration-routing` (pull requests, non-blocking): maps the changed files to the smallest set of Testcontainers integration tests (`.github/scripts/select-integration-filter.ps1`), falling back to the full suite.
- `full-integration` (nightly, manual dispatch and pushes, non-blocking): the full integration suite.

The integration jobs run on SQL Server (Testcontainers). They are `continue-on-error` and not part of the required status check. They were made non-blocking for a "CSRF-handling issue" that was never confirmed: the failures were ordinary test regressions, now fixed, and the full suite passes (560/560 locally on 2026-10-27). See `docs/reports/build-and-ci/2026-10-27-integration-csrf-label-investigation.md`.

`.github/workflows/deploy-appservice.yml` deploys to Azure App Service on a push to `main`, a repository dispatch or a manual run, optionally applying migrations.

Local quality and security gate (outside the repo, in `../dev-env/`, see its `README.md`):

- `verify.ps1 backend` runs the same build + unit + architecture gate as CI; `-Full` adds integration tests.
- `security-scan.ps1 backend` runs gitleaks (git history), Semgrep, DevSkim, NuGet vulnerable-package audit, OSV, Trivy, and actionlint + zizmor on the workflows. Reviewed false positives are kept in `../dev-env/baselines/`.

Rules:

- Failed build or failed tests must block merge/deployment.
- Run the local security scan before a release or UAT drop; CI does not run security scanners yet.

### 6.2 Deployment and Rollback

Deployment must be controlled and repeatable.

Architecture approach:

- Deployments should run through the CI/CD pipeline.
- Database migrations must be reviewed before production deployment.
- Rollback steps must be documented for production releases.

Rules:

- Do not deploy code when build or tests fail.
- Do not make database changes without a migration and review.

## 7. Monitoring & Observability

### 7.2 Health Checks

Required endpoints:

| Endpoint | Purpose |
|---|---|
| `/health` | Liveness: process is running. Lightweight |
| `/health/ready` | Readiness: app can safely receive traffic. Checks dependencies |

Required checks:

- API process liveness.
- SQL Server connectivity.
- Required external dependencies.
- Redis when configured.
- Object/file storage.
- Payment/email dependencies if required for deployed workload.

Rules:

- Liveness should not fail just because the database is briefly down.
- Readiness should fail when the app cannot safely serve traffic.
- Health check output must not expose secrets.

Current implementation (verified 2026-12-23): `/health` runs only the `api` self-check. `/health/ready` checks SQL Server, object storage, the outbox, and Redis when it is configured. A `Degraded` result still returns 200.

### 7.3 Logging

Logging must include:

- Correlation ID.
- Request path and method.
- Tenant ID where applicable.
- User ID where applicable.
- Dependency failures.
- Slow request warnings.
- Security-sensitive events.

Traces and metrics go through OpenTelemetry; see `docs/deployment/observability.md`.

Rules:

- Do not log raw tokens, secrets, passwords, bank details, national identifiers, sensitive medical data, screenshots, verification photos, or excessive PII.
- Logs must be searchable by correlation ID.

### 7.4 Audit Trail

Required audit events:

- Authentication events.
- Authorization changes.
- Administrative actions.
- Failed access attempts.
- Data export/deletion requests.
- Sensitive document access/download/delete.
- Booking creation/modification/cancellation when booking exists.

Required audit fields:

```text
timestamp_utc
user_id
tenant_id where applicable
action
resource
ip_address
correlation_id
```

Rules:

- Audit logs must be tamper-resistant. The runtime database login is denied UPDATE and DELETE on `audit_logs`, `platform_audit_logs`, `platform_auth_events` and `billing_audit_logs` (`ops/sqlserver/post-migration-grants.sql`).
- Audit retention target is minimum 7 years.
- Audit records must not contain secrets or raw tokens.

---

## 8. Disaster Recovery

### 8.1 Backup and Disaster Recovery

Backup and recovery must be planned for production data.

Architecture approach:

- The production SQL Server database must use automated backups.
- Backups must be encrypted at rest.
- Restore procedure must be documented.
- Critical configuration and secrets must be recoverable from the approved secret/configuration store.
- Restore testing must be done before production release.

### 8.2 Database Availability

Database availability must be handled through the production hosting/database platform.

Architecture approach:

- Application code must use the configured SQL Server connection string.
- EF Core's SQL Server retry can handle short transient database connection failures.
- `/health/ready` should fail when the database is not reachable.

## Final Architecture Rule

Every backend change must preserve this flow:

```text
HTTP Request
  -> ONEVO.Api middleware
  -> Tenant/Auth/Security checks
  -> Controller
  -> MediatR Command or Query
  -> Application pipeline behaviors
  -> Application handler
  -> Application-owned interface
  -> Infrastructure implementation
  -> EF Core/SQL Server or external dependency
  -> Result/DTO
  -> HTTP response
```

If a team member or IDE agent cannot place new code into this flow cleanly, the design must be clarified before implementation.















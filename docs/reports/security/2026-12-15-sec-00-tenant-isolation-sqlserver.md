# SEC-00: tenant isolation on SQL Server (re-review)

- **Date:** 2026-12-15
- **Code reviewed:** `origin/development` at `63f8a4c39` (after PR #350)
- **Scope:** SQL Server row-level security (RLS), the `SESSION_CONTEXT` path, EF query filters against RLS, and the tests that prove isolation.
- **Baseline:**
  - The 2026-11-05 audit (`docs/reports/security/2026-11-05-security-audit/`). Its check 2 covered PostgreSQL only.
  - The 2026-11-18 SEC-00 note in `todo/details/security-audit-2026-11-05-status.md` §1. It found 178 of 178 tenant tables covered.
- **Method:**
  - A static read of the code.
  - One throwaway Testcontainers probe against a database built by the real migrations. It used SQL Server 2022 and the same `bootstrap-logins.sql` and `post-migration-grants.sql` that CI runs.
  - The probe is not committed. Its source and raw output are kept in the session notes folder as `sec00-probe-tests.cs.txt` and `sec00-probe-output.txt`.
  - Each probe below is labelled P1 to P11.
- **No application code or migration was changed.**

## Summary

Tenant isolation on SQL Server is in good shape:

- Every table with a `tenant_id` column (183 of 183, up from 178) has an enabled, schema-bound policy with a filter predicate and four block predicates.
- The predicates fail closed.
- Pooled connections do not carry one request's tenant into the next request.
- Every raw SQL call outside migrations and seeders passes its values as parameters.
- 24 HTTP-level cross-tenant and object-access tests now exist (`TenantAndObjectAccessTests`).

No finding is a working cross-tenant leak through a normal API call today. The findings are defence-in-depth gaps. In each one the database would not stop a mistake or an injection, so one code bug could become a leak.

| # | Finding | Severity | Status | Fix size |
|---|---|---|---|---|
| 1 | The app login can rewrite its own `SESSION_CONTEXT` to `admin` | Medium | **Proved** (P4) | S (guard) / M (read-only keys) |
| 2 | Three tables hold tenant data but have no `tenant_id`, so no RLS and no EF filter | Medium | **Proved at DB level** (P11); no exploitable caller found | M |
| 3 | Platform tables, including credential tables, have no RLS and are readable by `crownus_app` in every mode | Low–Medium | **Proved** (P6) | M |
| 4 | Foreign-key checks ignore RLS; child-to-parent keys are single-column | Low | Reasoned (not proved by a query) | L |
| 5 | `system` mode sees every tenant's rows in 7 tables | Low (by design) | **Proved** (P9) | S |
| 6 | Grants are still a manual deploy step; startup does not check that policies are on | Low | Reasoned | S |
| 7 | Inside a transaction, a context change made without `TenantContextSwitcher` is not written to the connection | Info | Reasoned; existing tests cover the known paths | S |
| 8 | `ConnectionClosingAsync` is not overridden, so the reset on close is sync-only | Info | **Proved harmless** (P5, P7) | XS |

## How the path works today (for reference)

1. `HostTenantResolutionMiddleware` sets the mode from the host. An admin subdomain gives `admin`; on SingleHost, a path under `/admin` gives `admin` (`src/ONEVO.Api/Middleware/HostTenantResolutionMiddleware.cs:108-113`, `:169-174`). A tenant slug gives `tenant`. Health probes, the root host and SingleHost requests without the tenant header give `system`.
2. `TenantEnforcementMiddleware` then checks the mode against the route:
   - an `admin` mode request on `/api/v1` gets 403;
   - a `tenant` mode request on `/admin` gets 403;
   - a tenant session in `system` mode on a non-anonymous tenant route gets 403;
   - the session's `tenant_id` claim must match the host's tenant (`src/ONEVO.Api/Middleware/TenantEnforcementMiddleware.cs:31-85`).
3. `AdminTenantContextBehavior` sets `admin` mode only when an identity authenticated by `AdminScheme` is present (`src/ONEVO.Application/Common/Behaviors/AdminTenantContextBehavior.cs:31-34`, `src/ONEVO.Infrastructure/Identity/CurrentUser/CurrentPlatformUserContext.cs:44-46`).
   - `AdminScheme` is authenticated only for `/admin` paths (`src/ONEVO.Api/Auth/FallbackAuthenticationScheme.cs`).
   - `RateLimitSubjectMiddleware` authenticates it without merging it into `context.User`.
   - So a tenant route cannot be raised to `admin`.
4. `RequestDbConnectionMiddleware` opens one connection per request. `TenantRlsInterceptor` writes the tenant id and mode at these points:
   - when the connection opens;
   - before a command outside a transaction, if the context changed;
   - when a transaction starts.

   It clears both values on a sync close (`src/ONEVO.Infrastructure/Persistence/Interceptors/TenantRlsInterceptor.cs:45-78`, `:206-235`). SqlClient's silent reconnect is off (`:30-40`), so a broken connection is reopened through `ConnectionOpened`.
5. The RLS predicates are in `src/ONEVO.Infrastructure/Persistence/Rls/RlsSql.cs:36-63`:
   - `fn_tenant`: `admin`, or `tenant` with a matching id;
   - `fn_tenant_or_system`: the same, plus `system`;
   - `fn_tenant_strict`: a matching id only;
   - `fn_sessions_read`: the tenant rule, or the session key being looked up;
   - `fn_users_read`: the tenant rule, or the login lookup user.
6. The EF tenant filter applies only in `tenant` mode (`src/ONEVO.Infrastructure/Persistence/ApplicationDbContext.cs:108`, `:571-574`). In `admin` and `system` modes, RLS is the only guard.

## Findings

### 1. The app login can switch itself to `admin` mode (Medium, proved)

**Evidence.**
- `TenantRlsInterceptor.SetTenantCommand` calls `sp_set_session_context` without `@read_only = 1` (`src/ONEVO.Infrastructure/Persistence/Interceptors/TenantRlsInterceptor.cs:263-266`).
- `crownus_app` needs that right, because one connection serves several context changes in a request: tenant switches, the pre-tenant admin lookups, and transaction restores.

**Proof (P4).**
- On an app-login connection in `tenant` mode for tenant A, `SELECT COUNT(DISTINCT tenant_id) FROM sessions` returned **1**.
- The connection then ran `EXEC sp_set_session_context N'app.tenant_context_mode', N'admin'`. This succeeded.
- The same query then returned **2**: tenant B's rows were visible.

**Impact.** Any SQL injection, or any code path that runs SQL text an attacker can shape, becomes full cross-tenant read and write. Every RLS predicate trusts this one value. The 11-18 note recorded this as a known design limit; this probe confirms it.

**Current defence.** The roughly 50 raw SQL call sites outside migrations and seeders (`FromSqlInterpolated`, `ExecuteSqlInterpolated`, `SqlQuery`, and the two `ExecuteSqlRawAsync`/`SqlQueryRaw` users) all use parameters or constant text. No injection was found:
- `EfSessionRepository.cs:64` uses constant text;
- `EfMeetingOccurrenceWriter.cs:160` binds every value as a `SqlParameter`;
- `EfBaseLoginCandidateRepository.cs:31` uses a `{0}` parameter.

**Proof (P5): read-only keys are feasible.**
- A key set with `@read_only = 1` cannot be overwritten in the same session (error 15664).
- After the connection goes back to the pool and is reused (same SPID 75), the key is `NULL` again and can be set.
- So read-only keys are cleared by the pool reset, not kept across requests.

**Proposed fix.**
- **1a (S, now): a guard against new raw SQL.** Add an architecture test or Semgrep rule that fails on `ExecuteSqlRaw`, `SqlQueryRaw` or `FromSqlRaw` with non-constant text, and on any `sp_set_session_context` outside `TenantRlsInterceptor` and `EfSessionRepository`. It costs little and keeps the injection surface at zero.
- **1b (M, design needed): make `tenant` mode read-only per physical connection.**
  - Write `tenant` mode with `@read_only = 1`.
  - Make every later change (switch, admin lookup, restore) close and reopen the connection instead of rewriting it. `TenantContextSwitcher` already does this outside a transaction.
  - The in-transaction switch (`TenantContextSwitcher.cs:32-42`) and the rollback restore would need a redesign.
  - Gain: once a request is in `tenant` mode, nothing on that connection can leave it.

### 2. Tenant data in tables without `tenant_id` (Medium, proved at DB level)

**Evidence.**
- `task_assignments`, `calendar_event_tasks` and `calendar_event_objectives` have no `tenant_id` column.
- They are therefore not `ITenantOwnedEntity`. They are not in `RlsTableRegistry`, have no EF tenant filter and no policy (P2).
- `SqlServerRlsCoverageTests.EveryModelTenantTable_IsCovered` and the architecture tests look only at entities that have `TenantId`, so they cannot see these tables.
- Repository methods filter only by the parent id:
  - `EfTaskAssignmentRepository.cs:15-23`: `GetByTaskIdAsync`, `GetByTaskIdsAsync`, `GetByTaskAndEmployeeAsync`;
  - `EfCalendarEventRepository.cs:38-46`: `ListMembershipsForEventAsync`, `ListTaskMembershipsForEventAsync`.

**Proof (P11).** On an app-login connection in `tenant` mode for tenant A:
- tenant B's `tasks` row was hidden (count **0**);
- tenant B's `task_assignments` row for that task was visible (count **1**);
- `UPDATE` changed **1** row;
- `DELETE` removed **1** row.

**Why it is not a live leak.**
- All 18 application call sites (in 12 handlers) pass the id of an entity they loaded through a tenant-filtered repository first. Examples: `AssignTaskCommandHandler.cs:86`, `ClockInTaskCommandHandler.cs:52`, `MoveTaskStatusCommandHandler.cs:98`, `GetCalendarEventByIdQueryHandler.cs:46`.
- `UpdateCalendarEventCommandHandler.cs:80-88` checks that requested task ids belong to the project before it links them.
- The safety is therefore a convention that every new caller must follow. It is not enforced.

**Proposed fix (M).**
- Add `tenant_id` to the three tables, backfilled from `tasks` or `calendar_events`.
- Make the entities `ITenantOwnedEntity` and add `RlsPredicate.Tenant` policies.
- This needs a migration. Per repo rules it is created and reported, not applied to a shared database.
- Cheaper alternative (S): an architecture test that allows these `DbSet`s only in queries that join a tenant-owned parent. This is weaker, and the database still would not stop a mistake.

### 3. Platform tables have no RLS and are readable in every mode (Low–Medium, proved)

**Evidence.**
- `ops/sqlserver/post-migration-grants.sql:4` grants `SELECT, INSERT, UPDATE, DELETE` on all of schema `dbo` to `crownus_app`.
- 17 platform tables have no `tenant_id` and no policy (see the list below). Among them are `platform_user_credentials`, `platform_oauth_app_credentials`, `payment_gateway_credentials`, `platform_service_keys` and `platform_user_sessions`.

**Proof (P6).** An app-login connection in `tenant` mode ran `SELECT COUNT(*)` on `platform_users`, `platform_user_credentials`, `tenants` and `platform_audit_logs` with no permission error.

**Impact.**
- Only application code keeps a tenant request away from admin credential material.
- Together with finding 1, one injection would expose admin password hashes and integration secrets.
- Whether these secrets are encrypted at rest was not reviewed here.

**Proposed fix (M).**
- Add a platform policy: a filter and block predicate that lets these tables be read in `admin` mode only, plus `system` where an anonymous flow needs it (for example payment webhooks or root-host admin login).
- First list which `system` mode paths read each table.
- Option: keep the platform tables in a separate schema and grant per table.

### 4. Foreign-key checks are not filtered by RLS (Low, reasoned)

**Evidence.**
- Task 39 added `tenant_id → tenants` keys. The migration itself notes that "the key checks themselves are not filtered by RLS" (`src/ONEVO.Infrastructure/Migrations/20261124131426_AddTenantForeignKeys39d.cs:17-18`).
- Child-to-parent keys are single-column (for example `task_assignments.employee_id → employees.id`).
- So the database lets a tenant A row reference a tenant B parent id. The insert succeeds even though tenant A cannot read the parent. Whether the key check fails also tells the writer if that id exists in another tenant (an existence side channel; ids are GUIDs, so the risk is low).

**Current defence.**
- Handlers load referenced ids through tenant-filtered repositories.
- HTTP tests cover a few cases: `CreateTask_WithAnotherUsersPendingUpload_DoesNotLinkIt` and `LinkLogo_WithAnotherTenantsPendingLogo_IsRefused` in `TenantAndObjectAccessTests`.

**Not proved.** The probe database had constraints turned off to build rows, so it could not show this. This is standard SQL Server behaviour.

**Proposed fix.**
- L: composite keys `(tenant_id, parent_id) → parent(tenant_id, id)` on the most valuable relations (employee, user, task, file).
- S/M: more HTTP cross-tenant write tests, as part of SEC-14 / F-16.

### 5. `system` mode sees every tenant in 7 tables (Low, by design)

**Proof (P9).** An app-login connection in `system` mode saw rows of both tenants in `tray_device_registrations` (2 tenants), and **0** rows in `sessions`. So `fn_tenant` tables stay closed and only the TenantOrSystem and PlatformShared tables open.

**The 7 tables:**
- `fn_tenant_or_system`: `tray_activation_codes`, `tray_device_refresh_tokens`, `tray_device_registrations`, `rate_limit_settings`, `rate_limit_setting_changes`;
- PlatformShared: `outbox_messages`, `billing_audit_logs`.

**Who runs in `system` mode:**
- anonymous root-host requests and SingleHost requests without the tenant header;
- tray device endpoints before their tenant switch;
- SignalR hub scopes, which do not see the HTTP request's tenant context.

Every current read in these paths uses an explicit hash or tenant predicate (for example `EfTrayActivationRepository.cs:38` by `code_hash`, and `AgentCommandsHub.cs:38` by device id and tenant id).

**Proposed fix (S).** An architecture test or a comment rule: repository methods on these 7 tables must filter by a key hash or an explicit `TenantId`. Keep the design.

### 6. Grants are manual and startup does not check policies (Low, reasoned)

**Evidence.**
- `.github/workflows/deploy-appservice.yml:168-169` says `post-migration-grants.sql` "stays a manual step with an admin login". The 11-18 gap is still open.
- Because the grants are schema-wide, new tables are covered automatically. But a new append-only audit table would get no `DENY UPDATE, DELETE` until someone edits and runs the script.
- `DatabaseSettingsStartupValidator.cs:19-35` checks MAXDOP, RCSI, collation, `db_owner` and `ALTER ANY SECURITY POLICY`. It does not check that the security policies are still enabled. A DBA who sets `STATE = OFF` during maintenance and forgets would leave the API running with no RLS.

**Proposed fix (S).** Add two checks to the startup validator:
- the count of enabled, schema-bound policies is at least `RlsTableRegistry.Tables.Count`;
- `HAS_PERMS_BY_NAME` is 0 for UPDATE and DELETE on the four audit tables.

Also add the grants step to the deploy runbook checklist.

### 7. Context changes inside a transaction are not written to the connection (Info)

**Evidence.** Inside a transaction, the interceptor does not rewrite the context before commands (`TenantRlsInterceptor.cs:206-215`). Only `TenantContextSwitcher` writes inside a transaction (`TenantContextSwitcher.cs:32-42`).

**Effect.** If code calls `IWritableTenantContext.Resolve` or `SetAdminMode` directly inside a transaction:
- the EF filter follows the new value;
- RLS keeps the old one;
- raw SQL in that transaction then runs in the old mode.

Today, direct `Resolve` outside the switcher happens only in seeders and in `WidgetDataOrchestrator`, which uses its own child scope. `RequestConnectionRlsIntegrationTests.Admin_elevation_inside_a_transaction_does_not_outlive_the_commit` covers the admin case.

**Proposed fix (S).** An architecture test that allows `Resolve` and `SetAdminMode` only in the switcher, middleware, behaviour, jobs and seeders that use them today.

### 8. `ConnectionClosingAsync` is not overridden (Info, proved harmless)

**Evidence.** The reset on close exists only in sync `ConnectionClosing` (`TenantRlsInterceptor.cs:70-78`). `CloseConnectionAsync` and `DisposeAsync` do not run it.

**Proof (P7).**
1. An EF context with the interceptor opened a connection in `tenant` mode for tenant A, read 1 row, and closed with `CloseConnectionAsync`.
2. A raw `SqlConnection` then took the same pooled connection.
3. It read `NULL` for both keys and **0** `sessions` rows.

P5 shows the same for read-only keys. The pool reset clears `SESSION_CONTEXT`, and every EF open writes the context again.

**Proposed fix (XS, optional).** Add the async override for symmetry.

## Other checks that passed

- **Coverage (P1, P1b).** 231 tables in total; 183 have `tenant_id`; 183 have enabled schema-bound policies. P1 lists the `tenant_id` tables with no filter predicate: the list is empty. This is a catalog query, so it also catches a `tenant_id` column that is not mapped in the EF model.
- **Lookup user (P6).** The `EXECUTE AS USER = 'crownus_auth_base_login_fn_owner'` loosening in `fn_users_read` cannot be reached by `crownus_app`: the attempt fails with error 15517. Only the two lookup procedures run as that user (architecture test `Migrations_UseExecuteAsOnlyForTheLoginLookup`).
- **App login rights (P10).** Outside `dbo`, `crownus_app` holds only EXECUTE on `auth_internal.auth_lookup_base_login_candidates` and `auth_internal.auth_lookup_google_login_candidates`.
- **Migrator login.** The API uses `crownus_migrator` only in Development, for migrate-on-start (`src/ONEVO.Api/Program.cs:61-64`). Deploys build a migration bundle in CI.
- **Pre-tenant admin lookups.** `PostgresMfaChallengeStore.cs:108-137` and `EfLegalLoginChallengeRepository.cs:69-98`:
  - refuse to run in `tenant` mode;
  - close the connection before and after;
  - look up only by the hash of an opaque token;
  - restore the previous mode in `finally`.
- **Admin-mode handlers.** The backfill handlers can be reached only through `AdminPolicy` controllers with `TenantsManage` (`AdminPositionRolesController.cs:14,23`, `AdminLegalEntityOfficeDefaultsController.cs:13,22`).
- **Background jobs.** About 20 jobs set `admin` mode to list tenants. Most then create a per-tenant scope or switch tenants. `MonitoringRetentionPurgeRunner` stays in `admin` mode on purpose, for retention deletes across tenants.
- **`IgnoreQueryFilters`.** Allowed in 11 files by `IgnoreQueryFilters_UsageIsExplicitlyAllowlisted`. Each one keeps an explicit `TenantId` predicate or drops only a named non-tenant filter; RLS still applies.
- **Idempotency records** (no `tenant_id`). These are keyed by method, path, key and the caller's user id, a GUID that is unique across tenants. None of the 13 `[Idempotent]` actions is anonymous, so the shared `"anonymous"` requester id is never used.

## Existing tests and what they do not cover

**Covered:**
- `SqlServerRlsCrossTenantTests.EveryTable_BlocksCrossTenantAccess`, one theory case per registry table (183): read, update, delete, insert and move across tenants, and the no-context case.
- `SqlServerRlsCoverageTests`: five predicates per table, and every model table with `TenantId` is in the registry.
- `SqlServerAppLoginRightsTests`: not `db_owner`, cannot alter policies or functions, only the lookup procedure is executable, database settings.
- `SqlServerConnectionIsolationTests`: pool reuse, 400 concurrent tenants, session key case.
- `TenantContextConnectionTests`: open, rollback/commit after a switch, retry after a transient failure, session lookup clears its key, validator.
- `RequestConnectionRlsIntegrationTests`: the one-connection-per-request behaviour (11 cases, kept open and not kept open).
- `TenantAndObjectAccessTests` (24): HTTP cross-tenant and same-tenant object access, writes from another tenant, hub tenant binding.
- Architecture: query filters on every `ITenantOwnedEntity`, `IgnoreQueryFilters` allowlist, no RLS disable, no grants in migrations, `EXECUTE AS` only for the lookups, policy in every migration that creates a tenant table.

**Not covered:**
1. That the app login cannot change its own mode. No test exists, and today it can (finding 1).
2. Tables that hold tenant data without `tenant_id` (finding 2). Every coverage test starts from `TenantId`.
3. A catalog-level check that every `tenant_id` column in the live database has a policy. Today's test reads the EF model, not `sys.columns`; the P1 query could become that test.
4. Access to platform tables from `tenant` mode (finding 3).
5. A security policy turned off after deploy (finding 6).
6. Cross-tenant references through foreign keys (finding 4), apart from the two HTTP cases.
7. An inventory of `system` mode endpoints and hub scopes, and what they read (finding 5).

## Tables without RLS (48 of 231)

Every one of these tables has no `tenant_id` column (P2).

- **Tenant data, gap (3):** `task_assignments`, `calendar_event_tasks`, `calendar_event_objectives`. See finding 2.
- **Pre-tenant auth flows (2):**
  - `login_workspace_selection_challenges`: hashed challenge, email, candidate workspaces;
  - `tray_device_authorizations`: hashed device and user codes, `approved_tenant_id`.

  Both are looked up only by hash.
- **Platform admin and secrets (17):** `platform_users`, `platform_user_credentials`, `platform_user_sessions`, `platform_user_invites`, `platform_user_roles`, `platform_roles`, `platform_role_permissions`, `platform_permissions`, `platform_oauth_apps`, `platform_oauth_app_credentials`, `platform_service_keys`, `payment_gateway_configs`, `payment_gateway_country_routes`, `payment_gateway_credentials`, `platform_announcements`, `platform_audit_logs` (`target_tenant_id` names the tenant an admin action touched), `platform_auth_events`. See finding 3.
- **Tenant registry (1):** `tenants`.
- **Infrastructure (2):** `job_leases`, `idempotency_records`.
- **Global catalogues and lookups, no tenant data (22):** `approval_statuses`, `employment_statuses`, `employment_types`, `severities`, `version_statuses`, `permissions`, `permission_changes`, `role_templates`, `module_catalog`, `module_catalog_price_history`, `module_features`, `module_integration_links`, `module_permission_ownership`, `subscription_plans`, `global_app_catalog`, `integration_catalog`, `configuration_templates`, `notification_templates`, `notification_template_versions`, `legal_document_versions`, `tray_app_releases`, `platform_providers`.
- **Framework (1):** `__EFMigrationsHistory`.

**Tables with `tenant_id` and no policy:** none (P1).

## Suggested order

1. Finding 6 (S): the startup policy check and the audit DENY check.
2. Finding 1a (S): the raw SQL and `sp_set_session_context` guard.
3. Finding 2 (M): `tenant_id` and RLS on the three link tables (migration).
4. Finding 3 (M): a platform-table policy, after listing the `system` mode readers.
5. Findings 5 and 7 (S): architecture tests.
6. Finding 1b (M) and finding 4 (L): design first, then decide.

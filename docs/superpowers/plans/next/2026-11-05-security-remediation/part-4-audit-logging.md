# Part 4: privileged-action audit logging (F-07)

**Repo:** `HRMS-Backend-v1`. **Suggested branch:** `feat/sec-f07-platform-audit-log`. **Severity:** Medium. **Effort:** M-L.

## Precondition

```bash
git merge-base --is-ancestor 8acf7097 HEAD && echo ok
```

If this fails, stop and report.

## Ground rules

- Read `CLAUDE.md`. TDD: write the failing test first and watch it fail for the right reason.
- Never use a shared or cloud database. **Create the migration; do not apply it to any shared database.** Do not deploy.
- Never weaken or skip tests, analyzers or architecture tests.
- Work on your own branch and do not merge it. Stop and report if the code disagrees with this plan.

## Why

44 of 49 `DevPlatform` command handlers write no audit record, including platform role and permission changes, credential rotation, tenant creation and session revocation. The 4 tenant role commands write none either. A compromised admin leaves no attributable trail, and SOC 2 / ISO 27001 style reviews expect one. The audit's count was a keyword scan, so treat 44 as approximate; the architecture test below is what makes it exact.

## Current code

- `src/ONEVO.Application/Features/DevPlatform/**/Commands/`: 49 handlers (recounted 2026-11-05).
- `src/ONEVO.Application/Features/Auth/Roles/Commands/{CreateRole,UpdateRole,ArchiveRole,AssignRolePermissions}`: tenant side.
- `AuditLog` (`Domain/Features/Auth/Login/Entities/AuditLog.cs`): append-only intent, but `ITenantOwnedEntity` with a required `TenantId`, so it cannot hold a platform-wide action. It has no actor type or user agent.
- `IAuditLogRepository`: `AddAsync`, `ListByTenantIdAsync`.
- `PlatformAuthEvent`: login and session events only. Do not overload it.
- `BillingAuditLog`: a separate billing log. Leave it.
- `Application/DependencyInjection.cs:31-35`: MediatR pipeline order (`UnhandledException`, `AdminTenantContext`, `Validation`, `Logging`, `Performance`).
- `ICurrentPlatformUserContext`: the actor. Request IP and user agent are passed into some commands today; check how to get them generally.

## Design

**Platform actions:** new table `platform_audit_logs`, entity `PlatformAuditLog`, **not** `ITenantOwnedEntity`. Fields: id, actor platform user id, action, target type, target id, nullable target tenant id, before and after JSON, IP, user agent, correlation id, created at.

**Tenant role commands:** use the existing `audit_logs` through `IAuditLogRepository`, since they belong to a tenant.

**Enforcement:**
1. Marker interface `IAuditedCommand` on the command record, exposing explicit audit details: action, target, safe before/after.
2. An `AuditingBehavior<,>` pipeline behavior writes the row when the result is successful. Failures are not privileged changes, though failed attempts are worth recording if cheap.
3. An architecture test: every `*Command` under `DevPlatform` and `Auth/Roles` implements `IAuditedCommand`, with an explicit, reviewed exclusion list for commands that are genuinely not privileged. This stops a new command forgetting it.

## Hard rules

- **Never serialize the command or entity by reflection.** `RotatePlatformOAuthAppSecret`, `RotatePaymentGatewayCredential` and `PlatformServiceKeys` commands carry secrets. Use an explicit projection per command, and record the fact of rotation, never the value.
- **Atomicity.** Handlers call `SaveChanges` themselves, so a behavior that writes afterwards can lose the audit row if it fails. Inspect `IUnitOfWork` for transaction support and prefer one transaction. If that is impractical, log failure at Error level and state the gap in the PR. Do not silently swallow it.
- **Append-only in the database.** The runtime role should have no `UPDATE` or `DELETE` on the table. See `ops/postgres/local-bootstrap-roles.sql` and how existing migrations grant.
- **Before values** need reading before the change, so the handler or a pre-handler must capture them. Start with action, target and new values; add before-values for role and permission changes, where they matter most. Say in the PR which commands have them.

## Admin mode and RLS

`platform_audit_logs` is not tenant-owned, so it needs no RLS policy. Confirm the architecture test agrees (a missing `ITenantOwnedEntity` should mean no coverage required). If tenant commands write to `audit_logs`, the tenant context must already be set; check.

## Order of work

1. Entity, configuration, migration and repository. Review the snapshot diff: a stale checkout can corrupt `ApplicationDbContextModelSnapshot.cs`.
2. `IAuditedCommand` and `AuditingBehavior`, with unit tests.
3. Convert the highest-risk commands first: `UpdatePlatformRolePermissions`, `UpdatePlatformUserRoles`, `AdminAssignTenantRolePermissions`, `RotatePlatformOAuthAppSecret`, `RotatePaymentGatewayCredential`, `PlatformServiceKeys/*`, `CreateTenant`, `RevokeTenantSession`, then tenant `Auth/Roles`.
4. Add the architecture test with a temporary exclusion list. Convert the rest in batches until the list only holds reviewed exceptions.
5. Add a read-only `GET` admin endpoint with `[RequirePlatformPermission]`. The console screen is a separate follow-up in the admin console repo.

If the session runs long, stop at a clean point after step 3 and report what remains, rather than leaving it half converted.

## Tests to write first

- Unit: a successful audited command writes one row with actor, action and target.
- Unit: a failed result writes no privileged-change row.
- Unit: a rotation command's audit row contains no secret. Use a recognizable fake secret and assert it is absent from the row's JSON.
- Architecture: every in-scope command implements the marker.
- Integration, if Docker is available: updating platform role permissions writes exactly one row, and the runtime role cannot update or delete it.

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

- The architecture test is green with only reviewed exclusions, and no secret value can reach an audit row.
- The migration is created and listed in the report. It has not been applied.

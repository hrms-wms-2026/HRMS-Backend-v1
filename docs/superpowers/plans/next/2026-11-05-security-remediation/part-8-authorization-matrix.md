# Part 8: authorization matrix and runtime isolation tests (F-16, N2, N3, N5, N13, N14)

**Repo:** `HRMS-Backend-v1`. **Suggested branch:** `test/sec-f16-authorization-matrix`. **Severity:** Low as a finding, but this closes the audit's biggest gap. **Effort:** L, incremental.

**Needs Docker for Testcontainers.** Check first with `docker info`. If a cloud session has no Docker, stop and report: this part must then run on a machine that has it. Locally each run grows Docker's disk image by about 11 GB, and the audit noted low space on C:.

## Precondition

```bash
git merge-base --is-ancestor 8acf7097 HEAD && echo ok
```

If this fails, stop and report.

## Ground rules

- Read `CLAUDE.md`. Tenant isolation is the top security property.
- **Only Testcontainers databases.** Never a shared, dev, staging or cloud database.
- This part adds tests. If a test finds a real leak, **stop, do not fix it inside this branch, and report it immediately** with the route and the evidence. It is a security finding in its own right.
- Never weaken or skip tests, analyzers or architecture tests.
- Work on your own branch and do not merge it.

## Why

Tenant isolation is rated PARTIAL because the 2026-11-05 audit was static only. 169 authenticated tenant actions have no attribute-level permission and rely on checks inside handlers. The audit read 12 high-risk handlers in full and all were correct, so the other ~157 are unverified. Nothing stops a future handler shipping with no check.

## Current code

- `tests/ONEVO.Tests.Integration/ApiBootTestFactory.cs`: API host factory.
- `tests/ONEVO.Tests.Integration/Security/`: `RestrictedRoleRlsEnforcementTests.cs`, `AuthLookupBaseLoginCandidatesFunctionTests.cs`.
- `tests/ONEVO.Tests.Integration/CoreHr/EmployeeProfile/EmployeeProfileEndpointsIntegrationTests.cs`: a cross-tenant example to copy from.
- `ops/postgres/local-bootstrap-roles.sql`: the runtime role, `onevo_app`, is `NOSUPERUSER NOBYPASSRLS`.
- The endpoint scanner script from the audit is not in this repo (`../dev-env` is absent). Build the inventory from the running app's `EndpointDataSource` instead.

## Step 1: fixture

Provision two tenants, `sec-a` and `sec-b`, on a Testcontainers database, each with an admin, a manager, an employee and an unrelated peer employee, plus objects owned by each. Connect the API as the real runtime role, not a superuser, or RLS results mean nothing.

## Step 2: runtime isolation (N5, N2)

Fast to write and highest value, so do these first.

- **N5:** as `onevo_app`, with `app.tenant_context_mode='tenant'` and `app.current_tenant_id='<A>'`, `SELECT count(*) FROM employees WHERE tenant_id='<B>'` returns 0. With mode `system` it also returns 0. Check whether `RestrictedRoleRlsEnforcementTests` already covers this; extend it rather than duplicating.
- **N2:** a `sec-a` session cookie on the `sec-b` host gets 403 and the cookie cleared (`TenantEnforcementMiddleware`). As `sec-a` users, request `sec-b` object ids on the `sec-a` host: 403 or 404, with no `sec-b` data in the body.

## Step 3: route inventory and gate (F-16)

1. A test enumerates routes from `EndpointDataSource`, finds authenticated tenant actions with no permission attribute, and compares them to a checked-in matrix.
2. **The gate:** a route missing from the matrix fails the test. A new handler-authorized route then cannot ship without a decision.
3. A matrix entry says what is expected, or carries an explicit, reasoned "not object-scoped" mark. An unreviewed route starts as a tracked, visible TODO entry, never silently exempt.

The inventory's first count should be near 169. If it differs a lot, report why.

## Step 4: IDOR tests per route (N3)

For each route, as an employee against a peer's object, as a manager against a non-report, and as a user of tenant A against tenant B's object: expect 403 or 404. Also assert the body has no foreign data; a 200 with an empty result is acceptable only where the route's contract says so.

Go in this order and stop at a clean point between modules: CoreHr, Files, Conversations, Planner, Meetings, Leave, then the rest. Report coverage as "N of M routes", with the remainder visibly listed.

## Step 5: behaviour that needs a running stack

- **N13:** rate limit behaviour across a restart. After Part 5, the login lock survives restart.
- **N14:** session expiry. After Part 3, an admin cookie stops working after the idle limit, using a controllable clock if the host allows it.

If Parts 3 or 5 are not merged yet, write these as they stand today and say so, or leave them for later and list them. Do not write tests that assert unmerged behaviour.

## Verify

```bash
docker info
```

```bash
dotnet test tests/ONEVO.Tests.Integration/ONEVO.Tests.Integration.csproj -c Release
```

Run it alone, not in parallel with anything, and in the background because it is slow. To iterate, filter on the new tests:

```bash
dotnet test tests/ONEVO.Tests.Integration/ONEVO.Tests.Integration.csproj -c Release --filter "FullyQualifiedName~Security"
```

Also keep these green. Baseline at `8acf7097`: architecture 755/755, unit 7665/7665.

```bash
dotnet test tests/ONEVO.Tests.Architecture/ONEVO.Tests.Architecture.csproj -c Release
```

```bash
dotnet test tests/ONEVO.Tests.Unit/ONEVO.Tests.Unit.csproj -c Release
```

## Done when

- N2 and N5 pass, against the real runtime role.
- CI fails when a new handler-authorized route has no matrix entry.
- Every route has a matrix entry, with coverage reported as N of M. "Complete" means 100%. Anything less is reported as partial, with the list.
- Any leak found has been reported separately, not hidden in this branch.
- Items this part cannot cover stay open: DAST (N7), staging and production configuration (N9), edge TLS (N10) and tool scans (N8).

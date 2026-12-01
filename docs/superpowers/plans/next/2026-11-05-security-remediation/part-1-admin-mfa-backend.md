# Part 1: mandatory MFA for platform admins, backend (F-02)

**Repo:** `HRMS-Backend-v1`. **Suggested branch:** `fix/sec-f02-admin-mfa-mandatory`. **Severity:** Medium. **Effort:** M.
**Decided 2026-11-05:** TOTP only (D1). Lost authenticator: another admin can reset it, never their own (D2).
**Ships together with:** the F-02 UI in the admin console (Part 2). Once this gate is live, the current console cannot enroll a new admin from its normal flow.

## Precondition

```bash
git merge-base --is-ancestor 8acf7097 HEAD && echo ok
```

`8acf7097` is the F-01 fix. If this fails, stop and report: this work builds on it.

## Ground rules

- Read `CLAUDE.md`. TDD: write the failing test first and watch it fail for the right reason.
- Never use a shared or cloud database. Do not apply migrations. Do not deploy.
- Never weaken or skip tests, analyzers or architecture tests.
- Work on your own branch and do not merge it. Stop and report if the code disagrees with this plan.

## Why

Admin sessions run in RLS admin mode, which reads and writes every tenant (`AdminTenantContextBehavior.cs`). `AdminLoginCommandHandler` only challenges when `user.MfaStatus == PlatformUser.MfaEnrolled`, so an admin who never enrolled gets full access with a password alone.

## Current code

- `AdminLoginCommandHandler.cs`: issues a full session for non-enrolled admins.
- `AdminGoogleLoginCommandHandler.cs`: since F-01, an already-linked non-enrolled admin gets a session; an unlinked one gets 403.
- `EnableAdminMfaCommandHandler` and `ConfirmAdminMfaSetupCommandHandler`: enrollment. They need an authenticated admin (`[Authorize(Policy = "AdminPolicy")]` in `AdminAuthController.cs`), so a non-enrolled admin must hold some session to enroll.
- `AdminDatabaseTicketStore.RetrieveAsync`: rebuilds the principal from the database on every request. That makes it the right place for a live enrollment claim.
- `PlatformAccessProfile` (`IPlatformPermissionResolver.cs`): has no MFA field yet.
- `AdminSessionResponseDto` (`AdminLoginResultDto.cs`) and `GetAdminSessionContextQueryHandler`: the response shape of login and `/me`.
- `PlatformAccessSeeder.cs:243`: seeds admins as `MfaNotEnrolled`.

## Design (no migration needed)

The audit suggests an "enrollment-only session". Enforce it through authorization rather than a new session column, because the principal is already rebuilt from the database each request. The restriction then lifts on the next request after enrollment.

1. Add the enrollment state to `PlatformAccessProfile` and emit a claim from `RetrieveAsync` (for example `platform_mfa_enrolled`).
2. Add a requirement to `AdminPolicy` that fails when that claim is not `true`. Every admin route already uses this policy, so the default is closed and new routes are covered automatically.
3. Add a separate policy (for example `AdminMfaEnrollmentPolicy`) that only needs an authenticated admin. Apply it to exactly these `AdminAuthController` actions: `mfa/enable`, `mfa/confirm-setup`, `me`, `logout`.
4. Add `mfa_enrollment_required` to `AdminSessionResponseDto`. Set it in login, Google login and `/me`. Keep the existing `mfa_required` meaning (a TOTP challenge is pending).

`AdminPolicy` is defined in `src/ONEVO.Api/Extensions/AuthorizationExtensions.cs`. `tests/ONEVO.Tests.Architecture/ControllerArchitectureTests.cs` checks which policy admin routes use; update it only if the new policy needs an explicit, narrow allowance. Do not loosen it.

## Recovery

Add a platform command, for example `ResetPlatformUserMfa`, on an admin route with `[RequirePlatformPermission]`:

- Refuses to target the caller.
- Clears `MfaSecret`, sets `MfaNotEnrolled`, revokes the target's sessions.
- Writes a `PlatformAuthEvent` with a new event type. Never put the secret in `MetadataJson`.

The first or only admin still needs a documented database runbook. Add it to the PR description.

## Tests to write first

Unit:
- A non-enrolled admin's password login returns a session with `MfaEnrollmentRequired = true`.
- An enrolled admin's login still returns `RequiresMfa` and no session (regression guard).
- `RetrieveAsync` emits the claim `true` for enrolled and `false` for non-enrolled, reading the current database state.
- The authorization requirement fails for `false`, passes for `true`.
- `/me` reports `mfa_enrollment_required`.
- Recovery: self-reset is refused; a reset clears the secret and revokes sessions.

Integration, if Docker is available:
- A non-enrolled admin gets 403 from a representative `admin/v1` route, and success from `mfa/enable`, `me` and `logout`.
- After `mfa/confirm-setup`, the same session reaches the previously blocked route without signing in again.

## Watch out for

- Part 4 adds `IAuditedCommand` and an architecture test covering every `DevPlatform` command. If it has merged, the reset command must implement that marker. If it has not, whichever branch merges second handles this.
- Integration and E2E tests that sign in as a seeded admin and call admin routes will start getting 403. Fix them by seeding that test admin as enrolled. Do not add a bypass or an environment switch to the gate.
- `AdminGoogleLoginCommandHandler`'s test `NotEnrolledAdmin_BoundGoogleAccount_GetsSession` stays valid: the session is issued, and the gate restricts it.
- `EnableAdminMfaCommandHandler` line ~56 sets `MfaNotEnrolled` during setup. Confirm an enrolled admin cannot use it to downgrade themselves; line ~50 appears to prevent this.

## Verify

Long runs may exceed two minutes (architecture took about 10 minutes locally), so run them in the background. Baseline at `8acf7097`: architecture 755/755, unit 7665/7665.

```bash
dotnet build src/ONEVO.Api/ONEVO.Api.csproj -c Release
```

```bash
dotnet test tests/ONEVO.Tests.Architecture/ONEVO.Tests.Architecture.csproj -c Release
```

```bash
dotnet test tests/ONEVO.Tests.Unit/ONEVO.Tests.Unit.csproj -c Release
```

```bash
dotnet test tests/ONEVO.Tests.Integration/ONEVO.Tests.Integration.csproj -c Release
```

The integration suite needs Docker; run it alone. If it cannot run, report NOT RUN.

## Done when

- No non-enrolled admin can reach any `admin/v1` route except the four listed. An integration test proves this, or it is reported as NOT RUN.
- Gates are green and the Part 2 contract is unchanged: `mfa_enrollment_required` on login and `/me`.

## Deployment (for a person)

Every existing non-enrolled admin is forced to enroll at next login. Tell them first, and deploy with the Part 2 UI.

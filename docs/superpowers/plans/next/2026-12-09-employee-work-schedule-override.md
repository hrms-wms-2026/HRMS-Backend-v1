# Employee Work Schedule Override Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Let a user with `employees:write` give an employee under them their own work time (start, end, break, working days) from a chosen date, with every attendance, leave, calendar and work-management calculation using it.

**Architecture:** A new effective-dated table `employee_work_schedules` (one row per change, valid until the next row). A pure selector picks the version for a date and falls back to the legal entity. A batch provider loads versions for many employees in one query. `AttendanceScheduleResolver` gains overloads that take the effective schedule, and every reader of the four `LegalEntity` schedule fields switches to it. An architecture test then forbids new direct reads.

**Tech Stack:** .NET 9 / EF Core / SQL Server with RLS, MediatR, FluentValidation, xUnit + Moq; Angular 21 signals, Vitest.

**Spec:** `docs/superpowers/specs/next/2026-12-09-employee-work-schedule-override-design.md` (backend repo). Read it before starting.

## Global Constraints

- Backend branch `feature/employee-work-schedule` cut from `origin/development`; PR into `development`. Web branch `feature/employee-work-schedule` cut from `origin/Development`; PR into `Development`. No git worktrees. Other sessions share `C:\onevoNew`: re-check `git status`/branch before every commit.
- Bring the spec + this plan + the `specs/next/SUMMARY.md` line onto the backend branch in the first commit (they currently sit uncommitted on another branch).
- Effective date: today or later, where today = the employee's legal-entity-local date (`AttendanceScheduleResolver.Resolve(legalEntity, utcNow).WorkDate`). Versions starting today or later may be edited or deleted; versions that started before today are immutable.
- Start and end both required when not using company default; start < end (no overnight); break >= 0 and < shift minutes; working days non-empty subset of 1..7 (1 = Monday).
- Timezone always comes from the legal entity.
- Edit rule: `employees:write` AND (target is inside caller's coverage) AND (target is not the caller, unless the caller's scope has `CanViewAllTenantEmployees`). Read rule: no permission code, visibility only (`IEmployeeViewAccess.CanViewAsync`) — the same rule as `GET employees/{id}`; there is no `employees:read` permission.
- One bell notification to the employee on create and on edit of a version (not on delete), template code `employee_work_schedule_changed`.
- Do not apply the migration to any shared database; report it.
- New endpoints → regenerate `docs/api/openapi` with `dotnet build src/ONEVO.Api/ONEVO.Api.csproj -p:UpdateOpenApiDocs=true` (else `OpenApiDocumentsAreCurrentTests` fails).
- Web: every changed file Prettier-formatted (CI format check); `npm run api:types` after the backend docs update.
- Gate: `pwsh ../dev-env/scripts/verify.ps1 backend` (full) before the backend PR; `npm run test:ci` and `npm run lint` before the web PR.

## Review Focus

1. **A date range crossing a change date** (week view Mon–Fri, change starts Wednesday): Mon/Tue use the old schedule, Wed–Fri the new. Pinned in Task 2 (selector) and Task 5 (period reader).
2. **Employee with no legal entity or a legal entity without hours**: behaves exactly as today ("not configured"), and an override alone does not make it configured unless the legal entity timezone is set. Pinned in Task 3.
3. **"Use company default" row after a custom row**: from that date the legal entity applies again, including later edits to the legal entity. Pinned in Task 2.
4. **Leave request spanning a change date**: hours use the schedule in force on each day. Pinned in Task 6.
5. **Self-edit by a manager with team coverage** is refused, while an owner/HR with company coverage can edit themself. Pinned in Task 4.

---

### Task 1: Entity, table, RLS

**Files:**
- Create: `src/ONEVO.Domain/Features/TimeAttendance/Entities/EmployeeWorkSchedule.cs`
- Create: `src/ONEVO.Infrastructure/Persistence/Configurations/TimeAttendance/EmployeeWorkScheduleConfiguration.cs`
- Modify: `src/ONEVO.Infrastructure/Persistence/ApplicationDbContext.cs` (DbSet), `src/ONEVO.Infrastructure/Persistence/Rls/RlsTableRegistry.cs` (`["employee_work_schedules"] = RlsPredicate.Tenant`)
- Create: migration `AddEmployeeWorkSchedules` (follow `20261130075249_AddLeaveBlackoutPeriods.cs`: `RlsSql.CreatePolicy` in Up, `RlsSql.DropPolicy` first in Down)

**Interfaces:**
- Produces: `EmployeeWorkSchedule : ITenantOwnedEntity { Guid Id; Guid TenantId; Guid EmployeeId; DateOnly EffectiveFrom; bool UsesCompanyDefault; TimeOnly? Start; TimeOnly? End; int? BreakMinutes; string WorkingDays = "[1,2,3,4,5]"; Guid CreatedByUserId; DateTimeOffset CreatedAt; DateTimeOffset? UpdatedAt; }`; `DbSet<EmployeeWorkSchedule> EmployeeWorkSchedules`.

- [ ] **Step 1:** Run `git status` in `HRMS-Backend-v1`. If it is dirty (another session's work), use the `HRMS-Backend-v1-testfix` clone instead of switching this checkout. Create the branch from `origin/development`, carry over spec/plan/both SUMMARY lines, commit `docs: employee work schedule override spec and plan`.
- [ ] **Step 2:** Add entity, configuration (table `employee_work_schedules`, unique index (`tenant_id`, `employee_id`, `effective_from`), FK to employees with `NoAction` delete per `ReferenceForeignKeys` conventions, `working_days` nvarchar(32)), DbSet, registry entry.
- [ ] **Step 3:** Run `dotnet test tests/ONEVO.Tests.Architecture -c Release`. Expected: the RLS coverage test FAILS for `employee_work_schedules` (no policy migration yet).
- [ ] **Step 4:** Generate the migration (`dotnet ef migrations add AddEmployeeWorkSchedules` from Infrastructure), add the RLS lines, check the snapshot diff only adds this table.
- [ ] **Step 5:** Re-run architecture tests. Expected: PASS.
- [ ] **Step 6:** Commit `feat(attendance): employee_work_schedules table with RLS`.

### Task 2: Effective schedule + selector (pure)

**Files:**
- Create: `src/ONEVO.Application/Features/TimeAttendance/Schedules/EffectiveWorkSchedule.cs`
- Create: `src/ONEVO.Application/Features/TimeAttendance/Schedules/EmployeeWorkScheduleSelector.cs`
- Test: `tests/ONEVO.Tests.Unit/Features/TimeAttendance/Schedules/EmployeeWorkScheduleSelectorTests.cs`

**Interfaces:**
- Produces:
  - `sealed record EffectiveWorkSchedule(TimeOnly? Start, TimeOnly? End, int? BreakMinutes, IReadOnlySet<int> WorkingDays, string Source)` with `const string SourceEmployee = "employee"`, `SourceLegalEntity = "legal_entity"`, and `static EffectiveWorkSchedule FromLegalEntity(LegalEntity? le)` (null le → all null, WorkingDays `[1..5]`, Source legal_entity; WorkingDays via `AttendanceScheduleResolver.ParseWorkingDays`).
  - `static EffectiveWorkSchedule EmployeeWorkScheduleSelector.Pick(IReadOnlyList<EmployeeWorkSchedule> versions, LegalEntity? legalEntity, DateOnly date)` — versions for ONE employee, any order; picks max `EffectiveFrom <= date`; none or `UsesCompanyDefault` → `FromLegalEntity`.

- [ ] **Step 1: Write failing tests**
  - `Pick_NoVersions_ReturnsLegalEntity` — le 09:00–17:00, 60, `[1,2,3,4,5]` → same values, Source `legal_entity`.
  - `Pick_BeforeFirstVersion_ReturnsLegalEntity` — version from 2027-01-13 (10:00–14:00), date 2027-01-12 → legal entity.
  - `Pick_OnAndAfterVersionDate_ReturnsVersion` — dates 2027-01-13 and 2027-02-01 → 10:00–14:00, Source `employee`.
  - `Pick_CompanyDefaultRowAfterCustom_ReturnsLegalEntity` — custom from 01-13, default from 01-20; 01-19 → custom, 01-20 → legal entity.
  - `Pick_UnorderedInput_UsesLatestApplicable` — versions passed in reverse order.
  - `Pick_NullLegalEntityNoVersions_ReturnsUnconfigured` — all times null.
- [ ] **Step 2:** Run `pwsh ../dev-env/scripts/verify.ps1 backend -Filter "FullyQualifiedName~EmployeeWorkScheduleSelector"`. Expected: FAIL (types missing).
- [ ] **Step 3:** Implement both files.
- [ ] **Step 4:** Re-run. Expected: PASS.
- [ ] **Step 5:** Commit `feat(attendance): effective work schedule selector`.

### Task 3: Repository, batch provider, resolver overloads

**Files:**
- Create: `src/ONEVO.Application/Features/TimeAttendance/Schedules/IEmployeeWorkScheduleRepository.cs`, `IEmployeeWorkScheduleProvider.cs`, `EmployeeWorkScheduleProvider.cs`, `EmployeeWorkScheduleLookup.cs`
- Create: `src/ONEVO.Infrastructure/Persistence/Repositories/TimeAttendance/EfEmployeeWorkScheduleRepository.cs`
- Modify: `src/ONEVO.Application/Features/TimeAttendance/Services/AttendanceScheduleResolver.cs`; DI registration where `EfAttendanceReadRepository` is registered.
- Test: `tests/ONEVO.Tests.Unit/Features/TimeAttendance/AttendanceScheduleResolverTests.cs` (extend), `tests/ONEVO.Tests.Unit/Features/TimeAttendance/Schedules/EmployeeWorkScheduleProviderTests.cs`

**Interfaces:**
- Consumes: Task 1 entity, Task 2 `EffectiveWorkSchedule`, `EmployeeWorkScheduleSelector.Pick`.
- Produces:
  - `IEmployeeWorkScheduleRepository`: `Task<IReadOnlyList<EmployeeWorkSchedule>> ListForEmployeesAsync(Guid tenantId, IReadOnlyCollection<Guid> employeeIds, DateOnly upTo, CancellationToken ct)` (all versions with `EffectiveFrom <= upTo`); `Task<IReadOnlyList<EmployeeWorkSchedule>> ListForEmployeeAsync(Guid tenantId, Guid employeeId, CancellationToken ct)`; `Task<EmployeeWorkSchedule?> GetByIdAsync(Guid tenantId, Guid employeeId, Guid id, CancellationToken ct)`; `Task<bool> ExistsOnDateAsync(Guid tenantId, Guid employeeId, DateOnly date, Guid? exceptId, CancellationToken ct)`; `void Add(EmployeeWorkSchedule)`; `void Remove(EmployeeWorkSchedule)`.
  - `IEmployeeWorkScheduleProvider`: `Task<EmployeeWorkScheduleLookup> LoadAsync(Guid tenantId, IReadOnlyCollection<Guid> employeeIds, DateOnly upTo, CancellationToken ct)`.
  - `EmployeeWorkScheduleLookup`: `EffectiveWorkSchedule For(Guid employeeId, LegalEntity? legalEntity, DateOnly date)`; `static EmployeeWorkScheduleLookup Empty`.
  - Resolver overloads (existing ones delegate with `_ => EffectiveWorkSchedule.FromLegalEntity(le)` so behaviour is unchanged for untouched callers):
    - `Resolve(LegalEntity le, Func<DateOnly, EffectiveWorkSchedule> scheduleFor, DateTimeOffset utcNow)`
    - `ResolveForDate(LegalEntity le, Func<DateOnly, EffectiveWorkSchedule> scheduleFor, DateOnly workDate, DateTimeOffset utcNow)`
    - `IsScheduleConfigured(LegalEntity le, EffectiveWorkSchedule schedule)` — timezone rule from le, time rule from schedule.

- [ ] **Step 1: Write failing tests**
  - Resolver: `Resolve_UsesEmployeeScheduleForLocalDate` — le 09–17 Mon–Fri, tz `Asia/Colombo`; scheduleFor returns 10:00–14:00 `[6]` → Schedule.Start 10:00, End 14:00, RequiredWorkMinutes 240, IsWorkingDay true on a Saturday local date.
  - `Resolve_EmployeeScheduleWithoutLegalEntityTimezone_IsNotConfigured`.
  - `IsScheduleConfigured_EmployeeOvernight_IsFalse` (22:00–06:00).
  - Existing resolver tests unchanged and passing.
  - Provider: `LoadAsync_QueriesOnceForAllEmployees` (Moq `Verify(..., Times.Once)`), `For_EmployeeWithoutVersions_FallsBackToLegalEntity`.
- [ ] **Step 2:** Run with `-Filter "FullyQualifiedName~AttendanceScheduleResolver|FullyQualifiedName~EmployeeWorkScheduleProvider"`. Expected: FAIL.
- [ ] **Step 3:** Implement repository (AsNoTracking for lists), provider (groups by employee), lookup, overloads; register DI.
- [ ] **Step 4:** Re-run. Expected: PASS.
- [ ] **Step 5:** Commit `feat(attendance): work schedule provider and resolver overloads`.

### Task 4: Endpoints, access, validation, notification

**Files:**
- Create under `src/ONEVO.Application/Features/TimeAttendance/Schedules/`:
  - `EmployeeWorkScheduleAccess.cs` (+ `IEmployeeWorkScheduleAccess`)
  - `Queries/GetEmployeeWorkSchedule/{Query,Handler}.cs`
  - `Commands/AddEmployeeWorkSchedule/{Command,Handler,Validator}.cs`, `Commands/UpdateEmployeeWorkSchedule/...`, `Commands/DeleteEmployeeWorkSchedule/...`
  - `DTOs/EmployeeWorkScheduleResponse.cs`
- Modify: `src/ONEVO.Api/Controllers/Tenant/CoreHr/EmployeesController.cs` (+ request contract in `src/ONEVO.Api/Contracts/CoreHr/Employees/EmployeeWorkScheduleRequest.cs`)
- Modify: `src/ONEVO.Application/Features/SharedPlatform/Notifications/Catalog/NotificationEventCatalog.cs` (register like `calendar_exception_detected`: a `Groups` row `("attendance_schedule", "Work schedule changes", ["employee_work_schedule_changed"])` and a `Shared(...)` entry, category `attendance`, variables `effectiveFrom`, `schedule`), `src/ONEVO.Infrastructure/Persistence/Seeders/NotificationTemplateSeeder.cs` (title "Your work schedule is changing", body "From {{effectiveFrom}}: {{schedule}}")
- Test: `tests/ONEVO.Tests.Unit/Features/TimeAttendance/Schedules/EmployeeWorkScheduleHandlerTests.cs`, `.../EmployeeWorkScheduleValidatorTests.cs`; extend `tests/ONEVO.Tests.Architecture/EmployeesControllerArchitectureTests.cs`

**Interfaces:**
- Consumes: Task 3 repository + `Resolve` for local today; `IEmployeeVisibilityScopeResolver`, `RepositoryInterfaces.IEmployeeRepository.GetVisibleByIdAsync`, `IEmployeeViewAccess.CanViewAsync`, `INotificationDispatcher.SendTemplatedAsync`.
- Produces:
  - `IEmployeeWorkScheduleAccess.CanEditAsync(Guid employeeId, CancellationToken ct) -> Task<bool>` — false without `employees:write` (use the same current-user permission check the API's `RequirePermission` filter uses); false if target is self and `!scope.CanViewAllTenantEmployees`; else `GetVisibleByIdAsync(tenantId, scope, employeeId) is not null`. (No invitation exception.)
  - Routes: `GET api/v1/employees/{id}/work-schedule` [no RequirePermission; visibility check in handler, like `GET {id}`]; `POST` same [`Employees.Write`]; `PUT .../work-schedule/{versionId}` [`Employees.Write`]; `DELETE .../work-schedule/{versionId}` [`Employees.Write`].
  - `EmployeeWorkScheduleResponse(EmployeeWorkScheduleDay Current, IReadOnlyList<EmployeeWorkScheduleVersionDto> Versions, EmployeeWorkScheduleDay CompanyDefault, DateOnly Today, bool CanEdit)`; `EmployeeWorkScheduleDay(TimeOnly? Start, TimeOnly? End, int? BreakMinutes, IReadOnlyList<int> WorkingDays, string Source, DateOnly? EffectiveFrom)`; `EmployeeWorkScheduleVersionDto(Guid Id, DateOnly EffectiveFrom, bool UsesCompanyDefault, TimeOnly? Start, TimeOnly? End, int? BreakMinutes, IReadOnlyList<int> WorkingDays, bool IsEditable)` — `IsEditable = EffectiveFrom >= Today` (a change starting today can still be corrected; one that started earlier cannot).
  - Request body: `{ effectiveFrom, usesCompanyDefault, start, end, breakMinutes, workingDays }`.
  - Naming rule: the new types use `Start`/`End`/`BreakMinutes`/`WorkingDays` (like `AttendanceSchedule`), never the `LegalEntity` names `WorkStartTime`/`WorkEndTime`/`BreakDurationMinutes`/`StandardWorkingDays`, so the Task 8 guard only matches real legal entity reads.

- [ ] **Step 1: Write failing tests** (Moq handlers):
  - `Get_NotVisible_Returns403`; `Get_Visible_ReturnsCurrentFromSelector_AndCanEditFromAccess`; `Get_VisibleWithoutWrite_CanEditFalse`.
  - `Add_EffectiveFromYesterday_Fails` (message "The start date must be today or later."); `Add_Today_Succeeds`.
  - `Add_DuplicateDate_Fails` ("There is already a change on this date.").
  - `Add_NotInCoverage_Returns403`.
  - `Add_SelfWithTeamCoverage_Returns403`; `Add_SelfWithCompanyCoverage_Succeeds` (Review Focus 5).
  - `Add_SendsNotificationToEmployeeUser` — `SendTemplatedAsync(tenant, employee.UserId, "employee_work_schedule_changed", {effectiveFrom, schedule}, "employee_work_schedule", versionId)` once; employee without UserId → no send, still succeeds.
  - `Update_VersionStartedYesterday_Fails` ("This change has already started and can't be edited."); `Update_VersionStartingToday_Succeeds`; `Delete_FutureVersion_RemovesIt`; `Delete_VersionStartedYesterday_Fails`.
  - Validator: start/end required unless company default (sent as `start`/`end`); start >= end fails ("Start time must be before end time."); break >= shift fails; working days empty or containing 0/8 fails; company default ignores time fields.
  - Architecture: the four actions carry the stated `RequirePermission`.
- [ ] **Step 2:** Run with `-Filter "FullyQualifiedName~EmployeeWorkSchedule|FullyQualifiedName~EmployeesControllerArchitecture"`. Expected: FAIL.
- [ ] **Step 3:** Implement access, handlers, validator, controller actions, catalog + seeder entries. First check how `calendar_exception_detected` reaches existing tenants (startup upsert by code vs migration) and do the same, so existing tenants get the template. `schedule` placeholder text: `"09:00–17:00, Mon–Fri"` style, or `"Company default hours"` for a default row. Employee with no legal entity → 422 "This employee has no legal entity, so a work schedule can't be set."
- [ ] **Step 4:** Re-run. Expected: PASS. Also run `pwsh ../dev-env/scripts/find-unauthorized-endpoints.ps1 backend` → 0.
- [ ] **Step 5:** Regenerate OpenAPI docs (`-p:UpdateOpenApiDocs=true`), commit `feat(employees): work schedule endpoints with coverage check and notification`.

### Task 5: Switch time & attendance readers

**Files (modify):** `TimeAttendance/Services/AttendanceTodayStateService.cs`, `Queries/AttendanceReadHandlers.cs`, `Commands/AttendanceCorrections/AttendanceCorrectionWorkflow.cs`, `Commands/StartBreak/StartBreakCommandHandler.cs`, `Services/BreakAllowanceMonitor.cs`, `Services/EmployeeAttendancePeriodReader.cs`, `Team/Services/TeamAttendancePeriodReader.cs`, `Team/Queries/GetTeamWorkingHoursQueryHandler.cs`, `Team/Queries/GetTeamWorkTaskHoursQueryHandler.cs`, `Team/Queries/GetTeamEmployeeForecastQueryHandler.cs`, `Commands/WorkAreaChangeRequests/WorkAreaChangeRequestWorkflow.cs`, `Services/ExpectedWorkAreaResolver.cs`, `Inbox/AttendanceInboxSourceProvider.cs`; `DTOs/Responses/AttendanceReadResponses.cs` (today response).

**Interfaces:**
- Consumes: Task 3 provider/lookup and resolver overloads.
- Produces: `AttendanceTodayResponse` gains `IReadOnlyList<int> WorkingDays` (effective, for the web trend card in Task 10).
- Period readers: weekdays become per-date — `ExpectedWorkdayCalendar.Build` gets an overload taking `Func<DateOnly, bool> isWorkingDay` instead of `IReadOnlySet<int>`; old overload delegates.

- [ ] **Step 1: Write failing tests**
  - `AttendanceTodayStateServiceTests.Today_UsesEmployeeOverride` — le 09–17; override 10–14 effective today → schedule Start 10:00, required minutes 240, `WorkingDays` from override.
  - `AttendanceTodayStateServiceTests.Today_NoOverride_Unchanged` (existing expectations).
  - `EmployeeAttendancePeriodReader*Tests.Period_CrossingChangeDate_UsesBothSchedules` — Mon–Fri week, override from Wednesday with working days `[3,4]` → expected days Mon, Tue, Wed, Thu (Fri dropped) (Review Focus 1).
  - `TeamAttendancePeriodReader` test: two employees, only one with override → each gets own expected days, provider loaded once.
- [ ] **Step 2:** Run with `-Filter "FullyQualifiedName~TimeAttendance"`. Expected: new tests FAIL.
- [ ] **Step 3:** Inject `IEmployeeWorkScheduleProvider` and switch each file; batch readers load once for all employee ids with `upTo` = range end.
- [ ] **Step 4:** Re-run. Expected: PASS (all TimeAttendance tests, including existing ones — update constructor wiring in existing tests with `EmployeeWorkScheduleLookup.Empty`-returning mocks).
- [ ] **Step 5:** Commit `feat(attendance): use employee work schedules in attendance reads`.

### Task 6: Switch leave readers

**Files (modify):** `Leave/Request/Helpers/LeaveRequestHourCalculator.cs`, `Leave/Request/Services/LeaveRequestSubmissionEvaluator.cs`, `Leave/Cancellation/Commands/CancelLeaveRequestCommand.cs`, `Leave/Approval/Commands/CreateApproverBackdatedLeaveCommand.cs`, `Leave/Balance/Queries/GetMyLeaveWorkWindow/GetMyLeaveWorkWindowQueryHandler.cs`.

**Interfaces:**
- Consumes: Task 3 provider.
- Change: `LeaveRequestHourCalculator` input replaces its single WorkStart/WorkEnd/Break/StandardWorkingDays with `Func<DateOnly, EffectiveWorkSchedule> ScheduleFor`, used per day in its existing day loop. Policy credits are untouched (policies are stored in hours already — the spec's open leave question resolves to "no credit change").
- `GetMyLeaveWorkWindow` returns the caller's schedule effective today.

- [ ] **Step 1: Write failing tests**
  - `LeaveRequestHourCalculatorTests.Hours_SpanningChangeDate_UsePerDaySchedule` — Mon–Tue 09–17 break 60 (7h each), Wed–Thu override 10–14 no break (4h) → Mon–Thu request = 22h (Review Focus 4).
  - `LeaveRequestSubmissionEvaluatorTests.Evaluate_UsesEmployeeOverride`.
  - `GetMyLeaveWorkWindow` returns override values when one is in force.
  - `CancelLeaveRequestTests.Cancel_WithDayAllocations_RefundsChargedHours_IgnoringLaterOverride` — request charged 8h/day with stored `LeaveRequestDayAllocation` rows, override to 4h added afterwards → refund 8h/day. Only the legacy no-allocation path (`BuildLegacyAllocationsAsync`) uses the effective schedule.
- [ ] **Step 2:** Run with `-Filter "FullyQualifiedName~Leave"`. Expected: new tests FAIL.
- [ ] **Step 3:** Implement; keep the "work window required" failure when the effective schedule has no times.
- [ ] **Step 4:** Re-run. Expected: PASS.
- [ ] **Step 5:** Commit `feat(leave): leave hours follow employee work schedules`.

### Task 7: Switch calendar, work management, employee list

**Files (modify):** `Calendar/Exceptions/CalendarIncidentEngine.cs`, `WorkManagement/Leadership/Services/LedTimeInputsLoader.cs`, `WorkManagement/Monitoring/Services/WorkCapacityCalculator.cs`, `WorkManagement/Monitoring/Services/ConversionRateReader.cs`, `WorkManagement/Forecast/Queries/GetModuleForecast/GetModuleForecastQueryHandler.cs`, `WorkManagement/Planner/Services/PlannerWorkWindows.cs` (+ `PlannerService` / `EfPlannerRepository` callers), `WorkManagement/WeeklyProgress/Queries/GetMyWeeklyWorkProgress/GetMyWeeklyWorkProgressQueryHandler.cs`, `Infrastructure/Persistence/Repositories/CoreHr/EfEmployeeRepository.cs`.

**Interfaces:**
- Consumes: Task 3 provider / overloads.
- Change: `PlannerWorkWindows.For(LegalEntity? le, EffectiveWorkSchedule schedule, DateOnly day)`; old signature removed and callers updated.

- [ ] **Step 1: Write failing tests**
  - `PlannerWorkWindowsTests.For_EmployeeOverride_UsesOverrideWindow` — 10–14, break 0 → capacity 240.
  - `GetMyWeeklyWorkProgress` test: override working days `[1,2,3]` → 3 axis days.
  - Employee list warning test (where `EfEmployeeRepository` warning logic is tested, else a new `EfEmployeeRepository` integration-free unit around the extracted method): employee with override starting 10:00 is not "should have clocked in" at 09:30.
- [ ] **Step 2:** Run with `-Filter "FullyQualifiedName~Planner|FullyQualifiedName~WeeklyProgress|FullyQualifiedName~Calendar|FullyQualifiedName~Employee"`. Expected: new tests FAIL.
- [ ] **Step 3:** Implement; capacity/forecast use each member's schedule.
- [ ] **Step 4:** Re-run. Expected: PASS.
- [ ] **Step 5:** Commit `feat(work): planner, capacity and weekly progress follow employee work schedules`.

### Task 8: Guard test and full gate

**Files:**
- Create: `tests/ONEVO.Tests.Architecture/LegalEntityScheduleReadArchitectureTests.cs`

- [ ] **Step 1:** Write `OnlyAllowedFilesReadLegalEntityScheduleFields` — scan `src/ONEVO.Application` and `src/ONEVO.Infrastructure` `.cs` files (skip `Migrations/`) for regex `\.(WorkStartTime|WorkEndTime|BreakDurationMinutes|StandardWorkingDays)\b` on a `LegalEntity`-typed receiver; simplest reliable form: files containing both `LegalEntity` and the regex, minus an allow-list: `AttendanceScheduleResolver.cs`, `EffectiveWorkSchedule.cs`, `LegalEntityMapper.cs`, `UpdateLegalEntityGeneralSettings*`, `LegalEntityGeneralSettingsResponse.cs`, `LegalEntityDefaultsSeeder.cs`, `BackfillLegalEntityOfficeDefaults*`, `LegalEntityConfiguration.cs`, `*Seeder*.cs`, plus DTO files that only declare same-named properties (list them explicitly after the first run). Follow `AttendanceStatusLeaveAwarenessArchitectureTests.cs` for the source-scan style.
- [ ] **Step 2:** Run it. Expected: PASS (Tasks 5–7 removed all other reads). If it fails, the listed file is a missed reader: switch it, don't allow-list it.
- [ ] **Step 3:** Run `pwsh ../dev-env/scripts/verify.ps1 backend` and `pwsh ../dev-env/scripts/security-scan.ps1 backend -Baseline origin/development`. Expected: all green, no new Semgrep findings.
- [ ] **Step 4:** Commit `test(arch): only the schedule resolver reads legal entity hours`; push; open PR into `development` listing the migration for the developer to apply.

### Task 9: Web API client

(Web repo, branch `feature/employee-work-schedule` from `origin/Development`.)

**Files:**
- Modify: `src/app/shared/api-types/backend-api.generated.ts` (via `npm run api:types` against the backend branch docs)
- Create: `src/app/modules/people/models/employee-work-schedule.model.ts`, `src/app/modules/people/data-access/employee-work-schedule-api.service.ts`
- Test: `src/app/modules/people/data-access/employee-work-schedule-api.service.spec.ts`

**Interfaces:**
- Produces: `EmployeeWorkScheduleApiService` with `get(employeeId): Observable<EmployeeWorkScheduleResponse>`, `add(employeeId, body: EmployeeWorkScheduleRequest)`, `update(employeeId, versionId, body)`, `remove(employeeId, versionId)`; types re-exported from the generated file (`components['schemas'][...]`).

- [ ] **Step 1:** Write spec: each method hits `/api/v1/employees/{id}/work-schedule[/{versionId}]` with the right verb (HttpTestingController).
- [ ] **Step 2:** `npm run test:ci -- --include=**/employee-work-schedule-api.service.spec.ts` → FAIL.
- [ ] **Step 3:** Implement; regenerate types.
- [ ] **Step 4:** Re-run → PASS. `npm run api:types:check` → clean.
- [ ] **Step 5:** Commit `feat(people): employee work schedule API client`.

### Task 10: Work schedule card + edit popup; trend card

**Files:**
- Create: `src/app/modules/people/ui/employee-work-schedule/employee-work-schedule.component.ts` (self-loading card by `employeeId`, modelled on `employee-leave-policies`)
- Create: `src/app/modules/people/ui/employee-work-schedule/employee-work-schedule-edit-modal.component.ts` (modelled on `employee-personal-edit-modal`: `app-modal`, `app-date-picker` with min = response `today`, `app-time-picker` ×2, break number `app-input`, weekday toggles using `WEEKDAY_OPTIONS` from `organization/utils/general-settings-options.ts`, "Use company default" toggle hiding the time fields)
- Modify: `src/app/modules/people/feature/employee-detail/employment-tab.component.ts` (place `<app-employee-work-schedule [employeeId]="employee().id" />` next to `app-employee-leave-policies`)
- Modify: `src/app/modules/dashboard/feature/attendance-trend-card/attendance-trend-card.component.ts` — daily goal prefers `today.requiredWorkMinutes`, working days prefer `today.workingDays`; company settings become the fallback.
- Test: `employee-work-schedule.component.spec.ts`, `employee-work-schedule-edit-modal.component.spec.ts`, extend `attendance-trend-card` spec.

**Interfaces:**
- Consumes: Task 9 service; Task 5 `workingDays` on today response.

- [ ] **Step 1: Write failing Vitest specs**
  - Card shows "Company default" when `current.source === 'legal_entity'`, and "Custom from 13 Jan 2027" when employee-sourced (date in the tenant date format pipe already used on the tab).
  - Edit button hidden when `canEdit` false; shown when true.
  - Upcoming versions with `isEditable` show edit/delete; delete calls `remove` then reloads.
  - Modal: submit disabled when start >= end, no working days, or date < today; company-default toggle sends `usesCompanyDefault: true` with null times; success toast "Work schedule saved."; API error message shown in the toast.
  - Effects key on `employeeId()` only (no reload loop — see the 429-loop memory).
  - Trend card: `requiredWorkMinutes` 240 wins over company 8h settings.
- [ ] **Step 2:** `npm run test:ci` on those specs → FAIL.
- [ ] **Step 3:** Implement components (theme tokens only, no hard-coded colours; lint enforces).
- [ ] **Step 4:** `npm run test:ci` and `npm run lint` → PASS; Prettier on changed files.
- [ ] **Step 5:** Run the app (backend branch API + web), open an employee you manage → Employment tab: add a change from tomorrow, edit it, delete it; try on yourself as a team lead (no edit button); screenshot.
- [ ] **Step 6:** Commit `feat(people): work schedule card on employee detail`; push; PR into `Development`.

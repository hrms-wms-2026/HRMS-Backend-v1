# Employee work schedule override (effective-dated) — design

Date: 2026-12-09. Status: approved 2026-12-09 (decisions below), no plan written yet.

## Goal

Today every employee's work time comes from their legal entity (`WorkStartTime`, `WorkEndTime`,
`BreakDurationMinutes`, `StandardWorkingDays`). A user with `employee:write` should be able to give an
employee *under them* their own work time from the Employee detail screen, starting from a chosen date.
Employees with no override keep following the legal entity, exactly as now.

## Data model

New tenant-owned table `employee_work_schedules` (RLS policy + `RlsTableRegistry` entry required).
Same "version from a date until the next one" pattern as `LeavePolicyVersion`.

| Column | Notes |
|---|---|
| `Id`, `TenantId` | |
| `EmployeeId` | FK employees |
| `EffectiveFrom` (date) | Unique per (`TenantId`, `EmployeeId`, `EffectiveFrom`) |
| `UsesCompanyDefault` (bit) | true = "back to the legal entity schedule from this date" |
| `WorkStartTime`, `WorkEndTime` (time) | required when `UsesCompanyDefault` = false |
| `BreakDurationMinutes` (int, null) | null = no break configured |
| `WorkingDays` (nvarchar JSON) | same format as `StandardWorkingDays`, e.g. `[1,2,3,4,5]` |
| `CreatedByUserId`, `CreatedAt`, `UpdatedAt` | audit |

The version that applies on date D is the row with the latest `EffectiveFrom <= D`. No row, or a
`UsesCompanyDefault` row, means the legal entity schedule applies.

Timezone always stays on the legal entity.

## Rules

- **Effective date: today or later** (legal-entity-local today) — decision 3. Past
  days were already used for late/early alerts, deductions and absences.
- A version that started before today is immutable. A version starting today or later may be edited or
  deleted (so a typo in a change dated today can still be fixed the same day).
- Validation matches the legal entity rules that clock-in actually honours: start and end both set,
  start < end, break >= 0 and shorter than the shift, at least one working day.
- An override belongs to the employee and survives a legal entity transfer; only the timezone changes
  with the new entity. The transfer flow does not touch overrides.
- The legal entity schedule itself is **not** effective-dated (unchanged behaviour): changing it still
  affects every employee without an override, for all dates. Out of scope here.

## Who can edit

- New endpoints on `EmployeesController`:
  - `GET  /api/v1/employees/{id}/work-schedule` — visibility only (no permission code, same as `GET employees/{id}`; there is no `employees:read`). Effective schedule today
    + version list (past, current, future). Viewers without write still see the card (read-only).
  - `POST /api/v1/employees/{id}/work-schedule` — `Employees.Write` + visibility. Add a version
    (body: effectiveFrom, usesCompanyDefault, start, end, break, workingDays).
  - `PUT  /api/v1/employees/{id}/work-schedule/{versionId}` — `Employees.Write` + visibility. Edit a future version.
  - `DELETE /api/v1/employees/{id}/work-schedule/{versionId}` — `Employees.Write` + visibility. Delete a future version.
- "Visibility" = the target employee is inside the caller's management coverage
  (`IEmployeeVisibilityScopeResolver`, same rule as `EmployeeViewAccess`). Company-wide coverage (HR)
  therefore reaches everyone.
- Self-edit: blocked unless the caller has company-wide coverage (decision 4).

## Central resolution

New `IEmployeeWorkScheduleProvider` (Application, implemented in Infrastructure):

```
Task<EffectiveWorkScheduleLookup> LoadAsync(Guid tenantId, IReadOnlyCollection<Guid> employeeIds,
    DateOnly from, DateOnly to, CancellationToken ct);
```

One query for all employees and dates (batch readers: team views, employee list warning, capacity).
The lookup returns, per employee and date, an `EffectiveWorkSchedule`
(start, end, break, workingDays, source = "employee" | "legal_entity").

`AttendanceScheduleResolver` gets overloads that take an `EffectiveWorkSchedule` (plus the legal entity
for timezone) instead of reading the four legal entity fields. The legal-entity-only overloads become
the fallback path. Then every reader below switches to the provider.

## Readers to switch (backend)

Via `AttendanceScheduleResolver` today:
- TimeAttendance: `AttendanceTodayStateService`, `AttendanceReadHandlers`, `AttendanceDayStatusResolver`,
  `AttendanceCorrectionWorkflow`, `WorkAreaChangeRequestWorkflow`, `ExpectedWorkAreaResolver`,
  `AttendanceInboxSourceProvider`, `EmployeeAttendancePeriodReader`, `TeamAttendancePeriodReader`,
  `GetTeamWorkingHours`, `GetTeamWorkTaskHours`, `GetTeamEmployeeForecast`.
- CoreHr: `EfEmployeeRepository` (employee list "not clocked in" warning).
- Calendar: `CalendarIncidentEngine`.
- WorkManagement: `GetModuleForecast`, `LedTimeInputsLoader`, `ConversionRateReader`, `PlannerWorkWindows`,
  `GetMyWeeklyWorkProgress`.

Reading the legal entity fields directly today (checked 2026-12-09 by grepping
`.WorkStartTime|.WorkEndTime|.BreakDurationMinutes|.StandardWorkingDays`, excluding DTOs, mappers,
settings commands and seeders):
- TimeAttendance: `AttendanceTodayStateService`, `AttendanceReadHandlers`, `AttendanceCorrectionWorkflow`,
  `StartBreakCommandHandler`, `BreakAllowanceMonitor`, `EmployeeAttendancePeriodReader`,
  `TeamAttendancePeriodReader`.
- Leave: `LeaveRequestHourCalculator`, `LeaveRequestSubmissionEvaluator`, `CancelLeaveRequestCommand`,
  `CreateApproverBackdatedLeaveCommand`, `GetMyLeaveWorkWindowQueryHandler`.
- Calendar: `CalendarIncidentEngine`.
- WorkManagement: `LedTimeInputsLoader`, `WorkCapacityCalculator`, `PlannerWorkWindows`,
  `GetMyWeeklyWorkProgressQueryHandler`.
- CoreHr: `EfEmployeeRepository`.

Follow the schedule downstream without reading the legal entity themselves, so they change for free
once the files above switch: clock-in/out and end-break (take `context.Schedule` from
`AttendanceTodayStateService`), tray status, Employee Overview attendance + discipline,
`AttendancePeriodCalculator`, `LeaveWorkingDayCounter` (receives the working-day set), `EmployeeSignalCatalogue`.
Checked and unrelated (matched only on names): `ProjectMonitorRules`, `CheckModuleCapacity`
(`WorkingDaysBetween` on dates), `WeeklyWorkProgressCalculator`, `AttendanceDecisionReverters`, daily and
productivity reports (DTO fields).

Each switch must use the schedule **for the date being evaluated**, not "today's" schedule, so a range
that crosses a change date uses both versions.

**Acceptance check:** after the change, nothing in `ONEVO.Application` or `ONEVO.Infrastructure` reads
those four `LegalEntity` fields except the provider, `AttendanceScheduleResolver`, mappers, the general
settings command/validator, and seeders. Enforce with an architecture test (source scan) so a new reader
can't bypass employee overrides later.

## What stays the same

- `AttendanceRecord.ScheduledStart/End` are still snapshotted at clock-in; past records never change.
- Leave requests keep their stored `TotalHours/PaidHours/UnpaidHours`. A pending or approved future leave
  that crosses a new schedule is **not** recomputed (same as when the legal entity schedule changes today).
- Seeders keep seeding legal entity schedules only.

## Leave hours per day (resolved during planning, 2026-12-09)

Policy amounts are stored in hours (`LeavePolicyVersion.AmountHours`), and no credit code reads the
legal entity schedule, so credits and existing balances are unaffected. Only request hours use the
schedule: they follow the employee's effective schedule for each day of the request (a request crossing a
change date uses both).

## Frontend (web)

- Employee detail → Employment tab: "Work schedule" card showing current schedule and its source
  ("Company default" or "Custom from 12 Jan 2027"), plus upcoming changes.
- Edit button (visible when the caller has `employee:write`, the employee is not themself, and the GET did
  not 403) opens a popup: effective date (today or later), "Use company default" toggle, start, end,
  break, working days. Uses the shared time picker / fields. The edit button shows only when the GET returns `canEdit: true` (server decides write permission, coverage and self rule).
- Future versions listed with edit/delete.
- Leave wizard, Time Off hub, dashboard attendance trend card: confirm each reads its times from an
  employee-scoped endpoint (e.g. `GetMyLeaveWorkWindow`); any that read the legal entity general settings
  directly must switch.
- Regenerate `backend-api.generated.ts` after the backend PR.

## Delivery

- Backend PR into `development`: entity, configuration, migration with RLS policy (developer applies it),
  provider, resolver overloads, reader switches, endpoints, regenerated OpenAPI docs, unit tests for
  version selection (before/on/after change date, company-default row, no rows) and for the permission
  + coverage + self checks.
- Web PR into `Development`: card, popup, API client, Vitest specs.

## Decisions (user, 2026-12-09)

1. Overnight shifts: rejected for employees (start must be before end). `AttendanceScheduleResolver`
   treats overnight as "not configured", so clock-in would silently break; night-shift support is separate work.
2. Notification: yes — one bell notification to the employee when a version is added or edited
   (new hours + effective date).
3. Effective date: today or later only. Past days are never re-scored.
4. Self-edit: blocked, except for callers with company-wide coverage (owner / HR), so a sole-admin
   owner can still set their own hours.

Plan: `plans/next/2026-12-09-employee-work-schedule-override.md`.

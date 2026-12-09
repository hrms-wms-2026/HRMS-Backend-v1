# MTG-12: Company blackout days (backend)

Decisions: DEC-130 (warn, never block), DEC-131 (approved leave untouched, impact counts on save, pending
requests warn the approver), DEC-134 (whole tenant by default, optional legal entity / department / leave type
lists, empty = all). Policy-level blackouts (`leave_policy_blackout_periods`) stay a hard block and are not touched.

## Steps (each step: build + its tests green before the next)

1. **Domain + persistence**
   - `Domain/Features/Leave/Blackout/Entities/LeaveBlackoutPeriod : BaseEntity` (name, start/end date, reason,
     `Guid[]` legal entity / department / leave type ids stored as JSON, `IsActive`). BaseEntity gives
     `created_by_id` (key to users), timestamps and soft delete.
   - EF configuration `leave_blackout_periods`, index `(tenant_id, start_date, end_date)`, check `end_date >= start_date`.
   - Migration + `RlsSql.CreatePolicy(..., Tenant)` + `RlsTableRegistry.AddedAfterBaseline` entry.
2. **Scope + overlap rules (pure helper)** `LeaveBlackoutRules`: overlap (inclusive edges), scope match
   (empty list = all), warning message. Unit tests for every edge.
3. **Repository** `ILeaveBlackoutRepository` / `EfLeaveBlackoutRepository`: list, get, add, overlapping active
   periods, overlapping pending/approved requests in scope (impact).
4. **Warning service** `ILeaveBlackoutWarningService.FindAsync(...)` used by:
   - `LeaveRequestSubmissionEvaluator` (submit + preview + approver range edit): `company_blackout` warning, not a failure.
   - `LeaveApprovalDecisionService.CurrentWarningsAsync` and `GetLeaveApprovalDetailQueryHandler`: same warning,
     so a request submitted before the blackout existed shows it too.
5. **Use cases** create / update / deactivate commands (+ validators: name required ≤ 100, end ≥ start,
   reason ≤ 200, no duplicate ids), list query (status + upcoming filter), impact query, calendar query for the
   signed-in employee.
6. **API** `api/v1/leave/blackouts`: GET (leave:read / read-own / manage), POST, PUT `{id}`, POST `{id}/deactivate`,
   GET `impact` (leave:manage), GET `calendar` (leave:read / read-own / manage).
7. **Gate**: Release build, unit + architecture tests.

## Not done here (reported in the PR)
- Approval notification placeholder: the template has no blackout placeholder; notifications unchanged.
- Audit row: DEC-113 list not in this repo; no audit row added.
- Frontend is a separate PR in the web repo.

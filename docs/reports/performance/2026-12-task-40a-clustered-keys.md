# Task 40a: clustered keys for time-series tables, duplicate indexes dropped

**Date:** 2026-12-02. **Branch:** `perf/task-40a-clustered-keys`, on top of task 18 (#288) and `development`.
**Decisions:** DEC-167 (clustered keys now, 40a/40b split), DEC-168 (sequential ids deferred to 40b).

## Summary

- **One migration** (`20261202092053_ClusterTimeSeriesTablesAndDropDuplicateIndexes`).
- **Nine tables are clustered on a tenant-first key** instead of the random GUID id. New rows append at the end of the
  table instead of splitting pages at random places, and one tenant's (or one person's) rows sit together. The primary
  key on `id` stays, nonclustered, so every lookup by id and every foreign key works as before.
- **22 duplicate indexes are dropped.** Each one was the leading columns of another index on the same table, so the
  longer index answers the same seeks and the writes keep one index fewer up to date.
- **Measured effect:** team attendance (`attendance-employees`) drops from 537 ms to 388 ms at p50; the inbox reads,
  team action items and the employee list drop by 60–145 ms. No endpoint got slower beyond the run-to-run noise.

## Clustered keys

| Table | Clustered on | Why this key |
|---|---|---|
| `attendance_records` | `tenant_id, employee_id, date` (unique) | Reads are "these people, this date range". One person's days now sit together |
| `presence_sessions` | `tenant_id, employee_id, date` (unique) | Same reads as `attendance_records` |
| `break_records` | `tenant_id, break_start, id` | Written in time order |
| `conversation_messages` | `tenant_id, created_at, id` | Written in time order |
| `notifications` | `tenant_id, created_at, id` | Written in time order |
| `notification_deliveries` | `tenant_id, created_at, id` | Written in time order |
| `face_verification_attempts` | `tenant_id, created_at, id` | Written in time order |
| `outbox_messages` | `tenant_id, created_at, id` | Written in time order. `tenant_id` is null for platform messages; a nonunique clustered index allows that |
| `task_clocking_sessions` | `tenant_id, clock_in_at, id` | Written in time order |

Every nonclustered index carries the clustered key in its leaf. On these tables that means `tenant_id` is in every
index, so the tenant predicate (RLS and the EF filter) is answered from the index without a lookup.

`conversation_messages` keeps its `(conversation_id, created_at)` index instead of a new
`(tenant_id, conversation_id, created_at)`: with the new clustered key the existing index already holds `tenant_id`,
and it still serves the foreign key from `conversations`. The table ends with one index fewer than before.

The foreign keys that point at these tables (attendance corrections, task percentage logs, notification deliveries and
the five conversation message child tables) are dropped and re-created around the primary key change, unchanged.

## Duplicate indexes dropped

| Table | Dropped | Covered by |
|---|---|---|
| `clock_in_late_deduction_rules` | `…_tenant_id`, `…_tenant_id_policy_id` | longer tenant-first index |
| `clock_in_policies` | `…_tenant_id`, `…_tenant_id_legal_entity_id` | `ix_clock_in_policies_tenant_le_active_scope` |
| `departments` | `…_tenant_id`, `…_tenant_id_legal_entity_id` | unique `(tenant_id, legal_entity_id, name)` |
| `positions` | `…_tenant_id`, `…_tenant_id_legal_entity_id` | `(tenant_id, legal_entity_id, department_id)` |
| `tenant_work_modes` | `…_tenant_id`, `…_tenant_id_legal_entity_id` | longer tenant-first index |
| `external_calendar_connections` | `…_tenant_id_user_id` | longer unique index |
| `leave_balance_audits` | `…_tenant_employee_type` | longer tenant-first index |
| `leave_policies`, `leave_types`, `legal_entities`, `management_coverage_records`, `position_access_templates`, `position_reporting_history` | `…_tenant_id` | longer tenant-first index |
| `tray_device_registrations` | `…_tenant_id_user_id_is_active` | `(tenant_id, user_id, is_active, last_seen_at)` |
| `user_roles` | `ix_user_roles_user_id` | primary key `(user_id, role_id)` |
| `outbox_messages`, `conversation_messages` | `…_tenant_id` (foreign key index) | the new clustered key starts with `tenant_id` |

The list came from `sys.index_columns` on the migrated database (every index whose key columns are the leading key
columns of another index on the same table). Unique and filtered indexes were kept, because they enforce a rule or
cover a subset the longer index does not.

## How it was measured

Same method as task 18: throwaway `OnevoDb_perf` with the task 06 seed (503 employees, 20,301 tasks, 182,464
attendance rows), `ops/perf-baseline/run-baseline.ps1`, every tenant GET, one warm-up and 20 timed calls each. The
"before" run used the same build with the migration not applied; the "after" run applied it to the same database.

| Endpoint | p50 ms | SQL ms |
|---|---|---|
| `attendance/time-tracking/team/attendance-employees` | 537.0 → 388.1 | 388.7 → 287.4 |
| `attendance/time-tracking/team/attendance-summary` | 414.5 → 372.9 | 305.8 → 281.7 |
| `attendance/time-tracking/team/today` | 182.6 → 155.8 | 147.2 → 128.1 |
| `dashboard/team/action-items` | 385.7 → 239.9 | 237.1 → 157.2 |
| `inbox` | 469.2 → 344.3 | 236.6 → 168.3 |
| `inbox/chats` | 465.0 → 359.2 | 237.4 → 184.6 |
| `employees` | 249.6 → 189.8 | 193.5 → 158.1 |

Two runs with no change differ by up to 20–60 ms at p50 on the heaviest endpoints (task 18), so only the larger drops
above count. The largest rises (`planner/team/week` +14 ms, `work/forecast/employees` +20 ms on 608 ms) are within
that noise.

After the change, no query in the top 200 of Query Store scans `attendance_records`; the task 18 finding (a full scan
of 182,464 rows for a team's date range) is gone. What remains slow on the team attendance endpoints is the number of
commands and the work on other tables, not the attendance read.

## Applying the migration

Each re-keyed table is rebuilt (heap, then clustered index, then every nonclustered index again), with a schema lock
for the duration. On the 182,464-row `attendance_records` the three steps took about 0.8 s here. Apply outside working
hours on UAT and production, or rebuild with `ONLINE = ON` by hand on an edition that supports it. It was applied only
to the throwaway database here; it is not applied to any shared database.

## Seeder fix found on the way

The task 06 performance seeder wrote the owner's user id into `task_assignments.assigned_by_id`. Since task 39b that
column is a foreign key to `employees`, so the seed failed on current `development`. It now writes the squad lead's
employee id.

## Tests

Listed in the PR. The new `TimeSeriesClusteringMigrationTests` migrates a database to the migration before this one,
inserts linked rows, migrates, and checks each clustered key, the nonclustered primary keys, the nine foreign keys
(trusted, same delete rule), the dropped indexes, the one-row-per-person-and-day rule, a cascade delete, and the roll
back.

## Not covered

- **Sequential ids** (DEC-168): new rows still get random GUIDs. With the time-first clustered keys this no longer
  scatters the table; 40b decides on sequential ids.
- **UAT data shape.** Rerun the same scripts on UAT after the migration.

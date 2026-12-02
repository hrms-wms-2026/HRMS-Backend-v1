# Data retention

Task 30 (`docs/Improvements/person-2-performance-and-db/task-30 Data growth, retention and clean-up.md`).
Periods approved by the product owner on 2026-11-30 (DEC-143). Code: `src/ONEVO.Infrastructure/Services/SharedPlatform/Retention/`.

## How it runs

- `DataRetentionPurgeJob` runs every 6 hours on one instance (`ExclusiveJobRunner`, lease `data-retention-purge`).
- `DataRetentionPurgeRunner` goes through `RetentionRules.All` in order and deletes with `DELETE TOP (n)` in a loop
  (default 2,000 rows per batch, 50 ms pause), so no statement holds long locks. It stops at the time budget
  (default 20 minutes) and the next run carries on.
- It runs in admin mode, so row-level security lets it see every tenant. Rows other tables still point at
  (foreign keys without cascade) are skipped with `NOT EXISTS`, so a purge never fails on a constraint.
- Log line per table: `Retention purge {Group}/{Table}: deleted {Rows} rows older than {Days} days across {Tenants}
  tenant(s) {ByTenant}`, then one summary line. Metric: `crownus.retention.deleted_rows` (tags `group`, `table`).

## Settings

| Key | Default | Meaning |
|---|---|---|
| `Retention:{group}:Days` | see below | Days kept for that group; `0` turns the group off |
| `Retention:BatchSize` | 2000 | Rows per `DELETE` (100–20,000) |
| `Retention:TimeBudgetMinutes` | 20 | Longest run |

## Periods

| Group | Tables | Days | Rule |
|---|---|---|---|
| `monitoring_snapshots` | `activity_snapshots`, `app_usage_snapshots`, `device_state_snapshots` | 90 | `captured_at`; daily totals stay in `activity_daily_summary` |
| `biometric_attempts` | `inactivity_capture_attempts`, `biometric_enrollment_attempts` | 90 | `created_at` |
| `monitoring_notifications` | `monitoring_notifications` | 90 | `created_at` |
| `activity_daily_summaries` | `activity_daily_summary` | 760 (25 months) | `date` |
| `resolved_alerts` | `exceptions`, `wm_monitor_alerts`, `attendance_alerts` | 395 (13 months) | after `resolved_at`; open alerts are kept; exceptions a calendar incident points at are kept |
| `presence_sessions` | `presence_sessions` | 395 | `date`; sessions an attendance correction points at are kept |
| `agent_commands` | `agent_commands` | 30 | after completed or expired; commands evidence points at are kept |
| `planned_task_blocks` | `planned_task_blocks` | 395 | `end_at` |
| `notification_deliveries` | `notification_deliveries` | 30 | `created_at`, before notifications |
| `notifications_read` | `notifications` (read) | 90 | after `read_at` |
| `notifications_unread` | `notifications` (unread) | 180 | `created_at` |
| `inbox_decision_journal` | `inbox_decision_journal` | 395 | `decided_at`; entries a later revert points at are kept |
| `calendar_reminders_sent` | `calendar_event_reminders_sent` | 30 | `sent_at` |
| `expired_sessions` | `sessions`, `refresh_tokens`, `platform_user_sessions`, `tray_device_refresh_tokens` | 30 | after expiry or revocation |
| `one_time_codes` | `password_reset_tokens`, `mfa_challenges`, `legal_login_challenges`, `tray_activation_codes` | 7 | after expiry |

Older rules that stay as they were: raw activity buffer 14 days and screenshots 90 days
(`Monitoring:Retention`, `MonitoringRetentionPurgeJob`; the raw buffer delete is now batched too), published
outbox messages 14 days (`OutboxRetentionPurgeJob`), expired idempotency records and login challenges.

## Kept on purpose (no purge)

| Tables | Why |
|---|---|
| `platform_audit_logs`, `audit_logs`, `platform_auth_events`, `billing_audit_logs`, `rate_limit_setting_changes`, `permission_changes`, `tenant_status_histories`, `reporting_manager_changes`, `legal_acceptance_records` | Audit and security records, kept at least 7 years. The audit tables are append-only (`DENY UPDATE, DELETE`); an archive needs its own privileged login, outside the app |
| `attendance_records`, `break_records`, `employee_check_ins`, `employee_work_sessions`, `attendance_corrections`, `daily_work_location_confirmations`, `leave_*` | Labour, payroll and leave evidence, kept at least 7 years |
| `conversation_messages` and related | User content |
| `task_clocking_sessions` and task / sprint / calendar history logs | Business history (kept with their parent) |

## Not purged yet (follow-ups)

- `face_verification_attempts`, `monitoring_face_scans`: rows point at stored photos; the purge must delete the
  file too (like the screenshot purge). Until then they are kept.
- `file_upload_reservations` (blobs), `invitation_tokens` and `platform_user_invites` (the admin and people screens
  show expired invites), `job_leases`, `tenant_storage_stats` (one row per tenant or job, does not grow).
- The three snapshot tables have no index that starts with `captured_at`, so each batch scans an index. Task 35
  (#262, clustered by capture time) fixes that; re-check purge time after it merges.
- Row counts of the largest tables as a gauge (task 17 metrics).

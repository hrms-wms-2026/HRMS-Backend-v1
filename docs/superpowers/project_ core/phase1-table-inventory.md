# Phase 1 Tables - Full Definitions (Consolidated)

Every table in the backend schema, with its full column list. **The code is the source of truth:** the tables, columns, types, keys, indexes and checks below come from the EF Core model snapshot (`src/ONEVO.Infrastructure/Migrations/ApplicationDbContextModelSnapshot.cs`) at migration `20261221094227_AddClockInRequired`, and the row-level security rule from `RlsTableRegistry`. The database is **SQL Server**.

**Total: 231 tables** (230 in the EF model + `global_email_directory`, which is created by raw SQL).

> **2026-12-23 revision (sync with the code):** this file had been compiled from planning documents and had drifted from the code. All column tables were regenerated from the model (SQL Server types instead of PostgreSQL ones), 110 tables that existed only in the code were added, and the 131 documented tables that are not in the code were moved, with their definitions, to [Appendix A](#appendix-a---documented-tables-that-are-not-in-the-code). The two revision notes below are history; their counts refer to the old file.

> **2026-08-03 revision:** Foundation + Projects + Objectives dropped from 17 to 14 tables — `workspaces`/`workspace_roles`/`workspace_members` removed (Workspace functionality is out of scope; see the Work Management implementation decisions) and `objective_participants` removed (Objective participation is represented only through `project_members`); `version_statuses` added (new global lookup, seeded `planned`/`released`/`archived`). Net -3 vs. the prior count. See the Foundation + Projects + Objectives section for the full column-level rework of `projects`, `project_members`, `project_member_invitations`, `versions`, `release_calendar`, `labels`, and `project_categories`.
>
> **2026-08-08 revision:** Foundation + Projects + Objectives moves from 14 to 15 tables — `objective_change_requests` (shipped 2026-08-04/05 with the milestone-hierarchy plan, extended 2026-08-08 with `achieve`/`unachieve` request types) had never been added to this inventory; documented now alongside `projects.is_achieved`/`achieved_at`, `objectives.is_achieved`/`achieved_at`, and `objectives.reporting_manager_id` (also undocumented since 2026-08-04/05 — see the Achieve workflow design, `specs/finished/2026-08-08/2026-08-06-work-management-milestone-membership-and-achieve-design.md`).

| Group | Modules (tables) | Total |
|:---|:---|---:|
| Pillar 1 - HR Management | Infrastructure (11), Auth & Security (23), Org Structure (8), Core HR (14), Time Off (13), Calendar (11), Configuration (3) | 83 |
| Pillar 2 - Monitoring | Activity Monitoring (12), Discrepancy Engine (0), Time & Attendance (15), Identity Verification (5), Productivity Analytics (0) | 32 |
| Pillar 3 - Work Management | Foundation + Projects + Objectives (14), Task Management + Worklogs (13), Sprint Planning (2), Meetings and Project Events (11), Collaboration - Documents & Wiki (0), GitHub Repository Integration (0) | 40 |
| Shared Foundation | Reporting Engine (0), Agent Gateway (6), Shared Platform (33), Inbox (3), Conversations (10), Dashboard (6) | 58 |
| Developer Platform | Developer Platform (18) | 18 |
| Developer Platform Extensions |  | 0 |

**How to read an entry**

- **Null** is `yes` when the column is nullable. **Key** shows the primary key and foreign keys. Notes give the allowed values and the database default when there is one.
- **RLS** is the row-level security predicate: `Tenant`, `TenantOrSystem`, `TenantStrict`, `Sessions`, `Users`, `PlatformShared`, or none for tables that are global, platform-only or reached through a tenant-owned parent. On SQL Server it applies to every login, `sa` included.
- `xmin` is a SQL Server `rowversion` concurrency token. The name comes from the earlier PostgreSQL schema.
- JSON is stored as `nvarchar(max)` with an `ISJSON` check. Those checks, and foreign-key and index names, are left out here.
- A few indexes, composite tenant foreign keys and triggers are created by raw SQL and are not in the model: see migrations `20261107235000_AddSchemaObjectsOutsideTheModel`, `20261108000100_AddAuthLookupAndTriggers` and `20261202050512_AddGoogleLoginSubjectLookup`.

**When you change the schema:** update this file in the same branch (entry, section count and the table above).

**Excluded as Phase 2:** Exception Engine (5), Workflow/Automation Engine (12, including Work repository automation through `task_automation_rules`), Microsoft Teams integration (8, as a Work Chat capability), `integration_connections`, `project_workspaces`, Chat + Chat AI (9), Payroll (12, including Compensation Setup), Skills & Learning (20, including Qualification Tracking), Grievance (2), Expense (3), IDE Extension (5), Customize Dashboard (design pending; no committed tables), agent release/ring tables (3), `platform_api_keys`, `overtime_records` (Overtime feature deferred to Phase 2), `ai_provider_configs` + `tenant_ai_provider_overrides` (AI is used only for Agentic Chat, and Agentic Chat is Phase 2).
---

# Pillar 1 - HR Management

## Infrastructure (11 tables)

*Documented earlier but not in the code (definitions kept in [Appendix A](#appendix-a---documented-tables-that-are-not-in-the-code)):* `countries`, `work_modes`.

### `approval_statuses`

Global seeded reference values for approval state across tenant/admin approval-like records.

Entity `Lookups.ApprovalStatus` · RLS: none

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `int` |  | PK |  |
| `code` | `nvarchar(50)` |  |  | e.g. `pending`, `approved`, `rejected`, `cancelled` |
| `label` | `nvarchar(100)` |  |  |  |

**Unique:** `(code)`

### `employment_statuses`

Global seeded reference values for employee employment status.

Entity `Lookups.EmploymentStatus` · RLS: none

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `int` |  | PK |  |
| `code` | `nvarchar(50)` |  |  | e.g. `onboarding`, `active`, `on_leave`, `offboarding`, `suspended`, `terminated`, `resigned` |
| `label` | `nvarchar(100)` |  |  |  |

**Unique:** `(code)`

### `employment_types`

Global seeded reference values for employment type.

Entity `Lookups.EmploymentType` · RLS: none

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `int` |  | PK |  |
| `code` | `nvarchar(50)` |  |  | e.g. `full_time`, `part_time`, `contract`, `intern` |
| `label` | `nvarchar(100)` |  |  |  |

**Unique:** `(code)`

### `severities`

Global seeded reference values for severity labels used by notifications, monitoring, discrepancy, alerts, validation, and platform health.

Entity `Lookups.Severity` · RLS: none

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `int` |  | PK |  |
| `code` | `nvarchar(50)` |  |  | e.g. `info`, `warning`, `low`, `high`, `critical`, `blocker` |
| `label` | `nvarchar(100)` |  |  |  |

**Unique:** `(code)`

### `file_records`

Central registry of every uploaded file's Cloudflare R2 object key, size, MIME type, and lifecycle status; all other tables reference files through this table instead of storing object keys themselves.

Entity `Storage.File.FileRecord` · RLS: `TenantStrict`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `storage_key` | `nvarchar(700)` |  |  | Cloudflare R2 object key |
| `original_file_name` | `nvarchar(255)` |  |  | User-provided filename |
| `safe_file_name` | `nvarchar(255)` |  |  | Sanitized filename used in the R2 key |
| `content_type` | `nvarchar(150)` |  |  | MIME type |
| `detected_content_type` | `nvarchar(150)` | yes |  | server/scan-detected MIME type |
| `file_size_bytes` | `bigint` |  |  | Actual stored file size |
| `checksum_sha256` | `nvarchar(64)` |  |  | Server-verified SHA-256 digest |
| `uploaded_by_user_id` | `uniqueidentifier` |  | FK -> users |  |
| `status` | `nvarchar(30)` |  |  | `pending_scan`, `available`, `quarantined`, `deleted` |
| `scan_provider` | `nvarchar(50)` | yes |  | scanner identifier |
| `scan_result_code` | `nvarchar(100)` | yes |  | safe scan result code |
| `scan_completed_at` | `datetimeoffset` | yes |  |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `updated_at` | `datetimeoffset` | yes |  |  |
| `deleted_at` | `datetimeoffset` | yes |  |  |
| `storage_deleted_at` | `datetimeoffset` | yes |  | R2 deletion confirmation |

**Indexes:** `(uploaded_by_user_id)`; `(tenant_id, status)`

### `file_upload_reservations`

Quota reservation rows created before direct or server-mediated upload so concurrent uploads cannot exceed purchased tenant storage.

Entity `Storage.File.FileUploadReservation` · RLS: `TenantStrict`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `reserved_bytes` | `bigint` |  |  | Expected upload size |
| `status` | `nvarchar(30)` |  |  | `active`, `completed`, `expired`, `cancelled` |
| `reserved_by_user_id` | `uniqueidentifier` |  | FK -> users |  |
| `expires_at` | `datetimeoffset` |  |  | Required cleanup deadline |
| `completed_file_record_id` | `uniqueidentifier` | yes | FK -> file_records |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `updated_at` | `datetimeoffset` | yes |  |  |

**Indexes:** `(completed_file_record_id)`; `(reserved_by_user_id)`; `(tenant_id, status, expires_at)`

### `tenant_storage_stats`

Cached tenant storage usage used for fast quota checks. Read by `StorageQuotaService`; no code writes it yet (see the task 42 report, `docs/reports/database/2026-11-20-task-42-concurrency-identity-empty-tables.md`).

Entity `Storage.Quota.TenantStorageStats` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `tenant_id` | `uniqueidentifier` |  | PK, FK -> tenants |  |
| `used_r2_bytes` | `bigint` |  |  | Bytes used by active R2-backed files |
| `used_db_bytes` | `bigint` |  |  | Bytes used by DB-backed file/content storage, if any |
| `reserved_r2_bytes` | `bigint` |  |  | Sum of active upload reservations |
| `last_calculated_at` | `datetimeoffset` | yes |  | Last full recalculation |
| `updated_at` | `datetimeoffset` | yes |  |  |

### `outbox_messages`

Transactional delivery record written atomically with business mutations that require durable post-commit side effects.

Entity `SharedPlatform.OutboxMessage` · RLS: `PlatformShared`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK | Also the consumer deduplication id |
| `tenant_id` | `uniqueidentifier` | yes | FK -> tenants | null only for platform-global operations |
| `status` | `nvarchar(20)` |  |  | `pending`, `processing`, `published`, `failed` |
| `attempt_count` | `int` |  |  | Starts at 0 |
| `next_attempt_at` | `datetimeoffset` |  |  | Retry eligibility timestamp |
| `locked_by` | `nvarchar(200)` | yes |  | worker identifier |
| `created_at` | `datetimeoffset` |  |  |  |
| `attempt_started_at` | `datetimeoffset` | yes |  |  |
| `deduplication_key` | `nvarchar(200)` | yes |  |  |
| `encrypted_payload` | `nvarchar(max)` |  |  |  |
| `last_error` | `nvarchar(2000)` | yes |  |  |
| `locked_until` | `datetimeoffset` | yes |  |  |
| `processed_at` | `datetimeoffset` | yes |  |  |
| `type` | `nvarchar(150)` |  |  |  |

**Unique:** `(deduplication_key)` where `deduplication_key IS NOT NULL`

**Indexes:** `(locked_until)` where `status = 'processing'`; `(tenant_id)`; `(status, next_attempt_at)`

### `entity_assets`

Generic links from normal product entities to files. Only for owners with no dedicated `*_file_id` column (reusable display assets and ordinary attachments only - not for monitoring/verification evidence files, and never for tenant/company logos, which have their own direct FK columns).

Entity `Storage.EntityAssets.EntityAsset` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants | Always required; platform-level (null-tenant) owners are not supported |
| `owner_type` | `nvarchar(50)` |  |  | `project`, `objective`, `task`, `comment`, `employee`, `legal_entity`, `employee_document`, `checklist_template`, `conversation` |
| `owner_id` | `uniqueidentifier` |  |  | ID of the owning entity |
| `asset_purpose` | `nvarchar(50)` |  |  | Backend-owned purpose, e.g. `profile_photo`, `avatar`, `project_cover`, `attachment` |
| `file_record_id` | `uniqueidentifier` |  | FK -> file_records |  |
| `is_primary` | `bit` |  |  | Primary asset for the owner + purpose |
| `sort_order` | `int` | yes |  | Optional display ordering for attachments |
| `created_by_type` | `nvarchar(30)` |  |  | `user` or `platform_user` |
| `created_by_id` | `uniqueidentifier` | yes | FK -> users | Actor ID matching `created_by_type` |
| `created_at` | `datetimeoffset` |  |  |  |
| `updated_at` | `datetimeoffset` | yes |  |  |
| `deleted_at` | `datetimeoffset` | yes |  |  |
| `is_deleted` | `bit` |  |  |  |
| `metadata_json` | `nvarchar(max)` | yes |  | JSON |

**Indexes:** `(created_by_id)`; `(file_record_id)`; `(tenant_id)`; `(owner_type, owner_id)`

**Implementation status:** built with the Work Management feature (2026-08-03, `project` covers first) and since extended. Owner types are the constants in `EntityAssetOwnerTypes`, enforced by a check constraint: `project`, `objective`, `task`, `comment`, `employee`, `legal_entity`, `employee_document`, `checklist_template`, `conversation`.

### `tenants`

Root table of the multi-tenant platform - one row per customer company, holding profile, status, and subscription linkage. Every tenant-owned table carries its `tenant_id`.

Entity `InfrastructureModule.Tenant` · RLS: none

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `name` | `nvarchar(200)` |  |  | Company name |
| `slug` | `nvarchar(100)` |  |  | URL-safe identifier |
| `industry_profile` | `nvarchar(30)` |  |  | `office_it`, `manufacturing`, `retail`, `healthcare`, `custom` - sets monitoring defaults during provisioning/demo approval |
| `company_size_range` | `nvarchar(30)` |  |  | Employee-count range, e.g. `1-50`, `51-200`, `201-500` |
| `status` | `nvarchar(20)` |  |  | `Provisioning`, `Trial`, `Active`, `Suspended`, `Cancelled` |
| `subscription_plan_id` | `uniqueidentifier` | yes | FK -> subscription_plans |  |
| `settings_json` | `nvarchar(max)` | yes |  | Tenant-level settings; JSON |
| `created_at` | `datetimeoffset` |  |  |  |
| `updated_at` | `datetimeoffset` | yes |  |  |

**Unique:** `(slug)`

**Indexes:** `(subscription_plan_id)`

### `users`

Login accounts for tenant users - credentials, email verification, password setup/reset state. 1:1 with `employees` for staff members.

Entity `InfrastructureModule.User` · RLS: `Users`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `email` | `nvarchar(255)` |  |  | Original validated Phase 1 ASCII address; trimmed before storage |
| `normalized_email` | `nvarchar(255)` |  |  | Persisted computed column, `lower(trim(email))`; canonical login key |
| `password_hash` | `nvarchar(255)` |  |  | BCrypt hash, work factor 12 |
| `first_name` | `nvarchar(100)` |  |  |  |
| `last_name` | `nvarchar(100)` |  |  |  |
| `is_active` | `bit` |  |  |  |
| `email_verified` | `bit` |  |  |  |
| `last_login_at` | `datetimeoffset` | yes |  |  |
| `must_change_password` | `bit` |  |  | Security reset flag; not used as an invite method |
| `password_reset_token_hash` | `nvarchar(128)` | yes |  | SHA-256 hex hash of the forgot-password reset token |
| `password_reset_token_expires_at` | `datetimeoffset` | yes |  | 1-hour expiry for password reset tokens |
| `created_at` | `datetimeoffset` |  |  |  |
| `updated_at` | `datetimeoffset` | yes |  |  |
| `is_deleted` | `bit` |  |  | Soft delete |
| `created_by_id` | `uniqueidentifier` | yes | FK -> users | who created this record |
| `deleted_at` | `datetimeoffset` | yes |  |  |
| `password_set_by_admin` | `bit` |  |  |  |
| `suspended_at` | `datetimeoffset` | yes |  |  |
| `suspended_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `temporary_password_expires_at` | `datetimeoffset` | yes |  |  |

**Unique:** `(tenant_id, email)`; `(tenant_id, normalized_email)`

**Indexes:** `(created_by_id)`; `(suspended_by_id)`; `(normalized_email, tenant_id, id)` where `is_active = 1 AND is_deleted = 0`

**Base-login overflow rule:** Phase 1 does not enforce a database capacity cap for shared normalized emails. The locked `auth_internal.auth_lookup_base_login_candidates` stored procedure (`@normalized_email`) returns up to nine deterministic internal candidates. The ninth row is an overflow probe: when nine or more eligible candidates exist, the application returns generic `401 invalid_credentials` and creates no workspace-selection challenge. No `tenant_auth_policies` login-method flag participates in base-login eligibility.

## Auth & Security (23 tables)

*Documented earlier but not in the code (definitions kept in [Appendix A](#appendix-a---documented-tables-that-are-not-in-the-code)):* `mfa_recovery_codes`.

### `audit_logs`

Immutable who-did-what audit trail for every significant action in a tenant, with old/new value snapshots for compliance and investigations.

Entity `Auth.AuditLog` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `user_id` | `uniqueidentifier` | yes | FK -> users | nullable for system actions |
| `action` | `nvarchar(100)` |  |  | e.g., `employee.created` |
| `resource_type` | `nvarchar(50)` |  |  | e.g., `Employee` |
| `resource_id` | `uniqueidentifier` | yes |  |  |
| `old_values_json` | `nvarchar(max)` | yes |  | Previous state; JSON |
| `new_values_json` | `nvarchar(max)` | yes |  | New state; JSON |
| `ip_address` | `nvarchar(45)` | yes |  |  |
| `correlation_id` | `uniqueidentifier` | yes |  | Request correlation |
| `created_at` | `datetimeoffset` |  |  |  |

**Indexes:** `(tenant_id, created_at)`; `(user_id, created_at)`

### `feature_access_grants`

Narrows or exposes module/feature visibility per role or employee inside what the tenant is already commercially entitled to. Not a billing table. **Not in use:** a repository exists, nothing calls it.

Entity `Auth.FeatureAccessGrant` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `grantee_type` | `nvarchar(10)` |  |  | `role` or `employee` |
| `grantee_id` | `uniqueidentifier` |  |  | OR users.id (polymorphic, depends on grantee_type; app-layer enforced) |
| `module` | `nvarchar(50)` |  |  | Module key, e.g. `core_hr`, `leave`, `work_management` |
| `is_enabled` | `bit` |  |  |  |
| `granted_by` | `uniqueidentifier` |  |  |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `updated_at` | `datetimeoffset` | yes |  |  |

**Unique:** `(tenant_id, grantee_type, grantee_id, module)`

### `legal_acceptance_records`

Records each user's acceptance, acknowledgement, or decline of legal documents (terms, privacy, monitoring/biometric notices) as compliance evidence.

Entity `Auth.LegalAcceptanceRecord` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `user_id` | `uniqueidentifier` |  | FK -> users |  |
| `document_type` | `nvarchar(80)` |  |  | `terms`, `privacy_notice`, `activity_monitoring_notice`, `screenshot_notice`, `biometric_photo_consent`, `marketing` |
| `document_version` | `nvarchar(50)` |  |  | Version accepted/acknowledged; references published version string from Developer Platform `legal_document_versions` |
| `decision` | `nvarchar(20)` |  |  | `accepted`, `acknowledged`, `declined` |
| `required` | `bit` |  |  | Evidence snapshot copied from `legal_document_versions.is_required`; never client-authoritative and not the current-gate source |
| `decided_at` | `datetimeoffset` |  |  |  |
| `ip_address` | `nvarchar(45)` | yes |  |  |
| `user_agent` | `nvarchar(500)` | yes |  |  |
| `source` | `nvarchar(30)` |  |  | `invite`, `web`, `desktop-agent` |

**Indexes:** `(user_id)`; `(tenant_id, user_id, document_type)`

**Relationship:** `(document_type, document_version)` identifies the published `(document_type, version)` in Phase 1 `legal_document_versions`. `gdpr_consent_records` was the earlier name of this table.

**Append-only evidence and decision rules:** Every decision inserts an immutable row. A later decision adds a new row and never overwrites prior evidence; rows are not linked to each other. The current decision is the latest by `(decided_at DESC, id DESC)`. Retry deduplication uses `Idempotency-Key`. `terms` requires `accepted`; `privacy_notice` requires `acknowledged`. The backend resolves the published document and copies `is_required`; it does not trust a client-supplied `required` value.

### `legal_login_challenges`

Durable server-side authority for the pre-session Legal & Privacy completion flow. The browser stores only the raw opaque handle in the HttpOnly `crownus_legal_pending` cookie.

Entity `Auth.LegalLoginChallenge` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `user_id` | `uniqueidentifier` |  | FK -> users |  |
| `challenge_hash` | `nvarchar(128)` |  |  | SHA-256 hash of opaque cookie handle |
| `csrf_token_hash` | `nvarchar(128)` |  |  | Hash of context-bound readable CSRF value |
| `origin` | `nvarchar(30)` |  |  | `password`, `mfa`, `google_sso`, `stale_session` |
| `expires_at` | `datetimeoffset` |  |  | Ten minutes after creation |
| `superseded_at` | `datetimeoffset` | yes |  |  |
| `superseded_by_id` | `uniqueidentifier` | yes | FK -> legal_login_challenges | Self-reference |
| `consumed_at` | `datetimeoffset` | yes |  |  |
| `created_at` | `datetimeoffset` |  |  |  |

**Unique:** `(challenge_hash)`

**Indexes:** `(expires_at)`; `(superseded_by_id)`; `(user_id)`; `(tenant_id, user_id, expires_at)`

**Rules:** Only unexpired, unsuperseded, unconsumed matching rows authorize pending legal completion. Partial completion rotates rows transactionally. Final completion records acceptance, consumes the row, and creates the normal session transactionally. The rows live in the application database (SQL Server); raw handles/CSRF values are never stored, and `sessions`, `mfa_challenges`, and `outbox_messages` are not reused.

### `login_workspace_selection_challenges`

Durable server-side authority for the base-domain credential-first login flow when one normalized email/password pair matches active users in multiple login-eligible tenants.

Entity `Auth.LoginWorkspaceSelectionChallenge` · RLS: none

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `challenge_hash` | `nvarchar(128)` |  |  | SHA-256 hash of the opaque response handle; raw value never stored |
| `normalized_email` | `nvarchar(320)` |  |  | Exact generated user normalized-email value bound to the verified candidate set |
| `candidate_workspaces_json` | `nvarchar(max)` |  |  | Server-only exact `{ tenant_id, user_id, slug, display_name }` candidate snapshot; never returned as-is; JSON |
| `purpose` | `nvarchar(40)` |  |  | fixed to `workspace_selection`; default `workspace_selection` |
| `expires_at` | `datetimeoffset` |  |  | five minutes after creation |
| `consumed_at` | `datetimeoffset` | yes |  | set atomically before selected-user login continues |
| `failed_attempt_count` | `int` |  |  | atomically incremented and consumed on the fifth invalid choice; default `0` |
| `created_at` | `datetimeoffset` |  |  |  |
| `ip_address` | `nvarchar(45)` | yes |  |  |
| `user_agent` | `nvarchar(500)` | yes |  |  |

**Unique:** `(challenge_hash)`

**Indexes:** `(expires_at)`; `(normalized_email, created_at)`

**Checks:** `failed_attempt_count BETWEEN 0 AND 5`; `purpose = 'workspace_selection'`

**Rules:** Created only after credential verification produces two through eight matches among active/unlocked users in `active` or `trial` tenants. Password and Google base-login flows store the authentication origin in server-side challenge state so MFA, legal acceptance, and audit continuation preserve the correct origin. The response projects only slug/display name. The raw handle is opaque, five-minute, single-use, and valid only for `/api/v1/auth/login/select-workspace`; it is not a session/JWT/MFA/legal authority. Invalid-choice increments and fifth-failure consumption are one conditional atomic update; valid selection conditionally consumes the row before the existing per-user MFA and legal gates run. An Auth cleanup job runs at least hourly and hard-deletes expired/consumed rows after 24 hours. Tenant `audit_logs` starts only after tenant resolution; pre-tenant failures use structured platform security telemetry and threshold-driven global alerts. Do not reuse `sessions`, `mfa_challenges`, `legal_login_challenges`, or `outbox_messages` as workspace-challenge state; the separate platform-global abuse-alert intent may use the normal outbox boundary.

### `permissions`

Global catalog of permission codes (`resource:action`) that all RBAC checks (`[RequirePermission]`, `hasPermission`) resolve against.

Entity `Auth.Permission` · RLS: none

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `code` | `nvarchar(50)` |  |  | e.g., `employees:read`, `monitoring:read`, `monitoring:alerts:read` |
| `description` | `nvarchar(255)` |  |  |  |
| `module` | `nvarchar(50)` |  |  | Which module this permission belongs to |
| `retired_at` | `datetimeoffset` | yes |  |  |

**Unique:** `(code)`

### `invitation_tokens`

Secure one-time invitation records. Raw invite tokens are never stored; only a SHA-256 hash is persisted.

Entity `Auth.InvitationToken` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `user_id` | `uniqueidentifier` |  | FK -> users | pending invited account |
| `role_id` | `uniqueidentifier` | yes | FK -> roles | role to assign on acceptance; required for provisioning owner invites |
| `invited_email` | `nvarchar(254)` |  |  | Original email address the invite was sent to |
| `invited_full_name` | `nvarchar(255)` |  |  | Display name of invitee; used in invite email and accept flow |
| `token_hash` | `nvarchar(128)` |  |  | SHA-256 hash of invite token; never store raw token |
| `status` | `nvarchar(20)` |  |  | `pending`, `accepted`, `expired`, `revoked` |
| `completion_methods_json` | `nvarchar(max)` | yes |  | Allowed methods: `password`, `google`; JSON |
| `completed_with` | `nvarchar(20)` | yes |  | `password` or `google` |
| `allow_google_email_mismatch` | `bit` | yes |  | Whether Google email may differ from invited email |
| `allowed_email_domains_json` | `nvarchar(max)` | yes |  | Allowed domains for Google email mismatch; JSON |
| `expires_at` | `datetimeoffset` |  |  | Usually 72 hours after creation |
| `used_at` | `datetimeoffset` | yes |  | set when invite is completed |
| `revoked_at` | `datetimeoffset` | yes |  |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `created_by_id` | `uniqueidentifier` | yes |  |  |
| `employee_id` | `uniqueidentifier` | yes | FK -> employees |  |
| `legal_entity_id` | `uniqueidentifier` | yes | FK -> legal_entities |  |
| `onboarding_draft_id` | `uniqueidentifier` | yes | FK -> onboarding_drafts |  |
| `position_assignment_id` | `uniqueidentifier` | yes | FK -> position_assignments |  |
| `position_id` | `uniqueidentifier` | yes | FK -> positions |  |
| `purpose` | `nvarchar(50)` |  |  |  |
| `revoked_by_id` | `uniqueidentifier` | yes | FK -> users |  |

**Unique:** `(token_hash)`

**Indexes:** `(employee_id)`; `(expires_at)`; `(legal_entity_id)`; `(onboarding_draft_id)`; `(position_assignment_id)`; `(position_id)`; `(revoked_by_id)`; `(role_id)`; `(user_id)`; `(tenant_id, invited_email)`

### `tenant_auth_policies`

Tenant-level defaults for invitation Google mismatch rules. Password login and configured Google login are not gated by tenant-auth-policy availability flags in Phase 1.

Entity `Auth.TenantAuthPolicy` · RLS: `Users`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `allowed_login_domains_json` | `nvarchar(max)` | yes |  | Allowed email domains for SSO/Google mismatch |
| `created_at` | `datetimeoffset` |  |  |  |
| `updated_at` | `datetimeoffset` | yes |  |  |
| `google_completion_allowed` | `bit` |  |  |  |
| `google_email_mismatch_default` | `bit` |  |  |  |
| `mfa_required` | `bit` |  |  |  |
| `password_completion_allowed` | `bit` |  |  |  |

**Unique:** `(tenant_id)`

**MFA boundary:** Verified MFA enablement is per user in `user_mfa`; `mfa_required` exists as a column, but no login flow reads it.

### `user_external_identities`

Links tenant users to external identity providers (Google in Phase 1) so provider identity details don't overload `users.email`.

Entity `Auth.UserExternalIdentity` · RLS: `Users`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `user_id` | `uniqueidentifier` |  | FK -> users |  |
| `provider` | `nvarchar(32)` |  |  | `google`; future providers may include SAML/OIDC |
| `provider_subject` | `nvarchar(255)` |  |  | Stable provider subject, e.g., Google `sub` |
| `provider_email` | `nvarchar(254)` |  |  | Verified email returned by provider |
| `email_verified` | `bit` |  |  | Provider email verification state |
| `linked_at` | `datetimeoffset` |  |  |  |
| `last_used_at` | `datetimeoffset` | yes |  |  |

**Unique:** `(tenant_id, provider, provider_subject)`

**Indexes:** `(user_id)`

### `role_permissions`

Join table granting permissions to roles - the core RBAC mapping.

Entity `Auth.RolePermission` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `role_id` | `uniqueidentifier` |  | PK, FK -> roles |  |
| `permission_id` | `uniqueidentifier` |  | PK, FK -> permissions |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |

**Primary key:** `(role_id, permission_id)`

**Indexes:** `(permission_id)`; `(tenant_id)`

### `roles`

Tenant-scoped RBAC roles that bundle permissions for assignment to users (e.g., "HR Manager", "Employee").

Entity `Auth.Role` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `name` | `nvarchar(100)` |  |  | e.g., "HR Manager", "CEO", "Employee" |
| `description` | `nvarchar(255)` |  |  |  |
| `is_system` | `bit` |  |  | System roles can't be deleted |
| `source_template_id` | `uniqueidentifier` | yes | FK -> role_templates | Set when materialized from a reusable template |
| `created_at` | `datetimeoffset` |  |  |  |
| `created_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `deleted_at` | `datetimeoffset` | yes |  |  |
| `is_deleted` | `bit` |  |  |  |
| `updated_at` | `datetimeoffset` | yes |  |  |
| `xmin` | `rowversion` |  |  | Concurrency token (SQL Server `rowversion`; the name is historical) |

**Unique:** `(tenant_id, name)`; `(tenant_id, source_template_id)` where `source_template_id IS NOT NULL`

**Indexes:** `(created_by_id)`; `(source_template_id)`

### `role_templates`

Developer Platform starter role definitions, materialized into tenant-scoped `roles` after validation against the tenant's enabled modules.

Entity `Auth.RoleTemplate` · RLS: none

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `name` | `nvarchar(100)` |  |  | e.g., `Tenant Owner`, `HR Admin`, `Time Off Manager` |
| `description` | `nvarchar(255)` |  |  |  |
| `module_keys_json` | `nvarchar(max)` |  |  | Modules this template is intended for; JSON |
| `permission_codes_json` | `nvarchar(max)` |  |  | Permission codes included in the template; JSON |
| `is_system` | `bit` |  |  | ONEVO default template |
| `version` | `int` |  |  | Template version |
| `is_active` | `bit` |  |  |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `updated_at` | `datetimeoffset` | yes |  |  |

**Unique:** `(name)`

### `sessions`

Active login sessions per user, tracked for activity monitoring, expiry, and admin revocation.

Entity `Auth.Session` · RLS: `Sessions`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `user_id` | `uniqueidentifier` |  | FK -> users |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `ip_address` | `nvarchar(45)` |  |  |  |
| `user_agent` | `nvarchar(500)` |  |  |  |
| `started_at` | `datetimeoffset` |  |  |  |
| `last_activity_at` | `datetimeoffset` |  |  |  |
| `expires_at` | `datetimeoffset` |  |  |  |
| `is_revoked` | `bit` |  |  |  |
| `active_employee_id` | `uniqueidentifier` | yes | FK -> employees |  |
| `csrf_token_hash` | `nvarchar(128)` |  |  |  |
| `key_hash` | `nvarchar(128)` |  |  |  |

**Unique:** `(key_hash)`

**Indexes:** `(active_employee_id)`; `(tenant_id)`; `(user_id, is_revoked)`

### `user_permission_overrides`

Per-user grant/revoke exceptions layered on top of role permissions, with a reason for audit. Read by `PermissionResolver`; no screen or handler writes it yet.

Entity `Auth.UserPermissionOverride` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `user_id` | `uniqueidentifier` |  | FK -> users |  |
| `permission_id` | `uniqueidentifier` |  | FK -> permissions |  |
| `grant_type` | `nvarchar(10)` |  |  | `grant` or `revoke` |
| `reason` | `nvarchar(255)` |  |  | Why this override exists |
| `granted_by` | `uniqueidentifier` |  |  | Super Admin who set this |
| `created_at` | `datetimeoffset` |  |  |  |

**Unique:** `(tenant_id, user_id, permission_id)`

**Indexes:** `(permission_id)`; `(user_id)`

### `user_roles`

Assigns roles to users, with an optional expiry and source tracking (the position and position access rule that generated the row; both null for a manual assignment).

Entity `Auth.UserRole` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `user_id` | `uniqueidentifier` |  | PK, FK -> users |  |
| `role_id` | `uniqueidentifier` |  | PK, FK -> roles |  |
| `source_position_id` | `uniqueidentifier` | yes | FK -> positions | Set when generated from a position |
| `source_position_access_template_id` | `uniqueidentifier` | yes | FK -> position_access_templates |  |
| `assigned_at` | `datetimeoffset` |  |  |  |
| `assigned_by` | `uniqueidentifier` |  |  | who granted this |
| `expires_at` | `datetimeoffset` | yes |  | Deprecated compatibility alias; use `effective_to` |

**Primary key:** `(user_id, role_id)`

**Indexes:** `(role_id)`; `(source_position_access_template_id)`; `(source_position_id)`; `(tenant_id)`; `(user_id)`

### `access_grant_requests`

Phase 1 lightweight approval records for sensitive position-based access (not a Workflow Engine instance).

Entity `CoreHr.AccessGrantRequest` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `employee_id` | `uniqueidentifier` | yes | FK -> employees |  |
| `user_id` | `uniqueidentifier` | yes | FK -> users | who will receive the grant |
| `action_type` | `nvarchar(30)` |  |  | `onboarding_position_access`, `position_change_access` |
| `target_position_id` | `uniqueidentifier` |  | FK -> positions |  |
| `target_department_id` | `uniqueidentifier` |  | FK -> departments | used for approver routing |
| `position_access_template_id` | `uniqueidentifier` |  | FK -> position_access_templates |  |
| `requested_role_id` | `uniqueidentifier` |  | FK -> roles |  |
| `approval_status` | `nvarchar(20)` |  |  | `Pending`, `Approved`, `Rejected` |
| `requested_at` | `datetimeoffset` |  |  |  |
| `decided_at` | `datetimeoffset` | yes |  |  |
| `effective_from` | `datetimeoffset` |  |  | Grant effective start after approval |
| `effective_to` | `datetimeoffset` | yes |  | grant end |
| `change_reason` | `nvarchar(max)` | yes |  |  |
| `decided_by_user_id` | `uniqueidentifier` | yes | FK -> users |  |
| `decision_note` | `nvarchar(500)` | yes |  |  |
| `onboarding_draft_id` | `uniqueidentifier` | yes | FK -> onboarding_drafts |  |
| `requested_by_user_id` | `uniqueidentifier` |  | FK -> users |  |
| `reserved_position_assignment_id` | `uniqueidentifier` | yes | FK -> position_assignments |  |
| `xmin` | `rowversion` |  |  | Concurrency token (SQL Server `rowversion`; the name is historical) |

**Unique:** `(tenant_id, onboarding_draft_id, target_position_id, position_access_template_id)` where `approval_status = 'Pending' AND onboarding_draft_id IS NOT NULL`

**Indexes:** `(decided_by_user_id)`; `(employee_id)`; `(onboarding_draft_id)`; `(position_access_template_id)`; `(requested_by_user_id)`; `(requested_role_id)`; `(reserved_position_assignment_id)`; `(target_department_id)`; `(target_position_id)`; `(user_id)`

### `refresh_tokens`

Hashed refresh token store. **Not in use:** the web apps use cookie sessions and nothing creates a row; password reset and account revocation only revoke. Tray devices use `tray_device_refresh_tokens`.

Entity `Auth.RefreshToken` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `user_id` | `uniqueidentifier` |  | FK -> users |  |
| `token_hash` | `nvarchar(128)` |  |  | SHA-256 hash of token - never store raw |
| `expires_at` | `datetimeoffset` |  |  | 7 days from creation |
| `replaced_by_id` | `uniqueidentifier` | yes | FK -> refresh_tokens | Self-referencing FK - token rotation chain |
| `revoked_at` | `datetimeoffset` | yes |  | set when token is revoked |
| `created_at` | `datetimeoffset` |  |  |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |

**Unique:** `(token_hash)`

**Indexes:** `(replaced_by_id)`; `(tenant_id)`; `(user_id)`

### `user_mfa`

MFA method registrations per user (only `totp` is created today).

Entity `Auth.UserMfa` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `user_id` | `uniqueidentifier` |  | FK -> users |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `is_verified` | `bit` |  |  | User has confirmed setup with a valid code |
| `created_at` | `datetimeoffset` |  |  |  |
| `method_type` | `nvarchar(20)` |  |  |  |
| `secret` | `nvarchar(512)` |  |  |  |

**Indexes:** `(tenant_id)`; `(user_id, method_type, is_verified)`

### `mfa_challenges`

Stores short-lived, server-side MFA login challenge state during browser login after password verification and before MFA verification completes.

Entity `Auth.MfaChallenge` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `user_id` | `uniqueidentifier` |  | FK -> users |  |
| `challenge_hash` | `nvarchar(128)` |  |  | Hash of the opaque challenge token; never store raw. |
| `failed_attempt_count` | `int` |  |  | Default 0; default `0` |
| `expires_at` | `datetimeoffset` |  |  |  |
| `consumed_at` | `datetimeoffset` | yes |  |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `origin` | `nvarchar(30)` |  |  | default `password` |
| `pending_external_identity_json` | `nvarchar(1000)` | yes |  |  |

**Unique:** `(challenge_hash)`

**Indexes:** `(expires_at)`; `(user_id)`; `(tenant_id, user_id, expires_at)`

**Documentation Discrepancy / Decision Log:**
This table was added because `tenant_auth_policies` and `user_mfa` do not cover short-lived pending MFA login state. Phase 1 uses browser cookie session auth and MFA can pause login between password success and MFA verification. Process-local in-memory challenge storage is acceptable only for local development/testing, not production/staging. Redis/shared cache is not the chosen Phase 1 approach. Database-backed challenge storage is the approved Phase 1 durable approach. Do not use `outbox_messages` for MFA challenge state. Do not use `sessions` for pre-MFA authenticated state. Do not store raw challenge values.

### `global_email_directory`

Which tenants an email address belongs to, so an owner email cannot be reused by accident. Created by raw SQL in `AddSchemaObjectsOutsideTheModel`; read and written with raw SQL by `EfGlobalEmailDirectoryRepository`.

Entity none (raw SQL) · RLS: `Tenant` · outside the EF model

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `email` | `nvarchar(320)` |  | PK |  |
| `tenant_id` | `uniqueidentifier` |  | PK, FK -> tenants |  |
| `created_at` | `datetimeoffset` |  |  | default `SYSDATETIMEOFFSET()` |

**Primary key:** `(email, tenant_id)`

**Indexes:** `(email)`

### `password_reset_tokens`

One-time forgot-password tokens for tenant users. Only the hash is stored; a token is valid until it is used or expires.

Entity `Auth.PasswordResetToken` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `expires_at` | `datetimeoffset` |  |  |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `token_hash` | `nvarchar(128)` |  |  |  |
| `used_at` | `datetimeoffset` | yes |  |  |
| `user_id` | `uniqueidentifier` |  | FK -> users |  |

**Unique:** `(token_hash)`

**Indexes:** `(tenant_id)`; `(user_id, tenant_id)`

### `permission_changes`

Ledger of permission catalogue changes applied to this database (rename, default grant, soft-retire, remove). Global, like `Permission`: it is written only by PermissionCatalogSynchronizer and read by no tenant API. The unique `ChangeKey` makes each change apply once.

Entity `Auth.PermissionChange` · RLS: none

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `applied_at` | `datetimeoffset` |  |  |  |
| `change_key` | `nvarchar(200)` |  |  |  |
| `code` | `nvarchar(50)` |  |  |  |
| `detail` | `nvarchar(max)` |  |  | JSON |
| `kind` | `nvarchar(20)` |  |  | `rename`, `default-grant`, `soft-retire`, `remove` |
| `previous_code` | `nvarchar(50)` | yes |  |  |

**Unique:** `(change_key)`

### `tenant_session_exchange_challenges`

Single-use, durable exchange challenge that lets a fully-authenticated base-domain login hand off to the correct tenant host without ever setting a session cookie on the base host, and without a shared parent-domain cookie. Stores only the SHA-256 hash of the opaque code; the raw code exists only in the continue_url query string returned once to the browser and is never persisted or logged.

Entity `Auth.TenantSessionExchangeChallenge` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `auth_origin` | `nvarchar(64)` |  |  |  |
| `code_hash` | `nvarchar(128)` |  |  |  |
| `consumed_at` | `datetimeoffset` | yes |  |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `expires_at` | `datetimeoffset` |  |  |  |
| `ip_address` | `nvarchar(128)` | yes |  |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `updated_at` | `datetimeoffset` |  |  |  |
| `user_agent` | `nvarchar(512)` | yes |  |  |
| `user_id` | `uniqueidentifier` |  | FK -> users |  |

**Unique:** `(code_hash)` where `consumed_at IS NULL`

**Indexes:** `(expires_at)`; `(user_id)`; `(tenant_id, user_id)`

## Org Structure (8 tables)

### `legal_entities`

Companies/legal entities inside a tenant (user-facing term: "Company") - the scoping boundary for departments, positions, employees, Time Off policies, payroll context, and timezone.

Entity `OrgStructure.LegalEntity` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `parent_legal_entity_id` | `uniqueidentifier` | yes | FK -> legal_entities |  |
| `name` | `nvarchar(200)` |  |  | Company legal name |
| `registration_number` | `nvarchar(50)` | yes |  |  |
| `currency_code` | `nvarchar(3)` |  |  | ISO 4217 currency |
| `timezone` | `nvarchar(50)` | yes |  | IANA timezone for the Company; primary timezone for schedule interpretation, attendance reconciliation, late rules, overtime, and Time Off conversion |
| `default_language` | `nvarchar(10)` |  |  | e.g., `en`; default `en-US` |
| `date_format` | `nvarchar(20)` |  |  | Company display preference; default `DD MMM YYYY` |
| `week_start_day` | `int` |  |  | 1-7, implementation-defined mapping; default `1` |
| `is_active` | `bit` |  |  |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `break_duration_minutes` | `int` | yes |  |  |
| `company_code` | `nvarchar(20)` | yes |  |  |
| `country_code` | `nvarchar(3)` |  |  |  |
| `email` | `nvarchar(254)` | yes |  |  |
| `financial_year_start_month` | `int` |  |  | default `1` |
| `is_primary` | `bit` |  |  |  |
| `office_address` | `nvarchar(500)` | yes |  |  |
| `office_latitude` | `float` | yes |  |  |
| `office_longitude` | `float` | yes |  |  |
| `phone_number` | `nvarchar(20)` | yes |  |  |
| `standard_working_days` | `nvarchar(max)` |  |  | default `[1,2,3,4,5]`; JSON |
| `tax_registration_number` | `nvarchar(80)` | yes |  |  |
| `time_format` | `nvarchar(10)` |  |  | `12h`, `24h`; default `12h` |
| `updated_at` | `datetimeoffset` | yes |  |  |
| `vat_gst_number` | `nvarchar(50)` | yes |  |  |
| `website` | `nvarchar(255)` | yes |  |  |
| `work_end_time` | `time` | yes |  |  |
| `work_start_time` | `time` | yes |  |  |
| `xmin` | `rowversion` |  |  | Concurrency token (SQL Server `rowversion`; the name is historical) |

**Unique:** `(tenant_id, company_code)` where `company_code IS NOT NULL`; `(tenant_id, name)`; `(tenant_id, registration_number)` where `registration_number IS NOT NULL`

**Indexes:** `(parent_legal_entity_id)`; `(tenant_id)`

**Checks:** `break_duration_minutes IS NULL OR break_duration_minutes >= 0`; `financial_year_start_month BETWEEN 1 AND 12`; `(office_latitude IS NULL AND office_longitude IS NULL) OR (office_latitude IS NOT NULL AND office_longitude IS NOT NULL AND office_latitude BETWEEN -90 AND 90 AND office_longitude BETWEEN -180 AND 180)`; `week_start_day BETWEEN 1 AND 7`; `(work_start_time IS NULL AND work_end_time IS NULL) OR (work_start_time IS NOT NULL AND work_end_time IS NOT NULL)`

### `departments`

Organizational units within a legal entity, used to group employees and positions and to route approvals and reports.

Entity `OrgStructure.Department` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `legal_entity_id` | `uniqueidentifier` |  | FK -> legal_entities |  |
| `name` | `nvarchar(100)` |  |  | Unique within legal entity |
| `code` | `nvarchar(20)` | yes |  | Stable short identifier; unique within legal entity |
| `parent_department_id` | `uniqueidentifier` | yes | FK -> departments | Self-reference |
| `head_position_id` | `uniqueidentifier` | yes | FK -> positions | Must be a `unique`-type position |
| `is_active` | `bit` |  |  |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `updated_at` | `datetimeoffset` | yes |  |  |
| `xmin` | `rowversion` |  |  | Concurrency token (SQL Server `rowversion`; the name is historical) |
| `code_lower` | `nvarchar(20)` | yes |  | Persisted computed column `lower(code)`, created by raw SQL; unique per tenant and legal entity |

**Unique:** `(tenant_id, legal_entity_id, name)`

**Indexes:** `(head_position_id)`; `(legal_entity_id)`; `(parent_department_id)`; `(tenant_id)`; `(tenant_id, legal_entity_id)`

### `positions`

First-class org seats defining the reporting hierarchy; legal-entity-scoped.

Entity `OrgStructure.Position` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `legal_entity_id` | `uniqueidentifier` | yes | FK -> legal_entities |  |
| `name` | `nvarchar(100)` |  |  | Position name; unique within legal entity |
| `code` | `nvarchar(5)` | yes |  | Stable tenant-unique identifier for import and integrations |
| `position_type` | `nvarchar(20)` |  |  | `unique`, `pooled`; default `unique` |
| `max_occupancy` | `int` |  |  | Must be `1` for `unique`; >= `1` for `pooled`; default `1` |
| `department_id` | `uniqueidentifier` | yes | FK -> departments |  |
| `reports_to_position_id` | `uniqueidentifier` | yes | FK -> positions | Current reporting snapshot; self-referencing FK to a same-legal-entity `unique` position, nullable for root positions |
| `is_active` | `bit` |  |  | default `true` |
| `created_at` | `datetimeoffset` |  |  |  |
| `updated_at` | `datetimeoffset` | yes |  |  |
| `created_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `default_role_id` | `uniqueidentifier` | yes | FK -> roles |  |
| `deleted_at` | `datetimeoffset` | yes |  |  |
| `is_deleted` | `bit` |  |  |  |
| `xmin` | `rowversion` |  |  | Concurrency token (SQL Server `rowversion`; the name is historical) |

**Unique:** `(tenant_id, legal_entity_id, code)` where `code IS NOT NULL AND legal_entity_id IS NOT NULL`; `(tenant_id, legal_entity_id, name)` where `legal_entity_id IS NOT NULL`

**Indexes:** `(created_by_id)`; `(default_role_id)`; `(department_id)`; `(legal_entity_id)`; `(reports_to_position_id)`; `(tenant_id)`; `(tenant_id, legal_entity_id)`; `(tenant_id, legal_entity_id, department_id)`

### `position_access_templates`

Persistence for the "Grant system access from this position" rules; generates `user_roles` grants or `access_grant_requests` on employee movement.

Entity `OrgStructure.PositionAccessTemplate` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `position_id` | `uniqueidentifier` |  | FK -> positions |  |
| `role_id` | `uniqueidentifier` |  | FK -> roles |  |
| `requires_approval` | `bit` |  |  | True for sensitive or broad grants that must be confirmed by access authority; default `false` |
| `is_active` | `bit` |  |  | Inactive templates are ignored for future assignments; default `true` |
| `created_at` | `datetimeoffset` |  |  |  |
| `updated_at` | `datetimeoffset` | yes |  |  |

**Unique:** `(tenant_id, position_id)`

**Indexes:** `(position_id)`; `(role_id)`; `(tenant_id)`

### `management_coverage_records`

Single source for employee visibility and Phase 1 approval routing.

Entity `OrgStructure.ManagementCoverageRecord` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `legal_entity_id` | `uniqueidentifier` |  | FK -> legal_entities | selected Company context |
| `owner_position_id` | `uniqueidentifier` |  | FK -> positions | position that can manage the covered target |
| `covered_target_type` | `nvarchar(20)` |  |  | `Position`, `Department`, `Company` |
| `covered_position_id` | `uniqueidentifier` | yes | FK -> positions | required when target type is `Position` |
| `covered_department_id` | `uniqueidentifier` | yes | FK -> departments | required when target type is `Department` |
| `owner_order` | `int` |  |  | Internal ordering only: 1 = Primary owner, 2 = Backup owner 1, 3 = Backup owner 2; default `1` |
| `source` | `nvarchar(30)` |  |  | `ReportingStructure` or `Manual` |
| `is_locked` | `bit` |  |  | True for generated reporting-structure coverage; default `true` |
| `status` | `nvarchar(20)` |  |  | `active`, `inactive`; default `active` |
| `created_at` | `datetimeoffset` |  |  |  |
| `updated_at` | `datetimeoffset` | yes |  |  |
| `responsible_employee_id` | `uniqueidentifier` | yes | FK -> employees |  |

**Unique:** `(tenant_id, legal_entity_id, owner_order)` where `covered_target_type = 'Company' AND status = 'active'`; `(tenant_id, legal_entity_id, covered_department_id, owner_order)` where `covered_target_type = 'Department' AND status = 'active' AND covered_department_id IS NOT NULL`; `(tenant_id, legal_entity_id, covered_position_id, owner_order)` where `covered_target_type = 'Position' AND status = 'active' AND covered_position_id IS NOT NULL`

**Indexes:** `(covered_department_id)`; `(covered_position_id)`; `(legal_entity_id)`; `(owner_position_id)`; `(responsible_employee_id)`; `(tenant_id)`; `(tenant_id, legal_entity_id, owner_position_id)`

### `position_reporting_history`

Effective-dated reporting relationship history between positions.

Entity `OrgStructure.PositionReportingHistory` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `position_id` | `uniqueidentifier` |  | FK -> positions |  |
| `reports_to_position_id` | `uniqueidentifier` | yes | FK -> positions | Null for root positions |
| `effective_from` | `date` |  |  | Start date for this reporting relationship |
| `effective_to` | `date` | yes |  | Null means current open reporting relationship |
| `created_at` | `datetimeoffset` |  |  |  |
| `change_reason` | `nvarchar(250)` | yes |  |  |
| `created_by_user_id` | `uniqueidentifier` | yes | FK -> users |  |

**Indexes:** `(created_by_user_id)`; `(position_id)`; `(reports_to_position_id)`; `(tenant_id)`; `(tenant_id, position_id, effective_from, effective_to)`

### `position_assignments`

Effective-dated employee placement into positions.

Entity `CoreHr.PositionAssignment` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `employee_id` | `uniqueidentifier` |  | FK -> employees |  |
| `position_id` | `uniqueidentifier` |  | FK -> positions |  |
| `assignment_kind` | `nvarchar(30)` |  |  | `PrimaryEmployment`, `AdditionalAuthority` |
| `effective_from` | `date` |  |  | Start date for this assignment |
| `effective_to` | `date` | yes |  | Null means current open assignment |
| `assignment_status` | `nvarchar(20)` |  |  | `active`, `planned`, `ended`, `cancelled` |
| `created_at` | `datetimeoffset` |  |  |  |
| `updated_at` | `datetimeoffset` | yes |  |  |
| `change_reason` | `nvarchar(max)` | yes |  |  |
| `created_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `deleted_at` | `datetimeoffset` | yes |  |  |
| `is_deleted` | `bit` |  |  |  |
| `reports_to_employee_id` | `uniqueidentifier` | yes | FK -> employees |  |

**Unique:** `(employee_id)` where `assignment_kind = 'PrimaryEmployment' AND assignment_status = 'active'`

**Indexes:** `(created_by_id)`; `(position_id)`; `(reports_to_employee_id)`; `(tenant_id, employee_id)`; `(tenant_id, position_id, assignment_status)`

### `employee_hierarchy_closure`

Current derived reporting tree for fast hierarchy queries (rebuildable; not source of truth).

Entity `CoreHr.EmployeeHierarchyClosure` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `tenant_id` | `uniqueidentifier` |  | PK, FK -> tenants |  |
| `ancestor_employee_id` | `uniqueidentifier` |  | PK, FK -> employees | Resolved manager/ancestor employee |
| `descendant_employee_id` | `uniqueidentifier` |  | PK, FK -> employees | Resolved subordinate employee |
| `depth` | `int` |  |  | `1` for direct reports, greater than `1` for indirect reports |
| `source_position_assignment_id` | `uniqueidentifier` |  | FK -> position_assignments | that produced the descendant placement |
| `generated_at` | `datetimeoffset` |  |  | When this row was generated |

**Primary key:** `(tenant_id, ancestor_employee_id, descendant_employee_id)`

**Indexes:** `(ancestor_employee_id)`; `(descendant_employee_id)`; `(source_position_assignment_id)`; `(tenant_id, descendant_employee_id)`; `(tenant_id, ancestor_employee_id, depth)`

## Core HR (14 tables)

*Documented earlier but not in the code (definitions kept in [Appendix A](#appendix-a---documented-tables-that-are-not-in-the-code)):* `employee_custom_fields`, `employee_lifecycle_events`, `employee_work_history`, `employee_assignment_history`, `employee_transfers`.

### `employees`

Master employee record - the HR profile behind every person in the system (identity, employment type/status, work mode, key dates). Most HR, attendance, leave and work tables reference it.

Entity `CoreHr.Employee` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `user_id` | `uniqueidentifier` |  | FK -> users |  |
| `employee_number` | `nvarchar(20)` |  |  | Unique per tenant |
| `first_name` | `nvarchar(100)` |  |  |  |
| `last_name` | `nvarchar(100)` |  |  |  |
| `email` | `nvarchar(255)` |  |  | Work email |
| `phone` | `nvarchar(20)` | yes |  |  |
| `date_of_birth` | `date` | yes |  |  |
| `gender` | `nvarchar(10)` | yes |  |  |
| `nationality_id` | `uniqueidentifier` | yes |  | No lookup table exists (`countries` was not built) |
| `department_id` | `uniqueidentifier` | yes | FK -> departments | current profile snapshot derived from active position when available |
| `legal_entity_id` | `uniqueidentifier` | yes | FK -> legal_entities |  |
| `hire_date` | `date` |  |  |  |
| `probation_end_date` | `date` | yes |  |  |
| `termination_date` | `date` | yes |  |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `updated_at` | `datetimeoffset` | yes |  |  |
| `is_deleted` | `bit` |  |  | Soft delete |
| `display_timezone` | `nvarchar(50)` | yes |  | IANA timezone for UI display only; does not change schedule interpretation, attendance rules, or deductions |
| `created_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `deleted_at` | `datetimeoffset` | yes |  |  |
| `employment_status_id` | `int` |  |  |  |
| `employment_type_id` | `int` |  |  |  |
| `work_mode_id` | `uniqueidentifier` | yes | FK -> tenant_work_modes |  |
| `xmin` | `rowversion` |  |  | Concurrency token (SQL Server `rowversion`; the name is historical) |

**Unique:** `(tenant_id, employee_number)`; `(user_id, legal_entity_id)`

**Indexes:** `(created_by_id)`; `(department_id)`; `(legal_entity_id)`; `(user_id)`; `(work_mode_id)`

### `employee_addresses`

Employee postal addresses (permanent, current, emergency) kept off the main profile row.

Entity `CoreHr.EmployeeAddress` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `employee_id` | `uniqueidentifier` |  | FK -> employees |  |
| `address_type` | `nvarchar(20)` |  |  | `permanent`, `current`, `emergency` |
| `address_json` | `nvarchar(max)` |  |  | Street, city, state, postal, country; JSON |
| `is_primary` | `bit` |  |  |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `created_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `deleted_at` | `datetimeoffset` | yes |  |  |
| `is_deleted` | `bit` |  |  |  |
| `updated_at` | `datetimeoffset` | yes |  |  |

**Indexes:** `(created_by_id)`; `(employee_id)`; `(tenant_id, employee_id)`

### `employee_bank_details`

Employee bank accounts for salary payment; account numbers stored encrypted (AES-256).

Entity `CoreHr.EmployeeBankDetail` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `employee_id` | `uniqueidentifier` |  | FK -> employees |  |
| `bank_name` | `nvarchar(100)` |  |  |  |
| `branch_name` | `nvarchar(100)` |  |  |  |
| `account_number_encrypted` | `nvarchar(500)` |  |  | **Encrypted** via `IEncryptionService` (AES-256) |
| `routing_number` | `nvarchar(20)` | yes |  |  |
| `is_primary` | `bit` |  |  |  |
| `account_holder_name` | `nvarchar(100)` |  |  |  |
| `account_type` | `nvarchar(30)` |  |  |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `created_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `deleted_at` | `datetimeoffset` | yes |  |  |
| `is_deleted` | `bit` |  |  |  |
| `updated_at` | `datetimeoffset` | yes |  |  |

**Indexes:** `(created_by_id)`; `(employee_id)`; `(tenant_id, employee_id)`

### `employee_dependents`

Employee family members/dependents for HR records and benefits.

Entity `CoreHr.EmployeeDependent` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `employee_id` | `uniqueidentifier` |  | FK -> employees |  |
| `name` | `nvarchar(100)` |  |  |  |
| `relationship` | `nvarchar(20)` |  |  | `spouse`, `child`, `parent`, `other` |
| `date_of_birth` | `date` |  |  |  |
| `is_emergency_contact` | `bit` |  |  |  |
| `phone` | `nvarchar(20)` | yes |  |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `created_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `deleted_at` | `datetimeoffset` | yes |  |  |
| `is_deleted` | `bit` |  |  |  |
| `updated_at` | `datetimeoffset` | yes |  |  |

**Indexes:** `(created_by_id)`; `(employee_id)`; `(tenant_id, employee_id)`

### `employee_emergency_contacts`

Who to contact in an emergency for each employee.

Entity `CoreHr.EmployeeEmergencyContact` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `employee_id` | `uniqueidentifier` |  | FK -> employees |  |
| `name` | `nvarchar(100)` |  |  |  |
| `relationship` | `nvarchar(30)` |  |  |  |
| `phone` | `nvarchar(20)` |  |  |  |
| `email` | `nvarchar(255)` | yes |  |  |
| `is_primary` | `bit` |  |  |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `created_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `deleted_at` | `datetimeoffset` | yes |  |  |
| `is_deleted` | `bit` |  |  |  |
| `updated_at` | `datetimeoffset` | yes |  |  |

**Indexes:** `(created_by_id)`; `(employee_id)`; `(tenant_id, employee_id)`

### `offboarding_records`

Tracks an employee's exit process - reason, last working day, knowledge-transfer risk, penalties, exit interview, and completion status.

Entity `CoreHr.OffboardingRecord` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `employee_id` | `uniqueidentifier` |  | FK -> employees |  |
| `reason` | `nvarchar(30)` |  |  | `resignation`, `termination`, `retirement`, `contract_end` |
| `last_working_date` | `date` |  |  |  |
| `knowledge_risk_level` | `nvarchar(10)` |  |  | `low`, `medium`, `high`, `critical` |
| `exit_interview_notes` | `nvarchar(max)` | yes |  |  |
| `penalties_json` | `nvarchar(max)` |  |  | Outstanding loans, notice period, asset recovery, knowledge-transfer bypass penalties, etc.; default `{}`; JSON |
| `status` | `nvarchar(20)` |  |  | `initiated`, `in_progress`, `completed`, `cancelled` |
| `created_at` | `datetimeoffset` |  |  |  |
| `checklist_template_id` | `uniqueidentifier` | yes | FK -> checklist_templates |  |
| `completed_at` | `datetimeoffset` | yes |  |  |
| `initiated_by_id` | `uniqueidentifier` |  | FK -> users |  |
| `notes` | `nvarchar(max)` | yes |  |  |
| `previous_employment_status_id` | `int` | yes |  |  |
| `rehire_eligibility` | `nvarchar(20)` | yes |  |  |
| `updated_at` | `datetimeoffset` | yes |  |  |

**Unique:** `(tenant_id, employee_id)` where `status IN ('initiated','in_progress')`

**Indexes:** `(checklist_template_id)`; `(employee_id)`; `(initiated_by_id)`; `(tenant_id, employee_id, status)`

### `onboarding_drafts`

Pre-invite onboarding records. Drafts hold the pending employee/job/schedule/checklist state before the system creates the employee, user account, invitation token, activated checklist tasks, or policy assignments.

Entity `CoreHr.OnboardingDraft` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `work_email` | `nvarchar(320)` |  |  | Work email to use for the eventual invitation |
| `legal_entity_id` | `uniqueidentifier` |  | FK -> legal_entities |  |
| `department_id` | `uniqueidentifier` | yes | FK -> departments | Null when derived from position or not yet selected |
| `position_id` | `uniqueidentifier` | yes | FK -> positions | Null until assignment is selected |
| `employment_type` | `nvarchar(30)` |  |  | e.g., `full_time`, `part_time`, `contractor`, `intern` |
| `start_date` | `date` | yes |  | Planned start date |
| `employee_number` | `nvarchar(20)` | yes |  | Null when auto-generated at final creation |
| `selected_template_id` | `uniqueidentifier` | yes | FK -> checklist_templates | Null until checklist selection |
| `edited_tasks_json` | `nvarchar(max)` | yes |  | Editable task set copied from template and modified for this pending employee; JSON |
| `status` | `nvarchar(30)` |  |  | `draft`, `waiting_for_seat`, `waiting_for_position_approval`, `cancelled`, `finalized` |
| `draft_reason` | `nvarchar(50)` | yes |  | `saved_manually`, `waiting_for_seat`, `waiting_for_position_approval` |
| `last_saved_step` | `nvarchar(50)` |  |  | Last completed UI/workflow step for resume |
| `started_by_id` | `uniqueidentifier` |  | FK -> users | only the creator's own drafts are shown in My Drafts |
| `created_at` | `datetimeoffset` |  |  |  |
| `updated_at` | `datetimeoffset` | yes |  |  |
| `finalized_at` | `datetimeoffset` | yes |  | timestamp when final employee creation succeeds |
| `avatar_file_id` | `uniqueidentifier` | yes | FK -> file_records |  |
| `created_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `deleted_at` | `datetimeoffset` | yes |  |  |
| `first_name` | `nvarchar(100)` |  |  |  |
| `is_deleted` | `bit` |  |  |  |
| `last_name` | `nvarchar(100)` |  |  |  |
| `location_capture_override` | `bit` | yes |  |  |
| `photo_required_override` | `bit` | yes |  |  |
| `reports_to_employee_id` | `uniqueidentifier` | yes | FK -> employees |  |
| `work_mode_id` | `uniqueidentifier` | yes | FK -> tenant_work_modes |  |
| `xmin` | `rowversion` |  |  | Concurrency token (SQL Server `rowversion`; the name is historical) |

**Indexes:** `(avatar_file_id)`; `(created_by_id)`; `(department_id)`; `(legal_entity_id)`; `(position_id)`; `(reports_to_employee_id)`; `(selected_template_id)`; `(started_by_id)`; `(work_mode_id)`; `(tenant_id, started_by_id)`; `(tenant_id, status)`

### `bulk_onboarding_batches`

One CSV upload's worth of prospective employees, from upload through validation, background
draft creation, and background finalize. Column mapping is ephemeral (this-batch-only, never
reused across uploads).

Entity `CoreHr.BulkOnboardingBatch` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `legal_entity_id` | `uniqueidentifier` |  | FK -> legal_entities | batch-level default for every row |
| `default_employment_type` | `nvarchar(30)` | yes |  | batch-level default, CSV column can override per row |
| `default_work_mode_id` | `uniqueidentifier` | yes | FK -> tenant_work_modes | batch-level default, CSV column can override per row |
| `default_checklist_template_id` | `uniqueidentifier` | yes | FK -> checklist_templates | batch-level default, CSV column can override per row |
| `original_file_name` | `nvarchar(255)` |  |  | Display only |
| `status` | `nvarchar(30)` |  |  | `mapping_pending`, `validated`, `draft_creation_pending`, `drafts_created`, `finalize_pending`, `finalize_completed` |
| `total_rows` | `int` |  |  |  |
| `valid_rows` | `int` | yes |  | Null until validated |
| `invalid_rows` | `int` | yes |  | Null until validated |
| `created_by_user_id` | `uniqueidentifier` |  | FK -> users |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `updated_at` | `datetimeoffset` | yes |  |  |
| `completed_at` | `datetimeoffset` | yes |  | set when finalize_completed |
| `column_mapping_json` | `nvarchar(max)` | yes |  | JSON |
| `created_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `deleted_at` | `datetimeoffset` | yes |  |  |
| `is_deleted` | `bit` |  |  |  |
| `resolution_state_json` | `nvarchar(max)` | yes |  | JSON |
| `selected_draft_ids_json` | `nvarchar(max)` | yes |  | JSON |
| `xmin` | `rowversion` |  |  | Concurrency token (SQL Server `rowversion`; the name is historical) |

**Indexes:** `(created_by_id)`; `(created_by_user_id)`; `(default_checklist_template_id)`; `(default_work_mode_id)`; `(legal_entity_id)`; `(tenant_id, status)`

### `bulk_onboarding_batch_rows`

One CSV row's parsed data, resolution, and lifecycle status within a `bulk_onboarding_batches`
batch. Bulk-created drafts are ordinary `onboarding_drafts` rows (see that table) linked back
here by `onboarding_draft_id` - they also appear in the normal My Drafts list.

Entity `CoreHr.BulkOnboardingBatchRow` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `batch_id` | `uniqueidentifier` |  | FK -> bulk_onboarding_batches |  |
| `row_number` | `int` |  |  | 1-based, matches the CSV row for error reporting |
| `resolved_department_id` | `uniqueidentifier` | yes | FK -> departments | resolved at validation time by department name |
| `resolved_position_id` | `uniqueidentifier` | yes | FK -> positions | resolved at validation time by position name |
| `resolved_template_id` | `uniqueidentifier` | yes | FK -> checklist_templates | resolved checklist template, row override of the batch default |
| `status` | `nvarchar(30)` |  |  | `pending_mapping`, `valid`, `invalid`, `draft_created`, `draft_failed`, `finalized`, `waiting_for_seat`, `waiting_for_position_approval`, `finalize_failed` |
| `error_message` | `nvarchar(max)` | yes |  |  |
| `onboarding_draft_id` | `uniqueidentifier` | yes | FK -> onboarding_drafts |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `updated_at` | `datetimeoffset` | yes |  |  |
| `created_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `deleted_at` | `datetimeoffset` | yes |  |  |
| `is_deleted` | `bit` |  |  |  |
| `raw_data_json` | `nvarchar(max)` |  |  | JSON |
| `resolved_reports_to_employee_id` | `uniqueidentifier` | yes | FK -> employees |  |
| `resolved_work_mode_id` | `uniqueidentifier` | yes | FK -> tenant_work_modes |  |
| `xmin` | `rowversion` |  |  | Concurrency token (SQL Server `rowversion`; the name is historical) |

**Unique:** `(tenant_id, batch_id, row_number)`

**Indexes:** `(batch_id)`; `(created_by_id)`; `(onboarding_draft_id)`; `(resolved_department_id)`; `(resolved_position_id)`; `(resolved_reports_to_employee_id)`; `(resolved_template_id)`; `(resolved_work_mode_id)`; `(tenant_id, status)`

### `employee_checklist_tasks`

Individual onboarding/offboarding checklist tasks instantiated for a specific employee, with owner and due date.

Entity `CoreHr.EmployeeChecklistTask` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `employee_id` | `uniqueidentifier` |  | FK -> employees |  |
| `template_id` | `uniqueidentifier` | yes | FK -> checklist_templates | Null for manual task |
| `lifecycle_type` | `nvarchar(20)` |  |  | `onboarding` or `offboarding` |
| `task_title` | `nvarchar(200)` |  |  |  |
| `owner_type` | `nvarchar(30)` |  |  | `employee`, `manager`, `hr`, `it`, `custom_user` |
| `sequence` | `int` | yes |  | display/order value |
| `assigned_to_id` | `uniqueidentifier` |  | FK -> users |  |
| `due_date` | `date` |  |  |  |
| `status` | `nvarchar(20)` |  |  | `pending`, `in_progress`, `completed`, `bypassed` |
| `completed_at` | `datetimeoffset` | yes |  |  |
| `attachment_file_ids_json` | `nvarchar(max)` | yes |  | JSON |
| `bypass_penalty_description` | `nvarchar(500)` | yes |  |  |
| `category` | `nvarchar(40)` | yes |  |  |
| `description` | `nvarchar(max)` | yes |  |  |
| `is_bypassable` | `bit` |  |  | default `false` |
| `is_required` | `bit` |  |  | default `true` |
| `offboarding_record_id` | `uniqueidentifier` | yes | FK -> offboarding_records |  |
| `priority` | `nvarchar(20)` | yes |  |  |
| `work_task_id` | `uniqueidentifier` | yes | FK -> tasks |  |

**Unique:** `(work_task_id)` where `work_task_id IS NOT NULL`

**Indexes:** `(assigned_to_id)`; `(employee_id)`; `(offboarding_record_id)`; `(template_id)`; `(tenant_id, offboarding_record_id)`; `(tenant_id, employee_id, lifecycle_type, sequence)`

### `checklist_templates`

Reusable onboarding/offboarding checklist definitions that get instantiated as `employee_checklist_tasks` for new joiners and leavers.

Entity `CoreHr.ChecklistTemplate` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `name` | `nvarchar(100)` |  |  |  |
| `template_type` | `nvarchar(20)` |  |  | `onboarding` or `offboarding` |
| `department_id` | `uniqueidentifier` | yes | FK -> departments | nullable - global template |
| `tasks_json` | `nvarchar(max)` |  |  | Task definitions: title, owner type, due rule, and sequence; JSON |
| `is_active` | `bit` |  |  | default `true` |
| `legal_entity_id` | `uniqueidentifier` | yes | FK -> legal_entities |  |
| `position_id` | `uniqueidentifier` | yes | FK -> positions |  |

**Indexes:** `(department_id)`; `(legal_entity_id)`; `(position_id)`; `(tenant_id, department_id)`; `(tenant_id, position_id)`; `(tenant_id, template_type, is_active)`; `(tenant_id, legal_entity_id, template_type, is_active)`

### `offboarding_task_bypass_requests`

A request to skip an offboarding checklist task: one named approver and at most one pending request per task (2026-08-17 offboarding-execution design).

Entity `CoreHr.OffboardingTaskBypassRequest` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `approver_id` | `uniqueidentifier` |  | FK -> users |  |
| `bypass_reason` | `nvarchar(500)` |  |  |  |
| `decided_at` | `datetimeoffset` | yes |  |  |
| `decision_comment` | `nvarchar(500)` | yes |  |  |
| `employee_checklist_task_id` | `uniqueidentifier` |  | FK -> employee_checklist_tasks |  |
| `offboarding_record_id` | `uniqueidentifier` |  | FK -> offboarding_records |  |
| `penalty_description` | `nvarchar(500)` | yes |  |  |
| `prior_task_status` | `nvarchar(20)` |  |  | `pending`, `in_progress`, `completed`, `bypassed` |
| `requested_at` | `datetimeoffset` |  |  |  |
| `requested_by_id` | `uniqueidentifier` |  | FK -> users |  |
| `status` | `nvarchar(20)` |  |  | `pending`, `approved`, `rejected`, `cancelled` |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |

**Unique:** `(employee_checklist_task_id)` where `status = 'pending'`

**Indexes:** `(approver_id)`; `(offboarding_record_id)`; `(requested_by_id)`; `(tenant_id, approver_id, status)`

### `reporting_manager_changes`

Immutable history for a direct reporting-manager change. This is separate from position assignment history because changing a manager is not a position transfer.

Entity `CoreHr.ReportingManagerChange` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `batch_id` | `uniqueidentifier` |  |  |  |
| `change_reason` | `nvarchar(500)` | yes |  |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `created_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `deleted_at` | `datetimeoffset` | yes |  |  |
| `effective_at` | `datetimeoffset` |  |  |  |
| `employee_id` | `uniqueidentifier` |  | FK -> employees |  |
| `is_deleted` | `bit` |  |  |  |
| `legal_entity_id` | `uniqueidentifier` |  | FK -> legal_entities |  |
| `new_manager_employee_id` | `uniqueidentifier` |  | FK -> employees |  |
| `previous_manager_employee_id` | `uniqueidentifier` | yes | FK -> employees |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `updated_at` | `datetimeoffset` | yes |  |  |

**Indexes:** `(created_by_id)`; `(employee_id)`; `(legal_entity_id)`; `(new_manager_employee_id)`; `(previous_manager_employee_id)`; `(tenant_id, batch_id)`; `(tenant_id, employee_id, effective_at)`

### `seat_increase_requests`

A request to raise the company's included seat count, raised automatically when an onboarding draft (wizard or bulk) has to wait because every seat is in use. One pending request covers everyone waiting: billing managers (billing:manage) approve it in the Inbox, which raises `TenantSubscription.IncludedSeats` by the number of people waiting at that moment (stored in `RequestedSeats`).

Entity `CoreHr.SeatIncreaseRequest` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `decided_at` | `datetimeoffset` | yes |  |  |
| `decided_by_user_id` | `uniqueidentifier` | yes | FK -> users |  |
| `decision_note` | `nvarchar(500)` | yes |  |  |
| `onboarding_draft_id` | `uniqueidentifier` | yes | FK -> onboarding_drafts |  |
| `reason` | `nvarchar(500)` | yes |  |  |
| `requested_at` | `datetimeoffset` |  |  |  |
| `requested_by_user_id` | `uniqueidentifier` |  | FK -> users |  |
| `requested_seats` | `int` |  |  |  |
| `seats_at_request` | `int` | yes |  |  |
| `status` | `nvarchar(20)` |  |  | `pending`, `approved`, `rejected` |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |

**Unique:** `(tenant_id, onboarding_draft_id)` where `status = 'pending' AND onboarding_draft_id IS NOT NULL`

**Indexes:** `(decided_by_user_id)`; `(onboarding_draft_id)`; `(requested_by_user_id)`; `(tenant_id, status)`

## Time Off (13 tables)

> The product term is "Time Off"; the code and tables use **`leave_*`**. Balance unit in the code: **hours** (`decimal`) for entitlement, used, pending, carried-forward, request and day-allocation fields. The earlier plan (`time_off_*`, minutes) is in Appendix A.
>
> A policy (`leave_policies`) has dated versions and dated assignments; the entitlement row per employee, type and year is the balance.

*Documented earlier but not in the code (definitions kept in [Appendix A](#appendix-a---documented-tables-that-are-not-in-the-code)):* `time_off_types`, `time_off_policies`, `time_off_policy_rules`, `time_off_policy_assignments`, `time_off_entitlements`, `time_off_requests`, `time_off_balances_audit`.

### `leave_approval_delegates`

An approver's stand-in for a date range: requests that would go to the approver go to the delegate.

Entity `Leave.Request.LeaveApprovalDelegate` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `approver_employee_id` | `uniqueidentifier` |  | FK -> employees |  |
| `delegate_employee_id` | `uniqueidentifier` |  | FK -> employees |  |
| `end_date` | `date` |  |  |  |
| `start_date` | `date` |  |  |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |

**Indexes:** `(approver_employee_id)`; `(delegate_employee_id)`; `(tenant_id, approver_employee_id)`

### `leave_balance_audits`

Ledger of every change to a leave balance (hours changed, balance after, reason, related request). Policy credits also carry the policy version, leave year and months covered.

Entity `Leave.BalanceAudit.LeaveBalanceAudit` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `balance_after` | `decimal(8,2)` |  |  |  |
| `change_type` | `nvarchar(20)` |  |  | `accrual`, `deduction`, `carry_forward`, `forfeiture`, `adjustment` |
| `covers_from_month` | `int` | yes |  |  |
| `covers_to_month` | `int` | yes |  |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `created_by` | `uniqueidentifier` | yes |  |  |
| `employee_id` | `uniqueidentifier` |  | FK -> employees |  |
| `hours_changed` | `decimal(8,2)` |  |  |  |
| `leave_policy_id` | `uniqueidentifier` | yes | FK -> leave_policies |  |
| `leave_policy_version_id` | `uniqueidentifier` | yes | FK -> leave_policy_versions |  |
| `leave_type_id` | `uniqueidentifier` |  | FK -> leave_types |  |
| `reason` | `nvarchar(500)` | yes |  |  |
| `related_request_id` | `uniqueidentifier` | yes | FK -> leave_requests |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `year` | `int` | yes |  |  |

**Indexes:** `(employee_id)`; `(leave_policy_id)`; `(leave_policy_version_id)`; `(leave_type_id)`; `(related_request_id)`; `(tenant_id, employee_id, leave_type_id)`; `(tenant_id, employee_id, leave_type_id, year)`

**Checks:** `(covers_from_month IS NULL AND covers_to_month IS NULL) OR (covers_from_month BETWEEN 1 AND 12 AND covers_to_month BETWEEN covers_from_month AND 12)`

### `leave_blackout_periods`

A company blackout (MTG-12): days HR sets once, such as year-end closing or audit week. Unlike a policy blackout (`LeavePolicyBlackoutPeriod`, a hard block) it only warns: the employee can still submit and the approver decides (DEC-130). Approved leave inside it is never cancelled (DEC-131). Scope (DEC-134): the whole tenant by default; each non-empty id list narrows it, an empty list means all.

Entity `Leave.Blackout.LeaveBlackoutPeriod` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `created_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `deleted_at` | `datetimeoffset` | yes |  |  |
| `end_date` | `date` |  |  |  |
| `is_active` | `bit` |  |  |  |
| `is_deleted` | `bit` |  |  |  |
| `name` | `nvarchar(100)` |  |  |  |
| `reason` | `nvarchar(200)` | yes |  |  |
| `start_date` | `date` |  |  |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `updated_at` | `datetimeoffset` | yes |  |  |

**Indexes:** `(created_by_id)`; `(tenant_id, start_date, end_date)`

**Checks:** `end_date >= start_date`

### `leave_entitlements`

An employee's balance for one leave type and year: total, used, pending and carried-forward hours, with the policy version that produced it.

Entity `Leave.Entitlement.LeaveEntitlement` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `carried_forward_hours` | `decimal(8,2)` |  |  |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `employee_id` | `uniqueidentifier` |  | FK -> employees |  |
| `leave_policy_id` | `uniqueidentifier` | yes | FK -> leave_policies |  |
| `leave_policy_version_id` | `uniqueidentifier` | yes | FK -> leave_policy_versions |  |
| `leave_type_id` | `uniqueidentifier` |  | FK -> leave_types |  |
| `manual_reason` | `nvarchar(max)` | yes |  |  |
| `pending_hours` | `decimal(8,2)` |  |  |  |
| `source` | `nvarchar(10)` |  |  |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `total_hours` | `decimal(8,2)` |  |  |  |
| `updated_at` | `datetimeoffset` | yes |  |  |
| `used_hours` | `decimal(8,2)` |  |  |  |
| `year` | `int` |  |  |  |
| `xmin` | `rowversion` |  |  | Concurrency token (SQL Server `rowversion`; the name is historical) |

**Unique:** `(tenant_id, employee_id, leave_type_id, year)`

**Indexes:** `(employee_id)`; `(leave_policy_id)`; `(leave_policy_version_id)`; `(leave_type_id)`

### `leave_policies`

Stable identity of a policy for exactly one leave type. Every rule lives on its dated `LeavePolicyVersion` rows; who it applies to lives on `LeavePolicyAssignment` rows.

Entity `Leave.Policy.LeavePolicy` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `description` | `nvarchar(1000)` | yes |  |  |
| `is_active` | `bit` |  |  |  |
| `leave_type_id` | `uniqueidentifier` |  | FK -> leave_types |  |
| `name` | `nvarchar(150)` |  |  |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `updated_at` | `datetimeoffset` | yes |  |  |
| `xmin` | `rowversion` |  |  | Concurrency token (SQL Server `rowversion`; the name is historical) |

**Indexes:** `(leave_type_id)`; `(tenant_id)`; `(tenant_id, leave_type_id)`

### `leave_policy_assignments`

Applies a policy to a company (legal entity), department, position or employee for the policy's leave type. Dated so resolving a past day always gives the same answer: replacing or removing an assignment end-dates it instead of deleting it.

Entity `Leave.Policy.LeavePolicyAssignment` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `created_by` | `uniqueidentifier` | yes |  |  |
| `effective_from` | `date` |  |  |  |
| `effective_to` | `date` | yes |  |  |
| `ended_by` | `uniqueidentifier` | yes |  |  |
| `leave_policy_id` | `uniqueidentifier` |  | FK -> leave_policies |  |
| `leave_type_id` | `uniqueidentifier` |  | FK -> leave_types |  |
| `target_id` | `uniqueidentifier` |  |  |  |
| `target_kind` | `nvarchar(20)` |  |  | `legal_entity`, `department`, `position`, `employee` |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |

**Unique:** `(tenant_id, target_kind, target_id, leave_type_id)` where `effective_to IS NULL`

**Indexes:** `(leave_policy_id)`; `(leave_type_id)`; `(tenant_id, leave_policy_id)`; `(tenant_id, target_kind, target_id)`

### `leave_policy_blackout_periods`

Dates on which a policy version does not allow leave (a hard block, unlike `leave_blackout_periods`).

Entity `Leave.Policy.LeavePolicyBlackoutPeriod` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `end_date` | `date` |  |  |  |
| `leave_policy_version_id` | `uniqueidentifier` |  | FK -> leave_policy_versions |  |
| `reason` | `nvarchar(200)` | yes |  |  |
| `start_date` | `date` |  |  |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |

**Indexes:** `(leave_policy_version_id)`; `(tenant_id, leave_policy_version_id)`

### `leave_policy_versions`

The rules of a policy from `EffectiveFrom` until the next version. Immutable once in force; a future version may be replaced or deleted until it starts.

Entity `Leave.Policy.LeavePolicyVersion` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `amount_hours` | `decimal(7,2)` |  |  |  |
| `amount_period` | `nvarchar(10)` |  |  |  |
| `approval_mode` | `nvarchar(20)` |  |  |  |
| `carry_forward_cap_hours` | `decimal(7,2)` | yes |  |  |
| `carry_forward_expiry_months` | `int` | yes |  |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `created_by` | `uniqueidentifier` | yes |  |  |
| `effective_from` | `date` |  |  |  |
| `eligible_after_months` | `int` | yes |  |  |
| `eligible_from` | `nvarchar(20)` |  |  |  |
| `leave_policy_id` | `uniqueidentifier` |  | FK -> leave_policies |  |
| `max_request_hours` | `decimal(7,2)` | yes |  |  |
| `max_team_absence_percent` | `decimal(5,2)` | yes |  |  |
| `min_request_hours` | `decimal(7,2)` |  |  |  |
| `minimum_notice_days` | `int` |  |  |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `version_number` | `int` |  |  |  |

**Unique:** `(leave_policy_id, effective_from)`; `(leave_policy_id, version_number)`

**Indexes:** `(tenant_id)`

### `leave_request_approvers`

The approval chain of a leave request: one row per approver, in order, with status, comment and any delegation.

Entity `Leave.Request.LeaveRequestApprover` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `approver_employee_id` | `uniqueidentifier` |  | FK -> employees |  |
| `comment` | `nvarchar(2000)` | yes |  |  |
| `decided_at` | `datetimeoffset` | yes |  |  |
| `delegated_from_approver_id` | `uniqueidentifier` | yes | FK -> employees |  |
| `leave_request_id` | `uniqueidentifier` |  | FK -> leave_requests |  |
| `sequence_order` | `int` |  |  |  |
| `status` | `nvarchar(40)` |  |  | `pending`, `approved`, `rejected`, `skipped`, `cancelled` |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |

**Indexes:** `(approver_employee_id)`; `(delegated_from_approver_id)`; `(leave_request_id)`; `(tenant_id, leave_request_id)`; `(tenant_id, approver_employee_id, status)`

### `leave_request_day_allocations`

A leave request split into days, with total, paid and unpaid hours per day.

Entity `Leave.Request.LeaveRequestDayAllocation` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `cancelled_at` | `datetimeoffset` | yes |  |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `hours_unit` | `decimal(8,2)` |  |  |  |
| `leave_date` | `date` |  |  |  |
| `leave_request_id` | `uniqueidentifier` |  | FK -> leave_requests |  |
| `paid_hours_unit` | `decimal(8,2)` |  |  |  |
| `status` | `nvarchar(20)` |  |  | `active`, `cancelled` |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `unpaid_hours_unit` | `decimal(8,2)` |  |  |  |

**Unique:** `(tenant_id, leave_request_id, leave_date)`

**Indexes:** `(leave_request_id)`; `(tenant_id, leave_date, status)`

### `leave_request_documents`

Files attached to a leave request.

Entity `Leave.Request.LeaveRequestDocument` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `file_record_id` | `uniqueidentifier` |  | FK -> file_records |  |
| `leave_request_id` | `uniqueidentifier` |  | FK -> leave_requests |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |

**Indexes:** `(file_record_id)`; `(leave_request_id)`; `(tenant_id, leave_request_id)`

### `leave_requests`

A leave request: period, hours (paid and unpaid), status and the policy version it was checked against at submission.

Entity `Leave.Request.LeaveRequest` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `approved_at` | `datetimeoffset` | yes |  |  |
| `approved_by` | `uniqueidentifier` | yes |  |  |
| `cancellation_reason` | `nvarchar(max)` | yes |  |  |
| `conflict_snapshot_json` | `nvarchar(max)` | yes |  | JSON |
| `created_at` | `datetimeoffset` |  |  |  |
| `employee_id` | `uniqueidentifier` |  | FK -> employees |  |
| `end_at` | `datetimeoffset` |  |  |  |
| `exceeds_balance_by_hours` | `decimal(8,2)` |  |  |  |
| `leave_policy_version_id` | `uniqueidentifier` | yes | FK -> leave_policy_versions |  |
| `leave_type_id` | `uniqueidentifier` |  | FK -> leave_types |  |
| `notice_period_missed` | `bit` |  |  |  |
| `paid_hours` | `decimal(8,2)` |  |  |  |
| `partial_cancel_effective_date` | `date` | yes |  |  |
| `reason` | `nvarchar(max)` | yes |  |  |
| `start_at` | `datetimeoffset` |  |  |  |
| `status` | `nvarchar(40)` |  |  | `pending`, `approved`, `rejected`, `cancelled` |
| `submitted_on_behalf_of_by` | `uniqueidentifier` | yes |  |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `total_hours` | `decimal(8,2)` |  |  |  |
| `unpaid_hours` | `decimal(8,2)` |  |  |  |
| `updated_at` | `datetimeoffset` | yes |  |  |
| `xmin` | `rowversion` |  |  | Concurrency token (SQL Server `rowversion`; the name is historical) |

**Indexes:** `(employee_id)`; `(leave_policy_version_id)`; `(leave_type_id)`; `(tenant_id, employee_id)`; `(tenant_id, status)`; `(tenant_id, start_at, end_at)`

### `leave_types`

The kind of leave only (name, colour, paid, who it is for, documents). Every amount and rule lives on the leave policy versions for this type.

Entity `Leave.Type.LeaveType` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `applicable_gender` | `nvarchar(10)` |  |  |  |
| `code` | `nvarchar(20)` |  |  |  |
| `color` | `nvarchar(9)` |  |  | default `#3B82F6` |
| `created_at` | `datetimeoffset` |  |  |  |
| `description` | `nvarchar(max)` | yes |  |  |
| `document_required_after_hours` | `decimal(7,2)` | yes |  |  |
| `icon` | `nvarchar(64)` | yes |  |  |
| `is_active` | `bit` |  |  |  |
| `is_paid` | `bit` |  |  |  |
| `name` | `nvarchar(100)` |  |  |  |
| `requires_document` | `bit` |  |  |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `updated_at` | `datetimeoffset` | yes |  |  |

**Unique:** `(tenant_id, code)`; `(tenant_id, name)`

**Indexes:** `(tenant_id)`

## Calendar (11 tables)

### `calendar_event_participants`

Employee invitees per calendar event with their accept/reject response state.

Entity `Calendar.CalendarEventParticipant` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `event_id` | `uniqueidentifier` | yes | FK -> personal_calendar_events |  |
| `employee_id` | `uniqueidentifier` |  | FK -> employees |  |
| `response_status` | `nvarchar(30)` |  |  | `pending`, `accepted`, `rejected`, `resolution_requested`, `replacement_nominated`; default `pending` |
| `response_reason` | `nvarchar(max)` | yes |  | required for rejection |
| `created_at` | `datetimeoffset` |  |  |  |
| `created_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `deleted_at` | `datetimeoffset` | yes |  |  |
| `is_deleted` | `bit` |  |  |  |
| `meeting_series_id` | `uniqueidentifier` | yes | FK -> meeting_series |  |
| `responded_at` | `datetimeoffset` | yes |  |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `updated_at` | `datetimeoffset` | yes |  |  |

**Unique:** `(tenant_id, event_id, employee_id)`; `(tenant_id, meeting_series_id, employee_id)` where `meeting_series_id IS NOT NULL`

**Indexes:** `(created_by_id)`; `(employee_id)`; `(event_id)`; `(meeting_series_id)`; `(tenant_id, employee_id)`

### `holiday_calendar_settings`

Per-legal-entity country holiday calendar settings for Calendar display.

Entity `Calendar.HolidayCalendarSettings` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `legal_entity_id` | `uniqueidentifier` |  | FK -> legal_entities |  |
| `default_country_code` | `nvarchar(2)` |  |  | ISO 3166-1 alpha-2 from the legal entity country |
| `override_country_code` | `nvarchar(2)` | yes |  | admin-selected calendar country override |
| `holiday_sync_enabled` | `bit` |  |  | Admin can stop country holiday sync from Calendar screen |
| `provider` | `nvarchar(30)` |  |  | Phase 1 default: `nager_date`; fallback: `manual`; default `nager_holidays` |
| `last_synced_year` | `int` | yes |  |  |
| `last_synced_at` | `datetimeoffset` | yes |  |  |
| `updated_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `updated_at` | `datetimeoffset` | yes |  |  |
| `created_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `deleted_at` | `datetimeoffset` | yes |  |  |
| `is_deleted` | `bit` |  |  |  |

**Unique:** `(tenant_id, legal_entity_id)`

**Indexes:** `(created_by_id)`; `(legal_entity_id)`; `(updated_by_id)`

### `external_calendar_connections`

User-level Google Calendar / Outlook Calendar OAuth connections; tokens encrypted.

Entity `Calendar.ExternalCalendarConnection` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `user_id` | `uniqueidentifier` |  | FK -> users |  |
| `provider` | `nvarchar(30)` |  |  | `google_calendar`, `outlook_calendar` |
| `external_account_email` | `nvarchar(255)` |  |  | Connected Google/Microsoft account email |
| `external_calendar_id` | `nvarchar(255)` | yes |  | Calendar ID selected for sync; nullable means primary/default |
| `external_calendar_name` | `nvarchar(255)` | yes |  | Display name of the selected external calendar |
| `access_token_encrypted` | `varbinary(max)` | yes |  | short-lived |
| `refresh_token_encrypted` | `varbinary(max)` |  |  | Encrypted refresh token |
| `scopes` | `nvarchar(max)` |  |  | Granted scopes; JSON |
| `sync_direction` | `nvarchar(20)` |  |  | `pull_only`, `push_only`, `two_way`, `disabled` |
| `status` | `nvarchar(20)` |  |  | `active`, `reauth_required`, `paused`, `revoked`, `failed` |
| `sync_token_encrypted` | `varbinary(max)` | yes |  | encrypted Google Calendar `syncToken` for incremental fetch |
| `delta_link_encrypted` | `varbinary(max)` | yes |  | encrypted Microsoft Graph delta link/token for incremental fetch |
| `failure_count` | `int` |  |  | Consecutive sync failures; reset to 0 after successful sync |
| `last_synced_at` | `datetimeoffset` | yes |  |  |
| `last_successful_sync_at` | `datetimeoffset` | yes |  |  |
| `last_error` | `nvarchar(max)` | yes |  | last provider/sync error |
| `expires_at` | `datetimeoffset` | yes |  |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `updated_at` | `datetimeoffset` | yes |  |  |

**Unique:** `(tenant_id, user_id, provider)`

**Indexes:** `(user_id)`; `(tenant_id, user_id)`

### `external_calendar_event_links`

Idempotency and sync state for events pulled from or pushed to Google/Outlook.

Entity `Calendar.ExternalCalendarEventLink` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `calendar_event_id` | `uniqueidentifier` | yes | FK -> personal_calendar_events |  |
| `external_calendar_connection_id` | `uniqueidentifier` |  | FK -> external_calendar_connections |  |
| `provider` | `nvarchar(30)` |  |  | `google_calendar`, `outlook_calendar` |
| `external_calendar_id` | `nvarchar(255)` |  |  | Provider calendar ID |
| `external_event_id` | `nvarchar(255)` |  |  | Provider event ID |
| `external_etag` | `nvarchar(255)` | yes |  | Provider version/etag for conflict detection |
| `sync_direction` | `nvarchar(20)` |  |  | `inbound`, `outbound` |
| `sync_status` | `nvarchar(20)` |  |  | `synced`, `pending`, `failed`, `skipped`, `conflict` |
| `last_synced_at` | `datetimeoffset` | yes |  |  |
| `last_error` | `nvarchar(max)` | yes |  |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `updated_at` | `datetimeoffset` | yes |  |  |
| `meeting_task_id` | `uniqueidentifier` | yes | FK -> meeting_details |  |
| `pushed_fingerprint` | `nvarchar(64)` | yes |  |  |

**Unique:** `(external_calendar_connection_id, external_event_id)`; `(meeting_task_id, external_calendar_connection_id)` where `meeting_task_id IS NOT NULL`

**Indexes:** `(calendar_event_id)`; `(tenant_id, calendar_event_id)`; `(tenant_id, external_calendar_connection_id)`

### `calendar_event_guests`

An external invitee identified only by email (not an employee). Guests get the invite email but have no login, so there is no RSVP. Removal is a real delete, so the unique (tenant, event, email) index never blocks re-inviting the same address.

Entity `Calendar.CalendarEventGuest` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `email` | `nvarchar(255)` |  |  |  |
| `event_id` | `uniqueidentifier` | yes | FK -> personal_calendar_events |  |
| `meeting_series_id` | `uniqueidentifier` | yes | FK -> meeting_series |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |

**Unique:** `(tenant_id, event_id, email)`; `(tenant_id, meeting_series_id, email)` where `meeting_series_id IS NOT NULL`

**Indexes:** `(event_id)`; `(meeting_series_id)`

### `calendar_event_meeting_attendances`

Who joined a meeting link and when, as reported by the provider (Teams or Zoom), for an employee or an external participant.

Entity `Calendar.CalendarEventMeetingAttendance` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `attendance_session_id` | `uniqueidentifier` | yes | FK -> meeting_attendance_sessions |  |
| `calendar_event_meeting_id` | `uniqueidentifier` |  | FK -> calendar_event_meetings |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `duration_seconds` | `int` | yes |  |  |
| `employee_id` | `uniqueidentifier` | yes | FK -> employees |  |
| `external_participant_email` | `nvarchar(255)` | yes |  |  |
| `external_participant_name` | `nvarchar(200)` | yes |  |  |
| `joined_at` | `datetimeoffset` |  |  |  |
| `left_at` | `datetimeoffset` | yes |  |  |
| `occurrence_task_id` | `uniqueidentifier` | yes | FK -> meeting_details |  |
| `participant_key` | `nvarchar(255)` | yes |  |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |

**Unique:** `(attendance_session_id, participant_key, joined_at)` where `attendance_session_id IS NOT NULL AND participant_key IS NOT NULL`

**Indexes:** `(calendar_event_meeting_id)`; `(employee_id)`; `(occurrence_task_id)`; `(tenant_id, calendar_event_meeting_id)`; `(tenant_id, occurrence_task_id)`

### `calendar_event_meetings`

The provider meeting link (Teams or Zoom) of a calendar event or meeting series, with its provisioning state.

Entity `Calendar.CalendarEventMeeting` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `attendance_sync_error` | `nvarchar(40)` | yes |  |  |
| `attendance_sync_failed_at` | `datetimeoffset` | yes |  |  |
| `attendance_unavailable_at` | `datetimeoffset` | yes |  |  |
| `calendar_event_id` | `uniqueidentifier` | yes | FK -> personal_calendar_events |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `external_calendar_connection_id` | `uniqueidentifier` |  |  |  |
| `external_meeting_id` | `nvarchar(255)` |  |  |  |
| `failure_reason` | `nvarchar(40)` | yes |  |  |
| `invites_pending` | `bit` |  |  |  |
| `join_url` | `nvarchar(500)` |  |  |  |
| `last_attendance_synced_at` | `datetimeoffset` | yes |  |  |
| `link_generation` | `int` |  |  | default `1` |
| `organizer_join_url` | `nvarchar(500)` | yes |  |  |
| `owner_kind` | `nvarchar(20)` |  |  | `calendar_event`, `meeting_series`; default `calendar_event` |
| `passcode_or_pin` | `nvarchar(50)` | yes |  |  |
| `provider` | `nvarchar(30)` |  |  |  |
| `provisioning_started_at` | `datetimeoffset` | yes |  |  |
| `status` | `nvarchar(20)` |  |  | `active`, `cancelled`, `failed`, `provisioning`, `provisioning_unknown`, `unresolved` |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `updated_at` | `datetimeoffset` | yes |  |  |

**Unique:** `(calendar_event_id)`

**Indexes:** `(tenant_id, external_calendar_connection_id)`

### `calendar_event_participant_rsvp_history`

One RSVP change of a participant (plan C1 P1-1): who answered what, from what, when and why.

Entity `Calendar.CalendarEventParticipantRsvpHistory` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `changed_at` | `datetimeoffset` |  |  |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `created_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `deleted_at` | `datetimeoffset` | yes |  |  |
| `employee_id` | `uniqueidentifier` |  | FK -> employees |  |
| `event_id` | `uniqueidentifier` |  |  |  |
| `from_status` | `nvarchar(30)` |  |  |  |
| `is_deleted` | `bit` |  |  |  |
| `participant_id` | `uniqueidentifier` |  | FK -> calendar_event_participants |  |
| `reason` | `nvarchar(2000)` | yes |  |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `to_status` | `nvarchar(30)` |  |  |  |
| `updated_at` | `datetimeoffset` | yes |  |  |

**Indexes:** `(created_by_id)`; `(employee_id)`; `(participant_id)`; `(tenant_id, participant_id, changed_at)`

### `calendar_event_reminders_sent`

One start reminder sent to one participant for one occurrence (plan C1 P2-2); the row makes it "at most once".

Entity `Calendar.CalendarEventReminderLog` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `created_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `deleted_at` | `datetimeoffset` | yes |  |  |
| `employee_id` | `uniqueidentifier` |  | FK -> employees |  |
| `event_id` | `uniqueidentifier` |  |  |  |
| `is_deleted` | `bit` |  |  |  |
| `occurrence_start` | `datetimeoffset` |  |  |  |
| `sent_at` | `datetimeoffset` |  |  |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `updated_at` | `datetimeoffset` | yes |  |  |

**Unique:** `(tenant_id, event_id, occurrence_start, employee_id)`

**Indexes:** `(created_by_id)`; `(employee_id)`

### `calendar_meeting_incidents`

One calendar rule match for one employee and one meeting occurrence (plan C2, calendar doc §6.1). Incidents roll up into a meeting-exception case (`ExceptionId`) when a rule's threshold is reached, or at once for the immediate rules. Evidence never holds application names or activity samples.

Entity `Calendar.CalendarMeetingIncident` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `confidence` | `nvarchar(20)` |  |  |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `created_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `deleted_at` | `datetimeoffset` | yes |  |  |
| `detected_at` | `datetimeoffset` |  |  |  |
| `employee_id` | `uniqueidentifier` |  | FK -> employees |  |
| `event_id` | `uniqueidentifier` |  |  |  |
| `evidence_json` | `nvarchar(max)` |  |  | JSON |
| `exception_id` | `uniqueidentifier` | yes | FK -> exceptions |  |
| `is_deleted` | `bit` |  |  |  |
| `occurrence_start` | `datetimeoffset` |  |  |  |
| `rule_code` | `nvarchar(40)` |  |  |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `updated_at` | `datetimeoffset` | yes |  |  |

**Unique:** `(tenant_id, employee_id, rule_code, event_id, occurrence_start)` where `is_deleted = 0`

**Indexes:** `(created_by_id)`; `(employee_id)`; `(exception_id)`; `(tenant_id, exception_id)`

### `personal_calendar_events`

The Calendar module's event store: manual events, holidays and events synced from Google or Outlook. Entity `Calendar.CalendarEvent`; not the same as `calendar_events` (project events).

Entity `Calendar.CalendarEvent` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `title` | `nvarchar(200)` |  |  |  |
| `description` | `nvarchar(max)` | yes |  |  |
| `start_date` | `datetimeoffset` |  |  |  |
| `end_date` | `datetimeoffset` |  |  |  |
| `source_type` | `nvarchar(30)` |  |  | `manual`, `external_sync`, `holiday` |
| `source_id` | `uniqueidentifier` | yes |  | Polymorphic reference |
| `color` | `nvarchar(7)` | yes |  | hex color |
| `recurrence` | `nvarchar(20)` |  |  | `none`, `daily`, `weekly`, `monthly`; default `none` |
| `external_id` | `nvarchar(255)` | yes |  | external system event ID, used for deduplication |
| `external_source` | `nvarchar(30)` | yes |  | `google_calendar`, `outlook_calendar`, `country_holiday` |
| `is_all_day` | `bit` |  |  | Default false; true for all-day events |
| `timezone` | `nvarchar(50)` | yes |  | IANA timezone; nullable for all-day events |
| `event_status` | `nvarchar(20)` | yes |  | `confirmed`, `tentative`, `cancelled` |
| `is_private` | `bit` |  |  | Default false; true for private external events displayed as "Busy" |
| `organizer_name` | `nvarchar(200)` | yes |  | from external provider |
| `organizer_email` | `nvarchar(255)` | yes |  | from external provider |
| `location` | `nvarchar(500)` | yes |  | location text from external provider |
| `meeting_link` | `nvarchar(500)` | yes |  | meeting URL from external provider |
| `external_attendees` | `nvarchar(max)` | yes |  | attendee list from external provider: `[{name, email, status}]`; JSON |
| `recurrence_rule` | `nvarchar(max)` | yes |  | RRULE string from external provider |
| `external_updated_at` | `datetimeoffset` | yes |  | last modified timestamp from provider |
| `created_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `updated_at` | `datetimeoffset` | yes |  |  |
| `deleted_at` | `datetimeoffset` | yes |  |  |
| `is_deleted` | `bit` |  |  |  |
| `is_recurrence_cancelled` | `bit` |  |  |  |
| `recurrence_original_start` | `datetimeoffset` | yes |  |  |
| `recurrence_parent_id` | `uniqueidentifier` | yes | FK -> personal_calendar_events |  |

**Indexes:** `(created_by_id)`; `(recurrence_parent_id)`; `(tenant_id, created_by_id)`; `(tenant_id, recurrence_parent_id)`; `(tenant_id, start_date, end_date)`

## Configuration (3 tables)

> `integration_connections` excluded (Phase 2 only per `configuration.md`). `monitoring_alert_policy` was planned for Phase 1 but is not in the code (Appendix A).

*Documented earlier but not in the code (definitions kept in [Appendix A](#appendix-a---documented-tables-that-are-not-in-the-code)):* `tenant_settings`, `monitoring_alert_policy`, `app_allowlists`, `app_allowlist_audit`, `observed_applications`, `employee_work_location_settings`, `employee_remote_work_profiles`, `remote_work_location_change_requests`.

### `monitoring_feature_toggles`

Tenant-level master switches for each monitoring capability; the top of the toggle-inheritance chain that scope and employee overrides refine.

Entity `Monitoring.Settings.MonitoringFeatureToggles` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `activity_monitoring` | `bit` |  |  | Keyboard/mouse event counting |
| `application_tracking` | `bit` |  |  | App usage tracking |
| `document_tracking` | `bit` |  |  | Document tool time tracking |
| `communication_tracking` | `bit` |  |  | Communication tool active time and send counts |
| `screenshot_capture` | `bit` |  |  | Allows authorized on-demand screenshot capture |
| `auto_screenshot_capture` | `bit` |  |  | Allows automatic screenshot capture on detected deviation |
| `meeting_detection` | `bit` |  |  | Meeting time tracking |
| `device_tracking` | `bit` |  |  | Device usage tracking |
| `work_location_verification` | `bit` |  |  | Network-based work-location compliance |
| `identity_verification` | `bit` |  |  | Photo verification |
| `biometric` | `bit` |  |  | Biometric/attendance terminals |
| `created_at` | `datetimeoffset` |  |  |  |
| `updated_at` | `datetimeoffset` |  |  |  |
| `allowed_radius_meters` | `int` | yes |  |  |
| `idle_threshold_minutes` | `int` | yes |  |  |
| `legal_entity_id` | `uniqueidentifier` | yes | FK -> legal_entities |  |

**Unique:** `(tenant_id)` where `legal_entity_id IS NULL`; `(tenant_id, legal_entity_id)`

**Indexes:** `(legal_entity_id)`

### `employee_monitoring_overrides`

Per-employee exceptions to the tenant monitoring toggles (null column = inherit; see the Null column), with a required reason for the difference.

Entity `Monitoring.Settings.EmployeeMonitoringOverride` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `employee_id` | `uniqueidentifier` |  | FK -> employees |  |
| `activity_monitoring` | `bit` | yes |  | null means inherit from tenant |
| `application_tracking` | `bit` | yes |  |  |
| `document_tracking` | `bit` | yes |  |  |
| `communication_tracking` | `bit` | yes |  |  |
| `screenshot_capture` | `bit` | yes |  | allows authorized on-demand screenshot capture |
| `auto_screenshot_capture` | `bit` | yes |  | automatic capture on detected deviation |
| `meeting_detection` | `bit` | yes |  |  |
| `device_tracking` | `bit` | yes |  |  |
| `work_location_verification` | `bit` | yes |  |  |
| `identity_verification` | `bit` | yes |  |  |
| `biometric` | `bit` | yes |  |  |
| `override_reason` | `nvarchar(500)` |  |  | Why this employee is different |
| `set_by_id` | `uniqueidentifier` |  | FK -> users |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `updated_at` | `datetimeoffset` |  |  |  |
| `allowed_radius_meters` | `int` | yes |  |  |
| `idle_threshold_minutes` | `int` | yes |  |  |
| `photo_required` | `bit` | yes |  |  |

**Unique:** `(tenant_id, employee_id)`

**Indexes:** `(employee_id)`; `(set_by_id)`

### `monitoring_policy_overrides`

Role/position/department-scoped exceptions to the tenant monitoring toggles, sitting between tenant defaults and employee overrides.

Entity `Monitoring.Settings.MonitoringPolicyOverride` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `scope_type` | `nvarchar(50)` |  |  | `role`, `position`, `department` |
| `scope_id` | `uniqueidentifier` |  |  | to the corresponding scope table; validated by application logic |
| `activity_monitoring` | `bit` | yes |  | null means inherit |
| `application_tracking` | `bit` | yes |  |  |
| `document_tracking` | `bit` | yes |  |  |
| `communication_tracking` | `bit` | yes |  |  |
| `screenshot_capture` | `bit` | yes |  | on-demand screenshot capture |
| `auto_screenshot_capture` | `bit` | yes |  | automatic capture on detected deviation |
| `meeting_detection` | `bit` | yes |  |  |
| `device_tracking` | `bit` | yes |  |  |
| `work_location_verification` | `bit` | yes |  |  |
| `identity_verification` | `bit` | yes |  |  |
| `biometric` | `bit` | yes |  |  |
| `override_reason` | `nvarchar(500)` |  |  | Why this scope differs from tenant default |
| `set_by_id` | `uniqueidentifier` |  | FK -> users |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `updated_at` | `datetimeoffset` |  |  |  |
| `allowed_radius_meters` | `int` | yes |  |  |
| `idle_threshold_minutes` | `int` | yes |  |  |

**Unique:** `(tenant_id, scope_type, scope_id)`

**Indexes:** `(set_by_id)`

---

# Pillar 2 - Monitoring

> Exception Engine tables are excluded - `exception-engine.md` is marked **Phase 2** (Phase 1 alerts route through Notifications).

## Activity Monitoring (12 tables)

*Documented earlier but not in the code (definitions kept in [Appendix A](#appendix-a---documented-tables-that-are-not-in-the-code)):* `application_categories`, `application_usage`, `device_tracking`, `meeting_sessions`.

### `activity_snapshots` (append-only)

Fine-grained agent activity samples - keyboard/mouse event counts (never content), active/idle seconds, and foreground app per capture interval.

Entity `Monitoring.ActivityMonitoring.ActivitySnapshot` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `employee_id` | `uniqueidentifier` |  | FK -> employees |  |
| `captured_at` | `datetimeoffset` |  |  | When agent captured this snapshot |
| `keyboard_events_count` | `int` |  |  | Key press count (NOT keystrokes content) |
| `mouse_events_count` | `int` |  |  | Mouse event count |
| `active_seconds` | `int` |  |  | Seconds with input activity |
| `idle_seconds` | `int` |  |  | Seconds without input |
| `intensity_score` | `decimal(5,2)` |  |  | 0-100 computed score |
| `foreground_process_name` | `nvarchar(100)` | yes |  | Foreground process name (e.g., `code.exe`) |
| `created_at` | `datetimeoffset` |  |  |  |
| `agent_device_id` | `uniqueidentifier` |  | FK -> tray_device_registrations |  |

**Unique:** `(tenant_id, agent_device_id, captured_at)`

**Indexes:** `(agent_device_id)`; `(employee_id)`; `(tenant_id, employee_id, captured_at)`

### `activity_raw_buffer` (append-only)

Landing zone for raw agent payloads as received, kept for reprocessing and debugging before normalization into the typed activity tables.

Entity `Monitoring.ActivityMonitoring.ActivityRawBuffer` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `agent_device_id` | `uniqueidentifier` |  | FK -> tray_device_registrations |  |
| `received_at` | `datetimeoffset` |  |  | Server receive time |
| `payload_json` | `nvarchar(max)` |  |  | Raw agent payload; JSON |

**Indexes:** `(agent_device_id, received_at)`; `(tenant_id, received_at)`

### `activity_daily_summary`

Pre-aggregated per-employee daily activity rollup (active/idle/meeting time, app classification, focus time, scores) that dashboards and reports read instead of raw snapshots.

Entity `Monitoring.ActivityMonitoring.ActivityDailySummary` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `employee_id` | `uniqueidentifier` |  | FK -> employees |  |
| `date` | `date` |  |  |  |
| `total_active_minutes` | `int` |  |  |  |
| `total_idle_minutes` | `int` |  |  |  |
| `total_meeting_minutes` | `int` |  |  |  |
| `active_percentage` | `decimal(5,2)` |  |  | Activity rate; not final productivity |
| `productive_app_minutes` | `int` |  |  | Active time in work-classified applications |
| `personal_app_minutes` | `int` |  |  | Active time in personal-classified applications |
| `unknown_app_minutes` | `int` |  |  | Active time where application classification is unknown |
| `focus_minutes` | `int` |  |  | Time in 30+ minute uninterrupted productive sessions |
| `activity_score` | `decimal(5,2)` |  |  | Monitoring-derived score, 0-100 |
| `data_coverage_percentage` | `decimal(5,2)` |  |  | How complete agent/presence data is for the day |
| `top_apps_json` | `nvarchar(max)` |  |  | Top 5 apps with time; default `[]`; JSON |
| `intensity_avg` | `decimal(5,2)` |  |  | Average intensity score |
| `keyboard_total` | `int` |  |  | Total keyboard events |
| `mouse_total` | `int` |  |  | Total mouse events |
| `document_time_minutes` | `int` |  |  | Time in locally detectable document applications |
| `deep_focus_sessions_count` | `int` |  |  | Count of 30+ min uninterrupted sessions in one app |
| `data_source` | `nvarchar(50)` |  |  | Phase 1: `agent_windows`; `agent_mac` and `ide` reserved for Phase 2 sources |
| `created_at` | `datetimeoffset` |  |  |  |
| `updated_at` | `datetimeoffset` | yes |  |  |

**Unique:** `(tenant_id, employee_id, date)`

**Indexes:** `(employee_id)`

### `monitoring_evidence_assets`

Evidence files captured by the monitoring agent (never stored in `entity_assets`).

Entity `Monitoring.Screenshots.MonitoringEvidenceAsset` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `employee_id` | `uniqueidentifier` |  | FK -> employees |  |
| `agent_device_id` | `uniqueidentifier` | yes | FK -> tray_device_registrations |  |
| `activity_snapshot_id` | `uniqueidentifier` | yes | FK -> activity_snapshots |  |
| `captured_at` | `datetimeoffset` |  |  |  |
| `file_record_id` | `uniqueidentifier` |  | FK -> file_records | blob storage |
| `evidence_type` | `nvarchar(50)` |  |  | `screenshot` |
| `source` | `nvarchar(50)` |  |  | `agent`, `system` |
| `trigger_type` | `nvarchar(50)` |  |  | `on_demand`, `periodic`, `inactivity_approved` |
| `retention_policy_id` | `uniqueidentifier` | yes |  |  |
| `legal_hold_id` | `uniqueidentifier` | yes |  |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `agent_command_id` | `uniqueidentifier` | yes | FK -> agent_commands |  |
| `metadata_json` | `nvarchar(max)` |  |  | default `{}`; JSON |

**Indexes:** `(activity_snapshot_id)`; `(agent_command_id)`; `(agent_device_id)`; `(employee_id)`; `(file_record_id)`; `(tenant_id, agent_command_id)`; `(tenant_id, employee_id, captured_at)`

### `app_usage_snapshots`

Foreground-application usage sample. Window title is stored as a hash only — raw title text is never sent by the tray agent or persisted here (§8.3).

Entity `Monitoring.AppUsage.AppUsageSnapshot` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `agent_device_id` | `uniqueidentifier` |  | FK -> tray_device_registrations |  |
| `captured_at` | `datetimeoffset` |  |  |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `employee_id` | `uniqueidentifier` |  | FK -> employees |  |
| `process_name` | `nvarchar(100)` | yes |  |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `window_title_hash` | `nvarchar(128)` | yes |  |  |

**Indexes:** `(agent_device_id)`; `(employee_id)`; `(tenant_id, agent_device_id, captured_at)`; `(tenant_id, employee_id, captured_at)`

### `device_state_snapshots`

Device idle/active state sample (seconds since last keyboard/mouse input).

Entity `Monitoring.DeviceState.DeviceStateSnapshot` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `accuracy_meters` | `float` | yes |  |  |
| `agent_device_id` | `uniqueidentifier` |  | FK -> tray_device_registrations |  |
| `captured_at` | `datetimeoffset` |  |  |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `employee_id` | `uniqueidentifier` |  | FK -> employees |  |
| `idle_seconds` | `int` |  |  |  |
| `is_idle` | `bit` |  |  |  |
| `latitude` | `float` | yes |  |  |
| `longitude` | `float` | yes |  |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |

**Indexes:** `(agent_device_id)`; `(employee_id)`; `(tenant_id, agent_device_id, captured_at)`; `(tenant_id, employee_id, captured_at)`

### `employee_work_sessions`

One finished tray work session (clock-in to clock-out, with break and work seconds). The id comes from the device, so a repeated upload never adds a second row.

Entity `Monitoring.WorkSessions.EmployeeWorkSession` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `accumulated_break_seconds` | `int` |  |  |  |
| `accumulated_work_seconds` | `int` |  |  |  |
| `break_session_count` | `int` |  |  |  |
| `clock_in_at` | `datetimeoffset` |  |  |  |
| `clock_out_at` | `datetimeoffset` |  |  |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `device_registration_id` | `uniqueidentifier` |  | FK -> tray_device_registrations |  |
| `schedule_display` | `nvarchar(100)` | yes |  |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `user_id` | `uniqueidentifier` |  | FK -> users |  |

**Indexes:** `(device_registration_id)`; `(user_id)`; `(tenant_id, device_registration_id)`; `(tenant_id, user_id, clock_in_at)`

### `exceptions`

A multi-day pattern-detection case, distinct from the single-moment Notification entity - carries a resolution lifecycle instead of being fire-and-forget.

Entity `Monitoring.Exceptions.Exception` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `acknowledged_at` | `datetimeoffset` | yes |  |  |
| `acknowledged_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `description` | `nvarchar(2000)` |  |  |  |
| `detected_at` | `datetimeoffset` |  |  |  |
| `employee_id` | `uniqueidentifier` |  | FK -> employees |  |
| `escalated_at` | `datetimeoffset` | yes |  |  |
| `escalated_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `metadata_json` | `nvarchar(max)` |  |  | default `{}`; JSON |
| `outcome` | `nvarchar(max)` | yes |  |  |
| `resolution_note` | `nvarchar(1000)` | yes |  |  |
| `resolved_at` | `datetimeoffset` | yes |  |  |
| `resolved_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `status` | `nvarchar(20)` |  |  | `Open`, `Acknowledged`, `Resolved`, `Escalated` |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `title` | `nvarchar(200)` |  |  |  |
| `type` | `nvarchar(30)` |  |  | `SustainedLowActivity`, `AttendanceIrregularity`, `UnusualActivityPattern`, `IdentityAnomaly`, `MeetingNoShow`, `MeetingLateJoin`, `MeetingEarlyLeave`, `MeetingRsvp`, `MeetingConflict`, `MeetingOverload` |

**Indexes:** `(acknowledged_by_id)`; `(employee_id)`; `(escalated_by_id)`; `(resolved_by_id)`; `(tenant_id, status, detected_at)`; `(tenant_id, employee_id, type, status)`

### `inactivity_capture_attempts`

One inactivity-prompt/capture attempt lifecycle record submitted by the Tray App's InactivityScreenshotCollector. `Id` is the client-generated attempt id, not database-generated, so retries of the same attempt are idempotent lookups by primary key.

Entity `Monitoring.Screenshots.InactivityCaptureAttempt` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `agent_device_id` | `uniqueidentifier` |  | FK -> tray_device_registrations |  |
| `captured_at` | `datetimeoffset` | yes |  |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `decision_at` | `datetimeoffset` | yes |  |  |
| `employee_id` | `uniqueidentifier` |  | FK -> employees |  |
| `evidence_asset_id` | `uniqueidentifier` | yes | FK -> monitoring_evidence_assets |  |
| `failure_code` | `nvarchar(50)` | yes |  |  |
| `idle_duration_seconds` | `int` |  |  |  |
| `idle_started_at` | `datetimeoffset` |  |  |  |
| `monitor_count` | `int` |  |  |  |
| `outcome` | `nvarchar(30)` |  |  |  |
| `policy_version` | `nvarchar(64)` |  |  |  |
| `prompted_at` | `datetimeoffset` |  |  |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `updated_at` | `datetimeoffset` |  |  |  |
| `work_session_id` | `uniqueidentifier` | yes | FK -> employee_work_sessions |  |

**Indexes:** `(agent_device_id)`; `(employee_id)`; `(evidence_asset_id)`; `(work_session_id)`; `(tenant_id, employee_id, prompted_at)`

### `meeting_signals`

Phase 1 probabilistic meeting-app-presence sample (process-name match only). A row existing means a known meeting app was running at CapturedAt - not proof the employee was actively in a meeting (architecture doc §7.4).

Entity `Monitoring.Meetings.MeetingSignal` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `agent_device_id` | `uniqueidentifier` |  | FK -> tray_device_registrations |  |
| `captured_at` | `datetimeoffset` |  |  |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `employee_id` | `uniqueidentifier` |  | FK -> employees |  |
| `is_meeting_app_running` | `bit` |  |  |  |
| `process_name` | `nvarchar(max)` | yes |  |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |

**Indexes:** `(agent_device_id)`; `(employee_id)`; `(tenant_id, employee_id, captured_at)`

### `monitoring_notifications`

Alerts for one employee from the monitoring rules (break, idle, low activity, focus, location, identity), with tray delivery and read times.

Entity `Monitoring.Notifications.Notification` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `delivered_to_tray_at` | `datetimeoffset` | yes |  |  |
| `employee_id` | `uniqueidentifier` |  | FK -> employees |  |
| `message` | `nvarchar(1000)` |  |  |  |
| `metadata_json` | `nvarchar(max)` |  |  |  |
| `read_at` | `datetimeoffset` | yes |  |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `title` | `nvarchar(200)` |  |  |  |
| `type` | `nvarchar(30)` |  |  | `BreakReminder`, `LongIdleAlert`, `LowActivityAlert`, `FocusNudge`, `OutsideWorkLocationAlert`, `BreakAllowanceExceeded`, `IdentityVerificationAlert` |

**Indexes:** `(employee_id)`; `(tenant_id, employee_id, created_at)`; `(tenant_id, employee_id, type, created_at)`

### `monitoring_permission_consents`

One row per time an employee agreed to the tray's Privacy & Transparency notice and allowed its permissions. Append-only: the latest row is the employee's current consent, earlier rows are the history. The tray skips both setup screens while a row covers what the current monitoring policy needs.

Entity `Monitoring.PermissionConsent.MonitoringPermissionConsent` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `accepted_at` | `datetimeoffset` |  |  |  |
| `app_tracking` | `bit` |  |  |  |
| `camera_access` | `bit` |  |  |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `device_registration_id` | `uniqueidentifier` |  | FK -> tray_device_registrations |  |
| `employee_id` | `uniqueidentifier` |  | FK -> employees |  |
| `keyboard_mouse` | `bit` |  |  |  |
| `location_access` | `bit` |  |  |  |
| `notifications` | `bit` |  |  |  |
| `screen_monitoring` | `bit` |  |  |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |

**Indexes:** `(device_registration_id)`; `(employee_id)`; `(tenant_id, employee_id, accepted_at)`

## Discrepancy Engine (0 tables)

*Documented earlier but not in the code (definitions kept in [Appendix A](#appendix-a---documented-tables-that-are-not-in-the-code)):* `discrepancy_events`, `work_management_daily_time_logs`, `employee_discrepancy_baselines`.

## Time & Attendance (15 tables)

*Documented earlier but not in the code (definitions kept in [Appendix A](#appendix-a---documented-tables-that-are-not-in-the-code)):* `device_sessions`, `work_schedules`, `work_schedule_days`, `work_schedule_holidays`, `schedule_assignments`, `public_holidays`, `shifts`, `shift_assignments`, `roster_periods`, `roster_entries`, `biometric_outage_fallbacks`.

### `presence_sessions`

Daily presence roll-up per employee combining all sources (agent, biometric, manual) - first/last seen, present minutes, break minutes.

Entity `TimeAttendance.PresenceSession` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `employee_id` | `uniqueidentifier` |  | FK -> employees |  |
| `date` | `date` |  |  | The work day |
| `first_seen_at` | `datetimeoffset` | yes |  | First sign of presence (any source) |
| `last_seen_at` | `datetimeoffset` | yes |  | Last sign of presence |
| `total_present_minutes` | `int` |  |  | Computed from all sources |
| `total_break_minutes` | `int` |  |  | Sum of break records |
| `source` | `nvarchar(20)` | yes |  | `biometric`, `agent`, `manual`, `mixed` |
| `status` | `nvarchar(20)` | yes |  | `present`, `absent`, `partial`, `on_leave` |
| `created_at` | `datetimeoffset` |  |  | Audit |
| `updated_at` | `datetimeoffset` |  |  | Audit |

**Unique:** `(tenant_id, employee_id, date)`

**Indexes:** `(employee_id)`

### `attendance_records`

Daily attendance summary - one row per employee per work day; stores schedule-expected values and clock-in/out actuals.

Entity `TimeAttendance.AttendanceRecord` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `employee_id` | `uniqueidentifier` |  | FK -> employees |  |
| `date` | `date` |  |  | The work day |
| `expected_working_day` | `bit` |  |  | True if schedule defines this as a working day |
| `work_time_type` | `nvarchar(20)` | yes |  | `fixed` or `flexible`; null if not a working day |
| `scheduled_start` | `time` | yes |  | from resolved schedule when work_time_type = fixed |
| `scheduled_end` | `time` | yes |  | from resolved schedule when work_time_type = fixed |
| `required_work_minutes` | `int` | yes |  | from resolved schedule when work_time_type = flexible |
| `schedule_timezone` | `nvarchar(50)` | yes |  | IANA timezone from resolved schedule |
| `is_holiday` | `bit` |  |  | True if date is a schedule holiday |
| `holiday_name` | `nvarchar(100)` | yes |  | holiday name if is_holiday = true |
| `actual_start` | `datetimeoffset` | yes |  | first check-in (biometric, agent, web, manual) |
| `actual_end` | `datetimeoffset` | yes |  | last check-out |
| `worked_minutes` | `int` |  |  | Total clocked time minus breaks |
| `break_minutes` | `int` |  |  | Total break time in minutes |
| `late_minutes` | `int` | yes |  | minutes late vs scheduled start on fixed days |
| `attendance_source` | `nvarchar(20)` | yes |  | `biometric`, `agent`, `web`, `manual`, `mixed` |
| `status` | `nvarchar(30)` |  |  | `on_time`, `late`, `active`, `clocked_out`, `off_day`, `no_schedule`, `policy_not_configured`, `not_clocked_in`, `short_hours`, `normal`, `on_time_off`, `worked_during_time_off`, `non_working_day`, `worked_on_non_working_day`, `over_break`, `on_break`, `missing_clock_out` |
| `created_at` | `datetimeoffset` |  |  |  |
| `updated_at` | `datetimeoffset` |  |  |  |
| `expected_work_mode_id` | `uniqueidentifier` | yes | FK -> tenant_work_modes |  |
| `expected_work_mode_name` | `nvarchar(max)` | yes |  |  |

**Unique:** `(tenant_id, employee_id, date)`

**Indexes:** `(employee_id)`; `(expected_work_mode_id)`; `(tenant_id, date)`

### `attendance_corrections`

Corrections to attendance facts after the fact (clock-in, clock-out, break, full day); approval flow when required by policy.

Entity `TimeAttendance.AttendanceCorrection` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `employee_id` | `uniqueidentifier` |  | FK -> employees |  |
| `legal_entity_id` | `uniqueidentifier` |  | FK -> legal_entities |  |
| `presence_session_id` | `uniqueidentifier` | yes | FK -> presence_sessions |  |
| `attendance_record_id` | `uniqueidentifier` | yes | FK -> attendance_records |  |
| `correction_type` | `nvarchar(30)` |  |  | `clock_in`, `clock_out`, `break`, `full_day` |
| `original_clock_in_at` | `datetimeoffset` | yes |  |  |
| `original_clock_out_at` | `datetimeoffset` | yes |  |  |
| `requested_clock_in_at` | `datetimeoffset` | yes |  |  |
| `requested_clock_out_at` | `datetimeoffset` | yes |  |  |
| `original_break_json` | `nvarchar(max)` | yes |  | original break intervals; JSON |
| `requested_break_json` | `nvarchar(max)` | yes |  | requested break intervals; JSON |
| `reason` | `nvarchar(255)` |  |  | Employee-provided reason |
| `status` | `nvarchar(20)` |  |  | `pending`, `approved`, `rejected`, `cancelled` |
| `requested_by_id` | `uniqueidentifier` |  | FK -> users |  |
| `reviewed_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `reviewed_at` | `datetimeoffset` | yes |  |  |
| `review_comment` | `nvarchar(max)` | yes |  |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `updated_at` | `datetimeoffset` |  |  |  |
| `approval_required` | `bit` |  |  |  |
| `approved_break_json` | `nvarchar(max)` | yes |  |  |
| `approved_clock_in_at` | `datetimeoffset` | yes |  |  |
| `approved_clock_out_at` | `datetimeoffset` | yes |  |  |
| `work_date` | `date` |  |  |  |

**Unique:** `(tenant_id, employee_id, work_date, correction_type)` where `status = 'pending'`

**Indexes:** `(attendance_record_id)`; `(employee_id)`; `(legal_entity_id)`; `(presence_session_id)`; `(requested_by_id)`; `(reviewed_by_id)`; `(tenant_id, legal_entity_id, employee_id, created_at)`; `(tenant_id, legal_entity_id, status, created_at)`

### `break_records`

Individual break intervals per employee, taken manually or auto-detected by the agent's idle threshold.

Entity `TimeAttendance.BreakRecord` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `employee_id` | `uniqueidentifier` |  | FK -> employees |  |
| `break_start` | `datetimeoffset` |  |  |  |
| `break_end` | `datetimeoffset` | yes |  | Null if ongoing |
| `break_type` | `nvarchar(30)` | yes |  | `lunch`, `prayer`, `smoke`, `personal`, `other` |
| `auto_detected` | `bit` |  |  | True if detected by agent idle threshold |
| `created_at` | `datetimeoffset` |  |  |  |
| `xmin` | `rowversion` |  |  | Concurrency token (SQL Server `rowversion`; the name is historical) |

**Unique:** `(tenant_id, employee_id)` where `break_end IS NULL`

**Indexes:** `(employee_id)`; `(tenant_id, employee_id, break_start)`

### `work_area_change_requests`

One-day expected work area (work mode) overrides. A lasting change of the remote reference point is `location_change_requests`.

Entity `TimeAttendance.WorkAreaChangeRequest` · RLS: `TenantStrict`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `employee_id` | `uniqueidentifier` |  | FK -> employees |  |
| `legal_entity_id` | `uniqueidentifier` |  | FK -> legal_entities | selected topbar Company context |
| `date` | `date` |  |  | The date the override applies to |
| `reason` | `nvarchar(max)` |  |  | Employee-provided reason |
| `status` | `nvarchar(20)` |  |  | `pending`, `approved`, `rejected`, `cancelled` |
| `requested_at` | `datetimeoffset` |  |  |  |
| `reviewed_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `reviewed_at` | `datetimeoffset` | yes |  |  |
| `review_comment` | `nvarchar(max)` | yes |  |  |
| `current_work_mode_id` | `uniqueidentifier` | yes | FK -> tenant_work_modes |  |
| `current_work_mode_name` | `nvarchar(120)` |  |  |  |
| `legacy_work_area_label` | `nvarchar(10)` | yes |  |  |
| `requested_work_mode_id` | `uniqueidentifier` | yes | FK -> tenant_work_modes |  |
| `requested_work_mode_name` | `nvarchar(120)` |  |  |  |

**Unique:** `(tenant_id, employee_id, date)` where `status IN ('pending', 'approved')`

**Indexes:** `(current_work_mode_id)`; `(employee_id)`; `(legal_entity_id)`; `(requested_work_mode_id)`; `(reviewed_by_id)`; `(tenant_id, status)`; `(tenant_id, legal_entity_id, status)`

### `clock_in_policies`

Clock-in source control, verification behavior, scope, and effective dates per company context.

Entity `TimeAttendance.ClockInPolicy` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `legal_entity_id` | `uniqueidentifier` |  | FK -> legal_entities | selected topbar Company context |
| `name` | `nvarchar(120)` |  |  | Policy name |
| `scope_type` | `nvarchar(30)` |  |  | `full_company`, `department`, `position`, `employee` |
| `effective_from` | `date` |  |  |  |
| `effective_to` | `date` | yes |  | null means currently active |
| `correction_requires_approval` | `bit` |  |  | Whether attendance corrections require manager approval |
| `notification_recipient_resolver` | `nvarchar(50)` |  |  | e.g., `management_coverage_owner` |
| `is_active` | `bit` |  |  |  |
| `created_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `updated_at` | `datetimeoffset` |  |  |  |
| `deduction_rules_changed_at` | `datetimeoffset` | yes |  |  |
| `xmin` | `rowversion` |  |  | Concurrency token (SQL Server `rowversion`; the name is historical) |

**Indexes:** `(created_by_id)`; `(legal_entity_id)`; `(tenant_id)`; `(tenant_id, legal_entity_id)`; `(tenant_id, legal_entity_id, is_active, scope_type)`

### `clock_in_late_deduction_rules`

Progressive late-arrival deduction rule brackets for a Clock-in Policy.

Entity `TimeAttendance.ClockInLateDeductionRule` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `clock_in_policy_id` | `uniqueidentifier` |  | FK -> clock_in_policies |  |
| `late_arrival_minute` | `int` |  |  | Bracket threshold in minutes; must be positive |
| `multiplier` | `decimal(5,2)` |  |  | Multiplier applied to late minutes in this bracket; 0 = no deduction (free range) |
| `time_off_type_id` | `uniqueidentifier` |  | FK -> leave_types | The leave type (`leave_types`) to deduct from |
| `is_active` | `bit` |  |  |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `updated_at` | `datetimeoffset` |  |  |  |

**Unique:** `(tenant_id, clock_in_policy_id, late_arrival_minute)`

**Indexes:** `(clock_in_policy_id)`; `(tenant_id)`; `(time_off_type_id)`; `(tenant_id, clock_in_policy_id)`

### `attendance_alert_deductions`

The leave a late clock-in / early clock-out alert costs under the clock-in policy: minutes × multiplier, charged to one time-off type's entitlement for the work date's year. One row per alert, so re-runs stay idempotent and refunds reverse exactly what was charged. The multiplier is frozen at the rule that first charged it.

Entity `TimeAttendance.Alerts.AttendanceAlertDeduction` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `alert_id` | `uniqueidentifier` |  |  |  |
| `charge_audit_id` | `uniqueidentifier` | yes | FK -> leave_balance_audits |  |
| `charged_at` | `datetimeoffset` | yes |  |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `created_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `deleted_at` | `datetimeoffset` | yes |  |  |
| `employee_id` | `uniqueidentifier` |  | FK -> employees |  |
| `hours` | `decimal(10,2)` |  |  |  |
| `is_deleted` | `bit` |  |  |  |
| `leave_type_id` | `uniqueidentifier` |  | FK -> leave_types |  |
| `minutes` | `int` |  |  |  |
| `multiplier` | `decimal(6,2)` |  |  |  |
| `refund_audit_id` | `uniqueidentifier` | yes | FK -> leave_balance_audits |  |
| `refunded_at` | `datetimeoffset` | yes |  |  |
| `status` | `nvarchar(20)` |  |  | `pending`, `charged`, `refunded` |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `updated_at` | `datetimeoffset` | yes |  |  |
| `year` | `int` |  |  |  |
| `xmin` | `rowversion` |  |  | Concurrency token (SQL Server `rowversion`; the name is historical) |

**Unique:** `(tenant_id, alert_id)`

**Indexes:** `(charge_audit_id)`; `(created_by_id)`; `(employee_id)`; `(leave_type_id)`; `(refund_audit_id)`; `(tenant_id, employee_id, status)`

### `attendance_alerts`

One attendance problem of one employee on one finished day (or one location/idle notification), materialised so a reviewer can resolve it in the Inbox (plan E1). Resolving it as excused or converted-to-leave takes the day out of every attendance count; confirmed keeps it counted but marks it reviewed.

Entity `TimeAttendance.Alerts.AttendanceAlert` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `converted_leave_request_id` | `uniqueidentifier` | yes | FK -> leave_requests |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `created_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `deleted_at` | `datetimeoffset` | yes |  |  |
| `details_json` | `nvarchar(max)` | yes |  | JSON |
| `detected_at` | `datetimeoffset` |  |  |  |
| `employee_id` | `uniqueidentifier` |  | FK -> employees |  |
| `is_deleted` | `bit` |  |  |  |
| `legal_entity_id` | `uniqueidentifier` | yes | FK -> legal_entities |  |
| `note` | `nvarchar(2000)` | yes |  |  |
| `outcome` | `nvarchar(30)` | yes |  |  |
| `resolved_at` | `datetimeoffset` | yes |  |  |
| `resolved_by_employee_id` | `uniqueidentifier` | yes | FK -> employees |  |
| `severity` | `nvarchar(20)` |  |  |  |
| `signal_key` | `nvarchar(40)` |  |  |  |
| `source_id` | `uniqueidentifier` | yes |  |  |
| `status` | `nvarchar(20)` |  |  | `open`, `resolved` |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `updated_at` | `datetimeoffset` | yes |  |  |
| `work_date` | `date` |  |  |  |

**Unique:** `(tenant_id, employee_id, work_date, signal_key, source_id)` where `is_deleted = 0`

**Indexes:** `(converted_leave_request_id)`; `(created_by_id)`; `(employee_id)`; `(legal_entity_id)`; `(resolved_by_employee_id)`; `(tenant_id, status, employee_id)`

### `clock_in_exemptions`

A period in which one employee did not have to clock in, because their work mode has `ClockInRequired` = false. EndsOn is inclusive; null = still running. Kept as history so changing someone's work mode (or the mode itself) never re-judges the days before the change.

Entity `TimeAttendance.ClockInExemption` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `created_by_user_id` | `uniqueidentifier` |  | FK -> users |  |
| `employee_id` | `uniqueidentifier` |  | FK -> employees |  |
| `ends_on` | `date` | yes |  |  |
| `starts_on` | `date` |  |  |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `updated_at` | `datetimeoffset` | yes |  |  |

**Unique:** `(tenant_id, employee_id, starts_on)`

**Indexes:** `(created_by_user_id)`; `(employee_id)`

### `daily_work_location_confirmations`

One row per employee per calendar day: which of the three approved work-location options they picked on the tray's daily confirm screen, and the GPS fix captured at that moment (null when location tracking is off for the tenant). Re-confirming the same day overwrites the row. Read by LocationRuleEvaluatorJob to know which reference point (office vs. home/other) applies today, and by ConfirmWorkLocationCommandHandler to auto-register EmployeeWorkLocation the first time an employee ever confirms Home/Other.

Entity `TimeAttendance.DailyWorkLocationConfirmation` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `accuracy_meters` | `float` | yes |  |  |
| `confirmed_at` | `datetimeoffset` |  |  |  |
| `employee_id` | `uniqueidentifier` |  | FK -> employees |  |
| `latitude` | `float` | yes |  |  |
| `location_type` | `nvarchar(20)` |  |  |  |
| `longitude` | `float` | yes |  |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `work_date` | `date` |  |  |  |

**Unique:** `(tenant_id, employee_id, work_date)`

**Indexes:** `(employee_id)`

### `employee_work_locations`

A remote/WFH employee's registered reference point, used to validate later check-ins against (mirrors what LegalEntity's office point does for onsite employees). One row per employee - auto-registered from their first real clock-in while working remotely, never from a separate "confirm your location" screen. Only ever replaced through an approved LocationChangeRequest the employee then opts to apply on a later clock-in.

Entity `TimeAttendance.EmployeeWorkLocation` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `accuracy_meters` | `float` | yes |  |  |
| `employee_id` | `uniqueidentifier` |  | FK -> employees |  |
| `latitude` | `float` |  |  |  |
| `longitude` | `float` |  |  |  |
| `registered_at` | `datetimeoffset` |  |  |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `updated_at` | `datetimeoffset` |  |  |  |

**Unique:** `(tenant_id, employee_id)`

**Indexes:** `(employee_id)`

**Checks:** `latitude BETWEEN -90 AND 90`; `longitude BETWEEN -180 AND 180`

### `employee_work_schedules`

Effective-dated personal work schedule for one employee. The row with the latest EffectiveFrom on or before a date applies on that date. UsesCompanyDefault = true means "follow the legal entity's hours" from that date (Start/End/BreakMinutes are then null).

Entity `TimeAttendance.EmployeeWorkSchedule` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `break_minutes` | `int` | yes |  |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `created_by_user_id` | `uniqueidentifier` |  | FK -> users |  |
| `effective_from` | `date` |  |  |  |
| `employee_id` | `uniqueidentifier` |  | FK -> employees |  |
| `end_time` | `time` | yes |  |  |
| `start_time` | `time` | yes |  |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `updated_at` | `datetimeoffset` | yes |  |  |
| `uses_company_default` | `bit` |  |  |  |
| `working_days` | `nvarchar(32)` |  |  |  |

**Unique:** `(tenant_id, employee_id, effective_from)`

**Indexes:** `(created_by_user_id)`; `(employee_id)`

### `location_change_requests`

An employee's request to move their registered remote work location (EmployeeWorkLocation) to a new point. Deliberately a separate table from WorkAreaChangeRequest: that entity is scoped to a single specific Date (a one-day onsite/remote override), while this represents a persistent "this is where I work from now" change with no date at all.

Entity `TimeAttendance.LocationChangeRequest` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `applied_at` | `datetimeoffset` | yes |  |  |
| `employee_id` | `uniqueidentifier` |  | FK -> employees |  |
| `legal_entity_id` | `uniqueidentifier` |  | FK -> legal_entities |  |
| `reason` | `nvarchar(max)` |  |  |  |
| `requested_accuracy_meters` | `float` | yes |  |  |
| `requested_at` | `datetimeoffset` |  |  |  |
| `requested_latitude` | `float` |  |  |  |
| `requested_longitude` | `float` |  |  |  |
| `review_comment` | `nvarchar(max)` | yes |  |  |
| `reviewed_at` | `datetimeoffset` | yes |  |  |
| `reviewed_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `status` | `nvarchar(20)` |  |  | `pending`, `approved`, `rejected`, `cancelled`, `applied` |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |

**Unique:** `(tenant_id, employee_id)` where `status IN ('pending', 'approved')`

**Indexes:** `(employee_id)`; `(legal_entity_id)`; `(reviewed_by_id)`; `(tenant_id, status)`; `(tenant_id, legal_entity_id, status)`

**Checks:** `requested_latitude BETWEEN -90 AND 90`; `requested_longitude BETWEEN -180 AND 180`

### `tenant_work_modes`

Work modes of a company (legal entity): which clock-in channels are allowed, whether a photo and a clock-in are required, and how the location is checked. Replaced the global `work_modes` lookup.

Entity `TimeAttendance.WorkMode` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `allows_daily_location_choice` | `bit` |  |  |  |
| `biometric_enabled` | `bit` |  |  |  |
| `clock_in_required` | `bit` |  |  |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `display_order` | `int` |  |  |  |
| `is_active` | `bit` |  |  |  |
| `is_system_seeded` | `bit` |  |  |  |
| `legal_entity_id` | `uniqueidentifier` |  | FK -> legal_entities |  |
| `name` | `nvarchar(120)` |  |  |  |
| `photo_required` | `bit` |  |  |  |
| `self_registers_location` | `bit` |  |  |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `tray_enabled` | `bit` |  |  |  |
| `updated_at` | `datetimeoffset` |  |  |  |
| `web_enabled` | `bit` |  |  |  |

**Indexes:** `(legal_entity_id)`; `(tenant_id)`; `(tenant_id, legal_entity_id)`; `(tenant_id, legal_entity_id, is_active)`

## Identity Verification (5 tables)

*Documented earlier but not in the code (definitions kept in [Appendix A](#appendix-a---documented-tables-that-are-not-in-the-code)):* `verification_policies`, `verification_records`, `verification_evidence_assets`, `verification_reference_photos`, `biometric_devices`, `biometric_enrollments`, `biometric_events`, `biometric_audit_logs`.

### `biometric_enrollment_attempts`

One AWS Rekognition Face Liveness session lifecycle. AwsSessionId is opaque to us - it is only ever passed back to Rekognition, never interpreted locally.

Entity `Monitoring.Biometrics.BiometricEnrollmentAttempt` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `agent_device_id` | `uniqueidentifier` |  | FK -> tray_device_registrations |  |
| `aws_session_id` | `nvarchar(200)` |  |  |  |
| `challenge_type` | `nvarchar(64)` |  |  |  |
| `completed_at` | `datetimeoffset` | yes |  |  |
| `confidence` | `real` | yes |  |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `employee_id` | `uniqueidentifier` |  | FK -> employees |  |
| `failure_reason` | `nvarchar(max)` | yes |  |  |
| `region` | `nvarchar(32)` |  |  |  |
| `status` | `nvarchar(20)` |  |  | `Pending`, `Succeeded`, `Failed`, `Expired` |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |

**Indexes:** `(agent_device_id)`; `(employee_id)`; `(tenant_id, employee_id, created_at)`

### `biometric_profiles`

One enrolled biometric profile per employee. Unique on (tenant_id, employee_id).

Entity `Monitoring.Biometrics.BiometricProfile` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `employee_id` | `uniqueidentifier` |  | FK -> employees |  |
| `enrolled_at` | `datetimeoffset` |  |  |  |
| `left_reference_photo_file_id` | `uniqueidentifier` | yes | FK -> file_records |  |
| `reference_photo_file_id` | `uniqueidentifier` | yes | FK -> file_records |  |
| `right_reference_photo_file_id` | `uniqueidentifier` | yes | FK -> file_records |  |
| `status` | `nvarchar(20)` |  |  | `Enrolled`, `Failed` |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `updated_at` | `datetimeoffset` |  |  |  |

**Unique:** `(tenant_id, employee_id)`

**Indexes:** `(employee_id)`; `(left_reference_photo_file_id)`; `(reference_photo_file_id)`; `(right_reference_photo_file_id)`

### `employee_check_ins`

A tray check-in: device, location and the linked face scan.

Entity `Monitoring.CheckIn.EmployeeCheckIn` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `checked_in_at` | `datetimeoffset` |  |  |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `device_registration_id` | `uniqueidentifier` |  | FK -> tray_device_registrations |  |
| `device_serial_number` | `nvarchar(200)` | yes |  |  |
| `face_scan_id` | `uniqueidentifier` | yes | FK -> monitoring_face_scans |  |
| `latitude` | `float` | yes |  |  |
| `location_accuracy` | `float` | yes |  |  |
| `location_address` | `nvarchar(500)` | yes |  |  |
| `longitude` | `float` | yes |  |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `user_id` | `uniqueidentifier` |  | FK -> users |  |

**Unique:** `(face_scan_id)`

**Indexes:** `(device_registration_id)`; `(user_id)`; `(tenant_id, device_registration_id)`; `(tenant_id, user_id, checked_in_at)`

### `face_verification_attempts`

One clock-in/clock-out face check from the tray. Consecutive failures decide when the employee is let through anyway (with their manager alerted to review the photo).

Entity `Monitoring.CheckIn.FaceVerificationAttempt` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `employee_id` | `uniqueidentifier` |  | FK -> employees |  |
| `failure_reason` | `nvarchar(50)` | yes |  |  |
| `outcome` | `nvarchar(20)` |  |  |  |
| `photo_file_id` | `uniqueidentifier` | yes | FK -> file_records |  |
| `purpose` | `nvarchar(20)` |  |  |  |
| `similarity_score` | `real` | yes |  |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |

**Indexes:** `(employee_id)`; `(photo_file_id)`; `(tenant_id, employee_id, purpose, created_at)`

### `monitoring_face_scans`

The photo taken at a check-in (object-storage key) and its similarity to the enrolled reference photo.

Entity `Monitoring.CheckIn.MonitoringFaceScan` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `check_in_id` | `uniqueidentifier` |  | FK -> employee_check_ins |  |
| `content_type` | `nvarchar(100)` |  |  |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `file_size_bytes` | `bigint` |  |  |  |
| `similarity_score` | `real` | yes |  |  |
| `status` | `nvarchar(50)` |  |  | `pending_scan`, `available`, `failed`, `verified`, `not_matched`, `no_reference_photo` |
| `storage_key` | `nvarchar(850)` |  |  |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `updated_at` | `datetimeoffset` | yes |  |  |

**Unique:** `(storage_key)`; `(tenant_id, check_in_id)`

**Indexes:** `(check_in_id)`

## Productivity Analytics (0 tables)

*Documented earlier but not in the code (definitions kept in [Appendix A](#appendix-a---documented-tables-that-are-not-in-the-code)):* `daily_employee_report`, `weekly_employee_report`, `monthly_employee_report`, `monitoring_snapshot`, `wms_productivity_snapshots`.

---

# Pillar 3 - Work Management

> Excluded as Phase 2 per schema files: `workspace_teams_links`, `teams_member_sync_status`, `project_workspaces` (reference only), all of wms-chat, and only `task_automation_rules` from wms-integrations. Customize Dashboard is Phase 2 but has no committed tables. GitHub repository integration, Collaboration and most of the planned sprint tables were scoped to Phase 1 but are not in the code (Appendix A).

## Foundation + Projects + Objectives (14 tables)

> **Scope note (2026-08-03):** Workspaces are not part of Work Management Phase 1 — `workspaces`, `workspace_roles`, and `workspace_members` are removed below (previously documented here, never implemented in code). Project/Objective visibility, membership, and invitations are Objective-scoped, not workspace-scoped. `objective_participants` is also removed — Objective participation is represented only through `project_members`. `objective_categories`, `key_results`, and `okr_check_ins` (Appendix A) are **deferred**: not part of the current Objectives implementation (the `objectives` table below has no `category_id` for now). Project logo/cover attachment goes through the existing generic `entity_assets` table (see Infrastructure section above), not a `projects.logo_file_id` column.
>
> **Known follow-up (not resolved here):** removing `workspaces` leaves dangling `workspace_id` FK references documented on `key_results` (deferred, this section), and on `tasks`/`time_logs` (Task Management + Worklogs), `documents`/`wiki_pages` (Collaboration), and `repositories` (GitHub Repository Integration) in Appendix A. Those five tables belong to later, not-yet-scoped Work Management phases (Task Management, Sprint Planning, Collaboration, GitHub Integration) — resolving their workspace dependency is deferred to when each of those phases is actually planned, not fixed as part of this Projects/Objectives build.

*Documented earlier but not in the code (definitions kept in [Appendix A](#appendix-a---documented-tables-that-are-not-in-the-code)):* `project_link_invitations`, `project_links`, `objective_categories`, `objective_change_requests`, `key_results`, `okr_check_ins`.

### `project_categories`

Tenant-scoped user-defined project categories, selected during Project creation.

Entity `WorkManagement.Projects.ProjectCategory` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `name` | `nvarchar(100)` |  |  | Trimmed user-visible name |
| `is_active` | `bit` |  |  |  |
| `created_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `updated_at` | `datetimeoffset` | yes |  |  |
| `deleted_at` | `datetimeoffset` | yes |  |  |
| `is_deleted` | `bit` |  |  |  |

**Unique:** `(tenant_id, name)`

**Indexes:** `(created_by_id)`

**Rule:** Project categories and Objective categories are independent catalogs. An unused category may be deleted. A referenced category requires a replacement category; reassignment and deletion occur in one transaction. Categories do not control access, lifecycle, or workflow.

### `projects`

Work containers holding Objectives and tasks. No workspace dependency in Phase 1 — visibility is membership-only through `project_members`.

Entity `WorkManagement.Projects.Project` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants | trusted server-resolved, never frontend-supplied |
| `owning_legal_entity_id` | `uniqueidentifier` |  | FK -> legal_entities | set from active legal entity context, never frontend-supplied |
| `category_id` | `uniqueidentifier` |  | FK -> project_categories | must belong to current tenant |
| `name` | `nvarchar(200)` |  |  |  |
| `identifier` | `nvarchar(20)` |  |  | Tenant-unique uppercase task key prefix; backend trims/uppercases/validates; immutable after first task exists |
| `next_task_number` | `bigint` |  |  | atomically incremented when creating a task; default `1L` |
| `description` | `nvarchar(max)` | yes |  |  |
| `lead_id` | `uniqueidentifier` |  | FK -> employees | Project Owner/Lead; equals the creator at creation time, never frontend-supplied; lead-transfer API is out of scope |
| `start_date` | `date` |  |  |  |
| `target_date` | `date` |  |  | must not be earlier than start_date |
| `color` | `nvarchar(20)` | yes |  |  |
| `actual_hours` | `decimal(18,2)` | yes |  | non-negative when present |
| `allocated_hours` | `decimal(18,2)` |  |  | hours reserved by child Objectives and tasks; default `0m` |
| `completed_hours` | `decimal(18,2)` |  |  | credited Task time rolled up from Project Tasks; default `0m` |
| `is_active` | `bit` |  |  |  |
| `is_achieved` | `bit` |  |  | added 2026-08-08 (Achieve workflow). Lead-only, always-immediate completion state, independent of `is_active`. Requires every top-level milestone (direct child of the Default Objective) to already be Achieved |
| `achieved_at` | `datetimeoffset` | yes |  | set when `is_achieved` flips true, cleared on Unachieve |
| `created_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `updated_at` | `datetimeoffset` | yes |  |  |
| `deleted_at` | `datetimeoffset` | yes |  |  |
| `icon` | `nvarchar(64)` | yes |  |  |
| `is_deleted` | `bit` |  |  |  |
| `next_meeting_number` | `bigint` |  |  |  |
| `system_purpose` | `nvarchar(50)` | yes |  |  |

**Unique:** `(tenant_id, identifier)`; `(tenant_id, system_purpose)` where `system_purpose IS NOT NULL`

**Indexes:** `(category_id)`; `(created_by_id)`; `(lead_id)`; `(owning_legal_entity_id)`; `(tenant_id, is_achieved)`; `(tenant_id, category_id, is_active)`; `(tenant_id, owning_legal_entity_id, updated_at)`

No concurrency token: every new task and meeting increments a counter on this row (task 42 report). Project hour indicators are warning-only: planning over-allocation is `actual_hours IS NOT NULL AND allocated_hours > actual_hours`; execution overrun is `allocated_hours > 0 AND completed_hours > allocated_hours`. Over-allocation never blocks creation or edits.

**Forbidden:** `workspace_id`, `logo_file_id` (logo/cover goes through `entity_assets`, `owner_type = 'project'`), permanent public R2 URL, frontend-controlled `tenant_id`/`owning_legal_entity_id`/`lead_id` at creation, `is_private` (visibility is membership-only, not a flag), `icon_url` (superseded by the `entity_assets`-linked logo), free-form `status` string (superseded by `is_active`).

### `project_members`

Source of truth for Project visibility and access. Every membership is Objective-specific — there is no project-wide-only membership row.

Entity `WorkManagement.ProjectMembers.ProjectMember` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `project_id` | `uniqueidentifier` |  | FK -> projects |  |
| `objective_id` | `uniqueidentifier` |  | FK -> objectives | not null; must belong to `project_id` |
| `employee_id` | `uniqueidentifier` |  | FK -> employees | Must be an active employee of the same tenant |
| `membership_source` | `nvarchar(30)` |  |  | `system` (creator, at Project creation) or `objective_invitation` (via accepted invitation) |
| `is_active` | `bit` |  |  | false when removed, deactivated, or employee offboarded |
| `joined_at` | `datetimeoffset` |  |  |  |
| `removed_at` | `datetimeoffset` | yes |  | set on deactivation, cleared on reactivation |
| `created_at` | `datetimeoffset` |  |  |  |
| `updated_at` | `datetimeoffset` | yes |  |  |
| `created_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `deleted_at` | `datetimeoffset` | yes |  |  |
| `is_deleted` | `bit` |  |  |  |

**Unique:** `(tenant_id, project_id, objective_id, employee_id)`

**Indexes:** `(created_by_id)`; `(employee_id)`; `(objective_id)`; `(project_id)`; `(tenant_id, employee_id, is_active, project_id)`; `(tenant_id, project_id, objective_id, is_active)`

**Forbidden:** `role` (no role column — permission/business-scope checks are separate from membership), direct employee addition to a new Objective outside the invitation flow.

### `project_member_invitations`

Invitations that target one specific Objective; acceptance creates or reactivates the Objective-specific `project_members` row.

Entity `WorkManagement.ProjectInvitations.ProjectMemberInvitation` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `project_id` | `uniqueidentifier` |  | FK -> projects |  |
| `objective_id` | `uniqueidentifier` |  | FK -> objectives | must belong to `project_id` |
| `invited_employee_id` | `uniqueidentifier` |  | FK -> employees | must be active and in current tenant |
| `status` | `nvarchar(20)` |  |  | `pending`, `accepted`, `declined`, `expired`, `cancelled` |
| `invited_by_id` | `uniqueidentifier` |  | FK -> employees |  |
| `decided_at` | `datetimeoffset` | yes |  |  |
| `expires_at` | `datetimeoffset` | yes |  |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `updated_at` | `datetimeoffset` | yes |  |  |
| `created_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `deleted_at` | `datetimeoffset` | yes |  |  |
| `invite_type` | `nvarchar(20)` |  |  | `member`, `leader`; default `member` |
| `is_deleted` | `bit` |  |  |  |

**Unique:** `(tenant_id, objective_id)` where `status = 'pending' AND invite_type = 'leader'`; `(tenant_id, project_id, objective_id, invited_employee_id)` where `status = 'pending'`

**Indexes:** `(created_by_id)`; `(invited_by_id)`; `(invited_employee_id)`; `(objective_id)`; `(project_id)`; `(tenant_id, invited_employee_id, status)`

**Forbidden:** `role` (no role concept on invitations either).

### `version_statuses`

Global (not tenant-scoped) fixed lookup, seeded with exactly three rows at startup — same shape and seeding mechanism (`LookupDataSeeder`, `Id`/`Code`/`Label`) as `employment_types`/`severities`/etc. Version status moves only through the signed-movement API (`PATCH .../versions/{id}/status`), never a free-form string.

Entity `WorkManagement.Versions.VersionStatus` · RLS: none

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `int` |  | PK | fixed seed IDs, matches the repo's existing lookup-table convention (not `smallint` — no other lookup in this repo uses `smallint`) |
| `code` | `nvarchar(20)` |  |  | `planned` / `released` / `archived` |
| `label` | `nvarchar(50)` |  |  | display name, e.g. `Planned` |

**Unique:** `(code)`

**Seed rows:** `1 = planned/Planned`, `2 = released/Released`, `3 = archived/Archived`.

### `versions`

Release versions of a project (planned/released/archived via `status_id`).

Entity `WorkManagement.Versions.ProjectVersion` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `project_id` | `uniqueidentifier` |  | FK -> projects |  |
| `name` | `nvarchar(100)` |  |  |  |
| `description` | `nvarchar(max)` | yes |  |  |
| `status_id` | `int` |  | FK -> version_statuses | the Default Version created with a Project uses `1` (planned) |
| `created_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `updated_at` | `datetimeoffset` | yes |  |  |
| `deleted_at` | `datetimeoffset` | yes |  |  |
| `is_deleted` | `bit` |  |  |  |

**Indexes:** `(created_by_id)`; `(project_id)`; `(status_id)`; `(tenant_id, project_id, status_id)`

No concurrency token. **Forbidden:** `release_date` (moved to `release_calendar.scheduled_date`), free-form `status` string (superseded by `status_id`).

### `release_calendar`

Scheduled release reminder for a Version, owned by the Project creator only (not Project or Objective members in general).

Entity `WorkManagement.ReleaseCalendar.ReleaseCalendarEntry` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `project_id` | `uniqueidentifier` |  | FK -> projects |  |
| `version_id` | `uniqueidentifier` |  | FK -> versions | must belong to `project_id` |
| `recipient_user_id` | `uniqueidentifier` |  | FK -> users | the Project creator |
| `scheduled_date` | `date` |  |  | taken from the Project creation `releaseDate` field |
| `reminder_type` | `nvarchar(30)` |  |  | `project_release` |
| `notes` | `nvarchar(max)` | yes |  |  |
| `is_active` | `bit` |  |  |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `updated_at` | `datetimeoffset` | yes |  |  |
| `created_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `deleted_at` | `datetimeoffset` | yes |  |  |
| `is_deleted` | `bit` |  |  |  |

**Unique:** `(version_id, recipient_user_id)` where `is_active = 1 AND reminder_type = 'project_release'`

**Indexes:** `(created_by_id)`; `(project_id)`; `(recipient_user_id)`; `(tenant_id, recipient_user_id, scheduled_date, is_active)`

**Forbidden:** `workspace_id`.

### `labels`

Project-scoped labels, optionally set during Project creation.

Entity `WorkManagement.Labels.Label` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `project_id` | `uniqueidentifier` |  | FK -> projects |  |
| `name` | `nvarchar(50)` |  |  | trimmed; duplicates within the same creation request rejected before persistence |
| `color` | `nvarchar(20)` |  |  |  |
| `created_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `updated_at` | `datetimeoffset` | yes |  |  |
| `deleted_at` | `datetimeoffset` | yes |  |  |
| `is_deleted` | `bit` |  |  |  |

**Unique:** `(tenant_id, project_id, name)`

**Indexes:** `(created_by_id)`; `(project_id)`

### `objectives`

Objectives and child Objectives (frontend may label these "Milestones"; the database/backend name stays `objectives`). Exactly one Default Objective per Project is the root; child Objectives nest under any Objective in the same Project.

Entity `WorkManagement.Objectives.Objective` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `project_id` | `uniqueidentifier` |  | FK -> projects | the Default Objective's `project_id` equals its owning Project's ID; child Objectives use the same `project_id` |
| `parent_objective_id` | `uniqueidentifier` | yes | FK -> objectives | self-reference to another Objective, never to a Project ID; null only for the Default Objective |
| `is_default` | `bit` |  |  | at most one `true` row per `project_id` (partial unique index) |
| `title` | `nvarchar(255)` |  |  | for the Default Objective, mirrors `projects.name` and stays in sync on Project edit |
| `description` | `nvarchar(max)` | yes |  | for the Default Objective, mirrors `projects.description` |
| `owner_id` | `uniqueidentifier` |  | FK -> employees | the Objective's current Head. For a non-default Objective this is reassigned by Transfer; for the Default Objective it equals the Project's `lead_id` and is never transferred |
| `reporting_manager_id` | `uniqueidentifier` | yes | FK -> employees | null only for the Default Objective. Documented as "frozen at creation" by the 2026-08-04 milestone-hierarchy plan, but the 2026-08-06 membership/Achieve plan made it dynamic — it tracks the *parent* Objective's *current* Head, cascaded to direct children only (one level) whenever a Transfer applies. Pending Delete/Edit/Transfer/Achieve/Unachieve requests on this Objective route to whoever holds this column at request-creation time |
| `is_active` | `bit` |  |  | the Default Objective cannot be deactivated while the Project remains active |
| `start_date` | `date` |  |  | for the Default Objective, mirrors `projects.start_date` |
| `end_date` | `date` |  |  | must not be earlier than start_date; for the Default Objective, mirrors `projects.target_date` |
| `progress` | `decimal(5,2)` |  |  | default `0m` |
| `actual_hours` | `decimal(18,2)` | yes |  | non-negative; for the Default Objective, mirrors `projects.actual_hours` |
| `allocated_hours` | `decimal(18,2)` |  |  | non-negative; Objective-specific, not mirrored from Project; default `0m` |
| `completed_hours` | `decimal(18,2)` |  |  | non-negative; Objective-specific, not mirrored from Project; default `0m` |
| `is_achieved` | `bit` |  |  | added 2026-08-08 (Achieve workflow). Requires every *direct* child Objective to already be Achieved (shallow check; transitively enforced bottom-up). Default Objective can never be Achieved directly — use the Project-level Achieve endpoint instead. Frozen for Edit/Transfer/member-add-remove while true (mirrors the existing `!is_active` freeze), but Delete is unaffected |
| `achieved_at` | `datetimeoffset` | yes |  | set when `is_achieved` flips true, cleared on Unachieve |
| `created_at` | `datetimeoffset` |  |  |  |
| `updated_at` | `datetimeoffset` | yes |  |  |
| `created_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `creator_position_objective_id` | `uniqueidentifier` | yes | FK -> objectives |  |
| `deleted_at` | `datetimeoffset` | yes |  |  |
| `is_deleted` | `bit` |  |  |  |
| `xmin` | `rowversion` |  |  | Concurrency token (SQL Server `rowversion`; the name is historical) |

**Unique:** `(tenant_id, project_id)` where `is_default = 1`

**Indexes:** `(created_by_id)`; `(creator_position_objective_id)`; `(owner_id)`; `(parent_objective_id)`; `(project_id)`; `(reporting_manager_id)`; `(tenant_id, reporting_manager_id)`; `(tenant_id, owner_id, is_active)`; `(tenant_id, project_id, is_achieved)`; `(tenant_id, project_id, parent_objective_id)`

Optimistic concurrency through the `xmin` `rowversion` column. Hour indicators are the same warning-only formulas as `projects` and never block creation or edits. **Deferred (not part of the current implementation):** `category_id` / `objective_categories` linkage, `quarter`. **Forbidden:** `workspace_id`.

**Removed (2026-08-03):** `objective_participants` — Objective participation is represented only through `project_members` (every membership row is Objective-specific); this table previously described a separate, now-unused participation model.

### `wm_approval_requests`

One pending-or-decided approval for any Work Management action, replacing the per-type request tables. The approver is resolved from the target's creator position in the project Module tree (see the 2026-09-28 hierarchy/approval/notification engine spec).

Entity `WorkManagement.Approvals.WorkApprovalRequest` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `action_type` | `nvarchar(40)` |  |  | `task.create`, `meeting.create`, `meeting.move`, `task.edit`, `task.delete`, `task.status_change`, `task.comment`, `module.edit`, `module.delete`, `module.transfer`, `module.achieve`, `module.unachieve`, `module.allocation_extend`, `module.member_add`, `module.member_remove`, `sprint.create`, `sprint.edit`, `sprint.delete`, `sprint.start`, `sprint.complete`, `sprint.achieve`, `project.status_template_change` |
| `applied_payload_json` | `nvarchar(max)` | yes |  | JSON |
| `approver_employee_id` | `uniqueidentifier` |  | FK -> employees |  |
| `approver_source` | `nvarchar(20)` |  |  |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `created_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `decided_at` | `datetimeoffset` | yes |  |  |
| `decided_by_employee_id` | `uniqueidentifier` | yes | FK -> employees |  |
| `decision_comment` | `nvarchar(max)` | yes |  |  |
| `deleted_at` | `datetimeoffset` | yes |  |  |
| `is_deleted` | `bit` |  |  |  |
| `payload_json` | `nvarchar(max)` |  |  | JSON |
| `position_objective_id` | `uniqueidentifier` | yes | FK -> objectives |  |
| `project_id` | `uniqueidentifier` |  | FK -> projects |  |
| `requested_by_employee_id` | `uniqueidentifier` |  | FK -> employees |  |
| `reverted_at` | `datetimeoffset` | yes |  |  |
| `reverted_by_employee_id` | `uniqueidentifier` | yes | FK -> employees |  |
| `status` | `nvarchar(20)` |  |  | `pending`, `approved`, `rejected`, `cancelled`, `stale` |
| `target_id` | `uniqueidentifier` | yes |  |  |
| `target_title` | `nvarchar(500)` |  |  |  |
| `target_type` | `nvarchar(20)` |  |  | `module`, `task`, `sprint`, `project`, `meeting` |
| `target_updated_at_snapshot` | `datetimeoffset` | yes |  |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `undo_state_json` | `nvarchar(max)` | yes |  | JSON |
| `updated_at` | `datetimeoffset` | yes |  |  |

**Unique:** `(tenant_id, target_type, target_id, action_type)` where `status = 'pending' AND target_id IS NOT NULL`

**Indexes:** `(approver_employee_id)`; `(created_by_id)`; `(decided_by_employee_id)`; `(position_objective_id)`; `(project_id)`; `(requested_by_employee_id)`; `(reverted_by_employee_id)`; `(tenant_id, approver_employee_id, status)`; `(tenant_id, project_id, status)`

### `wm_module_hour_summaries`

Pre-computed estimated-hours totals of ONE Module's own top-level tasks (not its child Modules), so My Team's Team Progress reads one small row per Module instead of aggregating every task on each poll. Id is the Module (Objective) id. Written only by the database: the `dbo.wm_refresh_module_hour_summary` stored procedure, called by triggers on `tasks`, `task_statuses` and `objectives`, recomputes a row whenever a task in that Module is inserted, deleted, or has its status, estimate, progress, due date, parent or Module changed, and when a task status's MarksTaskComplete flips. The application never writes it. A Module with no row yet simply has no tasks. Buckets follow TaskProgressClassifier without the date rule: Completed (MarksTaskComplete status or 100%), In progress (&gt; 0%), otherwise Not started.

Entity `WorkManagement.Objectives.ModuleHourSummary` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `completed_hours` | `decimal(18,2)` |  |  |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `created_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `deleted_at` | `datetimeoffset` | yes |  |  |
| `earliest_open_due_date` | `date` | yes |  |  |
| `in_progress_hours` | `decimal(18,2)` |  |  |  |
| `is_deleted` | `bit` |  |  |  |
| `not_started_hours` | `decimal(18,2)` |  |  |  |
| `project_id` | `uniqueidentifier` |  | FK -> projects |  |
| `task_count` | `int` |  |  |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `unestimated_task_count` | `int` |  |  |  |
| `updated_at` | `datetimeoffset` | yes |  |  |

**Indexes:** `(created_by_id)`; `(project_id)`; `(tenant_id, project_id)`

### `wm_monitor_alerts`

One problem the project monitor found on a Module, sprint or task (e.g. over capacity, past its end date). Open while ResolvedAt is null; (TargetId, RuleCode, SubjectEmployeeId) identifies the problem across hourly runs, so its creator position is notified once, and again only if it comes back after being resolved.

Entity `WorkManagement.Monitoring.MonitorAlert` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `created_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `deleted_at` | `datetimeoffset` | yes |  |  |
| `details_json` | `nvarchar(max)` |  |  | JSON |
| `first_detected_at` | `datetimeoffset` |  |  |  |
| `is_deleted` | `bit` |  |  |  |
| `last_seen_at` | `datetimeoffset` |  |  |  |
| `message` | `nvarchar(1000)` |  |  |  |
| `notified_at` | `datetimeoffset` | yes |  |  |
| `project_id` | `uniqueidentifier` |  | FK -> projects |  |
| `resolved_at` | `datetimeoffset` | yes |  |  |
| `rule_code` | `nvarchar(40)` |  |  |  |
| `subject_employee_id` | `uniqueidentifier` | yes | FK -> employees |  |
| `target_id` | `uniqueidentifier` |  |  |  |
| `target_title` | `nvarchar(500)` |  |  |  |
| `target_type` | `nvarchar(20)` |  |  | `module`, `sprint`, `task` |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `updated_at` | `datetimeoffset` | yes |  |  |

**Unique:** `(tenant_id, target_id, rule_code, subject_employee_id)` where `resolved_at IS NULL`

**Indexes:** `(created_by_id)`; `(project_id)`; `(subject_employee_id)`; `(tenant_id, project_id, resolved_at)`

### `wm_notification_log`

One recipient's copy of a Work Management activity - the project-scoped history shown on the Approvals page. The in-app push itself goes through the WorkNotification outbox message.

Entity `WorkManagement.Notifications.WorkNotificationLog` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `action_type` | `nvarchar(40)` |  |  |  |
| `actor_employee_id` | `uniqueidentifier` |  |  |  |
| `approval_request_id` | `uniqueidentifier` | yes | FK -> wm_approval_requests |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `created_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `deleted_at` | `datetimeoffset` | yes |  |  |
| `is_deleted` | `bit` |  |  |  |
| `kind` | `nvarchar(20)` |  |  | `direct`, `requested`, `approved`, `rejected`, `cancelled`, `stale`, `commented`, `alert`, `reverted` |
| `project_id` | `uniqueidentifier` |  | FK -> projects |  |
| `recipient_employee_id` | `uniqueidentifier` |  | FK -> employees |  |
| `target_id` | `uniqueidentifier` | yes |  |  |
| `target_title` | `nvarchar(500)` |  |  |  |
| `target_type` | `nvarchar(20)` |  |  |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `updated_at` | `datetimeoffset` | yes |  |  |

**Indexes:** `(approval_request_id)`; `(created_by_id)`; `(project_id)`; `(recipient_employee_id)`; `(tenant_id, project_id, recipient_employee_id, created_at)`

### `wm_task_rate_settings`

A Legal Entity's max task rate: the most of their working time a team can realistically turn into task hours (e.g. 0.90). The overtime forecast calls work that needs a higher rate "overload". One row per Legal Entity; without a row the code default applies (TaskRateLimit.Default). Edited from Settings (UI to come).

Entity `WorkManagement.Monitoring.TaskRateSetting` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `created_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `deleted_at` | `datetimeoffset` | yes |  |  |
| `is_deleted` | `bit` |  |  |  |
| `legal_entity_id` | `uniqueidentifier` |  | FK -> legal_entities |  |
| `max_task_rate` | `decimal(5,4)` |  |  |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `updated_at` | `datetimeoffset` | yes |  |  |
| `updated_by_employee_id` | `uniqueidentifier` | yes | FK -> employees |  |

**Unique:** `(tenant_id, legal_entity_id)`

**Indexes:** `(created_by_id)`; `(legal_entity_id)`; `(updated_by_employee_id)`

## Task Management + Worklogs (13 tables)

*Documented earlier but not in the code (definitions kept in [Appendix A](#appendix-a---documented-tables-that-are-not-in-the-code)):* `time_logs`, `task_checklists`, `task_checklist_items`, `task_tags`, `task_approvals`, `task_progress_updates`, `task_time_correction_requests`, `task_watchers`, `task_links`, `custom_fields`, `custom_field_values`.

### `task_statuses`

Configurable task-status definitions. Project rows are templates; each Objective receives an independent copy that its Objective Lead can customize.

Entity `WorkManagement.Tasks.TaskStatus` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `project_id` | `uniqueidentifier` |  | FK -> projects |  |
| `objective_id` | `uniqueidentifier` | yes | FK -> objectives | null is a project template, set is an independent Objective status |
| `name` | `nvarchar(100)` |  |  | User-visible name unique within the template/Objective scope |
| `display_order` | `int` |  |  | Kanban-column order within the template/Objective scope |
| `requires_approval` | `bit` |  |  |  |
| `approver_id` | `uniqueidentifier` | yes |  | required for approval-enabled Objective statuses and null on project templates |
| `marks_task_complete` | `bit` |  |  | explicitly controls task completion behavior |
| `created_at` | `datetimeoffset` |  |  |  |
| `updated_at` | `datetimeoffset` | yes |  |  |
| `category` | `nvarchar(20)` |  |  | default `not_started` |
| `color` | `nvarchar(7)` |  |  | default `#94A3B8` |
| `created_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `deleted_at` | `datetimeoffset` | yes |  |  |
| `is_deleted` | `bit` |  |  |  |
| `visibility` | `nvarchar(20)` |  |  | default `public` |

**Unique:** `(tenant_id, project_id, objective_id, name)`

**Indexes:** `(created_by_id)`; `(objective_id)`; `(project_id)`; `(tenant_id, project_id, objective_id, display_order)`

### `tasks`

Core work item table - tasks/bugs/stories/features with status, priority, dates, and subtask hierarchy; the hub the whole Work pillar revolves around.

Entity `WorkManagement.Tasks.WorkTask` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `project_id` | `uniqueidentifier` |  | FK -> projects |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `parent_task_id` | `uniqueidentifier` | yes | FK -> tasks | subtasks |
| `objective_id` | `uniqueidentifier` |  | FK -> objectives | owning Objective and completed-hours rollup scope |
| `sprint_id` | `uniqueidentifier` | yes | FK -> sprints | denormalized current active membership |
| `short_id` | `nvarchar(50)` |  |  | Tenant-unique immutable human-readable reference |
| `title` | `nvarchar(500)` |  |  |  |
| `description` | `nvarchar(max)` | yes |  | rich text / markdown |
| `status_id` | `uniqueidentifier` |  | FK -> task_statuses | same Objective and Project as task |
| `priority` | `nvarchar(20)` |  |  | low / medium / high / critical |
| `story_points` | `int` | yes |  |  |
| `due_date` | `date` | yes |  |  |
| `estimated_hours` | `decimal(18,2)` | yes |  | contributes to calculated Objective/project allocated hours without blocking overage |
| `completed_hours` | `decimal(18,2)` |  |  | credited work time from this Task's time logs |
| `progress_percent` | `int` |  |  | cumulative Task completion from 0 through 100 |
| `started_at` | `datetimeoffset` | yes |  | set by first task Clock In or completed manual worklog |
| `completed_at` | `datetimeoffset` | yes |  | set when completion behavior succeeds; a pending approval to reopen preserves it until approval clears it |
| `created_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `updated_at` | `datetimeoffset` | yes |  |  |
| `category_id` | `uniqueidentifier` |  | FK -> task_categories |  |
| `creator_position_objective_id` | `uniqueidentifier` | yes | FK -> objectives |  |
| `deleted_at` | `datetimeoffset` | yes |  |  |
| `is_deleted` | `bit` |  |  |  |
| `task_kind` | `nvarchar(40)` |  |  | `standard`, `employee_checklist`, `meeting`; default `standard` |
| `visibility_scope` | `nvarchar(20)` |  |  | default `module` |
| `xmin` | `rowversion` |  |  | Concurrency token (SQL Server `rowversion`; the name is historical) |

**Unique:** `(tenant_id, short_id)`

**Indexes:** `(category_id)`; `(created_by_id)`; `(creator_position_objective_id)`; `(objective_id)`; `(parent_task_id)`; `(project_id)`; `(sprint_id)`; `(status_id)`; `(tenant_id, parent_task_id)`; `(tenant_id, objective_id, status_id)`; `(tenant_id, project_id, category_id)`; `(tenant_id, project_id, visibility_scope)`

### `task_assignments`

Who is assigned to a task, one row per task (unique on `task_id`). HR-availability enrichment is not built.

Entity `WorkManagement.Tasks.TaskAssignment` · RLS: none

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `task_id` | `uniqueidentifier` |  | FK -> tasks |  |
| `user_id` | `uniqueidentifier` |  | FK -> users |  |
| `employee_id` | `uniqueidentifier` |  | FK -> employees | required for tenant employees |
| `assigned_by_id` | `uniqueidentifier` |  | FK -> employees |  |
| `assigned_at` | `datetimeoffset` |  |  |  |

**Unique:** `(task_id)`

**Indexes:** `(assigned_by_id)`; `(employee_id)`; `(user_id)`

### `task_comments`

Task-scoped comments with author editing and audit-preserving soft deletion.

Entity `WorkManagement.Tasks.TaskComment` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `task_id` | `uniqueidentifier` |  | FK -> tasks |  |
| `content` | `nvarchar(max)` |  |  | Non-empty comment body |
| `is_edited` | `bit` |  |  |  |
| `is_deleted` | `bit` |  |  |  |
| `deleted_at` | `datetimeoffset` | yes |  |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `created_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `employee_id` | `uniqueidentifier` |  | FK -> employees |  |
| `parent_comment_id` | `uniqueidentifier` | yes | FK -> task_comments |  |
| `updated_at` | `datetimeoffset` | yes |  |  |

**Indexes:** `(created_by_id)`; `(employee_id)`; `(parent_comment_id)`; `(task_id)`; `(tenant_id, task_id, created_at)`

### `planned_task_blocks`

Day planner (2026-10-26 design, Part B): one task placed in a time slot of an employee's day. It never changes the task's due date, estimate or status.

Entity `WorkManagement.Planner.PlannedTaskBlock` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `created_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `deleted_at` | `datetimeoffset` | yes |  |  |
| `employee_id` | `uniqueidentifier` |  | FK -> employees |  |
| `end_at` | `datetimeoffset` |  |  |  |
| `is_deleted` | `bit` |  |  |  |
| `start_at` | `datetimeoffset` |  |  |  |
| `task_id` | `uniqueidentifier` |  | FK -> tasks |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `updated_at` | `datetimeoffset` | yes |  |  |

**Indexes:** `(created_by_id)`; `(employee_id)`; `(task_id)`; `(tenant_id, employee_id, start_at)`

**Checks:** `end_at > start_at`

### `task_categories`

Task categories of a project. The name is free text; the fixed kind drives colour, icon and grouping. The meeting and checklist kinds belong to system categories.

Entity `WorkManagement.Tasks.TaskCategory` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `created_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `deleted_at` | `datetimeoffset` | yes |  |  |
| `display_order` | `int` |  |  |  |
| `icon` | `nvarchar(64)` | yes |  |  |
| `is_deleted` | `bit` |  |  |  |
| `kind` | `nvarchar(20)` |  |  | `task`, `bug`, `story`, `feature`, `testing`, `meeting`, `checklist`; default `task` |
| `name` | `nvarchar(100)` |  |  |  |
| `project_id` | `uniqueidentifier` |  | FK -> projects |  |
| `system_key` | `nvarchar(32)` | yes |  |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `updated_at` | `datetimeoffset` | yes |  |  |

**Unique:** `(tenant_id, project_id, name)`; `(tenant_id, project_id, system_key)` where `system_key IS NOT NULL`

**Indexes:** `(created_by_id)`; `(project_id)`; `(tenant_id, project_id, display_order)`

### `task_clocking_sessions`

One Clock-in-to-Push work session on a WorkTask. At most one session per task may be open.

Entity `WorkManagement.Tasks.TaskClockingSession` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `clock_in_at` | `datetimeoffset` |  |  |  |
| `clock_out_at` | `datetimeoffset` | yes |  |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `created_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `deleted_at` | `datetimeoffset` | yes |  |  |
| `duration_minutes` | `int` | yes |  |  |
| `employee_id` | `uniqueidentifier` |  | FK -> employees |  |
| `is_deleted` | `bit` |  |  |  |
| `reason` | `nvarchar(max)` | yes |  |  |
| `task_id` | `uniqueidentifier` |  | FK -> tasks |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `updated_at` | `datetimeoffset` | yes |  |  |

**Unique:** `(tenant_id, task_id)` where `clock_out_at IS NULL`

**Indexes:** `(created_by_id)`; `(employee_id)`; `(task_id)`; `(tenant_id, employee_id, clock_in_at)`; `(tenant_id, task_id, clock_in_at)`

### `task_comment_logs`

Audit row for a comment edit or delete: who + when + which action, never the changed content. Comment creation is never logged here — the comment itself is already visible as the creation event.

Entity `WorkManagement.Tasks.TaskCommentLog` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `action` | `nvarchar(20)` |  |  |  |
| `comment_id` | `uniqueidentifier` |  | FK -> task_comments |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `created_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `deleted_at` | `datetimeoffset` | yes |  |  |
| `employee_id` | `uniqueidentifier` |  | FK -> employees |  |
| `is_deleted` | `bit` |  |  |  |
| `occurred_at` | `datetimeoffset` |  |  |  |
| `task_id` | `uniqueidentifier` |  | FK -> tasks |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `updated_at` | `datetimeoffset` | yes |  |  |

**Indexes:** `(comment_id)`; `(created_by_id)`; `(employee_id)`; `(task_id)`; `(tenant_id, task_id, occurred_at)`

### `task_comment_reactions`

One emoji reaction from one employee on one comment. Each employee holds at most one reaction per comment (unique per (CommentId, EmployeeId)); reacting again with a different emoji replaces it.

Entity `WorkManagement.Tasks.TaskCommentReaction` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `comment_id` | `uniqueidentifier` |  | FK -> task_comments |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `created_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `deleted_at` | `datetimeoffset` | yes |  |  |
| `emoji` | `nvarchar(32)` |  |  |  |
| `employee_id` | `uniqueidentifier` |  | FK -> employees |  |
| `is_deleted` | `bit` |  |  |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `updated_at` | `datetimeoffset` | yes |  |  |

**Unique:** `(comment_id, employee_id)`

**Indexes:** `(created_by_id)`; `(employee_id)`; `(tenant_id)`

### `task_drafts`

A user's unsaved "create task" form. Private to its owner; the payload is the frontend's form snapshot and is opaque to the backend.

Entity `WorkManagement.Tasks.TaskDraft` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `created_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `deleted_at` | `datetimeoffset` | yes |  |  |
| `is_deleted` | `bit` |  |  |  |
| `owner_user_id` | `uniqueidentifier` |  | FK -> users |  |
| `payload_json` | `nvarchar(max)` |  |  | JSON |
| `project_id` | `uniqueidentifier` |  | FK -> projects |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `title` | `nvarchar(500)` |  |  |  |
| `updated_at` | `datetimeoffset` | yes |  |  |

**Indexes:** `(created_by_id)`; `(owner_user_id)`; `(project_id)`; `(tenant_id, owner_user_id)`

### `task_edit_logs`

Audit row for every applied change to a WorkTask's editable fields. The employee is the direct editor, or the requester when an edit request is approved.

Entity `WorkManagement.Tasks.TaskEditLog` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `changed_at` | `datetimeoffset` |  |  |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `created_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `deleted_at` | `datetimeoffset` | yes |  |  |
| `edit_request_id` | `uniqueidentifier` | yes | FK -> wm_approval_requests |  |
| `employee_id` | `uniqueidentifier` |  | FK -> employees |  |
| `is_deleted` | `bit` |  |  |  |
| `new_values_json` | `nvarchar(max)` |  |  | JSON |
| `old_values_json` | `nvarchar(max)` |  |  | JSON |
| `reason` | `nvarchar(max)` | yes |  |  |
| `source` | `nvarchar(20)` |  |  |  |
| `task_id` | `uniqueidentifier` |  | FK -> tasks |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `updated_at` | `datetimeoffset` | yes |  |  |

**Indexes:** `(created_by_id)`; `(edit_request_id)`; `(employee_id)`; `(task_id)`; `(tenant_id, task_id, changed_at)`

### `task_percentage_logs`

Audit row for every change to WorkTask.ProgressPercent.

Entity `WorkManagement.Tasks.TaskPercentageLog` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `changed_at` | `datetimeoffset` |  |  |  |
| `clocking_session_id` | `uniqueidentifier` | yes | FK -> task_clocking_sessions |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `created_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `deleted_at` | `datetimeoffset` | yes |  |  |
| `employee_id` | `uniqueidentifier` |  | FK -> employees |  |
| `is_deleted` | `bit` |  |  |  |
| `new_percent` | `int` |  |  |  |
| `previous_percent` | `int` |  |  |  |
| `reason` | `nvarchar(max)` | yes |  |  |
| `source` | `nvarchar(20)` |  |  |  |
| `task_id` | `uniqueidentifier` |  | FK -> tasks |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `updated_at` | `datetimeoffset` | yes |  |  |

**Indexes:** `(clocking_session_id)`; `(created_by_id)`; `(employee_id)`; `(task_id)`; `(tenant_id, task_id, changed_at)`

### `task_status_change_logs`

Audit row for every WorkTask status move.

Entity `WorkManagement.Tasks.TaskStatusChangeLog` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `changed_at` | `datetimeoffset` |  |  |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `created_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `deleted_at` | `datetimeoffset` | yes |  |  |
| `employee_id` | `uniqueidentifier` |  | FK -> employees |  |
| `from_status_id` | `uniqueidentifier` |  | FK -> task_statuses |  |
| `is_deleted` | `bit` |  |  |  |
| `task_id` | `uniqueidentifier` |  | FK -> tasks |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `to_status_id` | `uniqueidentifier` |  | FK -> task_statuses |  |
| `updated_at` | `datetimeoffset` | yes |  |  |

**Indexes:** `(created_by_id)`; `(employee_id)`; `(from_status_id)`; `(task_id)`; `(to_status_id)`; `(tenant_id, task_id, changed_at)`

## Sprint Planning (2 tables)

*Documented earlier but not in the code (definitions kept in [Appendix A](#appendix-a---documented-tables-that-are-not-in-the-code)):* `sprint_backlog_items`, `sprint_daily_snapshots`, `sprint_reports`, `sprint_report_contributors`.

### `sprints`

A time-boxed, project-level bunch of tasks (spec 2026-09-23). Achieved is a status value, not a use of BaseEntity.IsDeleted - an Achieved sprint must stay visible to the owner's "all sprints" Backlog view and to the Objective-achieve gate check (see AchieveObjectiveCommandHandler), both of which would silently break under the standard !IsDeleted repository filter convention.

Entity `WorkManagement.Sprints.Sprint` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `project_id` | `uniqueidentifier` |  | FK -> projects |  |
| `name` | `nvarchar(100)` |  |  |  |
| `start_date` | `date` | yes |  |  |
| `end_date` | `date` | yes |  |  |
| `status` | `nvarchar(20)` |  |  | planning / active / completed |
| `completed_at` | `datetimeoffset` | yes |  | set when completed |
| `created_at` | `datetimeoffset` |  |  |  |
| `updated_at` | `datetimeoffset` | yes |  |  |
| `achieved_at` | `datetimeoffset` | yes |  |  |
| `created_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `creator_position_objective_id` | `uniqueidentifier` | yes | FK -> objectives |  |
| `deleted_at` | `datetimeoffset` | yes |  |  |
| `goal` | `nvarchar(max)` | yes |  |  |
| `is_deleted` | `bit` |  |  |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `xmin` | `rowversion` |  |  | Concurrency token (SQL Server `rowversion`; the name is historical) |

**Indexes:** `(created_by_id)`; `(creator_position_objective_id)`; `(project_id)`; `(tenant_id, project_id, status)`

### `sprint_activity_logs`

Audit row for every sprint action (spec D6). Who/when/what - never updated or deleted.

Entity `WorkManagement.Sprints.SprintActivityLog` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `action` | `nvarchar(30)` |  |  |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `created_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `deleted_at` | `datetimeoffset` | yes |  |  |
| `details_json` | `nvarchar(max)` | yes |  |  |
| `employee_id` | `uniqueidentifier` |  | FK -> employees |  |
| `from_status` | `nvarchar(20)` | yes |  | `draft`, `active`, `complete`, `achieved` |
| `is_deleted` | `bit` |  |  |  |
| `occurred_at` | `datetimeoffset` |  |  |  |
| `sprint_id` | `uniqueidentifier` |  | FK -> sprints |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `to_status` | `nvarchar(20)` | yes |  | `draft`, `active`, `complete`, `achieved` |
| `updated_at` | `datetimeoffset` | yes |  |  |

**Indexes:** `(created_by_id)`; `(employee_id)`; `(sprint_id)`; `(tenant_id, sprint_id, occurred_at)`

## Meetings and Project Events (11 tables)

Project meetings are ordinary `tasks` rows with `task_kind = 'meeting'`; these tables hold the series, the occurrence details, attendance and links. Calendar-only events are in the Calendar section.

### `calendar_event_activity_logs`

Audit row for a milestone's own Activity tab - same shape as Tasks.Entities.TaskEditLog, kept separate because it is keyed on CalendarEventId, not TaskId.

Entity `WorkManagement.CalendarEvents.CalendarEventActivityLog` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `action` | `nvarchar(20)` |  |  |  |
| `calendar_event_id` | `uniqueidentifier` |  | FK -> calendar_events |  |
| `details_json` | `nvarchar(max)` |  |  | JSON |
| `performed_at` | `datetimeoffset` |  |  |  |
| `performed_by_id` | `uniqueidentifier` |  | FK -> employees |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |

**Indexes:** `(calendar_event_id)`; `(performed_by_id)`; `(tenant_id, calendar_event_id, performed_at)`

### `calendar_event_objectives`

Links a project event to a whole Objective (Module).

Entity `WorkManagement.CalendarEvents.CalendarEventObjective` · RLS: none

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `added_at` | `datetimeoffset` |  |  |  |
| `calendar_event_id` | `uniqueidentifier` |  | FK -> calendar_events |  |
| `objective_id` | `uniqueidentifier` |  | FK -> objectives |  |

**Indexes:** `(objective_id)`; `(calendar_event_id, objective_id)`

### `calendar_event_tasks`

Links an Event to a single Task (spec §4). Sits alongside CalendarEventObjective (whole-module, live). No TenantId - child of the tenant-owned calendar_events row.

Entity `WorkManagement.CalendarEvents.CalendarEventTask` · RLS: none

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `added_at` | `datetimeoffset` |  |  |  |
| `calendar_event_id` | `uniqueidentifier` |  | FK -> calendar_events |  |
| `task_id` | `uniqueidentifier` |  | FK -> tasks |  |

**Unique:** `(calendar_event_id, task_id)`

**Indexes:** `(task_id)`

### `calendar_events`

A project's own calendar entry (name, colour, date range, active or archived), shown on the project planner. Entity `WorkManagement.CalendarEvents.CalendarEvent`. The Calendar module's events are in `personal_calendar_events`.

Entity `WorkManagement.CalendarEvents.CalendarEvent` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `archived_at` | `datetimeoffset` | yes |  |  |
| `archived_by_id` | `uniqueidentifier` | yes | FK -> employees |  |
| `color` | `nvarchar(7)` |  |  |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `created_by_id` | `uniqueidentifier` | yes | FK -> employees |  |
| `description` | `nvarchar(max)` | yes |  |  |
| `end_date` | `date` |  |  |  |
| `name` | `nvarchar(255)` |  |  |  |
| `project_id` | `uniqueidentifier` |  | FK -> projects |  |
| `start_date` | `date` |  |  |  |
| `status` | `nvarchar(20)` |  |  | `active`, `archived` |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |

**Indexes:** `(archived_by_id)`; `(created_by_id)`; `(project_id)`; `(tenant_id, project_id, status)`

### `meeting_action_items`

An ordinary task raised from a meeting occurrence; a task links to at most one occurrence (spec 4.1, 5.4).

Entity `WorkManagement.Meetings.MeetingActionItem` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `created_by_employee_id` | `uniqueidentifier` |  | FK -> employees |  |
| `occurrence_task_id` | `uniqueidentifier` |  | FK -> meeting_details |  |
| `task_id` | `uniqueidentifier` |  | FK -> tasks |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |

**Unique:** `(task_id)`

**Indexes:** `(created_by_employee_id)`; `(occurrence_task_id)`; `(tenant_id, occurrence_task_id)`

### `meeting_attendance_sessions`

One provider session (a Teams/Zoom instance) of a meeting link. An occurrence may have several sessions (rejoins, restarts); `OccurrenceTaskId` is null until the session is matched to an occurrence (spec 4.1, 5.8).

Entity `WorkManagement.Meetings.MeetingAttendanceSession` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `calendar_event_meeting_id` | `uniqueidentifier` |  | FK -> calendar_event_meetings |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `occurrence_task_id` | `uniqueidentifier` | yes | FK -> meeting_details |  |
| `provider_session_id` | `nvarchar(255)` |  |  |  |
| `session_end` | `datetimeoffset` | yes |  |  |
| `session_start` | `datetimeoffset` |  |  |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |

**Unique:** `(calendar_event_meeting_id, provider_session_id)`

**Indexes:** `(occurrence_task_id)`; `(tenant_id, occurrence_task_id)`

### `meeting_details`

The meeting half of a materialized occurrence, 1:1 with its `tasks` row (task_kind = 'meeting'). The task holds the title and agenda; this row holds time, location, privacy, cancellation, the link it uses and its attendance progress (spec 4.1, 4.2). (`SeriesId`, `OriginalStart`) is the occurrence's key and never changes (spec 5.6).

Entity `WorkManagement.Meetings.MeetingDetails` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `task_id` | `uniqueidentifier` |  | PK, FK -> tasks |  |
| `attendance_checkpoint` | `int` |  |  |  |
| `attendance_finalized_at` | `datetimeoffset` | yes |  |  |
| `attendance_last_error` | `nvarchar(40)` | yes |  |  |
| `attendance_next_check_at` | `datetimeoffset` | yes |  |  |
| `attendance_status` | `nvarchar(30)` | yes |  | `pending`, `provisional`, `synced`, `attendance_unavailable`, `sync_failed`, `not_applicable` |
| `calendar_event_meeting_id` | `uniqueidentifier` | yes | FK -> calendar_event_meetings |  |
| `cancelled_at` | `datetimeoffset` | yes |  |  |
| `end_at` | `datetimeoffset` |  |  |  |
| `hours_stamped_at` | `datetimeoffset` | yes |  |  |
| `is_all_day` | `bit` |  |  |  |
| `is_detached` | `bit` |  |  |  |
| `is_private` | `bit` |  |  |  |
| `location` | `nvarchar(500)` | yes |  |  |
| `original_start` | `datetimeoffset` |  |  |  |
| `revision` | `int` |  |  |  |
| `series_id` | `uniqueidentifier` |  | FK -> meeting_series |  |
| `start_at` | `datetimeoffset` |  |  |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |

**Indexes:** `(calendar_event_meeting_id)`; `(tenant_id, attendance_next_check_at)` where `attendance_finalized_at IS NULL AND attendance_next_check_at IS NOT NULL`; `(tenant_id, calendar_event_meeting_id)`; `(tenant_id, start_at)`

### `meeting_occurrence_attendees`

One occurrence's change to the series attendee list: an occurrence's attendees are the series attendees minus its `remove` rows plus its `add` rows (spec 4.1, 4.2). An employee row sets `EmployeeId`, a guest row sets `Email`.

Entity `WorkManagement.Meetings.MeetingOccurrenceAttendee` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `attendee_kind` | `nvarchar(20)` |  |  | `employee`, `guest` |
| `change` | `nvarchar(10)` |  |  |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `email` | `nvarchar(255)` | yes |  |  |
| `employee_id` | `uniqueidentifier` | yes | FK -> employees |  |
| `occurrence_task_id` | `uniqueidentifier` |  | FK -> meeting_details |  |
| `response_reason` | `nvarchar(max)` | yes |  |  |
| `response_status` | `nvarchar(30)` | yes |  |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `email_lower` | `nvarchar(255)` | yes |  | Persisted computed column `lower(email)`, created by raw SQL; unique per occurrence for guests |

**Unique:** `(occurrence_task_id, employee_id)` where `attendee_kind = 'employee' AND employee_id IS NOT NULL`

**Indexes:** `(employee_id)`; `(tenant_id, employee_id)`

### `meeting_occurrence_suppressions`

Tombstone for a series slot whose occurrence moved to another series (spec 5.5): the slot is never materialized again. Rows are never deleted.

Entity `WorkManagement.Meetings.MeetingOccurrenceSuppression` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `series_id` | `uniqueidentifier` |  | PK, FK -> meeting_series |  |
| `original_start` | `datetimeoffset` |  | PK |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `created_by_employee_id` | `uniqueidentifier` |  | FK -> employees |  |
| `moved_to_task_id` | `uniqueidentifier` |  | FK -> tasks |  |
| `reason` | `nvarchar(20)` |  |  |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |

**Primary key:** `(series_id, original_start)`

**Indexes:** `(created_by_employee_id)`; `(moved_to_task_id)`; `(tenant_id, moved_to_task_id)`

### `meeting_series`

A meeting's series: the only placement authority for its occurrences (project + module), the template for occurrences that are not materialized yet, and the owner of series attendees and links (spec 4.1, 4.2). A null `RecurrenceRule` is a one-off meeting.

Entity `WorkManagement.Meetings.MeetingSeries` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `approval_request_id` | `uniqueidentifier` | yes | FK -> wm_approval_requests |  |
| `cancelled_at` | `datetimeoffset` | yes |  |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `created_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `creation_path` | `nvarchar(20)` |  |  |  |
| `description` | `nvarchar(max)` | yes |  |  |
| `dt_start` | `datetimeoffset` |  |  |  |
| `duration_minutes` | `int` |  |  |  |
| `is_all_day` | `bit` |  |  |  |
| `is_private` | `bit` |  |  |  |
| `location` | `nvarchar(500)` | yes |  |  |
| `objective_id` | `uniqueidentifier` |  | FK -> objectives |  |
| `organizer_employee_id` | `uniqueidentifier` |  | FK -> employees |  |
| `project_id` | `uniqueidentifier` |  | FK -> projects |  |
| `recurrence_rule` | `nvarchar(500)` | yes |  |  |
| `revision` | `int` |  |  |  |
| `split_at` | `datetimeoffset` | yes |  |  |
| `split_from_series_id` | `uniqueidentifier` | yes | FK -> meeting_series |  |
| `split_reason` | `nvarchar(20)` | yes |  |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `timezone` | `nvarchar(50)` |  |  |  |
| `title` | `nvarchar(500)` |  |  |  |
| `updated_at` | `datetimeoffset` | yes |  |  |

**Unique:** `(approval_request_id)` where `approval_request_id IS NOT NULL`

**Indexes:** `(created_by_id)`; `(objective_id)`; `(organizer_employee_id)`; `(project_id)`; `(split_from_series_id)`; `(tenant_id, organizer_employee_id)`; `(tenant_id, split_from_series_id)`; `(tenant_id, project_id, objective_id)`

### `meeting_series_links`

A series' reference to a provider meeting link. Links are reference-counted, never transferred: a split series inherits a reference to its parent's link, and a link is released only when its last reference is (spec 5.7). At most one reference per series is active (`ReleasedAt` null).

Entity `WorkManagement.Meetings.MeetingSeriesLink` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `attached_at` | `datetimeoffset` |  |  |  |
| `calendar_event_meeting_id` | `uniqueidentifier` |  | FK -> calendar_event_meetings |  |
| `origin` | `nvarchar(30)` |  |  |  |
| `released_at` | `datetimeoffset` | yes |  |  |
| `series_id` | `uniqueidentifier` |  | FK -> meeting_series |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |

**Unique:** `(series_id)` where `released_at IS NULL`; `(series_id, calendar_event_meeting_id)`

**Indexes:** `(calendar_event_meeting_id)`; `(tenant_id, calendar_event_meeting_id)` where `released_at IS NULL`

## Collaboration - Documents & Wiki (0 tables)

*Documented earlier but not in the code (definitions kept in [Appendix A](#appendix-a---documented-tables-that-are-not-in-the-code)):* `documents`, `document_versions`, `document_approvals`, `wiki_pages`, `task_documents`.

## GitHub Repository Integration (0 tables)

**Not built.** The code only has the GitHub OAuth connection (`integration_catalog`, `tenant_integration_credentials`, `user_integration_connections`). The planned tables would provide GitHub OAuth-backed repository connection, signed webhook ingestion, commit/pull-request/GitHub Actions synchronization, and task-to-repository links. Configurable trigger-condition-action automation remains Phase 2 and its `task_automation_rules` table is excluded.

*Documented earlier but not in the code (definitions kept in [Appendix A](#appendix-a---documented-tables-that-are-not-in-the-code)):* `repositories`, `task_repository_links`, `code_activity_events`, `commit_records`, `pull_request_records`, `ci_pipeline_runs`.

---

# Shared Foundation

## Reporting Engine (0 tables)

*Documented earlier but not in the code (definitions kept in [Appendix A](#appendix-a---documented-tables-that-are-not-in-the-code)):* `report_definitions`, `report_executions`, `report_templates`.

## Agent Gateway (6 tables)

*Documented earlier but not in the code (definitions kept in [Appendix A](#appendix-a---documented-tables-that-are-not-in-the-code)):* `registered_agents`, `agent_sessions`, `agent_health_logs`, `agent_policies`, `agent_work_location_evidence`.

### `agent_commands`

Server-to-agent command queue (screenshot/photo capture, monitoring start/stop, policy refresh) with delivery lifecycle and auto-expiry.

Entity `Monitoring.Screenshots.AgentCommand` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `command_type` | `nvarchar(100)` |  |  | `capture_screenshot` |
| `payload_json` | `nvarchar(max)` |  |  | Command-specific parameters; default `{}`; JSON |
| `status` | `nvarchar(50)` |  |  | `pending`, `delivered`, `completed`, `failed`, `expired` |
| `created_at` | `datetimeoffset` |  |  | When command was created |
| `delivered_at` | `datetimeoffset` | yes |  | When agent acknowledged receipt |
| `completed_at` | `datetimeoffset` | yes |  | When agent reported completion |
| `result_json` | `nvarchar(max)` | yes |  | Result data (e.g., screenshot URL, error message); JSON |
| `expires_at` | `datetimeoffset` |  |  | Auto-expire if not delivered (default: 5 min) |
| `agent_device_id` | `uniqueidentifier` |  | FK -> tray_device_registrations |  |
| `requested_by_id` | `uniqueidentifier` |  | FK -> users |  |

**Indexes:** `(requested_by_id)`; `(agent_device_id, status, expires_at)`; `(tenant_id, agent_device_id, created_at)`

### `device_change_requests`

An employee's request to use the tray on a new device, with the reviewer's decision.

Entity `Monitoring.TrayActivation.DeviceChangeRequest` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `current_device_registration_id` | `uniqueidentifier` | yes | FK -> tray_device_registrations |  |
| `employee_id` | `uniqueidentifier` |  | FK -> employees |  |
| `legal_entity_id` | `uniqueidentifier` | yes | FK -> legal_entities |  |
| `new_device_fingerprint` | `nvarchar(128)` |  |  |  |
| `new_device_name` | `nvarchar(256)` |  |  |  |
| `new_device_os` | `nvarchar(64)` |  |  |  |
| `requested_at` | `datetimeoffset` |  |  |  |
| `review_comment` | `nvarchar(max)` | yes |  |  |
| `reviewed_at` | `datetimeoffset` | yes |  |  |
| `reviewed_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `status` | `nvarchar(20)` |  |  | `pending`, `approved`, `rejected` |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |

**Unique:** `(tenant_id, employee_id)` where `status = 'pending'`

**Indexes:** `(current_device_registration_id)`; `(employee_id)`; `(legal_entity_id)`; `(reviewed_by_id)`; `(tenant_id, status)`

### `tray_activation_codes`

One-time codes that activate the tray for a user. Only the hash is stored.

Entity `Monitoring.TrayActivation.TrayActivationCode` · RLS: `TenantOrSystem`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `code_hash` | `nvarchar(128)` |  |  |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `expires_at` | `datetimeoffset` |  |  |  |
| `legal_entity_id` | `uniqueidentifier` | yes | FK -> legal_entities |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `used_at` | `datetimeoffset` | yes |  |  |
| `user_id` | `uniqueidentifier` |  | FK -> users |  |

**Unique:** `(code_hash)`

**Indexes:** `(legal_entity_id)`; `(tenant_id)`; `(user_id, tenant_id, created_at)`

### `tray_device_authorizations`

Pending browser approvals of a tray device (device-code flow). Not tenant-owned: the tenant is known only after approval.

Entity `Monitoring.TrayActivation.TrayDeviceAuthorization` · RLS: none

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `approved_at` | `datetimeoffset` | yes |  |  |
| `approved_legal_entity_id` | `uniqueidentifier` | yes | FK -> legal_entities |  |
| `approved_tenant_id` | `uniqueidentifier` | yes | FK -> tenants |  |
| `approved_user_id` | `uniqueidentifier` | yes | FK -> users |  |
| `client_version` | `nvarchar(50)` |  |  |  |
| `consumed_at` | `datetimeoffset` | yes |  |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `device_code_hash` | `nvarchar(128)` |  |  |  |
| `device_fingerprint_hash` | `nvarchar(128)` |  |  |  |
| `device_name` | `nvarchar(200)` |  |  |  |
| `device_os` | `nvarchar(100)` |  |  |  |
| `expires_at` | `datetimeoffset` |  |  |  |
| `last_polled_at` | `datetimeoffset` | yes |  |  |
| `poll_violation_count` | `int` |  |  |  |
| `status` | `nvarchar(20)` |  |  |  |
| `user_code_hash` | `nvarchar(128)` |  |  |  |

**Unique:** `(device_code_hash)`

**Indexes:** `(approved_legal_entity_id)`; `(approved_tenant_id)`; `(approved_user_id)`; `(device_fingerprint_hash, created_at)`; `(status, expires_at)`; `(user_code_hash, status, expires_at)`

**Checks:** `status NOT IN ('Approved', 'Consumed') OR (approved_tenant_id IS NOT NULL AND approved_user_id IS NOT NULL AND approved_at IS NOT NULL)`; `consumed_at IS NULL OR status = 'Consumed'`

### `tray_device_refresh_tokens`

Refresh tokens of registered tray devices. Only the hash is stored; each refresh rotates the token.

Entity `Monitoring.TrayActivation.TrayDeviceRefreshToken` · RLS: `TenantOrSystem`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `device_registration_id` | `uniqueidentifier` |  | FK -> tray_device_registrations |  |
| `expires_at` | `datetimeoffset` |  |  |  |
| `is_revoked` | `bit` |  |  |  |
| `revoked_at` | `datetimeoffset` | yes |  |  |
| `revoked_reason` | `nvarchar(100)` | yes |  |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `token_hash` | `nvarchar(128)` |  |  |  |
| `user_id` | `uniqueidentifier` |  | FK -> users |  |

**Unique:** `(token_hash)`

**Indexes:** `(tenant_id)`; `(user_id)`; `(device_registration_id, is_revoked)`

### `tray_device_registrations`

Tray devices registered for a user, with activation, last-seen and deactivation times.

Entity `Monitoring.TrayActivation.TrayDeviceRegistration` · RLS: `TenantOrSystem`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `activated_at` | `datetimeoffset` |  |  |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `deactivated_at` | `datetimeoffset` | yes |  |  |
| `device_fingerprint` | `nvarchar(512)` |  |  |  |
| `device_name` | `nvarchar(200)` |  |  |  |
| `device_os` | `nvarchar(100)` |  |  |  |
| `is_active` | `bit` |  |  |  |
| `last_seen_at` | `datetimeoffset` | yes |  |  |
| `legal_entity_id` | `uniqueidentifier` | yes | FK -> legal_entities |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `user_id` | `uniqueidentifier` |  | FK -> users |  |

**Indexes:** `(device_fingerprint)`; `(legal_entity_id)`; `(user_id)`; `(tenant_id, user_id, is_active)`; `(tenant_id, user_id, is_active, last_seen_at)`

## Shared Platform (33 tables)

> Excluded as Phase 2 per `shared-platform.md` (planned names, none in the code): `approval_actions` and the Workflow/Automation Engine tables (`automation_definitions`, `automation_definition_versions`, `automation_templates`, `automation_runs`, `workflow_definitions`, `workflow_instances`, `workflow_step_instances`, `workflow_step_assignments`, `case_conversations`, `workflow_delivery_routes`, `workflow_steps`), plus the Microsoft Teams additions (`external_account_connections`, `microsoft_graph_tokens`, `teams_webhook_subscriptions`, `teams_delta_sync_state`). `refresh_tokens` is canonically defined and counted once under Auth & Security; Shared Platform does not define another variant.

*Documented earlier but not in the code (definitions kept in [Appendix A](#appendix-a---documented-tables-that-are-not-in-the-code)):* `api_keys`, `compliance_exports`, `escalation_rules`, `feature_flags`, `feature_flag_overrides`, `legal_holds`, `notification_channels`, `email_delivery_logs`, `support_ticket_messages`, `support_ticket_internal_notes`, `support_ticket_events`, `payment_methods`, `webhook_event_queue`, `plan_features`, `subscription_plan_price_history`, `tenant_module_entitlements`, `tenant_subscription_events`, `billing_snapshots`, `tenant_provisioning_validation_results`, `rate_limit_rules`, `retention_policies`, `scheduled_tasks`, `signalr_connections`, `sso_providers`, `system_settings`, `tenant_branding`, `user_preferences`, `webhook_endpoints`, `webhook_deliveries`.

### `idempotency_records`

Generic command/request idempotency records for retry-safe backend operations such as tenant provisioning, role template application, configuration template application, payment/webhook intake, and long-running admin/system operations.

Entity `SharedPlatform.IdempotencyRecord` · RLS: none

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `key` | `nvarchar(200)` |  |  |  |
| `scope` | `nvarchar(200)` |  |  |  |
| `requester_id` | `nvarchar(100)` |  |  |  |
| `request_hash` | `nvarchar(64)` |  |  |  |
| `status` | `nvarchar(20)` |  |  | `in_progress`, `completed` |
| `expires_at` | `datetimeoffset` |  |  |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `completed_at` | `datetimeoffset` | yes |  |  |
| `response_body` | `nvarchar(max)` | yes |  |  |
| `response_status_code` | `int` | yes |  |  |

**Unique:** `(key, scope, requester_id)`

**Indexes:** `(expires_at)`

Rules:
- Use idempotency_records for generic command/request idempotency.
- Do not use idempotency_records to duplicate provider-specific idempotency where a canonical table already stores provider event identity.
- external_calendar_event_links handles calendar sync event identity.
- payment/webhook event tables use provider event IDs directly when those tables own the external event lifecycle.

### `global_app_catalog`

Platform-wide application catalog, managed by operators in Developer Platform and keyed by `process_name`.

Entity `DevPlatform.AppCatalog.GlobalApplication` · RLS: none

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `app_name` | `nvarchar(200)` |  |  | e.g., "Google Chrome" |
| `process_name` | `nvarchar(100)` |  |  | e.g., "chrome.exe" - authoritative matching key |
| `category` | `nvarchar(50)` | yes |  | `browser`, `communication`, `development`, `office`, `design`, `productivity`, `other` |
| `publisher` | `nvarchar(200)` | yes |  | e.g., "Google LLC" |
| `is_public` | `bit` |  |  | True = visible to all HR admins in catalog browser |
| `is_productive_default` | `bit` |  |  | Default productivity classification when no tenant override exists |
| `created_by_id` | `uniqueidentifier` | yes | FK -> platform_users |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `updated_at` | `datetimeoffset` | yes |  |  |
| `first_seen_at` | `datetimeoffset` |  |  |  |
| `last_seen_at` | `datetimeoffset` |  |  |  |
| `logo` | `varbinary(max)` | yes |  |  |
| `logo_content_type` | `nvarchar(100)` | yes |  |  |

**Unique:** `(process_name)`

**Indexes:** `(created_by_id)`; `(category, last_seen_at)`

### `legal_document_versions`

Phase 1 canonical source for published and current legal document versions managed by Developer Platform Compliance Center. Published rows are immutable; correcting content requires a new version. This table is database-backed and is not replaced by application configuration.

Entity `DevPlatform.Compliance.LegalDocumentVersion` · RLS: none

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `document_type` | `nvarchar(80)` |  |  | `terms`, `privacy_notice`, `activity_monitoring_notice`, `screenshot_notice`, `biometric_photo_consent`, or `marketing` |
| `version` | `nvarchar(50)` |  |  | Stable version shown to users and stored in `legal_acceptance_records.document_version` |
| `title` | `nvarchar(200)` |  |  | Display title |
| `content_url` | `nvarchar(500)` | yes |  | Null while draft; stored document URL or rendered content reference; required for publication |
| `is_required` | `bit` |  |  | Whether acceptance or acknowledgement is required |
| `block_scope` | `nvarchar(40)` |  |  | `dashboard`, `workpulse_collection`, `verification`, or `none` |
| `status` | `nvarchar(20)` |  |  | `draft`, `published`, or `archived` |
| `published_by_id` | `uniqueidentifier` | yes | FK -> platform_users | set when published |
| `published_at` | `datetimeoffset` | yes |  | set when published |
| `publish_reason` | `nvarchar(max)` | yes |  | Null while draft; required when publishing |
| `created_at` | `datetimeoffset` |  |  |  |
| `updated_at` | `datetimeoffset` |  |  |  |
| `content_hash` | `nvarchar(128)` |  |  |  |
| `content_html` | `nvarchar(max)` |  |  |  |
| `content_json` | `nvarchar(max)` |  |  | JSON |
| `content_text` | `nvarchar(max)` |  |  |  |

**Unique:** `(document_type)` where `status = 'published'`; `(document_type, version)`

**Indexes:** `(content_hash)`; `(published_by_id)`; `(document_type, status, is_required, published_at)`

**Phase 1 legal-type rule:**
- `terms` and `privacy_notice` are platform-required current versions and use `block_scope = dashboard`.
- `activity_monitoring_notice` is required when the affected WorkPulse collection is enabled and uses `block_scope = workpulse_collection`.
- `screenshot_notice` and `biometric_photo_consent` are conditional collection/verification requirements.
- `marketing` is optional and uses `block_scope = none`.

`legal_acceptance_records` stores the tenant user's decision for the exact `(document_type, version)` pair. A missing or non-current required Terms or Privacy acceptance blocks normal tenant session issuance. A newly published platform-access version also invalidates normal platform access for existing sessions at their next authenticated validation; the old session is revoked before a limited pending-legal context is issued.

### `notifications`

In-app notification records (Notifications module owns delivery behavior; Shared Platform owns the physical table).

Entity `SharedPlatform.Notifications.Notification` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `recipient_user_id` | `uniqueidentifier` |  | FK -> users |  |
| `title` | `nvarchar(255)` |  |  |  |
| `related_entity_type` | `nvarchar(40)` | yes |  | polymorphic resource type |
| `related_entity_id` | `uniqueidentifier` | yes |  | polymorphic resource id |
| `is_read` | `bit` |  |  |  |
| `read_at` | `datetimeoffset` | yes |  |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `body` | `nvarchar(max)` |  |  |  |
| `template_code` | `nvarchar(100)` |  |  |  |

**Indexes:** `(recipient_user_id)`; `(tenant_id, recipient_user_id, is_read, created_at)`

### `notification_templates`

Localized, versioned message templates per channel, rendered when notifications and emails are sent.

Entity `SharedPlatform.Notifications.NotificationTemplate` · RLS: none

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `locale` | `nvarchar(10)` |  |  | e.g., `en`, `si`, `ta` |
| `created_at` | `datetimeoffset` |  |  |  |
| `updated_at` | `datetimeoffset` | yes |  |  |
| `active_version_id` | `uniqueidentifier` | yes |  |  |
| `code` | `nvarchar(100)` |  |  |  |
| `event_key` | `nvarchar(100)` |  |  |  |
| `in_app_body_template` | `nvarchar(max)` |  |  |  |
| `in_app_enabled` | `bit` |  |  |  |
| `in_app_title_template` | `nvarchar(255)` |  |  |  |
| `mail_body_template` | `nvarchar(max)` | yes |  |  |
| `mail_enabled` | `bit` |  |  |  |
| `mail_subject_template` | `nvarchar(max)` | yes |  |  |
| `name` | `nvarchar(150)` |  |  |  |

**Unique:** `(code)`

**Indexes:** `(event_key, locale)`

### `support_tickets`

Tenant support tickets created by tenant users and worked by Developer Platform support agents.

Entity `DevPlatform.Support.SupportTicket` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `subject` | `nvarchar(200)` |  |  |  |
| `description` | `nvarchar(max)` |  |  |  |
| `category` | `nvarchar(80)` | yes |  |  |
| `priority` | `nvarchar(20)` |  |  |  |
| `status` | `nvarchar(20)` |  |  | `open`, `in_progress`, `resolved`, `closed` |
| `created_by_user_id` | `uniqueidentifier` | yes | FK -> users |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `updated_at` | `datetimeoffset` | yes |  |  |
| `resolved_at` | `datetimeoffset` | yes |  |  |
| `assigned_to_platform_user_id` | `uniqueidentifier` | yes | FK -> platform_users |  |
| `awaiting_support` | `bit` |  |  |  |
| `created_by_name` | `nvarchar(200)` |  |  |  |
| `created_by_platform_user_id` | `uniqueidentifier` | yes | FK -> platform_users |  |

**Indexes:** `(awaiting_support)` where `[awaiting_support] = 1`; `(created_by_platform_user_id)`; `(created_by_user_id)`; `(assigned_to_platform_user_id, status)`; `(status, priority, created_at)`; `(tenant_id, status, created_at)`

**Checks:** `(created_by_platform_user_id IS NULL AND created_by_user_id IS NOT NULL) OR (created_by_platform_user_id IS NOT NULL AND created_by_user_id IS NULL)`

### `payment_gateway_configs`

Gateway metadata for the providers in the `payment_gateway` family (Stripe, Paddle, PayHere; secrets live in `payment_gateway_credentials`).

Entity `SharedPlatform.PaymentGateway.PaymentGatewayConfig` · RLS: none

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `gateway_key` | `nvarchar(80)` |  |  | operator-set readable slug, e.g. `'paddle-global-prod'` |
| `provider` | `nvarchar(50)` |  | FK -> platform_providers | active `payment_gateway` family only |
| `environment` | `nvarchar(20)` |  |  | `sandbox`, `production` |
| `display_name` | `nvarchar(100)` |  |  | Friendly operator label |
| `logo_url` | `nvarchar(500)` | yes |  | gateway logo |
| `public_key` | `nvarchar(255)` | yes |  | public identifier/key where applicable |
| `merchant_id` | `nvarchar(100)` | yes |  | Paddle seller ID or PayHere merchant ID |
| `webhook_url` | `nvarchar(500)` | yes |  | Gateway callback/notify URL |
| `is_active` | `bit` |  |  | Whether this config can be used for payment collection |
| `created_by_id` | `uniqueidentifier` | yes | FK -> platform_users |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `updated_at` | `datetimeoffset` |  |  |  |

**Unique:** `(gateway_key)`

**Indexes:** `(created_by_id)`; `(provider)`

### `payment_gateway_credentials`

Encrypted payment credentials; new secret = new row, old rows deactivated.

Entity `SharedPlatform.PaymentGateway.PaymentGatewayCredential` · RLS: none

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `payment_gateway_config_id` | `uniqueidentifier` |  | FK -> payment_gateway_configs |  |
| `secret_encrypted` | `varbinary(max)` |  |  | Encrypted Stripe secret key, Paddle API key, or PayHere merchant secret |
| `webhook_secret_encrypted` | `varbinary(max)` | yes |  | Encrypted webhook/notify secret when separate |
| `encryption_key_version` | `nvarchar(50)` |  |  | Key version used by `IEncryptionService` |
| `credential_version` | `int` |  |  | Monotonic version per gateway config |
| `is_active` | `bit` |  |  | Only the active row may be used for provider calls |
| `rotated_by_id` | `uniqueidentifier` |  |  |  |
| `rotated_at` | `datetimeoffset` |  |  | When this credential version was added |
| `deactivated_by_id` | `uniqueidentifier` | yes |  |  |
| `deactivated_at` | `datetimeoffset` | yes |  |  |

**Indexes:** `(payment_gateway_config_id, is_active)`

### `payment_gateway_country_routes`

Country-to-gateway routing for subscription and invoice collection.

Entity `SharedPlatform.PaymentGateway.PaymentGatewayCountryRoute` · RLS: none

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `country_code` | `nvarchar(2)` |  |  | ISO 3166-1 alpha-2 |
| `country_name_snapshot` | `nvarchar(120)` | yes |  | Display snapshot for audit/readability |
| `gateway_config_id` | `uniqueidentifier` |  | FK -> payment_gateway_configs |  |
| `environment` | `nvarchar(20)` |  |  | `sandbox`, `production` |
| `is_active` | `bit` |  |  | Whether this route can be used |
| `created_by_id` | `uniqueidentifier` | yes | FK -> platform_users |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `updated_at` | `datetimeoffset` |  |  |  |

**Indexes:** `(created_by_id)`; `(gateway_config_id)`; `(country_code, environment, is_active)`

### `subscription_plans`

Reusable plan catalog - module bundles, feature limits, and employee-count pricing tiers that tenant subscriptions are built from.

Entity `SharedPlatform.SubscriptionPlan` · RLS: none

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `name` | `nvarchar(100)` |  |  |  |
| `code` | `nvarchar(20)` |  |  | `starter`, `professional`, `enterprise` |
| `tier` | `nvarchar(20)` |  |  | Ordering tier |
| `pricing_unit` | `nvarchar(30)` |  |  | `per_employee`, `per_device`, `flat`, `custom` |
| `calculated_monthly_price` | `decimal(10,2)` |  |  | Sum of selected module bracket monthly prices |
| `calculated_annual_price` | `decimal(10,2)` |  |  | Sum of selected module bracket annual prices |
| `override_monthly_price` | `decimal(10,2)` | yes |  | operator-adjusted monthly price |
| `override_annual_price` | `decimal(10,2)` | yes |  | operator-adjusted annual price |
| `ai_token_limit_per_month` | `int` | yes |  | required positive cap when the plan includes AI entitlement |
| `currency` | `nvarchar(3)` |  |  |  |
| `is_active` | `bit` |  |  |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `updated_at` | `datetimeoffset` | yes |  |  |
| `company_size_range` | `nvarchar(30)` |  |  |  |
| `feature_limits_json` | `nvarchar(max)` | yes |  | JSON |
| `included_modules_json` | `nvarchar(max)` | yes |  | JSON |
| `trial_period_days` | `int` |  |  |  |
| `unpaid_grace_period_days` | `int` |  |  |  |

**Unique:** `(code)`

### `module_catalog`

Global catalog for ONEVO modules.

Entity `SharedPlatform.ModuleCatalogItem` · RLS: none

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `module_key` | `nvarchar(100)` |  | PK | e.g., `core_hr`, `leave`, `work_management` |
| `name` | `nvarchar(150)` |  |  | Display name |
| `pillar` | `nvarchar(50)` |  |  | Product grouping only |
| `phase` | `nvarchar(30)` |  |  | `phase_1`, `phase_2`, `future`, or product-defined release phase |
| `pricing_reference` | `nvarchar(max)` |  |  | Company-size pricing reference only; JSON |
| `storage_reference` | `nvarchar(max)` |  |  | Company-size storage reference only; JSON |
| `ai_token_reference` | `nvarchar(max)` |  |  | Company-size AI token reference only; JSON |
| `pricing_unit` | `nvarchar(30)` |  |  | `per_employee`, `per_user`, `flat`, `custom` |
| `is_ai_enabled` | `bit` |  |  | True when AI token references are relevant |
| `is_storage_consuming` | `bit` |  |  | True when storage references are relevant |
| `is_active` | `bit` |  |  | Whether the module can be selected for new plans |
| `created_at` | `datetimeoffset` |  |  |  |
| `updated_at` | `datetimeoffset` | yes |  |  |

### `module_features`

Commercial feature registry inside a module.

Entity `SharedPlatform.ModuleFeature` · RLS: none

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `feature_key` | `nvarchar(120)` |  | PK | format `{module_key}.{feature_name}` |
| `module_key` | `nvarchar(100)` |  | FK -> module_catalog |  |
| `name` | `nvarchar(150)` |  |  | Display name |
| `description` | `nvarchar(max)` | yes |  |  |
| `is_default_included` | `bit` |  |  | Selected by default when the module is added to a plan |
| `is_active` | `bit` |  |  | Whether this feature can be selected for new plans/contracts |
| `created_at` | `datetimeoffset` |  |  |  |
| `updated_at` | `datetimeoffset` | yes |  |  |

**Indexes:** `(module_key)`

### `integration_catalog`

Operator-managed catalog of connectable software integrations shown in the tenant app. Stores metadata only; it must not store provider secrets, tenant tokens, or employee tokens. Resend, Cloudflare, Stripe, Paddle, PayHere, and biometric terminals are not Integration Catalog entries.

Entity `DevPlatform.SystemConfig.IntegrationCatalog.IntegrationCatalogEntry` · RLS: none

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `integration_key` | `nvarchar(50)` |  | PK | operator-set slug, e.g. `github`, `zoom`, `google_calendar` |
| `display_name` | `nvarchar(100)` |  |  |  |
| `description` | `nvarchar(max)` | yes |  |  |
| `connection_scope` | `nvarchar(20)` |  |  | `tenant`, `user`, or `both`; describes supported connection layers, not token storage by itself |
| `logo_url` | `nvarchar(500)` | yes |  |  |
| `is_active` | `bit` |  |  |  |
| `created_by_id` | `uniqueidentifier` |  | FK -> platform_users |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `crownus_app_provider` | `nvarchar(50)` |  | FK -> platform_oauth_apps |  |

**Indexes:** `(created_by_id)`; `(crownus_app_provider)`

### `module_integration_links`

Links integration catalog entries to ONEVO product modules. Controls which integrations become visible/connectable when a tenant has the related module entitlement. This table stores visibility linkage only; it does not store credentials or tokens.

Entity `DevPlatform.SystemConfig.IntegrationCatalog.ModuleIntegrationLink` · RLS: none

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `module_key` | `nvarchar(100)` |  | PK, FK -> module_catalog |  |
| `integration_key` | `nvarchar(50)` |  | PK, FK -> integration_catalog |  |
| `linked_by_id` | `uniqueidentifier` |  | FK -> platform_users |  |
| `linked_at` | `datetimeoffset` |  |  |  |

**Primary key:** `(module_key, integration_key)`

**Indexes:** `(integration_key)`; `(linked_by_id)`

### `tenant_integration_credentials`

Per-tenant approval, configuration, connection state, and tokens only for true tenant-owned integrations. For a provider with both layers, such as GitHub, this row may represent tenant enable/disable/configuration state, but a user's personal OAuth token must not be stored here. User-level Google/Outlook Calendar tokens stay in `external_calendar_connections`; other user-owned OAuth tokens stay in `user_integration_connections`.

Entity `SharedPlatform.TenantIntegrations.TenantIntegrationCredential` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `integration_key` | `nvarchar(50)` |  | FK -> integration_catalog |  |
| `access_token_encrypted` | `nvarchar(max)` | yes |  | AES-256 encrypted |
| `refresh_token_encrypted` | `nvarchar(max)` | yes |  | AES-256 encrypted |
| `token_expires_at` | `datetimeoffset` | yes |  |  |
| `external_account_id` | `nvarchar(200)` | yes |  | GitHub org ID, Microsoft tenant ID, Google workspace ID, etc. |
| `external_account_name` | `nvarchar(200)` | yes |  | human-readable connected account name |
| `status` | `nvarchar(20)` |  |  | `connected`, `error`, `expired`, `disconnected`, `disabled` |
| `last_sync_at` | `datetimeoffset` | yes |  |  |
| `error_message` | `nvarchar(max)` | yes |  | last provider error |
| `connected_at` | `datetimeoffset` |  |  |  |
| `connected_by_user_id` | `uniqueidentifier` |  | FK -> users |  |
| `disconnected_at` | `datetimeoffset` | yes |  |  |

**Unique:** `(tenant_id, integration_key)`

**Indexes:** `(connected_by_user_id)`; `(integration_key)`; `(tenant_id, status)`

For GitHub, tenant approval uses this row with null token fields. Personal GitHub tokens are never stored here. Own-user OAuth is permitted only while the row is `connected`; `disabled`, `disconnected`, missing, `error`, and `expired` rows deny new start, callback, and refresh operations.

### `user_integration_connections`

Per-user OAuth connection state and provider identity metadata for generic user-owned integrations such as GitHub, Zoom, and Microsoft Teams user identity. This table is separate from tenant approval/configuration in `tenant_integration_credentials` and from calendar-specific OAuth and sync state in `external_calendar_connections`.

Entity `SharedPlatform.TenantIntegrations.UserIntegrationConnection` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `user_id` | `uniqueidentifier` |  | FK -> users |  |
| `integration_key` | `nvarchar(50)` |  | FK -> integration_catalog |  |
| `provider_user_id` | `nvarchar(200)` | yes |  |  |
| `provider_username` | `nvarchar(200)` | yes |  |  |
| `provider_email` | `nvarchar(320)` | yes |  |  |
| `access_token_encrypted` | `nvarchar(max)` | yes |  | encrypted server-side |
| `refresh_token_encrypted` | `nvarchar(max)` | yes |  | encrypted server-side |
| `token_expires_at` | `datetimeoffset` | yes |  |  |
| `status` | `nvarchar(20)` |  |  | `connected`, `error`, `expired`, `disconnected` |
| `last_used_at` | `datetimeoffset` | yes |  |  |
| `last_sync_at` | `datetimeoffset` | yes |  |  |
| `error_message` | `nvarchar(max)` | yes |  |  |
| `connected_at` | `datetimeoffset` |  |  |  |
| `disconnected_at` | `datetimeoffset` | yes |  |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `updated_at` | `datetimeoffset` | yes |  |  |

**Unique:** `(tenant_id, user_id, integration_key)` where `disconnected_at IS NULL`

**Indexes:** `(integration_key)`; `(status)`; `(user_id)`; `(tenant_id, integration_key)`; `(tenant_id, user_id)`

### `module_permission_ownership`

Exclusive ownership map between product modules and seeded tenant-facing permission codes.

Entity `SharedPlatform.ModulePermissionOwnership` · RLS: none

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `module_key` | `nvarchar(100)` |  | PK, FK -> module_catalog |  |
| `permission_code` | `nvarchar(120)` |  | PK | A code from `permissions` |
| `is_default_permission` | `bit` |  |  | Included in future tenant Owner role materialization |
| `created_at` | `datetimeoffset` |  |  |  |
| `updated_at` | `datetimeoffset` | yes |  |  |

**Primary key:** `(module_key, permission_code)`

**Unique:** `(permission_code)`

### `module_catalog_price_history`

Audit trail of module catalog pricing/storage/AI reference changes, with required business reason. **Not in use:** no code reads or writes it.

Entity `SharedPlatform.ModuleCatalogPriceHistory` · RLS: none

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `module_key` | `nvarchar(100)` |  | FK -> module_catalog |  |
| `old_pricing_reference` | `nvarchar(max)` | yes |  | previous company-size pricing references; JSON |
| `new_pricing_reference` | `nvarchar(max)` | yes |  | new company-size pricing references; JSON |
| `old_storage_reference` | `nvarchar(max)` | yes |  | previous storage references; JSON |
| `new_storage_reference` | `nvarchar(max)` | yes |  | new storage references; JSON |
| `old_ai_token_reference` | `nvarchar(max)` | yes |  | previous AI token references; JSON |
| `new_ai_token_reference` | `nvarchar(max)` | yes |  | new AI token references; JSON |
| `old_pricing_unit` | `nvarchar(30)` | yes |  |  |
| `new_pricing_unit` | `nvarchar(30)` | yes |  | `per_employee`, `per_device`, `flat`, `custom` |
| `changed_by_id` | `uniqueidentifier` |  |  |  |
| `reason` | `nvarchar(max)` |  |  | Required business reason |
| `changed_at` | `datetimeoffset` |  |  |  |

**Indexes:** `(module_key)`

### `tenant_subscriptions`

A tenant's actual subscription contract - selected plan, billing cycle, module/resource add-ons, calculated vs override prices, and resolved storage/AI limits.

Entity `SharedPlatform.TenantSubscription` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `plan_id` | `uniqueidentifier` |  | FK -> subscription_plans | final selected plan |
| `billing_cycle` | `nvarchar(20)` |  |  | `monthly` or `annual` |
| `status` | `nvarchar(20)` |  |  | `pending_payment`, `active`, `past_due`, `cancelled` |
| `current_period_start` | `date` |  |  |  |
| `current_period_end` | `date` |  |  |  |
| `billing_currency` | `nvarchar(3)` |  |  |  |
| `calculated_monthly_price` | `decimal(10,2)` |  |  | Snapshot of calculated monthly amount |
| `calculated_annual_price` | `decimal(10,2)` |  |  | Snapshot of calculated annual amount |
| `ai_token_limit_per_month` | `int` | yes |  | Resolved shared AI token allowance |
| `created_at` | `datetimeoffset` |  |  |  |
| `updated_at` | `datetimeoffset` | yes |  |  |
| `access_ends_at` | `datetimeoffset` | yes |  |  |
| `commercial_model` | `nvarchar(30)` |  |  |  |
| `company_size_range` | `nvarchar(30)` |  |  |  |
| `contract_end_date` | `date` | yes |  |  |
| `contract_start_date` | `date` |  |  |  |
| `created_by_id` | `uniqueidentifier` | yes | FK -> platform_users |  |
| `custom_contract_value` | `decimal(14,2)` | yes |  |  |
| `discount_percent` | `decimal(5,2)` | yes |  |  |
| `full_license_amount` | `decimal(14,2)` | yes |  |  |
| `gateway_customer_ref` | `nvarchar(200)` | yes |  |  |
| `gateway_provider` | `nvarchar(50)` | yes |  |  |
| `gateway_subscription_ref` | `nvarchar(200)` | yes |  |  |
| `included_seats` | `int` | yes |  |  |
| `license_paid_at` | `date` | yes |  |  |
| `license_payment_mode` | `nvarchar(30)` | yes |  |  |
| `license_reference` | `nvarchar(100)` | yes |  |  |
| `maintenance_amount` | `decimal(14,2)` | yes |  |  |
| `maintenance_billing_cycle` | `nvarchar(20)` | yes |  |  |
| `maintenance_collection_mode` | `nvarchar(30)` | yes |  |  |
| `maintenance_rate` | `decimal(5,2)` | yes |  |  |
| `maintenance_renewal_date` | `date` | yes |  |  |
| `maintenance_start_date` | `date` | yes |  |  |
| `maintenance_status` | `nvarchar(20)` | yes |  |  |
| `overage_allowed` | `bit` | yes |  |  |
| `override_annual_price` | `decimal(10,2)` | yes |  |  |
| `override_monthly_price` | `decimal(10,2)` | yes |  |  |
| `payment_provider_ref` | `nvarchar(200)` | yes |  |  |
| `selected_modules` | `nvarchar(max)` |  |  | JSON |
| `subscription_collection_mode` | `nvarchar(30)` | yes |  |  |
| `trial_end_date` | `datetimeoffset` | yes |  |  |
| `trial_start_date` | `datetimeoffset` | yes |  |  |
| `unpaid_grace_period_days` | `int` |  |  |  |

**Indexes:** `(created_by_id)`; `(plan_id)`; `(tenant_id)`

### `tenant_status_histories`

Admin/platform lifecycle audit trail for tenant status transitions (`Provisioning`, `Trial`, `Active`, `Suspended`, `Cancelled`). The status is stored as text. Written by the admin status-change endpoint (suspend/unsuspend/activate/cancel) and by provisioning confirmation (out of `Provisioning`). This is the audit source for who changed a tenant's status, from what to what, and why.

Entity `InfrastructureModule.TenantStatusHistory` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `from_status` | `nvarchar(20)` |  |  | Required; status before the change |
| `to_status` | `nvarchar(20)` |  |  | Required; status after the change |
| `reason` | `nvarchar(500)` | yes |  | required by validation for `suspend`, optional otherwise |
| `changed_by_id` | `uniqueidentifier` | yes | FK -> platform_users | the platform admin who made the change. Every Phase 1 writer is an authenticated platform admin action - null is reserved for a future automated/system-initiated transition, none of which exist yet |
| `changed_at` | `datetimeoffset` |  |  | Required |

**Indexes:** `(changed_at)`; `(changed_by_id)`; `(tenant_id)`

**Read API:** not built in Phase 1. Likely future endpoint: `GET /admin/v1/tenants/{id}/status-history`, gated by `TenantsRead` or `TenantsManage` (decision deferred).

### `billing_audit_logs`

Immutable append-only audit trail for billing mutations. No UPDATE or DELETE is permitted on this table.

Entity `SharedPlatform.BillingAuditLog` · RLS: `PlatformShared`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `tenant_id` | `uniqueidentifier` | yes | FK -> tenants |  |
| `action` | `nvarchar(80)` |  |  | e.g. `invoice.marked_paid`, `subscription.overridden`, `tenant.auto_suspended_dunning` |
| `created_at` | `datetimeoffset` |  |  |  |
| `actor_admin_user_id` | `uniqueidentifier` | yes | FK -> platform_users |  |
| `invoice_id` | `uniqueidentifier` | yes | FK -> subscription_invoices |  |
| `message` | `nvarchar(1000)` |  |  |  |
| `metadata_json` | `nvarchar(max)` | yes |  | JSON |

**Indexes:** `(actor_admin_user_id)`; `(invoice_id, created_at)`; `(tenant_id, created_at)`

### `subscription_invoices`

Billing invoices raised against a tenant subscription, linked to the gateway used for collection.

Entity `SharedPlatform.SubscriptionInvoice` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `invoice_number` | `nvarchar(50)` |  |  |  |
| `currency` | `nvarchar(3)` |  |  |  |
| `status` | `nvarchar(20)` |  |  | `draft`, `open`, `paid`, `void` |
| `external_invoice_id` | `nvarchar(100)` | yes |  | Gateway invoice ID from Stripe, Paddle, or PayHere |
| `issued_at` | `datetimeoffset` | yes |  |  |
| `paid_at` | `datetimeoffset` | yes |  |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `discount_amount` | `decimal(12,2)` |  |  |  |
| `due_at` | `datetimeoffset` | yes |  |  |
| `gateway_provider` | `nvarchar(50)` | yes |  |  |
| `period_end` | `date` | yes |  |  |
| `period_start` | `date` | yes |  |  |
| `subtotal_amount` | `decimal(12,2)` |  |  |  |
| `tax_amount` | `decimal(12,2)` |  |  |  |
| `tenant_subscription_id` | `uniqueidentifier` | yes | FK -> tenant_subscriptions |  |
| `total_amount` | `decimal(12,2)` |  |  |  |
| `updated_at` | `datetimeoffset` | yes |  |  |
| `voided_at` | `datetimeoffset` | yes |  |  |

**Unique:** `(external_invoice_id)` where `external_invoice_id IS NOT NULL`; `(invoice_number)`

**Indexes:** `(tenant_subscription_id)`; `(tenant_id, due_at)`; `(tenant_id, status)`

### `tenant_provisioning_states`

Draft-safe provisioning wizard state. **Not in use:** no code reads or writes it.

Entity `SharedPlatform.TenantProvisioningState` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `tenant_id` | `uniqueidentifier` |  | PK, FK -> tenants |  |
| `current_step` | `nvarchar(50)` |  |  | `tenant_profile`, `subscription`, `modules`, `roles`, `settings`, `owner_invite`, `review` |
| `tenant_details_completed_at` | `datetimeoffset` | yes |  |  |
| `subscription_completed_at` | `datetimeoffset` | yes |  |  |
| `modules_completed_at` | `datetimeoffset` | yes |  |  |
| `roles_completed_at` | `datetimeoffset` | yes |  |  |
| `settings_completed_at` | `datetimeoffset` | yes |  |  |
| `owner_invite_completed_at` | `datetimeoffset` | yes |  |  |
| `activation_ready` | `bit` |  |  | Cached readiness after latest validation |
| `activated_at` | `datetimeoffset` | yes |  |  |
| `last_updated_by_id` | `uniqueidentifier` | yes |  |  |
| `updated_at` | `datetimeoffset` |  |  |  |

### `configuration_templates`

Reusable provisioning and configuration templates managed in Developer Platform -> Configuration Template Manager. Templates may be selected or recommended from the tenant's company-size range, industry profile, country/legal context, entitled modules, and requested template type. This is the only canonical reusable provisioning-template definition model; it is not a billing or charge model.

Entity `DevPlatform.ConfigurationTemplates.ConfigurationTemplate` · RLS: none

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `template_key` | `nvarchar(100)` |  |  | Unique machine-readable key, e.g. `uk-standard-time_off`, `engineering-positions` |
| `template_type` | `nvarchar(50)` |  |  | `configuration`, `position_template`, `time_off_policy`, `onboarding`, `app_allowlist`, `monitoring_policy`, `data_import_mapping` |
| `name` | `nvarchar(150)` |  |  | Display name |
| `description` | `nvarchar(500)` | yes |  | shown in the template picker |
| `version` | `int` |  |  | Incremented on every edit |
| `module_keys_json` | `nvarchar(max)` |  |  | Module keys that must be entitled on the tenant before apply is allowed; JSON |
| `industry_profile_tag` | `nvarchar(50)` | yes |  | links monitoring policy templates to an industry |
| `payload_json` | `nvarchar(max)` |  |  | Type-specific template content; JSON |
| `is_system` | `bit` |  |  | `true` = ONEVO-managed default; cannot be edited, only cloned |
| `is_active` | `bit` |  |  | Inactive templates cannot be applied |
| `created_by_id` | `uniqueidentifier` |  | FK -> platform_users |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `updated_at` | `datetimeoffset` | yes |  |  |

**Unique:** `(template_key)`

**Indexes:** `(created_by_id)`; `(template_type)`

**Position template meaning:** `position_template` stores reusable position and organization-structure configuration payloads. It is not a billing type and does not represent tenant selection state.

### `tenant_configuration_template_applications`

Immutable audit record of every template application to a tenant; one row is written for every apply action. The row snapshots the applied version and payload, retains warnings, and never represents a billing charge.

Entity `DevPlatform.ConfigurationTemplates.TenantConfigurationTemplateApplication` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `configuration_template_id` | `uniqueidentifier` |  | FK -> configuration_templates |  |
| `template_type` | `nvarchar(50)` |  |  | Snapshot of the template type at apply time |
| `applied_version` | `int` |  |  | Template version that was applied |
| `applied_payload_json` | `nvarchar(max)` |  |  | Snapshot of the payload that was applied - immutable after creation; JSON |
| `custom_payload_json` | `nvarchar(max)` | yes |  | snapshot of tenant-specific overrides supplied with this apply action; immutable after creation; JSON |
| `warnings_json` | `nvarchar(max)` | yes |  | apply-time warnings retained for audit; JSON |
| `status` | `nvarchar(20)` |  |  | Apply-time result; `applied` for a successful application and immutable after creation |
| `applied_by_id` | `uniqueidentifier` |  | FK -> platform_users |  |
| `applied_at` | `datetimeoffset` |  |  |  |

**Indexes:** `(applied_by_id)`; `(configuration_template_id)`; `(tenant_id, applied_at)`

**Rule:** Application history is append-only. Editing tenant configuration does not update an application row, and reapplying a template creates a new row while preserving every prior row unchanged.

### `job_leases`

A platform-wide lease that lets one app instance run a singleton background job at a time (meetings-as-tasks Phase 2 spec 4.1). Not tenant-owned: no tenant filter, no RLS.

Entity `SharedPlatform.Jobs.JobLease` · RLS: none

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `job_name` | `nvarchar(100)` |  | PK |  |
| `heartbeat_at` | `datetimeoffset` |  |  |  |
| `lease_until` | `datetimeoffset` |  |  |  |
| `owner_instance_id` | `nvarchar(100)` |  |  |  |

### `notification_deliveries`

One channel's delivery of one event to one recipient. Unique per (tenant, event, recipient, channel), so a retried or duplicated event never produces a second internal send. The rendered content is captured at enqueue time: later template edits never change a queued message.

Entity `SharedPlatform.Notifications.NotificationDelivery` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `action_key` | `nvarchar(50)` |  |  |  |
| `attempt_count` | `int` |  |  |  |
| `body` | `nvarchar(max)` |  |  |  |
| `channel` | `int` |  |  |  |
| `completed_at` | `datetimeoffset` | yes |  |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `email_html` | `nvarchar(max)` | yes |  |  |
| `email_subject` | `nvarchar(255)` | yes |  |  |
| `email_text` | `nvarchar(max)` | yes |  |  |
| `event_id` | `uniqueidentifier` |  |  |  |
| `event_key` | `nvarchar(100)` |  |  |  |
| `expires_at` | `datetimeoffset` | yes |  |  |
| `notification_id` | `uniqueidentifier` | yes | FK -> notifications |  |
| `recipient_user_id` | `uniqueidentifier` |  | FK -> users |  |
| `related_entity_id` | `uniqueidentifier` | yes |  |  |
| `related_entity_type` | `nvarchar(40)` | yes |  |  |
| `status` | `nvarchar(30)` |  |  | `pending`, `provider_accepted`, `available_in_inbox`, `forwarded_to_tray`, `client_accepted`, `skipped`, `expired`, `failed` |
| `status_reason` | `nvarchar(500)` | yes |  |  |
| `template_version_id` | `uniqueidentifier` | yes | FK -> notification_template_versions |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `title` | `nvarchar(255)` |  |  |  |
| `updated_at` | `datetimeoffset` | yes |  |  |

**Unique:** `(tenant_id, event_id, recipient_user_id, channel)`

**Indexes:** `(notification_id)`; `(recipient_user_id)`; `(template_version_id)`; `(tenant_id, channel, recipient_user_id, status)`

### `notification_template_versions`

One version of a global template. Drafts are edited under an optimistic `Revision`; published versions never change, and restoring an old version copies it into a new draft.

Entity `SharedPlatform.Notifications.NotificationTemplateVersion` · RLS: none

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `action_key` | `nvarchar(50)` |  |  |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `created_by_user_id` | `uniqueidentifier` | yes | FK -> platform_users |  |
| `email_css` | `nvarchar(max)` | yes |  |  |
| `email_html` | `nvarchar(max)` | yes |  |  |
| `email_subject` | `nvarchar(255)` | yes |  |  |
| `email_text` | `nvarchar(max)` | yes |  |  |
| `in_app_body` | `nvarchar(max)` |  |  |  |
| `in_app_title` | `nvarchar(255)` |  |  |  |
| `published_at` | `datetimeoffset` | yes |  |  |
| `published_by_user_id` | `uniqueidentifier` | yes | FK -> platform_users |  |
| `revision` | `int` |  |  |  |
| `status` | `nvarchar(20)` |  |  | `draft`, `published` |
| `template_id` | `uniqueidentifier` |  | FK -> notification_templates |  |
| `tray_body` | `nvarchar(max)` | yes |  |  |
| `tray_title` | `nvarchar(255)` | yes |  |  |
| `updated_at` | `datetimeoffset` | yes |  |  |
| `updated_by_user_id` | `uniqueidentifier` | yes | FK -> platform_users |  |
| `version` | `int` |  |  |  |

**Unique:** `(template_id)` where `status = 'draft'`; `(template_id, version)`

**Indexes:** `(created_by_user_id)`; `(published_by_user_id)`; `(updated_by_user_id)`

### `rate_limit_setting_changes`

Append-only history of rate limit overrides (Improvements task 45). Old values are null when an override is added, new values are null when it is removed. Rows are never updated or deleted.

Entity `SharedPlatform.RateLimiting.RateLimitSettingChange` · RLS: `TenantOrSystem`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `changed_at` | `datetimeoffset` |  |  |  |
| `correlation_id` | `nvarchar(100)` | yes |  |  |
| `limit_name` | `nvarchar(40)` |  |  | `Anonymous`, `SignedIn`, `TrayDevice`, `TenantCeiling`, `AdminAnonymous`, `AdminSignedIn` |
| `new_burst` | `int` | yes |  |  |
| `new_per_minute` | `int` | yes |  |  |
| `old_burst` | `int` | yes |  |  |
| `old_per_minute` | `int` | yes |  |  |
| `platform_user_id` | `uniqueidentifier` |  |  |  |
| `reason` | `nvarchar(500)` |  |  |  |
| `scope` | `nvarchar(10)` |  |  |  |
| `subscription_plan_id` | `uniqueidentifier` | yes |  |  |
| `tenant_id` | `uniqueidentifier` | yes |  |  |

**Indexes:** `(changed_at)`; `(tenant_id, changed_at)`

**Checks:** `[old_per_minute] IS NOT NULL OR [new_per_minute] IS NOT NULL`; `LTRIM([reason]) <> ''`; `([scope] = 'global' AND [subscription_plan_id] IS NULL AND [tenant_id] IS NULL) OR ([scope] = 'plan' AND [subscription_plan_id] IS NOT NULL AND [tenant_id] IS NULL) OR ([scope] = 'tenant' AND [tenant_id] IS NOT NULL AND [subscription_plan_id] IS NULL)`

### `rate_limit_settings`

One admin override of an API rate limit (Improvements task 45), for the whole platform, one subscription plan or one tenant. An empty table means "use appsettings". There is no Enabled column on purpose: the master switch stays in configuration, so no admin edit can turn the limiter off. Not an ITenantOwnedEntity: `TenantId` is null for global and plan rows, and there is no tenant query filter. The RLS policy (TenantOrSystem) is the guard.

Entity `SharedPlatform.RateLimiting.RateLimitSetting` · RLS: `TenantOrSystem`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `burst` | `int` | yes |  |  |
| `limit_name` | `nvarchar(40)` |  |  | `Anonymous`, `SignedIn`, `TrayDevice`, `TenantCeiling`, `AdminAnonymous`, `AdminSignedIn` |
| `per_minute` | `int` |  |  |  |
| `row_version` | `rowversion` |  |  | Concurrency token (SQL Server `rowversion`; the name is historical) |
| `scope` | `nvarchar(10)` |  |  |  |
| `subscription_plan_id` | `uniqueidentifier` | yes | FK -> subscription_plans |  |
| `tenant_id` | `uniqueidentifier` | yes | FK -> tenants |  |
| `updated_at` | `datetimeoffset` |  |  |  |
| `updated_by_platform_user_id` | `uniqueidentifier` |  | FK -> platform_users |  |

**Unique:** `(limit_name)` where `[scope] = 'global'`; `(subscription_plan_id, limit_name)` where `[scope] = 'plan' AND [subscription_plan_id] IS NOT NULL`; `(tenant_id, limit_name)` where `[scope] = 'tenant' AND [tenant_id] IS NOT NULL`

**Indexes:** `(updated_by_platform_user_id)`

**Checks:** `([limit_name] IN ('Anonymous', 'AdminAnonymous') AND [burst] IS NULL) OR ([limit_name] NOT IN ('Anonymous', 'AdminAnonymous') AND [burst] IS NOT NULL)`; `[scope] = 'global' OR [limit_name] IN ('SignedIn', 'TrayDevice', 'TenantCeiling')`; `[per_minute] BETWEEN 10 AND 200000 AND ([burst] IS NULL OR [burst] BETWEEN 1 AND 50000)`; `([scope] = 'global' AND [subscription_plan_id] IS NULL AND [tenant_id] IS NULL) OR ([scope] = 'plan' AND [subscription_plan_id] IS NOT NULL AND [tenant_id] IS NULL) OR ([scope] = 'tenant' AND [tenant_id] IS NOT NULL AND [subscription_plan_id] IS NULL)`

### `tenant_notification_rules`

A tenant's override of how one catalog event is delivered. No row means the catalog defaults apply; resetting deletes the row.

Entity `SharedPlatform.Notifications.TenantNotificationRule` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `enabled_channels` | `int` |  |  |  |
| `event_key` | `nvarchar(100)` |  |  |  |
| `recipient_rule` | `nvarchar(50)` |  |  |  |
| `revision` | `int` |  |  |  |
| `template_id` | `uniqueidentifier` | yes | FK -> notification_templates |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `updated_at` | `datetimeoffset` | yes |  |  |
| `updated_by_user_id` | `uniqueidentifier` | yes | FK -> users |  |

**Unique:** `(tenant_id, event_key)`

**Indexes:** `(template_id)`; `(updated_by_user_id)`

### `tenant_one_time_charges`

One-time setup charges of a tenant. **Retired on purpose:** the table is kept, no code uses it.

Entity `SharedPlatform.TenantOneTimeCharge` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `amount` | `decimal(12,2)` |  |  |  |
| `charged_once` | `bit` |  |  |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `created_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `currency` | `nvarchar(3)` |  |  |  |
| `deleted_at` | `datetimeoffset` | yes |  |  |
| `description` | `nvarchar(500)` |  |  |  |
| `is_deleted` | `bit` |  |  |  |
| `setup_option_key` | `nvarchar(100)` |  |  |  |
| `status` | `nvarchar(20)` |  |  |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `updated_at` | `datetimeoffset` | yes |  |  |

**Indexes:** `(created_by_id)`; `(tenant_id, setup_option_key)`

### `tenant_setup_selections`

Setup options chosen for a tenant. **Not in use:** no code reads or writes it.

Entity `SharedPlatform.TenantSetupSelection` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `completed_at` | `datetimeoffset` | yes |  |  |
| `completed_by_id` | `uniqueidentifier` | yes |  |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `setup_option_key` | `nvarchar(100)` |  |  |  |
| `status` | `nvarchar(50)` |  |  |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |

**Unique:** `(tenant_id, setup_option_key)`

## Inbox (3 tables)

The unified inbox. Each module still owns its request table; these tables hold the shared header, approver list and decision journal.

### `inbox_decision_journal`

One decision taken on an inbox item (any module). Written by the item's provider in the same transaction as the module change; feeds the item's Steps, the History tab and the 30-minute revert. BeforeJson/AfterJson hold the minimal snapshot the item's reverter needs.

Entity `Inbox.InboxDecisionJournalEntry` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `action` | `nvarchar(60)` |  |  |  |
| `actor_employee_id` | `uniqueidentifier` |  |  |  |
| `after_json` | `nvarchar(max)` | yes |  | JSON |
| `before_json` | `nvarchar(max)` | yes |  | JSON |
| `comment` | `nvarchar(4000)` | yes |  |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `created_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `decided_at` | `datetimeoffset` |  |  |  |
| `deleted_at` | `datetimeoffset` | yes |  |  |
| `is_deleted` | `bit` |  |  |  |
| `item_id` | `uniqueidentifier` |  |  |  |
| `kind` | `nvarchar(40)` |  |  |  |
| `reverted_by_journal_id` | `uniqueidentifier` | yes | FK -> inbox_decision_journal |  |
| `source` | `nvarchar(40)` |  |  |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `updated_at` | `datetimeoffset` | yes |  |  |

**Indexes:** `(created_by_id)`; `(reverted_by_journal_id)`; `(tenant_id, actor_employee_id, decided_at)`; `(tenant_id, source, kind, item_id, decided_at)`

### `inbox_item_assignees`

One person in an item's approval chain. Source, Kind and UpdatedAt are copied from the header so the inbox counts ("pending for me, by kind") are one indexed query on this table.

Entity `Inbox.InboxEntryAssignee` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `employee_id` | `uniqueidentifier` |  |  |  |
| `inbox_entry_id` | `uniqueidentifier` |  | FK -> inbox_items |  |
| `kind` | `nvarchar(40)` |  |  |  |
| `sequence_order` | `int` |  |  |  |
| `source` | `nvarchar(40)` |  |  |  |
| `status` | `nvarchar(20)` |  |  | `pending`, `waiting`, `approved`, `rejected`, `skipped`, `cancelled` |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `updated_at` | `datetimeoffset` |  |  |  |

**Unique:** `(inbox_entry_id, employee_id)`

**Indexes:** `(tenant_id, employee_id, status, updated_at)`

### `inbox_items`

Task 37: one row per inbox item (request, alert, invitation) of a converted module, written by the module in the same transaction as its own change. The module's table stays the source of truth for details; this header answers "who must act" and "what did I send" with indexed queries. Converted so far: leave requests.

Entity `Inbox.InboxEntry` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `category` | `nvarchar(20)` |  |  | `request`, `alert`, `invitation` |
| `created_at` | `datetimeoffset` |  |  |  |
| `decided_at` | `datetimeoffset` | yes |  |  |
| `decided_by_employee_id` | `uniqueidentifier` | yes |  |  |
| `kind` | `nvarchar(40)` |  |  |  |
| `requested_by_employee_id` | `uniqueidentifier` | yes |  |  |
| `source` | `nvarchar(40)` |  |  |  |
| `status` | `nvarchar(20)` |  |  | `pending`, `approved`, `rejected`, `cancelled`, `resolved` |
| `subject_employee_id` | `uniqueidentifier` | yes |  |  |
| `subject_id` | `uniqueidentifier` |  |  |  |
| `summary` | `nvarchar(400)` | yes |  |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `title` | `nvarchar(200)` |  |  |  |
| `updated_at` | `datetimeoffset` |  |  |  |

**Unique:** `(tenant_id, source, kind, subject_id)`

**Indexes:** `(tenant_id, requested_by_employee_id, status, updated_at)`

## Conversations (10 tables)

One-to-one, group and inbox-item chats.

### `conversation_favorites`

A chat one employee pinned to the top of its section in their inbox. Only that employee sees it.

Entity `Conversations.ConversationFavorite` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `conversation_id` | `uniqueidentifier` |  | FK -> conversations |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `created_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `deleted_at` | `datetimeoffset` | yes |  |  |
| `employee_id` | `uniqueidentifier` |  | FK -> employees |  |
| `is_deleted` | `bit` |  |  |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `updated_at` | `datetimeoffset` | yes |  |  |

**Unique:** `(employee_id, conversation_id)`

**Indexes:** `(conversation_id)`; `(created_by_id)`; `(tenant_id, employee_id)`

### `conversation_message_attachments`

A file posted with a chat message. Downloaded only through the conversation's access check.

Entity `Conversations.ConversationMessageAttachment` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `content_type` | `nvarchar(255)` |  |  |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `created_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `deleted_at` | `datetimeoffset` | yes |  |  |
| `file_name` | `nvarchar(255)` |  |  |  |
| `file_record_id` | `uniqueidentifier` |  | FK -> file_records |  |
| `is_deleted` | `bit` |  |  |  |
| `message_id` | `uniqueidentifier` |  | FK -> conversation_messages |  |
| `size_bytes` | `bigint` |  |  |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `updated_at` | `datetimeoffset` | yes |  |  |

**Indexes:** `(created_by_id)`; `(file_record_id)`; `(message_id)`; `(tenant_id)`

### `conversation_message_hides`

A participant-level hide. The message remains available to the other participants and to audit/export.

Entity `Conversations.ConversationMessageHide` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `created_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `deleted_at` | `datetimeoffset` | yes |  |  |
| `employee_id` | `uniqueidentifier` |  | FK -> employees |  |
| `is_deleted` | `bit` |  |  |  |
| `message_id` | `uniqueidentifier` |  | FK -> conversation_messages |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `updated_at` | `datetimeoffset` | yes |  |  |

**Unique:** `(message_id, employee_id)`

**Indexes:** `(created_by_id)`; `(employee_id)`; `(tenant_id, employee_id)`

### `conversation_message_mentions`

Employees mentioned in a chat message.

Entity `Conversations.ConversationMessageMention` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `created_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `deleted_at` | `datetimeoffset` | yes |  |  |
| `employee_id` | `uniqueidentifier` |  | FK -> employees |  |
| `is_deleted` | `bit` |  |  |  |
| `message_id` | `uniqueidentifier` |  | FK -> conversation_messages |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `updated_at` | `datetimeoffset` | yes |  |  |

**Unique:** `(message_id, employee_id)`

**Indexes:** `(created_by_id)`; `(employee_id)`; `(tenant_id)`

### `conversation_message_reactions`

One person's emoji reaction on one chat message. Unique per (MessageId, EmployeeId): reacting again replaces the emoji, so each person has at most one reaction on a message.

Entity `Conversations.ConversationMessageReaction` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `created_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `deleted_at` | `datetimeoffset` | yes |  |  |
| `emoji` | `nvarchar(32)` |  |  |  |
| `employee_id` | `uniqueidentifier` |  | FK -> employees |  |
| `is_deleted` | `bit` |  |  |  |
| `message_id` | `uniqueidentifier` |  | FK -> conversation_messages |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `updated_at` | `datetimeoffset` | yes |  |  |

**Unique:** `(message_id, employee_id)`

**Indexes:** `(created_by_id)`; `(employee_id)`; `(tenant_id)`

### `conversation_message_revisions`

The audit of a message: the body as it was before each edit, and the full body at deletion. The chat is investigation evidence, so this is never shown in the chat - only in the investigation export.

Entity `Conversations.ConversationMessageRevision` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `body_html` | `nvarchar(max)` |  |  |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `created_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `deleted_at` | `datetimeoffset` | yes |  |  |
| `is_deleted` | `bit` |  |  |  |
| `kind` | `nvarchar(20)` |  |  | `edit`, `delete` |
| `message_id` | `uniqueidentifier` |  | FK -> conversation_messages |  |
| `revised_at` | `datetimeoffset` |  |  |  |
| `revised_by_employee_id` | `uniqueidentifier` |  | FK -> employees |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `updated_at` | `datetimeoffset` | yes |  |  |

**Indexes:** `(created_by_id)`; `(revised_by_employee_id)`; `(tenant_id)`; `(message_id, revised_at)`

### `conversation_messages`

Chat messages: text, system events, evidence markers and inbox items posted into a chat.

Entity `Conversations.ConversationMessage` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `author_employee_id` | `uniqueidentifier` | yes | FK -> employees |  |
| `body_html` | `nvarchar(max)` |  |  |  |
| `conversation_id` | `uniqueidentifier` |  | FK -> conversations |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `created_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `deleted_at` | `datetimeoffset` | yes |  |  |
| `deleted_by_employee_id` | `uniqueidentifier` | yes | FK -> employees |  |
| `edited_at` | `datetimeoffset` | yes |  |  |
| `is_deleted` | `bit` |  |  |  |
| `kind` | `nvarchar(20)` |  |  | `text`, `system`, `evidence`, `case` |
| `reply_to_message_id` | `uniqueidentifier` | yes |  |  |
| `system_event_json` | `nvarchar(2000)` | yes |  |  |
| `tag` | `nvarchar(20)` | yes |  |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `updated_at` | `datetimeoffset` | yes |  |  |

**Indexes:** `(author_employee_id)`; `(created_by_id)`; `(deleted_by_employee_id)`; `(tenant_id)`; `(conversation_id, created_at)`

### `conversation_mutes`

A chat one employee muted: its unread messages no longer count towards their inbox badge. Only that employee is affected; mentions still notify them.

Entity `Conversations.ConversationMute` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `conversation_id` | `uniqueidentifier` |  | FK -> conversations |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `created_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `deleted_at` | `datetimeoffset` | yes |  |  |
| `employee_id` | `uniqueidentifier` |  | FK -> employees |  |
| `is_deleted` | `bit` |  |  |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `updated_at` | `datetimeoffset` | yes |  |  |

**Unique:** `(employee_id, conversation_id)`

**Indexes:** `(conversation_id)`; `(created_by_id)`; `(tenant_id, employee_id)`

### `conversation_participants`

Who is in a chat and why (`base`, `added` or `viewer`).

Entity `Conversations.ConversationParticipant` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `added_at` | `datetimeoffset` |  |  |  |
| `added_by_employee_id` | `uniqueidentifier` | yes | FK -> employees |  |
| `conversation_id` | `uniqueidentifier` |  | FK -> conversations |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `created_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `deleted_at` | `datetimeoffset` | yes |  |  |
| `employee_id` | `uniqueidentifier` |  | FK -> employees |  |
| `is_deleted` | `bit` |  |  |  |
| `join_reason` | `nvarchar(20)` |  |  |  |
| `last_read_at` | `datetimeoffset` | yes |  |  |
| `left_at` | `datetimeoffset` | yes |  |  |
| `removed_at` | `datetimeoffset` | yes |  |  |
| `removed_by_employee_id` | `uniqueidentifier` | yes | FK -> employees |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `updated_at` | `datetimeoffset` | yes |  |  |

**Unique:** `(conversation_id, employee_id)`

**Indexes:** `(added_by_employee_id)`; `(created_by_id)`; `(employee_id)`; `(removed_by_employee_id)`; `(tenant_id, employee_id)`

### `conversations`

A chat, addressed by (SubjectSource, SubjectKind, SubjectId). Three shapes share the table: a person-to-person chat (`Direct`, one per pair), a named group (`Group`), and the group of one inbox item, e.g. ("leave", "request", requestId) - the dedicated group a case moves to when people are added or it escalates. One conversation per subject per tenant.

Entity `Conversations.Conversation` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `color` | `nvarchar(9)` | yes |  |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `created_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `deleted_at` | `datetimeoffset` | yes |  |  |
| `description` | `nvarchar(500)` | yes |  |  |
| `icon` | `nvarchar(64)` | yes |  |  |
| `is_deleted` | `bit` |  |  |  |
| `last_message_at` | `datetimeoffset` | yes |  |  |
| `subject_id` | `uniqueidentifier` |  |  |  |
| `subject_kind` | `nvarchar(40)` |  |  |  |
| `subject_source` | `nvarchar(40)` |  |  |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `updated_at` | `datetimeoffset` | yes |  |  |

**Unique:** `(tenant_id, subject_source, subject_kind, subject_id)`

**Indexes:** `(created_by_id)`

## Dashboard (6 tables)

Customizable dashboards (My Work, My Team). Layouts are per user; templates provide the defaults.

### `dashboard_template_widget_layouts`

A template widget's grid rectangle at one breakpoint. Desktop is required; tablet/mobile are optional and derived from desktop when missing.

Entity `Dashboard.DashboardTemplateWidgetLayout` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `breakpoint` | `nvarchar(20)` |  |  | `desktop`, `tablet`, `mobile` |
| `created_at` | `datetimeoffset` |  |  |  |
| `created_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `deleted_at` | `datetimeoffset` | yes |  |  |
| `h` | `int` |  |  |  |
| `is_deleted` | `bit` |  |  |  |
| `template_widget_id` | `uniqueidentifier` |  | FK -> dashboard_template_widgets |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `updated_at` | `datetimeoffset` | yes |  |  |
| `w` | `int` |  |  |  |
| `x` | `int` |  |  |  |
| `y` | `int` |  |  |  |

**Unique:** `(template_widget_id, breakpoint)` where `is_deleted = 0`

**Indexes:** `(created_by_id)`; `(tenant_id)`

**Checks:** `h > 0`; `w > 0`; `x >= 0`; `y >= 0`

### `dashboard_template_widgets`

A widget placed by a dashboard template. Its settings are copied to the user's widget.

Entity `Dashboard.DashboardTemplateWidget` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `created_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `deleted_at` | `datetimeoffset` | yes |  |  |
| `is_deleted` | `bit` |  |  |  |
| `settings` | `nvarchar(max)` |  |  | default `{}`; JSON |
| `template_id` | `uniqueidentifier` |  | FK -> dashboard_templates |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `updated_at` | `datetimeoffset` | yes |  |  |
| `widget_key` | `nvarchar(100)` |  |  |  |

**Unique:** `(template_id, widget_key)` where `is_deleted = 0`

**Indexes:** `(created_by_id)`; `(tenant_id)`

### `dashboard_templates`

A tenant-owned default dashboard layout. Either a role's template (`RoleId` set) or the tenant's No-role template (`IsNoRoleTemplate` true, `RoleId` null), the only fallback. **Not in use:** a repository exists, nothing calls it.

Entity `Dashboard.DashboardTemplate` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `created_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `dashboard_key` | `nvarchar(50)` |  |  |  |
| `deleted_at` | `datetimeoffset` | yes |  |  |
| `is_active` | `bit` |  |  |  |
| `is_deleted` | `bit` |  |  |  |
| `is_no_role_template` | `bit` |  |  | default `false` |
| `name` | `nvarchar(200)` |  |  |  |
| `role_id` | `uniqueidentifier` | yes | FK -> roles |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `updated_at` | `datetimeoffset` | yes |  |  |
| `version` | `int` |  |  |  |

**Unique:** `(tenant_id, dashboard_key)` where `is_no_role_template = 1 AND is_deleted = 0`; `(tenant_id, role_id, dashboard_key)` where `role_id IS NOT NULL AND is_deleted = 0`

**Indexes:** `(created_by_id)`; `(role_id)`

**Checks:** `(is_no_role_template = 1 AND role_id IS NULL) OR (is_no_role_template = 0 AND role_id IS NOT NULL)`

### `dashboard_widget_layouts`

A widget's grid rectangle at one breakpoint (desktop, tablet or mobile).

Entity `Dashboard.DashboardWidgetLayout` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `breakpoint` | `nvarchar(20)` |  |  | `desktop`, `tablet`, `mobile` |
| `created_at` | `datetimeoffset` |  |  |  |
| `created_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `deleted_at` | `datetimeoffset` | yes |  |  |
| `h` | `int` |  |  |  |
| `is_deleted` | `bit` |  |  |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `updated_at` | `datetimeoffset` | yes |  |  |
| `w` | `int` |  |  |  |
| `widget_id` | `uniqueidentifier` |  | FK -> dashboard_widgets |  |
| `x` | `int` |  |  |  |
| `y` | `int` |  |  |  |

**Unique:** `(widget_id, breakpoint)` where `is_deleted = 0`

**Indexes:** `(created_by_id)`; `(tenant_id)`

**Checks:** `h > 0`; `w > 0`; `x >= 0`; `y >= 0`

### `dashboard_widgets`

A widget instance placed on a dashboard. One instance per widget type per dashboard.

Entity `Dashboard.DashboardWidget` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `created_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `dashboard_id` | `uniqueidentifier` |  | FK -> user_dashboards |  |
| `deleted_at` | `datetimeoffset` | yes |  |  |
| `is_deleted` | `bit` |  |  |  |
| `settings` | `nvarchar(max)` |  |  | JSON |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `updated_at` | `datetimeoffset` | yes |  |  |
| `widget_key` | `nvarchar(100)` |  |  |  |

**Unique:** `(dashboard_id, widget_key)` where `is_deleted = 0`

**Indexes:** `(created_by_id)`; `(tenant_id)`

### `user_dashboards`

One user's customizable dashboard (my-work or my-team). LayoutVersion is the optimistic-concurrency token.

Entity `Dashboard.UserDashboard` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `applied_no_role` | `bit` |  |  | default `false` |
| `applied_role_ids` | `nvarchar(max)` |  |  | default `'[]'`; JSON |
| `created_at` | `datetimeoffset` |  |  |  |
| `created_by_id` | `uniqueidentifier` | yes | FK -> users |  |
| `dashboard_key` | `nvarchar(50)` |  |  |  |
| `deleted_at` | `datetimeoffset` | yes |  |  |
| `is_deleted` | `bit` |  |  |  |
| `layout_version` | `bigint` |  |  |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `updated_at` | `datetimeoffset` | yes |  |  |
| `user_id` | `uniqueidentifier` |  | FK -> users |  |

**Unique:** `(tenant_id, user_id, dashboard_key)` where `is_deleted = 0`

**Indexes:** `(created_by_id)`; `(user_id)`

---

# Developer Platform (18 tables)

> Internal platform console (the platform-administration app, `admin.` host), not tenant-scoped. Source: `developer-platform/database/schema.md`. Release/ring management tables and `platform_api_keys` are Phase 2 and remain outside this Phase 1 inventory.

*Documented earlier but not in the code (definitions kept in [Appendix A](#appendix-a---documented-tables-that-are-not-in-the-code)):* `platform_alerts`.

### `platform_users`

Administrative identity, profile, and status records for the Developer Platform. Password hashes and password lifecycle state are not stored on this table.

Entity `DevPlatform.PlatformAccess.PlatformUser` · RLS: none

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `email` | `nvarchar(255)` |  |  |  |
| `full_name` | `nvarchar(255)` |  |  |  |
| `google_sub` | `nvarchar(255)` | yes |  | Google OAuth subject identifier |
| `status` | `nvarchar(20)` |  |  | `pending`, `active`, `inactive` |
| `mfa_status` | `nvarchar(20)` |  |  | `not_enrolled`, `enrolled`, `locked` |
| `invite_status` | `nvarchar(20)` |  |  | `pending`, `accepted`, `revoked`, `expired` |
| `created_by_id` | `uniqueidentifier` | yes | FK -> platform_users | Null for seed Super Admin |
| `created_at` | `datetimeoffset` |  |  |  |
| `last_login_at` | `datetimeoffset` | yes |  | last successful authentication |
| `mfa_secret` | `nvarchar(500)` | yes |  |  |

**Unique:** `(email)`

**Indexes:** `(created_by_id)`; `(invite_status)`; `(status)`

### `platform_user_credentials`

Stores database-backed credential records for Developer Platform users. This table supports production platform/admin email-password authentication without putting password hashes or credential lifecycle state directly on `platform_users`.

Entity `DevPlatform.PlatformAccess.PlatformUserCredential` · RLS: none

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `platform_user_id` | `uniqueidentifier` |  | FK -> platform_users |  |
| `credential_type` | `nvarchar(40)` |  |  | Phase 1 allowed value: `password` |
| `password_hash` | `nvarchar(255)` | yes |  | generally; required when credential_type = `password` |
| `password_algorithm` | `nvarchar(80)` | yes |  | algorithm/work-factor metadata |
| `password_changed_at` | `datetimeoffset` | yes |  |  |
| `must_change_password` | `bit` |  |  | default `false` |
| `failed_login_count` | `int` |  |  | default `0` |
| `locked_until` | `datetimeoffset` | yes |  |  |
| `reset_token_hash` | `nvarchar(255)` | yes |  | never stores a plaintext reset token |
| `reset_token_expires_at` | `datetimeoffset` | yes |  |  |
| `last_used_at` | `datetimeoffset` | yes |  |  |
| `revoked_at` | `datetimeoffset` | yes |  | null means active |
| `created_at` | `datetimeoffset` |  |  |  |
| `updated_at` | `datetimeoffset` | yes |  |  |

**Unique:** `(platform_user_id, credential_type)` where `revoked_at IS NULL`

**Indexes:** `(platform_user_id)`; `(reset_token_hash)`

**Checks:** `credential_type <> 'password' OR password_hash IS NOT NULL`

### `platform_user_invites`

Pending invitation for a platform manager (canonical `platform_user_invites`). Used only for Developer Platform user invitation, never tenant employee onboarding. The raw invite token is never stored; only its SHA-256 hash.

Entity `DevPlatform.PlatformAccess.PlatformUserInvite` · RLS: none

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `email` | `nvarchar(255)` |  |  |  |
| `full_name` | `nvarchar(255)` |  |  |  |
| `invite_token_hash` | `nvarchar(64)` |  |  | raw token never stored |
| `invited_by_id` | `uniqueidentifier` |  | FK -> platform_users |  |
| `expires_at` | `datetimeoffset` |  |  |  |
| `accepted_at` | `datetimeoffset` | yes |  |  |
| `revoked_at` | `datetimeoffset` | yes |  |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `platform_user_id` | `uniqueidentifier` | yes | FK -> platform_users |  |

**Unique:** `(invite_token_hash)`

**Indexes:** `(email)`; `(invited_by_id)`; `(platform_user_id)`

### `platform_roles`

Role presets and custom roles for Developer Platform operators (separate from tenant RBAC).

Entity `DevPlatform.PlatformAccess.PlatformRole` · RLS: none

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `name` | `nvarchar(100)` |  |  |  |
| `description` | `nvarchar(max)` | yes |  |  |
| `is_system` | `bit` |  |  | System roles can be cloned but not deleted |
| `is_active` | `bit` |  |  | Default true |
| `created_by_id` | `uniqueidentifier` | yes | FK -> platform_users | Null for seed roles |
| `created_at` | `datetimeoffset` |  |  |  |
| `updated_at` | `datetimeoffset` |  |  |  |

**Unique:** `(name)`

**Indexes:** `(created_by_id)`

### `platform_permissions`

Platform-admin permission catalog (Developer Platform modules only; not tenant permissions).

Entity `DevPlatform.PlatformAccess.PlatformPermission` · RLS: none

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `code` | `nvarchar(120)` |  | PK | e.g. `platform:tenants:read` |
| `module_key` | `nvarchar(80)` |  |  | Developer Platform module key |
| `description` | `nvarchar(max)` | yes |  |  |
| `is_high_risk` | `bit` |  |  | Marks permissions such as impersonation and account management |

### `platform_role_permissions`

Grants platform permissions to platform roles, with grantor audit.

Entity `DevPlatform.PlatformAccess.PlatformRolePermission` · RLS: none

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `role_id` | `uniqueidentifier` |  | PK, FK -> platform_roles |  |
| `permission_code` | `nvarchar(120)` |  | PK, FK -> platform_permissions |  |
| `granted_by_id` | `uniqueidentifier` | yes | FK -> platform_users |  |
| `granted_at` | `datetimeoffset` |  |  |  |

**Primary key:** `(role_id, permission_code)`

**Indexes:** `(granted_by_id)`; `(permission_code)`

### `platform_user_roles`

Assigns platform roles to platform users - effective operator access comes from this mapping.

Entity `DevPlatform.PlatformAccess.PlatformUserRole` · RLS: none

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `user_id` | `uniqueidentifier` |  | PK, FK -> platform_users |  |
| `role_id` | `uniqueidentifier` |  | PK, FK -> platform_roles |  |
| `assigned_by_id` | `uniqueidentifier` | yes | FK -> platform_users |  |
| `assigned_at` | `datetimeoffset` |  |  |  |

**Primary key:** `(user_id, role_id)`

**Indexes:** `(assigned_by_id)`; `(role_id)`

### `platform_user_sessions`

Sessions are created only after MFA succeeds; tokens hashed, never stored raw.

Entity `DevPlatform.PlatformAccess.PlatformUserSession` · RLS: none

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `account_id` | `uniqueidentifier` |  | FK -> platform_users |  |
| `token_hash` | `nvarchar(64)` |  |  | SHA-256 hash of session token |
| `created_at` | `datetimeoffset` |  |  |  |
| `expires_at` | `datetimeoffset` |  |  | session TTL |
| `ip_address` | `nvarchar(45)` | yes |  | IPv4 or IPv6, for audit/security |
| `csrf_token_hash` | `nvarchar(128)` |  |  |  |
| `last_activity_at` | `datetimeoffset` |  |  |  |
| `revoked_at` | `datetimeoffset` | yes |  |  |
| `user_agent` | `nvarchar(500)` | yes |  |  |

**Unique:** `(token_hash)`

**Indexes:** `(account_id)`; `(expires_at)`

### `platform_auth_events`

Immutable authentication and access history for Developer Platform users.

Entity `DevPlatform.PlatformAccess.PlatformAuthEvent` · RLS: none

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `user_id` | `uniqueidentifier` | yes | FK -> platform_users | Null for failed login before user resolution |
| `event_type` | `nvarchar(80)` |  |  | `login_mfa_pending` (first factor accepted), `login_succeeded` (sign-in complete), `login_failed`, `mfa_failed`, `session_revoked`, `logout_succeeded`, `admin_password_reset_requested`, `admin_password_reset_completed`, `platform_manager_invited`, `platform_manager_invite_accepted`, `mfa_reset` |
| `source_ip` | `nvarchar(45)` | yes |  |  |
| `user_agent` | `nvarchar(max)` | yes |  |  |
| `metadata_json` | `nvarchar(max)` | yes |  | Safe structured context only; no passwords, tokens, or secrets; JSON |
| `created_at` | `datetimeoffset` |  |  |  |

**Indexes:** `(created_at)`; `(user_id)`

### `platform_providers`

Seeded metadata-only catalog for every provider card shown in Developer Platform System Config.

Entity `DevPlatform.SystemConfig.PlatformProviders.PlatformProvider` · RLS: none

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `provider_key` | `nvarchar(50)` |  |  |  |
| `display_name` | `nvarchar(100)` |  |  |  |
| `provider_family` | `nvarchar(50)` |  |  | `oauth_app`, `transactional_email`, `infrastructure`, `object_storage`, `ai_verification`, `payment_gateway` |
| `is_active` | `bit` |  |  | default `true` |
| `created_at` | `datetimeoffset` |  |  |  |
| `updated_at` | `datetimeoffset` |  |  |  |

**Indexes:** `(provider_family, is_active, display_name)`

**Seeded rows:** `google`/Google/`oauth_app`; `github`/GitHub/`oauth_app`; `microsoft`/Microsoft/`oauth_app`; `zoom`/Zoom/`oauth_app`; `sendgrid`/SendGrid/`transactional_email`; `resend`/Resend/`transactional_email`; `cloudflare`/Cloudflare/`infrastructure`; `cloudflare_r2`/Cloudflare R2/`object_storage`; `aws_rekognition`/AWS Rekognition/`ai_verification`; `stripe`/Stripe/`payment_gateway`; `payhere`/PayHere/`payment_gateway`; `paddle`/Paddle/`payment_gateway`.

**Rules:** Metadata only; no secret or credential payload is seeded or stored here. Provider rows are ONEVO-managed seed data, not arbitrary frontend free text. System Config reads active cards here and resolves configured state from family-specific credential tables.

### `platform_service_keys`

ONEVO-owned third-party service API keys used internally across all tenants. Examples: Resend/SendGrid for platform transactional email, Cloudflare DNS/WAF, Cloudflare R2. This is global platform credential storage, not tenant-level notification provider configuration.

Entity `DevPlatform.SystemConfig.PlatformServiceKeys.PlatformServiceKey` · RLS: none

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `service_key` | `nvarchar(50)` |  | FK -> platform_providers |  |
| `display_name` | `nvarchar(80)` |  |  |  |
| `api_key_encrypted` | `nvarchar(max)` |  |  |  |
| `is_active` | `bit` |  |  |  |
| `last_verified_at` | `datetimeoffset` | yes |  |  |
| `updated_by_id` | `uniqueidentifier` |  | FK -> platform_users |  |
| `updated_at` | `datetimeoffset` |  |  |  |

**Unique:** `(service_key)`

**Indexes:** `(updated_by_id)`

> **`platform_service_keys` is not tenant notification configuration.**
>
> - `platform_service_keys` stores ONEVO-owned global/platform service credentials.
> - `notification_channels` (tenant-level channel configuration) is not in the code; tenant overrides live in `tenant_notification_rules`.
> - In Phase 1, transactional/system email uses ONEVO-owned Resend/SendGrid credentials from `platform_service_keys`.
> - Provider family must be `transactional_email`, `infrastructure`, `object_storage`, or `ai_verification`.
> - `api_key_encrypted` may encrypt a single opaque key or one approved versioned composite JSON credential object (Cloudflare R2/AWS Rekognition) as a whole. Plaintext JSON/fields are never stored or returned.
> - OAuth app and payment gateway credentials are forbidden here.
> - Tenant-owned email provider credentials are not a Phase 1 requirement unless explicitly approved by a future product decision.
> - Slack notification delivery remains Phase 2.

### `platform_oauth_apps`

ONEVO's OAuth app registrations used when tenants or employees connect integrations via the ONEVO app consent flow. These are ONEVO developer app metadata, not tenant or user tokens. Client secrets are stored in `platform_oauth_app_credentials`.

Entity `DevPlatform.SystemConfig.PlatformOAuthApps.PlatformOAuthApp` · RLS: none

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `provider` | `nvarchar(50)` |  | FK -> platform_providers | selected from active `oauth_app` provider cards |
| `app_name` | `nvarchar(100)` |  |  | shown in OAuth consent screen |
| `logo_url` | `nvarchar(500)` | yes |  | uploaded via `POST /admin/v1/uploads/oauth-app-logo` |
| `client_id` | `nvarchar(200)` |  |  | not encrypted, used in redirect URLs |
| `authorization_url` | `nvarchar(500)` |  |  |  |
| `token_url` | `nvarchar(500)` |  |  |  |
| `is_active` | `bit` |  |  |  |
| `last_verified_at` | `datetimeoffset` | yes |  |  |
| `updated_by_id` | `uniqueidentifier` |  | FK -> platform_users |  |
| `updated_at` | `datetimeoffset` |  |  |  |

**Unique:** `(provider)`

**Indexes:** `(updated_by_id)`

**Provider rule:** Protocol endpoints/scopes remain backend-owned. `platform_oauth_apps` cannot be used for SendGrid, Resend, Cloudflare, Cloudflare R2, AWS Rekognition, Stripe, PayHere, or Paddle.

### `platform_oauth_app_credentials`

Encrypted credential versions for ONEVO's OAuth app registrations. Secret rotation creates a new credential row; previous rows are deactivated instead of overwritten. Plaintext secrets are never returned by API responses.

Entity `DevPlatform.SystemConfig.PlatformOAuthApps.PlatformOAuthAppCredential` · RLS: none

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `platform_oauth_app_id` | `uniqueidentifier` |  | FK -> platform_oauth_apps |  |
| `client_secret_encrypted` | `nvarchar(max)` |  |  | AES-256 encrypted |
| `private_key_encrypted` | `nvarchar(max)` | yes |  | GitHub App private key or provider-specific secret material |
| `encryption_key_version` | `nvarchar(50)` |  |  |  |
| `credential_version` | `int` |  |  | monotonic per OAuth app |
| `is_active` | `bit` |  |  |  |
| `rotated_by_id` | `uniqueidentifier` |  | FK -> platform_users |  |
| `rotated_at` | `datetimeoffset` |  |  |  |
| `deactivated_by_id` | `uniqueidentifier` | yes | FK -> platform_users |  |
| `deactivated_at` | `datetimeoffset` | yes |  |  |

**Indexes:** `(deactivated_by_id)`; `(platform_oauth_app_id)`; `(rotated_by_id)`

**Business rule:** one active credential row per `platform_oauth_app_id`. Tenant approval/configuration and true tenant-owned tokens are stored in `tenant_integration_credentials`; generic user-owned OAuth tokens are stored in `user_integration_connections`; Google/Outlook Calendar tokens and sync state remain in `external_calendar_connections`.

### `platform_announcements`

A platform-wide announcement written by platform staff (canonical `platform_announcements`). Not tenant-owned: one row is shown to every tenant (audience "all" or "tenants") and/or to the platform console (audience "all" or "platform_admins") while it is published.

Entity `DevPlatform.Support.PlatformAnnouncement` · RLS: none

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `audience` | `nvarchar(30)` |  |  |  |
| `body` | `nvarchar(max)` |  |  |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `created_by_platform_user_id` | `uniqueidentifier` | yes | FK -> platform_users |  |
| `ends_at` | `datetimeoffset` | yes |  |  |
| `is_published` | `bit` |  |  |  |
| `published_at` | `datetimeoffset` | yes |  |  |
| `published_by_platform_user_id` | `uniqueidentifier` | yes | FK -> platform_users |  |
| `severity` | `nvarchar(20)` |  |  |  |
| `starts_at` | `datetimeoffset` | yes |  |  |
| `title` | `nvarchar(200)` |  |  |  |
| `updated_at` | `datetimeoffset` | yes |  |  |

**Indexes:** `(created_at)`; `(created_by_platform_user_id)`; `(published_by_platform_user_id)`; `(is_published, audience, published_at)`

**Checks:** `starts_at IS NULL OR ends_at IS NULL OR ends_at > starts_at`

### `platform_audit_logs`

Append-only record of one privileged action taken through the Platform Admin API (canonical `platform_audit_logs`). Platform-wide, so deliberately not `ITenantOwnedEntity`; `TargetTenantId` only says which tenant the action touched. Rows are never updated or deleted: the runtime database login is denied UPDATE and DELETE on the table (ops/sqlserver/post-migration-grants.sql). BeforeJson / AfterJson hold explicit, reviewed projections only. Never passwords, secrets, API keys, tokens or raw request bodies.

Entity `DevPlatform.Audit.PlatformAuditLog` · RLS: none

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `action` | `nvarchar(100)` |  |  |  |
| `actor_platform_user_id` | `uniqueidentifier` | yes |  |  |
| `after_json` | `nvarchar(max)` | yes |  | JSON |
| `before_json` | `nvarchar(max)` | yes |  | JSON |
| `correlation_id` | `nvarchar(100)` | yes |  |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `failure_reason` | `nvarchar(200)` | yes |  |  |
| `ip_address` | `nvarchar(45)` | yes |  |  |
| `outcome` | `nvarchar(20)` |  |  | `succeeded`, `failed` |
| `target_id` | `nvarchar(200)` | yes |  |  |
| `target_tenant_id` | `uniqueidentifier` | yes |  |  |
| `target_type` | `nvarchar(80)` |  |  |  |
| `user_agent` | `nvarchar(512)` | yes |  |  |

**Indexes:** `(created_at)`; `(action, created_at)`; `(actor_platform_user_id, created_at)`; `(target_tenant_id, created_at)`; `(target_type, target_id)`

### `support_ticket_attachments`

A file attached to a support ticket (canonical `support_ticket_attachments`). The bytes live in object storage under `ObjectKey`, which is never exposed to clients; downloads stream through the API after the caller's access to the ticket is checked. Internal attachments are uploaded by platform staff and are never returned to the tenant.

Entity `DevPlatform.Support.SupportTicketAttachment` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `content_type` | `nvarchar(150)` |  |  |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `file_name` | `nvarchar(255)` |  |  |  |
| `is_internal` | `bit` |  |  |  |
| `object_key` | `nvarchar(500)` |  |  |  |
| `size_bytes` | `bigint` |  |  |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `ticket_id` | `uniqueidentifier` |  | FK -> support_tickets |  |
| `uploaded_by_name` | `nvarchar(200)` |  |  |  |
| `uploaded_by_platform_user_id` | `uniqueidentifier` | yes | FK -> platform_users |  |
| `uploaded_by_user_id` | `uniqueidentifier` | yes | FK -> users |  |

**Unique:** `(object_key)`

**Indexes:** `(ticket_id)`; `(uploaded_by_platform_user_id)`; `(uploaded_by_user_id)`; `(tenant_id, ticket_id, created_at)`

**Checks:** `is_internal = 0 OR uploaded_by_platform_user_id IS NOT NULL`; `(uploaded_by_platform_user_id IS NULL AND uploaded_by_user_id IS NOT NULL) OR (uploaded_by_platform_user_id IS NOT NULL AND uploaded_by_user_id IS NULL)`; `size_bytes > 0`

### `support_ticket_comments`

A reply or internal note on a support ticket (canonical `support_ticket_comments`). Internal notes are written only by platform staff and are never returned to the tenant. tenant_id repeats the ticket's tenant so the row carries its own tenant isolation.

Entity `DevPlatform.Support.SupportTicketComment` · RLS: `Tenant`

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `author_name` | `nvarchar(200)` |  |  |  |
| `author_platform_user_id` | `uniqueidentifier` | yes | FK -> platform_users |  |
| `author_user_id` | `uniqueidentifier` | yes | FK -> users |  |
| `body` | `nvarchar(max)` |  |  |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `is_internal` | `bit` |  |  |  |
| `tenant_id` | `uniqueidentifier` |  | FK -> tenants |  |
| `ticket_id` | `uniqueidentifier` |  | FK -> support_tickets |  |

**Indexes:** `(author_platform_user_id)`; `(author_user_id)`; `(ticket_id)`; `(tenant_id, ticket_id, created_at)`

**Checks:** `is_internal = 0 OR author_platform_user_id IS NOT NULL`; `(author_platform_user_id IS NULL AND author_user_id IS NOT NULL) OR (author_platform_user_id IS NOT NULL AND author_user_id IS NULL)`

### `tray_app_releases`

One published build of the ONEVO tray installer (.msix). Platform-level: no tenant, no RLS. Replaces the static "TrayInstaller" appsettings block. Canonical table: tray_app_releases. "Latest" for a channel is the highest x.y.z among is_active rows in that channel.

Entity `DevPlatform.SystemConfig.TrayReleases.TrayAppRelease` · RLS: none

| Column | Type | Null | Key | Notes |
|:-------|:-----|:-----|:----|:------|
| `id` | `uniqueidentifier` |  | PK |  |
| `channel` | `nvarchar(16)` |  |  |  |
| `created_at` | `datetimeoffset` |  |  |  |
| `created_by_id` | `uniqueidentifier` | yes | FK -> platform_users |  |
| `download_url` | `nvarchar(2048)` |  |  |  |
| `file_size_bytes` | `bigint` |  |  |  |
| `is_active` | `bit` |  |  |  |
| `min_supported_version` | `nvarchar(32)` | yes |  |  |
| `minimum_windows_version` | `nvarchar(32)` |  |  |  |
| `publisher` | `nvarchar(200)` |  |  |  |
| `release_notes` | `nvarchar(max)` | yes |  |  |
| `sha256` | `nvarchar(64)` |  |  |  |
| `source` | `nvarchar(16)` |  |  |  |
| `updated_at` | `datetimeoffset` |  |  |  |
| `version` | `nvarchar(32)` |  |  |  |

**Unique:** `(channel, version)`

**Indexes:** `(created_by_id)`; `(channel, is_active)`

---

# Developer Platform Extensions

> **2026-12-23:** none of these seven tables is in the code (Appendix A). Plans are
> `subscription_plans` rows (modules and limits as JSON) and there is no demo-request flow.
> The older note below is kept as history.
>
> Cross-module Developer Platform tables backing the Demo Profile / Demo Request
> approval flow and subscription plan modules/add-ons/pricing. Not enumerated as
> headings anywhere else in this document (a gap in this file, not a Phase 2
> deferral - they do not appear in the "Excluded as Phase 2" list either), but
> documented in `developer-platform/database/schema.md` and required by
> `backend/CLAUDE.md`'s "ONEVO-HR coverage rule". Added here after a schema
> audit confirmed real, already-built functionality depends on them. See
> `PHASE1_CANONICAL_TABLE_AUDIT.md` "Documented Extras" section for the
> per-table redesign rationale.

*Documented earlier but not in the code (definitions kept in [Appendix A](#appendix-a---documented-tables-that-are-not-in-the-code)):* `demo_profiles`, `demo_profile_modules`, `demo_profile_upgrade_options`, `demo_access_requests`, `subscription_plan_modules`, `subscription_plan_resource_addons`, `subscription_plan_price_brackets`.

---

## Known documentation discrepancies

> Written before the 2026-12-23 sync, about the older planning files this inventory was compiled from. Kept as history: tables named here may be in Appendix A.

- Phase 1 now includes database-backed global lookup/reference tables for approval statuses, employment statuses, employment types, severities, and work modes.
- Tenant/admin web auth uses cookie-backed server sessions while agent/device auth may use device-scoped JWTs.
- gdpr_consent_records is legacy/non-canonical naming for legal_acceptance_records.
- idempotency_records is canonical for generic command/request idempotency.
- **`monitoring_alert_policy`** is fully documented in `configuration.md` and included in `database/schema-catalog.md`.
- **Exception Engine** is Phase 2 (consistent with CLAUDE.md). Excluded here.
- **Developer Platform**: release/ring management tables (`agent_version_releases`, `agent_deployment_rings`, `agent_deployment_ring_assignments`) and `platform_api_keys` are Phase 2. Phase 1 Developer Platform inventory includes the platform user/session/RBAC/auth-event tables, `platform_alerts`, the metadata-only `platform_providers` catalog, family-owned `platform_service_keys`, and platform OAuth app registration/credential storage.
- **Legal pending-login durability**: `legal_login_challenges` is the Auth-owned Phase 1 persistence boundary for hashed pending-legal handles, CSRF binding, expiry, rotation, and final consumption. It is not a normal session, MFA challenge, or generic outbox row.
- **`refresh_tokens`** is canonically defined and counted once under Auth & Security. Shared Platform references that ownership and does not define a second schema. Tenant and platform-admin browser sessions do not create, rotate, or return refresh tokens.
- `database/schema-catalog.md` now separates Phase 1 rows from retained Phase 2 references; this inventory remains the table-creation gate for Phase 1.
- **`overtime_records`** is marked Phase 1 in `schemas/time-attendance.md`'s file-level `**Phase:**` header, but the Overtime feature (table, Overtime Rules screen, request/approval flow, `OvertimeRequested`/`OvertimeApproved` events) is demoted to Phase 2 by current product decision. `time-attendance.md` remains a mostly-Phase-1 file (17 of its 18 tables); only `overtime_records` is excluded here.
- **`platform_service_keys`** was defined in `developer-platform/database/schema.md` and the System Config module docs (ONEVO-owned Resend/Cloudflare/Cloudflare R2 keys; system email falls back to the Resend service key) but was missing from this inventory, blocking Phase 1 backend implementation of platform-owned service key storage. Added to the Developer Platform section on 2026-07-10. The related AI tables `ai_provider_configs` and `tenant_ai_provider_overrides` were deliberately NOT added: by product decision AI is used only for Agentic Chat, and Agentic Chat is Phase 2.
- **External integration OAuth credential storage**: `platform_oauth_apps`, `platform_oauth_app_credentials`, `integration_catalog`, `module_integration_links`, and `tenant_integration_credentials` were defined in `developer-platform/database/schema.md` and referenced by System Config / Module Catalog Manager docs but were missing from this Phase 1 inventory. Added on 2026-07-10 because Phase 1 System Config owns ONEVO OAuth app registrations for GitHub, Google, Microsoft, and Zoom, and the tenant app needs catalog/link/token boundaries documented before backend implementation. On 2026-07-13, `user_integration_connections` was added for generic user-owned OAuth connections after confirming that the only apparent equivalent (`external_account_connections` plus `microsoft_graph_tokens`) is Microsoft-specific and deferred to Phase 2. `external_calendar_connections` remains calendar-specific. `platform_service_keys`, `payment_gateway_credentials`, `notification_channels`, and `tenant_integration_credentials` must not be reused for a user's personal OAuth token.
- **Developer Platform dashboard/security/billing support tables**: `platform_alerts`, `webhook_event_queue`, and `billing_audit_logs` were defined in `developer-platform/database/schema.md` and referenced by Developer Platform dashboard, security-center, and payment webhook docs, but were missing from this Phase 1 inventory. Added on 2026-07-10 to resolve the strict inventory gate conflict. `platform_permission_catalog` was not added because it appeared only in a stale schema summary row and has no table definition.
- **Developer Platform Extensions (7 tables)** - `demo_profiles`, `demo_profile_modules`, `demo_profile_upgrade_options`, `demo_access_requests`, `subscription_plan_modules`, `subscription_plan_resource_addons`, `subscription_plan_price_brackets` - were entirely missing from this file's original heading list, despite backing real, already-built Demo Profile/Request approval and subscription functionality documented in `developer-platform/database/schema.md` and required by `backend/CLAUDE.md`'s "ONEVO-HR coverage rule". Discovered via a schema-vs-EF-model audit on 2026-07-06; the EF model previously used non-canonical shapes for this functionality (join tables joining permissions to individual features/plan-features where the canonical design only ever joins at the module level, e.g. `module_permission_ownership` and `role_templates.permission_codes_json`; and a global `SubscriptionAddOn` catalog where the canonical design is per-plan). The EF model was reshaped to match `schema.md` and the tables were added here rather than treated as Phase 2 (they are not listed under "Excluded as Phase 2" either - this was a gap, not a deferral).

---

# Appendix A - Documented tables that are not in the code

These 131 tables were in this inventory before the 2026-12-23 sync, but the current schema does not have them. Two of them existed and were removed; the others never appeared in the EF model. Their planned definitions are kept unchanged below (PostgreSQL types, old names) as input for later planning. **They are not permission to create a table.** "Closest table" names the code table that covers a similar need today; it is not always a full replacement.

| Table | Section it was in | In code before? | Closest table in the code |
|:---|:---|:---|:---|
| `countries` | Infrastructure | no | none |
| `work_modes` | Infrastructure | yes, 2026-07-16 to 2026-09-13 | `tenant_work_modes` |
| `mfa_recovery_codes` | Auth & Security | no | none |
| `employee_custom_fields` | Core HR | no | none |
| `employee_lifecycle_events` | Core HR | no | none |
| `employee_work_history` | Core HR | no | none |
| `employee_assignment_history` | Core HR | no | `position_assignments` |
| `employee_transfers` | Core HR | no | `position_assignments` |
| `time_off_types` | Time Off | no | `leave_types` |
| `time_off_policies` | Time Off | no | `leave_policies` |
| `time_off_policy_rules` | Time Off | no | `leave_policy_versions` |
| `time_off_policy_assignments` | Time Off | no | `leave_policy_assignments` |
| `time_off_entitlements` | Time Off | no | `leave_entitlements` |
| `time_off_requests` | Time Off | no | `leave_requests` |
| `time_off_balances_audit` | Time Off | no | `leave_balance_audits` |
| `tenant_settings` | Configuration | no | none |
| `monitoring_alert_policy` | Configuration | no | none |
| `app_allowlists` | Configuration | no | none |
| `app_allowlist_audit` | Configuration | no | none |
| `observed_applications` | Configuration | no | none |
| `employee_work_location_settings` | Configuration | no | `employee_work_locations` |
| `employee_remote_work_profiles` | Configuration | no | `employee_work_locations` |
| `remote_work_location_change_requests` | Configuration | no | `location_change_requests` |
| `application_categories` | Activity Monitoring | no | none |
| `application_usage` | Activity Monitoring | no | `app_usage_snapshots` |
| `device_tracking` | Activity Monitoring | no | `device_state_snapshots` |
| `meeting_sessions` | Activity Monitoring | no | `meeting_signals`, `meeting_attendance_sessions` |
| `discrepancy_events` | Discrepancy Engine | no | none |
| `work_management_daily_time_logs` | Discrepancy Engine | no | none |
| `employee_discrepancy_baselines` | Discrepancy Engine | no | none |
| `device_sessions` | Time & Attendance | no | `device_state_snapshots` |
| `work_schedules` | Time & Attendance | no | `employee_work_schedules` (and the legal entity hours) |
| `work_schedule_days` | Time & Attendance | no | none |
| `work_schedule_holidays` | Time & Attendance | no | none |
| `schedule_assignments` | Time & Attendance | no | `employee_work_schedules` |
| `public_holidays` | Time & Attendance | no | none |
| `shifts` | Time & Attendance | no | none |
| `shift_assignments` | Time & Attendance | no | none |
| `roster_periods` | Time & Attendance | no | none |
| `roster_entries` | Time & Attendance | no | none |
| `biometric_outage_fallbacks` | Time & Attendance | no | none |
| `verification_policies` | Identity Verification | no | none |
| `verification_records` | Identity Verification | no | `face_verification_attempts` |
| `verification_evidence_assets` | Identity Verification | no | none |
| `verification_reference_photos` | Identity Verification | no | `biometric_profiles` |
| `biometric_devices` | Identity Verification | no | none |
| `biometric_enrollments` | Identity Verification | no | `biometric_enrollment_attempts`, `biometric_profiles` |
| `biometric_events` | Identity Verification | no | none |
| `biometric_audit_logs` | Identity Verification | no | none |
| `daily_employee_report` | Productivity Analytics | no | `activity_daily_summary` |
| `weekly_employee_report` | Productivity Analytics | no | none |
| `monthly_employee_report` | Productivity Analytics | no | none |
| `monitoring_snapshot` | Productivity Analytics | no | none |
| `wms_productivity_snapshots` | Productivity Analytics | no | none |
| `project_link_invitations` | Foundation + Projects + Objectives | no | none |
| `project_links` | Foundation + Projects + Objectives | no | none |
| `objective_categories` | Foundation + Projects + Objectives | no | none |
| `objective_change_requests` | Foundation + Projects + Objectives | yes, 2026-08-05 to 2026-09-29 | `wm_approval_requests` |
| `key_results` | Foundation + Projects + Objectives | no | none |
| `okr_check_ins` | Foundation + Projects + Objectives | no | none |
| `time_logs` | Task Management + Worklogs | no | `task_clocking_sessions` |
| `task_checklists` | Task Management + Worklogs | no | none (checklists are tasks) |
| `task_checklist_items` | Task Management + Worklogs | no | none |
| `task_tags` | Task Management + Worklogs | no | none |
| `task_approvals` | Task Management + Worklogs | no | `wm_approval_requests` |
| `task_progress_updates` | Task Management + Worklogs | no | `task_percentage_logs` |
| `task_time_correction_requests` | Task Management + Worklogs | no | none |
| `task_watchers` | Task Management + Worklogs | no | none |
| `task_links` | Task Management + Worklogs | no | none |
| `custom_fields` | Task Management + Worklogs | no | none |
| `custom_field_values` | Task Management + Worklogs | no | none |
| `sprint_backlog_items` | Sprint Planning | no | none |
| `sprint_daily_snapshots` | Sprint Planning | no | none |
| `sprint_reports` | Sprint Planning | no | none |
| `sprint_report_contributors` | Sprint Planning | no | none |
| `documents` | Collaboration - Documents & Wiki | no | none |
| `document_versions` | Collaboration - Documents & Wiki | no | none |
| `document_approvals` | Collaboration - Documents & Wiki | no | none |
| `wiki_pages` | Collaboration - Documents & Wiki | no | none |
| `task_documents` | Collaboration - Documents & Wiki | no | none |
| `repositories` | GitHub Repository Integration | no | none |
| `task_repository_links` | GitHub Repository Integration | no | none |
| `code_activity_events` | GitHub Repository Integration | no | none |
| `commit_records` | GitHub Repository Integration | no | none |
| `pull_request_records` | GitHub Repository Integration | no | none |
| `ci_pipeline_runs` | GitHub Repository Integration | no | none |
| `report_definitions` | Reporting Engine | no | none |
| `report_executions` | Reporting Engine | no | none |
| `report_templates` | Reporting Engine | no | none |
| `registered_agents` | Agent Gateway | no | `tray_device_registrations` |
| `agent_sessions` | Agent Gateway | no | none |
| `agent_health_logs` | Agent Gateway | no | none |
| `agent_policies` | Agent Gateway | no | none (policy is resolved from the monitoring toggles) |
| `agent_work_location_evidence` | Agent Gateway | no | none |
| `api_keys` | Shared Platform | no | none |
| `compliance_exports` | Shared Platform | no | none |
| `escalation_rules` | Shared Platform | no | none |
| `feature_flags` | Shared Platform | no | none |
| `feature_flag_overrides` | Shared Platform | no | none |
| `legal_holds` | Shared Platform | no | none |
| `notification_channels` | Shared Platform | no | `tenant_notification_rules` |
| `email_delivery_logs` | Shared Platform | no | `notification_deliveries` |
| `support_ticket_messages` | Shared Platform | no | `support_ticket_comments` |
| `support_ticket_internal_notes` | Shared Platform | no | `support_ticket_comments` (internal flag) |
| `support_ticket_events` | Shared Platform | no | none |
| `payment_methods` | Shared Platform | no | none |
| `webhook_event_queue` | Shared Platform | no | none |
| `plan_features` | Shared Platform | no | none |
| `subscription_plan_price_history` | Shared Platform | no | none |
| `tenant_module_entitlements` | Shared Platform | no | none |
| `tenant_subscription_events` | Shared Platform | no | none |
| `billing_snapshots` | Shared Platform | no | none |
| `tenant_provisioning_validation_results` | Shared Platform | no | none |
| `rate_limit_rules` | Shared Platform | no | `rate_limit_settings` |
| `retention_policies` | Shared Platform | no | none |
| `scheduled_tasks` | Shared Platform | no | none |
| `signalr_connections` | Shared Platform | no | none |
| `sso_providers` | Shared Platform | no | none |
| `system_settings` | Shared Platform | no | none |
| `tenant_branding` | Shared Platform | no | none |
| `user_preferences` | Shared Platform | no | none |
| `webhook_endpoints` | Shared Platform | no | none |
| `webhook_deliveries` | Shared Platform | no | none |
| `platform_alerts` | Developer Platform | no | none |
| `demo_profiles` | Developer Platform Extensions | no | none |
| `demo_profile_modules` | Developer Platform Extensions | no | none |
| `demo_profile_upgrade_options` | Developer Platform Extensions | no | none |
| `demo_access_requests` | Developer Platform Extensions | no | none |
| `subscription_plan_modules` | Developer Platform Extensions | no | none |
| `subscription_plan_resource_addons` | Developer Platform Extensions | no | none |
| `subscription_plan_price_brackets` | Developer Platform Extensions | no | none |

## Infrastructure (planned definitions)

#### `countries`

Global reference list of countries (ISO codes, phone codes, currencies) used for nationality, statutory context, and holiday lookups.

| Column          | Type           | Notes              |
| :-------------- | :------------- | :----------------- |
| `id`            | `uuid`         | PK                 |
| `name`          | `varchar(100)` |                    |
| `code`          | `varchar(3)`   | ISO 3166-1 alpha-3 |
| `phone_code`    | `varchar(10)`  |                    |
| `currency_code` | `varchar(3)`   |                    |
|                 |                |                    |

#### `work_modes`

Global seeded reference values for employee work mode.

Columns:
- `id` uuid PK
- `code` varchar(50) unique, e.g. `onsite`, `remote`, `hybrid`
- `name` varchar(100)
- `description` text nullable
- `sort_order` integer
- `is_active` boolean
- `created_at` timestamptz
- `updated_at` timestamptz nullable

Rules:
- These tables are global seeded reference data.
- They do not have tenant_id.
- Tenant-specific customization is not part of this decision.
- Business tables may store the stable code value as varchar and validate against these seeded references at application/service boundary.
- Do not add job_levels. Position is the canonical seat/job model.

## Auth & Security (planned definitions)

#### `mfa_recovery_codes`

One-time-use backup codes, stored as BCrypt hashes.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `user_id` | `uuid` | FK -> users |
| `code_hash` | `varchar(255)` | BCrypt hash of the recovery code |
| `used_at` | `timestamptz` | Nullable - set when the code is consumed |
| `created_at` | `timestamptz` |  |

## Core HR (planned definitions)

#### `employee_custom_fields`

Tenant-defined extra fields on the employee profile without schema changes.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` |  |
| `employee_id` | `uuid` | FK -> employees |
| `field_name` | `varchar(100)` |  |
| `field_value` | `text` |  |
| `field_type` | `varchar(20)` | `text`, `number`, `date`, `boolean`, `select` |

#### `employee_lifecycle_events`

Timeline of employment events (hired, promoted, transferred, salary change, terminated...) that builds the employee's history view.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` |  |
| `employee_id` | `uuid` | FK -> employees |
| `event_type` | `varchar(30)` | `hired`, `promoted`, `transferred`, `salary_change`, `suspended`, `terminated`, `resigned` |
| `event_date` | `date` |  |
| `details_json` | `jsonb` | Event-specific data |
| `performed_by_id` | `uuid` | FK -> users |
| `created_at` | `timestamptz` |  |

#### `employee_work_history`

Previous employment (before joining this company) captured on the employee profile.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` |  |
| `employee_id` | `uuid` | FK -> employees |
| `company_name` | `varchar(200)` |  |
| `start_date` | `date` |  |
| `end_date` | `date` |  |
| `reason_for_leaving` | `varchar(255)` |  |

#### `employee_assignment_history`

Effective-dated assignment history for department and position snapshots.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` | FK -> tenants |
| `employee_id` | `uuid` | FK -> employees |
| `department_id` | `uuid` | FK -> departments, nullable |
| `position_id` | `uuid` | FK -> positions, nullable |
| `effective_from` | `date` | Start date for this assignment |
| `effective_to` | `date` | Nullable. Null means current open assignment |

#### `employee_transfers`

Lightweight request record for employee transfer (not a Workflow Engine instance).

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` | FK -> tenants |
| `employee_id` | `uuid` | FK -> employees |
| `from_department_id` | `uuid` | nullable |
| `to_department_id` | `uuid` | nullable |
| `from_position_id` | `uuid` | nullable |
| `to_position_id` | `uuid` | nullable |
| `effective_date` | `date` | When approved transfer becomes active |
| `status` | `varchar(30)` | `Pending`, `Approved`, `Rejected`, `Cancelled`, `Applied` |
| `reason` | `varchar(500)` | Business reason |
| `requested_by_id` | `uuid` | FK -> users |
| `approved_by_id` | `uuid` | FK -> users, nullable |

## Time Off (planned definitions)

#### `time_off_types`

Tenant catalog of leave types (Annual, Sick, Maternity...) and whether each is paid or needs a supporting document.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` | FK -> tenants |
| `name` | `varchar(50)` | e.g., Annual, Sick, Maternity |
| `code` | `varchar(30)` | Unique per tenant where implemented |
| `description` | `text` | Nullable |
| `is_paid` | `boolean` | Type-level classification if supported |
| `requires_document` | `boolean` | Whether supporting document is required |
| `is_active` | `boolean` | |
| `created_at` | `timestamptz` | |

#### `time_off_policies`

Policy header per Company with effective dating; per-type rules and assignment scope hang off it as child tables.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` | FK -> tenants |
| `legal_entity_id` | `uuid` | FK -> legal_entities; derived from the selected Company context in the topbar |
| `name` | `varchar(100)` | |
| `country_id` | `uuid` | Nullable statutory context |
| `is_active` | `boolean` | Active within the selected Company context |
| `effective_from` | `date` | |
| `effective_to` | `date` | Nullable; closes the old policy when a replacement starts |
| `created_at` | `timestamptz` | |

#### `time_off_policy_rules`

Per-time-off-type entitlement, accrual, carry-forward, and request limits inside a policy (all amounts in minutes).

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` | |
| `policy_id` | `uuid` | FK -> time_off_policies |
| `time_off_type_id` | `uuid` | FK -> time_off_types |
| `entitlement_minutes` | `int` | Annual entitlement in minutes. Admin enters hours/minutes in UI |
| `accrual_method` | `varchar(20)` | `yearly`, `monthly`, `prorated` as supported |
| `proration_method` | `varchar(20)` | `calendar_days`, `working_days` as supported |
| `carry_forward_allowed` | `boolean` | |
| `carry_forward_limit_minutes` | `int` | Nullable |
| `carry_forward_expiry` | `varchar(50)` | Nullable policy period/month/date expression |
| `rollover_period` | `varchar(20)` | `monthly`, `yearly`, or `policy_period` |
| `minimum_request_minutes` | `int` | Nullable |
| `max_consecutive_minutes` | `int` | Nullable; unlimited when null |
| `notice_period_days` | `int` | Nullable |
| `created_at` | `timestamptz` | |

#### `time_off_policy_assignments`

Date-effective scope of a policy: company default, department, position, or employee override (most specific wins at resolution).

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` | |
| `policy_id` | `uuid` | FK -> time_off_policies |
| `scope_type` | `varchar(30)` | `legal_entity_default`, `department`, `position`, or `employee_override` |
| `scope_id` | `uuid` | Nullable only for `legal_entity_default` |
| `effective_from` | `date` | Date-effective assignment start |
| `effective_to` | `date` | Nullable |
| `created_at` | `timestamptz` | |

#### `time_off_entitlements`

Materialized per-employee, per-type, per-period leave balance (entitled/used/pending/carried-forward/available, all in minutes).

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` | |
| `legal_entity_id` | `uuid` | FK -> legal_entities |
| `employee_id` | `uuid` | FK -> employees |
| `time_off_type_id` | `uuid` | FK -> time_off_types |
| `period_year` | `int` | Or policy period key |
| `policy_id` | `uuid` | FK -> time_off_policies |
| `entitlement_minutes` | `int` | Canonical entitlement balance in minutes |
| `used_minutes` | `int` | Updated on approval or late deduction |
| `pending_minutes` | `int` | Pending requests when stored |
| `carried_forward_minutes` | `int` | From previous policy period |
| `available_minutes` | `int` | Computed or stored as implemented |

#### `time_off_requests`

Employee leave requests and their approval lifecycle, storing the canonical requested duration and the deduction captured at approval time.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` | |
| `employee_id` | `uuid` | FK -> employees |
| `time_off_type_id` | `uuid` | FK -> time_off_types |
| `start_date` | `date` | |
| `end_date` | `date` | |
| `start_time` | `time` | Nullable; used when the user specifies exact start time |
| `end_time` | `time` | Nullable; used when the user specifies exact end time |
| `request_duration_minutes` | `int` | Required; canonical requested Time Off duration in minutes |
| `deduction_minutes` | `int` | Actual approved deduction in minutes; captured at approval time |
| `reason` | `text` | |
| `status` | `varchar(20)` | `pending`, `approved`, `rejected`, `cancelled` |
| `assigned_approver_id` | `uuid` | Nullable FK -> users; required while a normally routed request is pending |
| `approved_by_id` | `uuid` | FK -> users |
| `approved_at` | `timestamptz` | |
| `rejected_by_id` | `uuid` | Nullable FK -> users |
| `rejected_at` | `timestamptz` | Nullable |
| `rejection_reason` | `text` | Nullable; required when status becomes `rejected` |
| `cancellation_type` | `varchar(20)` | Nullable; `requester` or `expired` |
| `cancelled_by_user_id` | `uuid` | Nullable FK -> users; requester for manual cancellation, null for expiration |
| `cancellation_reason` | `text` | Nullable; required when status becomes `cancelled` |
| `cancelled_at` | `timestamptz` | Nullable |
| `conflict_snapshot_json` | `jsonb` | Calendar conflicts at submission time |
| `document_file_id` | `uuid` | FK -> file_records, nullable |
| `created_at` | `timestamptz` | |

Phase 1 stores the single assigned approval owner and terminal decision directly on `time_off_requests`. Inbox presentation uses actionable `notifications`; no generic approval/action or Inbox-item table is created. Request-more-information conversations are deferred to Phase 2 Workflow/Chat case conversations.

**Cancellation rules:** Only the employee who owns the request may manually cancel it. A pending request may be cancelled by its requester. An approved request may be cancelled by its requester only before the leave starts; the captured deduction is restored once in the same transaction. A recurring application job automatically cancels a request that is still pending after its complete requested period has elapsed in the applicable Company/legal-entity timezone. Automatic expiration uses `cancellation_type = 'expired'` and `cancelled_by_user_id = null`.

#### `time_off_balances_audit`

Immutable ledger of every balance mutation (accrual, deduction, carry-forward, forfeiture, adjustment, late deduction) - the audit trail behind every entitlement number.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` | |
| `employee_id` | `uuid` | FK -> employees |
| `time_off_type_id` | `uuid` | FK -> time_off_types |
| `policy_id` | `uuid` | FK -> time_off_policies, nullable for manual adjustments |
| `entitlement_id` | `uuid` | FK -> time_off_entitlements, nullable |
| `time_off_request_id` | `uuid` | FK -> time_off_requests, nullable |
| `attendance_record_id` | `uuid` | FK -> attendance_records, nullable; populated for late-arrival deductions |
| `change_type` | `varchar(20)` | `accrual`, `deduction`, `carry_forward`, `forfeiture`, `adjustment`, `late_deduction` |
| `minutes_changed` | `int` | Positive or negative |
| `balance_after_minutes` | `int` | Balance after mutation |
| `source` | `varchar(30)` | `time_off`, `time_attendance`, `manual`, `system` |
| `calculation_snapshot_json` | `jsonb` | Nullable; stores bracket calculation details for late deductions |
| `reason` | `varchar(255)` | |
| `created_by_id` | `uuid` | FK -> users, nullable for system jobs |
| `created_at` | `timestamptz` | |

## Configuration (planned definitions)

#### `tenant_settings`

Tenant-wide operational defaults: timezone, work week, work hours, privacy mode, and data retention settings.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` | FK -> tenants, UNIQUE |
| `timezone` | `varchar(50)` | Default timezone |
| `date_format` | `varchar(20)` |  |
| `currency_code` | `varchar(3)` |  |
| `work_week_days_json` | `jsonb` | e.g., `[1,2,3,4,5]` |
| `work_hours_start` | `time` |  |
| `work_hours_end` | `time` |  |
| `privacy_mode` | `varchar(20)` | `full_transparency`, `partial`, `covert` |
| `data_retention_days_json` | `jsonb` | Per-data-type retention settings |
| `settings_json` | `jsonb` | Extensible settings |
| `updated_at` | `timestamptz` |  |

#### `monitoring_alert_policy`

Tenant-level Monitoring Policy controlling how monitoring alert recipients are resolved. One row per tenant.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` | FK -> tenants, UNIQUE |
| `monitoring_alert_recipient_resolver` | `varchar(50)` | `management_coverage_availability_chain` (default) or `reporting_manager` |
| `monitoring_alert_wait_for_scheduled_recipient_grace_minutes` | `int` | Minutes to wait for a scheduled recipient before skipping (default: 15) |
| `monitoring_alert_fallback_to_management_coverage_chain` | `boolean` | Fallback when `reporting_manager` resolver's manager is unavailable (default: true) |
| `monitoring_alert_unresolved_routing_action` | `varchar(30)` | `create_routing_issue` (default) or `leave_unassigned` |
| `created_at` | `timestamptz` | |
| `updated_at` | `timestamptz` | |

#### `app_allowlists`

Which applications are allowed or not allowed during work time, per tenant/role/employee scope; the ingest processor matches against `process_name` to flag violations.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` | FK -> tenants |
| `scope_type` | `varchar(20)` | `tenant`, `role`, `employee` |
| `scope_id` | `uuid` | Null for tenant, role_id for role, employee_id for employee |
| `application_name` | `varchar(200)` | e.g., "Microsoft Teams", "Visual Studio Code" |
| `process_name` | `varchar(100)` | e.g., "ms-teams.exe" - authoritative matching key |
| `category` | `varchar(50)` | `browser`, `communication`, `development`, `office`, `design`, `productivity`, `other` |
| `is_allowed` | `boolean` | True = allowed during work, False = not allowed |
| `source` | `varchar(20)` | `global_catalog`, `tenant_observed`, `manual` |
| `global_catalog_id` | `uuid` | Nullable FK -> global_app_catalog (if sourced from catalog) |
| `set_by_id` | `uuid` | FK -> users (who configured this) |
| `created_at` | `timestamptz` |  |
| `updated_at` | `timestamptz` |  |

**Unique:** `(tenant_id, scope_type, COALESCE(scope_id, uuid_nil), process_name)`

#### `app_allowlist_audit`

Change history (create/update/delete with before/after snapshots) for allowlist entries.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` | FK -> tenants |
| `allowlist_id` | `uuid` | FK -> app_allowlists |
| `action` | `varchar(20)` | `created`, `updated`, `deleted` |
| `changed_by_id` | `uuid` | FK -> users |
| `old_value_json` | `jsonb` | Previous state |
| `new_value_json` | `jsonb` | New state |
| `changed_at` | `timestamptz` |  |

#### `observed_applications`

Auto-populated by the ingest processor whenever an app is seen on an employee device.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` | FK -> tenants |
| `application_name` | `varchar(200)` | Display name reported by agent (e.g., "Google Chrome") |
| `process_name` | `varchar(100)` | Windows exe name (e.g., "chrome.exe") - deduplication key |
| `global_catalog_id` | `uuid` | Auto-linked FK -> global_app_catalog when process_name matches (nullable) |
| `first_seen_at` | `timestamptz` | When this app was first detected for this tenant |
| `last_seen_at` | `timestamptz` | Updated on every ingest that contains this app |
| `employee_count` | `int` | Unique employees who ran this app |
| `total_seconds_observed` | `bigint` | Cumulative usage time across all employees |
| `status` | `varchar(20)` | `pending` / `added_to_allowlist` / `dismissed` |

**Unique:** `(tenant_id, process_name)`

#### `employee_work_location_settings`

Resolved per-employee work mode and work-location-verification behavior (grace period, photo challenge on mismatch).

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` | FK -> tenants |
| `employee_id` | `uuid` | FK -> employees |
| `work_mode` | `varchar(30)` | `onsite`, `remote`, `hybrid`, `field` |
| `work_location_verification_enabled` | `boolean` | Employee-level resolved setting |
| `grace_period_minutes` | `int` | Nullable override |
| `photo_challenge_on_mismatch` | `boolean` | Default true when enforcement is enabled |
| `set_by_id` | `uuid` | FK -> users |
| `created_at` | `timestamptz` |  |
| `updated_at` | `timestamptz` |  |

#### `employee_remote_work_profiles`

Approved remote work location profile captured from the employee's first approved remote clock-in.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` | FK -> tenants |
| `employee_id` | `uuid` | FK -> employees |
| `status` | `varchar(20)` | `pending_capture`, `active`, `archived`, `rejected` |
| `captured_at` | `timestamptz` | When profile was captured |
| `public_ip` | `inet` | Nullable; IP may change by ISP |
| `wifi_ssid` | `varchar(255)` | Nullable |
| `wifi_bssid_hash` | `varchar(100)` | Nullable |
| `gateway_mac_hash` | `varchar(100)` | Nullable |
| `vpn_detected` | `boolean` | Default false |
| `coarse_location_json` | `jsonb` | Nullable; permission-based only |
| `verification_record_id` | `uuid` | FK -> verification_records |
| `approved_by_id` | `uuid` | Nullable FK -> users |
| `created_at` | `timestamptz` |  |
| `archived_at` | `timestamptz` | Nullable |

**Unique:** `(tenant_id, employee_id) WHERE status = 'active'`

#### `remote_work_location_change_requests`

Employee requests to replace their approved remote work location profile, routed to one eligible coverage owner for approval.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` | FK -> tenants |
| `employee_id` | `uuid` | FK -> employees |
| `current_profile_id` | `uuid` | Nullable FK -> employee_remote_work_profiles |
| `reason` | `text` | Employee-provided reason |
| `status` | `varchar(20)` | `pending`, `approved`, `rejected`, `captured`, `expired` |
| `requested_at` | `timestamptz` |  |
| `reviewed_by_id` | `uuid` | Nullable FK -> users |
| `reviewed_at` | `timestamptz` | Nullable |
| `review_comment` | `text` | Nullable |
| `new_profile_id` | `uuid` | Nullable FK -> employee_remote_work_profiles |

## Activity Monitoring (planned definitions)

#### `application_categories`

Tenant pattern rules that classify applications into categories and productive/non-productive for usage reporting.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` | FK -> tenants |
| `application_name_pattern` | `varchar(255)` | Glob pattern (e.g., `*chrome*`) |
| `category` | `varchar(100)` | e.g., "Browser", "IDE", "Communication" |
| `is_productive` | `boolean` | Nullable |
| `created_by_id` | `uuid` | FK -> users |
| `created_at` | `timestamptz` |  |

#### `application_usage`

Per-application time usage per employee per day (window titles stored only as SHA-256 hashes), including allowlist verdicts.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` | FK -> tenants |
| `employee_id` | `uuid` | FK -> employees |
| `date` | `date` |  |
| `application_name` | `varchar(255)` | e.g., "Google Chrome" |
| `process_name` | `varchar(100)` | e.g., `chrome.exe` - authoritative matching key |
| `application_category` | `varchar(100)` | FK-like to `application_categories` |
| `window_title_hash` | `varchar(64)` | SHA-256 hash (privacy - never store raw title) |
| `total_seconds` | `int` | Time spent |
| `is_productive` | `boolean` | Nullable - from `application_categories` |
| `is_allowed` | `boolean` | Nullable - from resolved app allowlist. `false` = violation logged |
| `app_category_type` | `varchar(20)` | `productive`, `communication`, `meeting`, `personal`, `unknown` |

#### `device_tracking`

Daily laptop vs estimated-mobile usage split per employee, derived from gap analysis.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` | FK -> tenants |
| `employee_id` | `uuid` | FK -> employees |
| `date` | `date` |  |
| `laptop_active_minutes` | `int` |  |
| `estimated_mobile_minutes` | `int` | Estimated from gap analysis |
| `laptop_percentage` | `decimal(5,2)` |  |
| `detection_method` | `varchar(30)` | `agent`, `manual` |

#### `meeting_sessions`

Detected meeting sessions per employee (platform, duration, camera/mic activity) so meeting time is separated from idle time.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` | FK -> tenants |
| `employee_id` | `uuid` | FK -> employees |
| `meeting_start` | `timestamptz` |  |
| `meeting_end` | `timestamptz` |  |
| `platform` | `varchar(20)` | Phase 1 process-detectable values: `teams`, `zoom`, `other` |
| `duration_minutes` | `int` | Computed |
| `had_camera_on` | `boolean` | Detected via process inspection |
| `had_mic_activity` | `boolean` | Detected via audio device usage |

## Discrepancy Engine (planned definitions)

#### `discrepancy_events`

Daily discrepancy detection results - HR active time vs Work Management task time vs calendar-explained time. Written by `DiscrepancyEngineJob` (daily 10:30 PM).

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` | FK -> tenants |
| `employee_id` | `uuid` | FK -> employees |
| `date` | `date` | |
| `hr_active_minutes` | `int` | Ground truth from `activity_daily_summary` |
| `work_management_logged_minutes` | `int` | Aggregated from `work_management_daily_time_logs.total_logged_minutes` |
| `calendar_minutes` | `int` | Explained time from actual `calendar_events` rows |
| `unaccounted_minutes` | `int` | Computed: `hr_active - work_management_logged - calendar`. Negative = under-reporter |
| `severity` | `varchar(20)` | `none`, `low`, `high`, `critical` - based on tenant threshold config |
| `threshold_minutes` | `int` | Tenant-configured acceptable gap (default 60 min) |
| `notified_owner` | `boolean` | Whether the assigned reviewer or coverage owner was alerted |
| `notified_at` | `timestamptz` | Nullable |
| `created_at` | `timestamptz` | |
| `z_score` | `decimal(8,2)` | Nullable. How many stddevs above baseline |
| `baseline_avg_minutes` | `decimal(8,2)` | Nullable. Employee's 30-day avg at time of computation |
| `baseline_stddev_minutes` | `decimal(8,2)` | Nullable. Employee's 30-day stddev at time of computation |
| `severity_method` | `varchar(20)` | `absolute` (new employee, < 5 samples) or `baseline_relative` |

#### `work_management_daily_time_logs`

Work Management-submitted task time per employee per day; upserted (re-submission for same employee + date overwrites).

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` | FK -> tenants |
| `employee_id` | `uuid` | FK -> employees |
| `date` | `date` | |
| `total_logged_minutes` | `int` | Aggregated from all task log entries for this day |
| `active_task_at` | `timestamptz` | Most recent active task timestamp (nullable - real-time context) |
| `created_at` | `timestamptz` | |
| `updated_at` | `timestamptz` | |

**Unique:** `(tenant_id, employee_id, date)`

#### `employee_discrepancy_baselines`

Rolling per-employee statistical baseline for discrepancy severity; computed daily; needs >= 5 samples.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` | FK -> tenants |
| `employee_id` | `uuid` | FK -> employees |
| `computed_at` | `date` | The date this baseline was computed for |
| `window_days` | `int` | Rolling window (default 30) |
| `avg_unaccounted_minutes` | `decimal(8,2)` | Rolling average of unaccounted gap |
| `stddev_unaccounted_minutes` | `decimal(8,2)` | Rolling stddev of unaccounted gap |
| `sample_count` | `int` | Days with data in the window (< 5 -> not used) |
| `created_at` | `timestamptz` | |
| `updated_at` | `timestamptz` | |

**Unique:** `(tenant_id, employee_id, computed_at)`

## Time & Attendance (planned definitions)

#### `device_sessions`

Active/idle periods per registered device, used as evidence when computing presence and activity rates.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` | FK -> tenants |
| `employee_id` | `uuid` | FK -> employees |
| `device_id` | `uuid` | FK -> registered_agents |
| `session_start` | `timestamptz` | When active period began |
| `session_end` | `timestamptz` | When active period ended (null if ongoing) |
| `active_minutes` | `int` | Minutes with input activity |
| `idle_minutes` | `int` | Minutes without input |
| `active_percentage` | `decimal(5,2)` | `active / (active + idle) * 100` |

#### `work_schedules`

Work schedule header; per-day pattern lives in `work_schedule_days`.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` | FK -> tenants |
| `legal_entity_id` | `uuid` | FK -> legal_entities; selected topbar Company context |
| `name` | `varchar(100)` | Schedule title |
| `country_code` | `char(2)` | Nullable; holiday source only. Does not define schedule timezone |
| `pull_public_holidays` | `boolean` | True to pull public holidays from country_code |
| `timezone` | `varchar(50)` | IANA timezone. Defaults to `legal_entities.timezone`; all `work_schedule_days` times interpreted in this timezone |
| `default_for_new_employee` | `boolean` | Default assignment behavior for new employees in the selected company context |
| `is_active` | `boolean` |  |
| `created_at` | `timestamptz` |  |
| `updated_at` | `timestamptz` |  |

#### `work_schedule_days`

Per-day work pattern; exactly 7 rows per schedule (day_of_week 1-7).

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` | FK -> tenants |
| `work_schedule_id` | `uuid` | FK -> work_schedules |
| `day_of_week` | `smallint` | 1=Monday ... 7=Sunday |
| `is_working_day` | `boolean` | False for off days |
| `work_time_type` | `varchar(20)` | `fixed` or `flexible`; null when is_working_day = false |
| `start_time` | `time` | Nullable; required when work_time_type = fixed |
| `end_time` | `time` | Nullable; required when work_time_type = fixed |
| `required_work_minutes` | `int` | Nullable; required when work_time_type = flexible |
| `break_type` | `varchar(20)` | `none`, `fixed`, or `flexible`; null when is_working_day = false |
| `break_start_time` | `time` | Nullable; required when break_type = fixed |
| `break_end_time` | `time` | Nullable; required when break_type = fixed |
| `break_duration_minutes` | `int` | Nullable; required when break_type = flexible |
| `expected_work_area` | `varchar(10)` | Nullable; `onsite`, `remote`, `either`, `field` |
| `is_overnight` | `boolean` | True if end_time < start_time (shift crosses midnight) |
| `created_at` | `timestamptz` |  |
| `updated_at` | `timestamptz` |  |

#### `work_schedule_holidays`

Per-schedule holiday selections (from country `public_holidays` or manually added).

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` | FK -> tenants |
| `work_schedule_id` | `uuid` | FK -> work_schedules |
| `public_holiday_id` | `uuid` | Nullable FK -> public_holidays. Populated when `source` = `country_public_holiday` |
| `date` | `date` | Holiday date |
| `name` | `varchar(100)` | Holiday name |
| `source` | `varchar(30)` | `country_public_holiday` or `manual` |
| `created_by_id` | `uuid` | FK -> users |
| `created_at` | `timestamptz` | |

#### `schedule_assignments`

Date-effective assignment of a work schedule to company, department, position, or employee override.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` | FK -> tenants |
| `legal_entity_id` | `uuid` | FK -> legal_entities; selected topbar Company context |
| `work_schedule_id` | `uuid` | FK -> work_schedules |
| `assignment_type` | `varchar(30)` | `full_company`, `department`, `position`, `employee` |
| `department_id` | `uuid` | Nullable FK -> departments; required for department assignment |
| `position_id` | `uuid` | Nullable FK -> positions; required for position assignment |
| `employee_id` | `uuid` | Nullable FK -> employees; required for employee override |
| `effective_from` | `date` |  |
| `effective_to` | `date` | Nullable - null means currently active |
| `is_default_for_new_employee` | `boolean` | Applies only where marked as the selected company default |
| `created_by_id` | `uuid` | FK -> users |
| `created_at` | `timestamptz` |  |

#### `public_holidays`

Country-level (or tenant-overridden) holiday dates that feed per-schedule holiday selection and the Calendar.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` | FK -> tenants (nullable - null means country-default) |
| `country_id` | `uuid` | FK -> countries |
| `date` | `date` |  |
| `name` | `varchar(100)` | e.g., "National Day" |
| `is_mandatory` | `boolean` | False allows tenant-level override |

#### `shifts`

Named shift definitions - reusable building blocks of schedules.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` | FK -> tenants |
| `name` | `varchar(100)` | e.g., "Morning Shift", "Night Shift" |
| `start_time` | `time` | e.g., `09:00` |
| `end_time` | `time` | e.g., `18:00` |
| `break_minutes` | `int` | Expected total break duration |
| `is_overnight` | `boolean` | True if end_time < start_time |
| `is_active` | `boolean` |  |
| `created_at` | `timestamptz` |  |

#### `shift_assignments`

Maps an employee to a specific shift for a specific date.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` | FK -> tenants |
| `employee_id` | `uuid` | FK -> employees |
| `shift_id` | `uuid` | FK -> shifts |
| `date` | `date` |  |
| `expected_work_area` | `varchar(10)` | Nullable override: `onsite`, `remote`, `either`, `field` |
| `is_override` | `boolean` | True if manually overriding the employee's default schedule |
| `created_at` | `timestamptz` |  |

#### `roster_periods`

A planning window for shift rosters (e.g., a week or fortnight).

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` | FK -> tenants |
| `name` | `varchar(100)` | e.g., "Week 15 - Apr 7-13" |
| `start_date` | `date` |  |
| `end_date` | `date` |  |
| `status` | `varchar(20)` | `draft`, `published`, `locked` |
| `created_by_id` | `uuid` | FK -> users |
| `created_at` | `timestamptz` |  |

#### `roster_entries`

An employee's placement within a roster period.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` | FK -> tenants |
| `roster_period_id` | `uuid` | FK -> roster_periods |
| `employee_id` | `uuid` | FK -> employees |
| `shift_id` | `uuid` | FK -> shifts |
| `date` | `date` |  |
| `expected_work_area` | `varchar(10)` | Nullable override: `onsite`, `remote`, `either`, `field` |

#### `biometric_outage_fallbacks`

Temporary website/tray attendance fallback windows for verified biometric-device outages.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` | FK -> tenants |
| `legal_entity_id` | `uuid` | FK -> legal_entities; selected Company context |
| `scope_type` | `varchar(30)` | `full_company`, `department`, `employee` |
| `department_ids` | `uuid[]` | Required for department scope |
| `employee_ids` | `uuid[]` | Required for employee scope |
| `affected_device_id` | `uuid` | Nullable; registered device with verified outage |
| `starts_at` | `timestamptz` | Fallback start date/time |
| `ends_at` | `timestamptz` | Fallback end date/time |
| `status` | `varchar(20)` | `scheduled`, `active`, `resolved`, `expired` |
| `reason` | `text` | Verified outage reason |
| `created_by_id` | `uuid` | FK -> users |
| `resolved_by_id` | `uuid` | Nullable FK -> users |
| `resolved_at` | `timestamptz` | Nullable; early resolution time |

**Foreign Keys:** `tenant_id` -> tenants, `legal_entity_id` -> legal_entities, `affected_device_id` -> biometric_devices, `created_by_id`, `resolved_by_id` -> users

**Validation:** `ends_at` must be later than `starts_at`; scope targets must belong to the selected Company; `status = resolved` requires `resolved_by_id` and `resolved_at`; and scheduled/active windows must not overlap for the same effective Company/scope targets and affected device.

## Identity Verification (planned definitions)

#### `verification_policies`

Tenant policy for when and how photo identity verification is required (clock-in/out photos, on-demand capture, match threshold, enrollment mode).

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` | FK -> tenants, UNIQUE |
| `require_photo_clock_in` | `boolean` | Require camera photo at app/tray clock-in |
| `require_photo_clock_out` | `boolean` | Require camera photo at app/tray clock-out |
| `camera_photo_verification_enabled` | `boolean` | Allows authorized on-demand camera photo capture |
| `absence_photo_capture_enabled` | `boolean` | Camera photo capture on absence deviation |
| `photo_capture_context_scope` | `varchar(20)` | `remote_only`, `onsite_only`, `remote_and_onsite`, `disabled` |
| `match_threshold` | `decimal(5,2)` | Minimum confidence score to pass (default 80.0) |
| `reference_enrollment_mode` | `varchar(30)` | `manual_review` or `trusted_sso_auto_approve` |
| `block_monitoring_until_reference_approved` | `boolean` | If true, agent collection waits for approved reference |
| `is_active` | `boolean` | Master toggle |
| `created_at` | `timestamptz` |  |
| `updated_at` | `timestamptz` |  |

#### `verification_records`

One row per identity verification attempt/challenge (photo or biometric) with its confidence, result, challenge timing, and reviewer decision.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` | FK -> tenants |
| `employee_id` | `uuid` | FK -> employees |
| `verified_at` | `timestamptz` | When verification occurred |
| `method` | `varchar(20)` | `photo`, `biometric`, `on_demand_photo` |
| `match_confidence` | `decimal(5,2)` | 0-100 confidence score |
| `status` | `varchar(20)` | `pending_review`, `verified`, `failed`, `skipped`, `expired` |
| `agent_id` | `uuid` | Nullable FK -> registered_agents; set for WorkPulse/desktop-agent photo verification |
| `biometric_device_id` | `uuid` | Nullable FK -> biometric_devices; set for physical terminal/device verification |
| `failure_reason` | `varchar(255)` | Nullable - why verification failed |
| `trigger` | `varchar(20)` | `on_demand`, `clock_in`, `clock_out`, `absence_detected`, `biometric_scan` |
| `requested_by_id` | `uuid` | Nullable FK -> users (who requested, for on-demand captures) |
| `alert_id` | `uuid` | Nullable - linked alert/notification ID |
| `requested_at` | `timestamptz` | Nullable - when backend creates the photo challenge |
| `delivered_at` | `timestamptz` | Nullable - when agent receives the command |
| `submitted_at` | `timestamptz` | Nullable - when employee submits/captures the photo |
| `expires_at` | `timestamptz` | Nullable - challenge expiry time |
| `response_duration_seconds` | `int` | Nullable - `submitted_at - requested_at` |
| `reviewed_by_id` | `uuid` | Nullable FK -> users - reviewer who assessed the result |
| `reviewed_at` | `timestamptz` | Nullable - when reviewer assessed the result |
| `review_status` | `varchar(20)` | Nullable - `pending`, `confirmed_mismatch`, `dismissed_false_positive` |
| `created_at` | `timestamptz` |  |

#### `verification_evidence_assets`

Camera/photo evidence for identity verification, presence, or attendance workflows (never in `entity_assets`).

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` | FK -> tenants |
| `employee_id` | `uuid` | FK -> employees |
| `verification_record_id` | `uuid` | Nullable FK -> verification_records |
| `presence_session_id` | `uuid` | Nullable FK -> presence_sessions |
| `attendance_event_id` | `uuid` | Nullable attendance event/source ID |
| `biometric_event_id` | `uuid` | Nullable FK -> biometric_events |
| `file_record_id` | `uuid` | FK -> file_records |
| `evidence_type` | `varchar(40)` | `identity_verification_photo`, `clock_in_photo`, `clock_out_photo`, `verification_failure_photo` |
| `trigger_type` | `varchar(20)` | `on_demand`, `clock_in`, `clock_out`, `absence_detected` |
| `captured_at` | `timestamptz` | When the evidence was captured |
| `agent_id` | `uuid` | Nullable FK -> registered_agents when evidence came from WorkPulse/desktop agent |
| `biometric_device_id` | `uuid` | Nullable FK -> biometric_devices when evidence came from a physical terminal/gateway |
| `retention_policy_id` | `uuid` | Nullable FK -> retention_policies |
| `legal_hold_id` | `uuid` | Nullable FK -> legal_holds |
| `metadata` | `jsonb` | Safe non-secret metadata |
| `created_at` | `timestamptz` |  |

#### `verification_reference_photos`

Trusted employee reference images used for future photo comparisons.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` | FK -> tenants |
| `employee_id` | `uuid` | FK -> employees |
| `photo_file_id` | `uuid` | FK -> file_records |
| `source` | `varchar(30)` | `agent_first_sign_in`, `hr_verified_profile`, `admin_upload` |
| `status` | `varchar(20)` | `pending_review`, `approved`, `rejected`, `replaced`, `revoked` |
| `captured_device_id` | `uuid` | Nullable FK -> registered_agents |
| `captured_at` | `timestamptz` | When the reference candidate was captured |
| `reviewed_by_id` | `uuid` | Nullable FK -> users |
| `reviewed_at` | `timestamptz` | Nullable |
| `review_comment` | `varchar(255)` | Nullable |
| `legal_acceptance_record_id` | `uuid` | FK -> legal_acceptance_records for photo/biometric notice or consent |
| `is_active` | `boolean` | Only one approved active reference per employee |
| `created_at` | `timestamptz` |  |

**Unique:** `(tenant_id, employee_id) WHERE is_active = true`

#### `biometric_devices`

Canonical table for physical attendance/biometric terminals (face, fingerprint, RFID/card, PIN, kiosk).

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` | FK -> tenants |
| `legal_entity_id` | `uuid` | FK -> legal_entities; required policy boundary for the device |
| `device_code` | `varchar(50)` | Unique device/terminal code within the tenant |
| `device_name` | `varchar(100)` | Human-readable name |
| `vendor` | `varchar(100)` | e.g. ZKTeco, Suprema, Hikvision, Anviz, ESSL, Matrix |
| `model` | `varchar(100)` | Device model |
| `connection_method` | `varchar(30)` | `direct_webhook`, `vendor_middleware`, `local_gateway`, `polling_api`, `manual_import` |
| `webhook_url` | `varchar(500)` | Nullable callback URL for push-style integrations |
| `vendor_middleware_url` | `varchar(500)` | Nullable local/vendor middleware or gateway URL |
| `external_device_ref` | `varchar(100)` | Vendor device identifier used by middleware, gateway, or import files |
| `api_key_encrypted` | `bytea` | HMAC/API key; encrypted at rest via `IEncryptionService` |
| `supported_auth_methods` | `jsonb` | Backend-normalized capabilities, e.g. `face`, `fingerprint`, `rfid_card`, `pin` |
| `enabled_auth_methods` | `jsonb` | Tenant-enabled punch methods for this device |
| `status` | `varchar(20)` | `active`, `offline`, `maintenance`, `disabled` |
| `last_heartbeat_at` | `timestamptz` |  |
| `created_at` | `timestamptz` |  |
| `updated_at` | `timestamptz` |  |

#### `biometric_enrollments`

Which employees are enrolled on which terminal and modality, with the GDPR/PDPA consent flag (stores a template reference, never the raw biometric).

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` | FK -> tenants |
| `employee_id` | `uuid` | FK -> employees |
| `biometric_device_id` | `uuid` | FK -> biometric_devices |
| `enrolled_at` | `timestamptz` |  |
| `consent_given` | `boolean` | GDPR/PDPA - must be true |
| `modality` | `varchar(30)` | `fingerprint`, `face`, `palm_vein`, `iris`, `other`; Phase 1 prioritizes fingerprint and face |
| `template_hash` | `varchar(128)` | Device-local biometric template reference (not the raw template itself) |
| `is_active` | `boolean` |  |

#### `biometric_events`

Punch events (clock in/out, break start/end) coming from physical terminals, with the auth method used and the device verification result.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` | FK -> tenants |
| `employee_id` | `uuid` | FK -> employees |
| `biometric_device_id` | `uuid` | FK -> biometric_devices |
| `event_type` | `varchar(20)` | `clock_in`, `clock_out`, `break_start`, `break_end` |
| `auth_method` | `varchar(40)` | `fingerprint`, `face`, `rfid_card`, `pin`, `card_plus_face`, `card_plus_fingerprint`, `manual` |
| `modality` | `varchar(30)` | Nullable; `fingerprint`, `face`, `palm_vein`, `iris`, `other` when a biometric factor was used |
| `captured_at` | `timestamptz` |  |
| `verified` | `boolean` | Device verification result |
| `created_at` | `timestamptz` |  |

#### `biometric_audit_logs`

Device-level events (heartbeats, tamper detection, firmware updates, errors) for terminal health monitoring and audit.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` | FK -> tenants |
| `biometric_device_id` | `uuid` | FK -> biometric_devices |
| `event_type` | `varchar(50)` | `heartbeat`, `tamper_detected`, `firmware_update`, `error` |
| `details_json` | `jsonb` | Event-specific details |
| `recorded_at` | `timestamptz` |  |

## Productivity Analytics (planned definitions)

#### `daily_employee_report`

Pre-computed per-employee daily productivity report combining presence, activity, and Work output into the final productivity score.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` | FK -> tenants |
| `employee_id` | `uuid` | FK -> employees |
| `date` | `date` |  |
| `total_hours` | `decimal(5,2)` | From presence sessions |
| `active_hours` | `decimal(5,2)` | From activity summaries |
| `idle_hours` | `decimal(5,2)` |  |
| `meeting_hours` | `decimal(5,2)` |  |
| `active_percentage` | `decimal(5,2)` | Activity rate, not final productivity |
| `productive_app_hours` | `decimal(5,2)` | Work-classified app/domain time |
| `focus_hours` | `decimal(5,2)` | Deep-focus time |
| `activity_score` | `decimal(5,2)` | Monitoring-derived score, 0-100 |
| `work_output_score` | `decimal(5,2)` | Nullable WorkSync output score |
| `productivity_score` | `decimal(5,2)` | Final score for reporting/reviews |
| `productivity_score_basis` | `varchar(30)` | `composite`, `activity_only`, `worksync_only`, `insufficient_data` |
| `data_coverage_percentage` | `decimal(5,2)` | Evidence completeness/confidence |
| `top_apps_json` | `jsonb` | Top 5 apps with time |
| `intensity_score` | `decimal(5,2)` | Average intensity for the day |
| `device_split_json` | `jsonb` | `{"laptop": 85, "mobile_estimate": 15}` |
| `exceptions_count` | `int` | Alerts triggered this day |
| `anomaly_flags_json` | `jsonb` | Flagged anomalies |
| `created_at` | `timestamptz` |  |

#### `weekly_employee_report`

Weekly per-employee productivity rollup with week-over-week trend data.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` | FK -> tenants |
| `employee_id` | `uuid` | FK -> employees |
| `week_start` | `date` | Monday of the week |
| `total_hours` | `decimal(6,2)` |  |
| `active_hours` | `decimal(6,2)` |  |
| `idle_hours` | `decimal(6,2)` |  |
| `meeting_hours` | `decimal(6,2)` |  |
| `active_percentage` | `decimal(5,2)` | Activity rate |
| `productive_app_hours` | `decimal(6,2)` |  |
| `focus_hours` | `decimal(6,2)` |  |
| `activity_score_avg` | `decimal(5,2)` |  |
| `work_output_score_avg` | `decimal(5,2)` | Nullable |
| `productivity_score` | `decimal(5,2)` |  |
| `productivity_score_basis` | `varchar(30)` | `composite`, `activity_only`, `worksync_only`, `insufficient_data` |
| `data_coverage_percentage` | `decimal(5,2)` |  |
| `intensity_avg` | `decimal(5,2)` |  |
| `exceptions_count` | `int` |  |
| `trend_vs_previous_week_json` | `jsonb` | `{"active_pct_change": +5.2, "hours_change": -0.5}` |
| `created_at` | `timestamptz` |  |

#### `monthly_employee_report`

Monthly per-employee productivity rollup with performance patterns and in-department ranking.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` | FK -> tenants |
| `employee_id` | `uuid` | FK -> employees |
| `year` | `int` |  |
| `month` | `int` | 1-12 |
| `total_hours` | `decimal(7,2)` |  |
| `active_hours` | `decimal(7,2)` |  |
| `idle_hours` | `decimal(7,2)` |  |
| `meeting_hours` | `decimal(7,2)` |  |
| `active_percentage` | `decimal(5,2)` | Activity rate |
| `productive_app_hours` | `decimal(7,2)` |  |
| `focus_hours` | `decimal(7,2)` |  |
| `activity_score_avg` | `decimal(5,2)` |  |
| `work_output_score_avg` | `decimal(5,2)` | Nullable |
| `productivity_score` | `decimal(5,2)` |  |
| `productivity_score_basis` | `varchar(30)` | `composite`, `activity_only`, `worksync_only`, `insufficient_data` |
| `data_coverage_percentage` | `decimal(5,2)` |  |
| `intensity_avg` | `decimal(5,2)` |  |
| `exceptions_count` | `int` |  |
| `performance_pattern_json` | `jsonb` | Weekday patterns, peak hours |
| `comparative_rank_in_department` | `int` | Rank by active% within department |
| `created_at` | `timestamptz` |  |

#### `monitoring_snapshot`

Tenant-wide daily monitoring aggregate (averages, exception totals, department breakdown) powering org-level dashboards.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` | FK -> tenants |
| `date` | `date` |  |
| `total_employees` | `int` | Active employees count |
| `active_count` | `int` | Employees with activity this day |
| `avg_active_percentage` | `decimal(5,2)` | Tenant-wide activity-rate average |
| `avg_activity_score` | `decimal(5,2)` |  |
| `avg_work_output_score` | `decimal(5,2)` | Nullable |
| `avg_productivity_score` | `decimal(5,2)` |  |
| `avg_data_coverage_percentage` | `decimal(5,2)` |  |
| `avg_meeting_percentage` | `decimal(5,2)` |  |
| `total_exceptions` | `int` | Total alerts generated |
| `top_exception_types_json` | `jsonb` | Most common exception types |
| `department_breakdown_json` | `jsonb` | Per-department active% |
| `created_at` | `timestamptz` |  |

#### `wms_productivity_snapshots`

Work Management-derived task productivity metrics per employee per period.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` | FK -> tenants |
| `employee_id` | `uuid` | FK -> employees |
| `period_type` | `varchar(10)` | `daily`, `weekly`, `monthly` |
| `period_start` | `date` | |
| `period_end` | `date` | |
| `tasks_completed` | `int` | |
| `tasks_on_time` | `int` | |
| `on_time_delivery_rate` | `decimal(5,2)` | 0-100 percentage |
| `work_output_score` | `decimal(5,2)` | Work Management-calculated output score (0-100) |
| `productivity_score` | `decimal(5,2)` | Deprecated alias for `work_output_score` during migration |
| `active_projects_count` | `int` | |
| `submitted_at` | `timestamptz` | When Work Management submitted this snapshot |
| `created_at` | `timestamptz` | |

**Unique:** `(tenant_id, employee_id, period_type, period_start)`

## Foundation + Projects + Objectives (planned definitions)

#### `project_link_invitations`

Admin-to-admin invitations to link two projects, carrying a proposed hour allocation; acceptance creates a `project_links` row.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `source_project_id` | `uuid` | FK -> projects; the parent project proposing the allocation |
| `target_project_id` | `uuid` | FK -> projects; the child project being invited |
| `tenant_id` | `uuid` | FK -> tenants |
| `allocated_hours` | `numeric(18,2)` | proposed hour allocation, shown to the invited admin before they accept |
| `invited_project_admin_id` | `uuid` | FK -> users |
| `status` | `varchar(20)` | pending / accepted / declined / expired / cancelled |
| `invited_by_id` | `uuid` | FK -> users |
| `decided_at` | `timestamptz` | nullable |
| `expires_at` | `timestamptz` | nullable |

#### `project_links`

Created either after a `project_link_invitations` row is accepted (`created_via = 'invitation'`), or immediately when the initiator is admin on both projects (`created_via = 'direct_same_admin'`). Allocations contribute to reporting totals, but exceeding expected hours produces a warning and never blocks work.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `source_project_id` | `uuid` | FK -> projects; the parent project allocating hours |
| `target_project_id` | `uuid` | FK -> projects; the child project receiving the hour allocation |
| `tenant_id` | `uuid` | FK -> tenants |
| `allocated_hours` | `numeric(18,2)` | hours assigned from the source project to the linked project; over-allocation is reported but does not block work |
| `created_via` | `varchar(20)` | `invitation` / `direct_same_admin` |
| `created_by_id` | `uuid` | FK -> users |
| `created_at` | `timestamptz` | |
| `is_active` | `boolean` | |

**Unique:** `(target_project_id) WHERE is_active = true` — a project can have at most one active parent link at a time.

#### `objective_categories`

Tenant-scoped user-defined Objective categories, independent from project categories.

| Column | Type | Notes |
|---|---|---|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` | FK -> tenants |
| `name` | `varchar(100)` | Trimmed user-visible name |
| `created_by_id` | `uuid` | FK -> users |
| `created_at` | `timestamptz` | |
| `updated_at` | `timestamptz` | |

**Unique:** `(tenant_id, lower(name))`

#### `objective_change_requests`

Added 2026-08-04/05 (milestone-hierarchy plan), extended 2026-08-08 (membership/Achieve plan) — undocumented here until the 2026-08-08 pass. One pending/decided Delete, conflicting-Edit, Transfer, Achieve, or Unachieve request on an Objective a non-creator Head cannot apply unilaterally. The Objective's own creator never needs approval for their own creation (design rule, unchanged since 2026-08-04) — these rows exist only for the non-creator path. Project-level actions (Edit/Delete/Achieve/Unachieve on `projects` itself) never create a row here — the Project is the tree's root with no Reporting Manager to route to.

| Column | Type | Notes |
|---|---|---|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` | FK -> tenants |
| `objective_id` | `uuid` | FK -> objectives; `ON DELETE RESTRICT` |
| `request_type` | `varchar(20)` | `delete` / `edit` / `transfer` / `achieve` / `unachieve` (the last two added 2026-08-08) |
| `requested_by_id` | `uuid` | FK -> users |
| `reporting_manager_id` | `uuid` | FK -> users; snapshotted from `objectives.reporting_manager_id` at request-creation time — approving/rejecting never re-reads a possibly-since-changed live value |
| `status` | `varchar(20)` | `pending` / `approved` / `rejected` |
| `payload_json` | `jsonb` | nullable; proposed new field values for `edit`/`transfer`; null for `delete`/`achieve`/`unachieve` (state transitions carry no proposed values) |
| `decided_at` | `timestamptz` | nullable |
| `decided_by_id` | `uuid` | nullable; FK -> users |
| `created_at` | `timestamptz` | |
| `updated_at` | `timestamptz` | nullable |

**Indexes:** `(tenant_id, objective_id, status)`, `(tenant_id, reporting_manager_id, status)`. **Unique:** partial unique on `(tenant_id, objective_id) WHERE status = 'pending'` — at most one pending request per Objective, enforced at the DB level, not just in the handler.

#### `key_results`

| Column | Type | Notes |
|---|---|---|
| `id` | `uuid` | PK |
| `objective_id` | `uuid` | FK -> objectives |
| `workspace_id` | `uuid` | FK -> workspaces |
| `title` | `varchar(255)` | |
| `owner_id` | `uuid` | FK -> users |
| `result_type` | `varchar(20)` | percentage / numeric / currency / boolean |
| `start_value` | `numeric(18,4)` | |
| `target_value` | `numeric(18,4)` | |
| `current_value` | `numeric(18,4)` | |
| `unit` | `varchar(20)` | nullable |
| `status` | `varchar(20)` | mirrors objective status |
| `progress` | `numeric(5,2)` | computed and clamped to 0-100 |

#### `okr_check_ins`

| Column | Type | Notes |
|---|---|---|
| `id` | `uuid` | PK |
| `key_result_id` | `uuid` | FK -> key_results |
| `previous_value` | `numeric(18,4)` | |
| `new_value` | `numeric(18,4)` | |
| `note` | `text` | nullable |
| `created_by_id` | `uuid` | FK -> users |
| `created_at` | `timestamptz` | |

## Task Management + Worklogs (planned definitions)

#### `time_logs`

Simple Phase 1 manual and timer-based Worklogs attached to tasks.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` | FK -> tenants |
| `workspace_id` | `uuid` | FK -> workspaces |
| `task_id` | `uuid` | FK -> tasks |
| `user_id` | `uuid` | FK -> users |
| `employee_id` | `uuid` | FK -> employees; resolved at write time |
| `logged_date` | `date` | Manual/same-date reporting date; cross-midnight credited daily attribution remains a product decision |
| `duration_minutes` | `int` | Raw whole minutes; manual value must be positive, while a stopped sub-minute timer may be 0 because exact timestamps remain authoritative |
| `credited_duration_minutes` | `int` | default 0; Task-attributed duration used for rollups |
| `description` | `text` | nullable |
| `source` | `varchar(20)` | Phase 1: `manual`, `timer` |
| `started_at` | `timestamptz` | nullable; timer sessions only |
| `ended_at` | `timestamptz` | nullable; manual rows have no time range, while timer rows remain null only until stopped |
| `progress_percent_after` | `int` | nullable; cumulative Task progress confirmed after timer stop |
| `progress_report_status` | `varchar(20)` | `not_required`, `pending`, `submitted` |
| `auto_stop_source` | `varchar(30)` | nullable; web/desktop/biometric/attendance auto-close source |
| `presence_session_id` | `uuid` | FK -> presence_sessions, nullable |
| `attribution_timezone` | `varchar(100)` | IANA timezone captured at timer start; nullable only for legacy/manual rows |
| `created_at` | `timestamptz` | |
| `updated_at` | `timestamptz` | |

A manual row is complete when its positive duration is stored and raw/credited minutes are equal. A timer row is complete when `ended_at IS NOT NULL`. Multiple different Task timers may be active, but only one active timer per `(user_id, task_id)` is allowed. Overlap is divided deterministically; only credited duration rolls up. Cross-midnight reporting uses the captured timezone and deterministic proportional largest-remainder allocation.

#### `task_checklists`

Named checklists inside a task for breaking work into checkable sub-items.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `task_id` | `uuid` | FK -> tasks |
| `title` | `varchar(255)` | |
| `position` | `int` | |
| `created_at` | `timestamptz` | |

#### `task_checklist_items`

Individual checkable items within a task checklist, recording who checked them and when.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `checklist_id` | `uuid` | FK -> task_checklists |
| `text` | `varchar(500)` | |
| `is_checked` | `boolean` | default false |
| `position` | `int` | |
| `checked_by_id` | `uuid` | FK -> users, nullable |
| `checked_at` | `timestamptz` | nullable |

#### `task_tags`

Join table applying project labels to tasks.

| Column | Type | Notes |
|:-------|:-----|:------|
| `task_id` | `uuid` | FK -> tasks |
| `label_id` | `uuid` | FK -> labels |

**PK:** `(task_id, label_id)`

#### `task_approvals`

Approval requests created when a non-bypass actor drags a task into an approval-required Objective status. The task moves immediately and is rendered pending until decided.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` | FK -> tenants |
| `task_id` | `uuid` | FK -> tasks |
| `source_status_id` | `uuid` | FK -> task_statuses, nullable after a decided request's source status is later deleted |
| `target_status_id` | `uuid` | FK -> task_statuses, nullable after a decided request's target status is later deleted |
| `source_status_name` | `varchar(100)` | Immutable source-name snapshot |
| `target_status_name` | `varchar(100)` | Immutable target-name snapshot |
| `requested_by_id` | `uuid` | FK -> users |
| `approver_id` | `uuid` | FK -> employees; exactly one approver identity |
| `status` | `varchar(20)` | pending / approved / rejected / cancelled |
| `comment` | `text` | nullable |
| `requested_at` | `timestamptz` | |
| `decided_at` | `timestamptz` | nullable |

**Unique:** one pending approval per task. Approval leaves the task in the target status. If a pending move leaves a completion status, the original completion timestamp remains until approval clears it; rejection/cancellation restores the completion source without losing that timestamp. Rejection requires comment plus confirmed/corrected cumulative progress, restores the source, and appends progress history; a restored completion source requires 100 percent. Cancellation restores the source without progress editing. The configured approver or direct Objective Lead bypasses request creation when performing the drag themselves.

#### `task_progress_updates`

Append-only cumulative Task-progress evidence.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` | FK -> tenants |
| `task_id` | `uuid` | FK -> tasks |
| `time_log_id` | `uuid` | FK -> time_logs, nullable |
| `task_approval_id` | `uuid` | FK -> task_approvals, nullable |
| `previous_percent` | `int` | 0-100 |
| `new_percent` | `int` | 0-100 |
| `source` | `varchar(40)` | Task Clock Out, attendance follow-up, Objective Lead adjustment, approval, or rejection |
| `changed_by_id` | `uuid` | FK -> users |
| `comment` | `text` | nullable; required for Objective Lead adjustment and rejection |
| `created_at` | `timestamptz` | |

Rows are immutable. Status rejection records a row even when the confirmed percentage is unchanged.

#### `task_time_correction_requests`

Employee requests to correct credited minutes on completed Task timer logs while preserving raw timer evidence. Manual logs do not use this overlap-allocation correction flow.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` | FK -> tenants |
| `time_log_id` | `uuid` | FK -> time_logs |
| `task_id` | `uuid` | FK -> tasks |
| `requested_by_id` | `uuid` | FK -> users; time-log owner |
| `approver_id` | `uuid` | FK -> employees; current direct Objective Lead for pending routing |
| `original_credited_duration_minutes` | `int` | Immutable value at request time |
| `requested_credited_duration_minutes` | `int` | Non-negative requested value |
| `reason` | `text` | Required |
| `status` | `varchar(20)` | pending / approved / rejected / cancelled |
| `decision_comment` | `text` | nullable; required on rejection |
| `requested_at` | `timestamptz` | |
| `decided_at` | `timestamptz` | nullable |
| `created_at` | `timestamptz` | |
| `updated_at` | `timestamptz` | |

Only the time-log owner requests/cancels. The direct Objective Lead is the single approver. Approval changes credited duration and rollups only; raw duration remains unchanged.

#### `task_watchers`

Users following a task so they receive its notifications.

| Column | Type | Notes |
|:-------|:-----|:------|
| `task_id` | `uuid` | FK -> tasks |
| `user_id` | `uuid` | FK -> users |
| `employee_id` | `uuid` | FK -> employees; required for tenant employees |

**PK:** `(task_id, user_id)`

#### `task_links`

Typed relationships between tasks (blocks / is blocked by / relates to / duplicates).

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `source_task_id` | `uuid` | FK -> tasks |
| `target_task_id` | `uuid` | FK -> tasks |
| `link_type` | `varchar(30)` | blocks / is_blocked_by / relates_to / duplicates |

#### `custom_fields`

Project-defined extra field definitions for tasks (text/number/date/select/user).

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `project_id` | `uuid` | FK -> projects |
| `name` | `varchar(100)` | |
| `field_type` | `varchar(20)` | text / number / date / select / multiselect / user |
| `options_json` | `jsonb` | nullable; for select/multiselect options |
| `position` | `int` | |
| `is_required` | `boolean` | default false |

#### `custom_field_values`

Per-task values for the project's custom fields, one typed value column per field type.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `task_id` | `uuid` | FK -> tasks |
| `field_id` | `uuid` | FK -> custom_fields |
| `value_text` | `text` | nullable |
| `value_number` | `numeric(18,4)` | nullable |
| `value_date` | `date` | nullable |
| `value_json` | `jsonb` | nullable; for multiselect / user arrays |

**Unique:** `(task_id, field_id)`

## Sprint Planning (planned definitions)

#### `sprint_backlog_items`

| Column | Type | Notes |
|---|---|---|
| `id` | `uuid` | PK |
| `sprint_id` | `uuid` | FK -> sprints |
| `task_id` | `uuid` | FK -> tasks |
| `story_points` | `int` | nullable; locked at sprint start |
| `added_at` | `timestamptz` | |
| `added_by_id` | `uuid` | FK -> users |
| `removed_at` | `timestamptz` | nullable; null while task remains in sprint |

**Unique active membership:** `(sprint_id, task_id) WHERE removed_at IS NULL`

#### `sprint_daily_snapshots`

| Column | Type | Notes |
|---|---|---|
| `id` | `uuid` | PK |
| `sprint_id` | `uuid` | FK -> sprints |
| `snapshot_date` | `date` | |
| `total_points` | `int` | All committed story points |
| `completed_points` | `int` | Story points of completed tasks |
| `remaining_points` | `int` | total_points - completed_points |
| `added_points` | `int` | Points added after sprint start |
| `removed_points` | `int` | Points removed after sprint start |

**Unique:** `(sprint_id, snapshot_date)`

#### `sprint_reports`

| Column | Type | Notes |
|---|---|---|
| `id` | `uuid` | PK |
| `sprint_id` | `uuid` | FK -> sprints, UNIQUE |
| `velocity` | `numeric(8,2)` | Completed story points |
| `completed_points` | `int` | |
| `incomplete_points` | `int` | Points returned to backlog |
| `summary_json` | `jsonb` | Aggregate summary only |
| `created_at` | `timestamptz` | Created on sprint completion |

#### `sprint_report_contributors`

| Column | Type | Notes |
|---|---|---|
| `id` | `uuid` | PK |
| `sprint_report_id` | `uuid` | FK -> sprint_reports |
| `user_id` | `uuid` | FK -> users |
| `employee_id` | `uuid` | FK -> employees |
| `completed_task_count` | `int` | |
| `completed_story_points` | `int` | |
| `review_count` | `int` | nullable |
| `rank` | `int` | Display order in report |

**Unique:** `(sprint_report_id, user_id)`

## Collaboration - Documents & Wiki (planned definitions)

#### `documents`

Work Management shared-file/document storage columns:

| Column | Type | Notes |
|:-------|:-----|:------|
| `workspace_id` | `uuid` | FK -> workspaces, nullable - Work Management scope |
| `project_id` | `uuid` | FK -> projects, nullable - project scope |
| `document_scope` | `varchar(30)` | company / legal_entity / employee / workspace / project |
| `locked_at` | `timestamptz` | nullable - set when document is approved and locked |
| `locked_by` | `uuid` | FK -> users, nullable - who approved and locked |
| `approved_version_id` | `uuid` | FK -> document_versions, nullable - the locked version |

**`status` enum:** draft / in_review / approved / published / archived (`approved` = locked; only admins can unlock)

#### `document_versions`

Immutable version snapshots of a document's content, auto-numbered per document.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `document_id` | `uuid` | FK -> documents |
| `version_number` | `int` | Auto-incremented per document |
| `content_snapshot` | `text` | Full content at this version (or object storage key for large docs) |
| `change_summary` | `varchar(500)` | nullable - optional description of changes |
| `created_by_id` | `uuid` | FK -> users |
| `created_at` | `timestamptz` | |

**Unique:** `(document_id, version_number)`

#### `document_approvals`

Approval requests on documents; approving sets the document to `approved` and locks the exact submitted version.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `document_id` | `uuid` | FK -> documents |
| `document_version_id` | `uuid` | FK -> document_versions; immutable reviewed version |
| `requested_by_id` | `uuid` | FK -> users |
| `approver_id` | `uuid` | FK -> users |
| `status` | `varchar(20)` | pending / approved / rejected |
| `comment` | `text` | nullable |
| `requested_at` | `timestamptz` | request creation time |
| `decided_at` | `timestamptz` | nullable |

**Partial unique:** `(document_id) WHERE status = 'pending'` and `(document_id) WHERE status = 'approved'`.

#### `wiki_pages`

Hierarchical project wiki content (markdown/rich text) with simple versioning and sibling ordering.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `workspace_id` | `uuid` | FK -> workspaces |
| `project_id` | `uuid` | FK -> projects, nullable; when set, must belong to workspace_id |
| `parent_page_id` | `uuid` | FK -> wiki_pages, nullable - hierarchical structure |
| `title` | `varchar(255)` | |
| `content` | `text` | Markdown / rich text |
| `author_id` | `uuid` | FK -> users |
| `last_edited_by` | `uuid` | FK -> users, nullable |
| `version_number` | `int` | Auto-incremented on each save |
| `is_published` | `boolean` | default true |
| `position` | `int` | Order among siblings |
| `created_at` | `timestamptz` | |
| `updated_at` | `timestamptz` | |

#### `task_documents`

Durable link between a Work Management task and an editable document (not file attachments).

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `task_id` | `uuid` | FK -> tasks |
| `document_id` | `uuid` | FK -> documents |
| `linked_by_id` | `uuid` | FK -> users |
| `linked_at` | `timestamptz` | |

**Unique:** `(task_id, document_id)`

## GitHub Repository Integration (planned definitions)

#### `repositories`

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `workspace_id` | `uuid` | FK -> workspaces |
| `tenant_id` | `uuid` | FK -> tenants |
| `provider` | `varchar(20)` | Phase 1: `github` |
| `full_name` | `varchar(255)` | e.g. `org/repo` |
| `url` | `varchar(500)` | Clone URL |
| `default_branch` | `varchar(100)` | default `main` |
| `user_integration_connection_id` | `uuid` | FK -> user_integration_connections; personal GitHub OAuth connection used to connect/manage the repository |
| `external_webhook_id` | `varchar(100)` | Provider webhook ID returned during hook registration; used for reliable disconnect/reconciliation |
| `webhook_secret_encrypted` | `text` | Encrypted HMAC secret; never returned or logged after registration |
| `webhook_status` | `varchar(30)` | active / removal_pending / disconnected / error |
| `webhook_status_message` | `varchar(500)` | nullable sanitized operational summary; never credentials/provider payloads |
| `is_active` | `boolean` | default true |
| `created_at` | `timestamptz` | |

**Indexes:** `(workspace_id)`, `(tenant_id, provider)`
**Unique:** `(workspace_id, provider, full_name)`

#### `task_repository_links`

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `task_id` | `uuid` | FK -> tasks |
| `repository_id` | `uuid` | FK -> repositories |
| `linked_by_id` | `uuid` | FK -> users |
| `linked_at` | `timestamptz` | |

**Unique:** `(task_id, repository_id)`

#### `code_activity_events`

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `user_id` | `uuid` | FK -> users, nullable; resolved from GitHub identity |
| `tenant_id` | `uuid` | FK -> tenants |
| `repository_id` | `uuid` | FK -> repositories, nullable |
| `external_delivery_id` | `varchar(100)` | GitHub `X-GitHub-Delivery` value |
| `event_type` | `varchar(30)` | commit / push / pr_opened / pr_merged / pr_closed / branch_created / review_submitted / ci_started / ci_completed |
| `branch_name` | `varchar(255)` | nullable |
| `task_id` | `uuid` | FK -> tasks, nullable; detected from commit/PR reference |
| `event_metadata` | `jsonb` | Sanitized GitHub webhook payload |
| `occurred_at` | `timestamptz` | |
| `source` | `varchar(30)` | Phase 1: `github_webhook` |

**Indexes:** `(repository_id, occurred_at DESC)`, `(task_id)` where not null, `(tenant_id, occurred_at DESC)`
**Unique:** `(repository_id, external_delivery_id)`

#### `commit_records`

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `repository_id` | `uuid` | FK -> repositories |
| `sha` | `varchar(40)` | Git SHA |
| `author_user_id` | `uuid` | FK -> users, nullable |
| `message` | `text` | |
| `task_ids` | `uuid[]` | Best-effort task references extracted from message |
| `committed_at` | `timestamptz` | |
| `pushed_at` | `timestamptz` | nullable |

**Unique:** `(repository_id, sha)`

#### `pull_request_records`

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `repository_id` | `uuid` | FK -> repositories |
| `external_pr_id` | `varchar(50)` | GitHub pull-request ID |
| `title` | `varchar(500)` | |
| `url` | `varchar(500)` | |
| `status` | `varchar(20)` | open / merged / closed |
| `author_user_id` | `uuid` | FK -> users, nullable |
| `task_ids` | `uuid[]` | Task references extracted from title/body |
| `opened_at` | `timestamptz` | |
| `merged_at` | `timestamptz` | nullable |
| `closed_at` | `timestamptz` | nullable |

**Unique:** `(repository_id, external_pr_id)`

#### `ci_pipeline_runs`

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `repository_id` | `uuid` | FK -> repositories |
| `external_run_id` | `varchar(100)` | GitHub Actions workflow-run ID |
| `branch_name` | `varchar(255)` | |
| `status` | `varchar(20)` | pending / running / success / failed / cancelled |
| `task_ids` | `uuid[]` | Tasks linked to this branch |
| `started_at` | `timestamptz` | |
| `finished_at` | `timestamptz` | nullable |

**Indexes:** `(repository_id, branch_name)`, `(status)` where status in (pending, running)
**Unique:** `(repository_id, external_run_id)`

## Reporting Engine (planned definitions)

#### `report_definitions`

| Column | Type | Notes |
|---|---|---|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` | FK -> tenants |
| `name` | `varchar(100)` | |
| `report_type` | `varchar(30)` | Supported report type |
| `template_id` | `uuid` | Nullable FK -> report_templates; null uses the system default for report_type |
| `parameters_json` | `jsonb` | Filters and date ranges |
| `schedule_cron` | `varchar(50)` | nullable; null for on-demand |
| `output_format` | `varchar(10)` | csv / xlsx |
| `recipients_json` | `jsonb` | Email recipients |
| `is_active` | `boolean` | |
| `created_by_id` | `uuid` | FK -> users |
| `created_at` | `timestamptz` | |

#### `report_executions`

| Column | Type | Notes |
|---|---|---|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` | FK -> tenants |
| `definition_id` | `uuid` | FK -> report_definitions |
| `status` | `varchar(20)` | queued / running / completed / failed |
| `file_record_id` | `uuid` | Nullable FK -> file_records; set after successful generation |
| `row_count` | `int` | nullable until completed |
| `started_at` | `timestamptz` | nullable until worker starts |
| `completed_at` | `timestamptz` | nullable until completed/failed |
| `error_message` | `text` | nullable |

#### `report_templates`

| Column | Type | Notes |
|---|---|---|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` | FK -> tenants |
| `name` | `varchar(100)` | |
| `report_type` | `varchar(30)` | |
| `columns_json` | `jsonb` | Column definitions |
| `filters_json` | `jsonb` | Default filters |
| `is_system` | `boolean` | System templates cannot be deleted |

## Agent Gateway (planned definitions)

#### `registered_agents`

Every installed desktop agent device - identity, OS/agent version, heartbeat, and status; the anchor for all agent telemetry.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` | FK -> tenants |
| `employee_id` | `uuid` | FK -> employees (nullable - set at employee login) |
| `device_id` | `uuid` | Unique device identifier (generated at install) |
| `device_name` | `varchar(100)` | Computer hostname |
| `os_version` | `varchar(50)` | e.g., "Windows 11 23H2" |
| `agent_version` | `varchar(20)` | e.g., "1.0.0" |
| `registered_at` | `timestamptz` |  |
| `last_heartbeat_at` | `timestamptz` | Updated every 60s |
| `status` | `varchar(20)` | `active`, `inactive`, `revoked` |
| `created_at` | `timestamptz` |  |
| `updated_at` | `timestamptz` |  |

#### `agent_sessions`

Tracks which employee is currently logged in on each device.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `device_id` | `uuid` | FK -> registered_agents.device_id |
| `tenant_id` | `uuid` | FK -> tenants |
| `employee_id` | `uuid` | FK -> employees - the currently logged-in employee |
| `is_active` | `boolean` | Only one active session per device at a time |
| `created_at` | `timestamptz` | When employee logged in via tray app |
| `ended_at` | `timestamptz` | Nullable - set on logout or next login |

**Unique partial index:** `(device_id) WHERE is_active = true`

#### `agent_health_logs`

Agent self-reported resource usage, recent errors, and tamper detection - enforces the <50MB RAM / <2% CPU footprint and flags stopped/modified services.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `agent_id` | `uuid` | FK -> registered_agents |
| `tenant_id` | `uuid` | FK -> tenants |
| `reported_at` | `timestamptz` |  |
| `cpu_usage` | `decimal(5,2)` | Agent process CPU% |
| `memory_mb` | `int` | Agent process memory |
| `errors_json` | `jsonb` | Recent errors array |
| `tamper_detected` | `boolean` | Service stopped/modified |

#### `agent_policies`

Per-device policy document the agent fetches and its collectors obey - the source of truth for what may be captured on each device.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `agent_id` | `uuid` | FK -> registered_agents |
| `tenant_id` | `uuid` | FK -> tenants |
| `policy_json` | `jsonb` | Policy toggles the collectors obey |
| `last_synced_at` | `timestamptz` | When agent last fetched this policy |
| `created_at` | `timestamptz` |  |
| `updated_at` | `timestamptz` |  |

#### `agent_work_location_evidence`

Network and optional coarse location evidence captured only while monitoring is active.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` | FK -> tenants |
| `agent_id` | `uuid` | FK -> registered_agents |
| `employee_id` | `uuid` | FK -> employees |
| `presence_session_id` | `uuid` | FK -> presence_sessions, nullable until reconciliation |
| `captured_at` | `timestamptz` | Agent capture time |
| `received_at` | `timestamptz` | Server receive time |
| `public_ip` | `inet` | Captured from request metadata |
| `local_ip` | `inet` | Nullable |
| `wifi_ssid` | `varchar(255)` | Nullable, display only |
| `wifi_bssid_hash` | `varchar(100)` | Nullable, hashed access point identifier |
| `gateway_mac_hash` | `varchar(100)` | Nullable, hashed gateway identifier |
| `vpn_detected` | `boolean` | Default false |
| `coarse_location_json` | `jsonb` | Nullable; only when policy and OS permission allow |
| `match_status` | `varchar(20)` | `matched`, `mismatch`, `unknown`, `not_evaluated` |
| `confidence` | `varchar(20)` | `high`, `medium`, `low`, `unknown` |
| `matched_location_source` | `varchar(30)` | Nullable; `company_office`, `remote_profile`, or `none` |
| `matched_location_source_id` | `uuid` | Nullable; `legal_entities.id` or `employee_remote_work_profiles.id` |
| `created_at` | `timestamptz` |  |

## Shared Platform (planned definitions)

#### `api_keys`

Tenant-scoped API keys (stored hashed) with scopes and expiry for programmatic access to the API.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` | FK -> tenants |
| `name` | `varchar(100)` | Friendly name |
| `key_hash` | `varchar(255)` | SHA-256 hash (never store raw) |
| `key_prefix` | `varchar(10)` | First 8 chars for identification |
| `scopes` | `jsonb` | Permitted API scopes |
| `expires_at` | `timestamptz` | Nullable |
| `is_active` | `boolean` |  |
| `created_by_id` | `uuid` | FK -> users |
| `created_at` | `timestamptz` |  |
| `last_used_at` | `timestamptz` | Nullable |

#### `compliance_exports`

GDPR-style data requests (subject access, portability, erasure) and their processing state and result file.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` | FK -> tenants |
| `requested_by_id` | `uuid` | FK -> users |
| `export_type` | `varchar(30)` | `subject_access`, `data_portability`, `erasure` |
| `scope` | `varchar(30)` | `full`, `partial` |
| `target_user_id` | `uuid` | FK -> users (whose data) |
| `status` | `varchar(20)` | `pending`, `processing`, `completed`, `failed` |
| `file_record_id` | `uuid` | Nullable FK -> file_records; private export object available only after scanning |
| `requested_at` | `timestamptz` |  |
| `completed_at` | `timestamptz` | Nullable |

#### `escalation_rules`

Workflow SLA timeouts (distinct from Exception Engine `escalation_chains`).

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` | FK -> tenants |
| `resource_type` | `varchar(50)` | e.g., `time_off_request`, `expense_claim` |
| `trigger_condition` | `varchar(100)` | e.g., `status = 'pending'` |
| `sla_hours` | `integer` | Hours before escalation fires |
| `action_type` | `varchar(30)` | `remind`, `escalate`, `auto_approve` |
| `escalate_to_role_id` | `uuid` | FK -> roles (nullable) |
| `notification_template_id` | `uuid` | FK -> notification_templates |
| `is_active` | `boolean` |  |
| `created_by_id` | `uuid` | FK -> users |
| `created_at` | `timestamptz` |  |

#### `feature_flags`

Global runtime feature flag definitions with default values and deterministic tenant rollout percentages.

| Column | Type | Notes |
|:-------|:-----|:------|
| `key` | `varchar(120)` | PK; machine-readable flag key |
| `description` | `text` | Nullable |
| `default_value` | `boolean` | Global default value |
| `rollout_percentage` | `int` | 0-100 deterministic tenant rollout percentage |
| `module_key` | `varchar(80)` | Nullable FK -> module_catalog(module_key) |
| `feature_key` | `varchar(120)` | Nullable FK -> module_features(feature_key) |
| `is_active` | `boolean` | Soft-deactivate flag without deleting history |
| `created_at` | `timestamptz` | |
| `updated_at` | `timestamptz` | |

#### `feature_flag_overrides`

Per-tenant runtime flag exceptions, evaluated only after module entitlement and commercial feature inclusion pass.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `flag_key` | `varchar(120)` | FK -> feature_flags(key) |
| `tenant_id` | `uuid` | FK -> tenants |
| `value` | `boolean` | Override value for this tenant |
| `granted_by_id` | `uuid` | FK -> platform_users |
| `granted_at` | `timestamptz` | |
| `reason` | `text` | Nullable audit reason |

**Unique:** `(flag_key, tenant_id)`

#### `legal_holds`

Blocks deletion of specific records while under legal/compliance hold; retention jobs must check this before purging.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` | FK -> tenants |
| `resource_type` | `varchar(50)` | Polymorphic |
| `resource_id` | `uuid` | Polymorphic |
| `reason` | `text` |  |
| `placed_by_id` | `uuid` | FK -> users |
| `placed_at` | `timestamptz` |  |
| `released_by_id` | `uuid` | FK -> users (nullable) |
| `released_at` | `timestamptz` | Nullable |

#### `notification_channels`

Tenant delivery channel configuration (email/push provider credentials, encrypted) used when dispatching notifications.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` | FK -> tenants |
| `channel_type` | `varchar(30)` | `email`, `push`, `slack` (Phase 2) |
| `provider` | `varchar(50)` | `resend`, `fcm`, `slack_webhook` (Phase 2) |
| `credentials_encrypted` | `jsonb` | Encrypted API keys/tokens |
| `is_active` | `boolean` |  |
| `configured_by_id` | `uuid` | FK -> users |
| `created_at` | `timestamptz` |  |
| `updated_at` | `timestamptz` |  |

#### `email_delivery_logs`

Email-only delivery/audit log for Resend-backed transactional email.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` | FK -> tenants |
| `notification_template_id` | `uuid` | Nullable FK -> notification_templates |
| `notification_channel_id` | `uuid` | Nullable FK -> notification_channels |
| `recipient_email` | `varchar(255)` | Recipient address used for the attempt |
| `subject_snapshot` | `varchar(500)` | Rendered subject at send time |
| `provider` | `varchar(50)` | `resend` |
| `provider_message_id` | `varchar(255)` | Nullable until provider accepts the message |
| `provider_event_id` | `varchar(255)` | Nullable; webhook event id for idempotency |
| `status` | `varchar(30)` | `queued`, `sent`, `delivered`, `bounced`, `failed`, `complained` |
| `attempt_count` | `integer` | Number of send attempts |
| `last_error` | `text` | Nullable provider or rendering error |
| `sent_at` | `timestamptz` | Nullable |
| `delivered_at` | `timestamptz` | Nullable |
| `bounced_at` | `timestamptz` | Nullable |
| `created_at` | `timestamptz` | |
| `updated_at` | `timestamptz` | |

#### `support_ticket_messages`

Customer-visible conversation thread on a ticket between tenant users and platform support.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `support_ticket_id` | `uuid` | FK -> support_tickets |
| `tenant_id` | `uuid` | FK -> tenants |
| `sender_type` | `varchar(30)` | `tenant_user`, `platform_user`, `system` |
| `sender_user_id` | `uuid` | Nullable FK -> users; required when `sender_type = tenant_user` |
| `sender_platform_user_id` | `uuid` | Nullable FK -> platform_users; required when `sender_type = platform_user` |
| `message_body` | `text` | NOT NULL |
| `message_format` | `varchar(20)` | `text`, `markdown` |
| `is_customer_visible` | `boolean` | Always true for tenant/platform replies returned to tenant APIs |
| `created_at` | `timestamptz` | NOT NULL |
| `updated_at` | `timestamptz` | Nullable |
| `edited_at` | `timestamptz` | Nullable |
| `deleted_at` | `timestamptz` | Nullable; soft delete |

#### `support_ticket_internal_notes`

Platform-only notes; never returned by tenant-facing support APIs.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `support_ticket_id` | `uuid` | FK -> support_tickets |
| `tenant_id` | `uuid` | FK -> tenants |
| `author_platform_user_id` | `uuid` | FK -> platform_users |
| `note_body` | `text` | NOT NULL |
| `created_at` | `timestamptz` | NOT NULL |
| `updated_at` | `timestamptz` | Nullable |
| `edited_at` | `timestamptz` | Nullable |
| `deleted_at` | `timestamptz` | Nullable; soft delete |

#### `support_ticket_events`

Activity timeline of ticket lifecycle changes (created, assigned, replied, resolved...) for audit and the ticket history view.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `support_ticket_id` | `uuid` | FK -> support_tickets |
| `tenant_id` | `uuid` | FK -> tenants |
| `event_type` | `varchar(80)` | e.g., `ticket.created`, `ticket.assigned`, `ticket.reply_added`, `ticket.status_changed`, `ticket.resolved` |
| `actor_type` | `varchar(30)` | `tenant_user`, `platform_user`, `system` |
| `actor_user_id` | `uuid` | Nullable FK -> users |
| `actor_platform_user_id` | `uuid` | Nullable FK -> platform_users |
| `old_values_json` | `jsonb` | Nullable previous state snapshot |
| `new_values_json` | `jsonb` | Nullable new state snapshot |
| `metadata_json` | `jsonb` | Nullable safe non-secret metadata |
| `created_at` | `timestamptz` | NOT NULL |

#### `payment_methods`

Tenant saved payment instruments - only display metadata (brand, last four) plus the gateway's tokenized reference; no raw card data.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` | FK -> tenants |
| `type` | `varchar(20)` | `card`, `bank_transfer` |
| `last_four` | `varchar(4)` | Last 4 digits |
| `brand` | `varchar(20)` | `visa`, `mastercard`, etc. |
| `expiry_month` | `integer` |  |
| `expiry_year` | `integer` |  |
| `is_default` | `boolean` |  |
| `payment_provider_ref` | `varchar(100)` | Gateway payment method ID from Stripe, Paddle, or PayHere |
| `created_at` | `timestamptz` |  |

#### `webhook_event_queue`

Reliable event processing queue for inbound Stripe, Paddle, and PayHere webhooks. Ensures at-least-once processing with dead-letter tracking.

| Column | Type | Notes |
|:-------|:-----|:------|
| `provider` | `varchar(20)` | NOT NULL - `stripe`, `paddle`, or `payhere` |
| `event_id` | `varchar(100)` | UNIQUE, NOT NULL - provider event/order ID; idempotency key |
| `event_type` | `varchar(100)` | NOT NULL - e.g. `payment_intent.succeeded` |
| `payload` | `jsonb` | NOT NULL - full webhook payload |
| `status` | `varchar(20)` | `pending`, `processing`, `completed`, `failed`, `dead_letter` |
| `attempt_count` | `integer` | NOT NULL, default 0 |
| `last_attempt_at` | `timestamptz` | Nullable |
| `next_retry_at` | `timestamptz` | Nullable - exponential backoff schedule |
| `error_message` | `text` | Nullable - last processing error |
| `received_at` | `timestamptz` | NOT NULL |
| `completed_at` | `timestamptz` | Nullable |

**Index:** `(status, next_retry_at)`, `UNIQUE(provider, event_id)`

#### `plan_features`

Feature and limit rows composing a subscription plan (e.g., max employees, included modules).

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `plan_id` | `uuid` | FK -> subscription_plans |
| `feature_key` | `varchar(100)` | e.g., `payroll`, `activity_monitoring` |
| `limit_value` | `integer` | Nullable - null means unlimited |
| `is_included` | `boolean` |  |

#### `subscription_plan_price_history`

Audit trail of plan catalog price changes so historical pricing decisions are preserved without rewriting tenant contracts.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `plan_id` | `uuid` | FK -> subscription_plans |
| `old_monthly_price` | `decimal(10,2)` | Nullable |
| `new_monthly_price` | `decimal(10,2)` | Nullable |
| `old_annual_price` | `decimal(10,2)` | Nullable |
| `new_annual_price` | `decimal(10,2)` | Nullable |
| `old_currency` | `varchar(3)` | Nullable |
| `new_currency` | `varchar(3)` | ISO 4217 |
| `old_pricing_unit` | `varchar(30)` | Nullable |
| `new_pricing_unit` | `varchar(30)` | `per_employee`, `per_device`, `flat`, `custom` |
| `changed_by_id` | `uuid` | FK -> platform_users |
| `reason` | `text` | Required business reason |
| `changed_at` | `timestamptz` | |

#### `tenant_module_entitlements`

Tenant-level module entitlement records derived from the active subscription plan and add-ons.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` | FK -> tenants |
| `module_key` | `varchar(100)` | FK -> module_catalog.module_key |
| `sales_state` | `varchar(30)` | `subscription_included`, `purchased`, `quoted`, `available`, or `disabled` |
| `runtime_override` | `boolean` | Nullable runtime-only override; `NULL` inherits, `false` force-disables, `true` restores runtime access |
| `pricing_model` | `varchar(30)` | `subscription`, `addon`, or `custom` |
| `price` | `decimal(12,2)` | Nullable override price |
| `currency` | `varchar(3)` | ISO 4217 |
| `starts_at` | `date` | Nullable entitlement start |
| `ends_at` | `date` | Nullable entitlement/subscription end |
| `created_by_user_id` | `uuid` | Nullable FK -> users; tenant self-service entitlement creation |
| `created_by_platform_user_id` | `uuid` | Nullable FK -> platform_users; platform-operator entitlement creation |
| `created_at` | `timestamptz` | |
| `updated_at` | `timestamptz` | |

#### `tenant_subscription_events`

Commercial subscription change history.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `tenant_subscription_id` | `uuid` | FK -> tenant_subscriptions |
| `tenant_id` | `uuid` | FK -> tenants |
| `event_type` | `varchar(80)` | e.g. `created`, `plan_changed`, `addons_changed`, `billing_cycle_changed`, `cancel_requested`, `platform_adjusted` |
| `actor_user_id` | `uuid` | Nullable FK -> users |
| `actor_platform_user_id` | `uuid` | Nullable FK -> platform_users |
| `old_values_json` | `jsonb` | Nullable previous commercial snapshot |
| `new_values_json` | `jsonb` | New commercial snapshot |
| `reason` | `text` | Nullable tenant reason or required platform operator reason |
| `created_at` | `timestamptz` | |

#### `billing_snapshots`

End-of-month snapshot of billable units per tenant.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` | FK -> tenants |
| `snapshot_date` | `date` | Last day of the billing month |
| `active_employee_count` | `integer` | Active employees at snapshot time |
| `enrolled_device_count` | `integer` | Enrolled devices at snapshot time |
| `employee_breakdown` | `jsonb` | Count by department |
| `device_breakdown` | `jsonb` | Count by department |
| `created_at` | `timestamptz` | |

**Unique:** `(tenant_id, snapshot_date)`

#### `tenant_provisioning_validation_results`

Latest activation blockers and warnings from provisioning validation - what still stands between a draft tenant and activation.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` | FK -> tenants |
| `section` | `varchar(50)` | Provisioning section |
| `code` | `varchar(100)` | Machine-readable validation code |
| `message` | `text` | Human-readable message |
| `severity` | `varchar(20)` | `blocker` or `warning` |
| `resolved_at` | `timestamptz` | Nullable |
| `created_at` | `timestamptz` | |

#### `rate_limit_rules`

Per-endpoint API rate limits (sliding window), definable globally or per tenant.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` | FK -> tenants (nullable - null for global rules) |
| `endpoint_pattern` | `varchar(200)` | e.g., `/api/v1/time-off/*` |
| `key_scope` | `varchar(40)` | `tenant`, `user`, `ip`, or `ip_normalized_email` |
| `max_requests` | `integer` | Per window |
| `window_seconds` | `integer` | Sliding window size |
| `is_active` | `boolean` |  |
| `created_at` | `timestamptz` |  |

**Constraints:** `max_requests > 0`; `window_seconds > 0`; partial UNIQUE `(endpoint_pattern, key_scope) WHERE tenant_id IS NULL AND is_active = true`; partial UNIQUE `(tenant_id, endpoint_pattern, key_scope) WHERE tenant_id IS NOT NULL AND is_active = true`.

**Base-login seeds:** Exact endpoint pattern `POST:/api/v1/auth/login:base` has two required global active rows: `key_scope = ip_normalized_email`, `max_requests = 5`, `window_seconds = 300`; and `key_scope = ip`, `max_requests = 20`, `window_seconds = 300`. Missing or conflicting protection fails closed with `503 login_protection_unavailable` before candidate lookup or BCrypt. Exceeding either bucket returns generic `429` with `Retry-After`.

#### `retention_policies`

How long each data type is kept per tenant and what happens on expiry (delete/anonymize/archive), tied to a compliance framework.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` | FK -> tenants |
| `resource_type` | `varchar(50)` |  |
| `retention_days` | `integer` |  |
| `action_on_expiry` | `varchar(30)` | `delete`, `anonymize`, `archive` |
| `compliance_framework` | `varchar(50)` | e.g., `GDPR`, `local_labor_law` |
| `is_active` | `boolean` |  |
| `created_by_id` | `uuid` | FK -> users |
| `created_at` | `timestamptz` |  |

#### `scheduled_tasks`

Registered background job schedules (cron) per tenant or system-wide, with last/next run tracking.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` | FK -> tenants (nullable - null for system tasks) |
| `task_type` | `varchar(100)` | Job class name |
| `cron_expression` | `varchar(50)` |  |
| `description` | `text` |  |
| `is_active` | `boolean` |  |
| `last_run_at` | `timestamptz` | Nullable |
| `next_run_at` | `timestamptz` |  |
| `created_at` | `timestamptz` |  |

#### `signalr_connections`

Live registry of active SignalR connections per user/device, used to target real-time notification delivery.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `user_id` | `uuid` | FK -> users |
| `tenant_id` | `uuid` | FK -> tenants |
| `connection_id` | `varchar(100)` | SignalR connection ID |
| `channel` | `varchar(30)` | `web`, `mobile`, `desktop_agent` |
| `device_type` | `varchar(30)` | `browser`, `ios`, `android`, `windows` |
| `connected_at` | `timestamptz` |  |
| `last_ping_at` | `timestamptz` |  |
| `is_active` | `boolean` |  |

#### `sso_providers`

Tenant SSO login provider configuration (Google only in Phase 1), with encrypted client credentials and auto-provisioning behavior.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` | FK -> tenants |
| `provider_type` | `varchar(30)` | Phase 1: `google` only. Future: `saml`, `oidc`. Microsoft Teams is not an SSO provider in Phase 1 |
| `name` | `varchar(100)` | Display name |
| `client_id_encrypted` | `bytea` | Encrypted via IEncryptionService |
| `client_secret_encrypted` | `bytea` | Encrypted via IEncryptionService |
| `metadata_url` | `varchar(500)` | SAML metadata / OIDC discovery URL |
| `domain_hint` | `varchar(100)` | Auto-select provider by email domain |
| `auto_provision_users` | `boolean` | Create user on first SSO login |
| `is_active` | `boolean` |  |
| `created_at` | `timestamptz` |  |
| `updated_at` | `timestamptz` |  |

#### `system_settings`

Global platform key-value settings (not tenant-scoped).

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `setting_key` | `varchar(100)` | Unique |
| `setting_value` | `jsonb` |  |
| `description` | `text` |  |
| `updated_by_id` | `uuid` | FK -> users |
| `updated_at` | `timestamptz` |  |

#### `tenant_branding`

Tenant white-label branding - logo and colors applied across the customer app.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` | FK -> tenants |
| `logo_file_id` | `uuid` | FK -> file_records (nullable) |
| `primary_color` | `varchar(7)` | Hex color |
| `accent_color` | `varchar(7)` | Hex color |
| `metadata` | `jsonb` | Additional branding config |
| `updated_by_id` | `uuid` | FK -> users |
| `updated_at` | `timestamptz` |  |

#### `user_preferences`

Per-user platform preferences (theme, locale, dashboard layout, and personal notification delivery choices) as key-value rows.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `user_id` | `uuid` | FK -> users |
| `tenant_id` | `uuid` | FK -> tenants |
| `preference_key` | `varchar(100)` | e.g., `theme`, `locale`, `dashboard_layout`, `notifications.channels.time_off`, `notifications.quiet_hours`, `notifications.digest_mode` (employee display timezone lives on `employees.display_timezone`, not here) |
| `preference_value` | `jsonb` |  |
| `updated_at` | `timestamptz` |  |

Unique `(tenant_id, user_id, preference_key)`. Personal notification preferences are self-service; tenant defaults remain in `tenant_settings.settings_json`, and mandatory critical/security/legal delivery cannot be disabled.

#### `webhook_endpoints`

Tenant-registered outbound webhook targets with HMAC signing secrets and subscribed event types.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` | FK -> tenants |
| `url` | `varchar(500)` | Target URL |
| `secret_hash` | `varchar(255)` | HMAC signing secret hash |
| `events` | `jsonb` | Subscribed event types |
| `is_active` | `boolean` |  |
| `created_by_id` | `uuid` | FK -> users |
| `created_at` | `timestamptz` |  |

#### `webhook_deliveries`

Delivery attempts and responses per webhook event, for retry handling and debugging.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `tenant_id` | `uuid` | FK -> tenants |
| `webhook_endpoint_id` | `uuid` | FK -> webhook_endpoints |
| `event_type` | `varchar(50)` |  |
| `payload` | `jsonb` | Sent payload |
| `response_status` | `integer` | HTTP status code |
| `response_body` | `text` | Truncated response |
| `attempt_number` | `integer` | Retry count |
| `delivered_at` | `timestamptz` |  |

## Developer Platform (planned definitions)

#### `platform_alerts`

Platform and tenant-scoped operational/security alerts generated automatically by Developer Platform detection paths. Operators can acknowledge and resolve rows; alerts are not manually created.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `alert_code` | `varchar(80)` | Machine-readable code from the alert catalog |
| `severity` | `varchar(10)` | `critical`, `warning`, `info` |
| `tenant_id` | `uuid` | Nullable FK -> tenants; null for platform-level alerts |
| `source_module` | `varchar(80)` | Module key that raised the alert |
| `title` | `varchar(200)` | Human-readable summary |
| `detail` | `text` | Nullable additional context |
| `created_at` | `timestamptz` | NOT NULL |
| `auto_resolved` | `boolean` | NOT NULL, default false |
| `resolved_at` | `timestamptz` | Nullable |
| `resolved_by_id` | `uuid` | Nullable FK -> platform_users(id) |
| `resolved_reason` | `text` | Nullable; required for Critical severity |
| `acknowledged_at` | `timestamptz` | Nullable |
| `acknowledged_by_id` | `uuid` | Nullable FK -> platform_users(id) |
| `auto_dismissed` | `boolean` | NOT NULL, default false; Info alerts dismissed after 48h |

**Index:** `(severity, created_at DESC)`, `(tenant_id, severity)`, `(alert_code)`, partial index on unresolved alerts

## Developer Platform Extensions (planned definitions)

#### `demo_profiles`

Controls demo/trial tenant behavior and the upgrade choices visible to demo customers.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `name` | `varchar(120)` | NOT NULL, UNIQUE |
| `description` | `varchar(500)` | Nullable |
| `trial_duration_days` | `int` | NOT NULL |
| `auto_expire` | `boolean` | NOT NULL, default true |
| `max_employees` | `int` | NOT NULL |
| `demo_storage_limit_gb` | `int` | NOT NULL |
| `demo_ai_token_limit` | `bigint` | NOT NULL |
| `is_active` | `boolean` | NOT NULL, default true |
| `created_by_platform_user_id` | `uuid` | Nullable FK -> platform_users |
| `created_at` | `timestamptz` | NOT NULL |
| `updated_at` | `timestamptz` | Nullable |

#### `demo_profile_modules`

Per-module access level and feature entitlements granted to a demo profile.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `demo_profile_id` | `uuid` | FK -> demo_profiles, NOT NULL |
| `module_catalog_id` | `uuid` | FK -> module_catalog, NOT NULL |
| `access_level` | `varchar(20)` | `full_access`, `view_only`, or `archive` |
| `feature_permissions` | `jsonb` | Map of `feature_key -> enabled` for features inside this module |

**Unique:** `(demo_profile_id, module_catalog_id)`

#### `demo_profile_upgrade_options`

One row per demo profile controlling which paid plans and add-ons a demo tenant may upgrade to.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `demo_profile_id` | `uuid` | FK -> demo_profiles, NOT NULL, UNIQUE (1:1) |
| `allowed_plan_ids` | `jsonb` | Array of allowed `subscription_plans.id` values |
| `allowed_addon_module_keys` | `jsonb` | Array of allowed add-on module keys |
| `hidden_addon_module_keys` | `jsonb` | Array of hidden add-on module keys |
| `addon_visibility` | `jsonb` | Map of `module_key -> "enabled" \| "show_only"` |
| `addon_demo_limits` | `jsonb` | Map of demo-specific limits per add-on |

#### `demo_access_requests`

Public/demo inquiry requests requiring platform-side approval before a demo tenant is created or updated. Request intake only.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `company_name` | `varchar(200)` | NOT NULL |
| `requester_name` | `varchar(160)` | NOT NULL |
| `requester_email` | `varchar(255)` | NOT NULL |
| `requester_phone` | `varchar(50)` | Nullable |
| `requested_subdomain` | `varchar(120)` | Nullable |
| `company_website` | `varchar(255)` | Nullable |
| `country_code` | `varchar(3)` | |
| `requested_company_size_range` | `varchar(30)` | |
| `requested_demo_profile_id` | `uuid` | Nullable FK -> demo_profiles |
| `requested_module_keys` | `jsonb` | Array of requested module keys |
| `requested_access_notes` | `text` | Nullable |
| `status` | `varchar(30)` | `submitted`, `approved`, `rejected`, `converted_to_demo` |
| `source` | `varchar(40)` | e.g. `landing_demo_form` |
| `created_at` | `timestamptz` | |
| `reviewed_at` | `timestamptz` | Nullable |
| `reviewed_by_id` | `uuid` | Nullable FK -> platform_users |
| `rejection_reason` | `varchar(500)` | Nullable |
| `admin_notes` | `text` | Nullable; internal review notes |
| `tenant_visible_note` | `text` | Nullable; sent to applicant on approve/reject |
| `created_tenant_id` | `uuid` | Nullable FK -> tenants; set after approval creates the demo tenant |
| `metadata` | `jsonb` | Nullable; campaign/source context |

#### `subscription_plan_modules`

Explicit package classification for a plan's selected modules - source of truth for base vs optional-addon.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `subscription_plan_id` | `uuid` | FK -> subscription_plans, NOT NULL |
| `module_key` | `varchar(80)` | FK/logical reference -> module_catalog.module_key |
| `package_type` | `varchar(20)` | `base` or `optional_addon` |
| `storage_contribution_gb` | `int` | Nullable |
| `ai_token_contribution` | `bigint` | Nullable |
| `is_active` | `boolean` | NOT NULL, default true |
| `created_at` | `timestamptz` | |

**Unique:** `(subscription_plan_id, module_key)`

#### `subscription_plan_resource_addons`

Resource-only add-ons for a specific plan (not modules) - increase the tenant's shared storage pool and/or AI token allowance.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `subscription_plan_id` | `uuid` | FK -> subscription_plans, NOT NULL |
| `label` | `varchar(120)` | e.g. `Extra Storage Pack` |
| `storage_contribution_gb` | `int` | Nullable |
| `ai_token_contribution` | `bigint` | Nullable |
| `price_by_employee_tier` | `jsonb` | Map of `employee_count_tier -> unit_price` |
| `is_active` | `boolean` | NOT NULL, default true |
| `created_at` | `timestamptz` | |

#### `subscription_plan_price_brackets`

Company-size pricing tiers per plan.

| Column | Type | Notes |
|:-------|:-----|:------|
| `id` | `uuid` | PK |
| `subscription_plan_id` | `uuid` | FK -> subscription_plans, NOT NULL |
| `company_size_range` | `varchar(20)` | e.g. `51-200` |
| `base_plan_monthly_price` | `numeric(12,2)` | NOT NULL |
| `annual_price` | `numeric(12,2)` | NOT NULL; immutable annual price for this plan/company-size bracket |
| `optional_addon_prices` | `jsonb` | Map of `module_key -> monthly_price` |
| `resource_addon_prices` | `jsonb` | Map of `addon_id -> unit_price` |
| `currency` | `varchar(3)` | ISO 4217 |
| `created_at` | `timestamptz` | |

**Unique:** `(subscription_plan_id, company_size_range)`

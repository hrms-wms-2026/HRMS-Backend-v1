# project_ core/ — Summary

**Purpose:** The living architecture and data-model documents for ONEVO. Unlike `workflow/` (dated point-in-time reports), these describe current/target design and must be kept in sync per [[PROCESS_RULES]] rule 2.

**Last updated:** 2026-12-23

## Files

- `ONEVO_Backend_Architecture_Document.md` — backend architecture: layering (Api/Application/Domain/Infrastructure), tenant isolation, authentication/authorization, database, caching, file handling, performance, logging, testing, deployment. Reconciled with the code on 2026-12-23 (SQL Server, session and cookie rules, middleware order, RLS, rate limits, deployment). Planning targets such as the NFR numbers were not measured.
- `ONEVO_HRMS_Frontend_Architecture (1).md` — an old copy of the frontend (Angular) architecture. **Stale; do not use** (the file now says so at the top). The maintained version is `docs/core/ARCHITECTURE.md` in the frontend repo, reconciled with the frontend code on 2026-12-23.
- `SKILL.md` — the full-stack engineering agent skill/rulebook (backend + frontend engineering rules, review checklist, forbidden patterns). This is prescriptive convention, not a description of current implementation state.
- `phase1-table-inventory.md` — column-level definitions for all **231 tables in the code**: 230 in the EF model plus `global_email_directory`, which a migration creates with SQL. Checked by script against the EF model snapshot on 2026-12-23: no missing, extra or mismatched table. Documented tables that are not in the code are kept in its Appendix A.
- `MODULE_MAP.md` — one row per backend feature area, with links to its plans, specs and reports.

## Dev context: `phase1-table-inventory.md` table breakdown

Counted from the inventory on 2026-12-23. The module split is in the inventory's own headings.

| Group | Tables |
|:---|---:|
| Pillar 1 — HR Management | 83 |
| Pillar 2 — Monitoring | 32 |
| Pillar 3 — Work Management | 40 |
| Shared Foundation | 58 |
| Developer Platform | 18 |
| **Total** | **231** |

Earlier versions listed 250 tables and excluded several as Phase 2. The code has moved since: conversations, dashboards, exceptions and tray releases are built and are in the 231. The 131 documented tables that are not in the code (129 never built, 2 removed) are in Appendix A of the inventory. Whether each one is Phase 2 or dropped is Dabi's decision.

## Known drift / open items

- Authentication section of the backend architecture doc was generic/principle-level only until 2026-08-03; now reconciled against the verified flow in `workflow/authentication.md` (see that file's own "Current Gaps and Risks" section for unresolved issues: dead `IJwtTokenService.GenerateDeviceToken`, narrowly-used legacy `RefreshToken` table, the `force-change-password` continue-URL bug on base-domain-triggered forced password changes, no multi-session/device management).
- (Closed 2026-12-23) Remaining backend architecture sections had not been verified against `src/`/`tests/`; they are now, see the last entry.
- (Closed 2026-12-23) `phase1-table-inventory.md` had no structural check against the EF model; it now has one, including columns.
- Frontend architecture doc is unverifiable from this repo (see Files section above).
- **2026-08-03 — Work Management (Projects) backend build started.** `phase1-table-inventory.md`'s Foundation + Projects + Objectives section was reworked (17→14 tables) to match locked business decisions from the Work Management spec: removed `workspaces`/`workspace_roles`/`workspace_members` (out of scope) and `objective_participants` (superseded by Objective-scoped `project_members`); added `version_statuses`; reworked `projects`/`project_members`/`project_member_invitations`/`versions`/`release_calendar`/`labels`/`project_categories` columns. `entity_assets` is documented but was confirmed **not yet built in code** — first implementation is happening now, scoped to `owner_type = 'project'` only. `objective_categories`/`key_results`/`okr_check_ins` remain documented but deferred (not part of the current Objectives build). See `plans/` for the Work Management foundation-slice plan once written.
- **2026-08-08 — Milestone Membership/Achieve plan closed a two-plan-old documentation gap.** `phase1-table-inventory.md`'s `objective_change_requests` table (shipped 2026-08-04/05 with the milestone-hierarchy plan) had never been added to this inventory; `objectives.reporting_manager_id` was similarly undocumented since the same date. Both were added now, alongside this session's own schema additions (`projects.is_achieved`/`achieved_at`, `objectives.is_achieved`/`achieved_at`). Foundation + Projects + Objectives moves 14→15 tables; Phase 1 total moves 249→250. Rule 2 was followed for this session's own change; the two-plan-old gap was fixed opportunistically while touching the same section, not as a separate audit.
- **2026-08-10 — QA-reported architecture-test CI failure fixed a doc gap, not just a code gap.** Two `ONEVO.Tests.Architecture` tests were failing: `EmployeeLegacyFieldRetirementArchitectureTests.NoApplicationOrInfrastructureCode_ReferencesEmployeeManagerIdOrJobTitleId` false-matched `Objective.ReportingManagerId` (unrelated field, caught by a plain `.Contains("ManagerId")` substring check) — fixed by switching to word-boundary regex. `TenantIsolationArchitectureTests.EveryTenantOwnedEntityTable_HasRlsPolicyCoverage` failed because `objective_change_requests`'s RLS policy (added correctly in `AddObjectiveHierarchyAndChangeRequests`) was written as raw inline SQL instead of through the `TenantTables` array convention the test's source-text parser depends on — fixed with a new migration, `AddObjectiveChangeRequestsRlsPolicyCoverage`, following the same fix already applied once before for `tenant_configuration_template_applications`. Since this is the second time the same RLS-convention gap has bitten the codebase, `ONEVO_Backend_Architecture_Document.md` §3.3.1 (new) now documents the `TenantTables` convention as mandatory with both prior incidents as examples, reinforced in the §3.8 checklist and §5.4 testing section. Migration SQL was verified by applying the full migration chain against a throwaway Postgres 16 Docker container (`dotnet ef database update`) and confirming `pg_policies` shows `tenant_isolation` live on the table — not just that the architecture test passed.
- **2026-10-27 — UAT-hardening reconciliation of `ONEVO_Backend_Architecture_Document.md` against `src/`.** Verified and corrected: §1.2 stack (.NET 10, SignalR hubs, hosted background jobs incl. `OutboxProcessor`, Stripe, AWS Rekognition, JWT bearer for the tray agent, actual CI scope); §2.1.1 Api folder layout (`Controllers/Tenant|Public|Webhooks`, `Hubs/`, `Dashboard/`; there is no `Auth/` or `Customer/` folder); §2.1.2 `Common/` subfolders; §3.2 middleware order (added SecurityHeaders, HSTS, Routing, PublicApiRateLimiting, WebActivityTracking, TrayPresenceEnforcement) and MediatR pipeline (added `AdminTenantContextBehavior`); §6.1 CI (integration jobs are non-blocking) and the local `../dev-env` quality/security gate. Added §4.2.1 (explicit endpoint authorization, no fallback policy) and §4.2.2 (rich-text active-content rule). Documented gap: `/health/ready` registers only an `"api"` self-check, no dependency checks (§7.2). §3.3.1 RLS `TenantTables` convention re-verified against `TenantIsolationArchitectureTests` and still accurate. Not re-verified this pass: §3.4 auth flow detail, §4.4–4.10 NFR targets, `phase1-table-inventory.md`.

- **2026-10-28 — `MODULE_MAP.md` added.** One row per `Application/Features/` area: what it does, sub-features, and where its plans/specs/reports are. Written while restructuring `docs/` (see `docs/reports/documentation/2026-10-28-docs-and-code-gap-audit.md`).
- **2026-12-23 — Core documents synced with the code before Phase 2 planning (DEC-280).** Code read at `origin/development` `fe4efaf76`; documents only, no code change. Inventory rebuilt from the EF model (109 tables were missing; 131 documented tables are not in the code). Architecture document corrected for the PostgreSQL to SQL Server move and everything that changed with it. `authentication.md`, `MODULE_MAP.md`, `SKILL.md` and `docs/development/` corrected too. Details: `docs/superpowers/plans/finished/2026-12-23/2026-12-23-phase1-core-docs-sync.md`.

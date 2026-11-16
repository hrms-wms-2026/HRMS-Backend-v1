# Azure DevOps → Crownus Dashboard and Work Tree Integration: Design

**Date:** 2026-11-16 · **Status:** approved product direction; design for implementation review · **Owner:** Dabi
**Decisions:** DEC-023 and DEC-026 in `onexso\todo\DECISIONS.md`

## 1. Intent

Customers that already run engineering work in Azure DevOps must not have to recreate or update the same work in Crownus. Azure DevOps remains the execution system for boards, repositories, pull requests and pipelines. Crownus remains the system of record for employees, organization structure, attendance, leave and capacity, and becomes the combined management view.

Phase 1 imports a read-only external projection of selected Azure DevOps projects. Existing Crownus dashboard widgets and the Work tree read a unified view of Crownus-owned and Azure-DevOps-owned work. Developers continue working in Azure DevOps; managers see work and people context together in Crownus.

```text
Azure DevOps Boards / Repos / Pipelines
                  │ initial import + service hooks + reconciliation
                  ▼
       Tenant-scoped external work projection
                  │
         ┌────────┴────────┐
         ▼                 ▼
 Crownus dashboard    Crownus Work tree
         ▲
         │
Crownus people / leave / attendance / capacity
```

## 2. Goals, non-goals and anti-goals

### Goals — Phase 1

- A tenant administrator can connect one Microsoft Entra-authorized Azure DevOps organization and select the projects/teams to expose in Crownus.
- Azure DevOps projects, work-item hierarchy, iterations, assignments, states and estimates appear in existing Crownus dashboards and the Work tree.
- Azure DevOps changes update Crownus through service hooks, with scheduled reconciliation repairing missed or out-of-order deliveries.
- Every external item clearly shows its source, last sync time and an **Open in Azure DevOps** link.
- Developers never have to update the same status in both products.
- Tenant isolation, Crownus permissions, Azure DevOps project selection and audit logging apply throughout the flow.

### Non-goals — Phase 1

- Writing work items, statuses, comments or assignments back to Azure DevOps.
- Copying Azure DevOps work items into Crownus-owned `WorkTask` rows.
- Replacing Azure Repos, pull-request review, Azure Pipelines or Azure Boards.
- Reading source-code content, secrets, pipeline variables, artifacts or work-item attachments.
- Automatically converting story points into hours.
- Supporting Azure DevOps Server/on-premises; Phase 1 supports Azure DevOps Services only.
- GitHub integration; it remains the separate DEC-016 decision.

### Anti-goals

- A manager seeing data from an Azure DevOps project that the tenant admin did not select.
- One tenant's organization, tokens, hooks or projected work being readable by another tenant.
- A webhook writing directly into core Work Management tables.
- A stale or failed sync being shown as current or healthy.
- A deleted external work item silently deleting Crownus-owned information.
- Measuring a developer's performance from commits, pull requests, telemetry or story points.

## 3. Current state and evidence

- There is no Azure DevOps client, Entra authorization flow, Service Hook receiver or Azure DevOps projection in either application today.
- The dashboard has a code-defined widget catalog and backend providers. Relevant widgets include `active-projects`, `team-progress`, `team-plan-today`, `team-work-vs-task`, `team-module-forecast` and `team-employee-forecast`.
- `GetProjectWorkGraphQueryHandler` currently builds the Work graph only from Crownus projects, objectives/modules, sprints and `WorkTask` entities.
- Platform OAuth configuration has generic provider/configuration concepts, but Azure DevOps is not an approved provider in `PlatformOAuthProviderCatalog`.

Primary code references:

- `src/ONEVO.Application/Features/Dashboard/Layout/Registry/DashboardWidgetRegistry.cs`
- `src/ONEVO.Api/Dashboard/Widgets/WidgetDataProviders.cs`
- `src/ONEVO.Application/Features/WorkManagement/ProjectWorkGraph/Queries/GetProjectWorkGraph/GetProjectWorkGraphQueryHandler.cs`
- Tenant frontend `src/app/modules/dashboard/widgets/widget-registry.ts`
- Tenant frontend `src/app/modules/work/feature/project-network-view/`

## 4. Approaches considered

| Approach | Consequence | Verdict |
|---|---|---|
| Replace Azure DevOps with Crownus | Large migration, developer resistance, and Crownus would have to become a source-control/CI product. | Rejected. |
| Keep both systems disconnected | Managers cannot combine delivery status with leave, attendance and capacity; duplicate reporting remains. | Rejected. |
| Copy Azure DevOps items into Crownus tasks | Two owners create status conflicts, duplicates and unsafe write-back pressure. | Rejected. |
| **Read-only external projection and unified views** | Azure DevOps owns engineering work; Crownus combines it with Crownus people data without duplicate updates. | **Chosen.** |

## 5. Source-of-truth boundary

| Information | Source of truth |
|---|---|
| Employee, department, position, reporting line | Crownus |
| Attendance, leave, availability and working-hour capacity | Crownus |
| Crownus-native projects, modules, sprints and tasks | Crownus |
| Azure DevOps project, Epic, Feature, backlog item, Bug and Task | Azure DevOps |
| Azure DevOps assignment, state, iteration and estimate | Azure DevOps |
| Repositories, pull requests, builds and pipelines | Azure DevOps |
| Combined team/dashboard/tree presentation | Crownus read model |

An external item is never silently promoted into a Crownus-owned item. A future migration or two-way-sync phase requires a separate design and explicit tenant action.

## 6. Authentication and connection ownership

- Use a Microsoft Entra ID app registration. Do not build on legacy Azure DevOps OAuth and do not ask customers for personal access tokens.
- A Crownus Platform Admin configures the platform-level Entra application identifier, callback and credential through the secured provider configuration surface.
- A tenant user with `integrations:manage` performs interactive authorization and selects the Azure DevOps organization and projects.
- Phase 1 uses delegated access for setup and read APIs. Refresh tokens are encrypted through the existing encryption service and never returned to either frontend.
- If long-running sync later moves to an application identity, the service principal must be explicitly added to the Azure DevOps organization with read-only access to only selected projects.
- Revocation, tenant disable, project deselection or an Azure DevOps 401 marks the connection `reauth_required` or `disabled`; it never silently falls back to a PAT.

Microsoft guidance at design time:

- Microsoft Entra authentication: <https://learn.microsoft.com/en-us/azure/devops/integrate/get-started/authentication/entra?view=azure-devops>
- Legacy Azure DevOps OAuth retirement: <https://learn.microsoft.com/azure/devops/integrate/get-started/authentication/azure-devops-oauth?view=azure-devops>

## 7. Tenant configuration and mapping

1. Tenant admin selects **Connect Azure DevOps** and completes Entra authorization.
2. Crownus lists organizations the authorized identity may administer/read.
3. Admin selects one organization and one or more projects, optionally narrowed to Azure DevOps teams.
4. Each external project maps one-to-one to a Crownus project. The admin selects an existing Crownus project or creates a read-only integration project shell with explicit Crownus project members. Phase 1 has no external-only project with a separate authorization model and does not map multiple Azure DevOps projects to one Crownus project.
5. Admin chooses the hierarchy profile and estimate unit.
6. Crownus previews employee identity matches. Ambiguous matches must be resolved or left explicitly unmapped; unmatched identities do not block import and remain external-only identities without Crownus HR/attendance enrichment.
7. Admin confirms; Crownus queues the initial import and reports progress.

### Hierarchy profiles

Azure DevOps process templates and custom work-item types differ. Do not hard-code one universal hierarchy. Seed Agile, Scrum and Basic profiles, and allow a tenant mapping from Azure DevOps work-item categories/types to:

- `group` — Epic or another high-level grouping
- `module` — Feature or configured grouping
- `work_item` — User Story, Product Backlog Item, Requirement or Issue
- `bug`
- `task`

Unknown/custom types remain visible as `work_item` with their original type label; they are not dropped.

Custom Azure DevOps states use the provider's state category as the default normalization. During setup, the tenant may override each discovered state into Crownus `not_started`, `active` or `done`, plus an independent `blocked` signal used for attention views. Unmapped new states make affected aggregates `partial` until reviewed; they never silently count as completed.

### Team scope

Project selection is the security boundary. Optional team selection narrows imported work to the union of that team's configured area paths and iterations. Work items included by overlapping selected teams are de-duplicated by organization + project + work-item ID. A webhook for an item outside the current selected scope is acknowledged but not projected; reconciliation applies the same filter.

### Estimate units

- `hours` — use Original Estimate / Remaining Work / Completed Work when configured.
- `story_points` — show story points separately; never merge them into hour totals.
- `count_only` — show item counts and status when estimates are absent or inconsistent.

No global story-point-to-hour conversion exists.

## 8. External projection model

Use new tenant-scoped projection tables, not core Work Management entities. Exact names belong in the implementation plan, but the model must represent:

- **Connection:** tenant, Entra/Azure organization identifiers, status, encrypted credential reference, selected projects, last success/attempt and safe error code.
- **Project mapping:** external organization/project/team IDs, required one-to-one Crownus project ID, hierarchy profile, state mapping, estimate mode and active state.
- **Identity mapping:** Azure identity descriptor/ID, Crownus employee ID, match method, verification state and timestamps.
- **Iteration:** external path/ID, parent path, start/end dates and state.
- **Work item:** external ID, revision, type/category, title, state/category, assignee, parent ID, iteration, area path, estimates, dates, URL and tombstone state.
- **Pull-request summary (Phase 1B):** repository/PR identifiers, title, status, reviewer summary, target branch, URL and linked work-item IDs. No code content.
- **Build summary (Phase 1B):** pipeline/build identifiers, status/result, finish time, URL and linked work-item/repository IDs. No logs, variables or artifacts.
- **Delivery receipt:** event/delivery identifier, type, received/processed timestamps, outcome and retry count for idempotency and operations.

All projection tables carry `TenantId`; repositories require tenant predicates and SQL Server RLS coverage. External IDs are unique only inside tenant + organization scope.

## 9. Initial import, events and reconciliation

### Initial import

- Queue a background import; do not perform it inside the setup HTTP request.
- Import selected project metadata, area/iteration trees, configured work-item fields/relations and active/recent work. Pull-request/build summaries start in Phase 1B.
- Cursor/page through APIs and honor provider rate-limit/retry headers.
- Expose `queued`, `running`, `partial`, `succeeded` or `failed` to the tenant admin.

### Service Hooks

Subscribe only to required events:

- work item created, updated, deleted and restored;
- Phase 1B only: pull request created/updated/merge attempted;
- Phase 1B only: build completed and pipeline run/stage changes when delivery widgets are enabled.

The HTTPS receiver authenticates a per-connection high-entropy secret, resolves tenant/connection from server-owned subscription data, caps payload size, persists a receipt and returns quickly. Processing is asynchronous. Delivery IDs and work-item revisions make duplicates and out-of-order events safe.

Event reference: <https://learn.microsoft.com/en-us/azure/devops/service-hooks/events?view=azure-devops>

### Reconciliation

- Run scheduled incremental reconciliation even when hooks are healthy.
- Re-fetch current/changed iteration work and compare revisions.
- Repair missed deliveries and mark stale projections visibly.
- Apply bounded exponential backoff with jitter for 429/503 responses and respect `Retry-After`.
- Repeated failures change connection health and alert integration administrators without flooding them.

## 10. Dashboard mapping

Existing widget layout remains. Providers query a unified read service combining Crownus-native work with authorized external projections. Responses preserve `source`, `externalUrl`, `syncState` and `lastSyncedAt`.

| Existing widget | Azure DevOps contribution |
|---|---|
| Active projects | Selected/mapped projects and current iteration status. |
| Team progress | Counts or estimates grouped by mapped status and assignee. Hours and points never mix. |
| Team plan today | Current-iteration assigned items and due/changed-today indicators, combined with Crownus leave/availability. |
| Team work vs task | Crownus worked time against external completed/remaining **hours only**; points/counts use a separate presentation. |
| Team module forecast | External hierarchy, dates and historical throughput when sufficient; otherwise `insufficient_data`. |
| Team employee forecast | Assigned external work plus Crownus availability; same estimate-unit rules. |
| Action center | Blocked work, failed builds and review requests within the viewer's authorized mapped projects. |
| Team attendance/status | Crownus remains the source; external work adds context but never changes attendance state. |

Mixed widgets allow `All`, `Crownus` and `Azure DevOps` filters and show a stale-data banner when connection health is not current.

## 11. Work tree mapping

The Work graph composes Crownus nodes and projected external nodes; it does not mutate the Crownus hierarchy.

| Azure DevOps concept | Crownus presentation |
|---|---|
| Selected project | Project root or mapped Crownus project |
| Area/group/Epic | Configured group/module node |
| Feature | Module node |
| User Story / Product Backlog Item / Requirement | Work-item node |
| Bug | Bug-styled work-item node |
| Task | Task/subtask node |
| Iteration path | Metadata, badge and filter on the canonical hierarchy node; a separate iteration view may group the same node without copying it |
| Parent/child relation | Contains link |
| Pull request | Badge/detail link on related work, not a tree node |
| Build/pipeline result | Badge/detail link on work/project, not a tree node |

External node IDs are namespaced, for example `azure-devops:{connectionId}:work-item:{id}`. Nodes are read-only, show an Azure DevOps badge and open Crownus details with an explicit **Open in Azure DevOps** action.

Each work item has one canonical tree position under its Azure parent hierarchy. Iteration is metadata and a filter/grouping view, not a second canonical parent. This avoids duplicate nodes and double-counted aggregates when an item has both a parent and an iteration.

Event behavior:

- create/restore → add or restore node;
- state/assignee/estimate update → refresh node and aggregates;
- parent/iteration change → move projected relationship after validation;
- delete → tombstone/hide, retaining delivery/audit history;
- PR/build update → refresh badges and action-center signals.

## 12. Identity, visibility and authorization

- Match immutable Azure DevOps/Entra identifiers where available. Email is a candidate match, not automatic proof.
- Unique verified-email matches may be suggested; tenant admins confirm ambiguous matches. Unmatched identities remain external and receive no Crownus HR/attendance data.
- A viewer sees external data only when the tenant selected that project and Crownus dashboard/Work Management authorization allows the view.
- Phase 1 does not reproduce every Azure DevOps per-user ACL. Setup clearly states that selected project summaries become visible according to Crownus permissions. Never expose source content, attachments or sensitive comments.
- Setup/disable/remap requires `integrations:manage`; viewing reuses current dashboard and Work Management gates, never role-name checks.
- Configure, connect, disconnect, selection, identity mapping and resync commands are audited without tokens or hook secrets.
- The delegated credential is owned by the current connection authorizer. Any other tenant user with `integrations:manage` may explicitly reauthorize and take over the connection; replacement is audited and invalidates the prior stored credential. Loss of the authorizer's access moves the connection to `reauth_required` rather than silently changing identity.

## 13. Operations and failure behavior

Connection health is one of `healthy`, `syncing`, `delayed`, `partial`, `reauth_required`, `disabled` or `failed`.

Tenant operations show selected projects, last success/attempt, next reconciliation, pending deliveries, safe error and manual resync. Platform Admin sees aggregate health and correlation IDs, not customer work-item titles by default.

Logs/traces include tenant ID, connection ID, operation, provider request correlation ID and delivery ID. They exclude tokens, hook credentials, work-item descriptions/comments and HR data. Dead-lettered deliveries are retried only through an audited action.

Project deselection hides its projection immediately and stops its subscriptions. Hidden projection rows are retained for 30 days to support safe reconnect and then purged by a tenant-scoped background job; audit records follow the platform audit-retention decision and are not purged with projection data. Full connection removal revokes credentials where supported, hides all external data immediately and applies the same 30-day projection purge.

## 14. Screens and journeys

### Tenant Admin — Integrations

- Catalog card and connection health.
- Connect/reauthorize/disconnect.
- Organization/project/team selection.
- Project/hierarchy/estimate mapping.
- Employee identity match review.
- Import progress, last sync and manual resync.

### Manager — Dashboard

- Existing widgets keep their layout.
- Mixed data shows provider filters, source badges and sync state.
- Authorized employee rows combine external assignments with Crownus leave/attendance/capacity.

### Work tree

- Crownus and external nodes appear in one graph.
- External nodes are visibly read-only, preserve provider type and deep-link to Azure DevOps.
- Stale/partial data is visually marked.

### Developer

- No required Crownus status update.
- Continues in Azure DevOps and may use Crownus as a read view.

## 15. Security requirements

- Entra OAuth state is tenant/user/session bound, short-lived and one-time; callback return URLs are local and allowlisted.
- Tokens and hook secrets are encrypted, versioned for rotation and redacted from responses, logs and audit.
- Webhook processing is authenticated, idempotent, size-limited and queued; tenant identity comes only from server-owned subscription mapping.
- Every repository/query is tenant-scoped and covered by SQL Server RLS/live isolation tests.
- Disconnecting stops hooks/sync and prevents projected data from appearing. Retention/removal is an explicit audited operation.
- Provider responses are untrusted input: validate/sanitize lengths, URLs, types, relations and markup.
- Use least privilege; Phase 1 has no code-write, work-item-write, pipeline-write or admin permission.

## 16. Phasing

| Phase | Contents | Boundary |
|---|---|---|
| **0 — Foundation** | Entra provider/configuration, tenant connection, selection, encrypted credentials, health and audit. | No dashboard/tree data. |
| **1 — Read-only MVP** | Import, work-item/iteration projection, identity mapping, hooks, reconciliation, Active Projects + Team Progress, unified tree, source/stale indicators and deep links. | Approved in DEC-026. |
| **1B — Delivery signals** | PR/build summary, Action Center and later widget adaptations where estimate data supports them. | Still read-only. |
| **2 — Controlled actions** | Optional explicit Crownus → Azure DevOps create/link actions, designed separately. | No general two-way sync. |
| **3 — Migration/two-way sync** | Tenant-selectable migration/selective fields with conflict policy. | Requires a new decision/design. |

Phase 1 completes with Active Projects, Team Progress and unified tree working end-to-end with health, authorization and reconciliation. It does not attempt every widget in one PR.

## 17. Phase 1 acceptance criteria

- Tenant admin connects through Microsoft Entra ID, selects projects and completes import without a PAT.
- Unselected projects never appear.
- Create, state update, parent move and iteration move appear after event processing.
- Replaying a delivery does not duplicate nodes or aggregates.
- Reconciliation repairs a skipped delivery.
- Dashboard totals never mix hours, points and counts.
- Attendance/leave remains Crownus-owned while external workload appears alongside it.
- External nodes are read-only, source-labelled and deep-link to Azure DevOps.
- Cross-tenant HTTP and runtime-SQL isolation tests prove connections, mappings, deliveries and projections are isolated.
- Revocation becomes `reauth_required`; stale data is marked and secrets never appear in UI/log/audit.
- Disabling removes external data from unified views without deleting Crownus-owned work.

## 18. Rough size and project split

| Project | Rough size |
|---|---|
| Foundation: Entra connection, selection, credentials, audit | 5–8 developer-days |
| Projection: import, model, identity/hierarchy mapping, reconciliation | 8–12 developer-days |
| Events: hooks, idempotency, queue, retries and health | 5–8 developer-days |
| Dashboard MVP: Active Projects + Team Progress | 5–8 developer-days |
| Unified tree | 4–7 developer-days |
| PR/build signals and remaining widgets | 6–10 developer-days |
| Security, RLS, integration tests, Playwright/UAT and operations | 5–8 developer-days |

**Read-only MVP:** approximately **27–43 developer-days**. PR/build and broad widget coverage can extend the read-only program to approximately **38–61 developer-days**.

An implementation plan must be split by the projects above. Do not assign the whole design as one teammate task or one PR.

## 19. Left to implementation planning

- Exact table/class names following current feature conventions.
- Exact Entra delegated scopes after validating each required endpoint; use the smallest read-only set.
- Initial-import lookback/closed-item retention defaults and per-tenant limits.
- Hook subscription creation and safe secret rotation procedure.
- Exact seeded Agile/Scrum/Basic mappings.
- Reconciliation cadence and request concurrency within tested limits.
- Backward-compatible widget contract evolution.

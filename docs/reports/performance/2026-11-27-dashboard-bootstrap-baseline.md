# Dashboard bootstrap baseline — 2026-11-27

## Scope

Phase 0 baseline for the dashboard manifest/skeleton trial (DEC-117), before source-code changes.

- Frontend: `b42fbf17d67b4f35ae745adb5a988801334154f4` (`feat/dashboard-manifest-skeleton`)
- Backend: `5f81df9940500bba6d84b4e646fb1a960e67c181` (`feat/dashboard-manifest-skeleton`)
- Local Development database and seeded Dapi tenant
- Desktop viewport: 1920 × 1080
- Network profile: 9 Mbps download, 1.5 Mbps upload, 60 ms latency (`cellular4g`)
- One warm local-development run per role; results are comparison baselines, not production capacity figures

## Measurement definition

- **First meaningful card:** time from navigation start until the first real `[data-instance-id]` widget frame had meaningful text or visual content.
- **Last card:** time from navigation start until every rendered widget frame met that condition.
- **CLS:** sum of layout-shift entries without recent user input, sampled one second after the last card.
- **Bootstrap HTTP duration:** Playwright Network duration for the throttled `GET .../bootstrap?breakpoint=desktop` request (network + server), because this branch has no request-scoped server timing counter.
- **Slowest provider proxy:** sequential, unthrottled browser duration for each server-backed `GET /api/v1/dashboard-widgets/{instanceId}/data` endpoint. The current orchestrator logs only failures/timeouts, not successful provider elapsed time.

The reusable measurement scripts and captured Playwright evidence are in the frontend plan's ignored workspace at `.superpowers/sdd/2026-11-27-dashboard-manifest-skeleton-codex-plan/`.

## Baseline results

| Viewer | Visible widget cards | Bootstrap HTTP | SQL count | Slowest server-widget proxy | First card | Last card | CLS |
|---|---:|---:|---|---:|---:|---:|---:|
| Roshan Perera — Employee | 4 | 168 ms | unavailable | `today-total-time` — 68.1 ms | 1,289.9 ms | 1,343.4 ms | 0.000040 |
| Dapi Owner — Manager | 5 | 86 ms | unavailable | `today-total-time` — 96.6 ms | 1,107.8 ms | 1,157.9 ms | 0.003997 |

### Employee card set

1. Today at a glance
2. My weekly progress
3. Today's Schedule
4. Active projects

Action Center/approvals were absent. `My Team` remained visible in the pinned Quick Actions card as expected by DEC-119; that visibility is a separate product question and is out of scope for this trial.

### Manager card set

1. Today at a glance
2. My weekly progress
3. Today's Schedule
4. Action Center
5. Active projects

Action Center included approvals, and `My Team` was present in Quick Actions.

## Instrumentation gap / Phase 4 comparison rule

This backend revision does not contain a request-scoped SQL counter. `PerformanceBehavior` logs only requests over 500 ms, while successful widget providers have no elapsed-time log. Concurrent EF `Executed DbCommand` console lines cannot be attributed reliably to one request, so no SQL count is invented here.

Phase 4 must use the same browser scripts and proxy definitions for an apples-to-apples before/after comparison. SQL count and true per-provider elapsed time remain `unavailable` unless independently instrumented without changing trial behavior; they must not be inferred from interleaved console output.

## Phase 4 trial result — 2026-11-29

### Before / after

The Phase 0 browser profile, viewport and measurement scripts were repeated against backend `1b2af3586` and frontend `71fdaeb0`. The new layout request is `/manifest`; its HTTP duration is compared with the former `/bootstrap` duration because those are the layout-blocking requests in the respective flows.

| Viewer | Cards | Layout HTTP before → after | Slowest server-widget proxy before → after | First card before → after | Last card before → after | Last-card delta | CLS before → after |
|---|---:|---:|---:|---:|---:|---:|---:|
| Roshan Perera — Employee | 4 | 168.0 → 67.3 ms | 68.1 → 66.8 ms | 1,289.9 → 1,162.7 ms | 1,343.4 → 1,191.9 ms | **−11.3%** | 0.000040 → 0.000024 |
| Dapi Owner — Manager | 5 | 86.0 → 94.4 ms | 96.6 → 106.5 ms | 1,107.8 → 1,250.8 ms | 1,157.9 → 1,317.6 ms | **+13.8%** | 0.003997 → 0.000020 |

Both viewers pass the delivery gate: time-to-last-card is not more than 20% slower than baseline, and CLS is below 0.05. The employee improved; the manager slowed by 13.8%, so this is a gate pass rather than a universal speed-improvement claim. SQL count and true server-provider timing remain unavailable for the instrumentation reason recorded above.

### Browser evidence

Evidence is in the frontend worktree at `output/playwright/dashboard-manifest-phase4/`:

- employee and manager My Work before/during/after captures;
- manager My Team before/during/after captures;
- desktop, tablet and mobile employee captures;
- customized-layout loading/loaded captures and a forced-provider-failure capture.

The controlled slow-data captures compared each rendered cell's instance id, CSS-grid row/column and bounding rectangle before and after data settled. Employee My Work (4/4), manager My Work (5/5), manager My Team (5/5), the customized employee layout (4/4), tablet (4/4), and mobile (4/4) were exact matches. The employee customization was saved through the normal UI, validated, then restored through the normal UI; the final original rectangle set was verified.

### Acceptance criteria

| # | Result | Evidence |
|---:|:---:|---|
| 1 | Pass | Exact skeleton/final cell geometry for employee, manager My Work and manager My Team. |
| 2 | Pass | Roshan had 4 skeletons/cards and no Action Center; manager had 5 including Action Center. |
| 3 | Pass | A saved reordered layout produced 4 matching custom skeleton cells with no default-layout flash; original state was restored. |
| 4 | Pass | Desktop, tablet and mobile skeleton/final geometry matched exactly. |
| 5 | Pass | Per-card responses apply independently; forced delay/failure did not block other cards. Observed peak was 2 concurrent server requests for the 2 server-backed employee widgets, below the configured maximum of 4; queue unit tests cover the 4-request ceiling. |
| 6 | Pass | Forced provider failure retained its allocated cell; per-card error/retry behavior is covered by store/frame tests and the remaining cards completed. |
| 7 | Pass | Pre-manifest state contained only the bounded loading status; employee loading exposed no Action Center title or shape. |
| 8 | Pass | Quick Actions was measured before grid mount and the surrounding cell rectangles were identical during/after load. |
| 9 | Pass | Employee CLS 0.000024; manager CLS 0.000020; both below 0.05 with no whole-grid reflow. |
| 10 | Pass | Browser reduced-motion run reported computed skeleton animation name `none`. |
| 11 | Pass | Frontend: zero-warning production build, 6,298/6,298 tests, lint clean. Backend: 8,683/8,683 unit, 847/847 architecture, integration 1,509 passed / 1 explicitly skipped / 0 failed. Existing backend warnings were unchanged. |
| 12 | Pass | Desktop→tablet retained the same instance ids and card text with 0 lazy skeletons after resize; save/reset/breakpoint retention is also covered by store tests. |
| 13 | Pass | Employee −11.3%; manager +13.8%; both within the permitted +20% regression limit. |
| 14 | Pass | Live `/manifest` and `/bootstrap` responses had identical widget rectangles at desktop, tablet and mobile; backend parity suite covers permission variants, customization and retired keys. |

## Recommendation

Keep the trial and proceed to review/open PRs: mandatory criteria 9 and 13 pass, all fourteen acceptance criteria pass, and rollback remains the frontend environment switch. This report does not authorize pushing branches or opening PRs; that remains Dabi's next explicit action.

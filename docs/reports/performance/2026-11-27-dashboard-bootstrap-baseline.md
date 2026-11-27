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

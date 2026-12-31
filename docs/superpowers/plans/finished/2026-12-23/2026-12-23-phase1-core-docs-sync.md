# Phase 1 core documents sync

**Date:** 2026-12-23
**Status:** finished
**Decision:** DEC-280 (code is the truth; change documents only)

## Goal

Make the core documents match the code, so Phase 2 planning can rely on them.

## Source

Code at `origin/development` `fe4efaf76`. Tables come from the EF model snapshot (latest migration `20261221094227_AddClockInRequired`) plus tables created by SQL in migrations.

## What was done

| Document | Change |
|---|---|
| `project_ core/phase1-table-inventory.md` | Rebuilt from the model: 231 tables. 109 were missing; 131 documented tables are not in the code (129 never built, 2 removed) and moved to Appendix A |
| `project_ core/ONEVO_Backend_Architecture_Document.md` | SQL Server, optional Redis, OpenAPI files instead of Swagger, folder trees, middleware order, RLS, cookies, session lifetimes, rate limits, health checks, deployment |
| `workflow/authentication.md` | Cookie names, session rules, ticket eviction, known gaps |
| `project_ core/MODULE_MAP.md`, `SKILL.md`, `SUMMARY.md` | Current areas, rules and counts |
| `project_ core/ONEVO_HRMS_Frontend_Architecture (1).md` | "Do not use" banner; content untouched |
| `docs/README.md`, `docs/development/` | Architecture rule sizes, ports and domains |
| `docs/deployment/background-jobs.md` | Four hosted services that were missing |

The tenant frontend, platform-administration and tray app documents were synced in their own repositories on the same branch name.

## Checks

- Table names and columns in the inventory against the EF model: no missing, extra or mismatched table.
- `dotnet ef migrations has-pending-model-changes`: the snapshot matches the entities.
- Relative links and Mermaid blocks in the changed documents.
- The branch changes only files under `docs/`.

## Not done

- Dated reports, specs and plans stay as written.
- The local ERD tool still targets PostgreSQL and does not compile against the current code. Porting it is a code change.

# Task 40b: sequential row ids for SQL Server

**Date:** 2026-12-14
**Branch:** `perf/task-40b-sequential-ids`
**Decisions:** DEC-168 (split from 40a), DEC-241 (how).

## What changed

- `ONEVO.Domain/Common/SequentialGuid.cs`: `SequentialGuid.NewId()`. Random bytes 0-7, a time-seeded counter in
  bytes 8-15 written so SQL Server's `uniqueidentifier` order (bytes 10-15 first, then 8-9) follows creation
  order. Same layout as EF Core's `SequentialGuidValueGenerator`.
- Every `Id = Guid.NewGuid()` in `src` (472 in 253 files, Application, Infrastructure and Domain) now calls
  `SequentialGuid.NewId()`. `ModuleCatalogPriceHistory.Id`'s default changed the same way.
- `SequentialIdArchitectureTests` fails on a new `Id = Guid.NewGuid()` in `src` (migrations excluded).
- No schema change and no migration. Existing ids stay; old random and new sequential ids mix without problems.

### What stays random

The ids are partly predictable, so they are only row ids. Tokens, codes, CSRF/MFA/legal/workspace challenges,
session keys and correlation ids keep their own random values (`Guid.NewGuid()` or `RandomNumberGenerator`).
The 27 auth, invitation, session and challenge files were checked by hand: in each, the secret is a separate raw
value whose hash is stored; the row id is never sent as a secret, and no link or code embeds an entity id.

### Why not the alternatives

- An EF value-generator convention: ids are set by hand before `SaveChanges`, often so child rows can point at
  them, so a generator would almost never run.
- `Guid.CreateVersion7()`: its time is in bytes 0-7, which SQL Server compares last (`SequentialGuidTests` shows
  version 7 ids out of order under `SqlGuid` comparison).
- A default on `BaseEntity.Id`: EF would generate an id for every entity it loads, and explicit assignment is the
  existing pattern.

## Measured

Local SQL Server 2022, a table clustered on `id uniqueidentifier` (plus `tenant_id`, `created_at`, a 300-character
payload), 200,000 rows inserted in batches of 200 in creation order. Two runs, same machine.

| Ids | Insert time (run 1 / run 2) | Leaf fragmentation | Leaf pages | Page fullness |
|---|---|---|---|---|
| `Guid.NewGuid()` | 13.1 s / 7.9 s | 99.3 % / 99.4 % | 24,501 / 24,426 | 66 % |
| `SequentialGuid.NewId()` | 7.0 s / 5.8 s | 4.1 % / 4.2 % | 16,667 / 16,667 | 97 % |

Sequential ids give a third fewer pages for the same rows, pages nearly full instead of two-thirds full, and
almost no fragmentation, so less I/O and buffer memory per read and fewer page splits on insert. Insert time was
faster in both runs, but local timings are noisy; read it as a direction, not a number.

Not measured: the effect on the real tables. It applies to tables clustered on `id` (all except the nine that 40a
re-keyed, whose new rows land by tenant and time already). Existing random ids keep their fragmentation until the
index is rebuilt; new rows go to the end.

Script: a throwaway F# script against a temporary database (`OnevoDb_bench40b`, dropped after each run).

## Tests

- `SequentialGuidTests` (unit): 10,000 ids sort in creation order by `SqlGuid` (SQL Server's comparison);
  20,000 ids from parallel threads are unique; version 7 ids are not ordered under `SqlGuid`.
- `SequentialIdArchitectureTests`: no `Id = Guid.NewGuid()` left in `src`.
- Full unit and architecture suites.

## Still open from task 40

- The UAT index usage pass: unused `tasks` indexes and the never-read index list for `docs/reports/database/`.
- Rebuilding the existing clustered indexes on UAT/production to remove old fragmentation is optional and can be
  timed with the 40a rebuild window.

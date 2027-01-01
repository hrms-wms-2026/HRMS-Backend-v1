# Bulk Onboarding workspace: implementation plan

Source: "Crownus Bulk Onboarding UI/UX Design" (27 screens) and "Technical Specification" (30 sections), Dec 2026.
Branch: `feature/bulk-onboarding-workspace` in both repositories.

## Decisions

| Topic | Decision |
| --- | --- |
| Run | `bulk_onboarding_batches` is the persistent run (BI-0001). `bulk_onboarding_batch_rows` is the stable record. |
| Canonical values | Every step reads values keyed by field key. Raw cells are kept by column index. Both are encrypted text. |
| Org changes | Staged in `bulk_onboarding_org_proposals`. Published only by the confirmed job, through the existing org commands. |
| Employee creation | Only through `OnboardingDraftWriteService`. Imported extras (phone, birth date, address, bank, emergency contact) travel on the draft so a hire waiting for approval keeps them. |
| Employee updates | Only through the existing employee commands, sent by the worker as the confirming user with permissions loaded live. |
| Draft creation | Happens inside the confirmed job. Nothing appears in the drafts bar before confirmation. |
| Capacity | Free places go to the earliest rows. Only the overflow rows are unresolved. |
| Managers | A row whose manager failed or is waiting is held. It is never onboarded without the manager. |
| Existing employees | Keep current is the default. A blank never clears. A changed live value makes an approval stale. |
| Source file | Stored through `IFileStorageService`, linked to an owner type with no generic read policy, so only the import download endpoint serves it. If storage is unavailable the import continues and says the original is unavailable. |
| Old endpoints | preview, resolve-issues and create-drafts are removed with the old wizard. Old batches open as runs. |

## Deviations from the specification

- There are no company custom fields in the product, so that field group does not exist.
- There is no NIC or national ID field on an employee, and no nationality list, so neither can be imported.
- Work email and start date of an existing employee have no write path. They are shown as "cannot be changed here".
- Attempt history is kept on the action row (count, last error, next attempt) instead of a separate attempts table.

## Phases

1. Persistence, run list, resume, archive and restore (screens 01, 01A-01D; R07, R10, R11)
2. Parser, field catalogue, mapping, templates (02-04; F01-F03)
3. Validation, staged org changes, hierarchy, edit (05-08A; F04-F08)
4. Confirm, job, monitor, run detail (09-11; R01, R04-R06, R09)
5. Corrections, comparison, re-approval, updates (12-17; F09, F10, R02, R03)
6. Downloads, history, hardening (11, 18; R08)

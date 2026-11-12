# Part 7: file safety (leave attachment bug, Content-Disposition, F-06 malware scanning)

**Repo:** `HRMS-Backend-v1`. **One branch per task.**
- **Task A:** leave attachment bug, effort S, do first.
- **Task B:** `Content-Disposition`, effort S, do now.
- **Task C:** malware scanning, effort M-L. **Blocked until D6 is decided** (scanner product, and fail-closed or not).

## Precondition

```bash
git merge-base --is-ancestor 8acf7097 HEAD && echo ok
```

If this fails, stop and report.

## Ground rules

- Read `CLAUDE.md`. TDD: write the failing test first and watch it fail for the right reason.
- Never use a shared or cloud database. Do not apply migrations. Do not deploy.
- Never weaken or skip tests, analyzers or architecture tests.
- Work on your own branch and do not merge it. Stop and report if the code disagrees with this plan.

## Current code

- `FileStorageService.cs:~201`: every new `FileRecord` gets `Status = FileRecordStatus.PendingScan`. A comment says a future scan integration must flip it.
- `FileRecordStatus`: `PendingScan`, `Available`, `Quarantined`. A search of `src/` on 2026-11-05 found nothing that assigns `Available` or `Quarantined`.
- `FileStorageService.cs:~485` `OpenReadAsync`: blocks `Quarantined` only. Its comment says this is the funnel every read path goes through; confirm it.
- `NullMalwareScanner`: registered in `Infrastructure/DependencyInjection.cs`, always returns `NotScanned`, never `Clean`. **Do not change it to return `Clean`.** `FileStorageService` does not call the scanner.
- `FilesController.cs`: `return File(download.Content!, download.ContentType);` has no `Content-Disposition`.

## Task A: leave attachments probably always fail (new, not in the audit)

**Claim, from a static read only, so prove it first:** `LeaveRequestSubmissionEvaluator.cs:237` calls `AreAvailableFileRecordsAsync`, implemented in `EfLeaveRequestRepository.cs:~247` and `EfLeaveApprovalRepository.cs:~265`, which count files where `Status == FileRecordStatus.Available`. Since nothing sets `Available`, any leave request with an attachment should fail with `LeaveRequestMessages.FileNotAvailable`. The unit tests (`LeaveRequestSubmissionEvaluatorTests.cs:371`, `LeaveApprovalDecisionServiceTests.cs:321`) mock this to `true`, so they cannot catch it.

**Do:**
1. Write a failing test against the real repository with a `PendingScan` file: integration if Docker is available, otherwise EF InMemory if the repo's tests use it. If it does not fail, stop and report that the claim was wrong.
2. Until a scanner exists, treat "not quarantined" as usable: `f.Status != FileRecordStatus.Quarantined`. Put the rule in one place shared by both repositories, with a comment pointing to Task C.
3. Check that the tenant frontend's leave attachment flow works end to end if you can. Otherwise say it was not checked.

**Task C must revisit this rule.** Note it there when you do this.

## Task B: downloads should not render inline

**Why:** browsers render PDFs and images inline today. The API's `default-src 'none'` CSP and `nosniff` limit script execution, but attachment downloads are a safer default for untrusted files.

**Do:**
- Send `Content-Disposition: attachment` for everything except images, with a safe filename if `FileRecordDto` has one. Keep `nosniff` on every download, not only the avatar branch.
- Find other download routes before changing anything, such as `GetTaskFileQueryHandler` and conversation attachments.
- Consider SVG: if any allowlisted image type is SVG, treat it as non-image. Check `UploadPurposeCatalog`.

**Check first (tenant frontend, read only):** does any screen embed a file by URL, such as `<iframe src>`, `<embed>` or `window.open`? Those would start downloading instead of previewing. `HttpClient` blob fetches are unaffected. If you find one, report it rather than break it.

**Tests first:** a PDF response has `attachment`; an avatar image does not; `nosniff` is present on both.

## Task C: F-06 malware scanning (only after D6)

**Why:** uploaded DOCX, XLSX, PDF and ZIP files are never scanned, so malware can spread inside a customer organisation through a trusted HR platform. Allowlists and magic-byte checks do not detect malicious content inside a valid format. This also carries the old SEC-13 decision gate: `docs/superpowers/plans/next/2026-10-12-pre-uat-audit-wm-sec-findings.md`.

**Outline, to be confirmed against D6:**
1. Implement `IMalwareScanner` for the chosen product. Failure or timeout must not mean clean.
2. Call it after upload completes (see `FileStorageService` near line 201), preferably asynchronously since files can be large. Set `Available` or `Quarantined`, plus `ScanProvider` and `ScanResultCode`.
3. Gate reads in `OpenReadAsync` on `Status == Available`, returning 404 or 409. Reverse Task A's temporary rule here.
4. **Sequence matters.** Every existing file is `PendingScan`. Gating before a backfill makes every file unreadable. Order: deploy the scanner, scan new uploads, backfill existing files, then enable the gate behind a config flag.
5. The frontend must handle "still scanning" for a just-uploaded file. Avatars and attachments are viewed right after upload, so decide how they behave. This is the main design question for an asynchronous scan; write it up first.
6. Drop `application/octet-stream` from `UploadPurposeCatalog` allowlists where possible.

A cloud session cannot deploy a scanner. It can write the integration against an interface and test with a fake, plus a Testcontainers ClamAV test if Docker is available.

**Tests first:**
- Unit: the upload flow calls the scanner. `Infected` means `Quarantined`. A scanner error stays non-available.
- Unit: reads of `PendingScan` and `Quarantined` return 404 or 409 once the gate is on.
- Integration, if available: the EICAR test string uploaded through each purpose ends `Quarantined` and cannot be downloaded.

## Verify

Baseline at `8acf7097`: architecture 755/755, unit 7665/7665. Run long jobs in the background.

```bash
dotnet build src/ONEVO.Api/ONEVO.Api.csproj -c Release
```

```bash
dotnet test tests/ONEVO.Tests.Architecture/ONEVO.Tests.Architecture.csproj -c Release
```

```bash
dotnet test tests/ONEVO.Tests.Unit/ONEVO.Tests.Unit.csproj -c Release
```

Integration suite (needs Docker, run alone; otherwise report NOT RUN):

```bash
dotnet test tests/ONEVO.Tests.Integration/ONEVO.Tests.Integration.csproj -c Release
```

## Done when

- Task A: a real-repository test proves leave attachments work, or the claim is reported as wrong.
- Task B: non-image downloads are attachments, with any inline consumers reported.
- Task C: nothing unscanned or quarantined can be downloaded, and the rollout order is written in the PR.

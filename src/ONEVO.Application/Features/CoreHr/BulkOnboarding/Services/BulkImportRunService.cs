using System.Text.Json;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.Helpers;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.Models;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.RepositoryInterfaces;
using ONEVO.Domain.Features.CoreHr.Entities;
using Fields = ONEVO.Application.Features.CoreHr.BulkOnboarding.Helpers.BulkImportFieldCatalog;

namespace ONEVO.Application.Features.CoreHr.BulkOnboarding.Services;

/// <summary>Opens an import run, checks it, and writes back what the check found. Every command goes through here, so
/// statuses, counts and the archive and processing rules are decided in one place.</summary>
public sealed class BulkImportRunService(
    IBulkImportRepository repository, BulkImportCodec codec, ICurrentUser currentUser, IDateTimeProvider clock)
{
    public const string NotFoundMessage = "This import could not be found.";
    public const string ArchivedMessage = "This import is archived. Restore it before making changes.";
    public const string ProcessingMessage = "This import is being processed. Wait until it finishes, then try again.";
    public const string StaleMessage = "Someone changed this import since you opened it. Reload it and try again.";

    private static readonly HashSet<string> LockedStatuses =
    [
        BulkOnboardingRecordStatus.Queued, BulkOnboardingRecordStatus.Processing, BulkOnboardingRecordStatus.WaitingForPositionApproval,
    ];

    public static bool IsLocked(BulkOnboardingBatchRow record) => LockedStatuses.Contains(record.RecordStatus)
        || record.UpdateStatus is BulkOnboardingUpdateStatus.Queued or BulkOnboardingUpdateStatus.Processing;

    public async Task<Result<BulkOnboardingBatch>> OpenAsync(Guid runId, CancellationToken ct)
    {
        var run = await repository.GetRunAsync(currentUser.TenantId, runId, ct);
        if (run is null)
            return Result<BulkOnboardingBatch>.NotFound(NotFoundMessage);
        if (run.CurrentRevisionNumber == 0)
            await UpgradeAsync(run, ct);
        return Result<BulkOnboardingBatch>.Success(run);
    }

    /// <summary>Opens a run to change it: not archived, not being processed, and still the version the caller saw.</summary>
    public async Task<Result<BulkOnboardingBatch>> OpenForChangeAsync(Guid runId, int? expectedVersion, CancellationToken ct)
    {
        var opened = await OpenAsync(runId, ct);
        if (!opened.IsSuccess)
            return opened;
        var run = opened.Value!;
        if (run.ArchivedAt is not null)
            return Result<BulkOnboardingBatch>.Conflict(ArchivedMessage);
        if (run.RunStatus == BulkOnboardingRunStatus.Processing)
            return Result<BulkOnboardingBatch>.Conflict(ProcessingMessage);
        if (expectedVersion is { } version && version != run.EditVersion)
            return Result<BulkOnboardingBatch>.Conflict(StaleMessage);
        return opened;
    }

    /// <summary>Loads and checks the run. <paramref name="executing"/> is the person the worker is handling right now,
    /// whose data must be checked although it is locked for everyone else.</summary>
    public async Task<BulkImportState> LoadAsync(BulkOnboardingBatch run, CancellationToken ct, Guid? executing = null)
    {
        var state = new BulkImportState
        {
            Run = run,
            Revisions = await repository.ListRevisionsAsync(run.TenantId, run.Id, ct),
            Records = await repository.ListRecordsAsync(run.TenantId, run.Id, ct),
            Proposals = await repository.ListProposalsAsync(run.TenantId, run.Id, ct),
            Decisions = await repository.ListLiveDecisionsAsync(run.TenantId, run.Id, ct),
        };
        await ReconcileDraftsAsync(state, ct);
        await EvaluateAsync(state, ct, executing);
        return state;
    }

    /// <summary>Checks everyone again and updates their status, the revision's counts and the run's counts. Call it after
    /// changing anything staged; it does not save.</summary>
    public async Task EvaluateAsync(BulkImportState state, CancellationToken ct, Guid? executing = null)
    {
        var run = state.Run;
        var revisions = state.Revisions.ToDictionary(r => r.Id, r => (
            Mapping: BulkImportJson.Read<List<BulkImportColumnMapping>>(r.MappingJson),
            Options: BulkImportJson.Read<BulkImportOptions>(r.OptionsJson), Revision: r));
        var rows = await repository.ListLatestRowsAsync(run.TenantId, run.Id, ct);
        var records = state.Records.ToDictionary(r => r.Id);

        state.Candidates = rows.Where(r => r.RecordId is not null && records.ContainsKey(r.RecordId.Value)).Select(row =>
        {
            var record = records[row.RecordId!.Value];
            var (mapping, options, _) = revisions[row.RevisionId];
            var candidate = new BulkImportCandidate
            {
                Record = record,
                Row = row,
                Cells = codec.Cells(row),
                Mapping = mapping,
                Options = options,
                Edits = UsePublishedRecords(codec.Edits(row), state.Proposals),
                Locked = IsLocked(record) && record.Id != executing,
            };
            if (row.LinkReviewRequired)
                candidate.Issues.Add(new BulkImportIssue(BulkImportIssueCodes.LinkReview, null,
                    "We could not match this person to anyone from the earlier file. Say whether they are new or a corrected earlier person."));
            return candidate;
        }).ToList();

        var emails = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var numbers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in state.Candidates)
        {
            Collect(c, Fields.WorkEmail, emails);
            Collect(c, Fields.EmployeeNumber, numbers);
        }

        state.Reference = await repository.LoadReferenceDataAsync(
            run.TenantId, run.LegalEntityId, run.Id, state.Proposals, emails, numbers,
            state.Records.Where(r => r.EmployeeId is not null).Select(r => r.EmployeeId!.Value).ToList(), ct);
        BulkImportEvaluator.Evaluate(state.Candidates, state.Reference, state.Current.DetectDifferences);
        WriteBack(state, executing);
    }

    private static void Collect(BulkImportCandidate c, string key, HashSet<string> into)
    {
        if (c.Edits.GetValueOrDefault(key)?.Value is { } edited)
            into.Add(edited.Trim());
        if (c.Mapping.FirstOrDefault(m => m.FieldKey == key) is { } column && column.Index < c.Cells.Count)
            into.Add(c.Cells[column.Index].Trim());
    }

    /// <summary>Edits made while a department or position was only staged point at the real one once it exists.</summary>
    private static Dictionary<string, BulkImportFieldEdit> UsePublishedRecords(
        Dictionary<string, BulkImportFieldEdit> edits, List<BulkOnboardingOrgProposal> proposals)
    {
        foreach (var (key, edit) in edits.ToList())
            if (BulkImportRef.IsProposal(edit.Value, out var id)
                && proposals.FirstOrDefault(p => p.Id == id)?.PublishedId is { } published)
                edits[key] = edit with { Value = published.ToString() };
        return edits;
    }

    private void WriteBack(BulkImportState state, Guid? executing)
    {
        var now = clock.UtcNow;
        foreach (var c in state.Candidates)
        {
            var (record, row) = (c.Record, c.Row);
            record.DisplayName = Clip(c.Name, 210);
            record.WorkEmail = Clip(Shown(c, Fields.WorkEmail), 255);
            record.EmployeeNumber = Clip(Shown(c, Fields.EmployeeNumber), 100);
            if (c.Locked || record.Id == executing)
                continue;

            row.ValuesEncrypted = codec.Write(c.Values);
            row.DifferencesEncrypted = c.Differences.Count == 0 ? null : codec.Write(c.Differences);
            row.IssuesJson = BulkImportJson.Write(c.Issues);
            row.Classification = c.Blocked ? BulkOnboardingClassification.Unresolved
                : c.Existing is null ? BulkOnboardingClassification.ReadyNew
                : c.Differences.Count > 0 ? BulkOnboardingClassification.Differences
                : BulkOnboardingClassification.Identical;
            row.UpdatedAt = now;

            record.RecordStatus = RecordStatusOf(c);
            if (record.OnboardedAt is null && record.EmployeeUpdatedAt is null)
                record.EmployeeId = c.Blocked ? null : c.Existing?.Id;
            if (record.RecordStatus is BulkOnboardingRecordStatus.Ready or BulkOnboardingRecordStatus.Existing
                or BulkOnboardingRecordStatus.Unresolved && record.UpdateStatus != BulkOnboardingUpdateStatus.Failed)
                record.ErrorMessage = null;
            record.UpdateStatus = UpdateStatusOf(state, c);
            record.UpdatedAt = now;
        }
        RefreshCounts(state);
    }

    private static string RecordStatusOf(BulkImportCandidate c)
    {
        if (c.Record.OnboardedAt is not null)
            return BulkOnboardingRecordStatus.Onboarded;
        if (c.Blocked)
            return BulkOnboardingRecordStatus.Unresolved;
        if (c.Existing is not null)
            return BulkOnboardingRecordStatus.Existing;
        // A failure or a wait stays visible until the person is edited or confirmed again.
        return c.Record.RecordStatus is BulkOnboardingRecordStatus.Failed or BulkOnboardingRecordStatus.WaitingForSeat
            or BulkOnboardingRecordStatus.WaitingForDependency
            ? c.Record.RecordStatus
            : BulkOnboardingRecordStatus.Ready;
    }

    private static string UpdateStatusOf(BulkImportState state, BulkImportCandidate c)
    {
        if (c.Existing is null || c.Blocked)
            return BulkOnboardingUpdateStatus.None;
        var decisions = c.Differences.Select(d => state.DecisionOf(c.Record.Id, d)).ToList();
        if (decisions.Any(BulkImportDecisions.NeedsReview))
            return BulkOnboardingUpdateStatus.NeedsReview;
        if (decisions.Contains(BulkOnboardingDecisionChoice.ApplyProposal))
            return c.Record.UpdateStatus == BulkOnboardingUpdateStatus.Failed
                ? BulkOnboardingUpdateStatus.Failed : BulkOnboardingUpdateStatus.Approved;
        if (c.Record.EmployeeUpdatedAt is not null)
            return BulkOnboardingUpdateStatus.Updated;
        return decisions.Count > 0 ? BulkOnboardingUpdateStatus.Kept : BulkOnboardingUpdateStatus.Identical;
    }

    /// <summary>Statuses that still need a person to act before the run can be called complete.</summary>
    public static bool IsOutstanding(BulkOnboardingBatchRow r) =>
        r.RecordStatus is BulkOnboardingRecordStatus.Unresolved or BulkOnboardingRecordStatus.Failed
            or BulkOnboardingRecordStatus.WaitingForSeat or BulkOnboardingRecordStatus.WaitingForPositionApproval
            or BulkOnboardingRecordStatus.WaitingForDependency
        || r.UpdateStatus is BulkOnboardingUpdateStatus.Failed;

    public static void RefreshCounts(BulkImportState state)
    {
        var run = state.Run;
        run.TotalRows = state.Records.Count;
        run.OnboardedCount = state.Records.Count(r => r.OnboardedAt is not null);
        run.UpdatedEmployeeCount = state.Records.Count(r => r.EmployeeUpdatedAt is not null);
        run.UnresolvedCount = state.Records.Count(IsOutstanding);
        run.ValidRows = state.Records.Count(r => r.RecordStatus == BulkOnboardingRecordStatus.Ready);
        run.InvalidRows = run.UnresolvedCount;

        var current = state.Current;
        // Once people of a file were confirmed, its numbers stay as they were reviewed: afterwards the new people are
        // employees and would all count as "identical".
        if (current.Status is BulkOnboardingRevisionStatus.Mapped or BulkOnboardingRevisionStatus.Validated)
        {
            var rows = state.Candidates.Where(c => c.Row.RevisionId == current.Id).ToList();
            current.ReadyNewCount = rows.Count(c => c.Row.Classification == BulkOnboardingClassification.ReadyNew);
            current.IdenticalCount = rows.Count(c => c.Row.Classification == BulkOnboardingClassification.Identical);
            current.DifferenceCount = rows.Count(c => c.Row.Classification == BulkOnboardingClassification.Differences);
            current.UnresolvedCount = rows.Count(c => c.Row.Classification == BulkOnboardingClassification.Unresolved);
        }

        if (run.RunStatus != BulkOnboardingRunStatus.Processing)
            run.RunStatus = RunStatusOf(state);
    }

    public static string RunStatusOf(BulkImportState state)
    {
        var records = state.Records;
        var progress = records.Any(r => r.OnboardedAt is not null || r.EmployeeUpdatedAt is not null);
        if (state.Revisions.All(r => r.Status == BulkOnboardingRevisionStatus.Uploaded))
            return BulkOnboardingRunStatus.Draft;

        var remaining = records.Any(r => IsOutstanding(r) || r.RecordStatus == BulkOnboardingRecordStatus.Ready
            || r.UpdateStatus is BulkOnboardingUpdateStatus.NeedsReview or BulkOnboardingUpdateStatus.Approved);
        if (!remaining && state.Current.Status != BulkOnboardingRevisionStatus.Uploaded)
            return BulkOnboardingRunStatus.Completed;
        if (progress)
            return BulkOnboardingRunStatus.PartiallyCompleted;
        return records.Count > 0 && records.All(r => r.RecordStatus is BulkOnboardingRecordStatus.Failed
                or BulkOnboardingRecordStatus.Unresolved or BulkOnboardingRecordStatus.Existing)
            && records.Any(r => r.RecordStatus == BulkOnboardingRecordStatus.Failed)
            ? BulkOnboardingRunStatus.Failed
            : BulkOnboardingRunStatus.InReview;
    }

    /// <summary>People who waited for a seat or an approval, or whose draft was finished in the onboarding wizard, get
    /// the outcome that happened there.</summary>
    private async Task ReconcileDraftsAsync(BulkImportState state, CancellationToken ct)
    {
        var open = state.Records.Where(r => r.OnboardedAt is null && r.OnboardingDraftId is not null
            && r.RecordStatus is not (BulkOnboardingRecordStatus.Queued or BulkOnboardingRecordStatus.Processing)).ToList();
        if (open.Count == 0)
            return;
        var drafts = await repository.GetDraftsAsync(
            state.Run.TenantId, open.Select(r => r.OnboardingDraftId!.Value).ToList(), ct);
        foreach (var record in open)
        {
            var draft = drafts.GetValueOrDefault(record.OnboardingDraftId!.Value);
            if (draft?.Status == OnboardingDraftStatus.Finalized)
            {
                if (await repository.FindEmployeeIdByEmailAsync(state.Run.TenantId, draft.LegalEntityId, draft.WorkEmail, ct) is { } employeeId)
                    MarkOnboarded(state, record, employeeId);
            }
            else if (draft is null || draft.Status == OnboardingDraftStatus.Cancelled)
            {
                record.OnboardingDraftId = null;
                if (record.RecordStatus is BulkOnboardingRecordStatus.WaitingForSeat or BulkOnboardingRecordStatus.WaitingForPositionApproval)
                    MarkFailed(record, "The onboarding draft was cancelled. Confirm this person again to onboard them.");
            }
            else if (record.RecordStatus == BulkOnboardingRecordStatus.WaitingForPositionApproval
                && draft.Status != OnboardingDraftStatus.WaitingForPositionApproval)
            {
                MarkFailed(record, "The position approval was rejected. Choose another position or ask for approval again.");
            }
        }
    }

    public void MarkOnboarded(BulkImportState state, BulkOnboardingBatchRow record, Guid employeeId)
    {
        if (record.OnboardedAt is not null)
            return;
        record.EmployeeId = employeeId;
        record.OnboardedAt = clock.UtcNow;
        record.RecordStatus = BulkOnboardingRecordStatus.Onboarded;
        record.ErrorMessage = null;
        state.Current.CreatedEmployeeCount++;
        state.Run.LastActivityAt = clock.UtcNow;
    }

    public static void MarkFailed(BulkOnboardingBatchRow record, string message)
    {
        record.RecordStatus = BulkOnboardingRecordStatus.Failed;
        record.ErrorMessage = message;
    }

    /// <summary>Records that the staged data changed, so older screens and plans are recognised as out of date.</summary>
    public void Touch(BulkOnboardingBatch run)
    {
        run.EditVersion++;
        run.LastActivityAt = clock.UtcNow;
        run.UpdatedAt = clock.UtcNow;
    }

    /// <summary><paramref name="summary"/> may name fields and counts, never a value from the file.</summary>
    public void Log(BulkOnboardingBatch run, string eventType, string summary, int? revisionNumber = null, Guid? recordId = null) =>
        repository.Add(new BulkOnboardingEvent
        {
            Id = Guid.NewGuid(),
            TenantId = run.TenantId,
            BatchId = run.Id,
            RevisionNumber = revisionNumber ?? (run.CurrentRevisionNumber == 0 ? null : run.CurrentRevisionNumber),
            RecordId = recordId,
            EventType = eventType,
            Summary = summary,
            ActorUserId = currentUser.UserId,
            CreatedById = currentUser.UserId,
            CreatedAt = clock.UtcNow,
        });

    /// <summary>Turns an import made with the first version of the wizard into a run: its rows become revision 1.</summary>
    private async Task UpgradeAsync(BulkOnboardingBatch run, CancellationToken ct)
    {
        var records = await repository.ListRecordsAsync(run.TenantId, run.Id, ct);
        var raw = records.ToDictionary(r => r.Id,
            r => JsonSerializer.Deserialize<Dictionary<string, string>>(r.RawDataJson) ?? []);
        var headers = raw.Values.SelectMany(r => r.Keys).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var oldMapping = JsonSerializer.Deserialize<Dictionary<string, string?>>(run.ColumnMappingJson ?? "{}") ?? [];
        var resolutions = BulkOnboardingResolutionStateSerializer.Deserialize(run.ResolutionStateJson);
        var mapping = headers.Select((header, index) => new BulkImportColumnMapping(index, oldMapping
            .FirstOrDefault(m => string.Equals(m.Value, header, StringComparison.OrdinalIgnoreCase) && Fields.Find(m.Key) is not null).Key)).ToList();
        var mapped = mapping.Any(m => m.FieldKey is not null);

        var revision = new BulkOnboardingRevision
        {
            Id = Guid.NewGuid(),
            TenantId = run.TenantId,
            BatchId = run.Id,
            RevisionNumber = 1,
            Status = mapped ? BulkOnboardingRevisionStatus.Validated : BulkOnboardingRevisionStatus.Uploaded,
            FileName = run.OriginalFileName,
            FileFormat = Path.GetExtension(run.OriginalFileName).TrimStart('.').ToLowerInvariant() is "xlsx" ? "xlsx" : "csv",
            ColumnsJson = BulkImportJson.Write(headers),
            MappingJson = mapped ? BulkImportJson.Write(mapping) : null,
            OptionsJson = BulkImportJson.Write(new BulkImportOptions
            {
                DefaultEmploymentType = run.DefaultEmploymentType,
                DefaultWorkModeId = run.DefaultWorkModeId,
                DefaultChecklistTemplateId = run.DefaultChecklistTemplateId,
                // The first version read 12/3/2026 as 3 December, so its files keep that meaning.
                DateFormats = new() { [Fields.StartDate] = BulkImportDateFormats.MonthFirst },
            }),
            FileRowCount = records.Count,
            CreatedEmployeeCount = records.Count(r => r.OnboardedAt is not null),
            UploadedById = run.CreatedByUserId,
            CreatedById = run.CreatedByUserId,
            CreatedAt = run.CreatedAt,
        };
        repository.Add(revision);

        foreach (var record in records)
        {
            var original = raw[record.Id];
            var resolved = BulkOnboardingResolutionStateSerializer.BuildEffectiveRawData(original, oldMapping, resolutions, record.RowNumber);
            var edits = new Dictionary<string, BulkImportFieldEdit>();
            foreach (var field in oldMapping.Keys.Where(k => Fields.Find(k) is not null))
            {
                var before = oldMapping[field] is { } column ? original.GetValueOrDefault(column) : null;
                var after = resolved.GetValueOrDefault($"__override_{field}")
                    ?? (oldMapping[field] is { } mappedColumn ? resolved.GetValueOrDefault(mappedColumn) : null);
                // "Use this existing department" was saved as the chosen record's id.
                if (BulkOnboardingResolutionStateSerializer.FindValueMap(resolutions, field, after ?? before)?.TargetId is { Length: > 0 } target)
                    after = target;
                if (after is not null && after != before)
                    edits[field] = new BulkImportFieldEdit(after, before, run.CreatedByUserId, run.UpdatedAt ?? run.CreatedAt);
            }
            repository.Add(new BulkOnboardingRevisionRow
            {
                Id = Guid.NewGuid(),
                TenantId = run.TenantId,
                BatchId = run.Id,
                RevisionId = revision.Id,
                RecordId = record.Id,
                RowNumber = record.RowNumber,
                SheetRowNumber = record.RowNumber + 1,
                CellsEncrypted = codec.Write(headers.Select(h => original.GetValueOrDefault(h) ?? string.Empty).ToList()),
                EditsEncrypted = edits.Count == 0 ? null : codec.Write(edits),
                CreatedById = run.CreatedByUserId,
                CreatedAt = run.CreatedAt,
            });
            record.LatestRevisionNumber = 1;
            record.RawDataJson = "{}";
        }

        run.CurrentRevisionNumber = 1;
        await repository.SaveChangesAsync(ct);
        if (mapped)
        {
            await LoadAsync(run, ct);
            await repository.SaveChangesAsync(ct);
        }
    }

    private static string? Shown(BulkImportCandidate c, string key) => c.Values.GetValueOrDefault(key)?.Display;
    private static string? Clip(string? text, int length) =>
        string.IsNullOrWhiteSpace(text) ? null : text.Length <= length ? text : text[..length];
}

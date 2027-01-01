using ONEVO.Application.Common.Authorization;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.DTOs.Responses;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.Helpers;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.Models;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.RepositoryInterfaces;
using ONEVO.Domain.Features.CoreHr.Entities;
using Fields = ONEVO.Application.Features.CoreHr.BulkOnboarding.Helpers.BulkImportFieldCatalog;

namespace ONEVO.Application.Features.CoreHr.BulkOnboarding.Services;

/// <summary>Turns staged data into what the screens receive. Hidden values are decided here and nowhere else: bank
/// details need the sensitive-data permission, and a bank account number is always masked.</summary>
public sealed class BulkImportMapper(BulkImportCodec codec, ICurrentUser currentUser)
{
    public bool CanReadSensitive => currentUser.HasPermission(PermissionCatalog.Employees.ReadSensitive);

    public static string Mask(string? text) =>
        string.IsNullOrEmpty(text) ? string.Empty : text.Length <= 4 ? "••••" : "••••" + text[^4..];

    public static BulkImportRunRef Ref(BulkOnboardingBatch run) =>
        new(run.Id, run.RunNumber, run.CurrentRevisionNumber, run.EditVersion, run.CurrentStep, run.RunStatus);

    public static BulkImportFieldResponse Field(BulkImportField f) => new(f.Key, f.Label, f.Category, f.DataType, f.Required, f.Sensitive);

    public BulkImportIssueResponse Issue(BulkImportIssue i) => new(
        i.Code, BulkImportIssueGroups.For(i.Code), i.FieldKey, Fields.Find(i.FieldKey)?.Label, i.Message, i.Blocking, i.RelatedId);

    public static BulkImportStatusCounts Counts(IReadOnlyCollection<BulkOnboardingBatchRow> records) => new(
        records.Count,
        records.Count(r => r.RecordStatus == BulkOnboardingRecordStatus.Ready),
        records.Count(BulkImportRunService.IsOutstanding),
        records.Count(r => r.RecordStatus == BulkOnboardingRecordStatus.Existing),
        records.Count(r => r.OnboardedAt is not null),
        records.Count(r => r.RecordStatus.StartsWith("waiting", StringComparison.Ordinal)),
        records.Count(r => r.RecordStatus == BulkOnboardingRecordStatus.Failed || r.UpdateStatus == BulkOnboardingUpdateStatus.Failed),
        records.Count(r => r.RecordStatus is BulkOnboardingRecordStatus.Queued or BulkOnboardingRecordStatus.Processing
            || r.UpdateStatus is BulkOnboardingUpdateStatus.Queued or BulkOnboardingUpdateStatus.Processing),
        records.Count(r => r.UpdateStatus == BulkOnboardingUpdateStatus.NeedsReview),
        records.Count(r => r.UpdateStatus == BulkOnboardingUpdateStatus.Approved),
        records.Count(r => r.EmployeeUpdatedAt is not null));

    /// <summary>Distinct people per issue group.</summary>
    public static IReadOnlyDictionary<string, int> Groups(IEnumerable<BulkOnboardingRevisionRow> rows) =>
        rows.SelectMany(r => BulkImportCodec.Issues(r).Where(i => i.Blocking)
                .Select(i => BulkImportIssueGroups.For(i.Code)).Distinct())
            .GroupBy(g => g).ToDictionary(g => g.Key, g => g.Count());

    public BulkImportRecordListItem Record(BulkOnboardingBatchRow record, BulkOnboardingRevisionRow? row)
    {
        var values = row is null ? [] : codec.Values(row);
        return new BulkImportRecordListItem(
            record.Id, record.RowNumber, record.DisplayName, record.WorkEmail, record.EmployeeNumber, record.RecordStatus, record.UpdateStatus,
            values.GetValueOrDefault(Fields.Department)?.Display, values.GetValueOrDefault(Fields.Position)?.Display,
            values.GetValueOrDefault(Fields.ReportingManager)?.Display,
            row is null || record.OnboardedAt is not null ? [] : BulkImportCodec.Issues(row).Select(Issue).ToList(), record.ErrorMessage,
            record.EmployeeId, record.LatestRevisionNumber, row is null ? 0 : codec.Differences(row).Count(d => d.CanApply),
            record.OnboardedAt, record.EmployeeUpdatedAt, record.UpdatedAt ?? record.CreatedAt);
    }

    public IReadOnlyList<BulkImportDifferenceResponse> Differences(BulkImportState state, BulkImportCandidate candidate) =>
        candidate.Differences.Where(d => CanReadSensitive || !Fields.Get(d.FieldKey).Sensitive)
            .Select(d => new BulkImportDifferenceResponse(
                d.FieldKey, Fields.Get(d.FieldKey).Label, Shown(d.FieldKey, d.CurrentDisplay), Shown(d.FieldKey, d.ProposedDisplay),
                d.Source, d.CanApply, d.Reason, state.DecisionOf(candidate.Record.Id, d))).ToList();

    public BulkImportRecordResponse RecordDetail(BulkImportState state, BulkImportCandidate candidate)
    {
        var differences = candidate.Differences.ToDictionary(d => d.FieldKey);
        var fields = Fields.Allowed(CanReadSensitive).Select(field =>
        {
            var value = candidate.Values.GetValueOrDefault(field.Key);
            var column = candidate.Mapping.FirstOrDefault(m => m.FieldKey == field.Key);
            var edited = candidate.Edits.ContainsKey(field.Key);
            var fromFile = column is not null && column.Index < candidate.Cells.Count ? candidate.Cells[column.Index] : null;
            var hidden = field.Key == Fields.BankAccountNumber;
            var locked = candidate.Record.OnboardedAt is not null || candidate.Existing is not null ? field.ExistingLockReason : null;
            return new BulkImportFieldValueResponse(
                field.Key, field.Label, field.Category, field.DataType, field.Required,
                hidden ? null : value?.Value ?? value?.Raw, Shown(field.Key, value?.Display ?? value?.Raw), value?.Source,
                edited ? Shown(field.Key, fromFile) : null, locked is null, locked,
                Shown(field.Key, differences.GetValueOrDefault(field.Key)?.CurrentDisplay
                    ?? (candidate.Existing is null ? null : value?.Display)),
                column is not null);
        }).ToList();

        var linkable = candidate.Row.LinkReviewRequired
            ? state.Records.Where(r => r.Id != candidate.Record.Id && r.LatestRevisionNumber < candidate.Record.LatestRevisionNumber
                    && BulkImportRunService.IsOutstanding(r))
                .Select(r => new BulkImportLinkCandidate(r.Id, r.RowNumber, r.DisplayName, r.WorkEmail)).ToList()
            : [];
        return new BulkImportRecordResponse(
            Record(candidate.Record, candidate.Row), fields, Differences(state, candidate), linkable, state.Run.EditVersion);
    }

    public static IReadOnlyList<BulkImportProposalResponse> Proposals(
        IReadOnlyList<BulkOnboardingOrgProposal> proposals, BulkImportState? state = null)
    {
        return proposals.Where(p => p.Status != BulkOnboardingProposalStatus.Removed).Select(p =>
        {
            var reference = p.ProposalType == BulkOnboardingProposalType.IncreaseCapacity ? p.PositionId?.ToString() : BulkImportRef.Proposal(p.Id);
            var departmentRef = p.DepartmentId?.ToString() ?? (p.DepartmentProposalId is { } d ? BulkImportRef.Proposal(d) : null);
            var people = state?.Candidates.Count(c => c.Existing is null
                && (c.Value(Fields.Position) == reference || c.Value(Fields.Department) == reference)) ?? 0;
            return new BulkImportProposalResponse(
                p.Id, p.ProposalType, p.Status, p.Name, p.Code, departmentRef,
                state?.Reference.Departments.FirstOrDefault(x => x.Ref == departmentRef)?.Name
                    ?? proposals.FirstOrDefault(x => x.Id == p.DepartmentProposalId)?.Name,
                p.PositionId, p.Capacity, p.BaselineCapacity, p.ErrorMessage, people);
        }).ToList();
    }

    /// <summary>The given people as a file that can be corrected and uploaded again.</summary>
    public async Task<byte[]> ExportAsync(
        IBulkImportRepository repository, BulkOnboardingBatch run, IReadOnlyList<BulkOnboardingBatchRow> records, string format, CancellationToken ct)
    {
        var rows = (await repository.ListLatestRowsAsync(run.TenantId, run.Id, ct)).Where(r => r.RecordId is not null)
            .ToDictionary(r => r.RecordId!.Value);
        var emails = (await repository.ListRecordsAsync(run.TenantId, run.Id, ct)).ToDictionary(r => r.Id, r => r.WorkEmail);
        var values = records.ToDictionary(r => r.Id, r => rows.TryGetValue(r.Id, out var row) ? codec.Values(row) : []);
        var managerEmails = await repository.GetEmployeeEmailsAsync(run.TenantId, values.Values
            .Select(v => BulkImportRef.IsLive(v.GetValueOrDefault(Fields.ReportingManager)?.Value, out var id) ? id : Guid.Empty)
            .Where(id => id != Guid.Empty).Distinct().ToList(), ct);
        var fields = Fields.Allowed(CanReadSensitive)
            .Where(f => f.Required || values.Values.Any(v => v.ContainsKey(f.Key))).ToList();

        string Text(string key, BulkImportFieldValue? value)
        {
            if (value is null)
                return string.Empty;
            // A manager is written as the email, because a name alone is never matched when the file comes back.
            if (key == Fields.ReportingManager && value.Value is not null)
                return (BulkImportRef.IsLive(value.Value, out var employeeId) ? managerEmails.GetValueOrDefault(employeeId)
                    : BulkImportRef.IsRecord(value.Value, out var recordId) ? emails.GetValueOrDefault(recordId) : null) ?? value.Raw ?? string.Empty;
            return (key == Fields.BankAccountNumber ? value.Value : value.Display) ?? value.Raw ?? string.Empty;
        }

        var headers = fields.Select(f => f.Label).Concat([
            BulkImportMappingSuggester.RunIdColumn, BulkImportMappingSuggester.RowIdColumn, BulkImportMappingSuggester.EmployeeIdColumn,
            BulkImportMappingSuggester.RevisionColumn, BulkImportMappingSuggester.IssuesColumn]).ToList();
        return BulkImportExporter.Write(format, "Employees", headers, records.Select(IReadOnlyList<string> (record) =>
        [
            .. fields.Select(f => Text(f.Key, values[record.Id].GetValueOrDefault(f.Key))),
            run.Id.ToString(), record.Id.ToString(), record.EmployeeId?.ToString() ?? string.Empty,
            record.LatestRevisionNumber.ToString(System.Globalization.CultureInfo.InvariantCulture),
            record.OnboardedAt is not null || !rows.TryGetValue(record.Id, out var row) ? record.ErrorMessage ?? string.Empty
                : string.Join(" ", BulkImportCodec.Issues(row).Select(i => i.Message).Append(record.ErrorMessage).Where(m => !string.IsNullOrEmpty(m))),
        ]));
    }

    private static string? Shown(string fieldKey, string? text) =>
        text is not null && fieldKey == Fields.BankAccountNumber ? Mask(text) : text;
}

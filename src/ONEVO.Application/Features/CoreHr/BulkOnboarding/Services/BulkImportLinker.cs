using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.Helpers;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.Models;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.RepositoryInterfaces;
using ONEVO.Domain.Features.CoreHr.Entities;
using Fields = ONEVO.Application.Features.CoreHr.BulkOnboarding.Helpers.BulkImportFieldCatalog;

namespace ONEVO.Application.Features.CoreHr.BulkOnboarding.Services;

/// <summary>Works out which person of the run each row of a corrected file is: by the hidden row id our own downloads
/// carry, else by work email and employee number. Never by name or by position in the sheet.</summary>
public sealed class BulkImportLinker(
    IBulkImportRepository repository, BulkImportCodec codec, ICurrentUser currentUser, IDateTimeProvider clock)
{
    /// <summary>Undoes an earlier linking of the same revision, so its mapping can be changed.</summary>
    public async Task UnlinkAsync(BulkOnboardingBatch run, BulkOnboardingRevision revision, List<BulkOnboardingRevisionRow> rows, CancellationToken ct)
    {
        var linked = rows.Where(r => r.RecordId is not null).ToList();
        if (linked.Count == 0)
            return;
        var records = (await repository.ListRecordsAsync(run.TenantId, run.Id, ct)).ToDictionary(r => r.Id);
        var earlier = new Dictionary<Guid, int>();
        foreach (var previous in (await repository.ListRevisionsAsync(run.TenantId, run.Id, ct)).Where(r => r.RevisionNumber < revision.RevisionNumber))
            foreach (var row in await repository.ListRevisionRowsAsync(run.TenantId, previous.Id, ct))
                if (row.RecordId is { } id)
                    earlier[id] = previous.RevisionNumber;

        await repository.ForgetRecordsAsync(
            run.TenantId, linked.Select(r => r.RecordId!.Value).Where(id => !earlier.ContainsKey(id)).ToList(), ct);
        foreach (var row in linked)
        {
            var record = records[row.RecordId!.Value];
            row.RecordId = null;
            row.LinkReviewRequired = false;
            if (earlier.TryGetValue(record.Id, out var number))
                record.LatestRevisionNumber = number;
            else
                repository.Remove(record);
        }
        await repository.SaveChangesAsync(ct);
    }

    public async Task LinkAsync(
        BulkOnboardingBatch run, BulkOnboardingRevision revision, List<BulkOnboardingRevisionRow> rows,
        IReadOnlyList<BulkImportColumnMapping> mapping, CancellationToken ct)
    {
        var records = await repository.ListRecordsAsync(run.TenantId, run.Id, ct);
        var latestRows = (await repository.ListLatestRowsAsync(run.TenantId, run.Id, ct))
            .Where(r => r.RecordId is not null).ToDictionary(r => r.RecordId!.Value);
        var headers = BulkImportJson.Read<List<string>>(revision.ColumnsJson);
        var runColumn = Find(headers, BulkImportMappingSuggester.RunIdColumn);
        var rowColumn = Find(headers, BulkImportMappingSuggester.RowIdColumn);
        var emailColumn = mapping.FirstOrDefault(m => m.FieldKey == Fields.WorkEmail)?.Index ?? -1;
        var numberColumn = mapping.FirstOrDefault(m => m.FieldKey == Fields.EmployeeNumber)?.Index ?? -1;

        var byId = records.ToDictionary(r => r.Id);
        var byEmail = Index(records, r => r.WorkEmail);
        var byNumber = Index(records, r => r.EmployeeNumber);
        var claimed = new HashSet<Guid>();
        var unmatched = new List<BulkOnboardingRevisionRow>();

        foreach (var row in rows.OrderBy(r => r.RowNumber))
        {
            var cells = codec.Cells(row);
            var match = ByToken(cells) ?? ByIdentity(cells);
            if (match is null || !claimed.Add(match.Id))
            {
                unmatched.Add(row);
                continue;
            }
            KeepMaskedValues(row, cells, latestRows.GetValueOrDefault(match.Id), mapping);
            row.RecordId = match.Id;
            match.LatestRevisionNumber = revision.RevisionNumber;
            // What went wrong before belongs to the earlier file; the new one is checked on its own.
            if (match.RecordStatus == BulkOnboardingRecordStatus.Failed)
                match.RecordStatus = BulkOnboardingRecordStatus.Unresolved;
        }

        // While earlier people are still unresolved and missing from this file, a stranger may be one of them with a
        // corrected email. That is HR's call.
        var mayBeCorrection = records.Any(r => !claimed.Contains(r.Id) && BulkImportRunService.IsOutstanding(r));
        var next = records.Count == 0 ? 1 : records.Max(r => r.RowNumber) + 1;
        foreach (var row in unmatched)
        {
            var record = NewRecord(run, next++, revision.RevisionNumber);
            repository.Add(record);
            row.RecordId = record.Id;
            row.LinkReviewRequired = mayBeCorrection;
        }

        BulkOnboardingBatchRow? ByToken(string[] cells) =>
            rowColumn >= 0 && Guid.TryParse(Cell(cells, rowColumn), out var id)
            && (runColumn < 0 || Cell(cells, runColumn) == run.Id.ToString())
                ? byId.GetValueOrDefault(id) : null;

        BulkOnboardingBatchRow? ByIdentity(string[] cells)
        {
            var email = Cell(cells, emailColumn) is { } e ? byEmail.GetValueOrDefault(e) : null;
            var number = Cell(cells, numberColumn) is { } n ? byNumber.GetValueOrDefault(n) : null;
            if (email is not null && number is not null && email.Id != number.Id)
                return null;
            return email ?? number;
        }
    }

    public BulkOnboardingBatchRow NewRecord(BulkOnboardingBatch run, int rowNumber, int revisionNumber) => new()
    {
        Id = Guid.NewGuid(),
        TenantId = run.TenantId,
        BatchId = run.Id,
        RowNumber = rowNumber,
        LatestRevisionNumber = revisionNumber,
        CreatedById = currentUser.UserId,
        CreatedAt = clock.UtcNow,
    };

    /// <summary>A masked cell of our own download stands for the value we already hold.</summary>
    private void KeepMaskedValues(
        BulkOnboardingRevisionRow row, string[] cells, BulkOnboardingRevisionRow? previous, IReadOnlyList<BulkImportColumnMapping> mapping)
    {
        if (previous is null)
            return;
        var masked = mapping.Where(m => m.FieldKey is not null && Cell(cells, m.Index) is { } text && BulkImportEvaluator.IsMasked(text)).ToList();
        if (masked.Count == 0)
            return;
        var values = codec.Values(previous);
        var edits = codec.Edits(row);
        foreach (var column in masked)
            if (values.GetValueOrDefault(column.FieldKey!)?.Value is { } value)
                edits[column.FieldKey!] = new BulkImportFieldEdit(value, null, currentUser.UserId, clock.UtcNow);
        row.EditsEncrypted = codec.Write(edits);
    }

    private static Dictionary<string, BulkOnboardingBatchRow> Index(
        IEnumerable<BulkOnboardingBatchRow> records, Func<BulkOnboardingBatchRow, string?> key)
    {
        var index = new Dictionary<string, BulkOnboardingBatchRow>(StringComparer.OrdinalIgnoreCase);
        foreach (var record in records)
            if (key(record) is { Length: > 0 } value)
                index.TryAdd(value, record);
        return index;
    }

    private static int Find(List<string> headers, string name) =>
        headers.FindIndex(h => string.Equals(h.Trim(), name, StringComparison.OrdinalIgnoreCase));

    private static string? Cell(string[] cells, int index) =>
        index >= 0 && index < cells.Length && cells[index].Trim() is { Length: > 0 } text ? text : null;
}

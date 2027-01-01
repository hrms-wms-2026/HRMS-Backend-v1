using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.Helpers;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.Models;
using ONEVO.Domain.Features.CoreHr.Entities;
using Fields = ONEVO.Application.Features.CoreHr.BulkOnboarding.Helpers.BulkImportFieldCatalog;

namespace ONEVO.Application.Features.CoreHr.BulkOnboarding.Services;

/// <summary>Writes a change to a staged person. The file's own cells are never altered, so the original stays visible.</summary>
public sealed class BulkImportEditor(BulkImportCodec codec, BulkImportMapper mapper, ICurrentUser currentUser, IDateTimeProvider clock)
{
    /// <summary>Null when applied, otherwise why it was refused. The caller evaluates and saves.</summary>
    public string? Apply(BulkImportState state, BulkImportCandidate candidate, IReadOnlyDictionary<string, string?> changes)
    {
        if (candidate.Locked)
            return candidate.Record.RecordStatus == BulkOnboardingRecordStatus.WaitingForPositionApproval
                ? $"{candidate.Name} is waiting for a position approval and cannot be edited."
                : $"{candidate.Name} is being processed and cannot be edited.";
        var isEmployee = candidate.Existing is not null;
        var edits = codec.Edits(candidate.Row);

        foreach (var (key, requested) in changes)
        {
            if (Fields.Find(key) is not { } field)
                return $"\"{key}\" is not an employee field.";
            if (field.Sensitive && !mapper.CanReadSensitive)
                return "You do not have permission to change bank details.";
            var value = string.IsNullOrWhiteSpace(requested) ? null : requested.Trim();
            // A masked value sent back untouched is not a change.
            if (value is not null && BulkImportEvaluator.IsMasked(value))
                continue;
            if (isEmployee && field.ExistingLockReason is not null)
                return field.ExistingLockReason;

            var shown = candidate.Values.GetValueOrDefault(key);
            var column = candidate.Mapping.FirstOrDefault(m => m.FieldKey == key);
            var fromFile = column is not null && column.Index < candidate.Cells.Count && candidate.Cells[column.Index].Trim() is { Length: > 0 } cell
                ? cell : null;
            if (value == fromFile)
                edits.Remove(key);
            else
                edits[key] = new BulkImportFieldEdit(value, shown?.Display ?? shown?.Raw, currentUser.UserId, clock.UtcNow);

            // A value accepted before this change has to be reviewed again; the person's other decisions stand.
            foreach (var decision in state.Decisions.Where(d => d.RecordId == candidate.Record.Id && d.FieldKey == key).ToList())
            {
                decision.SupersededAt = clock.UtcNow;
                state.Decisions.Remove(decision);
            }
        }

        candidate.Row.EditsEncrypted = edits.Count == 0 ? null : codec.Write(edits);
        // Editing is how a failure is repaired, so its old reason no longer describes this person.
        if (candidate.Record.RecordStatus is BulkOnboardingRecordStatus.Failed or BulkOnboardingRecordStatus.WaitingForDependency)
            candidate.Record.RecordStatus = BulkOnboardingRecordStatus.Unresolved;
        if (candidate.Record.UpdateStatus == BulkOnboardingUpdateStatus.Failed)
            candidate.Record.UpdateStatus = BulkOnboardingUpdateStatus.None;
        return null;
    }
}

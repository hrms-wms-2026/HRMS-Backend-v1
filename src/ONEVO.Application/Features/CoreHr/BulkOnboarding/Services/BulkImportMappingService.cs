using ONEVO.Application.Features.CoreHr.BulkOnboarding.Helpers;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.Models;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.RepositoryInterfaces;
using ONEVO.Domain.Features.CoreHr.Entities;
using Fields = ONEVO.Application.Features.CoreHr.BulkOnboarding.Helpers.BulkImportFieldCatalog;

namespace ONEVO.Application.Features.CoreHr.BulkOnboarding.Services;

/// <summary>Checks a column mapping and applies it: links the rows to people and checks everyone.</summary>
public sealed class BulkImportMappingService(
    IBulkImportRepository repository, BulkImportRunService runs, BulkImportLinker linker, BulkImportMapper mapper)
{
    /// <summary>The previous file's mapping, by header name; null when this file's headers are not the same set.</summary>
    public static List<BulkImportColumnMapping>? Reuse(BulkOnboardingRevision previous, BulkOnboardingRevision next)
    {
        var known = ByHeader(previous);
        var headers = BulkImportJson.Read<List<string>>(next.ColumnsJson);
        var mapping = new List<BulkImportColumnMapping>();
        for (var i = 0; i < headers.Count; i++)
        {
            if (BulkImportMappingSuggester.IsMetadata(headers[i]))
                mapping.Add(new BulkImportColumnMapping(i, null));
            else if (known.TryGetValue(BulkImportMappingSuggester.Normalize(headers[i]), out var key))
                mapping.Add(new BulkImportColumnMapping(i, key));
            else
                return null;
        }
        return mapping.Any(m => m.FieldKey is not null) ? mapping : null;
    }

    public static Dictionary<string, string?> ByHeader(BulkOnboardingRevision revision)
    {
        var headers = BulkImportJson.Read<List<string>>(revision.ColumnsJson);
        var result = new Dictionary<string, string?>();
        foreach (var column in BulkImportJson.Read<List<BulkImportColumnMapping>>(revision.MappingJson))
            if (column.Index < headers.Count)
                result.TryAdd(BulkImportMappingSuggester.Normalize(headers[column.Index]), column.FieldKey);
        return result;
    }

    /// <summary>What is wrong with a mapping, or null when it can be used.</summary>
    public string? Check(BulkOnboardingRevision revision, IReadOnlyList<BulkImportColumnMapping> mapping, Guid tenantId)
    {
        var headers = BulkImportJson.Read<List<string>>(revision.ColumnsJson);
        if (mapping.Any(m => m.Index < 0 || m.Index >= headers.Count) || mapping.Select(m => m.Index).Distinct().Count() != mapping.Count)
            return "The mapping does not match the columns of this file. Reload the page and try again.";
        var used = mapping.Where(m => m.FieldKey is not null).ToList();
        if (used.FirstOrDefault(m => Fields.Find(m.FieldKey) is null) is { } unknown)
            return $"\"{unknown.FieldKey}\" is not an employee field.";
        if (used.FirstOrDefault(m => BulkImportMappingSuggester.IsMetadata(headers[m.Index])) is not null)
            return "A column added by our own download cannot be used as employee data.";
        if (!mapper.CanReadSensitive && used.FirstOrDefault(m => Fields.Get(m.FieldKey!).Sensitive) is { } sensitive)
            return $"You do not have permission to import {Fields.Get(sensitive.FieldKey!).Label.ToLowerInvariant()}. Ignore that column.";
        if (used.GroupBy(m => m.FieldKey).FirstOrDefault(g => g.Count() > 1) is { } twice)
            return $"Two columns are connected to {Fields.Get(twice.Key!).Label.ToLowerInvariant()}. Choose one.";

        // Employment type and work mode can come from a default. A correction may leave out what the run already has.
        if (revision.RevisionNumber > 1)
            return used.Count == 0 ? "Connect at least one column to an employee field." : null;
        var missing = Fields.All
            .Where(f => f.Required && f.Key is not (Fields.EmploymentType or Fields.WorkMode) && used.All(m => m.FieldKey != f.Key))
            .Select(f => f.Label.ToLowerInvariant()).ToList();
        return missing.Count == 0 ? null : $"Connect a column to: {string.Join(", ", missing)}.";
    }

    public async Task ApplyAsync(
        BulkOnboardingBatch run, BulkOnboardingRevision revision, List<BulkImportColumnMapping> mapping, BulkImportOptions options, CancellationToken ct)
    {
        var rows = await repository.ListRevisionRowsAsync(run.TenantId, revision.Id, ct);
        if (revision.RevisionNumber > 1)
        {
            await linker.UnlinkAsync(run, revision, rows, ct);
            await linker.LinkAsync(run, revision, rows, mapping, ct);
        }
        revision.MappingJson = BulkImportJson.Write(mapping);
        revision.OptionsJson = BulkImportJson.Write(options);
        revision.Status = BulkOnboardingRevisionStatus.Mapped;
        // Saved first: checking reads the new links back from the database.
        await repository.SaveChangesAsync(ct);

        revision.Status = BulkOnboardingRevisionStatus.Validated;
        run.CurrentStep = BulkOnboardingStep.Validate;
        runs.Touch(run);
        await runs.LoadAsync(run, ct);
        runs.Log(run, BulkOnboardingEventType.Validated, $"Checked {BulkImportSummary.Count(rows.Count, "employee")} with {BulkImportSummary.Count(mapping.Count(m => m.FieldKey is not null), "connected column")}.");
        await repository.SaveChangesAsync(ct);
    }
}

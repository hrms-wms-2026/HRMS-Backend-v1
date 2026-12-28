namespace ONEVO.Application.Features.CoreHr.BulkOnboarding.Helpers;

/// <summary>Reads one template field from a row's effective raw data: a resolved-issue override first,
/// then the mapped column. Empty cells read as null.</summary>
public static class BulkOnboardingFieldReader
{
    public static string? Get(
        IReadOnlyDictionary<string, string> rawData, IReadOnlyDictionary<string, string?> mapping, string field)
    {
        if (rawData.TryGetValue($"__override_{field}", out var overridden) && overridden.Length > 0)
            return overridden;

        return mapping.TryGetValue(field, out var column) && column is not null
            && rawData.TryGetValue(column, out var value) && value.Length > 0
            ? value
            : null;
    }
}

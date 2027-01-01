using System.Text;

namespace ONEVO.Application.Features.CoreHr.BulkOnboarding.Helpers;

public sealed record BulkImportMappingSuggestion(int Index, string FieldKey);

/// <summary>Matches column headers to fields by exact wording, ignoring case, spaces and punctuation ("JoiningDate",
/// "joining_date" and "Joining Date" are the same). Never guesses from a partly similar word.</summary>
public static class BulkImportMappingSuggester
{
    /// <summary>Columns our own downloads add. They identify rows and are never offered as employee data.</summary>
    public const string MetadataPrefix = "_crownus_";
    public const string RunIdColumn = "_crownus_run_id";
    public const string RowIdColumn = "_crownus_row_id";
    public const string EmployeeIdColumn = "_crownus_employee_id";
    public const string RevisionColumn = "_crownus_revision";
    public const string IssuesColumn = "_crownus_issues";

    public static bool IsMetadata(string header) =>
        header.Trim().StartsWith(MetadataPrefix, StringComparison.OrdinalIgnoreCase);

    public static string Normalize(string header)
    {
        var text = new StringBuilder(header.Length);
        foreach (var c in header)
            if (char.IsLetterOrDigit(c))
                text.Append(char.ToLowerInvariant(c));
        return text.ToString();
    }

    /// <summary>One suggestion per field. When two columns fit the same field neither is chosen: HR decides.</summary>
    public static IReadOnlyList<BulkImportMappingSuggestion> Suggest(
        IReadOnlyList<string> headers, IReadOnlyList<BulkImportField> fields)
    {
        var fieldByName = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var field in fields)
            foreach (var name in field.Aliases.Prepend(field.Label).Prepend(field.Key))
                fieldByName.TryAdd(Normalize(name), field.Key);

        return headers
            .Select((header, index) => (Header: header, Index: index))
            .Where(x => !IsMetadata(x.Header))
            .Select(x => (x.Index, x.Header, Key: fieldByName.GetValueOrDefault(Normalize(x.Header))))
            .Where(x => x.Key is not null)
            .GroupBy(x => x.Key!)
            .Select(group =>
            {
                if (group.Count() == 1)
                    return group.First();
                // Two columns fit: take the one that carries the field's own name, if exactly one does.
                var label = Normalize(BulkImportFieldCatalog.Get(group.Key).Label);
                var exact = group.Where(x => Normalize(x.Header) == label).ToList();
                return exact.Count == 1 ? exact[0] : default;
            })
            .Where(x => x.Key is not null)
            .OrderBy(x => x.Index)
            .Select(x => new BulkImportMappingSuggestion(x.Index, x.Key!))
            .ToList();
    }
}

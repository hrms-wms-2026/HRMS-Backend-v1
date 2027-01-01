using System.Text.Json;
using ONEVO.Domain.Features.CoreHr.Entities;
using Fields = ONEVO.Application.Features.CoreHr.BulkOnboarding.Helpers.BulkImportFieldCatalog;

namespace ONEVO.Application.Features.CoreHr.BulkOnboarding.Helpers;

/// <summary>The import's address columns are the employee's permanent address, stored as the same JSON the profile page
/// reads and writes (line1, line2, city, state, postalCode, country).</summary>
public static class BulkImportAddress
{
    public const string PermanentType = "permanent";

    private static readonly (string Key, string Property, string[] Older)[] Parts =
    [
        (Fields.AddressLine1, "line1", ["street", "addressLine1"]),
        (Fields.AddressLine2, "line2", ["addressLine2"]),
        (Fields.AddressCity, "city", ["town"]),
        (Fields.AddressState, "state", ["province", "region"]),
        (Fields.AddressPostalCode, "postalCode", ["zip", "zipCode"]),
        (Fields.AddressCountry, "country", ["countryCode"]),
    ];

    public static EmployeeAddress? Pick(IEnumerable<EmployeeAddress> addresses) =>
        addresses.FirstOrDefault(a => a.AddressType == PermanentType);

    public static Dictionary<string, string> Read(string json)
    {
        var values = new Dictionary<string, string>();
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind == JsonValueKind.Object)
            {
                foreach (var (key, property, older) in Parts)
                    foreach (var name in older.Prepend(property))
                        if (document.RootElement.TryGetProperty(name, out var value)
                            && value.ValueKind is JsonValueKind.String or JsonValueKind.Number)
                        {
                            values[key] = value.ToString();
                            break;
                        }
                return values;
            }
        }
        catch (JsonException)
        {
            // Plain text from before addresses were structured: it is the first line.
        }
        values[Fields.AddressLine1] = json;
        return values;
    }

    /// <summary>Null when there is nothing to store.</summary>
    public static string? Write(Func<string, string?> value)
    {
        var parts = Parts.Select(p => (p.Property, Value: value(p.Key)?.Trim()))
            .Where(p => !string.IsNullOrEmpty(p.Value)).ToDictionary(p => p.Property, p => p.Value!);
        return parts.Count == 0 ? null : JsonSerializer.Serialize(parts);
    }
}

using System.Globalization;

namespace ONEVO.Application.Features.CoreHr.BulkOnboarding.Helpers;

/// <summary>
/// Reads start dates from an import file the same way on every server. DateOnly.TryParse alone follows the
/// server's culture, so "12/3/2026" meant 3 December on a US server and 12 March on a UK one, with no error.
/// Accepted: year-month-day (2026-12-03, 2026/12/03) and month/day/year (12/3/2026, 12/03/2026), which is what
/// spreadsheet CSV exports with a US locale produce. Day/month/year is not accepted, because it cannot be told
/// apart from month/day/year for days 1-12.
/// </summary>
public static class BulkOnboardingDateParser
{
    public const string AcceptedFormatsMessage =
        "Start date is required and must be a date written as YYYY-MM-DD (for example 2026-12-03) or month/day/year (12/3/2026).";

    private static readonly string[] Formats =
    [
        "yyyy-M-d",
        "yyyy/M/d",
        "M/d/yyyy",
    ];

    public static bool TryParse(string? raw, out DateOnly date) =>
        DateOnly.TryParseExact(raw?.Trim(), Formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out date);

    /// <summary>The form the importer writes a spreadsheet date cell in, so it parses like a typed date.</summary>
    public static string Format(DateTime value) => value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}

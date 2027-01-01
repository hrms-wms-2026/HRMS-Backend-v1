using System.Globalization;
using System.Text.RegularExpressions;

namespace ONEVO.Application.Features.CoreHr.BulkOnboarding.Helpers;

public static class BulkImportDateFormats
{
    public const string DayFirst = "dmy";
    public const string MonthFirst = "mdy";
    public const string YearFirst = "ymd";
    /// <summary>Detection results only; never stored as a chosen format.</summary>
    public const string Ambiguous = "ambiguous";
    public const string Mixed = "mixed";
    public const string None = "none";

    public static bool IsChoice(string? value) => value is DayFirst or MonthFirst or YearFirst;
}

/// <summary>Reads dates the same way on every server. 03/01/2022 is never guessed: the column's other dates decide, or
/// HR does. A date that can only mean one thing (2022-01-03, 3 Jan 2022) needs no format.</summary>
public static partial class BulkImportDates
{
    private static readonly string[] Unambiguous =
    [
        "yyyy-M-d", "yyyy/M/d", "yyyy.M.d", "d MMM yyyy", "d MMMM yyyy", "d-MMM-yyyy", "d/MMM/yyyy", "d-MMMM-yyyy",
        "MMM d yyyy", "MMMM d yyyy", "MMM d, yyyy", "MMMM d, yyyy",
    ];

    private static readonly string[] DayFirst = ["d/M/yyyy", "d-M-yyyy", "d.M.yyyy"];
    private static readonly string[] MonthFirst = ["M/d/yyyy", "M-d-yyyy", "M.d.yyyy"];

    public static string Format(DateTime value) => value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    public static string Format(DateOnly value) => value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static bool TryParseIso(string? value, out DateOnly date) =>
        DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);

    /// <summary>What the dates of one column look like together.</summary>
    public static string Detect(IEnumerable<string?> values)
    {
        bool dayFirst = false, monthFirst = false, either = false, unambiguous = false;
        foreach (var value in values)
        {
            var text = value?.Trim();
            if (string.IsNullOrEmpty(text))
                continue;
            if (Parses(text, Unambiguous, out _)) { unambiguous = true; continue; }
            var parts = NumericDate().Match(text);
            if (!parts.Success)
                continue;
            var first = int.Parse(parts.Groups[1].Value, CultureInfo.InvariantCulture);
            var second = int.Parse(parts.Groups[2].Value, CultureInfo.InvariantCulture);
            if (first > 12 && second <= 12) dayFirst = true;
            else if (second > 12 && first <= 12) monthFirst = true;
            else if (first <= 12 && second <= 12 && first != second) either = true;
        }

        if (dayFirst && monthFirst) return BulkImportDateFormats.Mixed;
        if (dayFirst) return BulkImportDateFormats.DayFirst;
        if (monthFirst) return BulkImportDateFormats.MonthFirst;
        if (either) return BulkImportDateFormats.Ambiguous;
        return unambiguous ? BulkImportDateFormats.YearFirst : BulkImportDateFormats.None;
    }

    /// <summary>Null date with <paramref name="ambiguous"/> true means day and month could be swapped and nobody said
    /// which comes first.</summary>
    public static DateOnly? Parse(string text, string? format, out bool ambiguous)
    {
        ambiguous = false;
        text = text.Trim();
        if (Parses(text, Unambiguous, out var date))
            return date;

        if (format == BulkImportDateFormats.DayFirst)
            return Parses(text, DayFirst, out date) ? date : null;
        if (format == BulkImportDateFormats.MonthFirst)
            return Parses(text, MonthFirst, out date) ? date : null;

        var asDayFirst = Parses(text, DayFirst, out var dayFirst);
        var asMonthFirst = Parses(text, MonthFirst, out var monthFirst);
        if (asDayFirst && asMonthFirst && dayFirst != monthFirst)
        {
            ambiguous = true;
            return null;
        }
        return asDayFirst ? dayFirst : asMonthFirst ? monthFirst : null;
    }

    private static bool Parses(string text, string[] formats, out DateOnly date) =>
        DateOnly.TryParseExact(text, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out date);

    [GeneratedRegex(@"^(\d{1,2})[/.\-](\d{1,2})[/.\-]\d{4}$", RegexOptions.CultureInvariant)]
    private static partial Regex NumericDate();
}

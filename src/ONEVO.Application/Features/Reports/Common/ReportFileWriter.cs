using System.Globalization;
using System.Text;
using ClosedXML.Excel;

namespace ONEVO.Application.Features.Reports.Common;

/// <summary>A downloadable report file.</summary>
public sealed record ReportFile(byte[] Content, string ContentType, string FileName);

/// <summary>
/// One column of a report file. Key is the row's JSON property name; Value returns a string (text), an int or decimal
/// (number), a DateOnly (date) or null (empty).
/// </summary>
public sealed record ReportColumn<TRow>(string Key, string Header, Func<TRow, object?> Value);

/// <summary>Writes any Settings → Reports report as .xlsx or .csv with the same columns in the same order.</summary>
public static class ReportFileWriter
{
    public const string XlsxContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    public const string CsvContentType = "text/csv";

    /// <summary>
    /// The columns to write: every column when none are asked for, otherwise the asked-for ones plus the required ones,
    /// in canonical order. Null when a key is unknown.
    /// </summary>
    public static IReadOnlyList<ReportColumn<TRow>>? Resolve<TRow>(
        IReadOnlyList<ReportColumn<TRow>> all, IReadOnlyCollection<string> requiredKeys, IReadOnlyCollection<string>? keys)
    {
        var asked = (keys ?? []).Where(k => !string.IsNullOrWhiteSpace(k)).Select(k => k.Trim()).ToList();
        if (asked.Count == 0)
            return all;
        if (asked.Any(k => !all.Any(c => c.Key.Equals(k, StringComparison.OrdinalIgnoreCase))))
            return null;

        var wanted = new HashSet<string>(asked.Concat(requiredKeys), StringComparer.OrdinalIgnoreCase);
        return all.Where(c => wanted.Contains(c.Key)).ToList();
    }

    /// <param name="about">Label/value pairs for the "About" sheet (report name, range, generated time...).</param>
    public static ReportFile Xlsx<TRow>(
        string sheetName, IReadOnlyList<TRow> rows, IReadOnlyList<ReportColumn<TRow>> columns,
        IReadOnlyList<(string Label, object Value)> about, string fileBaseName)
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add(sheetName);

        for (var c = 0; c < columns.Count; c++)
            sheet.Cell(1, c + 1).Value = columns[c].Header;
        var header = sheet.Range(1, 1, 1, columns.Count);
        header.Style.Font.Bold = true;
        header.Style.Fill.BackgroundColor = XLColor.FromHtml("#F2F2F2");

        var row = 2;
        foreach (var r in rows)
        {
            for (var c = 0; c < columns.Count; c++)
            {
                // Typed cells: text starting with '=' stays text, never a formula.
                var cell = sheet.Cell(row, c + 1);
                switch (columns[c].Value(r))
                {
                    case string text: cell.Value = text; break;
                    case int number: cell.Value = number; break;
                    case decimal number: cell.Value = number; break;
                    case DateOnly date:
                        cell.Value = date.ToDateTime(TimeOnly.MinValue);
                        cell.Style.DateFormat.Format = "yyyy-mm-dd";
                        break;
                }
            }
            row++;
        }

        sheet.SheetView.FreezeRows(1);
        if (rows.Count > 0)
            sheet.Range(1, 1, row - 1, columns.Count).SetAutoFilter();
        sheet.Columns(1, columns.Count).AdjustToContents();

        var aboutSheet = workbook.Worksheets.Add("About");
        for (var i = 0; i < about.Count; i++)
        {
            aboutSheet.Cell(i + 1, 1).Value = about[i].Label;
            var cell = aboutSheet.Cell(i + 1, 2);
            switch (about[i].Value)
            {
                case int number: cell.Value = number; break;
                case decimal number: cell.Value = number; break;
                default: cell.Value = Convert.ToString(about[i].Value, CultureInfo.InvariantCulture) ?? string.Empty; break;
            }
        }
        aboutSheet.Column(1).Style.Font.Bold = true;
        aboutSheet.Columns(1, 2).AdjustToContents();

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return new ReportFile(stream.ToArray(), XlsxContentType, fileBaseName + ".xlsx");
    }

    public static ReportFile Csv<TRow>(IReadOnlyList<TRow> rows, IReadOnlyList<ReportColumn<TRow>> columns, string fileBaseName)
    {
        var sb = new StringBuilder();
        sb.AppendJoin(',', columns.Select(c => Field(c.Header))).Append("\r\n");
        foreach (var r in rows)
        {
            sb.AppendJoin(',', columns.Select(c => c.Value(r) switch
            {
                string text => Field(text),
                int number => number.ToString(CultureInfo.InvariantCulture),
                decimal number => number.ToString("0.##", CultureInfo.InvariantCulture),
                DateOnly date => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                _ => string.Empty,
            }));
            sb.Append("\r\n");
        }

        // BOM so Excel opens non-Latin names (Tamil, Sinhala) correctly.
        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
        return new ReportFile(bytes, CsvContentType, fileBaseName + ".csv");
    }

    /// <summary>
    /// CSV field with quoting, plus formula-injection protection: a value that starts with = + - @ or a tab/CR
    /// is prefixed with an apostrophe so spreadsheet apps show it as text.
    /// </summary>
    public static string Field(string value)
    {
        if (value.Length > 0 && value[0] is '=' or '+' or '-' or '@' or '\t' or '\r')
            value = "'" + value;
        return value.IndexOfAny([',', '"', '\n', '\r']) >= 0
            ? $"\"{value.Replace("\"", "\"\"")}\""
            : value;
    }
}

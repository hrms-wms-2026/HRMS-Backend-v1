using System.Text;
using ClosedXML.Excel;

namespace ONEVO.Application.Features.CoreHr.BulkOnboarding.Helpers;

/// <summary>Writes a table of text as .csv or .xlsx. Nothing in it can run as a formula when it is opened.</summary>
public static class BulkImportExporter
{
    public const string Csv = "csv";
    public const string Xlsx = "xlsx";

    public static bool StartsFormula(string text) => text.Length > 0 && text[0] is '=' or '+' or '-' or '@' or '\t' or '\r';

    public static byte[] Write(string format, string sheetName, IReadOnlyList<string> headers, IEnumerable<IReadOnlyList<string>> rows) =>
        format == Csv ? WriteCsv(headers, rows) : WriteXlsx(sheetName, headers, rows);

    private static byte[] WriteCsv(IReadOnlyList<string> headers, IEnumerable<IReadOnlyList<string>> rows)
    {
        var text = new StringBuilder();
        foreach (var row in rows.Prepend(headers))
            text.AppendJoin(',', row.Select(Cell)).Append("\r\n");
        // The byte order mark makes Excel read names with accents correctly.
        return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(text.ToString())];

        static string Cell(string value)
        {
            var safe = StartsFormula(value) ? "'" + value : value;
            return safe.AsSpan().IndexOfAny(",\"\r\n") >= 0 ? $"\"{safe.Replace("\"", "\"\"")}\"" : safe;
        }
    }

    private static byte[] WriteXlsx(string sheetName, IReadOnlyList<string> headers, IEnumerable<IReadOnlyList<string>> rows)
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add(sheetName);
        // Text format keeps "00123" and "+9477..." exactly as they are, also after someone edits the cell.
        sheet.Columns(1, headers.Count).Style.NumberFormat.Format = "@";
        var number = 1;
        foreach (var row in rows.Prepend(headers))
        {
            for (var i = 0; i < row.Count; i++)
                sheet.Cell(number, i + 1).SetValue(row[i]);
            number++;
        }
        sheet.Row(1).Style.Font.Bold = true;
        sheet.SheetView.FreezeRows(1);
        sheet.Columns(1, headers.Count).AdjustToContents(1, Math.Min(number, 50), 10, 40);
        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }
}

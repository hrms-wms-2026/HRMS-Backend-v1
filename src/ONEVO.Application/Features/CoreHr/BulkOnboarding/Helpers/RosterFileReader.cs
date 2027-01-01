using System.IO.Compression;
using System.Text;
using ClosedXML.Excel;
using ONEVO.Application.Common.Models;

namespace ONEVO.Application.Features.CoreHr.BulkOnboarding.Helpers;

/// <summary>Limits of one roster file. Bound from configuration ("BulkOnboarding").</summary>
public sealed class BulkImportLimits
{
    public const string SectionName = "BulkOnboarding";

    public int MaxRows { get; set; } = 200;
    public long MaxFileBytes { get; set; } = 5 * 1024 * 1024;
    public int MaxColumns { get; set; } = 100;
    public int MaxCellLength { get; set; } = 2000;
    /// <summary>An .xlsx is a zip: a tiny file can unpack to gigabytes, so the unpacked size is limited too.</summary>
    public long MaxUnpackedBytes { get; set; } = 60 * 1024 * 1024;
    public int PlanMinutes { get; set; } = 30;
}

/// <param name="SheetRowNumber">1-based row in the sheet or file, for messages about "row 14 of your file".</param>
public sealed record RosterRow(int SheetRowNumber, IReadOnlyList<string> Cells);

/// <param name="Headers">Header texts in column order. Blank and repeated ones are kept, so a column is always
/// identified by its position.</param>
/// <param name="NeedsSheetChoice">More than one sheet holds data and nobody has picked one.</param>
public sealed record RosterFile(
    IReadOnlyList<string> SheetNames, string? SheetName, int HeaderRowNumber, IReadOnlyList<string> Headers,
    IReadOnlyList<RosterRow> Rows, bool NeedsSheetChoice);

/// <summary>Reads a .csv or .xlsx roster into rows of text. Nothing in the file is executed: formulas are read as
/// their saved result and files with macros are refused.</summary>
public static class RosterFileReader
{
    private const int HeaderSearchRows = 10;

    public static Result<RosterFile> Read(
        byte[] content, string extension, BulkImportLimits limits, string? sheetName = null, int? headerRowNumber = null)
    {
        if (content.LongLength > limits.MaxFileBytes)
            return Fail($"The file must be {limits.MaxFileBytes / (1024 * 1024)} MB or smaller.");
        return extension.ToLowerInvariant() switch
        {
            ".csv" => ReadCsv(content, limits, headerRowNumber),
            ".xlsx" => ReadXlsx(content, limits, sheetName, headerRowNumber),
            _ => Fail("Upload an Excel (.xlsx) or CSV (.csv) file."),
        };
    }

    private static Result<RosterFile> ReadCsv(byte[] content, BulkImportLimits limits, int? headerRowNumber)
    {
        string text;
        try
        {
            text = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(content);
        }
        catch (DecoderFallbackException)
        {
            return Fail("This CSV is not saved as UTF-8. In Excel choose Save As, then \"CSV UTF-8\", and upload it again.");
        }
        text = text.TrimStart('\uFEFF');
        if (string.IsNullOrWhiteSpace(text))
            return Fail("The file is empty.");

        var parsed = ParseCsv(text, DetectDelimiter(text), limits);
        return parsed.IsSuccess
            ? Build(["CSV"], null, parsed.Value!, limits, headerRowNumber, needsSheetChoice: false)
            : Result<RosterFile>.Failure(parsed.Error!);
    }

    private static char DetectDelimiter(string text)
    {
        var end = text.IndexOfAny(['\r', '\n']);
        var firstLine = end < 0 ? text : text[..end];
        var best = ',';
        foreach (var candidate in new[] { ',', ';', '\t' })
            if (firstLine.Count(c => c == candidate) > firstLine.Count(c => c == best))
                best = candidate;
        return best;
    }

    /// <summary>RFC 4180: a quoted cell may contain the delimiter, doubled quotes and line breaks.</summary>
    private static Result<List<RosterRow>> ParseCsv(string text, char delimiter, BulkImportLimits limits)
    {
        var rows = new List<RosterRow>();
        var cells = new List<string>();
        var cell = new StringBuilder();
        var line = 1;
        var rowStart = 1;
        var quoted = false;
        var wasQuoted = false;

        void EndCell()
        {
            cells.Add(UnprotectText(cell.ToString().Trim()));
            cell.Clear();
            wasQuoted = false;
        }

        void EndRow()
        {
            EndCell();
            rows.Add(new RosterRow(rowStart, cells.ToArray()));
            cells.Clear();
        }

        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; }
                else if (c == '"') quoted = false;
                else
                {
                    if (c == '\n') line++;
                    if (c != '\r') cell.Append(c);
                }
            }
            else if (c == '"' && !wasQuoted && string.IsNullOrWhiteSpace(cell.ToString()))
            {
                cell.Clear();
                quoted = wasQuoted = true;
            }
            else if (c == delimiter) EndCell();
            else if (c is '\n' or '\r')
            {
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                EndRow();
                line++;
                rowStart = line;
                if (rows.Count > limits.MaxRows * 5 + HeaderSearchRows)
                    return Result<List<RosterRow>>.Failure(TooManyRows(limits));
            }
            else cell.Append(c);
        }

        if (quoted)
            return Result<List<RosterRow>>.Failure(
                $"The quotation mark opened on line {rowStart} is never closed. Fix that line and upload the file again.");
        if (cell.Length > 0 || cells.Count > 0)
            EndRow();
        return Result<List<RosterRow>>.Success(rows);
    }

    /// <summary>Downloads put an apostrophe before text a spreadsheet would run as a formula. It is not part of the value.</summary>
    private static string UnprotectText(string text) =>
        text.Length > 1 && text[0] == '\'' && BulkImportExporter.StartsFormula(text[1..]) ? text[1..] : text;

    private static Result<RosterFile> ReadXlsx(
        byte[] content, BulkImportLimits limits, string? sheetName, int? headerRowNumber)
    {
        var unsafeReason = CheckPackage(content, limits);
        if (unsafeReason is not null)
            return Fail(unsafeReason);

        try
        {
            using var stream = new MemoryStream(content, writable: false);
            using var workbook = new XLWorkbook(stream);
            var sheets = workbook.Worksheets
                .Where(s => s.Visibility == XLWorksheetVisibility.Visible && s.RangeUsed() is not null).ToList();
            if (sheets.Count == 0)
                return Fail("The file is empty.");

            var names = sheets.Select(s => s.Name).ToList();
            var sheet = sheetName is null
                ? sheets[0]
                : sheets.FirstOrDefault(s => string.Equals(s.Name, sheetName, StringComparison.OrdinalIgnoreCase));
            if (sheet is null)
                return Fail($"This workbook has no sheet named \"{sheetName}\".");

            var used = sheet.RangeUsed()!;
            var lastColumn = used.LastColumn().ColumnNumber();
            if (lastColumn > limits.MaxColumns)
                return Fail($"The sheet has {lastColumn} columns; the limit is {limits.MaxColumns}.");

            // Rows are counted as they are read, so a sheet formatted down to row 1,048,576 costs nothing.
            var rows = new List<RosterRow>();
            foreach (var row in sheet.RowsUsed(XLCellsUsedOptions.Contents))
            {
                rows.Add(new RosterRow(
                    row.RowNumber(),
                    Enumerable.Range(1, lastColumn).Select(column => CellText(row.Cell(column))).ToArray()));
                if (rows.Count > limits.MaxRows + HeaderSearchRows + 1)
                    return Fail(TooManyRows(limits));
            }
            return Build(names, sheet.Name, rows, limits, headerRowNumber, sheetName is null && sheets.Count > 1);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return Fail("Could not read this file as an Excel workbook. If it has a password, remove it and upload it again.");
        }
    }

    private static string? CheckPackage(byte[] content, BulkImportLimits limits)
    {
        try
        {
            using var archive = new ZipArchive(new MemoryStream(content, writable: false), ZipArchiveMode.Read);
            if (archive.Entries.Count > 2000 || archive.Entries.Sum(e => e.Length) > limits.MaxUnpackedBytes)
                return "This workbook is too large to open safely. Copy the employee rows into a new workbook and upload that.";
            if (archive.Entries.Any(e => e.FullName.EndsWith("vbaProject.bin", StringComparison.OrdinalIgnoreCase)))
                return "This workbook contains macros. Save it as a normal Excel workbook (.xlsx) and upload it again.";
            return null;
        }
        catch (InvalidDataException)
        {
            return "Could not read this file as an Excel workbook. If it has a password, remove it and upload it again.";
        }
    }

    private static string CellText(IXLCell cell)
    {
        // Saved results only: evaluating a formula from an uploaded file is never needed.
        var value = cell.HasFormula ? cell.CachedValue : cell.Value;
        if (value.IsDateTime)
            return BulkImportDates.Format(value.GetDateTime());
        if (value.IsNumber)
        {
            // Excel shows a leading-zero id through its number format; the text on screen is what HR means.
            var shown = cell.HasFormula ? null : cell.GetFormattedString();
            return shown is not null && shown.Length > 0 && shown.All(char.IsAsciiDigit) && shown[0] == '0'
                ? shown
                : value.GetNumber().ToString("0.##########", System.Globalization.CultureInfo.InvariantCulture);
        }
        return value.IsError ? string.Empty : value.ToString(System.Globalization.CultureInfo.InvariantCulture).Trim();
    }

    private static Result<RosterFile> Build(
        IReadOnlyList<string> sheets, string? sheetName, IReadOnlyList<RosterRow> all, BulkImportLimits limits,
        int? headerRowNumber, bool needsSheetChoice)
    {
        var filled = all.Where(r => r.Cells.Any(c => c.Length > 0)).ToList();
        if (filled.Count == 0)
            return Fail("The file is empty.");

        var header = headerRowNumber is { } chosen
            ? filled.FirstOrDefault(r => r.SheetRowNumber == chosen)
            : DetectHeader(filled);
        if (header is null)
            return Fail($"Row {headerRowNumber} is empty, so it cannot be the header row.");

        var width = header.Cells.Count;
        while (width > 0 && header.Cells[width - 1].Length == 0 && filled.All(r => r.Cells.Count < width || r.Cells[width - 1].Length == 0))
            width--;
        if (width > limits.MaxColumns)
            return Fail($"The file has {width} columns; the limit is {limits.MaxColumns}.");

        var rows = filled.Where(r => r.SheetRowNumber > header.SheetRowNumber).ToList();
        if (rows.Count == 0)
            return Fail("The file has a header row but no employee rows.");
        if (rows.Count > limits.MaxRows)
            return Fail($"This file has {rows.Count} employees; the limit is {limits.MaxRows} per file. Split it into smaller files.");

        var tooWide = rows.FirstOrDefault(r => r.Cells.Skip(width).Any(c => c.Length > 0));
        if (tooWide is not null)
            return Fail($"Row {tooWide.SheetRowNumber} has more values than there are column headers. Check for a missing quotation mark or an extra separator.");
        if (rows.Any(r => r.Cells.Any(c => c.Length > limits.MaxCellLength)))
            return Fail($"A cell holds more than {limits.MaxCellLength} characters. Shorten it and upload the file again.");

        return Result<RosterFile>.Success(new RosterFile(
            sheets, sheetName, header.SheetRowNumber,
            Enumerable.Range(0, width).Select(i => i < header.Cells.Count ? header.Cells[i] : string.Empty).ToList(),
            rows.Select(r => new RosterRow(
                r.SheetRowNumber,
                Enumerable.Range(0, width).Select(i => i < r.Cells.Count ? r.Cells[i] : string.Empty).ToArray())).ToList(),
            needsSheetChoice));
    }

    /// <summary>The first row that names the most known fields; without any known name, the first row that fills most of
    /// the table's width (a title line above the table fills only one cell).</summary>
    private static RosterRow DetectHeader(IReadOnlyList<RosterRow> rows)
    {
        var candidates = rows.Take(HeaderSearchRows).ToList();
        var best = candidates
            .Select(r => (Row: r, Known: BulkImportMappingSuggester.Suggest(r.Cells, BulkImportFieldCatalog.All).Count))
            .OrderByDescending(x => x.Known).ThenBy(x => x.Row.SheetRowNumber).First();
        if (best.Known > 0)
            return best.Row;
        var widest = candidates.Max(r => r.Cells.Count(c => c.Length > 0));
        return candidates.First(r => r.Cells.Count(c => c.Length > 0) * 2 >= widest);
    }

    private static string TooManyRows(BulkImportLimits limits) =>
        $"This file has more than {limits.MaxRows} employees, the limit per file. Split it into smaller files.";

    private static Result<RosterFile> Fail(string message) => Result<RosterFile>.Failure(message);
}

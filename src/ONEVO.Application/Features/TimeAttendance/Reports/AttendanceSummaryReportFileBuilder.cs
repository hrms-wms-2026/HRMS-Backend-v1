using System.Globalization;
using System.Text;
using ClosedXML.Excel;

namespace ONEVO.Application.Features.TimeAttendance.Reports;

/// <summary>One column of the attendance summary file. Value is a string (text) or an int/decimal (number) or null.</summary>
public sealed record AttendanceSummaryColumn(string Key, string Header, Func<AttendanceSummaryReportRow, object?> Value);

/// <summary>Writes the attendance summary as .xlsx or .csv with the chosen columns, always in the canonical order.</summary>
public static class AttendanceSummaryReportFileBuilder
{
    public const string XlsxContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    public const string CsvContentType = "text/csv";

    /// <summary>Every column, in file order. Keys match the JSON row's property names.</summary>
    public static readonly IReadOnlyList<AttendanceSummaryColumn> Columns =
    [
        new("employeeNumber", "Employee No", r => r.EmployeeNumber),
        new("name", "Name", r => r.Name),
        new("department", "Department", r => r.Department ?? string.Empty),
        new("position", "Position", r => r.Position ?? string.Empty),
        new("workingDays", "Total working days", r => r.WorkingDays),
        new("presentDays", "Present days", r => r.PresentDays),
        new("lateDays", "Late days", r => r.LateDays),
        new("absentDays", "Absent days", r => r.AbsentDays),
        new("leaveDays", "Leave days", r => r.LeaveDays),
        new("pendingDays", "Not yet recorded", r => r.PendingDays),
        new("attendanceRate", "Attendance %", r => r.AttendanceRate),
    ];

    /// <summary>Always written, so every row says who it is.</summary>
    public static readonly IReadOnlySet<string> RequiredKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "employeeNumber", "name",
    };

    /// <summary>
    /// The columns to write: every column when none are asked for, otherwise the asked-for ones plus the required ones,
    /// in canonical order. Null when a key is unknown.
    /// </summary>
    public static IReadOnlyList<AttendanceSummaryColumn>? Resolve(IReadOnlyCollection<string>? keys)
    {
        var asked = (keys ?? []).Where(k => !string.IsNullOrWhiteSpace(k)).Select(k => k.Trim()).ToList();
        if (asked.Count == 0)
            return Columns;
        if (asked.Any(k => !Columns.Any(c => c.Key.Equals(k, StringComparison.OrdinalIgnoreCase))))
            return null;

        var wanted = new HashSet<string>(asked.Concat(RequiredKeys), StringComparer.OrdinalIgnoreCase);
        return Columns.Where(c => wanted.Contains(c.Key)).ToList();
    }

    public static ReportExportFile Xlsx(AttendanceSummaryReportResponse report) => Xlsx(report, Columns);

    public static ReportExportFile Xlsx(AttendanceSummaryReportResponse report, IReadOnlyList<AttendanceSummaryColumn> columns)
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add("Attendance summary");

        for (var c = 0; c < columns.Count; c++)
            sheet.Cell(1, c + 1).Value = columns[c].Header;
        var header = sheet.Range(1, 1, 1, columns.Count);
        header.Style.Font.Bold = true;
        header.Style.Fill.BackgroundColor = XLColor.FromHtml("#F2F2F2");

        var row = 2;
        foreach (var r in report.Rows)
        {
            for (var c = 0; c < columns.Count; c++)
            {
                // Typed cells: names starting with '=' stay text, never formulas.
                var cell = sheet.Cell(row, c + 1);
                switch (columns[c].Value(r))
                {
                    case string text: cell.Value = text; break;
                    case int number: cell.Value = number; break;
                    case decimal number: cell.Value = number; break;
                }
            }
            row++;
        }

        sheet.SheetView.FreezeRows(1);
        if (report.Rows.Count > 0)
            sheet.Range(1, 1, row - 1, columns.Count).SetAutoFilter();
        sheet.Columns(1, columns.Count).AdjustToContents();

        var about = workbook.Worksheets.Add("About");
        about.Cell(1, 1).Value = "Report";
        about.Cell(1, 2).Value = "Attendance summary";
        about.Cell(2, 1).Value = "From";
        about.Cell(2, 2).Value = report.From.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        about.Cell(3, 1).Value = "To";
        about.Cell(3, 2).Value = report.To.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        about.Cell(4, 1).Value = "Generated (UTC)";
        about.Cell(4, 2).Value = report.GeneratedAt.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        about.Cell(5, 1).Value = "Employees";
        about.Cell(5, 2).Value = report.Totals.Employees;
        about.Column(1).Style.Font.Bold = true;
        about.Columns(1, 2).AdjustToContents();

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return new ReportExportFile(stream.ToArray(), XlsxContentType, FileName(report, "xlsx"));
    }

    public static ReportExportFile Csv(AttendanceSummaryReportResponse report) => Csv(report, Columns);

    public static ReportExportFile Csv(AttendanceSummaryReportResponse report, IReadOnlyList<AttendanceSummaryColumn> columns)
    {
        var sb = new StringBuilder();
        sb.AppendJoin(',', columns.Select(c => Field(c.Header))).Append("\r\n");
        foreach (var r in report.Rows)
        {
            sb.AppendJoin(',', columns.Select(c => c.Value(r) switch
            {
                string text => Field(text),
                int number => number.ToString(CultureInfo.InvariantCulture),
                decimal number => number.ToString("0.0", CultureInfo.InvariantCulture),
                _ => string.Empty,
            }));
            sb.Append("\r\n");
        }

        // BOM so Excel opens non-Latin names (Tamil, Sinhala) correctly.
        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
        return new ReportExportFile(bytes, CsvContentType, FileName(report, "csv"));
    }

    private static string FileName(AttendanceSummaryReportResponse report, string extension) =>
        $"attendance-summary-{report.From:yyyy-MM-dd}-to-{report.To:yyyy-MM-dd}.{extension}";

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

using System.Globalization;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Features.Reports.Common;

namespace ONEVO.Application.Features.DevPlatform.Audit.Common;

/// <summary>A downloadable log and the number of rows in it.</summary>
public sealed record AuditLogExport(ReportFile File, int RowCount)
{
    /// <summary>A larger result is refused, never cut off: a log file with missing rows would mislead.</summary>
    public const int MaxRows = 10_000;

    internal const string TimeHeader = "Time (UTC)";

    internal static string Time(DateTimeOffset value)
        => value.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    internal static Result<AuditLogExport> Create<TRow>(
        IReadOnlyList<TRow> rows,
        int totalCount,
        IReadOnlyList<ReportColumn<TRow>> columns,
        string fileBaseName,
        DateOnly today)
    {
        if (totalCount > MaxRows)
        {
            return Result<AuditLogExport>.UnprocessableEntity(string.Create(
                CultureInfo.InvariantCulture,
                $"{totalCount} rows match, and one file can hold {MaxRows}. Choose a shorter date range."));
        }

        var file = ReportFileWriter.Csv(
            rows, columns, string.Create(CultureInfo.InvariantCulture, $"{fileBaseName}-{today:yyyy-MM-dd}"));
        return Result<AuditLogExport>.Success(new AuditLogExport(file, rows.Count));
    }
}

using MediatR;
using ONEVO.Application.Common.Authorization;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.Employee.RepositoryInterfaces;
using ONEVO.Application.Features.CoreHr.EmployeeAuthority.Models;
using ONEVO.Application.Features.CoreHr.EmployeeAuthority.ServiceInterfaces;
using ONEVO.Application.Features.Monitoring.ActivityMonitoring.RepositoryInterfaces;
using ONEVO.Application.Features.Reports.Common;
using ONEVO.Application.Features.TimeAttendance.RepositoryInterfaces;
using ONEVO.Domain.Features.Monitoring.ActivityMonitoring.Entities;

namespace ONEVO.Application.Features.Reports.Productivity;

/// <summary>
/// Productivity summary: per visible employee (monitoring:read, visibility coverage including themselves, the same
/// rule as the other reports), the activity daily summaries summed over the range up to yesterday. Everyone visible
/// gets a row; people with no data have blank figures.
/// </summary>
public sealed class ProductivityReportHandler(
    ICurrentUser currentUser,
    IEmployeeRepository employees,
    IEmployeeAuthorityResolver authority,
    IAttendanceReadRepository attendance,
    IActivityDailySummaryRepository activity,
    IDateTimeProvider clock)
    : IRequestHandler<GetProductivitySummaryQuery, Result<ProductivityReportResponse>>,
      IRequestHandler<ExportProductivitySummaryQuery, Result<ReportFile>>
{
    public const int MaxRangeDays = 92;

    private const string MonitoringReadPermission = PermissionCatalog.Monitoring.Read;

    public async Task<Result<ProductivityReportResponse>> Handle(GetProductivitySummaryQuery query, CancellationToken ct)
    {
        if (!currentUser.IsAuthenticated || !currentUser.HasPermission(MonitoringReadPermission))
            return Result<ProductivityReportResponse>.Failure("Access denied.", 403);
        if (query.To < query.From)
            return Result<ProductivityReportResponse>.Failure("The end date must be on or after the start date.", 400);
        if (query.To.DayNumber - query.From.DayNumber + 1 > MaxRangeDays)
            return Result<ProductivityReportResponse>.Failure($"Pick a range of {MaxRangeDays} days or fewer.", 400);

        var tenantId = currentUser.TenantId;
        var now = clock.UtcNow;
        // The nightly job writes a day's summary after it ends, so today (UTC) and later are never counted.
        var yesterday = DateOnly.FromDateTime(now.UtcDateTime).AddDays(-1);
        DateOnly? countedTo = query.From > yesterday ? null : (query.To < yesterday ? query.To : yesterday);

        var actor = await employees.GetDefaultForUserAsync(tenantId, currentUser.UserId, ct);
        if (actor?.LegalEntityId is null)
            return Result<ProductivityReportResponse>.Failure("Current employee record was not found.", 404);

        var visibility = await authority.ResolveVisibilityAsync(
            new EmployeeAuthorityVisibilityRequest(
                currentUser.UserId,
                actor.LegalEntityId.Value,
                MonitoringReadPermission,
                IncludeSelf: true,
                EmployeeAuthorityPurpose.EmployeeListRead), ct);
        var covered = visibility.EmployeeIds.Distinct().ToList();
        if (covered.Count == 0)
            return Result<ProductivityReportResponse>.Success(new ProductivityReportResponse(
                query.From, query.To, countedTo, [], [], EmptyTotals, now));

        var identities = await attendance.ListEmployeeIdentitiesAsync(tenantId, actor.LegalEntityId.Value, covered, ct);
        var people = await employees.ListByIdsAsync(tenantId, covered, ct);

        IReadOnlyList<ActivityDailySummary> summaries = [];
        var workedMinutes = new Dictionary<Guid, int>();
        if (countedTo is { } last)
        {
            summaries = await activity.ListForEmployeesAsync(tenantId, covered, query.From, last, ct);
            var records = await attendance.ListRecordsForEmployeesAsync(tenantId, covered, query.From, last, ct);
            foreach (var record in records
                         .GroupBy(r => (r.EmployeeId, r.Date))
                         .Select(g => g.OrderByDescending(r => r.UpdatedAt).First()))
                workedMinutes[record.EmployeeId] = workedMinutes.GetValueOrDefault(record.EmployeeId) + record.WorkedMinutes;
        }
        var byEmployee = summaries
            .GroupBy(s => (s.EmployeeId, s.Date))
            .Select(g => g.OrderByDescending(s => s.UpdatedAt ?? s.CreatedAt).First())
            .ToLookup(s => s.EmployeeId);

        var departments = covered
            .Select(id => (Id: people.GetValueOrDefault(id)?.DepartmentId, Name: identities.GetValueOrDefault(id)?.Department))
            .Where(d => d.Id is not null && d.Name is not null)
            .GroupBy(d => d.Id!.Value)
            .Select(g => new ProductivityReportDepartment(g.Key, g.First().Name!))
            .OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var search = query.Search?.Trim();
        var rows = covered
            .Where(id => identities.ContainsKey(id))
            .Where(id => query.DepartmentId is null || people.GetValueOrDefault(id)?.DepartmentId == query.DepartmentId)
            .Select(id => BuildRow(id, identities[id].EmployeeNumber, identities[id].DisplayName, identities[id].Department,
                byEmployee[id].ToList(), workedMinutes.TryGetValue(id, out var worked) ? worked : null))
            .Where(r => string.IsNullOrEmpty(search)
                || r.Name.Contains(search, StringComparison.OrdinalIgnoreCase)
                || r.EmployeeNumber.Contains(search, StringComparison.OrdinalIgnoreCase))
            .OrderBy(r => r.EmployeeNumber, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return Result<ProductivityReportResponse>.Success(new ProductivityReportResponse(
            query.From, query.To, countedTo, rows, departments, Totals(rows), now));
    }

    public async Task<Result<ReportFile>> Handle(ExportProductivitySummaryQuery query, CancellationToken ct)
    {
        var format = string.IsNullOrWhiteSpace(query.Format) ? "xlsx" : query.Format.Trim().ToLowerInvariant();
        if (format is not ("xlsx" or "csv"))
            return Result<ReportFile>.Failure("Format must be 'xlsx' or 'csv'.", 400);
        var columns = ProductivityReportColumns.Resolve(query.Columns);
        if (columns is null)
            return Result<ReportFile>.Failure("One or more columns are not part of this report.", 400);

        var report = await Handle(new GetProductivitySummaryQuery(query.From, query.To, query.DepartmentId, query.Search), ct);
        if (!report.IsSuccess)
            return Result<ReportFile>.Failure(report.Error ?? "Couldn't build the report.", report.StatusCode ?? 400);

        return Result<ReportFile>.Success(format == "csv"
            ? ProductivityReportColumns.Csv(report.Value!, columns)
            : ProductivityReportColumns.Xlsx(report.Value!, columns));
    }

    private static readonly ProductivityReportTotals EmptyTotals = new(0, 0, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, null);

    private static ProductivityReportRow BuildRow(
        Guid id, string? number, string? name, string? department,
        IReadOnlyList<ActivityDailySummary> days, int? workedMinutes)
    {
        var worked = workedMinutes is int w ? Hours(w) : (decimal?)null;
        if (days.Count == 0)
            return new ProductivityReportRow(id, number ?? string.Empty, name ?? "Unknown", department, 0, worked,
                null, null, null, null, null, null, null, null, null, null);

        var active = days.Sum(d => d.TotalActiveMinutes);
        var idle = days.Sum(d => d.TotalIdleMinutes);
        return new ProductivityReportRow(
            id,
            number ?? string.Empty,
            name ?? "Unknown",
            department,
            days.Count,
            worked,
            Hours(active),
            Hours(idle),
            Hours(days.Sum(d => d.TotalMeetingMinutes)),
            Hours(days.Sum(d => d.FocusMinutes)),
            Hours(days.Sum(d => d.ProductiveAppMinutes)),
            Hours(days.Sum(d => d.PersonalAppMinutes)),
            Hours(days.Sum(d => d.UnknownAppMinutes)),
            Percent(active, idle),
            Math.Round(days.Average(d => d.ActivityScore), 1, MidpointRounding.AwayFromZero),
            Math.Round(days.Average(d => d.DataCoveragePercentage), 1, MidpointRounding.AwayFromZero));
    }

    private static ProductivityReportTotals Totals(IReadOnlyList<ProductivityReportRow> rows)
    {
        var active = rows.Sum(r => r.ActiveHours ?? 0m);
        var idle = rows.Sum(r => r.IdleHours ?? 0m);
        return new ProductivityReportTotals(
            rows.Count,
            rows.Sum(r => r.DaysWithData),
            rows.Sum(r => r.WorkedHours ?? 0m),
            active,
            idle,
            rows.Sum(r => r.MeetingHours ?? 0m),
            rows.Sum(r => r.FocusHours ?? 0m),
            rows.Sum(r => r.WorkAppHours ?? 0m),
            rows.Sum(r => r.PersonalAppHours ?? 0m),
            rows.Sum(r => r.UnknownAppHours ?? 0m),
            active + idle > 0 ? Math.Round(active / (active + idle) * 100m, 1, MidpointRounding.AwayFromZero) : null);
    }

    private static decimal Hours(int minutes) => Math.Round(minutes / 60m, 2, MidpointRounding.AwayFromZero);

    private static decimal? Percent(int active, int idle) =>
        active + idle > 0 ? Math.Round(active * 100m / (active + idle), 1, MidpointRounding.AwayFromZero) : null;
}

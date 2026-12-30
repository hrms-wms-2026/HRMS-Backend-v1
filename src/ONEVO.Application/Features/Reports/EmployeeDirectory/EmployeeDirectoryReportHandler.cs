using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.Employee.DTOs.Responses;
using ONEVO.Application.Features.CoreHr.Employee.Models;
using ONEVO.Application.Features.CoreHr.Employee.RepositoryInterfaces;
using ONEVO.Application.Features.CoreHr.EmployeeAuthority.Models;
using ONEVO.Application.Features.CoreHr.EmployeeAuthority.ServiceInterfaces;
using ONEVO.Application.Features.Reports.Common;
using Employee = ONEVO.Domain.Features.CoreHr.Entities.Employee;

namespace ONEVO.Application.Features.Reports.EmployeeDirectory;

/// <summary>
/// Employee directory. Visibility is the Employees list's: relationship-based (management coverage plus yourself)
/// in the viewer's default legal entity, with no permission needed. The rows come from the same repository query
/// as the Employees list, so the report shows the same people and the same field values.
/// </summary>
public sealed class EmployeeDirectoryReportHandler(
    ICurrentUser currentUser,
    IEmployeeRepository employees,
    IEmployeeAuthorityResolver authority,
    IDateTimeProvider clock)
    : IRequestHandler<GetEmployeeDirectoryReportQuery, Result<EmployeeDirectoryReportResponse>>,
      IRequestHandler<ExportEmployeeDirectoryReportQuery, Result<ReportFile>>
{
    public const int PageSize = 500;
    public const int RecentJoinerDays = 90;

    public async Task<Result<EmployeeDirectoryReportResponse>> Handle(
        GetEmployeeDirectoryReportQuery query, CancellationToken ct)
    {
        if (!currentUser.IsAuthenticated)
            return Result<EmployeeDirectoryReportResponse>.Failure("Access denied.", 403);

        var types = (query.EmploymentTypes ?? []).Where(t => !string.IsNullOrWhiteSpace(t))
            .Select(t => t.Trim().ToLowerInvariant()).ToHashSet();
        if (types.Any(t => !EmployeeDirectoryEmploymentTypes.All.Contains(t)))
            return Result<EmployeeDirectoryReportResponse>.Failure("One or more employment types are not part of this report.", 400);

        var tenantId = currentUser.TenantId;
        var now = clock.UtcNow;
        var asOf = DateOnly.FromDateTime(now.UtcDateTime);
        var empty = new EmployeeDirectoryReportResponse(asOf, [], [], new EmployeeDirectoryReportTotals(0, 0, 0), now);

        var actor = await employees.GetDefaultForUserAsync(tenantId, currentUser.UserId, ct);
        if (actor?.LegalEntityId is null)
            return Result<EmployeeDirectoryReportResponse>.Success(empty);
        var legalEntityId = actor.LegalEntityId.Value;

        var visibility = await authority.ResolveVisibilityAsync(
            new EmployeeAuthorityVisibilityRequest(
                currentUser.UserId,
                legalEntityId,
                EmployeeAuthorityVisibilityRequest.RelationshipOnly,
                IncludeSelf: true,
                EmployeeAuthorityPurpose.EmployeeListRead), ct);
        if (visibility.EmployeeIds.Count == 0)
            return Result<EmployeeDirectoryReportResponse>.Success(empty);

        // Same fail-closed scope as ListEmployeesQueryHandler: RestrictToEmployeeIds is what applies, and an empty
        // fallback scope means a missing id set shows nobody rather than the whole tenant.
        var noFallbackScope = new EmployeeVisibilityScope(
            false, null, new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>());
        var filter = new EmployeeListFilter(
            Search: null,
            DepartmentId: null,
            LegalEntityId: legalEntityId,
            RestrictToEmployeeIds: visibility.EmployeeIds.ToHashSet(),
            EmploymentTypeCodes: types.Count > 0 ? types.ToList() : null,
            SortBy: "name");

        var visible = new List<EmployeeListItemResponse>();
        for (var page = 1; ; page++)
        {
            var (items, total) = await employees.ListVisibleAsync(tenantId, noFallbackScope, filter, page, PageSize, ct);
            visible.AddRange(items);
            // Stop on the total, not on a short page, so a repository that caps the page size still returns everyone.
            if (items.Count == 0 || visible.Count >= total)
                break;
        }

        var departments = visible
            .Where(e => e.DepartmentId is not null && !string.IsNullOrWhiteSpace(e.DepartmentName))
            .GroupBy(e => e.DepartmentId!.Value)
            .Select(g => new EmployeeDirectoryReportOption(g.Key, g.First().DepartmentName!))
            .OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var search = query.Search?.Trim();
        var matching = visible
            .Where(e => query.DepartmentId is null || e.DepartmentId == query.DepartmentId)
            .Where(e => string.IsNullOrEmpty(search)
                || e.FullName.Contains(search, StringComparison.OrdinalIgnoreCase)
                || e.EmployeeNumber.Contains(search, StringComparison.OrdinalIgnoreCase)
                || e.Email.Contains(search, StringComparison.OrdinalIgnoreCase))
            .ToList();

        var records = matching.Count == 0
            ? new Dictionary<Guid, Employee>()
            : await employees.ListByIdsAsync(tenantId, matching.Select(e => e.Id).ToList(), ct);

        var rows = matching
            .Select(e =>
            {
                DateOnly? hired = records.TryGetValue(e.Id, out var record) ? record.HireDate : null;
                return new EmployeeDirectoryReportRow(
                    e.Id,
                    e.EmployeeNumber,
                    e.FullName.Trim(),
                    e.DepartmentName,
                    e.PositionName,
                    e.ReportingManagerName?.Trim(),
                    e.EmploymentTypeLabel,
                    e.LegalEntityName,
                    e.WorkModeLabel,
                    e.Email,
                    StatusLabel(e.Status),
                    hired,
                    hired is { } h && h <= asOf
                        ? Math.Round((asOf.DayNumber - h.DayNumber) / 365.25m, 1, MidpointRounding.AwayFromZero)
                        : null);
            })
            .OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.EmployeeNumber, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var recentFrom = asOf.AddDays(-RecentJoinerDays);
        var totals = new EmployeeDirectoryReportTotals(
            rows.Count,
            rows.Where(r => !string.IsNullOrWhiteSpace(r.Department))
                .Select(r => r.Department!).Distinct(StringComparer.OrdinalIgnoreCase).Count(),
            rows.Count(r => r.HireDate is { } h && h > recentFrom && h <= asOf));

        return Result<EmployeeDirectoryReportResponse>.Success(
            new EmployeeDirectoryReportResponse(asOf, rows, departments, totals, now));
    }

    public async Task<Result<ReportFile>> Handle(ExportEmployeeDirectoryReportQuery query, CancellationToken ct)
    {
        var format = string.IsNullOrWhiteSpace(query.Format) ? "xlsx" : query.Format.Trim().ToLowerInvariant();
        if (format is not ("xlsx" or "csv"))
            return Result<ReportFile>.Failure("Format must be 'xlsx' or 'csv'.", 400);
        var columns = EmployeeDirectoryReportColumns.Resolve(query.Columns);
        if (columns is null)
            return Result<ReportFile>.Failure("One or more columns are not part of this report.", 400);

        var report = await Handle(new GetEmployeeDirectoryReportQuery(
            query.DepartmentId, query.Search, query.EmploymentTypes), ct);
        if (!report.IsSuccess)
            return Result<ReportFile>.Failure(report.Error ?? "Couldn't build the report.", report.StatusCode ?? 400);

        return Result<ReportFile>.Success(format == "csv"
            ? EmployeeDirectoryReportColumns.Csv(report.Value!, columns)
            : EmployeeDirectoryReportColumns.Xlsx(report.Value!, columns));
    }

    /// <summary>The list query returns the employment status code ("on_leave"); the report shows words.</summary>
    private static string StatusLabel(string? code) => code?.Trim().ToLowerInvariant() switch
    {
        "active" => "Active",
        "on_leave" => "On time off",
        "suspended" => "Suspended",
        "terminated" => "Terminated",
        "offboarding" => "Offboarding",
        "resigned" => "Resigned",
        null or "" => "Unknown",
        var other => char.ToUpperInvariant(other[0]) + other[1..].Replace('_', ' '),
    };
}

using Microsoft.EntityFrameworkCore;
using ONEVO.Application.Common.Helpers;
using ONEVO.Application.Features.CoreHr.Employee.DTOs.Responses;
using ONEVO.Application.Features.CoreHr.Employee.Models;
using ONEVO.Application.Features.CoreHr.Employee.RepositoryInterfaces;
using ONEVO.Application.Features.Leave.Request.RepositoryInterfaces;
using ONEVO.Application.Features.Monitoring.ActivityMonitoring.ServiceInterfaces;
using ONEVO.Application.Features.Monitoring.CheckIn.RepositoryInterfaces;
using ONEVO.Application.Features.Monitoring.Notifications.RepositoryInterfaces;
using ONEVO.Application.Features.TimeAttendance.RepositoryInterfaces;
using ONEVO.Application.Features.TimeAttendance.Schedules;
using ONEVO.Infrastructure.Persistence.Repositories.TimeAttendance;
using ONEVO.Infrastructure.Persistence.SqlServer;

using ONEVO.Application.Features.TimeAttendance.Services;
using ONEVO.Domain.Features.TimeAttendance.Alerts;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Domain.Features.Monitoring.Notifications.Entities;
using ONEVO.Domain.Features.TimeAttendance.Entities;
using ONEVO.Domain.Lookups;
using EmployeeEntity = ONEVO.Domain.Features.CoreHr.Entities.Employee;

namespace ONEVO.Infrastructure.Persistence.Repositories.CoreHr;

public class EfEmployeeRepository : IEmployeeRepository
{
    private readonly ApplicationDbContext _db;
    private readonly IAttendanceReadRepository? _attendance;
    private readonly ILeaveRequestReadRepository? _leaveRequests;
    private readonly IMonitoringToggleResolver? _toggles;
    private readonly INotificationRepository? _notifications;
    private readonly ICheckInRepository? _checkIns;
    private readonly IExpectedWorkAreaResolver? _expectedWorkAreas;
    private readonly IEmployeeWorkLocationRepository? _workLocations;
    private readonly IEmployeeWorkScheduleProvider _workSchedules;

    public EfEmployeeRepository(
        ApplicationDbContext db,
        IAttendanceReadRepository? attendance = null,
        ILeaveRequestReadRepository? leaveRequests = null,
        IMonitoringToggleResolver? toggles = null,
        INotificationRepository? notifications = null,
        ICheckInRepository? checkIns = null,
        IExpectedWorkAreaResolver? expectedWorkAreas = null,
        IEmployeeWorkLocationRepository? workLocations = null,
        IEmployeeWorkScheduleProvider? workSchedules = null)
    {
        _db = db;
        _attendance = attendance;
        _leaveRequests = leaveRequests;
        _toggles = toggles;
        _notifications = notifications;
        _checkIns = checkIns;
        _expectedWorkAreas = expectedWorkAreas;
        _workLocations = workLocations;
        // Without an injected provider, read the schedules from this same context (as the leave/break reads below do).
        _workSchedules = workSchedules ?? new EmployeeWorkScheduleProvider(new EfEmployeeWorkScheduleRepository(db), new EfShiftRepository(db));
    }

    /// <summary>A LongIdleAlert notification is only treated as "still relevant" within this
    /// window - mirrors WellnessRuleEvaluatorJob's own 1-hour long-idle cooldown, so an alert from
    /// earlier in the day doesn't keep badging the employee hours after they resumed activity.</summary>
    private static readonly TimeSpan IdleAlertLookback = TimeSpan.FromHours(1);

    /// <summary>Mirrors LocationRuleEvaluatorJob's own 6-hour alert cooldown, so a stale alert from
    /// much earlier doesn't keep badging the employee after they returned to range.</summary>
    private static readonly TimeSpan OutsideWorkLocationAlertLookback = TimeSpan.FromHours(6);

    /// <summary>Check-in lookups use this window when deciding whether to show a camera-skip or
    /// outside-work-location warning - a generous superset of any single work day's local-timezone
    /// boundary, not a "recency" signal like IdleAlertLookback above.</summary>
    private static readonly TimeSpan CheckInLookback = TimeSpan.FromHours(24);

    /// <summary>
    /// Proven by EmployeesListIntegrationTests against real PostgreSQL (the EF InMemory
    /// provider used by the unit tests is more lenient and does not reproduce this): EF Core's
    /// query translator treats an anonymous-type projection as transparent and will keep
    /// composing further Where/OrderBy/Select over it, but refuses to translate anything
    /// chained after a projection into a user-defined record (constructor-call projection) -
    /// and a C# tuple literal can't be used in a query expression at all (CS8143: expression
    /// trees may not contain a tuple literal), so a tuple-typed helper method isn't an option
    /// either. Net effect: this whole join-filter-order-project pipeline has to stay inside a
    /// single unbroken `var`-typed anonymous-type chain, with no extracted method boundary in
    /// between (a private method can't declare an anonymous type as its return type). That
    /// forces the join clauses to be duplicated between ListVisibleAsync and
    /// GetVisibleByIdAsync below rather than shared.
    /// </summary>
    public async Task<(IReadOnlyList<EmployeeListItemResponse> Items, int TotalCount)> ListVisibleAsync(
        Guid tenantId,
        EmployeeVisibilityScope scope,
        EmployeeListFilter filter,
                int page,
        int pageSize,
        CancellationToken ct = default,
        EmployeeListAttendanceOptions? attendanceOptions = null)
    {
        var activePrimaryAssignments = _db.PositionAssignments.AsNoTracking()
            .Where(pa => pa.TenantId == tenantId
                && pa.AssignmentKind == PositionAssignmentKind.PrimaryEmployment
                && pa.AssignmentStatus == PositionAssignmentStatus.Active);

        var directManagerClosure = _db.EmployeeHierarchyClosures.AsNoTracking()
            .Where(c => c.TenantId == tenantId && c.Depth == 1);

        var joined =
            from e in _db.Employees.AsNoTracking()
            where e.TenantId == tenantId
            join dept in _db.Departments.AsNoTracking() on e.DepartmentId equals dept.Id into deptJoin
            from dept in deptJoin.DefaultIfEmpty()
            join legalEntity in _db.LegalEntities.AsNoTracking() on e.LegalEntityId equals legalEntity.Id into leJoin
            from legalEntity in leJoin.DefaultIfEmpty()
            join empType in _db.EmploymentTypes.AsNoTracking() on e.EmploymentTypeId equals empType.Id into typeJoin
            from empType in typeJoin.DefaultIfEmpty()
            join empStatus in _db.EmploymentStatuses.AsNoTracking() on e.EmploymentStatusId equals empStatus.Id into statusJoin
            from empStatus in statusJoin.DefaultIfEmpty()
            join workMode in _db.TimeAttendanceWorkModes.AsNoTracking() on e.WorkModeId equals (Guid?)workMode.Id into workModeJoin
            from workMode in workModeJoin.DefaultIfEmpty()
            join primaryAssignment in activePrimaryAssignments on e.Id equals primaryAssignment.EmployeeId into paJoin
            from primaryAssignment in paJoin.DefaultIfEmpty()
            join position in _db.Positions.AsNoTracking() on primaryAssignment!.PositionId equals position.Id into posJoin
            from position in posJoin.DefaultIfEmpty()
            join closure in directManagerClosure on e.Id equals closure.DescendantEmployeeId into closureJoin
            from closure in closureJoin.DefaultIfEmpty()
            join manager in _db.Employees.AsNoTracking() on closure!.AncestorEmployeeId equals manager.Id into managerJoin
            from manager in managerJoin.DefaultIfEmpty()
            select new { e, dept, legalEntity, empType, empStatus, workMode, position, manager };

        if (filter.RestrictToEmployeeIds is not null)
        {
            // Authoritative visible-id set from IEmployeeAuthorityResolver.ResolveVisibilityAsync -
            // takes precedence over the legacy scope filter below (an empty set is a valid,
            // deliberate "nothing visible" result, not "unrestricted").
            var restrictToEmployeeIds = filter.RestrictToEmployeeIds;
            joined = joined.Where(row => restrictToEmployeeIds.Contains(row.e.Id));
        }
        else if (!scope.CanViewAllTenantEmployees)
        {
            var ownEmployeeId = scope.OwnEmployeeId;
            var coveredPositionIds = scope.CoveredPositionIds;
            var coveredDepartmentIds = scope.CoveredDepartmentIds;
            var companyWideLegalEntityIds = scope.CompanyWideLegalEntityIds;
            var coveredEmployeeIds = scope.CoveredEmployeeIds;

            joined = joined.Where(row =>
                (ownEmployeeId != null && row.e.Id == ownEmployeeId.Value)
                || (row.position != null && coveredPositionIds.Contains(row.position.Id))
                || (row.dept != null && coveredDepartmentIds.Contains(row.dept.Id))
                || (row.legalEntity != null && companyWideLegalEntityIds.Contains(row.legalEntity.Id))
                || coveredEmployeeIds.Contains(row.e.Id));
        }

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var normalized = filter.Search.Trim().ToLower();
            joined = joined.Where(row =>
                row.e.FirstName.ToLower().Contains(normalized)
                || row.e.LastName.ToLower().Contains(normalized)
                || row.e.Email.ToLower().Contains(normalized)
                || row.e.EmployeeNumber.ToLower().Contains(normalized));
        }

        if (filter.DepartmentId is not null)
        {
            joined = joined.Where(row => row.dept != null && row.dept.Id == filter.DepartmentId.Value);
        }

        if (filter.LegalEntityId is not null)
        {
            joined = joined.Where(row => row.legalEntity != null && row.legalEntity.Id == filter.LegalEntityId.Value);
        }

        if (filter.PositionId is not null)
        {
            joined = joined.Where(row => row.position != null && row.position.Id == filter.PositionId.Value);
        }

        if (filter.EmploymentTypeCodes is { Count: > 0 })
        {
            var employmentTypeCodes = filter.EmploymentTypeCodes.ToList();
            joined = joined.Where(row => row.empType != null && employmentTypeCodes.Contains(row.empType.Code));
        }

        if (filter.ReportingManagerId is not null)
        {
            joined = joined.Where(row => row.manager != null && row.manager.Id == filter.ReportingManagerId.Value);
        }

        if (filter.DepartmentIds is { Count: > 0 })
        {
            var departmentIds = filter.DepartmentIds.ToList();
            joined = joined.Where(row => row.dept != null && departmentIds.Contains(row.dept.Id));
        }

        if (filter.PositionIds is { Count: > 0 })
        {
            var positionIds = filter.PositionIds.ToList();
            joined = joined.Where(row => row.position != null && positionIds.Contains(row.position.Id));
        }

        if (filter.ReportingManagerIds is { Count: > 0 })
        {
            var managerIds = filter.ReportingManagerIds.ToList();
            joined = joined.Where(row => row.manager != null && managerIds.Contains(row.manager.Id));
        }

        if (filter.ActiveOnly)
        {
            joined = joined.Where(row => row.e.EmploymentStatusId == EmploymentStatusIds.Active);
        }

        var totalCount = await joined.CountAsync(ct);

        var descending = filter.SortDescending;
        joined = filter.SortBy switch
        {
            "name" => descending
                ? joined.OrderByDescending(row => row.e.LastName).ThenByDescending(row => row.e.FirstName).ThenBy(row => row.e.Id)
                : joined.OrderBy(row => row.e.LastName).ThenBy(row => row.e.FirstName).ThenBy(row => row.e.Id),
            "employeeNumber" => descending
                ? joined.OrderByDescending(row => row.e.EmployeeNumber).ThenBy(row => row.e.Id)
                : joined.OrderBy(row => row.e.EmployeeNumber).ThenBy(row => row.e.Id),
            "position" => descending
                ? joined.OrderByDescendingNullsFirst(row => row.position != null ? row.position.Name : null).ThenBy(row => row.e.LastName).ThenBy(row => row.e.Id)
                : joined.OrderByNullsLast(row => row.position != null ? row.position.Name : null).ThenBy(row => row.e.LastName).ThenBy(row => row.e.Id),
            "department" => descending
                ? joined.OrderByDescendingNullsFirst(row => row.dept != null ? row.dept.Name : null).ThenBy(row => row.e.LastName).ThenBy(row => row.e.Id)
                : joined.OrderByNullsLast(row => row.dept != null ? row.dept.Name : null).ThenBy(row => row.e.LastName).ThenBy(row => row.e.Id),
            "employmentType" => descending
                ? joined.OrderByDescendingNullsFirst(row => row.empType != null ? row.empType.Label : null).ThenBy(row => row.e.LastName).ThenBy(row => row.e.Id)
                : joined.OrderByNullsLast(row => row.empType != null ? row.empType.Label : null).ThenBy(row => row.e.LastName).ThenBy(row => row.e.Id),
            "manager" => descending
                ? joined.OrderByDescendingNullsFirst(row => row.manager != null ? row.manager.LastName : null).ThenBy(row => row.e.LastName).ThenBy(row => row.e.Id)
                : joined.OrderByNullsLast(row => row.manager != null ? row.manager.LastName : null).ThenBy(row => row.e.LastName).ThenBy(row => row.e.Id),
            _ => joined.OrderBy(row => row.e.LastName).ThenBy(row => row.e.Id),
        };

        if (attendanceOptions is not null)
        {
            // Attendance-sensitive ordering must happen over the complete filtered result before
            // Skip/Take. All attendance, break, and approved-leave reads are batched; there is
            // intentionally no per-employee Today-state call.
            var rows = await joined.ToListAsync(ct);
            var entityByEmployeeId = rows
                .GroupBy(row => row.e.Id)
                .ToDictionary(group => group.Key, group => group.First().legalEntity);
            // Everyone's work schedule in one read, up to the latest local "today" among their legal entities; each
            // employee's today uses their own version in force that day, or the legal entity's hours.
            var localTodays = entityByEmployeeId.Values.OfType<ONEVO.Domain.Features.OrgStructure.Entities.LegalEntity>()
                .Select(entity => AttendanceScheduleResolver.LocalClock(entity, attendanceOptions.UtcNow).WorkDate)
                .ToList();
            var workSchedules = localTodays.Count == 0
                ? EmployeeWorkScheduleLookup.Empty
                : await _workSchedules.LoadAsync(tenantId, entityByEmployeeId.Keys.ToList(), localTodays.Max(), ct);
            var scheduleByEmployeeId = entityByEmployeeId.ToDictionary(
                pair => pair.Key,
                pair => pair.Value is { } entity
                    ? AttendanceScheduleResolver.Resolve(
                        entity, date => workSchedules.For(pair.Key, entity, date), attendanceOptions.UtcNow)
                    : null);

            var resolutions = scheduleByEmployeeId.Values
                .Where(resolution => resolution is not null)
                .Select(resolution => resolution!)
                .ToList();
            var employeeIds = scheduleByEmployeeId.Keys.ToArray();
            var attendanceRecords = new List<AttendanceRecord>();
            var approvedLeaveRequests = new List<ONEVO.Domain.Features.Leave.Request.Entities.LeaveRequest>();
            var breakRecords = new List<BreakRecord>();
            var exemptions = ONEVO.Application.Features.TimeAttendance.Exemptions.ClockInExemptionLookup.Empty;
            if (resolutions.Count != 0)
            {
                var minWorkDate = resolutions.Min(resolution => resolution.WorkDate);
                var maxWorkDate = resolutions.Max(resolution => resolution.WorkDate);
                exemptions = await new EfClockInExemptionRepository(_db).LoadAsync(
                    tenantId, employeeIds, minWorkDate, maxWorkDate, ct);
                var leaveFromStart = new DateTimeOffset(minWorkDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc));
                var leaveToExclusive = new DateTimeOffset(maxWorkDate.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc));
                attendanceRecords = await _db.AttendanceRecords.AsNoTracking()
                    .Where(record => record.TenantId == tenantId
                        && employeeIds.Contains(record.EmployeeId)
                        && record.Date >= minWorkDate
                        && record.Date <= maxWorkDate)
                    .ToListAsync(ct);
                approvedLeaveRequests = _leaveRequests is not null
                    ? (await _leaveRequests.ListApprovedCoveringAsync(
                        tenantId, employeeIds, minWorkDate, maxWorkDate, ct)).ToList()
                    : await _db.LeaveRequests.AsNoTracking()
                        .Where(request => request.TenantId == tenantId
                            && employeeIds.Contains(request.EmployeeId)
                            && request.Status == ONEVO.Domain.Features.Leave.Common.LeaveRequestStatuses.Approved
                            && request.StartAt < leaveToExclusive
                            && request.EndAt > leaveFromStart)
                        .ToListAsync(ct);

                var localWindows = resolutions
                    .Select(resolution => AttendanceTodayStateService.GetLocalDayWindow(
                        resolution.WorkDate, resolution.TimeZone))
                    .ToList();
                var minWindowStart = localWindows.Min(window => window.Start);
                var maxWindowEnd = localWindows.Max(window => window.End);
                breakRecords = _attendance is not null
                    ? (await _attendance.ListBreaksForEmployeesAsync(
                        tenantId, employeeIds, minWindowStart, maxWindowEnd, ct)).ToList()
                    : await _db.BreakRecords.AsNoTracking()
                        .Where(record => record.TenantId == tenantId
                            && employeeIds.Contains(record.EmployeeId)
                            && record.BreakStart < maxWindowEnd
                            && (record.BreakEnd == null || record.BreakEnd > minWindowStart))
                        .ToListAsync(ct);
            }
            var attendanceByEmployeeAndDate = attendanceRecords
                .GroupBy(record => (record.EmployeeId, record.Date))
                .ToDictionary(group => group.Key, group => group.First());
            var leavesByEmployee = approvedLeaveRequests
                .GroupBy(request => request.EmployeeId)
                .ToDictionary(group => group.Key, group => group.ToArray());
            var breaksByEmployee = breakRecords
                .GroupBy(record => record.EmployeeId)
                .ToDictionary(group => group.Key, group => (IReadOnlyList<BreakRecord>)group.ToArray());

            var projectedRows = rows
                .Select(row =>
                {
                    scheduleByEmployeeId.TryGetValue(row.e.Id, out var resolution);
                    var record = resolution is not null
                        && attendanceByEmployeeAndDate.TryGetValue((row.e.Id, resolution.WorkDate), out var matchingRecord)
                            ? matchingRecord
                            : null;
                    var hasClockedInToday = record?.ActualStart is not null;
                    var isActive = string.Equals(
                        row.empStatus?.Code, "active", StringComparison.OrdinalIgnoreCase);
                    var schedule = resolution?.Schedule ?? new AttendanceSchedule("not_configured", false, null, null, null);
                    var hasApprovedLeave = resolution is not null
                        && leavesByEmployee.TryGetValue(row.e.Id, out var employeeLeaves)
                        && employeeLeaves.Any(request => DateOnly.FromDateTime(request.StartAt.UtcDateTime) <= resolution.WorkDate
                            && DateOnly.FromDateTime(request.EndAt.UtcDateTime) >= resolution.WorkDate);
                    breaksByEmployee.TryGetValue(row.e.Id, out var employeeBreaks);
                    // No resolution means no legal entity, so there is no allowance (and no summary).
                    var breakAllowanceMinutes = resolution is not null
                        ? workSchedules.For(row.e.Id, row.legalEntity, resolution.WorkDate).BreakMinutes
                        : null;
                    var breakUsedMinutes = resolution is not null && employeeBreaks is not null
                        ? AttendanceTodayStateService.CalculateBreakUsage(
                            employeeBreaks,
                            AttendanceTodayStateService.GetLocalDayWindow(
                                resolution.WorkDate, resolution.TimeZone),
                            resolution.LocalNow)
                        : 0;
                    var hasOpenBreak = employeeBreaks?.Any(breakRecord => breakRecord.BreakEnd is null) ?? false;
                    var status = resolution is null
                        ? null
                        : AttendanceDayStatusResolver.Resolve(
                            schedule,
                            "configured",
                            record,
                            hasApprovedLeave,
                            hasOpenBreak,
                            breakAllowanceMinutes,
                            breakUsedMinutes,
                            resolution.LocalNow,
                            resolution.LocalNow,
                            clockInRequired: !exemptions.IsExempt(row.e.Id, resolution.WorkDate));
                    var attendanceSummary = resolution is null || !isActive
                        ? null
                        : new EmployeeListAttendanceSummaryResponse(
                            status!.AttentionType == "not_clocked_in",
                            status.ShouldHaveClockedIn,
                            hasClockedInToday,
                            resolution.WorkDate,
                            resolution.Timezone,
                            status.ShouldHaveClockedIn ? resolution.Schedule.Start?.ToString("HH:mm") : null,
                            status.AttentionType == "not_clocked_in" ? status.AttentionLabel : null,
                            status.Status,
                            status.StatusLabel,
                            status.AttentionType,
                            status.AttentionSeverity,
                            status.AttentionLabel,
                            breakUsedMinutes,
                            breakAllowanceMinutes,
                            status.BreakOverageMinutes,
                            status.IsOverBreakAllowance);

                    return new
                    {
                        Row = row,
                        AttendanceSummary = attendanceSummary,
                        HasClockedInToday = hasClockedInToday,
                    };
                });
            // Attention-priority ordering applies only when no explicit sort was requested; an
            // explicit sort keeps the database order already applied to rows above.
            var orderedRows = filter.SortBy is null
                ? projectedRows
                    .OrderByDescending(row => GetAttentionPriority(row.AttendanceSummary?.AttentionType))
                    .ThenBy(row => row.Row.e.LastName)
                    .ThenBy(row => row.Row.e.Id)
                    .AsEnumerable()
                : projectedRows;
            var pagedRows = orderedRows.Skip((page - 1) * pageSize).Take(pageSize).ToList();

            // Phase A monitoring warnings (idle-too-long, camera-verification-skipped): deliberately
            // scoped to just this page rather than the full filtered set above, to avoid an
            // O(tenant-size) toggle-resolution fan-out on every list request. That means a row with
            // one of these warnings does not get bumped into the higher attention-priority sort tier
            // it would otherwise earn - an accepted Phase A trade-off, not a bug.
            var monitoringWarnings = await ResolveMonitoringWarningOverridesAsync(
                tenantId,
                pagedRows
                    .Where(row => row.AttendanceSummary is not null)
                    .Select(row => new PagedEmployeeMonitoringRow(
                        row.Row.e, row.Row.legalEntity, row.HasClockedInToday, row.AttendanceSummary!))
                    .ToList(),
                attendanceOptions.UtcNow,
                ct);

            // Open attendance alerts awaiting review (plan E1, D-a): one grouped query for the page, not one per row.
            var pagedIds = pagedRows.Where(row => row.AttendanceSummary is not null).Select(row => row.Row.e.Id).ToList();
            var openAlerts = pagedIds.Count == 0
                ? new Dictionary<Guid, int>()
                : await _db.AttendanceAlerts.AsNoTracking()
                    .Where(a => a.TenantId == tenantId && pagedIds.Contains(a.EmployeeId) && a.Status == AttendanceAlertStatuses.Open)
                    .GroupBy(a => a.EmployeeId)
                    .Select(g => new { g.Key, Count = g.Count() })
                    .ToDictionaryAsync(x => x.Key, x => x.Count, ct);
            EmployeeListAttendanceSummaryResponse? WithAlerts(EmployeeListAttendanceSummaryResponse? summary, Guid employeeId) =>
                summary is not null && openAlerts.TryGetValue(employeeId, out var open) ? summary with { OpenAlertCount = open } : summary;

            var responseRows = pagedRows
                .Select(row => new EmployeeListItemResponse(
                    row.Row.e.Id,
                    row.Row.e.EmployeeNumber,
                    row.Row.e.FirstName + " " + row.Row.e.LastName,
                    row.Row.e.Email,
                    row.Row.dept != null ? row.Row.dept.Id : (Guid?)null,
                    row.Row.dept != null ? row.Row.dept.Name : null,
                    row.Row.position != null ? row.Row.position.Id : (Guid?)null,
                    row.Row.position != null ? row.Row.position.Name : null,
                    row.Row.legalEntity != null ? row.Row.legalEntity.Id : (Guid?)null,
                    row.Row.legalEntity != null ? row.Row.legalEntity.Name : null,
                    row.Row.empType != null ? row.Row.empType.Label : row.Row.e.EmploymentTypeId.ToString(),
                    row.Row.empStatus != null ? row.Row.empStatus.Code : "active",
                    row.Row.manager != null ? row.Row.manager.Id : (Guid?)null,
                    row.Row.manager != null ? row.Row.manager.FirstName + " " + row.Row.manager.LastName : null,
                    null,
                    null,
                    WithAlerts(monitoringWarnings.TryGetValue(row.Row.e.Id, out var overridden) ? overridden : row.AttendanceSummary, row.Row.e.Id),
                    row.Row.workMode != null ? row.Row.workMode.Name : null))
                .ToList();

            return (await FillPendingPositionsAsync(tenantId, responseRows, ct), totalCount);
        }

        var items = await joined
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(row => new EmployeeListItemResponse(
                row.e.Id,
                row.e.EmployeeNumber,
                row.e.FirstName + " " + row.e.LastName,
                row.e.Email,
                row.dept != null ? row.dept.Id : (Guid?)null,
                row.dept != null ? row.dept.Name : null,
                row.position != null ? row.position.Id : (Guid?)null,
                row.position != null ? row.position.Name : null,
                row.legalEntity != null ? row.legalEntity.Id : (Guid?)null,
                row.legalEntity != null ? row.legalEntity.Name : null,
                row.empType != null ? row.empType.Label : row.e.EmploymentTypeId.ToString(),
                row.empStatus != null ? row.empStatus.Code : "active",
                row.manager != null ? row.manager.Id : (Guid?)null,
                row.manager != null ? row.manager.FirstName + " " + row.manager.LastName : null,
                null,
                null,
                null,
                row.workMode != null ? row.workMode.Name : null))
            .ToListAsync(ct);

                return (await FillPendingPositionsAsync(tenantId, items, ct), totalCount);
    }

    /// <summary>
    /// Invited employees only hold a "planned" assignment until they accept the invite, so the
    /// active-assignment joins above leave their position and manager blank. Fill those from the
    /// planned seat instead (flagged PositionPending) - for this page's rows only.
    /// </summary>
    private async Task<IReadOnlyList<EmployeeListItemResponse>> FillPendingPositionsAsync(
        Guid tenantId, IReadOnlyList<EmployeeListItemResponse> items, CancellationToken ct)
    {
        var missing = items.Where(i => i.PositionId is null).Select(i => i.Id).ToList();
        if (missing.Count == 0)
            return items;

        var planned = await (
            from pa in _db.PositionAssignments.AsNoTracking()
            join position in _db.Positions.AsNoTracking() on pa.PositionId equals position.Id
            where pa.TenantId == tenantId
                && missing.Contains(pa.EmployeeId)
                && pa.AssignmentKind == PositionAssignmentKind.PrimaryEmployment
                && pa.AssignmentStatus == PositionAssignmentStatus.Planned
            select new { pa.EmployeeId, pa.EffectiveFrom, pa.ReportsToEmployeeId, position.Id, position.Name, position.ReportsToPositionId })
            .ToListAsync(ct);
        if (planned.Count == 0)
            return items;

        var plannedByEmployee = planned
            .GroupBy(p => p.EmployeeId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(p => p.EffectiveFrom).First());

        // Manager: the explicit pick stored on the assignment, else the only active holder of the
        // position it reports to (same rule the closure uses once the seat is activated).
        var reportsToPositionIds = plannedByEmployee.Values
            .Where(p => p.ReportsToEmployeeId is null && p.ReportsToPositionId is not null)
            .Select(p => p.ReportsToPositionId!.Value)
            .Distinct()
            .ToList();
        var holders = reportsToPositionIds.Count == 0
            ? []
            : await (
                from pa in _db.PositionAssignments.AsNoTracking()
                where pa.TenantId == tenantId
                    && reportsToPositionIds.Contains(pa.PositionId)
                    && pa.AssignmentKind == PositionAssignmentKind.PrimaryEmployment
                    && pa.AssignmentStatus == PositionAssignmentStatus.Active
                select new { pa.PositionId, pa.EmployeeId })
                .ToListAsync(ct);
        var singleHolderByPosition = holders
            .GroupBy(h => h.PositionId)
            .Where(g => g.Count() == 1)
            .ToDictionary(g => g.Key, g => g.First().EmployeeId);

        var managerIds = plannedByEmployee.Values
            .Select(p => p.ReportsToEmployeeId
                ?? (p.ReportsToPositionId is Guid rp && singleHolderByPosition.TryGetValue(rp, out var h) ? h : (Guid?)null))
            .Where(id => id is not null)
            .Select(id => id!.Value)
            .Distinct()
            .ToList();
        var managerNames = managerIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await _db.Employees.AsNoTracking()
                .Where(e => e.TenantId == tenantId && managerIds.Contains(e.Id))
                .ToDictionaryAsync(e => e.Id, e => e.FirstName + " " + e.LastName, ct);

        return items
            .Select(item =>
            {
                if (item.PositionId is not null || !plannedByEmployee.TryGetValue(item.Id, out var p))
                    return item;
                var managerId = p.ReportsToEmployeeId
                    ?? (p.ReportsToPositionId is Guid rp && singleHolderByPosition.TryGetValue(rp, out var h) ? h : (Guid?)null);
                var managerName = managerId is Guid m && managerNames.TryGetValue(m, out var n) ? n : null;
                return item with
                {
                    PositionId = p.Id,
                    PositionName = p.Name,
                    ReportingManagerId = item.ReportingManagerId ?? (managerName is null ? null : managerId),
                    ReportingManagerName = item.ReportingManagerName ?? managerName,
                    PositionPending = true
                };
            })
            .ToList();
    }

    private static int GetAttentionPriority(string? attentionType)
        => attentionType switch
        {
            "not_clocked_in" => 7,
            "over_break" => 6,
            "worked_during_time_off" => 5,
            "worked_on_non_working_day" => 4,
            "outside_work_location" => 3,
            "camera_verification_skipped" => 2,
            "idle_too_long" => 1,
            _ => 0
        };

    private readonly record struct PagedEmployeeMonitoringRow(
        EmployeeEntity Employee,
        ONEVO.Domain.Features.OrgStructure.Entities.LegalEntity? LegalEntity,
        bool HasClockedInToday,
        EmployeeListAttendanceSummaryResponse AttendanceSummary)
    {
        public Guid EmployeeId => Employee.Id;
        public Guid UserId => Employee.UserId;
    }

    /// <summary>
    /// Layers the outside-work-location, idle-too-long and camera-verification-skipped monitoring
    /// warnings onto rows that have no higher-priority attendance warning already (AttentionType is
    /// null), in that priority order (matches GetAttentionPriority). Monitoring-only: this never
    /// blocks or locks anything, it only ever adds a warning badge, matching the same
    /// attentionType/attentionLabel/attentionSeverity fields already used for over-break/not-clocked-in.
    /// </summary>
    private async Task<Dictionary<Guid, EmployeeListAttendanceSummaryResponse>> ResolveMonitoringWarningOverridesAsync(
        Guid tenantId, IReadOnlyList<PagedEmployeeMonitoringRow> pagedRows, DateTimeOffset now, CancellationToken ct)
    {
        var overrides = new Dictionary<Guid, EmployeeListAttendanceSummaryResponse>();
        if (_notifications is null || _toggles is null || _checkIns is null)
            return overrides;

        var candidates = pagedRows.Where(row => row.AttendanceSummary.AttentionType is null).ToList();
        if (candidates.Count == 0)
            return overrides;

        var candidateUserIds = candidates.Select(row => row.UserId).Distinct().ToArray();

        var idleAlertUserIds = await _notifications.GetEmployeeIdsWithRecentAlertAsync(
            tenantId, candidateUserIds, NotificationType.LongIdleAlert, now - IdleAlertLookback, ct);

        var outsideLocationAlertUserIds = await _notifications.GetEmployeeIdsWithRecentAlertAsync(
            tenantId, candidateUserIds, NotificationType.OutsideWorkLocationAlert, now - OutsideWorkLocationAlertLookback, ct);

        var clockedInCandidates = candidates.Where(row => row.HasClockedInToday).ToList();
        var checkInsByUserId = new Dictionary<Guid, List<Domain.Features.Monitoring.CheckIn.Entities.EmployeeCheckIn>>();
        if (clockedInCandidates.Count > 0)
        {
            var checkIns = await _checkIns.ListForUsersInRangeAsync(
                tenantId, clockedInCandidates.Select(row => row.UserId).Distinct().ToArray(), now - CheckInLookback, now, ct);
            checkInsByUserId = checkIns
                .GroupBy(checkIn => checkIn.UserId)
                .ToDictionary(group => group.Key, group => group.ToList());
        }

        var workLocationsByEmployeeId = _workLocations is not null
            ? await _workLocations.ListByEmployeeIdsAsync(
                tenantId, clockedInCandidates.Select(row => row.EmployeeId).Distinct().ToArray(), ct)
            : new Dictionary<Guid, Domain.Features.TimeAttendance.Entities.EmployeeWorkLocation>();

        foreach (var row in candidates)
        {
            if (idleAlertUserIds.Contains(row.UserId))
            {
                overrides[row.EmployeeId] = row.AttendanceSummary with
                {
                    AttentionType = "idle_too_long",
                    AttentionSeverity = "warning",
                    AttentionLabel = "Idle without activity for an extended period during the shift",
                };
                continue;
            }

            if (outsideLocationAlertUserIds.Contains(row.UserId))
            {
                overrides[row.EmployeeId] = row.AttendanceSummary with
                {
                    AttentionType = "outside_work_location",
                    AttentionSeverity = "warning",
                    AttentionLabel = "Moved outside the approved work location while clocked in",
                };
                continue;
            }

            checkInsByUserId.TryGetValue(row.UserId, out var userCheckIns);

            // The on-site and remote location checks share one "how far is allowed" number: the
            // resolved Monitoring config's AllowedRadiusMeters (same employee -> work mode -> role
            // -> position -> department -> legal entity precedence chain as every other monitoring
            // capability) - there is exactly one radius concept in the product, not a separate one
            // per work mode. Moved off ClockInPolicy.AllowedRadiusMeters in Task 14.
            if (_expectedWorkAreas is not null && row.HasClockedInToday && row.LegalEntity is not null
                && await _toggles.GetAllowedRadiusMetersAsync(tenantId, row.UserId, row.LegalEntity.Id, ct) is int radiusMeters
                && await _toggles.IsEnabledAsync(tenantId, row.UserId, MonitoringCapability.WorkLocationVerification, ct))
            {
                var workArea = await ResolveWorkAreaAsync(row, ct);
                (double Latitude, double Longitude)? referencePoint = workArea switch
                {
                    "onsite" when row.LegalEntity is { OfficeLatitude: double officeLat, OfficeLongitude: double officeLon }
                        => (officeLat, officeLon),
                    "remote" when workLocationsByEmployeeId.TryGetValue(row.EmployeeId, out var workLocation)
                        => (workLocation.Latitude, workLocation.Longitude),
                    _ => null
                };

                if (referencePoint is not null)
                {
                    var located = userCheckIns?.LastOrDefault(c => c.Latitude is not null && c.Longitude is not null);
                    if (located is null)
                    {
                        overrides[row.EmployeeId] = row.AttendanceSummary with
                        {
                            AttentionType = "outside_work_location",
                            AttentionSeverity = "warning",
                            AttentionLabel = workArea == "onsite"
                                ? "Clocked in on-site without a captured location"
                                : "Clocked in without a captured location",
                        };
                        continue;
                    }

                    var distance = GeoDistanceCalculator.DistanceMeters(
                        located.Latitude!.Value, located.Longitude!.Value,
                        referencePoint.Value.Latitude, referencePoint.Value.Longitude);
                    if (distance > radiusMeters)
                    {
                        overrides[row.EmployeeId] = row.AttendanceSummary with
                        {
                            AttentionType = "outside_work_location",
                            AttentionSeverity = "warning",
                            AttentionLabel = workArea == "onsite"
                                ? "Checked in outside the expected office location"
                                : "Checked in outside the registered work location",
                        };
                        continue;
                    }
                }
            }

            var hasFaceScan = userCheckIns?.Any(c => c.FaceScanId is not null) ?? false;
            if (row.HasClockedInToday && !hasFaceScan
                && await _toggles.IsEnabledAsync(tenantId, row.UserId, MonitoringCapability.IdentityVerification, ct))
            {
                overrides[row.EmployeeId] = row.AttendanceSummary with
                {
                    AttentionType = "camera_verification_skipped",
                    AttentionSeverity = "warning",
                    AttentionLabel = "Clocked in without completing the required camera verification",
                };
            }
        }

        return overrides;
    }

    /// <summary>Resolves this employee's work area for the day via IExpectedWorkAreaResolver -
    /// "onsite"/"remote"/"either"/"field", or null on any resolution failure (unconfigured work
    /// mode, conflicting change requests). Only "onsite" and "remote" are ever acted on by the
    /// location-warning check; hybrid/field employees, like resolution failures, are left alone
    /// rather than guessed at.</summary>
    private async Task<string?> ResolveWorkAreaAsync(PagedEmployeeMonitoringRow row, CancellationToken ct)
    {
        var result = await _expectedWorkAreas!.ResolveAsync(
            row.Employee, row.LegalEntity!, row.AttendanceSummary.WorkDate, ct);
        return result.IsSuccess ? ClassifyWorkArea(result.Value!.WorkModeName) : null;
    }

    // TODO(Task 10): ExpectedWorkAreaResolver (Task 5) now returns the WorkMode's actual
    // Id/Name instead of a fixed onsite/remote/either/field classification - see the plan's
    // Global Constraints ("no category/taxonomy field is ever re-derived"). This minimal
    // compile-fix re-derives the old classification so pre-Task-5 behavior is unchanged.
    private static string? ClassifyWorkArea(string? workModeName)
        => workModeName?.Trim().ToLowerInvariant() switch
        {
            "onsite" or "on_site" => "onsite",
            "remote" => "remote",
            "hybrid" => "either",
            "field" => "field",
            _ => null
        };

    public async Task<IReadOnlyList<EmployeeListItemResponse>> ListInvitedPendingByInviterAsync(

        Guid tenantId, Guid inviterUserId, CancellationToken ct = default)
    {
        var activePrimaryAssignments = _db.PositionAssignments.AsNoTracking()
            .Where(pa => pa.TenantId == tenantId
                && pa.AssignmentKind == PositionAssignmentKind.PrimaryEmployment
                && pa.AssignmentStatus == PositionAssignmentStatus.Active);

        var joined =
            from token in _db.InvitationTokens.AsNoTracking()
            where token.TenantId == tenantId && token.CreatedById == inviterUserId
                && token.EmployeeId != null && token.UsedAt == null && token.RevokedAt == null
            join e in _db.Employees.AsNoTracking() on token.EmployeeId equals e.Id
            join dept in _db.Departments.AsNoTracking() on e.DepartmentId equals dept.Id into deptJoin
            from dept in deptJoin.DefaultIfEmpty()
            join legalEntity in _db.LegalEntities.AsNoTracking() on e.LegalEntityId equals legalEntity.Id into leJoin
            from legalEntity in leJoin.DefaultIfEmpty()
            join empType in _db.EmploymentTypes.AsNoTracking() on e.EmploymentTypeId equals empType.Id into typeJoin
            from empType in typeJoin.DefaultIfEmpty()
            join empStatus in _db.EmploymentStatuses.AsNoTracking() on e.EmploymentStatusId equals empStatus.Id into statusJoin
            from empStatus in statusJoin.DefaultIfEmpty()
            join primaryAssignment in activePrimaryAssignments on e.Id equals primaryAssignment.EmployeeId into paJoin
            from primaryAssignment in paJoin.DefaultIfEmpty()
            join position in _db.Positions.AsNoTracking() on primaryAssignment!.PositionId equals position.Id into posJoin
            from position in posJoin.DefaultIfEmpty()
            select new { e, dept, legalEntity, empType, empStatus, position, token.Status, token.ExpiresAt };

        return await joined
            .OrderBy(row => row.e.LastName).ThenBy(row => row.e.Id)
            .Select(row => new EmployeeListItemResponse(
                row.e.Id,
                row.e.EmployeeNumber,
                row.e.FirstName + " " + row.e.LastName,
                row.e.Email,
                row.dept != null ? row.dept.Id : (Guid?)null,
                row.dept != null ? row.dept.Name : null,
                row.position != null ? row.position.Id : (Guid?)null,
                row.position != null ? row.position.Name : null,
                row.legalEntity != null ? row.legalEntity.Id : (Guid?)null,
                row.legalEntity != null ? row.legalEntity.Name : null,
                row.empType != null ? row.empType.Label : row.e.EmploymentTypeId.ToString(),
                row.empStatus != null ? row.empStatus.Code : "active",
                null,
                null,
                row.Status,
                row.ExpiresAt,
                null,
                null))
            .ToListAsync(ct);
    }

    /// <summary>
    /// Same coverage predicate as GetVisibleByIdAsync below (own record, holder of a covered
    /// position through an active primary assignment, covered department, company-wide legal
    /// entity, expanded covered employees), projected to ids only.
    /// </summary>
    public async Task<IReadOnlyList<Guid>> ListVisibleIdsAsync(
        Guid tenantId, EmployeeVisibilityScope scope, CancellationToken ct = default)
    {
        var employees = _db.Employees.AsNoTracking().Where(e => e.TenantId == tenantId);

        if (!scope.CanViewAllTenantEmployees)
        {
            var ownEmployeeId = scope.OwnEmployeeId;
            var coveredPositionIds = scope.CoveredPositionIds.ToList();
            var coveredDepartmentIds = scope.CoveredDepartmentIds.ToList();
            var companyWideLegalEntityIds = scope.CompanyWideLegalEntityIds.ToList();
            var coveredEmployeeIds = scope.CoveredEmployeeIds.ToList();

            var heldCoveredPositions = _db.PositionAssignments.AsNoTracking()
                .Where(pa => pa.TenantId == tenantId
                    && pa.AssignmentKind == PositionAssignmentKind.PrimaryEmployment
                    && pa.AssignmentStatus == PositionAssignmentStatus.Active
                    && coveredPositionIds.Contains(pa.PositionId));

            employees = employees.Where(e =>
                (ownEmployeeId != null && e.Id == ownEmployeeId.Value)
                || heldCoveredPositions.Any(pa => pa.EmployeeId == e.Id)
                || (e.DepartmentId != null && coveredDepartmentIds.Contains(e.DepartmentId.Value))
                || (e.LegalEntityId != null && companyWideLegalEntityIds.Contains(e.LegalEntityId.Value))
                || coveredEmployeeIds.Contains(e.Id));
        }

        return await employees.Select(e => e.Id).ToListAsync(ct);
    }

    public async Task<EmployeeListItemResponse?> GetVisibleByIdAsync(
        Guid tenantId, EmployeeVisibilityScope scope, Guid employeeId, CancellationToken ct = default)
    {
        var activePrimaryAssignments = _db.PositionAssignments.AsNoTracking()
            .Where(pa => pa.TenantId == tenantId
                && pa.AssignmentKind == PositionAssignmentKind.PrimaryEmployment
                && pa.AssignmentStatus == PositionAssignmentStatus.Active);

        var directManagerClosure = _db.EmployeeHierarchyClosures.AsNoTracking()
            .Where(c => c.TenantId == tenantId && c.Depth == 1);

        var joined =
            from e in _db.Employees.AsNoTracking()
            where e.TenantId == tenantId && e.Id == employeeId
            join dept in _db.Departments.AsNoTracking() on e.DepartmentId equals dept.Id into deptJoin
            from dept in deptJoin.DefaultIfEmpty()
            join legalEntity in _db.LegalEntities.AsNoTracking() on e.LegalEntityId equals legalEntity.Id into leJoin
            from legalEntity in leJoin.DefaultIfEmpty()
            join empType in _db.EmploymentTypes.AsNoTracking() on e.EmploymentTypeId equals empType.Id into typeJoin
            from empType in typeJoin.DefaultIfEmpty()
            join empStatus in _db.EmploymentStatuses.AsNoTracking() on e.EmploymentStatusId equals empStatus.Id into statusJoin
            from empStatus in statusJoin.DefaultIfEmpty()
            join workMode in _db.TimeAttendanceWorkModes.AsNoTracking() on e.WorkModeId equals (Guid?)workMode.Id into workModeJoin
            from workMode in workModeJoin.DefaultIfEmpty()
            join primaryAssignment in activePrimaryAssignments on e.Id equals primaryAssignment.EmployeeId into paJoin
            from primaryAssignment in paJoin.DefaultIfEmpty()
            join position in _db.Positions.AsNoTracking() on primaryAssignment!.PositionId equals position.Id into posJoin
            from position in posJoin.DefaultIfEmpty()
            join closure in directManagerClosure on e.Id equals closure.DescendantEmployeeId into closureJoin
            from closure in closureJoin.DefaultIfEmpty()
            join manager in _db.Employees.AsNoTracking() on closure!.AncestorEmployeeId equals manager.Id into managerJoin
            from manager in managerJoin.DefaultIfEmpty()
            select new { e, dept, legalEntity, empType, empStatus, workMode, position, manager };

        if (!scope.CanViewAllTenantEmployees)
        {
            var ownEmployeeId = scope.OwnEmployeeId;
            var coveredPositionIds = scope.CoveredPositionIds;
            var coveredDepartmentIds = scope.CoveredDepartmentIds;
            var companyWideLegalEntityIds = scope.CompanyWideLegalEntityIds;
            var coveredEmployeeIds = scope.CoveredEmployeeIds;

            joined = joined.Where(row =>
                (ownEmployeeId != null && row.e.Id == ownEmployeeId.Value)
                || (row.position != null && coveredPositionIds.Contains(row.position.Id))
                || (row.dept != null && coveredDepartmentIds.Contains(row.dept.Id))
                || (row.legalEntity != null && companyWideLegalEntityIds.Contains(row.legalEntity.Id))
                || coveredEmployeeIds.Contains(row.e.Id));
        }

        return await joined
            .Select(row => new EmployeeListItemResponse(
                row.e.Id,
                row.e.EmployeeNumber,
                row.e.FirstName + " " + row.e.LastName,
                row.e.Email,
                row.dept != null ? row.dept.Id : (Guid?)null,
                row.dept != null ? row.dept.Name : null,
                row.position != null ? row.position.Id : (Guid?)null,
                row.position != null ? row.position.Name : null,
                row.legalEntity != null ? row.legalEntity.Id : (Guid?)null,
                row.legalEntity != null ? row.legalEntity.Name : null,
                row.empType != null ? row.empType.Label : row.e.EmploymentTypeId.ToString(),
                row.empStatus != null ? row.empStatus.Code : "active",
                row.manager != null ? row.manager.Id : (Guid?)null,
                row.manager != null ? row.manager.FirstName + " " + row.manager.LastName : null,
                null,
                null,
                null,
                row.workMode != null ? row.workMode.Name : null))
            .FirstOrDefaultAsync(ct);
    }

    public async Task<EmployeeEntity?> GetByIdAsync(Guid tenantId, Guid employeeId, CancellationToken ct = default)
        => await _db.Employees.AsNoTracking()
            .FirstOrDefaultAsync(e => e.TenantId == tenantId && e.Id == employeeId, ct);

    public async Task<Guid?> GetLegalEntityIdAsync(Guid tenantId, Guid employeeId, CancellationToken ct = default)
        => await _db.Employees.AsNoTracking()
            .Where(e => e.TenantId == tenantId && e.Id == employeeId)
            .Select(e => (Guid?)e.LegalEntityId)
            .FirstOrDefaultAsync(ct);

    public async Task<EmployeeEntity?> GetDefaultForUserAsync(Guid tenantId, Guid userId, CancellationToken ct = default)
    {
        var employees = await _db.Employees.AsNoTracking()
            .Where(e => e.TenantId == tenantId && e.UserId == userId)
            .ToListAsync(ct);

        if (employees.Count <= 1)
            return employees.FirstOrDefault();

        var employeeIds = employees.Select(e => e.Id).ToList();
        var latestEmployeeId = await _db.PositionAssignments.AsNoTracking()
            .Where(pa => pa.TenantId == tenantId
                && employeeIds.Contains(pa.EmployeeId)
                && pa.AssignmentKind == PositionAssignmentKind.PrimaryEmployment
                && pa.AssignmentStatus == PositionAssignmentStatus.Active)
            .OrderByDescending(pa => pa.EffectiveFrom)
            .Select(pa => pa.EmployeeId)
            .FirstOrDefaultAsync(ct);

        if (latestEmployeeId != Guid.Empty)
            return employees.FirstOrDefault(e => e.Id == latestEmployeeId);

        return employees[0];
    }

    public async Task<IReadOnlyDictionary<Guid, EmployeeEntity>> ListDefaultForUsersAsync(
        Guid tenantId, IReadOnlyCollection<Guid> userIds, CancellationToken ct = default)
    {
        if (userIds.Count == 0)
            return new Dictionary<Guid, EmployeeEntity>();

        var ids = userIds.Distinct().ToList();
        var employees = await _db.Employees.AsNoTracking()
            .Where(e => e.TenantId == tenantId && ids.Contains(e.UserId))
            .ToListAsync(ct);
        var byUser = employees.GroupBy(e => e.UserId).ToDictionary(g => g.Key, g => g.ToList());

        // Same rule as GetDefaultForUserAsync: a user with several Employee rows defaults to the one with the
        // most recent active primary-employment assignment, else the first row.
        var multiRowEmployeeIds = byUser.Values.Where(rows => rows.Count > 1).SelectMany(rows => rows).Select(e => e.Id).ToList();
        var latestFromByEmployee = new Dictionary<Guid, DateOnly>();
        if (multiRowEmployeeIds.Count > 0)
        {
            latestFromByEmployee = (await _db.PositionAssignments.AsNoTracking()
                    .Where(pa => pa.TenantId == tenantId
                        && multiRowEmployeeIds.Contains(pa.EmployeeId)
                        && pa.AssignmentKind == PositionAssignmentKind.PrimaryEmployment
                        && pa.AssignmentStatus == PositionAssignmentStatus.Active)
                    .Select(pa => new { pa.EmployeeId, pa.EffectiveFrom })
                    .ToListAsync(ct))
                .GroupBy(pa => pa.EmployeeId)
                .ToDictionary(g => g.Key, g => g.Max(pa => pa.EffectiveFrom));
        }

        return byUser.ToDictionary(pair => pair.Key, pair =>
        {
            var rows = pair.Value;
            if (rows.Count == 1)
                return rows[0];
            var latest = rows.Where(e => latestFromByEmployee.ContainsKey(e.Id))
                .OrderByDescending(e => latestFromByEmployee[e.Id])
                .FirstOrDefault();
            return latest ?? rows[0];
        });
    }

    public async Task<EmployeeEntity?> GetByUserAndLegalEntityAsync(
        Guid tenantId, Guid userId, Guid legalEntityId, CancellationToken ct = default)
        => await (
            from employee in _db.Employees.AsNoTracking()
            join status in _db.EmploymentStatuses.AsNoTracking()
                on employee.EmploymentStatusId equals status.Id
            where employee.TenantId == tenantId
                && employee.UserId == userId
                && employee.LegalEntityId == legalEntityId
                && status.Code == "active"
            select employee)
            .FirstOrDefaultAsync(ct);

    public async Task<EmployeeEntity?> GetTrackedByIdAsync(Guid tenantId, Guid employeeId, CancellationToken ct = default)
        => await _db.Employees.FirstOrDefaultAsync(e => e.TenantId == tenantId && e.Id == employeeId, ct);

    public async Task<ulong?> GetVersionTokenAsync(Guid tenantId, Guid employeeId, CancellationToken ct = default)
        => await _db.Employees.AsNoTracking()
            .Where(e => e.TenantId == tenantId && e.Id == employeeId)
            .Select(e => EF.Property<ulong?>(e, "xmin"))
            .FirstOrDefaultAsync(ct);

    public void SetExpectedVersion(EmployeeEntity employee, string expectedVersion)
    {
        if (!RowVersionToken.TryParse(expectedVersion, out var expectedXmin))
        {
            return;
        }

        _db.Entry(employee).Property("xmin").OriginalValue = expectedXmin;
    }

    public async Task<bool> EmailExistsAsync(Guid tenantId, string email, Guid? excludeId, CancellationToken ct = default)
    {
        var normalized = email.Trim().ToLower();
        var query = _db.Employees.AsNoTracking()
            .Where(e => e.TenantId == tenantId && e.Email.ToLower() == normalized);

        if (excludeId is not null)
        {
            query = query.Where(e => e.Id != excludeId.Value);
        }

        return await query.AnyAsync(ct);
    }

    public async Task<bool> EmployeeExistsInLegalEntityAsync(
        Guid tenantId, Guid legalEntityId, string email, Guid? excludeId, CancellationToken ct = default)
    {
        var normalized = email.Trim().ToLower();
        var query = _db.Employees.AsNoTracking()
            .Where(e => e.TenantId == tenantId
                && e.LegalEntityId == legalEntityId
                && e.Email.ToLower() == normalized);

        if (excludeId is not null)
        {
            query = query.Where(e => e.Id != excludeId.Value);
        }

        return await query.AnyAsync(ct);
    }

    public async Task<Guid?> FindIdByEmailInLegalEntityAsync(
        Guid tenantId, Guid legalEntityId, string email, CancellationToken ct = default)
    {
        var normalized = email.Trim().ToLower();
        return await _db.Employees.AsNoTracking()
            .Where(e => e.TenantId == tenantId
                && e.LegalEntityId == legalEntityId
                && e.EmploymentStatusId == EmploymentStatusIds.Active
                && e.Email.ToLower() == normalized)
            .Select(e => (Guid?)e.Id)
            .FirstOrDefaultAsync(ct);
    }

    public async Task<bool> EmployeeNumberExistsAsync(Guid tenantId, string employeeNumber, Guid? excludeId, CancellationToken ct = default)
    {
        // Ignore soft-delete filter: the unique index is tenant+employee_number with no
        // IsDeleted filter, so archived rows still occupy the number.
        var query = _db.Employees.IgnoreQueryFilters().AsNoTracking()
            .Where(e => e.TenantId == tenantId && e.EmployeeNumber == employeeNumber);

        if (excludeId is not null)
        {
            query = query.Where(e => e.Id != excludeId.Value);
        }

        return await query.AnyAsync(ct);
    }

    public async Task<int> GetNextEmployeeNumberSequenceAsync(Guid tenantId, string prefix, CancellationToken ct = default)
    {
        var expectedPrefix = prefix + "-";
        var numbers = await _db.Employees.IgnoreQueryFilters().AsNoTracking()
            .Where(e => e.TenantId == tenantId && e.EmployeeNumber.StartsWith(expectedPrefix))
            .Select(e => e.EmployeeNumber)
            .ToListAsync(ct);

        var maxSequence = 0;
        foreach (var number in numbers)
        {
            var suffix = number.AsSpan(expectedPrefix.Length);
            if (suffix.Length > 0 && int.TryParse(suffix, out var sequence) && sequence > maxSequence)
                maxSequence = sequence;
        }

        return maxSequence + 1;
    }

    public async Task<int> CountActiveAsync(Guid tenantId, CancellationToken ct = default)
        => await _db.Employees.AsNoTracking().CountAsync(e => e.TenantId == tenantId, ct);

    public async Task<IReadOnlyList<Guid>> ListActiveEmployeeIdsAsync(
        Guid tenantId, Guid legalEntityId, IReadOnlyCollection<Guid>? departmentIds, CancellationToken ct = default)
    {
        if (departmentIds is not null && departmentIds.Count == 0)
            return Array.Empty<Guid>();

        var query =
            from e in _db.Employees.AsNoTracking()
            join status in _db.EmploymentStatuses.AsNoTracking() on e.EmploymentStatusId equals status.Id
            where e.TenantId == tenantId && e.LegalEntityId == legalEntityId && status.Code == "active"
            select e;

        if (departmentIds is not null)
        {
            query = query.Where(e => e.DepartmentId != null && departmentIds.Contains(e.DepartmentId.Value));
        }

        return await query.Select(e => e.Id).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<Guid>> ListActiveEmployeeIdsByIdsAsync(
        Guid tenantId, Guid legalEntityId, IReadOnlyCollection<Guid> employeeIds, CancellationToken ct = default)
    {
        if (employeeIds.Count == 0)
            return Array.Empty<Guid>();

        return await (
            from e in _db.Employees.AsNoTracking()
            join status in _db.EmploymentStatuses.AsNoTracking() on e.EmploymentStatusId equals status.Id
            where e.TenantId == tenantId
                && e.LegalEntityId == legalEntityId
                && status.Code == "active"
                && employeeIds.Contains(e.Id)
            select e.Id)
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyDictionary<Guid, string>> ListPositionNamesAsync(
        Guid tenantId, IReadOnlyCollection<Guid> employeeIds, CancellationToken ct = default)
    {
        if (employeeIds.Count == 0)
            return new Dictionary<Guid, string>();
        var rows = await (
            from pa in _db.PositionAssignments.AsNoTracking()
            join position in _db.Positions.AsNoTracking() on pa.PositionId equals position.Id
            where pa.TenantId == tenantId
                && employeeIds.Contains(pa.EmployeeId)
                && pa.AssignmentKind == PositionAssignmentKind.PrimaryEmployment
                && pa.AssignmentStatus == PositionAssignmentStatus.Active
            select new { pa.EmployeeId, position.Name })
            .ToListAsync(ct);
        return rows.GroupBy(r => r.EmployeeId).ToDictionary(g => g.Key, g => g.First().Name);
    }

    public async Task<IReadOnlyDictionary<Guid, EmployeeEntity>> ListByIdsAsync(
        Guid tenantId, IReadOnlyCollection<Guid> employeeIds, CancellationToken ct = default)
    {
        if (employeeIds.Count == 0)
            return new Dictionary<Guid, EmployeeEntity>();

        var rows = await _db.Employees.AsNoTracking()
            .Where(e => e.TenantId == tenantId && employeeIds.Contains(e.Id))
            .ToListAsync(ct);
        return rows.ToDictionary(e => e.Id);
    }

    public async Task AddAsync(EmployeeEntity employee, CancellationToken ct = default)
        => await _db.Employees.AddAsync(employee, ct);

    public Task<int> SaveChangesAsync(CancellationToken ct = default) => _db.SaveChangesAsync(ct);
}

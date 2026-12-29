using MediatR;
using ONEVO.Application.Common.Authorization;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Leave.Balance.DTOs.Responses;
using ONEVO.Application.Features.Leave.Entitlement.Helpers;
using ONEVO.Application.Features.Leave.Request.Helpers;
using ONEVO.Application.Features.OrgStructure.RepositoryInterfaces;
using ONEVO.Application.Features.TimeAttendance.Schedules;
using ONEVO.Application.Features.TimeAttendance.Services;

namespace ONEVO.Application.Features.Leave.Balance.Queries.GetMyLeaveWorkWindow;

public sealed class GetMyLeaveWorkWindowQueryHandler
    : IRequestHandler<GetMyLeaveWorkWindowQuery, Result<LeaveWorkWindowResponse>>
{
    private readonly ICurrentUser _currentUser;
    private readonly IEmployeeRepository _employees;
    private readonly ILegalEntityRepository _legalEntities;
    private readonly IEmployeeWorkScheduleProvider _workSchedules;
    private readonly IDateTimeProvider _clock;

    public GetMyLeaveWorkWindowQueryHandler(
        ICurrentUser currentUser,
        IEmployeeRepository employees,
        ILegalEntityRepository legalEntities,
        IEmployeeWorkScheduleProvider workSchedules,
        IDateTimeProvider clock)
    {
        _currentUser = currentUser;
        _employees = employees;
        _legalEntities = legalEntities;
        _workSchedules = workSchedules;
        _clock = clock;
    }

    public async Task<Result<LeaveWorkWindowResponse>> Handle(
        GetMyLeaveWorkWindowQuery request, CancellationToken ct)
    {
        if (!_currentUser.IsAuthenticated)
            return Result<LeaveWorkWindowResponse>.Forbidden("Authentication required.");
        if (_currentUser.TenantId == Guid.Empty)
            return Result<LeaveWorkWindowResponse>.Forbidden("Tenant context missing.");

        var self = await _employees.GetByUserIdAsync(_currentUser.TenantId, _currentUser.UserId, ct);
        var employee = self;
        if (request.EmployeeId is Guid employeeId && employeeId != self?.Id)
        {
            if (!_currentUser.HasPermission(PermissionCatalog.Leave.Manage))
                return Result<LeaveWorkWindowResponse>.Forbidden("Only time off managers can see another employee's hours.");
            employee = await _employees.GetByIdAsync(_currentUser.TenantId, employeeId, ct);
            if (employee is null)
                return Result<LeaveWorkWindowResponse>.NotFound(LeaveRequestMessages.EmployeeNotFound);
        }
        if (employee is null)
            return Result<LeaveWorkWindowResponse>.NotFound(LeaveEntitlementMessages.NoEmployeeRecord);

        if (employee.LegalEntityId is not Guid legalEntityId)
            return Result<LeaveWorkWindowResponse>.Success(new LeaveWorkWindowResponse(null, null, null, null));

        var legalEntity = await _legalEntities.GetByIdForTenantAsync(_currentUser.TenantId, legalEntityId, ct);
        if (legalEntity is null)
            return Result<LeaveWorkWindowResponse>.Success(new LeaveWorkWindowResponse(null, null, null, null));

        // The employee's own schedule in force on the date (default today, legal entity local date), else the legal
        // entity's hours, so a full or half day of leave after a scheduled change uses that day's hours.
        var date = request.Date ?? AttendanceScheduleResolver.LocalClock(legalEntity, _clock.UtcNow).WorkDate;
        var workSchedules = await _workSchedules.LoadAsync(_currentUser.TenantId, [employee.Id], date, ct);
        var schedule = workSchedules.For(employee.Id, legalEntity, date);

        return Result<LeaveWorkWindowResponse>.Success(new LeaveWorkWindowResponse(
            schedule.Start,
            schedule.End,
            schedule.BreakMinutes,
            legalEntity.Timezone));
    }
}

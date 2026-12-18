using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Leave.Blackout.DTOs.Responses;
using ONEVO.Application.Features.Leave.Blackout.Helpers;
using ONEVO.Application.Features.Leave.Blackout.Mappers;
using ONEVO.Application.Features.Leave.Blackout.RepositoryInterfaces;
using ONEVO.Application.Features.Leave.Blackout.Validation;

namespace ONEVO.Application.Features.Leave.Blackout.Queries.GetLeaveBlackoutCalendar;

/// <summary>Active blackouts between two dates that apply to the signed-in employee (legal entity and department),
/// for marking days on the leave request date picker. A signed-in user with no employee record gets none.</summary>
public record GetLeaveBlackoutCalendarQuery(DateOnly From, DateOnly To, Guid? LeaveTypeId = null)
    : IRequest<Result<IReadOnlyList<LeaveBlackoutCalendarItemResponse>>>;

public sealed class GetLeaveBlackoutCalendarQueryHandler
    : IRequestHandler<GetLeaveBlackoutCalendarQuery, Result<IReadOnlyList<LeaveBlackoutCalendarItemResponse>>>
{
    private readonly ILeaveBlackoutRepository _blackouts;
    private readonly IEmployeeRepository _employees;
    private readonly ICurrentUser _currentUser;

    public GetLeaveBlackoutCalendarQueryHandler(ILeaveBlackoutRepository blackouts, IEmployeeRepository employees, ICurrentUser currentUser)
    {
        _blackouts = blackouts;
        _employees = employees;
        _currentUser = currentUser;
    }

    public async Task<Result<IReadOnlyList<LeaveBlackoutCalendarItemResponse>>> Handle(GetLeaveBlackoutCalendarQuery request, CancellationToken ct)
    {
        if (!_currentUser.IsAuthenticated)
            return Result<IReadOnlyList<LeaveBlackoutCalendarItemResponse>>.Forbidden("Authentication required.");
        if (request.To < request.From)
            return Result<IReadOnlyList<LeaveBlackoutCalendarItemResponse>>.Failure("'to' must be on or after 'from'.");
        if (request.To.DayNumber - request.From.DayNumber >= LeaveBlackoutLimits.MaxRangeDays)
            return Result<IReadOnlyList<LeaveBlackoutCalendarItemResponse>>.Failure($"The range can be at most {LeaveBlackoutLimits.MaxRangeDays} days.");

        var employee = await _employees.GetByUserIdAsync(_currentUser.TenantId, _currentUser.UserId, ct);
        if (employee is null)
            return Result<IReadOnlyList<LeaveBlackoutCalendarItemResponse>>.Success([]);

        var overlapping = await _blackouts.ListActiveOverlappingAsync(_currentUser.TenantId, request.From, request.To, ct);
        var items = LeaveBlackoutRules
            .Matching(overlapping, employee.LegalEntityId, employee.DepartmentId, request.LeaveTypeId, request.From, request.To)
            .Select(LeaveBlackoutMapper.ToCalendarItem)
            .ToList();
        return Result<IReadOnlyList<LeaveBlackoutCalendarItemResponse>>.Success(items);
    }
}

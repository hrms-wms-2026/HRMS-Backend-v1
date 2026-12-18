using ONEVO.Application.Features.Leave.Blackout.DTOs.Responses;
using ONEVO.Application.Features.Leave.Blackout.RepositoryInterfaces;
using ONEVO.Domain.Features.Leave.Blackout.Entities;

namespace ONEVO.Application.Features.Leave.Blackout.Mappers;

public static class LeaveBlackoutMapper
{
    public static LeaveBlackoutResponse ToResponse(LeaveBlackoutPeriod b) => new(
        b.Id, b.Name, b.StartDate, b.EndDate, b.Reason,
        b.LegalEntityIds, b.DepartmentIds, b.LeaveTypeIds,
        b.IsActive, b.CreatedAt, b.UpdatedAt);

    public static LeaveBlackoutCalendarItemResponse ToCalendarItem(LeaveBlackoutPeriod b) => new(
        b.Id, b.Name, b.StartDate, b.EndDate, b.Reason, b.LeaveTypeIds);

    public static LeaveBlackoutImpactRequestResponse ToImpactRequest(LeaveBlackoutImpactRow r) => new(
        r.RequestId, r.EmployeeId, r.EmployeeName, r.LeaveTypeId, r.LeaveTypeName, r.StartAt, r.EndAt, r.Status);
}

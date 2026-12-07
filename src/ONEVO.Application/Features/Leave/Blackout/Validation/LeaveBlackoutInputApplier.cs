using ONEVO.Domain.Features.Leave.Blackout.Entities;

namespace ONEVO.Application.Features.Leave.Blackout.Validation;

/// <summary>Copies validated create/update input onto the entity (trimmed text, null lists become "all").</summary>
public static class LeaveBlackoutInputApplier
{
    public static void Apply(LeaveBlackoutPeriod entity, ILeaveBlackoutInput input)
    {
        entity.Name = input.Name.Trim();
        entity.StartDate = input.StartDate;
        entity.EndDate = input.EndDate;
        entity.Reason = string.IsNullOrWhiteSpace(input.Reason) ? null : input.Reason.Trim();
        entity.LegalEntityIds = input.LegalEntityIds?.ToArray() ?? [];
        entity.DepartmentIds = input.DepartmentIds?.ToArray() ?? [];
        entity.LeaveTypeIds = input.LeaveTypeIds?.ToArray() ?? [];
    }
}

using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.OrgStructure.RepositoryInterfaces;
using ONEVO.Application.Features.WorkManagement.Monitoring.DTOs;
using ONEVO.Application.Features.WorkManagement.Monitoring.Services;
using ONEVO.Domain.Lookups;

namespace ONEVO.Application.Features.WorkManagement.Monitoring.Queries.CheckProjectCapacity;

public sealed class CheckProjectCapacityQueryHandler(
    ICurrentUser currentUser,
    IEmployeeRepository employees,
    ILegalEntityRepository legalEntities)
    : IRequestHandler<CheckProjectCapacityQuery, Result<ProjectCapacityCheckResponse>>
{
    /// <summary>More people than any project form sends; keeps the request bounded.</summary>
    public const int MaxMembers = 500;

    public async Task<Result<ProjectCapacityCheckResponse>> Handle(CheckProjectCapacityQuery query, CancellationToken ct)
    {
        if (!currentUser.IsAuthenticated || currentUser.TenantId == Guid.Empty)
            return Result<ProjectCapacityCheckResponse>.Forbidden("Authentication required.");
        if (query.EndDate < query.StartDate)
            return Result<ProjectCapacityCheckResponse>.UnprocessableEntity("Target date must not be earlier than start date.");
        if (query.MemberEmployeeIds is { Count: > MaxMembers })
            return Result<ProjectCapacityCheckResponse>.UnprocessableEntity($"At most {MaxMembers} members can be checked.");

        var tenantId = currentUser.TenantId;
        var caller = await employees.GetByUserIdAsync(tenantId, currentUser.UserId, ct);
        if (caller is null || caller.EmploymentStatusId != EmploymentStatusIds.Active)
            return Result<ProjectCapacityCheckResponse>.Forbidden("No employee record for the current user.");

        // Same Legal Entity CreateProject assigns, so the number matches the calendar the monitor will use later.
        var legalEntity = await legalEntities.GetPrimaryByTenantIdAsync(tenantId, ct);
        var calendar = WorkCapacityCalculator.FromLegalEntity(legalEntity);

        var people = new HashSet<Guid>(query.MemberEmployeeIds ?? []) { caller.Id };
        people.Remove(Guid.Empty);
        var workingDays = calendar.WorkingDaysBetween(query.StartDate, query.EndDate);
        var capacity = calendar.Capacity(people.Count, query.StartDate, query.EndDate);

        return Result<ProjectCapacityCheckResponse>.Success(new ProjectCapacityCheckResponse(
            calendar.DailyHours, workingDays, people.Count, Math.Floor(capacity)));
    }
}

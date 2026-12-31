using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Features.WorkManagement.Monitoring.DTOs;

namespace ONEVO.Application.Features.WorkManagement.Monitoring.Queries.CheckProjectCapacity;

/// <summary>Capacity for the Create Project form, before the project exists: the most hours the picked members plus
/// the caller (who becomes the project's lead and first member) can produce between the dates, on the working
/// calendar of the tenant's primary Legal Entity - the one a new project is owned by.</summary>
public sealed record CheckProjectCapacityQuery(
    DateOnly StartDate, DateOnly EndDate, IReadOnlyList<Guid>? MemberEmployeeIds) : IRequest<Result<ProjectCapacityCheckResponse>>;

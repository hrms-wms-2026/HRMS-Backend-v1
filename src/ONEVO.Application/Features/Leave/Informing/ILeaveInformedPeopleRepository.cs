using ONEVO.Domain.Features.Leave.Request.Entities;

namespace ONEVO.Application.Features.Leave.Informing;

public interface ILeaveInformedPeopleRepository
{
    /// <summary>Who was told about this request, first told first.</summary>
    Task<IReadOnlyList<LeaveRequestInformedPerson>> ListAsync(Guid tenantId, Guid requestId, CancellationToken ct = default);

    Task AddAsync(IReadOnlyCollection<LeaveRequestInformedPerson> people, CancellationToken ct = default);

    Task SaveChangesAsync(CancellationToken ct = default);
}

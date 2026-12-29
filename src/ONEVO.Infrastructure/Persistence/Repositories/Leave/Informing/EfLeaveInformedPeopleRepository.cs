using Microsoft.EntityFrameworkCore;
using ONEVO.Application.Common.Exceptions;
using ONEVO.Application.Features.Leave.Informing;
using ONEVO.Domain.Features.Leave.Request.Entities;
using ONEVO.Infrastructure.Persistence.SqlServer;

namespace ONEVO.Infrastructure.Persistence.Repositories.Leave.Informing;

public sealed class EfLeaveInformedPeopleRepository(ApplicationDbContext db) : ILeaveInformedPeopleRepository
{
    public async Task<IReadOnlyList<LeaveRequestInformedPerson>> ListAsync(Guid tenantId, Guid requestId, CancellationToken ct = default)
        => await db.LeaveRequestInformedPeople.AsNoTracking()
            .Where(p => p.TenantId == tenantId && p.LeaveRequestId == requestId)
            .OrderBy(p => p.InformedAt).ThenBy(p => p.Id)
            .ToListAsync(ct);

    public async Task AddAsync(IReadOnlyCollection<LeaveRequestInformedPerson> people, CancellationToken ct = default)
        => await db.LeaveRequestInformedPeople.AddRangeAsync(people, ct);

    public async Task SaveChangesAsync(CancellationToken ct = default)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (SqlServerErrors.IsUniqueViolation(ex))
        {
            throw new UniqueConstraintConflictException(ex);
        }
    }
}

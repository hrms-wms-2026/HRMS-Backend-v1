using Microsoft.EntityFrameworkCore;
using ONEVO.Application.Features.Auth.Permission.RepositoryInterfaces;
using ONEVO.Domain.Features.Auth.Entities;
using ONEVO.Domain.Features.CoreHr.Entities;

namespace ONEVO.Infrastructure.Persistence.Repositories.Auth.Login;

public sealed class EfPositionRoleSyncRepository : IPositionRoleSyncRepository
{
    private readonly ApplicationDbContext _db;

    public EfPositionRoleSyncRepository(ApplicationDbContext db)
    {
        _db = db;
    }

    public async Task<IReadOnlyList<PositionRoleGrant>> ListGrantsForUsersAsync(
        Guid tenantId, IReadOnlyCollection<Guid> userIds, CancellationToken ct = default)
    {
        if (userIds.Count == 0)
            return [];

        var ids = userIds.ToList();
        var grants = await (
                from e in _db.Employees.AsNoTracking()
                where e.TenantId == tenantId && ids.Contains(e.UserId)
                join pa in _db.PositionAssignments.AsNoTracking() on e.Id equals pa.EmployeeId
                where pa.TenantId == tenantId
                    && pa.AssignmentKind == PositionAssignmentKind.PrimaryEmployment
                    && pa.AssignmentStatus == PositionAssignmentStatus.Active
                join t in _db.PositionAccessTemplates.AsNoTracking() on pa.PositionId equals t.PositionId
                where t.TenantId == tenantId && t.IsActive
                join r in _db.Roles.AsNoTracking() on t.RoleId equals r.Id
                where !r.IsDeleted
                select new { e.UserId, t.RoleId, pa.PositionId, TemplateId = t.Id })
            .ToListAsync(ct);

        return grants
            .Select(g => new PositionRoleGrant(g.UserId, g.RoleId, g.PositionId, g.TemplateId))
            .Distinct()
            .ToList();
    }

    public async Task<IReadOnlyList<(Guid UserId, Guid PositionId)>> ListPlannedPositionsForUsersAsync(
        Guid tenantId, IReadOnlyCollection<Guid> userIds, CancellationToken ct = default)
    {
        if (userIds.Count == 0)
            return [];

        var ids = userIds.ToList();
        var planned = await (
                from e in _db.Employees.AsNoTracking()
                where e.TenantId == tenantId && ids.Contains(e.UserId)
                join pa in _db.PositionAssignments.AsNoTracking() on e.Id equals pa.EmployeeId
                where pa.TenantId == tenantId
                    && pa.AssignmentKind == PositionAssignmentKind.PrimaryEmployment
                    && pa.AssignmentStatus == PositionAssignmentStatus.Planned
                select new { e.UserId, pa.PositionId })
            .Distinct()
            .ToListAsync(ct);

        return planned.Select(p => (p.UserId, p.PositionId)).ToList();
    }

    public async Task<IReadOnlyList<UserRole>> ListUserRolesTrackedAsync(
        Guid tenantId, IReadOnlyCollection<Guid> userIds, CancellationToken ct = default)
    {
        if (userIds.Count == 0)
            return [];

        var ids = userIds.ToList();
        return await _db.UserRoles
            .Where(ur => ur.TenantId == tenantId && ids.Contains(ur.UserId))
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<Guid>> ListHolderUserIdsAsync(
        Guid tenantId, Guid positionId, CancellationToken ct = default)
    {
        return await (
                from pa in _db.PositionAssignments.AsNoTracking()
                where pa.TenantId == tenantId
                    && pa.PositionId == positionId
                    && pa.AssignmentKind == PositionAssignmentKind.PrimaryEmployment
                    && pa.AssignmentStatus == PositionAssignmentStatus.Active
                join e in _db.Employees.AsNoTracking() on pa.EmployeeId equals e.Id
                where e.TenantId == tenantId && e.UserId != Guid.Empty
                select e.UserId)
            .Distinct()
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<PositionRoleSyncCandidate>> ListBackfillCandidatesAsync(CancellationToken ct = default)
    {
        var holders = await (
                from pa in _db.PositionAssignments.AsNoTracking()
                where pa.AssignmentKind == PositionAssignmentKind.PrimaryEmployment
                    && pa.AssignmentStatus == PositionAssignmentStatus.Active
                join t in _db.PositionAccessTemplates.AsNoTracking() on pa.PositionId equals t.PositionId
                where t.TenantId == pa.TenantId && t.IsActive
                join e in _db.Employees.AsNoTracking() on pa.EmployeeId equals e.Id
                where e.TenantId == pa.TenantId && e.UserId != Guid.Empty
                select new { e.TenantId, e.UserId })
            .Distinct()
            .ToListAsync(ct);

        var sourced = await _db.UserRoles.AsNoTracking()
            .Where(ur => ur.SourcePositionId != null)
            .Select(ur => new { ur.TenantId, ur.UserId })
            .Distinct()
            .ToListAsync(ct);

        return holders
            .Concat(sourced)
            .Distinct()
            .Select(c => new PositionRoleSyncCandidate(c.TenantId, c.UserId))
            .ToList();
    }

    public async Task<(IReadOnlyDictionary<Guid, string> RoleNames, IReadOnlyDictionary<Guid, string> UserEmails)> DescribeAsync(
        IReadOnlyCollection<Guid> roleIds, IReadOnlyCollection<Guid> userIds, CancellationToken ct = default)
    {
        var roleIdList = roleIds.ToList();
        var userIdList = userIds.ToList();

        var roleNames = roleIdList.Count == 0
            ? new Dictionary<Guid, string>()
            : await _db.Roles.AsNoTracking()
                .Where(r => roleIdList.Contains(r.Id))
                .ToDictionaryAsync(r => r.Id, r => r.Name, ct);

        var userEmails = userIdList.Count == 0
            ? new Dictionary<Guid, string>()
            : await _db.Users.AsNoTracking()
                .Where(u => userIdList.Contains(u.Id))
                .ToDictionaryAsync(u => u.Id, u => u.Email, ct);

        return (roleNames, userEmails);
    }

    public Task AddAsync(UserRole userRole, CancellationToken ct = default) =>
        _db.UserRoles.AddAsync(userRole, ct).AsTask();

    public void Remove(UserRole userRole) => _db.UserRoles.Remove(userRole);
}

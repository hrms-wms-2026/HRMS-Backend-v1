using Microsoft.EntityFrameworkCore;
using ONEVO.Infrastructure.Persistence.SqlServer;
using ONEVO.Application.Common.Constants;
using ONEVO.Application.Common.Exceptions;
using ONEVO.Application.Features.Storage.File.Helpers;
using ONEVO.Application.Features.CoreHr.EmployeeHierarchyClosure.RepositoryInterfaces;
using ONEVO.Application.Features.CoreHr.PositionAssignment.Models;
using ONEVO.Application.Features.CoreHr.PositionAssignment.RepositoryInterfaces;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Domain.Lookups;
using ONEVO.Domain.Common;

namespace ONEVO.Infrastructure.Persistence.Repositories.CoreHr;

public class EfPositionAssignmentRepository : IPositionAssignmentRepository
{
    private readonly ApplicationDbContext _db;
    private readonly IEmployeeHierarchyClosureRepository _closureRepository;

    public EfPositionAssignmentRepository(
        ApplicationDbContext db,
        IEmployeeHierarchyClosureRepository closureRepository)
    {
        _db = db;
        _closureRepository = closureRepository;
    }

    public async Task<ONEVO.Domain.Features.CoreHr.Entities.PositionAssignment?> GetActivePrimaryAsync(
        Guid tenantId, Guid employeeId, CancellationToken ct = default)
    {
        return await _db.PositionAssignments
            .AsNoTracking()
            .FirstOrDefaultAsync(pa =>
                pa.TenantId == tenantId
                && pa.EmployeeId == employeeId
                && pa.AssignmentKind == PositionAssignmentKind.PrimaryEmployment
                && pa.AssignmentStatus == PositionAssignmentStatus.Active, ct);
    }

    public async Task<int> CountActiveAsync(Guid tenantId, Guid positionId, CancellationToken ct = default)
    {
        return await _db.PositionAssignments
            .AsNoTracking()
            .CountAsync(pa =>
                pa.TenantId == tenantId
                && pa.PositionId == positionId
                && pa.AssignmentKind == PositionAssignmentKind.PrimaryEmployment
                && pa.AssignmentStatus == PositionAssignmentStatus.Active, ct);
    }

    // Single round trip: fetch every active-primary assignment row (joined to its employee) for
    // the given positions, then group and cap to previewLimit per position in memory - avoids
    // both N+1 (one call, not one per position) and a per-group SQL TOP/window translation that
    // isn't reliably portable across EF providers.
    public async Task<IReadOnlyDictionary<Guid, PositionOccupancyPreview>> GetOccupancyPreviewsAsync(
        Guid tenantId, IReadOnlyCollection<Guid> positionIds, int previewLimit, CancellationToken ct = default)
    {
        if (positionIds.Count == 0)
            return new Dictionary<Guid, PositionOccupancyPreview>();

        var avatarAssets = EmployeeAvatarAssets(tenantId);
        var rows = await (
            from pa in _db.PositionAssignments.AsNoTracking()
            join e in _db.Employees.AsNoTracking() on pa.EmployeeId equals e.Id
            join asset in avatarAssets on e.Id equals asset.OwnerId into assetJoin
            from asset in assetJoin.DefaultIfEmpty()
            where pa.TenantId == tenantId
                && e.TenantId == tenantId
                && positionIds.Contains(pa.PositionId)
                && pa.AssignmentKind == PositionAssignmentKind.PrimaryEmployment
                && (pa.AssignmentStatus == PositionAssignmentStatus.Active
                    || pa.AssignmentStatus == PositionAssignmentStatus.Planned)
            orderby pa.PositionId, pa.EffectiveFrom, pa.Id
            select new
            {
                pa.PositionId,
                IsPlanned = pa.AssignmentStatus == PositionAssignmentStatus.Planned,
                EmployeeId = e.Id,
                e.FirstName,
                e.LastName,
                AvatarFileId = asset == null ? (Guid?)null : asset.FileRecordId
            }).ToListAsync(ct);

        return rows
            .GroupBy(row => row.PositionId)
            .ToDictionary(
                group => group.Key,
                group => new PositionOccupancyPreview(
                    group.Count(row => !row.IsPlanned),
                    group.Where(row => !row.IsPlanned).Take(previewLimit)
                        .Select(row => new PositionOccupantPreviewItem(row.EmployeeId, row.FirstName, row.LastName, row.AvatarFileId))
                        .ToList(),
                    group.Count(row => row.IsPlanned)));
    }

    public async Task<IReadOnlyList<PositionActiveHolder>> GetActiveHoldersAsync(
        Guid tenantId, Guid positionId, CancellationToken ct = default)
    {
        var avatarAssets = EmployeeAvatarAssets(tenantId);
        return await (
            from pa in _db.PositionAssignments.AsNoTracking()
            join e in _db.Employees.AsNoTracking() on pa.EmployeeId equals e.Id
            join asset in avatarAssets on e.Id equals asset.OwnerId into assetJoin
            from asset in assetJoin.DefaultIfEmpty()
            join dept in _db.Departments.AsNoTracking() on e.DepartmentId equals dept.Id into deptJoin
            from dept in deptJoin.DefaultIfEmpty()
            where pa.TenantId == tenantId
                && pa.PositionId == positionId
                && pa.AssignmentKind == PositionAssignmentKind.PrimaryEmployment
                && pa.AssignmentStatus == PositionAssignmentStatus.Active
            // Deterministic order: the Add Employee wizard pre-selects the first holder as the
            // default reporting manager, so the same list must come back in the same order.
            orderby e.FirstName, e.LastName, e.Id
            select new PositionActiveHolder(
                e.Id, e.FirstName, e.LastName, e.Email,
                asset == null ? null : asset.FileRecordId,
                dept == null ? null : dept.Name))
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyDictionary<Guid, ONEVO.Domain.Features.CoreHr.Entities.PositionAssignment>> GetActivePrimaryByEmployeeIdsAsync(
        Guid tenantId, IReadOnlyCollection<Guid> employeeIds, CancellationToken ct = default)
    {
        if (employeeIds.Count == 0)
            return new Dictionary<Guid, ONEVO.Domain.Features.CoreHr.Entities.PositionAssignment>();

        var rows = await _db.PositionAssignments.AsNoTracking()
            .Where(pa => pa.TenantId == tenantId
                && employeeIds.Contains(pa.EmployeeId)
                && pa.AssignmentKind == PositionAssignmentKind.PrimaryEmployment
                && pa.AssignmentStatus == PositionAssignmentStatus.Active)
            .ToListAsync(ct);
        return rows.ToDictionary(pa => pa.EmployeeId);
    }

    public async Task<IReadOnlyDictionary<Guid, IReadOnlyList<PositionActiveHolder>>> GetActiveHoldersByPositionIdsAsync(
        Guid tenantId, IReadOnlyCollection<Guid> positionIds, CancellationToken ct = default)
    {
        if (positionIds.Count == 0)
            return new Dictionary<Guid, IReadOnlyList<PositionActiveHolder>>();

        var avatarAssets = EmployeeAvatarAssets(tenantId);
        var rows = await (
            from pa in _db.PositionAssignments.AsNoTracking()
            join e in _db.Employees.AsNoTracking() on pa.EmployeeId equals e.Id
            join asset in avatarAssets on e.Id equals asset.OwnerId into assetJoin
            from asset in assetJoin.DefaultIfEmpty()
            where pa.TenantId == tenantId
                && positionIds.Contains(pa.PositionId)
                && pa.AssignmentKind == PositionAssignmentKind.PrimaryEmployment
                && pa.AssignmentStatus == PositionAssignmentStatus.Active
            select new
            {
                pa.PositionId,
                EmployeeId = e.Id,
                e.FirstName,
                e.LastName,
                e.Email,
                AvatarFileId = asset == null ? (Guid?)null : asset.FileRecordId
            })
            .ToListAsync(ct);

        return rows
            .GroupBy(row => row.PositionId)
            .ToDictionary(
                g => g.Key,
                g => (IReadOnlyList<PositionActiveHolder>)g
                    .Select(row => new PositionActiveHolder(row.EmployeeId, row.FirstName, row.LastName, row.Email, row.AvatarFileId))
                    .ToList());
    }

    public async Task<IReadOnlyList<ChecklistAssignee>> GetChecklistAssigneesAsync(
        Guid tenantId, Guid positionId, CancellationToken ct = default)
    {
        var avatarAssets = EmployeeAvatarAssets(tenantId);
        return await (
            from pa in _db.PositionAssignments.AsNoTracking()
            join e in _db.Employees.AsNoTracking() on pa.EmployeeId equals e.Id
            join asset in avatarAssets on e.Id equals asset.OwnerId into assetJoin
            from asset in assetJoin.DefaultIfEmpty()
            where pa.TenantId == tenantId
                && pa.PositionId == positionId
                && pa.AssignmentKind == PositionAssignmentKind.PrimaryEmployment
                && pa.AssignmentStatus == PositionAssignmentStatus.Active
                && e.EmploymentStatusId == EmploymentStatusIds.Active
                && e.UserId != Guid.Empty
            select new ChecklistAssignee(
                e.Id,
                e.UserId,
                ((e.FirstName + " " + e.LastName).Trim()),
                e.Email,
                asset == null ? null : asset.FileRecordId))
            .ToListAsync(ct);
    }

    private IQueryable<ONEVO.Domain.Features.Storage.EntityAssets.Entities.EntityAsset> EmployeeAvatarAssets(Guid tenantId)
        => _db.EntityAssets.AsNoTracking().Where(a =>
            a.TenantId == tenantId &&
            a.OwnerType == EntityAssetOwnerTypes.Employee &&
            a.AssetPurpose == UploadPurposeCatalog.EmployeeAvatar &&
            a.IsPrimary);

    public async Task<bool> HasActivePrimaryInLegalEntityAsync(
        Guid tenantId, Guid employeeId, Guid legalEntityId, CancellationToken ct = default)
    {
        return await (
            from pa in _db.PositionAssignments.AsNoTracking()
            join p in _db.Positions.AsNoTracking() on pa.PositionId equals p.Id
            where pa.TenantId == tenantId
                && pa.EmployeeId == employeeId
                && pa.AssignmentKind == PositionAssignmentKind.PrimaryEmployment
                && pa.AssignmentStatus == PositionAssignmentStatus.Active
                && p.LegalEntityId == legalEntityId
            select pa.Id).AnyAsync(ct);
    }

    public async Task<Guid?> TryReservePositionAssignmentAsync(
        Guid tenantId, Guid employeeId, Guid positionId, DateOnly effectiveFrom, Guid createdById,
        Guid? reportsToEmployeeId, CancellationToken ct = default)
    {
        var newId = SequentialGuid.NewId();
        var now = DateTimeOffset.UtcNow;

        // UPDLOCK, HOLDLOCK on the counted range: a second caller for the same position waits until
        // this statement commits and then counts the new row, so max_occupancy can't be overbooked.
        var rowsAffected = await _db.Database.ExecuteSqlInterpolatedAsync($@"
            INSERT INTO position_assignments
                (id, tenant_id, employee_id, position_id, assignment_kind, effective_from,
                 assignment_status, created_by_id, created_at, is_deleted, reports_to_employee_id)
            SELECT {newId}, {tenantId}, {employeeId}, {positionId}, {PositionAssignmentKind.PrimaryEmployment},
                   {effectiveFrom}, {PositionAssignmentStatus.Planned}, {(createdById == Guid.Empty ? (Guid?)null : createdById)}, {now}, 0, {reportsToEmployeeId}
            WHERE (
                SELECT COUNT(*) FROM position_assignments WITH (UPDLOCK, HOLDLOCK)
                WHERE tenant_id = {tenantId} AND position_id = {positionId}
                  AND assignment_kind = {PositionAssignmentKind.PrimaryEmployment}
                  AND assignment_status IN ({PositionAssignmentStatus.Active}, {PositionAssignmentStatus.Planned})
            ) < (
                SELECT max_occupancy FROM positions WHERE id = {positionId} AND tenant_id = {tenantId}
            )
        ", ct);

        if (rowsAffected > 0)
        {
            await _closureRepository.RebuildAsync(tenantId, ct);
            return newId;
        }

        return null;
    }

    public async Task<bool> ActivatePlannedAsync(Guid tenantId, Guid positionAssignmentId, CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow;
        var rowsAffected = await _db.Database.ExecuteSqlInterpolatedAsync($@"
            UPDATE position_assignments
            SET assignment_status = {PositionAssignmentStatus.Active}, updated_at = {now}
            WHERE id = {positionAssignmentId} AND tenant_id = {tenantId}
              AND assignment_status = {PositionAssignmentStatus.Planned}
        ", ct);

        if (rowsAffected > 0)
            await _closureRepository.RebuildAsync(tenantId, ct);

        return rowsAffected > 0;
    }

    public async Task<bool> CancelPlannedAsync(Guid tenantId, Guid positionAssignmentId, CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow;
        var rowsAffected = await _db.Database.ExecuteSqlInterpolatedAsync($@"
            UPDATE position_assignments
            SET assignment_status = {PositionAssignmentStatus.Cancelled}, updated_at = {now}
            WHERE id = {positionAssignmentId} AND tenant_id = {tenantId}
              AND assignment_status = {PositionAssignmentStatus.Planned}
        ", ct);

        if (rowsAffected > 0)
            await _closureRepository.RebuildAsync(tenantId, ct);

        return rowsAffected > 0;
    }

    public async Task<Guid?> TryCreateActiveAssignmentAsync(
        Guid tenantId, Guid employeeId, Guid positionId, DateOnly effectiveFrom, Guid createdById,
        Guid? reportsToEmployeeId, CancellationToken ct = default)
    {
        var newId = SequentialGuid.NewId();
        var now = DateTimeOffset.UtcNow;

        try
        {
            // Concurrent change-position can still race the end-then-create sequence and hit
            // ix_position_assignments_one_active_primary_per_employee; map that to an
            // application-layer conflict instead of an unhandled 500.
            // UPDLOCK, HOLDLOCK on the counted range: see TryReservePositionAssignmentAsync.
            var rowsAffected = await _db.Database.ExecuteSqlInterpolatedAsync($@"
                INSERT INTO position_assignments
                    (id, tenant_id, employee_id, position_id, assignment_kind, effective_from,
                     assignment_status, created_by_id, created_at, is_deleted, reports_to_employee_id)
                SELECT {newId}, {tenantId}, {employeeId}, {positionId}, {PositionAssignmentKind.PrimaryEmployment},
                       {effectiveFrom}, {PositionAssignmentStatus.Active}, {(createdById == Guid.Empty ? (Guid?)null : createdById)}, {now}, 0, {reportsToEmployeeId}
                WHERE (
                    SELECT COUNT(*) FROM position_assignments WITH (UPDLOCK, HOLDLOCK)
                    WHERE tenant_id = {tenantId} AND position_id = {positionId}
                      AND assignment_kind = {PositionAssignmentKind.PrimaryEmployment}
                      AND assignment_status IN ({PositionAssignmentStatus.Active}, {PositionAssignmentStatus.Planned})
                ) < (
                    SELECT max_occupancy FROM positions WHERE id = {positionId} AND tenant_id = {tenantId}
                )
            ", ct);

            if (rowsAffected > 0)
            {
                await _closureRepository.RebuildAsync(tenantId, ct);
                return newId;
            }

            return null;
        }
        catch (DbUpdateException ex) when (SqlServerErrors.IsUniqueViolation(ex))
        {
            throw new UniqueConstraintConflictException(ex);
        }
        catch (Microsoft.Data.SqlClient.SqlException ex) when (SqlServerErrors.IsUniqueViolation(ex))
        {
            // ExecuteSqlInterpolatedAsync surfaces SqlException directly
            // (unlike SaveChanges, which wraps it in DbUpdateException).
            throw new UniqueConstraintConflictException(ex);
        }
    }

    public async Task<bool> EndActiveAsync(Guid tenantId, Guid positionAssignmentId, DateOnly effectiveTo, CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow;
        var rowsAffected = await _db.Database.ExecuteSqlInterpolatedAsync($@"
            UPDATE position_assignments
            SET assignment_status = {PositionAssignmentStatus.Ended}, effective_to = {effectiveTo}, updated_at = {now}
            WHERE id = {positionAssignmentId} AND tenant_id = {tenantId}
              AND assignment_status = {PositionAssignmentStatus.Active}
        ", ct);

        if (rowsAffected > 0)
            await _closureRepository.RebuildAsync(tenantId, ct);

        return rowsAffected > 0;
    }

    public async Task AddAsync(ONEVO.Domain.Features.CoreHr.Entities.PositionAssignment assignment, CancellationToken ct = default)
    {
        await _db.PositionAssignments.AddAsync(assignment, ct);
    }

    public async Task<ONEVO.Domain.Features.CoreHr.Entities.PositionAssignment?> GetTrackedAsync(
        Guid tenantId, Guid id, CancellationToken ct = default)
    {
        return await _db.PositionAssignments
            .FirstOrDefaultAsync(pa => pa.TenantId == tenantId && pa.Id == id, ct);
    }

    public async Task<IReadOnlyList<ONEVO.Domain.Features.CoreHr.Entities.PositionAssignment>> ListHistoryForEmployeeAsync(
        Guid tenantId, Guid employeeId, CancellationToken ct = default)
    {
        return await _db.PositionAssignments
            .AsNoTracking()
            .Where(pa =>
                pa.TenantId == tenantId
                && pa.EmployeeId == employeeId
                && pa.AssignmentKind == PositionAssignmentKind.PrimaryEmployment
                && (pa.AssignmentStatus == PositionAssignmentStatus.Active
                    || pa.AssignmentStatus == PositionAssignmentStatus.Ended))
            .OrderBy(pa => pa.EffectiveFrom)
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<ReportingManagerChange>> ListReportingManagerChangesForEmployeeAsync(
        Guid tenantId, Guid employeeId, CancellationToken ct = default)
    {
        return await _db.ReportingManagerChanges
            .AsNoTracking()
            .Where(change => change.TenantId == tenantId && change.EmployeeId == employeeId)
            .OrderBy(change => change.EffectiveAt)
            .ToListAsync(ct);
    }

    public async Task<int> SaveChangesAsync(CancellationToken ct = default)
    {
        return await _db.SaveChangesAsync(ct);
    }
}

using Microsoft.EntityFrameworkCore;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Domain.Features.Storage.EntityAssets.Entities;

namespace ONEVO.Infrastructure.Persistence.Repositories;

public class EfEntityAssetRepository : IEntityAssetRepository
{
    private readonly ApplicationDbContext _db;

    public EfEntityAssetRepository(ApplicationDbContext db) => _db = db;

    public async Task AddAsync(EntityAsset asset, CancellationToken ct = default)
    {
        await _db.EntityAssets.AddAsync(asset, ct);
    }

    public async Task<IReadOnlyDictionary<Guid, Guid>> GetPrimaryFileIdsByOwnerAsync(
        Guid tenantId, string ownerType, IReadOnlyCollection<Guid> ownerIds, string assetPurpose, CancellationToken ct = default)
    {
        if (ownerIds.Count == 0)
            return new Dictionary<Guid, Guid>();

        return await _db.EntityAssets.AsNoTracking()
            .Where(a =>
                a.TenantId == tenantId &&
                a.OwnerType == ownerType &&
                a.AssetPurpose == assetPurpose &&
                a.IsPrimary &&
                ownerIds.Contains(a.OwnerId))
            .ToDictionaryAsync(a => a.OwnerId, a => a.FileRecordId, ct);
    }

    public async Task<IReadOnlyList<EntityAssetWithFile>> ListByOwnerAsync(
        Guid tenantId, string ownerType, Guid ownerId, CancellationToken ct = default)
    {
        // OrderBy must run before the Join's projection is materialized into the
        // EntityAssetWithFile record: EF Core cannot translate an OrderBy that reads a
        // property off an already-constructed record (it would need to reconstruct the
        // record inside the ORDER BY clause), so the join's result is kept as an anonymous
        // type until after ordering, and the record is only constructed in the final Select.
        return await _db.EntityAssets.AsNoTracking()
            .Where(a => a.TenantId == tenantId && a.OwnerType == ownerType && a.OwnerId == ownerId)
            .Join(_db.FileRecords.AsNoTracking(), a => a.FileRecordId, f => f.Id,
                (a, f) => new { Asset = a, File = f })
            .OrderBy(x => x.Asset.CreatedAt)
            .Select(x => new EntityAssetWithFile(
                x.Asset.Id, x.File.Id, x.File.OriginalFileName, x.File.FileSizeBytes, x.File.ContentType, x.Asset.CreatedAt))
            .ToListAsync(ct);
    }

    public async Task<EntityAsset?> GetByIdForTenantAsync(Guid tenantId, Guid id, CancellationToken ct = default)
    {
        return await _db.EntityAssets.FirstOrDefaultAsync(a => a.TenantId == tenantId && a.Id == id, ct);
    }

    public Task DeleteAsync(EntityAsset asset, CancellationToken ct = default)
    {
        _db.EntityAssets.Remove(asset);
        return Task.CompletedTask;
    }
}

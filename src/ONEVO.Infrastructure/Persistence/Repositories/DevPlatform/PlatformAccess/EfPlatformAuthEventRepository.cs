using Microsoft.EntityFrameworkCore;
using ONEVO.Application.Features.DevPlatform.PlatformAccess.RepositoryInterfaces;
using ONEVO.Domain.Features.DevPlatform.PlatformAccess.Entities;

namespace ONEVO.Infrastructure.Persistence.Repositories.DevPlatform.PlatformAccess;

public sealed class EfPlatformAuthEventRepository : IPlatformAuthEventRepository
{
    private readonly ApplicationDbContext _db;

    public EfPlatformAuthEventRepository(ApplicationDbContext db)
    {
        _db = db;
    }

    public async Task<IReadOnlyList<PlatformAuthEvent>> ListByUserIdAsync(Guid userId, CancellationToken ct = default) =>
        await _db.PlatformAuthEvents.AsNoTracking().Where(e => e.UserId == userId).OrderByDescending(e => e.CreatedAt).ToListAsync(ct);

    public async Task<IReadOnlyList<PlatformAuthEvent>> ListAllAsync(CancellationToken ct = default) =>
        await _db.PlatformAuthEvents.AsNoTracking().OrderByDescending(e => e.CreatedAt).ToListAsync(ct);

    public async Task<(IReadOnlyList<PlatformAuthEvent> Items, int Total)> ListAsync(
        PlatformAuthEventFilter filter,
        int page,
        int pageSize,
        CancellationToken ct = default)
    {
        var query = _db.PlatformAuthEvents.AsNoTracking();

        if (filter.EventType is { } eventType)
            query = query.Where(e => e.EventType == eventType);
        if (filter.From is { } from)
            query = query.Where(e => e.CreatedAt >= from);
        if (filter.To is { } to)
            query = query.Where(e => e.CreatedAt <= to);
        if (filter.Search is { } search)
        {
            if (Guid.TryParse(search, out var userId))
            {
                query = query.Where(e => e.UserId == userId);
            }
            else
            {
                // The database compares text case-sensitively, so both sides are lowered.
                var term = search.ToLowerInvariant();
                query = query.Where(e =>
                    (e.SourceIp != null && e.SourceIp.ToLower().Contains(term))
                    || (e.UserAgent != null && e.UserAgent.ToLower().Contains(term))
                    || _db.PlatformUsers.Any(u =>
                        u.Id == e.UserId && (u.Email.ToLower().Contains(term) || u.FullName.ToLower().Contains(term))));
            }
        }

        var total = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(e => e.CreatedAt)
            .ThenByDescending(e => e.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        return (items, total);
    }

    public Task AddAsync(PlatformAuthEvent authEvent, CancellationToken ct = default) =>
        _db.PlatformAuthEvents.AddAsync(authEvent, ct).AsTask();
}

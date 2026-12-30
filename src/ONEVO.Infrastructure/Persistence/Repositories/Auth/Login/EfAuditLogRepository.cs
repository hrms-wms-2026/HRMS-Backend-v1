using Microsoft.EntityFrameworkCore;
using ONEVO.Application.Features.Auth.Login.RepositoryInterfaces;
using ONEVO.Domain.Features.Auth.Entities;

namespace ONEVO.Infrastructure.Persistence.Repositories.Auth.Login;

public sealed class EfAuditLogRepository : IAuditLogRepository
{
    private readonly ApplicationDbContext _db;

    public EfAuditLogRepository(ApplicationDbContext db)
    {
        _db = db;
    }

    public Task AddAsync(AuditLog auditLog, CancellationToken ct = default)
    {
        var addTask = _db.AuditLogs.AddAsync(auditLog, ct).AsTask();
        return addTask;
    }

    public async Task<(IReadOnlyList<AuditLog> Items, int Total)> ListByTenantIdAsync(
        Guid tenantId, AuditLogFilter filter, int page, int pageSize, CancellationToken ct = default)
    {
        var query = _db.AuditLogs.AsNoTracking().Where(a => a.TenantId == tenantId);

        if (filter.From is { } from)
            query = query.Where(a => a.CreatedAt >= from);
        if (filter.To is { } to)
            query = query.Where(a => a.CreatedAt <= to);
        if (filter.Search is { } search)
        {
            if (Guid.TryParse(search, out var id))
            {
                query = query.Where(a => a.UserId == id || a.ResourceId == id);
            }
            else
            {
                // The database compares text case-sensitively, so both sides are lowered.
                var term = search.ToLowerInvariant();
                query = query.Where(a =>
                    a.Action.ToLower().Contains(term)
                    || a.ResourceType.ToLower().Contains(term)
                    || (a.IpAddress != null && a.IpAddress.ToLower().Contains(term))
                    || _db.Users.Any(u =>
                        u.Id == a.UserId && u.TenantId == tenantId && !u.IsDeleted && u.Email.ToLower().Contains(term)));
            }
        }

        var total = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(a => a.CreatedAt)
            .ThenByDescending(a => a.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        return (items, total);
    }
}

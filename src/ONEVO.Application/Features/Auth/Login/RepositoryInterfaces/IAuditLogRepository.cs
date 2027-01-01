using ONEVO.Domain.Features.Auth.Entities;

namespace ONEVO.Application.Features.Auth.Login.RepositoryInterfaces;

public interface IAuditLogRepository
{
    Task AddAsync(AuditLog auditLog, CancellationToken ct = default);

    Task<(IReadOnlyList<AuditLog> Items, int Total)> ListByTenantIdAsync(
        Guid tenantId,
        AuditLogFilter filter,
        int page,
        int pageSize,
        CancellationToken ct = default);
}

/// <param name="Search">Part of the action, the resource type, the user's e-mail or the IP address; or a whole user or resource id.</param>
public sealed record AuditLogFilter(
    string? Search = null,
    DateTimeOffset? From = null,
    DateTimeOffset? To = null);

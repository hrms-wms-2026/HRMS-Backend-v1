using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Features.Auth.Login.RepositoryInterfaces;
using ONEVO.Application.Features.DevPlatform.Tenancy.DTOs.Responses;
using ONEVO.Application.Features.DevPlatform.Tenancy.RepositoryInterfaces;

namespace ONEVO.Application.Features.DevPlatform.Tenancy.Queries.ListTenantAuditLog;

public sealed class ListTenantAuditLogQueryHandler
    : IRequestHandler<ListTenantAuditLogQuery, Result<TenantAuditLogListResponse>>
{
    public const int MaxPageSize = 100;

    private readonly ITenantRepository _tenants;
    private readonly IAuditLogRepository _auditLogs;
    private readonly IUserRepository _users;

    public ListTenantAuditLogQueryHandler(
        ITenantRepository tenants,
        IAuditLogRepository auditLogs,
        IUserRepository users)
    {
        _tenants = tenants;
        _auditLogs = auditLogs;
        _users = users;
    }

    public async Task<Result<TenantAuditLogListResponse>> Handle(
        ListTenantAuditLogQuery request,
        CancellationToken ct)
    {
        if (await _tenants.GetByIdAsync(request.TenantId, ct) is null)
            return Result<TenantAuditLogListResponse>.NotFound("Tenant not found.");

        var pageSize = Math.Clamp(request.PageSize, 1, MaxPageSize);
        // The upper bound keeps the row offset inside an int.
        var page = Math.Clamp(request.Page, 1, int.MaxValue / pageSize);

        var (entries, total) = await _auditLogs.ListByTenantIdAsync(request.TenantId, page, pageSize, ct);

        var userIds = entries.Where(e => e.UserId is not null).Select(e => e.UserId!.Value).Distinct().ToList();
        var emails = (await _users.GetByIdsAsync(userIds, ct)).ToDictionary(u => u.Id, u => u.Email);

        var responses = new List<TenantAuditLogEntryResponse>(entries.Count);
        foreach (var entry in entries)
        {
            var userEmail = entry.UserId is Guid userId ? emails.GetValueOrDefault(userId) : null;

            responses.Add(new TenantAuditLogEntryResponse(
                entry.Id,
                entry.UserId,
                userEmail,
                entry.Action,
                entry.ResourceType,
                entry.ResourceId,
                entry.IpAddress,
                entry.CreatedAt));
        }

        return Result<TenantAuditLogListResponse>.Success(
            new TenantAuditLogListResponse(responses, total, page, pageSize));
    }
}

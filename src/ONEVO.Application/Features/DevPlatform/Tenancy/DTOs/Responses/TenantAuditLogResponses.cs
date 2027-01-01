namespace ONEVO.Application.Features.DevPlatform.Tenancy.DTOs.Responses;

/// <summary>
/// One row of a tenant's audit log for a platform admin. The recorded before and after values are left out on
/// purpose: they hold the tenant's own content (task and meeting text, for example).
/// </summary>
public sealed record TenantAuditLogEntryResponse(
    Guid Id,
    Guid? UserId,
    string? UserEmail,
    string Action,
    string ResourceType,
    Guid? ResourceId,
    string? IpAddress,
    Guid? CorrelationId,
    DateTimeOffset CreatedAt);

public sealed record TenantAuditLogListResponse(
    IReadOnlyList<TenantAuditLogEntryResponse> Items,
    int TotalCount,
    int Page,
    int PageSize);

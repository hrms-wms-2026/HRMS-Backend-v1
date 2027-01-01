namespace ONEVO.Application.Features.DevPlatform.Audit.DTOs;

/// <summary>The same filters as GET /admin/v1/audit-logs.</summary>
public sealed record ExportPlatformAuditLogsRequest(
    Guid? ActorId = null,
    string? Action = null,
    string? TargetType = null,
    string? TargetId = null,
    Guid? TenantId = null,
    string? Outcome = null,
    DateTimeOffset? From = null,
    DateTimeOffset? To = null);

/// <summary>The same filters as GET /admin/v1/audit-logs/sign-in-events.</summary>
public sealed record ExportSignInEventsRequest(
    string? EventType = null,
    string? Search = null,
    DateTimeOffset? From = null,
    DateTimeOffset? To = null);

/// <summary>The same filters as GET /admin/v1/tenants/{tenantId}/audit-log.</summary>
public sealed record ExportTenantAuditLogRequest(
    string? Search = null,
    DateTimeOffset? From = null,
    DateTimeOffset? To = null);

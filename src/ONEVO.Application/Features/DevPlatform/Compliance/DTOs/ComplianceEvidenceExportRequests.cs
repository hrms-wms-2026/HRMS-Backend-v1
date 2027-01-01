namespace ONEVO.Application.Features.DevPlatform.Compliance.DTOs;

/// <summary>The same filters as GET /admin/v1/compliance/acceptances.</summary>
public sealed record ExportLegalAcceptancesRequest(
    Guid? TenantId = null,
    string? DocumentType = null,
    string? DocumentVersion = null,
    string? Search = null,
    DateTimeOffset? From = null,
    DateTimeOffset? To = null);

/// <summary>The same filters as GET /admin/v1/compliance/monitoring-consents.</summary>
public sealed record ExportMonitoringConsentsRequest(
    Guid? TenantId = null,
    string? Search = null,
    DateTimeOffset? From = null,
    DateTimeOffset? To = null);

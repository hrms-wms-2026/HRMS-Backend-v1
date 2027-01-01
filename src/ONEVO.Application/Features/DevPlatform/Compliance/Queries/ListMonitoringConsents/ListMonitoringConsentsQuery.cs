using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Features.DevPlatform.Compliance.DTOs.Responses;

namespace ONEVO.Application.Features.DevPlatform.Compliance.Queries.ListMonitoringConsents;

/// <summary>One page of tray monitoring consents across all tenants, newest first.</summary>
public sealed record ListMonitoringConsentsQuery(
    int Page,
    int PageSize,
    Guid? TenantId = null,
    string? Search = null,
    DateTimeOffset? From = null,
    DateTimeOffset? To = null) : IRequest<Result<EvidencePage<MonitoringConsentEvidence>>>;

using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Features.DevPlatform.Compliance.DTOs.Responses;

namespace ONEVO.Application.Features.DevPlatform.Compliance.Queries.ListLegalAcceptances;

/// <summary>One page of legal document acceptances across all tenants, newest first.</summary>
public sealed record ListLegalAcceptancesQuery(
    int Page,
    int PageSize,
    Guid? TenantId = null,
    string? DocumentType = null,
    string? DocumentVersion = null,
    string? Search = null,
    DateTimeOffset? From = null,
    DateTimeOffset? To = null) : IRequest<Result<EvidencePage<LegalAcceptanceEvidence>>>;

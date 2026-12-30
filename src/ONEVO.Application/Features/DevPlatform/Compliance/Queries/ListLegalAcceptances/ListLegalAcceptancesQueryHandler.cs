using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Features.DevPlatform.Compliance.DTOs.Responses;
using ONEVO.Application.Features.DevPlatform.Compliance.Helpers;
using ONEVO.Application.Features.DevPlatform.Compliance.RepositoryInterfaces;

namespace ONEVO.Application.Features.DevPlatform.Compliance.Queries.ListLegalAcceptances;

public sealed class ListLegalAcceptancesQueryHandler
    : IRequestHandler<ListLegalAcceptancesQuery, Result<EvidencePage<LegalAcceptanceEvidence>>>
{
    private readonly IComplianceEvidenceRepository _evidence;

    public ListLegalAcceptancesQueryHandler(IComplianceEvidenceRepository evidence) => _evidence = evidence;

    public Task<Result<EvidencePage<LegalAcceptanceEvidence>>> Handle(ListLegalAcceptancesQuery request, CancellationToken ct)
        => ReadAsync(_evidence, request, EvidenceReader.MaxPageSize, ct);

    /// <summary>Also used by the export, which reads one large page.</summary>
    internal static Task<Result<EvidencePage<LegalAcceptanceEvidence>>> ReadAsync(
        IComplianceEvidenceRepository evidence, ListLegalAcceptancesQuery request, int maxPageSize, CancellationToken ct)
    {
        var filter = new LegalAcceptanceFilter(
            request.TenantId, EvidenceReader.Blank(request.DocumentType), EvidenceReader.Blank(request.DocumentVersion), EvidenceReader.Blank(request.Search), request.From, request.To);

        return EvidenceReader.ReadAsync(
            filter.From, filter.To, filter.Search, request.Page, request.PageSize, maxPageSize,
            (page, pageSize) => evidence.ListLegalAcceptancesAsync(filter, page, pageSize, ct));
    }
}

using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Features.DevPlatform.Compliance.DTOs.Responses;
using ONEVO.Application.Features.DevPlatform.Compliance.Helpers;
using ONEVO.Application.Features.DevPlatform.Compliance.RepositoryInterfaces;

namespace ONEVO.Application.Features.DevPlatform.Compliance.Queries.ListMonitoringConsents;

public sealed class ListMonitoringConsentsQueryHandler
    : IRequestHandler<ListMonitoringConsentsQuery, Result<EvidencePage<MonitoringConsentEvidence>>>
{
    private readonly IComplianceEvidenceRepository _evidence;

    public ListMonitoringConsentsQueryHandler(IComplianceEvidenceRepository evidence) => _evidence = evidence;

    public Task<Result<EvidencePage<MonitoringConsentEvidence>>> Handle(ListMonitoringConsentsQuery request, CancellationToken ct)
        => ReadAsync(_evidence, request, EvidenceReader.MaxPageSize, ct);

    /// <summary>Also used by the export, which reads one large page.</summary>
    internal static Task<Result<EvidencePage<MonitoringConsentEvidence>>> ReadAsync(
        IComplianceEvidenceRepository evidence, ListMonitoringConsentsQuery request, int maxPageSize, CancellationToken ct)
    {
        var filter = new MonitoringConsentFilter(
            request.TenantId, EvidenceReader.Blank(request.Search), request.From, request.To);

        return EvidenceReader.ReadAsync(
            filter.From, filter.To, filter.Search, request.Page, request.PageSize, maxPageSize,
            (page, pageSize) => evidence.ListMonitoringConsentsAsync(filter, page, pageSize, ct));
    }
}

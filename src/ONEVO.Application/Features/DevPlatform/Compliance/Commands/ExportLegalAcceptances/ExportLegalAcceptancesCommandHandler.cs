using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.DevPlatform.Audit.Common;
using ONEVO.Application.Features.DevPlatform.Compliance.DTOs.Responses;
using ONEVO.Application.Features.DevPlatform.Compliance.Queries.ListLegalAcceptances;
using ONEVO.Application.Features.DevPlatform.Compliance.RepositoryInterfaces;
using ONEVO.Application.Features.Reports.Common;

namespace ONEVO.Application.Features.DevPlatform.Compliance.Commands.ExportLegalAcceptances;

public sealed class ExportLegalAcceptancesCommandHandler
    : IRequestHandler<ExportLegalAcceptancesCommand, Result<AuditLogExport>>
{
    private static readonly IReadOnlyList<ReportColumn<LegalAcceptanceEvidence>> Columns =
    [
        new("decidedAt", AuditLogExport.TimeHeader, r => AuditLogExport.Time(r.DecidedAt)),
        new("tenantName", "Company", r => r.TenantName),
        new("tenantId", "Company id", r => r.TenantId.ToString()),
        new("userName", "User", r => r.UserName),
        new("userEmail", "User e-mail", r => r.UserEmail),
        new("userId", "User id", r => r.UserId.ToString()),
        new("documentType", "Document", r => r.DocumentType),
        new("documentVersion", "Version", r => r.DocumentVersion),
        new("decision", "Decision", r => r.Decision),
        new("required", "Required", r => r.Required ? "Yes" : "No"),
        new("ipAddress", "IP address", r => r.IpAddress),
        new("userAgent", "User agent", r => r.UserAgent),
        new("source", "Source", r => r.Source),
        new("id", "Record id", r => r.Id.ToString()),
    ];

    private readonly IComplianceEvidenceRepository _evidence;
    private readonly IDateTimeProvider _clock;

    public ExportLegalAcceptancesCommandHandler(IComplianceEvidenceRepository evidence, IDateTimeProvider clock)
    {
        _evidence = evidence;
        _clock = clock;
    }

    public async Task<Result<AuditLogExport>> Handle(ExportLegalAcceptancesCommand request, CancellationToken ct)
    {
        var query = new ListLegalAcceptancesQuery(
            1, AuditLogExport.MaxRows, request.TenantId, request.DocumentType, request.DocumentVersion, request.Search, request.From, request.To);

        var read = await ListLegalAcceptancesQueryHandler.ReadAsync(_evidence, query, AuditLogExport.MaxRows, ct);
        return read.IsSuccess
            ? AuditLogExport.Create(read.Value!.Items, read.Value.TotalCount, Columns, "legal-acceptances", _clock.Today)
            : Result<AuditLogExport>.Failure(read.Error!, read.StatusCode ?? 400);
    }
}

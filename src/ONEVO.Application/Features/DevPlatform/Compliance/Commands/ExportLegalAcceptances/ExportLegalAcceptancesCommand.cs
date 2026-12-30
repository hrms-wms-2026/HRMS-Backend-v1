using MediatR;
using ONEVO.Application.Common.Auditing;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Features.DevPlatform.Audit.Common;

namespace ONEVO.Application.Features.DevPlatform.Compliance.Commands.ExportLegalAcceptances;

/// <summary>
/// The legal document acceptances as CSV. Changes nothing, but the download itself is audited: its filters and row count, never the rows.
/// </summary>
public sealed record ExportLegalAcceptancesCommand(
    Guid? TenantId = null,
    string? DocumentType = null,
    string? DocumentVersion = null,
    string? Search = null,
    DateTimeOffset? From = null,
    DateTimeOffset? To = null) : IRequest<Result<AuditLogExport>>, IAuditedCommand<Result<AuditLogExport>>
{
    public AuditEntry DescribeAudit(Result<AuditLogExport>? response)
        => new("compliance_evidence.exported", "compliance_evidence", "legal_acceptances", TenantId, new
        {
            documentType = DocumentType,
            documentVersion = DocumentVersion,
            search = Search,
            from = From,
            to = To,
            rows = response?.Value?.RowCount,
        });
}

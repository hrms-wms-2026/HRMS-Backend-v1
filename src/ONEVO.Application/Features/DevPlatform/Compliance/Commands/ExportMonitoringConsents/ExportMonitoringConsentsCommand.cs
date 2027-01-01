using MediatR;
using ONEVO.Application.Common.Auditing;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Features.DevPlatform.Audit.Common;

namespace ONEVO.Application.Features.DevPlatform.Compliance.Commands.ExportMonitoringConsents;

/// <summary>
/// The tray monitoring consents as CSV. Changes nothing, but the download itself is audited: its filters and row count, never the rows.
/// </summary>
public sealed record ExportMonitoringConsentsCommand(
    Guid? TenantId = null,
    string? Search = null,
    DateTimeOffset? From = null,
    DateTimeOffset? To = null) : IRequest<Result<AuditLogExport>>, IAuditedCommand<Result<AuditLogExport>>
{
    public AuditEntry DescribeAudit(Result<AuditLogExport>? response)
        => new("compliance_evidence.exported", "compliance_evidence", "monitoring_consents", TenantId, new
        {
            search = Search,
            from = From,
            to = To,
            rows = response?.Value?.RowCount,
        });
}

using MediatR;
using ONEVO.Application.Common.Auditing;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Features.DevPlatform.Audit.Common;

namespace ONEVO.Application.Features.DevPlatform.Tenancy.Commands.ExportTenantAuditLog;

/// <summary>One tenant's audit log as CSV. Changes nothing, but the download itself is audited.</summary>
public sealed record ExportTenantAuditLogCommand(
    Guid TenantId,
    string? Search = null,
    DateTimeOffset? From = null,
    DateTimeOffset? To = null) : IRequest<Result<AuditLogExport>>, IAuditedCommand<Result<AuditLogExport>>
{
    public AuditEntry DescribeAudit(Result<AuditLogExport>? response)
        => new("audit_log.exported", "audit_log", "tenant_audit_log", TenantId, new
        {
            search = Search,
            from = From,
            to = To,
            rows = response?.Value?.RowCount,
        });
}

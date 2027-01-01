using MediatR;
using ONEVO.Application.Common.Auditing;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Features.DevPlatform.Audit.Common;

namespace ONEVO.Application.Features.DevPlatform.PlatformAccess.Commands.ExportSignInEvents;

/// <summary>The platform admin sign-in events as CSV. Changes nothing, but the download itself is audited.</summary>
public sealed record ExportSignInEventsCommand(
    string? EventType = null,
    string? Search = null,
    DateTimeOffset? From = null,
    DateTimeOffset? To = null) : IRequest<Result<AuditLogExport>>, IAuditedCommand<Result<AuditLogExport>>
{
    public AuditEntry DescribeAudit(Result<AuditLogExport>? response)
        => new("audit_log.exported", "audit_log", "sign_in_events", null, new
        {
            eventType = EventType,
            search = Search,
            from = From,
            to = To,
            rows = response?.Value?.RowCount,
        });
}

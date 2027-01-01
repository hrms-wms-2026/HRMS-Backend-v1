using MediatR;
using ONEVO.Application.Common.Auditing;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Features.DevPlatform.Audit.Common;

namespace ONEVO.Application.Features.DevPlatform.Audit.Commands.ExportPlatformAuditLogs;

/// <summary>The admin action log as CSV. Changes nothing, but the download itself is audited.</summary>
public sealed record ExportPlatformAuditLogsCommand(
    Guid? ActorPlatformUserId = null,
    string? Action = null,
    string? TargetType = null,
    string? TargetId = null,
    Guid? TargetTenantId = null,
    string? Outcome = null,
    DateTimeOffset? From = null,
    DateTimeOffset? To = null) : IRequest<Result<AuditLogExport>>, IAuditedCommand<Result<AuditLogExport>>
{
    public AuditEntry DescribeAudit(Result<AuditLogExport>? response)
        => new("audit_log.exported", "audit_log", "admin_actions", null, new
        {
            actorPlatformUserId = ActorPlatformUserId,
            action = Action,
            targetType = TargetType,
            targetId = TargetId,
            targetTenantId = TargetTenantId,
            outcome = Outcome,
            from = From,
            to = To,
            rows = response?.Value?.RowCount,
        });
}

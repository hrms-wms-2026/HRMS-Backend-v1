using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.DevPlatform.Audit.Common;
using ONEVO.Application.Features.DevPlatform.Audit.DTOs;
using ONEVO.Application.Features.DevPlatform.Audit.Queries.ListPlatformAuditLogs;
using ONEVO.Application.Features.DevPlatform.Audit.RepositoryInterfaces;
using ONEVO.Application.Features.DevPlatform.PlatformAccess.RepositoryInterfaces;
using ONEVO.Application.Features.Reports.Common;

namespace ONEVO.Application.Features.DevPlatform.Audit.Commands.ExportPlatformAuditLogs;

public sealed class ExportPlatformAuditLogsCommandHandler
    : IRequestHandler<ExportPlatformAuditLogsCommand, Result<AuditLogExport>>
{
    private static readonly IReadOnlyList<ReportColumn<PlatformAuditLogEntryResponse>> Columns =
    [
        new("createdAt", AuditLogExport.TimeHeader, r => AuditLogExport.Time(r.CreatedAt)),
        new("actorName", "Admin", r => r.ActorName),
        new("actorEmail", "Admin e-mail", r => r.ActorEmail),
        new("action", "Action", r => r.Action),
        new("targetType", "Target type", r => r.TargetType),
        new("targetId", "Target id", r => r.TargetId),
        new("targetTenantId", "Tenant id", r => r.TargetTenantId?.ToString()),
        new("outcome", "Outcome", r => r.Outcome),
        new("failureReason", "Failure reason", r => r.FailureReason),
        new("beforeJson", "Before", r => r.BeforeJson),
        new("afterJson", "After", r => r.AfterJson),
        new("ipAddress", "IP address", r => r.IpAddress),
        new("userAgent", "User agent", r => r.UserAgent),
        new("correlationId", "Correlation id", r => r.CorrelationId),
    ];

    private readonly IPlatformAuditLogRepository _auditLogs;
    private readonly IPlatformUserRepository _users;
    private readonly IDateTimeProvider _clock;

    public ExportPlatformAuditLogsCommandHandler(
        IPlatformAuditLogRepository auditLogs,
        IPlatformUserRepository users,
        IDateTimeProvider clock)
    {
        _auditLogs = auditLogs;
        _users = users;
        _clock = clock;
    }

    public async Task<Result<AuditLogExport>> Handle(ExportPlatformAuditLogsCommand request, CancellationToken ct)
    {
        var query = new ListPlatformAuditLogsQuery(
            1,
            AuditLogExport.MaxRows,
            request.ActorPlatformUserId,
            request.Action,
            request.TargetType,
            request.TargetId,
            request.TargetTenantId,
            request.Outcome,
            request.From,
            request.To);

        var read = await ListPlatformAuditLogsQueryHandler.ReadAsync(_auditLogs, _users, query, AuditLogExport.MaxRows, ct);
        return read.IsSuccess
            ? AuditLogExport.Create(read.Value!.Items, read.Value.TotalCount, Columns, "admin-actions", _clock.Today)
            : Result<AuditLogExport>.Failure(read.Error!, read.StatusCode ?? 400);
    }
}

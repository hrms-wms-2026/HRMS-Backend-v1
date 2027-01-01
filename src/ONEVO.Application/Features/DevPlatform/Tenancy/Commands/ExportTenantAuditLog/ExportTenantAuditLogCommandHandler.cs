using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Auth.Login.RepositoryInterfaces;
using ONEVO.Application.Features.DevPlatform.Audit.Common;
using ONEVO.Application.Features.DevPlatform.Tenancy.DTOs.Responses;
using ONEVO.Application.Features.DevPlatform.Tenancy.Queries.ListTenantAuditLog;
using ONEVO.Application.Features.DevPlatform.Tenancy.RepositoryInterfaces;
using ONEVO.Application.Features.Reports.Common;

namespace ONEVO.Application.Features.DevPlatform.Tenancy.Commands.ExportTenantAuditLog;

public sealed class ExportTenantAuditLogCommandHandler
    : IRequestHandler<ExportTenantAuditLogCommand, Result<AuditLogExport>>
{
    private static readonly IReadOnlyList<ReportColumn<TenantAuditLogEntryResponse>> Columns =
    [
        new("createdAt", AuditLogExport.TimeHeader, r => AuditLogExport.Time(r.CreatedAt)),
        new("action", "Action", r => r.Action),
        new("resourceType", "Resource", r => r.ResourceType),
        new("resourceId", "Resource id", r => r.ResourceId?.ToString()),
        new("userEmail", "User e-mail", r => r.UserEmail),
        new("userId", "User id", r => r.UserId?.ToString()),
        new("ipAddress", "IP address", r => r.IpAddress),
        new("correlationId", "Correlation id", r => r.CorrelationId?.ToString()),
    ];

    private readonly ITenantRepository _tenants;
    private readonly IAuditLogRepository _auditLogs;
    private readonly IUserRepository _users;
    private readonly IDateTimeProvider _clock;

    public ExportTenantAuditLogCommandHandler(
        ITenantRepository tenants,
        IAuditLogRepository auditLogs,
        IUserRepository users,
        IDateTimeProvider clock)
    {
        _tenants = tenants;
        _auditLogs = auditLogs;
        _users = users;
        _clock = clock;
    }

    public async Task<Result<AuditLogExport>> Handle(ExportTenantAuditLogCommand request, CancellationToken ct)
    {
        var query = new ListTenantAuditLogQuery(
            request.TenantId, 1, AuditLogExport.MaxRows, request.Search, request.From, request.To);

        var read = await ListTenantAuditLogQueryHandler.ReadAsync(
            _tenants, _auditLogs, _users, query, AuditLogExport.MaxRows, ct);
        return read.IsSuccess
            ? AuditLogExport.Create(read.Value!.Items, read.Value.TotalCount, Columns, "tenant-audit-log", _clock.Today)
            : Result<AuditLogExport>.Failure(read.Error!, read.StatusCode ?? 400);
    }
}

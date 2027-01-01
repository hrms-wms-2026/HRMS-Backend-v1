using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.DevPlatform.Audit.Common;
using ONEVO.Application.Features.DevPlatform.PlatformAccess.DTOs.Responses;
using ONEVO.Application.Features.DevPlatform.PlatformAccess.Queries.ListSignInEvents;
using ONEVO.Application.Features.DevPlatform.PlatformAccess.RepositoryInterfaces;
using ONEVO.Application.Features.Reports.Common;

namespace ONEVO.Application.Features.DevPlatform.PlatformAccess.Commands.ExportSignInEvents;

public sealed class ExportSignInEventsCommandHandler
    : IRequestHandler<ExportSignInEventsCommand, Result<AuditLogExport>>
{
    private static readonly IReadOnlyList<ReportColumn<PlatformAuthEventResponse>> Columns =
    [
        new("createdAt", AuditLogExport.TimeHeader, r => AuditLogExport.Time(r.CreatedAt)),
        new("eventType", "Event", r => r.EventType),
        new("userFullName", "Admin", r => r.UserFullName),
        new("userEmail", "Admin e-mail", r => r.UserEmail),
        new("userId", "Admin id", r => r.UserId?.ToString()),
        new("sourceIp", "IP address", r => r.SourceIp),
        new("userAgent", "User agent", r => r.UserAgent),
    ];

    private readonly IPlatformAuthEventRepository _authEvents;
    private readonly IPlatformUserRepository _users;
    private readonly IDateTimeProvider _clock;

    public ExportSignInEventsCommandHandler(
        IPlatformAuthEventRepository authEvents,
        IPlatformUserRepository users,
        IDateTimeProvider clock)
    {
        _authEvents = authEvents;
        _users = users;
        _clock = clock;
    }

    public async Task<Result<AuditLogExport>> Handle(ExportSignInEventsCommand request, CancellationToken ct)
    {
        var query = new ListSignInEventsQuery(
            1, AuditLogExport.MaxRows, request.EventType, request.Search, request.From, request.To);

        var read = await ListSignInEventsQueryHandler.ReadAsync(_authEvents, _users, query, AuditLogExport.MaxRows, ct);
        return read.IsSuccess
            ? AuditLogExport.Create(read.Value!.Items, read.Value.TotalCount, Columns, "sign-in-events", _clock.Today)
            : Result<AuditLogExport>.Failure(read.Error!, read.StatusCode ?? 400);
    }
}

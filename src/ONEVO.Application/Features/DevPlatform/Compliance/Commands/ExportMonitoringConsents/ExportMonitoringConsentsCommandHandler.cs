using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.DevPlatform.Audit.Common;
using ONEVO.Application.Features.DevPlatform.Compliance.DTOs.Responses;
using ONEVO.Application.Features.DevPlatform.Compliance.Queries.ListMonitoringConsents;
using ONEVO.Application.Features.DevPlatform.Compliance.RepositoryInterfaces;
using ONEVO.Application.Features.Reports.Common;

namespace ONEVO.Application.Features.DevPlatform.Compliance.Commands.ExportMonitoringConsents;

public sealed class ExportMonitoringConsentsCommandHandler
    : IRequestHandler<ExportMonitoringConsentsCommand, Result<AuditLogExport>>
{
    private static readonly IReadOnlyList<ReportColumn<MonitoringConsentEvidence>> Columns =
    [
        new("acceptedAt", AuditLogExport.TimeHeader, r => AuditLogExport.Time(r.AcceptedAt)),
        new("tenantName", "Company", r => r.TenantName),
        new("tenantId", "Company id", r => r.TenantId.ToString()),
        new("employeeNumber", "Employee number", r => r.EmployeeNumber),
        new("employeeName", "Employee", r => r.EmployeeName),
        new("employeeEmail", "Employee e-mail", r => r.EmployeeEmail),
        new("employeeId", "Employee id", r => r.EmployeeId.ToString()),
        new("screenMonitoring", "Screen monitoring", r => r.ScreenMonitoring ? "Allowed" : "Not allowed"),
        new("appTracking", "App tracking", r => r.AppTracking ? "Allowed" : "Not allowed"),
        new("locationAccess", "Location", r => r.LocationAccess ? "Allowed" : "Not allowed"),
        new("cameraAccess", "Camera", r => r.CameraAccess ? "Allowed" : "Not allowed"),
        new("notifications", "Notifications", r => r.Notifications ? "Allowed" : "Not allowed"),
        new("keyboardMouse", "Keyboard and mouse", r => r.KeyboardMouse ? "Allowed" : "Not allowed"),
        new("deviceName", "Device", r => r.DeviceName),
        new("deviceOs", "Device system", r => r.DeviceOs),
        new("deviceRegistrationId", "Device id", r => r.DeviceRegistrationId.ToString()),
        new("id", "Record id", r => r.Id.ToString()),
    ];

    private readonly IComplianceEvidenceRepository _evidence;
    private readonly IDateTimeProvider _clock;

    public ExportMonitoringConsentsCommandHandler(IComplianceEvidenceRepository evidence, IDateTimeProvider clock)
    {
        _evidence = evidence;
        _clock = clock;
    }

    public async Task<Result<AuditLogExport>> Handle(ExportMonitoringConsentsCommand request, CancellationToken ct)
    {
        var query = new ListMonitoringConsentsQuery(
            1, AuditLogExport.MaxRows, request.TenantId, request.Search, request.From, request.To);

        var read = await ListMonitoringConsentsQueryHandler.ReadAsync(_evidence, query, AuditLogExport.MaxRows, ct);
        return read.IsSuccess
            ? AuditLogExport.Create(read.Value!.Items, read.Value.TotalCount, Columns, "monitoring-consents", _clock.Today)
            : Result<AuditLogExport>.Failure(read.Error!, read.StatusCode ?? 400);
    }
}

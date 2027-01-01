namespace ONEVO.Application.Features.DevPlatform.Compliance.DTOs.Responses;

/// <summary>One page of evidence rows, newest first.</summary>
public sealed record EvidencePage<TRow>(IReadOnlyList<TRow> Items, int TotalCount, int Page, int PageSize);

/// <summary>
/// One recorded answer to a legal document. The names are null when the user was deleted; the ids always stay.
/// </summary>
public sealed record LegalAcceptanceEvidence(
    Guid Id,
    DateTimeOffset DecidedAt,
    Guid TenantId,
    string? TenantName,
    Guid UserId,
    string? UserName,
    string? UserEmail,
    string DocumentType,
    string DocumentVersion,
    string Decision,
    bool Required,
    string? IpAddress,
    string? UserAgent,
    string Source);

/// <summary>
/// One time an employee agreed to the tray monitoring notice, with the permissions allowed at that moment. The
/// names are null when the employee was deleted; the ids always stay.
/// </summary>
public sealed record MonitoringConsentEvidence(
    Guid Id,
    DateTimeOffset AcceptedAt,
    Guid TenantId,
    string? TenantName,
    Guid EmployeeId,
    string? EmployeeNumber,
    string? EmployeeName,
    string? EmployeeEmail,
    Guid DeviceRegistrationId,
    string? DeviceName,
    string? DeviceOs,
    bool ScreenMonitoring,
    bool AppTracking,
    bool LocationAccess,
    bool CameraAccess,
    bool Notifications,
    bool KeyboardMouse);

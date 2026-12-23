using System.Security.Cryptography;
using System.Text;
using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.DevPlatform.Tenancy.RepositoryInterfaces;
using ONEVO.Application.Features.Monitoring.ActivityMonitoring.ServiceInterfaces;
using ONEVO.Application.Features.Monitoring.CheckIn.ServiceInterfaces;
using ONEVO.Application.Features.Monitoring.Policy.DTOs;
using ONEVO.Application.Features.TimeAttendance.RepositoryInterfaces;
using ONEVO.Application.Features.TimeAttendance.Services;

namespace ONEVO.Application.Features.Monitoring.Policy.Queries.GetEffectiveTrayPolicy;

public sealed class GetEffectiveTrayPolicyQueryHandler
    : IRequestHandler<GetEffectiveTrayPolicyQuery, Result<TrayAgentPolicyDto>>
{
    internal static readonly TimeSpan PolicyValidity = TimeSpan.FromHours(1);

    private readonly ITrayCurrentDevice _device;
    private readonly ITenantRepository _tenants;
    private readonly ITenantContextSwitcher _tenantSwitcher;
    private readonly IMonitoringToggleResolver _toggles;
    private readonly IDateTimeProvider _clock;
    private readonly IAttendanceTodayStateService _todayState;
    private readonly IAttendanceReadRepository? _attendance;

    public GetEffectiveTrayPolicyQueryHandler(
        ITrayCurrentDevice device,
        ITenantRepository tenants,
        ITenantContextSwitcher tenantSwitcher,
        IMonitoringToggleResolver toggles,
        IDateTimeProvider clock,
        IAttendanceTodayStateService todayState,
        IAttendanceReadRepository? attendance = null)
    {
        _device = device;
        _tenants = tenants;
        _tenantSwitcher = tenantSwitcher;
        _toggles = toggles;
        _clock = clock;
        _todayState = todayState;
        _attendance = attendance;
    }

    public async Task<Result<TrayAgentPolicyDto>> Handle(
        GetEffectiveTrayPolicyQuery request,
        CancellationToken cancellationToken)
    {
        if (!_device.IsAuthenticated
            || _device.TenantId == Guid.Empty
            || _device.UserId == Guid.Empty
            || _device.DeviceRegistrationId == Guid.Empty
            || _device.LegalEntityId is null)
        {
            return Result<TrayAgentPolicyDto>.Failure("A valid tray device token is required.", 401);
        }

        var tenant = await _tenants.GetByIdAsync(_device.TenantId, cancellationToken);
        if (tenant is null)
            return Result<TrayAgentPolicyDto>.Failure("Tenant not found.", 401);

        await _tenantSwitcher.SwitchToTenantAsync(
            new TenantRegistryEntry(tenant.Id, tenant.Slug, tenant.Status, PlanCode: null),
            cancellationToken);

        var tenantId = _device.TenantId;
        var employeeId = _device.UserId;
        var legalEntityId = _device.LegalEntityId.Value;

        var locationEnabled = await _toggles.IsEnabledAsync(
            tenantId, employeeId, legalEntityId, MonitoringCapability.WorkLocationVerification, cancellationToken);
        var activityEnabled = await _toggles.IsEnabledAsync(
            tenantId, employeeId, legalEntityId, MonitoringCapability.ActivityMonitoring, cancellationToken);

        var appUsageEnabled = await _toggles.IsEnabledAsync(
            tenantId, employeeId, legalEntityId, MonitoringCapability.ApplicationTracking, cancellationToken);
        var screenshotEnabled = await _toggles.IsEnabledAsync(
            tenantId, employeeId, legalEntityId, MonitoringCapability.ScreenshotCapture, cancellationToken);
        var autoScreenshotEnabled = await _toggles.IsEnabledAsync(
            tenantId, employeeId, legalEntityId, MonitoringCapability.AutoScreenshotCapture, cancellationToken);
        var cameraEnabled = await _toggles.IsEnabledAsync(
            tenantId, employeeId, legalEntityId, MonitoringCapability.IdentityVerification, cancellationToken);
        var idleThresholdMinutes = await _toggles.GetIdleThresholdMinutesAsync(
            tenantId, employeeId, legalEntityId, cancellationToken);
        var allowedRadiusMeters = await _toggles.GetAllowedRadiusMetersAsync(
            tenantId, employeeId, legalEntityId, cancellationToken);

        // Screenshot capture + activity monitoring is what the Monitoring UI exposes
        // ("Screenshot capture" + "Activity check threshold"). AutoScreenshotCapture is
        // not on that screen, so requiring it left the tray prompt/Allow path dark.
        var inactivityEnabled = activityEnabled && screenshotEnabled;
        var now = _clock.UtcNow;

        var todayContextResult = await _todayState.ResolveContextAsync(tenantId, employeeId, cancellationToken);
        var trayClockInEnabled = todayContextResult.IsSuccess
            && todayContextResult.Value!.AllowedClockInMethods.DesktopTray;
        // The tray's Clock Out button hangs on the same setting, so someone who is still clocked in keeps it.
        if (trayClockInEnabled && !todayContextResult.Value!.ClockInRequired)
        {
            var context = todayContextResult.Value!;
            var record = _attendance is null
                ? null
                : await _attendance.GetRecordAsync(tenantId, context.Employee.Id, context.WorkDate, cancellationToken);
            trayClockInEnabled = record is { ActualStart: not null, ActualEnd: null };
        }
        var biometricEnabled = todayContextResult.IsSuccess
            && todayContextResult.Value!.AllowedClockInMethods.Biometric;
        var webEnabled = todayContextResult.IsSuccess
            && todayContextResult.Value!.AllowedClockInMethods.Web;
        var photoRequiredEnabled = todayContextResult.IsSuccess
            && todayContextResult.Value!.AllowedClockInMethods.PhotoRequired;
        var scheduleStart = todayContextResult.IsSuccess ? todayContextResult.Value!.Schedule.Start : null;
        var scheduleEnd = todayContextResult.IsSuccess ? todayContextResult.Value!.Schedule.End : null;
        var allowsDailyLocationChoice = todayContextResult.IsSuccess
            && todayContextResult.Value!.AllowsDailyLocationChoice;
        var selfRegistersLocation = todayContextResult.IsSuccess
            && todayContextResult.Value!.SelfRegistersLocation;
        var officeLatitude = todayContextResult.IsSuccess ? todayContextResult.Value!.LegalEntity.OfficeLatitude : null;
        var officeLongitude = todayContextResult.IsSuccess ? todayContextResult.Value!.LegalEntity.OfficeLongitude : null;

        return Result<TrayAgentPolicyDto>.Success(new TrayAgentPolicyDto(
            ComputeVersion(
                locationEnabled, activityEnabled, appUsageEnabled, screenshotEnabled, autoScreenshotEnabled,
                cameraEnabled, idleThresholdMinutes, trayClockInEnabled, biometricEnabled, webEnabled,
                photoRequiredEnabled, allowedRadiusMeters, scheduleStart, scheduleEnd,
                allowsDailyLocationChoice, selfRegistersLocation, officeLatitude, officeLongitude),
            activityEnabled,
            appUsageEnabled,
            screenshotEnabled,
            inactivityEnabled,
            cameraEnabled,
            idleThresholdMinutes,
            now.Add(PolicyValidity),
            EffectiveScope: "employee",
            LocationTrackingEnabled: locationEnabled,
            TrayClockInEnabled: trayClockInEnabled,
            ScheduleStart: scheduleStart,
            ScheduleEnd: scheduleEnd,
            BiometricEnabled: biometricEnabled,
            WebEnabled: webEnabled,
            PhotoRequiredEnabled: photoRequiredEnabled,
            AllowedRadiusMeters: allowedRadiusMeters,
            AllowsDailyLocationChoice: allowsDailyLocationChoice,
            SelfRegistersLocation: selfRegistersLocation,
            OfficeLatitude: officeLatitude,
            OfficeLongitude: officeLongitude));
    }

    public static string ComputeVersion(
        bool locationEnabled,
        bool activityEnabled,
        bool appUsageEnabled,
        bool screenshotEnabled,
        bool autoScreenshotEnabled,
        bool cameraEnabled,
        int idleThresholdMinutes,
        bool trayClockInEnabled,
        bool biometricEnabled,
        bool webEnabled,
        bool photoRequired,
        int? allowedRadiusMeters,
        TimeOnly? scheduleStart = null,
        TimeOnly? scheduleEnd = null,
        bool allowsDailyLocationChoice = false,
        bool selfRegistersLocation = false,
        double? officeLatitude = null,
        double? officeLongitude = null)
    {
        var fingerprint =
            $"{locationEnabled}:{activityEnabled}:{appUsageEnabled}:{screenshotEnabled}:{autoScreenshotEnabled}:{cameraEnabled}:{idleThresholdMinutes}:{trayClockInEnabled}:{biometricEnabled}:{webEnabled}:{photoRequired}:{allowedRadiusMeters}:{scheduleStart}:{scheduleEnd}:{allowsDailyLocationChoice}:{selfRegistersLocation}:{officeLatitude}:{officeLongitude}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(fingerprint)))[..16];
    }
}

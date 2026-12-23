namespace ONEVO.Api.Contracts.Attendance.WorkModes;

/// <summary>ClockInRequired omitted: true for a new work mode, unchanged for an existing one.</summary>
public record UpsertWorkModeRequest(
    string Name,
    bool BiometricEnabled,
    bool WebEnabled,
    bool TrayEnabled,
    bool PhotoRequired,
    bool SelfRegistersLocation,
    bool AllowsDailyLocationChoice,
    bool? ClockInRequired = null);

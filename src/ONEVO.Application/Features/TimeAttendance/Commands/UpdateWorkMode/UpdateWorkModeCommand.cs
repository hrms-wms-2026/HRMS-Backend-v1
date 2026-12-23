using MediatR;
using ONEVO.Application.Features.TimeAttendance.Validation;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Features.TimeAttendance.DTOs.Responses;

namespace ONEVO.Application.Features.TimeAttendance.Commands.UpdateWorkMode;

/// <summary>ClockInRequired null = keep the current value (callers that predate the setting).</summary>
public record UpdateWorkModeCommand(
    Guid Id,
    string Name,
    bool BiometricEnabled,
    bool WebEnabled,
    bool TrayEnabled,
    bool PhotoRequired,
    bool SelfRegistersLocation,
    bool AllowsDailyLocationChoice,
    bool? ClockInRequired = null) : IRequest<Result<WorkModeResponse>>, IWorkModeInput;

using MediatR;
using ONEVO.Application.Common.Models;

namespace ONEVO.Application.Features.TimeAttendance.Schedules.Commands.UpdateEmployeeWorkSchedule;

/// <summary>Edits a work schedule change that has not started yet (EffectiveFrom today or later).</summary>
public sealed record UpdateEmployeeWorkScheduleCommand(
    Guid EmployeeId,
    Guid VersionId,
    DateOnly EffectiveFrom,
    bool UsesCompanyDefault,
    TimeOnly? Start,
    TimeOnly? End,
    int? BreakMinutes,
    IReadOnlyList<int> WorkingDays) : IRequest<Result<Unit>>, IEmployeeWorkScheduleInput;

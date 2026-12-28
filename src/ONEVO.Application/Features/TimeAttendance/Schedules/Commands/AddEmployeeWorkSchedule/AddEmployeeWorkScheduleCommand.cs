using MediatR;
using ONEVO.Application.Common.Models;

namespace ONEVO.Application.Features.TimeAttendance.Schedules.Commands.AddEmployeeWorkSchedule;

/// <summary>Adds a work schedule change for an employee from EffectiveFrom (today or later). Returns the new change's id.</summary>
public sealed record AddEmployeeWorkScheduleCommand(
    Guid EmployeeId,
    DateOnly EffectiveFrom,
    bool UsesCompanyDefault,
    TimeOnly? Start,
    TimeOnly? End,
    int? BreakMinutes,
    IReadOnlyList<int> WorkingDays) : IRequest<Result<Guid>>, IEmployeeWorkScheduleInput;

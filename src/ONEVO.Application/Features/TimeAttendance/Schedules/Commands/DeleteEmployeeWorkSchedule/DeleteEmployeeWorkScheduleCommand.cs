using MediatR;
using ONEVO.Application.Common.Models;

namespace ONEVO.Application.Features.TimeAttendance.Schedules.Commands.DeleteEmployeeWorkSchedule;

/// <summary>Deletes a work schedule change that has not started yet (EffectiveFrom today or later).</summary>
public sealed record DeleteEmployeeWorkScheduleCommand(Guid EmployeeId, Guid VersionId) : IRequest<Result<Unit>>;

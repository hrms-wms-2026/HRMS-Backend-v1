using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Features.TimeAttendance.Schedules.DTOs;

namespace ONEVO.Application.Features.TimeAttendance.Schedules.Queries.GetEmployeeWorkSchedule;

public sealed record GetEmployeeWorkScheduleQuery(Guid EmployeeId) : IRequest<Result<EmployeeWorkScheduleResponse>>;

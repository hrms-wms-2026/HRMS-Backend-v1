using FluentValidation;

namespace ONEVO.Application.Features.TimeAttendance.Schedules.Commands.DeleteEmployeeWorkSchedule;

public sealed class DeleteEmployeeWorkScheduleCommandValidator : AbstractValidator<DeleteEmployeeWorkScheduleCommand>
{
    public DeleteEmployeeWorkScheduleCommandValidator()
    {
        RuleFor(x => x.EmployeeId).NotEmpty();
        RuleFor(x => x.VersionId).NotEmpty();
    }
}

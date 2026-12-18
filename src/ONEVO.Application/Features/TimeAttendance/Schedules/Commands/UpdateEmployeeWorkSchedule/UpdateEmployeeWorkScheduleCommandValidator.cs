using FluentValidation;

namespace ONEVO.Application.Features.TimeAttendance.Schedules.Commands.UpdateEmployeeWorkSchedule;

public sealed class UpdateEmployeeWorkScheduleCommandValidator : AbstractValidator<UpdateEmployeeWorkScheduleCommand>
{
    public UpdateEmployeeWorkScheduleCommandValidator()
    {
        RuleFor(x => x.EmployeeId).NotEmpty();
        RuleFor(x => x.VersionId).NotEmpty();
        Include(new EmployeeWorkScheduleInputRules());
    }
}

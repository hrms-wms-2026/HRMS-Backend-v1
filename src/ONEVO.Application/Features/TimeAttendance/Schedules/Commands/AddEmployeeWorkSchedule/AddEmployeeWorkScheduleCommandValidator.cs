using FluentValidation;

namespace ONEVO.Application.Features.TimeAttendance.Schedules.Commands.AddEmployeeWorkSchedule;

public sealed class AddEmployeeWorkScheduleCommandValidator : AbstractValidator<AddEmployeeWorkScheduleCommand>
{
    public AddEmployeeWorkScheduleCommandValidator()
    {
        RuleFor(x => x.EmployeeId).NotEmpty();
        Include(new EmployeeWorkScheduleInputRules());
    }
}

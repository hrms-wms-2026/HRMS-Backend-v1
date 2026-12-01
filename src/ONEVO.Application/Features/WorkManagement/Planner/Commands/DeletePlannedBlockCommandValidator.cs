using FluentValidation;

namespace ONEVO.Application.Features.WorkManagement.Planner.Commands;

public sealed class DeletePlannedBlockCommandValidator : AbstractValidator<DeletePlannedBlockCommand>
{
    public DeletePlannedBlockCommandValidator()
    {
        RuleFor(x => x.ExpectedVersion).MaximumLength(MovePlannedBlockCommandValidator.ExpectedVersionMaxLength);
    }
}

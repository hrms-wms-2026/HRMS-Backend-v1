using FluentValidation;

namespace ONEVO.Application.Features.WorkManagement.Planner.Commands;

public sealed class MovePlannedBlockCommandValidator : AbstractValidator<MovePlannedBlockCommand>
{
    /// <summary>A block version is an ISO-8601 "O" timestamp (PlannerService.VersionOf), about 33 characters.</summary>
    internal const int ExpectedVersionMaxLength = 64;

    public MovePlannedBlockCommandValidator()
    {
        RuleFor(x => x.Request).NotNull();
        RuleFor(x => x.Request.ExpectedVersion)
            .MaximumLength(ExpectedVersionMaxLength)
            .When(x => x.Request is not null);
    }
}

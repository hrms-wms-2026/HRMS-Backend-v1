using ONEVO.Application.Common.Validation;
using FluentValidation;

namespace ONEVO.Application.Features.CoreHr.Employee.Commands.UpdatePersonalInformation;

public class UpdatePersonalInformationCommandValidator : AbstractValidator<UpdatePersonalInformationCommand>
{
    private static readonly string[] AllowedGenders = ["male", "female", "other"];

    private static bool BeAKnownTimezone(string? zone) => TimeZoneInfo.TryFindSystemTimeZoneById(zone!, out _);

    public UpdatePersonalInformationCommandValidator()
    {
        RuleFor(x => x.FirstName).NotEmpty().MaximumLength(100);
        RuleFor(x => x.LastName).NotEmpty().MaximumLength(100);
        RuleFor(x => x.Phone).MaximumLength(20).ValidPhone();
        RuleFor(x => x.DateOfBirth).LessThanOrEqualTo(_ => DateOnly.FromDateTime(DateTime.UtcNow))
            .When(x => x.DateOfBirth.HasValue)
            .WithMessage("Date of birth cannot be in the future.");
        RuleFor(x => x.Gender).Must(g => string.IsNullOrEmpty(g) || AllowedGenders.Contains(g, StringComparer.OrdinalIgnoreCase))
            .WithMessage("Gender must be one of: male, female, other.");
        RuleFor(x => x.DisplayTimezone).Must(BeAKnownTimezone).When(x => !string.IsNullOrWhiteSpace(x.DisplayTimezone))
            .WithMessage("Choose a timezone from the list.");
        RuleFor(x => x.Version).NotEmpty().WithMessage("A concurrency version token is required.");
        RuleForEach(x => x.Addresses).ChildRules(address =>
        {
            address.RuleFor(a => a.AddressType).Must(t => t is "permanent" or "current")
                .WithMessage("Address type must be 'permanent' or 'current'.");
        });
    }
}

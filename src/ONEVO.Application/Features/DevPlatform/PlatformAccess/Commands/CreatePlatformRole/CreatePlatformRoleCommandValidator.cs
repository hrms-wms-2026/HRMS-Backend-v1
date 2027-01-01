using FluentValidation;
using ONEVO.Application.Common.Validation;
using ONEVO.Application.Features.DevPlatform.PlatformAccess.Helpers;

namespace ONEVO.Application.Features.DevPlatform.PlatformAccess.Commands.CreatePlatformRole;

public sealed class CreatePlatformRoleCommandValidator : AbstractValidator<CreatePlatformRoleCommand>
{
    /// <summary>platform_roles.name is nvarchar(100).</summary>
    public const int NameMaxLength = 100;
    public const int DescriptionMaxLength = 500;

    private static readonly HashSet<string> KnownCodes =
        PlatformPermissionCatalog.GetAll().Select(p => p.Code).ToHashSet(StringComparer.Ordinal);

    public CreatePlatformRoleCommandValidator()
    {
        RuleFor(x => x.Name).ValidName(NameMaxLength);
        RuleFor(x => x.Description).ValidName(DescriptionMaxLength, required: false);
        RuleFor(x => x.Permissions)
            .Must(codes => codes is { Count: > 0 }).WithMessage("Choose at least one permission.")
            .Must(codes => codes is null || codes.All(KnownCodes.Contains)).WithMessage("The list has an unknown permission code.");
    }
}

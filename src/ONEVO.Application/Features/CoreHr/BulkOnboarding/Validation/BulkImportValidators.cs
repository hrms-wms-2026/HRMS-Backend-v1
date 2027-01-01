using FluentValidation;
using ONEVO.Application.Common.Validation;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.Commands.BulkImport;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.Helpers;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.Models;
using ONEVO.Domain.Features.CoreHr.Entities;

namespace ONEVO.Application.Features.CoreHr.BulkOnboarding.Validation;

/// <summary>Sizes of what the import screens may send. The file itself is limited by <see cref="BulkImportLimits"/>;
/// the business rules stay in the handlers. Department and position sizes are those of their own create commands.</summary>
public static class BulkImportInputLimits
{
    public const int SheetNameMaxLength = 100;
    public const int MaxHeaderRow = 10_000;
    public const int MaxColumns = 100;
    public const int MaxRecords = 1_000;
    public const int MaxDecisions = 6_000;
    public const int TemplateNameMaxLength = 100;
    public const int CellMaxLength = 2_000;
    public const int EmploymentTypeMaxLength = 30;
    public const int DepartmentNameMaxLength = 100;
    public const int DepartmentCodeMaxLength = 20;
    public const int PositionNameMaxLength = 100;
    public const int PositionCodeMaxLength = 5;
    public const int MaxCapacity = 10_000;

    internal static void ValidMapping<T>(AbstractValidator<T> validator,
        System.Linq.Expressions.Expression<Func<T, IReadOnlyList<BulkImportColumnMapping>>> mapping,
        System.Linq.Expressions.Expression<Func<T, BulkImportOptions>> options)
    {
        validator.RuleFor(mapping).NotNull()
            .Must(m => m is null || (m.Count <= MaxColumns && m.All(c => c is not null && (c.FieldKey?.Length ?? 0) <= InputLimits.KeyMaxLength)))
            .WithMessage($"A mapping can hold at most {MaxColumns} columns.");
        validator.RuleFor(options).NotNull()
            .Must(o => o is null || (o.DateFormats is not null && o.DateFormats.Count <= MaxColumns
                && o.DateFormats.All(f => f.Key.Length <= InputLimits.KeyMaxLength && f.Value?.Length <= InputLimits.KeyMaxLength)
                && (o.DefaultEmploymentType?.Length ?? 0) <= EmploymentTypeMaxLength))
            .WithMessage("The import options are not valid.");
    }
}

public sealed class UploadBulkImportCommandValidator : AbstractValidator<UploadBulkImportCommand>
{
    public UploadBulkImportCommandValidator()
    {
        RuleFor(x => x.LegalEntityId).NotEmpty();
        RuleFor(x => x.FileName).ValidName(InputLimits.FileNameMaxLength);
        RuleFor(x => x.SheetName).ValidName(BulkImportInputLimits.SheetNameMaxLength, required: false);
        RuleFor(x => x.HeaderRow).InclusiveBetween(1, BulkImportInputLimits.MaxHeaderRow);
    }
}

public sealed class UploadBulkImportRevisionCommandValidator : AbstractValidator<UploadBulkImportRevisionCommand>
{
    public UploadBulkImportRevisionCommandValidator()
    {
        RuleFor(x => x.FileName).ValidName(InputLimits.FileNameMaxLength);
        RuleFor(x => x.SheetName).ValidName(BulkImportInputLimits.SheetNameMaxLength, required: false);
        RuleFor(x => x.HeaderRow).InclusiveBetween(1, BulkImportInputLimits.MaxHeaderRow);
        RuleFor(x => x.UploadMode).Must(m => m is null or BulkOnboardingUploadMode.FullRoster or BulkOnboardingUploadMode.UnresolvedOnly
            or BulkOnboardingUploadMode.Other).WithMessage("Choose what the corrected file contains.");
        RuleFor(x => x.DateFormat).Must(f => f is null || BulkImportDateFormats.IsChoice(f)).WithMessage("Choose a date format from the list.");
    }
}

public sealed class ReplaceBulkImportSourceCommandValidator : AbstractValidator<ReplaceBulkImportSourceCommand>
{
    public ReplaceBulkImportSourceCommandValidator()
    {
        RuleFor(x => x.FileName).ValidName(InputLimits.FileNameMaxLength, required: false);
        RuleFor(x => x.FileName).NotEmpty().When(x => x.Content is not null);
        RuleFor(x => x.SheetName).ValidName(BulkImportInputLimits.SheetNameMaxLength, required: false);
        RuleFor(x => x.HeaderRow).InclusiveBetween(1, BulkImportInputLimits.MaxHeaderRow);
    }
}

public sealed class SaveBulkImportMappingCommandValidator : AbstractValidator<SaveBulkImportMappingCommand>
{
    public SaveBulkImportMappingCommandValidator() => BulkImportInputLimits.ValidMapping(this, x => x.Mapping, x => x.Options);
}

public sealed class SaveBulkImportTemplateCommandValidator : AbstractValidator<SaveBulkImportTemplateCommand>
{
    public SaveBulkImportTemplateCommandValidator()
    {
        RuleFor(x => x.Name).ValidName(BulkImportInputLimits.TemplateNameMaxLength);
        BulkImportInputLimits.ValidMapping(this, x => x.Mapping, x => x.Options);
    }
}

public sealed class EditBulkImportRecordsCommandValidator : AbstractValidator<EditBulkImportRecordsCommand>
{
    public EditBulkImportRecordsCommandValidator()
    {
        RuleFor(x => x.RecordIds).NotEmpty();
        RuleFor(x => x.RecordIds).ValidIdList(BulkImportInputLimits.MaxRecords);
        RuleFor(x => x.Changes).NotEmpty().WithMessage("Change at least one value.");
        RuleFor(x => x.Changes).ValidNullableStringMap(
            BulkImportFieldCatalog.All.Count, InputLimits.KeyMaxLength, BulkImportInputLimits.CellMaxLength);
        RuleFor(x => x.Changes).Must(c => c is null || c.Keys.All(k => BulkImportFieldCatalog.Find(k) is not null))
            .WithMessage("One of the changed fields is not an employee field.");
    }
}

public sealed class DecideBulkImportDifferencesCommandValidator : AbstractValidator<DecideBulkImportDifferencesCommand>
{
    public DecideBulkImportDifferencesCommandValidator()
    {
        RuleFor(x => x.Decisions).NotEmpty();
        RuleFor(x => x.Decisions)
            .Must(d => d is null || d.Count <= BulkImportInputLimits.MaxDecisions)
            .WithMessage($"At most {BulkImportInputLimits.MaxDecisions} decisions can be saved at once.")
            .Must(d => d is null || d.All(x => x is not null && BulkImportFieldCatalog.Find(x.FieldKey) is not null
                && x.Choice is BulkOnboardingDecisionChoice.KeepCurrent or BulkOnboardingDecisionChoice.ApplyProposal))
            .WithMessage("Every decision needs an employee field and a choice to keep or apply the value.")
            .Must(d => d is null || d.Where(x => x is not null).GroupBy(x => (x.RecordId, x.FieldKey)).All(g => g.Count() == 1))
            .WithMessage("A value can be decided only once.");
    }
}

public sealed class StageBulkImportOrgChangeCommandValidator : AbstractValidator<StageBulkImportOrgChangeCommand>
{
    public StageBulkImportOrgChangeCommandValidator()
    {
        RuleFor(x => x.Type).Must(t => t is BulkOnboardingProposalType.CreateDepartment or BulkOnboardingProposalType.CreatePosition
            or BulkOnboardingProposalType.IncreaseCapacity).WithMessage("This organization change is not supported.");
        RuleFor(x => x.Name).ValidName(BulkImportInputLimits.DepartmentNameMaxLength, required: false);
        RuleFor(x => x.Code).Matches("^[A-Za-z0-9_-]+$").When(x => !string.IsNullOrWhiteSpace(x.Code))
            .WithMessage("A code may only contain letters, numbers, hyphens, and underscores.");
        RuleFor(x => x.Code).ValidName(BulkImportInputLimits.DepartmentCodeMaxLength, required: false)
            .When(x => x.Type != BulkOnboardingProposalType.CreatePosition);
        RuleFor(x => x.Code).ValidName(BulkImportInputLimits.PositionCodeMaxLength, required: false)
            .When(x => x.Type == BulkOnboardingProposalType.CreatePosition);
        RuleFor(x => x.DepartmentRef).ValidName(InputLimits.KeyMaxLength, required: false);
        RuleFor(x => x.Capacity).InclusiveBetween(1, BulkImportInputLimits.MaxCapacity);
        RuleFor(x => x.ApplyToRecordIds).ValidIdList(BulkImportInputLimits.MaxRecords);
    }
}

public sealed class SetBulkImportStepCommandValidator : AbstractValidator<SetBulkImportStepCommand>
{
    public SetBulkImportStepCommandValidator() =>
        RuleFor(x => x.Step).Must(s => s is BulkOnboardingStep.Map or BulkOnboardingStep.Validate or BulkOnboardingStep.Hierarchy)
            .WithMessage("This step cannot be opened.");
}

public sealed class FinalizeBulkImportCommandValidator : AbstractValidator<FinalizeBulkImportCommand>
{
    public FinalizeBulkImportCommandValidator()
    {
        RuleFor(x => x.PlanId).NotEmpty();
        RuleFor(x => x).Must(x => x.AcknowledgeCreates || x.AcknowledgeUpdates)
            .WithMessage("Tick what you want to confirm.");
    }
}

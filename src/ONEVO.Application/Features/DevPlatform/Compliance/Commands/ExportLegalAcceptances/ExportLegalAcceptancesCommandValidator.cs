using FluentValidation;
using ONEVO.Application.Features.DevPlatform.Compliance.Helpers;
using ONEVO.Application.Features.DevPlatform.Compliance.Validation;

namespace ONEVO.Application.Features.DevPlatform.Compliance.Commands.ExportLegalAcceptances;

public sealed class ExportLegalAcceptancesCommandValidator : AbstractValidator<ExportLegalAcceptancesCommand>
{
    public ExportLegalAcceptancesCommandValidator()
    {
        RuleFor(x => x.DocumentType).MaximumLength(LegalDocumentLimits.DocumentTypeMaxLength);
        RuleFor(x => x.DocumentVersion).MaximumLength(LegalDocumentLimits.VersionMaxLength);
        RuleFor(x => x.Search).MaximumLength(EvidenceReader.MaxSearchLength);
    }
}

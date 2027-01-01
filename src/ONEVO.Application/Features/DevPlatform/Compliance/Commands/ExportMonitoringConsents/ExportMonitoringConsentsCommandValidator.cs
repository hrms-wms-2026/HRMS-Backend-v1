using FluentValidation;
using ONEVO.Application.Features.DevPlatform.Compliance.Helpers;

namespace ONEVO.Application.Features.DevPlatform.Compliance.Commands.ExportMonitoringConsents;

public sealed class ExportMonitoringConsentsCommandValidator : AbstractValidator<ExportMonitoringConsentsCommand>
{
    public ExportMonitoringConsentsCommandValidator()
    {
        RuleFor(x => x.Search).MaximumLength(EvidenceReader.MaxSearchLength);
    }
}

using FluentValidation;
using ONEVO.Application.Features.DevPlatform.PlatformAccess.Queries.ListSignInEvents;

namespace ONEVO.Application.Features.DevPlatform.PlatformAccess.Commands.ExportSignInEvents;

public sealed class ExportSignInEventsCommandValidator : AbstractValidator<ExportSignInEventsCommand>
{
    public ExportSignInEventsCommandValidator()
    {
        RuleFor(x => x.EventType).MaximumLength(80);
        RuleFor(x => x.Search).MaximumLength(ListSignInEventsQueryHandler.MaxSearchLength);
    }
}

using FluentValidation;

namespace ONEVO.Application.Features.DevPlatform.Audit.Commands.ExportPlatformAuditLogs;

public sealed class ExportPlatformAuditLogsCommandValidator : AbstractValidator<ExportPlatformAuditLogsCommand>
{
    public ExportPlatformAuditLogsCommandValidator()
    {
        RuleFor(x => x.Action).MaximumLength(100);
        RuleFor(x => x.TargetType).MaximumLength(80);
        RuleFor(x => x.TargetId).MaximumLength(200);
        RuleFor(x => x.Outcome).MaximumLength(20);
    }
}

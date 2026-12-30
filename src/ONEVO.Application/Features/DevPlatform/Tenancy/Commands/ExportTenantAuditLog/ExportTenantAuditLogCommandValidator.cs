using FluentValidation;
using ONEVO.Application.Features.DevPlatform.Tenancy.Queries.ListTenantAuditLog;

namespace ONEVO.Application.Features.DevPlatform.Tenancy.Commands.ExportTenantAuditLog;

public sealed class ExportTenantAuditLogCommandValidator : AbstractValidator<ExportTenantAuditLogCommand>
{
    public ExportTenantAuditLogCommandValidator()
    {
        RuleFor(x => x.Search).MaximumLength(ListTenantAuditLogQueryHandler.MaxSearchLength);
    }
}

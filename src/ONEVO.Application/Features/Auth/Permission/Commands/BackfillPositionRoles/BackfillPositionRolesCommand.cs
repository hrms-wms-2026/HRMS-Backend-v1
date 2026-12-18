using MediatR;
using ONEVO.Application.Common.Auditing;
using ONEVO.Application.Common.Models;

namespace ONEVO.Application.Features.Auth.Permission.Commands.BackfillPositionRoles;

/// <summary>One-off platform maintenance: brings every tenant's position-sourced user roles in
/// step with the positions people hold. Before position-role sync, a position's role was copied
/// only at onboarding, so people whose position's role was changed later, or who moved position,
/// are missing the role (or still hold the old one). <paramref name="Apply"/> = false (the default)
/// only reports what would change; read the removals before applying, they take access away.
/// Idempotent. Audited because an apply writes to every tenant.</summary>
public sealed record BackfillPositionRolesCommand(bool Apply = false)
    : IRequest<Result<BackfillPositionRolesReport>>,
        IAuditedCommand<Result<BackfillPositionRolesReport>>
{
    public AuditEntry DescribeAudit(Result<BackfillPositionRolesReport>? response)
    {
        var report = response?.Value;
        return new AuditEntry(
            Apply ? "position_roles.backfill_applied" : "position_roles.backfill_previewed",
            "position_roles",
            TargetId: null,
            TargetTenantId: null,
            Details: new
            {
                Apply,
                report?.UsersScanned,
                report?.RolesAdded,
                report?.RolesRemoved,
                report?.RolesRepointed,
                TenantsChanged = report?.Items.Select(i => i.TenantId).Distinct().Count(),
            });
    }
}

public sealed record BackfillPositionRolesReport(
    bool Applied,
    int UsersScanned,
    int RolesAdded,
    int RolesRemoved,
    int RolesRepointed,
    IReadOnlyList<BackfillPositionRolesItem> Items);

/// <param name="Change">added, removed or repointed.</param>
public sealed record BackfillPositionRolesItem(
    Guid TenantId,
    Guid UserId,
    string? UserEmail,
    Guid RoleId,
    string? RoleName,
    Guid? PositionId,
    string Change);

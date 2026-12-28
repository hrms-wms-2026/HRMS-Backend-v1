using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Auth.Permission.RepositoryInterfaces;
using ONEVO.Application.Features.Auth.Permission.ServiceInterfaces;

namespace ONEVO.Application.Features.Auth.Permission.Commands.BackfillPositionRoles;

public sealed class BackfillPositionRolesCommandHandler
    : IRequestHandler<BackfillPositionRolesCommand, Result<BackfillPositionRolesReport>>
{
    private readonly IPositionRoleSyncRepository _repository;
    private readonly IPositionRoleSync _sync;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IWritableTenantContext _tenantContext;

    public BackfillPositionRolesCommandHandler(
        IPositionRoleSyncRepository repository,
        IPositionRoleSync sync,
        IUnitOfWork unitOfWork,
        IWritableTenantContext tenantContext)
    {
        _repository = repository;
        _sync = sync;
        _unitOfWork = unitOfWork;
        _tenantContext = tenantContext;
    }

    public async Task<Result<BackfillPositionRolesReport>> Handle(BackfillPositionRolesCommand request, CancellationToken ct)
    {
        // Cross-tenant platform job: reads and writes RLS-protected rows of every tenant.
        _tenantContext.SetAdminMode();

        var candidates = await _repository.ListBackfillCandidatesAsync(ct);
        var changes = new List<PositionRoleChange>();

        foreach (var tenantGroup in candidates.GroupBy(c => c.TenantId))
        {
            var tenantChanges = await _sync.ReconcileUsersAsync(
                tenantGroup.Key,
                tenantGroup.Select(c => c.UserId).ToList(),
                new PositionRoleSyncOptions(AssignedBy: Guid.Empty, Apply: request.Apply),
                ct);

            // One save per tenant: a single cross-tenant SaveChanges fails the RLS WITH CHECK.
            if (request.Apply && tenantChanges.Count > 0)
                await _unitOfWork.SaveChangesAsync(ct);

            _unitOfWork.ClearTracking();
            changes.AddRange(tenantChanges);
        }

        var (roleNames, userEmails) = await _repository.DescribeAsync(
            changes.Select(c => c.RoleId).Distinct().ToList(),
            changes.Select(c => c.UserId).Distinct().ToList(),
            ct);

        var items = changes
            .Select(c => new BackfillPositionRolesItem(
                c.TenantId,
                c.UserId,
                userEmails.GetValueOrDefault(c.UserId),
                c.RoleId,
                roleNames.GetValueOrDefault(c.RoleId),
                c.PositionId,
                c.Kind.ToString().ToLowerInvariant()))
            .ToList();

        return Result<BackfillPositionRolesReport>.Success(new BackfillPositionRolesReport(
            Applied: request.Apply,
            UsersScanned: candidates.Count,
            RolesAdded: changes.Count(c => c.Kind == PositionRoleChangeKind.Added),
            RolesRemoved: changes.Count(c => c.Kind == PositionRoleChangeKind.Removed),
            RolesRepointed: changes.Count(c => c.Kind == PositionRoleChangeKind.Repointed),
            Items: items));
    }
}

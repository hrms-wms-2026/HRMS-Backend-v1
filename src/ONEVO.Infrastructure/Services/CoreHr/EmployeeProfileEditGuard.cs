using ONEVO.Application.Common.Authorization;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.Employee.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.Offboarding.ServiceInterfaces;
using IEmployeeRepository = ONEVO.Application.Features.CoreHr.Employee.RepositoryInterfaces.IEmployeeRepository;

namespace ONEVO.Infrastructure.Services.CoreHr;

/// <inheritdoc cref="IEmployeeProfileEditGuard"/>
public sealed class EmployeeProfileEditGuard(
    ICurrentUser currentUser,
    IEmployeeRepository employeeRepository,
    IEmployeeManageScopeGuard manageScopeGuard,
    IEmployeeOffboardingLockGuard offboardingLockGuard) : IEmployeeProfileEditGuard
{
    public async Task<Result?> EnsureCanEditAsync(Guid tenantId, Guid employeeId, CancellationToken ct = default)
    {
        if (!currentUser.IsAuthenticated)
            return Result.Forbidden("Authentication required.");

        // Checked here as well as on the controller: handlers must not rely on the attribute alone.
        if (!currentUser.HasPermission(PermissionCatalog.Employees.Write))
            return Result.Forbidden("You do not have permission to edit employee details.");

        var employee = await employeeRepository.GetByIdAsync(tenantId, employeeId, ct);
        if (employee is null)
            return Result.NotFound("The employee could not be found.");

        var scopeResult = await manageScopeGuard.EnsureCanManage(tenantId, employeeId, ct);
        if (scopeResult is not null)
            return scopeResult;

        return await offboardingLockGuard.EnsureMutable(tenantId, employeeId, ct);
    }
}

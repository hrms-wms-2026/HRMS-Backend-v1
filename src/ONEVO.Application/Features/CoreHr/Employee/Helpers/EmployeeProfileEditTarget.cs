using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.Employee.ServiceInterfaces;
using CommonEmployeeRepository = ONEVO.Application.Common.RepositoryInterfaces.IEmployeeRepository;

namespace ONEVO.Application.Features.CoreHr.Employee.Helpers;

/// <summary>
/// Resolves whose profile a profile-edit command changes. A null <c>requestedEmployeeId</c> means
/// the caller's own record (the /employees/me/... endpoints); a value means HR editing someone
/// else (the /employees/{id}/... endpoints), which must pass <see cref="IEmployeeProfileEditGuard"/>.
/// Fails closed: a targeted edit with no guard wired is forbidden.
/// </summary>
public static class EmployeeProfileEditTarget
{
    public static async Task<(Guid EmployeeId, Result? Error)> ResolveAsync(
        Guid? requestedEmployeeId,
        ICurrentUser currentUser,
        CommonEmployeeRepository commonEmployees,
        IEmployeeProfileEditGuard? editGuard,
        CancellationToken ct)
    {
        if (!currentUser.IsAuthenticated)
            return (Guid.Empty, Result.Forbidden("Authentication required."));

        var tenantId = currentUser.TenantId;

        if (requestedEmployeeId is Guid targetId)
        {
            if (editGuard is null)
                return (Guid.Empty, Result.Forbidden("You do not have access to manage this employee."));

            var denied = await editGuard.EnsureCanEditAsync(tenantId, targetId, ct);
            return denied is null ? (targetId, null) : (Guid.Empty, denied);
        }

        var self = await commonEmployees.GetByUserIdAsync(tenantId, currentUser.UserId, ct);
        return self is null
            ? (Guid.Empty, Result.NotFound("No employee record for the current user."))
            : (self.Id, null);
    }
}

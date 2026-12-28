using ONEVO.Application.Common.Authorization;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.Employee.ServiceInterfaces;
using ONEVO.Application.Features.TimeAttendance.Shifts;
using CommonEmployees = ONEVO.Application.Common.RepositoryInterfaces.IEmployeeRepository;
using VisibleEmployees = ONEVO.Application.Features.CoreHr.Employee.RepositoryInterfaces.IEmployeeRepository;

namespace ONEVO.Application.Features.TimeAttendance.Schedules;

public interface IEmployeeWorkScheduleAccess
{
    /// <summary>True when the caller may add, edit or delete this employee's work schedule changes.</summary>
    Task<bool> CanEditAsync(Guid employeeId, CancellationToken ct);
}

/// <summary>
/// Who may change an employee's own work schedule: a holder of employees:write whose management
/// coverage reaches the employee (IEmployeeVisibilityScopeResolver, the rule EmployeeViewAccess uses).
/// Your own schedule is off limits unless your coverage is company-wide (owner / HR), so a team lead
/// cannot change their own hours. Someone on a shift can only be changed by whoever may manage shifts on the
/// Shifts screen (IShiftAccess). There is no open-invitation exception here, unlike viewing.
/// </summary>
public sealed class EmployeeWorkScheduleAccess(
    ICurrentUser currentUser,
    CommonEmployees employees,
    VisibleEmployees visibleEmployees,
    IEmployeeVisibilityScopeResolver scopeResolver,
    IShiftRepository? shifts = null,
    IDateTimeProvider? clock = null,
    IShiftAccess? shiftAccess = null) : IEmployeeWorkScheduleAccess
{
    public async Task<bool> CanEditAsync(Guid employeeId, CancellationToken ct)
    {
        // Same check the API's RequirePermission filter makes.
        if (!currentUser.IsAuthenticated || !currentUser.HasPermission(PermissionCatalog.Employees.Write))
            return false;

        var tenantId = currentUser.TenantId;
        var scope = await scopeResolver.ResolveAsync(tenantId, currentUser.UserId, ct);
        var target = await employees.GetByIdAsync(tenantId, employeeId, ct);

        // Company-wide coverage of the employee's legal entity (the resolver lists it per legal entity and
        // leaves CanViewAllTenantEmployees false) lets an owner / HR admin edit their own hours too.
        var companyWide = scope.CanViewAllTenantEmployees
            || (target?.LegalEntityId is Guid legalEntityId && scope.CompanyWideLegalEntityIds.Contains(legalEntityId));

        if (!companyWide)
        {
            // Checked before visibility: you are always visible to yourself.
            // A user can hold more than one employee row, so also compare the target's user.
            var self = await employees.GetByUserIdAsync(tenantId, currentUser.UserId, ct);
            if (self?.Id == employeeId || scope.OwnEmployeeId == employeeId)
                return false;
            if (target is not null && target.UserId != Guid.Empty && target.UserId == currentUser.UserId)
                return false;
            // Yesterday in UTC is never later than the company's local today.
            if (shifts is not null && clock is not null
                && await shifts.IsOnShiftAsync(tenantId, employeeId, DateOnly.FromDateTime(clock.UtcNow.UtcDateTime).AddDays(-1), ct)
                && !await ManagesShiftsAsync(target?.LegalEntityId, ct))
                return false;
        }

        return await visibleEmployees.GetVisibleByIdAsync(tenantId, scope, employeeId, ct) is not null;
    }

    private async Task<bool> ManagesShiftsAsync(Guid? legalEntityId, CancellationToken ct) =>
        shiftAccess is not null && legalEntityId is Guid id && (await shiftAccess.ManageAsync(id, ct)).IsSuccess;
}

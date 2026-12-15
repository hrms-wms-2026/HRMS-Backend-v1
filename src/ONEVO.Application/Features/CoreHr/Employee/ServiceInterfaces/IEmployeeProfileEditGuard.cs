using ONEVO.Application.Common.Models;

namespace ONEVO.Application.Features.CoreHr.Employee.ServiceInterfaces;

/// <summary>
/// Decides whether the caller may edit another employee's profile (personal information,
/// addresses, emergency contacts, bank details) through the HR endpoints
/// (<c>/employees/{id}/...</c>). The self-service <c>/employees/me/...</c> endpoints do not use it.
/// Rules: the employee exists, the caller holds employees:write, the employee is inside the
/// caller's manage scope (IEmployeeManageScopeGuard), and the record is not offboarding-locked.
/// </summary>
public interface IEmployeeProfileEditGuard
{
    /// <returns>null when allowed; otherwise a failed Result carrying the status code (403/404/409).</returns>
    Task<Result?> EnsureCanEditAsync(Guid tenantId, Guid employeeId, CancellationToken ct = default);
}

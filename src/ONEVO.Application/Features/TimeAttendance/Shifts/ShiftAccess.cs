using ONEVO.Application.Common.Authorization;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.Employee.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.EmployeeAuthority.Models;
using ONEVO.Application.Features.CoreHr.EmployeeAuthority.ServiceInterfaces;
using ONEVO.Application.Features.OrgStructure.RepositoryInterfaces;
using ONEVO.Application.Features.TimeAttendance.Services;
using ONEVO.Domain.Features.OrgStructure.Entities;

namespace ONEVO.Application.Features.TimeAttendance.Shifts;

/// <summary>The legal entity a shift request is about, its local today, and whose shifts the caller may see
/// (null = everyone).</summary>
public sealed record ShiftCompany(LegalEntity LegalEntity, DateOnly Today, bool CanManage, IReadOnlySet<Guid>? VisibleEmployeeIds)
{
    public Guid Id => LegalEntity.Id;
    public bool CanSee(Guid employeeId) => VisibleEmployeeIds is null || VisibleEmployeeIds.Contains(employeeId);
}

public interface IShiftAccess
{
    /// <summary>HR: employees:write, covering the legal entity as a whole or every current employee of it.</summary>
    Task<Result<ShiftCompany>> ManageAsync(Guid legalEntityId, CancellationToken ct);

    /// <summary>HR, or a manager with attendance:read or employees:write, who sees the people they manage and themselves.</summary>
    Task<Result<ShiftCompany>> ViewAsync(Guid legalEntityId, CancellationToken ct);
}

public sealed class ShiftAccess(
    ICurrentUser currentUser, ILegalEntityRepository legalEntities, IEmployeeVisibilityScopeResolver scopes,
    IEmployeeAuthorityResolver authority, IShiftRepository shifts, IDateTimeProvider clock) : IShiftAccess
{
    public const string ManageDenied = "Only HR admins who cover everyone in the company can manage shifts.";

    public async Task<Result<ShiftCompany>> ManageAsync(Guid legalEntityId, CancellationToken ct)
    {
        if (!await IsCompanyWideHrAsync(legalEntityId, ct))
            return Result<ShiftCompany>.Forbidden(ManageDenied);
        return await LoadAsync(legalEntityId, canManage: true, visible: null, ct);
    }

    public async Task<Result<ShiftCompany>> ViewAsync(Guid legalEntityId, CancellationToken ct)
    {
        if (await IsCompanyWideHrAsync(legalEntityId, ct))
            return await LoadAsync(legalEntityId, canManage: true, visible: null, ct);

        var permission = !currentUser.IsAuthenticated ? null
            : currentUser.HasPermission(PermissionCatalog.Attendance.Read) ? PermissionCatalog.Attendance.Read
            : currentUser.HasPermission(PermissionCatalog.Employees.Write) ? PermissionCatalog.Employees.Write
            : null;
        if (permission is null)
            return Result<ShiftCompany>.Forbidden();

        var visible = await authority.ResolveVisibilityAsync(
            new EmployeeAuthorityVisibilityRequest(
                currentUser.UserId, legalEntityId, permission, IncludeSelf: true, EmployeeAuthorityPurpose.TimeTrackingRead), ct);
        return await LoadAsync(legalEntityId, canManage: false, visible.EmployeeIds.ToHashSet(), ct);
    }

    private async Task<bool> IsCompanyWideHrAsync(Guid legalEntityId, CancellationToken ct)
    {
        if (!currentUser.IsAuthenticated || !currentUser.HasPermission(PermissionCatalog.Employees.Write))
            return false;
        var scope = await scopes.ResolveAsync(currentUser.TenantId, currentUser.UserId, ct);
        return scope.CanViewAllTenantEmployees || scope.CompanyWideLegalEntityIds.Contains(legalEntityId)
            || await CoversEveryoneAsync(legalEntityId, ct);
    }

    /// <summary>HR is often given each department instead of one company-wide row. Whoever covers everyone else that
    /// way covers the whole company; leaving out a single person does not count.</summary>
    private async Task<bool> CoversEveryoneAsync(Guid legalEntityId, CancellationToken ct)
    {
        var covered = await authority.ResolveVisibilityAsync(
            new EmployeeAuthorityVisibilityRequest(
                currentUser.UserId, legalEntityId, PermissionCatalog.Employees.Write, IncludeSelf: true,
                EmployeeAuthorityPurpose.TimeTrackingRead), ct);
        // One visible person is at most the caller, who may not set their own hours.
        if (covered.EmployeeIds.Count < 2)
            return false;
        var ids = covered.EmployeeIds.ToHashSet();
        var people = await shifts.ListPeopleAsync(currentUser.TenantId, legalEntityId, employeeIds: null, ct);
        return people.Count > 1 && people.All(p => ids.Contains(p.Id));
    }

    private async Task<Result<ShiftCompany>> LoadAsync(
        Guid legalEntityId, bool canManage, IReadOnlySet<Guid>? visible, CancellationToken ct)
    {
        var legalEntity = await legalEntities.GetByIdForTenantAsync(currentUser.TenantId, legalEntityId, ct);
        return legalEntity is null
            ? Result<ShiftCompany>.NotFound("Company not found.")
            : Result<ShiftCompany>.Success(new ShiftCompany(
                legalEntity, AttendanceScheduleResolver.LocalClock(legalEntity, clock.UtcNow).WorkDate, canManage, visible));
    }
}

using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.OrgStructure.RepositoryInterfaces;
using ONEVO.Application.Features.TimeAttendance.Services;
using ONEVO.Domain.Common;
using ONEVO.Domain.Features.TimeAttendance.Entities;

namespace ONEVO.Application.Features.TimeAttendance.Exemptions;

/// <summary>
/// Keeps clock_in_exemptions in step with the employees' work modes. Only stages changes: the caller's own
/// SaveChanges commits them together with the work mode change that caused them.
/// </summary>
public interface IClockInExemptionService
{
    /// <summary>A new hire on a work mode without clock-in is exempt from their first day.</summary>
    Task StartForNewEmployeeAsync(
        Guid tenantId, Guid employeeId, Guid? workModeId, DateOnly hireDate, Guid actingUserId, CancellationToken ct);

    /// <summary>Applies one employee's new work mode (null = none, which requires clock-in).</summary>
    Task ApplyWorkModeAsync(
        Guid tenantId, Guid employeeId, Guid? legalEntityId, WorkMode? workMode, Guid actingUserId, CancellationToken ct);

    /// <summary>Applies a work mode's changed ClockInRequired to everyone on that mode.</summary>
    Task ApplyToWorkModeEmployeesAsync(WorkMode workMode, Guid actingUserId, CancellationToken ct);
}

public sealed class ClockInExemptionService(
    IClockInExemptionRepository exemptions,
    RepositoryInterfaces.IWorkModeRepository workModes,
    ILegalEntityRepository legalEntities,
    IDateTimeProvider clock) : IClockInExemptionService
{
    public async Task StartForNewEmployeeAsync(
        Guid tenantId, Guid employeeId, Guid? workModeId, DateOnly hireDate, Guid actingUserId, CancellationToken ct)
    {
        if (workModeId is Guid id && await workModes.GetByIdAsync(tenantId, id, ct) is { ClockInRequired: false })
            exemptions.Add(NewExemption(tenantId, employeeId, hireDate, actingUserId));
    }

    public Task ApplyWorkModeAsync(
        Guid tenantId, Guid employeeId, Guid? legalEntityId, WorkMode? workMode, Guid actingUserId, CancellationToken ct) =>
        ApplyAsync(tenantId, legalEntityId, [employeeId], workMode?.ClockInRequired ?? true, actingUserId, ct);

    public async Task ApplyToWorkModeEmployeesAsync(WorkMode workMode, Guid actingUserId, CancellationToken ct) =>
        await ApplyAsync(
            workMode.TenantId, workMode.LegalEntityId,
            await exemptions.ListEmployeeIdsByWorkModeAsync(workMode.TenantId, workMode.Id, ct),
            workMode.ClockInRequired, actingUserId, ct);

    private async Task ApplyAsync(
        Guid tenantId, Guid? legalEntityId, IReadOnlyCollection<Guid> employeeIds, bool clockInRequired,
        Guid actingUserId, CancellationToken ct)
    {
        if (employeeIds.Count == 0)
            return;

        var today = await LocalTodayAsync(tenantId, legalEntityId, ct);
        var latestByEmployee = await exemptions.GetLatestTrackedAsync(tenantId, employeeIds, ct);
        foreach (var employeeId in employeeIds)
        {
            var latest = latestByEmployee.GetValueOrDefault(employeeId);
            if (clockInRequired)
            {
                if (latest is not { EndsOn: null })
                    continue;
                if (latest.StartsOn > today)
                {
                    exemptions.Remove(latest);
                    continue;
                }
                // Today stays exempt: the change can come after the start of the working day, and must not turn
                // the hours before it into a late arrival or an absence.
                latest.EndsOn = today;
                latest.UpdatedAt = clock.UtcNow;
            }
            else if (latest is null || latest.EndsOn < today)
            {
                exemptions.Add(NewExemption(tenantId, employeeId, today, actingUserId));
            }
            else if (latest.EndsOn is not null)
            {
                latest.EndsOn = null;
                latest.UpdatedAt = clock.UtcNow;
            }
        }
    }

    private async Task<DateOnly> LocalTodayAsync(Guid tenantId, Guid? legalEntityId, CancellationToken ct)
    {
        var legalEntity = legalEntityId is Guid id ? await legalEntities.GetByIdForTenantAsync(tenantId, id, ct) : null;
        return legalEntity is null ? clock.Today : AttendanceScheduleResolver.LocalClock(legalEntity, clock.UtcNow).WorkDate;
    }

    private ClockInExemption NewExemption(Guid tenantId, Guid employeeId, DateOnly startsOn, Guid actingUserId) => new()
    {
        Id = SequentialGuid.NewId(),
        TenantId = tenantId,
        EmployeeId = employeeId,
        StartsOn = startsOn,
        CreatedByUserId = actingUserId,
        CreatedAt = clock.UtcNow,
    };
}

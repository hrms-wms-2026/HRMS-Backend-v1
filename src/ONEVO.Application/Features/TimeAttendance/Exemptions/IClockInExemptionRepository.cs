using ONEVO.Domain.Features.TimeAttendance.Entities;

namespace ONEVO.Application.Features.TimeAttendance.Exemptions;

public interface IClockInExemptionRepository
{
    /// <summary>Every exemption overlapping the range for these employees, in one query.</summary>
    Task<ClockInExemptionLookup> LoadAsync(
        Guid tenantId, IReadOnlyCollection<Guid> employeeIds, DateOnly from, DateOnly to, CancellationToken ct);

    /// <summary>Each employee's most recent exemption, tracked for changes.</summary>
    Task<IReadOnlyDictionary<Guid, ClockInExemption>> GetLatestTrackedAsync(
        Guid tenantId, IReadOnlyCollection<Guid> employeeIds, CancellationToken ct);

    Task<IReadOnlyList<Guid>> ListEmployeeIdsByWorkModeAsync(Guid tenantId, Guid workModeId, CancellationToken ct);

    void Add(ClockInExemption exemption);

    void Remove(ClockInExemption exemption);
}

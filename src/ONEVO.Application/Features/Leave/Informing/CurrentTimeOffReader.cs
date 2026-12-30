using ONEVO.Application.Features.Leave.Request.RepositoryInterfaces;
using ONEVO.Application.Features.OrgStructure.RepositoryInterfaces;
using ONEVO.Application.Features.TimeAttendance.Services;

namespace ONEVO.Application.Features.Leave.Informing;

public interface ICurrentTimeOffReader
{
    /// <summary>The employees of one company who are on time off right now, each with their last day away. Only the date:
    /// everyone who can open the employee list sees it, so the kind of time off must never be added here.</summary>
    Task<IReadOnlyDictionary<Guid, DateOnly>> ListLastDaysAsync(
        Guid tenantId, Guid legalEntityId, IReadOnlyCollection<Guid> employeeIds, DateTimeOffset now, CancellationToken ct = default);
}

public sealed class CurrentTimeOffReader(ILeaveRequestReadRepository requests, ILegalEntityRepository legalEntities) : ICurrentTimeOffReader
{
    public async Task<IReadOnlyDictionary<Guid, DateOnly>> ListLastDaysAsync(
        Guid tenantId, Guid legalEntityId, IReadOnlyCollection<Guid> employeeIds, DateTimeOffset now, CancellationToken ct = default)
    {
        // The queries match whole UTC days; the exact start and end are compared below.
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var approved = await requests.ListApprovedCoveringAsync(tenantId, employeeIds, today, today, ct);
        var partlyCancelled = await requests.ListPartiallyCancelledCoveringAsync(tenantId, employeeIds, today, today, ct);
        var current = approved.Concat(partlyCancelled).Where(r => r.StartAt <= now && r.EndAt > now).ToList();
        if (current.Count == 0)
            return new Dictionary<Guid, DateOnly>();

        var company = await legalEntities.GetByIdForTenantAsync(tenantId, legalEntityId, ct);
        var zone = AttendancePeriodCalculator.ResolveTimezone(company?.Timezone);
        var localToday = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        return current
            .Select(r => (r.EmployeeId, Last: TimeOffPeriod.LastDay(r, zone)))
            .Where(r => r.Last >= localToday)
            .GroupBy(r => r.EmployeeId)
            .ToDictionary(g => g.Key, g => g.Max(r => r.Last));
    }
}

using ONEVO.Application.Features.TimeAttendance.Schedules;
using ONEVO.Application.Features.TimeAttendance.Shifts;
using ONEVO.Domain.Features.TimeAttendance.Entities;

namespace ONEVO.Tests.Unit.Features.TimeAttendance.Shifts;

/// <summary>Keeps rows in lists and applies staged changes on save, so a test can check that nothing is written when a
/// request is refused.</summary>
internal sealed class InMemoryShiftStore : IShiftRepository, IEmployeeWorkScheduleRepository
{
    private readonly List<Action> _staged = [];
    public Dictionary<Guid, Shift> Shifts { get; } = [];
    public Dictionary<Guid, ShiftTime> Times { get; } = [];
    public Dictionary<Guid, EmployeeWorkSchedule> Versions { get; } = [];
    public Dictionary<Guid, EmployeeShiftOverride> Overrides { get; } = [];
    public List<ShiftAssignmentChange> Changes { get; } = [];
    public Dictionary<Guid, List<ShiftPerson>> People { get; } = [];
    public List<Guid> Locks { get; } = [];
    public int Saves { get; private set; }

    public ShiftDefinition Put(ShiftDefinition shift)
    {
        Shifts[shift.Shift.Id] = shift.Shift;
        foreach (var t in shift.Times)
            Times[t.Id] = t;
        return shift;
    }

    public void Put(EmployeeWorkSchedule v) => Versions[v.Id] = v;
    public void Put(EmployeeShiftOverride o) => Overrides[o.Id] = o;

    public Task<IReadOnlyList<ShiftDefinition>> ListAsync(Guid tenantId, Guid legalEntityId, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<ShiftDefinition>>(Shifts.Values.Where(s => s.LegalEntityId == legalEntityId).Select(Define).ToList());

    public Task<Dictionary<Guid, ShiftDefinition>> ListDefinitionsAsync(Guid tenantId, IReadOnlyCollection<Guid> shiftIds, CancellationToken ct) =>
        Task.FromResult(shiftIds.ToDictionary(id => id, id => Define(Shifts[id])));

    private ShiftDefinition Define(Shift s) => new(
        new Shift { Id = s.Id, TenantId = s.TenantId, LegalEntityId = s.LegalEntityId, Name = s.Name, Colour = s.Colour, IsActive = s.IsActive },
        Times.Values.Where(t => t.ShiftId == s.Id));

    public Task<IReadOnlyList<EmployeeShiftOverride>> ListOverridesAsync(Guid tenantId, IReadOnlyCollection<Guid> ids, DateOnly upTo, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<EmployeeShiftOverride>>(Overrides.Values.Where(o => ids.Contains(o.EmployeeId) && o.StartsOn <= upTo).ToList());

    public Task<IReadOnlyList<EmployeeWorkSchedule>> ListForEmployeesAsync(Guid tenantId, IReadOnlyCollection<Guid> ids, DateOnly upTo, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<EmployeeWorkSchedule>>(Versions.Values.Where(v => ids.Contains(v.EmployeeId) && v.EffectiveFrom <= upTo).ToList());

    public Task<IReadOnlyList<ShiftPerson>> ListPeopleAsync(Guid tenantId, Guid legalEntityId, IReadOnlyCollection<Guid>? ids, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<ShiftPerson>>(
            People.GetValueOrDefault(legalEntityId, []).Where(p => ids is null || ids.Contains(p.Id)).OrderBy(p => p.Name).ToList());

    public Task<IReadOnlyDictionary<Guid, IReadOnlySet<Guid>>> ListEmployeesOnShiftsAsync(Guid tenantId, IReadOnlyCollection<Guid> shiftIds, DateOnly from, CancellationToken ct) =>
        Task.FromResult<IReadOnlyDictionary<Guid, IReadOnlySet<Guid>>>(shiftIds.ToDictionary(id => id, id => (IReadOnlySet<Guid>)
            Versions.Values.Where(v => v.ShiftId == id).Select(v => v.EmployeeId)
                .Concat(Overrides.Values.Where(o => o.ShiftId == id && o.EndsOn >= from).Select(o => o.EmployeeId)).ToHashSet()));

    public Task<bool> IsOnShiftAsync(Guid tenantId, Guid employeeId, DateOnly from, CancellationToken ct) =>
        Task.FromResult(Versions.Values.Any(v => v.EmployeeId == employeeId && v.ShiftId != null));

    public Task<IReadOnlyList<ShiftHistoryRow>> ListChangesAsync(Guid tenantId, Guid employeeId, int take, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<ShiftHistoryRow>>(Changes.Where(c => c.EmployeeId == employeeId).Select(c => new ShiftHistoryRow(c, "HR")).ToList());

    public Task LockAsync(Guid legalEntityId, CancellationToken ct)
    {
        Locks.Add(legalEntityId);
        return Task.CompletedTask;
    }

    public void Add(Shift x) => _staged.Add(() => Shifts.Add(x.Id, x));
    public void Update(Shift x) => _staged.Add(() => Shifts[x.Id] = x);
    public void Add(ShiftTime x) => _staged.Add(() => Times.Add(x.Id, x));
    public void Update(ShiftTime x) => _staged.Add(() => Times[x.Id] = x);
    public void Remove(ShiftTime x) => _staged.Add(() => Times.Remove(x.Id));
    public void Add(EmployeeWorkSchedule x) => _staged.Add(() => Versions.Add(x.Id, x));
    public void Update(EmployeeWorkSchedule x) => _staged.Add(() => Versions[x.Id] = x);
    public void Remove(EmployeeWorkSchedule x) => _staged.Add(() => Versions.Remove(x.Id));
    public void Add(EmployeeShiftOverride x) => _staged.Add(() => Overrides.Add(x.Id, x));
    public void Update(EmployeeShiftOverride x) => _staged.Add(() => Overrides[x.Id] = x);
    public void Remove(EmployeeShiftOverride x) => _staged.Add(() => Overrides.Remove(x.Id));
    public void Add(ShiftAssignmentChange x) => _staged.Add(() => Changes.Add(x));

    public Task<int> SaveChangesAsync(CancellationToken ct)
    {
        _staged.ForEach(a => a());
        _staged.Clear();
        Saves++;
        return Task.FromResult(1);
    }

    public Task<IReadOnlyList<EmployeeWorkSchedule>> ListForEmployeeAsync(Guid tenantId, Guid employeeId, CancellationToken ct) =>
        ListForEmployeesAsync(tenantId, [employeeId], DateOnly.MaxValue, ct);

    public Task<EmployeeWorkSchedule?> GetByIdAsync(Guid tenantId, Guid employeeId, Guid id, CancellationToken ct) =>
        Task.FromResult(Versions.GetValueOrDefault(id));

    public Task<bool> ExistsOnDateAsync(Guid tenantId, Guid employeeId, DateOnly date, Guid? exceptId, CancellationToken ct) =>
        Task.FromResult(Versions.Values.Any(v => v.EmployeeId == employeeId && v.EffectiveFrom == date && v.Id != exceptId));
}

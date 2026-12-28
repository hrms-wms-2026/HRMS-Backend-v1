using ONEVO.Domain.Features.TimeAttendance.Entities;

namespace ONEVO.Application.Features.TimeAttendance.Exemptions;

/// <summary>Answers "did this employee have to clock in on this date?" from rows loaded once.</summary>
public sealed class ClockInExemptionLookup(IEnumerable<ClockInExemption> exemptions)
{
    public static readonly ClockInExemptionLookup Empty = new([]);

    private readonly ILookup<Guid, ClockInExemption> _byEmployee = exemptions.ToLookup(x => x.EmployeeId);

    public bool IsExempt(Guid employeeId, DateOnly date) => _byEmployee[employeeId].Any(x => x.Covers(date));
}

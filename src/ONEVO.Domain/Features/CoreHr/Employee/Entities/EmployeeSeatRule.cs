using System.Linq.Expressions;
using ONEVO.Domain.Lookups;

namespace ONEVO.Domain.Features.CoreHr.Entities;

/// <summary>
/// Which employees use a paid seat. Only a completed exit gives the seat back, so somebody on leave,
/// suspended or still working through offboarding keeps it. Every seat count must use this rule.
/// </summary>
public static class EmployeeSeatRule
{
    public static readonly Expression<Func<Employee, bool>> UsesSeat = employee =>
        employee.EmploymentStatusId != EmploymentStatusIds.Terminated
        && employee.EmploymentStatusId != EmploymentStatusIds.Resigned;
}

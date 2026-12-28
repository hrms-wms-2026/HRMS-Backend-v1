using ONEVO.Domain.Features.Leave.Blackout.Entities;

namespace ONEVO.Application.Features.Leave.Blackout.Helpers;

/// <summary>Pure rules for company blackout days (MTG-12): date overlap, scope (DEC-134) and the warning text.</summary>
public static class LeaveBlackoutRules
{
    /// <summary>Warning code shown to the employee (preview/submit) and the approver (current warnings).</summary>
    public const string WarningCode = "company_blackout";

    /// <summary>Both ranges include their first and last day.</summary>
    public static bool Overlaps(DateOnly start, DateOnly end, DateOnly otherStart, DateOnly otherEnd)
        => start <= otherEnd && end >= otherStart;

    /// <summary>
    /// True when the blackout covers this employee and leave type. An empty list means "all". A narrowed list needs a
    /// matching id, so an employee with no department is outside a department-narrowed blackout. A null
    /// <paramref name="leaveTypeId"/> means "any leave type" (the date picker before a type is chosen).
    /// </summary>
    public static bool AppliesTo(LeaveBlackoutPeriod blackout, Guid? legalEntityId, Guid? departmentId, Guid? leaveTypeId)
        => Matches(blackout.LegalEntityIds, legalEntityId)
            && Matches(blackout.DepartmentIds, departmentId)
            && (leaveTypeId is null || Matches(blackout.LeaveTypeIds, leaveTypeId));

    /// <summary>Active blackouts that overlap the range and cover the employee and leave type, earliest first.</summary>
    public static IReadOnlyList<LeaveBlackoutPeriod> Matching(
        IEnumerable<LeaveBlackoutPeriod> blackouts,
        Guid? legalEntityId,
        Guid? departmentId,
        Guid? leaveTypeId,
        DateOnly start,
        DateOnly end)
        => blackouts
            .Where(b => b.IsActive && !b.IsDeleted
                && Overlaps(b.StartDate, b.EndDate, start, end)
                && AppliesTo(b, legalEntityId, departmentId, leaveTypeId))
            .OrderBy(b => b.StartDate)
            .ThenBy(b => b.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

    public static string EmployeeWarning(IReadOnlyList<LeaveBlackoutPeriod> matches)
        => $"These dates fall in a blackout period: {Describe(matches)}. Your approver may reject this request.";

    public static string ApproverWarning(IReadOnlyList<LeaveBlackoutPeriod> matches)
        => $"These dates fall in a company blackout period: {Describe(matches)}. Review before approving.";

    private static string Describe(IReadOnlyList<LeaveBlackoutPeriod> matches)
        => string.Join("; ", matches.Select(b => $"{b.Name} ({b.StartDate:yyyy-MM-dd} to {b.EndDate:yyyy-MM-dd})"));

    private static bool Matches(Guid[] ids, Guid? id)
        => ids.Length == 0 || (id is { } value && ids.Contains(value));
}

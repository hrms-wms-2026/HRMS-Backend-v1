namespace ONEVO.Application.Features.Leave.Entitlement.Helpers;

public static class LeaveEntitlementMessages
{
    public const string DuplicateEmployeeTypeYear =
        "Cannot duplicate the same employee, time off type, and year.";

    public const string NoPolicyAssigned =
        "No time off policy assigned to employee legal entity";

    public const string InactiveEmployee = "Employee is inactive";

    public const string YearUnavailable = "Balance data is not available for the selected year.";

    public const string EmployeeNotFound = "Employee was not found.";

    public const string LeaveTypeNotFound = "The selected time off type no longer exists.";

    public const string EntitlementNotFound = "Time off entitlement was not found.";

    public const string NoEmployeeRecord = "No employee record is linked to the current user.";

    public static string AlreadyExists(int year) =>
        $"Entitlements already exist for {year}. Use Recalculate to update";

    public static string NegativeRemaining(decimal newEntitlementHours, decimal usedHours) =>
        $"New entitlement ({newEntitlementHours:0.#} hours) is less than already used ({usedHours:0.#} hours). Employee will show negative balance";

    public static string LegalEntityChanged(DateOnly on) =>
        $"Employee changed legal entity on {on:yyyy-MM-dd}";
}

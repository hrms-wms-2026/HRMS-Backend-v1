namespace ONEVO.Application.Features.Leave.Request.Helpers;

public static class LeaveRequestMessages
{
    public const string EmployeeNotFound = "Employee was not found.";
    public const string NoEmployeeRecord = "No employee record is linked to the current user.";
    public const string StartInPast = "Time off start date cannot be in the past";
    public const string Overlap = "You already have a pending/approved time off request overlapping these dates";
    public const string Blackout = "The selected dates fall within a blackout period. Time off requests are restricted";
    public const string NoWorkingDays = "Time off request must include at least one working day.";
    public const string CrossYear = "Time off requests that span more than one year are not supported yet.";
    public const string WorkWindowRequired = "Set work start and end in General Settings first.";
    public const string EndAtNotAfterStartAt = "Time off end must be after time off start.";
    public const string NoApprover = "No approver found in your reporting line. Please contact HR";
    public const string GenderRestricted = "This time off type is not available for the employee's gender.";
    public const string NoEntitlement = "No time off policy covers this time off type for you.";
    public const string FileNotAvailable = "A supporting document is not available for this request.";
    public const string RangeExceeded = "Time off request date range exceeds the configured maximum.";

    public static string InsufficientBalance(decimal remaining, string leaveTypeName) =>
        $"Insufficient balance. You have {remaining:0.#} hours remaining for {leaveTypeName}";

    public static string DocumentRequired(string leaveTypeName, decimal? afterHours) =>
        afterHours is { } hours
            ? $"A supporting document is required for {leaveTypeName} requests of more than {hours:0.##} hours"
            : $"A supporting document is required for {leaveTypeName} requests";

    public static string BelowMinimumHours(decimal hours) =>
        $"Time off request must be at least {hours:0.##} hours.";

    public static string AboveMaximumHours(decimal hours) =>
        $"Time off request can be at most {hours:0.##} hours.";

    public static string NoticeMissed(int noticeDays) =>
        $"This request does not meet the minimum notice period of {noticeDays} days. Your manager will be informed.";

    public static string MaxConsecutive(int limit) =>
        $"Exceeds maximum consecutive days (policy limit: {limit})";

    public static string TeamAbsence(int count) =>
        $"{count} team members already on time off during this period";
}

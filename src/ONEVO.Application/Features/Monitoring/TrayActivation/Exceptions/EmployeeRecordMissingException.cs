namespace ONEVO.Application.Features.Monitoring.TrayActivation.Exceptions;

/// <summary>Thrown by TrayEnrollmentService.IssueAsync when another device is already active and the user has
/// no employee record. A device change is approved per employee, so no request was raised: callers must not
/// say that one was sent.</summary>
public sealed class EmployeeRecordMissingException : Exception
{
    public const string ErrorCode = "employee_record_missing";
    public const string UserMessage =
        "A different device is already approved for your account, and your account has no employee record, " +
        "so no approval request was sent. Ask your HR team to add your employee record, then try again.";

    public EmployeeRecordMissingException() : base(UserMessage)
    {
    }
}

using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Domain.Features.Leave.Request.Entities;
using ONEVO.Domain.Lookups;

namespace ONEVO.Application.Features.Leave.Informing;

public enum TimeOffChange
{
    /// <summary>Approved again after an undo or a changed decision, maybe on other dates.</summary>
    Confirmed,
    /// <summary>Cancelled, or the approval was changed to a rejection.</summary>
    Cancelled,
    /// <summary>Cancelled from a date on.</summary>
    Shortened,
    /// <summary>The approval was undone, so it is being decided again.</summary>
    Unconfirmed,
}

public interface ITimeOffInformNotifier
{
    /// <summary>What colleagues read: the person and when, never the kind of time off, its reason or its documents.</summary>
    Task<string> AwayMessageAsync(LeaveRequest request, Employee employee, CancellationToken ct);

    /// <summary>Tells the picked people. Staged in the caller's save.</summary>
    Task InformAsync(LeaveRequest request, Employee employee, IReadOnlyCollection<Employee> recipients, Employee informedBy, string? note, CancellationToken ct);

    /// <summary>Tells everyone who was told before that it changed. Staged in the caller's save; does nothing when nobody
    /// was told or the time off is over.</summary>
    Task TellAboutChangeAsync(LeaveRequest request, Employee employee, TimeOffChange change, CancellationToken ct);
}

public sealed class TimeOffInformNotifier(
    ILeaveInformedPeopleRepository informed, IEmployeeRepository employees, TimeOffPeriodReader periods,
    INotificationDispatcher notifications, ICurrentUser currentUser, IDateTimeProvider clock) : ITimeOffInformNotifier
{
    public const string InformedTemplate = "time_off_informed";
    public const string ChangedTemplate = "time_off_informed_changed";

    public async Task<string> AwayMessageAsync(LeaveRequest request, Employee employee, CancellationToken ct)
        => Away(Name(employee), await periods.ReadAsync(request, employee, ct));

    public async Task InformAsync(
        LeaveRequest request, Employee employee, IReadOnlyCollection<Employee> recipients, Employee informedBy, string? note, CancellationToken ct)
    {
        var message = await AwayMessageAsync(request, employee, ct);
        if (!string.IsNullOrWhiteSpace(note))
            message += $" Note from {Name(informedBy)}: {note.Trim()}";
        await SendAsync(request, employee, recipients, InformedTemplate, message, ct);
    }

    public async Task TellAboutChangeAsync(LeaveRequest request, Employee employee, TimeOffChange change, CancellationToken ct)
    {
        if (request.EndAt <= clock.UtcNow)
            return;
        var told = await informed.ListAsync(request.TenantId, request.Id, ct);
        if (told.Count == 0)
            return;
        var people = await employees.ListByIdsAsync(request.TenantId, told.Select(t => t.EmployeeId).Distinct().ToList(), ct);
        // Whoever made the change already knows.
        var recipients = people.Values.Where(p => CanReceive(p) && p.UserId != currentUser.UserId).ToList();
        if (recipients.Count == 0)
            return;

        var name = Name(employee);
        var period = await periods.ReadAsync(request, employee, ct);
        var message = change switch
        {
            TimeOffChange.Confirmed => Away(name, period),
            TimeOffChange.Cancelled => $"{name} will not be away {period.Text} after all.",
            TimeOffChange.Shortened => $"{name} {(period.HasStarted ? "is now" : "will now be")} away only until {TimeOffPeriod.Day(period.To, clock.UtcNow)}.",
            _ => $"{name}'s time off {period.Text} is not confirmed any more. You will be told if it is approved again.",
        };
        await SendAsync(request, employee, recipients, ChangedTemplate, message, ct);
    }

    /// <summary>Someone who still works here and has an account to receive a notification.</summary>
    public static bool CanReceive(Employee person) => person.UserId != Guid.Empty
        && person.EmploymentStatusId is EmploymentStatusIds.Active or EmploymentStatusIds.OnLeave or EmploymentStatusIds.Offboarding;

    public static string Name(Employee person) => $"{person.FirstName} {person.LastName}".Trim();

    private static string Away(string name, TimeOffPeriod period) => $"{name} {(period.HasStarted ? "is" : "will be")} away {period.Text}.";

    // No related entity: colleagues cannot open the request, so the notification must not link to it.
    private async Task SendAsync(
        LeaveRequest request, Employee employee, IEnumerable<Employee> recipients, string template, string message, CancellationToken ct)
    {
        var placeholders = new Dictionary<string, string> { ["employeeName"] = Name(employee), ["message"] = message };
        foreach (var userId in recipients.Select(r => r.UserId).Distinct())
            await notifications.SendTemplatedAsync(request.TenantId, userId, template, placeholders, null, null, ct);
    }
}

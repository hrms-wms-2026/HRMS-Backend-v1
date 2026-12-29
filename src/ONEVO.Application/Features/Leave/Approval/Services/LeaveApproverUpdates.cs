using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Inbox.Contracts;
using ONEVO.Application.Features.Inbox.Services;
using ONEVO.Application.Features.Leave.Approval.RepositoryInterfaces;
using ONEVO.Application.Features.SharedPlatform.Notifications.Catalog;
using ONEVO.Application.Features.SharedPlatform.Notifications.Realtime;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Domain.Features.Leave.Common;
using ONEVO.Domain.Features.Leave.Request.Entities;

namespace ONEVO.Application.Features.Leave.Approval.Services;

/// <summary>
/// Keeps every approver of a request up to date, whichever screen the decision came from. Everything is staged:
/// call it before the module's SaveChangesAsync.
/// </summary>
public interface ILeaveApproverUpdates
{
    /// <summary>The "your approval is needed" bell for one approver.</summary>
    Task AskAsync(
        LeaveApprovalState state, Guid approverEmployeeId, CancellationToken ct,
        string template = LeaveApproverUpdates.NextApprovalTemplate, bool skipCurrentUser = false);

    /// <summary>Open screens of everyone on the request refresh. Once the request is final, the other approvers' "your
    /// approval is needed" bells say who settled it and are marked read; nobody gets a new notification for that.</summary>
    Task ChangedAsync(
        LeaveRequest request, Employee employee, string leaveTypeName, IReadOnlyList<LeaveRequestApprover> approvers,
        Guid actorEmployeeId, CancellationToken ct);
}

public sealed class LeaveApproverUpdates : ILeaveApproverUpdates
{
    public const string NextApprovalTemplate = "leave_request_next_approval_required";
    private static readonly string[] AskTemplates = [NextApprovalTemplate, NotificationEventCatalog.LeaveRequestSubmittedEventKey];
    private static readonly string RelatedType = InboxNotificationNavigation.RelatedEntityType("leave", "request");

    private readonly INotificationDispatcher _dispatcher;
    private readonly INotificationRepository _notifications;
    private readonly IOutboxWriter _outbox;
    private readonly IInboxChangeNotifier _inbox;
    private readonly IEmployeeRepository _employees;
    private readonly ICurrentUser _currentUser;
    private readonly IDateTimeProvider _clock;

    public LeaveApproverUpdates(
        INotificationDispatcher dispatcher, INotificationRepository notifications, IOutboxWriter outbox, IInboxChangeNotifier inbox,
        IEmployeeRepository employees, ICurrentUser currentUser, IDateTimeProvider clock)
    {
        _dispatcher = dispatcher;
        _notifications = notifications;
        _outbox = outbox;
        _inbox = inbox;
        _employees = employees;
        _currentUser = currentUser;
        _clock = clock;
    }

    public async Task AskAsync(
        LeaveApprovalState state, Guid approverEmployeeId, CancellationToken ct, string template = NextApprovalTemplate, bool skipCurrentUser = false)
    {
        var tenantId = _currentUser.TenantId;
        var approver = await _employees.GetByIdAsync(tenantId, approverEmployeeId, ct);
        if (approver is null || approver.UserId == Guid.Empty || (skipCurrentUser && approver.UserId == _currentUser.UserId))
            return;
        await _dispatcher.SendTemplatedAsync(
            tenantId, approver.UserId, template,
            new Dictionary<string, string>
            {
                ["employeeName"] = Name(state.Employee),
                ["leaveTypeName"] = state.LeaveTypeName,
                ["startDate"] = state.Request.StartAt.ToString("yyyy-MM-dd"),
                ["endDate"] = state.Request.EndAt.ToString("yyyy-MM-dd")
            },
            RelatedType, state.Request.Id, ct);
    }

    public async Task ChangedAsync(
        LeaveRequest request, Employee employee, string leaveTypeName, IReadOnlyList<LeaveRequestApprover> approvers,
        Guid actorEmployeeId, CancellationToken ct)
    {
        var tenantId = _currentUser.TenantId;
        await _inbox.EnqueueAsync(
            tenantId, approvers.Select(a => a.ApproverEmployeeId).Append(request.EmployeeId), InboxRefs.LeaveRequest(request.Id), ct);

        var verb = request.Status switch
        {
            LeaveRequestStatuses.Approved => "Approved",
            LeaveRequestStatuses.Rejected => "Rejected",
            LeaveRequestStatuses.Cancelled => "Cancelled",
            _ => null,
        };
        var others = approvers.Select(a => a.ApproverEmployeeId).Where(id => id != actorEmployeeId).Distinct().ToList();
        if (verb is null || others.Count == 0)
            return;

        var people = await _employees.ListByIdsAsync(tenantId, [.. others, actorEmployeeId], ct);
        var userIds = others.Where(people.ContainsKey).Select(id => people[id].UserId).Where(id => id != Guid.Empty).ToList();
        if (userIds.Count == 0)
            return;
        var bells = await _notifications.ListTrackedForItemAsync(tenantId, userIds, AskTemplates, RelatedType, request.Id, ct);
        var title = people.TryGetValue(actorEmployeeId, out var actor) ? $"{verb} by {Name(actor)}" : verb;
        var body = $"{Name(employee)}'s {leaveTypeName}, {request.StartAt:yyyy-MM-dd} to {request.EndAt:yyyy-MM-dd}. No action needed.";
        foreach (var bell in bells)
        {
            bell.Title = title;
            bell.Body = body;
            if (!bell.IsRead)
            {
                bell.IsRead = true;
                bell.ReadAt = _clock.UtcNow;
            }
            // The web bell refreshes its unread count on this; it shows no pop-up for it.
            await _outbox.EnqueueNotificationRealtimeAsync(bell, ct);
        }
    }

    private static string Name(Employee employee) => $"{employee.FirstName} {employee.LastName}".Trim();
}

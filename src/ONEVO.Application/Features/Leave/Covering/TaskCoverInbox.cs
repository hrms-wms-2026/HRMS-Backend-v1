using System.Text.Json;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Inbox.Contracts;
using ONEVO.Application.Features.Leave.Informing;
using ONEVO.Application.Features.WorkManagement.Tasks.Services;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Domain.Features.Leave.Request.Entities;

namespace ONEVO.Application.Features.Leave.Covering;

/// <summary>A cover request in the Inbox: ("time_off_cover", "cover", coverId). Its own source on purpose: a time off item
/// shows the kind of time off, its reason and its documents, which the cover person must never see.</summary>
public static class TaskCoverInboxKinds
{
    public const string Source = "time_off_cover";
    public const string Cover = "cover";
    public const string Accept = "accept";
    public const string Decline = "decline";

    public static readonly InboxKindDescriptor Descriptor = new(
        Source, Cover, "Task cover", InboxCategories.Request, default, "task-cover");
}

public sealed class TaskCoverInboxSourceProvider(
    ITaskCoverRepository covers, TaskCoverService service, IEmployeeRepository employees, IUnitOfWork unitOfWork, IDateTimeProvider clock,
    ITaskCoverReader reader)
    : IInboxSourceProvider
{
    private const int HistoryDays = 90;
    private const string UnknownAction = "This action is not available for this item.";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public string Source => TaskCoverInboxKinds.Source;
    public string Label => "Task cover";

    public async Task<InboxSourceCounts> CountAsync(Guid tenantId, Guid callerEmployeeId, CancellationToken ct)
    {
        var count = await covers.CountWaitingAsync(tenantId, callerEmployeeId, ct);
        return new InboxSourceCounts(count, 0, count == 0
            ? new Dictionary<string, int>()
            : new Dictionary<string, int> { [TaskCoverInboxKinds.Cover] = count });
    }

    public async Task<IReadOnlyList<InboxItem>> ListAsync(Guid tenantId, InboxQuery query, Guid callerEmployeeId, CancellationToken ct)
    {
        if (query.Category is { Count: > 0 } categories && !categories.Contains(InboxCategories.Request))
            return [];
        var rows = await covers.ListAskedAsync(tenantId, callerEmployeeId, clock.UtcNow.AddDays(-HistoryDays), ct);
        if (rows.Count == 0)
            return [];
        var people = await employees.ListByIdsAsync(tenantId, rows.Select(r => r.Request.EmployeeId).Distinct().ToList(), ct);
        return rows.Select(row => Item(row, people.GetValueOrDefault(row.Request.EmployeeId))).ToList();
    }

    public async Task<InboxItemDetail?> GetDetailAsync(Guid tenantId, string kind, Guid id, Guid callerEmployeeId, CancellationToken ct)
    {
        if (kind != TaskCoverInboxKinds.Cover || await covers.GetAsync(tenantId, id, ct) is not { } row
            || (row.Cover.CoverEmployeeId != callerEmployeeId && row.Request.EmployeeId != callerEmployeeId))
            return null;
        var away = (await employees.ListByIdsAsync(tenantId, [row.Request.EmployeeId], ct)).GetValueOrDefault(row.Request.EmployeeId);
        // The person who is away may look at what they asked, but only the person asked can answer.
        var item = Item(row, away);
        if (row.Cover.CoverEmployeeId != callerEmployeeId)
            item = item with { AvailableActions = [], Direction = InboxDirections.Sent };
        var steps = new List<InboxStep>
        {
            new("asked", "Asked", item.RequestedBy, row.Cover.CreatedAt, InboxStepStates.Done, null),
            new("answer", StatusLabel(row.Cover.Status), null, row.Cover.AnsweredAt,
                row.Cover.Status == LeaveTaskCoverStatuses.Pending ? InboxStepStates.Current : InboxStepStates.Done, row.Cover.DeclineReason),
        };
        // The cover person works on the tasks from here, on the days the cover is on: they may have no other way in.
        var open = row.Cover.CoverEmployeeId == callerEmployeeId && row.Cover.Status == LeaveTaskCoverStatuses.Accepted
            ? await reader.ListCoveredTaskIdsAsync(tenantId, callerEmployeeId, ct)
            : new HashSet<Guid>();
        var extra = JsonSerializer.Serialize(new
        {
            fromDate = row.Cover.FromDate, toDate = row.Cover.ToDate,
            tasks = row.Tasks.Select(t => new { t.TaskId, t.ShortId, t.Title, t.DueDate, t.ProjectId, t.ProjectName, CanOpen = open.Contains(t.TaskId) }),
        }, Json);
        return new InboxItemDetail(item, steps, item.Subtitle, [], null, null, null, null, extra);
    }

    public Task<IReadOnlyList<InboxFilterField>> GetFilterFieldsAsync(Guid tenantId, Guid callerEmployeeId, CancellationToken ct)
        => Task.FromResult<IReadOnlyList<InboxFilterField>>([]);

    public async Task<Result<InboxActionResult>> ExecuteActionAsync(
        Guid tenantId, string kind, Guid id, string action, JsonElement? body, Guid callerEmployeeId, CancellationToken ct)
    {
        if (kind != TaskCoverInboxKinds.Cover || action is not (TaskCoverInboxKinds.Accept or TaskCoverInboxKinds.Decline))
            return Result<InboxActionResult>.UnprocessableEntity(UnknownAction);
        var comment = body is { ValueKind: JsonValueKind.Object } json && json.TryGetProperty("comment", out var value)
            && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        if (comment?.Trim().Length > LeaveTaskCover.MaxDeclineReasonLength)
            return Result<InboxActionResult>.UnprocessableEntity($"Keep the reason under {LeaveTaskCover.MaxDeclineReasonLength} characters.");

        var answered = await service.AnswerAsync(tenantId, id, callerEmployeeId, action == TaskCoverInboxKinds.Accept, comment, ct);
        if (!answered.IsSuccess)
            return Result<InboxActionResult>.Failure(answered.Error!, answered.StatusCode ?? 400);
        await unitOfWork.SaveChangesAsync(ct);
        return Result<InboxActionResult>.Success(new InboxActionResult([callerEmployeeId, answered.Value!.Request.EmployeeId]));
    }

    private InboxItem Item(TaskCoverRow row, Employee? away)
    {
        var name = away is null ? "Employee" : TimeOffInformNotifier.Name(away);
        var waiting = row.Cover.Status == LeaveTaskCoverStatuses.Pending && service.IsWanted(row.Request);
        return new InboxItem(
            Source, TaskCoverInboxKinds.Cover, row.Cover.Id, InboxCategories.Request, "Task cover",
            $"Cover for {name}", $"{TaskCoverService.Count(row.Tasks.Count)} · {service.Days(row.Cover)}",
            row.Cover.Status, InboxDirections.Received, null, "legal_entity", away?.LegalEntityId, null,
            new InboxPerson(row.Request.EmployeeId, name), new InboxPerson(row.Cover.CoverEmployeeId, string.Empty),
            row.Cover.CreatedAt, row.Cover.AnsweredAt ?? row.Cover.CreatedAt,
            waiting
                ?
                [
                    new InboxAction(TaskCoverInboxKinds.Accept, "Accept", "primary", NeedsComment: false, NeedsPayload: false),
                    new InboxAction(TaskCoverInboxKinds.Decline, "Decline", "danger", NeedsComment: false, NeedsPayload: false),
                ]
                : [],
            0, waiting, new Dictionary<string, IReadOnlyList<string>> { ["employee"] = [row.Request.EmployeeId.ToString()] });
    }

    private static string StatusLabel(string status) => status switch
    {
        LeaveTaskCoverStatuses.Accepted => "Accepted",
        LeaveTaskCoverStatuses.Declined => "Declined",
        LeaveTaskCoverStatuses.Closed => "Not needed any more",
        _ => "Waiting for your answer",
    };
}

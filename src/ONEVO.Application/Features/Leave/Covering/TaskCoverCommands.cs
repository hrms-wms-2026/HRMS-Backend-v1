using FluentValidation;
using MediatR;
using ONEVO.Application.Common.Authorization;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Inbox.Contracts;
using ONEVO.Application.Features.Inbox.Services;
using ONEVO.Application.Features.Leave.Approval.RepositoryInterfaces;
using ONEVO.Application.Features.Leave.Informing;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Domain.Features.Leave.Common;
using ONEVO.Domain.Features.Leave.Request.Entities;

namespace ONEVO.Application.Features.Leave.Covering;

public sealed record CoverableTaskResponse(Guid TaskId, string ShortId, string Title, DateOnly DueDate, string ProjectName);

/// <summary>A cover the caller took on for someone else, on days they now want off. The dates are the days still to hand
/// over, and <paramref name="Away"/> the people who are away on them.</summary>
public sealed record CoveringForResponse(
    Guid CoverId, Guid EmployeeId, string EmployeeName, DateOnly FromDate, DateOnly ToDate, int TaskCount, bool Accepted,
    IReadOnlyList<CoverPersonResponse> Away);

/// <summary>What the time off form needs: the tasks to cover, the covers the caller gives up, and who can't be picked:
/// people who are away (listed as such) and the caller plus anyone whose tasks they cover on these days (never listed).</summary>
public sealed record TaskCoverOptionsResponse(
    IReadOnlyList<CoverableTaskResponse> Tasks, IReadOnlyList<CoveringForResponse> Covering, IReadOnlyList<CoverPersonResponse> Away,
    IReadOnlyList<Guid> HiddenEmployeeIds);

public sealed record CoverPersonResponse(Guid EmployeeId, string Name);

/// <summary><paramref name="RequestId"/> is set when cover is picked again for a request already sent.</summary>
public sealed record GetTaskCoverOptionsQuery(DateTimeOffset StartAt, DateTimeOffset EndAt, Guid? RequestId = null)
    : IRequest<Result<TaskCoverOptionsResponse>>;

/// <summary>Picks cover for tasks nobody covers yet, on a request already sent: after a no, or when HR sent it.</summary>
public sealed record ChooseTaskCoverCommand(
    Guid RequestId, IReadOnlyList<TaskCoverPick> Picks, IReadOnlyList<TaskCoverReplacement>? Replacements = null) : IRequest<Result>;

public sealed class ChooseTaskCoverCommandValidator : AbstractValidator<ChooseTaskCoverCommand>
{
    public ChooseTaskCoverCommandValidator()
    {
        RuleFor(x => x.RequestId).NotEmpty();
        RuleFor(x => x).Must(x => x.Picks.Count + (x.Replacements?.Count ?? 0) > 0).WithMessage("Pick someone to cover the tasks.");
        RuleForEach(x => x.Picks).ChildRules(pick => pick.RuleFor(p => p.TaskIds).NotEmpty());
    }
}

public sealed class TaskCoverHandler(
    ICurrentUser currentUser, IEmployeeRepository employees, ILeaveApprovalRepository approvals,
    TaskCoverService service, TimeOffPeriodReader periods, IUnitOfWork unitOfWork, IInboxChangeNotifier inbox)
    : IRequestHandler<GetTaskCoverOptionsQuery, Result<TaskCoverOptionsResponse>>, IRequestHandler<ChooseTaskCoverCommand, Result>
{
    public const string RequestNotFound = "Time off request not found.";
    public const string RequestOver = "You can only pick cover while the time off is wanted and not over yet.";

    public async Task<Result<TaskCoverOptionsResponse>> Handle(GetTaskCoverOptionsQuery query, CancellationToken ct)
    {
        var tenantId = currentUser.TenantId;
        var owner = await employees.GetByUserIdAsync(tenantId, currentUser.UserId, ct);
        if (owner is null)
            return Result<TaskCoverOptionsResponse>.NotFound("No employee record for the current user.");

        LeaveRequest request;
        if (query.RequestId is { } requestId)
        {
            var state = await approvals.GetStateAsync(tenantId, requestId, ct);
            if (state is null || state.Request.EmployeeId != owner.Id)
                return Result<TaskCoverOptionsResponse>.NotFound(RequestNotFound);
            request = state.Request;
        }
        else
        {
            if (query.EndAt <= query.StartAt || query.EndAt - query.StartAt > TimeSpan.FromDays(366))
                return Result<TaskCoverOptionsResponse>.Failure("Pick a valid period of up to a year.");
            request = new LeaveRequest { Id = Guid.Empty, TenantId = tenantId, EmployeeId = owner.Id, StartAt = query.StartAt, EndAt = query.EndAt };
        }

        var period = await periods.ReadAsync(request, owner, ct);
        var tasks = await service.UncoveredAsync(request, owner, period, ct);
        var mine = await service.GivenAsync(tenantId, owner.Id, period, ct);
        // Once the request is sent, what was not answered in time is already declined.
        var open = mine.Where(m => m.NeedsReplacement || (query.RequestId is null && m.Row.Cover.Status == LeaveTaskCoverStatuses.Pending)).ToList();
        var hidden = mine.Select(m => m.Row.Request.EmployeeId).Append(owner.Id).Distinct().ToList();
        var away = tasks.Count == 0 ? [] : (await service.AwayAsync(request, period, period.Next, period.To, ct)).Except(hidden).ToList();
        var awayFor = new Dictionary<Guid, IReadOnlyList<Guid>>();
        foreach (var given in open.Where(m => m.NeedsReplacement))
            awayFor[given.Row.Cover.Id] = (await service.AwayAsync(request, period, given, ct)).Except(hidden).ToList();
        var people = await employees.ListByIdsAsync(tenantId, hidden.Concat(away).Concat(awayFor.Values.SelectMany(ids => ids)).Distinct().ToList(), ct);
        List<CoverPersonResponse> Named(IEnumerable<Guid> ids)
            => ids.Where(people.ContainsKey).Select(id => new CoverPersonResponse(id, TimeOffInformNotifier.Name(people[id]))).OrderBy(p => p.Name).ToList();
        return Result<TaskCoverOptionsResponse>.Success(new TaskCoverOptionsResponse(
            tasks.Select(t => new CoverableTaskResponse(t.TaskId, t.ShortId, t.Title, t.DueDate, t.ProjectName)).ToList(),
            open.Select(m => new CoveringForResponse(
                m.Row.Cover.Id, m.Row.Request.EmployeeId,
                people.TryGetValue(m.Row.Request.EmployeeId, out var p) ? TimeOffInformNotifier.Name(p) : "Employee",
                m.Gaps.Count > 0 ? m.Gaps[0].From : m.From, m.Gaps.Count > 0 ? m.Gaps[^1].To : m.To,
                m.Row.Tasks.Count, m.Row.Cover.Status == LeaveTaskCoverStatuses.Accepted,
                Named(awayFor.GetValueOrDefault(m.Row.Cover.Id) ?? []))).ToList(),
            Named(away), hidden));
    }

    public async Task<Result> Handle(ChooseTaskCoverCommand command, CancellationToken ct)
    {
        var tenantId = currentUser.TenantId;
        var owner = await employees.GetByUserIdAsync(tenantId, currentUser.UserId, ct);
        var state = await approvals.GetStateAsync(tenantId, command.RequestId, ct);
        if (owner is null || state is null || state.Request.EmployeeId != owner.Id)
            return Result.NotFound(RequestNotFound);
        if (!service.IsWanted(state.Request))
            return Result.Conflict(RequestOver);

        var plan = await service.PlanAsync(state.Request, owner, new TaskCoverChoice(command.Picks, command.Replacements), required: false, ct);
        if (!plan.IsSuccess)
            return Result.Failure(plan.Error!, plan.StatusCode ?? 400);
        // Picking cover later never answers the covers this person was asked for themselves.
        await service.StageAsync(state.Request, owner, plan.Value! with { Unanswered = [] }, ct);
        await inbox.EnqueueAsync(tenantId,
            state.Approvers.Select(a => a.ApproverEmployeeId).Append(owner.Id),
            InboxRefs.LeaveRequest(state.Request.Id), ct);
        await unitOfWork.SaveChangesAsync(ct);
        return Result.Success();
    }
}

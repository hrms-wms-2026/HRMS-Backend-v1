using FluentValidation;
using MediatR;
using ONEVO.Application.Common.Authorization;
using ONEVO.Application.Common.Exceptions;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Leave.Approval.RepositoryInterfaces;
using ONEVO.Domain.Common;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Domain.Features.Leave.Common;
using ONEVO.Domain.Features.Leave.Request.Entities;

namespace ONEVO.Application.Features.Leave.Informing;

public sealed record InformPersonResponse(Guid EmployeeId, string Name);

public sealed record InformedPersonResponse(Guid EmployeeId, string Name, DateTimeOffset InformedAt);

/// <summary>What the "Let others know?" popup offers. The groups leave out the person who is away, the caller, people who
/// cannot receive a notification and people already told.</summary>
public sealed record TimeOffInformOptionsResponse(
    Guid EmployeeId, string EmployeeName, string Message, InformPersonResponse? Manager, IReadOnlyList<InformPersonResponse> Team,
    IReadOnlyList<InformPersonResponse> Department, IReadOnlyList<InformedPersonResponse> AlreadyTold);

public sealed record TimeOffInformedResponse(int ToldCount);

public sealed record GetTimeOffInformOptionsQuery(Guid RequestId) : IRequest<Result<TimeOffInformOptionsResponse>>;

/// <summary>Tells the picked people that this person is away. Information only: nothing else happens for them.</summary>
public sealed record InformOthersAboutTimeOffCommand(Guid RequestId, IReadOnlyList<Guid> EmployeeIds, string? Note)
    : IRequest<Result<TimeOffInformedResponse>>;

public sealed class InformOthersAboutTimeOffCommandValidator : AbstractValidator<InformOthersAboutTimeOffCommand>
{
    public const int MaxPeople = 500;
    public const int MaxNote = 300;

    public InformOthersAboutTimeOffCommandValidator()
    {
        RuleFor(x => x.RequestId).NotEmpty();
        RuleFor(x => x.EmployeeIds).NotEmpty().WithMessage("Pick at least one person to tell.");
        RuleFor(x => x.EmployeeIds).Must(ids => ids is null || ids.Count <= MaxPeople)
            .WithMessage($"You can tell up to {MaxPeople} people at once.");
        RuleFor(x => x.Note).MaximumLength(MaxNote);
    }
}

public static class TimeOffInformRules
{
    /// <summary>Approved (every step done), not over yet, and the caller either decided on it or manages time off.</summary>
    public static bool CanInform(LeaveApprovalState state, Guid callerEmployeeId, ICurrentUser user, DateTimeOffset now)
        => IsOpen(state.Request, now) && MayInform(state, callerEmployeeId, user);

    public static bool IsOpen(LeaveRequest request, DateTimeOffset now)
        => request.Status == LeaveRequestStatuses.Approved && request.EndAt > now;

    public static bool MayInform(LeaveApprovalState state, Guid callerEmployeeId, ICurrentUser user)
        => user.HasPermission(PermissionCatalog.Leave.Manage)
            || (user.HasPermission(PermissionCatalog.Leave.Approve) && state.Approvers.Any(a => a.ApproverEmployeeId == callerEmployeeId));
}

public sealed class InformOthersAboutTimeOffHandler(
    ICurrentUser currentUser, IEmployeeRepository employees, ILeaveApprovalRepository approvals,
    ILeaveInformedPeopleRepository informed, ITimeOffInformNotifier notifier, IDateTimeProvider clock)
    : IRequestHandler<GetTimeOffInformOptionsQuery, Result<TimeOffInformOptionsResponse>>,
      IRequestHandler<InformOthersAboutTimeOffCommand, Result<TimeOffInformedResponse>>
{
    public const string NotFound = "Time off request not found.";
    public const string NotAllowed = "Only the people who decide on this time off can tell others about it.";
    public const string NotApproved = "You can tell others once the time off is approved and while it is not over yet.";
    public const string NobodyLeft = "Everyone you picked already knows, or can't receive notifications.";
    public const string JustTold = "Someone else just told some of these people. Open this again to see who still needs to know.";

    public async Task<Result<TimeOffInformOptionsResponse>> Handle(GetTimeOffInformOptionsQuery query, CancellationToken ct)
    {
        var (access, refusal) = await OpenAsync(query.RequestId, ct);
        if (access is null)
            return Result<TimeOffInformOptionsResponse>.Failure(refusal!.Error!, refusal.StatusCode ?? 400);
        var (state, caller) = access.Value;
        var tenantId = currentUser.TenantId;
        var employee = state.Employee;

        var told = await informed.ListAsync(tenantId, state.Request.Id, ct);
        var skip = told.Select(t => t.EmployeeId).Append(employee.Id).Append(caller.Id).ToHashSet();

        Guid? managerId = (await employees.ListAncestorChainEmployeeIdsAsync(tenantId, employee.Id, ct)).Cast<Guid?>().FirstOrDefault();
        // Their team: whoever shares their manager, and whoever reports to them.
        var teamIds = await employees.ListDirectReportEmployeeIdsAsync(
            tenantId, managerId is { } m ? [m, employee.Id] : [employee.Id], ct);
        var people = await employees.ListByIdsAsync(
            tenantId, teamIds.Concat(told.Select(t => t.EmployeeId)).Concat(managerId is { } id ? [id] : []).Distinct().ToList(), ct);
        var department = employee.DepartmentId is { } departmentId
            ? await employees.ListByDepartmentIdsAsync(tenantId, [departmentId], ct)
            : [];

        IReadOnlyList<InformPersonResponse> Offer(IEnumerable<Employee> from) => from
            .Where(p => !skip.Contains(p.Id) && TimeOffInformNotifier.CanReceive(p))
            .DistinctBy(p => p.Id)
            .Select(p => new InformPersonResponse(p.Id, TimeOffInformNotifier.Name(p)))
            .OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        return Result<TimeOffInformOptionsResponse>.Success(new TimeOffInformOptionsResponse(
            employee.Id,
            TimeOffInformNotifier.Name(employee),
            await notifier.AwayMessageAsync(state.Request, employee, ct),
            managerId is { } manager && people.TryGetValue(manager, out var boss) ? Offer([boss]).FirstOrDefault() : null,
            Offer(teamIds.Where(people.ContainsKey).Select(i => people[i])),
            Offer(department),
            told.Where(t => people.ContainsKey(t.EmployeeId))
                .Select(t => new InformedPersonResponse(t.EmployeeId, TimeOffInformNotifier.Name(people[t.EmployeeId]), t.InformedAt))
                .ToList()));
    }

    public async Task<Result<TimeOffInformedResponse>> Handle(InformOthersAboutTimeOffCommand command, CancellationToken ct)
    {
        var (access, refusal) = await OpenAsync(command.RequestId, ct);
        if (access is null)
            return Result<TimeOffInformedResponse>.Failure(refusal!.Error!, refusal.StatusCode ?? 400);
        var (state, caller) = access.Value;

        var told = (await informed.ListAsync(currentUser.TenantId, state.Request.Id, ct)).Select(t => t.EmployeeId).ToHashSet();
        var picked = command.EmployeeIds.Distinct()
            .Where(id => id != state.Employee.Id && id != caller.Id && !told.Contains(id)).ToList();
        var recipients = picked.Count == 0 ? [] : (await employees.ListByIdsAsync(currentUser.TenantId, picked, ct)).Values
            .Where(TimeOffInformNotifier.CanReceive).ToList();
        if (recipients.Count == 0)
            return Result<TimeOffInformedResponse>.UnprocessableEntity(NobodyLeft);

        var now = clock.UtcNow;
        await informed.AddAsync(recipients.Select(r => new LeaveRequestInformedPerson
        {
            Id = SequentialGuid.NewId(), TenantId = currentUser.TenantId, LeaveRequestId = state.Request.Id,
            EmployeeId = r.Id, InformedByEmployeeId = caller.Id, InformedAt = now,
        }).ToList(), ct);
        await notifier.InformAsync(state.Request, state.Employee, recipients, caller, command.Note, ct);
        try
        {
            await informed.SaveChangesAsync(ct);
        }
        catch (UniqueConstraintConflictException)
        {
            return Result<TimeOffInformedResponse>.Conflict(JustTold);
        }
        return Result<TimeOffInformedResponse>.Success(new TimeOffInformedResponse(recipients.Count));
    }

    private async Task<((LeaveApprovalState State, Employee Caller)? Access, Result? Refusal)> OpenAsync(Guid requestId, CancellationToken ct)
    {
        var caller = await employees.GetByUserIdAsync(currentUser.TenantId, currentUser.UserId, ct);
        var state = await approvals.GetStateAsync(currentUser.TenantId, requestId, ct);
        if (state is null)
            return (null, Result.NotFound(NotFound));
        if (caller is null || !TimeOffInformRules.MayInform(state, caller.Id, currentUser))
            return (null, Result.Forbidden(NotAllowed));
        return TimeOffInformRules.IsOpen(state.Request, clock.UtcNow) ? ((state, caller), null) : (null, Result.Conflict(NotApproved));
    }
}

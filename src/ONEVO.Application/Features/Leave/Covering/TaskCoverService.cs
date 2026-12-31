using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Inbox.Contracts;
using ONEVO.Application.Features.Inbox.Services;
using ONEVO.Application.Features.Leave.Informing;
using ONEVO.Application.Features.Leave.Request.RepositoryInterfaces;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Domain.Features.Leave.Common;
using ONEVO.Domain.Features.Leave.Request.Entities;

namespace ONEVO.Application.Features.Leave.Covering;

/// <summary>One person for some of the tasks.</summary>
public sealed record TaskCoverPick(Guid CoverEmployeeId, IReadOnlyList<Guid> TaskIds);

/// <summary>Who takes over a cover the requester had accepted, on the days they are now away too.</summary>
public sealed record TaskCoverReplacement(Guid CoverId, Guid EmployeeId);

/// <summary>What the requester chose. <see cref="WithoutCoverReason"/> is the way out: nobody is ever stuck for lack of cover.</summary>
public sealed record TaskCoverChoice(
    IReadOnlyList<TaskCoverPick>? Picks = null, IReadOnlyList<TaskCoverReplacement>? Replacements = null, string? WithoutCoverReason = null)
{
    public const int MaxReasonLength = 300;
}

/// <summary>A cover someone was asked for that falls on their own days off. <paramref name="From"/> to <paramref name="To"/>
/// are the days both share, from today on; <paramref name="Gaps"/> are the ones nobody was asked to take over.</summary>
public sealed record GivenCover(
    TaskCoverRow Row, DateOnly From, DateOnly To, IReadOnlyList<TaskCoverRow> Replacements, IReadOnlyList<(DateOnly From, DateOnly To)> Gaps)
{
    public bool NeedsReplacement => Row.Cover.Status == LeaveTaskCoverStatuses.Accepted && Gaps.Count > 0;
}

/// <summary>A checked choice, ready to be saved with the request.</summary>
public sealed record TaskCoverPlan(
    TimeOffPeriod Period, IReadOnlyList<TaskCoverPick> Picks, IReadOnlyList<(GivenCover Given, Guid EmployeeId)> Replacements,
    IReadOnlyList<TaskCoverRow> Unanswered, string? WithoutCoverReason);

public static class TaskCoverMessages
{
    public const string PickSomeone = "You have tasks due while you are away. Pick someone to cover each one, or say why you are sending it without cover.";
    public const string ReplaceYourself = "You agreed to cover for someone on these days. Pick who takes over, or say why you are sending it without a replacement.";
    public const string UnknownTask = "One of these tasks is no longer due while you are away. Open the request again.";
    public const string NotYourself = "You can't cover your own tasks.";
    public const string NotAvailable = "One of the people you picked no longer works here or can't be reached.";
    public const string Away = "One of the people you picked is away on these days. Pick someone else.";
    public const string Mutual = "You can't pick someone who is counting on you to cover for them on the same days.";
    public const string NotFound = "This cover request was not found.";
    public const string AlreadyAnswered = "This cover request is not waiting for an answer any more.";
    public const string YouAreAway = "You have time off on some of these days, so you can't cover them.";
}

/// <summary>
/// Task cover: who looks after someone's tasks while they are away. Every rule about picking, answering and clashing is
/// here. Changes are staged in the caller's save. Nothing here ever tells the cover person what kind of time off it is,
/// its reason or its documents. Whether a cover opens a task today is <c>ITaskCoverReader</c>'s job.
/// </summary>
public sealed class TaskCoverService(
    ITaskCoverRepository covers, IEmployeeRepository employees, ILeaveRequestRepository requests, TimeOffPeriodReader periods,
    INotificationDispatcher notifications, IDateTimeProvider clock, IInboxChangeNotifier inbox)
{
    public const string AskedTemplate = "time_off_cover_asked";
    public const string UpdatedTemplate = "time_off_cover_updated";

    // The web shows these by label, in the Inbox and in the approval popup.
    public const string CoverFact = "Task cover";
    public const string NoCoverFact = "No cover yet";
    public const string CoveringFact = "Is covering";
    public const string WhyFact = "Why no cover";

    // ---- choosing -------------------------------------------------------------------------------

    /// <summary>Checks a choice against the tasks due now. <paramref name="required"/> is false when HR sends it for someone:
    /// that person picks their cover afterwards.</summary>
    public async Task<Result<TaskCoverPlan>> PlanAsync(
        LeaveRequest request, Employee owner, TaskCoverChoice? choice, bool required, CancellationToken ct)
    {
        var tenantId = request.TenantId;
        var period = await periods.ReadAsync(request, owner, ct);
        var picks = (choice?.Picks ?? []).Where(p => p.TaskIds.Count > 0).ToList();
        var reason = string.IsNullOrWhiteSpace(choice?.WithoutCoverReason) ? null : choice.WithoutCoverReason.Trim();

        var due = await UncoveredAsync(request, owner, period, ct);
        var picked = picks.SelectMany(p => p.TaskIds).ToList();
        if (picked.Count != picked.Distinct().Count() || picked.Except(due.Select(t => t.TaskId)).Any())
            return Result<TaskCoverPlan>.UnprocessableEntity(TaskCoverMessages.UnknownTask);
        if (required && reason is null && picked.Count < due.Count)
            return Result<TaskCoverPlan>.UnprocessableEntity(TaskCoverMessages.PickSomeone);

        var mine = await GivenAsync(tenantId, owner.Id, period, ct);
        var accepted = mine.Where(given => given.NeedsReplacement).ToList();
        var replacements = new List<(GivenCover Given, Guid EmployeeId)>();
        foreach (var replacement in choice?.Replacements ?? [])
        {
            if (accepted.FirstOrDefault(g => g.Row.Cover.Id == replacement.CoverId) is not { } given
                || replacements.Any(r => r.Given.Row.Cover.Id == replacement.CoverId))
                return Result<TaskCoverPlan>.UnprocessableEntity(TaskCoverMessages.NotFound);
            if (replacement.EmployeeId == given.Row.Request.EmployeeId)
                return Result<TaskCoverPlan>.UnprocessableEntity(TaskCoverMessages.Away);
            replacements.Add((given, replacement.EmployeeId));
        }
        if (required && reason is null && replacements.Count < accepted.Count)
            return Result<TaskCoverPlan>.UnprocessableEntity(TaskCoverMessages.ReplaceYourself);

        var people = picks.Select(p => p.CoverEmployeeId).Concat(replacements.Select(r => r.EmployeeId)).Distinct().ToList();
        if (people.Count > 0)
        {
            if (people.Contains(owner.Id))
                return Result<TaskCoverPlan>.UnprocessableEntity(TaskCoverMessages.NotYourself);
            var known = await employees.ListByIdsAsync(tenantId, people, ct);
            if (people.Any(id => !known.TryGetValue(id, out var person) || !TimeOffInformNotifier.CanReceive(person)))
                return Result<TaskCoverPlan>.UnprocessableEntity(TaskCoverMessages.NotAvailable);
            if (picks.Count > 0 && (await AwayAsync(request, period, period.Next, period.To, ct)).Overlaps(picks.Select(p => p.CoverEmployeeId)))
                return Result<TaskCoverPlan>.UnprocessableEntity(TaskCoverMessages.Away);
            // A replacement only has to be here on the days they take over.
            foreach (var (given, employeeId) in replacements)
                if ((await AwayAsync(request, period, given, ct)).Contains(employeeId))
                    return Result<TaskCoverPlan>.UnprocessableEntity(TaskCoverMessages.Away);
            if (picks.Any(p => mine.Any(given => given.Row.Request.EmployeeId == p.CoverEmployeeId)))
                return Result<TaskCoverPlan>.UnprocessableEntity(TaskCoverMessages.Mutual);
        }
        return Result<TaskCoverPlan>.Success(new TaskCoverPlan(
            period, picks, replacements, mine.Select(given => given.Row).Where(row => row.Cover.Status == LeaveTaskCoverStatuses.Pending).ToList(), reason));
    }

    /// <summary>Saves a checked choice with the request and asks the people picked.</summary>
    public async Task StageAsync(LeaveRequest request, Employee owner, TaskCoverPlan plan, CancellationToken ct)
    {
        if (plan.WithoutCoverReason is not null)
            request.NoCoverReason = plan.WithoutCoverReason;

        foreach (var group in plan.Picks.GroupBy(p => p.CoverEmployeeId))
            await AskAsync(request, owner, group.Key, group.SelectMany(p => p.TaskIds).ToList(), plan.Period.From, plan.Period.To, null, ct);

        // They want these days off themselves, so what they had not answered yet is a no.
        foreach (var row in plan.Unanswered)
            await DeclineForTimeOffAsync(row, owner, ct);

        foreach (var (given, employeeId) in plan.Replacements)
        {
            if (await PersonAsync(request.TenantId, given.Row.Request.EmployeeId, ct) is not { } away)
                continue;
            foreach (var (from, to) in given.Gaps)
                await AskAsync(given.Row.Request, away, employeeId, given.Row.Tasks.Select(t => t.TaskId).ToList(), from, to, given.Row.Cover.Id, ct);
        }
    }

    /// <summary>The tasks due from today on during this time off that nobody was asked to cover, or that everyone asked
    /// turned down.</summary>
    public async Task<IReadOnlyList<CoverableTask>> UncoveredAsync(
        LeaveRequest request, Employee owner, TimeOffPeriod period, CancellationToken ct)
    {
        if (period.HasEnded)
            return [];
        var due = await covers.ListTasksDueAsync(request.TenantId, owner.Id, period.Next, period.To, ct);
        if (due.Count == 0)
            return due;
        var taken = (await covers.ListForRequestAsync(request.TenantId, request.Id, ct))
            .Where(row => IsOpen(row.Cover) && row.Cover.ReplacesCoverId is null)
            .SelectMany(row => row.Tasks.Select(t => t.TaskId)).ToHashSet();
        return due.Where(t => !taken.Contains(t.TaskId)).ToList();
    }

    /// <summary>Whether this person still has someone to pick: for their own tasks, or to take over a cover they accepted.</summary>
    public async Task<bool> HasUncoveredAsync(LeaveRequest request, Employee owner, CancellationToken ct)
    {
        var period = await periods.ReadAsync(request, owner, ct);
        return (await UncoveredAsync(request, owner, period, ct)).Count > 0
            || (await GivenAsync(request.TenantId, owner.Id, period, ct)).Any(given => given.NeedsReplacement);
    }

    /// <summary>Covers this person was asked for that fall on their own days off, from today on.</summary>
    public async Task<IReadOnlyList<GivenCover>> GivenAsync(Guid tenantId, Guid employeeId, TimeOffPeriod period, CancellationToken ct)
    {
        if (period.HasEnded)
            return [];
        var found = new List<GivenCover>();
        foreach (var row in await covers.ListOpenForPersonAsync(tenantId, employeeId, period.Next, period.To, ct))
        {
            var (from, to) = (Later(row.Cover.FromDate, period.Next), Earlier(row.Cover.ToDate, period.To));
            var replacements = await ReplacementsAsync(row, from, to, ct);
            found.Add(new GivenCover(row, from, to, replacements, Gaps(from, to, replacements)));
        }
        return found;
    }

    /// <summary>People away on the days somebody has to take over.</summary>
    public async Task<IReadOnlySet<Guid>> AwayAsync(LeaveRequest request, TimeOffPeriod period, GivenCover given, CancellationToken ct)
    {
        var away = new HashSet<Guid>();
        foreach (var (from, to) in given.Gaps)
            away.UnionWith(await AwayAsync(request, period, from, to, ct));
        return away;
    }

    public async Task<IReadOnlySet<Guid>> AwayAsync(LeaveRequest request, TimeOffPeriod period, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var (start, end) = Window(request, period, from, to);
        return end <= start ? new HashSet<Guid>() : await covers.ListAwayAsync(request.TenantId, start, end, ct);
    }

    /// <summary>Who was asked to take over this cover on any of these days, earliest first.</summary>
    private async Task<IReadOnlyList<TaskCoverRow>> ReplacementsAsync(TaskCoverRow given, DateOnly from, DateOnly to, CancellationToken ct)
        => (await covers.ListForRequestAsync(given.Cover.TenantId, given.Request.Id, ct))
            .Where(r => r.Cover.ReplacesCoverId == given.Cover.Id && IsOpen(r.Cover) && r.Cover.FromDate <= to && r.Cover.ToDate >= from)
            .OrderBy(r => r.Cover.FromDate).ToList();

    /// <summary>The runs of days from <paramref name="from"/> to <paramref name="to"/> that none of these covers reach.</summary>
    private static IReadOnlyList<(DateOnly From, DateOnly To)> Gaps(DateOnly from, DateOnly to, IReadOnlyList<TaskCoverRow> replacements)
    {
        var gaps = new List<(DateOnly From, DateOnly To)>();
        for (var day = from; day <= to; day = day.AddDays(1))
        {
            if (replacements.Any(r => r.Cover.FromDate <= day && r.Cover.ToDate >= day))
                continue;
            if (gaps.Count > 0 && gaps[^1].To.AddDays(1) == day)
                gaps[^1] = (gaps[^1].From, day);
            else
                gaps.Add((day, day));
        }
        return gaps;
    }

    /// <summary>The part of these days the request really takes, from now on.</summary>
    private (DateTimeOffset Start, DateTimeOffset End) Window(LeaveRequest request, TimeOffPeriod period, DateOnly from, DateOnly to)
    {
        var (start, end) = period.Window(from, to);
        start = start > request.StartAt ? start : request.StartAt;
        return (start > clock.UtcNow ? start : clock.UtcNow, end < request.EndAt ? end : request.EndAt);
    }

    // ---- answering ------------------------------------------------------------------------------

    public async Task<Result<TaskCoverRow>> AnswerAsync(
        Guid tenantId, Guid coverId, Guid callerEmployeeId, bool accept, string? reason, CancellationToken ct)
    {
        var row = await covers.GetAsync(tenantId, coverId, ct);
        if (row is null || row.Cover.CoverEmployeeId != callerEmployeeId)
            return Result<TaskCoverRow>.NotFound(TaskCoverMessages.NotFound);
        if (row.Cover.Status != LeaveTaskCoverStatuses.Pending || !IsWanted(row.Request))
            return Result<TaskCoverRow>.Conflict(TaskCoverMessages.AlreadyAnswered);
        var owner = await PersonAsync(tenantId, row.Request.EmployeeId, ct);
        var cover = await PersonAsync(tenantId, callerEmployeeId, ct);
        if (owner is null || cover is null)
            return Result<TaskCoverRow>.NotFound(TaskCoverMessages.NotFound);
        if (accept)
        {
            // Only the days they were asked for count: someone taking over one day may be away on the others.
            var period = await periods.ReadAsync(row.Request, owner, ct);
            var (start, end) = Window(row.Request, period, row.Cover.FromDate, row.Cover.ToDate);
            if (end <= start)
                return Result<TaskCoverRow>.Conflict(TaskCoverMessages.AlreadyAnswered);
            if (await requests.HasOverlappingPendingOrApprovedRequestAsync(tenantId, callerEmployeeId, start, end, ct))
                return Result<TaskCoverRow>.Conflict(TaskCoverMessages.YouAreAway);
        }

        row.Cover.Status = accept ? LeaveTaskCoverStatuses.Accepted : LeaveTaskCoverStatuses.Declined;
        row.Cover.AnsweredAt = clock.UtcNow;
        row.Cover.DeclineReason = accept || string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        var days = Days(row.Cover);
        var why = row.Cover.DeclineReason is { } text ? $" They said: {text}" : string.Empty;
        // A replacement is picked again by the person being replaced, so only a first pick asks the owner to choose anew.
        var again = row.Cover.ReplacesCoverId is null ? " Please pick someone else." : string.Empty;
        await TellOwnerAsync(row, owner, accept
            ? $"{Name(cover)} will cover {Count(row.Tasks.Count)} for you {days}."
            : $"{Name(cover)} can't cover {Count(row.Tasks.Count)} for you {days}.{why}{again}", ct);

        // Someone asked to take over for a cover person answers that person too.
        if (row.Cover.ReplacesCoverId is { } replaced && await covers.GetAsync(tenantId, replaced, ct) is { } original
            && await PersonAsync(tenantId, original.Cover.CoverEmployeeId, ct) is { } asker)
            await TellAsync(tenantId, [asker], accept
                ? $"{Name(cover)} will take over covering for {Name(owner)} {days}."
                : $"{Name(cover)} can't take over covering for {Name(owner)} {days}. Open your time off request to pick someone else.", ct);
        return Result<TaskCoverRow>.Success(row);
    }

    // ---- when the time off changes --------------------------------------------------------------

    /// <summary>Approved: covers follow the approved dates, and covers this person can no longer do are reported.</summary>
    public async Task ApprovedAsync(LeaveRequest request, Employee owner, IReadOnlyCollection<Guid> deciderEmployeeIds, CancellationToken ct)
    {
        var tenantId = request.TenantId;
        var period = await periods.ReadAsync(request, owner, ct);
        foreach (var row in (await covers.ListForRequestAsync(tenantId, request.Id, ct)).Where(r => IsOpen(r.Cover)))
        {
            if (row.Cover.ReplacesCoverId is not null)
            {
                await FitAsync(row, period.From, period.To, $"{Name(owner)}'s days off changed.",
                    $"{Name(owner)} doesn't need you to cover {Days(row.Cover)} any more.", ct);
                continue;
            }
            if ((row.Cover.FromDate, row.Cover.ToDate) == (period.From, period.To))
                continue;
            (row.Cover.FromDate, row.Cover.ToDate) = (period.From, period.To);
            await TellCoverAsync(row, $"{Name(owner)} will now be away {Days(row.Cover)}, so the days you were asked to cover changed too.", ct);
        }

        foreach (var given in await GivenAsync(tenantId, owner.Id, period, ct))
        {
            var row = given.Row;
            if (row.Cover.Status == LeaveTaskCoverStatuses.Pending)
            {
                await DeclineForTimeOffAsync(row, owner, ct);
                continue;
            }
            // Somebody who has not answered yet may still say no, so only an accepted replacement counts here.
            var open = Gaps(given.From, given.To, given.Replacements.Where(r => r.Cover.Status == LeaveTaskCoverStatuses.Accepted).ToList());
            if (open.Count == 0)
                continue;
            var ids = row.Tasks.Select(t => t.ProjectLeadId).Concat(deciderEmployeeIds).Append(row.Request.EmployeeId)
                .Where(id => id != owner.Id).Distinct().ToList();
            var people = await employees.ListByIdsAsync(tenantId, ids, ct);
            if (!people.TryGetValue(row.Request.EmployeeId, out var away))
                continue;
            var days = string.Join(" and ", open.Select(gap => Days(gap.From, gap.To)));
            var tasks = string.Join(", ", row.Tasks.Select(t => t.ShortId));
            await TellOwnerAsync(row, away, $"{Name(owner)} is away too {days}, so nobody covers {tasks} for you then.", ct);
            await TellAsync(tenantId, people.Values.Where(p => p.Id != away.Id),
                $"{Name(owner)} was covering {tasks} for {Name(away)} and will be away too {days}. Nobody covers them then.", ct);
        }
    }

    /// <summary>Rejected, or cancelled altogether: nobody has to cover it, and covers this person gave away come back.</summary>
    public async Task EndedAsync(LeaveRequest request, Employee owner, CancellationToken ct)
    {
        var period = await periods.ReadAsync(request, owner, ct);
        foreach (var row in await covers.ListForRequestAsync(request.TenantId, request.Id, ct))
            await CloseAsync(row, $"{Name(owner)} doesn't need you to cover {Days(row.Cover)} any more.", ct);

        // Only on these days: a replacement for another time off of theirs stays.
        foreach (var row in (await GivenAsync(request.TenantId, owner.Id, period, ct)).SelectMany(given => given.Replacements))
            await CloseAsync(row, $"{Name(owner)} can cover {Days(row.Cover)} after all, so you don't need to.", ct);
    }

    /// <summary>Cut short: the covers stop when the owner is back, and so do the people who took over for them.</summary>
    public async Task ShortenedAsync(LeaveRequest request, Employee owner, CancellationToken ct)
    {
        var period = await periods.ReadAsync(request, owner, ct);
        foreach (var row in (await covers.ListForRequestAsync(request.TenantId, request.Id, ct)).Where(r => IsOpen(r.Cover)))
            await FitAsync(row, row.Cover.FromDate, period.To, $"{Name(owner)} is back earlier.",
                $"{Name(owner)} doesn't need you to cover {Days(row.Cover)} any more.", ct);

        var back = period.To.AddDays(1);
        if (back > period.BookedTo)
            return;
        foreach (var given in await covers.ListOpenForPersonAsync(request.TenantId, owner.Id, back, period.BookedTo, ct))
            foreach (var row in await ReplacementsAsync(given, back, period.BookedTo, ct))
                await FitAsync(row, row.Cover.FromDate, period.To, $"{Name(owner)} is back earlier.",
                    $"{Name(owner)} can cover {Days(row.Cover)} after all, so you don't need to.", ct);
    }

    /// <summary>Keeps a cover inside these days and says so, or closes it when none of its days are left.</summary>
    private async Task FitAsync(TaskCoverRow row, DateOnly from, DateOnly to, string why, string closed, CancellationToken ct)
    {
        var (first, last) = (Later(row.Cover.FromDate, from), Earlier(row.Cover.ToDate, to));
        if ((first, last) == (row.Cover.FromDate, row.Cover.ToDate))
            return;
        if (first > last)
        {
            await CloseAsync(row, closed, ct);
            return;
        }
        (row.Cover.FromDate, row.Cover.ToDate) = (first, last);
        await TellCoverAsync(row, $"{why} You only cover {Days(row.Cover)}.", ct);
    }

    // ---- what the people deciding see -------------------------------------------------------------

    /// <summary>Who covers what, for the requester and the people who decide. Empty when no task is due in those days.</summary>
    public async Task<IReadOnlyList<InboxFact>> DescribeAsync(LeaveRequest request, Employee owner, CancellationToken ct)
    {
        if (!IsWanted(request))
            return [];
        var facts = new List<InboxFact>();
        var period = await periods.ReadAsync(request, owner, ct);
        var rows = (await covers.ListForRequestAsync(request.TenantId, request.Id, ct)).Where(r => IsOpen(r.Cover)).ToList();
        var given = (await GivenAsync(request.TenantId, owner.Id, period, ct))
            .Where(g => g.Row.Cover.Status == LeaveTaskCoverStatuses.Accepted).ToList();

        var ids = rows.Concat(given.SelectMany(g => g.Replacements)).Select(r => r.Cover.CoverEmployeeId)
            .Concat(given.Select(g => g.Row.Request.EmployeeId)).Distinct().ToList();
        var people = ids.Count == 0 ? new Dictionary<Guid, Employee>() : await employees.ListByIdsAsync(request.TenantId, ids, ct);
        string Who(Guid id) => people.TryGetValue(id, out var person) ? Name(person) : "Employee";
        static string Answer(LeaveTaskCover cover) => cover.Status == LeaveTaskCoverStatuses.Accepted ? "accepted" : "waiting for an answer";

        if (rows.Count > 0)
            facts.Add(new InboxFact(CoverFact, string.Join("; ", rows.Select(r =>
                $"{Who(r.Cover.CoverEmployeeId)}, {Count(r.Tasks.Count)}{(r.Cover.ReplacesCoverId is null ? "" : $" {Days(r.Cover)}")}: {Answer(r.Cover)}"))));
        var uncovered = await UncoveredAsync(request, owner, period, ct);
        if (uncovered.Count > 0)
            facts.Add(new InboxFact(NoCoverFact, $"{Count(uncovered.Count)}: {string.Join(", ", uncovered.Select(t => t.ShortId))}"));
        foreach (var g in given)
        {
            // Days are named only when a replacement does not take over all of them.
            string On(DateOnly from, DateOnly to) => from <= g.From && to >= g.To ? "" : $" {Days(from, to)}";
            var takenOver = g.Replacements.Select(r => $"Replacement {Who(r.Cover.CoverEmployeeId)}{On(r.Cover.FromDate, r.Cover.ToDate)}: {Answer(r.Cover)}")
                .Concat(g.Gaps.Select(gap => $"No replacement{On(gap.From, gap.To)}"));
            facts.Add(new InboxFact(CoveringFact, $"{Who(g.Row.Request.EmployeeId)}, {Count(g.Row.Tasks.Count)} {Days(g.From, g.To)}. {string.Join("; ", takenOver)}"));
        }
        if (request.NoCoverReason is { } reason && (uncovered.Count > 0 || given.Any(g => g.Gaps.Count > 0)))
            facts.Add(new InboxFact(WhyFact, reason));
        return facts;
    }

    // ---- helpers --------------------------------------------------------------------------------

    public static bool IsOpen(LeaveTaskCover cover) => cover.Status is LeaveTaskCoverStatuses.Pending or LeaveTaskCoverStatuses.Accepted;

    /// <summary>Not over, and not called off: time off cut short is stored as cancelled but still has days left.</summary>
    public bool IsWanted(LeaveRequest request)
        => request.EndAt > clock.UtcNow
            && (request.Status is LeaveRequestStatuses.Pending or LeaveRequestStatuses.Approved
                || request is { Status: LeaveRequestStatuses.Cancelled, PartialCancelEffectiveDate: { } back }
                    && back > DateOnly.FromDateTime(clock.UtcNow.UtcDateTime));

    public string Days(LeaveTaskCover cover) => Days(cover.FromDate, cover.ToDate);

    public static string Count(int tasks) => tasks == 1 ? "1 task" : $"{tasks} tasks";

    private string Days(DateOnly from, DateOnly to)
    {
        var now = clock.UtcNow;
        if (from == to)
            return $"on {TimeOffPeriod.Day(from, now)}";
        return (from.Month, from.Year) == (to.Month, to.Year)
            ? $"{from.Day}–{TimeOffPeriod.Day(to, now)}"
            : $"{TimeOffPeriod.Day(from, now)} – {TimeOffPeriod.Day(to, now)}";
    }

    private async Task AskAsync(
        LeaveRequest request, Employee away, Guid coverEmployeeId, IReadOnlyCollection<Guid> taskIds, DateOnly from, DateOnly to,
        Guid? replaces, CancellationToken ct)
    {
        var cover = new LeaveTaskCover
        {
            Id = Guid.NewGuid(), TenantId = request.TenantId, LeaveRequestId = request.Id, CoverEmployeeId = coverEmployeeId,
            Status = LeaveTaskCoverStatuses.Pending, FromDate = from, ToDate = to, ReplacesCoverId = replaces, CreatedAt = clock.UtcNow,
        };
        await covers.AddAsync(cover, taskIds, ct);
        await inbox.EnqueueAsync(request.TenantId, [coverEmployeeId], InboxRefs.TimeOffCover(cover.Id), ct);
        if (await PersonAsync(request.TenantId, coverEmployeeId, ct) is { } person)
            await SendAsync(request.TenantId, [person], AskedTemplate,
                $"{Name(away)} asks you to cover {Count(taskIds.Count)} {Days(cover)}. Accept or decline in your Inbox.",
                InboxNotificationNavigation.RelatedEntityType(TaskCoverInboxKinds.Source, TaskCoverInboxKinds.Cover), cover.Id, ct);
    }

    private async Task DeclineForTimeOffAsync(TaskCoverRow row, Employee cover, CancellationToken ct)
    {
        row.Cover.Status = LeaveTaskCoverStatuses.Declined;
        row.Cover.AnsweredAt = clock.UtcNow;
        if (await PersonAsync(row.Cover.TenantId, row.Request.EmployeeId, ct) is { } away)
            await TellOwnerAsync(row, away,
                $"{Name(cover)} can't cover {Count(row.Tasks.Count)} for you {Days(row.Cover)}. Please pick someone else.", ct);
    }

    private async Task CloseAsync(TaskCoverRow row, string message, CancellationToken ct)
    {
        if (!IsOpen(row.Cover))
            return;
        row.Cover.Status = LeaveTaskCoverStatuses.Closed;
        await TellCoverAsync(row, message, ct);
    }

    private async Task TellCoverAsync(TaskCoverRow row, string message, CancellationToken ct)
    {
        await inbox.EnqueueAsync(row.Cover.TenantId, [row.Cover.CoverEmployeeId], InboxRefs.TimeOffCover(row.Cover.Id), ct);
        if (await PersonAsync(row.Cover.TenantId, row.Cover.CoverEmployeeId, ct) is { } person)
            await TellAsync(row.Cover.TenantId, [person], message, ct);
    }

    /// <summary>Opens their own time off request, where cover is picked again. Never used for the cover person.</summary>
    private Task TellOwnerAsync(TaskCoverRow row, Employee owner, string message, CancellationToken ct)
        => SendAsync(row.Cover.TenantId, [owner], UpdatedTemplate, message,
            InboxNotificationNavigation.RelatedEntityType(Inbox.LeaveInboxKinds.Source, Inbox.LeaveInboxKinds.Request), row.Request.Id, ct);

    private Task TellAsync(Guid tenantId, IEnumerable<Employee> people, string message, CancellationToken ct)
        => SendAsync(tenantId, people, UpdatedTemplate, message, null, null, ct);

    private async Task SendAsync(
        Guid tenantId, IEnumerable<Employee> people, string template, string message, string? relatedType, Guid? relatedId, CancellationToken ct)
    {
        var placeholders = new Dictionary<string, string> { ["message"] = message };
        foreach (var userId in people.Where(TimeOffInformNotifier.CanReceive).Select(p => p.UserId).Distinct())
            await notifications.SendTemplatedAsync(tenantId, userId, template, placeholders, relatedType, relatedId, ct);
    }

    private async Task<Employee?> PersonAsync(Guid tenantId, Guid employeeId, CancellationToken ct)
        => (await employees.ListByIdsAsync(tenantId, [employeeId], ct)).GetValueOrDefault(employeeId);

    private static string Name(Employee person) => TimeOffInformNotifier.Name(person);
    private static DateOnly Later(DateOnly a, DateOnly b) => a > b ? a : b;
    private static DateOnly Earlier(DateOnly a, DateOnly b) => a < b ? a : b;
}

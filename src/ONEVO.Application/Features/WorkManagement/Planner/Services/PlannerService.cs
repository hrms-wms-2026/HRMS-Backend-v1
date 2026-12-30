using ONEVO.Domain.Features.WorkManagement.Tasks.Entities;
using Microsoft.Extensions.Options;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Calendar.Services;
using ONEVO.Application.Features.TimeAttendance.Schedules;
using ONEVO.Application.Features.WorkManagement.Meetings.RepositoryInterfaces;
using ONEVO.Application.Features.WorkManagement.Meetings.Services;
using ONEVO.Application.Features.WorkManagement.Planner.Contracts;
using ONEVO.Application.Features.WorkManagement.Planner.RepositoryInterfaces;
using ONEVO.Domain.Features.WorkManagement.Planner.Entities;
using Zone = ONEVO.Application.Features.WorkManagement.Planner.Services.PlannerZones.Zone;

namespace ONEVO.Application.Features.WorkManagement.Planner.Services;

/// <summary>
/// Day planner (2026-10-26 design, Part B; 2026-10-27 Planner = Calendar design). An employee plans today and up to
/// <see cref="PlanningHorizonDays"/> days ahead, in their own timezone, as task blocks next to their meetings; past days
/// are read-only and a block never touches the task. Their reporting-line managers (any ancestor) read any day up to the
/// horizon, with private meetings masked; anyone else gets 404.
/// </summary>
public sealed class PlannerService : IPlannerBlockWriter
{
    public const int MinimumBlockMinutes = 15;
    /// <summary>How many days after today can still be planned (spec section 5.1).</summary>
    public const int PlanningHorizonDays = 28;
    /// <summary>The longest range one read returns: a month grid (spec section 5.2).</summary>
    public const int MaxRangeDays = 42;
    private const string PrivateMeetingTitle = "Private meeting";
    /// <summary>What a meeting-only delegate sees instead of the principal's task.</summary>
    private const string HiddenTaskTitle = "Planned time";
    private const string NotFoundMessage = "Planner day not found.";

    private readonly IPlannerRepository _planner;
    private readonly IMeetingRepository _meetings;
    private readonly ICalendarTimezoneResolver _timezones;
    private readonly IEmployeeRepository _employees;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IDateTimeProvider _clock;
    private readonly IOptions<PlannerOptions> _options;
    private readonly IEmployeeWorkScheduleProvider _workSchedules;
    private readonly IPlannerDelegateNotifier? _delegateNotifier;
    private readonly IMeetingDelegateAudit? _delegateAudit;

    public PlannerService(IPlannerRepository planner, IMeetingRepository meetings, ICalendarTimezoneResolver timezones,
        IEmployeeRepository employees, IUnitOfWork unitOfWork, IDateTimeProvider clock, IOptions<PlannerOptions> options,
        IEmployeeWorkScheduleProvider workSchedules, IPlannerDelegateNotifier? delegateNotifier = null, IMeetingDelegateAudit? delegateAudit = null)
    {
        _workSchedules = workSchedules;
        _delegateNotifier = delegateNotifier;
        _delegateAudit = delegateAudit;
        _planner = planner;
        _meetings = meetings;
        _timezones = timezones;
        _employees = employees;
        _unitOfWork = unitOfWork;
        _clock = clock;
        _options = options;
    }

    public async Task<Result<PlannerDayResponse>> GetDayAsync(Guid tenantId, Guid callerEmployeeId, Guid employeeId, DateOnly? date,
        CancellationToken ct)
    {
        if (!_options.Value.Enabled)
            return Disabled<PlannerDayResponse>();
        var own = callerEmployeeId == employeeId;
        if (!own && !(await _employees.ListAncestorChainEmployeeIdsAsync(tenantId, employeeId, ct)).Contains(callerEmployeeId))
            return NotFound<PlannerDayResponse>();

        var zone = await ZoneOfAsync(tenantId, employeeId, ct);
        if (zone is null)
            return NotFound<PlannerDayResponse>();
        var today = TodayIn(zone.Value.Info);
        var day = date ?? today;
        if (day > today.AddDays(PlanningHorizonDays))
            return BeyondHorizon<PlannerDayResponse>();

        return Result<PlannerDayResponse>.Success(
            await ComposeAsync(tenantId, employeeId, day, zone.Value, editable: own && DayCheck(day, today) is null, maskPrivate: !own, ct));
    }

    /// <summary>The caller's own days from <paramref name="from"/> to <paramref name="to"/> for the calendar grid: blocks, the
    /// work window and whether each day can still change. One read per concern for the whole range.</summary>
    /// <param name="readOnly">A meeting-only delegate's view of the principal's days: no day is editable, and blocks show only
    /// their time. Which task or project they are for needs "Can also plan my tasks".</param>
    public async Task<Result<PlannerRangeResponse>> GetRangeAsync(Guid tenantId, Guid callerEmployeeId, DateOnly from, DateOnly to,
        CancellationToken ct, bool readOnly = false)
    {
        if (!_options.Value.Enabled)
            return Disabled<PlannerRangeResponse>();
        if (to < from || to.DayNumber - from.DayNumber + 1 > MaxRangeDays)
            return InvalidRange<PlannerRangeResponse>();
        var zone = await ZoneOfAsync(tenantId, callerEmployeeId, ct);
        if (zone is null)
            return NotFound<PlannerRangeResponse>();

        var today = TodayIn(zone.Value.Info);
        var (start, _) = PlannerActuals.DayBounds(from, zone.Value.Info);
        var (_, end) = PlannerActuals.DayBounds(to, zone.Value.Info);
        var now = _clock.UtcNow;
        var blocks = await _planner.ListBlocksAsync(tenantId, callerEmployeeId, start, end, ct);
        var tasks = await _planner.GetTasksAsync(tenantId, callerEmployeeId, blocks.Select(b => b.TaskId).Distinct().ToList(), ct);
        var sessions = await _planner.ListSessionsAsync(tenantId, callerEmployeeId, start, end, ct);
        var legalEntity = await _planner.GetEmployeeLegalEntityAsync(tenantId, callerEmployeeId, ct);
        // Each day's window follows the schedule in force that day (the employee's own version or the legal entity's hours).
        var schedules = await _workSchedules.LoadAsync(tenantId, [callerEmployeeId], to, ct);
        var blocksByDay = blocks.ToLookup(b => DayOf(b.StartAt, zone.Value.Info));
        var plannedBy = await PlannedByNamesAsync(tenantId, callerEmployeeId, blocks, ct);

        var days = new List<PlannerRangeDay>(to.DayNumber - from.DayNumber + 1);
        for (var day = from; day <= to; day = day.AddDays(1))
        {
            var (dayStart, dayEnd) = PlannerActuals.DayBounds(day, zone.Value.Info);
            var views = blocksByDay[day].Select(b =>
            {
                var task = tasks.GetValueOrDefault(b.TaskId);
                var actual = PlannerActuals.TaskMinutes(sessions.Where(s => s.TaskId == b.TaskId).Select(s => (s.ClockInAt, s.ClockOutAt)),
                    dayStart, dayEnd, now);
                if (readOnly)
                    return new PlannerRangeBlockView(b.Id, Guid.Empty, Guid.Empty, string.Empty, HiddenTaskTitle, b.StartAt, b.EndAt,
                        (int)(b.EndAt - b.StartAt).TotalMinutes, actual, task?.AssignedToEmployee ?? false, string.Empty,
                        TaskCategoryKinds.Task, Version: VersionOf(b));
                return new PlannerRangeBlockView(b.Id, b.TaskId, task?.ProjectId ?? Guid.Empty, task?.ProjectName ?? string.Empty, task?.Title ?? string.Empty,
                    b.StartAt, b.EndAt, (int)(b.EndAt - b.StartAt).TotalMinutes, actual, task?.AssignedToEmployee ?? false,
                    task?.CategoryName ?? string.Empty, task?.CategoryKind ?? TaskCategoryKinds.Task, task?.CategoryIcon,
                    b.CreatedById is Guid writer ? plannedBy.GetValueOrDefault(writer) : null, VersionOf(b));
            }).ToList();
            var window = PlannerWorkWindows.For(legalEntity, schedules.For(callerEmployeeId, legalEntity, day), day);
            days.Add(new PlannerRangeDay(day, !readOnly && DayCheck(day, today) is null, window, views, views.Sum(v => v.PlannedMinutes),
                window?.WorkingMinutes ?? 0));
        }
        return Result<PlannerRangeResponse>.Success(new PlannerRangeResponse(zone.Value.Id, today, days));
    }

    /// <summary>The caller's Focus list: open assigned tasks grouped by due date, with what is already planned from today on.</summary>
    public async Task<Result<PlannerFocusResponse>> GetFocusAsync(Guid tenantId, Guid callerEmployeeId, CancellationToken ct)
    {
        if (!_options.Value.Enabled)
            return Disabled<PlannerFocusResponse>();
        var zone = await ZoneOfAsync(tenantId, callerEmployeeId, ct);
        if (zone is null)
            return NotFound<PlannerFocusResponse>();

        var today = TodayIn(zone.Value.Info);
        var (start, _) = PlannerActuals.DayBounds(today, zone.Value.Info);
        var (_, end) = PlannerActuals.DayBounds(today.AddDays(PlanningHorizonDays), zone.Value.Info);
        var rows = await _planner.ListFocusTasksAsync(tenantId, callerEmployeeId, _clock.UtcNow, ct);
        var blocks = await _planner.ListBlocksAsync(tenantId, callerEmployeeId, start, end, ct);
        return Result<PlannerFocusResponse>.Success(PlannerFocus.Build(rows, blocks, today, zone.Value.Info));
    }

    /// <param name="actingDelegateEmployeeId">The principal's planning delegate writing this, when it is not the employee
    /// themselves: the principal is notified.</param>
    public Task<Result<PlannerDayResponse>> CreateBlockAsync(Guid tenantId, Guid callerEmployeeId, CreatePlannedBlockRequest request,
        CancellationToken ct, Guid? actingDelegateEmployeeId = null)
        => _unitOfWork.ExecuteInTransactionAsync(async innerCt =>
        {
            // Under the plan lock, so a second device's write checks for overlap only after this one is in.
            await _planner.LockPlanAsync(tenantId, callerEmployeeId, innerCt);
            var check = await CheckWriteAsync(tenantId, callerEmployeeId, request.StartAt, request.EndAt, exceptBlockId: null, innerCt);
            if (check.Failure is { } failure)
                return failure;
            var task = (await _planner.GetTasksAsync(tenantId, callerEmployeeId, [request.TaskId], innerCt)).GetValueOrDefault(request.TaskId);
            if (task is null || task.IsMeeting || !task.AssignedToEmployee)
                return Result<PlannerDayResponse>.Failure("Only a task assigned to you can be planned.", 400, PlannerErrorCodes.TaskNotPlannable);

            var created = new PlannedTaskBlock
            {
                Id = Guid.NewGuid(), TenantId = tenantId, EmployeeId = callerEmployeeId, TaskId = request.TaskId,
                StartAt = request.StartAt.ToUniversalTime(), EndAt = request.EndAt.ToUniversalTime(), CreatedById = callerEmployeeId,
            };
            _planner.AddBlock(created);
            await DelegatedWriteAsync(tenantId, callerEmployeeId, actingDelegateEmployeeId, PlannerDelegateActions.Planned, created,
                task.Title, null, null, innerCt);
            await _unitOfWork.SaveChangesAsync(innerCt);
            return Result<PlannerDayResponse>.Success(await ComposeDayOfAsync(tenantId, callerEmployeeId, request.StartAt, check.Zone, innerCt));
        }, ct);

    async Task<Result> IPlannerBlockWriter.PlanForAsync(Guid tenantId, Guid employeeId, Guid taskId, DateTimeOffset startAt,
        DateTimeOffset endAt, CancellationToken ct)
    {
        var planned = await CreateBlockAsync(tenantId, employeeId, new CreatePlannedBlockRequest(taskId, startAt, endAt), ct);
        return planned.IsSuccess ? Result.Success() : Result.Failure(planned.Error!, planned.StatusCode ?? 400, planned.ErrorCode);
    }

    async Task IPlannerBlockWriter.RemoveBlocksOfTaskAsync(Guid tenantId, Guid taskId, CancellationToken ct)
    {
        foreach (var block in await _planner.ListTrackedBlocksOfTaskAsync(tenantId, taskId, ct))
            _planner.RemoveBlock(block);
    }

    public async Task<Result<PlannerDayResponse>> MoveBlockAsync(Guid tenantId, Guid callerEmployeeId, Guid blockId,
        MovePlannedBlockRequest request, CancellationToken ct, Guid? actingDelegateEmployeeId = null)
    {
        if (!_options.Value.Enabled)
            return Disabled<PlannerDayResponse>();
        return await _unitOfWork.ExecuteInTransactionAsync(async innerCt =>
        {
            await _planner.LockPlanAsync(tenantId, callerEmployeeId, innerCt);
            var block = await _planner.GetBlockTrackedAsync(tenantId, callerEmployeeId, blockId, innerCt);
            if (block is null)
                return NotFound<PlannerDayResponse>();
            // Under the plan lock: of two writers holding the same version, only the first gets past this.
            if (IsStale(block, request.ExpectedVersion))
                return BlockChanged<PlannerDayResponse>();
            var check = await CheckWriteAsync(tenantId, callerEmployeeId, request.StartAt, request.EndAt, blockId, innerCt);
            if (check.Failure is { } failure && check.Zone == default)
                return failure;
            // A block already on a past day stays where it is, wherever the request would take it.
            if (DayCheck(DayOf(block.StartAt, check.Zone.Info), TodayIn(check.Zone.Info)) is { } locked)
                return locked;
            if (check.Failure is { } writeFailure)
                return writeFailure;

            var (oldStart, oldEnd) = (block.StartAt, block.EndAt);
            block.StartAt = request.StartAt.ToUniversalTime();
            block.EndAt = request.EndAt.ToUniversalTime();
            block.UpdatedAt = _clock.UtcNow;
            await DelegatedWriteAsync(tenantId, callerEmployeeId, actingDelegateEmployeeId, PlannerDelegateActions.Moved, block,
                null, oldStart, oldEnd, innerCt);
            await _unitOfWork.SaveChangesAsync(innerCt);
            return Result<PlannerDayResponse>.Success(await ComposeDayOfAsync(tenantId, callerEmployeeId, request.StartAt, check.Zone, innerCt));
        }, ct);
    }

    /// <param name="expectedVersion">The block's Version as the client last saw it; a different stored version is refused (409).</param>
    public async Task<Result<PlannerDayResponse>> DeleteBlockAsync(Guid tenantId, Guid callerEmployeeId, Guid blockId, CancellationToken ct,
        string? expectedVersion = null, Guid? actingDelegateEmployeeId = null)
    {
        if (!_options.Value.Enabled)
            return Disabled<PlannerDayResponse>();
        // Under the plan lock, like a move, so a remove and another writer's move cannot both pass the version check.
        return await _unitOfWork.ExecuteInTransactionAsync(async innerCt =>
        {
            await _planner.LockPlanAsync(tenantId, callerEmployeeId, innerCt);
            var block = await _planner.GetBlockTrackedAsync(tenantId, callerEmployeeId, blockId, innerCt);
            if (block is null)
                return NotFound<PlannerDayResponse>();
            if (IsStale(block, expectedVersion))
                return BlockChanged<PlannerDayResponse>();
            var zone = await ZoneOfAsync(tenantId, callerEmployeeId, innerCt);
            if (zone is null)
                return NotFound<PlannerDayResponse>();
            if (DayCheck(DayOf(block.StartAt, zone.Value.Info), TodayIn(zone.Value.Info)) is { } locked)
                return locked;

            _planner.RemoveBlock(block);
            await DelegatedWriteAsync(tenantId, callerEmployeeId, actingDelegateEmployeeId, PlannerDelegateActions.Removed, block,
                null, null, null, innerCt);
            await _unitOfWork.SaveChangesAsync(innerCt);
            return Result<PlannerDayResponse>.Success(await ComposeDayOfAsync(tenantId, callerEmployeeId, block.StartAt, zone.Value, innerCt));
        }, ct);
    }

    /// <summary>A write a planning delegate made on the principal's planner: one audit row and one notice to the principal,
    /// both added to this unit of work, so they exist only if the write commits. Nothing for the employee's own writes.
    /// <paramref name="oldStart"/>/<paramref name="oldEnd"/> are the times before a move.</summary>
    private async Task DelegatedWriteAsync(Guid tenantId, Guid employeeId, Guid? actingDelegateEmployeeId, string action,
        PlannedTaskBlock block, string? taskTitle, DateTimeOffset? oldStart, DateTimeOffset? oldEnd, CancellationToken ct)
    {
        if (actingDelegateEmployeeId is not Guid delegateId || delegateId == employeeId)
            return;
        if (_delegateAudit is not null)
        {
            var (auditAction, next, old) = action switch
            {
                PlannerDelegateActions.Planned => (MeetingAuditActions.BlockPlanned,
                    (object)new { taskId = block.TaskId, startAt = block.StartAt, endAt = block.EndAt }, (object?)null),
                PlannerDelegateActions.Moved => (MeetingAuditActions.BlockMoved,
                    new { startAt = block.StartAt, endAt = block.EndAt }, new { startAt = oldStart, endAt = oldEnd }),
                _ => (MeetingAuditActions.BlockRemoved,
                    new { }, new { taskId = block.TaskId, startAt = block.StartAt, endAt = block.EndAt }),
            };
            await _delegateAudit.RecordBlockForPrincipalAsync(tenantId, employeeId, block.Id, auditAction, next, old, ct);
        }
        if (_delegateNotifier is not null)
        {
            taskTitle ??= (await _planner.GetTasksAsync(tenantId, employeeId, [block.TaskId], ct)).GetValueOrDefault(block.TaskId)?.Title
                ?? string.Empty;
            await _delegateNotifier.BlockWrittenAsync(tenantId, employeeId, delegateId, action, block.Id, taskTitle, block.StartAt,
                block.EndAt, ct);
        }
    }

    /// <summary>True when the client sent a version and the block has moved on since (or the version is not one).</summary>
    private static bool IsStale(PlannedTaskBlock block, string? expectedVersion)
    {
        if (expectedVersion is null)
            return false;
        if (!DateTimeOffset.TryParse(expectedVersion, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.RoundtripKind, out var expected))
            return true;
        return (block.UpdatedAt ?? block.CreatedAt).UtcTicks != expected.UtcTicks;
    }

    private static Result<T> BlockChanged<T>() => Result<T>.Failure(
        "This block was changed by someone else. Refresh and try again.", 409, PlannerErrorCodes.BlockChanged);

    private readonly record struct WriteCheck(Zone Zone, Result<PlannerDayResponse>? Failure);

    /// <summary>Flag on, a valid block inside one editable day (today up to the horizon), no overlap with their other blocks.</summary>
    private async Task<WriteCheck> CheckWriteAsync(Guid tenantId, Guid employeeId, DateTimeOffset start, DateTimeOffset end,
        Guid? exceptBlockId, CancellationToken ct)
    {
        if (!_options.Value.Enabled)
            return new(default, Disabled<PlannerDayResponse>());
        var zone = await ZoneOfAsync(tenantId, employeeId, ct);
        if (zone is null)
            return new(default, NotFound<PlannerDayResponse>());
        if ((end - start).TotalMinutes < MinimumBlockMinutes)
            return new(zone.Value, Result<PlannerDayResponse>.Failure(
                $"A block ends after it starts and lasts at least {MinimumBlockMinutes} minutes.", 400, PlannerErrorCodes.InvalidTime));
        var day = DayOf(start, zone.Value.Info);
        if (DayOf(end.AddTicks(-1), zone.Value.Info) != day)
            return new(zone.Value, Result<PlannerDayResponse>.Failure("A block starts and ends on the same day.", 400,
                PlannerErrorCodes.InvalidTime));
        if (DayCheck(day, TodayIn(zone.Value.Info)) is { } dayFailure)
            return new(zone.Value, dayFailure);
        if (await _planner.OverlapsAsync(tenantId, employeeId, start, end, exceptBlockId, ct))
            return new(zone.Value, Result<PlannerDayResponse>.Failure("This overlaps another planned block.", 409, PlannerErrorCodes.BlockOverlap));
        return new(zone.Value, null);
    }

    /// <summary>The caller's own day that <paramref name="instant"/> falls on, after a write to it (so it is editable).</summary>
    private Task<PlannerDayResponse> ComposeDayOfAsync(Guid tenantId, Guid employeeId, DateTimeOffset instant, Zone zone,
        CancellationToken ct)
        => ComposeAsync(tenantId, employeeId, DayOf(instant, zone.Info), zone, editable: true, maskPrivate: false, ct);

    /// <summary>Null when <paramref name="day"/> can be planned: today up to <see cref="PlanningHorizonDays"/> ahead.</summary>
    private static Result<PlannerDayResponse>? DayCheck(DateOnly day, DateOnly today)
    {
        if (day < today)
            return Result<PlannerDayResponse>.Failure("Past days can't be changed.", 400, PlannerErrorCodes.DayReadOnly);
        if (day > today.AddDays(PlanningHorizonDays))
            return BeyondHorizon<PlannerDayResponse>();
        return null;
    }

    private async Task<PlannerDayResponse> ComposeAsync(Guid tenantId, Guid employeeId, DateOnly day, Zone zone, bool editable,
        bool maskPrivate, CancellationToken ct)
    {
        var (start, end) = PlannerActuals.DayBounds(day, zone.Info);
        var now = _clock.UtcNow;
        var blocks = await _planner.ListBlocksAsync(tenantId, employeeId, start, end, ct);
        var meetings = await _meetings.ListEmployeeDayMeetingsAsync(tenantId, employeeId, start, end, ct);
        var sessions = await _planner.ListSessionsAsync(tenantId, employeeId, start, end, ct);
        var tasks = await _planner.GetTasksAsync(tenantId, employeeId, blocks.Select(b => b.TaskId).Distinct().ToList(), ct);
        var due = await _planner.ListDueAssignedTasksAsync(tenantId, employeeId, day, ct);
        var attendance = await _planner.GetAttendanceAsync(tenantId, employeeId, day, ct);

        var actualByTask = sessions.GroupBy(s => s.TaskId).ToDictionary(g => g.Key,
            g => PlannerActuals.TaskMinutes(g.Select(s => (s.ClockInAt, s.ClockOutAt)), start, end, now));
        var meetingViews = meetings.Select(m =>
        {
            var minutes = PlannerActuals.MeetingMinutesInDay(m.StartAt, m.EndAt, m.IsAllDay, start, end);
            var counts = !m.Cancelled && !m.Declined;
            return new PlannerMeetingView(m.TaskId, m.SeriesId, m.OriginalStart, m.StartAt, m.EndAt,
                maskPrivate && m.IsPrivate ? PrivateMeetingTitle : m.Title, m.IsPrivate, m.Cancelled, m.Declined,
                counts ? minutes : 0, PlannerActuals.MeetingMinutes(minutes, m.Declined, m.Cancelled, ended: now >= m.EndAt));
        }).ToList();
        // An all-day meeting covers the whole day; it does not clash with each planned hour.
        var allDay = meetings.Where(m => m.IsAllDay).Select(m => m.TaskId).ToHashSet();
        var busy = meetingViews.Where(m => !m.Cancelled && !m.Declined && !allDay.Contains(m.TaskId)).ToList();

        var blockViews = blocks.Select(b =>
        {
            var task = tasks.GetValueOrDefault(b.TaskId);
            return new PlannerBlockView(b.Id, b.TaskId, task?.Title ?? string.Empty, b.StartAt, b.EndAt,
                (int)(b.EndAt - b.StartAt).TotalMinutes, actualByTask.GetValueOrDefault(b.TaskId),
                StillAssigned: task?.AssignedToEmployee ?? false,
                OverlapsMeeting: busy.Any(m => m.StartAt < b.EndAt && m.EndAt > b.StartAt));
        }).ToList();

        var planned = blockViews.Sum(b => b.PlannedMinutes) + meetingViews.Sum(m => m.PlannedMinutes);
        var actual = blocks.Select(b => b.TaskId).Distinct().Sum(id => actualByTask.GetValueOrDefault(id)) + meetingViews.Sum(m => m.ActualMinutes);
        return new PlannerDayResponse(day, zone.Id, editable, blockViews, meetingViews,
            due.Select(t => new PlannerDueTaskView(t.TaskId, t.Title, t.DueDate, t.EstimatedHours)).ToList(),
            new PlannerTotals(planned, actual), attendance is null ? 0
                : PlannerActuals.AttendanceMinutes(attendance.ActualStart, attendance.ActualEnd, attendance.WorkedMinutes, attendance.BreakMinutes, now));
    }

    /// <summary>A block's version: its last write as ISO-8601 "O". A move or remove may send it back as expectedVersion.</summary>
    internal static string VersionOf(PlannedTaskBlock block)
        => (block.UpdatedAt ?? block.CreatedAt).ToString("O", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Writer name by user id, for blocks someone other than the employee wrote (CreatedById is the writer's user id).</summary>
    private async Task<IReadOnlyDictionary<Guid, string>> PlannedByNamesAsync(Guid tenantId, Guid employeeId,
        IReadOnlyList<PlannedTaskBlock> blocks, CancellationToken ct)
    {
        if (blocks.Count == 0)
            return new Dictionary<Guid, string>();
        var owner = (await _employees.ListByIdsAsync(tenantId, [employeeId], ct)).GetValueOrDefault(employeeId);
        var writers = blocks.Select(b => b.CreatedById).OfType<Guid>().Where(id => id != Guid.Empty && id != owner?.UserId).Distinct().ToList();
        if (writers.Count == 0)
            return new Dictionary<Guid, string>();
        return (await _employees.GetByUserIdsAsync(tenantId, writers, ct))
            .GroupBy(e => e.UserId)
            .ToDictionary(g => g.Key, g => $"{g.First().FirstName} {g.First().LastName}".Trim());
    }

    private Task<Zone?> ZoneOfAsync(Guid tenantId, Guid employeeId, CancellationToken ct)
        => PlannerZones.ResolveAsync(_employees, _timezones, tenantId, employeeId, ct);

    private DateOnly TodayIn(TimeZoneInfo zone) => PlannerZones.TodayIn(_clock.UtcNow, zone);

    private static DateOnly DayOf(DateTimeOffset instant, TimeZoneInfo zone) => PlannerZones.DayOf(instant, zone);

    private static Result<T> BeyondHorizon<T>() => Result<T>.Failure(
        $"You can plan up to {PlanningHorizonDays} days ahead.", 400, PlannerErrorCodes.BeyondHorizon);

    internal static Result<T> Disabled<T>() => Result<T>.Failure("The planner is not available.", 503, PlannerErrorCodes.Disabled);

    internal static Result<T> NotFound<T>() => Result<T>.Failure(NotFoundMessage, 404, PlannerErrorCodes.NotFound);

    internal static Result<T> InvalidRange<T>() => Result<T>.Failure(
        $"A range runs forwards and covers at most {MaxRangeDays} days.", 400, PlannerErrorCodes.InvalidRange);

    internal const string PrivateTitle = PrivateMeetingTitle;
}

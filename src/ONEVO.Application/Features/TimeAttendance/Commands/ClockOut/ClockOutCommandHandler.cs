using ONEVO.Application.Features.Monitoring.TrayActivation.ServiceInterfaces;
using MediatR;
using ONEVO.Application.Common.Exceptions;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Features.TimeAttendance.DTOs.Responses;
using ONEVO.Application.Features.TimeAttendance.RepositoryInterfaces;
using ONEVO.Application.Features.TimeAttendance.Services;
using ONEVO.Application.Features.WorkManagement.Tasks.RepositoryInterfaces;
using ONEVO.Domain.Features.TimeAttendance.Entities;

namespace ONEVO.Application.Features.TimeAttendance.Commands.ClockOut;

public sealed class ClockOutCommandHandler(
    IAttendanceTodayStateService todayState,
    IAttendanceReadRepository attendance,
    IUnitOfWork unitOfWork,
    ITaskClockingSessionRepository taskSessions,
    ITrayPushNotifier? trayPush = null)
    : IRequestHandler<ClockOutCommand, Result<AttendanceTodayResponse>>
{
    /// <summary>Clock Out was asked for while today has no session but an earlier work day's session is
    /// still open. The client offers the previous-session resolution (a clock-out correction) instead.</summary>
    public const string PreviousWorkdaySessionOpen = "previous_workday_session_open";

    public async Task<Result<AttendanceTodayResponse>> Handle(
        ClockOutCommand _, CancellationToken ct)
    {
        var contextResult = await todayState.ResolveContextAsync(ct);
        if (!contextResult.IsSuccess)
            return ToTodayFailure(contextResult);

        return await HandleForContextAsync(contextResult.Value!, ct);
    }

    public async Task<Result<AttendanceTodayResponse>> HandleForContextAsync(
        AttendanceTodayContext context, CancellationToken ct)
    {
        try
        {
            var mutation = await unitOfWork.ExecuteInTransactionAsync(
                transactionCt => MutateAsync(context, transactionCt), ct);

            if (!mutation.IsSuccess)
                return Result<AttendanceTodayResponse>.Failure(
                    mutation.Error!, mutation.StatusCode ?? 400);
        }
        catch (ConcurrencyConflictException)
        {
            return Result<AttendanceTodayResponse>.Conflict(
                "Attendance for this work day was just updated by another request. Please refresh and try again.");
        }

        // After commit, so the tray re-reads the committed state.
        if (trayPush is not null)
            await trayPush.NotifyUserAsync(
                context.Employee.TenantId, context.Employee.UserId, TrayPushMessages.AttendanceChanged, ct);

        return await todayState.GetTodayAsync(context.Employee.TenantId, context.Employee.UserId, ct);
    }

    private async Task<Result<bool>> MutateAsync(
        AttendanceTodayContext context,
        CancellationToken ct)
    {
        var record = await attendance.GetTrackedRecordAsync(
            context.Employee.TenantId,
            context.Employee.Id,
            context.WorkDate,
            ct);

        if (record is null || record.ActualStart is null)
        {
            // A session left open on an earlier work day is never closed here: stamping "now" on it
            // would count the whole gap as worked time. It is resolved through a clock-out correction.
            var previousOpen = await attendance.GetOldestOpenRecordBeforeAsync(
                context.Employee.TenantId, context.Employee.Id, context.WorkDate, ct);
            return Result<bool>.Conflict(previousOpen is not null
                ? PreviousWorkdaySessionOpen
                : "not_clocked_in");
        }

        if (record.ActualEnd is not null)
            return Result<bool>.Conflict("already_clocked_out");

        var hasOpenBreak = await attendance.HasOpenBreakAsync(
            context.Employee.TenantId,
            context.Employee.Id,
            context.LocalDayWindow.Start,
            context.LocalDayWindow.End,
            ct);
        if (hasOpenBreak)
            return Result<bool>.Conflict("open_break_must_be_ended_before_clock_out");

        // A break left open on an earlier day (app closed mid-break) is not today's break and the
        // tray does not show it, so close it at that day's end instead of blocking the clock-out.
        var historicalOpenBreak = await attendance.GetAnyOpenBreakTrackedAsync(
            context.Employee.TenantId,
            context.Employee.Id,
            ct);
        if (historicalOpenBreak is not null && historicalOpenBreak.BreakStart < context.LocalDayWindow.Start)
            AttendanceTodayStateService.CloseStaleBreak(historicalOpenBreak, context.TimeZone, context.UtcNow);

        var openTaskSessions = await taskSessions.GetOpenSessionsForEmployeeAsync(
            context.Employee.TenantId, context.Employee.Id, ct);
        if (openTaskSessions.Count > 0)
            return Result<bool>.Conflict(BuildOpenTaskSessionMessage(openTaskSessions));

        var completedBreakMinutes = await attendance.SumCompletedBreakMinutesAsync(
            context.Employee.TenantId,
            context.Employee.Id,
            context.LocalDayWindow.Start,
            context.LocalDayWindow.End,
            ct);
        var workedMinutes = Math.Max(
            0,
            (int)(context.UtcNow - record.ActualStart.Value).TotalMinutes - completedBreakMinutes);

        record.ActualEnd = context.UtcNow;
        record.BreakMinutes = completedBreakMinutes;
        record.WorkedMinutes = workedMinutes;
        // Short hours is retired: missing time is judged as late/early/over-break under the clock-in policy.
        record.Status = AttendanceRecord.StatusClockedOut;
        record.UpdatedAt = context.UtcNow;

        await attendance.SaveChangesAsync(ct);
        return Result<bool>.Success(true);
    }

    private static string BuildOpenTaskSessionMessage(IReadOnlyList<OpenEmployeeTaskSession> openTaskSessions)
    {
        var taskNames = string.Join(", ", openTaskSessions.Select(session => $"'{session.TaskTitle}'"));
        return openTaskSessions.Count == 1
            ? $"Task {taskNames} is still running. Push it before clocking out for the day."
            : $"Tasks {taskNames} are still running. Push them before clocking out for the day.";
    }

    private static Result<AttendanceTodayResponse> ToTodayFailure(
        Result<AttendanceTodayContext> contextResult)
        => Result<AttendanceTodayResponse>.Failure(
            contextResult.Error!, contextResult.StatusCode ?? 400);
}

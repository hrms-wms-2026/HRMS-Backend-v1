using Microsoft.Extensions.Options;
using ONEVO.Application.Common.Helpers;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Leave.Blackout.Helpers;
using ONEVO.Application.Features.Leave.Blackout.Services;
using ONEVO.Application.Features.Leave.Calendar.Helpers;
using ONEVO.Application.Features.Leave.Calendar.Services;
using ONEVO.Application.Features.Leave.Cancellation.Options;
using ONEVO.Application.Features.Leave.Entitlement.Helpers;
using ONEVO.Application.Features.Leave.Entitlement.Mappers;
using ONEVO.Application.Features.Leave.Entitlement.RepositoryInterfaces;
using ONEVO.Application.Features.Leave.Policy.RepositoryInterfaces;
using ONEVO.Application.Features.Leave.Policy.Services;
using ONEVO.Application.Features.Leave.Request.DTOs.Responses;
using ONEVO.Application.Features.Leave.Request.Helpers;
using ONEVO.Application.Features.Leave.Request.Options;
using ONEVO.Application.Features.Leave.Request.RepositoryInterfaces;
using ONEVO.Application.Features.Leave.Type.RepositoryInterfaces;
using ONEVO.Application.Features.TimeAttendance.Schedules;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Domain.Features.Leave.Common;
using ONEVO.Domain.Features.Leave.Entitlement.Entities;
using ONEVO.Domain.Features.Leave.Type.Entities;
using ONEVO.Domain.Common;

namespace ONEVO.Application.Features.Leave.Request.Services;

public sealed record LeaveRequestEvaluation(
    Employee TargetEmployee,
    LeaveType LeaveType,
    LeaveEntitlement Entitlement,
    Guid PolicyVersionId,
    string ApprovalMode,
    decimal TotalHours,
    decimal PaidHours,
    decimal UnpaidHours,
    decimal ExceedsBalanceByHours,
    IReadOnlyList<DateOnly> CountedDates,
    IReadOnlyList<decimal> HoursByDate,
    decimal CurrentRemaining,
    bool NoticePeriodMissed,
    IReadOnlyList<LeaveRequestWarningResponse> Warnings,
    IReadOnlyList<LeaveRequestCalendarConflict> CalendarConflicts,
    decimal? TeamAbsencePercent,
    LeaveApproverResolution Approvers);

/// <summary>Evaluation for an existing request (approver edits its dates, plan L1) or an approver-created backdated
/// leave (alert convert-to-leave, plan E2). <see cref="ExcludeRequestId"/> leaves that request out of the overlap
/// check; <see cref="ReleasedPendingHours"/> are its own reserved hours, added back to the balance it is checked
/// against; <see cref="AllowBackdated"/> bypasses only AllowBackdatedRequests; <see cref="DocumentsOnFile"/> counts
/// documents already attached (they satisfy the document rule and are not re-checked for availability).</summary>
public sealed record LeaveEvaluationOverrides(
    Guid? ExcludeRequestId = null, decimal ReleasedPendingHours = 0m, bool AllowBackdated = false, int DocumentsOnFile = 0);

public sealed class LeaveRequestSubmissionEvaluator
{
    private readonly IEmployeeRepository _employees;
    private readonly ILeaveTypeRepository _leaveTypes;
    private readonly ILeaveEntitlementRepository _entitlements;
    private readonly ILeavePolicyRepository _policies;
    private readonly ILeavePolicyResolver _resolver;
    private readonly ILeaveRequestRepository _requests;
    private readonly LeaveRequestHourCalculator _hourCalculator;
    private readonly ILeaveCalendarHolidayProvider _holidays;
    private readonly ILeaveApproverResolver _approvers;
    private readonly ILeaveRequestConflictProvider _conflicts;
    private readonly ILeaveTeamAbsenceWarningService _teamAbsence;
    private readonly ILeaveBlackoutWarningService _blackouts;
    private readonly IEmployeeWorkScheduleProvider _workSchedules;
    private readonly IDateTimeProvider _clock;
    private readonly LeaveRequestOptions _options;

    public LeaveRequestSubmissionEvaluator(
        IEmployeeRepository employees,
        ILeaveTypeRepository leaveTypes,
        ILeaveEntitlementRepository entitlements,
        ILeavePolicyRepository policies,
        ILeavePolicyResolver resolver,
        ILeaveRequestRepository requests,
        LeaveRequestHourCalculator hourCalculator,
        ILeaveCalendarHolidayProvider holidays,
        ILeaveApproverResolver approvers,
        ILeaveRequestConflictProvider conflicts,
        ILeaveTeamAbsenceWarningService teamAbsence,
        ILeaveBlackoutWarningService blackouts,
        IEmployeeWorkScheduleProvider workSchedules,
        IDateTimeProvider clock,
        IOptions<LeaveRequestOptions> options)
    {
        _employees = employees;
        _leaveTypes = leaveTypes;
        _entitlements = entitlements;
        _policies = policies;
        _resolver = resolver;
        _requests = requests;
        _hourCalculator = hourCalculator;
        _holidays = holidays;
        _approvers = approvers;
        _conflicts = conflicts;
        _teamAbsence = teamAbsence;
        _blackouts = blackouts;
        _workSchedules = workSchedules;
        _clock = clock;
        _options = options.Value;
    }

    public async Task<Result<LeaveRequestEvaluation>> EvaluateAsync(
        Guid tenantId,
        Guid requesterUserId,
        Guid? onBehalfEmployeeId,
        Guid leaveTypeId,
        DateTimeOffset startAt,
        DateTimeOffset endAt,
        string? reason,
        IReadOnlyList<Guid> fileRecordIds,
        CancellationToken ct,
        LeaveEvaluationOverrides? overrides = null)
    {
        var requester = await _employees.GetByUserIdAsync(tenantId, requesterUserId, ct);
        if (requester is null)
            return Result<LeaveRequestEvaluation>.NotFound(LeaveRequestMessages.NoEmployeeRecord);

        var target = onBehalfEmployeeId is { } employeeId
            ? await _employees.GetByIdAsync(tenantId, employeeId, ct)
            : requester;
        if (target is null)
            return Result<LeaveRequestEvaluation>.NotFound(LeaveRequestMessages.EmployeeNotFound);

        if (endAt <= startAt)
            return Result<LeaveRequestEvaluation>.Failure(LeaveRequestMessages.EndAtNotAfterStartAt);

        if (target.LegalEntityId is not Guid legalEntityId)
            return Result<LeaveRequestEvaluation>.Failure(LeaveRequestMessages.NoEntitlement);

        var legalEntities = await _policies.ListActiveLegalEntitiesByIdsAsync(tenantId, [legalEntityId], ct);
        var legalEntity = legalEntities.FirstOrDefault();
        if (legalEntity is null)
            return Result<LeaveRequestEvaluation>.Failure(LeaveRequestMessages.WorkWindowRequired);

        var zone = LeaveCancellationOptions.ResolveTimezone(legalEntity.Timezone) ?? TimeZoneInfo.Utc;
        // LeaveRequestHourCalculator is a naive clock-time helper: pass local wall time with Offset Zero.
        var startLocal = LeaveRequestHourCalculator.ToNaiveLocalClock(startAt, zone);
        var endLocal = LeaveRequestHourCalculator.ToNaiveLocalClock(endAt, zone);

        var startDate = DateOnly.FromDateTime(startLocal.UtcDateTime);
        var endDate = DateOnly.FromDateTime(endLocal.UtcDateTime);

        // Hours follow the employee's own schedule day by day (legal entity hours when they have none).
        // The "work window required" rule is checked on the schedule in force on the request's start date.
        var workSchedules = await _workSchedules.LoadAsync(tenantId, [target.Id], endDate, ct);
        EffectiveWorkSchedule ScheduleFor(DateOnly date) => workSchedules.For(target.Id, legalEntity, date);
        var startSchedule = ScheduleFor(startDate);
        var workDayHours = WorkDayHoursCalculator.TryCompute(startSchedule.Start, startSchedule.End, startSchedule.BreakMinutes);
        if (workDayHours is not > 0m)
            return Result<LeaveRequestEvaluation>.Failure(LeaveRequestMessages.WorkWindowRequired);

        if (startDate.Year != endDate.Year)
            return Result<LeaveRequestEvaluation>.Failure(LeaveRequestMessages.CrossYear);

        if (startDate < _clock.Today && !_options.AllowBackdatedRequests && overrides?.AllowBackdated != true)
            return Result<LeaveRequestEvaluation>.Failure(LeaveRequestMessages.StartInPast);

        var rangeDays = endDate.DayNumber - startDate.DayNumber + 1;
        if (rangeDays > _options.MaximumRequestRangeDays)
            return Result<LeaveRequestEvaluation>.Failure(LeaveRequestMessages.RangeExceeded);

        var overlaps = overrides?.ExcludeRequestId is { } excluded
            ? await _requests.HasOverlappingPendingOrApprovedRequestExceptAsync(tenantId, target.Id, startAt, endAt, excluded, ct)
            : await _requests.HasOverlappingPendingOrApprovedRequestAsync(tenantId, target.Id, startAt, endAt, ct);
        if (overlaps)
            return Result<LeaveRequestEvaluation>.Conflict(LeaveRequestMessages.Overlap);

        var leaveType = await _leaveTypes.GetByIdAsync(tenantId, leaveTypeId, ct);
        if (leaveType is null || !leaveType.IsActive)
            return Result<LeaveRequestEvaluation>.NotFound("The selected leave type no longer exists.");

        if (leaveType.ApplicableGender is LeaveGenderRestrictions.Male or LeaveGenderRestrictions.Female
            && !string.Equals(target.Gender, leaveType.ApplicableGender, StringComparison.OrdinalIgnoreCase))
        {
            return Result<LeaveRequestEvaluation>.Failure(LeaveRequestMessages.GenderRestricted);
        }

        var policy = await _resolver.ResolveAsync(tenantId, target.Id, leaveTypeId, startDate, ct);
        if (policy is null)
            return Result<LeaveRequestEvaluation>.Failure(LeaveRequestMessages.NoEntitlement);
        var rules = policy.Version;

        var entitlement = await _entitlements.GetTrackedByEmployeeTypeYearAsync(
            tenantId, target.Id, leaveTypeId, startDate.Year, ct);
        entitlement ??= new LeaveEntitlement
        {
            Id = SequentialGuid.NewId(),
            TenantId = tenantId,
            EmployeeId = target.Id,
            LeaveTypeId = leaveTypeId,
            Year = startDate.Year,
            Source = LeaveEntitlementSources.Auto,
            LeavePolicyId = policy.PolicyId,
            LeavePolicyVersionId = rules.Id,
            CreatedAt = _clock.UtcNow
        };

        var holidayRows = await _holidays.ListHolidaysAsync(
            tenantId, [legalEntityId], startDate, endDate, ct);
        var holidays = LeaveCalendarHolidayDates.DistinctDates(holidayRows);
        var calculated = _hourCalculator.Calculate(new LeaveRequestHourCalculationInput(
            startLocal,
            endLocal,
            ScheduleFor,
            holidays));
        if (calculated.TotalHours == 0m)
            return Result<LeaveRequestEvaluation>.Failure(LeaveRequestMessages.NoWorkingDays);

        if (rules.MinRequestHours > 0m && calculated.TotalHours < rules.MinRequestHours)
            return Result<LeaveRequestEvaluation>.Failure(LeaveRequestMessages.BelowMinimumHours(rules.MinRequestHours));

        if (rules.MaxRequestHours is { } maxHours && calculated.TotalHours > maxHours)
            return Result<LeaveRequestEvaluation>.Failure(LeaveRequestMessages.AboveMaximumHours(maxHours));

        if (policy.Blackouts.Any(p => p.StartDate <= endDate && p.EndDate >= startDate))
            return Result<LeaveRequestEvaluation>.Failure(LeaveRequestMessages.Blackout);

        if (_options.RequireReason && string.IsNullOrWhiteSpace(reason))
            return Result<LeaveRequestEvaluation>.Failure("A reason is required for this leave request.");

        var documentAfter = leaveType.DocumentRequiredAfterHours;
        var needsDocument = leaveType.RequiresDocument
            && (documentAfter is not { } after || calculated.TotalHours > after);
        if (needsDocument && fileRecordIds.Count == 0 && (overrides?.DocumentsOnFile ?? 0) == 0)
        {
            return Result<LeaveRequestEvaluation>.Failure(
                LeaveRequestMessages.DocumentRequired(leaveType.Name, documentAfter));
        }

        if (!await _requests.AreAvailableFileRecordsAsync(tenantId, requesterUserId, fileRecordIds, ct))
            return Result<LeaveRequestEvaluation>.Failure(LeaveRequestMessages.FileNotAvailable);

        var carryPolicy = await _resolver.ResolveAsync(
            tenantId, target.Id, leaveTypeId, LeaveCarryExpiry.ResolutionDate(startDate.Year), ct);
        var expiry = LeaveCarryExpiry.For(carryPolicy, startDate.Year);
        var carry = LeaveEntitlementMapper.EffectiveCarry(entitlement.CarriedForwardHours, expiry, _clock.Today);
        var currentRemaining = LeaveEntitlementMapper.Remaining(
            entitlement.TotalHours, carry, entitlement.UsedHours, entitlement.PendingHours - (overrides?.ReleasedPendingHours ?? 0m));

        decimal paidHours;
        decimal unpaidHours;
        decimal exceedsBalanceByHours;
        if (!leaveType.IsPaid)
        {
            paidHours = 0m;
            unpaidHours = calculated.TotalHours;
            exceedsBalanceByHours = 0m;
        }
        else
        {
            paidHours = calculated.TotalHours;
            unpaidHours = 0m;
            exceedsBalanceByHours = Math.Max(0m, calculated.TotalHours - currentRemaining);
        }

        var warnings = new List<LeaveRequestWarningResponse>();
        var noticeDays = rules.MinimumNoticeDays;
        var noticeMissed = noticeDays > 0 && startDate < _clock.Today.AddDays(noticeDays);
        if (noticeMissed)
            warnings.Add(new LeaveRequestWarningResponse("notice_period_missed", LeaveRequestMessages.NoticeMissed(noticeDays)));

        var approvers = await _approvers.ResolveAsync(tenantId, target.Id, startDate, endDate, ct);
        if (rules.ApprovalMode != LeaveApprovalModes.None && approvers.Approvers.Count == 0)
            return Result<LeaveRequestEvaluation>.Failure(LeaveRequestMessages.NoApprover);

        var calendarConflicts = await _conflicts.ListConflictsAsync(tenantId, target.Id, startDate, endDate, ct);
        var teamWarning = await _teamAbsence.BuildWarningAsync(
            tenantId, target.Id, startDate, endDate, rules.MaxTeamAbsencePercent, ct);
        if (teamWarning is not null)
            warnings.Add(new LeaveRequestWarningResponse("team_absence", teamWarning.Message));

        // Company blackout days (MTG-12): a warning only, the employee can still submit (DEC-130). Policy
        // blackouts above stay a hard failure.
        var blackouts = await _blackouts.FindMatchingAsync(
            tenantId, target.LegalEntityId, target.DepartmentId, leaveTypeId, startDate, endDate, ct);
        if (blackouts.Count > 0)
            warnings.Add(new LeaveRequestWarningResponse(LeaveBlackoutRules.WarningCode, LeaveBlackoutRules.EmployeeWarning(blackouts)));

        return Result<LeaveRequestEvaluation>.Success(new LeaveRequestEvaluation(
            target,
            leaveType,
            entitlement,
            rules.Id,
            rules.ApprovalMode,
            calculated.TotalHours,
            paidHours,
            unpaidHours,
            exceedsBalanceByHours,
            calculated.CountedShiftStartDates,
            calculated.HoursByShiftStartDate,
            currentRemaining,
            noticeMissed,
            warnings,
            calendarConflicts,
            teamWarning?.TeamAbsencePercent,
            approvers));
    }
}

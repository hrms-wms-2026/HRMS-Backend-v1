using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.Employee.Access;
using ONEVO.Application.Features.OrgStructure.RepositoryInterfaces;
using ONEVO.Application.Features.TimeAttendance.Shifts;
using ONEVO.Application.Features.TimeAttendance.Schedules.DTOs;
using ONEVO.Application.Features.TimeAttendance.Services;
using CommonEmployees = ONEVO.Application.Common.RepositoryInterfaces.IEmployeeRepository;

namespace ONEVO.Application.Features.TimeAttendance.Schedules.Queries.GetEmployeeWorkSchedule;

/// <summary>
/// The employee's work schedule card. Anyone who may view the employee (themselves or their management
/// coverage, IEmployeeViewAccess - the same rule as GET employees/{id}) sees it; CanEdit says whether the
/// caller may also change it.
/// </summary>
public sealed class GetEmployeeWorkScheduleQueryHandler(
    ICurrentUser currentUser,
    IEmployeeViewAccess viewAccess,
    IEmployeeWorkScheduleAccess editAccess,
    CommonEmployees employees,
    ILegalEntityRepository legalEntities,
    IEmployeeWorkScheduleRepository schedules,
    IDateTimeProvider clock,
    ShiftScheduleReader? shiftReader = null) : IRequestHandler<GetEmployeeWorkScheduleQuery, Result<EmployeeWorkScheduleResponse>>
{
    public async Task<Result<EmployeeWorkScheduleResponse>> Handle(GetEmployeeWorkScheduleQuery request, CancellationToken ct)
    {
        if (!await viewAccess.CanViewAsync(request.EmployeeId, ct))
            return Result<EmployeeWorkScheduleResponse>.Forbidden();

        var tenantId = currentUser.TenantId;
        var loaded = await EmployeeWorkScheduleTarget.LoadAsync(employees, legalEntities, clock.UtcNow, tenantId, request.EmployeeId, ct);
        if (!loaded.IsSuccess)
            return Result<EmployeeWorkScheduleResponse>.Failure(loaded.Error!, loaded.StatusCode ?? 400);
        var target = loaded.Value!;
        var today = target.Today;

        var versions = (await schedules.ListForEmployeeAsync(tenantId, request.EmployeeId, ct))
            .OrderBy(v => v.EffectiveFrom)
            .ToList();

        // A temporary shift that runs today replaces the regular schedule on the card; one-day changes are only on the
        // Shifts screen.
        var set = shiftReader is null ? null : await shiftReader.LoadAsync(target.LegalEntity.Id, [request.EmployeeId], ct);
        var temporary = set?.Of(request.EmployeeId).Overrides.FirstOrDefault(o => !o.IsDay && o.Covers(today));
        var effective = set is null
            ? EmployeeWorkScheduleSelector.Pick(versions, target.LegalEntity, today)
            : EmployeeWorkScheduleSelector.Pick(versions, temporary is null ? [] : [temporary], target.LegalEntity, today, set.Shifts);
        var applying = EmployeeWorkScheduleSelector.Applying(versions, today);
        var current = Day(effective, temporary?.StartsOn ?? applying?.EffectiveFrom, temporary?.EndsOn);
        var companyDefault = Day(EffectiveWorkSchedule.FromLegalEntity(target.LegalEntity), null);

        var versionDtos = versions
            .Select((v, i) =>
            {
                // A shift's hours can change while the version runs: show the latest that applied to it, up to today.
                var last = i + 1 < versions.Count ? versions[i + 1].EffectiveFrom.AddDays(-1) : DateOnly.MaxValue;
                var shownOn = v.EffectiveFrom > today ? v.EffectiveFrom : last < today ? last : today;
                var shift = v.ShiftId is Guid shiftId ? set?.Shifts.GetValueOrDefault(shiftId) : null;
                var hours = shift?.On(shownOn);
                return new EmployeeWorkScheduleVersionDto(
                    v.Id,
                    v.EffectiveFrom,
                    v.UsesCompanyDefault,
                    hours?.Start ?? v.Start,
                    hours?.End ?? v.End,
                    hours?.BreakMinutes ?? v.BreakMinutes,
                    v.UsesCompanyDefault ? [] : AttendanceScheduleResolver.ParseWorkingDays(v.WorkingDays).Order().ToList(),
                    v.EffectiveFrom >= today,
                    shift?.Shift.Name,
                    shift?.Shift.Colour);
            })
            .ToList();

        var canEdit = await editAccess.CanEditAsync(request.EmployeeId, ct);

        return Result<EmployeeWorkScheduleResponse>.Success(
            new EmployeeWorkScheduleResponse(current, versionDtos, companyDefault, today, canEdit));
    }

    private static EmployeeWorkScheduleDay Day(EffectiveWorkSchedule schedule, DateOnly? effectiveFrom, DateOnly? endsOn = null) =>
        new(schedule.Start, schedule.End, schedule.BreakMinutes, schedule.WorkingDays.Order().ToList(), schedule.Source, effectiveFrom,
            schedule.ShiftName, schedule.ShiftColour, endsOn);
}

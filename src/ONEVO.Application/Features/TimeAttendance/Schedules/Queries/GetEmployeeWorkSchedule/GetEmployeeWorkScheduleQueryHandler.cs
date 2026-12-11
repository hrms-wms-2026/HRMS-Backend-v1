using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.Employee.Access;
using ONEVO.Application.Features.OrgStructure.RepositoryInterfaces;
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
    IDateTimeProvider clock) : IRequestHandler<GetEmployeeWorkScheduleQuery, Result<EmployeeWorkScheduleResponse>>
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

        var effective = EmployeeWorkScheduleSelector.Pick(versions, target.LegalEntity, today);
        var applying = versions.LastOrDefault(v => v.EffectiveFrom <= today);
        var current = Day(effective, applying?.EffectiveFrom);
        var companyDefault = Day(EffectiveWorkSchedule.FromLegalEntity(target.LegalEntity), null);

        var versionDtos = versions
            .Select(v => new EmployeeWorkScheduleVersionDto(
                v.Id,
                v.EffectiveFrom,
                v.UsesCompanyDefault,
                v.Start,
                v.End,
                v.BreakMinutes,
                v.UsesCompanyDefault ? [] : AttendanceScheduleResolver.ParseWorkingDays(v.WorkingDays).Order().ToList(),
                v.EffectiveFrom >= today))
            .ToList();

        var canEdit = await editAccess.CanEditAsync(request.EmployeeId, ct);

        return Result<EmployeeWorkScheduleResponse>.Success(
            new EmployeeWorkScheduleResponse(current, versionDtos, companyDefault, today, canEdit));
    }

    private static EmployeeWorkScheduleDay Day(EffectiveWorkSchedule schedule, DateOnly? effectiveFrom) =>
        new(schedule.Start, schedule.End, schedule.BreakMinutes, schedule.WorkingDays.Order().ToList(), schedule.Source, effectiveFrom);
}

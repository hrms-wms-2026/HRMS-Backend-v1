using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Calendar.RepositoryInterfaces;
using ONEVO.Application.Features.CoreHr.Employee.Models;
using ONEVO.Application.Features.Leave.Calendar.Services;
using ONEVO.Application.Features.Leave.Request.RepositoryInterfaces;
using ONEVO.Application.Features.TimeAttendance.Schedules;
using ONEVO.Application.Features.TimeAttendance.Services;
using ONEVO.Application.Features.WorkManagement.WeeklyProgress.Services;
using ONEVO.Domain.Features.Leave.Request.Entities;

namespace ONEVO.Application.Features.TimeAttendance.Shifts;

/// <summary>Loads holidays and the approved leave the caller may see, and turns a schedule into grid days.</summary>
public sealed class ShiftCalendarReader(
    ICurrentUser currentUser, ICalendarEventRepository events, ILeaveRequestReadRepository leaveRequests,
    ILeaveVisibilityScopeProvider leaveScopes)
{
    public async Task<ShiftCalendar> LoadAsync(
        ShiftCompany company, IReadOnlyList<ShiftPerson> people, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var holidays = (await events.ListHolidayDatesAsync(currentUser.TenantId, from, to, ct)).ToHashSet();

        // Someone who may see a person's shifts may still not see their leave; that day then just shows the shift.
        var scope = (await leaveScopes.ResolveForCurrentUserAsync(ct)).Scope;
        var ids = scope is null ? [] : people
            .Where(p => EmployeeVisibilityScopeMatcher.Includes(scope, p.Id, p.PositionId, p.DepartmentId, company.Id))
            .Select(p => p.Id).ToList();
        var leave = ids.Count == 0 ? [] : await leaveRequests.ListApprovedCoveringAsync(currentUser.TenantId, ids, from, to, ct);
        return new ShiftCalendar(company, holidays, leave.ToLookup(l => l.EmployeeId));
    }
}

public sealed class ShiftCalendar(ShiftCompany company, IReadOnlySet<DateOnly> holidays, ILookup<Guid, LeaveRequest> leave)
{
    private readonly TimeZoneInfo _zone = AttendancePeriodCalculator.ResolveTimezone(company.LegalEntity.Timezone);

    public IReadOnlyList<ShiftCell> Days(ShiftPerson person, EmployeeWorkScheduleLookup schedules, DateOnly from, int count)
    {
        EffectiveWorkSchedule On(DateOnly date) => schedules.For(person.Id, company.LegalEntity, date);
        var leaveHours = LeaveWorkWindow.HoursByDate(
            leave[person.Id], from, from.AddDays(count - 1), _zone, date => (On(date).Start, On(date).End));
        return Enumerable.Range(0, count).Select(from.AddDays).Select(date => Cell(person, On(date), date, leaveHours)).ToList();
    }

    /// <summary>Approved leave that ends on or after <paramref name="from"/>, in the company's local dates.</summary>
    public IReadOnlyList<ShiftLeave> LeaveOf(Guid employeeId, DateOnly from) => leave[employeeId]
        .Select(l => new ShiftLeave(Local(l.StartAt), Local(l.EndAt.AddTicks(-1))))
        .Where(l => l.To >= from)
        .OrderBy(l => l.From)
        .ToList();

    private DateOnly Local(DateTimeOffset at) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(at, _zone).DateTime);

    private ShiftCell Cell(ShiftPerson person, EffectiveWorkSchedule s, DateOnly date, Dictionary<DateOnly, decimal?> leaveHours)
    {
        var oneDay = s.Kind == EffectiveWorkSchedule.KindDay;
        if (!person.IsEmployedOn(date))
            return Empty(ShiftCell.None, null);
        if (holidays.Contains(date) && !s.WorksOnHoliday)
            return Empty(ShiftCell.Holiday, "Holiday");
        if (!s.IsWorkingOn(date))
            return Empty(ShiftCell.Off, ShiftText.Off);

        var onLeave = leaveHours.TryGetValue(date, out var hours);
        return onLeave && hours is null
            ? Empty(ShiftCell.Leave, "Time off")
            : new ShiftCell(
                date, s.ShiftId is null ? ShiftCell.Hours : ShiftCell.Shift, ShiftText.Name(s), s.ShiftColour,
                s.Start, s.End, s.ShiftId, oneDay, onLeave);

        // Leave hides the hours but the cell still says a one-day change exists, so HR can take it back.
        ShiftCell Empty(string state, string? name) => new(date, state, name, null, null, null, s.ShiftId, oneDay, false);
    }
}

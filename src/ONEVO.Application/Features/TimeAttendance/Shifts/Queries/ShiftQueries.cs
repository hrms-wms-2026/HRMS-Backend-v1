using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.TimeAttendance.Schedules;
using ONEVO.Application.Features.TimeAttendance.Shifts.Commands;

namespace ONEVO.Application.Features.TimeAttendance.Shifts.Queries;

public sealed record ListShiftsQuery(Guid LegalEntityId) : IRequest<Result<IReadOnlyList<ShiftResponse>>>;

/// <param name="ShiftId">Only people who have this shift, as their regular shift or on one of the days.</param>
/// <param name="CompanyHours">The same for people on company hours; ignored when a shift is given.</param>
public sealed record GetShiftWeekQuery(
    Guid LegalEntityId, DateOnly? From, DateOnly? To, string? Search, Guid? DepartmentId, int Page, int PageSize,
    Guid? ShiftId = null, bool CompanyHours = false) : IRequest<Result<ShiftWeekResponse>>;

public sealed record ListShiftPeopleQuery(Guid LegalEntityId) : IRequest<Result<ShiftPeopleResponse>>;

public sealed record GetShiftHistoryQuery(Guid LegalEntityId, Guid EmployeeId) : IRequest<Result<ShiftHistoryResponse>>;

public sealed class ListShiftsQueryHandler(ICurrentUser currentUser, IShiftAccess access, IShiftRepository shifts)
    : IRequestHandler<ListShiftsQuery, Result<IReadOnlyList<ShiftResponse>>>
{
    public async Task<Result<IReadOnlyList<ShiftResponse>>> Handle(ListShiftsQuery request, CancellationToken ct)
    {
        var allowed = await access.ViewAsync(request.LegalEntityId, ct);
        if (!allowed.IsSuccess)
            return Result<IReadOnlyList<ShiftResponse>>.Failure(allowed.Error!, allowed.StatusCode ?? 400);
        var company = allowed.Value!;

        var list = await shifts.ListAsync(currentUser.TenantId, request.LegalEntityId, ct);
        var onShift = company.CanManage
            ? await shifts.ListEmployeesOnShiftsAsync(currentUser.TenantId, list.Select(s => s.Shift.Id).ToList(), company.Today, ct)
            : null;
        return Result<IReadOnlyList<ShiftResponse>>.Success(
            list.Select(s => ShiftMapper.ToResponse(s, company.Today, onShift?[s.Shift.Id].Count)).ToList());
    }
}

public sealed class GetShiftWeekQueryHandler(
    ICurrentUser currentUser, IShiftAccess access, IShiftRepository shifts, ShiftScheduleReader reader, ShiftCalendarReader calendars)
    : IRequestHandler<GetShiftWeekQuery, Result<ShiftWeekResponse>>
{
    private const int MaxPageSize = 100;
    private const int MaxDays = 31;

    public async Task<Result<ShiftWeekResponse>> Handle(GetShiftWeekQuery request, CancellationToken ct)
    {
        var allowed = await access.ViewAsync(request.LegalEntityId, ct);
        if (!allowed.IsSuccess)
            return Result<ShiftWeekResponse>.Failure(allowed.Error!, allowed.StatusCode ?? 400);
        var company = allowed.Value!;

        // Without an end date it is the whole week the start (or today) is in.
        var from = request is { From: { } start, To: not null } ? start : ShiftWeek.StartOf(request.From ?? company.Today);
        var to = request is { From: not null, To: { } end } ? end : from.AddDays(6);
        if (from.Year is < 2000 or > 2099 || to.Year is < 2000 or > 2099)
            return Result<ShiftWeekResponse>.Failure("Choose dates between 2000 and 2099.");
        var dayCount = to.DayNumber - from.DayNumber + 1;
        if (dayCount is < 1 or > MaxDays)
            return Result<ShiftWeekResponse>.Failure($"Choose a range of 1 to {MaxDays} days.");

        var everyone = (await shifts.ListPeopleAsync(currentUser.TenantId, company.Id, null, ct))
            .Where(p => company.CanSee(p.Id)).ToList();
        var search = request.Search?.Trim();
        var matching = everyone
            .Where(p => request.DepartmentId is not Guid department || p.DepartmentId == department)
            .Where(p => string.IsNullOrEmpty(search)
                || p.Name.Contains(search, StringComparison.OrdinalIgnoreCase)
                || p.EmployeeNumber.Contains(search, StringComparison.OrdinalIgnoreCase))
            .ToList();

        // The Regular shift column speaks about today, or about the nearest day of another range.
        var reference = company.Today < from ? from : company.Today > to ? to : company.Today;
        ShiftScheduleSet? all = null;
        if (request.ShiftId is not null || request.CompanyHours)
        {
            all = await reader.LoadAsync(company.Id, matching.Select(p => p.Id).ToList(), ct);
            matching = matching.Where(p => HasSchedule(p, all)).ToList();
        }
        var pageSize = Math.Clamp(request.PageSize, 1, MaxPageSize);
        var page = Math.Clamp(request.Page, 1, Math.Max(1, (matching.Count + pageSize - 1) / pageSize));
        var people = matching.Skip((page - 1) * pageSize).Take(pageSize).ToList();

        var set = all ?? await reader.LoadAsync(company.Id, people.Select(p => p.Id).ToList(), ct);
        var calendar = await calendars.LoadAsync(company, people, from, to, ct);
        var rows = people.Select(person =>
        {
            var own = set.Of(person.Id);
            var temporary = own.Overrides.Where(o => !o.IsDay && o.EndsOn >= reference && o.StartsOn <= to).MinBy(o => o.StartsOn);
            return new ShiftWeekRow(
                person.Id, person.Name, person.EmployeeNumber, person.Department, person.AvatarFileId,
                ShiftScheduleReader.Regular(own, set, company.LegalEntity, reference),
                temporary is null ? null : ShiftScheduleReader.Temporary(temporary, set, reference),
                calendar.Days(person, set.Lookup(own), from, dayCount));
        }).ToList();

        return Result<ShiftWeekResponse>.Success(new ShiftWeekResponse(
            from, to, company.Today, company.CanManage, matching.Count, page, pageSize, ShiftPeople.Departments(everyone), rows));

        bool HasSchedule(ShiftPerson person, ShiftScheduleSet schedules)
        {
            var own = schedules.Of(person.Id);
            var regular = ShiftScheduleReader.Regular(own, schedules, company.LegalEntity, reference);
            if (IsWanted(regular.ShiftId, regular.Kind))
                return true;
            var lookup = schedules.Lookup(own);
            return Enumerable.Range(0, dayCount).Select(from.AddDays).Where(person.IsEmployedOn).Any(date =>
                lookup.For(person.Id, company.LegalEntity, date) is var s && s.IsWorkingOn(date) && IsWanted(s.ShiftId, s.Kind));
        }

        bool IsWanted(Guid? shiftId, string kind) =>
            request.ShiftId is { } wanted ? shiftId == wanted : kind == EffectiveWorkSchedule.KindCompany;
    }
}

public sealed class ListShiftPeopleQueryHandler(ICurrentUser currentUser, IShiftAccess access, IShiftRepository shifts)
    : IRequestHandler<ListShiftPeopleQuery, Result<ShiftPeopleResponse>>
{
    public async Task<Result<ShiftPeopleResponse>> Handle(ListShiftPeopleQuery request, CancellationToken ct)
    {
        var allowed = await access.ManageAsync(request.LegalEntityId, ct);
        if (!allowed.IsSuccess)
            return Result<ShiftPeopleResponse>.Failure(allowed.Error!, allowed.StatusCode ?? 400);

        var people = await shifts.ListPeopleAsync(currentUser.TenantId, request.LegalEntityId, null, ct);
        return Result<ShiftPeopleResponse>.Success(new ShiftPeopleResponse(
            allowed.Value!.Today, ShiftPeople.Departments(people),
            people.Select(p => new ShiftPersonOption(p.Id, p.Name, p.EmployeeNumber, p.DepartmentId, p.Department, p.AvatarFileId)).ToList()));
    }
}

public sealed class GetShiftHistoryQueryHandler(ICurrentUser currentUser, IShiftAccess access, IShiftRepository shifts)
    : IRequestHandler<GetShiftHistoryQuery, Result<ShiftHistoryResponse>>
{
    private const int MaxEntries = 100;

    public async Task<Result<ShiftHistoryResponse>> Handle(GetShiftHistoryQuery request, CancellationToken ct)
    {
        var allowed = await access.ViewAsync(request.LegalEntityId, ct);
        if (!allowed.IsSuccess)
            return Result<ShiftHistoryResponse>.Failure(allowed.Error!, allowed.StatusCode ?? 400);

        var person = allowed.Value!.CanSee(request.EmployeeId)
            ? (await shifts.ListPeopleAsync(currentUser.TenantId, request.LegalEntityId, [request.EmployeeId], ct)).FirstOrDefault()
            : null;
        if (person is null)
            return Result<ShiftHistoryResponse>.NotFound("Employee not found.");

        var changes = await shifts.ListChangesAsync(currentUser.TenantId, request.EmployeeId, MaxEntries, ct);
        return Result<ShiftHistoryResponse>.Success(new ShiftHistoryResponse(
            person.Name, person.Department, person.AvatarFileId,
            changes.Select(c => new ShiftHistoryEntry(
                c.Change.Id, c.Change.Kind, c.Change.Before, c.Change.After, c.Change.StartsOn, c.Change.EndsOn,
                c.Change.Details, c.ChangedBy, c.Change.ChangedAt)).ToList()));
    }
}

internal static class ShiftPeople
{
    public static IReadOnlyList<ShiftDepartment> Departments(IReadOnlyList<ShiftPerson> people) => people
        .Where(p => p.DepartmentId is not null && p.Department is not null)
        .GroupBy(p => p.DepartmentId!.Value)
        .Select(g => new ShiftDepartment(g.Key, g.First().Department!, g.Count()))
        .OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
        .ToList();
}

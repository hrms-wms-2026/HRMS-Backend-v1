using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.TimeAttendance.Schedules;
using ONEVO.Domain.Features.TimeAttendance.Entities;

namespace ONEVO.Application.Features.TimeAttendance.Shifts;

/// <summary>What HR chose for the group.</summary>
public interface IShiftAssignmentInput
{
    Guid LegalEntityId { get; }

    /// <summary>Null puts people back on company hours (only without an end date).</summary>
    Guid? ShiftId { get; }
    IReadOnlyList<int> WorkingDays { get; }
    DateOnly StartsOn { get; }
    DateOnly? EndsOn { get; }
}

public sealed record ShiftAssignmentRow(Guid EmployeeId, string Version, bool Change, IReadOnlyList<ShiftDayEdit> Days);

/// <summary>Reviews and saves a shift for a group of people.</summary>
public sealed class ShiftAssignmentService(
    ICurrentUser currentUser, IShiftRepository repository, ShiftScheduleReader reader, ShiftCalendarReader calendars,
    ShiftChangeWriter writer, IDateTimeProvider clock)
{
    public const int PreviewDays = 14;
    public const string PersonNotFound = "Some of these people are no longer in this company. Choose people again.";
    public const string ShiftNotFound = "This shift doesn't exist in this company.";
    public const string ShiftInactive = "This shift is inactive and can't be assigned.";
    public const string StartInPast = "The start date must be today or later.";
    public const string DayOutside = "A changed day must be inside the assignment dates.";

    public async Task<Result<ShiftPreviewResponse>> PreviewAsync(
        ShiftCompany company, IShiftAssignmentInput input, IReadOnlyCollection<Guid> employeeIds, CancellationToken ct)
    {
        var loaded = await LoadAsync(company, input, employeeIds, ct);
        if (!loaded.IsSuccess)
            return Result<ShiftPreviewResponse>.Failure(loaded.Error!, loaded.StatusCode ?? 400);
        var (people, set, target) = loaded.Value!;

        // Two calendar weeks, starting with the week the assignment starts in.
        var first = ShiftWeek.StartOf(target.From);
        var last = first.AddDays(PreviewDays - 1);
        var calendar = await calendars.LoadAsync(company, people, first, target.To > last ? target.To.Value : last, ct);

        var rows = people.Select(person =>
        {
            var before = set.Of(person.Id);
            var suggested = ShiftAssignmentPlanner.Suggest(before, target);
            var plan = Plan(before, target, []);
            var after = target.To?.AddDays(1);
            return new ShiftPreviewRow(
                person.Id, person.Name, person.Department, person.AvatarFileId,
                ShiftScheduleReader.Version(before, target.Shift), suggested,
                ShiftScheduleReader.Current(before, set, company.LegalEntity, target.From),
                before.Overrides.Count(o => o.IsDay && o.StartsOn >= target.From),
                before.Overrides.Any(o => !o.IsDay && o.StartsOn > target.From) || before.Versions.Any(v => v.EffectiveFrom > target.From),
                calendar.LeaveOf(person.Id, target.From),
                plan.Replaced.Select(r => ShiftText.Replaced(r, target.From, set.Shifts)).ToList(),
                after is { } next ? ShiftScheduleReader.Current(plan.After, set, company.LegalEntity, next).Name : null,
                after is { } later
                    ? before.Overrides.Where(o => o.StartsOn >= later).OrderBy(o => o.StartsOn).Select(o => KeptText(o, set)).ToList()
                    : [],
                calendar.Days(person, set.Lookup(before), first, PreviewDays),
                calendar.Days(person, set.Lookup(plan.After), first, PreviewDays));
        }).ToList();
        return Result<ShiftPreviewResponse>.Success(new ShiftPreviewResponse(company.Today, rows));
    }

    public Task<Result<ShiftAssignmentResponse>> SaveAsync(
        ShiftCompany company, IShiftAssignmentInput input, IReadOnlyList<ShiftAssignmentRow> rows, CancellationToken ct) =>
        writer.RunAsync(company.Id, async token =>
        {
            var loaded = await LoadAsync(company, input, rows.Select(r => r.EmployeeId).ToList(), token);
            if (!loaded.IsSuccess)
                return Result<ShiftAssignmentResponse>.Failure(loaded.Error!, loaded.StatusCode ?? 400);
            var (people, set, target) = loaded.Value!;

            var edits = rows.Where(r => r.Change).SelectMany(r => r.Days).ToList();
            if (edits.Any(e => !target.Covers(e.Date)))
                return Result<ShiftAssignmentResponse>.Failure(DayOutside);
            foreach (var shiftId in edits.Select(e => e.ShiftId).OfType<Guid>().Distinct())
                if (CheckAssignable(set, company, shiftId) is { } problem)
                    return Result<ShiftAssignmentResponse>.UnprocessableEntity(problem);

            // Everyone on the screen counts, also people HR left as they are: that choice was based on what was shown.
            var stale = rows.Where(r => r.Version != ShiftScheduleReader.Version(set.Of(r.EmployeeId), target.Shift))
                .Select(r => r.EmployeeId).ToList();
            if (stale.Count > 0)
                return Result<ShiftAssignmentResponse>.Success(new ShiftAssignmentResponse(false, 0, 0, 0, stale));

            var byId = people.ToDictionary(p => p.Id);
            int changed = 0, unchanged = 0, skipped = 0;
            foreach (var row in rows)
            {
                var before = set.Of(row.EmployeeId);
                if (ShiftAssignmentPlanner.Suggest(before, target) == ShiftSuggestedActions.Already && row.Days.Count == 0)
                {
                    unchanged++;
                    continue;
                }
                if (!row.Change)
                {
                    skipped++;
                    continue;
                }
                var plan = Plan(before, target, row.Days);
                Stage(plan);
                await RecordAsync(company, byId[row.EmployeeId], before, plan, target, row.Days, set, token);
                changed++;
            }

            await repository.SaveChangesAsync(token);
            return Result<ShiftAssignmentResponse>.Success(new ShiftAssignmentResponse(true, changed, unchanged, skipped, []));
        }, ct);

    /// <summary>Why a shift can't be newly assigned, or null when it can.</summary>
    public static string? CheckAssignable(ShiftScheduleSet set, ShiftCompany company, Guid shiftId) =>
        !set.Shifts.TryGetValue(shiftId, out var shift) || shift.Shift.LegalEntityId != company.Id ? ShiftNotFound
        : !shift.Shift.IsActive ? ShiftInactive
        : null;

    private sealed record Loaded(IReadOnlyList<ShiftPerson> People, ShiftScheduleSet Set, ShiftAssignmentTarget Target);

    private async Task<Result<Loaded>> LoadAsync(
        ShiftCompany company, IShiftAssignmentInput input, IReadOnlyCollection<Guid> employeeIds, CancellationToken ct)
    {
        if (input.StartsOn < company.Today)
            return Result<Loaded>.Failure(StartInPast);

        var ids = employeeIds.Distinct().ToList();
        var people = await repository.ListPeopleAsync(currentUser.TenantId, company.Id, ids, ct);
        if (people.Count != ids.Count)
            return Result<Loaded>.UnprocessableEntity(PersonNotFound);

        var set = await reader.LoadAsync(company.Id, ids, ct);
        if (input.ShiftId is Guid shiftId && CheckAssignable(set, company, shiftId) is { } problem)
            return Result<Loaded>.UnprocessableEntity(problem);

        return Result<Loaded>.Success(new Loaded(people, set, new ShiftAssignmentTarget(
            input.ShiftId is Guid id ? set.Shifts[id] : null, input.WorkingDays.Distinct().Order().ToList(), input.StartsOn, input.EndsOn)));
    }

    private ShiftAssignmentPlan Plan(ShiftPersonRows before, ShiftAssignmentTarget target, IReadOnlyList<ShiftDayEdit> days) =>
        ShiftAssignmentPlanner.Plan(before, target, days, currentUser.TenantId, currentUser.UserId, clock.UtcNow);

    private void Stage(ShiftAssignmentPlan plan)
    {
        plan.Versions.Removed.ForEach(repository.Remove);
        plan.Versions.Updated.ForEach(repository.Update);
        plan.Versions.Added.ForEach(repository.Add);
        plan.Overrides.Removed.ForEach(repository.Remove);
        plan.Overrides.Updated.ForEach(repository.Update);
        plan.Overrides.Added.ForEach(repository.Add);
    }

    private async Task RecordAsync(
        ShiftCompany company, ShiftPerson person, ShiftPersonRows before, ShiftAssignmentPlan plan, ShiftAssignmentTarget target,
        IReadOnlyList<ShiftDayEdit> days, ShiftScheduleSet set, CancellationToken ct)
    {
        var had = ShiftScheduleReader.Current(before, set, company.LegalEntity, target.From);
        var gets = ShiftScheduleReader.Current(plan.After, set, company.LegalEntity, target.From);
        var dayText = EmployeeWorkScheduleText.Days(gets.WorkingDays);
        var details = target.To is { } end
            ? $"{dayText} · Returns to {ShiftScheduleReader.Current(plan.After, set, company.LegalEntity, end.AddDays(1)).Name}"
            : dayText;
        // Named in the history, so a plan that an assignment took away can still be found there.
        if (plan.Replaced.Count > 0)
            details += " · Replaced: " + string.Join("; ", plan.Replaced.Take(3).Select(r => ShiftText.Replaced(r, target.From, set.Shifts)))
                + (plan.Replaced.Count > 3 ? $"; and {plan.Replaced.Count - 3} more" : "");
        writer.AddHistory(
            person.Id, target.To is null ? ShiftAssignmentChange.KindRegular : ShiftAssignmentChange.KindTemporary,
            Label(had), Label(gets), target.From, target.To, details);

        var ordered = days.OrderBy(d => d.Date).ToList();
        foreach (var day in ordered)
            writer.AddHistory(
                person.Id, ShiftAssignmentChange.KindDay, Label(gets), DayLabel(day, set), day.Date, day.Date);

        var text = $"{Label(gets)}, {dayText}";
        if (target.To is { } until)
            text += $", until {ShiftText.DayWithYear(until)}";
        if (ordered.Count > 0)
            text += ", except " + string.Join("; ", ordered.Take(3).Select(d => $"{ShiftText.Day(d.Date)} {DayLabel(d, set)}"))
                + (ordered.Count > 3 ? $" and {ordered.Count - 3} more" : "");
        await writer.NotifyAsync(person, target.From, text, ct);
    }

    private static string Label(ShiftScheduleSummary s) =>
        s is { Start: { } start, End: { } end } ? $"{s.Name} {ShiftText.Hours(start, end)}" : s.Name;

    private static string DayLabel(ShiftDayEdit day, ShiftScheduleSet set) =>
        day.ShiftId is not Guid id ? ShiftText.Off
        : $"{set.Shifts[id].Shift.Name} {ShiftText.Hours(set.Shifts[id].On(day.Date).Start, set.Shifts[id].On(day.Date).End)}";

    private static string KeptText(EmployeeShiftOverride o, ShiftScheduleSet set)
    {
        var name = o.ShiftId is Guid id ? set.Shifts[id].Shift.Name : ShiftText.Off;
        return o.IsDay
            ? $"{ShiftText.Day(o.StartsOn)} {name} one-day change stays"
            : $"{ShiftText.Range(o.StartsOn, o.EndsOn)} planned temporary {name} shift stays";
    }
}

public static class ShiftWeek
{
    /// <summary>The Monday of the week a date is in.</summary>
    public static DateOnly StartOf(DateOnly date) => date.AddDays(-(((int)date.DayOfWeek + 6) % 7));
}

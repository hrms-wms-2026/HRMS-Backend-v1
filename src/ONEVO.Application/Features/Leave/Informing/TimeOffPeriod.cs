using System.Globalization;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.OrgStructure.RepositoryInterfaces;
using ONEVO.Application.Features.TimeAttendance.Schedules;
using ONEVO.Application.Features.TimeAttendance.Services;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Domain.Features.Leave.Request.Entities;

namespace ONEVO.Application.Features.Leave.Informing;

/// <summary>When someone is away, in their company's local dates. <see cref="Text"/> reads after "away": "5–7 Jan",
/// "on 5 Jan" or "on 5 Jan, 9:00 AM – 1:00 PM". It never says what kind of time off it is.</summary>
public sealed record TimeOffPeriod(DateOnly From, DateOnly To, string Text, bool HasStarted)
{
    public bool HasEnded { get; init; }
    public DateOnly Today { get; init; }
    public TimeZoneInfo Zone { get; init; } = TimeZoneInfo.Utc;

    /// <summary>The last day first asked for, before part of it was cancelled.</summary>
    public DateOnly BookedTo { get; init; }

    /// <summary>The first day that is not over yet.</summary>
    public DateOnly Next => From > Today ? From : Today;

    /// <summary>The instants these whole local days start and end.</summary>
    public (DateTimeOffset Start, DateTimeOffset End) Window(DateOnly firstDay, DateOnly lastDay)
    {
        DateTimeOffset Midnight(DateOnly day)
        {
            var local = day.ToDateTime(TimeOnly.MinValue);
            return new DateTimeOffset(local, Zone.GetUtcOffset(local));
        }
        return (Midnight(firstDay), Midnight(lastDay.AddDays(1)));
    }

    /// <summary>The last day away: an end at exactly midnight belongs to the day before, and a partly cancelled request
    /// stops the day before its cancellation.</summary>
    public static DateOnly LastDay(LeaveRequest request, TimeZoneInfo zone)
    {
        var last = Local(request.EndAt.AddTicks(-1), zone);
        return request.PartialCancelEffectiveDate is { } cancelledFrom && cancelledFrom <= last ? cancelledFrom.AddDays(-1) : last;
    }

    public static TimeOffPeriod Of(LeaveRequest request, TimeZoneInfo zone, EffectiveWorkSchedule? schedule, DateTimeOffset now)
    {
        var from = Local(request.StartAt, zone);
        var to = LastDay(request, zone);
        var today = Local(now, zone);
        return new TimeOffPeriod(from, to, Describe(request, zone, schedule, from, to, now), request.StartAt <= now)
        {
            HasEnded = request.EndAt <= now || to < today,
            Today = today,
            Zone = zone,
            BookedTo = Local(request.EndAt.AddTicks(-1), zone),
        };
    }

    public static string Day(DateOnly date, DateTimeOffset now)
        => date.ToString(date.Year == now.Year ? "d MMM" : "d MMM yyyy", CultureInfo.InvariantCulture);

    private static string Describe(
        LeaveRequest request, TimeZoneInfo zone, EffectiveWorkSchedule? schedule, DateOnly from, DateOnly to, DateTimeOffset now)
    {
        if (from < to)
            return from.Month == to.Month && from.Year == to.Year
                ? $"{from.Day}–{Day(to, now)}"
                : $"{Day(from, now)} – {Day(to, now)}";

        var start = TimeOnly.FromDateTime(TimeZoneInfo.ConvertTime(request.StartAt, zone).DateTime);
        var end = TimeOnly.FromDateTime(TimeZoneInfo.ConvertTime(request.EndAt, zone).DateTime);
        // Only part of the working day is off, so colleagues need the hours too.
        var partOfDay = schedule is { Start: { } workStart, End: { } workEnd } && workStart < workEnd && start < end
            && (start > workStart || end < workEnd);
        return partOfDay ? $"on {Day(from, now)}, {Time(start)} – {Time(end)}" : $"on {Day(from, now)}";
    }

    private static string Time(TimeOnly time) => time.ToString("h:mm tt", CultureInfo.InvariantCulture);

    private static DateOnly Local(DateTimeOffset at, TimeZoneInfo zone) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(at, zone).DateTime);
}

/// <summary>Reads a request's <see cref="TimeOffPeriod"/> with its owner's company timezone and work schedule.</summary>
public sealed class TimeOffPeriodReader(
    ILegalEntityRepository legalEntities, IEmployeeWorkScheduleProvider schedules, IDateTimeProvider clock)
{
    public async Task<TimeOffPeriod> ReadAsync(LeaveRequest request, Employee employee, CancellationToken ct)
    {
        var company = employee.LegalEntityId is { } id ? await legalEntities.GetByIdForTenantAsync(request.TenantId, id, ct) : null;
        var zone = AttendancePeriodCalculator.ResolveTimezone(company?.Timezone);
        var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(request.StartAt, zone).DateTime);
        var schedule = company is null ? null : (await schedules.LoadAsync(request.TenantId, [employee.Id], day, ct)).For(employee.Id, company, day);
        return TimeOffPeriod.Of(request, zone, schedule, clock.UtcNow);
    }
}

using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using ONEVO.Domain.Features.Calendar.Entities;
using ONEVO.Domain.Features.WorkManagement.Meetings.Entities;
using ONEVO.Infrastructure.Persistence.Repositories.WorkManagement.Meetings;
using Xunit;
using static ONEVO.Tests.Integration.WorkManagement.Meetings.MeetingAttendanceWorld;

namespace ONEVO.Tests.Integration.WorkManagement.Meetings;

/// <summary>
/// Settings → Reports → Meeting attendance reads every listed employee's occurrences in one batch. This runs it on SQL
/// Server and checks it gives each employee exactly what the profile's per-employee read gives them (same attendee rule,
/// same intervals), plus the organizer and provider, and that the title lookup the report uses drops a removed occurrence.
/// </summary>
public sealed class MeetingAttendanceReportReadIntegrationTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 20, 6, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset WindowFrom = new(2026, 11, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset WindowTo = new(2026, 11, 21, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Batched_read_matches_the_profile_read_for_every_employee()
    {
        var w = await SeedAsync();
        // The first occurrence settles with the attendee joined twice.
        var stub = new SessionsStub
        {
            Answer = (_, _) =>
            [
                Session("r-0", Week(0), Rec("a", w.AttendeeEmail, Week(0), 10), Rec("a", w.AttendeeEmail, Week(0).AddMinutes(5), 10)),
            ],
        };
        foreach (var after in new[] { TimeSpan.FromMinutes(30), TimeSpan.FromHours(2), TimeSpan.FromHours(24) })
            await SyncAsync(w, stub, End(0) + after);

        Guid added, outsider;
        await using (var db = w.H.NewContext())
        {
            added = w.H.AddEmployee(db).Id;
            outsider = w.H.AddEmployee(db).Id;
            w.H.AddEmployeeOverride(db, w.Tasks[1], w.Attendee, MeetingAttendeeChanges.Remove);   // attendee skips week 1
            w.H.AddEmployeeOverride(db, w.Tasks[2], added, MeetingAttendeeChanges.Add);           // added to week 2 only
            w.H.AddEmployeeOverride(db, w.Tasks[1], outsider, MeetingAttendeeChanges.Add);        // never asked for
            await db.SaveChangesAsync();
        }

        var asked = new[] { w.Attendee, added, w.Organizer };
        await using var read = w.H.NewContext();
        var repository = new EfMeetingAttendanceRepository(read);
        var items = await repository.ListReportOccurrencesAsync(w.H.TenantId, asked, WindowFrom, WindowTo, Now);

        items.Should().NotContain(i => i.EmployeeId == outsider);
        items.Where(i => i.EmployeeId == w.Attendee).Select(i => i.TaskId).Should().BeEquivalentTo([w.Tasks[0], w.Tasks[2]]);
        items.Where(i => i.EmployeeId == added).Select(i => i.TaskId).Should().BeEquivalentTo([w.Tasks[2]]);

        var joined = items.Single(i => i.EmployeeId == w.Attendee && i.TaskId == w.Tasks[0]);
        joined.Intervals.Should().HaveCount(2);
        joined.Provider.Should().Be(CalendarEventMeetingProviders.MicrosoftTeams);
        joined.OrganizerEmployeeId.Should().Be(
            (await read.MeetingSeries.AsNoTracking().SingleAsync(s => s.Id == w.SeriesId)).OrganizerEmployeeId);

        foreach (var employeeId in asked)
        {
            var profile = await repository.ListEmployeeOccurrencesAsync(w.H.TenantId, employeeId, WindowFrom, WindowTo, Now);
            var mine = items.Where(i => i.EmployeeId == employeeId).ToList();
            mine.Select(i => (i.TaskId, i.StartAt, i.EndAt, i.IsPrivate, i.AttendanceStatus))
                .Should().BeEquivalentTo(profile.Select(p => (p.TaskId, p.StartAt, p.EndAt, p.IsPrivate, p.AttendanceStatus)),
                    $"employee {employeeId} must see what the profile shows");
            foreach (var p in profile)
                mine.Single(i => i.TaskId == p.TaskId).Intervals.Should().BeEquivalentTo(p.Intervals);
        }
    }

    [Fact]
    public async Task Keeps_to_the_window_and_the_title_lookup_drops_a_removed_occurrence()
    {
        var w = await SeedAsync();
        await using (var db = w.H.NewContext())
        {
            var removed = await db.WorkTasks.IgnoreQueryFilters().SingleAsync(t => t.Id == w.Tasks[2]);
            removed.IsDeleted = true;
            await db.SaveChangesAsync();
        }

        await using var read = w.H.NewContext();
        var items = await new EfMeetingAttendanceRepository(read).ListReportOccurrencesAsync(
            w.H.TenantId, [w.Attendee], Week(1), WindowTo, Now);
        items.Select(i => i.TaskId).Should().BeEquivalentTo([w.Tasks[1], w.Tasks[2]]);

        var titled = await new EfMeetingRepository(read).ListOccurrencesByTaskIdsAsync(
            w.H.TenantId, items.Select(i => i.TaskId).ToList());
        titled.Select(r => r.Details.TaskId).Should().BeEquivalentTo([w.Tasks[1]]);
        titled.Single().Title.Should().Be("Weekly sync");
    }
}

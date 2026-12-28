using System.Text;
using ClosedXML.Excel;
using FluentAssertions;
using Moq;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.EmployeeHierarchyClosure.RepositoryInterfaces;
using ONEVO.Application.Features.OrgStructure.RepositoryInterfaces;
using ONEVO.Application.Features.Reports.MeetingAttendance;
using ONEVO.Application.Features.TimeAttendance.DTOs.Responses;
using ONEVO.Application.Features.TimeAttendance.RepositoryInterfaces;
using ONEVO.Application.Features.WorkManagement.Meetings.RepositoryInterfaces;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Domain.Features.OrgStructure.Entities;
using ONEVO.Domain.Features.WorkManagement.Meetings.Entities;
using PeopleRepository = ONEVO.Application.Common.RepositoryInterfaces.IEmployeeRepository;

namespace ONEVO.Tests.Unit.Features.Reports;

public sealed class MeetingAttendanceReportHandlerTests
{
    private static readonly Guid TenantId = Guid.NewGuid();
    private static readonly Guid UserId = Guid.NewGuid();
    private static readonly Guid LegalEntityId = Guid.NewGuid();
    private static readonly Guid DeptA = Guid.NewGuid(), DeptB = Guid.NewGuid();
    private static readonly DateOnly From = new(2026, 12, 1), To = new(2026, 12, 14);
    // 10:00-11:00 UTC is 15:30-16:30 in Asia/Kolkata.
    private static readonly DateTimeOffset Start = DateTimeOffset.Parse("2026-12-10T10:00:00Z");
    private static readonly DateTimeOffset End = Start.AddHours(1);

    private readonly Mock<ICurrentUser> _user = new();
    private readonly Mock<PeopleRepository> _employees = new();
    private readonly Mock<IEmployeeHierarchyClosureRepository> _hierarchy = new();
    private readonly Mock<IAttendanceReadRepository> _attendance = new();
    private readonly Mock<IMeetingAttendanceRepository> _meetings = new();
    private readonly Mock<IMeetingRepository> _occurrences = new();
    private readonly Mock<ILegalEntityRepository> _legalEntities = new();
    private readonly Mock<IDateTimeProvider> _clock = new();

    private readonly Employee _actor;
    private readonly Dictionary<Guid, Employee> _people = [];
    private readonly List<Guid> _below = [];
    private readonly List<MeetingAttendanceReportItem> _items = [];
    private readonly Dictionary<Guid, string> _titles = [];
    private IReadOnlyCollection<Guid>? _askedFor;
    private (DateTimeOffset From, DateTimeOffset To)? _askedWindow;

    public MeetingAttendanceReportHandlerTests()
    {
        _actor = Person("E000", "Maya");
        _user.SetupGet(u => u.TenantId).Returns(TenantId);
        _user.SetupGet(u => u.UserId).Returns(UserId);
        _user.SetupGet(u => u.IsAuthenticated).Returns(true);
        _clock.SetupGet(c => c.UtcNow).Returns(DateTimeOffset.Parse("2026-12-14T10:00:00+00:00"));
        _employees.Setup(e => e.GetByUserIdAsync(TenantId, UserId, It.IsAny<CancellationToken>())).ReturnsAsync(() => _actor);
        _employees.Setup(e => e.ListByIdsAsync(TenantId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid _, IReadOnlyCollection<Guid> ids, CancellationToken _) =>
                _people.Where(p => ids.Contains(p.Key)).ToDictionary(p => p.Key, p => p.Value));
        _hierarchy.Setup(h => h.GetDescendantEmployeeIdsAsync(TenantId, It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => _below);
        _attendance.Setup(a => a.ListEmployeeIdentitiesAsync(TenantId, LegalEntityId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => _people.Values.ToDictionary(p => p.Id, p => new AttendanceHistoryEmployee(
                p.Id, $"{p.FirstName} Test", p.EmployeeNumber, null, p.DepartmentId == DeptB ? "Beta" : "Alpha", null)));
        _meetings.Setup(m => m.ListReportOccurrencesAsync(TenantId, It.IsAny<IReadOnlyCollection<Guid>>(),
                It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .Callback((Guid _, IReadOnlyCollection<Guid> ids, DateTimeOffset from, DateTimeOffset to, DateTimeOffset _, CancellationToken _) =>
            {
                _askedFor = ids;
                _askedWindow = (from, to);
            })
            .ReturnsAsync((Guid _, IReadOnlyCollection<Guid> ids, DateTimeOffset _, DateTimeOffset _, DateTimeOffset _, CancellationToken _) =>
                _items.Where(i => ids.Contains(i.EmployeeId)).ToList());
        _occurrences.Setup(m => m.ListOccurrencesByTaskIdsAsync(TenantId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid _, IReadOnlyCollection<Guid> ids, CancellationToken _) => _titles
                .Where(t => ids.Contains(t.Key))
                .Select(t => new MeetingOccurrenceRow(new MeetingDetails { TaskId = t.Key, TenantId = TenantId }, "M-1", t.Value, null,
                    Guid.Empty, Guid.Empty))
                .ToList());
        _legalEntities.Setup(l => l.GetByIdForTenantAsync(TenantId, LegalEntityId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LegalEntity { Id = LegalEntityId, TenantId = TenantId, Name = "Co", Timezone = "Asia/Kolkata" });
    }

    private MeetingAttendanceReportHandler Handler() => new(
        _user.Object, _employees.Object, _hierarchy.Object, _attendance.Object, _meetings.Object, _occurrences.Object,
        _legalEntities.Object, _clock.Object);

    private static GetMeetingAttendanceReportQuery Query(string[]? outcomes = null, Guid? department = null, string? search = null) =>
        new(From, To, department, search, outcomes);

    private Employee Person(string number, string first, Guid? department = null, Guid? legalEntity = null, bool below = false)
    {
        var person = new Employee
        {
            Id = Guid.NewGuid(), TenantId = TenantId, UserId = number == "E000" ? UserId : Guid.NewGuid(), EmployeeNumber = number,
            FirstName = first, LastName = "Test", DepartmentId = department ?? DeptA, LegalEntityId = legalEntity ?? LegalEntityId,
        };
        _people[person.Id] = person;
        if (below)
            _below.Add(person.Id);
        return person;
    }

    private Guid Meeting(Employee who, string? status = "synced", string title = "Sprint review", bool isPrivate = false,
        string? provider = "microsoft_teams", bool allDay = false, DateTimeOffset? start = null, Guid? taskId = null,
        params (string Joined, string? Left)[] intervals)
    {
        var id = taskId ?? Guid.NewGuid();
        var s = start ?? Start;
        _titles[id] = title;
        _items.Add(new MeetingAttendanceReportItem(who.Id, id, Guid.NewGuid(), s, allDay ? s.AddDays(1) : s.AddHours(1), allDay,
            isPrivate, status, provider, _actor.Id,
            intervals.Select(i => (DateTimeOffset.Parse(i.Joined), i.Left is null ? (DateTimeOffset?)null : DateTimeOffset.Parse(i.Left)))
                .ToList()));
        return id;
    }

    [Fact]
    public async Task Lists_the_viewer_and_the_people_below_them_in_the_legal_entity_only()
    {
        var report = Person("E001", "Ravi", below: true);
        Person("E002", "Elsewhere", legalEntity: Guid.NewGuid(), below: true);
        var outsider = Person("E003", "Outsider");
        Meeting(_actor);
        Meeting(report);
        Meeting(outsider);

        var result = await Handler().Handle(Query(), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        _askedFor.Should().BeEquivalentTo([_actor.Id, report.Id]);
        result.Value!.Rows.Select(r => r.EmployeeNumber).Should().BeEquivalentTo(["E000", "E001"]);
        _hierarchy.Verify(h => h.GetDescendantEmployeeIdsAsync(TenantId, _actor.Id, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Asks_for_occurrences_from_local_midnight_to_the_next_local_midnight_after_the_end()
    {
        await Handler().Handle(Query(), CancellationToken.None);

        _askedWindow!.Value.From.Should().Be(DateTimeOffset.Parse("2026-11-30T18:30:00Z"));
        _askedWindow!.Value.To.Should().Be(DateTimeOffset.Parse("2026-12-14T18:30:00Z"));
    }

    [Fact]
    public async Task Leaves_out_an_occurrence_whose_task_is_gone()
    {
        var kept = Meeting(_actor, title: "Kept");
        var removed = Meeting(_actor, title: "Removed");
        _titles.Remove(removed);

        var rows = (await Handler().Handle(Query(), CancellationToken.None)).Value!.Rows;

        rows.Should().ContainSingle().Which.MeetingId.Should().Be(kept);
    }

    [Fact]
    public async Task Rejects_an_anonymous_caller_a_caller_without_an_employee_a_long_range_and_an_unknown_outcome()
    {
        _user.SetupGet(u => u.IsAuthenticated).Returns(false);
        (await Handler().Handle(Query(), CancellationToken.None)).StatusCode.Should().Be(403);
        _user.SetupGet(u => u.IsAuthenticated).Returns(true);

        (await Handler().Handle(new GetMeetingAttendanceReportQuery(From, From.AddDays(92), null, null), CancellationToken.None))
            .StatusCode.Should().Be(400);
        (await Handler().Handle(Query(["absent"]), CancellationToken.None)).StatusCode.Should().Be(400);

        _employees.Setup(e => e.GetByUserIdAsync(TenantId, UserId, It.IsAny<CancellationToken>())).ReturnsAsync((Employee?)null);
        (await Handler().Handle(Query(), CancellationToken.None)).StatusCode.Should().Be(404);
    }

    [Fact]
    public async Task Works_out_the_outcome_like_the_profile_view()
    {
        Meeting(_actor, "synced", "Joined one", intervals: [("2026-12-10T10:00:00Z", "2026-12-10T11:00:00Z")]);
        Meeting(_actor, "synced", "Missed one");
        Meeting(_actor, "not_applicable", "Room one", provider: null);
        Meeting(_actor, null, "Old one", provider: null);
        Meeting(_actor, "pending", "Pending one");
        Meeting(_actor, "sync_failed", "Failed one");

        var rows = (await Handler().Handle(Query(), CancellationToken.None)).Value!.Rows.ToDictionary(r => r.Meeting);

        rows["Joined one"].Outcome.Should().Be("Joined");
        rows["Missed one"].Outcome.Should().Be("No join recorded");
        rows["Missed one"].MinutesAttended.Should().Be(0);
        rows["Missed one"].AttendedPercent.Should().Be(0m);
        rows["Room one"].OutcomeKey.Should().Be("not_tracked");
        rows["Room one"].Source.Should().Be("No meeting link");
        rows["Room one"].MinutesAttended.Should().BeNull();
        rows["Old one"].OutcomeKey.Should().Be("not_tracked");
        rows["Pending one"].OutcomeKey.Should().Be("unknown");
        rows["Failed one"].OutcomeKey.Should().Be("unknown");
        rows["Failed one"].AttendedPercent.Should().BeNull();
    }

    [Fact]
    public async Task Measures_minutes_percent_late_and_left_early_in_local_time()
    {
        Meeting(_actor, intervals:
        [
            ("2026-12-10T10:15:00Z", "2026-12-10T10:30:00Z"),
            ("2026-12-10T10:25:00Z", "2026-12-10T10:45:00Z"),
        ]);

        var row = (await Handler().Handle(Query(), CancellationToken.None)).Value!.Rows.Single();

        row.Date.Should().Be(new DateOnly(2026, 12, 10));
        row.Time.Should().Be("15:30–16:30");
        row.ScheduledMinutes.Should().Be(60);
        row.MinutesAttended.Should().Be(30);
        row.AttendedPercent.Should().Be(50m);
        row.LateMinutes.Should().Be(15);
        row.LeftEarlyMinutes.Should().Be(15);
        row.FirstJoined.Should().Be("15:45");
        row.LastLeft.Should().Be("16:15");
        row.Source.Should().Be("Microsoft Teams");
        row.Organizer.Should().Be("Maya Test");
    }

    [Fact]
    public async Task Caps_the_percent_and_treats_an_open_interval_as_present_until_the_end()
    {
        Meeting(_actor, "provisional", "Long", intervals: [("2026-12-10T09:50:00Z", "2026-12-10T11:20:00Z")]);
        Meeting(_actor, "provisional", "Still in", intervals: [("2026-12-10T10:05:00Z", null)]);

        var rows = (await Handler().Handle(Query(), CancellationToken.None)).Value!.Rows.ToDictionary(r => r.Meeting);

        rows["Long"].AttendedPercent.Should().Be(100m);
        rows["Long"].LateMinutes.Should().Be(0);
        rows["Long"].LeftEarlyMinutes.Should().Be(0);
        rows["Still in"].MinutesAttended.Should().Be(55);
        rows["Still in"].LeftEarlyMinutes.Should().Be(0);
        rows["Still in"].LastLeft.Should().BeNull();
    }

    [Fact]
    public async Task Shows_an_all_day_meeting_without_percent_late_or_left_early()
    {
        Meeting(_actor, allDay: true, intervals: [("2026-12-10T10:00:00Z", "2026-12-10T11:00:00Z")]);

        var row = (await Handler().Handle(Query(), CancellationToken.None)).Value!.Rows.Single();

        row.Time.Should().Be("All day");
        row.MinutesAttended.Should().Be(60);
        row.AttendedPercent.Should().BeNull();
        row.LateMinutes.Should().BeNull();
        row.LeftEarlyMinutes.Should().BeNull();
    }

    [Fact]
    public async Task Masks_a_private_meeting_except_on_the_viewers_own_rows_and_search_cannot_find_the_hidden_title()
    {
        var report = Person("E001", "Ravi", below: true);
        Meeting(_actor, title: "Salary talk", isPrivate: true);
        Meeting(report, title: "Salary talk", isPrivate: true);

        var rows = (await Handler().Handle(Query(), CancellationToken.None)).Value!.Rows;
        rows.Single(r => r.EmployeeId == _actor.Id).Meeting.Should().Be("Salary talk");
        var masked = rows.Single(r => r.EmployeeId == report.Id);
        masked.Meeting.Should().Be("Private meeting");
        masked.Organizer.Should().BeNull();

        var searched = (await Handler().Handle(Query(search: "salary"), CancellationToken.None)).Value!.Rows;
        searched.Should().ContainSingle().Which.EmployeeId.Should().Be(_actor.Id);
    }

    [Fact]
    public async Task Outcomes_match_any_and_late_or_left_early_narrows_them()
    {
        Meeting(_actor, title: "On time", intervals: [("2026-12-10T10:00:00Z", "2026-12-10T11:00:00Z")]);
        Meeting(_actor, title: "Ten late", intervals: [("2026-12-10T10:10:00Z", "2026-12-10T11:00:00Z")]);
        Meeting(_actor, title: "Very late", intervals: [("2026-12-10T10:20:00Z", "2026-12-10T11:00:00Z")]);
        Meeting(_actor, title: "Early out", intervals: [("2026-12-10T10:00:00Z", "2026-12-10T10:30:00Z")]);
        Meeting(_actor, title: "Missed");
        Meeting(_actor, "pending", "Pending");

        var both = (await Handler().Handle(Query(["joined", "no_join_recorded"]), CancellationToken.None)).Value!;
        both.Rows.Select(r => r.Meeting).Should().BeEquivalentTo(["On time", "Ten late", "Very late", "Early out", "Missed"]);

        var late = (await Handler().Handle(Query(["joined", "late_or_left_early"]), CancellationToken.None)).Value!;
        late.Rows.Select(r => r.Meeting).Should().BeEquivalentTo(["Very late", "Early out"]);
    }

    [Fact]
    public async Task Totals_average_the_percent_over_rows_whose_attendance_is_known()
    {
        var report = Person("E001", "Ravi", below: true);
        var shared = Guid.NewGuid();
        Meeting(_actor, taskId: shared, intervals: [("2026-12-10T10:00:00Z", "2026-12-10T11:00:00Z")]);
        Meeting(report, taskId: shared);
        Meeting(_actor, "pending", "Pending");

        var report1 = (await Handler().Handle(Query(), CancellationToken.None)).Value!;

        report1.Totals.Should().Be(new MeetingAttendanceReportTotals(3, 2, 2, 1, 1, 1, 0, 50m));
        report1.TotalCount.Should().Be(3);
    }

    [Fact]
    public async Task Filters_by_department_and_caps_the_preview()
    {
        var beta = Person("E001", "Ravi", DeptB, below: true);
        Meeting(_actor);
        Meeting(beta);

        var filtered = (await Handler().Handle(Query(department: DeptB), CancellationToken.None)).Value!;
        filtered.Rows.Should().ContainSingle().Which.EmployeeId.Should().Be(beta.Id);
        filtered.Departments.Select(d => d.Name).Should().Equal("Alpha", "Beta");

        var preview = (await Handler().Handle(new GetMeetingAttendanceReportQuery(From, To, null, null, null, 1), CancellationToken.None)).Value!;
        preview.Rows.Should().HaveCount(1);
        preview.TotalCount.Should().Be(2);
    }

    [Fact]
    public async Task Exports_the_chosen_columns_as_csv_with_the_masked_title()
    {
        var report = Person("E001", "Ravi", below: true);
        Meeting(report, title: "Salary talk", isPrivate: true, intervals: [("2026-12-10T10:00:00Z", "2026-12-10T11:00:00Z")]);

        var file = await Handler().Handle(new ExportMeetingAttendanceReportQuery(
            From, To, null, null, "csv", ["meeting", "attendedPercent"]), CancellationToken.None);

        file.IsSuccess.Should().BeTrue();
        file.Value!.FileName.Should().Be("meeting-attendance-2026-12-01-to-2026-12-14.csv");
        var text = Encoding.UTF8.GetString(file.Value.Content);
        text.Should().Contain("Employee No,Name,Meeting,Attended %");
        text.Should().Contain("Private meeting").And.NotContain("Salary talk");
    }

    [Fact]
    public async Task Exports_xlsx_with_an_about_sheet_and_rejects_unknown_columns_and_formats()
    {
        Meeting(_actor, intervals: [("2026-12-10T10:00:00Z", "2026-12-10T11:00:00Z")]);

        var file = await Handler().Handle(new ExportMeetingAttendanceReportQuery(From, To, null, null, null), CancellationToken.None);
        using var workbook = new XLWorkbook(new MemoryStream(file.Value!.Content));
        workbook.Worksheet(1).Cell(1, 6).GetString().Should().Be("Meeting");
        workbook.Worksheets.Should().HaveCount(2);

        (await Handler().Handle(new ExportMeetingAttendanceReportQuery(From, To, null, null, "pdf"), CancellationToken.None))
            .StatusCode.Should().Be(400);
        (await Handler().Handle(new ExportMeetingAttendanceReportQuery(From, To, null, null, "csv", ["salary"]), CancellationToken.None))
            .StatusCode.Should().Be(400);
    }
}

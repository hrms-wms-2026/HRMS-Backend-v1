using ONEVO.Application.Features.CoreHr.BulkOnboarding.Models;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.Services;
using ONEVO.Domain.Features.CoreHr.Entities;
using Fields = ONEVO.Application.Features.CoreHr.BulkOnboarding.Helpers.BulkImportFieldCatalog;

namespace ONEVO.Tests.Unit.Features.CoreHr.BulkOnboarding;

/// <summary>A small company and an import into it, without a database.</summary>
internal sealed class BulkImportTestCompany
{
    public static readonly string[] Columns =
    [
        Fields.FirstName, Fields.LastName, Fields.WorkEmail, Fields.StartDate, Fields.EmployeeNumber, Fields.Department,
        Fields.Position, Fields.ReportingManager, Fields.Phone, Fields.DateOfBirth, Fields.BankAccountNumber,
    ];

    public readonly Guid LegalEntityId = Guid.NewGuid();
    public readonly Guid RevisionId = Guid.NewGuid();
    public readonly string Engineering = Guid.NewGuid().ToString();
    public readonly string Sales = Guid.NewGuid().ToString();
    public readonly string Developer = Guid.NewGuid().ToString();
    public readonly string Lead = Guid.NewGuid().ToString();
    public readonly string WorkMode = Guid.NewGuid().ToString();
    public readonly BulkImportEmployee Ann;
    public int DeveloperPlaces = 5;
    public bool DeveloperNeedsApproval;
    public string? DeveloperReportsTo;
    public List<BulkImportEmployee> Employees = [];
    public List<BulkOnboardingOrgProposal> Proposals = [];
    public List<BulkImportPosition> StagedPositions = [];
    public List<BulkOnboardingFieldDecision> Decisions = [];
    public HashSet<string> OtherDraftEmails = [];
    public BulkImportOptions Options = new() { DefaultEmploymentType = "full_time" };
    public readonly List<BulkImportCandidate> People = [];

    public BulkImportTestCompany()
    {
        Options.DefaultWorkModeId = Guid.Parse(WorkMode);
        Ann = Employee("Ann", "Lead", "ann@example.com", "E-1", Lead);
    }

    public BulkImportEmployee Employee(string first, string last, string email, string number, string position, bool active = true, bool left = false)
    {
        var employee = new BulkImportEmployee(Guid.NewGuid(), Guid.NewGuid(), LegalEntityId, first, last, email, number, null, null, null,
            Guid.Parse(position), null, Guid.Parse(WorkMode), 1, new DateOnly(2020, 1, 1), active && !left, left);
        Employees.Add(employee);
        return employee;
    }

    /// <summary>A complete, valid person; pass a field and value to change it (an empty value leaves it out).</summary>
    public BulkImportCandidate Person(string name, params (string Key, string Value)[] changes)
    {
        var number = People.Count + 1;
        var values = new Dictionary<string, string>
        {
            [Fields.FirstName] = name, [Fields.LastName] = "New", [Fields.WorkEmail] = $"{name.ToLowerInvariant()}@example.com",
            [Fields.StartDate] = "2026-09-01", [Fields.EmployeeNumber] = $"N-{number}", [Fields.Department] = "Engineering",
            [Fields.Position] = "Developer",
        };
        foreach (var (key, value) in changes)
            values[key] = value;
        var record = new BulkOnboardingBatchRow { Id = Guid.NewGuid(), RowNumber = number };
        var candidate = new BulkImportCandidate
        {
            Record = record,
            Row = new BulkOnboardingRevisionRow { Id = Guid.NewGuid(), RecordId = record.Id, RevisionId = RevisionId, RowNumber = number },
            Cells = Columns.Select(k => values.GetValueOrDefault(k) ?? string.Empty).ToArray(),
            Mapping = Columns.Select((k, i) => new BulkImportColumnMapping(i, k)).ToList(),
            Options = Options,
            Edits = [],
        };
        People.Add(candidate);
        return candidate;
    }

    public BulkImportReferenceData Data() => new()
    {
        LegalEntityId = LegalEntityId,
        Departments = [new(Engineering, "Engineering", "ENG", false), new(Sales, "Sales", "SAL", false)],
        Positions =
        [
            new(Developer, "Developer", "DEV", Engineering, DeveloperReportsTo is null ? null : Guid.Parse(DeveloperReportsTo), DeveloperPlaces, 0, DeveloperNeedsApproval, false),
            new(Lead, "Team Lead", "LEAD", Engineering, null, 5, 1, false, false),
            .. StagedPositions,
        ],
        WorkModes = [new(WorkMode, "Office")],
        EmploymentTypes = [new("full_time", "Full-Time"), new("part_time", "Part-Time")],
        EmploymentTypeCodes = new Dictionary<int, string> { [1] = "full_time", [2] = "part_time" },
        Employees = Employees,
        OtherDraftEmails = OtherDraftEmails,
    };

    public BulkImportTestCompany Check(bool detectDifferences = true)
    {
        foreach (var person in People)
        {
            person.Values.Clear();
            person.Issues.Clear();
            person.Differences.Clear();
            person.Existing = null;
        }
        BulkImportEvaluator.Evaluate(People, Data(), detectDifferences);
        return this;
    }

    /// <summary>The whole run after a check, for the planner and the statuses.</summary>
    public BulkImportState State(string revisionStatus = BulkOnboardingRevisionStatus.Validated) => new()
    {
        Run = new BulkOnboardingBatch { Id = Guid.NewGuid(), LegalEntityId = LegalEntityId },
        Revisions = [new BulkOnboardingRevision { Id = RevisionId, RevisionNumber = 1, Status = revisionStatus }],
        Records = People.Select(p => p.Record).ToList(),
        Proposals = Proposals,
        Decisions = Decisions,
        Reference = Data(),
        Candidates = People,
    };

    public void Decide(BulkImportCandidate person, string fieldKey, string choice)
    {
        var difference = person.Differences.Single(d => d.FieldKey == fieldKey);
        Decisions.Add(new BulkOnboardingFieldDecision
        {
            Id = Guid.NewGuid(), RecordId = person.Record.Id, FieldKey = fieldKey, Choice = choice,
            CurrentValueHash = BulkImportEvaluator.Hash(fieldKey, difference.CurrentValue),
            ProposedValueHash = BulkImportEvaluator.Hash(fieldKey, difference.ProposedValue),
        });
    }
}

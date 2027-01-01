using ONEVO.Application.Features.CoreHr.BulkOnboarding.Models;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.Services;
using ONEVO.Domain.Features.CoreHr.Entities;
using Xunit;
using Codes = ONEVO.Application.Features.CoreHr.BulkOnboarding.Models.BulkImportIssueCodes;
using Fields = ONEVO.Application.Features.CoreHr.BulkOnboarding.Helpers.BulkImportFieldCatalog;

namespace ONEVO.Tests.Unit.Features.CoreHr.BulkOnboarding;

/// <summary>What the import finds out about each person: values, problems, who they are, and what differs.</summary>
public sealed class BulkImportEvaluatorTests
{
    private readonly BulkImportTestCompany _company = new();

    private static IEnumerable<string> Blocking(BulkImportCandidate c) => c.Issues.Where(i => i.Blocking).Select(i => i.Code);

    [Fact]
    public void CompletePerson_IsReady_WithDefaultsFilledIn()
    {
        var jane = _company.Person("Jane");
        _company.Check();

        Assert.False(jane.Blocked);
        Assert.Null(jane.Existing);
        Assert.Equal(_company.Developer, jane.Value(Fields.Position));
        Assert.Equal("full_time", jane.Value(Fields.EmploymentType));
        Assert.Equal(BulkImportValueSource.Default, jane.Values[Fields.WorkMode].Source);
    }

    [Fact]
    public void EveryProblemOfAPerson_IsListedAtOnce()
    {
        var jane = _company.Person("Jane", (Fields.WorkEmail, "nope"), (Fields.StartDate, "soon"), (Fields.Department, "Enginering"),
            (Fields.EmployeeNumber, ""), (Fields.Position, "Pilot"));
        _company.Check();

        Assert.Equal(
            new[] { Codes.EmailInvalid, Codes.DateInvalid, Codes.DepartmentNotFound, Codes.PositionNotFound, Codes.RequiredValueMissing }.Order(),
            Blocking(jane).Order());
        // A likely name is offered, never applied.
        Assert.Equal(_company.Engineering, jane.Issues.Single(i => i.Code == Codes.DepartmentNotFound).RelatedId);
        Assert.Null(jane.Value(Fields.Department));
    }

    [Fact]
    public void PositionOfAnotherDepartment_IsAMismatch()
    {
        var jane = _company.Person("Jane", (Fields.Department, "Sales"));
        _company.Check();
        Assert.Equal([Codes.PositionDepartmentMismatch], Blocking(jane));
    }

    [Fact]
    public void Department_IsTakenFromThePositionWhenTheFileHasNone()
    {
        var jane = _company.Person("Jane", (Fields.Department, ""));
        _company.Check();
        Assert.False(jane.Blocked);
        Assert.Equal(_company.Engineering, jane.Value(Fields.Department));
    }

    [Fact]
    public void AmbiguousDates_WaitForTheFormat_UnlessTheColumnSettlesIt()
    {
        var jane = _company.Person("Jane", (Fields.StartDate, "03/01/2027"));
        _company.Check();
        Assert.Equal([Codes.DateAmbiguous], Blocking(jane));

        _company.Person("Joe", (Fields.StartDate, "25/01/2027"));
        _company.Check();
        Assert.Equal("2027-01-03", jane.Value(Fields.StartDate));
    }

    [Fact]
    public void EditedValue_WinsOverTheFile_AndAnEmptyEditRemovesIt()
    {
        var jane = _company.Person("Jane", (Fields.WorkEmail, "nope"), (Fields.Phone, "+94771234567"));
        jane.Edits[Fields.WorkEmail] = new("jane@example.com", "nope", Guid.Empty, default);
        jane.Edits[Fields.Phone] = new(null, null, Guid.Empty, default);
        _company.Check();

        Assert.False(jane.Blocked);
        Assert.Equal(BulkImportValueSource.Edit, jane.Values[Fields.WorkEmail].Source);
        Assert.Null(jane.Value(Fields.Phone));
    }

    [Fact]
    public void SamePersonTwiceInTheFile_KeepsTheFirstAndHoldsTheSecond()
    {
        var first = _company.Person("Jane");
        var second = _company.Person("Janet", (Fields.WorkEmail, "JANE@example.com"));
        _company.Check();
        Assert.False(first.Blocked);
        Assert.Equal([Codes.DuplicateFileIdentity], Blocking(second));
    }

    [Fact]
    public void SomeoneAlreadyBeingOnboardedElsewhere_IsHeld()
    {
        _company.OtherDraftEmails.Add("jane@example.com");
        var jane = _company.Person("Jane");
        _company.Check();
        Assert.Equal([Codes.DraftConflict], Blocking(jane));
    }

    // ---- Places ----

    [Fact]
    public void MorePeopleThanPlaces_HoldsOnlyTheOnesOverTheLimit()
    {
        _company.DeveloperPlaces = 3;
        var people = Enumerable.Range(1, 5).Select(i => _company.Person($"P{i}")).ToList();
        _company.Check();
        Assert.All(people.Take(3), p => Assert.False(p.Blocked));
        Assert.All(people.Skip(3), p => Assert.Equal([Codes.PositionCapacity], Blocking(p)));
    }

    [Fact]
    public void OnePersonWithoutPlace_IsDescribedInTheSingular()
    {
        _company.DeveloperPlaces = 0;
        var jane = _company.Person("Jane");
        _company.Check();
        Assert.EndsWith("has 0 free places and 1 person in this import needs one.", jane.Issues.Single(i => i.Code == Codes.PositionCapacity).Message);
    }

    [Fact]
    public void BlockedPeople_DoNotUseUpPlaces()
    {
        _company.DeveloperPlaces = 1;
        _company.Person("Bad", (Fields.WorkEmail, "nope"));
        var jane = _company.Person("Jane");
        _company.Check();
        Assert.False(jane.Blocked);
    }

    [Fact]
    public void PositionThatNeedsApproval_IsANoteAndDoesNotBlock()
    {
        _company.DeveloperNeedsApproval = true;
        var jane = _company.Person("Jane");
        _company.Check();
        Assert.False(jane.Blocked);
        Assert.Contains(jane.Issues, i => i.Code == Codes.PositionApprovalRequired);
    }

    // ---- Managers ----

    [Theory]
    [InlineData("ann@example.com")]
    [InlineData("e-1")]
    public void Manager_IsFoundByEmailOrNumber(string text)
    {
        var jane = _company.Person("Jane", (Fields.ReportingManager, text));
        _company.Check();
        Assert.False(jane.Blocked);
        Assert.Equal(_company.Ann.Id.ToString(), jane.Value(Fields.ReportingManager));
    }

    [Fact]
    public void Manager_IsNeverMatchedByName()
    {
        var jane = _company.Person("Jane", (Fields.ReportingManager, "Ann Lead"));
        _company.Check();
        Assert.Equal([Codes.ManagerNotFound], Blocking(jane));
    }

    [Fact]
    public void Manager_CanBeSomeoneFurtherDownTheSameFile()
    {
        var jane = _company.Person("Jane", (Fields.ReportingManager, "boss@example.com"));
        var boss = _company.Person("Boss", (Fields.Position, "Team Lead"));
        _company.Check();
        Assert.False(jane.Blocked);
        Assert.Equal(BulkImportRef.Record(boss.Record.Id), jane.Value(Fields.ReportingManager));
    }

    [Fact]
    public void WhoeverReportsToAHeldPerson_IsHeldToo_AllTheWayDown()
    {
        var jane = _company.Person("Jane", (Fields.ReportingManager, "mid@example.com"));
        var mid = _company.Person("Mid", (Fields.ReportingManager, "boss@example.com"));
        _company.Person("Boss", (Fields.Position, "Pilot"));
        _company.Check();
        Assert.Equal([Codes.ManagerUnavailable], Blocking(mid));
        Assert.Equal([Codes.ManagerUnavailable], Blocking(jane));
    }

    [Fact]
    public void ManagersInALoop_AreHeld_OnlyThoseInTheLoop()
    {
        var a = _company.Person("A", (Fields.ReportingManager, "b@example.com"));
        var b = _company.Person("B", (Fields.ReportingManager, "a@example.com"));
        var self = _company.Person("Self", (Fields.ReportingManager, "self@example.com"));
        var free = _company.Person("Free");
        _company.Check();
        Assert.Contains(Codes.ManagerCycle, Blocking(a));
        Assert.Contains(Codes.ManagerCycle, Blocking(b));
        Assert.Contains(Codes.ManagerSelf, Blocking(self));
        Assert.False(free.Blocked);
    }

    [Fact]
    public void NoManagerInTheFile_UsesTheOnlyHolderOfThePositionAbove_AndAsksWhenThereAreSeveral()
    {
        _company.DeveloperReportsTo = _company.Lead;
        var jane = _company.Person("Jane");
        _company.Check();
        Assert.Equal(_company.Ann.Id.ToString(), jane.Value(Fields.ReportingManager));

        _company.Employee("Bob", "Lead", "bob@example.com", "E-2", _company.Lead);
        _company.Check();
        Assert.Equal([Codes.ManagerRequired], Blocking(jane));
    }

    [Fact]
    public void ManagerWhoLeft_CannotBeChosen()
    {
        _company.Employee("Gone", "Away", "gone@example.com", "E-9", _company.Lead, left: true);
        var jane = _company.Person("Jane", (Fields.ReportingManager, "gone@example.com"));
        _company.Check();
        Assert.Equal([Codes.ManagerUnavailable], Blocking(jane));
    }

    // ---- Existing employees ----

    [Fact]
    public void ExistingEmployee_WithTheSameValues_IsIdentical()
    {
        var ann = Existing();
        _company.Check();
        Assert.Equal(_company.Ann.Id, ann.Existing!.Id);
        Assert.Empty(ann.Differences);
        Assert.False(ann.Blocked);
    }

    [Fact]
    public void ExistingEmployee_ShowsOnlyRealDifferences_NeverADefault()
    {
        _company.Options.DefaultEmploymentType = "part_time";
        var ann = Existing((Fields.FirstName, "Anne"), (Fields.StartDate, "2021-02-02"), (Fields.Phone, "+94 77 123 4567"));
        _company.Check();

        Assert.Equal(new[] { Fields.FirstName, Fields.Phone, Fields.StartDate }.Order(), ann.Differences.Select(d => d.FieldKey).Order());
        Assert.False(ann.Differences.Single(d => d.FieldKey == Fields.StartDate).CanApply);
        Assert.True(ann.Differences.Single(d => d.FieldKey == Fields.Phone).CanApply);
        Assert.Equal("+94771234567", ann.Differences.Single(d => d.FieldKey == Fields.Phone).ProposedValue);
    }

    [Fact]
    public void ExistingEmployee_WithAValueThatCannotBeUsed_IsNotHeld()
    {
        var ann = Existing((Fields.Position, "Pilot"), (Fields.LastName, ""));
        _company.Check();
        Assert.False(ann.Blocked);
        var position = Assert.Single(ann.Differences);
        Assert.False(position.CanApply);
        Assert.Contains("does not exist", position.Reason);
    }

    [Fact]
    public void DifferencesSwitchedOff_LeavesExistingEmployeesAlone()
    {
        var ann = Existing((Fields.FirstName, "Anne"));
        _company.Check(detectDifferences: false);
        Assert.NotNull(ann.Existing);
        Assert.Empty(ann.Differences);
    }

    [Fact]
    public void EmailOfOneEmployeeAndNumberOfAnother_IsAConflict()
    {
        _company.Employee("Bob", "Lead", "bob@example.com", "E-2", _company.Lead);
        var mixed = Existing((Fields.EmployeeNumber, "E-2"));
        _company.Check();
        Assert.Null(mixed.Existing);
        Assert.Contains(Codes.IdentityConflict, Blocking(mixed));
    }

    [Fact]
    public void SomeoneElsesNumberWithADifferentEmail_NeverUpdatesThatEmployee()
    {
        var jane = _company.Person("Jane", (Fields.EmployeeNumber, "E-1"));
        _company.Check();
        Assert.Null(jane.Existing);
        Assert.Equal([Codes.IdentityConflict], Blocking(jane));
    }

    [Fact]
    public void MaskedValueFromADownload_IsNotAValue()
    {
        var ann = Existing((Fields.BankAccountNumber, "••••1234"));
        _company.Check();
        Assert.Empty(ann.Differences);
        Assert.False(ann.Values.ContainsKey(Fields.BankAccountNumber));
    }

    [Fact]
    public void Decision_StopsCountingWhenTheSystemOrTheFileValueChanges()
    {
        var ann = Existing((Fields.FirstName, "Anne"));
        _company.Check();
        _company.Decide(ann, Fields.FirstName, BulkOnboardingDecisionChoice.ApplyProposal);
        Assert.Equal(BulkOnboardingDecisionChoice.ApplyProposal, _company.State().DecisionOf(ann.Record.Id, ann.Differences[0]));

        ann.Edits[Fields.FirstName] = new("Annette", "Anne", Guid.Empty, default);
        _company.Check();
        Assert.Equal(BulkImportDecisions.Changed, _company.State().DecisionOf(ann.Record.Id, ann.Differences[0]));
    }

    private BulkImportCandidate Existing(params (string, string)[] changes) => _company.Person("Ann",
        [(Fields.LastName, "Lead"), (Fields.EmployeeNumber, "E-1"), (Fields.StartDate, "2020-01-01"), (Fields.Position, "Team Lead"), .. changes]);
}

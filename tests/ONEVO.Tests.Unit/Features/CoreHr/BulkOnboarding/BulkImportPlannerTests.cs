using Moq;
using ONEVO.Application.Common.Authorization;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.Models;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.Queries.BulkImport;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.Services;
using ONEVO.Domain.Features.CoreHr.Entities;
using Xunit;
using Fields = ONEVO.Application.Features.CoreHr.BulkOnboarding.Helpers.BulkImportFieldCatalog;

namespace ONEVO.Tests.Unit.Features.CoreHr.BulkOnboarding;

/// <summary>Who a confirmation includes, who may confirm it, what the run is called afterwards, and the hierarchy.</summary>
public sealed class BulkImportPlannerTests
{
    private readonly BulkImportTestCompany _company = new();

    private static BulkImportPlanner Planner(params string[] permissions)
    {
        var user = new Mock<ICurrentUser>();
        user.Setup(u => u.HasPermission(It.IsAny<string>())).Returns((string p) => permissions.Contains(p));
        return new BulkImportPlanner(user.Object);
    }

    [Fact]
    public void Select_PutsManagersFirst_AndLeavesUnresolvedPeopleOut()
    {
        var jane = _company.Person("Jane", (Fields.ReportingManager, "boss@example.com"));
        _company.Person("Bad", (Fields.WorkEmail, "nope"));
        var boss = _company.Person("Boss", (Fields.Position, "Team Lead"));
        var selection = BulkImportPlanner.Select(_company.Check().State());
        Assert.Equal([boss, jane], selection.Creates);
    }

    [Fact]
    public void Select_UpdatesOnlyEmployeesWithAnAcceptedChange()
    {
        var ann = Ann();
        _company.Check();
        Assert.Empty(BulkImportPlanner.Select(_company.State()).Updates);
        _company.Decide(ann, Fields.FirstName, BulkOnboardingDecisionChoice.KeepCurrent);
        Assert.Empty(BulkImportPlanner.Select(_company.State()).Updates);
        _company.Decisions.Clear();
        _company.Decide(ann, Fields.FirstName, BulkOnboardingDecisionChoice.ApplyProposal);
        Assert.Equal([ann], BulkImportPlanner.Select(_company.State()).Updates);
    }

    [Fact]
    public void Select_PublishesOnlyTheStagedChangesSomeoneNeeds_DepartmentsFirst()
    {
        var department = Proposal(BulkOnboardingProposalType.CreateDepartment, "Support");
        var position = Proposal(BulkOnboardingProposalType.CreatePosition, "Agent");
        position.DepartmentProposalId = department.Id;
        Proposal(BulkOnboardingProposalType.CreateDepartment, "Unused");
        _company.Proposals.Reverse();
        _company.StagedPositions.Add(new(BulkImportRef.Proposal(position.Id), "Agent", null, null, null, 1, 0, false, true));
        _company.Person("Jane", (Fields.Department, ""), (Fields.Position, "Agent"));

        var selection = BulkImportPlanner.Select(_company.Check().State());

        Assert.Equal([department, position], selection.OrgChanges);
        Assert.Contains("manage the organization", Planner().Refusal(selection, _company.State()));
        Assert.Null(Planner(PermissionCatalog.Org.Manage).Refusal(selection, _company.State()));
    }

    [Fact]
    public void Refusal_NobodySelected_AndBankDetailsWithoutThePermission()
    {
        var empty = BulkImportPlanner.Select(_company.State());
        Assert.NotNull(Planner().Refusal(empty, _company.State()));

        _company.Person("Jane", (Fields.BankAccountNumber, "12345678"));
        var jane = _company.People[0];
        jane.Edits[Fields.BankName] = new("Bank", null, Guid.Empty, default);
        foreach (var key in Fields.BankRequiredKeys.Where(k => k is not (Fields.BankAccountNumber or Fields.BankName)))
            jane.Edits[key] = new("Jane New", null, Guid.Empty, default);
        var selection = BulkImportPlanner.Select(_company.Check().State());
        Assert.Single(selection.Creates);
        Assert.Contains("bank details", Planner().Refusal(selection, _company.State()));
        Assert.Null(Planner(PermissionCatalog.Employees.ReadSensitive).Refusal(selection, _company.State()));
    }

    // ---- Status of the run ----

    [Theory]
    [InlineData(BulkOnboardingRunStatus.InReview, BulkOnboardingRecordStatus.Ready, BulkOnboardingRecordStatus.Unresolved)]
    [InlineData(BulkOnboardingRunStatus.PartiallyCompleted, BulkOnboardingRecordStatus.Onboarded, BulkOnboardingRecordStatus.Unresolved)]
    [InlineData(BulkOnboardingRunStatus.PartiallyCompleted, BulkOnboardingRecordStatus.Onboarded, BulkOnboardingRecordStatus.WaitingForSeat)]
    [InlineData(BulkOnboardingRunStatus.Completed, BulkOnboardingRecordStatus.Onboarded, BulkOnboardingRecordStatus.Existing)]
    [InlineData(BulkOnboardingRunStatus.Failed, BulkOnboardingRecordStatus.Failed, BulkOnboardingRecordStatus.Unresolved)]
    public void RunStatus_FollowsItsPeople(string expected, params string[] statuses)
    {
        foreach (var status in statuses)
        {
            var record = _company.Person("P" + status).Record;
            record.RecordStatus = status;
            record.OnboardedAt = status == BulkOnboardingRecordStatus.Onboarded ? DateTimeOffset.UnixEpoch : null;
        }
        Assert.Equal(expected, BulkImportRunService.RunStatusOf(_company.State()));
    }

    [Fact]
    public void RunStatus_WithNothingMappedYet_IsADraft() =>
        Assert.Equal(BulkOnboardingRunStatus.Draft, BulkImportRunService.RunStatusOf(_company.State(BulkOnboardingRevisionStatus.Uploaded)));

    [Fact]
    public void RevisionCounts_StayAsReviewedOnceItWasConfirmed()
    {
        _company.Person("Jane").Row.Classification = BulkOnboardingClassification.Identical;
        var state = _company.State(BulkOnboardingRevisionStatus.Frozen);
        state.Current.ReadyNewCount = 1;
        BulkImportRunService.RefreshCounts(state);
        Assert.Equal((1, 0), (state.Current.ReadyNewCount, state.Current.IdenticalCount));
    }

    // ---- Hierarchy ----

    [Fact]
    public void Hierarchy_ShowsNewPeopleUnderTheirManagers_WithoutTheUnresolved()
    {
        var jane = _company.Person("Jane", (Fields.ReportingManager, "boss@example.com"));
        var boss = _company.Person("Boss", (Fields.Position, "Team Lead"), (Fields.ReportingManager, "ann@example.com"));
        _company.Person("Bad", (Fields.WorkEmail, "nope"));
        jane.Record.RecordStatus = boss.Record.RecordStatus = BulkOnboardingRecordStatus.Ready;

        var tree = GetBulkImportHierarchyQueryHandler.Build(_company.Check().State());

        var nodes = tree.Nodes.ToDictionary(n => n.Id);
        Assert.Equal(3, nodes.Count);
        Assert.Equal(BulkImportRef.Record(boss.Record.Id), nodes[BulkImportRef.Record(jane.Record.Id)].ParentId);
        Assert.Equal(_company.Ann.Id.ToString(), nodes[BulkImportRef.Record(boss.Record.Id)].ParentId);
        Assert.Equal(("existing", null), (nodes[_company.Ann.Id.ToString()].Kind, nodes[_company.Ann.Id.ToString()].ParentId));
        Assert.Equal((2, 1), (tree.NewCount, tree.UnresolvedCount));
    }

    [Fact]
    public void Hierarchy_WithManagersInALoopInTheLiveData_StillEnds()
    {
        var bob = _company.Employee("Bob", "Lead", "bob@example.com", "E-2", _company.Lead) with { ReportsToEmployeeId = _company.Ann.Id };
        _company.Employees = [_company.Ann with { ReportsToEmployeeId = bob.Id }, bob];
        Ann();
        var tree = GetBulkImportHierarchyQueryHandler.Build(_company.Check().State());
        Assert.Equal(2, tree.Nodes.Count);
        Assert.Single(tree.Nodes, n => n.ParentId is null);
    }

    private BulkImportCandidate Ann() => _company.Person("Anne",
        (Fields.LastName, "Lead"), (Fields.WorkEmail, "ann@example.com"), (Fields.EmployeeNumber, "E-1"), (Fields.StartDate, "2020-01-01"), (Fields.Position, "Team Lead"));

    private BulkOnboardingOrgProposal Proposal(string type, string name)
    {
        var proposal = new BulkOnboardingOrgProposal { Id = Guid.NewGuid(), ProposalType = type, Name = name, Status = BulkOnboardingProposalStatus.Staged };
        _company.Proposals.Add(proposal);
        return proposal;
    }
}

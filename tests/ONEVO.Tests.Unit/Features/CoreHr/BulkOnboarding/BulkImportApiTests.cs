using System.Reflection;
using System.Security.Claims;
using FluentValidation.TestHelper;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using ONEVO.Api.Controllers.Tenant.CoreHr;
using ONEVO.Api.Filters;
using ONEVO.Application.Common.Authorization;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.Commands.BulkImport;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.Models;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.Validation;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Infrastructure.Identity.CurrentUser;
using Xunit;
using Fields = ONEVO.Application.Features.CoreHr.BulkOnboarding.Helpers.BulkImportFieldCatalog;

namespace ONEVO.Tests.Unit.Features.CoreHr.BulkOnboarding;

/// <summary>Who may call the import, what it accepts, and whom the background worker acts as.</summary>
public sealed class BulkImportApiTests
{
    [Fact]
    public void EveryAction_NeedsEmployeesWrite()
    {
        var actions = typeof(BulkOnboardingController).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(m => m.GetCustomAttributes<HttpMethodAttribute>().Any()).ToList();
        Assert.True(actions.Count > 20);
        Assert.All(actions, m => Assert.Equal(PermissionCatalog.Employees.Write, m.GetCustomAttribute<RequirePermissionAttribute>()?.Permission));
    }

    [Fact]
    public void Finalize_IsIdempotent() =>
        Assert.NotNull(typeof(BulkOnboardingController).GetMethod(nameof(BulkOnboardingController.Finalize))!.GetCustomAttribute<IdempotentAttribute>());

    // ---- Validators ----

    [Fact]
    public void Edit_AcceptsKnownFieldsOnly()
    {
        var validator = new EditBulkImportRecordsCommandValidator();
        EditBulkImportRecordsCommand Edit(string key, string? value) => new(Guid.NewGuid(), [Guid.NewGuid()], new Dictionary<string, string?> { [key] = value }, null);
        validator.TestValidate(Edit(Fields.FirstName, null)).ShouldNotHaveAnyValidationErrors();
        validator.TestValidate(Edit("salary", "1")).ShouldHaveValidationErrorFor(x => x.Changes);
        validator.TestValidate(Edit(Fields.FirstName, new string('x', 2_001))).ShouldHaveValidationErrorFor(x => x.Changes);
        validator.TestValidate(new EditBulkImportRecordsCommand(Guid.NewGuid(), [], new Dictionary<string, string?>(), null)).ShouldHaveValidationErrorFor(x => x.RecordIds);
    }

    [Fact]
    public void Decisions_NeedAKnownChoice_AndDecideAValueOnce()
    {
        var validator = new DecideBulkImportDifferencesCommandValidator();
        var record = Guid.NewGuid();
        BulkImportDecisionInput Input(string choice) => new(record, Fields.FirstName, choice);
        DecideBulkImportDifferencesCommand Decide(params BulkImportDecisionInput[] inputs) => new(Guid.NewGuid(), inputs, null);
        validator.TestValidate(Decide(Input(BulkOnboardingDecisionChoice.KeepCurrent))).ShouldNotHaveAnyValidationErrors();
        validator.TestValidate(Decide(Input("maybe"))).ShouldHaveValidationErrorFor(x => x.Decisions);
        validator.TestValidate(Decide(Input(BulkOnboardingDecisionChoice.KeepCurrent), Input(BulkOnboardingDecisionChoice.ApplyProposal)))
            .ShouldHaveValidationErrorFor(x => x.Decisions);
    }

    [Theory]
    [InlineData(BulkOnboardingProposalType.CreatePosition, "ABCDE", 1, true)]
    [InlineData(BulkOnboardingProposalType.CreatePosition, "ABCDEF", 1, false)]
    [InlineData(BulkOnboardingProposalType.CreateDepartment, "ABCDEF", 1, true)]
    [InlineData(BulkOnboardingProposalType.CreateDepartment, "A B", 1, false)]
    [InlineData(BulkOnboardingProposalType.IncreaseCapacity, null, 0, false)]
    [InlineData("delete_department", null, 1, false)]
    public void OrgChange_FollowsTheOrganizationScreensLimits(string type, string? code, int capacity, bool valid) =>
        Assert.Equal(valid, new StageBulkImportOrgChangeCommandValidator().Validate(
            new StageBulkImportOrgChangeCommand(Guid.NewGuid(), type, "Name", code, null, null, null, null, capacity, [], null)).IsValid);

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    public void Finalize_NeedsAtLeastOneTick(bool creates, bool updates, bool valid) =>
        Assert.Equal(valid, new FinalizeBulkImportCommandValidator().Validate(
            new FinalizeBulkImportCommand(Guid.NewGuid(), Guid.NewGuid(), creates, updates)).IsValid);

    [Fact]
    public void Mapping_IsBounded()
    {
        var validator = new SaveBulkImportMappingCommandValidator();
        SaveBulkImportMappingCommand Map(int columns) => new(Guid.NewGuid(),
            Enumerable.Range(0, columns).Select(i => new BulkImportColumnMapping(i, null)).ToList(), new BulkImportOptions(), true, null);
        Assert.True(validator.Validate(Map(100)).IsValid);
        Assert.False(validator.Validate(Map(101)).IsValid);
    }

    // ---- Background actor ----

    [Fact]
    public void Worker_ActsAsThePersonWhoConfirmed_WithTheirPermissionsOnly()
    {
        var actor = new BackgroundActor();
        var service = new CurrentUserService(new HttpContextAccessor(), actor);
        Assert.False(service.IsAuthenticated);

        var user = new BackgroundActorUser(Guid.NewGuid(), Guid.NewGuid(), "hr@example.com", ["employees:write"], Guid.NewGuid());
        actor.ActAs(user);

        Assert.Equal((user.UserId, user.TenantId, user.Email, user.LegalEntityId), (service.UserId, service.TenantId, service.Email, service.LegalEntityId));
        Assert.True(service.HasPermission("employees:write"));
        Assert.False(service.HasPermission("org:manage"));
    }

    [Fact]
    public void WebRequest_IsNeverReplacedByABackgroundActor()
    {
        var actor = new BackgroundActor();
        actor.ActAs(new BackgroundActorUser(Guid.NewGuid(), Guid.NewGuid(), "hr@example.com", ["org:manage"], null));
        var signedIn = Guid.NewGuid();
        var accessor = new HttpContextAccessor
        {
            HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, signedIn.ToString())], "test")) },
        };
        var service = new CurrentUserService(accessor, actor);
        Assert.Equal(signedIn, service.UserId);
        Assert.False(service.HasPermission("org:manage"));
        accessor.HttpContext = new DefaultHttpContext();
        Assert.False(service.IsAuthenticated);
    }
}

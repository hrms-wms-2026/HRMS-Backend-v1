using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Moq;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.Onboarding.Models;
using ONEVO.Application.Features.CoreHr.Onboarding.Services;
using ONEVO.Application.Features.DevPlatform.ConfigurationTemplates.Execution;
using ONEVO.Application.Features.DevPlatform.ConfigurationTemplates.Execution.Checklists;
using ONEVO.Application.Features.OrgStructure.RepositoryInterfaces;
using ONEVO.Domain.Features.OrgStructure.Entities;
using ONEVO.Infrastructure.Persistence;
using ONEVO.Infrastructure.Persistence.Interceptors;
using ONEVO.Infrastructure.Persistence.Repositories.CoreHr;
using ONEVO.Infrastructure.Persistence.Seeders;
using Xunit;

namespace ONEVO.Tests.Unit.Features.DevPlatform.ConfigurationTemplates;

public sealed class ChecklistTemplatePackExecutorTests
{
    private static readonly Guid TenantId = Guid.NewGuid();
    private static readonly Guid OtherTenantId = Guid.NewGuid();
    private static readonly Guid OwnerUserId = Guid.NewGuid();
    private static readonly Guid CompanyA = Guid.NewGuid();
    private static readonly Guid CompanyB = Guid.NewGuid();

    private readonly ApplicationDbContext _db = CreateDb();
    private readonly Mock<ILegalEntityRepository> _legalEntities = new();
    private readonly Mock<ITenantOwnerLookup> _owners = new();

    public ChecklistTemplatePackExecutorTests()
    {
        _legalEntities.Setup(r => r.ListAccessibleAsync(TenantId, It.IsAny<Guid>(), true, false, It.IsAny<CancellationToken>()))
            .ReturnsAsync([
                new LegalEntity { Id = CompanyA, TenantId = TenantId, Name = "Company A" },
                new LegalEntity { Id = CompanyB, TenantId = TenantId, Name = "Company B" },
            ]);
        _owners.Setup(o => o.GetOwnerUserIdAsync(TenantId, It.IsAny<CancellationToken>())).ReturnsAsync(OwnerUserId);
    }

    private static ApplicationDbContext CreateDb()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new ApplicationDbContext(
            options,
            new AuditableEntityInterceptor(new Mock<ICurrentUser>().Object, new Mock<IDateTimeProvider>().Object),
            new SoftDeleteInterceptor(new Mock<IDateTimeProvider>().Object),
            new DomainEventDispatchInterceptor(new Mock<MediatR.IPublisher>().Object),
            new Mock<ITenantContext>().Object);
    }

    private ChecklistTemplatePackExecutor BuildSut() => new(
        new EfChecklistTemplateRepository(_db),
        _legalEntities.Object,
        _owners.Object,
        new ChecklistTemplateTaskInputResolver(new Mock<IPositionRepository>().Object));

    private static readonly string Seed = SystemConfigurationTemplateSeeder.StandardOffboardingPayloadJson();

    [Fact]
    public async Task SeedPayloads_PassTheirExecutorsValidation()
    {
        (await BuildSut().ValidatePayloadAsync(Seed)).Should().BeEmpty();

        var timeOff = new ONEVO.Application.Features.DevPlatform.ConfigurationTemplates.Execution.TimeOff.TimeOffPolicyTemplateExecutor(
            null!, null!, null!, null!);
        (await timeOff.ValidatePayloadAsync(SystemConfigurationTemplateSeeder.TimeOffLkStandardPayloadJson())).Should().BeEmpty();
    }

    [Theory]
    [InlineData("""{"schema_version":1,"checklist_templates":[]}""", "at least one checklist template")]
    [InlineData("""{"schema_version":1,"checklist_templates":[{"template_type":"exit","name":"X","tasks":[{"title":"t","ownerType":"employee","dueOffsetDays":0,"sequence":1,"isRequired":true,"category":null,"description":null,"priority":null}]}]}""", "templateType must be")]
    [InlineData("""{"schema_version":1,"checklist_templates":[{"template_type":"offboarding","name":"X","tasks":[{"title":"t","ownerType":"boss","dueOffsetDays":0,"sequence":1,"isRequired":true,"category":null,"description":null,"priority":null}]}]}""", "Unknown checklist task assignee")]
    [InlineData("""{"schema_version":1,"checklist_templates":[{"template_type":"offboarding","name":"X","tasks":[{"title":"t","ownerType":"hr","dueOffsetDays":-1,"sequence":1,"isRequired":true,"category":null,"description":null,"priority":null}]}]}""", "Due Offset Days")]
    [InlineData("""{"schema_version":1,"checklist_templates":[{"template_type":"offboarding","name":"X","tasks":[]}]}""", "at least one task")]
    public async Task ValidatePayload_UsesTheChecklistBuilderRules(string payload, string expected)
    {
        var errors = await BuildSut().ValidatePayloadAsync(payload);

        errors.Should().Contain(e => e.Contains(expected));
    }

    [Fact]
    public async Task ExecuteAsync_CreatesTheTemplatePerCompany_WithOwnerAssignedToStaffTasks()
    {
        var result = await BuildSut().ExecuteAsync(TenantId, Seed, CancellationToken.None);

        result.Created.Should().HaveCount(2);
        var templates = await _db.ChecklistTemplates.ToListAsync();
        templates.Should().HaveCount(2);
        templates.Select(t => t.LegalEntityId).Should().BeEquivalentTo(new Guid?[] { CompanyA, CompanyB });
        templates.Should().OnlyContain(t => t.TenantId == TenantId && t.TemplateType == "offboarding" && t.IsActive);

        var tasks = ChecklistTaskJsonContract.Parse(templates[0].TasksJson, ChecklistTaskDueRuleMode.OffsetDays);
        tasks.Should().HaveCount(8);
        tasks.Where(t => t.OwnerType == ChecklistTaskOwnerTypes.Employee).Should().OnlyContain(t => t.AssignedToId == null);
        tasks.Where(t => t.OwnerType != ChecklistTaskOwnerTypes.Employee).Should().OnlyContain(t => t.AssignedToId == OwnerUserId);
        result.Warnings.Should().HaveCount(2).And.OnlyContain(w => w.Contains("assigned to the tenant owner"));
    }

    [Fact]
    public async Task AppliedTemplate_IsOfferedByTheOffboardingWizard_AndCanStartAChecklist()
    {
        await BuildSut().ExecuteAsync(TenantId, Seed, CancellationToken.None);
        var repository = new EfChecklistTemplateRepository(_db);

        var matches = await repository.ListOffboardingMatchesAsync(TenantId, CompanyA, departmentId: null, positionId: null);

        var match = matches.Should().ContainSingle().Subject;
        match.Template.Name.Should().Be("Standard offboarding");
        // Starting the checklist (what SelectOffboardingChecklist does) must not need any more people.
        var definitions = ChecklistTaskJsonContract.Parse(match.Template.TasksJson, ChecklistTaskDueRuleMode.OffsetDays);
        var lastDay = new DateOnly(2026, 12, 31);
        var employeeUserId = Guid.NewGuid();
        var rows = ChecklistTaskJsonContract.ToEmployeeChecklistTasks(
            definitions, TenantId, Guid.NewGuid(), match.Template.Id, "offboarding", employeeUserId, lastDay, ChecklistTaskDueRuleMode.OffsetDays);
        rows.Should().HaveCount(8);
        rows.Should().Contain(r => r.TaskTitle == "Return laptop and equipment" && r.AssignedToId == employeeUserId && r.DueDate == lastDay);
        rows.Should().Contain(r => r.TaskTitle == "Final settlement (salary, time off, EPF/ETF)" && r.AssignedToId == OwnerUserId && r.DueDate == lastDay.AddDays(7));
    }

    [Fact]
    public async Task ExecuteAsync_SecondApply_SkipsSameNameAndType()
    {
        var sut = BuildSut();
        await sut.ExecuteAsync(TenantId, Seed, CancellationToken.None);

        var second = await sut.ExecuteAsync(TenantId, Seed, CancellationToken.None);

        second.Created.Should().BeEmpty();
        second.Warnings.Should().HaveCount(2).And.OnlyContain(w => w.Contains("already exists"));
        (await _db.ChecklistTemplates.CountAsync()).Should().Be(2);
    }

    [Fact]
    public async Task ExecuteAsync_ExistingTemplateInOneCompanyOrAnotherTenant_OnlySkipsThatCompany()
    {
        _db.ChecklistTemplates.AddRange(
            new ONEVO.Domain.Features.CoreHr.Entities.ChecklistTemplate
            {
                Id = Guid.NewGuid(), TenantId = TenantId, LegalEntityId = CompanyA, Name = "standard OFFBOARDING", TemplateType = "offboarding",
            },
            new ONEVO.Domain.Features.CoreHr.Entities.ChecklistTemplate
            {
                Id = Guid.NewGuid(), TenantId = OtherTenantId, LegalEntityId = CompanyB, Name = "Standard offboarding", TemplateType = "offboarding",
            });
        await _db.SaveChangesAsync();

        var result = await BuildSut().ExecuteAsync(TenantId, Seed, CancellationToken.None);

        result.Created.Should().ContainSingle().Which.Should().Contain("Company B");
        result.Warnings.Should().Contain(w => w.Contains("skipped for Company A"));
    }

    [Fact]
    public async Task ExecuteAsync_NoOwnerYet_FailsSoTheApplyRollsBack()
    {
        _owners.Setup(o => o.GetOwnerUserIdAsync(TenantId, It.IsAny<CancellationToken>())).ReturnsAsync((Guid?)null);

        var act = () => BuildSut().ExecuteAsync(TenantId, Seed, CancellationToken.None);

        await act.Should().ThrowAsync<ConfigurationTemplateExecutionException>().WithMessage("*no owner user*");
        (await _db.ChecklistTemplates.CountAsync()).Should().Be(0);
    }
}

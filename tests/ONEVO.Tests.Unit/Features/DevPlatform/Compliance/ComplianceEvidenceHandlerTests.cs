using System.Reflection;
using System.Text;
using FluentAssertions;
using Moq;
using ONEVO.Api.Controllers.Admin.DevPlatform.Legal;
using ONEVO.Api.Filters;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.DevPlatform.Audit.Common;
using ONEVO.Application.Features.DevPlatform.Compliance.Commands.ExportLegalAcceptances;
using ONEVO.Application.Features.DevPlatform.Compliance.Commands.ExportMonitoringConsents;
using ONEVO.Application.Features.DevPlatform.Compliance.DTOs.Responses;
using ONEVO.Application.Features.DevPlatform.Compliance.Queries.ListLegalAcceptances;
using ONEVO.Application.Features.DevPlatform.Compliance.Queries.ListMonitoringConsents;
using ONEVO.Application.Features.DevPlatform.Compliance.RepositoryInterfaces;
using ONEVO.Application.Features.DevPlatform.PlatformAccess.Helpers;
using Xunit;

namespace ONEVO.Tests.Unit.Features.DevPlatform.Compliance;

public class ComplianceEvidenceHandlerTests
{
    private static readonly DateTimeOffset At = new(2026, 12, 30, 14, 5, 9, TimeSpan.FromHours(5.5));
    private static readonly Guid TenantId = Guid.NewGuid();

    private readonly Mock<IComplianceEvidenceRepository> _evidence = new();
    private readonly Mock<IDateTimeProvider> _clock = new();

    public ComplianceEvidenceHandlerTests()
    {
        _clock.SetupGet(c => c.Today).Returns(new DateOnly(2026, 12, 31));
        ArrangeAcceptances(0);
        ArrangeConsents(0);
    }

    [Theory]
    [InlineData(0, 0, 1, 1)]
    [InlineData(-3, 5000, 1, 100)]
    [InlineData(int.MaxValue, 100, int.MaxValue / 100, 100)]
    public async Task Lists_KeepPageAndSizeInsideTheLimits(int page, int size, int expectedPage, int expectedSize)
    {
        var acceptances = await new ListLegalAcceptancesQueryHandler(_evidence.Object)
            .Handle(new ListLegalAcceptancesQuery(page, size), CancellationToken.None);
        var consents = await new ListMonitoringConsentsQueryHandler(_evidence.Object)
            .Handle(new ListMonitoringConsentsQuery(page, size), CancellationToken.None);

        acceptances.Value.Should().BeEquivalentTo(new { Page = expectedPage, PageSize = expectedSize });
        consents.Value.Should().BeEquivalentTo(new { Page = expectedPage, PageSize = expectedSize });
    }

    [Fact]
    public async Task Lists_TrimFilters_AndTreatBlankAsNotGiven()
    {
        await new ListLegalAcceptancesQueryHandler(_evidence.Object)
            .Handle(new ListLegalAcceptancesQuery(1, 25, TenantId, " terms ", " ", " jane "), CancellationToken.None);

        _evidence.Verify(r => r.ListLegalAcceptancesAsync(
            new LegalAcceptanceFilter(TenantId, "terms", null, "jane", null, null), 1, 25, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Lists_RefuseDatesInTheWrongOrder_AndALongSearch()
    {
        var acceptances = new ListLegalAcceptancesQueryHandler(_evidence.Object);
        var consents = new ListMonitoringConsentsQueryHandler(_evidence.Object);

        (await acceptances.Handle(new ListLegalAcceptancesQuery(1, 25, From: At, To: At.AddDays(-1)), CancellationToken.None))
            .StatusCode.Should().Be(400);
        (await consents.Handle(new ListMonitoringConsentsQuery(1, 25, Search: new string('a', 201)), CancellationToken.None))
            .StatusCode.Should().Be(400);
    }

    [Fact]
    public async Task AcceptanceExport_WritesOneLinePerRecord_AndKeepsTheIdsOfADeletedUser()
    {
        var userId = Guid.NewGuid();
        ArrangeAcceptances(2,
            Acceptance(userId, "Silva, Anna", "anna@acme.test"),
            Acceptance(userId, null, null));

        var result = await ExportAcceptances(new ExportLegalAcceptancesCommand());

        result.Value!.RowCount.Should().Be(2);
        result.Value.File.FileName.Should().Be("legal-acceptances-2026-12-31.csv");
        var lines = Text(result.Value);
        lines[0].Should().Be(
            "Time (UTC),Company,Company id,User,User e-mail,User id,Document,Version,Decision,Required,IP address,User agent,Source,Record id");
        lines[1].Should().StartWith(
            $"2026-12-30 08:35:09,Acme,{TenantId},\"Silva, Anna\",anna@acme.test,{userId},terms,2.0,accepted,Yes,10.0.0.1,");
        lines[2].Should().StartWith($"2026-12-30 08:35:09,Acme,{TenantId},,,{userId},terms");
    }

    [Fact]
    public async Task ConsentExport_SaysWhatWasAllowed_AndKeepsFormulasAsText()
    {
        ArrangeConsents(1, new MonitoringConsentEvidence(
            Guid.NewGuid(), At, TenantId, "Acme", Guid.NewGuid(), "E-1", "=1+1", "ravi@acme.test",
            Guid.NewGuid(), "LAPTOP", "Windows 11", true, true, false, true, false, true));

        var result = await ExportConsents(new ExportMonitoringConsentsCommand());

        result.Value!.File.FileName.Should().Be("monitoring-consents-2026-12-31.csv");
        var lines = Text(result.Value);
        lines[0].Should().Contain("Screen monitoring,App tracking,Location,Camera,Notifications,Keyboard and mouse");
        lines[1].Should().Contain("E-1,'=1+1,ravi@acme.test,").And.Contain(",Allowed,Allowed,Not allowed,Allowed,Not allowed,Allowed,LAPTOP");
    }

    [Fact]
    public async Task Exports_WithTooManyRows_AreRefused_NotCutOff()
    {
        ArrangeAcceptances(AuditLogExport.MaxRows + 1);
        ArrangeConsents(AuditLogExport.MaxRows + 1);

        (await ExportAcceptances(new ExportLegalAcceptancesCommand())).StatusCode.Should().Be(422);
        (await ExportConsents(new ExportMonitoringConsentsCommand())).StatusCode.Should().Be(422);
    }

    [Fact]
    public async Task Exports_AreAudited_WithTenantFiltersAndRowCount_NeverTheRows()
    {
        ArrangeAcceptances(1, Acceptance(Guid.NewGuid(), "Anna Silva", "anna@acme.test"));
        var command = new ExportLegalAcceptancesCommand(TenantId, "terms");

        var entry = command.DescribeAudit(await ExportAcceptances(command));
        var consentEntry = new ExportMonitoringConsentsCommand().DescribeAudit(null);

        entry.Action.Should().Be("compliance_evidence.exported");
        entry.TargetType.Should().Be("compliance_evidence");
        entry.TargetId.Should().Be("legal_acceptances");
        entry.TargetTenantId.Should().Be(TenantId);
        entry.Details.Should().BeEquivalentTo(new { documentType = "terms", rows = 1 });
        System.Text.Json.JsonSerializer.Serialize(entry.Details).Should().NotContain("anna");
        consentEntry.TargetId.Should().Be("monitoring_consents");
    }

    [Fact]
    public void OverlongFilters_AreRefused()
    {
        var acceptances = new ExportLegalAcceptancesCommandValidator();

        acceptances.Validate(new ExportLegalAcceptancesCommand(DocumentType: new string('a', 81))).IsValid.Should().BeFalse();
        acceptances.Validate(new ExportLegalAcceptancesCommand(DocumentVersion: new string('a', 51))).IsValid.Should().BeFalse();
        acceptances.Validate(new ExportLegalAcceptancesCommand()).IsValid.Should().BeTrue();
        new ExportMonitoringConsentsCommandValidator()
            .Validate(new ExportMonitoringConsentsCommand(Search: new string('a', 201))).IsValid.Should().BeFalse();
    }

    [Fact]
    public void EveryEndpoint_NeedsTheCompliancePermission()
        => typeof(AdminComplianceEvidenceController).GetCustomAttribute<RequirePlatformPermissionAttribute>()!.Permission
            .Should().Be(PlatformPermissionCatalog.ComplianceRead);

    private static LegalAcceptanceEvidence Acceptance(Guid userId, string? name, string? email) => new(
        Guid.NewGuid(), At, TenantId, "Acme", userId, name, email, "terms", "2.0", "accepted", true, "10.0.0.1", "test", "web");

    private void ArrangeAcceptances(int total, params LegalAcceptanceEvidence[] rows)
        => _evidence.Setup(r => r.ListLegalAcceptancesAsync(
                It.IsAny<LegalAcceptanceFilter>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((rows, total));

    private void ArrangeConsents(int total, params MonitoringConsentEvidence[] rows)
        => _evidence.Setup(r => r.ListMonitoringConsentsAsync(
                It.IsAny<MonitoringConsentFilter>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((rows, total));

    private Task<ONEVO.Application.Common.Models.Result<AuditLogExport>> ExportAcceptances(ExportLegalAcceptancesCommand command)
        => new ExportLegalAcceptancesCommandHandler(_evidence.Object, _clock.Object).Handle(command, CancellationToken.None);

    private Task<ONEVO.Application.Common.Models.Result<AuditLogExport>> ExportConsents(ExportMonitoringConsentsCommand command)
        => new ExportMonitoringConsentsCommandHandler(_evidence.Object, _clock.Object).Handle(command, CancellationToken.None);

    private static string[] Text(AuditLogExport export)
        => Encoding.UTF8.GetString(export.File.Content).TrimStart('\uFEFF').Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
}

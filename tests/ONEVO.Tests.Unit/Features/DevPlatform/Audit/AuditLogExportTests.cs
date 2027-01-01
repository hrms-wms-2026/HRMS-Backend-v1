using System.Reflection;
using System.Text;
using FluentAssertions;
using Moq;
using ONEVO.Api.Controllers.Admin.DevPlatform.Audit;
using ONEVO.Api.Controllers.Admin.DevPlatform.Tenants;
using ONEVO.Api.Filters;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Auth.Login.RepositoryInterfaces;
using ONEVO.Application.Features.DevPlatform.Audit.Commands.ExportPlatformAuditLogs;
using ONEVO.Application.Features.DevPlatform.Audit.Common;
using ONEVO.Application.Features.DevPlatform.Audit.RepositoryInterfaces;
using ONEVO.Application.Features.DevPlatform.PlatformAccess.Commands.ExportSignInEvents;
using ONEVO.Application.Features.DevPlatform.PlatformAccess.Helpers;
using ONEVO.Application.Features.DevPlatform.PlatformAccess.RepositoryInterfaces;
using ONEVO.Application.Features.DevPlatform.Tenancy.Commands.ExportTenantAuditLog;
using ONEVO.Application.Features.DevPlatform.Tenancy.RepositoryInterfaces;
using ONEVO.Domain.Features.Auth.Entities;
using ONEVO.Domain.Features.DevPlatform.Audit.Entities;
using ONEVO.Domain.Features.DevPlatform.PlatformAccess.Entities;
using ONEVO.Domain.Features.InfrastructureModule.Entities;
using Xunit;

namespace ONEVO.Tests.Unit.Features.DevPlatform.Audit;

public class AuditLogExportTests
{
    private static readonly DateTimeOffset At = new(2026, 12, 30, 14, 5, 9, TimeSpan.FromHours(5.5));
    private static readonly Guid TenantId = Guid.NewGuid();

    private readonly Mock<IPlatformAuditLogRepository> _adminActions = new();
    private readonly Mock<IPlatformAuthEventRepository> _authEvents = new();
    private readonly Mock<IAuditLogRepository> _tenantLog = new();
    private readonly Mock<IPlatformUserRepository> _platformUsers = new();
    private readonly Mock<ITenantRepository> _tenants = new();
    private readonly Mock<IUserRepository> _users = new();
    private readonly Mock<IDateTimeProvider> _clock = new();
    private readonly PlatformUser _admin = new() { Id = Guid.NewGuid(), Email = "admin@example.test", FullName = "Silva, Anna" };

    public AuditLogExportTests()
    {
        _clock.SetupGet(c => c.Today).Returns(new DateOnly(2026, 12, 31));
        _platformUsers.Setup(u => u.ListUsersAsync(It.IsAny<CancellationToken>())).ReturnsAsync([_admin]);
    }

    [Fact]
    public async Task AdminActions_WritesUtcTimes_QuotesCommas_AndKeepsFormulasAsText()
    {
        ArrangeAdminActions(1, new PlatformAuditLog
        {
            Id = Guid.NewGuid(),
            ActorPlatformUserId = _admin.Id,
            Action = "tenant.updated",
            TargetType = "tenant",
            TargetId = "=1+1",
            Outcome = PlatformAuditLog.OutcomeSucceeded,
            AfterJson = "{\"name\":\"Acme\"}",
            CreatedAt = At,
        });

        var result = await ExportAdminActions(new ExportPlatformAuditLogsCommand());

        result.IsSuccess.Should().BeTrue();
        result.Value!.RowCount.Should().Be(1);
        result.Value.File.FileName.Should().Be("admin-actions-2026-12-31.csv");
        var lines = Text(result.Value);
        lines[0].Should().StartWith("Time (UTC),Admin,Admin e-mail,Action");
        lines[1].Should().StartWith("2026-12-30 08:35:09,\"Silva, Anna\",admin@example.test,tenant.updated,tenant,'=1+1");
        lines[1].Should().Contain("\"{\"\"name\"\":\"\"Acme\"\"}\"");
    }

    [Fact]
    public async Task MoreRowsThanOneFileHolds_IsRefused_NotCutOff()
    {
        ArrangeAdminActions(AuditLogExport.MaxRows + 1);

        var result = await ExportAdminActions(new ExportPlatformAuditLogsCommand());

        result.IsSuccess.Should().BeFalse();
        result.StatusCode.Should().Be(422);
        result.Error.Should().Contain("10001").And.Contain("shorter date range");
    }

    [Fact]
    public async Task AdminActions_UsesTheListFilters_AndItsChecks()
    {
        ArrangeAdminActions(0);

        await ExportAdminActions(new ExportPlatformAuditLogsCommand(TargetType: "tenant", Outcome: "failed", From: At));
        var badOutcome = await ExportAdminActions(new ExportPlatformAuditLogsCommand(Outcome: "maybe"));

        var expected = new PlatformAuditLogFilter(TargetType: "tenant", Outcome: "failed", From: At);
        _adminActions.Verify(r => r.ListAsync(
            expected,
            1, AuditLogExport.MaxRows, It.IsAny<CancellationToken>()), Times.Once);
        badOutcome.StatusCode.Should().Be(400);
    }

    [Fact]
    public async Task SignInEvents_WritesOneLinePerEvent()
    {
        _authEvents.Setup(r => r.ListAsync(
                new PlatformAuthEventFilter("login_failed", "anna"), 1, AuditLogExport.MaxRows, It.IsAny<CancellationToken>()))
            .ReturnsAsync((
                [new PlatformAuthEvent { Id = Guid.NewGuid(), UserId = _admin.Id, EventType = "login_failed", SourceIp = "10.0.0.1", CreatedAt = At }],
                1));

        var result = await new ExportSignInEventsCommandHandler(_authEvents.Object, _platformUsers.Object, _clock.Object)
            .Handle(new ExportSignInEventsCommand("login_failed", "anna"), CancellationToken.None);

        result.Value!.File.FileName.Should().Be("sign-in-events-2026-12-31.csv");
        Text(result.Value)[1].Should().StartWith("2026-12-30 08:35:09,login_failed,\"Silva, Anna\",admin@example.test,");
    }

    [Fact]
    public async Task TenantLog_NeverHoldsTheRecordedValues()
    {
        _tenants.Setup(t => t.GetByIdAsync(TenantId, It.IsAny<CancellationToken>())).ReturnsAsync(new Tenant { Id = TenantId });
        _users.Setup(u => u.GetByIdsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        _tenantLog.Setup(r => r.ListByTenantIdAsync(
                TenantId, It.IsAny<AuditLogFilter>(), 1, AuditLogExport.MaxRows, It.IsAny<CancellationToken>()))
            .ReturnsAsync((
                [new AuditLog
                {
                    Id = Guid.NewGuid(), TenantId = TenantId, Action = "task.updated", ResourceType = "task",
                    OldValuesJson = "{\"description\":\"private old\"}", NewValuesJson = "{\"description\":\"private new\"}",
                    CreatedAt = At,
                }],
                1));

        var result = await ExportTenantLog(new ExportTenantAuditLogCommand(TenantId));

        var text = string.Join('\n', Text(result.Value!));
        text.Should().Contain("task.updated").And.NotContain("private");
    }

    [Fact]
    public async Task TenantLog_UnknownTenant_IsNotFound()
    {
        _tenants.Setup(t => t.GetByIdAsync(TenantId, It.IsAny<CancellationToken>())).ReturnsAsync((Tenant?)null);

        var result = await ExportTenantLog(new ExportTenantAuditLogCommand(TenantId));

        result.StatusCode.Should().Be(404);
    }

    [Fact]
    public async Task TheDownloadIsAudited_WithItsFiltersAndRowCount()
    {
        ArrangeAdminActions(0);
        var command = new ExportPlatformAuditLogsCommand(TargetType: "tenant");

        var entry = command.DescribeAudit(await ExportAdminActions(command));
        var tenantEntry = new ExportTenantAuditLogCommand(TenantId).DescribeAudit(null);

        entry.Action.Should().Be("audit_log.exported");
        entry.TargetId.Should().Be("admin_actions");
        entry.Details.Should().BeEquivalentTo(new { targetType = "tenant", rows = 0 });
        tenantEntry.TargetTenantId.Should().Be(TenantId);
    }

    [Fact]
    public void OverlongFilters_AreRefused()
    {
        var tooLong = new string('a', 201);

        new ExportPlatformAuditLogsCommandValidator().Validate(new ExportPlatformAuditLogsCommand(TargetId: tooLong))
            .IsValid.Should().BeFalse();
        new ExportSignInEventsCommandValidator().Validate(new ExportSignInEventsCommand(Search: tooLong)).IsValid.Should().BeFalse();
        new ExportTenantAuditLogCommandValidator().Validate(new ExportTenantAuditLogCommand(TenantId, tooLong)).IsValid.Should().BeFalse();
        new ExportTenantAuditLogCommandValidator().Validate(new ExportTenantAuditLogCommand(TenantId)).IsValid.Should().BeTrue();
    }

    [Theory]
    [InlineData(typeof(PlatformAuditLogsController), nameof(PlatformAuditLogsController.Export))]
    [InlineData(typeof(PlatformAuditLogsController), nameof(PlatformAuditLogsController.ExportSignInEvents))]
    [InlineData(typeof(AdminTenantAuditLogController), nameof(AdminTenantAuditLogController.Export))]
    public void Exports_NeedTheExportPermission_OnTopOfReading(Type controller, string method)
    {
        controller.GetCustomAttribute<RequirePlatformPermissionAttribute>()!.Permission
            .Should().Be(PlatformPermissionCatalog.AuditRead);
        controller.GetMethod(method)!.GetCustomAttribute<RequirePlatformPermissionAttribute>()!.Permission
            .Should().Be(PlatformPermissionCatalog.AuditExport);
    }

    private void ArrangeAdminActions(int total, params PlatformAuditLog[] rows)
        => _adminActions.Setup(r => r.ListAsync(
                It.IsAny<PlatformAuditLogFilter>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((rows, total));

    private Task<ONEVO.Application.Common.Models.Result<AuditLogExport>> ExportAdminActions(ExportPlatformAuditLogsCommand command)
        => new ExportPlatformAuditLogsCommandHandler(_adminActions.Object, _platformUsers.Object, _clock.Object)
            .Handle(command, CancellationToken.None);

    private Task<ONEVO.Application.Common.Models.Result<AuditLogExport>> ExportTenantLog(ExportTenantAuditLogCommand command)
        => new ExportTenantAuditLogCommandHandler(_tenants.Object, _tenantLog.Object, _users.Object, _clock.Object)
            .Handle(command, CancellationToken.None);

    private static string[] Text(AuditLogExport export)
        => Encoding.UTF8.GetString(export.File.Content).TrimStart('\uFEFF').Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
}

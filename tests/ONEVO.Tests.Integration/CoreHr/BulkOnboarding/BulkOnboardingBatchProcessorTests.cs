using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.OnboardingDrafts.Commands.SaveOnboardingDraft;
using ONEVO.Application.Features.CoreHr.OnboardingDrafts.DTOs.Responses;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.RepositoryInterfaces;
using ONEVO.Application.Features.CoreHr.Employee.RepositoryInterfaces;
using ONEVO.Application.Features.CoreHr.OnboardingDraft.Services;
using ONEVO.Application.Features.CoreHr.OnboardingDrafts.RepositoryInterfaces;
using ONEVO.Application.Features.DevPlatform.Tenancy.RepositoryInterfaces;
using ONEVO.Application.Features.OrgStructure.RepositoryInterfaces;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Domain.Features.InfrastructureModule.Entities;
using ONEVO.Domain.Features.OrgStructure.Entities;
using ONEVO.Domain.Lookups;
using ONEVO.Infrastructure.ExternalServices.Messaging;
using ONEVO.Infrastructure.Identity.CurrentUser;
using ONEVO.Infrastructure.Identity.Tenancy;
using ONEVO.Infrastructure.Identity.Time;
using ONEVO.Infrastructure.Persistence;
using ONEVO.Infrastructure.Persistence.Interceptors;
using ONEVO.Infrastructure.Persistence.Repositories.CoreHr;
using ONEVO.Infrastructure.Persistence.Repositories.CoreHr.BulkOnboarding;
using ONEVO.Infrastructure.Persistence.Repositories.DevPlatform.Tenancy;
using ONEVO.Infrastructure.Persistence.Repositories.OrgStructure;
using ONEVO.Infrastructure.Persistence.Repositories.TimeAttendance;
using ONEVO.Infrastructure.Services.CoreHr.BulkOnboarding;
using ONEVO.Infrastructure.Services.CoreHr.SeatEntitlement;
using ONEVO.Application.Features.TimeAttendance.RepositoryInterfaces;
using ONEVO.Tests.Integration.Support;
using Xunit;
using OnboardingDraftEntity = ONEVO.Domain.Features.CoreHr.Entities.OnboardingDraft;
using IUnitOfWork = ONEVO.Application.Common.RepositoryInterfaces.IUnitOfWork;
using WorkModeEntity = ONEVO.Domain.Features.TimeAttendance.Entities.WorkMode;

namespace ONEVO.Tests.Integration.CoreHr.BulkOnboarding;

public sealed class BulkOnboardingBatchProcessorTests : IAsyncLifetime
{

    private readonly SystemDateTimeProvider _clock = new();
    private string _connectionString = string.Empty;
    private Guid _tenantA;
    private Guid _tenantB;
    private Guid _legalEntityA;
    private Guid _legalEntityB;
    private Guid _userA;
    private Guid _userB;
    private Guid _workModeIdA;
    private Guid _workModeIdB;

    public async Task InitializeAsync()
    {
        _connectionString = await SharedSqlServerTemplate.CreateDatabaseAsync();

        await using var db = CreateContext(new TenantContextAccessor());
        db.EmploymentTypes.Add(new EmploymentType { Id = 1, Code = "full_time", Label = "Full-Time" });

        var tenantA = new Tenant
        {
            Id = Guid.NewGuid(),
            Name = "Processor Tenant A",
            Slug = "bulk-processor-a",
            CompanySizeRange = "51-200",
            Status = TenantStatus.Active,
        };
        var tenantB = new Tenant
        {
            Id = Guid.NewGuid(),
            Name = "Processor Tenant B",
            Slug = "bulk-processor-b",
            CompanySizeRange = "51-200",
            Status = TenantStatus.Active,
        };
        _tenantA = tenantA.Id;
        _tenantB = tenantB.Id;
        db.Tenants.AddRange(tenantA, tenantB);

        var legalA = new LegalEntity
        {
            Id = Guid.NewGuid(),
            TenantId = _tenantA,
            Name = "Acme A",
            CountryCode = "US",
            CurrencyCode = "USD",
        };
        var legalB = new LegalEntity
        {
            Id = Guid.NewGuid(),
            TenantId = _tenantB,
            Name = "Acme B",
            CountryCode = "US",
            CurrencyCode = "USD",
        };
        _legalEntityA = legalA.Id;
        _legalEntityB = legalB.Id;
        db.LegalEntities.AddRange(legalA, legalB);

        var workModeA = new WorkModeEntity
        {
            Id = Guid.NewGuid(), TenantId = _tenantA, LegalEntityId = _legalEntityA,
            Name = "Onsite", WebEnabled = true, IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow,
        };
        var workModeB = new WorkModeEntity
        {
            Id = Guid.NewGuid(), TenantId = _tenantB, LegalEntityId = _legalEntityB,
            Name = "Onsite", WebEnabled = true, IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow,
        };
        _workModeIdA = workModeA.Id;
        _workModeIdB = workModeB.Id;
        db.TimeAttendanceWorkModes.AddRange(workModeA, workModeB);

        // Real users: bulk_onboarding_batches.created_by_user_id has a key to users (task 39b).
        _userA = TestUsers.New(db, _tenantA);
        _userB = TestUsers.New(db, _tenantB);
        await db.SaveChangesAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task ProcessOnce_BatchWithValidRows_CreatesOnboardingDraftsAndMarksBatchDone()
    {
        var batch = await SeedValidatedBatchWithTwoValidRowsAsync(_tenantA, _legalEntityA, _userA);

        var processor = CreateProcessor();
        await processor.ProcessOnceAsync(CancellationToken.None);

        await using var db = CreateContext(new TenantContextAccessor());
        var reloaded = await db.Set<BulkOnboardingBatch>().AsNoTracking().SingleAsync(b => b.Id == batch.Id);
        Assert.Equal(BulkOnboardingBatchStatus.DraftsCreated, reloaded.Status);
        var rows = await db.Set<BulkOnboardingBatchRow>().AsNoTracking().Where(r => r.BatchId == batch.Id).ToListAsync();
        Assert.All(rows, r => Assert.Equal(BulkOnboardingBatchRowStatus.DraftCreated, r.Status));
        Assert.All(rows, r => Assert.NotNull(r.OnboardingDraftId));
    }

    [Fact]
    public async Task ProcessOnce_TenantAIsolatedFromTenantBBatch_NeverTouchesWrongTenantRows()
    {
        await SeedValidatedBatchWithTwoValidRowsAsync(_tenantA, _legalEntityA, _userA, createdAt: DateTimeOffset.UtcNow.AddMinutes(-2));
        await SeedValidatedBatchWithTwoValidRowsAsync(_tenantB, _legalEntityB, _userB, createdAt: DateTimeOffset.UtcNow.AddMinutes(-1));

        var processor = CreateProcessor();
        await processor.ProcessOnceAsync(CancellationToken.None);
        await processor.ProcessOnceAsync(CancellationToken.None);

        await using var db = CreateContext(new TenantContextAccessor());
        var tenantADrafts = await db.Set<OnboardingDraftEntity>().IgnoreQueryFilters()
            .Where(d => d.TenantId == _tenantA).CountAsync();
        var tenantBDrafts = await db.Set<OnboardingDraftEntity>().IgnoreQueryFilters()
            .Where(d => d.TenantId == _tenantB).CountAsync();
        Assert.Equal(2, tenantADrafts);
        Assert.Equal(2, tenantBDrafts);
    }

    [Fact]
    public async Task ProcessOnce_FinalizePendingBatch_FinalizesEachSelectedDraftAndCompletesBatch()
    {
        var (batch, draftIds) = await SeedFinalizePendingBatchAsync();

        var processor = CreateProcessor();
        await processor.ProcessOnceAsync(CancellationToken.None);

        await using var db = CreateContext(new TenantContextAccessor());
        var reloaded = await db.Set<BulkOnboardingBatch>().AsNoTracking().SingleAsync(b => b.Id == batch.Id);
        Assert.Equal(BulkOnboardingBatchStatus.FinalizeCompleted, reloaded.Status);
        Assert.NotNull(reloaded.CompletedAt);
        var rows = await db.Set<BulkOnboardingBatchRow>().AsNoTracking()
            .Where(r => r.BatchId == batch.Id && draftIds.Contains(r.OnboardingDraftId!.Value)).ToListAsync();
        var allowed = new[]
        {
            BulkOnboardingBatchRowStatus.Finalized,
            BulkOnboardingBatchRowStatus.WaitingForSeat,
            BulkOnboardingBatchRowStatus.WaitingForPositionApproval,
            BulkOnboardingBatchRowStatus.FinalizeFailed,
        };
        Assert.All(rows, r => Assert.Contains(r.Status, allowed));
    }

    [Fact]
    public async Task ProcessOnce_FinalizeWithNoSeatsAvailable_MarksRowWaitingForSeat()
    {
        var blockedSeats = new BlockedSeatService();
        var (batch, draftIds) = await SeedFinalizePendingBatchAsync(
            includeEmployeeNumbers: true, seats: blockedSeats);

        var processor = CreateProcessor(blockedSeats);
        await processor.ProcessOnceAsync(CancellationToken.None);

        await using var db = CreateContext(new TenantContextAccessor());
        var rows = await db.Set<BulkOnboardingBatchRow>().AsNoTracking()
            .Where(r => r.BatchId == batch.Id && draftIds.Contains(r.OnboardingDraftId!.Value)).ToListAsync();
        Assert.All(rows, r => Assert.Equal(BulkOnboardingBatchRowStatus.WaitingForSeat, r.Status));
    }

    [Fact]
    public async Task ProcessOnce_RerunAfterPassStoppedBeforeRowsWereSaved_LinksExistingDraftsInsteadOfDuplicating()
    {
        var batch = await SeedValidatedBatchWithTwoValidRowsAsync(_tenantA, _legalEntityA, _userA);
        await CreateProcessor().ProcessOnceAsync(CancellationToken.None);

        // Simulate a pass that saved both drafts but stopped before writing the rows and the batch status.
        Dictionary<Guid, Guid> draftByRow;
        await using (var db = CreateContext(new TenantContextAccessor()))
        {
            var rows = await db.Set<BulkOnboardingBatchRow>().Where(r => r.BatchId == batch.Id).ToListAsync();
            draftByRow = rows.ToDictionary(r => r.Id, r => r.OnboardingDraftId!.Value);
            foreach (var row in rows)
            {
                row.Status = BulkOnboardingBatchRowStatus.Valid;
                row.OnboardingDraftId = null;
            }
            var tracked = await db.Set<BulkOnboardingBatch>().SingleAsync(b => b.Id == batch.Id);
            tracked.Status = BulkOnboardingBatchStatus.DraftCreationPending;
            await db.SaveChangesAsync();
        }

        await CreateProcessor().ProcessOnceAsync(CancellationToken.None);

        await using var check = CreateContext(new TenantContextAccessor());
        var reloaded = await check.Set<BulkOnboardingBatch>().AsNoTracking().SingleAsync(b => b.Id == batch.Id);
        Assert.Equal(BulkOnboardingBatchStatus.DraftsCreated, reloaded.Status);
        var after = await check.Set<BulkOnboardingBatchRow>().AsNoTracking().Where(r => r.BatchId == batch.Id).ToListAsync();
        Assert.All(after, r => Assert.Equal(BulkOnboardingBatchRowStatus.DraftCreated, r.Status));
        Assert.All(after, r => Assert.Equal(draftByRow[r.Id], r.OnboardingDraftId));
        var draftCount = await check.Set<OnboardingDraftEntity>().AsNoTracking()
            .CountAsync(d => d.TenantId == _tenantA && d.StartedById == _userA && d.CreatedAt >= batch.CreatedAt);
        Assert.Equal(2, draftCount);
    }

    [Fact]
    public async Task ProcessOnce_ChangeTrackerClearedMidPass_StillSavesEveryRowAndCompletesBatch()
    {
        var batch = await SeedValidatedBatchWithTwoValidRowsAsync(_tenantA, _legalEntityA, _userA);

        // The write service clears the shared change tracker when a seat-increase request fails; that used to drop
        // the processor's tracked row edits, leave the batch pending and create every draft again on the next pass.
        var processor = CreateProcessor(wrapWriteService: (sp, inner) =>
            new TrackerClearingWriteService(inner, sp.GetRequiredService<IUnitOfWork>()));
        await processor.ProcessOnceAsync(CancellationToken.None);
        await processor.ProcessOnceAsync(CancellationToken.None);

        await using var db = CreateContext(new TenantContextAccessor());
        var reloaded = await db.Set<BulkOnboardingBatch>().AsNoTracking().SingleAsync(b => b.Id == batch.Id);
        Assert.Equal(BulkOnboardingBatchStatus.DraftsCreated, reloaded.Status);
        var rows = await db.Set<BulkOnboardingBatchRow>().AsNoTracking().Where(r => r.BatchId == batch.Id).ToListAsync();
        Assert.All(rows, r => Assert.Equal(BulkOnboardingBatchRowStatus.DraftCreated, r.Status));
        Assert.All(rows, r => Assert.NotNull(r.OnboardingDraftId));
        var draftCount = await db.Set<OnboardingDraftEntity>().AsNoTracking()
            .CountAsync(d => d.TenantId == _tenantA && d.StartedById == _userA && d.CreatedAt >= batch.CreatedAt);
        Assert.Equal(2, draftCount);
    }

    [Fact]
    public async Task ProcessOnce_FinalizeRerun_LeavesRowsAnEarlierPassFinalizedAlone()
    {
        var (batch, _) = await SeedFinalizePendingBatchAsync();

        // An earlier pass finalized row 1 and stopped before the batch was marked complete.
        Guid finalizedRowId;
        await using (var db = CreateContext(new TenantContextAccessor()))
        {
            var row = await db.Set<BulkOnboardingBatchRow>().SingleAsync(r => r.BatchId == batch.Id && r.RowNumber == 1);
            row.Status = BulkOnboardingBatchRowStatus.Finalized;
            finalizedRowId = row.Id;
            await db.SaveChangesAsync();
        }

        await CreateProcessor().ProcessOnceAsync(CancellationToken.None);

        await using var check = CreateContext(new TenantContextAccessor());
        var reloaded = await check.Set<BulkOnboardingBatch>().AsNoTracking().SingleAsync(b => b.Id == batch.Id);
        Assert.Equal(BulkOnboardingBatchStatus.FinalizeCompleted, reloaded.Status);
        var finalized = await check.Set<BulkOnboardingBatchRow>().AsNoTracking().SingleAsync(r => r.Id == finalizedRowId);
        Assert.Equal(BulkOnboardingBatchRowStatus.Finalized, finalized.Status);
        Assert.Null(finalized.ErrorMessage);
        var other = await check.Set<BulkOnboardingBatchRow>().AsNoTracking()
            .SingleAsync(r => r.BatchId == batch.Id && r.RowNumber == 2);
        Assert.NotEqual(BulkOnboardingBatchRowStatus.DraftCreated, other.Status);
    }

    [Fact]
    public async Task ProcessOnce_ReportingManagerIsAnotherRowOfTheFile_FinalizesManagerFirstAndLinksThem()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var managerEmail = $"lead-{suffix}@acme.com";
        var memberEmail = $"dev-{suffix}@acme.com";
        var batch = await SeedBatchAsync(
            [
                // The member comes first in the file; the manager is a later row.
                ("Dev", "One", memberEmail, $"EMP-{suffix}-1", managerEmail.ToUpperInvariant()),
                ("Lead", "Two", managerEmail, $"EMP-{suffix}-2", ""),
            ]);
        await CreateProcessor().ProcessOnceAsync(CancellationToken.None);
        await MarkFinalizePendingAsync(batch.Id);

        var finalized = new List<(string Email, Guid? ReportsTo)>();
        await CreateProcessor(wrapWriteService: (sp, inner) =>
                new EmployeeCreatingWriteService(inner, sp.GetRequiredService<ApplicationDbContext>(), finalized))
            .ProcessOnceAsync(CancellationToken.None);

        Assert.Equal([managerEmail, memberEmail], finalized.Select(f => f.Email));
        Assert.Null(finalized[0].ReportsTo);
        await using var db = CreateContext(new TenantContextAccessor());
        var managerId = await db.Employees.IgnoreQueryFilters().Where(e => e.Email == managerEmail).Select(e => e.Id).SingleAsync();
        Assert.Equal(managerId, finalized[1].ReportsTo);
        var rows = await db.Set<BulkOnboardingBatchRow>().AsNoTracking().Where(r => r.BatchId == batch.Id).ToListAsync();
        Assert.All(rows, r => Assert.Equal(BulkOnboardingBatchRowStatus.Finalized, r.Status));
        Assert.All(rows, r => Assert.Null(r.ErrorMessage));
    }

    [Fact]
    public async Task ProcessOnce_ReportingManagerRowNotOnboarded_FinalizesWithoutManagerAndSaysSo()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var managerEmail = $"lead-{suffix}@acme.com";
        var batch = await SeedBatchAsync(
            [
                ("Dev", "One", $"dev-{suffix}@acme.com", $"EMP-{suffix}-1", managerEmail),
                ("Lead", "Two", managerEmail, $"EMP-{suffix}-2", ""),
            ]);
        await CreateProcessor().ProcessOnceAsync(CancellationToken.None);
        // Only the member is selected for finalize, so the manager never gets an employee record.
        await MarkFinalizePendingAsync(batch.Id, onlyRowNumber: 1);

        var finalized = new List<(string Email, Guid? ReportsTo)>();
        await CreateProcessor(wrapWriteService: (sp, inner) =>
                new EmployeeCreatingWriteService(inner, sp.GetRequiredService<ApplicationDbContext>(), finalized))
            .ProcessOnceAsync(CancellationToken.None);

        var only = Assert.Single(finalized);
        Assert.Null(only.ReportsTo);
        await using var db = CreateContext(new TenantContextAccessor());
        var row = await db.Set<BulkOnboardingBatchRow>().AsNoTracking().SingleAsync(r => r.BatchId == batch.Id && r.RowNumber == 1);
        Assert.Equal(BulkOnboardingBatchRowStatus.Finalized, row.Status);
        Assert.Contains(managerEmail, row.ErrorMessage);
    }

    [Fact]
    public async Task FindIdByEmailInLegalEntity_MatchesCurrentEmployeesOnly()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var currentId = Guid.NewGuid();
        var formerId = Guid.NewGuid();
        await using (var seed = CreateContext(new TenantContextAccessor()))
        {
            seed.Employees.AddRange(
                new ONEVO.Domain.Features.CoreHr.Entities.Employee
                {
                    Id = currentId, TenantId = _tenantA, LegalEntityId = _legalEntityA, UserId = Guid.NewGuid(),
                    EmployeeNumber = $"CUR-{suffix}", FirstName = "Cur", LastName = "Rent",
                    Email = $"current-{suffix}@acme.com", HireDate = DateOnly.FromDateTime(DateTime.UtcNow),
                },
                new ONEVO.Domain.Features.CoreHr.Entities.Employee
                {
                    Id = formerId, TenantId = _tenantA, LegalEntityId = _legalEntityA, UserId = Guid.NewGuid(),
                    EmployeeNumber = $"FOR-{suffix}", FirstName = "For", LastName = "Mer",
                    Email = $"former-{suffix}@acme.com", HireDate = DateOnly.FromDateTime(DateTime.UtcNow),
                    EmploymentStatusId = EmploymentStatusIds.Terminated,
                    TerminationDate = DateOnly.FromDateTime(DateTime.UtcNow),
                });
            TestUsers.AddForNewEmployees(seed);
            await seed.SaveChangesAsync();
        }

        await using var db = CreateContext(new TenantContextAccessor());
        var repository = new EfEmployeeRepository(db);
        Assert.Equal(currentId, await repository.FindIdByEmailInLegalEntityAsync(
            _tenantA, _legalEntityA, $" CURRENT-{suffix}@acme.com ", CancellationToken.None));
        Assert.Null(await repository.FindIdByEmailInLegalEntityAsync(
            _tenantA, _legalEntityA, $"former-{suffix}@acme.com", CancellationToken.None));
        Assert.Null(await repository.FindIdByEmailInLegalEntityAsync(
            _tenantA, _legalEntityB, $"current-{suffix}@acme.com", CancellationToken.None));
    }

    private async Task<BulkOnboardingBatch> SeedBatchAsync(
        IReadOnlyList<(string First, string Last, string Email, string EmpNo, string Manager)> people)
    {
        await using var db = CreateContext(new TenantContextAccessor());
        var mapping = new Dictionary<string, string?>
        {
            ["firstName"] = "First Name", ["lastName"] = "Last Name", ["workEmail"] = "Email",
            ["startDate"] = "Start", ["employmentType"] = "Type", ["employeeNumber"] = "EmpNo",
            ["reportingManager"] = "Manager",
        };
        var batch = new BulkOnboardingBatch
        {
            Id = Guid.NewGuid(), TenantId = _tenantA, LegalEntityId = _legalEntityA,
            DefaultWorkModeId = _workModeIdA, DefaultEmploymentType = "full_time",
            ColumnMappingJson = JsonSerializer.Serialize(mapping), OriginalFileName = "employees.csv",
            Status = BulkOnboardingBatchStatus.DraftCreationPending,
            TotalRows = people.Count, ValidRows = people.Count, InvalidRows = 0,
            CreatedByUserId = _userA, CreatedAt = DateTimeOffset.UtcNow,
        };
        db.Set<BulkOnboardingBatch>().Add(batch);
        db.Set<BulkOnboardingBatchRow>().AddRange(people.Select((p, i) => new BulkOnboardingBatchRow
        {
            Id = Guid.NewGuid(), TenantId = _tenantA, BatchId = batch.Id, RowNumber = i + 1,
            Status = BulkOnboardingBatchRowStatus.Valid,
            RawDataJson = JsonSerializer.Serialize(new Dictionary<string, string>
            {
                ["First Name"] = p.First, ["Last Name"] = p.Last, ["Email"] = p.Email, ["Start"] = "2026-09-01",
                ["Type"] = "full_time", ["EmpNo"] = p.EmpNo, ["Manager"] = p.Manager,
            }),
        }));
        await db.SaveChangesAsync();
        return batch;
    }

    private async Task MarkFinalizePendingAsync(Guid batchId, int? onlyRowNumber = null)
    {
        await using var db = CreateContext(new TenantContextAccessor());
        var tracked = await db.Set<BulkOnboardingBatch>().SingleAsync(b => b.Id == batchId);
        var rows = await db.Set<BulkOnboardingBatchRow>().Where(r => r.BatchId == batchId).ToListAsync();
        Assert.All(rows, r => Assert.NotNull(r.OnboardingDraftId));
        tracked.Status = BulkOnboardingBatchStatus.FinalizePending;
        tracked.SelectedDraftIdsJson = JsonSerializer.Serialize(rows
            .Where(r => onlyRowNumber is null || r.RowNumber == onlyRowNumber)
            .Select(r => r.OnboardingDraftId!.Value));
        await db.SaveChangesAsync();
    }

    private async Task<(BulkOnboardingBatch Batch, List<Guid> DraftIds)> SeedFinalizePendingBatchAsync(
        bool includeEmployeeNumbers = false, ISeatEntitlementService? seats = null)
    {
        var batch = await SeedValidatedBatchWithTwoValidRowsAsync(
            _tenantA, _legalEntityA, _userA, includeEmployeeNumbers: includeEmployeeNumbers);
        var processor = CreateProcessor(seats);
        await processor.ProcessOnceAsync(CancellationToken.None);

        await using var db = CreateContext(new TenantContextAccessor());
        var tracked = await db.Set<BulkOnboardingBatch>().SingleAsync(b => b.Id == batch.Id);
        var rows = await db.Set<BulkOnboardingBatchRow>().Where(r => r.BatchId == batch.Id).ToListAsync();
        var draftIds = rows.Select(r => r.OnboardingDraftId!.Value).ToList();
        tracked.Status = BulkOnboardingBatchStatus.FinalizePending;
        tracked.SelectedDraftIdsJson = JsonSerializer.Serialize(draftIds);
        await db.SaveChangesAsync();
        return (tracked, draftIds);
    }

    private async Task<BulkOnboardingBatch> SeedValidatedBatchWithTwoValidRowsAsync(
        Guid tenantId, Guid legalEntityId, Guid createdByUserId, DateTimeOffset? createdAt = null,
        bool includeEmployeeNumbers = false)
    {
        await using var db = CreateContext(new TenantContextAccessor());
        var mapping = new Dictionary<string, string?>
        {
            ["firstName"] = "First Name",
            ["lastName"] = "Last Name",
            ["workEmail"] = "Email",
            ["startDate"] = "Start",
            ["employmentType"] = "Type",
        };
        if (includeEmployeeNumbers)
            mapping["employeeNumber"] = "EmpNo";
        var batch = new BulkOnboardingBatch
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            LegalEntityId = legalEntityId,
            DefaultWorkModeId = legalEntityId == _legalEntityA ? _workModeIdA : _workModeIdB,
            DefaultEmploymentType = "full_time",
            ColumnMappingJson = JsonSerializer.Serialize(mapping),
            OriginalFileName = "employees.csv",
            Status = BulkOnboardingBatchStatus.DraftCreationPending,
            TotalRows = 2,
            ValidRows = 2,
            InvalidRows = 0,
            CreatedByUserId = createdByUserId,
            CreatedAt = createdAt ?? DateTimeOffset.UtcNow,
        };
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var rows = new[]
        {
            NewValidRow(batch, tenantId, 1, "Jane", "Doe", $"jane-{suffix}@acme.com", includeEmployeeNumbers ? $"EMP-{suffix}-1" : null),
            NewValidRow(batch, tenantId, 2, "John", "Smith", $"john-{suffix}@acme.com", includeEmployeeNumbers ? $"EMP-{suffix}-2" : null),
        };
        db.Set<BulkOnboardingBatch>().Add(batch);
        db.Set<BulkOnboardingBatchRow>().AddRange(rows);
        await db.SaveChangesAsync();
        return batch;
    }

    private static BulkOnboardingBatchRow NewValidRow(
        BulkOnboardingBatch batch, Guid tenantId, int rowNumber, string first, string last, string email,
        string? employeeNumber = null)
    {
        var raw = new Dictionary<string, string>
        {
            ["First Name"] = first,
            ["Last Name"] = last,
            ["Email"] = email,
            ["Start"] = "2026-09-01",
            ["Type"] = "full_time",
        };
        if (employeeNumber is not null)
            raw["EmpNo"] = employeeNumber;
        return new BulkOnboardingBatchRow
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            BatchId = batch.Id,
            RowNumber = rowNumber,
            RawDataJson = JsonSerializer.Serialize(raw),
            Status = BulkOnboardingBatchRowStatus.Valid,
        };
    }

    private BulkOnboardingBatchProcessor CreateProcessor(
        ISeatEntitlementService? seats = null,
        Func<IServiceProvider, IOnboardingDraftWriteService, IOnboardingDraftWriteService>? wrapWriteService = null)
    {
        var services = new ServiceCollection();
        services.AddScoped(_ => new TenantContextAccessor());
        services.AddScoped<IWritableTenantContext>(sp => sp.GetRequiredService<TenantContextAccessor>());
        services.AddScoped(sp => CreateContext(sp.GetRequiredService<TenantContextAccessor>()));
        services.AddScoped<IBulkOnboardingBatchRepository, EfBulkOnboardingBatchRepository>();
        services.AddScoped<ITenantRepository, EfTenantRepository>();
        services.AddScoped(sp => new TenantRlsInterceptor(sp.GetRequiredService<TenantContextAccessor>()));
        services.AddScoped<ITenantContextSwitcher, TenantContextSwitcher>();
        services.AddScoped<IOnboardingDraftRepository, EfOnboardingDraftRepository>();
        services.AddScoped<IEmployeeRepository, EfEmployeeRepository>();
        services.AddScoped<IPositionRepository, EfPositionRepository>();
        services.AddScoped<ILegalEntityRepository, EfLegalEntityRepository>();
        services.AddScoped<IDepartmentRepository, EfDepartmentRepository>();
        services.AddScoped<IWorkModeRepository, EfWorkModeRepository>();
        services.AddScoped<IEmploymentTypeRepository, EfEmploymentTypeRepository>();
        if (seats is null)
            services.AddScoped<ISeatEntitlementService, SeatEntitlementService>();
        else
            services.AddSingleton(seats);
        services.AddScoped<ICurrentUser>(_ => new StubCurrentUser());
        services.AddScoped<IDateTimeProvider>(_ => _clock);
        services.AddScoped<IUnitOfWork>(sp => new UnitOfWork(sp.GetRequiredService<ApplicationDbContext>()));
        services.AddScoped<IOnboardingDraftWriteService>(sp => (wrapWriteService ?? ((_, inner) => inner))(sp, new OnboardingDraftWriteService(
            sp.GetRequiredService<IOnboardingDraftRepository>(),
            sp.GetRequiredService<IEmployeeRepository>(),
            null!, null!,
            sp.GetRequiredService<IPositionRepository>(), null!,
            sp.GetRequiredService<ILegalEntityRepository>(),
            sp.GetRequiredService<IDepartmentRepository>(),
            sp.GetRequiredService<IEmploymentTypeRepository>(),
            sp.GetRequiredService<IWorkModeRepository>(),
            sp.GetRequiredService<ISeatEntitlementService>(),
            null!, null!, null!, null!, null!, null!, null!, null!,
            sp.GetRequiredService<ICurrentUser>(),
            sp.GetRequiredService<IDateTimeProvider>(),
            sp.GetRequiredService<IUnitOfWork>())));

        var provider = services.BuildServiceProvider();
        return new BulkOnboardingBatchProcessor(provider, NullLogger<BulkOnboardingBatchProcessor>.Instance);
    }

    private ApplicationDbContext CreateContext(TenantContextAccessor tenantContext)
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseTestSqlServer(_connectionString)
            .UseSnakeCaseNamingConvention()
            .AddTestRls(new TenantRlsInterceptor(tenantContext))
            .Options;

        return new ApplicationDbContext(
            options,
            new AuditableEntityInterceptor(new AnonymousCurrentUser(), _clock),
            new SoftDeleteInterceptor(_clock),
            new DomainEventDispatchInterceptor(new NoOpPublisher()),
            tenantContext);
    }

    private sealed class StubCurrentUser : ICurrentUser
    {
        public Guid UserId => Guid.Empty;
        public Guid TenantId => Guid.Empty;
        public string Email => "worker@bulk-onboarding.onevo.dev";
        public IReadOnlyList<string> Permissions => [];
        public bool HasPermission(string permission) => false;
        public bool IsAuthenticated => false;
    }

    private sealed class BlockedSeatService : ISeatEntitlementService
    {
        public Task<SeatDecision> EvaluateAsync(Guid tenantId, CancellationToken ct = default) =>
            Task.FromResult(new SeatDecision(SeatDecisionStatus.Blocked, 0, 0, 0, 0, false, true, "no seats"));

        public Task<IReadOnlyDictionary<Guid, SeatUsage>> GetUsageAsync(
            IReadOnlyCollection<Guid> tenantIds, CancellationToken ct = default) =>
            throw new NotSupportedException();
    }

    /// <summary>Clears the shared change tracker after every save, as OnboardingDraftWriteService does when a
    /// seat-increase request fails.</summary>
    private sealed class TrackerClearingWriteService(IOnboardingDraftWriteService inner, IUnitOfWork unitOfWork)
        : IOnboardingDraftWriteService
    {
        public async Task<Result<OnboardingDraftResponse>> SaveAsync(
            Guid tenantId, Guid actingUserId, SaveOnboardingDraftCommand request, CancellationToken ct)
        {
            var result = await inner.SaveAsync(tenantId, actingUserId, request, ct);
            unitOfWork.ClearTracking();
            return result;
        }

        public Task<Result<FinalizeOnboardingDraftResponse>> FinalizeAsync(
            Guid tenantId, Guid actingUserId, Guid draftId, CancellationToken ct) =>
            inner.FinalizeAsync(tenantId, actingUserId, draftId, ct);
    }

    /// <summary>Stands in for finalize: records the draft's reporting manager at that moment and creates the
    /// employee record a real finalize would, so a later row can be linked to it.</summary>
    private sealed class EmployeeCreatingWriteService(
        IOnboardingDraftWriteService inner, ApplicationDbContext db, List<(string Email, Guid? ReportsTo)> finalized)
        : IOnboardingDraftWriteService
    {
        public Task<Result<OnboardingDraftResponse>> SaveAsync(
            Guid tenantId, Guid actingUserId, SaveOnboardingDraftCommand request, CancellationToken ct) =>
            inner.SaveAsync(tenantId, actingUserId, request, ct);

        public async Task<Result<FinalizeOnboardingDraftResponse>> FinalizeAsync(
            Guid tenantId, Guid actingUserId, Guid draftId, CancellationToken ct)
        {
            var draft = await db.Set<OnboardingDraftEntity>().AsNoTracking().SingleAsync(d => d.Id == draftId, ct);
            finalized.Add((draft.WorkEmail, draft.ReportsToEmployeeId));
            var employeeId = Guid.NewGuid();
            db.Employees.Add(new ONEVO.Domain.Features.CoreHr.Entities.Employee
            {
                Id = employeeId, TenantId = tenantId, LegalEntityId = draft.LegalEntityId, UserId = Guid.NewGuid(),
                EmployeeNumber = draft.EmployeeNumber!, FirstName = draft.FirstName, LastName = draft.LastName,
                Email = draft.WorkEmail, HireDate = DateOnly.FromDateTime(DateTime.UtcNow),
            });
            TestUsers.AddForNewEmployees(db);
            await db.SaveChangesAsync(ct);
            return Result<FinalizeOnboardingDraftResponse>.Success(new FinalizeOnboardingDraftResponse(
                draftId, employeeId, OnboardingDraftStatus.Finalized, draft.DraftReason,
                InvitationQueued: true, PositionApprovalPending: false, ChecklistTasksCreated: false,
                MessageKey: "onboarding.finalize.invitation_sent"));
        }
    }
}

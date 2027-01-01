using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ONEVO.Application.Common.Exceptions;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.Helpers;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.Models;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.RepositoryInterfaces;
using ONEVO.Domain.Common;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Infrastructure.Persistence.SqlServer;
using Fields = ONEVO.Application.Features.CoreHr.BulkOnboarding.Helpers.BulkImportFieldCatalog;

namespace ONEVO.Infrastructure.Persistence.Repositories.CoreHr.BulkOnboarding;

public sealed class EfBulkImportRepository(ApplicationDbContext db, IEncryptionService encryption) : IBulkImportRepository
{
    public void Add<T>(T entity) where T : BaseEntity => db.Set<T>().Add(entity);
    public void Remove<T>(T entity) where T : BaseEntity => db.Set<T>().Remove(entity);

    public async Task<int> SaveChangesAsync(CancellationToken ct = default)
    {
        try
        {
            return await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new ConcurrencyConflictException(ex);
        }
        catch (DbUpdateException ex) when (SqlServerErrors.IsUniqueViolation(ex))
        {
            throw new UniqueConstraintConflictException(ex);
        }
    }

    public Task<BulkOnboardingBatch?> GetRunAsync(Guid tenantId, Guid runId, CancellationToken ct = default) =>
        db.BulkOnboardingBatches.FirstOrDefaultAsync(b => b.TenantId == tenantId && b.Id == runId, ct);

    public async Task<(IReadOnlyList<BulkImportRunListItem> Items, int Total, BulkImportTabCounts Counts)> ListRunsAsync(
        Guid tenantId, BulkImportRunFilter filter, CancellationToken ct = default)
    {
        var runs = db.BulkOnboardingBatches.AsNoTracking()
            .Where(b => b.TenantId == tenantId && b.LegalEntityId == filter.LegalEntityId);

        if (filter.CreatedById is { } creator)
            runs = runs.Where(b => b.CreatedByUserId == creator);
        if (filter.Status is { Length: > 0 } status)
            runs = runs.Where(b => b.RunStatus == status);
        if (filter.CreatedFrom is { } from)
        {
            var start = new DateTimeOffset(from.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
            runs = runs.Where(b => b.CreatedAt >= start);
        }
        if (filter.CreatedTo is { } to)
        {
            var end = new DateTimeOffset(to.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
            runs = runs.Where(b => b.CreatedAt < end);
        }
        if (filter.Search?.Trim() is { Length: > 0 } search)
        {
            var number = int.TryParse(search.ToUpperInvariant().Replace("BI-", "", StringComparison.Ordinal), out var n) ? n : -1;
            runs = runs.Where(b => b.OriginalFileName.Contains(search) || b.RunNumber == number
                || db.Users.Any(u => u.Id == b.CreatedByUserId && (u.FirstName + " " + u.LastName).Contains(search)));
        }

        var counts = await runs.GroupBy(_ => 1).Select(g => new BulkImportTabCounts(
            g.Count(b => b.ArchivedAt == null),
            g.Count(b => b.ArchivedAt == null && (b.RunStatus == BulkOnboardingRunStatus.Draft
                || b.RunStatus == BulkOnboardingRunStatus.InReview || b.RunStatus == BulkOnboardingRunStatus.Processing)),
            g.Count(b => b.ArchivedAt == null && b.RunStatus != BulkOnboardingRunStatus.Processing
                && (b.UnresolvedCount > 0 || b.RunStatus == BulkOnboardingRunStatus.Failed)),
            g.Count(b => b.ArchivedAt == null && b.RunStatus == BulkOnboardingRunStatus.Completed),
            g.Count(b => b.ArchivedAt != null))).FirstOrDefaultAsync(ct) ?? new BulkImportTabCounts(0, 0, 0, 0, 0);

        var page = filter.Tab switch
        {
            "archived" => runs.Where(b => b.ArchivedAt != null),
            "in_progress" => runs.Where(b => b.ArchivedAt == null && (b.RunStatus == BulkOnboardingRunStatus.Draft
                || b.RunStatus == BulkOnboardingRunStatus.InReview || b.RunStatus == BulkOnboardingRunStatus.Processing)),
            "needs_attention" => runs.Where(b => b.ArchivedAt == null && b.RunStatus != BulkOnboardingRunStatus.Processing
                && (b.UnresolvedCount > 0 || b.RunStatus == BulkOnboardingRunStatus.Failed)),
            "completed" => runs.Where(b => b.ArchivedAt == null && b.RunStatus == BulkOnboardingRunStatus.Completed),
            _ => runs.Where(b => b.ArchivedAt == null),
        };
        var total = await page.CountAsync(ct);
        var items = await (
                from b in page
                join creator2 in db.Users.AsNoTracking() on b.CreatedByUserId equals creator2.Id into creators
                from createdBy in creators.DefaultIfEmpty()
                join archiver in db.Users.AsNoTracking() on b.ArchivedById equals archiver.Id into archivers
                from archivedBy in archivers.DefaultIfEmpty()
                orderby b.ArchivedAt descending, b.LastActivityAt descending, b.Id
                select new BulkImportRunListItem(
                    b.Id, b.RunNumber, b.OriginalFileName,
                    createdBy == null ? "" : createdBy.FirstName + " " + createdBy.LastName, b.CreatedAt,
                    b.TotalRows, b.OnboardedCount, b.UnresolvedCount, b.RunStatus, b.CurrentStep, b.LastActivityAt,
                    b.ArchivedAt, archivedBy == null ? null : archivedBy.FirstName + " " + archivedBy.LastName))
            .Skip((filter.Page - 1) * filter.PageSize).Take(filter.PageSize).ToListAsync(ct);
        return (items, total, counts);
    }

    public async Task<int> NextRunNumberAsync(Guid tenantId, CancellationToken ct = default) =>
        (await db.BulkOnboardingBatches.IgnoreAutoIncludes().Where(b => b.TenantId == tenantId)
            .MaxAsync(b => (int?)b.RunNumber, ct) ?? 0) + 1;

    public Task<List<BulkOnboardingRevision>> ListRevisionsAsync(Guid tenantId, Guid runId, CancellationToken ct = default) =>
        db.BulkOnboardingRevisions.Where(r => r.TenantId == tenantId && r.BatchId == runId)
            .OrderBy(r => r.RevisionNumber).ToListAsync(ct);

    public Task<List<BulkOnboardingBatchRow>> ListRecordsAsync(Guid tenantId, Guid runId, CancellationToken ct = default) =>
        db.BulkOnboardingBatchRows.Where(r => r.TenantId == tenantId && r.BatchId == runId)
            .OrderBy(r => r.RowNumber).ToListAsync(ct);

    public Task<List<BulkOnboardingRevisionRow>> ListLatestRowsAsync(Guid tenantId, Guid runId, CancellationToken ct = default) =>
        (from row in db.BulkOnboardingRevisionRows
         join record in db.BulkOnboardingBatchRows on row.RecordId equals record.Id
         join revision in db.BulkOnboardingRevisions on row.RevisionId equals revision.Id
         where row.TenantId == tenantId && row.BatchId == runId && revision.RevisionNumber == record.LatestRevisionNumber
         orderby record.RowNumber
         select row).ToListAsync(ct);

    public Task<List<BulkOnboardingRevisionRow>> ListRevisionRowsAsync(Guid tenantId, Guid revisionId, CancellationToken ct = default) =>
        db.BulkOnboardingRevisionRows.Where(r => r.TenantId == tenantId && r.RevisionId == revisionId)
            .OrderBy(r => r.RowNumber).ToListAsync(ct);

    public Task<List<BulkOnboardingOrgProposal>> ListProposalsAsync(Guid tenantId, Guid runId, CancellationToken ct = default) =>
        db.BulkOnboardingOrgProposals.Where(p => p.TenantId == tenantId && p.BatchId == runId)
            .OrderBy(p => p.CreatedAt).ToListAsync(ct);

    public Task<List<BulkOnboardingFieldDecision>> ListLiveDecisionsAsync(Guid tenantId, Guid runId, CancellationToken ct = default) =>
        db.BulkOnboardingFieldDecisions.Where(d => d.TenantId == tenantId && d.BatchId == runId && d.SupersededAt == null).ToListAsync(ct);

    public Task<Dictionary<Guid, string>> GetEmployeeEmailsAsync(
        Guid tenantId, IReadOnlyCollection<Guid> employeeIds, CancellationToken ct = default) =>
        db.Employees.AsNoTracking().Where(e => e.TenantId == tenantId && employeeIds.Contains(e.Id))
            .ToDictionaryAsync(e => e.Id, e => e.Email, ct);

    public Task LinkDraftAsync(Guid tenantId, Guid recordId, Guid draftId, CancellationToken ct = default) =>
        db.BulkOnboardingBatchRows.Where(r => r.TenantId == tenantId && r.Id == recordId)
            .ExecuteUpdateAsync(r => r.SetProperty(x => x.OnboardingDraftId, draftId), ct);

    public async Task ForgetRecordsAsync(Guid tenantId, IReadOnlyCollection<Guid> recordIds, CancellationToken ct = default)
    {
        await db.BulkOnboardingFieldDecisions.Where(d => d.TenantId == tenantId && recordIds.Contains(d.RecordId)).ExecuteDeleteAsync(ct);
        await db.BulkOnboardingEvents.Where(e => e.TenantId == tenantId && e.RecordId != null && recordIds.Contains(e.RecordId.Value))
            .ExecuteUpdateAsync(e => e.SetProperty(x => x.RecordId, (Guid?)null), ct);
    }

    public async Task<IReadOnlyList<BulkOnboardingEvent>> ListEventsAsync(Guid tenantId, Guid runId, CancellationToken ct = default) =>
        await db.BulkOnboardingEvents.AsNoTracking().Where(e => e.TenantId == tenantId && e.BatchId == runId)
            .OrderByDescending(e => e.CreatedAt).Take(500).ToListAsync(ct);

    public async Task<IReadOnlyDictionary<Guid, string>> GetUserNamesAsync(
        Guid tenantId, IReadOnlyCollection<Guid> userIds, CancellationToken ct = default) =>
        await db.Users.AsNoTracking().Where(u => u.TenantId == tenantId && userIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => (u.FirstName + " " + u.LastName).Trim(), ct);

    public Task<BulkOnboardingPlan?> GetPlanAsync(Guid tenantId, Guid planId, CancellationToken ct = default) =>
        db.BulkOnboardingPlans.FirstOrDefaultAsync(p => p.TenantId == tenantId && p.Id == planId, ct);

    public Task<BulkOnboardingJob?> GetJobByPlanAsync(Guid tenantId, Guid planId, CancellationToken ct = default) =>
        db.BulkOnboardingJobs.FirstOrDefaultAsync(j => j.TenantId == tenantId && j.PlanId == planId, ct);

    public Task<BulkOnboardingJob?> GetLatestJobAsync(Guid tenantId, Guid runId, CancellationToken ct = default) =>
        db.BulkOnboardingJobs.Where(j => j.TenantId == tenantId && j.BatchId == runId)
            .OrderByDescending(j => j.CreatedAt).FirstOrDefaultAsync(ct);

    public Task<BulkOnboardingJob?> GetJobAsync(Guid tenantId, Guid jobId, CancellationToken ct = default) =>
        db.BulkOnboardingJobs.FirstOrDefaultAsync(j => j.TenantId == tenantId && j.Id == jobId, ct);

    public Task<List<BulkOnboardingAction>> ListActionsAsync(Guid tenantId, Guid jobId, CancellationToken ct = default) =>
        db.BulkOnboardingActions.Where(a => a.TenantId == tenantId && a.JobId == jobId).OrderBy(a => a.Sequence).ToListAsync(ct);

    public Task<List<BulkOnboardingMappingTemplate>> ListTemplatesAsync(Guid tenantId, Guid legalEntityId, CancellationToken ct = default) =>
        db.BulkOnboardingMappingTemplates.Where(t => t.TenantId == tenantId && t.LegalEntityId == legalEntityId && !t.IsDeleted)
            .OrderBy(t => t.Name).ToListAsync(ct);

    public Task<bool> LegalEntityExistsAsync(Guid tenantId, Guid legalEntityId, CancellationToken ct = default) =>
        db.LegalEntities.AnyAsync(l => l.TenantId == tenantId && l.Id == legalEntityId && l.IsActive, ct);

    public Task<Dictionary<Guid, OnboardingDraft>> GetDraftsAsync(
        Guid tenantId, IReadOnlyCollection<Guid> draftIds, CancellationToken ct = default) =>
        db.OnboardingDrafts.AsNoTracking().Where(d => d.TenantId == tenantId && draftIds.Contains(d.Id)).ToDictionaryAsync(d => d.Id, ct);

    public Task<Guid?> FindEmployeeIdByEmailAsync(Guid tenantId, Guid legalEntityId, string email, CancellationToken ct = default) =>
        db.Employees.AsNoTracking().Where(e => e.TenantId == tenantId && e.LegalEntityId == legalEntityId && e.Email == email)
            .Select(e => (Guid?)e.Id).FirstOrDefaultAsync(ct);

    // The worker calls these two in admin mode; row-level security is what allows the cross-tenant read.
    public Task<BulkOnboardingJob?> FindNextJobAsync(DateTimeOffset now, CancellationToken ct = default) =>
        db.BulkOnboardingJobs.AsNoTracking()
            .Where(j => j.Status == BulkOnboardingJobStatus.Queued || j.Status == BulkOnboardingJobStatus.Processing)
            .Where(j => !db.BulkOnboardingActions.Any(a => a.JobId == j.Id && a.Status == BulkOnboardingActionStatus.Queued
                && a.NextAttemptAt != null && a.NextAttemptAt > now))
            .OrderBy(j => j.CreatedAt).FirstOrDefaultAsync(ct);

    public async Task<IReadOnlyList<BulkImportWorkItem>> FindDecidedWaitingRunsAsync(CancellationToken ct = default) =>
        await (from record in db.BulkOnboardingBatchRows.AsNoTracking()
               join draft in db.OnboardingDrafts.AsNoTracking() on record.OnboardingDraftId equals draft.Id
               where (record.RecordStatus == BulkOnboardingRecordStatus.WaitingForSeat
                       && (draft.Status == OnboardingDraftStatus.Finalized || draft.Status == OnboardingDraftStatus.Cancelled))
                   || (record.RecordStatus == BulkOnboardingRecordStatus.WaitingForPositionApproval
                       && draft.Status != OnboardingDraftStatus.WaitingForPositionApproval)
               select new BulkImportWorkItem(record.TenantId, record.BatchId)).Distinct().Take(20).ToListAsync(ct);

    public async Task<BulkImportReferenceData> LoadReferenceDataAsync(
        Guid tenantId, Guid legalEntityId, Guid runId, IReadOnlyCollection<BulkOnboardingOrgProposal> proposals,
        IReadOnlyCollection<string> profileEmails, IReadOnlyCollection<string> profileNumbers,
        IReadOnlyCollection<Guid> profileEmployeeIds, CancellationToken ct = default)
    {
        var departments = await db.Departments.AsNoTracking()
            .Where(d => d.TenantId == tenantId && d.LegalEntityId == legalEntityId && d.IsActive)
            .OrderBy(d => d.Name).Select(d => new { d.Id, d.Name, d.Code }).ToListAsync(ct);
        var positions = await db.Positions.AsNoTracking()
            .Where(p => p.TenantId == tenantId && p.LegalEntityId == legalEntityId && p.IsActive)
            .OrderBy(p => p.Name).Select(p => new
            {
                p.Id, p.Name, p.Code, p.DepartmentId, p.ReportsToPositionId, p.MaxOccupancy,
                Occupied = db.PositionAssignments.Count(a => a.PositionId == p.Id
                    && a.AssignmentKind == PositionAssignmentKind.PrimaryEmployment
                    && (a.AssignmentStatus == PositionAssignmentStatus.Active || a.AssignmentStatus == PositionAssignmentStatus.Planned)),
                RequiresApproval = db.PositionAccessTemplates.Any(t => t.PositionId == p.Id && t.IsActive && t.RequiresApproval),
            }).ToListAsync(ct);
        var workModes = await db.Set<ONEVO.Domain.Features.TimeAttendance.Entities.WorkMode>().AsNoTracking()
            .Where(m => m.TenantId == tenantId && m.LegalEntityId == legalEntityId && m.IsActive)
            .OrderBy(m => m.DisplayOrder).Select(m => new { m.Id, m.Name }).ToListAsync(ct);
        var employmentTypes = await db.EmploymentTypes.AsNoTracking().OrderBy(t => t.Id).ToListAsync(ct);
        var checklists = await db.ChecklistTemplates.AsNoTracking()
            .Where(t => t.TenantId == tenantId && t.LegalEntityId == legalEntityId && t.IsActive && t.TemplateType == "onboarding")
            .OrderBy(t => t.Name).Select(t => new BulkImportChecklist(t.Id, t.Name, t.DepartmentId, t.PositionId)).ToListAsync(ct);

        var people = await (
            from e in db.Employees.AsNoTracking()
            where e.TenantId == tenantId
            join a in db.PositionAssignments.AsNoTracking().Where(a => a.TenantId == tenantId
                    && a.AssignmentKind == PositionAssignmentKind.PrimaryEmployment
                    && a.AssignmentStatus == PositionAssignmentStatus.Active)
                on e.Id equals a.EmployeeId into active
            from a in active.DefaultIfEmpty()
            select new
            {
                e.Id, e.UserId, e.LegalEntityId, e.FirstName, e.LastName, e.Email, e.EmployeeNumber, e.Phone, e.DateOfBirth,
                e.Gender, e.WorkModeId, e.EmploymentTypeId, e.HireDate, e.EmploymentStatusId, e.TerminationDate,
                PositionId = a == null ? (Guid?)null : a.PositionId,
                ReportsToEmployeeId = a == null ? null : a.ReportsToEmployeeId,
            }).ToListAsync(ct);
        var planned = await db.PositionAssignments.AsNoTracking()
            .Where(a => a.TenantId == tenantId && a.AssignmentKind == PositionAssignmentKind.PrimaryEmployment
                && a.AssignmentStatus == PositionAssignmentStatus.Planned)
            .Select(a => new { a.EmployeeId, a.PositionId, a.ReportsToEmployeeId }).ToListAsync(ct);

        // Without a manager of their own, people report to whoever alone holds the position above theirs.
        var parentPosition = positions.ToDictionary(p => p.Id, p => p.ReportsToPositionId);
        var soleHolder = people.Where(p => p.PositionId is not null).GroupBy(p => p.PositionId!.Value)
            .Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => g.First().Id);
        var plannedByEmployee = planned.GroupBy(a => a.EmployeeId).ToDictionary(g => g.Key, g => g.First());
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        var employees = people.GroupBy(p => p.Id).Select(g => g.First()).Select(p =>
        {
            var future = p.PositionId is null ? plannedByEmployee.GetValueOrDefault(p.Id) : null;
            var positionId = p.PositionId ?? future?.PositionId;
            var managerId = p.ReportsToEmployeeId ?? future?.ReportsToEmployeeId
                ?? (positionId is { } id && parentPosition.GetValueOrDefault(id) is { } parent && soleHolder.TryGetValue(parent, out var holder)
                    ? holder : (Guid?)null);
            return new BulkImportEmployee(
                p.Id, p.UserId, p.LegalEntityId, p.FirstName, p.LastName, p.Email, p.EmployeeNumber, p.Phone, p.DateOfBirth,
                p.Gender, positionId, managerId == p.Id ? null : managerId, p.WorkModeId, p.EmploymentTypeId, p.HireDate,
                p.PositionId is not null, p.TerminationDate is { } end && end < today);
        }).ToList();

        var ownDraftIds = db.BulkOnboardingBatchRows.Where(r => r.TenantId == tenantId && r.BatchId == runId && r.OnboardingDraftId != null)
            .Select(r => r.OnboardingDraftId!.Value);
        var draftEmails = await db.OnboardingDrafts.AsNoTracking()
            .Where(d => d.TenantId == tenantId && d.LegalEntityId == legalEntityId && d.WorkEmail != ""
                && d.Status != OnboardingDraftStatus.Cancelled && d.Status != OnboardingDraftStatus.Finalized
                && !ownDraftIds.Contains(d.Id))
            .Select(d => d.WorkEmail).ToListAsync(ct);

        var emails = profileEmails.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var numbers = profileNumbers.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var profileIds = employees
            .Where(e => emails.Contains(e.Email) || numbers.Contains(e.EmployeeNumber) || profileEmployeeIds.Contains(e.Id))
            .Select(e => e.Id).ToList();

        var (overlaidDepartments, overlaidPositions) = Overlay(
            departments.Select(d => new BulkImportDepartment(d.Id.ToString(), d.Name, d.Code, false)).ToList(),
            positions.Select(p => new BulkImportPosition(
                p.Id.ToString(), p.Name, p.Code, p.DepartmentId?.ToString(), p.ReportsToPositionId, p.MaxOccupancy, p.Occupied,
                p.RequiresApproval, false)).ToList(),
            proposals);

        return new BulkImportReferenceData
        {
            LegalEntityId = legalEntityId,
            Departments = overlaidDepartments,
            Positions = overlaidPositions,
            WorkModes = workModes.Select(m => new BulkImportChoice(m.Id.ToString(), m.Name)).ToList(),
            EmploymentTypes = employmentTypes.Select(t => new BulkImportChoice(t.Code, t.Label)).ToList(),
            EmploymentTypeCodes = employmentTypes.ToDictionary(t => t.Id, t => t.Code),
            Checklists = checklists,
            Employees = employees,
            Profiles = profileIds.Count == 0
                ? new Dictionary<Guid, IReadOnlyDictionary<string, string>>()
                : await LoadProfilesAsync(tenantId, profileIds, ct),
            OtherDraftEmails = draftEmails.Select(e => e.Trim().ToLowerInvariant()).ToHashSet(),
        };
    }

    private static (List<BulkImportDepartment>, List<BulkImportPosition>) Overlay(
        List<BulkImportDepartment> departments, List<BulkImportPosition> positions,
        IReadOnlyCollection<BulkOnboardingOrgProposal> proposals)
    {
        foreach (var p in proposals.Where(p => p.Status is BulkOnboardingProposalStatus.Staged or BulkOnboardingProposalStatus.Failed)
                     .OrderBy(p => p.ProposalType == BulkOnboardingProposalType.CreateDepartment ? 0 : 1))
        {
            switch (p.ProposalType)
            {
                case BulkOnboardingProposalType.CreateDepartment:
                    departments.Add(new BulkImportDepartment(BulkImportRef.Proposal(p.Id), p.Name, p.Code, true));
                    break;
                case BulkOnboardingProposalType.CreatePosition:
                    var department = p.DepartmentId?.ToString()
                        ?? proposals.Where(d => d.Id == p.DepartmentProposalId)
                            .Select(d => d.PublishedId?.ToString() ?? BulkImportRef.Proposal(d.Id)).FirstOrDefault();
                    positions.Add(new BulkImportPosition(
                        BulkImportRef.Proposal(p.Id), p.Name, p.Code, department, p.ReportsToPositionId, p.Capacity ?? 1, 0, false, true));
                    break;
                case BulkOnboardingProposalType.IncreaseCapacity:
                    var index = positions.FindIndex(x => x.Ref == p.PositionId?.ToString());
                    if (index >= 0 && p.Capacity > positions[index].Capacity)
                        positions[index] = positions[index] with { Capacity = p.Capacity.Value };
                    break;
            }
        }
        return (departments, positions);
    }

    private async Task<Dictionary<Guid, IReadOnlyDictionary<string, string>>> LoadProfilesAsync(
        Guid tenantId, List<Guid> employeeIds, CancellationToken ct)
    {
        var addresses = await db.EmployeeAddresses.AsNoTracking()
            .Where(a => a.TenantId == tenantId && employeeIds.Contains(a.EmployeeId)).ToListAsync(ct);
        var banks = await db.EmployeeBankDetails.AsNoTracking()
            .Where(b => b.TenantId == tenantId && employeeIds.Contains(b.EmployeeId) && b.IsPrimary).ToListAsync(ct);
        var contacts = await db.EmployeeEmergencyContacts.AsNoTracking()
            .Where(c => c.TenantId == tenantId && employeeIds.Contains(c.EmployeeId) && c.IsPrimary).ToListAsync(ct);

        return employeeIds.ToDictionary(id => id, IReadOnlyDictionary<string, string> (id) =>
        {
            var values = new Dictionary<string, string>();
            void Set(string key, string? value)
            {
                if (!string.IsNullOrWhiteSpace(value))
                    values[key] = value;
            }

            if (BulkImportAddress.Pick(addresses.Where(a => a.EmployeeId == id)) is { } address)
                foreach (var (key, value) in BulkImportAddress.Read(address.AddressJson))
                    Set(key, value);
            if (contacts.FirstOrDefault(c => c.EmployeeId == id) is { } contact)
            {
                Set(Fields.EmergencyName, contact.Name);
                Set(Fields.EmergencyRelationship, contact.Relationship);
                Set(Fields.EmergencyPhone, contact.Phone);
                Set(Fields.EmergencyEmail, contact.Email);
            }
            if (banks.FirstOrDefault(b => b.EmployeeId == id) is { } bank)
            {
                Set(Fields.BankName, bank.BankName);
                Set(Fields.BankBranch, bank.BranchName);
                Set(Fields.BankAccountHolder, bank.AccountHolderName);
                Set(Fields.BankAccountNumber, encryption.Decrypt(bank.AccountNumberEncrypted));
                Set(Fields.BankAccountType, bank.AccountType);
                Set(Fields.BankRoutingNumber, bank.RoutingNumber);
            }
            return values;
        });
    }
}

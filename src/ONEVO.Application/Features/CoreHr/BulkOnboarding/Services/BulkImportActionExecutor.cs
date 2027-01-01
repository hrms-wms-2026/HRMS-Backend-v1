using FluentValidation;
using MediatR;
using ONEVO.Application.Common.Authorization;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.Helpers;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.Models;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.RepositoryInterfaces;
using ONEVO.Application.Features.CoreHr.Employee.Commands.AddEmergencyContact;
using ONEVO.Application.Features.CoreHr.Employee.Commands.ChangeEmployeePosition;
using ONEVO.Application.Features.CoreHr.Employee.Commands.UpdateBankDetails;
using ONEVO.Application.Features.CoreHr.Employee.Commands.UpdateEmergencyContact;
using ONEVO.Application.Features.CoreHr.Employee.Commands.UpdateEmployeeJobDetails;
using ONEVO.Application.Features.CoreHr.Employee.Commands.UpdatePersonalInformation;
using ONEVO.Application.Features.CoreHr.Employee.RepositoryInterfaces;
using ONEVO.Application.Features.CoreHr.OnboardingDraft.Services;
using ONEVO.Application.Features.CoreHr.OnboardingDrafts.Commands.SaveOnboardingDraft;
using ONEVO.Application.Features.CoreHr.OnboardingDrafts.RepositoryInterfaces;
using ONEVO.Application.Features.OrgStructure.Commands.CreateDepartment;
using ONEVO.Application.Features.OrgStructure.Commands.CreatePosition;
using ONEVO.Application.Features.OrgStructure.Commands.UpdatePosition;
using ONEVO.Application.Features.OrgStructure.RepositoryInterfaces;
using ONEVO.Domain.Features.CoreHr.Entities;
using Fields = ONEVO.Application.Features.CoreHr.BulkOnboarding.Helpers.BulkImportFieldCatalog;
using Codes = ONEVO.Application.Features.CoreHr.BulkOnboarding.Models.BulkImportIssueCodes;

namespace ONEVO.Application.Features.CoreHr.BulkOnboarding.Services;

/// <param name="Status">A <see cref="BulkOnboardingActionStatus"/>.</param>
/// <param name="Changed">At least one value of an existing employee was written, also when a later one failed.</param>
/// <param name="PositionRequested">A position change was sent for approval instead of being made.</param>
public sealed record BulkImportOutcome(
    string Status, string? Code = null, string? Message = null, Guid? EmployeeId = null, Guid? PublishedId = null,
    bool Changed = false, bool PositionRequested = false)
{
    public static BulkImportOutcome Failed(string message, string code = Codes.RowProcessFailed) =>
        new(BulkOnboardingActionStatus.Failed, code, message);
}

/// <summary>Does one step of a confirmed import through the same commands the screens use, as the person who confirmed.
/// Every step first looks for work an interrupted attempt already finished, so repeating it never does it twice.
/// It writes no outcome itself: see <see cref="BulkImportJobRecorder"/>.</summary>
public sealed class BulkImportActionExecutor(
    ISender sender, IOnboardingDraftWriteService draftService, IOnboardingDraftRepository drafts, IEmployeeRepository employees,
    IEmployeeProfileRepository profiles, IPositionRepository positions, IBulkImportRepository repository, BulkImportCodec codec,
    ICurrentUser currentUser, IDateTimeProvider clock)
{
    public const string NoPermissionMessage = "The person who confirmed this import no longer has permission to do this.";

    public async Task<BulkImportOutcome> ExecuteAsync(
        BulkOnboardingJob job, BulkOnboardingAction action, BulkImportState state, CancellationToken ct)
    {
        try
        {
            return action.ActionType switch
            {
                BulkOnboardingActionType.PublishOrgChange => await PublishAsync(action, state, ct),
                BulkOnboardingActionType.CreateEmployee => await CreateAsync(job, action, state, ct),
                _ => await UpdateAsync(action, state, ct),
            };
        }
        catch (ValidationException ex)
        {
            return BulkImportOutcome.Failed(string.Join(" ", ex.Errors.Select(e => e.ErrorMessage).Distinct()));
        }
    }

    // ---- Organization ----------------------------------------------------------------------------------------

    private async Task<BulkImportOutcome> PublishAsync(BulkOnboardingAction action, BulkImportState state, CancellationToken ct)
    {
        if (!currentUser.HasPermission(PermissionCatalog.Org.Manage))
            return BulkImportOutcome.Failed(NoPermissionMessage);
        if (state.Proposals.FirstOrDefault(p => p.Id == action.ProposalId) is not { } proposal)
            return BulkImportOutcome.Failed("This proposed change no longer exists.");
        if (proposal.PublishedId is { } done)
            return Published(done);

        var legalEntityId = state.Run.LegalEntityId;
        var live = state.Reference;
        bool Same(string? a, string b) => string.Equals(a?.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

        switch (proposal.ProposalType)
        {
            case BulkOnboardingProposalType.CreateDepartment:
                if (live.Departments.FirstOrDefault(d => !d.Staged && Same(d.Name, proposal.Name)) is { } department)
                    return Published(Guid.Parse(department.Ref));
                var created = await sender.Send(
                    new CreateDepartmentCommand(legalEntityId, proposal.Name, proposal.Code, proposal.ParentDepartmentId, null), ct);
                return created.IsSuccess ? Published(created.Value!.Id) : BulkImportOutcome.Failed(created.Error!);

            case BulkOnboardingProposalType.CreatePosition:
                var departmentId = proposal.DepartmentId
                    ?? state.Proposals.FirstOrDefault(p => p.Id == proposal.DepartmentProposalId)?.PublishedId;
                if (departmentId is null)
                    return new BulkImportOutcome(BulkOnboardingActionStatus.Failed, Codes.DependencyFailed,
                        "The department this position belongs to was not created.");
                if (live.Positions.FirstOrDefault(p => !p.Staged && Same(p.Name, proposal.Name)) is { } position)
                    return position.DepartmentRef == departmentId.ToString()
                        ? Published(Guid.Parse(position.Ref))
                        : BulkImportOutcome.Failed($"Another department already has a position named \"{proposal.Name}\".", Codes.ApprovalStale);
                var added = await sender.Send(new CreatePositionCommand(
                    legalEntityId, departmentId.Value, proposal.Name, proposal.Code!, proposal.Capacity ?? 1, proposal.ReportsToPositionId), ct);
                return added.IsSuccess ? Published(added.Value!.Id) : BulkImportOutcome.Failed(added.Error!);

            default:
                var target = proposal.PositionId is { } id
                    ? await positions.GetByIdForLegalEntityAsync(state.Run.TenantId, legalEntityId, id, ct) : null;
                if (target is not { IsActive: true, DepartmentId: { } targetDepartmentId })
                    return BulkImportOutcome.Failed($"{proposal.Name} no longer exists.", Codes.ApprovalStale);
                if (target.MaxOccupancy >= proposal.Capacity)
                    return Published(target.Id);
                if (target.MaxOccupancy != proposal.BaselineCapacity)
                    return BulkImportOutcome.Failed(
                        $"The capacity of {target.Name} changed to {target.MaxOccupancy} after this was proposed. Review it and propose it again.",
                        Codes.ApprovalStale);
                var raised = await sender.Send(new UpdatePositionCommand(
                    legalEntityId, target.Id, targetDepartmentId, target.Name, target.Code ?? string.Empty, proposal.Capacity!.Value,
                    target.ReportsToPositionId), ct);
                return raised.IsSuccess ? Published(target.Id) : BulkImportOutcome.Failed(raised.Error!);
        }

        static BulkImportOutcome Published(Guid id) => new(BulkOnboardingActionStatus.Succeeded, PublishedId: id);
    }

    // ---- New people ------------------------------------------------------------------------------------------

    private async Task<BulkImportOutcome> CreateAsync(
        BulkOnboardingJob job, BulkOnboardingAction action, BulkImportState state, CancellationToken ct)
    {
        var tenantId = state.Run.TenantId;
        if (state.Candidate(action.RecordId!.Value) is not { } person)
            return BulkImportOutcome.Failed("This person is no longer part of the import.");
        if (person.Record.OnboardedAt is not null)
            return Onboarded(person.Record.EmployeeId);

        var draft = person.Record.OnboardingDraftId is { } savedId ? await drafts.GetTrackedAsync(tenantId, savedId, ct) : null;
        if (draft?.Status == OnboardingDraftStatus.Finalized)
            return Onboarded(await repository.FindEmployeeIdByEmailAsync(tenantId, draft.LegalEntityId, draft.WorkEmail, ct));

        if (!currentUser.HasPermission(PermissionCatalog.Employees.Write)
            || (Fields.BankKeys.Any(person.Values.ContainsKey) && !currentUser.HasPermission(PermissionCatalog.Employees.ReadSensitive)))
            return BulkImportOutcome.Failed(NoPermissionMessage);
        if (person.Existing is { } existing)
            return new BulkImportOutcome(BulkOnboardingActionStatus.NeedsReview, Codes.IdentityConflict,
                $"{existing.FullName} already works here with this email. Compare the details instead.");

        if (person.Issues.Where(i => i.Blocking).ToList() is { Count: > 0 } problems)
            return problems.All(p => p.Code == Codes.ManagerUnavailable && p.RelatedId is not null)
                ? new BulkImportOutcome(BulkOnboardingActionStatus.WaitingForDependency, Codes.DependencyFailed, problems[0].Message)
                : new BulkImportOutcome(BulkOnboardingActionStatus.NeedsReview, problems[0].Code, problems[0].Message);
        foreach (var key in new[] { Fields.Department, Fields.Position })
            if (BulkImportRef.IsProposal(person.Value(key), out _))
                return new BulkImportOutcome(BulkOnboardingActionStatus.WaitingForDependency, Codes.DependencyFailed,
                    $"{person.Values[key].Display} could not be created, so this person was not onboarded.");

        var manager = person.Values.GetValueOrDefault(Fields.ReportingManager);
        var hasManager = BulkImportRef.IsLive(manager?.Value, out var managerId);
        // A manager we only inferred from the organization is optional: reporting follows the position by itself.
        if (!hasManager && BulkImportRef.IsRecord(manager?.Value, out _) && manager!.Source != BulkImportValueSource.Derived)
            return new BulkImportOutcome(BulkOnboardingActionStatus.WaitingForDependency, Codes.DependencyFailed,
                $"The reporting manager, {manager.Display}, was not onboarded.");

        // A draft that was saved just before an interruption, and never linked, is continued instead of doubled.
        var draftId = draft is { Status: not OnboardingDraftStatus.Cancelled } ? draft.Id
            : await drafts.FindOpenDraftIdAsync(tenantId, state.Run.LegalEntityId, currentUser.UserId,
                person.Value(Fields.WorkEmail)!, job.CreatedAt, [], ct);

        Guid? Id(string key) => BulkImportRef.IsLive(person.Value(key), out var id) ? id : null;
        var saved = await draftService.SaveAsync(tenantId, currentUser.UserId, new SaveOnboardingDraftCommand(
            DraftId: draftId,
            FirstName: person.Value(Fields.FirstName),
            LastName: person.Value(Fields.LastName),
            WorkEmail: person.Value(Fields.WorkEmail),
            LegalEntityId: state.Run.LegalEntityId,
            DepartmentId: Id(Fields.Department),
            PositionId: Id(Fields.Position),
            EmploymentType: person.Value(Fields.EmploymentType),
            StartDate: Date(person.Value(Fields.StartDate)),
            EmployeeNumber: person.Value(Fields.EmployeeNumber),
            WorkModeId: Id(Fields.WorkMode),
            SelectedTemplateId: Id(Fields.ChecklistTemplate),
            EditedTasksJson: null,
            LastSavedStep: OnboardingWizardStep.ReviewAndSubmit,
            IfMatchVersion: null,
            ReportsToEmployeeId: null,
            // Set below: a manager onboarded a moment ago has not accepted the invitation, which this check refuses.
            ReportingManagerSetAtFinalize: true), ct);
        if (!saved.IsSuccess)
            return BulkImportOutcome.Failed(saved.Error!);
        await repository.LinkDraftAsync(tenantId, person.Record.Id, saved.Value!.Id, ct);

        draft = (await drafts.GetTrackedAsync(tenantId, saved.Value.Id, ct))!;
        draft.ReportsToEmployeeId = hasManager ? managerId : null;
        var profile = ImportedProfileWriter.Keys.Where(person.Values.ContainsKey).ToDictionary(k => k, k => person.Value(k)!);
        draft.ImportedProfileEncrypted = profile.Count == 0 ? null : codec.Write(profile);
        await drafts.SaveChangesAsync(ct);

        var finished = await draftService.FinalizeAsync(tenantId, currentUser.UserId, draft.Id, ct);
        if (!finished.IsSuccess)
            return finished.StatusCode == 409 && finished.Error!.Contains("seat", StringComparison.OrdinalIgnoreCase)
                ? new BulkImportOutcome(BulkOnboardingActionStatus.WaitingForSeat, Codes.SeatUnavailable, finished.Error)
                : BulkImportOutcome.Failed(finished.Error!);
        return finished.Value!.Status switch
        {
            OnboardingDraftStatus.WaitingForPositionApproval => new BulkImportOutcome(
                BulkOnboardingActionStatus.WaitingForPositionApproval, Codes.PositionApprovalRequired,
                "The position needs approval. The person is onboarded once it is given."),
            OnboardingDraftStatus.WaitingForSeat => new BulkImportOutcome(
                BulkOnboardingActionStatus.WaitingForSeat, Codes.SeatUnavailable, "No seat is available."),
            _ => Onboarded(finished.Value.EmployeeId
                ?? await repository.FindEmployeeIdByEmailAsync(tenantId, state.Run.LegalEntityId, person.Value(Fields.WorkEmail)!, ct)),
        };

        static BulkImportOutcome Onboarded(Guid? employeeId) => employeeId is null
            ? BulkImportOutcome.Failed("The onboarding finished but the employee could not be found.")
            : new BulkImportOutcome(BulkOnboardingActionStatus.Succeeded, EmployeeId: employeeId);
    }

    // ---- Existing employees ----------------------------------------------------------------------------------

    private async Task<BulkImportOutcome> UpdateAsync(BulkOnboardingAction action, BulkImportState state, CancellationToken ct)
    {
        if (!currentUser.HasPermission(PermissionCatalog.Employees.Write))
            return BulkImportOutcome.Failed(NoPermissionMessage);
        if (state.Candidate(action.RecordId!.Value) is not { } person)
            return BulkImportOutcome.Failed("This person is no longer part of the import.");
        if (person.Existing is not { } employee || person.Blocked)
            return new BulkImportOutcome(BulkOnboardingActionStatus.NeedsReview, Codes.IdentityConflict,
                person.Issues.FirstOrDefault()?.Message ?? "This person no longer matches an employee.");

        var changes = state.ApprovedDifferences(person).ToDictionary(d => d.FieldKey, d => d.ProposedValue);
        if (person.Differences.Any(d => state.DecisionOf(person.Record.Id, d) == BulkImportDecisions.Changed))
            return new BulkImportOutcome(BulkOnboardingActionStatus.NeedsReview, Codes.ApprovalStale,
                "This employee's details changed after they were reviewed. Check the latest values.");
        // Already written by an attempt that stopped before it could say so.
        if (changes.Count == 0)
            return new BulkImportOutcome(BulkOnboardingActionStatus.Succeeded, EmployeeId: employee.Id, Changed: true);
        if (changes.Keys.Any(Fields.BankKeys.Contains) && !currentUser.HasPermission(PermissionCatalog.Employees.ReadSensitive))
            return BulkImportOutcome.Failed(NoPermissionMessage);

        var profile = state.Reference.Profiles.GetValueOrDefault(employee.Id) ?? new Dictionary<string, string>();
        string? Merged(string key) => changes.TryGetValue(key, out var value) ? value : profile.GetValueOrDefault(key);
        bool Touches(IEnumerable<string> keys) => keys.Any(changes.ContainsKey);

        var changed = false;
        var positionRequested = false;
        var steps = new List<Func<Task<string?>>>();
        if (Touches([Fields.FirstName, Fields.LastName, Fields.Phone, Fields.DateOfBirth, Fields.Gender, .. Fields.AddressKeys]))
            steps.Add(() => UpdatePersonalAsync(state.Run.TenantId, employee, changes, Merged, ct));
        if (Touches([Fields.EmployeeNumber, Fields.EmploymentType, Fields.WorkMode]))
            steps.Add(async () => (await sender.Send(new UpdateEmployeeJobDetailsCommand(
                employee.Id, changes.GetValueOrDefault(Fields.EmployeeNumber) ?? employee.EmployeeNumber,
                changes.GetValueOrDefault(Fields.EmploymentType) ?? state.Reference.EmploymentTypeCodes[employee.EmploymentTypeId],
                changes.TryGetValue(Fields.WorkMode, out var mode) ? Guid.Parse(mode!) : employee.WorkModeId), ct)).Error);
        if (Touches(Fields.EmergencyKeys))
            steps.Add(() => UpdateEmergencyAsync(state.Run.TenantId, employee.Id, Merged, ct));
        if (Touches(Fields.BankKeys))
            steps.Add(async () => (await sender.Send(new UpdateBankDetailsCommand(
                Merged(Fields.BankName)!, Merged(Fields.BankBranch)!, Merged(Fields.BankAccountHolder)!, Merged(Fields.BankAccountNumber)!,
                Merged(Fields.BankAccountType)!, Merged(Fields.BankRoutingNumber), employee.Id), ct)).Error);
        if (Touches([Fields.Position, Fields.ReportingManager]))
            steps.Add(async () =>
            {
                if (!BulkImportRef.IsLive(changes.GetValueOrDefault(Fields.Position) ?? employee.PositionId?.ToString(), out var positionId))
                    return $"{person.Values[Fields.Position].Display} could not be created, so the position was not changed.";
                Guid? managerId = BulkImportRef.IsLive(changes.GetValueOrDefault(Fields.ReportingManager), out var chosen) ? chosen : null;
                var moved = await sender.Send(new ChangeEmployeePositionCommand(
                    employee.Id, positionId, clock.Today, "Changed by a bulk import", managerId), ct);
                positionRequested = moved is { IsSuccess: true, Value.PendingApproval: true };
                return moved.IsSuccess ? null : moved.Error;
            });

        foreach (var step in steps)
        {
            string? problem;
            try
            {
                problem = await step();
            }
            catch (ValidationException ex)
            {
                problem = string.Join(" ", ex.Errors.Select(e => e.ErrorMessage).Distinct());
            }
            // What was written stays written; the rest stays accepted, so confirming again finishes it.
            if (problem is not null)
                return new BulkImportOutcome(BulkOnboardingActionStatus.Failed, Codes.RowProcessFailed, problem, employee.Id, Changed: changed);
            changed = true;
        }
        return new BulkImportOutcome(BulkOnboardingActionStatus.Succeeded, EmployeeId: employee.Id, Changed: true,
            Message: positionRequested ? "The position change was sent for approval." : null, PositionRequested: positionRequested);
    }

    private async Task<string?> UpdatePersonalAsync(
        Guid tenantId, BulkImportEmployee employee, Dictionary<string, string?> changes, Func<string, string?> merged, CancellationToken ct)
    {
        var current = await employees.GetTrackedByIdAsync(tenantId, employee.Id, ct);
        var version = await employees.GetVersionTokenAsync(tenantId, employee.Id, ct);
        if (current is null || version is null)
            return "The employee could not be found.";
        // The command replaces every address, so the ones the import does not own are passed back as they are.
        var addresses = (await profiles.ListAddressesAsync(tenantId, employee.Id, ct)).ToList();
        var permanent = BulkImportAddress.Pick(addresses);
        var inputs = addresses.Where(a => a != permanent || !Fields.AddressKeys.Any(changes.ContainsKey))
            .Select(a => new UpdateAddressInput(a.AddressType, a.AddressJson, a.IsPrimary)).ToList();
        if (Fields.AddressKeys.Any(changes.ContainsKey) && BulkImportAddress.Write(merged) is { } json)
            inputs.Add(new UpdateAddressInput(BulkImportAddress.PermanentType, json, permanent?.IsPrimary ?? addresses.Count == 0));

        return (await sender.Send(new UpdatePersonalInformationCommand(
            changes.GetValueOrDefault(Fields.FirstName) ?? current.FirstName,
            changes.GetValueOrDefault(Fields.LastName) ?? current.LastName,
            changes.GetValueOrDefault(Fields.Phone) ?? current.Phone,
            Date(changes.GetValueOrDefault(Fields.DateOfBirth)) ?? current.DateOfBirth,
            changes.GetValueOrDefault(Fields.Gender) ?? current.Gender,
            current.NationalityId, current.DisplayTimezone, inputs, version.Value.ToString(), employee.Id), ct)).Error;
    }

    private async Task<string?> UpdateEmergencyAsync(Guid tenantId, Guid employeeId, Func<string, string?> merged, CancellationToken ct)
    {
        var primary = (await profiles.ListEmergencyContactsAsync(tenantId, employeeId, ct)).FirstOrDefault(c => c.IsPrimary);
        var (name, relationship, phone, email) = (merged(Fields.EmergencyName)!, merged(Fields.EmergencyRelationship)!,
            merged(Fields.EmergencyPhone)!, merged(Fields.EmergencyEmail));
        return primary is null
            ? (await sender.Send(new AddEmergencyContactCommand(name, relationship, phone, email, true, employeeId), ct)).Error
            : (await sender.Send(new UpdateEmergencyContactCommand(primary.Id, name, relationship, phone, email, true, employeeId), ct)).Error;
    }

    private static DateOnly? Date(string? value) =>
        DateOnly.TryParseExact(value, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None, out var date) ? date : null;
}

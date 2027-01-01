using ONEVO.Application.Features.CoreHr.BulkOnboarding.Services;
using ONEVO.Application.Common.Authorization;
using ONEVO.Application.Common.Exceptions;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.Security;
using ONEVO.Application.Common.ServiceInterfaces;
using IUnitOfWork = ONEVO.Application.Common.RepositoryInterfaces.IUnitOfWork;
using ONEVO.Application.Features.CoreHr.OnboardingDrafts.Commands.SaveOnboardingDraft;
using ONEVO.Application.Features.Auth.Invite.RepositoryInterfaces;
using ONEVO.Application.Features.Auth.Login.RepositoryInterfaces;
using ONEVO.Application.Features.Auth.Login.ServiceInterfaces;
using ONEVO.Application.Features.Auth.Permission.RepositoryInterfaces;
using ONEVO.Application.Features.CoreHr.Employee.RepositoryInterfaces;
using ONEVO.Application.Features.CoreHr.Onboarding.OutboxHandlers;
using ONEVO.Application.Features.CoreHr.OnboardingDrafts.DTOs.Responses;
using ONEVO.Application.Features.CoreHr.OnboardingDrafts.RepositoryInterfaces;
using ONEVO.Application.Features.CoreHr.Onboarding.RepositoryInterfaces;
using ONEVO.Application.Features.CoreHr.Onboarding.Services;
using ONEVO.Application.Features.CoreHr.Onboarding.Inbox;
using ONEVO.Application.Features.Inbox.Contracts;
using ONEVO.Application.Features.SharedPlatform.Notifications.Catalog;
using ONEVO.Application.Features.WorkManagement.Common.OutboxHandlers;
using ONEVO.Application.Features.CoreHr.PositionAssignment.RepositoryInterfaces;
using ONEVO.Application.Features.DevPlatform.Tenancy.RepositoryInterfaces;
using ONEVO.Application.Features.OrgStructure.RepositoryInterfaces;
using ONEVO.Application.Features.TimeAttendance.Exemptions;
using ONEVO.Application.Features.TimeAttendance.RepositoryInterfaces;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Domain.Features.OrgStructure.Entities;
using OnboardingDraftEntity = ONEVO.Domain.Features.CoreHr.Entities.OnboardingDraft;

namespace ONEVO.Application.Features.CoreHr.OnboardingDraft.Services;

/// <summary>
/// Converts a valid onboarding draft into a pending employee onboarding package.
///
/// The RequiresApproval branch follows the employee-onboarding userflow doc's "Sensitive
/// Position Approval" section literally: while approval is pending, the employee remains in a
/// Draft-family state and no user, employee, position assignment, checklist task, invitation
/// token, or outbox record is created - only the access grant request is submitted. A separate,
/// not-yet-built "Approve & Send Invite" flow performs the actual creation once approved. This
/// diverges from a plain reading of this endpoint's own task instructions (which implied the
/// employee/user lifecycle is created eagerly and only the role is deferred); the userflow doc
/// was treated as authoritative per explicit product direction.
/// </summary>
public class OnboardingDraftWriteService : IOnboardingDraftWriteService
{
    private readonly IOnboardingDraftRepository _draftRepository;
    private readonly IEmployeeRepository _employeeRepository;
    private readonly IUserRepository _userRepository;
    private readonly IUserRoleRepository _userRoleRepository;
    private readonly IPositionRepository _positionRepository;
    private readonly IPositionAssignmentRepository _positionAssignmentRepository;
    private readonly ILegalEntityRepository _legalEntityRepository;
    private readonly IDepartmentRepository _departmentRepository;
    private readonly IEmploymentTypeRepository _employmentTypeRepository;
    private readonly IWorkModeRepository _workModeRepository;
    private readonly ISeatEntitlementService _seatEntitlementService;
    private readonly IAccessGrantRequestRepository _accessGrantRequestRepository;
    private readonly IPermissionRepository _permissionRepository;
    private readonly IChecklistTemplateRepository _checklistTemplateRepository;
    private readonly IEmployeeChecklistTaskRepository _checklistTaskRepository;
    private readonly IInvitationTokenRepository _invitationTokenRepository;
    private readonly ITenantRepository _tenantRepository;
    private readonly IOutboxWriter _outboxWriter;
    private readonly ISecureTokenGenerator _tokenGenerator;
    private readonly ICurrentUser _currentUser;
    private readonly IDateTimeProvider _clock;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IEmployeeChecklistWorkTaskProvisioner? _workTaskProvisioner;
    private readonly IOnboardingWizardLookupService? _wizardLookups;
    private readonly IOfficeProjectReconciler? _officeReconciler;
    private readonly IClockInExemptionService? _exemptions;
    private readonly ISeatIncreaseRequestRepository? _seatIncreaseRequests;
    private readonly IImportedProfileWriter? _importedProfiles;

    public OnboardingDraftWriteService(
        IOnboardingDraftRepository draftRepository,
        IEmployeeRepository employeeRepository,
        IUserRepository userRepository,
        IUserRoleRepository userRoleRepository,
        IPositionRepository positionRepository,
        IPositionAssignmentRepository positionAssignmentRepository,
        ILegalEntityRepository legalEntityRepository,
        IDepartmentRepository departmentRepository,
        IEmploymentTypeRepository employmentTypeRepository,
        IWorkModeRepository workModeRepository,
        ISeatEntitlementService seatEntitlementService,
        IAccessGrantRequestRepository accessGrantRequestRepository,
        IPermissionRepository permissionRepository,
        IChecklistTemplateRepository checklistTemplateRepository,
        IEmployeeChecklistTaskRepository checklistTaskRepository,
        IInvitationTokenRepository invitationTokenRepository,
        ITenantRepository tenantRepository,
        IOutboxWriter outboxWriter,
        ISecureTokenGenerator tokenGenerator,
        ICurrentUser currentUser,
        IDateTimeProvider clock,
        IUnitOfWork unitOfWork,
        IEmployeeChecklistWorkTaskProvisioner? workTaskProvisioner = null,
        IOnboardingWizardLookupService? wizardLookups = null,
        IOfficeProjectReconciler? officeReconciler = null,
        ISeatIncreaseRequestRepository? seatIncreaseRequests = null,
        IClockInExemptionService? exemptions = null,
        IImportedProfileWriter? importedProfiles = null)
    {
        _importedProfiles = importedProfiles;
        _seatIncreaseRequests = seatIncreaseRequests;
        _exemptions = exemptions;
        _draftRepository = draftRepository;
        _employeeRepository = employeeRepository;
        _userRepository = userRepository;
        _userRoleRepository = userRoleRepository;
        _positionRepository = positionRepository;
        _positionAssignmentRepository = positionAssignmentRepository;
        _legalEntityRepository = legalEntityRepository;
        _departmentRepository = departmentRepository;
        _employmentTypeRepository = employmentTypeRepository;
        _workModeRepository = workModeRepository;
        _seatEntitlementService = seatEntitlementService;
        _accessGrantRequestRepository = accessGrantRequestRepository;
        _permissionRepository = permissionRepository;
        _checklistTemplateRepository = checklistTemplateRepository;
        _checklistTaskRepository = checklistTaskRepository;
        _invitationTokenRepository = invitationTokenRepository;
        _tenantRepository = tenantRepository;
        _outboxWriter = outboxWriter;
        _tokenGenerator = tokenGenerator;
        _currentUser = currentUser;
        _clock = clock;
        _unitOfWork = unitOfWork;
        _workTaskProvisioner = workTaskProvisioner;
        _wizardLookups = wizardLookups;
        _officeReconciler = officeReconciler;
    }

    public async Task<Result<OnboardingDraftResponse>> SaveAsync(
        Guid tenantId, Guid actingUserId, SaveOnboardingDraftCommand request, CancellationToken ct)
    {
        if (request.WorkModeId is { } requestedWorkModeId)
        {
            var requestedWorkMode = await _workModeRepository.GetByIdAsync(tenantId, requestedWorkModeId, ct);
            if (requestedWorkMode is null || !requestedWorkMode.IsActive)
                return Result<OnboardingDraftResponse>.Failure("The selected work mode does not exist or is inactive.");
        }

        var legalEntity = await _legalEntityRepository.GetByIdForTenantAsync(tenantId, request.LegalEntityId, ct);
        if (legalEntity is null || !legalEntity.IsActive)
            return Result<OnboardingDraftResponse>.Failure("The selected legal entity does not exist or is inactive.");

        if (request.AvatarFileId is { } avatarFileId && _wizardLookups is not null)
        {
            // Re-saving a draft keeps the photo it already has, even if someone else uploaded it.
            var alreadyOnDraft = request.DraftId is { } existingDraftId
                && (await _draftRepository.GetTrackedAsync(tenantId, existingDraftId, ct))?.AvatarFileId == avatarFileId;
            if (!alreadyOnDraft && !await _wizardLookups.IsUsableDraftAvatarAsync(tenantId, actingUserId, avatarFileId, ct))
                return Result<OnboardingDraftResponse>.Failure("The profile photo could not be found. Upload it again.");
        }

        if (request.DepartmentId is not null)
        {
            var department = await _departmentRepository.GetByIdForLegalEntityAsync(tenantId, request.LegalEntityId, request.DepartmentId.Value, ct);
            if (department is null || !department.IsActive)
                return Result<OnboardingDraftResponse>.Failure("The selected department does not exist, is inactive, or does not belong to the selected legal entity.");
        }

        if (request.PositionId is not null)
        {
            var position = await _positionRepository.GetByIdForLegalEntityAsync(tenantId, request.LegalEntityId, request.PositionId.Value, ct);
            if (position is null || !position.IsActive || (request.DepartmentId is not null && position.DepartmentId != request.DepartmentId))
                return Result<OnboardingDraftResponse>.Failure("The selected position does not exist, is inactive, or does not match the selected legal entity and department.");

            if (position.ReportsToPositionId is { } reportsToPositionId && request.ReportsToEmployeeId is null
                && !request.ReportingManagerSetAtFinalize)
            {
                var activeHolders = await _positionAssignmentRepository.GetActiveHoldersAsync(tenantId, reportsToPositionId, ct);
                if (activeHolders.Count > 1)
                    return Result<OnboardingDraftResponse>.UnprocessableEntity(
                        "This position's manager position has multiple current holders — select which one this employee reports to.");
            }
        }

        // The chosen manager may be a holder of the position above, or - as a one-off for this
        // employee only - anyone else currently employed in this company with an active seat.
        if (request.ReportsToEmployeeId is { } chosenManagerId
            && !await IsActiveEmployeeInLegalEntityAsync(tenantId, request.LegalEntityId, chosenManagerId, ct))
        {
            return Result<OnboardingDraftResponse>.UnprocessableEntity(
                "The selected reporting manager is not a current employee of this company.");
        }

        if (!string.IsNullOrWhiteSpace(request.WorkEmail)
            && await _employeeRepository.EmployeeExistsInLegalEntityAsync(tenantId, request.LegalEntityId, request.WorkEmail.Trim(), excludeId: null, ct))
        {
            return Result<OnboardingDraftResponse>.Conflict("An employee with this work email already exists in this company.");
        }

        var normalizedEmployeeNumber = EmployeeNumberRules.NormalizeInput(request.EmployeeNumber);
        if (!string.IsNullOrEmpty(normalizedEmployeeNumber))
        {
            if (!EmployeeNumberRules.IsValidFormat(normalizedEmployeeNumber))
            {
                return Result<OnboardingDraftResponse>.Failure(EmployeeNumberRules.InvalidFormatMessage);
            }

            if (await _employeeRepository.EmployeeNumberExistsAsync(tenantId, normalizedEmployeeNumber, excludeId: null, ct))
            {
                return Result<OnboardingDraftResponse>.Conflict(EmployeeNumberRules.AlreadyInUseMessage);
            }
        }

        var editedTasksValidation = await EditedOnboardingTasksValidator.ValidateAsync(
            tenantId, request.EditedTasksJson, _employeeRepository, _positionAssignmentRepository, ct);
        if (!editedTasksValidation.IsSuccess)
            return Result<OnboardingDraftResponse>.Failure(editedTasksValidation.Error!, editedTasksValidation.StatusCode ?? 400);

        OnboardingDraftEntity draft;
        if (request.DraftId is null)
        {
            draft = new OnboardingDraftEntity
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                StartedById = actingUserId,
                CreatedById = actingUserId,
            };
        }
        else
        {
            var existing = await _draftRepository.GetTrackedAsync(tenantId, request.DraftId.Value, ct);
            if (existing is null)
            {
                return Result<OnboardingDraftResponse>.NotFound("The draft could not be found.");
            }

            if (existing.StartedById != actingUserId && !_currentUser.HasPermission(PermissionCatalog.Employees.Write))
            {
                return Result<OnboardingDraftResponse>.Forbidden();
            }

            if (existing.Status is OnboardingDraftStatus.Cancelled or OnboardingDraftStatus.Finalized)
                return Result<OnboardingDraftResponse>.Conflict("This draft is closed and can no longer be edited.");

            if (request.IfMatchVersion is not null)
            {
                _draftRepository.SetExpectedVersion(existing, request.IfMatchVersion);
            }

            draft = existing;
        }

        // Reason resolution order: position approval requirement first (a real, computable
        // signal from PositionAccessTemplate.RequiresApproval), then seat availability. Every
        // path in this slice ends in a Draft status - there is no path to Finalized because
        // final employee creation is not implemented (no generic invitation/account-creation
        // dependency exists yet; see EMPLOYEE_MANAGEMENT_IMPLEMENTATION_REPORT.md).
        string status;
        string? reason;

        var requiresApproval = false;
        if (request.PositionId is not null)
        {
            var accessTemplate = await _positionRepository.GetAccessTemplateByPositionAsync(
                tenantId, request.PositionId.Value, ct);
            requiresApproval = accessTemplate is { IsActive: true, RequiresApproval: true };
        }

        if (requiresApproval)
        {
            status = OnboardingDraftStatus.WaitingForPositionApproval;
            reason = OnboardingDraftReason.WaitingForPositionApproval;
        }
        else
        {
            var seatDecision = await _seatEntitlementService.EvaluateAsync(tenantId, ct);
            if (seatDecision.Status == SeatDecisionStatus.Undetermined)
            {
                status = OnboardingDraftStatus.Draft;
                reason = OnboardingDraftReason.SeatConfigurationRequired;
            }

            else if (seatDecision.Status == SeatDecisionStatus.Blocked)
            {
                status = OnboardingDraftStatus.WaitingForSeat;
                reason = OnboardingDraftReason.WaitingForSeat;
            }
            else
            {
                status = OnboardingDraftStatus.Draft;
                reason = OnboardingDraftReason.SavedManually;
            }
        }

        draft.FirstName = request.FirstName?.Trim() ?? string.Empty;
        draft.LastName = request.LastName?.Trim() ?? string.Empty;
        draft.WorkEmail = request.WorkEmail?.Trim() ?? string.Empty;
        draft.LegalEntityId = request.LegalEntityId;
        draft.DepartmentId = request.DepartmentId;
        draft.PositionId = request.PositionId;
        draft.ReportsToEmployeeId = request.ReportsToEmployeeId;
        draft.EmploymentType = request.EmploymentType?.Trim() ?? string.Empty;
        draft.StartDate = request.StartDate;
        draft.EmployeeNumber = string.IsNullOrEmpty(normalizedEmployeeNumber) ? null : normalizedEmployeeNumber;
        draft.WorkModeId = request.WorkModeId;
        draft.PhotoRequiredOverride = request.PhotoRequiredOverride;
        draft.LocationCaptureOverride = request.LocationCaptureOverride;
        draft.AvatarFileId = request.AvatarFileId;
        draft.SelectedTemplateId = request.SelectedTemplateId;
        draft.EditedTasksJson = request.EditedTasksJson;
        draft.LastSavedStep = request.LastSavedStep;
        draft.Status = status;
        draft.DraftReason = reason;
        draft.UpdatedAt = _clock.UtcNow;

        if (request.DraftId is null)
        {
            await _draftRepository.AddAsync(draft, ct);
        }

        try
        {
            await _draftRepository.SaveChangesAsync(ct);
        }
        catch (ConcurrencyConflictException)
        {
            return Result<OnboardingDraftResponse>.Conflict(
                "This draft was just updated by someone else. Please refresh and try again.");
        }

        // A position that needs approval skips the seat check above, but approving it still needs a free seat.
        if (status == OnboardingDraftStatus.WaitingForSeat
            || (status == OnboardingDraftStatus.WaitingForPositionApproval && _seatIncreaseRequests is not null
                && (await _seatEntitlementService.EvaluateAsync(tenantId, ct)).Status == SeatDecisionStatus.Blocked))
            await RequestSeatIncreaseAsync(draft, actingUserId, ct);

        var response = await _draftRepository.GetResponseByIdAsync(tenantId, draft.Id, ct);
        return Result<OnboardingDraftResponse>.Success(response!);
    }

    /// <summary>A draft waiting for a seat asks the billing managers for one (seat increase request in their Inbox). One
    /// pending request covers everyone waiting (wizard and bulk alike), so a second waiting draft adds nothing here - the
    /// request counts the waiting people when it is shown and approved. Best effort: the draft is already saved.</summary>
    /// <summary>A bell notification about an onboarding approval, opening its Inbox item. Through the outbox, so it is
    /// written with the request and delivered per the tenant's notification settings.</summary>
    private Task EnqueueApprovalNotificationAsync(
        Guid tenantId, Guid recipientUserId, string eventKey, Dictionary<string, string> placeholders,
        string inboxKind, Guid requestId, CancellationToken ct)
        => _outboxWriter.EnqueueAsync(
            OutboxMessageTypes.WorkNotification,
            new WorkNotificationPayload(
                tenantId, recipientUserId, eventKey, placeholders,
                InboxNotificationNavigation.RelatedEntityType(OnboardingInboxKinds.Source, inboxKind), requestId,
                EventId: Guid.NewGuid()),
            tenantId, ct);

    private async Task RequestSeatIncreaseAsync(OnboardingDraftEntity draft, Guid actingUserId, CancellationToken ct)
    {
        if (_seatIncreaseRequests is null)
            return;
        try
        {
            if (await _seatIncreaseRequests.AnyPendingAsync(draft.TenantId, ct))
                return;
            var seats = await _seatEntitlementService.EvaluateAsync(draft.TenantId, ct);
            var seatRequestId = Guid.NewGuid();
            await _seatIncreaseRequests.AddAsync(new SeatIncreaseRequest
            {
                Id = seatRequestId,
                TenantId = draft.TenantId,
                OnboardingDraftId = draft.Id,
                RequestedSeats = 1,
                SeatsAtRequest = seats.PurchasedSeats,
                Status = SeatIncreaseRequestStatus.Pending,
                Reason = "All included seats are in use.",
                RequestedByUserId = actingUserId,
                RequestedAt = _clock.UtcNow,
            }, ct);

            // The billing managers see the request in their Inbox; the bell says so too (saved with the request).
            var requester = await _userRepository.GetByIdAsync(actingUserId, ct);
            var requesterName = requester is null ? "A teammate" : $"{requester.FirstName} {requester.LastName}".Trim();
            var billingManagers = await _permissionRepository.ListUserIdsWithPermissionCodeAsync(
                draft.TenantId, OnboardingApprovers.SeatIncreasePermission, _clock.UtcNow, ct);
            foreach (var billingManagerId in billingManagers.Distinct())
                await EnqueueApprovalNotificationAsync(
                    draft.TenantId, billingManagerId, NotificationEventCatalog.OnboardingSeatIncreaseRequestedEventKey,
                    new Dictionary<string, string>
                    {
                        ["requesterName"] = string.IsNullOrEmpty(requesterName) ? "A teammate" : requesterName,
                        ["requestedSeats"] = "1"
                    },
                    OnboardingInboxKinds.SeatIncrease, seatRequestId, ct);

            await _seatIncreaseRequests.SaveChangesAsync(ct);
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            // A racing duplicate (unique pending-per-draft index) or any other failure must not fail the saved draft.
            _unitOfWork.ClearTracking();
        }
    }

    public async Task<Result<FinalizeOnboardingDraftResponse>> FinalizeAsync(
        Guid tenantId, Guid actingUserId, Guid draftId, CancellationToken ct)
    {
        var draft = await _draftRepository.GetTrackedAsync(tenantId, draftId, ct);
        if (draft is null)
            return Result<FinalizeOnboardingDraftResponse>.NotFound("The draft could not be found.");

        if (draft.Status == OnboardingDraftStatus.Cancelled)
            return Result<FinalizeOnboardingDraftResponse>.Conflict("This draft has been cancelled and cannot be finalized.");

        if (draft.Status == OnboardingDraftStatus.Finalized)
            return Result<FinalizeOnboardingDraftResponse>.Conflict("This draft has already been finalized.");

        if (draft.Status == OnboardingDraftStatus.WaitingForPositionApproval)
        {
            // Only block when a decision is genuinely still outstanding. A prior pending request
            // that was since rejected does not keep the draft permanently stuck: RejectAccessGrantRequestCommandHandler
            // moves the draft back to Draft/PositionApprovalRejected, but if HR re-saves the draft
            // via PUT without changing the (still approval-requiring) position,
            // SaveOnboardingDraftCommandHandler recomputes and re-stamps WaitingForPositionApproval
            // even though nothing is actually pending. Checking for a live Pending row (rather than
            // trusting this status flag alone) is what lets finalize re-evaluate and submit a fresh
            // request in that case instead of 409ing forever.
            var hasOutstandingRequest = await _accessGrantRequestRepository.AnyPendingByDraftAsync(tenantId, draft.Id, ct);
            if (hasOutstandingRequest)
                return Result<FinalizeOnboardingDraftResponse>.Conflict(
                    "This draft is waiting for position access approval and cannot be finalized again until that is resolved.");
        }

        // ---- Field validation. SaveOnboardingDraftCommandValidator already enforces most of
        // this at save time, but finalize must not trust persisted state blindly either. ----
        if (string.IsNullOrWhiteSpace(draft.FirstName))
            return Result<FinalizeOnboardingDraftResponse>.UnprocessableEntity("First name is required.");
        if (string.IsNullOrWhiteSpace(draft.LastName))
            return Result<FinalizeOnboardingDraftResponse>.UnprocessableEntity("Last name is required.");
        if (string.IsNullOrWhiteSpace(draft.WorkEmail) || !IsValidEmail(draft.WorkEmail))
            return Result<FinalizeOnboardingDraftResponse>.UnprocessableEntity("A valid work email is required.");
        if (draft.StartDate is null)
            return Result<FinalizeOnboardingDraftResponse>.UnprocessableEntity("Start date is required.");

        var legalEntity = await _legalEntityRepository.GetByIdForTenantAsync(tenantId, draft.LegalEntityId, ct);
        if (legalEntity is null || !legalEntity.IsActive)
            return Result<FinalizeOnboardingDraftResponse>.UnprocessableEntity("The selected legal entity does not exist or is inactive.");

        if (draft.DepartmentId is not null)
        {
            var department = await _departmentRepository.GetByIdForLegalEntityAsync(tenantId, draft.LegalEntityId, draft.DepartmentId.Value, ct);
            if (department is null || !department.IsActive)
                return Result<FinalizeOnboardingDraftResponse>.UnprocessableEntity(
                    "The selected department does not exist, is inactive, or does not belong to the selected legal entity.");
        }

        Position? position = null;
        if (draft.PositionId is not null)
        {
            position = await _positionRepository.GetByIdForLegalEntityAsync(tenantId, draft.LegalEntityId, draft.PositionId.Value, ct);
            if (position is null || !position.IsActive || (draft.DepartmentId is not null && position.DepartmentId != draft.DepartmentId))
                return Result<FinalizeOnboardingDraftResponse>.UnprocessableEntity(
                    "The selected position does not exist, is inactive, or does not match the selected legal entity and department.");

            // TargetDepartmentId on the access grant request (and on the position assignment's
            // department consistency) needs a real department; a position with no department is
            // legacy/anomalous data this handler does not attempt to repair.
            if (position.DepartmentId is null)
                return Result<FinalizeOnboardingDraftResponse>.UnprocessableEntity("The selected position has no department and cannot be used.");
        }

        if (draft.WorkModeId is not { } finalizeWorkModeId)
            return Result<FinalizeOnboardingDraftResponse>.UnprocessableEntity("The selected work mode does not exist or is inactive.");
        var finalizeWorkMode = await _workModeRepository.GetByIdAsync(tenantId, finalizeWorkModeId, ct);
        if (finalizeWorkMode is null || !finalizeWorkMode.IsActive)
            return Result<FinalizeOnboardingDraftResponse>.UnprocessableEntity("The selected work mode does not exist or is inactive.");

        var employmentTypeId = await _employmentTypeRepository.GetIdByCodeAsync(draft.EmploymentType, ct);
        if (employmentTypeId is null)
            return Result<FinalizeOnboardingDraftResponse>.UnprocessableEntity("The selected employment type does not exist.");

        if (await _employeeRepository.EmployeeExistsInLegalEntityAsync(tenantId, draft.LegalEntityId, draft.WorkEmail, excludeId: null, ct))
            return Result<FinalizeOnboardingDraftResponse>.Conflict("An employee with this work email already exists in this company.");

        // Frontend auto-fills a suggested default before draft save; finalization still requires
        // a valid, tenant-unique employee number (suggestion is not a reservation).
        var finalizeEmployeeNumber = EmployeeNumberRules.NormalizeInput(draft.EmployeeNumber);
        if (string.IsNullOrEmpty(finalizeEmployeeNumber))
            return Result<FinalizeOnboardingDraftResponse>.UnprocessableEntity(
                EmployeeNumberRules.RequiredForFinalizeMessage);

        if (!EmployeeNumberRules.IsValidFormat(finalizeEmployeeNumber))
            return Result<FinalizeOnboardingDraftResponse>.Failure(EmployeeNumberRules.InvalidFormatMessage);

        if (await _employeeRepository.EmployeeNumberExistsAsync(tenantId, finalizeEmployeeNumber, excludeId: null, ct))
            return Result<FinalizeOnboardingDraftResponse>.Conflict(EmployeeNumberRules.AlreadyInUseMessage);

        draft.EmployeeNumber = finalizeEmployeeNumber;

        PositionAccessTemplate? accessTemplate = null;
        if (draft.PositionId is not null)
        {
            accessTemplate = await _positionRepository.GetAccessTemplateByPositionAsync(tenantId, draft.PositionId.Value, ct);
        }
        var requiresApproval = accessTemplate is { IsActive: true, RequiresApproval: true };
        var bypassApproval = requiresApproval
            && await _permissionRepository.UserHasPermissionCodeAsync(actingUserId, PermissionCatalog.Roles.Manage, _clock.UtcNow, ct);

        if (requiresApproval && !bypassApproval)
        {
            var pending = await FinalizeWithPendingApprovalAsync(draft, accessTemplate!, position!, actingUserId, ct);
            if (pending.IsSuccess && _seatIncreaseRequests is not null
                && (await _seatEntitlementService.EvaluateAsync(tenantId, ct)).Status == SeatDecisionStatus.Blocked)
                await RequestSeatIncreaseAsync(draft, actingUserId, ct);
            return pending;
        }

        return await FinalizeImmediatelyAsync(draft, accessTemplate, position, employmentTypeId.Value, actingUserId, bypassApproval, ct);
    }

    private async Task<Result<FinalizeOnboardingDraftResponse>> FinalizeWithPendingApprovalAsync(
        OnboardingDraftEntity draft, PositionAccessTemplate accessTemplate, Position position, Guid actingUserId, CancellationToken ct)
    {
        var existingPending = await _accessGrantRequestRepository.GetPendingByDraftAsync(
            draft.TenantId, draft.Id, draft.PositionId!.Value, accessTemplate.Id, ct);

        if (existingPending is null)
        {
            var grantRequest = new AccessGrantRequest
            {
                Id = Guid.NewGuid(),
                TenantId = draft.TenantId,
                EmployeeId = null,
                UserId = null,
                OnboardingDraftId = draft.Id,
                ActionType = AccessGrantActionType.EmployeeOnboarding,
                TargetPositionId = draft.PositionId.Value,
                TargetDepartmentId = position.DepartmentId!.Value,
                PositionAccessTemplateId = accessTemplate.Id,
                RequestedRoleId = accessTemplate.RoleId,
                ApprovalStatus = "Pending",
                RequestedByUserId = actingUserId,
                RequestedAt = _clock.UtcNow,
                EffectiveFrom = ToUtcMidnight(draft.StartDate.Value),
                EffectiveTo = null,
            };
            await _accessGrantRequestRepository.AddAsync(grantRequest, ct);

            var approverUserIds = await _permissionRepository.ListUserIdsWithPermissionCodeAsync(
                draft.TenantId, PermissionCatalog.Roles.Manage, _clock.UtcNow, ct);
            var tenantSlug = (await _tenantRepository.GetByIdAsync(draft.TenantId, ct))?.Slug;
            foreach (var approverUserId in approverUserIds)
            {
                var approver = await _userRepository.GetByIdAsync(approverUserId, ct);
                if (approver is null) continue;

                await _outboxWriter.EnqueueAsync(
                    OutboxMessageTypes.PositionChangeApprovalRequestEmail,
                    new PositionChangeApprovalRequestEmailPayload(
                        draft.TenantId, approverUserId, grantRequest.Id, approver.Email,
                        $"{draft.FirstName} {draft.LastName}".Trim(), position.Name, grantRequest.ChangeReason,
                        tenantSlug),
                    draft.TenantId, ct);

                // The request is in their Inbox; the bell says so too. Not for the requester (the Inbox hides it from them).
                if (approverUserId != actingUserId)
                    await EnqueueApprovalNotificationAsync(
                        draft.TenantId, approverUserId, NotificationEventCatalog.OnboardingPositionApprovalRequestedEventKey,
                        new Dictionary<string, string>
                        {
                            ["employeeName"] = $"{draft.FirstName} {draft.LastName}".Trim(),
                            ["positionName"] = position.Name
                        },
                        OnboardingInboxKinds.PositionApproval, grantRequest.Id, ct);
            }
        }

        draft.Status = OnboardingDraftStatus.WaitingForPositionApproval;
        draft.DraftReason = OnboardingDraftReason.WaitingForPositionApproval;
        draft.UpdatedAt = _clock.UtcNow;

        var saveResult = await PersistChangesAsync(ct);
        if (saveResult is not null)
            return saveResult;

        return Result<FinalizeOnboardingDraftResponse>.Success(new FinalizeOnboardingDraftResponse(
            draft.Id, null, draft.Status, draft.DraftReason,
            InvitationQueued: false, PositionApprovalPending: true, ChecklistTasksCreated: false,
            MessageKey: "onboarding.finalize.waiting_for_position_approval"));
    }

    private async Task<Result<FinalizeOnboardingDraftResponse>> FinalizeImmediatelyAsync(
        OnboardingDraftEntity draft, PositionAccessTemplate? accessTemplate, Position? position, int employmentTypeId,
        Guid actingUserId, bool selfAuthorizedBypass, CancellationToken ct)
    {
        var seatDecision = await _seatEntitlementService.EvaluateAsync(draft.TenantId, ct);
        if (seatDecision.Status == SeatDecisionStatus.Blocked)
        {
            draft.Status = OnboardingDraftStatus.WaitingForSeat;
            draft.DraftReason = OnboardingDraftReason.WaitingForSeat;
            draft.UpdatedAt = _clock.UtcNow;

            var saveResult = await PersistChangesAsync(ct);
            if (saveResult is not null)
                return saveResult;
            await RequestSeatIncreaseAsync(draft, actingUserId, ct);

            return Result<FinalizeOnboardingDraftResponse>.Conflict("No seat is available to finalize this onboarding.");
        }

        if (seatDecision.Status == SeatDecisionStatus.Undetermined)
        {
            return Result<FinalizeOnboardingDraftResponse>.UnprocessableEntity(
                "Seat availability cannot be determined for this tenant; billing configuration is required before onboarding can be finalized.");
        }

        // User is resolved (found-or-built, not yet persisted) before checklist instantiation:
        // InstantiateAsync needs a concrete new-hire user id to resolve any ownerType ==
        // "employee" checklist task (see ChecklistTaskJsonContract). Nothing is persisted until
        // the single SaveChangesAsync at the end, so this reorder changes nothing transactionally.
        var normalizedEmail = draft.WorkEmail.Trim().ToLowerInvariant();
        var user = await _userRepository.GetByTenantAndEmailAsync(draft.TenantId, normalizedEmail, ct);

        // "Add yourself as an employee": the draft is for the acting user's own login, so the seat is
        // activated now and no invitation is sent. Keyed on the email AND the found login being the actor,
        // so it can never attach an employee to someone else's login or skip anyone else's invitation.
        var currentUserEmail = (_currentUser.Email ?? string.Empty).Trim().ToLowerInvariant();
        var isOwnEmail = currentUserEmail.Length > 0 && currentUserEmail == normalizedEmail;
        if (isOwnEmail && user is not null && user.Id != actingUserId)
            return Result<FinalizeOnboardingDraftResponse>.Conflict("This email belongs to a different sign-in in this company.");
        var isSelf = isOwnEmail && user is not null;

        if (user is null)
        {
            user = OnboardingFinalizeFactory.NewPendingUser(draft);
            await _userRepository.AddAsync(user, ct);
        }

        // Checklist template + task JSON are validated (and, via InstantiateAsync, staged)
        // before anything else is created below - nothing is persisted until the single
        // SaveChangesAsync at the end, so a JSON error here still fails clean.
        ChecklistTemplate? template = null;
        if (draft.SelectedTemplateId is not null)
        {
            template = await _checklistTemplateRepository.GetActiveOnboardingAsync(
                draft.TenantId, draft.SelectedTemplateId.Value, draft.LegalEntityId, draft.DepartmentId, draft.PositionId, ct);
            if (template is null)
                return Result<FinalizeOnboardingDraftResponse>.UnprocessableEntity(
                    OnboardingFinalizeFactory.TemplateNoLongerAppliesMessage);
        }

        var employeeId = Guid.NewGuid();
        var tasksCreated = 0;
        IReadOnlyList<EmployeeChecklistTask> checklistTasks = Array.Empty<EmployeeChecklistTask>();
        if (template is not null)
        {
            try
            {
                checklistTasks = await _checklistTaskRepository.InstantiateAsync(template, employeeId, user.Id, draft.EditedTasksJson, draft.StartDate.Value, ct);
                tasksCreated = checklistTasks.Count;
            }
            catch (ArgumentException)
            {
                return Result<FinalizeOnboardingDraftResponse>.UnprocessableEntity(
                    OnboardingFinalizeFactory.InvalidChecklistTasksMessage);
            }
        }

        var employee = OnboardingFinalizeFactory.NewEmployee(
            draft, employeeId, user.Id, employmentTypeId, draft.StartDate.Value, actingUserId);
        _importedProfiles?.ApplyToEmployee(draft, employee);
        await _employeeRepository.AddAsync(employee, ct);
        if (_exemptions is not null)
            await _exemptions.StartForNewEmployeeAsync(
                draft.TenantId, employeeId, draft.WorkModeId, employee.HireDate, actingUserId, ct);

        // Adding yourself: the Office project needs the person finalizing to be an active employee,
        // and you only become one when this finalize commits, so your checklist's Work tasks are
        // created right after the commit instead (TryProvisionSelfChecklistWorkTasksAsync).
        OfficeProjectContext? officeProject = null;
        if (_workTaskProvisioner is not null && checklistTasks.Count > 0 && !isSelf)
        {
            var targetDate = checklistTasks.Max(task => task.DueDate);
            var officeResult = await _workTaskProvisioner.EnsureOfficeProjectAsync(
                draft.TenantId, draft.LegalEntityId, actingUserId, targetDate, ct);
            if (!officeResult.IsSuccess)
                return Result<FinalizeOnboardingDraftResponse>.Failure(
                    officeResult.Error!, officeResult.StatusCode ?? 400);
            officeProject = officeResult.Value;
        }

        Guid? reservedAssignmentId = null;

        // The employee row above is only tracked in memory so far - nothing is in the database
        // yet. TryReservePositionAssignmentAsync inserts via raw SQL directly against Postgres,
        // and position_assignments.employee_id has a FK to employees, so the employee row must
        // already be committed before that insert runs. Everything from here through the final
        // save therefore has to happen inside one explicit transaction: an intermediate
        // SaveChangesAsync flushes user+employee+checklist tasks first, and a capacity conflict
        // throws to roll the whole transaction back instead of leaving an orphaned employee/user
        // with no position assignment.
        try
        {
            await _unitOfWork.ExecuteInTransactionAsync(async txnCt =>
            {
                await _draftRepository.SaveChangesAsync(txnCt);
                if (_importedProfiles is not null)
                    await _importedProfiles.AddDetailsAsync(draft, employeeId, actingUserId, txnCt);

                // Clock-in evidence the wizard changed for this employee only. Added after the
                // employee row is flushed above (employee_monitoring_overrides references it)
                // and committed by the final save below.
                if (_wizardLookups is not null
                    && OnboardingFinalizeFactory.NewMonitoringOverride(draft, employeeId, actingUserId, _clock.UtcNow) is { } monitoringOverride)
                {
                    await _wizardLookups.AddEmployeeOverrideAsync(monitoringOverride, txnCt);
                }

                if (position is not null)
                {
                    reservedAssignmentId = await _positionAssignmentRepository.TryReservePositionAssignmentAsync(
                        draft.TenantId, employeeId, position.Id, draft.StartDate.Value, actingUserId, draft.ReportsToEmployeeId, txnCt);
                    if (reservedAssignmentId is null)
                        throw new PositionAtCapacityException();

                    // Nobody else accepts an invitation for your own profile, so the planned seat
                    // is activated here instead of in AcceptEmployeeInvitation.
                    if (isSelf)
                        await _positionAssignmentRepository.ActivatePlannedAsync(draft.TenantId, reservedAssignmentId.Value, txnCt);
                }

                if (officeProject is not null)
                {
                    var provisionResult = await _workTaskProvisioner!.ProvisionAsync(
                        officeProject, employee, checklistTasks, actingUserId, txnCt);
                    if (!provisionResult.IsSuccess)
                        throw new ChecklistWorkTaskProvisioningException(
                            provisionResult.Error!, provisionResult.StatusCode ?? 400);
                }

                if (selfAuthorizedBypass)
                {
                    var grantRequest = new AccessGrantRequest
                    {
                        Id = Guid.NewGuid(),
                        TenantId = draft.TenantId,
                        EmployeeId = employeeId,
                        UserId = user.Id,
                        OnboardingDraftId = draft.Id,
                        ActionType = AccessGrantActionType.EmployeeOnboarding,
                        TargetPositionId = draft.PositionId!.Value,
                        TargetDepartmentId = position!.DepartmentId!.Value,
                        PositionAccessTemplateId = accessTemplate!.Id,
                        RequestedRoleId = accessTemplate.RoleId,
                        ApprovalStatus = "Approved",
                        RequestedByUserId = actingUserId,
                        DecidedByUserId = actingUserId,
                        RequestedAt = _clock.UtcNow,
                        DecidedAt = _clock.UtcNow,
                        EffectiveFrom = ToUtcMidnight(draft.StartDate.Value),
                        ReservedPositionAssignmentId = reservedAssignmentId,
                        DecisionNote = "Self-authorized: requester holds roles:manage.",
                    };
                    await _accessGrantRequestRepository.AddAsync(grantRequest, txnCt);
                }

                // The only role ever assigned here is the position access template's own RoleId -
                // never a hardcoded Owner/Admin default. Also assigned when a roles:manage holder
                // is self-authorizing a bypass past a template that does require approval.
                // Adding yourself: your existing login may already hold that role (e.g. a position
                // whose access role is Owner). user_roles is keyed on user + role, so adding it again
                // would fail the whole finalize; keep the row you have.
                if (accessTemplate is { IsActive: true } && (!accessTemplate.RequiresApproval || selfAuthorizedBypass)
                    && !(isSelf && await _userRoleRepository.ExistsAsync(user.Id, accessTemplate.RoleId, txnCt)))
                {
                    var userRole = OnboardingFinalizeFactory.NewPositionUserRole(
                        draft, user.Id, accessTemplate.RoleId, accessTemplate.Id, actingUserId, _clock.UtcNow);
                    await _userRoleRepository.AddAsync(userRole, txnCt);
                }

                if (!isSelf)
                {
                    var rawToken = _tokenGenerator.GenerateUrlSafeOpaqueToken();
                    var tokenHash = InvitationTokenHasher.Hash(rawToken);
                    var expiresAt = _clock.UtcNow.AddHours(OnboardingFinalizeFactory.InvitationValidityHours);

                    var invitation = OnboardingFinalizeFactory.NewInvitation(
                        draft, user.Id, employeeId, reservedAssignmentId, tokenHash, expiresAt, actingUserId, _clock.UtcNow);
                    await _invitationTokenRepository.AddAsync(invitation, txnCt);

                    var tenant = await _tenantRepository.GetByIdAsync(draft.TenantId, txnCt);
                    await _outboxWriter.EnqueueAsync(
                        OutboxMessageTypes.EmployeeOnboardingInviteEmail,
                        OnboardingFinalizeFactory.NewInviteEmailPayload(draft, employeeId, invitation.Id, rawToken, expiresAt, tenant?.Slug),
                        draft.TenantId,
                        txnCt);
                }

                OnboardingFinalizeFactory.MarkFinalized(draft, _clock.UtcNow);

                await _draftRepository.SaveChangesAsync(txnCt);
                return true;
            }, ct);
        }
        catch (PositionAtCapacityException)
        {
            return Result<FinalizeOnboardingDraftResponse>.Conflict("This position has reached its capacity.");
        }
        catch (ChecklistWorkTaskProvisioningException ex)
        {
            return Result<FinalizeOnboardingDraftResponse>.Failure(ex.Message, ex.StatusCode);
        }
        catch (ConcurrencyConflictException)
        {
            return Result<FinalizeOnboardingDraftResponse>.Conflict(
                "This draft was just updated by someone else. Please refresh and try again.");
        }
        catch (UniqueConstraintConflictException)
        {
            return Result<FinalizeOnboardingDraftResponse>.Conflict(
                "This request conflicts with an existing record (e.g. a duplicate email, employee number, or a request already submitted). Please refresh and try again.");
        }

        if (draft.AvatarFileId is Guid draftAvatarId && _wizardLookups is not null)
            await TryLinkDraftAvatarAsync(draft.TenantId, employeeId, draftAvatarId, ct);

        // Spec §4.2: the employee is committed, so if this user holds the Owner role the Office
        // project can now be created (or re-led) owner-led. Best-effort: never fails onboarding.
        if (_officeReconciler is not null)
            await _officeReconciler.TryReconcileAsync(draft.TenantId, ct);

        var workTasksCommitted = !isSelf
            || (_workTaskProvisioner is not null && checklistTasks.Count > 0
                && await TryProvisionSelfChecklistWorkTasksAsync(draft, employee, checklistTasks, actingUserId, ct));

        // Template attachments are copied only now that the Work tasks are committed.
        if (_workTaskProvisioner is not null && checklistTasks.Count > 0 && workTasksCommitted)
            await _workTaskProvisioner.CopyTemplateAttachmentsAsync(draft.TenantId, checklistTasks, actingUserId, ct);

        return Result<FinalizeOnboardingDraftResponse>.Success(new FinalizeOnboardingDraftResponse(
            draft.Id, employeeId, draft.Status, draft.DraftReason,
            InvitationQueued: !isSelf, PositionApprovalPending: false, ChecklistTasksCreated: tasksCreated > 0,
            MessageKey: isSelf ? "onboarding.finalize.self_employee_created" : "onboarding.finalize.invitation_sent"));
    }

    private async Task<bool> IsActiveEmployeeInLegalEntityAsync(
        Guid tenantId, Guid legalEntityId, Guid employeeId, CancellationToken ct)
    {
        var employee = await _employeeRepository.GetByIdAsync(tenantId, employeeId, ct);
        if (employee is null || employee.LegalEntityId != legalEntityId)
            return false;
        return await _positionAssignmentRepository.GetActivePrimaryAsync(tenantId, employeeId, ct) is not null;
    }

    /// <summary>Adding yourself with an onboarding checklist: now that your employee record is committed,
    /// puts your checklist tasks into the Office project as Work tasks, in their own transaction.
    /// Best effort, like the photo: the employee and checklist are already committed, so a failure
    /// leaves the checklist tasks without Work tasks rather than undoing the onboarding.</summary>
    private async Task<bool> TryProvisionSelfChecklistWorkTasksAsync(
        OnboardingDraftEntity draft, ONEVO.Domain.Features.CoreHr.Entities.Employee employee,
        IReadOnlyList<EmployeeChecklistTask> checklistTasks, Guid actingUserId, CancellationToken ct)
    {
        try
        {
            var targetDate = checklistTasks.Max(task => task.DueDate);
            var office = await _workTaskProvisioner!.EnsureOfficeProjectAsync(
                draft.TenantId, draft.LegalEntityId, actingUserId, targetDate, ct);
            if (!office.IsSuccess)
                return false;

            await _unitOfWork.ExecuteInTransactionAsync(async txnCt =>
            {
                var provisioned = await _workTaskProvisioner.ProvisionAsync(
                    office.Value!, employee, checklistTasks, actingUserId, txnCt);
                if (!provisioned.IsSuccess)
                    throw new ChecklistWorkTaskProvisioningException(
                        provisioned.Error!, provisioned.StatusCode ?? 400);
                await _draftRepository.SaveChangesAsync(txnCt);
                return true;
            }, ct);
            return true;
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            // Nothing from the failed attempt may be saved later, and no checklist task points at
            // a Work task that was rolled back.
            _unitOfWork.ClearTracking();
            foreach (var checklistTask in checklistTasks)
                checklistTask.WorkTaskId = null;
            return false;
        }
    }

    private async Task TryLinkDraftAvatarAsync(Guid tenantId, Guid employeeId, Guid fileId, CancellationToken ct)
    {
        try
        {
            await _wizardLookups!.LinkDraftAvatarAsync(tenantId, employeeId, fileId, ct);
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            // Best effort - the employee and invite are already committed; a missing photo is
            // recoverable from their profile, an un-onboarded employee is not.
        }
    }

    /// <summary>Thrown inside <see cref="IUnitOfWork.ExecuteInTransactionAsync{TResult}"/> so the
    /// whole transaction (including the already-flushed employee/user) rolls back when the
    /// position has no free capacity.</summary>
    private sealed class PositionAtCapacityException : Exception;

    private sealed class ChecklistWorkTaskProvisioningException(string message, int statusCode) : Exception(message)
    {
        public int StatusCode { get; } = statusCode;
    }

    /// <summary>Saves all changes staged on the shared DbContext in one transaction. Returns
    /// null on success, or a Result to return immediately on a concurrency/uniqueness
    /// conflict.</summary>
    private async Task<Result<FinalizeOnboardingDraftResponse>?> PersistChangesAsync(CancellationToken ct)
    {
        try
        {
            await _draftRepository.SaveChangesAsync(ct);
            return null;
        }
        catch (ConcurrencyConflictException)
        {
            return Result<FinalizeOnboardingDraftResponse>.Conflict(
                "This draft was just updated by someone else. Please refresh and try again.");
        }
        catch (UniqueConstraintConflictException)
        {
            return Result<FinalizeOnboardingDraftResponse>.Conflict(
                "This request conflicts with an existing record (e.g. a duplicate email, employee number, or a request already submitted). Please refresh and try again.");
        }
    }

    private static DateTimeOffset ToUtcMidnight(DateOnly date) => new(date.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);

    private static bool IsValidEmail(string email)
    {
        try
        {
            _ = new System.Net.Mail.MailAddress(email);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }
}

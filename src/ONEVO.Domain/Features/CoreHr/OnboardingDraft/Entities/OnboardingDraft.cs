using ONEVO.Domain.Common;

namespace ONEVO.Domain.Features.CoreHr.Entities;

public class OnboardingDraft : BaseEntity
{
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public string WorkEmail { get; set; } = string.Empty;
    public Guid LegalEntityId { get; set; }
    public Guid? DepartmentId { get; set; }
    public Guid? PositionId { get; set; }
    public Guid? ReportsToEmployeeId { get; set; }
    public string EmploymentType { get; set; } = string.Empty;
    public DateOnly? StartDate { get; set; }
    public string? EmployeeNumber { get; set; }

    public Guid? WorkModeId { get; set; }

    // Per-employee clock-in evidence overrides chosen in the wizard's Work setup step. Null =
    // inherit from the work mode / monitoring policy chain. Copied into an
    // employee row in monitoring_settings on finalize, so they only ever affect this employee.
    public bool? PhotoRequiredOverride { get; set; }
    public bool? LocationCaptureOverride { get; set; }

    // Profile photo picked on the wizard's Identity step: an uploaded-but-unlinked
    // employee_avatar file. Linked to the employee as their avatar once finalize creates them.
    public Guid? AvatarFileId { get; set; }

    // No enforced FK: checklist_templates does not exist in this codebase yet. Same limitation.
    public Guid? SelectedTemplateId { get; set; }
    public string? EditedTasksJson { get; set; }

    /// <summary>Extra profile details a bulk import supplied (phone, birth date, address, bank account, emergency
    /// contact), as encrypted JSON. Written to the employee when the draft is finalized or its position is approved.</summary>
    public string? ImportedProfileEncrypted { get; set; }

    public string Status { get; set; } = OnboardingDraftStatus.Draft;
    public string? DraftReason { get; set; }
    public string LastSavedStep { get; set; } = OnboardingWizardStep.EmployeeDetails;
    public Guid StartedById { get; set; }
    public DateTimeOffset? FinalizedAt { get; set; }
}

public static class OnboardingDraftStatus
{
    public const string Draft = "draft";
    public const string WaitingForSeat = "waiting_for_seat";
    public const string WaitingForPositionApproval = "waiting_for_position_approval";
    public const string Cancelled = "cancelled";
    public const string Finalized = "finalized";
}

public static class OnboardingDraftReason
{
    public const string SavedManually = "saved_manually";
    public const string SeatConfigurationRequired = "seat_configuration_required";
    public const string WaitingForSeat = "waiting_for_seat";
    public const string WaitingForPositionApproval = "waiting_for_position_approval";
    public const string InvitationSent = "invitation_sent";

    /// <summary>Set by RejectAccessGrantRequestCommandHandler when a pending position-access
    /// approval is rejected. Pairs with Status = Draft: the draft becomes editable/retriable
    /// again (the userflow doc's "Starter can edit draft, cancel draft, or request again"),
    /// rather than staying permanently stuck in WaitingForPositionApproval.</summary>
    public const string PositionApprovalRejected = "position_approval_rejected";
}

public static class OnboardingWizardStep
{
    public const string EmployeeDetails = "employee_details";
    public const string ChecklistTemplate = "checklist_template";
    public const string ChecklistReview = "checklist_review";
    public const string ReviewAndSubmit = "review_and_submit";
}

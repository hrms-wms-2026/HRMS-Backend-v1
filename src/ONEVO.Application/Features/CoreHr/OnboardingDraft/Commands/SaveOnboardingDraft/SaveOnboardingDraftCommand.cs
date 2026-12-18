using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Features.CoreHr.OnboardingDrafts.DTOs.Responses;

namespace ONEVO.Application.Features.CoreHr.OnboardingDrafts.Commands.SaveOnboardingDraft;

public record SaveOnboardingDraftCommand(
    Guid? DraftId,
    string? FirstName,
    string? LastName,
    string? WorkEmail,
    Guid LegalEntityId,
    Guid? DepartmentId,
    Guid? PositionId,
    string? EmploymentType,
    DateOnly? StartDate,
    string? EmployeeNumber,
    Guid? WorkModeId,
    Guid? SelectedTemplateId,
    string? EditedTasksJson,
    string LastSavedStep,
    string? IfMatchVersion,
    Guid? ReportsToEmployeeId,
    bool? PhotoRequiredOverride = null,
    bool? LocationCaptureOverride = null,
    Guid? AvatarFileId = null,
    // Bulk onboarding only: the reporting manager is named but has no active seat yet (another row of
    // the same file, or still invited), so it is set on the draft when the batch is finalized.
    bool ReportingManagerSetAtFinalize = false) : IRequest<Result<OnboardingDraftResponse>>;

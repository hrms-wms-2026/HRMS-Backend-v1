namespace ONEVO.Application.Features.CoreHr.Onboarding.RepositoryInterfaces;

/// <summary>
/// Read model for Settings → Reports → Onboarding &amp; offboarding progress. Returns every checklist task of the legal
/// entity's employees (any employment status), so callers must apply their own visibility rule before showing a row.
/// </summary>
public interface IChecklistProgressReadRepository
{
    /// <summary>
    /// Checklist tasks of employees in the legal entity, with each task's effective state as the employee Overview card
    /// reads it: a task linked to a work task is done when that task's status marks tasks complete or its progress is
    /// 100%; otherwise when the checklist row is completed. Bypassed comes from the checklist row. Offboarding tasks
    /// whose offboarding record is cancelled are left out.
    /// </summary>
    Task<IReadOnlyList<ChecklistProgressTask>> ListAsync(Guid tenantId, Guid legalEntityId, CancellationToken ct = default);
}

/// <summary>
/// One checklist task. OffboardingRecordId groups an offboarding checklist (null for onboarding and for older
/// offboarding tasks made before records existed); OffboardingStartedAt and LastWorkingDate come from that record.
/// </summary>
public sealed record ChecklistProgressTask(
    Guid EmployeeId,
    string EmployeeNumber,
    string Name,
    Guid? DepartmentId,
    string? Department,
    DateOnly HireDate,
    string LifecycleType,
    Guid? OffboardingRecordId,
    DateTimeOffset? OffboardingStartedAt,
    DateOnly? LastWorkingDate,
    string Title,
    int? Sequence,
    DateOnly DueDate,
    bool IsCompleted,
    bool IsBypassed);

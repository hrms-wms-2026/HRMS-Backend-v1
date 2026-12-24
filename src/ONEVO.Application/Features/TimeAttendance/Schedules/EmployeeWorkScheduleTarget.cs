using ONEVO.Application.Common.Models;
using ONEVO.Application.Features.OrgStructure.RepositoryInterfaces;
using ONEVO.Application.Features.TimeAttendance.Services;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Domain.Features.OrgStructure.Entities;
using ONEVO.Domain.Features.TimeAttendance.Entities;
using CommonEmployees = ONEVO.Application.Common.RepositoryInterfaces.IEmployeeRepository;

namespace ONEVO.Application.Features.TimeAttendance.Schedules;

/// <summary>The employee a work schedule request is about, their legal entity, and the legal-entity-local
/// "today" every date rule is measured against.</summary>
internal sealed record EmployeeWorkScheduleTarget(Employee Employee, LegalEntity LegalEntity, DateOnly Today)
{
    public const string NotificationTemplate = "employee_work_schedule_changed";
    public const string RelatedEntityType = "employee_work_schedule";

    public const string EmployeeNotFound = "Employee not found.";
    public const string VersionNotFound = "Work schedule change not found.";
    public const string NoLegalEntity = "This employee has no legal entity, so a work schedule can't be set.";
    public const string StartDateInPast = "The start date must be today or later.";
    public const string DuplicateDate = "There is already a change on this date.";
    public const string AlreadyStartedEdit = "This change has already started and can't be edited.";
    public const string AlreadyStartedDelete = "This change has already started and can't be deleted.";

    public static async Task<Result<EmployeeWorkScheduleTarget>> LoadAsync(
        CommonEmployees employees,
        ILegalEntityRepository legalEntities,
        DateTimeOffset utcNow,
        Guid tenantId,
        Guid employeeId,
        CancellationToken ct)
    {
        var employee = await employees.GetByIdAsync(tenantId, employeeId, ct);
        if (employee is null)
            return Result<EmployeeWorkScheduleTarget>.NotFound(EmployeeNotFound);

        if (employee.LegalEntityId is not Guid legalEntityId)
            return Result<EmployeeWorkScheduleTarget>.UnprocessableEntity(NoLegalEntity);

        var legalEntity = await legalEntities.GetByIdForTenantAsync(tenantId, legalEntityId, ct);
        if (legalEntity is null)
            return Result<EmployeeWorkScheduleTarget>.UnprocessableEntity(NoLegalEntity);

        var today = AttendanceScheduleResolver.Resolve(legalEntity, utcNow).WorkDate;
        return Result<EmployeeWorkScheduleTarget>.Success(new EmployeeWorkScheduleTarget(employee, legalEntity, today));
    }

    /// <summary>Copies the request onto the row; a "company default" change keeps no hours of its own. The profile card sets
    /// hours, never a shift, so a row that pointed to a shift stops doing so.</summary>
    public static void Apply(EmployeeWorkSchedule row, IEmployeeWorkScheduleInput input)
    {
        row.EffectiveFrom = input.EffectiveFrom;
        row.UsesCompanyDefault = input.UsesCompanyDefault;
        row.ShiftId = null;
        row.Start = input.UsesCompanyDefault ? null : input.Start;
        row.End = input.UsesCompanyDefault ? null : input.End;
        row.BreakMinutes = input.UsesCompanyDefault ? null : input.BreakMinutes;
        row.WorkingDays = input.UsesCompanyDefault
            ? "[]"
            : "[" + string.Join(",", (input.WorkingDays ?? []).Distinct().Order()) + "]";
    }

    public static IReadOnlyDictionary<string, string> Placeholders(EmployeeWorkSchedule row) => new Dictionary<string, string>
    {
        ["effectiveFrom"] = row.EffectiveFrom.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
        ["schedule"] = EmployeeWorkScheduleText.Describe(row),
    };
}

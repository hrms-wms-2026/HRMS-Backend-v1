using ONEVO.Domain.Common;

namespace ONEVO.Domain.Features.TimeAttendance.Entities;

/// <summary>
/// One line of an employee's shift history: what they had, what they got, for which dates, who changed it and when.
/// Before and After are stored as text, so renaming a shift or replacing a plan never rewrites history. Never updated.
/// </summary>
public sealed class ShiftAssignmentChange : ITenantOwnedEntity
{
    public const string KindRegular = "regular";
    public const string KindTemporary = "temporary";
    public const string KindDay = "day";
    public const string KindTimes = "times";

    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid EmployeeId { get; set; }
    public string Kind { get; set; } = KindRegular;
    public string Before { get; set; } = string.Empty;
    public string After { get; set; } = string.Empty;
    public DateOnly StartsOn { get; set; }

    /// <summary>Null means no end date.</summary>
    public DateOnly? EndsOn { get; set; }

    /// <summary>Extra detail such as the working days and what the person returns to.</summary>
    public string? Details { get; set; }

    public Guid ChangedByUserId { get; set; }
    public DateTimeOffset ChangedAt { get; set; }
}

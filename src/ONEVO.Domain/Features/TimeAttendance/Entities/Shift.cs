using ONEVO.Domain.Common;

namespace ONEVO.Domain.Features.TimeAttendance.Entities;

/// <summary>
/// A named shift of one legal entity ("Morning"). Its hours live in <see cref="ShiftTime"/> rows so a change of
/// hours starts on a date and never touches earlier days. An inactive shift stays on the assignments that use it
/// but can't be newly assigned.
/// </summary>
public sealed class Shift : ITenantOwnedEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid LegalEntityId { get; set; }
    public string Name { get; set; } = string.Empty;

    /// <summary>One of <see cref="ShiftColours"/>; the web app maps it to a theme colour.</summary>
    public string Colour { get; set; } = ShiftColours.Blue;

    public bool IsActive { get; set; } = true;
    public Guid CreatedByUserId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
}

public static class ShiftColours
{
    public const string Blue = "blue";

    public static IReadOnlyList<string> All { get; } = [Blue, "purple", "green", "amber", "red", "slate"];
}

using ONEVO.Domain.Common;

namespace ONEVO.Domain.Features.WorkManagement.CalendarEvents.Entities;

/// <summary>Links an Event to a whole module. TenantId is copied from the calendar_events row (SEC-00 finding 2).</summary>
public class CalendarEventObjective : ITenantOwnedEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid CalendarEventId { get; set; }
    public Guid ObjectiveId { get; set; }
    public DateTimeOffset AddedAt { get; set; } = DateTimeOffset.UtcNow;
}

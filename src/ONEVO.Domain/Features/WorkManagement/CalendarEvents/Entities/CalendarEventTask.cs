using ONEVO.Domain.Common;

namespace ONEVO.Domain.Features.WorkManagement.CalendarEvents.Entities;

/// <summary>Links an Event to a single Task (spec §4). Sits alongside CalendarEventObjective
/// (whole-module, live). TenantId is copied from the calendar_events row (SEC-00 finding 2).</summary>
public class CalendarEventTask : ITenantOwnedEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid CalendarEventId { get; set; }
    public Guid TaskId { get; set; }
    public DateTimeOffset AddedAt { get; set; } = DateTimeOffset.UtcNow;
}

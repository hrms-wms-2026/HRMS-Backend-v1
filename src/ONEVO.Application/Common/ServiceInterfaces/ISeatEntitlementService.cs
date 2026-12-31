namespace ONEVO.Application.Common.ServiceInterfaces;

public enum SeatDecisionStatus
{
    /// <summary>A purchased-seat count exists, capacity was computed, and a seat is available.</summary>
    Approved,

    /// <summary>A purchased-seat count exists and capacity was computed, but no seat remains
    /// and tenant billing policy does not permit overage.</summary>
    Blocked,

    /// <summary>No authoritative purchased-seat source exists on this tenant's subscription,
    /// so seat availability cannot be computed. Never inferred from CompanySizeRange or any
    /// other proxy. The draft-save handler persists Draft with SeatConfigurationRequired;
    /// finalization remains blocked until billing provides an authoritative policy.</summary>
    Undetermined,
}

public record SeatDecision(
    SeatDecisionStatus Status,
    int? PurchasedSeats,
    int ActiveEmployeeCount,
    int PendingReservedSeats,
    int? AvailableSeats,
    bool OverageAllowed,
    bool RequestSeatIncreaseAvailable,
    string Reason);

/// <param name="UsedSeats">Employees using a seat, the same number as SeatDecision.ActiveEmployeeCount.</param>
/// <param name="IncludedSeats">Null when the tenant has no seat number yet.</param>
public record SeatUsage(int UsedSeats, int? IncludedSeats);

public interface ISeatEntitlementService
{
    Task<SeatDecision> EvaluateAsync(Guid tenantId, CancellationToken ct = default);

    /// <summary>Seat usage for a page of tenants, with one entry per given id. The number of queries does
    /// not depend on the number of tenants.</summary>
    Task<IReadOnlyDictionary<Guid, SeatUsage>> GetUsageAsync(
        IReadOnlyCollection<Guid> tenantIds, CancellationToken ct = default);
}

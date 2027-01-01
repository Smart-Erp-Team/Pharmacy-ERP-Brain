namespace PharmacyERP.Domain.Enums;

/// <summary>
/// Per-operation delivery outcome returned in a sync batch ingestion response (Blueprint §4.4, §8.9.11).
/// Includes <see cref="ALREADY_APPLIED"/> for idempotent duplicate deliveries without mutating persisted state.
/// </summary>
public enum SyncDeliveryOutcome
{
    APPLIED = 1,
    ALREADY_APPLIED = 2,
    CONFLICT = 3,
    FAILED = 4,
    DISCARDED = 5,
    PARKED = 6
}

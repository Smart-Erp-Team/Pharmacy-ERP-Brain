namespace PharmacyERP.Domain.Enums;

/// <summary>
/// Post-discard reconciliation lifecycle status for a quarantined sync operation
/// (<c>integration."SYNC_CONFLICT_RECONCILIATION"</c>).
/// Serialized as exact case-sensitive string names in JSON and PostgreSQL CHECK constraints.
/// </summary>
public enum SyncReconciliationStatus
{
    PENDING_REVIEW = 1,
    RESOLVED_ADJUSTED = 2,
    RESOLVED_NO_ACTION = 3
}

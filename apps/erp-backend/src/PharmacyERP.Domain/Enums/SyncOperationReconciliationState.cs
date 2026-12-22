namespace PharmacyERP.Domain.Enums;

/// <summary>
/// Reconciliation projection reported per sync inbox operation in <c>GET /api/v1/sync/conflicts</c>.
/// </summary>
public enum SyncOperationReconciliationState
{
    NONE = 1,
    PENDING_REVIEW = 2,
    RESOLVED_ADJUSTED = 3,
    RESOLVED_NO_ACTION = 4
}

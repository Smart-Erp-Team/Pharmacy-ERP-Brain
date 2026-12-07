namespace PharmacyERP.Domain.Enums;

/// <summary>
/// Closed set of branch-to-cloud sync operation types defined by Blueprint §8.9.11
/// and extended for Stage 2 deferred sales return refund settlement.
/// Stage 2 sync handlers strictly accept values 1..3 and 7
/// (<see cref="COMPLETE_SALES_ORDER"/>, <see cref="POST_SALES_RETURN"/>,
/// <see cref="POST_INVENTORY_ADJUSTMENT"/>, and <see cref="SETTLE_SALES_RETURN_REFUND"/>).
/// </summary>
public enum SyncOperationType
{
    COMPLETE_SALES_ORDER = 1,
    POST_SALES_RETURN = 2,
    POST_INVENTORY_ADJUSTMENT = 3,
    RECEIVE_PURCHASE_ORDER = 4,
    CANCEL_REMAINING_PURCHASE_ORDER = 5,
    POST_VENDOR_RETURN = 6,
    SETTLE_SALES_RETURN_REFUND = 7
}

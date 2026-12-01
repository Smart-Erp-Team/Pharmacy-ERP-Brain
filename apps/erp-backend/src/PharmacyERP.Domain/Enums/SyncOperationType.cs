namespace PharmacyERP.Domain.Enums;

/// <summary>
/// Closed set of branch-to-cloud sync operation types defined by Blueprint §8.9.11.
/// Declares the complete closed PostgreSQL CHECK constraint vocabulary upfront so Stage 3
/// requires no CHECK constraint drop/recreate; Stage 2 sync handlers strictly accept values 1..3
/// (<see cref="COMPLETE_SALES_ORDER"/>, <see cref="POST_SALES_RETURN"/>, <see cref="POST_INVENTORY_ADJUSTMENT"/>).
/// </summary>
public enum SyncOperationType
{
    COMPLETE_SALES_ORDER = 1,
    POST_SALES_RETURN = 2,
    POST_INVENTORY_ADJUSTMENT = 3,
    RECEIVE_PURCHASE_ORDER = 4,
    CANCEL_REMAINING_PURCHASE_ORDER = 5,
    POST_VENDOR_RETURN = 6
}

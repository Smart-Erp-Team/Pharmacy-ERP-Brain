namespace PharmacyERP.Application.Features.Sync.Repositories.Interfaces;

/// <summary>
/// Focused persistence boundary for applying exact BranchLocal-originated purchasing facts
/// (<c>PURCHASE_ORDER</c> receipt/closure progress and <c>VENDOR_RETURN</c>) in Cloud during
/// offline sync replay. Repositories never call <c>SaveChangesAsync</c>;
/// <see cref="IUnitOfWork"/> owns transaction commits and rollbacks.
/// </summary>
public interface ISyncPurchasingFactRepository
{
    /// <summary>
    /// Loads and row-locks (<c>SELECT ... FOR UPDATE</c> on relational providers) the target
    /// <see cref="PurchaseOrder"/> and its <see cref="PurchaseOrderLine"/>s in ascending
    /// <c>po_line_id</c> order within (<paramref name="organizationId"/>, <paramref name="branchId"/>).
    /// </summary>
    Task<PurchaseOrder?> GetPurchaseOrderWithLinesForUpdateAsync(
        Guid organizationId,
        Guid branchId,
        Guid purchaseOrderId,
        CancellationToken ct = default);

    /// <summary>
    /// Stages a posted <see cref="VendorReturn"/> (with its <see cref="VendorReturnLine"/>s) for insertion.
    /// </summary>
    Task AddVendorReturnAsync(VendorReturn vendorReturn, CancellationToken ct = default);
}

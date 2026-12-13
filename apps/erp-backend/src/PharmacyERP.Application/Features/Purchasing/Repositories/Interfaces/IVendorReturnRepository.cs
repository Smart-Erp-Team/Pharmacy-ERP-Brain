using PharmacyERP.Application.Features.Purchasing.DTOs;

namespace PharmacyERP.Application.Features.Purchasing.Repositories.Interfaces;

/// <summary>
/// Read projection describing the owning purchase order header and product/received baseline
/// for a <see cref="PurchaseOrderLine"/> referenced by a vendor return.
/// </summary>
public sealed record PurchaseOrderLineReturnContext(
    Guid PoLineId,
    Guid PurchaseOrderId,
    Guid SupplierId,
    Guid BranchId,
    Guid ProductId,
    decimal ReceivedQtyBase);

/// <summary>
/// Cumulative received vs. already-returned base quantities for a single
/// <c>(PoLineId, BatchId, LocationId)</c> tuple in a branch.
/// </summary>
public sealed record TupleReturnEligibilityFact(
    decimal ReceivedQtyBase,
    decimal ReturnedQtyBase)
{
    /// <summary>
    /// Remaining base quantity eligible for vendor return on this tuple, clamped at zero.
    /// </summary>
    public decimal ReturnableQtyBase => Math.Max(0m, ReceivedQtyBase - ReturnedQtyBase);
}

/// <summary>
/// Repository for Stage 3 vendor return commands and queries, supporting <c>FOR UPDATE</c> aggregate
/// locking, tuple-level return eligibility calculations, read projections preserving deactivated
/// master data, and unique return/ledger number generation.
/// </summary>
public interface IVendorReturnRepository
{
    /// <summary>
    /// Loads a <see cref="VendorReturn"/> aggregate with its <see cref="VendorReturn.Lines"/>
    /// ordered by <see cref="VendorReturnLine.VendorReturnLineId"/> and locked for update within
    /// the active database transaction.
    /// </summary>
    Task<VendorReturn?> GetByIdForUpdateAsync(
        Guid organizationId,
        Guid vendorReturnId,
        CancellationToken ct = default);

    /// <summary>
    /// Loads a full <see cref="VendorReturnDto"/> projection including lines, historical master names
    /// (preserving deactivated records), and any linked <c>POSTED</c> <c>VENDOR_RETURN_OUT</c> ledger transaction.
    /// </summary>
    Task<VendorReturnDto?> GetByIdWithDetailsAsync(
        Guid organizationId,
        Guid vendorReturnId,
        CancellationToken ct = default);

    /// <summary>
    /// Returns a paginated list of <see cref="VendorReturnSummaryDto"/> rows filtered by branch scope,
    /// query filters, and inclusive UTC date bounds, ordered newest-first.
    /// </summary>
    Task<PagedResult<VendorReturnSummaryDto>> GetPagedAsync(
        Guid organizationId,
        VendorReturnQueryFilter filter,
        IReadOnlyCollection<Guid>? allowedBranchIds,
        CancellationToken ct = default);

    /// <summary>
    /// Batch-fetches parent PO and product context for the requested purchase order line identifiers.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, PurchaseOrderLineReturnContext>> GetPurchaseOrderLineReturnContextAsync(
        Guid organizationId,
        IReadOnlyCollection<Guid> poLineIds,
        CancellationToken ct = default);

    /// <summary>
    /// Acquires <c>SELECT ... FOR UPDATE</c> row locks on the specified <see cref="PurchaseOrderLine"/> rows
    /// in ascending <see cref="PurchaseOrderLine.PoLineId"/> order to serialize concurrent vendor return posts
    /// on the same PO lines before checking cumulative return eligibility.
    /// </summary>
    Task LockPurchaseOrderLinesForUpdateAsync(
        Guid organizationId,
        IReadOnlyCollection<Guid> poLineIds,
        CancellationToken ct = default);

    /// <summary>
    /// Computes cumulative <c>POSTED</c> <c>PURCHASE_RECEIPT</c> and <c>POSTED</c> vendor-return base quantities
    /// strictly for each requested <c>(PoLineId, BatchId, LocationId)</c> tuple within the branch.
    /// </summary>
    Task<IReadOnlyDictionary<(Guid PoLineId, Guid BatchId, Guid LocationId), TupleReturnEligibilityFact>> GetCumulativeReceivedAndReturnedByTupleAsync(
        Guid organizationId,
        Guid branchId,
        IReadOnlyCollection<(Guid PoLineId, Guid BatchId, Guid LocationId)> keys,
        CancellationToken ct = default);

    /// <summary>
    /// Generates a unique branch-scoped vendor return document number formatted as
    /// <c>VR-YYYYMMDD-&lt;8hex&gt;</c> (falling back to 12 hex characters if collisions occur).
    /// </summary>
    Task<string> GenerateNextReturnNoAsync(
        Guid organizationId,
        Guid branchId,
        DateOnly businessDate,
        CancellationToken ct = default);

    /// <summary>
    /// Generates a unique branch-scoped outbound vendor return ledger transaction number formatted as
    /// <c>VRO-YYYYMMDD-&lt;8hex&gt;</c> (falling back to 12 hex characters if collisions occur).
    /// </summary>
    Task<string> GenerateNextReturnTxnNoAsync(
        Guid organizationId,
        Guid branchId,
        DateOnly businessDate,
        CancellationToken ct = default);

    /// <summary>
    /// Checks whether a supplier exists within the specified organization (including deactivated suppliers).
    /// </summary>
    Task<bool> SupplierExistsAsync(
        Guid organizationId,
        Guid supplierId,
        CancellationToken ct = default);

    /// <summary>
    /// Stages a new <see cref="VendorReturn"/> aggregate in the active unit of work without committing.
    /// </summary>
    Task AddAsync(VendorReturn vendorReturn, CancellationToken ct = default);

    /// <summary>
    /// Marks existing <see cref="VendorReturnLine"/> entities for deletion in the active unit of work
    /// prior to replacing lines on a <see cref="VendorReturnStatus.DRAFT"/> vendor return.
    /// </summary>
    void RemoveLines(IEnumerable<VendorReturnLine> lines);
}

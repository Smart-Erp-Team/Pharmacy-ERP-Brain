namespace PharmacyERP.Application.Features.Purchasing.Repositories.Interfaces;

/// <summary>
/// Transactional write-path repository for Stage 3 purchase receiving, acquiring pessimistic
/// <c>FOR UPDATE</c> row locks on <see cref="PurchaseOrder"/> and its lines, and generating unique
/// branch-scoped receipt ledger transaction numbers.
/// </summary>
public interface IPurchaseReceivingRepository
{
    /// <summary>
    /// Loads a <see cref="PurchaseOrder"/> aggregate with all <see cref="PurchaseOrder.Lines"/>
    /// ordered deterministically by <see cref="PurchaseOrderLine.PoLineId"/> and locked for update
    /// within the active database transaction.
    /// </summary>
    Task<PurchaseOrder?> GetPurchaseOrderWithLinesForUpdateAsync(
        Guid organizationId,
        Guid purchaseOrderId,
        CancellationToken ct = default);

    /// <summary>
    /// Generates a unique branch-scoped receipt transaction number formatted as
    /// <c>RCP-YYYYMMDD-&lt;8hex&gt;</c> (falling back to 12 hex characters if collisions occur).
    /// </summary>
    Task<string> GenerateNextReceiptTxnNoAsync(
        Guid organizationId,
        Guid branchId,
        DateOnly businessDate,
        CancellationToken ct = default);
}

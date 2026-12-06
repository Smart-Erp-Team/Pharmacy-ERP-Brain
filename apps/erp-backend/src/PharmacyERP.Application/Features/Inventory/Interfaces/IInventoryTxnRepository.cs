namespace PharmacyERP.Application.Features.Inventory.Interfaces;

public interface IInventoryTxnRepository
{
    Task<InventoryTxn?> GetByIdWithLinesAsync(Guid organizationId, Guid branchId, Guid inventoryTxnId, CancellationToken ct = default);
    Task<InventoryTxn?> GetByIdForUpdateWithLinesAsync(Guid organizationId, Guid branchId, Guid inventoryTxnId, CancellationToken ct = default)
        => GetByIdWithLinesAsync(organizationId, branchId, inventoryTxnId, ct);
    Task<bool> HasPostedReversalAsync(Guid organizationId, Guid branchId, Guid originalInventoryTxnId, CancellationToken ct = default);
    Task<bool> HasLedgerHistoryAsync(Guid organizationId, Guid locationId, Guid batchId, CancellationToken ct = default);
    Task<IReadOnlySet<(Guid LocationId, Guid BatchId)>> GetBalanceKeysWithLedgerHistoryAsync(
        Guid organizationId,
        Guid branchId,
        IReadOnlyCollection<(Guid LocationId, Guid BatchId)> balanceKeys,
        CancellationToken ct = default)
        => Task.FromResult<IReadOnlySet<(Guid LocationId, Guid BatchId)>>(new HashSet<(Guid LocationId, Guid BatchId)>());
    Task<PagedResult<InventoryTxn>> GetPagedAsync(Guid organizationId, Guid branchId, InventoryTransactionType? type, Guid? productId, DateTimeOffset? fromDate, DateTimeOffset? toDate, int page, int pageSize, CancellationToken ct = default);
    Task AddAsync(InventoryTxn txn, CancellationToken ct = default);
}
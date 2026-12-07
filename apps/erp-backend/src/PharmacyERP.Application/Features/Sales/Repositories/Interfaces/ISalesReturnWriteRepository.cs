namespace PharmacyERP.Application.Features.Sales.Repositories.Interfaces;

/// <summary>
/// Fact record representing an original posted <c>SALE_ISSUE</c> inventory ledger allocation
/// for a specific <see cref="SalesOrderLine"/>, location, and batch.
/// </summary>
public sealed record SoldAllocationFact(
    Guid SourceOrderLineId,
    Guid ProductId,
    Guid LocationId,
    Guid BatchId,
    decimal SoldQtyBase,
    decimal UnitCostBase);

/// <summary>
/// Employee and linked user-account snapshot used to evaluate manager/supervisor approval
/// eligibility and branch access during sales return processing.
/// </summary>
public sealed record ApproverCandidate(
    Guid EmployeeId,
    Guid UserId,
    UserRole Role,
    BranchScope BranchScope,
    bool IsEmployeeActive,
    bool IsUserActive,
    IReadOnlySet<Guid> AssignedBranchIds);

/// <summary>
/// Transactional write-path repository for Stage 2 sales returns and refunds, locking the target
/// <see cref="SalesInvoice"/> and reading original sale allocations, prior posted returns,
/// approver eligibility, and branch return destination locations.
/// </summary>
public interface ISalesReturnWriteRepository
{
    /// <summary>
    /// Acquires a pessimistic <c>FOR UPDATE</c> row lock on the target <see cref="SalesInvoice"/>
    /// (on relational providers) and loads its tracked <see cref="SalesInvoiceLine"/> collection
    /// in deterministic <c>InvoiceLineId</c> order.
    /// </summary>
    Task<SalesInvoice?> GetInvoiceForReturnUpdateAsync(
        Guid organizationId,
        Guid invoiceId,
        CancellationToken ct = default);

    /// <summary>
    /// Returns posted <c>SALE_ISSUE</c> ledger allocations for the specified <paramref name="salesOrderId"/>
    /// and <paramref name="sourceOrderLineIds"/> ordered deterministically by <c>InventoryTxnLineId</c>.
    /// </summary>
    Task<IReadOnlyList<SoldAllocationFact>> GetOriginalSaleAllocationsAsync(
        Guid organizationId,
        Guid branchId,
        Guid salesOrderId,
        IReadOnlyCollection<Guid> sourceOrderLineIds,
        CancellationToken ct = default);

    /// <summary>
    /// Aggregates already-returned base quantities from <c>POSTED</c> sales returns grouped by
    /// <c>(InvoiceLineId, BatchId)</c> for the target invoice.
    /// </summary>
    Task<IReadOnlyDictionary<(Guid InvoiceLineId, Guid BatchId), decimal>> GetAlreadyReturnedQtyByInvoiceLineAndBatchAsync(
        Guid organizationId,
        Guid invoiceId,
        CancellationToken ct = default);

    /// <summary>
    /// Aggregates already-returned base quantities and refunded monetary totals from <c>POSTED</c>
    /// sales returns grouped by <c>InvoiceLineId</c> for the target invoice.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, (decimal ReturnedQtyBase, decimal RefundedAmount)>> GetAlreadyReturnedTotalsByInvoiceLineAsync(
        Guid organizationId,
        Guid invoiceId,
        CancellationToken ct = default);

    /// <summary>
    /// Aggregates already-returned base quantities from <c>POSTED</c> sales returns where
    /// <c>RefundStatus == NOT_REFUNDED</c> (<c>issue_cash_refund = false</c>) grouped by <c>InvoiceLineId</c>.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, decimal>> GetAlreadyReturnedNonRefundedQtyByInvoiceLineAsync(
        Guid organizationId,
        Guid invoiceId,
        CancellationToken ct = default)
        => Task.FromResult<IReadOnlyDictionary<Guid, decimal>>(new Dictionary<Guid, decimal>());

    /// <summary>
    /// Loads the employee and user-account authorization snapshot for a candidate return approver,
    /// or <see langword="null"/> if no matching user account exists in the organization.
    /// </summary>
    Task<ApproverCandidate?> GetApproverCandidateAsync(
        Guid organizationId,
        Guid employeeId,
        CancellationToken ct = default);

    /// <summary>
    /// Resolves active inventory locations at the target branch deterministically by <see cref="LocationType"/>
    /// (<c>MAIN-SELLABLE</c>, <c>MAIN-QUARANTINE</c>, <c>MAIN-SCRAP</c> preferred).
    /// </summary>
    Task<IReadOnlyDictionary<LocationType, InventoryLocation>> GetActiveBranchLocationsByTypeAsync(
        Guid organizationId,
        Guid branchId,
        CancellationToken ct = default);

    /// <summary>
    /// Batch-loads branch inventory locations matching <paramref name="locationIds"/> keyed by <c>LocationId</c>.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, InventoryLocation>> GetBranchLocationsByIdsAsync(
        Guid organizationId,
        Guid branchId,
        IReadOnlyCollection<Guid> locationIds,
        CancellationToken ct = default);

    /// <summary>
    /// Stages a posted <see cref="SalesReturn"/> (including its lines) and optional <see cref="SalesRefund"/>
    /// in the current unit of work without committing.
    /// </summary>
    Task AddReturnArtifactsAsync(
        SalesReturn salesReturn,
        SalesRefund? salesRefund,
        CancellationToken ct = default);

    /// <summary>
    /// Resolves the parent <c>InvoiceId</c> and <c>BranchId</c> of a sales return without locking so callers
    /// can lock <c>SALES_INVOICE</c> before <c>SALES_RETURN</c> in a consistent global lock order.
    /// </summary>
    Task<(Guid InvoiceId, Guid BranchId)?> GetReturnHeaderKeysAsync(
        Guid organizationId,
        Guid returnId,
        CancellationToken ct = default)
        => Task.FromResult<(Guid InvoiceId, Guid BranchId)?>(null);

    /// <summary>
    /// Acquires a pessimistic <c>FOR UPDATE</c> row lock on the target <see cref="SalesReturn"/>
    /// (on relational providers) and loads its tracked <see cref="SalesReturnLine"/> and <see cref="SalesRefund"/>
    /// collections in deterministic order.
    /// </summary>
    Task<SalesReturn?> GetReturnForRefundUpdateAsync(
        Guid organizationId,
        Guid returnId,
        CancellationToken ct = default)
        => Task.FromResult<SalesReturn?>(null);

    /// <summary>
    /// Stages a newly created <see cref="SalesRefund"/> in the current unit of work without committing.
    /// </summary>
    Task AddSalesRefundAsync(
        SalesRefund salesRefund,
        CancellationToken ct = default)
        => Task.CompletedTask;

    /// <summary>
    /// Loads the posted <c>SALES_RETURN_IN</c> and optional <c>SCRAP_OUT</c> inventory transaction IDs
    /// linked to an existing <see cref="SalesReturn"/>.
    /// </summary>
    Task<(Guid? ReturnStockTxnId, Guid? ScrapOutTxnId)> GetLinkedReturnInventoryTxnIdsAsync(
        Guid organizationId,
        Guid returnId,
        CancellationToken ct = default)
        => Task.FromResult<(Guid? ReturnStockTxnId, Guid? ScrapOutTxnId)>((null, null));
}

namespace PharmacyERP.Application.Features.Sync.Repositories.Interfaces;

/// <summary>
/// Focused persistence boundary for applying exact BranchLocal-originated sales facts
/// (<c>SALES_ORDER</c>, <c>SALES_INVOICE</c>, <c>SALES_PAYMENT</c>, <c>SALES_RETURN</c>,
/// <c>SALES_REFUND</c>) in Cloud during offline sync replay. Repositories never call
/// <c>SaveChangesAsync</c>; <see cref="IUnitOfWork"/> owns transaction commits and rollbacks.
/// </summary>
public interface ISyncSalesFactRepository
{
    /// <summary>
    /// Stages a completed <see cref="SalesOrder"/> (with its <see cref="SalesOrderLine"/>s) for insertion.
    /// </summary>
    Task AddSalesOrderAsync(SalesOrder salesOrder, CancellationToken ct = default);

    /// <summary>
    /// Loads and row-locks (<c>SELECT ... FOR UPDATE</c> on relational providers) an existing
    /// <see cref="SalesOrder"/> (with its <see cref="SalesOrderLine"/>s) within
    /// (<paramref name="organizationId"/>, <paramref name="salesOrderId"/>) so bootstrapped Cloud
    /// drafts can be validated and completed without primary-key collisions.
    /// </summary>
    Task<SalesOrder?> GetSalesOrderWithLinesForUpdateAsync(
        Guid organizationId,
        Guid branchId,
        Guid salesOrderId,
        CancellationToken ct = default)
        => Task.FromResult<SalesOrder?>(null);

    /// <summary>
    /// Stages stale <see cref="SalesOrderLine"/> rows for deletion when replacing lines on an existing
    /// <see cref="SalesOrderStatus.DRAFT"/> sales order during sync replay.
    /// </summary>
    void RemoveSalesOrderLines(IEnumerable<SalesOrderLine> lines)
    {
    }

    /// <summary>
    /// Stages an issued <see cref="SalesInvoice"/> (with its <see cref="SalesInvoiceLine"/>s) for insertion.
    /// </summary>
    Task AddSalesInvoiceAsync(SalesInvoice salesInvoice, CancellationToken ct = default);

    /// <summary>
    /// Stages an immutable <see cref="SalesPayment"/> for insertion.
    /// </summary>
    Task AddSalesPaymentAsync(SalesPayment salesPayment, CancellationToken ct = default);

    /// <summary>
    /// Loads and row-locks (<c>SELECT ... FOR UPDATE</c> on relational providers) the target
    /// <see cref="SalesInvoice"/> within (<paramref name="organizationId"/>, <paramref name="branchId"/>)
    /// so refund settlement projection updates serialize safely.
    /// </summary>
    Task<SalesInvoice?> GetSalesInvoiceForUpdateAsync(
        Guid organizationId,
        Guid branchId,
        Guid invoiceId,
        CancellationToken ct = default);

    /// <summary>
    /// Stages a posted <see cref="SalesReturn"/> (with its <see cref="SalesReturnLine"/>s) for insertion.
    /// </summary>
    Task AddSalesReturnAsync(SalesReturn salesReturn, CancellationToken ct = default);

    /// <summary>
    /// Stages an immutable <see cref="SalesRefund"/> for insertion.
    /// </summary>
    Task AddSalesRefundAsync(SalesRefund salesRefund, CancellationToken ct = default);

    /// <summary>
    /// Loads and row-locks (<c>SELECT ... FOR UPDATE</c> on relational providers) the target
    /// <see cref="SalesReturn"/> (with its lines) within (<paramref name="organizationId"/>, <paramref name="branchId"/>)
    /// so deferred refund settlement updates serialize safely.
    /// </summary>
    Task<SalesReturn?> GetSalesReturnForUpdateAsync(
        Guid organizationId,
        Guid branchId,
        Guid returnId,
        CancellationToken ct = default)
        => Task.FromResult<SalesReturn?>(null);
}

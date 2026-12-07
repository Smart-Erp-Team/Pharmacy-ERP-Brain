namespace PharmacyERP.Application.Features.Sales.Services.Interfaces;

/// <summary>
/// Atomically creates and posts a sales return against an issued sales invoice in
/// <see cref="ErpRuntimeMode.BranchLocal"/> mode: enforces return window and distinct-approver
/// policies, derives deterministic batch splits and server-selected return locations, records
/// base-UOM <c>SALES_RETURN_IN</c> and optional <c>SCRAP_OUT</c> inventory ledger transactions,
/// optionally settles a cash refund, and emits audit, outbox, sync outbox, and idempotency records.
/// </summary>
public interface ISalesReturnService
{
    /// <summary>
    /// Creates and posts a sales return for an issued sales invoice, optionally issuing a cash refund.
    /// </summary>
    Task<Result<SalesReturnDto>> CreateReturnAsync(
        CreateSalesReturnRequest request,
        CancellationToken ct = default);

    /// <summary>
    /// Settles a deferred cash refund for an existing <c>POSTED</c>, <c>NOT_REFUNDED</c> sales return
    /// in <see cref="ErpRuntimeMode.BranchLocal"/> mode, updating the parent invoice settlement projection
    /// and emitting audit, outbox, sync outbox, and idempotency records.
    /// </summary>
    Task<Result<SalesReturnDto>> SettleDeferredRefundAsync(
        Guid returnId,
        SettleSalesReturnRefundRequest request,
        CancellationToken ct = default);
}

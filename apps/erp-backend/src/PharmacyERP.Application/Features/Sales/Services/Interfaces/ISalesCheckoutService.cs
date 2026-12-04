namespace PharmacyERP.Application.Features.Sales.Services.Interfaces;

/// <summary>
/// Atomically completes a draft POS sales order: allocates sellable stock via FEFO,
/// posts a base-UOM <c>SALE_ISSUE</c> inventory ledger transaction, issues an immutable
/// sales invoice, records the settling cash payment, and emits audit, integration outbox,
/// branch-to-cloud sync outbox, and idempotency records.
/// </summary>
public interface ISalesCheckoutService
{
    /// <summary>
    /// Completes the specified <see cref="SalesOrderStatus.DRAFT"/> sales order and settles it with cash.
    /// </summary>
    Task<Result<CompleteSalesOrderResultDto>> CompleteOrderAsync(
        Guid salesOrderId,
        CompleteSalesOrderRequest request,
        CancellationToken ct = default);
}

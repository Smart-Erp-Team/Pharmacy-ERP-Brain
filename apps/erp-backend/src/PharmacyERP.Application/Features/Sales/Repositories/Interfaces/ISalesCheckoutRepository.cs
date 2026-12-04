namespace PharmacyERP.Application.Features.Sales.Repositories.Interfaces;

/// <summary>
/// Transactional write-path repository for Stage 2 POS checkout, locking the target
/// <see cref="SalesOrder"/> and staging issued invoice and payment artifacts within <see cref="IUnitOfWork"/>.
/// </summary>
public interface ISalesCheckoutRepository
{
    /// <summary>
    /// Acquires a pessimistic <c>FOR UPDATE</c> row lock on the target <see cref="SalesOrder"/>
    /// (on relational providers) and loads its tracked <see cref="SalesOrderLine"/> collection
    /// in deterministic <c>OrderLineId</c> order.
    /// </summary>
    Task<SalesOrder?> GetOrderForCheckoutUpdateAsync(
        Guid organizationId,
        Guid salesOrderId,
        CancellationToken ct = default);

    /// <summary>
    /// Stages a newly issued <see cref="SalesInvoice"/> (including its lines) and settling
    /// <see cref="SalesPayment"/> in the current unit of work without committing.
    /// </summary>
    Task AddCheckoutArtifactsAsync(
        SalesInvoice invoice,
        SalesPayment payment,
        CancellationToken ct = default);
}

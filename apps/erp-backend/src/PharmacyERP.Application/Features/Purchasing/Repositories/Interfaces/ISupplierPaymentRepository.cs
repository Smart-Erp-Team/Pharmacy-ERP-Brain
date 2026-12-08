using PharmacyERP.Application.Features.Purchasing.DTOs;

namespace PharmacyERP.Application.Features.Purchasing.Repositories.Interfaces;

/// <summary>
/// Resolved historical master-data labels displayed on a <see cref="SupplierPaymentDto"/>.
/// </summary>
public sealed record SupplierPaymentPartyLabels(
    string SupplierCode,
    string SupplierLegalName,
    string RecordedByEmployeeName);

/// <summary>
/// Persistence contract for recording and querying <see cref="SupplierPayment"/> disbursements
/// and locking target <see cref="PurchaseOrder"/> aggregates under tenant-bound transactions.
/// </summary>
public interface ISupplierPaymentRepository
{
    /// <summary>
    /// Loads and pessimistically locks (<c>FOR UPDATE</c> on relational providers) the target
    /// <see cref="PurchaseOrder"/> together with its tracked <see cref="PurchaseOrderLine"/> rows.
    /// </summary>
    Task<PurchaseOrder?> GetPurchaseOrderForPaymentUpdateAsync(
        Guid organizationId,
        Guid purchaseOrderId,
        CancellationToken ct = default);

    /// <summary>
    /// Resolves supplier and employee display labels without active-status filters so historical
    /// deactivated records still render accurately on payment transactions and read models.
    /// </summary>
    Task<SupplierPaymentPartyLabels?> GetPaymentPartyLabelsAsync(
        Guid organizationId,
        Guid supplierId,
        Guid employeeId,
        CancellationToken ct = default);

    /// <summary>
    /// Retrieves a single supplier payment and its computed purchase-order financial settlement state.
    /// </summary>
    Task<SupplierPaymentDto?> GetByIdWithDetailsAsync(
        Guid organizationId,
        Guid supplierPaymentId,
        CancellationToken ct = default);

    /// <summary>
    /// Retrieves a paginated, branch-scoped list of supplier payments ordered newest-first.
    /// </summary>
    Task<PagedResult<SupplierPaymentDto>> GetPagedAsync(
        Guid organizationId,
        SupplierPaymentQueryFilter filter,
        IReadOnlyCollection<Guid>? allowedBranchIds,
        CancellationToken ct = default);

    /// <summary>
    /// Stages a new <see cref="SupplierPayment"/> entity in the current unit of work without committing.
    /// </summary>
    Task AddAsync(SupplierPayment payment, CancellationToken ct = default);
}

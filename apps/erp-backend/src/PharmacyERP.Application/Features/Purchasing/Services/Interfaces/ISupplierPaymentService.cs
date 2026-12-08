using PharmacyERP.Application.Features.Purchasing.DTOs;

namespace PharmacyERP.Application.Features.Purchasing.Services.Interfaces;

/// <summary>
/// Application service contract for recording and querying cash disbursements against purchase orders.
/// </summary>
public interface ISupplierPaymentService
{
    /// <summary>
    /// Atomically records an immutable <see cref="PaymentMethod.CASH"/> supplier payment in
    /// <see cref="ErpRuntimeMode.Cloud"/> mode with pessimistic <c>FOR UPDATE</c> PO locking,
    /// idempotency enforcement, audit/outbox emission, and bounded transient concurrency retries.
    /// </summary>
    Task<Result<SupplierPaymentDto>> RecordPaymentAsync(
        RecordSupplierPaymentRequest request,
        CancellationToken ct = default);

    /// <summary>
    /// Returns a paginated, branch-scoped list of supplier payments in either <see cref="ErpRuntimeMode.Cloud"/>
    /// or <see cref="ErpRuntimeMode.BranchLocal"/> runtime mode.
    /// </summary>
    Task<Result<PagedResult<SupplierPaymentDto>>> GetPaymentsAsync(
        SupplierPaymentQueryFilter filter,
        CancellationToken ct = default);

    /// <summary>
    /// Returns a single supplier payment with its purchase-order financial settlement state in either
    /// <see cref="ErpRuntimeMode.Cloud"/> or <see cref="ErpRuntimeMode.BranchLocal"/> runtime mode.
    /// </summary>
    Task<Result<SupplierPaymentDto>> GetPaymentByIdAsync(
        Guid supplierPaymentId,
        CancellationToken ct = default);
}

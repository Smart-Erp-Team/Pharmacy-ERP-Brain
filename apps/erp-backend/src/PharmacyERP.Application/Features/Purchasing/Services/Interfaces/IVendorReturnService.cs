using PharmacyERP.Application.Features.Purchasing.DTOs;

namespace PharmacyERP.Application.Features.Purchasing.Services.Interfaces;

/// <summary>
/// Application service for Stage 3 vendor return queries and <see cref="ErpRuntimeMode.BranchLocal"/>
/// draft lifecycle, cancellation, and atomic inventory-deducting posting operations.
/// </summary>
public interface IVendorReturnService
{
    /// <summary>
    /// Returns a paginated list of vendor return summaries scoped to the caller's authorized branches.
    /// </summary>
    Task<Result<PagedResult<VendorReturnSummaryDto>>> GetVendorReturnsAsync(
        VendorReturnQueryFilter filter,
        CancellationToken ct = default);

    /// <summary>
    /// Returns full details for a single vendor return, including lines and any linked posted
    /// <c>VENDOR_RETURN_OUT</c> inventory transaction, enforcing tenant and branch scope.
    /// </summary>
    Task<Result<VendorReturnDto>> GetVendorReturnByIdAsync(
        Guid vendorReturnId,
        CancellationToken ct = default);

    /// <summary>
    /// Creates a new <see cref="VendorReturnStatus.DRAFT"/> vendor return in
    /// <see cref="ErpRuntimeMode.BranchLocal"/> mode after verifying supplier, active branch,
    /// PO line ownership, location, batch, and tuple returnable quantity eligibility.
    /// </summary>
    Task<Result<VendorReturnDto>> CreateDraftAsync(
        CreateVendorReturnRequest request,
        CancellationToken ct = default);

    /// <summary>
    /// Updates header fields and/or replaces lines on a <see cref="VendorReturnStatus.DRAFT"/>
    /// vendor return in <see cref="ErpRuntimeMode.BranchLocal"/> mode.
    /// </summary>
    Task<Result<VendorReturnDto>> UpdateDraftAsync(
        Guid vendorReturnId,
        VendorReturnPatchRequest request,
        CancellationToken ct = default);

    /// <summary>
    /// Cancels a <see cref="VendorReturnStatus.DRAFT"/> vendor return in
    /// <see cref="ErpRuntimeMode.BranchLocal"/> mode without mutating inventory or sync state.
    /// </summary>
    Task<Result<VendorReturnDto>> CancelAsync(
        Guid vendorReturnId,
        CancelVendorReturnRequest request,
        CancellationToken ct = default);

    /// <summary>
    /// Atomically posts a <see cref="VendorReturnStatus.DRAFT"/> vendor return in
    /// <see cref="ErpRuntimeMode.BranchLocal"/> mode: re-verifies tuple eligibility, locks stock
    /// balances deterministically, deducts on-hand stock at current WAC, posts a linked
    /// <c>VENDOR_RETURN_OUT</c> ledger transaction, and records audit, outbox, sync outbox, and idempotency.
    /// </summary>
    Task<Result<VendorReturnDto>> PostAsync(
        Guid vendorReturnId,
        PostVendorReturnRequest request,
        CancellationToken ct = default);
}

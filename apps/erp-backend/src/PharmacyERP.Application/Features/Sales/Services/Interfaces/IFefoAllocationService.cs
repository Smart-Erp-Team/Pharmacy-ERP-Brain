namespace PharmacyERP.Application.Features.Sales.Services.Interfaces;

/// <summary>
/// Represents a single order line's required base-unit quantity for FEFO stock allocation.
/// </summary>
public sealed record FefoLineDemand(
    Guid OrderLineId,
    int LineIndex,
    Guid ProductId,
    decimal RequiredQtyBase);

/// <summary>
/// Represents an allocated quantity slice drawn from a specific locked <see cref="StockBalance"/>
/// for a sales order line.
/// </summary>
public sealed record FefoAllocationSlice(
    Guid OrderLineId,
    Guid ProductId,
    Guid LocationId,
    Guid BatchId,
    decimal AllocatedQtyBase,
    StockBalance StockBalance);

/// <summary>
/// Complete FEFO allocation plan across all requested sales order lines.
/// </summary>
public sealed record FefoAllocationResult(
    IReadOnlyList<FefoAllocationSlice> Slices);

public interface IFefoAllocationService
{
    /// <summary>
    /// Locks eligible sellable stock balances at the target branch and allocates each demand line
    /// in strict FEFO order (dated batches earliest-expiry first, then non-lot batches).
    /// Returns <see cref="ErrorCode.OUT_OF_STOCK"/> with per-line shortage details when any line
    /// cannot be completely satisfied.
    /// </summary>
    Task<Result<FefoAllocationResult>> AllocateAsync(
        Guid organizationId,
        Guid branchId,
        string organizationTimeZoneId,
        IReadOnlyList<FefoLineDemand> demands,
        CancellationToken ct = default);
}

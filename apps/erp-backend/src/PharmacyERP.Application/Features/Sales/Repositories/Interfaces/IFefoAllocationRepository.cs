namespace PharmacyERP.Application.Features.Sales.Repositories.Interfaces;

/// <summary>
/// Locked sellable stock balance candidate paired with its batch expiry and quality metadata
/// for deterministic FEFO allocation.
/// </summary>
public sealed record LockedFefoCandidateRow(
    StockBalance Balance,
    Guid ProductId,
    Guid LocationId,
    Guid BatchId,
    DateOnly? ExpiresOn,
    BatchQualityStatus QualityStatus);

public interface IFefoAllocationRepository
{
    /// <summary>
    /// Locks all eligible sellable STOCK_BALANCE rows for the requested products at the target branch
    /// in deterministic (location_id ASC, batch_id ASC) lock order to prevent PostgreSQL 40P01 deadlocks,
    /// returning rows with batch metadata ready for FEFO ordering.
    /// </summary>
    Task<IReadOnlyList<LockedFefoCandidateRow>> LockEligibleSellableBalancesAsync(
        Guid organizationId,
        Guid branchId,
        IReadOnlyCollection<Guid> productIds,
        DateOnly organizationBusinessDate,
        CancellationToken ct = default);
}

using PharmacyERP.Application.Features.Purchasing.Repositories.Interfaces;
using PharmacyERP.Infrastructure.Persistence.Repositories.Purchasing;

namespace PharmacyERP.Infrastructure.Persistence.Repositories.Integration;

/// <summary>
/// EF Core repository persisting exact BranchLocal-originated purchasing facts in Cloud during sync replay
/// and acquiring <c>FOR UPDATE</c> row locks on <c>purchasing."PURCHASE_ORDER"</c> and
/// <c>purchasing."PURCHASE_ORDER_LINE"</c> for deterministic receipt/cancellation updates.
/// Never calls <c>SaveChangesAsync</c>; <see cref="IUnitOfWork"/> owns transaction boundaries.
/// </summary>
public sealed class SyncPurchasingFactRepository : ISyncPurchasingFactRepository
{
    private readonly PharmacyDbContext _dbContext;

    public SyncPurchasingFactRepository(PharmacyDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    /// <inheritdoc />
    public async Task<PurchaseOrder?> GetPurchaseOrderWithLinesForUpdateAsync(
        Guid organizationId,
        Guid branchId,
        Guid purchaseOrderId,
        CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty)
        {
            throw new ArgumentException("OrganizationId is required.", nameof(organizationId));
        }

        if (branchId == Guid.Empty)
        {
            throw new ArgumentException("BranchId is required.", nameof(branchId));
        }

        if (purchaseOrderId == Guid.Empty)
        {
            throw new ArgumentException("PurchaseOrderId is required.", nameof(purchaseOrderId));
        }

        // Return a purchase order staged within the same unit of work if present.
        var localAdded = _dbContext.PurchaseOrders.Local.FirstOrDefault(order =>
            order.OrganizationId == organizationId
            && order.BranchId == branchId
            && order.PurchaseOrderId == purchaseOrderId
            && _dbContext.Entry(order).State == EntityState.Added);
        if (localAdded is not null)
        {
            return localAdded;
        }

        PurchaseOrder? purchaseOrder;

        if (_dbContext.Database.IsRelational())
        {
            // Keep EF change tracking enabled so ApplyReceiptProgress / CancelRemaining persist updates.
            // IgnoreQueryFilters is safe because PostgreSQL FORCE ROW LEVEL SECURITY enforces tenant isolation
            // alongside the explicit organization_id and branch_id predicate.
            var lockedOrders = await _dbContext.PurchaseOrders
                .FromSqlInterpolated(
                    $@"SELECT * FROM purchasing.""PURCHASE_ORDER""
                       WHERE organization_id = {organizationId}
                         AND branch_id = {branchId}
                         AND purchase_order_id = {purchaseOrderId}
                       FOR UPDATE")
                .IgnoreQueryFilters()
                .ToListAsync(ct);

            purchaseOrder = lockedOrders.FirstOrDefault();
            if (purchaseOrder is null)
            {
                return null;
            }

            // Lock child lines in deterministic po_line_id ASC order to avoid deadlocks with branch/cloud PO writes.
            await _dbContext.PurchaseOrderLines
                .FromSqlInterpolated(
                    $@"SELECT * FROM purchasing.""PURCHASE_ORDER_LINE""
                       WHERE organization_id = {organizationId}
                         AND purchase_order_id = {purchaseOrderId}
                       ORDER BY po_line_id ASC
                       FOR UPDATE")
                .IgnoreQueryFilters()
                .ToListAsync(ct);

            return purchaseOrder;
        }

        purchaseOrder = await _dbContext.PurchaseOrders
            .AsTracking()
            .FirstOrDefaultAsync(
                order => order.OrganizationId == organizationId
                    && order.BranchId == branchId
                    && order.PurchaseOrderId == purchaseOrderId,
                ct);

        if (purchaseOrder is null)
        {
            return null;
        }

        await _dbContext.PurchaseOrderLines
            .AsTracking()
            .Where(line => line.OrganizationId == organizationId && line.PurchaseOrderId == purchaseOrderId)
            .OrderBy(line => line.PoLineId)
            .ToListAsync(ct);

        return purchaseOrder;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<(Guid PoLineId, Guid BatchId, Guid LocationId), TupleReturnEligibilityFact>> GetTupleReturnEligibilityForUpdateAsync(
        Guid organizationId,
        Guid branchId,
        IReadOnlyCollection<(Guid PoLineId, Guid BatchId, Guid LocationId)> keys,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(keys);

        var poLineIds = keys
            .Select(key => key.PoLineId)
            .Where(id => id != Guid.Empty)
            .Distinct()
            .OrderBy(id => id)
            .ToArray();

        await VendorReturnRepository.LockPurchaseOrderLinesForUpdateCoreAsync(_dbContext, organizationId, poLineIds, ct);
        return await VendorReturnRepository.GetCumulativeReceivedAndReturnedByTupleCoreAsync(_dbContext, organizationId, branchId, keys, ct);
    }

    /// <inheritdoc />
    public async Task AddVendorReturnAsync(VendorReturn vendorReturn, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(vendorReturn);
        await _dbContext.VendorReturns.AddAsync(vendorReturn, ct);
    }
}

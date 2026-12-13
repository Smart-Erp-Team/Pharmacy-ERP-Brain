using System.Globalization;

using PharmacyERP.Application.Features.Purchasing.Repositories.Interfaces;

namespace PharmacyERP.Infrastructure.Persistence.Repositories.Purchasing;

/// <summary>
/// EF Core repository for Stage 3 purchase receiving writes, providing deterministic pessimistic
/// <c>FOR UPDATE</c> locking on <see cref="PurchaseOrder"/> and <see cref="PurchaseOrderLine"/> rows
/// under PostgreSQL <c>FORCE ROW LEVEL SECURITY</c> and generating unique receipt transaction numbers.
/// </summary>
public sealed class PurchaseReceivingRepository : IPurchaseReceivingRepository
{
    private const int MaxNumberGenerationAttempts = 5;

    private readonly PharmacyDbContext _context;

    /// <summary>
    /// Initializes a new instance of <see cref="PurchaseReceivingRepository"/>.
    /// </summary>
    public PurchaseReceivingRepository(PharmacyDbContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
    }

    /// <inheritdoc />
    public async Task<PurchaseOrder?> GetPurchaseOrderWithLinesForUpdateAsync(
        Guid organizationId,
        Guid purchaseOrderId,
        CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty)
        {
            throw new ArgumentException("OrganizationId cannot be empty.", nameof(organizationId));
        }

        if (purchaseOrderId == Guid.Empty)
        {
            throw new ArgumentException("PurchaseOrderId cannot be empty.", nameof(purchaseOrderId));
        }

        // Return an uncommitted order already staged in the current unit of work before querying the database,
        // because an Added aggregate does not yet exist on disk and already holds its in-memory Lines.
        var localAdded = _context.PurchaseOrders.Local.FirstOrDefault(order =>
            order.OrganizationId == organizationId
            && order.PurchaseOrderId == purchaseOrderId
            && _context.Entry(order).State == EntityState.Added);
        if (localAdded is not null)
        {
            return localAdded;
        }

        PurchaseOrder? purchaseOrder;

        if (_context.Database.IsRelational())
        {
            // Keep FromSqlInterpolated at the top level (no Include, FirstOrDefaultAsync, or global query filter)
            // so EF Core emits a top-level SELECT ... FOR UPDATE rather than wrapping it in a subquery;
            // PostgreSQL FORCE RLS still enforces tenant isolation at the active transaction boundary.
            var orders = await _context.PurchaseOrders
                .FromSqlInterpolated(
                    $@"SELECT *
                       FROM purchasing.""PURCHASE_ORDER""
                       WHERE organization_id = {organizationId}
                         AND purchase_order_id = {purchaseOrderId}
                       FOR UPDATE")
                .IgnoreQueryFilters()
                .ToListAsync(ct);

            purchaseOrder = orders.SingleOrDefault();
            if (purchaseOrder is null)
            {
                return null;
            }

            // Lock child PO lines in deterministic po_line_id ASC order to prevent deadlocks across concurrent
            // partial receipts while triggering EF Core relationship fixup onto purchaseOrder.Lines.
            await _context.PurchaseOrderLines
                .FromSqlInterpolated(
                    $@"SELECT *
                       FROM purchasing.""PURCHASE_ORDER_LINE""
                       WHERE organization_id = {organizationId}
                         AND purchase_order_id = {purchaseOrderId}
                       ORDER BY po_line_id ASC
                       FOR UPDATE")
                .IgnoreQueryFilters()
                .ToListAsync(ct);

            return purchaseOrder;
        }

        return await _context.PurchaseOrders
            .AsTracking()
            .Include(order => order.Lines.OrderBy(line => line.PoLineId))
            .SingleOrDefaultAsync(
                order => order.OrganizationId == organizationId && order.PurchaseOrderId == purchaseOrderId,
                ct);
    }

    /// <inheritdoc />
    public async Task<string> GenerateNextReceiptTxnNoAsync(
        Guid organizationId,
        Guid branchId,
        DateOnly businessDate,
        CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty)
        {
            throw new ArgumentException("OrganizationId cannot be empty.", nameof(organizationId));
        }

        if (branchId == Guid.Empty)
        {
            throw new ArgumentException("BranchId cannot be empty.", nameof(branchId));
        }

        if (businessDate == default)
        {
            throw new ArgumentException("BusinessDate cannot be default.", nameof(businessDate));
        }

        string dateSegment = businessDate.ToString("yyyyMMdd", CultureInfo.InvariantCulture);

        for (int attempt = 1; attempt <= MaxNumberGenerationAttempts; attempt++)
        {
            // Fall back to 12 hex characters on the final attempt to expand entropy within the 40-char column limit.
            int hexLength = attempt == MaxNumberGenerationAttempts ? 12 : 8;
            string suffix = Guid.NewGuid().ToString("N")[..hexLength].ToUpperInvariant();
            string candidate = $"RCP-{dateSegment}-{suffix}";

            bool exists = await _context.InventoryTxns
                .AsNoTracking()
                .AnyAsync(
                    txn => txn.OrganizationId == organizationId
                        && txn.BranchId == branchId
                        && txn.TransactionNo == candidate,
                    ct);

            if (!exists)
            {
                return candidate;
            }
        }

        throw new InvalidOperationException(
            $"Unable to generate a unique receipt transaction number for branch '{branchId}' after {MaxNumberGenerationAttempts} attempts.");
    }
}

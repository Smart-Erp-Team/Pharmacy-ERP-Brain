namespace PharmacyERP.Infrastructure.Persistence.Repositories.Sales;

/// <summary>
/// Transactional write-path repository for Stage 2 POS checkout, acquiring pessimistic
/// <c>FOR UPDATE</c> row locks on <see cref="SalesOrder"/> and staging issued invoice/payment entities.
/// </summary>
public class SalesCheckoutRepository : ISalesCheckoutRepository
{
    private readonly PharmacyDbContext _context;

    public SalesCheckoutRepository(PharmacyDbContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
    }

    public async Task<SalesOrder?> GetOrderForCheckoutUpdateAsync(
        Guid organizationId,
        Guid salesOrderId,
        CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty)
        {
            throw new ArgumentException("OrganizationId cannot be empty.", nameof(organizationId));
        }

        if (salesOrderId == Guid.Empty)
        {
            throw new ArgumentException("SalesOrderId cannot be empty.", nameof(salesOrderId));
        }

        // Return an uncommitted order already staged in the current unit of work (e.g., sync replay)
        // before querying the database, since an Added entity does not yet exist on disk.
        var localAdded = _context.SalesOrders.Local.FirstOrDefault(order =>
            order.OrganizationId == organizationId
            && order.SalesOrderId == salesOrderId
            && _context.Entry(order).State == EntityState.Added);
        if (localAdded is not null)
        {
            return localAdded;
        }

        SalesOrder? order;

        if (_context.Database.IsRelational())
        {
            // Keep FromSqlInterpolated at the top level (no Include/FirstOrDefaultAsync/query filter)
            // so EF Core emits a top-level SELECT ... FOR UPDATE instead of wrapping it in a subquery;
            // PostgreSQL FORCE RLS enforces tenant isolation at the connection transaction boundary.
            var orders = await _context.SalesOrders
                .FromSqlInterpolated(
                    $@"SELECT *
                       FROM sales.""SALES_ORDER""
                       WHERE organization_id = {organizationId}
                         AND sales_order_id = {salesOrderId}
                       FOR UPDATE")
                .IgnoreQueryFilters()
                .ToListAsync(ct);

            order = orders.SingleOrDefault();
        }
        else
        {
            order = await _context.SalesOrders
                .AsTracking()
                .SingleOrDefaultAsync(
                    candidate => candidate.OrganizationId == organizationId && candidate.SalesOrderId == salesOrderId,
                    ct);
        }

        if (order is null)
        {
            return null;
        }

        // Load tracked lines in a deterministic OrderLineId query so EF Core relationship fixup
        // populates order.Lines while keeping the order tracked for MarkCompleted().
        await _context.SalesOrderLines
            .AsTracking()
            .Where(line => line.OrganizationId == organizationId && line.SalesOrderId == salesOrderId)
            .OrderBy(line => line.OrderLineId)
            .ToListAsync(ct);

        return order;
    }

    public async Task AddCheckoutArtifactsAsync(
        SalesInvoice invoice,
        SalesPayment payment,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        ArgumentNullException.ThrowIfNull(payment);

        await _context.SalesInvoices.AddAsync(invoice, ct);
        await _context.SalesPayments.AddAsync(payment, ct);
    }
}

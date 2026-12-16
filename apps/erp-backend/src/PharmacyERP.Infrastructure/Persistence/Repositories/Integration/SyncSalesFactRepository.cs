namespace PharmacyERP.Infrastructure.Persistence.Repositories.Integration;

/// <summary>
/// EF Core repository persisting exact BranchLocal-originated sales facts in Cloud during sync replay
/// and acquiring <c>FOR UPDATE</c> row locks on <c>sales."SALES_INVOICE"</c> for return settlement updates.
/// Never calls <c>SaveChangesAsync</c>; <see cref="IUnitOfWork"/> owns transaction boundaries.
/// </summary>
public sealed class SyncSalesFactRepository : ISyncSalesFactRepository
{
    private readonly PharmacyDbContext _dbContext;

    public SyncSalesFactRepository(PharmacyDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    /// <inheritdoc />
    public async Task AddSalesOrderAsync(SalesOrder salesOrder, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(salesOrder);
        await _dbContext.SalesOrders.AddAsync(salesOrder, ct);
    }

    /// <inheritdoc />
    public async Task<SalesOrder?> GetSalesOrderWithLinesForUpdateAsync(
        Guid organizationId,
        Guid branchId,
        Guid salesOrderId,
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

        if (salesOrderId == Guid.Empty)
        {
            throw new ArgumentException("SalesOrderId is required.", nameof(salesOrderId));
        }

        var localAdded = _dbContext.SalesOrders.Local.FirstOrDefault(order =>
            order.OrganizationId == organizationId
            && order.SalesOrderId == salesOrderId
            && _dbContext.Entry(order).State == EntityState.Added);
        if (localAdded is not null)
        {
            return localAdded;
        }

        SalesOrder? salesOrder;

        if (_dbContext.Database.IsRelational())
        {
            // Lock by (organization_id, sales_order_id) so orders belonging to a different branch
            // surface cleanly as FACT_PARITY_MISMATCH rather than colliding on PK_SALES_ORDER.
            var lockedOrders = await _dbContext.SalesOrders
                .FromSqlInterpolated(
                    $@"SELECT * FROM sales.""SALES_ORDER""
                       WHERE organization_id = {organizationId}
                         AND sales_order_id = {salesOrderId}
                       FOR UPDATE")
                .IgnoreQueryFilters()
                .ToListAsync(ct);

            salesOrder = lockedOrders.FirstOrDefault();
        }
        else
        {
            salesOrder = await _dbContext.SalesOrders
                .FirstOrDefaultAsync(
                    candidate => candidate.OrganizationId == organizationId
                        && candidate.SalesOrderId == salesOrderId,
                    ct);
        }

        if (salesOrder is null)
        {
            return null;
        }

        await _dbContext.SalesOrderLines
            .IgnoreQueryFilters()
            .AsTracking()
            .Where(line => line.OrganizationId == organizationId && line.SalesOrderId == salesOrderId)
            .OrderBy(line => line.OrderLineId)
            .ToListAsync(ct);

        return salesOrder;
    }

    /// <inheritdoc />
    public void RemoveSalesOrderLines(IEnumerable<SalesOrderLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        _dbContext.SalesOrderLines.RemoveRange(lines);
    }

    /// <inheritdoc />
    public async Task AddSalesInvoiceAsync(SalesInvoice salesInvoice, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(salesInvoice);
        await _dbContext.SalesInvoices.AddAsync(salesInvoice, ct);
    }

    /// <inheritdoc />
    public async Task AddSalesPaymentAsync(SalesPayment salesPayment, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(salesPayment);
        await _dbContext.SalesPayments.AddAsync(salesPayment, ct);
    }

    /// <inheritdoc />
    public async Task<SalesInvoice?> GetSalesInvoiceForUpdateAsync(
        Guid organizationId,
        Guid branchId,
        Guid invoiceId,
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

        if (invoiceId == Guid.Empty)
        {
            throw new ArgumentException("InvoiceId is required.", nameof(invoiceId));
        }

        // Return an invoice staged within the same unit of work if present.
        var localAdded = _dbContext.SalesInvoices.Local.FirstOrDefault(invoice =>
            invoice.OrganizationId == organizationId
            && invoice.BranchId == branchId
            && invoice.InvoiceId == invoiceId
            && _dbContext.Entry(invoice).State == EntityState.Added);
        if (localAdded is not null)
        {
            return localAdded;
        }

        if (_dbContext.Database.IsRelational())
        {
            // Keep EF change tracking enabled so SalesInvoice.ApplyRefund persists settlement projection updates.
            // IgnoreQueryFilters is safe because PostgreSQL FORCE ROW LEVEL SECURITY enforces tenant isolation
            // alongside the explicit organization_id and branch_id predicate.
            var lockedInvoices = await _dbContext.SalesInvoices
                .FromSqlInterpolated(
                    $@"SELECT * FROM sales.""SALES_INVOICE""
                       WHERE organization_id = {organizationId}
                         AND branch_id = {branchId}
                         AND invoice_id = {invoiceId}
                       FOR UPDATE")
                .IgnoreQueryFilters()
                .ToListAsync(ct);

            return lockedInvoices.FirstOrDefault();
        }

        return await _dbContext.SalesInvoices
            .FirstOrDefaultAsync(
                invoice => invoice.OrganizationId == organizationId
                    && invoice.BranchId == branchId
                    && invoice.InvoiceId == invoiceId,
                ct);
    }

    /// <inheritdoc />
    public async Task AddSalesReturnAsync(SalesReturn salesReturn, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(salesReturn);
        await _dbContext.SalesReturns.AddAsync(salesReturn, ct);
    }

    /// <inheritdoc />
    public async Task AddSalesRefundAsync(SalesRefund salesRefund, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(salesRefund);
        await _dbContext.SalesRefunds.AddAsync(salesRefund, ct);
    }

    /// <inheritdoc />
    public async Task<SalesReturn?> GetSalesReturnForUpdateAsync(
        Guid organizationId,
        Guid branchId,
        Guid returnId,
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

        if (returnId == Guid.Empty)
        {
            throw new ArgumentException("ReturnId is required.", nameof(returnId));
        }

        var localAdded = _dbContext.SalesReturns.Local.FirstOrDefault(salesReturn =>
            salesReturn.OrganizationId == organizationId
            && salesReturn.BranchId == branchId
            && salesReturn.ReturnId == returnId
            && _dbContext.Entry(salesReturn).State == EntityState.Added);
        if (localAdded is not null)
        {
            return localAdded;
        }

        SalesReturn? salesReturn;

        if (_dbContext.Database.IsRelational())
        {
            var lockedReturns = await _dbContext.SalesReturns
                .FromSqlInterpolated(
                    $@"SELECT * FROM sales.""SALES_RETURN""
                       WHERE organization_id = {organizationId}
                         AND branch_id = {branchId}
                         AND return_id = {returnId}
                       FOR UPDATE")
                .IgnoreQueryFilters()
                .ToListAsync(ct);

            salesReturn = lockedReturns.FirstOrDefault();
        }
        else
        {
            salesReturn = await _dbContext.SalesReturns
                .FirstOrDefaultAsync(
                    candidate => candidate.OrganizationId == organizationId
                        && candidate.BranchId == branchId
                        && candidate.ReturnId == returnId,
                    ct);
        }

        if (salesReturn is null)
        {
            return null;
        }

        await _dbContext.SalesReturnLines
            .AsTracking()
            .Where(line => line.OrganizationId == organizationId && line.ReturnId == returnId)
            .OrderBy(line => line.ReturnLineId)
            .ToListAsync(ct);

        return salesReturn;
    }
}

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
}

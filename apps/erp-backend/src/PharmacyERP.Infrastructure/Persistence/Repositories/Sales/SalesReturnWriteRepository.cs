namespace PharmacyERP.Infrastructure.Persistence.Repositories.Sales;

/// <summary>
/// Transactional write-path repository for Stage 2 sales returns and refunds, acquiring pessimistic
/// <c>FOR UPDATE</c> row locks on <see cref="SalesInvoice"/> and querying original allocations,
/// prior posted return aggregates, approver authorization state, and branch locations.
/// </summary>
public class SalesReturnWriteRepository : ISalesReturnWriteRepository
{
    private readonly PharmacyDbContext _context;

    public SalesReturnWriteRepository(PharmacyDbContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
    }

    public async Task<SalesInvoice?> GetInvoiceForReturnUpdateAsync(
        Guid organizationId,
        Guid invoiceId,
        CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty)
        {
            throw new ArgumentException("OrganizationId cannot be empty.", nameof(organizationId));
        }

        if (invoiceId == Guid.Empty)
        {
            throw new ArgumentException("InvoiceId cannot be empty.", nameof(invoiceId));
        }

        // Return an uncommitted invoice already staged in the current unit of work before querying DB.
        var localAdded = _context.SalesInvoices.Local.FirstOrDefault(invoice =>
            invoice.OrganizationId == organizationId
            && invoice.InvoiceId == invoiceId
            && _context.Entry(invoice).State == EntityState.Added);
        if (localAdded is not null)
        {
            return localAdded;
        }

        SalesInvoice? invoice;

        if (_context.Database.IsRelational())
        {
            // Keep FromSqlInterpolated top-level (no Include/FirstOrDefaultAsync/query filter) so
            // PostgreSQL executes SELECT ... FOR UPDATE directly on SALES_INVOICE under FORCE RLS.
            var invoices = await _context.SalesInvoices
                .FromSqlInterpolated(
                    $@"SELECT *
                       FROM sales.""SALES_INVOICE""
                       WHERE organization_id = {organizationId}
                         AND invoice_id = {invoiceId}
                       FOR UPDATE")
                .IgnoreQueryFilters()
                .ToListAsync(ct);

            invoice = invoices.SingleOrDefault();
        }
        else
        {
            invoice = await _context.SalesInvoices
                .AsTracking()
                .SingleOrDefaultAsync(
                    candidate => candidate.OrganizationId == organizationId && candidate.InvoiceId == invoiceId,
                    ct);
        }

        if (invoice is null)
        {
            return null;
        }

        // Load tracked lines ordered by InvoiceLineId so EF Core relationship fixup populates
        // invoice.Lines deterministically while keeping the invoice tracked for ApplyRefund().
        await _context.SalesInvoiceLines
            .AsTracking()
            .Where(line => line.OrganizationId == organizationId && line.InvoiceId == invoiceId)
            .OrderBy(line => line.InvoiceLineId)
            .ToListAsync(ct);

        return invoice;
    }

    public async Task<IReadOnlyList<SoldAllocationFact>> GetOriginalSaleAllocationsAsync(
        Guid organizationId,
        Guid branchId,
        Guid salesOrderId,
        IReadOnlyCollection<Guid> sourceOrderLineIds,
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

        if (salesOrderId == Guid.Empty)
        {
            throw new ArgumentException("SalesOrderId cannot be empty.", nameof(salesOrderId));
        }

        ArgumentNullException.ThrowIfNull(sourceOrderLineIds);

        var distinctOrderLineIds = sourceOrderLineIds
            .Where(id => id != Guid.Empty)
            .Distinct()
            .ToArray();

        if (distinctOrderLineIds.Length == 0)
        {
            return Array.Empty<SoldAllocationFact>();
        }

        // SALE_ISSUE ledger lines store negative QuantityDeltaBase; project positive SoldQtyBase
        // in deterministic InventoryTxnLineId order for batch-level return validation and costing.
        return await _context.InventoryTxnLines
            .AsNoTracking()
            .Where(line =>
                line.OrganizationId == organizationId
                && line.BranchId == branchId
                && line.SalesOrderLineId != null
                && distinctOrderLineIds.Contains(line.SalesOrderLineId.Value)
                && line.InventoryTxn.OrganizationId == organizationId
                && line.InventoryTxn.BranchId == branchId
                && line.InventoryTxn.TransactionType == InventoryTransactionType.SALE_ISSUE
                && line.InventoryTxn.Status == InventoryTransactionStatus.POSTED
                && line.InventoryTxn.SalesOrderId == salesOrderId)
            .OrderBy(line => line.InventoryTxnLineId)
            .Select(line => new SoldAllocationFact(
                line.SalesOrderLineId!.Value,
                line.ProductId,
                line.LocationId,
                line.BatchId,
                Math.Abs(line.QuantityDeltaBase),
                line.UnitCostBase))
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyDictionary<(Guid InvoiceLineId, Guid BatchId), decimal>> GetAlreadyReturnedQtyByInvoiceLineAndBatchAsync(
        Guid organizationId,
        Guid invoiceId,
        CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty)
        {
            throw new ArgumentException("OrganizationId cannot be empty.", nameof(organizationId));
        }

        if (invoiceId == Guid.Empty)
        {
            throw new ArgumentException("InvoiceId cannot be empty.", nameof(invoiceId));
        }

        // Only POSTED returns reduce remaining returnable batch quantities.
        var groupedRows = await _context.SalesReturnLines
            .AsNoTracking()
            .Where(line =>
                line.OrganizationId == organizationId
                && line.InvoiceId == invoiceId
                && line.SalesReturn.OrganizationId == organizationId
                && line.SalesReturn.InvoiceId == invoiceId
                && line.SalesReturn.Status == SalesReturnStatus.POSTED)
            .GroupBy(line => new { line.InvoiceLineId, line.BatchId })
            .Select(group => new
            {
                group.Key.InvoiceLineId,
                group.Key.BatchId,
                ReturnedQtyBase = group.Sum(line => line.QuantityBase)
            })
            .ToListAsync(ct);

        return groupedRows.ToDictionary(
            row => (row.InvoiceLineId, row.BatchId),
            row => row.ReturnedQtyBase);
    }

    public async Task<IReadOnlyDictionary<Guid, (decimal ReturnedQtyBase, decimal RefundedAmount)>> GetAlreadyReturnedTotalsByInvoiceLineAsync(
        Guid organizationId,
        Guid invoiceId,
        CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty)
        {
            throw new ArgumentException("OrganizationId cannot be empty.", nameof(organizationId));
        }

        if (invoiceId == Guid.Empty)
        {
            throw new ArgumentException("InvoiceId cannot be empty.", nameof(invoiceId));
        }

        var groupedRows = await _context.SalesReturnLines
            .AsNoTracking()
            .Where(line =>
                line.OrganizationId == organizationId
                && line.InvoiceId == invoiceId
                && line.SalesReturn.OrganizationId == organizationId
                && line.SalesReturn.InvoiceId == invoiceId
                && line.SalesReturn.Status == SalesReturnStatus.POSTED)
            .GroupBy(line => line.InvoiceLineId)
            .Select(group => new
            {
                InvoiceLineId = group.Key,
                ReturnedQtyBase = group.Sum(line => line.QuantityBase),
                RefundedAmount = group.Sum(line => line.RefundAmount)
            })
            .ToListAsync(ct);

        return groupedRows.ToDictionary(
            row => row.InvoiceLineId,
            row => (row.ReturnedQtyBase, row.RefundedAmount));
    }

    public async Task<IReadOnlyDictionary<Guid, decimal>> GetAlreadyReturnedNonRefundedQtyByInvoiceLineAsync(
        Guid organizationId,
        Guid invoiceId,
        CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty)
        {
            throw new ArgumentException("OrganizationId cannot be empty.", nameof(organizationId));
        }

        if (invoiceId == Guid.Empty)
        {
            throw new ArgumentException("InvoiceId cannot be empty.", nameof(invoiceId));
        }

        var groupedRows = await _context.SalesReturnLines
            .AsNoTracking()
            .Where(line =>
                line.OrganizationId == organizationId
                && line.InvoiceId == invoiceId
                && line.SalesReturn.OrganizationId == organizationId
                && line.SalesReturn.InvoiceId == invoiceId
                && line.SalesReturn.Status == SalesReturnStatus.POSTED
                && line.SalesReturn.RefundStatus == SalesRefundStatus.NOT_REFUNDED)
            .GroupBy(line => line.InvoiceLineId)
            .Select(group => new
            {
                InvoiceLineId = group.Key,
                NonRefundedQtyBase = group.Sum(line => line.QuantityBase)
            })
            .ToListAsync(ct);

        return groupedRows.ToDictionary(row => row.InvoiceLineId, row => row.NonRefundedQtyBase);
    }

    public async Task<ApproverCandidate?> GetApproverCandidateAsync(
        Guid organizationId,
        Guid employeeId,
        CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty)
        {
            throw new ArgumentException("OrganizationId cannot be empty.", nameof(organizationId));
        }

        if (employeeId == Guid.Empty)
        {
            throw new ArgumentException("EmployeeId cannot be empty.", nameof(employeeId));
        }

        // Project scalar authorization fields directly instead of Include(Employee) so we avoid
        // loading owned Employee.Address value-object columns in both PostgreSQL and EF InMemory.
        var candidate = await _context.UserAccounts
            .AsNoTracking()
            .Where(account => account.OrganizationId == organizationId && account.EmployeeId == employeeId)
            .Select(account => new
            {
                account.EmployeeId,
                account.UserId,
                account.Role,
                account.BranchScope,
                IsEmployeeActive = account.Employee.IsActive,
                IsUserActive = account.IsActive,
                AssignedBranchIds = account.BranchAccesses.Select(access => access.BranchId).ToList()
            })
            .FirstOrDefaultAsync(ct);

        if (candidate is null)
        {
            return null;
        }

        return new ApproverCandidate(
            candidate.EmployeeId,
            candidate.UserId,
            candidate.Role,
            candidate.BranchScope,
            candidate.IsEmployeeActive,
            candidate.IsUserActive,
            candidate.AssignedBranchIds.ToHashSet());
    }

    public async Task<IReadOnlyDictionary<LocationType, InventoryLocation>> GetActiveBranchLocationsByTypeAsync(
        Guid organizationId,
        Guid branchId,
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

        var activeLocations = await _context.InventoryLocations
            .AsNoTracking()
            .Where(location =>
                location.OrganizationId == organizationId
                && location.BranchId == branchId
                && location.IsActive)
            .OrderBy(location => location.LocationCode)
            .ThenBy(location => location.LocationId)
            .ToListAsync(ct);

        var locationsByType = new Dictionary<LocationType, InventoryLocation>();

        var sellable = SelectPreferredLocation(
            activeLocations,
            LocationType.SELLABLE,
            "MAIN-SELLABLE",
            preferSellableFlag: true);
        if (sellable is not null)
        {
            locationsByType[LocationType.SELLABLE] = sellable;
        }

        var quarantine = SelectPreferredLocation(
            activeLocations,
            LocationType.QUARANTINE,
            "MAIN-QUARANTINE");
        if (quarantine is not null)
        {
            locationsByType[LocationType.QUARANTINE] = quarantine;
        }

        var scrap = SelectPreferredLocation(
            activeLocations,
            LocationType.SCRAP,
            "MAIN-SCRAP");
        if (scrap is not null)
        {
            locationsByType[LocationType.SCRAP] = scrap;
        }

        return locationsByType;
    }

    public async Task<IReadOnlyDictionary<Guid, InventoryLocation>> GetBranchLocationsByIdsAsync(
        Guid organizationId,
        Guid branchId,
        IReadOnlyCollection<Guid> locationIds,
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

        ArgumentNullException.ThrowIfNull(locationIds);

        var distinctLocationIds = locationIds
            .Where(id => id != Guid.Empty)
            .Distinct()
            .ToArray();

        if (distinctLocationIds.Length == 0)
        {
            return new Dictionary<Guid, InventoryLocation>();
        }

        return await _context.InventoryLocations
            .AsNoTracking()
            .Where(location =>
                location.OrganizationId == organizationId
                && location.BranchId == branchId
                && distinctLocationIds.Contains(location.LocationId))
            .ToDictionaryAsync(location => location.LocationId, ct);
    }

    public async Task AddReturnArtifactsAsync(
        SalesReturn salesReturn,
        SalesRefund? salesRefund,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(salesReturn);

        await _context.SalesReturns.AddAsync(salesReturn, ct);

        if (salesRefund is not null)
        {
            await _context.SalesRefunds.AddAsync(salesRefund, ct);
        }
    }

    // Prefer canonical MAIN-* branch default locations (and sellable flag for SELLABLE)
    // before falling back deterministically by ordinal LocationCode and LocationId.
    private static InventoryLocation? SelectPreferredLocation(
        IReadOnlyList<InventoryLocation> activeLocations,
        LocationType locationType,
        string preferredCode,
        bool preferSellableFlag = false)
    {
        return activeLocations
            .Where(location => location.LocationType == locationType)
            .OrderByDescending(location => string.Equals(location.LocationCode, preferredCode, StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(location => preferSellableFlag && location.IsSellable)
            .ThenBy(location => location.LocationCode, StringComparer.Ordinal)
            .ThenBy(location => location.LocationId)
            .FirstOrDefault();
    }
}

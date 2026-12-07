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

        var returnLineRows = await _context.SalesReturnLines
            .AsNoTracking()
            .Where(line =>
                line.OrganizationId == organizationId
                && line.InvoiceId == invoiceId
                && line.SalesReturn.OrganizationId == organizationId
                && line.SalesReturn.InvoiceId == invoiceId
                && line.SalesReturn.Status == SalesReturnStatus.POSTED)
            .OrderBy(line => line.ReturnId)
            .ThenBy(line => line.ReturnLineId)
            .Select(line => new
            {
                line.ReturnId,
                line.ReturnLineId,
                line.InvoiceLineId,
                line.QuantityBase,
                LineRefundAmount = line.RefundAmount,
                ReturnRefundStatus = line.SalesReturn.RefundStatus,
                ReturnRefundAmount = line.SalesReturn.RefundAmount
            })
            .ToListAsync(ct);

        Dictionary<Guid, (decimal QuantityBase, decimal LineTotal)>? invoiceLineLookup = null;
        var totalsByInvoiceLine = new Dictionary<Guid, (decimal ReturnedQtyBase, decimal RefundedAmount)>();

        foreach (var returnGroup in returnLineRows.GroupBy(row => row.ReturnId))
        {
            var rows = returnGroup.ToList();
            var headerStatus = rows[0].ReturnRefundStatus;
            var headerRefundAmount = rows[0].ReturnRefundAmount;
            var explicitLineRefundSum = Math.Round(rows.Sum(row => row.LineRefundAmount), 2, MidpointRounding.AwayFromZero);

            if (headerStatus == SalesRefundStatus.NOT_REFUNDED)
            {
                foreach (var row in rows)
                {
                    totalsByInvoiceLine.TryGetValue(row.InvoiceLineId, out var existing);
                    totalsByInvoiceLine[row.InvoiceLineId] = (existing.ReturnedQtyBase + row.QuantityBase, existing.RefundedAmount);
                }
            }
            else if (explicitLineRefundSum > 0m || headerRefundAmount <= 0m)
            {
                foreach (var row in rows)
                {
                    totalsByInvoiceLine.TryGetValue(row.InvoiceLineId, out var existing);
                    totalsByInvoiceLine[row.InvoiceLineId] = (
                        existing.ReturnedQtyBase + row.QuantityBase,
                        Math.Round(existing.RefundedAmount + row.LineRefundAmount, 2, MidpointRounding.AwayFromZero));
                }
            }
            else
            {
                // Deferred refund settled later: SALES_RETURN_LINE is immutable (line refund_amount = 0),
                // so attribute headerRefundAmount proportionally across the return's lines by invoice-line value.
                invoiceLineLookup ??= await _context.SalesInvoiceLines
                    .AsNoTracking()
                    .Where(il => il.OrganizationId == organizationId && il.InvoiceId == invoiceId)
                    .Select(il => new { il.InvoiceLineId, il.QuantityBase, il.LineTotal })
                    .ToDictionaryAsync(il => il.InvoiceLineId, il => (il.QuantityBase, il.LineTotal), ct);

                var nominalWeights = rows
                    .Select(row => invoiceLineLookup.TryGetValue(row.InvoiceLineId, out var il) && il.QuantityBase > 0m
                        ? il.LineTotal * (row.QuantityBase / il.QuantityBase)
                        : row.QuantityBase)
                    .ToArray();
                decimal totalWeight = nominalWeights.Sum();
                decimal remainingToDistribute = headerRefundAmount;

                for (int index = 0; index < rows.Count; index++)
                {
                    var row = rows[index];
                    decimal attributedRefund;
                    if (index == rows.Count - 1)
                    {
                        attributedRefund = remainingToDistribute;
                    }
                    else if (totalWeight > 0m)
                    {
                        decimal share = Math.Round(
                            headerRefundAmount * (nominalWeights[index] / totalWeight),
                            2,
                            MidpointRounding.AwayFromZero);
                        attributedRefund = Math.Clamp(share, 0m, remainingToDistribute);
                        remainingToDistribute = Math.Round(remainingToDistribute - attributedRefund, 2, MidpointRounding.AwayFromZero);
                    }
                    else
                    {
                        attributedRefund = 0m;
                    }

                    totalsByInvoiceLine.TryGetValue(row.InvoiceLineId, out var existing);
                    totalsByInvoiceLine[row.InvoiceLineId] = (
                        existing.ReturnedQtyBase + row.QuantityBase,
                        Math.Round(existing.RefundedAmount + attributedRefund, 2, MidpointRounding.AwayFromZero));
                }
            }
        }

        return totalsByInvoiceLine;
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

    public async Task<(Guid InvoiceId, Guid BranchId)?> GetReturnHeaderKeysAsync(
        Guid organizationId,
        Guid returnId,
        CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty)
        {
            throw new ArgumentException("OrganizationId cannot be empty.", nameof(organizationId));
        }

        if (returnId == Guid.Empty)
        {
            throw new ArgumentException("ReturnId cannot be empty.", nameof(returnId));
        }

        var row = await _context.SalesReturns
            .AsNoTracking()
            .Where(salesReturn => salesReturn.OrganizationId == organizationId && salesReturn.ReturnId == returnId)
            .Select(salesReturn => new { salesReturn.InvoiceId, salesReturn.BranchId })
            .SingleOrDefaultAsync(ct);

        return row is null ? null : (row.InvoiceId, row.BranchId);
    }

    public async Task<SalesReturn?> GetReturnForRefundUpdateAsync(
        Guid organizationId,
        Guid returnId,
        CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty)
        {
            throw new ArgumentException("OrganizationId cannot be empty.", nameof(organizationId));
        }

        if (returnId == Guid.Empty)
        {
            throw new ArgumentException("ReturnId cannot be empty.", nameof(returnId));
        }

        SalesReturn? salesReturn;

        if (_context.Database.IsRelational())
        {
            // Top-level FromSqlInterpolated acquires a row-level FOR UPDATE lock on SALES_RETURN under FORCE RLS.
            var returns = await _context.SalesReturns
                .FromSqlInterpolated(
                    $@"SELECT *
                       FROM sales.""SALES_RETURN""
                       WHERE organization_id = {organizationId}
                         AND return_id = {returnId}
                       FOR UPDATE")
                .IgnoreQueryFilters()
                .ToListAsync(ct);

            salesReturn = returns.SingleOrDefault();
        }
        else
        {
            salesReturn = await _context.SalesReturns
                .AsTracking()
                .SingleOrDefaultAsync(
                    candidate => candidate.OrganizationId == organizationId && candidate.ReturnId == returnId,
                    ct);
        }

        if (salesReturn is null)
        {
            return null;
        }

        // Load tracked lines and existing refunds so EF Core relationship fixup populates navigation collections.
        await _context.SalesReturnLines
            .AsTracking()
            .Where(line => line.OrganizationId == organizationId && line.ReturnId == returnId)
            .OrderBy(line => line.ReturnLineId)
            .ToListAsync(ct);

        await _context.SalesRefunds
            .AsTracking()
            .Where(refund => refund.OrganizationId == organizationId && refund.SalesReturnId == returnId)
            .OrderBy(refund => refund.RefundedAt)
            .ThenBy(refund => refund.RefundId)
            .ToListAsync(ct);

        return salesReturn;
    }

    public async Task AddSalesRefundAsync(SalesRefund salesRefund, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(salesRefund);
        await _context.SalesRefunds.AddAsync(salesRefund, ct);
    }

    public async Task<(Guid? ReturnStockTxnId, Guid? ScrapOutTxnId)> GetLinkedReturnInventoryTxnIdsAsync(
        Guid organizationId,
        Guid returnId,
        CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty)
        {
            throw new ArgumentException("OrganizationId cannot be empty.", nameof(organizationId));
        }

        if (returnId == Guid.Empty)
        {
            throw new ArgumentException("ReturnId cannot be empty.", nameof(returnId));
        }

        var txns = await _context.InventoryTxns
            .AsNoTracking()
            .Where(txn => txn.OrganizationId == organizationId && txn.SalesReturnId == returnId)
            .OrderBy(txn => txn.PostedAt)
            .ThenBy(txn => txn.InventoryTxnId)
            .Select(txn => new { txn.InventoryTxnId, txn.TransactionType })
            .ToListAsync(ct);

        Guid? returnStockTxnId = txns
            .FirstOrDefault(txn => txn.TransactionType == InventoryTransactionType.SALES_RETURN_IN)?.InventoryTxnId;
        Guid? scrapOutTxnId = txns
            .FirstOrDefault(txn => txn.TransactionType == InventoryTransactionType.SCRAP_OUT)?.InventoryTxnId;

        return (returnStockTxnId, scrapOutTxnId);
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

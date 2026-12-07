namespace PharmacyERP.Infrastructure.Persistence.Repositories.Sales;

/// <summary>
/// Read-only EF Core query repository for <see cref="SalesReturn"/> listings and detail projections.
/// Resolves historical catalog, batch, location, and employee names without filtering on <c>IsActive</c>
/// so deactivated entities on past returns continue to render accurately.
/// </summary>
public sealed class SalesReturnQueryRepository : ISalesReturnQueryRepository
{
    private const int DefaultPageSize = 25;
    private const int MaxPageSize = 200;

    private readonly PharmacyDbContext _dbContext;

    public SalesReturnQueryRepository(PharmacyDbContext dbContext)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
    }

    /// <inheritdoc />
    public async Task<PagedResult<SalesReturnSummaryDto>> GetPagedAsync(
        Guid organizationId,
        IReadOnlyCollection<Guid>? allowedBranchIds,
        SalesReturnQueryFilter filter,
        CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty)
        {
            throw new ArgumentException("OrganizationId cannot be empty.", nameof(organizationId));
        }

        ArgumentNullException.ThrowIfNull(filter);

        int safePage = filter.Page < 1 ? 1 : filter.Page;
        int safePageSize = filter.PageSize < 1 ? DefaultPageSize : Math.Min(filter.PageSize, MaxPageSize);

        // Short-circuit immediately when an ASSIGNED-scope caller has zero permitted branches.
        Guid[]? scopedBranchIds = null;
        if (allowedBranchIds is not null)
        {
            if (allowedBranchIds.Count == 0)
            {
                return new PagedResult<SalesReturnSummaryDto>(
                    Array.Empty<SalesReturnSummaryDto>(),
                    safePage,
                    safePageSize,
                    0);
            }

            scopedBranchIds = allowedBranchIds
                .Where(branchId => branchId != Guid.Empty)
                .Distinct()
                .ToArray();

            if (scopedBranchIds.Length == 0)
            {
                return new PagedResult<SalesReturnSummaryDto>(
                    Array.Empty<SalesReturnSummaryDto>(),
                    safePage,
                    safePageSize,
                    0);
            }
        }

        IQueryable<SalesReturn> query = _dbContext.SalesReturns
            .AsNoTracking()
            .Where(salesReturn => salesReturn.OrganizationId == organizationId);

        if (scopedBranchIds is not null)
        {
            query = query.Where(salesReturn => scopedBranchIds.Contains(salesReturn.BranchId));
        }

        if (filter.BranchId.HasValue)
        {
            query = query.Where(salesReturn => salesReturn.BranchId == filter.BranchId.Value);
        }

        if (filter.InvoiceId.HasValue)
        {
            query = query.Where(salesReturn => salesReturn.InvoiceId == filter.InvoiceId.Value);
        }

        if (filter.FromDate.HasValue)
        {
            query = query.Where(salesReturn => salesReturn.ReceivedAt >= filter.FromDate.Value);
        }

        if (filter.ToDate.HasValue)
        {
            query = query.Where(salesReturn => salesReturn.ReceivedAt <= filter.ToDate.Value);
        }

        int totalCount = await query.CountAsync(ct);
        long offset = (long)(safePage - 1) * safePageSize;
        if (totalCount == 0 || offset >= totalCount)
        {
            return new PagedResult<SalesReturnSummaryDto>(
                Array.Empty<SalesReturnSummaryDto>(),
                safePage,
                safePageSize,
                totalCount);
        }

        var items = await query
            .OrderByDescending(salesReturn => salesReturn.ReceivedAt)
            .ThenByDescending(salesReturn => salesReturn.ReturnId)
            .Skip((int)offset)
            .Take(safePageSize)
            .Select(salesReturn => new SalesReturnSummaryDto(
                salesReturn.ReturnId,
                salesReturn.BranchId,
                salesReturn.InvoiceId,
                salesReturn.Invoice.InvoiceNo,
                salesReturn.ReturnNo,
                salesReturn.Status,
                salesReturn.ReasonCode,
                salesReturn.RefundAmount,
                salesReturn.RefundStatus,
                salesReturn.ReceivedByEmployeeId,
                salesReturn.ApprovedByEmployeeId,
                salesReturn.ReceivedAt))
            .ToListAsync(ct);

        return new PagedResult<SalesReturnSummaryDto>(items, safePage, safePageSize, totalCount);
    }

    /// <inheritdoc />
    public async Task<SalesReturnDetailDto?> GetDetailByIdAsync(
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

        // Split query avoids Cartesian multiplication across Lines and Refunds while keeping read-only tracking off.
        var salesReturn = await _dbContext.SalesReturns
            .AsNoTracking()
            .AsSplitQuery()
            .Include(sr => sr.Invoice)
            .Include(sr => sr.Lines.OrderBy(line => line.ReturnLineId))
            .Include(sr => sr.Refunds.OrderBy(refund => refund.RefundedAt).ThenBy(refund => refund.RefundId))
            .FirstOrDefaultAsync(
                sr => sr.OrganizationId == organizationId && sr.ReturnId == returnId,
                ct);

        if (salesReturn is null)
        {
            return null;
        }

        // Sequential awaits on DbContext (never Task.WhenAll): EF Core DbContext is not thread-safe.
        var stockMovements = await _dbContext.InventoryTxns
            .AsNoTracking()
            .Where(txn => txn.OrganizationId == organizationId && txn.SalesReturnId == returnId)
            .OrderBy(txn => txn.PostedAt)
            .ThenBy(txn => txn.InventoryTxnId)
            .Select(txn => new SalesReturnStockMovementDto(
                txn.InventoryTxnId,
                txn.TransactionNo,
                txn.TransactionType,
                txn.Status,
                txn.PostedAt))
            .ToListAsync(ct);

        Guid[] productIds = salesReturn.Lines
            .Select(line => line.ProductId)
            .Distinct()
            .ToArray();

        Guid[] batchIds = salesReturn.Lines
            .Select(line => line.BatchId)
            .Distinct()
            .ToArray();

        Guid[] locationIds = salesReturn.Lines
            .Select(line => line.DestinationLocationId)
            .Distinct()
            .ToArray();

        var employeeIdSet = new HashSet<Guid> { salesReturn.ReceivedByEmployeeId };
        if (salesReturn.ApprovedByEmployeeId.HasValue)
        {
            employeeIdSet.Add(salesReturn.ApprovedByEmployeeId.Value);
        }

        foreach (var refund in salesReturn.Refunds)
        {
            employeeIdSet.Add(refund.ProcessedByEmployeeId);
        }

        Guid[] employeeIds = employeeIdSet.ToArray();

        // Historical lookups intentionally omit IsActive filters so deactivated products,
        // locations, and employees remain resolvable on archived sales returns.
        Dictionary<Guid, (string Sku, string Name)> productLookup = productIds.Length == 0
            ? new Dictionary<Guid, (string Sku, string Name)>()
            : await _dbContext.Products
                .AsNoTracking()
                .Where(product => product.OrganizationId == organizationId && productIds.Contains(product.ProductId))
                .Select(product => new { product.ProductId, product.Sku, product.Name })
                .ToDictionaryAsync(product => product.ProductId, product => (product.Sku, product.Name), ct);

        Dictionary<Guid, string> batchLookup = batchIds.Length == 0
            ? new Dictionary<Guid, string>()
            : await _dbContext.InventoryBatches
                .AsNoTracking()
                .Where(batch => batch.OrganizationId == organizationId && batchIds.Contains(batch.BatchId))
                .Select(batch => new { batch.BatchId, batch.BatchNumber })
                .ToDictionaryAsync(batch => batch.BatchId, batch => batch.BatchNumber, ct);

        Dictionary<Guid, string> locationLookup = locationIds.Length == 0
            ? new Dictionary<Guid, string>()
            : await _dbContext.InventoryLocations
                .AsNoTracking()
                .Where(location => location.OrganizationId == organizationId && locationIds.Contains(location.LocationId))
                .Select(location => new { location.LocationId, location.LocationCode })
                .ToDictionaryAsync(location => location.LocationId, location => location.LocationCode, ct);

        Dictionary<Guid, string> employeeLookup = employeeIds.Length == 0
            ? new Dictionary<Guid, string>()
            : await _dbContext.Employees
                .AsNoTracking()
                .Where(employee => employee.OrganizationId == organizationId && employeeIds.Contains(employee.EmployeeId))
                .Select(employee => new { employee.EmployeeId, employee.FullName })
                .ToDictionaryAsync(employee => employee.EmployeeId, employee => employee.FullName, ct);

        var lineDetails = salesReturn.Lines
            .OrderBy(line => line.ReturnLineId)
            .Select(line =>
            {
                bool hasProduct = productLookup.TryGetValue(line.ProductId, out var productInfo);
                batchLookup.TryGetValue(line.BatchId, out string? batchNumber);
                locationLookup.TryGetValue(line.DestinationLocationId, out string? locationCode);

                return new SalesReturnLineDetailDto(
                    line.ReturnLineId,
                    line.InvoiceLineId,
                    line.ProductId,
                    hasProduct ? productInfo.Sku : null,
                    hasProduct ? productInfo.Name : null,
                    line.BatchId,
                    batchNumber,
                    line.DestinationLocationId,
                    locationCode,
                    line.QuantityBase,
                    line.RefundAmount,
                    line.Disposition);
            })
            .ToArray();

        var refundSummaries = salesReturn.Refunds
            .OrderBy(refund => refund.RefundedAt)
            .ThenBy(refund => refund.RefundId)
            .Select(refund =>
            {
                employeeLookup.TryGetValue(refund.ProcessedByEmployeeId, out string? processedByName);

                return new SalesReturnRefundSummaryDto(
                    refund.RefundId,
                    refund.ProcessedByEmployeeId,
                    processedByName,
                    refund.Amount,
                    refund.Method,
                    refund.RefundedAt);
            })
            .ToArray();

        employeeLookup.TryGetValue(salesReturn.ReceivedByEmployeeId, out string? receivedByName);
        string? approvedByName = null;
        if (salesReturn.ApprovedByEmployeeId.HasValue)
        {
            employeeLookup.TryGetValue(salesReturn.ApprovedByEmployeeId.Value, out approvedByName);
        }

        return new SalesReturnDetailDto(
            salesReturn.ReturnId,
            salesReturn.OrganizationId,
            salesReturn.BranchId,
            salesReturn.InvoiceId,
            salesReturn.Invoice?.InvoiceNo,
            salesReturn.ReturnNo,
            salesReturn.Status,
            salesReturn.ReasonCode,
            salesReturn.ReceivedByEmployeeId,
            receivedByName,
            salesReturn.ApprovedByEmployeeId,
            approvedByName,
            salesReturn.RefundAmount,
            salesReturn.RefundStatus,
            salesReturn.IdempotencyKey,
            salesReturn.ReceivedAt,
            lineDetails,
            stockMovements,
            refundSummaries);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<EligibleReturnApproverDto>> GetEligibleApproversAsync(
        Guid organizationId,
        Guid branchId,
        Guid? excludeEmployeeId,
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

        // Project strictly non-PII scalar fields (omitting email, phone, address, and username)
        // and filter active Admin/Pharmacist accounts authorized for the requested branch.
        return await _dbContext.UserAccounts
            .AsNoTracking()
            .Where(account =>
                account.OrganizationId == organizationId
                && account.IsActive
                && account.Employee.OrganizationId == organizationId
                && account.Employee.IsActive
                && (account.Role == UserRole.Admin || account.Role == UserRole.Pharmacist)
                && (account.BranchScope == BranchScope.ALL
                    || account.BranchAccesses.Any(access =>
                        access.OrganizationId == organizationId && access.BranchId == branchId))
                && (!excludeEmployeeId.HasValue || account.EmployeeId != excludeEmployeeId.Value))
            .OrderBy(account => account.Employee.FullName)
            .ThenBy(account => account.EmployeeId)
            .Select(account => new EligibleReturnApproverDto(
                account.EmployeeId,
                account.Employee.FullName,
                account.Role,
                account.Employee.JobTitle))
            .ToListAsync(ct);
    }
}

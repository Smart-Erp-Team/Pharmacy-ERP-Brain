using System.Globalization;

using PharmacyERP.Application.Features.Inventory.DTOs;
using PharmacyERP.Application.Features.Purchasing.DTOs;
using PharmacyERP.Application.Features.Purchasing.Repositories.Interfaces;

namespace PharmacyERP.Infrastructure.Persistence.Repositories.Purchasing;

/// <summary>
/// EF Core repository for Stage 3 vendor return commands and read queries.
/// Preserves historical supplier, branch, employee, product, batch, and location labels on
/// read projections by omitting <c>IsActive</c> filters, and uses sequential awaits on <see cref="PharmacyDbContext"/>.
/// </summary>
public sealed class VendorReturnRepository : IVendorReturnRepository
{
    private const int MaxPageSize = 200;
    private const int MaxNumberGenerationAttempts = 5;

    private readonly PharmacyDbContext _context;

    /// <summary>
    /// Initializes a new instance of <see cref="VendorReturnRepository"/>.
    /// </summary>
    public VendorReturnRepository(PharmacyDbContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
    }

    /// <inheritdoc />
    public async Task<VendorReturn?> GetByIdForUpdateAsync(
        Guid organizationId,
        Guid vendorReturnId,
        CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty)
        {
            throw new ArgumentException("OrganizationId cannot be empty.", nameof(organizationId));
        }

        if (vendorReturnId == Guid.Empty)
        {
            throw new ArgumentException("VendorReturnId cannot be empty.", nameof(vendorReturnId));
        }

        // Return an uncommitted draft already staged in the current unit of work before querying the database.
        var localAdded = _context.VendorReturns.Local.FirstOrDefault(vendorReturn =>
            vendorReturn.OrganizationId == organizationId
            && vendorReturn.VendorReturnId == vendorReturnId
            && _context.Entry(vendorReturn).State == EntityState.Added);
        if (localAdded is not null)
        {
            return localAdded;
        }

        VendorReturn? vendorReturn;

        if (_context.Database.IsRelational())
        {
            // Keep FromSqlInterpolated at the top level (no Include, FirstOrDefaultAsync, or global query filter)
            // so PostgreSQL executes a direct SELECT ... FOR UPDATE on VENDOR_RETURN under FORCE RLS.
            var returns = await _context.VendorReturns
                .FromSqlInterpolated(
                    $@"SELECT *
                       FROM purchasing.""VENDOR_RETURN""
                       WHERE organization_id = {organizationId}
                         AND vendor_return_id = {vendorReturnId}
                       FOR UPDATE")
                .IgnoreQueryFilters()
                .ToListAsync(ct);

            vendorReturn = returns.SingleOrDefault();
            if (vendorReturn is null)
            {
                return null;
            }

            // Load tracked lines in deterministic VendorReturnLineId order so EF Core relationship fixup
            // populates vendorReturn.Lines while preserving change tracking for draft edits or posting.
            await _context.VendorReturnLines
                .AsTracking()
                .Where(line => line.OrganizationId == organizationId && line.VendorReturnId == vendorReturnId)
                .OrderBy(line => line.VendorReturnLineId)
                .ToListAsync(ct);

            return vendorReturn;
        }

        return await _context.VendorReturns
            .AsTracking()
            .Include(vr => vr.Lines.OrderBy(line => line.VendorReturnLineId))
            .SingleOrDefaultAsync(
                vr => vr.OrganizationId == organizationId && vr.VendorReturnId == vendorReturnId,
                ct);
    }

    /// <inheritdoc />
    public async Task<VendorReturnDto?> GetByIdWithDetailsAsync(
        Guid organizationId,
        Guid vendorReturnId,
        CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty)
        {
            throw new ArgumentException("OrganizationId cannot be empty.", nameof(organizationId));
        }

        if (vendorReturnId == Guid.Empty)
        {
            throw new ArgumentException("VendorReturnId cannot be empty.", nameof(vendorReturnId));
        }

        var vendorReturn = await _context.VendorReturns
            .AsNoTracking()
            .AsSplitQuery()
            .Include(vr => vr.Lines.OrderBy(line => line.VendorReturnLineId))
            .FirstOrDefaultAsync(
                vr => vr.OrganizationId == organizationId && vr.VendorReturnId == vendorReturnId,
                ct);

        if (vendorReturn is null)
        {
            return null;
        }

        // Sequential awaits on DbContext (never Task.WhenAll): EF Core DbContext is not thread-safe.
        // Historical lookups intentionally omit IsActive filters so deactivated master records remain visible.
        var supplier = await _context.Suppliers
            .AsNoTracking()
            .Where(s => s.OrganizationId == organizationId && s.SupplierId == vendorReturn.SupplierId)
            .Select(s => new { s.SupplierCode, s.LegalName })
            .FirstOrDefaultAsync(ct);

        string? branchName = await _context.Branches
            .AsNoTracking()
            .Where(b => b.OrganizationId == organizationId && b.BranchId == vendorReturn.BranchId)
            .Select(b => b.Name)
            .FirstOrDefaultAsync(ct);

        string? employeeName = await _context.Employees
            .AsNoTracking()
            .Where(e => e.OrganizationId == organizationId && e.EmployeeId == vendorReturn.CreatedByEmployeeId)
            .Select(e => e.FullName)
            .FirstOrDefaultAsync(ct);

        var linkedTxn = await _context.InventoryTxns
            .AsNoTracking()
            .AsSplitQuery()
            .Include(txn => txn.Lines.OrderBy(line => line.InventoryTxnLineId))
            .FirstOrDefaultAsync(
                txn => txn.OrganizationId == organizationId
                    && txn.BranchId == vendorReturn.BranchId
                    && txn.VendorReturnId == vendorReturnId
                    && txn.TransactionType == InventoryTransactionType.VENDOR_RETURN_OUT
                    && txn.Status == InventoryTransactionStatus.POSTED,
                ct);

        Guid[] productIds = vendorReturn.Lines
            .Select(line => line.ProductId)
            .Distinct()
            .ToArray();

        var batchIdSet = vendorReturn.Lines
            .Select(line => line.BatchId)
            .ToHashSet();
        if (linkedTxn is not null)
        {
            foreach (var txnLine in linkedTxn.Lines)
            {
                batchIdSet.Add(txnLine.BatchId);
            }
        }

        Guid[] batchIds = batchIdSet.ToArray();

        Guid[] locationIds = vendorReturn.Lines
            .Select(line => line.LocationId)
            .Distinct()
            .ToArray();

        Dictionary<Guid, (string Sku, string Name)> productLookup = productIds.Length == 0
            ? new Dictionary<Guid, (string Sku, string Name)>()
            : await _context.Products
                .AsNoTracking()
                .Where(p => p.OrganizationId == organizationId && productIds.Contains(p.ProductId))
                .Select(p => new { p.ProductId, p.Sku, p.Name })
                .ToDictionaryAsync(p => p.ProductId, p => (p.Sku, p.Name), ct);

        Dictionary<Guid, (string BatchNumber, DateOnly? ExpiresOn)> batchLookup = batchIds.Length == 0
            ? new Dictionary<Guid, (string BatchNumber, DateOnly? ExpiresOn)>()
            : await _context.InventoryBatches
                .AsNoTracking()
                .Where(b => b.OrganizationId == organizationId && batchIds.Contains(b.BatchId))
                .Select(b => new { b.BatchId, b.BatchNumber, b.ExpiresOn })
                .ToDictionaryAsync(b => b.BatchId, b => (b.BatchNumber, b.ExpiresOn), ct);

        Dictionary<Guid, string> locationLookup = locationIds.Length == 0
            ? new Dictionary<Guid, string>()
            : await _context.InventoryLocations
                .AsNoTracking()
                .Where(l => l.OrganizationId == organizationId && locationIds.Contains(l.LocationId))
                .Select(l => new { l.LocationId, l.LocationCode })
                .ToDictionaryAsync(l => l.LocationId, l => l.LocationCode, ct);

        var lineDtos = vendorReturn.Lines
            .OrderBy(line => line.VendorReturnLineId)
            .Select(line =>
            {
                productLookup.TryGetValue(line.ProductId, out var productInfo);
                batchLookup.TryGetValue(line.BatchId, out var batchInfo);
                locationLookup.TryGetValue(line.LocationId, out string? locationCode);

                return new VendorReturnLineDto(
                    line.VendorReturnLineId,
                    line.PurchaseOrderLineId,
                    line.ProductId,
                    productInfo.Sku ?? string.Empty,
                    productInfo.Name ?? string.Empty,
                    line.BatchId,
                    batchInfo.BatchNumber ?? string.Empty,
                    batchInfo.ExpiresOn,
                    line.LocationId,
                    locationCode ?? string.Empty,
                    line.QuantityBase,
                    line.UnitCostSnapshot,
                    line.ReasonCode);
            })
            .ToArray();

        InventoryTxnDto? inventoryTxnDto = null;
        if (linkedTxn is not null)
        {
            var txnLineDtos = linkedTxn.Lines
                .OrderBy(line => line.InventoryTxnLineId)
                .Select(line =>
                {
                    batchLookup.TryGetValue(line.BatchId, out var batchInfo);

                    return new InventoryTxnLineDto(
                        line.InventoryTxnLineId,
                        line.ProductId,
                        line.LocationId,
                        line.BatchId,
                        batchInfo.BatchNumber ?? string.Empty,
                        line.ProductUomId,
                        line.EnteredQty,
                        line.ConversionSnapshot,
                        line.QuantityDeltaBase,
                        line.UnitCostBase);
                })
                .ToArray();

            inventoryTxnDto = new InventoryTxnDto(
                linkedTxn.InventoryTxnId,
                linkedTxn.OrganizationId,
                linkedTxn.BranchId,
                linkedTxn.TransactionNo,
                linkedTxn.TransactionType,
                linkedTxn.Status,
                linkedTxn.ReasonCode,
                linkedTxn.Note,
                linkedTxn.IdempotencyKey,
                linkedTxn.CreatedByEmployeeId,
                linkedTxn.ReversesInventoryTxnId,
                linkedTxn.PostedAt,
                txnLineDtos);
        }

        return new VendorReturnDto(
            vendorReturn.VendorReturnId,
            vendorReturn.OrganizationId,
            vendorReturn.BranchId,
            branchName ?? string.Empty,
            vendorReturn.SupplierId,
            supplier?.SupplierCode ?? string.Empty,
            supplier?.LegalName ?? string.Empty,
            vendorReturn.CreatedByEmployeeId,
            employeeName ?? string.Empty,
            vendorReturn.ReturnNo,
            vendorReturn.Status,
            vendorReturn.ReasonCode,
            vendorReturn.Note,
            inventoryTxnDto?.InventoryTxnId,
            inventoryTxnDto,
            vendorReturn.RowVersion,
            vendorReturn.CreatedAt,
            vendorReturn.PostedAt,
            lineDtos);
    }

    /// <inheritdoc />
    public async Task<PagedResult<VendorReturnSummaryDto>> GetPagedAsync(
        Guid organizationId,
        VendorReturnQueryFilter filter,
        IReadOnlyCollection<Guid>? allowedBranchIds,
        CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty)
        {
            throw new ArgumentException("OrganizationId cannot be empty.", nameof(organizationId));
        }

        ArgumentNullException.ThrowIfNull(filter);

        int safePage = Math.Max(filter.Page, 1);
        int safePageSize = Math.Clamp(filter.PageSize, 1, MaxPageSize);

        // Short-circuit immediately when a branch-scoped caller has zero valid permitted branches.
        Guid[]? scopedBranchIds = null;
        if (allowedBranchIds is not null)
        {
            scopedBranchIds = allowedBranchIds
                .Where(branchId => branchId != Guid.Empty)
                .Distinct()
                .ToArray();

            if (scopedBranchIds.Length == 0)
            {
                return new PagedResult<VendorReturnSummaryDto>(
                    Array.Empty<VendorReturnSummaryDto>(),
                    safePage,
                    safePageSize,
                    0);
            }
        }

        IQueryable<VendorReturn> query = _context.VendorReturns
            .AsNoTracking()
            .Where(vr => vr.OrganizationId == organizationId);

        if (scopedBranchIds is not null)
        {
            query = query.Where(vr => scopedBranchIds.Contains(vr.BranchId));
        }

        if (filter.BranchId.HasValue)
        {
            query = query.Where(vr => vr.BranchId == filter.BranchId.Value);
        }

        if (filter.SupplierId.HasValue)
        {
            query = query.Where(vr => vr.SupplierId == filter.SupplierId.Value);
        }

        if (filter.Status.HasValue)
        {
            query = query.Where(vr => vr.Status == filter.Status.Value);
        }

        if (filter.FromDate.HasValue)
        {
            var fromUtc = new DateTimeOffset(filter.FromDate.Value.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
            query = query.Where(vr => vr.CreatedAt >= fromUtc);
        }

        if (filter.ToDate.HasValue && filter.ToDate.Value < DateOnly.MaxValue)
        {
            var toExclusiveUtc = new DateTimeOffset(
                filter.ToDate.Value.AddDays(1).ToDateTime(TimeOnly.MinValue),
                TimeSpan.Zero);
            query = query.Where(vr => vr.CreatedAt < toExclusiveUtc);
        }

        int totalCount = await query.CountAsync(ct);
        long offset = (long)(safePage - 1) * safePageSize;
        if (totalCount == 0 || offset >= totalCount)
        {
            return new PagedResult<VendorReturnSummaryDto>(
                Array.Empty<VendorReturnSummaryDto>(),
                safePage,
                safePageSize,
                totalCount);
        }

        var pageRows = await query
            .OrderByDescending(vr => vr.CreatedAt)
            .ThenByDescending(vr => vr.VendorReturnId)
            .Skip((int)offset)
            .Take(safePageSize)
            .Select(vr => new
            {
                vr.VendorReturnId,
                vr.OrganizationId,
                vr.BranchId,
                vr.SupplierId,
                vr.ReturnNo,
                vr.Status,
                vr.ReasonCode,
                LineCount = vr.Lines.Count,
                TotalQuantityBase = vr.Lines.Sum(l => (decimal?)l.QuantityBase) ?? 0m,
                vr.CreatedAt,
                vr.PostedAt
            })
            .ToListAsync(ct);

        Guid[] branchIds = pageRows.Select(row => row.BranchId).Distinct().ToArray();
        Guid[] supplierIds = pageRows.Select(row => row.SupplierId).Distinct().ToArray();

        // Historical summary lookups intentionally omit IsActive filters so deactivated branches
        // and suppliers remain visible on historical vendor return listings.
        Dictionary<Guid, string> branchLookup = branchIds.Length == 0
            ? new Dictionary<Guid, string>()
            : await _context.Branches
                .AsNoTracking()
                .Where(b => b.OrganizationId == organizationId && branchIds.Contains(b.BranchId))
                .Select(b => new { b.BranchId, b.Name })
                .ToDictionaryAsync(b => b.BranchId, b => b.Name, ct);

        Dictionary<Guid, (string SupplierCode, string LegalName)> supplierLookup = supplierIds.Length == 0
            ? new Dictionary<Guid, (string SupplierCode, string LegalName)>()
            : await _context.Suppliers
                .AsNoTracking()
                .Where(s => s.OrganizationId == organizationId && supplierIds.Contains(s.SupplierId))
                .Select(s => new { s.SupplierId, s.SupplierCode, s.LegalName })
                .ToDictionaryAsync(s => s.SupplierId, s => (s.SupplierCode, s.LegalName), ct);

        var items = pageRows
            .Select(row =>
            {
                branchLookup.TryGetValue(row.BranchId, out string? branchName);
                supplierLookup.TryGetValue(row.SupplierId, out var supplierInfo);

                return new VendorReturnSummaryDto(
                    row.VendorReturnId,
                    row.OrganizationId,
                    row.BranchId,
                    branchName ?? string.Empty,
                    row.SupplierId,
                    supplierInfo.SupplierCode ?? string.Empty,
                    supplierInfo.LegalName ?? string.Empty,
                    row.ReturnNo,
                    row.Status,
                    row.ReasonCode,
                    row.LineCount,
                    row.TotalQuantityBase,
                    row.CreatedAt,
                    row.PostedAt);
            })
            .ToArray();

        return new PagedResult<VendorReturnSummaryDto>(items, safePage, safePageSize, totalCount);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<Guid, PurchaseOrderLineReturnContext>> GetPurchaseOrderLineReturnContextAsync(
        Guid organizationId,
        IReadOnlyCollection<Guid> poLineIds,
        CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty)
        {
            throw new ArgumentException("OrganizationId cannot be empty.", nameof(organizationId));
        }

        ArgumentNullException.ThrowIfNull(poLineIds);

        Guid[] distinctPoLineIds = poLineIds
            .Where(id => id != Guid.Empty)
            .Distinct()
            .ToArray();

        if (distinctPoLineIds.Length == 0)
        {
            return new Dictionary<Guid, PurchaseOrderLineReturnContext>();
        }

        var rows = await _context.PurchaseOrderLines
            .AsNoTracking()
            .Where(line =>
                line.OrganizationId == organizationId
                && distinctPoLineIds.Contains(line.PoLineId)
                && line.PurchaseOrder.OrganizationId == organizationId)
            .Select(line => new PurchaseOrderLineReturnContext(
                line.PoLineId,
                line.PurchaseOrderId,
                line.PurchaseOrder.SupplierId,
                line.PurchaseOrder.BranchId,
                line.ProductId,
                line.ReceivedQtyBase))
            .ToListAsync(ct);

        return rows.ToDictionary(row => row.PoLineId);
    }

    /// <inheritdoc />
    public Task LockPurchaseOrderLinesForUpdateAsync(
        Guid organizationId,
        IReadOnlyCollection<Guid> poLineIds,
        CancellationToken ct = default)
        => LockPurchaseOrderLinesForUpdateCoreAsync(_context, organizationId, poLineIds, ct);

    /// <inheritdoc />
    public Task<IReadOnlyDictionary<(Guid PoLineId, Guid BatchId, Guid LocationId), TupleReturnEligibilityFact>> GetCumulativeReceivedAndReturnedByTupleAsync(
        Guid organizationId,
        Guid branchId,
        IReadOnlyCollection<(Guid PoLineId, Guid BatchId, Guid LocationId)> keys,
        CancellationToken ct = default)
        => GetCumulativeReceivedAndReturnedByTupleCoreAsync(_context, organizationId, branchId, keys, ct);

    internal static async Task LockPurchaseOrderLinesForUpdateCoreAsync(
        PharmacyDbContext context,
        Guid organizationId,
        IReadOnlyCollection<Guid> poLineIds,
        CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty)
        {
            throw new ArgumentException("OrganizationId cannot be empty.", nameof(organizationId));
        }

        ArgumentNullException.ThrowIfNull(poLineIds);

        var orderedIds = poLineIds
            .Where(id => id != Guid.Empty)
            .Distinct()
            .OrderBy(id => id)
            .ToArray();

        if (orderedIds.Length == 0 || !context.Database.IsRelational())
        {
            return;
        }

        // Acquire row locks in ascending po_line_id order before reading return eligibility
        // and before locking STOCK_BALANCE rows so concurrent posts serialize cleanly without deadlocks.
        await context.PurchaseOrderLines
            .FromSqlInterpolated(
                $@"SELECT pol.*
                   FROM purchasing.""PURCHASE_ORDER_LINE"" pol
                   INNER JOIN unnest({orderedIds}) AS k(po_line_id)
                       ON pol.po_line_id = k.po_line_id
                   WHERE pol.organization_id = {organizationId}
                   ORDER BY pol.po_line_id ASC
                   FOR UPDATE OF pol")
            .IgnoreQueryFilters()
            .Select(line => line.PoLineId)
            .ToListAsync(ct);
    }

    internal static async Task<IReadOnlyDictionary<(Guid PoLineId, Guid BatchId, Guid LocationId), TupleReturnEligibilityFact>> GetCumulativeReceivedAndReturnedByTupleCoreAsync(
        PharmacyDbContext context,
        Guid organizationId,
        Guid branchId,
        IReadOnlyCollection<(Guid PoLineId, Guid BatchId, Guid LocationId)> keys,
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

        ArgumentNullException.ThrowIfNull(keys);

        var distinctKeys = keys
            .Where(key =>
                key.PoLineId != Guid.Empty
                && key.BatchId != Guid.Empty
                && key.LocationId != Guid.Empty)
            .Distinct()
            .ToArray();

        if (distinctKeys.Length == 0)
        {
            return new Dictionary<(Guid PoLineId, Guid BatchId, Guid LocationId), TupleReturnEligibilityFact>();
        }

        Guid[] poLineIds = distinctKeys.Select(key => key.PoLineId).Distinct().ToArray();
        Guid[] batchIds = distinctKeys.Select(key => key.BatchId).Distinct().ToArray();
        Guid[] locationIds = distinctKeys.Select(key => key.LocationId).Distinct().ToArray();

        // Only POSTED PURCHASE_RECEIPT ledger rows establish returnable received stock for a tuple.
        var receivedRows = await context.InventoryTxnLines
            .AsNoTracking()
            .Where(line =>
                line.OrganizationId == organizationId
                && line.BranchId == branchId
                && line.PurchaseOrderLineId != null
                && poLineIds.Contains(line.PurchaseOrderLineId.Value)
                && batchIds.Contains(line.BatchId)
                && locationIds.Contains(line.LocationId)
                && line.InventoryTxn.OrganizationId == organizationId
                && line.InventoryTxn.BranchId == branchId
                && line.InventoryTxn.TransactionType == InventoryTransactionType.PURCHASE_RECEIPT
                && line.InventoryTxn.Status == InventoryTransactionStatus.POSTED)
            .GroupBy(line => new
            {
                line.PurchaseOrderLineId,
                line.BatchId,
                line.LocationId
            })
            .Select(group => new
            {
                PoLineId = group.Key.PurchaseOrderLineId!.Value,
                group.Key.BatchId,
                group.Key.LocationId,
                ReceivedQtyBase = group.Sum(line => line.QuantityDeltaBase)
            })
            .ToListAsync(ct);

        // Only POSTED vendor returns consume returnable tuple capacity; DRAFT and CANCELLED returns must not.
        var returnedRows = await context.VendorReturnLines
            .AsNoTracking()
            .Where(line =>
                line.OrganizationId == organizationId
                && line.BranchId == branchId
                && poLineIds.Contains(line.PurchaseOrderLineId)
                && batchIds.Contains(line.BatchId)
                && locationIds.Contains(line.LocationId)
                && line.VendorReturn.OrganizationId == organizationId
                && line.VendorReturn.BranchId == branchId
                && line.VendorReturn.Status == VendorReturnStatus.POSTED)
            .GroupBy(line => new
            {
                line.PurchaseOrderLineId,
                line.BatchId,
                line.LocationId
            })
            .Select(group => new
            {
                PoLineId = group.Key.PurchaseOrderLineId,
                group.Key.BatchId,
                group.Key.LocationId,
                ReturnedQtyBase = group.Sum(line => line.QuantityBase)
            })
            .ToListAsync(ct);

        var receivedByTuple = receivedRows.ToDictionary(
            row => (row.PoLineId, row.BatchId, row.LocationId),
            row => row.ReceivedQtyBase);

        var returnedByTuple = returnedRows.ToDictionary(
            row => (row.PoLineId, row.BatchId, row.LocationId),
            row => row.ReturnedQtyBase);

        // Populate strictly for the requested distinctKeys so Cartesian cross-matches from the
        // column-level IN filters are excluded from the returned eligibility dictionary.
        var result = new Dictionary<(Guid PoLineId, Guid BatchId, Guid LocationId), TupleReturnEligibilityFact>(distinctKeys.Length);
        foreach (var key in distinctKeys)
        {
            decimal receivedQtyBase = receivedByTuple.GetValueOrDefault(key);
            decimal returnedQtyBase = returnedByTuple.GetValueOrDefault(key);
            result[key] = new TupleReturnEligibilityFact(receivedQtyBase, returnedQtyBase);
        }

        return result;
    }

    /// <inheritdoc />
    public async Task<string> GenerateNextReturnNoAsync(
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
            int hexLength = attempt == MaxNumberGenerationAttempts ? 12 : 8;
            string suffix = Guid.NewGuid().ToString("N")[..hexLength].ToUpperInvariant();
            string candidate = $"VR-{dateSegment}-{suffix}";

            bool exists = await _context.VendorReturns
                .AsNoTracking()
                .AnyAsync(
                    vr => vr.OrganizationId == organizationId
                        && vr.BranchId == branchId
                        && vr.ReturnNo == candidate,
                    ct);

            if (!exists)
            {
                return candidate;
            }
        }

        throw new InvalidOperationException(
            $"Unable to generate a unique vendor return number for branch '{branchId}' after {MaxNumberGenerationAttempts} attempts.");
    }

    /// <inheritdoc />
    public async Task<string> GenerateNextReturnTxnNoAsync(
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
            int hexLength = attempt == MaxNumberGenerationAttempts ? 12 : 8;
            string suffix = Guid.NewGuid().ToString("N")[..hexLength].ToUpperInvariant();
            string candidate = $"VRO-{dateSegment}-{suffix}";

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
            $"Unable to generate a unique vendor return transaction number for branch '{branchId}' after {MaxNumberGenerationAttempts} attempts.");
    }

    /// <inheritdoc />
    public async Task<bool> SupplierExistsAsync(
        Guid organizationId,
        Guid supplierId,
        CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty)
        {
            throw new ArgumentException("OrganizationId cannot be empty.", nameof(organizationId));
        }

        if (supplierId == Guid.Empty)
        {
            throw new ArgumentException("SupplierId cannot be empty.", nameof(supplierId));
        }

        return await _context.Suppliers
            .AsNoTracking()
            .AnyAsync(
                supplier => supplier.OrganizationId == organizationId
                    && supplier.SupplierId == supplierId,
                ct);
    }

    /// <inheritdoc />
    public Task AddAsync(VendorReturn vendorReturn, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(vendorReturn);
        return _context.VendorReturns.AddAsync(vendorReturn, ct).AsTask();
    }

    /// <inheritdoc />
    public void RemoveLines(IEnumerable<VendorReturnLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        _context.VendorReturnLines.RemoveRange(lines);
    }
}

using System.Globalization;
using PharmacyERP.Application.Features.Purchasing.DTOs;
using PharmacyERP.Application.Features.Purchasing.Repositories.Interfaces;
using PharmacyERP.Application.Features.Purchasing.Utilities;

namespace PharmacyERP.Infrastructure.Persistence.Repositories.Purchasing;

/// <summary>EF Core purchase-order repository with explicit tenant filters and serialized aggregate writes.</summary>
public sealed class PurchaseOrderRepository : IPurchaseOrderRepository
{
    private readonly PharmacyDbContext _context;

    public PurchaseOrderRepository(PharmacyDbContext context) => _context = context ?? throw new ArgumentNullException(nameof(context));

    public async Task<PurchaseOrderDto?> GetByIdWithDetailsAsync(Guid organizationId, Guid purchaseOrderId, CancellationToken ct = default)
    {
        ValidateIds(organizationId, purchaseOrderId);
        var order = await _context.PurchaseOrders.AsNoTracking().AsSplitQuery()
            .Include(x => x.Lines.OrderBy(line => line.PoLineId))
            .SingleOrDefaultAsync(x => x.OrganizationId == organizationId && x.PurchaseOrderId == purchaseOrderId, ct);
        if (order is null) return null;

        // Fetch denormalized master-data names in batches so historical orders remain readable after deactivation.
        var supplier = await _context.Suppliers.AsNoTracking().SingleOrDefaultAsync(x => x.OrganizationId == organizationId && x.SupplierId == order.SupplierId, ct);
        var branch = await _context.Branches.AsNoTracking().SingleOrDefaultAsync(x => x.OrganizationId == organizationId && x.BranchId == order.BranchId, ct);
        var employee = await _context.Employees.AsNoTracking().SingleOrDefaultAsync(x => x.OrganizationId == organizationId && x.EmployeeId == order.CreatedByEmployeeId, ct);
        Guid[] productIds = order.Lines.Select(x => x.ProductId).Distinct().ToArray();
        Guid[] uomIds = order.Lines.Select(x => x.ProductUomId).Distinct().ToArray();
        var products = await _context.Products.AsNoTracking().Where(x => x.OrganizationId == organizationId && productIds.Contains(x.ProductId)).ToDictionaryAsync(x => x.ProductId, ct);
        var uoms = await _context.ProductUoms.AsNoTracking().Where(x => x.OrganizationId == organizationId && uomIds.Contains(x.ProductUomId)).ToDictionaryAsync(x => x.ProductUomId, ct);
        var priceUomsByProduct = (await _context.ProductUoms.AsNoTracking()
            .Where(x => x.OrganizationId == organizationId && productIds.Contains(x.ProductId)
                && x.IsActive && x.IsSellable && x.SaleUnitPrice.HasValue && x.ConversionToBase > 0m)
            .ToListAsync(ct))
            .GroupBy(x => x.ProductId)
            .ToDictionary(group => group.Key, group => (IReadOnlyList<ProductUom>)group.ToList());
        var returnedByLine = await GetReturnedAmountsByLineAsync(organizationId, order.Lines.Select(x => x.PoLineId).ToArray(), ct);
        decimal returned = returnedByLine.Values.Sum();
        var financial = PurchaseOrderFinancialCalculator.Compute(order, returned);
        var lineDtos = order.Lines.OrderBy(x => x.PoLineId).Select(line =>
        {
            products.TryGetValue(line.ProductId, out var product);
            uoms.TryGetValue(line.ProductUomId, out var uom);
            decimal? selling = priceUomsByProduct.TryGetValue(line.ProductId, out var productPriceUoms)
                ? PurchasingPricingHelper.ResolveCurrentSellingPriceBase(productPriceUoms)
                : null;
            return new PurchaseOrderLineDto(line.PoLineId, line.ProductId, product?.Sku ?? string.Empty, product?.Name ?? string.Empty,
                line.ProductUomId, uom?.UomCode ?? string.Empty, line.EnteredOrderedQty, line.ConversionSnapshot, line.OrderedQtyBase,
                line.ReceivedQtyBase, line.RejectedQtyBase, line.CancelledQtyBase, line.GetRemainingQtyBase(), line.UnitCostEntered,
                line.UnitCostBase, line.DiscountAmount, line.TaxRateSnapshot, line.TaxAmount, line.LineTotal,
                line.AllocatedAdditionalCost, line.MinRemainingShelfDays, selling, selling.HasValue && line.UnitCostBase > selling.Value);
        }).ToArray();

        return new PurchaseOrderDto(order.PurchaseOrderId, order.OrganizationId, order.BranchId, branch?.Name ?? string.Empty,
            order.SupplierId, supplier?.SupplierCode ?? string.Empty, supplier?.LegalName ?? string.Empty, order.CreatedByEmployeeId,
            employee?.FullName ?? string.Empty, order.PoNo, order.Status, order.ExpectedOn, order.CurrencyCode, order.Subtotal,
            order.TaxTotal, order.AdditionalCosts, order.TotalAmount, order.PaidAmount, Math.Max(0m, order.TotalAmount - order.PaidAmount),
            financial.EffectivePayableAmount, financial.ReturnedGoodsAmount, financial.EffectiveOutstandingAmount,
            financial.OverpaidCreditAmount, financial.IsFinanciallySettled, order.PaymentStatus, order.CreatedByType,
            order.OrderedAt, order.RowVersion, order.CreatedAt, order.UpdatedAt, lineDtos);
    }

    public async Task<PurchaseOrder?> GetByIdForUpdateAsync(Guid organizationId, Guid purchaseOrderId, CancellationToken ct = default)
    {
        ValidateIds(organizationId, purchaseOrderId);
        var local = _context.PurchaseOrders.Local.FirstOrDefault(x => x.OrganizationId == organizationId && x.PurchaseOrderId == purchaseOrderId
            && _context.Entry(x).State == EntityState.Added);
        if (local is not null) return local;
        if (_context.Database.IsNpgsql())
        {
            var rows = await _context.PurchaseOrders.FromSqlInterpolated($@"SELECT * FROM purchasing.""PURCHASE_ORDER"" WHERE organization_id = {organizationId} AND purchase_order_id = {purchaseOrderId} FOR UPDATE").IgnoreQueryFilters().ToListAsync(ct);
            var order = rows.SingleOrDefault();
            if (order is null) return null;
            await _context.PurchaseOrderLines.FromSqlInterpolated($@"SELECT * FROM purchasing.""PURCHASE_ORDER_LINE"" WHERE organization_id = {organizationId} AND purchase_order_id = {purchaseOrderId} ORDER BY po_line_id ASC FOR UPDATE").IgnoreQueryFilters().ToListAsync(ct);
            return order;
        }
        return await _context.PurchaseOrders.AsTracking().Include(x => x.Lines.OrderBy(line => line.PoLineId))
            .SingleOrDefaultAsync(x => x.OrganizationId == organizationId && x.PurchaseOrderId == purchaseOrderId, ct);
    }

    public async Task<PagedResult<PurchaseOrderSummaryItemDto>> GetPagedAsync(Guid organizationId, PurchaseOrderQueryFilter filter, IReadOnlyCollection<Guid>? allowedBranchIds = null, CancellationToken ct = default)
    {
        ValidateOrganization(organizationId);
        ArgumentNullException.ThrowIfNull(filter);
        ValidatePage(filter.Page, filter.PageSize);
        var query = BuildFilteredQuery(organizationId, filter, allowedBranchIds);
        int total = await query.CountAsync(ct);
        var pageOrders = await query.AsSplitQuery().Include(x => x.Lines.OrderBy(line => line.PoLineId))
            .OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.PurchaseOrderId)
            .Skip((filter.Page - 1) * filter.PageSize).Take(filter.PageSize).ToListAsync(ct);
        var details = await LoadSummaryDetailsAsync(organizationId, pageOrders, ct);
        return new PagedResult<PurchaseOrderSummaryItemDto>(pageOrders.Select(order => ToSummary(order, details)).ToArray(), filter.Page, filter.PageSize, total);
    }

    public async Task<PurchaseOrderSummaryDto> GetSummaryKpisAsync(Guid organizationId, Guid? branchId, Guid? supplierId, IReadOnlyCollection<Guid>? allowedBranchIds, DateOnly organizationBusinessDate, CancellationToken ct = default)
    {
        ValidateOrganization(organizationId);
        if (branchId == Guid.Empty) throw new ArgumentException("BranchId cannot be empty when supplied.", nameof(branchId));
        if (supplierId == Guid.Empty) throw new ArgumentException("SupplierId cannot be empty when supplied.", nameof(supplierId));
        if (organizationBusinessDate == default) throw new ArgumentException("OrganizationBusinessDate cannot be default.", nameof(organizationBusinessDate));
        IQueryable<PurchaseOrder> query = _context.PurchaseOrders.AsNoTracking().Where(x => x.OrganizationId == organizationId);
        if (branchId.HasValue) query = query.Where(x => x.BranchId == branchId.Value);
        if (supplierId.HasValue) query = query.Where(x => x.SupplierId == supplierId.Value);
        if (allowedBranchIds is not null) query = allowedBranchIds.Count == 0 ? query.Where(_ => false) : query.Where(x => allowedBranchIds.Contains(x.BranchId));
        var orders = await query.Include(x => x.Lines).ToListAsync(ct);
        var openStatuses = new[] { PurchaseOrderStatus.DRAFT, PurchaseOrderStatus.APPROVED, PurchaseOrderStatus.ORDERED, PurchaseOrderStatus.PARTIALLY_RECEIVED };
        int open = orders.Count(x => openStatuses.Contains(x.Status));
        int pending = orders.Count(x => x.Status == PurchaseOrderStatus.DRAFT);
        int awaiting = orders.Count(x => x.Status == PurchaseOrderStatus.ORDERED || x.Status == PurchaseOrderStatus.PARTIALLY_RECEIVED);
        int overdue = orders.Count(x => (x.Status is PurchaseOrderStatus.APPROVED or PurchaseOrderStatus.ORDERED or PurchaseOrderStatus.PARTIALLY_RECEIVED)
            && x.ExpectedOn.HasValue && x.ExpectedOn.Value < organizationBusinessDate);
        decimal unpaid = orders.Where(x => x.Status is not (PurchaseOrderStatus.DRAFT or PurchaseOrderStatus.CANCELLED))
            .Sum(x => PurchaseOrderFinancialCalculator.Compute(x, 0m).EffectiveOutstandingAmount);
        string currency = orders.FirstOrDefault()?.CurrencyCode ?? await _context.Organizations.AsNoTracking()
            .Where(x => x.OrganizationId == organizationId).Select(x => x.BaseCurrency).SingleOrDefaultAsync(ct) ?? string.Empty;
        return new PurchaseOrderSummaryDto(branchId, supplierId, open, pending, awaiting, overdue, unpaid, currency);
    }

    public async Task<string> GenerateNextPoNoAsync(Guid organizationId, DateOnly businessDate, CancellationToken ct = default)
    {
        ValidateOrganization(organizationId);
        if (businessDate == default) throw new ArgumentException("BusinessDate cannot be default.", nameof(businessDate));
        string date = businessDate.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        for (int attempt = 0; attempt < 5; attempt++)
        {
            int length = attempt == 4 ? 12 : 8;
            string candidate = $"PO-{date}-{Guid.NewGuid():N}"[..(12 + length)];
            if (!await _context.PurchaseOrders.AsNoTracking().AnyAsync(x => x.OrganizationId == organizationId && x.PoNo == candidate, ct)) return candidate;
        }
        throw new InvalidOperationException("Unable to generate a unique purchase order number after five attempts.");
    }

    public async Task AddAsync(PurchaseOrder purchaseOrder, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(purchaseOrder);
        await _context.PurchaseOrders.AddAsync(purchaseOrder, ct);
    }

    private IQueryable<PurchaseOrder> BuildFilteredQuery(Guid organizationId, PurchaseOrderQueryFilter filter, IReadOnlyCollection<Guid>? allowedBranchIds)
    {
        IQueryable<PurchaseOrder> query = _context.PurchaseOrders.AsNoTracking().Where(x => x.OrganizationId == organizationId);
        if (allowedBranchIds is not null) query = allowedBranchIds.Count == 0 ? query.Where(_ => false) : query.Where(x => allowedBranchIds.Contains(x.BranchId));
        if (filter.BranchId.HasValue) query = query.Where(x => x.BranchId == filter.BranchId.Value);
        if (filter.SupplierId.HasValue) query = query.Where(x => x.SupplierId == filter.SupplierId.Value);
        if (filter.Status.HasValue) query = query.Where(x => x.Status == filter.Status.Value);
        if (filter.PaymentStatus.HasValue) query = query.Where(x => x.PaymentStatus == filter.PaymentStatus.Value);
        if (filter.ReceivableOnly == true) query = query.Where(x => x.Status == PurchaseOrderStatus.ORDERED || x.Status == PurchaseOrderStatus.PARTIALLY_RECEIVED);
        if (filter.FromDate.HasValue) query = query.Where(x => x.CreatedAt >= filter.FromDate.Value.ToDateTime(TimeOnly.MinValue));
        if (filter.ToDate.HasValue) query = query.Where(x => x.CreatedAt < filter.ToDate.Value.AddDays(1).ToDateTime(TimeOnly.MinValue));
        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            string search = filter.Search.Trim().ToUpperInvariant();
            query = query.Where(x => x.PoNo.ToUpper().Contains(search) || _context.Suppliers.Any(s => s.OrganizationId == organizationId && s.SupplierId == x.SupplierId && s.LegalName.ToUpper().Contains(search)));
        }
        return query;
    }

    private async Task<SummaryDetails> LoadSummaryDetailsAsync(Guid organizationId, IReadOnlyCollection<PurchaseOrder> orders, CancellationToken ct)
    {
        Guid[] supplierIds = orders.Select(x => x.SupplierId).Distinct().ToArray();
        Guid[] branchIds = orders.Select(x => x.BranchId).Distinct().ToArray();
        Guid[] poIds = orders.Select(x => x.PurchaseOrderId).ToArray();
        var suppliers = await _context.Suppliers.AsNoTracking().Where(x => x.OrganizationId == organizationId && supplierIds.Contains(x.SupplierId)).ToDictionaryAsync(x => x.SupplierId, ct);
        var branches = await _context.Branches.AsNoTracking().Where(x => x.OrganizationId == organizationId && branchIds.Contains(x.BranchId)).ToDictionaryAsync(x => x.BranchId, ct);
        var lines = orders.SelectMany(x => x.Lines).ToArray();
        var returns = await GetReturnedAmountsByLineAsync(organizationId, lines.Select(x => x.PoLineId).ToArray(), ct);
        return new SummaryDetails(suppliers, branches, returns);
    }

    private static PurchaseOrderSummaryItemDto ToSummary(PurchaseOrder order, SummaryDetails details)
    {
        details.Suppliers.TryGetValue(order.SupplierId, out var supplier);
        details.Branches.TryGetValue(order.BranchId, out var branch);
        var lines = order.Lines.ToArray();
        decimal returned = lines.Sum(x => details.ReturnedByLine.GetValueOrDefault(x.PoLineId));
        var financial = PurchaseOrderFinancialCalculator.Compute(order, returned);
        return new PurchaseOrderSummaryItemDto(order.PurchaseOrderId, order.OrganizationId, order.BranchId, branch?.Name ?? string.Empty,
            order.SupplierId, supplier?.SupplierCode ?? string.Empty, supplier?.LegalName ?? string.Empty, order.PoNo, order.Status,
            order.ExpectedOn, order.CurrencyCode, order.Subtotal, order.TaxTotal, order.AdditionalCosts, order.TotalAmount,
            order.PaidAmount, Math.Max(0m, order.TotalAmount - order.PaidAmount), financial.EffectivePayableAmount, financial.EffectiveOutstandingAmount,
            order.PaymentStatus, order.CreatedByType, financial.IsFinanciallySettled, order.OrderedAt, order.CreatedAt, order.UpdatedAt);
    }

    private async Task<Dictionary<Guid, decimal>> GetReturnedAmountsByLineAsync(Guid organizationId, Guid[] poLineIds, CancellationToken ct)
    {
        if (poLineIds.Length == 0) return [];
        var data = await (from line in _context.VendorReturnLines.AsNoTracking()
                          join vendorReturn in _context.VendorReturns.AsNoTracking() on new { line.OrganizationId, line.VendorReturnId } equals new { vendorReturn.OrganizationId, vendorReturn.VendorReturnId }
                          where line.OrganizationId == organizationId && poLineIds.Contains(line.PurchaseOrderLineId) && vendorReturn.Status == VendorReturnStatus.POSTED
                          group line by line.PurchaseOrderLineId into grouped
                          select new { PoLineId = grouped.Key, Amount = grouped.Sum(x => x.QuantityBase * x.UnitCostSnapshot) }).ToDictionaryAsync(x => x.PoLineId, x => x.Amount, ct);
        return data;
    }

    private static void ValidateIds(Guid organizationId, Guid purchaseOrderId)
    {
        ValidateOrganization(organizationId);
        if (purchaseOrderId == Guid.Empty) throw new ArgumentException("PurchaseOrderId cannot be empty.", nameof(purchaseOrderId));
    }

    private static void ValidateOrganization(Guid organizationId)
    {
        if (organizationId == Guid.Empty) throw new ArgumentException("OrganizationId cannot be empty.", nameof(organizationId));
    }

    private static void ValidatePage(int page, int pageSize)
    {
        if (page < 1) throw new ArgumentOutOfRangeException(nameof(page), "Page must be at least 1.");
        if (pageSize is < 1 or > 200) throw new ArgumentOutOfRangeException(nameof(pageSize), "PageSize must be between 1 and 200.");
    }

    private sealed record SummaryDetails(Dictionary<Guid, Supplier> Suppliers, Dictionary<Guid, Branch> Branches,
        Dictionary<Guid, decimal> ReturnedByLine);
}

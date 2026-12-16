using PharmacyERP.Application.Features.Purchasing.DTOs;
using PharmacyERP.Application.Features.Purchasing.Repositories.Interfaces;

namespace PharmacyERP.Infrastructure.Persistence.Repositories.Purchasing;

/// <summary>EF Core supplier catalog queries, cost snapshots, and historical PO reference checks.</summary>
public sealed class SupplierProductRepository : ISupplierProductRepository
{
    private readonly PharmacyDbContext _context;

    public SupplierProductRepository(PharmacyDbContext context) => _context = context ?? throw new ArgumentNullException(nameof(context));

    public async Task<SupplierProduct?> GetBySupplierAndProductForUpdateAsync(Guid organizationId, Guid supplierId, Guid productId, CancellationToken ct = default)
    {
        ValidateIds(organizationId, supplierId, productId);
        if (_context.Database.IsNpgsql())
        {
            var rows = await _context.SupplierProducts.FromSqlInterpolated($@"SELECT * FROM purchasing.""SUPPLIER_PRODUCT"" WHERE organization_id = {organizationId} AND supplier_id = {supplierId} AND product_id = {productId} FOR UPDATE").IgnoreQueryFilters().ToListAsync(ct);
            return rows.SingleOrDefault();
        }
        return await _context.SupplierProducts.AsTracking().SingleOrDefaultAsync(x => x.OrganizationId == organizationId && x.SupplierId == supplierId && x.ProductId == productId, ct);
    }

    public async Task<PagedResult<SupplierProductDto>> GetPagedBySupplierAsync(Guid organizationId, Guid supplierId, SupplierProductQueryFilter filter, CancellationToken ct = default)
    {
        ValidateIds(organizationId, supplierId, Guid.NewGuid());
        ArgumentNullException.ThrowIfNull(filter);
        if (filter.Page < 1) throw new ArgumentOutOfRangeException(nameof(filter.Page), "Page must be at least 1.");
        if (filter.PageSize is < 1 or > 200) throw new ArgumentOutOfRangeException(nameof(filter.PageSize), "PageSize must be between 1 and 200.");
        var query = from link in _context.SupplierProducts.AsNoTracking()
                    join product in _context.Products.AsNoTracking() on new { link.OrganizationId, link.ProductId } equals new { product.OrganizationId, product.ProductId }
                    join uom in _context.ProductUoms.AsNoTracking() on new { link.OrganizationId, ProductUomId = link.DefaultProductUomId } equals new { uom.OrganizationId, uom.ProductUomId }
                    where link.OrganizationId == organizationId && link.SupplierId == supplierId
                    select new { link, product, uom };
        if (filter.IsActive.HasValue) query = query.Where(x => x.link.IsActive == filter.IsActive.Value);
        if (filter.IsPreferred.HasValue) query = query.Where(x => x.link.IsPreferred == filter.IsPreferred.Value);
        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            string search = filter.Search.Trim().ToUpperInvariant();
            query = query.Where(x => x.product.Sku.ToUpper().Contains(search) || x.product.Name.ToUpper().Contains(search)
                || (x.link.SupplierSku != null && x.link.SupplierSku.ToUpper().Contains(search)));
        }
        int total = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(x => x.link.IsPreferred).ThenBy(x => x.product.Name).ThenBy(x => x.link.SupplierProductId)
            .Skip((filter.Page - 1) * filter.PageSize).Take(filter.PageSize).ToListAsync(ct);
        var supplier = await _context.Suppliers.AsNoTracking().SingleOrDefaultAsync(x => x.OrganizationId == organizationId && x.SupplierId == supplierId, ct);
        return new PagedResult<SupplierProductDto>(rows.Select(x => new SupplierProductDto(
            x.link.SupplierProductId, x.link.OrganizationId, x.link.SupplierId, x.link.ProductId, x.product.Sku, x.product.Name,
            x.uom.ProductUomId, x.uom.UomCode, x.uom.ConversionToBase, x.link.UnitCostEntered, x.link.LastPurchasedUnitCost,
            x.link.LastPurchasedAt, x.link.SupplierSku, x.link.LeadTimeDaysOverride,
            x.link.LeadTimeDaysOverride ?? supplier?.DefaultLeadTimeDays ?? 0, x.link.IsPreferred, x.link.IsActive,
            x.link.RowVersion, x.link.CreatedAt, x.link.UpdatedAt)).ToArray(), filter.Page, filter.PageSize, total);
    }

    public async Task<IReadOnlyList<ProductSupplierOptionDto>> GetOptionsByProductAsync(Guid organizationId, Guid productId, CancellationToken ct = default)
    {
        ValidateIds(organizationId, Guid.NewGuid(), productId);
        var rows = await (from link in _context.SupplierProducts.AsNoTracking()
                          join supplier in _context.Suppliers.AsNoTracking() on new { link.OrganizationId, link.SupplierId } equals new { supplier.OrganizationId, supplier.SupplierId }
                          join uom in _context.ProductUoms.AsNoTracking() on new { link.OrganizationId, ProductUomId = link.DefaultProductUomId } equals new { uom.OrganizationId, uom.ProductUomId }
                          where link.OrganizationId == organizationId && link.ProductId == productId && link.IsActive && supplier.IsActive
                          select new { link, supplier, uom })
            .ToListAsync(ct);
        return rows.Select(x => new ProductSupplierOptionDto(x.link.SupplierProductId, x.link.SupplierId, x.supplier.SupplierCode,
                x.supplier.LegalName, x.supplier.IsActive, x.link.ProductId, x.uom.ProductUomId, x.uom.UomCode,
                x.uom.ConversionToBase, x.link.UnitCostEntered, x.link.LastPurchasedUnitCost, x.link.LastPurchasedAt,
                Math.Round(x.link.UnitCostEntered / x.uom.ConversionToBase, 4, MidpointRounding.AwayFromZero),
                x.link.SupplierSku, x.link.LeadTimeDaysOverride ?? x.supplier.DefaultLeadTimeDays, x.link.IsPreferred, x.link.IsActive))
            .OrderByDescending(x => x.IsPreferred).ThenBy(x => x.EffectiveUnitCostBase).ThenBy(x => x.EffectiveLeadTimeDays)
            .ThenBy(x => x.SupplierCode, StringComparer.Ordinal).ToArray();
    }

    public Task<bool> HasHistoricalPoReferenceAsync(Guid organizationId, Guid supplierId, Guid productId, CancellationToken ct = default)
    {
        ValidateIds(organizationId, supplierId, productId);
        return _context.PurchaseOrderLines.AsNoTracking().AnyAsync(line => line.OrganizationId == organizationId && line.ProductId == productId
            && _context.PurchaseOrders.Any(order => order.OrganizationId == organizationId && order.PurchaseOrderId == line.PurchaseOrderId && order.SupplierId == supplierId), ct);
    }

    public async Task UpsertLastPurchasedCostsAsync(Guid organizationId, Guid supplierId, IReadOnlyList<(Guid ProductId, Guid ProductUomId, decimal UnitCostEntered)> lines, DateTimeOffset purchasedAt, CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty) throw new ArgumentException("OrganizationId cannot be empty.", nameof(organizationId));
        if (supplierId == Guid.Empty) throw new ArgumentException("SupplierId cannot be empty.", nameof(supplierId));
        ArgumentNullException.ThrowIfNull(lines);
        var pairs = lines.Where(x => x.ProductId != Guid.Empty && x.ProductUomId != Guid.Empty)
            .GroupBy(x => (x.ProductId, x.ProductUomId)).Select(g => g.Last()).ToArray();
        if (pairs.Length == 0) return;
        var productIds = pairs.Select(x => x.ProductId).Distinct().ToArray();
        var uomIds = pairs.Select(x => x.ProductUomId).Distinct().ToArray();
        var links = await _context.SupplierProducts.AsTracking().Where(x => x.OrganizationId == organizationId && x.SupplierId == supplierId
            && productIds.Contains(x.ProductId) && uomIds.Contains(x.DefaultProductUomId)).ToListAsync(ct);
        foreach (var link in links)
        {
            var line = pairs.LastOrDefault(x => x.ProductId == link.ProductId && x.ProductUomId == link.DefaultProductUomId);
            if (line != default) link.RecordLastPurchasedCost(line.UnitCostEntered, purchasedAt);
        }
    }

    public async Task AddAsync(SupplierProduct entity, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(entity);
        await _context.SupplierProducts.AddAsync(entity, ct);
    }

    public void Remove(SupplierProduct entity) => _context.SupplierProducts.Remove(entity ?? throw new ArgumentNullException(nameof(entity)));

    private static void ValidateIds(Guid organizationId, Guid supplierId, Guid productId)
    {
        if (organizationId == Guid.Empty) throw new ArgumentException("OrganizationId cannot be empty.", nameof(organizationId));
        if (supplierId == Guid.Empty) throw new ArgumentException("SupplierId cannot be empty.", nameof(supplierId));
        if (productId == Guid.Empty) throw new ArgumentException("ProductId cannot be empty.", nameof(productId));
    }
}

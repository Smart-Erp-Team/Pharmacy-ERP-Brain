namespace PharmacyERP.Infrastructure.Persistence.Repositories.Inventory;

public class ProductInventoryUsageChecker : IProductInventoryUsageChecker, IProductInventoryUsageChecker2
{
    private readonly PharmacyDbContext _context;

    public ProductInventoryUsageChecker(PharmacyDbContext context)
    {
        _context = context;
    }

    public Task<bool> HasAnyStockOrPostedHistoryForProductAsync(Guid organizationId, Guid productId, CancellationToken ct = default)
    {
        return HasInventoryUsageAsync(organizationId, productId, null, ct);
    }

    public Task<bool> HasAnyStockOrDocumentReferenceForUomAsync(Guid organizationId, Guid productId, Guid productUomId, CancellationToken ct = default)
    {
        return HasInventoryUsageAsync(organizationId, productId, productUomId, ct);
    }

    public async Task<bool> HasInventoryUsageAsync(Guid organizationId, Guid productId, Guid? productUomId = null, CancellationToken ct = default)
    {
        if (productUomId.HasValue)
        {
            // When guarding a specific UOM conversion factor, check stock only if it is the product's base UOM
            // and always check document lines referencing that specific UOM across inventory and sales (GA-005).
            var isBaseUom = await _context.ProductUoms
                .AsNoTracking()
                .AnyAsync(u => u.OrganizationId == organizationId
                            && u.ProductId == productId
                            && u.ProductUomId == productUomId.Value
                            && u.IsBase, ct);

            if (isBaseUom)
            {
                var hasBaseStock = await _context.StockBalances
                    .AsNoTracking()
                    .AnyAsync(sb => sb.OrganizationId == organizationId
                                 && sb.Batch.ProductId == productId
                                 && sb.OnHandQtyBase > 0, ct);
                if (hasBaseStock)
                {
                    return true;
                }
            }

            var hasTxnUsage = await _context.InventoryTxnLines
                .AsNoTracking()
                .AnyAsync(l => l.OrganizationId == organizationId
                            && l.ProductId == productId
                            && l.ProductUomId == productUomId.Value
                            && l.InventoryTxn.Status == InventoryTransactionStatus.POSTED, ct);
            if (hasTxnUsage)
            {
                return true;
            }

            var hasInvoiceUsage = await _context.SalesInvoiceLines
                .AsNoTracking()
                .AnyAsync(l => l.OrganizationId == organizationId
                            && l.ProductId == productId
                            && l.ProductUomId == productUomId.Value, ct);
            if (hasInvoiceUsage)
            {
                return true;
            }

            var hasSalesOrderUsage = await _context.SalesOrderLines
                .AsNoTracking()
                .AnyAsync(l => l.OrganizationId == organizationId
                            && l.ProductId == productId
                            && l.ProductUomId == productUomId.Value
                            && l.SalesOrder.OrderStatus != SalesOrderStatus.CANCELLED, ct);
            if (hasSalesOrderUsage)
            {
                return true;
            }

            var hasPurchaseOrderUsage = await _context.PurchaseOrderLines
                .AsNoTracking()
                .AnyAsync(l => l.OrganizationId == organizationId
                            && l.ProductId == productId
                            && l.ProductUomId == productUomId.Value
                            && l.PurchaseOrder.Status != PurchaseOrderStatus.CANCELLED, ct);
            if (hasPurchaseOrderUsage)
            {
                return true;
            }

            var hasVendorReturnUsage = await _context.VendorReturnLines
                .AsNoTracking()
                .AnyAsync(l => l.OrganizationId == organizationId
                            && l.ProductId == productId
                            && l.VendorReturn.Status != VendorReturnStatus.CANCELLED
                            && (isBaseUom || _context.PurchaseOrderLines.Any(pol =>
                                pol.OrganizationId == organizationId
                                && pol.PoLineId == l.PurchaseOrderLineId
                                && pol.ProductUomId == productUomId.Value)), ct);
            if (hasVendorReturnUsage)
            {
                return true;
            }

            return await _context.SupplierProducts
                .AsNoTracking()
                .AnyAsync(sp => sp.OrganizationId == organizationId
                             && sp.ProductId == productId
                             && sp.DefaultProductUomId == productUomId.Value
                             && sp.IsActive, ct);
        }

        // 1. Check active stock balance
        var hasStock = await _context.StockBalances
            .AsNoTracking()
            .AnyAsync(sb => sb.OrganizationId == organizationId
                         && sb.Batch.ProductId == productId
                         && sb.OnHandQtyBase > 0, ct);

        if (hasStock)
        {
            return true;
        }

        // 2. Check posted inventory transaction lines
        var hasPostedTxn = await _context.InventoryTxnLines
            .AsNoTracking()
            .AnyAsync(l => l.OrganizationId == organizationId
                        && l.ProductId == productId
                        && l.InventoryTxn.Status == InventoryTransactionStatus.POSTED, ct);
        if (hasPostedTxn)
        {
            return true;
        }

        // 3. Check issued sales invoice lines
        var hasSalesInvoice = await _context.SalesInvoiceLines
            .AsNoTracking()
            .AnyAsync(l => l.OrganizationId == organizationId && l.ProductId == productId, ct);
        if (hasSalesInvoice)
        {
            return true;
        }

        // 4. Check non-cancelled sales order lines
        var hasSalesOrder = await _context.SalesOrderLines
            .AsNoTracking()
            .AnyAsync(l => l.OrganizationId == organizationId
                        && l.ProductId == productId
                        && l.SalesOrder.OrderStatus != SalesOrderStatus.CANCELLED, ct);
        if (hasSalesOrder)
        {
            return true;
        }

        // 5. Check non-cancelled purchase order lines
        var hasPurchaseOrder = await _context.PurchaseOrderLines
            .AsNoTracking()
            .AnyAsync(l => l.OrganizationId == organizationId
                        && l.ProductId == productId
                        && l.PurchaseOrder.Status != PurchaseOrderStatus.CANCELLED, ct);
        if (hasPurchaseOrder)
        {
            return true;
        }

        // 6. Check non-cancelled vendor return lines
        var hasVendorReturn = await _context.VendorReturnLines
            .AsNoTracking()
            .AnyAsync(l => l.OrganizationId == organizationId
                        && l.ProductId == productId
                        && l.VendorReturn.Status != VendorReturnStatus.CANCELLED, ct);
        if (hasVendorReturn)
        {
            return true;
        }

        // 7. Check active supplier catalog bindings
        return await _context.SupplierProducts
            .AsNoTracking()
            .AnyAsync(sp => sp.OrganizationId == organizationId
                         && sp.ProductId == productId
                         && sp.IsActive, ct);
    }
}
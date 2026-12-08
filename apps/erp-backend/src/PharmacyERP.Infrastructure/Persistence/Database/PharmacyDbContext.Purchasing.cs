namespace PharmacyERP.Infrastructure.Persistence.Database;

public partial class PharmacyDbContext
{
    public DbSet<Supplier> Suppliers => Set<Supplier>();
    public DbSet<SupplierProduct> SupplierProducts => Set<SupplierProduct>();
    public DbSet<PurchaseOrder> PurchaseOrders => Set<PurchaseOrder>();
    public DbSet<PurchaseOrderLine> PurchaseOrderLines => Set<PurchaseOrderLine>();
    public DbSet<SupplierPayment> SupplierPayments => Set<SupplierPayment>();
    public DbSet<VendorReturn> VendorReturns => Set<VendorReturn>();
    public DbSet<VendorReturnLine> VendorReturnLines => Set<VendorReturnLine>();
}

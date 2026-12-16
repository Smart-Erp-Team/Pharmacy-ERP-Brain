namespace PharmacyERP.Infrastructure.Persistence.Configurations.Purchasing;

/// <summary>
/// EF Core entity configuration for <see cref="VendorReturnLine"/> mapped to <c>purchasing."VENDOR_RETURN_LINE"</c>.
/// </summary>
public sealed class VendorReturnLineConfiguration : IEntityTypeConfiguration<VendorReturnLine>
{
    public void Configure(EntityTypeBuilder<VendorReturnLine> builder)
    {
        builder.ToTable("VENDOR_RETURN_LINE", "purchasing", table =>
        {
            table.HasCheckConstraint("CK_VENDOR_RETURN_LINE_amounts", "quantity_base > 0 AND unit_cost_snapshot >= 0");
        });

        builder.HasKey(line => line.VendorReturnLineId);

        // Composite alternate keys enforce matching tenant, branch, product, batch, and location in inventory ledger rows.
        builder.HasAlternateKey(line => new { line.OrganizationId, line.VendorReturnLineId, line.ProductId });
        builder.HasAlternateKey(line => new
        {
            line.OrganizationId,
            line.VendorReturnLineId,
            line.BranchId,
            line.ProductId,
            line.BatchId,
            line.LocationId
        });

        builder.Property(line => line.VendorReturnLineId).HasColumnName("vendor_return_line_id").ValueGeneratedNever();
        builder.Property(line => line.OrganizationId).HasColumnName("organization_id").IsRequired();
        builder.Property(line => line.VendorReturnId).HasColumnName("vendor_return_id").IsRequired();
        builder.Property(line => line.BranchId).HasColumnName("branch_id").IsRequired();
        builder.Property(line => line.PurchaseOrderLineId).HasColumnName("purchase_order_line_id").IsRequired();
        builder.Property(line => line.ProductId).HasColumnName("product_id").IsRequired();
        builder.Property(line => line.BatchId).HasColumnName("batch_id").IsRequired();
        builder.Property(line => line.LocationId).HasColumnName("location_id").IsRequired();
        builder.Property(line => line.QuantityBase).HasColumnName("quantity_base").HasColumnType("numeric(18,4)").IsRequired();
        builder.Property(line => line.UnitCostSnapshot).HasColumnName("unit_cost_snapshot").HasColumnType("numeric(18,4)").IsRequired();
        builder.Property(line => line.ReasonCode).HasColumnName("reason_code").HasColumnType("varchar(40)").HasMaxLength(40).IsRequired();

        builder.HasOne(line => line.VendorReturn)
            .WithMany(vendorReturn => vendorReturn.Lines)
            .HasForeignKey(line => new { line.OrganizationId, line.VendorReturnId, line.BranchId })
            .HasPrincipalKey(vendorReturn => new { vendorReturn.OrganizationId, vendorReturn.VendorReturnId, vendorReturn.BranchId })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<InventoryLocation>()
            .WithMany()
            .HasForeignKey(line => new { line.OrganizationId, line.BranchId, line.LocationId })
            .HasPrincipalKey(location => new { location.OrganizationId, location.BranchId, location.LocationId })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<PurchaseOrderLine>()
            .WithMany()
            .HasForeignKey(line => new { line.OrganizationId, line.PurchaseOrderLineId, line.ProductId })
            .HasPrincipalKey(poLine => new { poLine.OrganizationId, poLine.PoLineId, poLine.ProductId })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Product>()
            .WithMany()
            .HasForeignKey(line => new { line.OrganizationId, line.ProductId })
            .HasPrincipalKey(product => new { product.OrganizationId, product.ProductId })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<InventoryBatch>()
            .WithMany()
            .HasForeignKey(line => new { line.OrganizationId, line.ProductId, line.BatchId })
            .HasPrincipalKey(batch => new { batch.OrganizationId, batch.ProductId, batch.BatchId })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

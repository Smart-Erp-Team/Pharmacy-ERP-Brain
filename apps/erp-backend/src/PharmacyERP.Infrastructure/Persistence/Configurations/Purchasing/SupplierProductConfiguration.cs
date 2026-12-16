namespace PharmacyERP.Infrastructure.Persistence.Configurations.Purchasing;

/// <summary>
/// EF Core entity configuration for <see cref="SupplierProduct"/> mapped to <c>purchasing."SUPPLIER_PRODUCT"</c>.
/// </summary>
public sealed class SupplierProductConfiguration : IEntityTypeConfiguration<SupplierProduct>
{
    public void Configure(EntityTypeBuilder<SupplierProduct> builder)
    {
        builder.ToTable("SUPPLIER_PRODUCT", "purchasing", table =>
        {
            table.HasCheckConstraint(
                "CK_SUPPLIER_PRODUCT_unit_cost_entered",
                "unit_cost_entered >= 0");
            table.HasCheckConstraint(
                "CK_SUPPLIER_PRODUCT_last_purchased_unit_cost",
                "last_purchased_unit_cost IS NULL OR last_purchased_unit_cost >= 0");
            table.HasCheckConstraint(
                "CK_SUPPLIER_PRODUCT_lead_time_days_override",
                "lead_time_days_override IS NULL OR lead_time_days_override >= 0");
        });

        builder.HasKey(sp => sp.SupplierProductId);

        builder.Property(sp => sp.SupplierProductId).HasColumnName("supplier_product_id").ValueGeneratedNever();
        builder.Property(sp => sp.OrganizationId).HasColumnName("organization_id").IsRequired();
        builder.Property(sp => sp.SupplierId).HasColumnName("supplier_id").IsRequired();
        builder.Property(sp => sp.ProductId).HasColumnName("product_id").IsRequired();
        builder.Property(sp => sp.DefaultProductUomId).HasColumnName("default_product_uom_id").IsRequired();
        builder.Property(sp => sp.UnitCostEntered).HasColumnName("unit_cost_entered").HasColumnType("numeric(18,4)").IsRequired();
        builder.Property(sp => sp.LastPurchasedUnitCost).HasColumnName("last_purchased_unit_cost").HasColumnType("numeric(18,4)");
        builder.Property(sp => sp.LastPurchasedAt).HasColumnName("last_purchased_at").HasColumnType("timestamptz");
        builder.Property(sp => sp.SupplierSku).HasColumnName("supplier_sku").HasColumnType("varchar(60)").HasMaxLength(60);
        builder.Property(sp => sp.LeadTimeDaysOverride).HasColumnName("lead_time_days_override");
        builder.Property(sp => sp.IsPreferred).HasColumnName("is_preferred").IsRequired();
        builder.Property(sp => sp.IsActive).HasColumnName("is_active").IsRequired();
        builder.Property(sp => sp.RowVersion).HasColumnName("row_version").IsConcurrencyToken().IsRequired();
        builder.Property(sp => sp.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz").IsRequired();
        builder.Property(sp => sp.UpdatedAt).HasColumnName("updated_at").HasColumnType("timestamptz").IsRequired();

        builder.HasIndex(sp => new { sp.OrganizationId, sp.SupplierId, sp.ProductId }).IsUnique();
        builder.HasIndex(sp => new { sp.OrganizationId, sp.ProductId, sp.IsActive, sp.IsPreferred });

        builder.HasOne<Supplier>()
            .WithMany()
            .HasForeignKey(sp => new { sp.OrganizationId, sp.SupplierId })
            .HasPrincipalKey(supplier => new { supplier.OrganizationId, supplier.SupplierId })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Product>()
            .WithMany()
            .HasForeignKey(sp => new { sp.OrganizationId, sp.ProductId })
            .HasPrincipalKey(product => new { product.OrganizationId, product.ProductId })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ProductUom>()
            .WithMany()
            .HasForeignKey(sp => new { sp.OrganizationId, sp.ProductId, sp.DefaultProductUomId })
            .HasPrincipalKey(uom => new { uom.OrganizationId, uom.ProductId, uom.ProductUomId })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

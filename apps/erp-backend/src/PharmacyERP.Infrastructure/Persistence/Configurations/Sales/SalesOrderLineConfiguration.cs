namespace PharmacyERP.Infrastructure.Persistence.Configurations.Sales;

/// <summary>
/// EF Core entity configuration for <see cref="SalesOrderLine"/> mapped to <c>sales."SALES_ORDER_LINE"</c>.
/// </summary>
public sealed class SalesOrderLineConfiguration : IEntityTypeConfiguration<SalesOrderLine>
{
    public void Configure(EntityTypeBuilder<SalesOrderLine> builder)
    {
        builder.ToTable("SALES_ORDER_LINE", "sales", table =>
        {
            table.HasCheckConstraint("CK_SALES_ORDER_LINE_positive_quantities", "entered_qty > 0 AND conversion_snapshot > 0 AND quantity_base > 0");
            table.HasCheckConstraint("CK_SALES_ORDER_LINE_nonnegative_amounts", "unit_price_snapshot >= 0 AND discount_amount >= 0 AND tax_amount_snapshot >= 0 AND line_total >= 0");
            table.HasCheckConstraint("CK_SALES_ORDER_LINE_tax_rate_range", "tax_rate_snapshot >= 0 AND tax_rate_snapshot <= 1");
        });

        builder.HasKey(line => line.OrderLineId);

        // Composite alternate key allows invoice and inventory ledger lines to enforce product consistency.
        builder.HasAlternateKey(line => new { line.OrganizationId, line.OrderLineId, line.ProductId });

        builder.Property(line => line.OrderLineId).HasColumnName("order_line_id").ValueGeneratedNever();
        builder.Property(line => line.OrganizationId).HasColumnName("organization_id").IsRequired();
        builder.Property(line => line.SalesOrderId).HasColumnName("sales_order_id").IsRequired();
        builder.Property(line => line.ProductId).HasColumnName("product_id").IsRequired();
        builder.Property(line => line.ProductUomId).HasColumnName("product_uom_id").IsRequired();
        builder.Property(line => line.EnteredQty).HasColumnName("entered_qty").HasColumnType("numeric(18,4)").IsRequired();
        builder.Property(line => line.ConversionSnapshot).HasColumnName("conversion_snapshot").HasColumnType("numeric(18,6)").IsRequired();
        builder.Property(line => line.QuantityBase).HasColumnName("quantity_base").HasColumnType("numeric(18,4)").IsRequired();
        builder.Property(line => line.UnitPriceSnapshot).HasColumnName("unit_price_snapshot").HasColumnType("numeric(18,4)").IsRequired();
        builder.Property(line => line.DiscountAmount).HasColumnName("discount_amount").HasColumnType("numeric(18,2)").IsRequired();
        builder.Property(line => line.TaxRateSnapshot).HasColumnName("tax_rate_snapshot").HasColumnType("numeric(9,4)").IsRequired();
        builder.Property(line => line.TaxAmountSnapshot).HasColumnName("tax_amount_snapshot").HasColumnType("numeric(18,2)").IsRequired();
        builder.Property(line => line.LineTotal).HasColumnName("line_total").HasColumnType("numeric(18,2)").IsRequired();
        builder.Property(line => line.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz").IsRequired();
        builder.Property(line => line.UpdatedAt).HasColumnName("updated_at").HasColumnType("timestamptz").IsRequired();

        builder.HasOne(line => line.SalesOrder)
            .WithMany(order => order.Lines)
            .HasForeignKey(line => new { line.OrganizationId, line.SalesOrderId })
            .HasPrincipalKey(order => new { order.OrganizationId, order.SalesOrderId })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Product>()
            .WithMany()
            .HasForeignKey(line => new { line.OrganizationId, line.ProductId })
            .HasPrincipalKey(product => new { product.OrganizationId, product.ProductId })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ProductUom>()
            .WithMany()
            .HasForeignKey(line => new { line.OrganizationId, line.ProductId, line.ProductUomId })
            .HasPrincipalKey(uom => new { uom.OrganizationId, uom.ProductId, uom.ProductUomId })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

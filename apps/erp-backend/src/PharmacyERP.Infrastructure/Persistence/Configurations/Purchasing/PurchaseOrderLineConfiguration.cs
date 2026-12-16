namespace PharmacyERP.Infrastructure.Persistence.Configurations.Purchasing;

/// <summary>
/// EF Core entity configuration for <see cref="PurchaseOrderLine"/> mapped to <c>purchasing."PURCHASE_ORDER_LINE"</c>.
/// </summary>
public sealed class PurchaseOrderLineConfiguration : IEntityTypeConfiguration<PurchaseOrderLine>
{
    public void Configure(EntityTypeBuilder<PurchaseOrderLine> builder)
    {
        builder.ToTable("PURCHASE_ORDER_LINE", "purchasing", table =>
        {
            table.HasCheckConstraint(
                "CK_PURCHASE_ORDER_LINE_positive_quantities",
                "entered_ordered_qty > 0 AND conversion_snapshot > 0 AND ordered_qty_base > 0");
            table.HasCheckConstraint(
                "CK_PURCHASE_ORDER_LINE_progress_quantities",
                "received_qty_base >= 0 AND rejected_qty_base >= 0 AND cancelled_qty_base >= 0 AND received_qty_base + cancelled_qty_base <= ordered_qty_base");
            table.HasCheckConstraint(
                "CK_PURCHASE_ORDER_LINE_nonnegative_amounts",
                "unit_cost_entered >= 0 AND unit_cost_base >= 0 AND discount_amount >= 0 AND tax_amount >= 0 AND line_total >= 0 AND allocated_additional_cost >= 0");
            table.HasCheckConstraint(
                "CK_PURCHASE_ORDER_LINE_tax_rate_range",
                "tax_rate_snapshot >= 0 AND tax_rate_snapshot <= 1");
            table.HasCheckConstraint(
                "CK_PURCHASE_ORDER_LINE_min_shelf_days",
                "min_remaining_shelf_days >= 0");
        });

        builder.HasKey(line => line.PoLineId);

        // Composite alternate keys allow vendor return lines and receiving ledger lines to enforce PO and product consistency.
        builder.HasAlternateKey(line => new { line.OrganizationId, line.PoLineId, line.ProductId });
        builder.HasAlternateKey(line => new { line.OrganizationId, line.PurchaseOrderId, line.PoLineId });

        builder.Property(line => line.PoLineId).HasColumnName("po_line_id").ValueGeneratedNever();
        builder.Property(line => line.OrganizationId).HasColumnName("organization_id").IsRequired();
        builder.Property(line => line.PurchaseOrderId).HasColumnName("purchase_order_id").IsRequired();
        builder.Property(line => line.ProductId).HasColumnName("product_id").IsRequired();
        builder.Property(line => line.ProductUomId).HasColumnName("product_uom_id").IsRequired();
        builder.Property(line => line.EnteredOrderedQty).HasColumnName("entered_ordered_qty").HasColumnType("numeric(18,4)").IsRequired();
        builder.Property(line => line.ConversionSnapshot).HasColumnName("conversion_snapshot").HasColumnType("numeric(18,6)").IsRequired();
        builder.Property(line => line.OrderedQtyBase).HasColumnName("ordered_qty_base").HasColumnType("numeric(18,4)").IsRequired();
        builder.Property(line => line.ReceivedQtyBase).HasColumnName("received_qty_base").HasColumnType("numeric(18,4)").IsRequired();
        builder.Property(line => line.RejectedQtyBase).HasColumnName("rejected_qty_base").HasColumnType("numeric(18,4)").IsRequired();
        builder.Property(line => line.CancelledQtyBase).HasColumnName("cancelled_qty_base").HasColumnType("numeric(18,4)").IsRequired();
        builder.Property(line => line.UnitCostEntered).HasColumnName("unit_cost_entered").HasColumnType("numeric(18,4)").IsRequired();
        builder.Property(line => line.UnitCostBase).HasColumnName("unit_cost_base").HasColumnType("numeric(18,4)").IsRequired();
        builder.Property(line => line.DiscountAmount).HasColumnName("discount_amount").HasColumnType("numeric(18,2)").IsRequired();
        builder.Property(line => line.TaxRateSnapshot).HasColumnName("tax_rate_snapshot").HasColumnType("numeric(9,4)").IsRequired();
        builder.Property(line => line.TaxAmount).HasColumnName("tax_amount").HasColumnType("numeric(18,2)").IsRequired();
        builder.Property(line => line.LineTotal).HasColumnName("line_total").HasColumnType("numeric(18,2)").IsRequired();
        builder.Property(line => line.AllocatedAdditionalCost).HasColumnName("allocated_additional_cost").HasColumnType("numeric(18,2)").IsRequired();
        builder.Property(line => line.MinRemainingShelfDays).HasColumnName("min_remaining_shelf_days").IsRequired();

        builder.HasIndex(line => new { line.OrganizationId, line.ProductId, line.ProductUomId });

        builder.HasOne(line => line.PurchaseOrder)
            .WithMany(order => order.Lines)
            .HasForeignKey(line => new { line.OrganizationId, line.PurchaseOrderId })
            .HasPrincipalKey(order => new { order.OrganizationId, order.PurchaseOrderId })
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

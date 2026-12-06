namespace PharmacyERP.Infrastructure.Persistence.Configurations.Sales;

/// <summary>
/// EF Core entity configuration for <see cref="SalesInvoiceLine"/> mapped to <c>sales."SALES_INVOICE_LINE"</c>.
/// </summary>
public sealed class SalesInvoiceLineConfiguration : IEntityTypeConfiguration<SalesInvoiceLine>
{
    public void Configure(EntityTypeBuilder<SalesInvoiceLine> builder)
    {
        builder.ToTable("SALES_INVOICE_LINE", "sales", table =>
        {
            table.HasCheckConstraint("CK_SALES_INVOICE_LINE_positive_quantities", "entered_qty > 0 AND conversion_snapshot > 0 AND quantity_base > 0");
            table.HasCheckConstraint("CK_SALES_INVOICE_LINE_nonnegative_amounts", "unit_price_snapshot >= 0 AND discount_amount >= 0 AND tax_amount >= 0 AND net_amount >= 0 AND unit_cost_snapshot >= 0");
            table.HasCheckConstraint("CK_SALES_INVOICE_LINE_tax_rate_range", "tax_rate_snapshot >= 0 AND tax_rate_snapshot <= 1");
            table.HasCheckConstraint("CK_SALES_INVOICE_LINE_total_math", "line_total = net_amount + tax_amount");
        });

        builder.HasKey(line => line.InvoiceLineId);

        // Composite alternate key enforces that sales return lines match the exact invoice, invoice line, and product.
        builder.HasAlternateKey(line => new { line.OrganizationId, line.InvoiceId, line.InvoiceLineId, line.ProductId });

        builder.Property(line => line.InvoiceLineId).HasColumnName("invoice_line_id").ValueGeneratedNever();
        builder.Property(line => line.OrganizationId).HasColumnName("organization_id").IsRequired();
        builder.Property(line => line.InvoiceId).HasColumnName("invoice_id").IsRequired();
        builder.Property(line => line.SourceOrderLineId).HasColumnName("source_order_line_id").IsRequired();
        builder.Property(line => line.ProductId).HasColumnName("product_id").IsRequired();
        builder.Property(line => line.ProductUomId).HasColumnName("product_uom_id").IsRequired();
        builder.Property(line => line.EnteredQty).HasColumnName("entered_qty").HasColumnType("numeric(18,4)").IsRequired();
        builder.Property(line => line.ConversionSnapshot).HasColumnName("conversion_snapshot").HasColumnType("numeric(18,6)").IsRequired();
        builder.Property(line => line.QuantityBase).HasColumnName("quantity_base").HasColumnType("numeric(18,4)").IsRequired();
        builder.Property(line => line.UnitPriceSnapshot).HasColumnName("unit_price_snapshot").HasColumnType("numeric(18,4)").IsRequired();
        builder.Property(line => line.DiscountAmount).HasColumnName("discount_amount").HasColumnType("numeric(18,2)").IsRequired();
        builder.Property(line => line.TaxRateSnapshot).HasColumnName("tax_rate_snapshot").HasColumnType("numeric(9,4)").IsRequired();
        builder.Property(line => line.TaxAmount).HasColumnName("tax_amount").HasColumnType("numeric(18,2)").IsRequired();
        builder.Property(line => line.NetAmount).HasColumnName("net_amount").HasColumnType("numeric(18,2)").IsRequired();
        builder.Property(line => line.LineTotal).HasColumnName("line_total").HasColumnType("numeric(18,2)").IsRequired();
        builder.Property(line => line.UnitCostSnapshot).HasColumnName("unit_cost_snapshot").HasColumnType("numeric(18,4)").IsRequired();

        builder.HasIndex(line => new { line.OrganizationId, line.SourceOrderLineId }).IsUnique();

        builder.HasOne(line => line.Invoice)
            .WithMany(invoice => invoice.Lines)
            .HasForeignKey(line => new { line.OrganizationId, line.InvoiceId })
            .HasPrincipalKey(invoice => new { invoice.OrganizationId, invoice.InvoiceId })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<SalesOrderLine>()
            .WithMany()
            .HasForeignKey(line => new { line.OrganizationId, line.SourceOrderLineId, line.ProductId })
            .HasPrincipalKey(orderLine => new { orderLine.OrganizationId, orderLine.OrderLineId, orderLine.ProductId })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ProductUom>()
            .WithMany()
            .HasForeignKey(line => new { line.OrganizationId, line.ProductId, line.ProductUomId })
            .HasPrincipalKey(uom => new { uom.OrganizationId, uom.ProductId, uom.ProductUomId })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

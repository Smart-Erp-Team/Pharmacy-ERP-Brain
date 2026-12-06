namespace PharmacyERP.Infrastructure.Persistence.Configurations.Sales;

/// <summary>
/// EF Core entity configuration for <see cref="SalesReturnLine"/> mapped to <c>sales."SALES_RETURN_LINE"</c>.
/// </summary>
public sealed class SalesReturnLineConfiguration : IEntityTypeConfiguration<SalesReturnLine>
{
    public void Configure(EntityTypeBuilder<SalesReturnLine> builder)
    {
        builder.ToTable("SALES_RETURN_LINE", "sales", table =>
        {
            table.HasCheckConstraint("CK_SALES_RETURN_LINE_disposition", "disposition IN ('RESTOCK', 'QUARANTINE', 'SCRAP')");
            table.HasCheckConstraint("CK_SALES_RETURN_LINE_amounts", "quantity_base > 0 AND refund_amount >= 0");
        });

        builder.HasKey(line => line.ReturnLineId);

        // Composite alternate key guarantees inventory ledger lines reference the exact return line, branch, product, batch, and destination location.
        builder.HasAlternateKey(line => new
        {
            line.OrganizationId,
            line.ReturnLineId,
            line.BranchId,
            line.ProductId,
            line.BatchId,
            line.DestinationLocationId
        });

        builder.Property(line => line.ReturnLineId).HasColumnName("return_line_id").ValueGeneratedNever();
        builder.Property(line => line.OrganizationId).HasColumnName("organization_id").IsRequired();
        builder.Property(line => line.ReturnId).HasColumnName("return_id").IsRequired();
        builder.Property(line => line.InvoiceId).HasColumnName("invoice_id").IsRequired();
        builder.Property(line => line.BranchId).HasColumnName("branch_id").IsRequired();
        builder.Property(line => line.InvoiceLineId).HasColumnName("invoice_line_id").IsRequired();
        builder.Property(line => line.ProductId).HasColumnName("product_id").IsRequired();
        builder.Property(line => line.BatchId).HasColumnName("batch_id").IsRequired();
        builder.Property(line => line.DestinationLocationId).HasColumnName("destination_location_id").IsRequired();
        builder.Property(line => line.QuantityBase).HasColumnName("quantity_base").HasColumnType("numeric(18,4)").IsRequired();
        builder.Property(line => line.RefundAmount).HasColumnName("refund_amount").HasColumnType("numeric(18,2)").IsRequired();
        builder.Property(line => line.Disposition)
            .HasColumnName("disposition")
            .HasConversion<string>()
            .HasColumnType("varchar(20)")
            .HasMaxLength(20)
            .IsRequired();

        builder.HasIndex(line => new { line.OrganizationId, line.InvoiceLineId, line.BatchId });

        builder.HasOne(line => line.SalesReturn)
            .WithMany(salesReturn => salesReturn.Lines)
            .HasForeignKey(line => new { line.OrganizationId, line.ReturnId, line.BranchId, line.InvoiceId })
            .HasPrincipalKey(salesReturn => new { salesReturn.OrganizationId, salesReturn.ReturnId, salesReturn.BranchId, salesReturn.InvoiceId })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(line => line.InvoiceLine)
            .WithMany()
            .HasForeignKey(line => new { line.OrganizationId, line.InvoiceId, line.InvoiceLineId, line.ProductId })
            .HasPrincipalKey(invoiceLine => new { invoiceLine.OrganizationId, invoiceLine.InvoiceId, invoiceLine.InvoiceLineId, invoiceLine.ProductId })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<InventoryBatch>()
            .WithMany()
            .HasForeignKey(line => new { line.OrganizationId, line.ProductId, line.BatchId })
            .HasPrincipalKey(batch => new { batch.OrganizationId, batch.ProductId, batch.BatchId })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<InventoryLocation>()
            .WithMany()
            .HasForeignKey(line => new { line.OrganizationId, line.BranchId, line.DestinationLocationId })
            .HasPrincipalKey(location => new { location.OrganizationId, location.BranchId, location.LocationId })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

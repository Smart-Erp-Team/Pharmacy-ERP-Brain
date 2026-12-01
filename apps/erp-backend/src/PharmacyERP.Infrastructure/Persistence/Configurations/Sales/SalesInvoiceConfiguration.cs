namespace PharmacyERP.Infrastructure.Persistence.Configurations.Sales;

/// <summary>
/// EF Core entity configuration for <see cref="SalesInvoice"/> mapped to <c>sales."SALES_INVOICE"</c>.
/// </summary>
public sealed class SalesInvoiceConfiguration : IEntityTypeConfiguration<SalesInvoice>
{
    public void Configure(EntityTypeBuilder<SalesInvoice> builder)
    {
        builder.ToTable("SALES_INVOICE", "sales", table =>
        {
            table.HasCheckConstraint("CK_SALES_INVOICE_status", "status IN ('ISSUED')");
            table.HasCheckConstraint("CK_SALES_INVOICE_payment_status", "payment_status IN ('PAID', 'PARTIALLY_REFUNDED', 'REFUNDED')");
            table.HasCheckConstraint("CK_SALES_INVOICE_amounts", "subtotal >= 0 AND discount_total >= 0 AND tax_total >= 0 AND grand_total >= 0 AND paid_amount >= 0 AND refunded_amount >= 0 AND refunded_amount <= paid_amount");
        });

        builder.HasKey(invoice => invoice.InvoiceId);

        // Composite alternate keys guarantee tenant and branch consistency for payments, returns, refunds, and invoice lines.
        builder.HasAlternateKey(invoice => new { invoice.OrganizationId, invoice.InvoiceId });
        builder.HasAlternateKey(invoice => new { invoice.OrganizationId, invoice.BranchId, invoice.InvoiceId });

        builder.Property(invoice => invoice.InvoiceId).HasColumnName("invoice_id").ValueGeneratedNever();
        builder.Property(invoice => invoice.OrganizationId).HasColumnName("organization_id").IsRequired();
        builder.Property(invoice => invoice.BranchId).HasColumnName("branch_id").IsRequired();
        builder.Property(invoice => invoice.SalesOrderId).HasColumnName("sales_order_id").IsRequired();
        builder.Property(invoice => invoice.InvoiceNo).HasColumnName("invoice_no").HasColumnType("varchar(40)").HasMaxLength(40).IsRequired();
        builder.Property(invoice => invoice.Status)
            .HasColumnName("status")
            .HasConversion<string>()
            .HasColumnType("varchar(20)")
            .HasMaxLength(20)
            .IsRequired();
        builder.Property(invoice => invoice.CurrencyCode)
            .HasColumnName("currency_code")
            .HasColumnType("char(3)")
            .HasMaxLength(3)
            .IsFixedLength()
            .IsRequired();
        builder.Property(invoice => invoice.Subtotal).HasColumnName("subtotal").HasColumnType("numeric(18,2)").IsRequired();
        builder.Property(invoice => invoice.DiscountTotal).HasColumnName("discount_total").HasColumnType("numeric(18,2)").IsRequired();
        builder.Property(invoice => invoice.TaxTotal).HasColumnName("tax_total").HasColumnType("numeric(18,2)").IsRequired();
        builder.Property(invoice => invoice.GrandTotal).HasColumnName("grand_total").HasColumnType("numeric(18,2)").IsRequired();
        builder.Property(invoice => invoice.PaidAmount).HasColumnName("paid_amount").HasColumnType("numeric(18,2)").IsRequired();
        builder.Property(invoice => invoice.RefundedAmount).HasColumnName("refunded_amount").HasColumnType("numeric(18,2)").IsRequired();
        builder.Property(invoice => invoice.PaymentStatus)
            .HasColumnName("payment_status")
            .HasConversion<string>()
            .HasColumnType("varchar(30)")
            .HasMaxLength(30)
            .IsRequired();
        builder.Property(invoice => invoice.IssuedAt).HasColumnName("issued_at").HasColumnType("timestamptz").IsRequired();
        builder.Property(invoice => invoice.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz").IsRequired();
        builder.Property(invoice => invoice.UpdatedAt).HasColumnName("updated_at").HasColumnType("timestamptz").IsRequired();

        builder.HasIndex(invoice => new { invoice.OrganizationId, invoice.BranchId, invoice.InvoiceNo }).IsUnique();
        builder.HasIndex(invoice => new { invoice.OrganizationId, invoice.SalesOrderId }).IsUnique();
        builder.HasIndex(invoice => new { invoice.OrganizationId, invoice.BranchId, invoice.IssuedAt, invoice.InvoiceId });
        builder.HasIndex(invoice => new { invoice.OrganizationId, invoice.UpdatedAt, invoice.InvoiceId });

        builder.HasOne(invoice => invoice.SalesOrder)
            .WithMany()
            .HasForeignKey(invoice => new { invoice.OrganizationId, invoice.BranchId, invoice.SalesOrderId })
            .HasPrincipalKey(order => new { order.OrganizationId, order.BranchId, order.SalesOrderId })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Branch>()
            .WithMany()
            .HasForeignKey(invoice => new { invoice.OrganizationId, invoice.BranchId })
            .HasPrincipalKey(branch => new { branch.OrganizationId, branch.BranchId })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

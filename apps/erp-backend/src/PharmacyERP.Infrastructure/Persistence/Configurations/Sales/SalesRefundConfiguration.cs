namespace PharmacyERP.Infrastructure.Persistence.Configurations.Sales;

/// <summary>
/// EF Core entity configuration for <see cref="SalesRefund"/> mapped to <c>sales."SALES_REFUND"</c>.
/// </summary>
public sealed class SalesRefundConfiguration : IEntityTypeConfiguration<SalesRefund>
{
    public void Configure(EntityTypeBuilder<SalesRefund> builder)
    {
        builder.ToTable("SALES_REFUND", "sales", table =>
        {
            table.HasCheckConstraint("CK_SALES_REFUND_method", "method IN ('CASH')");
            table.HasCheckConstraint("CK_SALES_REFUND_amount", "amount > 0");
        });

        builder.HasKey(refund => refund.RefundId);
        builder.HasAlternateKey(refund => new { refund.OrganizationId, refund.RefundId });

        builder.Property(refund => refund.RefundId).HasColumnName("refund_id").ValueGeneratedNever();
        builder.Property(refund => refund.OrganizationId).HasColumnName("organization_id").IsRequired();
        builder.Property(refund => refund.BranchId).HasColumnName("branch_id").IsRequired();
        builder.Property(refund => refund.SalesReturnId).HasColumnName("sales_return_id").IsRequired();
        builder.Property(refund => refund.InvoiceId).HasColumnName("invoice_id").IsRequired();
        builder.Property(refund => refund.ProcessedByEmployeeId).HasColumnName("processed_by_employee_id").IsRequired();
        builder.Property(refund => refund.Amount).HasColumnName("amount").HasColumnType("numeric(18,2)").IsRequired();
        builder.Property(refund => refund.Method)
            .HasColumnName("method")
            .HasConversion<string>()
            .HasColumnType("varchar(20)")
            .HasMaxLength(20)
            .IsRequired();
        builder.Property(refund => refund.IdempotencyKey).HasColumnName("idempotency_key").HasColumnType("varchar(100)").HasMaxLength(100).IsRequired();
        builder.Property(refund => refund.RefundedAt).HasColumnName("refunded_at").HasColumnType("timestamptz").IsRequired();

        builder.HasIndex(refund => new { refund.OrganizationId, refund.BranchId, refund.IdempotencyKey }).IsUnique();
        builder.HasIndex(refund => new { refund.OrganizationId, refund.SalesReturnId });

        builder.HasOne(refund => refund.SalesReturn)
            .WithMany(salesReturn => salesReturn.Refunds)
            .HasForeignKey(refund => new { refund.OrganizationId, refund.SalesReturnId, refund.BranchId, refund.InvoiceId })
            .HasPrincipalKey(salesReturn => new { salesReturn.OrganizationId, salesReturn.ReturnId, salesReturn.BranchId, salesReturn.InvoiceId })
            .OnDelete(DeleteBehavior.Restrict);

        // Explicitly bind the Invoice navigation to the composite tenant/branch/invoice key to prevent EF shadow FKs.
        builder.HasOne(refund => refund.Invoice)
            .WithMany()
            .HasForeignKey(refund => new { refund.OrganizationId, refund.BranchId, refund.InvoiceId })
            .HasPrincipalKey(invoice => new { invoice.OrganizationId, invoice.BranchId, invoice.InvoiceId })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Employee>()
            .WithMany()
            .HasForeignKey(refund => new { refund.OrganizationId, refund.ProcessedByEmployeeId })
            .HasPrincipalKey(employee => new { employee.OrganizationId, employee.EmployeeId })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

namespace PharmacyERP.Infrastructure.Persistence.Configurations.Sales;

/// <summary>
/// EF Core entity configuration for <see cref="SalesPayment"/> mapped to <c>sales."SALES_PAYMENT"</c>.
/// </summary>
public sealed class SalesPaymentConfiguration : IEntityTypeConfiguration<SalesPayment>
{
    public void Configure(EntityTypeBuilder<SalesPayment> builder)
    {
        builder.ToTable("SALES_PAYMENT", "sales", table =>
        {
            table.HasCheckConstraint("CK_SALES_PAYMENT_method", "method IN ('CASH')");
            table.HasCheckConstraint("CK_SALES_PAYMENT_amounts", "amount_due > 0 AND cash_tendered_amount >= amount_due AND change_amount = cash_tendered_amount - amount_due");
        });

        builder.HasKey(payment => payment.PaymentId);
        builder.HasAlternateKey(payment => new { payment.OrganizationId, payment.PaymentId });

        builder.Property(payment => payment.PaymentId).HasColumnName("payment_id").ValueGeneratedNever();
        builder.Property(payment => payment.OrganizationId).HasColumnName("organization_id").IsRequired();
        builder.Property(payment => payment.BranchId).HasColumnName("branch_id").IsRequired();
        builder.Property(payment => payment.InvoiceId).HasColumnName("invoice_id").IsRequired();
        builder.Property(payment => payment.ReceivedByEmployeeId).HasColumnName("received_by_employee_id").IsRequired();
        builder.Property(payment => payment.AmountDue).HasColumnName("amount_due").HasColumnType("numeric(18,2)").IsRequired();
        builder.Property(payment => payment.CashTenderedAmount).HasColumnName("cash_tendered_amount").HasColumnType("numeric(18,2)").IsRequired();
        builder.Property(payment => payment.ChangeAmount).HasColumnName("change_amount").HasColumnType("numeric(18,2)").IsRequired();
        builder.Property(payment => payment.Method)
            .HasColumnName("method")
            .HasConversion<string>()
            .HasColumnType("varchar(20)")
            .HasMaxLength(20)
            .IsRequired();
        builder.Property(payment => payment.IdempotencyKey).HasColumnName("idempotency_key").HasColumnType("varchar(100)").HasMaxLength(100).IsRequired();
        builder.Property(payment => payment.PaidAt).HasColumnName("paid_at").HasColumnType("timestamptz").IsRequired();
        builder.Property(payment => payment.Note).HasColumnName("note").HasColumnType("varchar(500)").HasMaxLength(500);

        builder.HasIndex(payment => new { payment.OrganizationId, payment.BranchId, payment.IdempotencyKey }).IsUnique();
        builder.HasIndex(payment => new { payment.OrganizationId, payment.InvoiceId, payment.PaidAt });

        builder.HasOne(payment => payment.Invoice)
            .WithMany(invoice => invoice.Payments)
            .HasForeignKey(payment => new { payment.OrganizationId, payment.BranchId, payment.InvoiceId })
            .HasPrincipalKey(invoice => new { invoice.OrganizationId, invoice.BranchId, invoice.InvoiceId })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Employee>()
            .WithMany()
            .HasForeignKey(payment => new { payment.OrganizationId, payment.ReceivedByEmployeeId })
            .HasPrincipalKey(employee => new { employee.OrganizationId, employee.EmployeeId })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

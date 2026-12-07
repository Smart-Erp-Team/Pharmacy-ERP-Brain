namespace PharmacyERP.Infrastructure.Persistence.Configurations.Purchasing;

/// <summary>
/// EF Core entity configuration for <see cref="SupplierPayment"/> mapped to <c>purchasing."SUPPLIER_PAYMENT"</c>.
/// </summary>
public sealed class SupplierPaymentConfiguration : IEntityTypeConfiguration<SupplierPayment>
{
    public void Configure(EntityTypeBuilder<SupplierPayment> builder)
    {
        builder.ToTable("SUPPLIER_PAYMENT", "purchasing", table =>
        {
            table.HasCheckConstraint("CK_SUPPLIER_PAYMENT_amount", "amount > 0");
            table.HasCheckConstraint("CK_SUPPLIER_PAYMENT_method", "method IN ('CASH')");
        });

        builder.HasKey(payment => payment.SupplierPaymentId);
        builder.HasAlternateKey(payment => new { payment.OrganizationId, payment.SupplierPaymentId });

        builder.Property(payment => payment.SupplierPaymentId).HasColumnName("supplier_payment_id").ValueGeneratedNever();
        builder.Property(payment => payment.OrganizationId).HasColumnName("organization_id").IsRequired();
        builder.Property(payment => payment.SupplierId).HasColumnName("supplier_id").IsRequired();
        builder.Property(payment => payment.PurchaseOrderId).HasColumnName("purchase_order_id").IsRequired();
        builder.Property(payment => payment.RecordedByEmployeeId).HasColumnName("recorded_by_employee_id").IsRequired();
        builder.Property(payment => payment.Amount).HasColumnName("amount").HasColumnType("numeric(18,2)").IsRequired();
        builder.Property(payment => payment.CurrencyCode)
            .HasColumnName("currency_code")
            .HasColumnType("char(3)")
            .HasMaxLength(3)
            .IsFixedLength()
            .IsRequired();
        builder.Property(payment => payment.Method)
            .HasColumnName("method")
            .HasConversion<string>()
            .HasColumnType("varchar(20)")
            .HasMaxLength(20)
            .IsRequired();
        builder.Property(payment => payment.PaymentReference).HasColumnName("payment_reference").HasColumnType("varchar(100)").HasMaxLength(100);
        builder.Property(payment => payment.IdempotencyKey).HasColumnName("idempotency_key").HasColumnType("varchar(100)").HasMaxLength(100).IsRequired();
        builder.Property(payment => payment.PaidAt).HasColumnName("paid_at").HasColumnType("timestamptz").IsRequired();
        builder.Property(payment => payment.Note).HasColumnName("note").HasColumnType("varchar(250)").HasMaxLength(250);

        builder.HasIndex(payment => new { payment.OrganizationId, payment.IdempotencyKey }).IsUnique();
        builder.HasIndex(payment => new { payment.OrganizationId, payment.SupplierId, payment.PaidAt });
        builder.HasIndex(payment => new { payment.OrganizationId, payment.PurchaseOrderId, payment.PaidAt });

        // Composite FK ensures the payment belongs to the same organization and supplier as the target purchase order.
        builder.HasOne(payment => payment.PurchaseOrder)
            .WithMany()
            .HasForeignKey(payment => new { payment.OrganizationId, payment.PurchaseOrderId, payment.SupplierId })
            .HasPrincipalKey(order => new { order.OrganizationId, order.PurchaseOrderId, order.SupplierId })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Supplier>()
            .WithMany()
            .HasForeignKey(payment => new { payment.OrganizationId, payment.SupplierId })
            .HasPrincipalKey(supplier => new { supplier.OrganizationId, supplier.SupplierId })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Employee>()
            .WithMany()
            .HasForeignKey(payment => new { payment.OrganizationId, payment.RecordedByEmployeeId })
            .HasPrincipalKey(employee => new { employee.OrganizationId, employee.EmployeeId })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

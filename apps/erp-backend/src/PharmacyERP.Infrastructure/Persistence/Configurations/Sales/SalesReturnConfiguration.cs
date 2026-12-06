namespace PharmacyERP.Infrastructure.Persistence.Configurations.Sales;

/// <summary>
/// EF Core entity configuration for <see cref="SalesReturn"/> mapped to <c>sales."SALES_RETURN"</c>.
/// </summary>
public sealed class SalesReturnConfiguration : IEntityTypeConfiguration<SalesReturn>
{
    public void Configure(EntityTypeBuilder<SalesReturn> builder)
    {
        builder.ToTable("SALES_RETURN", "sales", table =>
        {
            table.HasCheckConstraint("CK_SALES_RETURN_status", "status IN ('DRAFT', 'POSTED', 'CANCELLED')");
            table.HasCheckConstraint("CK_SALES_RETURN_refund_status", "refund_status IN ('NOT_REFUNDED', 'PARTIALLY_REFUNDED', 'REFUNDED')");
            table.HasCheckConstraint("CK_SALES_RETURN_refund_amount", "refund_amount >= 0");
            table.HasCheckConstraint("CK_SALES_RETURN_distinct_approver", "approved_by_employee_id IS NULL OR approved_by_employee_id <> received_by_employee_id");
        });

        builder.HasKey(salesReturn => salesReturn.ReturnId);

        // Composite alternate keys enforce matching tenant, branch, and invoice across return lines, refunds, and ledger rows.
        builder.HasAlternateKey(salesReturn => new { salesReturn.OrganizationId, salesReturn.ReturnId, salesReturn.BranchId, salesReturn.InvoiceId });
        builder.HasAlternateKey(salesReturn => new { salesReturn.OrganizationId, salesReturn.BranchId, salesReturn.ReturnId });

        builder.Property(salesReturn => salesReturn.ReturnId).HasColumnName("return_id").ValueGeneratedNever();
        builder.Property(salesReturn => salesReturn.OrganizationId).HasColumnName("organization_id").IsRequired();
        builder.Property(salesReturn => salesReturn.InvoiceId).HasColumnName("invoice_id").IsRequired();
        builder.Property(salesReturn => salesReturn.BranchId).HasColumnName("branch_id").IsRequired();
        builder.Property(salesReturn => salesReturn.ReceivedByEmployeeId).HasColumnName("received_by_employee_id").IsRequired();
        builder.Property(salesReturn => salesReturn.ApprovedByEmployeeId).HasColumnName("approved_by_employee_id");
        builder.Property(salesReturn => salesReturn.ReturnNo).HasColumnName("return_no").HasColumnType("varchar(40)").HasMaxLength(40).IsRequired();
        builder.Property(salesReturn => salesReturn.Status)
            .HasColumnName("status")
            .HasConversion<string>()
            .HasColumnType("varchar(20)")
            .HasMaxLength(20)
            .IsRequired();
        builder.Property(salesReturn => salesReturn.ReasonCode).HasColumnName("reason_code").HasColumnType("varchar(40)").HasMaxLength(40).IsRequired();
        builder.Property(salesReturn => salesReturn.RefundAmount).HasColumnName("refund_amount").HasColumnType("numeric(18,2)").IsRequired();
        builder.Property(salesReturn => salesReturn.RefundStatus)
            .HasColumnName("refund_status")
            .HasConversion<string>()
            .HasColumnType("varchar(30)")
            .HasMaxLength(30)
            .IsRequired();
        builder.Property(salesReturn => salesReturn.IdempotencyKey).HasColumnName("idempotency_key").HasColumnType("varchar(100)").HasMaxLength(100).IsRequired();
        builder.Property(salesReturn => salesReturn.ReceivedAt).HasColumnName("received_at").HasColumnType("timestamptz").IsRequired();

        builder.HasIndex(salesReturn => new { salesReturn.OrganizationId, salesReturn.BranchId, salesReturn.ReturnNo }).IsUnique();
        builder.HasIndex(salesReturn => new { salesReturn.OrganizationId, salesReturn.BranchId, salesReturn.IdempotencyKey }).IsUnique();
        builder.HasIndex(salesReturn => new { salesReturn.OrganizationId, salesReturn.BranchId, salesReturn.ReceivedAt, salesReturn.ReturnId });
        builder.HasIndex(salesReturn => new { salesReturn.OrganizationId, salesReturn.ReceivedAt, salesReturn.ReturnId }, "IX_SALES_RETURN_org_received_at_return_id");

        builder.HasOne(salesReturn => salesReturn.Invoice)
            .WithMany(invoice => invoice.Returns)
            .HasForeignKey(salesReturn => new { salesReturn.OrganizationId, salesReturn.BranchId, salesReturn.InvoiceId })
            .HasPrincipalKey(invoice => new { invoice.OrganizationId, invoice.BranchId, invoice.InvoiceId })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Employee>()
            .WithMany()
            .HasForeignKey(salesReturn => new { salesReturn.OrganizationId, salesReturn.ReceivedByEmployeeId })
            .HasPrincipalKey(employee => new { employee.OrganizationId, employee.EmployeeId })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Employee>()
            .WithMany()
            .HasForeignKey(salesReturn => new { salesReturn.OrganizationId, salesReturn.ApprovedByEmployeeId })
            .HasPrincipalKey(employee => new { employee.OrganizationId, employee.EmployeeId })
            .IsRequired(false)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

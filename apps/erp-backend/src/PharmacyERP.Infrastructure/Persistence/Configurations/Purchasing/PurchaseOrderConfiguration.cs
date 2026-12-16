namespace PharmacyERP.Infrastructure.Persistence.Configurations.Purchasing;

/// <summary>
/// EF Core entity configuration for <see cref="PurchaseOrder"/> mapped to <c>purchasing."PURCHASE_ORDER"</c>.
/// </summary>
public sealed class PurchaseOrderConfiguration : IEntityTypeConfiguration<PurchaseOrder>
{
    public void Configure(EntityTypeBuilder<PurchaseOrder> builder)
    {
        builder.ToTable("PURCHASE_ORDER", "purchasing", table =>
        {
            table.HasCheckConstraint(
                "CK_PURCHASE_ORDER_status",
                "status IN ('DRAFT', 'APPROVED', 'ORDERED', 'PARTIALLY_RECEIVED', 'RECEIVED', 'CLOSED', 'CANCELLED')");
            table.HasCheckConstraint(
                "CK_PURCHASE_ORDER_payment_status",
                "payment_status IN ('UNPAID', 'PARTIALLY_PAID', 'PAID')");
            table.HasCheckConstraint(
                "CK_PURCHASE_ORDER_created_by_type",
                "created_by_type IN ('USER', 'AI_ASSISTED')");
            table.HasCheckConstraint(
                "CK_PURCHASE_ORDER_amounts",
                "subtotal >= 0 AND tax_total >= 0 AND additional_costs >= 0 AND total_amount >= 0 AND paid_amount >= 0 AND paid_amount <= total_amount");
        });

        builder.HasKey(order => order.PurchaseOrderId);

        // Composite alternate keys enforce tenant, supplier, and branch-scoped integrity across PO lines, payments, and receiving ledger rows.
        builder.HasAlternateKey(order => new { order.OrganizationId, order.PurchaseOrderId });
        builder.HasAlternateKey(order => new { order.OrganizationId, order.PurchaseOrderId, order.SupplierId });
        builder.HasAlternateKey(order => new { order.OrganizationId, order.BranchId, order.PurchaseOrderId });

        builder.Property(order => order.PurchaseOrderId).HasColumnName("purchase_order_id").ValueGeneratedNever();
        builder.Property(order => order.OrganizationId).HasColumnName("organization_id").IsRequired();
        builder.Property(order => order.SupplierId).HasColumnName("supplier_id").IsRequired();
        builder.Property(order => order.BranchId).HasColumnName("branch_id").IsRequired();
        builder.Property(order => order.CreatedByEmployeeId).HasColumnName("created_by_employee_id").IsRequired();
        builder.Property(order => order.PoNo).HasColumnName("po_no").HasColumnType("varchar(40)").HasMaxLength(40).IsRequired();
        builder.Property(order => order.Status)
            .HasColumnName("status")
            .HasConversion<string>()
            .HasColumnType("varchar(30)")
            .HasMaxLength(30)
            .IsRequired();
        builder.Property(order => order.ExpectedOn).HasColumnName("expected_on").HasColumnType("date");
        builder.Property(order => order.CurrencyCode)
            .HasColumnName("currency_code")
            .HasColumnType("char(3)")
            .HasMaxLength(3)
            .IsFixedLength()
            .IsRequired();
        builder.Property(order => order.Subtotal).HasColumnName("subtotal").HasColumnType("numeric(18,2)").IsRequired();
        builder.Property(order => order.TaxTotal).HasColumnName("tax_total").HasColumnType("numeric(18,2)").IsRequired();
        builder.Property(order => order.AdditionalCosts).HasColumnName("additional_costs").HasColumnType("numeric(18,2)").IsRequired();
        builder.Property(order => order.TotalAmount).HasColumnName("total_amount").HasColumnType("numeric(18,2)").IsRequired();
        builder.Property(order => order.PaidAmount).HasColumnName("paid_amount").HasColumnType("numeric(18,2)").IsRequired();
        builder.Property(order => order.PaymentStatus)
            .HasColumnName("payment_status")
            .HasConversion<string>()
            .HasColumnType("varchar(30)")
            .HasMaxLength(30)
            .IsRequired();
        builder.Property(order => order.CreatedByType)
            .HasColumnName("created_by_type")
            .HasConversion<string>()
            .HasColumnType("varchar(20)")
            .HasMaxLength(20)
            .IsRequired();
        builder.Property(order => order.IdempotencyKey).HasColumnName("idempotency_key").HasColumnType("varchar(100)").HasMaxLength(100).IsRequired();
        builder.Property(order => order.OrderedAt).HasColumnName("ordered_at").HasColumnType("timestamptz");
        builder.Property(order => order.RowVersion).HasColumnName("row_version").IsConcurrencyToken().IsRequired();
        builder.Property(order => order.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz").IsRequired();
        builder.Property(order => order.UpdatedAt).HasColumnName("updated_at").HasColumnType("timestamptz").IsRequired();

        builder.HasIndex(order => new { order.OrganizationId, order.PoNo }).IsUnique();
        builder.HasIndex(order => new { order.OrganizationId, order.IdempotencyKey }).IsUnique();
        builder.HasIndex(order => new { order.OrganizationId, order.BranchId, order.Status, order.CreatedAt });
        builder.HasIndex(order => new { order.OrganizationId, order.SupplierId, order.Status });
        builder.HasIndex(order => new { order.OrganizationId, order.UpdatedAt, order.PurchaseOrderId });

        builder.HasOne<Supplier>()
            .WithMany()
            .HasForeignKey(order => new { order.OrganizationId, order.SupplierId })
            .HasPrincipalKey(supplier => new { supplier.OrganizationId, supplier.SupplierId })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Branch>()
            .WithMany()
            .HasForeignKey(order => new { order.OrganizationId, order.BranchId })
            .HasPrincipalKey(branch => new { branch.OrganizationId, branch.BranchId })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Employee>()
            .WithMany()
            .HasForeignKey(order => new { order.OrganizationId, order.CreatedByEmployeeId })
            .HasPrincipalKey(employee => new { employee.OrganizationId, employee.EmployeeId })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

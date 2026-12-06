namespace PharmacyERP.Infrastructure.Persistence.Configurations.Sales;

/// <summary>
/// EF Core entity configuration for <see cref="SalesOrder"/> mapped to <c>sales."SALES_ORDER"</c>.
/// </summary>
public sealed class SalesOrderConfiguration : IEntityTypeConfiguration<SalesOrder>
{
    public void Configure(EntityTypeBuilder<SalesOrder> builder)
    {
        builder.ToTable("SALES_ORDER", "sales", table =>
        {
            table.HasCheckConstraint("CK_SALES_ORDER_channel", "channel IN ('POS')");
            table.HasCheckConstraint("CK_SALES_ORDER_status", "order_status IN ('DRAFT', 'COMPLETED', 'CANCELLED')");
        });

        builder.HasKey(order => order.SalesOrderId);

        // Composite alternate keys enforce tenant and branch-scoped relational integrity for child lines, invoices, and ledger rows.
        builder.HasAlternateKey(order => new { order.OrganizationId, order.SalesOrderId });
        builder.HasAlternateKey(order => new { order.OrganizationId, order.BranchId, order.SalesOrderId });

        builder.Property(order => order.SalesOrderId).HasColumnName("sales_order_id").ValueGeneratedNever();
        builder.Property(order => order.OrganizationId).HasColumnName("organization_id").IsRequired();
        builder.Property(order => order.BranchId).HasColumnName("branch_id").IsRequired();
        builder.Property(order => order.CreatedByEmployeeId).HasColumnName("created_by_employee_id").IsRequired();
        builder.Property(order => order.OrderNo).HasColumnName("order_no").HasColumnType("varchar(40)").HasMaxLength(40).IsRequired();
        builder.Property(order => order.Channel)
            .HasColumnName("channel")
            .HasConversion<string>()
            .HasColumnType("varchar(20)")
            .HasMaxLength(20)
            .IsRequired();
        builder.Property(order => order.OrderStatus)
            .HasColumnName("order_status")
            .HasConversion<string>()
            .HasColumnType("varchar(20)")
            .HasMaxLength(20)
            .IsRequired();
        builder.Property(order => order.CurrencyCode)
            .HasColumnName("currency_code")
            .HasColumnType("char(3)")
            .HasMaxLength(3)
            .IsFixedLength()
            .IsRequired();
        builder.Property(order => order.IdempotencyKey).HasColumnName("idempotency_key").HasColumnType("varchar(100)").HasMaxLength(100).IsRequired();
        builder.Property(order => order.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz").IsRequired();
        builder.Property(order => order.CompletedAt).HasColumnName("completed_at").HasColumnType("timestamptz");

        builder.HasIndex(order => new { order.OrganizationId, order.BranchId, order.OrderNo }).IsUnique();
        builder.HasIndex(order => new { order.OrganizationId, order.BranchId, order.IdempotencyKey }).IsUnique();
        builder.HasIndex(order => new { order.OrganizationId, order.BranchId, order.OrderStatus, order.CreatedAt });
        builder.HasIndex(order => new { order.OrganizationId, order.BranchId, order.CreatedAt, order.SalesOrderId }, "IX_SALES_ORDER_org_branch_created_at_order_id");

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

namespace PharmacyERP.Infrastructure.Persistence.Configurations.Purchasing;

/// <summary>
/// EF Core entity configuration for <see cref="VendorReturn"/> mapped to <c>purchasing."VENDOR_RETURN"</c>.
/// </summary>
public sealed class VendorReturnConfiguration : IEntityTypeConfiguration<VendorReturn>
{
    public void Configure(EntityTypeBuilder<VendorReturn> builder)
    {
        builder.ToTable("VENDOR_RETURN", "purchasing", table =>
        {
            table.HasCheckConstraint("CK_VENDOR_RETURN_status", "status IN ('DRAFT', 'POSTED', 'CANCELLED')");
        });

        builder.HasKey(vendorReturn => vendorReturn.VendorReturnId);

        // Composite alternate keys enforce matching tenant and branch across lines and VENDOR_RETURN_OUT inventory ledger rows.
        builder.HasAlternateKey(vendorReturn => new { vendorReturn.OrganizationId, vendorReturn.VendorReturnId, vendorReturn.BranchId });
        builder.HasAlternateKey(vendorReturn => new { vendorReturn.OrganizationId, vendorReturn.VendorReturnId });

        builder.Property(vendorReturn => vendorReturn.VendorReturnId).HasColumnName("vendor_return_id").ValueGeneratedNever();
        builder.Property(vendorReturn => vendorReturn.OrganizationId).HasColumnName("organization_id").IsRequired();
        builder.Property(vendorReturn => vendorReturn.SupplierId).HasColumnName("supplier_id").IsRequired();
        builder.Property(vendorReturn => vendorReturn.BranchId).HasColumnName("branch_id").IsRequired();
        builder.Property(vendorReturn => vendorReturn.CreatedByEmployeeId).HasColumnName("created_by_employee_id").IsRequired();
        builder.Property(vendorReturn => vendorReturn.ReturnNo).HasColumnName("return_no").HasColumnType("varchar(40)").HasMaxLength(40).IsRequired();
        builder.Property(vendorReturn => vendorReturn.Status)
            .HasColumnName("status")
            .HasConversion<string>()
            .HasColumnType("varchar(20)")
            .HasMaxLength(20)
            .IsRequired();
        builder.Property(vendorReturn => vendorReturn.ReasonCode).HasColumnName("reason_code").HasColumnType("varchar(40)").HasMaxLength(40).IsRequired();
        builder.Property(vendorReturn => vendorReturn.Note).HasColumnName("note").HasColumnType("varchar(500)").HasMaxLength(500);
        builder.Property(vendorReturn => vendorReturn.IdempotencyKey).HasColumnName("idempotency_key").HasColumnType("varchar(100)").HasMaxLength(100).IsRequired();
        builder.Property(vendorReturn => vendorReturn.RowVersion).HasColumnName("row_version").IsConcurrencyToken().IsRequired();
        builder.Property(vendorReturn => vendorReturn.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz").IsRequired();
        builder.Property(vendorReturn => vendorReturn.PostedAt).HasColumnName("posted_at").HasColumnType("timestamptz");

        builder.HasIndex(vendorReturn => new { vendorReturn.OrganizationId, vendorReturn.BranchId, vendorReturn.ReturnNo }).IsUnique();
        builder.HasIndex(vendorReturn => new { vendorReturn.OrganizationId, vendorReturn.BranchId, vendorReturn.IdempotencyKey }).IsUnique();
        builder.HasIndex(vendorReturn => new { vendorReturn.OrganizationId, vendorReturn.BranchId, vendorReturn.Status, vendorReturn.CreatedAt });
        builder.HasIndex(vendorReturn => new { vendorReturn.OrganizationId, vendorReturn.SupplierId, vendorReturn.CreatedAt });

        builder.HasOne<Supplier>()
            .WithMany()
            .HasForeignKey(vendorReturn => new { vendorReturn.OrganizationId, vendorReturn.SupplierId })
            .HasPrincipalKey(supplier => new { supplier.OrganizationId, supplier.SupplierId })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Branch>()
            .WithMany()
            .HasForeignKey(vendorReturn => new { vendorReturn.OrganizationId, vendorReturn.BranchId })
            .HasPrincipalKey(branch => new { branch.OrganizationId, branch.BranchId })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Employee>()
            .WithMany()
            .HasForeignKey(vendorReturn => new { vendorReturn.OrganizationId, vendorReturn.CreatedByEmployeeId })
            .HasPrincipalKey(employee => new { employee.OrganizationId, employee.EmployeeId })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

namespace PharmacyERP.Infrastructure.Persistence.Configurations.Purchasing;

/// <summary>
/// EF Core entity configuration for <see cref="Supplier"/> mapped to <c>purchasing."SUPPLIER"</c>.
/// </summary>
public sealed class SupplierConfiguration : IEntityTypeConfiguration<Supplier>
{
    public void Configure(EntityTypeBuilder<Supplier> builder)
    {
        builder.ToTable("SUPPLIER", "purchasing", table =>
        {
            table.HasCheckConstraint("CK_SUPPLIER_default_lead_time_days", "default_lead_time_days >= 0");
        });

        builder.HasKey(supplier => supplier.SupplierId);
        builder.HasAlternateKey(supplier => new { supplier.OrganizationId, supplier.SupplierId });

        builder.Property(supplier => supplier.SupplierId).HasColumnName("supplier_id").ValueGeneratedNever();
        builder.Property(supplier => supplier.OrganizationId).HasColumnName("organization_id").IsRequired();
        builder.Property(supplier => supplier.SupplierCode).HasColumnName("supplier_code").HasColumnType("varchar(30)").HasMaxLength(30).IsRequired();
        builder.Property(supplier => supplier.LegalName).HasColumnName("legal_name").HasColumnType("varchar(180)").HasMaxLength(180).IsRequired();
        builder.Property(supplier => supplier.TaxRegistrationNumber).HasColumnName("tax_registration_number").HasColumnType("varchar(60)").HasMaxLength(60);
        builder.Property(supplier => supplier.ContactEmail).HasColumnName("contact_email").HasColumnType("varchar(254)").HasMaxLength(254);
        builder.Property(supplier => supplier.Phone).HasColumnName("phone").HasColumnType("varchar(30)").HasMaxLength(30);
        builder.Property(supplier => supplier.DefaultLeadTimeDays).HasColumnName("default_lead_time_days").IsRequired();
        builder.Property(supplier => supplier.IsActive).HasColumnName("is_active").IsRequired();
        builder.Property(supplier => supplier.RowVersion).HasColumnName("row_version").IsConcurrencyToken().IsRequired();
        builder.Property(supplier => supplier.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz").IsRequired();
        builder.Property(supplier => supplier.UpdatedAt).HasColumnName("updated_at").HasColumnType("timestamptz").IsRequired();

        builder.ComplexProperty(supplier => supplier.Address, address =>
        {
            address.Property(x => x.Line1).HasColumnName("address_line1").HasColumnType("varchar(200)").HasMaxLength(200).IsRequired();
            address.Property(x => x.Line2).HasColumnName("address_line2").HasColumnType("varchar(200)").HasMaxLength(200);
            address.Property(x => x.City).HasColumnName("address_city").HasColumnType("varchar(100)").HasMaxLength(100).IsRequired();
            address.Property(x => x.Region).HasColumnName("address_region").HasColumnType("varchar(100)").HasMaxLength(100);
            address.Property(x => x.PostalCode).HasColumnName("address_postal_code").HasColumnType("varchar(20)").HasMaxLength(20);
            address.Property(x => x.CountryCode).HasColumnName("address_country_code").HasColumnType("char(2)").HasMaxLength(2).IsRequired();
        });

        builder.HasIndex(supplier => new { supplier.OrganizationId, supplier.SupplierCode }).IsUnique();
        builder.HasIndex(supplier => new { supplier.OrganizationId, supplier.TaxRegistrationNumber })
            .IsUnique()
            .HasFilter("tax_registration_number IS NOT NULL");
        builder.HasIndex(supplier => new { supplier.OrganizationId, supplier.IsActive, supplier.LegalName });

        builder.HasOne<Organization>()
            .WithMany()
            .HasForeignKey(supplier => supplier.OrganizationId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

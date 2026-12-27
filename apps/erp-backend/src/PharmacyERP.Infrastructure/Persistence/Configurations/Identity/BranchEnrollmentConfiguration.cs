namespace PharmacyERP.Infrastructure.Persistence.Configurations.Identity;

public sealed class BranchEnrollmentConfiguration : IEntityTypeConfiguration<BranchEnrollment>
{
    public void Configure(EntityTypeBuilder<BranchEnrollment> builder)
    {
        builder.ToTable("BRANCH_ENROLLMENT", "identity", table =>
        {
            table.HasCheckConstraint(
                "CK_BRANCH_ENROLLMENT_previous_credential_consistency",
                "(previous_runtime_credential_hash IS NULL) = (previous_runtime_credential_expires_at IS NULL)");
        });
        builder.HasKey(x => x.EnrollmentId);
        builder.Property(x => x.EnrollmentId).HasColumnName("enrollment_id").ValueGeneratedNever();
        builder.Property(x => x.OrganizationId).HasColumnName("organization_id").IsRequired();
        builder.Property(x => x.BranchId).HasColumnName("branch_id").IsRequired();
        builder.Property(x => x.TokenHash).HasColumnName("token_hash").HasColumnType("bytea").IsRequired();
        builder.Property(x => x.ExpiresAt).HasColumnName("expires_at").HasColumnType("timestamptz").IsRequired();
        builder.Property(x => x.UsedAt).HasColumnName("used_at").HasColumnType("timestamptz");
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz").IsRequired();
        builder.Property(x => x.RuntimeCredentialHash).HasColumnName("runtime_credential_hash").HasColumnType("bytea");
        builder.Property(x => x.RuntimeCredentialExpiresAt).HasColumnName("runtime_credential_expires_at").HasColumnType("timestamptz");
        builder.Property(x => x.PreviousRuntimeCredentialHash).HasColumnName("previous_runtime_credential_hash").HasColumnType("bytea");
        builder.Property(x => x.PreviousRuntimeCredentialExpiresAt).HasColumnName("previous_runtime_credential_expires_at").HasColumnType("timestamptz");
        builder.HasIndex(x => x.TokenHash).IsUnique();
        builder.HasIndex(x => x.RuntimeCredentialHash).IsUnique().HasFilter("runtime_credential_hash IS NOT NULL");
        builder.HasIndex(x => x.PreviousRuntimeCredentialHash, "IX_BRANCH_ENROLLMENT_previous_runtime_credential_hash")
            .IsUnique()
            .HasFilter("previous_runtime_credential_hash IS NOT NULL");
        builder.HasIndex(x => new { x.OrganizationId, x.BranchId, x.ExpiresAt });
        builder.HasOne(x => x.Branch).WithMany(x => x.Enrollments).HasForeignKey(x => new { x.OrganizationId, x.BranchId }).HasPrincipalKey(x => new { x.OrganizationId, x.BranchId }).OnDelete(DeleteBehavior.Restrict);
    }
}

namespace PharmacyERP.Infrastructure.Persistence.Configurations.Integration;

/// <summary>
/// EF Core entity configuration for <see cref="SyncBranchCursor"/> mapped to <c>integration."SYNC_BRANCH_CURSOR"</c>.
/// </summary>
public sealed class SyncBranchCursorConfiguration : IEntityTypeConfiguration<SyncBranchCursor>
{
    public void Configure(EntityTypeBuilder<SyncBranchCursor> builder)
    {
        builder.ToTable("SYNC_BRANCH_CURSOR", "integration", table =>
        {
            table.HasCheckConstraint(
                "CK_SYNC_BRANCH_CURSOR_nonnegative",
                "last_issued_sequence >= 0 AND last_applied_sequence >= 0");
        });

        builder.HasKey(cursor => new { cursor.OrganizationId, cursor.BranchId });

        builder.Property(cursor => cursor.OrganizationId).HasColumnName("organization_id").ValueGeneratedNever().IsRequired();
        builder.Property(cursor => cursor.BranchId).HasColumnName("branch_id").ValueGeneratedNever().IsRequired();
        builder.Property(cursor => cursor.LastIssuedSequence).HasColumnName("last_issued_sequence").HasColumnType("bigint").HasDefaultValue(0L).IsRequired();
        builder.Property(cursor => cursor.LastAppliedSequence).HasColumnName("last_applied_sequence").HasColumnType("bigint").HasDefaultValue(0L).IsRequired();
        builder.Property(cursor => cursor.LastAppliedCloudCursor)
            .HasColumnName("last_applied_cloud_cursor")
            .HasColumnType("varchar(500)")
            .HasMaxLength(500)
            .HasDefaultValue(string.Empty)
            .IsRequired();

        builder.HasOne<Branch>()
            .WithOne()
            .HasForeignKey<SyncBranchCursor>(cursor => new { cursor.OrganizationId, cursor.BranchId })
            .HasPrincipalKey<Branch>(branch => new { branch.OrganizationId, branch.BranchId })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

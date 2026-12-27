namespace PharmacyERP.Infrastructure.Persistence.Configurations.Integration;

/// <summary>
/// EF Core entity configuration for <see cref="SyncInbox"/> mapped to <c>integration."SYNC_INBOX"</c>.
/// </summary>
public sealed class SyncInboxConfiguration : IEntityTypeConfiguration<SyncInbox>
{
    public void Configure(EntityTypeBuilder<SyncInbox> builder)
    {
        builder.ToTable("SYNC_INBOX", "integration", table =>
        {
            table.HasCheckConstraint(
                "CK_SYNC_INBOX_processing_status",
                "processing_status IN ('RECEIVED', 'APPLIED', 'CONFLICT', 'FAILED', 'DISCARDED', 'PARKED')");
            table.HasCheckConstraint(
                "CK_SYNC_INBOX_result_code",
                "result_code IS NULL OR result_code IN ('APPLIED', 'CONFLICT', 'FAILED')");
            table.HasCheckConstraint(
                "CK_SYNC_INBOX_sequence_and_version",
                "branch_sequence > 0 AND payload_version > 0");
        });

        builder.HasKey(inbox => inbox.OperationId);
        builder.HasAlternateKey(inbox => new { inbox.OrganizationId, inbox.OperationId });

        builder.Property(inbox => inbox.OperationId).HasColumnName("operation_id").ValueGeneratedNever();
        builder.Property(inbox => inbox.OrganizationId).HasColumnName("organization_id").IsRequired();
        builder.Property(inbox => inbox.BranchId).HasColumnName("branch_id").IsRequired();
        builder.Property(inbox => inbox.ProcessingStatus)
            .HasColumnName("processing_status")
            .HasConversion<string>()
            .HasColumnType("varchar(30)")
            .HasMaxLength(30)
            .IsRequired();
        builder.Property(inbox => inbox.ReceivedAt).HasColumnName("received_at").HasColumnType("timestamptz").IsRequired();
        builder.Property(inbox => inbox.BranchSequence).HasColumnName("branch_sequence").HasColumnType("bigint").IsRequired();
        builder.Property(inbox => inbox.PayloadVersion).HasColumnName("payload_version").HasColumnType("integer").IsRequired();
        builder.Property(inbox => inbox.PayloadHash)
            .HasColumnName("payload_hash")
            .HasColumnType("char(64)")
            .HasMaxLength(64)
            .IsFixedLength()
            .IsRequired();
        builder.Property(inbox => inbox.Payload).HasColumnName("payload").HasColumnType("jsonb").IsRequired();
        builder.Property(inbox => inbox.ResultCode)
            .HasColumnName("result_code")
            .HasConversion<string>()
            .HasColumnType("varchar(30)")
            .HasMaxLength(30);
        builder.Property(inbox => inbox.ParkedAt)
            .HasColumnName("parked_at")
            .HasColumnType("timestamptz");
        builder.Property(inbox => inbox.AutoParked)
            .HasColumnName("auto_parked")
            .HasColumnType("boolean")
            .HasDefaultValue(false)
            .IsRequired();
        builder.Property(inbox => inbox.DependencyKeys)
            .HasColumnName("dependency_keys")
            .HasColumnType("text[]")
            .HasDefaultValueSql("ARRAY[]::text[]")
            .IsRequired();
        builder.Property(inbox => inbox.IsDependencyOpaque)
            .HasColumnName("is_dependency_opaque")
            .HasColumnType("boolean")
            .HasDefaultValue(false)
            .IsRequired();

        builder.HasIndex(inbox => new { inbox.OrganizationId, inbox.BranchId, inbox.BranchSequence }).IsUnique();
        builder.HasIndex(inbox => inbox.DependencyKeys, "IX_SYNC_INBOX_dependency_keys")
            .HasMethod("gin");
        builder.HasIndex(inbox => new { inbox.OrganizationId, inbox.BranchId, inbox.BranchSequence }, "IX_SYNC_INBOX_org_branch_parked")
            .HasFilter("processing_status IN ('CONFLICT', 'PARKED', 'FAILED')");

        builder.HasOne<Branch>()
            .WithMany()
            .HasForeignKey(inbox => new { inbox.OrganizationId, inbox.BranchId })
            .HasPrincipalKey(branch => new { branch.OrganizationId, branch.BranchId })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

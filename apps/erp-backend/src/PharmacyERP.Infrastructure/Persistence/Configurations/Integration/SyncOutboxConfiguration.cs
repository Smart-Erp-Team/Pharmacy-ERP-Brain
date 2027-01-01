namespace PharmacyERP.Infrastructure.Persistence.Configurations.Integration;

/// <summary>
/// EF Core entity configuration for <see cref="SyncOutbox"/> mapped to <c>integration."SYNC_OUTBOX"</c>.
/// </summary>
public sealed class SyncOutboxConfiguration : IEntityTypeConfiguration<SyncOutbox>
{
    public void Configure(EntityTypeBuilder<SyncOutbox> builder)
    {
        builder.ToTable("SYNC_OUTBOX", "integration", table =>
        {
            table.HasCheckConstraint(
                "CK_SYNC_OUTBOX_operation_type",
                "operation_type IN ('COMPLETE_SALES_ORDER', 'POST_SALES_RETURN', 'POST_INVENTORY_ADJUSTMENT', 'RECEIVE_PURCHASE_ORDER', 'CANCEL_REMAINING_PURCHASE_ORDER', 'POST_VENDOR_RETURN', 'SETTLE_SALES_RETURN_REFUND')");
            table.HasCheckConstraint(
                "CK_SYNC_OUTBOX_sequence_and_retry",
                "branch_sequence > 0 AND payload_version > 0 AND retry_count >= 0");
            table.HasCheckConstraint(
                "CK_SYNC_OUTBOX_parked_not_synced",
                "NOT (synced_at IS NOT NULL AND parked_at IS NOT NULL)");
        });

        builder.HasKey(outbox => outbox.OperationId);

        builder.Property(outbox => outbox.OperationId).HasColumnName("operation_id").ValueGeneratedNever();
        builder.Property(outbox => outbox.OrganizationId).HasColumnName("organization_id").IsRequired();
        builder.Property(outbox => outbox.BranchId).HasColumnName("branch_id").IsRequired();
        builder.Property(outbox => outbox.OperationType)
            .HasColumnName("operation_type")
            .HasConversion<string>()
            .HasColumnType("varchar(50)")
            .HasMaxLength(50)
            .IsRequired();
        builder.Property(outbox => outbox.AggregateId).HasColumnName("aggregate_id").IsRequired();
        builder.Property(outbox => outbox.BranchSequence).HasColumnName("branch_sequence").HasColumnType("bigint").IsRequired();
        builder.Property(outbox => outbox.PayloadVersion).HasColumnName("payload_version").HasColumnType("integer").IsRequired();
        builder.Property(outbox => outbox.PayloadHash)
            .HasColumnName("payload_hash")
            .HasColumnType("char(64)")
            .HasMaxLength(64)
            .IsFixedLength()
            .IsRequired();
        builder.Property(outbox => outbox.Payload).HasColumnName("payload").HasColumnType("jsonb").IsRequired();
        builder.Property(outbox => outbox.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz").IsRequired();
        builder.Property(outbox => outbox.SyncedAt).HasColumnName("synced_at").HasColumnType("timestamptz");
        builder.Property(outbox => outbox.ParkedAt).HasColumnName("parked_at").HasColumnType("timestamptz");
        builder.Property(outbox => outbox.RetryCount).HasColumnName("retry_count").HasColumnType("integer").HasDefaultValue(0).IsRequired();
        builder.Property(outbox => outbox.LastError).HasColumnName("last_error").HasColumnType("varchar(500)").HasMaxLength(500);

        builder.HasIndex(outbox => new { outbox.OrganizationId, outbox.BranchId, outbox.BranchSequence }).IsUnique();
        // Named partial index keeps pending outbox polling scans compact as synced/parked history grows.
        builder.HasIndex(outbox => new { outbox.OrganizationId, outbox.BranchId, outbox.BranchSequence }, "IX_SYNC_OUTBOX_pending_org_branch_seq")
            .HasFilter("synced_at IS NULL AND parked_at IS NULL");

        builder.HasOne<Branch>()
            .WithMany()
            .HasForeignKey(outbox => new { outbox.OrganizationId, outbox.BranchId })
            .HasPrincipalKey(branch => new { branch.OrganizationId, branch.BranchId })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

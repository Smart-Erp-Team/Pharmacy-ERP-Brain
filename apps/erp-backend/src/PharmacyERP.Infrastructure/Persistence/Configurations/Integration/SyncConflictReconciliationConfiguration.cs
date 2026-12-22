namespace PharmacyERP.Infrastructure.Persistence.Configurations.Integration;

/// <summary>
/// EF Core entity configuration for <see cref="SyncConflictReconciliation"/> mapped to
/// <c>integration."SYNC_CONFLICT_RECONCILIATION"</c>.
/// </summary>
public sealed class SyncConflictReconciliationConfiguration : IEntityTypeConfiguration<SyncConflictReconciliation>
{
    public void Configure(EntityTypeBuilder<SyncConflictReconciliation> builder)
    {
        builder.ToTable("SYNC_CONFLICT_RECONCILIATION", "integration", table =>
        {
            table.HasCheckConstraint(
                "CK_SYNC_CONFLICT_RECONCILIATION_status",
                "reconciliation_status IN ('PENDING_REVIEW', 'RESOLVED_ADJUSTED', 'RESOLVED_NO_ACTION')");
            table.HasCheckConstraint(
                "CK_SYNC_CONFLICT_RECONCILIATION_branch_sequence",
                "branch_sequence > 0");
            table.HasCheckConstraint(
                "CK_SYNC_CONFLICT_RECONCILIATION_resolution_consistency",
                "(reconciliation_status = 'PENDING_REVIEW' AND resolved_at IS NULL AND resolved_by_user_id IS NULL) OR (reconciliation_status IN ('RESOLVED_ADJUSTED', 'RESOLVED_NO_ACTION') AND resolved_at IS NOT NULL AND resolved_by_user_id IS NOT NULL)");
        });

        builder.HasKey(item => item.ReconciliationId);

        builder.Property(item => item.ReconciliationId).HasColumnName("reconciliation_id").ValueGeneratedNever();
        builder.Property(item => item.OrganizationId).HasColumnName("organization_id").IsRequired();
        builder.Property(item => item.BranchId).HasColumnName("branch_id").IsRequired();
        builder.Property(item => item.OperationId).HasColumnName("operation_id").IsRequired();
        builder.Property(item => item.BranchSequence).HasColumnName("branch_sequence").HasColumnType("bigint").IsRequired();
        builder.Property(item => item.OperationType)
            .HasColumnName("operation_type")
            .HasColumnType("varchar(50)")
            .HasMaxLength(SyncConflictReconciliation.MaxOperationTypeLength);
        builder.Property(item => item.DiscardedByUserId).HasColumnName("discarded_by_user_id").IsRequired();
        builder.Property(item => item.DiscardedAt).HasColumnName("discarded_at").HasColumnType("timestamptz").IsRequired();
        builder.Property(item => item.DiscardReasonCode)
            .HasColumnName("discard_reason_code")
            .HasColumnType("varchar(100)")
            .HasMaxLength(SyncConflictReconciliation.MaxReasonCodeLength)
            .IsRequired();
        builder.Property(item => item.DiscardReasonNote)
            .HasColumnName("discard_reason_note")
            .HasColumnType("varchar(500)")
            .HasMaxLength(SyncConflictReconciliation.MaxReasonLength)
            .IsRequired();
        builder.Property(item => item.ReconciliationStatus)
            .HasColumnName("reconciliation_status")
            .HasConversion<string>()
            .HasColumnType("varchar(30)")
            .HasMaxLength(30)
            .IsRequired();
        builder.Property(item => item.ResolutionNote)
            .HasColumnName("resolution_note")
            .HasColumnType("varchar(500)")
            .HasMaxLength(SyncConflictReconciliation.MaxResolutionNoteLength);
        builder.Property(item => item.ResolvedByUserId).HasColumnName("resolved_by_user_id");
        builder.Property(item => item.ResolvedAt).HasColumnName("resolved_at").HasColumnType("timestamptz");
        builder.Property(item => item.ExtractedSummaryJson)
            .HasColumnName("extracted_summary_json")
            .HasColumnType("jsonb")
            .IsRequired();

        builder.HasIndex(item => new { item.OrganizationId, item.OperationId }).IsUnique();
        builder.HasIndex(item => new { item.OrganizationId, item.ReconciliationStatus, item.DiscardedAt });
        builder.HasIndex(item => new { item.OrganizationId, item.BranchId, item.ReconciliationStatus });

        builder.HasOne<Branch>()
            .WithMany()
            .HasForeignKey(item => new { item.OrganizationId, item.BranchId })
            .HasPrincipalKey(branch => new { branch.OrganizationId, branch.BranchId })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<SyncInbox>()
            .WithMany()
            .HasForeignKey(item => new { item.OrganizationId, item.OperationId })
            .HasPrincipalKey(inbox => new { inbox.OrganizationId, inbox.OperationId })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<UserAccount>()
            .WithMany()
            .HasForeignKey(item => new { item.OrganizationId, item.DiscardedByUserId })
            .HasPrincipalKey(user => new { user.OrganizationId, user.UserId })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<UserAccount>()
            .WithMany()
            .HasForeignKey(item => new { item.OrganizationId, item.ResolvedByUserId })
            .HasPrincipalKey(user => new { user.OrganizationId, user.UserId })
            .IsRequired(false)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

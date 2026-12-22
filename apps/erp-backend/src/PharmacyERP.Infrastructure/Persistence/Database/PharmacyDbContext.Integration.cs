namespace PharmacyERP.Infrastructure.Persistence.Database
{
    public partial class PharmacyDbContext
    {
        public DbSet<OutboxEventCursor> OutboxEventCursors => Set<OutboxEventCursor>();
        public DbSet<OutboxEvent> OutboxEvents => Set<OutboxEvent>();
        public DbSet<IdempotencyRecord> IdempotencyRecords => Set<IdempotencyRecord>();
        public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
        public DbSet<SyncOutbox> SyncOutboxes => Set<SyncOutbox>();
        public DbSet<SyncInbox> SyncInboxes => Set<SyncInbox>();
        public DbSet<SyncConflictReconciliation> SyncConflictReconciliations => Set<SyncConflictReconciliation>();
        public DbSet<SyncBranchCursor> SyncBranchCursors => Set<SyncBranchCursor>();
    }
}

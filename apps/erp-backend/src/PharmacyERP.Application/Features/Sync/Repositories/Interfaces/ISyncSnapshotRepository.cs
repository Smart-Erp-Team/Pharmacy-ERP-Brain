namespace PharmacyERP.Application.Features.Sync.Repositories.Interfaces;

/// <summary>
/// Read model capturing all master-data entities and sync cursor watermarks needed to build an
/// enrolled branch's bootstrap snapshot. Explicitly excludes stock balances, batches, and inventory ledgers.
/// </summary>
public sealed record SyncBranchBootstrapData(
    Organization Organization,
    Branch Branch,
    IReadOnlyList<Employee> Employees,
    IReadOnlyList<UserAccount> Users,
    IReadOnlyList<UserBranchAccess> UserBranchAccesses,
    IReadOnlyList<ProductCategory> Categories,
    IReadOnlyList<Product> Products,
    IReadOnlyList<ProductUom> ProductUoms,
    IReadOnlyList<ProductReorderRule> ReorderRules,
    IReadOnlyList<InventoryLocation> Locations,
    SyncBranchCursor? BranchCursor,
    long CloudHighWaterEventSequence,
    IReadOnlyList<Supplier>? Suppliers = null,
    IReadOnlyList<PurchaseOrder>? PurchaseOrders = null);

/// <summary>
/// Tenant-scoped Cloud <c>integration."OUTBOX_EVENT"</c> sequence watermark and earliest retained
/// sequence used to detect expired pull cursors (<c>409 SYNC_CURSOR_EXPIRED</c>).
/// </summary>
public sealed record SyncOutboxWatermark(
    long HighWaterSequence,
    long? EarliestRetainedSequence);

/// <summary>
/// Read-only persistence boundary for Stage 2 Cloud-to-Branch credential discovery, master-data
/// bootstrap snapshots, and incremental outbox change feeds.
/// </summary>
public interface ISyncSnapshotRepository
{
    /// <summary>
    /// Resolves an active, redeemed <see cref="BranchEnrollment"/> (with its <see cref="Branch"/> loaded)
    /// matching the 32-byte SHA-256 <paramref name="runtimeCredentialHash"/> whose credential has not expired
    /// and whose branch is active. Executes with <c>IgnoreQueryFilters</c> for pre-tenant credential discovery
    /// (caller must enable system bypass inside a short discovery transaction).
    /// </summary>
    Task<BranchEnrollment?> FindActiveEnrollmentByCredentialHashAsync(
        byte[] runtimeCredentialHash,
        DateTimeOffset now,
        CancellationToken ct = default);

    /// <summary>
    /// Loads the complete master-data bootstrap snapshot and Cloud high-water sequence for the specified
    /// organization and branch, or returns <c>null</c> if the organization or branch does not exist.
    /// Never queries stock balances, inventory batches, or inventory ledger tables.
    /// </summary>
    Task<SyncBranchBootstrapData?> GetBranchBootstrapDataAsync(
        Guid organizationId,
        Guid branchId,
        CancellationToken ct = default);

    /// <summary>
    /// Returns the tenant's highest allocated/committed outbox event sequence and the earliest retained
    /// event sequence currently present in <c>integration."OUTBOX_EVENT"</c>.
    /// </summary>
    Task<SyncOutboxWatermark> GetOutboxWatermarkAsync(
        Guid organizationId,
        CancellationToken ct = default);

    /// <summary>
    /// Returns up to <paramref name="takeCount"/> committed <see cref="OutboxEvent"/> rows strictly after
    /// <paramref name="afterSequence"/> and up to <paramref name="maxCommittedSequence"/>, ordered by
    /// <see cref="OutboxEvent.EventSequence"/> ascending.
    /// </summary>
    Task<IReadOnlyList<OutboxEvent>> GetOutboxEventsAfterSequenceAsync(
        Guid organizationId,
        long afterSequence,
        long maxCommittedSequence,
        int takeCount,
        CancellationToken ct = default);
}

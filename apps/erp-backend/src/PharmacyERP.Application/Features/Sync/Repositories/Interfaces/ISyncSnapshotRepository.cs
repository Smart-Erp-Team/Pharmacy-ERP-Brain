namespace PharmacyERP.Application.Features.Sync.Repositories.Interfaces;

/// <summary>
/// Read model capturing all master-data entities, current branch inventory batches and stock balances,
/// full branch operational history (sales orders, invoices, payments, returns, refunds, inventory ledger),
/// and sync cursor watermarks needed to build an enrolled branch's bootstrap snapshot.
/// </summary>
public sealed record SyncBranchBootstrapData
{
    public SyncBranchBootstrapData(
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
        IReadOnlyList<InventoryBatch>? InventoryBatches = null,
        IReadOnlyList<StockBalance>? StockBalances = null,
        IReadOnlyList<SalesOrder>? SalesOrders = null,
        IReadOnlyList<SalesInvoice>? SalesInvoices = null,
        IReadOnlyList<SalesPayment>? SalesPayments = null,
        IReadOnlyList<SalesReturn>? SalesReturns = null,
        IReadOnlyList<SalesRefund>? SalesRefunds = null,
        IReadOnlyList<InventoryTxn>? InventoryTxns = null,
        IReadOnlyList<Supplier>? Suppliers = null,
        IReadOnlyList<PurchaseOrder>? PurchaseOrders = null,
        IReadOnlyList<SupplierPayment>? SupplierPayments = null,
        IReadOnlyList<VendorReturn>? VendorReturns = null)
    {
        this.Organization = Organization;
        this.Branch = Branch;
        this.Employees = Employees;
        this.Users = Users;
        this.UserBranchAccesses = UserBranchAccesses;
        this.Categories = Categories;
        this.Products = Products;
        this.ProductUoms = ProductUoms;
        this.ReorderRules = ReorderRules;
        this.Locations = Locations;
        this.BranchCursor = BranchCursor;
        this.CloudHighWaterEventSequence = CloudHighWaterEventSequence;
        this.InventoryBatches = InventoryBatches ?? Array.Empty<InventoryBatch>();
        this.StockBalances = StockBalances ?? Array.Empty<StockBalance>();
        this.SalesOrders = SalesOrders ?? Array.Empty<SalesOrder>();
        this.SalesInvoices = SalesInvoices ?? Array.Empty<SalesInvoice>();
        this.SalesPayments = SalesPayments ?? Array.Empty<SalesPayment>();
        this.SalesReturns = SalesReturns ?? Array.Empty<SalesReturn>();
        this.SalesRefunds = SalesRefunds ?? Array.Empty<SalesRefund>();
        this.InventoryTxns = InventoryTxns ?? Array.Empty<InventoryTxn>();
        this.Suppliers = Suppliers ?? Array.Empty<Supplier>();
        this.PurchaseOrders = PurchaseOrders ?? Array.Empty<PurchaseOrder>();
        this.SupplierPayments = SupplierPayments ?? Array.Empty<SupplierPayment>();
        this.VendorReturns = VendorReturns ?? Array.Empty<VendorReturn>();
    }

    public Organization Organization { get; init; }
    public Branch Branch { get; init; }
    public IReadOnlyList<Employee> Employees { get; init; }
    public IReadOnlyList<UserAccount> Users { get; init; }
    public IReadOnlyList<UserBranchAccess> UserBranchAccesses { get; init; }
    public IReadOnlyList<ProductCategory> Categories { get; init; }
    public IReadOnlyList<Product> Products { get; init; }
    public IReadOnlyList<ProductUom> ProductUoms { get; init; }
    public IReadOnlyList<ProductReorderRule> ReorderRules { get; init; }
    public IReadOnlyList<InventoryLocation> Locations { get; init; }
    public SyncBranchCursor? BranchCursor { get; init; }
    public long CloudHighWaterEventSequence { get; init; }
    public IReadOnlyList<InventoryBatch> InventoryBatches { get; init; }
    public IReadOnlyList<StockBalance> StockBalances { get; init; }
    public IReadOnlyList<SalesOrder> SalesOrders { get; init; }
    public IReadOnlyList<SalesInvoice> SalesInvoices { get; init; }
    public IReadOnlyList<SalesPayment> SalesPayments { get; init; }
    public IReadOnlyList<SalesReturn> SalesReturns { get; init; }
    public IReadOnlyList<SalesRefund> SalesRefunds { get; init; }
    public IReadOnlyList<InventoryTxn> InventoryTxns { get; init; }
    public IReadOnlyList<Supplier> Suppliers { get; init; }
    public IReadOnlyList<PurchaseOrder> PurchaseOrders { get; init; }
    public IReadOnlyList<SupplierPayment> SupplierPayments { get; init; }
    public IReadOnlyList<VendorReturn> VendorReturns { get; init; }
}
/// <summary>
/// Tenant-scoped Cloud <c>integration."OUTBOX_EVENT"</c> sequence watermark and earliest retained
/// sequence used to detect expired pull cursors (<c>409 SYNC_CURSOR_EXPIRED</c>).
/// </summary>
public sealed record SyncOutboxWatermark(
    long HighWaterSequence,
    long? EarliestRetainedSequence);

/// <summary>
/// Read-only persistence boundary for Stage 2 Cloud-to-Branch credential discovery,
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
    /// Resolves an active, redeemed <see cref="BranchEnrollment"/> matching either the current
    /// <see cref="BranchEnrollment.RuntimeCredentialHash"/> or, when <paramref name="allowPreviousGraceCredential"/>
    /// is <see langword="true"/>, the bounded <see cref="BranchEnrollment.PreviousRuntimeCredentialHash"/>.
    /// </summary>
    Task<BranchEnrollment?> FindActiveEnrollmentByCredentialHashAsync(
        byte[] runtimeCredentialHash,
        DateTimeOffset now,
        bool allowPreviousGraceCredential,
        CancellationToken ct = default)
        => FindActiveEnrollmentByCredentialHashAsync(runtimeCredentialHash, now, ct);

    /// <summary>
    /// Loads the complete branch bootstrap snapshot (master data, branch inventory batches and stock balances,
    /// complete branch sales/returns/ledger history, and Cloud high-water sequence) for the specified
    /// organization and branch, or returns <c>null</c> if the organization or branch does not exist.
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

using PharmacyERP.Domain.Entities.Sales;
using PharmacyERP.Domain.ValueObjects;

namespace PharmacyERP.Infrastructure.Persistence.Repositories.Integration;

/// <summary>
/// Read-only EF Core repository serving Stage 2 branch runtime credential discovery,
/// full branch bootstrap snapshots (master data + branch inventory batches, stock balances,
/// sales orders/invoices/payments/returns/refunds, and inventory ledger history),
/// and incremental Cloud outbox pull feeds. Never calls <c>SaveChangesAsync</c>.
/// </summary>
public sealed class SyncSnapshotRepository : ISyncSnapshotRepository
{
    private const int ExpectedCredentialHashLength = 32;

    private readonly PharmacyDbContext _dbContext;

    public SyncSnapshotRepository(PharmacyDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    /// <inheritdoc />
    public Task<BranchEnrollment?> FindActiveEnrollmentByCredentialHashAsync(
        byte[] runtimeCredentialHash,
        DateTimeOffset now,
        CancellationToken ct = default)
        => FindActiveEnrollmentByCredentialHashAsync(
            runtimeCredentialHash,
            now,
            allowPreviousGraceCredential: true,
            ct);

    /// <inheritdoc />
    public async Task<BranchEnrollment?> FindActiveEnrollmentByCredentialHashAsync(
        byte[] runtimeCredentialHash,
        DateTimeOffset now,
        bool allowPreviousGraceCredential,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(runtimeCredentialHash);

        if (runtimeCredentialHash.Length != ExpectedCredentialHashLength)
            throw new ArgumentException("Runtime credential hash must be a 32-byte SHA-256 digest.", nameof(runtimeCredentialHash));

        // Pre-tenant credential discovery executes under caller-managed system bypass, so IgnoreQueryFilters
        // disables EF's tenant filter across BranchEnrollment, Branch, and Organization.
        if (_dbContext.Database.IsRelational())
        {
            // Explicit non-null hash checks align with the partial unique indexes on both current and previous
            // credential hashes so PostgreSQL performs direct index lookups.
            return await _dbContext.BranchEnrollments
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Include(enrollment => enrollment.Branch)
                .ThenInclude(branch => branch.Organization)
                .FirstOrDefaultAsync(
                    enrollment => enrollment.UsedAt != null
                        && enrollment.Branch.IsActive
                        && enrollment.Branch.Organization.IsActive
                        && ((enrollment.RuntimeCredentialHash != null
                             && enrollment.RuntimeCredentialHash == runtimeCredentialHash
                             && enrollment.RuntimeCredentialExpiresAt > now)
                            || (allowPreviousGraceCredential
                                && enrollment.PreviousRuntimeCredentialHash != null
                                && enrollment.PreviousRuntimeCredentialHash == runtimeCredentialHash
                                && enrollment.PreviousRuntimeCredentialExpiresAt > now)),
                    ct);
        }

        // BranchEnrollment hash getters return defensive byte[] copies on every call, so non-relational
        // InMemory LINQ-to-Objects cannot rely on reference '==' and compares via SequenceEqual.
        // Load Branch and Organization separately to avoid EF Core InMemory's ComplexProperty Include+ThenInclude shaper issue.
        var activeCandidates = await _dbContext.BranchEnrollments
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(enrollment => enrollment.UsedAt != null
                && ((enrollment.RuntimeCredentialHash != null && enrollment.RuntimeCredentialExpiresAt > now)
                    || (allowPreviousGraceCredential
                        && enrollment.PreviousRuntimeCredentialHash != null
                        && enrollment.PreviousRuntimeCredentialExpiresAt > now)))
            .ToListAsync(ct);

        var matched = activeCandidates.FirstOrDefault(enrollment =>
            (enrollment.RuntimeCredentialHash is not null
                && enrollment.RuntimeCredentialExpiresAt > now
                && enrollment.RuntimeCredentialHash.SequenceEqual(runtimeCredentialHash))
            || (allowPreviousGraceCredential
                && enrollment.PreviousRuntimeCredentialHash is not null
                && enrollment.PreviousRuntimeCredentialExpiresAt > now
                && enrollment.PreviousRuntimeCredentialHash.SequenceEqual(runtimeCredentialHash)));

        if (matched is null)
        {
            return null;
        }

        var branch = await _dbContext.Branches
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(b => b.OrganizationId == matched.OrganizationId && b.BranchId == matched.BranchId, ct);
        if (branch is null || !branch.IsActive)
        {
            return null;
        }

        var organization = await _dbContext.Organizations
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(o => o.OrganizationId == matched.OrganizationId, ct);
        if (organization is null || !organization.IsActive)
        {
            return null;
        }

        typeof(Branch).GetProperty(nameof(Branch.Organization))?.SetValue(branch, organization);
        typeof(BranchEnrollment).GetProperty(nameof(BranchEnrollment.Branch))?.SetValue(matched, branch);
        return matched;
    }

    /// <inheritdoc />
    public async Task<SyncBranchBootstrapData?> GetBranchBootstrapDataAsync(
        Guid organizationId,
        Guid branchId,
        CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty)
            throw new ArgumentException("OrganizationId is required.", nameof(organizationId));

        if (branchId == Guid.Empty)
            throw new ArgumentException("BranchId is required.", nameof(branchId));

        // Execute all read-only queries sequentially on the scoped PharmacyDbContext (never Task.WhenAll)
        // and include explicit OrganizationId predicates alongside PostgreSQL FORCE ROW LEVEL SECURITY.
        var organization = await _dbContext.Organizations
            .AsNoTracking()
            .FirstOrDefaultAsync(org => org.OrganizationId == organizationId, ct);

        if (organization is null)
        {
            return null;
        }

        var branch = await _dbContext.Branches
            .AsNoTracking()
            .FirstOrDefaultAsync(
                candidate => candidate.OrganizationId == organizationId && candidate.BranchId == branchId,
                ct);

        if (branch is null)
        {
            return null;
        }

        // Capture high-water outbox sequence FIRST inside our REPEATABLE READ snapshot as defense-in-depth (GA-007).
        var watermark = await GetOutboxWatermarkAsync(organizationId, ct);

        var userBranchAccesses = await _dbContext.UserBranchAccesses
            .AsNoTracking()
            .Where(access => access.OrganizationId == organizationId && access.BranchId == branchId)
            .OrderBy(access => access.UserId)
            .ToListAsync(ct);

        var authorizedUserIds = userBranchAccesses
            .Select(access => access.UserId)
            .Distinct()
            .ToArray();

        // Include organization-wide (BranchScope.ALL) accounts plus users explicitly assigned to this branch.
        var users = await _dbContext.UserAccounts
            .AsNoTracking()
            .Where(user => user.OrganizationId == organizationId
                && (user.BranchScope == BranchScope.ALL || authorizedUserIds.Contains(user.UserId)))
            .OrderBy(user => user.Username)
            .ThenBy(user => user.UserId)
            .ToListAsync(ct);

        // Load complete branch operational history first so any historical/transferred employees and
        // sold-out batches referenced by past documents are included for BranchLocal FK integrity.
        var salesOrders = await _dbContext.SalesOrders
            .AsNoTracking()
            .Include(order => order.Lines)
            .Where(order => order.OrganizationId == organizationId && order.BranchId == branchId)
            .OrderBy(order => order.CreatedAt)
            .ThenBy(order => order.SalesOrderId)
            .ToListAsync(ct);

        var suppliers = await _dbContext.Suppliers.AsNoTracking()
            .Where(supplier => supplier.OrganizationId == organizationId)
            .OrderBy(supplier => supplier.SupplierCode).ThenBy(supplier => supplier.SupplierId).ToListAsync(ct);
        var purchaseOrders = await _dbContext.PurchaseOrders.AsNoTracking().AsSplitQuery()
            .Include(order => order.Lines)
            .Where(order => order.OrganizationId == organizationId && order.BranchId == branchId)
            .OrderBy(order => order.CreatedAt).ThenBy(order => order.PurchaseOrderId).ToListAsync(ct);
        var purchaseOrderIds = purchaseOrders.Select(order => order.PurchaseOrderId).ToArray();
        var supplierPayments = purchaseOrderIds.Length == 0 ? new List<SupplierPayment>() : await _dbContext.SupplierPayments.AsNoTracking()
            .Where(payment => payment.OrganizationId == organizationId && purchaseOrderIds.Contains(payment.PurchaseOrderId))
            .OrderBy(payment => payment.PaidAt).ThenBy(payment => payment.SupplierPaymentId).ToListAsync(ct);
        var vendorReturns = await _dbContext.VendorReturns.AsNoTracking().AsSplitQuery()
            .Include(vendorReturn => vendorReturn.Lines)
            .Where(vendorReturn => vendorReturn.OrganizationId == organizationId && vendorReturn.BranchId == branchId)
            .OrderBy(vendorReturn => vendorReturn.CreatedAt).ThenBy(vendorReturn => vendorReturn.VendorReturnId).ToListAsync(ct);

        var salesInvoices = await _dbContext.SalesInvoices
            .AsNoTracking()
            .Include(invoice => invoice.Lines)
            .Where(invoice => invoice.OrganizationId == organizationId && invoice.BranchId == branchId)
            .OrderBy(invoice => invoice.IssuedAt)
            .ThenBy(invoice => invoice.InvoiceId)
            .ToListAsync(ct);

        var salesPayments = await _dbContext.SalesPayments
            .AsNoTracking()
            .Where(payment => payment.OrganizationId == organizationId && payment.BranchId == branchId)
            .OrderBy(payment => payment.PaidAt)
            .ThenBy(payment => payment.PaymentId)
            .ToListAsync(ct);

        var salesReturns = await _dbContext.SalesReturns
            .AsNoTracking()
            .Include(salesReturn => salesReturn.Lines)
            .Where(salesReturn => salesReturn.OrganizationId == organizationId && salesReturn.BranchId == branchId)
            .OrderBy(salesReturn => salesReturn.ReceivedAt)
            .ThenBy(salesReturn => salesReturn.ReturnId)
            .ToListAsync(ct);

        var salesRefunds = await _dbContext.SalesRefunds
            .AsNoTracking()
            .Where(refund => refund.OrganizationId == organizationId && refund.BranchId == branchId)
            .OrderBy(refund => refund.RefundedAt)
            .ThenBy(refund => refund.RefundId)
            .ToListAsync(ct);

        var rawInventoryTxns = await _dbContext.InventoryTxns
            .AsNoTracking()
            .Include(txn => txn.Lines)
            .Where(txn => txn.OrganizationId == organizationId && txn.BranchId == branchId)
            .OrderBy(txn => txn.CreatedAt)
            .ThenBy(txn => txn.InventoryTxnId)
            .ToListAsync(ct);

        var inventoryTxns = SortInventoryTxnsTopologically(rawInventoryTxns);

        var requiredEmployeeIds = new HashSet<Guid>();
        foreach (var user in users) requiredEmployeeIds.Add(user.EmployeeId);
        foreach (var order in salesOrders) requiredEmployeeIds.Add(order.CreatedByEmployeeId);
        foreach (var order in purchaseOrders) requiredEmployeeIds.Add(order.CreatedByEmployeeId);
        foreach (var payment in supplierPayments) requiredEmployeeIds.Add(payment.RecordedByEmployeeId);
        foreach (var vendorReturn in vendorReturns) requiredEmployeeIds.Add(vendorReturn.CreatedByEmployeeId);
        foreach (var payment in salesPayments) requiredEmployeeIds.Add(payment.ReceivedByEmployeeId);
        foreach (var salesReturn in salesReturns)
        {
            requiredEmployeeIds.Add(salesReturn.ReceivedByEmployeeId);
            if (salesReturn.ApprovedByEmployeeId.HasValue)
            {
                requiredEmployeeIds.Add(salesReturn.ApprovedByEmployeeId.Value);
            }
        }
        foreach (var refund in salesRefunds) requiredEmployeeIds.Add(refund.ProcessedByEmployeeId);
        foreach (var txn in inventoryTxns) requiredEmployeeIds.Add(txn.CreatedByEmployeeId);

        var requiredEmployeeIdArray = requiredEmployeeIds.ToArray();

        // Include home-branch employees plus any cross-branch/historical employee linked to an authorized
        // user account or branch sales/inventory document so all BranchLocal EMPLOYEE FKs stay intact.
        var employees = await _dbContext.Employees
            .AsNoTracking()
            .Where(employee => employee.OrganizationId == organizationId
                && (employee.BranchId == branchId || requiredEmployeeIdArray.Contains(employee.EmployeeId)))
            .OrderBy(employee => employee.EmployeeNo)
            .ThenBy(employee => employee.EmployeeId)
            .ToListAsync(ct);

        // Load all organization categories and topologically sort by hierarchy level (BFS) so every parent
        // strictly precedes every descendant at arbitrary depth during sequential BranchLocal bootstrap upserts.
        var rawCategories = await _dbContext.ProductCategories
            .AsNoTracking()
            .Where(category => category.OrganizationId == organizationId)
            .OrderBy(category => category.Code)
            .ThenBy(category => category.CategoryId)
            .ToListAsync(ct);

        var categories = SortCategoriesTopologically(rawCategories);

        var products = await _dbContext.Products
            .AsNoTracking()
            .Where(product => product.OrganizationId == organizationId)
            .OrderBy(product => product.Sku)
            .ThenBy(product => product.ProductId)
            .ToListAsync(ct);

        var productUoms = await _dbContext.ProductUoms
            .AsNoTracking()
            .Where(uom => uom.OrganizationId == organizationId)
            .OrderBy(uom => uom.ProductId)
            .ThenBy(uom => uom.UomCode)
            .ThenBy(uom => uom.ProductUomId)
            .ToListAsync(ct);

        var reorderRules = await _dbContext.ProductReorderRules
            .AsNoTracking()
            .Where(rule => rule.OrganizationId == organizationId && rule.BranchId == branchId)
            .OrderBy(rule => rule.ProductId)
            .ThenBy(rule => rule.ReorderRuleId)
            .ToListAsync(ct);

        var locations = await _dbContext.InventoryLocations
            .AsNoTracking()
            .Where(location => location.OrganizationId == organizationId && location.BranchId == branchId)
            .OrderBy(location => location.LocationCode)
            .ThenBy(location => location.LocationId)
            .ToListAsync(ct);

        var locationIds = locations
            .Select(location => location.LocationId)
            .Distinct()
            .ToArray();

        // Include all current STOCK_BALANCE rows belonging to this branch's inventory locations so a newly
        // activated BranchLocal device starts with accurate on-hand stock and weighted-average cost.
        var stockBalances = locationIds.Length == 0
            ? new List<StockBalance>()
            : await _dbContext.StockBalances
                .AsNoTracking()
                .Where(balance => balance.OrganizationId == organizationId
                    && locationIds.Contains(balance.LocationId))
                .OrderBy(balance => balance.LocationId)
                .ThenBy(balance => balance.BatchId)
                .ToListAsync(ct);

        var requiredBatchIds = new HashSet<Guid>();
        foreach (var balance in stockBalances) requiredBatchIds.Add(balance.BatchId);
        foreach (var salesReturn in salesReturns)
        {
            foreach (var line in salesReturn.Lines) requiredBatchIds.Add(line.BatchId);
        }
        foreach (var vendorReturn in vendorReturns)
            foreach (var line in vendorReturn.Lines) requiredBatchIds.Add(line.BatchId);
        foreach (var txn in inventoryTxns)
        {
            foreach (var line in txn.Lines) requiredBatchIds.Add(line.BatchId);
        }

        var requiredBatchIdArray = requiredBatchIds.ToArray();

        // Include every INVENTORY_BATCH referenced by this branch's stock balances, historical returns,
        // or ledger lines plus all organization NON-LOT system batches.
        var nonLotBatchNumber = DeterministicBatchIdGenerator.NonLotBatchNumber;
        var inventoryBatches = await _dbContext.InventoryBatches
            .AsNoTracking()
            .Where(batch => batch.OrganizationId == organizationId
                && (requiredBatchIdArray.Contains(batch.BatchId)
                    || batch.BatchNumber == nonLotBatchNumber))
            .OrderBy(batch => batch.ProductId)
            .ThenBy(batch => batch.BatchNumber)
            .ThenBy(batch => batch.ExpiresOn)
            .ThenBy(batch => batch.BatchId)
            .ToListAsync(ct);

        var branchCursor = await _dbContext.SyncBranchCursors
            .AsNoTracking()
            .FirstOrDefaultAsync(
                cursor => cursor.OrganizationId == organizationId && cursor.BranchId == branchId,
                ct);

        return new SyncBranchBootstrapData(
            Organization: organization,
            Branch: branch,
            Employees: employees,
            Users: users,
            UserBranchAccesses: userBranchAccesses,
            Categories: categories,
            Products: products,
            ProductUoms: productUoms,
            ReorderRules: reorderRules,
            Locations: locations,
            BranchCursor: branchCursor,
            CloudHighWaterEventSequence: watermark.HighWaterSequence,
            InventoryBatches: inventoryBatches,
            StockBalances: stockBalances,
            SalesOrders: salesOrders,
            SalesInvoices: salesInvoices,
            SalesPayments: salesPayments,
            SalesReturns: salesReturns,
            SalesRefunds: salesRefunds,
            Suppliers: suppliers,
            PurchaseOrders: purchaseOrders,
            SupplierPayments: supplierPayments,
            VendorReturns: vendorReturns,
            InventoryTxns: inventoryTxns);
    }

    /// <inheritdoc />
    public async Task<SyncOutboxWatermark> GetOutboxWatermarkAsync(
        Guid organizationId,
        CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty)
            throw new ArgumentException("OrganizationId is required.", nameof(organizationId));

        var cursorSequence = await _dbContext.OutboxEventCursors
            .AsNoTracking()
            .Where(cursor => cursor.OrganizationId == organizationId)
            .Select(cursor => (long?)cursor.LastEventSequence)
            .FirstOrDefaultAsync(ct) ?? 0L;

        var maxEventSequence = await _dbContext.OutboxEvents
            .AsNoTracking()
            .Where(outboxEvent => outboxEvent.OrganizationId == organizationId)
            .Select(outboxEvent => (long?)outboxEvent.EventSequence)
            .MaxAsync(ct) ?? 0L;

        var earliestRetainedSequence = await _dbContext.OutboxEvents
            .AsNoTracking()
            .Where(outboxEvent => outboxEvent.OrganizationId == organizationId)
            .Select(outboxEvent => (long?)outboxEvent.EventSequence)
            .MinAsync(ct);

        return new SyncOutboxWatermark(
            HighWaterSequence: Math.Max(cursorSequence, maxEventSequence),
            EarliestRetainedSequence: earliestRetainedSequence);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<OutboxEvent>> GetOutboxEventsAfterSequenceAsync(
        Guid organizationId,
        long afterSequence,
        long maxCommittedSequence,
        int takeCount,
        CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty)
            throw new ArgumentException("OrganizationId is required.", nameof(organizationId));

        if (afterSequence < 0)
            throw new ArgumentOutOfRangeException(nameof(afterSequence), afterSequence, "AfterSequence must be non-negative.");

        if (maxCommittedSequence < 0)
            throw new ArgumentOutOfRangeException(nameof(maxCommittedSequence), maxCommittedSequence, "MaxCommittedSequence must be non-negative.");

        if (takeCount <= 0)
            throw new ArgumentOutOfRangeException(nameof(takeCount), takeCount, "TakeCount must be greater than zero.");

        if (maxCommittedSequence <= afterSequence)
        {
            return Array.Empty<OutboxEvent>();
        }

        return await _dbContext.OutboxEvents
            .AsNoTracking()
            .Where(outboxEvent => outboxEvent.OrganizationId == organizationId
                && outboxEvent.EventSequence > afterSequence
                && outboxEvent.EventSequence <= maxCommittedSequence)
            .OrderBy(outboxEvent => outboxEvent.EventSequence)
            .Take(takeCount)
            .ToListAsync(ct);
    }

    /// <summary>
    /// Deterministically orders inventory transactions so every referenced original transaction
    /// strictly precedes any <see cref="InventoryTransactionType.REVERSAL"/> pointing to it.
    /// </summary>
    private static IReadOnlyList<InventoryTxn> SortInventoryTxnsTopologically(IReadOnlyList<InventoryTxn> txns)
    {
        if (txns.Count <= 1)
        {
            return txns;
        }

        var txnById = txns.ToDictionary(txn => txn.InventoryTxnId);
        var dependentsByOriginal = new Dictionary<Guid, List<InventoryTxn>>();
        var currentLevel = new List<InventoryTxn>();

        foreach (var txn in txns)
        {
            if (!txn.ReversesInventoryTxnId.HasValue || !txnById.ContainsKey(txn.ReversesInventoryTxnId.Value))
            {
                currentLevel.Add(txn);
            }
            else
            {
                var targetId = txn.ReversesInventoryTxnId.Value;
                if (!dependentsByOriginal.TryGetValue(targetId, out var dependents))
                {
                    dependents = new List<InventoryTxn>();
                    dependentsByOriginal[targetId] = dependents;
                }

                dependents.Add(txn);
            }
        }

        static int CompareTxns(InventoryTxn left, InventoryTxn right)
        {
            var createdComparison = left.CreatedAt.CompareTo(right.CreatedAt);
            return createdComparison != 0 ? createdComparison : left.InventoryTxnId.CompareTo(right.InventoryTxnId);
        }

        var ordered = new List<InventoryTxn>(txns.Count);
        var visited = new HashSet<Guid>(txns.Count);

        while (currentLevel.Count > 0)
        {
            currentLevel.Sort(CompareTxns);
            var nextLevel = new List<InventoryTxn>();

            foreach (var txn in currentLevel)
            {
                if (!visited.Add(txn.InventoryTxnId))
                {
                    continue;
                }

                ordered.Add(txn);

                if (dependentsByOriginal.TryGetValue(txn.InventoryTxnId, out var dependents))
                {
                    nextLevel.AddRange(dependents);
                }
            }

            currentLevel = nextLevel;
        }

        if (ordered.Count < txns.Count)
        {
            var remaining = txns.Where(txn => !visited.Contains(txn.InventoryTxnId)).ToList();
            remaining.Sort(CompareTxns);
            ordered.AddRange(remaining);
        }

        return ordered;
    }

    /// <summary>
    /// Deterministically orders categories level-by-level (BFS topological sort) with <c>(Code Ordinal, CategoryId)</c>
    /// tie-breaking so every parent strictly precedes every descendant at arbitrary hierarchy depth, while
    /// defensively appending any unreachable cyclic rows in deterministic order.
    /// </summary>
    private static IReadOnlyList<ProductCategory> SortCategoriesTopologically(IReadOnlyList<ProductCategory> categories)
    {
        if (categories.Count <= 1)
        {
            return categories;
        }

        var categoryById = categories.ToDictionary(category => category.CategoryId);
        var childrenByParent = new Dictionary<Guid, List<ProductCategory>>();
        var currentLevel = new List<ProductCategory>();

        foreach (var category in categories)
        {
            if (!category.ParentCategoryId.HasValue || !categoryById.ContainsKey(category.ParentCategoryId.Value))
            {
                currentLevel.Add(category);
            }
            else
            {
                var parentId = category.ParentCategoryId.Value;
                if (!childrenByParent.TryGetValue(parentId, out var children))
                {
                    children = new List<ProductCategory>();
                    childrenByParent[parentId] = children;
                }

                children.Add(category);
            }
        }

        static int CompareCategories(ProductCategory left, ProductCategory right)
        {
            var codeComparison = StringComparer.Ordinal.Compare(left.Code, right.Code);
            return codeComparison != 0 ? codeComparison : left.CategoryId.CompareTo(right.CategoryId);
        }

        var ordered = new List<ProductCategory>(categories.Count);
        var visited = new HashSet<Guid>(categories.Count);

        while (currentLevel.Count > 0)
        {
            currentLevel.Sort(CompareCategories);
            var nextLevel = new List<ProductCategory>();

            foreach (var category in currentLevel)
            {
                if (!visited.Add(category.CategoryId))
                {
                    continue;
                }

                ordered.Add(category);

                if (childrenByParent.TryGetValue(category.CategoryId, out var children))
                {
                    nextLevel.AddRange(children);
                }
            }

            currentLevel = nextLevel;
        }

        if (ordered.Count < categories.Count)
        {
            var remaining = categories
                .Where(category => !visited.Contains(category.CategoryId))
                .ToList();
            remaining.Sort(CompareCategories);
            ordered.AddRange(remaining);
        }

        return ordered;
    }
}

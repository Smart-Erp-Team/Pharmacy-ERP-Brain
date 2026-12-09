namespace PharmacyERP.Infrastructure.Persistence.Repositories.Integration;

/// <summary>
/// Read-only EF Core repository serving Stage 2 branch runtime credential discovery,
/// master-data bootstrap snapshots, and incremental Cloud outbox pull feeds.
/// Never calls <c>SaveChangesAsync</c> and never queries stock balances, batches, or inventory ledgers.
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
    public async Task<BranchEnrollment?> FindActiveEnrollmentByCredentialHashAsync(
        byte[] runtimeCredentialHash,
        DateTimeOffset now,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(runtimeCredentialHash);

        if (runtimeCredentialHash.Length != ExpectedCredentialHashLength)
            throw new ArgumentException("Runtime credential hash must be a 32-byte SHA-256 digest.", nameof(runtimeCredentialHash));

        // Pre-tenant credential discovery executes under caller-managed system bypass, so IgnoreQueryFilters
        // disables EF's tenant filter across BranchEnrollment, Branch, and Organization.
        if (_dbContext.Database.IsRelational())
        {
            // Explicit RuntimeCredentialHash != null aligns with the partial unique index filter
            // (WHERE runtime_credential_hash IS NOT NULL) so PostgreSQL performs a direct index lookup.
            return await _dbContext.BranchEnrollments
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Include(enrollment => enrollment.Branch)
                .ThenInclude(branch => branch.Organization)
                .FirstOrDefaultAsync(
                    enrollment => enrollment.RuntimeCredentialHash != null
                        && enrollment.RuntimeCredentialHash == runtimeCredentialHash
                        && enrollment.UsedAt != null
                        && enrollment.RuntimeCredentialExpiresAt > now
                        && enrollment.Branch.IsActive
                        && enrollment.Branch.Organization.IsActive,
                    ct);
        }

        // BranchEnrollment.RuntimeCredentialHash returns a defensive byte[] copy on every getter call,
        // so non-relational InMemory LINQ-to-Objects cannot rely on reference '==' and compares via SequenceEqual.
        var activeCandidates = await _dbContext.BranchEnrollments
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Include(enrollment => enrollment.Branch)
            .ThenInclude(branch => branch.Organization)
            .Where(enrollment => enrollment.RuntimeCredentialHash != null
                && enrollment.UsedAt != null
                && enrollment.RuntimeCredentialExpiresAt > now
                && enrollment.Branch.IsActive
                && enrollment.Branch.Organization.IsActive)
            .ToListAsync(ct);

        return activeCandidates.FirstOrDefault(enrollment =>
            enrollment.RuntimeCredentialHash is not null
            && enrollment.RuntimeCredentialHash.SequenceEqual(runtimeCredentialHash));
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

        var authorizedEmployeeIds = users
            .Select(user => user.EmployeeId)
            .Distinct()
            .ToArray();

        // Include home-branch employees plus any cross-branch employee linked to an authorized user account
        // so BranchLocal FK integrity for USER_ACCOUNT -> EMPLOYEE is preserved on bootstrap import.
        var employees = await _dbContext.Employees
            .AsNoTracking()
            .Where(employee => employee.OrganizationId == organizationId
                && (employee.BranchId == branchId || authorizedEmployeeIds.Contains(employee.EmployeeId)))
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

        var suppliers = await _dbContext.Suppliers
            .AsNoTracking()
            .Where(supplier => supplier.OrganizationId == organizationId)
            .OrderBy(supplier => supplier.SupplierCode)
            .ThenBy(supplier => supplier.SupplierId)
            .ToListAsync(ct);

        var purchaseOrders = await _dbContext.PurchaseOrders
            .AsNoTracking()
            .AsSplitQuery()
            .Include(purchaseOrder => purchaseOrder.Lines)
            .Where(purchaseOrder => purchaseOrder.OrganizationId == organizationId
                && purchaseOrder.BranchId == branchId)
            .OrderBy(purchaseOrder => purchaseOrder.PoNo)
            .ThenBy(purchaseOrder => purchaseOrder.PurchaseOrderId)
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
            Suppliers: suppliers,
            PurchaseOrders: purchaseOrders);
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

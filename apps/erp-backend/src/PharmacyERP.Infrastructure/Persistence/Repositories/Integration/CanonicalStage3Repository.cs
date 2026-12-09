namespace PharmacyERP.Infrastructure.Persistence.Repositories.Integration;

/// <summary>
/// Self-contained Stage 3 repository powering canonical <c>/suppliers</c> and <c>/purchase-orders</c> feeds
/// over <see cref="CanonicalOutboxCursor"/> (<c>m: "ks"</c> -&gt; <c>m: "seq"</c>) plus AI-assisted draft PO persistence.
/// </summary>
public sealed class CanonicalStage3Repository : ICanonicalStage3Repository
{
    public const string CanonicalSupplierSchema = "canonical.Supplier";
    public const string CanonicalPurchaseOrderSchema = "canonical.PurchaseOrder";
    public const string CanonicalSchemaVersion = "1.0";

    private const int DefaultLimit = 100;
    private const int MaxLimit = 1000;
    private const int MaxPoNoGenerationAttempts = 8;

    private static readonly string[] SupplierEventTypes =
    [
        "purchasing.supplier.created",
        "purchasing.supplier.updated",
        "purchasing.supplier_product.created",
        "purchasing.supplier_product.updated",
        "purchasing.supplier_product.upserted",
        "purchasing.supplier_product.deleted"
    ];

    private static readonly string[] PurchaseOrderEventTypes =
    [
        "purchasing.po.created",
        "purchasing.po.updated",
        "purchasing.po.approved",
        "purchasing.po.ordered",
        "purchasing.po.cancelled",
        "purchasing.po.received",
        "purchasing.po.remaining_cancelled",
        "purchasing.supplier_payment.recorded"
    ];

    private readonly PharmacyDbContext _dbContext;

    public CanonicalStage3Repository(PharmacyDbContext dbContext)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
    }

    /// <inheritdoc />
    public async Task<PagedResult<CanonicalSupplierDto>> GetCanonicalSuppliersPageAsync(
        Guid organizationId,
        DateTimeOffset? updatedSince,
        CanonicalOutboxCursor? cursor,
        int limit,
        CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty)
        {
            throw new ArgumentException("OrganizationId cannot be empty.", nameof(organizationId));
        }

        int resolvedLimit = ClampLimit(limit);
        DateTimeOffset? updatedSinceUtc = updatedSince?.ToUniversalTime();

        if (cursor is { IsSequence: true })
        {
            return await GetSuppliersSequencePageAsync(
                organizationId,
                updatedSinceUtc,
                cursor.EventSequence!.Value,
                resolvedLimit,
                ct);
        }

        ValidateTimestampPrimaryKeysetCursor(cursor);

        // Capture high-water sequence ONLY at the start of the initial scan; preserve it across
        // keyset pages so handoff to m:"seq" never skips writes committed during keyset paging.
        long highWaterSeq = cursor is null
            ? await GetHighWaterEventSequenceAsync(organizationId, ct)
            : cursor.HighWaterEventSeq!.Value;

        // Intentionally omit IsActive filter so Brain observes supplier deactivations.
        IQueryable<Supplier> baseQuery = _dbContext.Suppliers
            .AsNoTracking()
            .Where(supplier => supplier.OrganizationId == organizationId);

        if (updatedSinceUtc.HasValue)
        {
            baseQuery = baseQuery.Where(supplier => supplier.UpdatedAt >= updatedSinceUtc.Value);
        }

        int totalCount = await baseQuery.CountAsync(ct);
        if (totalCount == 0)
        {
            return new PagedResult<CanonicalSupplierDto>(
                Array.Empty<CanonicalSupplierDto>(),
                Page: 1,
                PageSize: resolvedLimit,
                TotalCount: 0,
                NextCursor: CanonicalOutboxCursor.ForSequence(highWaterSeq).Encode());
        }

        IQueryable<Supplier> pagedQuery = baseQuery;
        if (cursor is { IsKeyset: true })
        {
            DateTimeOffset cursorTime = cursor.Timestamp!.Value;
            Guid cursorId = cursor.PrimaryId!.Value;
            pagedQuery = pagedQuery.Where(supplier =>
                supplier.UpdatedAt > cursorTime
                || (supplier.UpdatedAt == cursorTime && supplier.SupplierId.CompareTo(cursorId) > 0));
        }

        // Project strictly non-PII columns so contact email, phone, address, and tax number never leave the DB.
        var results = await pagedQuery
            .OrderBy(supplier => supplier.UpdatedAt)
            .ThenBy(supplier => supplier.SupplierId)
            .Take(resolvedLimit + 1)
            .Select(supplier => new SupplierProjection(
                supplier.SupplierId,
                supplier.OrganizationId,
                supplier.SupplierCode,
                supplier.LegalName,
                supplier.DefaultLeadTimeDays,
                supplier.IsActive,
                supplier.UpdatedAt))
            .ToListAsync(ct);

        bool hasMore = results.Count > resolvedLimit;
        List<SupplierProjection> pageSuppliers = hasMore ? results.Take(resolvedLimit).ToList() : results;

        List<CanonicalSupplierDto> items = await HydrateCanonicalSuppliersAsync(organizationId, pageSuppliers, ct);

        string nextCursor = hasMore
            ? CanonicalOutboxCursor.ForKeyset(items[^1].UpdatedAt, items[^1].Id, highWaterSeq).Encode()
            : CanonicalOutboxCursor.ForSequence(highWaterSeq).Encode();

        return new PagedResult<CanonicalSupplierDto>(items, 1, resolvedLimit, totalCount, nextCursor);
    }

    /// <inheritdoc />
    public async Task<PagedResult<CanonicalPurchaseOrderDto>> GetCanonicalPurchaseOrdersPageAsync(
        Guid organizationId,
        Guid? branchId,
        PurchaseOrderStatus? status,
        IReadOnlyCollection<Guid>? allowedBranchIds,
        DateTimeOffset? updatedSince,
        CanonicalOutboxCursor? cursor,
        int limit,
        CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty)
        {
            throw new ArgumentException("OrganizationId cannot be empty.", nameof(organizationId));
        }

        if (branchId.HasValue && branchId.Value == Guid.Empty)
        {
            throw new ArgumentException("BranchId cannot be empty when supplied.", nameof(branchId));
        }

        if (status.HasValue && !Enum.IsDefined(status.Value))
        {
            throw new ArgumentOutOfRangeException(nameof(status), status, "Unsupported purchase order status.");
        }

        int resolvedLimit = ClampLimit(limit);
        if (!TryNormalizeAllowedBranchIds(allowedBranchIds, out Guid[]? scopedBranchIds))
        {
            return EmptyPagedResult<CanonicalPurchaseOrderDto>(resolvedLimit);
        }

        DateTimeOffset? updatedSinceUtc = updatedSince?.ToUniversalTime();

        if (cursor is { IsSequence: true })
        {
            return await GetPurchaseOrdersSequencePageAsync(
                organizationId,
                scopedBranchIds,
                branchId,
                status,
                updatedSinceUtc,
                cursor.EventSequence!.Value,
                resolvedLimit,
                ct);
        }

        ValidateTimestampPrimaryKeysetCursor(cursor);

        long highWaterSeq = cursor is null
            ? await GetHighWaterEventSequenceAsync(organizationId, ct)
            : cursor.HighWaterEventSeq!.Value;

        IQueryable<PurchaseOrder> baseQuery = BuildPurchaseOrdersBaseQuery(
            organizationId,
            scopedBranchIds,
            branchId,
            status,
            updatedSinceUtc);

        int totalCount = await baseQuery.CountAsync(ct);
        if (totalCount == 0)
        {
            return new PagedResult<CanonicalPurchaseOrderDto>(
                Array.Empty<CanonicalPurchaseOrderDto>(),
                Page: 1,
                PageSize: resolvedLimit,
                TotalCount: 0,
                NextCursor: CanonicalOutboxCursor.ForSequence(highWaterSeq).Encode());
        }

        IQueryable<PurchaseOrder> pagedQuery = ApplyRelationalSplitQuery(
            baseQuery.Include(po => po.Lines.OrderBy(line => line.PoLineId)));

        if (cursor is { IsKeyset: true })
        {
            DateTimeOffset cursorTime = cursor.Timestamp!.Value;
            Guid cursorId = cursor.PrimaryId!.Value;
            pagedQuery = pagedQuery.Where(po =>
                po.UpdatedAt > cursorTime
                || (po.UpdatedAt == cursorTime && po.PurchaseOrderId.CompareTo(cursorId) > 0));
        }

        List<PurchaseOrder> results = await pagedQuery
            .OrderBy(po => po.UpdatedAt)
            .ThenBy(po => po.PurchaseOrderId)
            .Take(resolvedLimit + 1)
            .ToListAsync(ct);

        bool hasMore = results.Count > resolvedLimit;
        List<PurchaseOrder> pageOrders = hasMore ? results.Take(resolvedLimit).ToList() : results;

        List<CanonicalPurchaseOrderDto> items = pageOrders
            .Select(MapToCanonicalPurchaseOrderDto)
            .ToList();

        string nextCursor = hasMore
            ? CanonicalOutboxCursor.ForKeyset(items[^1].UpdatedAt, items[^1].Id, highWaterSeq).Encode()
            : CanonicalOutboxCursor.ForSequence(highWaterSeq).Encode();

        return new PagedResult<CanonicalPurchaseOrderDto>(items, 1, resolvedLimit, totalCount, nextCursor);
    }

    /// <inheritdoc />
    public async Task<CanonicalDraftPoSupplierInfo?> GetSupplierForDraftAsync(
        Guid organizationId,
        Guid supplierId,
        CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty)
        {
            throw new ArgumentException("OrganizationId cannot be empty.", nameof(organizationId));
        }

        if (supplierId == Guid.Empty)
        {
            throw new ArgumentException("SupplierId cannot be empty.", nameof(supplierId));
        }

        return await _dbContext.Suppliers
            .AsNoTracking()
            .Where(supplier => supplier.OrganizationId == organizationId && supplier.SupplierId == supplierId)
            .Select(supplier => new CanonicalDraftPoSupplierInfo(supplier.SupplierId, supplier.IsActive))
            .FirstOrDefaultAsync(ct);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<Guid, CanonicalDraftPoProductInfo>> GetProductsWithUomsForDraftAsync(
        Guid organizationId,
        IReadOnlyCollection<Guid> productIds,
        CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty)
        {
            throw new ArgumentException("OrganizationId cannot be empty.", nameof(organizationId));
        }

        ArgumentNullException.ThrowIfNull(productIds);

        Guid[] distinctIds = productIds
            .Where(productId => productId != Guid.Empty)
            .Distinct()
            .ToArray();

        if (distinctIds.Length == 0)
        {
            return new Dictionary<Guid, CanonicalDraftPoProductInfo>();
        }

        IQueryable<Product> query = ApplyRelationalSplitQuery(
            _dbContext.Products
                .AsNoTracking()
                .Where(product => product.OrganizationId == organizationId && distinctIds.Contains(product.ProductId))
                .Include(product => product.Uoms));

        var products = await query
            .Select(product => new CanonicalDraftPoProductInfo(
                product.ProductId,
                product.TaxRate,
                product.LotTrackingRequired,
                product.IsActive,
                product.Uoms
                    .OrderBy(uom => uom.ProductUomId)
                    .Select(uom => new CanonicalDraftPoUomInfo(
                        uom.ProductUomId,
                        uom.UomCode,
                        uom.ConversionToBase,
                        uom.IsBase,
                        uom.IsPurchasable,
                        uom.IsActive))
                    .ToList()))
            .ToListAsync(ct);

        return products.ToDictionary(product => product.ProductId);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<Guid, CanonicalDraftPoSupplierProductInfo>> GetSupplierProductsForDraftAsync(
        Guid organizationId,
        Guid supplierId,
        IReadOnlyCollection<Guid> productIds,
        CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty)
        {
            throw new ArgumentException("OrganizationId cannot be empty.", nameof(organizationId));
        }

        if (supplierId == Guid.Empty)
        {
            throw new ArgumentException("SupplierId cannot be empty.", nameof(supplierId));
        }

        ArgumentNullException.ThrowIfNull(productIds);

        Guid[] distinctIds = productIds
            .Where(productId => productId != Guid.Empty)
            .Distinct()
            .ToArray();

        if (distinctIds.Length == 0)
        {
            return new Dictionary<Guid, CanonicalDraftPoSupplierProductInfo>();
        }

        var rows = await _dbContext.SupplierProducts
            .AsNoTracking()
            .Where(sp =>
                sp.OrganizationId == organizationId
                && sp.SupplierId == supplierId
                && distinctIds.Contains(sp.ProductId))
            .Select(sp => new CanonicalDraftPoSupplierProductInfo(
                sp.ProductId,
                sp.DefaultProductUomId,
                sp.UnitCostEntered,
                sp.LastPurchasedUnitCost,
                sp.IsActive))
            .ToListAsync(ct);

        return rows.ToDictionary(row => row.ProductId);
    }

    /// <inheritdoc />
    public async Task<string> GenerateNextPoNoAsync(
        Guid organizationId,
        DateOnly businessDate,
        CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty)
        {
            throw new ArgumentException("OrganizationId cannot be empty.", nameof(organizationId));
        }

        string datePrefix = businessDate.ToString("yyyyMMdd");

        for (int attempt = 0; attempt < MaxPoNoGenerationAttempts; attempt++)
        {
            string suffix = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
            string candidate = $"PO-{datePrefix}-{suffix}";

            bool exists = await _dbContext.PurchaseOrders
                .AsNoTracking()
                .AnyAsync(po => po.OrganizationId == organizationId && po.PoNo == candidate, ct);

            if (!exists)
            {
                return candidate;
            }
        }

        // Fall back to a 12-char suffix (total length 24 <= 40 char schema max) if short suffixes collide.
        return $"PO-{datePrefix}-{Guid.NewGuid().ToString("N")[..12].ToUpperInvariant()}";
    }

    /// <inheritdoc />
    public async Task AddDraftPurchaseOrderAsync(
        PurchaseOrder purchaseOrder,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(purchaseOrder);
        await _dbContext.PurchaseOrders.AddAsync(purchaseOrder, ct);
    }

    // -------------------------------------------------------------------------
    // Sequence Handoff Queries
    // -------------------------------------------------------------------------

    private async Task<PagedResult<CanonicalSupplierDto>> GetSuppliersSequencePageAsync(
        Guid organizationId,
        DateTimeOffset? updatedSinceUtc,
        long afterSeq,
        int resolvedLimit,
        CancellationToken ct)
    {
        long highWaterSeq = await GetHighWaterEventSequenceAsync(organizationId, ct);
        if (highWaterSeq <= afterSeq)
        {
            return new PagedResult<CanonicalSupplierDto>(
                Array.Empty<CanonicalSupplierDto>(),
                1,
                resolvedLimit,
                0,
                CanonicalOutboxCursor.ForSequence(afterSeq).Encode());
        }

        var (pageEvents, hasMoreEvents) = await QueryOutboxEventsPageAsync(
            organizationId,
            afterSeq,
            highWaterSeq,
            SupplierEventTypes,
            scopedBranchIds: null,
            branchIdFilter: null,
            resolvedLimit,
            ct);

        long nextSeq = hasMoreEvents ? pageEvents[^1].EventSequence : highWaterSeq;
        string nextCursor = CanonicalOutboxCursor.ForSequence(nextSeq).Encode();

        if (pageEvents.Count == 0)
        {
            return new PagedResult<CanonicalSupplierDto>(Array.Empty<CanonicalSupplierDto>(), 1, resolvedLimit, 0, nextCursor);
        }

        var supplierIds = new HashSet<Guid>();
        foreach (OutboxEvent outboxEvent in pageEvents)
        {
            ExtractSupplierIdsFromPayload(outboxEvent.EventType, outboxEvent.Payload, supplierIds);
        }

        if (supplierIds.Count == 0)
        {
            return new PagedResult<CanonicalSupplierDto>(Array.Empty<CanonicalSupplierDto>(), 1, resolvedLimit, 0, nextCursor);
        }

        Guid[] supplierIdArray = supplierIds.ToArray();

        IQueryable<Supplier> query = _dbContext.Suppliers
            .AsNoTracking()
            .Where(supplier => supplier.OrganizationId == organizationId && supplierIdArray.Contains(supplier.SupplierId));

        if (updatedSinceUtc.HasValue)
        {
            query = query.Where(supplier => supplier.UpdatedAt >= updatedSinceUtc.Value);
        }

        List<SupplierProjection> suppliers = await query
            .OrderBy(supplier => supplier.UpdatedAt)
            .ThenBy(supplier => supplier.SupplierId)
            .Select(supplier => new SupplierProjection(
                supplier.SupplierId,
                supplier.OrganizationId,
                supplier.SupplierCode,
                supplier.LegalName,
                supplier.DefaultLeadTimeDays,
                supplier.IsActive,
                supplier.UpdatedAt))
            .ToListAsync(ct);

        if (suppliers.Count == 0)
        {
            return new PagedResult<CanonicalSupplierDto>(Array.Empty<CanonicalSupplierDto>(), 1, resolvedLimit, 0, nextCursor);
        }

        List<CanonicalSupplierDto> items = await HydrateCanonicalSuppliersAsync(organizationId, suppliers, ct);
        return new PagedResult<CanonicalSupplierDto>(items, 1, resolvedLimit, items.Count, nextCursor);
    }

    private async Task<PagedResult<CanonicalPurchaseOrderDto>> GetPurchaseOrdersSequencePageAsync(
        Guid organizationId,
        Guid[]? scopedBranchIds,
        Guid? branchIdFilter,
        PurchaseOrderStatus? statusFilter,
        DateTimeOffset? updatedSinceUtc,
        long afterSeq,
        int resolvedLimit,
        CancellationToken ct)
    {
        long highWaterSeq = await GetHighWaterEventSequenceAsync(organizationId, ct);
        if (highWaterSeq <= afterSeq)
        {
            return new PagedResult<CanonicalPurchaseOrderDto>(
                Array.Empty<CanonicalPurchaseOrderDto>(),
                1,
                resolvedLimit,
                0,
                CanonicalOutboxCursor.ForSequence(afterSeq).Encode());
        }

        var (pageEvents, hasMoreEvents) = await QueryOutboxEventsPageAsync(
            organizationId,
            afterSeq,
            highWaterSeq,
            PurchaseOrderEventTypes,
            scopedBranchIds,
            branchIdFilter,
            resolvedLimit,
            ct);

        long nextSeq = hasMoreEvents ? pageEvents[^1].EventSequence : highWaterSeq;
        string nextCursor = CanonicalOutboxCursor.ForSequence(nextSeq).Encode();

        if (pageEvents.Count == 0)
        {
            return new PagedResult<CanonicalPurchaseOrderDto>(Array.Empty<CanonicalPurchaseOrderDto>(), 1, resolvedLimit, 0, nextCursor);
        }

        var purchaseOrderIds = new HashSet<Guid>();
        foreach (OutboxEvent outboxEvent in pageEvents)
        {
            ExtractPurchaseOrderIdsFromPayload(outboxEvent.EventType, outboxEvent.Payload, purchaseOrderIds);
        }

        if (purchaseOrderIds.Count == 0)
        {
            return new PagedResult<CanonicalPurchaseOrderDto>(Array.Empty<CanonicalPurchaseOrderDto>(), 1, resolvedLimit, 0, nextCursor);
        }

        Guid[] poIdArray = purchaseOrderIds.ToArray();

        IQueryable<PurchaseOrder> query = ApplyRelationalSplitQuery(
            BuildPurchaseOrdersBaseQuery(organizationId, scopedBranchIds, branchIdFilter, statusFilter, updatedSinceUtc)
                .Include(po => po.Lines.OrderBy(line => line.PoLineId))
                .Where(po => poIdArray.Contains(po.PurchaseOrderId)));

        List<PurchaseOrder> orders = await query
            .OrderBy(po => po.UpdatedAt)
            .ThenBy(po => po.PurchaseOrderId)
            .ToListAsync(ct);

        if (orders.Count == 0)
        {
            return new PagedResult<CanonicalPurchaseOrderDto>(Array.Empty<CanonicalPurchaseOrderDto>(), 1, resolvedLimit, 0, nextCursor);
        }

        List<CanonicalPurchaseOrderDto> items = orders
            .Select(MapToCanonicalPurchaseOrderDto)
            .ToList();

        return new PagedResult<CanonicalPurchaseOrderDto>(items, 1, resolvedLimit, items.Count, nextCursor);
    }

    // -------------------------------------------------------------------------
    // Shared Query, Hydration & High-Water Helpers
    // -------------------------------------------------------------------------

    private async Task<List<CanonicalSupplierDto>> HydrateCanonicalSuppliersAsync(
        Guid organizationId,
        List<SupplierProjection> suppliers,
        CancellationToken ct)
    {
        if (suppliers.Count == 0)
        {
            return new List<CanonicalSupplierDto>();
        }

        Guid[] supplierIds = suppliers.Select(supplier => supplier.SupplierId).Distinct().ToArray();

        var supplierProductRows = await _dbContext.SupplierProducts
            .AsNoTracking()
            .Where(sp => sp.OrganizationId == organizationId && supplierIds.Contains(sp.SupplierId))
            .OrderByDescending(sp => sp.IsPreferred)
            .ThenBy(sp => sp.ProductId)
            .Select(sp => new SupplierProductProjection(
                sp.SupplierId,
                sp.ProductId,
                sp.DefaultProductUomId,
                sp.UnitCostEntered,
                sp.LastPurchasedUnitCost,
                sp.LeadTimeDaysOverride,
                sp.IsPreferred,
                sp.IsActive))
            .ToListAsync(ct);

        Dictionary<Guid, List<SupplierProductProjection>> productsBySupplier = supplierProductRows
            .GroupBy(row => row.SupplierId)
            .ToDictionary(group => group.Key, group => group.ToList());

        return suppliers
            .Select(supplier =>
            {
                List<CanonicalSupplierProductDto> products = productsBySupplier.TryGetValue(supplier.SupplierId, out var rows)
                    ? rows.Select(row => new CanonicalSupplierProductDto(
                            ProductId: row.ProductId,
                            DefaultProductUomId: row.DefaultProductUomId,
                            UnitCostEntered: row.UnitCostEntered,
                            LastPurchasedUnitCost: row.LastPurchasedUnitCost,
                            EffectiveLeadTimeDays: row.LeadTimeDaysOverride ?? supplier.DefaultLeadTimeDays,
                            IsPreferred: row.IsPreferred,
                            IsActive: row.IsActive))
                        .ToList()
                    : new List<CanonicalSupplierProductDto>();

                return new CanonicalSupplierDto(
                    Schema: CanonicalSupplierSchema,
                    Version: CanonicalSchemaVersion,
                    OrganizationId: supplier.OrganizationId,
                    Id: supplier.SupplierId,
                    SupplierCode: supplier.SupplierCode,
                    LegalName: supplier.LegalName,
                    DefaultLeadTimeDays: supplier.DefaultLeadTimeDays,
                    IsActive: supplier.IsActive,
                    UpdatedAt: supplier.UpdatedAt,
                    Products: products);
            })
            .ToList();
    }

    private IQueryable<PurchaseOrder> BuildPurchaseOrdersBaseQuery(
        Guid organizationId,
        Guid[]? scopedBranchIds,
        Guid? branchIdFilter,
        PurchaseOrderStatus? statusFilter,
        DateTimeOffset? updatedSinceUtc)
    {
        IQueryable<PurchaseOrder> query = _dbContext.PurchaseOrders
            .AsNoTracking()
            .Where(po => po.OrganizationId == organizationId);

        if (scopedBranchIds is not null)
        {
            query = query.Where(po => scopedBranchIds.Contains(po.BranchId));
        }

        if (branchIdFilter.HasValue)
        {
            query = query.Where(po => po.BranchId == branchIdFilter.Value);
        }

        if (statusFilter.HasValue)
        {
            query = query.Where(po => po.Status == statusFilter.Value);
        }

        if (updatedSinceUtc.HasValue)
        {
            query = query.Where(po => po.UpdatedAt >= updatedSinceUtc.Value);
        }

        return query;
    }

    private async Task<long> GetHighWaterEventSequenceAsync(Guid organizationId, CancellationToken ct)
    {
        // Nullable projection avoids InvalidOperationException on empty sequence when no outbox rows exist yet.
        long maxOutboxEventSeq = await _dbContext.OutboxEvents
            .AsNoTracking()
            .Where(outboxEvent => outboxEvent.OrganizationId == organizationId)
            .Select(outboxEvent => (long?)outboxEvent.EventSequence)
            .MaxAsync(ct) ?? 0L;

        long maxCursorSeq = await _dbContext.OutboxEventCursors
            .AsNoTracking()
            .Where(cursor => cursor.OrganizationId == organizationId)
            .Select(cursor => (long?)cursor.LastEventSequence)
            .MaxAsync(ct) ?? 0L;

        return Math.Max(maxOutboxEventSeq, maxCursorSeq);
    }

    private async Task<(List<OutboxEvent> PageEvents, bool HasMoreEvents)> QueryOutboxEventsPageAsync(
        Guid organizationId,
        long afterSeq,
        long highWaterSeq,
        IReadOnlyCollection<string> feedEventTypes,
        Guid[]? scopedBranchIds,
        Guid? branchIdFilter,
        int resolvedLimit,
        CancellationToken ct)
    {
        IQueryable<OutboxEvent> query = _dbContext.OutboxEvents
            .AsNoTracking()
            .Where(outboxEvent =>
                outboxEvent.OrganizationId == organizationId
                && outboxEvent.EventSequence > afterSeq
                && outboxEvent.EventSequence <= highWaterSeq
                && feedEventTypes.Contains(outboxEvent.EventType));

        if (scopedBranchIds is not null)
        {
            query = query.Where(outboxEvent =>
                outboxEvent.BranchId == null
                || scopedBranchIds.Contains(outboxEvent.BranchId.Value));
        }

        if (branchIdFilter.HasValue)
        {
            Guid targetBranchId = branchIdFilter.Value;
            query = query.Where(outboxEvent =>
                outboxEvent.BranchId == null
                || outboxEvent.BranchId.Value == targetBranchId);
        }

        List<OutboxEvent> results = await query
            .OrderBy(outboxEvent => outboxEvent.EventSequence)
            .Take(resolvedLimit + 1)
            .ToListAsync(ct);

        bool hasMoreEvents = results.Count > resolvedLimit;
        List<OutboxEvent> pageEvents = hasMoreEvents ? results.Take(resolvedLimit).ToList() : results;
        return (pageEvents, hasMoreEvents);
    }

    private IQueryable<TEntity> ApplyRelationalSplitQuery<TEntity>(IQueryable<TEntity> query)
        where TEntity : class
        => _dbContext.Database.IsRelational() ? query.AsSplitQuery() : query;

    private static CanonicalPurchaseOrderDto MapToCanonicalPurchaseOrderDto(PurchaseOrder purchaseOrder)
    {
        List<CanonicalPurchaseOrderLineDto> lines = purchaseOrder.Lines
            .OrderBy(line => line.PoLineId)
            .Select(line => new CanonicalPurchaseOrderLineDto(
                ProductId: line.ProductId,
                OrderedQuantityBase: line.OrderedQtyBase,
                ReceivedQuantityBase: line.ReceivedQtyBase,
                RemainingQuantityBase: line.GetRemainingQtyBase(),
                UnitCostBase: line.UnitCostBase))
            .ToList();

        return new CanonicalPurchaseOrderDto(
            Schema: CanonicalPurchaseOrderSchema,
            Version: CanonicalSchemaVersion,
            OrganizationId: purchaseOrder.OrganizationId,
            Id: purchaseOrder.PurchaseOrderId,
            SupplierId: purchaseOrder.SupplierId,
            BranchId: purchaseOrder.BranchId,
            Status: purchaseOrder.Status,
            Currency: purchaseOrder.CurrencyCode,
            TotalAmount: purchaseOrder.TotalAmount,
            PaidAmount: purchaseOrder.PaidAmount,
            PaymentStatus: purchaseOrder.PaymentStatus,
            Lines: lines,
            UpdatedAt: purchaseOrder.UpdatedAt);
    }

    private static int ClampLimit(int limit)
        => limit <= 0 ? DefaultLimit : Math.Min(limit, MaxLimit);

    private static PagedResult<T> EmptyPagedResult<T>(int resolvedLimit)
        => new(Array.Empty<T>(), Page: 1, PageSize: resolvedLimit, TotalCount: 0, NextCursor: null);

    private static bool TryNormalizeAllowedBranchIds(
        IReadOnlyCollection<Guid>? allowedBranchIds,
        out Guid[]? scopedBranchIds)
    {
        if (allowedBranchIds is null)
        {
            scopedBranchIds = null;
            return true;
        }

        if (allowedBranchIds.Count == 0)
        {
            scopedBranchIds = null;
            return false;
        }

        Guid[] distinctNonEmpty = allowedBranchIds
            .Where(branchId => branchId != Guid.Empty)
            .Distinct()
            .ToArray();

        if (distinctNonEmpty.Length == 0)
        {
            scopedBranchIds = null;
            return false;
        }

        scopedBranchIds = distinctNonEmpty;
        return true;
    }

    private static void ValidateTimestampPrimaryKeysetCursor(CanonicalOutboxCursor? decodedCursor)
    {
        if (decodedCursor is null)
        {
            return;
        }

        if (!decodedCursor.IsKeyset
            || !decodedCursor.Timestamp.HasValue
            || !decodedCursor.PrimaryId.HasValue
            || decodedCursor.PrimaryId.Value == Guid.Empty
            || decodedCursor.SecondaryId.HasValue
            || !decodedCursor.HighWaterEventSeq.HasValue)
        {
            throw new ArgumentException(
                "Cursor keyset coordinates do not match a (timestamp, id) feed.",
                nameof(decodedCursor));
        }
    }

    private static void ExtractSupplierIdsFromPayload(
        string eventType,
        string payload,
        HashSet<Guid> supplierIds)
    {
        if (!TryParseRootObject(payload, out JsonDocument? document, out JsonElement root))
        {
            return;
        }

        using (document)
        {
            bool foundSpecific = false;
            foreach (JsonElement candidate in EnumerateCandidateObjects(root))
            {
                if (TryGetGuidProperty(candidate, out Guid supplierId, "supplier_id", "supplierId"))
                {
                    supplierIds.Add(supplierId);
                    foundSpecific = true;
                }
            }

            // Only treat generic "id" as SupplierId for supplier events (supplier_product events carry SupplierProductId as "id").
            if (!foundSpecific
                && eventType.StartsWith("purchasing.supplier.", StringComparison.Ordinal)
                && TryGetGuidProperty(root, out Guid fallbackId, "id"))
            {
                supplierIds.Add(fallbackId);
            }
        }
    }

    private static void ExtractPurchaseOrderIdsFromPayload(
        string eventType,
        string payload,
        HashSet<Guid> purchaseOrderIds)
    {
        if (!TryParseRootObject(payload, out JsonDocument? document, out JsonElement root))
        {
            return;
        }

        using (document)
        {
            bool foundSpecific = false;
            foreach (JsonElement candidate in EnumerateCandidateObjects(root))
            {
                if (TryGetGuidProperty(candidate, out Guid purchaseOrderId, "purchase_order_id", "purchaseOrderId"))
                {
                    purchaseOrderIds.Add(purchaseOrderId);
                    foundSpecific = true;
                }
            }

            // Only treat generic "id" as PurchaseOrderId for PO events (supplier_payment events carry SupplierPaymentId as "id").
            if (!foundSpecific
                && eventType.StartsWith("purchasing.po.", StringComparison.Ordinal)
                && TryGetGuidProperty(root, out Guid fallbackId, "id"))
            {
                purchaseOrderIds.Add(fallbackId);
            }
        }
    }

    private static bool TryParseRootObject(
        string payload,
        out JsonDocument? document,
        out JsonElement root)
    {
        document = null;
        root = default;

        if (string.IsNullOrWhiteSpace(payload))
        {
            return false;
        }

        try
        {
            document = JsonDocument.Parse(payload);
            root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                document.Dispose();
                document = null;
                root = default;
                return false;
            }

            return true;
        }
        catch (JsonException)
        {
            document?.Dispose();
            document = null;
            root = default;
            return false;
        }
    }

    private static IEnumerable<JsonElement> EnumerateCandidateObjects(JsonElement root)
    {
        yield return root;

        foreach (JsonProperty property in root.EnumerateObject())
        {
            if (property.Value.ValueKind == JsonValueKind.Object)
            {
                yield return property.Value;
            }
            else if (property.Value.ValueKind == JsonValueKind.Array
                && (string.Equals(property.Name, "lines", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(property.Name, "items", StringComparison.OrdinalIgnoreCase)))
            {
                foreach (JsonElement element in property.Value.EnumerateArray())
                {
                    if (element.ValueKind == JsonValueKind.Object)
                    {
                        yield return element;
                    }
                }
            }
        }
    }

    private static bool TryGetGuidProperty(JsonElement obj, out Guid value, params string[] candidateNames)
    {
        foreach (string name in candidateNames)
        {
            if (TryGetPropertyIgnoreCase(obj, out JsonElement propValue, name)
                && propValue.ValueKind == JsonValueKind.String
                && Guid.TryParse(propValue.GetString(), out Guid parsed)
                && parsed != Guid.Empty)
            {
                value = parsed;
                return true;
            }
        }

        value = Guid.Empty;
        return false;
    }

    private static bool TryGetPropertyIgnoreCase(JsonElement obj, out JsonElement value, params string[] candidateNames)
    {
        foreach (JsonProperty property in obj.EnumerateObject())
        {
            foreach (string candidateName in candidateNames)
            {
                if (string.Equals(property.Name, candidateName, StringComparison.OrdinalIgnoreCase))
                {
                    value = property.Value;
                    return true;
                }
            }
        }

        value = default;
        return false;
    }

    private sealed record SupplierProjection(
        Guid SupplierId,
        Guid OrganizationId,
        string SupplierCode,
        string LegalName,
        int DefaultLeadTimeDays,
        bool IsActive,
        DateTimeOffset UpdatedAt);

    private sealed record SupplierProductProjection(
        Guid SupplierId,
        Guid ProductId,
        Guid DefaultProductUomId,
        decimal UnitCostEntered,
        decimal? LastPurchasedUnitCost,
        int? LeadTimeDaysOverride,
        bool IsPreferred,
        bool IsActive);
}

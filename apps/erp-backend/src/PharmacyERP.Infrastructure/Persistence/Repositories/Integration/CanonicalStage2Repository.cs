namespace PharmacyERP.Infrastructure.Persistence.Repositories.Integration;

/// <summary>
/// Unified read-only repository powering all 5 Canonical Stage 2 &amp; Stage 1 feeds
/// (<c>/products</c>, <c>/inventory</c>, <c>/sales</c>, <c>/orders</c>, <c>/returns</c>)
/// over a single <see cref="CanonicalOutboxCursor"/> (<c>m: "ks"</c> -&gt; <c>m: "seq"</c>) protocol.
/// </summary>
public sealed class CanonicalStage2Repository : ICanonicalStage2Repository
{
    private const int DefaultLimit = 100;
    private const int MaxLimit = 1000;

    private static readonly string[] SalesEventTypes =
     [
         "sales.order.completed",
        "sales.return.posted",
        "sales.return.refund_settled",
        "sales.invoice.issued",
        "sales.invoice.updated"
     ];

    private static readonly string[] OrdersEventTypes =
    [
        "sales.order.completed",
        "sales.order.created",
        "sales.order.updated",
        "sales.order.cancelled"
    ];

    private static readonly string[] ReturnsEventTypes =
    [
        "sales.return.posted",
        "sales.return.refund_settled"
    ];

    private static readonly string[] ProductsEventTypes =
    [
        "catalog.product.created",
        "catalog.product.updated",
        "catalog.uom.created",
        "catalog.uom.updated"
    ];

    private static readonly string[] InventoryEventTypes =
    [
        "inventory.adjustment.posted",
        "sales.order.completed",
        "sales.return.posted",
        "catalog.reorderrule.created",
        "catalog.reorderrule.updated",
        "catalog.reorder_rule.upserted",
        "inventory.location.updated"
    ];

    private readonly PharmacyDbContext _dbContext;

    public CanonicalStage2Repository(PharmacyDbContext dbContext)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
    }

    /// <inheritdoc />
    public async Task<PagedResult<CanonicalSaleDto>> GetCanonicalSalesPageAsync(
        Guid organizationId,
        IReadOnlyCollection<Guid>? allowedBranchIds,
        CanonicalStage2FeedFilter filter,
        CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty)
        {
            throw new ArgumentException("OrganizationId cannot be empty.", nameof(organizationId));
        }

        ArgumentNullException.ThrowIfNull(filter);

        int resolvedLimit = ClampLimit(filter.Limit);
        if (!TryNormalizeAllowedBranchIds(allowedBranchIds, out Guid[]? scopedBranchIds))
        {
            return EmptyPagedResult<CanonicalSaleDto>(resolvedLimit);
        }

        CanonicalOutboxCursor? decodedCursor = ResolveStage2Cursor(filter);

        DateTimeOffset? fromUtc = filter.FromDate?.ToUniversalTime();
        DateTimeOffset? toUtc = filter.ToDate?.ToUniversalTime();
        DateTimeOffset? updatedSinceUtc = filter.UpdatedSince?.ToUniversalTime();

        if (decodedCursor is { IsSequence: true })
        {
            return await GetSalesSequencePageAsync(
                organizationId,
                scopedBranchIds,
                filter.BranchId,
                fromUtc,
                toUtc,
                updatedSinceUtc,
                decodedCursor.EventSequence!.Value,
                resolvedLimit,
                ct);
        }

        ValidateTimestampPrimaryKeysetCursor(decodedCursor);

        // Capture high-water sequence ONLY at the start of the initial scan; preserve it across
        // keyset pages so handoff to m:"seq" never skips writes committed during keyset paging.
        long highWaterSeq = decodedCursor is null
            ? await GetHighWaterEventSequenceAsync(organizationId, ct)
            : decodedCursor.HighWaterEventSeq!.Value;

        IQueryable<SalesInvoice> baseQuery = BuildSalesBaseQuery(
            organizationId,
            scopedBranchIds,
            filter.BranchId,
            fromUtc,
            toUtc,
            updatedSinceUtc);

        int totalCount = await baseQuery.CountAsync(ct);
        if (totalCount == 0)
        {
            return new PagedResult<CanonicalSaleDto>(
                Array.Empty<CanonicalSaleDto>(),
                Page: 1,
                PageSize: resolvedLimit,
                TotalCount: 0,
                NextCursor: CanonicalOutboxCursor.ForSequence(highWaterSeq).Encode());
        }

        IQueryable<SalesInvoice> pagedQuery = ApplyRelationalSplitQuery(
            baseQuery.Include(invoice => invoice.Lines.OrderBy(line => line.InvoiceLineId)));

        if (decodedCursor is { IsKeyset: true })
        {
            DateTimeOffset cursorTime = decodedCursor.Timestamp!.Value;
            Guid cursorId = decodedCursor.PrimaryId!.Value;
            pagedQuery = pagedQuery.Where(invoice =>
                invoice.UpdatedAt > cursorTime
                || (invoice.UpdatedAt == cursorTime && invoice.InvoiceId.CompareTo(cursorId) > 0));
        }

        List<SalesInvoice> results = await pagedQuery
            .OrderBy(invoice => invoice.UpdatedAt)
            .ThenBy(invoice => invoice.InvoiceId)
            .Take(resolvedLimit + 1)
            .ToListAsync(ct);

        bool hasMore = results.Count > resolvedLimit;
        List<SalesInvoice> pageInvoices = hasMore ? results.Take(resolvedLimit).ToList() : results;

        IReadOnlyDictionary<Guid, string> baseUomLookup = await LoadProductBaseUomsAsync(
            organizationId,
            pageInvoices.SelectMany(invoice => invoice.Lines).Select(line => line.ProductId),
            ct);

        List<CanonicalSaleDto> items = pageInvoices
            .Select(invoice => MapToCanonicalSaleDto(invoice, baseUomLookup))
            .ToList();

        string nextCursor = hasMore
            ? CanonicalOutboxCursor.ForKeyset(items[^1].UpdatedAt, items[^1].InvoiceId, highWaterSeq).Encode()
            : CanonicalOutboxCursor.ForSequence(highWaterSeq).Encode();

        return new PagedResult<CanonicalSaleDto>(items, 1, resolvedLimit, totalCount, nextCursor);
    }

    /// <inheritdoc />
    public async Task<PagedResult<CanonicalSalesOrderDto>> GetCanonicalOrdersPageAsync(
        Guid organizationId,
        IReadOnlyCollection<Guid>? allowedBranchIds,
        CanonicalStage2FeedFilter filter,
        CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty)
        {
            throw new ArgumentException("OrganizationId cannot be empty.", nameof(organizationId));
        }

        ArgumentNullException.ThrowIfNull(filter);

        int resolvedLimit = ClampLimit(filter.Limit);
        if (!TryNormalizeAllowedBranchIds(allowedBranchIds, out Guid[]? scopedBranchIds))
        {
            return EmptyPagedResult<CanonicalSalesOrderDto>(resolvedLimit);
        }

        CanonicalOutboxCursor? decodedCursor = ResolveStage2Cursor(filter);

        DateTimeOffset? fromUtc = filter.FromDate?.ToUniversalTime();
        DateTimeOffset? toUtc = filter.ToDate?.ToUniversalTime();
        DateTimeOffset? updatedSinceUtc = filter.UpdatedSince?.ToUniversalTime();

        if (decodedCursor is { IsSequence: true })
        {
            return await GetOrdersSequencePageAsync(
                organizationId,
                scopedBranchIds,
                filter.BranchId,
                fromUtc,
                toUtc,
                updatedSinceUtc,
                decodedCursor.EventSequence!.Value,
                resolvedLimit,
                ct);
        }

        ValidateTimestampPrimaryKeysetCursor(decodedCursor);

        long highWaterSeq = decodedCursor is null
            ? await GetHighWaterEventSequenceAsync(organizationId, ct)
            : decodedCursor.HighWaterEventSeq!.Value;

        IQueryable<SalesOrder> baseQuery = BuildOrdersBaseQuery(
            organizationId,
            scopedBranchIds,
            filter.BranchId,
            fromUtc,
            toUtc,
            updatedSinceUtc);

        int totalCount = await baseQuery.CountAsync(ct);
        if (totalCount == 0)
        {
            return new PagedResult<CanonicalSalesOrderDto>(
                Array.Empty<CanonicalSalesOrderDto>(),
                Page: 1,
                PageSize: resolvedLimit,
                TotalCount: 0,
                NextCursor: CanonicalOutboxCursor.ForSequence(highWaterSeq).Encode());
        }

        IQueryable<SalesOrder> pagedQuery = ApplyRelationalSplitQuery(
            baseQuery.Include(order => order.Lines.OrderBy(line => line.OrderLineId)));

        // SalesOrder has no updated_at column; COALESCE(completed_at, created_at) provides a deterministic
        // monotonic watermark as drafts transition to COMPLETED without hiding uncompleted orders.
        if (decodedCursor is { IsKeyset: true })
        {
            DateTimeOffset cursorTime = decodedCursor.Timestamp!.Value;
            Guid cursorId = decodedCursor.PrimaryId!.Value;
            pagedQuery = pagedQuery.Where(order =>
                (order.CompletedAt ?? order.CreatedAt) > cursorTime
                || ((order.CompletedAt ?? order.CreatedAt) == cursorTime && order.SalesOrderId.CompareTo(cursorId) > 0));
        }

        List<SalesOrder> results = await pagedQuery
            .OrderBy(order => order.CompletedAt ?? order.CreatedAt)
            .ThenBy(order => order.SalesOrderId)
            .Take(resolvedLimit + 1)
            .ToListAsync(ct);

        bool hasMore = results.Count > resolvedLimit;
        List<SalesOrder> pageOrders = hasMore ? results.Take(resolvedLimit).ToList() : results;

        IReadOnlyDictionary<Guid, string> baseUomLookup = await LoadProductBaseUomsAsync(
            organizationId,
            pageOrders.SelectMany(order => order.Lines).Select(line => line.ProductId),
            ct);

        List<CanonicalSalesOrderDto> items = pageOrders
            .Select(order => MapToCanonicalSalesOrderDto(order, baseUomLookup))
            .ToList();

        string nextCursor;
        if (hasMore)
        {
            SalesOrder lastOrder = pageOrders[^1];
            DateTimeOffset watermark = lastOrder.CompletedAt ?? lastOrder.CreatedAt;
            nextCursor = CanonicalOutboxCursor.ForKeyset(watermark, lastOrder.SalesOrderId, highWaterSeq).Encode();
        }
        else
        {
            nextCursor = CanonicalOutboxCursor.ForSequence(highWaterSeq).Encode();
        }

        return new PagedResult<CanonicalSalesOrderDto>(items, 1, resolvedLimit, totalCount, nextCursor);
    }

    /// <inheritdoc />
    public async Task<PagedResult<CanonicalSaleReturnDto>> GetCanonicalReturnsPageAsync(
        Guid organizationId,
        IReadOnlyCollection<Guid>? allowedBranchIds,
        CanonicalStage2FeedFilter filter,
        CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty)
        {
            throw new ArgumentException("OrganizationId cannot be empty.", nameof(organizationId));
        }

        ArgumentNullException.ThrowIfNull(filter);

        int resolvedLimit = ClampLimit(filter.Limit);
        if (!TryNormalizeAllowedBranchIds(allowedBranchIds, out Guid[]? scopedBranchIds))
        {
            return EmptyPagedResult<CanonicalSaleReturnDto>(resolvedLimit);
        }

        CanonicalOutboxCursor? decodedCursor = ResolveStage2Cursor(filter);

        DateTimeOffset? fromUtc = filter.FromDate?.ToUniversalTime();
        DateTimeOffset? toUtc = filter.ToDate?.ToUniversalTime();
        DateTimeOffset? updatedSinceUtc = filter.UpdatedSince?.ToUniversalTime();

        if (decodedCursor is { IsSequence: true })
        {
            return await GetReturnsSequencePageAsync(
                organizationId,
                scopedBranchIds,
                filter.BranchId,
                fromUtc,
                toUtc,
                updatedSinceUtc,
                decodedCursor.EventSequence!.Value,
                resolvedLimit,
                ct);
        }

        ValidateTimestampPrimaryKeysetCursor(decodedCursor);

        long highWaterSeq = decodedCursor is null
            ? await GetHighWaterEventSequenceAsync(organizationId, ct)
            : decodedCursor.HighWaterEventSeq!.Value;

        IQueryable<SalesReturn> baseQuery = BuildReturnsBaseQuery(
            organizationId,
            scopedBranchIds,
            filter.BranchId,
            fromUtc,
            toUtc,
            updatedSinceUtc);

        int totalCount = await baseQuery.CountAsync(ct);
        if (totalCount == 0)
        {
            return new PagedResult<CanonicalSaleReturnDto>(
                Array.Empty<CanonicalSaleReturnDto>(),
                Page: 1,
                PageSize: resolvedLimit,
                TotalCount: 0,
                NextCursor: CanonicalOutboxCursor.ForSequence(highWaterSeq).Encode());
        }

        IQueryable<SalesReturn> pagedQuery = ApplyRelationalSplitQuery(
            baseQuery.Include(salesReturn => salesReturn.Lines.OrderBy(line => line.ReturnLineId)));

        if (decodedCursor is { IsKeyset: true })
        {
            DateTimeOffset cursorTime = decodedCursor.Timestamp!.Value;
            Guid cursorId = decodedCursor.PrimaryId!.Value;
            pagedQuery = pagedQuery.Where(salesReturn =>
                salesReturn.ReceivedAt > cursorTime
                || (salesReturn.ReceivedAt == cursorTime && salesReturn.ReturnId.CompareTo(cursorId) > 0));
        }

        List<SalesReturn> results = await pagedQuery
            .OrderBy(salesReturn => salesReturn.ReceivedAt)
            .ThenBy(salesReturn => salesReturn.ReturnId)
            .Take(resolvedLimit + 1)
            .ToListAsync(ct);

        bool hasMore = results.Count > resolvedLimit;
        List<SalesReturn> pageReturns = hasMore ? results.Take(resolvedLimit).ToList() : results;

        List<CanonicalSaleReturnDto> items = pageReturns
            .Select(MapToCanonicalSaleReturnDto)
            .ToList();

        string nextCursor = hasMore
            ? CanonicalOutboxCursor.ForKeyset(items[^1].UpdatedAt, items[^1].ReturnId, highWaterSeq).Encode()
            : CanonicalOutboxCursor.ForSequence(highWaterSeq).Encode();

        return new PagedResult<CanonicalSaleReturnDto>(items, 1, resolvedLimit, totalCount, nextCursor);
    }

    /// <inheritdoc />
    public async Task<PagedResult<CanonicalProductDto>> GetUnifiedCanonicalProductsPageAsync(
        Guid organizationId,
        DateTimeOffset? updatedSince,
        CanonicalOutboxCursor? decodedCursor,
        int limit,
        CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty)
        {
            throw new ArgumentException("OrganizationId cannot be empty.", nameof(organizationId));
        }

        int resolvedLimit = ClampLimit(limit);
        DateTimeOffset? updatedSinceUtc = updatedSince?.ToUniversalTime();

        if (decodedCursor is { IsSequence: true })
        {
            return await GetProductsSequencePageAsync(
                organizationId,
                updatedSinceUtc,
                decodedCursor.EventSequence!.Value,
                resolvedLimit,
                ct);
        }

        ValidateTimestampPrimaryKeysetCursor(decodedCursor);

        long highWaterSeq = decodedCursor is null
            ? await GetHighWaterEventSequenceAsync(organizationId, ct)
            : decodedCursor.HighWaterEventSeq!.Value;

        // Intentionally omit IsActive filters so Brain/downstream consumers observe product and UOM deactivations.
        IQueryable<Product> baseQuery = BuildProductsBaseQuery(organizationId, updatedSinceUtc);

        int totalCount = await baseQuery.CountAsync(ct);
        if (totalCount == 0)
        {
            return new PagedResult<CanonicalProductDto>(
                Array.Empty<CanonicalProductDto>(),
                Page: 1,
                PageSize: resolvedLimit,
                TotalCount: 0,
                NextCursor: CanonicalOutboxCursor.ForSequence(highWaterSeq).Encode());
        }

        IQueryable<Product> pagedQuery = ApplyRelationalSplitQuery(
            baseQuery
                .Include(product => product.Category)
                .Include(product => product.Uoms.OrderBy(uom => uom.ProductUomId)));

        if (decodedCursor is { IsKeyset: true })
        {
            DateTimeOffset cursorTime = decodedCursor.Timestamp!.Value;
            Guid cursorId = decodedCursor.PrimaryId!.Value;
            pagedQuery = pagedQuery.Where(product =>
                product.UpdatedAt > cursorTime
                || (product.UpdatedAt == cursorTime && product.ProductId.CompareTo(cursorId) > 0));
        }

        List<Product> results = await pagedQuery
            .OrderBy(product => product.UpdatedAt)
            .ThenBy(product => product.ProductId)
            .Take(resolvedLimit + 1)
            .ToListAsync(ct);

        bool hasMore = results.Count > resolvedLimit;
        List<Product> pageProducts = hasMore ? results.Take(resolvedLimit).ToList() : results;

        List<CanonicalProductDto> items = pageProducts
            .Select(MapToCanonicalProductDto)
            .ToList();

        string nextCursor = hasMore
            ? CanonicalOutboxCursor.ForKeyset(items[^1].UpdatedAt, items[^1].Id, highWaterSeq).Encode()
            : CanonicalOutboxCursor.ForSequence(highWaterSeq).Encode();

        return new PagedResult<CanonicalProductDto>(items, 1, resolvedLimit, totalCount, nextCursor);
    }

    /// <inheritdoc />
    public async Task<PagedResult<CanonicalInventoryItemDto>> GetUnifiedCanonicalInventoryPageAsync(
        Guid organizationId,
        Guid branchId,
        Guid? productId,
        DateTimeOffset? updatedSince,
        DateOnly organizationBusinessDate,
        CanonicalOutboxCursor? decodedCursor,
        int limit,
        CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty)
        {
            throw new ArgumentException("OrganizationId cannot be empty.", nameof(organizationId));
        }

        if (branchId == Guid.Empty)
        {
            throw new ArgumentException("BranchId cannot be empty.", nameof(branchId));
        }

        int resolvedLimit = ClampLimit(limit);
        DateTimeOffset? updatedSinceUtc = updatedSince?.ToUniversalTime();

        if (decodedCursor is { IsSequence: true })
        {
            return await GetInventorySequencePageAsync(
                organizationId,
                branchId,
                productId,
                updatedSinceUtc,
                organizationBusinessDate,
                decodedCursor.EventSequence!.Value,
                resolvedLimit,
                ct);
        }

        ValidateCompositeIdKeysetCursor(decodedCursor);

        long highWaterSeq = decodedCursor is null
            ? await GetHighWaterEventSequenceAsync(organizationId, ct)
            : decodedCursor.HighWaterEventSeq!.Value;

        IQueryable<StockBalance> matchingBalancesQuery = BuildInventoryFilterQuery(
            organizationId,
            branchId,
            productId,
            updatedSinceUtc);

        var distinctKeysQuery = matchingBalancesQuery
            .Select(balance => new { balance.Batch.ProductId, balance.LocationId })
            .Distinct();

        int totalGroups;
        bool hasMore;
        List<(Guid ProductId, Guid LocationId)> selectedPairs;

        if (decodedCursor is null)
        {
            // Fetch the first page of distinct keys before counting so single-page results
            // (empty branches, product_id filters, or small deltas) skip the extra COUNT(DISTINCT) pass.
            var pageKeysPlusOne = await distinctKeysQuery
                .OrderBy(key => key.ProductId)
                .ThenBy(key => key.LocationId)
                .Take(resolvedLimit + 1)
                .ToListAsync(ct);

            if (pageKeysPlusOne.Count == 0)
            {
                return new PagedResult<CanonicalInventoryItemDto>(
                    Array.Empty<CanonicalInventoryItemDto>(),
                    Page: 1,
                    PageSize: resolvedLimit,
                    TotalCount: 0,
                    NextCursor: CanonicalOutboxCursor.ForSequence(highWaterSeq).Encode());
            }

            hasMore = pageKeysPlusOne.Count > resolvedLimit;
            totalGroups = hasMore
                ? await distinctKeysQuery.CountAsync(ct)
                : pageKeysPlusOne.Count;

            selectedPairs = (hasMore ? pageKeysPlusOne.Take(resolvedLimit) : pageKeysPlusOne)
                .Select(key => (key.ProductId, key.LocationId))
                .ToList();
        }
        else
        {
            totalGroups = await distinctKeysQuery.CountAsync(ct);
            if (totalGroups == 0)
            {
                return new PagedResult<CanonicalInventoryItemDto>(
                    Array.Empty<CanonicalInventoryItemDto>(),
                    Page: 1,
                    PageSize: resolvedLimit,
                    TotalCount: 0,
                    NextCursor: CanonicalOutboxCursor.ForSequence(highWaterSeq).Encode());
            }

            Guid afterProductId = decodedCursor.PrimaryId!.Value;
            Guid afterLocationId = decodedCursor.SecondaryId!.Value;
            var pageKeysPlusOne = await distinctKeysQuery
                .Where(key =>
                    key.ProductId.CompareTo(afterProductId) > 0
                    || (key.ProductId == afterProductId && key.LocationId.CompareTo(afterLocationId) > 0))
                .OrderBy(key => key.ProductId)
                .ThenBy(key => key.LocationId)
                .Take(resolvedLimit + 1)
                .ToListAsync(ct);

            hasMore = pageKeysPlusOne.Count > resolvedLimit;
            selectedPairs = (hasMore ? pageKeysPlusOne.Take(resolvedLimit) : pageKeysPlusOne)
                .Select(key => (key.ProductId, key.LocationId))
                .ToList();

            if (selectedPairs.Count == 0)
            {
                return new PagedResult<CanonicalInventoryItemDto>(
                    Array.Empty<CanonicalInventoryItemDto>(),
                    Page: 1,
                    PageSize: resolvedLimit,
                    TotalCount: totalGroups,
                    NextCursor: CanonicalOutboxCursor.ForSequence(highWaterSeq).Encode());
            }
        }

        List<CanonicalInventoryItemDto> items = await HydrateInventoryItemsAsync(
            organizationId,
            branchId,
            selectedPairs,
            organizationBusinessDate,
            ct);

        string nextCursor = hasMore
            ? CanonicalOutboxCursor.ForKeyset(
                timestamp: null,
                primaryId: items[^1].ProductId,
                highWaterEventSeq: highWaterSeq,
                secondaryId: items[^1].LocationId).Encode()
            : CanonicalOutboxCursor.ForSequence(highWaterSeq).Encode();

        return new PagedResult<CanonicalInventoryItemDto>(items, 1, resolvedLimit, totalGroups, nextCursor);
    }

    // -------------------------------------------------------------------------
    // Sequence-Mode Implementations (m = "seq")
    // -------------------------------------------------------------------------

    private async Task<PagedResult<CanonicalSaleDto>> GetSalesSequencePageAsync(
        Guid organizationId,
        Guid[]? scopedBranchIds,
        Guid? branchIdFilter,
        DateTimeOffset? fromUtc,
        DateTimeOffset? toUtc,
        DateTimeOffset? updatedSinceUtc,
        long afterSeq,
        int resolvedLimit,
        CancellationToken ct)
    {
        // Capture highWaterSeq BEFORE querying OUTBOX_EVENT so concurrent writers cannot advance past our upper bound mid-query.
        long highWaterSeq = await GetHighWaterEventSequenceAsync(organizationId, ct);
        if (highWaterSeq <= afterSeq)
        {
            return new PagedResult<CanonicalSaleDto>(
                Array.Empty<CanonicalSaleDto>(),
                1,
                resolvedLimit,
                0,
                CanonicalOutboxCursor.ForSequence(afterSeq).Encode());
        }

        var (pageEvents, hasMoreEvents) = await QueryOutboxEventsPageAsync(
            organizationId,
            afterSeq,
            highWaterSeq,
            SalesEventTypes,
            scopedBranchIds,
            branchIdFilter,
            resolvedLimit,
            ct);

        long nextSeq = hasMoreEvents ? pageEvents[^1].EventSequence : highWaterSeq;
        string nextCursor = CanonicalOutboxCursor.ForSequence(nextSeq).Encode();

        if (pageEvents.Count == 0)
        {
            return new PagedResult<CanonicalSaleDto>(Array.Empty<CanonicalSaleDto>(), 1, resolvedLimit, 0, nextCursor);
        }

        var invoiceIds = new HashSet<Guid>();
        var salesOrderIds = new HashSet<Guid>();

        foreach (OutboxEvent outboxEvent in pageEvents)
        {
            ExtractSalesIdsFromPayload(outboxEvent.EventType, outboxEvent.Payload, invoiceIds, salesOrderIds);
        }

        if (invoiceIds.Count == 0 && salesOrderIds.Count == 0)
        {
            return new PagedResult<CanonicalSaleDto>(Array.Empty<CanonicalSaleDto>(), 1, resolvedLimit, 0, nextCursor);
        }

        Guid[] invoiceIdArray = invoiceIds.ToArray();
        Guid[] orderIdArray = salesOrderIds.ToArray();

        IQueryable<SalesInvoice> query = ApplyRelationalSplitQuery(
            BuildSalesBaseQuery(organizationId, scopedBranchIds, branchIdFilter, fromUtc, toUtc, updatedSinceUtc)
                .Include(invoice => invoice.Lines.OrderBy(line => line.InvoiceLineId))
                .Where(invoice =>
                    invoiceIdArray.Contains(invoice.InvoiceId)
                    || orderIdArray.Contains(invoice.SalesOrderId)));

        List<SalesInvoice> invoices = await query
            .OrderBy(invoice => invoice.UpdatedAt)
            .ThenBy(invoice => invoice.InvoiceId)
            .ToListAsync(ct);

        if (invoices.Count == 0)
        {
            return new PagedResult<CanonicalSaleDto>(Array.Empty<CanonicalSaleDto>(), 1, resolvedLimit, 0, nextCursor);
        }

        IReadOnlyDictionary<Guid, string> baseUomLookup = await LoadProductBaseUomsAsync(
            organizationId,
            invoices.SelectMany(invoice => invoice.Lines).Select(line => line.ProductId),
            ct);

        List<CanonicalSaleDto> items = invoices
            .Select(invoice => MapToCanonicalSaleDto(invoice, baseUomLookup))
            .ToList();

        return new PagedResult<CanonicalSaleDto>(items, 1, resolvedLimit, items.Count, nextCursor);
    }

    private async Task<PagedResult<CanonicalSalesOrderDto>> GetOrdersSequencePageAsync(
        Guid organizationId,
        Guid[]? scopedBranchIds,
        Guid? branchIdFilter,
        DateTimeOffset? fromUtc,
        DateTimeOffset? toUtc,
        DateTimeOffset? updatedSinceUtc,
        long afterSeq,
        int resolvedLimit,
        CancellationToken ct)
    {
        long highWaterSeq = await GetHighWaterEventSequenceAsync(organizationId, ct);
        if (highWaterSeq <= afterSeq)
        {
            return new PagedResult<CanonicalSalesOrderDto>(
                Array.Empty<CanonicalSalesOrderDto>(),
                1,
                resolvedLimit,
                0,
                CanonicalOutboxCursor.ForSequence(afterSeq).Encode());
        }

        var (pageEvents, hasMoreEvents) = await QueryOutboxEventsPageAsync(
            organizationId,
            afterSeq,
            highWaterSeq,
            OrdersEventTypes,
            scopedBranchIds,
            branchIdFilter,
            resolvedLimit,
            ct);

        long nextSeq = hasMoreEvents ? pageEvents[^1].EventSequence : highWaterSeq;
        string nextCursor = CanonicalOutboxCursor.ForSequence(nextSeq).Encode();

        if (pageEvents.Count == 0)
        {
            return new PagedResult<CanonicalSalesOrderDto>(Array.Empty<CanonicalSalesOrderDto>(), 1, resolvedLimit, 0, nextCursor);
        }

        var orderIds = new HashSet<Guid>();
        foreach (OutboxEvent outboxEvent in pageEvents)
        {
            ExtractOrderIdsFromPayload(outboxEvent.Payload, orderIds);
        }

        if (orderIds.Count == 0)
        {
            return new PagedResult<CanonicalSalesOrderDto>(Array.Empty<CanonicalSalesOrderDto>(), 1, resolvedLimit, 0, nextCursor);
        }

        Guid[] orderIdArray = orderIds.ToArray();

        IQueryable<SalesOrder> query = ApplyRelationalSplitQuery(
            BuildOrdersBaseQuery(organizationId, scopedBranchIds, branchIdFilter, fromUtc, toUtc, updatedSinceUtc)
                .Include(order => order.Lines.OrderBy(line => line.OrderLineId))
                .Where(order => orderIdArray.Contains(order.SalesOrderId)));

        List<SalesOrder> orders = await query
            .OrderBy(order => order.CompletedAt ?? order.CreatedAt)
            .ThenBy(order => order.SalesOrderId)
            .ToListAsync(ct);

        if (orders.Count == 0)
        {
            return new PagedResult<CanonicalSalesOrderDto>(Array.Empty<CanonicalSalesOrderDto>(), 1, resolvedLimit, 0, nextCursor);
        }

        IReadOnlyDictionary<Guid, string> baseUomLookup = await LoadProductBaseUomsAsync(
            organizationId,
            orders.SelectMany(order => order.Lines).Select(line => line.ProductId),
            ct);

        List<CanonicalSalesOrderDto> items = orders
            .Select(order => MapToCanonicalSalesOrderDto(order, baseUomLookup))
            .ToList();

        return new PagedResult<CanonicalSalesOrderDto>(items, 1, resolvedLimit, items.Count, nextCursor);
    }

    private async Task<PagedResult<CanonicalSaleReturnDto>> GetReturnsSequencePageAsync(
        Guid organizationId,
        Guid[]? scopedBranchIds,
        Guid? branchIdFilter,
        DateTimeOffset? fromUtc,
        DateTimeOffset? toUtc,
        DateTimeOffset? updatedSinceUtc,
        long afterSeq,
        int resolvedLimit,
        CancellationToken ct)
    {
        long highWaterSeq = await GetHighWaterEventSequenceAsync(organizationId, ct);
        if (highWaterSeq <= afterSeq)
        {
            return new PagedResult<CanonicalSaleReturnDto>(
                Array.Empty<CanonicalSaleReturnDto>(),
                1,
                resolvedLimit,
                0,
                CanonicalOutboxCursor.ForSequence(afterSeq).Encode());
        }

        var (pageEvents, hasMoreEvents) = await QueryOutboxEventsPageAsync(
            organizationId,
            afterSeq,
            highWaterSeq,
            ReturnsEventTypes,
            scopedBranchIds,
            branchIdFilter,
            resolvedLimit,
            ct);

        long nextSeq = hasMoreEvents ? pageEvents[^1].EventSequence : highWaterSeq;
        string nextCursor = CanonicalOutboxCursor.ForSequence(nextSeq).Encode();

        if (pageEvents.Count == 0)
        {
            return new PagedResult<CanonicalSaleReturnDto>(Array.Empty<CanonicalSaleReturnDto>(), 1, resolvedLimit, 0, nextCursor);
        }

        var returnIds = new HashSet<Guid>();
        foreach (OutboxEvent outboxEvent in pageEvents)
        {
            ExtractReturnIdsFromPayload(outboxEvent.Payload, returnIds);
        }

        if (returnIds.Count == 0)
        {
            return new PagedResult<CanonicalSaleReturnDto>(Array.Empty<CanonicalSaleReturnDto>(), 1, resolvedLimit, 0, nextCursor);
        }

        Guid[] returnIdArray = returnIds.ToArray();

        IQueryable<SalesReturn> query = ApplyRelationalSplitQuery(
            BuildReturnsBaseQuery(organizationId, scopedBranchIds, branchIdFilter, fromUtc, toUtc, updatedSinceUtc)
                .Include(salesReturn => salesReturn.Lines.OrderBy(line => line.ReturnLineId))
                .Where(salesReturn => returnIdArray.Contains(salesReturn.ReturnId)));

        List<SalesReturn> salesReturns = await query
            .OrderBy(salesReturn => salesReturn.ReceivedAt)
            .ThenBy(salesReturn => salesReturn.ReturnId)
            .ToListAsync(ct);

        List<CanonicalSaleReturnDto> items = salesReturns
            .Select(MapToCanonicalSaleReturnDto)
            .ToList();

        return new PagedResult<CanonicalSaleReturnDto>(items, 1, resolvedLimit, items.Count, nextCursor);
    }

    private async Task<PagedResult<CanonicalProductDto>> GetProductsSequencePageAsync(
        Guid organizationId,
        DateTimeOffset? updatedSinceUtc,
        long afterSeq,
        int resolvedLimit,
        CancellationToken ct)
    {
        long highWaterSeq = await GetHighWaterEventSequenceAsync(organizationId, ct);
        if (highWaterSeq <= afterSeq)
        {
            return new PagedResult<CanonicalProductDto>(
                Array.Empty<CanonicalProductDto>(),
                1,
                resolvedLimit,
                0,
                CanonicalOutboxCursor.ForSequence(afterSeq).Encode());
        }

        var (pageEvents, hasMoreEvents) = await QueryOutboxEventsPageAsync(
            organizationId,
            afterSeq,
            highWaterSeq,
            ProductsEventTypes,
            scopedBranchIds: null,
            branchIdFilter: null,
            resolvedLimit,
            ct);

        long nextSeq = hasMoreEvents ? pageEvents[^1].EventSequence : highWaterSeq;
        string nextCursor = CanonicalOutboxCursor.ForSequence(nextSeq).Encode();

        if (pageEvents.Count == 0)
        {
            return new PagedResult<CanonicalProductDto>(Array.Empty<CanonicalProductDto>(), 1, resolvedLimit, 0, nextCursor);
        }

        var productIds = new HashSet<Guid>();
        foreach (OutboxEvent outboxEvent in pageEvents)
        {
            ExtractProductIdsFromPayload(outboxEvent.EventType, outboxEvent.Payload, productIds);
        }

        if (productIds.Count == 0)
        {
            return new PagedResult<CanonicalProductDto>(Array.Empty<CanonicalProductDto>(), 1, resolvedLimit, 0, nextCursor);
        }

        Guid[] productIdArray = productIds.ToArray();

        IQueryable<Product> query = ApplyRelationalSplitQuery(
            BuildProductsBaseQuery(organizationId, updatedSinceUtc)
                .Include(product => product.Category)
                .Include(product => product.Uoms.OrderBy(uom => uom.ProductUomId))
                .Where(product => productIdArray.Contains(product.ProductId)));

        List<Product> products = await query
            .OrderBy(product => product.UpdatedAt)
            .ThenBy(product => product.ProductId)
            .ToListAsync(ct);

        List<CanonicalProductDto> items = products
            .Select(MapToCanonicalProductDto)
            .ToList();

        return new PagedResult<CanonicalProductDto>(items, 1, resolvedLimit, items.Count, nextCursor);
    }

    private async Task<PagedResult<CanonicalInventoryItemDto>> GetInventorySequencePageAsync(
        Guid organizationId,
        Guid branchId,
        Guid? productIdFilter,
        DateTimeOffset? updatedSinceUtc,
        DateOnly organizationBusinessDate,
        long afterSeq,
        int resolvedLimit,
        CancellationToken ct)
    {
        long highWaterSeq = await GetHighWaterEventSequenceAsync(organizationId, ct);
        if (highWaterSeq <= afterSeq)
        {
            return new PagedResult<CanonicalInventoryItemDto>(
                Array.Empty<CanonicalInventoryItemDto>(),
                1,
                resolvedLimit,
                0,
                CanonicalOutboxCursor.ForSequence(afterSeq).Encode());
        }

        var (pageEvents, hasMoreEvents) = await QueryOutboxEventsPageAsync(
            organizationId,
            afterSeq,
            highWaterSeq,
            InventoryEventTypes,
            scopedBranchIds: null,
            branchIdFilter: branchId,
            resolvedLimit,
            ct);

        long nextSeq = hasMoreEvents ? pageEvents[^1].EventSequence : highWaterSeq;
        string nextCursor = CanonicalOutboxCursor.ForSequence(nextSeq).Encode();

        if (pageEvents.Count == 0)
        {
            return new PagedResult<CanonicalInventoryItemDto>(Array.Empty<CanonicalInventoryItemDto>(), 1, resolvedLimit, 0, nextCursor);
        }

        var pairTargets = new HashSet<(Guid ProductId, Guid LocationId)>();
        var productTargets = new HashSet<Guid>();
        var locationTargets = new HashSet<Guid>();
        var fallbackOrderIds = new HashSet<Guid>();
        var fallbackReturnIds = new HashSet<Guid>();
        var fallbackInventoryTxnIds = new HashSet<Guid>();

        foreach (OutboxEvent outboxEvent in pageEvents)
        {
            ExtractInventoryTargetsFromPayload(
                outboxEvent.EventType,
                outboxEvent.Payload,
                pairTargets,
                productTargets,
                locationTargets,
                fallbackOrderIds,
                fallbackReturnIds,
                fallbackInventoryTxnIds);
        }

        // If a sales.order.completed / sales.return.posted outbox payload carried only the document ID
        // without embedded lines, resolve affected ProductIds/DestinationLocationIds from the authoritative lines.
        if (fallbackOrderIds.Count > 0)
        {
            Guid[] orderIds = fallbackOrderIds.ToArray();
            List<Guid> orderProductIds = await _dbContext.SalesOrderLines
                .AsNoTracking()
                .Where(line => line.OrganizationId == organizationId && orderIds.Contains(line.SalesOrderId))
                .Select(line => line.ProductId)
                .Distinct()
                .ToListAsync(ct);

            foreach (Guid orderProductId in orderProductIds)
            {
                productTargets.Add(orderProductId);
            }
        }

        if (fallbackReturnIds.Count > 0)
        {
            Guid[] returnIds = fallbackReturnIds.ToArray();
            var returnLineTargets = await _dbContext.SalesReturnLines
                .AsNoTracking()
                .Where(line => line.OrganizationId == organizationId && line.BranchId == branchId && returnIds.Contains(line.ReturnId))
                .Select(line => new { line.ProductId, line.DestinationLocationId })
                .Distinct()
                .ToListAsync(ct);

            foreach (var target in returnLineTargets)
            {
                pairTargets.Add((target.ProductId, target.DestinationLocationId));
            }
        }

        if (fallbackInventoryTxnIds.Count > 0)
        {
            Guid[] txnIds = fallbackInventoryTxnIds.ToArray();
            var txnLineTargets = await _dbContext.InventoryTxnLines
                .AsNoTracking()
                .Where(line =>
                    line.OrganizationId == organizationId
                    && line.InventoryTxn.BranchId == branchId
                    && txnIds.Contains(line.InventoryTxnId))
                .Select(line => new { line.ProductId, line.LocationId })
                .Distinct()
                .ToListAsync(ct);

            foreach (var target in txnLineTargets)
            {
                pairTargets.Add((target.ProductId, target.LocationId));
            }
        }

        if (pairTargets.Count == 0 && productTargets.Count == 0 && locationTargets.Count == 0)
        {
            return new PagedResult<CanonicalInventoryItemDto>(Array.Empty<CanonicalInventoryItemDto>(), 1, resolvedLimit, 0, nextCursor);
        }

        Guid[] pairProductIds = pairTargets.Select(pair => pair.ProductId).Distinct().ToArray();
        Guid[] pairLocationIds = pairTargets.Select(pair => pair.LocationId).Distinct().ToArray();
        Guid[] standaloneProductIds = productTargets.ToArray();
        Guid[] standaloneLocationIds = locationTargets.ToArray();

        IQueryable<StockBalance> matchingBalancesQuery = BuildInventoryFilterQuery(
                organizationId,
                branchId,
                productIdFilter,
                updatedSinceUtc)
            .Where(balance =>
                (pairProductIds.Contains(balance.Batch.ProductId) && pairLocationIds.Contains(balance.LocationId))
                || standaloneProductIds.Contains(balance.Batch.ProductId)
                || standaloneLocationIds.Contains(balance.LocationId));

        var candidateKeys = await matchingBalancesQuery
            .Select(balance => new { balance.Batch.ProductId, balance.LocationId })
            .Distinct()
            .OrderBy(key => key.ProductId)
            .ThenBy(key => key.LocationId)
            .ToListAsync(ct);

        List<(Guid ProductId, Guid LocationId)> selectedPairs = candidateKeys
            .Where(key =>
                pairTargets.Contains((key.ProductId, key.LocationId))
                || productTargets.Contains(key.ProductId)
                || locationTargets.Contains(key.LocationId))
            .Select(key => (key.ProductId, key.LocationId))
            .ToList();

        if (selectedPairs.Count == 0)
        {
            return new PagedResult<CanonicalInventoryItemDto>(Array.Empty<CanonicalInventoryItemDto>(), 1, resolvedLimit, 0, nextCursor);
        }

        List<CanonicalInventoryItemDto> items = await HydrateInventoryItemsAsync(
            organizationId,
            branchId,
            selectedPairs,
            organizationBusinessDate,
            ct);

        return new PagedResult<CanonicalInventoryItemDto>(items, 1, resolvedLimit, items.Count, nextCursor);
    }

    // -------------------------------------------------------------------------
    // Shared Query & High-Water Helpers
    // -------------------------------------------------------------------------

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

    private IQueryable<SalesInvoice> BuildSalesBaseQuery(
        Guid organizationId,
        Guid[]? scopedBranchIds,
        Guid? branchIdFilter,
        DateTimeOffset? fromUtc,
        DateTimeOffset? toUtc,
        DateTimeOffset? updatedSinceUtc)
    {
        IQueryable<SalesInvoice> query = _dbContext.SalesInvoices
            .AsNoTracking()
            .Where(invoice =>
                invoice.OrganizationId == organizationId
                && invoice.Status == SalesInvoiceStatus.ISSUED);

        if (scopedBranchIds is not null)
        {
            query = query.Where(invoice => scopedBranchIds.Contains(invoice.BranchId));
        }

        if (branchIdFilter.HasValue)
        {
            query = query.Where(invoice => invoice.BranchId == branchIdFilter.Value);
        }

        if (fromUtc.HasValue)
        {
            query = query.Where(invoice => invoice.IssuedAt >= fromUtc.Value);
        }

        if (toUtc.HasValue)
        {
            query = query.Where(invoice => invoice.IssuedAt <= toUtc.Value);
        }

        if (updatedSinceUtc.HasValue)
        {
            query = query.Where(invoice => invoice.UpdatedAt >= updatedSinceUtc.Value);
        }

        return query;
    }

    private IQueryable<SalesOrder> BuildOrdersBaseQuery(
        Guid organizationId,
        Guid[]? scopedBranchIds,
        Guid? branchIdFilter,
        DateTimeOffset? fromUtc,
        DateTimeOffset? toUtc,
        DateTimeOffset? updatedSinceUtc)
    {
        IQueryable<SalesOrder> query = _dbContext.SalesOrders
            .AsNoTracking()
            .Where(order => order.OrganizationId == organizationId);

        if (scopedBranchIds is not null)
        {
            query = query.Where(order => scopedBranchIds.Contains(order.BranchId));
        }

        if (branchIdFilter.HasValue)
        {
            query = query.Where(order => order.BranchId == branchIdFilter.Value);
        }

        if (fromUtc.HasValue)
        {
            query = query.Where(order => (order.CompletedAt ?? order.CreatedAt) >= fromUtc.Value);
        }

        if (toUtc.HasValue)
        {
            query = query.Where(order => (order.CompletedAt ?? order.CreatedAt) <= toUtc.Value);
        }

        if (updatedSinceUtc.HasValue)
        {
            query = query.Where(order => (order.CompletedAt ?? order.CreatedAt) >= updatedSinceUtc.Value);
        }

        return query;
    }

    private IQueryable<SalesReturn> BuildReturnsBaseQuery(
        Guid organizationId,
        Guid[]? scopedBranchIds,
        Guid? branchIdFilter,
        DateTimeOffset? fromUtc,
        DateTimeOffset? toUtc,
        DateTimeOffset? updatedSinceUtc)
    {
        IQueryable<SalesReturn> query = _dbContext.SalesReturns
            .AsNoTracking()
            .Where(salesReturn =>
                salesReturn.OrganizationId == organizationId
                && salesReturn.Status == SalesReturnStatus.POSTED);

        if (scopedBranchIds is not null)
        {
            query = query.Where(salesReturn => scopedBranchIds.Contains(salesReturn.BranchId));
        }

        if (branchIdFilter.HasValue)
        {
            query = query.Where(salesReturn => salesReturn.BranchId == branchIdFilter.Value);
        }

        if (fromUtc.HasValue)
        {
            query = query.Where(salesReturn => salesReturn.ReceivedAt >= fromUtc.Value);
        }

        if (toUtc.HasValue)
        {
            query = query.Where(salesReturn => salesReturn.ReceivedAt <= toUtc.Value);
        }

        if (updatedSinceUtc.HasValue)
        {
            query = query.Where(salesReturn => salesReturn.ReceivedAt >= updatedSinceUtc.Value);
        }

        return query;
    }

    private IQueryable<Product> BuildProductsBaseQuery(Guid organizationId, DateTimeOffset? updatedSinceUtc)
    {
        IQueryable<Product> query = _dbContext.Products
            .AsNoTracking()
            .Where(product => product.OrganizationId == organizationId);

        if (updatedSinceUtc.HasValue)
        {
            query = query.Where(product => product.UpdatedAt >= updatedSinceUtc.Value);
        }

        return query;
    }

    private IQueryable<StockBalance> BuildInventoryFilterQuery(
        Guid organizationId,
        Guid branchId,
        Guid? productId,
        DateTimeOffset? updatedSinceUtc)
    {
        IQueryable<StockBalance> query = _dbContext.StockBalances
            .AsNoTracking()
            .Where(balance => balance.OrganizationId == organizationId && balance.Location.BranchId == branchId);

        if (productId.HasValue)
        {
            query = query.Where(balance => balance.Batch.ProductId == productId.Value);
        }

        if (updatedSinceUtc.HasValue)
        {
            query = query.Where(balance => balance.UpdatedAt >= updatedSinceUtc.Value);
        }

        return query;
    }

    private async Task<List<CanonicalInventoryItemDto>> HydrateInventoryItemsAsync(
        Guid organizationId,
        Guid branchId,
        IReadOnlyCollection<(Guid ProductId, Guid LocationId)> selectedPairs,
        DateOnly organizationBusinessDate,
        CancellationToken ct)
    {
        if (selectedPairs.Count == 0)
        {
            return new List<CanonicalInventoryItemDto>();
        }

        Guid[] pageProductIds = selectedPairs.Select(pair => pair.ProductId).Distinct().ToArray();
        Guid[] pageLocationIds = selectedPairs.Select(pair => pair.LocationId).Distinct().ToArray();
        HashSet<(Guid ProductId, Guid LocationId)> pairSet = selectedPairs.ToHashSet();

        // Hydrate ALL lots belonging to the selected (ProductId, LocationId) pairs (ignoring updatedSince)
        // so aggregate on-hand, availability, and weighted-average unit cost reflect every lot at that location.
        // Project only the needed scalar columns in a single flat query (no AsSplitQuery) to avoid
        // multi-statement RLS subqueries across 5 tables.
        var candidateRows = await _dbContext.StockBalances
            .AsNoTracking()
            .Where(balance =>
                balance.OrganizationId == organizationId
                && balance.Location.BranchId == branchId
                && pageProductIds.Contains(balance.Batch.ProductId)
                && pageLocationIds.Contains(balance.LocationId))
            .OrderBy(balance => balance.Batch.ProductId)
            .ThenBy(balance => balance.LocationId)
            .ThenBy(balance => balance.Batch.ExpiresOn)
            .ThenBy(balance => balance.BatchId)
            .Select(balance => new
            {
                balance.OrganizationId,
                BranchId = balance.Location.BranchId,
                ProductId = balance.Batch.ProductId,
                balance.LocationId,
                balance.Location.IsSellable,
                balance.Location.IsActive,
                balance.BatchId,
                balance.Batch.BatchNumber,
                balance.Batch.ManufacturedOn,
                balance.Batch.ExpiresOn,
                balance.Batch.QualityStatus,
                balance.OnHandQtyBase,
                balance.AverageUnitCost,
                balance.UpdatedAt,
                balance.Batch.Product.BaseUomCode
            })
            .ToListAsync(ct);

        Dictionary<Guid, decimal> reorderPointsByProductId = await _dbContext.ProductReorderRules
            .AsNoTracking()
            .Where(rule =>
                rule.OrganizationId == organizationId
                && rule.BranchId == branchId
                && rule.IsActive
                && pageProductIds.Contains(rule.ProductId))
            .Select(rule => new { rule.ProductId, rule.ReorderPointBase })
            .ToDictionaryAsync(rule => rule.ProductId, rule => rule.ReorderPointBase, ct);

        List<CanonicalInventoryItemDto> items = candidateRows
            .Where(row => pairSet.Contains((row.ProductId, row.LocationId)))
            .GroupBy(row => new { row.OrganizationId, row.BranchId, row.ProductId, row.LocationId })
            .Select(group =>
            {
                var firstRow = group.First();

                List<CanonicalInventoryLotDto> lots = group
                    .OrderBy(row => row.ExpiresOn)
                    .ThenBy(row => row.BatchId)
                    .Select(row =>
                    {
                        bool isBatchEligible = row.QualityStatus == BatchQualityStatus.AVAILABLE
                            && (!row.ExpiresOn.HasValue || row.ExpiresOn.Value > organizationBusinessDate);
                        bool isAvailable = row.IsSellable && row.IsActive && isBatchEligible;

                        return new CanonicalInventoryLotDto(
                            BatchId: row.BatchId,
                            BatchNumber: row.BatchNumber,
                            QuantityOnHandBase: row.OnHandQtyBase,
                            AvailableQuantityBase: isAvailable ? row.OnHandQtyBase : 0m,
                            ManufacturedOn: row.ManufacturedOn,
                            ExpiresOn: row.ExpiresOn,
                            QualityStatus: row.QualityStatus.ToString());
                    })
                    .ToList();

                decimal totalOnHand = lots.Sum(lot => lot.QuantityOnHandBase);
                decimal totalAvailable = lots.Sum(lot => lot.AvailableQuantityBase);

                decimal averageUnitCostBase = totalOnHand > 0m
                    ? Math.Round(
                        group.Sum(row => row.OnHandQtyBase * row.AverageUnitCost) / totalOnHand,
                        4,
                        MidpointRounding.AwayFromZero)
                    : 0m;

                decimal? reorderPointBase = reorderPointsByProductId.TryGetValue(group.Key.ProductId, out decimal rulePoint)
                    ? rulePoint
                    : null;

                return new CanonicalInventoryItemDto(
                    OrganizationId: group.Key.OrganizationId,
                    BranchId: group.Key.BranchId,
                    ProductId: group.Key.ProductId,
                    LocationId: group.Key.LocationId,
                    BaseUomCode: firstRow.BaseUomCode,
                    QuantityOnHandBase: totalOnHand,
                    AvailableQuantityBase: totalAvailable,
                    AverageUnitCostBase: averageUnitCostBase,
                    ReorderPointBase: reorderPointBase,
                    Lots: lots,
                    UpdatedAt: group.Max(row => row.UpdatedAt));
            })
            .OrderBy(item => item.ProductId)
            .ThenBy(item => item.LocationId)
            .ToList();

        return items;
    }

    private async Task<IReadOnlyDictionary<Guid, string>> LoadProductBaseUomsAsync(
        Guid organizationId,
        IEnumerable<Guid> productIds,
        CancellationToken ct)
    {
        Guid[] distinctProductIds = productIds.Distinct().ToArray();
        if (distinctProductIds.Length == 0)
        {
            return new Dictionary<Guid, string>();
        }

        // Historical documents intentionally omit IsActive filters so deactivated products retain their BaseUomCode.
        return await _dbContext.Products
            .AsNoTracking()
            .Where(product => product.OrganizationId == organizationId && distinctProductIds.Contains(product.ProductId))
            .Select(product => new { product.ProductId, product.BaseUomCode })
            .ToDictionaryAsync(product => product.ProductId, product => product.BaseUomCode, ct);
    }

    private IQueryable<TEntity> ApplyRelationalSplitQuery<TEntity>(IQueryable<TEntity> query)
        where TEntity : class
        => _dbContext.Database.IsRelational() ? query.AsSplitQuery() : query;

    // -------------------------------------------------------------------------
    // DTO Projections
    // -------------------------------------------------------------------------

    private static CanonicalSaleDto MapToCanonicalSaleDto(
        SalesInvoice invoice,
        IReadOnlyDictionary<Guid, string> baseUomLookup)
    {
        List<CanonicalSaleLineDto> lines = invoice.Lines
            .OrderBy(line => line.InvoiceLineId)
            .Select(line =>
            {
                decimal unitPriceBase = line.ConversionSnapshot > 0m
                    ? Math.Round(line.UnitPriceSnapshot / line.ConversionSnapshot, 4, MidpointRounding.AwayFromZero)
                    : 0m;

                return new CanonicalSaleLineDto(
                    InvoiceLineId: line.InvoiceLineId,
                    ProductId: line.ProductId,
                    BaseUomCode: baseUomLookup.GetValueOrDefault(line.ProductId, string.Empty),
                    EnteredUomId: line.ProductUomId,
                    EnteredQty: line.EnteredQty,
                    ConversionSnapshot: line.ConversionSnapshot,
                    QuantityBase: line.QuantityBase,
                    UnitPriceEntered: line.UnitPriceSnapshot,
                    UnitPriceBase: unitPriceBase,
                    DiscountAmount: line.DiscountAmount,
                    TaxRateSnapshot: line.TaxRateSnapshot,
                    TaxAmount: line.TaxAmount,
                    NetAmount: line.NetAmount,
                    LineTotal: line.LineTotal,
                    UnitCostBaseSnapshot: line.UnitCostSnapshot);
            })
            .ToList();

        return new CanonicalSaleDto(
            OrganizationId: invoice.OrganizationId,
            InvoiceId: invoice.InvoiceId,
            OrderId: invoice.SalesOrderId,
            BranchId: invoice.BranchId,
            InvoiceNo: invoice.InvoiceNo,
            Status: invoice.Status,
            PaymentStatus: invoice.PaymentStatus,
            CurrencyCode: invoice.CurrencyCode,
            Subtotal: invoice.Subtotal,
            DiscountTotal: invoice.DiscountTotal,
            TaxTotal: invoice.TaxTotal,
            GrandTotal: invoice.GrandTotal,
            PaidAmount: invoice.PaidAmount,
            RefundedAmount: invoice.RefundedAmount,
            IssuedAt: invoice.IssuedAt,
            UpdatedAt: invoice.UpdatedAt,
            Lines: lines);
    }

    private static CanonicalSalesOrderDto MapToCanonicalSalesOrderDto(
        SalesOrder order,
        IReadOnlyDictionary<Guid, string> baseUomLookup)
    {
        List<CanonicalSalesOrderLineDto> lines = order.Lines
            .OrderBy(line => line.OrderLineId)
            .Select(line => new CanonicalSalesOrderLineDto(
                OrderLineId: line.OrderLineId,
                ProductId: line.ProductId,
                BaseUomCode: baseUomLookup.GetValueOrDefault(line.ProductId, string.Empty),
                ProductUomId: line.ProductUomId,
                EnteredQty: line.EnteredQty,
                ConversionSnapshot: line.ConversionSnapshot,
                QuantityBase: line.QuantityBase,
                UnitPriceSnapshot: line.UnitPriceSnapshot,
                DiscountAmount: line.DiscountAmount,
                TaxRateSnapshot: line.TaxRateSnapshot,
                TaxAmountSnapshot: line.TaxAmountSnapshot,
                LineTotal: line.LineTotal))
            .ToList();

        return new CanonicalSalesOrderDto(
            OrganizationId: order.OrganizationId,
            OrderId: order.SalesOrderId,
            BranchId: order.BranchId,
            OrderNo: order.OrderNo,
            Channel: order.Channel,
            OrderStatus: order.OrderStatus,
            CurrencyCode: order.CurrencyCode,
            CreatedAt: order.CreatedAt,
            CompletedAt: order.CompletedAt,
            Lines: lines);
    }

    private static CanonicalSaleReturnDto MapToCanonicalSaleReturnDto(SalesReturn salesReturn)
    {
        List<CanonicalSaleReturnLineDto> lines = salesReturn.Lines
            .OrderBy(line => line.ReturnLineId)
            .Select(line => new CanonicalSaleReturnLineDto(
                ReturnLineId: line.ReturnLineId,
                InvoiceLineId: line.InvoiceLineId,
                ProductId: line.ProductId,
                BatchId: line.BatchId,
                DestinationLocationId: line.DestinationLocationId,
                QuantityBase: line.QuantityBase,
                RefundAmount: line.RefundAmount,
                Disposition: line.Disposition))
            .ToList();

        return new CanonicalSaleReturnDto(
            OrganizationId: salesReturn.OrganizationId,
            ReturnId: salesReturn.ReturnId,
            BranchId: salesReturn.BranchId,
            InvoiceId: salesReturn.InvoiceId,
            ReturnNo: salesReturn.ReturnNo,
            Status: salesReturn.Status,
            ReasonCode: salesReturn.ReasonCode,
            RefundAmount: salesReturn.RefundAmount,
            RefundStatus: salesReturn.RefundStatus,
            ReceivedAt: salesReturn.ReceivedAt,
            UpdatedAt: salesReturn.ReceivedAt,
            Lines: lines);
    }

    private static CanonicalProductDto MapToCanonicalProductDto(Product product) =>
        new(
            OrganizationId: product.OrganizationId,
            Id: product.ProductId,
            Sku: product.Sku,
            Barcode: product.Barcode,
            Name: product.Name,
            CategoryId: product.CategoryId,
            CategoryName: product.Category?.Name ?? string.Empty,
            BaseUomCode: product.BaseUomCode,
            TaxRate: product.TaxRate,
            LotTrackingRequired: product.LotTrackingRequired,
            IsActive: product.IsActive,
            SupportedConversions: product.Uoms
                .OrderBy(uom => uom.ProductUomId)
                .Select(uom => new CanonicalUomConversionDto(
                    ProductUomId: uom.ProductUomId,
                    UomCode: uom.UomCode,
                    DisplayName: uom.DisplayName,
                    ConversionToBase: uom.ConversionToBase,
                    SaleUnitPrice: uom.SaleUnitPrice,
                    IsBase: uom.IsBase,
                    IsSellable: uom.IsSellable,
                    IsPurchasable: uom.IsPurchasable,
                    IsActive: uom.IsActive))
                .ToList(),
            UpdatedAt: product.UpdatedAt);

    // -------------------------------------------------------------------------
    // Input, Cursor & JSON Payload Helpers
    // -------------------------------------------------------------------------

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

    private static CanonicalOutboxCursor? ResolveStage2Cursor(CanonicalStage2FeedFilter filter)
    {
        if (filter.DecodedCursor is not null)
        {
            return filter.DecodedCursor;
        }

        if (string.IsNullOrWhiteSpace(filter.Cursor))
        {
            return null;
        }

        if (!CanonicalOutboxCursor.TryDecode(filter.Cursor, out CanonicalOutboxCursor? decoded))
        {
            throw new ArgumentException("Invalid canonical cursor.", nameof(filter));
        }

        return decoded;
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

    private static void ValidateCompositeIdKeysetCursor(CanonicalOutboxCursor? decodedCursor)
    {
        if (decodedCursor is null)
        {
            return;
        }

        if (!decodedCursor.IsKeyset
            || decodedCursor.Timestamp.HasValue
            || !decodedCursor.PrimaryId.HasValue
            || decodedCursor.PrimaryId.Value == Guid.Empty
            || !decodedCursor.SecondaryId.HasValue
            || decodedCursor.SecondaryId.Value == Guid.Empty
            || !decodedCursor.HighWaterEventSeq.HasValue)
        {
            throw new ArgumentException(
                "Cursor keyset coordinates do not match an inventory (product_id, location_id) feed.",
                nameof(decodedCursor));
        }
    }

    private static void ExtractSalesIdsFromPayload(
        string eventType,
        string payload,
        HashSet<Guid> invoiceIds,
        HashSet<Guid> salesOrderIds)
    {
        if (!TryParseRootObject(payload, out JsonDocument? document, out JsonElement root))
        {
            return;
        }

        using (document)
        {
            bool foundAny = false;
            foreach (JsonElement candidate in EnumerateCandidateObjects(root))
            {
                if (TryGetGuidProperty(candidate, out Guid invoiceId, "invoice_id", "invoiceId"))
                {
                    invoiceIds.Add(invoiceId);
                    foundAny = true;
                }

                if (TryGetGuidProperty(candidate, out Guid orderId, "sales_order_id", "salesOrderId", "order_id", "orderId"))
                {
                    salesOrderIds.Add(orderId);
                    foundAny = true;
                }
            }

            if (!foundAny && TryGetGuidProperty(root, out Guid fallbackId, "id"))
            {
                if (string.Equals(eventType, "sales.order.completed", StringComparison.Ordinal))
                {
                    salesOrderIds.Add(fallbackId);
                }
                else if (eventType.StartsWith("sales.invoice.", StringComparison.Ordinal))
                {
                    invoiceIds.Add(fallbackId);
                }
            }
        }
    }

    private static void ExtractOrderIdsFromPayload(string payload, HashSet<Guid> orderIds)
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
                if (TryGetGuidProperty(candidate, out Guid orderId, "sales_order_id", "salesOrderId", "order_id", "orderId"))
                {
                    orderIds.Add(orderId);
                    foundSpecific = true;
                }
            }

            if (!foundSpecific && TryGetGuidProperty(root, out Guid fallbackId, "id"))
            {
                orderIds.Add(fallbackId);
            }
        }
    }

    private static void ExtractReturnIdsFromPayload(string payload, HashSet<Guid> returnIds)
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
                if (TryGetGuidProperty(candidate, out Guid returnId, "return_id", "returnId", "sales_return_id", "salesReturnId"))
                {
                    returnIds.Add(returnId);
                    foundSpecific = true;
                }
            }

            if (!foundSpecific && TryGetGuidProperty(root, out Guid fallbackId, "id"))
            {
                returnIds.Add(fallbackId);
            }
        }
    }

    private static void ExtractProductIdsFromPayload(string eventType, string payload, HashSet<Guid> productIds)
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
                if (TryGetGuidProperty(candidate, out Guid productId, "product_id", "productId"))
                {
                    productIds.Add(productId);
                    foundSpecific = true;
                }
            }

            // Only treat generic "id" as ProductId for product events (UOM events carry ProductUomId as "id").
            if (!foundSpecific
                && eventType.StartsWith("catalog.product.", StringComparison.Ordinal)
                && TryGetGuidProperty(root, out Guid fallbackId, "id"))
            {
                productIds.Add(fallbackId);
            }
        }
    }

    private static void ExtractInventoryTargetsFromPayload(
        string eventType,
        string payload,
        HashSet<(Guid ProductId, Guid LocationId)> pairTargets,
        HashSet<Guid> productTargets,
        HashSet<Guid> locationTargets,
        HashSet<Guid> fallbackOrderIds,
        HashSet<Guid> fallbackReturnIds,
        HashSet<Guid> fallbackInventoryTxnIds)
    {
        if (!TryParseRootObject(payload, out JsonDocument? document, out JsonElement root))
        {
            return;
        }

        using (document)
        {
            bool extractedAnyTarget = false;

            foreach (JsonElement candidate in EnumerateCandidateObjects(root))
            {
                bool hasProduct = TryGetGuidProperty(candidate, out Guid productId, "product_id", "productId");
                bool hasLocation = TryGetGuidProperty(
                    candidate,
                    out Guid locationId,
                    "location_id",
                    "locationId",
                    "destination_location_id",
                    "destinationLocationId",
                    "source_location_id",
                    "sourceLocationId");

                if (hasProduct && hasLocation)
                {
                    pairTargets.Add((productId, locationId));
                    extractedAnyTarget = true;
                }
                else if (hasProduct)
                {
                    productTargets.Add(productId);
                    extractedAnyTarget = true;
                }
                else if (hasLocation)
                {
                    locationTargets.Add(locationId);
                    extractedAnyTarget = true;
                }

                if (TryGetPropertyIgnoreCase(candidate, out JsonElement productIdsArray, "product_ids", "productIds")
                    && productIdsArray.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement item in productIdsArray.EnumerateArray())
                    {
                        if (item.ValueKind == JsonValueKind.String
                            && Guid.TryParse(item.GetString(), out Guid arrayProductId)
                            && arrayProductId != Guid.Empty)
                        {
                            productTargets.Add(arrayProductId);
                            extractedAnyTarget = true;
                        }
                    }
                }
            }

            if (!extractedAnyTarget)
            {
                if (string.Equals(eventType, "sales.order.completed", StringComparison.Ordinal)
                    && TryGetGuidProperty(root, out Guid orderId, "sales_order_id", "salesOrderId", "order_id", "orderId", "id"))
                {
                    fallbackOrderIds.Add(orderId);
                }
                else if (string.Equals(eventType, "sales.return.posted", StringComparison.Ordinal)
                    && TryGetGuidProperty(root, out Guid returnId, "return_id", "returnId", "sales_return_id", "salesReturnId", "id"))
                {
                    fallbackReturnIds.Add(returnId);
                }
                else if (string.Equals(eventType, "inventory.adjustment.posted", StringComparison.Ordinal)
                    && TryGetGuidProperty(root, out Guid inventoryTxnId, "inventory_txn_id", "inventoryTxnId", "id"))
                {
                    fallbackInventoryTxnIds.Add(inventoryTxnId);
                }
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
}

using PharmacyERP.Application.Features.Integration.Services.Implementations;

namespace PharmacyERP.Application.Features.Sales.Services.Implementations;

/// <summary>
/// Atomically completes a <see cref="SalesOrderStatus.DRAFT"/> POS sales order in <see cref="ErpRuntimeMode.BranchLocal"/>
/// mode with pessimistic <c>FOR UPDATE</c> order &amp; stock locking, FEFO allocation, base-UOM ledger posting
/// (<c>DRAFT -> SaveChanges -> Post</c> for PostgreSQL immutability trigger safety), invoice issuance,
/// cash payment settlement, and 3-attempt transient concurrency retry.
/// </summary>
public sealed class SalesCheckoutService : ISalesCheckoutService
{
    private const string IdempotencyScope = "sales.orders.complete";
    private const string OutboxTopic = "sales.order.completed";
    private const string AuditAction = "COMPLETE";
    private const int MaxConcurrencyRetryAttempts = 3;

    private readonly ISalesCheckoutRepository _checkoutRepo;
    private readonly IFefoAllocationService _fefoService;
    private readonly IOrganizationRepository _organizationRepo;
    private readonly IProductUomRepository _productUomRepo;
    private readonly IInventoryTxnRepository _inventoryTxnRepo;
    private readonly IInventoryBatchRepository _inventoryBatchRepo;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUser _currentUser;
    private readonly IRuntimeModeProvider _runtimeMode;
    private readonly IDateTimeProvider _dateTimeProvider;
    private readonly IIdempotencyService _idempotency;
    private readonly IOutboxService _outbox;
    private readonly IAuditLogger _auditLogger;
    private readonly ISyncOutboxWriter _syncOutboxWriter;
    private readonly IBranchRepository? _branchRepo;
    private readonly IProductRepository? _productRepo;

    public SalesCheckoutService(
        ISalesCheckoutRepository checkoutRepo,
        IFefoAllocationService fefoService,
        IOrganizationRepository organizationRepo,
        IProductUomRepository productUomRepo,
        IInventoryTxnRepository inventoryTxnRepo,
        IInventoryBatchRepository inventoryBatchRepo,
        IUnitOfWork unitOfWork,
        ITenantContext tenantContext,
        ICurrentUser currentUser,
        IRuntimeModeProvider runtimeMode,
        IDateTimeProvider dateTimeProvider,
        IIdempotencyService idempotency,
        IOutboxService outbox,
        IAuditLogger auditLogger,
        ISyncOutboxWriter syncOutboxWriter,
        IBranchRepository? branchRepo = null,
        IProductRepository? productRepo = null)
    {
        ArgumentNullException.ThrowIfNull(checkoutRepo);
        ArgumentNullException.ThrowIfNull(fefoService);
        ArgumentNullException.ThrowIfNull(organizationRepo);
        ArgumentNullException.ThrowIfNull(productUomRepo);
        ArgumentNullException.ThrowIfNull(inventoryTxnRepo);
        ArgumentNullException.ThrowIfNull(inventoryBatchRepo);
        ArgumentNullException.ThrowIfNull(unitOfWork);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(currentUser);
        ArgumentNullException.ThrowIfNull(runtimeMode);
        ArgumentNullException.ThrowIfNull(dateTimeProvider);
        ArgumentNullException.ThrowIfNull(idempotency);
        ArgumentNullException.ThrowIfNull(outbox);
        ArgumentNullException.ThrowIfNull(auditLogger);
        ArgumentNullException.ThrowIfNull(syncOutboxWriter);

        _checkoutRepo = checkoutRepo;
        _fefoService = fefoService;
        _organizationRepo = organizationRepo;
        _productUomRepo = productUomRepo;
        _inventoryTxnRepo = inventoryTxnRepo;
        _inventoryBatchRepo = inventoryBatchRepo;
        _unitOfWork = unitOfWork;
        _tenantContext = tenantContext;
        _currentUser = currentUser;
        _runtimeMode = runtimeMode;
        _dateTimeProvider = dateTimeProvider;
        _idempotency = idempotency;
        _outbox = outbox;
        _auditLogger = auditLogger;
        _syncOutboxWriter = syncOutboxWriter;
        _branchRepo = branchRepo;
        _productRepo = productRepo;
    }

    /// <inheritdoc />
    public async Task<Result<CompleteSalesOrderResultDto>> CompleteOrderAsync(
        Guid salesOrderId,
        CompleteSalesOrderRequest request,
        CancellationToken ct = default)
    {
        // 1. Pre-transaction request validation.
        var validationErrors = SalesCheckoutValidators.ValidateComplete(request);
        if (validationErrors.Count > 0)
        {
            return Result<CompleteSalesOrderResultDto>.Failure(
                ErrorCode.VALIDATION_ERROR,
                ErrorMessages.ValidationError,
                validationErrors);
        }

        // 2. POS checkout mutations are strictly BranchLocal-only.
        if (_runtimeMode.CurrentMode != ErpRuntimeMode.BranchLocal)
        {
            return Result<CompleteSalesOrderResultDto>.Failure(
                ErrorCode.NOT_FOUND,
                ErrorMessages.NotFound);
        }

        // 3. Require bound tenant context and authenticated employee actor.
        if (!_tenantContext.OrganizationId.HasValue || _tenantContext.OrganizationId.Value == Guid.Empty
            || !_currentUser.EmployeeId.HasValue || _currentUser.EmployeeId.Value == Guid.Empty)
        {
            return Result<CompleteSalesOrderResultDto>.Failure(
                ErrorCode.UNAUTHORIZED,
                ErrorMessages.Unauthorized);
        }

        // 4. Enforce POS checkout RBAC: Cashier, Pharmacist, or Admin only.
        if (!string.Equals(_currentUser.Role, UserRole.Cashier.ToString(), StringComparison.Ordinal)
            && !string.Equals(_currentUser.Role, UserRole.Pharmacist.ToString(), StringComparison.Ordinal)
            && !string.Equals(_currentUser.Role, UserRole.Admin.ToString(), StringComparison.Ordinal))
        {
            return Result<CompleteSalesOrderResultDto>.Failure(
                ErrorCode.FORBIDDEN,
                ErrorMessages.Forbidden);
        }

        // 5. Reject empty route identifiers before opening a transaction.
        if (salesOrderId == Guid.Empty)
        {
            return Result<CompleteSalesOrderResultDto>.Failure(
                ErrorCode.NOT_FOUND,
                ErrorMessages.NotFound);
        }

        Guid organizationId = _tenantContext.OrganizationId.Value;
        Guid employeeId = _currentUser.EmployeeId.Value;
        string idempotencyKey = request.IdempotencyKey!.Trim();
        string? normalizedNote = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
        var normalizedRequest = request with { IdempotencyKey = idempotencyKey };
        var idempotencyPayload = new { SalesOrderId = salesOrderId, Request = normalizedRequest };

        // Retry loop recovers cleanly from optimistic row_version concurrency or PostgreSQL
        // serialization/deadlock errors (40001 / 40P01) by rolling back and re-reading fresh locks.
        for (int attempt = 1; ; attempt++)
        {
            await _unitOfWork.BeginTransactionAsync(ct);

            try
            {
                // 6. Lock target SALES_ORDER with FOR UPDATE inside the tenant-bound transaction.
                var order = await _checkoutRepo.GetOrderForCheckoutUpdateAsync(organizationId, salesOrderId, ct);
                if (order is null)
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return Result<CompleteSalesOrderResultDto>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
                }

                // 7. Enforce branch scope and BranchLocal enrolled-branch boundary against the locked order's branch.
                if (!_currentUser.CanAccessBranch(order.BranchId))
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return Result<CompleteSalesOrderResultDto>.Failure(ErrorCode.FORBIDDEN_BRANCH, ErrorMessages.ForbiddenBranch);
                }

                if (_runtimeMode.CurrentMode == ErpRuntimeMode.BranchLocal
                    && (!_runtimeMode.EnrolledBranchId.HasValue || order.BranchId != _runtimeMode.EnrolledBranchId.Value))
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return Result<CompleteSalesOrderResultDto>.Failure(ErrorCode.FORBIDDEN_BRANCH, ErrorMessages.ForbiddenBranch);
                }

                // 8. Check idempotency inside the transaction (scoping payload_hash by salesOrderId + trimmed IdempotencyKey).
                try
                {
                    var idempotencyResult = await _idempotency.CheckAsync<object, CompleteSalesOrderResultDto>(
                        IdempotencyScope,
                        idempotencyKey,
                        order.BranchId,
                        idempotencyPayload,
                        ct);

                    if (idempotencyResult.IsReplay && idempotencyResult.ReplayedResponse is not null)
                    {
                        await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                        return Result<CompleteSalesOrderResultDto>.Success(idempotencyResult.ReplayedResponse);
                    }
                }
                catch (IntegrationDomainException exception) when (string.Equals(exception.Message, "IDEMPOTENCY_MISMATCH", StringComparison.OrdinalIgnoreCase))
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return Result<CompleteSalesOrderResultDto>.Failure(ErrorCode.IDEMPOTENCY_MISMATCH, ErrorMessages.IdempotencyMismatch);
                }

                // 9. Validate order state, lines, organization currency, and authoritative totals.
                if (order.OrderStatus != SalesOrderStatus.DRAFT)
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return Result<CompleteSalesOrderResultDto>.Failure(
                        ErrorCode.INVALID_STATE_TRANSITION,
                        ErrorMessages.InvalidStateTransition);
                }

                if (order.Lines.Count == 0)
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return Result<CompleteSalesOrderResultDto>.Failure(
                        ErrorCode.VALIDATION_ERROR,
                        ErrorMessages.ValidationError,
                        [new ApiErrorDetailDto("lines", "Sales order must contain at least one line.")]);
                }

                var organization = await _organizationRepo.GetByIdAsync(organizationId, ct);
                if (organization is null)
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return Result<CompleteSalesOrderResultDto>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
                }

                if (!string.Equals(order.CurrencyCode.Trim(), organization.BaseCurrency.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return Result<CompleteSalesOrderResultDto>.Failure(
                        ErrorCode.VALIDATION_ERROR,
                        ErrorMessages.ValidationError,
                        [new ApiErrorDetailDto("currency_code", "Sales order currency code must match the organization base currency.")]);
                }

                var orderedOrderLines = order.Lines
                    .OrderBy(line => line.OrderLineId)
                    .ToList();

                var computedLineFinancials = new List<(SalesOrderLine OrderLine, decimal NetAmount, decimal TaxAmount, decimal LineTotal)>(orderedOrderLines.Count);
                decimal subtotalAccumulator = 0m;
                decimal discountTotalAccumulator = 0m;
                decimal taxTotalAccumulator = 0m;
                decimal grandTotalAccumulator = 0m;

                foreach (var orderLine in orderedOrderLines)
                {
                    // Recompute authoritative line financials strictly from persisted order snapshots (2dp AwayFromZero).
                    decimal netAmount = Math.Round(orderLine.EnteredQty * orderLine.UnitPriceSnapshot - orderLine.DiscountAmount, 2, MidpointRounding.AwayFromZero);
                    decimal taxAmount = Math.Round(netAmount * orderLine.TaxRateSnapshot, 2, MidpointRounding.AwayFromZero);
                    decimal lineTotal = netAmount + taxAmount;

                    computedLineFinancials.Add((orderLine, netAmount, taxAmount, lineTotal));
                    subtotalAccumulator += netAmount;
                    discountTotalAccumulator += orderLine.DiscountAmount;
                    taxTotalAccumulator += taxAmount;
                    grandTotalAccumulator += lineTotal;
                }

                decimal subtotal = Math.Round(subtotalAccumulator, 2, MidpointRounding.AwayFromZero);
                decimal discountTotal = Math.Round(discountTotalAccumulator, 2, MidpointRounding.AwayFromZero);
                decimal taxTotal = Math.Round(taxTotalAccumulator, 2, MidpointRounding.AwayFromZero);
                decimal grandTotal = Math.Round(grandTotalAccumulator, 2, MidpointRounding.AwayFromZero);

                if (grandTotal <= 0m)
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return Result<CompleteSalesOrderResultDto>.Failure(
                        ErrorCode.VALIDATION_ERROR,
                        ErrorMessages.ValidationError,
                        [new ApiErrorDetailDto("cash_tendered_amount", "Sales order grand_total must be greater than zero.")]);
                }

                if (request.CashTenderedAmount < grandTotal)
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return Result<CompleteSalesOrderResultDto>.Failure(
                        ErrorCode.VALIDATION_ERROR,
                        ErrorMessages.ValidationError,
                        [new ApiErrorDetailDto("cash_tendered_amount", "CashTenderedAmount cannot be less than grand_total.")]);
                }

                decimal changeAmount = Math.Round(request.CashTenderedAmount - grandTotal, 2, MidpointRounding.AwayFromZero);

                // Re-validate active branch, active products, and active + sellable ordered UOMs before FEFO deduction (GA-022).
                if (_branchRepo is not null)
                {
                    var branch = await _branchRepo.GetByIdReadOnlyAsync(organizationId, order.BranchId, ct);
                    if (branch is null || !branch.IsActive)
                    {
                        await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                        return Result<CompleteSalesOrderResultDto>.Failure(
                            ErrorCode.VALIDATION_ERROR,
                            ErrorMessages.ValidationError,
                            [new ApiErrorDetailDto("branch_id", "Branch must be active to complete checkout.")]);
                    }
                }

                var distinctProductIds = orderedOrderLines
                    .Select(line => line.ProductId)
                    .Distinct()
                    .ToArray();

                if (_productRepo is not null)
                {
                    var productsById = (await _productRepo.GetByIdsAsync(organizationId, distinctProductIds, ct))
                        .ToDictionary(product => product.ProductId);
                    var distinctOrderedUomIds = orderedOrderLines
                        .Select(line => line.ProductUomId)
                        .Distinct()
                        .ToArray();
                    var orderedUomsById = (await _productUomRepo.GetByIdsAsync(organizationId, distinctOrderedUomIds, ct))
                        .ToDictionary(uom => uom.ProductUomId);

                    var catalogErrors = new List<ApiErrorDetailDto>();
                    for (int lineIdx = 0; lineIdx < orderedOrderLines.Count; lineIdx++)
                    {
                        var orderLine = orderedOrderLines[lineIdx];
                        string prefix = $"lines[{lineIdx}]";
                        if (!productsById.TryGetValue(orderLine.ProductId, out var product) || !product.IsActive)
                        {
                            catalogErrors.Add(new ApiErrorDetailDto($"{prefix}.product_id", "Product must be active at checkout time."));
                        }

                        if (!orderedUomsById.TryGetValue(orderLine.ProductUomId, out var orderedUom)
                            || orderedUom.ProductId != orderLine.ProductId
                            || !orderedUom.IsActive
                            || !orderedUom.IsSellable)
                        {
                            catalogErrors.Add(new ApiErrorDetailDto($"{prefix}.product_uom_id", "Ordered product UOM must remain active and sellable at checkout time."));
                        }
                    }

                    if (catalogErrors.Count > 0)
                    {
                        await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                        return Result<CompleteSalesOrderResultDto>.Failure(
                            ErrorCode.VALIDATION_ERROR,
                            ErrorMessages.ValidationError,
                            catalogErrors);
                    }
                }

                // 10. Capture immutable before-state snapshot while the order is still DRAFT for audit fidelity.
                var beforeOrderSnapshot = CreateBeforeOrderSnapshot(order, orderedOrderLines);

                // 11. Plan FEFO stock allocation across all order lines using the organization's business date.
                var demands = orderedOrderLines
                    .Select((line, index) => new FefoLineDemand(line.OrderLineId, index, line.ProductId, line.QuantityBase))
                    .ToList();

                var fefoResult = await _fefoService.AllocateAsync(
                    organizationId,
                    order.BranchId,
                    organization.TimeZoneId,
                    demands,
                    ct);

                if (!fefoResult.IsSuccess || fefoResult.Value is null)
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return Result<CompleteSalesOrderResultDto>.Failure(
                        fefoResult.ErrorCode ?? ErrorCode.OUT_OF_STOCK,
                        fefoResult.ErrorMessage ?? ErrorMessages.OutOfStock,
                        fefoResult.ErrorDetails);
                }

                // 12. Resolve active base UOMs (ledger lines normalize to base UOM with conversion_snapshot = 1)
                //     and batch metadata (required for BranchLocal-to-Cloud sync parity).
                var activeBaseUoms = await _productUomRepo.GetActiveBaseUomsByProductIdsAsync(
                    organizationId,
                    distinctProductIds,
                    ct);

                var baseUomIdByProductId = (activeBaseUoms ?? Array.Empty<ProductUom>())
                    .Where(uom => uom.IsBase && uom.IsActive && uom.ConversionToBase == 1m)
                    .GroupBy(uom => uom.ProductId)
                    .ToDictionary(group => group.Key, group => group.First().ProductUomId);

                foreach (var productId in distinctProductIds)
                {
                    if (!baseUomIdByProductId.ContainsKey(productId))
                    {
                        await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                        return Result<CompleteSalesOrderResultDto>.Failure(
                            ErrorCode.CONFLICT,
                            ErrorMessages.InvalidBaseUomInvariant);
                    }
                }

                var slices = fefoResult.Value.Slices;
                var distinctBatchIds = slices
                    .Select(slice => slice.BatchId)
                    .Distinct()
                    .ToArray();

                IReadOnlyDictionary<Guid, InventoryBatch> batchesById = distinctBatchIds.Length > 0
                    ? await _inventoryBatchRepo.GetByIdsAsync(organizationId, distinctBatchIds, ct) ?? new Dictionary<Guid, InventoryBatch>()
                    : new Dictionary<Guid, InventoryBatch>();

                // 13. Apply stock deductions and construct DRAFT SALE_ISSUE ledger lines.
                var now = _dateTimeProvider.UtcNow;
                string documentSuffix = Guid.NewGuid().ToString("N")[..12].ToUpperInvariant();
                string invoiceNo = $"INV-{now:yyyyMMddHHmmss}-{documentSuffix}";
                string saleTxnNo = $"SAL-{now:yyyyMMddHHmmss}-{documentSuffix}";

                var saleIssueTxn = InventoryTxn.CreateDraft(
                    organizationId: organizationId,
                    branchId: order.BranchId,
                    transactionNo: saleTxnNo,
                    transactionType: InventoryTransactionType.SALE_ISSUE,
                    idempotencyKey: idempotencyKey,
                    createdByEmployeeId: employeeId,
                    now: now,
                    reasonCode: null,
                    note: normalizedNote,
                    reversesInventoryTxnId: null,
                    salesOrderId: order.SalesOrderId);

                var totalCostByOrderLineId = new Dictionary<Guid, decimal>(orderedOrderLines.Count);

                foreach (var slice in slices)
                {
                    decimal outgoingUnitCostBase = slice.StockBalance.ApplyOutgoingStock(slice.AllocatedQtyBase, now);
                    Guid baseUomId = baseUomIdByProductId[slice.ProductId];

                    // Every persisted ledger line normalizes to the product's active base UOM (conversion = 1).
                    saleIssueTxn.AddLine(
                        productId: slice.ProductId,
                        locationId: slice.LocationId,
                        batchId: slice.BatchId,
                        productUomId: baseUomId,
                        enteredQty: slice.AllocatedQtyBase,
                        conversionSnapshot: 1m,
                        quantityDeltaBase: -slice.AllocatedQtyBase,
                        unitCostBase: outgoingUnitCostBase,
                        salesOrderLineId: slice.OrderLineId);

                    totalCostByOrderLineId.TryGetValue(slice.OrderLineId, out decimal runningCost);
                    totalCostByOrderLineId[slice.OrderLineId] = runningCost + (slice.AllocatedQtyBase * outgoingUnitCostBase);
                }

                // 14. Transition order to COMPLETED, issue immutable invoice with COGS unit costs, and record cash payment.
                order.MarkCompleted(now);

                Guid invoiceId = Guid.NewGuid();
                var invoiceLines = new List<SalesInvoiceLine>(computedLineFinancials.Count);

                foreach (var (orderLine, netAmount, taxAmount, lineTotal) in computedLineFinancials)
                {
                    decimal totalCostForOrderLine = totalCostByOrderLineId.GetValueOrDefault(orderLine.OrderLineId, 0m);
                    decimal unitCostSnapshot = Math.Round(totalCostForOrderLine / orderLine.QuantityBase, 4, MidpointRounding.AwayFromZero);

                    var invoiceLine = SalesInvoiceLine.Create(
                        organizationId: organizationId,
                        invoiceId: invoiceId,
                        sourceOrderLineId: orderLine.OrderLineId,
                        productId: orderLine.ProductId,
                        productUomId: orderLine.ProductUomId,
                        enteredQty: orderLine.EnteredQty,
                        conversionSnapshot: orderLine.ConversionSnapshot,
                        quantityBase: orderLine.QuantityBase,
                        unitPriceSnapshot: orderLine.UnitPriceSnapshot,
                        discountAmount: orderLine.DiscountAmount,
                        taxRateSnapshot: orderLine.TaxRateSnapshot,
                        netAmount: netAmount,
                        taxAmount: taxAmount,
                        lineTotal: lineTotal,
                        unitCostSnapshot: unitCostSnapshot);

                    invoiceLines.Add(invoiceLine);
                }

                var invoice = SalesInvoice.Issue(
                    organizationId: organizationId,
                    branchId: order.BranchId,
                    salesOrderId: order.SalesOrderId,
                    invoiceNo: invoiceNo,
                    currencyCode: order.CurrencyCode,
                    lines: invoiceLines,
                    issuedAt: now,
                    invoiceId: invoiceId,
                    createdAt: now,
                    updatedAt: now);

                var payment = SalesPayment.CreateCashPayment(
                    organizationId: organizationId,
                    branchId: order.BranchId,
                    invoiceId: invoice.InvoiceId,
                    receivedByEmployeeId: employeeId,
                    amountDue: grandTotal,
                    cashTenderedAmount: request.CashTenderedAmount,
                    idempotencyKey: idempotencyKey,
                    paidAt: now,
                    note: normalizedNote,
                    method: request.Method);

                await _checkoutRepo.AddCheckoutArtifactsAsync(invoice, payment, ct);
                await _inventoryTxnRepo.AddAsync(saleIssueTxn, ct);

                // Persist DRAFT header + lines first so PostgreSQL's BEFORE INSERT line-immutability trigger
                // validates parent status = 'DRAFT', then post atomically before committing.
                await _unitOfWork.SaveChangesAsync(ct);
                saleIssueTxn.Post(now);

                var resultDto = BuildResultDto(order, invoice, payment, saleIssueTxn);

                // 15. Record audit log, integration outbox, v1 sync outbox, and idempotency response inside the transaction.
                Guid auditLogId = await _auditLogger.LogWithIdAsync(
                    action: AuditAction,
                    entitySchema: "sales",
                    entityName: "SALES_ORDER",
                    entityId: order.SalesOrderId,
                    beforeData: beforeOrderSnapshot,
                    afterData: resultDto,
                    branchId: order.BranchId,
                    ct: ct);

                await _outbox.EnqueueAsync(OutboxTopic, order.BranchId, resultDto, ct: ct);

                var syncPayloadV1 = BuildSyncPayload(
                    order,
                    orderedOrderLines,
                    invoice,
                    payment,
                    saleIssueTxn,
                    batchesById,
                    auditLogId,
                    beforeOrderSnapshot,
                    resultDto,
                    now);

                await _syncOutboxWriter.EnqueueAsync(
                    order.BranchId,
                    SyncOperationType.COMPLETE_SALES_ORDER,
                    order.SalesOrderId,
                    syncPayloadV1,
                    payloadVersion: SyncPayloadVersions.SupportedPayloadVersion,
                    ct: ct);

                await _idempotency.PersistResponseAsync<object, CompleteSalesOrderResultDto>(
                    IdempotencyScope,
                    idempotencyKey,
                    order.BranchId,
                    idempotencyPayload,
                    resultDto,
                    ct);

                await _unitOfWork.CommitTransactionAsync(ct);

                return Result<CompleteSalesOrderResultDto>.Success(resultDto);
            }
            catch (Exception exception) when (attempt < MaxConcurrencyRetryAttempts && IsTransientConcurrencyException(exception))
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                await Task.Delay(Random.Shared.Next(15, 50) * attempt, ct);
            }
            catch (Exception)
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                throw;
            }
        }
    }

    private static object CreateBeforeOrderSnapshot(SalesOrder order, IReadOnlyList<SalesOrderLine> orderedOrderLines) =>
        new
        {
            order.SalesOrderId,
            order.OrganizationId,
            order.BranchId,
            order.CreatedByEmployeeId,
            order.OrderNo,
            order.Channel,
            order.OrderStatus,
            order.CurrencyCode,
            order.IdempotencyKey,
            order.CreatedAt,
            order.CompletedAt,
            Lines = orderedOrderLines.Select(line => new
            {
                line.OrderLineId,
                line.ProductId,
                line.ProductUomId,
                line.EnteredQty,
                line.ConversionSnapshot,
                line.QuantityBase,
                line.UnitPriceSnapshot,
                line.DiscountAmount,
                line.TaxRateSnapshot,
                line.TaxAmountSnapshot,
                line.LineTotal
            }).ToList()
        };

    private static CompleteSalesOrderResultDto BuildResultDto(
        SalesOrder order,
        SalesInvoice invoice,
        SalesPayment payment,
        InventoryTxn saleIssueTxn)
    {
        var paymentDto = new SalesPaymentDto(
            PaymentId: payment.PaymentId,
            OrganizationId: payment.OrganizationId,
            BranchId: payment.BranchId,
            InvoiceId: payment.InvoiceId,
            ReceivedByEmployeeId: payment.ReceivedByEmployeeId,
            AmountDue: payment.AmountDue,
            CashTenderedAmount: payment.CashTenderedAmount,
            ChangeAmount: payment.ChangeAmount,
            Method: payment.Method,
            IdempotencyKey: payment.IdempotencyKey,
            PaidAt: payment.PaidAt,
            Note: payment.Note);

        var lineDtos = invoice.Lines
            .Select(line => new CompletedSaleLineDto(
                InvoiceLineId: line.InvoiceLineId,
                SourceOrderLineId: line.SourceOrderLineId,
                ProductId: line.ProductId,
                ProductUomId: line.ProductUomId,
                EnteredQty: line.EnteredQty,
                ConversionSnapshot: line.ConversionSnapshot,
                QuantityBase: line.QuantityBase,
                UnitPriceSnapshot: line.UnitPriceSnapshot,
                DiscountAmount: line.DiscountAmount,
                TaxRateSnapshot: line.TaxRateSnapshot,
                TaxAmount: line.TaxAmount,
                NetAmount: line.NetAmount,
                LineTotal: line.LineTotal,
                UnitCostSnapshot: line.UnitCostSnapshot))
            .ToList();

        return new CompleteSalesOrderResultDto(
            SalesOrderId: order.SalesOrderId,
            OrderNo: order.OrderNo,
            OrderStatus: order.OrderStatus,
            CompletedAt: order.CompletedAt!.Value,
            InvoiceId: invoice.InvoiceId,
            InvoiceNo: invoice.InvoiceNo,
            InvoiceStatus: invoice.Status,
            PaymentStatus: invoice.PaymentStatus,
            CurrencyCode: invoice.CurrencyCode,
            Subtotal: invoice.Subtotal,
            DiscountTotal: invoice.DiscountTotal,
            TaxTotal: invoice.TaxTotal,
            GrandTotal: invoice.GrandTotal,
            PaidAmount: invoice.PaidAmount,
            RefundedAmount: invoice.RefundedAmount,
            IssuedAt: invoice.IssuedAt,
            Payment: paymentDto,
            InventoryTxnId: saleIssueTxn.InventoryTxnId,
            InventoryTxnNo: saleIssueTxn.TransactionNo,
            Lines: lineDtos);
    }

    private CompleteSalesOrderSyncPayloadV1 BuildSyncPayload(
        SalesOrder order,
        IReadOnlyList<SalesOrderLine> orderedOrderLines,
        SalesInvoice invoice,
        SalesPayment payment,
        InventoryTxn saleIssueTxn,
        IReadOnlyDictionary<Guid, InventoryBatch> batchesById,
        Guid auditLogId,
        object beforeOrderSnapshot,
        CompleteSalesOrderResultDto resultDto,
        DateTimeOffset completedAt)
    {
        var orderFact = new SyncSalesOrderFactV1(
            SalesOrderId: order.SalesOrderId,
            OrganizationId: order.OrganizationId,
            BranchId: order.BranchId,
            CreatedByEmployeeId: order.CreatedByEmployeeId,
            OrderNo: order.OrderNo,
            Channel: order.Channel,
            OrderStatus: order.OrderStatus,
            CurrencyCode: order.CurrencyCode,
            IdempotencyKey: order.IdempotencyKey,
            CreatedAt: order.CreatedAt,
            CompletedAt: order.CompletedAt ?? completedAt,
            Lines: orderedOrderLines
                .Select(line => new SyncSalesOrderLineFactV1(
                    OrderLineId: line.OrderLineId,
                    ProductId: line.ProductId,
                    ProductUomId: line.ProductUomId,
                    EnteredQty: line.EnteredQty,
                    ConversionSnapshot: line.ConversionSnapshot,
                    QuantityBase: line.QuantityBase,
                    UnitPriceSnapshot: line.UnitPriceSnapshot,
                    DiscountAmount: line.DiscountAmount,
                    TaxRateSnapshot: line.TaxRateSnapshot,
                    TaxAmountSnapshot: line.TaxAmountSnapshot,
                    LineTotal: line.LineTotal,
                    CreatedAt: line.CreatedAt,
                    UpdatedAt: line.UpdatedAt))
                .ToList());

        var invoiceFact = new SyncSalesInvoiceFactV1(
            InvoiceId: invoice.InvoiceId,
            OrganizationId: invoice.OrganizationId,
            BranchId: invoice.BranchId,
            SalesOrderId: invoice.SalesOrderId,
            InvoiceNo: invoice.InvoiceNo,
            Status: invoice.Status,
            CurrencyCode: invoice.CurrencyCode,
            Subtotal: invoice.Subtotal,
            DiscountTotal: invoice.DiscountTotal,
            TaxTotal: invoice.TaxTotal,
            GrandTotal: invoice.GrandTotal,
            PaidAmount: invoice.PaidAmount,
            RefundedAmount: invoice.RefundedAmount,
            PaymentStatus: invoice.PaymentStatus,
            IssuedAt: invoice.IssuedAt,
            CreatedAt: invoice.CreatedAt,
            UpdatedAt: invoice.UpdatedAt,
            Lines: invoice.Lines
                .Select(line => new SyncSalesInvoiceLineFactV1(
                    InvoiceLineId: line.InvoiceLineId,
                    SourceOrderLineId: line.SourceOrderLineId,
                    ProductId: line.ProductId,
                    ProductUomId: line.ProductUomId,
                    EnteredQty: line.EnteredQty,
                    ConversionSnapshot: line.ConversionSnapshot,
                    QuantityBase: line.QuantityBase,
                    UnitPriceSnapshot: line.UnitPriceSnapshot,
                    DiscountAmount: line.DiscountAmount,
                    TaxRateSnapshot: line.TaxRateSnapshot,
                    TaxAmount: line.TaxAmount,
                    NetAmount: line.NetAmount,
                    LineTotal: line.LineTotal,
                    UnitCostSnapshot: line.UnitCostSnapshot))
                .ToList());

        var paymentFact = new SyncSalesPaymentFactV1(
            PaymentId: payment.PaymentId,
            OrganizationId: payment.OrganizationId,
            BranchId: payment.BranchId,
            InvoiceId: payment.InvoiceId,
            ReceivedByEmployeeId: payment.ReceivedByEmployeeId,
            AmountDue: payment.AmountDue,
            CashTenderedAmount: payment.CashTenderedAmount,
            ChangeAmount: payment.ChangeAmount,
            Method: payment.Method,
            IdempotencyKey: payment.IdempotencyKey,
            PaidAt: payment.PaidAt,
            Note: payment.Note);

        var saleIssueLines = saleIssueTxn.Lines
            .Select(line =>
            {
                var resolvedBatch = batchesById.TryGetValue(line.BatchId, out var batchFromLookup)
                    ? batchFromLookup
                    : line.Batch;

                if (resolvedBatch is null || string.IsNullOrWhiteSpace(resolvedBatch.BatchNumber))
                {
                    throw new InvalidOperationException(
                        $"InventoryBatch '{line.BatchId}' for SALE_ISSUE line was not found in organization '{order.OrganizationId}'.");
                }

                string batchNumber = resolvedBatch.BatchNumber;

                return new SyncInventoryTxnLineFactV1(
                    InventoryTxnLineId: line.InventoryTxnLineId,
                    ProductId: line.ProductId,
                    LocationId: line.LocationId,
                    BatchId: line.BatchId,
                    BatchNumber: batchNumber,
                    ManufacturedOn: resolvedBatch?.ManufacturedOn,
                    ExpiresOn: resolvedBatch?.ExpiresOn,
                    ProductUomId: line.ProductUomId,
                    EnteredQty: line.EnteredQty,
                    ConversionSnapshot: line.ConversionSnapshot,
                    QuantityDeltaBase: line.QuantityDeltaBase,
                    UnitCostBase: line.UnitCostBase,
                    SalesOrderLineId: line.SalesOrderLineId,
                    SalesReturnLineId: line.SalesReturnLineId);
            })
            .ToList();

        var saleIssueTxnFact = new SyncInventoryTxnFactV1(
            InventoryTxnId: saleIssueTxn.InventoryTxnId,
            OrganizationId: saleIssueTxn.OrganizationId,
            BranchId: saleIssueTxn.BranchId,
            TransactionNo: saleIssueTxn.TransactionNo,
            TransactionType: saleIssueTxn.TransactionType,
            Status: saleIssueTxn.Status,
            ReasonCode: saleIssueTxn.ReasonCode,
            Note: saleIssueTxn.Note,
            IdempotencyKey: saleIssueTxn.IdempotencyKey,
            CreatedByEmployeeId: saleIssueTxn.CreatedByEmployeeId,
            ReversesInventoryTxnId: saleIssueTxn.ReversesInventoryTxnId,
            SalesOrderId: saleIssueTxn.SalesOrderId,
            SalesReturnId: saleIssueTxn.SalesReturnId,
            CreatedAt: saleIssueTxn.CreatedAt,
            PostedAt: saleIssueTxn.PostedAt ?? completedAt,
            Lines: saleIssueLines);

        var auditFact = new SyncAuditFactDto(
            AuditLogId: auditLogId,
            ActorUserId: _currentUser.UserId,
            ActorEmployeeId: _currentUser.EmployeeId,
            ActorType: _currentUser.IsAuthenticated ? AuditActorType.USER : AuditActorType.SYSTEM,
            Action: AuditAction,
            EntitySchema: "sales",
            EntityName: "SALES_ORDER",
            EntityId: order.SalesOrderId,
            SourcePromptId: null,
            TraceId: _currentUser.TraceId ?? string.Empty,
            CreatedAt: completedAt,
            BeforeData: AuditLogger.SerializeAuditPayload(beforeOrderSnapshot),
            AfterData: AuditLogger.SerializeAuditPayload(resultDto));

        return new CompleteSalesOrderSyncPayloadV1(
            SalesOrder: orderFact,
            SalesInvoice: invoiceFact,
            SalesPayment: paymentFact,
            SaleIssueTxn: saleIssueTxnFact,
            Audit: auditFact);
    }

    private static bool IsTransientConcurrencyException(Exception exception)
    {
        for (var current = exception; current != null; current = current.InnerException)
        {
            var typeName = current.GetType().FullName;
            if (string.Equals(typeName, "Microsoft.EntityFrameworkCore.DbUpdateConcurrencyException", StringComparison.Ordinal))
            {
                return true;
            }

            // PostgreSQL SQLSTATE 40001 (serialization_failure) and 40P01 (deadlock_detected) are safe to retry.
            var sqlState = current.GetType().GetProperty("SqlState")?.GetValue(current) as string;
            if (string.Equals(sqlState, "40001", StringComparison.Ordinal) ||
                string.Equals(sqlState, "40P01", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }
}

using PharmacyERP.Application.Features.Integration.Services.Implementations;

namespace PharmacyERP.Application.Features.Sales.Services.Implementations;

/// <summary>
/// Atomically executes a sales return and optional cash refund in <see cref="ErpRuntimeMode.BranchLocal"/>
/// mode with pessimistic <c>FOR UPDATE</c> invoice &amp; stock locking, 14-day/approver policy checks,
/// dual-transaction base-UOM ledger posting (<c>SALES_RETURN_IN</c> + conditional <c>SCRAP_OUT</c> with
/// <c>DRAFT -> SaveChanges -> Post</c> for PostgreSQL immutability trigger safety), and 3-attempt
/// transient concurrency retry.
/// </summary>
public sealed class SalesReturnService : ISalesReturnService
{
    private const string IdempotencyScope = "sales.returns.post";
    private const string SettleRefundIdempotencyScope = "sales.return.settle_refund";
    private const string OutboxTopic = "sales.return.posted";
    private const string RefundSettledOutboxTopic = "sales.return.refund_settled";
    private const string AuditAction = "POST_RETURN";
    private const string SettleRefundAuditAction = "SETTLE_REFUND";
    private const int MaxConcurrencyRetryAttempts = 3;

    private readonly ISalesReturnWriteRepository _returnWriteRepo;
    private readonly SalesReturnPolicyEvaluator _policyEvaluator;
    private readonly SalesReturnAllocationAndRefundCalculator _calculator;
    private readonly IOrganizationRepository _organizationRepo;
    private readonly IProductUomRepository _productUomRepo;
    private readonly IStockBalanceRepository _stockBalanceRepo;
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

    public SalesReturnService(
        ISalesReturnWriteRepository returnWriteRepo,
        SalesReturnPolicyEvaluator policyEvaluator,
        SalesReturnAllocationAndRefundCalculator calculator,
        IOrganizationRepository organizationRepo,
        IProductUomRepository productUomRepo,
        IStockBalanceRepository stockBalanceRepo,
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
        ISyncOutboxWriter syncOutboxWriter)
    {
        ArgumentNullException.ThrowIfNull(returnWriteRepo);
        ArgumentNullException.ThrowIfNull(policyEvaluator);
        ArgumentNullException.ThrowIfNull(calculator);
        ArgumentNullException.ThrowIfNull(organizationRepo);
        ArgumentNullException.ThrowIfNull(productUomRepo);
        ArgumentNullException.ThrowIfNull(stockBalanceRepo);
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

        _returnWriteRepo = returnWriteRepo;
        _policyEvaluator = policyEvaluator;
        _calculator = calculator;
        _organizationRepo = organizationRepo;
        _productUomRepo = productUomRepo;
        _stockBalanceRepo = stockBalanceRepo;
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
    }

    /// <inheritdoc />
    public async Task<Result<SalesReturnDto>> CreateReturnAsync(
        CreateSalesReturnRequest request,
        CancellationToken ct = default)
    {
        // 1. Pre-transaction request validation.
        var validationErrors = SalesReturnValidators.ValidateCreate(request);
        if (validationErrors.Count > 0)
        {
            return Result<SalesReturnDto>.Failure(
                ErrorCode.VALIDATION_ERROR,
                ErrorMessages.ValidationError,
                validationErrors);
        }

        // 2. POS sales return mutations are strictly BranchLocal-only.
        if (_runtimeMode.CurrentMode != ErpRuntimeMode.BranchLocal)
        {
            return Result<SalesReturnDto>.Failure(
                ErrorCode.NOT_FOUND,
                ErrorMessages.NotFound);
        }

        // 3. Require bound tenant context and authenticated employee actor.
        if (!_tenantContext.OrganizationId.HasValue || _tenantContext.OrganizationId.Value == Guid.Empty
            || !_currentUser.EmployeeId.HasValue || _currentUser.EmployeeId.Value == Guid.Empty)
        {
            return Result<SalesReturnDto>.Failure(
                ErrorCode.UNAUTHORIZED,
                ErrorMessages.Unauthorized);
        }

        // 4. Enforce sales return RBAC: Cashier, Pharmacist, or Admin only.
        if (!string.Equals(_currentUser.Role, UserRole.Cashier.ToString(), StringComparison.Ordinal)
            && !string.Equals(_currentUser.Role, UserRole.Pharmacist.ToString(), StringComparison.Ordinal)
            && !string.Equals(_currentUser.Role, UserRole.Admin.ToString(), StringComparison.Ordinal))
        {
            return Result<SalesReturnDto>.Failure(
                ErrorCode.FORBIDDEN,
                ErrorMessages.Forbidden);
        }

        Guid organizationId = _tenantContext.OrganizationId.Value;
        Guid employeeId = _currentUser.EmployeeId.Value;
        string idempotencyKey = request.IdempotencyKey!.Trim();
        string normalizedReasonCode = request.ReasonCode.Trim();
        var normalizedRequest = request with { IdempotencyKey = idempotencyKey };

        // Retry loop recovers cleanly from optimistic row_version concurrency or PostgreSQL
        // serialization/deadlock errors (40001 / 40P01) by rolling back and re-reading fresh locks.
        for (int attempt = 1; ; attempt++)
        {
            await _unitOfWork.BeginTransactionAsync(ct);

            try
            {
                // 5. Lock target SALES_INVOICE with FOR UPDATE inside the tenant-bound transaction.
                var invoice = await _returnWriteRepo.GetInvoiceForReturnUpdateAsync(organizationId, request.InvoiceId, ct);
                if (invoice is null)
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return Result<SalesReturnDto>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
                }

                // 6. Enforce branch access and BranchLocal enrolled-branch scope BEFORE revealing idempotency or invoice state.
                if (!_currentUser.CanAccessBranch(invoice.BranchId))
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return Result<SalesReturnDto>.Failure(ErrorCode.FORBIDDEN_BRANCH, ErrorMessages.ForbiddenBranch);
                }

                if (_runtimeMode.CurrentMode == ErpRuntimeMode.BranchLocal
                    && (!_runtimeMode.EnrolledBranchId.HasValue || invoice.BranchId != _runtimeMode.EnrolledBranchId.Value))
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return Result<SalesReturnDto>.Failure(
                        ErrorCode.FORBIDDEN_BRANCH,
                        "Sales returns must be processed at the original invoice branch.");
                }

                // 7. Check idempotency inside the transaction (using trimmed IdempotencyKey).
                try
                {
                    var idempotencyResult = await _idempotency.CheckAsync<CreateSalesReturnRequest, SalesReturnDto>(
                        IdempotencyScope,
                        idempotencyKey,
                        invoice.BranchId,
                        normalizedRequest,
                        ct);

                    if (idempotencyResult.IsReplay && idempotencyResult.ReplayedResponse is not null)
                    {
                        await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                        return Result<SalesReturnDto>.Success(idempotencyResult.ReplayedResponse);
                    }
                }
                catch (IntegrationDomainException exception) when (string.Equals(exception.Message, "IDEMPOTENCY_MISMATCH", StringComparison.OrdinalIgnoreCase))
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return Result<SalesReturnDto>.Failure(ErrorCode.IDEMPOTENCY_MISMATCH, ErrorMessages.IdempotencyMismatch);
                }

                // 8. Validate invoice state and load organization timezone before policy evaluation.
                if (invoice.Status != SalesInvoiceStatus.ISSUED)
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return Result<SalesReturnDto>.Failure(
                        ErrorCode.INVALID_STATE_TRANSITION,
                        ErrorMessages.InvalidStateTransition);
                }

                var organization = await _organizationRepo.GetByIdAsync(organizationId, ct);
                if (organization is null)
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return Result<SalesReturnDto>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
                }

                // 9. Evaluate 14-day Org TZ return window and optional distinct approver authorization.
                var policyResult = await _policyEvaluator.EvaluateAsync(
                    organizationId,
                    invoice,
                    organization.TimeZoneId,
                    employeeId,
                    request.ApprovedByEmployeeId,
                    ct);

                if (!policyResult.IsSuccess)
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return Result<SalesReturnDto>.Failure(
                        policyResult.ErrorCode ?? ErrorCode.VALIDATION_ERROR,
                        policyResult.ErrorMessage ?? ErrorMessages.ValidationError,
                        policyResult.ErrorDetails);
                }

                // 9b. Resolve unit-based return quantities (entered_uom_id + entered_qty) to authoritative base UOM quantities.
                var resolvedLinesResult = await ResolveReturnLineQuantitiesAsync(organizationId, invoice, request.Lines, ct);
                if (!resolvedLinesResult.IsSuccess || resolvedLinesResult.Value is null)
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return Result<SalesReturnDto>.Failure(
                        resolvedLinesResult.ErrorCode ?? ErrorCode.VALIDATION_ERROR,
                        resolvedLinesResult.ErrorMessage ?? ErrorMessages.ValidationError,
                        resolvedLinesResult.ErrorDetails);
                }

                var resolvedLines = resolvedLinesResult.Value;

                // 10. Load original SALE_ISSUE allocations, prior posted returns, and branch locations to plan splits & refunds.
                var requestedInvoiceLineIds = resolvedLines
                    .Select(line => line.InvoiceLineId)
                    .Where(id => id != Guid.Empty)
                    .ToHashSet();

                var requestedSourceOrderLineIds = invoice.Lines
                    .Where(line => requestedInvoiceLineIds.Contains(line.InvoiceLineId))
                    .Select(line => line.SourceOrderLineId)
                    .Distinct()
                    .ToArray();

                IReadOnlyList<SoldAllocationFact> originalSaleAllocations = requestedSourceOrderLineIds.Length > 0
                    ? await _returnWriteRepo.GetOriginalSaleAllocationsAsync(
                        organizationId,
                        invoice.BranchId,
                        invoice.SalesOrderId,
                        requestedSourceOrderLineIds,
                        ct) ?? Array.Empty<SoldAllocationFact>()
                    : Array.Empty<SoldAllocationFact>();

                var alreadyReturnedQtyByLineAndBatch = await _returnWriteRepo.GetAlreadyReturnedQtyByInvoiceLineAndBatchAsync(
                    organizationId,
                    invoice.InvoiceId,
                    ct) ?? new Dictionary<(Guid InvoiceLineId, Guid BatchId), decimal>();

                var alreadyReturnedTotalsByLine = await _returnWriteRepo.GetAlreadyReturnedTotalsByInvoiceLineAsync(
                    organizationId,
                    invoice.InvoiceId,
                    ct) ?? new Dictionary<Guid, (decimal ReturnedQtyBase, decimal RefundedAmount)>();

                var alreadyReturnedNonRefundedQtyByLine = await _returnWriteRepo.GetAlreadyReturnedNonRefundedQtyByInvoiceLineAsync(
                    organizationId,
                    invoice.InvoiceId,
                    ct) ?? new Dictionary<Guid, decimal>();

                var originalLocationIds = originalSaleAllocations
                    .Select(allocation => allocation.LocationId)
                    .Distinct()
                    .ToArray();

                IReadOnlyDictionary<Guid, InventoryLocation> originalSaleLocationsById = originalLocationIds.Length > 0
                    ? await _returnWriteRepo.GetBranchLocationsByIdsAsync(
                        organizationId,
                        invoice.BranchId,
                        originalLocationIds,
                        ct) ?? new Dictionary<Guid, InventoryLocation>()
                    : new Dictionary<Guid, InventoryLocation>();

                var activeDefaultLocationsByType = await _returnWriteRepo.GetActiveBranchLocationsByTypeAsync(
                    organizationId,
                    invoice.BranchId,
                    ct) ?? new Dictionary<LocationType, InventoryLocation>();

                var calculationResult = _calculator.Calculate(
                    invoice,
                    resolvedLines,
                    originalSaleAllocations,
                    alreadyReturnedQtyByLineAndBatch,
                    alreadyReturnedTotalsByLine,
                    originalSaleLocationsById,
                    activeDefaultLocationsByType,
                    request.IssueCashRefund,
                    alreadyReturnedNonRefundedQtyByLine);

                if (!calculationResult.IsSuccess || calculationResult.Value is null)
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return Result<SalesReturnDto>.Failure(
                        calculationResult.ErrorCode ?? ErrorCode.VALIDATION_ERROR,
                        calculationResult.ErrorMessage ?? ErrorMessages.ValidationError,
                        calculationResult.ErrorDetails);
                }

                var plan = calculationResult.Value;
                var slices = plan.Slices;

                // 11. Resolve active base UOMs (ledger lines normalize to base UOM with conversion_snapshot = 1)
                //     and verify real InventoryBatch metadata before mutating stock balances.
                var distinctProductIds = slices
                    .Select(slice => slice.ProductId)
                    .Distinct()
                    .ToArray();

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
                        return Result<SalesReturnDto>.Failure(
                            ErrorCode.CONFLICT,
                            ErrorMessages.InvalidBaseUomInvariant);
                    }
                }

                var distinctBatchIds = slices
                    .Select(slice => slice.BatchId)
                    .Distinct()
                    .ToArray();

                IReadOnlyDictionary<Guid, InventoryBatch> batchesById = distinctBatchIds.Length > 0
                    ? await _inventoryBatchRepo.GetByIdsAsync(organizationId, distinctBatchIds, ct) ?? new Dictionary<Guid, InventoryBatch>()
                    : new Dictionary<Guid, InventoryBatch>();

                // Never fabricate fallback batch metadata ("NON-LOT") when catalog/batch metadata is missing.
                foreach (var batchId in distinctBatchIds)
                {
                    if (!batchesById.TryGetValue(batchId, out var batch) || string.IsNullOrWhiteSpace(batch.BatchNumber))
                    {
                        throw new InvalidOperationException(
                            $"InventoryBatch '{batchId}' for SALES_RETURN line was not found in organization '{organizationId}'.");
                    }
                }

                // Prevent restocking expired, recalled, or quarantined batches back into sellable shelves (GA-002).
                var businessDate = _dateTimeProvider.GetOrganizationBusinessDate(organization.TimeZoneId);
                var invalidRestockDetails = new List<ApiErrorDetailDto>();
                var seenInvalidLineIndexes = new HashSet<int>();
                foreach (var slice in slices)
                {
                    if (slice.Disposition != ReturnDisposition.RESTOCK)
                    {
                        continue;
                    }

                    var batch = batchesById[slice.BatchId];
                    if (!batch.IsEligibleForSale(businessDate) && seenInvalidLineIndexes.Add(slice.RequestLineIndex))
                    {
                        invalidRestockDetails.Add(new ApiErrorDetailDto(
                            $"lines[{slice.RequestLineIndex}].disposition",
                            $"Batch '{batch.BatchNumber}' is not eligible for RESTOCK (expired or quality status '{batch.QualityStatus}'); use QUARANTINE or SCRAP instead."));
                    }
                }

                if (invalidRestockDetails.Count > 0)
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return Result<SalesReturnDto>.Failure(
                        ErrorCode.EXPIRY_POLICY_VIOLATION,
                        ErrorMessages.ExpiryPolicyViolation,
                        invalidRestockDetails);
                }

                // 12. Capture pre-refund invoice snapshot for audit fidelity BEFORE applying settlement changes.
                var beforeInvoiceSnapshot = CreateBeforeInvoiceSnapshot(invoice);

                var now = _dateTimeProvider.UtcNow;
                string documentSuffix = Guid.NewGuid().ToString("N")[..12].ToUpperInvariant();
                string returnNo = $"RET-{now:yyyyMMddHHmmss}-{documentSuffix}";
                string returnInTxnNo = $"RIN-{now:yyyyMMddHHmmss}-{documentSuffix}";
                string scrapOutTxnNo = $"SCR-{now:yyyyMMddHHmmss}-{documentSuffix}";

                // 13. Build immutable POSTED SalesReturn & SalesReturnLines and optional cash SalesRefund.
                Guid returnId = Guid.NewGuid();
                var returnLines = new List<SalesReturnLine>(slices.Count);
                var returnLineEntries = new List<(CalculatedSalesReturnSlice Slice, SalesReturnLine ReturnLine)>(slices.Count);

                foreach (var slice in slices)
                {
                    var returnLine = SalesReturnLine.Create(
                        organizationId: organizationId,
                        returnId: returnId,
                        invoiceId: invoice.InvoiceId,
                        branchId: invoice.BranchId,
                        invoiceLineId: slice.InvoiceLineId,
                        productId: slice.ProductId,
                        batchId: slice.BatchId,
                        destinationLocationId: slice.DestinationLocationId,
                        quantityBase: slice.QuantityBase,
                        refundAmount: slice.RefundAmount,
                        disposition: slice.Disposition);

                    returnLines.Add(returnLine);
                    returnLineEntries.Add((slice, returnLine));
                }

                bool issueCashRefund = request.IssueCashRefund && plan.TotalRefundAmount > 0m;
                decimal totalRefundAmount = issueCashRefund ? plan.TotalRefundAmount : 0m;

                var salesReturn = SalesReturn.CreatePosted(
                    organizationId: organizationId,
                    invoiceId: invoice.InvoiceId,
                    branchId: invoice.BranchId,
                    receivedByEmployeeId: employeeId,
                    approvedByEmployeeId: request.ApprovedByEmployeeId,
                    returnNo: returnNo,
                    reasonCode: normalizedReasonCode,
                    idempotencyKey: idempotencyKey,
                    receivedAt: now,
                    lines: returnLines,
                    expectedRefundAmount: totalRefundAmount,
                    returnId: returnId);

                SalesRefund? salesRefund = null;
                if (issueCashRefund)
                {
                    salesRefund = SalesRefund.CreateCashRefund(
                        organizationId: organizationId,
                        branchId: invoice.BranchId,
                        salesReturnId: salesReturn.ReturnId,
                        invoiceId: invoice.InvoiceId,
                        processedByEmployeeId: employeeId,
                        amount: totalRefundAmount,
                        idempotencyKey: idempotencyKey,
                        refundedAt: now,
                        method: request.RefundMethod);

                    invoice.ApplyRefund(totalRefundAmount, now);
                }

                // 14. Acquire all destination (LocationId, BatchId) locks in a single deterministic batch
                //     to prevent cross-transaction lock-order inversion deadlocks.
                var distinctBalanceKeys = slices
                    .Select(slice => (LocationId: slice.DestinationLocationId, slice.BatchId))
                    .Distinct()
                    .OrderBy(key => key.LocationId)
                    .ThenBy(key => key.BatchId)
                    .ToArray();

                var lockedBalances = await _stockBalanceRepo.GetOrCreateForUpdateBatchAsync(
                    organizationId,
                    distinctBalanceKeys,
                    now,
                    ct);

                // Transaction 1 — SALES_RETURN_IN across all dispositions (RESTOCK, QUARANTINE, SCRAP)
                // preserving original SALE_ISSUE unit cost per returned slice.
                var returnInTxn = InventoryTxn.CreateDraft(
                    organizationId: organizationId,
                    branchId: invoice.BranchId,
                    transactionNo: returnInTxnNo,
                    transactionType: InventoryTransactionType.SALES_RETURN_IN,
                    idempotencyKey: idempotencyKey,
                    createdByEmployeeId: employeeId,
                    now: now,
                    reasonCode: normalizedReasonCode,
                    note: null,
                    reversesInventoryTxnId: null,
                    salesOrderId: null,
                    salesReturnId: salesReturn.ReturnId);

                foreach (var (slice, returnLine) in returnLineEntries)
                {
                    if (!lockedBalances.TryGetValue((slice.DestinationLocationId, slice.BatchId), out var balance))
                    {
                        throw new InvalidOperationException(
                            $"StockBalance lock was not returned for location '{slice.DestinationLocationId}' and batch '{slice.BatchId}'.");
                    }

                    balance.ApplyIncomingStock(slice.QuantityBase, slice.UnitCostBase, now);
                    Guid baseUomId = baseUomIdByProductId[slice.ProductId];

                    // Every persisted ledger line normalizes to the product's active base UOM (conversion = 1).
                    returnInTxn.AddLine(
                        productId: slice.ProductId,
                        locationId: slice.DestinationLocationId,
                        batchId: slice.BatchId,
                        productUomId: baseUomId,
                        enteredQty: slice.QuantityBase,
                        conversionSnapshot: 1m,
                        quantityDeltaBase: slice.QuantityBase,
                        unitCostBase: slice.UnitCostBase,
                        salesOrderLineId: null,
                        salesReturnLineId: returnLine.ReturnLineId);
                }

                // Transaction 2 — SCRAP_OUT runs AFTER SALES_RETURN_IN and only when SCRAP lines exist,
                // writing off the scrapped stock from MAIN-SCRAP back to zero net change.
                var scrapEntries = returnLineEntries
                    .Where(entry => entry.Slice.Disposition == ReturnDisposition.SCRAP)
                    .ToList();

                InventoryTxn? scrapOutTxn = null;
                if (scrapEntries.Count > 0)
                {
                    scrapOutTxn = InventoryTxn.CreateDraft(
                        organizationId: organizationId,
                        branchId: invoice.BranchId,
                        transactionNo: scrapOutTxnNo,
                        transactionType: InventoryTransactionType.SCRAP_OUT,
                        idempotencyKey: idempotencyKey,
                        createdByEmployeeId: employeeId,
                        now: now,
                        reasonCode: normalizedReasonCode,
                        note: null,
                        reversesInventoryTxnId: null,
                        salesOrderId: null,
                        salesReturnId: salesReturn.ReturnId);

                    foreach (var (slice, returnLine) in scrapEntries)
                    {
                        var scrapBalance = lockedBalances[(slice.DestinationLocationId, slice.BatchId)];
                        decimal scrapUnitCostBase = scrapBalance.ApplyOutgoingStock(slice.QuantityBase, now);
                        Guid baseUomId = baseUomIdByProductId[slice.ProductId];

                        scrapOutTxn.AddLine(
                            productId: slice.ProductId,
                            locationId: slice.DestinationLocationId,
                            batchId: slice.BatchId,
                            productUomId: baseUomId,
                            enteredQty: slice.QuantityBase,
                            conversionSnapshot: 1m,
                            quantityDeltaBase: -slice.QuantityBase,
                            unitCostBase: scrapUnitCostBase,
                            salesOrderLineId: null,
                            salesReturnLineId: returnLine.ReturnLineId);
                    }
                }

                // 15. Stage return, optional refund, and DRAFT ledger transactions, flush before posting
                //     so PostgreSQL's BEFORE INSERT line-immutability trigger validates parent status = 'DRAFT'.
                await _returnWriteRepo.AddReturnArtifactsAsync(salesReturn, salesRefund, ct);
                await _inventoryTxnRepo.AddAsync(returnInTxn, ct);
                if (scrapOutTxn is not null)
                {
                    await _inventoryTxnRepo.AddAsync(scrapOutTxn, ct);
                }

                await _unitOfWork.SaveChangesAsync(ct);

                returnInTxn.Post(now);
                scrapOutTxn?.Post(now);

                var responseDto = BuildResultDto(salesReturn, salesRefund, returnInTxn.InventoryTxnId, scrapOutTxn?.InventoryTxnId);

                // 16. Record audit log, integration outbox, v1 sync outbox, and idempotency response inside the transaction.
                Guid auditLogId = await _auditLogger.LogWithIdAsync(
                    action: AuditAction,
                    entitySchema: "sales",
                    entityName: "SALES_RETURN",
                    entityId: salesReturn.ReturnId,
                    beforeData: beforeInvoiceSnapshot,
                    afterData: responseDto,
                    branchId: invoice.BranchId,
                    ct: ct);

                await _outbox.EnqueueAsync(OutboxTopic, invoice.BranchId, responseDto, ct: ct);

                var syncPayloadV1 = BuildSyncPayload(
                    salesReturn,
                    salesRefund,
                    returnInTxn,
                    scrapOutTxn,
                    batchesById,
                    auditLogId,
                    beforeInvoiceSnapshot,
                    responseDto,
                    now);

                await _syncOutboxWriter.EnqueueAsync(
                    invoice.BranchId,
                    SyncOperationType.POST_SALES_RETURN,
                    salesReturn.ReturnId,
                    syncPayloadV1,
                    payloadVersion: SyncPayloadVersions.SupportedPayloadVersion,
                    ct: ct);

                await _idempotency.PersistResponseAsync<CreateSalesReturnRequest, SalesReturnDto>(
                    IdempotencyScope,
                    idempotencyKey,
                    invoice.BranchId,
                    normalizedRequest,
                    responseDto,
                    ct);

                await _unitOfWork.CommitTransactionAsync(ct);

                return Result<SalesReturnDto>.Success(responseDto);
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

    /// <inheritdoc />
    public async Task<Result<SalesReturnDto>> SettleDeferredRefundAsync(
        Guid returnId,
        SettleSalesReturnRefundRequest request,
        CancellationToken ct = default)
    {
        // 1. Pre-transaction request validation.
        var validationErrors = SalesReturnValidators.ValidateSettleRefund(request);
        if (validationErrors.Count > 0)
        {
            return Result<SalesReturnDto>.Failure(
                ErrorCode.VALIDATION_ERROR,
                ErrorMessages.ValidationError,
                validationErrors);
        }

        // 2. Deferred refund settlement mutates branch-local cash ledgers, so it is strictly BranchLocal-only.
        if (_runtimeMode.CurrentMode != ErpRuntimeMode.BranchLocal)
        {
            return Result<SalesReturnDto>.Failure(
                ErrorCode.NOT_FOUND,
                ErrorMessages.NotFound);
        }

        // 3. Require bound tenant context and authenticated employee actor.
        if (!_tenantContext.OrganizationId.HasValue || _tenantContext.OrganizationId.Value == Guid.Empty
            || !_currentUser.EmployeeId.HasValue || _currentUser.EmployeeId.Value == Guid.Empty)
        {
            return Result<SalesReturnDto>.Failure(
                ErrorCode.UNAUTHORIZED,
                ErrorMessages.Unauthorized);
        }

        // 4. Enforce sales return RBAC: Cashier, Pharmacist, or Admin only.
        if (!string.Equals(_currentUser.Role, UserRole.Cashier.ToString(), StringComparison.Ordinal)
            && !string.Equals(_currentUser.Role, UserRole.Pharmacist.ToString(), StringComparison.Ordinal)
            && !string.Equals(_currentUser.Role, UserRole.Admin.ToString(), StringComparison.Ordinal))
        {
            return Result<SalesReturnDto>.Failure(
                ErrorCode.FORBIDDEN,
                ErrorMessages.Forbidden);
        }

        if (returnId == Guid.Empty)
        {
            return Result<SalesReturnDto>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
        }

        Guid organizationId = _tenantContext.OrganizationId.Value;
        Guid employeeId = _currentUser.EmployeeId.Value;
        string idempotencyKey = request.IdempotencyKey!.Trim();
        string? normalizedNote = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
        var normalizedRequest = request with { IdempotencyKey = idempotencyKey, Note = normalizedNote };
        var idempotencyPayload = new { ReturnId = returnId, Request = normalizedRequest };

        for (int attempt = 1; ; attempt++)
        {
            await _unitOfWork.BeginTransactionAsync(ct);

            try
            {
                // 5. Acquire locks in deterministic global order (SALES_INVOICE -> SALES_RETURN) to prevent deadlocks.
                SalesInvoice? invoice = null;
                SalesReturn? salesReturn;

                var headerKeys = await _returnWriteRepo.GetReturnHeaderKeysAsync(organizationId, returnId, ct);
                if (headerKeys.HasValue)
                {
                    if (!_currentUser.CanAccessBranch(headerKeys.Value.BranchId))
                    {
                        await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                        return Result<SalesReturnDto>.Failure(ErrorCode.FORBIDDEN_BRANCH, ErrorMessages.ForbiddenBranch);
                    }

                    if (_runtimeMode.CurrentMode == ErpRuntimeMode.BranchLocal
                        && (!_runtimeMode.EnrolledBranchId.HasValue || headerKeys.Value.BranchId != _runtimeMode.EnrolledBranchId.Value))
                    {
                        await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                        return Result<SalesReturnDto>.Failure(
                            ErrorCode.FORBIDDEN_BRANCH,
                            "Deferred sales return refunds must be settled at the original return branch.");
                    }

                    invoice = await _returnWriteRepo.GetInvoiceForReturnUpdateAsync(organizationId, headerKeys.Value.InvoiceId, ct);
                    salesReturn = await _returnWriteRepo.GetReturnForRefundUpdateAsync(organizationId, returnId, ct);
                }
                else
                {
                    salesReturn = await _returnWriteRepo.GetReturnForRefundUpdateAsync(organizationId, returnId, ct);
                }

                if (salesReturn is null)
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return Result<SalesReturnDto>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
                }

                // 6. Enforce branch access and BranchLocal enrolled-branch boundary before revealing idempotency or state.
                if (!_currentUser.CanAccessBranch(salesReturn.BranchId))
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return Result<SalesReturnDto>.Failure(ErrorCode.FORBIDDEN_BRANCH, ErrorMessages.ForbiddenBranch);
                }

                if (_runtimeMode.CurrentMode == ErpRuntimeMode.BranchLocal
                    && (!_runtimeMode.EnrolledBranchId.HasValue || salesReturn.BranchId != _runtimeMode.EnrolledBranchId.Value))
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return Result<SalesReturnDto>.Failure(
                        ErrorCode.FORBIDDEN_BRANCH,
                        "Deferred sales return refunds must be settled at the original return branch.");
                }

                // 7. Check idempotency bound to returnId inside the transaction.
                try
                {
                    var idempotencyResult = await _idempotency.CheckAsync<object, SalesReturnDto>(
                        SettleRefundIdempotencyScope,
                        idempotencyKey,
                        salesReturn.BranchId,
                        idempotencyPayload,
                        ct);

                    if (idempotencyResult.IsReplay && idempotencyResult.ReplayedResponse is not null)
                    {
                        await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                        return Result<SalesReturnDto>.Success(idempotencyResult.ReplayedResponse);
                    }
                }
                catch (IntegrationDomainException exception) when (string.Equals(exception.Message, "IDEMPOTENCY_MISMATCH", StringComparison.OrdinalIgnoreCase))
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return Result<SalesReturnDto>.Failure(ErrorCode.IDEMPOTENCY_MISMATCH, ErrorMessages.IdempotencyMismatch);
                }

                // 8. Verify sales return is POSTED and currently NOT_REFUNDED.
                if (salesReturn.Status != SalesReturnStatus.POSTED
                    || salesReturn.RefundStatus != SalesRefundStatus.NOT_REFUNDED)
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return Result<SalesReturnDto>.Failure(
                        ErrorCode.INVALID_STATE_TRANSITION,
                        ErrorMessages.InvalidStateTransition);
                }

                invoice ??= await _returnWriteRepo.GetInvoiceForReturnUpdateAsync(organizationId, salesReturn.InvoiceId, ct);
                if (invoice is null)
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return Result<SalesReturnDto>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
                }

                if (invoice.Status != SalesInvoiceStatus.ISSUED)
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return Result<SalesReturnDto>.Failure(
                        ErrorCode.INVALID_STATE_TRANSITION,
                        ErrorMessages.InvalidStateTransition);
                }

                // 9. Compute authoritative deferred refund amount from return lines + invoice (enforcing GA-001 cap).
                var alreadyReturnedTotalsByLine = await _returnWriteRepo.GetAlreadyReturnedTotalsByInvoiceLineAsync(
                    organizationId,
                    invoice.InvoiceId,
                    ct) ?? new Dictionary<Guid, (decimal ReturnedQtyBase, decimal RefundedAmount)>();

                var alreadyReturnedNonRefundedQtyByLine = await _returnWriteRepo.GetAlreadyReturnedNonRefundedQtyByInvoiceLineAsync(
                    organizationId,
                    invoice.InvoiceId,
                    ct) ?? new Dictionary<Guid, decimal>();

                decimal rawRefundAmount = ComputeAuthoritativeDeferredRefundAmount(
                    salesReturn,
                    invoice,
                    alreadyReturnedTotalsByLine,
                    alreadyReturnedNonRefundedQtyByLine);

                decimal maxInvoiceRefundable = Math.Round(
                    invoice.PaidAmount - invoice.RefundedAmount,
                    2,
                    MidpointRounding.AwayFromZero);

                decimal settledAmount = Math.Min(rawRefundAmount, maxInvoiceRefundable);
                if (settledAmount <= 0m)
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return Result<SalesReturnDto>.Failure(
                        ErrorCode.VALIDATION_ERROR,
                        ErrorMessages.ValidationError,
                        [new ApiErrorDetailDto("return_id", "Sales return has no remaining refundable balance.")]);
                }

                // 10. Capture pre-settlement snapshot, record cash refund, and transition return + invoice atomically.
                var beforeSettlementSnapshot = new
                {
                    salesReturn.ReturnId,
                    salesReturn.InvoiceId,
                    salesReturn.RefundStatus,
                    salesReturn.RefundAmount,
                    InvoiceRefundedAmount = invoice.RefundedAmount,
                    InvoicePaymentStatus = invoice.PaymentStatus
                };

                var now = _dateTimeProvider.UtcNow;
                var salesRefund = SalesRefund.CreateCashRefund(
                    organizationId: organizationId,
                    branchId: salesReturn.BranchId,
                    salesReturnId: salesReturn.ReturnId,
                    invoiceId: invoice.InvoiceId,
                    processedByEmployeeId: employeeId,
                    amount: settledAmount,
                    idempotencyKey: idempotencyKey,
                    refundedAt: now,
                    method: request.RefundMethod);

                salesReturn.SettleDeferredRefund(settledAmount);
                invoice.ApplyRefund(settledAmount, now);

                await _returnWriteRepo.AddSalesRefundAsync(salesRefund, ct);

                var (returnStockTxnId, scrapOutTxnId) = await _returnWriteRepo.GetLinkedReturnInventoryTxnIdsAsync(
                    organizationId,
                    salesReturn.ReturnId,
                    ct);

                var responseDto = BuildResultDto(salesReturn, salesRefund, returnStockTxnId, scrapOutTxnId);

                // 11. Record audit log, integration outbox, v1 sync outbox, and idempotency response inside the transaction.
                Guid auditLogId = await _auditLogger.LogWithIdAsync(
                    action: SettleRefundAuditAction,
                    entitySchema: "sales",
                    entityName: "SALES_RETURN",
                    entityId: salesReturn.ReturnId,
                    beforeData: beforeSettlementSnapshot,
                    afterData: new { sales_return = responseDto, note = normalizedNote },
                    branchId: salesReturn.BranchId,
                    ct: ct);

                await _outbox.EnqueueAsync(RefundSettledOutboxTopic, salesReturn.BranchId, responseDto, ct: ct);

                var syncPayload = BuildSettleRefundSyncPayload(
                    salesReturn,
                    salesRefund,
                    normalizedNote,
                    auditLogId,
                    beforeSettlementSnapshot,
                    responseDto,
                    now);

                await _syncOutboxWriter.EnqueueAsync(
                    salesReturn.BranchId,
                    SyncOperationType.SETTLE_SALES_RETURN_REFUND,
                    salesReturn.ReturnId,
                    syncPayload,
                    payloadVersion: SyncPayloadVersions.SupportedPayloadVersion,
                    ct: ct);

                await _idempotency.PersistResponseAsync<object, SalesReturnDto>(
                    SettleRefundIdempotencyScope,
                    idempotencyKey,
                    salesReturn.BranchId,
                    idempotencyPayload,
                    responseDto,
                    ct);

                await _unitOfWork.CommitTransactionAsync(ct);

                return Result<SalesReturnDto>.Success(responseDto);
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

    private async Task<Result<IReadOnlyList<SalesReturnLineRequest>>> ResolveReturnLineQuantitiesAsync(
        Guid organizationId,
        SalesInvoice invoice,
        IReadOnlyList<SalesReturnLineRequest> requestedLines,
        CancellationToken ct)
    {
        var distinctEnteredUomIds = requestedLines
            .Where(line => line.EnteredUomId.HasValue && line.EnteredUomId.Value != Guid.Empty)
            .Select(line => line.EnteredUomId!.Value)
            .Distinct()
            .ToArray();

        if (distinctEnteredUomIds.Length == 0)
        {
            return Result<IReadOnlyList<SalesReturnLineRequest>>.Success(requestedLines);
        }

        var loadedUoms = await _productUomRepo.GetByIdsAsync(organizationId, distinctEnteredUomIds, ct)
            ?? Array.Empty<ProductUom>();
        var uomsById = loadedUoms.ToDictionary(uom => uom.ProductUomId);
        var invoiceLinesById = invoice.Lines.ToDictionary(line => line.InvoiceLineId);

        var resolvedLines = new List<SalesReturnLineRequest>(requestedLines.Count);
        var errors = new List<ApiErrorDetailDto>();

        for (int index = 0; index < requestedLines.Count; index++)
        {
            var line = requestedLines[index];
            if (!line.EnteredUomId.HasValue)
            {
                resolvedLines.Add(line);
                continue;
            }

            string prefix = $"lines[{index}]";
            if (!invoiceLinesById.TryGetValue(line.InvoiceLineId, out var invoiceLine))
            {
                errors.Add(new ApiErrorDetailDto(
                    $"{prefix}.invoice_line_id",
                    $"Invoice line {line.InvoiceLineId} does not belong to invoice {invoice.InvoiceId}."));
                continue;
            }

            // Allow inactive/historical UOMs only when they match the invoice line's original sold ProductUomId
            // so past invoices remain returnable after catalog UOM updates.
            if (!uomsById.TryGetValue(line.EnteredUomId.Value, out var productUom)
                || productUom.ProductId != invoiceLine.ProductId
                || (!productUom.IsActive && productUom.ProductUomId != invoiceLine.ProductUomId))
            {
                errors.Add(new ApiErrorDetailDto(
                    $"{prefix}.entered_uom_id",
                    "EnteredUomId must belong to the invoice line's product and be active (or match the originally sold UOM)."));
                continue;
            }

            decimal conversionToBase = productUom.ConversionToBase;
            decimal resolvedQuantityBase = Math.Round(
                line.EnteredQty!.Value * conversionToBase,
                SalesReturnValidators.MaxQuantityDecimalPlaces,
                MidpointRounding.AwayFromZero);

            if (resolvedQuantityBase <= 0m)
            {
                errors.Add(new ApiErrorDetailDto(
                    $"{prefix}.entered_qty",
                    "Resolved base quantity must be greater than zero."));
                continue;
            }

            resolvedLines.Add(line with { QuantityBase = resolvedQuantityBase });
        }

        if (errors.Count > 0)
        {
            return Result<IReadOnlyList<SalesReturnLineRequest>>.Failure(
                ErrorCode.VALIDATION_ERROR,
                ErrorMessages.ValidationError,
                errors);
        }

        return Result<IReadOnlyList<SalesReturnLineRequest>>.Success(resolvedLines);
    }

    private static decimal ComputeAuthoritativeDeferredRefundAmount(
        SalesReturn salesReturn,
        SalesInvoice invoice,
        IReadOnlyDictionary<Guid, (decimal ReturnedQtyBase, decimal RefundedAmount)> alreadyReturnedTotalsByLine,
        IReadOnlyDictionary<Guid, decimal> alreadyReturnedNonRefundedQtyByLine)
    {
        decimal explicitLineRefundSum = Math.Round(
            salesReturn.Lines.Sum(line => line.RefundAmount),
            2,
            MidpointRounding.AwayFromZero);

        if (explicitLineRefundSum > 0m)
        {
            return explicitLineRefundSum;
        }

        var invoiceLinesById = invoice.Lines.ToDictionary(line => line.InvoiceLineId);
        decimal totalRefund = 0m;

        foreach (var returnLineGroup in salesReturn.Lines.GroupBy(line => line.InvoiceLineId))
        {
            if (!invoiceLinesById.TryGetValue(returnLineGroup.Key, out var invoiceLine) || invoiceLine.QuantityBase <= 0m)
            {
                continue;
            }

            decimal returnQtyForLine = returnLineGroup.Sum(line => line.QuantityBase);
            var (totalReturnedQty, priorRefunded) = alreadyReturnedTotalsByLine.TryGetValue(invoiceLine.InvoiceLineId, out var priorTotals)
                ? priorTotals
                : (returnQtyForLine, 0m);

            decimal allNonRefundedQty = alreadyReturnedNonRefundedQtyByLine.TryGetValue(invoiceLine.InvoiceLineId, out var nonRefQty)
                ? nonRefQty
                : returnQtyForLine;
            // Exclude THIS return's quantity from other unrefunded returns on the same invoice line.
            decimal otherUnrefundedQty = Math.Max(0m, allNonRefundedQty - returnQtyForLine);

            decimal refundableLineCap = otherUnrefundedQty == 0m
                ? invoiceLine.LineTotal
                : Math.Round(invoiceLine.LineTotal * ((invoiceLine.QuantityBase - otherUnrefundedQty) / invoiceLine.QuantityBase), 2, MidpointRounding.AwayFromZero);
            decimal maxLineRefundRemaining = Math.Max(0m, Math.Round(refundableLineCap - priorRefunded, 2, MidpointRounding.AwayFromZero));

            decimal rawLineRefund = totalReturnedQty == invoiceLine.QuantityBase && otherUnrefundedQty == 0m
                ? maxLineRefundRemaining
                : Math.Round(invoiceLine.LineTotal * (returnQtyForLine / invoiceLine.QuantityBase), 2, MidpointRounding.AwayFromZero);

            totalRefund += Math.Clamp(rawLineRefund, 0m, maxLineRefundRemaining);
        }

        return Math.Round(totalRefund, 2, MidpointRounding.AwayFromZero);
    }

    private SettleSalesReturnRefundSyncPayloadV1 BuildSettleRefundSyncPayload(
        SalesReturn salesReturn,
        SalesRefund salesRefund,
        string? note,
        Guid auditLogId,
        object beforeSettlementSnapshot,
        SalesReturnDto responseDto,
        DateTimeOffset settledAt)
    {
        var refundFact = new SyncSalesRefundFactV1(
            RefundId: salesRefund.RefundId,
            OrganizationId: salesRefund.OrganizationId,
            BranchId: salesRefund.BranchId,
            SalesReturnId: salesRefund.SalesReturnId,
            InvoiceId: salesRefund.InvoiceId,
            ProcessedByEmployeeId: salesRefund.ProcessedByEmployeeId,
            Amount: salesRefund.Amount,
            Method: salesRefund.Method,
            IdempotencyKey: salesRefund.IdempotencyKey,
            RefundedAt: salesRefund.RefundedAt);

        var auditFact = new SyncAuditFactDto(
            AuditLogId: auditLogId,
            ActorUserId: _currentUser.UserId,
            ActorEmployeeId: _currentUser.EmployeeId,
            ActorType: _currentUser.IsAuthenticated ? AuditActorType.USER : AuditActorType.SYSTEM,
            Action: SettleRefundAuditAction,
            EntitySchema: "sales",
            EntityName: "SALES_RETURN",
            EntityId: salesReturn.ReturnId,
            SourcePromptId: null,
            TraceId: _currentUser.TraceId ?? string.Empty,
            CreatedAt: settledAt,
            BeforeData: AuditLogger.SerializeAuditPayload(beforeSettlementSnapshot),
            AfterData: AuditLogger.SerializeAuditPayload(new { sales_return = responseDto, note }));

        return new SettleSalesReturnRefundSyncPayloadV1(
            SalesReturnId: salesReturn.ReturnId,
            InvoiceId: salesReturn.InvoiceId,
            SalesRefund: refundFact,
            Note: note,
            Audit: auditFact);
    }

    private static object CreateBeforeInvoiceSnapshot(SalesInvoice invoice) =>
        new
        {
            invoice.InvoiceId,
            invoice.OrganizationId,
            invoice.BranchId,
            invoice.SalesOrderId,
            invoice.InvoiceNo,
            invoice.Status,
            invoice.CurrencyCode,
            invoice.Subtotal,
            invoice.DiscountTotal,
            invoice.TaxTotal,
            invoice.GrandTotal,
            invoice.PaidAmount,
            invoice.RefundedAmount,
            invoice.PaymentStatus,
            invoice.IssuedAt,
            invoice.CreatedAt,
            invoice.UpdatedAt,
            Lines = invoice.Lines
                .OrderBy(line => line.InvoiceLineId)
                .Select(line => new
                {
                    line.InvoiceLineId,
                    line.SourceOrderLineId,
                    line.ProductId,
                    line.ProductUomId,
                    line.EnteredQty,
                    line.ConversionSnapshot,
                    line.QuantityBase,
                    line.UnitPriceSnapshot,
                    line.DiscountAmount,
                    line.TaxRateSnapshot,
                    line.NetAmount,
                    line.TaxAmount,
                    line.LineTotal,
                    line.UnitCostSnapshot
                })
                .ToList()
        };

    private static SalesReturnDto BuildResultDto(
        SalesReturn salesReturn,
        SalesRefund? salesRefund,
        Guid? returnStockTxnId,
        Guid? scrapOutTxnId)
    {
        SalesRefundDto? refundDto = salesRefund is null
            ? null
            : new SalesRefundDto(
                RefundId: salesRefund.RefundId,
                SalesReturnId: salesRefund.SalesReturnId,
                InvoiceId: salesRefund.InvoiceId,
                BranchId: salesRefund.BranchId,
                ProcessedByEmployeeId: salesRefund.ProcessedByEmployeeId,
                Amount: salesRefund.Amount,
                Method: salesRefund.Method,
                IdempotencyKey: salesRefund.IdempotencyKey,
                RefundedAt: salesRefund.RefundedAt);

        var lineDtos = salesReturn.Lines
            .Select(line => new SalesReturnLineDto(
                ReturnLineId: line.ReturnLineId,
                InvoiceLineId: line.InvoiceLineId,
                ProductId: line.ProductId,
                BatchId: line.BatchId,
                DestinationLocationId: line.DestinationLocationId,
                QuantityBase: line.QuantityBase,
                RefundAmount: line.RefundAmount,
                Disposition: line.Disposition))
            .ToList();

        return new SalesReturnDto(
            ReturnId: salesReturn.ReturnId,
            OrganizationId: salesReturn.OrganizationId,
            BranchId: salesReturn.BranchId,
            InvoiceId: salesReturn.InvoiceId,
            ReturnNo: salesReturn.ReturnNo,
            Status: salesReturn.Status,
            ReasonCode: salesReturn.ReasonCode,
            ReceivedByEmployeeId: salesReturn.ReceivedByEmployeeId,
            ApprovedByEmployeeId: salesReturn.ApprovedByEmployeeId,
            RefundAmount: salesReturn.RefundAmount,
            RefundStatus: salesReturn.RefundStatus,
            IdempotencyKey: salesReturn.IdempotencyKey,
            ReceivedAt: salesReturn.ReceivedAt,
            ReturnStockTxnId: returnStockTxnId,
            ScrapOutTxnId: scrapOutTxnId,
            Refund: refundDto,
            Lines: lineDtos);
    }

    private PostSalesReturnSyncPayloadV1 BuildSyncPayload(
        SalesReturn salesReturn,
        SalesRefund? salesRefund,
        InventoryTxn returnInTxn,
        InventoryTxn? scrapOutTxn,
        IReadOnlyDictionary<Guid, InventoryBatch> batchesById,
        Guid auditLogId,
        object beforeInvoiceSnapshot,
        SalesReturnDto responseDto,
        DateTimeOffset receivedAt)
    {
        var returnFact = new SyncSalesReturnFactV1(
            ReturnId: salesReturn.ReturnId,
            OrganizationId: salesReturn.OrganizationId,
            InvoiceId: salesReturn.InvoiceId,
            BranchId: salesReturn.BranchId,
            ReceivedByEmployeeId: salesReturn.ReceivedByEmployeeId,
            ApprovedByEmployeeId: salesReturn.ApprovedByEmployeeId,
            ReturnNo: salesReturn.ReturnNo,
            Status: salesReturn.Status,
            ReasonCode: salesReturn.ReasonCode,
            RefundAmount: salesReturn.RefundAmount,
            RefundStatus: salesReturn.RefundStatus,
            IdempotencyKey: salesReturn.IdempotencyKey,
            ReceivedAt: salesReturn.ReceivedAt,
            Lines: salesReturn.Lines
                .Select(line => new SyncSalesReturnLineFactV1(
                    ReturnLineId: line.ReturnLineId,
                    InvoiceLineId: line.InvoiceLineId,
                    ProductId: line.ProductId,
                    BatchId: line.BatchId,
                    DestinationLocationId: line.DestinationLocationId,
                    QuantityBase: line.QuantityBase,
                    RefundAmount: line.RefundAmount,
                    Disposition: line.Disposition))
                .ToList());

        SyncSalesRefundFactV1? refundFact = salesRefund is null
            ? null
            : new SyncSalesRefundFactV1(
                RefundId: salesRefund.RefundId,
                OrganizationId: salesRefund.OrganizationId,
                BranchId: salesRefund.BranchId,
                SalesReturnId: salesRefund.SalesReturnId,
                InvoiceId: salesRefund.InvoiceId,
                ProcessedByEmployeeId: salesRefund.ProcessedByEmployeeId,
                Amount: salesRefund.Amount,
                Method: salesRefund.Method,
                IdempotencyKey: salesRefund.IdempotencyKey,
                RefundedAt: salesRefund.RefundedAt);

        var returnStockTxnFact = BuildInventoryTxnFact(returnInTxn, batchesById, receivedAt);
        SyncInventoryTxnFactV1? scrapOutTxnFact = scrapOutTxn is null
            ? null
            : BuildInventoryTxnFact(scrapOutTxn, batchesById, receivedAt);

        var auditFact = new SyncAuditFactDto(
            AuditLogId: auditLogId,
            ActorUserId: _currentUser.UserId,
            ActorEmployeeId: _currentUser.EmployeeId,
            ActorType: _currentUser.IsAuthenticated ? AuditActorType.USER : AuditActorType.SYSTEM,
            Action: AuditAction,
            EntitySchema: "sales",
            EntityName: "SALES_RETURN",
            EntityId: salesReturn.ReturnId,
            SourcePromptId: null,
            TraceId: _currentUser.TraceId ?? string.Empty,
            CreatedAt: receivedAt,
            BeforeData: AuditLogger.SerializeAuditPayload(beforeInvoiceSnapshot),
            AfterData: AuditLogger.SerializeAuditPayload(responseDto));

        return new PostSalesReturnSyncPayloadV1(
            SalesReturn: returnFact,
            SalesRefund: refundFact,
            ReturnStockTxn: returnStockTxnFact,
            ScrapOutTxn: scrapOutTxnFact,
            Audit: auditFact);
    }

    private static SyncInventoryTxnFactV1 BuildInventoryTxnFact(
        InventoryTxn inventoryTxn,
        IReadOnlyDictionary<Guid, InventoryBatch> batchesById,
        DateTimeOffset postedAt)
    {
        var lineFacts = inventoryTxn.Lines
            .Select(line =>
            {
                var resolvedBatch = batchesById.TryGetValue(line.BatchId, out var batchFromLookup)
                    ? batchFromLookup
                    : line.Batch;

                if (resolvedBatch is null || string.IsNullOrWhiteSpace(resolvedBatch.BatchNumber))
                {
                    throw new InvalidOperationException(
                        $"InventoryBatch '{line.BatchId}' for {inventoryTxn.TransactionType} line was not found in organization '{inventoryTxn.OrganizationId}'.");
                }

                return new SyncInventoryTxnLineFactV1(
                    InventoryTxnLineId: line.InventoryTxnLineId,
                    ProductId: line.ProductId,
                    LocationId: line.LocationId,
                    BatchId: line.BatchId,
                    BatchNumber: resolvedBatch.BatchNumber,
                    ManufacturedOn: resolvedBatch.ManufacturedOn,
                    ExpiresOn: resolvedBatch.ExpiresOn,
                    ProductUomId: line.ProductUomId,
                    EnteredQty: line.EnteredQty,
                    ConversionSnapshot: line.ConversionSnapshot,
                    QuantityDeltaBase: line.QuantityDeltaBase,
                    UnitCostBase: line.UnitCostBase,
                    SalesOrderLineId: line.SalesOrderLineId,
                    SalesReturnLineId: line.SalesReturnLineId);
            })
            .ToList();

        return new SyncInventoryTxnFactV1(
            InventoryTxnId: inventoryTxn.InventoryTxnId,
            OrganizationId: inventoryTxn.OrganizationId,
            BranchId: inventoryTxn.BranchId,
            TransactionNo: inventoryTxn.TransactionNo,
            TransactionType: inventoryTxn.TransactionType,
            Status: inventoryTxn.Status,
            ReasonCode: inventoryTxn.ReasonCode,
            Note: inventoryTxn.Note,
            IdempotencyKey: inventoryTxn.IdempotencyKey,
            CreatedByEmployeeId: inventoryTxn.CreatedByEmployeeId,
            ReversesInventoryTxnId: inventoryTxn.ReversesInventoryTxnId,
            SalesOrderId: inventoryTxn.SalesOrderId,
            SalesReturnId: inventoryTxn.SalesReturnId,
            CreatedAt: inventoryTxn.CreatedAt,
            PostedAt: inventoryTxn.PostedAt ?? postedAt,
            Lines: lineFacts);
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

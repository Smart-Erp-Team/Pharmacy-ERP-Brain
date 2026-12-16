using PharmacyERP.Application.Features.Integration.Services.Implementations;
using PharmacyERP.Application.Features.Purchasing.DTOs;
using PharmacyERP.Application.Features.Purchasing.Repositories.Interfaces;
using PharmacyERP.Application.Features.Purchasing.Services.Interfaces;
using PharmacyERP.Application.Features.Purchasing.Utilities;
using PharmacyERP.Application.Features.Purchasing.Validators;

namespace PharmacyERP.Application.Features.Purchasing.Services.Implementations;

/// <summary>
/// Atomically receives accepted and rejected stock against an ordered or partially received
/// <see cref="PurchaseOrder"/> in <see cref="ErpRuntimeMode.BranchLocal"/> mode, enforcing
/// shelf-life RBAC, deterministic batch creation, pro-rata landed cost release, 4-decimal WAC,
/// ordered <c>(LocationId, BatchId)</c> stock locking, ledger trigger safety (<c>DRAFT -> SaveChanges -> POSTED</c>),
/// audit logging, outbox, v1 sync outbox, idempotency, and 3-attempt transient concurrency retry.
/// </summary>
public sealed class PurchaseReceivingService : IPurchaseReceivingService
{
    private const string IdempotencyScope = "purchasing.po.receive";
    private const string OutboxTopic = "purchasing.po.received";
    private const string AuditAction = "PO_RECEIVED";
    private const string CancelIdempotencyScope = "purchasing.po.cancel-remaining";
    private const string CancelOutboxTopic = "purchasing.po.remaining_cancelled";
    private const string CancelAuditAction = "PO_REMAINING_CANCELLED";
    private const string AuditSchema = "purchasing";
    private const string AuditEntityName = "PURCHASE_ORDER";
    private const int MaxConcurrencyRetryAttempts = 3;

    private readonly IPurchaseReceivingRepository _purchaseReceivingRepository;
    private readonly IOrganizationRepository _organizationRepository;
    private readonly IInventoryLocationRepository _inventoryLocationRepository;
    private readonly IProductRepository _productRepository;
    private readonly IProductUomRepository _productUomRepository;
    private readonly IInventoryBatchRepository _inventoryBatchRepository;
    private readonly IStockBalanceRepository _stockBalanceRepository;
    private readonly IInventoryTxnRepository _inventoryTxnRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUser _currentUser;
    private readonly IRuntimeModeProvider _runtimeModeProvider;
    private readonly IDateTimeProvider _dateTimeProvider;
    private readonly IIdempotencyService _idempotencyService;
    private readonly IOutboxService _outboxService;
    private readonly IAuditLogger _auditLogger;
    private readonly ISyncOutboxWriter _syncOutboxWriter;

    public PurchaseReceivingService(
        IPurchaseReceivingRepository purchaseReceivingRepository,
        IOrganizationRepository organizationRepository,
        IInventoryLocationRepository inventoryLocationRepository,
        IProductRepository productRepository,
        IProductUomRepository productUomRepository,
        IInventoryBatchRepository inventoryBatchRepository,
        IStockBalanceRepository stockBalanceRepository,
        IInventoryTxnRepository inventoryTxnRepository,
        IUnitOfWork unitOfWork,
        ITenantContext tenantContext,
        ICurrentUser currentUser,
        IRuntimeModeProvider runtimeModeProvider,
        IDateTimeProvider dateTimeProvider,
        IIdempotencyService idempotencyService,
        IOutboxService outboxService,
        IAuditLogger auditLogger,
        ISyncOutboxWriter syncOutboxWriter)
    {
        ArgumentNullException.ThrowIfNull(purchaseReceivingRepository);
        ArgumentNullException.ThrowIfNull(organizationRepository);
        ArgumentNullException.ThrowIfNull(inventoryLocationRepository);
        ArgumentNullException.ThrowIfNull(productRepository);
        ArgumentNullException.ThrowIfNull(productUomRepository);
        ArgumentNullException.ThrowIfNull(inventoryBatchRepository);
        ArgumentNullException.ThrowIfNull(stockBalanceRepository);
        ArgumentNullException.ThrowIfNull(inventoryTxnRepository);
        ArgumentNullException.ThrowIfNull(unitOfWork);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(currentUser);
        ArgumentNullException.ThrowIfNull(runtimeModeProvider);
        ArgumentNullException.ThrowIfNull(dateTimeProvider);
        ArgumentNullException.ThrowIfNull(idempotencyService);
        ArgumentNullException.ThrowIfNull(outboxService);
        ArgumentNullException.ThrowIfNull(auditLogger);
        ArgumentNullException.ThrowIfNull(syncOutboxWriter);

        _purchaseReceivingRepository = purchaseReceivingRepository;
        _organizationRepository = organizationRepository;
        _inventoryLocationRepository = inventoryLocationRepository;
        _productRepository = productRepository;
        _productUomRepository = productUomRepository;
        _inventoryBatchRepository = inventoryBatchRepository;
        _stockBalanceRepository = stockBalanceRepository;
        _inventoryTxnRepository = inventoryTxnRepository;
        _unitOfWork = unitOfWork;
        _tenantContext = tenantContext;
        _currentUser = currentUser;
        _runtimeModeProvider = runtimeModeProvider;
        _dateTimeProvider = dateTimeProvider;
        _idempotencyService = idempotencyService;
        _outboxService = outboxService;
        _auditLogger = auditLogger;
        _syncOutboxWriter = syncOutboxWriter;
    }

    /// <inheritdoc />
    public async Task<Result<PurchaseReceiptResultDto>> ReceiveAsync(
        Guid purchaseOrderId,
        ReceivePurchaseOrderRequest request,
        CancellationToken ct = default)
    {
        // 1. Receiving mutations are strictly BranchLocal-only.
        if (_runtimeModeProvider.CurrentMode != ErpRuntimeMode.BranchLocal)
        {
            return Result<PurchaseReceiptResultDto>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
        }

        // 2. Enforce tenant binding, employee actor binding, and PurchasingOperationsAccess RBAC (Admin/Pharmacist only).
        var actorFailure = ValidateAuthorizedActor<PurchaseReceiptResultDto>(out Guid organizationId);
        if (actorFailure is not null)
        {
            return actorFailure;
        }

        // 3. Validate structural request shape and snake_case field rules before touching persistence.
        var validationErrors = PurchaseReceivingAndVendorReturnValidators.ValidateReceive(request);
        if (validationErrors.Count > 0)
        {
            return Result<PurchaseReceiptResultDto>.Failure(
                ErrorCode.VALIDATION_ERROR,
                ErrorMessages.ValidationError,
                validationErrors);
        }

        if (purchaseOrderId == Guid.Empty)
        {
            return Result<PurchaseReceiptResultDto>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
        }

        Guid employeeId = _currentUser.EmployeeId!.Value;
        string idempotencyKey = request.IdempotencyKey!.Trim();
        string? normalizedNote = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
        string? normalizedSupplierInvoiceNo = string.IsNullOrWhiteSpace(request.SupplierInvoiceNo)
            ? null
            : request.SupplierInvoiceNo.Trim();

        var normalizedRequest = request with
        {
            SupplierInvoiceNo = normalizedSupplierInvoiceNo,
            Note = normalizedNote,
            IdempotencyKey = idempotencyKey
        };
        var idempotencyPayload = new { PurchaseOrderId = purchaseOrderId, Request = normalizedRequest };

        // Retry loop recovers from optimistic row_version conflicts and PostgreSQL 40001/40P01 serialization/deadlocks.
        for (int attempt = 1; ; attempt++)
        {
            await _unitOfWork.BeginTransactionAsync(ct);

            try
            {
                // 4. Lock target PURCHASE_ORDER and its lines with FOR UPDATE inside the tenant-bound transaction.
                var purchaseOrder = await _purchaseReceivingRepository.GetPurchaseOrderWithLinesForUpdateAsync(
                    organizationId,
                    purchaseOrderId,
                    ct);
                if (purchaseOrder is null)
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return Result<PurchaseReceiptResultDto>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
                }

                // 5. Enforce branch access and BranchLocal enrolled-branch boundary.
                if (!_currentUser.CanAccessBranch(purchaseOrder.BranchId))
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return Result<PurchaseReceiptResultDto>.Failure(ErrorCode.FORBIDDEN_BRANCH, ErrorMessages.ForbiddenBranch);
                }

                if (_runtimeModeProvider.EnrolledBranchId.HasValue
                    && _runtimeModeProvider.EnrolledBranchId.Value != Guid.Empty
                    && purchaseOrder.BranchId != _runtimeModeProvider.EnrolledBranchId.Value)
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return Result<PurchaseReceiptResultDto>.Failure(ErrorCode.FORBIDDEN_BRANCH, ErrorMessages.ForbiddenBranch);
                }

                // 6. Check idempotency inside the transaction (replay returns cached DTO; hash mismatch returns 409).
                try
                {
                    var idempotencyResult = await _idempotencyService.CheckAsync<object, PurchaseReceiptResultDto>(
                        IdempotencyScope,
                        idempotencyKey,
                        purchaseOrder.BranchId,
                        idempotencyPayload,
                        ct);

                    if (idempotencyResult.IsReplay && idempotencyResult.ReplayedResponse is not null)
                    {
                        await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                        return Result<PurchaseReceiptResultDto>.Success(idempotencyResult.ReplayedResponse);
                    }
                }
                catch (IntegrationDomainException exception) when (string.Equals(exception.Message, "IDEMPOTENCY_MISMATCH", StringComparison.OrdinalIgnoreCase))
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return Result<PurchaseReceiptResultDto>.Failure(ErrorCode.IDEMPOTENCY_MISMATCH, ErrorMessages.IdempotencyMismatch);
                }

                // 7. Only ORDERED or PARTIALLY_RECEIVED purchase orders can receive stock.
                if (purchaseOrder.Status is not (PurchaseOrderStatus.ORDERED or PurchaseOrderStatus.PARTIALLY_RECEIVED))
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return Result<PurchaseReceiptResultDto>.Failure(
                        ErrorCode.INVALID_STATE_TRANSITION,
                        ErrorMessages.InvalidStateTransition);
                }

                // 8. Validate received_on against the organization's current business date.
                var organization = await _organizationRepository.GetByIdAsync(organizationId, ct);
                if (organization is null)
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return Result<PurchaseReceiptResultDto>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
                }

                var organizationBusinessDate = _dateTimeProvider.GetOrganizationBusinessDate(organization.TimeZoneId);
                if (request.ReceivedOn > organizationBusinessDate)
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return Result<PurchaseReceiptResultDto>.Failure(
                        ErrorCode.VALIDATION_ERROR,
                        ErrorMessages.ValidationError,
                        [new ApiErrorDetailDto("received_on", "ReceivedOn cannot be in the future relative to the organization business date.")]);
                }

                // 9. Batch-fetch and validate header and line-level inventory locations within the PO's branch.
                var distinctLocationIds = request.Lines
                    .Where(line => line.LocationId.HasValue)
                    .Select(line => line.LocationId!.Value)
                    .Append(request.LocationId)
                    .Distinct()
                    .ToArray();

                var locationsById = (await _inventoryLocationRepository.GetByIdsAsync(
                        organizationId,
                        purchaseOrder.BranchId,
                        distinctLocationIds,
                        ct) ?? Array.Empty<InventoryLocation>())
                    .ToDictionary(location => location.LocationId);

                if (!locationsById.TryGetValue(request.LocationId, out var headerLocation))
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return Result<PurchaseReceiptResultDto>.Failure(
                        ErrorCode.NOT_FOUND,
                        ErrorMessages.LocationNotFound,
                        [new ApiErrorDetailDto("location_id", ErrorMessages.LocationNotFound)]);
                }

                if (!headerLocation.IsActive)
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return Result<PurchaseReceiptResultDto>.Failure(
                        ErrorCode.VALIDATION_ERROR,
                        ErrorMessages.ValidationError,
                        [new ApiErrorDetailDto("location_id", "Target inventory location is inactive.")]);
                }

                for (int i = 0; i < request.Lines.Count; i++)
                {
                    var lineLocationId = request.Lines[i].LocationId;
                    if (!lineLocationId.HasValue)
                    {
                        continue;
                    }

                    if (!locationsById.TryGetValue(lineLocationId.Value, out var lineLocation))
                    {
                        await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                        return Result<PurchaseReceiptResultDto>.Failure(
                            ErrorCode.NOT_FOUND,
                            ErrorMessages.LocationNotFound,
                            [new ApiErrorDetailDto($"lines[{i}].location_id", ErrorMessages.LocationNotFound)]);
                    }

                    if (!lineLocation.IsActive)
                    {
                        await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                        return Result<PurchaseReceiptResultDto>.Failure(
                            ErrorCode.VALIDATION_ERROR,
                            ErrorMessages.ValidationError,
                            [new ApiErrorDetailDto($"lines[{i}].location_id", "Target inventory location is inactive.")]);
                    }
                }

                // 10. Batch-fetch products, entered UOMs, and active base UOMs, then validate all lines before any write.
                var distinctProductIds = purchaseOrder.Lines
                    .Select(line => line.ProductId)
                    .Concat(request.Lines.Select(line => line.ProductId))
                    .Distinct()
                    .ToArray();

                var productsById = (await _productRepository.GetByIdsAsync(organizationId, distinctProductIds, ct)
                        ?? Array.Empty<Product>())
                    .ToDictionary(product => product.ProductId);

                var distinctUomIds = request.Lines
                    .Select(line => line.ProductUomId)
                    .Distinct()
                    .ToArray();

                var enteredUomsById = (await _productUomRepository.GetByIdsAsync(organizationId, distinctUomIds, ct)
                        ?? Array.Empty<ProductUom>())
                    .ToDictionary(uom => uom.ProductUomId);

                var activeBaseUomsByProductId = (await _productUomRepository.GetActiveBaseUomsByProductIdsAsync(
                        organizationId,
                        distinctProductIds,
                        ct) ?? Array.Empty<ProductUom>())
                    .Where(uom => uom.IsBase && uom.IsActive && uom.ConversionToBase == 1m)
                    .GroupBy(uom => uom.ProductId)
                    .ToDictionary(group => group.Key, group => group.First());

                var lineValidationResult = await ValidateAndPlanLinesAsync(
                    organizationId,
                    purchaseOrder,
                    request,
                    productsById,
                    enteredUomsById,
                    activeBaseUomsByProductId,
                    ct);

                if (!lineValidationResult.IsSuccess || lineValidationResult.Value is null)
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return Result<PurchaseReceiptResultDto>.Failure(
                        lineValidationResult.ErrorCode ?? ErrorCode.VALIDATION_ERROR,
                        lineValidationResult.ErrorMessage ?? ErrorMessages.ValidationError,
                        lineValidationResult.ErrorDetails);
                }

                var plannedLines = lineValidationResult.Value;

                // 11. Verify existing batches and deterministically upsert missing batches before locking STOCK_BALANCE.
                var acceptedBatchSpecs = plannedLines
                    .Where(plan => plan.AcceptedQtyBase > 0m)
                    .GroupBy(plan => plan.BatchId)
                    .Select(group =>
                    {
                        var first = group.First();
                        return (
                            BatchId: first.BatchId,
                            ProductId: first.Product.ProductId,
                            BatchNumber: first.BatchNumber!,
                            ExpiresOn: first.ExpiresOn,
                            ManufacturedOn: first.ManufacturedOn,
                            LineIndex: first.LineIndex);
                    })
                    .ToList();

                var resolvedBatchesById = new Dictionary<Guid, InventoryBatch>(acceptedBatchSpecs.Count);

                if (acceptedBatchSpecs.Count > 0)
                {
                    var distinctBatchIds = acceptedBatchSpecs.Select(spec => spec.BatchId).ToArray();
                    var existingBatches = await _inventoryBatchRepository.GetByIdsAsync(organizationId, distinctBatchIds, ct)
                        ?? new Dictionary<Guid, InventoryBatch>();

                    var missingBatchRequests = new List<(Guid ProductId, string BatchNumber, DateOnly? ExpiresOn, DateOnly? ManufacturedOn)>();
                    var missingSpecs = new List<(Guid BatchId, DateOnly? ManufacturedOn, int LineIndex)>();

                    foreach (var spec in acceptedBatchSpecs)
                    {
                        if (existingBatches.TryGetValue(spec.BatchId, out var existingBatch))
                        {
                            // Blueprint §8.9.3: when a batch already exists locally on BranchLocal, an omitted (null)
                            // ManufacturedOn inherits existingBatch.ManufacturedOn into SyncInventoryTxnLineFactV1;
                            // explicit mismatches are rejected immediately, and any un-pulled cross-branch mismatch
                            // surfaces deterministically as BATCH_ATTRIBUTE_CONFLICT during Cloud replay.
                            if (spec.ManufacturedOn.HasValue && existingBatch.ManufacturedOn != spec.ManufacturedOn)
                            {
                                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                                return Result<PurchaseReceiptResultDto>.Failure(
                                    ErrorCode.CONFLICT,
                                    ErrorMessages.Conflict,
                                    [new ApiErrorDetailDto($"lines[{spec.LineIndex}].manufactured_on", "ManufacturedOn conflicts with the existing inventory batch.")]);
                            }

                            resolvedBatchesById[spec.BatchId] = existingBatch;
                        }
                        else
                        {
                            missingBatchRequests.Add((spec.ProductId, spec.BatchNumber, spec.ExpiresOn, spec.ManufacturedOn));
                            missingSpecs.Add((spec.BatchId, spec.ManufacturedOn, spec.LineIndex));
                        }
                    }

                    if (missingBatchRequests.Count > 0)
                    {
                        var upsertedBatches = await _inventoryBatchRepository.GetOrCreateBatchesAsync(
                            organizationId,
                            missingBatchRequests,
                            ct) ?? new Dictionary<Guid, InventoryBatch>();

                        foreach (var missingSpec in missingSpecs)
                        {
                            if (!upsertedBatches.TryGetValue(missingSpec.BatchId, out var upsertedBatch))
                            {
                                throw new InvalidOperationException(
                                    $"InventoryBatch '{missingSpec.BatchId}' was not returned by GetOrCreateBatchesAsync.");
                            }

                            // Re-check ManufacturedOn parity in case a concurrent transaction inserted the batch first.
                            if (missingSpec.ManufacturedOn.HasValue && upsertedBatch.ManufacturedOn != missingSpec.ManufacturedOn)
                            {
                                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                                return Result<PurchaseReceiptResultDto>.Failure(
                                    ErrorCode.CONFLICT,
                                    ErrorMessages.Conflict,
                                    [new ApiErrorDetailDto($"lines[{missingSpec.LineIndex}].manufactured_on", "ManufacturedOn conflicts with the existing inventory batch.")]);
                            }

                            resolvedBatchesById[missingSpec.BatchId] = upsertedBatch;
                        }

                        // Flush newly created INVENTORY_BATCH rows before acquiring STOCK_BALANCE FOR UPDATE locks.
                        await _unitOfWork.SaveChangesAsync(ct);
                    }
                }

                // 12. Lock all target STOCK_BALANCE rows deterministically by (LocationId ASC, BatchId ASC).
                var now = _dateTimeProvider.UtcNow;
                var distinctBalanceKeysOrdered = plannedLines
                    .Where(plan => plan.AcceptedQtyBase > 0m)
                    .Select(plan => (plan.EffectiveLocationId, plan.BatchId))
                    .Distinct()
                    .OrderBy(key => key.EffectiveLocationId)
                    .ThenBy(key => key.BatchId)
                    .ToArray();

                IReadOnlyDictionary<(Guid LocationId, Guid BatchId), StockBalance> lockedBalances =
                    distinctBalanceKeysOrdered.Length > 0
                        ? await _stockBalanceRepository.GetOrCreateForUpdateBatchAsync(
                            organizationId,
                            distinctBalanceKeysOrdered,
                            now,
                            ct) ?? new Dictionary<(Guid LocationId, Guid BatchId), StockBalance>()
                        : new Dictionary<(Guid LocationId, Guid BatchId), StockBalance>();

                // 13. Capture before-mutation PO snapshot for audit fidelity before applying receipt progress.
                var beforeData = CreateBeforePurchaseOrderSnapshot(purchaseOrder);

                // 14. Release pro-rata landed costs, apply WAC stock updates, and build DRAFT PURCHASE_RECEIPT ledger.
                var runningAcceptedByPoLine = purchaseOrder.Lines
                    .ToDictionary(line => line.PoLineId, line => line.ReceivedQtyBase);

                decimal totalAcceptedAcrossAllLines = plannedLines.Sum(plan => plan.AcceptedQtyBase);
                InventoryTxn? inventoryTxn = null;

                if (totalAcceptedAcrossAllLines > 0m)
                {
                    string txnNo = await _purchaseReceivingRepository.GenerateNextReceiptTxnNoAsync(
                        organizationId,
                        purchaseOrder.BranchId,
                        request.ReceivedOn,
                        ct);

                    inventoryTxn = InventoryTxn.CreateDraft(
                        organizationId: organizationId,
                        branchId: purchaseOrder.BranchId,
                        transactionNo: txnNo,
                        transactionType: InventoryTransactionType.PURCHASE_RECEIPT,
                        idempotencyKey: idempotencyKey,
                        createdByEmployeeId: employeeId,
                        now: now,
                        note: normalizedNote,
                        purchaseOrderId: purchaseOrder.PurchaseOrderId,
                        supplierInvoiceNo: normalizedSupplierInvoiceNo);
                }

                foreach (var plan in plannedLines)
                {
                    if (plan.AcceptedQtyBase <= 0m)
                    {
                        continue;
                    }

                    decimal effectiveBillableQty = plan.PoLine.OrderedQtyBase - plan.PoLine.CancelledQtyBase;
                    decimal priorAccepted = runningAcceptedByPoLine[plan.PoLine.PoLineId];
                    decimal priorReleased = effectiveBillableQty > 0m
                        ? Math.Round(plan.PoLine.AllocatedAdditionalCost * (priorAccepted / effectiveBillableQty), 2, MidpointRounding.AwayFromZero)
                        : 0m;

                    decimal newAcceptedTotal = priorAccepted + plan.AcceptedQtyBase;
                    decimal newReleased = newAcceptedTotal >= effectiveBillableQty
                        ? plan.PoLine.AllocatedAdditionalCost
                        : Math.Round(plan.PoLine.AllocatedAdditionalCost * (newAcceptedTotal / effectiveBillableQty), 2, MidpointRounding.AwayFromZero);

                    decimal releasedAdditionalCost = Math.Round(newReleased - priorReleased, 2, MidpointRounding.AwayFromZero);
                    // Round incoming unit cost to 4dp AwayFromZero identically across ledger, DTO, SyncFact, and WAC
                    // so BranchLocal and Cloud StockBalance.AverageUnitCost stay bit-for-bit identical.
                    decimal roundedIncomingUnitCostBase = Math.Round(
                        plan.PoLine.UnitCostBase + (releasedAdditionalCost / plan.AcceptedQtyBase),
                        4,
                        MidpointRounding.AwayFromZero);

                    runningAcceptedByPoLine[plan.PoLine.PoLineId] = newAcceptedTotal;

                    Guid txnLineId = Guid.NewGuid();
                    plan.InventoryTxnLineId = txnLineId;
                    plan.ReleasedAdditionalCost = releasedAdditionalCost;
                    plan.RoundedIncomingUnitCostBase = roundedIncomingUnitCostBase;
                    plan.IsCostAboveSellingPrice = plan.CurrentSellingPriceBase.HasValue
                        && roundedIncomingUnitCostBase > plan.CurrentSellingPriceBase.Value;

                    inventoryTxn!.AddLine(
                        productId: plan.Product.ProductId,
                        locationId: plan.EffectiveLocationId,
                        batchId: plan.BatchId,
                        productUomId: plan.BaseUomId,
                        enteredQty: plan.AcceptedQtyBase,
                        conversionSnapshot: 1m,
                        quantityDeltaBase: plan.AcceptedQtyBase,
                        unitCostBase: roundedIncomingUnitCostBase,
                        salesOrderLineId: null,
                        salesReturnLineId: null,
                        purchaseOrderLineId: plan.PoLine.PoLineId,
                        vendorReturnLineId: null,
                        inventoryTxnLineId: txnLineId);
                }

                // Apply WAC updates in deterministic (LocationId, BatchId, InventoryTxnLineId) order matching Cloud replay.
                foreach (var plan in plannedLines
                    .Where(candidate => candidate.AcceptedQtyBase > 0m)
                    .OrderBy(candidate => candidate.EffectiveLocationId)
                    .ThenBy(candidate => candidate.BatchId)
                    .ThenBy(candidate => candidate.InventoryTxnLineId))
                {
                    var stockBalance = lockedBalances[(plan.EffectiveLocationId, plan.BatchId)];
                    stockBalance.ApplyIncomingStock(plan.AcceptedQtyBase, plan.RoundedIncomingUnitCostBase, now);
                    plan.NewLocationBatchAvgCost = stockBalance.AverageUnitCost;
                }

                // 15. Persist DRAFT inventory transaction and lines before posting so PostgreSQL's line-immutability
                //     trigger validates parent status = 'DRAFT', then transition to POSTED atomically.
                if (inventoryTxn is not null)
                {
                    await _inventoryTxnRepository.AddAsync(inventoryTxn, ct);
                    await _unitOfWork.SaveChangesAsync(ct);
                    inventoryTxn.Post(now);
                }

                // 16. Aggregate accepted & rejected deltas per PO line and transition PO status.
                var aggregatedLineReceipts = new Dictionary<Guid, (decimal AcceptedQtyBase, decimal RejectedQtyBase)>();
                foreach (var plan in plannedLines)
                {
                    if (aggregatedLineReceipts.TryGetValue(plan.PoLine.PoLineId, out var existing))
                    {
                        aggregatedLineReceipts[plan.PoLine.PoLineId] = (
                            existing.AcceptedQtyBase + plan.AcceptedQtyBase,
                            existing.RejectedQtyBase + plan.RejectedQtyBase);
                    }
                    else
                    {
                        aggregatedLineReceipts[plan.PoLine.PoLineId] = (plan.AcceptedQtyBase, plan.RejectedQtyBase);
                    }
                }

                purchaseOrder.ApplyReceiptProgress(aggregatedLineReceipts, now);

                // 17. Build result DTO, audit after_data (including any Admin shelf-life overrides), outbox,
                //     v1 sync outbox payload, and idempotency persistence within the same atomic transaction.
                var resultDto = BuildResultDto(
                    purchaseOrder,
                    request,
                    normalizedSupplierInvoiceNo,
                    inventoryTxn,
                    plannedLines,
                    now);

                var shelfLifeOverrides = plannedLines
                    .Where(plan => plan.OverrideReason is not null)
                    .Select(plan => new
                    {
                        po_line_id = plan.PoLine.PoLineId,
                        batch_number = plan.BatchNumber,
                        expires_on = plan.ExpiresOn,
                        override_reason = plan.OverrideReason
                    })
                    .ToList();

                object afterData = shelfLifeOverrides.Count > 0
                    ? new
                    {
                        receipt = resultDto,
                        shelf_life_overrides = shelfLifeOverrides
                    }
                    : new
                    {
                        receipt = resultDto
                    };

                Guid auditLogId = await _auditLogger.LogWithIdAsync(
                    action: AuditAction,
                    entitySchema: AuditSchema,
                    entityName: AuditEntityName,
                    entityId: purchaseOrder.PurchaseOrderId,
                    beforeData: beforeData,
                    afterData: afterData,
                    branchId: purchaseOrder.BranchId,
                    ct: ct);

                await _outboxService.EnqueueAsync(
                    OutboxTopic,
                    purchaseOrder.BranchId,
                    resultDto,
                    ct: ct);

                var syncPayloadV1 = BuildSyncPayload(
                    purchaseOrder,
                    request.ReceivedOn,
                    now,
                    normalizedSupplierInvoiceNo,
                    plannedLines,
                    inventoryTxn,
                    resolvedBatchesById,
                    auditLogId,
                    beforeData,
                    afterData);

                await _syncOutboxWriter.EnqueueAsync(
                    purchaseOrder.BranchId,
                    SyncOperationType.RECEIVE_PURCHASE_ORDER,
                    purchaseOrder.PurchaseOrderId,
                    syncPayloadV1,
                    payloadVersion: SyncPayloadVersions.SupportedPayloadVersion,
                    ct: ct);

                await _idempotencyService.PersistResponseAsync<object, PurchaseReceiptResultDto>(
                    IdempotencyScope,
                    idempotencyKey,
                    purchaseOrder.BranchId,
                    idempotencyPayload,
                    resultDto,
                    ct);

                await _unitOfWork.CommitTransactionAsync(ct);

                return Result<PurchaseReceiptResultDto>.Success(resultDto);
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
    public async Task<Result<CancelRemainingPurchaseOrderResultDto>> CancelRemainingAsync(
        Guid purchaseOrderId,
        CancelPurchaseOrderRemainingRequest request,
        CancellationToken ct = default)
    {
        // 1. Purchase order cancellation mutations are strictly BranchLocal-only.
        if (_runtimeModeProvider.CurrentMode != ErpRuntimeMode.BranchLocal)
        {
            return Result<CancelRemainingPurchaseOrderResultDto>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
        }

        // 2. Enforce tenant binding, employee actor binding, and PurchasingOperationsAccess RBAC (Admin/Pharmacist only).
        var actorFailure = ValidateAuthorizedActor<CancelRemainingPurchaseOrderResultDto>(out Guid organizationId);
        if (actorFailure is not null)
        {
            return actorFailure;
        }

        // 3. Validate structural request shape and snake_case field rules before touching persistence.
        var validationErrors = PurchaseReceivingAndVendorReturnValidators.ValidateCancelRemaining(request);
        if (validationErrors.Count > 0)
        {
            return Result<CancelRemainingPurchaseOrderResultDto>.Failure(
                ErrorCode.VALIDATION_ERROR,
                ErrorMessages.ValidationError,
                validationErrors);
        }

        if (purchaseOrderId == Guid.Empty)
        {
            return Result<CancelRemainingPurchaseOrderResultDto>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
        }

        string idempotencyKey = request.IdempotencyKey!.Trim();
        string reasonCode = request.ReasonCode!.Trim();
        string? normalizedNote = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();

        var normalizedRequest = request with
        {
            ReasonCode = reasonCode,
            Note = normalizedNote,
            IdempotencyKey = idempotencyKey
        };
        var idempotencyPayload = new { PurchaseOrderId = purchaseOrderId, Request = normalizedRequest };

        // Retry loop recovers from optimistic row_version conflicts and PostgreSQL 40001/40P01 serialization/deadlocks.
        for (int attempt = 1; ; attempt++)
        {
            await _unitOfWork.BeginTransactionAsync(ct);

            try
            {
                // 4. Lock target PURCHASE_ORDER and its lines with FOR UPDATE inside the tenant-bound transaction.
                var purchaseOrder = await _purchaseReceivingRepository.GetPurchaseOrderWithLinesForUpdateAsync(
                    organizationId,
                    purchaseOrderId,
                    ct);
                if (purchaseOrder is null)
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return Result<CancelRemainingPurchaseOrderResultDto>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
                }

                // 5. Enforce branch access and BranchLocal enrolled-branch boundary.
                if (!_currentUser.CanAccessBranch(purchaseOrder.BranchId))
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return Result<CancelRemainingPurchaseOrderResultDto>.Failure(
                        ErrorCode.FORBIDDEN_BRANCH,
                        ErrorMessages.ForbiddenBranch);
                }

                if (_runtimeModeProvider.EnrolledBranchId.HasValue
                    && _runtimeModeProvider.EnrolledBranchId.Value != Guid.Empty
                    && purchaseOrder.BranchId != _runtimeModeProvider.EnrolledBranchId.Value)
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return Result<CancelRemainingPurchaseOrderResultDto>.Failure(
                        ErrorCode.FORBIDDEN_BRANCH,
                        ErrorMessages.ForbiddenBranch);
                }

                // 6. Check idempotency inside the transaction (replay returns cached DTO; hash mismatch returns 409).
                try
                {
                    var idempotencyResult = await _idempotencyService.CheckAsync<object, CancelRemainingPurchaseOrderResultDto>(
                        CancelIdempotencyScope,
                        idempotencyKey,
                        purchaseOrder.BranchId,
                        idempotencyPayload,
                        ct);

                    if (idempotencyResult.IsReplay && idempotencyResult.ReplayedResponse is not null)
                    {
                        await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                        return Result<CancelRemainingPurchaseOrderResultDto>.Success(idempotencyResult.ReplayedResponse);
                    }
                }
                catch (IntegrationDomainException exception) when (string.Equals(exception.Message, "IDEMPOTENCY_MISMATCH", StringComparison.OrdinalIgnoreCase))
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return Result<CancelRemainingPurchaseOrderResultDto>.Failure(
                        ErrorCode.IDEMPOTENCY_MISMATCH,
                        ErrorMessages.IdempotencyMismatch);
                }

                // 7. Only ORDERED or PARTIALLY_RECEIVED purchase orders can cancel remaining open quantities.
                if (purchaseOrder.Status is not (PurchaseOrderStatus.ORDERED or PurchaseOrderStatus.PARTIALLY_RECEIVED))
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return Result<CancelRemainingPurchaseOrderResultDto>.Failure(
                        ErrorCode.INVALID_STATE_TRANSITION,
                        ErrorMessages.InvalidStateTransition);
                }

                // 8. Compute exact per-line open quantities in deterministic PoLineId ASC order.
                var lineDeltas = new List<SyncCancelRemainingLineDeltaFactV1>();
                decimal totalCancelledQtyBase = 0m;

                foreach (var poLine in purchaseOrder.Lines.OrderBy(line => line.PoLineId))
                {
                    decimal openQty = Math.Round(
                        poLine.OrderedQtyBase - poLine.ReceivedQtyBase - poLine.CancelledQtyBase,
                        4,
                        MidpointRounding.AwayFromZero);

                    if (openQty > 0m)
                    {
                        lineDeltas.Add(new SyncCancelRemainingLineDeltaFactV1(poLine.PoLineId, openQty));
                        totalCancelledQtyBase = Math.Round(totalCancelledQtyBase + openQty, 4, MidpointRounding.AwayFromZero);
                    }
                }

                if (totalCancelledQtyBase <= 0m)
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return Result<CancelRemainingPurchaseOrderResultDto>.Failure(
                        ErrorCode.INVALID_STATE_TRANSITION,
                        ErrorMessages.InvalidStateTransition);
                }

                // 9. Capture before-mutation snapshot, then close the PO without touching prior stock valuation
                //    or releasing unconsumed AllocatedAdditionalCost.
                DateTimeOffset closedAt = _dateTimeProvider.UtcNow;
                var beforeData = CreateBeforePurchaseOrderSnapshot(purchaseOrder);

                purchaseOrder.CancelRemaining(closedAt);

                var resultDto = new CancelRemainingPurchaseOrderResultDto(
                    PurchaseOrderId: purchaseOrder.PurchaseOrderId,
                    PoNo: purchaseOrder.PoNo,
                    Status: purchaseOrder.Status,
                    TotalCancelledQtyBase: totalCancelledQtyBase,
                    ReasonCode: reasonCode,
                    Note: normalizedNote,
                    ClosedAt: closedAt,
                    TraceId: _currentUser.TraceId ?? string.Empty);

                object afterData = new
                {
                    cancellation = resultDto,
                    line_deltas = lineDeltas
                };

                Guid auditLogId = await _auditLogger.LogWithIdAsync(
                    action: CancelAuditAction,
                    entitySchema: AuditSchema,
                    entityName: AuditEntityName,
                    entityId: purchaseOrder.PurchaseOrderId,
                    beforeData: beforeData,
                    afterData: afterData,
                    branchId: purchaseOrder.BranchId,
                    ct: ct);

                await _outboxService.EnqueueAsync(
                    CancelOutboxTopic,
                    purchaseOrder.BranchId,
                    resultDto,
                    ct: ct);

                var syncPayloadV1 = new CancelRemainingPurchaseOrderSyncPayloadV1(
                    PurchaseOrderId: purchaseOrder.PurchaseOrderId,
                    OrganizationId: purchaseOrder.OrganizationId,
                    BranchId: purchaseOrder.BranchId,
                    PoNo: purchaseOrder.PoNo,
                    ReasonCode: reasonCode,
                    Note: normalizedNote,
                    ClosedAt: closedAt,
                    LineDeltas: lineDeltas,
                    Audit: CreateSyncAuditFact(
                        auditLogId,
                        CancelAuditAction,
                        purchaseOrder.PurchaseOrderId,
                        closedAt,
                        beforeData,
                        afterData));

                await _syncOutboxWriter.EnqueueAsync(
                    purchaseOrder.BranchId,
                    SyncOperationType.CANCEL_REMAINING_PURCHASE_ORDER,
                    purchaseOrder.PurchaseOrderId,
                    syncPayloadV1,
                    payloadVersion: SyncPayloadVersions.SupportedPayloadVersion,
                    ct: ct);

                await _idempotencyService.PersistResponseAsync<object, CancelRemainingPurchaseOrderResultDto>(
                    CancelIdempotencyScope,
                    idempotencyKey,
                    purchaseOrder.BranchId,
                    idempotencyPayload,
                    resultDto,
                    ct);

                await _unitOfWork.CommitTransactionAsync(ct);

                return Result<CancelRemainingPurchaseOrderResultDto>.Success(resultDto);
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

    private Result<T>? ValidateAuthorizedActor<T>(out Guid organizationId)
    {
        organizationId = Guid.Empty;

        if (!_tenantContext.IsTenantBound
            || !_tenantContext.OrganizationId.HasValue
            || _tenantContext.OrganizationId.Value == Guid.Empty)
        {
            return Result<T>.Failure(ErrorCode.UNAUTHORIZED, ErrorMessages.Unauthorized);
        }

        if (!_currentUser.EmployeeId.HasValue || _currentUser.EmployeeId.Value == Guid.Empty)
        {
            return Result<T>.Failure(ErrorCode.FORBIDDEN, ErrorMessages.Forbidden);
        }

        if (!string.Equals(_currentUser.Role, UserRole.Admin.ToString(), StringComparison.Ordinal)
            && !string.Equals(_currentUser.Role, UserRole.Pharmacist.ToString(), StringComparison.Ordinal))
        {
            return Result<T>.Failure(ErrorCode.FORBIDDEN, ErrorMessages.Forbidden);
        }

        organizationId = _tenantContext.OrganizationId.Value;
        return null;
    }

    private async Task<Result<List<PlannedReceiveLine>>> ValidateAndPlanLinesAsync(
        Guid organizationId,
        PurchaseOrder purchaseOrder,
        ReceivePurchaseOrderRequest request,
        IReadOnlyDictionary<Guid, Product> productsById,
        IReadOnlyDictionary<Guid, ProductUom> enteredUomsById,
        IReadOnlyDictionary<Guid, ProductUom> activeBaseUomsByProductId,
        CancellationToken ct)
    {
        var poLinesById = purchaseOrder.Lines.ToDictionary(line => line.PoLineId);
        var plannedLines = new List<PlannedReceiveLine>(request.Lines.Count);
        var cumulativeAcceptedByPoLine = new Dictionary<Guid, decimal>();
        var batchManufacturedOnByKey = new Dictionary<(Guid ProductId, Guid BatchId), DateOnly?>();
        var fallbackProductUomsCache = new Dictionary<Guid, IReadOnlyList<ProductUom>>();

        for (int i = 0; i < request.Lines.Count; i++)
        {
            var line = request.Lines[i];
            string prefix = $"lines[{i}]";

            if (!poLinesById.TryGetValue(line.PoLineId, out var poLine))
            {
                return Result<List<PlannedReceiveLine>>.Failure(
                    ErrorCode.VALIDATION_ERROR,
                    ErrorMessages.ValidationError,
                    [new ApiErrorDetailDto($"{prefix}.po_line_id", "Purchase order line does not belong to this purchase order.")]);
            }

            if (line.ProductId != poLine.ProductId || !productsById.TryGetValue(poLine.ProductId, out var product))
            {
                return Result<List<PlannedReceiveLine>>.Failure(
                    ErrorCode.VALIDATION_ERROR,
                    ErrorMessages.ValidationError,
                    [new ApiErrorDetailDto($"{prefix}.product_id", "ProductId must match the purchase order line product.")]);
            }

            if (!enteredUomsById.TryGetValue(line.ProductUomId, out var enteredUom)
                || enteredUom.ProductId != poLine.ProductId
                || !enteredUom.IsActive)
            {
                return Result<List<PlannedReceiveLine>>.Failure(
                    ErrorCode.VALIDATION_ERROR,
                    ErrorMessages.ValidationError,
                    [new ApiErrorDetailDto($"{prefix}.product_uom_id", "ProductUom must be an active UOM belonging to the line product.")]);
            }

            decimal enteredRejected = line.EnteredRejectedQty ?? 0m;
            decimal enteredAccepted = line.EnteredAcceptedQty ?? (line.EnteredQty - enteredRejected);
            if (enteredRejected < 0m
                || enteredAccepted < 0m
                || enteredAccepted + enteredRejected != line.EnteredQty)
            {
                return Result<List<PlannedReceiveLine>>.Failure(
                    ErrorCode.VALIDATION_ERROR,
                    ErrorMessages.ValidationError,
                    [new ApiErrorDetailDto($"{prefix}.entered_rejected_qty", "EnteredAcceptedQty plus EnteredRejectedQty must equal EnteredQty.")]);
            }

            decimal acceptedQtyBase = Math.Round(enteredAccepted * enteredUom.ConversionToBase, 4, MidpointRounding.AwayFromZero);
            decimal rejectedQtyBase = Math.Round(enteredRejected * enteredUom.ConversionToBase, 4, MidpointRounding.AwayFromZero);
            decimal receivedQtyBase = acceptedQtyBase + rejectedQtyBase;

            if (receivedQtyBase <= 0m)
            {
                return Result<List<PlannedReceiveLine>>.Failure(
                    ErrorCode.VALIDATION_ERROR,
                    ErrorMessages.ValidationError,
                    [new ApiErrorDetailDto($"{prefix}.entered_qty", "Normalized received base quantity must be greater than zero.")]);
            }

            if (line.AcceptedQtyBase.HasValue && line.AcceptedQtyBase.Value != acceptedQtyBase)
            {
                return Result<List<PlannedReceiveLine>>.Failure(
                    ErrorCode.VALIDATION_ERROR,
                    ErrorMessages.ValidationError,
                    [new ApiErrorDetailDto($"{prefix}.accepted_qty_base", "AcceptedQtyBase does not match the normalized entered accepted quantity.")]);
            }

            if (line.RejectedQtyBase.HasValue && line.RejectedQtyBase.Value != rejectedQtyBase)
            {
                return Result<List<PlannedReceiveLine>>.Failure(
                    ErrorCode.VALIDATION_ERROR,
                    ErrorMessages.ValidationError,
                    [new ApiErrorDetailDto($"{prefix}.rejected_qty_base", "RejectedQtyBase does not match the normalized entered rejected quantity.")]);
            }

            if (line.ReceivedQtyBase.HasValue && line.ReceivedQtyBase.Value != receivedQtyBase)
            {
                return Result<List<PlannedReceiveLine>>.Failure(
                    ErrorCode.VALIDATION_ERROR,
                    ErrorMessages.ValidationError,
                    [new ApiErrorDetailDto($"{prefix}.received_qty_base", "ReceivedQtyBase does not match the normalized entered quantity.")]);
            }

            decimal newPendingAcceptedForLine = cumulativeAcceptedByPoLine.GetValueOrDefault(poLine.PoLineId, 0m) + acceptedQtyBase;
            if (poLine.ReceivedQtyBase + newPendingAcceptedForLine + poLine.CancelledQtyBase > poLine.OrderedQtyBase)
            {
                return Result<List<PlannedReceiveLine>>.Failure(
                    ErrorCode.VALIDATION_ERROR,
                    ErrorMessages.ValidationError,
                    [new ApiErrorDetailDto($"{prefix}.entered_accepted_qty", "Accepted quantity exceeds remaining open quantity on the purchase order line.")]);
            }

            cumulativeAcceptedByPoLine[poLine.PoLineId] = newPendingAcceptedForLine;

            Guid baseUomId = Guid.Empty;
            Guid batchId = Guid.Empty;
            string? batchNumber = null;
            DateOnly? expiresOn = null;
            DateOnly? manufacturedOn = null;
            string? overrideReason = null;
            decimal? currentSellingPriceBase = null;

            if (acceptedQtyBase > 0m)
            {
                if (!activeBaseUomsByProductId.TryGetValue(poLine.ProductId, out var baseUom))
                {
                    return Result<List<PlannedReceiveLine>>.Failure(
                        ErrorCode.CONFLICT,
                        ErrorMessages.InvalidBaseUomInvariant);
                }

                baseUomId = baseUom.ProductUomId;

                if (!product.LotTrackingRequired)
                {
                    if (!string.IsNullOrWhiteSpace(line.BatchNumber)
                        && !string.Equals(line.BatchNumber.Trim(), DeterministicBatchIdGenerator.NonLotBatchNumber, StringComparison.OrdinalIgnoreCase))
                    {
                        return Result<List<PlannedReceiveLine>>.Failure(
                            ErrorCode.VALIDATION_ERROR,
                            ErrorMessages.ValidationError,
                            [new ApiErrorDetailDto($"{prefix}.batch_number", "Custom batch numbers are not allowed for non-lot-tracked products.")]);
                    }

                    if (line.ExpiresOn.HasValue)
                    {
                        return Result<List<PlannedReceiveLine>>.Failure(
                            ErrorCode.VALIDATION_ERROR,
                            ErrorMessages.ValidationError,
                            [new ApiErrorDetailDto($"{prefix}.expires_on", "ExpiresOn must be omitted for non-lot-tracked products.")]);
                    }

                    if (line.ManufacturedOn.HasValue)
                    {
                        return Result<List<PlannedReceiveLine>>.Failure(
                            ErrorCode.VALIDATION_ERROR,
                            ErrorMessages.ValidationError,
                            [new ApiErrorDetailDto($"{prefix}.manufactured_on", "ManufacturedOn must be omitted for non-lot-tracked products.")]);
                    }

                    batchId = DeterministicBatchIdGenerator.GenerateNonLotBatchId(organizationId, product.ProductId);
                    batchNumber = DeterministicBatchIdGenerator.NonLotBatchNumber;
                }
                else
                {
                    string trimmedBatchNumber = line.BatchNumber?.Trim() ?? string.Empty;
                    if (string.IsNullOrWhiteSpace(trimmedBatchNumber)
                        || string.Equals(trimmedBatchNumber, DeterministicBatchIdGenerator.NonLotBatchNumber, StringComparison.OrdinalIgnoreCase))
                    {
                        return Result<List<PlannedReceiveLine>>.Failure(
                            ErrorCode.VALIDATION_ERROR,
                            ErrorMessages.NonLotMisuse,
                            [new ApiErrorDetailDto($"{prefix}.batch_number", ErrorMessages.NonLotMisuse)]);
                    }

                    if (!line.ExpiresOn.HasValue)
                    {
                        return Result<List<PlannedReceiveLine>>.Failure(
                            ErrorCode.VALIDATION_ERROR,
                            ErrorMessages.ValidationError,
                            [new ApiErrorDetailDto($"{prefix}.expires_on", "ExpiresOn is required for lot-tracked products.")]);
                    }

                    if (line.ManufacturedOn.HasValue
                        && (line.ManufacturedOn.Value > request.ReceivedOn || line.ManufacturedOn.Value >= line.ExpiresOn.Value))
                    {
                        return Result<List<PlannedReceiveLine>>.Failure(
                            ErrorCode.VALIDATION_ERROR,
                            ErrorMessages.ValidationError,
                            [new ApiErrorDetailDto($"{prefix}.manufactured_on", "ManufacturedOn must not exceed ReceivedOn and must be earlier than ExpiresOn.")]);
                    }

                    // Expired lots (expires_on <= received_on) are strictly non-overridable even for Admin.
                    if (line.ExpiresOn.Value <= request.ReceivedOn)
                    {
                        return Result<List<PlannedReceiveLine>>.Failure(
                            ErrorCode.EXPIRY_POLICY_VIOLATION,
                            ErrorMessages.ExpiryPolicyViolation,
                            [new ApiErrorDetailDto($"{prefix}.expires_on", "Cannot receive an expired batch (ExpiresOn <= ReceivedOn).")]);
                    }

                    DateOnly minimumAllowedExpiry = request.ReceivedOn.AddDays(poLine.MinRemainingShelfDays);
                    if (line.ExpiresOn.Value < minimumAllowedExpiry)
                    {
                        if (string.IsNullOrWhiteSpace(line.OverrideReason))
                        {
                            return Result<List<PlannedReceiveLine>>.Failure(
                                ErrorCode.EXPIRY_POLICY_VIOLATION,
                                ErrorMessages.ExpiryPolicyViolation,
                               [new ApiErrorDetailDto($"{prefix}.expires_on", "Batch remaining shelf-life is below the purchase order line minimum requirement.")]);
                        }

                        if (!string.Equals(_currentUser.Role, UserRole.Admin.ToString(), StringComparison.Ordinal))
                        {
                            return Result<List<PlannedReceiveLine>>.Failure(
                                ErrorCode.FORBIDDEN,
                                ErrorMessages.Forbidden,
                                [new ApiErrorDetailDto($"{prefix}.override_reason", "Only an Admin can override minimum remaining shelf-life policy.")]);
                        }

                        overrideReason = line.OverrideReason.Trim();
                    }

                    batchNumber = trimmedBatchNumber;
                    expiresOn = line.ExpiresOn.Value;
                    manufacturedOn = line.ManufacturedOn;
                    batchId = DeterministicBatchIdGenerator.Generate(
                        organizationId,
                        product.ProductId,
                        batchNumber,
                        expiresOn.Value);
                }

                var batchKey = (product.ProductId, batchId);
                if (batchManufacturedOnByKey.TryGetValue(batchKey, out var firstManufacturedOn))
                {
                    if (firstManufacturedOn != manufacturedOn)
                    {
                        return Result<List<PlannedReceiveLine>>.Failure(
                            ErrorCode.VALIDATION_ERROR,
                            ErrorMessages.ValidationError,
                            [new ApiErrorDetailDto($"{prefix}.manufactured_on", "Conflicting ManufacturedOn values supplied for the same batch in this receipt.")]);
                    }
                }
                else
                {
                    batchManufacturedOnByKey[batchKey] = manufacturedOn;
                }

                currentSellingPriceBase = await ResolveCurrentSellingPriceBaseAsync(
                    organizationId,
                    product,
                    baseUom,
                    enteredUom,
                    fallbackProductUomsCache,
                    ct);
            }

            plannedLines.Add(new PlannedReceiveLine
            {
                LineIndex = i,
                RequestLine = line,
                PoLine = poLine,
                Product = product,
                EnteredUom = enteredUom,
                EffectiveLocationId = line.LocationId ?? request.LocationId,
                EnteredAcceptedQty = enteredAccepted,
                EnteredRejectedQty = enteredRejected,
                AcceptedQtyBase = acceptedQtyBase,
                RejectedQtyBase = rejectedQtyBase,
                ReceivedQtyBase = receivedQtyBase,
                BaseUomId = baseUomId,
                BatchId = batchId,
                BatchNumber = batchNumber,
                ExpiresOn = expiresOn,
                ManufacturedOn = manufacturedOn,
                OverrideReason = overrideReason,
                CurrentSellingPriceBase = currentSellingPriceBase
            });
        }

        return Result<List<PlannedReceiveLine>>.Success(plannedLines);
    }

    private async Task<decimal?> ResolveCurrentSellingPriceBaseAsync(
        Guid organizationId,
        Product product,
        ProductUom baseUom,
        ProductUom enteredUom,
        IDictionary<Guid, IReadOnlyList<ProductUom>> fallbackProductUomsCache,
        CancellationToken ct)
    {
        IEnumerable<ProductUom> productUoms;
        if (product.Uoms.Count > 0)
        {
            productUoms = product.Uoms;
        }
        else
        {
            if (!fallbackProductUomsCache.TryGetValue(product.ProductId, out var cachedUoms))
            {
                cachedUoms = await _productUomRepository.GetByProductIdAsync(
                    organizationId,
                    product.ProductId,
                    includeInactive: false,
                    ct) ?? Array.Empty<ProductUom>();
                fallbackProductUomsCache[product.ProductId] = cachedUoms;
            }

            productUoms = cachedUoms.Count > 0 ? cachedUoms : [baseUom, enteredUom];
        }

        return PurchasingPricingHelper.ResolveCurrentSellingPriceBase(productUoms);
    }

    private static object CreateBeforePurchaseOrderSnapshot(PurchaseOrder purchaseOrder) =>
        new
        {
            purchaseOrder.PurchaseOrderId,
            purchaseOrder.OrganizationId,
            purchaseOrder.SupplierId,
            purchaseOrder.BranchId,
            purchaseOrder.PoNo,
            purchaseOrder.Status,
            purchaseOrder.AdditionalCosts,
            purchaseOrder.TotalAmount,
            purchaseOrder.PaidAmount,
            purchaseOrder.PaymentStatus,
            purchaseOrder.RowVersion,
            purchaseOrder.UpdatedAt,
            Lines = purchaseOrder.Lines
                .OrderBy(line => line.PoLineId)
                .Select(line => new
                {
                    line.PoLineId,
                    line.ProductId,
                    line.ProductUomId,
                    line.OrderedQtyBase,
                    line.ReceivedQtyBase,
                    line.RejectedQtyBase,
                    line.CancelledQtyBase,
                    line.UnitCostBase,
                    line.AllocatedAdditionalCost,
                    line.MinRemainingShelfDays
                })
                .ToList()
        };

    private PurchaseReceiptResultDto BuildResultDto(
        PurchaseOrder purchaseOrder,
        ReceivePurchaseOrderRequest request,
        string? normalizedSupplierInvoiceNo,
        InventoryTxn? inventoryTxn,
        IReadOnlyList<PlannedReceiveLine> plannedLines,
        DateTimeOffset postedAt)
    {
        var lineDtos = plannedLines
            .Select(plan =>
            {
                bool hasAccepted = plan.AcceptedQtyBase > 0m;
                return new ReceiveLineDto(
                    PoLineId: plan.PoLine.PoLineId,
                    ProductId: plan.Product.ProductId,
                    ProductUomId: plan.EnteredUom.ProductUomId,
                    LocationId: plan.EffectiveLocationId,
                    EnteredQty: plan.RequestLine.EnteredQty,
                    EnteredAcceptedQty: plan.EnteredAcceptedQty,
                    EnteredRejectedQty: plan.EnteredRejectedQty,
                    ConversionSnapshot: plan.EnteredUom.ConversionToBase,
                    ReceivedQtyBase: plan.ReceivedQtyBase,
                    AcceptedQtyBase: plan.AcceptedQtyBase,
                    RejectedQtyBase: plan.RejectedQtyBase,
                    CumulativeReceivedQtyBase: plan.PoLine.ReceivedQtyBase,
                    CumulativeRejectedQtyBase: plan.PoLine.RejectedQtyBase,
                    RemainingQtyBase: plan.PoLine.GetRemainingQtyBase(),
                    BatchId: hasAccepted ? plan.BatchId : null,
                    BatchNumber: hasAccepted ? plan.BatchNumber : null,
                    ExpiresOn: hasAccepted ? plan.ExpiresOn : null,
                    ReleasedAdditionalCost: hasAccepted ? plan.ReleasedAdditionalCost : 0m,
                    IncomingUnitCostBase: hasAccepted ? plan.RoundedIncomingUnitCostBase : 0m,
                    NewLocationBatchAvgCost: hasAccepted ? plan.NewLocationBatchAvgCost : 0m,
                    CurrentSellingPriceBase: hasAccepted ? plan.CurrentSellingPriceBase : null,
                    IsCostAboveSellingPrice: hasAccepted && plan.IsCostAboveSellingPrice);
            })
            .ToList();

        return new PurchaseReceiptResultDto(
            PurchaseOrderId: purchaseOrder.PurchaseOrderId,
            PoNo: purchaseOrder.PoNo,
            PurchaseOrderStatus: purchaseOrder.Status,
            InventoryTxnId: inventoryTxn?.InventoryTxnId,
            TransactionNo: inventoryTxn?.TransactionNo,
            LocationId: request.LocationId,
            ReceivedOn: request.ReceivedOn,
            SupplierInvoiceNo: normalizedSupplierInvoiceNo,
            PostedAt: postedAt,
            TraceId: _currentUser.TraceId ?? string.Empty,
            Lines: lineDtos);
    }

    private ReceivePurchaseOrderSyncPayloadV1 BuildSyncPayload(
        PurchaseOrder purchaseOrder,
        DateOnly receivedOn,
        DateTimeOffset postedAt,
        string? normalizedSupplierInvoiceNo,
        IReadOnlyList<PlannedReceiveLine> plannedLines,
        InventoryTxn? inventoryTxn,
        IReadOnlyDictionary<Guid, InventoryBatch> resolvedBatchesById,
        Guid auditLogId,
        object beforeData,
        object afterData)
    {
        var lineDeltas = plannedLines
            .Select(plan => new SyncPurchaseReceiptLineDeltaFactV1(
                PoLineId: plan.PoLine.PoLineId,
                ProductId: plan.Product.ProductId,
                ProductUomId: plan.EnteredUom.ProductUomId,
                AcceptedQtyBase: plan.AcceptedQtyBase,
                RejectedQtyBase: plan.RejectedQtyBase,
                ReleasedAdditionalCost: plan.AcceptedQtyBase > 0m ? plan.ReleasedAdditionalCost : 0m,
                IncomingUnitCostBase: plan.AcceptedQtyBase > 0m ? plan.RoundedIncomingUnitCostBase : 0m,
                LocationId: plan.EffectiveLocationId))
            .ToList();

        SyncInventoryTxnFactV1? purchaseReceiptTxnFact = null;
        if (inventoryTxn is not null)
        {
            var txnLineFacts = inventoryTxn.Lines
                .Select(line =>
                {
                    var batch = resolvedBatchesById.TryGetValue(line.BatchId, out var resolved)
                        ? resolved
                        : line.Batch;

                    if (batch is null || string.IsNullOrWhiteSpace(batch.BatchNumber))
                    {
                        throw new InvalidOperationException(
                            $"InventoryBatch '{line.BatchId}' for PURCHASE_RECEIPT line was not resolved.");
                    }

                    return new SyncInventoryTxnLineFactV1(
                        InventoryTxnLineId: line.InventoryTxnLineId,
                        ProductId: line.ProductId,
                        LocationId: line.LocationId,
                        BatchId: line.BatchId,
                        BatchNumber: batch.BatchNumber,
                        ManufacturedOn: batch.ManufacturedOn,
                        ExpiresOn: batch.ExpiresOn,
                        ProductUomId: line.ProductUomId,
                        EnteredQty: line.EnteredQty,
                        ConversionSnapshot: line.ConversionSnapshot,
                        QuantityDeltaBase: line.QuantityDeltaBase,
                        UnitCostBase: line.UnitCostBase,
                        SalesOrderLineId: line.SalesOrderLineId,
                        SalesReturnLineId: line.SalesReturnLineId,
                        PurchaseOrderLineId: line.PurchaseOrderLineId,
                        VendorReturnLineId: line.VendorReturnLineId);
                })
                .ToList();

            purchaseReceiptTxnFact = new SyncInventoryTxnFactV1(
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
                Lines: txnLineFacts,
                PurchaseOrderId: inventoryTxn.PurchaseOrderId,
                VendorReturnId: inventoryTxn.VendorReturnId,
                SupplierInvoiceNo: inventoryTxn.SupplierInvoiceNo);
        }

        var auditFact = CreateSyncAuditFact(
            auditLogId,
            AuditAction,
            purchaseOrder.PurchaseOrderId,
            postedAt,
            beforeData,
            afterData);

        return new ReceivePurchaseOrderSyncPayloadV1(
            PurchaseOrderId: purchaseOrder.PurchaseOrderId,
            OrganizationId: purchaseOrder.OrganizationId,
            BranchId: purchaseOrder.BranchId,
            PoNo: purchaseOrder.PoNo,
            ResultingStatus: purchaseOrder.Status,
            ReceivedOn: receivedOn,
            PostedAt: postedAt,
            SupplierInvoiceNo: normalizedSupplierInvoiceNo,
            LineDeltas: lineDeltas,
            PurchaseReceiptTxn: purchaseReceiptTxnFact,
            Audit: auditFact);
    }

    private SyncAuditFactDto CreateSyncAuditFact(
        Guid auditLogId,
        string action,
        Guid purchaseOrderId,
        DateTimeOffset createdAt,
        object beforeData,
        object afterData) =>
        new(
            AuditLogId: auditLogId,
            ActorUserId: _currentUser.UserId,
            ActorEmployeeId: _currentUser.EmployeeId,
            ActorType: _currentUser.IsAuthenticated ? AuditActorType.USER : AuditActorType.SYSTEM,
            Action: action,
            EntitySchema: AuditSchema,
            EntityName: AuditEntityName,
            EntityId: purchaseOrderId,
            SourcePromptId: null,
            TraceId: _currentUser.TraceId ?? string.Empty,
            CreatedAt: createdAt,
            BeforeData: AuditLogger.SerializeAuditPayload(beforeData),
            AfterData: AuditLogger.SerializeAuditPayload(afterData));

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
            if (string.Equals(sqlState, "40001", StringComparison.Ordinal)
                || string.Equals(sqlState, "40P01", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private sealed class PlannedReceiveLine
    {
        public required int LineIndex { get; init; }
        public required ReceiveLineRequest RequestLine { get; init; }
        public required PurchaseOrderLine PoLine { get; init; }
        public required Product Product { get; init; }
        public required ProductUom EnteredUom { get; init; }
        public required Guid EffectiveLocationId { get; init; }
        public required decimal EnteredAcceptedQty { get; init; }
        public required decimal EnteredRejectedQty { get; init; }
        public required decimal AcceptedQtyBase { get; init; }
        public required decimal RejectedQtyBase { get; init; }
        public required decimal ReceivedQtyBase { get; init; }
        public required Guid BaseUomId { get; init; }
        public required Guid BatchId { get; init; }
        public required string? BatchNumber { get; init; }
        public required DateOnly? ExpiresOn { get; init; }
        public required DateOnly? ManufacturedOn { get; init; }
        public required string? OverrideReason { get; init; }
        public required decimal? CurrentSellingPriceBase { get; init; }

        public Guid InventoryTxnLineId { get; set; }
        public decimal ReleasedAdditionalCost { get; set; }
        public decimal RoundedIncomingUnitCostBase { get; set; }
        public decimal NewLocationBatchAvgCost { get; set; }
        public bool IsCostAboveSellingPrice { get; set; }
    }
}

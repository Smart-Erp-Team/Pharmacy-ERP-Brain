using PharmacyERP.Application.Features.Purchasing.Repositories.Interfaces;

namespace PharmacyERP.Application.Features.Sync.Services.Implementations;

/// <summary>
/// Applies BranchLocal-originated immutable v1 sync facts directly to Cloud tables without
/// recalculating FEFO, pricing, discounts, or tax. Enforces strict canonical hash parity,
/// deterministic UUIDv5 batch identity and attribute conflict checks (§8.9.3), ordered
/// <c>(LocationId, BatchId)</c> stock balance locking, <c>DRAFT -> POSTED</c> ledger insertion
/// ordering, exact <c>AUDIT_LOG</c> replication, and Cloud <c>OUTBOX_EVENT</c> emission.
/// </summary>
public sealed class SyncOperationApplier : ISyncOperationApplier
{
    private const string InventoryAdjustmentOutboxTopic = "inventory.adjustment.posted";
    private const string SalesOrderCompletedOutboxTopic = "sales.order.completed";
    private const string SalesReturnPostedOutboxTopic = "sales.return.posted";
    private const string SalesReturnRefundSettledOutboxTopic = "sales.return.refund_settled";
    private const string PurchaseOrderReceivedOutboxTopic = "purchasing.po.received";
    private const string PurchaseOrderRemainingCancelledOutboxTopic = "purchasing.po.remaining_cancelled";
    private const string VendorReturnPostedOutboxTopic = "purchasing.vendor_return.posted";

    private readonly IInventoryBatchRepository _batchRepository;
    private readonly IInventoryTxnRepository _inventoryTxnRepository;
    private readonly IStockBalanceRepository _stockBalanceRepository;
    private readonly ISyncSalesFactRepository _salesFactRepository;
    private readonly IAuditLogRepository _auditLogRepository;
    private readonly IOutboxService _outboxService;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ISyncPurchasingFactRepository? _purchasingFactRepository;

    public SyncOperationApplier(
        IInventoryBatchRepository batchRepository,
        IInventoryTxnRepository inventoryTxnRepository,
        IStockBalanceRepository stockBalanceRepository,
        ISyncSalesFactRepository salesFactRepository,
        IAuditLogRepository auditLogRepository,
        IOutboxService outboxService,
        IUnitOfWork unitOfWork,
        ISyncPurchasingFactRepository? purchasingFactRepository = null)
    {
        _batchRepository = batchRepository;
        _inventoryTxnRepository = inventoryTxnRepository;
        _stockBalanceRepository = stockBalanceRepository;
        _salesFactRepository = salesFactRepository;
        _auditLogRepository = auditLogRepository;
        _outboxService = outboxService;
        _unitOfWork = unitOfWork;
        _purchasingFactRepository = purchasingFactRepository;
    }

    /// <inheritdoc />
    public async Task<SyncOperationApplyResult> ApplyExactFactAsync(
        Guid organizationId,
        Guid branchId,
        Guid operationId,
        int payloadVersion,
        string expectedPayloadHash,
        string canonicalPayloadJson,
        SyncOperationType? expectedOperationType = null,
        CancellationToken ct = default)
    {
        if (payloadVersion != SyncPayloadVersions.SupportedPayloadVersion)
        {
            return SyncOperationApplyResult.Conflict(
                "UNSUPPORTED_PAYLOAD_VERSION",
                $"Sync payload version {payloadVersion} is not supported; expected version {SyncPayloadVersions.SupportedPayloadVersion}.",
                expectedOperationType);
        }

        if (expectedOperationType.HasValue && !IsSupportedOperationType(expectedOperationType.Value))
        {
            return SyncOperationApplyResult.Conflict(
                "UNSUPPORTED_OPERATION_TYPE",
                $"Sync operation type '{expectedOperationType.Value}' is not supported.",
                expectedOperationType);
        }

        if (string.IsNullOrWhiteSpace(canonicalPayloadJson))
        {
            return SyncOperationApplyResult.Conflict(
                "INVALID_PAYLOAD",
                "Sync payload JSON is empty.",
                expectedOperationType);
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(canonicalPayloadJson);
        }
        catch (JsonException exception)
        {
            return SyncOperationApplyResult.Conflict(
                "INVALID_PAYLOAD",
                $"Sync payload is not valid JSON: {exception.Message}",
                expectedOperationType);
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return SyncOperationApplyResult.Conflict(
                    "INVALID_PAYLOAD",
                    "Sync payload must be a JSON object.",
                    expectedOperationType);
            }

            // When invoked from SYNC_INBOX conflict retry (AH-10), infer the v1 operation type
            // from the canonical root property layout since SYNC_INBOX does not store a separate type column.
            var resolvedOperationType = expectedOperationType ?? TryInferOperationType(root);
            if (!resolvedOperationType.HasValue)
            {
                return SyncOperationApplyResult.Conflict(
                    "UNSUPPORTED_OPERATION_TYPE",
                    "Unable to determine a supported v1 sync operation type from the payload.");
            }

            // Verify raw JsonElement canonical SHA-256 parity BEFORE typed deserialization so unknown
            // or mutated wire fields cannot pass silently.
            var rawHash = SyncCanonicalJson.ComputeSha256Hex(root);
            if (!string.Equals(rawHash, expectedPayloadHash, StringComparison.Ordinal))
            {
                return SyncOperationApplyResult.Conflict(
                    "IDEMPOTENCY_MISMATCH",
                    ErrorMessages.IdempotencyMismatch,
                    resolvedOperationType);
            }

            try
            {
                return resolvedOperationType.Value switch
                {
                    SyncOperationType.POST_INVENTORY_ADJUSTMENT => await ApplyInventoryAdjustmentAsync(
                        organizationId, branchId, operationId, expectedPayloadHash, root, ct),
                    SyncOperationType.COMPLETE_SALES_ORDER => await ApplyCompleteSalesOrderAsync(
                        organizationId, branchId, operationId, expectedPayloadHash, root, ct),
                    SyncOperationType.POST_SALES_RETURN => await ApplyPostSalesReturnAsync(
                        organizationId, branchId, operationId, expectedPayloadHash, root, ct),
                    SyncOperationType.SETTLE_SALES_RETURN_REFUND => await ApplySettleSalesReturnRefundAsync(
                        organizationId, branchId, operationId, expectedPayloadHash, root, ct),
                    SyncOperationType.RECEIVE_PURCHASE_ORDER => await ApplyReceivePurchaseOrderAsync(
                        organizationId, branchId, operationId, expectedPayloadHash, root, ct),
                    SyncOperationType.CANCEL_REMAINING_PURCHASE_ORDER => await ApplyCancelRemainingPurchaseOrderAsync(
                        organizationId, branchId, operationId, expectedPayloadHash, root, ct),
                    SyncOperationType.POST_VENDOR_RETURN => await ApplyPostVendorReturnAsync(
                        organizationId, branchId, operationId, expectedPayloadHash, root, ct),
                    _ => SyncOperationApplyResult.Conflict(
                        "UNSUPPORTED_OPERATION_TYPE",
                        $"Sync operation type '{resolvedOperationType.Value}' is not supported.",
                        resolvedOperationType)
                };
            }
            catch (Exception exception) when (!SyncConflictClassifier.IsTransient(exception)
                && SyncConflictClassifier.TryClassifyDeterministicConflict(exception, out var conflictCode, out var conflictMessage))
            {
                return SyncOperationApplyResult.Conflict(conflictCode, conflictMessage, resolvedOperationType);
            }
        }
    }

    private async Task<SyncOperationApplyResult> ApplyInventoryAdjustmentAsync(
        Guid organizationId,
        Guid branchId,
        Guid operationId,
        string expectedPayloadHash,
        JsonElement root,
        CancellationToken ct)
    {
        const SyncOperationType operationType = SyncOperationType.POST_INVENTORY_ADJUSTMENT;

        if (!TryDeserializeAndVerifyTypedHash<PostInventoryAdjustmentSyncPayloadV1>(
            root, expectedPayloadHash, operationType, out var payload, out var deserializeConflict))
        {
            return deserializeConflict!;
        }

        var txnFact = payload!.InventoryTxn;
        var auditFact = payload.Audit;
        if (txnFact is null || auditFact is null)
        {
            return SyncOperationApplyResult.Conflict(
                "INVALID_PAYLOAD",
                "POST_INVENTORY_ADJUSTMENT payload requires non-null inventory_txn and audit facts.",
                operationType);
        }

        if (txnFact.OrganizationId != organizationId || txnFact.BranchId != branchId)
        {
            return SyncOperationApplyResult.Conflict(
                "TENANT_BRANCH_MISMATCH",
                "Inventory transaction organization_id or branch_id does not match the authenticated branch.",
                operationType);
        }

        if (txnFact.Status != InventoryTransactionStatus.POSTED)
        {
            return SyncOperationApplyResult.Conflict(
                "INVALID_STATE_TRANSITION",
                "Synced inventory adjustment transaction must be in POSTED status.",
                operationType);
        }

        if (txnFact.TransactionType is not (InventoryTransactionType.OPENING_BALANCE
            or InventoryTransactionType.ADJUSTMENT_IN
            or InventoryTransactionType.ADJUSTMENT_OUT
            or InventoryTransactionType.REVERSAL))
        {
            return SyncOperationApplyResult.Conflict(
                "INVALID_PAYLOAD",
                $"TransactionType '{txnFact.TransactionType}' is not permitted for POST_INVENTORY_ADJUSTMENT.",
                operationType);
        }

        if (txnFact.SalesOrderId.HasValue || txnFact.SalesReturnId.HasValue)
        {
            return SyncOperationApplyResult.Conflict(
                "INVALID_PAYLOAD",
                "Inventory adjustment transaction cannot carry sales_order_id or sales_return_id.",
                operationType);
        }

        if (txnFact.TransactionType == InventoryTransactionType.REVERSAL)
        {
            if (!txnFact.ReversesInventoryTxnId.HasValue || txnFact.ReversesInventoryTxnId.Value == Guid.Empty)
            {
                return SyncOperationApplyResult.Conflict(
                    "INVALID_PAYLOAD",
                    "REVERSAL transaction requires a non-empty reverses_inventory_txn_id.",
                    operationType);
            }
        }
        else if (txnFact.ReversesInventoryTxnId.HasValue)
        {
            return SyncOperationApplyResult.Conflict(
                "INVALID_PAYLOAD",
                "Non-reversal inventory adjustment cannot specify reverses_inventory_txn_id.",
                operationType);
        }

        if (txnFact.InventoryTxnId == Guid.Empty
            || txnFact.CreatedAt == default
            || txnFact.PostedAt == default
            || txnFact.Lines is null
            || txnFact.Lines.Count == 0)
        {
            return SyncOperationApplyResult.Conflict(
                "INVALID_PAYLOAD",
                "Inventory transaction requires a valid ID, timestamps, and at least one line.",
                operationType);
        }

        var auditValidationError = ValidateAuditFact(auditFact, operationType, txnFact.InventoryTxnId);
        if (auditValidationError is not null)
        {
            return auditValidationError;
        }

        var seenLineIds = new HashSet<Guid>(txnFact.Lines.Count);
        foreach (var line in txnFact.Lines)
        {
            if (line is null || line.InventoryTxnLineId == Guid.Empty || !seenLineIds.Add(line.InventoryTxnLineId))
            {
                return SyncOperationApplyResult.Conflict(
                    "INVALID_PAYLOAD",
                    "Inventory transaction lines must have unique non-empty inventory_txn_line_id values.",
                    operationType);
            }

            if (line.SalesOrderLineId.HasValue || line.SalesReturnLineId.HasValue)
            {
                return SyncOperationApplyResult.Conflict(
                    "INVALID_PAYLOAD",
                    "Inventory adjustment lines cannot reference sales_order_line_id or sales_return_line_id.",
                    operationType);
            }
        }

        if (txnFact.TransactionType == InventoryTransactionType.REVERSAL)
        {
            // Lock the target transaction row FOR UPDATE before checking reversal eligibility and
            // HasPostedReversalAsync so concurrent/bootstrapped reversals fail cleanly with
            // INVALID_STATE_TRANSITION instead of colliding on IX_INVENTORY_TXN_org_reverses_txn (23505).
            var originalTxn = await _inventoryTxnRepository.GetByIdForUpdateWithLinesAsync(
                organizationId,
                branchId,
                txnFact.ReversesInventoryTxnId!.Value,
                ct);

            if (originalTxn is null)
            {
                return SyncOperationApplyResult.Conflict(
                    "REFERENCE_NOT_FOUND",
                    $"Referenced inventory transaction '{txnFact.ReversesInventoryTxnId.Value}' was not found in Cloud.",
                    operationType);
            }

            if (originalTxn.Status != InventoryTransactionStatus.POSTED
                || originalTxn.TransactionType is not (InventoryTransactionType.OPENING_BALANCE
                    or InventoryTransactionType.ADJUSTMENT_IN
                    or InventoryTransactionType.ADJUSTMENT_OUT)
                || originalTxn.SalesOrderId.HasValue
                || originalTxn.SalesReturnId.HasValue
                || originalTxn.PurchaseOrderId.HasValue
                || originalTxn.VendorReturnId.HasValue
                || originalTxn.ReversesInventoryTxnId.HasValue)
            {
                return SyncOperationApplyResult.Conflict(
                    "INVALID_STATE_TRANSITION",
                    $"Inventory transaction '{originalTxn.InventoryTxnId}' is not eligible for reversal.",
                    operationType);
            }

            if (await _inventoryTxnRepository.HasPostedReversalAsync(
                organizationId,
                branchId,
                txnFact.ReversesInventoryTxnId.Value,
                ct))
            {
                return SyncOperationApplyResult.Conflict(
                    "INVALID_STATE_TRANSITION",
                    $"Inventory transaction '{originalTxn.InventoryTxnId}' has already been reversed in Cloud.",
                    operationType);
            }

            if (originalTxn.Lines.Count > 0)
            {
                var expectedNegatedQtyByKey = originalTxn.Lines
                    .GroupBy(line => (line.ProductId, line.LocationId, line.BatchId))
                    .ToDictionary(group => group.Key, group => group.Sum(line => -line.QuantityDeltaBase));

                var actualReversalQtyByKey = txnFact.Lines
                    .GroupBy(line => (line.ProductId, line.LocationId, line.BatchId))
                    .ToDictionary(group => group.Key, group => group.Sum(line => line.QuantityDeltaBase));

                if (expectedNegatedQtyByKey.Count != actualReversalQtyByKey.Count
                    || expectedNegatedQtyByKey.Any(kvp =>
                        !actualReversalQtyByKey.TryGetValue(kvp.Key, out var actualQty) || actualQty != kvp.Value))
                {
                    return SyncOperationApplyResult.Conflict(
                        "FACT_PARITY_MISMATCH",
                        $"REVERSAL transaction lines do not match the negated quantities of original transaction '{originalTxn.InventoryTxnId}'.",
                        operationType);
                }
            }
        }

        // Upsert deterministic batches (with §8.9.3 attribute conflict checks) and flush any newly staged
        // InventoryBatch rows BEFORE executing StockBalanceRepository's raw-SQL INSERT/FOR UPDATE lock.
        // Reversals must reference batches that already exist in Cloud.
        var batchResult = await VerifyAndResolveBatchesAsync(
            organizationId,
            txnFact.Lines,
            allowCreateMissingBatches: txnFact.TransactionType != InventoryTransactionType.REVERSAL,
            operationType,
            ct);
        if (batchResult.ConflictResult is not null)
        {
            return batchResult.ConflictResult;
        }

        if (batchResult.CreatedAnyBatch)
        {
            await _unitOfWork.SaveChangesAsync(ct);
        }

        var inventoryTxn = InventoryTxn.CreateDraft(
            organizationId: organizationId,
            branchId: branchId,
            transactionNo: txnFact.TransactionNo,
            transactionType: txnFact.TransactionType,
            idempotencyKey: txnFact.IdempotencyKey,
            createdByEmployeeId: txnFact.CreatedByEmployeeId,
            now: txnFact.CreatedAt,
            reasonCode: txnFact.ReasonCode,
            note: txnFact.Note,
            reversesInventoryTxnId: txnFact.ReversesInventoryTxnId,
            salesOrderId: null,
            salesReturnId: null,
            inventoryTxnId: txnFact.InventoryTxnId);

        foreach (var line in txnFact.Lines)
        {
            inventoryTxn.AddLine(
                productId: line.ProductId,
                locationId: line.LocationId,
                batchId: line.BatchId,
                productUomId: line.ProductUomId,
                enteredQty: line.EnteredQty,
                conversionSnapshot: line.ConversionSnapshot,
                quantityDeltaBase: line.QuantityDeltaBase,
                unitCostBase: line.UnitCostBase,
                salesOrderLineId: null,
                salesReturnLineId: null,
                inventoryTxnLineId: line.InventoryTxnLineId);
        }

        // Lock STOCK_BALANCE rows in deterministic (LocationId, BatchId) order to prevent cross-transaction deadlocks.
        var orderedLines = txnFact.Lines
            .OrderBy(line => line.LocationId)
            .ThenBy(line => line.BatchId)
            .ToList();

        var orderedBalanceKeys = orderedLines
            .Select(line => (line.LocationId, line.BatchId))
            .Distinct()
            .ToArray();

        var lockedBalances = await _stockBalanceRepository.GetOrCreateForUpdateBatchAsync(
            organizationId,
            orderedBalanceKeys,
            txnFact.PostedAt,
            ct);

        foreach (var line in orderedLines)
        {
            var stockBalance = lockedBalances[(line.LocationId, line.BatchId)];
            if (line.QuantityDeltaBase > 0m)
            {
                stockBalance.ApplyIncomingStock(line.QuantityDeltaBase, line.UnitCostBase, txnFact.PostedAt);
            }
            else
            {
                stockBalance.ApplyOutgoingStock(Math.Abs(line.QuantityDeltaBase), txnFact.PostedAt);
            }
        }

        // Persist DRAFT header + lines first so PostgreSQL's BEFORE INSERT line-immutability trigger
        // sees parent status = 'DRAFT', then transition to POSTED atomically within the same transaction.
        await _inventoryTxnRepository.AddAsync(inventoryTxn, ct);
        await _unitOfWork.SaveChangesAsync(ct);

        inventoryTxn.Post(txnFact.PostedAt);

        await PersistReplicatedAuditLogAsync(organizationId, branchId, auditFact, ct);

        await _outboxService.EnqueueAsync(
            InventoryAdjustmentOutboxTopic,
            branchId,
            new
            {
                inventoryTxn.InventoryTxnId,
                inventoryTxn.OrganizationId,
                inventoryTxn.BranchId,
                inventoryTxn.TransactionNo,
                inventoryTxn.TransactionType,
                inventoryTxn.Status,
                inventoryTxn.PostedAt,
                Lines = inventoryTxn.Lines.Select(line => new { line.ProductId, line.LocationId }).Distinct().ToArray(),
                SyncOperationId = operationId
            },
            ct: ct);

        return SyncOperationApplyResult.Applied(operationType);
    }

    private async Task<SyncOperationApplyResult> ApplyCompleteSalesOrderAsync(
        Guid organizationId,
        Guid branchId,
        Guid operationId,
        string expectedPayloadHash,
        JsonElement root,
        CancellationToken ct)
    {
        const SyncOperationType operationType = SyncOperationType.COMPLETE_SALES_ORDER;

        if (!TryDeserializeAndVerifyTypedHash<CompleteSalesOrderSyncPayloadV1>(
            root, expectedPayloadHash, operationType, out var payload, out var deserializeConflict))
        {
            return deserializeConflict!;
        }

        var orderFact = payload!.SalesOrder;
        var invoiceFact = payload.SalesInvoice;
        var paymentFact = payload.SalesPayment;
        var saleIssueFact = payload.SaleIssueTxn;
        var auditFact = payload.Audit;

        if (orderFact is null || invoiceFact is null || paymentFact is null || saleIssueFact is null || auditFact is null)
        {
            return SyncOperationApplyResult.Conflict(
                "INVALID_PAYLOAD",
                "COMPLETE_SALES_ORDER payload requires sales_order, sales_invoice, sales_payment, sale_issue_txn, and audit facts.",
                operationType);
        }

        if (orderFact.OrganizationId != organizationId || orderFact.BranchId != branchId
            || invoiceFact.OrganizationId != organizationId || invoiceFact.BranchId != branchId
            || paymentFact.OrganizationId != organizationId || paymentFact.BranchId != branchId
            || saleIssueFact.OrganizationId != organizationId || saleIssueFact.BranchId != branchId)
        {
            return SyncOperationApplyResult.Conflict(
                "TENANT_BRANCH_MISMATCH",
                "Sales order, invoice, payment, or sale issue transaction organization_id/branch_id does not match the authenticated branch.",
                operationType);
        }

        if (orderFact.SalesOrderId == Guid.Empty
            || invoiceFact.InvoiceId == Guid.Empty
            || paymentFact.PaymentId == Guid.Empty
            || saleIssueFact.InventoryTxnId == Guid.Empty
            || orderFact.CreatedAt == default
            || orderFact.CompletedAt == default
            || invoiceFact.IssuedAt == default
            || invoiceFact.CreatedAt == default
            || invoiceFact.UpdatedAt == default
            || paymentFact.PaidAt == default
            || saleIssueFact.CreatedAt == default
            || saleIssueFact.PostedAt == default)
        {
            return SyncOperationApplyResult.Conflict(
                "INVALID_PAYLOAD",
                "COMPLETE_SALES_ORDER payload contains empty document identifiers or missing timestamps.",
                operationType);
        }

        if (orderFact.OrderStatus != SalesOrderStatus.COMPLETED
            || invoiceFact.Status != SalesInvoiceStatus.ISSUED
            || invoiceFact.PaymentStatus != SalesPaymentStatus.PAID
            || invoiceFact.RefundedAmount != 0m
            || saleIssueFact.TransactionType != InventoryTransactionType.SALE_ISSUE
            || saleIssueFact.Status != InventoryTransactionStatus.POSTED)
        {
            return SyncOperationApplyResult.Conflict(
                "INVALID_STATE_TRANSITION",
                "COMPLETE_SALES_ORDER facts must represent a COMPLETED order, ISSUED/PAID invoice, and POSTED SALE_ISSUE transaction.",
                operationType);
        }

        if (invoiceFact.SalesOrderId != orderFact.SalesOrderId
            || paymentFact.InvoiceId != invoiceFact.InvoiceId
            || saleIssueFact.SalesOrderId != orderFact.SalesOrderId
            || saleIssueFact.SalesReturnId.HasValue
            || saleIssueFact.ReversesInventoryTxnId.HasValue)
        {
            return SyncOperationApplyResult.Conflict(
                "FACT_PARITY_MISMATCH",
                "Cross-document linkage between sales_order, sales_invoice, sales_payment, and sale_issue_txn is inconsistent.",
                operationType);
        }

        if (!string.Equals(orderFact.CurrencyCode?.Trim(), invoiceFact.CurrencyCode?.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return SyncOperationApplyResult.Conflict(
                "FACT_PARITY_MISMATCH",
                "Sales invoice currency_code does not match sales order currency_code.",
                operationType);
        }

        var auditValidationError = ValidateAuditFact(auditFact, operationType, orderFact.SalesOrderId, invoiceFact.InvoiceId);
        if (auditValidationError is not null)
        {
            return auditValidationError;
        }

        if (orderFact.Lines is null || orderFact.Lines.Count == 0
            || invoiceFact.Lines is null || invoiceFact.Lines.Count == 0
            || saleIssueFact.Lines is null || saleIssueFact.Lines.Count == 0)
        {
            return SyncOperationApplyResult.Conflict(
                "INVALID_PAYLOAD",
                "Sales order, invoice, and sale_issue_txn must each contain at least one line.",
                operationType);
        }

        if (invoiceFact.Lines.Count != orderFact.Lines.Count)
        {
            return SyncOperationApplyResult.Conflict(
                "FACT_PARITY_MISMATCH",
                "Sales invoice line count must match sales order line count.",
                operationType);
        }

        // 1. Construct and validate SalesOrderLines in memory (never accept tampered totals).
        var orderLines = new List<SalesOrderLine>(orderFact.Lines.Count);
        var orderLinesById = new Dictionary<Guid, SalesOrderLine>(orderFact.Lines.Count);

        foreach (var orderLineFact in orderFact.Lines)
        {
            if (orderLineFact is null
                || orderLineFact.OrderLineId == Guid.Empty
                || orderLineFact.CreatedAt == default
                || orderLineFact.UpdatedAt == default)
            {
                return SyncOperationApplyResult.Conflict(
                    "INVALID_PAYLOAD",
                    "Sales order line contains empty order_line_id or missing timestamps.",
                    operationType);
            }

            var orderLine = SalesOrderLine.Create(
                organizationId: organizationId,
                salesOrderId: orderFact.SalesOrderId,
                productId: orderLineFact.ProductId,
                productUomId: orderLineFact.ProductUomId,
                enteredQty: orderLineFact.EnteredQty,
                conversionSnapshot: orderLineFact.ConversionSnapshot,
                unitPriceSnapshot: orderLineFact.UnitPriceSnapshot,
                discountAmount: orderLineFact.DiscountAmount,
                taxRateSnapshot: orderLineFact.TaxRateSnapshot,
                createdAt: orderLineFact.CreatedAt,
                updatedAt: orderLineFact.UpdatedAt,
                orderLineId: orderLineFact.OrderLineId);

            if (orderLine.QuantityBase != orderLineFact.QuantityBase
                || orderLine.TaxAmountSnapshot != orderLineFact.TaxAmountSnapshot
                || orderLine.LineTotal != orderLineFact.LineTotal)
            {
                return SyncOperationApplyResult.Conflict(
                    "FACT_PARITY_MISMATCH",
                    $"Sales order line '{orderLineFact.OrderLineId}' derived quantity_base, tax_amount_snapshot, or line_total mismatches domain calculations.",
                    operationType);
            }

            if (!orderLinesById.TryAdd(orderLine.OrderLineId, orderLine))
            {
                return SyncOperationApplyResult.Conflict(
                    "INVALID_PAYLOAD",
                    $"Duplicate order_line_id '{orderLine.OrderLineId}' in sales_order.lines.",
                    operationType);
            }

            orderLines.Add(orderLine);
        }

        // 2. Construct SalesInvoice + SalesInvoiceLines and verify exact header and line parity against the order.
        var invoiceLines = new List<SalesInvoiceLine>(invoiceFact.Lines.Count);
        var seenInvoiceLineIds = new HashSet<Guid>(invoiceFact.Lines.Count);

        foreach (var invoiceLineFact in invoiceFact.Lines)
        {
            if (invoiceLineFact is null
                || invoiceLineFact.InvoiceLineId == Guid.Empty
                || !seenInvoiceLineIds.Add(invoiceLineFact.InvoiceLineId))
            {
                return SyncOperationApplyResult.Conflict(
                    "INVALID_PAYLOAD",
                    "Sales invoice lines must have unique non-empty invoice_line_id values.",
                    operationType);
            }

            if (!orderLinesById.TryGetValue(invoiceLineFact.SourceOrderLineId, out var matchingOrderLine))
            {
                return SyncOperationApplyResult.Conflict(
                    "FACT_PARITY_MISMATCH",
                    $"Sales invoice line '{invoiceLineFact.InvoiceLineId}' references unknown source_order_line_id '{invoiceLineFact.SourceOrderLineId}'.",
                    operationType);
            }

            if (invoiceLineFact.ProductId != matchingOrderLine.ProductId
                || invoiceLineFact.ProductUomId != matchingOrderLine.ProductUomId
                || invoiceLineFact.EnteredQty != matchingOrderLine.EnteredQty
                || invoiceLineFact.ConversionSnapshot != matchingOrderLine.ConversionSnapshot
                || invoiceLineFact.QuantityBase != matchingOrderLine.QuantityBase
                || invoiceLineFact.UnitPriceSnapshot != matchingOrderLine.UnitPriceSnapshot
                || invoiceLineFact.DiscountAmount != matchingOrderLine.DiscountAmount
                || invoiceLineFact.TaxRateSnapshot != matchingOrderLine.TaxRateSnapshot
                || invoiceLineFact.TaxAmount != matchingOrderLine.TaxAmountSnapshot
                || invoiceLineFact.LineTotal != matchingOrderLine.LineTotal)
            {
                return SyncOperationApplyResult.Conflict(
                    "FACT_PARITY_MISMATCH",
                    $"Sales invoice line '{invoiceLineFact.InvoiceLineId}' does not match source sales order line '{matchingOrderLine.OrderLineId}'.",
                    operationType);
            }

            var invoiceLine = SalesInvoiceLine.Create(
                organizationId: organizationId,
                invoiceId: invoiceFact.InvoiceId,
                sourceOrderLineId: invoiceLineFact.SourceOrderLineId,
                productId: invoiceLineFact.ProductId,
                productUomId: invoiceLineFact.ProductUomId,
                enteredQty: invoiceLineFact.EnteredQty,
                conversionSnapshot: invoiceLineFact.ConversionSnapshot,
                quantityBase: invoiceLineFact.QuantityBase,
                unitPriceSnapshot: invoiceLineFact.UnitPriceSnapshot,
                discountAmount: invoiceLineFact.DiscountAmount,
                taxRateSnapshot: invoiceLineFact.TaxRateSnapshot,
                netAmount: invoiceLineFact.NetAmount,
                taxAmount: invoiceLineFact.TaxAmount,
                lineTotal: invoiceLineFact.LineTotal,
                unitCostSnapshot: invoiceLineFact.UnitCostSnapshot,
                invoiceLineId: invoiceLineFact.InvoiceLineId);

            invoiceLines.Add(invoiceLine);
        }

        var salesInvoice = SalesInvoice.Issue(
            organizationId: organizationId,
            branchId: branchId,
            salesOrderId: orderFact.SalesOrderId,
            invoiceNo: invoiceFact.InvoiceNo,
            currencyCode: invoiceFact.CurrencyCode!,
            lines: invoiceLines,
            issuedAt: invoiceFact.IssuedAt,
            invoiceId: invoiceFact.InvoiceId,
            createdAt: invoiceFact.CreatedAt,
            updatedAt: invoiceFact.UpdatedAt);

        if (salesInvoice.Subtotal != invoiceFact.Subtotal
            || salesInvoice.DiscountTotal != invoiceFact.DiscountTotal
            || salesInvoice.TaxTotal != invoiceFact.TaxTotal
            || salesInvoice.GrandTotal != invoiceFact.GrandTotal
            || salesInvoice.PaidAmount != invoiceFact.PaidAmount
            || salesInvoice.RefundedAmount != invoiceFact.RefundedAmount
            || salesInvoice.PaymentStatus != invoiceFact.PaymentStatus)
        {
            return SyncOperationApplyResult.Conflict(
                "FACT_PARITY_MISMATCH",
                "Sales invoice header totals or settlement fields do not match computed line totals.",
                operationType);
        }

        // 3. Construct SalesPayment and verify exact settlement and change_amount parity.
        if (paymentFact.AmountDue != salesInvoice.GrandTotal)
        {
            return SyncOperationApplyResult.Conflict(
                "FACT_PARITY_MISMATCH",
                "Sales payment amount_due must equal the sales invoice grand_total.",
                operationType);
        }

        var salesPayment = SalesPayment.CreateCashPayment(
            organizationId: organizationId,
            branchId: branchId,
            invoiceId: invoiceFact.InvoiceId,
            receivedByEmployeeId: paymentFact.ReceivedByEmployeeId,
            amountDue: paymentFact.AmountDue,
            cashTenderedAmount: paymentFact.CashTenderedAmount,
            idempotencyKey: paymentFact.IdempotencyKey,
            paidAt: paymentFact.PaidAt,
            note: paymentFact.Note,
            method: paymentFact.Method,
            paymentId: paymentFact.PaymentId);

        if (salesPayment.ChangeAmount != paymentFact.ChangeAmount)
        {
            return SyncOperationApplyResult.Conflict(
                "FACT_PARITY_MISMATCH",
                "Sales payment change_amount does not match cash_tendered_amount minus amount_due.",
                operationType);
        }

        // 4. Validate SALE_ISSUE ledger lines against order lines and verify deterministic batches exist without conflict.
        var seenTxnLineIds = new HashSet<Guid>(saleIssueFact.Lines.Count);
        var issuedQtyByOrderLineId = new Dictionary<Guid, decimal>(orderLinesById.Count);

        foreach (var issueLine in saleIssueFact.Lines)
        {
            if (issueLine is null
                || issueLine.InventoryTxnLineId == Guid.Empty
                || !seenTxnLineIds.Add(issueLine.InventoryTxnLineId))
            {
                return SyncOperationApplyResult.Conflict(
                    "INVALID_PAYLOAD",
                    "SALE_ISSUE lines must have unique non-empty inventory_txn_line_id values.",
                    operationType);
            }

            if (!issueLine.SalesOrderLineId.HasValue
                || issueLine.SalesReturnLineId.HasValue
                || !orderLinesById.TryGetValue(issueLine.SalesOrderLineId.Value, out var orderLine))
            {
                return SyncOperationApplyResult.Conflict(
                    "FACT_PARITY_MISMATCH",
                    $"SALE_ISSUE line '{issueLine.InventoryTxnLineId}' must reference a valid sales_order_line_id belonging to the sales order.",
                    operationType);
            }

            if (issueLine.ProductId != orderLine.ProductId)
            {
                return SyncOperationApplyResult.Conflict(
                    "FACT_PARITY_MISMATCH",
                    $"SALE_ISSUE line '{issueLine.InventoryTxnLineId}' product_id does not match sales order line '{orderLine.OrderLineId}'.",
                    operationType);
            }

            issuedQtyByOrderLineId.TryGetValue(orderLine.OrderLineId, out var runningIssued);
            issuedQtyByOrderLineId[orderLine.OrderLineId] = runningIssued + Math.Abs(issueLine.QuantityDeltaBase);
        }

        foreach (var (orderLineId, orderLine) in orderLinesById)
        {
            if (!issuedQtyByOrderLineId.TryGetValue(orderLineId, out var issuedQty) || issuedQty != orderLine.QuantityBase)
            {
                return SyncOperationApplyResult.Conflict(
                    "FACT_PARITY_MISMATCH",
                    $"Total SALE_ISSUE quantity for sales order line '{orderLineId}' does not match order quantity_base.",
                    operationType);
            }
        }

        // Verify deterministic batch UUIDv5 identity and Cloud attribute parity (§8.9.3); batches must already exist.
        var batchCheckResult = await VerifyAndResolveBatchesAsync(
            organizationId,
            saleIssueFact.Lines,
            allowCreateMissingBatches: false,
            operationType,
            ct);
        if (batchCheckResult.ConflictResult is not null)
        {
            return batchCheckResult.ConflictResult;
        }

        // Check whether this SalesOrder already exists in Cloud (e.g., a DRAFT order downloaded to
        // BranchLocal during bootstrap and subsequently edited/checked out offline) BEFORE locking STOCK_BALANCE.
        var existingOrder = await _salesFactRepository.GetSalesOrderWithLinesForUpdateAsync(
            organizationId,
            branchId,
            orderFact.SalesOrderId,
            ct);

        if (existingOrder is not null)
        {
            if (existingOrder.OrganizationId != organizationId
                || existingOrder.BranchId != branchId
                || !string.Equals(existingOrder.OrderNo, orderFact.OrderNo.Trim(), StringComparison.Ordinal)
                || existingOrder.Channel != orderFact.Channel
                || !string.Equals(existingOrder.CurrencyCode.Trim(), orderFact.CurrencyCode!.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return SyncOperationApplyResult.Conflict(
                    "FACT_PARITY_MISMATCH",
                    $"Existing sales order '{orderFact.SalesOrderId}' in Cloud does not match synced organization_id, branch_id, order_no, channel, or currency_code.",
                    operationType);
            }

            if (existingOrder.OrderStatus != SalesOrderStatus.DRAFT)
            {
                return SyncOperationApplyResult.Conflict(
                    "INVALID_STATE_TRANSITION",
                    $"Sales order '{existingOrder.SalesOrderId}' in status '{existingOrder.OrderStatus}' cannot be completed.",
                    operationType);
            }
        }

        var saleIssueTxn = InventoryTxn.CreateDraft(
            organizationId: organizationId,
            branchId: branchId,
            transactionNo: saleIssueFact.TransactionNo,
            transactionType: InventoryTransactionType.SALE_ISSUE,
            idempotencyKey: saleIssueFact.IdempotencyKey,
            createdByEmployeeId: saleIssueFact.CreatedByEmployeeId,
            now: saleIssueFact.CreatedAt,
            reasonCode: saleIssueFact.ReasonCode,
            note: saleIssueFact.Note,
            reversesInventoryTxnId: null,
            salesOrderId: orderFact.SalesOrderId,
            salesReturnId: null,
            inventoryTxnId: saleIssueFact.InventoryTxnId);

        foreach (var issueLine in saleIssueFact.Lines)
        {
            saleIssueTxn.AddLine(
                productId: issueLine.ProductId,
                locationId: issueLine.LocationId,
                batchId: issueLine.BatchId,
                productUomId: issueLine.ProductUomId,
                enteredQty: issueLine.EnteredQty,
                conversionSnapshot: issueLine.ConversionSnapshot,
                quantityDeltaBase: issueLine.QuantityDeltaBase,
                unitCostBase: issueLine.UnitCostBase,
                salesOrderLineId: issueLine.SalesOrderLineId,
                salesReturnLineId: null,
                inventoryTxnLineId: issueLine.InventoryTxnLineId);
        }

        // Lock STOCK_BALANCE rows in deterministic (LocationId, BatchId) order and apply exact outgoing quantities.
        var orderedIssueLines = saleIssueFact.Lines
            .OrderBy(line => line.LocationId)
            .ThenBy(line => line.BatchId)
            .ToList();

        var orderedBalanceKeys = orderedIssueLines
            .Select(line => (line.LocationId, line.BatchId))
            .Distinct()
            .ToArray();

        var lockedBalances = await _stockBalanceRepository.GetOrCreateForUpdateBatchAsync(
            organizationId,
            orderedBalanceKeys,
            saleIssueFact.PostedAt,
            ct);

        foreach (var issueLine in orderedIssueLines)
        {
            var stockBalance = lockedBalances[(issueLine.LocationId, issueLine.BatchId)];
            stockBalance.ApplyOutgoingStock(Math.Abs(issueLine.QuantityDeltaBase), saleIssueFact.PostedAt);
        }

        SalesOrder salesOrder;
        if (existingOrder is null)
        {
            salesOrder = SalesOrder.CreateDraft(
                organizationId: organizationId,
                branchId: branchId,
                createdByEmployeeId: orderFact.CreatedByEmployeeId,
                orderNo: orderFact.OrderNo,
                channel: orderFact.Channel,
                currencyCode: orderFact.CurrencyCode!,
                idempotencyKey: orderFact.IdempotencyKey,
                createdAt: orderFact.CreatedAt,
                salesOrderId: orderFact.SalesOrderId);

            salesOrder.ReplaceLines(orderLines);
            salesOrder.MarkCompleted(orderFact.CompletedAt);

            await _salesFactRepository.AddSalesOrderAsync(salesOrder, ct);
        }
        else
        {
            salesOrder = await UpdateBootstrappedDraftOrderAsync(existingOrder, orderLines, orderLinesById, orderFact.CompletedAt, ct);
        }

        // Stage SalesInvoice, SalesPayment, and DRAFT SALE_ISSUE txn, flush before posting
        // so PostgreSQL's BEFORE INSERT trigger on INVENTORY_TXN_LINE validates parent status = 'DRAFT'.
        await _salesFactRepository.AddSalesInvoiceAsync(salesInvoice, ct);
        await _salesFactRepository.AddSalesPaymentAsync(salesPayment, ct);
        await _inventoryTxnRepository.AddAsync(saleIssueTxn, ct);
        await _unitOfWork.SaveChangesAsync(ct);

        saleIssueTxn.Post(saleIssueFact.PostedAt);

        await PersistReplicatedAuditLogAsync(organizationId, branchId, auditFact, ct);

        await _outboxService.EnqueueAsync(
            SalesOrderCompletedOutboxTopic,
            branchId,
            new
            {
                salesOrder.SalesOrderId,
                salesInvoice.InvoiceId,
                salesPayment.PaymentId,
                SaleIssueTxnId = saleIssueTxn.InventoryTxnId,
                salesOrder.OrderNo,
                salesInvoice.InvoiceNo,
                salesInvoice.GrandTotal,
                salesOrder.CompletedAt,
                SyncOperationId = operationId
            },
            ct: ct);

        return SyncOperationApplyResult.Applied(operationType);
    }

    private async Task<SyncOperationApplyResult> ApplyPostSalesReturnAsync(
        Guid organizationId,
        Guid branchId,
        Guid operationId,
        string expectedPayloadHash,
        JsonElement root,
        CancellationToken ct)
    {
        const SyncOperationType operationType = SyncOperationType.POST_SALES_RETURN;

        if (!TryDeserializeAndVerifyTypedHash<PostSalesReturnSyncPayloadV1>(
            root, expectedPayloadHash, operationType, out var payload, out var deserializeConflict))
        {
            return deserializeConflict!;
        }

        var returnFact = payload!.SalesReturn;
        var refundFact = payload.SalesRefund;
        var returnStockFact = payload.ReturnStockTxn;
        var scrapOutFact = payload.ScrapOutTxn;
        var auditFact = payload.Audit;

        if (returnFact is null || returnStockFact is null || auditFact is null)
        {
            return SyncOperationApplyResult.Conflict(
                "INVALID_PAYLOAD",
                "POST_SALES_RETURN payload requires sales_return, return_stock_txn, and audit facts.",
                operationType);
        }

        if (returnFact.OrganizationId != organizationId || returnFact.BranchId != branchId
            || returnStockFact.OrganizationId != organizationId || returnStockFact.BranchId != branchId
            || (refundFact is not null && (refundFact.OrganizationId != organizationId || refundFact.BranchId != branchId))
            || (scrapOutFact is not null && (scrapOutFact.OrganizationId != organizationId || scrapOutFact.BranchId != branchId)))
        {
            return SyncOperationApplyResult.Conflict(
                "TENANT_BRANCH_MISMATCH",
                "Sales return, refund, or return inventory transaction organization_id/branch_id does not match the authenticated branch.",
                operationType);
        }

        if (returnFact.ReturnId == Guid.Empty
            || returnFact.InvoiceId == Guid.Empty
            || returnFact.ReceivedAt == default
            || returnStockFact.InventoryTxnId == Guid.Empty
            || returnStockFact.CreatedAt == default
            || returnStockFact.PostedAt == default
            || returnFact.Lines is null
            || returnFact.Lines.Count == 0
            || returnStockFact.Lines is null
            || returnStockFact.Lines.Count == 0)
        {
            return SyncOperationApplyResult.Conflict(
                "INVALID_PAYLOAD",
                "POST_SALES_RETURN payload contains empty IDs, missing timestamps, or empty line collections.",
                operationType);
        }

        if (returnFact.Status != SalesReturnStatus.POSTED
            || returnStockFact.TransactionType != InventoryTransactionType.SALES_RETURN_IN
            || returnStockFact.Status != InventoryTransactionStatus.POSTED
            || returnStockFact.SalesReturnId != returnFact.ReturnId
            || returnStockFact.SalesOrderId.HasValue
            || returnStockFact.ReversesInventoryTxnId.HasValue)
        {
            return SyncOperationApplyResult.Conflict(
                "INVALID_STATE_TRANSITION",
                "POST_SALES_RETURN requires a POSTED sales return and a linked POSTED SALES_RETURN_IN transaction.",
                operationType);
        }

        var auditValidationError = ValidateAuditFact(auditFact, operationType, returnFact.ReturnId);
        if (auditValidationError is not null)
        {
            return auditValidationError;
        }

        // Verify optional cash refund fact parity with return refund_amount and refund_status.
        if (returnFact.RefundAmount < 0m)
        {
            return SyncOperationApplyResult.Conflict(
                "INVALID_REFUND_AMOUNT",
                "Sales return refund_amount cannot be negative.",
                operationType);
        }

        if (returnFact.RefundAmount > 0m)
        {
            if (returnFact.RefundStatus != SalesRefundStatus.REFUNDED
                || refundFact is null
                || refundFact.RefundId == Guid.Empty
                || refundFact.SalesReturnId != returnFact.ReturnId
                || refundFact.InvoiceId != returnFact.InvoiceId
                || refundFact.Amount != returnFact.RefundAmount
                || refundFact.RefundedAt == default)
            {
                return SyncOperationApplyResult.Conflict(
                    "FACT_PARITY_MISMATCH",
                    "Positive sales return refund_amount requires RefundStatus=REFUNDED and a matching sales_refund fact.",
                    operationType);
            }
        }
        else
        {
            if (returnFact.RefundStatus != SalesRefundStatus.NOT_REFUNDED || refundFact is not null)
            {
                return SyncOperationApplyResult.Conflict(
                    "FACT_PARITY_MISMATCH",
                    "Zero-refund sales return requires RefundStatus=NOT_REFUNDED and no sales_refund fact.",
                    operationType);
            }
        }

        // Construct SalesReturn + SalesReturnLines and verify line/scrap disposition parity.
        var returnLines = new List<SalesReturnLine>(returnFact.Lines.Count);
        var returnLinesById = new Dictionary<Guid, SalesReturnLine>(returnFact.Lines.Count);
        var scrapReturnLinesById = new Dictionary<Guid, SalesReturnLine>();

        foreach (var returnLineFact in returnFact.Lines)
        {
            if (returnLineFact is null || returnLineFact.ReturnLineId == Guid.Empty)
            {
                return SyncOperationApplyResult.Conflict(
                    "INVALID_PAYLOAD",
                    "Sales return lines must have non-empty return_line_id values.",
                    operationType);
            }

            var returnLine = SalesReturnLine.Create(
                organizationId: organizationId,
                returnId: returnFact.ReturnId,
                invoiceId: returnFact.InvoiceId,
                branchId: branchId,
                invoiceLineId: returnLineFact.InvoiceLineId,
                productId: returnLineFact.ProductId,
                batchId: returnLineFact.BatchId,
                destinationLocationId: returnLineFact.DestinationLocationId,
                quantityBase: returnLineFact.QuantityBase,
                refundAmount: returnLineFact.RefundAmount,
                disposition: returnLineFact.Disposition,
                returnLineId: returnLineFact.ReturnLineId);

            if (!returnLinesById.TryAdd(returnLine.ReturnLineId, returnLine))
            {
                return SyncOperationApplyResult.Conflict(
                    "INVALID_PAYLOAD",
                    $"Duplicate return_line_id '{returnLine.ReturnLineId}' in sales_return.lines.",
                    operationType);
            }

            if (returnLine.Disposition == ReturnDisposition.SCRAP)
            {
                scrapReturnLinesById[returnLine.ReturnLineId] = returnLine;
            }

            returnLines.Add(returnLine);
        }

        var salesReturn = SalesReturn.CreatePosted(
            organizationId: organizationId,
            invoiceId: returnFact.InvoiceId,
            branchId: branchId,
            receivedByEmployeeId: returnFact.ReceivedByEmployeeId,
            approvedByEmployeeId: returnFact.ApprovedByEmployeeId,
            returnNo: returnFact.ReturnNo,
            reasonCode: returnFact.ReasonCode,
            idempotencyKey: returnFact.IdempotencyKey,
            receivedAt: returnFact.ReceivedAt,
            lines: returnLines,
            expectedRefundAmount: returnFact.RefundAmount,
            returnId: returnFact.ReturnId);

        if (salesReturn.RefundStatus != returnFact.RefundStatus || salesReturn.RefundAmount != returnFact.RefundAmount)
        {
            return SyncOperationApplyResult.Conflict(
                "FACT_PARITY_MISMATCH",
                "Sales return refund_amount or refund_status does not match return lines.",
                operationType);
        }

        SalesRefund? salesRefund = null;
        if (refundFact is not null)
        {
            salesRefund = SalesRefund.CreateCashRefund(
                organizationId: organizationId,
                branchId: branchId,
                salesReturnId: returnFact.ReturnId,
                invoiceId: returnFact.InvoiceId,
                processedByEmployeeId: refundFact.ProcessedByEmployeeId,
                amount: refundFact.Amount,
                idempotencyKey: refundFact.IdempotencyKey,
                refundedAt: refundFact.RefundedAt,
                method: refundFact.Method,
                refundId: refundFact.RefundId);
        }

        // Verify optional SCRAP_OUT presence strictly matches SCRAP return lines.
        if (scrapReturnLinesById.Count > 0 && scrapOutFact is null)
        {
            return SyncOperationApplyResult.Conflict(
                "FACT_PARITY_MISMATCH",
                "Sales return contains SCRAP disposition lines but scrap_out_txn is missing.",
                operationType);
        }

        if (scrapReturnLinesById.Count == 0 && scrapOutFact is not null)
        {
            return SyncOperationApplyResult.Conflict(
                "FACT_PARITY_MISMATCH",
                "scrap_out_txn was provided even though no sales return line has SCRAP disposition.",
                operationType);
        }

        if (scrapOutFact is not null)
        {
            if (scrapOutFact.InventoryTxnId == Guid.Empty
                || scrapOutFact.InventoryTxnId == returnStockFact.InventoryTxnId
                || scrapOutFact.TransactionType != InventoryTransactionType.SCRAP_OUT
                || scrapOutFact.Status != InventoryTransactionStatus.POSTED
                || scrapOutFact.SalesReturnId != returnFact.ReturnId
                || scrapOutFact.SalesOrderId.HasValue
                || scrapOutFact.ReversesInventoryTxnId.HasValue
                || scrapOutFact.CreatedAt == default
                || scrapOutFact.PostedAt == default
                || scrapOutFact.Lines is null
                || scrapOutFact.Lines.Count == 0)
            {
                return SyncOperationApplyResult.Conflict(
                    "INVALID_PAYLOAD",
                    "scrap_out_txn must be a distinct POSTED SCRAP_OUT transaction linked to the sales return with at least one line.",
                    operationType);
            }
        }

        // Validate SALES_RETURN_IN and optional SCRAP_OUT lines against return lines.
        var seenTxnLineIds = new HashSet<Guid>(returnStockFact.Lines.Count + (scrapOutFact?.Lines.Count ?? 0));
        var returnInQtyByReturnLineId = new Dictionary<Guid, decimal>(returnLinesById.Count);

        foreach (var returnInLine in returnStockFact.Lines)
        {
            if (returnInLine is null
                || returnInLine.InventoryTxnLineId == Guid.Empty
                || !seenTxnLineIds.Add(returnInLine.InventoryTxnLineId))
            {
                return SyncOperationApplyResult.Conflict(
                    "INVALID_PAYLOAD",
                    "SALES_RETURN_IN lines must have unique non-empty inventory_txn_line_id values.",
                    operationType);
            }

            if (!returnInLine.SalesReturnLineId.HasValue
                || returnInLine.SalesOrderLineId.HasValue
                || !returnLinesById.TryGetValue(returnInLine.SalesReturnLineId.Value, out var returnLine)
                || returnInLine.ProductId != returnLine.ProductId
                || returnInLine.BatchId != returnLine.BatchId
                || returnInLine.LocationId != returnLine.DestinationLocationId)
            {
                return SyncOperationApplyResult.Conflict(
                    "FACT_PARITY_MISMATCH",
                    $"SALES_RETURN_IN line '{returnInLine.InventoryTxnLineId}' does not match its referenced sales return line.",
                    operationType);
            }

            returnInQtyByReturnLineId.TryGetValue(returnLine.ReturnLineId, out var currentReturnInQty);
            returnInQtyByReturnLineId[returnLine.ReturnLineId] = currentReturnInQty + returnInLine.QuantityDeltaBase;
        }

        foreach (var (returnLineId, returnLine) in returnLinesById)
        {
            if (!returnInQtyByReturnLineId.TryGetValue(returnLineId, out var totalInQty) || totalInQty != returnLine.QuantityBase)
            {
                return SyncOperationApplyResult.Conflict(
                    "FACT_PARITY_MISMATCH",
                    $"Total SALES_RETURN_IN quantity for return line '{returnLineId}' does not match return line quantity_base.",
                    operationType);
            }
        }

        if (scrapOutFact is not null)
        {
            var scrapOutQtyByReturnLineId = new Dictionary<Guid, decimal>(scrapReturnLinesById.Count);
            foreach (var scrapLine in scrapOutFact.Lines)
            {
                if (scrapLine is null
                    || scrapLine.InventoryTxnLineId == Guid.Empty
                    || !seenTxnLineIds.Add(scrapLine.InventoryTxnLineId))
                {
                    return SyncOperationApplyResult.Conflict(
                        "INVALID_PAYLOAD",
                        "SCRAP_OUT lines must have unique non-empty inventory_txn_line_id values disjoint from SALES_RETURN_IN.",
                        operationType);
                }

                if (!scrapLine.SalesReturnLineId.HasValue
                    || scrapLine.SalesOrderLineId.HasValue
                    || !scrapReturnLinesById.TryGetValue(scrapLine.SalesReturnLineId.Value, out var scrapReturnLine)
                    || scrapLine.ProductId != scrapReturnLine.ProductId
                    || scrapLine.BatchId != scrapReturnLine.BatchId
                    || scrapLine.LocationId != scrapReturnLine.DestinationLocationId)
                {
                    return SyncOperationApplyResult.Conflict(
                        "FACT_PARITY_MISMATCH",
                        $"SCRAP_OUT line '{scrapLine.InventoryTxnLineId}' does not match a SCRAP sales return line.",
                        operationType);
                }

                scrapOutQtyByReturnLineId.TryGetValue(scrapReturnLine.ReturnLineId, out var currentScrapQty);
                scrapOutQtyByReturnLineId[scrapReturnLine.ReturnLineId] = currentScrapQty + Math.Abs(scrapLine.QuantityDeltaBase);
            }

            foreach (var (scrapReturnLineId, scrapReturnLine) in scrapReturnLinesById)
            {
                if (!scrapOutQtyByReturnLineId.TryGetValue(scrapReturnLineId, out var totalScrapQty)
                    || totalScrapQty != scrapReturnLine.QuantityBase)
                {
                    return SyncOperationApplyResult.Conflict(
                        "FACT_PARITY_MISMATCH",
                        $"Total SCRAP_OUT quantity for SCRAP return line '{scrapReturnLineId}' does not match return line quantity_base.",
                        operationType);
                }
            }
        }

        // Verify deterministic batch UUIDv5 identity and Cloud attribute parity (§8.9.3) across all return ledger lines.
        var allLedgerLines = scrapOutFact is not null
            ? returnStockFact.Lines.Concat(scrapOutFact.Lines).ToList()
            : returnStockFact.Lines;

        var batchCheckResult = await VerifyAndResolveBatchesAsync(
            organizationId,
            allLedgerLines,
            allowCreateMissingBatches: false,
            operationType,
            ct);
        if (batchCheckResult.ConflictResult is not null)
        {
            return batchCheckResult.ConflictResult;
        }

        // Lock parent SalesInvoice via FOR UPDATE before applying refund settlement projection.
        var parentInvoice = await _salesFactRepository.GetSalesInvoiceForUpdateAsync(
            organizationId,
            branchId,
            returnFact.InvoiceId,
            ct);

        if (parentInvoice is null)
        {
            return SyncOperationApplyResult.Conflict(
                "REFERENCE_NOT_FOUND",
                $"Referenced sales invoice '{returnFact.InvoiceId}' was not found in Cloud.",
                operationType);
        }

        if (salesRefund is not null)
        {
            parentInvoice.ApplyRefund(salesRefund.Amount, salesRefund.RefundedAt);
        }

        var returnStockTxn = InventoryTxn.CreateDraft(
            organizationId: organizationId,
            branchId: branchId,
            transactionNo: returnStockFact.TransactionNo,
            transactionType: InventoryTransactionType.SALES_RETURN_IN,
            idempotencyKey: returnStockFact.IdempotencyKey,
            createdByEmployeeId: returnStockFact.CreatedByEmployeeId,
            now: returnStockFact.CreatedAt,
            reasonCode: returnStockFact.ReasonCode,
            note: returnStockFact.Note,
            reversesInventoryTxnId: null,
            salesOrderId: null,
            salesReturnId: returnFact.ReturnId,
            inventoryTxnId: returnStockFact.InventoryTxnId);

        foreach (var returnInLine in returnStockFact.Lines)
        {
            returnStockTxn.AddLine(
                productId: returnInLine.ProductId,
                locationId: returnInLine.LocationId,
                batchId: returnInLine.BatchId,
                productUomId: returnInLine.ProductUomId,
                enteredQty: returnInLine.EnteredQty,
                conversionSnapshot: returnInLine.ConversionSnapshot,
                quantityDeltaBase: returnInLine.QuantityDeltaBase,
                unitCostBase: returnInLine.UnitCostBase,
                salesOrderLineId: null,
                salesReturnLineId: returnInLine.SalesReturnLineId,
                inventoryTxnLineId: returnInLine.InventoryTxnLineId);
        }

        InventoryTxn? scrapOutTxn = null;
        if (scrapOutFact is not null)
        {
            scrapOutTxn = InventoryTxn.CreateDraft(
                organizationId: organizationId,
                branchId: branchId,
                transactionNo: scrapOutFact.TransactionNo,
                transactionType: InventoryTransactionType.SCRAP_OUT,
                idempotencyKey: scrapOutFact.IdempotencyKey,
                createdByEmployeeId: scrapOutFact.CreatedByEmployeeId,
                now: scrapOutFact.CreatedAt,
                reasonCode: scrapOutFact.ReasonCode,
                note: scrapOutFact.Note,
                reversesInventoryTxnId: null,
                salesOrderId: null,
                salesReturnId: returnFact.ReturnId,
                inventoryTxnId: scrapOutFact.InventoryTxnId);

            foreach (var scrapLine in scrapOutFact.Lines)
            {
                scrapOutTxn.AddLine(
                    productId: scrapLine.ProductId,
                    locationId: scrapLine.LocationId,
                    batchId: scrapLine.BatchId,
                    productUomId: scrapLine.ProductUomId,
                    enteredQty: scrapLine.EnteredQty,
                    conversionSnapshot: scrapLine.ConversionSnapshot,
                    quantityDeltaBase: scrapLine.QuantityDeltaBase,
                    unitCostBase: scrapLine.UnitCostBase,
                    salesOrderLineId: null,
                    salesReturnLineId: scrapLine.SalesReturnLineId,
                    inventoryTxnLineId: scrapLine.InventoryTxnLineId);
            }
        }

        // Acquire all required STOCK_BALANCE locks across both SALES_RETURN_IN and SCRAP_OUT in a single
        // combined deterministic (LocationId, BatchId) call to prevent lock-order inversion deadlocks.
        var combinedBalanceKeys = allLedgerLines
            .Select(line => (line.LocationId, line.BatchId))
            .Distinct()
            .OrderBy(key => key.LocationId)
            .ThenBy(key => key.BatchId)
            .ToArray();

        var lockedBalances = await _stockBalanceRepository.GetOrCreateForUpdateBatchAsync(
            organizationId,
            combinedBalanceKeys,
            returnStockFact.PostedAt,
            ct);

        // Apply SALES_RETURN_IN BEFORE SCRAP_OUT so scrapped goods enter the scrap location before being written off.
        foreach (var returnInLine in returnStockFact.Lines
            .OrderBy(line => line.LocationId)
            .ThenBy(line => line.BatchId))
        {
            var stockBalance = lockedBalances[(returnInLine.LocationId, returnInLine.BatchId)];
            stockBalance.ApplyIncomingStock(returnInLine.QuantityDeltaBase, returnInLine.UnitCostBase, returnStockFact.PostedAt);
        }

        if (scrapOutFact is not null)
        {
            foreach (var scrapLine in scrapOutFact.Lines
                .OrderBy(line => line.LocationId)
                .ThenBy(line => line.BatchId))
            {
                var stockBalance = lockedBalances[(scrapLine.LocationId, scrapLine.BatchId)];
                stockBalance.ApplyOutgoingStock(Math.Abs(scrapLine.QuantityDeltaBase), scrapOutFact.PostedAt);
            }
        }

        // Persist SalesReturn, optional SalesRefund, and DRAFT ledger transactions, flush before posting
        // so PostgreSQL's BEFORE INSERT trigger on INVENTORY_TXN_LINE validates parent status = 'DRAFT'.
        await _salesFactRepository.AddSalesReturnAsync(salesReturn, ct);
        if (salesRefund is not null)
        {
            await _salesFactRepository.AddSalesRefundAsync(salesRefund, ct);
        }

        await _inventoryTxnRepository.AddAsync(returnStockTxn, ct);
        if (scrapOutTxn is not null)
        {
            await _inventoryTxnRepository.AddAsync(scrapOutTxn, ct);
        }

        await _unitOfWork.SaveChangesAsync(ct);

        returnStockTxn.Post(returnStockFact.PostedAt);
        if (scrapOutTxn is not null && scrapOutFact is not null)
        {
            scrapOutTxn.Post(scrapOutFact.PostedAt);
        }

        await PersistReplicatedAuditLogAsync(organizationId, branchId, auditFact, ct);

        await _outboxService.EnqueueAsync(
            SalesReturnPostedOutboxTopic,
            branchId,
            new
            {
                salesReturn.ReturnId,
                salesReturn.InvoiceId,
                salesReturn.ReturnNo,
                salesReturn.RefundAmount,
                salesReturn.RefundStatus,
                RefundId = salesRefund?.RefundId,
                ReturnStockTxnId = returnStockTxn.InventoryTxnId,
                ScrapOutTxnId = scrapOutTxn?.InventoryTxnId,
                salesReturn.ReceivedAt,
                SyncOperationId = operationId
            },
            ct: ct);

        return SyncOperationApplyResult.Applied(operationType);
    }

    private async Task<SyncOperationApplyResult> ApplySettleSalesReturnRefundAsync(
        Guid organizationId,
        Guid branchId,
        Guid operationId,
        string expectedPayloadHash,
        JsonElement root,
        CancellationToken ct)
    {
        const SyncOperationType operationType = SyncOperationType.SETTLE_SALES_RETURN_REFUND;

        if (!TryDeserializeAndVerifyTypedHash<SettleSalesReturnRefundSyncPayloadV1>(
            root, expectedPayloadHash, operationType, out var payload, out var deserializeConflict))
        {
            return deserializeConflict!;
        }

        var refundFact = payload!.SalesRefund;
        var auditFact = payload.Audit;

        if (refundFact is null || auditFact is null)
        {
            return SyncOperationApplyResult.Conflict(
                "INVALID_PAYLOAD",
                "SETTLE_SALES_RETURN_REFUND payload requires non-null sales_refund and audit facts.",
                operationType);
        }

        if (refundFact.OrganizationId != organizationId || refundFact.BranchId != branchId)
        {
            return SyncOperationApplyResult.Conflict(
                "TENANT_BRANCH_MISMATCH",
                "Sales refund organization_id or branch_id does not match the authenticated branch.",
                operationType);
        }

        if (payload.SalesReturnId == Guid.Empty
            || payload.InvoiceId == Guid.Empty
            || refundFact.RefundId == Guid.Empty
            || refundFact.Amount <= 0m
            || refundFact.RefundedAt == default)
        {
            return SyncOperationApplyResult.Conflict(
                "INVALID_PAYLOAD",
                "SETTLE_SALES_RETURN_REFUND payload contains empty IDs, non-positive amount, or missing refunded_at.",
                operationType);
        }

        if (refundFact.SalesReturnId != payload.SalesReturnId || refundFact.InvoiceId != payload.InvoiceId)
        {
            return SyncOperationApplyResult.Conflict(
                "FACT_PARITY_MISMATCH",
                "sales_refund sales_return_id or invoice_id does not match the top-level settlement identifiers.",
                operationType);
        }

        var auditValidationError = ValidateAuditFact(auditFact, operationType, payload.SalesReturnId);
        if (auditValidationError is not null)
        {
            return auditValidationError;
        }

        // Lock parent SalesInvoice before SalesReturn (matching BranchLocal global lock order).
        var parentInvoice = await _salesFactRepository.GetSalesInvoiceForUpdateAsync(
            organizationId,
            branchId,
            payload.InvoiceId,
            ct);

        if (parentInvoice is null)
        {
            return SyncOperationApplyResult.Conflict(
                "REFERENCE_NOT_FOUND",
                $"Referenced sales invoice '{payload.InvoiceId}' was not found in Cloud.",
                operationType);
        }

        var salesReturn = await _salesFactRepository.GetSalesReturnForUpdateAsync(
            organizationId,
            branchId,
            payload.SalesReturnId,
            ct);

        if (salesReturn is null)
        {
            return SyncOperationApplyResult.Conflict(
                "REFERENCE_NOT_FOUND",
                $"Referenced sales return '{payload.SalesReturnId}' was not found in Cloud.",
                operationType);
        }

        if (salesReturn.InvoiceId != parentInvoice.InvoiceId)
        {
            return SyncOperationApplyResult.Conflict(
                "FACT_PARITY_MISMATCH",
                $"Sales return '{salesReturn.ReturnId}' does not belong to invoice '{parentInvoice.InvoiceId}'.",
                operationType);
        }

        if (salesReturn.Status != SalesReturnStatus.POSTED
            || salesReturn.RefundStatus != SalesRefundStatus.NOT_REFUNDED)
        {
            return SyncOperationApplyResult.Conflict(
                "INVALID_STATE_TRANSITION",
                $"Sales return '{salesReturn.ReturnId}' is not eligible for deferred refund settlement (status={salesReturn.Status}, refund_status={salesReturn.RefundStatus}).",
                operationType);
        }

        var salesRefund = SalesRefund.CreateCashRefund(
            organizationId: organizationId,
            branchId: branchId,
            salesReturnId: salesReturn.ReturnId,
            invoiceId: parentInvoice.InvoiceId,
            processedByEmployeeId: refundFact.ProcessedByEmployeeId,
            amount: refundFact.Amount,
            idempotencyKey: refundFact.IdempotencyKey,
            refundedAt: refundFact.RefundedAt,
            method: refundFact.Method,
            refundId: refundFact.RefundId);

        salesReturn.SettleDeferredRefund(salesRefund.Amount);
        parentInvoice.ApplyRefund(salesRefund.Amount, salesRefund.RefundedAt);

        await _salesFactRepository.AddSalesRefundAsync(salesRefund, ct);
        await PersistReplicatedAuditLogAsync(organizationId, branchId, auditFact, ct);

        await _outboxService.EnqueueAsync(
            SalesReturnRefundSettledOutboxTopic,
            branchId,
            new
            {
                salesReturn.ReturnId,
                salesReturn.InvoiceId,
                salesReturn.ReturnNo,
                salesReturn.RefundAmount,
                salesReturn.RefundStatus,
                salesRefund.RefundId,
                salesRefund.RefundedAt,
                SyncOperationId = operationId
            },
            ct: ct);

        return SyncOperationApplyResult.Applied(operationType);
    }

    private async Task<SyncOperationApplyResult> ApplyReceivePurchaseOrderAsync(
        Guid organizationId,
        Guid branchId,
        Guid operationId,
        string expectedPayloadHash,
        JsonElement root,
        CancellationToken ct)
    {
        const SyncOperationType operationType = SyncOperationType.RECEIVE_PURCHASE_ORDER;
        var purchasingFactRepository = RequirePurchasingFactRepository();

        if (!TryDeserializeAndVerifyTypedHash<ReceivePurchaseOrderSyncPayloadV1>(
            root, expectedPayloadHash, operationType, out var payload, out var deserializeConflict))
        {
            return deserializeConflict!;
        }

        if (payload!.Audit is null || payload.LineDeltas is null || payload.LineDeltas.Count == 0)
        {
            return SyncOperationApplyResult.Conflict(
                "INVALID_PAYLOAD",
                "RECEIVE_PURCHASE_ORDER payload requires non-empty line_deltas and an audit fact.",
                operationType);
        }

        var txnFact = payload.PurchaseReceiptTxn;
        if (payload.OrganizationId != organizationId || payload.BranchId != branchId
            || (txnFact is not null && (txnFact.OrganizationId != organizationId || txnFact.BranchId != branchId)))
        {
            return SyncOperationApplyResult.Conflict(
                "TENANT_BRANCH_MISMATCH",
                "Purchase order receipt or ledger transaction organization_id/branch_id does not match the authenticated branch.",
                operationType);
        }

        if (payload.PurchaseOrderId == Guid.Empty
            || string.IsNullOrWhiteSpace(payload.PoNo)
            || payload.PoNo.Trim().Length > 40
            || payload.ReceivedOn == default
            || payload.PostedAt == default
            || (payload.SupplierInvoiceNo is not null && payload.SupplierInvoiceNo.Trim().Length > 60))
        {
            return SyncOperationApplyResult.Conflict(
                "INVALID_PAYLOAD",
                "RECEIVE_PURCHASE_ORDER payload contains invalid purchase_order_id, po_no, supplier_invoice_no, or timestamps.",
                operationType);
        }

        if (payload.ResultingStatus is not (PurchaseOrderStatus.PARTIALLY_RECEIVED
            or PurchaseOrderStatus.RECEIVED
            or PurchaseOrderStatus.CLOSED))
        {
            return SyncOperationApplyResult.Conflict(
                "INVALID_STATE_TRANSITION",
                $"RECEIVE_PURCHASE_ORDER resulting_status '{payload.ResultingStatus}' is not valid.",
                operationType);
        }

        var auditValidationError = ValidateAuditFact(payload.Audit, operationType, payload.PurchaseOrderId);
        if (auditValidationError is not null)
        {
            return auditValidationError;
        }

        // Multiple line_deltas may share a PoLineId when a PO line is received across multiple batches/locations.
        var aggregatedReceiptsByPoLineId = new Dictionary<Guid, (decimal AcceptedQtyBase, decimal RejectedQtyBase)>();
        var productIdByPoLineId = new Dictionary<Guid, Guid>();
        var acceptedByPoLineLocation = new Dictionary<(Guid PoLineId, Guid LocationId), decimal>();
        var totalAcceptedBase = 0m;
        var hasAnyLocationId = false;
        var hasMissingLocationIdForAccepted = false;

        foreach (var delta in payload.LineDeltas)
        {
            if (delta is null
                || delta.PoLineId == Guid.Empty
                || delta.ProductId == Guid.Empty
                || delta.ProductUomId == Guid.Empty
                || (delta.LocationId.HasValue && delta.LocationId.Value == Guid.Empty)
                || delta.AcceptedQtyBase < 0m
                || delta.RejectedQtyBase < 0m
                || (delta.AcceptedQtyBase + delta.RejectedQtyBase) <= 0m
                || delta.ReleasedAdditionalCost < 0m
                || delta.IncomingUnitCostBase < 0m)
            {
                return SyncOperationApplyResult.Conflict(
                    "INVALID_PAYLOAD",
                    "RECEIVE_PURCHASE_ORDER line_deltas contain empty IDs, negative values, or zero received quantities.",
                    operationType);
            }

            if (productIdByPoLineId.TryGetValue(delta.PoLineId, out var existingProductId))
            {
                if (existingProductId != delta.ProductId)
                {
                    return SyncOperationApplyResult.Conflict(
                        "FACT_PARITY_MISMATCH",
                        $"RECEIVE_PURCHASE_ORDER line_deltas for po_line_id '{delta.PoLineId}' specify conflicting product_id values.",
                        operationType);
                }
            }
            else
            {
                productIdByPoLineId[delta.PoLineId] = delta.ProductId;
            }

            aggregatedReceiptsByPoLineId.TryGetValue(delta.PoLineId, out var currentTotals);
            aggregatedReceiptsByPoLineId[delta.PoLineId] = (
                currentTotals.AcceptedQtyBase + delta.AcceptedQtyBase,
                currentTotals.RejectedQtyBase + delta.RejectedQtyBase);

            if (delta.AcceptedQtyBase > 0m)
            {
                totalAcceptedBase += delta.AcceptedQtyBase;
                if (delta.LocationId.HasValue)
                {
                    hasAnyLocationId = true;
                    var locationKey = (delta.PoLineId, delta.LocationId.Value);
                    acceptedByPoLineLocation.TryGetValue(locationKey, out var currentLocQty);
                    acceptedByPoLineLocation[locationKey] = currentLocQty + delta.AcceptedQtyBase;
                }
                else
                {
                    hasMissingLocationIdForAccepted = true;
                }
            }
            else if (delta.ReleasedAdditionalCost != 0m)
            {
                return SyncOperationApplyResult.Conflict(
                    "FACT_PARITY_MISMATCH",
                    $"Rejected-only receipt delta for po_line_id '{delta.PoLineId}' must have zero released_additional_cost.",
                    operationType);
            }
        }

        if (hasAnyLocationId && hasMissingLocationIdForAccepted)
        {
            return SyncOperationApplyResult.Conflict(
                "FACT_PARITY_MISMATCH",
                "RECEIVE_PURCHASE_ORDER accepted line_deltas cannot mix populated and null location_id values.",
                operationType);
        }

        if (totalAcceptedBase > 0m && txnFact is null)
        {
            return SyncOperationApplyResult.Conflict(
                "FACT_PARITY_MISMATCH",
                "Positive accepted receipt quantity requires a purchase_receipt_txn fact.",
                operationType);
        }

        if (totalAcceptedBase == 0m && txnFact is not null)
        {
            return SyncOperationApplyResult.Conflict(
                "FACT_PARITY_MISMATCH",
                "100%-rejected receipt must not include purchase_receipt_txn.",
                operationType);
        }

        if (txnFact is not null)
        {
            if (txnFact.InventoryTxnId == Guid.Empty
                || txnFact.CreatedByEmployeeId == Guid.Empty
                || string.IsNullOrWhiteSpace(txnFact.TransactionNo)
                || txnFact.TransactionNo.Trim().Length > 40
                || string.IsNullOrWhiteSpace(txnFact.IdempotencyKey)
                || txnFact.IdempotencyKey.Trim().Length > 100
                || txnFact.CreatedAt == default
                || txnFact.PostedAt == default
                || txnFact.Lines is null
                || txnFact.Lines.Count == 0)
            {
                return SyncOperationApplyResult.Conflict(
                    "INVALID_PAYLOAD",
                    "purchase_receipt_txn requires valid IDs, transaction metadata, timestamps, and at least one line.",
                    operationType);
            }

            if (txnFact.TransactionType != InventoryTransactionType.PURCHASE_RECEIPT
                || txnFact.Status != InventoryTransactionStatus.POSTED)
            {
                return SyncOperationApplyResult.Conflict(
                    "INVALID_STATE_TRANSITION",
                    "purchase_receipt_txn must be a POSTED PURCHASE_RECEIPT transaction.",
                    operationType);
            }

            if (txnFact.PurchaseOrderId != payload.PurchaseOrderId
                || txnFact.SalesOrderId.HasValue
                || txnFact.SalesReturnId.HasValue
                || txnFact.VendorReturnId.HasValue
                || txnFact.ReversesInventoryTxnId.HasValue)
            {
                return SyncOperationApplyResult.Conflict(
                    "FACT_PARITY_MISMATCH",
                    "purchase_receipt_txn linkage does not match purchase_order_id.",
                    operationType);
            }

            if (!string.Equals(
                NormalizeOptionalText(payload.SupplierInvoiceNo),
                NormalizeOptionalText(txnFact.SupplierInvoiceNo),
                StringComparison.Ordinal))
            {
                return SyncOperationApplyResult.Conflict(
                    "FACT_PARITY_MISMATCH",
                    "purchase_receipt_txn supplier_invoice_no does not match the payload supplier_invoice_no.",
                    operationType);
            }

            var seenTxnLineIds = new HashSet<Guid>(txnFact.Lines.Count);
            var txnQtyByPoLineId = new Dictionary<Guid, decimal>(aggregatedReceiptsByPoLineId.Count);
            var txnQtyByPoLineLocation = new Dictionary<(Guid PoLineId, Guid LocationId), decimal>();

            foreach (var txnLine in txnFact.Lines)
            {
                if (txnLine is null
                    || txnLine.InventoryTxnLineId == Guid.Empty
                    || !seenTxnLineIds.Add(txnLine.InventoryTxnLineId))
                {
                    return SyncOperationApplyResult.Conflict(
                        "INVALID_PAYLOAD",
                        "purchase_receipt_txn lines must have unique non-empty inventory_txn_line_id values.",
                        operationType);
                }

                if (!txnLine.PurchaseOrderLineId.HasValue
                    || txnLine.PurchaseOrderLineId.Value == Guid.Empty
                    || txnLine.SalesOrderLineId.HasValue
                    || txnLine.SalesReturnLineId.HasValue
                    || txnLine.VendorReturnLineId.HasValue)
                {
                    return SyncOperationApplyResult.Conflict(
                        "FACT_PARITY_MISMATCH",
                        $"PURCHASE_RECEIPT line '{txnLine.InventoryTxnLineId}' must reference only purchase_order_line_id.",
                        operationType);
                }

                var poLineId = txnLine.PurchaseOrderLineId.Value;
                if (!productIdByPoLineId.TryGetValue(poLineId, out var expectedProductId)
                    || txnLine.ProductId != expectedProductId
                    || txnLine.QuantityDeltaBase <= 0m)
                {
                    return SyncOperationApplyResult.Conflict(
                        "FACT_PARITY_MISMATCH",
                        $"PURCHASE_RECEIPT line '{txnLine.InventoryTxnLineId}' does not match line_deltas product_id or positive receipt quantity.",
                        operationType);
                }

                txnQtyByPoLineId.TryGetValue(poLineId, out var currentPoLineQty);
                txnQtyByPoLineId[poLineId] = currentPoLineQty + txnLine.QuantityDeltaBase;

                var locationKey = (poLineId, txnLine.LocationId);
                txnQtyByPoLineLocation.TryGetValue(locationKey, out var currentLocQty);
                txnQtyByPoLineLocation[locationKey] = currentLocQty + txnLine.QuantityDeltaBase;
            }

            foreach (var (poLineId, agg) in aggregatedReceiptsByPoLineId)
            {
                txnQtyByPoLineId.TryGetValue(poLineId, out var actualTxnQty);
                if (actualTxnQty != agg.AcceptedQtyBase)
                {
                    return SyncOperationApplyResult.Conflict(
                        "FACT_PARITY_MISMATCH",
                        $"PURCHASE_RECEIPT total quantity for po_line_id '{poLineId}' does not match accepted_qty_base.",
                        operationType);
                }
            }

            if (hasAnyLocationId)
            {
                if (txnQtyByPoLineLocation.Count != acceptedByPoLineLocation.Count)
                {
                    return SyncOperationApplyResult.Conflict(
                        "FACT_PARITY_MISMATCH",
                        "PURCHASE_RECEIPT per-(po_line_id, location_id) distribution does not match line_deltas.",
                        operationType);
                }

                foreach (var (locationKey, expectedLocQty) in acceptedByPoLineLocation)
                {
                    if (!txnQtyByPoLineLocation.TryGetValue(locationKey, out var actualLocQty)
                        || actualLocQty != expectedLocQty)
                    {
                        return SyncOperationApplyResult.Conflict(
                            "FACT_PARITY_MISMATCH",
                            $"PURCHASE_RECEIPT quantity for (po_line_id='{locationKey.PoLineId}', location_id='{locationKey.LocationId}') does not match line_deltas.",
                            operationType);
                    }
                }
            }
        }

        // Acquire FOR UPDATE row locks on PURCHASE_ORDER and PURCHASE_ORDER_LINE (ordered by po_line_id ASC).
        var purchaseOrder = await purchasingFactRepository.GetPurchaseOrderWithLinesForUpdateAsync(
            organizationId,
            branchId,
            payload.PurchaseOrderId,
            ct);

        if (purchaseOrder is null)
        {
            return SyncOperationApplyResult.Conflict(
                "REFERENCE_NOT_FOUND",
                $"Referenced purchase order '{payload.PurchaseOrderId}' was not found in Cloud.",
                operationType);
        }

        if (!string.Equals(purchaseOrder.PoNo, payload.PoNo.Trim(), StringComparison.Ordinal))
        {
            return SyncOperationApplyResult.Conflict(
                "FACT_PARITY_MISMATCH",
                $"Purchase order '{payload.PurchaseOrderId}' po_no does not match payload po_no '{payload.PoNo}'.",
                operationType);
        }

        if (purchaseOrder.Status is not (PurchaseOrderStatus.ORDERED or PurchaseOrderStatus.PARTIALLY_RECEIVED))
        {
            return SyncOperationApplyResult.Conflict(
                "INVALID_STATE_TRANSITION",
                $"Purchase order '{purchaseOrder.PurchaseOrderId}' in status '{purchaseOrder.Status}' cannot accept receipts.",
                operationType);
        }

        var poLinesById = purchaseOrder.Lines.ToDictionary(line => line.PoLineId);

        foreach (var (poLineId, agg) in aggregatedReceiptsByPoLineId)
        {
            if (!poLinesById.TryGetValue(poLineId, out var poLine))
            {
                return SyncOperationApplyResult.Conflict(
                    "FACT_PARITY_MISMATCH",
                    $"Purchase order line '{poLineId}' does not belong to purchase order '{purchaseOrder.PurchaseOrderId}'.",
                    operationType);
            }

            if (poLine.ProductId != productIdByPoLineId[poLineId])
            {
                return SyncOperationApplyResult.Conflict(
                    "FACT_PARITY_MISMATCH",
                    $"Purchase order line '{poLineId}' product_id does not match Cloud PO line.",
                    operationType);
            }

            if (poLine.ReceivedQtyBase + agg.AcceptedQtyBase + poLine.CancelledQtyBase > poLine.OrderedQtyBase)
            {
                return SyncOperationApplyResult.Conflict(
                    "FACT_PARITY_MISMATCH",
                    $"Accepted receipt quantity {agg.AcceptedQtyBase} exceeds remaining open quantity {poLine.GetRemainingQtyBase()} on PO line '{poLineId}'.",
                    operationType);
            }
        }

        // Verify pro-rata landed additional cost release and 4-decimal incoming unit cost parity
        // sequentially across deltas per PO line so multi-batch receipts reproduce the exact cent residual.
        var runningAcceptedByPoLineId = new Dictionary<Guid, decimal>(aggregatedReceiptsByPoLineId.Count);
        var expectedIncomingCostsByPoLineId = new Dictionary<Guid, HashSet<decimal>>(aggregatedReceiptsByPoLineId.Count);
        var expectedDeltaExtendedCostByPoLineId = new Dictionary<Guid, decimal>(aggregatedReceiptsByPoLineId.Count);
        var acceptedDeltas = new List<SyncPurchaseReceiptLineDeltaFactV1>(payload.LineDeltas.Count);

        foreach (var delta in payload.LineDeltas)
        {
            if (delta.AcceptedQtyBase == 0m)
            {
                continue;
            }

            var poLine = poLinesById[delta.PoLineId];
            if (!runningAcceptedByPoLineId.TryGetValue(delta.PoLineId, out var priorAccepted))
            {
                priorAccepted = poLine.ReceivedQtyBase;
            }

            var effectiveBillableQty = poLine.OrderedQtyBase - poLine.CancelledQtyBase;
            var priorReleased = effectiveBillableQty > 0m
                ? Math.Round(poLine.AllocatedAdditionalCost * (priorAccepted / effectiveBillableQty), 2, MidpointRounding.AwayFromZero)
                : 0m;
            var newAcceptedTotal = priorAccepted + delta.AcceptedQtyBase;
            var newReleased = newAcceptedTotal >= effectiveBillableQty
                ? poLine.AllocatedAdditionalCost
                : Math.Round(poLine.AllocatedAdditionalCost * (newAcceptedTotal / effectiveBillableQty), 2, MidpointRounding.AwayFromZero);
            var expectedReleasedAdditionalCost = Math.Round(newReleased - priorReleased, 2, MidpointRounding.AwayFromZero);

            if (delta.ReleasedAdditionalCost != expectedReleasedAdditionalCost)
            {
                return SyncOperationApplyResult.Conflict(
                    "FACT_PARITY_MISMATCH",
                    $"Released additional cost {delta.ReleasedAdditionalCost:F2} for po_line_id '{delta.PoLineId}' does not match expected pro-rata release {expectedReleasedAdditionalCost:F2}.",
                    operationType);
            }

            var expectedIncomingUnitCostBase = Math.Round(
                poLine.UnitCostBase + (expectedReleasedAdditionalCost / delta.AcceptedQtyBase),
                4,
                MidpointRounding.AwayFromZero);

            if (delta.IncomingUnitCostBase != expectedIncomingUnitCostBase)
            {
                return SyncOperationApplyResult.Conflict(
                    "FACT_PARITY_MISMATCH",
                    $"Incoming unit cost {delta.IncomingUnitCostBase:F4} for po_line_id '{delta.PoLineId}' does not match expected 4-decimal landed unit cost {expectedIncomingUnitCostBase:F4}.",
                    operationType);
            }

            runningAcceptedByPoLineId[delta.PoLineId] = newAcceptedTotal;
            acceptedDeltas.Add(delta);

            if (!expectedIncomingCostsByPoLineId.TryGetValue(delta.PoLineId, out var allowedCosts))
            {
                allowedCosts = new HashSet<decimal>();
                expectedIncomingCostsByPoLineId[delta.PoLineId] = allowedCosts;
            }

            allowedCosts.Add(expectedIncomingUnitCostBase);
            expectedDeltaExtendedCostByPoLineId.TryGetValue(delta.PoLineId, out var currentDeltaExtended);
            expectedDeltaExtendedCostByPoLineId[delta.PoLineId] = currentDeltaExtended + (delta.AcceptedQtyBase * expectedIncomingUnitCostBase);
        }

        if (txnFact is not null)
        {
            var isDirectOneToOneDeltaMatch = txnFact.Lines.Count == acceptedDeltas.Count;
            if (isDirectOneToOneDeltaMatch)
            {
                for (int i = 0; i < acceptedDeltas.Count; i++)
                {
                    var delta = acceptedDeltas[i];
                    var txnLine = txnFact.Lines[i];
                    if (txnLine.PurchaseOrderLineId != delta.PoLineId
                        || txnLine.QuantityDeltaBase != delta.AcceptedQtyBase
                        || (delta.LocationId.HasValue && txnLine.LocationId != delta.LocationId.Value))
                    {
                        isDirectOneToOneDeltaMatch = false;
                        break;
                    }

                    if (txnLine.UnitCostBase != delta.IncomingUnitCostBase)
                    {
                        return SyncOperationApplyResult.Conflict(
                            "FACT_PARITY_MISMATCH",
                            $"PURCHASE_RECEIPT line '{txnLine.InventoryTxnLineId}' unit_cost_base {txnLine.UnitCostBase:F4} does not match expected incoming cost {delta.IncomingUnitCostBase:F4}.",
                            operationType);
                    }
                }
            }

            if (!isDirectOneToOneDeltaMatch)
            {
                var actualTxnExtendedCostByPoLineId = new Dictionary<Guid, decimal>(aggregatedReceiptsByPoLineId.Count);
                foreach (var txnLine in txnFact.Lines)
                {
                    var poLineId = txnLine.PurchaseOrderLineId!.Value;
                    if (!expectedIncomingCostsByPoLineId.TryGetValue(poLineId, out var allowedCosts)
                        || !allowedCosts.Contains(txnLine.UnitCostBase))
                    {
                        return SyncOperationApplyResult.Conflict(
                            "FACT_PARITY_MISMATCH",
                            $"PURCHASE_RECEIPT line '{txnLine.InventoryTxnLineId}' unit_cost_base {txnLine.UnitCostBase:F4} does not match expected landed cost for po_line_id '{poLineId}'.",
                            operationType);
                    }

                    actualTxnExtendedCostByPoLineId.TryGetValue(poLineId, out var currentTxnExtended);
                    actualTxnExtendedCostByPoLineId[poLineId] = currentTxnExtended + (txnLine.QuantityDeltaBase * txnLine.UnitCostBase);
                }

                foreach (var (poLineId, expectedExtended) in expectedDeltaExtendedCostByPoLineId)
                {
                    actualTxnExtendedCostByPoLineId.TryGetValue(poLineId, out var actualExtended);
                    if (actualExtended != expectedExtended)
                    {
                        return SyncOperationApplyResult.Conflict(
                            "FACT_PARITY_MISMATCH",
                            $"PURCHASE_RECEIPT extended cost for po_line_id '{poLineId}' does not match line_deltas incoming unit costs.",
                            operationType);
                    }
                }
            }
        }

        var allLinesFinishedAfterReceipt = purchaseOrder.Lines.All(line =>
        {
            var addedAccepted = aggregatedReceiptsByPoLineId.TryGetValue(line.PoLineId, out var agg)
                ? agg.AcceptedQtyBase
                : 0m;
            return line.ReceivedQtyBase + addedAccepted + line.CancelledQtyBase == line.OrderedQtyBase;
        });
        var anyLineCancelled = purchaseOrder.Lines.Any(line => line.CancelledQtyBase > 0m);
        var expectedResultingStatus = allLinesFinishedAfterReceipt
            ? (anyLineCancelled ? PurchaseOrderStatus.CLOSED : PurchaseOrderStatus.RECEIVED)
            : PurchaseOrderStatus.PARTIALLY_RECEIVED;

        if (expectedResultingStatus != payload.ResultingStatus)
        {
            return SyncOperationApplyResult.Conflict(
                "FACT_PARITY_MISMATCH",
                $"Payload resulting_status '{payload.ResultingStatus}' does not match computed status '{expectedResultingStatus}'.",
                operationType);
        }

        // Upsert deterministic batches (with §8.9.3 attribute conflict checks) and flush any newly staged
        // InventoryBatch rows BEFORE executing StockBalanceRepository's raw-SQL INSERT/FOR UPDATE lock.
        if (txnFact is not null)
        {
            var batchResult = await VerifyAndResolveBatchesAsync(
                organizationId,
                txnFact.Lines,
                allowCreateMissingBatches: true,
                operationType,
                ct);
            if (batchResult.ConflictResult is not null)
            {
                return batchResult.ConflictResult;
            }

            if (batchResult.CreatedAnyBatch)
            {
                await _unitOfWork.SaveChangesAsync(ct);
            }
        }

        purchaseOrder.ApplyReceiptProgress(aggregatedReceiptsByPoLineId, payload.PostedAt);
        if (purchaseOrder.Status != payload.ResultingStatus)
        {
            return SyncOperationApplyResult.Conflict(
                "FACT_PARITY_MISMATCH",
                $"Purchase order status '{purchaseOrder.Status}' after receipt does not match payload resulting_status '{payload.ResultingStatus}'.",
                operationType);
        }

        InventoryTxn? purchaseReceiptTxn = null;
        if (txnFact is not null)
        {
            purchaseReceiptTxn = InventoryTxn.CreateDraft(
                organizationId: organizationId,
                branchId: branchId,
                transactionNo: txnFact.TransactionNo.Trim(),
                transactionType: InventoryTransactionType.PURCHASE_RECEIPT,
                idempotencyKey: txnFact.IdempotencyKey.Trim(),
                createdByEmployeeId: txnFact.CreatedByEmployeeId,
                now: txnFact.CreatedAt,
                reasonCode: txnFact.ReasonCode,
                note: txnFact.Note,
                reversesInventoryTxnId: null,
                salesOrderId: null,
                salesReturnId: null,
                purchaseOrderId: payload.PurchaseOrderId,
                vendorReturnId: null,
                inventoryTxnId: txnFact.InventoryTxnId,
                supplierInvoiceNo: txnFact.SupplierInvoiceNo);

            foreach (var line in txnFact.Lines)
            {
                purchaseReceiptTxn.AddLine(
                    productId: line.ProductId,
                    locationId: line.LocationId,
                    batchId: line.BatchId,
                    productUomId: line.ProductUomId,
                    enteredQty: line.EnteredQty,
                    conversionSnapshot: line.ConversionSnapshot,
                    quantityDeltaBase: line.QuantityDeltaBase,
                    unitCostBase: line.UnitCostBase,
                    salesOrderLineId: null,
                    salesReturnLineId: null,
                    purchaseOrderLineId: line.PurchaseOrderLineId,
                    vendorReturnLineId: null,
                    inventoryTxnLineId: line.InventoryTxnLineId);
            }

            // Lock STOCK_BALANCE rows in deterministic (LocationId, BatchId) order to prevent cross-transaction deadlocks,
            // and apply WAC updates in deterministic (LocationId, BatchId, InventoryTxnLineId) order matching BranchLocal.
            var orderedLines = txnFact.Lines
                .OrderBy(line => line.LocationId)
                .ThenBy(line => line.BatchId)
                .ThenBy(line => line.InventoryTxnLineId)
                .ToList();

            var orderedBalanceKeys = orderedLines
                .Select(line => (line.LocationId, line.BatchId))
                .Distinct()
                .ToArray();

            var lockedBalances = await _stockBalanceRepository.GetOrCreateForUpdateBatchAsync(
                organizationId,
                orderedBalanceKeys,
                txnFact.PostedAt,
                ct);

            foreach (var line in orderedLines)
            {
                var stockBalance = lockedBalances[(line.LocationId, line.BatchId)];
                stockBalance.ApplyIncomingStock(line.QuantityDeltaBase, line.UnitCostBase, txnFact.PostedAt);
            }

            // Persist DRAFT header + lines first so PostgreSQL's BEFORE INSERT line-immutability trigger
            // sees parent status = 'DRAFT', then transition to POSTED atomically within the same transaction.
            await _inventoryTxnRepository.AddAsync(purchaseReceiptTxn, ct);
            await _unitOfWork.SaveChangesAsync(ct);

            purchaseReceiptTxn.Post(txnFact.PostedAt);
        }

        await PersistReplicatedAuditLogAsync(organizationId, branchId, payload.Audit, ct);

        await _outboxService.EnqueueAsync(
            PurchaseOrderReceivedOutboxTopic,
            branchId,
            new
            {
                purchaseOrder.PurchaseOrderId,
                purchaseOrder.OrganizationId,
                purchaseOrder.BranchId,
                purchaseOrder.PoNo,
                purchaseOrder.Status,
                payload.ReceivedOn,
                payload.PostedAt,
                SupplierInvoiceNo = NormalizeOptionalText(payload.SupplierInvoiceNo),
                PurchaseReceiptTxnId = purchaseReceiptTxn?.InventoryTxnId,
                SyncOperationId = operationId
            },
            ct: ct);

        return SyncOperationApplyResult.Applied(operationType);
    }

    private async Task<SyncOperationApplyResult> ApplyCancelRemainingPurchaseOrderAsync(
        Guid organizationId,
        Guid branchId,
        Guid operationId,
        string expectedPayloadHash,
        JsonElement root,
        CancellationToken ct)
    {
        const SyncOperationType operationType = SyncOperationType.CANCEL_REMAINING_PURCHASE_ORDER;
        var purchasingFactRepository = RequirePurchasingFactRepository();

        if (!TryDeserializeAndVerifyTypedHash<CancelRemainingPurchaseOrderSyncPayloadV1>(
            root, expectedPayloadHash, operationType, out var payload, out var deserializeConflict))
        {
            return deserializeConflict!;
        }

        if (payload!.Audit is null || payload.LineDeltas is null || payload.LineDeltas.Count == 0)
        {
            return SyncOperationApplyResult.Conflict(
                "INVALID_PAYLOAD",
                "CANCEL_REMAINING_PURCHASE_ORDER payload requires non-empty line_deltas and an audit fact.",
                operationType);
        }

        if (payload.OrganizationId != organizationId || payload.BranchId != branchId)
        {
            return SyncOperationApplyResult.Conflict(
                "TENANT_BRANCH_MISMATCH",
                "Cancel remaining purchase order organization_id or branch_id does not match the authenticated branch.",
                operationType);
        }

        if (payload.PurchaseOrderId == Guid.Empty
            || string.IsNullOrWhiteSpace(payload.PoNo)
            || payload.PoNo.Trim().Length > 40
            || string.IsNullOrWhiteSpace(payload.ReasonCode)
            || payload.ReasonCode.Trim().Length > 40
            || (payload.Note is not null && payload.Note.Trim().Length > 500)
            || payload.ClosedAt == default)
        {
            return SyncOperationApplyResult.Conflict(
                "INVALID_PAYLOAD",
                "CANCEL_REMAINING_PURCHASE_ORDER payload contains invalid purchase_order_id, po_no, reason_code, note, or closed_at.",
                operationType);
        }

        var deltasByLineId = new Dictionary<Guid, decimal>(payload.LineDeltas.Count);
        foreach (var delta in payload.LineDeltas)
        {
            if (delta is null
                || delta.PoLineId == Guid.Empty
                || delta.CancelledQtyDeltaBase <= 0m
                || !deltasByLineId.TryAdd(delta.PoLineId, delta.CancelledQtyDeltaBase))
            {
                return SyncOperationApplyResult.Conflict(
                    "INVALID_PAYLOAD",
                    "CANCEL_REMAINING_PURCHASE_ORDER line_deltas must have unique non-empty po_line_id values with positive cancelled_qty_delta_base.",
                    operationType);
            }
        }

        var auditValidationError = ValidateAuditFact(payload.Audit, operationType, payload.PurchaseOrderId);
        if (auditValidationError is not null)
        {
            return auditValidationError;
        }

        var purchaseOrder = await purchasingFactRepository.GetPurchaseOrderWithLinesForUpdateAsync(
            organizationId,
            branchId,
            payload.PurchaseOrderId,
            ct);

        if (purchaseOrder is null)
        {
            return SyncOperationApplyResult.Conflict(
                "REFERENCE_NOT_FOUND",
                $"Referenced purchase order '{payload.PurchaseOrderId}' was not found in Cloud.",
                operationType);
        }

        if (!string.Equals(purchaseOrder.PoNo, payload.PoNo.Trim(), StringComparison.Ordinal))
        {
            return SyncOperationApplyResult.Conflict(
                "FACT_PARITY_MISMATCH",
                $"Purchase order '{payload.PurchaseOrderId}' po_no does not match payload po_no '{payload.PoNo}'.",
                operationType);
        }

        if (purchaseOrder.Status is not (PurchaseOrderStatus.ORDERED or PurchaseOrderStatus.PARTIALLY_RECEIVED))
        {
            return SyncOperationApplyResult.Conflict(
                "INVALID_STATE_TRANSITION",
                $"Purchase order '{purchaseOrder.PurchaseOrderId}' in status '{purchaseOrder.Status}' cannot cancel remaining quantities.",
                operationType);
        }

        var openLinesById = purchaseOrder.Lines
            .Where(line => line.GetRemainingQtyBase() > 0m)
            .ToDictionary(line => line.PoLineId);

        if (openLinesById.Count == 0)
        {
            return SyncOperationApplyResult.Conflict(
                "INVALID_STATE_TRANSITION",
                $"Purchase order '{purchaseOrder.PurchaseOrderId}' has no remaining open quantity to cancel.",
                operationType);
        }

        if (deltasByLineId.Count != openLinesById.Count)
        {
            return SyncOperationApplyResult.Conflict(
                "FACT_PARITY_MISMATCH",
                "CANCEL_REMAINING_PURCHASE_ORDER line_deltas must match the exact set of open purchase order lines 1-to-1.",
                operationType);
        }

        foreach (var (poLineId, openLine) in openLinesById)
        {
            if (!deltasByLineId.TryGetValue(poLineId, out var cancelledDelta)
                || cancelledDelta != openLine.GetRemainingQtyBase())
            {
                return SyncOperationApplyResult.Conflict(
                    "FACT_PARITY_MISMATCH",
                    $"CANCEL_REMAINING_PURCHASE_ORDER delta for po_line_id '{poLineId}' does not match remaining open quantity {openLine.GetRemainingQtyBase()}.",
                    operationType);
            }
        }

        purchaseOrder.CancelRemaining(payload.ClosedAt);

        await PersistReplicatedAuditLogAsync(organizationId, branchId, payload.Audit, ct);

        await _outboxService.EnqueueAsync(
            PurchaseOrderRemainingCancelledOutboxTopic,
            branchId,
            new
            {
                purchaseOrder.PurchaseOrderId,
                purchaseOrder.OrganizationId,
                purchaseOrder.BranchId,
                purchaseOrder.PoNo,
                purchaseOrder.Status,
                ReasonCode = payload.ReasonCode.Trim(),
                Note = NormalizeOptionalText(payload.Note),
                payload.ClosedAt,
                SyncOperationId = operationId
            },
            ct: ct);

        return SyncOperationApplyResult.Applied(operationType);
    }

    private async Task<SyncOperationApplyResult> ApplyPostVendorReturnAsync(
        Guid organizationId,
        Guid branchId,
        Guid operationId,
        string expectedPayloadHash,
        JsonElement root,
        CancellationToken ct)
    {
        const SyncOperationType operationType = SyncOperationType.POST_VENDOR_RETURN;
        var purchasingFactRepository = RequirePurchasingFactRepository();

        if (!TryDeserializeAndVerifyTypedHash<PostVendorReturnSyncPayloadV1>(
            root, expectedPayloadHash, operationType, out var payload, out var deserializeConflict))
        {
            return deserializeConflict!;
        }

        var returnFact = payload!.VendorReturn;
        var txnFact = payload.VendorReturnOutTxn;
        var auditFact = payload.Audit;

        if (returnFact is null || txnFact is null || auditFact is null)
        {
            return SyncOperationApplyResult.Conflict(
                "INVALID_PAYLOAD",
                "POST_VENDOR_RETURN payload requires vendor_return, vendor_return_out_txn, and audit facts.",
                operationType);
        }

        if (returnFact.OrganizationId != organizationId || returnFact.BranchId != branchId
            || txnFact.OrganizationId != organizationId || txnFact.BranchId != branchId)
        {
            return SyncOperationApplyResult.Conflict(
                "TENANT_BRANCH_MISMATCH",
                "Vendor return or VENDOR_RETURN_OUT transaction organization_id/branch_id does not match the authenticated branch.",
                operationType);
        }

        if (returnFact.VendorReturnId == Guid.Empty
            || returnFact.SupplierId == Guid.Empty
            || returnFact.CreatedByEmployeeId == Guid.Empty
            || returnFact.CreatedAt == default
            || returnFact.PostedAt == default
            || returnFact.Lines is null
            || returnFact.Lines.Count == 0
            || txnFact.InventoryTxnId == Guid.Empty
            || txnFact.CreatedByEmployeeId == Guid.Empty
            || txnFact.CreatedAt == default
            || txnFact.PostedAt == default
            || txnFact.Lines is null
            || txnFact.Lines.Count == 0)
        {
            return SyncOperationApplyResult.Conflict(
                "INVALID_PAYLOAD",
                "POST_VENDOR_RETURN payload contains empty IDs, missing timestamps, or empty line collections.",
                operationType);
        }

        if (returnFact.Status != VendorReturnStatus.POSTED
            || txnFact.TransactionType != InventoryTransactionType.VENDOR_RETURN_OUT
            || txnFact.Status != InventoryTransactionStatus.POSTED)
        {
            return SyncOperationApplyResult.Conflict(
                "INVALID_STATE_TRANSITION",
                "POST_VENDOR_RETURN requires a POSTED vendor return and a POSTED VENDOR_RETURN_OUT transaction.",
                operationType);
        }

        if (txnFact.VendorReturnId != returnFact.VendorReturnId
            || txnFact.PurchaseOrderId.HasValue
            || txnFact.SalesOrderId.HasValue
            || txnFact.SalesReturnId.HasValue
            || txnFact.ReversesInventoryTxnId.HasValue)
        {
            return SyncOperationApplyResult.Conflict(
                "FACT_PARITY_MISMATCH",
                "vendor_return_out_txn linkage does not match vendor_return_id.",
                operationType);
        }

        var auditValidationError = ValidateAuditFact(auditFact, operationType, returnFact.VendorReturnId);
        if (auditValidationError is not null)
        {
            return auditValidationError;
        }

        // Construct VendorReturn in DRAFT first so PostgreSQL's BEFORE INSERT line-immutability trigger
        // sees parent status = 'DRAFT' before SaveChangesAsync + Post().
        var vendorReturn = VendorReturn.CreateDraft(
            organizationId: organizationId,
            supplierId: returnFact.SupplierId,
            branchId: branchId,
            createdByEmployeeId: returnFact.CreatedByEmployeeId,
            returnNo: returnFact.ReturnNo,
            reasonCode: returnFact.ReasonCode,
            idempotencyKey: returnFact.IdempotencyKey,
            note: returnFact.Note,
            createdAt: returnFact.CreatedAt,
            vendorReturnId: returnFact.VendorReturnId);

        var returnLinesById = new Dictionary<Guid, VendorReturnLine>(returnFact.Lines.Count);
        foreach (var lineFact in returnFact.Lines)
        {
            if (lineFact is null || lineFact.VendorReturnLineId == Guid.Empty)
            {
                return SyncOperationApplyResult.Conflict(
                    "INVALID_PAYLOAD",
                    "Vendor return lines must have non-empty vendor_return_line_id values.",
                    operationType);
            }

            if (returnLinesById.ContainsKey(lineFact.VendorReturnLineId))
            {
                return SyncOperationApplyResult.Conflict(
                    "INVALID_PAYLOAD",
                    $"Duplicate vendor_return_line_id '{lineFact.VendorReturnLineId}' in vendor_return.lines.",
                    operationType);
            }

            var returnLine = VendorReturnLine.Create(
                organizationId: organizationId,
                vendorReturnId: returnFact.VendorReturnId,
                branchId: branchId,
                purchaseOrderLineId: lineFact.PurchaseOrderLineId,
                productId: lineFact.ProductId,
                batchId: lineFact.BatchId,
                locationId: lineFact.LocationId,
                quantityBase: lineFact.QuantityBase,
                reasonCode: lineFact.ReasonCode,
                unitCostSnapshot: lineFact.UnitCostSnapshot,
                vendorReturnLineId: lineFact.VendorReturnLineId);

            if (returnLine.QuantityBase != lineFact.QuantityBase
                || returnLine.UnitCostSnapshot != lineFact.UnitCostSnapshot)
            {
                return SyncOperationApplyResult.Conflict(
                    "FACT_PARITY_MISMATCH",
                    $"Vendor return line '{lineFact.VendorReturnLineId}' quantity_base or unit_cost_snapshot exceeds 4-decimal precision invariants.",
                    operationType);
            }

            returnLinesById.Add(returnLine.VendorReturnLineId, returnLine);
            vendorReturn.AddLine(returnLine);
        }

        var seenTxnLineIds = new HashSet<Guid>(txnFact.Lines.Count);
        var outQtyByReturnLineId = new Dictionary<Guid, decimal>(returnLinesById.Count);

        foreach (var outLine in txnFact.Lines)
        {
            if (outLine is null
                || outLine.InventoryTxnLineId == Guid.Empty
                || !seenTxnLineIds.Add(outLine.InventoryTxnLineId))
            {
                return SyncOperationApplyResult.Conflict(
                    "INVALID_PAYLOAD",
                    "VENDOR_RETURN_OUT lines must have unique non-empty inventory_txn_line_id values.",
                    operationType);
            }

            if (!outLine.VendorReturnLineId.HasValue
                || outLine.SalesOrderLineId.HasValue
                || outLine.SalesReturnLineId.HasValue
                || outLine.PurchaseOrderLineId.HasValue
                || !returnLinesById.TryGetValue(outLine.VendorReturnLineId.Value, out var returnLine)
                || outLine.ProductId != returnLine.ProductId
                || outLine.BatchId != returnLine.BatchId
                || outLine.LocationId != returnLine.LocationId
                || outLine.UnitCostBase != returnLine.UnitCostSnapshot
                || outLine.QuantityDeltaBase >= 0m)
            {
                return SyncOperationApplyResult.Conflict(
                    "FACT_PARITY_MISMATCH",
                    $"VENDOR_RETURN_OUT line '{outLine.InventoryTxnLineId}' does not match its referenced vendor return line.",
                    operationType);
            }

            outQtyByReturnLineId.TryGetValue(returnLine.VendorReturnLineId, out var runningOutQty);
            outQtyByReturnLineId[returnLine.VendorReturnLineId] = runningOutQty + Math.Abs(outLine.QuantityDeltaBase);
        }

        foreach (var (vendorReturnLineId, returnLine) in returnLinesById)
        {
            if (!outQtyByReturnLineId.TryGetValue(vendorReturnLineId, out var totalOutQty)
                || totalOutQty != returnLine.QuantityBase)
            {
                return SyncOperationApplyResult.Conflict(
                    "FACT_PARITY_MISMATCH",
                    $"Total VENDOR_RETURN_OUT quantity for vendor return line '{vendorReturnLineId}' does not match quantity_base.",
                    operationType);
            }
        }

        // Verify deterministic batch UUIDv5 identity and Cloud attribute parity (§8.9.3); batches must already exist.
        var batchCheckResult = await VerifyAndResolveBatchesAsync(
            organizationId,
            txnFact.Lines,
            allowCreateMissingBatches: false,
            operationType,
            ct);
        if (batchCheckResult.ConflictResult is not null)
        {
            return batchCheckResult.ConflictResult;
        }

        // Acquire PURCHASE_ORDER_LINE FOR UPDATE locks in ascending po_line_id order before checking
        // cumulative tuple return eligibility and before locking STOCK_BALANCE rows (prevents over-return races).
        var orderedReturnLines = vendorReturn.Lines
            .OrderBy(line => line.VendorReturnLineId)
            .ToList();

        var tupleKeys = orderedReturnLines
            .Select(line => (line.PurchaseOrderLineId, line.BatchId, line.LocationId))
            .Distinct()
            .ToArray();

        var eligibilityByTuple = await purchasingFactRepository.GetTupleReturnEligibilityForUpdateAsync(
            organizationId,
            branchId,
            tupleKeys,
            ct) ?? new Dictionary<(Guid PoLineId, Guid BatchId, Guid LocationId), TupleReturnEligibilityFact>();

        var cumulativeRequestedByTuple = new Dictionary<(Guid PoLineId, Guid BatchId, Guid LocationId), decimal>();
        foreach (var line in orderedReturnLines)
        {
            var tupleKey = (line.PurchaseOrderLineId, line.BatchId, line.LocationId);
            decimal cumulativeRequested = cumulativeRequestedByTuple.GetValueOrDefault(tupleKey) + line.QuantityBase;
            cumulativeRequestedByTuple[tupleKey] = cumulativeRequested;

            decimal returnableQtyBase = eligibilityByTuple.TryGetValue(tupleKey, out var fact)
                ? fact.ReturnableQtyBase
                : 0m;

            if (cumulativeRequested > returnableQtyBase)
            {
                return SyncOperationApplyResult.Conflict(
                    "FACT_PARITY_MISMATCH",
                    $"Vendor return line '{line.VendorReturnLineId}' quantity {cumulativeRequested} exceeds remaining eligible received quantity {returnableQtyBase} for (po_line_id='{line.PurchaseOrderLineId}', batch_id='{line.BatchId}', location_id='{line.LocationId}').",
                    operationType);
            }
        }

        var vendorReturnOutTxn = InventoryTxn.CreateDraft(
            organizationId: organizationId,
            branchId: branchId,
            transactionNo: txnFact.TransactionNo.Trim(),
            transactionType: InventoryTransactionType.VENDOR_RETURN_OUT,
            idempotencyKey: txnFact.IdempotencyKey.Trim(),
            createdByEmployeeId: txnFact.CreatedByEmployeeId,
            now: txnFact.CreatedAt,
            reasonCode: txnFact.ReasonCode,
            note: txnFact.Note,
            reversesInventoryTxnId: null,
            salesOrderId: null,
            salesReturnId: null,
            purchaseOrderId: null,
            vendorReturnId: returnFact.VendorReturnId,
            inventoryTxnId: txnFact.InventoryTxnId,
            supplierInvoiceNo: null);

        foreach (var outLine in txnFact.Lines)
        {
            vendorReturnOutTxn.AddLine(
                productId: outLine.ProductId,
                locationId: outLine.LocationId,
                batchId: outLine.BatchId,
                productUomId: outLine.ProductUomId,
                enteredQty: outLine.EnteredQty,
                conversionSnapshot: outLine.ConversionSnapshot,
                quantityDeltaBase: outLine.QuantityDeltaBase,
                unitCostBase: outLine.UnitCostBase,
                salesOrderLineId: null,
                salesReturnLineId: null,
                purchaseOrderLineId: null,
                vendorReturnLineId: outLine.VendorReturnLineId,
                inventoryTxnLineId: outLine.InventoryTxnLineId);
        }

        // Lock STOCK_BALANCE rows in deterministic (LocationId, BatchId) order and apply exact outgoing quantities.
        var orderedOutLines = txnFact.Lines
            .OrderBy(line => line.LocationId)
            .ThenBy(line => line.BatchId)
            .ToList();

        var orderedBalanceKeys = orderedOutLines
            .Select(line => (line.LocationId, line.BatchId))
            .Distinct()
            .ToArray();

        var lockedBalances = await _stockBalanceRepository.GetOrCreateForUpdateBatchAsync(
            organizationId,
            orderedBalanceKeys,
            txnFact.PostedAt,
            ct);

        foreach (var outLine in orderedOutLines)
        {
            var stockBalance = lockedBalances[(outLine.LocationId, outLine.BatchId)];
            stockBalance.ApplyOutgoingStock(Math.Abs(outLine.QuantityDeltaBase), txnFact.PostedAt);
        }

        // Persist DRAFT VendorReturn + DRAFT VENDOR_RETURN_OUT txn first so PostgreSQL BEFORE INSERT line triggers
        // see status = 'DRAFT', flush once, then transition both to POSTED atomically within the same transaction.
        await purchasingFactRepository.AddVendorReturnAsync(vendorReturn, ct);
        await _inventoryTxnRepository.AddAsync(vendorReturnOutTxn, ct);
        await _unitOfWork.SaveChangesAsync(ct);

        vendorReturn.Post(returnFact.PostedAt);
        vendorReturnOutTxn.Post(txnFact.PostedAt);

        await PersistReplicatedAuditLogAsync(organizationId, branchId, auditFact, ct);

        await _outboxService.EnqueueAsync(
            VendorReturnPostedOutboxTopic,
            branchId,
            new
            {
                vendorReturn.VendorReturnId,
                vendorReturn.OrganizationId,
                vendorReturn.BranchId,
                vendorReturn.SupplierId,
                vendorReturn.ReturnNo,
                vendorReturn.Status,
                vendorReturn.PostedAt,
                VendorReturnOutTxnId = vendorReturnOutTxn.InventoryTxnId,
                SyncOperationId = operationId
            },
            ct: ct);

        return SyncOperationApplyResult.Applied(operationType);
    }

    private async Task<SalesOrder> UpdateBootstrappedDraftOrderAsync(
        SalesOrder existingOrder,
        IReadOnlyList<SalesOrderLine> orderLines,
        IReadOnlyDictionary<Guid, SalesOrderLine> orderLinesById,
        DateTimeOffset completedAt,
        CancellationToken ct)
    {
        var existingLinesById = existingOrder.Lines.ToDictionary(line => line.OrderLineId);
        var linesToRemove = new List<SalesOrderLine>();
        var finalLines = new List<SalesOrderLine>(orderLines.Count);
        var hasReusedModifiedLineId = false;

        foreach (var existingLine in existingOrder.Lines)
        {
            if (!orderLinesById.TryGetValue(existingLine.OrderLineId, out var incomingLine))
            {
                linesToRemove.Add(existingLine);
            }
            else if (!AreSalesOrderLinesEqual(existingLine, incomingLine))
            {
                linesToRemove.Add(existingLine);
                hasReusedModifiedLineId = true;
            }
        }

        foreach (var incomingLine in orderLines)
        {
            if (existingLinesById.TryGetValue(incomingLine.OrderLineId, out var existingLine)
                && AreSalesOrderLinesEqual(existingLine, incomingLine))
            {
                finalLines.Add(existingLine);
            }
            else
            {
                finalLines.Add(incomingLine);
            }
        }

        var hasAddedLines = finalLines.Any(line => !existingLinesById.ContainsKey(line.OrderLineId) || hasReusedModifiedLineId);
        if (linesToRemove.Count > 0)
        {
            _salesFactRepository.RemoveSalesOrderLines(linesToRemove);
            if (hasReusedModifiedLineId)
            {
                // Flush deletion of a reused OrderLineId before attaching the replacement entity so EF Core's
                // ChangeTracker does not hold two SalesOrderLine instances with the same primary key.
                await _unitOfWork.SaveChangesAsync(ct);
            }
        }

        if (linesToRemove.Count > 0 || hasAddedLines)
        {
            existingOrder.ReplaceLines(finalLines);
            // Persist line replacements while SALES_ORDER.order_status remains DRAFT so any DB triggers
            // on SALES_ORDER_LINE observe a mutable DRAFT parent before MarkCompleted transitions to COMPLETED.
            await _unitOfWork.SaveChangesAsync(ct);
        }

        existingOrder.MarkCompleted(completedAt);
        return existingOrder;
    }

    private static bool AreSalesOrderLinesEqual(SalesOrderLine existingLine, SalesOrderLine incomingLine)
        => existingLine.ProductId == incomingLine.ProductId
            && existingLine.ProductUomId == incomingLine.ProductUomId
            && existingLine.EnteredQty == incomingLine.EnteredQty
            && existingLine.ConversionSnapshot == incomingLine.ConversionSnapshot
            && existingLine.QuantityBase == incomingLine.QuantityBase
            && existingLine.UnitPriceSnapshot == incomingLine.UnitPriceSnapshot
            && existingLine.DiscountAmount == incomingLine.DiscountAmount
            && existingLine.TaxRateSnapshot == incomingLine.TaxRateSnapshot
            && existingLine.TaxAmountSnapshot == incomingLine.TaxAmountSnapshot
            && existingLine.LineTotal == incomingLine.LineTotal
            && existingLine.CreatedAt == incomingLine.CreatedAt
            && existingLine.UpdatedAt == incomingLine.UpdatedAt;

    private ISyncPurchasingFactRepository RequirePurchasingFactRepository()
        => _purchasingFactRepository
            ?? throw new InvalidOperationException(
                "ISyncPurchasingFactRepository is required to apply Stage 3 purchasing sync operations.");

    private static string? NormalizeOptionalText(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private async Task<(SyncOperationApplyResult? ConflictResult, bool CreatedAnyBatch)> VerifyAndResolveBatchesAsync(
        Guid organizationId,
        IReadOnlyList<SyncInventoryTxnLineFactV1> lines,
        bool allowCreateMissingBatches,
        SyncOperationType operationType,
        CancellationToken ct)
    {
        var seenBatchSpecs = new Dictionary<(Guid ProductId, Guid BatchId), (Guid ProductId, Guid BatchId, string BatchNumber, DateOnly? ExpiresOn, DateOnly? ManufacturedOn)>();
        var orderedUniqueSpecs = new List<(Guid ProductId, Guid BatchId, string BatchNumber, DateOnly? ExpiresOn, DateOnly? ManufacturedOn)>(lines.Count);

        // Phase 1 (in-memory, zero DB round-trips): validate deterministic UUIDv5 batch identity and
        // intra-operation attribute consistency across all lines before touching PostgreSQL.
        foreach (var line in lines)
        {
            if (line.ProductId == Guid.Empty || line.BatchId == Guid.Empty || string.IsNullOrWhiteSpace(line.BatchNumber))
            {
                return (SyncOperationApplyResult.Conflict(
                    "INVALID_PAYLOAD",
                    "Inventory transaction line requires non-empty product_id, batch_id, and batch_number.",
                    operationType), false);
            }

            var isExactNonLot = string.Equals(
                line.BatchNumber,
                DeterministicBatchIdGenerator.NonLotBatchNumber,
                StringComparison.Ordinal);

            if (!isExactNonLot && string.Equals(
                line.BatchNumber,
                DeterministicBatchIdGenerator.NonLotBatchNumber,
                StringComparison.OrdinalIgnoreCase))
            {
                return (SyncOperationApplyResult.Conflict(
                    "INVALID_PAYLOAD",
                    "Non-lot batch_number must use exact uppercase 'NON-LOT'.",
                    operationType), false);
            }

            Guid expectedBatchId;
            if (isExactNonLot)
            {
                if (line.ExpiresOn.HasValue || line.ManufacturedOn.HasValue)
                {
                    return (SyncOperationApplyResult.Conflict(
                        "BATCH_ATTRIBUTE_CONFLICT",
                        "NON-LOT system batch cannot specify expires_on or manufactured_on.",
                        operationType), false);
                }

                expectedBatchId = DeterministicBatchIdGenerator.GenerateNonLotBatchId(organizationId, line.ProductId);
            }
            else
            {
                if (!line.ExpiresOn.HasValue)
                {
                    return (SyncOperationApplyResult.Conflict(
                        "BATCH_ATTRIBUTE_CONFLICT",
                        $"Dated batch '{line.BatchNumber}' must specify expires_on.",
                        operationType), false);
                }

                if (line.ManufacturedOn.HasValue && line.ManufacturedOn.Value > line.ExpiresOn.Value)
                {
                    return (SyncOperationApplyResult.Conflict(
                        "BATCH_ATTRIBUTE_CONFLICT",
                        $"Batch '{line.BatchNumber}' manufactured_on cannot be after expires_on.",
                        operationType), false);
                }

                expectedBatchId = DeterministicBatchIdGenerator.Generate(
                    organizationId,
                    line.ProductId,
                    line.BatchNumber,
                    line.ExpiresOn.Value);
            }

            if (line.BatchId != expectedBatchId)
            {
                return (SyncOperationApplyResult.Conflict(
                    "BATCH_ID_MISMATCH",
                    $"Line batch_id '{line.BatchId}' does not match deterministic UUIDv5 batch identity '{expectedBatchId}'.",
                    operationType), false);
            }

            var batchKey = (line.ProductId, line.BatchId);
            if (seenBatchSpecs.TryGetValue(batchKey, out var previousSpec))
            {
                if (!string.Equals(previousSpec.BatchNumber, line.BatchNumber, StringComparison.Ordinal)
                    || previousSpec.ExpiresOn != line.ExpiresOn
                    || previousSpec.ManufacturedOn != line.ManufacturedOn)
                {
                    return (SyncOperationApplyResult.Conflict(
                        "BATCH_ATTRIBUTE_CONFLICT",
                        $"Batch '{line.BatchId}' has conflicting attributes across lines in the same operation.",
                        operationType), false);
                }

                continue;
            }

            var batchSpec = (line.ProductId, line.BatchId, line.BatchNumber, line.ExpiresOn, line.ManufacturedOn);
            seenBatchSpecs[batchKey] = batchSpec;
            orderedUniqueSpecs.Add(batchSpec);
        }

        if (orderedUniqueSpecs.Count == 0)
        {
            return (null, false);
        }

        // Phase 2: Single batched lookup across all distinct BatchIds (eliminates per-line N+1 queries
        // while holding the exclusive SYNC_BRANCH_CURSOR FOR UPDATE lock).
        var distinctBatchIds = orderedUniqueSpecs
            .Select(spec => spec.BatchId)
            .Distinct()
            .ToArray();

        var existingBatchesById = await _batchRepository.GetByIdsAsync(organizationId, distinctBatchIds, ct)
            ?? new Dictionary<Guid, InventoryBatch>();

        var missingSpecs = new List<(Guid ProductId, Guid BatchId, string BatchNumber, DateOnly? ExpiresOn, DateOnly? ManufacturedOn)>();

        foreach (var spec in orderedUniqueSpecs)
        {
            if (existingBatchesById.TryGetValue(spec.BatchId, out var existingBatch))
            {
                // Blueprint §8.9.3: reject if the same deterministic batch_id arrives with conflicting attributes
                // (including strict ManufacturedOn equality, matching SyncOperationApplier/BranchLocal §8.9.3 contract).
                if (existingBatch.ProductId != spec.ProductId
                    || !string.Equals(existingBatch.BatchNumber, spec.BatchNumber, StringComparison.Ordinal)
                    || existingBatch.ExpiresOn != spec.ExpiresOn
                    || existingBatch.ManufacturedOn != spec.ManufacturedOn)
                {
                    return (SyncOperationApplyResult.Conflict(
                        "BATCH_ATTRIBUTE_CONFLICT",
                        $"Existing batch '{spec.BatchId}' in Cloud has conflicting attributes (batch_number, expires_on, or manufactured_on).",
                        operationType), false);
                }

                continue;
            }

            if (!allowCreateMissingBatches)
            {
                return (SyncOperationApplyResult.Conflict(
                    "REFERENCE_NOT_FOUND",
                    $"Referenced inventory batch '{spec.BatchId}' does not exist in Cloud for product '{spec.ProductId}'.",
                    operationType), false);
            }

            missingSpecs.Add(spec);
        }

        if (missingSpecs.Count == 0)
        {
            return (null, false);
        }

        // Phase 3: Single batched idempotent upsert (PostgreSQL unnest + ON CONFLICT DO NOTHING) so two
        // branches concurrently introducing the exact same manufacturer lots succeed without spurious 23505 conflicts (§8.9.3).
        var upsertRequests = missingSpecs
            .Select(spec => (spec.ProductId, spec.BatchNumber, spec.ExpiresOn, spec.ManufacturedOn))
            .ToArray();

        var upsertedBatchesById = await _batchRepository.GetOrCreateBatchesAsync(organizationId, upsertRequests, ct)
            ?? new Dictionary<Guid, InventoryBatch>();

        foreach (var spec in missingSpecs)
        {
            // Re-verify §8.9.3 deterministic identity and non-identity attribute parity on each persisted/winning row
            // so concurrent creation with conflicting attributes still surfaces deterministically as BATCH_ATTRIBUTE_CONFLICT.
            if (!upsertedBatchesById.TryGetValue(spec.BatchId, out var resolvedBatch)
                || resolvedBatch.BatchId != spec.BatchId
                || resolvedBatch.ProductId != spec.ProductId
                || !string.Equals(resolvedBatch.BatchNumber, spec.BatchNumber, StringComparison.Ordinal)
                || resolvedBatch.ExpiresOn != spec.ExpiresOn
                || resolvedBatch.ManufacturedOn != spec.ManufacturedOn)
            {
                return (SyncOperationApplyResult.Conflict(
                    "BATCH_ATTRIBUTE_CONFLICT",
                    $"Existing batch '{spec.BatchId}' in Cloud has conflicting attributes (batch_number, expires_on, or manufactured_on).",
                    operationType), false);
            }
        }

        return (null, true);
    }

    private async Task PersistReplicatedAuditLogAsync(
        Guid organizationId,
        Guid branchId,
        SyncAuditFactDto auditFact,
        CancellationToken ct)
    {
        // Insert directly via IAuditLogRepository using the branch's exact audit_log_id, before_data,
        // after_data, actor metadata, trace_id, source_prompt_id, and original timestamp.
        var replicatedAudit = new AuditLog(
            organizationId: organizationId,
            branchId: branchId,
            actorUserId: auditFact.ActorUserId,
            actorEmployeeId: auditFact.ActorEmployeeId,
            actorType: auditFact.ActorType,
            action: auditFact.Action,
            entitySchema: auditFact.EntitySchema,
            entityName: auditFact.EntityName,
            entityId: auditFact.EntityId,
            beforeData: auditFact.BeforeData,
            afterData: auditFact.AfterData,
            traceId: auditFact.TraceId,
            createdAt: auditFact.CreatedAt,
            sourcePromptId: auditFact.SourcePromptId,
            auditLogId: auditFact.AuditLogId);

        await _auditLogRepository.AddAsync(replicatedAudit, ct);
    }

    private static SyncOperationApplyResult? ValidateAuditFact(
        SyncAuditFactDto auditFact,
        SyncOperationType operationType,
        params Guid[] allowedEntityIds)
    {
        if (auditFact.AuditLogId == Guid.Empty
            || auditFact.EntityId == Guid.Empty
            || auditFact.CreatedAt == default
            || !Enum.IsDefined(auditFact.ActorType))
        {
            return SyncOperationApplyResult.Conflict(
                "INVALID_PAYLOAD",
                "Sync audit fact requires valid audit_log_id, entity_id, actor_type, and created_at.",
                operationType);
        }

        if (allowedEntityIds.Length > 0 && !allowedEntityIds.Contains(auditFact.EntityId))
        {
            return SyncOperationApplyResult.Conflict(
                "FACT_PARITY_MISMATCH",
                "Sync audit fact entity_id does not match the synced aggregate document identifier.",
                operationType);
        }

        return null;
    }

    private static bool TryDeserializeAndVerifyTypedHash<TPayload>(
        JsonElement root,
        string expectedPayloadHash,
        SyncOperationType operationType,
        out TPayload? payload,
        out SyncOperationApplyResult? conflictResult)
        where TPayload : class
    {
        try
        {
            payload = SyncCanonicalJson.Deserialize<TPayload>(root);
        }
        catch (JsonException exception)
        {
            payload = null;
            conflictResult = SyncOperationApplyResult.Conflict(
                "INVALID_PAYLOAD",
                $"Failed to deserialize v1 payload for {operationType}: {exception.Message}",
                operationType);
            return false;
        }

        if (payload is null)
        {
            conflictResult = SyncOperationApplyResult.Conflict(
                "INVALID_PAYLOAD",
                $"Payload for {operationType} deserialized to null.",
                operationType);
            return false;
        }

        // Re-canonicalize the typed v1 record and compare SHA-256 against expectedPayloadHash to reject
        // extra unknown properties, missing non-nullable defaults, or wire-format tampering.
        var typedHash = SyncCanonicalJson.ComputeSha256Hex(payload);
        if (!string.Equals(typedHash, expectedPayloadHash, StringComparison.Ordinal))
        {
            conflictResult = SyncOperationApplyResult.Conflict(
                "IDEMPOTENCY_MISMATCH",
                "Canonical SHA-256 hash of deserialized v1 payload does not match payload_hash.",
                operationType);
            return false;
        }

        conflictResult = null;
        return true;
    }

    private static bool IsSupportedOperationType(SyncOperationType operationType)
        => operationType is SyncOperationType.POST_INVENTORY_ADJUSTMENT
            or SyncOperationType.COMPLETE_SALES_ORDER
            or SyncOperationType.POST_SALES_RETURN
            or SyncOperationType.SETTLE_SALES_RETURN_REFUND
            or SyncOperationType.RECEIVE_PURCHASE_ORDER
            or SyncOperationType.CANCEL_REMAINING_PURCHASE_ORDER
            or SyncOperationType.POST_VENDOR_RETURN;

    private static SyncOperationType? TryInferOperationType(JsonElement root)
    {
        var hasInventoryTxn = root.TryGetProperty("inventory_txn", out _);
        var hasSalesOrder = root.TryGetProperty("sales_order", out _);
        var hasSalesReturn = root.TryGetProperty("sales_return", out _);
        var hasSalesReturnId = root.TryGetProperty("sales_return_id", out _);
        var hasSalesRefund = root.TryGetProperty("sales_refund", out _);
        var hasPurchaseOrderId = root.TryGetProperty("purchase_order_id", out _);
        var hasVendorReturn = root.TryGetProperty("vendor_return", out _);
        var hasVendorReturnOutTxn = root.TryGetProperty("vendor_return_out_txn", out _);

        if (hasInventoryTxn && !hasSalesOrder && !hasSalesReturn && !hasSalesReturnId
            && !hasPurchaseOrderId && !hasVendorReturn && !hasVendorReturnOutTxn)
        {
            return SyncOperationType.POST_INVENTORY_ADJUSTMENT;
        }

        if (hasSalesOrder && !hasInventoryTxn && !hasSalesReturn && !hasSalesReturnId
            && !hasPurchaseOrderId && !hasVendorReturn && !hasVendorReturnOutTxn)
        {
            return SyncOperationType.COMPLETE_SALES_ORDER;
        }

        if (hasSalesReturn && !hasInventoryTxn && !hasSalesOrder
            && !hasPurchaseOrderId && !hasVendorReturn && !hasVendorReturnOutTxn)
        {
            return SyncOperationType.POST_SALES_RETURN;
        }

        if (hasSalesReturnId && hasSalesRefund && !hasInventoryTxn && !hasSalesOrder && !hasSalesReturn
            && !hasPurchaseOrderId && !hasVendorReturn && !hasVendorReturnOutTxn)
        {
            return SyncOperationType.SETTLE_SALES_RETURN_REFUND;
        }

        if (hasPurchaseOrderId && !hasInventoryTxn && !hasSalesOrder && !hasSalesReturn && !hasSalesReturnId
            && !hasVendorReturn && !hasVendorReturnOutTxn)
        {
            var hasReceivedOn = root.TryGetProperty("received_on", out _);
            var hasResultingStatus = root.TryGetProperty("resulting_status", out _);
            var hasClosedAt = root.TryGetProperty("closed_at", out _);
            var hasReasonCode = root.TryGetProperty("reason_code", out _);

            if ((hasReceivedOn || hasResultingStatus) && !hasClosedAt && !hasReasonCode)
            {
                return SyncOperationType.RECEIVE_PURCHASE_ORDER;
            }

            if ((hasClosedAt || hasReasonCode) && !hasReceivedOn && !hasResultingStatus)
            {
                return SyncOperationType.CANCEL_REMAINING_PURCHASE_ORDER;
            }
        }

        if (hasVendorReturn && hasVendorReturnOutTxn
            && !hasInventoryTxn && !hasSalesOrder && !hasSalesReturn && !hasSalesReturnId && !hasPurchaseOrderId)
        {
            return SyncOperationType.POST_VENDOR_RETURN;
        }

        return null;
    }
}

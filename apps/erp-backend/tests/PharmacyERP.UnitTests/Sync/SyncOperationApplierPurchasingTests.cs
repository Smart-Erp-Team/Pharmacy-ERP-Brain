using PharmacyERP.Application.Features.Integration.Interfaces;
using PharmacyERP.Application.Features.Purchasing.Repositories.Interfaces;
using PharmacyERP.Infrastructure.Persistence.Repositories.Integration;

namespace PharmacyERP.UnitTests.Sync;

/// <summary>
/// Unit tests for Stage 3 Cloud sync push replay (<see cref="SyncOperationType.RECEIVE_PURCHASE_ORDER"/>,
/// <see cref="SyncOperationType.CANCEL_REMAINING_PURCHASE_ORDER"/>, and <see cref="SyncOperationType.POST_VENDOR_RETURN"/>)
/// and <see cref="SyncPurchasingFactRepository"/>.
/// </summary>
public sealed class SyncOperationApplierPurchasingTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly FixedDate = new(2026, 12, 8);

    [Fact]
    public async Task ReceivePurchaseOrder_MultiBatchAndMultiLocation_ReplaysExactWacLandedCostAndDraftToPostedLedger()
    {
        var harness = new PurchasingSyncApplierHarness();
        var poId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var uomId = Guid.NewGuid();
        var poLineId = Guid.NewGuid();

        var locHigh = new Guid("ffffffff-0000-0000-0000-000000000002");
        var locLow = new Guid("00000001-0000-0000-0000-000000000001");

        var poLine = PurchaseOrderLine.Create(
            harness.OrganizationId, poId, productId, uomId,
            enteredOrderedQty: 10m, conversionSnapshot: 1m, unitCostEntered: 10.00m, poLineId: poLineId);
        var po = PurchaseOrder.CreateDraft(
            harness.OrganizationId, Guid.NewGuid(), harness.BranchId, harness.EmployeeId,
            "PO-SYNC-001", "EGP", additionalCosts: 10.00m, "idem-po-1", [poLine], createdAt: FixedNow.AddDays(-2), purchaseOrderId: poId);
        po.Approve(FixedNow.AddDays(-2));
        po.MarkOrdered(FixedNow.AddDays(-1));

        harness.PurchasingRepo
            .Setup(r => r.GetPurchaseOrderWithLinesForUpdateAsync(harness.OrganizationId, harness.BranchId, poId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(po);

        var expiry1 = new DateOnly(2027, 12, 31);
        var expiry2 = new DateOnly(2028, 6, 30);
        var mfg = new DateOnly(2026, 1, 1);
        var batchId1 = DeterministicBatchIdGenerator.Generate(harness.OrganizationId, productId, "LOT-A", expiry1);
        var batchId2 = DeterministicBatchIdGenerator.Generate(harness.OrganizationId, productId, "LOT-B", expiry2);

        var batch1 = InventoryBatch.CreateDatedBatch(harness.OrganizationId, productId, "LOT-A", expiry1, mfg, BatchQualityStatus.AVAILABLE, FixedNow);
        var batch2 = InventoryBatch.CreateDatedBatch(harness.OrganizationId, productId, "LOT-B", expiry2, mfg, BatchQualityStatus.AVAILABLE, FixedNow);

        harness.BatchRepo
            .Setup(r => r.GetByIdsAsync(harness.OrganizationId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, InventoryBatch>());
        harness.BatchRepo
            .Setup(r => r.GetOrCreateBatchesAsync(
                harness.OrganizationId,
                It.IsAny<IReadOnlyCollection<(Guid ProductId, string BatchNumber, DateOnly? ExpiresOn, DateOnly? ManufacturedOn)>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, InventoryBatch>
            {
                [batchId1] = batch1,
                [batchId2] = batch2
            });

        var balanceLow = StockBalance.Create(harness.OrganizationId, locLow, batchId2, FixedNow);
        var balanceHigh = StockBalance.CreateInitial(harness.OrganizationId, locHigh, batchId1, initialQtyBase: 2m, initialCostBase: 10.0000m, now: FixedNow);

        (Guid LocationId, Guid BatchId)[]? capturedLockKeys = null;
        harness.StockBalanceRepo
            .Setup(r => r.GetOrCreateForUpdateBatchAsync(
                harness.OrganizationId,
                It.IsAny<IReadOnlyCollection<(Guid LocationId, Guid BatchId)>>(),
                FixedNow,
                It.IsAny<CancellationToken>()))
            .Callback<Guid, IReadOnlyCollection<(Guid LocationId, Guid BatchId)>, DateTimeOffset, CancellationToken>(
                (_, keys, _, _) => capturedLockKeys = keys.ToArray())
            .ReturnsAsync(new Dictionary<(Guid LocationId, Guid BatchId), StockBalance>
            {
                [(locLow, batchId2)] = balanceLow,
                [(locHigh, batchId1)] = balanceHigh
            });

        // Multi-batch + multi-location receiving on the same PO line (3 units -> locHigh/LOT-A, 7 units -> locLow/LOT-B)
        // Pro-rata release: 10.00 * (3/10) = 3.00, 10.00 * (10/10) - 3.00 = 7.00
        // Incoming costs: 10 + 3/3 = 11.0000, 10 + 7/7 = 11.0000
        var txnId = Guid.NewGuid();
        var auditId = Guid.NewGuid();
        var payload = new ReceivePurchaseOrderSyncPayloadV1(
            PurchaseOrderId: poId,
            OrganizationId: harness.OrganizationId,
            BranchId: harness.BranchId,
            PoNo: "PO-SYNC-001",
            ResultingStatus: PurchaseOrderStatus.RECEIVED,
            ReceivedOn: FixedDate,
            PostedAt: FixedNow,
            SupplierInvoiceNo: "  SUP-INV-99  ",
            LineDeltas:
            [
                new SyncPurchaseReceiptLineDeltaFactV1(poLineId, productId, uomId, 3m, 0m, 3.00m, 11.0000m, locHigh),
                new SyncPurchaseReceiptLineDeltaFactV1(poLineId, productId, uomId, 7m, 0m, 7.00m, 11.0000m, locLow)
            ],
            PurchaseReceiptTxn: new SyncInventoryTxnFactV1(
                InventoryTxnId: txnId,
                OrganizationId: harness.OrganizationId,
                BranchId: harness.BranchId,
                TransactionNo: "RCV-SYNC-001",
                TransactionType: InventoryTransactionType.PURCHASE_RECEIPT,
                Status: InventoryTransactionStatus.POSTED,
                ReasonCode: "PO_RECEIPT",
                Note: "Two-location receipt",
                IdempotencyKey: "idem-rcv-sync-1",
                CreatedByEmployeeId: harness.EmployeeId,
                ReversesInventoryTxnId: null,
                SalesOrderId: null,
                SalesReturnId: null,
                CreatedAt: FixedNow,
                PostedAt: FixedNow,
                Lines:
                [
                    new SyncInventoryTxnLineFactV1(
                        Guid.NewGuid(), productId, locHigh, batchId1, "LOT-A", mfg, expiry1,
                        uomId, 3m, 1m, 3m, 11.0000m, PurchaseOrderLineId: poLineId),
                    new SyncInventoryTxnLineFactV1(
                        Guid.NewGuid(), productId, locLow, batchId2, "LOT-B", mfg, expiry2,
                        uomId, 7m, 1m, 7m, 11.0000m, PurchaseOrderLineId: poLineId)
                ],
                PurchaseOrderId: poId,
                VendorReturnId: null,
                SupplierInvoiceNo: "SUP-INV-99"),
            Audit: BuildAudit(auditId, harness.UserId, harness.EmployeeId, "PO_RECEIVED", "purchasing", "PURCHASE_ORDER", poId));

        var json = SyncCanonicalJson.SerializeToCanonicalJson(payload);
        var hash = SyncCanonicalJson.ComputeSha256Hex(payload);

        // Pass expectedOperationType: null to verify SYNC_INBOX conflict retry type inference!
        var result = await harness.Applier.ApplyExactFactAsync(
            harness.OrganizationId, harness.BranchId, Guid.NewGuid(), 1, hash, json, expectedOperationType: null);

        Assert.True(result.IsApplied);
        Assert.Equal(SyncOperationType.RECEIVE_PURCHASE_ORDER, result.ResolvedOperationType);
        Assert.Equal(PurchaseOrderStatus.RECEIVED, po.Status);
        Assert.Equal(10m, poLine.ReceivedQtyBase);
        Assert.Equal(0m, poLine.RejectedQtyBase);

        // Deterministic (LocationId ASC, BatchId ASC) lock order
        Assert.NotNull(capturedLockKeys);
        Assert.Equal([(locLow, batchId2), (locHigh, batchId1)], capturedLockKeys!.ToArray());

        // WAC verification: (2*10 + 3*11)/5 = 10.6000; 7*11/7 = 11.0000
        Assert.Equal(5m, balanceHigh.OnHandQtyBase);
        Assert.Equal(10.6000m, balanceHigh.AverageUnitCost);
        Assert.Equal(7m, balanceLow.OnHandQtyBase);
        Assert.Equal(11.0000m, balanceLow.AverageUnitCost);

        // Draft -> SaveChangesAsync -> Posted ledger sequence
        Assert.NotNull(harness.AddedTxn);
        Assert.Equal(InventoryTransactionStatus.POSTED, harness.AddedTxn!.Status);
        Assert.Equal(InventoryTransactionType.PURCHASE_RECEIPT, harness.AddedTxn.TransactionType);
        Assert.Equal(poId, harness.AddedTxn.PurchaseOrderId);
        Assert.Equal("SUP-INV-99", harness.AddedTxn.SupplierInvoiceNo);
        Assert.Equal([InventoryTransactionStatus.DRAFT], harness.StatusesAtSaveChanges);
        Assert.Equal(2, harness.SaveChangesCalls); // once for new batch flush, once for DRAFT txn flush

        Assert.Single(harness.AddedAudits);
        Assert.Equal(auditId, harness.AddedAudits[0].AuditLogId);
        harness.OutboxService.Verify(
            o => o.EnqueueAsync("purchasing.po.received", harness.BranchId, It.IsAny<object>(), "1.0", It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task ReceivePurchaseOrder_AllRejectedReceipt_UpdatesRejectedQtyWithoutLedgerOrStockMutation()
    {
        var harness = new PurchasingSyncApplierHarness();
        var poId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var uomId = Guid.NewGuid();
        var poLineId = Guid.NewGuid();

        var poLine = PurchaseOrderLine.Create(
            harness.OrganizationId, poId, productId, uomId, 5m, 1m, 20.00m, poLineId: poLineId);
        var po = PurchaseOrder.CreateDraft(
            harness.OrganizationId, Guid.NewGuid(), harness.BranchId, harness.EmployeeId,
            "PO-REJ-001", "EGP", 0m, "idem-po-rej", [poLine], createdAt: FixedNow.AddDays(-1), purchaseOrderId: poId);
        po.Approve(FixedNow.AddDays(-1));
        po.MarkOrdered(FixedNow.AddHours(-12));

        harness.PurchasingRepo
            .Setup(r => r.GetPurchaseOrderWithLinesForUpdateAsync(harness.OrganizationId, harness.BranchId, poId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(po);

        var auditId = Guid.NewGuid();
        var payload = new ReceivePurchaseOrderSyncPayloadV1(
            PurchaseOrderId: poId,
            OrganizationId: harness.OrganizationId,
            BranchId: harness.BranchId,
            PoNo: "PO-REJ-001",
            ResultingStatus: PurchaseOrderStatus.PARTIALLY_RECEIVED,
            ReceivedOn: FixedDate,
            PostedAt: FixedNow,
            SupplierInvoiceNo: null,
            LineDeltas: [new SyncPurchaseReceiptLineDeltaFactV1(poLineId, productId, uomId, 0m, 5m, 0m, 0m)],
            PurchaseReceiptTxn: null,
            Audit: BuildAudit(auditId, harness.UserId, harness.EmployeeId, "PO_RECEIVED", "purchasing", "PURCHASE_ORDER", poId));

        var json = SyncCanonicalJson.SerializeToCanonicalJson(payload);
        var hash = SyncCanonicalJson.ComputeSha256Hex(payload);

        var result = await harness.Applier.ApplyExactFactAsync(
            harness.OrganizationId, harness.BranchId, Guid.NewGuid(), 1, hash, json, expectedOperationType: null);

        Assert.True(result.IsApplied);
        Assert.Equal(SyncOperationType.RECEIVE_PURCHASE_ORDER, result.ResolvedOperationType);
        Assert.Equal(PurchaseOrderStatus.PARTIALLY_RECEIVED, po.Status);
        Assert.Equal(0m, poLine.ReceivedQtyBase);
        Assert.Equal(5m, poLine.RejectedQtyBase);
        Assert.Equal(5m, poLine.GetRemainingQtyBase());
        Assert.Null(harness.AddedTxn);
        Assert.Equal(0, harness.SaveChangesCalls);
        harness.BatchRepo.Verify(r => r.GetByIdsAsync(It.IsAny<Guid>(), It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()), Times.Never);
        harness.StockBalanceRepo.Verify(r => r.GetOrCreateForUpdateBatchAsync(It.IsAny<Guid>(), It.IsAny<IReadOnlyList<(Guid, Guid)>>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
        Assert.Single(harness.AddedAudits);
        Assert.Equal(auditId, harness.AddedAudits[0].AuditLogId);
    }

    [Fact]
    public async Task CancelRemainingPurchaseOrder_HappyPathAndInference_ClosesPoAndReplicatesAudit()
    {
        var harness = new PurchasingSyncApplierHarness();
        var poId = Guid.NewGuid();
        var poLineId = Guid.NewGuid();
        var poLine = PurchaseOrderLine.Create(
            harness.OrganizationId, poId, Guid.NewGuid(), Guid.NewGuid(), 10m, 1m, 15.00m, poLineId: poLineId);
        var po = PurchaseOrder.CreateDraft(
            harness.OrganizationId, Guid.NewGuid(), harness.BranchId, harness.EmployeeId,
            "PO-CANCEL-001", "EGP", 5.00m, "idem-po-cancel", [poLine], createdAt: FixedNow.AddDays(-2), purchaseOrderId: poId);
        po.Approve(FixedNow.AddDays(-2));
        po.MarkOrdered(FixedNow.AddDays(-1));
        po.ApplyReceiptProgress(new Dictionary<Guid, (decimal, decimal)> { [poLineId] = (4m, 0m) }, FixedNow.AddHours(-2));

        harness.PurchasingRepo
            .Setup(r => r.GetPurchaseOrderWithLinesForUpdateAsync(harness.OrganizationId, harness.BranchId, poId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(po);

        var auditId = Guid.NewGuid();
        var payload = new CancelRemainingPurchaseOrderSyncPayloadV1(
            PurchaseOrderId: poId,
            OrganizationId: harness.OrganizationId,
            BranchId: harness.BranchId,
            PoNo: "PO-CANCEL-001",
            ReasonCode: "SUPPLIER_SHORTAGE",
            Note: "Supplier could not fulfill remainder",
            ClosedAt: FixedNow,
            LineDeltas: [new SyncCancelRemainingLineDeltaFactV1(poLineId, 6m)],
            Audit: BuildAudit(auditId, harness.UserId, harness.EmployeeId, "PO_REMAINING_CANCELLED", "purchasing", "PURCHASE_ORDER", poId));

        var json = SyncCanonicalJson.SerializeToCanonicalJson(payload);
        var hash = SyncCanonicalJson.ComputeSha256Hex(payload);

        var result = await harness.Applier.ApplyExactFactAsync(
            harness.OrganizationId, harness.BranchId, Guid.NewGuid(), 1, hash, json, expectedOperationType: null);

        Assert.True(result.IsApplied);
        Assert.Equal(SyncOperationType.CANCEL_REMAINING_PURCHASE_ORDER, result.ResolvedOperationType);
        Assert.Equal(PurchaseOrderStatus.CLOSED, po.Status);
        Assert.Equal(6m, poLine.CancelledQtyBase);
        Assert.Equal(0m, poLine.GetRemainingQtyBase());
        Assert.Equal(FixedNow, po.UpdatedAt);
        Assert.Single(harness.AddedAudits);
        Assert.Equal(auditId, harness.AddedAudits[0].AuditLogId);
        harness.OutboxService.Verify(
            o => o.EnqueueAsync("purchasing.po.remaining_cancelled", harness.BranchId, It.IsAny<object>(), "1.0", It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task PostVendorReturn_HappyPathAndInference_StagesDraftBeforePostDecrementsStockAndPreservesWac()
    {
        var harness = new PurchasingSyncApplierHarness();
        var vendorReturnId = Guid.NewGuid();
        var vendorReturnLineId1 = Guid.NewGuid();
        var vendorReturnLineId2 = Guid.NewGuid();
        var supplierId = Guid.NewGuid();
        var poLineId1 = Guid.NewGuid();
        var poLineId2 = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var uomId = Guid.NewGuid();

        var locHigh = new Guid("ffffffff-0000-0000-0000-000000000002");
        var locLow = new Guid("00000001-0000-0000-0000-000000000001");
        var expiry = new DateOnly(2028, 3, 31);
        var batchId = DeterministicBatchIdGenerator.Generate(harness.OrganizationId, productId, "LOT-VR", expiry);
        var existingBatch = InventoryBatch.CreateDatedBatch(harness.OrganizationId, productId, "LOT-VR", expiry, null, BatchQualityStatus.AVAILABLE, FixedNow.AddDays(-5));

        harness.BatchRepo
            .Setup(r => r.GetByIdsAsync(harness.OrganizationId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, InventoryBatch> { [batchId] = existingBatch });

        var balanceLow = StockBalance.CreateInitial(harness.OrganizationId, locLow, batchId, 10m, 12.5000m, FixedNow.AddDays(-1));
        var balanceHigh = StockBalance.CreateInitial(harness.OrganizationId, locHigh, batchId, 8m, 14.0000m, FixedNow.AddDays(-1));

        (Guid LocationId, Guid BatchId)[]? capturedLockKeys = null;
        harness.StockBalanceRepo
            .Setup(r => r.GetOrCreateForUpdateBatchAsync(
                harness.OrganizationId,
                It.IsAny<IReadOnlyCollection<(Guid LocationId, Guid BatchId)>>(),
                FixedNow,
                It.IsAny<CancellationToken>()))
            .Callback<Guid, IReadOnlyCollection<(Guid LocationId, Guid BatchId)>, DateTimeOffset, CancellationToken>(
                (_, keys, _, _) => capturedLockKeys = keys.ToArray())
            .ReturnsAsync(new Dictionary<(Guid LocationId, Guid BatchId), StockBalance>
            {
                [(locLow, batchId)] = balanceLow,
                [(locHigh, batchId)] = balanceHigh
            });

        var auditId = Guid.NewGuid();
        var txnId = Guid.NewGuid();
        var payload = new PostVendorReturnSyncPayloadV1(
            VendorReturn: new SyncVendorReturnFactV1(
                VendorReturnId: vendorReturnId,
                OrganizationId: harness.OrganizationId,
                SupplierId: supplierId,
                BranchId: harness.BranchId,
                CreatedByEmployeeId: harness.EmployeeId,
                ReturnNo: "VR-SYNC-001",
                Status: VendorReturnStatus.POSTED,
                ReasonCode: "DAMAGED_ON_ARRIVAL",
                Note: "Returned damaged packs",
                IdempotencyKey: "idem-vr-sync-1",
                CreatedAt: FixedNow.AddMinutes(-5),
                PostedAt: FixedNow,
                Lines:
                [
                    new SyncVendorReturnLineFactV1(vendorReturnLineId1, poLineId1, productId, batchId, locHigh, 3m, 14.0000m, "DAMAGED"),
                    new SyncVendorReturnLineFactV1(vendorReturnLineId2, poLineId2, productId, batchId, locLow, 4m, 12.5000m, "SHORT_EXPIRY")
                ]),
            VendorReturnOutTxn: new SyncInventoryTxnFactV1(
                InventoryTxnId: txnId,
                OrganizationId: harness.OrganizationId,
                BranchId: harness.BranchId,
                TransactionNo: "VRO-SYNC-001",
                TransactionType: InventoryTransactionType.VENDOR_RETURN_OUT,
                Status: InventoryTransactionStatus.POSTED,
                ReasonCode: "DAMAGED_ON_ARRIVAL",
                Note: "Returned damaged packs",
                IdempotencyKey: "idem-vro-sync-1",
                CreatedByEmployeeId: harness.EmployeeId,
                ReversesInventoryTxnId: null,
                SalesOrderId: null,
                SalesReturnId: null,
                CreatedAt: FixedNow.AddMinutes(-5),
                PostedAt: FixedNow,
                Lines:
                [
                    new SyncInventoryTxnLineFactV1(
                        Guid.NewGuid(), productId, locHigh, batchId, "LOT-VR", null, expiry,
                        uomId, 3m, 1m, -3m, 14.0000m, VendorReturnLineId: vendorReturnLineId1),
                    new SyncInventoryTxnLineFactV1(
                        Guid.NewGuid(), productId, locLow, batchId, "LOT-VR", null, expiry,
                        uomId, 4m, 1m, -4m, 12.5000m, VendorReturnLineId: vendorReturnLineId2)
                ],
                PurchaseOrderId: null,
                VendorReturnId: vendorReturnId),
            Audit: BuildAudit(auditId, harness.UserId, harness.EmployeeId, "VENDOR_RETURN_POSTED", "purchasing", "VENDOR_RETURN", vendorReturnId));

        var json = SyncCanonicalJson.SerializeToCanonicalJson(payload);
        var hash = SyncCanonicalJson.ComputeSha256Hex(payload);

        var result = await harness.Applier.ApplyExactFactAsync(
            harness.OrganizationId, harness.BranchId, Guid.NewGuid(), 1, hash, json, expectedOperationType: null);

        Assert.True(result.IsApplied);
        Assert.Equal(SyncOperationType.POST_VENDOR_RETURN, result.ResolvedOperationType);

        // Deterministic lock order (locLow before locHigh)
        Assert.NotNull(capturedLockKeys);
        Assert.Equal([(locLow, batchId), (locHigh, batchId)], capturedLockKeys!.ToArray());

        // Stock decremented and WAC preserved
        Assert.Equal(5m, balanceHigh.OnHandQtyBase);
        Assert.Equal(14.0000m, balanceHigh.AverageUnitCost);
        Assert.Equal(6m, balanceLow.OnHandQtyBase);
        Assert.Equal(12.5000m, balanceLow.AverageUnitCost);

        // Both VendorReturn and InventoryTxn flushed as DRAFT then transitioned to POSTED
        Assert.NotNull(harness.AddedVendorReturn);
        Assert.Equal(VendorReturnStatus.POSTED, harness.AddedVendorReturn!.Status);
        Assert.Equal(FixedNow, harness.AddedVendorReturn.PostedAt);
        Assert.Equal([VendorReturnStatus.DRAFT], harness.VendorReturnStatusesAtSaveChanges);

        Assert.NotNull(harness.AddedTxn);
        Assert.Equal(InventoryTransactionStatus.POSTED, harness.AddedTxn!.Status);
        Assert.Equal(vendorReturnId, harness.AddedTxn.VendorReturnId);
        Assert.Equal([InventoryTransactionStatus.DRAFT], harness.StatusesAtSaveChanges);

        // Existing batch only (never creates missing batches)
        harness.BatchRepo.Verify(
            r => r.GetOrCreateBatchesAsync(It.IsAny<Guid>(), It.IsAny<IReadOnlyCollection<(Guid, string, DateOnly?, DateOnly?)>>(), It.IsAny<CancellationToken>()),
            Times.Never);

        Assert.Single(harness.AddedAudits);
        Assert.Equal(auditId, harness.AddedAudits[0].AuditLogId);
        harness.OutboxService.Verify(
            o => o.EnqueueAsync("purchasing.vendor_return.posted", harness.BranchId, It.IsAny<object>(), "1.0", It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task PurchasingConflicts_VerifyHashTenantParityStateBatchReferenceOutOfStockAndUnsupported()
    {
        // 1. IDEMPOTENCY_MISMATCH
        var h1 = new PurchasingSyncApplierHarness();
        var poId = Guid.NewGuid();
        var poLineId = Guid.NewGuid();
        var prodId = Guid.NewGuid();
        var uomId = Guid.NewGuid();
        var cancelPayload = new CancelRemainingPurchaseOrderSyncPayloadV1(
            poId, h1.OrganizationId, h1.BranchId, "PO-1", "SHORTAGE", null, FixedNow,
            [new SyncCancelRemainingLineDeltaFactV1(poLineId, 2m)],
            BuildAudit(Guid.NewGuid(), h1.UserId, h1.EmployeeId, "PO_REMAINING_CANCELLED", "purchasing", "PURCHASE_ORDER", poId));
        var cancelJson = SyncCanonicalJson.SerializeToCanonicalJson(cancelPayload);
        var wrongHash = new string('a', 64);

        var idempotencyMismatch = await h1.Applier.ApplyExactFactAsync(
            h1.OrganizationId, h1.BranchId, Guid.NewGuid(), 1, wrongHash, cancelJson, SyncOperationType.CANCEL_REMAINING_PURCHASE_ORDER);
        Assert.Equal("IDEMPOTENCY_MISMATCH", idempotencyMismatch.ConflictCode);

        // 2. TENANT_BRANCH_MISMATCH
        var tenantMismatch = await h1.Applier.ApplyExactFactAsync(
            h1.OrganizationId, Guid.NewGuid(), Guid.NewGuid(), 1, SyncCanonicalJson.ComputeSha256Hex(cancelPayload), cancelJson);
        Assert.Equal("TENANT_BRANCH_MISMATCH", tenantMismatch.ConflictCode);

        // 3. REFERENCE_NOT_FOUND (missing PO)
        h1.PurchasingRepo
            .Setup(r => r.GetPurchaseOrderWithLinesForUpdateAsync(h1.OrganizationId, h1.BranchId, poId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((PurchaseOrder?)null);
        var missingPo = await h1.Applier.ApplyExactFactAsync(
            h1.OrganizationId, h1.BranchId, Guid.NewGuid(), 1, SyncCanonicalJson.ComputeSha256Hex(cancelPayload), cancelJson);
        Assert.Equal("REFERENCE_NOT_FOUND", missingPo.ConflictCode);

        // 4. INVALID_STATE_TRANSITION (cancel on CLOSED PO)
        var line = PurchaseOrderLine.Create(h1.OrganizationId, poId, prodId, uomId, 5m, 1m, 10m, poLineId: poLineId);
        var closedPo = PurchaseOrder.CreateDraft(h1.OrganizationId, Guid.NewGuid(), h1.BranchId, h1.EmployeeId, "PO-1", "EGP", 0m, "k-closed", [line], purchaseOrderId: poId);
        closedPo.Approve(FixedNow);
        closedPo.MarkOrdered(FixedNow);
        closedPo.CancelRemaining(FixedNow);
        h1.PurchasingRepo
            .Setup(r => r.GetPurchaseOrderWithLinesForUpdateAsync(h1.OrganizationId, h1.BranchId, poId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(closedPo);
        var closedStateConflict = await h1.Applier.ApplyExactFactAsync(
            h1.OrganizationId, h1.BranchId, Guid.NewGuid(), 1, SyncCanonicalJson.ComputeSha256Hex(cancelPayload), cancelJson);
        Assert.Equal("INVALID_STATE_TRANSITION", closedStateConflict.ConflictCode);

        // 5. FACT_PARITY_MISMATCH (over-receipt AND pro-rata released additional cost mismatch)
        var openLine = PurchaseOrderLine.Create(h1.OrganizationId, poId, prodId, uomId, 5m, 1m, 10m, poLineId: poLineId);
        var orderedPo = PurchaseOrder.CreateDraft(h1.OrganizationId, Guid.NewGuid(), h1.BranchId, h1.EmployeeId, "PO-1", "EGP", 10.00m, "k-open", [openLine], purchaseOrderId: poId);
        orderedPo.Approve(FixedNow);
        orderedPo.MarkOrdered(FixedNow);
        h1.PurchasingRepo
            .Setup(r => r.GetPurchaseOrderWithLinesForUpdateAsync(h1.OrganizationId, h1.BranchId, poId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(orderedPo);

        var locId = Guid.NewGuid();
        var expiry = new DateOnly(2028, 1, 1);
        var batchId = DeterministicBatchIdGenerator.Generate(h1.OrganizationId, prodId, "B-CONFLICT", expiry);
        var overReceiptPayload = BuildSimpleReceivePayload(h1, poId, poLineId, prodId, uomId, locId, batchId, "B-CONFLICT", expiry, acceptedQty: 6m, releasedCost: 10m, PurchaseOrderStatus.RECEIVED);
        var overReceipt = await h1.Applier.ApplyExactFactAsync(
            h1.OrganizationId, h1.BranchId, Guid.NewGuid(), 1, SyncCanonicalJson.ComputeSha256Hex(overReceiptPayload), SyncCanonicalJson.SerializeToCanonicalJson(overReceiptPayload));
        Assert.Equal("FACT_PARITY_MISMATCH", overReceipt.ConflictCode);

        var wrongCostPayload = BuildSimpleReceivePayload(h1, poId, poLineId, prodId, uomId, locId, batchId, "B-CONFLICT", expiry, acceptedQty: 5m, releasedCost: 9.99m, PurchaseOrderStatus.RECEIVED);
        var wrongCost = await h1.Applier.ApplyExactFactAsync(
            h1.OrganizationId, h1.BranchId, Guid.NewGuid(), 1, SyncCanonicalJson.ComputeSha256Hex(wrongCostPayload), SyncCanonicalJson.SerializeToCanonicalJson(wrongCostPayload));
        Assert.Equal("FACT_PARITY_MISMATCH", wrongCost.ConflictCode);

        // 6. BATCH_ATTRIBUTE_CONFLICT on RECEIVE_PURCHASE_ORDER
        var validReceivePayload = BuildSimpleReceivePayload(h1, poId, poLineId, prodId, uomId, locId, batchId, "B-CONFLICT", expiry, acceptedQty: 5m, releasedCost: 10.00m, PurchaseOrderStatus.RECEIVED);
        var conflictingCloudBatch = InventoryBatch.CreateDatedBatch(h1.OrganizationId, prodId, "B-CONFLICT", expiry, manufacturedOn: new DateOnly(2025, 1, 1), BatchQualityStatus.AVAILABLE, FixedNow);
        h1.BatchRepo
            .Setup(r => r.GetByIdsAsync(h1.OrganizationId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, InventoryBatch> { [batchId] = conflictingCloudBatch });
        var batchConflict = await h1.Applier.ApplyExactFactAsync(
            h1.OrganizationId, h1.BranchId, Guid.NewGuid(), 1, SyncCanonicalJson.ComputeSha256Hex(validReceivePayload), SyncCanonicalJson.SerializeToCanonicalJson(validReceivePayload));
        Assert.Equal("BATCH_ATTRIBUTE_CONFLICT", batchConflict.ConflictCode);

        // 7. REFERENCE_NOT_FOUND (missing batch on POST_VENDOR_RETURN) & OUT_OF_STOCK
        var vrPayload = BuildSimpleVendorReturnPayload(h1, poLineId, prodId, uomId, locId, batchId, "B-CONFLICT", expiry, qty: 4m);
        var vrJson = SyncCanonicalJson.SerializeToCanonicalJson(vrPayload);
        var vrHash = SyncCanonicalJson.ComputeSha256Hex(vrPayload);

        h1.BatchRepo
            .Setup(r => r.GetByIdsAsync(h1.OrganizationId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, InventoryBatch>());
        var missingBatch = await h1.Applier.ApplyExactFactAsync(h1.OrganizationId, h1.BranchId, Guid.NewGuid(), 1, vrHash, vrJson);
        Assert.Equal("REFERENCE_NOT_FOUND", missingBatch.ConflictCode);

        var matchingBatch = InventoryBatch.CreateDatedBatch(h1.OrganizationId, prodId, "B-CONFLICT", expiry, null, BatchQualityStatus.AVAILABLE, FixedNow);
        h1.BatchRepo
            .Setup(r => r.GetByIdsAsync(h1.OrganizationId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, InventoryBatch> { [batchId] = matchingBatch });
        h1.StockBalanceRepo
            .Setup(r => r.GetOrCreateForUpdateBatchAsync(h1.OrganizationId, It.IsAny<IReadOnlyList<(Guid, Guid)>>(), FixedNow, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<(Guid, Guid), StockBalance>
            {
                [(locId, batchId)] = StockBalance.CreateInitial(h1.OrganizationId, locId, batchId, initialQtyBase: 1m, initialCostBase: 10m, now: FixedNow)
            });
        var outOfStock = await h1.Applier.ApplyExactFactAsync(h1.OrganizationId, h1.BranchId, Guid.NewGuid(), 1, vrHash, vrJson);
        Assert.Equal("OUT_OF_STOCK", outOfStock.ConflictCode);

        // 8. Unsupported (SyncOperationType)999 & Stage 2 inference exclusion of Stage 3 keys
        var unsupported = await h1.Applier.ApplyExactFactAsync(
            h1.OrganizationId, h1.BranchId, Guid.NewGuid(), 1, vrHash, vrJson, (SyncOperationType)999);
        Assert.Equal("UNSUPPORTED_OPERATION_TYPE", unsupported.ConflictCode);

        const string ambiguousJson = "{\"inventory_txn\":{},\"purchase_order_id\":\"11111111-1111-1111-1111-111111111111\"}";
        using var ambiguousDoc = JsonDocument.Parse(ambiguousJson);
        var ambiguousHash = SyncCanonicalJson.ComputeSha256Hex(ambiguousDoc.RootElement);
        var ambiguousInference = await h1.Applier.ApplyExactFactAsync(
            h1.OrganizationId, h1.BranchId, Guid.NewGuid(), 1, ambiguousHash, ambiguousJson, expectedOperationType: null);
        Assert.Equal("UNSUPPORTED_OPERATION_TYPE", ambiguousInference.ConflictCode);
    }

    [Fact]
    public async Task SyncPurchasingFactRepository_GuardsLoadsOrderedLinesFiltersByBranchAndStagesVendorReturnWithoutSaving()
    {
        var tenant = new TenantContext();
        var options = new DbContextOptionsBuilder<PharmacyDbContext>()
            .UseInMemoryDatabase($"sync_purchasing_repo_{Guid.NewGuid():N}")
            .Options;

        await using var db = new PurchasingSyncRepoTestDbContext(options, tenant);
        var repo = new SyncPurchasingFactRepository(db);

        var orgA = Guid.NewGuid();
        var branchA = Guid.NewGuid();
        var branchB = Guid.NewGuid();
        var poId = Guid.NewGuid();

        await Assert.ThrowsAsync<ArgumentException>(() => repo.GetPurchaseOrderWithLinesForUpdateAsync(Guid.Empty, branchA, poId));
        await Assert.ThrowsAsync<ArgumentException>(() => repo.GetPurchaseOrderWithLinesForUpdateAsync(orgA, Guid.Empty, poId));
        await Assert.ThrowsAsync<ArgumentException>(() => repo.GetPurchaseOrderWithLinesForUpdateAsync(orgA, branchA, Guid.Empty));
        await Assert.ThrowsAsync<ArgumentNullException>(() => repo.AddVendorReturnAsync(null!));

        var lineIdHigh = new Guid("ffffffff-0000-0000-0000-000000000010");
        var lineIdLow = new Guid("00000001-0000-0000-0000-000000000001");
        var prodId = Guid.NewGuid();
        var uomId = Guid.NewGuid();
        var supplierId = Guid.NewGuid();
        var employeeId = Guid.NewGuid();

        var poLineHigh = PurchaseOrderLine.Create(orgA, poId, prodId, uomId, 2m, 1m, 5m, poLineId: lineIdHigh);
        var poLineLow = PurchaseOrderLine.Create(orgA, poId, prodId, uomId, 3m, 1m, 5m, poLineId: lineIdLow);
        var po = PurchaseOrder.CreateDraft(orgA, supplierId, branchA, employeeId, "PO-REPO-1", "EGP", 0m, "idem-repo-1", [poLineHigh, poLineLow], purchaseOrderId: poId);

        tenant.SetTenant(orgA);
        db.PurchaseOrders.Add(po);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        // Wrong branch returns null
        var wrongBranch = await repo.GetPurchaseOrderWithLinesForUpdateAsync(orgA, branchB, poId);
        Assert.Null(wrongBranch);

        // Matching org + branch returns tracked PO with lines loaded in PoLineId ASC order
        var loaded = await repo.GetPurchaseOrderWithLinesForUpdateAsync(orgA, branchA, poId);
        Assert.NotNull(loaded);
        Assert.Equal([lineIdLow, lineIdHigh], loaded!.Lines.Select(l => l.PoLineId).ToArray());
        Assert.Equal(EntityState.Unchanged, db.Entry(loaded).State);

        // Local EntityState.Added PO returned immediately before SaveChangesAsync
        var localPoId = Guid.NewGuid();
        var localLine = PurchaseOrderLine.Create(orgA, localPoId, prodId, uomId, 1m, 1m, 5m);
        var localPo = PurchaseOrder.CreateDraft(orgA, supplierId, branchA, employeeId, "PO-LOCAL-1", "EGP", 0m, "idem-local-1", [localLine], purchaseOrderId: localPoId);
        db.PurchaseOrders.Add(localPo);
        var loadedLocal = await repo.GetPurchaseOrderWithLinesForUpdateAsync(orgA, branchA, localPoId);
        Assert.Same(localPo, loadedLocal);

        // AddVendorReturnAsync stages EntityState.Added without calling SaveChangesAsync
        var vrId = Guid.NewGuid();
        var vr = VendorReturn.CreateDraft(orgA, supplierId, branchA, employeeId, "VR-REPO-1", "DAMAGED", "idem-vr-repo", vendorReturnId: vrId);
        vr.AddLine(VendorReturnLine.Create(orgA, vrId, branchA, lineIdLow, prodId, Guid.NewGuid(), Guid.NewGuid(), 1m, "DAMAGED", 5m));
        await repo.AddVendorReturnAsync(vr);
        Assert.Equal(EntityState.Added, db.Entry(vr).State);
    }

    private static ReceivePurchaseOrderSyncPayloadV1 BuildSimpleReceivePayload(
        PurchasingSyncApplierHarness harness,
        Guid poId,
        Guid poLineId,
        Guid productId,
        Guid uomId,
        Guid locationId,
        Guid batchId,
        string batchNumber,
        DateOnly expiry,
        decimal acceptedQty,
        decimal releasedCost,
        PurchaseOrderStatus resultingStatus)
    {
        var txnId = Guid.NewGuid();
        var unitCostBase = Math.Round(10m + (releasedCost / acceptedQty), 4, MidpointRounding.AwayFromZero);
        return new ReceivePurchaseOrderSyncPayloadV1(
            poId, harness.OrganizationId, harness.BranchId, "PO-1", resultingStatus, FixedDate, FixedNow, "INV-1",
            [new SyncPurchaseReceiptLineDeltaFactV1(poLineId, productId, uomId, acceptedQty, 0m, releasedCost, unitCostBase, locationId)],
            new SyncInventoryTxnFactV1(
                txnId, harness.OrganizationId, harness.BranchId, "RCV-1",
                InventoryTransactionType.PURCHASE_RECEIPT, InventoryTransactionStatus.POSTED,
                "PO_RECEIPT", null, "idem-rcv", harness.EmployeeId, null, null, null, FixedNow, FixedNow,
                [new SyncInventoryTxnLineFactV1(Guid.NewGuid(), productId, locationId, batchId, batchNumber, new DateOnly(2026, 2, 1), expiry, uomId, acceptedQty, 1m, acceptedQty, unitCostBase, PurchaseOrderLineId: poLineId)],
                PurchaseOrderId: poId, SupplierInvoiceNo: "INV-1"),
            BuildAudit(Guid.NewGuid(), harness.UserId, harness.EmployeeId, "PO_RECEIVED", "purchasing", "PURCHASE_ORDER", poId));
    }

    private static PostVendorReturnSyncPayloadV1 BuildSimpleVendorReturnPayload(
        PurchasingSyncApplierHarness harness,
        Guid poLineId,
        Guid productId,
        Guid uomId,
        Guid locationId,
        Guid batchId,
        string batchNumber,
        DateOnly expiry,
        decimal qty)
    {
        var vrId = Guid.NewGuid();
        var vrLineId = Guid.NewGuid();
        return new PostVendorReturnSyncPayloadV1(
            new SyncVendorReturnFactV1(
                vrId, harness.OrganizationId, Guid.NewGuid(), harness.BranchId, harness.EmployeeId,
                "VR-1", VendorReturnStatus.POSTED, "DAMAGED", null, "idem-vr", FixedNow, FixedNow,
                [new SyncVendorReturnLineFactV1(vrLineId, poLineId, productId, batchId, locationId, qty, 10m, "DAMAGED")]),
            new SyncInventoryTxnFactV1(
                Guid.NewGuid(), harness.OrganizationId, harness.BranchId, "VRO-1",
                InventoryTransactionType.VENDOR_RETURN_OUT, InventoryTransactionStatus.POSTED,
                "DAMAGED", null, "idem-vro", harness.EmployeeId, null, null, null, FixedNow, FixedNow,
                [new SyncInventoryTxnLineFactV1(Guid.NewGuid(), productId, locationId, batchId, batchNumber, null, expiry, uomId, qty, 1m, -qty, 10m, VendorReturnLineId: vrLineId)],
                VendorReturnId: vrId),
            BuildAudit(Guid.NewGuid(), harness.UserId, harness.EmployeeId, "VENDOR_RETURN_POSTED", "purchasing", "VENDOR_RETURN", vrId));
    }

    private static SyncAuditFactDto BuildAudit(
        Guid auditId,
        Guid userId,
        Guid employeeId,
        string action,
        string schema,
        string entityName,
        Guid entityId)
        => new(auditId, userId, employeeId, AuditActorType.USER, action, schema, entityName, entityId, null, "trace-s3", FixedNow, "{}", "{}");

    private sealed class PurchasingSyncRepoTestDbContext(
        DbContextOptions<PharmacyDbContext> options,
        TenantContext tenant) : PharmacyDbContext(options, tenant)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);
            modelBuilder.Entity<Organization>().Ignore(x => x.Address);
            modelBuilder.Entity<Branch>().Ignore(x => x.Address);
            modelBuilder.Entity<Employee>().Ignore(x => x.Address);
            modelBuilder.Entity<Supplier>().Ignore(x => x.Address);
        }
    }

    private sealed class PurchasingSyncApplierHarness
    {
        public Guid OrganizationId { get; } = Guid.NewGuid();
        public Guid BranchId { get; } = Guid.NewGuid();
        public Guid UserId { get; } = Guid.NewGuid();
        public Guid EmployeeId { get; } = Guid.NewGuid();

        public Mock<IInventoryBatchRepository> BatchRepo { get; } = new();
        public Mock<IInventoryTxnRepository> TxnRepo { get; } = new();
        public Mock<IStockBalanceRepository> StockBalanceRepo { get; } = new();
        public Mock<ISyncSalesFactRepository> SalesRepo { get; } = new();
        public Mock<ISyncPurchasingFactRepository> PurchasingRepo { get; } = new();
        public Mock<IAuditLogRepository> AuditRepo { get; } = new();
        public Mock<IOutboxService> OutboxService { get; } = new();
        public Mock<IUnitOfWork> UnitOfWork { get; } = new();
        public SyncOperationApplier Applier { get; }

        public InventoryTxn? AddedTxn { get; private set; }
        public VendorReturn? AddedVendorReturn { get; private set; }
        public List<InventoryTransactionStatus> StatusesAtSaveChanges { get; } = new();
        public List<VendorReturnStatus> VendorReturnStatusesAtSaveChanges { get; } = new();
        public List<AuditLog> AddedAudits { get; } = new();
        public int SaveChangesCalls { get; private set; }

        public PurchasingSyncApplierHarness()
        {
            TxnRepo.Setup(r => r.AddAsync(It.IsAny<InventoryTxn>(), It.IsAny<CancellationToken>()))
                .Callback<InventoryTxn, CancellationToken>((txn, _) => AddedTxn = txn)
                .Returns(Task.CompletedTask);

            PurchasingRepo.Setup(r => r.GetTupleReturnEligibilityForUpdateAsync(
                    It.IsAny<Guid>(),
                    It.IsAny<Guid>(),
                    It.IsAny<IReadOnlyCollection<(Guid PoLineId, Guid BatchId, Guid LocationId)>>(),
                    It.IsAny<CancellationToken>()))
                .ReturnsAsync((
                    Guid _,
                    Guid _,
                    IReadOnlyCollection<(Guid PoLineId, Guid BatchId, Guid LocationId)> keys,
                    CancellationToken _) =>
                    keys.Distinct().ToDictionary(
                        key => key,
                        _ => new TupleReturnEligibilityFact(1000m, 0m)));

            PurchasingRepo.Setup(r => r.AddVendorReturnAsync(It.IsAny<VendorReturn>(), It.IsAny<CancellationToken>()))
                .Callback<VendorReturn, CancellationToken>((vr, _) => AddedVendorReturn = vr)
                .Returns(Task.CompletedTask);

            AuditRepo.Setup(r => r.AddAsync(It.IsAny<AuditLog>(), It.IsAny<CancellationToken>()))
                .Callback<AuditLog, CancellationToken>((audit, _) => AddedAudits.Add(audit))
                .Returns(Task.CompletedTask);

            OutboxService.Setup(o => o.EnqueueAsync(
                    It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<object>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);

            UnitOfWork.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()))
                .Callback(() =>
                {
                    SaveChangesCalls++;
                    if (AddedTxn is not null)
                    {
                        StatusesAtSaveChanges.Add(AddedTxn.Status);
                    }

                    if (AddedVendorReturn is not null)
                    {
                        VendorReturnStatusesAtSaveChanges.Add(AddedVendorReturn.Status);
                    }
                })
                .ReturnsAsync(1);

            Applier = new SyncOperationApplier(
                BatchRepo.Object,
                TxnRepo.Object,
                StockBalanceRepo.Object,
                SalesRepo.Object,
                AuditRepo.Object,
                OutboxService.Object,
                UnitOfWork.Object,
                PurchasingRepo.Object);
        }
    }
}

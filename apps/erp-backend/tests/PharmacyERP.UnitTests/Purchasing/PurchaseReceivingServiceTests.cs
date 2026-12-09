using PharmacyERP.Application.Features.Purchasing.DTOs;
using PharmacyERP.Application.Features.Purchasing.Repositories.Interfaces;
using PharmacyERP.Application.Features.Purchasing.Services.Implementations;
using PharmacyERP.Application.Features.Purchasing.Services.Interfaces;

namespace PharmacyERP.UnitTests.Purchasing;

/// <summary>
/// High-signal anti-tautology unit tests for <see cref="PurchaseReceivingService"/> covering
/// pro-rata landed cost cent residual, 4-decimal AwayFromZero WAC, two-step partial-to-received transitions,
/// zero-cost bonus lines &amp; margin alerts, rejected-only lines, shelf-life RBAC &amp; non-overridable expiry,
/// multi-location deterministic <c>(LocationId ASC, BatchId ASC)</c> locking, <c>NON-LOT</c> sentinel,
/// <c>SYNC_OUTBOX</c> payload with <c>auditLogId</c>, idempotency replay/mismatch, guards, and concurrency retries.
/// </summary>
public sealed class PurchaseReceivingServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 9, 10, 30, 0, TimeSpan.Zero);
    private static readonly DateOnly BusinessDate = new(2026, 12, 9);
    private static readonly Address TestAddress = new("10 Nile St", null, "Cairo", "Cairo", "11511", "EG");

    // =========================================================================
    // 1. Pro-Rata Landed Cost Cent Residual, 4dp WAC & Two-Step Partial-to-Received
    // =========================================================================

    [Fact]
    public async Task ReceiveAsync_TwoStepPartialThenFinal_ReleasesExactProRataCentResidual_Computes4dpWac_AndEmitsSyncOutboxWithAuditId()
    {
        var harness = new ReceivingTestHarness();
        // Product: 1 BOX = 3 TAB (base). Selling price = 50.00 TAB.
        var (product, baseUom, boxUom) = harness.CreateProduct(
            lotTrackingRequired: true,
            baseSalePrice: 50.0000m,
            secondaryUomCode: "BOX",
            secondaryConversion: 3m,
            secondarySalePrice: 150.0000m);

        // PO line: 1 BOX (= 3 base TAB) @ 30.00/BOX => UnitCostBase = 10.0000/TAB; AdditionalCosts = 10.00
        // Pro-rata release across 1 TAB then 2 TAB:
        //   Step 1 (1/3): Round(10 * 1/3, 2) = 3.33 => incomingUnitCostBase = 10 + 3.33/1 = 13.3300
        //   Step 2 (2/3): 3/3 >= 3/3 => newReleased = 10.00; delta = 10.00 - 3.33 = 6.67 => incomingUnitCostBase = 10 + 6.67/2 = 13.3350
        var poId = Guid.NewGuid();
        var poLineId = Guid.NewGuid();
        var poLine = PurchaseOrderLine.Create(
            harness.OrganizationId,
            poId,
            product.ProductId,
            boxUom!.ProductUomId,
            enteredOrderedQty: 1m,
            conversionSnapshot: 3m,
            unitCostEntered: 30.00m,
            minRemainingShelfDays: 30,
            poLineId: poLineId);

        var purchaseOrder = harness.CreateOrderedPo(poId, additionalCosts: 10.00m, poLine);
        Assert.Equal(10.00m, poLine.AllocatedAdditionalCost);

        var expiry = BusinessDate.AddDays(90);
        var manufacturedOn = BusinessDate.AddDays(-10);
        var batchId = DeterministicBatchIdGenerator.Generate(harness.OrganizationId, product.ProductId, "LOT-100", expiry);

        // Pre-seed existing stock balance at (HeaderLocation, batchId): 2 TAB @ 11.1234 -> blends with Step 1 (1 TAB @ 13.33)
        // Step 1 WAC = (2 * 11.1234 + 1 * 13.33) / 3 = 35.5768 / 3 = 11.858933... => 11.8589
        var balance = StockBalance.CreateInitial(harness.OrganizationId, harness.HeaderLocation.LocationId, batchId, 2m, 11.1234m, Now.AddDays(-1));
        harness.RegisterExistingBatch(InventoryBatch.CreateDatedBatch(harness.OrganizationId, product.ProductId, "LOT-100", expiry, manufacturedOn, now: Now.AddDays(-1)));
        harness.RegisterBalance(balance);

        harness.PurchaseReceivingRepo
            .Setup(r => r.GetPurchaseOrderWithLinesForUpdateAsync(harness.OrganizationId, poId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(purchaseOrder);

        // Capture call sequence to prove DRAFT -> SaveChanges -> POSTED and audit -> syncOutbox ordering.
        var callSequence = new List<string>();
        InventoryTxn? persistedTxn = null;
        InventoryTransactionStatus? statusAtAdd = null;
        InventoryTransactionStatus? statusAtSaveChanges = null;
        var expectedAuditId1 = Guid.NewGuid();
        var expectedAuditId2 = Guid.NewGuid();
        int auditCallCount = 0;

        harness.InventoryTxnRepo
            .Setup(r => r.AddAsync(It.IsAny<InventoryTxn>(), It.IsAny<CancellationToken>()))
            .Callback<InventoryTxn, CancellationToken>((txn, _) =>
            {
                persistedTxn = txn;
                statusAtAdd = txn.Status;
                callSequence.Add($"TxnAdd:{txn.Status}");
            })
            .Returns(Task.CompletedTask);

        harness.UnitOfWork
            .Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Callback(() =>
            {
                if (persistedTxn is not null && statusAtSaveChanges is null)
                {
                    statusAtSaveChanges = persistedTxn.Status;
                    callSequence.Add($"SaveChanges:{persistedTxn.Status}");
                }
            })
            .ReturnsAsync(1);

        object? capturedBefore1 = null;
        object? capturedAfter1 = null;
        harness.AuditLogger
            .Setup(a => a.LogWithIdAsync(
                "PO_RECEIVED",
                "purchasing",
                "PURCHASE_ORDER",
                poId,
                It.IsAny<object?>(),
                It.IsAny<object?>(),
                harness.BranchId,
                null,
                null,
                It.IsAny<CancellationToken>()))
            .Callback<string, string, string, Guid, object?, object?, Guid?, AuditActorType?, string?, CancellationToken>(
                (_, _, _, _, beforeData, afterData, _, _, _, _) =>
                {
                    auditCallCount++;
                    if (auditCallCount == 1)
                    {
                        capturedBefore1 = beforeData;
                        capturedAfter1 = afterData;
                    }
                    callSequence.Add("AuditLog");
                })
            .ReturnsAsync(() => auditCallCount == 1 ? expectedAuditId1 : expectedAuditId2);

        ReceivePurchaseOrderSyncPayloadV1? capturedSync1 = null;
        ReceivePurchaseOrderSyncPayloadV1? capturedSync2 = null;
        harness.SyncOutboxWriter
            .Setup(s => s.EnqueueAsync(
                harness.BranchId,
                SyncOperationType.RECEIVE_PURCHASE_ORDER,
                poId,
                It.IsAny<ReceivePurchaseOrderSyncPayloadV1>(),
                1,
                It.IsAny<CancellationToken>()))
            .Callback<Guid, SyncOperationType, Guid, ReceivePurchaseOrderSyncPayloadV1, int, CancellationToken>(
                (_, _, _, payload, _, _) =>
                {
                    if (capturedSync1 is null)
                    {
                        capturedSync1 = payload;
                    }
                    else
                    {
                        capturedSync2 = payload;
                    }
                    callSequence.Add("SyncOutbox");
                })
            .ReturnsAsync(Guid.NewGuid());

        // --- Step 1: Partial Receipt (1 TAB out of 3 TAB) ---
        var request1 = new ReceivePurchaseOrderRequest(
            LocationId: harness.HeaderLocation.LocationId,
            ReceivedOn: BusinessDate,
            Lines:
            [
                new ReceiveLineRequest(
                    PoLineId: poLineId,
                    ProductId: product.ProductId,
                    ProductUomId: baseUom.ProductUomId,
                    EnteredQty: 1m,
                    BatchNumber: "  LOT-100  ",
                    ManufacturedOn: manufacturedOn,
                    ExpiresOn: expiry)
            ],
            SupplierInvoiceNo: "  INV-001  ",
            Note: "  First partial delivery  ",
            IdempotencyKey: "  idem-step-1  ");

        var result1 = await harness.Service.ReceiveAsync(poId, request1);

        Assert.True(result1.IsSuccess);
        var dto1 = result1.Value!;
        Assert.Equal(PurchaseOrderStatus.PARTIALLY_RECEIVED, dto1.PurchaseOrderStatus);
        Assert.Equal("INV-001", dto1.SupplierInvoiceNo);
        Assert.NotNull(dto1.InventoryTxnId);
        Assert.Equal(harness.TraceId, dto1.TraceId);

        var lineDto1 = Assert.Single(dto1.Lines);
        Assert.Equal(1m, lineDto1.AcceptedQtyBase);
        Assert.Equal(1m, lineDto1.CumulativeReceivedQtyBase);
        Assert.Equal(2m, lineDto1.RemainingQtyBase);
        Assert.Equal(3.33m, lineDto1.ReleasedAdditionalCost);
        Assert.Equal(13.3300m, lineDto1.IncomingUnitCostBase);
        Assert.Equal(11.8589m, lineDto1.NewLocationBatchAvgCost);
        Assert.Equal(50.0000m, lineDto1.CurrentSellingPriceBase);
        Assert.False(lineDto1.IsCostAboveSellingPrice);

        // Verify trigger-safe DRAFT -> SaveChanges -> POSTED sequence.
        Assert.Equal(InventoryTransactionStatus.DRAFT, statusAtAdd);
        Assert.Equal(InventoryTransactionStatus.DRAFT, statusAtSaveChanges);
        Assert.NotNull(persistedTxn);
        Assert.Equal(InventoryTransactionStatus.POSTED, persistedTxn!.Status);
        Assert.Equal(poId, persistedTxn.PurchaseOrderId);
        Assert.Equal("INV-001", persistedTxn.SupplierInvoiceNo);
        Assert.Equal("First partial delivery", persistedTxn.Note);
        Assert.Equal("idem-step-1", persistedTxn.IdempotencyKey);
        var txnLine1 = Assert.Single(persistedTxn.Lines);
        Assert.Equal(poLineId, txnLine1.PurchaseOrderLineId);
        Assert.Equal(baseUom.ProductUomId, txnLine1.ProductUomId);
        Assert.Equal(1m, txnLine1.ConversionSnapshot);
        Assert.Equal(1m, txnLine1.QuantityDeltaBase);
        Assert.Equal(13.3300m, txnLine1.UnitCostBase);

        // Verify beforeData captured ORDERED status BEFORE ApplyReceiptProgress mutated PO.
        var beforeJson = AuditLogger.SerializeAuditPayload(capturedBefore1);
        Assert.Contains("\"Status\":\"ORDERED\"", beforeJson, StringComparison.Ordinal);

        // Verify SYNC_OUTBOX payload matches exact auditLogId, line delta, and inventory txn fact.
        Assert.NotNull(capturedSync1);
        Assert.Equal(PurchaseOrderStatus.PARTIALLY_RECEIVED, capturedSync1!.ResultingStatus);
        Assert.Equal(expectedAuditId1, capturedSync1.Audit.AuditLogId);
        Assert.Equal(beforeJson, capturedSync1.Audit.BeforeData);
        Assert.Equal(AuditLogger.SerializeAuditPayload(capturedAfter1), capturedSync1.Audit.AfterData);
        Assert.NotNull(capturedSync1.PurchaseReceiptTxn);
        Assert.Equal(InventoryTransactionStatus.POSTED, capturedSync1.PurchaseReceiptTxn!.Status);
        Assert.Equal("INV-001", capturedSync1.PurchaseReceiptTxn.SupplierInvoiceNo);
        var syncLine1 = Assert.Single(capturedSync1.LineDeltas);
        Assert.Equal(3.33m, syncLine1.ReleasedAdditionalCost);
        Assert.Equal(13.3300m, syncLine1.IncomingUnitCostBase);
        Assert.Equal(harness.HeaderLocation.LocationId, syncLine1.LocationId);

        harness.OutboxService.Verify(
            o => o.EnqueueAsync("purchasing.po.received", harness.BranchId, dto1, "1.0", It.IsAny<CancellationToken>()),
            Times.Once);
        harness.IdempotencyService.Verify(
            i => i.PersistResponseAsync<object, PurchaseReceiptResultDto>(
                "purchasing.po.receive",
                "idem-step-1",
                harness.BranchId,
                It.IsAny<object>(),
                dto1,
                It.IsAny<CancellationToken>()),
            Times.Once);
        harness.UnitOfWork.Verify(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);

        // --- Step 2: Final Receipt (remaining 2 TAB -> residual cent 6.67, status RECEIVED) ---
        // Step 2 WAC = (3 * 11.8589 + 2 * 13.3350) / 5 = (35.5767 + 26.6700) / 5 = 62.2467 / 5 = 12.44934 => 12.4493
        persistedTxn = null;
        statusAtSaveChanges = null;
        var request2 = new ReceivePurchaseOrderRequest(
            LocationId: harness.HeaderLocation.LocationId,
            ReceivedOn: BusinessDate,
            Lines:
            [
                new ReceiveLineRequest(
                    PoLineId: poLineId,
                    ProductId: product.ProductId,
                    ProductUomId: baseUom.ProductUomId,
                    EnteredQty: 2m,
                    BatchNumber: "LOT-100",
                    ManufacturedOn: manufacturedOn,
                    ExpiresOn: expiry)
            ],
            IdempotencyKey: "idem-step-2");

        var result2 = await harness.Service.ReceiveAsync(poId, request2);

        Assert.True(result2.IsSuccess);
        var dto2 = result2.Value!;
        Assert.Equal(PurchaseOrderStatus.RECEIVED, dto2.PurchaseOrderStatus);
        var lineDto2 = Assert.Single(dto2.Lines);
        Assert.Equal(6.67m, lineDto2.ReleasedAdditionalCost);
        Assert.Equal(13.3350m, lineDto2.IncomingUnitCostBase);
        Assert.Equal(12.4493m, lineDto2.NewLocationBatchAvgCost);
        Assert.Equal(3m, lineDto2.CumulativeReceivedQtyBase);
        Assert.Equal(0m, lineDto2.RemainingQtyBase);
        Assert.Equal(5m, balance.OnHandQtyBase);
        Assert.Equal(12.4493m, balance.AverageUnitCost);

        // Total released across the two steps == exact allocated additional cost (3.33 + 6.67 = 10.00).
        Assert.Equal(poLine.AllocatedAdditionalCost, lineDto1.ReleasedAdditionalCost + lineDto2.ReleasedAdditionalCost);
        Assert.NotNull(capturedSync2);
        Assert.Equal(PurchaseOrderStatus.RECEIVED, capturedSync2!.ResultingStatus);
        Assert.Equal(expectedAuditId2, capturedSync2.Audit.AuditLogId);
    }

    // =========================================================================
    // 2. Zero-Cost Bonus Line & Margin Alert (Including Non-Base UOM Fallback)
    // =========================================================================

    [Fact]
    public async Task ReceiveAsync_ZeroCostBonusLine_AllowsZeroIncomingCostAndZeroWac()
    {
        var harness = new ReceivingTestHarness();
        var (product, baseUom, _) = harness.CreateProduct(
            lotTrackingRequired: true,
            baseSalePrice: 25.0000m);

        var poId = Guid.NewGuid();
        var poLineId = Guid.NewGuid();
        var poLine = PurchaseOrderLine.Create(
            harness.OrganizationId,
            poId,
            product.ProductId,
            baseUom.ProductUomId,
            enteredOrderedQty: 5m,
            conversionSnapshot: 1m,
            unitCostEntered: 0m,
            poLineId: poLineId);

        var purchaseOrder = harness.CreateOrderedPo(poId, additionalCosts: 0m, poLine);
        harness.PurchaseReceivingRepo
            .Setup(r => r.GetPurchaseOrderWithLinesForUpdateAsync(harness.OrganizationId, poId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(purchaseOrder);

        var expiry = BusinessDate.AddDays(180);
        var request = new ReceivePurchaseOrderRequest(
            LocationId: harness.HeaderLocation.LocationId,
            ReceivedOn: BusinessDate,
            Lines:
            [
                new ReceiveLineRequest(
                    PoLineId: poLineId,
                    ProductId: product.ProductId,
                    ProductUomId: baseUom.ProductUomId,
                    EnteredQty: 5m,
                    BatchNumber: "BONUS-01",
                    ExpiresOn: expiry)
            ],
            IdempotencyKey: "idem-bonus");

        var result = await harness.Service.ReceiveAsync(poId, request);

        Assert.True(result.IsSuccess);
        var line = Assert.Single(result.Value!.Lines);
        Assert.Equal(0m, line.ReleasedAdditionalCost);
        Assert.Equal(0m, line.IncomingUnitCostBase);
        Assert.Equal(0m, line.NewLocationBatchAvgCost);
        Assert.Equal(25.0000m, line.CurrentSellingPriceBase);
        Assert.False(line.IsCostAboveSellingPrice);
        Assert.Equal(PurchaseOrderStatus.RECEIVED, result.Value.PurchaseOrderStatus);
    }

    [Fact]
    public async Task ReceiveAsync_IncomingCostAboveSellingPrice_WithNonSellableBaseUom_FallsBackToSellableUomAndFlagsMarginAlert()
    {
        var harness = new ReceivingTestHarness();
        // Base UOM is NOT sellable; secondary PACK (1 PACK = 10 TAB) is sellable at 80.00 => 8.0000/base.
        var (product, baseUom, packUom) = harness.CreateProduct(
            lotTrackingRequired: true,
            baseSalePrice: null,
            baseIsSellable: false,
            secondaryUomCode: "PACK",
            secondaryConversion: 10m,
            secondarySalePrice: 80.00m,
            secondaryIsSellable: true);

        // Clear in-memory Product.Uoms to exercise fallback to IProductUomRepository.GetByProductIdAsync as well.
        var poId = Guid.NewGuid();
        var poLineId = Guid.NewGuid();
        // Incoming cost: 90.00 per PACK => 9.0000/base > 8.0000 selling price/base => IsCostAboveSellingPrice = true
        var poLine = PurchaseOrderLine.Create(
            harness.OrganizationId,
            poId,
            product.ProductId,
            packUom!.ProductUomId,
            enteredOrderedQty: 2m,
            conversionSnapshot: 10m,
            unitCostEntered: 90.00m,
            poLineId: poLineId);

        var purchaseOrder = harness.CreateOrderedPo(poId, additionalCosts: 0m, poLine);
        harness.PurchaseReceivingRepo
            .Setup(r => r.GetPurchaseOrderWithLinesForUpdateAsync(harness.OrganizationId, poId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(purchaseOrder);

        var request = new ReceivePurchaseOrderRequest(
            LocationId: harness.HeaderLocation.LocationId,
            ReceivedOn: BusinessDate,
            Lines:
            [
                new ReceiveLineRequest(
                    PoLineId: poLineId,
                    ProductId: product.ProductId,
                    ProductUomId: baseUom.ProductUomId,
                    EnteredQty: 20m,
                    BatchNumber: "MARGIN-01",
                    ExpiresOn: BusinessDate.AddDays(120))
            ],
            IdempotencyKey: "idem-margin");

        var result = await harness.Service.ReceiveAsync(poId, request);

        Assert.True(result.IsSuccess);
        var line = Assert.Single(result.Value!.Lines);
        Assert.Equal(9.0000m, line.IncomingUnitCostBase);
        Assert.Equal(8.0000m, line.CurrentSellingPriceBase);
        Assert.True(line.IsCostAboveSellingPrice);
    }

    // =========================================================================
    // 3. Rejected-Only Lines
    // =========================================================================

    [Fact]
    public async Task ReceiveAsync_AllRejectedOnlyLines_SkipsStockBatchAndLedger_UpdatesRejectedQty_AndKeepsPoPartiallyReceived()
    {
        var harness = new ReceivingTestHarness();
        var (product, baseUom, _) = harness.CreateProduct(lotTrackingRequired: true, baseSalePrice: 15m);

        var poId = Guid.NewGuid();
        var poLineId = Guid.NewGuid();
        var poLine = PurchaseOrderLine.Create(
            harness.OrganizationId,
            poId,
            product.ProductId,
            baseUom.ProductUomId,
            enteredOrderedQty: 10m,
            conversionSnapshot: 1m,
            unitCostEntered: 10m,
            poLineId: poLineId);

        var purchaseOrder = harness.CreateOrderedPo(poId, additionalCosts: 5.00m, poLine);
        harness.PurchaseReceivingRepo
            .Setup(r => r.GetPurchaseOrderWithLinesForUpdateAsync(harness.OrganizationId, poId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(purchaseOrder);

        ReceivePurchaseOrderSyncPayloadV1? capturedSync = null;
        harness.SyncOutboxWriter
            .Setup(s => s.EnqueueAsync(
                harness.BranchId,
                SyncOperationType.RECEIVE_PURCHASE_ORDER,
                poId,
                It.IsAny<ReceivePurchaseOrderSyncPayloadV1>(),
                1,
                It.IsAny<CancellationToken>()))
            .Callback<Guid, SyncOperationType, Guid, ReceivePurchaseOrderSyncPayloadV1, int, CancellationToken>(
                (_, _, _, payload, _, _) => capturedSync = payload)
            .ReturnsAsync(Guid.NewGuid());

        // Rejected-only line for a lot-tracked product omits batch_number and expires_on.
        var request = new ReceivePurchaseOrderRequest(
            LocationId: harness.HeaderLocation.LocationId,
            ReceivedOn: BusinessDate,
            Lines:
            [
                new ReceiveLineRequest(
                    PoLineId: poLineId,
                    ProductId: product.ProductId,
                    ProductUomId: baseUom.ProductUomId,
                    EnteredQty: 4m,
                    EnteredAcceptedQty: 0m,
                    EnteredRejectedQty: 4m)
            ],
            IdempotencyKey: "idem-rejected-only");

        var result = await harness.Service.ReceiveAsync(poId, request);

        Assert.True(result.IsSuccess);
        var dto = result.Value!;
        Assert.Equal(PurchaseOrderStatus.PARTIALLY_RECEIVED, dto.PurchaseOrderStatus);
        Assert.Null(dto.InventoryTxnId);
        Assert.Null(dto.TransactionNo);

        var line = Assert.Single(dto.Lines);
        Assert.Equal(0m, line.AcceptedQtyBase);
        Assert.Equal(4m, line.RejectedQtyBase);
        Assert.Equal(0m, line.CumulativeReceivedQtyBase);
        Assert.Equal(4m, line.CumulativeRejectedQtyBase);
        Assert.Equal(10m, line.RemainingQtyBase);
        Assert.Null(line.BatchId);
        Assert.Null(line.BatchNumber);
        Assert.Null(line.ExpiresOn);
        Assert.Equal(0m, line.ReleasedAdditionalCost);
        Assert.Equal(0m, line.IncomingUnitCostBase);
        Assert.Equal(0m, line.NewLocationBatchAvgCost);
        Assert.Null(line.CurrentSellingPriceBase);
        Assert.False(line.IsCostAboveSellingPrice);

        Assert.NotNull(capturedSync);
        Assert.Null(capturedSync!.PurchaseReceiptTxn);
        Assert.Equal(PurchaseOrderStatus.PARTIALLY_RECEIVED, capturedSync.ResultingStatus);
        var syncLine = Assert.Single(capturedSync.LineDeltas);
        Assert.Equal(0m, syncLine.AcceptedQtyBase);
        Assert.Equal(4m, syncLine.RejectedQtyBase);
        Assert.Equal(0m, syncLine.ReleasedAdditionalCost);
        Assert.Equal(0m, syncLine.IncomingUnitCostBase);

        harness.InventoryBatchRepo.Verify(
            r => r.GetOrCreateBatchesAsync(It.IsAny<Guid>(), It.IsAny<IReadOnlyCollection<(Guid, string, DateOnly?, DateOnly?)>>(), It.IsAny<CancellationToken>()),
            Times.Never);
        harness.StockBalanceRepo.Verify(
            r => r.GetOrCreateForUpdateBatchAsync(It.IsAny<Guid>(), It.IsAny<IReadOnlyCollection<(Guid, Guid)>>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()),
            Times.Never);
        harness.InventoryTxnRepo.Verify(
            r => r.AddAsync(It.IsAny<InventoryTxn>(), It.IsAny<CancellationToken>()),
            Times.Never);
        harness.UnitOfWork.Verify(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    // =========================================================================
    // 4. Shelf-Life Policy & RBAC Matrix
    // =========================================================================

    [Theory]
    [InlineData("Admin", true)]
    [InlineData("Pharmacist", true)]
    [InlineData("Admin", false)]
    public async Task ReceiveAsync_ExpiredLot_AlwaysFailsWithExpiryPolicyViolation_EvenForAdminWithOverride(
        string role,
        bool supplyOverrideReason)
    {
        var harness = new ReceivingTestHarness { CurrentRole = role };
        var (product, baseUom, _) = harness.CreateProduct(lotTrackingRequired: true);
        var poId = Guid.NewGuid();
        var poLineId = Guid.NewGuid();
        var poLine = PurchaseOrderLine.Create(
            harness.OrganizationId, poId, product.ProductId, baseUom.ProductUomId,
            10m, 1m, 5m, minRemainingShelfDays: 30, poLineId: poLineId);
        var po = harness.CreateOrderedPo(poId, 0m, poLine);

        harness.PurchaseReceivingRepo
            .Setup(r => r.GetPurchaseOrderWithLinesForUpdateAsync(harness.OrganizationId, poId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(po);

        var request = new ReceivePurchaseOrderRequest(
            LocationId: harness.HeaderLocation.LocationId,
            ReceivedOn: BusinessDate,
            Lines:
            [
                new ReceiveLineRequest(
                    PoLineId: poLineId,
                    ProductId: product.ProductId,
                    ProductUomId: baseUom.ProductUomId,
                    EnteredQty: 2m,
                    BatchNumber: "EXP-01",
                    ExpiresOn: BusinessDate, // expires_on <= received_on is expired
                    OverrideReason: supplyOverrideReason ? "Emergency override attempt" : null)
            ],
            IdempotencyKey: "idem-expired");

        var result = await harness.Service.ReceiveAsync(poId, request);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.EXPIRY_POLICY_VIOLATION, result.ErrorCode);
        var detail = Assert.Single(result.ErrorDetails!);
        Assert.Equal("lines[0].expires_on", detail.Field);
        harness.UnitOfWork.Verify(u => u.RollbackTransactionAsync(CancellationToken.None), Times.Once);
        harness.UnitOfWork.Verify(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ReceiveAsync_ShortShelfLifeWithoutOverride_ReturnsExpiryPolicyViolation()
    {
        var harness = new ReceivingTestHarness { CurrentRole = nameof(UserRole.Admin) };
        var (product, baseUom, _) = harness.CreateProduct(lotTrackingRequired: true);
        var poId = Guid.NewGuid();
        var poLineId = Guid.NewGuid();
        var poLine = PurchaseOrderLine.Create(
            harness.OrganizationId, poId, product.ProductId, baseUom.ProductUomId,
            10m, 1m, 5m, minRemainingShelfDays: 60, poLineId: poLineId);
        var po = harness.CreateOrderedPo(poId, 0m, poLine);

        harness.PurchaseReceivingRepo
            .Setup(r => r.GetPurchaseOrderWithLinesForUpdateAsync(harness.OrganizationId, poId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(po);

        var request = new ReceivePurchaseOrderRequest(
            LocationId: harness.HeaderLocation.LocationId,
            ReceivedOn: BusinessDate,
            Lines:
            [
                new ReceiveLineRequest(
                    PoLineId: poLineId,
                    ProductId: product.ProductId,
                    ProductUomId: baseUom.ProductUomId,
                    EnteredQty: 2m,
                    BatchNumber: "SHORT-01",
                    ExpiresOn: BusinessDate.AddDays(30))
            ],
            IdempotencyKey: "idem-short-no-reason");

        var result = await harness.Service.ReceiveAsync(poId, request);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.EXPIRY_POLICY_VIOLATION, result.ErrorCode);
        var detail = Assert.Single(result.ErrorDetails!);
        Assert.Equal("lines[0].expires_on", detail.Field);
        harness.UnitOfWork.Verify(u => u.RollbackTransactionAsync(CancellationToken.None), Times.Once);
    }

    [Fact]
    public async Task ReceiveAsync_ShortShelfLifeWithOverrideAsPharmacist_ReturnsForbiddenWithOverrideReasonField()
    {
        var harness = new ReceivingTestHarness { CurrentRole = nameof(UserRole.Pharmacist) };
        var (product, baseUom, _) = harness.CreateProduct(lotTrackingRequired: true);
        var poId = Guid.NewGuid();
        var poLineId = Guid.NewGuid();
        var poLine = PurchaseOrderLine.Create(
            harness.OrganizationId, poId, product.ProductId, baseUom.ProductUomId,
            10m, 1m, 5m, minRemainingShelfDays: 60, poLineId: poLineId);
        var po = harness.CreateOrderedPo(poId, 0m, poLine);

        harness.PurchaseReceivingRepo
            .Setup(r => r.GetPurchaseOrderWithLinesForUpdateAsync(harness.OrganizationId, poId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(po);

        var request = new ReceivePurchaseOrderRequest(
            LocationId: harness.HeaderLocation.LocationId,
            ReceivedOn: BusinessDate,
            Lines:
            [
                new ReceiveLineRequest(
                    PoLineId: poLineId,
                    ProductId: product.ProductId,
                    ProductUomId: baseUom.ProductUomId,
                    EnteredQty: 2m,
                    BatchNumber: "SHORT-02",
                    ExpiresOn: BusinessDate.AddDays(30),
                    OverrideReason: "Pharmacist cannot override")
            ],
            IdempotencyKey: "idem-short-pharmacist");

        var result = await harness.Service.ReceiveAsync(poId, request);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.FORBIDDEN, result.ErrorCode);
        var detail = Assert.Single(result.ErrorDetails!);
        Assert.Equal("lines[0].override_reason", detail.Field);
        harness.UnitOfWork.Verify(u => u.RollbackTransactionAsync(CancellationToken.None), Times.Once);
    }

    [Fact]
    public async Task ReceiveAsync_ShortShelfLifeWithOverrideAsAdmin_SucceedsAndRecordsOverrideInAuditAfterData()
    {
        var harness = new ReceivingTestHarness { CurrentRole = nameof(UserRole.Admin) };
        var (product, baseUom, _) = harness.CreateProduct(lotTrackingRequired: true);
        var poId = Guid.NewGuid();
        var poLineId = Guid.NewGuid();
        var poLine = PurchaseOrderLine.Create(
            harness.OrganizationId, poId, product.ProductId, baseUom.ProductUomId,
            10m, 1m, 5m, minRemainingShelfDays: 60, poLineId: poLineId);
        var po = harness.CreateOrderedPo(poId, 0m, poLine);

        harness.PurchaseReceivingRepo
            .Setup(r => r.GetPurchaseOrderWithLinesForUpdateAsync(harness.OrganizationId, poId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(po);

        object? capturedAfterData = null;
        var expectedAuditId = Guid.NewGuid();
        harness.AuditLogger
            .Setup(a => a.LogWithIdAsync(
                "PO_RECEIVED", "purchasing", "PURCHASE_ORDER", poId,
                It.IsAny<object?>(), It.IsAny<object?>(), harness.BranchId, null, null, It.IsAny<CancellationToken>()))
            .Callback<string, string, string, Guid, object?, object?, Guid?, AuditActorType?, string?, CancellationToken>(
                (_, _, _, _, _, afterData, _, _, _, _) => capturedAfterData = afterData)
            .ReturnsAsync(expectedAuditId);

        ReceivePurchaseOrderSyncPayloadV1? capturedSync = null;
        harness.SyncOutboxWriter
            .Setup(s => s.EnqueueAsync(
                harness.BranchId, SyncOperationType.RECEIVE_PURCHASE_ORDER, poId,
                It.IsAny<ReceivePurchaseOrderSyncPayloadV1>(), 1, It.IsAny<CancellationToken>()))
            .Callback<Guid, SyncOperationType, Guid, ReceivePurchaseOrderSyncPayloadV1, int, CancellationToken>(
                (_, _, _, payload, _, _) => capturedSync = payload)
            .ReturnsAsync(Guid.NewGuid());

        var shortExpiry = BusinessDate.AddDays(30);
        var request = new ReceivePurchaseOrderRequest(
            LocationId: harness.HeaderLocation.LocationId,
            ReceivedOn: BusinessDate,
            Lines:
            [
                new ReceiveLineRequest(
                    PoLineId: poLineId,
                    ProductId: product.ProductId,
                    ProductUomId: baseUom.ProductUomId,
                    EnteredQty: 2m,
                    BatchNumber: "SHORT-ADMIN",
                    ExpiresOn: shortExpiry,
                    OverrideReason: "  Approved fast-moving batch  ")
            ],
            IdempotencyKey: "idem-short-admin");

        var result = await harness.Service.ReceiveAsync(poId, request);

        Assert.True(result.IsSuccess);
        var serializedAfter = AuditLogger.SerializeAuditPayload(capturedAfterData);
        Assert.NotNull(serializedAfter);
        Assert.Contains("shelf_life_overrides", serializedAfter, StringComparison.Ordinal);
        Assert.Contains("Approved fast-moving batch", serializedAfter, StringComparison.Ordinal);
        Assert.Contains(poLineId.ToString(), serializedAfter, StringComparison.Ordinal);
        Assert.Equal(serializedAfter, capturedSync!.Audit.AfterData);
    }

    [Theory]
    [InlineData(nameof(UserRole.Cashier))]
    [InlineData("admin")]
    [InlineData("UnknownRole")]
    public async Task ReceiveAsync_DisallowedRole_ReturnsForbiddenWithoutOpeningTransaction(string role)
    {
        var harness = new ReceivingTestHarness { CurrentRole = role };
        var request = harness.CreateMinimalValidRequest(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());

        var result = await harness.Service.ReceiveAsync(Guid.NewGuid(), request);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.FORBIDDEN, result.ErrorCode);
        harness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ReceiveAsync_PharmacistWithCompliantShelfLife_Succeeds()
    {
        var harness = new ReceivingTestHarness { CurrentRole = nameof(UserRole.Pharmacist) };
        var (product, baseUom, _) = harness.CreateProduct(lotTrackingRequired: true);
        var poId = Guid.NewGuid();
        var poLineId = Guid.NewGuid();
        var poLine = PurchaseOrderLine.Create(
            harness.OrganizationId, poId, product.ProductId, baseUom.ProductUomId,
            4m, 1m, 10m, minRemainingShelfDays: 30, poLineId: poLineId);
        var po = harness.CreateOrderedPo(poId, 0m, poLine);

        harness.PurchaseReceivingRepo
            .Setup(r => r.GetPurchaseOrderWithLinesForUpdateAsync(harness.OrganizationId, poId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(po);

        var request = new ReceivePurchaseOrderRequest(
            LocationId: harness.HeaderLocation.LocationId,
            ReceivedOn: BusinessDate,
            Lines:
            [
                new ReceiveLineRequest(
                    PoLineId: poLineId,
                    ProductId: product.ProductId,
                    ProductUomId: baseUom.ProductUomId,
                    EnteredQty: 4m,
                    BatchNumber: "PHARM-OK",
                    ExpiresOn: BusinessDate.AddDays(30))
            ],
            IdempotencyKey: "idem-pharmacist-ok");

        var result = await harness.Service.ReceiveAsync(poId, request);

        Assert.True(result.IsSuccess);
        Assert.Equal(PurchaseOrderStatus.RECEIVED, result.Value!.PurchaseOrderStatus);
    }

    // =========================================================================
    // 5. Multi-Location Single Receipt & Deterministic Lock Order
    // =========================================================================

    [Fact]
    public async Task ReceiveAsync_MultiLocationSplitInSingleReceipt_LocksStockBalancesOrderedByLocationIdAscBatchIdAsc()
    {
        var harness = new ReceivingTestHarness();
        var (product, baseUom, _) = harness.CreateProduct(lotTrackingRequired: true, baseSalePrice: 20m);
        var secondaryLocation = harness.AddLocation("LOC-SEC", "Quarantine Backroom", LocationType.QUARANTINE, isSellable: false);

        var poId = Guid.NewGuid();
        var poLineId = Guid.NewGuid();
        var poLine = PurchaseOrderLine.Create(
            harness.OrganizationId, poId, product.ProductId, baseUom.ProductUomId,
            10m, 1m, 10m, poLineId: poLineId);
        var po = harness.CreateOrderedPo(poId, 10.00m, poLine);

        harness.PurchaseReceivingRepo
            .Setup(r => r.GetPurchaseOrderWithLinesForUpdateAsync(harness.OrganizationId, poId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(po);

        var expiry1 = BusinessDate.AddDays(100);
        var expiry2 = BusinessDate.AddDays(200);
        var batchId1 = DeterministicBatchIdGenerator.Generate(harness.OrganizationId, product.ProductId, "LOT-A", expiry1);
        var batchId2 = DeterministicBatchIdGenerator.Generate(harness.OrganizationId, product.ProductId, "LOT-B", expiry2);

        IReadOnlyCollection<(Guid LocationId, Guid BatchId)>? capturedLockKeys = null;
        harness.StockBalanceRepo
            .Setup(r => r.GetOrCreateForUpdateBatchAsync(
                harness.OrganizationId,
                It.IsAny<IReadOnlyCollection<(Guid LocationId, Guid BatchId)>>(),
                It.IsAny<DateTimeOffset>(),
                It.IsAny<CancellationToken>()))
            .Callback<Guid, IReadOnlyCollection<(Guid LocationId, Guid BatchId)>, DateTimeOffset, CancellationToken>(
                (orgId, keys, now, _) =>
                {
                    capturedLockKeys = keys;
                    foreach (var key in keys)
                    {
                        if (!harness.Balances.ContainsKey(key))
                        {
                            harness.Balances[key] = StockBalance.Create(orgId, key.LocationId, key.BatchId, now);
                        }
                    }
                })
            .ReturnsAsync(() => harness.Balances);

        ReceivePurchaseOrderSyncPayloadV1? capturedSync = null;
        harness.SyncOutboxWriter
            .Setup(s => s.EnqueueAsync(
                harness.BranchId, SyncOperationType.RECEIVE_PURCHASE_ORDER, poId,
                It.IsAny<ReceivePurchaseOrderSyncPayloadV1>(), 1, It.IsAny<CancellationToken>()))
            .Callback<Guid, SyncOperationType, Guid, ReceivePurchaseOrderSyncPayloadV1, int, CancellationToken>(
                (_, _, _, payload, _, _) => capturedSync = payload)
            .ReturnsAsync(Guid.NewGuid());

        // Intentionally submit lines in reverse order relative to (LocationId, BatchId) to prove deterministic sorting.
        var pairA = (harness.HeaderLocation.LocationId, batchId1);
        var pairB = (secondaryLocation.LocationId, batchId2);
        var pairC = (harness.HeaderLocation.LocationId, batchId2);
        var expectedOrderedKeys = new[] { pairA, pairB, pairC }
            .OrderBy(k => k.Item1)
            .ThenBy(k => k.Item2)
            .ToArray();

        var request = new ReceivePurchaseOrderRequest(
            LocationId: harness.HeaderLocation.LocationId,
            ReceivedOn: BusinessDate,
            Lines:
            [
                new ReceiveLineRequest(poLineId, product.ProductId, baseUom.ProductUomId, 2m, BatchNumber: "LOT-B", ExpiresOn: expiry2, LocationId: secondaryLocation.LocationId),
                new ReceiveLineRequest(poLineId, product.ProductId, baseUom.ProductUomId, 3m, BatchNumber: "LOT-B", ExpiresOn: expiry2, LocationId: null),
                new ReceiveLineRequest(poLineId, product.ProductId, baseUom.ProductUomId, 5m, BatchNumber: "LOT-A", ExpiresOn: expiry1, LocationId: harness.HeaderLocation.LocationId)
            ],
            IdempotencyKey: "idem-multi-loc");

        var result = await harness.Service.ReceiveAsync(poId, request);

        Assert.True(result.IsSuccess);
        Assert.NotNull(capturedLockKeys);
        Assert.Equal(expectedOrderedKeys, capturedLockKeys!.ToArray());
        Assert.Equal(PurchaseOrderStatus.RECEIVED, result.Value!.PurchaseOrderStatus);

        // Verify per-line LocationId resolved properly on both ReceiveLineDto and SyncPurchaseReceiptLineDeltaFactV1.
        Assert.Equal(secondaryLocation.LocationId, result.Value.Lines[0].LocationId);
        Assert.Equal(harness.HeaderLocation.LocationId, result.Value.Lines[1].LocationId);
        Assert.Equal(harness.HeaderLocation.LocationId, result.Value.Lines[2].LocationId);

        Assert.Equal(secondaryLocation.LocationId, capturedSync!.LineDeltas[0].LocationId);
        Assert.Equal(harness.HeaderLocation.LocationId, capturedSync.LineDeltas[1].LocationId);
        Assert.Equal(harness.HeaderLocation.LocationId, capturedSync.LineDeltas[2].LocationId);

        // Pro-rata release sum across the 3 splits on the same PO line must equal exact 10.00.
        Assert.Equal(10.00m, result.Value.Lines.Sum(l => l.ReleasedAdditionalCost));
    }

    [Fact]
    public async Task ReceiveAsync_MissingOrInactiveLocations_ReturnExpectedErrorsAndFields()
    {
        var harness = new ReceivingTestHarness();
        var (product, baseUom, _) = harness.CreateProduct(lotTrackingRequired: false);
        var inactiveLocation = harness.AddLocation("LOC-OFF", "Inactive Shelf", LocationType.SELLABLE, isSellable: true, isActive: false);
        var missingLocationId = Guid.NewGuid();

        var poId = Guid.NewGuid();
        var poLineId = Guid.NewGuid();
        var poLine = PurchaseOrderLine.Create(
            harness.OrganizationId, poId, product.ProductId, baseUom.ProductUomId,
            5m, 1m, 10m, poLineId: poLineId);
        var po = harness.CreateOrderedPo(poId, 0m, poLine);

        harness.PurchaseReceivingRepo
            .Setup(r => r.GetPurchaseOrderWithLinesForUpdateAsync(harness.OrganizationId, poId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(po);

        // 1. Missing header location -> 404 NOT_FOUND ("location_id")
        var missingHeaderReq = new ReceivePurchaseOrderRequest(
            LocationId: missingLocationId,
            ReceivedOn: BusinessDate,
            Lines: [new ReceiveLineRequest(poLineId, product.ProductId, baseUom.ProductUomId, 1m)],
            IdempotencyKey: "idem-loc-1");
        var resMissingHeader = await harness.Service.ReceiveAsync(poId, missingHeaderReq);
        Assert.Equal(ErrorCode.NOT_FOUND, resMissingHeader.ErrorCode);
        Assert.Equal("location_id", Assert.Single(resMissingHeader.ErrorDetails!).Field);

        // 2. Inactive header location -> 422 VALIDATION_ERROR ("location_id")
        var inactiveHeaderReq = missingHeaderReq with { LocationId = inactiveLocation.LocationId, IdempotencyKey = "idem-loc-2" };
        var resInactiveHeader = await harness.Service.ReceiveAsync(poId, inactiveHeaderReq);
        Assert.Equal(ErrorCode.VALIDATION_ERROR, resInactiveHeader.ErrorCode);
        Assert.Equal("location_id", Assert.Single(resInactiveHeader.ErrorDetails!).Field);

        // 3. Missing line override location -> 404 NOT_FOUND ("lines[0].location_id")
        var missingLineLocReq = new ReceivePurchaseOrderRequest(
            LocationId: harness.HeaderLocation.LocationId,
            ReceivedOn: BusinessDate,
            Lines: [new ReceiveLineRequest(poLineId, product.ProductId, baseUom.ProductUomId, 1m, LocationId: missingLocationId)],
            IdempotencyKey: "idem-loc-3");
        var resMissingLine = await harness.Service.ReceiveAsync(poId, missingLineLocReq);
        Assert.Equal(ErrorCode.NOT_FOUND, resMissingLine.ErrorCode);
        Assert.Equal("lines[0].location_id", Assert.Single(resMissingLine.ErrorDetails!).Field);

        // 4. Inactive line override location -> 422 VALIDATION_ERROR ("lines[0].location_id")
        var inactiveLineLocReq = new ReceivePurchaseOrderRequest(
            LocationId: harness.HeaderLocation.LocationId,
            ReceivedOn: BusinessDate,
            Lines: [new ReceiveLineRequest(poLineId, product.ProductId, baseUom.ProductUomId, 1m, LocationId: inactiveLocation.LocationId)],
            IdempotencyKey: "idem-loc-4");
        var resInactiveLine = await harness.Service.ReceiveAsync(poId, inactiveLineLocReq);
        Assert.Equal(ErrorCode.VALIDATION_ERROR, resInactiveLine.ErrorCode);
        Assert.Equal("lines[0].location_id", Assert.Single(resInactiveLine.ErrorDetails!).Field);
    }

    // =========================================================================
    // 6. Non-Lot "NON-LOT" Sentinel & Lot Policy Validation
    // =========================================================================

    [Fact]
    public async Task ReceiveAsync_NonLotTrackedProduct_UsesDeterministicNonLotSentinelAndFlushesBatchBeforeLockingStock()
    {
        var harness = new ReceivingTestHarness();
        var (product, baseUom, _) = harness.CreateProduct(lotTrackingRequired: false, baseSalePrice: 30m);

        var poId = Guid.NewGuid();
        var poLineId = Guid.NewGuid();
        var poLine = PurchaseOrderLine.Create(
            harness.OrganizationId, poId, product.ProductId, baseUom.ProductUomId,
            5m, 1m, 10m, poLineId: poLineId);
        var po = harness.CreateOrderedPo(poId, 0m, poLine);

        harness.PurchaseReceivingRepo
            .Setup(r => r.GetPurchaseOrderWithLinesForUpdateAsync(harness.OrganizationId, poId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(po);

        var expectedBatchId = DeterministicBatchIdGenerator.GenerateNonLotBatchId(harness.OrganizationId, product.ProductId);
        var sequence = new List<string>();

        harness.InventoryBatchRepo
            .Setup(r => r.GetOrCreateBatchesAsync(
                harness.OrganizationId,
                It.IsAny<IReadOnlyCollection<(Guid ProductId, string BatchNumber, DateOnly? ExpiresOn, DateOnly? ManufacturedOn)>>(),
                It.IsAny<CancellationToken>()))
            .Callback<Guid, IReadOnlyCollection<(Guid ProductId, string BatchNumber, DateOnly? ExpiresOn, DateOnly? ManufacturedOn)>, CancellationToken>(
                (orgId, reqs, _) =>
                {
                    sequence.Add("GetOrCreateBatches");
                    foreach (var req in reqs)
                    {
                        var batch = InventoryBatch.CreateNonLotSystemBatch(orgId, req.ProductId, Now);
                        harness.ExistingBatches[batch.BatchId] = batch;
                    }
                })
            .ReturnsAsync(() => harness.ExistingBatches);

        harness.UnitOfWork
            .Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Callback(() => sequence.Add("SaveChanges"))
            .ReturnsAsync(1);

        harness.StockBalanceRepo
            .Setup(r => r.GetOrCreateForUpdateBatchAsync(
                harness.OrganizationId,
                It.IsAny<IReadOnlyCollection<(Guid LocationId, Guid BatchId)>>(),
                It.IsAny<DateTimeOffset>(),
                It.IsAny<CancellationToken>()))
            .Callback<Guid, IReadOnlyCollection<(Guid LocationId, Guid BatchId)>, DateTimeOffset, CancellationToken>(
                (orgId, keys, now, _) =>
                {
                    sequence.Add("LockStockBalances");
                    foreach (var key in keys)
                    {
                        harness.Balances[key] = StockBalance.Create(orgId, key.LocationId, key.BatchId, now);
                    }
                })
            .ReturnsAsync(() => harness.Balances);

        var request = new ReceivePurchaseOrderRequest(
            LocationId: harness.HeaderLocation.LocationId,
            ReceivedOn: BusinessDate,
            Lines:
            [
                new ReceiveLineRequest(
                    PoLineId: poLineId,
                    ProductId: product.ProductId,
                    ProductUomId: baseUom.ProductUomId,
                    EnteredQty: 5m,
                    BatchNumber: "  non-lot ",
                    ManufacturedOn: null,
                    ExpiresOn: null)
            ],
            IdempotencyKey: "idem-non-lot");

        var result = await harness.Service.ReceiveAsync(poId, request);

        Assert.True(result.IsSuccess);
        var line = Assert.Single(result.Value!.Lines);
        Assert.Equal(expectedBatchId, line.BatchId);
        Assert.Equal("NON-LOT", line.BatchNumber);
        Assert.Null(line.ExpiresOn);

        // Must flush new batch via SaveChanges BEFORE acquiring STOCK_BALANCE FOR UPDATE locks.
        Assert.Equal(["GetOrCreateBatches", "SaveChanges", "LockStockBalances", "SaveChanges"], sequence);
    }

    [Fact]
    public async Task ReceiveAsync_NonLotTrackedProductWithCustomBatchOrDates_RejectsWithExactSnakeCaseFields()
    {
        var harness = new ReceivingTestHarness();
        var (product, baseUom, _) = harness.CreateProduct(lotTrackingRequired: false);
        var poId = Guid.NewGuid();
        var poLineId = Guid.NewGuid();
        var poLine = PurchaseOrderLine.Create(harness.OrganizationId, poId, product.ProductId, baseUom.ProductUomId, 5m, 1m, 10m, poLineId: poLineId);
        var po = harness.CreateOrderedPo(poId, 0m, poLine);

        harness.PurchaseReceivingRepo
            .Setup(r => r.GetPurchaseOrderWithLinesForUpdateAsync(harness.OrganizationId, poId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(po);

        // 1. Custom batch number
        var resBatch = await harness.Service.ReceiveAsync(poId, new ReceivePurchaseOrderRequest(
            harness.HeaderLocation.LocationId, BusinessDate,
            [new ReceiveLineRequest(poLineId, product.ProductId, baseUom.ProductUomId, 1m, BatchNumber: "CUSTOM-01")],
            IdempotencyKey: "idem-nl-1"));
        Assert.Equal(ErrorCode.VALIDATION_ERROR, resBatch.ErrorCode);
        Assert.Equal("lines[0].batch_number", Assert.Single(resBatch.ErrorDetails!).Field);

        // 2. Non-null expires_on
        var resExpiry = await harness.Service.ReceiveAsync(poId, new ReceivePurchaseOrderRequest(
            harness.HeaderLocation.LocationId, BusinessDate,
            [new ReceiveLineRequest(poLineId, product.ProductId, baseUom.ProductUomId, 1m, ExpiresOn: BusinessDate.AddDays(30))],
            IdempotencyKey: "idem-nl-2"));
        Assert.Equal(ErrorCode.VALIDATION_ERROR, resExpiry.ErrorCode);
        Assert.Equal("lines[0].expires_on", Assert.Single(resExpiry.ErrorDetails!).Field);

        // 3. Non-null manufactured_on
        var resMfg = await harness.Service.ReceiveAsync(poId, new ReceivePurchaseOrderRequest(
            harness.HeaderLocation.LocationId, BusinessDate,
            [new ReceiveLineRequest(poLineId, product.ProductId, baseUom.ProductUomId, 1m, ManufacturedOn: BusinessDate.AddDays(-5))],
            IdempotencyKey: "idem-nl-3"));
        Assert.Equal(ErrorCode.VALIDATION_ERROR, resMfg.ErrorCode);
        Assert.Equal("lines[0].manufactured_on", Assert.Single(resMfg.ErrorDetails!).Field);
    }

    [Fact]
    public async Task ReceiveAsync_LotTrackedProductMissingOrMisusingBatchOrExpiry_RejectsWithExactSnakeCaseFields()
    {
        var harness = new ReceivingTestHarness();
        var (product, baseUom, _) = harness.CreateProduct(lotTrackingRequired: true);
        var poId = Guid.NewGuid();
        var poLineId = Guid.NewGuid();
        var poLine = PurchaseOrderLine.Create(harness.OrganizationId, poId, product.ProductId, baseUom.ProductUomId, 5m, 1m, 10m, poLineId: poLineId);
        var po = harness.CreateOrderedPo(poId, 0m, poLine);

        harness.PurchaseReceivingRepo
            .Setup(r => r.GetPurchaseOrderWithLinesForUpdateAsync(harness.OrganizationId, poId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(po);

        // 1. Missing batch number
        var resMissingBatch = await harness.Service.ReceiveAsync(poId, new ReceivePurchaseOrderRequest(
            harness.HeaderLocation.LocationId, BusinessDate,
            [new ReceiveLineRequest(poLineId, product.ProductId, baseUom.ProductUomId, 1m, BatchNumber: "   ", ExpiresOn: BusinessDate.AddDays(30))],
            IdempotencyKey: "idem-lt-1"));
        Assert.Equal(ErrorCode.VALIDATION_ERROR, resMissingBatch.ErrorCode);
        Assert.Equal("lines[0].batch_number", Assert.Single(resMissingBatch.ErrorDetails!).Field);

        // 2. NON-LOT sentinel on lot-tracked product
        var resNonLotMisuse = await harness.Service.ReceiveAsync(poId, new ReceivePurchaseOrderRequest(
            harness.HeaderLocation.LocationId, BusinessDate,
            [new ReceiveLineRequest(poLineId, product.ProductId, baseUom.ProductUomId, 1m, BatchNumber: "NON-LOT", ExpiresOn: BusinessDate.AddDays(30))],
            IdempotencyKey: "idem-lt-2"));
        Assert.Equal(ErrorCode.VALIDATION_ERROR, resNonLotMisuse.ErrorCode);
        Assert.Equal("lines[0].batch_number", Assert.Single(resNonLotMisuse.ErrorDetails!).Field);

        // 3. Missing expires_on
        var resMissingExpiry = await harness.Service.ReceiveAsync(poId, new ReceivePurchaseOrderRequest(
            harness.HeaderLocation.LocationId, BusinessDate,
            [new ReceiveLineRequest(poLineId, product.ProductId, baseUom.ProductUomId, 1m, BatchNumber: "LOT-01", ExpiresOn: null)],
            IdempotencyKey: "idem-lt-3"));
        Assert.Equal(ErrorCode.VALIDATION_ERROR, resMissingExpiry.ErrorCode);
        Assert.Equal("lines[0].expires_on", Assert.Single(resMissingExpiry.ErrorDetails!).Field);
    }

    // =========================================================================
    // 7. Guards, Line Validation Failures, Idempotency & Concurrency Retry
    // =========================================================================

    [Fact]
    public void Constructor_NullDependencies_ThrowArgumentNullException()
    {
        var harness = new ReceivingTestHarness();

        for (int index = 0; index < 17; index++)
        {
            Assert.Throws<ArgumentNullException>(() => harness.BuildServiceWithNullDependency(index));
        }
    }

    [Fact]
    public async Task ReceiveAsync_PreTransactionGuards_ReturnExpectedErrors()
    {
        // 1. Cloud runtime mode -> 404 NOT_FOUND
        var cloudHarness = new ReceivingTestHarness { RuntimeMode = ErpRuntimeMode.Cloud };
        var resCloud = await cloudHarness.Service.ReceiveAsync(
            Guid.NewGuid(),
            cloudHarness.CreateMinimalValidRequest(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()));
        Assert.Equal(ErrorCode.NOT_FOUND, resCloud.ErrorCode);

        // 2. Validator failure -> 422 VALIDATION_ERROR
        var invalidHarness = new ReceivingTestHarness();
        var resInvalid = await invalidHarness.Service.ReceiveAsync(Guid.NewGuid(), null!);
        Assert.Equal(ErrorCode.VALIDATION_ERROR, resInvalid.ErrorCode);

        // 3. Unbound tenant -> 401 UNAUTHORIZED
        var unboundHarness = new ReceivingTestHarness { TenantBound = false };
        var resUnbound = await unboundHarness.Service.ReceiveAsync(
            Guid.NewGuid(),
            unboundHarness.CreateMinimalValidRequest(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()));
        Assert.Equal(ErrorCode.UNAUTHORIZED, resUnbound.ErrorCode);

        // 4. Missing EmployeeId -> 403 FORBIDDEN
        var noEmployeeHarness = new ReceivingTestHarness { EmployeeId = null };
        var resNoEmployee = await noEmployeeHarness.Service.ReceiveAsync(
            Guid.NewGuid(),
            noEmployeeHarness.CreateMinimalValidRequest(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()));
        Assert.Equal(ErrorCode.FORBIDDEN, resNoEmployee.ErrorCode);

        // 5. Guid.Empty purchaseOrderId -> 404 NOT_FOUND
        var emptyPoHarness = new ReceivingTestHarness();
        var resEmptyPo = await emptyPoHarness.Service.ReceiveAsync(
            Guid.Empty,
            emptyPoHarness.CreateMinimalValidRequest(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()));
        Assert.Equal(ErrorCode.NOT_FOUND, resEmptyPo.ErrorCode);
    }

    [Fact]
    public async Task ReceiveAsync_PoLookupBranchAndStateGuards_RollbackAndReturnExpectedErrors()
    {
        var harness = new ReceivingTestHarness();
        var (product, baseUom, _) = harness.CreateProduct(lotTrackingRequired: false);
        var poId = Guid.NewGuid();
        var poLineId = Guid.NewGuid();
        var request = harness.CreateMinimalValidRequest(poLineId, product.ProductId, baseUom.ProductUomId);

        // 1. PO not found -> 404
        harness.PurchaseReceivingRepo
            .Setup(r => r.GetPurchaseOrderWithLinesForUpdateAsync(harness.OrganizationId, poId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((PurchaseOrder?)null);
        var resNotFound = await harness.Service.ReceiveAsync(poId, request);
        Assert.Equal(ErrorCode.NOT_FOUND, resNotFound.ErrorCode);

        // 2. Branch access denied -> 403 FORBIDDEN_BRANCH
        var po = harness.CreateOrderedPo(
            poId, 0m,
            PurchaseOrderLine.Create(harness.OrganizationId, poId, product.ProductId, baseUom.ProductUomId, 5m, 1m, 10m, poLineId: poLineId));
        harness.PurchaseReceivingRepo
            .Setup(r => r.GetPurchaseOrderWithLinesForUpdateAsync(harness.OrganizationId, poId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(po);
        harness.CanAccessBranchResult = false;
        var resForbiddenBranch = await harness.Service.ReceiveAsync(poId, request);
        Assert.Equal(ErrorCode.FORBIDDEN_BRANCH, resForbiddenBranch.ErrorCode);

        // 3. EnrolledBranchId mismatch -> 403 FORBIDDEN_BRANCH
        harness.CanAccessBranchResult = true;
        harness.EnrolledBranchId = Guid.NewGuid();
        var resEnrolledMismatch = await harness.Service.ReceiveAsync(poId, request);
        Assert.Equal(ErrorCode.FORBIDDEN_BRANCH, resEnrolledMismatch.ErrorCode);
        harness.EnrolledBranchId = harness.BranchId;

        // 4. Invalid PO state (DRAFT / APPROVED / RECEIVED / CLOSED / CANCELLED) -> 409 INVALID_STATE_TRANSITION
        var draftPo = PurchaseOrder.CreateDraft(
            harness.OrganizationId,
            Guid.NewGuid(),
            harness.BranchId,
            harness.EmployeeId!.Value,
            "PO-DRAFT",
            "EGP",
            0m,
            "po-draft",
            [PurchaseOrderLine.Create(harness.OrganizationId, poId, product.ProductId, baseUom.ProductUomId, 5m, 1m, 10m, poLineId: poLineId)],
            purchaseOrderId: poId);
        harness.PurchaseReceivingRepo
            .Setup(r => r.GetPurchaseOrderWithLinesForUpdateAsync(harness.OrganizationId, poId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(draftPo);
        var resInvalidState = await harness.Service.ReceiveAsync(poId, request);
        Assert.Equal(ErrorCode.INVALID_STATE_TRANSITION, resInvalidState.ErrorCode);

        // 5. Future received_on relative to org business date -> 422 VALIDATION_ERROR ("received_on")
        harness.PurchaseReceivingRepo
            .Setup(r => r.GetPurchaseOrderWithLinesForUpdateAsync(harness.OrganizationId, poId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(po);
        var futureRequest = request with { ReceivedOn = BusinessDate.AddDays(1) };
        var resFutureDate = await harness.Service.ReceiveAsync(poId, futureRequest);
        Assert.Equal(ErrorCode.VALIDATION_ERROR, resFutureDate.ErrorCode);
        Assert.Equal("received_on", Assert.Single(resFutureDate.ErrorDetails!).Field);

        harness.UnitOfWork.Verify(u => u.RollbackTransactionAsync(CancellationToken.None), Times.Exactly(5));
        harness.UnitOfWork.Verify(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ReceiveAsync_IdempotencyReplayAndMismatch_RollbackAndReturnExpectedResults()
    {
        var harness = new ReceivingTestHarness();
        var (product, baseUom, _) = harness.CreateProduct(lotTrackingRequired: false);
        var poId = Guid.NewGuid();
        var poLineId = Guid.NewGuid();
        var poLine = PurchaseOrderLine.Create(harness.OrganizationId, poId, product.ProductId, baseUom.ProductUomId, 5m, 1m, 10m, poLineId: poLineId);
        var po = harness.CreateOrderedPo(poId, 0m, poLine);

        harness.PurchaseReceivingRepo
            .Setup(r => r.GetPurchaseOrderWithLinesForUpdateAsync(harness.OrganizationId, poId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(po);

        var cachedResult = new PurchaseReceiptResultDto(
            poId, po.PoNo, PurchaseOrderStatus.RECEIVED, Guid.NewGuid(), "RCP-20261209-ABCDEF01",
            harness.HeaderLocation.LocationId, BusinessDate, null, Now, harness.TraceId, []);

        harness.IdempotencyService
            .Setup(i => i.CheckAsync<object, PurchaseReceiptResultDto>(
                "purchasing.po.receive", "idem-replay", harness.BranchId, It.IsAny<object>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new IdempotencyCheckResult<PurchaseReceiptResultDto>
            {
                IsReplay = true,
                ReplayedResponse = cachedResult
            });

        var replayRequest = harness.CreateMinimalValidRequest(poLineId, product.ProductId, baseUom.ProductUomId) with
        {
            IdempotencyKey = "idem-replay"
        };

        var replayRes = await harness.Service.ReceiveAsync(poId, replayRequest);
        Assert.True(replayRes.IsSuccess);
        Assert.Same(cachedResult, replayRes.Value);
        harness.InventoryTxnRepo.Verify(r => r.AddAsync(It.IsAny<InventoryTxn>(), It.IsAny<CancellationToken>()), Times.Never);

        harness.IdempotencyService
            .Setup(i => i.CheckAsync<object, PurchaseReceiptResultDto>(
                "purchasing.po.receive", "idem-mismatch", harness.BranchId, It.IsAny<object>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new IntegrationDomainException("IDEMPOTENCY_MISMATCH"));

        var mismatchRequest = replayRequest with { IdempotencyKey = "idem-mismatch" };
        var mismatchRes = await harness.Service.ReceiveAsync(poId, mismatchRequest);
        Assert.False(mismatchRes.IsSuccess);
        Assert.Equal(ErrorCode.IDEMPOTENCY_MISMATCH, mismatchRes.ErrorCode);

        harness.UnitOfWork.Verify(u => u.RollbackTransactionAsync(CancellationToken.None), Times.Exactly(2));
        harness.UnitOfWork.Verify(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ReceiveAsync_LineValidationAndBatchConflictBranches_ReturnExactCodesAndFields()
    {
        var harness = new ReceivingTestHarness();
        var (product, baseUom, boxUom) = harness.CreateProduct(
            lotTrackingRequired: true,
            secondaryUomCode: "BOX",
            secondaryConversion: 10m,
            secondarySalePrice: 120m);
        var (otherProduct, otherBaseUom, _) = harness.CreateProduct(lotTrackingRequired: true, sku: "SKU-OTHER");
        var inactiveUom = product.AddUom("OLD", "Old Pack", 5m, null, isBase: false, isSellable: false, isPurchasable: true);
        inactiveUom.Deactivate();
        harness.RegisterUom(inactiveUom);

        var poId = Guid.NewGuid();
        var poLineId = Guid.NewGuid();
        var poLine = PurchaseOrderLine.Create(
            harness.OrganizationId, poId, product.ProductId, boxUom!.ProductUomId,
            enteredOrderedQty: 1m, conversionSnapshot: 10m, unitCostEntered: 50m, poLineId: poLineId);
        var po = harness.CreateOrderedPo(poId, 0m, poLine);

        harness.PurchaseReceivingRepo
            .Setup(r => r.GetPurchaseOrderWithLinesForUpdateAsync(harness.OrganizationId, poId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(po);

        var validExpiry = BusinessDate.AddDays(90);

        // 1. Unknown po_line_id
        var resBadPoLine = await harness.Service.ReceiveAsync(poId, new ReceivePurchaseOrderRequest(
            harness.HeaderLocation.LocationId, BusinessDate,
            [new ReceiveLineRequest(Guid.NewGuid(), product.ProductId, baseUom.ProductUomId, 1m, BatchNumber: "B1", ExpiresOn: validExpiry)],
            IdempotencyKey: "k1"));
        Assert.Equal(ErrorCode.VALIDATION_ERROR, resBadPoLine.ErrorCode);
        Assert.Equal("lines[0].po_line_id", Assert.Single(resBadPoLine.ErrorDetails!).Field);

        // 2. Mismatched product_id
        var resBadProduct = await harness.Service.ReceiveAsync(poId, new ReceivePurchaseOrderRequest(
            harness.HeaderLocation.LocationId, BusinessDate,
            [new ReceiveLineRequest(poLineId, otherProduct.ProductId, baseUom.ProductUomId, 1m, BatchNumber: "B1", ExpiresOn: validExpiry)],
            IdempotencyKey: "k2"));
        Assert.Equal(ErrorCode.VALIDATION_ERROR, resBadProduct.ErrorCode);
        Assert.Equal("lines[0].product_id", Assert.Single(resBadProduct.ErrorDetails!).Field);

        // 3. Inactive or wrong-product UOM
        var resInactiveUom = await harness.Service.ReceiveAsync(poId, new ReceivePurchaseOrderRequest(
            harness.HeaderLocation.LocationId, BusinessDate,
            [new ReceiveLineRequest(poLineId, product.ProductId, inactiveUom.ProductUomId, 1m, BatchNumber: "B1", ExpiresOn: validExpiry)],
            IdempotencyKey: "k3"));
        Assert.Equal(ErrorCode.VALIDATION_ERROR, resInactiveUom.ErrorCode);
        Assert.Equal("lines[0].product_uom_id", Assert.Single(resInactiveUom.ErrorDetails!).Field);

        var resForeignUom = await harness.Service.ReceiveAsync(poId, new ReceivePurchaseOrderRequest(
            harness.HeaderLocation.LocationId, BusinessDate,
            [new ReceiveLineRequest(poLineId, product.ProductId, otherBaseUom.ProductUomId, 1m, BatchNumber: "B1", ExpiresOn: validExpiry)],
            IdempotencyKey: "k3b"));
        Assert.Equal(ErrorCode.VALIDATION_ERROR, resForeignUom.ErrorCode);
        Assert.Equal("lines[0].product_uom_id", Assert.Single(resForeignUom.ErrorDetails!).Field);

        // 4. Base echo mismatches (accepted_qty_base, rejected_qty_base, received_qty_base)
        var resEchoAccepted = await harness.Service.ReceiveAsync(poId, new ReceivePurchaseOrderRequest(
            harness.HeaderLocation.LocationId, BusinessDate,
            [new ReceiveLineRequest(poLineId, product.ProductId, boxUom.ProductUomId, 1m, AcceptedQtyBase: 9m, BatchNumber: "B1", ExpiresOn: validExpiry)],
            IdempotencyKey: "k4"));
        Assert.Equal("lines[0].accepted_qty_base", Assert.Single(resEchoAccepted.ErrorDetails!).Field);

        var resEchoRejected = await harness.Service.ReceiveAsync(poId, new ReceivePurchaseOrderRequest(
            harness.HeaderLocation.LocationId, BusinessDate,
            [new ReceiveLineRequest(poLineId, product.ProductId, boxUom.ProductUomId, 1m, EnteredAcceptedQty: 0.5m, EnteredRejectedQty: 0.5m, RejectedQtyBase: 4m, BatchNumber: "B1", ExpiresOn: validExpiry)],
            IdempotencyKey: "k5"));
        Assert.Equal("lines[0].rejected_qty_base", Assert.Single(resEchoRejected.ErrorDetails!).Field);

        var resEchoReceived = await harness.Service.ReceiveAsync(poId, new ReceivePurchaseOrderRequest(
            harness.HeaderLocation.LocationId, BusinessDate,
            [new ReceiveLineRequest(poLineId, product.ProductId, boxUom.ProductUomId, 1m, ReceivedQtyBase: 9m, BatchNumber: "B1", ExpiresOn: validExpiry)],
            IdempotencyKey: "k6"));
        Assert.Equal("lines[0].received_qty_base", Assert.Single(resEchoReceived.ErrorDetails!).Field);

        // 5. Over-receipt across split lines
        var resOverReceipt = await harness.Service.ReceiveAsync(poId, new ReceivePurchaseOrderRequest(
            harness.HeaderLocation.LocationId, BusinessDate,
            [
                new ReceiveLineRequest(poLineId, product.ProductId, baseUom.ProductUomId, 6m, BatchNumber: "B1", ExpiresOn: validExpiry),
                new ReceiveLineRequest(poLineId, product.ProductId, baseUom.ProductUomId, 5m, BatchNumber: "B2", ExpiresOn: validExpiry)
            ],
            IdempotencyKey: "k7"));
        Assert.Equal(ErrorCode.VALIDATION_ERROR, resOverReceipt.ErrorCode);
        Assert.Equal("lines[1].entered_accepted_qty", Assert.Single(resOverReceipt.ErrorDetails!).Field);

        // 6. Within-request ManufacturedOn conflict for same batch
        var resIntraConflict = await harness.Service.ReceiveAsync(poId, new ReceivePurchaseOrderRequest(
            harness.HeaderLocation.LocationId, BusinessDate,
            [
                new ReceiveLineRequest(poLineId, product.ProductId, baseUom.ProductUomId, 2m, BatchNumber: "SAME", ManufacturedOn: BusinessDate.AddDays(-10), ExpiresOn: validExpiry),
                new ReceiveLineRequest(poLineId, product.ProductId, baseUom.ProductUomId, 2m, BatchNumber: "SAME", ManufacturedOn: BusinessDate.AddDays(-5), ExpiresOn: validExpiry)
            ],
            IdempotencyKey: "k8"));
        Assert.Equal(ErrorCode.VALIDATION_ERROR, resIntraConflict.ErrorCode);
        Assert.Equal("lines[1].manufactured_on", Assert.Single(resIntraConflict.ErrorDetails!).Field);

        // 7. Existing batch ManufacturedOn conflict -> 409 CONFLICT ("lines[0].manufactured_on")
        var existingBatch = InventoryBatch.CreateDatedBatch(
            harness.OrganizationId, product.ProductId, "EXIST-01", validExpiry, BusinessDate.AddDays(-20), now: Now.AddDays(-1));
        harness.RegisterExistingBatch(existingBatch);

        var resDbBatchConflict = await harness.Service.ReceiveAsync(poId, new ReceivePurchaseOrderRequest(
            harness.HeaderLocation.LocationId, BusinessDate,
            [new ReceiveLineRequest(poLineId, product.ProductId, baseUom.ProductUomId, 2m, BatchNumber: "EXIST-01", ManufacturedOn: BusinessDate.AddDays(-15), ExpiresOn: validExpiry)],
            IdempotencyKey: "k9"));
        Assert.Equal(ErrorCode.CONFLICT, resDbBatchConflict.ErrorCode);
        Assert.Equal("lines[0].manufactured_on", Assert.Single(resDbBatchConflict.ErrorDetails!).Field);

        // 8. Missing active base UOM invariant -> 409 CONFLICT
        harness.ProductUomRepo
            .Setup(r => r.GetActiveBaseUomsByProductIdsAsync(harness.OrganizationId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<ProductUom>());

        var resMissingBaseUom = await harness.Service.ReceiveAsync(poId, new ReceivePurchaseOrderRequest(
            harness.HeaderLocation.LocationId, BusinessDate,
            [new ReceiveLineRequest(poLineId, product.ProductId, baseUom.ProductUomId, 2m, BatchNumber: "NOBASE", ExpiresOn: validExpiry)],
            IdempotencyKey: "k10"));
        Assert.Equal(ErrorCode.CONFLICT, resMissingBaseUom.ErrorCode);
        Assert.Equal(ErrorMessages.InvalidBaseUomInvariant, resMissingBaseUom.ErrorMessage);
    }

    [Fact]
    public async Task ReceiveAsync_TransientConcurrencyConflicts_RetriesTwiceAndSucceedsOnThirdAttempt()
    {
        var harness = new ReceivingTestHarness();
        var (product, baseUom, _) = harness.CreateProduct(lotTrackingRequired: false, baseSalePrice: 20m);
        var poId = Guid.NewGuid();
        var poLineId = Guid.NewGuid();
        var poLine = PurchaseOrderLine.Create(harness.OrganizationId, poId, product.ProductId, baseUom.ProductUomId, 3m, 1m, 10m, poLineId: poLineId);
        var po = harness.CreateOrderedPo(poId, 0m, poLine);

        harness.PurchaseReceivingRepo
            .Setup(r => r.GetPurchaseOrderWithLinesForUpdateAsync(harness.OrganizationId, poId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(po);

        int commitCalls = 0;
        harness.UnitOfWork
            .Setup(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()))
            .Callback(() =>
            {
                commitCalls++;
                if (commitCalls == 1)
                {
                    throw new DbUpdateConcurrencyException("Optimistic row_version conflict");
                }
                if (commitCalls == 2)
                {
                    throw new FakePostgresException("40P01");
                }
            })
            .Returns(Task.CompletedTask);

        var request = harness.CreateMinimalValidRequest(poLineId, product.ProductId, baseUom.ProductUomId);
        var result = await harness.Service.ReceiveAsync(poId, request);

        Assert.True(result.IsSuccess);
        Assert.Equal(3, commitCalls);
        harness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Exactly(3));
        harness.UnitOfWork.Verify(u => u.RollbackTransactionAsync(CancellationToken.None), Times.Exactly(2));
        harness.UnitOfWork.Verify(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Exactly(3));
    }

    [Fact]
    public async Task ReceiveAsync_TransientSerialization40001ExceedingThreeAttempts_RollsBackAndRethrows()
    {
        var harness = new ReceivingTestHarness();
        var (product, baseUom, _) = harness.CreateProduct(lotTrackingRequired: false);
        var poId = Guid.NewGuid();
        var poLineId = Guid.NewGuid();
        var poLine = PurchaseOrderLine.Create(harness.OrganizationId, poId, product.ProductId, baseUom.ProductUomId, 3m, 1m, 10m, poLineId: poLineId);
        var po = harness.CreateOrderedPo(poId, 0m, poLine);

        harness.PurchaseReceivingRepo
            .Setup(r => r.GetPurchaseOrderWithLinesForUpdateAsync(harness.OrganizationId, poId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(po);

        harness.UnitOfWork
            .Setup(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new FakePostgresException("40001"));

        var request = harness.CreateMinimalValidRequest(poLineId, product.ProductId, baseUom.ProductUomId);

        var thrown = await Assert.ThrowsAsync<FakePostgresException>(() => harness.Service.ReceiveAsync(poId, request));
        Assert.Equal("40001", thrown.SqlState);
        harness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Exactly(3));
        harness.UnitOfWork.Verify(u => u.RollbackTransactionAsync(CancellationToken.None), Times.Exactly(3));
    }

    // =========================================================================
    // 8. CancelRemainingAsync (BranchLocal -> CLOSED + SYNC_OUTBOX)
    // =========================================================================

    [Fact]
    public async Task CancelRemainingAsync_OrderedMultiLinePoWithFractional4dpAndAdditionalCost_ClosesPoWithoutTouchingStockOrAllocatedCost_AndEmitsAuditOutboxSyncAndIdempotency()
    {
        var harness = new ReceivingTestHarness();
        var (product1, baseUom1, _) = harness.CreateProduct(lotTrackingRequired: true, sku: "SKU-CAN-1");
        var (product2, baseUom2, _) = harness.CreateProduct(lotTrackingRequired: false, sku: "SKU-CAN-2");

        var poId = Guid.NewGuid();
        var lineIdLow = Guid.Parse("00000000-0000-0000-0000-000000000001");
        var lineIdHigh = Guid.Parse("00000000-0000-0000-0000-000000000002");

        // Supply lines in reverse PoLineId order to verify deterministic PoLineId ASC ordering in LineDeltas.
        var lineHigh = PurchaseOrderLine.Create(
            harness.OrganizationId, poId, product2.ProductId, baseUom2.ProductUomId,
            enteredOrderedQty: 2.3456m, conversionSnapshot: 1m, unitCostEntered: 10.00m, poLineId: lineIdHigh);
        var lineLow = PurchaseOrderLine.Create(
            harness.OrganizationId, poId, product1.ProductId, baseUom1.ProductUomId,
            enteredOrderedQty: 1.2345m, conversionSnapshot: 1m, unitCostEntered: 20.00m, poLineId: lineIdLow);

        var po = harness.CreateOrderedPo(poId, additionalCosts: 15.00m, lineHigh, lineLow);
        decimal originalAllocatedLow = lineLow.AllocatedAdditionalCost;
        decimal originalAllocatedHigh = lineHigh.AllocatedAdditionalCost;
        Assert.Equal(15.00m, originalAllocatedLow + originalAllocatedHigh);

        harness.PurchaseReceivingRepo
            .Setup(r => r.GetPurchaseOrderWithLinesForUpdateAsync(harness.OrganizationId, poId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(po);

        var expectedAuditId = Guid.NewGuid();
        object? capturedBefore = null;
        object? capturedAfter = null;
        harness.AuditLogger
            .Setup(a => a.LogWithIdAsync(
                "PO_REMAINING_CANCELLED", "purchasing", "PURCHASE_ORDER", poId,
                It.IsAny<object?>(), It.IsAny<object?>(), harness.BranchId, null, null, It.IsAny<CancellationToken>()))
            .Callback<string, string, string, Guid, object?, object?, Guid?, AuditActorType?, string?, CancellationToken>(
                (_, _, _, _, beforeData, afterData, _, _, _, _) =>
                {
                    capturedBefore = beforeData;
                    capturedAfter = afterData;
                })
            .ReturnsAsync(expectedAuditId);

        CancelRemainingPurchaseOrderSyncPayloadV1? capturedSync = null;
        harness.SyncOutboxWriter
            .Setup(s => s.EnqueueAsync(
                harness.BranchId,
                SyncOperationType.CANCEL_REMAINING_PURCHASE_ORDER,
                poId,
                It.IsAny<CancelRemainingPurchaseOrderSyncPayloadV1>(),
                1,
                It.IsAny<CancellationToken>()))
            .Callback<Guid, SyncOperationType, Guid, CancelRemainingPurchaseOrderSyncPayloadV1, int, CancellationToken>(
                (_, _, _, payload, _, _) => capturedSync = payload)
            .ReturnsAsync(Guid.NewGuid());

        var request = new CancelPurchaseOrderRemainingRequest(
            ReasonCode: "  SUPPLIER_SHORT_SHIP  ",
            Note: "  Vendor discontinued remaining stock  ",
            IdempotencyKey: "  idem-cancel-1  ");

        var result = await harness.Service.CancelRemainingAsync(poId, request);

        Assert.True(result.IsSuccess);
        var dto = result.Value!;
        Assert.Equal(poId, dto.PurchaseOrderId);
        Assert.Equal(po.PoNo, dto.PoNo);
        Assert.Equal(PurchaseOrderStatus.CLOSED, dto.Status);
        Assert.Equal(3.5801m, dto.TotalCancelledQtyBase);
        Assert.Equal("SUPPLIER_SHORT_SHIP", dto.ReasonCode);
        Assert.Equal("Vendor discontinued remaining stock", dto.Note);
        Assert.Equal(Now, dto.ClosedAt);
        Assert.Equal(harness.TraceId, dto.TraceId);

        Assert.Equal(PurchaseOrderStatus.CLOSED, po.Status);
        Assert.Equal(1.2345m, lineLow.CancelledQtyBase);
        Assert.Equal(2.3456m, lineHigh.CancelledQtyBase);
        Assert.Equal(0m, lineLow.GetRemainingQtyBase());
        Assert.Equal(0m, lineHigh.GetRemainingQtyBase());
        // Unreleased landed cost stays on the PO as non-inventory cost.
        Assert.Equal(originalAllocatedLow, lineLow.AllocatedAdditionalCost);
        Assert.Equal(originalAllocatedHigh, lineHigh.AllocatedAdditionalCost);

        // Zero inventory ledger, batch, or stock balance writes.
        harness.InventoryBatchRepo.Verify(
            r => r.GetOrCreateBatchesAsync(It.IsAny<Guid>(), It.IsAny<IReadOnlyCollection<(Guid, string, DateOnly?, DateOnly?)>>(), It.IsAny<CancellationToken>()),
            Times.Never);
        harness.StockBalanceRepo.Verify(
            r => r.GetOrCreateForUpdateBatchAsync(It.IsAny<Guid>(), It.IsAny<IReadOnlyCollection<(Guid, Guid)>>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()),
            Times.Never);
        harness.InventoryTxnRepo.Verify(
            r => r.AddAsync(It.IsAny<InventoryTxn>(), It.IsAny<CancellationToken>()),
            Times.Never);

        var beforeJson = AuditLogger.SerializeAuditPayload(capturedBefore);
        var afterJson = AuditLogger.SerializeAuditPayload(capturedAfter);
        Assert.Contains("\"Status\":\"ORDERED\"", beforeJson, StringComparison.Ordinal);
        Assert.Contains("\"Status\":\"CLOSED\"", afterJson, StringComparison.Ordinal);
        Assert.Contains("\"line_deltas\"", afterJson, StringComparison.Ordinal);

        Assert.NotNull(capturedSync);
        Assert.Equal(poId, capturedSync!.PurchaseOrderId);
        Assert.Equal(harness.OrganizationId, capturedSync.OrganizationId);
        Assert.Equal(harness.BranchId, capturedSync.BranchId);
        Assert.Equal(po.PoNo, capturedSync.PoNo);
        Assert.Equal("SUPPLIER_SHORT_SHIP", capturedSync.ReasonCode);
        Assert.Equal("Vendor discontinued remaining stock", capturedSync.Note);
        Assert.Equal(Now, capturedSync.ClosedAt);
        Assert.Equal(
            [
                new SyncCancelRemainingLineDeltaFactV1(lineIdLow, 1.2345m),
                new SyncCancelRemainingLineDeltaFactV1(lineIdHigh, 2.3456m)
            ],
            capturedSync.LineDeltas);
        Assert.Equal(expectedAuditId, capturedSync.Audit.AuditLogId);
        Assert.Equal("PO_REMAINING_CANCELLED", capturedSync.Audit.Action);
        Assert.Equal(beforeJson, capturedSync.Audit.BeforeData);
        Assert.Equal(afterJson, capturedSync.Audit.AfterData);

        harness.OutboxService.Verify(
            o => o.EnqueueAsync("purchasing.po.remaining_cancelled", harness.BranchId, dto, "1.0", It.IsAny<CancellationToken>()),
            Times.Once);
        harness.IdempotencyService.Verify(
            i => i.PersistResponseAsync<object, CancelRemainingPurchaseOrderResultDto>(
                "purchasing.po.cancel-remaining",
                "idem-cancel-1",
                harness.BranchId,
                It.IsAny<object>(),
                dto,
                It.IsAny<CancellationToken>()),
            Times.Once);
        harness.UnitOfWork.Verify(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task CancelRemainingAsync_PartiallyReceivedPoWithOneFullLineAndOnePartialLine_CancelsOnlyOpenDeltaAndPreservesAllocatedCost()
    {
        var harness = new ReceivingTestHarness { CurrentRole = nameof(UserRole.Pharmacist) };
        var (product1, baseUom1, _) = harness.CreateProduct(lotTrackingRequired: true, sku: "SKU-PART-1");
        var (product2, baseUom2, _) = harness.CreateProduct(lotTrackingRequired: false, sku: "SKU-PART-2");

        var poId = Guid.NewGuid();
        var fullLineId = Guid.NewGuid();
        var partialLineId = Guid.NewGuid();

        var fullLine = PurchaseOrderLine.Create(
            harness.OrganizationId, poId, product1.ProductId, baseUom1.ProductUomId,
            enteredOrderedQty: 5m, conversionSnapshot: 1m, unitCostEntered: 10m, poLineId: fullLineId);
        var partialLine = PurchaseOrderLine.Create(
            harness.OrganizationId, poId, product2.ProductId, baseUom2.ProductUomId,
            enteredOrderedQty: 10m, conversionSnapshot: 1m, unitCostEntered: 10m, poLineId: partialLineId);

        var po = harness.CreateOrderedPo(poId, additionalCosts: 15.00m, fullLine, partialLine);
        decimal fullLineAllocated = fullLine.AllocatedAdditionalCost;
        decimal partialLineAllocated = partialLine.AllocatedAdditionalCost;

        // Receive fullLine completely (5/5) and partialLine partially (4/10) -> PARTIALLY_RECEIVED.
        po.ApplyReceiptProgress(
            new Dictionary<Guid, (decimal AcceptedQtyBase, decimal RejectedQtyBase)>
            {
                [fullLineId] = (5m, 0m),
                [partialLineId] = (4m, 0m)
            },
            Now.AddMinutes(-10));
        Assert.Equal(PurchaseOrderStatus.PARTIALLY_RECEIVED, po.Status);

        harness.PurchaseReceivingRepo
            .Setup(r => r.GetPurchaseOrderWithLinesForUpdateAsync(harness.OrganizationId, poId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(po);

        CancelRemainingPurchaseOrderSyncPayloadV1? capturedSync = null;
        harness.SyncOutboxWriter
            .Setup(s => s.EnqueueAsync(
                harness.BranchId,
                SyncOperationType.CANCEL_REMAINING_PURCHASE_ORDER,
                poId,
                It.IsAny<CancelRemainingPurchaseOrderSyncPayloadV1>(),
                1,
                It.IsAny<CancellationToken>()))
            .Callback<Guid, SyncOperationType, Guid, CancelRemainingPurchaseOrderSyncPayloadV1, int, CancellationToken>(
                (_, _, _, payload, _, _) => capturedSync = payload)
            .ReturnsAsync(Guid.NewGuid());

        var result = await harness.Service.CancelRemainingAsync(
            poId,
            new CancelPurchaseOrderRemainingRequest("BACKORDER_CANCELLED", Note: "   ", IdempotencyKey: "idem-partial-cancel"));

        Assert.True(result.IsSuccess);
        var dto = result.Value!;
        Assert.Equal(PurchaseOrderStatus.CLOSED, dto.Status);
        Assert.Equal(6m, dto.TotalCancelledQtyBase);
        Assert.Null(dto.Note);

        Assert.Equal(0m, fullLine.CancelledQtyBase);
        Assert.Equal(6m, partialLine.CancelledQtyBase);
        Assert.Equal(fullLineAllocated, fullLine.AllocatedAdditionalCost);
        Assert.Equal(partialLineAllocated, partialLine.AllocatedAdditionalCost);

        Assert.NotNull(capturedSync);
        var delta = Assert.Single(capturedSync!.LineDeltas);
        Assert.Equal(partialLineId, delta.PoLineId);
        Assert.Equal(6m, delta.CancelledQtyDeltaBase);
        harness.InventoryTxnRepo.Verify(r => r.AddAsync(It.IsAny<InventoryTxn>(), It.IsAny<CancellationToken>()), Times.Never);
        harness.UnitOfWork.Verify(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData(PurchaseOrderStatus.DRAFT)]
    [InlineData(PurchaseOrderStatus.APPROVED)]
    [InlineData(PurchaseOrderStatus.RECEIVED)]
    [InlineData(PurchaseOrderStatus.CLOSED)]
    [InlineData(PurchaseOrderStatus.CANCELLED)]
    public async Task CancelRemainingAsync_DisallowedPoStatus_ReturnsInvalidStateTransitionAndRollsBack(PurchaseOrderStatus status)
    {
        var harness = new ReceivingTestHarness();
        var (product, baseUom, _) = harness.CreateProduct(lotTrackingRequired: false);
        var poId = Guid.NewGuid();
        var poLineId = Guid.NewGuid();
        var poLine = PurchaseOrderLine.Create(harness.OrganizationId, poId, product.ProductId, baseUom.ProductUomId, 5m, 1m, 10m, poLineId: poLineId);

        var po = PurchaseOrder.CreateDraft(
            harness.OrganizationId,
            harness.SupplierId,
            harness.BranchId,
            harness.EmployeeId!.Value,
            "PO-STATE",
            "EGP",
            0m,
            "po-state",
            [poLine],
            createdAt: Now.AddHours(-2),
            purchaseOrderId: poId);

        switch (status)
        {
            case PurchaseOrderStatus.APPROVED:
                po.Approve(Now.AddHours(-1));
                break;
            case PurchaseOrderStatus.CANCELLED:
                po.CancelPreOrder(Now.AddHours(-1));
                break;
            case PurchaseOrderStatus.RECEIVED:
                po.Approve(Now.AddHours(-1));
                po.MarkOrdered(Now.AddMinutes(-30));
                po.ApplyReceiptProgress(new Dictionary<Guid, (decimal, decimal)> { [poLineId] = (5m, 0m) }, Now.AddMinutes(-10));
                break;
            case PurchaseOrderStatus.CLOSED:
                po.Approve(Now.AddHours(-1));
                po.MarkOrdered(Now.AddMinutes(-30));
                po.CancelRemaining(Now.AddMinutes(-10));
                break;
        }

        Assert.Equal(status, po.Status);

        harness.PurchaseReceivingRepo
            .Setup(r => r.GetPurchaseOrderWithLinesForUpdateAsync(harness.OrganizationId, poId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(po);

        var result = await harness.Service.CancelRemainingAsync(poId, harness.CreateMinimalCancelRequest());

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.INVALID_STATE_TRANSITION, result.ErrorCode);
        harness.UnitOfWork.Verify(u => u.RollbackTransactionAsync(CancellationToken.None), Times.Once);
        harness.UnitOfWork.Verify(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
        harness.AuditLogger.Verify(
            a => a.LogWithIdAsync(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<Guid>(),
                It.IsAny<object?>(), It.IsAny<object?>(), It.IsAny<Guid?>(), It.IsAny<AuditActorType?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()),
            Times.Never);
        harness.OutboxService.Verify(
            o => o.EnqueueAsync(It.IsAny<string>(), It.IsAny<Guid>(), It.IsAny<CancelRemainingPurchaseOrderResultDto>(), It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Never);
        harness.SyncOutboxWriter.Verify(
            s => s.EnqueueAsync(It.IsAny<Guid>(), It.IsAny<SyncOperationType>(), It.IsAny<Guid>(), It.IsAny<CancelRemainingPurchaseOrderSyncPayloadV1>(), It.IsAny<int>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task CancelRemainingAsync_OrderedPoWithZeroOpenQtyAcrossLines_ReturnsInvalidStateTransitionAndRollsBack()
    {
        var harness = new ReceivingTestHarness();
        var (product, baseUom, _) = harness.CreateProduct(lotTrackingRequired: false);
        var poId = Guid.NewGuid();
        var poLine = PurchaseOrderLine.Create(harness.OrganizationId, poId, product.ProductId, baseUom.ProductUomId, 5m, 1m, 10m);
        var po = harness.CreateOrderedPo(poId, 0m, poLine);

        // Simulate line-level zero open qty while header status is still ORDERED.
        poLine.ApplyReceipt(5m, 0m);
        Assert.Equal(PurchaseOrderStatus.ORDERED, po.Status);
        Assert.Equal(0m, poLine.GetRemainingQtyBase());

        harness.PurchaseReceivingRepo
            .Setup(r => r.GetPurchaseOrderWithLinesForUpdateAsync(harness.OrganizationId, poId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(po);

        var result = await harness.Service.CancelRemainingAsync(poId, harness.CreateMinimalCancelRequest());

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.INVALID_STATE_TRANSITION, result.ErrorCode);
        Assert.Equal(PurchaseOrderStatus.ORDERED, po.Status);
        harness.UnitOfWork.Verify(u => u.RollbackTransactionAsync(CancellationToken.None), Times.Once);
        harness.UnitOfWork.Verify(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task CancelRemainingAsync_PreTransactionAndLookupGuards_ReturnExpectedErrorsAndSnakeCaseFields()
    {
        // 1. Cloud runtime mode -> 404 NOT_FOUND
        var cloudHarness = new ReceivingTestHarness { RuntimeMode = ErpRuntimeMode.Cloud };
        var resCloud = await cloudHarness.Service.CancelRemainingAsync(Guid.NewGuid(), cloudHarness.CreateMinimalCancelRequest());
        Assert.Equal(ErrorCode.NOT_FOUND, resCloud.ErrorCode);
        cloudHarness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);

        // 2. Validator failures -> 422 VALIDATION_ERROR with exact snake_case fields
        var invalidHarness = new ReceivingTestHarness();
        var resNull = await invalidHarness.Service.CancelRemainingAsync(Guid.NewGuid(), null!);
        Assert.Equal(ErrorCode.VALIDATION_ERROR, resNull.ErrorCode);
        Assert.Equal("request", Assert.Single(resNull.ErrorDetails!).Field);

        var resBadFields = await invalidHarness.Service.CancelRemainingAsync(
            Guid.NewGuid(),
            new CancelPurchaseOrderRemainingRequest(
                ReasonCode: "   ",
                Note: new string('N', 501),
                IdempotencyKey: new string('K', 101)));
        Assert.Equal(ErrorCode.VALIDATION_ERROR, resBadFields.ErrorCode);
        Assert.Equal(["reason_code", "note", "idempotency_key"], resBadFields.ErrorDetails!.Select(d => d.Field).ToArray());
        invalidHarness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);

        // 3. Unbound tenant -> 401 UNAUTHORIZED
        var unboundHarness = new ReceivingTestHarness { TenantBound = false };
        var resUnbound = await unboundHarness.Service.CancelRemainingAsync(Guid.NewGuid(), unboundHarness.CreateMinimalCancelRequest());
        Assert.Equal(ErrorCode.UNAUTHORIZED, resUnbound.ErrorCode);

        // 4. Missing EmployeeId -> 403 FORBIDDEN
        var noEmpHarness = new ReceivingTestHarness { EmployeeId = null };
        var resNoEmp = await noEmpHarness.Service.CancelRemainingAsync(Guid.NewGuid(), noEmpHarness.CreateMinimalCancelRequest());
        Assert.Equal(ErrorCode.FORBIDDEN, resNoEmp.ErrorCode);

        // 5. Disallowed role -> 403 FORBIDDEN
        var cashierHarness = new ReceivingTestHarness { CurrentRole = nameof(UserRole.Cashier) };
        var resCashier = await cashierHarness.Service.CancelRemainingAsync(Guid.NewGuid(), cashierHarness.CreateMinimalCancelRequest());
        Assert.Equal(ErrorCode.FORBIDDEN, resCashier.ErrorCode);

        // 6. Guid.Empty purchaseOrderId -> 404 NOT_FOUND
        var emptyPoHarness = new ReceivingTestHarness();
        var resEmptyPo = await emptyPoHarness.Service.CancelRemainingAsync(Guid.Empty, emptyPoHarness.CreateMinimalCancelRequest());
        Assert.Equal(ErrorCode.NOT_FOUND, resEmptyPo.ErrorCode);
        emptyPoHarness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);

        // 7. Missing PO -> 404 NOT_FOUND + rollback
        var txHarness = new ReceivingTestHarness();
        var (product, baseUom, _) = txHarness.CreateProduct(lotTrackingRequired: false);
        var poId = Guid.NewGuid();
        txHarness.PurchaseReceivingRepo
            .Setup(r => r.GetPurchaseOrderWithLinesForUpdateAsync(txHarness.OrganizationId, poId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((PurchaseOrder?)null);
        var resMissingPo = await txHarness.Service.CancelRemainingAsync(poId, txHarness.CreateMinimalCancelRequest());
        Assert.Equal(ErrorCode.NOT_FOUND, resMissingPo.ErrorCode);

        // 8. !CanAccessBranch -> 403 FORBIDDEN_BRANCH + rollback
        var po = txHarness.CreateOrderedPo(
            poId, 0m,
            PurchaseOrderLine.Create(txHarness.OrganizationId, poId, product.ProductId, baseUom.ProductUomId, 5m, 1m, 10m));
        txHarness.PurchaseReceivingRepo
            .Setup(r => r.GetPurchaseOrderWithLinesForUpdateAsync(txHarness.OrganizationId, poId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(po);
        txHarness.CanAccessBranchResult = false;
        var resForbiddenBranch = await txHarness.Service.CancelRemainingAsync(poId, txHarness.CreateMinimalCancelRequest());
        Assert.Equal(ErrorCode.FORBIDDEN_BRANCH, resForbiddenBranch.ErrorCode);

        // 9. EnrolledBranchId mismatch -> 403 FORBIDDEN_BRANCH + rollback
        txHarness.CanAccessBranchResult = true;
        txHarness.EnrolledBranchId = Guid.NewGuid();
        var resEnrolledMismatch = await txHarness.Service.CancelRemainingAsync(poId, txHarness.CreateMinimalCancelRequest());
        Assert.Equal(ErrorCode.FORBIDDEN_BRANCH, resEnrolledMismatch.ErrorCode);

        txHarness.UnitOfWork.Verify(u => u.RollbackTransactionAsync(CancellationToken.None), Times.Exactly(3));
        txHarness.UnitOfWork.Verify(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task CancelRemainingAsync_IdempotencyReplayAndMismatch_RollbackAndReturnExpectedResults()
    {
        var harness = new ReceivingTestHarness();
        var (product, baseUom, _) = harness.CreateProduct(lotTrackingRequired: false);
        var poId = Guid.NewGuid();
        var poLine = PurchaseOrderLine.Create(harness.OrganizationId, poId, product.ProductId, baseUom.ProductUomId, 5m, 1m, 10m);
        var po = harness.CreateOrderedPo(poId, 0m, poLine);

        harness.PurchaseReceivingRepo
            .Setup(r => r.GetPurchaseOrderWithLinesForUpdateAsync(harness.OrganizationId, poId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(po);

        var cachedResult = new CancelRemainingPurchaseOrderResultDto(
            poId, po.PoNo, PurchaseOrderStatus.CLOSED, 5m, "SUPPLIER_SHORT_SHIP", "Cached close", Now, harness.TraceId);

        harness.IdempotencyService
            .Setup(i => i.CheckAsync<object, CancelRemainingPurchaseOrderResultDto>(
                "purchasing.po.cancel-remaining", "idem-cancel-replay", harness.BranchId, It.IsAny<object>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new IdempotencyCheckResult<CancelRemainingPurchaseOrderResultDto>
            {
                IsReplay = true,
                ReplayedResponse = cachedResult
            });

        var replayResult = await harness.Service.CancelRemainingAsync(
            poId,
            harness.CreateMinimalCancelRequest() with { IdempotencyKey = "idem-cancel-replay" });

        Assert.True(replayResult.IsSuccess);
        Assert.Same(cachedResult, replayResult.Value);
        Assert.Equal(PurchaseOrderStatus.ORDERED, po.Status);
        Assert.Equal(0m, poLine.CancelledQtyBase);

        harness.IdempotencyService
            .Setup(i => i.CheckAsync<object, CancelRemainingPurchaseOrderResultDto>(
                "purchasing.po.cancel-remaining", "idem-cancel-mismatch", harness.BranchId, It.IsAny<object>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new IntegrationDomainException("IDEMPOTENCY_MISMATCH"));

        var mismatchResult = await harness.Service.CancelRemainingAsync(
            poId,
            harness.CreateMinimalCancelRequest() with { IdempotencyKey = "idem-cancel-mismatch" });

        Assert.False(mismatchResult.IsSuccess);
        Assert.Equal(ErrorCode.IDEMPOTENCY_MISMATCH, mismatchResult.ErrorCode);

        harness.AuditLogger.Verify(
            a => a.LogWithIdAsync(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<Guid>(),
                It.IsAny<object?>(), It.IsAny<object?>(), It.IsAny<Guid?>(), It.IsAny<AuditActorType?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()),
            Times.Never);
        harness.OutboxService.Verify(
            o => o.EnqueueAsync(It.IsAny<string>(), It.IsAny<Guid>(), It.IsAny<CancelRemainingPurchaseOrderResultDto>(), It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Never);
        harness.SyncOutboxWriter.Verify(
            s => s.EnqueueAsync(It.IsAny<Guid>(), It.IsAny<SyncOperationType>(), It.IsAny<Guid>(), It.IsAny<CancelRemainingPurchaseOrderSyncPayloadV1>(), It.IsAny<int>(), It.IsAny<CancellationToken>()),
            Times.Never);
        harness.UnitOfWork.Verify(u => u.RollbackTransactionAsync(CancellationToken.None), Times.Exactly(2));
        harness.UnitOfWork.Verify(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task CancelRemainingAsync_TransientConcurrencyConflicts_RetriesTwiceAndSucceedsOnThirdAttempt()
    {
        var harness = new ReceivingTestHarness();
        var (product, baseUom, _) = harness.CreateProduct(lotTrackingRequired: false);
        var poId = Guid.NewGuid();
        var poLineId = Guid.NewGuid();

        harness.PurchaseReceivingRepo
            .Setup(r => r.GetPurchaseOrderWithLinesForUpdateAsync(harness.OrganizationId, poId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => harness.CreateOrderedPo(
                poId,
                0m,
                PurchaseOrderLine.Create(harness.OrganizationId, poId, product.ProductId, baseUom.ProductUomId, 3m, 1m, 10m, poLineId: poLineId)));

        int commitCalls = 0;
        harness.UnitOfWork
            .Setup(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()))
            .Callback(() =>
            {
                commitCalls++;
                if (commitCalls == 1)
                {
                    throw new DbUpdateConcurrencyException("Optimistic row_version conflict");
                }
                if (commitCalls == 2)
                {
                    throw new FakePostgresException("40P01");
                }
            })
            .Returns(Task.CompletedTask);

        var result = await harness.Service.CancelRemainingAsync(poId, harness.CreateMinimalCancelRequest());

        Assert.True(result.IsSuccess);
        Assert.Equal(PurchaseOrderStatus.CLOSED, result.Value!.Status);
        Assert.Equal(3m, result.Value.TotalCancelledQtyBase);
        Assert.Equal(3, commitCalls);
        harness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Exactly(3));
        harness.UnitOfWork.Verify(u => u.RollbackTransactionAsync(CancellationToken.None), Times.Exactly(2));
        harness.UnitOfWork.Verify(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Exactly(3));
    }

    [Fact]
    public async Task CancelRemainingAsync_TransientSerialization40001ExceedingThreeAttempts_RollsBackAndRethrows()
    {
        var harness = new ReceivingTestHarness();
        var (product, baseUom, _) = harness.CreateProduct(lotTrackingRequired: false);
        var poId = Guid.NewGuid();
        var poLineId = Guid.NewGuid();

        harness.PurchaseReceivingRepo
            .Setup(r => r.GetPurchaseOrderWithLinesForUpdateAsync(harness.OrganizationId, poId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => harness.CreateOrderedPo(
                poId,
                0m,
                PurchaseOrderLine.Create(harness.OrganizationId, poId, product.ProductId, baseUom.ProductUomId, 3m, 1m, 10m, poLineId: poLineId)));

        harness.UnitOfWork
            .Setup(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new FakePostgresException("40001"));

        var thrown = await Assert.ThrowsAsync<FakePostgresException>(
            () => harness.Service.CancelRemainingAsync(poId, harness.CreateMinimalCancelRequest()));

        Assert.Equal("40001", thrown.SqlState);
        harness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Exactly(3));
        harness.UnitOfWork.Verify(u => u.RollbackTransactionAsync(CancellationToken.None), Times.Exactly(3));
    }

    // =========================================================================
    // Test Harness & Helpers
    // =========================================================================

    private sealed class FakePostgresException(string sqlState) : Exception($"Simulated PostgreSQL SQLSTATE {sqlState}")
    {
        public string SqlState { get; } = sqlState;
    }

    private sealed class ReceivingTestHarness
    {
        public Guid OrganizationId { get; }
        public Guid BranchId { get; } = Guid.NewGuid();
        public Guid SupplierId { get; } = Guid.NewGuid();
        public Guid? EmployeeId { get; set; } = Guid.NewGuid();
        public Guid UserId { get; } = Guid.NewGuid();
        public string CurrentRole { get; set; } = nameof(UserRole.Admin);
        public string TraceId { get; } = "00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01";
        public ErpRuntimeMode RuntimeMode { get; set; } = ErpRuntimeMode.BranchLocal;
        public Guid? EnrolledBranchId { get; set; }
        public bool TenantBound { get; set; } = true;
        public bool CanAccessBranchResult { get; set; } = true;

        public Organization Organization { get; }
        public InventoryLocation HeaderLocation { get; }

        public Dictionary<Guid, InventoryLocation> Locations { get; } = new();
        public Dictionary<Guid, Product> Products { get; } = new();
        public Dictionary<Guid, ProductUom> Uoms { get; } = new();
        public Dictionary<Guid, InventoryBatch> ExistingBatches { get; } = new();
        public Dictionary<(Guid LocationId, Guid BatchId), StockBalance> Balances { get; } = new();

        public Mock<IPurchaseReceivingRepository> PurchaseReceivingRepo { get; } = new();
        public Mock<IOrganizationRepository> OrganizationRepo { get; } = new();
        public Mock<IInventoryLocationRepository> InventoryLocationRepo { get; } = new();
        public Mock<IProductRepository> ProductRepo { get; } = new();
        public Mock<IProductUomRepository> ProductUomRepo { get; } = new();
        public Mock<IInventoryBatchRepository> InventoryBatchRepo { get; } = new();
        public Mock<IStockBalanceRepository> StockBalanceRepo { get; } = new();
        public Mock<IInventoryTxnRepository> InventoryTxnRepo { get; } = new();
        public Mock<IUnitOfWork> UnitOfWork { get; } = new();
        public Mock<ITenantContext> TenantContext { get; } = new();
        public Mock<ICurrentUser> CurrentUser { get; } = new();
        public Mock<IRuntimeModeProvider> RuntimeModeProvider { get; } = new();
        public Mock<IDateTimeProvider> DateTimeProvider { get; } = new();
        public Mock<IIdempotencyService> IdempotencyService { get; } = new();
        public Mock<IOutboxService> OutboxService { get; } = new();
        public Mock<IAuditLogger> AuditLogger { get; } = new();
        public Mock<ISyncOutboxWriter> SyncOutboxWriter { get; } = new();

        public PurchaseReceivingService Service { get; }

        private int _txnCounter;

        public ReceivingTestHarness()
        {
            Organization = Organization.Create("ORG-TEST", "Test Pharmacy", "EGP", "Africa/Cairo", TestAddress);
            OrganizationId = Organization.OrganizationId;
            EnrolledBranchId = BranchId;

            HeaderLocation = InventoryLocation.Create(OrganizationId, BranchId, "LOC-MAIN", "Main Shelf", LocationType.SELLABLE, true, Now);
            Locations[HeaderLocation.LocationId] = HeaderLocation;

            TenantContext.SetupGet(t => t.IsTenantBound).Returns(() => TenantBound);
            TenantContext.SetupGet(t => t.OrganizationId).Returns(() => TenantBound ? OrganizationId : null);

            CurrentUser.SetupGet(u => u.UserId).Returns(() => UserId);
            CurrentUser.SetupGet(u => u.EmployeeId).Returns(() => EmployeeId);
            CurrentUser.SetupGet(u => u.Role).Returns(() => CurrentRole);
            CurrentUser.SetupGet(u => u.TraceId).Returns(() => TraceId);
            CurrentUser.SetupGet(u => u.IsAuthenticated).Returns(true);
            CurrentUser.Setup(u => u.CanAccessBranch(It.IsAny<Guid>())).Returns(() => CanAccessBranchResult);

            RuntimeModeProvider.SetupGet(r => r.CurrentMode).Returns(() => RuntimeMode);
            RuntimeModeProvider.SetupGet(r => r.EnrolledBranchId).Returns(() => EnrolledBranchId);

            DateTimeProvider.SetupGet(d => d.UtcNow).Returns(Now);
            DateTimeProvider.Setup(d => d.GetOrganizationBusinessDate(Organization.TimeZoneId)).Returns(BusinessDate);

            OrganizationRepo
                .Setup(r => r.GetByIdAsync(OrganizationId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(Organization);

            InventoryLocationRepo
                .Setup(r => r.GetByIdsAsync(OrganizationId, BranchId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((Guid _, Guid _, IReadOnlyCollection<Guid> ids, CancellationToken _) =>
                    ids.Where(Locations.ContainsKey).Select(id => Locations[id]).ToList());

            ProductRepo
                .Setup(r => r.GetByIdsAsync(OrganizationId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((Guid _, IReadOnlyCollection<Guid> ids, CancellationToken _) =>
                    ids.Where(Products.ContainsKey).Select(id => Products[id]).ToList());

            ProductUomRepo
                .Setup(r => r.GetByIdsAsync(OrganizationId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((Guid _, IReadOnlyCollection<Guid> ids, CancellationToken _) =>
                    ids.Where(Uoms.ContainsKey).Select(id => Uoms[id]).ToList());

            ProductUomRepo
                .Setup(r => r.GetActiveBaseUomsByProductIdsAsync(OrganizationId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((Guid _, IReadOnlyCollection<Guid> productIds, CancellationToken _) =>
                    Uoms.Values.Where(u => productIds.Contains(u.ProductId) && u.IsBase && u.IsActive).ToList());

            ProductUomRepo
                .Setup(r => r.GetByProductIdAsync(OrganizationId, It.IsAny<Guid>(), false, It.IsAny<CancellationToken>()))
                .ReturnsAsync((Guid _, Guid productId, bool _, CancellationToken _) =>
                    Uoms.Values.Where(u => u.ProductId == productId && u.IsActive).ToList());

            InventoryBatchRepo
                .Setup(r => r.GetByIdsAsync(OrganizationId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((Guid _, IReadOnlyCollection<Guid> ids, CancellationToken _) =>
                    ids.Where(ExistingBatches.ContainsKey).ToDictionary(id => id, id => ExistingBatches[id]));

            InventoryBatchRepo
                .Setup(r => r.GetOrCreateBatchesAsync(
                    OrganizationId,
                    It.IsAny<IReadOnlyCollection<(Guid ProductId, string BatchNumber, DateOnly? ExpiresOn, DateOnly? ManufacturedOn)>>(),
                    It.IsAny<CancellationToken>()))
                .ReturnsAsync((Guid orgId, IReadOnlyCollection<(Guid ProductId, string BatchNumber, DateOnly? ExpiresOn, DateOnly? ManufacturedOn)> reqs, CancellationToken _) =>
                {
                    var result = new Dictionary<Guid, InventoryBatch>();
                    foreach (var req in reqs)
                    {
                        var batch = req.ExpiresOn.HasValue
                            ? InventoryBatch.CreateDatedBatch(orgId, req.ProductId, req.BatchNumber, req.ExpiresOn.Value, req.ManufacturedOn, now: Now)
                            : InventoryBatch.CreateNonLotSystemBatch(orgId, req.ProductId, Now);
                        ExistingBatches[batch.BatchId] = batch;
                        result[batch.BatchId] = batch;
                    }
                    return (IReadOnlyDictionary<Guid, InventoryBatch>)result;
                });

            StockBalanceRepo
                .Setup(r => r.GetOrCreateForUpdateBatchAsync(
                    OrganizationId,
                    It.IsAny<IReadOnlyCollection<(Guid LocationId, Guid BatchId)>>(),
                    It.IsAny<DateTimeOffset>(),
                    It.IsAny<CancellationToken>()))
                .ReturnsAsync((Guid orgId, IReadOnlyCollection<(Guid LocationId, Guid BatchId)> keys, DateTimeOffset now, CancellationToken _) =>
                {
                    var result = new Dictionary<(Guid LocationId, Guid BatchId), StockBalance>();
                    foreach (var key in keys)
                    {
                        if (!Balances.TryGetValue(key, out var balance))
                        {
                            balance = StockBalance.Create(orgId, key.LocationId, key.BatchId, now);
                            Balances[key] = balance;
                        }
                        result[key] = balance;
                    }
                    return (IReadOnlyDictionary<(Guid LocationId, Guid BatchId), StockBalance>)result;
                });

            PurchaseReceivingRepo
                .Setup(r => r.GenerateNextReceiptTxnNoAsync(OrganizationId, BranchId, It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(() => $"RCP-20261209-{++_txnCounter:D8}");

            IdempotencyService
                .Setup(i => i.CheckAsync<object, PurchaseReceiptResultDto>(
                    "purchasing.po.receive", It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<object>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new IdempotencyCheckResult<PurchaseReceiptResultDto> { IsReplay = false });

            IdempotencyService
                .Setup(i => i.CheckAsync<object, CancelRemainingPurchaseOrderResultDto>(
                    "purchasing.po.cancel-remaining", It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<object>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new IdempotencyCheckResult<CancelRemainingPurchaseOrderResultDto> { IsReplay = false });

            AuditLogger
                .Setup(a => a.LogWithIdAsync(
                    It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<Guid>(),
                    It.IsAny<object?>(), It.IsAny<object?>(), It.IsAny<Guid?>(), It.IsAny<AuditActorType?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(Guid.NewGuid());

            Service = new PurchaseReceivingService(
                PurchaseReceivingRepo.Object,
                OrganizationRepo.Object,
                InventoryLocationRepo.Object,
                ProductRepo.Object,
                ProductUomRepo.Object,
                InventoryBatchRepo.Object,
                StockBalanceRepo.Object,
                InventoryTxnRepo.Object,
                UnitOfWork.Object,
                TenantContext.Object,
                CurrentUser.Object,
                RuntimeModeProvider.Object,
                DateTimeProvider.Object,
                IdempotencyService.Object,
                OutboxService.Object,
                AuditLogger.Object,
                SyncOutboxWriter.Object);
        }

        public InventoryLocation AddLocation(string code, string name, LocationType type, bool isSellable, bool isActive = true)
        {
            var location = InventoryLocation.Create(OrganizationId, BranchId, code, name, type, isSellable, Now);
            if (!isActive)
            {
                location.Update(code, name, type, isSellable, isActive: false, Now);
            }
            Locations[location.LocationId] = location;
            return location;
        }

        public (Product Product, ProductUom BaseUom, ProductUom? SecondaryUom) CreateProduct(
            bool lotTrackingRequired,
            decimal? baseSalePrice = 20.00m,
            bool baseIsSellable = true,
            string? secondaryUomCode = null,
            decimal secondaryConversion = 10m,
            decimal? secondarySalePrice = null,
            bool secondaryIsSellable = true,
            string sku = "SKU-001")
        {
            var initialUoms = new List<InitialUomDefinition>
            {
                new("TAB", "Tablet", 1m, baseSalePrice, IsBase: true, IsSellable: baseIsSellable, IsPurchasable: true)
            };

            if (!string.IsNullOrWhiteSpace(secondaryUomCode))
            {
                initialUoms.Add(new InitialUomDefinition(
                    secondaryUomCode,
                    secondaryUomCode,
                    secondaryConversion,
                    secondarySalePrice,
                    IsBase: false,
                    IsSellable: secondaryIsSellable,
                    IsPurchasable: true));
            }

            var product = Product.Create(
                OrganizationId,
                Guid.NewGuid(),
                sku,
                null,
                $"Product {sku}",
                null,
                null,
                "TAB",
                0m,
                null,
                lotTrackingRequired,
                expiryAlertDays: 30,
                initialUoms);

            Products[product.ProductId] = product;
            foreach (var uom in product.Uoms)
            {
                Uoms[uom.ProductUomId] = uom;
            }

            var baseUom = product.Uoms.Single(u => u.IsBase);
            var secondaryUom = product.Uoms.SingleOrDefault(u => !u.IsBase);
            return (product, baseUom, secondaryUom);
        }

        public void RegisterUom(ProductUom uom) => Uoms[uom.ProductUomId] = uom;

        public void RegisterExistingBatch(InventoryBatch batch) => ExistingBatches[batch.BatchId] = batch;

        public void RegisterBalance(StockBalance balance) => Balances[(balance.LocationId, balance.BatchId)] = balance;

        public PurchaseOrder CreateOrderedPo(Guid poId, decimal additionalCosts, params PurchaseOrderLine[] lines)
        {
            var po = PurchaseOrder.CreateDraft(
                OrganizationId,
                SupplierId,
                BranchId,
                EmployeeId!.Value,
                "PO-20261209-0001",
                "EGP",
                additionalCosts,
                "po-create-key",
                lines,
                createdAt: Now.AddHours(-2),
                purchaseOrderId: poId);
            po.Approve(Now.AddHours(-1));
            po.MarkOrdered(Now.AddMinutes(-30));
            return po;
        }

        public ReceivePurchaseOrderRequest CreateMinimalValidRequest(Guid poLineId, Guid productId, Guid uomId) =>
            new(
                LocationId: HeaderLocation.LocationId,
                ReceivedOn: BusinessDate,
                Lines:
                [
                    new ReceiveLineRequest(poLineId, productId, uomId, 1m)
                ],
                IdempotencyKey: "idem-minimal");

        public CancelPurchaseOrderRemainingRequest CreateMinimalCancelRequest() =>
            new(
                ReasonCode: "SUPPLIER_SHORT_SHIP",
                Note: "Remaining items cancelled",
                IdempotencyKey: "idem-cancel-minimal");

        public PurchaseReceivingService BuildServiceWithNullDependency(int nullIndex) =>
            new(
                nullIndex == 0 ? null! : PurchaseReceivingRepo.Object,
                nullIndex == 1 ? null! : OrganizationRepo.Object,
                nullIndex == 2 ? null! : InventoryLocationRepo.Object,
                nullIndex == 3 ? null! : ProductRepo.Object,
                nullIndex == 4 ? null! : ProductUomRepo.Object,
                nullIndex == 5 ? null! : InventoryBatchRepo.Object,
                nullIndex == 6 ? null! : StockBalanceRepo.Object,
                nullIndex == 7 ? null! : InventoryTxnRepo.Object,
                nullIndex == 8 ? null! : UnitOfWork.Object,
                nullIndex == 9 ? null! : TenantContext.Object,
                nullIndex == 10 ? null! : CurrentUser.Object,
                nullIndex == 11 ? null! : RuntimeModeProvider.Object,
                nullIndex == 12 ? null! : DateTimeProvider.Object,
                nullIndex == 13 ? null! : IdempotencyService.Object,
                nullIndex == 14 ? null! : OutboxService.Object,
                nullIndex == 15 ? null! : AuditLogger.Object,
                nullIndex == 16 ? null! : SyncOutboxWriter.Object);
    }
}

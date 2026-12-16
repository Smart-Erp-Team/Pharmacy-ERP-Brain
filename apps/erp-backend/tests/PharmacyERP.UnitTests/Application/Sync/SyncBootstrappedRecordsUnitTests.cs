using PharmacyERP.Application.Features.Integration.Interfaces;
using PharmacyERP.Application.Features.Purchasing.Repositories.Interfaces;
using PharmacyERP.Application.Features.Sync.Services.Interfaces;
using PharmacyERP.Infrastructure.Persistence.Repositories.Integration;

namespace PharmacyERP.UnitTests.Application.Sync;

/// <summary>
/// Unit tests verifying Cloud sync replay (<see cref="SyncOperationApplier"/> and <see cref="SyncPushService"/>)
/// against pre-existing / bootstrapped Cloud records across all affected operation paths:
/// <list type="bullet">
///   <item><description><c>COMPLETE_SALES_ORDER</c> on a bootstrapped <c>DRAFT</c> <c>SalesOrder</c> (unchanged lines, replaced lines, terminal state conflict, header parity mismatch).</description></item>
///   <item><description><c>POST_INVENTORY_ADJUSTMENT</c> <c>REVERSAL</c> on a bootstrapped <c>InventoryTxn</c> (valid reversal, already-reversed guard before <c>IX_INVENTORY_TXN_org_reverses_txn</c>, missing/non-reversible target).</description></item>
///   <item><description><c>SETTLE_SALES_RETURN_REFUND</c> and <c>RECEIVE_PURCHASE_ORDER</c> on bootstrapped Cloud records.</description></item>
/// </list>
/// </summary>
public sealed class SyncBootstrappedRecordsUnitTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 16, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task CompleteSalesOrder_BootstrappedDraftWithReplacedLines_UpdatesLinesWhileDraftCompletesAndDoesNotBlockQueue()
    {
        var harness = new BootstrappedSyncHarness();
        var productId = Guid.NewGuid();
        var uomId = Guid.NewGuid();
        var locationId = Guid.NewGuid();
        var batch = InventoryBatch.CreateDatedBatch(
            harness.OrganizationId, productId, "LOT-BOOT-01", new DateOnly(2028, 6, 30), new DateOnly(2025, 1, 1), now: Now.AddDays(-5));
        var stockBalance = StockBalance.CreateInitial(harness.OrganizationId, locationId, batch.BatchId, 25m, 20.00m, Now.AddDays(-5));

        var salesOrderId = Guid.NewGuid();
        var oldLine = SalesOrderLine.Create(
            harness.OrganizationId, salesOrderId, productId, uomId,
            enteredQty: 1m, conversionSnapshot: 1m, unitPriceSnapshot: 50.00m, discountAmount: 0m, taxRateSnapshot: 0.14m,
            createdAt: Now.AddDays(-1));

        var existingDraftOrder = SalesOrder.CreateDraft(
            harness.OrganizationId,
            harness.BranchId,
            harness.EmployeeId,
            "POS-BOOT-001",
            OrderChannel.POS,
            "EGP",
            "idem-boot-draft-1",
            Now.AddDays(-1),
            salesOrderId: salesOrderId);
        existingDraftOrder.ReplaceLines([oldLine]);

        harness.SeedExistingBatches(batch);
        harness.StockBalanceRepo
            .Setup(r => r.GetOrCreateForUpdateBatchAsync(
                harness.OrganizationId,
                It.IsAny<IReadOnlyCollection<(Guid LocationId, Guid BatchId)>>(),
                It.IsAny<DateTimeOffset>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<(Guid LocationId, Guid BatchId), StockBalance>
            {
                [(locationId, batch.BatchId)] = stockBalance
            });
        harness.SalesFactRepo
            .Setup(r => r.GetSalesOrderWithLinesForUpdateAsync(harness.OrganizationId, harness.BranchId, salesOrderId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(existingDraftOrder);

        var removedLines = new List<SalesOrderLine>();
        var orderStatusAtSaveChanges = new List<SalesOrderStatus>();
        harness.SalesFactRepo
            .Setup(r => r.RemoveSalesOrderLines(It.IsAny<IEnumerable<SalesOrderLine>>()))
            .Callback<IEnumerable<SalesOrderLine>>(lines => removedLines.AddRange(lines));
        harness.UnitOfWork
            .Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Callback(() => orderStatusAtSaveChanges.Add(existingDraftOrder.OrderStatus))
            .ReturnsAsync(1);

        var newOrderLineId = Guid.NewGuid();
        var (completeOp, completePayload) = BuildCompleteSalesOrderOperation(
            harness,
            branchSequence: 1,
            salesOrderId: salesOrderId,
            orderNo: "POS-BOOT-001",
            orderIdempotencyKey: "idem-boot-draft-1",
            orderCreatedAt: Now.AddDays(-1),
            orderLineId: newOrderLineId,
            productId: productId,
            productUomId: uomId,
            locationId: locationId,
            batch: batch,
            enteredQty: 3m,
            unitPriceSnapshot: 50.00m,
            discountAmount: 0m,
            taxRateSnapshot: 0.14m,
            unitCostBase: 20.00m,
            cashTenderedAmount: 200.00m,
            completedAt: Now);

        var (nextAdjOp, _) = BuildInventoryAdjustmentOperation(
            harness,
            branchSequence: 2,
            txnType: InventoryTransactionType.ADJUSTMENT_IN,
            productId: productId,
            productUomId: uomId,
            locationId: locationId,
            batch: batch,
            quantityDeltaBase: 5m,
            unitCostBase: 20.00m);

        var batchResult = await harness.PushService.ProcessBatchAsync(
            harness.EnrollmentToken,
            new SyncOperationBatchRequest(harness.OrganizationId, harness.BranchId, [completeOp, nextAdjOp]));

        Assert.True(batchResult.IsSuccess);
        Assert.Equal(2L, batchResult.Value!.HighestContiguousAppliedSequence);
        Assert.All(batchResult.Value.Results, r => Assert.Equal(SyncDeliveryOutcome.APPLIED, r.Status));

        // Existing order was updated in-place rather than re-inserted, and lines were flushed while DRAFT.
        harness.SalesFactRepo.Verify(r => r.AddSalesOrderAsync(It.IsAny<SalesOrder>(), It.IsAny<CancellationToken>()), Times.Never);
        Assert.Single(removedLines, line => line.OrderLineId == oldLine.OrderLineId);
        Assert.Equal(SalesOrderStatus.DRAFT, orderStatusAtSaveChanges[0]);
        Assert.Equal(SalesOrderStatus.COMPLETED, existingDraftOrder.OrderStatus);
        Assert.Equal(Now, existingDraftOrder.CompletedAt);
        Assert.Equal(newOrderLineId, Assert.Single(existingDraftOrder.Lines).OrderLineId);
        Assert.Equal(3m, Assert.Single(existingDraftOrder.Lines).QuantityBase);
        Assert.Equal(27m, stockBalance.OnHandQtyBase); // 25 - 3 + 5 = 27
    }

    [Fact]
    public async Task CompleteSalesOrder_BootstrappedDraftWithUnchangedLines_CompletesWithoutDeletingExistingLines()
    {
        var harness = new BootstrappedSyncHarness();
        var productId = Guid.NewGuid();
        var uomId = Guid.NewGuid();
        var locationId = Guid.NewGuid();
        var batch = InventoryBatch.CreateDatedBatch(
            harness.OrganizationId, productId, "LOT-SAME-01", new DateOnly(2028, 6, 30), new DateOnly(2025, 1, 1), now: Now.AddDays(-5));
        var stockBalance = StockBalance.CreateInitial(harness.OrganizationId, locationId, batch.BatchId, 10m, 15.00m, Now.AddDays(-5));

        var salesOrderId = Guid.NewGuid();
        var existingLine = SalesOrderLine.Create(
            harness.OrganizationId, salesOrderId, productId, uomId,
            enteredQty: 2m, conversionSnapshot: 1m, unitPriceSnapshot: 40.00m, discountAmount: 0m, taxRateSnapshot: 0.14m,
            createdAt: Now.AddHours(-2));

        var existingDraftOrder = SalesOrder.CreateDraft(
            harness.OrganizationId, harness.BranchId, harness.EmployeeId,
            "POS-BOOT-002", OrderChannel.POS, "EGP", "idem-boot-draft-2", Now.AddHours(-2), salesOrderId);
        existingDraftOrder.ReplaceLines([existingLine]);

        harness.SeedExistingBatches(batch);
        harness.StockBalanceRepo
            .Setup(r => r.GetOrCreateForUpdateBatchAsync(
                harness.OrganizationId, It.IsAny<IReadOnlyCollection<(Guid LocationId, Guid BatchId)>>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<(Guid LocationId, Guid BatchId), StockBalance> { [(locationId, batch.BatchId)] = stockBalance });
        harness.SalesFactRepo
            .Setup(r => r.GetSalesOrderWithLinesForUpdateAsync(harness.OrganizationId, harness.BranchId, salesOrderId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(existingDraftOrder);

        var (completeOp, _) = BuildCompleteSalesOrderOperation(
            harness,
            branchSequence: 1,
            salesOrderId: salesOrderId,
            orderNo: "POS-BOOT-002",
            orderIdempotencyKey: "idem-boot-draft-2",
            orderCreatedAt: Now.AddHours(-2),
            orderLineId: existingLine.OrderLineId,
            productId: productId,
            productUomId: uomId,
            locationId: locationId,
            batch: batch,
            enteredQty: 2m,
            unitPriceSnapshot: 40.00m,
            discountAmount: 0m,
            taxRateSnapshot: 0.14m,
            unitCostBase: 15.00m,
            cashTenderedAmount: 100.00m,
            completedAt: Now);

        var result = await harness.PushService.ProcessBatchAsync(
            harness.EnrollmentToken,
            new SyncOperationBatchRequest(harness.OrganizationId, harness.BranchId, [completeOp]));

        Assert.True(result.IsSuccess);
        Assert.Equal(SyncDeliveryOutcome.APPLIED, Assert.Single(result.Value!.Results).Status);
        harness.SalesFactRepo.Verify(r => r.RemoveSalesOrderLines(It.IsAny<IEnumerable<SalesOrderLine>>()), Times.Never);
        harness.SalesFactRepo.Verify(r => r.AddSalesOrderAsync(It.IsAny<SalesOrder>(), It.IsAny<CancellationToken>()), Times.Never);
        Assert.Equal(SalesOrderStatus.COMPLETED, existingDraftOrder.OrderStatus);
        Assert.Same(existingLine, Assert.Single(existingDraftOrder.Lines));
        Assert.Equal(8m, stockBalance.OnHandQtyBase);
    }

    [Theory]
    [InlineData(SalesOrderStatus.COMPLETED)]
    [InlineData(SalesOrderStatus.CANCELLED)]
    public async Task CompleteSalesOrder_WhenCloudOrderIsNotDraft_ReturnsInvalidStateTransitionBeforeStockMutation(SalesOrderStatus cloudStatus)
    {
        var harness = new BootstrappedSyncHarness();
        var productId = Guid.NewGuid();
        var uomId = Guid.NewGuid();
        var locationId = Guid.NewGuid();
        var batch = InventoryBatch.CreateDatedBatch(
            harness.OrganizationId, productId, "LOT-TERM-01", new DateOnly(2028, 6, 30), new DateOnly(2025, 1, 1), now: Now.AddDays(-5));

        var salesOrderId = Guid.NewGuid();
        var existingOrder = SalesOrder.CreateDraft(
            harness.OrganizationId, harness.BranchId, harness.EmployeeId,
            "POS-TERM-001", OrderChannel.POS, "EGP", "idem-term-1", Now.AddDays(-1), salesOrderId);
        var line = SalesOrderLine.Create(
            harness.OrganizationId, salesOrderId, productId, uomId, 1m, 1m, 50m, 0m, 0.14m, Now.AddDays(-1));
        existingOrder.ReplaceLines([line]);
        if (cloudStatus == SalesOrderStatus.COMPLETED)
        {
            existingOrder.MarkCompleted(Now.AddHours(-1));
        }
        else
        {
            existingOrder.Cancel();
        }

        harness.SeedExistingBatches(batch);
        harness.SalesFactRepo
            .Setup(r => r.GetSalesOrderWithLinesForUpdateAsync(harness.OrganizationId, harness.BranchId, salesOrderId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(existingOrder);

        var (completeOp, _) = BuildCompleteSalesOrderOperation(
            harness, 1, salesOrderId, "POS-TERM-001", "idem-term-1", Now.AddDays(-1),
            line.OrderLineId, productId, uomId, locationId, batch,
            1m, 50m, 0m, 0.14m, 20m, 60m, Now);

        var result = await harness.PushService.ProcessBatchAsync(
            harness.EnrollmentToken,
            new SyncOperationBatchRequest(harness.OrganizationId, harness.BranchId, [completeOp]));

        Assert.True(result.IsSuccess);
        var opResult = Assert.Single(result.Value!.Results);
        Assert.Equal(SyncDeliveryOutcome.CONFLICT, opResult.Status);
        Assert.Equal("INVALID_STATE_TRANSITION", opResult.ConflictCode);
        harness.StockBalanceRepo.Verify(
            r => r.GetOrCreateForUpdateBatchAsync(It.IsAny<Guid>(), It.IsAny<IReadOnlyCollection<(Guid, Guid)>>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task CompleteSalesOrder_WhenCloudOrderHasMismatchedBranchOrOrderNo_ReturnsFactParityMismatch()
    {
        var harness = new BootstrappedSyncHarness();
        var productId = Guid.NewGuid();
        var uomId = Guid.NewGuid();
        var locationId = Guid.NewGuid();
        var batch = InventoryBatch.CreateDatedBatch(
            harness.OrganizationId, productId, "LOT-PAR-01", new DateOnly(2028, 6, 30), new DateOnly(2025, 1, 1), now: Now.AddDays(-5));

        var salesOrderId = Guid.NewGuid();
        var existingOrder = SalesOrder.CreateDraft(
            harness.OrganizationId, harness.BranchId, harness.EmployeeId,
            "POS-OTHER-NO", OrderChannel.POS, "EGP", "idem-par-1", Now.AddDays(-1), salesOrderId);
        var line = SalesOrderLine.Create(
            harness.OrganizationId, salesOrderId, productId, uomId, 1m, 1m, 50m, 0m, 0.14m, Now.AddDays(-1));
        existingOrder.ReplaceLines([line]);

        harness.SeedExistingBatches(batch);
        harness.SalesFactRepo
            .Setup(r => r.GetSalesOrderWithLinesForUpdateAsync(harness.OrganizationId, harness.BranchId, salesOrderId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(existingOrder);

        var (completeOp, _) = BuildCompleteSalesOrderOperation(
            harness, 1, salesOrderId, "POS-EXPECTED-NO", "idem-par-1", Now.AddDays(-1),
            line.OrderLineId, productId, uomId, locationId, batch,
            1m, 50m, 0m, 0.14m, 20m, 60m, Now);

        var result = await harness.PushService.ProcessBatchAsync(
            harness.EnrollmentToken,
            new SyncOperationBatchRequest(harness.OrganizationId, harness.BranchId, [completeOp]));

        Assert.True(result.IsSuccess);
        var opResult = Assert.Single(result.Value!.Results);
        Assert.Equal(SyncDeliveryOutcome.CONFLICT, opResult.Status);
        Assert.Equal("FACT_PARITY_MISMATCH", opResult.ConflictCode);
    }

    [Fact]
    public async Task InventoryAdjustment_ReversalOfBootstrappedTxn_AppliesWithoutCreatingBatches_AndRejectsAlreadyReversedBeforeUniqueIndex()
    {
        var harness = new BootstrappedSyncHarness();
        var productId = Guid.NewGuid();
        var uomId = Guid.NewGuid();
        var locationId = Guid.NewGuid();
        var batch = InventoryBatch.CreateDatedBatch(
            harness.OrganizationId, productId, "LOT-REV-01", new DateOnly(2028, 6, 30), new DateOnly(2025, 1, 1), now: Now.AddDays(-5));
        var stockBalance = StockBalance.CreateInitial(harness.OrganizationId, locationId, batch.BatchId, 10m, 20.00m, Now.AddDays(-5));

        var originalTxn = InventoryTxn.CreateDraft(
            harness.OrganizationId, harness.BranchId, "ADJ-BOOT-001", InventoryTransactionType.ADJUSTMENT_IN,
            "idem-orig-1", harness.EmployeeId, Now.AddDays(-2));
        originalTxn.AddLine(productId, locationId, batch.BatchId, uomId, 10m, 1m, 10m, 20.00m);
        originalTxn.Post(Now.AddDays(-2));

        harness.SeedExistingBatches(batch);
        harness.InventoryTxnRepo
            .Setup(r => r.GetByIdForUpdateWithLinesAsync(harness.OrganizationId, harness.BranchId, originalTxn.InventoryTxnId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(originalTxn);
        harness.InventoryTxnRepo
            .Setup(r => r.HasPostedReversalAsync(harness.OrganizationId, harness.BranchId, originalTxn.InventoryTxnId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        harness.StockBalanceRepo
            .Setup(r => r.GetOrCreateForUpdateBatchAsync(
                harness.OrganizationId, It.IsAny<IReadOnlyCollection<(Guid LocationId, Guid BatchId)>>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<(Guid LocationId, Guid BatchId), StockBalance> { [(locationId, batch.BatchId)] = stockBalance });

        var (reversalOp1, _) = BuildInventoryAdjustmentOperation(
            harness,
            branchSequence: 1,
            txnType: InventoryTransactionType.REVERSAL,
            productId: productId,
            productUomId: uomId,
            locationId: locationId,
            batch: batch,
            quantityDeltaBase: -10m,
            unitCostBase: 20.00m,
            reversesInventoryTxnId: originalTxn.InventoryTxnId);

        var appliedResult = await harness.PushService.ProcessBatchAsync(
            harness.EnrollmentToken,
            new SyncOperationBatchRequest(harness.OrganizationId, harness.BranchId, [reversalOp1]));

        Assert.True(appliedResult.IsSuccess);
        Assert.Equal(SyncDeliveryOutcome.APPLIED, Assert.Single(appliedResult.Value!.Results).Status);
        Assert.Equal(0m, stockBalance.OnHandQtyBase);
        harness.BatchRepo.Verify(
            r => r.GetOrCreateBatchesAsync(It.IsAny<Guid>(), It.IsAny<IReadOnlyCollection<(Guid, string, DateOnly?, DateOnly?)>>(), It.IsAny<CancellationToken>()),
            Times.Never);

        // Second reversal from a different OperationId when Cloud already has a posted reversal MUST return INVALID_STATE_TRANSITION
        // cleanly without touching StockBalance or hitting IX_INVENTORY_TXN_org_reverses_txn (23505).
        harness.InventoryTxnRepo
            .Setup(r => r.HasPostedReversalAsync(harness.OrganizationId, harness.BranchId, originalTxn.InventoryTxnId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        var (reversalOp2, _) = BuildInventoryAdjustmentOperation(
            harness,
            branchSequence: 2,
            txnType: InventoryTransactionType.REVERSAL,
            productId: productId,
            productUomId: uomId,
            locationId: locationId,
            batch: batch,
            quantityDeltaBase: -10m,
            unitCostBase: 20.00m,
            reversesInventoryTxnId: originalTxn.InventoryTxnId);

        var duplicateReversalResult = await harness.PushService.ProcessBatchAsync(
            harness.EnrollmentToken,
            new SyncOperationBatchRequest(harness.OrganizationId, harness.BranchId, [reversalOp2]));

        Assert.True(duplicateReversalResult.IsSuccess);
        var conflict = Assert.Single(duplicateReversalResult.Value!.Results);
        Assert.Equal(SyncDeliveryOutcome.CONFLICT, conflict.Status);
        Assert.Equal("INVALID_STATE_TRANSITION", conflict.ConflictCode);
        harness.InventoryTxnRepo.Verify(r => r.AddAsync(It.IsAny<InventoryTxn>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task InventoryAdjustment_ReversalOfMissingOrNonReversibleTxn_ReturnsExpectedConflicts()
    {
        var harness = new BootstrappedSyncHarness();
        var productId = Guid.NewGuid();
        var uomId = Guid.NewGuid();
        var locationId = Guid.NewGuid();
        var batch = InventoryBatch.CreateDatedBatch(
            harness.OrganizationId, productId, "LOT-REV-02", new DateOnly(2028, 6, 30), new DateOnly(2025, 1, 1), now: Now.AddDays(-5));
        harness.SeedExistingBatches(batch);

        var missingTxnId = Guid.NewGuid();
        var (missingOp, _) = BuildInventoryAdjustmentOperation(
            harness, 1, InventoryTransactionType.REVERSAL, productId, uomId, locationId, batch, -2m, 10m, missingTxnId);

        var missingRes = await harness.PushService.ProcessBatchAsync(
            harness.EnrollmentToken,
            new SyncOperationBatchRequest(harness.OrganizationId, harness.BranchId, [missingOp]));
        Assert.Equal("REFERENCE_NOT_FOUND", Assert.Single(missingRes.Value!.Results).ConflictCode);

        var nonReversibleHarness = new BootstrappedSyncHarness();
        var nrProductId = Guid.NewGuid();
        var nrUomId = Guid.NewGuid();
        var nrLocationId = Guid.NewGuid();
        var nrBatch = InventoryBatch.CreateDatedBatch(
            nonReversibleHarness.OrganizationId, nrProductId, "LOT-REV-03", new DateOnly(2028, 6, 30), new DateOnly(2025, 1, 1), now: Now.AddDays(-5));
        nonReversibleHarness.SeedExistingBatches(nrBatch);

        var saleIssueTxn = InventoryTxn.CreateDraft(
            nonReversibleHarness.OrganizationId, nonReversibleHarness.BranchId, "SAL-001", InventoryTransactionType.SALE_ISSUE,
            "idem-sale-1", nonReversibleHarness.EmployeeId, Now.AddDays(-1), salesOrderId: Guid.NewGuid());
        saleIssueTxn.AddLine(nrProductId, nrLocationId, nrBatch.BatchId, nrUomId, 2m, 1m, -2m, 10m, salesOrderLineId: Guid.NewGuid());
        saleIssueTxn.Post(Now.AddDays(-1));

        nonReversibleHarness.InventoryTxnRepo
            .Setup(r => r.GetByIdForUpdateWithLinesAsync(nonReversibleHarness.OrganizationId, nonReversibleHarness.BranchId, saleIssueTxn.InventoryTxnId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(saleIssueTxn);

        var (nonReversibleOp, _) = BuildInventoryAdjustmentOperation(
            nonReversibleHarness, 1, InventoryTransactionType.REVERSAL, nrProductId, nrUomId, nrLocationId, nrBatch, 2m, 10m, saleIssueTxn.InventoryTxnId);

        var nonRevRes = await nonReversibleHarness.PushService.ProcessBatchAsync(
            nonReversibleHarness.EnrollmentToken,
            new SyncOperationBatchRequest(nonReversibleHarness.OrganizationId, nonReversibleHarness.BranchId, [nonReversibleOp]));
        Assert.Equal("INVALID_STATE_TRANSITION", Assert.Single(nonRevRes.Value!.Results).ConflictCode);
    }

    [Fact]
    public async Task SyncSalesFactRepository_GetSalesOrderWithLinesForUpdateAsync_LoadsTrackedOrderAndReplacesLinesCleanly()
    {
        var orgId = Guid.NewGuid();
        var branchId = Guid.NewGuid();
        var employeeId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var uomId = Guid.NewGuid();

        var tenantContext = new TenantContext();
        tenantContext.SetTenant(orgId);

        var options = new DbContextOptionsBuilder<PharmacyDbContext>()
            .UseInMemoryDatabase($"SyncSalesOrderRepo_{Guid.NewGuid():N}")
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;

        await using var dbContext = new PharmacyDbContext(options, tenantContext);
        var repository = new SyncSalesFactRepository(dbContext);

        var order = SalesOrder.CreateDraft(orgId, branchId, employeeId, "ORD-REPO-1", OrderChannel.POS, "EGP", "ord-repo-1", Now);
        var oldLine = SalesOrderLine.Create(orgId, order.SalesOrderId, productId, uomId, 1m, 1m, 50m, 0m, 0.14m, Now);
        order.ReplaceLines([oldLine]);
        await repository.AddSalesOrderAsync(order);
        await dbContext.SaveChangesAsync();
        dbContext.ChangeTracker.Clear();

        // Cross-org isolation check
        Assert.Null(await repository.GetSalesOrderWithLinesForUpdateAsync(Guid.NewGuid(), branchId, order.SalesOrderId));

        var loaded = await repository.GetSalesOrderWithLinesForUpdateAsync(orgId, branchId, order.SalesOrderId);
        Assert.NotNull(loaded);
        Assert.Single(loaded!.Lines);

        var newLine = SalesOrderLine.Create(orgId, order.SalesOrderId, productId, uomId, 3m, 1m, 50m, 0m, 0.14m, Now.AddMinutes(1));
        repository.RemoveSalesOrderLines(loaded.Lines.ToArray());
        loaded.ReplaceLines([newLine]);
        loaded.MarkCompleted(Now.AddMinutes(1));
        await dbContext.SaveChangesAsync();
        dbContext.ChangeTracker.Clear();

        var reloaded = await dbContext.SalesOrders.AsNoTracking().Include(o => o.Lines).SingleAsync(o => o.SalesOrderId == order.SalesOrderId);
        Assert.Equal(SalesOrderStatus.COMPLETED, reloaded.OrderStatus);
        Assert.Equal(newLine.OrderLineId, Assert.Single(reloaded.Lines).OrderLineId);
    }

    private static (SyncOperationItemRequest Operation, CompleteSalesOrderSyncPayloadV1 Payload) BuildCompleteSalesOrderOperation(
        BootstrappedSyncHarness harness,
        long branchSequence,
        Guid salesOrderId,
        string orderNo,
        string orderIdempotencyKey,
        DateTimeOffset orderCreatedAt,
        Guid orderLineId,
        Guid productId,
        Guid productUomId,
        Guid locationId,
        InventoryBatch batch,
        decimal enteredQty,
        decimal unitPriceSnapshot,
        decimal discountAmount,
        decimal taxRateSnapshot,
        decimal unitCostBase,
        decimal cashTenderedAmount,
        DateTimeOffset completedAt)
    {
        var invoiceId = Guid.NewGuid();
        var invoiceLineId = Guid.NewGuid();
        var paymentId = Guid.NewGuid();
        var saleIssueTxnId = Guid.NewGuid();
        var auditLogId = Guid.NewGuid();

        var quantityBase = Math.Round(enteredQty * 1m, 4, MidpointRounding.AwayFromZero);
        var netAmount = Math.Round(enteredQty * unitPriceSnapshot - discountAmount, 2, MidpointRounding.AwayFromZero);
        var taxAmount = Math.Round(netAmount * taxRateSnapshot, 2, MidpointRounding.AwayFromZero);
        var lineTotal = netAmount + taxAmount;
        var changeAmount = Math.Round(cashTenderedAmount - lineTotal, 2, MidpointRounding.AwayFromZero);

        var payload = new CompleteSalesOrderSyncPayloadV1(
            SalesOrder: new SyncSalesOrderFactV1(
                salesOrderId, harness.OrganizationId, harness.BranchId, harness.EmployeeId,
                orderNo, OrderChannel.POS, SalesOrderStatus.COMPLETED, "EGP", orderIdempotencyKey,
                orderCreatedAt, completedAt,
                [
                    new SyncSalesOrderLineFactV1(
                        orderLineId, productId, productUomId, enteredQty, 1m, quantityBase,
                        unitPriceSnapshot, discountAmount, taxRateSnapshot, taxAmount, lineTotal,
                        orderCreatedAt, orderCreatedAt)
                ]),
            SalesInvoice: new SyncSalesInvoiceFactV1(
                invoiceId, harness.OrganizationId, harness.BranchId, salesOrderId,
                $"INV-{branchSequence:D4}-{invoiceId.ToString("N")[..6].ToUpperInvariant()}",
                SalesInvoiceStatus.ISSUED, "EGP", netAmount, discountAmount, taxAmount, lineTotal,
                lineTotal, 0m, SalesPaymentStatus.PAID, completedAt, completedAt, completedAt,
                [
                    new SyncSalesInvoiceLineFactV1(
                        invoiceLineId, orderLineId, productId, productUomId, enteredQty, 1m, quantityBase,
                        unitPriceSnapshot, discountAmount, taxRateSnapshot, taxAmount, netAmount, lineTotal, unitCostBase)
                ]),
            SalesPayment: new SyncSalesPaymentFactV1(
                paymentId, harness.OrganizationId, harness.BranchId, invoiceId, harness.EmployeeId,
                lineTotal, cashTenderedAmount, changeAmount, PaymentMethod.CASH, $"idem-pay-{paymentId:N}",
                completedAt, "Cash"),
            SaleIssueTxn: new SyncInventoryTxnFactV1(
                saleIssueTxnId, harness.OrganizationId, harness.BranchId,
                $"SAL-{branchSequence:D4}-{saleIssueTxnId.ToString("N")[..6].ToUpperInvariant()}",
                InventoryTransactionType.SALE_ISSUE, InventoryTransactionStatus.POSTED,
                null, null, $"idem-sale-{saleIssueTxnId:N}", harness.EmployeeId,
                null, salesOrderId, null, completedAt, completedAt,
                [
                    new SyncInventoryTxnLineFactV1(
                        Guid.NewGuid(), productId, locationId, batch.BatchId, batch.BatchNumber,
                        batch.ManufacturedOn, batch.ExpiresOn, productUomId,
                        quantityBase, 1m, -quantityBase, unitCostBase, orderLineId, null)
                ]),
            Audit: new SyncAuditFactDto(
                auditLogId, harness.UserId, harness.EmployeeId, AuditActorType.USER,
                "COMPLETE", "sales", "SALES_ORDER", salesOrderId, null, $"trace-{salesOrderId:N}",
                completedAt, null, "{}"));

        var canonicalJson = SyncCanonicalJson.SerializeToCanonicalJson(payload);
        var hash = SyncCanonicalJson.ComputeSha256HexFromCanonicalJson(canonicalJson);
        var op = new SyncOperationItemRequest(
            Guid.NewGuid(),
            branchSequence,
            SyncOperationType.COMPLETE_SALES_ORDER,
            SyncPayloadVersions.SupportedPayloadVersion,
            hash,
            JsonDocument.Parse(canonicalJson).RootElement.Clone(),
            completedAt);

        return (op, payload);
    }

    private static (SyncOperationItemRequest Operation, PostInventoryAdjustmentSyncPayloadV1 Payload) BuildInventoryAdjustmentOperation(
        BootstrappedSyncHarness harness,
        long branchSequence,
        InventoryTransactionType txnType,
        Guid productId,
        Guid productUomId,
        Guid locationId,
        InventoryBatch batch,
        decimal quantityDeltaBase,
        decimal unitCostBase,
        Guid? reversesInventoryTxnId = null)
    {
        var txnId = Guid.NewGuid();
        var auditId = Guid.NewGuid();
        var payload = new PostInventoryAdjustmentSyncPayloadV1(
            InventoryTxn: new SyncInventoryTxnFactV1(
                txnId, harness.OrganizationId, harness.BranchId,
                $"ADJ-{branchSequence:D4}-{txnId.ToString("N")[..6].ToUpperInvariant()}",
                txnType, InventoryTransactionStatus.POSTED,
                "CORRECTION", "Unit test", $"idem-adj-{txnId:N}", harness.EmployeeId,
                reversesInventoryTxnId, null, null, Now, Now,
                [
                    new SyncInventoryTxnLineFactV1(
                        Guid.NewGuid(), productId, locationId, batch.BatchId, batch.BatchNumber,
                        batch.ManufacturedOn, batch.ExpiresOn, productUomId,
                        Math.Abs(quantityDeltaBase), 1m, quantityDeltaBase, unitCostBase, null, null)
                ]),
            Audit: new SyncAuditFactDto(
                auditId, harness.UserId, harness.EmployeeId, AuditActorType.USER,
                "POST", "inventory", "INVENTORY_TXN", txnId, null, $"trace-{txnId:N}",
                Now, null, "{}"));

        var canonicalJson = SyncCanonicalJson.SerializeToCanonicalJson(payload);
        var hash = SyncCanonicalJson.ComputeSha256HexFromCanonicalJson(canonicalJson);
        var op = new SyncOperationItemRequest(
            Guid.NewGuid(),
            branchSequence,
            SyncOperationType.POST_INVENTORY_ADJUSTMENT,
            SyncPayloadVersions.SupportedPayloadVersion,
            hash,
            JsonDocument.Parse(canonicalJson).RootElement.Clone(),
            Now);

        return (op, payload);
    }

    private sealed class BootstrappedSyncHarness
    {
        private readonly Dictionary<Guid, InventoryBatch> _existingBatchesById = new();
        private readonly Dictionary<Guid, SyncInbox> _inboxesByOperationId = new();
        private readonly Dictionary<long, SyncInbox> _inboxesBySequence = new();
        private readonly List<SyncInbox> _pendingInboxes = new();
        private long _cursorSequenceAtTxBegin;

        public Guid OrganizationId { get; } = Guid.NewGuid();
        public Guid BranchId { get; } = Guid.NewGuid();
        public Guid EnrollmentId { get; } = Guid.NewGuid();
        public Guid EmployeeId { get; } = Guid.NewGuid();
        public Guid UserId { get; } = Guid.NewGuid();
        public string EnrollmentToken { get; } = "valid-branch-sync-runtime-token";
        public SyncBranchCursor Cursor { get; }

        public Mock<IBranchSyncAuthenticator> Authenticator { get; } = new();
        public Mock<ISyncBranchCursorRepository> CursorRepo { get; } = new();
        public Mock<ISyncInboxRepository> InboxRepo { get; } = new();
        public Mock<IInventoryBatchRepository> BatchRepo { get; } = new();
        public Mock<IInventoryTxnRepository> InventoryTxnRepo { get; } = new();
        public Mock<IStockBalanceRepository> StockBalanceRepo { get; } = new();
        public Mock<ISyncSalesFactRepository> SalesFactRepo { get; } = new();
        public Mock<ISyncPurchasingFactRepository> PurchasingFactRepo { get; } = new();
        public Mock<IAuditLogRepository> AuditLogRepo { get; } = new();
        public Mock<IAuditLogger> AuditLogger { get; } = new();
        public Mock<IOutboxService> OutboxService { get; } = new();
        public Mock<IUnitOfWork> UnitOfWork { get; } = new();
        public Mock<IRuntimeModeProvider> RuntimeMode { get; } = new();
        public Mock<IDateTimeProvider> Clock { get; } = new();

        public SyncOperationApplier Applier { get; }
        public SyncPushService PushService { get; }

        public BootstrappedSyncHarness()
        {
            Cursor = SyncBranchCursor.CreateInitial(OrganizationId, BranchId);
            RuntimeMode.SetupGet(r => r.CurrentMode).Returns(ErpRuntimeMode.Cloud);
            Clock.SetupGet(c => c.UtcNow).Returns(Now);

            Authenticator
                .Setup(a => a.AuthenticateAsync(EnrollmentToken, OrganizationId, BranchId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(Result<AuthenticatedBranchSyncContext>.Success(
                    new AuthenticatedBranchSyncContext(OrganizationId, BranchId, EnrollmentId)));

            CursorRepo
                .Setup(r => r.GetOrCreateForUpdateAsync(OrganizationId, BranchId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(Cursor);

            BatchRepo
                .Setup(r => r.GetByIdsAsync(OrganizationId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((Guid _, IReadOnlyCollection<Guid> ids, CancellationToken _) =>
                {
                    var found = new Dictionary<Guid, InventoryBatch>();
                    foreach (var id in ids)
                    {
                        if (_existingBatchesById.TryGetValue(id, out var batch))
                        {
                            found[id] = batch;
                        }
                    }

                    return (IReadOnlyDictionary<Guid, InventoryBatch>)found;
                });

            InboxRepo
                .Setup(r => r.GetByOperationIdAsync(OrganizationId, It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((Guid _, Guid opId, CancellationToken _) =>
                    _inboxesByOperationId.TryGetValue(opId, out var inbox) ? inbox : null);

            InboxRepo
                .Setup(r => r.GetBySequenceAsync(OrganizationId, BranchId, It.IsAny<long>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((Guid _, Guid _, long seq, CancellationToken _) =>
                    _inboxesBySequence.TryGetValue(seq, out var inbox) ? inbox : null);

            InboxRepo
                .Setup(r => r.GetHeadConflictAsync(OrganizationId, BranchId, It.IsAny<long>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((Guid _, Guid _, long expectedSeq, CancellationToken _) =>
                    _inboxesBySequence.TryGetValue(expectedSeq, out var inbox) && inbox.ProcessingStatus == SyncProcessingStatus.CONFLICT
                        ? inbox
                        : null);

            InboxRepo
                .Setup(r => r.AddAsync(It.IsAny<SyncInbox>(), It.IsAny<CancellationToken>()))
                .Callback<SyncInbox, CancellationToken>((inbox, _) => _pendingInboxes.Add(inbox))
                .Returns(Task.CompletedTask);

            UnitOfWork
                .Setup(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()))
                .Callback(() =>
                {
                    _pendingInboxes.Clear();
                    _cursorSequenceAtTxBegin = Cursor.LastAppliedSequence;
                })
                .Returns(Task.CompletedTask);

            UnitOfWork
                .Setup(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()))
                .Callback(() =>
                {
                    foreach (var inbox in _pendingInboxes)
                    {
                        _inboxesByOperationId[inbox.OperationId] = inbox;
                        _inboxesBySequence[inbox.BranchSequence] = inbox;
                    }

                    _pendingInboxes.Clear();
                    _cursorSequenceAtTxBegin = Cursor.LastAppliedSequence;
                })
                .Returns(Task.CompletedTask);

            UnitOfWork
                .Setup(u => u.RollbackTransactionAsync(It.IsAny<CancellationToken>()))
                .Callback(() =>
                {
                    _pendingInboxes.Clear();
                    typeof(SyncBranchCursor)
                        .GetProperty(nameof(SyncBranchCursor.LastAppliedSequence))!
                        .SetValue(Cursor, _cursorSequenceAtTxBegin);
                })
                .Returns(Task.CompletedTask);

            Applier = new SyncOperationApplier(
                BatchRepo.Object,
                InventoryTxnRepo.Object,
                StockBalanceRepo.Object,
                SalesFactRepo.Object,
                AuditLogRepo.Object,
                OutboxService.Object,
                UnitOfWork.Object,
                PurchasingFactRepo.Object);

            PushService = new SyncPushService(
                Authenticator.Object,
                CursorRepo.Object,
                InboxRepo.Object,
                Applier,
                AuditLogger.Object,
                UnitOfWork.Object,
                RuntimeMode.Object,
                Clock.Object);
        }

        public void SeedExistingBatches(params InventoryBatch[] batches)
        {
            foreach (var batch in batches)
            {
                _existingBatchesById[batch.BatchId] = batch;
            }
        }
    }
}

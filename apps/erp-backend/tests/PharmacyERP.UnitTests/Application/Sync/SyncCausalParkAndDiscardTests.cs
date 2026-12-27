using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using PharmacyERP.Application.Features.Identity.DTOs;
using PharmacyERP.Application.Features.Integration.Interfaces;
using PharmacyERP.Application.Features.Sync.Services.Implementations;
using PharmacyERP.Application.Features.Sync.Services.Interfaces;
using PharmacyERP.Infrastructure.BackgroundServices.Sync;
using PharmacyERP.Infrastructure.Persistence.Repositories.Integration;
using PharmacyERP.Infrastructure.Services.Context;

namespace PharmacyERP.UnitTests.Application.Sync;

/// <summary>
/// Focused unit tests for Pillar 2 (Admin Discard &amp; Queue-Head FAILED fixes) and Pillar 3
/// (<see cref="SyncDependencyExtractor"/> for all 7 op types, causal Park-and-Bypass,
/// transitive <c>DEPENDENCY_PARKED</c>, opaque fail-closed safety, out-of-order retry guard,
/// failed retry restoring <c>PARKED</c>, authoritative <c>/operations/status</c> reconciliation,
/// <c>ResetAsync</c> blocking on parked rows, and <c>SyncOutbox.MarkSynced</c> clearing <c>ParkedAt</c>).
/// </summary>
public sealed class SyncCausalParkAndDiscardTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 26, 14, 0, 0, TimeSpan.Zero);
    private static readonly Address DefaultAddress = new("20 Park St", null, "Cairo", "Cairo", "11511", "EG");

    [Fact]
    public void SyncDependencyExtractor_ExtractsExactKeysForAll7OperationTypes_AndMarksCorruptPayloadsOpaque()
    {
        var salesOrderId = Guid.NewGuid();
        var invoiceId = Guid.NewGuid();
        var txnId = Guid.NewGuid();
        var reversedTxnId = Guid.NewGuid();
        var loc1 = Guid.NewGuid();
        var loc2 = Guid.NewGuid();
        var batch1 = Guid.NewGuid();
        var batch2 = Guid.NewGuid();
        var returnId = Guid.NewGuid();
        var poId = Guid.NewGuid();
        var poLine1 = Guid.NewGuid();
        var vendorReturnId = Guid.NewGuid();
        var scrapTxnId = Guid.NewGuid();

        // 1. COMPLETE_SALES_ORDER
        var completeSaleJson = $$"""
        {
          "sales_order": { "sales_order_id": "{{salesOrderId:D}}" },
          "sales_invoice": { "invoice_id": "{{invoiceId:D}}" },
          "sales_payment": { "payment_id": "{{Guid.NewGuid():D}}" },
          "sale_issue_txn": {
            "inventory_txn_id": "{{txnId:D}}",
            "lines": [{ "location_id": "{{loc1:D}}", "batch_id": "{{batch1:D}}" }]
          }
        }
        """;
        var saleFootprint = SyncDependencyExtractor.Extract(completeSaleJson, SyncOperationType.COMPLETE_SALES_ORDER);
        Assert.False(saleFootprint.IsDependencyOpaque);
        Assert.Contains($"sales_order:{salesOrderId:D}", saleFootprint.DependencyKeys);
        Assert.Contains($"sales_invoice:{invoiceId:D}", saleFootprint.DependencyKeys);
        Assert.Contains($"inventory_txn:{txnId:D}", saleFootprint.DependencyKeys);
        Assert.Contains($"stock_balance:{loc1:D}:{batch1:D}", saleFootprint.DependencyKeys);
        Assert.Contains($"batch:{batch1:D}", saleFootprint.DependencyKeys);

        // 2. POST_SALES_RETURN (with destination_location_id + optional scrap_out_txn)
        var postReturnJson = $$"""
        {
          "sales_return": {
            "return_id": "{{returnId:D}}",
            "invoice_id": "{{invoiceId:D}}",
            "lines": [{ "destination_location_id": "{{loc2:D}}", "batch_id": "{{batch1:D}}" }]
          },
          "return_stock_txn": {
            "inventory_txn_id": "{{txnId:D}}",
            "lines": [{ "location_id": "{{loc1:D}}", "batch_id": "{{batch1:D}}" }]
          },
          "scrap_out_txn": {
            "inventory_txn_id": "{{scrapTxnId:D}}",
            "lines": [{ "location_id": "{{loc2:D}}", "batch_id": "{{batch2:D}}" }]
          }
        }
        """;
        var returnFootprint = SyncDependencyExtractor.Extract(postReturnJson, SyncOperationType.POST_SALES_RETURN);
        Assert.False(returnFootprint.IsDependencyOpaque);
        Assert.Contains($"sales_return:{returnId:D}", returnFootprint.DependencyKeys);
        Assert.Contains($"sales_invoice:{invoiceId:D}", returnFootprint.DependencyKeys);
        Assert.Contains($"inventory_txn:{txnId:D}", returnFootprint.DependencyKeys);
        Assert.Contains($"inventory_txn:{scrapTxnId:D}", returnFootprint.DependencyKeys);
        Assert.Contains($"stock_balance:{loc2:D}:{batch1:D}", returnFootprint.DependencyKeys);
        Assert.Contains($"stock_balance:{loc2:D}:{batch2:D}", returnFootprint.DependencyKeys);

        // 3. SETTLE_SALES_RETURN_REFUND
        var settleRefundJson = $$"""
        {
          "sales_return_id": "{{returnId:D}}",
          "invoice_id": "{{invoiceId:D}}",
          "sales_refund": { "refund_id": "{{Guid.NewGuid():D}}" }
        }
        """;
        var refundFootprint = SyncDependencyExtractor.Extract(settleRefundJson, SyncOperationType.SETTLE_SALES_RETURN_REFUND);
        Assert.False(refundFootprint.IsDependencyOpaque);
        Assert.Equal(
            new[] { $"sales_invoice:{invoiceId:D}", $"sales_return:{returnId:D}" }.OrderBy(x => x, StringComparer.Ordinal),
            refundFootprint.DependencyKeys);

        // 4. POST_INVENTORY_ADJUSTMENT (including reverses_inventory_txn_id)
        var adjustmentJson = $$"""
        {
          "inventory_txn": {
            "inventory_txn_id": "{{txnId:D}}",
            "reverses_inventory_txn_id": "{{reversedTxnId:D}}",
            "lines": [{ "location_id": "{{loc1:D}}", "batch_id": "{{batch1:D}}" }]
          }
        }
        """;
        var adjFootprint = SyncDependencyExtractor.Extract(adjustmentJson, SyncOperationType.POST_INVENTORY_ADJUSTMENT);
        Assert.False(adjFootprint.IsDependencyOpaque);
        Assert.Contains($"inventory_txn:{txnId:D}", adjFootprint.DependencyKeys);
        Assert.Contains($"inventory_txn:{reversedTxnId:D}", adjFootprint.DependencyKeys);
        Assert.Contains($"stock_balance:{loc1:D}:{batch1:D}", adjFootprint.DependencyKeys);

        // 5a. RECEIVE_PURCHASE_ORDER — 100%-rejected receipt (purchase_receipt_txn == null, location_id == null) -> valid & non-opaque!
        var rejectedPoReceiveJson = $$"""
        {
          "purchase_order_id": "{{poId:D}}",
          "received_on": "2026-12-26",
          "resulting_status": "PARTIALLY_RECEIVED",
          "line_deltas": [{ "po_line_id": "{{poLine1:D}}", "location_id": null }],
          "purchase_receipt_txn": null
        }
        """;
        var rejectedPoFootprint = SyncDependencyExtractor.Extract(rejectedPoReceiveJson, SyncOperationType.RECEIVE_PURCHASE_ORDER);
        Assert.False(rejectedPoFootprint.IsDependencyOpaque);
        Assert.Contains($"purchase_order:{poId:D}", rejectedPoFootprint.DependencyKeys);
        Assert.Contains($"po_line:{poLine1:D}", rejectedPoFootprint.DependencyKeys);

        // 6. CANCEL_REMAINING_PURCHASE_ORDER
        var cancelPoJson = $$"""
        {
          "purchase_order_id": "{{poId:D}}",
          "closed_at": "2026-12-26T14:00:00Z",
          "reason_code": "SHORT_SHIPPED",
          "line_deltas": [{ "po_line_id": "{{poLine1:D}}", "cancelled_qty_delta_base": 5 }]
        }
        """;
        var cancelPoFootprint = SyncDependencyExtractor.Extract(cancelPoJson, SyncOperationType.CANCEL_REMAINING_PURCHASE_ORDER);
        Assert.False(cancelPoFootprint.IsDependencyOpaque);
        Assert.Contains($"purchase_order:{poId:D}", cancelPoFootprint.DependencyKeys);
        Assert.Contains($"po_line:{poLine1:D}", cancelPoFootprint.DependencyKeys);

        // 7. POST_VENDOR_RETURN (no purchase_order_id — links to PO via po_line:{id})
        var vendorReturnJson = $$"""
        {
          "vendor_return": {
            "vendor_return_id": "{{vendorReturnId:D}}",
            "lines": [{ "purchase_order_line_id": "{{poLine1:D}}", "location_id": "{{loc1:D}}", "batch_id": "{{batch1:D}}" }]
          },
          "vendor_return_out_txn": {
            "inventory_txn_id": "{{txnId:D}}",
            "lines": [{ "location_id": "{{loc1:D}}", "batch_id": "{{batch1:D}}" }]
          }
        }
        """;
        var vrFootprint = SyncDependencyExtractor.Extract(vendorReturnJson, SyncOperationType.POST_VENDOR_RETURN);
        Assert.False(vrFootprint.IsDependencyOpaque);
        Assert.Contains($"vendor_return:{vendorReturnId:D}", vrFootprint.DependencyKeys);
        Assert.Contains($"po_line:{poLine1:D}", vrFootprint.DependencyKeys);
        Assert.Contains($"inventory_txn:{txnId:D}", vrFootprint.DependencyKeys);
        Assert.True(SyncDependencyExtractor.Overlaps(vrFootprint.DependencyKeys, vrFootprint.IsDependencyOpaque, rejectedPoFootprint.DependencyKeys, rejectedPoFootprint.IsDependencyOpaque));

        // 8. Partial-corrupt payload (missing required sale_issue_txn.lines[]) -> MUST fail closed as opaque!
        var partialCorruptJson = $$"""
        {
          "sales_order": { "sales_order_id": "{{salesOrderId:D}}" },
          "sales_invoice": { "invoice_id": "{{invoiceId:D}}" },
          "sales_payment": { "payment_id": "{{Guid.NewGuid():D}}" },
          "sale_issue_txn": { "inventory_txn_id": "{{txnId:D}}", "lines": [] }
        }
        """;
        var corruptFootprint = SyncDependencyExtractor.Extract(partialCorruptJson, SyncOperationType.COMPLETE_SALES_ORDER);
        Assert.True(corruptFootprint.IsDependencyOpaque);
        Assert.Empty(corruptFootprint.DependencyKeys);
    }

    [Fact]
    public async Task AdminDiscard_SucceedsForConflictFailedAndParked_WithCorrectCursorSemantics_AndGetHeadConflictCatchesFailed()
    {
        var orgId = Guid.NewGuid();
        var branchId = Guid.NewGuid();
        var actorUserId = Guid.NewGuid();

        var dbOptions = new DbContextOptionsBuilder<PharmacyDbContext>()
            .UseInMemoryDatabase($"discard_gaps_{Guid.NewGuid():N}")
            .Options;
        var tenantContext = new TenantContext();
        tenantContext.SetTenant(orgId);
        await using var dbContext = new PharmacyDbContext(dbOptions, tenantContext);

        var cursor = SyncBranchCursor.CreateInitial(orgId, branchId);
        dbContext.SyncBranchCursors.Add(cursor);

        var op1Failed = CreateInbox(orgId, branchId, 1, BuildAdjustmentPayload(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()), FixedNow.AddHours(-2));
        op1Failed.MarkFailed();

        var op2Conflict = CreateInbox(orgId, branchId, 2, BuildAdjustmentPayload(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()), FixedNow.AddHours(-1));
        op2Conflict.MarkConflict();

        var op3Parked = CreateInbox(orgId, branchId, 3, BuildAdjustmentPayload(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()), FixedNow.AddMinutes(-45));
        op3Parked.MarkConflict();

        dbContext.SyncInboxes.AddRange(op1Failed, op2Conflict, op3Parked);
        await dbContext.SaveChangesAsync();

        var inboxRepo = new SyncInboxRepository(dbContext);
        var cursorRepo = new SyncBranchCursorRepository(dbContext);
        var reconRepo = new SyncConflictReconciliationRepository(dbContext);

        // Verify GetHeadConflictAsync catches FAILED at head (seq 1).
        var headBlocker = await inboxRepo.GetHeadConflictAsync(orgId, branchId, expectedSequence: 1);
        Assert.NotNull(headBlocker);
        Assert.Equal(op1Failed.OperationId, headBlocker!.OperationId);

        var uowMock = new Mock<IUnitOfWork>();
        uowMock.Setup(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()))
            .Returns(async (CancellationToken ct) => await dbContext.SaveChangesAsync(ct));

        var adminUser = CreateSyncAdminUser(orgId, branchId, actorUserId);
        var runtimeMock = new Mock<IRuntimeModeProvider>();
        runtimeMock.SetupGet(r => r.CurrentMode).Returns(ErpRuntimeMode.Cloud);
        var clockMock = new Mock<IDateTimeProvider>();
        clockMock.SetupGet(c => c.UtcNow).Returns(FixedNow);

        var adminService = new SyncConflictAdminService(
            inboxRepo,
            cursorRepo,
            reconRepo,
            Mock.Of<IBranchRepository>(),
            Mock.Of<IAuditLogRepository>(),
            Mock.Of<IAuditLogger>(),
            uowMock.Object,
            tenantContext,
            adminUser.Object,
            runtimeMock.Object,
            clockMock.Object);

        // 1. Discard FAILED at seq 1 -> succeeds, preserves ResultCode = FAILED, advances cursor 0 -> 1.
        var discardFailed = await adminService.DiscardOperationAsync(
            op1Failed.OperationId,
            new DiscardSyncOperationRequest("CORRUPT_PAYLOAD", "Discarding failed op at head"));
        Assert.True(discardFailed.IsSuccess);
        Assert.Equal(SyncProcessingStatus.DISCARDED, discardFailed.Value!.ProcessingStatus);
        Assert.Equal(SyncResultCode.FAILED, discardFailed.Value.ResultCode);
        Assert.Equal(1, discardFailed.Value.NewLastAppliedSequence);

        // 2. Discard CONFLICT at seq 2 -> succeeds, preserves ResultCode = CONFLICT, advances cursor 1 -> 2.
        var discardConflict = await adminService.DiscardOperationAsync(
            op2Conflict.OperationId,
            new DiscardSyncOperationRequest("DUPLICATE", "Discarding conflict op at head"));
        Assert.True(discardConflict.IsSuccess);
        Assert.Equal(SyncProcessingStatus.DISCARDED, discardConflict.Value!.ProcessingStatus);
        Assert.Equal(SyncResultCode.CONFLICT, discardConflict.Value.ResultCode);
        Assert.Equal(2, discardConflict.Value.NewLastAppliedSequence);

        // 3. Manually park seq 3 -> advances cursor 2 -> 3, creates ZERO reconciliation row!
        var parkResult = await adminService.ParkOperationAsync(
            op3Parked.OperationId,
            new ParkSyncOperationRequest("Parking for investigation"));
        Assert.True(parkResult.IsSuccess);
        Assert.Equal(SyncProcessingStatus.PARKED, parkResult.Value!.ProcessingStatus);
        Assert.Equal(SyncResultCode.CONFLICT, parkResult.Value.ResultCode);
        Assert.Equal(3, parkResult.Value.NewLastAppliedSequence);
        Assert.Equal(2, await dbContext.SyncConflictReconciliations.CountAsync()); // Only the 2 discards!

        // 4. Advance cursor further (simulating seq 4 applied), then discard PARKED seq 3 -> MUST NOT advance cursor!
        cursor.AdvanceAppliedSequence(4);
        await dbContext.SaveChangesAsync();

        var discardParked = await adminService.DiscardOperationAsync(
            op3Parked.OperationId,
            new DiscardSyncOperationRequest("OBSOLETE", "Discarding parked operation"));
        Assert.True(discardParked.IsSuccess);
        Assert.Equal(SyncProcessingStatus.DISCARDED, discardParked.Value!.ProcessingStatus);
        Assert.Equal(SyncResultCode.CONFLICT, discardParked.Value.ResultCode);
        Assert.Equal(4, discardParked.Value.NewLastAppliedSequence); // Unchanged!
        Assert.Equal(3, await dbContext.SyncConflictReconciliations.CountAsync());
    }

    [Fact]
    public async Task CausalParkAndBypass_DisjointSucceedsInSameBatch_DependentBlockedTransitively_AndOpaqueNeverAutoParks()
    {
        var orgId = Guid.NewGuid();
        var branchId = Guid.NewGuid();
        var locA = Guid.NewGuid();
        var batchA = Guid.NewGuid();
        var locB = Guid.NewGuid();
        var batchB = Guid.NewGuid();

        var dbOptions = new DbContextOptionsBuilder<PharmacyDbContext>()
            .UseInMemoryDatabase($"causal_bypass_{Guid.NewGuid():N}")
            .Options;
        var tenantContext = new TenantContext();
        tenantContext.SetTenant(orgId);
        await using var dbContext = new PharmacyDbContext(dbOptions, tenantContext);

        // Seed seq 1 as an aged (45m old) non-opaque CONFLICT touching (locA, batchA).
        var payload1 = BuildAdjustmentPayload(Guid.NewGuid(), locA, batchA);
        var hash1 = SyncCanonicalJson.ComputeSha256HexFromJson(payload1);
        var inbox1 = CreateInbox(orgId, branchId, 1, payload1, FixedNow.AddMinutes(-45));
        var fp1 = SyncDependencyExtractor.Extract(payload1, SyncOperationType.POST_INVENTORY_ADJUSTMENT);
        inbox1.SetDependencyFootprint(fp1.DependencyKeys, fp1.IsDependencyOpaque);
        inbox1.MarkConflict();
        dbContext.SyncInboxes.Add(inbox1);
        await dbContext.SaveChangesAsync();

        var inboxRepo = new SyncInboxRepository(dbContext);
        var cursorRepo = new SyncBranchCursorRepository(dbContext);
        var uowMock = new Mock<IUnitOfWork>();
        uowMock.Setup(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()))
            .Returns(async (CancellationToken ct) => await dbContext.SaveChangesAsync(ct));

        var authMock = new Mock<IBranchSyncAuthenticator>();
        authMock.Setup(a => a.AuthenticateAsync("token", orgId, branchId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<AuthenticatedBranchSyncContext>.Success(new AuthenticatedBranchSyncContext(orgId, branchId, Guid.NewGuid())));

        var applierMock = new Mock<ISyncOperationApplier>();
        applierMock.Setup(a => a.ApplyExactFactAsync(
                orgId, branchId, It.IsAny<Guid>(), 1, It.IsAny<string>(), It.IsAny<string>(), It.IsAny<SyncOperationType?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(SyncOperationApplyResult.Applied(SyncOperationType.POST_INVENTORY_ADJUSTMENT));

        var runtimeMock = new Mock<IRuntimeModeProvider>();
        runtimeMock.SetupGet(r => r.CurrentMode).Returns(ErpRuntimeMode.Cloud);
        var clockMock = new Mock<IDateTimeProvider>();
        clockMock.SetupGet(c => c.UtcNow).Returns(FixedNow);

        var pushService = new SyncPushService(
            authMock.Object,
            cursorRepo,
            inboxRepo,
            applierMock.Object,
            Mock.Of<IAuditLogger>(),
            uowMock.Object,
            runtimeMock.Object,
            clockMock.Object,
            new SyncConflictOptions { AutoParkEnabled = true, AutoParkAfter = TimeSpan.FromMinutes(30) });

        // Push batch [seq 1 (aged CONFLICT on locA/batchA), seq 2 (disjoint on locB/batchB), seq 3 (dependent on locA/batchA)].
        var op2Id = Guid.NewGuid();
        var payload2 = BuildAdjustmentPayload(Guid.NewGuid(), locB, batchB);
        var op3Id = Guid.NewGuid();
        var payload3 = BuildAdjustmentPayload(Guid.NewGuid(), locA, batchA);

        var batchResult = await pushService.ProcessBatchAsync("token", new SyncOperationBatchRequest(
            orgId,
            branchId,
            [
                MakeOpRequest(inbox1.OperationId, 1, SyncOperationType.POST_INVENTORY_ADJUSTMENT, payload1, hash1),
                MakeOpRequest(op2Id, 2, SyncOperationType.POST_INVENTORY_ADJUSTMENT, payload2, SyncCanonicalJson.ComputeSha256HexFromJson(payload2)),
                MakeOpRequest(op3Id, 3, SyncOperationType.POST_INVENTORY_ADJUSTMENT, payload3, SyncCanonicalJson.ComputeSha256HexFromJson(payload3))
            ]));

        Assert.True(batchResult.IsSuccess);
        var results = batchResult.Value!.Results;
        Assert.Equal(3, results.Count);

        // Seq 1: lazily auto-parked, zero reconciliation row created!
        Assert.Equal(SyncDeliveryOutcome.PARKED, results[0].Status);
        Assert.Equal(0, await dbContext.SyncConflictReconciliations.CountAsync());
        Assert.Equal(SyncResultCode.CONFLICT, inbox1.ResultCode);

        // Seq 2: disjoint operation SUCCEEDED in the SAME batch!
        Assert.Equal(SyncDeliveryOutcome.APPLIED, results[1].Status);

        // Seq 3: causally overlapping operation BLOCKED with DEPENDENCY_PARKED AND persisted with its own footprint!
        Assert.Equal(SyncDeliveryOutcome.CONFLICT, results[2].Status);
        Assert.Equal("DEPENDENCY_PARKED", results[2].ConflictCode);
        var inbox3 = await dbContext.SyncInboxes.SingleAsync(i => i.OperationId == op3Id);
        Assert.False(inbox3.IsDependencyOpaque);
        Assert.Contains($"stock_balance:{locA:D}:{batchA:D}", inbox3.DependencyKeys);

        // Verify opaque conflict NEVER auto-parks!
        var opaqueBranchId = Guid.NewGuid();
        var opaquePayload = """{"unrecognized_shape":true}""";
        var opaqueHash = SyncCanonicalJson.ComputeSha256HexFromJson(opaquePayload);
        var opaqueInbox = CreateInbox(orgId, opaqueBranchId, 1, opaquePayload, FixedNow.AddHours(-5));
        opaqueInbox.SetDependencyFootprint(Array.Empty<string>(), isDependencyOpaque: true);
        opaqueInbox.MarkConflict();
        dbContext.SyncInboxes.Add(opaqueInbox);
        await dbContext.SaveChangesAsync();

        authMock.Setup(a => a.AuthenticateAsync("token-opaque", orgId, opaqueBranchId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<AuthenticatedBranchSyncContext>.Success(new AuthenticatedBranchSyncContext(orgId, opaqueBranchId, Guid.NewGuid())));

        var opaqueBatch = await pushService.ProcessBatchAsync("token-opaque", new SyncOperationBatchRequest(
            orgId,
            opaqueBranchId,
            [MakeOpRequest(opaqueInbox.OperationId, 1, SyncOperationType.POST_INVENTORY_ADJUSTMENT, opaquePayload, opaqueHash)]));

        Assert.True(opaqueBatch.IsSuccess);
        Assert.Equal(SyncDeliveryOutcome.CONFLICT, Assert.Single(opaqueBatch.Value!.Results).Status);
        Assert.Equal(SyncProcessingStatus.CONFLICT, opaqueInbox.ProcessingStatus);
    }

    [Fact]
    public async Task SyncRetryService_OnParked_BlocksOutOfOrderOverlap_AndFailedRetryRestoresParked()
    {
        var orgId = Guid.NewGuid();
        var branchId = Guid.NewGuid();
        var locA = Guid.NewGuid();
        var batchA = Guid.NewGuid();

        var dbOptions = new DbContextOptionsBuilder<PharmacyDbContext>()
            .UseInMemoryDatabase($"retry_parked_{Guid.NewGuid():N}")
            .Options;
        var tenantContext = new TenantContext();
        tenantContext.SetTenant(orgId);
        await using var dbContext = new PharmacyDbContext(dbOptions, tenantContext);

        var cursor = SyncBranchCursor.CreateInitial(orgId, branchId);
        cursor.AdvanceAppliedSequence(1);
        cursor.AdvanceAppliedSequence(2);
        dbContext.SyncBranchCursors.Add(cursor);

        var payload1 = BuildAdjustmentPayload(Guid.NewGuid(), locA, batchA);
        var payload2 = BuildAdjustmentPayload(Guid.NewGuid(), locA, batchA);

        var parked1 = CreateInbox(orgId, branchId, 1, payload1, FixedNow.AddHours(-2));
        parked1.MarkConflict();
        var fp1 = SyncDependencyExtractor.Extract(payload1, SyncOperationType.POST_INVENTORY_ADJUSTMENT);
        parked1.ParkAfterConflict(FixedNow.AddHours(-1), autoParked: true, fp1.DependencyKeys, isDependencyOpaque: false);

        var parked2 = CreateInbox(orgId, branchId, 2, payload2, FixedNow.AddMinutes(-90));
        parked2.MarkConflict();
        var fp2 = SyncDependencyExtractor.Extract(payload2, SyncOperationType.POST_INVENTORY_ADJUSTMENT);
        parked2.ParkAfterConflict(FixedNow.AddMinutes(-30), autoParked: true, fp2.DependencyKeys, isDependencyOpaque: false);

        dbContext.SyncInboxes.AddRange(parked1, parked2);
        await dbContext.SaveChangesAsync();

        var inboxRepo = new SyncInboxRepository(dbContext);
        var cursorRepo = new SyncBranchCursorRepository(dbContext);
        var applierMock = new Mock<ISyncOperationApplier>();
        applierMock.Setup(a => a.ApplyExactFactAsync(
                orgId, branchId, parked1.OperationId, 1, parked1.PayloadHash, parked1.Payload, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(SyncOperationApplyResult.Conflict("OUT_OF_STOCK", "Still out of stock.", SyncOperationType.POST_INVENTORY_ADJUSTMENT));

        var uowMock = new Mock<IUnitOfWork>();
        uowMock.Setup(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()))
            .Returns(async (CancellationToken ct) => await dbContext.SaveChangesAsync(ct));

        var adminUser = CreateSyncAdminUser(orgId, branchId, Guid.NewGuid());
        var runtimeMock = new Mock<IRuntimeModeProvider>();
        runtimeMock.SetupGet(r => r.CurrentMode).Returns(ErpRuntimeMode.Cloud);

        var retryService = new SyncRetryService(
            inboxRepo, cursorRepo, applierMock.Object, Mock.Of<IAuditLogger>(),
            uowMock.Object, tenantContext, adminUser.Object, runtimeMock.Object);

        // 1. Out-of-order retry on later overlapping PARKED seq 2 -> rejected 409 INVALID_STATE_TRANSITION!
        var outOfOrder = await retryService.RetryOperationAsync(parked2.OperationId, new RetrySyncOperationRequest("Attempt out-of-order retry"));
        Assert.False(outOfOrder.IsSuccess);
        Assert.Equal(ErrorCode.INVALID_STATE_TRANSITION, outOfOrder.ErrorCode);

        // 2. Failed retry on PARKED seq 1 -> restores PARKED (NOT CONFLICT), preserves ParkedAt & ResultCode!
        var failedRetry = await retryService.RetryOperationAsync(parked1.OperationId, new RetrySyncOperationRequest("Retry before replenishment"));
        Assert.True(failedRetry.IsSuccess);
        Assert.Equal(SyncDeliveryOutcome.PARKED, failedRetry.Value!.Status);
        Assert.Equal(SyncProcessingStatus.PARKED, parked1.ProcessingStatus);
        Assert.Equal(FixedNow.AddHours(-1), parked1.ParkedAt);
        Assert.True(parked1.AutoParked);
        Assert.Equal(SyncResultCode.CONFLICT, parked1.ResultCode);

        // 3. Successful retry on PARKED seq 1 -> APPLIED without advancing cursor (stays 2)!
        applierMock.Setup(a => a.ApplyExactFactAsync(
                orgId, branchId, parked1.OperationId, 1, parked1.PayloadHash, parked1.Payload, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(SyncOperationApplyResult.Applied(SyncOperationType.POST_INVENTORY_ADJUSTMENT));

        var successRetry = await retryService.RetryOperationAsync(parked1.OperationId, new RetrySyncOperationRequest("Replenished stock"));
        Assert.True(successRetry.IsSuccess);
        Assert.Equal(SyncDeliveryOutcome.APPLIED, successRetry.Value!.Status);
        Assert.Equal(SyncProcessingStatus.APPLIED, parked1.ProcessingStatus);
        Assert.Equal(SyncResultCode.CONFLICT, parked1.ResultCode);
        Assert.Equal(2, cursor.LastAppliedSequence);
    }

    [Fact]
    public async Task OutboxMarkSyncedClearsParkedAt_ReconcileNeverMarksParkedSynced_AndResetBlocksOnParked()
    {
        var orgId = Guid.NewGuid();
        var branchId = Guid.NewGuid();
        var op1Id = Guid.NewGuid();
        var op2Id = Guid.NewGuid();

        // 1. SyncOutbox domain invariants: MarkParked is idempotent & does not increment RetryCount; MarkSynced clears ParkedAt.
        var outboxDomain = SyncOutbox.Create(op1Id, orgId, branchId, SyncOperationType.POST_INVENTORY_ADJUSTMENT, Guid.NewGuid(), 1, 1, new string('c', 64), "{}", FixedNow);
        outboxDomain.MarkParked(FixedNow.AddMinutes(1), "PARKED: conflict");
        outboxDomain.MarkParked(FixedNow.AddMinutes(5), "PARKED: still waiting");
        Assert.Equal(FixedNow.AddMinutes(1), outboxDomain.ParkedAt);
        Assert.Equal(0, outboxDomain.RetryCount);

        outboxDomain.MarkSynced(FixedNow.AddMinutes(10));
        Assert.Equal(FixedNow.AddMinutes(10), outboxDomain.SyncedAt);
        Assert.Null(outboxDomain.ParkedAt);
        Assert.Null(outboxDomain.LastError);

        // 2. Reconcile via bootstrap sequence uses GET /api/v1/sync/operations/status and NEVER marks PARKED row synced!
        var dbName = $"reconcile_parked_{Guid.NewGuid():N}";
        var services = new ServiceCollection();
        services.AddScoped<ITenantContext, TenantContext>();
        services.AddDbContext<PharmacyDbContext>(o => o.UseInMemoryDatabase(dbName));
        services.AddScoped<IUnitOfWork>(sp =>
        {
            var db = sp.GetRequiredService<PharmacyDbContext>();
            var uow = new Mock<IUnitOfWork>();
            uow.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>())).Returns((CancellationToken ct) => db.SaveChangesAsync(ct));
            uow.Setup(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>())).Returns(async (CancellationToken ct) => await db.SaveChangesAsync(ct));
            return uow.Object;
        });
        services.AddScoped<ISyncOutboxRepository, SyncOutboxRepository>();
        services.AddScoped<ISyncBranchCursorRepository, SyncBranchCursorRepository>();

        var cloudClientMock = new Mock<ICloudSyncHttpClient>();
        var orgDto = new OrganizationBootstrapDto(orgId, "ORG", "Org", "EGP", "Africa/Cairo", AddressDto.From(DefaultAddress), true, FixedNow);
        var branchDto = new BranchBootstrapDto(branchId, orgId, "BR-1", "Branch 1", AddressDto.From(DefaultAddress), true, FixedNow);
        var bootstrapResponse = new SyncBootstrapResponse(
            orgId, branchId, orgDto, branchDto,
            Array.Empty<BootstrapEmployeeDto>(), Array.Empty<BootstrapUserAccountDto>(), Array.Empty<BootstrapUserBranchAccessDto>(),
            Array.Empty<BootstrapCategoryDto>(), Array.Empty<BootstrapProductDto>(), Array.Empty<BootstrapProductUomDto>(),
            Array.Empty<BootstrapReorderRuleDto>(), Array.Empty<BootstrapLocationDto>(),
            new SyncBootstrapCursorDto(2, 2, string.Empty, "cursor-hw"));

        cloudClientMock
            .Setup(c => c.GetBootstrapAsync(branchId, It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(CloudSyncHttpResult<SyncBootstrapResponse>.Success(bootstrapResponse));
        cloudClientMock
            .Setup(c => c.GetOperationsStatusAsync(branchId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(CloudSyncHttpResult<SyncOperationsStatusResponse>.Success(
                new SyncOperationsStatusResponse(orgId, branchId,
                [
                    new SyncOperationStatusItemDto(op1Id, 1, SyncOperationStatusLookupOutcome.PARKED),
                    new SyncOperationStatusItemDto(op2Id, 2, SyncOperationStatusLookupOutcome.APPLIED)
                ])));
        cloudClientMock
            .Setup(c => c.GetChangesAsync(branchId, It.IsAny<string?>(), It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(CloudSyncHttpResult<SyncChangesResponse>.Success(
                new SyncChangesResponse(orgId, branchId, "cursor-hw", false, Array.Empty<SyncChangeItemDto>())));

        services.AddScoped(_ => cloudClientMock.Object);
        services.AddScoped(_ =>
        {
            var applier = new Mock<IBranchSyncApplier>();
            applier.Setup(a => a.ApplyChangePageAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<SyncChangesResponse>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new BranchChangeApplyResult(0, string.Empty, false, null));
            return applier.Object;
        });

        await using var provider = services.BuildServiceProvider();
        using (var seedScope = provider.CreateScope())
        {
            var tenant = seedScope.ServiceProvider.GetRequiredService<ITenantContext>();
            tenant.SetTenant(orgId);
            var db = seedScope.ServiceProvider.GetRequiredService<PharmacyDbContext>();
            // Seed outbox entries seq 1 & seq 2 locally (NO Branch row yet so RunSyncCycle triggers bootstrap + sequence reconcile!).
            db.SyncOutboxes.Add(SyncOutbox.Create(op1Id, orgId, branchId, SyncOperationType.POST_INVENTORY_ADJUSTMENT, Guid.NewGuid(), 1, 1, new string('d', 64), "{}", FixedNow));
            db.SyncOutboxes.Add(SyncOutbox.Create(op2Id, orgId, branchId, SyncOperationType.POST_INVENTORY_ADJUSTMENT, Guid.NewGuid(), 2, 1, new string('e', 64), "{}", FixedNow));
            await db.SaveChangesAsync();
        }

        var runtimeMock = new Mock<IRuntimeModeProvider>();
        runtimeMock.SetupGet(r => r.CurrentMode).Returns(ErpRuntimeMode.BranchLocal);
        runtimeMock.SetupGet(r => r.IsEnrolled).Returns(true);
        runtimeMock.SetupGet(r => r.EnrolledOrganizationId).Returns(orgId);
        runtimeMock.SetupGet(r => r.EnrolledBranchId).Returns(branchId);

        var clockMock = new Mock<IDateTimeProvider>();
        clockMock.SetupGet(c => c.UtcNow).Returns(FixedNow);

        var worker = new BranchSyncBackgroundWorker(
            provider.GetRequiredService<IServiceScopeFactory>(),
            runtimeMock.Object,
            Options.Create(new BranchSyncWorkerOptions { CloudBaseUrl = "https://cloud.test", EnrollmentToken = "static-tok" }),
            clockMock.Object,
            Mock.Of<ILogger<BranchSyncBackgroundWorker>>());

        await worker.RunSyncCycleAsync();

        // Seq 1 MUST be marked PARKED (SyncedAt == null, ParkedAt != null); Seq 2 MUST be marked SyncedAt != null!
        using (var verifyScope = provider.CreateScope())
        {
            var db = verifyScope.ServiceProvider.GetRequiredService<PharmacyDbContext>();
            var row1 = await db.SyncOutboxes.IgnoreQueryFilters().SingleAsync(o => o.OperationId == op1Id);
            var row2 = await db.SyncOutboxes.IgnoreQueryFilters().SingleAsync(o => o.OperationId == op2Id);
            Assert.Null(row1.SyncedAt);
            Assert.NotNull(row1.ParkedAt);
            Assert.NotNull(row2.SyncedAt);
            Assert.Null(row2.ParkedAt);

            // 3. ResetAsync MUST block with 409 CONFLICT mentioning parked operations when parked_outbox_count > 0!
            var tenant = verifyScope.ServiceProvider.GetRequiredService<ITenantContext>();
            tenant.SetTenant(orgId);
            var adminUser = CreateSyncAdminUser(orgId, branchId, Guid.NewGuid());
            var runnerMock = new Mock<IBranchSyncCycleRunner>();
            runnerMock.Setup(r => r.ExecuteWithLifecycleLockAsync(
                    It.IsAny<Func<IBranchSyncLifecycleLockHandle, CancellationToken, Task<Result<LocalNodeResetResponse>>>>(),
                    It.IsAny<CancellationToken>()))
                .Returns((Func<IBranchSyncLifecycleLockHandle, CancellationToken, Task<Result<LocalNodeResetResponse>>> op, CancellationToken ct) =>
                {
                    var handle = new Mock<IBranchSyncLifecycleLockHandle>();
                    handle.Setup(h => h.RunSyncCycleNowAsync(It.IsAny<CancellationToken>()))
                        .ReturnsAsync(new BranchSyncCycleOutcome(true, 0, false, 0, false, false));
                    return op(handle.Object, ct);
                });

            var activationService = new LocalNodeActivationService(
                runtimeMock.Object,
                Mock.Of<IBranchNodeStateStore>(),
                cloudClientMock.Object,
                Mock.Of<IBranchSyncApplier>(),
                runnerMock.Object,
                db,
                verifyScope.ServiceProvider.GetRequiredService<IUnitOfWork>(),
                tenant,
                adminUser.Object,
                clockMock.Object,
                Options.Create(new BranchSyncWorkerOptions()),
                Mock.Of<IHostEnvironment>(),
                Mock.Of<ILogger<LocalNodeActivationService>>());

            var resetBlocked = await activationService.ResetAsync();
            Assert.False(resetBlocked.IsSuccess);
            Assert.Equal(ErrorCode.CONFLICT, resetBlocked.ErrorCode);
            Assert.Contains("parked", resetBlocked.ErrorMessage, StringComparison.OrdinalIgnoreCase);
            Assert.Contains(resetBlocked.ErrorDetails!, d => d.Field == "parked_outbox_count");
        }
    }

    private static string BuildAdjustmentPayload(Guid txnId, Guid locationId, Guid batchId)
        => $$$"""{"inventory_txn":{"inventory_txn_id":"{{{txnId:D}}}","reverses_inventory_txn_id":null,"lines":[{"location_id":"{{{locationId:D}}}","batch_id":"{{{batchId:D}}}"}]}}""";

    private static SyncInbox CreateInbox(Guid orgId, Guid branchId, long seq, string payloadJson, DateTimeOffset receivedAt)
    {
        var canonical = SyncCanonicalJson.CanonicalizeJson(payloadJson);
        var hash = SyncCanonicalJson.ComputeSha256HexFromCanonicalJson(canonical);
        return SyncInbox.CreateReceived(Guid.NewGuid(), orgId, branchId, seq, 1, hash, canonical, receivedAt);
    }

    private static SyncOperationItemRequest MakeOpRequest(Guid opId, long seq, SyncOperationType type, string payloadJson, string hash)
    {
        using var doc = JsonDocument.Parse(payloadJson);
        return new SyncOperationItemRequest(opId, seq, type, 1, hash, doc.RootElement.Clone(), FixedNow);
    }

    private static Mock<ICurrentUser> CreateSyncAdminUser(Guid orgId, Guid branchId, Guid userId)
    {
        var user = new Mock<ICurrentUser>();
        user.SetupGet(u => u.IsAuthenticated).Returns(true);
        user.SetupGet(u => u.UserId).Returns(userId);
        user.SetupGet(u => u.Role).Returns(nameof(UserRole.Admin));
        user.SetupGet(u => u.OrganizationId).Returns(orgId);
        user.SetupGet(u => u.Scopes).Returns(new HashSet<string>(StringComparer.Ordinal) { "sync:retry" });
        user.Setup(u => u.CanAccessBranch(branchId)).Returns(true);
        return user;
    }
}

using PharmacyERP.Application.Features.Sync.DTOs;
using PharmacyERP.Domain.Entities.Sales;
using PharmacyERP.IntegrationTests.Api;

namespace PharmacyERP.IntegrationTests.Sync;

/// <summary>
/// Comprehensive real-PostgreSQL integration test matrix for Cloud-side sync push ingestion,
/// deduplication, sequence gap detection, canonical payload hash integrity, operator-authorized
/// conflict retry (<c>Admin</c> + <c>sync:retry</c>), and <c>BranchLocal</c> runtime boundary guards.
/// </summary>
public sealed class SyncPushAndConflictIntegrationTests : IClassFixture<CustomWebApplicationFactory>
{
    private readonly CustomWebApplicationFactory _factory;

    public SyncPushAndConflictIntegrationTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task PushOperations_EndToEnd_AppliesAdjustmentSalesOrderAndSalesReturnAtomically_AndAdvancesCursor()
    {
        var organizationId = _factory.DefaultOrganizationId;
        var branchFixture = await SyncIntegrationTestSupport.SeedBranchWithLocationsAsync(_factory.AdminConnectionString, organizationId, "E2E");
        var orgAdmin = await SyncIntegrationTestSupport.SeedUserAsync(_factory.AdminConnectionString, organizationId, branchFixture.Branch.BranchId, UserRole.Admin, BranchScope.ALL, labelPrefix: "e2e_admin");
        var approver = await SyncIntegrationTestSupport.SeedUserAsync(_factory.AdminConnectionString, organizationId, branchFixture.Branch.BranchId, UserRole.Pharmacist, BranchScope.ASSIGNED, [branchFixture.Branch.BranchId], labelPrefix: "e2e_approver");

        using var client = _factory.CreateClient();
        var enrollment = await SyncIntegrationTestSupport.EnrollBranchViaHttpAsync(client, _factory.Services, orgAdmin.User, branchFixture.Branch.BranchId);

        var now = DateTimeOffset.UtcNow;
        var batchNumber = $"LOT-E2E-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}";
        var expiresOn = new DateOnly(2028, 6, 30);
        var manufacturedOn = new DateOnly(2025, 1, 15);

        // seq 1: POST_INVENTORY_ADJUSTMENT (+20 units at 25.00 EGP/unit)
        var (op1, adjPayload) = SyncIntegrationTestSupport.CreateInventoryAdjustmentOperation(
            organizationId: organizationId,
            branchId: branchFixture.Branch.BranchId,
            branchSequence: 1,
            productId: _factory.DefaultProductId,
            productUomId: _factory.DefaultProductUomId,
            locationId: branchFixture.SellableLocation.LocationId,
            actorUserId: orgAdmin.User.UserId,
            actorEmployeeId: orgAdmin.Employee.EmployeeId,
            batchNumber: batchNumber,
            expiresOn: expiresOn,
            manufacturedOn: manufacturedOn,
            quantityBase: 20m,
            unitCostBase: 25.00m,
            occurredAt: now);

        // seq 2: COMPLETE_SALES_ORDER (-5 units @ 50.00, 10.00 discount, 14% tax => net 240.00, tax 33.60, grand 273.60, tendered 300.00, change 26.40)
        var (op2, salePayload) = SyncIntegrationTestSupport.CreateCompleteSalesOrderOperation(
            organizationId: organizationId,
            branchId: branchFixture.Branch.BranchId,
            branchSequence: 2,
            productId: _factory.DefaultProductId,
            productUomId: _factory.DefaultProductUomId,
            locationId: branchFixture.SellableLocation.LocationId,
            actorUserId: orgAdmin.User.UserId,
            actorEmployeeId: orgAdmin.Employee.EmployeeId,
            batchNumber: batchNumber,
            expiresOn: expiresOn,
            manufacturedOn: manufacturedOn,
            enteredQty: 5m,
            unitPriceSnapshot: 50.00m,
            discountAmount: 10.00m,
            taxRateSnapshot: 0.14m,
            unitCostBase: 25.00m,
            cashTenderedAmount: 300.00m,
            occurredAt: now.AddSeconds(10));

        // seq 3: POST_SALES_RETURN (+2 RESTOCK to sellable, +1 SCRAP to scrap with immediate SCRAP_OUT -1, cash refund 164.16)
        var (op3, returnPayload) = SyncIntegrationTestSupport.CreatePostSalesReturnOperation(
            organizationId: organizationId,
            branchId: branchFixture.Branch.BranchId,
            branchSequence: 3,
            sourceSale: salePayload,
            sellableLocationId: branchFixture.SellableLocation.LocationId,
            scrapLocationId: branchFixture.ScrapLocation.LocationId,
            actorUserId: orgAdmin.User.UserId,
            receivedByEmployeeId: orgAdmin.Employee.EmployeeId,
            approvedByEmployeeId: approver.Employee.EmployeeId,
            restockQuantityBase: 2m,
            restockRefundAmount: 109.44m,
            scrapQuantityBase: 1m,
            scrapRefundAmount: 54.72m,
            occurredAt: now.AddSeconds(20));

        var pushRequest = new SyncOperationBatchRequest(
            organizationId,
            branchFixture.Branch.BranchId,
            [op1, op2, op3]);

        using var response = await SyncIntegrationTestSupport.SendSyncPushAsync(client, enrollment.Redemption.RuntimeCredential, pushRequest);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var batchResponse = await SyncIntegrationTestSupport.ReadJsonAsync<SyncOperationBatchResponse>(response);
        Assert.Equal(organizationId, batchResponse.OrganizationId);
        Assert.Equal(branchFixture.Branch.BranchId, batchResponse.BranchId);
        Assert.Equal(3L, batchResponse.HighestContiguousAppliedSequence);
        Assert.Equal(3, batchResponse.Results.Count);
        Assert.All(batchResponse.Results, result =>
        {
            Assert.Equal(SyncDeliveryOutcome.APPLIED, result.Status);
            Assert.Null(result.ExpectedNextSequence);
            Assert.Null(result.ConflictCode);
        });

        // Direct PostgreSQL persistence assertions verifying exact IDs, ledger lines, projections, audits, inbox, and cursor.
        var expectedBatchId = DeterministicBatchIdGenerator.Generate(organizationId, _factory.DefaultProductId, batchNumber, expiresOn);
        await using var adminDb = SyncIntegrationTestSupport.CreateAdminDbContext(_factory.AdminConnectionString);

        var persistedBatch = await adminDb.InventoryBatches.AsNoTracking()
            .SingleOrDefaultAsync(batch => batch.OrganizationId == organizationId && batch.BatchId == expectedBatchId);
        Assert.NotNull(persistedBatch);
        Assert.Equal(batchNumber, persistedBatch.BatchNumber);
        Assert.Equal(expiresOn, persistedBatch.ExpiresOn);
        Assert.Equal(manufacturedOn, persistedBatch.ManufacturedOn);

        var persistedTxns = await adminDb.InventoryTxns.AsNoTracking()
            .Include(txn => txn.Lines)
            .Where(txn => txn.OrganizationId == organizationId && txn.BranchId == branchFixture.Branch.BranchId)
            .ToListAsync();

        Assert.Equal(4, persistedTxns.Count);
        var persistedAdjTxn = Assert.Single(persistedTxns, t => t.InventoryTxnId == adjPayload.InventoryTxn.InventoryTxnId);
        var persistedSaleTxn = Assert.Single(persistedTxns, t => t.InventoryTxnId == salePayload.SaleIssueTxn.InventoryTxnId);
        var persistedReturnInTxn = Assert.Single(persistedTxns, t => t.InventoryTxnId == returnPayload.ReturnStockTxn.InventoryTxnId);
        var persistedScrapOutTxn = Assert.Single(persistedTxns, t => t.InventoryTxnId == returnPayload.ScrapOutTxn!.InventoryTxnId);

        Assert.Equal(InventoryTransactionType.ADJUSTMENT_IN, persistedAdjTxn.TransactionType);
        Assert.Equal(InventoryTransactionStatus.POSTED, persistedAdjTxn.Status);
        Assert.Equal(20m, Assert.Single(persistedAdjTxn.Lines).QuantityDeltaBase);

        Assert.Equal(InventoryTransactionType.SALE_ISSUE, persistedSaleTxn.TransactionType);
        Assert.Equal(InventoryTransactionStatus.POSTED, persistedSaleTxn.Status);
        Assert.Equal(salePayload.SalesOrder.SalesOrderId, persistedSaleTxn.SalesOrderId);
        Assert.Equal(-5m, Assert.Single(persistedSaleTxn.Lines).QuantityDeltaBase);

        Assert.Equal(InventoryTransactionType.SALES_RETURN_IN, persistedReturnInTxn.TransactionType);
        Assert.Equal(InventoryTransactionStatus.POSTED, persistedReturnInTxn.Status);
        Assert.Equal(returnPayload.SalesReturn.ReturnId, persistedReturnInTxn.SalesReturnId);
        Assert.Equal(2, persistedReturnInTxn.Lines.Count);

        Assert.Equal(InventoryTransactionType.SCRAP_OUT, persistedScrapOutTxn.TransactionType);
        Assert.Equal(InventoryTransactionStatus.POSTED, persistedScrapOutTxn.Status);
        Assert.Equal(returnPayload.SalesReturn.ReturnId, persistedScrapOutTxn.SalesReturnId);
        Assert.Equal(-1m, Assert.Single(persistedScrapOutTxn.Lines).QuantityDeltaBase);

        var persistedOrder = await adminDb.SalesOrders.AsNoTracking()
            .Include(o => o.Lines)
            .SingleOrDefaultAsync(o => o.OrganizationId == organizationId && o.SalesOrderId == salePayload.SalesOrder.SalesOrderId);
        Assert.NotNull(persistedOrder);
        Assert.Equal(SalesOrderStatus.COMPLETED, persistedOrder.OrderStatus);
        Assert.Equal(salePayload.SalesOrder.Lines[0].OrderLineId, Assert.Single(persistedOrder.Lines).OrderLineId);

        var persistedInvoice = await adminDb.SalesInvoices.AsNoTracking()
            .Include(i => i.Lines)
            .SingleOrDefaultAsync(i => i.OrganizationId == organizationId && i.InvoiceId == salePayload.SalesInvoice.InvoiceId);
        Assert.NotNull(persistedInvoice);
        Assert.Equal(SalesInvoiceStatus.ISSUED, persistedInvoice.Status);
        Assert.Equal(273.60m, persistedInvoice.GrandTotal);
        Assert.Equal(164.16m, persistedInvoice.RefundedAmount);
        Assert.Equal(SalesPaymentStatus.PARTIALLY_REFUNDED, persistedInvoice.PaymentStatus);
        Assert.Equal(salePayload.SalesInvoice.Lines[0].InvoiceLineId, Assert.Single(persistedInvoice.Lines).InvoiceLineId);

        var persistedPayment = await adminDb.SalesPayments.AsNoTracking()
            .SingleOrDefaultAsync(p => p.OrganizationId == organizationId && p.PaymentId == salePayload.SalesPayment.PaymentId);
        Assert.NotNull(persistedPayment);
        Assert.Equal(273.60m, persistedPayment.AmountDue);
        Assert.Equal(300.00m, persistedPayment.CashTenderedAmount);
        Assert.Equal(26.40m, persistedPayment.ChangeAmount);

        var persistedReturn = await adminDb.SalesReturns.AsNoTracking()
            .Include(r => r.Lines)
            .SingleOrDefaultAsync(r => r.OrganizationId == organizationId && r.ReturnId == returnPayload.SalesReturn.ReturnId);
        Assert.NotNull(persistedReturn);
        Assert.Equal(SalesReturnStatus.POSTED, persistedReturn.Status);
        Assert.Equal(164.16m, persistedReturn.RefundAmount);
        Assert.Equal(SalesRefundStatus.REFUNDED, persistedReturn.RefundStatus);
        Assert.Equal(2, persistedReturn.Lines.Count);
        Assert.Contains(persistedReturn.Lines, line => line.Disposition == ReturnDisposition.RESTOCK && line.QuantityBase == 2m);
        Assert.Contains(persistedReturn.Lines, line => line.Disposition == ReturnDisposition.SCRAP && line.QuantityBase == 1m);

        var persistedRefund = await adminDb.SalesRefunds.AsNoTracking()
            .SingleOrDefaultAsync(rf => rf.OrganizationId == organizationId && rf.RefundId == returnPayload.SalesRefund!.RefundId);
        Assert.NotNull(persistedRefund);
        Assert.Equal(164.16m, persistedRefund.Amount);
        Assert.Equal(PaymentMethod.CASH, persistedRefund.Method);

        // Net sellable stock: +20 - 5 + 2 = 17; scrap location: +1 - 1 = 0.
        var sellableBalance = await adminDb.StockBalances.AsNoTracking()
            .SingleOrDefaultAsync(b => b.OrganizationId == organizationId
                && b.LocationId == branchFixture.SellableLocation.LocationId
                && b.BatchId == expectedBatchId);
        Assert.NotNull(sellableBalance);
        Assert.Equal(17m, sellableBalance.OnHandQtyBase);

        var scrapBalance = await adminDb.StockBalances.AsNoTracking()
            .SingleOrDefaultAsync(b => b.OrganizationId == organizationId
                && b.LocationId == branchFixture.ScrapLocation.LocationId
                && b.BatchId == expectedBatchId);
        Assert.NotNull(scrapBalance);
        Assert.Equal(0m, scrapBalance.OnHandQtyBase);

        // Verify exact replicated AUDIT_LOG rows preserved branch audit_log_id and metadata.
        var expectedAuditIds = new[]
        {
            adjPayload.Audit.AuditLogId,
            salePayload.Audit.AuditLogId,
            returnPayload.Audit.AuditLogId
        };
        var replicatedAudits = await adminDb.AuditLogs.AsNoTracking()
            .Where(a => a.OrganizationId == organizationId && expectedAuditIds.Contains(a.AuditLogId))
            .ToListAsync();
        Assert.Equal(3, replicatedAudits.Count);
        Assert.Contains(replicatedAudits, a => a.AuditLogId == adjPayload.Audit.AuditLogId && a.EntityId == adjPayload.InventoryTxn.InventoryTxnId);
        Assert.Contains(replicatedAudits, a => a.AuditLogId == salePayload.Audit.AuditLogId && a.EntityId == salePayload.SalesOrder.SalesOrderId);
        Assert.Contains(replicatedAudits, a => a.AuditLogId == returnPayload.Audit.AuditLogId && a.EntityId == returnPayload.SalesReturn.ReturnId);

        var inboxRows = await adminDb.SyncInboxes.AsNoTracking()
            .Where(i => i.OrganizationId == organizationId && i.BranchId == branchFixture.Branch.BranchId)
            .OrderBy(i => i.BranchSequence)
            .ToListAsync();
        Assert.Equal([1L, 2L, 3L], inboxRows.Select(i => i.BranchSequence).ToArray());
        Assert.All(inboxRows, row =>
        {
            Assert.Equal(SyncProcessingStatus.APPLIED, row.ProcessingStatus);
            Assert.Equal(SyncResultCode.APPLIED, row.ResultCode);
        });

        var cursor = await adminDb.SyncBranchCursors.AsNoTracking()
            .SingleOrDefaultAsync(c => c.OrganizationId == organizationId && c.BranchId == branchFixture.Branch.BranchId);
        Assert.NotNull(cursor);
        Assert.Equal(3L, cursor.LastAppliedSequence);
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task PushOperations_DuplicateDeliveryAndCrashBeforeAckReplay_ReturnsAlreadyAppliedWithZeroDuplicates()
    {
        var organizationId = _factory.DefaultOrganizationId;
        var branchFixture = await SyncIntegrationTestSupport.SeedBranchWithLocationsAsync(_factory.AdminConnectionString, organizationId, "DUP");
        var orgAdmin = await SyncIntegrationTestSupport.SeedUserAsync(_factory.AdminConnectionString, organizationId, branchFixture.Branch.BranchId, UserRole.Admin, BranchScope.ALL, labelPrefix: "dup_admin");
        var approver = await SyncIntegrationTestSupport.SeedUserAsync(_factory.AdminConnectionString, organizationId, branchFixture.Branch.BranchId, UserRole.Pharmacist, BranchScope.ASSIGNED, [branchFixture.Branch.BranchId], labelPrefix: "dup_approver");

        using var client = _factory.CreateClient();
        var enrollment = await SyncIntegrationTestSupport.EnrollBranchViaHttpAsync(client, _factory.Services, orgAdmin.User, branchFixture.Branch.BranchId);

        var now = DateTimeOffset.UtcNow;
        var batchNumber = $"LOT-DUP-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}";
        var expiresOn = new DateOnly(2028, 9, 30);
        var manufacturedOn = new DateOnly(2025, 2, 1);

        var (op1, adjPayload) = SyncIntegrationTestSupport.CreateInventoryAdjustmentOperation(
            organizationId, branchFixture.Branch.BranchId, 1,
            _factory.DefaultProductId, _factory.DefaultProductUomId, branchFixture.SellableLocation.LocationId,
            orgAdmin.User.UserId, orgAdmin.Employee.EmployeeId,
            batchNumber, expiresOn, manufacturedOn, 15m, 20.00m, now);

        var (op2, salePayload) = SyncIntegrationTestSupport.CreateCompleteSalesOrderOperation(
            organizationId, branchFixture.Branch.BranchId, 2,
            _factory.DefaultProductId, _factory.DefaultProductUomId, branchFixture.SellableLocation.LocationId,
            orgAdmin.User.UserId, orgAdmin.Employee.EmployeeId,
            batchNumber, expiresOn, manufacturedOn, 4m, 50.00m, 0m, 0.14m, 20.00m, 250.00m, now.AddSeconds(5));

        var (op3, returnPayload) = SyncIntegrationTestSupport.CreatePostSalesReturnOperation(
            organizationId, branchFixture.Branch.BranchId, 3, salePayload,
            branchFixture.SellableLocation.LocationId, branchFixture.ScrapLocation.LocationId,
            orgAdmin.User.UserId, orgAdmin.Employee.EmployeeId, approver.Employee.EmployeeId,
            restockQuantityBase: 1m, restockRefundAmount: 57.00m,
            scrapQuantityBase: 1m, scrapRefundAmount: 57.00m,
            now.AddSeconds(10));

        // First push applies seq 1 & seq 2.
        using (var firstResponse = await SyncIntegrationTestSupport.SendSyncPushAsync(
            client,
            enrollment.Redemption.RuntimeCredential,
            new SyncOperationBatchRequest(organizationId, branchFixture.Branch.BranchId, [op1, op2])))
        {
            Assert.Equal(HttpStatusCode.OK, firstResponse.StatusCode);
            var firstBody = await SyncIntegrationTestSupport.ReadJsonAsync<SyncOperationBatchResponse>(firstResponse);
            Assert.Equal(2L, firstBody.HighestContiguousAppliedSequence);
            Assert.Equal([SyncDeliveryOutcome.APPLIED, SyncDeliveryOutcome.APPLIED], firstBody.Results.Select(r => r.Status).ToArray());
        }

        // Simulate BranchLocal crash-before-ack: resend exact seq 1 & seq 2 alongside new seq 3.
        using (var replayResponse = await SyncIntegrationTestSupport.SendSyncPushAsync(
            client,
            enrollment.Redemption.RuntimeCredential,
            new SyncOperationBatchRequest(organizationId, branchFixture.Branch.BranchId, [op1, op2, op3])))
        {
            Assert.Equal(HttpStatusCode.OK, replayResponse.StatusCode);
            var replayBody = await SyncIntegrationTestSupport.ReadJsonAsync<SyncOperationBatchResponse>(replayResponse);
            Assert.Equal(3L, replayBody.HighestContiguousAppliedSequence);
            Assert.Equal(
                [SyncDeliveryOutcome.ALREADY_APPLIED, SyncDeliveryOutcome.ALREADY_APPLIED, SyncDeliveryOutcome.APPLIED],
                replayBody.Results.Select(r => r.Status).ToArray());
        }

        // Verify zero duplicate business, ledger, audit, or inbox records and unchanged stock projection.
        var expectedBatchId = DeterministicBatchIdGenerator.Generate(organizationId, _factory.DefaultProductId, batchNumber, expiresOn);
        await using var adminDb = SyncIntegrationTestSupport.CreateAdminDbContext(_factory.AdminConnectionString);

        Assert.Equal(1, await adminDb.SalesOrders.AsNoTracking().CountAsync(o => o.OrganizationId == organizationId && o.BranchId == branchFixture.Branch.BranchId));
        Assert.Equal(1, await adminDb.SalesInvoices.AsNoTracking().CountAsync(i => i.OrganizationId == organizationId && i.BranchId == branchFixture.Branch.BranchId));
        Assert.Equal(1, await adminDb.SalesPayments.AsNoTracking().CountAsync(p => p.OrganizationId == organizationId && p.BranchId == branchFixture.Branch.BranchId));
        Assert.Equal(1, await adminDb.SalesReturns.AsNoTracking().CountAsync(r => r.OrganizationId == organizationId && r.BranchId == branchFixture.Branch.BranchId));
        Assert.Equal(4, await adminDb.InventoryTxns.AsNoTracking().CountAsync(t => t.OrganizationId == organizationId && t.BranchId == branchFixture.Branch.BranchId));

        var auditIds = new[] { adjPayload.Audit.AuditLogId, salePayload.Audit.AuditLogId, returnPayload.Audit.AuditLogId };
        Assert.Equal(3, await adminDb.AuditLogs.AsNoTracking().CountAsync(a => a.OrganizationId == organizationId && auditIds.Contains(a.AuditLogId)));

        // Sellable stock must be 15 - 4 + 1 = 12 (never double-applied as 30 - 8 + 1).
        var sellableBalance = await adminDb.StockBalances.AsNoTracking()
            .SingleAsync(b => b.OrganizationId == organizationId
                && b.LocationId == branchFixture.SellableLocation.LocationId
                && b.BatchId == expectedBatchId);
        Assert.Equal(12m, sellableBalance.OnHandQtyBase);

        var inboxRows = await adminDb.SyncInboxes.AsNoTracking()
            .Where(i => i.OrganizationId == organizationId && i.BranchId == branchFixture.Branch.BranchId)
            .OrderBy(i => i.BranchSequence)
            .ToListAsync();
        Assert.Equal(3, inboxRows.Count);
        Assert.All(inboxRows, row =>
        {
            Assert.Equal(SyncProcessingStatus.APPLIED, row.ProcessingStatus);
            Assert.Equal(SyncResultCode.APPLIED, row.ResultCode);
        });

        var cursor = await adminDb.SyncBranchCursors.AsNoTracking()
            .SingleAsync(c => c.OrganizationId == organizationId && c.BranchId == branchFixture.Branch.BranchId);
        Assert.Equal(3L, cursor.LastAppliedSequence);
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task PushOperations_ReversedArrivalOrderAndGapDetection_RejectsGapWithoutMutation_ThenAppliesInOrder()
    {
        var organizationId = _factory.DefaultOrganizationId;
        var branchFixture = await SyncIntegrationTestSupport.SeedBranchWithLocationsAsync(_factory.AdminConnectionString, organizationId, "GAP");
        var orgAdmin = await SyncIntegrationTestSupport.SeedUserAsync(_factory.AdminConnectionString, organizationId, branchFixture.Branch.BranchId, UserRole.Admin, BranchScope.ALL, labelPrefix: "gap_admin");

        using var client = _factory.CreateClient();
        var enrollment = await SyncIntegrationTestSupport.EnrollBranchViaHttpAsync(client, _factory.Services, orgAdmin.User, branchFixture.Branch.BranchId);

        var now = DateTimeOffset.UtcNow;
        var batchNumber = $"LOT-GAP-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}";
        var expiresOn = new DateOnly(2028, 10, 31);
        var manufacturedOn = new DateOnly(2025, 3, 1);

        var (op1, _) = SyncIntegrationTestSupport.CreateInventoryAdjustmentOperation(
            organizationId, branchFixture.Branch.BranchId, 1,
            _factory.DefaultProductId, _factory.DefaultProductUomId, branchFixture.SellableLocation.LocationId,
            orgAdmin.User.UserId, orgAdmin.Employee.EmployeeId,
            batchNumber, expiresOn, manufacturedOn, 10m, 18.00m, now);

        var (op2, _) = SyncIntegrationTestSupport.CreateInventoryAdjustmentOperation(
            organizationId, branchFixture.Branch.BranchId, 2,
            _factory.DefaultProductId, _factory.DefaultProductUomId, branchFixture.SellableLocation.LocationId,
            orgAdmin.User.UserId, orgAdmin.Employee.EmployeeId,
            batchNumber, expiresOn, manufacturedOn, 5m, 18.00m, now.AddSeconds(5));

        // 1. Reversed arrival: send seq 2 before seq 1 -> rejected with CONFLICT + expected_next_sequence = 1.
        using (var gapResponse = await SyncIntegrationTestSupport.SendSyncPushAsync(
            client,
            enrollment.Redemption.RuntimeCredential,
            new SyncOperationBatchRequest(organizationId, branchFixture.Branch.BranchId, [op2])))
        {
            Assert.Equal(HttpStatusCode.OK, gapResponse.StatusCode);
            var gapBody = await SyncIntegrationTestSupport.ReadJsonAsync<SyncOperationBatchResponse>(gapResponse);
            Assert.Equal(0L, gapBody.HighestContiguousAppliedSequence);
            var singleResult = Assert.Single(gapBody.Results);
            Assert.Equal(op2.OperationId, singleResult.OperationId);
            Assert.Equal(SyncDeliveryOutcome.CONFLICT, singleResult.Status);
            Assert.Equal(1L, singleResult.ExpectedNextSequence);
            Assert.Equal("SYNC_SEQUENCE_GAP", singleResult.ConflictCode);
        }

        // Verify zero inbox/business/stock mutations occurred during gap rejection.
        await using (var adminDb = SyncIntegrationTestSupport.CreateAdminDbContext(_factory.AdminConnectionString))
        {
            Assert.Equal(0, await adminDb.SyncInboxes.AsNoTracking().CountAsync(i => i.OrganizationId == organizationId && i.BranchId == branchFixture.Branch.BranchId));
            Assert.Equal(0, await adminDb.InventoryTxns.AsNoTracking().CountAsync(t => t.OrganizationId == organizationId && t.BranchId == branchFixture.Branch.BranchId));
            Assert.Equal(0, await adminDb.StockBalances.AsNoTracking().CountAsync(b => b.OrganizationId == organizationId && b.LocationId == branchFixture.SellableLocation.LocationId));

            var cursorAfterGap = await adminDb.SyncBranchCursors.AsNoTracking()
                .SingleOrDefaultAsync(c => c.OrganizationId == organizationId && c.BranchId == branchFixture.Branch.BranchId);
            Assert.True(cursorAfterGap is null || cursorAfterGap.LastAppliedSequence == 0L);
        }

        // 2. Send seq 1, then seq 2 -> both apply cleanly and advance cursor to 2.
        using (var seq1Response = await SyncIntegrationTestSupport.SendSyncPushAsync(
            client,
            enrollment.Redemption.RuntimeCredential,
            new SyncOperationBatchRequest(organizationId, branchFixture.Branch.BranchId, [op1])))
        {
            Assert.Equal(HttpStatusCode.OK, seq1Response.StatusCode);
            var seq1Body = await SyncIntegrationTestSupport.ReadJsonAsync<SyncOperationBatchResponse>(seq1Response);
            Assert.Equal(1L, seq1Body.HighestContiguousAppliedSequence);
            Assert.Equal(SyncDeliveryOutcome.APPLIED, Assert.Single(seq1Body.Results).Status);
        }

        using (var seq2Response = await SyncIntegrationTestSupport.SendSyncPushAsync(
            client,
            enrollment.Redemption.RuntimeCredential,
            new SyncOperationBatchRequest(organizationId, branchFixture.Branch.BranchId, [op2])))
        {
            Assert.Equal(HttpStatusCode.OK, seq2Response.StatusCode);
            var seq2Body = await SyncIntegrationTestSupport.ReadJsonAsync<SyncOperationBatchResponse>(seq2Response);
            Assert.Equal(2L, seq2Body.HighestContiguousAppliedSequence);
            Assert.Equal(SyncDeliveryOutcome.APPLIED, Assert.Single(seq2Body.Results).Status);
        }

        var expectedBatchId = DeterministicBatchIdGenerator.Generate(organizationId, _factory.DefaultProductId, batchNumber, expiresOn);
        await using (var adminDb = SyncIntegrationTestSupport.CreateAdminDbContext(_factory.AdminConnectionString))
        {
            Assert.Equal(2, await adminDb.SyncInboxes.AsNoTracking().CountAsync(i => i.OrganizationId == organizationId && i.BranchId == branchFixture.Branch.BranchId));
            Assert.Equal(2, await adminDb.InventoryTxns.AsNoTracking().CountAsync(t => t.OrganizationId == organizationId && t.BranchId == branchFixture.Branch.BranchId));

            var balance = await adminDb.StockBalances.AsNoTracking()
                .SingleAsync(b => b.OrganizationId == organizationId
                    && b.LocationId == branchFixture.SellableLocation.LocationId
                    && b.BatchId == expectedBatchId);
            Assert.Equal(15m, balance.OnHandQtyBase);

            var cursor = await adminDb.SyncBranchCursors.AsNoTracking()
                .SingleAsync(c => c.OrganizationId == organizationId && c.BranchId == branchFixture.Branch.BranchId);
            Assert.Equal(2L, cursor.LastAppliedSequence);
        }
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task PushOperations_PayloadHashMismatch_RejectsWithIdempotencyMismatch_AuditsAndBlocksCursor()
    {
        var organizationId = _factory.DefaultOrganizationId;
        var branchA = await SyncIntegrationTestSupport.SeedBranchWithLocationsAsync(_factory.AdminConnectionString, organizationId, "HMA");
        var branchB = await SyncIntegrationTestSupport.SeedBranchWithLocationsAsync(_factory.AdminConnectionString, organizationId, "HMB");
        var orgAdmin = await SyncIntegrationTestSupport.SeedUserAsync(_factory.AdminConnectionString, organizationId, branchA.Branch.BranchId, UserRole.Admin, BranchScope.ALL, labelPrefix: "hash_admin");

        using var client = _factory.CreateClient();
        var enrollmentA = await SyncIntegrationTestSupport.EnrollBranchViaHttpAsync(client, _factory.Services, orgAdmin.User, branchA.Branch.BranchId);
        var enrollmentB = await SyncIntegrationTestSupport.EnrollBranchViaHttpAsync(client, _factory.Services, orgAdmin.User, branchB.Branch.BranchId);

        var now = DateTimeOffset.UtcNow;
        var expiresOn = new DateOnly(2028, 11, 30);
        var manufacturedOn = new DateOnly(2025, 3, 15);

        // Variant A: Wrong payload_hash on a new seq 1 -> CONFLICT (IDEMPOTENCY_MISMATCH), audited, blocks seq 2.
        var (badHashOp1, _) = SyncIntegrationTestSupport.CreateInventoryAdjustmentOperation(
            organizationId, branchA.Branch.BranchId, 1,
            _factory.DefaultProductId, _factory.DefaultProductUomId, branchA.SellableLocation.LocationId,
            orgAdmin.User.UserId, orgAdmin.Employee.EmployeeId,
            $"LOT-HMA-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}", expiresOn, manufacturedOn,
            8m, 15.00m, now, overridePayloadHash: new string('f', 64));

        var (blockedOp2, _) = SyncIntegrationTestSupport.CreateInventoryAdjustmentOperation(
            organizationId, branchA.Branch.BranchId, 2,
            _factory.DefaultProductId, _factory.DefaultProductUomId, branchA.SellableLocation.LocationId,
            orgAdmin.User.UserId, orgAdmin.Employee.EmployeeId,
            $"LOT-HMA2-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}", expiresOn, manufacturedOn,
            4m, 15.00m, now.AddSeconds(5));

        using (var mismatchResponse = await SyncIntegrationTestSupport.SendSyncPushAsync(
            client,
            enrollmentA.Redemption.RuntimeCredential,
            new SyncOperationBatchRequest(organizationId, branchA.Branch.BranchId, [badHashOp1])))
        {
            Assert.Equal(HttpStatusCode.OK, mismatchResponse.StatusCode);
            var body = await SyncIntegrationTestSupport.ReadJsonAsync<SyncOperationBatchResponse>(mismatchResponse);
            Assert.Equal(0L, body.HighestContiguousAppliedSequence);
            var result = Assert.Single(body.Results);
            Assert.Equal(SyncDeliveryOutcome.CONFLICT, result.Status);
            Assert.Equal(1L, result.ExpectedNextSequence);
            Assert.Equal("IDEMPOTENCY_MISMATCH", result.ConflictCode);
        }

        // Subsequent seq 2 must remain blocked because cursor is stuck at 0.
        using (var seq2BlockedResponse = await SyncIntegrationTestSupport.SendSyncPushAsync(
            client,
            enrollmentA.Redemption.RuntimeCredential,
            new SyncOperationBatchRequest(organizationId, branchA.Branch.BranchId, [blockedOp2])))
        {
            Assert.Equal(HttpStatusCode.OK, seq2BlockedResponse.StatusCode);
            var body = await SyncIntegrationTestSupport.ReadJsonAsync<SyncOperationBatchResponse>(seq2BlockedResponse);
            Assert.Equal(0L, body.HighestContiguousAppliedSequence);
            var result = Assert.Single(body.Results);
            Assert.Equal(SyncDeliveryOutcome.CONFLICT, result.Status);
            Assert.Equal(1L, result.ExpectedNextSequence);
            Assert.Equal("SYNC_SEQUENCE_GAP", result.ConflictCode);
        }

        await using (var adminDb = SyncIntegrationTestSupport.CreateAdminDbContext(_factory.AdminConnectionString))
        {
            var inboxA = await adminDb.SyncInboxes.AsNoTracking()
                .SingleAsync(i => i.OrganizationId == organizationId && i.OperationId == badHashOp1.OperationId);
            Assert.Equal(SyncProcessingStatus.CONFLICT, inboxA.ProcessingStatus);
            Assert.Equal(SyncResultCode.CONFLICT, inboxA.ResultCode);

            var conflictAuditA = await adminDb.AuditLogs.AsNoTracking()
                .SingleOrDefaultAsync(a => a.OrganizationId == organizationId
                    && a.Action == "SYNC_OPERATION_CONFLICT"
                    && a.EntityId == badHashOp1.OperationId);
            Assert.NotNull(conflictAuditA);
            Assert.Contains("IDEMPOTENCY_MISMATCH", conflictAuditA.AfterData, StringComparison.Ordinal);

            Assert.Equal(0, await adminDb.InventoryTxns.AsNoTracking().CountAsync(t => t.OrganizationId == organizationId && t.BranchId == branchA.Branch.BranchId));
            var cursorA = await adminDb.SyncBranchCursors.AsNoTracking()
                .SingleAsync(c => c.OrganizationId == organizationId && c.BranchId == branchA.Branch.BranchId);
            Assert.Equal(0L, cursorA.LastAppliedSequence);
        }

        // Variant B: Same operation_id resent with mutated payload bytes after seq 1 was applied -> IDEMPOTENCY_MISMATCH, audited, zero duplicate writes.
        var sharedOperationId = Guid.NewGuid();
        var batchNumberB = $"LOT-HMB-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}";

        var (validOp1B, _) = SyncIntegrationTestSupport.CreateInventoryAdjustmentOperation(
            organizationId, branchB.Branch.BranchId, 1,
            _factory.DefaultProductId, _factory.DefaultProductUomId, branchB.SellableLocation.LocationId,
            orgAdmin.User.UserId, orgAdmin.Employee.EmployeeId,
            batchNumberB, expiresOn, manufacturedOn, 10m, 15.00m, now, explicitOperationId: sharedOperationId);

        using (var initialApplyResponse = await SyncIntegrationTestSupport.SendSyncPushAsync(
            client,
            enrollmentB.Redemption.RuntimeCredential,
            new SyncOperationBatchRequest(organizationId, branchB.Branch.BranchId, [validOp1B])))
        {
            Assert.Equal(HttpStatusCode.OK, initialApplyResponse.StatusCode);
            var body = await SyncIntegrationTestSupport.ReadJsonAsync<SyncOperationBatchResponse>(initialApplyResponse);
            Assert.Equal(1L, body.HighestContiguousAppliedSequence);
            Assert.Equal(SyncDeliveryOutcome.APPLIED, Assert.Single(body.Results).Status);
        }

        var (tamperedOp1B, _) = SyncIntegrationTestSupport.CreateInventoryAdjustmentOperation(
            organizationId, branchB.Branch.BranchId, 1,
            _factory.DefaultProductId, _factory.DefaultProductUomId, branchB.SellableLocation.LocationId,
            orgAdmin.User.UserId, orgAdmin.Employee.EmployeeId,
            batchNumberB, expiresOn, manufacturedOn, 99m, 15.00m, now, explicitOperationId: sharedOperationId);

        using (var tamperedResponse = await SyncIntegrationTestSupport.SendSyncPushAsync(
            client,
            enrollmentB.Redemption.RuntimeCredential,
            new SyncOperationBatchRequest(organizationId, branchB.Branch.BranchId, [tamperedOp1B])))
        {
            Assert.Equal(HttpStatusCode.OK, tamperedResponse.StatusCode);
            var body = await SyncIntegrationTestSupport.ReadJsonAsync<SyncOperationBatchResponse>(tamperedResponse);
            Assert.Equal(1L, body.HighestContiguousAppliedSequence);
            var result = Assert.Single(body.Results);
            Assert.Equal(sharedOperationId, result.OperationId);
            Assert.Equal(SyncDeliveryOutcome.CONFLICT, result.Status);
            Assert.Equal(2L, result.ExpectedNextSequence);
            Assert.Equal("IDEMPOTENCY_MISMATCH", result.ConflictCode);
        }

        var expectedBatchB = DeterministicBatchIdGenerator.Generate(organizationId, _factory.DefaultProductId, batchNumberB, expiresOn);
        await using (var adminDb = SyncIntegrationTestSupport.CreateAdminDbContext(_factory.AdminConnectionString))
        {
            var conflictAuditB = await adminDb.AuditLogs.AsNoTracking()
                .SingleOrDefaultAsync(a => a.OrganizationId == organizationId
                    && a.Action == "SYNC_OPERATION_CONFLICT"
                    && a.EntityId == sharedOperationId);
            Assert.NotNull(conflictAuditB);
            Assert.Contains("IDEMPOTENCY_MISMATCH", conflictAuditB.AfterData, StringComparison.Ordinal);

            Assert.Equal(1, await adminDb.InventoryTxns.AsNoTracking().CountAsync(t => t.OrganizationId == organizationId && t.BranchId == branchB.Branch.BranchId));
            var balanceB = await adminDb.StockBalances.AsNoTracking()
                .SingleAsync(b => b.OrganizationId == organizationId
                    && b.LocationId == branchB.SellableLocation.LocationId
                    && b.BatchId == expectedBatchB);
            Assert.Equal(10m, balanceB.OnHandQtyBase);
        }
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task PushAndRetry_RecoverableMissingReferenceConflict_BlocksSeq2_ThenSucceedsAfterCloudFixAndUnblocksSeq2()
    {
        var organizationId = _factory.DefaultOrganizationId;
        var branchFixture = await SyncIntegrationTestSupport.SeedBranchWithLocationsAsync(_factory.AdminConnectionString, organizationId, "REC");
        var orgAdmin = await SyncIntegrationTestSupport.SeedUserAsync(_factory.AdminConnectionString, organizationId, branchFixture.Branch.BranchId, UserRole.Admin, BranchScope.ALL, labelPrefix: "rec_admin");

        using var client = _factory.CreateClient();
        var enrollment = await SyncIntegrationTestSupport.EnrollBranchViaHttpAsync(client, _factory.Services, orgAdmin.User, branchFixture.Branch.BranchId);

        var now = DateTimeOffset.UtcNow;
        var missingProductId = Guid.NewGuid();
        var missingProductUomId = Guid.NewGuid();
        var batchNumber1 = $"LOT-REC1-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}";
        var batchNumber2 = $"LOT-REC2-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}";
        var expiresOn = new DateOnly(2028, 12, 15);
        var manufacturedOn = new DateOnly(2025, 4, 1);

        var (op1MissingRef, adj1Payload) = SyncIntegrationTestSupport.CreateInventoryAdjustmentOperation(
            organizationId, branchFixture.Branch.BranchId, 1,
            missingProductId, missingProductUomId, branchFixture.SellableLocation.LocationId,
            orgAdmin.User.UserId, orgAdmin.Employee.EmployeeId,
            batchNumber1, expiresOn, manufacturedOn, 12m, 30.00m, now);

        var (op2FollowUp, _) = SyncIntegrationTestSupport.CreateInventoryAdjustmentOperation(
            organizationId, branchFixture.Branch.BranchId, 2,
            _factory.DefaultProductId, _factory.DefaultProductUomId, branchFixture.SellableLocation.LocationId,
            orgAdmin.User.UserId, orgAdmin.Employee.EmployeeId,
            batchNumber2, expiresOn, manufacturedOn, 7m, 22.00m, now.AddSeconds(5));

        // 1. Push seq 1 with missing Product -> CONFLICT (REFERENCE_NOT_FOUND), cursor stays at 0.
        using (var conflictResponse = await SyncIntegrationTestSupport.SendSyncPushAsync(
            client,
            enrollment.Redemption.RuntimeCredential,
            new SyncOperationBatchRequest(organizationId, branchFixture.Branch.BranchId, [op1MissingRef])))
        {
            Assert.Equal(HttpStatusCode.OK, conflictResponse.StatusCode);
            var body = await SyncIntegrationTestSupport.ReadJsonAsync<SyncOperationBatchResponse>(conflictResponse);
            Assert.Equal(0L, body.HighestContiguousAppliedSequence);
            var result = Assert.Single(body.Results);
            Assert.Equal(SyncDeliveryOutcome.CONFLICT, result.Status);
            Assert.Equal(1L, result.ExpectedNextSequence);
            Assert.Equal("REFERENCE_NOT_FOUND", result.ConflictCode);
        }

        // 2. Confirm seq 2 is blocked by head-of-line gap AND re-pushing seq 1 reports OPERATION_IN_CONFLICT.
        using (var seq2BlockedResponse = await SyncIntegrationTestSupport.SendSyncPushAsync(
            client,
            enrollment.Redemption.RuntimeCredential,
            new SyncOperationBatchRequest(organizationId, branchFixture.Branch.BranchId, [op2FollowUp])))
        {
            Assert.Equal(HttpStatusCode.OK, seq2BlockedResponse.StatusCode);
            var body = await SyncIntegrationTestSupport.ReadJsonAsync<SyncOperationBatchResponse>(seq2BlockedResponse);
            var result = Assert.Single(body.Results);
            Assert.Equal(SyncDeliveryOutcome.CONFLICT, result.Status);
            Assert.Equal(1L, result.ExpectedNextSequence);
            Assert.Equal("SYNC_SEQUENCE_GAP", result.ConflictCode);
        }

        using (var repushConflictResponse = await SyncIntegrationTestSupport.SendSyncPushAsync(
            client,
            enrollment.Redemption.RuntimeCredential,
            new SyncOperationBatchRequest(organizationId, branchFixture.Branch.BranchId, [op1MissingRef])))
        {
            Assert.Equal(HttpStatusCode.OK, repushConflictResponse.StatusCode);
            var body = await SyncIntegrationTestSupport.ReadJsonAsync<SyncOperationBatchResponse>(repushConflictResponse);
            var result = Assert.Single(body.Results);
            Assert.Equal(SyncDeliveryOutcome.CONFLICT, result.Status);
            Assert.Equal(1L, result.ExpectedNextSequence);
            Assert.Equal("OPERATION_IN_CONFLICT", result.ConflictCode);
        }

        // 3. Seed the missing Product + ProductUom on Cloud so the conflict becomes recoverable.
        await SyncIntegrationTestSupport.SeedProductWithUomsAsync(
            _factory.AdminConnectionString,
            organizationId,
            _factory.DefaultCategoryId,
            "RECOV",
            explicitProductId: missingProductId,
            explicitBaseUomId: missingProductUomId);

        // 4. Invoke operator-authorized POST /api/v1/sync/operations/{operationId}/retry with Admin + sync:retry.
        const string retryReason = "Seeded missing catalog product on Cloud before retrying branch head";
        var orgAdminJwt = SyncIntegrationTestSupport.IssueRealJwt(_factory.Services, orgAdmin.User, Array.Empty<Guid>());

        using (var retryResponse = await SyncIntegrationTestSupport.SendSyncRetryAsync(
            client,
            orgAdminJwt,
            op1MissingRef.OperationId,
            retryReason))
        {
            Assert.Equal(HttpStatusCode.OK, retryResponse.StatusCode);
            var retryResult = await SyncIntegrationTestSupport.ReadJsonAsync<SyncOperationResultDto>(retryResponse);
            Assert.Equal(op1MissingRef.OperationId, retryResult.OperationId);
            Assert.Equal(1L, retryResult.BranchSequence);
            Assert.Equal(SyncDeliveryOutcome.APPLIED, retryResult.Status);
            Assert.Null(retryResult.ExpectedNextSequence);
            Assert.Null(retryResult.ConflictCode);
        }

        // Verify SYNC_INBOX transitioned to APPLIED while preserving first terminal ResultCode = CONFLICT,
        // business rows persisted, cursor advanced to 1, and operator retry audit captured reason.
        var expectedBatch1Id = DeterministicBatchIdGenerator.Generate(organizationId, missingProductId, batchNumber1, expiresOn);
        await using (var adminDb = SyncIntegrationTestSupport.CreateAdminDbContext(_factory.AdminConnectionString))
        {
            var resolvedInbox = await adminDb.SyncInboxes.AsNoTracking()
                .SingleAsync(i => i.OrganizationId == organizationId && i.OperationId == op1MissingRef.OperationId);
            Assert.Equal(SyncProcessingStatus.APPLIED, resolvedInbox.ProcessingStatus);
            Assert.Equal(SyncResultCode.CONFLICT, resolvedInbox.ResultCode);

            var cursorAfterRetry = await adminDb.SyncBranchCursors.AsNoTracking()
                .SingleAsync(c => c.OrganizationId == organizationId && c.BranchId == branchFixture.Branch.BranchId);
            Assert.Equal(1L, cursorAfterRetry.LastAppliedSequence);

            Assert.True(await adminDb.InventoryTxns.AsNoTracking().AnyAsync(t => t.OrganizationId == organizationId && t.InventoryTxnId == adj1Payload.InventoryTxn.InventoryTxnId));
            Assert.True(await adminDb.InventoryBatches.AsNoTracking().AnyAsync(b => b.OrganizationId == organizationId && b.BatchId == expectedBatch1Id));

            var stock1 = await adminDb.StockBalances.AsNoTracking()
                .SingleAsync(b => b.OrganizationId == organizationId
                    && b.LocationId == branchFixture.SellableLocation.LocationId
                    && b.BatchId == expectedBatch1Id);
            Assert.Equal(12m, stock1.OnHandQtyBase);

            var retryAudit = await adminDb.AuditLogs.AsNoTracking()
                .SingleOrDefaultAsync(a => a.OrganizationId == organizationId
                    && a.Action == "SYNC_RETRY_SUCCEEDED"
                    && a.EntityId == op1MissingRef.OperationId);
            Assert.NotNull(retryAudit);
            Assert.Equal(orgAdmin.User.UserId, retryAudit.ActorUserId);
            Assert.Contains(retryReason, retryAudit.AfterData, StringComparison.Ordinal);
        }

        // 5. Push seq 2 now that seq 1 has been recovered -> APPLIED and cursor advances to 2.
        using (var seq2Response = await SyncIntegrationTestSupport.SendSyncPushAsync(
            client,
            enrollment.Redemption.RuntimeCredential,
            new SyncOperationBatchRequest(organizationId, branchFixture.Branch.BranchId, [op2FollowUp])))
        {
            Assert.Equal(HttpStatusCode.OK, seq2Response.StatusCode);
            var body = await SyncIntegrationTestSupport.ReadJsonAsync<SyncOperationBatchResponse>(seq2Response);
            Assert.Equal(2L, body.HighestContiguousAppliedSequence);
            Assert.Equal(SyncDeliveryOutcome.APPLIED, Assert.Single(body.Results).Status);
        }

        await using (var adminDb = SyncIntegrationTestSupport.CreateAdminDbContext(_factory.AdminConnectionString))
        {
            var finalCursor = await adminDb.SyncBranchCursors.AsNoTracking()
                .SingleAsync(c => c.OrganizationId == organizationId && c.BranchId == branchFixture.Branch.BranchId);
            Assert.Equal(2L, finalCursor.LastAppliedSequence);
        }
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task RetryOperation_IrreparableCorruptedPayloadHash_StaysConflictAndCursorRemainsBlocked()
    {
        var organizationId = _factory.DefaultOrganizationId;
        var branchFixture = await SyncIntegrationTestSupport.SeedBranchWithLocationsAsync(_factory.AdminConnectionString, organizationId, "IRR");
        var orgAdmin = await SyncIntegrationTestSupport.SeedUserAsync(_factory.AdminConnectionString, organizationId, branchFixture.Branch.BranchId, UserRole.Admin, BranchScope.ALL, labelPrefix: "irr_admin");

        using var client = _factory.CreateClient();
        var enrollment = await SyncIntegrationTestSupport.EnrollBranchViaHttpAsync(client, _factory.Services, orgAdmin.User, branchFixture.Branch.BranchId);

        var now = DateTimeOffset.UtcNow;
        var expiresOn = new DateOnly(2028, 12, 20);
        var manufacturedOn = new DateOnly(2025, 4, 10);

        var (corruptedOp1, _) = SyncIntegrationTestSupport.CreateInventoryAdjustmentOperation(
            organizationId, branchFixture.Branch.BranchId, 1,
            _factory.DefaultProductId, _factory.DefaultProductUomId, branchFixture.SellableLocation.LocationId,
            orgAdmin.User.UserId, orgAdmin.Employee.EmployeeId,
            $"LOT-IRR-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}", expiresOn, manufacturedOn,
            5m, 12.00m, now, overridePayloadHash: new string('a', 64));

        // 1. Push corrupted seq 1 -> persisted as CONFLICT.
        using (var pushResponse = await SyncIntegrationTestSupport.SendSyncPushAsync(
            client,
            enrollment.Redemption.RuntimeCredential,
            new SyncOperationBatchRequest(organizationId, branchFixture.Branch.BranchId, [corruptedOp1])))
        {
            Assert.Equal(HttpStatusCode.OK, pushResponse.StatusCode);
            var body = await SyncIntegrationTestSupport.ReadJsonAsync<SyncOperationBatchResponse>(pushResponse);
            Assert.Equal(SyncDeliveryOutcome.CONFLICT, Assert.Single(body.Results).Status);
        }

        // 2. Authorized Admin retry -> stays CONFLICT (IRREPARABLE_PAYLOAD_HASH_MISMATCH) without mutating stored payload or cursor.
        const string retryReason = "Attempted operator retry to confirm corrupted SHA-256 hash stays quarantined";
        var orgAdminJwt = SyncIntegrationTestSupport.IssueRealJwt(_factory.Services, orgAdmin.User, Array.Empty<Guid>());

        using (var retryResponse = await SyncIntegrationTestSupport.SendSyncRetryAsync(
            client,
            orgAdminJwt,
            corruptedOp1.OperationId,
            retryReason))
        {
            Assert.Equal(HttpStatusCode.OK, retryResponse.StatusCode);
            var retryResult = await SyncIntegrationTestSupport.ReadJsonAsync<SyncOperationResultDto>(retryResponse);
            Assert.Equal(corruptedOp1.OperationId, retryResult.OperationId);
            Assert.Equal(1L, retryResult.BranchSequence);
            Assert.Equal(SyncDeliveryOutcome.CONFLICT, retryResult.Status);
            Assert.Equal(1L, retryResult.ExpectedNextSequence);
            Assert.Equal("IRREPARABLE_PAYLOAD_HASH_MISMATCH", retryResult.ConflictCode);
        }

        await using (var adminDb = SyncIntegrationTestSupport.CreateAdminDbContext(_factory.AdminConnectionString))
        {
            var inbox = await adminDb.SyncInboxes.AsNoTracking()
                .SingleAsync(i => i.OrganizationId == organizationId && i.OperationId == corruptedOp1.OperationId);
            Assert.Equal(SyncProcessingStatus.CONFLICT, inbox.ProcessingStatus);
            Assert.Equal(SyncResultCode.CONFLICT, inbox.ResultCode);

            var cursor = await adminDb.SyncBranchCursors.AsNoTracking()
                .SingleAsync(c => c.OrganizationId == organizationId && c.BranchId == branchFixture.Branch.BranchId);
            Assert.Equal(0L, cursor.LastAppliedSequence);

            var failedAudit = await adminDb.AuditLogs.AsNoTracking()
                .SingleOrDefaultAsync(a => a.OrganizationId == organizationId
                    && a.Action == "SYNC_RETRY_FAILED"
                    && a.EntityId == corruptedOp1.OperationId);
            Assert.NotNull(failedAudit);
            Assert.Equal(orgAdmin.User.UserId, failedAudit.ActorUserId);
            Assert.Contains(retryReason, failedAudit.AfterData, StringComparison.Ordinal);
            Assert.Contains("IRREPARABLE_PAYLOAD_HASH_MISMATCH", failedAudit.AfterData, StringComparison.Ordinal);
        }

        // 3. Confirm both seq 2 AND a replacement seq 1 with a new operation_id remain blocked by the head conflict.
        var (seq2Op, _) = SyncIntegrationTestSupport.CreateInventoryAdjustmentOperation(
            organizationId, branchFixture.Branch.BranchId, 2,
            _factory.DefaultProductId, _factory.DefaultProductUomId, branchFixture.SellableLocation.LocationId,
            orgAdmin.User.UserId, orgAdmin.Employee.EmployeeId,
            $"LOT-IRR2-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}", expiresOn, manufacturedOn,
            3m, 12.00m, now.AddSeconds(5));

        using (var seq2Response = await SyncIntegrationTestSupport.SendSyncPushAsync(
            client,
            enrollment.Redemption.RuntimeCredential,
            new SyncOperationBatchRequest(organizationId, branchFixture.Branch.BranchId, [seq2Op])))
        {
            Assert.Equal(HttpStatusCode.OK, seq2Response.StatusCode);
            var body = await SyncIntegrationTestSupport.ReadJsonAsync<SyncOperationBatchResponse>(seq2Response);
            var result = Assert.Single(body.Results);
            Assert.Equal(SyncDeliveryOutcome.CONFLICT, result.Status);
            Assert.Equal(1L, result.ExpectedNextSequence);
            Assert.Equal("SYNC_SEQUENCE_GAP", result.ConflictCode);
        }

        var (replacementSeq1, _) = SyncIntegrationTestSupport.CreateInventoryAdjustmentOperation(
            organizationId, branchFixture.Branch.BranchId, 1,
            _factory.DefaultProductId, _factory.DefaultProductUomId, branchFixture.SellableLocation.LocationId,
            orgAdmin.User.UserId, orgAdmin.Employee.EmployeeId,
            $"LOT-IRR3-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}", expiresOn, manufacturedOn,
            3m, 12.00m, now.AddSeconds(10));

        using (var blockedHeadResponse = await SyncIntegrationTestSupport.SendSyncPushAsync(
            client,
            enrollment.Redemption.RuntimeCredential,
            new SyncOperationBatchRequest(organizationId, branchFixture.Branch.BranchId, [replacementSeq1])))
        {
            Assert.Equal(HttpStatusCode.OK, blockedHeadResponse.StatusCode);
            var body = await SyncIntegrationTestSupport.ReadJsonAsync<SyncOperationBatchResponse>(blockedHeadResponse);
            var result = Assert.Single(body.Results);
            Assert.Equal(SyncDeliveryOutcome.CONFLICT, result.Status);
            Assert.Equal(1L, result.ExpectedNextSequence);
            Assert.Equal("QUEUE_HEAD_BLOCKED", result.ConflictCode);
        }
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task RuntimeModeAndRetryAuth_BranchLocalReturns404ForAll4SyncEndpoints_AndCloudRetryRejectsMissingSyncRetryScopeWith403()
    {
        var organizationId = _factory.DefaultOrganizationId;
        var branchFixture = await SyncIntegrationTestSupport.SeedBranchWithLocationsAsync(_factory.AdminConnectionString, organizationId, "AUTH");
        var orgAdmin = await SyncIntegrationTestSupport.SeedUserAsync(_factory.AdminConnectionString, organizationId, branchFixture.Branch.BranchId, UserRole.Admin, BranchScope.ALL, labelPrefix: "auth_orgadmin");
        var branchAssignedAdmin = await SyncIntegrationTestSupport.SeedUserAsync(_factory.AdminConnectionString, organizationId, branchFixture.Branch.BranchId, UserRole.Admin, BranchScope.ASSIGNED, [branchFixture.Branch.BranchId], labelPrefix: "auth_branchadmin");
        var pharmacist = await SyncIntegrationTestSupport.SeedUserAsync(_factory.AdminConnectionString, organizationId, branchFixture.Branch.BranchId, UserRole.Pharmacist, BranchScope.ASSIGNED, [branchFixture.Branch.BranchId], labelPrefix: "auth_pharm");

        // Part A: BranchLocal host MUST return 404 NOT_FOUND for all 4 /api/v1/sync/* endpoints.
        await using (var branchLocalFactory = _factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ERP_RUNTIME_MODE", "BranchLocal");
            builder.UseSetting("ENROLLED_BRANCH_ID", branchFixture.Branch.BranchId.ToString());
        }))
        using (var branchLocalClient = branchLocalFactory.CreateClient())
        {
            var dummyOp = SyncIntegrationTestSupport.CreateInventoryAdjustmentOperation(
                organizationId, branchFixture.Branch.BranchId, 1,
                _factory.DefaultProductId, _factory.DefaultProductUomId, branchFixture.SellableLocation.LocationId,
                orgAdmin.User.UserId, orgAdmin.Employee.EmployeeId,
                "LOT-BL-1", new DateOnly(2028, 12, 31), new DateOnly(2025, 1, 1),
                1m, 10m, DateTimeOffset.UtcNow).Operation;

            using var pushResp = await SyncIntegrationTestSupport.SendSyncPushAsync(
                branchLocalClient,
                "any-token",
                new SyncOperationBatchRequest(organizationId, branchFixture.Branch.BranchId, [dummyOp]));
            await SyncIntegrationTestSupport.AssertApiErrorAsync(pushResp, HttpStatusCode.NotFound, ErrorCode.NOT_FOUND.ToString());

            using var retryResp = await SyncIntegrationTestSupport.SendSyncRetryAsync(
                branchLocalClient,
                null,
                dummyOp.OperationId,
                "BranchLocal must block retry");
            await SyncIntegrationTestSupport.AssertApiErrorAsync(retryResp, HttpStatusCode.NotFound, ErrorCode.NOT_FOUND.ToString());

            using var bootstrapResp = await SyncIntegrationTestSupport.SendSyncBootstrapAsync(
                branchLocalClient,
                "any-token",
                branchFixture.Branch.BranchId);
            await SyncIntegrationTestSupport.AssertApiErrorAsync(bootstrapResp, HttpStatusCode.NotFound, ErrorCode.NOT_FOUND.ToString());

            using var changesResp = await SyncIntegrationTestSupport.SendSyncChangesAsync(
                branchLocalClient,
                "any-token",
                branchFixture.Branch.BranchId);
            await SyncIntegrationTestSupport.AssertApiErrorAsync(changesResp, HttpStatusCode.NotFound, ErrorCode.NOT_FOUND.ToString());
        }

        // Part B: Cloud host /retry rejects missing sync:retry scope (branch-assigned Admin) and Pharmacist with 403 FORBIDDEN,
        // and rejects anonymous requests with 401 UNAUTHORIZED.
        using var cloudClient = _factory.CreateClient();
        var enrollment = await SyncIntegrationTestSupport.EnrollBranchViaHttpAsync(cloudClient, _factory.Services, orgAdmin.User, branchFixture.Branch.BranchId);

        var (conflictOp, _) = SyncIntegrationTestSupport.CreateInventoryAdjustmentOperation(
            organizationId, branchFixture.Branch.BranchId, 1,
            Guid.NewGuid(), Guid.NewGuid(), branchFixture.SellableLocation.LocationId,
            orgAdmin.User.UserId, orgAdmin.Employee.EmployeeId,
            $"LOT-AUTH-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}", new DateOnly(2028, 12, 31), new DateOnly(2025, 1, 1),
            2m, 10m, DateTimeOffset.UtcNow);

        using (var seedConflictResp = await SyncIntegrationTestSupport.SendSyncPushAsync(
            cloudClient,
            enrollment.Redemption.RuntimeCredential,
            new SyncOperationBatchRequest(organizationId, branchFixture.Branch.BranchId, [conflictOp])))
        {
            Assert.Equal(HttpStatusCode.OK, seedConflictResp.StatusCode);
        }

        // Branch-assigned Admin has role "Admin" but lacks the org-wide "sync:retry" scope -> 403 FORBIDDEN.
        var branchAdminJwt = SyncIntegrationTestSupport.IssueRealJwt(_factory.Services, branchAssignedAdmin.User, branchAssignedAdmin.AssignedBranchIds);
        using (var branchAdminRetryResp = await SyncIntegrationTestSupport.SendSyncRetryAsync(
            cloudClient,
            branchAdminJwt,
            conflictOp.OperationId,
            "Branch-assigned admin lacks sync:retry scope"))
        {
            await SyncIntegrationTestSupport.AssertApiErrorAsync(branchAdminRetryResp, HttpStatusCode.Forbidden, ErrorCode.FORBIDDEN.ToString());
        }

        // Pharmacist JWT -> 403 FORBIDDEN.
        var pharmacistJwt = SyncIntegrationTestSupport.IssueRealJwt(_factory.Services, pharmacist.User, pharmacist.AssignedBranchIds);
        using (var pharmRetryResp = await SyncIntegrationTestSupport.SendSyncRetryAsync(
            cloudClient,
            pharmacistJwt,
            conflictOp.OperationId,
            "Pharmacist cannot retry sync conflicts"))
        {
            await SyncIntegrationTestSupport.AssertApiErrorAsync(pharmRetryResp, HttpStatusCode.Forbidden, ErrorCode.FORBIDDEN.ToString());
        }

        // Anonymous request -> 401 UNAUTHORIZED.
        using (var anonRetryResp = await SyncIntegrationTestSupport.SendSyncRetryAsync(
            cloudClient,
            null,
            conflictOp.OperationId,
            "Anonymous retry attempt"))
        {
            await SyncIntegrationTestSupport.AssertApiErrorAsync(anonRetryResp, HttpStatusCode.Unauthorized, ErrorCode.UNAUTHORIZED.ToString());
        }
    }
}

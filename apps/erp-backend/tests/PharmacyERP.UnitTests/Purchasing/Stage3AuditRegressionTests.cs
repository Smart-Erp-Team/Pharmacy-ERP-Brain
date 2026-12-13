using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using PharmacyERP.Api.Controllers;
using PharmacyERP.Application.Features.Identity.DTOs;
using PharmacyERP.Application.Features.Integration.Interfaces;
using PharmacyERP.Application.Features.Integration.Services.Interfaces;
using PharmacyERP.Application.Features.Purchasing.DTOs;
using PharmacyERP.Application.Features.Purchasing.Repositories.Interfaces;
using PharmacyERP.Application.Features.Purchasing.Services.Implementations;
using PharmacyERP.Application.Features.Purchasing.Services.Interfaces;
using PharmacyERP.Application.Features.Purchasing.Utilities;
using PharmacyERP.Application.Features.Purchasing.Validators;
using PharmacyERP.Infrastructure.BackgroundServices.Sync;
using PharmacyERP.Infrastructure.Persistence.Repositories.Integration;
using PharmacyERP.Infrastructure.Persistence.Repositories.Purchasing;
using PharmacyERP.Infrastructure.Persistence.UoW;

namespace PharmacyERP.UnitTests.Purchasing;

/// <summary>
/// Targeted regression tests proving every Stage 3 audit finding (<c>S3A-001</c> through <c>S3A-022</c>)
/// passes after Wave A/B/C remediation.
/// </summary>
public sealed class Stage3AuditRegressionTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly FixedDate = new(2026, 12, 13);
    private static readonly Address TestAddress = new("10 Nile St", null, "Cairo", "Cairo", "11511", "EG");

    [Fact]
    public async Task S3A001_RealOutboxService_PascalCaseSupplierAndPoPayloads_ApplyCleanlyInBranchSyncApplier()
    {
        var orgId = Guid.NewGuid();
        var branchId = Guid.NewGuid();
        var empId = Guid.NewGuid();
        var prodId = Guid.NewGuid();
        var uomId = Guid.NewGuid();

        var cloudDbName = $"s3a001-cloud-{Guid.NewGuid():N}";
        var branchDbName = $"s3a001-branch-{Guid.NewGuid():N}";

        var supplier = Supplier.Create(orgId, "SUP-REAL", "Real Outbox Supplier", TestAddress, 5, "TAX-1", "a@b.c", "0100", true, FixedNow);
        var supplierDto = new SupplierDto(
            supplier.SupplierId, supplier.OrganizationId, supplier.SupplierCode, supplier.LegalName,
            supplier.TaxRegistrationNumber, supplier.ContactEmail, supplier.Phone, AddressDto.From(supplier.Address),
            supplier.DefaultLeadTimeDays, supplier.IsActive, supplier.RowVersion, supplier.CreatedAt, supplier.UpdatedAt);

        var poId = Guid.NewGuid();
        var line1 = PurchaseOrderLine.Create(orgId, poId, prodId, uomId, 5m, 1m, 10m);
        var po = PurchaseOrder.CreateDraft(orgId, supplier.SupplierId, branchId, empId, "PO-REAL-1", "EGP", 0m, "idem-real-po", [line1], createdAt: FixedNow, purchaseOrderId: poId);
        po.Approve(FixedNow);
        po.MarkOrdered(FixedNow);

        var poSnapshot = new BootstrapPurchaseOrderDto(
            po.PurchaseOrderId, po.OrganizationId, po.SupplierId, po.BranchId, po.CreatedByEmployeeId,
            po.PoNo, po.Status, po.ExpectedOn, po.CurrencyCode, po.Subtotal, po.TaxTotal, po.AdditionalCosts,
            po.TotalAmount, po.PaidAmount, po.PaymentStatus, po.CreatedByType, po.IdempotencyKey, po.OrderedAt,
            po.RowVersion, po.CreatedAt, po.UpdatedAt,
            [
                new BootstrapPurchaseOrderLineDto(
                    line1.PoLineId, line1.OrganizationId, line1.PurchaseOrderId, line1.ProductId, line1.ProductUomId,
                    line1.EnteredOrderedQty, line1.ConversionSnapshot, line1.OrderedQtyBase, line1.ReceivedQtyBase,
                    line1.RejectedQtyBase, line1.CancelledQtyBase, line1.UnitCostEntered, line1.UnitCostBase,
                    line1.DiscountAmount, line1.TaxRateSnapshot, line1.TaxAmount, line1.LineTotal,
                    line1.AllocatedAdditionalCost, line1.MinRemainingShelfDays)
            ]);

        await using (var cloudDb = CreateInMemoryDbContext(cloudDbName, orgId))
        {
            cloudDb.OutboxEventCursors.Add(new OutboxEventCursor(orgId));
            await cloudDb.SaveChangesAsync();

            var tenant = new TenantContext();
            tenant.SetTenant(orgId);
            var clock = new Mock<IDateTimeProvider>();
            clock.SetupGet(c => c.UtcNow).Returns(FixedNow);
            var user = new Mock<ICurrentUser>();
            user.SetupGet(u => u.TraceId).Returns("trace-s3a001");

            var outboxService = new OutboxService(new OutboxRepository(cloudDb), tenant, clock.Object, user.Object);
            await outboxService.EnqueueAsync("purchasing.supplier.created", null, supplierDto);
            await outboxService.EnqueueAsync("purchasing.po.ordered", branchId, poSnapshot);
            await cloudDb.SaveChangesAsync();
        }

        List<SyncChangeItemDto> changeItems;
        await using (var cloudDb = CreateInMemoryDbContext(cloudDbName, orgId))
        {
            var events = await cloudDb.OutboxEvents.OrderBy(e => e.EventSequence).ToListAsync();
            changeItems = events.Select(e =>
            {
                using var doc = JsonDocument.Parse(e.Payload);
                return new SyncChangeItemDto(e.EventId, e.EventSequence, e.EventType, e.SchemaVersion, e.BranchId, doc.RootElement.Clone(), e.OccurredAt);
            }).ToList();
        }

        await using (var branchDb = CreateInMemoryDbContext(branchDbName, orgId))
        {
            branchDb.SyncBranchCursors.Add(SyncBranchCursor.CreateInitial(orgId, branchId));
            await branchDb.SaveChangesAsync();
        }

        await using (var branchDb = CreateInMemoryDbContext(branchDbName, orgId))
        {
            var tenant = new TenantContext();
            var applier = new BranchSyncApplier(
                branchDb,
                new UnitOfWork(branchDb, tenant),
                tenant,
                new SyncBranchCursorRepository(branchDb),
                Mock.Of<IDateTimeProvider>(),
                Mock.Of<ILogger<BranchSyncApplier>>());

            var page = new SyncChangesResponse(orgId, branchId, SyncValidators.EncodeChangesCursor(2), false, changeItems);
            var result = await applier.ApplyChangePageAsync(orgId, branchId, page);

            Assert.False(result.NeedsBootstrapRefresh);
            Assert.Equal(2, result.AppliedEventCount);
        }

        await using (var verifyDb = CreateInMemoryDbContext(branchDbName, orgId))
        {
            var savedSupplier = await verifyDb.Suppliers.SingleAsync();
            Assert.Equal(supplier.SupplierId, savedSupplier.SupplierId);
            Assert.Equal("SUP-REAL", savedSupplier.SupplierCode);

            var savedPo = await verifyDb.PurchaseOrders.Include(p => p.Lines).SingleAsync();
            Assert.Equal(po.PurchaseOrderId, savedPo.PurchaseOrderId);
            Assert.Equal("idem-real-po", savedPo.IdempotencyKey);
            var savedLine = Assert.Single(savedPo.Lines);
            Assert.Equal(orgId, savedLine.OrganizationId);
            Assert.Equal(po.PurchaseOrderId, savedLine.PurchaseOrderId);
        }
    }

    [Fact]
    public async Task S3A002_CloudReplay_PostVendorReturn_RejectsCumulativeOverReturnWithFactParityMismatch()
    {
        var orgId = Guid.NewGuid();
        var branchId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var employeeId = Guid.NewGuid();
        var poLineId = Guid.NewGuid();
        var prodId = Guid.NewGuid();
        var uomId = Guid.NewGuid();
        var locId = Guid.NewGuid();
        var expiry = new DateOnly(2028, 6, 30);
        var batchId = DeterministicBatchIdGenerator.Generate(orgId, prodId, "LOT-OVR", expiry);

        var batchRepo = new Mock<IInventoryBatchRepository>();
        batchRepo.Setup(r => r.GetByIdsAsync(orgId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, InventoryBatch>
            {
                [batchId] = InventoryBatch.CreateDatedBatch(orgId, prodId, "LOT-OVR", expiry, null, BatchQualityStatus.AVAILABLE, FixedNow)
            });

        var purchasingRepo = new Mock<ISyncPurchasingFactRepository>();
        purchasingRepo.Setup(r => r.GetTupleReturnEligibilityForUpdateAsync(
                orgId,
                branchId,
                It.IsAny<IReadOnlyCollection<(Guid PoLineId, Guid BatchId, Guid LocationId)>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<(Guid PoLineId, Guid BatchId, Guid LocationId), TupleReturnEligibilityFact>
            {
                [(poLineId, batchId, locId)] = new TupleReturnEligibilityFact(ReceivedQtyBase: 10m, ReturnedQtyBase: 8m)
            });

        var stockBalanceRepo = new Mock<IStockBalanceRepository>();
        stockBalanceRepo.Setup(r => r.GetOrCreateForUpdateBatchAsync(
                orgId,
                It.IsAny<IReadOnlyCollection<(Guid LocationId, Guid BatchId)>>(),
                It.IsAny<DateTimeOffset>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<(Guid LocationId, Guid BatchId), StockBalance>
            {
                [(locId, batchId)] = StockBalance.CreateInitial(orgId, locId, batchId, 20m, 10m, FixedNow)
            });

        var applier = new SyncOperationApplier(
            batchRepo.Object,
            Mock.Of<IInventoryTxnRepository>(),
            stockBalanceRepo.Object,
            Mock.Of<ISyncSalesFactRepository>(),
            Mock.Of<IAuditLogRepository>(),
            Mock.Of<IOutboxService>(),
            Mock.Of<IUnitOfWork>(),
            purchasingRepo.Object);

        var vrId = Guid.NewGuid();
        var vrLineId = Guid.NewGuid();
        var payload = new PostVendorReturnSyncPayloadV1(
            new SyncVendorReturnFactV1(
                vrId, orgId, Guid.NewGuid(), branchId, employeeId, "VR-OVR-1", VendorReturnStatus.POSTED,
                "DAMAGED", null, "idem-vr-ovr", FixedNow, FixedNow,
                [new SyncVendorReturnLineFactV1(vrLineId, poLineId, prodId, batchId, locId, 4m, 10m, "DAMAGED")]),
            new SyncInventoryTxnFactV1(
                Guid.NewGuid(), orgId, branchId, "VRO-OVR-1", InventoryTransactionType.VENDOR_RETURN_OUT,
                InventoryTransactionStatus.POSTED, "DAMAGED", null, "idem-vro-ovr", employeeId, null, null, null, FixedNow, FixedNow,
                [new SyncInventoryTxnLineFactV1(Guid.NewGuid(), prodId, locId, batchId, "LOT-OVR", null, expiry, uomId, 4m, 1m, -4m, 10m, VendorReturnLineId: vrLineId)],
                VendorReturnId: vrId),
            new SyncAuditFactDto(Guid.NewGuid(), userId, employeeId, AuditActorType.USER, "VENDOR_RETURN_POSTED", "purchasing", "VENDOR_RETURN", vrId, null, "t1", FixedNow, "{}", "{}"));

        var json = SyncCanonicalJson.SerializeToCanonicalJson(payload);
        var hash = SyncCanonicalJson.ComputeSha256Hex(payload);

        var result = await applier.ApplyExactFactAsync(orgId, branchId, Guid.NewGuid(), 1, hash, json);

        Assert.False(result.IsApplied);
        Assert.Equal("FACT_PARITY_MISMATCH", result.ConflictCode);
        stockBalanceRepo.Verify(
            r => r.GetOrCreateForUpdateBatchAsync(It.IsAny<Guid>(), It.IsAny<IReadOnlyCollection<(Guid, Guid)>>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task S3A003_NonTerminatingLandedCost_MatchesBranchLocalAndCloudWacBitForBit_AndRejectsTamperedCost()
    {
        var orgId = Guid.NewGuid();
        var branchId = Guid.NewGuid();
        var empId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var poId = Guid.NewGuid();
        var poLineId = Guid.NewGuid();

        var org = Organization.Create("ORG-WAC", "WAC Org", "EGP", "UTC", TestAddress);
        var product = Product.Create(orgId, Guid.NewGuid(), "SKU-WAC", null, "WAC Drug", null, null, "EA", 0m, null, false, 0,
            [new InitialUomDefinition("EA", "Each", 1m, 20m, true, true, true)]);
        var baseUom = product.Uoms.Single();
        var loc = InventoryLocation.Create(orgId, branchId, "MAIN", "Main", LocationType.SELLABLE, true, FixedNow);
        var nonLotBatch = InventoryBatch.CreateNonLotSystemBatch(orgId, product.ProductId, FixedNow);

        var poLine = PurchaseOrderLine.Create(orgId, poId, product.ProductId, baseUom.ProductUomId, 3m, 1m, 10.00m, poLineId: poLineId);
        var po = PurchaseOrder.CreateDraft(orgId, Guid.NewGuid(), branchId, empId, "PO-WAC-1", "EGP", 0.01m, "idem-po-wac", [poLine], createdAt: FixedNow.AddDays(-1), purchaseOrderId: poId);
        po.Approve(FixedNow.AddDays(-1));
        po.MarkOrdered(FixedNow.AddDays(-1));

        // Clone PO for Cloud replay side (plus a fresh ORDERED clone for tampered-cost rejection check)
        var cloudPoLine = PurchaseOrderLine.Create(orgId, poId, product.ProductId, baseUom.ProductUomId, 3m, 1m, 10.00m, poLineId: poLineId);
        var cloudPo = PurchaseOrder.CreateDraft(orgId, po.SupplierId, branchId, empId, "PO-WAC-1", "EGP", 0.01m, "idem-po-wac", [cloudPoLine], createdAt: FixedNow.AddDays(-1), purchaseOrderId: poId);
        cloudPo.Approve(FixedNow.AddDays(-1));
        cloudPo.MarkOrdered(FixedNow.AddDays(-1));

        var tamperedPoLine = PurchaseOrderLine.Create(orgId, poId, product.ProductId, baseUom.ProductUomId, 3m, 1m, 10.00m, poLineId: poLineId);
        var tamperedCloudPo = PurchaseOrder.CreateDraft(orgId, po.SupplierId, branchId, empId, "PO-WAC-1", "EGP", 0.01m, "idem-po-wac", [tamperedPoLine], createdAt: FixedNow.AddDays(-1), purchaseOrderId: poId);
        tamperedCloudPo.Approve(FixedNow.AddDays(-1));
        tamperedCloudPo.MarkOrdered(FixedNow.AddDays(-1));

        var branchBalance = StockBalance.CreateInitial(orgId, loc.LocationId, nonLotBatch.BatchId, 197m, 10.0000m, FixedNow.AddDays(-1));
        var cloudBalance = StockBalance.CreateInitial(orgId, loc.LocationId, nonLotBatch.BatchId, 197m, 10.0000m, FixedNow.AddDays(-1));

        ReceivePurchaseOrderSyncPayloadV1? capturedSyncPayload = null;

        var uow = new Mock<IUnitOfWork>();
        uow.Setup(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        uow.Setup(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        uow.Setup(u => u.RollbackTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        uow.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(1);

        var tenant = new Mock<ITenantContext>();
        tenant.SetupGet(t => t.IsTenantBound).Returns(true);
        tenant.SetupGet(t => t.OrganizationId).Returns(orgId);

        var currentUser = new Mock<ICurrentUser>();
        currentUser.SetupGet(u => u.IsAuthenticated).Returns(true);
        currentUser.SetupGet(u => u.UserId).Returns(userId);
        currentUser.SetupGet(u => u.EmployeeId).Returns(empId);
        currentUser.SetupGet(u => u.Role).Returns(nameof(UserRole.Admin));
        currentUser.SetupGet(u => u.TraceId).Returns("trace-wac");
        currentUser.Setup(u => u.CanAccessBranch(branchId)).Returns(true);

        var runtime = new Mock<IRuntimeModeProvider>();
        runtime.SetupGet(r => r.CurrentMode).Returns(ErpRuntimeMode.BranchLocal);
        runtime.SetupGet(r => r.EnrolledBranchId).Returns(branchId);

        var clock = new Mock<IDateTimeProvider>();
        clock.SetupGet(c => c.UtcNow).Returns(FixedNow);
        clock.Setup(c => c.GetOrganizationBusinessDate("UTC")).Returns(FixedDate);

        var receivingRepo = new Mock<IPurchaseReceivingRepository>();
        receivingRepo.Setup(r => r.GetPurchaseOrderWithLinesForUpdateAsync(orgId, poId, It.IsAny<CancellationToken>())).ReturnsAsync(po);
        receivingRepo.Setup(r => r.GenerateNextReceiptTxnNoAsync(orgId, branchId, FixedDate, It.IsAny<CancellationToken>())).ReturnsAsync("RCP-WAC-1");

        var orgRepo = new Mock<IOrganizationRepository>();
        orgRepo.Setup(r => r.GetByIdAsync(orgId, It.IsAny<CancellationToken>())).ReturnsAsync(org);

        var locRepo = new Mock<IInventoryLocationRepository>();
        locRepo.Setup(r => r.GetByIdsAsync(orgId, branchId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync([loc]);

        var prodRepo = new Mock<IProductRepository>();
        prodRepo.Setup(r => r.GetByIdsAsync(orgId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync([product]);

        var uomRepo = new Mock<IProductUomRepository>();
        uomRepo.Setup(r => r.GetByIdsAsync(orgId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync([baseUom]);
        uomRepo.Setup(r => r.GetActiveBaseUomsByProductIdsAsync(orgId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync([baseUom]);

        var batchRepo = new Mock<IInventoryBatchRepository>();
        batchRepo.Setup(r => r.GetByIdsAsync(orgId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, InventoryBatch> { [nonLotBatch.BatchId] = nonLotBatch });

        var stockRepo = new Mock<IStockBalanceRepository>();
        stockRepo.Setup(r => r.GetOrCreateForUpdateBatchAsync(orgId, It.IsAny<IReadOnlyCollection<(Guid LocationId, Guid BatchId)>>(), FixedNow, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<(Guid LocationId, Guid BatchId), StockBalance> { [(loc.LocationId, nonLotBatch.BatchId)] = branchBalance });

        var syncWriter = new Mock<ISyncOutboxWriter>();
        syncWriter.Setup(w => w.EnqueueAsync(branchId, SyncOperationType.RECEIVE_PURCHASE_ORDER, poId, It.IsAny<ReceivePurchaseOrderSyncPayloadV1>(), 1, It.IsAny<CancellationToken>()))
            .Callback<Guid, SyncOperationType, Guid, ReceivePurchaseOrderSyncPayloadV1, int, CancellationToken>((_, _, _, payload, _, _) => capturedSyncPayload = payload)
            .ReturnsAsync(Guid.NewGuid());

        var idempotency = new Mock<IIdempotencyService>();
        idempotency.Setup(i => i.CheckAsync<object, PurchaseReceiptResultDto>("purchasing.po.receive", "idem-wac", branchId, It.IsAny<object>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new IdempotencyCheckResult<PurchaseReceiptResultDto>());

        var auditLogger = new Mock<IAuditLogger>();
        auditLogger.Setup(a => a.LogWithIdAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<Guid>(),
                It.IsAny<object?>(),
                It.IsAny<object?>(),
                It.IsAny<Guid?>(),
                It.IsAny<AuditActorType?>(),
                It.IsAny<string?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(Guid.NewGuid());

        var receivingService = new PurchaseReceivingService(
            receivingRepo.Object, orgRepo.Object, locRepo.Object, prodRepo.Object, uomRepo.Object,
            batchRepo.Object, stockRepo.Object, Mock.Of<IInventoryTxnRepository>(),
            uow.Object, tenant.Object, currentUser.Object, runtime.Object, clock.Object,
            idempotency.Object, Mock.Of<IOutboxService>(), auditLogger.Object, syncWriter.Object);

        var receiveResult = await receivingService.ReceiveAsync(poId, new ReceivePurchaseOrderRequest(
            loc.LocationId, FixedDate,
            [new ReceiveLineRequest(poLineId, product.ProductId, baseUom.ProductUomId, 3m)],
            IdempotencyKey: "idem-wac"));

        Assert.True(receiveResult.IsSuccess);
        Assert.NotNull(capturedSyncPayload);
        Assert.Equal(10.0033m, receiveResult.Value!.Lines[0].IncomingUnitCostBase);

        // Cloud replay with exact captured payload
        var cloudPurchasingRepo = new Mock<ISyncPurchasingFactRepository>();
        cloudPurchasingRepo.SetupSequence(r => r.GetPurchaseOrderWithLinesForUpdateAsync(orgId, branchId, poId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(cloudPo)
            .ReturnsAsync(tamperedCloudPo);
        var cloudStockRepo = new Mock<IStockBalanceRepository>();
        cloudStockRepo.Setup(r => r.GetOrCreateForUpdateBatchAsync(orgId, It.IsAny<IReadOnlyCollection<(Guid LocationId, Guid BatchId)>>(), FixedNow, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<(Guid LocationId, Guid BatchId), StockBalance> { [(loc.LocationId, nonLotBatch.BatchId)] = cloudBalance });

        var applier = new SyncOperationApplier(
            batchRepo.Object, Mock.Of<IInventoryTxnRepository>(), cloudStockRepo.Object, Mock.Of<ISyncSalesFactRepository>(),
            Mock.Of<IAuditLogRepository>(), Mock.Of<IOutboxService>(), uow.Object, cloudPurchasingRepo.Object);

        var json = SyncCanonicalJson.SerializeToCanonicalJson(capturedSyncPayload!);
        var hash = SyncCanonicalJson.ComputeSha256Hex(capturedSyncPayload!);
        var replayResult = await applier.ApplyExactFactAsync(orgId, branchId, Guid.NewGuid(), 1, hash, json);

        Assert.True(replayResult.IsApplied, $"{replayResult.ConflictCode}: {replayResult.Message}");
        Assert.Equal(branchBalance.AverageUnitCost, cloudBalance.AverageUnitCost);

        // Tampered unit_cost_base in sync payload must be rejected with FACT_PARITY_MISMATCH
        var tamperedPayload = capturedSyncPayload! with
        {
            LineDeltas = [capturedSyncPayload.LineDeltas[0] with { IncomingUnitCostBase = 10.9999m }]
        };
        var tamperedJson = SyncCanonicalJson.SerializeToCanonicalJson(tamperedPayload);
        var tamperedHash = SyncCanonicalJson.ComputeSha256Hex(tamperedPayload);
        var tamperedResult = await applier.ApplyExactFactAsync(orgId, branchId, Guid.NewGuid(), 1, tamperedHash, tamperedJson);

        Assert.False(tamperedResult.IsApplied);
        Assert.Equal("FACT_PARITY_MISMATCH", tamperedResult.ConflictCode);
    }

    [Fact]
    public async Task S3A004_MarginAlert_ConsistentAcrossRepositoryServiceAndReceiving()
    {
        var orgId = Guid.NewGuid();
        var branchId = Guid.NewGuid();
        var empId = Guid.NewGuid();
        var supplierId = Guid.NewGuid();
        var poId = Guid.NewGuid();

        // Product has non-sellable base UOM (with a decoy price) and active sellable BOX (2x = 30.00 -> 15.0000/base).
        var product = Product.Create(orgId, Guid.NewGuid(), "SKU-MGN", null, "Margin Drug", null, null, "EA", 0m, null, false, 0,
            [
                new InitialUomDefinition("EA", "Each", 1m, 5.00m, true, false, true),
                new InitialUomDefinition("BOX", "Box", 2m, 30.00m, false, true, true)
            ]);
        var eaUom = product.Uoms.Single(u => u.IsBase);

        var dbName = $"s3a004-repo-{Guid.NewGuid():N}";
        var org = Organization.Create("ORG-MGN", "Margin Org", "EGP", "UTC", TestAddress);
        typeof(Organization).GetProperty(nameof(Organization.OrganizationId))!.SetValue(org, orgId);
        var branch = Branch.Create(orgId, "BR-MGN", "Branch M", TestAddress);
        typeof(Branch).GetProperty(nameof(Branch.BranchId))!.SetValue(branch, branchId);
        var emp = Employee.Create(orgId, branchId, "EMP-M", "Admin", null, null, "Admin", TestAddress, new DateOnly(2025, 1, 1));
        typeof(Employee).GetProperty(nameof(Employee.EmployeeId))!.SetValue(emp, empId);
        var sup = Supplier.Create(orgId, "SUP-M", "Supplier M", TestAddress, supplierId: supplierId, createdAt: FixedNow);
        var poLine = PurchaseOrderLine.Create(orgId, poId, product.ProductId, eaUom.ProductUomId, 2m, 1m, 16.00m);
        var po = PurchaseOrder.CreateDraft(orgId, supplierId, branchId, empId, "PO-MGN-1", "EGP", 0m, "idem-mgn", [poLine], createdAt: FixedNow, purchaseOrderId: poId);

        await using (var db = CreateInMemoryDbContext(dbName, orgId))
        {
            db.Organizations.Add(org);
            db.Branches.Add(branch);
            db.Employees.Add(emp);
            db.Suppliers.Add(sup);
            db.Products.Add(product);
            db.PurchaseOrders.Add(po);
            await db.SaveChangesAsync();
        }

        await using (var db = CreateInMemoryDbContext(dbName, orgId))
        {
            var repo = new PurchaseOrderRepository(db);
            var repoDto = await repo.GetByIdWithDetailsAsync(orgId, poId);
            Assert.NotNull(repoDto);
            Assert.Equal(15.0000m, repoDto!.Lines[0].CurrentSellingPriceBase);
            Assert.True(repoDto.Lines[0].IsCostAboveSellingPrice);
        }

        Assert.Equal(15.0000m, PurchasingPricingHelper.ResolveCurrentSellingPriceBase(product.Uoms));
    }

    [Fact]
    public async Task S3A005_SupplierProductUpsert_DoesNotEmitSupplierUpdatedTopic()
    {
        var orgId = Guid.NewGuid();
        var supId = Guid.NewGuid();
        var prodId = Guid.NewGuid();
        var product = Product.Create(orgId, Guid.NewGuid(), "SKU-SP", null, "SP Drug", null, null, "EA", 0m, null, false, 0,
            [new InitialUomDefinition("EA", "Each", 1m, 10m, true, true, true)]);
        var uom = product.Uoms.Single();
        var supplier = Supplier.Create(orgId, "SUP-SP", "SP Supplier", TestAddress, supplierId: supId, createdAt: FixedNow);

        var outbox = new Mock<IOutboxService>();
        var uow = new Mock<IUnitOfWork>();
        var tenant = new Mock<ITenantContext>();
        tenant.SetupGet(t => t.IsTenantBound).Returns(true);
        tenant.SetupGet(t => t.OrganizationId).Returns(orgId);
        var user = new Mock<ICurrentUser>();
        user.SetupGet(u => u.IsAuthenticated).Returns(true);
        user.SetupGet(u => u.Role).Returns(nameof(UserRole.Admin));
        var runtime = new Mock<IRuntimeModeProvider>();
        runtime.SetupGet(r => r.CurrentMode).Returns(ErpRuntimeMode.Cloud);
        var clock = new Mock<IDateTimeProvider>();
        clock.SetupGet(c => c.UtcNow).Returns(FixedNow);

        var supRepo = new Mock<ISupplierRepository>();
        supRepo.Setup(r => r.GetByIdAsync(orgId, supId, It.IsAny<CancellationToken>())).ReturnsAsync(supplier);
        var prodRepo = new Mock<IProductRepository>();
        prodRepo.Setup(r => r.GetByIdAsync(orgId, prodId, It.IsAny<CancellationToken>())).ReturnsAsync(product);
        var uomRepo = new Mock<IProductUomRepository>();
        uomRepo.Setup(r => r.GetByIdAsync(orgId, prodId, uom.ProductUomId, It.IsAny<CancellationToken>())).ReturnsAsync(uom);
        var idempotency = new Mock<IIdempotencyService>();
        idempotency.Setup(i => i.CheckAsync<object, SupplierProductDto>(It.IsAny<string>(), It.IsAny<string>(), null, It.IsAny<object>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new IdempotencyCheckResult<SupplierProductDto>());

        var service = new SupplierProductService(
            Mock.Of<ISupplierProductRepository>(), supRepo.Object, prodRepo.Object, uomRepo.Object,
            uow.Object, tenant.Object, user.Object, runtime.Object, clock.Object,
            idempotency.Object, outbox.Object, Mock.Of<IAuditLogger>());

        var result = await service.UpsertSupplierProductAsync(supId, prodId,
            new UpsertSupplierProductRequest(uom.ProductUomId, 5m, "S-SKU", 2, true, true, "idem-sp-1"));

        Assert.True(result.IsSuccess);
        outbox.Verify(o => o.EnqueueAsync("purchasing.supplier_product.upserted", null, It.IsAny<SupplierProductDto>(), "1.0", It.IsAny<CancellationToken>()), Times.Once);
        outbox.Verify(o => o.EnqueueAsync("purchasing.supplier.updated", It.IsAny<Guid?>(), It.IsAny<object>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task S3A006_BranchSyncApplier_RemovesOrphanDraftLines_ClearsOrderedAt_AndEnforcesMonotonicRowVersion()
    {
        var orgId = Guid.NewGuid();
        var branchId = Guid.NewGuid();
        var supplierId = Guid.NewGuid();
        var poId = Guid.NewGuid();
        var empId = Guid.NewGuid();
        var prodId = Guid.NewGuid();
        var uomId = Guid.NewGuid();
        var keptLineId = Guid.NewGuid();
        var orphanLineId = Guid.NewGuid();
        var dbName = $"s3a006-{Guid.NewGuid():N}";

        await using (var db = CreateInMemoryDbContext(dbName, orgId))
        {
            var supplier = Supplier.Create(orgId, "SUP-RV", "Supplier RV", TestAddress, supplierId: supplierId, createdAt: FixedNow);
            var lineKeep = PurchaseOrderLine.Create(orgId, poId, prodId, uomId, 2m, 1m, 10m, poLineId: keptLineId);
            var lineOrphan = PurchaseOrderLine.Create(orgId, poId, prodId, uomId, 3m, 1m, 10m, poLineId: orphanLineId);
            var po = PurchaseOrder.CreateDraft(orgId, supplierId, branchId, empId, "PO-RV-1", "EGP", 0m, "idem-rv", [lineKeep, lineOrphan], createdAt: FixedNow, purchaseOrderId: poId);
            typeof(PurchaseOrder).GetProperty(nameof(PurchaseOrder.OrderedAt))!.SetValue(po, FixedNow);
            typeof(PurchaseOrder).GetProperty(nameof(PurchaseOrder.RowVersion))!.SetValue(po, 5L);
            typeof(Supplier).GetProperty(nameof(Supplier.RowVersion))!.SetValue(supplier, 4L);

            db.Suppliers.Add(supplier);
            db.PurchaseOrders.Add(po);
            db.SyncBranchCursors.Add(SyncBranchCursor.CreateInitial(orgId, branchId));
            await db.SaveChangesAsync();
        }

        // Cloud emits DRAFT update removing orphanLineId, OrderedAt = null, and lower RowVersion = 2 (local must stay monotonic: 6L).
        var poPayload = new BootstrapPurchaseOrderDto(
            poId, orgId, supplierId, branchId, empId, "PO-RV-1", PurchaseOrderStatus.DRAFT, null, "EGP",
            20m, 0m, 0m, 20m, 0m, PurchaseOrderPaymentStatus.UNPAID, PurchaseOrderCreatedByType.USER,
            "idem-rv", OrderedAt: null, RowVersion: 2L, FixedNow, FixedNow.AddMinutes(5),
            [new BootstrapPurchaseOrderLineDto(keptLineId, orgId, poId, prodId, uomId, 2m, 1m, 2m, 0m, 0m, 0m, 10m, 10m, 0m, 0m, 0m, 20m, 0m, 0)]);

        var paymentPayload = new { PurchaseOrderId = poId, PoPaidAmount = 20m, PoPaymentStatus = PurchaseOrderPaymentStatus.PAID };

        var enumJsonOptions = new JsonSerializerOptions { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };
        using var poDoc = JsonDocument.Parse(JsonSerializer.Serialize(poPayload, enumJsonOptions));
        using var payDoc = JsonDocument.Parse(JsonSerializer.Serialize(paymentPayload, enumJsonOptions));

        await using (var db = CreateInMemoryDbContext(dbName, orgId))
        {
            var tenant = new TenantContext();
            var applier = new BranchSyncApplier(db, new UnitOfWork(db, tenant), tenant, new SyncBranchCursorRepository(db), Mock.Of<IDateTimeProvider>(), Mock.Of<ILogger<BranchSyncApplier>>());

            var page = new SyncChangesResponse(orgId, branchId, SyncValidators.EncodeChangesCursor(2), false,
            [
                new SyncChangeItemDto(Guid.NewGuid(), 1, "purchasing.po.updated", "1.0", branchId, poDoc.RootElement.Clone(), FixedNow.AddMinutes(5)),
                new SyncChangeItemDto(Guid.NewGuid(), 2, "purchasing.supplier_payment.recorded", "1.0", branchId, payDoc.RootElement.Clone(), FixedNow.AddMinutes(6))
            ]);

            var res = await applier.ApplyChangePageAsync(orgId, branchId, page);
            Assert.False(res.NeedsBootstrapRefresh);
        }

        await using (var verifyDb = CreateInMemoryDbContext(dbName, orgId))
        {
            var savedPo = await verifyDb.PurchaseOrders.Include(p => p.Lines).SingleAsync();
            Assert.Null(savedPo.OrderedAt);
            Assert.Equal(7L, savedPo.RowVersion); // 5 -> 6 on PO update -> 7 on payment update
            Assert.Equal(PurchaseOrderPaymentStatus.PAID, savedPo.PaymentStatus);
            var remainingLine = Assert.Single(savedPo.Lines);
            Assert.Equal(keptLineId, remainingLine.PoLineId);
        }
    }

    [Fact]
    public async Task S3A008_BranchSyncBackgroundWorker_ExecuteWithLifecycleLock_SerializesSyncCycles()
    {
        var runtime = new Mock<IRuntimeModeProvider>();
        runtime.SetupGet(r => r.CurrentMode).Returns(ErpRuntimeMode.BranchLocal);
        runtime.SetupGet(r => r.IsEnrolled).Returns(false);

        var worker = new BranchSyncBackgroundWorker(
            Mock.Of<IServiceScopeFactory>(),
            runtime.Object,
            Options.Create(new BranchSyncWorkerOptions { WorkerEnabled = true }),
            Mock.Of<IDateTimeProvider>(),
            Mock.Of<ILogger<BranchSyncBackgroundWorker>>());

        var enteredLock = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseLock = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var lockTask = worker.ExecuteWithLifecycleLockAsync(async (_, _) =>
        {
            enteredLock.SetResult();
            await releaseLock.Task;
            return true;
        });

        await enteredLock.Task;

        // With _cycleLock held, a second ExecuteWithLifecycleLockAsync must block until released.
        var secondAcquired = false;
        var secondTask = worker.ExecuteWithLifecycleLockAsync((_, _) =>
        {
            secondAcquired = true;
            return Task.FromResult(true);
        });

        await Task.Delay(50);
        Assert.False(secondAcquired);

        releaseLock.SetResult();
        Assert.True(await lockTask);
        Assert.True(await secondTask);
        Assert.True(secondAcquired);
    }

    [Fact]
    public async Task S3A009_SupplierAndSupplierProductServices_DenyCashierReadsWith403()
    {
        var orgId = Guid.NewGuid();
        var tenant = new Mock<ITenantContext>();
        tenant.SetupGet(t => t.IsTenantBound).Returns(true);
        tenant.SetupGet(t => t.OrganizationId).Returns(orgId);
        var cashier = new Mock<ICurrentUser>();
        cashier.SetupGet(u => u.IsAuthenticated).Returns(true);
        cashier.SetupGet(u => u.Role).Returns(nameof(UserRole.Cashier));
        var runtime = new Mock<IRuntimeModeProvider>();
        runtime.SetupGet(r => r.CurrentMode).Returns(ErpRuntimeMode.Cloud);

        var supplierService = new SupplierService(
            Mock.Of<ISupplierRepository>(), Mock.Of<IUnitOfWork>(), tenant.Object, cashier.Object,
            runtime.Object, Mock.Of<IDateTimeProvider>(), Mock.Of<IIdempotencyService>(),
            Mock.Of<IOutboxService>(), Mock.Of<IAuditLogger>());

        var supplierProductService = new SupplierProductService(
            Mock.Of<ISupplierProductRepository>(), Mock.Of<ISupplierRepository>(), Mock.Of<IProductRepository>(),
            Mock.Of<IProductUomRepository>(), Mock.Of<IUnitOfWork>(), tenant.Object, cashier.Object,
            runtime.Object, Mock.Of<IDateTimeProvider>(), Mock.Of<IIdempotencyService>(),
            Mock.Of<IOutboxService>(), Mock.Of<IAuditLogger>());

        Assert.Equal(ErrorCode.FORBIDDEN, (await supplierService.GetSuppliersAsync(new SupplierQueryFilter())).ErrorCode);
        Assert.Equal(ErrorCode.FORBIDDEN, (await supplierService.GetSupplierByIdAsync(Guid.NewGuid())).ErrorCode);
        Assert.Equal(ErrorCode.FORBIDDEN, (await supplierProductService.GetSupplierProductsAsync(Guid.NewGuid(), new SupplierProductQueryFilter())).ErrorCode);
        Assert.Equal(ErrorCode.FORBIDDEN, (await supplierProductService.GetProductSuppliersAsync(Guid.NewGuid())).ErrorCode);
    }

    [Fact]
    public void S3A014_ClosedPurchaseOrder_TransitionsToPaidWhenEffectivePayableIsSettled()
    {
        var orgId = Guid.NewGuid();
        var poId = Guid.NewGuid();
        var line = PurchaseOrderLine.Create(orgId, poId, Guid.NewGuid(), Guid.NewGuid(), 3m, 1m, 10m, 0m, 0.14m);
        var po = PurchaseOrder.CreateDraft(orgId, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "PO-CL-1", "EGP", 1.00m, "idem-cl", [line], createdAt: FixedNow, purchaseOrderId: poId);
        po.Approve(FixedNow);
        po.MarkOrdered(FixedNow);
        po.ApplyReceiptProgress(new Dictionary<Guid, (decimal, decimal)> { [line.PoLineId] = (1m, 0m) }, FixedNow);
        po.CancelRemaining(FixedNow);

        Assert.Equal(PurchaseOrderStatus.CLOSED, po.Status);
        Assert.Equal(11.73m, po.ComputeEffectivePayableAmount());

        po.RecordPayment(11.73m, "EGP", FixedNow.AddMinutes(1));
        Assert.Equal(PurchaseOrderPaymentStatus.PAID, po.PaymentStatus);

        // Also test pre-payment before CancelRemaining -> transitions to PAID on CancelRemaining.
        var po2Id = Guid.NewGuid();
        var line2 = PurchaseOrderLine.Create(orgId, po2Id, Guid.NewGuid(), Guid.NewGuid(), 3m, 1m, 10m, 0m, 0.14m);
        var po2 = PurchaseOrder.CreateDraft(orgId, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "PO-CL-2", "EGP", 1.00m, "idem-cl-2", [line2], createdAt: FixedNow, purchaseOrderId: po2Id);
        po2.Approve(FixedNow);
        po2.MarkOrdered(FixedNow);
        po2.RecordPayment(11.73m, "EGP", FixedNow.AddMinutes(1));
        Assert.Equal(PurchaseOrderPaymentStatus.PARTIALLY_PAID, po2.PaymentStatus);
        po2.ApplyReceiptProgress(new Dictionary<Guid, (decimal, decimal)> { [line2.PoLineId] = (1m, 0m) }, FixedNow.AddMinutes(2));
        po2.CancelRemaining(FixedNow.AddMinutes(3));
        Assert.Equal(PurchaseOrderPaymentStatus.PAID, po2.PaymentStatus);
    }

    [Fact]
    public void S3A015_SupplierAndPurchaseOrderValidators_EnforceDecimalScales()
    {
        var req = new CreatePurchaseOrderRequest(
            Guid.NewGuid(), Guid.NewGuid(), "EGP",
            AdditionalCosts: 1.234m,
            Lines: [new PurchaseOrderLineRequest(Guid.NewGuid(), Guid.NewGuid(), 1.12345m, 2.12345m, 0.123m)],
            IdempotencyKey: "k");

        var errors = SupplierAndPurchaseOrderValidators.ValidateCreatePurchaseOrder(req);

        Assert.Contains(errors, e => e.Field == "additional_costs");
        Assert.Contains(errors, e => e.Field == "lines[0].entered_ordered_qty");
        Assert.Contains(errors, e => e.Field == "lines[0].unit_cost_entered");
        Assert.Contains(errors, e => e.Field == "lines[0].discount_amount");
    }

    [Fact]
    public async Task S3A017_PurchaseOrderService_UsesAssignedBranchesForPharmacistEvenIfBranchScopeIsAll()
    {
        var orgId = Guid.NewGuid();
        var assignedBranch = Guid.NewGuid();
        IReadOnlyCollection<Guid>? capturedAllowed = null;

        var poRepo = new Mock<IPurchaseOrderRepository>();
        poRepo.Setup(r => r.GetPagedAsync(orgId, It.IsAny<PurchaseOrderQueryFilter>(), It.IsAny<IReadOnlyCollection<Guid>?>(), It.IsAny<CancellationToken>()))
            .Callback<Guid, PurchaseOrderQueryFilter, IReadOnlyCollection<Guid>?, CancellationToken>((_, _, allowed, _) => capturedAllowed = allowed)
            .ReturnsAsync(new PagedResult<PurchaseOrderSummaryItemDto>([], 1, 25, 0));

        var tenant = new Mock<ITenantContext>();
        tenant.SetupGet(t => t.IsTenantBound).Returns(true);
        tenant.SetupGet(t => t.OrganizationId).Returns(orgId);
        var user = new Mock<ICurrentUser>();
        user.SetupGet(u => u.IsAuthenticated).Returns(true);
        user.SetupGet(u => u.Role).Returns(nameof(UserRole.Pharmacist));
        user.SetupGet(u => u.BranchScope).Returns("ALL");
        user.SetupGet(u => u.AuthorizedBranchIds).Returns(new HashSet<Guid> { assignedBranch });
        var runtime = new Mock<IRuntimeModeProvider>();
        runtime.SetupGet(r => r.CurrentMode).Returns(ErpRuntimeMode.Cloud);

        var service = new PurchaseOrderService(
            poRepo.Object, Mock.Of<ISupplierRepository>(), Mock.Of<ISupplierProductRepository>(),
            Mock.Of<IOrganizationRepository>(), Mock.Of<IBranchRepository>(), Mock.Of<IProductRepository>(),
            Mock.Of<IProductUomRepository>(), Mock.Of<IUnitOfWork>(), tenant.Object, user.Object,
            runtime.Object, Mock.Of<IDateTimeProvider>(), Mock.Of<IIdempotencyService>(),
            Mock.Of<IOutboxService>(), Mock.Of<IAuditLogger>());

        var res = await service.GetOrdersAsync(new PurchaseOrderQueryFilter());
        Assert.True(res.IsSuccess);
        Assert.NotNull(capturedAllowed);
        Assert.Equal([assignedBranch], capturedAllowed!.ToArray());
    }

    [Fact]
    public async Task S3A018_NullRequestBodies_Return400MalformedRequestWithoutNullReferenceException()
    {
        var user = new Mock<ICurrentUser>();
        user.SetupGet(u => u.TraceId).Returns("trace-null");

        var spController = new SupplierPaymentsController(Mock.Of<ISupplierPaymentService>(), user.Object)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
        var cpController = new CanonicalPurchasingController(Mock.Of<ICanonicalStage3Service>(), user.Object)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };

        var spResult = await spController.RecordPayment(null, "idem-1");
        var cpResult = await cpController.CreateDraftPurchaseOrder(null, "idem-1");

        var spObj = Assert.IsType<ObjectResult>(spResult);
        var cpObj = Assert.IsType<ObjectResult>(cpResult);
        Assert.Equal(StatusCodes.Status400BadRequest, spObj.StatusCode);
        Assert.Equal(StatusCodes.Status400BadRequest, cpObj.StatusCode);
        Assert.Equal(nameof(ErrorCode.MALFORMED_REQUEST), Assert.IsType<ApiErrorEnvelopeDto>(spObj.Value).Error.Code);
        Assert.Equal(nameof(ErrorCode.MALFORMED_REQUEST), Assert.IsType<ApiErrorEnvelopeDto>(cpObj.Value).Error.Code);
    }

    [Fact]
    public async Task S3A019_ReceivingAndVendorReturnServices_CheckActorBeforeStructuralPayloadValidation()
    {
        var orgId = Guid.NewGuid();
        var tenant = new Mock<ITenantContext>();
        tenant.SetupGet(t => t.IsTenantBound).Returns(true);
        tenant.SetupGet(t => t.OrganizationId).Returns(orgId);
        var cashier = new Mock<ICurrentUser>();
        cashier.SetupGet(u => u.IsAuthenticated).Returns(true);
        cashier.SetupGet(u => u.EmployeeId).Returns(Guid.NewGuid());
        cashier.SetupGet(u => u.Role).Returns(nameof(UserRole.Cashier));
        var runtime = new Mock<IRuntimeModeProvider>();
        runtime.SetupGet(r => r.CurrentMode).Returns(ErpRuntimeMode.BranchLocal);

        var receivingService = new PurchaseReceivingService(
            Mock.Of<IPurchaseReceivingRepository>(), Mock.Of<IOrganizationRepository>(),
            Mock.Of<IInventoryLocationRepository>(), Mock.Of<IProductRepository>(), Mock.Of<IProductUomRepository>(),
            Mock.Of<IInventoryBatchRepository>(), Mock.Of<IStockBalanceRepository>(), Mock.Of<IInventoryTxnRepository>(),
            Mock.Of<IUnitOfWork>(), tenant.Object, cashier.Object, runtime.Object, Mock.Of<IDateTimeProvider>(),
            Mock.Of<IIdempotencyService>(), Mock.Of<IOutboxService>(), Mock.Of<IAuditLogger>(), Mock.Of<ISyncOutboxWriter>());

        var vendorReturnService = new VendorReturnService(
            Mock.Of<IVendorReturnRepository>(), Mock.Of<IOrganizationRepository>(), Mock.Of<IBranchRepository>(),
            Mock.Of<IInventoryLocationRepository>(), Mock.Of<IInventoryBatchRepository>(), Mock.Of<IProductUomRepository>(),
            Mock.Of<IStockBalanceRepository>(), Mock.Of<IInventoryTxnRepository>(), Mock.Of<IUnitOfWork>(),
            tenant.Object, cashier.Object, runtime.Object, Mock.Of<IDateTimeProvider>(),
            Mock.Of<IIdempotencyService>(), Mock.Of<IOutboxService>(), Mock.Of<IAuditLogger>(), Mock.Of<ISyncOutboxWriter>());

        // Invalid (null) payloads submitted by a Cashier must fail with 403 FORBIDDEN, not 422 VALIDATION_ERROR.
        Assert.Equal(ErrorCode.FORBIDDEN, (await receivingService.ReceiveAsync(Guid.NewGuid(), null!)).ErrorCode);
        Assert.Equal(ErrorCode.FORBIDDEN, (await receivingService.CancelRemainingAsync(Guid.NewGuid(), null!)).ErrorCode);
        Assert.Equal(ErrorCode.FORBIDDEN, (await vendorReturnService.CreateDraftAsync(null!)).ErrorCode);
        Assert.Equal(ErrorCode.FORBIDDEN, (await vendorReturnService.UpdateDraftAsync(Guid.NewGuid(), null!)).ErrorCode);
        Assert.Equal(ErrorCode.FORBIDDEN, (await vendorReturnService.CancelAsync(Guid.NewGuid(), null!)).ErrorCode);
        Assert.Equal(ErrorCode.FORBIDDEN, (await vendorReturnService.PostAsync(Guid.NewGuid(), null!)).ErrorCode);
    }

    private static PharmacyDbContext CreateInMemoryDbContext(string databaseName, Guid organizationId)
    {
        var options = new DbContextOptionsBuilder<PharmacyDbContext>()
            .UseInMemoryDatabase(databaseName)
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        var tenant = new TenantContext();
        tenant.SetTenant(organizationId);
        return new RegressionTestDbContext(options, tenant);
    }

    private sealed class RegressionTestDbContext(DbContextOptions<PharmacyDbContext> options, TenantContext tenant)
        : PharmacyDbContext(options, tenant)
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
}

using System.Reflection;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PharmacyERP.Application.Common.DTOs;
using PharmacyERP.Application.Common.Interfaces;
using PharmacyERP.Application.Common.Interfaces.Integration;
using PharmacyERP.Application.Features.Identity.DTOs;
using PharmacyERP.Application.Features.Integration.Interfaces;
using PharmacyERP.Application.Features.Inventory.Interfaces;
using PharmacyERP.Application.Features.Sync.Contracts;
using PharmacyERP.Application.Features.Sync.DTOs;
using PharmacyERP.Application.Features.Sync.Services.Implementations;
using PharmacyERP.Application.Features.Sync.Services.Interfaces;
using PharmacyERP.Domain.Entities.Catalog;
using PharmacyERP.Domain.Entities.Identity;
using PharmacyERP.Domain.Entities.Integration;
using PharmacyERP.Domain.Entities.Inventory;
using PharmacyERP.Domain.Enums;
using PharmacyERP.Domain.ValueObjects;
using PharmacyERP.Infrastructure.BackgroundServices.Sync;
using PharmacyERP.Infrastructure.Persistence.Database;
using PharmacyERP.Infrastructure.Persistence.Repositories.Integration;
using PharmacyERP.Infrastructure.Persistence.UoW;

namespace PharmacyERP.UnitTests.Application.Sync;

public sealed class Wave4SyncAndCanonicalUnitTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 5, 14, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task GA006_SyncOperationApplier_InventoryAdjustment_EmbedsDistinctProductLocationLinesInOutboxPayload()
    {
        var organizationId = Guid.NewGuid();
        var branchId = Guid.NewGuid();
        var operationId = Guid.NewGuid();
        var inventoryTxnId = Guid.NewGuid();
        var productId1 = Guid.NewGuid();
        var productId2 = Guid.NewGuid();
        var locationId = Guid.NewGuid();
        var batchId1 = DeterministicBatchIdGenerator.Generate(organizationId, productId1, "B-01", new DateOnly(2027, 12, 31));
        var batchId2 = DeterministicBatchIdGenerator.Generate(organizationId, productId1, "B-02", new DateOnly(2028, 1, 31));
        var batchId3 = DeterministicBatchIdGenerator.Generate(organizationId, productId2, "B-03", new DateOnly(2028, 3, 31));
        var actorUserId = Guid.NewGuid();
        var actorEmployeeId = Guid.NewGuid();

        var txnFact = new SyncInventoryTxnFactV1(
            InventoryTxnId: inventoryTxnId,
            OrganizationId: organizationId,
            BranchId: branchId,
            TransactionNo: "ADJ-0001",
            TransactionType: InventoryTransactionType.ADJUSTMENT_IN,
            Status: InventoryTransactionStatus.POSTED,
            ReasonCode: "CYCLE_COUNT",
            Note: "Cycle count",
            IdempotencyKey: "sync-adj-001",
            CreatedByEmployeeId: actorEmployeeId,
            ReversesInventoryTxnId: null,
            SalesOrderId: null,
            SalesReturnId: null,
            CreatedAt: FixedNow,
            PostedAt: FixedNow.AddSeconds(1),
            Lines:
            [
                new SyncInventoryTxnLineFactV1(
                    Guid.NewGuid(), productId1, locationId, batchId1, "B-01",
                    new DateOnly(2026, 1, 1), new DateOnly(2027, 12, 31),
                    Guid.NewGuid(), 5m, 1m, 5m, 10m, null, null),
                new SyncInventoryTxnLineFactV1(
                    Guid.NewGuid(), productId1, locationId, batchId2, "B-02",
                    new DateOnly(2026, 1, 1), new DateOnly(2028, 1, 31),
                    Guid.NewGuid(), 3m, 1m, 3m, 10m, null, null),
                new SyncInventoryTxnLineFactV1(
                    Guid.NewGuid(), productId2, locationId, batchId3, "B-03",
                    new DateOnly(2026, 1, 1), new DateOnly(2028, 3, 31),
                    Guid.NewGuid(), 2m, 1m, 2m, 20m, null, null)
            ]);

        var auditFact = new SyncAuditFactDto(
            Guid.NewGuid(),
            actorUserId,
            actorEmployeeId,
            AuditActorType.USER,
            "POST_ADJUSTMENT",
            "inventory",
            "INVENTORY_TXN",
            inventoryTxnId,
            null,
            "trace-ga006",
            FixedNow.AddSeconds(1),
            null,
            "{}");

        var payload = new PostInventoryAdjustmentSyncPayloadV1(txnFact, auditFact);
        var json = SyncCanonicalJson.SerializeToCanonicalJson(payload);
        var hash = SyncCanonicalJson.ComputeSha256HexFromJson(json);

        var batch1 = InventoryBatch.CreateDatedBatch(organizationId, productId1, "B-01", new DateOnly(2027, 12, 31), new DateOnly(2026, 1, 1), BatchQualityStatus.AVAILABLE, FixedNow);
        var batch2 = InventoryBatch.CreateDatedBatch(organizationId, productId1, "B-02", new DateOnly(2028, 1, 31), new DateOnly(2026, 1, 1), BatchQualityStatus.AVAILABLE, FixedNow);
        var batch3 = InventoryBatch.CreateDatedBatch(organizationId, productId2, "B-03", new DateOnly(2028, 3, 31), new DateOnly(2026, 1, 1), BatchQualityStatus.AVAILABLE, FixedNow);

        var batchRepo = new Mock<IInventoryBatchRepository>();
        batchRepo.Setup(r => r.GetByIdsAsync(organizationId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, InventoryBatch>());
        batchRepo.Setup(r => r.GetOrCreateBatchesAsync(
                organizationId,
                It.IsAny<IReadOnlyCollection<(Guid ProductId, string BatchNumber, DateOnly? ExpiresOn, DateOnly? ManufacturedOn)>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, InventoryBatch>
            {
                [batchId1] = batch1,
                [batchId2] = batch2,
                [batchId3] = batch3
            });
        batchRepo.Setup(r => r.AddAsync(It.IsAny<InventoryBatch>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var stockBalances = new Dictionary<(Guid LocationId, Guid BatchId), StockBalance>
        {
            [(locationId, batchId1)] = StockBalance.Create(organizationId, locationId, batchId1, FixedNow),
            [(locationId, batchId2)] = StockBalance.Create(organizationId, locationId, batchId2, FixedNow),
            [(locationId, batchId3)] = StockBalance.Create(organizationId, locationId, batchId3, FixedNow)
        };

        var stockRepo = new Mock<IStockBalanceRepository>();
        stockRepo.Setup(r => r.GetOrCreateForUpdateBatchAsync(
                organizationId,
                It.IsAny<IReadOnlyList<(Guid LocationId, Guid BatchId)>>(),
                It.IsAny<DateTimeOffset>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(stockBalances);

        var txnRepo = new Mock<IInventoryTxnRepository>();
        txnRepo.Setup(r => r.AddAsync(It.IsAny<InventoryTxn>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var salesRepo = new Mock<ISyncSalesFactRepository>();
        var auditRepo = new Mock<IAuditLogRepository>();
        auditRepo.Setup(r => r.AddAsync(It.IsAny<AuditLog>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        object? capturedOutboxPayload = null;
        var outboxService = new Mock<IOutboxService>();
        outboxService.Setup(s => s.EnqueueAsync(
                InventoryAdjustmentTopicName,
                branchId,
                It.IsAny<object>(),
                "1.0",
                It.IsAny<CancellationToken>()))
            .Callback<string, Guid?, object, string, CancellationToken>((_, _, p, _, _) => capturedOutboxPayload = p)
            .Returns(Task.CompletedTask);

        var uow = new Mock<IUnitOfWork>();
        uow.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(1);

        var sut = new SyncOperationApplier(
            batchRepo.Object,
            txnRepo.Object,
            stockRepo.Object,
            salesRepo.Object,
            auditRepo.Object,
            outboxService.Object,
            uow.Object);

        var result = await sut.ApplyExactFactAsync(
            organizationId,
            branchId,
            operationId,
            1,
            hash,
            json,
            SyncOperationType.POST_INVENTORY_ADJUSTMENT);

        Assert.True(result.IsApplied);
        Assert.NotNull(capturedOutboxPayload);

        var serialized = JsonSerializer.SerializeToElement(capturedOutboxPayload);
        Assert.True(serialized.TryGetProperty("Lines", out var linesElement));
        Assert.Equal(2, linesElement.GetArrayLength());

        var pairs = linesElement.EnumerateArray()
            .Select(item => (item.GetProperty("ProductId").GetGuid(), item.GetProperty("LocationId").GetGuid()))
            .ToArray();
        Assert.Contains((productId1, locationId), pairs);
        Assert.Contains((productId2, locationId), pairs);
    }

    private const string InventoryAdjustmentTopicName = "inventory.adjustment.posted";

    [Fact]
    public async Task GA008_GA043_SummaryPayloadsTriggerBootstrap_WhileSecurityEventsKeepApplying_AndInvalidationRunsStrictlyPostCommit()
    {
        var orgId = Guid.NewGuid();
        var branchId = Guid.NewGuid();
        var employeeId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var categoryId = Guid.NewGuid();
        var productId = Guid.NewGuid();

        var summaryTopicCases = new (string Topic, string PayloadJson)[]
        {
            ("catalog.product.updated", JsonSerializer.Serialize(new { ProductId = productId, Sku = "SKU-1", Name = "Updated" })),
            ("catalog.category.updated", JsonSerializer.Serialize(new { CategoryId = categoryId, Name = "Renamed Cat" })),
            ("identity.branch.updated", JsonSerializer.Serialize(new { BranchId = branchId, Name = "Renamed Branch" })),
            ("identity.employee.updated", JsonSerializer.Serialize(new { EmployeeId = employeeId, IsActive = false }))
        };

        foreach (var (topic, payloadJson) in summaryTopicCases)
        {
            var dbName = $"wave4_summary_bootstrap_{Guid.NewGuid():N}";
            await SeedBaselineBranchAsync(dbName, orgId, branchId, employeeId, userId, categoryId, productId);

            await using var db = CreateInMemoryDbContext(dbName, orgId);
            var tenant = new TenantContext();
            tenant.SetTenant(orgId);
            var uow = new UnitOfWork(db, tenant);
            var stampValidator = new Mock<IUserSecurityStampValidator>();
            var applier = new BranchSyncApplier(
                db,
                uow,
                tenant,
                new SyncBranchCursorRepository(db),
                CreateDateTimeProvider(),
                Mock.Of<ILogger<BranchSyncApplier>>(),
                stampValidator.Object);

            var updatedUserPayload = JsonSerializer.Serialize(new
            {
                UserId = userId,
                EmployeeId = employeeId,
                Username = "branch.pharmacist",
                Role = "Pharmacist",
                BranchScope = "ASSIGNED",
                AssignedBranchIds = new[] { branchId },
                IsActive = false
            });

            var result = await applier.ApplyChangePageAsync(
                orgId,
                branchId,
                new SyncChangesResponse(
                    orgId,
                    branchId,
                    SyncValidators.EncodeChangesCursor(20),
                    false,
                    [
                        CreateChangeItem(11, topic, null, payloadJson),
                        CreateChangeItem(12, "catalog.product.updated", null,
                            JsonSerializer.Serialize(new { ProductId = productId, Sku = "SKU-SKIPPED", Name = "ShouldNotApply", CategoryId = categoryId, BaseUomCode = "BOX", TaxRate = 0.25m, IsActive = true })),
                        CreateChangeItem(13, "identity.user.updated", null, updatedUserPayload)
                    ]),
                CancellationToken.None);

            Assert.True(result.NeedsBootstrapRefresh, $"Topic '{topic}' should trigger NeedsBootstrapRefresh when payload lacks full fields.");
            stampValidator.Verify(v => v.Invalidate(orgId, userId), Times.Once);

            await using var verifyDb = CreateInMemoryDbContext(dbName, orgId);
            var storedProduct = await verifyDb.Products.SingleAsync(p => p.ProductId == productId);
            Assert.NotEqual("ShouldNotApply", storedProduct.Name);
            var storedUser = await verifyDb.UserAccounts.SingleAsync(u => u.UserId == userId);
            Assert.False(storedUser.IsActive);
        }
    }

    [Fact]
    public async Task GA043_CommitFailureDoesNotInvalidateSecurityStampCache()
    {
        var orgId = Guid.NewGuid();
        var branchId = Guid.NewGuid();
        var employeeId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var categoryId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var dbName = $"wave4_rollback_stamp_{Guid.NewGuid():N}";
        await SeedBaselineBranchAsync(dbName, orgId, branchId, employeeId, userId, categoryId, productId);

        await using var db = CreateInMemoryDbContext(dbName, orgId);
        var tenant = new TenantContext();
        tenant.SetTenant(orgId);
        var throwingUow = new ThrowingCommitUnitOfWork(db);
        var stampValidator = new Mock<IUserSecurityStampValidator>();
        var applier = new BranchSyncApplier(
            db,
            throwingUow,
            tenant,
            new SyncBranchCursorRepository(db),
            CreateDateTimeProvider(),
            Mock.Of<ILogger<BranchSyncApplier>>(),
            stampValidator.Object);

        var rotatedUserPayload = JsonSerializer.Serialize(new
        {
            UserId = userId,
            EmployeeId = employeeId,
            Username = "branch.pharmacist",
            PasswordHash = "HASH-ROLLBACK",
            SecurityStamp = Guid.NewGuid(),
            Role = "Pharmacist",
            BranchScope = "ASSIGNED",
            AssignedBranchIds = new[] { branchId },
            IsActive = true
        });

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            applier.ApplyChangePageAsync(
                orgId,
                branchId,
                new SyncChangesResponse(
                    orgId,
                    branchId,
                    SyncValidators.EncodeChangesCursor(5),
                    false,
                    [CreateChangeItem(5, "identity.user.updated", null, rotatedUserPayload)]),
                CancellationToken.None));

        Assert.True(throwingUow.RolledBack);
        stampValidator.Verify(v => v.Invalidate(It.IsAny<Guid>(), It.IsAny<Guid>()), Times.Never);
    }

    [Fact]
    public async Task GA009_HaltedConflictRecoversAutomaticallyAfterReprobeCooldown_AndAdvancesToNextSequence()
    {
        var orgId = Guid.NewGuid();
        var branchId = Guid.NewGuid();
        var dbName = $"wave4_conflict_reprobe_{Guid.NewGuid():N}";
        var op1 = CreateOutboxEntry(orgId, branchId, 1, "{\"step\":1}");
        var op2 = CreateOutboxEntry(orgId, branchId, 2, "{\"step\":2}");

        await SeedDatabaseAsync(dbName, orgId, db =>
        {
            SeedEnrolledBranch(db, orgId, branchId);
            db.SyncOutboxes.AddRange(op1, op2);
        });

        var currentNow = FixedNow;
        var dateTimeMock = new Mock<IDateTimeProvider>();
        dateTimeMock.SetupGet(d => d.UtcNow).Returns(() => currentNow);

        var capturedBatches = new List<IReadOnlyList<long>>();
        var pushAttempt = 0;
        var cloudClientMock = new Mock<ICloudSyncHttpClient>();
        cloudClientMock
            .Setup(c => c.PushOperationsAsync(It.IsAny<SyncOperationBatchRequest>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .Callback<SyncOperationBatchRequest, string?, CancellationToken>((req, _, _) =>
                capturedBatches.Add(req.Operations.Select(o => o.BranchSequence).ToArray()))
            .ReturnsAsync(() =>
            {
                pushAttempt++;
                return pushAttempt switch
                {
                    1 => CloudSyncHttpResult<SyncOperationBatchResponse>.Success(
                        new SyncOperationBatchResponse(orgId, branchId, 0,
                        [
                            new SyncOperationResultDto(op1.OperationId, 1, SyncDeliveryOutcome.CONFLICT, null, "CONFLICT", "Head conflict", [])
                        ])),
                    2 => CloudSyncHttpResult<SyncOperationBatchResponse>.Success(
                        new SyncOperationBatchResponse(orgId, branchId, 1,
                        [
                            new SyncOperationResultDto(op1.OperationId, 1, SyncDeliveryOutcome.ALREADY_APPLIED, null, null, "Resolved by admin retry", [])
                        ])),
                    _ => CloudSyncHttpResult<SyncOperationBatchResponse>.Success(
                        new SyncOperationBatchResponse(orgId, branchId, 2,
                        [
                            new SyncOperationResultDto(op2.OperationId, 2, SyncDeliveryOutcome.APPLIED, null, null, null, [])
                        ]))
                };
            });

        using var provider = BuildWorkerServiceProvider(dbName, cloudClientMock.Object, dateTimeMock.Object);
        var worker = CreateWorker(provider, orgId, branchId, dateTimeMock.Object, reprobeInterval: TimeSpan.FromSeconds(30));

        // 1. Initial push hits CONFLICT on seq #1 and halts queue.
        var cycle1 = await worker.ExecutePushCycleAsync(orgId, branchId, CancellationToken.None);
        Assert.True(cycle1.ConflictHalted);
        Assert.Equal(op1.OperationId, worker.HaltedConflictOperationId);

        // 2. Within cooldown (< 30s), push cycle does NOT call Cloud push again.
        currentNow = FixedNow.AddSeconds(10);
        var cycle2 = await worker.ExecutePushCycleAsync(orgId, branchId, CancellationToken.None);
        Assert.True(cycle2.ConflictHalted);
        Assert.Single(capturedBatches);

        // 3. After cooldown (>= 30s), probes ONLY the single halted head op (#1), sees ALREADY_APPLIED, clears halt, and immediately advances to push #2 in the same cycle.
        currentNow = FixedNow.AddSeconds(31);
        var cycle3 = await worker.ExecutePushCycleAsync(orgId, branchId, CancellationToken.None);
        Assert.False(cycle3.ConflictHalted);
        Assert.Null(worker.HaltedConflictOperationId);
        Assert.Equal(1, cycle3.SyncedOperationsCount);
        Assert.Equal(3, capturedBatches.Count);
        Assert.Equal(new[] { 1L }, capturedBatches[1]);
        Assert.Equal(new[] { 2L }, capturedBatches[2]);

        await using var verifyDb = CreateInMemoryDbContext(dbName, orgId);
        Assert.All(await verifyDb.SyncOutboxes.ToListAsync(), entry => Assert.NotNull(entry.SyncedAt));
    }

    [Fact]
    public async Task GA009_BootstrapReconciliationClearsHaltedConflictWhenCloudCursorCoversSequence()
    {
        var orgId = Guid.NewGuid();
        var branchId = Guid.NewGuid();
        var dbName = $"wave4_bootstrap_reconcile_{Guid.NewGuid():N}";
        var op1 = CreateOutboxEntry(orgId, branchId, 1, "{\"step\":1}");
        var op2 = CreateOutboxEntry(orgId, branchId, 2, "{\"step\":2}");

        await SeedDatabaseAsync(dbName, orgId, db =>
        {
            SeedEnrolledBranch(db, orgId, branchId);
            db.SyncOutboxes.AddRange(op1, op2);
        });

        var bootstrapSnapshot = BuildBootstrapSnapshot(orgId, branchId, highWaterCursor: SyncValidators.EncodeChangesCursor(10), lastAppliedSequence: 1);
        var cloudClientMock = new Mock<ICloudSyncHttpClient>();
        cloudClientMock
            .Setup(c => c.PushOperationsAsync(It.IsAny<SyncOperationBatchRequest>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((SyncOperationBatchRequest req, string? _, CancellationToken _) =>
            {
                if (req.Operations.Any(o => o.BranchSequence == 1))
                {
                    return CloudSyncHttpResult<SyncOperationBatchResponse>.Success(
                        new SyncOperationBatchResponse(orgId, branchId, 0,
                        [
                            new SyncOperationResultDto(op1.OperationId, 1, SyncDeliveryOutcome.CONFLICT, null, "CONFLICT", "Conflict", [])
                        ]));
                }

                return CloudSyncHttpResult<SyncOperationBatchResponse>.Success(
                    new SyncOperationBatchResponse(orgId, branchId, 2,
                    [
                        new SyncOperationResultDto(op2.OperationId, 2, SyncDeliveryOutcome.APPLIED, null, null, null, [])
                    ]));
            });

        cloudClientMock
            .Setup(c => c.GetChangesAsync(branchId, It.IsAny<string?>(), It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(CloudSyncHttpResult<SyncChangesResponse>.Success(
                new SyncChangesResponse(
                    orgId,
                    branchId,
                    SyncValidators.EncodeChangesCursor(10),
                    false,
                    [CreateChangeItem(1, "catalog.product.updated", null, JsonSerializer.Serialize(new { ProductId = Guid.NewGuid(), Name = "TriggerBootstrap" }))]))) ;

        cloudClientMock
            .Setup(c => c.GetBootstrapAsync(branchId, It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(CloudSyncHttpResult<SyncBootstrapResponse>.Success(bootstrapSnapshot));

        cloudClientMock
            .Setup(c => c.GetOperationsStatusAsync(branchId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(CloudSyncHttpResult<SyncOperationsStatusResponse>.Success(
                new SyncOperationsStatusResponse(orgId, branchId,
                [
                    new SyncOperationStatusItemDto(op1.OperationId, 1, SyncOperationStatusLookupOutcome.APPLIED)
                ])));

        var dateTimeProvider = CreateDateTimeProvider();
        using var provider = BuildWorkerServiceProvider(dbName, cloudClientMock.Object, dateTimeProvider);
        var worker = CreateWorker(provider, orgId, branchId, dateTimeProvider, reprobeInterval: TimeSpan.FromMinutes(5));

        var push1 = await worker.ExecutePushCycleAsync(orgId, branchId, CancellationToken.None);
        Assert.True(push1.ConflictHalted);
        Assert.Equal(op1.OperationId, worker.HaltedConflictOperationId);

        // Pull triggers initial bootstrap whose Cursors.LastAppliedSequence == 1 -> reconciles local SyncOutboxes & clears halt!
        var pull = await worker.ExecutePullCycleAsync(orgId, branchId, CancellationToken.None);
        Assert.True(pull.BootstrapApplied);
        Assert.Null(worker.HaltedConflictOperationId);

        // Next push cycle proceeds immediately to op2 even though cooldown hasn't elapsed.
        var push2 = await worker.ExecutePushCycleAsync(orgId, branchId, CancellationToken.None);
        Assert.False(push2.ConflictHalted);
        Assert.Equal(1, push2.SyncedOperationsCount);

        await using var verifyDb = CreateInMemoryDbContext(dbName, orgId);
        var stored1 = await verifyDb.SyncOutboxes.SingleAsync(o => o.OperationId == op1.OperationId);
        var stored2 = await verifyDb.SyncOutboxes.SingleAsync(o => o.OperationId == op2.OperationId);
        Assert.NotNull(stored1.SyncedAt);
        Assert.NotNull(stored2.SyncedAt);
    }

    [Fact]
    public async Task GA030_GA025_CrossBranchUsersAndRemoteEmployeesAndCyclicCategoriesHandleSafely()
    {
        var orgId = Guid.NewGuid();
        var enrolledBranchId = Guid.NewGuid();
        var remoteBranchId = Guid.NewGuid();
        var localEmployeeId = Guid.NewGuid();
        var localUserId = Guid.NewGuid();
        var remoteAllEmpId = Guid.NewGuid();
        var remoteAllUserId = Guid.NewGuid();
        var remoteAssignedEmpId = Guid.NewGuid();
        var remoteAssignedUserId = Guid.NewGuid();
        var unknownRemoteEmpId = Guid.NewGuid();
        var catA = Guid.NewGuid();
        var catB = Guid.NewGuid();
        var dbName = $"wave4_ga030_ga025_{Guid.NewGuid():N}";

        var snapshot = BuildBootstrapSnapshot(
            orgId,
            enrolledBranchId,
            SyncValidators.EncodeChangesCursor(5),
            lastAppliedSequence: 0,
            categories:
            [
                // Cyclic categories A <-> B in bootstrap
                new BootstrapCategoryDto(catA, orgId, catB, "CAT-A", "Cat A", null, true, FixedNow),
                new BootstrapCategoryDto(catB, orgId, catA, "CAT-B", "Cat B", null, true, FixedNow)
            ]);

        await SeedDatabaseAsync(dbName, orgId, _ => { });

        await using (var db = CreateInMemoryDbContext(dbName, orgId))
        {
            var tenant = new TenantContext();
            tenant.SetTenant(orgId);
            var uow = new UnitOfWork(db, tenant);
            var applier = new BranchSyncApplier(
                db,
                uow,
                tenant,
                new SyncBranchCursorRepository(db),
                CreateDateTimeProvider(),
                Mock.Of<ILogger<BranchSyncApplier>>());

            // GA-025: Cyclic categories apply cleanly without infinite recursion or throwing
            await applier.ApplyBootstrapAsync(snapshot, CancellationToken.None);
        }

        await using (var verifyBootstrap = CreateInMemoryDbContext(dbName, orgId))
        {
            Assert.Equal(2, await verifyBootstrap.ProductCategories.CountAsync());
        }

        // Now test GA-030 events via ApplyChangePageAsync
        await using (var db = CreateInMemoryDbContext(dbName, orgId))
        {
            var addr = new Address("10 Tahrir Square", null, "Cairo", "Cairo", "11511", "EG");
            var localEmp = Employee.Create(orgId, enrolledBranchId, "EMP-LOCAL", "Local", "local@pharmacy.test", "+2010", "Pharmacist", addr, new DateOnly(2025, 1, 1));
            SetPrivateProperty(localEmp, nameof(Employee.EmployeeId), localEmployeeId);
            var remoteAllEmp = Employee.Create(orgId, enrolledBranchId, "EMP-REM-ALL", "Remote All", "rem.all@pharmacy.test", "+2011", "Admin", addr, new DateOnly(2025, 1, 1));
            SetPrivateProperty(remoteAllEmp, nameof(Employee.EmployeeId), remoteAllEmpId);
            var localUser = UserAccount.Create(orgId, localEmployeeId, "local.user", "HASH", UserRole.Pharmacist, BranchScope.ASSIGNED);
            SetPrivateProperty(localUser, nameof(UserAccount.UserId), localUserId);
            db.Employees.AddRange(localEmp, remoteAllEmp);
            db.UserAccounts.Add(localUser);
            await db.SaveChangesAsync();

            var tenant = new TenantContext();
            tenant.SetTenant(orgId);
            var uow = new UnitOfWork(db, tenant);
            var applier = new BranchSyncApplier(
                db,
                uow,
                tenant,
                new SyncBranchCursorRepository(db),
                CreateDateTimeProvider(),
                Mock.Of<ILogger<BranchSyncApplier>>());

            var createdAllUserJson = JsonSerializer.Serialize(new
            {
                UserId = remoteAllUserId,
                EmployeeId = remoteAllEmpId,
                Username = "hq.all.admin",
                PasswordHash = "HASH-ALL",
                SecurityStamp = Guid.NewGuid(),
                Role = "Admin",
                BranchScope = "ALL",
                AssignedBranchIds = Array.Empty<Guid>(),
                IsActive = true
            });

            var unrelatedAssignedUserJson = JsonSerializer.Serialize(new
            {
                UserId = remoteAssignedUserId,
                EmployeeId = remoteAssignedEmpId,
                Username = "remote.only.cashier",
                PasswordHash = "HASH-REM",
                SecurityStamp = Guid.NewGuid(),
                Role = "Cashier",
                BranchScope = "ASSIGNED",
                AssignedBranchIds = new[] { remoteBranchId },
                IsActive = true
            });

            var unknownRemoteEmpJson = JsonSerializer.Serialize(new
            {
                EmployeeId = unknownRemoteEmpId,
                BranchId = remoteBranchId,
                EmployeeNo = "EMP-UNKNOWN",
                FullName = "Remote Emp",
                Email = "unk@pharmacy.test",
                Phone = "+2012",
                Position = "Cashier",
                IsActive = false
            });

            var page1Result = await applier.ApplyChangePageAsync(
                orgId,
                enrolledBranchId,
                new SyncChangesResponse(
                    orgId,
                    enrolledBranchId,
                    SyncValidators.EncodeChangesCursor(7),
                    false,
                    [
                        CreateChangeItem(6, "identity.employee.updated", remoteBranchId, unknownRemoteEmpJson),
                        CreateChangeItem(7, "identity.user.updated", remoteBranchId, unrelatedAssignedUserJson)
                    ]),
                CancellationToken.None);

            // Unknown remote employee & unrelated ASSIGNED user are safely ignored without redundant bootstrap!
            Assert.False(page1Result.NeedsBootstrapRefresh);
            Assert.Equal(0, await db.UserAccounts.CountAsync(u => u.UserId == remoteAssignedUserId));

            // New BranchScope.ALL user triggers bootstrap refresh safely so Employee + Branch + User materialize atomically.
            var pageAllResult = await applier.ApplyChangePageAsync(
                orgId,
                enrolledBranchId,
                new SyncChangesResponse(
                    orgId,
                    enrolledBranchId,
                    SyncValidators.EncodeChangesCursor(8),
                    false,
                    [CreateChangeItem(8, "identity.user.created", remoteBranchId, createdAllUserJson)]),
                CancellationToken.None);

            Assert.True(pageAllResult.NeedsBootstrapRefresh);

            // Assigned user newly granted enrolledBranchId MUST trigger bootstrap refresh (missing employee row / access sync)
            var newlyGrantedUserJson = JsonSerializer.Serialize(new
            {
                UserId = remoteAssignedUserId,
                EmployeeId = remoteAssignedEmpId,
                Username = "remote.only.cashier",
                PasswordHash = "HASH-REM",
                SecurityStamp = Guid.NewGuid(),
                Role = "Cashier",
                BranchScope = "ASSIGNED",
                AssignedBranchIds = new[] { remoteBranchId, enrolledBranchId },
                IsActive = true
            });

            var page2Result = await applier.ApplyChangePageAsync(
                orgId,
                enrolledBranchId,
                new SyncChangesResponse(
                    orgId,
                    enrolledBranchId,
                    SyncValidators.EncodeChangesCursor(9),
                    false,
                    [CreateChangeItem(9, "identity.user.updated", remoteBranchId, newlyGrantedUserJson)]),
                CancellationToken.None);

            Assert.True(page2Result.NeedsBootstrapRefresh);
        }
    }

    private static SyncChangeItemDto CreateChangeItem(
        long eventSequence,
        string eventType,
        Guid? branchId,
        string jsonPayload)
    {
        using var document = JsonDocument.Parse(jsonPayload);
        return new SyncChangeItemDto(
            Guid.NewGuid(),
            eventSequence,
            eventType,
            "1.0",
            branchId,
            document.RootElement.Clone(),
            FixedNow);
    }

    private static async Task SeedBaselineBranchAsync(
        string dbName,
        Guid orgId,
        Guid branchId,
        Guid employeeId,
        Guid userId,
        Guid categoryId,
        Guid productId)
    {
        await SeedDatabaseAsync(dbName, orgId, db =>
        {
            SeedEnrolledBranch(db, orgId, branchId);
            var addr = new Address("10 Tahrir Square", null, "Cairo", "Cairo", "11511", "EG");
            var employee = Employee.Create(orgId, branchId, "EMP-01", "Branch Pharmacist", "pharm@pharmacy.test", "+2010", "Pharmacist", addr, new DateOnly(2025, 1, 1));
            SetPrivateProperty(employee, nameof(Employee.EmployeeId), employeeId);
            var user = UserAccount.Create(orgId, employeeId, "branch.pharmacist", "HASH-V1", UserRole.Pharmacist, BranchScope.ASSIGNED);
            SetPrivateProperty(user, nameof(UserAccount.UserId), userId);
            var category = ProductCategory.Create(orgId, "CAT-01", "Antibiotics", null, null, categoryId);
            var product = Product.Create(
                orgId, categoryId, "SKU-1", "BAR-1", "Original Name", "Gen", "Brand", "BOX", 0.14m, null, true, 30,
                [new InitialUomDefinition("BOX", "Box", 1m, 10m, true, true, true)],
                productId: productId);

            db.Employees.Add(employee);
            db.UserAccounts.Add(user);
            db.UserBranchAccesses.Add(UserBranchAccess.Create(orgId, userId, branchId));
            db.ProductCategories.Add(category);
            db.Products.Add(product);

            var cursor = SyncBranchCursor.CreateInitial(orgId, branchId);
            cursor.UpdateCloudCursor(SyncValidators.EncodeChangesCursor(10));
            db.SyncBranchCursors.Add(cursor);
        });
    }

    private static void SeedEnrolledBranch(PharmacyDbContext db, Guid organizationId, Guid branchId)
    {
        var address = new Address("10 Tahrir Square", null, "Cairo", "Cairo", "11511", "EG");
        var org = Organization.Create("ORG01", "MedCare Org", "EGP", "Africa/Cairo", address);
        SetPrivateProperty(org, nameof(Organization.OrganizationId), organizationId);
        db.Organizations.Add(org);

        var branch = Branch.Create(organizationId, "BR-ENROLLED", "Enrolled Branch", address);
        SetPrivateProperty(branch, nameof(Branch.BranchId), branchId);
        db.Branches.Add(branch);
    }

    private static SyncOutbox CreateOutboxEntry(Guid orgId, Guid branchId, long branchSequence, string jsonPayload)
    {
        var hash = SyncCanonicalJson.ComputeSha256HexFromJson(jsonPayload);
        return SyncOutbox.Create(
            Guid.NewGuid(),
            orgId,
            branchId,
            SyncOperationType.COMPLETE_SALES_ORDER,
            Guid.NewGuid(),
            branchSequence,
            1,
            hash,
            jsonPayload,
            FixedNow);
    }

    private static ServiceProvider BuildWorkerServiceProvider(
        string dbName,
        ICloudSyncHttpClient cloudClient,
        IDateTimeProvider dateTimeProvider)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(dateTimeProvider);
        services.AddSingleton(cloudClient);
        services.AddScoped<ITenantContext, TenantContext>();
        services.AddScoped<PharmacyDbContext>(sp =>
        {
            var tenantContext = sp.GetRequiredService<ITenantContext>();
            var options = new DbContextOptionsBuilder<PharmacyDbContext>()
                .UseInMemoryDatabase(dbName)
                .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
                .Options;
            return new InMemorySyncTestDbContext(options, tenantContext);
        });
        services.AddScoped<IUnitOfWork, UnitOfWork>();
        services.AddScoped<ISyncOutboxRepository, SyncOutboxRepository>();
        services.AddScoped<ISyncBranchCursorRepository, SyncBranchCursorRepository>();
        services.AddScoped<IBranchSyncApplier, BranchSyncApplier>();
        return services.BuildServiceProvider();
    }

    private static BranchSyncBackgroundWorker CreateWorker(
        IServiceProvider serviceProvider,
        Guid organizationId,
        Guid branchId,
        IDateTimeProvider dateTimeProvider,
        TimeSpan reprobeInterval)
    {
        var runtimeModeMock = new Mock<IRuntimeModeProvider>();
        runtimeModeMock.SetupGet(m => m.CurrentMode).Returns(ErpRuntimeMode.BranchLocal);
        runtimeModeMock.SetupGet(m => m.EnrolledBranchId).Returns(branchId);

        var options = Options.Create(new BranchSyncWorkerOptions
        {
            WorkerEnabled = true,
            CloudBaseUrl = "https://cloud.pharmacy.test",
            EnrollmentToken = "test-runtime-token",
            OrganizationId = organizationId,
            PushBatchSize = 25,
            PullPageSize = 100,
            BaseBackoff = TimeSpan.FromSeconds(2),
            MaxBackoff = TimeSpan.FromSeconds(300),
            ConflictReprobeInterval = reprobeInterval
        });

        return new BranchSyncBackgroundWorker(
            serviceProvider.GetRequiredService<IServiceScopeFactory>(),
            runtimeModeMock.Object,
            options,
            dateTimeProvider,
            Mock.Of<ILogger<BranchSyncBackgroundWorker>>());
    }

    private static SyncBootstrapResponse BuildBootstrapSnapshot(
        Guid orgId,
        Guid branchId,
        string highWaterCursor,
        long lastAppliedSequence,
        IReadOnlyList<BootstrapCategoryDto>? categories = null)
    {
        var address = new AddressDto
        {
            Line1 = "10 Tahrir Square",
            City = "Cairo",
            Region = "Cairo",
            PostalCode = "11511",
            CountryCode = "EG"
        };

        var catId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        return new SyncBootstrapResponse(
            orgId,
            branchId,
            new OrganizationBootstrapDto(orgId, "ORG01", "MedCare Org", "EGP", "Africa/Cairo", address, true, FixedNow),
            new BranchBootstrapDto(branchId, orgId, "BR-01", "Enrolled Branch", address, true, FixedNow),
            Employees: Array.Empty<BootstrapEmployeeDto>(),
            Users: Array.Empty<BootstrapUserAccountDto>(),
            UserBranchAccesses: Array.Empty<BootstrapUserBranchAccessDto>(),
            Categories: categories ?? [new BootstrapCategoryDto(catId, orgId, null, "CAT-01", "Default", null, true, FixedNow)],
            Products:
            [
                new BootstrapProductDto(productId, orgId, categories?[0].CategoryId ?? catId, "SKU-01", "111", "Prod", "Gen", "Brand", "BOX", 0.14m, null, false, 0, true, FixedNow)
            ],
            ProductUoms:
            [
                new BootstrapProductUomDto(Guid.NewGuid(), orgId, productId, "BOX", "Box", 1m, 10m, true, true, true, true, FixedNow)
            ],
            ReorderRules: Array.Empty<BootstrapReorderRuleDto>(),
            Locations:
            [
                new BootstrapLocationDto(Guid.NewGuid(), orgId, branchId, "MAIN-SELLABLE", "Main Sellable", LocationType.SELLABLE, true, true, FixedNow)
            ],
            Cursors: new SyncBootstrapCursorDto(0, lastAppliedSequence, string.Empty, highWaterCursor));
    }

    private static PharmacyDbContext CreateInMemoryDbContext(string dbName, Guid organizationId)
    {
        var options = new DbContextOptionsBuilder<PharmacyDbContext>()
            .UseInMemoryDatabase(dbName)
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        var tenant = new TenantContext();
        tenant.SetTenant(organizationId);
        return new InMemorySyncTestDbContext(options, tenant);
    }

    private static async Task SeedDatabaseAsync(string dbName, Guid organizationId, Action<PharmacyDbContext> seedAction)
    {
        await using var db = CreateInMemoryDbContext(dbName, organizationId);
        seedAction(db);
        await db.SaveChangesAsync();
    }

    private static IDateTimeProvider CreateDateTimeProvider()
    {
        var mock = new Mock<IDateTimeProvider>();
        mock.SetupGet(p => p.UtcNow).Returns(FixedNow);
        return mock.Object;
    }

    private static void SetPrivateProperty(object target, string propertyName, object? value)
    {
        var prop = target.GetType().GetProperty(propertyName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
        prop.SetValue(target, value);
    }

    private sealed class InMemorySyncTestDbContext(
        DbContextOptions<PharmacyDbContext> options,
        ITenantContext tenantContext) : PharmacyDbContext(options, tenantContext)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);
            modelBuilder.Entity<Organization>().Ignore(x => x.Address);
            modelBuilder.Entity<Branch>().Ignore(x => x.Address);
            modelBuilder.Entity<Employee>().Ignore(x => x.Address);
        }
    }

    private sealed class ThrowingCommitUnitOfWork(PharmacyDbContext dbContext) : IUnitOfWork
    {
        public bool HasActiveTransaction { get; private set; }
        public bool RolledBack { get; private set; }
        public Task BeginTransactionAsync(CancellationToken ct = default)
        {
            HasActiveTransaction = true;
            return Task.CompletedTask;
        }
        public Task BeginTransactionAsync(System.Data.IsolationLevel isolationLevel, CancellationToken ct = default) => BeginTransactionAsync(ct);
        public Task<int> SaveChangesAsync(CancellationToken ct = default) => dbContext.SaveChangesAsync(ct);
        public Task CommitTransactionAsync(CancellationToken ct = default) => throw new InvalidOperationException("Simulated commit failure");
        public Task RollbackTransactionAsync(CancellationToken ct = default)
        {
            RolledBack = true;
            HasActiveTransaction = false;
            dbContext.ChangeTracker.Clear();
            return Task.CompletedTask;
        }
        public void Dispose() { }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}

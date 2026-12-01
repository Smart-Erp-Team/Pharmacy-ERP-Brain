using PharmacyERP.Application.Features.Integration.Interfaces;
using PharmacyERP.Application.Features.Inventory.DTOs;
using PharmacyERP.Infrastructure.Persistence.Repositories.Integration;

namespace PharmacyERP.UnitTests.Application.Sync;

/// <summary>
/// High-signal unit tests for Stage 2 Task AH-07:
/// <see cref="IAuditLogger.LogWithIdAsync"/>, <see cref="SyncOutboxWriter"/>,
/// <see cref="SyncBranchCursorRepository"/> non-relational fallback, immutable v1 sync payloads,
/// and <see cref="InventoryAdjustmentService"/> BranchLocal sync outbox integration.
/// </summary>
public sealed class SyncOutboxWriterTests
{
    private readonly Guid _organizationId = Guid.NewGuid();
    private readonly Guid _branchId = Guid.NewGuid();
    private readonly Guid _userId = Guid.NewGuid();
    private readonly Guid _employeeId = Guid.NewGuid();
    private readonly DateTimeOffset _fixedNow = new(2026, 6, 15, 10, 30, 0, TimeSpan.Zero);

    private readonly Mock<ISyncBranchCursorRepository> _cursorRepoMock = new();
    private readonly Mock<ISyncOutboxRepository> _outboxRepoMock = new();
    private readonly Mock<IUnitOfWork> _unitOfWorkMock = new();
    private readonly Mock<ITenantContext> _tenantContextMock = new();
    private readonly Mock<IRuntimeModeProvider> _runtimeModeMock = new();
    private readonly Mock<IDateTimeProvider> _dateTimeProviderMock = new();

    public SyncOutboxWriterTests()
    {
        _tenantContextMock.SetupGet(x => x.OrganizationId).Returns(_organizationId);
        _tenantContextMock.SetupGet(x => x.IsTenantBound).Returns(true);
        _runtimeModeMock.SetupGet(x => x.CurrentMode).Returns(ErpRuntimeMode.BranchLocal);
        _unitOfWorkMock.SetupGet(x => x.HasActiveTransaction).Returns(true);
        _dateTimeProviderMock.SetupGet(x => x.UtcNow).Returns(_fixedNow);
    }

    // -------------------------------------------------------------------------
    // 1. AuditLogger.LogWithIdAsync & backwards-compatible LogAsync
    // -------------------------------------------------------------------------

    [Fact]
    public async Task AuditLogger_LogWithIdAsync_PersistsAuditLogAndReturnsExactAuditLogId()
    {
        var auditRepoMock = new Mock<IAuditLogRepository>();
        AuditLog? persistedLog = null;
        auditRepoMock
            .Setup(r => r.AddAsync(It.IsAny<AuditLog>(), It.IsAny<CancellationToken>()))
            .Callback<AuditLog, CancellationToken>((log, _) => persistedLog = log)
            .Returns(Task.CompletedTask);

        var currentUserMock = new Mock<ICurrentUser>();
        currentUserMock.SetupGet(u => u.UserId).Returns(_userId);
        currentUserMock.SetupGet(u => u.EmployeeId).Returns(_employeeId);
        currentUserMock.SetupGet(u => u.IsAuthenticated).Returns(true);
        currentUserMock.SetupGet(u => u.TraceId).Returns("trace-ah07-audit");

        var logger = new AuditLogger(auditRepoMock.Object, _tenantContextMock.Object, currentUserMock.Object, _dateTimeProviderMock.Object);
        var entityId = Guid.NewGuid();
        var afterSnapshot = new { Status = InventoryTransactionStatus.POSTED, Qty = 12m };

        var returnedAuditLogId = await logger.LogWithIdAsync(
            action: "POST",
            entitySchema: "inventory",
            entityName: "INVENTORY_TXN",
            entityId: entityId,
            beforeData: null,
            afterData: afterSnapshot,
            branchId: _branchId);

        Assert.NotEqual(Guid.Empty, returnedAuditLogId);
        Assert.NotNull(persistedLog);
        Assert.Equal(persistedLog.AuditLogId, returnedAuditLogId);
        Assert.Equal(_organizationId, persistedLog.OrganizationId);
        Assert.Equal(_branchId, persistedLog.BranchId);
        Assert.Equal(_userId, persistedLog.ActorUserId);
        Assert.Equal(_employeeId, persistedLog.ActorEmployeeId);
        Assert.Equal(AuditActorType.USER, persistedLog.ActorType);
        Assert.Equal("POST", persistedLog.Action);
        Assert.Equal("inventory", persistedLog.EntitySchema);
        Assert.Equal("INVENTORY_TXN", persistedLog.EntityName);
        Assert.Equal(entityId, persistedLog.EntityId);
        Assert.Null(persistedLog.BeforeData);
        Assert.Equal(AuditLogger.SerializeAuditPayload(afterSnapshot), persistedLog.AfterData);
        Assert.Equal("trace-ah07-audit", persistedLog.TraceId);
        Assert.Equal(_fixedNow, persistedLog.CreatedAt);
    }

    [Fact]
    public async Task AuditLogger_LogAsync_RemainsBackwardsCompatibleAndDelegatesToPersistence()
    {
        var auditRepoMock = new Mock<IAuditLogRepository>();
        AuditLog? persistedLog = null;
        auditRepoMock
            .Setup(r => r.AddAsync(It.IsAny<AuditLog>(), It.IsAny<CancellationToken>()))
            .Callback<AuditLog, CancellationToken>((log, _) => persistedLog = log)
            .Returns(Task.CompletedTask);

        var currentUserMock = new Mock<ICurrentUser>();
        currentUserMock.SetupGet(u => u.UserId).Returns(_userId);
        currentUserMock.SetupGet(u => u.EmployeeId).Returns(_employeeId);
        currentUserMock.SetupGet(u => u.IsAuthenticated).Returns(true);
        currentUserMock.SetupGet(u => u.TraceId).Returns("trace-legacy");

        var logger = new AuditLogger(auditRepoMock.Object, _tenantContextMock.Object, currentUserMock.Object, _dateTimeProviderMock.Object);
        var entityId = Guid.NewGuid();
        var beforeSnapshot = new { Price = 10.5m };
        var afterSnapshot = new { Price = 12.0m };

        await logger.LogAsync("UPDATE", "catalog", "PRODUCT", entityId, beforeSnapshot, afterSnapshot, _branchId);

        Assert.NotNull(persistedLog);
        Assert.NotEqual(Guid.Empty, persistedLog.AuditLogId);
        Assert.Equal(AuditLogger.SerializeAuditPayload(beforeSnapshot), persistedLog.BeforeData);
        Assert.Equal(AuditLogger.SerializeAuditPayload(afterSnapshot), persistedLog.AfterData);
        Assert.Null(AuditLogger.SerializeAuditPayload(null));
    }

    // -------------------------------------------------------------------------
    // 2. SyncOutboxWriter core behavior (BranchLocal, Cloud, Guards)
    // -------------------------------------------------------------------------

    [Fact]
    public async Task SyncOutboxWriter_BranchLocal_AllocatesContiguousSequencesStoresExactCanonicalHashAndNeverSavesChanges()
    {
        var cursor = SyncBranchCursor.CreateInitial(_organizationId, _branchId);
        _cursorRepoMock
            .Setup(r => r.GetOrCreateForUpdateAsync(_organizationId, _branchId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(cursor);

        var stagedEntries = new List<SyncOutbox>();
        _outboxRepoMock
            .Setup(r => r.AddAsync(It.IsAny<SyncOutbox>(), It.IsAny<CancellationToken>()))
            .Callback<SyncOutbox, CancellationToken>((entry, _) => stagedEntries.Add(entry))
            .Returns(Task.CompletedTask);

        var writer = CreateWriter();

        var aggregateIds = new[] { Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid() };
        var payloads = aggregateIds
            .Select((id, index) => new
            {
                ZField = $"op-{index + 1}",
                AField = 10.00m + index,
                AggregateId = id
            })
            .ToArray();

        var operationIds = new List<Guid?>();
        for (int index = 0; index < aggregateIds.Length; index++)
        {
            var operationId = await writer.EnqueueAsync(
                _branchId,
                SyncOperationType.POST_INVENTORY_ADJUSTMENT,
                aggregateIds[index],
                payloads[index],
                payloadVersion: SyncPayloadVersions.SupportedPayloadVersion);

            operationIds.Add(operationId);
        }

        Assert.Equal(3, stagedEntries.Count);
        Assert.Equal(3L, cursor.LastIssuedSequence);
        Assert.Equal(0L, cursor.LastAppliedSequence);

        for (int index = 0; index < stagedEntries.Count; index++)
        {
            var entry = stagedEntries[index];
            var expectedCanonicalJson = CanonicalJsonHasher.SerializeToCanonicalJson(payloads[index]);
            var expectedHash = CanonicalJsonHasher.ComputeSha256Hex(payloads[index]);

            Assert.NotNull(operationIds[index]);
            Assert.Equal(entry.OperationId, operationIds[index]!.Value);
            Assert.Equal(_organizationId, entry.OrganizationId);
            Assert.Equal(_branchId, entry.BranchId);
            Assert.Equal(SyncOperationType.POST_INVENTORY_ADJUSTMENT, entry.OperationType);
            Assert.Equal(aggregateIds[index], entry.AggregateId);
            Assert.Equal(index + 1L, entry.BranchSequence);
            Assert.Equal(SyncPayloadVersions.SupportedPayloadVersion, entry.PayloadVersion);
            Assert.Equal(expectedCanonicalJson, entry.Payload);
            Assert.Equal(expectedHash, entry.PayloadHash);
            Assert.Equal(64, entry.PayloadHash.Length);
            Assert.Equal(_fixedNow, entry.CreatedAt);
            Assert.Null(entry.SyncedAt);
            Assert.Equal(0, entry.RetryCount);
            Assert.Null(entry.LastError);
        }

        // Writer MUST rely on the caller's unit of work transaction and never call SaveChangesAsync/CommitTransactionAsync.
        _unitOfWorkMock.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        _unitOfWorkMock.Verify(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task SyncOutboxWriter_CloudMode_ReturnsNullAndDoesNotTouchRepositoriesOrTransaction()
    {
        _runtimeModeMock.SetupGet(x => x.CurrentMode).Returns(ErpRuntimeMode.Cloud);
        _tenantContextMock.SetupGet(x => x.OrganizationId).Returns((Guid?)null);
        _unitOfWorkMock.SetupGet(x => x.HasActiveTransaction).Returns(false);

        var writer = CreateWriter();
        var operationId = await writer.EnqueueAsync(
            _branchId,
            SyncOperationType.POST_INVENTORY_ADJUSTMENT,
            Guid.NewGuid(),
            new { Sample = "ignored-in-cloud" });

        Assert.Null(operationId);
        _cursorRepoMock.Verify(
            r => r.GetOrCreateForUpdateAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()),
            Times.Never);
        _outboxRepoMock.Verify(
            r => r.AddAsync(It.IsAny<SyncOutbox>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task SyncOutboxWriter_EnforcesTenantTransactionAndParameterGuards_BeforeTouchingCursorRepository()
    {
        // 1. Missing organizationId (null)
        _tenantContextMock.SetupGet(x => x.OrganizationId).Returns((Guid?)null);
        var writer = CreateWriter();
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            writer.EnqueueAsync(_branchId, SyncOperationType.POST_INVENTORY_ADJUSTMENT, Guid.NewGuid(), new { Ok = true }));

        // 2. Empty organizationId
        _tenantContextMock.SetupGet(x => x.OrganizationId).Returns(Guid.Empty);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            writer.EnqueueAsync(_branchId, SyncOperationType.POST_INVENTORY_ADJUSTMENT, Guid.NewGuid(), new { Ok = true }));

        // Restore valid tenant, test inactive transaction
        _tenantContextMock.SetupGet(x => x.OrganizationId).Returns(_organizationId);
        _unitOfWorkMock.SetupGet(x => x.HasActiveTransaction).Returns(false);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            writer.EnqueueAsync(_branchId, SyncOperationType.POST_INVENTORY_ADJUSTMENT, Guid.NewGuid(), new { Ok = true }));

        // Restore active transaction, test parameter validation guards
        _unitOfWorkMock.SetupGet(x => x.HasActiveTransaction).Returns(true);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            writer.EnqueueAsync(Guid.Empty, SyncOperationType.POST_INVENTORY_ADJUSTMENT, Guid.NewGuid(), new { Ok = true }));

        await Assert.ThrowsAsync<ArgumentException>(() =>
            writer.EnqueueAsync(_branchId, SyncOperationType.POST_INVENTORY_ADJUSTMENT, Guid.Empty, new { Ok = true }));

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            writer.EnqueueAsync(_branchId, (SyncOperationType)999, Guid.NewGuid(), new { Ok = true }));

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            writer.EnqueueAsync(_branchId, SyncOperationType.POST_INVENTORY_ADJUSTMENT, Guid.NewGuid(), new { Ok = true }, payloadVersion: 0));

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            writer.EnqueueAsync<object>(_branchId, SyncOperationType.POST_INVENTORY_ADJUSTMENT, Guid.NewGuid(), null!));

        // Zero repository touches across every single guard failure.
        _cursorRepoMock.Verify(
            r => r.GetOrCreateForUpdateAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()),
            Times.Never);
        _outboxRepoMock.Verify(
            r => r.AddAsync(It.IsAny<SyncOutbox>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    // -------------------------------------------------------------------------
    // 3. InventoryAdjustmentService Stage 1 Hook (BranchLocal, Reversal, Backwards Compat, Replay)
    // -------------------------------------------------------------------------

    [Fact]
    public async Task InventoryAdjustmentService_BranchLocalWithSyncWriter_StandardDatedLotAdjustment_EnqueuesExactV1PayloadBeforeCommit()
    {
        var txnRepoMock = new Mock<IInventoryTxnRepository>();
        var stockRepoMock = new Mock<IStockBalanceRepository>();
        var batchRepoMock = new Mock<IInventoryBatchRepository>();
        var locationRepoMock = new Mock<IInventoryLocationRepository>();
        var currentUserMock = new Mock<ICurrentUser>();
        var idempotencyMock = new Mock<IIdempotencyService>();
        var outboxMock = new Mock<IOutboxService>();
        var auditLoggerMock = new Mock<IAuditLogger>();
        var syncWriterMock = new Mock<ISyncOutboxWriter>();
        var uowMock = new Mock<IUnitOfWork>();

        currentUserMock.SetupGet(u => u.UserId).Returns(_userId);
        currentUserMock.SetupGet(u => u.EmployeeId).Returns(_employeeId);
        currentUserMock.SetupGet(u => u.IsAuthenticated).Returns(true);
        currentUserMock.SetupGet(u => u.TraceId).Returns("trace-adj-sync-1");
        currentUserMock.SetupGet(u => u.Role).Returns(UserRole.Pharmacist.ToString());
        currentUserMock.Setup(u => u.CanAccessBranch(_branchId)).Returns(true);

        idempotencyMock
            .Setup(i => i.CheckAsync<CreateInventoryAdjustmentRequest, InventoryTxnDto>(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<Guid?>(),
                It.IsAny<CreateInventoryAdjustmentRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new IdempotencyCheckResult<InventoryTxnDto>());

        var productId = Guid.NewGuid();
        var uomId = Guid.NewGuid();
        var location = InventoryLocation.CreateDefaultSellable(_organizationId, _branchId, _fixedNow);
        var manufacturedOn = new DateOnly(2025, 11, 1);
        var expiresOn = new DateOnly(2027, 11, 1);
        var batch = InventoryBatch.CreateDatedBatch(_organizationId, productId, "LOT-2025-A", expiresOn, manufacturedOn, BatchQualityStatus.AVAILABLE, _fixedNow);
        var stockBalance = StockBalance.CreateInitial(_organizationId, location.LocationId, batch.BatchId, 0m, 0m, _fixedNow);

        locationRepoMock
            .Setup(l => l.GetByIdsAsync(_organizationId, _branchId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<InventoryLocation> { location });
        batchRepoMock
            .Setup(b => b.GetOrCreateBatchesAsync(
                _organizationId,
                It.IsAny<IReadOnlyCollection<(Guid ProductId, string BatchNumber, DateOnly? ExpiresOn, DateOnly? ManufacturedOn)>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, InventoryBatch> { [batch.BatchId] = batch });
        stockRepoMock
            .Setup(s => s.GetOrCreateForUpdateBatchAsync(
                _organizationId,
                It.IsAny<IReadOnlyCollection<(Guid LocationId, Guid BatchId)>>(),
                It.IsAny<DateTimeOffset>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<(Guid LocationId, Guid BatchId), StockBalance> { [(location.LocationId, batch.BatchId)] = stockBalance });

        var callOrder = new List<string>();
        var expectedAuditLogId = Guid.NewGuid();

        auditLoggerMock
            .Setup(a => a.LogWithIdAsync(
                "POST", "inventory", "INVENTORY_TXN", It.IsAny<Guid>(), null, It.IsAny<object?>(),
                _branchId, null, null, It.IsAny<CancellationToken>()))
            .Callback(() => callOrder.Add("AuditLogWithId"))
            .ReturnsAsync(expectedAuditLogId);

        PostInventoryAdjustmentSyncPayloadV1? capturedPayload = null;
        Guid capturedAggregateId = Guid.Empty;
        int capturedPayloadVersion = 0;

        syncWriterMock
            .Setup(w => w.EnqueueAsync(
                _branchId,
                SyncOperationType.POST_INVENTORY_ADJUSTMENT,
                It.IsAny<Guid>(),
                It.IsAny<PostInventoryAdjustmentSyncPayloadV1>(),
                It.IsAny<int>(),
                It.IsAny<CancellationToken>()))
            .Callback<Guid, SyncOperationType, Guid, PostInventoryAdjustmentSyncPayloadV1, int, CancellationToken>(
                (_, _, aggId, payload, version, _) =>
                {
                    callOrder.Add("SyncOutboxEnqueue");
                    capturedAggregateId = aggId;
                    capturedPayload = payload;
                    capturedPayloadVersion = version;
                })
            .ReturnsAsync(Guid.NewGuid());

        uowMock
            .Setup(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()))
            .Callback(() => callOrder.Add("CommitTransaction"))
            .Returns(Task.CompletedTask);

        var service = new InventoryAdjustmentService(
            txnRepoMock.Object,
            stockRepoMock.Object,
            batchRepoMock.Object,
            locationRepoMock.Object,
            _tenantContextMock.Object,
            currentUserMock.Object,
            _runtimeModeMock.Object,
            _dateTimeProviderMock.Object,
            uowMock.Object,
            idempotencyMock.Object,
            outboxMock.Object,
            auditLoggerMock.Object,
            syncOutboxWriter: syncWriterMock.Object);

        var request = new CreateInventoryAdjustmentRequest(
            BranchId: _branchId,
            TransactionType: InventoryTransactionType.ADJUSTMENT_IN,
            ReasonCode: "CYCLE_COUNT",
            Note: "Shelf recount +25",
            ReversesInventoryTxnId: null,
            Lines: new List<CreateInventoryAdjustmentLineRequest>
            {
                new(productId, uomId, location.LocationId, "LOT-2025-A", manufacturedOn, expiresOn, 25m, 14.50m)
            },
            IdempotencyKey: "idem-adj-dated-1");

        var result = await service.PostAdjustmentAsync(request);

        Assert.True(result.IsSuccess);
        var dto = result.Value!;
        Assert.NotNull(capturedPayload);
        Assert.Equal(dto.InventoryTxnId, capturedAggregateId);
        Assert.Equal(SyncPayloadVersions.SupportedPayloadVersion, capturedPayloadVersion);

        // Verify strict ordering inside the transaction: AuditLogWithId -> SyncOutboxEnqueue -> CommitTransaction
        Assert.Equal(new[] { "AuditLogWithId", "SyncOutboxEnqueue", "CommitTransaction" }, callOrder);
        auditLoggerMock.Verify(
            a => a.LogAsync(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<Guid>(),
                It.IsAny<object?>(), It.IsAny<object?>(), It.IsAny<Guid?>(),
                It.IsAny<AuditActorType?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()),
            Times.Never);

        // Verify exact SyncInventoryTxnFactV1 + SyncInventoryTxnLineFactV1 facts
        var txnFact = capturedPayload.InventoryTxn;
        Assert.Equal(dto.InventoryTxnId, txnFact.InventoryTxnId);
        Assert.Equal(_organizationId, txnFact.OrganizationId);
        Assert.Equal(_branchId, txnFact.BranchId);
        Assert.Equal(dto.TransactionNo, txnFact.TransactionNo);
        Assert.Equal(InventoryTransactionType.ADJUSTMENT_IN, txnFact.TransactionType);
        Assert.Equal(InventoryTransactionStatus.POSTED, txnFact.Status);
        Assert.Equal("CYCLE_COUNT", txnFact.ReasonCode);
        Assert.Equal("Shelf recount +25", txnFact.Note);
        Assert.Equal("idem-adj-dated-1", txnFact.IdempotencyKey);
        Assert.Equal(_employeeId, txnFact.CreatedByEmployeeId);
        Assert.Null(txnFact.ReversesInventoryTxnId);
        Assert.Null(txnFact.SalesOrderId);
        Assert.Null(txnFact.SalesReturnId);
        Assert.Equal(_fixedNow, txnFact.CreatedAt);
        Assert.Equal(_fixedNow, txnFact.PostedAt);

        var lineFact = Assert.Single(txnFact.Lines);
        Assert.Equal(dto.Lines[0].InventoryTxnLineId, lineFact.InventoryTxnLineId);
        Assert.Equal(productId, lineFact.ProductId);
        Assert.Equal(location.LocationId, lineFact.LocationId);
        Assert.Equal(batch.BatchId, lineFact.BatchId);
        Assert.Equal("LOT-2025-A", lineFact.BatchNumber);
        Assert.Equal(manufacturedOn, lineFact.ManufacturedOn);
        Assert.Equal(expiresOn, lineFact.ExpiresOn);
        Assert.Equal(uomId, lineFact.ProductUomId);
        Assert.Equal(25m, lineFact.EnteredQty);
        Assert.Equal(1m, lineFact.ConversionSnapshot);
        Assert.Equal(25m, lineFact.QuantityDeltaBase);
        Assert.Equal(14.50m, lineFact.UnitCostBase);
        Assert.Null(lineFact.SalesOrderLineId);
        Assert.Null(lineFact.SalesReturnLineId);

        // Verify exact SyncAuditFactDto facts
        var auditFact = capturedPayload.Audit;
        Assert.Equal(expectedAuditLogId, auditFact.AuditLogId);
        Assert.Equal(_userId, auditFact.ActorUserId);
        Assert.Equal(_employeeId, auditFact.ActorEmployeeId);
        Assert.Equal(AuditActorType.USER, auditFact.ActorType);
        Assert.Equal("POST", auditFact.Action);
        Assert.Equal("inventory", auditFact.EntitySchema);
        Assert.Equal("INVENTORY_TXN", auditFact.EntityName);
        Assert.Equal(dto.InventoryTxnId, auditFact.EntityId);
        Assert.Null(auditFact.SourcePromptId);
        Assert.Equal("trace-adj-sync-1", auditFact.TraceId);
        Assert.Equal(_fixedNow, auditFact.CreatedAt);
        Assert.Null(auditFact.BeforeData);
        Assert.Equal(AuditLogger.SerializeAuditPayload(dto), auditFact.AfterData);
    }

    [Fact]
    public async Task InventoryAdjustmentService_BranchLocalWithSyncWriter_Reversal_PreservesOriginalBatchDatesAndReversalLink()
    {
        var txnRepoMock = new Mock<IInventoryTxnRepository>();
        var stockRepoMock = new Mock<IStockBalanceRepository>();
        var batchRepoMock = new Mock<IInventoryBatchRepository>();
        var locationRepoMock = new Mock<IInventoryLocationRepository>();
        var currentUserMock = new Mock<ICurrentUser>();
        var idempotencyMock = new Mock<IIdempotencyService>();
        var outboxMock = new Mock<IOutboxService>();
        var auditLoggerMock = new Mock<IAuditLogger>();
        var syncWriterMock = new Mock<ISyncOutboxWriter>();
        var uowMock = new Mock<IUnitOfWork>();

        currentUserMock.SetupGet(u => u.UserId).Returns(_userId);
        currentUserMock.SetupGet(u => u.EmployeeId).Returns(_employeeId);
        currentUserMock.SetupGet(u => u.IsAuthenticated).Returns(true);
        currentUserMock.SetupGet(u => u.TraceId).Returns("trace-rev-sync-1");
        currentUserMock.SetupGet(u => u.Role).Returns(UserRole.Admin.ToString());
        currentUserMock.Setup(u => u.CanAccessBranch(_branchId)).Returns(true);

        idempotencyMock
            .Setup(i => i.CheckAsync<CreateInventoryAdjustmentRequest, InventoryTxnDto>(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<Guid?>(),
                It.IsAny<CreateInventoryAdjustmentRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new IdempotencyCheckResult<InventoryTxnDto>());

        var productId = Guid.NewGuid();
        var uomId = Guid.NewGuid();
        var locationId = Guid.NewGuid();
        var manufacturedOn = new DateOnly(2025, 4, 10);
        var expiresOn = new DateOnly(2027, 4, 10);
        var datedBatch = InventoryBatch.CreateDatedBatch(_organizationId, productId, "LOT-REV-01", expiresOn, manufacturedOn, BatchQualityStatus.AVAILABLE, _fixedNow);

        var originalTxn = InventoryTxn.CreateDraft(
            _organizationId, _branchId, "ADJ-ORIG-1", InventoryTransactionType.ADJUSTMENT_IN,
            "orig-key", _employeeId, _fixedNow.AddHours(-1), reasonCode: "COUNT");
        originalTxn.AddLine(productId, locationId, datedBatch.BatchId, uomId, 10m, 1m, 10m, 8.25m);
        typeof(InventoryTxnLine).GetProperty(nameof(InventoryTxnLine.Batch))!.SetValue(originalTxn.Lines.Single(), datedBatch);
        originalTxn.Post(_fixedNow.AddHours(-1));

        var stockBalance = StockBalance.CreateInitial(_organizationId, locationId, datedBatch.BatchId, 10m, 8.25m, _fixedNow.AddHours(-1));

        txnRepoMock
            .Setup(r => r.GetByIdWithLinesAsync(_organizationId, _branchId, originalTxn.InventoryTxnId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(originalTxn);
        txnRepoMock
            .Setup(r => r.HasPostedReversalAsync(_organizationId, _branchId, originalTxn.InventoryTxnId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        stockRepoMock
            .Setup(s => s.GetOrCreateForUpdateBatchAsync(
                _organizationId,
                It.IsAny<IReadOnlyCollection<(Guid LocationId, Guid BatchId)>>(),
                It.IsAny<DateTimeOffset>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<(Guid LocationId, Guid BatchId), StockBalance> { [(locationId, datedBatch.BatchId)] = stockBalance });

        var expectedAuditLogId = Guid.NewGuid();
        auditLoggerMock
            .Setup(a => a.LogWithIdAsync(
                "POST", "inventory", "INVENTORY_TXN", It.IsAny<Guid>(), null, It.IsAny<object?>(),
                _branchId, null, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(expectedAuditLogId);

        PostInventoryAdjustmentSyncPayloadV1? capturedPayload = null;
        syncWriterMock
            .Setup(w => w.EnqueueAsync(
                _branchId,
                SyncOperationType.POST_INVENTORY_ADJUSTMENT,
                It.IsAny<Guid>(),
                It.IsAny<PostInventoryAdjustmentSyncPayloadV1>(),
                SyncPayloadVersions.SupportedPayloadVersion,
                It.IsAny<CancellationToken>()))
            .Callback<Guid, SyncOperationType, Guid, PostInventoryAdjustmentSyncPayloadV1, int, CancellationToken>(
                (_, _, _, payload, _, _) => capturedPayload = payload)
            .ReturnsAsync(Guid.NewGuid());

        var service = new InventoryAdjustmentService(
            txnRepoMock.Object,
            stockRepoMock.Object,
            batchRepoMock.Object,
            locationRepoMock.Object,
            _tenantContextMock.Object,
            currentUserMock.Object,
            _runtimeModeMock.Object,
            _dateTimeProviderMock.Object,
            uowMock.Object,
            idempotencyMock.Object,
            outboxMock.Object,
            auditLoggerMock.Object,
            syncOutboxWriter: syncWriterMock.Object);

        var request = new CreateInventoryAdjustmentRequest(
            BranchId: _branchId,
            TransactionType: InventoryTransactionType.REVERSAL,
            ReasonCode: "DATA_ENTRY_ERROR",
            Note: "Undo erroneous count",
            ReversesInventoryTxnId: originalTxn.InventoryTxnId,
            Lines: null,
            IdempotencyKey: "idem-rev-1");

        var result = await service.PostAdjustmentAsync(request);

        Assert.True(result.IsSuccess);
        Assert.NotNull(capturedPayload);
        Assert.Equal(InventoryTransactionType.REVERSAL, capturedPayload.InventoryTxn.TransactionType);
        Assert.Equal(originalTxn.InventoryTxnId, capturedPayload.InventoryTxn.ReversesInventoryTxnId);
        Assert.Equal(expectedAuditLogId, capturedPayload.Audit.AuditLogId);

        var revLine = Assert.Single(capturedPayload.InventoryTxn.Lines);
        Assert.Equal(datedBatch.BatchId, revLine.BatchId);
        Assert.Equal("LOT-REV-01", revLine.BatchNumber);
        Assert.Equal(manufacturedOn, revLine.ManufacturedOn);
        Assert.Equal(expiresOn, revLine.ExpiresOn);
        Assert.Equal(-10m, revLine.QuantityDeltaBase);
        Assert.Equal(8.25m, revLine.UnitCostBase);
    }

    [Fact]
    public async Task InventoryAdjustmentService_WithoutSyncWriter_AndOnIdempotencyReplay_PreservesStage1Behavior()
    {
        var txnRepoMock = new Mock<IInventoryTxnRepository>();
        var stockRepoMock = new Mock<IStockBalanceRepository>();
        var batchRepoMock = new Mock<IInventoryBatchRepository>();
        var locationRepoMock = new Mock<IInventoryLocationRepository>();
        var currentUserMock = new Mock<ICurrentUser>();
        var idempotencyMock = new Mock<IIdempotencyService>();
        var outboxMock = new Mock<IOutboxService>();
        var auditLoggerMock = new Mock<IAuditLogger>();
        var syncWriterMock = new Mock<ISyncOutboxWriter>();
        var uowMock = new Mock<IUnitOfWork>();

        currentUserMock.SetupGet(u => u.UserId).Returns(_userId);
        currentUserMock.SetupGet(u => u.EmployeeId).Returns(_employeeId);
        currentUserMock.SetupGet(u => u.IsAuthenticated).Returns(true);
        currentUserMock.SetupGet(u => u.TraceId).Returns("trace-stage1-compat");
        currentUserMock.SetupGet(u => u.Role).Returns(UserRole.Admin.ToString());
        currentUserMock.Setup(u => u.CanAccessBranch(_branchId)).Returns(true);

        var productId = Guid.NewGuid();
        var uomId = Guid.NewGuid();
        var location = InventoryLocation.CreateDefaultSellable(_organizationId, _branchId, _fixedNow);
        var batch = InventoryBatch.CreateNonLotSystemBatch(_organizationId, productId, _fixedNow);
        var stockBalance = StockBalance.CreateInitial(_organizationId, location.LocationId, batch.BatchId, 0m, 0m, _fixedNow);

        locationRepoMock
            .Setup(l => l.GetByIdsAsync(_organizationId, _branchId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<InventoryLocation> { location });
        batchRepoMock
            .Setup(b => b.GetOrCreateBatchesAsync(
                _organizationId,
                It.IsAny<IReadOnlyCollection<(Guid ProductId, string BatchNumber, DateOnly? ExpiresOn, DateOnly? ManufacturedOn)>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, InventoryBatch> { [batch.BatchId] = batch });
        stockRepoMock
            .Setup(s => s.GetOrCreateForUpdateBatchAsync(
                _organizationId,
                It.IsAny<IReadOnlyCollection<(Guid LocationId, Guid BatchId)>>(),
                It.IsAny<DateTimeOffset>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<(Guid LocationId, Guid BatchId), StockBalance> { [(location.LocationId, batch.BatchId)] = stockBalance });

        idempotencyMock
            .Setup(i => i.CheckAsync<CreateInventoryAdjustmentRequest, InventoryTxnDto>(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<Guid?>(),
                It.IsAny<CreateInventoryAdjustmentRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new IdempotencyCheckResult<InventoryTxnDto>());

        // Part A: syncOutboxWriter == null -> uses Stage 1 LogAsync and never LogWithIdAsync.
        var serviceWithoutSyncWriter = new InventoryAdjustmentService(
            txnRepoMock.Object,
            stockRepoMock.Object,
            batchRepoMock.Object,
            locationRepoMock.Object,
            _tenantContextMock.Object,
            currentUserMock.Object,
            _runtimeModeMock.Object,
            _dateTimeProviderMock.Object,
            uowMock.Object,
            idempotencyMock.Object,
            outboxMock.Object,
            auditLoggerMock.Object);

        var request = new CreateInventoryAdjustmentRequest(
            _branchId,
            InventoryTransactionType.OPENING_BALANCE,
            "INIT",
            null,
            null,
            new List<CreateInventoryAdjustmentLineRequest>
            {
                new(productId, uomId, location.LocationId, "NON-LOT", null, null, 5m, 10m)
            },
            "idem-legacy-1");

        var firstResult = await serviceWithoutSyncWriter.PostAdjustmentAsync(request);
        Assert.True(firstResult.IsSuccess);
        auditLoggerMock.Verify(
            a => a.LogAsync("POST", "inventory", "INVENTORY_TXN", firstResult.Value!.InventoryTxnId, null, firstResult.Value, _branchId, null, null, It.IsAny<CancellationToken>()),
            Times.Once);
        auditLoggerMock.Verify(
            a => a.LogWithIdAsync(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<Guid>(),
                It.IsAny<object?>(), It.IsAny<object?>(), It.IsAny<Guid?>(),
                It.IsAny<AuditActorType?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()),
            Times.Never);

        // Part B: Idempotency replay with syncOutboxWriter injected -> MUST NOT enqueue sync outbox or audit log.
        auditLoggerMock.Invocations.Clear();
        idempotencyMock
            .Setup(i => i.CheckAsync<CreateInventoryAdjustmentRequest, InventoryTxnDto>(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<Guid?>(),
                It.IsAny<CreateInventoryAdjustmentRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new IdempotencyCheckResult<InventoryTxnDto> { IsReplay = true, ReplayedResponse = firstResult.Value });

        var serviceWithSyncWriter = new InventoryAdjustmentService(
            txnRepoMock.Object,
            stockRepoMock.Object,
            batchRepoMock.Object,
            locationRepoMock.Object,
            _tenantContextMock.Object,
            currentUserMock.Object,
            _runtimeModeMock.Object,
            _dateTimeProviderMock.Object,
            uowMock.Object,
            idempotencyMock.Object,
            outboxMock.Object,
            auditLoggerMock.Object,
            syncOutboxWriter: syncWriterMock.Object);

        var replayResult = await serviceWithSyncWriter.PostAdjustmentAsync(request);
        Assert.True(replayResult.IsSuccess);
        Assert.Equal(firstResult.Value!.InventoryTxnId, replayResult.Value!.InventoryTxnId);

        syncWriterMock.Verify(
            w => w.EnqueueAsync(
                It.IsAny<Guid>(), It.IsAny<SyncOperationType>(), It.IsAny<Guid>(),
                It.IsAny<PostInventoryAdjustmentSyncPayloadV1>(), It.IsAny<int>(), It.IsAny<CancellationToken>()),
            Times.Never);
        auditLoggerMock.Verify(
            a => a.LogWithIdAsync(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<Guid>(),
                It.IsAny<object?>(), It.IsAny<object?>(), It.IsAny<Guid?>(),
                It.IsAny<AuditActorType?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()),
            Times.Never);
        auditLoggerMock.Verify(
            a => a.LogAsync(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<Guid>(),
                It.IsAny<object?>(), It.IsAny<object?>(), It.IsAny<Guid?>(),
                It.IsAny<AuditActorType?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    // -------------------------------------------------------------------------
    // 4. SyncBranchCursorRepository Non-Relational Fallback & SyncPayloads Hashing
    // -------------------------------------------------------------------------

    [Fact]
    public async Task SyncBranchCursorRepository_InMemoryFallback_CreatesReusesBeforeSaveAndReadsAsNoTracking()
    {
        var tenantContext = new TenantContext();
        tenantContext.SetTenant(_organizationId);

        var options = new DbContextOptionsBuilder<PharmacyDbContext>()
            .UseInMemoryDatabase($"sync-cursor-unit-{Guid.NewGuid():N}")
            .Options;

        await using var dbContext = new PharmacyDbContext(options, tenantContext);
        var repository = new SyncBranchCursorRepository(dbContext);

        // Guard clauses
        await Assert.ThrowsAsync<ArgumentException>(() => repository.GetOrCreateForUpdateAsync(Guid.Empty, _branchId));
        await Assert.ThrowsAsync<ArgumentException>(() => repository.GetOrCreateForUpdateAsync(_organizationId, Guid.Empty));
        await Assert.ThrowsAsync<ArgumentException>(() => repository.GetByBranchAsync(Guid.Empty, _branchId));
        await Assert.ThrowsAsync<ArgumentException>(() => repository.GetByBranchAsync(_organizationId, Guid.Empty));

        // Non-existent cursor returns null on read
        Assert.Null(await repository.GetByBranchAsync(_organizationId, _branchId));

        // First GetOrCreateForUpdateAsync stages an initial cursor in Added state
        var firstCursor = await repository.GetOrCreateForUpdateAsync(_organizationId, _branchId);
        Assert.Equal(EntityState.Added, dbContext.Entry(firstCursor).State);
        Assert.Equal(1L, firstCursor.AllocateNextIssuedSequence());

        // Second GetOrCreateForUpdateAsync BEFORE SaveChangesAsync resolves the exact same tracked Added instance
        var secondCursor = await repository.GetOrCreateForUpdateAsync(_organizationId, _branchId);
        Assert.Same(firstCursor, secondCursor);
        Assert.Equal(2L, secondCursor.AllocateNextIssuedSequence());

        await dbContext.SaveChangesAsync();

        // GetByBranchAsync returns an untracked snapshot with persisted sequence 2
        await using var readContext = new PharmacyDbContext(options, tenantContext);
        var readRepository = new SyncBranchCursorRepository(readContext);
        var snapshot = await readRepository.GetByBranchAsync(_organizationId, _branchId);
        Assert.NotNull(snapshot);
        Assert.Equal(2L, snapshot.LastIssuedSequence);
        Assert.Equal(0L, snapshot.LastAppliedSequence);
        Assert.Equal(string.Empty, snapshot.LastAppliedCloudCursor);
        Assert.Equal(EntityState.Detached, readContext.Entry(snapshot).State);

        // Subsequent GetOrCreateForUpdateAsync in fresh context loads persisted cursor and continues at 3
        var persistedCursor = await readRepository.GetOrCreateForUpdateAsync(_organizationId, _branchId);
        Assert.Equal(3L, persistedCursor.AllocateNextIssuedSequence());
    }

    [Fact]
    public void SyncPayloadsV1_CompleteSalesOrderAndPostSalesReturn_ProduceDeterministicCanonicalSha256Hashes()
    {
        Assert.Equal(1, SyncPayloadVersions.SupportedPayloadVersion);

        var audit = new SyncAuditFactDto(
            Guid.NewGuid(), _userId, _employeeId, AuditActorType.USER,
            "COMPLETE", "sales", "SALES_ORDER", Guid.NewGuid(), null, "trace-sales", _fixedNow);

        var orderId = Guid.NewGuid();
        var orderLineId = Guid.NewGuid();
        var invoiceId = Guid.NewGuid();
        var invoiceLineId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var uomId = Guid.NewGuid();
        var locationId = Guid.NewGuid();
        var batchId = Guid.NewGuid();

        var saleIssueTxn = new SyncInventoryTxnFactV1(
            Guid.NewGuid(), _organizationId, _branchId, "SALE-001",
            InventoryTransactionType.SALE_ISSUE, InventoryTransactionStatus.POSTED,
            null, null, "sale-idem-1", _employeeId, null, orderId, null, _fixedNow, _fixedNow,
            new[]
            {
                new SyncInventoryTxnLineFactV1(
                    Guid.NewGuid(), productId, locationId, batchId, "LOT-S1",
                    new DateOnly(2025, 1, 1), new DateOnly(2027, 1, 1), uomId,
                    2m, 1m, -2m, 5.00m, SalesOrderLineId: orderLineId)
            });

        var completeOrderPayload1 = new CompleteSalesOrderSyncPayloadV1(
            new SyncSalesOrderFactV1(
                orderId, _organizationId, _branchId, _employeeId, "ORD-001",
                OrderChannel.POS, SalesOrderStatus.COMPLETED, "EGP", "sale-idem-1", _fixedNow, _fixedNow,
                new[]
                {
                    new SyncSalesOrderLineFactV1(orderLineId, productId, uomId, 2m, 1m, 2m, 20.00m, 0m, 0.14m, 5.60m, 45.60m, _fixedNow, _fixedNow)
                }),
            new SyncSalesInvoiceFactV1(
                invoiceId, _organizationId, _branchId, orderId, "INV-001",
                SalesInvoiceStatus.ISSUED, "EGP", 40.00m, 0m, 5.60m, 45.60m, 45.60m, 0m,
                SalesPaymentStatus.PAID, _fixedNow, _fixedNow, _fixedNow,
                new[]
                {
                    new SyncSalesInvoiceLineFactV1(invoiceLineId, orderLineId, productId, uomId, 2m, 1m, 2m, 20.00m, 0m, 0.14m, 5.60m, 40.00m, 45.60m, 5.00m)
                }),
            new SyncSalesPaymentFactV1(
                Guid.NewGuid(), _organizationId, _branchId, invoiceId, _employeeId,
                45.60m, 50.00m, 4.40m, PaymentMethod.CASH, "sale-idem-1", _fixedNow, null),
            saleIssueTxn,
            audit);

        // Equivalent decimal scale (2.00m vs 2m, 45.6m vs 45.60m) must hash identically under CanonicalJsonHasher.
        var completeOrderPayload2 = completeOrderPayload1 with
        {
            SalesPayment = completeOrderPayload1.SalesPayment with { AmountDue = 45.6m, CashTenderedAmount = 50m, ChangeAmount = 4.4m }
        };

        var hash1 = CanonicalJsonHasher.ComputeSha256Hex(completeOrderPayload1);
        var hash2 = CanonicalJsonHasher.ComputeSha256Hex(completeOrderPayload2);
        Assert.Equal(64, hash1.Length);
        Assert.Equal(hash1, hash2);

        var returnId = Guid.NewGuid();
        var returnPayload = new PostSalesReturnSyncPayloadV1(
            new SyncSalesReturnFactV1(
                returnId, _organizationId, invoiceId, _branchId, _employeeId, _employeeId,
                "RET-001", SalesReturnStatus.POSTED, "CUSTOMER_RETURN", 22.80m, SalesRefundStatus.REFUNDED,
                "ret-idem-1", _fixedNow,
                new[]
                {
                    new SyncSalesReturnLineFactV1(Guid.NewGuid(), invoiceLineId, productId, batchId, locationId, 1m, 22.80m, ReturnDisposition.RESTOCK)
                }),
            new SyncSalesRefundFactV1(Guid.NewGuid(), _organizationId, _branchId, returnId, invoiceId, _employeeId, 22.80m, PaymentMethod.CASH, "ret-idem-1", _fixedNow),
            saleIssueTxn with { TransactionType = InventoryTransactionType.SALES_RETURN_IN, SalesOrderId = null, SalesReturnId = returnId },
            ScrapOutTxn: null,
            audit);

        var returnHash = CanonicalJsonHasher.ComputeSha256Hex(returnPayload);
        Assert.Equal(64, returnHash.Length);
        Assert.All(returnHash, ch => Assert.True(ch is (>= '0' and <= '9') or (>= 'a' and <= 'f')));
    }

    private SyncOutboxWriter CreateWriter() => new(
        _cursorRepoMock.Object,
        _outboxRepoMock.Object,
        _unitOfWorkMock.Object,
        _tenantContextMock.Object,
        _runtimeModeMock.Object,
        _dateTimeProviderMock.Object);
}

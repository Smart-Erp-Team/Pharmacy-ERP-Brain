using System.Security.Cryptography;
using PharmacyERP.Application.Features.Identity.DTOs;
using PharmacyERP.Application.Features.Integration.Interfaces;
using PharmacyERP.Application.Features.Sync.Services.Interfaces;
using PharmacyERP.Infrastructure.Persistence.Repositories.Integration;

namespace PharmacyERP.UnitTests.Application.Sync;

/// <summary>
/// High-signal unit tests covering Stage 2 Task AH-09:
/// enrolled-branch credential hash persistence &amp; authentication, exact-fact sync application
/// across all three Stage 2 operation types (plus AH-10 inferred retry), deduplication/idempotency,
/// sequence contiguity &amp; head-of-line blocking, batch attribute conflicts (§8.9.3),
/// deterministic rollback-to-CONFLICT vs transient exception propagation, and <see cref="SyncSalesFactRepository"/>.
/// </summary>
public sealed class SyncPushServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 14, 0, 0, TimeSpan.Zero);

    // =========================================================================
    // 1. BranchService.RedeemEnrollmentAsync: Runtime Credential Hash & Expiry
    // =========================================================================

    [Fact]
    public async Task BranchService_RedeemEnrollmentAsync_PersistsRuntimeCredentialSha256HashAnd24HourExpiryAtomically()
    {
        var orgId = Guid.NewGuid();
        var branch = Branch.Create(orgId, "BR-SYNC-01", "Sync Branch", new Address("10 Nile St", null, "Cairo", null, null, "EG"));
        const string clearEnrollmentToken = "one-time-enrollment-token-secret";
        var tokenHash = SHA256.HashData(Encoding.UTF8.GetBytes(clearEnrollmentToken));
        var enrollment = BranchEnrollment.Create(orgId, branch.BranchId, tokenHash, Now.AddMinutes(15), Now.AddMinutes(-1));
        typeof(BranchEnrollment).GetProperty(nameof(BranchEnrollment.Branch))!.SetValue(enrollment, branch);

        var enrollmentsRepo = new Mock<IBranchEnrollmentRepository>();
        enrollmentsRepo
            .Setup(repo => repo.FindOrganizationIdByTokenHashAsync(It.IsAny<byte[]>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(orgId);
        enrollmentsRepo
            .Setup(repo => repo.GetByTokenHashAsync(It.IsAny<byte[]>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(enrollment);

        var uow = new Mock<IUnitOfWork>();
        var clock = new Mock<IDateTimeProvider>();
        clock.SetupGet(c => c.UtcNow).Returns(Now);

        var runtimeMode = new Mock<IRuntimeModeProvider>();
        runtimeMode.SetupGet(r => r.CurrentMode).Returns(ErpRuntimeMode.Cloud);

        var service = new BranchService(
            new Mock<IBranchRepository>().Object,
            enrollmentsRepo.Object,
            new Mock<IBranchDefaultLocationSeeder>().Object,
            uow.Object,
            new Mock<IAuditLogger>().Object,
            new Mock<IOutboxService>().Object,
            new Mock<IIdempotencyService>().Object,
            new TenantContext(),
            new Mock<ICurrentUser>().Object,
            clock.Object,
            runtimeMode.Object);

        var result = await service.RedeemEnrollmentAsync(new RedeemBranchEnrollmentRequest { Token = clearEnrollmentToken });

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);
        Assert.False(string.IsNullOrWhiteSpace(result.Value!.RuntimeCredential));
        Assert.Equal(Now.AddHours(24), result.Value.CredentialExpiry);
        Assert.Equal(Now, enrollment.UsedAt);
        Assert.Equal(Now.AddHours(24), enrollment.RuntimeCredentialExpiresAt);

        var expectedHash = SHA256.HashData(Encoding.UTF8.GetBytes(result.Value.RuntimeCredential));
        Assert.NotNull(enrollment.RuntimeCredentialHash);
        Assert.Equal(32, enrollment.RuntimeCredentialHash!.Length);
        Assert.Equal(expectedHash, enrollment.RuntimeCredentialHash);
        uow.Verify(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task BranchService_RedeemEnrollmentAsync_ExpiredToken_DoesNotPersistCredentialHashAndRollsBack()
    {
        var orgId = Guid.NewGuid();
        var branch = Branch.Create(orgId, "BR-EXP", "Expired Branch", new Address("10 Nile St", null, "Cairo", null, null, "EG"));
        const string clearEnrollmentToken = "expired-enrollment-token";
        var tokenHash = SHA256.HashData(Encoding.UTF8.GetBytes(clearEnrollmentToken));
        var enrollment = BranchEnrollment.Create(orgId, branch.BranchId, tokenHash, Now.AddMinutes(-1), Now.AddMinutes(-16));
        typeof(BranchEnrollment).GetProperty(nameof(BranchEnrollment.Branch))!.SetValue(enrollment, branch);

        var enrollmentsRepo = new Mock<IBranchEnrollmentRepository>();
        enrollmentsRepo
            .Setup(repo => repo.FindOrganizationIdByTokenHashAsync(It.IsAny<byte[]>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(orgId);
        enrollmentsRepo
            .Setup(repo => repo.GetByTokenHashAsync(It.IsAny<byte[]>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(enrollment);

        var uow = new Mock<IUnitOfWork>();
        var clock = new Mock<IDateTimeProvider>();
        clock.SetupGet(c => c.UtcNow).Returns(Now);
        var runtimeMode = new Mock<IRuntimeModeProvider>();
        runtimeMode.SetupGet(r => r.CurrentMode).Returns(ErpRuntimeMode.Cloud);

        var service = new BranchService(
            new Mock<IBranchRepository>().Object,
            enrollmentsRepo.Object,
            new Mock<IBranchDefaultLocationSeeder>().Object,
            uow.Object,
            new Mock<IAuditLogger>().Object,
            new Mock<IOutboxService>().Object,
            new Mock<IIdempotencyService>().Object,
            new TenantContext(),
            new Mock<ICurrentUser>().Object,
            clock.Object,
            runtimeMode.Object);

        var result = await service.RedeemEnrollmentAsync(new RedeemBranchEnrollmentRequest { Token = clearEnrollmentToken });

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.UNAUTHORIZED, result.ErrorCode);
        Assert.Null(enrollment.RuntimeCredentialHash);
        Assert.Null(enrollment.RuntimeCredentialExpiresAt);
        Assert.Null(enrollment.UsedAt);
        uow.Verify(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    // =========================================================================
    // 2. BranchSyncAuthenticator Tests
    // =========================================================================

    [Fact]
    public async Task BranchSyncAuthenticator_PreBoundTenantContext_Rejects401WithoutSystemBypassOrDatabaseQuery()
    {
        var tenantContext = new Mock<ITenantContext>();
        tenantContext.SetupGet(t => t.IsTenantBound).Returns(true);
        tenantContext.SetupGet(t => t.OrganizationId).Returns(Guid.NewGuid());

        var snapshotRepo = new Mock<ISyncSnapshotRepository>();
        var uow = new Mock<IUnitOfWork>();
        var clock = new Mock<IDateTimeProvider>();
        clock.SetupGet(c => c.UtcNow).Returns(Now);

        var authenticator = new BranchSyncAuthenticator(snapshotRepo.Object, uow.Object, tenantContext.Object, clock.Object);

        var result = await authenticator.AuthenticateAsync("valid-looking-branch-token");

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.UNAUTHORIZED, result.ErrorCode);
        Assert.Equal(
            "Enrolled-branch sync endpoints do not accept user Bearer authentication alongside X-Branch-Enrollment-Token.",
            result.ErrorMessage);

        tenantContext.Verify(t => t.AllowSystemBypass(), Times.Never);
        tenantContext.Verify(t => t.SetTenant(It.IsAny<Guid>()), Times.Never);
        uow.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
        snapshotRepo.Verify(
            r => r.FindActiveEnrollmentByCredentialHashAsync(It.IsAny<byte[]>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task BranchSyncAuthenticator_MissingOrBlankToken_Returns401WithoutOpeningTransaction(string? token)
    {
        var tenantContext = new TenantContext();
        var snapshotRepo = new Mock<ISyncSnapshotRepository>();
        var uow = new Mock<IUnitOfWork>();
        var clock = new Mock<IDateTimeProvider>();
        clock.SetupGet(c => c.UtcNow).Returns(Now);

        var authenticator = new BranchSyncAuthenticator(snapshotRepo.Object, uow.Object, tenantContext, clock.Object);

        var result = await authenticator.AuthenticateAsync(token);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.UNAUTHORIZED, result.ErrorCode);
        Assert.False(tenantContext.IsSystemBypassAllowed);
        Assert.False(tenantContext.IsTenantBound);
        uow.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task BranchSyncAuthenticator_FailedLookup_ClearsSystemBypassOnTenantContext()
    {
        var tenantContext = new TenantContext();
        var uow = new Mock<IUnitOfWork>();
        var clock = new Mock<IDateTimeProvider>();
        clock.SetupGet(c => c.UtcNow).Returns(Now);
        var snapshotRepo = new Mock<ISyncSnapshotRepository>();
        snapshotRepo
            .Setup(r => r.FindActiveEnrollmentByCredentialHashAsync(It.IsAny<byte[]>(), Now, It.IsAny<CancellationToken>()))
            .ReturnsAsync((BranchEnrollment?)null);

        var authenticator = new BranchSyncAuthenticator(snapshotRepo.Object, uow.Object, tenantContext, clock.Object);

        var result = await authenticator.AuthenticateAsync("unknown-branch-token");

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.UNAUTHORIZED, result.ErrorCode);
        Assert.False(tenantContext.IsSystemBypassEnabled);
        Assert.False(tenantContext.IsSystemBypassAllowed);
    }

    [Fact]
    public async Task BranchSyncAuthenticator_ValidCredential_TrimsHashesDiscoversRollsBackAndBindsTenant()
    {
        var orgId = Guid.NewGuid();
        var branch = Branch.Create(orgId, "BR-AUTH", "Auth Branch", new Address("1 St", null, "Cairo", null, null, "EG"));
        const string rawCredential = "runtime-sync-credential-secret-abc";
        var expectedHash = SHA256.HashData(Encoding.UTF8.GetBytes(rawCredential));

        var enrollment = CreateRedeemedEnrollment(orgId, branch, expectedHash, Now.AddHours(24));

        var tenantContext = new TenantContext();
        var uow = new Mock<IUnitOfWork>();
        var clock = new Mock<IDateTimeProvider>();
        clock.SetupGet(c => c.UtcNow).Returns(Now);

        byte[]? capturedHash = null;
        var bypassWasActiveDuringLookup = false;
        var snapshotRepo = new Mock<ISyncSnapshotRepository>();
        snapshotRepo
            .Setup(r => r.FindActiveEnrollmentByCredentialHashAsync(It.IsAny<byte[]>(), Now, It.IsAny<CancellationToken>()))
            .Callback<byte[], DateTimeOffset, CancellationToken>((hash, _, _) =>
            {
                capturedHash = hash;
                bypassWasActiveDuringLookup = tenantContext.IsSystemBypassEnabled;
            })
            .ReturnsAsync(enrollment);

        var authenticator = new BranchSyncAuthenticator(snapshotRepo.Object, uow.Object, tenantContext, clock.Object);

        var result = await authenticator.AuthenticateAsync($"  {rawCredential}  ", orgId, branch.BranchId);

        Assert.True(result.IsSuccess);
        Assert.Equal(orgId, result.Value!.OrganizationId);
        Assert.Equal(branch.BranchId, result.Value.BranchId);
        Assert.Equal(enrollment.EnrollmentId, result.Value.EnrollmentId);
        Assert.True(bypassWasActiveDuringLookup);
        Assert.Equal(expectedHash, capturedHash);
        Assert.True(tenantContext.IsTenantBound);
        Assert.Equal(orgId, tenantContext.OrganizationId);
        Assert.False(tenantContext.IsSystemBypassEnabled);
        Assert.False(tenantContext.IsSystemBypassAllowed);
        uow.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        uow.Verify(u => u.RollbackTransactionAsync(CancellationToken.None), Times.Once);
        uow.Verify(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task BranchSyncAuthenticator_ExpiredOrInactiveBranchEnrollment_Returns401AndDoesNotBindTenant()
    {
        var orgId = Guid.NewGuid();
        var inactiveBranch = Branch.Create(orgId, "BR-INACT", "Inactive Branch", new Address("1 St", null, "Cairo", null, null, "EG"));
        inactiveBranch.SetActive(false);

        const string credential = "credential-for-inactive-branch";
        var credentialHash = SHA256.HashData(Encoding.UTF8.GetBytes(credential));
        var inactiveEnrollment = CreateRedeemedEnrollment(orgId, inactiveBranch, credentialHash, Now.AddHours(24));

        var tenantContext = new TenantContext();
        var uow = new Mock<IUnitOfWork>();
        var clock = new Mock<IDateTimeProvider>();
        clock.SetupGet(c => c.UtcNow).Returns(Now);

        var snapshotRepo = new Mock<ISyncSnapshotRepository>();
        snapshotRepo
            .Setup(r => r.FindActiveEnrollmentByCredentialHashAsync(It.IsAny<byte[]>(), Now, It.IsAny<CancellationToken>()))
            .ReturnsAsync(inactiveEnrollment);

        var authenticator = new BranchSyncAuthenticator(snapshotRepo.Object, uow.Object, tenantContext, clock.Object);

        var inactiveResult = await authenticator.AuthenticateAsync(credential);
        Assert.False(inactiveResult.IsSuccess);
        Assert.Equal(ErrorCode.UNAUTHORIZED, inactiveResult.ErrorCode);
        Assert.False(tenantContext.IsTenantBound);

        // Also verify expired runtime credential fails defensively even if repository returned it.
        var activeBranch = Branch.Create(orgId, "BR-ACT", "Active Branch", new Address("1 St", null, "Cairo", null, null, "EG"));
        var expiredEnrollment = CreateRedeemedEnrollment(orgId, activeBranch, credentialHash, Now.AddSeconds(1));
        clock.SetupGet(c => c.UtcNow).Returns(Now.AddSeconds(5));
        snapshotRepo
            .Setup(r => r.FindActiveEnrollmentByCredentialHashAsync(It.IsAny<byte[]>(), Now.AddSeconds(5), It.IsAny<CancellationToken>()))
            .ReturnsAsync(expiredEnrollment);

        var expiredResult = await authenticator.AuthenticateAsync(credential);
        Assert.False(expiredResult.IsSuccess);
        Assert.Equal(ErrorCode.UNAUTHORIZED, expiredResult.ErrorCode);
        Assert.False(tenantContext.IsTenantBound);
    }

    [Fact]
    public async Task BranchSyncAuthenticator_MismatchedOrgOrBranch_Returns403ForbiddenOrForbiddenBranch()
    {
        var orgId = Guid.NewGuid();
        var branch = Branch.Create(orgId, "BR-SCOPE", "Scoped Branch", new Address("1 St", null, "Cairo", null, null, "EG"));
        const string credential = "scoped-branch-credential";
        var credentialHash = SHA256.HashData(Encoding.UTF8.GetBytes(credential));
        var enrollment = CreateRedeemedEnrollment(orgId, branch, credentialHash, Now.AddHours(24));

        var snapshotRepo = new Mock<ISyncSnapshotRepository>();
        snapshotRepo
            .Setup(r => r.FindActiveEnrollmentByCredentialHashAsync(It.IsAny<byte[]>(), Now, It.IsAny<CancellationToken>()))
            .ReturnsAsync(enrollment);
        var uow = new Mock<IUnitOfWork>();
        var clock = new Mock<IDateTimeProvider>();
        clock.SetupGet(c => c.UtcNow).Returns(Now);

        var tenantForOrgMismatch = new TenantContext();
        var authOrgMismatch = new BranchSyncAuthenticator(snapshotRepo.Object, uow.Object, tenantForOrgMismatch, clock.Object);
        var orgMismatchResult = await authOrgMismatch.AuthenticateAsync(credential, Guid.NewGuid(), branch.BranchId);

        Assert.False(orgMismatchResult.IsSuccess);
        Assert.Equal(ErrorCode.FORBIDDEN, orgMismatchResult.ErrorCode);
        Assert.False(tenantForOrgMismatch.IsSystemBypassEnabled);

        var tenantForBranchMismatch = new TenantContext();
        var authBranchMismatch = new BranchSyncAuthenticator(snapshotRepo.Object, uow.Object, tenantForBranchMismatch, clock.Object);
        var branchMismatchResult = await authBranchMismatch.AuthenticateAsync(credential, orgId, Guid.NewGuid());

        Assert.False(branchMismatchResult.IsSuccess);
        Assert.Equal(ErrorCode.FORBIDDEN_BRANCH, branchMismatchResult.ErrorCode);
        Assert.False(tenantForBranchMismatch.IsSystemBypassEnabled);
    }

    // =========================================================================
    // 3. Happy Paths for All 3 Stage 2 Operation Types + Deterministic Locking
    // =========================================================================

    [Fact]
    public async Task PushOperationsAsync_PostInventoryAdjustment_UpsertsBatchFlushesBeforeLockUpdatesBalancesReplicatesAuditAndEmitsOutbox()
    {
        var harness = new SyncPushTestHarness();
        var productId = Guid.NewGuid();
        var uomId = Guid.NewGuid();
        var locA = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var locB = Guid.Parse("22222222-2222-2222-2222-222222222222");
        var expiresOn = new DateOnly(2028, 6, 30);
        var manufacturedOn = new DateOnly(2026, 6, 1);
        var batchId = DeterministicBatchIdGenerator.Generate(harness.OrganizationId, productId, "LOT-A1", expiresOn);
        var txnId = Guid.NewGuid();
        var auditId = Guid.NewGuid();

        // Supply lines in reverse location order (locB before locA) to prove deterministic (LocationId, BatchId) lock sorting.
        var payload = new PostInventoryAdjustmentSyncPayloadV1(
            InventoryTxn: new SyncInventoryTxnFactV1(
                InventoryTxnId: txnId,
                OrganizationId: harness.OrganizationId,
                BranchId: harness.BranchId,
                TransactionNo: "ADJ-20261201-0001",
                TransactionType: InventoryTransactionType.ADJUSTMENT_IN,
                Status: InventoryTransactionStatus.POSTED,
                ReasonCode: "STOCK_COUNT",
                Note: "Branch cycle count",
                IdempotencyKey: "adj-idem-1",
                CreatedByEmployeeId: harness.EmployeeId,
                ReversesInventoryTxnId: null,
                SalesOrderId: null,
                SalesReturnId: null,
                CreatedAt: Now.AddMinutes(-2),
                PostedAt: Now.AddMinutes(-1),
                Lines: new[]
                {
                    new SyncInventoryTxnLineFactV1(
                        Guid.NewGuid(), productId, locB, batchId, "LOT-A1", manufacturedOn, expiresOn,
                        uomId, 5m, 1m, 5m, 12.50m),
                    new SyncInventoryTxnLineFactV1(
                        Guid.NewGuid(), productId, locA, batchId, "LOT-A1", manufacturedOn, expiresOn,
                        uomId, 10m, 1m, 10m, 12.50m)
                }),
            Audit: new SyncAuditFactDto(
                AuditLogId: auditId,
                ActorUserId: harness.UserId,
                ActorEmployeeId: harness.EmployeeId,
                ActorType: AuditActorType.USER,
                Action: "POST",
                EntitySchema: "inventory",
                EntityName: "INVENTORY_TXN",
                EntityId: txnId,
                SourcePromptId: null,
                TraceId: "00-11111111111111111111111111111111-1111111111111111-01",
                CreatedAt: Now.AddMinutes(-1),
                BeforeData: null,
                AfterData: "{\"transaction_no\":\"ADJ-20261201-0001\"}"));

        var balanceA = StockBalance.CreateInitial(harness.OrganizationId, locA, batchId, 0m, 0m, Now.AddDays(-1));
        var balanceB = StockBalance.CreateInitial(harness.OrganizationId, locB, batchId, 2m, 10m, Now.AddDays(-1));

        var callSequence = new List<string>();
        IReadOnlyCollection<(Guid LocationId, Guid BatchId)>? lockedKeys = null;
        InventoryTxn? persistedTxn = null;
        InventoryTransactionStatus? statusAtAdd = null;
        AuditLog? replicatedAudit = null;
        InventoryBatch? addedBatch = null;

        harness.BatchRepo
            .Setup(r => r.GetByIdsAsync(
                harness.OrganizationId,
                It.IsAny<IReadOnlyCollection<Guid>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, InventoryBatch>());
        harness.BatchRepo
            .Setup(r => r.GetOrCreateBatchesAsync(
                harness.OrganizationId,
                It.IsAny<IReadOnlyCollection<(Guid ProductId, string BatchNumber, DateOnly? ExpiresOn, DateOnly? ManufacturedOn)>>(),
                It.IsAny<CancellationToken>()))
            .Callback(() => callSequence.Add("UpsertBatch"))
            .ReturnsAsync(() =>
            {
                addedBatch = InventoryBatch.CreateDatedBatch(
                    harness.OrganizationId, productId, "LOT-A1", expiresOn, manufacturedOn, now: Now.AddMinutes(-2));
                return new Dictionary<Guid, InventoryBatch> { [addedBatch.BatchId] = addedBatch };
            });

        harness.UnitOfWork
            .Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Callback(() => callSequence.Add("SaveChanges"))
            .ReturnsAsync(1);

        harness.StockBalanceRepo
            .Setup(r => r.GetOrCreateForUpdateBatchAsync(
                harness.OrganizationId,
                It.IsAny<IReadOnlyCollection<(Guid LocationId, Guid BatchId)>>(),
                It.IsAny<DateTimeOffset>(),
                It.IsAny<CancellationToken>()))
            .Callback<Guid, IReadOnlyCollection<(Guid LocationId, Guid BatchId)>, DateTimeOffset, CancellationToken>((_, keys, _, _) =>
            {
                lockedKeys = keys.ToArray();
                callSequence.Add("LockStockBalances");
            })
            .ReturnsAsync(new Dictionary<(Guid LocationId, Guid BatchId), StockBalance>
            {
                [(locA, batchId)] = balanceA,
                [(locB, batchId)] = balanceB
            });

        harness.InventoryTxnRepo
            .Setup(r => r.AddAsync(It.IsAny<InventoryTxn>(), It.IsAny<CancellationToken>()))
            .Callback<InventoryTxn, CancellationToken>((txn, _) =>
            {
                persistedTxn = txn;
                statusAtAdd = txn.Status;
                callSequence.Add("AddInventoryTxnDraft");
            })
            .Returns(Task.CompletedTask);

        harness.AuditLogRepo
            .Setup(r => r.AddAsync(It.IsAny<AuditLog>(), It.IsAny<CancellationToken>()))
            .Callback<AuditLog, CancellationToken>((audit, _) => replicatedAudit = audit)
            .Returns(Task.CompletedTask);

        var opItem = CreateOperationItem(Guid.NewGuid(), 1, SyncOperationType.POST_INVENTORY_ADJUSTMENT, payload);
        var result = await harness.PushService.ProcessBatchAsync(
            harness.EnrollmentToken,
            new SyncOperationBatchRequest(harness.OrganizationId, harness.BranchId, new[] { opItem }));

        Assert.True(result.IsSuccess);
        Assert.Equal(1L, result.Value!.HighestContiguousAppliedSequence);
        Assert.Single(result.Value.Results);
        Assert.Equal(SyncDeliveryOutcome.APPLIED, result.Value.Results[0].Status);
        Assert.Equal(1L, harness.Cursor.LastAppliedSequence);

        // Verify newly upserted batch was flushed via SaveChanges BEFORE raw-SQL StockBalance lock,
        // and InventoryTxn was staged as DRAFT, flushed via SaveChanges, then transitioned to POSTED.
        Assert.Equal(
            new[] { "UpsertBatch", "SaveChanges", "LockStockBalances", "AddInventoryTxnDraft", "SaveChanges" },
            callSequence);
        Assert.NotNull(addedBatch);
        Assert.Equal(batchId, addedBatch!.BatchId);
        Assert.Equal(manufacturedOn, addedBatch.ManufacturedOn);
        Assert.Equal(expiresOn, addedBatch.ExpiresOn);

        // Verify deterministic ascending (LocationId, BatchId) lock ordering.
        Assert.NotNull(lockedKeys);
        Assert.Equal(new[] { (locA, batchId), (locB, batchId) }, lockedKeys);

        // Verify exact StockBalance projections and DRAFT -> POSTED transition.
        Assert.Equal(10m, balanceA.OnHandQtyBase);
        Assert.Equal(12.50m, balanceA.AverageUnitCost);
        Assert.Equal(7m, balanceB.OnHandQtyBase);
        Assert.Equal(InventoryTransactionStatus.DRAFT, statusAtAdd);
        Assert.NotNull(persistedTxn);
        Assert.Equal(InventoryTransactionStatus.POSTED, persistedTxn!.Status);
        Assert.Equal(txnId, persistedTxn.InventoryTxnId);
        Assert.Equal(Now.AddMinutes(-1), persistedTxn.PostedAt);

        // Verify exact replicated AUDIT_LOG fields preserved verbatim.
        Assert.NotNull(replicatedAudit);
        Assert.Equal(auditId, replicatedAudit!.AuditLogId);
        Assert.Equal(harness.UserId, replicatedAudit.ActorUserId);
        Assert.Equal(harness.EmployeeId, replicatedAudit.ActorEmployeeId);
        Assert.Equal("{\"transaction_no\":\"ADJ-20261201-0001\"}", replicatedAudit.AfterData);
        Assert.Equal(Now.AddMinutes(-1), replicatedAudit.CreatedAt);

        // Verify Cloud OUTBOX_EVENT emitted and SYNC_INBOX persisted as APPLIED/APPLIED.
        harness.OutboxService.Verify(
            o => o.EnqueueAsync("inventory.adjustment.posted", harness.BranchId, It.IsAny<object>(), "1.0", It.IsAny<CancellationToken>()),
            Times.Once);
        Assert.Single(harness.AddedInboxes);
        Assert.Equal(SyncProcessingStatus.APPLIED, harness.AddedInboxes[0].ProcessingStatus);
        Assert.Equal(SyncResultCode.APPLIED, harness.AddedInboxes[0].ResultCode);
    }

    [Fact]
    public async Task PushOperationsAsync_CompleteSalesOrder_PersistsExactOrderInvoicePaymentSaleIssueDeductsStockReplicatesAuditAndEmitsOutbox()
    {
        var harness = new SyncPushTestHarness();
        var (payload, batch, stockBalance, orderId, invoiceId, paymentId, saleIssueTxnId, auditId) =
            BuildCompleteSalesOrderPayload(harness);

        harness.SeedExistingBatches(batch);
        harness.StockBalanceRepo
            .Setup(r => r.GetOrCreateForUpdateBatchAsync(
                harness.OrganizationId,
                It.IsAny<IReadOnlyCollection<(Guid LocationId, Guid BatchId)>>(),
                It.IsAny<DateTimeOffset>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<(Guid LocationId, Guid BatchId), StockBalance>
            {
                [(stockBalance.LocationId, stockBalance.BatchId)] = stockBalance
            });

        SalesOrder? savedOrder = null;
        SalesInvoice? savedInvoice = null;
        SalesPayment? savedPayment = null;
        InventoryTxn? savedSaleIssue = null;
        InventoryTransactionStatus? saleIssueStatusAtAdd = null;
        AuditLog? savedAudit = null;

        harness.SalesFactRepo
            .Setup(r => r.AddSalesOrderAsync(It.IsAny<SalesOrder>(), It.IsAny<CancellationToken>()))
            .Callback<SalesOrder, CancellationToken>((o, _) => savedOrder = o)
            .Returns(Task.CompletedTask);
        harness.SalesFactRepo
            .Setup(r => r.AddSalesInvoiceAsync(It.IsAny<SalesInvoice>(), It.IsAny<CancellationToken>()))
            .Callback<SalesInvoice, CancellationToken>((inv, _) => savedInvoice = inv)
            .Returns(Task.CompletedTask);
        harness.SalesFactRepo
            .Setup(r => r.AddSalesPaymentAsync(It.IsAny<SalesPayment>(), It.IsAny<CancellationToken>()))
            .Callback<SalesPayment, CancellationToken>((pay, _) => savedPayment = pay)
            .Returns(Task.CompletedTask);
        harness.InventoryTxnRepo
            .Setup(r => r.AddAsync(It.IsAny<InventoryTxn>(), It.IsAny<CancellationToken>()))
            .Callback<InventoryTxn, CancellationToken>((txn, _) =>
            {
                savedSaleIssue = txn;
                saleIssueStatusAtAdd = txn.Status;
            })
            .Returns(Task.CompletedTask);
        harness.AuditLogRepo
            .Setup(r => r.AddAsync(It.IsAny<AuditLog>(), It.IsAny<CancellationToken>()))
            .Callback<AuditLog, CancellationToken>((audit, _) => savedAudit = audit)
            .Returns(Task.CompletedTask);

        var opItem = CreateOperationItem(Guid.NewGuid(), 1, SyncOperationType.COMPLETE_SALES_ORDER, payload);
        var result = await harness.PushService.ProcessBatchAsync(
            harness.EnrollmentToken,
            new SyncOperationBatchRequest(harness.OrganizationId, harness.BranchId, new[] { opItem }));

        Assert.True(result.IsSuccess);
        Assert.Equal(1L, result.Value!.HighestContiguousAppliedSequence);
        Assert.Equal(SyncDeliveryOutcome.APPLIED, result.Value.Results[0].Status);

        Assert.NotNull(savedOrder);
        Assert.Equal(orderId, savedOrder!.SalesOrderId);
        Assert.Equal(SalesOrderStatus.COMPLETED, savedOrder.OrderStatus);

        Assert.NotNull(savedInvoice);
        Assert.Equal(invoiceId, savedInvoice!.InvoiceId);
        Assert.Equal(SalesInvoiceStatus.ISSUED, savedInvoice.Status);
        Assert.Equal(SalesPaymentStatus.PAID, savedInvoice.PaymentStatus);
        Assert.Equal(228.00m, savedInvoice.GrandTotal);

        Assert.NotNull(savedPayment);
        Assert.Equal(paymentId, savedPayment!.PaymentId);
        Assert.Equal(22.00m, savedPayment.ChangeAmount);

        Assert.Equal(InventoryTransactionStatus.DRAFT, saleIssueStatusAtAdd);
        Assert.NotNull(savedSaleIssue);
        Assert.Equal(saleIssueTxnId, savedSaleIssue!.InventoryTxnId);
        Assert.Equal(InventoryTransactionStatus.POSTED, savedSaleIssue.Status);
        Assert.Equal(orderId, savedSaleIssue.SalesOrderId);

        // Initial stock 50m - issued 20m = 30m.
        Assert.Equal(30m, stockBalance.OnHandQtyBase);

        Assert.NotNull(savedAudit);
        Assert.Equal(auditId, savedAudit!.AuditLogId);

        harness.OutboxService.Verify(
            o => o.EnqueueAsync("sales.order.completed", harness.BranchId, It.IsAny<object>(), "1.0", It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task PushOperationsAsync_PostSalesReturn_WithCashRefund_LocksInvoiceUpdatesSettlementAddsReturnAndRefundAndRestoresStock()
    {
        var harness = new SyncPushTestHarness();
        var (payload, parentInvoice, batch, destBalance, _, auditId) =
            BuildPostSalesReturnPayload(harness, includeRefund: true, includeScrap: false);

        harness.SeedExistingBatches(batch);
        harness.SalesFactRepo
            .Setup(r => r.GetSalesInvoiceForUpdateAsync(harness.OrganizationId, harness.BranchId, parentInvoice.InvoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(parentInvoice);
        harness.StockBalanceRepo
            .Setup(r => r.GetOrCreateForUpdateBatchAsync(
                harness.OrganizationId,
                It.IsAny<IReadOnlyCollection<(Guid LocationId, Guid BatchId)>>(),
                It.IsAny<DateTimeOffset>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<(Guid LocationId, Guid BatchId), StockBalance>
            {
                [(destBalance.LocationId, destBalance.BatchId)] = destBalance
            });

        SalesReturn? savedReturn = null;
        SalesRefund? savedRefund = null;
        var savedTxns = new List<InventoryTxn>();
        AuditLog? savedAudit = null;

        harness.SalesFactRepo
            .Setup(r => r.AddSalesReturnAsync(It.IsAny<SalesReturn>(), It.IsAny<CancellationToken>()))
            .Callback<SalesReturn, CancellationToken>((sr, _) => savedReturn = sr)
            .Returns(Task.CompletedTask);
        harness.SalesFactRepo
            .Setup(r => r.AddSalesRefundAsync(It.IsAny<SalesRefund>(), It.IsAny<CancellationToken>()))
            .Callback<SalesRefund, CancellationToken>((rf, _) => savedRefund = rf)
            .Returns(Task.CompletedTask);
        harness.InventoryTxnRepo
            .Setup(r => r.AddAsync(It.IsAny<InventoryTxn>(), It.IsAny<CancellationToken>()))
            .Callback<InventoryTxn, CancellationToken>((txn, _) => savedTxns.Add(txn))
            .Returns(Task.CompletedTask);
        harness.AuditLogRepo
            .Setup(r => r.AddAsync(It.IsAny<AuditLog>(), It.IsAny<CancellationToken>()))
            .Callback<AuditLog, CancellationToken>((audit, _) => savedAudit = audit)
            .Returns(Task.CompletedTask);

        var opItem = CreateOperationItem(Guid.NewGuid(), 1, SyncOperationType.POST_SALES_RETURN, payload);
        var result = await harness.PushService.ProcessBatchAsync(
            harness.EnrollmentToken,
            new SyncOperationBatchRequest(harness.OrganizationId, harness.BranchId, new[] { opItem }));

        Assert.True(result.IsSuccess);
        Assert.Equal(SyncDeliveryOutcome.APPLIED, result.Value!.Results[0].Status);
        Assert.NotNull(savedReturn);
        Assert.Equal(SalesReturnStatus.POSTED, savedReturn!.Status);
        Assert.NotNull(savedRefund);
        Assert.Equal(114.00m, savedRefund!.Amount);

        // Invoice settlement projection updated via ApplyRefund (114 / 228 -> PARTIALLY_REFUNDED).
        Assert.Equal(114.00m, parentInvoice.RefundedAmount);
        Assert.Equal(SalesPaymentStatus.PARTIALLY_REFUNDED, parentInvoice.PaymentStatus);

        Assert.Single(savedTxns);
        Assert.Equal(InventoryTransactionType.SALES_RETURN_IN, savedTxns[0].TransactionType);
        Assert.Equal(InventoryTransactionStatus.POSTED, savedTxns[0].Status);
        Assert.Equal(15m, destBalance.OnHandQtyBase); // 5 initial + 10 returned

        Assert.NotNull(savedAudit);
        Assert.Equal(auditId, savedAudit!.AuditLogId);

        harness.OutboxService.Verify(
            o => o.EnqueueAsync("sales.return.posted", harness.BranchId, It.IsAny<object>(), "1.0", It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task PushOperationsAsync_PostSalesReturn_NonRefundReturn_LeavesInvoiceUnchangedAndSkipsSalesRefund()
    {
        var harness = new SyncPushTestHarness();
        var (payload, parentInvoice, batch, destBalance, _, _) =
            BuildPostSalesReturnPayload(harness, includeRefund: false, includeScrap: false);

        harness.SeedExistingBatches(batch);
        harness.SalesFactRepo
            .Setup(r => r.GetSalesInvoiceForUpdateAsync(harness.OrganizationId, harness.BranchId, parentInvoice.InvoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(parentInvoice);
        harness.StockBalanceRepo
            .Setup(r => r.GetOrCreateForUpdateBatchAsync(
                harness.OrganizationId,
                It.IsAny<IReadOnlyCollection<(Guid LocationId, Guid BatchId)>>(),
                It.IsAny<DateTimeOffset>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<(Guid LocationId, Guid BatchId), StockBalance>
            {
                [(destBalance.LocationId, destBalance.BatchId)] = destBalance
            });

        var opItem = CreateOperationItem(Guid.NewGuid(), 1, SyncOperationType.POST_SALES_RETURN, payload);
        var result = await harness.PushService.ProcessBatchAsync(
            harness.EnrollmentToken,
            new SyncOperationBatchRequest(harness.OrganizationId, harness.BranchId, new[] { opItem }));

        Assert.True(result.IsSuccess);
        Assert.Equal(SyncDeliveryOutcome.APPLIED, result.Value!.Results[0].Status);
        Assert.Equal(0m, parentInvoice.RefundedAmount);
        Assert.Equal(SalesPaymentStatus.PAID, parentInvoice.PaymentStatus);
        harness.SalesFactRepo.Verify(r => r.AddSalesRefundAsync(It.IsAny<SalesRefund>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task PushOperationsAsync_PostSalesReturn_WithScrapDisposition_AcquiresSingleCombinedLockAndAppliesReturnInBeforeScrapOut()
    {
        var harness = new SyncPushTestHarness();
        var (payload, parentInvoice, batch, restockBalance, scrapBalance, _) =
            BuildPostSalesReturnPayload(harness, includeRefund: true, includeScrap: true);

        // Scrap location starts at 0 on-hand: if SCRAP_OUT ran before SALES_RETURN_IN, ApplyOutgoingStock would throw InsufficientStockException!
        Assert.Equal(0m, scrapBalance!.OnHandQtyBase);

        harness.SeedExistingBatches(batch);
        harness.SalesFactRepo
            .Setup(r => r.GetSalesInvoiceForUpdateAsync(harness.OrganizationId, harness.BranchId, parentInvoice.InvoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(parentInvoice);

        var lockCallCount = 0;
        IReadOnlyCollection<(Guid LocationId, Guid BatchId)>? lockedKeys = null;
        harness.StockBalanceRepo
            .Setup(r => r.GetOrCreateForUpdateBatchAsync(
                harness.OrganizationId,
                It.IsAny<IReadOnlyCollection<(Guid LocationId, Guid BatchId)>>(),
                It.IsAny<DateTimeOffset>(),
                It.IsAny<CancellationToken>()))
            .Callback<Guid, IReadOnlyCollection<(Guid LocationId, Guid BatchId)>, DateTimeOffset, CancellationToken>((_, keys, _, _) =>
            {
                lockCallCount++;
                lockedKeys = keys.ToArray();
            })
            .ReturnsAsync(new Dictionary<(Guid LocationId, Guid BatchId), StockBalance>
            {
                [(restockBalance.LocationId, restockBalance.BatchId)] = restockBalance,
                [(scrapBalance.LocationId, scrapBalance.BatchId)] = scrapBalance
            });

        var addedTxns = new List<InventoryTxn>();
        harness.InventoryTxnRepo
            .Setup(r => r.AddAsync(It.IsAny<InventoryTxn>(), It.IsAny<CancellationToken>()))
            .Callback<InventoryTxn, CancellationToken>((txn, _) => addedTxns.Add(txn))
            .Returns(Task.CompletedTask);

        var opItem = CreateOperationItem(Guid.NewGuid(), 1, SyncOperationType.POST_SALES_RETURN, payload);
        var result = await harness.PushService.ProcessBatchAsync(
            harness.EnrollmentToken,
            new SyncOperationBatchRequest(harness.OrganizationId, harness.BranchId, new[] { opItem }));

        Assert.True(result.IsSuccess);
        Assert.Equal(SyncDeliveryOutcome.APPLIED, result.Value!.Results[0].Status);
        Assert.Equal(1, lockCallCount);
        Assert.Equal(2, lockedKeys!.Count);
        Assert.Equal(2, addedTxns.Count);
        Assert.Contains(addedTxns, t => t.TransactionType == InventoryTransactionType.SALES_RETURN_IN && t.Status == InventoryTransactionStatus.POSTED);
        Assert.Contains(addedTxns, t => t.TransactionType == InventoryTransactionType.SCRAP_OUT && t.Status == InventoryTransactionStatus.POSTED);

        // Scrap location went 0 -> +4 (SALES_RETURN_IN) -> -4 (SCRAP_OUT) == 0 without InsufficientStockException.
        Assert.Equal(0m, scrapBalance.OnHandQtyBase);
        Assert.Equal(11m, restockBalance.OnHandQtyBase); // 5 initial + 6 restocked
    }

    // =========================================================================
    // 4. AH-10 Shared Applier: Operation Type Inference (expectedOperationType == null)
    // =========================================================================

    [Fact]
    public async Task SyncOperationApplier_WhenExpectedOperationTypeIsNull_InfersAllThreeStage2OperationTypes()
    {
        // 1. POST_INVENTORY_ADJUSTMENT
        var adjHarness = new SyncPushTestHarness();
        var adjPayload = BuildSimpleAdjustmentPayload(adjHarness, "ADJ-INFER-1");
        adjHarness.ConfigureAdjustmentSuccess(adjPayload);
        var adjJson = SyncCanonicalJson.SerializeToCanonicalJson(adjPayload);
        var adjHash = SyncCanonicalJson.ComputeSha256HexFromCanonicalJson(adjJson);

        var adjResult = await adjHarness.Applier.ApplyExactFactAsync(
            adjHarness.OrganizationId, adjHarness.BranchId, Guid.NewGuid(),
            SyncPayloadVersions.SupportedPayloadVersion, adjHash, adjJson, expectedOperationType: null);
        Assert.True(adjResult.IsApplied);
        Assert.Equal(SyncOperationType.POST_INVENTORY_ADJUSTMENT, adjResult.ResolvedOperationType);

        // 2. COMPLETE_SALES_ORDER
        var salesHarness = new SyncPushTestHarness();
        var (salesPayload, salesBatch, salesBalance, _, _, _, _, _) = BuildCompleteSalesOrderPayload(salesHarness);
        salesHarness.SeedExistingBatches(salesBatch);
        salesHarness.StockBalanceRepo
            .Setup(r => r.GetOrCreateForUpdateBatchAsync(
                salesHarness.OrganizationId,
                It.IsAny<IReadOnlyCollection<(Guid LocationId, Guid BatchId)>>(),
                It.IsAny<DateTimeOffset>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<(Guid LocationId, Guid BatchId), StockBalance>
            {
                [(salesBalance.LocationId, salesBalance.BatchId)] = salesBalance
            });
        var salesJson = SyncCanonicalJson.SerializeToCanonicalJson(salesPayload);
        var salesHash = SyncCanonicalJson.ComputeSha256HexFromCanonicalJson(salesJson);

        var salesResult = await salesHarness.Applier.ApplyExactFactAsync(
            salesHarness.OrganizationId, salesHarness.BranchId, Guid.NewGuid(),
            SyncPayloadVersions.SupportedPayloadVersion, salesHash, salesJson, expectedOperationType: null);
        Assert.True(salesResult.IsApplied);
        Assert.Equal(SyncOperationType.COMPLETE_SALES_ORDER, salesResult.ResolvedOperationType);

        // 3. POST_SALES_RETURN
        var returnHarness = new SyncPushTestHarness();
        var (returnPayload, parentInvoice, returnBatch, returnBalance, _, _) =
            BuildPostSalesReturnPayload(returnHarness, includeRefund: true, includeScrap: false);
        returnHarness.SeedExistingBatches(returnBatch);
        returnHarness.SalesFactRepo
            .Setup(r => r.GetSalesInvoiceForUpdateAsync(returnHarness.OrganizationId, returnHarness.BranchId, parentInvoice.InvoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(parentInvoice);
        returnHarness.StockBalanceRepo
            .Setup(r => r.GetOrCreateForUpdateBatchAsync(
                returnHarness.OrganizationId,
                It.IsAny<IReadOnlyCollection<(Guid LocationId, Guid BatchId)>>(),
                It.IsAny<DateTimeOffset>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<(Guid LocationId, Guid BatchId), StockBalance>
            {
                [(returnBalance.LocationId, returnBalance.BatchId)] = returnBalance
            });
        var returnJson = SyncCanonicalJson.SerializeToCanonicalJson(returnPayload);
        var returnHash = SyncCanonicalJson.ComputeSha256HexFromCanonicalJson(returnJson);

        var returnResult = await returnHarness.Applier.ApplyExactFactAsync(
            returnHarness.OrganizationId, returnHarness.BranchId, Guid.NewGuid(),
            SyncPayloadVersions.SupportedPayloadVersion, returnHash, returnJson, expectedOperationType: null);
        Assert.True(returnResult.IsApplied);
        Assert.Equal(SyncOperationType.POST_SALES_RETURN, returnResult.ResolvedOperationType);
    }

    [Fact]
    public async Task SyncOperationApplier_TamperedInvoiceGrandTotal_ReturnsFactParityMismatchConflict()
    {
        var harness = new SyncPushTestHarness();
        var (validPayload, batch, stockBalance, _, _, _, _, _) = BuildCompleteSalesOrderPayload(harness);

        // Tamper GrandTotal from 228.00m to 999.00m and recompute a valid SHA-256 hash.
        var tamperedPayload = validPayload with
        {
            SalesInvoice = validPayload.SalesInvoice with { GrandTotal = 999.00m, PaidAmount = 999.00m },
            SalesPayment = validPayload.SalesPayment with { AmountDue = 999.00m, CashTenderedAmount = 1000.00m, ChangeAmount = 1.00m }
        };

        harness.SeedExistingBatches(batch);
        harness.StockBalanceRepo
            .Setup(r => r.GetOrCreateForUpdateBatchAsync(
                harness.OrganizationId,
                It.IsAny<IReadOnlyCollection<(Guid LocationId, Guid BatchId)>>(),
                It.IsAny<DateTimeOffset>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<(Guid LocationId, Guid BatchId), StockBalance>
            {
                [(stockBalance.LocationId, stockBalance.BatchId)] = stockBalance
            });

        var canonicalJson = SyncCanonicalJson.SerializeToCanonicalJson(tamperedPayload);
        var hash = SyncCanonicalJson.ComputeSha256HexFromCanonicalJson(canonicalJson);

        var applyResult = await harness.Applier.ApplyExactFactAsync(
            harness.OrganizationId,
            harness.BranchId,
            Guid.NewGuid(),
            SyncPayloadVersions.SupportedPayloadVersion,
            hash,
            canonicalJson,
            SyncOperationType.COMPLETE_SALES_ORDER);

        Assert.False(applyResult.IsApplied);
        Assert.Equal("FACT_PARITY_MISMATCH", applyResult.ConflictCode);
        harness.SalesFactRepo.Verify(r => r.AddSalesInvoiceAsync(It.IsAny<SalesInvoice>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // =========================================================================
    // 5. Deduplication, Idempotency Mismatch, Sequence Gap & Queue Head Blocking
    // =========================================================================

    [Fact]
    public async Task PushOperationsAsync_DuplicateAppliedOperation_ReturnsAlreadyAppliedAndContinuesBatch()
    {
        var harness = new SyncPushTestHarness();
        harness.Cursor.AdvanceAppliedSequence(1);

        var dupOpId = Guid.NewGuid();
        var dupPayload = BuildSimpleAdjustmentPayload(harness, "ADJ-DUP-1");
        var dupCanonical = SyncCanonicalJson.SerializeToCanonicalJson(dupPayload);
        var dupHash = SyncCanonicalJson.ComputeSha256HexFromCanonicalJson(dupCanonical);
        var existingApplied = SyncInbox.CreateReceived(dupOpId, harness.OrganizationId, harness.BranchId, 1, 1, dupHash, dupCanonical, Now.AddMinutes(-5));
        existingApplied.MarkApplied();
        harness.SeedInbox(existingApplied);

        var nextPayload = BuildSimpleAdjustmentPayload(harness, "ADJ-SEQ-2");
        harness.ConfigureAdjustmentSuccess(nextPayload);

        var op1 = CreateOperationItem(dupOpId, 1, SyncOperationType.POST_INVENTORY_ADJUSTMENT, dupPayload);
        var op2 = CreateOperationItem(Guid.NewGuid(), 2, SyncOperationType.POST_INVENTORY_ADJUSTMENT, nextPayload);

        var result = await harness.PushService.ProcessBatchAsync(
            harness.EnrollmentToken,
            new SyncOperationBatchRequest(harness.OrganizationId, harness.BranchId, new[] { op1, op2 }));

        Assert.True(result.IsSuccess);
        Assert.Equal(2L, result.Value!.HighestContiguousAppliedSequence);
        Assert.Equal(2, result.Value.Results.Count);
        Assert.Equal(SyncDeliveryOutcome.ALREADY_APPLIED, result.Value.Results[0].Status);
        Assert.Equal(SyncDeliveryOutcome.APPLIED, result.Value.Results[1].Status);
        Assert.Equal(2L, harness.Cursor.LastAppliedSequence);
    }

    [Fact]
    public async Task PushOperationsAsync_DuplicateConflictOperation_ReturnsConflictPreservingImmutableResultCodeAndHaltsBatch()
    {
        var harness = new SyncPushTestHarness();
        var conflictOpId = Guid.NewGuid();
        var payload = BuildSimpleAdjustmentPayload(harness, "ADJ-CONFLICT-1");
        var canonical = SyncCanonicalJson.SerializeToCanonicalJson(payload);
        var hash = SyncCanonicalJson.ComputeSha256HexFromCanonicalJson(canonical);

        var existingConflict = SyncInbox.CreateReceived(conflictOpId, harness.OrganizationId, harness.BranchId, 1, 1, hash, canonical, Now.AddMinutes(-5));
        existingConflict.MarkConflict();
        harness.SeedInbox(existingConflict);

        var op1 = CreateOperationItem(conflictOpId, 1, SyncOperationType.POST_INVENTORY_ADJUSTMENT, payload);
        var op2 = CreateOperationItem(Guid.NewGuid(), 2, SyncOperationType.POST_INVENTORY_ADJUSTMENT, BuildSimpleAdjustmentPayload(harness, "ADJ-SEQ-2"));

        var result = await harness.PushService.ProcessBatchAsync(
            harness.EnrollmentToken,
            new SyncOperationBatchRequest(harness.OrganizationId, harness.BranchId, new[] { op1, op2 }));

        Assert.True(result.IsSuccess);
        Assert.Equal(0L, result.Value!.HighestContiguousAppliedSequence);
        Assert.Single(result.Value.Results);
        Assert.Equal(SyncDeliveryOutcome.CONFLICT, result.Value.Results[0].Status);
        Assert.Equal(1L, result.Value.Results[0].ExpectedNextSequence);
        Assert.Equal(SyncResultCode.CONFLICT, existingConflict.ResultCode);
        Assert.Empty(harness.AddedInboxes);
    }

    [Fact]
    public async Task PushOperationsAsync_DuplicateFailedOperation_ReturnsFailedAndHaltsBatch()
    {
        var harness = new SyncPushTestHarness();
        var failedOpId = Guid.NewGuid();
        var payload = BuildSimpleAdjustmentPayload(harness, "ADJ-FAILED-1");
        var canonical = SyncCanonicalJson.SerializeToCanonicalJson(payload);
        var hash = SyncCanonicalJson.ComputeSha256HexFromCanonicalJson(canonical);

        var existingFailed = SyncInbox.CreateReceived(failedOpId, harness.OrganizationId, harness.BranchId, 1, 1, hash, canonical, Now.AddMinutes(-5));
        existingFailed.MarkFailed();
        harness.SeedInbox(existingFailed);

        var op1 = CreateOperationItem(failedOpId, 1, SyncOperationType.POST_INVENTORY_ADJUSTMENT, payload);
        var op2 = CreateOperationItem(Guid.NewGuid(), 2, SyncOperationType.POST_INVENTORY_ADJUSTMENT, BuildSimpleAdjustmentPayload(harness, "ADJ-SEQ-2"));

        var result = await harness.PushService.ProcessBatchAsync(
            harness.EnrollmentToken,
            new SyncOperationBatchRequest(harness.OrganizationId, harness.BranchId, new[] { op1, op2 }));

        Assert.True(result.IsSuccess);
        Assert.Single(result.Value!.Results);
        Assert.Equal(SyncDeliveryOutcome.FAILED, result.Value.Results[0].Status);
        Assert.Equal(1L, result.Value.Results[0].ExpectedNextSequence);
        Assert.Empty(harness.AddedInboxes);
    }

    [Fact]
    public async Task PushOperationsAsync_DifferentOperationIdAtExpectedSequenceWithExistingFailedInboxRow_AuditsAndReturnsIdempotencyMismatch()
    {
        var harness = new SyncPushTestHarness();
        var originalOpId = Guid.NewGuid();
        var origPayload = BuildSimpleAdjustmentPayload(harness, "ADJ-EXIST-FAILED-1");
        var origCanonical = SyncCanonicalJson.SerializeToCanonicalJson(origPayload);
        var origHash = SyncCanonicalJson.ComputeSha256HexFromCanonicalJson(origCanonical);

        var existingFailed = SyncInbox.CreateReceived(originalOpId, harness.OrganizationId, harness.BranchId, 1, 1, origHash, origCanonical, Now.AddMinutes(-5));
        existingFailed.MarkFailed();
        harness.SeedInbox(existingFailed);

        var competingOp = CreateOperationItem(Guid.NewGuid(), 1, SyncOperationType.POST_INVENTORY_ADJUSTMENT, BuildSimpleAdjustmentPayload(harness, "ADJ-COMPETE-1"));

        var result = await harness.PushService.ProcessBatchAsync(
            harness.EnrollmentToken,
            new SyncOperationBatchRequest(harness.OrganizationId, harness.BranchId, new[] { competingOp }));

        Assert.True(result.IsSuccess);
        Assert.Equal(SyncDeliveryOutcome.CONFLICT, result.Value!.Results[0].Status);
        Assert.Equal("IDEMPOTENCY_MISMATCH", result.Value.Results[0].ConflictCode);
        Assert.Equal(1L, result.Value.Results[0].ExpectedNextSequence);
        Assert.Empty(harness.AddedInboxes);
        harness.AuditLogger.Verify(
            a => a.LogAsync("SYNC_OPERATION_CONFLICT", "integration", "SYNC_INBOX", competingOp.OperationId, null, It.IsAny<object>(), harness.BranchId, AuditActorType.SYSTEM, null, It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task PushOperationsAsync_SameOperationIdWithDifferentPayloadHash_AuditsAndReturnsIdempotencyMismatchWithoutModifyingInboxOrCursor()
    {
        var harness = new SyncPushTestHarness();
        harness.Cursor.AdvanceAppliedSequence(1);

        var opId = Guid.NewGuid();
        var originalPayload = BuildSimpleAdjustmentPayload(harness, "ADJ-ORIG-1");
        var originalCanonical = SyncCanonicalJson.SerializeToCanonicalJson(originalPayload);
        var originalHash = SyncCanonicalJson.ComputeSha256HexFromCanonicalJson(originalCanonical);
        var existingApplied = SyncInbox.CreateReceived(opId, harness.OrganizationId, harness.BranchId, 1, 1, originalHash, originalCanonical, Now.AddMinutes(-5));
        existingApplied.MarkApplied();
        harness.SeedInbox(existingApplied);

        var mutatedPayload = BuildSimpleAdjustmentPayload(harness, "ADJ-MUTATED-1");
        var op1 = CreateOperationItem(opId, 1, SyncOperationType.POST_INVENTORY_ADJUSTMENT, mutatedPayload);
        var op2 = CreateOperationItem(Guid.NewGuid(), 2, SyncOperationType.POST_INVENTORY_ADJUSTMENT, BuildSimpleAdjustmentPayload(harness, "ADJ-SEQ-2"));

        var result = await harness.PushService.ProcessBatchAsync(
            harness.EnrollmentToken,
            new SyncOperationBatchRequest(harness.OrganizationId, harness.BranchId, new[] { op1, op2 }));

        Assert.True(result.IsSuccess);
        Assert.Single(result.Value!.Results);
        Assert.Equal(SyncDeliveryOutcome.CONFLICT, result.Value.Results[0].Status);
        Assert.Equal("IDEMPOTENCY_MISMATCH", result.Value.Results[0].ConflictCode);
        Assert.Equal(2L, result.Value.Results[0].ExpectedNextSequence);
        Assert.Equal(1L, harness.Cursor.LastAppliedSequence);
        Assert.Empty(harness.AddedInboxes);
        harness.AuditLogger.Verify(
            a => a.LogAsync("SYNC_OPERATION_CONFLICT", "integration", "SYNC_INBOX", opId, null, It.IsAny<object>(), harness.BranchId, AuditActorType.SYSTEM, null, It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task PushOperationsAsync_DifferentOperationIdForAlreadyAppliedSequence_AuditsAndReturnsIdempotencyMismatch()
    {
        var harness = new SyncPushTestHarness();
        harness.Cursor.AdvanceAppliedSequence(1);
        harness.Cursor.AdvanceAppliedSequence(2);

        var spoofedOpId = Guid.NewGuid();
        var payload = BuildSimpleAdjustmentPayload(harness, "ADJ-SPOOF-SEQ-2");
        var op = CreateOperationItem(spoofedOpId, 2, SyncOperationType.POST_INVENTORY_ADJUSTMENT, payload);

        var result = await harness.PushService.ProcessBatchAsync(
            harness.EnrollmentToken,
            new SyncOperationBatchRequest(harness.OrganizationId, harness.BranchId, new[] { op }));

        Assert.True(result.IsSuccess);
        Assert.Equal(2L, result.Value!.HighestContiguousAppliedSequence);
        Assert.Equal(SyncDeliveryOutcome.CONFLICT, result.Value.Results[0].Status);
        Assert.Equal("IDEMPOTENCY_MISMATCH", result.Value.Results[0].ConflictCode);
        Assert.Equal(3L, result.Value.Results[0].ExpectedNextSequence);
        Assert.Empty(harness.AddedInboxes);
        harness.AuditLogger.Verify(
            a => a.LogAsync("SYNC_OPERATION_CONFLICT", "integration", "SYNC_INBOX", spoofedOpId, null, It.IsAny<object>(), harness.BranchId, AuditActorType.SYSTEM, null, It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task PushOperationsAsync_SequenceGap_DoesNotPersistInboxOrAdvanceCursorAndHaltsBatch()
    {
        var harness = new SyncPushTestHarness();
        harness.Cursor.AdvanceAppliedSequence(1);

        var opGap = CreateOperationItem(Guid.NewGuid(), 3, SyncOperationType.POST_INVENTORY_ADJUSTMENT, BuildSimpleAdjustmentPayload(harness, "ADJ-GAP-3"));
        var opLater = CreateOperationItem(Guid.NewGuid(), 4, SyncOperationType.POST_INVENTORY_ADJUSTMENT, BuildSimpleAdjustmentPayload(harness, "ADJ-GAP-4"));

        var result = await harness.PushService.ProcessBatchAsync(
            harness.EnrollmentToken,
            new SyncOperationBatchRequest(harness.OrganizationId, harness.BranchId, new[] { opGap, opLater }));

        Assert.True(result.IsSuccess);
        Assert.Equal(1L, result.Value!.HighestContiguousAppliedSequence);
        Assert.Single(result.Value.Results);
        Assert.Equal(SyncDeliveryOutcome.CONFLICT, result.Value.Results[0].Status);
        Assert.Equal("SYNC_SEQUENCE_GAP", result.Value.Results[0].ConflictCode);
        Assert.Equal(2L, result.Value.Results[0].ExpectedNextSequence);
        Assert.Equal(1L, harness.Cursor.LastAppliedSequence);
        Assert.Empty(harness.AddedInboxes);
    }

    [Fact]
    public async Task PushOperationsAsync_QueueHeadBlockedByAnotherConflictOperation_ReturnsQueueHeadBlockedAndHaltsBatch()
    {
        var harness = new SyncPushTestHarness();
        var blockingOpId = Guid.NewGuid();
        var blockingPayload = BuildSimpleAdjustmentPayload(harness, "ADJ-BLOCKING-1");
        var blockingCanonical = SyncCanonicalJson.SerializeToCanonicalJson(blockingPayload);
        var blockingHash = SyncCanonicalJson.ComputeSha256HexFromCanonicalJson(blockingCanonical);

        var headConflict = SyncInbox.CreateReceived(blockingOpId, harness.OrganizationId, harness.BranchId, 1, 1, blockingHash, blockingCanonical, Now.AddMinutes(-10));
        headConflict.MarkConflict();
        harness.SeedInbox(headConflict);

        var competingOp = CreateOperationItem(Guid.NewGuid(), 1, SyncOperationType.POST_INVENTORY_ADJUSTMENT, BuildSimpleAdjustmentPayload(harness, "ADJ-COMPETING-1"));

        var result = await harness.PushService.ProcessBatchAsync(
            harness.EnrollmentToken,
            new SyncOperationBatchRequest(harness.OrganizationId, harness.BranchId, new[] { competingOp }));

        Assert.True(result.IsSuccess);
        Assert.Equal(0L, result.Value!.HighestContiguousAppliedSequence);
        Assert.Equal(SyncDeliveryOutcome.CONFLICT, result.Value.Results[0].Status);
        Assert.Equal("QUEUE_HEAD_BLOCKED", result.Value.Results[0].ConflictCode);
        Assert.Equal(1L, result.Value.Results[0].ExpectedNextSequence);
        Assert.Empty(harness.AddedInboxes);
    }

    [Fact]
    public async Task PushOperationsAsync_RawPayloadHashMismatch_PersistsConflictInboxAndAuditWithoutAdvancingCursor()
    {
        var harness = new SyncPushTestHarness();
        var payload = BuildSimpleAdjustmentPayload(harness, "ADJ-BAD-HASH");
        var jsonElement = JsonSerializer.SerializeToElement(payload, SyncCanonicalJson.SerializerOptions);
        var bogusHash = new string('a', 64);

        var op = new SyncOperationItemRequest(
            Guid.NewGuid(), 1, SyncOperationType.POST_INVENTORY_ADJUSTMENT, 1, bogusHash, jsonElement, Now);

        var result = await harness.PushService.ProcessBatchAsync(
            harness.EnrollmentToken,
            new SyncOperationBatchRequest(harness.OrganizationId, harness.BranchId, new[] { op }));

        Assert.True(result.IsSuccess);
        Assert.Equal(0L, result.Value!.HighestContiguousAppliedSequence);
        Assert.Equal(SyncDeliveryOutcome.CONFLICT, result.Value.Results[0].Status);
        Assert.Equal("IDEMPOTENCY_MISMATCH", result.Value.Results[0].ConflictCode);
        Assert.Equal(0L, harness.Cursor.LastAppliedSequence);
        Assert.Single(harness.AddedInboxes);
        Assert.Equal(SyncProcessingStatus.CONFLICT, harness.AddedInboxes[0].ProcessingStatus);
        Assert.Equal(SyncResultCode.CONFLICT, harness.AddedInboxes[0].ResultCode);
        harness.AuditLogger.Verify(
            a => a.LogAsync("SYNC_OPERATION_CONFLICT", "integration", "SYNC_INBOX", op.OperationId, null, It.IsAny<object>(), harness.BranchId, AuditActorType.SYSTEM, null, It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task PushOperationsAsync_ExtraUnknownPropertyPassingRawHash_FailsTypedCanonicalHashParityCheck()
    {
        var harness = new SyncPushTestHarness();
        var payload = BuildSimpleAdjustmentPayload(harness, "ADJ-EXTRA-PROP");
        var validJson = SyncCanonicalJson.SerializeToCanonicalJson(payload);

        // Inject an unknown extra root field and compute the raw hash over the tampered JSON so raw hash matches
        // while deserialized typed re-canonicalization drops the extra field and produces a different SHA-256!
        var tamperedJson = validJson.Insert(1, "\"injected_unknown_field\":\"tampered\",");
        using var doc = JsonDocument.Parse(tamperedJson);
        var rawTamperedHash = SyncCanonicalJson.ComputeSha256Hex(doc.RootElement);

        var op = new SyncOperationItemRequest(
            Guid.NewGuid(), 1, SyncOperationType.POST_INVENTORY_ADJUSTMENT, 1, rawTamperedHash, doc.RootElement.Clone(), Now);

        var result = await harness.PushService.ProcessBatchAsync(
            harness.EnrollmentToken,
            new SyncOperationBatchRequest(harness.OrganizationId, harness.BranchId, new[] { op }));

        Assert.True(result.IsSuccess);
        Assert.Equal(SyncDeliveryOutcome.CONFLICT, result.Value!.Results[0].Status);
        Assert.Equal("IDEMPOTENCY_MISMATCH", result.Value.Results[0].ConflictCode);
        Assert.Single(harness.AddedInboxes);
        Assert.Equal(SyncProcessingStatus.CONFLICT, harness.AddedInboxes[0].ProcessingStatus);
        Assert.Equal(0L, harness.Cursor.LastAppliedSequence);
    }

    [Fact]
    public async Task PushOperationsAsync_UnsupportedPayloadVersionAndStage3OperationTypes_RecordConflictInboxWithoutAdvancingCursor()
    {
        // Unsupported PayloadVersion = 2
        var harnessV2 = new SyncPushTestHarness();
        var payloadV2 = BuildSimpleAdjustmentPayload(harnessV2, "ADJ-V2");
        var canonicalV2 = SyncCanonicalJson.SerializeToCanonicalJson(payloadV2);
        var hashV2 = SyncCanonicalJson.ComputeSha256HexFromCanonicalJson(canonicalV2);
        using var docV2 = JsonDocument.Parse(canonicalV2);
        var opV2 = new SyncOperationItemRequest(
            Guid.NewGuid(), 1, SyncOperationType.POST_INVENTORY_ADJUSTMENT, PayloadVersion: 2, hashV2, docV2.RootElement.Clone(), Now);

        var resV2 = await harnessV2.PushService.ProcessBatchAsync(
            harnessV2.EnrollmentToken,
            new SyncOperationBatchRequest(harnessV2.OrganizationId, harnessV2.BranchId, new[] { opV2 }));

        Assert.True(resV2.IsSuccess);
        Assert.Equal(SyncDeliveryOutcome.CONFLICT, resV2.Value!.Results[0].Status);
        Assert.Equal("UNSUPPORTED_PAYLOAD_VERSION", resV2.Value.Results[0].ConflictCode);
        Assert.Single(harnessV2.AddedInboxes);
        Assert.Equal(SyncResultCode.CONFLICT, harnessV2.AddedInboxes[0].ResultCode);
        Assert.Equal(0L, harnessV2.Cursor.LastAppliedSequence);

        // Unsupported Stage 3 OperationType
        foreach (var stage3Type in new[]
        {
            SyncOperationType.RECEIVE_PURCHASE_ORDER,
            SyncOperationType.CANCEL_REMAINING_PURCHASE_ORDER,
            SyncOperationType.POST_VENDOR_RETURN
        })
        {
            var harnessS3 = new SyncPushTestHarness();
            using var s3Doc = JsonDocument.Parse("{\"purchase_order_id\":\"11111111-1111-1111-1111-111111111111\"}");
            var s3Hash = SyncCanonicalJson.ComputeSha256Hex(s3Doc.RootElement);
            var opS3 = new SyncOperationItemRequest(Guid.NewGuid(), 1, stage3Type, 1, s3Hash, s3Doc.RootElement.Clone(), Now);

            var resS3 = await harnessS3.PushService.ProcessBatchAsync(
                harnessS3.EnrollmentToken,
                new SyncOperationBatchRequest(harnessS3.OrganizationId, harnessS3.BranchId, new[] { opS3 }));

            Assert.True(resS3.IsSuccess);
            Assert.Equal(SyncDeliveryOutcome.CONFLICT, resS3.Value!.Results[0].Status);
            Assert.Equal("UNSUPPORTED_OPERATION_TYPE", resS3.Value.Results[0].ConflictCode);
            Assert.Single(harnessS3.AddedInboxes);
            Assert.Equal(SyncProcessingStatus.CONFLICT, harnessS3.AddedInboxes[0].ProcessingStatus);
            Assert.Equal(0L, harnessS3.Cursor.LastAppliedSequence);
        }
    }

    [Fact]
    public async Task PushOperationsAsync_BatchAttributeConflict_RollsBackAndRecordsConflictInboxPerSection893()
    {
        var harness = new SyncPushTestHarness();
        var payload = BuildSimpleAdjustmentPayload(harness, "ADJ-BATCH-CONFLICT");
        var line = payload.InventoryTxn.Lines[0];

        // Existing Cloud batch has same deterministic BatchId (same org, product, batch_number, expires_on)
        // but a DIFFERENT ManufacturedOn date!
        var existingCloudBatch = InventoryBatch.CreateDatedBatch(
            harness.OrganizationId,
            line.ProductId,
            line.BatchNumber,
            line.ExpiresOn!.Value,
            manufacturedOn: line.ManufacturedOn!.Value.AddDays(-30),
            now: Now.AddMonths(-1));

        harness.SeedExistingBatches(existingCloudBatch);

        var op = CreateOperationItem(Guid.NewGuid(), 1, SyncOperationType.POST_INVENTORY_ADJUSTMENT, payload);
        var result = await harness.PushService.ProcessBatchAsync(
            harness.EnrollmentToken,
            new SyncOperationBatchRequest(harness.OrganizationId, harness.BranchId, new[] { op }));

        Assert.True(result.IsSuccess);
        Assert.Equal(SyncDeliveryOutcome.CONFLICT, result.Value!.Results[0].Status);
        Assert.Equal("BATCH_ATTRIBUTE_CONFLICT", result.Value.Results[0].ConflictCode);
        Assert.Equal(0L, harness.Cursor.LastAppliedSequence);
        Assert.Single(harness.AddedInboxes);
        Assert.Equal(SyncProcessingStatus.CONFLICT, harness.AddedInboxes[0].ProcessingStatus);
        Assert.Equal(SyncResultCode.CONFLICT, harness.AddedInboxes[0].ResultCode);
        harness.UnitOfWork.Verify(u => u.RollbackTransactionAsync(CancellationToken.None), Times.Once);
    }

    // =========================================================================
    // 6. Deterministic SQLSTATE 23503 vs Transient 40P01 & Partial Batch Isolation
    // =========================================================================

    [Fact]
    public async Task PushOperationsAsync_DeterministicForeignKey23503_RollsBackBusinessRowsRecordsRecoveryConflictAndIsolatesEarlierCommittedOperation()
    {
        var harness = new SyncPushTestHarness();
        var op1Payload = BuildSimpleAdjustmentPayload(harness, "ADJ-OK-1");
        var op2Payload = BuildSimpleAdjustmentPayload(harness, "ADJ-FK-FAIL-2");
        var op3Payload = BuildSimpleAdjustmentPayload(harness, "ADJ-NEVER-RUN-3");

        harness.ConfigureAdjustmentSuccess(op1Payload);
        harness.ConfigureAdjustmentSuccess(op2Payload);

        // Fail CommitTransactionAsync on op2 (2nd commit attempt) with PostgreSQL SQLSTATE 23503 (foreign_key_violation),
        // then allow recovery transaction's commit (3rd commit attempt) to succeed!
        harness.OnCommitAttempt = attempt => attempt == 2
            ? new DbUpdateException("FK failed", new FakePostgresException("23503", "insert violates foreign key constraint"))
            : null;

        var op1 = CreateOperationItem(Guid.NewGuid(), 1, SyncOperationType.POST_INVENTORY_ADJUSTMENT, op1Payload);
        var op2 = CreateOperationItem(Guid.NewGuid(), 2, SyncOperationType.POST_INVENTORY_ADJUSTMENT, op2Payload);
        var op3 = CreateOperationItem(Guid.NewGuid(), 3, SyncOperationType.POST_INVENTORY_ADJUSTMENT, op3Payload);

        var result = await harness.PushService.ProcessBatchAsync(
            harness.EnrollmentToken,
            new SyncOperationBatchRequest(harness.OrganizationId, harness.BranchId, new[] { op1, op2, op3 }));

        Assert.True(result.IsSuccess);
        // Op1 committed cleanly in its own transaction; Op2 rolled back and recorded CONFLICT in recovery tx; Op3 never ran.
        Assert.Equal(1L, result.Value!.HighestContiguousAppliedSequence);
        Assert.Equal(1L, harness.Cursor.LastAppliedSequence);
        Assert.Equal(2, result.Value.Results.Count);
        Assert.Equal(SyncDeliveryOutcome.APPLIED, result.Value.Results[0].Status);
        Assert.Equal(SyncDeliveryOutcome.CONFLICT, result.Value.Results[1].Status);
        Assert.Equal("REFERENCE_NOT_FOUND", result.Value.Results[1].ConflictCode);
        Assert.Equal(2L, result.Value.Results[1].ExpectedNextSequence);

        // Recovery transaction persisted op2 as CONFLICT + audit.
        Assert.Contains(harness.AddedInboxes, inbox => inbox.OperationId == op1.OperationId && inbox.ProcessingStatus == SyncProcessingStatus.APPLIED);
        Assert.Contains(harness.AddedInboxes, inbox => inbox.OperationId == op2.OperationId && inbox.ProcessingStatus == SyncProcessingStatus.CONFLICT && inbox.ResultCode == SyncResultCode.CONFLICT);
        Assert.DoesNotContain(harness.AddedInboxes, inbox => inbox.OperationId == op3.OperationId);
        harness.AuditLogger.Verify(
            a => a.LogAsync("SYNC_OPERATION_CONFLICT", "integration", "SYNC_INBOX", op2.OperationId, null, It.IsAny<object>(), harness.BranchId, AuditActorType.SYSTEM, null, It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task ProcessBatchAsync_RecoveryTransactionConcurrentDuplicateInbox_ReLocksCursorSkipsDuplicateInsertAndRollsBackCleanly()
    {
        // Case A: Concurrent push already persisted CONFLICT for the same operation_id between rollback and recovery lock.
        var harnessConflictRace = new SyncPushTestHarness();
        var payloadA = BuildSimpleAdjustmentPayload(harnessConflictRace, "ADJ-RACE-CONFLICT");
        harnessConflictRace.ConfigureAdjustmentSuccess(payloadA);
        var opA = CreateOperationItem(Guid.NewGuid(), 1, SyncOperationType.POST_INVENTORY_ADJUSTMENT, payloadA);

        var lockCallsA = 0;
        harnessConflictRace.CursorRepo
            .Setup(r => r.GetOrCreateForUpdateAsync(harnessConflictRace.OrganizationId, harnessConflictRace.BranchId, It.IsAny<CancellationToken>()))
            .Callback(() =>
            {
                lockCallsA++;
                if (lockCallsA == 2)
                {
                    // Simulate another concurrent request having committed the CONFLICT inbox row while our lock was released.
                    var concurrentConflict = SyncInbox.CreateReceived(
                        opA.OperationId,
                        harnessConflictRace.OrganizationId,
                        harnessConflictRace.BranchId,
                        1,
                        1,
                        opA.PayloadHash,
                        SyncCanonicalJson.CanonicalizeJson(opA.Payload),
                        Now);
                    concurrentConflict.MarkConflict();
                    harnessConflictRace.SeedInbox(concurrentConflict);
                }
            })
            .ReturnsAsync(harnessConflictRace.Cursor);

        harnessConflictRace.OnCommitAttempt = attempt => attempt == 1
            ? new DbUpdateException("FK failed", new FakePostgresException("23503", "insert violates foreign key constraint"))
            : null;

        var resA = await harnessConflictRace.PushService.ProcessBatchAsync(
            harnessConflictRace.EnrollmentToken,
            new SyncOperationBatchRequest(harnessConflictRace.OrganizationId, harnessConflictRace.BranchId, new[] { opA }));

        Assert.True(resA.IsSuccess);
        Assert.Equal(2, lockCallsA);
        Assert.Equal(SyncDeliveryOutcome.CONFLICT, resA.Value!.Results[0].Status);
        Assert.Equal("REFERENCE_NOT_FOUND", resA.Value.Results[0].ConflictCode);
        Assert.Equal(1L, resA.Value.Results[0].ExpectedNextSequence);
        // Recovery skipped duplicate inbox insert and rolled back cleanly (business rollback + recovery rollback = 2).
        Assert.Empty(harnessConflictRace.AddedInboxes);
        harnessConflictRace.UnitOfWork.Verify(u => u.RollbackTransactionAsync(CancellationToken.None), Times.Exactly(2));

        // Case B: Concurrent push already APPLIED the same operation_id and advanced cursor to 1 before recovery acquired lock.
        var harnessAppliedRace = new SyncPushTestHarness();
        var payloadB = BuildSimpleAdjustmentPayload(harnessAppliedRace, "ADJ-RACE-APPLIED");
        harnessAppliedRace.ConfigureAdjustmentSuccess(payloadB);
        var opB = CreateOperationItem(Guid.NewGuid(), 1, SyncOperationType.POST_INVENTORY_ADJUSTMENT, payloadB);

        var lockCallsB = 0;
        harnessAppliedRace.CursorRepo
            .Setup(r => r.GetOrCreateForUpdateAsync(harnessAppliedRace.OrganizationId, harnessAppliedRace.BranchId, It.IsAny<CancellationToken>()))
            .Callback(() =>
            {
                lockCallsB++;
                if (lockCallsB == 2)
                {
                    var concurrentApplied = SyncInbox.CreateReceived(
                        opB.OperationId,
                        harnessAppliedRace.OrganizationId,
                        harnessAppliedRace.BranchId,
                        1,
                        1,
                        opB.PayloadHash,
                        SyncCanonicalJson.CanonicalizeJson(opB.Payload),
                        Now);
                    concurrentApplied.MarkApplied();
                    harnessAppliedRace.SeedInbox(concurrentApplied);
                    harnessAppliedRace.Cursor.AdvanceAppliedSequence(1);
                }
            })
            .ReturnsAsync(harnessAppliedRace.Cursor);

        harnessAppliedRace.OnCommitAttempt = attempt => attempt == 1
            ? new DbUpdateException("Unique key race", new FakePostgresException("23505", "duplicate key value"))
            : null;

        var resB = await harnessAppliedRace.PushService.ProcessBatchAsync(
            harnessAppliedRace.EnrollmentToken,
            new SyncOperationBatchRequest(harnessAppliedRace.OrganizationId, harnessAppliedRace.BranchId, new[] { opB }));

        Assert.True(resB.IsSuccess);
        Assert.Equal(2, lockCallsB);
        Assert.Equal(1L, resB.Value!.HighestContiguousAppliedSequence);
        Assert.Equal(SyncDeliveryOutcome.ALREADY_APPLIED, resB.Value.Results[0].Status);
        Assert.Empty(harnessAppliedRace.AddedInboxes);
        harnessAppliedRace.UnitOfWork.Verify(u => u.RollbackTransactionAsync(CancellationToken.None), Times.Exactly(2));
    }

    [Fact]
    public async Task ProcessBatchAsync_ConcurrentSameLotUpsertWithMatchingAttributes_SucceedsPerSection893()
    {
        var harness = new SyncPushTestHarness();
        var payload = BuildSimpleAdjustmentPayload(harness, "ADJ-SAME-LOT-OK");
        var line = payload.InventoryTxn.Lines[0];
        harness.ConfigureAdjustmentSuccess(payload);

        // Simulate cross-branch race: GetByIdsAsync initially sees empty, then idempotent GetOrCreateBatchesAsync
        // hits ON CONFLICT DO NOTHING and returns the winning batch inserted by another branch with identical attributes.
        var winningBatch = InventoryBatch.CreateDatedBatch(
            harness.OrganizationId,
            line.ProductId,
            line.BatchNumber,
            line.ExpiresOn!.Value,
            line.ManufacturedOn,
            now: Now.AddSeconds(-5));

        harness.BatchRepo
            .Setup(r => r.GetByIdsAsync(
                harness.OrganizationId,
                It.IsAny<IReadOnlyCollection<Guid>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, InventoryBatch>());
        harness.BatchRepo
            .Setup(r => r.GetOrCreateBatchesAsync(
                harness.OrganizationId,
                It.IsAny<IReadOnlyCollection<(Guid ProductId, string BatchNumber, DateOnly? ExpiresOn, DateOnly? ManufacturedOn)>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, InventoryBatch> { [winningBatch.BatchId] = winningBatch });

        var op = CreateOperationItem(Guid.NewGuid(), 1, SyncOperationType.POST_INVENTORY_ADJUSTMENT, payload);
        var result = await harness.PushService.ProcessBatchAsync(
            harness.EnrollmentToken,
            new SyncOperationBatchRequest(harness.OrganizationId, harness.BranchId, new[] { op }));

        Assert.True(result.IsSuccess);
        Assert.Equal(1L, result.Value!.HighestContiguousAppliedSequence);
        Assert.Equal(SyncDeliveryOutcome.APPLIED, result.Value.Results[0].Status);
        Assert.Equal(1L, harness.Cursor.LastAppliedSequence);
        harness.BatchRepo.Verify(
            r => r.GetByIdsAsync(harness.OrganizationId, It.Is<IReadOnlyCollection<Guid>>(ids => ids.Count == 1 && ids.Contains(line.BatchId)), It.IsAny<CancellationToken>()),
            Times.Once);
        harness.BatchRepo.Verify(
            r => r.GetOrCreateBatchesAsync(
                harness.OrganizationId,
                It.Is<IReadOnlyCollection<(Guid ProductId, string BatchNumber, DateOnly? ExpiresOn, DateOnly? ManufacturedOn)>>(reqs => reqs.Count == 1),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task ProcessBatchAsync_ConcurrentSameLotUpsertWithConflictingManufacturedOn_ReturnsBatchAttributeConflict()
    {
        var harness = new SyncPushTestHarness();
        var payload = BuildSimpleAdjustmentPayload(harness, "ADJ-SAME-LOT-CONFLICT");
        var line = payload.InventoryTxn.Lines[0];

        // Simulate cross-branch race where the winning row has a DIFFERENT ManufacturedOn date.
        var conflictingWinningBatch = InventoryBatch.CreateDatedBatch(
            harness.OrganizationId,
            line.ProductId,
            line.BatchNumber,
            line.ExpiresOn!.Value,
            manufacturedOn: line.ManufacturedOn!.Value.AddDays(-14),
            now: Now.AddSeconds(-5));

        harness.BatchRepo
            .Setup(r => r.GetByIdsAsync(
                harness.OrganizationId,
                It.IsAny<IReadOnlyCollection<Guid>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, InventoryBatch>());
        harness.BatchRepo
            .Setup(r => r.GetOrCreateBatchesAsync(
                harness.OrganizationId,
                It.IsAny<IReadOnlyCollection<(Guid ProductId, string BatchNumber, DateOnly? ExpiresOn, DateOnly? ManufacturedOn)>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, InventoryBatch> { [conflictingWinningBatch.BatchId] = conflictingWinningBatch });

        var op = CreateOperationItem(Guid.NewGuid(), 1, SyncOperationType.POST_INVENTORY_ADJUSTMENT, payload);
        var result = await harness.PushService.ProcessBatchAsync(
            harness.EnrollmentToken,
            new SyncOperationBatchRequest(harness.OrganizationId, harness.BranchId, new[] { op }));

        Assert.True(result.IsSuccess);
        Assert.Equal(0L, result.Value!.HighestContiguousAppliedSequence);
        Assert.Equal(SyncDeliveryOutcome.CONFLICT, result.Value.Results[0].Status);
        Assert.Equal("BATCH_ATTRIBUTE_CONFLICT", result.Value.Results[0].ConflictCode);
        Assert.Equal(0L, harness.Cursor.LastAppliedSequence);
        Assert.Single(harness.AddedInboxes);
        Assert.Equal(SyncProcessingStatus.CONFLICT, harness.AddedInboxes[0].ProcessingStatus);
        Assert.Equal(SyncResultCode.CONFLICT, harness.AddedInboxes[0].ResultCode);
    }

    [Fact]
    public async Task ProcessBatchAsync_MultiBatchInventoryAdjustment_UsesSingleBatchedLookupAndUpsertWithoutNPlusOne()
    {
        var harness = new SyncPushTestHarness();
        var productId = Guid.NewGuid();
        var uomId = Guid.NewGuid();
        var locationId = Guid.NewGuid();
        var exp1 = new DateOnly(2028, 3, 31);
        var exp2 = new DateOnly(2028, 6, 30);
        var exp3 = new DateOnly(2028, 9, 30);
        var mfg = new DateOnly(2026, 1, 1);

        var existingBatch = InventoryBatch.CreateDatedBatch(harness.OrganizationId, productId, "LOT-EX-1", exp1, mfg, now: Now.AddDays(-5));
        harness.SeedExistingBatches(existingBatch);

        var batchId2 = DeterministicBatchIdGenerator.Generate(harness.OrganizationId, productId, "LOT-NEW-2", exp2);
        var batchId3 = DeterministicBatchIdGenerator.Generate(harness.OrganizationId, productId, "LOT-NEW-3", exp3);
        var txnId = Guid.NewGuid();

        var payload = new PostInventoryAdjustmentSyncPayloadV1(
            InventoryTxn: new SyncInventoryTxnFactV1(
                InventoryTxnId: txnId,
                OrganizationId: harness.OrganizationId,
                BranchId: harness.BranchId,
                TransactionNo: "ADJ-MULTI-BATCH-001",
                TransactionType: InventoryTransactionType.ADJUSTMENT_IN,
                Status: InventoryTransactionStatus.POSTED,
                ReasonCode: "STOCK_COUNT",
                Note: "Multi-batch sync adjustment",
                IdempotencyKey: "adj-multi-batch-1",
                CreatedByEmployeeId: harness.EmployeeId,
                ReversesInventoryTxnId: null,
                SalesOrderId: null,
                SalesReturnId: null,
                CreatedAt: Now.AddMinutes(-2),
                PostedAt: Now.AddMinutes(-1),
                Lines: new[]
                {
                    new SyncInventoryTxnLineFactV1(Guid.NewGuid(), productId, locationId, existingBatch.BatchId, "LOT-EX-1", mfg, exp1, uomId, 3m, 1m, 3m, 10m),
                    new SyncInventoryTxnLineFactV1(Guid.NewGuid(), productId, locationId, batchId2, "LOT-NEW-2", mfg, exp2, uomId, 4m, 1m, 4m, 12m),
                    new SyncInventoryTxnLineFactV1(Guid.NewGuid(), productId, locationId, batchId3, "LOT-NEW-3", mfg, exp3, uomId, 5m, 1m, 5m, 15m)
                }),
            Audit: new SyncAuditFactDto(
                AuditLogId: Guid.NewGuid(),
                ActorUserId: harness.UserId,
                ActorEmployeeId: harness.EmployeeId,
                ActorType: AuditActorType.USER,
                Action: "POST",
                EntitySchema: "inventory",
                EntityName: "INVENTORY_TXN",
                EntityId: txnId,
                SourcePromptId: null,
                TraceId: "00-11111111111111111111111111111111-1111111111111111-01",
                CreatedAt: Now.AddMinutes(-1),
                BeforeData: null,
                AfterData: "{\"transaction_no\":\"ADJ-MULTI-BATCH-001\"}"));

        harness.ConfigureAdjustmentSuccess(payload);

        var op = CreateOperationItem(Guid.NewGuid(), 1, SyncOperationType.POST_INVENTORY_ADJUSTMENT, payload);
        var result = await harness.PushService.ProcessBatchAsync(
            harness.EnrollmentToken,
            new SyncOperationBatchRequest(harness.OrganizationId, harness.BranchId, new[] { op }));

        Assert.True(result.IsSuccess);
        Assert.Equal(SyncDeliveryOutcome.APPLIED, result.Value!.Results[0].Status);

        // Zero N+1 guarantee: exactly 1 GetByIdsAsync across all 3 batches, 1 GetOrCreateBatchesAsync for the 2 missing batches,
        // and NEVER per-line GetByIdAsync / GetOrCreateBatchAsync calls.
        harness.BatchRepo.Verify(
            r => r.GetByIdsAsync(
                harness.OrganizationId,
                It.Is<IReadOnlyCollection<Guid>>(ids => ids.Count == 3 && ids.Contains(existingBatch.BatchId) && ids.Contains(batchId2) && ids.Contains(batchId3)),
                It.IsAny<CancellationToken>()),
            Times.Once);
        harness.BatchRepo.Verify(
            r => r.GetOrCreateBatchesAsync(
                harness.OrganizationId,
                It.Is<IReadOnlyCollection<(Guid ProductId, string BatchNumber, DateOnly? ExpiresOn, DateOnly? ManufacturedOn)>>(reqs => reqs.Count == 2),
                It.IsAny<CancellationToken>()),
            Times.Once);
        harness.BatchRepo.Verify(
            r => r.GetByIdAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()),
            Times.Never);
        harness.BatchRepo.Verify(
            r => r.GetOrCreateBatchAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<DateOnly?>(), It.IsAny<DateOnly?>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public void SyncConflictClassifier_PostgresP0001TriggerException_ReturnsSanitizedStaticMessageWithoutLeakingSchemaNames()
    {
        var rawTriggerException = new DbUpdateException(
            "Trigger raised exception",
            new FakePostgresException("P0001", "sales.SALES_INVOICE is immutable. DELETE operations are strictly forbidden."));

        var classified = SyncConflictClassifier.TryClassifyDeterministicConflict(
            rawTriggerException,
            out var conflictCode,
            out var message);

        Assert.True(classified);
        Assert.Equal("INVARIANT_VIOLATION", conflictCode);
        Assert.Equal("The operation violated a database business or immutability rule.", message);
        Assert.DoesNotContain("SALES_INVOICE", message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("sales.", message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("40P01")]
    [InlineData("40001")]
    public async Task PushOperationsAsync_TransientPostgresError_RollsBackAndPropagatesWithoutMarkingConflict(string transientSqlState)
    {
        var harness = new SyncPushTestHarness();
        var payload = BuildSimpleAdjustmentPayload(harness, $"ADJ-TRANSIENT-{transientSqlState}");
        harness.ConfigureAdjustmentSuccess(payload);

        harness.UnitOfWork
            .Setup(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new DbUpdateException("Transient PG error", new FakePostgresException(transientSqlState, "deadlock or serialization failure")));

        var op = CreateOperationItem(Guid.NewGuid(), 1, SyncOperationType.POST_INVENTORY_ADJUSTMENT, payload);

        await Assert.ThrowsAsync<DbUpdateException>(() =>
            harness.PushService.ProcessBatchAsync(
                harness.EnrollmentToken,
                new SyncOperationBatchRequest(harness.OrganizationId, harness.BranchId, new[] { op })));

        harness.UnitOfWork.Verify(u => u.RollbackTransactionAsync(CancellationToken.None), Times.Once);
        Assert.DoesNotContain(harness.AddedInboxes, inbox => inbox.ProcessingStatus == SyncProcessingStatus.CONFLICT);
        harness.AuditLogger.Verify(
            a => a.LogAsync("SYNC_OPERATION_CONFLICT", It.IsAny<string>(), It.IsAny<string>(), It.IsAny<Guid>(), It.IsAny<object?>(), It.IsAny<object?>(), It.IsAny<Guid?>(), It.IsAny<AuditActorType?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task PushOperationsAsync_DbUpdateConcurrencyAndCancellation_PropagateWithoutMarkingConflict()
    {
        var harness1 = new SyncPushTestHarness();
        var payload1 = BuildSimpleAdjustmentPayload(harness1, "ADJ-CONC");
        harness1.ConfigureAdjustmentSuccess(payload1);
        harness1.UnitOfWork
            .Setup(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new DbUpdateConcurrencyException("Stale row_version"));

        var op1 = CreateOperationItem(Guid.NewGuid(), 1, SyncOperationType.POST_INVENTORY_ADJUSTMENT, payload1);
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() =>
            harness1.PushService.ProcessBatchAsync(
                harness1.EnrollmentToken,
                new SyncOperationBatchRequest(harness1.OrganizationId, harness1.BranchId, new[] { op1 })));
        harness1.UnitOfWork.Verify(u => u.RollbackTransactionAsync(CancellationToken.None), Times.Once);

        var harness2 = new SyncPushTestHarness();
        var payload2 = BuildSimpleAdjustmentPayload(harness2, "ADJ-CANCEL");
        harness2.ConfigureAdjustmentSuccess(payload2);
        harness2.UnitOfWork
            .Setup(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new OperationCanceledException("Request cancelled"));

        var op2 = CreateOperationItem(Guid.NewGuid(), 1, SyncOperationType.POST_INVENTORY_ADJUSTMENT, payload2);
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            harness2.PushService.ProcessBatchAsync(
                harness2.EnrollmentToken,
                new SyncOperationBatchRequest(harness2.OrganizationId, harness2.BranchId, new[] { op2 })));
        harness2.UnitOfWork.Verify(u => u.RollbackTransactionAsync(CancellationToken.None), Times.Once);
    }

    // =========================================================================
    // 7. Runtime Mode Guard (BranchLocal -> 404) & Validation (422 snake_case)
    // =========================================================================

    [Fact]
    public async Task PushOperationsAsync_InBranchLocalMode_Returns404NotFoundWithoutAuthenticating()
    {
        var harness = new SyncPushTestHarness(ErpRuntimeMode.BranchLocal);
        var op = CreateOperationItem(Guid.NewGuid(), 1, SyncOperationType.POST_INVENTORY_ADJUSTMENT, BuildSimpleAdjustmentPayload(harness, "ADJ-LOCAL"));

        var result = await harness.PushService.ProcessBatchAsync(
            harness.EnrollmentToken,
            new SyncOperationBatchRequest(harness.OrganizationId, harness.BranchId, new[] { op }));

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.NOT_FOUND, result.ErrorCode);
        harness.Authenticator.Verify(
            a => a.AuthenticateAsync(It.IsAny<string?>(), It.IsAny<Guid?>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task PushOperationsAsync_InvalidBatch_Returns422WithExactSnakeCaseFieldDetails()
    {
        var harness = new SyncPushTestHarness();
        using var nonObjectPayload = JsonDocument.Parse("[1,2,3]");

        var invalidBatch = new SyncOperationBatchRequest(
            OrganizationId: harness.OrganizationId,
            BranchId: harness.BranchId,
            Operations: new[]
            {
                new SyncOperationItemRequest(
                    OperationId: Guid.Empty,
                    BranchSequence: 0,
                    OperationType: (SyncOperationType)999,
                    PayloadVersion: 0,
                    PayloadHash: "NOT-A-VALID-HEX-HASH",
                    Payload: nonObjectPayload.RootElement.Clone(),
                    CreatedAt: default)
            });

        var result = await harness.PushService.ProcessBatchAsync(harness.EnrollmentToken, invalidBatch);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.VALIDATION_ERROR, result.ErrorCode);
        Assert.NotNull(result.ErrorDetails);
        Assert.Contains(result.ErrorDetails!, d => d.Field == "operations[0].operation_id");
        Assert.Contains(result.ErrorDetails!, d => d.Field == "operations[0].branch_sequence");
        Assert.Contains(result.ErrorDetails!, d => d.Field == "operations[0].operation_type");
        Assert.Contains(result.ErrorDetails!, d => d.Field == "operations[0].payload_version");
        Assert.Contains(result.ErrorDetails!, d => d.Field == "operations[0].payload_hash");
        Assert.Contains(result.ErrorDetails!, d => d.Field == "operations[0].payload");
        Assert.Contains(result.ErrorDetails!, d => d.Field == "operations[0].created_at");
        harness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    // =========================================================================
    // 8. SyncSalesFactRepository (InMemory EF Core) Tests
    // =========================================================================

    [Fact]
    public async Task SyncSalesFactRepository_PersistsSalesDocumentsTracksInvoiceAndEnforcesTenantBranchScope()
    {
        var orgId = Guid.NewGuid();
        var otherOrgId = Guid.NewGuid();
        var branchId = Guid.NewGuid();
        var otherBranchId = Guid.NewGuid();
        var employeeId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var uomId = Guid.NewGuid();
        var batchId = DeterministicBatchIdGenerator.GenerateNonLotBatchId(orgId, productId);
        var locationId = Guid.NewGuid();

        var tenantContext = new TenantContext();
        tenantContext.SetTenant(orgId);

        var options = new DbContextOptionsBuilder<PharmacyDbContext>()
            .UseInMemoryDatabase($"SyncSalesFactRepoTests_{Guid.NewGuid():N}")
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;

        await using var dbContext = new PharmacyDbContext(options, tenantContext);
        var repository = new SyncSalesFactRepository(dbContext);

        var order = SalesOrder.CreateDraft(orgId, branchId, employeeId, "ORD-SYNC-1", OrderChannel.POS, "EGP", "ord-key-1", Now);
        var orderLine = SalesOrderLine.Create(orgId, order.SalesOrderId, productId, uomId, 2m, 10m, 100m, 0m, 0.14m, Now);
        order.ReplaceLines(new[] { orderLine });
        order.MarkCompleted(Now);

        var invoiceId = Guid.NewGuid();
        var invoiceLine = SalesInvoiceLine.Create(
            orgId, invoiceId, orderLine.OrderLineId, productId, uomId,
            2m, 10m, 20m, 100m, 0m, 0.14m, 200.00m, 28.00m, 228.00m, 6.00m);
        var invoice = SalesInvoice.Issue(orgId, branchId, order.SalesOrderId, "INV-SYNC-1", "EGP", new[] { invoiceLine }, Now, invoiceId);
        var payment = SalesPayment.CreateCashPayment(orgId, branchId, invoice.InvoiceId, employeeId, 228.00m, 250.00m, "pay-key-1", Now);

        await repository.AddSalesOrderAsync(order);
        await repository.AddSalesInvoiceAsync(invoice);
        await repository.AddSalesPaymentAsync(payment);

        // Repository must never call SaveChangesAsync internally; verify rows appear only after caller saves.
        Assert.Equal(0, await dbContext.SalesOrders.AsNoTracking().CountAsync());
        await dbContext.SaveChangesAsync();

        // Scope checks on GetSalesInvoiceForUpdateAsync
        Assert.Null(await repository.GetSalesInvoiceForUpdateAsync(otherOrgId, branchId, invoice.InvoiceId));
        Assert.Null(await repository.GetSalesInvoiceForUpdateAsync(orgId, otherBranchId, invoice.InvoiceId));

        var lockedInvoice = await repository.GetSalesInvoiceForUpdateAsync(orgId, branchId, invoice.InvoiceId);
        Assert.NotNull(lockedInvoice);
        Assert.Equal(invoice.InvoiceId, lockedInvoice!.InvoiceId);

        // Apply refund & add SalesReturn + SalesRefund
        lockedInvoice.ApplyRefund(114.00m, Now.AddMinutes(5));
        var returnId = Guid.NewGuid();
        var returnLine = SalesReturnLine.Create(
            orgId, returnId, invoice.InvoiceId, branchId, invoiceLine.InvoiceLineId,
            productId, batchId, locationId, 10m, 114.00m, ReturnDisposition.RESTOCK);
        var salesReturn = SalesReturn.CreatePosted(
            orgId, invoice.InvoiceId, branchId, employeeId, null, "RET-SYNC-1", "DAMAGED", "ret-key-1", Now.AddMinutes(5),
            new[] { returnLine }, 114.00m, returnId);
        var salesRefund = SalesRefund.CreateCashRefund(
            orgId, branchId, returnId, invoice.InvoiceId, employeeId, 114.00m, "ref-key-1", Now.AddMinutes(5));

        await repository.AddSalesReturnAsync(salesReturn);
        await repository.AddSalesRefundAsync(salesRefund);
        await dbContext.SaveChangesAsync();

        var reloadedInvoice = await dbContext.SalesInvoices.AsNoTracking().SingleAsync(i => i.InvoiceId == invoice.InvoiceId);
        Assert.Equal(114.00m, reloadedInvoice.RefundedAmount);
        Assert.Equal(SalesPaymentStatus.PARTIALLY_REFUNDED, reloadedInvoice.PaymentStatus);
        Assert.Equal(1, await dbContext.SalesReturns.AsNoTracking().CountAsync());
        Assert.Equal(1, await dbContext.SalesRefunds.AsNoTracking().CountAsync());
    }

    // =========================================================================
    // Helpers & Test Harness
    // =========================================================================

    private static BranchEnrollment CreateRedeemedEnrollment(
        Guid organizationId,
        Branch branch,
        byte[] runtimeCredentialHash,
        DateTimeOffset runtimeCredentialExpiresAt)
    {
        var enrollmentTokenHash = SHA256.HashData(Encoding.UTF8.GetBytes($"enroll-{Guid.NewGuid():N}"));
        var enrollment = BranchEnrollment.Create(organizationId, branch.BranchId, enrollmentTokenHash, Now.AddMinutes(15), Now.AddMinutes(-5));
        enrollment.Redeem(Now.AddMinutes(-1), runtimeCredentialHash, runtimeCredentialExpiresAt);
        typeof(BranchEnrollment).GetProperty(nameof(BranchEnrollment.Branch))!.SetValue(enrollment, branch);
        return enrollment;
    }

    private static SyncOperationItemRequest CreateOperationItem<TPayload>(
        Guid operationId,
        long branchSequence,
        SyncOperationType operationType,
        TPayload payload,
        int payloadVersion = 1)
    {
        var canonicalJson = SyncCanonicalJson.SerializeToCanonicalJson(payload);
        var hash = SyncCanonicalJson.ComputeSha256HexFromCanonicalJson(canonicalJson);
        using var document = JsonDocument.Parse(canonicalJson);

        return new SyncOperationItemRequest(
            OperationId: operationId,
            BranchSequence: branchSequence,
            OperationType: operationType,
            PayloadVersion: payloadVersion,
            PayloadHash: hash,
            Payload: document.RootElement.Clone(),
            CreatedAt: Now);
    }

    private static PostInventoryAdjustmentSyncPayloadV1 BuildSimpleAdjustmentPayload(SyncPushTestHarness harness, string txnNo)
    {
        var productId = Guid.NewGuid();
        var locationId = Guid.NewGuid();
        var uomId = Guid.NewGuid();
        var expiresOn = new DateOnly(2028, 12, 31);
        var manufacturedOn = new DateOnly(2026, 1, 15);
        var batchId = DeterministicBatchIdGenerator.Generate(harness.OrganizationId, productId, "LOT-SIMPLE", expiresOn);
        var txnId = Guid.NewGuid();

        return new PostInventoryAdjustmentSyncPayloadV1(
            InventoryTxn: new SyncInventoryTxnFactV1(
                InventoryTxnId: txnId,
                OrganizationId: harness.OrganizationId,
                BranchId: harness.BranchId,
                TransactionNo: txnNo,
                TransactionType: InventoryTransactionType.ADJUSTMENT_IN,
                Status: InventoryTransactionStatus.POSTED,
                ReasonCode: "COUNT",
                Note: null,
                IdempotencyKey: $"idem-{txnNo}",
                CreatedByEmployeeId: harness.EmployeeId,
                ReversesInventoryTxnId: null,
                SalesOrderId: null,
                SalesReturnId: null,
                CreatedAt: Now.AddMinutes(-2),
                PostedAt: Now.AddMinutes(-1),
                Lines: new[]
                {
                    new SyncInventoryTxnLineFactV1(
                        Guid.NewGuid(), productId, locationId, batchId, "LOT-SIMPLE", manufacturedOn, expiresOn,
                        uomId, 5m, 1m, 5m, 10m)
                }),
            Audit: new SyncAuditFactDto(
                AuditLogId: Guid.NewGuid(),
                ActorUserId: harness.UserId,
                ActorEmployeeId: harness.EmployeeId,
                ActorType: AuditActorType.USER,
                Action: "POST",
                EntitySchema: "inventory",
                EntityName: "INVENTORY_TXN",
                EntityId: txnId,
                SourcePromptId: null,
                TraceId: "00-22222222222222222222222222222222-2222222222222222-01",
                CreatedAt: Now.AddMinutes(-1),
                BeforeData: null,
                AfterData: $"{{\"transaction_no\":\"{txnNo}\"}}"));
    }

    private static (
        CompleteSalesOrderSyncPayloadV1 Payload,
        InventoryBatch Batch,
        StockBalance StockBalance,
        Guid OrderId,
        Guid InvoiceId,
        Guid PaymentId,
        Guid SaleIssueTxnId,
        Guid AuditId) BuildCompleteSalesOrderPayload(SyncPushTestHarness harness)
    {
        var productId = Guid.NewGuid();
        var saleUomId = Guid.NewGuid();
        var baseUomId = Guid.NewGuid();
        var locationId = Guid.NewGuid();
        var expiresOn = new DateOnly(2028, 8, 1);
        var manufacturedOn = new DateOnly(2026, 2, 1);
        var batch = InventoryBatch.CreateDatedBatch(harness.OrganizationId, productId, "LOT-SALE-1", expiresOn, manufacturedOn, now: Now.AddDays(-10));
        var stockBalance = StockBalance.CreateInitial(harness.OrganizationId, locationId, batch.BatchId, 50m, 6.00m, Now.AddDays(-5));

        var orderId = Guid.NewGuid();
        var orderLineId = Guid.NewGuid();
        var invoiceId = Guid.NewGuid();
        var invoiceLineId = Guid.NewGuid();
        var paymentId = Guid.NewGuid();
        var saleIssueTxnId = Guid.NewGuid();
        var auditId = Guid.NewGuid();

        // 2 BOX * 10 TAB/BOX = 20 TAB; 2 * 100 = 200 net; 14% tax = 28; grand total = 228; cash tendered 250 -> change 22.
        var payload = new CompleteSalesOrderSyncPayloadV1(
            SalesOrder: new SyncSalesOrderFactV1(
                SalesOrderId: orderId,
                OrganizationId: harness.OrganizationId,
                BranchId: harness.BranchId,
                CreatedByEmployeeId: harness.EmployeeId,
                OrderNo: "POS-20261201-0001",
                Channel: OrderChannel.POS,
                OrderStatus: SalesOrderStatus.COMPLETED,
                CurrencyCode: "EGP",
                IdempotencyKey: "pos-ord-1",
                CreatedAt: Now.AddMinutes(-3),
                CompletedAt: Now.AddMinutes(-1),
                Lines: new[]
                {
                    new SyncSalesOrderLineFactV1(
                        orderLineId, productId, saleUomId, 2m, 10m, 20m, 100m, 0m, 0.14m, 28.00m, 228.00m,
                        Now.AddMinutes(-3), Now.AddMinutes(-2))
                }),
            SalesInvoice: new SyncSalesInvoiceFactV1(
                InvoiceId: invoiceId,
                OrganizationId: harness.OrganizationId,
                BranchId: harness.BranchId,
                SalesOrderId: orderId,
                InvoiceNo: "INV-20261201-0001",
                Status: SalesInvoiceStatus.ISSUED,
                CurrencyCode: "EGP",
                Subtotal: 200.00m,
                DiscountTotal: 0m,
                TaxTotal: 28.00m,
                GrandTotal: 228.00m,
                PaidAmount: 228.00m,
                RefundedAmount: 0m,
                PaymentStatus: SalesPaymentStatus.PAID,
                IssuedAt: Now.AddMinutes(-1),
                CreatedAt: Now.AddMinutes(-1),
                UpdatedAt: Now.AddMinutes(-1),
                Lines: new[]
                {
                    new SyncSalesInvoiceLineFactV1(
                        invoiceLineId, orderLineId, productId, saleUomId,
                        2m, 10m, 20m, 100m, 0m, 0.14m, 28.00m, 200.00m, 228.00m, 6.00m)
                }),
            SalesPayment: new SyncSalesPaymentFactV1(
                PaymentId: paymentId,
                OrganizationId: harness.OrganizationId,
                BranchId: harness.BranchId,
                InvoiceId: invoiceId,
                ReceivedByEmployeeId: harness.EmployeeId,
                AmountDue: 228.00m,
                CashTenderedAmount: 250.00m,
                ChangeAmount: 22.00m,
                Method: PaymentMethod.CASH,
                IdempotencyKey: "pos-pay-1",
                PaidAt: Now.AddMinutes(-1),
                Note: "Paid in cash"),
            SaleIssueTxn: new SyncInventoryTxnFactV1(
                InventoryTxnId: saleIssueTxnId,
                OrganizationId: harness.OrganizationId,
                BranchId: harness.BranchId,
                TransactionNo: "SALE-20261201-0001",
                TransactionType: InventoryTransactionType.SALE_ISSUE,
                Status: InventoryTransactionStatus.POSTED,
                ReasonCode: "POS_SALE",
                Note: null,
                IdempotencyKey: "pos-issue-1",
                CreatedByEmployeeId: harness.EmployeeId,
                ReversesInventoryTxnId: null,
                SalesOrderId: orderId,
                SalesReturnId: null,
                CreatedAt: Now.AddMinutes(-1),
                PostedAt: Now.AddMinutes(-1),
                Lines: new[]
                {
                    new SyncInventoryTxnLineFactV1(
                        Guid.NewGuid(), productId, locationId, batch.BatchId, batch.BatchNumber, manufacturedOn, expiresOn,
                        baseUomId, 20m, 1m, -20m, 6.00m, SalesOrderLineId: orderLineId)
                }),
            Audit: new SyncAuditFactDto(
                AuditLogId: auditId,
                ActorUserId: harness.UserId,
                ActorEmployeeId: harness.EmployeeId,
                ActorType: AuditActorType.USER,
                Action: "COMPLETE",
                EntitySchema: "sales",
                EntityName: "SALES_ORDER",
                EntityId: orderId,
                SourcePromptId: null,
                TraceId: "00-33333333333333333333333333333333-3333333333333333-01",
                CreatedAt: Now.AddMinutes(-1),
                BeforeData: "{\"order_status\":\"DRAFT\"}",
                AfterData: "{\"order_status\":\"COMPLETED\"}"));

        return (payload, batch, stockBalance, orderId, invoiceId, paymentId, saleIssueTxnId, auditId);
    }

    private static (
        PostSalesReturnSyncPayloadV1 Payload,
        SalesInvoice ParentInvoice,
        InventoryBatch Batch,
        StockBalance RestockBalance,
        StockBalance? ScrapBalance,
        Guid AuditId) BuildPostSalesReturnPayload(
        SyncPushTestHarness harness,
        bool includeRefund,
        bool includeScrap)
    {
        var productId = Guid.NewGuid();
        var baseUomId = Guid.NewGuid();
        var restockLocationId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var scrapLocationId = Guid.Parse("33333333-3333-3333-3333-333333333333");
        var expiresOn = new DateOnly(2028, 9, 1);
        var manufacturedOn = new DateOnly(2026, 3, 1);
        var batch = InventoryBatch.CreateDatedBatch(harness.OrganizationId, productId, "LOT-RET-1", expiresOn, manufacturedOn, now: Now.AddDays(-20));
        var restockBalance = StockBalance.CreateInitial(harness.OrganizationId, restockLocationId, batch.BatchId, 5m, 6.00m, Now.AddDays(-1));
        var scrapBalance = includeScrap
            ? StockBalance.CreateInitial(harness.OrganizationId, scrapLocationId, batch.BatchId, 0m, 0m, Now.AddDays(-1))
            : null;

        var orderId = Guid.NewGuid();
        var orderLineId = Guid.NewGuid();
        var invoiceId = Guid.NewGuid();
        var invoiceLineId = Guid.NewGuid();
        var invoiceLine = SalesInvoiceLine.Create(
            harness.OrganizationId, invoiceId, orderLineId, productId, baseUomId,
            20m, 1m, 20m, 10m, 0m, 0.14m, 200.00m, 28.00m, 228.00m, 6.00m, invoiceLineId);
        var parentInvoice = SalesInvoice.Issue(
            harness.OrganizationId, harness.BranchId, orderId, "INV-PARENT-1", "EGP",
            new[] { invoiceLine }, Now.AddHours(-2), invoiceId);

        var returnId = Guid.NewGuid();
        var restockLineId = Guid.NewGuid();
        var scrapLineId = Guid.NewGuid();
        var auditId = Guid.NewGuid();

        var returnLines = new List<SyncSalesReturnLineFactV1>();
        var returnInTxnLines = new List<SyncInventoryTxnLineFactV1>();
        var scrapOutTxnLines = new List<SyncInventoryTxnLineFactV1>();

        if (includeScrap)
        {
            returnLines.Add(new SyncSalesReturnLineFactV1(
                restockLineId, invoiceLineId, productId, batch.BatchId, restockLocationId, 6m, includeRefund ? 68.40m : 0m, ReturnDisposition.RESTOCK));
            returnLines.Add(new SyncSalesReturnLineFactV1(
                scrapLineId, invoiceLineId, productId, batch.BatchId, scrapLocationId, 4m, includeRefund ? 45.60m : 0m, ReturnDisposition.SCRAP));

            returnInTxnLines.Add(new SyncInventoryTxnLineFactV1(
                Guid.NewGuid(), productId, restockLocationId, batch.BatchId, batch.BatchNumber, manufacturedOn, expiresOn,
                baseUomId, 6m, 1m, 6m, 6.00m, SalesReturnLineId: restockLineId));
            returnInTxnLines.Add(new SyncInventoryTxnLineFactV1(
                Guid.NewGuid(), productId, scrapLocationId, batch.BatchId, batch.BatchNumber, manufacturedOn, expiresOn,
                baseUomId, 4m, 1m, 4m, 6.00m, SalesReturnLineId: scrapLineId));

            scrapOutTxnLines.Add(new SyncInventoryTxnLineFactV1(
                Guid.NewGuid(), productId, scrapLocationId, batch.BatchId, batch.BatchNumber, manufacturedOn, expiresOn,
                baseUomId, 4m, 1m, -4m, 6.00m, SalesReturnLineId: scrapLineId));
        }
        else
        {
            returnLines.Add(new SyncSalesReturnLineFactV1(
                restockLineId, invoiceLineId, productId, batch.BatchId, restockLocationId, 10m, includeRefund ? 114.00m : 0m, ReturnDisposition.RESTOCK));
            returnInTxnLines.Add(new SyncInventoryTxnLineFactV1(
                Guid.NewGuid(), productId, restockLocationId, batch.BatchId, batch.BatchNumber, manufacturedOn, expiresOn,
                baseUomId, 10m, 1m, 10m, 6.00m, SalesReturnLineId: restockLineId));
        }

        var totalRefund = includeRefund ? 114.00m : 0m;
        var refundFact = includeRefund
            ? new SyncSalesRefundFactV1(
                RefundId: Guid.NewGuid(),
                OrganizationId: harness.OrganizationId,
                BranchId: harness.BranchId,
                SalesReturnId: returnId,
                InvoiceId: invoiceId,
                ProcessedByEmployeeId: harness.EmployeeId,
                Amount: totalRefund,
                Method: PaymentMethod.CASH,
                IdempotencyKey: "refund-key-1",
                RefundedAt: Now.AddMinutes(-1))
            : null;

        var returnStockTxn = new SyncInventoryTxnFactV1(
            InventoryTxnId: Guid.NewGuid(),
            OrganizationId: harness.OrganizationId,
            BranchId: harness.BranchId,
            TransactionNo: "RETIN-20261201-0001",
            TransactionType: InventoryTransactionType.SALES_RETURN_IN,
            Status: InventoryTransactionStatus.POSTED,
            ReasonCode: "CUSTOMER_RETURN",
            Note: null,
            IdempotencyKey: "retin-key-1",
            CreatedByEmployeeId: harness.EmployeeId,
            ReversesInventoryTxnId: null,
            SalesOrderId: null,
            SalesReturnId: returnId,
            CreatedAt: Now.AddMinutes(-1),
            PostedAt: Now.AddMinutes(-1),
            Lines: returnInTxnLines);

        var scrapOutTxn = includeScrap
            ? new SyncInventoryTxnFactV1(
                InventoryTxnId: Guid.NewGuid(),
                OrganizationId: harness.OrganizationId,
                BranchId: harness.BranchId,
                TransactionNo: "SCRAP-20261201-0001",
                TransactionType: InventoryTransactionType.SCRAP_OUT,
                Status: InventoryTransactionStatus.POSTED,
                ReasonCode: "DAMAGED_RETURN",
                Note: null,
                IdempotencyKey: "scrap-key-1",
                CreatedByEmployeeId: harness.EmployeeId,
                ReversesInventoryTxnId: null,
                SalesOrderId: null,
                SalesReturnId: returnId,
                CreatedAt: Now.AddMinutes(-1),
                PostedAt: Now.AddMinutes(-1),
                Lines: scrapOutTxnLines)
            : null;

        var payload = new PostSalesReturnSyncPayloadV1(
            SalesReturn: new SyncSalesReturnFactV1(
                ReturnId: returnId,
                OrganizationId: harness.OrganizationId,
                InvoiceId: invoiceId,
                BranchId: harness.BranchId,
                ReceivedByEmployeeId: harness.EmployeeId,
                ApprovedByEmployeeId: null,
                ReturnNo: "RET-20261201-0001",
                Status: SalesReturnStatus.POSTED,
                ReasonCode: "CUSTOMER_RETURN",
                RefundAmount: totalRefund,
                RefundStatus: includeRefund ? SalesRefundStatus.REFUNDED : SalesRefundStatus.NOT_REFUNDED,
                IdempotencyKey: "ret-idem-1",
                ReceivedAt: Now.AddMinutes(-1),
                Lines: returnLines),
            SalesRefund: refundFact,
            ReturnStockTxn: returnStockTxn,
            ScrapOutTxn: scrapOutTxn,
            Audit: new SyncAuditFactDto(
                AuditLogId: auditId,
                ActorUserId: harness.UserId,
                ActorEmployeeId: harness.EmployeeId,
                ActorType: AuditActorType.USER,
                Action: "POST",
                EntitySchema: "sales",
                EntityName: "SALES_RETURN",
                EntityId: returnId,
                SourcePromptId: null,
                TraceId: "00-44444444444444444444444444444444-4444444444444444-01",
                CreatedAt: Now.AddMinutes(-1),
                BeforeData: null,
                AfterData: "{\"return_no\":\"RET-20261201-0001\"}"));

        return (payload, parentInvoice, batch, restockBalance, scrapBalance, auditId);
    }

    private sealed class FakePostgresException : Exception
    {
        public string SqlState { get; }

        public FakePostgresException(string sqlState, string message)
            : base(message)
        {
            SqlState = sqlState;
        }
    }

    private sealed class SyncPushTestHarness
    {
        private readonly Dictionary<Guid, SyncInbox> _inboxesByOperationId = new();
        private readonly Dictionary<long, SyncInbox> _inboxesBySequence = new();
        private readonly Dictionary<Guid, InventoryBatch> _existingBatchesById = new();
        private readonly List<SyncInbox> _pendingInboxes = new();
        private long _cursorSequenceAtTxBegin;
        private int _commitAttemptCount;

        public Guid OrganizationId { get; } = Guid.NewGuid();
        public Guid BranchId { get; } = Guid.NewGuid();
        public Guid EnrollmentId { get; } = Guid.NewGuid();
        public Guid EmployeeId { get; } = Guid.NewGuid();
        public Guid UserId { get; } = Guid.NewGuid();
        public string EnrollmentToken { get; } = "valid-branch-sync-runtime-token";

        public SyncBranchCursor Cursor { get; }
        public List<SyncInbox> AddedInboxes { get; } = new();
        public Func<int, Exception?>? OnCommitAttempt { get; set; }

        public Mock<IBranchSyncAuthenticator> Authenticator { get; } = new();
        public Mock<ISyncBranchCursorRepository> CursorRepo { get; } = new();
        public Mock<ISyncInboxRepository> InboxRepo { get; } = new();
        public Mock<IInventoryBatchRepository> BatchRepo { get; } = new();
        public Mock<IInventoryTxnRepository> InventoryTxnRepo { get; } = new();
        public Mock<IStockBalanceRepository> StockBalanceRepo { get; } = new();
        public Mock<ISyncSalesFactRepository> SalesFactRepo { get; } = new();
        public Mock<IAuditLogRepository> AuditLogRepo { get; } = new();
        public Mock<IAuditLogger> AuditLogger { get; } = new();
        public Mock<IOutboxService> OutboxService { get; } = new();
        public Mock<IUnitOfWork> UnitOfWork { get; } = new();
        public Mock<IRuntimeModeProvider> RuntimeMode { get; } = new();
        public Mock<IDateTimeProvider> Clock { get; } = new();

        public SyncOperationApplier Applier { get; }
        public SyncPushService PushService { get; }

        public SyncPushTestHarness(ErpRuntimeMode mode = ErpRuntimeMode.Cloud)
        {
            Cursor = SyncBranchCursor.CreateInitial(OrganizationId, BranchId);
            RuntimeMode.SetupGet(r => r.CurrentMode).Returns(mode);
            Clock.SetupGet(c => c.UtcNow).Returns(Now);

            Authenticator
                .Setup(a => a.AuthenticateAsync(EnrollmentToken, OrganizationId, BranchId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(Result<AuthenticatedBranchSyncContext>.Success(
                    new AuthenticatedBranchSyncContext(OrganizationId, BranchId, EnrollmentId)));

            CursorRepo
                .Setup(r => r.GetOrCreateForUpdateAsync(OrganizationId, BranchId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(Cursor);

            // Default batched lookup returns any seeded existing batches; default batched upsert creates missing deterministic batches.
            BatchRepo
                .Setup(r => r.GetByIdsAsync(
                    OrganizationId,
                    It.IsAny<IReadOnlyCollection<Guid>>(),
                    It.IsAny<CancellationToken>()))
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

            BatchRepo
                .Setup(r => r.GetOrCreateBatchesAsync(
                    OrganizationId,
                    It.IsAny<IReadOnlyCollection<(Guid ProductId, string BatchNumber, DateOnly? ExpiresOn, DateOnly? ManufacturedOn)>>(),
                    It.IsAny<CancellationToken>()))
                .ReturnsAsync((
                    Guid orgId,
                    IReadOnlyCollection<(Guid ProductId, string BatchNumber, DateOnly? ExpiresOn, DateOnly? ManufacturedOn)> requests,
                    CancellationToken _) =>
                {
                    var resolved = new Dictionary<Guid, InventoryBatch>();
                    foreach (var req in requests)
                    {
                        var created = req.ExpiresOn.HasValue
                            ? InventoryBatch.CreateDatedBatch(orgId, req.ProductId, req.BatchNumber, req.ExpiresOn.Value, req.ManufacturedOn, now: Now)
                            : InventoryBatch.CreateNonLotSystemBatch(orgId, req.ProductId, Now);
                        resolved[created.BatchId] = created;
                    }

                    return (IReadOnlyDictionary<Guid, InventoryBatch>)resolved;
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

            // Model genuine transactional commit/rollback semantics so rolled-back inbox adds and cursor advances
            // are discarded on RollbackTransactionAsync just like PostgreSQL + EF ChangeTracker.Clear().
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
                    _commitAttemptCount++;
                    var failure = OnCommitAttempt?.Invoke(_commitAttemptCount);
                    if (failure is not null)
                    {
                        throw failure;
                    }

                    foreach (var inbox in _pendingInboxes)
                    {
                        AddedInboxes.Add(inbox);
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

            InboxRepo
                .Setup(r => r.AddAsync(It.IsAny<SyncInbox>(), It.IsAny<CancellationToken>()))
                .Callback<SyncInbox, CancellationToken>((inbox, _) => _pendingInboxes.Add(inbox))
                .Returns(Task.CompletedTask);

            Applier = new SyncOperationApplier(
                BatchRepo.Object,
                InventoryTxnRepo.Object,
                StockBalanceRepo.Object,
                SalesFactRepo.Object,
                AuditLogRepo.Object,
                OutboxService.Object,
                UnitOfWork.Object);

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

        public void SeedInbox(SyncInbox inbox)
        {
            _inboxesByOperationId[inbox.OperationId] = inbox;
            _inboxesBySequence[inbox.BranchSequence] = inbox;
        }

        public void ConfigureAdjustmentSuccess(PostInventoryAdjustmentSyncPayloadV1 payload)
        {
            var balances = new Dictionary<(Guid LocationId, Guid BatchId), StockBalance>();
            foreach (var line in payload.InventoryTxn.Lines)
            {
                balances[(line.LocationId, line.BatchId)] = StockBalance.CreateInitial(
                    OrganizationId, line.LocationId, line.BatchId, 0m, 0m, Now.AddDays(-1));
            }

            StockBalanceRepo
                .Setup(r => r.GetOrCreateForUpdateBatchAsync(
                    OrganizationId,
                    It.Is<IReadOnlyCollection<(Guid LocationId, Guid BatchId)>>(keys =>
                        keys.All(key => balances.ContainsKey(key))),
                    It.IsAny<DateTimeOffset>(),
                    It.IsAny<CancellationToken>()))
                .ReturnsAsync(balances);
        }
    }
}

using PharmacyERP.Application.Features.Identity.DTOs;
using PharmacyERP.Application.Features.Identity.Interfaces;
using PharmacyERP.Application.Features.Identity.Services.Implementations;
using PharmacyERP.Application.Features.Sync.Services.Interfaces;
using PharmacyERP.Infrastructure.Persistence.Repositories.Identity;
using PharmacyERP.Infrastructure.Persistence.Repositories.Integration;

namespace PharmacyERP.UnitTests.Application.Sync;

/// <summary>
/// Unit tests covering:
/// 1) Sync Conflict Admin (list/filtering/RBAC/head-of-line, discard/quarantine with corrupt JSON,
///    reconciliation lifecycle, and SyncPushService DISCARDED acknowledgement).
/// 2) Branch Enrollment Token invalidation on re-issue (preserving cross-branch tokens,
///    idempotent replay tokens, and active runtime credentials prior to redemption).
/// </summary>
public sealed class SyncConflictAdminAndEnrollmentTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);
    private const string ValidHash = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

    // EF InMemory cannot shape EF Core ComplexProperty values (Address); full mapping is tested against Npgsql.
    private sealed class TestInMemoryDbContext(
        DbContextOptions<PharmacyDbContext> options,
        TenantContext tenant) : PharmacyDbContext(options, tenant)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);
            modelBuilder.Entity<Organization>().Ignore(x => x.Address);
            modelBuilder.Entity<Branch>().Ignore(x => x.Address);
            modelBuilder.Entity<Employee>().Ignore(x => x.Address);
        }
    }

    private static PharmacyDbContext CreateInMemoryContext(Guid organizationId)
    {
        var tenant = new TenantContext();
        tenant.SetTenant(organizationId);
        var options = new DbContextOptionsBuilder<PharmacyDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString("N"))
            .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new TestInMemoryDbContext(options, tenant);
    }

    private static Branch CreateBranch(Guid orgId, string code, string name)
        => Branch.Create(orgId, code, name, new Address("1 St", null, "Cairo", "Cairo", "11511", "EG"));

    private static Mock<ICurrentUser> CreateAdminUser(
        Guid orgId,
        Guid userId,
        BranchScope scope = BranchScope.ALL,
        Guid[]? assignedBranches = null,
        string[]? scopes = null,
        UserRole role = UserRole.Admin)
    {
        var mock = new Mock<ICurrentUser>();
        mock.SetupGet(u => u.IsAuthenticated).Returns(true);
        mock.SetupGet(u => u.OrganizationId).Returns(orgId);
        mock.SetupGet(u => u.UserId).Returns(userId);
        mock.SetupGet(u => u.Role).Returns(role.ToString());
        mock.SetupGet(u => u.BranchScope).Returns(scope.ToString());
        mock.SetupGet(u => u.AuthorizedBranchIds).Returns((assignedBranches ?? Array.Empty<Guid>()).ToHashSet());
        mock.SetupGet(u => u.Scopes).Returns((scopes ?? ["sync:retry"]).ToHashSet(StringComparer.Ordinal));
        mock.Setup(u => u.CanAccessBranch(It.IsAny<Guid>()))
            .Returns((Guid b) => scope == BranchScope.ALL || (assignedBranches?.Contains(b) ?? false));
        return mock;
    }

    private static Mock<IRuntimeModeProvider> CreateRuntimeMode(ErpRuntimeMode mode)
    {
        var mock = new Mock<IRuntimeModeProvider>();
        mock.SetupGet(m => m.CurrentMode).Returns(mode);
        return mock;
    }

    private static Mock<IUnitOfWork> CreateInMemoryUnitOfWork(PharmacyDbContext db)
    {
        var mock = new Mock<IUnitOfWork>();
        mock.Setup(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        mock.Setup(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>())).Returns(() => db.SaveChangesAsync());
        mock.Setup(u => u.RollbackTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        return mock;
    }

    private static Mock<IDateTimeProvider> CreateClock(DateTimeOffset now)
    {
        var mock = new Mock<IDateTimeProvider>();
        mock.SetupGet(c => c.UtcNow).Returns(now);
        return mock;
    }

    private static SyncConflictAdminService BuildAdminService(
        PharmacyDbContext db,
        Guid orgId,
        ICurrentUser currentUser,
        IAuditLogger? auditLogger = null,
        ErpRuntimeMode runtimeMode = ErpRuntimeMode.Cloud,
        DateTimeOffset? now = null)
    {
        var tenant = new TenantContext();
        tenant.SetTenant(orgId);
        return new SyncConflictAdminService(
            new SyncInboxRepository(db),
            new SyncBranchCursorRepository(db),
            new SyncConflictReconciliationRepository(db),
            new BranchRepository(db),
            new AuditLogRepository(db),
            auditLogger ?? new Mock<IAuditLogger>().Object,
            CreateInMemoryUnitOfWork(db).Object,
            tenant,
            currentUser,
            CreateRuntimeMode(runtimeMode).Object,
            CreateClock(now ?? BaseTime).Object);
    }

    // =========================================================================
    // 1. Domain invariants: SyncInbox.DiscardAfterConflict & SyncConflictReconciliation
    // =========================================================================

    [Fact]
    public void SyncInbox_DiscardAfterConflict_OnlyAllowedFromConflict_AndPreservesResultCode()
    {
        var inbox = SyncInbox.CreateReceived(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 1, 1, ValidHash, "{}", BaseTime);
        Assert.Throws<SyncDomainException>(() => inbox.DiscardAfterConflict());

        inbox.MarkConflict();
        Assert.Equal(SyncResultCode.CONFLICT, inbox.ResultCode);

        inbox.DiscardAfterConflict();
        Assert.Equal(SyncProcessingStatus.DISCARDED, inbox.ProcessingStatus);
        Assert.Equal(SyncResultCode.CONFLICT, inbox.ResultCode);

        Assert.Throws<SyncDomainException>(() => inbox.DiscardAfterConflict());
        Assert.Throws<SyncDomainException>(() => inbox.BeginAuthorizedRetry());
    }

    [Fact]
    public void SyncConflictReconciliation_Lifecycle_EnforcesValidTerminalResolution()
    {
        var orgId = Guid.NewGuid();
        var branchId = Guid.NewGuid();
        var opId = Guid.NewGuid();
        var adminId = Guid.NewGuid();

        var rec = SyncConflictReconciliation.Create(
            orgId, branchId, opId, 5, "COMPLETE_SALES_ORDER",
            adminId, BaseTime, "CORRUPT_PAYLOAD", "Cannot parse offline sale",
            requiresReconciliation: true, extractedSummaryJson: "{\"line_count\":0}");

        Assert.Equal(SyncReconciliationStatus.PENDING_REVIEW, rec.ReconciliationStatus);
        Assert.Null(rec.ResolvedAt);
        Assert.Null(rec.ResolvedByUserId);

        Assert.Throws<SyncDomainException>(() =>
            rec.Resolve(SyncReconciliationStatus.PENDING_REVIEW, "Still pending", adminId, BaseTime.AddMinutes(5)));

        rec.Resolve(SyncReconciliationStatus.RESOLVED_ADJUSTED, "Manual adjustment posted", adminId, BaseTime.AddMinutes(10));
        Assert.Equal(SyncReconciliationStatus.RESOLVED_ADJUSTED, rec.ReconciliationStatus);
        Assert.Equal(adminId, rec.ResolvedByUserId);
        Assert.Equal(BaseTime.AddMinutes(10), rec.ResolvedAt);
        Assert.Equal("Manual adjustment posted", rec.ResolutionNote);

        Assert.Throws<SyncDomainException>(() =>
            rec.Resolve(SyncReconciliationStatus.RESOLVED_NO_ACTION, "Duplicate resolve", adminId, BaseTime.AddMinutes(11)));
    }

    // =========================================================================
    // 2. Payload summary extractor resilience on corrupted & valid JSON
    // =========================================================================

    [Fact]
    public void SyncPayloadSummaryExtractor_HandlesCorruptedJsonAndExtractsDocumentDetails()
    {
        var corrupt = SyncPayloadSummaryExtractor.Extract("{broken-json");
        Assert.True(corrupt.DocumentSummary.IsPayloadCorrupt);
        Assert.Null(corrupt.OperationType);
        Assert.Equal(0, corrupt.DocumentSummary.LineCount);

        const string saleJson = """
        {
          "sales_order": {
            "order_no": "SO-1001",
            "lines": [
              { "product_id": "11111111-1111-1111-1111-111111111111", "quantity_base": 5, "unit_price_snapshot": 10.5 }
            ]
          },
          "sales_invoice": {
            "invoice_no": "INV-1001",
            "grand_total": 59.85
          },
          "audit": { "action": "completed" }
        }
        """;

        var extracted = SyncPayloadSummaryExtractor.Extract(saleJson);
        Assert.False(extracted.DocumentSummary.IsPayloadCorrupt);
        Assert.Equal(SyncOperationType.COMPLETE_SALES_ORDER, extracted.OperationType);
        Assert.Equal("INV-1001", extracted.DocumentSummary.DocumentNo);
        Assert.Equal(1, extracted.DocumentSummary.LineCount);
        Assert.Equal(59.85m, extracted.DocumentSummary.TotalAmount);
        Assert.Equal(5m, extracted.DocumentSummary.TotalQuantityBase);
    }

    // =========================================================================
    // 3. GetConflictsAsync: RBAC, branch filter, head-of-line & audit error
    // =========================================================================

    [Fact]
    public async Task GetConflictsAsync_EnforcesRbacBranchFilterAndHeadOfLineFlag()
    {
        var orgId = Guid.NewGuid();
        var adminId = Guid.NewGuid();
        await using var db = CreateInMemoryContext(orgId);

        var branchA = CreateBranch(orgId, "BR-A", "Branch A");
        var branchB = CreateBranch(orgId, "BR-B", "Branch B");
        db.Branches.AddRange(branchA, branchB);

        var cursorA = SyncBranchCursor.CreateInitial(orgId, branchA.BranchId);
        cursorA.AdvanceAppliedSequence(1);
        db.SyncBranchCursors.Add(cursorA);

        var opA2 = SyncInbox.CreateReceived(Guid.NewGuid(), orgId, branchA.BranchId, 2, 1, ValidHash, "{\"inventory_txn\":{\"transaction_no\":\"ADJ-2\",\"lines\":[{\"quantity_delta_base\":-3}]}}", BaseTime);
        opA2.MarkConflict();
        var opA3 = SyncInbox.CreateReceived(Guid.NewGuid(), orgId, branchA.BranchId, 3, 1, ValidHash, "{\"inventory_txn\":{\"transaction_no\":\"ADJ-3\",\"lines\":[]}}", BaseTime.AddMinutes(1));
        opA3.MarkConflict();
        var opB1 = SyncInbox.CreateReceived(Guid.NewGuid(), orgId, branchB.BranchId, 1, 1, ValidHash, "{}", BaseTime.AddMinutes(2));
        opB1.MarkConflict();
        db.SyncInboxes.AddRange(opA2, opA3, opB1);

        db.AuditLogs.Add(new AuditLog(
            orgId, branchA.BranchId, null, null, AuditActorType.SYSTEM,
            "SYNC_OPERATION_CONFLICT", "integration", "SYNC_INBOX", opA2.OperationId,
            null, "{\"conflict_code\":\"REFERENCE_NOT_FOUND\",\"message\":\"Missing product.\"}", "trace-1", BaseTime.AddSeconds(5)));
        await db.SaveChangesAsync();

        // Missing sync:retry scope -> 403 FORBIDDEN
        var missingScopeService = BuildAdminService(db, orgId, CreateAdminUser(orgId, adminId, scopes: Array.Empty<string>()).Object);
        var forbiddenResult = await missingScopeService.GetConflictsAsync(null, SyncConflictStatusFilter.CONFLICT, 1, 20);
        Assert.False(forbiddenResult.IsSuccess);
        Assert.Equal(ErrorCode.FORBIDDEN, forbiddenResult.ErrorCode);

        // Non-admin -> 403 FORBIDDEN
        var pharmacistService = BuildAdminService(db, orgId, CreateAdminUser(orgId, adminId, role: UserRole.Pharmacist).Object);
        var nonAdminResult = await pharmacistService.GetConflictsAsync(null, SyncConflictStatusFilter.CONFLICT, 1, 20);
        Assert.False(nonAdminResult.IsSuccess);
        Assert.Equal(ErrorCode.FORBIDDEN, nonAdminResult.ErrorCode);

        // All-branch admin filtered to branch A -> only opA2 (head-of-line) and opA3 (not head-of-line)
        var adminService = BuildAdminService(db, orgId, CreateAdminUser(orgId, adminId).Object);
        var listResult = await adminService.GetConflictsAsync(branchA.BranchId, SyncConflictStatusFilter.CONFLICT, 1, 20);
        Assert.True(listResult.IsSuccess);
        Assert.Equal(2, listResult.Value!.TotalCount);

        var first = listResult.Value.Items.Single(i => i.OperationId == opA2.OperationId);
        Assert.True(first.IsHeadOfLine);
        Assert.Equal("BR-A", first.BranchCode);
        Assert.Equal(SyncOperationType.POST_INVENTORY_ADJUSTMENT, first.OperationType);
        Assert.Equal("ADJ-2", first.DocumentSummary.DocumentNo);
        Assert.Equal(3m, first.DocumentSummary.TotalQuantityBase);
        Assert.Equal("REFERENCE_NOT_FOUND", first.LastErrorCode);
        Assert.Equal("Missing product.", first.LastErrorMessage);
        Assert.Equal(SyncOperationReconciliationState.NONE, first.ReconciliationStatus);

        var second = listResult.Value.Items.Single(i => i.OperationId == opA3.OperationId);
        Assert.False(second.IsHeadOfLine);
    }

    // =========================================================================
    // 4. DiscardOperationAsync: guards, corrupt JSON resilience, cursor advance & reconciliation
    // =========================================================================

    [Fact]
    public async Task DiscardOperationAsync_RejectsNonHeadOfLineAndNonConflict_AndSucceedsForCorruptHeadConflict()
    {
        var orgId = Guid.NewGuid();
        var adminId = Guid.NewGuid();
        await using var db = CreateInMemoryContext(orgId);

        var branch = CreateBranch(orgId, "BR-1", "Branch One");
        db.Branches.Add(branch);
        var cursor = SyncBranchCursor.CreateInitial(orgId, branch.BranchId);
        db.SyncBranchCursors.Add(cursor);

        var appliedOp = SyncInbox.CreateReceived(Guid.NewGuid(), orgId, branch.BranchId, 1, 1, ValidHash, "{}", BaseTime);
        appliedOp.MarkApplied();
        cursor.AdvanceAppliedSequence(1);

        var headConflict = SyncInbox.CreateReceived(Guid.NewGuid(), orgId, branch.BranchId, 2, 1, ValidHash, "{corrupt-json", BaseTime.AddMinutes(1));
        headConflict.MarkConflict();

        var behindConflict = SyncInbox.CreateReceived(Guid.NewGuid(), orgId, branch.BranchId, 3, 1, ValidHash, "{}", BaseTime.AddMinutes(2));
        behindConflict.MarkConflict();

        db.SyncInboxes.AddRange(appliedOp, headConflict, behindConflict);
        await db.SaveChangesAsync();

        var auditMock = new Mock<IAuditLogger>();
        var service = BuildAdminService(db, orgId, CreateAdminUser(orgId, adminId).Object, auditMock.Object);

        // Reject non-CONFLICT
        var appliedResult = await service.DiscardOperationAsync(appliedOp.OperationId, new DiscardSyncOperationRequest("BAD", "Not in conflict"));
        Assert.False(appliedResult.IsSuccess);
        Assert.Equal(ErrorCode.INVALID_STATE_TRANSITION, appliedResult.ErrorCode);

        // Reject non-head-of-line
        var behindResult = await service.DiscardOperationAsync(behindConflict.OperationId, new DiscardSyncOperationRequest("BAD", "Behind head"));
        Assert.False(behindResult.IsSuccess);
        Assert.Equal(ErrorCode.INVALID_STATE_TRANSITION, behindResult.ErrorCode);

        // Succeed on corrupt head-of-line CONFLICT
        var discardResult = await service.DiscardOperationAsync(
            headConflict.OperationId,
            new DiscardSyncOperationRequest("CORRUPT_PAYLOAD", "Quarantined broken payload", RequiresReconciliation: true));
        Assert.True(discardResult.IsSuccess);
        Assert.Equal(SyncProcessingStatus.DISCARDED, discardResult.Value!.ProcessingStatus);
        Assert.Equal(SyncResultCode.CONFLICT, discardResult.Value.ResultCode);
        Assert.Equal(2L, discardResult.Value.NewLastAppliedSequence);
        Assert.Equal(SyncReconciliationStatus.PENDING_REVIEW, discardResult.Value.ReconciliationStatus);

        var persistedInbox = await db.SyncInboxes.SingleAsync(x => x.OperationId == headConflict.OperationId);
        Assert.Equal(SyncProcessingStatus.DISCARDED, persistedInbox.ProcessingStatus);
        Assert.Equal(SyncResultCode.CONFLICT, persistedInbox.ResultCode);

        var persistedRec = await db.SyncConflictReconciliations.SingleAsync(x => x.OperationId == headConflict.OperationId);
        Assert.Equal(SyncReconciliationStatus.PENDING_REVIEW, persistedRec.ReconciliationStatus);
        Assert.Contains("\"is_payload_corrupt\":true", persistedRec.ExtractedSummaryJson);

        auditMock.Verify(
            a => a.LogAsync("SYNC_OPERATION_DISCARDED", "integration", "SYNC_INBOX", headConflict.OperationId,
                It.IsAny<object?>(), It.IsAny<object?>(), branch.BranchId, null, It.IsAny<string?>(), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    // =========================================================================
    // 5. SyncPushService: DISCARDED ack unblocks N+1 and N+2
    // =========================================================================

    [Fact]
    public async Task SyncPushService_RePushAfterDiscard_AcknowledgesDiscardedAndAppliesNextSequences()
    {
        var orgId = Guid.NewGuid();
        var branchId = Guid.NewGuid();
        var op1Id = Guid.NewGuid();
        var op2Id = Guid.NewGuid();
        var op3Id = Guid.NewGuid();

        const string payload1 = "{\"a\":1}";
        var hash1 = SyncCanonicalJson.ComputeSha256HexFromJson(payload1);
        const string payload2 = "{\"a\":2}";
        var hash2 = SyncCanonicalJson.ComputeSha256HexFromJson(payload2);
        const string payload3 = "{\"a\":3}";
        var hash3 = SyncCanonicalJson.ComputeSha256HexFromJson(payload3);

        var cursor = SyncBranchCursor.CreateInitial(orgId, branchId);
        cursor.AdvanceAppliedSequence(1);

        var discardedOp1 = SyncInbox.CreateReceived(op1Id, orgId, branchId, 1, 1, hash1, payload1, BaseTime);
        discardedOp1.MarkConflict();
        discardedOp1.DiscardAfterConflict();

        var authenticator = new Mock<IBranchSyncAuthenticator>();
        authenticator.Setup(a => a.AuthenticateAsync(It.IsAny<string?>(), orgId, branchId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<AuthenticatedBranchSyncContext>.Success(new AuthenticatedBranchSyncContext(orgId, branchId, Guid.NewGuid())));

        var cursorRepo = new Mock<ISyncBranchCursorRepository>();
        cursorRepo.Setup(r => r.GetOrCreateForUpdateAsync(orgId, branchId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(cursor);

        var inboxStore = new Dictionary<Guid, SyncInbox> { [op1Id] = discardedOp1 };
        var inboxRepo = new Mock<ISyncInboxRepository>();
        inboxRepo.Setup(r => r.GetByOperationIdAsync(orgId, It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid _, Guid id, CancellationToken _) => inboxStore.GetValueOrDefault(id));
        inboxRepo.Setup(r => r.GetHeadConflictAsync(orgId, branchId, It.IsAny<long>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid _, Guid _, long seq, CancellationToken _) =>
                inboxStore.Values.FirstOrDefault(x => x.BranchSequence == seq && x.ProcessingStatus == SyncProcessingStatus.CONFLICT));
        inboxRepo.Setup(r => r.GetBySequenceAsync(orgId, branchId, It.IsAny<long>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid _, Guid _, long seq, CancellationToken _) =>
                inboxStore.Values.FirstOrDefault(x => x.BranchSequence == seq));
        inboxRepo.Setup(r => r.AddAsync(It.IsAny<SyncInbox>(), It.IsAny<CancellationToken>()))
            .Callback<SyncInbox, CancellationToken>((entry, _) => inboxStore[entry.OperationId] = entry)
            .Returns(Task.CompletedTask);

        var applier = new Mock<ISyncOperationApplier>();
        applier.Setup(a => a.ApplyExactFactAsync(orgId, branchId, It.IsAny<Guid>(), 1, It.IsAny<string>(), It.IsAny<string>(), It.IsAny<SyncOperationType?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(SyncOperationApplyResult.Applied(SyncOperationType.POST_INVENTORY_ADJUSTMENT));

        var uow = new Mock<IUnitOfWork>();
        uow.Setup(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        uow.Setup(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        uow.Setup(u => u.RollbackTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        var pushService = new SyncPushService(
            authenticator.Object, cursorRepo.Object, inboxRepo.Object, applier.Object,
            new Mock<IAuditLogger>().Object, uow.Object, CreateRuntimeMode(ErpRuntimeMode.Cloud).Object, CreateClock(BaseTime).Object);

        using var doc1 = JsonDocument.Parse(payload1);
        using var doc2 = JsonDocument.Parse(payload2);
        using var doc3 = JsonDocument.Parse(payload3);

        var batch = new SyncOperationBatchRequest(orgId, branchId,
        [
            new SyncOperationItemRequest(op1Id, 1, SyncOperationType.POST_INVENTORY_ADJUSTMENT, 1, hash1, doc1.RootElement.Clone(), BaseTime),
            new SyncOperationItemRequest(op2Id, 2, SyncOperationType.POST_INVENTORY_ADJUSTMENT, 1, hash2, doc2.RootElement.Clone(), BaseTime.AddSeconds(1)),
            new SyncOperationItemRequest(op3Id, 3, SyncOperationType.POST_INVENTORY_ADJUSTMENT, 1, hash3, doc3.RootElement.Clone(), BaseTime.AddSeconds(2))
        ]);

        var response = await pushService.ProcessBatchAsync("runtime-token", batch);
        Assert.True(response.IsSuccess);
        Assert.Equal(3L, response.Value!.HighestContiguousAppliedSequence);
        Assert.Equal(3, response.Value.Results.Count);
        Assert.Equal(SyncDeliveryOutcome.DISCARDED, response.Value.Results[0].Status);
        Assert.Equal(SyncDeliveryOutcome.APPLIED, response.Value.Results[1].Status);
        Assert.Equal(SyncDeliveryOutcome.APPLIED, response.Value.Results[2].Status);
    }

    // =========================================================================
    // 6. BranchEnrollment token invalidation invariants
    // =========================================================================

    [Fact]
    public void BranchEnrollment_RevokePendingToken_ExpiresUnusedTokenWithoutTouchingRedeemedOrExpired()
    {
        var orgId = Guid.NewGuid();
        var branchId = Guid.NewGuid();
        var hash = new byte[32];
        Array.Fill(hash, (byte)0x42);

        var pending = BranchEnrollment.Create(orgId, branchId, hash, BaseTime.AddMinutes(15), BaseTime);
        pending.RevokePendingToken(BaseTime.AddMinutes(2));
        Assert.Equal(BaseTime.AddMinutes(2), pending.ExpiresAt);
        Assert.Throws<EnrollmentTokenInvalidOrExpiredException>(() => pending.Redeem(BaseTime.AddMinutes(2)));

        var redeemed = BranchEnrollment.Create(orgId, branchId, hash, BaseTime.AddMinutes(15), BaseTime);
        redeemed.Redeem(BaseTime.AddMinutes(1));
        redeemed.RevokePendingToken(BaseTime.AddMinutes(2));
        Assert.Equal(BaseTime.AddMinutes(15), redeemed.ExpiresAt);
        Assert.Equal(BaseTime.AddMinutes(1), redeemed.UsedAt);

        var alreadyExpired = BranchEnrollment.Create(orgId, branchId, hash, BaseTime.AddMinutes(5), BaseTime);
        alreadyExpired.RevokePendingToken(BaseTime.AddMinutes(10));
        Assert.Equal(BaseTime.AddMinutes(5), alreadyExpired.ExpiresAt);
    }

    [Fact]
    public async Task IssueEnrollmentTokenAsync_InvalidatesPreviousPendingForSameBranchOnly_AndPreservesReplayAndRuntimeCredentials()
    {
        var orgId = Guid.NewGuid();
        var adminId = Guid.NewGuid();
        await using var db = CreateInMemoryContext(orgId);

        var branchA = CreateBranch(orgId, "BR-A", "Branch A");
        var branchB = CreateBranch(orgId, "BR-B", "Branch B");
        db.Branches.AddRange(branchA, branchB);

        // Existing redeemed enrollment with an active runtime credential on Branch A
        var activeCredHash = new byte[32];
        Array.Fill(activeCredHash, (byte)0x99);
        var activeEnrollment = BranchEnrollment.Create(orgId, branchA.BranchId, new byte[32], BaseTime.AddMinutes(-5), BaseTime.AddMinutes(-20));
        activeEnrollment.Redeem(BaseTime.AddMinutes(-19), activeCredHash, BaseTime.AddHours(24));
        db.BranchEnrollments.Add(activeEnrollment);
        await db.SaveChangesAsync();

        var tenant = new TenantContext();
        tenant.SetTenant(orgId);

        var idempotencyStore = new Dictionary<string, object>();
        var idempotencyMock = new Mock<IIdempotencyService>();
        idempotencyMock.Setup(i => i.CheckAsync<object, EnrollmentTokenResponse>(
                "identity.branch.enrollment_token.issue", It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<object>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string _, string key, Guid? _, object _, CancellationToken _) =>
                idempotencyStore.TryGetValue(key, out var existing)
                    ? new IdempotencyCheckResult<EnrollmentTokenResponse> { IsReplay = true, ReplayedResponse = (EnrollmentTokenResponse)existing }
                    : new IdempotencyCheckResult<EnrollmentTokenResponse> { IsReplay = false, ReplayedResponse = null });
        idempotencyMock.Setup(i => i.PersistResponseAsync<object, EnrollmentTokenResponse>(
                "identity.branch.enrollment_token.issue", It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<object>(), It.IsAny<EnrollmentTokenResponse>(), It.IsAny<CancellationToken>()))
            .Callback<string, string, Guid?, object, EnrollmentTokenResponse, CancellationToken>((_, key, _, _, resp, _) => idempotencyStore[key] = resp)
            .Returns(Task.CompletedTask);

        var service = new BranchService(
            new BranchRepository(db),
            new BranchEnrollmentRepository(db),
            new Mock<IBranchDefaultLocationSeeder>().Object,
            CreateInMemoryUnitOfWork(db).Object,
            new Mock<IAuditLogger>().Object,
            new Mock<IOutboxService>().Object,
            idempotencyMock.Object,
            tenant,
            CreateAdminUser(orgId, adminId).Object,
            CreateClock(BaseTime).Object,
            CreateRuntimeMode(ErpRuntimeMode.Cloud).Object);

        // 1. Issue token A1 and token B1
        var tokenA1 = (await service.IssueEnrollmentTokenAsync(branchA.BranchId, "idem-a1")).Value!;
        var tokenB1 = (await service.IssueEnrollmentTokenAsync(branchB.BranchId, "idem-b1")).Value!;

        // 2. Issue token A2 on Branch A -> must invalidate A1, NOT B1, NOT active runtime credential
        var tokenA2 = (await service.IssueEnrollmentTokenAsync(branchA.BranchId, "idem-a2")).Value!;

        // 3. Idempotent replay of idem-a2 -> must return A2 and NOT invalidate A2
        var replayA2 = (await service.IssueEnrollmentTokenAsync(branchA.BranchId, "idem-a2")).Value!;
        Assert.Equal(tokenA2.Token, replayA2.Token);

        // Active runtime credential on Branch A must remain untouched before redemption
        var persistedActive = await db.BranchEnrollments.SingleAsync(x => x.EnrollmentId == activeEnrollment.EnrollmentId);
        Assert.NotNull(persistedActive.RuntimeCredentialHash);
        Assert.Equal(BaseTime.AddHours(24), persistedActive.RuntimeCredentialExpiresAt);

        // Redeeming A1 must FAIL with 401 UNAUTHORIZED
        var redeemA1 = await service.RedeemEnrollmentAsync(new RedeemBranchEnrollmentRequest { Token = tokenA1.Token });
        Assert.False(redeemA1.IsSuccess);
        Assert.Equal(ErrorCode.UNAUTHORIZED, redeemA1.ErrorCode);

        // Redeeming B1 must SUCCEED (cross-branch untouched)
        var redeemB1 = await service.RedeemEnrollmentAsync(new RedeemBranchEnrollmentRequest { Token = tokenB1.Token });
        Assert.True(redeemB1.IsSuccess);

        // Redeeming A2 must SUCCEED (and revoke the prior active runtime credential)
        var redeemA2 = await service.RedeemEnrollmentAsync(new RedeemBranchEnrollmentRequest { Token = tokenA2.Token });
        Assert.True(redeemA2.IsSuccess);

        var postRedeemActive = await db.BranchEnrollments.SingleAsync(x => x.EnrollmentId == activeEnrollment.EnrollmentId);
        Assert.Null(postRedeemActive.RuntimeCredentialHash);
    }
}

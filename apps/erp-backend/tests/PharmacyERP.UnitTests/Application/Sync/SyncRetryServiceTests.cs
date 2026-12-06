using PharmacyERP.Application.Extensions;
using PharmacyERP.Application.Features.Sync.Services.Interfaces;

namespace PharmacyERP.UnitTests.Application.Sync;

/// <summary>
/// High-signal unit tests covering Stage 2 Task AH-10 (<see cref="ISyncRetryService"/> / <see cref="SyncRetryService"/>):
/// Cloud-only runtime enforcement, Admin + <c>sync:retry</c> RBAC/scope and branch authorization,
/// strict <c>snake_case</c> validation, head-of-line sequence and <c>CONFLICT</c>-only state transitions,
/// immutable stored payload SHA-256 verification (including PostgreSQL <c>jsonb</c> roundtrip parity),
/// preservation of first terminal <see cref="SyncInbox.ResultCode"/>, deterministic failure rollback + audit
/// persistence, and transient exception propagation.
/// </summary>
public sealed class SyncRetryServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 16, 0, 0, TimeSpan.Zero);

    // =========================================================================
    // 1. Recoverable Conflict Retry Succeeds (Including jsonb Roundtrip Parity)
    // =========================================================================

    [Fact]
    public async Task RetryOperationAsync_RecoverableConflictWithJsonbReorderedPayload_AppliesAdvancesCursorPreservesResultCodeAndAudits()
    {
        var harness = new SyncRetryTestHarness(lastAppliedSequence: 4);

        // Compute canonical SHA-256 hash from sorted, normalized JSON; store a PostgreSQL jsonb-style
        // representation with reordered keys and trailing decimal zero to prove roundtrip hash parity.
        const string canonicalPayload = "{\"amount\":10,\"branch_code\":\"BR-01\",\"quantity\":2.5}";
        const string jsonbRoundtripPayload = "{ \"quantity\": 2.50, \"branch_code\": \"BR-01\", \"amount\": 10.00 }";
        var expectedHash = SyncCanonicalJson.ComputeSha256HexFromCanonicalJson(canonicalPayload);

        var inbox = harness.SeedInbox(
            branchSequence: 5,
            status: SyncProcessingStatus.CONFLICT,
            payloadHash: expectedHash,
            payload: jsonbRoundtripPayload);

        SyncProcessingStatus? statusDuringApply = null;
        SyncResultCode? resultCodeDuringApply = null;
        string? payloadPassedToApplier = null;
        SyncOperationType? expectedTypePassedToApplier = SyncOperationType.POST_INVENTORY_ADJUSTMENT;

        harness.OperationApplier
            .Setup(a => a.ApplyExactFactAsync(
                harness.OrganizationId,
                harness.BranchId,
                inbox.OperationId,
                inbox.PayloadVersion,
                expectedHash,
                It.IsAny<string>(),
                It.IsAny<SyncOperationType?>(),
                It.IsAny<CancellationToken>()))
            .Callback<Guid, Guid, Guid, int, string, string, SyncOperationType?, CancellationToken>(
                (_, _, _, _, _, payloadJson, expectedOpType, _) =>
                {
                    statusDuringApply = inbox.ProcessingStatus;
                    resultCodeDuringApply = inbox.ResultCode;
                    payloadPassedToApplier = payloadJson;
                    expectedTypePassedToApplier = expectedOpType;
                })
            .ReturnsAsync(SyncOperationApplyResult.Applied(SyncOperationType.COMPLETE_SALES_ORDER));

        var result = await harness.Service.RetryOperationAsync(
            inbox.OperationId,
            new RetrySyncOperationRequest("  Missing product catalog entry synced to Cloud  "));

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);
        Assert.Equal(inbox.OperationId, result.Value!.OperationId);
        Assert.Equal(5L, result.Value.BranchSequence);
        Assert.Equal(SyncDeliveryOutcome.APPLIED, result.Value.Status);
        Assert.Null(result.Value.ExpectedNextSequence);
        Assert.Null(result.Value.ConflictCode);
        Assert.Null(result.Value.Message);
        Assert.Empty(result.Value.Details);

        // Verify exact transition CONFLICT -> RECEIVED during apply, then APPLIED while preserving immutable ResultCode = CONFLICT.
        Assert.Equal(SyncProcessingStatus.RECEIVED, statusDuringApply);
        Assert.Equal(SyncResultCode.CONFLICT, resultCodeDuringApply);
        Assert.Equal(jsonbRoundtripPayload, payloadPassedToApplier);
        Assert.Null(expectedTypePassedToApplier);

        Assert.Equal(SyncProcessingStatus.APPLIED, inbox.ProcessingStatus);
        Assert.Equal(SyncResultCode.CONFLICT, inbox.ResultCode);
        Assert.Equal(5L, harness.Cursor.LastAppliedSequence);

        // Verify exact transaction boundaries (single atomic commit, zero rollbacks).
        harness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        harness.UnitOfWork.Verify(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        harness.UnitOfWork.Verify(u => u.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);

        // Verify SYNC_RETRY_SUCCEEDED audit trail with operator reason and default USER actor (actorTypeOverride: null).
        var audit = Assert.Single(harness.CapturedAudits);
        Assert.Equal("SYNC_RETRY_SUCCEEDED", audit.Action);
        Assert.Equal("integration", audit.EntitySchema);
        Assert.Equal("SYNC_INBOX", audit.EntityName);
        Assert.Equal(inbox.OperationId, audit.EntityId);
        Assert.Equal(harness.BranchId, audit.BranchId);
        Assert.Null(audit.ActorTypeOverride);

        using var beforeDoc = JsonDocument.Parse(AuditLogger.SerializeAuditPayload(audit.BeforeData)!);
        Assert.Equal("CONFLICT", beforeDoc.RootElement.GetProperty("ProcessingStatus").GetString());
        Assert.Equal("CONFLICT", beforeDoc.RootElement.GetProperty("ResultCode").GetString());
        Assert.Equal(4L, beforeDoc.RootElement.GetProperty("LastAppliedSequence").GetInt64());

        using var afterDoc = JsonDocument.Parse(AuditLogger.SerializeAuditPayload(audit.AfterData)!);
        Assert.Equal("APPLIED", afterDoc.RootElement.GetProperty("ProcessingStatus").GetString());
        Assert.Equal("CONFLICT", afterDoc.RootElement.GetProperty("ResultCode").GetString());
        Assert.Equal(5L, afterDoc.RootElement.GetProperty("LastAppliedSequence").GetInt64());
        Assert.Equal("COMPLETE_SALES_ORDER", afterDoc.RootElement.GetProperty("OperationType").GetString());
        Assert.Equal("Missing product catalog entry synced to Cloud", afterDoc.RootElement.GetProperty("Reason").GetString());
    }

    // =========================================================================
    // 2. Irreparable / Tampered Payload Hash Mismatch & Corrupted Non-JSON
    // =========================================================================

    [Theory]
    [InlineData("{\"amount\":999,\"branch_code\":\"BR-01\"}", true)]
    [InlineData("{corrupted-non-json-payload", false)]
    public async Task RetryOperationAsync_TamperedOrCorruptedStoredPayload_AuditsFailureKeepsConflictAndDoesNotInvokeApplier(
        string storedPayload,
        bool expectsComputedHash)
    {
        var harness = new SyncRetryTestHarness(lastAppliedSequence: 2);
        var originalHash = SyncCanonicalJson.ComputeSha256HexFromJson("{\"amount\":10,\"branch_code\":\"BR-01\"}");

        var inbox = harness.SeedInbox(
            branchSequence: 3,
            status: SyncProcessingStatus.CONFLICT,
            payloadHash: originalHash,
            payload: storedPayload);

        var result = await harness.Service.RetryOperationAsync(
            inbox.OperationId,
            new RetrySyncOperationRequest("  Verify payload integrity before retry  "));

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);
        Assert.Equal(inbox.OperationId, result.Value!.OperationId);
        Assert.Equal(3L, result.Value.BranchSequence);
        Assert.Equal(SyncDeliveryOutcome.CONFLICT, result.Value.Status);
        Assert.Equal(3L, result.Value.ExpectedNextSequence);
        Assert.Equal("IRREPARABLE_PAYLOAD_HASH_MISMATCH", result.Value.ConflictCode);
        Assert.False(string.IsNullOrWhiteSpace(result.Value.Message));
        Assert.Empty(result.Value.Details);

        // Applier must NEVER run; inbox remains CONFLICT; cursor must NOT advance.
        harness.OperationApplier.Verify(
            a => a.ApplyExactFactAsync(
                It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<int>(),
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<SyncOperationType?>(), It.IsAny<CancellationToken>()),
            Times.Never);
        Assert.Equal(SyncProcessingStatus.CONFLICT, inbox.ProcessingStatus);
        Assert.Equal(SyncResultCode.CONFLICT, inbox.ResultCode);
        Assert.Equal(2L, harness.Cursor.LastAppliedSequence);

        // Single transaction committed containing the SYNC_RETRY_FAILED audit record.
        harness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        harness.UnitOfWork.Verify(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        harness.UnitOfWork.Verify(u => u.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);

        var audit = Assert.Single(harness.CapturedAudits);
        Assert.Equal("SYNC_RETRY_FAILED", audit.Action);
        Assert.Equal("integration", audit.EntitySchema);
        Assert.Equal("SYNC_INBOX", audit.EntityName);
        Assert.Equal(inbox.OperationId, audit.EntityId);
        Assert.Equal(harness.BranchId, audit.BranchId);
        Assert.Null(audit.ActorTypeOverride);

        using var afterDoc = JsonDocument.Parse(AuditLogger.SerializeAuditPayload(audit.AfterData)!);
        Assert.Equal("IRREPARABLE_PAYLOAD_HASH_MISMATCH", afterDoc.RootElement.GetProperty("ConflictCode").GetString());
        Assert.Equal("Verify payload integrity before retry", afterDoc.RootElement.GetProperty("Reason").GetString());
        Assert.Equal(originalHash, afterDoc.RootElement.GetProperty("StoredPayloadHash").GetString());
        Assert.Equal(3L, afterDoc.RootElement.GetProperty("ExpectedNextSequence").GetInt64());
        Assert.Equal(expectsComputedHash, afterDoc.RootElement.TryGetProperty("ComputedPayloadHash", out var computedHashElement));
        if (expectsComputedHash)
        {
            Assert.Equal(SyncCanonicalJson.ComputeSha256HexFromJson(storedPayload), computedHashElement.GetString());
        }
    }

    // =========================================================================
    // 3. Unresolved Conflict Returned by ApplyExactFactAsync
    // =========================================================================

    [Fact]
    public async Task RetryOperationAsync_UnresolvedConflictFromApplier_RollsBackBusinessTxAndCommitsFailureAuditInFreshTx()
    {
        var harness = new SyncRetryTestHarness(lastAppliedSequence: 7);
        var inbox = harness.SeedInbox(branchSequence: 8, status: SyncProcessingStatus.CONFLICT);

        var conflictDetails = new[] { new ApiErrorDetailDto("product_id", "Product does not exist in Cloud.") };
        harness.OperationApplier
            .Setup(a => a.ApplyExactFactAsync(
                harness.OrganizationId,
                harness.BranchId,
                inbox.OperationId,
                inbox.PayloadVersion,
                inbox.PayloadHash,
                inbox.Payload,
                null,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(SyncOperationApplyResult.Conflict(
                "REFERENCE_NOT_FOUND",
                "Referenced product is still missing in Cloud.",
                SyncOperationType.POST_INVENTORY_ADJUSTMENT,
                conflictDetails));

        var result = await harness.Service.RetryOperationAsync(
            inbox.OperationId,
            new RetrySyncOperationRequest("Retry after master catalog pull"));

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);
        Assert.Equal(inbox.OperationId, result.Value!.OperationId);
        Assert.Equal(8L, result.Value.BranchSequence);
        Assert.Equal(SyncDeliveryOutcome.CONFLICT, result.Value.Status);
        Assert.Equal(8L, result.Value.ExpectedNextSequence);
        Assert.Equal("REFERENCE_NOT_FOUND", result.Value.ConflictCode);
        Assert.Equal("Referenced product is still missing in Cloud.", result.Value.Message);
        Assert.Single(result.Value.Details);
        Assert.Equal("product_id", result.Value.Details[0].Field);

        // Inbox status remains CONFLICT, ResultCode stays CONFLICT, cursor stays at 7.
        Assert.Equal(SyncProcessingStatus.CONFLICT, inbox.ProcessingStatus);
        Assert.Equal(SyncResultCode.CONFLICT, inbox.ResultCode);
        Assert.Equal(7L, harness.Cursor.LastAppliedSequence);

        // Main tx rolled back + fresh audit tx committed.
        harness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Exactly(2));
        harness.UnitOfWork.Verify(u => u.RollbackTransactionAsync(CancellationToken.None), Times.Once);
        harness.UnitOfWork.Verify(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);

        var audit = Assert.Single(harness.CapturedAudits);
        Assert.Equal("SYNC_RETRY_FAILED", audit.Action);
        Assert.Equal("integration", audit.EntitySchema);
        Assert.Equal("SYNC_INBOX", audit.EntityName);
        Assert.Equal(inbox.OperationId, audit.EntityId);
        Assert.Equal(harness.BranchId, audit.BranchId);
        Assert.Null(audit.ActorTypeOverride);

        using var afterDoc = JsonDocument.Parse(AuditLogger.SerializeAuditPayload(audit.AfterData)!);
        Assert.Equal("CONFLICT", afterDoc.RootElement.GetProperty("ProcessingStatus").GetString());
        Assert.Equal("CONFLICT", afterDoc.RootElement.GetProperty("ResultCode").GetString());
        Assert.Equal(7L, afterDoc.RootElement.GetProperty("LastAppliedSequence").GetInt64());
        Assert.Equal(8L, afterDoc.RootElement.GetProperty("ExpectedNextSequence").GetInt64());
        Assert.Equal("REFERENCE_NOT_FOUND", afterDoc.RootElement.GetProperty("ConflictCode").GetString());
        Assert.Equal("Retry after master catalog pull", afterDoc.RootElement.GetProperty("Reason").GetString());
    }

    // =========================================================================
    // 4. Deterministic DB/Domain Exception During Apply or Commit (SQLSTATE 23503)
    // =========================================================================

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RetryOperationAsync_DeterministicPostgres23503DuringApplyOrCommit_RollsBackAuditsFailureAndReturnsConflict(
        bool throwDuringCommit)
    {
        var harness = new SyncRetryTestHarness(lastAppliedSequence: 10);
        var inbox = harness.SeedInbox(branchSequence: 11, status: SyncProcessingStatus.CONFLICT);

        var fkException = new DbUpdateException(
            "Foreign key violation",
            new FakePostgresException("23503", "insert violates foreign key constraint"));

        if (throwDuringCommit)
        {
            harness.OperationApplier
                .Setup(a => a.ApplyExactFactAsync(
                    harness.OrganizationId, harness.BranchId, inbox.OperationId,
                    inbox.PayloadVersion, inbox.PayloadHash, inbox.Payload, null, It.IsAny<CancellationToken>()))
                .ReturnsAsync(SyncOperationApplyResult.Applied(SyncOperationType.POST_SALES_RETURN));

            // Fail 1st commit (business tx) with 23503, then allow 2nd commit (audit-only tx) to succeed.
            harness.OnCommitAttempt = attempt => attempt == 1 ? fkException : null;
        }
        else
        {
            harness.OperationApplier
                .Setup(a => a.ApplyExactFactAsync(
                    harness.OrganizationId, harness.BranchId, inbox.OperationId,
                    inbox.PayloadVersion, inbox.PayloadHash, inbox.Payload, null, It.IsAny<CancellationToken>()))
                .ThrowsAsync(fkException);
        }

        var result = await harness.Service.RetryOperationAsync(
            inbox.OperationId,
            new RetrySyncOperationRequest("Retry return after parent invoice check"));

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);
        Assert.Equal(inbox.OperationId, result.Value!.OperationId);
        Assert.Equal(11L, result.Value.BranchSequence);
        Assert.Equal(SyncDeliveryOutcome.CONFLICT, result.Value.Status);
        Assert.Equal(11L, result.Value.ExpectedNextSequence);
        Assert.Equal("REFERENCE_NOT_FOUND", result.Value.ConflictCode);
        Assert.False(string.IsNullOrWhiteSpace(result.Value.Message));

        if (!throwDuringCommit)
        {
            Assert.Equal(SyncProcessingStatus.CONFLICT, inbox.ProcessingStatus);
            Assert.Equal(10L, harness.Cursor.LastAppliedSequence);
        }

        // Main tx rolled back + fresh audit-only tx opened and committed.
        harness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Exactly(2));
        harness.UnitOfWork.Verify(u => u.RollbackTransactionAsync(CancellationToken.None), Times.Once);

        var expectedCommitCalls = throwDuringCommit ? 2 : 1;
        harness.UnitOfWork.Verify(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Exactly(expectedCommitCalls));

        // Verify failure audit recorded with pre-rollback LastAppliedSequence (10) and CONFLICT status.
        var failureAudit = Assert.Single(harness.CapturedAudits, a => a.Action == "SYNC_RETRY_FAILED");
        Assert.Equal("integration", failureAudit.EntitySchema);
        Assert.Equal("SYNC_INBOX", failureAudit.EntityName);
        Assert.Equal(inbox.OperationId, failureAudit.EntityId);
        Assert.Equal(harness.BranchId, failureAudit.BranchId);
        Assert.Null(failureAudit.ActorTypeOverride);

        using var afterDoc = JsonDocument.Parse(AuditLogger.SerializeAuditPayload(failureAudit.AfterData)!);
        Assert.Equal("CONFLICT", afterDoc.RootElement.GetProperty("ProcessingStatus").GetString());
        Assert.Equal(10L, afterDoc.RootElement.GetProperty("LastAppliedSequence").GetInt64());
        Assert.Equal(11L, afterDoc.RootElement.GetProperty("ExpectedNextSequence").GetInt64());
        Assert.Equal("REFERENCE_NOT_FOUND", afterDoc.RootElement.GetProperty("ConflictCode").GetString());
        Assert.Equal("Retry return after parent invoice check", afterDoc.RootElement.GetProperty("Reason").GetString());

        if (throwDuringCommit)
        {
            Assert.Equal("POST_SALES_RETURN", afterDoc.RootElement.GetProperty("OperationType").GetString());
        }
    }

    [Theory]
    [InlineData(false)] // IAuditLogger.LogAsync throws deterministic 23503 (0 CommitTransactionAsync calls)
    [InlineData(true)]  // CommitTransactionAsync throws deterministic 23503 (1 CommitTransactionAsync attempt)
    public async Task RetryOperationAsync_RecoveryAuditThrowsDeterministic23503_PropagatesWithoutDuplicateRollbackOrThirdTransaction(
        bool throwOnCommit)
    {
        var harness = new SyncRetryTestHarness(lastAppliedSequence: 7);
        var inbox = harness.SeedInbox(branchSequence: 8, status: SyncProcessingStatus.CONFLICT);

        harness.OperationApplier
            .Setup(a => a.ApplyExactFactAsync(
                harness.OrganizationId, harness.BranchId, inbox.OperationId,
                inbox.PayloadVersion, inbox.PayloadHash, inbox.Payload, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(SyncOperationApplyResult.Conflict(
                "REFERENCE_NOT_FOUND",
                "Referenced product is still missing in Cloud.",
                SyncOperationType.POST_INVENTORY_ADJUSTMENT));

        var auditFkException = new DbUpdateException(
            "Audit FK violation",
            new FakePostgresException("23503", "insert on AUDIT_LOG violates foreign key constraint"));

        if (throwOnCommit)
        {
            // Fail Transaction #2 (recovery failure audit commit) with a deterministic PostgreSQL 23503 exception.
            harness.OnCommitAttempt = _ => auditFkException;
        }
        else
        {
            // Fail Transaction #2 during IAuditLogger.LogAsync before CommitTransactionAsync is reached.
            harness.AuditLogger
                .Setup(a => a.LogAsync(
                    It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<Guid>(),
                    It.IsAny<object?>(), It.IsAny<object?>(), It.IsAny<Guid?>(), It.IsAny<AuditActorType?>(),
                    It.IsAny<string?>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(auditFkException);
        }

        await Assert.ThrowsAsync<DbUpdateException>(() =>
            harness.Service.RetryOperationAsync(
                inbox.OperationId,
                new RetrySyncOperationRequest("Retry after catalog fix")));

        // Transaction #1 rolled back once + Transaction #2 rolled back once; NO 3rd transaction or duplicate audit write.
        harness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Exactly(2));
        harness.UnitOfWork.Verify(u => u.RollbackTransactionAsync(CancellationToken.None), Times.Exactly(2));
        harness.UnitOfWork.Verify(
            u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()),
            throwOnCommit ? Times.Once() : Times.Never());
        harness.AuditLogger.Verify(
            a => a.LogAsync(
                "SYNC_RETRY_FAILED", "integration", "SYNC_INBOX", inbox.OperationId,
                It.IsAny<object?>(), It.IsAny<object?>(), harness.BranchId, null, null, It.IsAny<CancellationToken>()),
            Times.Once);
    }

    // =========================================================================
    // 5. Transient Exceptions Propagate Without Writing Recovery Audit Tx
    // =========================================================================

    [Fact]
    public async Task RetryOperationAsync_TransientDeadlockConcurrencyOrCancellation_RollsBackAndPropagatesWithNoAuditTx()
    {
        // Case A: PostgreSQL 40P01 deadlock during ApplyExactFactAsync
        var harnessDeadlock = new SyncRetryTestHarness(lastAppliedSequence: 1);
        var inboxDeadlock = harnessDeadlock.SeedInbox(branchSequence: 2, status: SyncProcessingStatus.CONFLICT);
        harnessDeadlock.OperationApplier
            .Setup(a => a.ApplyExactFactAsync(
                It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<int>(),
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<SyncOperationType?>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new DbUpdateException("Deadlock", new FakePostgresException("40P01", "deadlock detected")));

        await Assert.ThrowsAsync<DbUpdateException>(() =>
            harnessDeadlock.Service.RetryOperationAsync(inboxDeadlock.OperationId, new RetrySyncOperationRequest("Retry after fix")));

        harnessDeadlock.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        harnessDeadlock.UnitOfWork.Verify(u => u.RollbackTransactionAsync(CancellationToken.None), Times.Once);
        harnessDeadlock.UnitOfWork.Verify(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
        Assert.Empty(harnessDeadlock.CapturedAudits);

        // Case B: OperationCanceledException during CommitTransactionAsync
        var harnessCanceled = new SyncRetryTestHarness(lastAppliedSequence: 1);
        var inboxCanceled = harnessCanceled.SeedInbox(branchSequence: 2, status: SyncProcessingStatus.CONFLICT);
        harnessCanceled.OperationApplier
            .Setup(a => a.ApplyExactFactAsync(
                It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<int>(),
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<SyncOperationType?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(SyncOperationApplyResult.Applied(SyncOperationType.POST_INVENTORY_ADJUSTMENT));
        harnessCanceled.OnCommitAttempt = _ => new OperationCanceledException("Caller disconnected");

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            harnessCanceled.Service.RetryOperationAsync(inboxCanceled.OperationId, new RetrySyncOperationRequest("Retry after fix")));

        harnessCanceled.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        harnessCanceled.UnitOfWork.Verify(u => u.RollbackTransactionAsync(CancellationToken.None), Times.Once);
        Assert.DoesNotContain(harnessCanceled.CapturedAudits, a => a.Action == "SYNC_RETRY_FAILED");

        // Case C: DbUpdateConcurrencyException during ApplyExactFactAsync
        var harnessConcurrency = new SyncRetryTestHarness(lastAppliedSequence: 1);
        var inboxConcurrency = harnessConcurrency.SeedInbox(branchSequence: 2, status: SyncProcessingStatus.CONFLICT);
        harnessConcurrency.OperationApplier
            .Setup(a => a.ApplyExactFactAsync(
                It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<int>(),
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<SyncOperationType?>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new DbUpdateConcurrencyException("Stale row_version"));

        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() =>
            harnessConcurrency.Service.RetryOperationAsync(inboxConcurrency.OperationId, new RetrySyncOperationRequest("Retry after fix")));

        harnessConcurrency.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        harnessConcurrency.UnitOfWork.Verify(u => u.RollbackTransactionAsync(CancellationToken.None), Times.Once);
        Assert.Empty(harnessConcurrency.CapturedAudits);
    }

    // =========================================================================
    // 6. Validation Failures (422 VALIDATION_ERROR with strict snake_case fields)
    // =========================================================================

    [Fact]
    public async Task RetryOperationAsync_InvalidReasonOrEmptyOperationId_Returns422WithExactSnakeCaseFieldsWithoutOpeningTx()
    {
        var validOperationId = Guid.NewGuid();

        var invalidReasonCases = new RetrySyncOperationRequest?[]
        {
            null,
            new RetrySyncOperationRequest(string.Empty),
            new RetrySyncOperationRequest("   "),
            new RetrySyncOperationRequest("ab"),
            new RetrySyncOperationRequest("  ab  "),
            new RetrySyncOperationRequest(new string('x', 501))
        };

        foreach (var badRequest in invalidReasonCases)
        {
            var harness = new SyncRetryTestHarness();
            var result = await harness.Service.RetryOperationAsync(validOperationId, badRequest!);

            Assert.False(result.IsSuccess);
            Assert.Equal(ErrorCode.VALIDATION_ERROR, result.ErrorCode);
            Assert.NotNull(result.ErrorDetails);
            Assert.Contains(result.ErrorDetails!, d => d.Field == "reason");
            harness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
        }

        // Guid.Empty operationId + valid reason -> field "operation_id"
        var emptyOpHarness = new SyncRetryTestHarness();
        var emptyOpResult = await emptyOpHarness.Service.RetryOperationAsync(
            Guid.Empty,
            new RetrySyncOperationRequest("Valid retry reason"));

        Assert.False(emptyOpResult.IsSuccess);
        Assert.Equal(ErrorCode.VALIDATION_ERROR, emptyOpResult.ErrorCode);
        Assert.NotNull(emptyOpResult.ErrorDetails);
        Assert.Single(emptyOpResult.ErrorDetails!);
        Assert.Equal("operation_id", emptyOpResult.ErrorDetails![0].Field);
        emptyOpHarness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);

        // Both Guid.Empty operationId AND short reason -> both "operation_id" and "reason"
        var bothInvalidHarness = new SyncRetryTestHarness();
        var bothInvalidResult = await bothInvalidHarness.Service.RetryOperationAsync(
            Guid.Empty,
            new RetrySyncOperationRequest("no"));

        Assert.False(bothInvalidResult.IsSuccess);
        Assert.Equal(ErrorCode.VALIDATION_ERROR, bothInvalidResult.ErrorCode);
        Assert.NotNull(bothInvalidResult.ErrorDetails);
        Assert.Contains(bothInvalidResult.ErrorDetails!, d => d.Field == "operation_id");
        Assert.Contains(bothInvalidResult.ErrorDetails!, d => d.Field == "reason");
        bothInvalidHarness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    // =========================================================================
    // 7. Runtime Mode Guard & Authorization Guards (404 / 401 / 403 / 403 Branch)
    // =========================================================================

    [Fact]
    public async Task RetryOperationAsync_RuntimeModeAndAuthzGuards_ReturnExactErrorCodesAndRespectLockOrder()
    {
        var operationId = Guid.NewGuid();
        var request = new RetrySyncOperationRequest("Valid retry reason");

        // 7a. BranchLocal runtime -> 404 NOT_FOUND, zero DB calls
        var branchLocalHarness = new SyncRetryTestHarness(runtimeMode: ErpRuntimeMode.BranchLocal);
        var branchLocalResult = await branchLocalHarness.Service.RetryOperationAsync(operationId, request);
        Assert.False(branchLocalResult.IsSuccess);
        Assert.Equal(ErrorCode.NOT_FOUND, branchLocalResult.ErrorCode);
        Assert.Equal(ErrorMessages.CloudOnlyOperationUnavailable, branchLocalResult.ErrorMessage);
        branchLocalHarness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);

        // 7b. Unbound tenant -> 401 UNAUTHORIZED, zero DB calls
        var unboundTenantHarness = new SyncRetryTestHarness(bindTenant: false);
        var unboundResult = await unboundTenantHarness.Service.RetryOperationAsync(operationId, request);
        Assert.False(unboundResult.IsSuccess);
        Assert.Equal(ErrorCode.UNAUTHORIZED, unboundResult.ErrorCode);
        unboundTenantHarness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);

        // 7c. Unauthenticated user -> 401 UNAUTHORIZED, zero DB calls
        var unauthHarness = new SyncRetryTestHarness(isAuthenticated: false);
        var unauthResult = await unauthHarness.Service.RetryOperationAsync(operationId, request);
        Assert.False(unauthResult.IsSuccess);
        Assert.Equal(ErrorCode.UNAUTHORIZED, unauthResult.ErrorCode);
        unauthHarness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);

        // 7c2. Authenticated principal missing OrganizationId claim -> 403 FORBIDDEN, zero DB calls
        var missingUserOrgHarness = new SyncRetryTestHarness(includeUserOrganizationId: false);
        var missingUserOrgResult = await missingUserOrgHarness.Service.RetryOperationAsync(operationId, request);
        Assert.False(missingUserOrgResult.IsSuccess);
        Assert.Equal(ErrorCode.FORBIDDEN, missingUserOrgResult.ErrorCode);
        missingUserOrgHarness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);

        // 7d. Cross-tenant mismatch -> 403 FORBIDDEN, zero DB calls
        var crossTenantHarness = new SyncRetryTestHarness(userOrganizationIdOverride: Guid.NewGuid());
        var crossTenantResult = await crossTenantHarness.Service.RetryOperationAsync(operationId, request);
        Assert.False(crossTenantResult.IsSuccess);
        Assert.Equal(ErrorCode.FORBIDDEN, crossTenantResult.ErrorCode);
        crossTenantHarness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);

        // 7e. Non-Admin roles (Pharmacist / Cashier) even with sync:retry scope -> 403 FORBIDDEN, zero DB calls
        foreach (var nonAdminRole in new[] { nameof(UserRole.Pharmacist), nameof(UserRole.Cashier) })
        {
            var nonAdminHarness = new SyncRetryTestHarness(role: nonAdminRole, scopes: new[] { "sync:retry" });
            var nonAdminResult = await nonAdminHarness.Service.RetryOperationAsync(operationId, request);
            Assert.False(nonAdminResult.IsSuccess);
            Assert.Equal(ErrorCode.FORBIDDEN, nonAdminResult.ErrorCode);
            nonAdminHarness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
        }

        // 7f. Admin missing sync:retry scope (or wrong case) -> 403 FORBIDDEN, zero DB calls
        foreach (var badScopes in new[] { Array.Empty<string>(), new[] { "sync:read" }, new[] { "SYNC:RETRY" } })
        {
            var missingScopeHarness = new SyncRetryTestHarness(role: nameof(UserRole.Admin), scopes: badScopes);
            var missingScopeResult = await missingScopeHarness.Service.RetryOperationAsync(operationId, request);
            Assert.False(missingScopeResult.IsSuccess);
            Assert.Equal(ErrorCode.FORBIDDEN, missingScopeResult.ErrorCode);
            missingScopeHarness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
        }

        // 7g. Unauthorized branch -> 403 FORBIDDEN_BRANCH with rollback BEFORE acquiring cursor lock!
        var forbiddenBranchHarness = new SyncRetryTestHarness(canAccessBranch: false);
        var inbox = forbiddenBranchHarness.SeedInbox(branchSequence: 1, status: SyncProcessingStatus.CONFLICT);
        var forbiddenBranchResult = await forbiddenBranchHarness.Service.RetryOperationAsync(inbox.OperationId, request);

        Assert.False(forbiddenBranchResult.IsSuccess);
        Assert.Equal(ErrorCode.FORBIDDEN_BRANCH, forbiddenBranchResult.ErrorCode);
        forbiddenBranchHarness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        forbiddenBranchHarness.UnitOfWork.Verify(u => u.RollbackTransactionAsync(CancellationToken.None), Times.Once);
        forbiddenBranchHarness.UnitOfWork.Verify(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
        forbiddenBranchHarness.CursorRepository.Verify(
            r => r.GetOrCreateForUpdateAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    // =========================================================================
    // 8. Missing SYNC_INBOX Row -> 404 NOT_FOUND with Clean Rollback
    // =========================================================================

    [Fact]
    public async Task RetryOperationAsync_MissingInboxRow_Returns404NotFoundAndRollsBackWithoutLockingCursor()
    {
        var harness = new SyncRetryTestHarness();
        var missingOperationId = Guid.NewGuid();

        var result = await harness.Service.RetryOperationAsync(
            missingOperationId,
            new RetrySyncOperationRequest("Retry missing operation"));

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.NOT_FOUND, result.ErrorCode);
        harness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        harness.UnitOfWork.Verify(u => u.RollbackTransactionAsync(CancellationToken.None), Times.Once);
        harness.UnitOfWork.Verify(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
        harness.CursorRepository.Verify(
            r => r.GetOrCreateForUpdateAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    // =========================================================================
    // 9. Non-CONFLICT Processing Statuses -> 409 INVALID_STATE_TRANSITION
    // =========================================================================

    [Theory]
    [InlineData(SyncProcessingStatus.APPLIED)]
    [InlineData(SyncProcessingStatus.RECEIVED)]
    [InlineData(SyncProcessingStatus.FAILED)]
    public async Task RetryOperationAsync_NonConflictStatus_Returns409InvalidStateTransitionAndRollsBack(
        SyncProcessingStatus currentStatus)
    {
        var harness = new SyncRetryTestHarness(lastAppliedSequence: 0);
        var inbox = harness.SeedInbox(branchSequence: 1, status: currentStatus);

        var result = await harness.Service.RetryOperationAsync(
            inbox.OperationId,
            new RetrySyncOperationRequest("Attempt retry on non-conflict operation"));

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.INVALID_STATE_TRANSITION, result.ErrorCode);
        Assert.Equal(currentStatus, inbox.ProcessingStatus);
        Assert.Equal(0L, harness.Cursor.LastAppliedSequence);

        harness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        harness.UnitOfWork.Verify(u => u.RollbackTransactionAsync(CancellationToken.None), Times.Once);
        harness.UnitOfWork.Verify(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
        harness.OperationApplier.Verify(
            a => a.ApplyExactFactAsync(
                It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<int>(),
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<SyncOperationType?>(), It.IsAny<CancellationToken>()),
            Times.Never);
        Assert.Empty(harness.CapturedAudits);
    }

    // =========================================================================
    // 10. Non-Head Branch Sequence -> 409 INVALID_STATE_TRANSITION
    // =========================================================================

    [Theory]
    [InlineData(5L, 5L)] // Already behind head (BranchSequence < LastAppliedSequence + 1)
    [InlineData(5L, 3L)] // Even further behind head
    [InlineData(5L, 7L)] // Ahead of head (BranchSequence > LastAppliedSequence + 1)
    public async Task RetryOperationAsync_NonHeadSequence_Returns409InvalidStateTransitionAndRollsBack(
        long lastAppliedSequence,
        long inboxBranchSequence)
    {
        var harness = new SyncRetryTestHarness(lastAppliedSequence: lastAppliedSequence);
        var inbox = harness.SeedInbox(branchSequence: inboxBranchSequence, status: SyncProcessingStatus.CONFLICT);

        var result = await harness.Service.RetryOperationAsync(
            inbox.OperationId,
            new RetrySyncOperationRequest("Attempt out-of-order retry"));

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.INVALID_STATE_TRANSITION, result.ErrorCode);
        Assert.Equal(SyncProcessingStatus.CONFLICT, inbox.ProcessingStatus);
        Assert.Equal(lastAppliedSequence, harness.Cursor.LastAppliedSequence);

        harness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        harness.UnitOfWork.Verify(u => u.RollbackTransactionAsync(CancellationToken.None), Times.Once);
        harness.UnitOfWork.Verify(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
        harness.OperationApplier.Verify(
            a => a.ApplyExactFactAsync(
                It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<int>(),
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<SyncOperationType?>(), It.IsAny<CancellationToken>()),
            Times.Never);
        Assert.Empty(harness.CapturedAudits);
    }

    // =========================================================================
    // 11. DI Wiring Verification
    // =========================================================================

    [Fact]
    public void AddSyncApplicationServices_RegistersISyncRetryServiceAsScoped()
    {
        var services = new ServiceCollection();
        services.AddSyncApplicationServices();

        var descriptor = Assert.Single(services, d => d.ServiceType == typeof(ISyncRetryService));
        Assert.Equal(typeof(SyncRetryService), descriptor.ImplementationType);
        Assert.Equal(ServiceLifetime.Scoped, descriptor.Lifetime);
    }

    // =========================================================================
    // Test Harness & Helpers
    // =========================================================================

    private sealed class SyncRetryTestHarness
    {
        private readonly Dictionary<Guid, SyncInbox> _inboxes = new();
        private int _commitAttemptCount;

        public Guid OrganizationId { get; } = Guid.NewGuid();
        public Guid BranchId { get; } = Guid.NewGuid();
        public SyncBranchCursor Cursor { get; }
        public Mock<ISyncInboxRepository> InboxRepository { get; } = new();
        public Mock<ISyncBranchCursorRepository> CursorRepository { get; } = new();
        public Mock<ISyncOperationApplier> OperationApplier { get; } = new();
        public Mock<IAuditLogger> AuditLogger { get; } = new();
        public Mock<IUnitOfWork> UnitOfWork { get; } = new();
        public Mock<ITenantContext> TenantContext { get; } = new();
        public Mock<ICurrentUser> CurrentUser { get; } = new();
        public Mock<IRuntimeModeProvider> RuntimeMode { get; } = new();
        public List<CapturedAuditCall> CapturedAudits { get; } = new();
        public Func<int, Exception?>? OnCommitAttempt { get; set; }
        public SyncRetryService Service { get; }

        public SyncRetryTestHarness(
            long lastAppliedSequence = 0,
            ErpRuntimeMode runtimeMode = ErpRuntimeMode.Cloud,
            bool bindTenant = true,
            bool isAuthenticated = true,
            bool includeUserOrganizationId = true,
            Guid? userOrganizationIdOverride = null,
            string role = nameof(UserRole.Admin),
            IEnumerable<string>? scopes = null,
            bool canAccessBranch = true)
        {
            Cursor = SyncBranchCursor.CreateInitial(OrganizationId, BranchId);
            for (var sequence = 1L; sequence <= lastAppliedSequence; sequence++)
            {
                Cursor.AdvanceAppliedSequence(sequence);
            }

            RuntimeMode.SetupGet(r => r.CurrentMode).Returns(runtimeMode);

            TenantContext.SetupGet(t => t.IsTenantBound).Returns(bindTenant);
            TenantContext.SetupGet(t => t.OrganizationId).Returns(bindTenant ? OrganizationId : null);

            var scopeSet = new HashSet<string>(scopes ?? new[] { "sync:retry" }, StringComparer.Ordinal);
            CurrentUser.SetupGet(u => u.IsAuthenticated).Returns(isAuthenticated);
            CurrentUser.SetupGet(u => u.UserId).Returns(Guid.NewGuid());
            CurrentUser.SetupGet(u => u.OrganizationId).Returns(
                includeUserOrganizationId ? (userOrganizationIdOverride ?? OrganizationId) : null);
            CurrentUser.SetupGet(u => u.Role).Returns(role);
            CurrentUser.SetupGet(u => u.Scopes).Returns(scopeSet);
            CurrentUser.Setup(u => u.CanAccessBranch(It.IsAny<Guid>())).Returns(canAccessBranch);

            InboxRepository
                .Setup(r => r.GetByOperationIdAsync(OrganizationId, It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((Guid _, Guid opId, CancellationToken _) =>
                    _inboxes.TryGetValue(opId, out var existing) ? existing : null);
            InboxRepository
                .Setup(r => r.GetBranchIdReadOnlyAsync(OrganizationId, It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((Guid _, Guid opId, CancellationToken _) =>
                    _inboxes.TryGetValue(opId, out var existing) ? existing.BranchId : null);

            CursorRepository
                .Setup(r => r.GetOrCreateForUpdateAsync(OrganizationId, BranchId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(Cursor);

            AuditLogger
                .Setup(a => a.LogAsync(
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
                .Callback<string, string, string, Guid, object?, object?, Guid?, AuditActorType?, string?, CancellationToken>(
                    (action, schema, entityName, entityId, beforeData, afterData, branchId, actorTypeOverride, sourcePromptId, _) =>
                    {
                        CapturedAudits.Add(new CapturedAuditCall(
                            action, schema, entityName, entityId, beforeData, afterData, branchId, actorTypeOverride, sourcePromptId));
                    })
                .Returns(Task.CompletedTask);

            UnitOfWork
                .Setup(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()))
                .Returns(() =>
                {
                    _commitAttemptCount++;
                    var configuredException = OnCommitAttempt?.Invoke(_commitAttemptCount);
                    return configuredException is not null
                        ? Task.FromException(configuredException)
                        : Task.CompletedTask;
                });

            Service = new SyncRetryService(
                InboxRepository.Object,
                CursorRepository.Object,
                OperationApplier.Object,
                AuditLogger.Object,
                UnitOfWork.Object,
                TenantContext.Object,
                CurrentUser.Object,
                RuntimeMode.Object);
        }

        public SyncInbox SeedInbox(
            long branchSequence,
            SyncProcessingStatus status,
            string? payloadHash = null,
            string? payload = null)
        {
            var resolvedPayload = payload ?? "{\"invoice_id\":\"11111111-1111-1111-1111-111111111111\",\"total\":42.5}";
            var resolvedHash = payloadHash ?? SyncCanonicalJson.ComputeSha256HexFromJson(resolvedPayload);

            var inbox = SyncInbox.CreateReceived(
                operationId: Guid.NewGuid(),
                organizationId: OrganizationId,
                branchId: BranchId,
                branchSequence: branchSequence,
                payloadVersion: 1,
                payloadHash: resolvedHash,
                payload: resolvedPayload,
                receivedAt: Now.AddMinutes(-5));

            switch (status)
            {
                case SyncProcessingStatus.APPLIED:
                    inbox.MarkApplied();
                    break;
                case SyncProcessingStatus.CONFLICT:
                    inbox.MarkConflict();
                    break;
                case SyncProcessingStatus.FAILED:
                    inbox.MarkFailed();
                    break;
                case SyncProcessingStatus.RECEIVED:
                    break;
            }

            _inboxes[inbox.OperationId] = inbox;
            return inbox;
        }
    }

    private sealed record CapturedAuditCall(
        string Action,
        string EntitySchema,
        string EntityName,
        Guid EntityId,
        object? BeforeData,
        object? AfterData,
        Guid? BranchId,
        AuditActorType? ActorTypeOverride,
        string? SourcePromptId);

    private sealed class FakePostgresException : Exception
    {
        public string SqlState { get; }

        public FakePostgresException(string sqlState, string message)
            : base(message)
        {
            SqlState = sqlState;
        }
    }
}

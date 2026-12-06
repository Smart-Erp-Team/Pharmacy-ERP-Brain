namespace PharmacyERP.UnitTests.Domain.Integration;

public class SyncEntitiesTests
{
    private readonly Guid _operationId = Guid.NewGuid();
    private readonly Guid _organizationId = Guid.NewGuid();
    private readonly Guid _branchId = Guid.NewGuid();
    private readonly Guid _aggregateId = Guid.NewGuid();
    private readonly DateTimeOffset _now = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);

    private const string ValidLowercaseSha256Hash = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    #region SyncOutbox Tests

    [Fact]
    public void SyncOutbox_Create_SetsAllPropertiesAndPreservesVerbatimPayload()
    {
        const string canonicalPayloadWithSurroundingSpaces = " {\"order_id\":\"abc\",\"total\":100.50} ";

        var outbox = SyncOutbox.Create(
            operationId: _operationId,
            organizationId: _organizationId,
            branchId: _branchId,
            operationType: SyncOperationType.COMPLETE_SALES_ORDER,
            aggregateId: _aggregateId,
            branchSequence: 1,
            payloadVersion: 1,
            payloadHash: ValidLowercaseSha256Hash,
            payload: canonicalPayloadWithSurroundingSpaces,
            createdAt: _now);

        Assert.Equal(_operationId, outbox.OperationId);
        Assert.Equal(_organizationId, outbox.OrganizationId);
        Assert.Equal(_branchId, outbox.BranchId);
        Assert.Equal(SyncOperationType.COMPLETE_SALES_ORDER, outbox.OperationType);
        Assert.Equal(_aggregateId, outbox.AggregateId);
        Assert.Equal(1, outbox.BranchSequence);
        Assert.Equal(1, outbox.PayloadVersion);
        Assert.Equal(ValidLowercaseSha256Hash, outbox.PayloadHash);
        Assert.Equal(canonicalPayloadWithSurroundingSpaces, outbox.Payload);
        Assert.Equal(_now, outbox.CreatedAt);
        Assert.Null(outbox.SyncedAt);
        Assert.Equal(0, outbox.RetryCount);
        Assert.Null(outbox.LastError);
    }

    [Fact]
    public void SyncOutbox_Create_RejectsEmptyGuidsAndUndefinedOperationType()
    {
        Assert.Throws<ArgumentException>(() =>
            SyncOutbox.Create(Guid.Empty, _organizationId, _branchId, SyncOperationType.COMPLETE_SALES_ORDER, _aggregateId, 1, 1, ValidLowercaseSha256Hash, "{}", _now));

        Assert.Throws<ArgumentException>(() =>
            SyncOutbox.Create(_operationId, Guid.Empty, _branchId, SyncOperationType.COMPLETE_SALES_ORDER, _aggregateId, 1, 1, ValidLowercaseSha256Hash, "{}", _now));

        Assert.Throws<ArgumentException>(() =>
            SyncOutbox.Create(_operationId, _organizationId, Guid.Empty, SyncOperationType.COMPLETE_SALES_ORDER, _aggregateId, 1, 1, ValidLowercaseSha256Hash, "{}", _now));

        Assert.Throws<ArgumentException>(() =>
            SyncOutbox.Create(_operationId, _organizationId, _branchId, SyncOperationType.COMPLETE_SALES_ORDER, Guid.Empty, 1, 1, ValidLowercaseSha256Hash, "{}", _now));

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            SyncOutbox.Create(_operationId, _organizationId, _branchId, (SyncOperationType)0, _aggregateId, 1, 1, ValidLowercaseSha256Hash, "{}", _now));

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            SyncOutbox.Create(_operationId, _organizationId, _branchId, (SyncOperationType)999, _aggregateId, 1, 1, ValidLowercaseSha256Hash, "{}", _now));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(long.MinValue)]
    public void SyncOutbox_Create_RejectsNonPositiveBranchSequence(long invalidSequence)
    {
        Assert.Throws<InvalidSyncSequenceException>(() =>
            SyncOutbox.Create(_operationId, _organizationId, _branchId, SyncOperationType.POST_SALES_RETURN, _aggregateId, invalidSequence, 1, ValidLowercaseSha256Hash, "{}", _now));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    public void SyncOutbox_Create_RejectsNonPositivePayloadVersion(int invalidVersion)
    {
        Assert.Throws<SyncDomainException>(() =>
            SyncOutbox.Create(_operationId, _organizationId, _branchId, SyncOperationType.POST_INVENTORY_ADJUSTMENT, _aggregateId, 1, invalidVersion, ValidLowercaseSha256Hash, "{}", _now));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcde")] // 63 chars
    [InlineData("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef0")] // 65 chars
    [InlineData("0123456789ABCDEF0123456789abcdef0123456789abcdef0123456789abcdef")] // uppercase hex
    [InlineData("0123456789abcdeg0123456789abcdef0123456789abcdef0123456789abcdef")] // non-hex 'g'
    [InlineData(" 0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcde")] // leading space
    public void SyncOutbox_Create_RejectsInvalidPayloadHash(string? invalidHash)
    {
        Assert.Throws<SyncDomainException>(() =>
            SyncOutbox.Create(_operationId, _organizationId, _branchId, SyncOperationType.COMPLETE_SALES_ORDER, _aggregateId, 1, 1, invalidHash!, "{}", _now));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   \t\r\n  ")]
    public void SyncOutbox_Create_RejectsBlankPayload(string? invalidPayload)
    {
        Assert.Throws<SyncDomainException>(() =>
            SyncOutbox.Create(_operationId, _organizationId, _branchId, SyncOperationType.COMPLETE_SALES_ORDER, _aggregateId, 1, 1, ValidLowercaseSha256Hash, invalidPayload!, _now));
    }

    [Fact]
    public void SyncOutbox_RecordRetryFailure_IncrementsCountTrimsAndTruncatesTo500Chars()
    {
        var outbox = CreateValidOutbox();

        outbox.RecordRetryFailure("  Transient timeout calling Cloud sync endpoint  ");
        Assert.Equal(1, outbox.RetryCount);
        Assert.Equal("Transient timeout calling Cloud sync endpoint", outbox.LastError);
        Assert.Null(outbox.SyncedAt);

        var paddedExactly500 = "  " + new string('E', 500) + "  ";
        outbox.RecordRetryFailure(paddedExactly500);
        Assert.Equal(2, outbox.RetryCount);
        Assert.Equal(500, outbox.LastError!.Length);
        Assert.Equal(new string('E', 500), outbox.LastError);

        var paddedOver500 = "  " + new string('X', 550) + "  ";
        outbox.RecordRetryFailure(paddedOver500);
        Assert.Equal(3, outbox.RetryCount);
        Assert.Equal(500, outbox.LastError!.Length);
        Assert.Equal(new string('X', 500), outbox.LastError);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void SyncOutbox_RecordRetryFailure_RejectsBlankErrorWithoutMutatingState(string? blankError)
    {
        var outbox = CreateValidOutbox();
        outbox.RecordRetryFailure("First error");

        Assert.Throws<ArgumentException>(() => outbox.RecordRetryFailure(blankError!));

        Assert.Equal(1, outbox.RetryCount);
        Assert.Equal("First error", outbox.LastError);
    }

    [Fact]
    public void SyncOutbox_MarkSynced_SetsSyncedAtClearsLastErrorAndBlocksFutureRetryFailures()
    {
        var outbox = CreateValidOutbox();
        outbox.RecordRetryFailure("Temporary 503");

        var syncedAt = _now.AddMinutes(3);
        outbox.MarkSynced(syncedAt);

        Assert.Equal(syncedAt, outbox.SyncedAt);
        Assert.Null(outbox.LastError);
        Assert.Equal(1, outbox.RetryCount);

        Assert.Throws<SyncDomainException>(() => outbox.RecordRetryFailure("Should be rejected after sync"));
        Assert.Equal(syncedAt, outbox.SyncedAt);
        Assert.Null(outbox.LastError);
        Assert.Equal(1, outbox.RetryCount);
    }

    #endregion

    #region SyncInbox Tests

    [Fact]
    public void SyncInbox_CreateReceived_InitializesReceivedStatusNullResultCodeAndVerbatimPayload()
    {
        const string canonicalPayloadWithSpaces = "  {\"items\":[1,2]}  ";

        var inbox = SyncInbox.CreateReceived(
            operationId: _operationId,
            organizationId: _organizationId,
            branchId: _branchId,
            branchSequence: 4,
            payloadVersion: 2,
            payloadHash: ValidLowercaseSha256Hash,
            payload: canonicalPayloadWithSpaces,
            receivedAt: _now);

        Assert.Equal(_operationId, inbox.OperationId);
        Assert.Equal(_organizationId, inbox.OrganizationId);
        Assert.Equal(_branchId, inbox.BranchId);
        Assert.Equal(SyncProcessingStatus.RECEIVED, inbox.ProcessingStatus);
        Assert.Equal(_now, inbox.ReceivedAt);
        Assert.Equal(4, inbox.BranchSequence);
        Assert.Equal(2, inbox.PayloadVersion);
        Assert.Equal(ValidLowercaseSha256Hash, inbox.PayloadHash);
        Assert.Equal(canonicalPayloadWithSpaces, inbox.Payload);
        Assert.Null(inbox.ResultCode);
    }

    [Fact]
    public void SyncInbox_CreateReceived_RejectsInvalidIdsSequenceVersionHashAndPayload()
    {
        Assert.Throws<ArgumentException>(() =>
            SyncInbox.CreateReceived(Guid.Empty, _organizationId, _branchId, 1, 1, ValidLowercaseSha256Hash, "{}", _now));

        Assert.Throws<ArgumentException>(() =>
            SyncInbox.CreateReceived(_operationId, Guid.Empty, _branchId, 1, 1, ValidLowercaseSha256Hash, "{}", _now));

        Assert.Throws<ArgumentException>(() =>
            SyncInbox.CreateReceived(_operationId, _organizationId, Guid.Empty, 1, 1, ValidLowercaseSha256Hash, "{}", _now));

        Assert.Throws<InvalidSyncSequenceException>(() =>
            SyncInbox.CreateReceived(_operationId, _organizationId, _branchId, 0, 1, ValidLowercaseSha256Hash, "{}", _now));

        Assert.Throws<InvalidSyncSequenceException>(() =>
            SyncInbox.CreateReceived(_operationId, _organizationId, _branchId, -7, 1, ValidLowercaseSha256Hash, "{}", _now));

        Assert.Throws<SyncDomainException>(() =>
            SyncInbox.CreateReceived(_operationId, _organizationId, _branchId, 1, 0, ValidLowercaseSha256Hash, "{}", _now));

        Assert.Throws<SyncDomainException>(() =>
            SyncInbox.CreateReceived(_operationId, _organizationId, _branchId, 1, 1, "ABCD" + ValidLowercaseSha256Hash[4..], "{}", _now));

        Assert.Throws<SyncDomainException>(() =>
            SyncInbox.CreateReceived(_operationId, _organizationId, _branchId, 1, 1, ValidLowercaseSha256Hash[..63], "{}", _now));

        Assert.Throws<SyncDomainException>(() =>
            SyncInbox.CreateReceived(_operationId, _organizationId, _branchId, 1, 1, ValidLowercaseSha256Hash + "a", "{}", _now));

        Assert.Throws<SyncDomainException>(() =>
            SyncInbox.CreateReceived(_operationId, _organizationId, _branchId, 1, 1, ValidLowercaseSha256Hash, "   ", _now));
    }

    [Fact]
    public void SyncInbox_FirstTerminalTransitions_SetMatchingStatusAndResultCode()
    {
        var appliedInbox = CreateValidInbox();
        appliedInbox.MarkApplied();
        Assert.Equal(SyncProcessingStatus.APPLIED, appliedInbox.ProcessingStatus);
        Assert.Equal(SyncResultCode.APPLIED, appliedInbox.ResultCode);

        var conflictInbox = CreateValidInbox();
        conflictInbox.MarkConflict();
        Assert.Equal(SyncProcessingStatus.CONFLICT, conflictInbox.ProcessingStatus);
        Assert.Equal(SyncResultCode.CONFLICT, conflictInbox.ResultCode);

        var failedInbox = CreateValidInbox();
        failedInbox.MarkFailed();
        Assert.Equal(SyncProcessingStatus.FAILED, failedInbox.ProcessingStatus);
        Assert.Equal(SyncResultCode.FAILED, failedInbox.ResultCode);
    }

    [Fact]
    public void SyncInbox_AuthorizedRetryLifecycle_PreservesImmutableFirstTerminalResultCode()
    {
        // CONFLICT -> BeginAuthorizedRetry() -> RECEIVED [ResultCode == CONFLICT] -> MarkApplied() [APPLIED, ResultCode == CONFLICT]
        var resolvedInbox = CreateValidInbox();
        resolvedInbox.MarkConflict();
        resolvedInbox.BeginAuthorizedRetry();

        Assert.Equal(SyncProcessingStatus.RECEIVED, resolvedInbox.ProcessingStatus);
        Assert.Equal(SyncResultCode.CONFLICT, resolvedInbox.ResultCode);

        resolvedInbox.MarkApplied();
        Assert.Equal(SyncProcessingStatus.APPLIED, resolvedInbox.ProcessingStatus);
        Assert.Equal(SyncResultCode.CONFLICT, resolvedInbox.ResultCode);

        // CONFLICT -> BeginAuthorizedRetry() -> MarkConflict() keeps CONFLICT
        var stillConflictingInbox = CreateValidInbox();
        stillConflictingInbox.MarkConflict();
        stillConflictingInbox.BeginAuthorizedRetry();
        stillConflictingInbox.MarkConflict();

        Assert.Equal(SyncProcessingStatus.CONFLICT, stillConflictingInbox.ProcessingStatus);
        Assert.Equal(SyncResultCode.CONFLICT, stillConflictingInbox.ResultCode);

        // CONFLICT -> BeginAuthorizedRetry() -> MarkFailed() keeps original CONFLICT ResultCode
        var failedOnRetryInbox = CreateValidInbox();
        failedOnRetryInbox.MarkConflict();
        failedOnRetryInbox.BeginAuthorizedRetry();
        failedOnRetryInbox.MarkFailed();

        Assert.Equal(SyncProcessingStatus.FAILED, failedOnRetryInbox.ProcessingStatus);
        Assert.Equal(SyncResultCode.CONFLICT, failedOnRetryInbox.ResultCode);
    }

    [Fact]
    public void SyncInbox_IllegalTransitions_ThrowSyncDomainExceptionAndLeaveStateUnchanged()
    {
        // BeginAuthorizedRetry is forbidden from RECEIVED, APPLIED, and FAILED
        var receivedInbox = CreateValidInbox();
        Assert.Throws<SyncDomainException>(() => receivedInbox.BeginAuthorizedRetry());
        Assert.Equal(SyncProcessingStatus.RECEIVED, receivedInbox.ProcessingStatus);
        Assert.Null(receivedInbox.ResultCode);

        var appliedInbox = CreateValidInbox();
        appliedInbox.MarkApplied();
        Assert.Throws<SyncDomainException>(() => appliedInbox.BeginAuthorizedRetry());
        Assert.Throws<SyncDomainException>(() => appliedInbox.MarkApplied());
        Assert.Throws<SyncDomainException>(() => appliedInbox.MarkConflict());
        Assert.Throws<SyncDomainException>(() => appliedInbox.MarkFailed());
        Assert.Equal(SyncProcessingStatus.APPLIED, appliedInbox.ProcessingStatus);
        Assert.Equal(SyncResultCode.APPLIED, appliedInbox.ResultCode);

        var conflictInbox = CreateValidInbox();
        conflictInbox.MarkConflict();
        Assert.Throws<SyncDomainException>(() => conflictInbox.MarkApplied());
        Assert.Throws<SyncDomainException>(() => conflictInbox.MarkConflict());
        Assert.Throws<SyncDomainException>(() => conflictInbox.MarkFailed());
        Assert.Equal(SyncProcessingStatus.CONFLICT, conflictInbox.ProcessingStatus);
        Assert.Equal(SyncResultCode.CONFLICT, conflictInbox.ResultCode);

        var failedInbox = CreateValidInbox();
        failedInbox.MarkFailed();
        Assert.Throws<SyncDomainException>(() => failedInbox.BeginAuthorizedRetry());
        Assert.Throws<SyncDomainException>(() => failedInbox.MarkApplied());
        Assert.Throws<SyncDomainException>(() => failedInbox.MarkConflict());
        Assert.Throws<SyncDomainException>(() => failedInbox.MarkFailed());
        Assert.Equal(SyncProcessingStatus.FAILED, failedInbox.ProcessingStatus);
        Assert.Equal(SyncResultCode.FAILED, failedInbox.ResultCode);
    }

    #endregion

    #region SyncBranchCursor Tests

    [Fact]
    public void SyncBranchCursor_CreateInitial_SetsZeroSequencesAndEmptyCloudCursor()
    {
        var cursor = SyncBranchCursor.CreateInitial(_organizationId, _branchId);

        Assert.Equal(_organizationId, cursor.OrganizationId);
        Assert.Equal(_branchId, cursor.BranchId);
        Assert.Equal(0, cursor.LastIssuedSequence);
        Assert.Equal(0, cursor.LastAppliedSequence);
        Assert.Equal(string.Empty, cursor.LastAppliedCloudCursor);
    }

    [Fact]
    public void SyncBranchCursor_CreateInitial_RejectsEmptyGuids()
    {
        Assert.Throws<ArgumentException>(() => SyncBranchCursor.CreateInitial(Guid.Empty, _branchId));
        Assert.Throws<ArgumentException>(() => SyncBranchCursor.CreateInitial(_organizationId, Guid.Empty));
    }

    [Fact]
    public void SyncBranchCursor_AllocateNextIssuedSequence_IncrementsMonotonicallyWithoutAlteringAppliedSequence()
    {
        var cursor = SyncBranchCursor.CreateInitial(_organizationId, _branchId);

        var sequence1 = cursor.AllocateNextIssuedSequence();
        var sequence2 = cursor.AllocateNextIssuedSequence();
        var sequence3 = cursor.AllocateNextIssuedSequence();

        Assert.Equal(1, sequence1);
        Assert.Equal(2, sequence2);
        Assert.Equal(3, sequence3);
        Assert.Equal(3, cursor.LastIssuedSequence);
        Assert.Equal(0, cursor.LastAppliedSequence);
    }

    [Fact]
    public void SyncBranchCursor_AdvanceAppliedSequence_EnforcesStrictContiguityWithoutMutatingOnError()
    {
        var cursor = SyncBranchCursor.CreateInitial(_organizationId, _branchId);

        // From 0, only 1 is valid
        Assert.Throws<InvalidSyncSequenceException>(() => cursor.AdvanceAppliedSequence(0));
        Assert.Throws<InvalidSyncSequenceException>(() => cursor.AdvanceAppliedSequence(-1));
        Assert.Throws<InvalidSyncSequenceException>(() => cursor.AdvanceAppliedSequence(2));
        Assert.Equal(0, cursor.LastAppliedSequence);

        cursor.AdvanceAppliedSequence(1);
        cursor.AdvanceAppliedSequence(2);
        Assert.Equal(2, cursor.LastAppliedSequence);
        Assert.Equal(0, cursor.LastIssuedSequence);

        // Duplicate, regression, non-positive, and gap must all fail without mutating state
        Assert.Throws<InvalidSyncSequenceException>(() => cursor.AdvanceAppliedSequence(2));
        Assert.Throws<InvalidSyncSequenceException>(() => cursor.AdvanceAppliedSequence(1));
        Assert.Throws<InvalidSyncSequenceException>(() => cursor.AdvanceAppliedSequence(0));
        Assert.Throws<InvalidSyncSequenceException>(() => cursor.AdvanceAppliedSequence(-5));
        Assert.Throws<InvalidSyncSequenceException>(() => cursor.AdvanceAppliedSequence(4));
        Assert.Equal(2, cursor.LastAppliedSequence);

        cursor.AdvanceAppliedSequence(3);
        Assert.Equal(3, cursor.LastAppliedSequence);
    }

    [Fact]
    public void SyncBranchCursor_SequenceOverflow_ThrowsInvalidSyncSequenceException()
    {
        var cursor = SyncBranchCursor.CreateInitial(_organizationId, _branchId);

        typeof(SyncBranchCursor)
            .GetProperty(nameof(SyncBranchCursor.LastIssuedSequence))!
            .SetValue(cursor, long.MaxValue);
        typeof(SyncBranchCursor)
            .GetProperty(nameof(SyncBranchCursor.LastAppliedSequence))!
            .SetValue(cursor, long.MaxValue);

        Assert.Throws<InvalidSyncSequenceException>(() => cursor.AllocateNextIssuedSequence());
        Assert.Throws<InvalidSyncSequenceException>(() => cursor.AdvanceAppliedSequence(long.MaxValue));
        Assert.Equal(long.MaxValue, cursor.LastIssuedSequence);
        Assert.Equal(long.MaxValue, cursor.LastAppliedSequence);
    }

    [Fact]
    public void SyncBranchCursor_UpdateCloudCursor_AcceptsEmptyAndMax500AndRejectsNullOrOver500()
    {
        var cursor = SyncBranchCursor.CreateInitial(_organizationId, _branchId);

        cursor.UpdateCloudCursor(" cursor-token-v1 ");
        Assert.Equal(" cursor-token-v1 ", cursor.LastAppliedCloudCursor);

        cursor.UpdateCloudCursor(string.Empty);
        Assert.Equal(string.Empty, cursor.LastAppliedCloudCursor);

        var maxLengthCursor = new string('c', 500);
        cursor.UpdateCloudCursor(maxLengthCursor);
        Assert.Equal(maxLengthCursor, cursor.LastAppliedCloudCursor);

        Assert.Throws<ArgumentNullException>(() => cursor.UpdateCloudCursor(null!));
        Assert.Equal(maxLengthCursor, cursor.LastAppliedCloudCursor);

        var overLengthCursor = new string('c', 501);
        Assert.Throws<SyncDomainException>(() => cursor.UpdateCloudCursor(overLengthCursor));
        Assert.Equal(maxLengthCursor, cursor.LastAppliedCloudCursor);
    }

    #endregion

    #region AuditLog Replay Id Tests

    [Fact]
    public void AuditLog_Constructor_PreservesExplicitAuditLogIdGeneratesWhenOmittedAndRejectsEmpty()
    {
        var explicitAuditLogId = Guid.NewGuid();

        var replayedAuditLog = new AuditLog(
            organizationId: _organizationId,
            branchId: _branchId,
            actorUserId: Guid.NewGuid(),
            actorEmployeeId: null,
            actorType: AuditActorType.USER,
            action: "COMPLETE_SALES_ORDER",
            entitySchema: "sales",
            entityName: "SALES_ORDER",
            entityId: _aggregateId,
            beforeData: null,
            afterData: "{\"status\":\"COMPLETED\"}",
            traceId: "sync-trace-001",
            createdAt: _now,
            sourcePromptId: null,
            auditLogId: explicitAuditLogId);

        Assert.Equal(explicitAuditLogId, replayedAuditLog.AuditLogId);

        var generatedAuditLog = new AuditLog(
            organizationId: _organizationId,
            branchId: _branchId,
            actorUserId: Guid.NewGuid(),
            actorEmployeeId: null,
            actorType: AuditActorType.USER,
            action: "COMPLETE_SALES_ORDER",
            entitySchema: "sales",
            entityName: "SALES_ORDER",
            entityId: _aggregateId,
            beforeData: null,
            afterData: "{\"status\":\"COMPLETED\"}",
            traceId: "sync-trace-002",
            createdAt: _now);

        Assert.NotEqual(Guid.Empty, generatedAuditLog.AuditLogId);

        Assert.Throws<ArgumentException>(() =>
            new AuditLog(
                organizationId: _organizationId,
                branchId: _branchId,
                actorUserId: Guid.NewGuid(),
                actorEmployeeId: null,
                actorType: AuditActorType.USER,
                action: "COMPLETE_SALES_ORDER",
                entitySchema: "sales",
                entityName: "SALES_ORDER",
                entityId: _aggregateId,
                beforeData: null,
                afterData: "{}",
                traceId: "sync-trace-003",
                createdAt: _now,
                sourcePromptId: null,
                auditLogId: Guid.Empty));
    }

    #endregion

    private SyncOutbox CreateValidOutbox() =>
        SyncOutbox.Create(
            operationId: Guid.NewGuid(),
            organizationId: _organizationId,
            branchId: _branchId,
            operationType: SyncOperationType.COMPLETE_SALES_ORDER,
            aggregateId: _aggregateId,
            branchSequence: 1,
            payloadVersion: 1,
            payloadHash: ValidLowercaseSha256Hash,
            payload: "{\"ok\":true}",
            createdAt: _now);

    private SyncInbox CreateValidInbox() =>
        SyncInbox.CreateReceived(
            operationId: Guid.NewGuid(),
            organizationId: _organizationId,
            branchId: _branchId,
            branchSequence: 1,
            payloadVersion: 1,
            payloadHash: ValidLowercaseSha256Hash,
            payload: "{\"ok\":true}",
            receivedAt: _now);
}

namespace PharmacyERP.Application.Features.Sync.Services.Implementations;

/// <summary>
/// Cloud-side BranchLocal sync push ingestion engine (<c>POST /api/v1/sync/operations</c>).
/// Authenticates the enrolled branch via <see cref="IBranchSyncAuthenticator"/>, validates batch
/// structure, and executes each operation in ascending <c>branch_sequence</c> order inside its own
/// isolated <see cref="IUnitOfWork"/> transaction so earlier committed operations survive later
/// deterministic conflicts without losing sequence contiguity.
/// </summary>
public sealed class SyncPushService : ISyncPushService
{
    private const string SyncConflictAuditAction = "SYNC_OPERATION_CONFLICT";

    private readonly IBranchSyncAuthenticator _authenticator;
    private readonly ISyncBranchCursorRepository _cursorRepository;
    private readonly ISyncInboxRepository _inboxRepository;
    private readonly ISyncOperationApplier _operationApplier;
    private readonly IAuditLogger _auditLogger;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IRuntimeModeProvider _runtimeMode;
    private readonly IDateTimeProvider _dateTimeProvider;
    private readonly SyncConflictOptions _conflictOptions;

    public SyncPushService(
        IBranchSyncAuthenticator authenticator,
        ISyncBranchCursorRepository cursorRepository,
        ISyncInboxRepository inboxRepository,
        ISyncOperationApplier operationApplier,
        IAuditLogger auditLogger,
        IUnitOfWork unitOfWork,
        IRuntimeModeProvider runtimeMode,
        IDateTimeProvider dateTimeProvider,
        SyncConflictOptions? conflictOptions = null)
    {
        _authenticator = authenticator;
        _cursorRepository = cursorRepository;
        _inboxRepository = inboxRepository;
        _operationApplier = operationApplier;
        _auditLogger = auditLogger;
        _unitOfWork = unitOfWork;
        _runtimeMode = runtimeMode;
        _dateTimeProvider = dateTimeProvider;
        _conflictOptions = conflictOptions ?? new SyncConflictOptions();
    }

    /// <inheritdoc />
    public async Task<Result<SyncOperationBatchResponse>> ProcessBatchAsync(
        string? enrollmentToken,
        SyncOperationBatchRequest request,
        CancellationToken ct = default)
    {
        // Cloud-only ingestion endpoint: return 404 NOT_FOUND on BranchLocal runtime (aligned with RuntimeModeGuardMiddleware).
        if (_runtimeMode.CurrentMode == ErpRuntimeMode.BranchLocal)
        {
            return Result<SyncOperationBatchResponse>.Failure(
                ErrorCode.NOT_FOUND,
                ErrorMessages.CloudOnlyOperationUnavailable);
        }

        // Authenticate BEFORE validating batch fields so unauthenticated or cross-tenant/cross-branch
        // callers never probe schema validation rules; empty GUIDs defer to 422 VALIDATION_ERROR below.
        Guid? requestedOrganizationId = request is not null && request.OrganizationId != Guid.Empty
            ? request.OrganizationId
            : null;
        Guid? requestedBranchId = request is not null && request.BranchId != Guid.Empty
            ? request.BranchId
            : null;

        var authResult = await _authenticator.AuthenticateAsync(
            enrollmentToken,
            requestedOrganizationId,
            requestedBranchId,
            ct);

        if (!authResult.IsSuccess || authResult.Value is null)
        {
            return Result<SyncOperationBatchResponse>.Failure(
                authResult.ErrorCode ?? ErrorCode.UNAUTHORIZED,
                authResult.ErrorMessage ?? ErrorMessages.Unauthorized,
                authResult.ErrorDetails);
        }

        var validationErrors = SyncValidators.ValidateOperationBatch(request);
        if (validationErrors.Count > 0)
        {
            return Result<SyncOperationBatchResponse>.Failure(
                ErrorCode.VALIDATION_ERROR,
                ErrorMessages.ValidationError,
                validationErrors);
        }

        var organizationId = authResult.Value.OrganizationId;
        var branchId = authResult.Value.BranchId;
        var results = new List<SyncOperationResultDto>(request!.Operations.Count);
        var highestContiguousAppliedSequence = 0L;

        // Operations are already validated by SyncValidators to be in strictly ascending BranchSequence order.
        foreach (var operation in request.Operations)
        {
            var stepOutcome = await ProcessSingleOperationAsync(organizationId, branchId, operation, ct);
            highestContiguousAppliedSequence = stepOutcome.HighestContiguousAppliedSequence;
            results.Add(stepOutcome.Result);

            if (stepOutcome.ShouldHaltBatch)
            {
                break;
            }
        }

        return Result<SyncOperationBatchResponse>.Success(
            new SyncOperationBatchResponse(
                OrganizationId: organizationId,
                BranchId: branchId,
                HighestContiguousAppliedSequence: highestContiguousAppliedSequence,
                Results: results));
    }

    private async Task<OperationStepOutcome> ProcessSingleOperationAsync(
        Guid organizationId,
        Guid branchId,
        SyncOperationItemRequest operation,
        CancellationToken ct)
    {
        var canonicalPayloadJson = SyncCanonicalJson.CanonicalizeJson(operation.Payload);
        long currentAppliedSequence = 0;
        long expectedSequence = 1;

        await _unitOfWork.BeginTransactionAsync(ct);
        try
        {
            // 1. Acquire exclusive FOR UPDATE row lock on SYNC_BRANCH_CURSOR so concurrent pushes for
            //    the same branch serialize cleanly around the exact contiguous sequence boundary.
            var cursor = await _cursorRepository.GetOrCreateForUpdateAsync(organizationId, branchId, ct);
            currentAppliedSequence = cursor.LastAppliedSequence;
            expectedSequence = currentAppliedSequence + 1;

            // 2. Deduplication check by OperationId.
            var existingByOperationId = await _inboxRepository.GetByOperationIdAsync(
                organizationId,
                operation.OperationId,
                ct);

            if (existingByOperationId is not null)
            {
                var incomingRawHash = SyncCanonicalJson.ComputeSha256HexFromCanonicalJson(canonicalPayloadJson);
                var metadataMatches = existingByOperationId.BranchId == branchId
                    && existingByOperationId.BranchSequence == operation.BranchSequence
                    && existingByOperationId.PayloadVersion == operation.PayloadVersion
                    && string.Equals(existingByOperationId.PayloadHash, operation.PayloadHash, StringComparison.Ordinal)
                    && string.Equals(incomingRawHash, existingByOperationId.PayloadHash, StringComparison.Ordinal);

                if (!metadataMatches)
                {
                    await LogConflictAuditAsync(
                        branchId,
                        operation,
                        "IDEMPOTENCY_MISMATCH",
                        "OperationId was previously received with different branch, sequence, version, or payload hash.",
                        expectedSequence,
                        ct);
                    await _unitOfWork.CommitTransactionAsync(ct);

                    return new OperationStepOutcome(
                        currentAppliedSequence,
                        new SyncOperationResultDto(
                            operation.OperationId,
                            operation.BranchSequence,
                            SyncDeliveryOutcome.CONFLICT,
                            expectedSequence,
                            "IDEMPOTENCY_MISMATCH",
                            ErrorMessages.IdempotencyMismatch,
                            Array.Empty<ApiErrorDetailDto>()),
                        ShouldHaltBatch: true);
                }

                // Lazy auto-park: if this head-of-line CONFLICT/FAILED operation has aged past AutoParkAfter
                // and has non-opaque dependencies, park it atomically BEFORE rolling back so disjoint subsequent
                // operations in the same batch can proceed immediately without HOL blocking.
                if (existingByOperationId.ProcessingStatus is SyncProcessingStatus.CONFLICT or SyncProcessingStatus.FAILED
                    && existingByOperationId.BranchSequence == expectedSequence)
                {
                    var autoParked = await SyncOperationParkCoordinator.TryAutoParkLockedAsync(
                        existingByOperationId,
                        cursor,
                        _conflictOptions,
                        _dateTimeProvider.UtcNow,
                        _auditLogger,
                        ct);

                    if (autoParked)
                    {
                        await _unitOfWork.CommitTransactionAsync(ct);

                        return new OperationStepOutcome(
                            cursor.LastAppliedSequence,
                            new SyncOperationResultDto(
                                operation.OperationId,
                                operation.BranchSequence,
                                SyncDeliveryOutcome.PARKED,
                                null,
                                "OPERATION_AUTO_PARKED",
                                "Operation exceeded auto-park threshold and was parked so disjoint subsequent operations can proceed.",
                                Array.Empty<ApiErrorDetailDto>()),
                            ShouldHaltBatch: false);
                    }
                }

                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);

                if (existingByOperationId.ProcessingStatus == SyncProcessingStatus.APPLIED)
                {
                    return new OperationStepOutcome(
                        currentAppliedSequence,
                        new SyncOperationResultDto(
                            operation.OperationId,
                            operation.BranchSequence,
                            SyncDeliveryOutcome.ALREADY_APPLIED,
                            null,
                            null,
                            "Operation was already applied.",
                            Array.Empty<ApiErrorDetailDto>()),
                        ShouldHaltBatch: false);
                }

                if (existingByOperationId.ProcessingStatus == SyncProcessingStatus.DISCARDED)
                {
                    return new OperationStepOutcome(
                        currentAppliedSequence,
                        new SyncOperationResultDto(
                            operation.OperationId,
                            operation.BranchSequence,
                            SyncDeliveryOutcome.DISCARDED,
                            null,
                            null,
                            "Operation was discarded by an operator and skipped.",
                            Array.Empty<ApiErrorDetailDto>()),
                        ShouldHaltBatch: false);
                }

                if (existingByOperationId.ProcessingStatus == SyncProcessingStatus.PARKED)
                {
                    return new OperationStepOutcome(
                        currentAppliedSequence,
                        new SyncOperationResultDto(
                            operation.OperationId,
                            operation.BranchSequence,
                            SyncDeliveryOutcome.PARKED,
                            null,
                            "OPERATION_PARKED",
                            "Operation is parked awaiting Cloud operator retry or discard.",
                            Array.Empty<ApiErrorDetailDto>()),
                        ShouldHaltBatch: false);
                }

                if (existingByOperationId.ProcessingStatus == SyncProcessingStatus.CONFLICT)
                {
                    return new OperationStepOutcome(
                        currentAppliedSequence,
                        new SyncOperationResultDto(
                            operation.OperationId,
                            operation.BranchSequence,
                            SyncDeliveryOutcome.CONFLICT,
                            expectedSequence,
                            "OPERATION_IN_CONFLICT",
                            "Operation is currently in CONFLICT status and requires operator-authorized retry.",
                            Array.Empty<ApiErrorDetailDto>()),
                        ShouldHaltBatch: true);
                }

                return new OperationStepOutcome(
                    currentAppliedSequence,
                    new SyncOperationResultDto(
                        operation.OperationId,
                        operation.BranchSequence,
                        SyncDeliveryOutcome.FAILED,
                        expectedSequence,
                        "OPERATION_FAILED",
                        $"Operation is in {existingByOperationId.ProcessingStatus} status.",
                        Array.Empty<ApiErrorDetailDto>()),
                    ShouldHaltBatch: true);
            }

            // 3a. Different operation_id targeting an already-applied sequence -> security conflict, do not modify inbox/cursor.
            if (operation.BranchSequence < expectedSequence)
            {
                await LogConflictAuditAsync(
                    branchId,
                    operation,
                    "IDEMPOTENCY_MISMATCH",
                    $"Received different operation_id for already-applied branch_sequence {operation.BranchSequence} (expected {expectedSequence}).",
                    expectedSequence,
                    ct);
                await _unitOfWork.CommitTransactionAsync(ct);

                return new OperationStepOutcome(
                    currentAppliedSequence,
                    new SyncOperationResultDto(
                        operation.OperationId,
                        operation.BranchSequence,
                        SyncDeliveryOutcome.CONFLICT,
                        expectedSequence,
                        "IDEMPOTENCY_MISMATCH",
                        $"Branch sequence {operation.BranchSequence} was already applied under a different operation_id.",
                        Array.Empty<ApiErrorDetailDto>()),
                    ShouldHaltBatch: true);
            }

            // 3b. Sequence gap -> do NOT apply, do NOT persist inbox, do NOT advance cursor; halt batch.
            if (operation.BranchSequence > expectedSequence)
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);

                return new OperationStepOutcome(
                    currentAppliedSequence,
                    new SyncOperationResultDto(
                        operation.OperationId,
                        operation.BranchSequence,
                        SyncDeliveryOutcome.CONFLICT,
                        expectedSequence,
                        "SYNC_SEQUENCE_GAP",
                        $"Expected next contiguous branch_sequence {expectedSequence}, but received {operation.BranchSequence}.",
                        Array.Empty<ApiErrorDetailDto>()),
                    ShouldHaltBatch: true);
            }

            // 3c. Head-of-line CONFLICT blocking expectedSequence under another operation_id -> halt batch.
            var headConflict = await _inboxRepository.GetHeadConflictAsync(organizationId, branchId, expectedSequence, ct);
            if (headConflict is not null)
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);

                return new OperationStepOutcome(
                    currentAppliedSequence,
                    new SyncOperationResultDto(
                        operation.OperationId,
                        operation.BranchSequence,
                        SyncDeliveryOutcome.CONFLICT,
                        expectedSequence,
                        "QUEUE_HEAD_BLOCKED",
                        $"Branch sync queue head at sequence {expectedSequence} is blocked by conflicting operation '{headConflict.OperationId}'.",
                        Array.Empty<ApiErrorDetailDto>()),
                    ShouldHaltBatch: true);
            }

            // 3d. Any other existing inbox row at branchSequence with a different operation_id -> security conflict.
            var existingAtSequence = await _inboxRepository.GetBySequenceAsync(
                organizationId,
                branchId,
                operation.BranchSequence,
                ct);

            if (existingAtSequence is not null)
            {
                await LogConflictAuditAsync(
                    branchId,
                    operation,
                    "IDEMPOTENCY_MISMATCH",
                    $"Branch sequence {operation.BranchSequence} already exists in SYNC_INBOX under operation_id '{existingAtSequence.OperationId}'.",
                    expectedSequence,
                    ct);
                await _unitOfWork.CommitTransactionAsync(ct);

                return new OperationStepOutcome(
                    currentAppliedSequence,
                    new SyncOperationResultDto(
                        operation.OperationId,
                        operation.BranchSequence,
                        SyncDeliveryOutcome.CONFLICT,
                        expectedSequence,
                        "IDEMPOTENCY_MISMATCH",
                        $"Branch sequence {operation.BranchSequence} is already recorded under a different operation_id.",
                        Array.Empty<ApiErrorDetailDto>()),
                    ShouldHaltBatch: true);
            }

            // 3e. Causal dependency guard: if any active PARKED operation in this branch overlaps with
            //     this operation's dependency footprint (or either side is opaque), persist this operation
            //     as CONFLICT (DEPENDENCY_PARKED) along with its own footprint for transitive protection.
            var incomingFootprint = SyncDependencyExtractor.Extract(canonicalPayloadJson, operation.OperationType);
            var parkedBlocker = await _inboxRepository.FindOverlappingParkedBlockerAsync(
                organizationId,
                branchId,
                incomingFootprint.DependencyKeys,
                incomingFootprint.IsDependencyOpaque,
                maxSequenceExclusive: null,
                ct);

            if (parkedBlocker is not null)
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);

                var dependencyMessage = parkedBlocker.IsDependencyOpaque || incomingFootprint.IsDependencyOpaque
                    ? $"Operation cannot bypass parked operation '{parkedBlocker.OperationId}' (sequence {parkedBlocker.BranchSequence}) because causal dependencies are opaque."
                    : $"Operation depends on entities touched by parked operation '{parkedBlocker.OperationId}' (sequence {parkedBlocker.BranchSequence}). Resolve or discard the parked operation first.";

                return await PersistConflictInRecoveryTransactionAsync(
                    organizationId,
                    branchId,
                    operation,
                    canonicalPayloadJson,
                    "DEPENDENCY_PARKED",
                    dependencyMessage,
                    Array.Empty<ApiErrorDetailDto>(),
                    incomingFootprint,
                    ct);
            }

            // 4 & 5. Verify version, Stage 2 operation type, canonical SHA-256 hash parity, and apply exact branch facts.
            var applyResult = await _operationApplier.ApplyExactFactAsync(
                organizationId: organizationId,
                branchId: branchId,
                operationId: operation.OperationId,
                payloadVersion: operation.PayloadVersion,
                expectedPayloadHash: operation.PayloadHash,
                canonicalPayloadJson: canonicalPayloadJson,
                expectedOperationType: operation.OperationType,
                ct: ct);

            if (!applyResult.IsApplied)
            {
                // Roll back the business transaction completely before opening a fresh recovery transaction
                // so zero partial batches, stock mutations, or ledger rows survive a deterministic conflict.
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);

                var conflictCode = applyResult.ConflictCode ?? "SYNC_OPERATION_CONFLICT";
                var conflictMessage = applyResult.Message ?? ErrorMessages.Conflict;

                return await PersistConflictInRecoveryTransactionAsync(
                    organizationId,
                    branchId,
                    operation,
                    canonicalPayloadJson,
                    conflictCode,
                    conflictMessage,
                    applyResult.Details ?? Array.Empty<ApiErrorDetailDto>(),
                    incomingFootprint,
                    ct);
            }

            // 6. Atomically persist APPLIED inbox record and advance branch cursor by +1.
            var appliedInbox = SyncInbox.CreateReceived(
                operationId: operation.OperationId,
                organizationId: organizationId,
                branchId: branchId,
                branchSequence: operation.BranchSequence,
                payloadVersion: operation.PayloadVersion,
                payloadHash: operation.PayloadHash,
                payload: canonicalPayloadJson,
                receivedAt: _dateTimeProvider.UtcNow);
            appliedInbox.MarkApplied();

            await _inboxRepository.AddAsync(appliedInbox, ct);
            cursor.AdvanceAppliedSequence(operation.BranchSequence);

            await _unitOfWork.CommitTransactionAsync(ct);

            return new OperationStepOutcome(
                cursor.LastAppliedSequence,
                new SyncOperationResultDto(
                    operation.OperationId,
                    operation.BranchSequence,
                    SyncDeliveryOutcome.APPLIED,
                    null,
                    null,
                    null,
                    Array.Empty<ApiErrorDetailDto>()),
                ShouldHaltBatch: false);
        }
        catch (Exception exception)
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);

            // Transient errors (deadlock 40P01, serialization 40001, DbUpdateConcurrencyException, cancellation)
            // MUST propagate without marking the operation as CONFLICT.
            if (SyncConflictClassifier.IsTransient(exception))
            {
                throw;
            }

            if (SyncConflictClassifier.TryClassifyDeterministicConflict(exception, out var conflictCode, out var conflictMessage))
            {
                return await PersistConflictInRecoveryTransactionAsync(
                    organizationId,
                    branchId,
                    operation,
                    canonicalPayloadJson,
                    conflictCode,
                    conflictMessage,
                    Array.Empty<ApiErrorDetailDto>(),
                    dependencyFootprint: null,
                    ct);
            }

            throw;
        }
    }

    private async Task<OperationStepOutcome> PersistConflictInRecoveryTransactionAsync(
        Guid organizationId,
        Guid branchId,
        SyncOperationItemRequest operation,
        string canonicalPayloadJson,
        string conflictCode,
        string conflictMessage,
        IReadOnlyList<ApiErrorDetailDto> conflictDetails,
        SyncDependencyFootprint? dependencyFootprint,
        CancellationToken ct)
    {
        await _unitOfWork.BeginTransactionAsync(ct);
        try
        {
            // Re-lock SYNC_BRANCH_CURSOR via FOR UPDATE after the earlier rollback released the row lock,
            // then re-check SYNC_INBOX and cursor state so a concurrent push racing on the same branch
            // never triggers a duplicate-key (23505) HTTP 500 error.
            var cursor = await _cursorRepository.GetOrCreateForUpdateAsync(organizationId, branchId, ct);
            var currentAppliedSequence = cursor.LastAppliedSequence;
            var expectedSequence = currentAppliedSequence + 1;

            var existingByOperationId = await _inboxRepository.GetByOperationIdAsync(
                organizationId,
                operation.OperationId,
                ct);

            if (existingByOperationId is not null)
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);

                var incomingRawHash = SyncCanonicalJson.ComputeSha256HexFromCanonicalJson(canonicalPayloadJson);
                var metadataMatches = existingByOperationId.BranchId == branchId
                    && existingByOperationId.BranchSequence == operation.BranchSequence
                    && existingByOperationId.PayloadVersion == operation.PayloadVersion
                    && string.Equals(existingByOperationId.PayloadHash, operation.PayloadHash, StringComparison.Ordinal)
                    && string.Equals(incomingRawHash, existingByOperationId.PayloadHash, StringComparison.Ordinal);

                if (!metadataMatches)
                {
                    return new OperationStepOutcome(
                        currentAppliedSequence,
                        new SyncOperationResultDto(
                            operation.OperationId,
                            operation.BranchSequence,
                            SyncDeliveryOutcome.CONFLICT,
                            expectedSequence,
                            "IDEMPOTENCY_MISMATCH",
                            ErrorMessages.IdempotencyMismatch,
                            Array.Empty<ApiErrorDetailDto>()),
                        ShouldHaltBatch: true);
                }

                if (existingByOperationId.ProcessingStatus == SyncProcessingStatus.APPLIED)
                {
                    return new OperationStepOutcome(
                        currentAppliedSequence,
                        new SyncOperationResultDto(
                            operation.OperationId,
                            operation.BranchSequence,
                            SyncDeliveryOutcome.ALREADY_APPLIED,
                            null,
                            null,
                            "Operation was already applied.",
                            Array.Empty<ApiErrorDetailDto>()),
                        ShouldHaltBatch: false);
                }

                if (existingByOperationId.ProcessingStatus == SyncProcessingStatus.DISCARDED)
                {
                    return new OperationStepOutcome(
                        currentAppliedSequence,
                        new SyncOperationResultDto(
                            operation.OperationId,
                            operation.BranchSequence,
                            SyncDeliveryOutcome.DISCARDED,
                            null,
                            null,
                            "Operation was discarded by an operator and skipped.",
                            Array.Empty<ApiErrorDetailDto>()),
                        ShouldHaltBatch: false);
                }

                if (existingByOperationId.ProcessingStatus == SyncProcessingStatus.PARKED)
                {
                    return new OperationStepOutcome(
                        currentAppliedSequence,
                        new SyncOperationResultDto(
                            operation.OperationId,
                            operation.BranchSequence,
                            SyncDeliveryOutcome.PARKED,
                            null,
                            "OPERATION_PARKED",
                            "Operation is parked awaiting Cloud operator retry or discard.",
                            Array.Empty<ApiErrorDetailDto>()),
                        ShouldHaltBatch: false);
                }

                if (existingByOperationId.ProcessingStatus == SyncProcessingStatus.FAILED)
                {
                    return new OperationStepOutcome(
                        currentAppliedSequence,
                        new SyncOperationResultDto(
                            operation.OperationId,
                            operation.BranchSequence,
                            SyncDeliveryOutcome.FAILED,
                            expectedSequence,
                            "OPERATION_FAILED",
                            $"Operation is in {existingByOperationId.ProcessingStatus} status.",
                            Array.Empty<ApiErrorDetailDto>()),
                        ShouldHaltBatch: true);
                }

                return new OperationStepOutcome(
                    currentAppliedSequence,
                    new SyncOperationResultDto(
                        operation.OperationId,
                        operation.BranchSequence,
                        SyncDeliveryOutcome.CONFLICT,
                        expectedSequence,
                        conflictCode,
                        conflictMessage,
                        conflictDetails),
                    ShouldHaltBatch: true);
            }

            var existingAtSequence = await _inboxRepository.GetBySequenceAsync(
                organizationId,
                branchId,
                operation.BranchSequence,
                ct);

            if (existingAtSequence is not null || operation.BranchSequence != expectedSequence)
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);

                var isHeadBlocked = existingAtSequence is
                {
                    ProcessingStatus: SyncProcessingStatus.CONFLICT or SyncProcessingStatus.FAILED
                };

                var resolvedCode = isHeadBlocked
                    ? "QUEUE_HEAD_BLOCKED"
                    : operation.BranchSequence > expectedSequence
                        ? "SYNC_SEQUENCE_GAP"
                        : "IDEMPOTENCY_MISMATCH";

                var resolvedMessage = isHeadBlocked
                    ? $"Branch sync queue head at sequence {expectedSequence} is blocked by conflicting operation '{existingAtSequence!.OperationId}'."
                    : operation.BranchSequence > expectedSequence
                        ? $"Expected next contiguous branch_sequence {expectedSequence}, but received {operation.BranchSequence}."
                        : $"Branch sequence {operation.BranchSequence} is already recorded under a different operation_id.";

                return new OperationStepOutcome(
                    currentAppliedSequence,
                    new SyncOperationResultDto(
                        operation.OperationId,
                        operation.BranchSequence,
                        SyncDeliveryOutcome.CONFLICT,
                        expectedSequence,
                        resolvedCode,
                        resolvedMessage,
                        Array.Empty<ApiErrorDetailDto>()),
                    ShouldHaltBatch: true);
            }

            var resolvedFootprint = dependencyFootprint
                ?? SyncDependencyExtractor.Extract(canonicalPayloadJson, operation.OperationType);

            var conflictInbox = SyncInbox.CreateReceived(
                operationId: operation.OperationId,
                organizationId: organizationId,
                branchId: branchId,
                branchSequence: operation.BranchSequence,
                payloadVersion: operation.PayloadVersion,
                payloadHash: operation.PayloadHash,
                payload: canonicalPayloadJson,
                receivedAt: _dateTimeProvider.UtcNow);
            conflictInbox.SetDependencyFootprint(resolvedFootprint.DependencyKeys, resolvedFootprint.IsDependencyOpaque);
            conflictInbox.MarkConflict();

            await _inboxRepository.AddAsync(conflictInbox, ct);
            await LogConflictAuditAsync(branchId, operation, conflictCode, conflictMessage, expectedSequence, ct);

            await _unitOfWork.CommitTransactionAsync(ct);

            return new OperationStepOutcome(
                currentAppliedSequence,
                new SyncOperationResultDto(
                    operation.OperationId,
                    operation.BranchSequence,
                    SyncDeliveryOutcome.CONFLICT,
                    expectedSequence,
                    conflictCode,
                    conflictMessage,
                    conflictDetails),
                ShouldHaltBatch: true);
        }
        catch
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            throw;
        }
    }

    private Task LogConflictAuditAsync(
        Guid branchId,
        SyncOperationItemRequest operation,
        string conflictCode,
        string conflictMessage,
        long expectedSequence,
        CancellationToken ct)
    {
        return _auditLogger.LogAsync(
            action: SyncConflictAuditAction,
            entitySchema: "integration",
            entityName: "SYNC_INBOX",
            entityId: operation.OperationId,
            beforeData: null,
            afterData: new
            {
                operation.OperationId,
                operation.BranchSequence,
                operation.OperationType,
                operation.PayloadVersion,
                operation.PayloadHash,
                ExpectedNextSequence = expectedSequence,
                ConflictCode = conflictCode,
                Message = conflictMessage
            },
            branchId: branchId,
            actorTypeOverride: AuditActorType.SYSTEM,
            ct: ct);
    }

    private sealed record OperationStepOutcome(
        long HighestContiguousAppliedSequence,
        SyncOperationResultDto Result,
        bool ShouldHaltBatch);
}

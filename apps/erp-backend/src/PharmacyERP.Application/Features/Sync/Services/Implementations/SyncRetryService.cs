namespace PharmacyERP.Application.Features.Sync.Services.Implementations;

/// <summary>
/// Cloud-side operator-authorized conflict retry engine (<c>POST /api/v1/sync/operations/{operationId}/retry</c>).
/// Enforces Blueprint §4.3 and §8.9.2 invariants: Cloud-only runtime, <c>Admin</c> role with
/// <c>sync:retry</c> scope, branch authorization, exclusive <c>SYNC_BRANCH_CURSOR</c> locking,
/// strict head-of-line (<c>LastAppliedSequence + 1</c>) ordering, immutable stored payload SHA-256
/// verification, preservation of the first terminal <see cref="SyncInbox.ResultCode"/>, and
/// operator-attributed audit trail recording for both successful and failed retry attempts.
/// </summary>
public sealed class SyncRetryService : ISyncRetryService
{
    private const string SyncRetrySucceededAuditAction = "SYNC_RETRY_SUCCEEDED";
    private const string SyncRetryFailedAuditAction = "SYNC_RETRY_FAILED";
    private const string IrreparablePayloadHashMismatchCode = "IRREPARABLE_PAYLOAD_HASH_MISMATCH";
    private const string IrreparablePayloadHashMismatchMessage =
        "Stored sync payload failed SHA-256 integrity verification and cannot be retried.";
    private const string RequiredRetryScope = "sync:retry";

    private readonly ISyncInboxRepository _inboxRepository;
    private readonly ISyncBranchCursorRepository _cursorRepository;
    private readonly ISyncOperationApplier _operationApplier;
    private readonly IAuditLogger _auditLogger;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUser _currentUser;
    private readonly IRuntimeModeProvider _runtimeMode;

    public SyncRetryService(
        ISyncInboxRepository inboxRepository,
        ISyncBranchCursorRepository cursorRepository,
        ISyncOperationApplier operationApplier,
        IAuditLogger auditLogger,
        IUnitOfWork unitOfWork,
        ITenantContext tenantContext,
        ICurrentUser currentUser,
        IRuntimeModeProvider runtimeMode)
    {
        _inboxRepository = inboxRepository;
        _cursorRepository = cursorRepository;
        _operationApplier = operationApplier;
        _auditLogger = auditLogger;
        _unitOfWork = unitOfWork;
        _tenantContext = tenantContext;
        _currentUser = currentUser;
        _runtimeMode = runtimeMode;
    }

    /// <inheritdoc />
    public async Task<Result<SyncOperationResultDto>> RetryOperationAsync(
        Guid operationId,
        RetrySyncOperationRequest request,
        CancellationToken ct = default)
    {
        // 1. Cloud-only endpoint guard: return 404 NOT_FOUND on BranchLocal runtime (aligned with RuntimeModeGuardMiddleware).
        if (_runtimeMode.CurrentMode != ErpRuntimeMode.Cloud)
        {
            return Result<SyncOperationResultDto>.Failure(
                ErrorCode.NOT_FOUND,
                ErrorMessages.CloudOnlyOperationUnavailable);
        }

        // 2. Active tenant and authenticated user guards (zero DB queries when unauthenticated or cross-tenant).
        if (!_tenantContext.IsTenantBound || !_tenantContext.OrganizationId.HasValue || !_currentUser.IsAuthenticated)
        {
            return Result<SyncOperationResultDto>.Failure(
                ErrorCode.UNAUTHORIZED,
                ErrorMessages.Unauthorized);
        }

        var organizationId = _tenantContext.OrganizationId.Value;

        if (!_currentUser.OrganizationId.HasValue || _currentUser.OrganizationId.Value != organizationId)
        {
            return Result<SyncOperationResultDto>.Failure(
                ErrorCode.FORBIDDEN,
                ErrorMessages.Forbidden);
        }

        // 3. RBAC + explicit scope guard: requires Admin role AND exact "sync:retry" scope.
        var isAdmin = string.Equals(_currentUser.Role, nameof(UserRole.Admin), StringComparison.OrdinalIgnoreCase);
        var hasRetryScope = _currentUser.Scopes is not null
            && _currentUser.Scopes.Contains(RequiredRetryScope, StringComparer.Ordinal);

        if (!isAdmin || !hasRetryScope)
        {
            return Result<SyncOperationResultDto>.Failure(
                ErrorCode.FORBIDDEN,
                ErrorMessages.Forbidden);
        }

        // 4. Input validation emitting exact snake_case ApiErrorDetailDto.Field names.
        var validationErrors = new List<ApiErrorDetailDto>();
        if (operationId == Guid.Empty)
        {
            validationErrors.Add(new ApiErrorDetailDto("operation_id", "OperationId is required."));
        }

        validationErrors.AddRange(SyncValidators.ValidateRetryRequest(request));
        if (validationErrors.Count > 0)
        {
            return Result<SyncOperationResultDto>.Failure(
                ErrorCode.VALIDATION_ERROR,
                ErrorMessages.ValidationError,
                validationErrors);
        }

        var normalizedReason = request.Reason.Trim();

        SyncInbox? inbox = null;
        var branchId = Guid.Empty;
        var branchSequence = 0L;
        var currentAppliedSequence = 0L;
        var expectedSequence = 0L;
        SyncResultCode? originalResultCode = null;
        SyncOperationType? resolvedOperationType = null;
        object? beforeAuditState = null;
        var retryAttemptStarted = false;
        var wasParked = false;
        RetryFailureOutcome failureOutcome;

        await _unitOfWork.BeginTransactionAsync(ct);
        try
        {
            // 5. Lookup target BranchId read-only BEFORE acquiring exclusive cursor lock so unauthorized
            //    callers cannot contend on another branch's cursor, and concurrent retries reload fresh
            //    tracked state inside the FOR UPDATE lock (GA-044).
            var targetBranchId = await _inboxRepository.GetBranchIdReadOnlyAsync(organizationId, operationId, ct);
            if (!targetBranchId.HasValue)
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                return Result<SyncOperationResultDto>.Failure(
                    ErrorCode.NOT_FOUND,
                    ErrorMessages.NotFound);
            }

            // 6. Enforce branch scope BEFORE acquiring exclusive cursor row lock.
            if (!_currentUser.CanAccessBranch(targetBranchId.Value))
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                return Result<SyncOperationResultDto>.Failure(
                    ErrorCode.FORBIDDEN_BRANCH,
                    ErrorMessages.ForbiddenBranch);
            }

            // 7. Acquire exclusive FOR UPDATE row lock on SYNC_BRANCH_CURSOR to serialize concurrent
            //    pushes and retries around the exact head-of-line contiguous sequence boundary, then
            //    load the tracked SYNC_INBOX entry fresh inside the lock.
            var cursor = await _cursorRepository.GetOrCreateForUpdateAsync(organizationId, targetBranchId.Value, ct);

            inbox = await _inboxRepository.GetByOperationIdAsync(organizationId, operationId, ct);
            if (inbox is null)
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                return Result<SyncOperationResultDto>.Failure(
                    ErrorCode.NOT_FOUND,
                    ErrorMessages.NotFound);
            }

            branchId = inbox.BranchId;
            branchSequence = inbox.BranchSequence;
            currentAppliedSequence = cursor.LastAppliedSequence;
            expectedSequence = currentAppliedSequence + 1;
            originalResultCode = inbox.ResultCode;

            // 8. Enforce CONFLICT or PARKED retry state, head-of-line ordering (for CONFLICT),
            //    and out-of-order causal dependency safety (for PARKED) inside the FOR UPDATE cursor lock.
            wasParked = inbox.ProcessingStatus == SyncProcessingStatus.PARKED;
            if (inbox.ProcessingStatus is not (SyncProcessingStatus.CONFLICT or SyncProcessingStatus.PARKED))
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                return Result<SyncOperationResultDto>.Failure(
                    ErrorCode.INVALID_STATE_TRANSITION,
                    $"Sync operation '{operationId}' cannot be retried because its processing status is '{inbox.ProcessingStatus}'; expected '{SyncProcessingStatus.CONFLICT}' or '{SyncProcessingStatus.PARKED}'.");
            }

            if (!wasParked)
            {
                if (inbox.BranchSequence != expectedSequence)
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return Result<SyncOperationResultDto>.Failure(
                        ErrorCode.INVALID_STATE_TRANSITION,
                        $"Sync operation '{operationId}' at branch sequence {inbox.BranchSequence} is not at the branch queue head (expected next contiguous sequence {expectedSequence}).");
                }
            }
            else
            {
                // Out-of-order retry guard: reject retrying a later PARKED operation if any earlier PARKED
                // operation in the same branch is opaque, shares dependency keys, or if this operation is opaque.
                var parkedFootprint = SyncOperationParkCoordinator.ResolveFootprint(inbox);
                var earlierBlocker = await _inboxRepository.FindOverlappingParkedBlockerAsync(
                    organizationId,
                    inbox.BranchId,
                    parkedFootprint.DependencyKeys,
                    parkedFootprint.IsDependencyOpaque,
                    maxSequenceExclusive: inbox.BranchSequence,
                    ct);

                if (earlierBlocker is not null)
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return Result<SyncOperationResultDto>.Failure(
                        ErrorCode.INVALID_STATE_TRANSITION,
                        $"Parked sync operation '{operationId}' (sequence {inbox.BranchSequence}) cannot be retried before earlier overlapping parked operation '{earlierBlocker.OperationId}' (sequence {earlierBlocker.BranchSequence}) is resolved or discarded.");
                }
            }

            // Capture immutable pre-retry snapshot before any entity mutation.
            beforeAuditState = new
            {
                inbox.OperationId,
                inbox.BranchId,
                inbox.BranchSequence,
                inbox.ProcessingStatus,
                ResultCode = originalResultCode,
                LastAppliedSequence = currentAppliedSequence
            };

            // 9. Re-verify immutable stored payload against stored SHA-256 hash; never alter or edit payload.
            if (!TryComputeStoredPayloadHash(inbox.Payload, out var computedHash)
                || !string.Equals(computedHash, inbox.PayloadHash, StringComparison.Ordinal))
            {
                await _auditLogger.LogAsync(
                    action: SyncRetryFailedAuditAction,
                    entitySchema: "integration",
                    entityName: "SYNC_INBOX",
                    entityId: inbox.OperationId,
                    beforeData: beforeAuditState,
                    afterData: new
                    {
                        inbox.OperationId,
                        inbox.BranchId,
                        inbox.BranchSequence,
                        inbox.ProcessingStatus,
                        inbox.ResultCode,
                        LastAppliedSequence = currentAppliedSequence,
                        ExpectedNextSequence = expectedSequence,
                        Reason = normalizedReason,
                        ConflictCode = IrreparablePayloadHashMismatchCode,
                        Message = IrreparablePayloadHashMismatchMessage,
                        StoredPayloadHash = inbox.PayloadHash,
                        ComputedPayloadHash = computedHash
                    },
                    branchId: inbox.BranchId,
                    actorTypeOverride: null,
                    ct: ct);

                await _unitOfWork.CommitTransactionAsync(ct);

                return Result<SyncOperationResultDto>.Success(
                    new SyncOperationResultDto(
                        OperationId: inbox.OperationId,
                        BranchSequence: inbox.BranchSequence,
                        Status: wasParked ? SyncDeliveryOutcome.PARKED : SyncDeliveryOutcome.CONFLICT,
                        ExpectedNextSequence: wasParked ? null : expectedSequence,
                        ConflictCode: IrreparablePayloadHashMismatchCode,
                        Message: IrreparablePayloadHashMismatchMessage,
                        Details: Array.Empty<ApiErrorDetailDto>()));
            }

            // 10. Transition CONFLICT/PARKED -> RECEIVED (preserving immutable first ResultCode and parked metadata)
            //     and re-apply the exact retained branch payload.
            retryAttemptStarted = true;
            inbox.BeginAuthorizedRetry();

            var applyResult = await _operationApplier.ApplyExactFactAsync(
                organizationId: organizationId,
                branchId: inbox.BranchId,
                operationId: inbox.OperationId,
                payloadVersion: inbox.PayloadVersion,
                expectedPayloadHash: inbox.PayloadHash,
                canonicalPayloadJson: inbox.Payload,
                expectedOperationType: null,
                ct: ct);

            resolvedOperationType = applyResult.ResolvedOperationType;

            if (!applyResult.IsApplied)
            {
                var conflictCode = applyResult.ConflictCode ?? "SYNC_OPERATION_CONFLICT";
                var conflictMessage = applyResult.Message ?? ErrorMessages.Conflict;

                // Restore in-memory entity status to PARKED (if originally parked) or CONFLICT alongside
                // transaction rollback so tracked instances and unit-test harnesses observe exact post-rollback state.
                if (inbox.ProcessingStatus == SyncProcessingStatus.RECEIVED)
                {
                    if (wasParked)
                    {
                        inbox.RestoreParked();
                    }
                    else
                    {
                        inbox.MarkConflict();
                    }
                }

                // Roll back any partial business writes completely; the recovery audit transaction runs
                // strictly outside this try/catch so audit failures propagate directly without duplicate rollbacks.
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);

                failureOutcome = new RetryFailureOutcome(
                    conflictCode,
                    conflictMessage,
                    applyResult.Details ?? Array.Empty<ApiErrorDetailDto>());
            }
            else
            {
                // 11. On success: mark inbox APPLIED (preserving original immutable ResultCode).
                //     Advance cursor contiguously by +1 ONLY for non-parked head-of-line retries
                //     (parked operations already advanced the cursor when parked).
                inbox.MarkApplied();
                if (!wasParked)
                {
                    cursor.AdvanceAppliedSequence(inbox.BranchSequence);
                }

                await _auditLogger.LogAsync(
                    action: SyncRetrySucceededAuditAction,
                    entitySchema: "integration",
                    entityName: "SYNC_INBOX",
                    entityId: inbox.OperationId,
                    beforeData: beforeAuditState,
                    afterData: new
                    {
                        inbox.OperationId,
                        inbox.BranchId,
                        inbox.BranchSequence,
                        inbox.ProcessingStatus,
                        inbox.ResultCode,
                        LastAppliedSequence = cursor.LastAppliedSequence,
                        OperationType = resolvedOperationType,
                        Reason = normalizedReason
                    },
                    branchId: inbox.BranchId,
                    actorTypeOverride: null,
                    ct: ct);

                await _unitOfWork.CommitTransactionAsync(ct);

                return Result<SyncOperationResultDto>.Success(
                    new SyncOperationResultDto(
                        OperationId: inbox.OperationId,
                        BranchSequence: inbox.BranchSequence,
                        Status: SyncDeliveryOutcome.APPLIED,
                        ExpectedNextSequence: null,
                        ConflictCode: null,
                        Message: null,
                        Details: Array.Empty<ApiErrorDetailDto>()));
            }
        }
        catch (Exception exception)
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);

            // Transient errors (deadlock 40P01, serialization 40001, DbUpdateConcurrencyException, cancellation)
            // MUST propagate without writing a deterministic conflict failure audit transaction.
            if (SyncConflictClassifier.IsTransient(exception))
            {
                throw;
            }

            if (retryAttemptStarted
                && SyncConflictClassifier.TryClassifyDeterministicConflict(exception, out var conflictCode, out var conflictMessage))
            {
                if (inbox is { ProcessingStatus: SyncProcessingStatus.RECEIVED })
                {
                    if (wasParked)
                    {
                        inbox.RestoreParked();
                    }
                    else
                    {
                        inbox.MarkConflict();
                    }
                }

                failureOutcome = new RetryFailureOutcome(
                    conflictCode,
                    conflictMessage,
                    Array.Empty<ApiErrorDetailDto>());
            }
            else
            {
                throw;
            }
        }

        // Persist the failure audit in an isolated Transaction #2 strictly outside Transaction #1's
        // try/catch so any failure while writing the audit rolls back Transaction #2 once and propagates.
        var restoredStatus = wasParked ? SyncProcessingStatus.PARKED : SyncProcessingStatus.CONFLICT;
        await PersistRetryFailureAuditAsync(
            operationId: operationId,
            branchId: branchId,
            branchSequence: branchSequence,
            currentAppliedSequence: currentAppliedSequence,
            expectedSequence: expectedSequence,
            restoredProcessingStatus: restoredStatus,
            originalResultCode: originalResultCode,
            beforeAuditState: beforeAuditState,
            conflictCode: failureOutcome.ConflictCode,
            conflictMessage: failureOutcome.ConflictMessage,
            normalizedReason: normalizedReason,
            resolvedOperationType: resolvedOperationType,
            ct: ct);

        return Result<SyncOperationResultDto>.Success(
            new SyncOperationResultDto(
                OperationId: operationId,
                BranchSequence: branchSequence,
                Status: wasParked ? SyncDeliveryOutcome.PARKED : SyncDeliveryOutcome.CONFLICT,
                ExpectedNextSequence: wasParked ? null : expectedSequence,
                ConflictCode: failureOutcome.ConflictCode,
                Message: failureOutcome.ConflictMessage,
                Details: failureOutcome.Details));
    }

    private async Task PersistRetryFailureAuditAsync(
        Guid operationId,
        Guid branchId,
        long branchSequence,
        long currentAppliedSequence,
        long expectedSequence,
        SyncProcessingStatus restoredProcessingStatus,
        SyncResultCode? originalResultCode,
        object? beforeAuditState,
        string conflictCode,
        string conflictMessage,
        string normalizedReason,
        SyncOperationType? resolvedOperationType,
        CancellationToken ct)
    {
        await _unitOfWork.BeginTransactionAsync(ct);
        try
        {
            await _auditLogger.LogAsync(
                action: SyncRetryFailedAuditAction,
                entitySchema: "integration",
                entityName: "SYNC_INBOX",
                entityId: operationId,
                beforeData: beforeAuditState,
                afterData: new
                {
                    OperationId = operationId,
                    BranchId = branchId,
                    BranchSequence = branchSequence,
                    ProcessingStatus = restoredProcessingStatus,
                    ResultCode = originalResultCode,
                    LastAppliedSequence = currentAppliedSequence,
                    ExpectedNextSequence = expectedSequence,
                    OperationType = resolvedOperationType,
                    ConflictCode = conflictCode,
                    Message = conflictMessage,
                    Reason = normalizedReason
                },
                branchId: branchId,
                actorTypeOverride: null,
                ct: ct);

            await _unitOfWork.CommitTransactionAsync(ct);
        }
        catch
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            throw;
        }
    }

    private static bool TryComputeStoredPayloadHash(string? storedPayload, out string? computedHash)
    {
        if (string.IsNullOrWhiteSpace(storedPayload))
        {
            computedHash = null;
            return false;
        }

        try
        {
            // Re-canonicalize stored JSONB text before hashing because PostgreSQL jsonb may reformat
            // whitespace, reorder object keys, or retain trailing decimal zeros on roundtrip.
            computedHash = SyncCanonicalJson.ComputeSha256HexFromJson(storedPayload);
            return true;
        }
        catch (ArgumentException)
        {
            computedHash = null;
            return false;
        }
        catch (JsonException)
        {
            computedHash = null;
            return false;
        }
    }

    private sealed record RetryFailureOutcome(
        string ConflictCode,
        string ConflictMessage,
        IReadOnlyList<ApiErrorDetailDto> Details);
}

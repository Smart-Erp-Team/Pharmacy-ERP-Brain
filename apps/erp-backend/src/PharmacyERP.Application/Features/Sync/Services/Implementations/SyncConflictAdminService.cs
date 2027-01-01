using PharmacyERP.Application.Common.Extensions;

namespace PharmacyERP.Application.Features.Sync.Services.Implementations;

/// <summary>
/// Implements Cloud-only sync conflict triage, safe head-of-line Discard/Quarantine (never deleting
/// <c>SYNC_INBOX</c>, preserving immutable <c>result_code = CONFLICT</c>, advancing cursor under
/// <c>FOR UPDATE</c> lock, and capturing <c>SYNC_CONFLICT_RECONCILIATION</c> + <c>AUDIT_LOG</c>),
/// and operator reconciliation resolution without silent stock/sales writes.
/// </summary>
public sealed class SyncConflictAdminService : ISyncConflictAdminService
{
    private const string RequiredRetryScope = "sync:retry";
    private const string DiscardedAuditAction = "SYNC_OPERATION_DISCARDED";
    private const string ReconciliationResolvedAuditAction = "SYNC_RECONCILIATION_RESOLVED";

    private readonly ISyncInboxRepository _inboxRepository;
    private readonly ISyncBranchCursorRepository _cursorRepository;
    private readonly ISyncConflictReconciliationRepository _reconciliationRepository;
    private readonly IBranchRepository _branchRepository;
    private readonly IAuditLogRepository _auditLogRepository;
    private readonly IAuditLogger _auditLogger;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUser _currentUser;
    private readonly IRuntimeModeProvider _runtimeMode;
    private readonly IDateTimeProvider _clock;

    public SyncConflictAdminService(
        ISyncInboxRepository inboxRepository,
        ISyncBranchCursorRepository cursorRepository,
        ISyncConflictReconciliationRepository reconciliationRepository,
        IBranchRepository branchRepository,
        IAuditLogRepository auditLogRepository,
        IAuditLogger auditLogger,
        IUnitOfWork unitOfWork,
        ITenantContext tenantContext,
        ICurrentUser currentUser,
        IRuntimeModeProvider runtimeMode,
        IDateTimeProvider clock)
    {
        _inboxRepository = inboxRepository;
        _cursorRepository = cursorRepository;
        _reconciliationRepository = reconciliationRepository;
        _branchRepository = branchRepository;
        _auditLogRepository = auditLogRepository;
        _auditLogger = auditLogger;
        _unitOfWork = unitOfWork;
        _tenantContext = tenantContext;
        _currentUser = currentUser;
        _runtimeMode = runtimeMode;
        _clock = clock;
    }

    public async Task<Result<PagedResult<SyncConflictItemDto>>> GetConflictsAsync(
        Guid? branchId,
        SyncConflictStatusFilter status,
        int page,
        int pageSize,
        CancellationToken ct = default)
    {
        var guardError = CheckSyncAdminAccess<PagedResult<SyncConflictItemDto>>(out var organizationId, out _);
        if (guardError is not null)
        {
            return guardError;
        }

        var validationErrors = SyncValidators.ValidateConflictListPagination(branchId, page, pageSize).ToList();
        if (!Enum.IsDefined(status))
        {
            validationErrors.Add(new ApiErrorDetailDto("status", "Status must be one of CONFLICT, DISCARDED, FAILED, PARKED, or ALL."));
        }

        if (validationErrors.Count > 0)
        {
            return Result<PagedResult<SyncConflictItemDto>>.Failure(
                ErrorCode.VALIDATION_ERROR,
                ErrorMessages.ValidationError,
                validationErrors);
        }

        if (branchId.HasValue && !_currentUser.CanAccessBranch(branchId.Value))
        {
            return Result<PagedResult<SyncConflictItemDto>>.Failure(ErrorCode.FORBIDDEN_BRANCH, ErrorMessages.ForbiddenBranch);
        }

        var allowedBranchIds = _currentUser.GetAllowedOperationalBranchIds();

        await _unitOfWork.BeginTransactionAsync(ct);
        try
        {
            var pagedInbox = await _inboxRepository.GetConflictsPagedAsync(
                organizationId,
                allowedBranchIds,
                branchId,
                status,
                page,
                pageSize,
                ct);

            if (pagedInbox.Items.Count == 0)
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                return Result<PagedResult<SyncConflictItemDto>>.Success(
                    new PagedResult<SyncConflictItemDto>(Array.Empty<SyncConflictItemDto>(), page, pageSize, pagedInbox.TotalCount));
            }

            var branchIds = pagedInbox.Items.Select(item => item.BranchId).Distinct().ToArray();
            var operationIds = pagedInbox.Items.Select(item => item.OperationId).Distinct().ToArray();

            var branches = await _branchRepository.GetByIdsReadOnlyAsync(organizationId, branchIds, ct);
            var cursors = await _cursorRepository.GetByBranchesAsync(organizationId, branchIds, ct);
            var reconciliations = await _reconciliationRepository.GetByOperationIdsReadOnlyAsync(organizationId, operationIds, ct);
            var latestErrors = await _auditLogRepository.GetLatestSyncErrorsByOperationIdsAsync(organizationId, operationIds, ct);

            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);

            var items = new List<SyncConflictItemDto>(pagedInbox.Items.Count);
            foreach (var inbox in pagedInbox.Items)
            {
                branches.TryGetValue(inbox.BranchId, out var branch);
                cursors.TryGetValue(inbox.BranchId, out var cursor);
                reconciliations.TryGetValue(inbox.OperationId, out var reconciliation);
                latestErrors.TryGetValue(inbox.OperationId, out var auditError);

                var lastAppliedSequence = cursor?.LastAppliedSequence ?? 0L;
                var isHeadOfLine = inbox.BranchSequence == lastAppliedSequence + 1;
                var extracted = SyncPayloadSummaryExtractor.Extract(inbox.Payload);
                var (lastErrorCode, lastErrorMessage) = ExtractErrorFromAudit(auditError?.AfterData);

                var reconciliationState = reconciliation?.ReconciliationStatus switch
                {
                    SyncReconciliationStatus.PENDING_REVIEW => SyncOperationReconciliationState.PENDING_REVIEW,
                    SyncReconciliationStatus.RESOLVED_ADJUSTED => SyncOperationReconciliationState.RESOLVED_ADJUSTED,
                    SyncReconciliationStatus.RESOLVED_NO_ACTION => SyncOperationReconciliationState.RESOLVED_NO_ACTION,
                    _ => SyncOperationReconciliationState.NONE
                };

                items.Add(new SyncConflictItemDto(
                    OperationId: inbox.OperationId,
                    BranchId: inbox.BranchId,
                    BranchCode: branch?.BranchCode ?? string.Empty,
                    BranchName: branch?.Name ?? string.Empty,
                    BranchSequence: inbox.BranchSequence,
                    OperationType: extracted.OperationType,
                    ProcessingStatus: inbox.ProcessingStatus,
                    ResultCode: inbox.ResultCode,
                    ReceivedAt: inbox.ReceivedAt,
                    IsHeadOfLine: isHeadOfLine,
                    DocumentSummary: extracted.DocumentSummary,
                    ReconciliationStatus: reconciliationState,
                    LastErrorCode: lastErrorCode,
                    LastErrorMessage: lastErrorMessage));
            }

            return Result<PagedResult<SyncConflictItemDto>>.Success(
                new PagedResult<SyncConflictItemDto>(items, page, pageSize, pagedInbox.TotalCount));
        }
        catch
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            throw;
        }
    }

    public async Task<Result<SyncDiscardOperationResponse>> DiscardOperationAsync(
        Guid operationId,
        DiscardSyncOperationRequest request,
        CancellationToken ct = default)
    {
        var guardError = CheckSyncAdminAccess<SyncDiscardOperationResponse>(out var organizationId, out var actorUserId);
        if (guardError is not null)
        {
            return guardError;
        }

        var validationErrors = new List<ApiErrorDetailDto>();
        if (operationId == Guid.Empty)
        {
            validationErrors.Add(new ApiErrorDetailDto("operation_id", "OperationId is required."));
        }

        validationErrors.AddRange(SyncValidators.ValidateDiscardRequest(request));
        if (validationErrors.Count > 0)
        {
            return Result<SyncDiscardOperationResponse>.Failure(
                ErrorCode.VALIDATION_ERROR,
                ErrorMessages.ValidationError,
                validationErrors);
        }

        var normalizedReasonCode = request.ReasonCode.Trim();
        var normalizedReason = request.Reason.Trim();
        var now = _clock.UtcNow;

        await _unitOfWork.BeginTransactionAsync(ct);
        try
        {
            // Check branch ownership BEFORE acquiring the exclusive FOR UPDATE cursor lock.
            var targetBranchId = await _inboxRepository.GetBranchIdReadOnlyAsync(organizationId, operationId, ct);
            if (!targetBranchId.HasValue)
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                return Result<SyncDiscardOperationResponse>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
            }

            if (!_currentUser.CanAccessBranch(targetBranchId.Value))
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                return Result<SyncDiscardOperationResponse>.Failure(ErrorCode.FORBIDDEN_BRANCH, ErrorMessages.ForbiddenBranch);
            }

            // Serialize discard against concurrent push and retry operations on the branch queue head.
            var cursor = await _cursorRepository.GetOrCreateForUpdateAsync(organizationId, targetBranchId.Value, ct);
            var inbox = await _inboxRepository.GetByOperationIdAsync(organizationId, operationId, ct);
            if (inbox is null)
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                return Result<SyncDiscardOperationResponse>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
            }

            var wasParked = inbox.ProcessingStatus == SyncProcessingStatus.PARKED;
            if (inbox.ProcessingStatus is not (SyncProcessingStatus.CONFLICT or SyncProcessingStatus.FAILED or SyncProcessingStatus.PARKED))
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                return Result<SyncDiscardOperationResponse>.Failure(
                    ErrorCode.INVALID_STATE_TRANSITION,
                    $"Sync operation '{operationId}' cannot be discarded because its processing status is '{inbox.ProcessingStatus}'; expected CONFLICT, FAILED, or PARKED.");
            }

            if (!wasParked)
            {
                var expectedSequence = cursor.LastAppliedSequence + 1;
                if (inbox.BranchSequence != expectedSequence)
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return Result<SyncDiscardOperationResponse>.Failure(
                        ErrorCode.INVALID_STATE_TRANSITION,
                        $"Sync operation '{operationId}' at branch sequence {inbox.BranchSequence} is not at the branch queue head (expected next contiguous sequence {expectedSequence}).");
                }
            }

            var previousLastAppliedSequence = cursor.LastAppliedSequence;
            var beforeAuditState = new
            {
                inbox.OperationId,
                inbox.BranchId,
                inbox.BranchSequence,
                inbox.ProcessingStatus,
                inbox.ResultCode,
                LastAppliedSequence = previousLastAppliedSequence
            };

            // Safely parse raw JSON payload even when corrupted so quarantine never fails to unblock the queue.
            var extractedSummary = SyncPayloadSummaryExtractor.Extract(inbox.Payload);

            inbox.DiscardForRecovery();
            if (!wasParked)
            {
                cursor.AdvanceAppliedSequence(inbox.BranchSequence);
            }

            var reconciliation = SyncConflictReconciliation.Create(
                organizationId: organizationId,
                branchId: inbox.BranchId,
                operationId: inbox.OperationId,
                branchSequence: inbox.BranchSequence,
                operationType: extractedSummary.OperationType?.ToString(),
                discardedByUserId: actorUserId,
                discardedAt: now,
                discardReasonCode: normalizedReasonCode,
                discardReasonNote: normalizedReason,
                requiresReconciliation: request.RequiresReconciliation,
                extractedSummaryJson: extractedSummary.ExtractedSummaryJson);

            await _reconciliationRepository.AddAsync(reconciliation, ct);

            await _auditLogger.LogAsync(
                action: DiscardedAuditAction,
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
                    OperationType = extractedSummary.OperationType?.ToString(),
                    DiscardReasonCode = normalizedReasonCode,
                    DiscardReasonNote = normalizedReason,
                    RequiresReconciliation = request.RequiresReconciliation,
                    reconciliation.ReconciliationId,
                    reconciliation.ReconciliationStatus,
                    extractedSummary.DocumentSummary.IsPayloadCorrupt
                },
                branchId: inbox.BranchId,
                actorTypeOverride: null,
                ct: ct);

            await _unitOfWork.CommitTransactionAsync(ct);

            return Result<SyncDiscardOperationResponse>.Success(
                new SyncDiscardOperationResponse(
                    OperationId: inbox.OperationId,
                    BranchId: inbox.BranchId,
                    BranchSequence: inbox.BranchSequence,
                    ProcessingStatus: inbox.ProcessingStatus,
                    ResultCode: inbox.ResultCode,
                    NewLastAppliedSequence: cursor.LastAppliedSequence,
                    ReconciliationId: reconciliation.ReconciliationId,
                    ReconciliationStatus: reconciliation.ReconciliationStatus));
        }
        catch
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            throw;
        }
    }

    public async Task<Result<SyncParkOperationResponse>> ParkOperationAsync(
        Guid operationId,
        ParkSyncOperationRequest request,
        CancellationToken ct = default)
    {
        var guardError = CheckSyncAdminAccess<SyncParkOperationResponse>(out var organizationId, out _);
        if (guardError is not null)
        {
            return guardError;
        }

        var validationErrors = new List<ApiErrorDetailDto>();
        if (operationId == Guid.Empty)
        {
            validationErrors.Add(new ApiErrorDetailDto("operation_id", "OperationId is required."));
        }

        validationErrors.AddRange(SyncValidators.ValidateParkRequest(request));
        if (validationErrors.Count > 0)
        {
            return Result<SyncParkOperationResponse>.Failure(
                ErrorCode.VALIDATION_ERROR,
                ErrorMessages.ValidationError,
                validationErrors);
        }

        var normalizedReason = request.Reason.Trim();
        var now = _clock.UtcNow;

        await _unitOfWork.BeginTransactionAsync(ct);
        try
        {
            var targetBranchId = await _inboxRepository.GetBranchIdReadOnlyAsync(organizationId, operationId, ct);
            if (!targetBranchId.HasValue)
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                return Result<SyncParkOperationResponse>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
            }

            if (!_currentUser.CanAccessBranch(targetBranchId.Value))
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                return Result<SyncParkOperationResponse>.Failure(ErrorCode.FORBIDDEN_BRANCH, ErrorMessages.ForbiddenBranch);
            }

            var cursor = await _cursorRepository.GetOrCreateForUpdateAsync(organizationId, targetBranchId.Value, ct);
            var inbox = await _inboxRepository.GetByOperationIdAsync(organizationId, operationId, ct);
            if (inbox is null)
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                return Result<SyncParkOperationResponse>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
            }

            if (inbox.ProcessingStatus is not (SyncProcessingStatus.CONFLICT or SyncProcessingStatus.FAILED))
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                return Result<SyncParkOperationResponse>.Failure(
                    ErrorCode.INVALID_STATE_TRANSITION,
                    $"Sync operation '{operationId}' cannot be parked because its processing status is '{inbox.ProcessingStatus}'; expected CONFLICT or FAILED.");
            }

            var expectedSequence = cursor.LastAppliedSequence + 1;
            if (inbox.BranchSequence != expectedSequence)
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                return Result<SyncParkOperationResponse>.Failure(
                    ErrorCode.INVALID_STATE_TRANSITION,
                    $"Sync operation '{operationId}' at branch sequence {inbox.BranchSequence} is not at the branch queue head (expected next contiguous sequence {expectedSequence}).");
            }

            var footprint = SyncOperationParkCoordinator.ResolveFootprint(inbox);
            if (footprint.IsDependencyOpaque && !request.AllowOpaquePark)
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                return Result<SyncParkOperationResponse>.Failure(
                    ErrorCode.VALIDATION_ERROR,
                    "Operation payload dependencies are opaque and cannot be parked without explicit allow_opaque_park confirmation.",
                    new[]
                    {
                        new ApiErrorDetailDto(
                            "allow_opaque_park",
                            "Set allow_opaque_park to true to explicitly park an opaque payload (subsequent operations will remain blocked until resolved).")
                    });
            }

            var previousLastAppliedSequence = cursor.LastAppliedSequence;
            var beforeAuditState = new
            {
                inbox.OperationId,
                inbox.BranchId,
                inbox.BranchSequence,
                inbox.ProcessingStatus,
                inbox.ResultCode,
                LastAppliedSequence = previousLastAppliedSequence
            };

            // Manual park advances cursor by +1 and NEVER inserts into SYNC_CONFLICT_RECONCILIATION
            // (reconciliation is reserved strictly for /discard).
            inbox.ParkAfterConflict(now, autoParked: false, footprint.DependencyKeys, footprint.IsDependencyOpaque);
            cursor.AdvanceAppliedSequence(inbox.BranchSequence);

            await _auditLogger.LogAsync(
                action: SyncOperationParkCoordinator.ManualParkedAuditAction,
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
                    inbox.ParkedAt,
                    inbox.AutoParked,
                    inbox.IsDependencyOpaque,
                    DependencyKeysCount = inbox.DependencyKeys.Length,
                    LastAppliedSequence = cursor.LastAppliedSequence,
                    ConflictCode = "OPERATION_PARKED",
                    Message = normalizedReason,
                    Reason = normalizedReason
                },
                branchId: inbox.BranchId,
                actorTypeOverride: null,
                ct: ct);

            await _unitOfWork.CommitTransactionAsync(ct);

            return Result<SyncParkOperationResponse>.Success(
                new SyncParkOperationResponse(
                    OperationId: inbox.OperationId,
                    BranchId: inbox.BranchId,
                    BranchSequence: inbox.BranchSequence,
                    ProcessingStatus: inbox.ProcessingStatus,
                    ResultCode: inbox.ResultCode,
                    NewLastAppliedSequence: cursor.LastAppliedSequence,
                    ParkedAt: inbox.ParkedAt!.Value,
                    AutoParked: inbox.AutoParked,
                    IsDependencyOpaque: inbox.IsDependencyOpaque,
                    DependencyKeys: inbox.DependencyKeys));
        }
        catch
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            throw;
        }
    }

    public async Task<Result<PagedResult<SyncConflictReconciliationDto>>> GetReconciliationsAsync(
        Guid? branchId,
        SyncReconciliationStatus? status,
        int page,
        int pageSize,
        CancellationToken ct = default)
    {
        var guardError = CheckSyncAdminAccess<PagedResult<SyncConflictReconciliationDto>>(out var organizationId, out _);
        if (guardError is not null)
        {
            return guardError;
        }

        var validationErrors = SyncValidators.ValidateConflictListPagination(branchId, page, pageSize).ToList();
        if (status.HasValue && !Enum.IsDefined(status.Value))
        {
            validationErrors.Add(new ApiErrorDetailDto("status", "Status is not a valid SyncReconciliationStatus value."));
        }

        if (validationErrors.Count > 0)
        {
            return Result<PagedResult<SyncConflictReconciliationDto>>.Failure(
                ErrorCode.VALIDATION_ERROR,
                ErrorMessages.ValidationError,
                validationErrors);
        }

        if (branchId.HasValue && !_currentUser.CanAccessBranch(branchId.Value))
        {
            return Result<PagedResult<SyncConflictReconciliationDto>>.Failure(ErrorCode.FORBIDDEN_BRANCH, ErrorMessages.ForbiddenBranch);
        }

        var allowedBranchIds = _currentUser.GetAllowedOperationalBranchIds();

        await _unitOfWork.BeginTransactionAsync(ct);
        try
        {
            var paged = await _reconciliationRepository.GetPagedAsync(
                organizationId,
                allowedBranchIds,
                branchId,
                status,
                page,
                pageSize,
                ct);

            var branchIds = paged.Items.Select(item => item.BranchId).Distinct().ToArray();
            var branches = await _branchRepository.GetByIdsReadOnlyAsync(organizationId, branchIds, ct);

            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);

            var items = paged.Items
                .Select(item =>
                {
                    branches.TryGetValue(item.BranchId, out var branch);
                    return MapReconciliation(item, branch);
                })
                .ToArray();

            return Result<PagedResult<SyncConflictReconciliationDto>>.Success(
                new PagedResult<SyncConflictReconciliationDto>(items, page, pageSize, paged.TotalCount));
        }
        catch
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            throw;
        }
    }

    public async Task<Result<SyncConflictReconciliationDto>> ResolveReconciliationAsync(
        Guid reconciliationId,
        ResolveSyncReconciliationRequest request,
        CancellationToken ct = default)
    {
        var guardError = CheckSyncAdminAccess<SyncConflictReconciliationDto>(out var organizationId, out var actorUserId);
        if (guardError is not null)
        {
            return guardError;
        }

        var validationErrors = new List<ApiErrorDetailDto>();
        if (reconciliationId == Guid.Empty)
        {
            validationErrors.Add(new ApiErrorDetailDto("reconciliation_id", "ReconciliationId is required."));
        }

        validationErrors.AddRange(SyncValidators.ValidateResolveReconciliationRequest(request));
        if (validationErrors.Count > 0)
        {
            return Result<SyncConflictReconciliationDto>.Failure(
                ErrorCode.VALIDATION_ERROR,
                ErrorMessages.ValidationError,
                validationErrors);
        }

        var normalizedNote = request.Note.Trim();
        var now = _clock.UtcNow;

        await _unitOfWork.BeginTransactionAsync(ct);
        try
        {
            var targetBranchId = await _reconciliationRepository.GetBranchIdReadOnlyAsync(organizationId, reconciliationId, ct);
            if (!targetBranchId.HasValue)
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                return Result<SyncConflictReconciliationDto>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
            }

            if (!_currentUser.CanAccessBranch(targetBranchId.Value))
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                return Result<SyncConflictReconciliationDto>.Failure(ErrorCode.FORBIDDEN_BRANCH, ErrorMessages.ForbiddenBranch);
            }

            var reconciliation = await _reconciliationRepository.GetByIdAsync(organizationId, reconciliationId, ct);
            if (reconciliation is null)
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                return Result<SyncConflictReconciliationDto>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
            }

            if (reconciliation.ReconciliationStatus != SyncReconciliationStatus.PENDING_REVIEW)
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                return Result<SyncConflictReconciliationDto>.Failure(
                    ErrorCode.INVALID_STATE_TRANSITION,
                    $"Reconciliation '{reconciliationId}' cannot be resolved because its status is '{reconciliation.ReconciliationStatus}'; expected '{SyncReconciliationStatus.PENDING_REVIEW}'.");
            }

            var beforeState = new
            {
                reconciliation.ReconciliationId,
                reconciliation.OperationId,
                reconciliation.ReconciliationStatus
            };

            reconciliation.Resolve(request.Status, normalizedNote, actorUserId, now);

            var branch = await _branchRepository.GetByIdReadOnlyAsync(organizationId, reconciliation.BranchId, ct);

            await _auditLogger.LogAsync(
                action: ReconciliationResolvedAuditAction,
                entitySchema: "integration",
                entityName: "SYNC_CONFLICT_RECONCILIATION",
                entityId: reconciliation.ReconciliationId,
                beforeData: beforeState,
                afterData: new
                {
                    reconciliation.ReconciliationId,
                    reconciliation.OperationId,
                    reconciliation.BranchId,
                    reconciliation.BranchSequence,
                    reconciliation.ReconciliationStatus,
                    reconciliation.ResolutionNote,
                    reconciliation.ResolvedByUserId,
                    reconciliation.ResolvedAt
                },
                branchId: reconciliation.BranchId,
                actorTypeOverride: null,
                ct: ct);

            await _unitOfWork.CommitTransactionAsync(ct);

            return Result<SyncConflictReconciliationDto>.Success(MapReconciliation(reconciliation, branch));
        }
        catch
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            throw;
        }
    }

    private Result<T>? CheckSyncAdminAccess<T>(out Guid organizationId, out Guid actorUserId)
    {
        organizationId = Guid.Empty;
        actorUserId = Guid.Empty;

        if (_runtimeMode.CurrentMode != ErpRuntimeMode.Cloud)
        {
            return Result<T>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.CloudOnlyOperationUnavailable);
        }

        if (!_tenantContext.IsTenantBound || !_tenantContext.OrganizationId.HasValue || !_currentUser.IsAuthenticated)
        {
            return Result<T>.Failure(ErrorCode.UNAUTHORIZED, ErrorMessages.Unauthorized);
        }

        organizationId = _tenantContext.OrganizationId.Value;

        if (!_currentUser.OrganizationId.HasValue || _currentUser.OrganizationId.Value != organizationId)
        {
            return Result<T>.Failure(ErrorCode.FORBIDDEN, ErrorMessages.Forbidden);
        }

        var isAdmin = string.Equals(_currentUser.Role, nameof(UserRole.Admin), StringComparison.OrdinalIgnoreCase);
        var hasRetryScope = _currentUser.Scopes is not null
            && _currentUser.Scopes.Contains(RequiredRetryScope, StringComparer.Ordinal);

        if (!isAdmin || !hasRetryScope)
        {
            return Result<T>.Failure(ErrorCode.FORBIDDEN, ErrorMessages.Forbidden);
        }

        if (!_currentUser.UserId.HasValue || _currentUser.UserId.Value == Guid.Empty)
        {
            return Result<T>.Failure(ErrorCode.UNAUTHORIZED, ErrorMessages.Unauthorized);
        }

        actorUserId = _currentUser.UserId.Value;
        return null;
    }

    private static SyncConflictReconciliationDto MapReconciliation(SyncConflictReconciliation item, Branch? branch)
        => new(
            ReconciliationId: item.ReconciliationId,
            OrganizationId: item.OrganizationId,
            BranchId: item.BranchId,
            BranchCode: branch?.BranchCode ?? string.Empty,
            BranchName: branch?.Name ?? string.Empty,
            OperationId: item.OperationId,
            BranchSequence: item.BranchSequence,
            OperationType: item.OperationType,
            DiscardedByUserId: item.DiscardedByUserId,
            DiscardedAt: item.DiscardedAt,
            DiscardReasonCode: item.DiscardReasonCode,
            DiscardReasonNote: item.DiscardReasonNote,
            ReconciliationStatus: item.ReconciliationStatus,
            ResolutionNote: item.ResolutionNote,
            ResolvedByUserId: item.ResolvedByUserId,
            ResolvedAt: item.ResolvedAt,
            ExtractedSummaryJson: item.ExtractedSummaryJson);

    private static (string? ErrorCode, string? ErrorMessage) ExtractErrorFromAudit(string? afterDataJson)
    {
        if (string.IsNullOrWhiteSpace(afterDataJson))
        {
            return (null, null);
        }

        try
        {
            using var document = JsonDocument.Parse(afterDataJson);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return (null, null);
            }

            string? errorCode = TryReadStringIgnoreCase(root, "conflict_code", "ConflictCode");
            string? errorMessage = TryReadStringIgnoreCase(root, "message", "Message");
            return (errorCode, errorMessage);
        }
        catch (JsonException)
        {
            return (null, null);
        }
    }

    private static string? TryReadStringIgnoreCase(JsonElement obj, params string[] names)
    {
        foreach (var name in names)
        {
            if (obj.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String)
            {
                var value = prop.GetString();
                if (!string.IsNullOrWhiteSpace(value))
                {
                    return value;
                }
            }
        }

        return null;
    }
}

namespace PharmacyERP.Application.Features.Sync.Services.Implementations;

/// <summary>
/// Cloud-only authoritative status reconciliation service (<c>GET /api/v1/sync/operations/status</c>)
/// serving enrolled <c>BranchLocal</c> terminals so outbox sequence reconciliation and parked-op
/// polling never mark <c>PARKED</c> operations as synced prematurely.
/// </summary>
public sealed class SyncOperationStatusService : ISyncOperationStatusService
{
    public const int MaxOperationIdsPerLookup = 100;

    private readonly IBranchSyncAuthenticator _authenticator;
    private readonly ISyncInboxRepository _inboxRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IRuntimeModeProvider _runtimeMode;

    public SyncOperationStatusService(
        IBranchSyncAuthenticator authenticator,
        ISyncInboxRepository inboxRepository,
        IUnitOfWork unitOfWork,
        IRuntimeModeProvider runtimeMode)
    {
        _authenticator = authenticator;
        _inboxRepository = inboxRepository;
        _unitOfWork = unitOfWork;
        _runtimeMode = runtimeMode;
    }

    /// <inheritdoc />
    public async Task<Result<SyncOperationsStatusResponse>> GetOperationsStatusAsync(
        string? enrollmentToken,
        Guid branchId,
        IReadOnlyCollection<Guid>? operationIds,
        CancellationToken ct = default)
    {
        if (_runtimeMode.CurrentMode == ErpRuntimeMode.BranchLocal)
        {
            return Result<SyncOperationsStatusResponse>.Failure(
                ErrorCode.NOT_FOUND,
                ErrorMessages.CloudOnlyOperationUnavailable);
        }

        var authResult = await _authenticator.AuthenticateAsync(
            enrollmentToken,
            requestedOrganizationId: null,
            requestedBranchId: branchId != Guid.Empty ? branchId : null,
            ct);

        if (!authResult.IsSuccess || authResult.Value is null)
        {
            return Result<SyncOperationsStatusResponse>.Failure(
                authResult.ErrorCode ?? ErrorCode.UNAUTHORIZED,
                authResult.ErrorMessage ?? ErrorMessages.Unauthorized,
                authResult.ErrorDetails);
        }

        var validationErrors = SyncValidators.ValidateOperationsStatusParameters(branchId, operationIds);
        if (validationErrors.Count > 0)
        {
            return Result<SyncOperationsStatusResponse>.Failure(
                ErrorCode.VALIDATION_ERROR,
                ErrorMessages.ValidationError,
                validationErrors);
        }

        var organizationId = authResult.Value.OrganizationId;
        var distinctIds = operationIds!.Distinct().ToArray();

        IReadOnlyDictionary<Guid, SyncInbox> foundByOperationId;
        await _unitOfWork.BeginTransactionAsync(ct);
        try
        {
            foundByOperationId = await _inboxRepository.GetByOperationIdsForBranchReadOnlyAsync(
                organizationId,
                branchId,
                distinctIds,
                ct);
        }
        finally
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
        }

        var results = new List<SyncOperationStatusItemDto>(distinctIds.Length);
        foreach (var operationId in distinctIds)
        {
            if (foundByOperationId.TryGetValue(operationId, out var inbox))
            {
                var outcome = inbox.ProcessingStatus switch
                {
                    SyncProcessingStatus.APPLIED => SyncOperationStatusLookupOutcome.APPLIED,
                    SyncProcessingStatus.DISCARDED => SyncOperationStatusLookupOutcome.DISCARDED,
                    SyncProcessingStatus.PARKED => SyncOperationStatusLookupOutcome.PARKED,
                    SyncProcessingStatus.CONFLICT => SyncOperationStatusLookupOutcome.CONFLICT,
                    SyncProcessingStatus.FAILED => SyncOperationStatusLookupOutcome.FAILED,
                    _ => SyncOperationStatusLookupOutcome.NOT_FOUND
                };

                results.Add(new SyncOperationStatusItemDto(operationId, inbox.BranchSequence, outcome));
            }
            else
            {
                results.Add(new SyncOperationStatusItemDto(operationId, null, SyncOperationStatusLookupOutcome.NOT_FOUND));
            }
        }

        return Result<SyncOperationsStatusResponse>.Success(
            new SyncOperationsStatusResponse(organizationId, branchId, results));
    }
}

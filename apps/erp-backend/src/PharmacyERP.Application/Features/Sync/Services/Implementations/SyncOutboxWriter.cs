namespace PharmacyERP.Application.Features.Sync.Services.Implementations;

/// <summary>
/// Allocates rollback-safe, strictly contiguous per-branch sequence numbers from
/// <c>integration."SYNC_BRANCH_CURSOR"</c> and stages wire-aligned <see cref="SyncCanonicalJson"/>
/// SHA-256-hashed sync payloads into <c>integration."SYNC_OUTBOX"</c> within the caller's active
/// database transaction.
/// </summary>
public sealed class SyncOutboxWriter : ISyncOutboxWriter
{
    private readonly ISyncBranchCursorRepository _cursorRepository;
    private readonly ISyncOutboxRepository _outboxRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ITenantContext _tenantContext;
    private readonly IRuntimeModeProvider _runtimeMode;
    private readonly IDateTimeProvider _dateTimeProvider;

    public SyncOutboxWriter(
        ISyncBranchCursorRepository cursorRepository,
        ISyncOutboxRepository outboxRepository,
        IUnitOfWork unitOfWork,
        ITenantContext tenantContext,
        IRuntimeModeProvider runtimeMode,
        IDateTimeProvider dateTimeProvider)
    {
        _cursorRepository = cursorRepository;
        _outboxRepository = outboxRepository;
        _unitOfWork = unitOfWork;
        _tenantContext = tenantContext;
        _runtimeMode = runtimeMode;
        _dateTimeProvider = dateTimeProvider;
    }

    public async Task<Guid?> EnqueueAsync<TPayload>(
        Guid branchId,
        SyncOperationType operationType,
        Guid aggregateId,
        TPayload typedPayload,
        int payloadVersion = 1,
        CancellationToken ct = default)
    {
        // Cloud mode is authoritative and never produces outbound BranchLocal-to-Cloud sync operations.
        if (_runtimeMode.CurrentMode != ErpRuntimeMode.BranchLocal)
        {
            return null;
        }

        if (!_tenantContext.OrganizationId.HasValue || _tenantContext.OrganizationId.Value == Guid.Empty)
        {
            throw new InvalidOperationException("OrganizationId is required to enqueue sync outbox operations.");
        }

        // Sequence allocation MUST execute inside the business mutation's active transaction so a rollback
        // reverts the cursor increment and preserves strictly gap-free per-branch sequences (Blueprint §4.2).
        if (!_unitOfWork.HasActiveTransaction)
        {
            throw new InvalidOperationException("An active database transaction is required to enqueue sync outbox operations.");
        }

        if (branchId == Guid.Empty)
        {
            throw new ArgumentException("BranchId is required.", nameof(branchId));
        }

        if (aggregateId == Guid.Empty)
        {
            throw new ArgumentException("AggregateId is required.", nameof(aggregateId));
        }

        if (!Enum.IsDefined(operationType))
        {
            throw new ArgumentOutOfRangeException(nameof(operationType), operationType, "OperationType is not a defined SyncOperationType value.");
        }

        if (payloadVersion <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(payloadVersion), payloadVersion, "PayloadVersion must be greater than zero.");
        }

        ArgumentNullException.ThrowIfNull(typedPayload);

        var organizationId = _tenantContext.OrganizationId.Value;

        // Row-lock the branch cursor (SELECT ... FOR UPDATE) before allocating the next sequence number.
        var cursor = await _cursorRepository.GetOrCreateForUpdateAsync(organizationId, branchId, ct);
        var branchSequence = cursor.AllocateNextIssuedSequence();

        // Serialize once via SyncCanonicalJson (snake_case + string-only enums + sorted keys + normalized decimals)
        // and hash the resulting canonical UTF-8 payload directly to avoid double serialization.
        var canonicalJson = SyncCanonicalJson.SerializeToCanonicalJson(typedPayload);
        var payloadHash = SyncCanonicalJson.ComputeSha256HexFromCanonicalJson(canonicalJson);

        var outboxEntry = SyncOutbox.Create(
            operationId: Guid.NewGuid(),
            organizationId: organizationId,
            branchId: branchId,
            operationType: operationType,
            aggregateId: aggregateId,
            branchSequence: branchSequence,
            payloadVersion: payloadVersion,
            payloadHash: payloadHash,
            payload: canonicalJson,
            createdAt: _dateTimeProvider.UtcNow);

        await _outboxRepository.AddAsync(outboxEntry, ct);
        return outboxEntry.OperationId;
    }
}

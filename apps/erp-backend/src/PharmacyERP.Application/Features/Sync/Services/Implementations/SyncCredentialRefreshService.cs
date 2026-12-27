namespace PharmacyERP.Application.Features.Sync.Services.Implementations;

/// <summary>
/// Implements Cloud-only sliding runtime credential rotation (<c>POST /api/v1/sync/credential/refresh</c>).
/// Authenticates strictly against the current active <c>X-Branch-Enrollment-Token</c>
/// (<c>allowPreviousGraceCredential: false</c>), locks the <c>BRANCH_ENROLLMENT</c> row with
/// <c>FOR UPDATE</c> under tenant RLS, atomically moves the previous hash into the bounded grace slot,
/// and optionally supports <c>Idempotency-Key</c> replay using <see cref="IEnrollmentTokenProtector"/>
/// so mid-flight network drops never rotate twice.
/// </summary>
public sealed class SyncCredentialRefreshService : ISyncCredentialRefreshService
{
    private const string RotatedAuditAction = "branch.runtime_credential.rotated";
    private const string IdempotencyOperationScope = "sync.credential.refresh";
    private const int MaxIdempotencyKeyLength = 100;

    private readonly IBranchSyncAuthenticator _authenticator;
    private readonly IBranchEnrollmentRepository _enrollmentRepository;
    private readonly IAuditLogger _auditLogger;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IRuntimeModeProvider _runtimeMode;
    private readonly IDateTimeProvider _clock;
    private readonly SyncCredentialOptions _credentialOptions;
    private readonly IIdempotencyService? _idempotencyService;
    private readonly IEnrollmentTokenProtector? _tokenProtector;

    public SyncCredentialRefreshService(
        IBranchSyncAuthenticator authenticator,
        IBranchEnrollmentRepository enrollmentRepository,
        IAuditLogger auditLogger,
        IUnitOfWork unitOfWork,
        IRuntimeModeProvider runtimeMode,
        IDateTimeProvider clock,
        SyncCredentialOptions? credentialOptions = null,
        IIdempotencyService? idempotencyService = null,
        IEnrollmentTokenProtector? tokenProtector = null)
    {
        _authenticator = authenticator;
        _enrollmentRepository = enrollmentRepository;
        _auditLogger = auditLogger;
        _unitOfWork = unitOfWork;
        _runtimeMode = runtimeMode;
        _clock = clock;
        _credentialOptions = credentialOptions ?? new SyncCredentialOptions();
        _idempotencyService = idempotencyService;
        _tokenProtector = tokenProtector;
    }

    /// <inheritdoc />
    public async Task<Result<RefreshBranchCredentialResponse>> RefreshCredentialAsync(
        string? enrollmentToken,
        string? idempotencyKey = null,
        CancellationToken ct = default)
    {
        if (_runtimeMode.CurrentMode == ErpRuntimeMode.BranchLocal)
        {
            return Result<RefreshBranchCredentialResponse>.Failure(
                ErrorCode.NOT_FOUND,
                ErrorMessages.CloudOnlyOperationUnavailable);
        }

        // Sliding refresh MUST strictly reject the previous grace credential so a stolen or retried
        // previous token cannot double-rotate the active credential during the grace window.
        var authResult = await _authenticator.AuthenticateAsync(
            enrollmentToken,
            requestedOrganizationId: null,
            requestedBranchId: null,
            allowPreviousGraceCredential: false,
            ct);

        if (!authResult.IsSuccess || authResult.Value is null)
        {
            return Result<RefreshBranchCredentialResponse>.Failure(
                authResult.ErrorCode ?? ErrorCode.UNAUTHORIZED,
                authResult.ErrorMessage ?? ErrorMessages.InvalidEnrollmentToken,
                authResult.ErrorDetails);
        }

        string? normalizedIdempotencyKey = null;
        if (!string.IsNullOrWhiteSpace(idempotencyKey))
        {
            normalizedIdempotencyKey = idempotencyKey.Trim();
            if (normalizedIdempotencyKey.Length > MaxIdempotencyKeyLength)
            {
                return Result<RefreshBranchCredentialResponse>.Failure(
                    ErrorCode.VALIDATION_ERROR,
                    ErrorMessages.ValidationError,
                    new[] { new ApiErrorDetailDto("idempotency_key", $"IdempotencyKey cannot exceed {MaxIdempotencyKeyLength} characters.") });
            }
        }

        var organizationId = authResult.Value.OrganizationId;
        var branchId = authResult.Value.BranchId;
        var enrollmentId = authResult.Value.EnrollmentId;
        var presentedTokenHash = SHA256.HashData(Encoding.UTF8.GetBytes(enrollmentToken!.Trim()));

        await _unitOfWork.BeginTransactionAsync(ct);
        try
        {
            // Lock BRANCH_ENROLLMENT row under tenant RLS to serialize concurrent refreshes.
            var enrollment = await _enrollmentRepository.GetByEnrollmentIdForUpdateAsync(
                organizationId,
                enrollmentId,
                ct);

            var now = _clock.UtcNow;
            var idempotencyPayload = new
            {
                OrganizationId = organizationId,
                BranchId = branchId,
                EnrollmentId = enrollmentId,
                PresentedHashHex = Convert.ToHexString(presentedTokenHash).ToLowerInvariant()
            };

            if (normalizedIdempotencyKey is not null && _idempotencyService is not null)
            {
                try
                {
                    var replayCheck = await _idempotencyService.CheckAsync<object, RefreshBranchCredentialResponse>(
                        IdempotencyOperationScope,
                        normalizedIdempotencyKey,
                        branchId,
                        idempotencyPayload,
                        ct);

                    if (replayCheck.IsReplay && replayCheck.ReplayedResponse is not null)
                    {
                        await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                        var replayed = replayCheck.ReplayedResponse;
                        if (_tokenProtector is not null)
                        {
                            if (!_tokenProtector.TryUnprotect(replayed.RuntimeCredential, out var clearReplayToken)
                                || string.IsNullOrWhiteSpace(clearReplayToken))
                            {
                                return Result<RefreshBranchCredentialResponse>.Failure(
                                    ErrorCode.UNAUTHORIZED,
                                    ErrorMessages.InvalidEnrollmentToken);
                            }

                            replayed = replayed with { RuntimeCredential = clearReplayToken };
                        }

                        return Result<RefreshBranchCredentialResponse>.Success(replayed);
                    }
                }
                catch (IntegrationDomainException ex) when (string.Equals(ex.Message, "IDEMPOTENCY_MISMATCH", StringComparison.OrdinalIgnoreCase))
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return Result<RefreshBranchCredentialResponse>.Failure(
                        ErrorCode.IDEMPOTENCY_MISMATCH,
                        ErrorMessages.IdempotencyMismatch);
                }
            }

            if (enrollment is null
                || !enrollment.UsedAt.HasValue
                || enrollment.RuntimeCredentialHash is null
                || !enrollment.RuntimeCredentialHash.SequenceEqual(presentedTokenHash)
                || !enrollment.RuntimeCredentialExpiresAt.HasValue
                || enrollment.RuntimeCredentialExpiresAt.Value <= now
                || enrollment.Branch is null
                || !enrollment.Branch.IsActive
                || (enrollment.Branch.Organization is not null && !enrollment.Branch.Organization.IsActive))
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                return Result<RefreshBranchCredentialResponse>.Failure(
                    ErrorCode.UNAUTHORIZED,
                    ErrorMessages.InvalidEnrollmentToken);
            }

            var previousExpiry = enrollment.RuntimeCredentialExpiresAt.Value;
            var newCredential = Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
            var newCredentialHash = SHA256.HashData(Encoding.UTF8.GetBytes(newCredential));
            var newExpiresAt = now.Add(_credentialOptions.GetEffectiveRuntimeCredentialLifetime());
            var graceExpiresAt = now.Add(_credentialOptions.GetEffectivePreviousCredentialGracePeriod());

            enrollment.RotateRuntimeCredential(newCredentialHash, newExpiresAt, graceExpiresAt, now);

            // NEVER log raw credential tokens or hashes in audit entries (GA-014).
            await _auditLogger.LogAsync(
                action: RotatedAuditAction,
                entitySchema: "identity",
                entityName: "BRANCH_ENROLLMENT",
                entityId: enrollment.EnrollmentId,
                beforeData: new
                {
                    enrollment.BranchId,
                    PreviousCredentialExpiresAt = previousExpiry
                },
                afterData: new
                {
                    enrollment.BranchId,
                    IssuedAt = now,
                    CredentialExpiresAt = newExpiresAt,
                    PreviousGraceExpiresAt = enrollment.PreviousRuntimeCredentialExpiresAt
                },
                branchId: enrollment.BranchId,
                actorTypeOverride: AuditActorType.SYSTEM,
                ct: ct);

            var response = new RefreshBranchCredentialResponse(
                OrganizationId: enrollment.OrganizationId,
                BranchId: enrollment.BranchId,
                RuntimeCredential: newCredential,
                IssuedAt: now,
                CredentialExpiresAt: newExpiresAt);

            if (normalizedIdempotencyKey is not null && _idempotencyService is not null)
            {
                var replayRetentionUntil = now.Add(_credentialOptions.GetEffectivePreviousCredentialGracePeriod());
                var persistedCredential = _tokenProtector is not null
                    ? _tokenProtector.Protect(newCredential, replayRetentionUntil)
                    : newCredential;

                await _idempotencyService.PersistResponseAsync(
                    IdempotencyOperationScope,
                    normalizedIdempotencyKey,
                    branchId,
                    idempotencyPayload,
                    response with { RuntimeCredential = persistedCredential },
                    ct);
            }

            await _unitOfWork.CommitTransactionAsync(ct);
            return Result<RefreshBranchCredentialResponse>.Success(response);
        }
        catch
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            throw;
        }
    }

    private static string Base64UrlEncode(byte[] value)
        => Convert.ToBase64String(value).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}

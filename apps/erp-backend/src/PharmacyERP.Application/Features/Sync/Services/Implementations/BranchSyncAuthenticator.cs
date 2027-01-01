namespace PharmacyERP.Application.Features.Sync.Services.Implementations;

/// <summary>
/// Authenticates enrolled BranchLocal sync requests via SHA-256 lookup of the
/// <c>X-Branch-Enrollment-Token</c> runtime credential under a short, read-only system-bypass
/// discovery transaction, then binds <see cref="ITenantContext"/> strictly to the enrolled tenant.
/// </summary>
public sealed class BranchSyncAuthenticator : IBranchSyncAuthenticator
{
    private const string PreBoundTenantErrorMessage =
        "Enrolled-branch sync endpoints do not accept user Bearer authentication alongside X-Branch-Enrollment-Token.";

    private readonly ISyncSnapshotRepository _snapshotRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ITenantContext _tenantContext;
    private readonly IDateTimeProvider _dateTimeProvider;

    public BranchSyncAuthenticator(
        ISyncSnapshotRepository snapshotRepository,
        IUnitOfWork unitOfWork,
        ITenantContext tenantContext,
        IDateTimeProvider dateTimeProvider)
    {
        _snapshotRepository = snapshotRepository;
        _unitOfWork = unitOfWork;
        _tenantContext = tenantContext;
        _dateTimeProvider = dateTimeProvider;
    }

    /// <inheritdoc />
    public Task<Result<AuthenticatedBranchSyncContext>> AuthenticateAsync(
        string? enrollmentToken,
        Guid? requestedOrganizationId = null,
        Guid? requestedBranchId = null,
        CancellationToken ct = default)
        => AuthenticateAsync(
            enrollmentToken,
            requestedOrganizationId,
            requestedBranchId,
            allowPreviousGraceCredential: true,
            ct);

    /// <inheritdoc />
    public async Task<Result<AuthenticatedBranchSyncContext>> AuthenticateAsync(
        string? enrollmentToken,
        Guid? requestedOrganizationId,
        Guid? requestedBranchId,
        bool allowPreviousGraceCredential,
        CancellationToken ct = default)
    {
        // Reject any request where TenantResolutionMiddleware already bound a user JWT tenant
        // BEFORE invoking AllowSystemBypass() or opening any database transaction.
        if (_tenantContext.IsTenantBound)
        {
            return Result<AuthenticatedBranchSyncContext>.Failure(
                ErrorCode.UNAUTHORIZED,
                PreBoundTenantErrorMessage);
        }

        if (string.IsNullOrWhiteSpace(enrollmentToken))
        {
            return Result<AuthenticatedBranchSyncContext>.Failure(
                ErrorCode.UNAUTHORIZED,
                ErrorMessages.InvalidEnrollmentToken);
        }

        var normalizedToken = enrollmentToken.Trim();
        var credentialHash = SHA256.HashData(Encoding.UTF8.GetBytes(normalizedToken));
        var now = _dateTimeProvider.UtcNow;

        // Pre-tenant credential discovery runs inside a short AsNoTracking transaction with
        // transaction-local app.system_bypass, always rolled back before binding the tenant.
        BranchEnrollment? enrollment;
        _tenantContext.AllowSystemBypass();
        await _unitOfWork.BeginTransactionAsync(ct);
        try
        {
            enrollment = allowPreviousGraceCredential
                ? await _snapshotRepository.FindActiveEnrollmentByCredentialHashAsync(credentialHash, now, ct)
                : await _snapshotRepository.FindActiveEnrollmentByCredentialHashAsync(
                    credentialHash,
                    now,
                    allowPreviousGraceCredential: false,
                    ct);
        }
        finally
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            _tenantContext.ClearSystemBypass();
        }

        // Defensively enforce redemption, matched-slot expiry, and active branch/organization invariants
        // even if an injected repository implementation omits any filter predicate.
        var matchedCurrent = enrollment?.RuntimeCredentialHash is not null
            && enrollment.RuntimeCredentialHash.SequenceEqual(credentialHash)
            && enrollment.RuntimeCredentialExpiresAt.HasValue
            && enrollment.RuntimeCredentialExpiresAt.Value > now;

        var matchedPrevious = allowPreviousGraceCredential
            && enrollment?.PreviousRuntimeCredentialHash is not null
            && enrollment.PreviousRuntimeCredentialHash.SequenceEqual(credentialHash)
            && enrollment.PreviousRuntimeCredentialExpiresAt.HasValue
            && enrollment.PreviousRuntimeCredentialExpiresAt.Value > now;

        if (enrollment is null
            || !enrollment.UsedAt.HasValue
            || (!matchedCurrent && !matchedPrevious)
            || enrollment.Branch is null
            || !enrollment.Branch.IsActive
            || (enrollment.Branch.Organization is not null && !enrollment.Branch.Organization.IsActive))
        {
            return Result<AuthenticatedBranchSyncContext>.Failure(
                ErrorCode.UNAUTHORIZED,
                ErrorMessages.InvalidEnrollmentToken);
        }

        // Bind tenant context immediately so IsSystemBypassEnabled is cleared before any further checks or queries.
        _tenantContext.SetTenant(enrollment.OrganizationId);

        if (requestedOrganizationId.HasValue && requestedOrganizationId.Value != enrollment.OrganizationId)
        {
            return Result<AuthenticatedBranchSyncContext>.Failure(
                ErrorCode.FORBIDDEN,
                ErrorMessages.Forbidden);
        }

        if (requestedBranchId.HasValue && requestedBranchId.Value != enrollment.BranchId)
        {
            return Result<AuthenticatedBranchSyncContext>.Failure(
                ErrorCode.FORBIDDEN_BRANCH,
                ErrorMessages.ForbiddenBranch);
        }

        return Result<AuthenticatedBranchSyncContext>.Success(
            new AuthenticatedBranchSyncContext(
                enrollment.OrganizationId,
                enrollment.BranchId,
                enrollment.EnrollmentId));
    }
}

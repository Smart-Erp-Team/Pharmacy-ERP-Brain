using System.Globalization;
using PharmacyERP.Application.Features.Identity.Common;

namespace PharmacyERP.Application.Features.Identity.Services.Implementations;

/// <summary>
/// Handles tenant-scoped authentication, refresh-token rotation with reuse detection,
/// session logout, self-service password changes, and current-user context projection.
/// </summary>
public sealed class AuthService : IAuthService
{
    private static readonly TimeSpan RefreshLifetime = TimeSpan.FromDays(30);
    private static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(5);
    private readonly IOrganizationRepository _organizations;
    private readonly IUserAccountRepository _users;
    private readonly IUserRefreshTokenRepository _tokens;
    private readonly IPasswordHasherService _passwords;
    private readonly IJwtTokenGenerator _jwt;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IAuditLogger _audit;
    private readonly IOutboxService _outbox;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUser _currentUser;
    private readonly IDateTimeProvider _clock;
    private readonly IRuntimeModeProvider _runtimeMode;
    private readonly IUserSecurityStampValidator? _securityStampValidator;
    private readonly IIdempotencyService? _idempotency;

    public AuthService(IOrganizationRepository organizations, IUserAccountRepository users, IUserRefreshTokenRepository tokens,
        IPasswordHasherService passwords, IJwtTokenGenerator jwt, IUnitOfWork unitOfWork, IAuditLogger audit,
        IOutboxService outbox, ITenantContext tenant, ICurrentUser currentUser, IDateTimeProvider clock,
        IRuntimeModeProvider runtimeMode,
        IUserSecurityStampValidator? securityStampValidator = null,
        IIdempotencyService? idempotency = null)
    {
        _organizations = organizations; _users = users; _tokens = tokens; _passwords = passwords; _jwt = jwt;
        _unitOfWork = unitOfWork; _audit = audit; _outbox = outbox; _tenant = tenant; _currentUser = currentUser;
        _clock = clock; _runtimeMode = runtimeMode; _securityStampValidator = securityStampValidator;
        _idempotency = idempotency;
    }

    public async Task<Result<LoginResponse>> LoginAsync(LoginRequest request, CancellationToken ct = default)
    {
        // Anonymous login has no JWT tenant claim yet: run a short discovery transaction with
        // AllowSystemBypass() to locate the organization, then switch to tenant-bound RLS below.
        _tenant.AllowSystemBypass();
        await _unitOfWork.BeginTransactionAsync(ct);
        Organization? organization;
        try
        {
            organization = await _organizations.GetActiveByCodeAsync(request.OrganizationCode, ct);
        }
        finally
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            _tenant.ClearSystemBypass();
        }
        if (organization is null)
            return IdentityResults.Failure<LoginResponse>(ErrorCode.UNAUTHORIZED, ErrorMessages.InvalidCredentials);

        // SetTenant clears IsSystemBypassEnabled so all subsequent reads/writes enforce PostgreSQL FORCE RLS.
        _tenant.SetTenant(organization.OrganizationId);
        await _unitOfWork.BeginTransactionAsync(ct);
        try
        {
            var normalizedUsername = request.Username.Trim().ToUpperInvariant();
            var user = await _users.GetForLoginAsync(organization.OrganizationId, normalizedUsername, ct);
            if (user is null)
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                return IdentityResults.Failure<LoginResponse>(ErrorCode.UNAUTHORIZED, ErrorMessages.InvalidCredentials);
            }

            var now = _clock.UtcNow;
            if (!user.IsActive || !user.Employee.IsActive)
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                return IdentityResults.Failure<LoginResponse>(ErrorCode.FORBIDDEN, ErrorMessages.AccountInactive);
            }
            if (user.LockoutEnd is DateTimeOffset activeLockoutEnd && activeLockoutEnd > now)
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                return IdentityResults.Failure<LoginResponse>(
                    ErrorCode.FORBIDDEN,
                    ErrorMessages.AccountLocked,
                    BuildLockoutDetails(activeLockoutEnd, now));
            }

            if (!_passwords.VerifyPassword(user, user.PasswordHash, request.Password))
            {
                var (failedCount, lockoutEnd) = await _users.RecordLoginFailureAsync(
                    organization.OrganizationId, user.UserId, now, 5, LockoutDuration, ct);
                await _audit.LogAsync("auth.login.failed", "identity", "USER_ACCOUNT", user.UserId,
                    null, new { AccessFailedCount = failedCount, LockoutEnd = lockoutEnd }, branchId: user.Employee.BranchId, ct: ct);
                await _unitOfWork.CommitTransactionAsync(ct);
                if (lockoutEnd.HasValue && lockoutEnd.Value > now)
                {
                    _securityStampValidator?.Invalidate(organization.OrganizationId, user.UserId);
                    return IdentityResults.Failure<LoginResponse>(
                        ErrorCode.FORBIDDEN,
                        ErrorMessages.AccountLocked,
                        BuildLockoutDetails(lockoutEnd.Value, now));
                }
                return IdentityResults.Failure<LoginResponse>(ErrorCode.UNAUTHORIZED, ErrorMessages.InvalidCredentials);
            }

            if (!IsAuthorizedForCurrentRuntimeMode(user))
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                return IdentityResults.Failure<LoginResponse>(ErrorCode.FORBIDDEN_BRANCH, ErrorMessages.ForbiddenBranch);
            }

            user.RecordLoginSuccess(now);
            var response = await IssueTokensAsync(user, Guid.NewGuid(), now, ct);
            await _audit.LogAsync("auth.login.succeeded", "identity", "USER_ACCOUNT", user.UserId, null,
                new { user.LastLoginAt }, user.Employee.BranchId, ct: ct);
            await _unitOfWork.CommitTransactionAsync(ct);
            return Result<LoginResponse>.Success(response);
        }
        catch
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            throw;
        }
    }

    public async Task<Result<LoginResponse>> RefreshAsync(RefreshTokenRequest request, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.RefreshToken))
            return IdentityResults.Failure<LoginResponse>(ErrorCode.UNAUTHORIZED, ErrorMessages.InvalidRefreshToken);

        var tokenHash = HashToken(request.RefreshToken);

        // Anonymous refresh discovery: look up owning organization under temporary system bypass,
        // then immediately bind the tenant context for strict RLS enforcement during token rotation.
        _tenant.AllowSystemBypass();
        await _unitOfWork.BeginTransactionAsync(ct);
        Guid? discoveredOrganizationId;
        try
        {
            discoveredOrganizationId = await _tokens.FindOrganizationIdByTokenHashAsync(tokenHash, ct);
        }
        finally
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            _tenant.ClearSystemBypass();
        }
        if (discoveredOrganizationId is null)
            return IdentityResults.Failure<LoginResponse>(ErrorCode.UNAUTHORIZED, ErrorMessages.InvalidRefreshToken);

        _tenant.SetTenant(discoveredOrganizationId.Value);
        await _unitOfWork.BeginTransactionAsync(ct);
        try
        {
            var refreshToken = await _tokens.GetByTokenHashAsync(tokenHash, ct);
            if (refreshToken is null)
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                return IdentityResults.Failure<LoginResponse>(ErrorCode.UNAUTHORIZED, ErrorMessages.InvalidRefreshToken);
            }

            var now = _clock.UtcNow;

            // Reuse detection: presenting an already-consumed refresh token signals possible theft,
            // so revoke the entire token family and commit the revocation + audit event.
            if (refreshToken.ConsumedAt.HasValue)
            {
                await _tokens.RevokeFamilyAsync(refreshToken.OrganizationId, refreshToken.TokenFamilyId, now, ct);
                await _audit.LogAsync("auth.refresh.reuse_detected", "identity", "USER_REFRESH_TOKEN", refreshToken.RefreshTokenId,
                    null, new { refreshToken.TokenFamilyId }, ct: ct);
                await _unitOfWork.CommitTransactionAsync(ct);
                return IdentityResults.Failure<LoginResponse>(ErrorCode.UNAUTHORIZED, ErrorMessages.InvalidRefreshToken);
            }

            var organization = await _organizations.GetByIdAsync(discoveredOrganizationId.Value, ct);
            var isTokenAndAccountActive = refreshToken.IsActive(now)
                && refreshToken.UserAccount.IsActive
                && refreshToken.UserAccount.Employee.IsActive
                && !(refreshToken.UserAccount.LockoutEnd > now)
                && organization is not null
                && organization.IsActive;
            if (!isTokenAndAccountActive)
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                return IdentityResults.Failure<LoginResponse>(ErrorCode.UNAUTHORIZED, ErrorMessages.InvalidRefreshToken);
            }

            if (!IsAuthorizedForCurrentRuntimeMode(refreshToken.UserAccount))
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                return IdentityResults.Failure<LoginResponse>(ErrorCode.FORBIDDEN_BRANCH, ErrorMessages.ForbiddenBranch);
            }

            // Refresh token rotation: mark the presented token consumed and issue a successor in the same family.
            refreshToken.Consume(now);
            var response = await IssueTokensAsync(refreshToken.UserAccount, refreshToken.TokenFamilyId, now, ct);
            await _audit.LogAsync("auth.refresh.succeeded", "identity", "USER_REFRESH_TOKEN", refreshToken.RefreshTokenId,
                null, new { refreshToken.TokenFamilyId }, ct: ct);
            await _unitOfWork.CommitTransactionAsync(ct);
            return Result<LoginResponse>.Success(response);
        }
        catch
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            throw;
        }
    }

    public async Task<Result> LogoutAsync(LogoutRequest request, CancellationToken ct = default)
    {
        if (_tenant.OrganizationId is not Guid organizationId || _currentUser.UserId is not Guid userId)
            return IdentityResults.Failure(ErrorCode.UNAUTHORIZED, ErrorMessages.Unauthorized);
        if (string.IsNullOrWhiteSpace(request.RefreshToken))
            return IdentityResults.Failure(ErrorCode.UNAUTHORIZED, ErrorMessages.InvalidRefreshToken);

        await _unitOfWork.BeginTransactionAsync(ct);
        try
        {
            var refreshToken = await _tokens.GetByTokenHashAsync(HashToken(request.RefreshToken), ct);
            if (refreshToken is null || refreshToken.OrganizationId != organizationId || refreshToken.UserId != userId)
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                return IdentityResults.Failure(ErrorCode.UNAUTHORIZED, ErrorMessages.InvalidRefreshToken);
            }

            await _tokens.RevokeFamilyAsync(organizationId, refreshToken.TokenFamilyId, _clock.UtcNow, ct);
            await _audit.LogAsync("auth.logout", "identity", "USER_ACCOUNT", userId, null,
                new { refreshToken.TokenFamilyId }, ct: ct);
            await _unitOfWork.CommitTransactionAsync(ct);
            return Result.Success();
        }
        catch
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            throw;
        }
    }

    public async Task<Result> ChangePasswordAsync(ChangePasswordRequest request, CancellationToken ct = default)
    {
        if (_runtimeMode.CurrentMode == ErpRuntimeMode.BranchLocal)
        {
            return IdentityResults.Failure(ErrorCode.NOT_FOUND, ErrorMessages.CloudOnlyOperationUnavailable);
        }

        if (!_currentUser.IsAuthenticated
            || _tenant.OrganizationId is not Guid organizationId
            || _currentUser.UserId is not Guid userId)
        {
            return IdentityResults.Failure(ErrorCode.UNAUTHORIZED, ErrorMessages.Unauthorized);
        }

        if (string.IsNullOrWhiteSpace(request.IdempotencyKey))
        {
            return IdentityResults.MissingIdempotencyKey();
        }

        var idempotencyKey = request.IdempotencyKey.Trim();
        var validationErrors = new List<ApiErrorDetailDto>();
        if (idempotencyKey.Length > 100)
        {
            validationErrors.Add(new ApiErrorDetailDto("idempotency_key", "IdempotencyKey cannot exceed 100 characters."));
        }
        if (string.IsNullOrEmpty(request.CurrentPassword))
        {
            validationErrors.Add(new ApiErrorDetailDto("current_password", "CurrentPassword is required."));
        }
        if (string.IsNullOrWhiteSpace(request.NewPassword) || request.NewPassword.Length < 12)
        {
            validationErrors.Add(new ApiErrorDetailDto("new_password", "NewPassword must be at least 12 characters long."));
        }
        else if (string.Equals(request.NewPassword, request.CurrentPassword, StringComparison.Ordinal))
        {
            validationErrors.Add(new ApiErrorDetailDto("new_password", "NewPassword must be different from the current password."));
        }

        if (validationErrors.Count > 0)
        {
            return IdentityResults.Failure(ErrorCode.VALIDATION_ERROR, ErrorMessages.ValidationError, validationErrors);
        }

        var idempotencyPayload = new
        {
            UserId = userId,
            CurrentPasswordSha256 = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(request.CurrentPassword))),
            NewPasswordSha256 = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(request.NewPassword)))
        };

        await _unitOfWork.BeginTransactionAsync(ct);
        try
        {
            if (_idempotency is not null)
            {
                try
                {
                    var idempotencyCheck = await _idempotency.CheckAsync<object, IdempotencyVoidResult>(
                        "auth.password_change", idempotencyKey, null, idempotencyPayload, ct);
                    if (idempotencyCheck.IsReplay)
                    {
                        await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                        return Result.Success();
                    }
                }
                catch (IntegrationDomainException ex) when (string.Equals(ex.Message, "IDEMPOTENCY_MISMATCH", StringComparison.OrdinalIgnoreCase))
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return IdentityResults.Failure(ErrorCode.IDEMPOTENCY_MISMATCH, ErrorMessages.IdempotencyMismatch);
                }
            }

            var user = await _users.GetByIdWithAccessAsync(organizationId, userId, ct);
            if (user is null)
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                return IdentityResults.Failure(ErrorCode.UNAUTHORIZED, ErrorMessages.Unauthorized);
            }

            if (!user.IsActive || !user.Employee.IsActive)
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                return IdentityResults.Failure(ErrorCode.FORBIDDEN, ErrorMessages.AccountInactive);
            }

            if (!_passwords.VerifyPassword(user, user.PasswordHash, request.CurrentPassword))
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                return IdentityResults.Failure(
                    ErrorCode.VALIDATION_ERROR,
                    ErrorMessages.ValidationError,
                    new[] { new ApiErrorDetailDto("current_password", "Current password is incorrect.") });
            }

            var now = _clock.UtcNow;
            var newPasswordHash = _passwords.HashPassword(user, request.NewPassword);
            user.UpdatePasswordHash(newPasswordHash, now);
            await _tokens.RevokeAllUserTokensAsync(organizationId, userId, now, ct);
            await _audit.LogAsync("auth.password_changed", "identity", "USER_ACCOUNT", userId, null,
                new { refreshSessionsRevoked = true }, user.Employee.BranchId, ct: ct);
            await _outbox.EnqueueAsync("identity.user.password_reset", user.Employee.BranchId, new { user.UserId }, ct: ct);
            if (_idempotency is not null)
            {
                await _idempotency.PersistResponseAsync(
                    "auth.password_change", idempotencyKey, null, idempotencyPayload, new IdempotencyVoidResult(true), ct);
            }

            await _unitOfWork.CommitTransactionAsync(ct);
            _securityStampValidator?.Invalidate(organizationId, userId);
            return Result.Success();
        }
        catch
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            throw;
        }
    }

    public Result<CurrentUserDto> GetCurrentUser()
    {
        if (!_currentUser.IsAuthenticated || _currentUser.UserId is not Guid userId || _currentUser.EmployeeId is not Guid employeeId || _currentUser.OrganizationId is not Guid organizationId)
            return IdentityResults.Failure<CurrentUserDto>(ErrorCode.UNAUTHORIZED, ErrorMessages.Unauthorized);
        if (!Enum.TryParse<UserRole>(_currentUser.Role, out var parsedRole) || !Enum.IsDefined(parsedRole))
            return IdentityResults.Failure<CurrentUserDto>(ErrorCode.UNAUTHORIZED, ErrorMessages.Unauthorized);
        var parsedBranchScope = Enum.TryParse<BranchScope>(_currentUser.BranchScope, out var scope) && Enum.IsDefined(scope)
            ? scope
            : BranchScope.ASSIGNED;
        return Result<CurrentUserDto>.Success(new CurrentUserDto(
            userId,
            employeeId,
            organizationId,
            _currentUser.Username ?? string.Empty,
            parsedRole,
            parsedBranchScope,
            _currentUser.AuthorizedBranchIds.ToArray(),
            _currentUser.Scopes.ToArray(),
            _runtimeMode.CurrentMode));
    }

    private async Task<LoginResponse> IssueTokensAsync(UserAccount user, Guid tokenFamilyId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var authorizedBranchIds = user.BranchAccesses.Select(access => access.BranchId).Distinct().ToArray();
        var accessTokenResult = _jwt.GenerateAccessToken(user, authorizedBranchIds);
        var refreshTokenText = Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        var refreshTokenEntity = UserRefreshToken.Create(
            user.OrganizationId,
            user.UserId,
            HashToken(refreshTokenText),
            tokenFamilyId,
            now,
            now.Add(RefreshLifetime));
        await _tokens.AddAsync(refreshTokenEntity, cancellationToken);

        var isBranchLocal = _runtimeMode.CurrentMode == ErpRuntimeMode.BranchLocal;
        var effectiveBranchIds = isBranchLocal && _runtimeMode.EnrolledBranchId is Guid enrolledBranchId
            ? new[] { enrolledBranchId }
            : authorizedBranchIds;
        var effectiveBranchScope = isBranchLocal
            ? BranchScope.ASSIGNED
            : user.BranchScope;
        return new LoginResponse(
            accessTokenResult.Token,
            accessTokenResult.ExpiresAt,
            refreshTokenText,
            CurrentUserDtoMapper.From(user, effectiveBranchIds, ScopeNames(user), effectiveBranchScope, _runtimeMode.CurrentMode),
            TokenType: "Bearer",
            Issuer: accessTokenResult.Issuer,
            Audience: accessTokenResult.Audience,
            KeyId: accessTokenResult.KeyId);
    }

    private bool IsAuthorizedForCurrentRuntimeMode(UserAccount user)
    {
        if (_runtimeMode.CurrentMode != ErpRuntimeMode.BranchLocal)
            return true;

        if (_runtimeMode.EnrolledBranchId is not Guid enrolledBranchId || enrolledBranchId == Guid.Empty)
            return false;

        if (user.Role == UserRole.Admin && user.BranchScope == BranchScope.ALL)
            return true;

        return user.BranchAccesses.Any(access => access.BranchId == enrolledBranchId);
    }

    private static IReadOnlyList<ApiErrorDetailDto> BuildLockoutDetails(DateTimeOffset lockoutEnd, DateTimeOffset now)
    {
        var remainingSeconds = Math.Max(1, (int)Math.Ceiling((lockoutEnd - now).TotalSeconds));
        return
        [
            new ApiErrorDetailDto("lockout_end", lockoutEnd.ToString("O", CultureInfo.InvariantCulture)),
            new ApiErrorDetailDto("retry_after_seconds", remainingSeconds.ToString(CultureInfo.InvariantCulture))
        ];
    }

    private static byte[] HashToken(string value) => SHA256.HashData(Encoding.UTF8.GetBytes(value));
    private static string Base64UrlEncode(byte[] value) => Convert.ToBase64String(value).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private string[] ScopeNames(UserAccount user)
        => IdentityScopeCatalog.For(user.Role, user.BranchScope, _runtimeMode.CurrentMode);
}

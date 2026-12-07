using System.Net;
using Microsoft.Extensions.Options;
using PharmacyERP.Application.Common.Constants;
using PharmacyERP.Application.Features.Identity.DTOs;
using PharmacyERP.Application.Features.Sync.Services.Interfaces;

namespace PharmacyERP.Infrastructure.BackgroundServices.Sync;

/// <summary>
/// Implements <c>BranchLocal</c> self-enrollment, initial Cloud master-data bootstrap application,
/// live status inspection, manual sync execution, and Development-only state reset while strictly
/// upholding tenant-bound RLS transactions and secret redaction (GA-014).
/// </summary>
public sealed class LocalNodeActivationService : ILocalNodeActivationService
{
    private readonly IRuntimeModeProvider _runtimeMode;
    private readonly IBranchNodeStateStore _stateStore;
    private readonly ICloudSyncHttpClient _cloudSyncHttpClient;
    private readonly IBranchSyncApplier _branchSyncApplier;
    private readonly IBranchSyncCycleRunner _syncCycleRunner;
    private readonly PharmacyDbContext _dbContext;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUser _currentUser;
    private readonly IDateTimeProvider _dateTimeProvider;
    private readonly BranchSyncWorkerOptions _options;
    private readonly IHostEnvironment _hostEnvironment;
    private readonly ILogger<LocalNodeActivationService> _logger;

    public LocalNodeActivationService(
        IRuntimeModeProvider runtimeMode,
        IBranchNodeStateStore stateStore,
        ICloudSyncHttpClient cloudSyncHttpClient,
        IBranchSyncApplier branchSyncApplier,
        IBranchSyncCycleRunner syncCycleRunner,
        PharmacyDbContext dbContext,
        IUnitOfWork unitOfWork,
        ITenantContext tenantContext,
        ICurrentUser currentUser,
        IDateTimeProvider dateTimeProvider,
        IOptions<BranchSyncWorkerOptions> options,
        IHostEnvironment hostEnvironment,
        ILogger<LocalNodeActivationService> logger)
    {
        _runtimeMode = runtimeMode ?? throw new ArgumentNullException(nameof(runtimeMode));
        _stateStore = stateStore ?? throw new ArgumentNullException(nameof(stateStore));
        _cloudSyncHttpClient = cloudSyncHttpClient ?? throw new ArgumentNullException(nameof(cloudSyncHttpClient));
        _branchSyncApplier = branchSyncApplier ?? throw new ArgumentNullException(nameof(branchSyncApplier));
        _syncCycleRunner = syncCycleRunner ?? throw new ArgumentNullException(nameof(syncCycleRunner));
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
        _unitOfWork = unitOfWork ?? throw new ArgumentNullException(nameof(unitOfWork));
        _tenantContext = tenantContext ?? throw new ArgumentNullException(nameof(tenantContext));
        _currentUser = currentUser ?? throw new ArgumentNullException(nameof(currentUser));
        _dateTimeProvider = dateTimeProvider ?? throw new ArgumentNullException(nameof(dateTimeProvider));
        _options = options?.Value ?? throw new ArgumentNullException(nameof(options));
        _hostEnvironment = hostEnvironment ?? throw new ArgumentNullException(nameof(hostEnvironment));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <inheritdoc />
    public async Task<Result<LocalNodeStatusDto>> GetStatusAsync(CancellationToken ct = default)
    {
        if (_runtimeMode.CurrentMode != ErpRuntimeMode.BranchLocal)
        {
            return Result<LocalNodeStatusDto>.Failure(
                ErrorCode.NOT_FOUND,
                "Local node status is only available on BranchLocal runtimes.");
        }

        var storedState = _stateStore.GetCurrentState();
        var branchId = _runtimeMode.EnrolledBranchId;
        var isEnrolled = branchId.HasValue && branchId.Value != Guid.Empty;

        Guid? organizationId = storedState?.OrganizationId ?? _runtimeMode.EnrolledOrganizationId;
        var branchCode = storedState?.BranchCode;
        var branchName = storedState?.BranchName;
        var cloudBaseUrl = !string.IsNullOrWhiteSpace(storedState?.CloudBaseUrl)
            ? storedState.CloudBaseUrl
            : NormalizeOptionalUrl(_options.CloudBaseUrl);
        var lastBootstrapAt = storedState?.LastBootstrapAtUtc;
        var pendingOutboxCount = 0;

        if (isEnrolled && branchId.HasValue)
        {
            var localDetails = await QueryEnrolledBranchStatusAsync(organizationId, branchId.Value, ct);
            organizationId ??= localDetails.OrganizationId;
            branchCode ??= localDetails.BranchCode;
            branchName ??= localDetails.BranchName;
            pendingOutboxCount = localDetails.PendingOutboxCount;
        }

        return Result<LocalNodeStatusDto>.Success(new LocalNodeStatusDto(
            RuntimeMode: _runtimeMode.CurrentMode,
            IsEnrolled: isEnrolled,
            OrganizationId: organizationId,
            BranchId: isEnrolled ? branchId : null,
            BranchCode: branchCode,
            BranchName: branchName,
            CloudBaseUrl: cloudBaseUrl,
            LastBootstrapAt: lastBootstrapAt,
            PendingOutboxCount: pendingOutboxCount));
    }

    /// <inheritdoc />
    public async Task<Result<ActivateLocalNodeResponse>> ActivateAsync(
        ActivateLocalNodeRequest request,
        string? traceparent = null,
        CancellationToken ct = default)
    {
        if (_runtimeMode.CurrentMode != ErpRuntimeMode.BranchLocal)
        {
            return Result<ActivateLocalNodeResponse>.Failure(
                ErrorCode.NOT_FOUND,
                "Local node activation is only available on BranchLocal runtimes.");
        }

        if (request is null)
        {
            return Result<ActivateLocalNodeResponse>.Failure(
                ErrorCode.MALFORMED_REQUEST,
                ErrorMessages.MalformedRequest);
        }

        var validationErrors = new List<ApiErrorDetailDto>();
        var trimmedToken = request.Token?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmedToken))
        {
            validationErrors.Add(new ApiErrorDetailDto("token", "Enrollment token is required."));
        }

        var candidateCloudUrl = !string.IsNullOrWhiteSpace(request.CloudBaseUrl)
            ? request.CloudBaseUrl.Trim()
            : _options.CloudBaseUrl?.Trim() ?? string.Empty;

        if (string.IsNullOrWhiteSpace(candidateCloudUrl)
            || !Uri.TryCreate(candidateCloudUrl, UriKind.Absolute, out var parsedCloudUri)
            || (parsedCloudUri.Scheme != Uri.UriSchemeHttp && parsedCloudUri.Scheme != Uri.UriSchemeHttps))
        {
            validationErrors.Add(new ApiErrorDetailDto(
                "cloud_base_url",
                "A valid http:// or https:// cloud_base_url is required (or configure Sync:CloudBaseUrl)."));
        }

        if (validationErrors.Count > 0)
        {
            return Result<ActivateLocalNodeResponse>.Failure(
                ErrorCode.VALIDATION_ERROR,
                ErrorMessages.ValidationError,
                validationErrors);
        }

        var normalizedCloudBaseUrl = candidateCloudUrl.TrimEnd('/');

        // Step 1: Redeem the one-time enrollment token directly against Cloud.
        var redemptionResult = await _cloudSyncHttpClient.RedeemBranchEnrollmentAsync(
            trimmedToken,
            normalizedCloudBaseUrl,
            traceparent,
            ct);

        if (!redemptionResult.IsSuccess || redemptionResult.Value is null)
        {
            return MapUpstreamFailure<ActivateLocalNodeResponse>(
                redemptionResult,
                normalizedCloudBaseUrl,
                "branch enrollment");
        }

        var redemption = redemptionResult.Value;
        var now = _dateTimeProvider.UtcNow;

        // Step 2: Persist encrypted runtime credential immediately so a transient bootstrap glitch never wastes the single-use token.
        var newState = new BranchNodeState(
            OrganizationId: redemption.OrganizationId,
            BranchId: redemption.BranchId,
            BranchCode: null,
            BranchName: null,
            CloudBaseUrl: normalizedCloudBaseUrl,
            RuntimeCredential: redemption.RuntimeCredential,
            CredentialExpiresAt: redemption.CredentialExpiry,
            EnrolledAtUtc: now,
            LastBootstrapAtUtc: null);

        await _stateStore.SaveAsync(newState, ct);
        _runtimeMode.RefreshFromStore();

        // Step 3: Pull the enrolled branch's tenant-scoped master-data bootstrap snapshot from Cloud.
        var bootstrapResult = await _cloudSyncHttpClient.GetBootstrapAsync(redemption.BranchId, traceparent, ct);
        if (!bootstrapResult.IsSuccess || bootstrapResult.Value is null)
        {
            _syncCycleRunner.NotifyEnrollmentChanged();
            return MapUpstreamFailure<ActivateLocalNodeResponse>(
                bootstrapResult,
                normalizedCloudBaseUrl,
                "initial master-data bootstrap");
        }

        var snapshot = bootstrapResult.Value;

        // Step 4: Apply the bootstrap snapshot atomically inside a tenant-bound RLS transaction.
        await _branchSyncApplier.ApplyBootstrapAsync(snapshot, ct);

        var syncedAt = _dateTimeProvider.UtcNow;
        await _stateStore.UpdateBootstrapMetadataAsync(
            snapshot.OrganizationId,
            snapshot.BranchId,
            snapshot.Branch.BranchCode,
            snapshot.Branch.Name,
            syncedAt,
            ct);
        _runtimeMode.RefreshFromStore();

        // Step 5: Wake the background sync worker immediately so its 5-second loop runs without restart.
        _syncCycleRunner.NotifyEnrollmentChanged();

        _logger.LogInformation(
            "Activated BranchLocal node for organization {OrganizationId}, branch {BranchId} ({BranchCode}) against {CloudBaseUrl}.",
            snapshot.OrganizationId,
            snapshot.BranchId,
            snapshot.Branch.BranchCode,
            normalizedCloudBaseUrl);

        return Result<ActivateLocalNodeResponse>.Success(new ActivateLocalNodeResponse(
            OrganizationId: snapshot.OrganizationId,
            OrganizationCode: snapshot.Organization.OrganizationCode,
            BranchId: snapshot.BranchId,
            BranchCode: snapshot.Branch.BranchCode,
            BranchName: snapshot.Branch.Name,
            CloudBaseUrl: normalizedCloudBaseUrl,
            CredentialExpiresAt: redemption.CredentialExpiry,
            BootstrapApplied: true,
            SyncedAt: syncedAt,
            EmployeesSynced: snapshot.Employees?.Count ?? 0,
            UsersSynced: snapshot.Users?.Count ?? 0,
            CategoriesSynced: snapshot.Categories?.Count ?? 0,
            ProductsSynced: snapshot.Products?.Count ?? 0,
            ProductUomsSynced: snapshot.ProductUoms?.Count ?? 0,
            LocationsSynced: snapshot.Locations?.Count ?? 0,
            ReorderRulesSynced: snapshot.ReorderRules?.Count ?? 0));
    }

    /// <inheritdoc />
    public async Task<Result<LocalNodeSyncNowResponse>> SyncNowAsync(CancellationToken ct = default)
    {
        if (_runtimeMode.CurrentMode != ErpRuntimeMode.BranchLocal)
        {
            return Result<LocalNodeSyncNowResponse>.Failure(
                ErrorCode.NOT_FOUND,
                "Manual local-node synchronization is only available on BranchLocal runtimes.");
        }

        if (!_runtimeMode.IsEnrolled || _runtimeMode.EnrolledBranchId is not Guid branchId || branchId == Guid.Empty)
        {
            return Result<LocalNodeSyncNowResponse>.Failure(
                ErrorCode.CONFLICT,
                "This BranchLocal node is not enrolled yet. Activate it via POST /api/v1/local-node/activate first.");
        }

        if (!_currentUser.CanAccessBranch(branchId))
        {
            return Result<LocalNodeSyncNowResponse>.Failure(
                ErrorCode.FORBIDDEN_BRANCH,
                ErrorMessages.ForbiddenBranch);
        }

        var outcome = await _syncCycleRunner.RunSyncCycleNowAsync(ct);

        var organizationId = _tenantContext.OrganizationId ?? _runtimeMode.EnrolledOrganizationId;
        var pendingCount = 0;
        if (organizationId.HasValue && organizationId.Value != Guid.Empty)
        {
            var localDetails = await QueryEnrolledBranchStatusAsync(organizationId.Value, branchId, ct);
            pendingCount = localDetails.PendingOutboxCount;
        }

        return Result<LocalNodeSyncNowResponse>.Success(new LocalNodeSyncNowResponse(
            Executed: outcome.Executed,
            SyncedOperationsCount: outcome.SyncedOperationsCount,
            ConflictHalted: outcome.ConflictHalted,
            PullPagesApplied: outcome.PullPagesApplied,
            BootstrapApplied: outcome.BootstrapApplied,
            HadTransientFailure: outcome.HadTransientFailure,
            PendingOutboxCount: pendingCount));
    }

    /// <inheritdoc />
    public async Task<Result<LocalNodeResetResponse>> ResetAsync(CancellationToken ct = default)
    {
        if (_runtimeMode.CurrentMode != ErpRuntimeMode.BranchLocal || !_hostEnvironment.IsDevelopment())
        {
            return Result<LocalNodeResetResponse>.Failure(
                ErrorCode.NOT_FOUND,
                ErrorMessages.NotFound);
        }

        await _stateStore.ClearAsync(ct);
        _runtimeMode.RefreshFromStore();
        _syncCycleRunner.ResetInMemoryState();

        var stillEnrolledViaStaticConfig = _runtimeMode.IsEnrolled;
        var message = stillEnrolledViaStaticConfig
            ? "Cleared local persisted node state file; note that ENROLLED_BRANCH_ID is still set via static configuration."
            : "Local node enrollment state cleared. The node is ready for fresh activation via POST /api/v1/local-node/activate.";

        _logger.LogInformation("Cleared BranchLocal persisted node state in Development mode.");

        return Result<LocalNodeResetResponse>.Success(new LocalNodeResetResponse(
            Reset: true,
            IsEnrolled: stillEnrolledViaStaticConfig,
            Message: message));
    }

    private async Task<(Guid? OrganizationId, string? BranchCode, string? BranchName, int PendingOutboxCount)> QueryEnrolledBranchStatusAsync(
        Guid? knownOrganizationId,
        Guid branchId,
        CancellationToken ct)
    {
        var resolvedOrganizationId = knownOrganizationId;
        string? branchCode = null;
        string? branchName = null;

        if (!resolvedOrganizationId.HasValue || resolvedOrganizationId.Value == Guid.Empty)
        {
            // Short read-only system-bypass lookup strictly to resolve OrganizationId for static ENROLLED_BRANCH_ID deployments.
            _tenantContext.AllowSystemBypass();
            await _unitOfWork.BeginTransactionAsync(ct);
            try
            {
                var branchInfo = await _dbContext.Branches
                    .IgnoreQueryFilters()
                    .AsNoTracking()
                    .Where(branch => branch.BranchId == branchId)
                    .Select(branch => new { branch.OrganizationId, branch.BranchCode, branch.Name })
                    .FirstOrDefaultAsync(ct);

                if (branchInfo is not null)
                {
                    resolvedOrganizationId = branchInfo.OrganizationId;
                    branchCode = branchInfo.BranchCode;
                    branchName = branchInfo.Name;
                }
            }
            finally
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                _tenantContext.ClearSystemBypass();
            }
        }

        if (!resolvedOrganizationId.HasValue || resolvedOrganizationId.Value == Guid.Empty)
        {
            return (null, branchCode, branchName, 0);
        }

        var organizationId = resolvedOrganizationId.Value;
        _tenantContext.SetTenant(organizationId);
        await _unitOfWork.BeginTransactionAsync(ct);
        try
        {
            if (branchCode is null || branchName is null)
            {
                var branchInfo = await _dbContext.Branches
                    .AsNoTracking()
                    .Where(branch => branch.OrganizationId == organizationId && branch.BranchId == branchId)
                    .Select(branch => new { branch.BranchCode, branch.Name })
                    .FirstOrDefaultAsync(ct);

                if (branchInfo is not null)
                {
                    branchCode ??= branchInfo.BranchCode;
                    branchName ??= branchInfo.Name;
                }
            }

            var pendingCount = await _dbContext.SyncOutboxes
                .AsNoTracking()
                .CountAsync(
                    entry => entry.OrganizationId == organizationId
                          && entry.BranchId == branchId
                          && entry.SyncedAt == null,
                    ct);

            return (organizationId, branchCode, branchName, pendingCount);
        }
        finally
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
        }
    }

    private static Result<T> MapUpstreamFailure<T>(
        CloudSyncHttpResult<RedeemBranchEnrollmentResponse> upstreamResult,
        string cloudBaseUrl,
        string stageLabel)
        => MapUpstreamFailureCore<T>(
            upstreamResult.StatusCode,
            upstreamResult.IsTransientFailure,
            upstreamResult.ErrorCode,
            upstreamResult.ErrorMessage,
            cloudBaseUrl,
            stageLabel);

    private static Result<T> MapUpstreamFailure<T>(
        CloudSyncHttpResult<SyncBootstrapResponse> upstreamResult,
        string cloudBaseUrl,
        string stageLabel)
        => MapUpstreamFailureCore<T>(
            upstreamResult.StatusCode,
            upstreamResult.IsTransientFailure,
            upstreamResult.ErrorCode,
            upstreamResult.ErrorMessage,
            cloudBaseUrl,
            stageLabel);

    private static Result<T> MapUpstreamFailureCore<T>(
        HttpStatusCode? statusCode,
        bool isTransientFailure,
        string? errorCode,
        string? errorMessage,
        string cloudBaseUrl,
        string stageLabel)
    {
        if (statusCode == HttpStatusCode.Unauthorized)
        {
            return Result<T>.Failure(
                ErrorCode.UNAUTHORIZED,
                !string.IsNullOrWhiteSpace(errorMessage)
                    ? errorMessage
                    : "Invalid, expired, or already-used branch enrollment token.");
        }

        if (statusCode == HttpStatusCode.Forbidden)
        {
            var mappedForbiddenCode = string.Equals(errorCode, nameof(ErrorCode.FORBIDDEN_BRANCH), StringComparison.Ordinal)
                ? ErrorCode.FORBIDDEN_BRANCH
                : ErrorCode.FORBIDDEN;
            return Result<T>.Failure(
                mappedForbiddenCode,
                !string.IsNullOrWhiteSpace(errorMessage) ? errorMessage : ErrorMessages.Forbidden);
        }

        if (statusCode is HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity)
        {
            return Result<T>.Failure(
                ErrorCode.VALIDATION_ERROR,
                !string.IsNullOrWhiteSpace(errorMessage) ? errorMessage : ErrorMessages.ValidationError);
        }

        if (isTransientFailure)
        {
            var detail = !string.IsNullOrWhiteSpace(errorMessage) ? errorMessage : "connection failed";
            return Result<T>.Failure(
                ErrorCode.CONFLICT,
                $"Cloud ERP server at '{cloudBaseUrl}' is unreachable or temporarily unavailable during {stageLabel}: {detail}. Verify the Cloud API is running and retry.");
        }

        return Result<T>.Failure(
            ErrorCode.CONFLICT,
            $"Cloud ERP rejected {stageLabel} at '{cloudBaseUrl}' ({(statusCode.HasValue ? $"HTTP {(int)statusCode.Value}" : "unknown error")}): {errorMessage ?? "unexpected error"}.");
    }

    private static string? NormalizeOptionalUrl(string? rawUrl)
        => string.IsNullOrWhiteSpace(rawUrl) ? null : rawUrl.Trim().TrimEnd('/');
}

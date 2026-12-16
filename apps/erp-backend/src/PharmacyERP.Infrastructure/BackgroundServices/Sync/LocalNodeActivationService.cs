using System.Net;
using Microsoft.Extensions.Options;
using Npgsql;
using PharmacyERP.Application.Common.Constants;
using PharmacyERP.Application.Features.Identity.DTOs;
using PharmacyERP.Application.Features.Sync.Services.Interfaces;

namespace PharmacyERP.Infrastructure.BackgroundServices.Sync;

/// <summary>
/// Implements <c>BranchLocal</c> self-enrollment, initial Cloud bootstrap application (master data +
/// branch inventory batches and stock balances), live status inspection, manual sync execution, and
/// production-safe Admin decommission reset while strictly upholding tenant-bound RLS transactions
/// and secret redaction (GA-014).
/// </summary>
public sealed class LocalNodeActivationService : ILocalNodeActivationService
{
    private const int MaxResetSyncDrainCycles = 10;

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
    private readonly IUserSecurityStampValidator? _securityStampValidator;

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
        ILogger<LocalNodeActivationService> logger,
        IUserSecurityStampValidator? securityStampValidator = null)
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
        _securityStampValidator = securityStampValidator;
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

        return await _syncCycleRunner.ExecuteWithLifecycleLockAsync(
            async (lockHandle, token) =>
            {
                // Step 1: Redeem the one-time enrollment token directly against Cloud.
                var redemptionResult = await _cloudSyncHttpClient.RedeemBranchEnrollmentAsync(
                    trimmedToken,
                    normalizedCloudBaseUrl,
                    traceparent,
                    token);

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

                await _stateStore.SaveAsync(newState, token);
                _runtimeMode.RefreshFromStore();

                // Step 3: Pull the enrolled branch's tenant-scoped bootstrap snapshot (master data + batches + stock balances).
                var bootstrapResult = await _cloudSyncHttpClient.GetBootstrapAsync(redemption.BranchId, traceparent, token);
                if (!bootstrapResult.IsSuccess || bootstrapResult.Value is null)
                {
                    lockHandle.NotifyEnrollmentChanged();
                    return MapUpstreamFailure<ActivateLocalNodeResponse>(
                        bootstrapResult,
                        normalizedCloudBaseUrl,
                        "initial branch bootstrap");
                }

                var snapshot = bootstrapResult.Value;

                // Step 4: Apply the bootstrap snapshot atomically inside a tenant-bound RLS transaction.
                await _branchSyncApplier.ApplyBootstrapAsync(snapshot, token);

                var syncedAt = _dateTimeProvider.UtcNow;
                await _stateStore.UpdateBootstrapMetadataAsync(
                    snapshot.OrganizationId,
                    snapshot.BranchId,
                    snapshot.Branch.BranchCode,
                    snapshot.Branch.Name,
                    syncedAt,
                    token);
                _runtimeMode.RefreshFromStore();

                // Step 5: Wake the background sync worker immediately so its 5-second loop runs without restart.
                lockHandle.NotifyEnrollmentChanged();

                _logger.LogInformation(
                     "Activated BranchLocal node for organization {OrganizationId}, branch {BranchId} ({BranchCode}) against {CloudBaseUrl}. Hydrated {BatchCount} batches, {StockBalanceCount} stock balances, {SalesOrderCount} orders, {SalesInvoiceCount} invoices, {SalesReturnCount} returns, and {InventoryTxnCount} ledger txns.",
                     snapshot.OrganizationId,
                     snapshot.BranchId,
                     snapshot.Branch.BranchCode,
                     normalizedCloudBaseUrl,
                     snapshot.InventoryBatches?.Count ?? 0,
                     snapshot.StockBalances?.Count ?? 0,
                     snapshot.SalesOrders?.Count ?? 0,
                     snapshot.SalesInvoices?.Count ?? 0,
                     snapshot.SalesReturns?.Count ?? 0,
                     snapshot.InventoryTxns?.Count ?? 0);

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
                    ReorderRulesSynced: snapshot.ReorderRules?.Count ?? 0,
                    InventoryBatchesSynced: snapshot.InventoryBatches?.Count ?? 0,
                    StockBalancesSynced: snapshot.StockBalances?.Count ?? 0,
                    SalesOrdersSynced: snapshot.SalesOrders?.Count ?? 0,
                    SalesInvoicesSynced: snapshot.SalesInvoices?.Count ?? 0,
                    SalesPaymentsSynced: snapshot.SalesPayments?.Count ?? 0,
                    SalesReturnsSynced: snapshot.SalesReturns?.Count ?? 0,
                    SalesRefundsSynced: snapshot.SalesRefunds?.Count ?? 0,
                    InventoryTxnsSynced: snapshot.InventoryTxns?.Count ?? 0));
            },
            ct);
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
        // 1. Runtime guard: exclusively available on BranchLocal deployments (Cloud always returns 404).
        if (_runtimeMode.CurrentMode != ErpRuntimeMode.BranchLocal)
        {
            return Result<LocalNodeResetResponse>.Failure(
                ErrorCode.NOT_FOUND,
                ErrorMessages.NotFound);
        }

        // 2. Defense-in-depth Admin & tenant authorization guards (aligned with [Authorize(Policy = AdminOnly)]).
        if (!_currentUser.IsAuthenticated
            || !_tenantContext.IsTenantBound
            || !_tenantContext.OrganizationId.HasValue
            || _tenantContext.OrganizationId.Value == Guid.Empty)
        {
            return Result<LocalNodeResetResponse>.Failure(
                ErrorCode.UNAUTHORIZED,
                ErrorMessages.Unauthorized);
        }

        if (!string.Equals(_currentUser.Role, nameof(UserRole.Admin), StringComparison.OrdinalIgnoreCase))
        {
            return Result<LocalNodeResetResponse>.Failure(
                ErrorCode.FORBIDDEN,
                ErrorMessages.Forbidden);
        }

        var organizationId = _tenantContext.OrganizationId.Value;

        if (_currentUser.OrganizationId.HasValue && _currentUser.OrganizationId.Value != organizationId)
        {
            return Result<LocalNodeResetResponse>.Failure(
                ErrorCode.FORBIDDEN,
                ErrorMessages.Forbidden);
        }

        var enrolledOrganizationId = _runtimeMode.EnrolledOrganizationId;
        if (enrolledOrganizationId.HasValue
            && enrolledOrganizationId.Value != Guid.Empty
            && enrolledOrganizationId.Value != organizationId)
        {
            return Result<LocalNodeResetResponse>.Failure(
                ErrorCode.FORBIDDEN,
                ErrorMessages.Forbidden);
        }

        var enrolledBranchId = _runtimeMode.EnrolledBranchId;
        if (enrolledBranchId.HasValue
            && enrolledBranchId.Value != Guid.Empty
            && !_currentUser.CanAccessBranch(enrolledBranchId.Value))
        {
            return Result<LocalNodeResetResponse>.Failure(
                ErrorCode.FORBIDDEN_BRANCH,
                ErrorMessages.ForbiddenBranch);
        }

        // Serialize drain -> purge -> state clear under the background sync worker's cycle mutex
        // so neither the 5-second background sync loop nor concurrent reset/activate requests interleave.
        return await _syncCycleRunner.ExecuteWithLifecycleLockAsync(
            async (lockHandle, token) =>
            {
                // 3. Check pending offline SYNC_OUTBOX operations and automatically run sync-now to drain them first.
                var pendingOutboxCount = await CountPendingOutboxAsync(organizationId, token);
                var totalSyncedOperations = 0;
                var conflictHalted = false;
                var hadTransientFailure = false;

                if (pendingOutboxCount > 0 && _runtimeMode.IsEnrolled)
                {
                    for (var cycle = 0; cycle < MaxResetSyncDrainCycles && pendingOutboxCount > 0; cycle++)
                    {
                        var outcome = await lockHandle.RunSyncCycleNowAsync(token);
                        totalSyncedOperations += outcome.SyncedOperationsCount;
                        conflictHalted |= outcome.ConflictHalted;
                        hadTransientFailure |= outcome.HadTransientFailure;

                        pendingOutboxCount = await CountPendingOutboxAsync(organizationId, token);
                        if (pendingOutboxCount == 0
                            || !outcome.Executed
                            || outcome.ConflictHalted
                            || outcome.HadTransientFailure
                            || outcome.SyncedOperationsCount == 0)
                        {
                            break;
                        }
                    }
                }

                // 4. Hard safety block: refuse reset if ANY unsynced offline operations remain after auto-sync.
                if (pendingOutboxCount > 0)
                {
                    var reasonSuffix = conflictHalted
                        ? "Automatic sync halted due to a sync conflict that requires Admin resolution on Cloud."
                        : hadTransientFailure
                            ? "Cloud ERP could not be reached to drain pending operations."
                            : "Automatic sync could not drain all pending offline operations.";

                    var message =
                        $"Cannot reset local node while {pendingOutboxCount} pending offline operation(s) remain unsynced. {reasonSuffix}";

                    _logger.LogWarning(
                        "Blocked BranchLocal decommission reset for organization {OrganizationId}, branch {BranchId}: {PendingOutboxCount} pending outbox operations remain (ConflictHalted={ConflictHalted}, HadTransientFailure={HadTransientFailure}).",
                        organizationId,
                        enrolledBranchId,
                        pendingOutboxCount,
                        conflictHalted,
                        hadTransientFailure);

                    return Result<LocalNodeResetResponse>.Failure(
                        ErrorCode.CONFLICT,
                        message,
                        new[]
                        {
                            new ApiErrorDetailDto(
                                "pending_outbox_count",
                                $"{pendingOutboxCount} unsynced offline operation(s) remain in SYNC_OUTBOX.")
                        });
                }

                // 5. Purge local branch data atomically inside a tenant-bound transaction, then clear persisted node state.
                var purgeOutcome = await PurgeLocalNodeDatabaseAsync(
                    organizationId,
                    enrolledBranchId ?? Guid.Empty,
                    token);

                if (purgeOutcome.ConflictFailure is not null)
                {
                    return purgeOutcome.ConflictFailure;
                }

                if (_securityStampValidator is not null)
                {
                    foreach (var userId in purgeOutcome.PurgedUserIds)
                    {
                        _securityStampValidator.Invalidate(organizationId, userId);
                    }
                }

                await _stateStore.ClearAsync(token);
                _runtimeMode.RefreshFromStore();
                lockHandle.ResetInMemoryState();

                var stillEnrolledViaStaticConfig = _runtimeMode.IsEnrolled;
                var successMessage = stillEnrolledViaStaticConfig
                    ? "Local branch data and persisted node state file were cleared; note that ENROLLED_BRANCH_ID is still set via static configuration."
                    : "Local node decommissioned: pending offline operations verified synced, local branch data purged, and node enrollment binding cleared.";

                _logger.LogInformation(
                    "Decommissioned BranchLocal node for organization {OrganizationId}, branch {BranchId} in {EnvironmentName} (SyncedOperationsCount={SyncedOperationsCount}).",
                    organizationId,
                    enrolledBranchId,
                    _hostEnvironment.EnvironmentName,
                    totalSyncedOperations);

                return Result<LocalNodeResetResponse>.Success(new LocalNodeResetResponse(
                    Reset: true,
                    IsEnrolled: stillEnrolledViaStaticConfig,
                    Message: successMessage,
                    SyncedOperationsCount: totalSyncedOperations,
                    LocalDataCleared: true));
            },
            ct);
    }

    private async Task<int> CountPendingOutboxAsync(Guid organizationId, CancellationToken ct)
    {
        _tenantContext.SetTenant(organizationId);
        await _unitOfWork.BeginTransactionAsync(ct);
        try
        {
            return await _dbContext.SyncOutboxes
                .AsNoTracking()
                .CountAsync(
                    entry => entry.OrganizationId == organizationId && entry.SyncedAt == null,
                    ct);
        }
        finally
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
        }
    }

    private async Task<(IReadOnlyList<Guid> PurgedUserIds, Result<LocalNodeResetResponse>? ConflictFailure)> PurgeLocalNodeDatabaseAsync(
        Guid organizationId,
        Guid branchId,
        CancellationToken ct)
    {
        _tenantContext.SetTenant(organizationId);
        await _unitOfWork.BeginTransactionAsync(ct);
        try
        {
            var userIds = await _dbContext.UserAccounts
                .AsNoTracking()
                .Where(user => user.OrganizationId == organizationId)
                .Select(user => user.UserId)
                .ToListAsync(ct);

            if (_dbContext.Database.IsRelational())
            {
                // Execute the erp_migrator-owned SECURITY DEFINER purge function which re-verifies
                // zero pending SYNC_OUTBOX rows and Cloud-hub safety guards before atomically truncating
                // all 38 local ERP tables under least-privilege erp_app.
                await _dbContext.Database.ExecuteSqlInterpolatedAsync(
                    $"SELECT integration.fn_purge_branch_local_node_data({organizationId}, {branchId});",
                    ct);
            }
            else
            {
                // Non-relational fallback for EF Core InMemory unit test harnesses (reverse FK order).
                _dbContext.SalesRefunds.RemoveRange(_dbContext.SalesRefunds.Where(e => e.OrganizationId == organizationId));
                _dbContext.SalesReturnLines.RemoveRange(_dbContext.SalesReturnLines.Where(e => e.OrganizationId == organizationId));
                _dbContext.SalesReturns.RemoveRange(_dbContext.SalesReturns.Where(e => e.OrganizationId == organizationId));
                _dbContext.SalesPayments.RemoveRange(_dbContext.SalesPayments.Where(e => e.OrganizationId == organizationId));
                _dbContext.SalesInvoiceLines.RemoveRange(_dbContext.SalesInvoiceLines.Where(e => e.OrganizationId == organizationId));
                _dbContext.SalesInvoices.RemoveRange(_dbContext.SalesInvoices.Where(e => e.OrganizationId == organizationId));
                _dbContext.SalesOrderLines.RemoveRange(_dbContext.SalesOrderLines.Where(e => e.OrganizationId == organizationId));
                _dbContext.SalesOrders.RemoveRange(_dbContext.SalesOrders.Where(e => e.OrganizationId == organizationId));

                _dbContext.InventoryTxnLines.RemoveRange(_dbContext.InventoryTxnLines.Where(e => e.OrganizationId == organizationId));
                _dbContext.InventoryTxns.RemoveRange(_dbContext.InventoryTxns.Where(e => e.OrganizationId == organizationId));
                _dbContext.VendorReturnLines.RemoveRange(_dbContext.VendorReturnLines.Where(e => e.OrganizationId == organizationId));
                _dbContext.VendorReturns.RemoveRange(_dbContext.VendorReturns.Where(e => e.OrganizationId == organizationId));
                _dbContext.SupplierPayments.RemoveRange(_dbContext.SupplierPayments.Where(e => e.OrganizationId == organizationId));
                _dbContext.PurchaseOrderLines.RemoveRange(_dbContext.PurchaseOrderLines.Where(e => e.OrganizationId == organizationId));
                _dbContext.PurchaseOrders.RemoveRange(_dbContext.PurchaseOrders.Where(e => e.OrganizationId == organizationId));
                _dbContext.SupplierProducts.RemoveRange(_dbContext.SupplierProducts.Where(e => e.OrganizationId == organizationId));
                _dbContext.Suppliers.RemoveRange(_dbContext.Suppliers.Local.Where(e => e.OrganizationId == organizationId).ToList());
                _dbContext.StockBalances.RemoveRange(_dbContext.StockBalances.Where(e => e.OrganizationId == organizationId));
                _dbContext.InventoryBatches.RemoveRange(_dbContext.InventoryBatches.Where(e => e.OrganizationId == organizationId));
                _dbContext.InventoryLocations.RemoveRange(_dbContext.InventoryLocations.Where(e => e.OrganizationId == organizationId));

                _dbContext.ProductReorderRules.RemoveRange(_dbContext.ProductReorderRules.Where(e => e.OrganizationId == organizationId));
                _dbContext.ProductUoms.RemoveRange(_dbContext.ProductUoms.Where(e => e.OrganizationId == organizationId));
                _dbContext.Products.RemoveRange(_dbContext.Products.Where(e => e.OrganizationId == organizationId));
                _dbContext.ProductCategories.RemoveRange(_dbContext.ProductCategories.Where(e => e.OrganizationId == organizationId));

                _dbContext.SyncOutboxes.RemoveRange(_dbContext.SyncOutboxes.Where(e => e.OrganizationId == organizationId));
                _dbContext.SyncInboxes.RemoveRange(_dbContext.SyncInboxes.Where(e => e.OrganizationId == organizationId));
                _dbContext.SyncBranchCursors.RemoveRange(_dbContext.SyncBranchCursors.Where(e => e.OrganizationId == organizationId));
                _dbContext.OutboxEvents.RemoveRange(_dbContext.OutboxEvents.Where(e => e.OrganizationId == organizationId));
                _dbContext.OutboxEventCursors.RemoveRange(_dbContext.OutboxEventCursors.Where(e => e.OrganizationId == organizationId));
                _dbContext.IdempotencyRecords.RemoveRange(_dbContext.IdempotencyRecords.Where(e => e.OrganizationId == organizationId));
                _dbContext.AuditLogs.RemoveRange(_dbContext.AuditLogs.Where(e => e.OrganizationId == organizationId));

                _dbContext.UserRefreshTokens.RemoveRange(_dbContext.UserRefreshTokens.Where(e => e.OrganizationId == organizationId));
                _dbContext.UserBranchAccesses.RemoveRange(_dbContext.UserBranchAccesses.Where(e => e.OrganizationId == organizationId));
                _dbContext.UserAccounts.RemoveRange(_dbContext.UserAccounts.Where(e => e.OrganizationId == organizationId));
                _dbContext.Employees.RemoveRange(_dbContext.Employees.Local.Where(e => e.OrganizationId == organizationId).ToList());
                _dbContext.BranchEnrollments.RemoveRange(_dbContext.BranchEnrollments.Where(e => e.OrganizationId == organizationId));
                _dbContext.Branches.RemoveRange(_dbContext.Branches.Local.Where(e => e.OrganizationId == organizationId).ToList());
                _dbContext.Organizations.RemoveRange(_dbContext.Organizations.Local.Where(e => e.OrganizationId == organizationId).ToList());

                await _unitOfWork.SaveChangesAsync(ct);
            }

            await _unitOfWork.CommitTransactionAsync(ct);
            return (userIds, null);
        }
        catch (Exception ex) when (TryExtractPurgeGuardMessage(ex, out var guardMessage))
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);

            // Guard 1 (TOCTOU concurrent offline write between CountPendingOutboxAsync and fn_purge_branch_local_node_data)
            // or Guards 2-4 raise PostgreSQL ERRCODE 'P0001'; map deterministically to 409 CONFLICT rather than 500.
            var details = guardMessage.Contains("SYNC_OUTBOX", StringComparison.OrdinalIgnoreCase)
                ? new[] { new ApiErrorDetailDto("pending_outbox_count", guardMessage) }
                : null;

            _logger.LogWarning(
                "BranchLocal database purge blocked by SQL guard for organization {OrganizationId}, branch {BranchId}: {GuardMessage}",
                organizationId,
                branchId,
                guardMessage);

            return (
                Array.Empty<Guid>(),
                Result<LocalNodeResetResponse>.Failure(
                    ErrorCode.CONFLICT,
                    guardMessage,
                    details));
        }
        catch
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            throw;
        }
    }

    private static bool TryExtractPurgeGuardMessage(Exception exception, out string message)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is PostgresException pgEx && string.Equals(pgEx.SqlState, "P0001", StringComparison.Ordinal))
            {
                message = string.IsNullOrWhiteSpace(pgEx.MessageText)
                    ? "Local node purge was blocked by database safety guard."
                    : pgEx.MessageText;
                return true;
            }
        }

        message = string.Empty;
        return false;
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
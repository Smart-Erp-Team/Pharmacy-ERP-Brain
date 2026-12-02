namespace PharmacyERP.Application.Features.Integration.Services.Implementations;

/// <summary>
/// Strictly read-only Stage 2 Canonical Read Feed Application service for <c>/sales</c>,
/// <c>/orders</c>, and <c>/returns</c>, enforcing Cloud-only runtime availability, tenant isolation,
/// RBAC, branch-scope filtering, cursor compatibility validation, and explicit RLS read transactions.
/// </summary>
public sealed class CanonicalStage2Service : ICanonicalStage2Service
{
    private readonly ICanonicalStage2Repository _canonicalStage2Repository;
    private readonly IBranchRepository _branchRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUser _currentUser;
    private readonly IRuntimeModeProvider _runtimeModeProvider;

    /// <summary>
    /// Initializes a new instance of <see cref="CanonicalStage2Service"/>.
    /// </summary>
    public CanonicalStage2Service(
        ICanonicalStage2Repository canonicalStage2Repository,
        IBranchRepository branchRepository,
        IUnitOfWork unitOfWork,
        ITenantContext tenantContext,
        ICurrentUser currentUser,
        IRuntimeModeProvider runtimeModeProvider)
    {
        _canonicalStage2Repository = canonicalStage2Repository ?? throw new ArgumentNullException(nameof(canonicalStage2Repository));
        _branchRepository = branchRepository ?? throw new ArgumentNullException(nameof(branchRepository));
        _unitOfWork = unitOfWork ?? throw new ArgumentNullException(nameof(unitOfWork));
        _tenantContext = tenantContext ?? throw new ArgumentNullException(nameof(tenantContext));
        _currentUser = currentUser ?? throw new ArgumentNullException(nameof(currentUser));
        _runtimeModeProvider = runtimeModeProvider ?? throw new ArgumentNullException(nameof(runtimeModeProvider));
    }

    /// <inheritdoc />
    public Task<Result<PagedResult<CanonicalSaleDto>>> GetCanonicalSalesAsync(
        Guid? organizationId,
        CanonicalStage2FeedFilter filter,
        CancellationToken ct = default)
        => ExecuteCanonicalFeedAsync(
            organizationId,
            filter,
            _canonicalStage2Repository.GetCanonicalSalesPageAsync,
            ct);

    /// <inheritdoc />
    public Task<Result<PagedResult<CanonicalSalesOrderDto>>> GetCanonicalOrdersAsync(
        Guid? organizationId,
        CanonicalStage2FeedFilter filter,
        CancellationToken ct = default)
        => ExecuteCanonicalFeedAsync(
            organizationId,
            filter,
            _canonicalStage2Repository.GetCanonicalOrdersPageAsync,
            ct);

    /// <inheritdoc />
    public Task<Result<PagedResult<CanonicalSaleReturnDto>>> GetCanonicalReturnsAsync(
        Guid? organizationId,
        CanonicalStage2FeedFilter filter,
        CancellationToken ct = default)
        => ExecuteCanonicalFeedAsync(
            organizationId,
            filter,
            _canonicalStage2Repository.GetCanonicalReturnsPageAsync,
            ct);

    private async Task<Result<PagedResult<T>>> ExecuteCanonicalFeedAsync<T>(
        Guid? organizationId,
        CanonicalStage2FeedFilter filter,
        Func<Guid, IReadOnlyCollection<Guid>?, CanonicalStage2FeedFilter, CancellationToken, Task<PagedResult<T>>> queryPageAsync,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(filter);

        // Stage 2 canonical integration feeds are strictly Cloud-only; BranchLocal returns 404.
        if (_runtimeModeProvider.CurrentMode != ErpRuntimeMode.Cloud)
        {
            return Result<PagedResult<T>>.Failure(
                ErrorCode.NOT_FOUND,
                ErrorMessages.CloudOnlyOperationUnavailable);
        }

        if (!_tenantContext.OrganizationId.HasValue || _tenantContext.OrganizationId.Value == Guid.Empty)
        {
            return Result<PagedResult<T>>.Failure(
                ErrorCode.UNAUTHORIZED,
                ErrorMessages.Unauthorized);
        }

        if (!IsAuthorizedRole(_currentUser.Role))
        {
            return Result<PagedResult<T>>.Failure(
                ErrorCode.FORBIDDEN,
                ErrorMessages.Forbidden);
        }

        var tenantOrganizationId = _tenantContext.OrganizationId.Value;

        // Never trust client-supplied organization_id if it differs from the authenticated tenant context.
        if (organizationId.HasValue
            && organizationId.Value != Guid.Empty
            && organizationId.Value != tenantOrganizationId)
        {
            return Result<PagedResult<T>>.Failure(
                ErrorCode.FORBIDDEN,
                ErrorMessages.Forbidden);
        }

        if (!TryValidateFilter(filter, out var decodedCursor, out var validationErrors))
        {
            return Result<PagedResult<T>>.Failure(
                ErrorCode.VALIDATION_ERROR,
                ErrorMessages.ValidationError,
                validationErrors);
        }

        // Explicit read transaction binds app.organization_id for PostgreSQL FORCE ROW LEVEL SECURITY.
        var ownsTransaction = !_unitOfWork.HasActiveTransaction;
        if (ownsTransaction)
        {
            await _unitOfWork.BeginTransactionAsync(ct);
        }

        try
        {
            if (filter.BranchId.HasValue)
            {
                var branch = await _branchRepository.GetByIdAsync(tenantOrganizationId, filter.BranchId.Value, ct);
                if (branch is null)
                {
                    return Result<PagedResult<T>>.Failure(
                        ErrorCode.NOT_FOUND,
                        ErrorMessages.NotFound);
                }

                if (!_currentUser.CanAccessBranch(filter.BranchId.Value))
                {
                    return Result<PagedResult<T>>.Failure(
                        ErrorCode.FORBIDDEN_BRANCH,
                        ErrorMessages.ForbiddenBranch);
                }
            }

            IReadOnlyCollection<Guid>? allowedBranchIds =
                string.Equals(_currentUser.BranchScope, "ALL", StringComparison.Ordinal)
                    ? null
                    : _currentUser.AuthorizedBranchIds;

            var effectiveFilter = decodedCursor is not null
                ? filter with { DecodedCursor = decodedCursor }
                : filter;

            var page = await queryPageAsync(tenantOrganizationId, allowedBranchIds, effectiveFilter, ct);
            return Result<PagedResult<T>>.Success(page);
        }
        finally
        {
            if (ownsTransaction)
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            }
        }
    }

    private static bool IsAuthorizedRole(string? role)
        => string.Equals(role, "Admin", StringComparison.OrdinalIgnoreCase)
            || string.Equals(role, "Pharmacist", StringComparison.OrdinalIgnoreCase)
            || string.Equals(role, "CanonicalReader", StringComparison.OrdinalIgnoreCase);

    private static bool TryValidateFilter(
        CanonicalStage2FeedFilter filter,
        out CanonicalOutboxCursor? decodedCursor,
        out List<ApiErrorDetailDto> errors)
    {
        decodedCursor = null;
        errors = [];

        if (filter.BranchId == Guid.Empty)
        {
            errors.Add(new ApiErrorDetailDto("branch_id", ErrorMessages.InvalidBranchId));
        }

        if (filter.FromDate.HasValue && filter.ToDate.HasValue && filter.FromDate.Value > filter.ToDate.Value)
        {
            errors.Add(new ApiErrorDetailDto("to_date", "ToDate must be greater than or equal to FromDate."));
        }

        if (!string.IsNullOrWhiteSpace(filter.Cursor))
        {
            if (!CanonicalOutboxCursor.TryDecode(filter.Cursor, out var parsedCursor)
                || !IsFeedCompatibleCursor(parsedCursor))
            {
                errors.Add(new ApiErrorDetailDto("cursor", "Invalid cursor format."));
            }
            else
            {
                decodedCursor = parsedCursor;
            }
        }
        else if (filter.DecodedCursor is not null)
        {
            if (!IsFeedCompatibleCursor(filter.DecodedCursor))
            {
                errors.Add(new ApiErrorDetailDto("cursor", "Invalid cursor format."));
            }
            else
            {
                decodedCursor = filter.DecodedCursor;
            }
        }

        return errors.Count == 0;
    }

    /// <summary>
    /// Ensures keyset cursors carry <c>(ts, id)</c> coordinates without <c>id2</c>,
    /// preventing cross-feed <c>/inventory</c> <c>(product_id, location_id)</c> cursors from
    /// reaching <c>CanonicalStage2Repository</c> and triggering an unhandled <see cref="ArgumentException"/>.
    /// </summary>
    private static bool IsFeedCompatibleCursor(CanonicalOutboxCursor cursor)
        => cursor.IsSequence
            || (cursor.IsKeyset
                && cursor.Timestamp.HasValue
                && cursor.PrimaryId.HasValue
                && cursor.PrimaryId.Value != Guid.Empty
                && !cursor.SecondaryId.HasValue
                && cursor.HighWaterEventSeq.HasValue);
}

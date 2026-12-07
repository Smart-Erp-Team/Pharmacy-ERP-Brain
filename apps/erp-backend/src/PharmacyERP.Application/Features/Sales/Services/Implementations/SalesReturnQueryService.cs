using PharmacyERP.Application.Common.Extensions;

namespace PharmacyERP.Application.Features.Sales.Services.Implementations;

/// <summary>
/// Read-only application service for branch sales return listings and single sales return detail
/// queries (<c>GET /api/v1/sales-returns</c> and <c>GET /api/v1/sales-returns/{id}</c>),
/// executing inside explicit tenant RLS read transactions on both Cloud and BranchLocal runtimes.
/// </summary>
public sealed class SalesReturnQueryService : ISalesReturnQueryService
{
    private readonly ISalesReturnQueryRepository _returnQueryRepo;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUser _currentUser;

    public SalesReturnQueryService(
        ISalesReturnQueryRepository returnQueryRepo,
        IUnitOfWork unitOfWork,
        ITenantContext tenantContext,
        ICurrentUser currentUser)
    {
        _returnQueryRepo = returnQueryRepo ?? throw new ArgumentNullException(nameof(returnQueryRepo));
        _unitOfWork = unitOfWork ?? throw new ArgumentNullException(nameof(unitOfWork));
        _tenantContext = tenantContext ?? throw new ArgumentNullException(nameof(tenantContext));
        _currentUser = currentUser ?? throw new ArgumentNullException(nameof(currentUser));
    }

    /// <inheritdoc />
    public async Task<Result<PagedResult<SalesReturnSummaryDto>>> GetReturnsAsync(
        SalesReturnQueryFilter filter,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(filter);

        if (!_tenantContext.OrganizationId.HasValue || _tenantContext.OrganizationId.Value == Guid.Empty)
        {
            return Result<PagedResult<SalesReturnSummaryDto>>.Failure(
                ErrorCode.UNAUTHORIZED,
                ErrorMessages.Unauthorized);
        }

        if (!IsOperationalReader())
        {
            return Result<PagedResult<SalesReturnSummaryDto>>.Failure(
                ErrorCode.FORBIDDEN,
                ErrorMessages.Forbidden);
        }

        // Validate input parameters before evaluating branch access so malformed filters fail with 422.
        var validationErrors = ValidateFilter(filter);
        if (validationErrors.Count > 0)
        {
            return Result<PagedResult<SalesReturnSummaryDto>>.Failure(
                ErrorCode.VALIDATION_ERROR,
                ErrorMessages.ValidationError,
                validationErrors);
        }

        if (filter.BranchId.HasValue && !_currentUser.CanAccessBranch(filter.BranchId.Value))
        {
            return Result<PagedResult<SalesReturnSummaryDto>>.Failure(
                ErrorCode.FORBIDDEN_BRANCH,
                ErrorMessages.ForbiddenBranch);
        }

        IReadOnlyCollection<Guid>? allowedBranchIds = _currentUser.GetAllowedOperationalBranchIds();

        var organizationId = _tenantContext.OrganizationId.Value;

        // Explicit read transaction binds app.organization_id for PostgreSQL FORCE ROW LEVEL SECURITY.
        var ownsTransaction = !_unitOfWork.HasActiveTransaction;
        if (ownsTransaction)
        {
            await _unitOfWork.BeginTransactionAsync(ct);
        }

        try
        {
            var pagedReturns = await _returnQueryRepo.GetPagedAsync(
                organizationId,
                allowedBranchIds,
                filter,
                ct);

            return Result<PagedResult<SalesReturnSummaryDto>>.Success(pagedReturns);
        }
        finally
        {
            if (ownsTransaction)
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            }
        }
    }

    /// <inheritdoc />
    public async Task<Result<SalesReturnDetailDto>> GetReturnByIdAsync(
        Guid returnId,
        CancellationToken ct = default)
    {
        if (!_tenantContext.OrganizationId.HasValue || _tenantContext.OrganizationId.Value == Guid.Empty)
        {
            return Result<SalesReturnDetailDto>.Failure(
                ErrorCode.UNAUTHORIZED,
                ErrorMessages.Unauthorized);
        }

        if (!IsOperationalReader())
        {
            return Result<SalesReturnDetailDto>.Failure(
                ErrorCode.FORBIDDEN,
                ErrorMessages.Forbidden);
        }

        if (returnId == Guid.Empty)
        {
            return Result<SalesReturnDetailDto>.Failure(
                ErrorCode.NOT_FOUND,
                ErrorMessages.NotFound);
        }

        var organizationId = _tenantContext.OrganizationId.Value;

        // Explicit read transaction binds app.organization_id for PostgreSQL FORCE ROW LEVEL SECURITY.
        var ownsTransaction = !_unitOfWork.HasActiveTransaction;
        if (ownsTransaction)
        {
            await _unitOfWork.BeginTransactionAsync(ct);
        }

        try
        {
            var detail = await _returnQueryRepo.GetDetailByIdAsync(organizationId, returnId, ct);
            if (detail is null)
            {
                return Result<SalesReturnDetailDto>.Failure(
                    ErrorCode.NOT_FOUND,
                    ErrorMessages.NotFound);
            }

            if (!_currentUser.CanAccessBranch(detail.BranchId))
            {
                return Result<SalesReturnDetailDto>.Failure(
                    ErrorCode.FORBIDDEN_BRANCH,
                    ErrorMessages.ForbiddenBranch);
            }

            return Result<SalesReturnDetailDto>.Success(detail);
        }
        finally
        {
            if (ownsTransaction)
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            }
        }
    }

    /// <inheritdoc />
    public async Task<Result<IReadOnlyList<EligibleReturnApproverDto>>> GetEligibleApproversAsync(
        Guid branchId,
        CancellationToken ct = default)
    {
        if (!_tenantContext.OrganizationId.HasValue || _tenantContext.OrganizationId.Value == Guid.Empty)
        {
            return Result<IReadOnlyList<EligibleReturnApproverDto>>.Failure(
                ErrorCode.UNAUTHORIZED,
                ErrorMessages.Unauthorized);
        }

        if (!IsOperationalReader())
        {
            return Result<IReadOnlyList<EligibleReturnApproverDto>>.Failure(
                ErrorCode.FORBIDDEN,
                ErrorMessages.Forbidden);
        }

        if (branchId == Guid.Empty)
        {
            return Result<IReadOnlyList<EligibleReturnApproverDto>>.Failure(
                ErrorCode.VALIDATION_ERROR,
                ErrorMessages.ValidationError,
                [new ApiErrorDetailDto("branch_id", "BranchId is required.")]);
        }

        if (!_currentUser.CanAccessBranch(branchId))
        {
            return Result<IReadOnlyList<EligibleReturnApproverDto>>.Failure(
                ErrorCode.FORBIDDEN_BRANCH,
                ErrorMessages.ForbiddenBranch);
        }

        var organizationId = _tenantContext.OrganizationId.Value;

        // Explicit read transaction binds app.organization_id for PostgreSQL FORCE ROW LEVEL SECURITY.
        var ownsTransaction = !_unitOfWork.HasActiveTransaction;
        if (ownsTransaction)
        {
            await _unitOfWork.BeginTransactionAsync(ct);
        }

        try
        {
            var approvers = await _returnQueryRepo.GetEligibleApproversAsync(
                organizationId,
                branchId,
                _currentUser.EmployeeId,
                ct);

            return Result<IReadOnlyList<EligibleReturnApproverDto>>.Success(approvers);
        }
        finally
        {
            if (ownsTransaction)
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            }
        }
    }

    private bool IsOperationalReader() =>
        string.Equals(_currentUser.Role, UserRole.Admin.ToString(), StringComparison.OrdinalIgnoreCase)
        || string.Equals(_currentUser.Role, UserRole.Pharmacist.ToString(), StringComparison.OrdinalIgnoreCase)
        || string.Equals(_currentUser.Role, UserRole.Cashier.ToString(), StringComparison.OrdinalIgnoreCase);

    private static List<ApiErrorDetailDto> ValidateFilter(SalesReturnQueryFilter filter)
    {
        var errors = new List<ApiErrorDetailDto>();

        if (filter.Page < 1)
        {
            errors.Add(new ApiErrorDetailDto("page", "Page must be at least 1."));
        }

        if (filter.PageSize is < 1 or > 200)
        {
            errors.Add(new ApiErrorDetailDto("page_size", "PageSize must be between 1 and 200."));
        }

        if (filter.BranchId.HasValue && filter.BranchId.Value == Guid.Empty)
        {
            errors.Add(new ApiErrorDetailDto("branch_id", "BranchId must be a non-empty GUID when provided."));
        }

        if (filter.InvoiceId.HasValue && filter.InvoiceId.Value == Guid.Empty)
        {
            errors.Add(new ApiErrorDetailDto("invoice_id", "InvoiceId must be a non-empty GUID when provided."));
        }

        if (filter.FromDate.HasValue && filter.ToDate.HasValue && filter.FromDate.Value > filter.ToDate.Value)
        {
            errors.Add(new ApiErrorDetailDto("to_date", "ToDate must be greater than or equal to FromDate."));
        }

        return errors;
    }
}

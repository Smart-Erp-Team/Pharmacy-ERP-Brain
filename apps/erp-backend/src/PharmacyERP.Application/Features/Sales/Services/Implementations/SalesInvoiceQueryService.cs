using PharmacyERP.Application.Common.Extensions;

namespace PharmacyERP.Application.Features.Sales.Services.Implementations;

/// <summary>
/// Reads issued invoices using tenant-bound transactions and the caller's branch scope.
/// </summary>
public sealed class SalesInvoiceQueryService : ISalesInvoiceQueryService
{
    private readonly ISalesInvoiceQueryRepository _invoiceQueryRepo;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUser _currentUser;

    /// <summary>
    /// Creates an invoice query service with its persistence and security dependencies.
    /// </summary>
    public SalesInvoiceQueryService(
        ISalesInvoiceQueryRepository invoiceQueryRepo,
        IUnitOfWork unitOfWork,
        ITenantContext tenantContext,
        ICurrentUser currentUser)
    {
        ArgumentNullException.ThrowIfNull(invoiceQueryRepo);
        ArgumentNullException.ThrowIfNull(unitOfWork);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(currentUser);

        _invoiceQueryRepo = invoiceQueryRepo;
        _unitOfWork = unitOfWork;
        _tenantContext = tenantContext;
        _currentUser = currentUser;
    }

    /// <inheritdoc />
    public async Task<Result<PagedResult<SalesInvoiceSummaryDto>>> GetInvoicesAsync(
        SalesInvoiceQueryFilter filter,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(filter);

        var validationErrors = SalesOrderValidators.ValidatePagination(filter.Page, filter.PageSize)
            .Concat(SalesOrderValidators.ValidateDateRange(filter.FromDate, filter.ToDate))
            .Concat(SalesOrderValidators.ValidateInvoiceNo(filter.InvoiceNo))
            .ToArray();
        if (validationErrors.Length > 0)
        {
            return Result<PagedResult<SalesInvoiceSummaryDto>>.Failure(
                ErrorCode.VALIDATION_ERROR,
                ErrorMessages.ValidationError,
                validationErrors);
        }

        var contextFailure = CheckReadContext();
        if (contextFailure is not null)
        {
            return Result<PagedResult<SalesInvoiceSummaryDto>>.Failure(
                contextFailure.ErrorCode!.Value,
                contextFailure.ErrorMessage!,
                contextFailure.ErrorDetails);
        }

        if (filter.BranchId.HasValue && !_currentUser.CanAccessBranch(filter.BranchId.Value))
        {
            return Result<PagedResult<SalesInvoiceSummaryDto>>.Failure(
                ErrorCode.FORBIDDEN_BRANCH,
                ErrorMessages.ForbiddenBranch);
        }

        Guid organizationId = _tenantContext.OrganizationId!.Value;
        IReadOnlyCollection<Guid>? allowedBranchIds = _currentUser.GetAllowedOperationalBranchIds();

        await _unitOfWork.BeginTransactionAsync(ct);
        try
        {
            var page = await _invoiceQueryRepo.GetPagedAsync(organizationId, allowedBranchIds, filter, ct);
            return Result<PagedResult<SalesInvoiceSummaryDto>>.Success(page);
        }
        finally
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
        }
    }

    /// <inheritdoc />
    public async Task<Result<SalesInvoicesSummaryDto>> GetSummaryAsync(
        SalesInvoiceSummaryFilter filter,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(filter);

        var validationErrors = SalesOrderValidators.ValidateDateRange(filter.FromDate, filter.ToDate)
            .Concat(SalesOrderValidators.ValidateInvoiceNo(filter.InvoiceNo))
            .ToList();
        if (filter.BranchId.HasValue && filter.BranchId.Value == Guid.Empty)
        {
            validationErrors.Add(new ApiErrorDetailDto("branch_id", "BranchId cannot be empty."));
        }

        if (validationErrors.Count > 0)
        {
            return Result<SalesInvoicesSummaryDto>.Failure(
                ErrorCode.VALIDATION_ERROR,
                ErrorMessages.ValidationError,
                validationErrors);
        }

        var contextFailure = CheckReadContext();
        if (contextFailure is not null)
        {
            return Result<SalesInvoicesSummaryDto>.Failure(
                contextFailure.ErrorCode!.Value,
                contextFailure.ErrorMessage!,
                contextFailure.ErrorDetails);
        }

        if (filter.BranchId.HasValue && !_currentUser.CanAccessBranch(filter.BranchId.Value))
        {
            return Result<SalesInvoicesSummaryDto>.Failure(
                ErrorCode.FORBIDDEN_BRANCH,
                ErrorMessages.ForbiddenBranch);
        }

        Guid organizationId = _tenantContext.OrganizationId!.Value;
        IReadOnlyCollection<Guid>? allowedBranchIds = _currentUser.GetAllowedOperationalBranchIds();

        await _unitOfWork.BeginTransactionAsync(ct);
        try
        {
            var summary = await _invoiceQueryRepo.GetSummaryAsync(organizationId, allowedBranchIds, filter, ct);
            return Result<SalesInvoicesSummaryDto>.Success(summary);
        }
        finally
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
        }
    }

    /// <inheritdoc />
    public async Task<Result<SalesInvoiceDto>> GetInvoiceByIdAsync(Guid invoiceId, CancellationToken ct = default)
    {
        var contextFailure = CheckReadContext();
        if (contextFailure is not null)
        {
            return contextFailure;
        }

        if (invoiceId == Guid.Empty)
        {
            return Result<SalesInvoiceDto>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
        }

        Guid organizationId = _tenantContext.OrganizationId!.Value;
        await _unitOfWork.BeginTransactionAsync(ct);
        try
        {
            var invoice = await _invoiceQueryRepo.GetDetailByIdAsync(organizationId, invoiceId, ct);
            if (invoice is null)
            {
                return Result<SalesInvoiceDto>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
            }

            if (!_currentUser.CanAccessBranch(invoice.BranchId))
            {
                return Result<SalesInvoiceDto>.Failure(ErrorCode.FORBIDDEN_BRANCH, ErrorMessages.ForbiddenBranch);
            }

            return Result<SalesInvoiceDto>.Success(invoice);
        }
        finally
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
        }
    }

    private Result<SalesInvoiceDto>? CheckReadContext()
    {
        if (!_currentUser.IsAuthenticated
            || !_tenantContext.IsTenantBound
            || !_tenantContext.OrganizationId.HasValue
            || _tenantContext.OrganizationId == Guid.Empty)
        {
            return Result<SalesInvoiceDto>.Failure(ErrorCode.UNAUTHORIZED, ErrorMessages.Unauthorized);
        }

        if (_currentUser.Role != UserRole.Admin.ToString()
            && _currentUser.Role != UserRole.Pharmacist.ToString()
            && _currentUser.Role != UserRole.Cashier.ToString())
        {
            return Result<SalesInvoiceDto>.Failure(ErrorCode.FORBIDDEN, ErrorMessages.Forbidden);
        }

        return null;
    }
}

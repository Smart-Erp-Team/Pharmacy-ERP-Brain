namespace PharmacyERP.Application.Features.Catalog.Services.Implementations;

/// <summary>
/// Manages hierarchical product categories in Cloud mode with idempotency, audit logging, and outbox publishing.
/// </summary>
public class ProductCategoryService : IProductCategoryService
{
    private readonly IProductCategoryRepository _categoryRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUser _currentUser;
    private readonly IRuntimeModeProvider _runtimeModeProvider;
    private readonly IIdempotencyService _idempotencyService;
    private readonly IAuditLogger _auditLogger;
    private readonly IOutboxService _outboxService;

    public ProductCategoryService(
        IProductCategoryRepository categoryRepository,
        IUnitOfWork unitOfWork,
        ITenantContext tenantContext,
        ICurrentUser currentUser,
        IRuntimeModeProvider runtimeModeProvider,
        IIdempotencyService idempotencyService,
        IAuditLogger auditLogger,
        IOutboxService outboxService)
    {
        _categoryRepository = categoryRepository;
        _unitOfWork = unitOfWork;
        _tenantContext = tenantContext;
        _currentUser = currentUser;
        _runtimeModeProvider = runtimeModeProvider;
        _idempotencyService = idempotencyService;
        _auditLogger = auditLogger;
        _outboxService = outboxService;
    }

    public async Task<Result<PagedResult<ProductCategoryDto>>> GetCategoriesAsync(
        Guid? parentCategoryId,
        bool includeInactive,
        string? search,
        int page,
        int pageSize,
        CancellationToken ct = default)
    {
        if (!_tenantContext.OrganizationId.HasValue)
            return Result<PagedResult<ProductCategoryDto>>.Failure(ErrorCode.UNAUTHORIZED, ErrorMessages.Unauthorized);

        if (!IsAuthorizedForRead())
            return Result<PagedResult<ProductCategoryDto>>.Failure(ErrorCode.FORBIDDEN, ErrorMessages.Forbidden);

        var pageErrors = ValidatePagination(page, pageSize);
        if (pageErrors.Count > 0)
            return Result<PagedResult<ProductCategoryDto>>.Failure(ErrorCode.VALIDATION_ERROR, ErrorMessages.ValidationError, pageErrors);

        var orgId = _tenantContext.OrganizationId.Value;
        var ownsTransaction = !_unitOfWork.HasActiveTransaction;

        try
        {
            if (ownsTransaction)
            {
                await _unitOfWork.BeginTransactionAsync(ct);
            }

            var pagedResult = await _categoryRepository.GetPagedAsync(orgId, parentCategoryId, includeInactive, search, page, pageSize, ct);

            var dtos = pagedResult.Items.Select(MapToDto).ToList();
            var result = new PagedResult<ProductCategoryDto>(dtos, pagedResult.Page, pagedResult.PageSize, pagedResult.TotalCount, pagedResult.NextCursor);

            return Result<PagedResult<ProductCategoryDto>>.Success(result);
        }
        finally
        {
            if (ownsTransaction && _unitOfWork.HasActiveTransaction)
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            }
        }
    }

    public async Task<Result<ProductCategoryDto>> GetCategoryByIdAsync(Guid categoryId, CancellationToken ct = default)
    {
        if (!_tenantContext.OrganizationId.HasValue)
            return Result<ProductCategoryDto>.Failure(ErrorCode.UNAUTHORIZED, ErrorMessages.Unauthorized);

        if (!IsAuthorizedForRead())
            return Result<ProductCategoryDto>.Failure(ErrorCode.FORBIDDEN, ErrorMessages.Forbidden);

        var orgId = _tenantContext.OrganizationId.Value;
        var ownsTransaction = !_unitOfWork.HasActiveTransaction;

        try
        {
            if (ownsTransaction)
            {
                await _unitOfWork.BeginTransactionAsync(ct);
            }

            var category = await _categoryRepository.GetByIdReadOnlyAsync(orgId, categoryId, ct);
            if (category == null)
                return Result<ProductCategoryDto>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.ProductCategoryNotFound);

            return Result<ProductCategoryDto>.Success(MapToDto(category));
        }
        finally
        {
            if (ownsTransaction && _unitOfWork.HasActiveTransaction)
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            }
        }
    }

    public async Task<Result<ProductCategoryDto>> CreateCategoryAsync(CreateProductCategoryRequest request, CancellationToken ct = default)
    {
        if (!_tenantContext.OrganizationId.HasValue)
            return Result<ProductCategoryDto>.Failure(ErrorCode.UNAUTHORIZED, ErrorMessages.Unauthorized);

        if (!IsCloudRuntimeMode())
            return Result<ProductCategoryDto>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.CloudOnlyOperationUnavailable);

        if (!IsAuthorizedForWrite())
            return Result<ProductCategoryDto>.Failure(ErrorCode.FORBIDDEN, ErrorMessages.Forbidden);

        var validationErrors = CreateProductCategoryRequestValidator.Validate(request);
        if (validationErrors.Count > 0)
            return Result<ProductCategoryDto>.Failure(ErrorCode.VALIDATION_ERROR, ErrorMessages.ValidationError, validationErrors);

        var idempotencyKey = request.IdempotencyKey!;
        var orgId = _tenantContext.OrganizationId.Value;

        await _unitOfWork.BeginTransactionAsync(ct);
        try
        {
            try
            {
                var idempotencyResult = await _idempotencyService.CheckAsync<CreateProductCategoryRequest, ProductCategoryDto>(
                    "catalog.category.create", idempotencyKey, null, request, ct);

                if (idempotencyResult.IsReplay && idempotencyResult.ReplayedResponse != null)
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return Result<ProductCategoryDto>.Success(idempotencyResult.ReplayedResponse);
                }
            }
            catch (IntegrationDomainException ex) when (string.Equals(ex.Message, "IDEMPOTENCY_MISMATCH", StringComparison.OrdinalIgnoreCase))
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                return Result<ProductCategoryDto>.Failure(ErrorCode.IDEMPOTENCY_MISMATCH, ErrorMessages.IdempotencyMismatch);
            }

            if (request.ParentCategoryId.HasValue)
            {
                var parentExistsAndActive = await _categoryRepository.ExistsAndActiveAsync(orgId, request.ParentCategoryId.Value, ct);
                if (!parentExistsAndActive)
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return Result<ProductCategoryDto>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.CategoryNotFoundOrInactive);
                }
            }

            var codeExists = await _categoryRepository.ExistsByCodeAsync(orgId, request.Code, null, ct);
            if (codeExists)
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                return Result<ProductCategoryDto>.Failure(ErrorCode.CONFLICT, ErrorMessages.DuplicateCategoryCode);
            }

            var category = ProductCategory.Create(orgId, request.Code, request.Name, request.Description, request.ParentCategoryId);

            await _categoryRepository.AddAsync(category, ct);
            await _unitOfWork.SaveChangesAsync(ct);

            await _auditLogger.LogAsync("CREATE", "catalog", "PRODUCT_CATEGORY", category.CategoryId, null, category, null, null, null, ct);
            await _outboxService.EnqueueAsync("catalog.category.created", null, new { CategoryId = category.CategoryId, category.Code, category.Name }, "1.0", ct);

            var dto = MapToDto(category);
            await _idempotencyService.PersistResponseAsync("catalog.category.create", idempotencyKey, null, request, dto, ct);

            await _unitOfWork.CommitTransactionAsync(ct);
            return Result<ProductCategoryDto>.Success(dto);
        }
        catch (Exception)
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            throw;
        }
    }

    public async Task<Result<ProductCategoryDto>> UpdateCategoryAsync(Guid categoryId, UpdateProductCategoryRequest request, CancellationToken ct = default)
    {
        if (!_tenantContext.OrganizationId.HasValue)
            return Result<ProductCategoryDto>.Failure(ErrorCode.UNAUTHORIZED, ErrorMessages.Unauthorized);

        if (!IsCloudRuntimeMode())
            return Result<ProductCategoryDto>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.CloudOnlyOperationUnavailable);

        if (!IsAuthorizedForWrite())
            return Result<ProductCategoryDto>.Failure(ErrorCode.FORBIDDEN, ErrorMessages.Forbidden);

        var validationErrors = UpdateProductCategoryRequestValidator.Validate(request);
        if (validationErrors.Count > 0)
            return Result<ProductCategoryDto>.Failure(ErrorCode.VALIDATION_ERROR, ErrorMessages.ValidationError, validationErrors);

        var idempotencyKey = request.IdempotencyKey!;
        var orgId = _tenantContext.OrganizationId.Value;

        await _unitOfWork.BeginTransactionAsync(ct);
        try
        {
            var idempotencyPayload = new { CategoryId = categoryId, Request = request };
            try
            {
                var idempotencyResult = await _idempotencyService.CheckAsync<object, ProductCategoryDto>(
                    "catalog.category.update", idempotencyKey, null, idempotencyPayload, ct);

                if (idempotencyResult.IsReplay && idempotencyResult.ReplayedResponse != null)
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return Result<ProductCategoryDto>.Success(idempotencyResult.ReplayedResponse);
                }
            }
            catch (IntegrationDomainException ex) when (string.Equals(ex.Message, "IDEMPOTENCY_MISMATCH", StringComparison.OrdinalIgnoreCase))
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                return Result<ProductCategoryDto>.Failure(ErrorCode.IDEMPOTENCY_MISMATCH, ErrorMessages.IdempotencyMismatch);
            }

            var category = await _categoryRepository.GetByIdAsync(orgId, categoryId, ct);
            if (category == null)
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                return Result<ProductCategoryDto>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.ProductCategoryNotFound);
            }

            if (request.ParentCategoryId.HasValue)
            {
                if (request.ParentCategoryId.Value == categoryId)
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return Result<ProductCategoryDto>.Failure(
                        ErrorCode.VALIDATION_ERROR,
                        ErrorMessages.CategorySelfParent,
                        new[] { new ApiErrorDetailDto("parent_category_id", ErrorMessages.CategorySelfParent) });
                }

                var parentExistsAndActive = await _categoryRepository.ExistsAndActiveAsync(orgId, request.ParentCategoryId.Value, ct);
                if (!parentExistsAndActive)
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return Result<ProductCategoryDto>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.CategoryNotFoundOrInactive);
                }

                // Prevent multi-hop cycles (e.g. A -> B -> C, then patching A's parent to C) that break BranchLocal sync (GA-025).
                var parentLookup = await _categoryRepository.GetParentLookupByOrganizationAsync(orgId, ct);
                var visited = new HashSet<Guid>();
                Guid? ancestorId = request.ParentCategoryId.Value;
                while (ancestorId.HasValue && visited.Add(ancestorId.Value))
                {
                    if (ancestorId.Value == categoryId)
                    {
                        await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                        return Result<ProductCategoryDto>.Failure(
                            ErrorCode.VALIDATION_ERROR,
                            ErrorMessages.CategorySelfParent,
                            new[] { new ApiErrorDetailDto("parent_category_id", ErrorMessages.CategorySelfParent) });
                    }

                    ancestorId = parentLookup.TryGetValue(ancestorId.Value, out var nextParentId)
                        ? nextParentId
                        : null;
                }
            }

            // Support true partial PATCH semantics: omitted fields retain existing category attributes
            // so patching e.g. { "is_active": false } does not clear parent_category_id or description.
            category.UpdateDetails(
                request.Name ?? category.Name,
                request.Description ?? category.Description,
                request.ParentCategoryId ?? category.ParentCategoryId);

            if (request.IsActive.HasValue)
            {
                category.SetActiveState(request.IsActive.Value);
            }

            await _unitOfWork.SaveChangesAsync(ct);

            await _auditLogger.LogAsync("UPDATE", "catalog", "PRODUCT_CATEGORY", category.CategoryId, null, category, null, null, null, ct);
            await _outboxService.EnqueueAsync(
                "catalog.category.updated",
                null,
                new
                {
                    CategoryId = category.CategoryId,
                    category.ParentCategoryId,
                    category.Code,
                    category.Name,
                    category.Description,
                    category.IsActive
                },
                "1.0",
                ct);

            var dto = MapToDto(category);
            await _idempotencyService.PersistResponseAsync("catalog.category.update", idempotencyKey, null, idempotencyPayload, dto, ct);

            await _unitOfWork.CommitTransactionAsync(ct);
            return Result<ProductCategoryDto>.Success(dto);
        }
        catch (Exception)
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            throw;
        }
    }

    private bool IsCloudRuntimeMode() =>
        _runtimeModeProvider.CurrentMode == ErpRuntimeMode.Cloud;

    private bool IsAuthorizedForWrite() =>
        string.Equals(_currentUser.Role, "Admin", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(_currentUser.Role, "Pharmacist", StringComparison.OrdinalIgnoreCase);

    private bool IsAuthorizedForRead() =>
        string.Equals(_currentUser.Role, "Admin", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(_currentUser.Role, "Pharmacist", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(_currentUser.Role, "Cashier", StringComparison.OrdinalIgnoreCase);

    private static List<ApiErrorDetailDto> ValidatePagination(int page, int pageSize)
    {
        var errors = new List<ApiErrorDetailDto>();
        if (page < 1)
            errors.Add(new ApiErrorDetailDto("page", "Page must be at least 1."));
        if (pageSize is < 1 or > 200)
            errors.Add(new ApiErrorDetailDto("page_size", "PageSize must be between 1 and 200."));
        return errors;
    }

    private static ProductCategoryDto MapToDto(ProductCategory category) =>
        new(category.CategoryId, category.OrganizationId, category.ParentCategoryId, category.Code, category.Name, category.Description, category.IsActive, category.CreatedAt, category.UpdatedAt);
}

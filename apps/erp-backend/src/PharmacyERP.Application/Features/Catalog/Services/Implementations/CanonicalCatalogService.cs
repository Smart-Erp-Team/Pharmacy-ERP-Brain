namespace PharmacyERP.Application.Features.Catalog.Services.Implementations;

/// <summary>
/// Implementation of Stage 1 canonical catalog read contract and approved AI configuration writes.
/// </summary>
public class CanonicalCatalogService : ICanonicalCatalogService
{
    private const string ProductsWriteScope = "canonical.configuration.products";
    private const string ReorderRulesWriteScope = "canonical.configuration.reorder-rules";

    private readonly IProductRepository _productRepository;
    private readonly IProductCategoryRepository _categoryRepository;
    private readonly IProductUomRepository _productUomRepository;
    private readonly IProductReorderRuleRepository _reorderRuleRepository;
    private readonly IBranchRepository _branchRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUser _currentUser;
    private readonly IRuntimeModeProvider _runtimeModeProvider;
    private readonly IDateTimeProvider _dateTimeProvider;
    private readonly IIdempotencyService _idempotencyService;
    private readonly IAuditLogger _auditLogger;
    private readonly IOutboxService _outboxService;
    private readonly INonLotBatchInitializer _nonLotBatchInitializer;
    private readonly IProductInventoryUsageChecker _usageChecker;
    private readonly ICanonicalStage2Repository? _canonicalStage2Repository;

    public CanonicalCatalogService(
        IProductRepository productRepository,
        IProductCategoryRepository categoryRepository,
        IProductUomRepository productUomRepository,
        IProductReorderRuleRepository reorderRuleRepository,
        IBranchRepository branchRepository,
        IUnitOfWork unitOfWork,
        ITenantContext tenantContext,
        ICurrentUser currentUser,
        IRuntimeModeProvider runtimeModeProvider,
        IDateTimeProvider dateTimeProvider,
        IIdempotencyService idempotencyService,
        IAuditLogger auditLogger,
        IOutboxService outboxService,
        INonLotBatchInitializer nonLotBatchInitializer,
        IProductInventoryUsageChecker usageChecker,
        ICanonicalStage2Repository? canonicalStage2Repository = null)
    {
        _productRepository = productRepository;
        _categoryRepository = categoryRepository;
        _productUomRepository = productUomRepository;
        _reorderRuleRepository = reorderRuleRepository;
        _branchRepository = branchRepository;
        _unitOfWork = unitOfWork;
        _tenantContext = tenantContext;
        _currentUser = currentUser;
        _runtimeModeProvider = runtimeModeProvider;
        _dateTimeProvider = dateTimeProvider;
        _idempotencyService = idempotencyService;
        _auditLogger = auditLogger;
        _outboxService = outboxService;
        _nonLotBatchInitializer = nonLotBatchInitializer;
        _usageChecker = usageChecker;
        _canonicalStage2Repository = canonicalStage2Repository;
    }

    public async Task<Result<PagedResult<CanonicalProductDto>>> GetCanonicalProductsFeedAsync(
        DateTimeOffset? updatedSince,
        string? cursor,
        int limit = 100,
        CancellationToken ct = default)
    {
        // Defense-in-depth Cloud check matching Stage 2 canonical endpoints.
        if (!IsCloudRuntimeMode())
            return Result<PagedResult<CanonicalProductDto>>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.CloudOnlyOperationUnavailable);

        if (!_tenantContext.OrganizationId.HasValue || _tenantContext.OrganizationId.Value == Guid.Empty)
            return Result<PagedResult<CanonicalProductDto>>.Failure(ErrorCode.UNAUTHORIZED, ErrorMessages.Unauthorized);

        if (!IsReadAuthorized())
            return Result<PagedResult<CanonicalProductDto>>.Failure(ErrorCode.FORBIDDEN, ErrorMessages.Forbidden);

        var orgId = _tenantContext.OrganizationId.Value;
        CanonicalOutboxCursor? decodedCursor = null;

        if (!string.IsNullOrWhiteSpace(cursor))
        {
            if (!CanonicalOutboxCursor.TryDecode(cursor, out var parsedCursor)
                || !IsProductsCompatibleCursor(parsedCursor))
            {
                return Result<PagedResult<CanonicalProductDto>>.Failure(
                    ErrorCode.VALIDATION_ERROR,
                    "Invalid cursor format.",
                    new[] { new ApiErrorDetailDto("cursor", "Invalid cursor format.") });
            }

            decodedCursor = parsedCursor;
        }

        if (_canonicalStage2Repository is null)
        {
            throw new InvalidOperationException("ICanonicalStage2Repository is required for canonical product feed queries.");
        }

        var resolvedLimit = Math.Clamp(limit, 1, 1000);
        var ownsTransaction = !_unitOfWork.HasActiveTransaction;

        try
        {
            if (ownsTransaction)
            {
                await _unitOfWork.BeginTransactionAsync(ct);
            }

            var page = await _canonicalStage2Repository.GetUnifiedCanonicalProductsPageAsync(
                orgId,
                updatedSince,
                decodedCursor,
                resolvedLimit,
                ct);

            return Result<PagedResult<CanonicalProductDto>>.Success(page);
        }
        finally
        {
            if (ownsTransaction && _unitOfWork.HasActiveTransaction)
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            }
        }
    }

    public async Task<Result<CanonicalWriteResultDto>> ConfigureProductAsync(
        CanonicalProductConfigurationRequest request,
        CancellationToken ct = default)
    {
        if (!_tenantContext.OrganizationId.HasValue)
            return Result<CanonicalWriteResultDto>.Failure(ErrorCode.UNAUTHORIZED, ErrorMessages.Unauthorized);

        if (!IsCloudRuntimeMode())
            return Result<CanonicalWriteResultDto>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.CloudOnlyOperationUnavailable);

        if (!IsWriteAuthorized())
            return Result<CanonicalWriteResultDto>.Failure(ErrorCode.FORBIDDEN, ErrorMessages.Forbidden);

        var validationErrors = ValidateProductConfigurationRequest(request);
        if (validationErrors.Count > 0)
            return Result<CanonicalWriteResultDto>.Failure(ErrorCode.VALIDATION_ERROR, ErrorMessages.ValidationError, validationErrors);

        var orgId = _tenantContext.OrganizationId.Value;

        await _unitOfWork.BeginTransactionAsync(ct);
        try
        {
            try
            {
                var idempotencyResult = await _idempotencyService.CheckAsync<CanonicalProductConfigurationRequest, CanonicalWriteResultDto>(
                    ProductsWriteScope, request.IdempotencyKey, null, request, ct);

                if (idempotencyResult.IsReplay && idempotencyResult.ReplayedResponse != null)
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return Result<CanonicalWriteResultDto>.Success(idempotencyResult.ReplayedResponse);
                }
            }
            catch (IntegrationDomainException ex) when (string.Equals(ex.Message, "IDEMPOTENCY_MISMATCH", StringComparison.OrdinalIgnoreCase))
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                return Result<CanonicalWriteResultDto>.Failure(ErrorCode.IDEMPOTENCY_MISMATCH, ErrorMessages.IdempotencyMismatch);
            }

            Guid targetEntityId;
            string entityType;

            switch (request.Action)
            {
                case CatalogConfigurationAction.CreateProduct:
                {
                    var catExists = await _categoryRepository.ExistsAndActiveAsync(orgId, request.CategoryId!.Value, ct);
                    if (!catExists)
                    {
                        await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                        return Result<CanonicalWriteResultDto>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.CategoryNotFoundOrInactive);
                    }

                    var skuExists = await _productRepository.ExistsBySkuAsync(orgId, request.Sku!, null, ct);
                    if (skuExists)
                    {
                        await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                        return Result<CanonicalWriteResultDto>.Failure(ErrorCode.CONFLICT, ErrorMessages.DuplicateSku);
                    }

                    if (!string.IsNullOrWhiteSpace(request.Barcode))
                    {
                        var barcodeExists = await _productRepository.ExistsByBarcodeAsync(orgId, request.Barcode, null, ct);
                        if (barcodeExists)
                        {
                            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                            return Result<CanonicalWriteResultDto>.Failure(ErrorCode.CONFLICT, ErrorMessages.DuplicateBarcode);
                        }
                    }

                    var initialUoms = request.Uoms!.Select(u => new InitialUomDefinition(
                        u.UomCode,
                        u.DisplayName,
                        u.ConversionToBase,
                        u.SaleUnitPrice,
                        u.IsBase,
                        u.IsSellable,
                        u.IsPurchasable
                    )).ToList();

                    var product = Product.Create(
                        orgId,
                        request.CategoryId.Value,
                        request.Sku!,
                        request.Barcode,
                        request.Name!,
                        request.GenericName,
                        request.BrandName,
                        request.BaseUomCode!,
                        request.TaxRate!.Value,
                        request.ImageUrl,
                        request.LotTrackingRequired!.Value,
                        request.ExpiryAlertDays!.Value,
                        initialUoms);

                    if (!product.LotTrackingRequired)
                    {
                        await _nonLotBatchInitializer.EnsureNonLotBatchExistsAsync(orgId, product.ProductId, ct);
                    }

                    await _productRepository.AddAsync(product, ct);
                    await _unitOfWork.SaveChangesAsync(ct);

                    var afterData = new
                    {
                        product.ProductId,
                        product.CategoryId,
                        product.Sku,
                        product.Barcode,
                        product.Name,
                        product.GenericName,
                        product.BrandName,
                        product.BaseUomCode,
                        product.TaxRate,
                        product.ImageUrl,
                        product.LotTrackingRequired,
                        product.ExpiryAlertDays,
                        product.IsActive
                    };

                    await _auditLogger.LogAsync("CREATE", "catalog", "PRODUCT", product.ProductId, null, afterData, null, AuditActorType.AI_ASSISTED, request.SourcePromptId, ct);
                    await _outboxService.EnqueueAsync("catalog.product.created", null, new { ProductId = product.ProductId, product.Sku, product.Name, product.LotTrackingRequired }, "1.0", ct);

                    targetEntityId = product.ProductId;
                    entityType = "PRODUCT";
                    break;
                }

                case CatalogConfigurationAction.UpdateProduct:
                {
                    var product = await _productRepository.GetByIdWithUomsAsync(orgId, request.ProductId!.Value, ct);
                    if (product == null)
                    {
                        await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                        return Result<CanonicalWriteResultDto>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.ProductNotFound);
                    }

                    var beforeData = new
                    {
                        product.CategoryId,
                        product.Sku,
                        product.Barcode,
                        product.Name,
                        product.GenericName,
                        product.BrandName,
                        product.TaxRate,
                        product.ImageUrl,
                        product.ExpiryAlertDays,
                        product.IsActive,
                        product.BaseUomCode,
                        product.LotTrackingRequired
                    };

                    if (request.CategoryId.HasValue && request.CategoryId.Value != product.CategoryId)
                    {
                        var catExists = await _categoryRepository.ExistsAndActiveAsync(orgId, request.CategoryId.Value, ct);
                        if (!catExists)
                        {
                            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                            return Result<CanonicalWriteResultDto>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.CategoryNotFoundOrInactive);
                        }
                    }

                    if (request.Sku != null && !string.Equals(request.Sku, product.Sku, StringComparison.Ordinal))
                    {
                        var skuExists = await _productRepository.ExistsBySkuAsync(orgId, request.Sku, product.ProductId, ct);
                        if (skuExists)
                        {
                            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                            return Result<CanonicalWriteResultDto>.Failure(ErrorCode.CONFLICT, ErrorMessages.DuplicateSku);
                        }
                    }

                    if (request.Barcode != null && !string.Equals(request.Barcode, product.Barcode, StringComparison.Ordinal))
                    {
                        var barcodeExists = await _productRepository.ExistsByBarcodeAsync(orgId, request.Barcode, product.ProductId, ct);
                        if (barcodeExists)
                        {
                            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                            return Result<CanonicalWriteResultDto>.Failure(ErrorCode.CONFLICT, ErrorMessages.DuplicateBarcode);
                        }
                    }

                    var modifyingBaseUom = !string.IsNullOrWhiteSpace(request.BaseUomCode) && !string.Equals(request.BaseUomCode, product.BaseUomCode, StringComparison.Ordinal);
                    var modifyingLotTracking = request.LotTrackingRequired.HasValue && request.LotTrackingRequired.Value != product.LotTrackingRequired;

                    if (modifyingBaseUom || modifyingLotTracking)
                    {
                        var hasHistory = await _usageChecker.HasAnyStockOrPostedHistoryForProductAsync(orgId, product.ProductId, ct);
                        if (hasHistory)
                        {
                            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                            return Result<CanonicalWriteResultDto>.Failure(ErrorCode.CONFLICT, ErrorMessages.HistoricalUomModificationForbidden);
                        }

                        if (modifyingLotTracking)
                        {
                            product.ChangeLotTrackingPolicy(request.LotTrackingRequired!.Value, hasHistory);

                            if (!product.LotTrackingRequired)
                            {
                                await _nonLotBatchInitializer.EnsureNonLotBatchExistsAsync(orgId, product.ProductId, ct);
                            }
                        }

                        if (modifyingBaseUom)
                        {
                            if (product.BeginBaseUomChange(request.BaseUomCode!, hasHistory))
                            {
                                await _unitOfWork.SaveChangesAsync(ct);
                            }

                            product.ChangeBaseUom(request.BaseUomCode!, hasHistory);
                        }
                    }

                    product.UpdateDetails(
                        request.CategoryId,
                        request.Sku,
                        request.Barcode,
                        request.Name ?? product.Name,
                        request.GenericName ?? product.GenericName,
                        request.BrandName ?? product.BrandName,
                        request.TaxRate ?? product.TaxRate,
                        request.ImageUrl ?? product.ImageUrl,
                        request.ExpiryAlertDays ?? product.ExpiryAlertDays);

                    if (request.IsActive.HasValue)
                    {
                        product.SetActiveState(request.IsActive.Value);
                    }

                    await _unitOfWork.SaveChangesAsync(ct);

                    var afterData = new
                    {
                        product.CategoryId,
                        product.Sku,
                        product.Barcode,
                        product.Name,
                        product.GenericName,
                        product.BrandName,
                        product.TaxRate,
                        product.ImageUrl,
                        product.ExpiryAlertDays,
                        product.IsActive,
                        product.BaseUomCode,
                        product.LotTrackingRequired
                    };

                    await _auditLogger.LogAsync("UPDATE", "catalog", "PRODUCT", product.ProductId, beforeData, afterData, null, AuditActorType.AI_ASSISTED, request.SourcePromptId, ct);
                    await _outboxService.EnqueueAsync(
                        "catalog.product.updated",
                        null,
                        new
                        {
                            ProductId = product.ProductId,
                            product.CategoryId,
                            product.Sku,
                            product.Barcode,
                            product.Name,
                            product.GenericName,
                            product.BrandName,
                            product.BaseUomCode,
                            product.TaxRate,
                            product.ImageUrl,
                            product.LotTrackingRequired,
                            product.ExpiryAlertDays,
                            product.IsActive
                        },
                        "1.0",
                        ct);

                    targetEntityId = product.ProductId;
                    entityType = "PRODUCT";
                    break;
                }

                case CatalogConfigurationAction.AddUom:
                {
                    var product = await _productRepository.GetByIdWithUomsAsync(orgId, request.ProductId!.Value, ct);
                    if (product == null)
                    {
                        await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                        return Result<CanonicalWriteResultDto>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.ProductNotFound);
                    }

                    var uomExists = await _productUomRepository.ExistsByUomCodeAsync(orgId, product.ProductId, request.UomCode!, null, ct);
                    if (uomExists)
                    {
                        await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                        return Result<CanonicalWriteResultDto>.Failure(ErrorCode.CONFLICT, ErrorMessages.DuplicateUomCode);
                    }

                    var newUom = product.AddUom(
                        request.UomCode!,
                        request.DisplayName!,
                        request.ConversionToBase!.Value,
                        request.SaleUnitPrice,
                        request.IsBase ?? false,
                        request.IsSellable ?? false,
                        request.IsPurchasable ?? true);

                    await _productUomRepository.AddAsync(newUom, ct);
                    await _unitOfWork.SaveChangesAsync(ct);

                    var afterUom = new
                    {
                        newUom.ProductUomId,
                        newUom.ProductId,
                        newUom.UomCode,
                        newUom.DisplayName,
                        newUom.ConversionToBase,
                        newUom.SaleUnitPrice,
                        newUom.IsBase,
                        newUom.IsSellable,
                        newUom.IsPurchasable,
                        newUom.IsActive
                    };

                    await _auditLogger.LogAsync("CREATE", "catalog", "PRODUCT_UOM", newUom.ProductUomId, null, afterUom, null, AuditActorType.AI_ASSISTED, request.SourcePromptId, ct);
                    await _outboxService.EnqueueAsync("catalog.uom.created", null, new { newUom.ProductUomId, newUom.ProductId, newUom.UomCode, newUom.ConversionToBase }, "1.0", ct);

                    targetEntityId = newUom.ProductUomId;
                    entityType = "PRODUCT_UOM";
                    break;
                }

                case CatalogConfigurationAction.UpdateUom:
                {
                    var product = await _productRepository.GetByIdWithUomsAsync(orgId, request.ProductId!.Value, ct);
                    if (product == null)
                    {
                        await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                        return Result<CanonicalWriteResultDto>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.ProductNotFound);
                    }

                    var uom = await _productUomRepository.GetByIdAsync(orgId, product.ProductId, request.ProductUomId!.Value, ct);
                    if (uom == null)
                    {
                        await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                        return Result<CanonicalWriteResultDto>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.ProductUomNotFound);
                    }

                    var beforeUom = new
                    {
                        uom.DisplayName,
                        uom.ConversionToBase,
                        uom.SaleUnitPrice,
                        uom.IsSellable,
                        uom.IsPurchasable,
                        uom.IsActive
                    };

                    if (request.ConversionToBase.HasValue && request.ConversionToBase.Value != uom.ConversionToBase)
                    {
                        var hasUsage = await _usageChecker.HasAnyStockOrDocumentReferenceForUomAsync(orgId, product.ProductId, uom.ProductUomId, ct);
                        if (hasUsage)
                        {
                            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                            return Result<CanonicalWriteResultDto>.Failure(ErrorCode.CONFLICT, ErrorMessages.HistoricalUomModificationForbidden);
                        }

                        uom.UpdateConversionFactor(request.ConversionToBase.Value, hasUsage);
                    }

                    if (request.IsActive.HasValue && !request.IsActive.Value && uom.IsBase)
                    {
                        await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                        return Result<CanonicalWriteResultDto>.Failure(ErrorCode.CONFLICT, ErrorMessages.CannotDeactivateBaseUom);
                    }

                    var displayName = request.DisplayName ?? uom.DisplayName;
                    var saleUnitPrice = request.SaleUnitPrice.HasValue ? request.SaleUnitPrice : uom.SaleUnitPrice;
                    var isSellable = request.IsSellable ?? uom.IsSellable;
                    var isPurchasable = request.IsPurchasable ?? uom.IsPurchasable;

                    uom.UpdateNonHistoricalAttributes(displayName, saleUnitPrice, isSellable, isPurchasable);

                    if (request.IsActive.HasValue)
                    {
                        if (request.IsActive.Value)
                            uom.Activate();
                        else
                            uom.Deactivate();
                    }

                    await _unitOfWork.SaveChangesAsync(ct);

                    var afterUom = new
                    {
                        uom.DisplayName,
                        uom.ConversionToBase,
                        uom.SaleUnitPrice,
                        uom.IsSellable,
                        uom.IsPurchasable,
                        uom.IsActive
                    };

                    await _auditLogger.LogAsync("UPDATE", "catalog", "PRODUCT_UOM", uom.ProductUomId, beforeUom, afterUom, null, AuditActorType.AI_ASSISTED, request.SourcePromptId, ct);
                    await _outboxService.EnqueueAsync("catalog.uom.updated", null, new { uom.ProductUomId, uom.ProductId, uom.UomCode, uom.IsActive }, "1.0", ct);

                    targetEntityId = uom.ProductUomId;
                    entityType = "PRODUCT_UOM";
                    break;
                }

                case CatalogConfigurationAction.DeactivateUom:
                {
                    var product = await _productRepository.GetByIdWithUomsAsync(orgId, request.ProductId!.Value, ct);
                    if (product == null)
                    {
                        await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                        return Result<CanonicalWriteResultDto>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.ProductNotFound);
                    }

                    var uom = await _productUomRepository.GetByIdAsync(orgId, product.ProductId, request.ProductUomId!.Value, ct);
                    if (uom == null)
                    {
                        await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                        return Result<CanonicalWriteResultDto>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.ProductUomNotFound);
                    }

                    if (uom.IsBase)
                    {
                        await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                        return Result<CanonicalWriteResultDto>.Failure(ErrorCode.CONFLICT, ErrorMessages.CannotDeactivateBaseUom);
                    }

                    var beforeUom = new { uom.IsActive };
                    uom.Deactivate();

                    await _unitOfWork.SaveChangesAsync(ct);

                    var afterUom = new { uom.IsActive };
                    await _auditLogger.LogAsync("DEACTIVATE", "catalog", "PRODUCT_UOM", uom.ProductUomId, beforeUom, afterUom, null, AuditActorType.AI_ASSISTED, request.SourcePromptId, ct);
                    await _outboxService.EnqueueAsync("catalog.uom.updated", null, new { uom.ProductUomId, uom.ProductId, uom.UomCode, uom.IsActive }, "1.0", ct);

                    targetEntityId = uom.ProductUomId;
                    entityType = "PRODUCT_UOM";
                    break;
                }

                default:
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return Result<CanonicalWriteResultDto>.Failure(ErrorCode.MALFORMED_REQUEST, ErrorMessages.InvalidConfigurationAction);
                }
            }

            var resultDto = new CanonicalWriteResultDto(
                request.RequestId,
                CanonicalWriteStatuses.Succeeded,
                targetEntityId,
                entityType,
                _dateTimeProvider.UtcNow);

            await _idempotencyService.PersistResponseAsync(ProductsWriteScope, request.IdempotencyKey, null, request, resultDto, ct);
            await _unitOfWork.CommitTransactionAsync(ct);

            return Result<CanonicalWriteResultDto>.Success(resultDto);
        }
        catch (CatalogDomainException ex)
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            var errorCode = ex switch
            {
                HistoricalUomModificationForbiddenException => ErrorCode.CONFLICT,
                InvalidBaseUomInvariantException => ErrorCode.CONFLICT,
                _ => ErrorCode.VALIDATION_ERROR
            };
            return Result<CanonicalWriteResultDto>.Failure(errorCode, ex.Message);
        }
        catch (Exception)
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            throw;
        }
    }

    public async Task<Result<CanonicalWriteResultDto>> ConfigureReorderRuleAsync(
        CanonicalReorderRuleConfigurationRequest request,
        CancellationToken ct = default)
    {
        if (!_tenantContext.OrganizationId.HasValue)
            return Result<CanonicalWriteResultDto>.Failure(ErrorCode.UNAUTHORIZED, ErrorMessages.Unauthorized);

        if (!IsCloudRuntimeMode())
            return Result<CanonicalWriteResultDto>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.CloudOnlyOperationUnavailable);

        if (!IsWriteAuthorized())
            return Result<CanonicalWriteResultDto>.Failure(ErrorCode.FORBIDDEN, ErrorMessages.Forbidden);

        if (!_currentUser.CanAccessBranch(request.BranchId))
            return Result<CanonicalWriteResultDto>.Failure(ErrorCode.FORBIDDEN_BRANCH, ErrorMessages.ForbiddenBranch);

        var validationErrors = ValidateReorderRuleConfigurationRequest(request);
        if (validationErrors.Count > 0)
            return Result<CanonicalWriteResultDto>.Failure(ErrorCode.VALIDATION_ERROR, ErrorMessages.ValidationError, validationErrors);

        var orgId = _tenantContext.OrganizationId.Value;

        await _unitOfWork.BeginTransactionAsync(ct);
        try
        {
            try
            {
                var idempotencyResult = await _idempotencyService.CheckAsync<CanonicalReorderRuleConfigurationRequest, CanonicalWriteResultDto>(
                    ReorderRulesWriteScope, request.IdempotencyKey, request.BranchId, request, ct);

                if (idempotencyResult.IsReplay && idempotencyResult.ReplayedResponse != null)
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return Result<CanonicalWriteResultDto>.Success(idempotencyResult.ReplayedResponse);
                }
            }
            catch (IntegrationDomainException ex) when (string.Equals(ex.Message, "IDEMPOTENCY_MISMATCH", StringComparison.OrdinalIgnoreCase))
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                return Result<CanonicalWriteResultDto>.Failure(ErrorCode.IDEMPOTENCY_MISMATCH, ErrorMessages.IdempotencyMismatch);
            }

            var branch = await _branchRepository.GetByIdAsync(orgId, request.BranchId, ct);
            if (branch == null)
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                return Result<CanonicalWriteResultDto>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
            }

            var product = await _productRepository.GetByIdAsync(orgId, request.ProductId, ct);
            if (product == null)
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                return Result<CanonicalWriteResultDto>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.ProductNotFound);
            }

            await _reorderRuleRepository.AcquireUpsertLockAsync(orgId, request.BranchId, request.ProductId, ct);
            var existingRule = await _reorderRuleRepository.GetByBranchAndProductAsync(orgId, request.BranchId, request.ProductId, ct);
            Guid targetEntityId;

            if (existingRule != null)
            {
                var beforeData = new
                {
                    existingRule.ReorderPointBase,
                    existingRule.ReorderQuantityBase,
                    existingRule.MaxQuantityBase,
                    existingRule.IsActive
                };

                existingRule.UpdateThresholds(request.ReorderPointBase, request.ReorderQuantityBase, request.MaxQuantityBase);
                existingRule.SetActiveState(request.IsActive);

                await _unitOfWork.SaveChangesAsync(ct);

                var afterData = new
                {
                    existingRule.ReorderPointBase,
                    existingRule.ReorderQuantityBase,
                    existingRule.MaxQuantityBase,
                    existingRule.IsActive
                };

                await _auditLogger.LogAsync("UPDATE", "catalog", "PRODUCT_REORDER_RULE", existingRule.ReorderRuleId, beforeData, afterData, request.BranchId, AuditActorType.AI_ASSISTED, request.SourcePromptId, ct);
                await _outboxService.EnqueueAsync("catalog.reorderrule.updated", request.BranchId, new { existingRule.ReorderRuleId, existingRule.BranchId, existingRule.ProductId, existingRule.IsActive }, "1.0", ct);

                targetEntityId = existingRule.ReorderRuleId;
            }
            else
            {
                var newRule = ProductReorderRule.Create(
                    orgId,
                    request.ProductId,
                    request.BranchId,
                    request.ReorderPointBase,
                    request.ReorderQuantityBase,
                    request.MaxQuantityBase);

                newRule.SetActiveState(request.IsActive);

                await _reorderRuleRepository.AddAsync(newRule, ct);
                await _unitOfWork.SaveChangesAsync(ct);

                var afterData = new
                {
                    newRule.ReorderRuleId,
                    newRule.BranchId,
                    newRule.ProductId,
                    newRule.ReorderPointBase,
                    newRule.ReorderQuantityBase,
                    newRule.MaxQuantityBase,
                    newRule.IsActive
                };

                await _auditLogger.LogAsync("CREATE", "catalog", "PRODUCT_REORDER_RULE", newRule.ReorderRuleId, null, afterData, request.BranchId, AuditActorType.AI_ASSISTED, request.SourcePromptId, ct);
                await _outboxService.EnqueueAsync("catalog.reorderrule.created", request.BranchId, new { newRule.ReorderRuleId, newRule.BranchId, newRule.ProductId, newRule.IsActive }, "1.0", ct);

                targetEntityId = newRule.ReorderRuleId;
            }

            var resultDto = new CanonicalWriteResultDto(
                request.RequestId,
                CanonicalWriteStatuses.Succeeded,
                targetEntityId,
                "PRODUCT_REORDER_RULE",
                _dateTimeProvider.UtcNow);

            await _idempotencyService.PersistResponseAsync(ReorderRulesWriteScope, request.IdempotencyKey, request.BranchId, request, resultDto, ct);
            await _unitOfWork.CommitTransactionAsync(ct);

            return Result<CanonicalWriteResultDto>.Success(resultDto);
        }
        catch (CatalogDomainException ex)
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            var errorCode = ex switch
            {
                HistoricalUomModificationForbiddenException => ErrorCode.CONFLICT,
                InvalidBaseUomInvariantException => ErrorCode.CONFLICT,
                _ => ErrorCode.VALIDATION_ERROR
            };
            return Result<CanonicalWriteResultDto>.Failure(errorCode, ex.Message);
        }
        catch (Exception)
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            throw;
        }
    }

    private bool IsCloudRuntimeMode() =>
        _runtimeModeProvider.CurrentMode == ErpRuntimeMode.Cloud;

    private bool IsReadAuthorized() =>
        string.Equals(_currentUser.Role, "Admin", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(_currentUser.Role, "Pharmacist", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(_currentUser.Role, "CanonicalReader", StringComparison.OrdinalIgnoreCase);

    private bool IsWriteAuthorized() =>
        string.Equals(_currentUser.Role, "Admin", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(_currentUser.Role, "Pharmacist", StringComparison.OrdinalIgnoreCase);

    private static bool IsProductsCompatibleCursor(CanonicalOutboxCursor cursor) =>
        cursor.IsSequence ||
        (cursor.IsKeyset &&
         cursor.Timestamp.HasValue &&
         cursor.PrimaryId.HasValue &&
         cursor.PrimaryId.Value != Guid.Empty &&
         !cursor.SecondaryId.HasValue &&
         cursor.HighWaterEventSeq.HasValue);

    private static List<ApiErrorDetailDto> ValidateProductConfigurationRequest(CanonicalProductConfigurationRequest request)
    {
        var errors = new List<ApiErrorDetailDto>();

        if (request.RequestId == Guid.Empty)
            errors.Add(new ApiErrorDetailDto("request_id", ErrorMessages.InvalidRequestId));

        if (string.IsNullOrWhiteSpace(request.SourcePromptId) || request.SourcePromptId.Length > 100)
            errors.Add(new ApiErrorDetailDto("source_prompt_id", ErrorMessages.InvalidSourcePromptId));

        var hasIdempotencyError = false;
        if (string.IsNullOrWhiteSpace(request.IdempotencyKey))
        {
            errors.Add(new ApiErrorDetailDto("idempotency_key", ErrorMessages.InvalidIdempotencyKey));
            hasIdempotencyError = true;
        }
        else if (request.IdempotencyKey.Length > 100)
        {
            errors.Add(new ApiErrorDetailDto("idempotency_key", "IdempotencyKey cannot exceed 100 characters."));
            hasIdempotencyError = true;
        }

        switch (request.Action)
        {
            case CatalogConfigurationAction.CreateProduct:
            {
                if (!request.CategoryId.HasValue || request.CategoryId.Value == Guid.Empty)
                    errors.Add(new ApiErrorDetailDto("category_id", "CategoryId is required."));

                if (string.IsNullOrWhiteSpace(request.Sku))
                    errors.Add(new ApiErrorDetailDto("sku", "Sku is required."));

                if (string.IsNullOrWhiteSpace(request.Name))
                    errors.Add(new ApiErrorDetailDto("name", "Name is required."));

                if (string.IsNullOrWhiteSpace(request.BaseUomCode))
                    errors.Add(new ApiErrorDetailDto("base_uom_code", "BaseUomCode is required."));

                if (!request.LotTrackingRequired.HasValue)
                    errors.Add(new ApiErrorDetailDto("lot_tracking_required", "LotTrackingRequired is required for product creation."));

                if (!request.TaxRate.HasValue)
                    errors.Add(new ApiErrorDetailDto("tax_rate", "TaxRate is required for product creation."));

                if (!request.ExpiryAlertDays.HasValue)
                    errors.Add(new ApiErrorDetailDto("expiry_alert_days", "ExpiryAlertDays is required for product creation."));

                if (request.Uoms == null || request.Uoms.Count == 0)
                    errors.Add(new ApiErrorDetailDto("uoms", "At least one UOM is required."));

                if (errors.Count == 0)
                {
                    var uoms = request.Uoms!.Select(uom => new CreateProductUomItemRequest(
                        uom.UomCode,
                        uom.DisplayName,
                        uom.ConversionToBase,
                        uom.SaleUnitPrice,
                        uom.IsBase,
                        uom.IsSellable,
                        uom.IsPurchasable
                    )).ToList();

                    var createDto = new CreateProductRequest(
                        request.CategoryId!.Value,
                        request.Sku!,
                        request.Barcode,
                        request.Name!,
                        request.GenericName,
                        request.BrandName,
                        request.BaseUomCode!,
                        request.TaxRate!.Value,
                        request.ImageUrl,
                        request.LotTrackingRequired!.Value,
                        request.ExpiryAlertDays!.Value,
                        uoms,
                        request.IdempotencyKey);

                    var validatorErrors = CreateProductRequestValidator.Validate(createDto);
                    errors.AddRange(validatorErrors);
                }
                break;
            }

            case CatalogConfigurationAction.UpdateProduct:
            {
                if (!request.ProductId.HasValue || request.ProductId.Value == Guid.Empty)
                    errors.Add(new ApiErrorDetailDto("product_id", "ProductId is required."));

                var updateDto = new UpdateProductRequest(
                    request.CategoryId,
                    request.Sku,
                    request.Barcode,
                    request.Name,
                    request.GenericName,
                    request.BrandName,
                    request.BaseUomCode,
                    request.TaxRate,
                    request.ImageUrl,
                    request.LotTrackingRequired,
                    request.ExpiryAlertDays,
                    request.IsActive,
                    request.IdempotencyKey);

                var validatorErrors = UpdateProductRequestValidator.Validate(updateDto);
                errors.AddRange(hasIdempotencyError ? validatorErrors.Where(e => e.Field != "idempotency_key") : validatorErrors);
                break;
            }

            case CatalogConfigurationAction.AddUom:
            {
                if (!request.ProductId.HasValue || request.ProductId.Value == Guid.Empty)
                    errors.Add(new ApiErrorDetailDto("product_id", "ProductId is required."));

                var addUomDto = new CreateProductUomRequest(
                    request.UomCode ?? string.Empty,
                    request.DisplayName ?? string.Empty,
                    request.ConversionToBase ?? 0m,
                    request.SaleUnitPrice,
                    request.IsBase ?? false,
                    request.IsSellable ?? false,
                    request.IsPurchasable ?? true,
                    request.IdempotencyKey);

                var validatorErrors = CreateProductUomRequestValidator.Validate(addUomDto);
                errors.AddRange(hasIdempotencyError ? validatorErrors.Where(e => e.Field != "idempotency_key") : validatorErrors);
                break;
            }

            case CatalogConfigurationAction.UpdateUom:
            {
                if (!request.ProductId.HasValue || request.ProductId.Value == Guid.Empty)
                    errors.Add(new ApiErrorDetailDto("product_id", "ProductId is required."));

                if (!request.ProductUomId.HasValue || request.ProductUomId.Value == Guid.Empty)
                    errors.Add(new ApiErrorDetailDto("product_uom_id", "ProductUomId is required."));

                var updateUomDto = new UpdateProductUomRequest(
                    request.DisplayName,
                    request.ConversionToBase,
                    request.SaleUnitPrice,
                    request.IsSellable,
                    request.IsPurchasable,
                    request.IsActive,
                    request.IdempotencyKey);

                var validatorErrors = UpdateProductUomRequestValidator.Validate(updateUomDto);
                errors.AddRange(hasIdempotencyError ? validatorErrors.Where(e => e.Field != "idempotency_key") : validatorErrors);
                break;
            }

            case CatalogConfigurationAction.DeactivateUom:
            {
                if (!request.ProductId.HasValue || request.ProductId.Value == Guid.Empty)
                    errors.Add(new ApiErrorDetailDto("product_id", "ProductId is required."));

                if (!request.ProductUomId.HasValue || request.ProductUomId.Value == Guid.Empty)
                    errors.Add(new ApiErrorDetailDto("product_uom_id", "ProductUomId is required."));
                break;
            }

            default:
                errors.Add(new ApiErrorDetailDto("action", ErrorMessages.InvalidConfigurationAction));
                break;
        }

        return errors;
    }

    private static List<ApiErrorDetailDto> ValidateReorderRuleConfigurationRequest(CanonicalReorderRuleConfigurationRequest request)
    {
        var errors = new List<ApiErrorDetailDto>();

        if (request.RequestId == Guid.Empty)
            errors.Add(new ApiErrorDetailDto("request_id", ErrorMessages.InvalidRequestId));

        if (string.IsNullOrWhiteSpace(request.SourcePromptId) || request.SourcePromptId.Length > 100)
            errors.Add(new ApiErrorDetailDto("source_prompt_id", ErrorMessages.InvalidSourcePromptId));

        var hasIdempotencyError = false;
        if (string.IsNullOrWhiteSpace(request.IdempotencyKey))
        {
            errors.Add(new ApiErrorDetailDto("idempotency_key", ErrorMessages.InvalidIdempotencyKey));
            hasIdempotencyError = true;
        }
        else if (request.IdempotencyKey.Length > 100)
        {
            errors.Add(new ApiErrorDetailDto("idempotency_key", "IdempotencyKey cannot exceed 100 characters."));
            hasIdempotencyError = true;
        }

        if (request.BranchId == Guid.Empty)
            errors.Add(new ApiErrorDetailDto("branch_id", ErrorMessages.InvalidBranchId));

        if (request.ProductId == Guid.Empty)
            errors.Add(new ApiErrorDetailDto("product_id", "ProductId is required."));

        var upsertDto = new UpsertReorderRuleRequest(
            request.ReorderPointBase,
            request.ReorderQuantityBase,
            request.MaxQuantityBase,
            request.IsActive,
            request.IdempotencyKey);

        var validatorErrors = UpsertReorderRuleRequestValidator.Validate(upsertDto);
        errors.AddRange(hasIdempotencyError ? validatorErrors.Where(e => e.Field != "idempotency_key") : validatorErrors);

        return errors;
    }
}

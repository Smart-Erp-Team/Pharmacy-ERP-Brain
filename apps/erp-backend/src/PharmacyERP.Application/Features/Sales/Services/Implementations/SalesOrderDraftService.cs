using PharmacyERP.Application.Common.Extensions;

namespace PharmacyERP.Application.Features.Sales.Services.Implementations;

/// <summary>Writes non-posting POS drafts with server-resolved catalog pricing and tax snapshots.</summary>
public sealed class SalesOrderDraftService : ISalesOrderDraftService
{
    public const string CreateScope = "sales.orders.create";
    public const string ReplaceLinesScope = "sales.orders.replace-lines";
    public const string CancelScope = "sales.orders.cancel";

    private readonly ISalesOrderDraftRepository _draftRepo;
    private readonly IBranchRepository _branchRepo;
    private readonly IOrganizationRepository _organizationRepo;
    private readonly IProductRepository _productRepo;
    private readonly IProductUomRepository _productUomRepo;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUser _currentUser;
    private readonly IRuntimeModeProvider _runtimeMode;
    private readonly IDateTimeProvider _clock;
    private readonly IIdempotencyService _idempotency;
    private readonly IAuditLogger _auditLogger;

    public SalesOrderDraftService(ISalesOrderDraftRepository draftRepo, IBranchRepository branchRepo,
        IOrganizationRepository organizationRepo, IProductRepository productRepo, IProductUomRepository productUomRepo,
        IUnitOfWork unitOfWork, ITenantContext tenantContext, ICurrentUser currentUser,
        IRuntimeModeProvider runtimeMode, IDateTimeProvider clock, IIdempotencyService idempotency, IAuditLogger auditLogger)
    {
        _draftRepo = draftRepo; _branchRepo = branchRepo; _organizationRepo = organizationRepo;
        _productRepo = productRepo; _productUomRepo = productUomRepo; _unitOfWork = unitOfWork;
        _tenantContext = tenantContext; _currentUser = currentUser; _runtimeMode = runtimeMode;
        _clock = clock; _idempotency = idempotency; _auditLogger = auditLogger;
    }

    public async Task<Result<SalesOrderDto>> CreateDraftAsync(CreateSalesOrderRequest request, CancellationToken ct = default)
    {
        var errors = SalesOrderValidators.ValidateCreate(request);
        if (errors.Count > 0) return Failure(ErrorCode.VALIDATION_ERROR, ErrorMessages.ValidationError, errors);
        var guard = CheckContext(request.BranchId);
        if (guard is not null) return guard;
        Guid organizationId = _tenantContext.OrganizationId!.Value;
        Guid employeeId = _currentUser.EmployeeId!.Value;
        string key = request.IdempotencyKey!.Trim();
        var normalized = request with { IdempotencyKey = key };

        await _unitOfWork.BeginTransactionAsync(ct);
        try
        {
            var check = await CheckIdempotency(CreateScope, key, request.BranchId, normalized, ct);
            if (check is not null) return check;
            var branch = await _branchRepo.GetByIdAsync(organizationId, request.BranchId, ct);
            if (branch is null) return await RollbackFailureAsync(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
            if (!branch.IsActive) return await RollbackFailureAsync(ErrorCode.VALIDATION_ERROR, ErrorMessages.ValidationError,
                [new ApiErrorDetailDto("branch_id", "Branch must be active.")]);
            var organization = await _organizationRepo.GetByIdAsync(organizationId, ct);
            if (organization is null) return await RollbackFailureAsync(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);

            var catalog = await ResolveLines(organizationId, request.Lines, ct);
            if (catalog.Errors.Count > 0) return await RollbackFailureAsync(ErrorCode.VALIDATION_ERROR, ErrorMessages.ValidationError, catalog.Errors);

            DateTimeOffset now = _clock.UtcNow;
            string orderNo = $"POS-{now:yyyyMMddHHmmss}-{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}";
            var order = SalesOrder.CreateDraft(organizationId, request.BranchId, employeeId, orderNo,
                OrderChannel.POS, organization.BaseCurrency, key, now);
            order.ReplaceLines(BuildLines(order, request.Lines, catalog, now));
            await _draftRepo.AddAsync(order, ct);
            SalesOrderDto dto = Map(order, catalog.Products, catalog.Uoms);
            await _auditLogger.LogAsync("CREATE", "sales", "SALES_ORDER", order.SalesOrderId, null, dto, request.BranchId, ct: ct);
            await _idempotency.PersistResponseAsync(CreateScope, key, request.BranchId, normalized, dto, ct);
            await _unitOfWork.CommitTransactionAsync(ct);
            return Result<SalesOrderDto>.Success(dto);
        }
        catch (IntegrationDomainException exception) when (IsIdempotencyMismatch(exception))
        {
            return await RollbackFailureAsync(ErrorCode.IDEMPOTENCY_MISMATCH, ErrorMessages.IdempotencyMismatch);
        }
        catch
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            throw;
        }
    }

    public async Task<Result<SalesOrderDto>> ReplaceLinesAsync(Guid salesOrderId, ReplaceSalesOrderLinesRequest request, CancellationToken ct = default)
    {
        var errors = SalesOrderValidators.ValidateReplaceLines(request);
        if (errors.Count > 0) return Failure(ErrorCode.VALIDATION_ERROR, ErrorMessages.ValidationError, errors);
        var guard = CheckContext(null);
        if (guard is not null) return guard;
        if (salesOrderId == Guid.Empty) return Failure(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
        Guid organizationId = _tenantContext.OrganizationId!.Value;
        string key = request.IdempotencyKey!.Trim();
        var normalized = request with { IdempotencyKey = key };

        await _unitOfWork.BeginTransactionAsync(ct);
        try
        {
            var order = await _draftRepo.GetForUpdateWithLinesAsync(organizationId, salesOrderId, ct);
            if (order is null) return await RollbackFailureAsync(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
            if (!_currentUser.CanAccessBranch(order.BranchId)) return await RollbackFailureAsync(ErrorCode.FORBIDDEN_BRANCH, ErrorMessages.ForbiddenBranch);
            if (_runtimeMode.EnrolledBranchId.HasValue && _runtimeMode.EnrolledBranchId.Value != order.BranchId)
                return await RollbackFailureAsync(ErrorCode.FORBIDDEN_BRANCH, ErrorMessages.ForbiddenBranch);
            var idempotencyPayload = new { SalesOrderId = salesOrderId, Request = normalized };
            var check = await CheckIdempotency<object>(ReplaceLinesScope, key, order.BranchId, idempotencyPayload, ct);
            if (check is not null) return check;
            if (order.OrderStatus != SalesOrderStatus.DRAFT)
                return await RollbackFailureAsync(ErrorCode.INVALID_STATE_TRANSITION, ErrorMessages.InvalidStateTransition);

            var branch = await _branchRepo.GetByIdAsync(organizationId, order.BranchId, ct);
            if (branch is null) return await RollbackFailureAsync(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
            if (!branch.IsActive) return await RollbackFailureAsync(ErrorCode.VALIDATION_ERROR, ErrorMessages.ValidationError,
                [new ApiErrorDetailDto("branch_id", "Branch must be active.")]);

            var catalog = await ResolveLines(organizationId, request.Lines, ct);
            if (catalog.Errors.Count > 0) return await RollbackFailureAsync(ErrorCode.VALIDATION_ERROR, ErrorMessages.ValidationError, catalog.Errors);
            var (beforeProducts, beforeUoms) = await MergeRemovedLineDisplayMetadataAsync(organizationId, order, catalog.Products, catalog.Uoms, ct);
            var before = Map(order, beforeProducts, beforeUoms);
            DateTimeOffset now = _clock.UtcNow;
            var newLines = BuildLines(order, request.Lines, catalog, now);
            _draftRepo.RemoveLines(order.Lines.ToArray());
            order.ReplaceLines(newLines);
            SalesOrderDto dto = Map(order, catalog.Products, catalog.Uoms);
            await _auditLogger.LogAsync("UPDATE_LINES", "sales", "SALES_ORDER", order.SalesOrderId, before, dto, order.BranchId, ct: ct);
            await _idempotency.PersistResponseAsync(ReplaceLinesScope, key, order.BranchId, idempotencyPayload, dto, ct);
            await _unitOfWork.CommitTransactionAsync(ct);
            return Result<SalesOrderDto>.Success(dto);
        }
        catch (IntegrationDomainException exception) when (IsIdempotencyMismatch(exception))
        {
            return await RollbackFailureAsync(ErrorCode.IDEMPOTENCY_MISMATCH, ErrorMessages.IdempotencyMismatch);
        }
        catch
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            throw;
        }
    }

    public async Task<Result<SalesOrderDto>> CancelDraftAsync(Guid salesOrderId, CancelSalesOrderRequest request, CancellationToken ct = default)
    {
        var errors = SalesOrderValidators.ValidateCancel(request);
        if (errors.Count > 0) return Failure(ErrorCode.VALIDATION_ERROR, ErrorMessages.ValidationError, errors);
        var guard = CheckContext(null);
        if (guard is not null) return guard;
        if (salesOrderId == Guid.Empty) return Failure(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);

        Guid organizationId = _tenantContext.OrganizationId!.Value;
        string key = request.IdempotencyKey!.Trim();
        var normalized = request with { IdempotencyKey = key };
        await _unitOfWork.BeginTransactionAsync(ct);
        try
        {
            var order = await _draftRepo.GetForUpdateWithLinesAsync(organizationId, salesOrderId, ct);
            if (order is null) return await RollbackFailureAsync(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
            if (!_currentUser.CanAccessBranch(order.BranchId))
                return await RollbackFailureAsync(ErrorCode.FORBIDDEN_BRANCH, ErrorMessages.ForbiddenBranch);
            if (_runtimeMode.EnrolledBranchId.HasValue && _runtimeMode.EnrolledBranchId.Value != order.BranchId)
                return await RollbackFailureAsync(ErrorCode.FORBIDDEN_BRANCH, ErrorMessages.ForbiddenBranch);

            var cancelIdempotencyPayload = new { SalesOrderId = salesOrderId, Request = normalized };
            var check = await CheckIdempotency<object>(CancelScope, key, order.BranchId, cancelIdempotencyPayload, ct);
            if (check is not null) return check;
            if (order.OrderStatus != SalesOrderStatus.DRAFT)
                return await RollbackFailureAsync(ErrorCode.INVALID_STATE_TRANSITION, ErrorMessages.InvalidStateTransition);

            var displayData = await LoadDisplayDataAsync(organizationId, order, ct);
            var before = Map(order, displayData.Products, displayData.Uoms, displayData.EmployeeNames);
            order.Cancel();
            var after = Map(order, displayData.Products, displayData.Uoms, displayData.EmployeeNames);
            await _auditLogger.LogAsync("CANCEL", "sales", "SALES_ORDER", order.SalesOrderId,
                before, new { order = after, reason = request.Reason }, order.BranchId, ct: ct);
            await _idempotency.PersistResponseAsync(CancelScope, key, order.BranchId, cancelIdempotencyPayload, after, ct);
            await _unitOfWork.CommitTransactionAsync(ct);
            return Result<SalesOrderDto>.Success(after);
        }
        catch (IntegrationDomainException exception) when (IsIdempotencyMismatch(exception))
        {
            return await RollbackFailureAsync(ErrorCode.IDEMPOTENCY_MISMATCH, ErrorMessages.IdempotencyMismatch);
        }
        catch
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            throw;
        }
    }

    public async Task<Result<PagedResult<SalesOrderSummaryDto>>> GetOrdersAsync(SalesOrderQueryFilter filter, CancellationToken ct = default)
    {
        var paginationErrors = SalesOrderValidators.ValidatePagination(filter.Page, filter.PageSize);
        var dateErrors = SalesOrderValidators.ValidateDateRange(filter.FromDate, filter.ToDate);
        var errors = paginationErrors.Concat(dateErrors).ToArray();
        if (errors.Length > 0)
            return Result<PagedResult<SalesOrderSummaryDto>>.Failure(ErrorCode.VALIDATION_ERROR, ErrorMessages.ValidationError, errors);

        var guard = CheckReadContext();
        if (guard is not null) return Result<PagedResult<SalesOrderSummaryDto>>.Failure(guard.ErrorCode!.Value, guard.ErrorMessage!, guard.ErrorDetails);
        if (filter.BranchId.HasValue && !_currentUser.CanAccessBranch(filter.BranchId.Value))
            return Result<PagedResult<SalesOrderSummaryDto>>.Failure(ErrorCode.FORBIDDEN_BRANCH, ErrorMessages.ForbiddenBranch);

        Guid organizationId = _tenantContext.OrganizationId!.Value;
        IReadOnlyCollection<Guid>? allowedBranchIds = _currentUser.GetAllowedOperationalBranchIds();
        await _unitOfWork.BeginTransactionAsync(ct);
        try
        {
            var result = await _draftRepo.GetPagedAsync(organizationId, allowedBranchIds, filter, ct);
            return Result<PagedResult<SalesOrderSummaryDto>>.Success(result);
        }
        finally
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
        }
    }

    public async Task<Result<SalesOrderDto>> GetOrderByIdAsync(Guid salesOrderId, CancellationToken ct = default)
    {
        var guard = CheckReadContext();
        if (guard is not null) return guard;
        if (salesOrderId == Guid.Empty) return Failure(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
        Guid organizationId = _tenantContext.OrganizationId!.Value;
        await _unitOfWork.BeginTransactionAsync(ct);
        try
        {
            var dto = await _draftRepo.GetDetailByIdAsync(organizationId, salesOrderId, ct);
            if (dto is null) return Failure(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
            if (!_currentUser.CanAccessBranch(dto.BranchId))
                return Failure(ErrorCode.FORBIDDEN_BRANCH, ErrorMessages.ForbiddenBranch);
            return Result<SalesOrderDto>.Success(dto);
        }
        finally
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
        }
    }

    private Result<SalesOrderDto>? CheckReadContext()
    {
        if (!_currentUser.IsAuthenticated || !_tenantContext.IsTenantBound
            || !_tenantContext.OrganizationId.HasValue || _tenantContext.OrganizationId == Guid.Empty)
            return Failure(ErrorCode.UNAUTHORIZED, ErrorMessages.Unauthorized);
        if (_currentUser.Role != UserRole.Admin.ToString()
            && _currentUser.Role != UserRole.Pharmacist.ToString()
            && _currentUser.Role != UserRole.Cashier.ToString())
            return Failure(ErrorCode.FORBIDDEN, ErrorMessages.Forbidden);
        return null;
    }

    private Result<SalesOrderDto>? CheckContext(Guid? branchId)
    {
        if (_runtimeMode.CurrentMode != ErpRuntimeMode.BranchLocal) return Failure(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
        if (!_currentUser.IsAuthenticated || !_tenantContext.IsTenantBound
            || !_tenantContext.OrganizationId.HasValue || _tenantContext.OrganizationId == Guid.Empty
            || !_currentUser.EmployeeId.HasValue || _currentUser.EmployeeId == Guid.Empty)
            return Failure(ErrorCode.UNAUTHORIZED, ErrorMessages.Unauthorized);
        if (_currentUser.Role != UserRole.Cashier.ToString()
            && _currentUser.Role != UserRole.Pharmacist.ToString()
            && _currentUser.Role != UserRole.Admin.ToString())
            return Failure(ErrorCode.FORBIDDEN, ErrorMessages.Forbidden);
        if (branchId.HasValue && !_currentUser.CanAccessBranch(branchId.Value))
            return Failure(ErrorCode.FORBIDDEN_BRANCH, ErrorMessages.ForbiddenBranch);
        if (_runtimeMode.EnrolledBranchId.HasValue && branchId.HasValue && _runtimeMode.EnrolledBranchId != branchId)
            return Failure(ErrorCode.FORBIDDEN_BRANCH, ErrorMessages.ForbiddenBranch);
        return null;
    }

    private async Task<Result<SalesOrderDto>?> CheckIdempotency<T>(string scope, string key, Guid branchId, T payload, CancellationToken ct)
    {
        var result = await _idempotency.CheckAsync<T, SalesOrderDto>(scope, key, branchId, payload, ct);
        if (result.IsReplay && result.ReplayedResponse is not null)
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            return Result<SalesOrderDto>.Success(result.ReplayedResponse);
        }
        return null;
    }

    private async Task<(Dictionary<Guid, Product> Products, Dictionary<Guid, ProductUom> Uoms, IReadOnlyList<ApiErrorDetailDto> Errors)> ResolveLines(Guid organizationId, IReadOnlyList<SalesOrderLineRequest> lines, CancellationToken ct)
    {
        Guid[] productIds = lines.Select(x => x.ProductId).Distinct().ToArray();
        Guid[] uomIds = lines.Select(x => x.ProductUomId).Distinct().ToArray();
        var products = (await _productRepo.GetByIdsAsync(organizationId, productIds, ct)).ToDictionary(x => x.ProductId);
        var uoms = (await _productUomRepo.GetByIdsAsync(organizationId, uomIds, ct)).ToDictionary(x => x.ProductUomId);
        var errors = new List<ApiErrorDetailDto>();
        for (int i = 0; i < lines.Count; i++)
        {
            var line = lines[i]; string prefix = $"lines[{i}]";
            if (!products.TryGetValue(line.ProductId, out var product)) errors.Add(new($"{prefix}.product_id", "Product was not found."));
            else if (!product.IsActive) errors.Add(new($"{prefix}.product_id", "Product must be active."));
            if (!uoms.TryGetValue(line.ProductUomId, out var uom)) errors.Add(new($"{prefix}.product_uom_id", "Product UOM was not found."));
            else if (!products.TryGetValue(line.ProductId, out var validProduct) || uom.ProductId != validProduct.ProductId || !uom.IsActive || !uom.IsSellable || !uom.SaleUnitPrice.HasValue || uom.SaleUnitPrice.Value < 0m)
                errors.Add(new($"{prefix}.product_uom_id", "Product UOM must belong to the active product and be active, sellable, and have a non-negative sale price."));
        }
        return (products, uoms, errors);
    }

    private static List<SalesOrderLine> BuildLines(SalesOrder order, IReadOnlyList<SalesOrderLineRequest> requests,
        (Dictionary<Guid, Product> Products, Dictionary<Guid, ProductUom> Uoms, IReadOnlyList<ApiErrorDetailDto> Errors) catalog, DateTimeOffset now) =>
        requests.Select(line =>
        {
            var uom = catalog.Uoms[line.ProductUomId];
            var product = catalog.Products[line.ProductId];
            return SalesOrderLine.Create(order.OrganizationId, order.SalesOrderId, line.ProductId, line.ProductUomId,
                line.EnteredQty, uom.ConversionToBase, uom.SaleUnitPrice!.Value, 0m, product.TaxRate, now);
        }).ToList();

    private async Task<(IReadOnlyDictionary<Guid, Product> Products, IReadOnlyDictionary<Guid, ProductUom> Uoms)> MergeRemovedLineDisplayMetadataAsync(
        Guid organizationId,
        SalesOrder existingOrder,
        Dictionary<Guid, Product> newProducts,
        Dictionary<Guid, ProductUom> newUoms,
        CancellationToken ct)
    {
        Guid[] missingProductIds = existingOrder.Lines
            .Select(line => line.ProductId)
            .Where(id => !newProducts.ContainsKey(id))
            .Distinct()
            .ToArray();

        Guid[] missingUomIds = existingOrder.Lines
            .Select(line => line.ProductUomId)
            .Where(id => !newUoms.ContainsKey(id))
            .Distinct()
            .ToArray();

        if (missingProductIds.Length == 0 && missingUomIds.Length == 0)
        {
            return (newProducts, newUoms);
        }

        var mergedProducts = new Dictionary<Guid, Product>(newProducts);
        if (missingProductIds.Length > 0)
        {
            foreach (var product in await _productRepo.GetByIdsAsync(organizationId, missingProductIds, ct))
            {
                mergedProducts[product.ProductId] = product;
            }
        }

        var mergedUoms = new Dictionary<Guid, ProductUom>(newUoms);
        if (missingUomIds.Length > 0)
        {
            foreach (var uom in await _productUomRepo.GetByIdsAsync(organizationId, missingUomIds, ct))
            {
                mergedUoms[uom.ProductUomId] = uom;
            }
        }

        return (mergedProducts, mergedUoms);
    }

    private async Task<(Dictionary<Guid, Product> Products, Dictionary<Guid, ProductUom> Uoms, IReadOnlyDictionary<Guid, string> EmployeeNames)> LoadDisplayDataAsync(
        Guid organizationId,
        SalesOrder order,
        CancellationToken ct)
    {
        Guid[] productIds = order.Lines.Select(line => line.ProductId).Distinct().ToArray();
        Guid[] productUomIds = order.Lines.Select(line => line.ProductUomId).Distinct().ToArray();
        Guid[] employeeIds = [order.CreatedByEmployeeId];
        var products = (await _productRepo.GetByIdsAsync(organizationId, productIds, ct)).ToDictionary(product => product.ProductId);
        var uoms = (await _productUomRepo.GetByIdsAsync(organizationId, productUomIds, ct)).ToDictionary(uom => uom.ProductUomId);
        var employeeNames = await _draftRepo.GetEmployeeNamesByIdsAsync(organizationId, employeeIds, ct);
        return (products, uoms, employeeNames);
    }

    private static SalesOrderDto Map(
        SalesOrder order,
        IReadOnlyDictionary<Guid, Product> products,
        IReadOnlyDictionary<Guid, ProductUom> uoms,
        IReadOnlyDictionary<Guid, string>? employeeNames = null)
    {
        var lines = order.Lines.Select(line => new SalesOrderLineDto(line.OrderLineId, line.ProductId,
            products.GetValueOrDefault(line.ProductId)?.Sku, products.GetValueOrDefault(line.ProductId)?.Name,
            line.ProductUomId, uoms.GetValueOrDefault(line.ProductUomId)?.UomCode, line.EnteredQty,
            line.ConversionSnapshot, line.QuantityBase, line.UnitPriceSnapshot, line.DiscountAmount,
            line.TaxRateSnapshot, line.TaxAmountSnapshot, line.LineTotal)).ToArray();
        return new(order.SalesOrderId, order.OrganizationId, order.BranchId, order.CreatedByEmployeeId,
            employeeNames?.GetValueOrDefault(order.CreatedByEmployeeId),
            order.OrderNo, order.Channel, order.OrderStatus, order.CurrencyCode,
            lines.Sum(line => Math.Round(line.EnteredQty * line.UnitPriceSnapshot - line.DiscountAmount, 2, MidpointRounding.AwayFromZero)), lines.Sum(line => line.DiscountAmount),
            lines.Sum(line => line.TaxAmountSnapshot), lines.Sum(line => line.LineTotal), order.IdempotencyKey,
            order.CreatedAt, order.CompletedAt, lines);
    }

    private async Task<Result<SalesOrderDto>> RollbackFailureAsync(ErrorCode code, string message, IReadOnlyList<ApiErrorDetailDto>? errors = null)
    {
        await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
        return Failure(code, message, errors);
    }

    private static Result<SalesOrderDto> Failure(ErrorCode code, string message, IReadOnlyList<ApiErrorDetailDto>? errors = null) => Result<SalesOrderDto>.Failure(code, message, errors);
    private static bool IsIdempotencyMismatch(Exception exception) => exception.Message.Contains("IDEMPOTENCY_MISMATCH", StringComparison.OrdinalIgnoreCase);
}

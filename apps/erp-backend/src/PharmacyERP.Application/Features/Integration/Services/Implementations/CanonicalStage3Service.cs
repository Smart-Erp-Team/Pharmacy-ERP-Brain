using System.Reflection;
using PharmacyERP.Application.Common.Extensions;
using PharmacyERP.Application.Features.Purchasing.Validators;

namespace PharmacyERP.Application.Features.Integration.Services.Implementations;

/// <summary>
/// Cloud-only Stage 3 Canonical Integration service for <c>/canonical/suppliers</c>,
/// <c>/canonical/purchase-orders</c>, and <c>POST /canonical/purchase-orders/drafts</c>,
/// enforcing strict RBAC, branch isolation, <see cref="CanonicalOutboxCursor"/> compatibility,
/// idempotency, server-authoritative totals/landed cost allocation, and <c>AI_ASSISTED</c> draft-only governance.
/// </summary>
public sealed class CanonicalStage3Service : ICanonicalStage3Service
{
    private const string DraftPoIdempotencyScope = "canonical.purchase-orders.drafts";
    private const string DraftPoAuditAction = "CANONICAL_PO_DRAFT_CREATED";
    private const string DraftPoOutboxEventType = "purchasing.po.created";
    private const string CanonicalSupplierSchema = "canonical.Supplier";
    private const string CanonicalPurchaseOrderSchema = "canonical.PurchaseOrder";
    private const string CanonicalSchemaVersion = "1.0";
    private const int DefaultLotTrackedMinRemainingShelfDays = 90;
    private const int DefaultLimit = 100;
    private const int MaxLimit = 1000;

    private readonly ICanonicalStage3Repository _canonicalStage3Repository;
    private readonly IBranchRepository _branchRepository;
    private readonly IOrganizationRepository _organizationRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUser _currentUser;
    private readonly IRuntimeModeProvider _runtimeModeProvider;
    private readonly IDateTimeProvider _dateTimeProvider;
    private readonly IIdempotencyService _idempotencyService;
    private readonly IAuditLogger _auditLogger;
    private readonly IOutboxService _outboxService;

    public CanonicalStage3Service(
        ICanonicalStage3Repository canonicalStage3Repository,
        IBranchRepository branchRepository,
        IOrganizationRepository organizationRepository,
        IUnitOfWork unitOfWork,
        ITenantContext tenantContext,
        ICurrentUser currentUser,
        IRuntimeModeProvider runtimeModeProvider,
        IDateTimeProvider dateTimeProvider,
        IIdempotencyService idempotencyService,
        IAuditLogger auditLogger,
        IOutboxService outboxService)
    {
        _canonicalStage3Repository = canonicalStage3Repository ?? throw new ArgumentNullException(nameof(canonicalStage3Repository));
        _branchRepository = branchRepository ?? throw new ArgumentNullException(nameof(branchRepository));
        _organizationRepository = organizationRepository ?? throw new ArgumentNullException(nameof(organizationRepository));
        _unitOfWork = unitOfWork ?? throw new ArgumentNullException(nameof(unitOfWork));
        _tenantContext = tenantContext ?? throw new ArgumentNullException(nameof(tenantContext));
        _currentUser = currentUser ?? throw new ArgumentNullException(nameof(currentUser));
        _runtimeModeProvider = runtimeModeProvider ?? throw new ArgumentNullException(nameof(runtimeModeProvider));
        _dateTimeProvider = dateTimeProvider ?? throw new ArgumentNullException(nameof(dateTimeProvider));
        _idempotencyService = idempotencyService ?? throw new ArgumentNullException(nameof(idempotencyService));
        _auditLogger = auditLogger ?? throw new ArgumentNullException(nameof(auditLogger));
        _outboxService = outboxService ?? throw new ArgumentNullException(nameof(outboxService));
    }

    /// <inheritdoc />
    public async Task<Result<PagedResult<CanonicalSupplierDto>>> GetCanonicalSuppliersAsync(
        Guid? organizationId,
        DateTimeOffset? updatedSince,
        string? cursor,
        int limit = DefaultLimit,
        CancellationToken ct = default)
    {
        var readGuard = CheckReadContext<PagedResult<CanonicalSupplierDto>>(organizationId);
        if (readGuard is not null)
        {
            return readGuard;
        }

        if (!TryDecodeFeedCursor(cursor, out var decodedCursor, out var cursorErrors))
        {
            return Result<PagedResult<CanonicalSupplierDto>>.Failure(
                ErrorCode.VALIDATION_ERROR,
                ErrorMessages.ValidationError,
                cursorErrors);
        }

        Guid tenantOrganizationId = _tenantContext.OrganizationId!.Value;
        int resolvedLimit = ClampLimit(limit);

        bool ownsTransaction = !_unitOfWork.HasActiveTransaction;
        if (ownsTransaction)
        {
            await _unitOfWork.BeginTransactionAsync(ct);
        }

        try
        {
            var page = await _canonicalStage3Repository.GetCanonicalSuppliersPageAsync(
                tenantOrganizationId,
                updatedSince,
                decodedCursor,
                resolvedLimit,
                ct);

            return Result<PagedResult<CanonicalSupplierDto>>.Success(page);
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
    public async Task<Result<PagedResult<CanonicalPurchaseOrderDto>>> GetCanonicalPurchaseOrdersAsync(
        Guid? organizationId,
        Guid? branchId,
        PurchaseOrderStatus? status,
        DateTimeOffset? updatedSince,
        string? cursor,
        int limit = DefaultLimit,
        CancellationToken ct = default)
    {
        var readGuard = CheckReadContext<PagedResult<CanonicalPurchaseOrderDto>>(organizationId);
        if (readGuard is not null)
        {
            return readGuard;
        }

        var validationErrors = new List<ApiErrorDetailDto>();

        if (branchId == Guid.Empty)
        {
            validationErrors.Add(new ApiErrorDetailDto("branch_id", ErrorMessages.InvalidBranchId));
        }

        if (status.HasValue && !Enum.IsDefined(status.Value))
        {
            validationErrors.Add(new ApiErrorDetailDto("status", "Status must be a valid PurchaseOrderStatus value."));
        }

        CanonicalOutboxCursor? decodedCursor = null;
        if (!TryDecodeFeedCursor(cursor, out decodedCursor, out var cursorErrors))
        {
            validationErrors.AddRange(cursorErrors);
        }

        if (validationErrors.Count > 0)
        {
            return Result<PagedResult<CanonicalPurchaseOrderDto>>.Failure(
                ErrorCode.VALIDATION_ERROR,
                ErrorMessages.ValidationError,
                validationErrors);
        }

        Guid tenantOrganizationId = _tenantContext.OrganizationId!.Value;
        int resolvedLimit = ClampLimit(limit);

        bool ownsTransaction = !_unitOfWork.HasActiveTransaction;
        if (ownsTransaction)
        {
            await _unitOfWork.BeginTransactionAsync(ct);
        }

        try
        {
            if (branchId.HasValue)
            {
                var branch = await _branchRepository.GetByIdReadOnlyAsync(tenantOrganizationId, branchId.Value, ct);
                if (branch is null)
                {
                    return Result<PagedResult<CanonicalPurchaseOrderDto>>.Failure(
                        ErrorCode.NOT_FOUND,
                        ErrorMessages.NotFound);
                }

                if (!_currentUser.CanAccessBranch(branchId.Value))
                {
                    return Result<PagedResult<CanonicalPurchaseOrderDto>>.Failure(
                        ErrorCode.FORBIDDEN_BRANCH,
                        ErrorMessages.ForbiddenBranch);
                }
            }

            IReadOnlyCollection<Guid>? allowedBranchIds = _currentUser.GetAllowedCanonicalBranchIds();

            var page = await _canonicalStage3Repository.GetCanonicalPurchaseOrdersPageAsync(
                tenantOrganizationId,
                branchId,
                status,
                allowedBranchIds,
                updatedSince,
                decodedCursor,
                resolvedLimit,
                ct);

            return Result<PagedResult<CanonicalPurchaseOrderDto>>.Success(page);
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
    public async Task<Result<CanonicalDraftPurchaseOrderResponse>> CreateCanonicalDraftPurchaseOrderAsync(
        CanonicalDraftPurchaseOrderRequest request,
        CancellationToken ct = default)
    {
        if (_runtimeModeProvider.CurrentMode != ErpRuntimeMode.Cloud)
        {
            return Result<CanonicalDraftPurchaseOrderResponse>.Failure(
                ErrorCode.NOT_FOUND,
                ErrorMessages.CloudOnlyOperationUnavailable);
        }

        if (!_currentUser.IsAuthenticated
            || !_tenantContext.IsTenantBound
            || !_tenantContext.OrganizationId.HasValue
            || _tenantContext.OrganizationId.Value == Guid.Empty)
        {
            return Result<CanonicalDraftPurchaseOrderResponse>.Failure(
                ErrorCode.UNAUTHORIZED,
                ErrorMessages.Unauthorized);
        }

        // Defense-in-depth RBAC before checking EmployeeId/UserId so CanonicalReader service tokens
        // (which intentionally omit employee_id/sub claims) receive 403 FORBIDDEN rather than 401.
        if (!IsDraftWriteRole(_currentUser.Role))
        {
            return Result<CanonicalDraftPurchaseOrderResponse>.Failure(
                ErrorCode.FORBIDDEN,
                ErrorMessages.Forbidden);
        }

        if (!_currentUser.UserId.HasValue
            || _currentUser.UserId.Value == Guid.Empty
            || !_currentUser.EmployeeId.HasValue
            || _currentUser.EmployeeId.Value == Guid.Empty)
        {
            return Result<CanonicalDraftPurchaseOrderResponse>.Failure(
                ErrorCode.UNAUTHORIZED,
                ErrorMessages.Unauthorized);
        }

        var validationErrors = SupplierPaymentAndCanonicalPurchasingValidators.ValidateCanonicalDraftPurchaseOrder(request);
        if (validationErrors.Count > 0)
        {
            return Result<CanonicalDraftPurchaseOrderResponse>.Failure(
                ErrorCode.VALIDATION_ERROR,
                ErrorMessages.ValidationError,
                validationErrors);
        }

        if (!TryResolveTargetBranchId(request.BranchId, out Guid targetBranchId, out var branchFailure))
        {
            return branchFailure!;
        }

        Guid organizationId = _tenantContext.OrganizationId.Value;
        Guid employeeId = _currentUser.EmployeeId.Value;
        string trimmedIdempotencyKey = request.IdempotencyKey!.Trim();
        string trimmedSourcePromptId = request.SourcePromptId.Trim();
        decimal normalizedAdditionalCosts = Math.Round(request.AdditionalCosts, 2, MidpointRounding.AwayFromZero);

        var idempotencyPayload = new
        {
            request.RequestId,
            SourcePromptId = trimmedSourcePromptId,
            request.SupplierId,
            BranchId = targetBranchId,
            request.ExpectedOn,
            AdditionalCosts = normalizedAdditionalCosts,
            Lines = request.Lines.Select(line => new
            {
                line.ProductId,
                line.ProductUomId,
                line.Quantity,
                line.UnitCostEntered,
                DiscountAmount = Math.Round(line.DiscountAmount, 2, MidpointRounding.AwayFromZero),
                line.MinRemainingShelfDays
            }).ToArray()
        };

        await _unitOfWork.BeginTransactionAsync(ct);
        try
        {
            try
            {
                var idempotencyCheck = await _idempotencyService.CheckAsync<object, CanonicalDraftPurchaseOrderResponse>(
                    DraftPoIdempotencyScope,
                    trimmedIdempotencyKey,
                    targetBranchId,
                    idempotencyPayload,
                    ct);

                if (idempotencyCheck.IsReplay && idempotencyCheck.ReplayedResponse is not null)
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return Result<CanonicalDraftPurchaseOrderResponse>.Success(idempotencyCheck.ReplayedResponse);
                }
            }
            catch (IntegrationDomainException exception) when (string.Equals(
                exception.Message,
                "IDEMPOTENCY_MISMATCH",
                StringComparison.OrdinalIgnoreCase))
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                return Result<CanonicalDraftPurchaseOrderResponse>.Failure(
                    ErrorCode.IDEMPOTENCY_MISMATCH,
                    ErrorMessages.IdempotencyMismatch);
            }

            var organization = await _organizationRepository.GetByIdAsync(organizationId, ct);
            if (organization is null)
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                return Result<CanonicalDraftPurchaseOrderResponse>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
            }

            var branch = await _branchRepository.GetByIdReadOnlyAsync(organizationId, targetBranchId, ct);
            if (branch is null)
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                return Result<CanonicalDraftPurchaseOrderResponse>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
            }

            if (!branch.IsActive)
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                return Result<CanonicalDraftPurchaseOrderResponse>.Failure(
                    ErrorCode.VALIDATION_ERROR,
                    ErrorMessages.ValidationError,
                    [new ApiErrorDetailDto("branch_id", "Target branch is inactive.")]);
            }

            var supplier = await _canonicalStage3Repository.GetSupplierForDraftAsync(organizationId, request.SupplierId, ct);
            if (supplier is null)
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                return Result<CanonicalDraftPurchaseOrderResponse>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
            }

            if (!supplier.IsActive)
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                return Result<CanonicalDraftPurchaseOrderResponse>.Failure(
                    ErrorCode.VALIDATION_ERROR,
                    ErrorMessages.ValidationError,
                    [new ApiErrorDetailDto("supplier_id", "Target supplier is inactive.")]);
            }

            Guid[] distinctProductIds = request.Lines.Select(line => line.ProductId).Distinct().ToArray();
            var productsById = await _canonicalStage3Repository.GetProductsWithUomsForDraftAsync(
                organizationId,
                distinctProductIds,
                ct);
            var supplierProductsByProductId = await _canonicalStage3Repository.GetSupplierProductsForDraftAsync(
                organizationId,
                request.SupplierId,
                distinctProductIds,
                ct);

            Guid purchaseOrderId = Guid.NewGuid();
            if (!TryBuildDraftLines(
                organizationId,
                purchaseOrderId,
                request.Lines,
                productsById,
                supplierProductsByProductId,
                out List<PurchaseOrderLine> poLines,
                out List<ApiErrorDetailDto> lineErrors))
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                return Result<CanonicalDraftPurchaseOrderResponse>.Failure(
                    ErrorCode.VALIDATION_ERROR,
                    ErrorMessages.ValidationError,
                    lineErrors);
            }

            DateTimeOffset now = _dateTimeProvider.UtcNow;
            DateOnly businessDate = _dateTimeProvider.GetOrganizationBusinessDate(organization.TimeZoneId);
            string poNo = await _canonicalStage3Repository.GenerateNextPoNoAsync(organizationId, businessDate, ct);

            // Strictly DRAFT + AI_ASSISTED; Brain can never approve, order, receive, pay, or transmit POs.
            var purchaseOrder = PurchaseOrder.CreateDraft(
                organizationId: organizationId,
                supplierId: request.SupplierId,
                branchId: targetBranchId,
                createdByEmployeeId: employeeId,
                poNo: poNo,
                currencyCode: organization.BaseCurrency,
                additionalCosts: normalizedAdditionalCosts,
                idempotencyKey: trimmedIdempotencyKey,
                lines: poLines,
                expectedOn: request.ExpectedOn,
                createdByType: PurchaseOrderCreatedByType.AI_ASSISTED,
                createdAt: now,
                purchaseOrderId: purchaseOrderId);

            await _canonicalStage3Repository.AddDraftPurchaseOrderAsync(purchaseOrder, ct);

            try
            {
                await _unitOfWork.SaveChangesAsync(ct);
            }
            catch (Exception exception) when (IsUniqueConstraintViolation(exception))
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                return Result<CanonicalDraftPurchaseOrderResponse>.Failure(
                    ErrorCode.CONFLICT,
                    ErrorMessages.Conflict);
            }

            var canonicalPoDto = MapToCanonicalPurchaseOrderDto(purchaseOrder);
            var afterAuditSnapshot = new
            {
                purchaseOrder.PurchaseOrderId,
                purchaseOrder.OrganizationId,
                purchaseOrder.SupplierId,
                purchaseOrder.BranchId,
                purchaseOrder.CreatedByEmployeeId,
                purchaseOrder.PoNo,
                purchaseOrder.Status,
                purchaseOrder.ExpectedOn,
                purchaseOrder.CurrencyCode,
                purchaseOrder.Subtotal,
                purchaseOrder.TaxTotal,
                purchaseOrder.AdditionalCosts,
                purchaseOrder.TotalAmount,
                purchaseOrder.PaidAmount,
                purchaseOrder.PaymentStatus,
                purchaseOrder.CreatedByType,
                RequestId = request.RequestId,
                SourcePromptId = trimmedSourcePromptId,
                Lines = purchaseOrder.Lines
                    .OrderBy(line => line.PoLineId)
                    .Select(line => new
                    {
                        line.PoLineId,
                        line.ProductId,
                        line.ProductUomId,
                        line.EnteredOrderedQty,
                        line.ConversionSnapshot,
                        line.OrderedQtyBase,
                        line.UnitCostEntered,
                        line.UnitCostBase,
                        line.DiscountAmount,
                        line.TaxRateSnapshot,
                        line.TaxAmount,
                        line.LineTotal,
                        line.AllocatedAdditionalCost,
                        line.MinRemainingShelfDays
                    })
                    .ToArray()
            };

            await _auditLogger.LogAsync(
                action: DraftPoAuditAction,
                entitySchema: "purchasing",
                entityName: "PURCHASE_ORDER",
                entityId: purchaseOrder.PurchaseOrderId,
                beforeData: null,
                afterData: afterAuditSnapshot,
                branchId: purchaseOrder.BranchId,
                actorTypeOverride: AuditActorType.AI_ASSISTED,
                sourcePromptId: trimmedSourcePromptId,
                ct: ct);

            var outboxPayload = new
            {
                purchaseOrder.PurchaseOrderId,
                purchaseOrder.OrganizationId,
                purchaseOrder.SupplierId,
                purchaseOrder.BranchId,
                purchaseOrder.CreatedByEmployeeId,
                purchaseOrder.PoNo,
                purchaseOrder.Status,
                purchaseOrder.ExpectedOn,
                purchaseOrder.CurrencyCode,
                purchaseOrder.Subtotal,
                purchaseOrder.TaxTotal,
                purchaseOrder.AdditionalCosts,
                purchaseOrder.TotalAmount,
                purchaseOrder.PaidAmount,
                purchaseOrder.PaymentStatus,
                purchaseOrder.CreatedByType,
                purchaseOrder.IdempotencyKey,
                purchaseOrder.RowVersion,
                purchaseOrder.CreatedAt,
                purchaseOrder.UpdatedAt,
                Lines = purchaseOrder.Lines
                    .OrderBy(line => line.PoLineId)
                    .Select(line => new
                    {
                        line.PoLineId,
                        line.OrganizationId,
                        line.PurchaseOrderId,
                        line.ProductId,
                        line.ProductUomId,
                        line.EnteredOrderedQty,
                        line.ConversionSnapshot,
                        line.OrderedQtyBase,
                        line.ReceivedQtyBase,
                        line.RejectedQtyBase,
                        line.CancelledQtyBase,
                        line.UnitCostEntered,
                        line.UnitCostBase,
                        line.DiscountAmount,
                        line.TaxRateSnapshot,
                        line.TaxAmount,
                        line.LineTotal,
                        line.AllocatedAdditionalCost,
                        line.MinRemainingShelfDays
                    })
                    .ToArray()
            };

            await _outboxService.EnqueueAsync(
                eventType: DraftPoOutboxEventType,
                branchId: purchaseOrder.BranchId,
                payload: outboxPayload,
                schemaVersion: CanonicalSchemaVersion,
                ct: ct);

            var response = new CanonicalDraftPurchaseOrderResponse(
                WriteResult: new CanonicalWriteResultDto(
                    RequestId: request.RequestId,
                    Status: CanonicalWriteStatuses.Succeeded,
                    TargetEntityId: purchaseOrder.PurchaseOrderId,
                    EntityType: "PURCHASE_ORDER",
                    ExecutedAt: now),
                PurchaseOrder: canonicalPoDto);

            await _idempotencyService.PersistResponseAsync<object, CanonicalDraftPurchaseOrderResponse>(
                DraftPoIdempotencyScope,
                trimmedIdempotencyKey,
                targetBranchId,
                idempotencyPayload,
                response,
                ct);

            await _unitOfWork.CommitTransactionAsync(ct);
            return Result<CanonicalDraftPurchaseOrderResponse>.Success(response);
        }
        catch (Exception)
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            throw;
        }
    }

    // -------------------------------------------------------------------------
    // Helpers
    // -------------------------------------------------------------------------

    private Result<T>? CheckReadContext<T>(Guid? requestedOrganizationId)
    {
        if (_runtimeModeProvider.CurrentMode != ErpRuntimeMode.Cloud)
        {
            return Result<T>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.CloudOnlyOperationUnavailable);
        }

        if (!_tenantContext.IsTenantBound
            || !_tenantContext.OrganizationId.HasValue
            || _tenantContext.OrganizationId.Value == Guid.Empty)
        {
            return Result<T>.Failure(ErrorCode.UNAUTHORIZED, ErrorMessages.Unauthorized);
        }

        if (!IsReadRole(_currentUser.Role))
        {
            return Result<T>.Failure(ErrorCode.FORBIDDEN, ErrorMessages.Forbidden);
        }

        Guid tenantOrganizationId = _tenantContext.OrganizationId.Value;

        // Never trust client-supplied organization_id if it differs from the authenticated tenant context.
        if (requestedOrganizationId.HasValue
            && requestedOrganizationId.Value != Guid.Empty
            && requestedOrganizationId.Value != tenantOrganizationId)
        {
            return Result<T>.Failure(ErrorCode.FORBIDDEN, ErrorMessages.Forbidden);
        }

        return null;
    }

    private bool TryResolveTargetBranchId(
        Guid? requestedBranchId,
        out Guid targetBranchId,
        out Result<CanonicalDraftPurchaseOrderResponse>? failure)
    {
        if (requestedBranchId.HasValue)
        {
            targetBranchId = requestedBranchId.Value;
            if (!_currentUser.CanAccessBranch(targetBranchId))
            {
                failure = Result<CanonicalDraftPurchaseOrderResponse>.Failure(
                    ErrorCode.FORBIDDEN_BRANCH,
                    ErrorMessages.ForbiddenBranch);
                return false;
            }

            failure = null;
            return true;
        }

        bool isAllBranchScope = string.Equals(_currentUser.BranchScope, "ALL", StringComparison.OrdinalIgnoreCase);
        if (isAllBranchScope || _currentUser.AuthorizedBranchIds.Count != 1)
        {
            targetBranchId = Guid.Empty;
            failure = Result<CanonicalDraftPurchaseOrderResponse>.Failure(
                ErrorCode.VALIDATION_ERROR,
                ErrorMessages.ValidationError,
                [new ApiErrorDetailDto(
                    "branch_id",
                    "BranchId is required when the caller has ALL or multiple authorized branches.")]);
            return false;
        }

        targetBranchId = _currentUser.AuthorizedBranchIds.Single();
        if (targetBranchId == Guid.Empty)
        {
            failure = Result<CanonicalDraftPurchaseOrderResponse>.Failure(
                ErrorCode.VALIDATION_ERROR,
                ErrorMessages.ValidationError,
                [new ApiErrorDetailDto("branch_id", ErrorMessages.InvalidBranchId)]);
            return false;
        }

        if (!_currentUser.CanAccessBranch(targetBranchId))
        {
            failure = Result<CanonicalDraftPurchaseOrderResponse>.Failure(
                ErrorCode.FORBIDDEN_BRANCH,
                ErrorMessages.ForbiddenBranch);
            return false;
        }

        failure = null;
        return true;
    }

    private static bool TryBuildDraftLines(
        Guid organizationId,
        Guid purchaseOrderId,
        IReadOnlyList<CanonicalDraftPurchaseOrderLineRequest> requestedLines,
        IReadOnlyDictionary<Guid, CanonicalDraftPoProductInfo> productsById,
        IReadOnlyDictionary<Guid, CanonicalDraftPoSupplierProductInfo> supplierProductsByProductId,
        out List<PurchaseOrderLine> poLines,
        out List<ApiErrorDetailDto> errors)
    {
        poLines = new List<PurchaseOrderLine>(requestedLines.Count);
        errors = new List<ApiErrorDetailDto>();

        for (int index = 0; index < requestedLines.Count; index++)
        {
            var requestedLine = requestedLines[index];
            string prefix = $"lines[{index}]";

            if (!productsById.TryGetValue(requestedLine.ProductId, out var product) || !product.IsActive)
            {
                errors.Add(new ApiErrorDetailDto(
                    $"{prefix}.product_id",
                    "Product does not exist or is inactive."));
                continue;
            }

            supplierProductsByProductId.TryGetValue(requestedLine.ProductId, out var supplierProduct);
            CanonicalDraftPoSupplierProductInfo? activeSupplierProduct = supplierProduct is { IsActive: true }
                ? supplierProduct
                : null;

            var resolvedUom = ResolveLineUom(requestedLine.ProductUomId, product, activeSupplierProduct);
            if (resolvedUom is null)
            {
                errors.Add(new ApiErrorDetailDto(
                    $"{prefix}.product_uom_id",
                    "Product UOM does not exist on the product, is inactive, or is not purchasable."));
                continue;
            }

            decimal resolvedUnitCostEntered = ResolveLineUnitCostEntered(
                requestedLine.UnitCostEntered,
                activeSupplierProduct);

            decimal normalizedDiscount = Math.Round(requestedLine.DiscountAmount, 2, MidpointRounding.AwayFromZero);
            decimal computedLineTotal = Math.Round(
                requestedLine.Quantity * resolvedUnitCostEntered - normalizedDiscount,
                2,
                MidpointRounding.AwayFromZero);

            if (computedLineTotal < 0m)
            {
                errors.Add(new ApiErrorDetailDto(
                    $"{prefix}.discount_amount",
                    "DiscountAmount cannot exceed the gross line amount."));
                continue;
            }

            int minRemainingShelfDays = !product.LotTrackingRequired
                ? 0
                : (requestedLine.MinRemainingShelfDays ?? DefaultLotTrackedMinRemainingShelfDays);

            poLines.Add(PurchaseOrderLine.Create(
                organizationId: organizationId,
                purchaseOrderId: purchaseOrderId,
                productId: product.ProductId,
                productUomId: resolvedUom.ProductUomId,
                enteredOrderedQty: requestedLine.Quantity,
                conversionSnapshot: resolvedUom.ConversionToBase,
                unitCostEntered: resolvedUnitCostEntered,
                discountAmount: normalizedDiscount,
                taxRateSnapshot: product.TaxRate,
                minRemainingShelfDays: minRemainingShelfDays));
        }

        return errors.Count == 0;
    }

    private static CanonicalDraftPoUomInfo? ResolveLineUom(
        Guid? requestedProductUomId,
        CanonicalDraftPoProductInfo product,
        CanonicalDraftPoSupplierProductInfo? activeSupplierProduct)
    {
        if (requestedProductUomId.HasValue)
        {
            return product.Uoms.FirstOrDefault(uom =>
                uom.ProductUomId == requestedProductUomId.Value
                && uom.IsActive
                && uom.IsPurchasable);
        }

        if (activeSupplierProduct is not null)
        {
            var supplierDefaultUom = product.Uoms.FirstOrDefault(uom =>
                uom.ProductUomId == activeSupplierProduct.DefaultProductUomId
                && uom.IsActive
                && uom.IsPurchasable);

            if (supplierDefaultUom is not null)
            {
                return supplierDefaultUom;
            }
        }

        return product.Uoms.FirstOrDefault(uom => uom.IsActive && uom.IsBase && uom.IsPurchasable);
    }

    private static decimal ResolveLineUnitCostEntered(
        decimal? requestedUnitCostEntered,
        CanonicalDraftPoSupplierProductInfo? activeSupplierProduct)
    {
        if (requestedUnitCostEntered.HasValue)
        {
            return Math.Round(requestedUnitCostEntered.Value, 4, MidpointRounding.AwayFromZero);
        }

        if (activeSupplierProduct is not null)
        {
            decimal supplierCost = activeSupplierProduct.UnitCostEntered > 0m
                ? activeSupplierProduct.UnitCostEntered
                : (activeSupplierProduct.LastPurchasedUnitCost ?? 0m);

            return Math.Round(supplierCost, 4, MidpointRounding.AwayFromZero);
        }

        return 0m;
    }

    private static CanonicalPurchaseOrderDto MapToCanonicalPurchaseOrderDto(PurchaseOrder purchaseOrder)
        => new(
            Schema: CanonicalPurchaseOrderSchema,
            Version: CanonicalSchemaVersion,
            OrganizationId: purchaseOrder.OrganizationId,
            Id: purchaseOrder.PurchaseOrderId,
            SupplierId: purchaseOrder.SupplierId,
            BranchId: purchaseOrder.BranchId,
            Status: purchaseOrder.Status,
            Currency: purchaseOrder.CurrencyCode,
            TotalAmount: purchaseOrder.TotalAmount,
            PaidAmount: purchaseOrder.PaidAmount,
            PaymentStatus: purchaseOrder.PaymentStatus,
            Lines: purchaseOrder.Lines
                .OrderBy(line => line.PoLineId)
                .Select(line => new CanonicalPurchaseOrderLineDto(
                    ProductId: line.ProductId,
                    OrderedQuantityBase: line.OrderedQtyBase,
                    ReceivedQuantityBase: line.ReceivedQtyBase,
                    RemainingQuantityBase: line.GetRemainingQtyBase(),
                    UnitCostBase: line.UnitCostBase))
                .ToList(),
            UpdatedAt: purchaseOrder.UpdatedAt);

    private static bool TryDecodeFeedCursor(
        string? cursor,
        out CanonicalOutboxCursor? decodedCursor,
        out List<ApiErrorDetailDto> errors)
    {
        decodedCursor = null;
        errors = new List<ApiErrorDetailDto>();

        if (string.IsNullOrWhiteSpace(cursor))
        {
            return true;
        }

        if (!CanonicalOutboxCursor.TryDecode(cursor, out var parsedCursor)
            || !IsFeedCompatibleCursor(parsedCursor))
        {
            errors.Add(new ApiErrorDetailDto("cursor", "Invalid cursor format."));
            return false;
        }

        decodedCursor = parsedCursor;
        return true;
    }

    private static bool IsFeedCompatibleCursor(CanonicalOutboxCursor cursor)
        => cursor.IsSequence
            || (cursor.IsKeyset
                && cursor.Timestamp.HasValue
                && cursor.PrimaryId.HasValue
                && cursor.PrimaryId.Value != Guid.Empty
                && !cursor.SecondaryId.HasValue
                && cursor.HighWaterEventSeq.HasValue);

    private static int ClampLimit(int limit)
        => limit <= 0 ? DefaultLimit : Math.Min(limit, MaxLimit);

    private static bool IsReadRole(string? role)
        => string.Equals(role, "Admin", StringComparison.OrdinalIgnoreCase)
            || string.Equals(role, "Pharmacist", StringComparison.OrdinalIgnoreCase)
            || string.Equals(role, "CanonicalReader", StringComparison.OrdinalIgnoreCase);

    private static bool IsDraftWriteRole(string? role)
        => string.Equals(role, "Admin", StringComparison.OrdinalIgnoreCase)
            || string.Equals(role, "Pharmacist", StringComparison.OrdinalIgnoreCase);

    private static bool IsUniqueConstraintViolation(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            var sqlStateProperty = current.GetType().GetProperty("SqlState", BindingFlags.Instance | BindingFlags.Public);
            if (sqlStateProperty is not null
                && string.Equals(sqlStateProperty.GetValue(current)?.ToString(), "23505", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }
}

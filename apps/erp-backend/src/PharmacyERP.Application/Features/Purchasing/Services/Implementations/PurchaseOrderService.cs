using PharmacyERP.Application.Common.Constants;
using PharmacyERP.Application.Common.DTOs;
using PharmacyERP.Application.Common.Extensions;
using PharmacyERP.Application.Features.Catalog.Interfaces;
using PharmacyERP.Application.Features.Identity.Interfaces;
using PharmacyERP.Application.Features.Purchasing.DTOs;
using PharmacyERP.Application.Features.Purchasing.Repositories.Interfaces;
using PharmacyERP.Application.Features.Purchasing.Services.Interfaces;
using PharmacyERP.Application.Features.Purchasing.Utilities;
using PharmacyERP.Application.Features.Purchasing.Validators;
using PharmacyERP.Application.Features.Sync.DTOs;
using PharmacyERP.Domain.Entities.Catalog;
using PharmacyERP.Domain.Entities.Purchasing;
using PharmacyERP.Domain.Enums;

namespace PharmacyERP.Application.Features.Purchasing.Services.Implementations;

/// <summary>Implements Cloud-only PO draft writes and tenant/branch-scoped purchasing queries.</summary>
public sealed class PurchaseOrderService : IPurchaseOrderService
{
    private const string CreateScope = "purchasing.po.create";
    private const string UpdateScope = "purchasing.po.update";
    private const string ApproveScope = "purchasing.po.approve";
    private const string OrderScope = "purchasing.po.order";
    private const string CancelScope = "purchasing.po.cancel";
    private readonly IPurchaseOrderRepository _purchaseOrders;
    private readonly ISupplierProductRepository _supplierProducts;
    private readonly ISupplierRepository _suppliers;
    private readonly IOrganizationRepository _organizations;
    private readonly IBranchRepository _branches;
    private readonly IProductRepository _products;
    private readonly IProductUomRepository _productUoms;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUser _user;
    private readonly IRuntimeModeProvider _runtime;
    private readonly IDateTimeProvider _clock;
    private readonly IIdempotencyService _idempotency;
    private readonly IOutboxService _outbox;
    private readonly IAuditLogger _audit;

    public PurchaseOrderService(IPurchaseOrderRepository purchaseOrders, ISupplierRepository suppliers,
        ISupplierProductRepository supplierProducts,
        IOrganizationRepository organizations, IBranchRepository branches, IProductRepository products,
        IProductUomRepository productUoms, IUnitOfWork unitOfWork, ITenantContext tenant, ICurrentUser user,
        IRuntimeModeProvider runtime, IDateTimeProvider clock, IIdempotencyService idempotency,
        IOutboxService outbox, IAuditLogger audit)
    {
        _purchaseOrders = purchaseOrders ?? throw new ArgumentNullException(nameof(purchaseOrders));
        _supplierProducts = supplierProducts ?? throw new ArgumentNullException(nameof(supplierProducts));
        _suppliers = suppliers ?? throw new ArgumentNullException(nameof(suppliers));
        _organizations = organizations ?? throw new ArgumentNullException(nameof(organizations));
        _branches = branches ?? throw new ArgumentNullException(nameof(branches));
        _products = products ?? throw new ArgumentNullException(nameof(products));
        _productUoms = productUoms ?? throw new ArgumentNullException(nameof(productUoms));
        _unitOfWork = unitOfWork ?? throw new ArgumentNullException(nameof(unitOfWork));
        _tenant = tenant ?? throw new ArgumentNullException(nameof(tenant));
        _user = user ?? throw new ArgumentNullException(nameof(user));
        _runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _idempotency = idempotency ?? throw new ArgumentNullException(nameof(idempotency));
        _outbox = outbox ?? throw new ArgumentNullException(nameof(outbox));
        _audit = audit ?? throw new ArgumentNullException(nameof(audit));
    }

    public async Task<Result<PurchaseOrderDto>> CreateDraftAsync(CreatePurchaseOrderRequest request, CancellationToken ct = default)
    {
        var errors = SupplierAndPurchaseOrderValidators.ValidateCreatePurchaseOrder(request);
        if (errors.Count > 0) return Failure<PurchaseOrderDto>(ErrorCode.VALIDATION_ERROR, ErrorMessages.ValidationError, errors);
        var access = ValidateWriteAccess(request.BranchId, out Guid organizationId, out Guid employeeId);
        if (access is not null) return Failure<PurchaseOrderDto>(access);

        string key = request.IdempotencyKey!.Trim();
        var normalized = Normalize(request with { IdempotencyKey = key });
        await _unitOfWork.BeginTransactionAsync(ct);
        try
        {
            var replay = await CheckReplayAsync<CreatePurchaseOrderRequest>(CreateScope, key, request.BranchId, normalized, ct);
            if (replay is not null) return await RollbackOrReplay(replay);

            var supplier = await _suppliers.GetByIdAsync(organizationId, request.SupplierId, ct);
            if (supplier is null) return await RollbackFailure<PurchaseOrderDto>(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
            if (!supplier.IsActive) return await RollbackFailure<PurchaseOrderDto>(ErrorCode.VALIDATION_ERROR, ErrorMessages.ValidationError,
                [new ApiErrorDetailDto("supplier_id", "Supplier is inactive.")]);

            var branch = await _branches.GetByIdAsync(organizationId, request.BranchId, ct);
            if (branch is null) return await RollbackFailure<PurchaseOrderDto>(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
            if (!branch.IsActive) return await RollbackFailure<PurchaseOrderDto>(ErrorCode.VALIDATION_ERROR, ErrorMessages.ValidationError,
                [new ApiErrorDetailDto("branch_id", "Target branch is inactive.")]);

            var organization = await _organizations.GetByIdAsync(organizationId, ct);
            if (organization is null) return await RollbackFailure<PurchaseOrderDto>(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
            if (!string.Equals(request.CurrencyCode.Trim(), organization.BaseCurrency, StringComparison.OrdinalIgnoreCase))
                return await RollbackFailure<PurchaseOrderDto>(ErrorCode.VALIDATION_ERROR, ErrorMessages.ValidationError,
                    [new ApiErrorDetailDto("currency_code", "CurrencyCode must match the organization's base currency.")]);

            Guid purchaseOrderId = Guid.NewGuid();
            var lineResult = await BuildLinesAsync(organizationId, purchaseOrderId, request.Lines!, ct);
            if (lineResult.Errors.Count > 0)
                return await RollbackFailure<PurchaseOrderDto>(ErrorCode.VALIDATION_ERROR, ErrorMessages.ValidationError, lineResult.Errors);

            DateOnly businessDate = _clock.GetOrganizationBusinessDate(organization.TimeZoneId);
            string poNo = await _purchaseOrders.GenerateNextPoNoAsync(organizationId, businessDate, ct);
            var order = PurchaseOrder.CreateDraft(organizationId, request.SupplierId, request.BranchId, employeeId, poNo,
                organization.BaseCurrency, request.AdditionalCosts, key, lineResult.Lines!, request.ExpectedOn,
                PurchaseOrderCreatedByType.USER, _clock.UtcNow, purchaseOrderId);
            await _purchaseOrders.AddAsync(order, ct);
            await _unitOfWork.SaveChangesAsync(ct);
            var dto = await GetDetailsWithCurrentPricesAsync(organizationId, order.PurchaseOrderId, ct)
                ?? throw new InvalidOperationException("Purchase order could not be reloaded after draft creation.");
            await _audit.LogAsync("PO_CREATED", "purchasing", "PURCHASE_ORDER", order.PurchaseOrderId, null, dto,
                branchId: order.BranchId, ct: ct);
            await _outbox.EnqueueAsync("purchasing.po.created", order.BranchId, MapBootstrapOutboxSnapshot(order), ct: ct);
            await _idempotency.PersistResponseAsync(CreateScope, key, request.BranchId, normalized, dto, ct);
            await _unitOfWork.CommitTransactionAsync(ct);
            return Result<PurchaseOrderDto>.Success(dto);
        }
        catch (IntegrationDomainException exception) when (IsIdempotencyMismatch(exception))
        {
            return await RollbackFailure<PurchaseOrderDto>(ErrorCode.IDEMPOTENCY_MISMATCH, ErrorMessages.IdempotencyMismatch);
        }
        catch
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            throw;
        }
    }

    public async Task<Result<PurchaseOrderDto>> UpdateDraftAsync(Guid purchaseOrderId, PurchaseOrderPatchRequest request, CancellationToken ct = default)
    {
        var errors = SupplierAndPurchaseOrderValidators.ValidatePurchaseOrderPatch(request);
        if (errors.Count > 0) return Failure<PurchaseOrderDto>(ErrorCode.VALIDATION_ERROR, ErrorMessages.ValidationError, errors);
        var access = ValidateWriteAccess(null, out Guid organizationId, out _);
        if (access is not null) return Failure<PurchaseOrderDto>(access);
        if (purchaseOrderId == Guid.Empty) return Failure<PurchaseOrderDto>(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
        string? key = NormalizeKey(request.IdempotencyKey);
        if (key is null) return Failure<PurchaseOrderDto>(ErrorCode.MALFORMED_REQUEST, ErrorMessages.InvalidIdempotencyKey);

        var normalizedRequest = Normalize(request with { IdempotencyKey = key });
        var payload = new { PurchaseOrderId = purchaseOrderId, Request = normalizedRequest };
        await _unitOfWork.BeginTransactionAsync(ct);
        try
        {
            var order = await _purchaseOrders.GetByIdForUpdateAsync(organizationId, purchaseOrderId, ct);
            if (order is null) return await RollbackFailure<PurchaseOrderDto>(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
            var branchAccess = ValidateBranchAccess(order.BranchId);
            if (branchAccess is not null) return await RollbackFailure<PurchaseOrderDto>(branchAccess.ErrorCode!.Value, branchAccess.ErrorMessage!, branchAccess.ErrorDetails);
            if (order.Status != PurchaseOrderStatus.DRAFT)
                return await RollbackFailure<PurchaseOrderDto>(ErrorCode.INVALID_STATE_TRANSITION, ErrorMessages.InvalidStateTransition);

            var replay = await CheckReplayAsync<object>(UpdateScope, key, order.BranchId, payload, ct);
            if (replay is not null) return await RollbackOrReplay(replay);

            var before = await GetDetailsWithCurrentPricesAsync(organizationId, order.PurchaseOrderId, ct);
            IReadOnlyList<PurchaseOrderLine> lines = order.Lines.OrderBy(line => line.PoLineId).ToArray();
            if (normalizedRequest.Lines is not null)
            {
                var lineResult = await BuildLinesAsync(organizationId, order.PurchaseOrderId, normalizedRequest.Lines, ct);
                if (lineResult.Errors.Count > 0)
                    return await RollbackFailure<PurchaseOrderDto>(ErrorCode.VALIDATION_ERROR, ErrorMessages.ValidationError, lineResult.Errors);
                lines = lineResult.Lines!;
            }

            order.UpdateDraftHeaderAndLines(normalizedRequest.ExpectedOn ?? order.ExpectedOn,
                normalizedRequest.AdditionalCosts ?? order.AdditionalCosts, lines, _clock.UtcNow);
            await _unitOfWork.SaveChangesAsync(ct);
            var dto = await GetDetailsWithCurrentPricesAsync(organizationId, order.PurchaseOrderId, ct)
                ?? throw new InvalidOperationException("Purchase order could not be reloaded after draft update.");
            await _audit.LogAsync("PO_UPDATED", "purchasing", "PURCHASE_ORDER", order.PurchaseOrderId, before, dto,
                branchId: order.BranchId, ct: ct);
            await _outbox.EnqueueAsync("purchasing.po.updated", order.BranchId, MapBootstrapOutboxSnapshot(order), ct: ct);
            await _idempotency.PersistResponseAsync(UpdateScope, key, order.BranchId, payload, dto, ct);
            await _unitOfWork.CommitTransactionAsync(ct);
            return Result<PurchaseOrderDto>.Success(dto);
        }
        catch (IntegrationDomainException exception) when (IsIdempotencyMismatch(exception))
        {
            return await RollbackFailure<PurchaseOrderDto>(ErrorCode.IDEMPOTENCY_MISMATCH, ErrorMessages.IdempotencyMismatch);
        }
        catch
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            throw;
        }
    }

    public async Task<Result<PagedResult<PurchaseOrderSummaryItemDto>>> GetOrdersAsync(PurchaseOrderQueryFilter filter, CancellationToken ct = default)
    {
        var access = ValidateReadAccess<PagedResult<PurchaseOrderSummaryItemDto>>(out Guid organizationId);
        if (access is not null) return access;
        var errors = SupplierAndPurchaseOrderValidators.ValidatePurchaseOrderQuery(filter);
        if (errors.Count > 0) return Failure<PagedResult<PurchaseOrderSummaryItemDto>>(ErrorCode.VALIDATION_ERROR, ErrorMessages.ValidationError, errors);
        var branchError = ValidateExplicitBranch(filter.BranchId);
        if (branchError is not null) return Failure<PagedResult<PurchaseOrderSummaryItemDto>>(branchError.ErrorCode!.Value, branchError.ErrorMessage!, branchError.ErrorDetails);

        await _unitOfWork.BeginTransactionAsync(ct);
        try
        {
            var page = await _purchaseOrders.GetPagedAsync(organizationId, filter, ResolveAllowedBranches(), ct);
            return Result<PagedResult<PurchaseOrderSummaryItemDto>>.Success(page);
        }
        finally { await _unitOfWork.RollbackTransactionAsync(CancellationToken.None); }
    }

    public async Task<Result<PurchaseOrderDto>> GetOrderByIdAsync(Guid purchaseOrderId, CancellationToken ct = default)
    {
        var access = ValidateReadAccess<PurchaseOrderDto>(out Guid organizationId);
        if (access is not null) return access;
        if (purchaseOrderId == Guid.Empty) return Failure<PurchaseOrderDto>(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);

        await _unitOfWork.BeginTransactionAsync(ct);
        try
        {
            var order = await GetDetailsWithCurrentPricesAsync(organizationId, purchaseOrderId, ct);
            if (order is null) return Failure<PurchaseOrderDto>(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
            var branchError = ValidateBranchAccess(order.BranchId);
            if (branchError is not null) return Failure<PurchaseOrderDto>(branchError.ErrorCode!.Value, branchError.ErrorMessage!, branchError.ErrorDetails);
            return Result<PurchaseOrderDto>.Success(order);
        }
        finally { await _unitOfWork.RollbackTransactionAsync(CancellationToken.None); }
    }

    public async Task<Result<PurchaseOrderSummaryDto>> GetSummaryAsync(PurchaseOrderSummaryFilter filter, CancellationToken ct = default)
    {
        var access = ValidateReadAccess<PurchaseOrderSummaryDto>(out Guid organizationId);
        if (access is not null) return access;
        var errors = SupplierAndPurchaseOrderValidators.ValidatePurchaseOrderSummaryFilter(filter);
        if (errors.Count > 0) return Failure<PurchaseOrderSummaryDto>(ErrorCode.VALIDATION_ERROR, ErrorMessages.ValidationError, errors);
        var branchError = ValidateExplicitBranch(filter.BranchId);
        if (branchError is not null) return Failure<PurchaseOrderSummaryDto>(branchError.ErrorCode!.Value, branchError.ErrorMessage!, branchError.ErrorDetails);

        await _unitOfWork.BeginTransactionAsync(ct);
        try
        {
            var organization = await _organizations.GetByIdAsync(organizationId, ct);
            if (organization is null) return Failure<PurchaseOrderSummaryDto>(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
            DateOnly businessDate = _clock.GetOrganizationBusinessDate(organization.TimeZoneId);
            var summary = await _purchaseOrders.GetSummaryKpisAsync(organizationId, filter.BranchId, filter.SupplierId,
                ResolveAllowedBranches(), businessDate, ct);
            return Result<PurchaseOrderSummaryDto>.Success(summary with { CurrencyCode = organization.BaseCurrency });
        }
        finally { await _unitOfWork.RollbackTransactionAsync(CancellationToken.None); }
    }

    /// <summary>Approves a draft PO atomically and publishes its complete snapshot for downstream sync.</summary>
    public Task<Result<PurchaseOrderDto>> ApproveAsync(Guid purchaseOrderId, ApprovePurchaseOrderRequest request, CancellationToken ct = default) =>
        ExecuteLifecycleAsync(purchaseOrderId, request, ApproveScope, requireAdmin: true, async (order, key, payload, token) =>
        {
            if (order.Status != PurchaseOrderStatus.DRAFT)
                return await RollbackFailure<PurchaseOrderDto>(ErrorCode.INVALID_STATE_TRANSITION, ErrorMessages.InvalidStateTransition);
            if (order.Lines.Count == 0)
                return await RollbackFailure<PurchaseOrderDto>(ErrorCode.INVALID_STATE_TRANSITION, ErrorMessages.InvalidStateTransition);

            var before = await GetDetailsWithCurrentPricesAsync(order.OrganizationId, order.PurchaseOrderId, token);
            order.Approve(_clock.UtcNow);
            await _unitOfWork.SaveChangesAsync(token);
            await _supplierProducts.UpsertLastPurchasedCostsAsync(order.OrganizationId, order.SupplierId,
                order.Lines.Where(line => line.UnitCostEntered > 0m)
                    .Select(line => (line.ProductId, line.ProductUomId, line.UnitCostEntered)).ToArray(), _clock.UtcNow, token);
            await _unitOfWork.SaveChangesAsync(token);
            return await CompleteLifecycleAsync(order, before, "PO_APPROVED", "purchasing.po.approved", key, payload, token);
        });

    /// <summary>Orders an approved PO and emits the full header and line snapshot needed by BranchLocal sync.</summary>
    public Task<Result<PurchaseOrderDto>> OrderAsync(Guid purchaseOrderId, OrderPurchaseOrderRequest request, CancellationToken ct = default) =>
        ExecuteLifecycleAsync(purchaseOrderId, request, OrderScope, requireAdmin: false, async (order, key, payload, token) =>
        {
            if (order.Status != PurchaseOrderStatus.APPROVED)
                return await RollbackFailure<PurchaseOrderDto>(ErrorCode.INVALID_STATE_TRANSITION, ErrorMessages.InvalidStateTransition);
            var supplier = await _suppliers.GetByIdAsync(order.OrganizationId, order.SupplierId, token);
            if (supplier is null) return await RollbackFailure<PurchaseOrderDto>(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
            if (!supplier.IsActive)
                return await RollbackFailure<PurchaseOrderDto>(ErrorCode.VALIDATION_ERROR, ErrorMessages.ValidationError,
                    [new ApiErrorDetailDto("supplier_id", "Supplier must be active before ordering.")]);

            var before = await GetDetailsWithCurrentPricesAsync(order.OrganizationId, order.PurchaseOrderId, token);
            DateTimeOffset now = _clock.UtcNow;
            order.MarkOrdered(now);
            await _unitOfWork.SaveChangesAsync(token);
            await _supplierProducts.UpsertLastPurchasedCostsAsync(order.OrganizationId, order.SupplierId,
                order.Lines.Where(line => line.UnitCostEntered > 0m)
                    .Select(line => (line.ProductId, line.ProductUomId, line.UnitCostEntered)).ToArray(), now, token);
            await _unitOfWork.SaveChangesAsync(token);
            return await CompleteLifecycleAsync(order, before, "PO_ORDERED", "purchasing.po.ordered", key, payload, token);
        });

    /// <summary>Cancels an unpaid draft or approved PO before ordering, preserving the reason in its audit record.</summary>
    public Task<Result<PurchaseOrderDto>> CancelAsync(Guid purchaseOrderId, CancelPurchaseOrderRequest request, CancellationToken ct = default)
    {
        var errors = new List<ApiErrorDetailDto>();
        string reasonCode = request.ReasonCode?.Trim() ?? string.Empty;
        if (reasonCode.Length is < 1 or > 40) errors.Add(new("reason_code", "ReasonCode is required and must not exceed 40 characters."));
        if (request.Note?.Length > 500) errors.Add(new("note", "Note cannot exceed 500 characters."));
        if (errors.Count > 0) return Task.FromResult(Failure<PurchaseOrderDto>(ErrorCode.VALIDATION_ERROR, ErrorMessages.ValidationError, errors));

        return ExecuteLifecycleAsync(purchaseOrderId, request with { ReasonCode = reasonCode, Note = request.Note?.Trim() }, CancelScope,
            requireAdmin: false, async (order, key, payload, token) =>
            {
                if (order.Status is not (PurchaseOrderStatus.DRAFT or PurchaseOrderStatus.APPROVED))
                    return await RollbackFailure<PurchaseOrderDto>(ErrorCode.INVALID_STATE_TRANSITION, ErrorMessages.InvalidStateTransition);
                if (order.PaidAmount > 0m)
                    return await RollbackFailure<PurchaseOrderDto>(ErrorCode.CONFLICT, ErrorMessages.Conflict);
                var before = await GetDetailsWithCurrentPricesAsync(order.OrganizationId, order.PurchaseOrderId, token);
                order.CancelPreOrder(_clock.UtcNow);
                await _unitOfWork.SaveChangesAsync(token);
                var dto = await GetDetailsWithCurrentPricesAsync(order.OrganizationId, order.PurchaseOrderId, token)
                    ?? throw new InvalidOperationException("Purchase order could not be reloaded after cancellation.");
                await _audit.LogAsync("PO_CANCELLED", "purchasing", "PURCHASE_ORDER", order.PurchaseOrderId,
                    before, new { PurchaseOrder = dto, ReasonCode = reasonCode, Note = request.Note }, branchId: order.BranchId, ct: token);
                await _outbox.EnqueueAsync("purchasing.po.cancelled", order.BranchId, MapBootstrapOutboxSnapshot(order), ct: token);
                await _idempotency.PersistResponseAsync(CancelScope, key, order.BranchId, payload, dto, token);
                await _unitOfWork.CommitTransactionAsync(token);
                return Result<PurchaseOrderDto>.Success(dto);
            });
    }

    private async Task<Result<PurchaseOrderDto>> ExecuteLifecycleAsync<TRequest>(Guid purchaseOrderId, TRequest request,
        string scope, bool requireAdmin, Func<PurchaseOrder, string, object, CancellationToken, Task<Result<PurchaseOrderDto>>> transition,
        CancellationToken ct = default) where TRequest : class
    {
        if (_runtime.CurrentMode != ErpRuntimeMode.Cloud) return Failure<PurchaseOrderDto>(ErrorCode.NOT_FOUND, ErrorMessages.CloudOnlyOperationUnavailable);
        if (!_user.IsAuthenticated || !_tenant.IsTenantBound || !_tenant.OrganizationId.HasValue || _tenant.OrganizationId.Value == Guid.Empty)
            return Failure<PurchaseOrderDto>(ErrorCode.UNAUTHORIZED, ErrorMessages.Unauthorized);
        bool authorized = requireAdmin
            ? string.Equals(_user.Role, nameof(UserRole.Admin), StringComparison.OrdinalIgnoreCase)
            : _user.Role is nameof(UserRole.Admin) or nameof(UserRole.Pharmacist);
        if (!authorized) return Failure<PurchaseOrderDto>(ErrorCode.FORBIDDEN, ErrorMessages.Forbidden);
        if (purchaseOrderId == Guid.Empty) return Failure<PurchaseOrderDto>(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
        string? key = request switch
        {
            ApprovePurchaseOrderRequest approve => NormalizeKey(approve.IdempotencyKey),
            OrderPurchaseOrderRequest order => NormalizeKey(order.IdempotencyKey),
            CancelPurchaseOrderRequest cancel => NormalizeKey(cancel.IdempotencyKey),
            _ => null
        };
        if (key is null) return Failure<PurchaseOrderDto>(ErrorCode.MALFORMED_REQUEST, ErrorMessages.InvalidIdempotencyKey);
        object payload = new { PurchaseOrderId = purchaseOrderId, Request = request };
        await _unitOfWork.BeginTransactionAsync(ct);
        try
        {
            var order = await _purchaseOrders.GetByIdForUpdateAsync(_tenant.OrganizationId.Value, purchaseOrderId, ct);
            if (order is null) return await RollbackFailure<PurchaseOrderDto>(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
            var branchAccess = ValidateBranchAccess(order.BranchId);
            if (branchAccess is not null) return await RollbackFailure<PurchaseOrderDto>(branchAccess.ErrorCode!.Value, branchAccess.ErrorMessage!, branchAccess.ErrorDetails);
            var replay = await CheckReplayAsync<object>(scope, key, order.BranchId, payload, ct);
            if (replay is not null) return await RollbackOrReplay(replay);
            return await transition(order, key, payload, ct);
        }
        catch (IntegrationDomainException exception) when (IsIdempotencyMismatch(exception))
        {
            return await RollbackFailure<PurchaseOrderDto>(ErrorCode.IDEMPOTENCY_MISMATCH, ErrorMessages.IdempotencyMismatch);
        }
        catch
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            throw;
        }
    }

    private async Task<Result<PurchaseOrderDto>> CompleteLifecycleAsync(PurchaseOrder order, PurchaseOrderDto? before,
        string auditAction, string outboxEvent, string key, object payload, CancellationToken ct)
    {
        var dto = await GetDetailsWithCurrentPricesAsync(order.OrganizationId, order.PurchaseOrderId, ct)
            ?? throw new InvalidOperationException("Purchase order could not be reloaded after lifecycle transition.");
        await _audit.LogAsync(auditAction, "purchasing", "PURCHASE_ORDER", order.PurchaseOrderId,
            before, dto, branchId: order.BranchId, ct: ct);
        await _outbox.EnqueueAsync(outboxEvent, order.BranchId, MapBootstrapOutboxSnapshot(order), ct: ct);
        string scope = auditAction == "PO_APPROVED" ? ApproveScope : OrderScope;
        await _idempotency.PersistResponseAsync(scope, key, order.BranchId, payload, dto, ct);
        await _unitOfWork.CommitTransactionAsync(ct);
        return Result<PurchaseOrderDto>.Success(dto);
    }

    private async Task<(List<PurchaseOrderLine>? Lines, IReadOnlyList<ApiErrorDetailDto> Errors)> BuildLinesAsync(
        Guid organizationId, Guid purchaseOrderId, IReadOnlyList<PurchaseOrderLineRequest> requestedLines, CancellationToken ct)
    {
        var lines = new List<PurchaseOrderLine>(requestedLines.Count);
        var errors = new List<ApiErrorDetailDto>();
        var products = new Dictionary<Guid, Product?>();
        for (int index = 0; index < requestedLines.Count; index++)
        {
            var request = requestedLines[index];
            string prefix = $"lines[{index}]";
            if (!products.TryGetValue(request.ProductId, out var product))
            {
                product = await _products.GetByIdWithUomsReadOnlyAsync(organizationId, request.ProductId, ct);
                products[request.ProductId] = product;
            }
            if (product is null || !product.IsActive)
            {
                errors.Add(new ApiErrorDetailDto($"{prefix}.product_id", "Product is missing or inactive."));
                continue;
            }

            var uom = await _productUoms.GetByIdAsync(organizationId, request.ProductId, request.ProductUomId, ct);
            if (uom is null || uom.ProductId != request.ProductId || !uom.IsActive || !uom.IsPurchasable || uom.ConversionToBase <= 0m)
            {
                errors.Add(new ApiErrorDetailDto($"{prefix}.product_uom_id", "Product UOM must belong to the product and be active and purchasable."));
                continue;
            }

            int shelfDays = product.LotTrackingRequired ? request.MinRemainingShelfDays ?? 90 : 0;
            try
            {
                lines.Add(PurchaseOrderLine.Create(organizationId, purchaseOrderId, request.ProductId, request.ProductUomId,
                    request.EnteredOrderedQty, uom.ConversionToBase, request.UnitCostEntered, request.DiscountAmount,
                    product.TaxRate, shelfDays));
            }
            catch (Exception exception) when (exception is ArgumentException or PurchasingDomainException or OverflowException)
            {
                errors.Add(new ApiErrorDetailDto(prefix, "Line values are invalid or exceed the supported calculation range."));
            }
        }
        return (errors.Count == 0 ? lines : null, errors);
    }

    private async Task<PurchaseOrderDto?> GetDetailsWithCurrentPricesAsync(Guid organizationId, Guid purchaseOrderId, CancellationToken ct)
    {
        var dto = await _purchaseOrders.GetByIdWithDetailsAsync(organizationId, purchaseOrderId, ct);
        if (dto is null) return null;
        var prices = new Dictionary<Guid, decimal?>();
        foreach (Guid productId in dto.Lines.Select(line => line.ProductId).Distinct())
        {
            var product = await _products.GetByIdWithUomsReadOnlyAsync(organizationId, productId, ct);
            prices[productId] = PurchasingPricingHelper.ResolveCurrentSellingPriceBase(
                product?.Uoms ?? Array.Empty<ProductUom>());
        }
        var lines = dto.Lines.Select(line =>
        {
            decimal? price = prices.GetValueOrDefault(line.ProductId);
            return line with { CurrentSellingPriceBase = price, IsCostAboveSellingPrice = price.HasValue && line.UnitCostBase > price.Value };
        }).ToArray();
        return dto with { Lines = lines };
    }

    private Result? ValidateWriteAccess(Guid? branchId, out Guid organizationId, out Guid employeeId)
    {
        organizationId = Guid.Empty;
        employeeId = Guid.Empty;
        if (_runtime.CurrentMode != ErpRuntimeMode.Cloud) return Result.Failure(ErrorCode.NOT_FOUND, ErrorMessages.CloudOnlyOperationUnavailable);
        if (!_user.IsAuthenticated || !_tenant.IsTenantBound || !_tenant.OrganizationId.HasValue || _tenant.OrganizationId.Value == Guid.Empty)
            return Result.Failure(ErrorCode.UNAUTHORIZED, ErrorMessages.Unauthorized);
        if (_user.Role is not (nameof(UserRole.Admin) or nameof(UserRole.Pharmacist)) || !_user.EmployeeId.HasValue || _user.EmployeeId.Value == Guid.Empty)
            return Result.Failure(ErrorCode.FORBIDDEN, ErrorMessages.Forbidden);
        if (branchId.HasValue)
        {
            var branchFailure = ValidateBranchAccess(branchId.Value);
            if (branchFailure is not null) return branchFailure;
        }
        organizationId = _tenant.OrganizationId.Value;
        employeeId = _user.EmployeeId.Value;
        return null;
    }

    private Result<T>? ValidateReadAccess<T>(out Guid organizationId)
    {
        organizationId = Guid.Empty;
        if (!_user.IsAuthenticated || !_tenant.IsTenantBound || !_tenant.OrganizationId.HasValue || _tenant.OrganizationId.Value == Guid.Empty)
            return Failure<T>(ErrorCode.UNAUTHORIZED, ErrorMessages.Unauthorized);
        if (_user.Role is not (nameof(UserRole.Admin) or nameof(UserRole.Pharmacist)))
            return Failure<T>(ErrorCode.FORBIDDEN, ErrorMessages.Forbidden);
        organizationId = _tenant.OrganizationId.Value;
        return null;
    }

    private Result? ValidateExplicitBranch(Guid? branchId) => branchId.HasValue ? ValidateBranchAccess(branchId.Value) : null;

    private Result? ValidateBranchAccess(Guid branchId)
    {
        if (!_user.CanAccessBranch(branchId)
            || (_runtime.CurrentMode == ErpRuntimeMode.BranchLocal
                && (!_runtime.EnrolledBranchId.HasValue || _runtime.EnrolledBranchId.Value == Guid.Empty || _runtime.EnrolledBranchId.Value != branchId)))
            return Result.Failure(ErrorCode.FORBIDDEN_BRANCH, ErrorMessages.ForbiddenBranch);
        return null;
    }

    private IReadOnlyCollection<Guid>? ResolveAllowedBranches()
    {
        IReadOnlyCollection<Guid>? allowed = _user.GetAllowedOperationalBranchIds();
        if (_runtime.CurrentMode != ErpRuntimeMode.BranchLocal)
        {
            return allowed;
        }

        if (!_runtime.EnrolledBranchId.HasValue || _runtime.EnrolledBranchId.Value == Guid.Empty)
        {
            return Array.Empty<Guid>();
        }

        Guid enrolledBranchId = _runtime.EnrolledBranchId.Value;
        return allowed is null || allowed.Contains(enrolledBranchId)
            ? [enrolledBranchId]
            : Array.Empty<Guid>();
    }

    private static BootstrapPurchaseOrderDto MapBootstrapOutboxSnapshot(PurchaseOrder order)
        => new(
            PurchaseOrderId: order.PurchaseOrderId,
            OrganizationId: order.OrganizationId,
            SupplierId: order.SupplierId,
            BranchId: order.BranchId,
            CreatedByEmployeeId: order.CreatedByEmployeeId,
            PoNo: order.PoNo,
            Status: order.Status,
            ExpectedOn: order.ExpectedOn,
            CurrencyCode: order.CurrencyCode,
            Subtotal: order.Subtotal,
            TaxTotal: order.TaxTotal,
            AdditionalCosts: order.AdditionalCosts,
            TotalAmount: order.TotalAmount,
            PaidAmount: order.PaidAmount,
            PaymentStatus: order.PaymentStatus,
            CreatedByType: order.CreatedByType,
            IdempotencyKey: order.IdempotencyKey,
            OrderedAt: order.OrderedAt,
            RowVersion: order.RowVersion,
            CreatedAt: order.CreatedAt,
            UpdatedAt: order.UpdatedAt,
            Lines: order.Lines
                .OrderBy(line => line.PoLineId)
                .Select(line => new BootstrapPurchaseOrderLineDto(
                    PoLineId: line.PoLineId,
                    OrganizationId: line.OrganizationId,
                    PurchaseOrderId: line.PurchaseOrderId,
                    ProductId: line.ProductId,
                    ProductUomId: line.ProductUomId,
                    EnteredOrderedQty: line.EnteredOrderedQty,
                    ConversionSnapshot: line.ConversionSnapshot,
                    OrderedQtyBase: line.OrderedQtyBase,
                    ReceivedQtyBase: line.ReceivedQtyBase,
                    RejectedQtyBase: line.RejectedQtyBase,
                    CancelledQtyBase: line.CancelledQtyBase,
                    UnitCostEntered: line.UnitCostEntered,
                    UnitCostBase: line.UnitCostBase,
                    DiscountAmount: line.DiscountAmount,
                    TaxRateSnapshot: line.TaxRateSnapshot,
                    TaxAmount: line.TaxAmount,
                    LineTotal: line.LineTotal,
                    AllocatedAdditionalCost: line.AllocatedAdditionalCost,
                    MinRemainingShelfDays: line.MinRemainingShelfDays))
                .ToArray());

    private async Task<Result<PurchaseOrderDto>?> CheckReplayAsync<TRequest>(string scope, string key, Guid branchId, TRequest payload, CancellationToken ct)
    {
        try
        {
            var check = await _idempotency.CheckAsync<TRequest, PurchaseOrderDto>(scope, key, branchId, payload, ct);
            if (!check.IsReplay) return null;
            return check.ReplayedResponse is null
                ? Failure<PurchaseOrderDto>(ErrorCode.IDEMPOTENCY_MISMATCH, ErrorMessages.IdempotencyMismatch)
                : Result<PurchaseOrderDto>.Success(check.ReplayedResponse);
        }
        catch (IntegrationDomainException exception) when (IsIdempotencyMismatch(exception))
        {
            return Failure<PurchaseOrderDto>(ErrorCode.IDEMPOTENCY_MISMATCH, ErrorMessages.IdempotencyMismatch);
        }
    }

    private async Task<Result<PurchaseOrderDto>> RollbackOrReplay(Result<PurchaseOrderDto> result)
    {
        await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
        return result;
    }

    private async Task<Result<T>> RollbackFailure<T>(ErrorCode code, string message, IReadOnlyList<ApiErrorDetailDto>? details = null)
    {
        await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
        return Failure<T>(code, message, details);
    }

    private static CreatePurchaseOrderRequest Normalize(CreatePurchaseOrderRequest request) => request with
    {
        CurrencyCode = request.CurrencyCode.Trim().ToUpperInvariant(),
        Lines = request.Lines?.Select(Normalize).ToArray()
    };

    private static PurchaseOrderPatchRequest Normalize(PurchaseOrderPatchRequest request) => request with
    {
        Lines = request.Lines?.Select(Normalize).ToArray()
    };

    private static PurchaseOrderLineRequest Normalize(PurchaseOrderLineRequest line) => line with
    {
        TaxRateSnapshot = null
    };

    private static string? NormalizeKey(string? key) => string.IsNullOrWhiteSpace(key) ? null : key.Trim();
    private static bool IsIdempotencyMismatch(IntegrationDomainException exception) =>
        string.Equals(exception.Message, "IDEMPOTENCY_MISMATCH", StringComparison.OrdinalIgnoreCase)
        || exception.Message.Contains("different payload", StringComparison.OrdinalIgnoreCase);
    private static Result<T> Failure<T>(ErrorCode code, string message, IReadOnlyList<ApiErrorDetailDto>? details = null) => Result<T>.Failure(code, message, details);
    private static Result<T> Failure<T>(Result failure) => Result<T>.Failure(failure.ErrorCode!.Value, failure.ErrorMessage!, failure.ErrorDetails);
}

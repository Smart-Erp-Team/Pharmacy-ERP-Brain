using PharmacyERP.Application.Common.Constants;
using PharmacyERP.Application.Features.Catalog.Interfaces;
using PharmacyERP.Application.Features.Purchasing.DTOs;
using PharmacyERP.Application.Features.Purchasing.Repositories.Interfaces;
using PharmacyERP.Application.Features.Purchasing.Services.Interfaces;
using PharmacyERP.Application.Features.Purchasing.Validators;
using PharmacyERP.Domain.Entities.Purchasing;

namespace PharmacyERP.Application.Features.Purchasing.Services.Implementations;

/// <summary>Maintains the Cloud supplier catalog and exposes tenant-scoped catalog reads on both runtimes.</summary>
public sealed class SupplierProductService : ISupplierProductService
{
    private const string UpsertScope = "purchasing.supplier-products.upsert";
    private const string DeleteScope = "purchasing.supplier-products.delete";
    private readonly ISupplierProductRepository _supplierProducts;
    private readonly ISupplierRepository _suppliers;
    private readonly IProductRepository _products;
    private readonly IProductUomRepository _uoms;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUser _user;
    private readonly IRuntimeModeProvider _runtime;
    private readonly IDateTimeProvider _clock;
    private readonly IIdempotencyService _idempotency;
    private readonly IOutboxService _outbox;
    private readonly IAuditLogger _audit;

    public SupplierProductService(ISupplierProductRepository supplierProducts, ISupplierRepository suppliers,
        IProductRepository products, IProductUomRepository uoms, IUnitOfWork unitOfWork, ITenantContext tenant,
        ICurrentUser user, IRuntimeModeProvider runtime, IDateTimeProvider clock,
        IIdempotencyService idempotency, IOutboxService outbox, IAuditLogger audit)
    {
        _supplierProducts = supplierProducts ?? throw new ArgumentNullException(nameof(supplierProducts));
        _suppliers = suppliers ?? throw new ArgumentNullException(nameof(suppliers));
        _products = products ?? throw new ArgumentNullException(nameof(products));
        _uoms = uoms ?? throw new ArgumentNullException(nameof(uoms));
        _unitOfWork = unitOfWork ?? throw new ArgumentNullException(nameof(unitOfWork));
        _tenant = tenant ?? throw new ArgumentNullException(nameof(tenant));
        _user = user ?? throw new ArgumentNullException(nameof(user));
        _runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _idempotency = idempotency ?? throw new ArgumentNullException(nameof(idempotency));
        _outbox = outbox ?? throw new ArgumentNullException(nameof(outbox));
        _audit = audit ?? throw new ArgumentNullException(nameof(audit));
    }

    public async Task<Result<PagedResult<SupplierProductDto>>> GetSupplierProductsAsync(Guid supplierId, SupplierProductQueryFilter filter, CancellationToken ct = default)
    {
        var access = ReadAccess();
        if (access is not null) return Failure<PagedResult<SupplierProductDto>>(access);
        var errors = SupplierAndPurchaseOrderValidators.ValidateSupplierProductQuery(filter);
        if (errors.Count > 0) return Result<PagedResult<SupplierProductDto>>.Failure(ErrorCode.VALIDATION_ERROR, ErrorMessages.ValidationError, errors);
        if (supplierId == Guid.Empty) return Result<PagedResult<SupplierProductDto>>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
        await _unitOfWork.BeginTransactionAsync(ct);
        try
        {
            Guid organizationId = _tenant.OrganizationId!.Value;
            if (await _suppliers.GetByIdAsync(organizationId, supplierId, ct) is null)
                return Result<PagedResult<SupplierProductDto>>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
            var page = await _supplierProducts.GetPagedBySupplierAsync(organizationId, supplierId, filter, ct);
            return Result<PagedResult<SupplierProductDto>>.Success(page);
        }
        finally { await _unitOfWork.RollbackTransactionAsync(CancellationToken.None); }
    }

    public async Task<Result<IReadOnlyList<ProductSupplierOptionDto>>> GetProductSuppliersAsync(Guid productId, CancellationToken ct = default)
    {
        var access = ReadAccess();
        if (access is not null) return Failure<IReadOnlyList<ProductSupplierOptionDto>>(access);
        if (productId == Guid.Empty) return Result<IReadOnlyList<ProductSupplierOptionDto>>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
        await _unitOfWork.BeginTransactionAsync(ct);
        try
        {
            Guid organizationId = _tenant.OrganizationId!.Value;
            if (await _products.GetByIdAsync(organizationId, productId, ct) is null)
                return Result<IReadOnlyList<ProductSupplierOptionDto>>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
            var options = await _supplierProducts.GetOptionsByProductAsync(organizationId, productId, ct);
            return Result<IReadOnlyList<ProductSupplierOptionDto>>.Success(options
                .OrderByDescending(x => x.IsPreferred).ThenBy(x => x.EffectiveUnitCostBase)
                .ThenBy(x => x.EffectiveLeadTimeDays).ToArray());
        }
        finally { await _unitOfWork.RollbackTransactionAsync(CancellationToken.None); }
    }

    public async Task<Result<SupplierProductDto>> UpsertSupplierProductAsync(Guid supplierId, Guid productId, UpsertSupplierProductRequest request, CancellationToken ct = default)
    {
        var errors = SupplierAndPurchaseOrderValidators.ValidateUpsertSupplierProduct(request);
        if (errors.Count > 0) return Result<SupplierProductDto>.Failure(ErrorCode.VALIDATION_ERROR, ErrorMessages.ValidationError, errors);
        var guard = WriteAccess();
        if (guard is not null) return Failure<SupplierProductDto>(guard);
        if (supplierId == Guid.Empty || productId == Guid.Empty)
            return Result<SupplierProductDto>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
        Guid organizationId = _tenant.OrganizationId!.Value;
        string? key = string.IsNullOrWhiteSpace(request.IdempotencyKey) ? null : request.IdempotencyKey.Trim();
        if (key is null) return Result<SupplierProductDto>.Failure(ErrorCode.MALFORMED_REQUEST, ErrorMessages.InvalidIdempotencyKey);
        var payload = new { SupplierId = supplierId, ProductId = productId, Request = request with { SupplierSku = NormalizeOptional(request.SupplierSku), IdempotencyKey = key } };
        await _unitOfWork.BeginTransactionAsync(ct);
        try
        {
            var replay = await CheckUpsertReplay(key, payload, ct);
            if (replay is not null) return replay;
            var supplier = await _suppliers.GetByIdAsync(organizationId, supplierId, ct);
            if (supplier is null) return await RollbackFailure<SupplierProductDto>(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
            if (!supplier.IsActive) return await RollbackFailure<SupplierProductDto>(ErrorCode.VALIDATION_ERROR, ErrorMessages.ValidationError, [new("supplier_id", "Supplier must be active.")]);
            var product = await _products.GetByIdAsync(organizationId, productId, ct);
            if (product is null) return await RollbackFailure<SupplierProductDto>(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
            if (!product.IsActive) return await RollbackFailure<SupplierProductDto>(ErrorCode.VALIDATION_ERROR, ErrorMessages.ValidationError, [new("product_id", "Product must be active.")]);
            var uom = await _uoms.GetByIdAsync(organizationId, productId, request.DefaultProductUomId, ct);
            if (uom is null || !uom.IsActive || !uom.IsPurchasable)
                return await RollbackFailure<SupplierProductDto>(ErrorCode.VALIDATION_ERROR, ErrorMessages.ValidationError, [new("default_product_uom_id", "Default UOM must belong to the product and be active and purchasable.")]);
            var link = await _supplierProducts.GetBySupplierAndProductForUpdateAsync(organizationId, supplierId, productId, ct);
            object? before = link is null ? null : Map(link, supplier, product, await _uoms.GetByIdAsync(organizationId, productId, link.DefaultProductUomId, ct) ?? uom);
            DateTimeOffset now = _clock.UtcNow;
            if (link is null)
            {
                link = SupplierProduct.Create(organizationId, supplierId, productId, request.DefaultProductUomId,
                    request.UnitCostEntered, payload.Request.SupplierSku, request.LeadTimeDaysOverride, request.IsPreferred, request.IsActive, createdAt: now);
                await _supplierProducts.AddAsync(link, ct);
            }
            else
            {
                link.UpdateCatalogTerms(request.DefaultProductUomId, request.UnitCostEntered, payload.Request.SupplierSku,
                    request.LeadTimeDaysOverride, request.IsPreferred, request.IsActive, now);
            }
            var dto = Map(link, supplier, product, uom);
            await _audit.LogAsync("SUPPLIER_PRODUCT_UPSERTED", "purchasing", "SUPPLIER_PRODUCT", link.SupplierProductId, before, dto, ct: ct);
            await _outbox.EnqueueAsync("purchasing.supplier.updated", null, dto, ct: ct);
            await _outbox.EnqueueAsync("purchasing.supplier_product.upserted", null, dto, ct: ct);
            if (key is not null) await _idempotency.PersistResponseAsync(UpsertScope, key, null, payload, dto, ct);
            await _unitOfWork.CommitTransactionAsync(ct);
            return Result<SupplierProductDto>.Success(dto);
        }
        catch (IntegrationDomainException exception) when (IsIdempotencyMismatch(exception))
        { return await RollbackFailure<SupplierProductDto>(ErrorCode.IDEMPOTENCY_MISMATCH, ErrorMessages.IdempotencyMismatch); }
        catch { await _unitOfWork.RollbackTransactionAsync(CancellationToken.None); throw; }
    }

    public async Task<Result> DeleteSupplierProductAsync(Guid supplierId, Guid productId, string idempotencyKey, CancellationToken ct = default)
    {
        var guard = WriteAccess();
        if (guard is not null) return guard;
        if (supplierId == Guid.Empty || productId == Guid.Empty) return Result.Failure(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
        if (string.IsNullOrWhiteSpace(idempotencyKey))
            return Result.Failure(ErrorCode.MALFORMED_REQUEST, ErrorMessages.InvalidIdempotencyKey);
        if (idempotencyKey.Trim().Length > SupplierAndPurchaseOrderValidators.MaxIdempotencyKeyLength)
            return Result.Failure(ErrorCode.VALIDATION_ERROR, ErrorMessages.ValidationError, [new("idempotency_key", "A valid idempotency key of at most 100 characters is required.")]);
        Guid organizationId = _tenant.OrganizationId!.Value;
        string key = idempotencyKey.Trim();
        var payload = new { SupplierId = supplierId, ProductId = productId };
        await _unitOfWork.BeginTransactionAsync(ct);
        try
        {
            var check = await _idempotency.CheckAsync<object, bool>(DeleteScope, key, null, payload, ct);
            if (check.IsReplay)
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                return check.ReplayedResponse == true ? Result.Success() : Result.Failure(ErrorCode.IDEMPOTENCY_MISMATCH, ErrorMessages.IdempotencyMismatch);
            }
            var link = await _supplierProducts.GetBySupplierAndProductForUpdateAsync(organizationId, supplierId, productId, ct);
            if (link is null) return await RollbackFailure(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
            if (await _supplierProducts.HasHistoricalPoReferenceAsync(organizationId, supplierId, productId, ct))
                return await RollbackFailure(ErrorCode.CONFLICT, ErrorMessages.Conflict, [new("product_id", "A historical purchase order references this supplier-product mapping; deactivate it instead.")]);
            var before = new { link.SupplierProductId, link.SupplierId, link.ProductId, link.DefaultProductUomId, link.UnitCostEntered, link.IsActive };
            _supplierProducts.Remove(link);
            await _audit.LogAsync("SUPPLIER_PRODUCT_DELETED", "purchasing", "SUPPLIER_PRODUCT", link.SupplierProductId, before, null, ct: ct);
            await _outbox.EnqueueAsync("purchasing.supplier_product.deleted", null, before, ct: ct);
            await _idempotency.PersistResponseAsync(DeleteScope, key, null, payload, true, ct);
            await _unitOfWork.CommitTransactionAsync(ct);
            return Result.Success();
        }
        catch (IntegrationDomainException exception) when (IsIdempotencyMismatch(exception))
        { return await RollbackFailure(ErrorCode.IDEMPOTENCY_MISMATCH, ErrorMessages.IdempotencyMismatch); }
        catch { await _unitOfWork.RollbackTransactionAsync(CancellationToken.None); throw; }
    }

    private Result? ReadAccess() => !_user.IsAuthenticated || !_tenant.IsTenantBound || !_tenant.OrganizationId.HasValue || _tenant.OrganizationId == Guid.Empty
        ? Result.Failure(ErrorCode.UNAUTHORIZED, ErrorMessages.Unauthorized)
        : _user.Role is not (nameof(UserRole.Admin) or nameof(UserRole.Pharmacist) or nameof(UserRole.Cashier))
            ? Result.Failure(ErrorCode.FORBIDDEN, ErrorMessages.Forbidden) : null;

    private Result? WriteAccess()
    {
        if (_runtime.CurrentMode != ErpRuntimeMode.Cloud) return Result.Failure(ErrorCode.NOT_FOUND, ErrorMessages.CloudOnlyOperationUnavailable);
        if (!_user.IsAuthenticated || !_tenant.IsTenantBound || !_tenant.OrganizationId.HasValue || _tenant.OrganizationId == Guid.Empty)
            return Result.Failure(ErrorCode.UNAUTHORIZED, ErrorMessages.Unauthorized);
        return !string.Equals(_user.Role, nameof(UserRole.Admin), StringComparison.OrdinalIgnoreCase)
            ? Result.Failure(ErrorCode.FORBIDDEN, ErrorMessages.Forbidden) : null;
    }

    private async Task<Result<SupplierProductDto>?> CheckUpsertReplay(string? key, object payload, CancellationToken ct)
    {
        if (key is null) return null;
        var check = await _idempotency.CheckAsync<object, SupplierProductDto>(UpsertScope, key, null, payload, ct);
        if (!check.IsReplay) return null;
        await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
        return check.ReplayedResponse is null ? Result<SupplierProductDto>.Failure(ErrorCode.IDEMPOTENCY_MISMATCH, ErrorMessages.IdempotencyMismatch) : Result<SupplierProductDto>.Success(check.ReplayedResponse);
    }

    private async Task<Result<T>> RollbackFailure<T>(ErrorCode code, string message, IReadOnlyList<ApiErrorDetailDto>? details = null)
    { await _unitOfWork.RollbackTransactionAsync(CancellationToken.None); return Result<T>.Failure(code, message, details); }
    private async Task<Result> RollbackFailure(ErrorCode code, string message, IReadOnlyList<ApiErrorDetailDto>? details = null)
    { await _unitOfWork.RollbackTransactionAsync(CancellationToken.None); return Result.Failure(code, message, details); }
    private static string? NormalizeOptional(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    private static bool IsIdempotencyMismatch(IntegrationDomainException exception) => exception.Message.Contains("IDEMPOTENCY_MISMATCH", StringComparison.OrdinalIgnoreCase) || exception.Message.Contains("different payload", StringComparison.OrdinalIgnoreCase);
    private static SupplierProductDto Map(SupplierProduct link, Supplier supplier, Product product, ProductUom uom) => new(
        link.SupplierProductId, link.OrganizationId, link.SupplierId, link.ProductId, product.Sku, product.Name,
        uom.ProductUomId, uom.UomCode, uom.ConversionToBase, link.UnitCostEntered, link.LastPurchasedUnitCost,
        link.LastPurchasedAt, link.SupplierSku, link.LeadTimeDaysOverride, link.LeadTimeDaysOverride ?? supplier.DefaultLeadTimeDays,
        link.IsPreferred, link.IsActive, link.RowVersion, link.CreatedAt, link.UpdatedAt);
    private static Result<T> Failure<T>(Result failure) => Result<T>.Failure(failure.ErrorCode!.Value, failure.ErrorMessage!, failure.ErrorDetails);
}

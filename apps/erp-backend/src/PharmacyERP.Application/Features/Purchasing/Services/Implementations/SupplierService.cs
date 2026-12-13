using PharmacyERP.Application.Common.Constants;
using PharmacyERP.Application.Common.Extensions;
using PharmacyERP.Application.Features.Identity.DTOs;
using PharmacyERP.Application.Features.Purchasing.DTOs;
using PharmacyERP.Application.Features.Purchasing.Repositories.Interfaces;
using PharmacyERP.Application.Features.Purchasing.Services.Interfaces;
using PharmacyERP.Application.Features.Purchasing.Validators;
using PharmacyERP.Domain.Entities.Purchasing;
using PharmacyERP.Domain.ValueObjects;

namespace PharmacyERP.Application.Features.Purchasing.Services.Implementations;

/// <summary>Tenant-scoped supplier reads and Cloud-only supplier governance writes.</summary>
public sealed class SupplierService : ISupplierService
{
    private const string CreateScope = "purchasing.suppliers.create";
    private const string UpdateScope = "purchasing.suppliers.update";
    private const string StatusScope = "purchasing.suppliers.status";
    private readonly ISupplierRepository _suppliers;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUser _user;
    private readonly IRuntimeModeProvider _runtime;
    private readonly IDateTimeProvider _clock;
    private readonly IIdempotencyService _idempotency;
    private readonly IOutboxService _outbox;
    private readonly IAuditLogger _audit;

    public SupplierService(ISupplierRepository suppliers, IUnitOfWork unitOfWork, ITenantContext tenant,
        ICurrentUser user, IRuntimeModeProvider runtime, IDateTimeProvider clock,
        IIdempotencyService idempotency, IOutboxService outbox, IAuditLogger audit)
    {
        _suppliers = suppliers ?? throw new ArgumentNullException(nameof(suppliers));
        _unitOfWork = unitOfWork ?? throw new ArgumentNullException(nameof(unitOfWork));
        _tenant = tenant ?? throw new ArgumentNullException(nameof(tenant));
        _user = user ?? throw new ArgumentNullException(nameof(user));
        _runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _idempotency = idempotency ?? throw new ArgumentNullException(nameof(idempotency));
        _outbox = outbox ?? throw new ArgumentNullException(nameof(outbox));
        _audit = audit ?? throw new ArgumentNullException(nameof(audit));
    }

    public async Task<Result<PagedResult<SupplierDto>>> GetSuppliersAsync(SupplierQueryFilter filter, CancellationToken ct = default)
    {
        var access = ReadAccess();
        if (access is not null) return Failure<PagedResult<SupplierDto>>(access);
        var errors = SupplierAndPurchaseOrderValidators.ValidateSupplierQuery(filter);
        if (errors.Count > 0) return Result<PagedResult<SupplierDto>>.Failure(ErrorCode.VALIDATION_ERROR, ErrorMessages.ValidationError, errors);
        Guid organizationId = _tenant.OrganizationId!.Value;
        await _unitOfWork.BeginTransactionAsync(ct);
        try
        {
            var page = await _suppliers.GetPagedAsync(organizationId, filter, ct);
            return Result<PagedResult<SupplierDto>>.Success(new PagedResult<SupplierDto>(page.Items.Select(Map).ToArray(), page.Page, page.PageSize, page.TotalCount));
        }
        finally { await _unitOfWork.RollbackTransactionAsync(CancellationToken.None); }
    }

    public async Task<Result<SupplierDto>> GetSupplierByIdAsync(Guid supplierId, CancellationToken ct = default)
    {
        var access = ReadAccess();
        if (access is not null) return Failure<SupplierDto>(access);
        if (supplierId == Guid.Empty) return Result<SupplierDto>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
        await _unitOfWork.BeginTransactionAsync(ct);
        try
        {
            var supplier = await _suppliers.GetByIdAsync(_tenant.OrganizationId!.Value, supplierId, ct);
            return supplier is null
                ? Result<SupplierDto>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.NotFound)
                : Result<SupplierDto>.Success(Map(supplier));
        }
        finally { await _unitOfWork.RollbackTransactionAsync(CancellationToken.None); }
    }

    public async Task<Result<SupplierDto>> CreateSupplierAsync(CreateSupplierRequest request, CancellationToken ct = default)
    {
        var errors = SupplierAndPurchaseOrderValidators.ValidateCreateSupplier(request);
        if (errors.Count > 0) return Result<SupplierDto>.Failure(ErrorCode.VALIDATION_ERROR, ErrorMessages.ValidationError, errors);
        var guard = WriteAccess();
        if (guard is not null) return Failure<SupplierDto>(guard);
        Guid organizationId = _tenant.OrganizationId!.Value;
        string? key = NormalizeKey(request.IdempotencyKey);
        if (key is null) return Result<SupplierDto>.Failure(ErrorCode.MALFORMED_REQUEST, ErrorMessages.InvalidIdempotencyKey);
        var payload = request with { SupplierCode = request.SupplierCode.Trim().ToUpperInvariant(), TaxRegistrationNumber = NormalizeOptional(request.TaxRegistrationNumber), IdempotencyKey = key };
        await _unitOfWork.BeginTransactionAsync(ct);
        try
        {
            var replay = await CheckReplay(CreateScope, key, payload, ct);
            if (replay is not null) return replay;
            if (await _suppliers.ExistsByCodeAsync(organizationId, payload.SupplierCode, ct: ct))
                return await Conflict<SupplierDto>("supplier_code", "A supplier with this code already exists.");
            if (payload.TaxRegistrationNumber is not null && await _suppliers.ExistsByTaxRegistrationNumberAsync(organizationId, payload.TaxRegistrationNumber, ct: ct))
                return await Conflict<SupplierDto>("tax_registration_number", "A supplier with this tax registration number already exists.");

            var address = payload.Address.ToValueObject();
            var supplier = Supplier.Create(organizationId, payload.SupplierCode, payload.LegalName, address,
                payload.DefaultLeadTimeDays, payload.TaxRegistrationNumber, payload.ContactEmail, payload.Phone, payload.IsActive, _clock.UtcNow);
            await _suppliers.AddAsync(supplier, ct);
            SupplierDto dto = Map(supplier);
            await _audit.LogAsync("SUPPLIER_CREATED", "purchasing", "SUPPLIER", supplier.SupplierId, null, dto, ct: ct);
            await _outbox.EnqueueAsync("purchasing.supplier.created", null, dto, ct: ct);
            await PersistIdempotency(CreateScope, key, payload, dto, ct);
            await _unitOfWork.CommitTransactionAsync(ct);
            return Result<SupplierDto>.Success(dto);
        }
        catch (Exception exception) when (IsUniqueViolation(exception))
        {
            return await UniqueConflict<SupplierDto>(exception);
        }
        catch (IntegrationDomainException exception) when (IsIdempotencyMismatch(exception))
        {
            return await RollbackFailure<SupplierDto>(ErrorCode.IDEMPOTENCY_MISMATCH, ErrorMessages.IdempotencyMismatch);
        }
        catch { await _unitOfWork.RollbackTransactionAsync(CancellationToken.None); throw; }
    }

    public async Task<Result<SupplierDto>> UpdateSupplierAsync(Guid supplierId, SupplierPatchRequest request, CancellationToken ct = default)
    {
        var errors = SupplierAndPurchaseOrderValidators.ValidateSupplierPatch(request);
        if (errors.Count > 0) return Result<SupplierDto>.Failure(ErrorCode.VALIDATION_ERROR, ErrorMessages.ValidationError, errors);
        var guard = WriteAccess();
        if (guard is not null) return Failure<SupplierDto>(guard);
        if (supplierId == Guid.Empty) return Result<SupplierDto>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
        Guid organizationId = _tenant.OrganizationId!.Value;
        string? key = NormalizeKey(request.IdempotencyKey);
        if (key is null) return Result<SupplierDto>.Failure(ErrorCode.MALFORMED_REQUEST, ErrorMessages.InvalidIdempotencyKey);
        var payload = new { SupplierId = supplierId, Request = request with { TaxRegistrationNumber = NormalizeOptional(request.TaxRegistrationNumber), IdempotencyKey = key } };
        await _unitOfWork.BeginTransactionAsync(ct);
        try
        {
            var supplier = await _suppliers.GetByIdForUpdateAsync(organizationId, supplierId, ct);
            if (supplier is null) return await RollbackFailure<SupplierDto>(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
            var replay = await CheckReplay(UpdateScope, key, payload, ct);
            if (replay is not null) return replay;
            string? taxNumber = payload.Request.TaxRegistrationNumber ?? supplier.TaxRegistrationNumber;
            if (taxNumber is not null && !string.Equals(taxNumber, supplier.TaxRegistrationNumber, StringComparison.Ordinal)
                && await _suppliers.ExistsByTaxRegistrationNumberAsync(organizationId, taxNumber, supplierId, ct))
                return await Conflict<SupplierDto>("tax_registration_number", "A supplier with this tax registration number already exists.");
            var before = Map(supplier);
            var address = payload.Request.Address?.ToValueObject() ?? supplier.Address;
            supplier.UpdateDetails(payload.Request.LegalName ?? supplier.LegalName, address,
                payload.Request.DefaultLeadTimeDays ?? supplier.DefaultLeadTimeDays, taxNumber,
                payload.Request.ContactEmail ?? supplier.ContactEmail, payload.Request.Phone ?? supplier.Phone, _clock.UtcNow);
            SupplierDto dto = Map(supplier);
            await _audit.LogAsync("SUPPLIER_UPDATED", "purchasing", "SUPPLIER", supplier.SupplierId, before, dto, ct: ct);
            await _outbox.EnqueueAsync("purchasing.supplier.updated", null, dto, ct: ct);
            await PersistIdempotency(UpdateScope, key, payload, dto, ct);
            await _unitOfWork.CommitTransactionAsync(ct);
            return Result<SupplierDto>.Success(dto);
        }
        catch (Exception exception) when (IsUniqueViolation(exception)) { return await UniqueConflict<SupplierDto>(exception); }
        catch (IntegrationDomainException exception) when (IsIdempotencyMismatch(exception)) { return await RollbackFailure<SupplierDto>(ErrorCode.IDEMPOTENCY_MISMATCH, ErrorMessages.IdempotencyMismatch); }
        catch { await _unitOfWork.RollbackTransactionAsync(CancellationToken.None); throw; }
    }

    public async Task<Result<SupplierDto>> UpdateSupplierStatusAsync(Guid supplierId, SupplierStatusPatchRequest request, CancellationToken ct = default)
    {
        var errors = SupplierAndPurchaseOrderValidators.ValidateSupplierStatusPatch(request);
        if (errors.Count > 0) return Result<SupplierDto>.Failure(ErrorCode.VALIDATION_ERROR, ErrorMessages.ValidationError, errors);
        var guard = WriteAccess();
        if (guard is not null) return Failure<SupplierDto>(guard);
        if (supplierId == Guid.Empty) return Result<SupplierDto>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
        Guid organizationId = _tenant.OrganizationId!.Value;
        string? key = NormalizeKey(request.IdempotencyKey);
        if (key is null) return Result<SupplierDto>.Failure(ErrorCode.MALFORMED_REQUEST, ErrorMessages.InvalidIdempotencyKey);
        var payload = new { SupplierId = supplierId, Request = request with { IdempotencyKey = key } };
        await _unitOfWork.BeginTransactionAsync(ct);
        try
        {
            var supplier = await _suppliers.GetByIdForUpdateAsync(organizationId, supplierId, ct);
            if (supplier is null) return await RollbackFailure<SupplierDto>(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
            var replay = await CheckReplay(StatusScope, key, payload, ct);
            if (replay is not null) return replay;
            var before = Map(supplier);
            supplier.SetActive(request.IsActive, _clock.UtcNow);
            SupplierDto dto = Map(supplier);
            await _audit.LogAsync("SUPPLIER_STATUS_CHANGED", "purchasing", "SUPPLIER", supplier.SupplierId, before, dto, ct: ct);
            await _outbox.EnqueueAsync("purchasing.supplier.updated", null, dto, ct: ct);
            await PersistIdempotency(StatusScope, key, payload, dto, ct);
            await _unitOfWork.CommitTransactionAsync(ct);
            return Result<SupplierDto>.Success(dto);
        }
        catch (Exception exception) when (IsUniqueViolation(exception)) { return await UniqueConflict<SupplierDto>(exception); }
        catch (IntegrationDomainException exception) when (IsIdempotencyMismatch(exception)) { return await RollbackFailure<SupplierDto>(ErrorCode.IDEMPOTENCY_MISMATCH, ErrorMessages.IdempotencyMismatch); }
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

    private async Task<Result<SupplierDto>?> CheckReplay<T>(string scope, string? key, T payload, CancellationToken ct)
    {
        if (key is null) return null;
        var result = await _idempotency.CheckAsync<T, SupplierDto>(scope, key, null, payload, ct);
        if (!result.IsReplay) return null;
        await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
        return result.ReplayedResponse is null
            ? Result<SupplierDto>.Failure(ErrorCode.IDEMPOTENCY_MISMATCH, ErrorMessages.IdempotencyMismatch)
            : Result<SupplierDto>.Success(result.ReplayedResponse);
    }

    private Task PersistIdempotency<T>(string scope, string? key, T payload, SupplierDto dto, CancellationToken ct) =>
        key is null ? Task.CompletedTask : _idempotency.PersistResponseAsync(scope, key, null, payload, dto, ct);

    private async Task<Result<T>> Conflict<T>(string field, string issue) => await RollbackFailure<T>(ErrorCode.CONFLICT, ErrorMessages.Conflict, [new ApiErrorDetailDto(field, issue)]);
    private async Task<Result<T>> UniqueConflict<T>(Exception exception)
    {
        string constraint = exception.InnerException?.Message ?? exception.Message;
        string field = constraint.Contains("tax_registration_number", StringComparison.OrdinalIgnoreCase) ? "tax_registration_number" : "supplier_code";
        return await Conflict<T>(field, field == "supplier_code" ? "A supplier with this code already exists." : "A supplier with this tax registration number already exists.");
    }

    private async Task<Result<T>> RollbackFailure<T>(ErrorCode code, string message, IReadOnlyList<ApiErrorDetailDto>? details = null)
    {
        await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
        return Result<T>.Failure(code, message, details);
    }

    private static bool IsUniqueViolation(Exception exception)
    {
        // Application has no EF Core/Npgsql dependency; identify their persistence exception types without crossing the layer boundary.
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current.GetType().Name == "PostgresException"
                && string.Equals(current.GetType().GetProperty("SqlState")?.GetValue(current)?.ToString(), "23505", StringComparison.Ordinal))
                return true;
        }
        return exception.GetType().Name == "DbUpdateException"
            && exception.InnerException?.Message.Contains("23505", StringComparison.Ordinal) == true;
    }
    private static bool IsIdempotencyMismatch(IntegrationDomainException exception) => exception.Message.Contains("IDEMPOTENCY_MISMATCH", StringComparison.OrdinalIgnoreCase) || exception.Message.Contains("different payload", StringComparison.OrdinalIgnoreCase);
    private static string? NormalizeKey(string? key) => string.IsNullOrWhiteSpace(key) ? null : key.Trim();
    private static string? NormalizeOptional(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    private static SupplierDto Map(Supplier supplier) => new(supplier.SupplierId, supplier.OrganizationId, supplier.SupplierCode,
        supplier.LegalName, supplier.TaxRegistrationNumber, supplier.ContactEmail, supplier.Phone, AddressDto.From(supplier.Address),
        supplier.DefaultLeadTimeDays, supplier.IsActive, supplier.RowVersion, supplier.CreatedAt, supplier.UpdatedAt);
    private static Result<T> Failure<T>(Result failure) => Result<T>.Failure(failure.ErrorCode!.Value, failure.ErrorMessage!, failure.ErrorDetails);
}

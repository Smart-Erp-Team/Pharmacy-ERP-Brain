using PharmacyERP.Application.Common.Extensions;
using PharmacyERP.Application.Features.Purchasing.DTOs;
using PharmacyERP.Application.Features.Purchasing.Repositories.Interfaces;
using PharmacyERP.Application.Features.Purchasing.Services.Interfaces;
using PharmacyERP.Application.Features.Purchasing.Utilities;
using PharmacyERP.Application.Features.Purchasing.Validators;

namespace PharmacyERP.Application.Features.Purchasing.Services.Implementations;

/// <summary>
/// Application service orchestrating Cloud-only cash disbursements against purchase orders and
/// branch-scoped read queries over recorded supplier payments.
/// </summary>
public sealed class SupplierPaymentService : ISupplierPaymentService
{
    private const string IdempotencyScope = "purchasing.supplier-payments.create";
    private const string AuditAction = "SUPPLIER_PAYMENT_RECORDED";
    private const string OutboxEventType = "purchasing.supplier_payment.recorded";
    private const int MaxConcurrencyRetryAttempts = 3;

    private readonly ISupplierPaymentRepository _supplierPaymentRepository;
    private readonly IOrganizationRepository _organizationRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUser _currentUser;
    private readonly IRuntimeModeProvider _runtimeMode;
    private readonly IDateTimeProvider _dateTimeProvider;
    private readonly IIdempotencyService _idempotencyService;
    private readonly IAuditLogger _auditLogger;
    private readonly IOutboxService _outboxService;

    public SupplierPaymentService(
        ISupplierPaymentRepository supplierPaymentRepository,
        IOrganizationRepository organizationRepository,
        IUnitOfWork unitOfWork,
        ITenantContext tenantContext,
        ICurrentUser currentUser,
        IRuntimeModeProvider runtimeMode,
        IDateTimeProvider dateTimeProvider,
        IIdempotencyService idempotencyService,
        IAuditLogger auditLogger,
        IOutboxService outboxService)
    {
        ArgumentNullException.ThrowIfNull(supplierPaymentRepository);
        ArgumentNullException.ThrowIfNull(organizationRepository);
        ArgumentNullException.ThrowIfNull(unitOfWork);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(currentUser);
        ArgumentNullException.ThrowIfNull(runtimeMode);
        ArgumentNullException.ThrowIfNull(dateTimeProvider);
        ArgumentNullException.ThrowIfNull(idempotencyService);
        ArgumentNullException.ThrowIfNull(auditLogger);
        ArgumentNullException.ThrowIfNull(outboxService);

        _supplierPaymentRepository = supplierPaymentRepository;
        _organizationRepository = organizationRepository;
        _unitOfWork = unitOfWork;
        _tenantContext = tenantContext;
        _currentUser = currentUser;
        _runtimeMode = runtimeMode;
        _dateTimeProvider = dateTimeProvider;
        _idempotencyService = idempotencyService;
        _auditLogger = auditLogger;
        _outboxService = outboxService;
    }

    /// <inheritdoc />
    public async Task<Result<SupplierPaymentDto>> RecordPaymentAsync(
        RecordSupplierPaymentRequest request,
        CancellationToken ct = default)
    {
        // 1. Supplier payment creation is strictly a Cloud-only financial disbursement operation.
        if (_runtimeMode.CurrentMode != ErpRuntimeMode.Cloud)
        {
            return Result<SupplierPaymentDto>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
        }

        // 2. Require authenticated employee identity and bound organization context.
        if (!_currentUser.IsAuthenticated
            || !_tenantContext.IsTenantBound
            || !_tenantContext.OrganizationId.HasValue
            || _tenantContext.OrganizationId.Value == Guid.Empty
            || !_currentUser.EmployeeId.HasValue
            || _currentUser.EmployeeId.Value == Guid.Empty)
        {
            return Result<SupplierPaymentDto>.Failure(ErrorCode.UNAUTHORIZED, ErrorMessages.Unauthorized);
        }

        // 3. Defense-in-depth RBAC guard: only Admin can record supplier payments.
        if (!string.Equals(_currentUser.Role, UserRole.Admin.ToString(), StringComparison.Ordinal))
        {
            return Result<SupplierPaymentDto>.Failure(ErrorCode.FORBIDDEN, ErrorMessages.Forbidden);
        }

        // 4. Validate request shape and snake_case field boundaries before opening a transaction.
        var validationErrors = SupplierPaymentAndCanonicalPurchasingValidators.ValidateRecordPayment(request);
        if (validationErrors.Count > 0)
        {
            return Result<SupplierPaymentDto>.Failure(
                ErrorCode.VALIDATION_ERROR,
                ErrorMessages.ValidationError,
                validationErrors);
        }

        Guid organizationId = _tenantContext.OrganizationId.Value;
        Guid employeeId = _currentUser.EmployeeId.Value;
        string idempotencyKey = request.IdempotencyKey!.Trim();
        string normalizedCurrency = request.CurrencyCode.Trim().ToUpperInvariant();
        string? normalizedReference = string.IsNullOrWhiteSpace(request.PaymentReference) ? null : request.PaymentReference.Trim();
        string? normalizedNote = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
        decimal normalizedAmount = Math.Round(request.Amount, 2, MidpointRounding.AwayFromZero);

        var idempotencyPayload = new
        {
            request.SupplierId,
            request.PurchaseOrderId,
            Amount = normalizedAmount,
            CurrencyCode = normalizedCurrency,
            request.Method,
            PaymentReference = normalizedReference,
            Note = normalizedNote
        };

        // Retry transient row_version concurrency or PostgreSQL serialization/deadlock errors (40001/40P01)
        // by rolling back and re-acquiring a fresh FOR UPDATE lock up to 3 attempts.
        for (int attempt = 1; ; attempt++)
        {
            await _unitOfWork.BeginTransactionAsync(ct);

            try
            {
                var purchaseOrder = await _supplierPaymentRepository.GetPurchaseOrderForPaymentUpdateAsync(
                    organizationId,
                    request.PurchaseOrderId,
                    ct);

                if (purchaseOrder is null)
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return Result<SupplierPaymentDto>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
                }

                if (!_currentUser.CanAccessBranch(purchaseOrder.BranchId))
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return Result<SupplierPaymentDto>.Failure(ErrorCode.FORBIDDEN_BRANCH, ErrorMessages.ForbiddenBranch);
                }

                // Check idempotency inside the tenant-bound transaction using branchId = null (org-scoped payment key).
                try
                {
                    var idempotencyCheck = await _idempotencyService.CheckAsync<object, SupplierPaymentDto>(
                        IdempotencyScope,
                        idempotencyKey,
                        branchId: null,
                        idempotencyPayload,
                        ct);

                    if (idempotencyCheck.IsReplay && idempotencyCheck.ReplayedResponse is not null)
                    {
                        await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                        return Result<SupplierPaymentDto>.Success(idempotencyCheck.ReplayedResponse);
                    }
                }
                catch (IntegrationDomainException exception) when (string.Equals(
                    exception.Message,
                    "IDEMPOTENCY_MISMATCH",
                    StringComparison.OrdinalIgnoreCase))
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return Result<SupplierPaymentDto>.Failure(ErrorCode.IDEMPOTENCY_MISMATCH, ErrorMessages.IdempotencyMismatch);
                }

                if (purchaseOrder.SupplierId != request.SupplierId)
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return Result<SupplierPaymentDto>.Failure(
                        ErrorCode.VALIDATION_ERROR,
                        ErrorMessages.ValidationError,
                        [new ApiErrorDetailDto("supplier_id", new SupplierMismatchException().Message)]);
                }

                if (!IsPayableStatus(purchaseOrder.Status))
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return Result<SupplierPaymentDto>.Failure(
                        ErrorCode.INVALID_STATE_TRANSITION,
                        ErrorMessages.InvalidStateTransition);
                }

                var organization = await _organizationRepository.GetByIdAsync(organizationId, ct);
                if (organization is null)
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return Result<SupplierPaymentDto>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
                }

                if (!string.Equals(normalizedCurrency, purchaseOrder.CurrencyCode.Trim(), StringComparison.OrdinalIgnoreCase)
                    || !string.Equals(normalizedCurrency, organization.BaseCurrency.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return Result<SupplierPaymentDto>.Failure(
                        ErrorCode.VALIDATION_ERROR,
                        ErrorMessages.ValidationError,
                        [new ApiErrorDetailDto(
                            "currency_code",
                            $"Payment currency '{normalizedCurrency}' must match purchase order currency '{purchaseOrder.CurrencyCode}' and organization base currency '{organization.BaseCurrency}'.")]);
                }

                if (request.Method != PaymentMethod.CASH)
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return Result<SupplierPaymentDto>.Failure(
                        ErrorCode.VALIDATION_ERROR,
                        ErrorMessages.ValidationError,
                        [new ApiErrorDetailDto("method", "Method must be CASH.")]);
                }

                // Cap payments against EffectiveOutstandingAmount so CLOSED POs with cancelled lines
                // cannot be overpaid beyond the prorated payable total of non-cancelled goods.
                var beforeFinancials = PurchaseOrderFinancialCalculator.Compute(purchaseOrder, returnedGoodsAmount: 0m);
                if (beforeFinancials.EffectiveOutstandingAmount <= 0m
                    || normalizedAmount > beforeFinancials.EffectiveOutstandingAmount)
                {
                    var exceedsMessage = new PaymentExceedsOutstandingException().Message;
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return Result<SupplierPaymentDto>.Failure(
                        ErrorCode.CONFLICT,
                        exceedsMessage,
                        [new ApiErrorDetailDto("amount", exceedsMessage)]);
                }

                var beforePoSnapshot = CreateBeforePurchaseOrderSnapshot(purchaseOrder);
                DateTimeOffset paidAt = _dateTimeProvider.UtcNow;

                var payment = SupplierPayment.CreateCashPayment(
                    organizationId: organizationId,
                    supplierId: request.SupplierId,
                    purchaseOrderId: purchaseOrder.PurchaseOrderId,
                    recordedByEmployeeId: employeeId,
                    amount: normalizedAmount,
                    currencyCode: normalizedCurrency,
                    idempotencyKey: idempotencyKey,
                    paidAt: paidAt,
                    paymentReference: normalizedReference,
                    note: normalizedNote,
                    method: request.Method);

                purchaseOrder.RecordPayment(normalizedAmount, normalizedCurrency, paidAt);
                await _supplierPaymentRepository.AddAsync(payment, ct);

                var partyLabels = await _supplierPaymentRepository.GetPaymentPartyLabelsAsync(
                    organizationId,
                    request.SupplierId,
                    employeeId,
                    ct);

                if (partyLabels is null)
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return Result<SupplierPaymentDto>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
                }

                var afterFinancials = PurchaseOrderFinancialCalculator.Compute(purchaseOrder, 0m);
                decimal poOutstandingAmount = Math.Max(
                    0m,
                    Math.Round(purchaseOrder.TotalAmount - purchaseOrder.PaidAmount, 2, MidpointRounding.AwayFromZero));

                var resultDto = new SupplierPaymentDto(
                    SupplierPaymentId: payment.SupplierPaymentId,
                    OrganizationId: payment.OrganizationId,
                    SupplierId: payment.SupplierId,
                    SupplierCode: partyLabels.SupplierCode,
                    SupplierLegalName: partyLabels.SupplierLegalName,
                    PurchaseOrderId: payment.PurchaseOrderId,
                    PoNo: purchaseOrder.PoNo,
                    BranchId: purchaseOrder.BranchId,
                    RecordedByEmployeeId: payment.RecordedByEmployeeId,
                    RecordedByEmployeeName: partyLabels.RecordedByEmployeeName,
                    Amount: payment.Amount,
                    CurrencyCode: payment.CurrencyCode,
                    Method: payment.Method,
                    PaymentReference: payment.PaymentReference,
                    Note: payment.Note,
                    PaidAt: payment.PaidAt,
                    PoTotalAmount: purchaseOrder.TotalAmount,
                    PoEffectivePayableAmount: afterFinancials.EffectivePayableAmount,
                    PoPaidAmount: purchaseOrder.PaidAmount,
                    PoOutstandingAmount: poOutstandingAmount,
                    PoEffectiveOutstandingAmount: afterFinancials.EffectiveOutstandingAmount,
                    PoPaymentStatus: purchaseOrder.PaymentStatus);

                await _auditLogger.LogAsync(
                    action: AuditAction,
                    entitySchema: "purchasing",
                    entityName: "SUPPLIER_PAYMENT",
                    entityId: payment.SupplierPaymentId,
                    beforeData: beforePoSnapshot,
                    afterData: resultDto,
                    branchId: purchaseOrder.BranchId,
                    ct: ct);

                await _outboxService.EnqueueAsync(
                    eventType: OutboxEventType,
                    branchId: purchaseOrder.BranchId,
                    payload: resultDto,
                    ct: ct);

                await _idempotencyService.PersistResponseAsync<object, SupplierPaymentDto>(
                    IdempotencyScope,
                    idempotencyKey,
                    branchId: null,
                    idempotencyPayload,
                    resultDto,
                    ct);

                await _unitOfWork.CommitTransactionAsync(ct);
                return Result<SupplierPaymentDto>.Success(resultDto);
            }
            catch (Exception exception) when (IsTransientConcurrencyException(exception))
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                if (attempt >= MaxConcurrencyRetryAttempts)
                {
                    return Result<SupplierPaymentDto>.Failure(ErrorCode.CONFLICT, ErrorMessages.Conflict);
                }

                await Task.Delay(Random.Shared.Next(15, 50) * attempt, ct);
            }
            catch (Exception)
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                throw;
            }
        }
    }

    /// <inheritdoc />
    public async Task<Result<PagedResult<SupplierPaymentDto>>> GetPaymentsAsync(
        SupplierPaymentQueryFilter filter,
        CancellationToken ct = default)
    {
        var contextFailure = CheckReadContext<PagedResult<SupplierPaymentDto>>();
        if (contextFailure is not null)
        {
            return contextFailure;
        }

        var validationErrors = SupplierPaymentAndCanonicalPurchasingValidators.ValidatePaymentQuery(filter);
        if (validationErrors.Count > 0)
        {
            return Result<PagedResult<SupplierPaymentDto>>.Failure(
                ErrorCode.VALIDATION_ERROR,
                ErrorMessages.ValidationError,
                validationErrors);
        }

        Guid organizationId = _tenantContext.OrganizationId!.Value;
        IReadOnlyCollection<Guid>? allowedBranchIds = _currentUser.GetAllowedOperationalBranchIds();

        // TenantRlsConnectionInterceptor requires every read query to execute within an active transaction.
        await _unitOfWork.BeginTransactionAsync(ct);
        try
        {
            var page = await _supplierPaymentRepository.GetPagedAsync(organizationId, filter, allowedBranchIds, ct);
            return Result<PagedResult<SupplierPaymentDto>>.Success(page);
        }
        finally
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
        }
    }

    /// <inheritdoc />
    public async Task<Result<SupplierPaymentDto>> GetPaymentByIdAsync(
        Guid supplierPaymentId,
        CancellationToken ct = default)
    {
        var contextFailure = CheckReadContext<SupplierPaymentDto>();
        if (contextFailure is not null)
        {
            return contextFailure;
        }

        if (supplierPaymentId == Guid.Empty)
        {
            return Result<SupplierPaymentDto>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
        }

        Guid organizationId = _tenantContext.OrganizationId!.Value;

        await _unitOfWork.BeginTransactionAsync(ct);
        try
        {
            var payment = await _supplierPaymentRepository.GetByIdWithDetailsAsync(organizationId, supplierPaymentId, ct);
            if (payment is null)
            {
                return Result<SupplierPaymentDto>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
            }

            if (!_currentUser.CanAccessBranch(payment.BranchId))
            {
                return Result<SupplierPaymentDto>.Failure(ErrorCode.FORBIDDEN_BRANCH, ErrorMessages.ForbiddenBranch);
            }

            return Result<SupplierPaymentDto>.Success(payment);
        }
        finally
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
        }
    }

    private Result<T>? CheckReadContext<T>()
    {
        if (!_currentUser.IsAuthenticated
            || !_tenantContext.IsTenantBound
            || !_tenantContext.OrganizationId.HasValue
            || _tenantContext.OrganizationId.Value == Guid.Empty)
        {
            return Result<T>.Failure(ErrorCode.UNAUTHORIZED, ErrorMessages.Unauthorized);
        }

        if (!string.Equals(_currentUser.Role, UserRole.Admin.ToString(), StringComparison.Ordinal)
            && !string.Equals(_currentUser.Role, UserRole.Pharmacist.ToString(), StringComparison.Ordinal))
        {
            return Result<T>.Failure(ErrorCode.FORBIDDEN, ErrorMessages.Forbidden);
        }

        return null;
    }

    private static bool IsPayableStatus(PurchaseOrderStatus status) =>
        status is PurchaseOrderStatus.APPROVED
            or PurchaseOrderStatus.ORDERED
            or PurchaseOrderStatus.PARTIALLY_RECEIVED
            or PurchaseOrderStatus.RECEIVED
            or PurchaseOrderStatus.CLOSED;

    private static object CreateBeforePurchaseOrderSnapshot(PurchaseOrder purchaseOrder) =>
        new
        {
            purchaseOrder.PurchaseOrderId,
            purchaseOrder.OrganizationId,
            purchaseOrder.SupplierId,
            purchaseOrder.BranchId,
            purchaseOrder.PoNo,
            purchaseOrder.Status,
            purchaseOrder.CurrencyCode,
            purchaseOrder.TotalAmount,
            purchaseOrder.PaidAmount,
            purchaseOrder.PaymentStatus,
            purchaseOrder.RowVersion,
            purchaseOrder.UpdatedAt
        };

    private static bool IsTransientConcurrencyException(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            var typeName = current.GetType().FullName;
            if (string.Equals(typeName, "Microsoft.EntityFrameworkCore.DbUpdateConcurrencyException", StringComparison.Ordinal))
            {
                return true;
            }

            // PostgreSQL SQLSTATE 40001 (serialization_failure) and 40P01 (deadlock_detected) are safe to retry.
            var sqlState = current.GetType().GetProperty("SqlState")?.GetValue(current) as string;
            if (string.Equals(sqlState, "40001", StringComparison.Ordinal)
                || string.Equals(sqlState, "40P01", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }
}

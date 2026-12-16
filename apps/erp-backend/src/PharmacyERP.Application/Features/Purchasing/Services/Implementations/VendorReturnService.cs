using PharmacyERP.Application.Common.Extensions;
using PharmacyERP.Application.Features.Integration.Services.Implementations;
using PharmacyERP.Application.Features.Purchasing.DTOs;
using PharmacyERP.Application.Features.Purchasing.Repositories.Interfaces;
using PharmacyERP.Application.Features.Purchasing.Services.Interfaces;
using PharmacyERP.Application.Features.Purchasing.Validators;

namespace PharmacyERP.Application.Features.Purchasing.Services.Implementations;

/// <summary>
/// Implements Stage 3 vendor return queries (allowed on both <see cref="ErpRuntimeMode.Cloud"/> and
/// <see cref="ErpRuntimeMode.BranchLocal"/>) and <see cref="ErpRuntimeMode.BranchLocal"/> draft,
/// patch, cancel, and atomic posting commands with explicit <see cref="IUnitOfWork"/> transactions,
/// tuple-level eligibility checks, deterministic <c>(LocationId, BatchId)</c> stock locking,
/// PostgreSQL trigger-safe ledger posting, audit logging, outbox, v1 sync outbox, and idempotency.
/// </summary>
public sealed class VendorReturnService : IVendorReturnService
{
    private const string CreateIdempotencyScope = "purchasing.vendor-returns.create";
    private const string UpdateIdempotencyScope = "purchasing.vendor-returns.update";
    private const string CancelIdempotencyScope = "purchasing.vendor-returns.cancel";
    private const string PostIdempotencyScope = "purchasing.vendor-returns.post";

    private const string PostOutboxTopic = "purchasing.vendor_return.posted";

    private const string CreateAuditAction = "VENDOR_RETURN_CREATED";
    private const string UpdateAuditAction = "VENDOR_RETURN_UPDATED";
    private const string CancelAuditAction = "VENDOR_RETURN_CANCELLED";
    private const string PostAuditAction = "VENDOR_RETURN_POSTED";

    private const string AuditSchema = "purchasing";
    private const string AuditEntityName = "VENDOR_RETURN";
    private const int MaxConcurrencyRetryAttempts = 3;

    private readonly IVendorReturnRepository _vendorReturnRepository;
    private readonly IOrganizationRepository _organizationRepository;
    private readonly IBranchRepository _branchRepository;
    private readonly IInventoryLocationRepository _inventoryLocationRepository;
    private readonly IInventoryBatchRepository _inventoryBatchRepository;
    private readonly IProductUomRepository _productUomRepository;
    private readonly IStockBalanceRepository _stockBalanceRepository;
    private readonly IInventoryTxnRepository _inventoryTxnRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUser _currentUser;
    private readonly IRuntimeModeProvider _runtimeModeProvider;
    private readonly IDateTimeProvider _dateTimeProvider;
    private readonly IIdempotencyService _idempotencyService;
    private readonly IOutboxService _outboxService;
    private readonly IAuditLogger _auditLogger;
    private readonly ISyncOutboxWriter _syncOutboxWriter;

    /// <summary>
    /// Initializes a new instance of <see cref="VendorReturnService"/>.
    /// </summary>
    public VendorReturnService(
        IVendorReturnRepository vendorReturnRepository,
        IOrganizationRepository organizationRepository,
        IBranchRepository branchRepository,
        IInventoryLocationRepository inventoryLocationRepository,
        IInventoryBatchRepository inventoryBatchRepository,
        IProductUomRepository productUomRepository,
        IStockBalanceRepository stockBalanceRepository,
        IInventoryTxnRepository inventoryTxnRepository,
        IUnitOfWork unitOfWork,
        ITenantContext tenantContext,
        ICurrentUser currentUser,
        IRuntimeModeProvider runtimeModeProvider,
        IDateTimeProvider dateTimeProvider,
        IIdempotencyService idempotencyService,
        IOutboxService outboxService,
        IAuditLogger auditLogger,
        ISyncOutboxWriter syncOutboxWriter)
    {
        ArgumentNullException.ThrowIfNull(vendorReturnRepository);
        ArgumentNullException.ThrowIfNull(organizationRepository);
        ArgumentNullException.ThrowIfNull(branchRepository);
        ArgumentNullException.ThrowIfNull(inventoryLocationRepository);
        ArgumentNullException.ThrowIfNull(inventoryBatchRepository);
        ArgumentNullException.ThrowIfNull(productUomRepository);
        ArgumentNullException.ThrowIfNull(stockBalanceRepository);
        ArgumentNullException.ThrowIfNull(inventoryTxnRepository);
        ArgumentNullException.ThrowIfNull(unitOfWork);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(currentUser);
        ArgumentNullException.ThrowIfNull(runtimeModeProvider);
        ArgumentNullException.ThrowIfNull(dateTimeProvider);
        ArgumentNullException.ThrowIfNull(idempotencyService);
        ArgumentNullException.ThrowIfNull(outboxService);
        ArgumentNullException.ThrowIfNull(auditLogger);
        ArgumentNullException.ThrowIfNull(syncOutboxWriter);

        _vendorReturnRepository = vendorReturnRepository;
        _organizationRepository = organizationRepository;
        _branchRepository = branchRepository;
        _inventoryLocationRepository = inventoryLocationRepository;
        _inventoryBatchRepository = inventoryBatchRepository;
        _productUomRepository = productUomRepository;
        _stockBalanceRepository = stockBalanceRepository;
        _inventoryTxnRepository = inventoryTxnRepository;
        _unitOfWork = unitOfWork;
        _tenantContext = tenantContext;
        _currentUser = currentUser;
        _runtimeModeProvider = runtimeModeProvider;
        _dateTimeProvider = dateTimeProvider;
        _idempotencyService = idempotencyService;
        _outboxService = outboxService;
        _auditLogger = auditLogger;
        _syncOutboxWriter = syncOutboxWriter;
    }

    /// <inheritdoc />
    public async Task<Result<PagedResult<VendorReturnSummaryDto>>> GetVendorReturnsAsync(
        VendorReturnQueryFilter filter,
        CancellationToken ct = default)
    {
        var readAccessFailure = ValidatePurchasingReadAccess<PagedResult<VendorReturnSummaryDto>>(out Guid organizationId);
        if (readAccessFailure is not null)
        {
            return readAccessFailure;
        }

        var validationErrors = PurchaseReceivingAndVendorReturnValidators.ValidateVendorReturnQuery(filter);
        if (validationErrors.Count > 0)
        {
            return Result<PagedResult<VendorReturnSummaryDto>>.Failure(
                ErrorCode.VALIDATION_ERROR,
                ErrorMessages.ValidationError,
                validationErrors);
        }

        if (filter.BranchId.HasValue && !_currentUser.CanAccessBranch(filter.BranchId.Value))
        {
            return Result<PagedResult<VendorReturnSummaryDto>>.Failure(
                ErrorCode.FORBIDDEN_BRANCH,
                ErrorMessages.ForbiddenBranch);
        }

        var allowedBranchIds = _currentUser.GetAllowedOperationalBranchIds();

        // Explicit read transaction satisfies TenantRlsConnectionInterceptor and binds transaction-local RLS context.
        await _unitOfWork.BeginTransactionAsync(ct);
        try
        {
            var pagedResult = await _vendorReturnRepository.GetPagedAsync(
                organizationId,
                filter,
                allowedBranchIds,
                ct);

            return Result<PagedResult<VendorReturnSummaryDto>>.Success(pagedResult);
        }
        finally
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
        }
    }

    /// <inheritdoc />
    public async Task<Result<VendorReturnDto>> GetVendorReturnByIdAsync(
        Guid vendorReturnId,
        CancellationToken ct = default)
    {
        var readAccessFailure = ValidatePurchasingReadAccess<VendorReturnDto>(out Guid organizationId);
        if (readAccessFailure is not null)
        {
            return readAccessFailure;
        }

        if (vendorReturnId == Guid.Empty)
        {
            return Result<VendorReturnDto>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
        }

        VendorReturnDto? dto;
        await _unitOfWork.BeginTransactionAsync(ct);
        try
        {
            dto = await _vendorReturnRepository.GetByIdWithDetailsAsync(organizationId, vendorReturnId, ct);
        }
        finally
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
        }

        if (dto is null)
        {
            return Result<VendorReturnDto>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
        }

        if (!_currentUser.CanAccessBranch(dto.BranchId))
        {
            return Result<VendorReturnDto>.Failure(ErrorCode.FORBIDDEN_BRANCH, ErrorMessages.ForbiddenBranch);
        }

        return Result<VendorReturnDto>.Success(dto);
    }

    /// <inheritdoc />
    public async Task<Result<VendorReturnDto>> CreateDraftAsync(
        CreateVendorReturnRequest request,
        CancellationToken ct = default)
    {
        if (_runtimeModeProvider.CurrentMode != ErpRuntimeMode.BranchLocal)
        {
            return Result<VendorReturnDto>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
        }

        var writeAccessFailure = ValidatePurchasingOperationsActor<VendorReturnDto>(out Guid organizationId, out Guid employeeId);
        if (writeAccessFailure is not null)
        {
            return writeAccessFailure;
        }

        var validationErrors = PurchaseReceivingAndVendorReturnValidators.ValidateCreateVendorReturn(request);
        if (validationErrors.Count > 0)
        {
            return Result<VendorReturnDto>.Failure(
                ErrorCode.VALIDATION_ERROR,
                ErrorMessages.ValidationError,
                validationErrors);
        }

        var branchBoundaryFailure = ValidateBranchAccessAndEnrollment<VendorReturnDto>(request.BranchId);
        if (branchBoundaryFailure is not null)
        {
            return branchBoundaryFailure;
        }

        string idempotencyKey = request.IdempotencyKey!.Trim();
        string? normalizedHeaderReasonCode = string.IsNullOrWhiteSpace(request.ReasonCode)
            ? null
            : request.ReasonCode.Trim();
        string? normalizedNote = NormalizeOptionalNote(request.Note);
        var normalizedLines = NormalizeRequestLines(request.Lines);

        var normalizedRequest = request with
        {
            ReasonCode = normalizedHeaderReasonCode,
            Note = normalizedNote,
            Lines = normalizedLines,
            IdempotencyKey = idempotencyKey
        };

        await _unitOfWork.BeginTransactionAsync(ct);
        try
        {
            var idempotencyFailureOrReplay = await CheckIdempotencyAsync<CreateVendorReturnRequest, VendorReturnDto>(
                CreateIdempotencyScope,
                idempotencyKey,
                request.BranchId,
                normalizedRequest,
                ct);
            if (idempotencyFailureOrReplay is not null)
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                return idempotencyFailureOrReplay;
            }

            bool supplierExists = await _vendorReturnRepository.SupplierExistsAsync(organizationId, request.SupplierId, ct);
            if (!supplierExists)
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                return Result<VendorReturnDto>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
            }

            var branch = await _branchRepository.GetByIdAsync(organizationId, request.BranchId, ct);
            if (branch is null)
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                return Result<VendorReturnDto>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
            }

            if (!branch.IsActive)
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                return Result<VendorReturnDto>.Failure(
                    ErrorCode.VALIDATION_ERROR,
                    ErrorMessages.ValidationError,
                    [new ApiErrorDetailDto("branch_id", "Target branch is inactive.")]);
            }

            var lineValidationResult = await ValidateDraftLinesAsync(
                organizationId,
                request.SupplierId,
                request.BranchId,
                normalizedLines,
                ct);
            if (!lineValidationResult.IsSuccess || lineValidationResult.Value is null)
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                return Result<VendorReturnDto>.Failure(
                    lineValidationResult.ErrorCode ?? ErrorCode.VALIDATION_ERROR,
                    lineValidationResult.ErrorMessage ?? ErrorMessages.ValidationError,
                    lineValidationResult.ErrorDetails);
            }

            var organization = await _organizationRepository.GetByIdAsync(organizationId, ct);
            if (organization is null)
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                return Result<VendorReturnDto>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
            }

            DateOnly businessDate = _dateTimeProvider.GetOrganizationBusinessDate(organization.TimeZoneId);
            string returnNo = await _vendorReturnRepository.GenerateNextReturnNoAsync(
                organizationId,
                request.BranchId,
                businessDate,
                ct);

            string resolvedHeaderReasonCode = normalizedHeaderReasonCode ?? normalizedLines[0].ReasonCode;
            DateTimeOffset now = _dateTimeProvider.UtcNow;

            var vendorReturn = VendorReturn.CreateDraft(
                organizationId: organizationId,
                supplierId: request.SupplierId,
                branchId: request.BranchId,
                createdByEmployeeId: employeeId,
                returnNo: returnNo,
                reasonCode: resolvedHeaderReasonCode,
                idempotencyKey: idempotencyKey,
                note: normalizedNote,
                createdAt: now);

            foreach (var validatedLine in lineValidationResult.Value)
            {
                vendorReturn.AddLine(VendorReturnLine.Create(
                    organizationId: organizationId,
                    vendorReturnId: vendorReturn.VendorReturnId,
                    branchId: request.BranchId,
                    purchaseOrderLineId: validatedLine.RequestLine.PurchaseOrderLineId,
                    productId: validatedLine.ProductId,
                    batchId: validatedLine.RequestLine.BatchId,
                    locationId: validatedLine.RequestLine.LocationId,
                    quantityBase: validatedLine.RequestLine.QuantityBase,
                    reasonCode: validatedLine.RequestLine.ReasonCode,
                    unitCostSnapshot: 0m));
            }

            await _vendorReturnRepository.AddAsync(vendorReturn, ct);
            await _unitOfWork.SaveChangesAsync(ct);

            var resultDto = await _vendorReturnRepository.GetByIdWithDetailsAsync(
                organizationId,
                vendorReturn.VendorReturnId,
                ct);
            if (resultDto is null)
            {
                throw new InvalidOperationException(
                    $"VendorReturn '{vendorReturn.VendorReturnId}' could not be reloaded after draft creation.");
            }

            await _auditLogger.LogAsync(
                action: CreateAuditAction,
                entitySchema: AuditSchema,
                entityName: AuditEntityName,
                entityId: vendorReturn.VendorReturnId,
                beforeData: null,
                afterData: resultDto,
                branchId: vendorReturn.BranchId,
                ct: ct);

            await _idempotencyService.PersistResponseAsync(
                CreateIdempotencyScope,
                idempotencyKey,
                request.BranchId,
                normalizedRequest,
                resultDto,
                ct);

            await _unitOfWork.CommitTransactionAsync(ct);
            return Result<VendorReturnDto>.Success(resultDto);
        }
        catch (Exception)
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            throw;
        }
    }

    /// <inheritdoc />
    public async Task<Result<VendorReturnDto>> UpdateDraftAsync(
        Guid vendorReturnId,
        VendorReturnPatchRequest request,
        CancellationToken ct = default)
    {
        if (_runtimeModeProvider.CurrentMode != ErpRuntimeMode.BranchLocal)
        {
            return Result<VendorReturnDto>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
        }

        var writeAccessFailure = ValidatePurchasingOperationsActor<VendorReturnDto>(out Guid organizationId, out _);
        if (writeAccessFailure is not null)
        {
            return writeAccessFailure;
        }

        var validationErrors = PurchaseReceivingAndVendorReturnValidators.ValidatePatchVendorReturn(request);
        if (validationErrors.Count > 0)
        {
            return Result<VendorReturnDto>.Failure(
                ErrorCode.VALIDATION_ERROR,
                ErrorMessages.ValidationError,
                validationErrors);
        }

        if (vendorReturnId == Guid.Empty)
        {
            return Result<VendorReturnDto>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
        }

        string idempotencyKey = request.IdempotencyKey!.Trim();
        string? normalizedReasonCode = request.ReasonCode is null ? null : request.ReasonCode.Trim();
        string? normalizedNote = request.Note is null ? null : NormalizeOptionalNote(request.Note);
        // Track explicit Note presence separately so clearing Note ("" -> null) hashes differently from omitting Note (null).
        bool hasExplicitNote = request.Note is not null;
        IReadOnlyList<VendorReturnLineRequest>? normalizedLines = request.Lines is null
            ? null
            : NormalizeRequestLines(request.Lines);

        var idempotencyPayload = new
        {
            VendorReturnId = vendorReturnId,
            ReasonCode = normalizedReasonCode,
            HasExplicitNote = hasExplicitNote,
            Note = normalizedNote,
            Lines = normalizedLines,
            IdempotencyKey = idempotencyKey
        };

        for (int attempt = 1; ; attempt++)
        {
            await _unitOfWork.BeginTransactionAsync(ct);
            try
            {
                var vendorReturn = await _vendorReturnRepository.GetByIdForUpdateAsync(
                    organizationId,
                    vendorReturnId,
                    ct);
                if (vendorReturn is null)
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return Result<VendorReturnDto>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
                }

                var branchBoundaryFailure = ValidateBranchAccessAndEnrollment<VendorReturnDto>(vendorReturn.BranchId);
                if (branchBoundaryFailure is not null)
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return branchBoundaryFailure;
                }

                var idempotencyFailureOrReplay = await CheckIdempotencyAsync<object, VendorReturnDto>(
                    UpdateIdempotencyScope,
                    idempotencyKey,
                    vendorReturn.BranchId,
                    idempotencyPayload,
                    ct);
                if (idempotencyFailureOrReplay is not null)
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return idempotencyFailureOrReplay;
                }

                if (vendorReturn.Status != VendorReturnStatus.DRAFT)
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return Result<VendorReturnDto>.Failure(
                        ErrorCode.INVALID_STATE_TRANSITION,
                        ErrorMessages.InvalidStateTransition);
                }

                var beforeData = CreateBeforeVendorReturnSnapshot(vendorReturn);
                string resolvedReasonCode = normalizedReasonCode ?? vendorReturn.ReasonCode;
                string? resolvedNote = hasExplicitNote ? normalizedNote : vendorReturn.Note;

                if (normalizedLines is not null)
                {
                    var lineValidationResult = await ValidateDraftLinesAsync(
                        organizationId,
                        vendorReturn.SupplierId,
                        vendorReturn.BranchId,
                        normalizedLines,
                        ct);
                    if (!lineValidationResult.IsSuccess || lineValidationResult.Value is null)
                    {
                        await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                        return Result<VendorReturnDto>.Failure(
                            lineValidationResult.ErrorCode ?? ErrorCode.VALIDATION_ERROR,
                            lineValidationResult.ErrorMessage ?? ErrorMessages.ValidationError,
                            lineValidationResult.ErrorDetails);
                    }

                    var replacementLines = lineValidationResult.Value
                        .Select(validatedLine => VendorReturnLine.Create(
                            organizationId: organizationId,
                            vendorReturnId: vendorReturn.VendorReturnId,
                            branchId: vendorReturn.BranchId,
                            purchaseOrderLineId: validatedLine.RequestLine.PurchaseOrderLineId,
                            productId: validatedLine.ProductId,
                            batchId: validatedLine.RequestLine.BatchId,
                            locationId: validatedLine.RequestLine.LocationId,
                            quantityBase: validatedLine.RequestLine.QuantityBase,
                            reasonCode: validatedLine.RequestLine.ReasonCode,
                            unitCostSnapshot: 0m))
                        .ToList();

                    // Mark existing tracked lines Deleted before replacing the aggregate's collection so
                    // EF Core issues DELETE + INSERT instead of attempting to null out a non-nullable FK.
                    _vendorReturnRepository.RemoveLines(vendorReturn.Lines.ToArray());
                    vendorReturn.UpdateDraftHeaderAndLines(resolvedReasonCode, resolvedNote, replacementLines);
                }
                else
                {
                    vendorReturn.UpdateDraftHeaderAndLines(
                        resolvedReasonCode,
                        resolvedNote,
                        vendorReturn.Lines.ToArray());
                }

                await _unitOfWork.SaveChangesAsync(ct);

                var resultDto = await _vendorReturnRepository.GetByIdWithDetailsAsync(
                    organizationId,
                    vendorReturn.VendorReturnId,
                    ct);
                if (resultDto is null)
                {
                    throw new InvalidOperationException(
                        $"VendorReturn '{vendorReturn.VendorReturnId}' could not be reloaded after draft update.");
                }

                await _auditLogger.LogAsync(
                    action: UpdateAuditAction,
                    entitySchema: AuditSchema,
                    entityName: AuditEntityName,
                    entityId: vendorReturn.VendorReturnId,
                    beforeData: beforeData,
                    afterData: resultDto,
                    branchId: vendorReturn.BranchId,
                    ct: ct);

                await _idempotencyService.PersistResponseAsync<object, VendorReturnDto>(
                    UpdateIdempotencyScope,
                    idempotencyKey,
                    vendorReturn.BranchId,
                    idempotencyPayload,
                    resultDto,
                    ct);

                await _unitOfWork.CommitTransactionAsync(ct);
                return Result<VendorReturnDto>.Success(resultDto);
            }
            catch (Exception exception) when (attempt < MaxConcurrencyRetryAttempts && IsTransientConcurrencyException(exception))
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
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
    public async Task<Result<VendorReturnDto>> CancelAsync(
        Guid vendorReturnId,
        CancelVendorReturnRequest request,
        CancellationToken ct = default)
    {
        if (_runtimeModeProvider.CurrentMode != ErpRuntimeMode.BranchLocal)
        {
            return Result<VendorReturnDto>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
        }

        var writeAccessFailure = ValidatePurchasingOperationsActor<VendorReturnDto>(out Guid organizationId, out _);
        if (writeAccessFailure is not null)
        {
            return writeAccessFailure;
        }

        var validationErrors = PurchaseReceivingAndVendorReturnValidators.ValidateCancelVendorReturn(request);
        if (validationErrors.Count > 0)
        {
            return Result<VendorReturnDto>.Failure(
                ErrorCode.VALIDATION_ERROR,
                ErrorMessages.ValidationError,
                validationErrors);
        }

        if (vendorReturnId == Guid.Empty)
        {
            return Result<VendorReturnDto>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
        }

        string idempotencyKey = request.IdempotencyKey!.Trim();
        string? normalizedReasonCode = string.IsNullOrWhiteSpace(request.ReasonCode)
            ? null
            : request.ReasonCode.Trim();
        string? normalizedNote = NormalizeOptionalNote(request.Note);

        var idempotencyPayload = new
        {
            VendorReturnId = vendorReturnId,
            ReasonCode = normalizedReasonCode,
            Note = normalizedNote,
            IdempotencyKey = idempotencyKey
        };

        for (int attempt = 1; ; attempt++)
        {
            await _unitOfWork.BeginTransactionAsync(ct);
            try
            {
                var vendorReturn = await _vendorReturnRepository.GetByIdForUpdateAsync(
                    organizationId,
                    vendorReturnId,
                    ct);
                if (vendorReturn is null)
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return Result<VendorReturnDto>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
                }

                var branchBoundaryFailure = ValidateBranchAccessAndEnrollment<VendorReturnDto>(vendorReturn.BranchId);
                if (branchBoundaryFailure is not null)
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return branchBoundaryFailure;
                }

                var idempotencyFailureOrReplay = await CheckIdempotencyAsync<object, VendorReturnDto>(
                    CancelIdempotencyScope,
                    idempotencyKey,
                    vendorReturn.BranchId,
                    idempotencyPayload,
                    ct);
                if (idempotencyFailureOrReplay is not null)
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return idempotencyFailureOrReplay;
                }

                if (vendorReturn.Status != VendorReturnStatus.DRAFT)
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return Result<VendorReturnDto>.Failure(
                        ErrorCode.INVALID_STATE_TRANSITION,
                        ErrorMessages.InvalidStateTransition);
                }

                var beforeData = CreateBeforeVendorReturnSnapshot(vendorReturn);
                vendorReturn.Cancel();

                await _unitOfWork.SaveChangesAsync(ct);

                var resultDto = await _vendorReturnRepository.GetByIdWithDetailsAsync(
                    organizationId,
                    vendorReturn.VendorReturnId,
                    ct);
                if (resultDto is null)
                {
                    throw new InvalidOperationException(
                        $"VendorReturn '{vendorReturn.VendorReturnId}' could not be reloaded after cancellation.");
                }

                object afterData = normalizedReasonCode is not null || normalizedNote is not null
                    ? new
                    {
                        vendor_return = resultDto,
                        cancellation_reason_code = normalizedReasonCode,
                        cancellation_note = normalizedNote
                    }
                    : resultDto;

                await _auditLogger.LogAsync(
                    action: CancelAuditAction,
                    entitySchema: AuditSchema,
                    entityName: AuditEntityName,
                    entityId: vendorReturn.VendorReturnId,
                    beforeData: beforeData,
                    afterData: afterData,
                    branchId: vendorReturn.BranchId,
                    ct: ct);

                await _idempotencyService.PersistResponseAsync<object, VendorReturnDto>(
                    CancelIdempotencyScope,
                    idempotencyKey,
                    vendorReturn.BranchId,
                    idempotencyPayload,
                    resultDto,
                    ct);

                await _unitOfWork.CommitTransactionAsync(ct);
                return Result<VendorReturnDto>.Success(resultDto);
            }
            catch (Exception exception) when (attempt < MaxConcurrencyRetryAttempts && IsTransientConcurrencyException(exception))
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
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
    public async Task<Result<VendorReturnDto>> PostAsync(
        Guid vendorReturnId,
        PostVendorReturnRequest request,
        CancellationToken ct = default)
    {
        if (_runtimeModeProvider.CurrentMode != ErpRuntimeMode.BranchLocal)
        {
            return Result<VendorReturnDto>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
        }

        var writeAccessFailure = ValidatePurchasingOperationsActor<VendorReturnDto>(out Guid organizationId, out Guid employeeId);
        if (writeAccessFailure is not null)
        {
            return writeAccessFailure;
        }

        var validationErrors = PurchaseReceivingAndVendorReturnValidators.ValidatePostVendorReturn(request);
        if (validationErrors.Count > 0)
        {
            return Result<VendorReturnDto>.Failure(
                ErrorCode.VALIDATION_ERROR,
                ErrorMessages.ValidationError,
                validationErrors);
        }

        if (vendorReturnId == Guid.Empty)
        {
            return Result<VendorReturnDto>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
        }

        string idempotencyKey = request.IdempotencyKey!.Trim();
        var idempotencyPayload = new
        {
            VendorReturnId = vendorReturnId,
            IdempotencyKey = idempotencyKey
        };

        for (int attempt = 1; ; attempt++)
        {
            await _unitOfWork.BeginTransactionAsync(ct);
            try
            {
                var vendorReturn = await _vendorReturnRepository.GetByIdForUpdateAsync(
                    organizationId,
                    vendorReturnId,
                    ct);
                if (vendorReturn is null)
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return Result<VendorReturnDto>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
                }

                var branchBoundaryFailure = ValidateBranchAccessAndEnrollment<VendorReturnDto>(vendorReturn.BranchId);
                if (branchBoundaryFailure is not null)
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return branchBoundaryFailure;
                }

                var idempotencyFailureOrReplay = await CheckIdempotencyAsync<object, VendorReturnDto>(
                    PostIdempotencyScope,
                    idempotencyKey,
                    vendorReturn.BranchId,
                    idempotencyPayload,
                    ct);
                if (idempotencyFailureOrReplay is not null)
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return idempotencyFailureOrReplay;
                }

                if (vendorReturn.Status != VendorReturnStatus.DRAFT || vendorReturn.Lines.Count == 0)
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return Result<VendorReturnDto>.Failure(
                        ErrorCode.INVALID_STATE_TRANSITION,
                        ErrorMessages.InvalidStateTransition);
                }

                var orderedLines = vendorReturn.Lines
                    .OrderBy(line => line.VendorReturnLineId)
                    .ToList();

                // Lock referenced PURCHASE_ORDER_LINE rows in ascending po_line_id order before checking
                // cumulative tuple eligibility and before locking STOCK_BALANCE rows (prevents over-return races).
                var distinctPoLineIds = orderedLines
                    .Select(line => line.PurchaseOrderLineId)
                    .Distinct()
                    .OrderBy(id => id)
                    .ToArray();

                await _vendorReturnRepository.LockPurchaseOrderLinesForUpdateAsync(
                    organizationId,
                    distinctPoLineIds,
                    ct);

                // Re-verify tuple eligibility at post time under the PO line locks because another vendor return may have posted.
                var tupleKeys = orderedLines
                    .Select(line => (line.PurchaseOrderLineId, line.BatchId, line.LocationId))
                    .Distinct()
                    .ToArray();

                var eligibilityByTuple = await _vendorReturnRepository.GetCumulativeReceivedAndReturnedByTupleAsync(
                    organizationId,
                    vendorReturn.BranchId,
                    tupleKeys,
                    ct) ?? new Dictionary<(Guid PoLineId, Guid BatchId, Guid LocationId), TupleReturnEligibilityFact>();

                var cumulativeRequestedByTuple = new Dictionary<(Guid PoLineId, Guid BatchId, Guid LocationId), decimal>();
                for (int i = 0; i < orderedLines.Count; i++)
                {
                    var line = orderedLines[i];
                    var tupleKey = (line.PurchaseOrderLineId, line.BatchId, line.LocationId);
                    decimal cumulativeRequested = cumulativeRequestedByTuple.GetValueOrDefault(tupleKey) + line.QuantityBase;
                    cumulativeRequestedByTuple[tupleKey] = cumulativeRequested;

                    decimal returnableQtyBase = eligibilityByTuple.TryGetValue(tupleKey, out var fact)
                        ? fact.ReturnableQtyBase
                        : 0m;

                    if (cumulativeRequested > returnableQtyBase)
                    {
                        await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                        return Result<VendorReturnDto>.Failure(
                            ErrorCode.VALIDATION_ERROR,
                            ErrorMessages.ValidationError,
                            [new ApiErrorDetailDto(
                                $"lines[{i}].quantity_base",
                                "Returned quantity exceeds remaining eligible received quantity for the (purchase_order_line_id, batch_id, location_id) tuple.")]);
                    }
                }

                var organization = await _organizationRepository.GetByIdAsync(organizationId, ct);
                if (organization is null)
                {
                    await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    return Result<VendorReturnDto>.Failure(ErrorCode.NOT_FOUND, ErrorMessages.NotFound);
                }

                var distinctProductIds = orderedLines.Select(line => line.ProductId).Distinct().ToArray();
                var activeBaseUomsByProductId = (await _productUomRepository.GetActiveBaseUomsByProductIdsAsync(
                        organizationId,
                        distinctProductIds,
                        ct) ?? Array.Empty<ProductUom>())
                    .Where(uom => uom.IsBase && uom.IsActive && uom.ConversionToBase == 1m)
                    .GroupBy(uom => uom.ProductId)
                    .ToDictionary(group => group.Key, group => group.First());

                foreach (var productId in distinctProductIds)
                {
                    if (!activeBaseUomsByProductId.ContainsKey(productId))
                    {
                        await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                        return Result<VendorReturnDto>.Failure(
                            ErrorCode.CONFLICT,
                            ErrorMessages.InvalidBaseUomInvariant);
                    }
                }

                var distinctBatchIds = orderedLines.Select(line => line.BatchId).Distinct().ToArray();
                var batchesById = await _inventoryBatchRepository.GetByIdsAsync(organizationId, distinctBatchIds, ct)
                    ?? new Dictionary<Guid, InventoryBatch>();

                foreach (var batchId in distinctBatchIds)
                {
                    if (!batchesById.ContainsKey(batchId))
                    {
                        throw new InvalidOperationException(
                            $"InventoryBatch '{batchId}' referenced by VendorReturn '{vendorReturn.VendorReturnId}' was not found.");
                    }
                }

                // Lock STOCK_BALANCE rows deterministically by (LocationId ASC, BatchId ASC) to avoid 40P01 deadlocks.
                DateTimeOffset now = _dateTimeProvider.UtcNow;
                var orderedBalanceKeys = orderedLines
                    .Select(line => (line.LocationId, line.BatchId))
                    .Distinct()
                    .OrderBy(key => key.LocationId)
                    .ThenBy(key => key.BatchId)
                    .ToArray();

                var lockedBalances = await _stockBalanceRepository.GetOrCreateForUpdateBatchAsync(
                    organizationId,
                    orderedBalanceKeys,
                    now,
                    ct) ?? new Dictionary<(Guid LocationId, Guid BatchId), StockBalance>();

                // Capture before-mutation snapshot prior to updating line unit costs or posting status.
                var beforeData = CreateBeforeVendorReturnSnapshot(vendorReturn);

                foreach (var line in orderedLines)
                {
                    if (!lockedBalances.TryGetValue((line.LocationId, line.BatchId), out var stockBalance)
                        || stockBalance.OnHandQtyBase < line.QuantityBase)
                    {
                        await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                        return Result<VendorReturnDto>.Failure(ErrorCode.OUT_OF_STOCK, ErrorMessages.OutOfStock);
                    }

                    decimal unitCost = stockBalance.ApplyOutgoingStock(line.QuantityBase, now);
                    line.SetUnitCostSnapshot(unitCost);
                }

                DateOnly businessDate = _dateTimeProvider.GetOrganizationBusinessDate(organization.TimeZoneId);
                string txnNo = await _vendorReturnRepository.GenerateNextReturnTxnNoAsync(
                    organizationId,
                    vendorReturn.BranchId,
                    businessDate,
                    ct);

                var inventoryTxn = InventoryTxn.CreateDraft(
                    organizationId: organizationId,
                    branchId: vendorReturn.BranchId,
                    transactionNo: txnNo,
                    transactionType: InventoryTransactionType.VENDOR_RETURN_OUT,
                    idempotencyKey: idempotencyKey,
                    createdByEmployeeId: employeeId,
                    now: now,
                    reasonCode: vendorReturn.ReasonCode,
                    note: vendorReturn.Note,
                    vendorReturnId: vendorReturn.VendorReturnId);

                foreach (var line in orderedLines)
                {
                    var baseUom = activeBaseUomsByProductId[line.ProductId];
                    inventoryTxn.AddLine(
                        productId: line.ProductId,
                        locationId: line.LocationId,
                        batchId: line.BatchId,
                        productUomId: baseUom.ProductUomId,
                        enteredQty: line.QuantityBase,
                        conversionSnapshot: 1m,
                        quantityDeltaBase: -line.QuantityBase,
                        unitCostBase: line.UnitCostSnapshot,
                        salesOrderLineId: null,
                        salesReturnLineId: null,
                        purchaseOrderLineId: null,
                        vendorReturnLineId: line.VendorReturnLineId);
                }

                // Flush DRAFT inventoryTxn + updated DRAFT VENDOR_RETURN_LINE unit costs before transitioning
                // headers to POSTED so PostgreSQL immutability triggers validate DRAFT parent status cleanly.
                await _inventoryTxnRepository.AddAsync(inventoryTxn, ct);
                await _unitOfWork.SaveChangesAsync(ct);

                inventoryTxn.Post(now);
                vendorReturn.Post(now);
                await _unitOfWork.SaveChangesAsync(ct);

                var resultDto = await _vendorReturnRepository.GetByIdWithDetailsAsync(
                    organizationId,
                    vendorReturn.VendorReturnId,
                    ct);
                if (resultDto is null)
                {
                    throw new InvalidOperationException(
                        $"VendorReturn '{vendorReturn.VendorReturnId}' could not be reloaded after posting.");
                }

                Guid auditLogId = await _auditLogger.LogWithIdAsync(
                    action: PostAuditAction,
                    entitySchema: AuditSchema,
                    entityName: AuditEntityName,
                    entityId: vendorReturn.VendorReturnId,
                    beforeData: beforeData,
                    afterData: resultDto,
                    branchId: vendorReturn.BranchId,
                    ct: ct);

                await _outboxService.EnqueueAsync(
                    PostOutboxTopic,
                    vendorReturn.BranchId,
                    resultDto,
                    ct: ct);

                var syncPayloadV1 = BuildPostSyncPayload(
                    vendorReturn,
                    orderedLines,
                    inventoryTxn,
                    batchesById,
                    auditLogId,
                    now,
                    beforeData,
                    resultDto);

                await _syncOutboxWriter.EnqueueAsync(
                    vendorReturn.BranchId,
                    SyncOperationType.POST_VENDOR_RETURN,
                    vendorReturn.VendorReturnId,
                    syncPayloadV1,
                    payloadVersion: SyncPayloadVersions.SupportedPayloadVersion,
                    ct: ct);

                await _idempotencyService.PersistResponseAsync<object, VendorReturnDto>(
                    PostIdempotencyScope,
                    idempotencyKey,
                    vendorReturn.BranchId,
                    idempotencyPayload,
                    resultDto,
                    ct);

                await _unitOfWork.CommitTransactionAsync(ct);
                return Result<VendorReturnDto>.Success(resultDto);
            }
            catch (Exception exception) when (attempt < MaxConcurrencyRetryAttempts && IsTransientConcurrencyException(exception))
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                await Task.Delay(Random.Shared.Next(15, 50) * attempt, ct);
            }
            catch (Exception)
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                throw;
            }
        }
    }

    private Result<T>? ValidatePurchasingReadAccess<T>(out Guid organizationId)
    {
        organizationId = Guid.Empty;

        if (!_tenantContext.IsTenantBound
            || !_tenantContext.OrganizationId.HasValue
            || _tenantContext.OrganizationId.Value == Guid.Empty)
        {
            return Result<T>.Failure(ErrorCode.UNAUTHORIZED, ErrorMessages.Unauthorized);
        }

        if (!HasPurchasingOperationalRole())
        {
            return Result<T>.Failure(ErrorCode.FORBIDDEN, ErrorMessages.Forbidden);
        }

        organizationId = _tenantContext.OrganizationId.Value;
        return null;
    }

    private Result<T>? ValidatePurchasingOperationsActor<T>(out Guid organizationId, out Guid employeeId)
    {
        organizationId = Guid.Empty;
        employeeId = Guid.Empty;

        if (!_tenantContext.IsTenantBound
            || !_tenantContext.OrganizationId.HasValue
            || _tenantContext.OrganizationId.Value == Guid.Empty)
        {
            return Result<T>.Failure(ErrorCode.UNAUTHORIZED, ErrorMessages.Unauthorized);
        }

        if (!_currentUser.EmployeeId.HasValue
            || _currentUser.EmployeeId.Value == Guid.Empty
            || !HasPurchasingOperationalRole())
        {
            return Result<T>.Failure(ErrorCode.FORBIDDEN, ErrorMessages.Forbidden);
        }

        organizationId = _tenantContext.OrganizationId.Value;
        employeeId = _currentUser.EmployeeId.Value;
        return null;
    }

    private bool HasPurchasingOperationalRole() =>
        string.Equals(_currentUser.Role, UserRole.Admin.ToString(), StringComparison.Ordinal)
        || string.Equals(_currentUser.Role, UserRole.Pharmacist.ToString(), StringComparison.Ordinal);

    private Result<T>? ValidateBranchAccessAndEnrollment<T>(Guid branchId)
    {
        if (!_currentUser.CanAccessBranch(branchId))
        {
            return Result<T>.Failure(ErrorCode.FORBIDDEN_BRANCH, ErrorMessages.ForbiddenBranch);
        }

        if (_runtimeModeProvider.EnrolledBranchId.HasValue
            && _runtimeModeProvider.EnrolledBranchId.Value != Guid.Empty
            && branchId != _runtimeModeProvider.EnrolledBranchId.Value)
        {
            return Result<T>.Failure(ErrorCode.FORBIDDEN_BRANCH, ErrorMessages.ForbiddenBranch);
        }

        return null;
    }

    private async Task<Result<VendorReturnDto>?> CheckIdempotencyAsync<TRequest, TResponse>(
        string operationScope,
        string idempotencyKey,
        Guid branchId,
        TRequest payload,
        CancellationToken ct) where TResponse : class
    {
        try
        {
            var idempotencyResult = await _idempotencyService.CheckAsync<TRequest, VendorReturnDto>(
                operationScope,
                idempotencyKey,
                branchId,
                payload,
                ct);

            if (idempotencyResult.IsReplay && idempotencyResult.ReplayedResponse is not null)
            {
                return Result<VendorReturnDto>.Success(idempotencyResult.ReplayedResponse);
            }

            return null;
        }
        catch (IntegrationDomainException exception) when (string.Equals(exception.Message, "IDEMPOTENCY_MISMATCH", StringComparison.OrdinalIgnoreCase))
        {
            return Result<VendorReturnDto>.Failure(
                ErrorCode.IDEMPOTENCY_MISMATCH,
                ErrorMessages.IdempotencyMismatch);
        }
    }

    private async Task<Result<List<ValidatedDraftLine>>> ValidateDraftLinesAsync(
        Guid organizationId,
        Guid supplierId,
        Guid branchId,
        IReadOnlyList<VendorReturnLineRequest> lines,
        CancellationToken ct)
    {
        var poLineIds = lines.Select(line => line.PurchaseOrderLineId).Distinct().ToArray();
        var locationIds = lines.Select(line => line.LocationId).Distinct().ToArray();
        var batchIds = lines.Select(line => line.BatchId).Distinct().ToArray();
        var tupleKeys = lines
            .Select(line => (line.PurchaseOrderLineId, line.BatchId, line.LocationId))
            .Distinct()
            .ToArray();

        var poLineContextById = await _vendorReturnRepository.GetPurchaseOrderLineReturnContextAsync(
            organizationId,
            poLineIds,
            ct) ?? new Dictionary<Guid, PurchaseOrderLineReturnContext>();

        var locationsById = (await _inventoryLocationRepository.GetByIdsAsync(
                organizationId,
                branchId,
                locationIds,
                ct) ?? Array.Empty<InventoryLocation>())
            .ToDictionary(location => location.LocationId);

        var batchesById = await _inventoryBatchRepository.GetByIdsAsync(
            organizationId,
            batchIds,
            ct) ?? new Dictionary<Guid, InventoryBatch>();

        var eligibilityByTuple = await _vendorReturnRepository.GetCumulativeReceivedAndReturnedByTupleAsync(
            organizationId,
            branchId,
            tupleKeys,
            ct) ?? new Dictionary<(Guid PoLineId, Guid BatchId, Guid LocationId), TupleReturnEligibilityFact>();

        var validatedLines = new List<ValidatedDraftLine>(lines.Count);
        var requestedByTuple = new Dictionary<(Guid PoLineId, Guid BatchId, Guid LocationId), decimal>();

        for (int i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            string prefix = $"lines[{i}]";

            if (!poLineContextById.TryGetValue(line.PurchaseOrderLineId, out var poLine)
                || poLine.SupplierId != supplierId
                || poLine.BranchId != branchId)
            {
                return Result<List<ValidatedDraftLine>>.Failure(
                    ErrorCode.VALIDATION_ERROR,
                    ErrorMessages.ValidationError,
                    [new ApiErrorDetailDto(
                        $"{prefix}.purchase_order_line_id",
                        "Purchase order line was not found for the specified supplier and branch.")]);
            }

            if (!locationsById.TryGetValue(line.LocationId, out var location) || !location.IsActive)
            {
                return Result<List<ValidatedDraftLine>>.Failure(
                    ErrorCode.VALIDATION_ERROR,
                    ErrorMessages.ValidationError,
                    [new ApiErrorDetailDto(
                        $"{prefix}.location_id",
                        "Target inventory location was not found or is inactive in this branch.")]);
            }

            if (!batchesById.TryGetValue(line.BatchId, out var batch) || batch.ProductId != poLine.ProductId)
            {
                return Result<List<ValidatedDraftLine>>.Failure(
                    ErrorCode.VALIDATION_ERROR,
                    ErrorMessages.ValidationError,
                    [new ApiErrorDetailDto(
                        $"{prefix}.batch_id",
                        "Inventory batch was not found for the purchase order line product.")]);
            }

            decimal normalizedQtyBase = Math.Round(line.QuantityBase, 4, MidpointRounding.AwayFromZero);
            var tupleKey = (line.PurchaseOrderLineId, line.BatchId, line.LocationId);
            decimal cumulativeRequested = requestedByTuple.GetValueOrDefault(tupleKey) + normalizedQtyBase;
            requestedByTuple[tupleKey] = cumulativeRequested;

            decimal returnableQtyBase = eligibilityByTuple.TryGetValue(tupleKey, out var fact)
                ? fact.ReturnableQtyBase
                : 0m;

            if (cumulativeRequested > returnableQtyBase)
            {
                return Result<List<ValidatedDraftLine>>.Failure(
                    ErrorCode.VALIDATION_ERROR,
                    ErrorMessages.ValidationError,
                    [new ApiErrorDetailDto(
                        $"{prefix}.quantity_base",
                        "Requested return quantity exceeds remaining eligible received quantity for this purchase order line, batch, and location.")]);
            }

            validatedLines.Add(new ValidatedDraftLine(line, poLine.ProductId));
        }

        return Result<List<ValidatedDraftLine>>.Success(validatedLines);
    }

    private static IReadOnlyList<VendorReturnLineRequest> NormalizeRequestLines(
        IReadOnlyList<VendorReturnLineRequest> lines) =>
        lines.Select(line => line with
        {
            QuantityBase = Math.Round(line.QuantityBase, 4, MidpointRounding.AwayFromZero),
            ReasonCode = line.ReasonCode.Trim()
        }).ToArray();

    private static string? NormalizeOptionalNote(string? note) =>
        string.IsNullOrWhiteSpace(note) ? null : note.Trim();

    private static object CreateBeforeVendorReturnSnapshot(VendorReturn vendorReturn) =>
        new
        {
            vendorReturn.VendorReturnId,
            vendorReturn.OrganizationId,
            vendorReturn.SupplierId,
            vendorReturn.BranchId,
            vendorReturn.CreatedByEmployeeId,
            vendorReturn.ReturnNo,
            vendorReturn.Status,
            vendorReturn.ReasonCode,
            vendorReturn.Note,
            vendorReturn.IdempotencyKey,
            vendorReturn.RowVersion,
            vendorReturn.CreatedAt,
            vendorReturn.PostedAt,
            Lines = vendorReturn.Lines
                .OrderBy(line => line.VendorReturnLineId)
                .Select(line => new
                {
                    line.VendorReturnLineId,
                    line.PurchaseOrderLineId,
                    line.ProductId,
                    line.BatchId,
                    line.LocationId,
                    line.QuantityBase,
                    line.UnitCostSnapshot,
                    line.ReasonCode
                })
                .ToList()
        };

    private PostVendorReturnSyncPayloadV1 BuildPostSyncPayload(
        VendorReturn vendorReturn,
        IReadOnlyList<VendorReturnLine> orderedLines,
        InventoryTxn inventoryTxn,
        IReadOnlyDictionary<Guid, InventoryBatch> batchesById,
        Guid auditLogId,
        DateTimeOffset now,
        object beforeData,
        VendorReturnDto afterData)
    {
        var vendorReturnLineFacts = orderedLines
            .Select(line => new SyncVendorReturnLineFactV1(
                VendorReturnLineId: line.VendorReturnLineId,
                PurchaseOrderLineId: line.PurchaseOrderLineId,
                ProductId: line.ProductId,
                BatchId: line.BatchId,
                LocationId: line.LocationId,
                QuantityBase: line.QuantityBase,
                UnitCostSnapshot: line.UnitCostSnapshot,
                ReasonCode: line.ReasonCode))
            .ToList();

        var vendorReturnFact = new SyncVendorReturnFactV1(
            VendorReturnId: vendorReturn.VendorReturnId,
            OrganizationId: vendorReturn.OrganizationId,
            SupplierId: vendorReturn.SupplierId,
            BranchId: vendorReturn.BranchId,
            CreatedByEmployeeId: vendorReturn.CreatedByEmployeeId,
            ReturnNo: vendorReturn.ReturnNo,
            Status: vendorReturn.Status,
            ReasonCode: vendorReturn.ReasonCode,
            Note: vendorReturn.Note,
            IdempotencyKey: vendorReturn.IdempotencyKey,
            CreatedAt: vendorReturn.CreatedAt,
            PostedAt: vendorReturn.PostedAt ?? now,
            Lines: vendorReturnLineFacts);

        var txnLineFacts = inventoryTxn.Lines
            .OrderBy(line => line.InventoryTxnLineId)
            .Select(line =>
            {
                if (!batchesById.TryGetValue(line.BatchId, out var batch)
                    || string.IsNullOrWhiteSpace(batch.BatchNumber))
                {
                    throw new InvalidOperationException(
                        $"InventoryBatch '{line.BatchId}' for VENDOR_RETURN_OUT line was not resolved.");
                }

                return new SyncInventoryTxnLineFactV1(
                    InventoryTxnLineId: line.InventoryTxnLineId,
                    ProductId: line.ProductId,
                    LocationId: line.LocationId,
                    BatchId: line.BatchId,
                    BatchNumber: batch.BatchNumber,
                    ManufacturedOn: batch.ManufacturedOn,
                    ExpiresOn: batch.ExpiresOn,
                    ProductUomId: line.ProductUomId,
                    EnteredQty: line.EnteredQty,
                    ConversionSnapshot: line.ConversionSnapshot,
                    QuantityDeltaBase: line.QuantityDeltaBase,
                    UnitCostBase: line.UnitCostBase,
                    SalesOrderLineId: line.SalesOrderLineId,
                    SalesReturnLineId: line.SalesReturnLineId,
                    PurchaseOrderLineId: line.PurchaseOrderLineId,
                    VendorReturnLineId: line.VendorReturnLineId);
            })
            .ToList();

        var txnFact = new SyncInventoryTxnFactV1(
            InventoryTxnId: inventoryTxn.InventoryTxnId,
            OrganizationId: inventoryTxn.OrganizationId,
            BranchId: inventoryTxn.BranchId,
            TransactionNo: inventoryTxn.TransactionNo,
            TransactionType: inventoryTxn.TransactionType,
            Status: inventoryTxn.Status,
            ReasonCode: inventoryTxn.ReasonCode,
            Note: inventoryTxn.Note,
            IdempotencyKey: inventoryTxn.IdempotencyKey,
            CreatedByEmployeeId: inventoryTxn.CreatedByEmployeeId,
            ReversesInventoryTxnId: inventoryTxn.ReversesInventoryTxnId,
            SalesOrderId: inventoryTxn.SalesOrderId,
            SalesReturnId: inventoryTxn.SalesReturnId,
            CreatedAt: inventoryTxn.CreatedAt,
            PostedAt: inventoryTxn.PostedAt ?? now,
            Lines: txnLineFacts,
            PurchaseOrderId: inventoryTxn.PurchaseOrderId,
            VendorReturnId: inventoryTxn.VendorReturnId,
            SupplierInvoiceNo: inventoryTxn.SupplierInvoiceNo);

        var auditFact = new SyncAuditFactDto(
            AuditLogId: auditLogId,
            ActorUserId: _currentUser.UserId,
            ActorEmployeeId: _currentUser.EmployeeId,
            ActorType: _currentUser.IsAuthenticated ? AuditActorType.USER : AuditActorType.SYSTEM,
            Action: PostAuditAction,
            EntitySchema: AuditSchema,
            EntityName: AuditEntityName,
            EntityId: vendorReturn.VendorReturnId,
            SourcePromptId: null,
            TraceId: _currentUser.TraceId ?? string.Empty,
            CreatedAt: now,
            BeforeData: AuditLogger.SerializeAuditPayload(beforeData),
            AfterData: AuditLogger.SerializeAuditPayload(afterData));

        return new PostVendorReturnSyncPayloadV1(
            VendorReturn: vendorReturnFact,
            VendorReturnOutTxn: txnFact,
            Audit: auditFact);
    }

    private static bool IsTransientConcurrencyException(Exception exception)
    {
        for (var current = exception; current != null; current = current.InnerException)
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

    private sealed record ValidatedDraftLine(VendorReturnLineRequest RequestLine, Guid ProductId);
}

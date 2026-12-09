namespace PharmacyERP.Application.Features.Sync.DTOs;

/// <summary>
/// Single branch-originated offline operation submitted inside a <see cref="SyncOperationBatchRequest"/>.
/// Serializes strictly as <c>snake_case</c> with string-only enum values per <c>contracts/schemas/sync.json</c>.
/// </summary>
public sealed record SyncOperationItemRequest(
    Guid OperationId,
    long BranchSequence,
    SyncOperationType OperationType,
    int PayloadVersion,
    string PayloadHash,
    JsonElement Payload,
    DateTimeOffset CreatedAt);

/// <summary>
/// Ordered batch of branch-originated offline operations pushed from BranchLocal to Cloud
/// (<c>POST /api/v1/sync/operations</c>).
/// </summary>
public sealed record SyncOperationBatchRequest(
    Guid OrganizationId,
    Guid BranchId,
    IReadOnlyList<SyncOperationItemRequest> Operations);

/// <summary>
/// Per-operation ingestion outcome returned by Cloud in <see cref="SyncOperationBatchResponse"/>.
/// </summary>
public sealed record SyncOperationResultDto(
    Guid OperationId,
    long BranchSequence,
    SyncDeliveryOutcome Status,
    long? ExpectedNextSequence,
    string? ConflictCode,
    string? Message,
    IReadOnlyList<ApiErrorDetailDto> Details);

/// <summary>
/// Cloud response acknowledging per-operation sync ingestion outcomes and the branch's
/// highest contiguously applied sequence watermark.
/// </summary>
public sealed record SyncOperationBatchResponse(
    Guid OrganizationId,
    Guid BranchId,
    long HighestContiguousAppliedSequence,
    IReadOnlyList<SyncOperationResultDto> Results);

/// <summary>
/// Operator-authorized conflict retry request payload (<c>POST /api/v1/sync/operations/{operationId}/retry</c>).
/// </summary>
public sealed record RetrySyncOperationRequest(
    string Reason);

/// <summary>
/// Organization master record snapshot delivered in <see cref="SyncBootstrapResponse"/>.
/// </summary>
public sealed record OrganizationBootstrapDto(
    Guid OrganizationId,
    string OrganizationCode,
    string Name,
    string BaseCurrency,
    string TimeZoneId,
    AddressDto Address,
    bool IsActive,
    DateTimeOffset UpdatedAt);

/// <summary>
/// Branch master record snapshot delivered in <see cref="SyncBootstrapResponse"/>.
/// </summary>
public sealed record BranchBootstrapDto(
    Guid BranchId,
    Guid OrganizationId,
    string BranchCode,
    string Name,
    AddressDto Address,
    bool IsActive,
    DateTimeOffset UpdatedAt);

/// <summary>
/// Employee master record snapshot delivered in <see cref="SyncBootstrapResponse"/>.
/// </summary>
public sealed record BootstrapEmployeeDto(
    Guid EmployeeId,
    Guid OrganizationId,
    Guid BranchId,
    string EmployeeNo,
    string FullName,
    string? Email,
    string? Phone,
    string JobTitle,
    AddressDto Address,
    DateOnly HiredOn,
    bool IsActive,
    DateTimeOffset UpdatedAt);

/// <summary>
/// User account snapshot (including password hash and security stamp for offline BranchLocal authentication)
/// delivered in <see cref="SyncBootstrapResponse"/>.
/// </summary>
public sealed record BootstrapUserAccountDto(
    Guid UserId,
    Guid OrganizationId,
    Guid EmployeeId,
    string Username,
    string PasswordHash,
    Guid SecurityStamp,
    UserRole Role,
    BranchScope BranchScope,
    bool IsActive,
    DateTimeOffset UpdatedAt);

/// <summary>
/// Explicit user-to-branch access mapping delivered in <see cref="SyncBootstrapResponse"/>.
/// </summary>
public sealed record BootstrapUserBranchAccessDto(
    Guid OrganizationId,
    Guid UserId,
    Guid BranchId);

/// <summary>
/// Product category master snapshot delivered in <see cref="SyncBootstrapResponse"/>.
/// </summary>
public sealed record BootstrapCategoryDto(
    Guid CategoryId,
    Guid OrganizationId,
    Guid? ParentCategoryId,
    string Code,
    string Name,
    string? Description,
    bool IsActive,
    DateTimeOffset UpdatedAt);

/// <summary>
/// Product catalog master snapshot delivered in <see cref="SyncBootstrapResponse"/>.
/// </summary>
public sealed record BootstrapProductDto(
    Guid ProductId,
    Guid OrganizationId,
    Guid CategoryId,
    string Sku,
    string? Barcode,
    string Name,
    string? GenericName,
    string? BrandName,
    string BaseUomCode,
    decimal TaxRate,
    string? ImageUrl,
    bool LotTrackingRequired,
    int ExpiryAlertDays,
    bool IsActive,
    DateTimeOffset UpdatedAt);

/// <summary>
/// Product UOM conversion and pricing snapshot delivered in <see cref="SyncBootstrapResponse"/>.
/// </summary>
public sealed record BootstrapProductUomDto(
    Guid ProductUomId,
    Guid OrganizationId,
    Guid ProductId,
    string UomCode,
    string DisplayName,
    decimal ConversionToBase,
    decimal? SaleUnitPrice,
    bool IsBase,
    bool IsSellable,
    bool IsPurchasable,
    bool IsActive,
    DateTimeOffset UpdatedAt);

/// <summary>
/// Branch-scoped product reorder rule snapshot delivered in <see cref="SyncBootstrapResponse"/>.
/// </summary>
public sealed record BootstrapReorderRuleDto(
    Guid ReorderRuleId,
    Guid OrganizationId,
    Guid BranchId,
    Guid ProductId,
    decimal ReorderPointBase,
    decimal ReorderQuantityBase,
    decimal? MaxQuantityBase,
    bool IsActive,
    DateTimeOffset UpdatedAt);

/// <summary>
/// Branch-scoped inventory location snapshot delivered in <see cref="SyncBootstrapResponse"/>.
/// </summary>
public sealed record BootstrapLocationDto(
    Guid LocationId,
    Guid OrganizationId,
    Guid BranchId,
    string LocationCode,
    string Name,
    LocationType LocationType,
    bool IsSellable,
    bool IsActive,
    DateTimeOffset UpdatedAt);

/// <summary>
/// Organization-wide supplier master-data snapshot available to enrolled branches.
/// </summary>
public sealed record BootstrapSupplierDto(
    Guid SupplierId,
    Guid OrganizationId,
    string SupplierCode,
    string LegalName,
    string? TaxRegistrationNumber,
    string? ContactEmail,
    string? Phone,
    AddressDto Address,
    int DefaultLeadTimeDays,
    bool IsActive,
    long RowVersion,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

/// <summary>
/// Purchase-order line snapshot, including immutable cost and receipt progress snapshots.
/// </summary>
public sealed record BootstrapPurchaseOrderLineDto(
    Guid PoLineId,
    Guid OrganizationId,
    Guid PurchaseOrderId,
    Guid ProductId,
    Guid ProductUomId,
    decimal EnteredOrderedQty,
    decimal ConversionSnapshot,
    decimal OrderedQtyBase,
    decimal ReceivedQtyBase,
    decimal RejectedQtyBase,
    decimal CancelledQtyBase,
    decimal UnitCostEntered,
    decimal UnitCostBase,
    decimal DiscountAmount,
    decimal TaxRateSnapshot,
    decimal TaxAmount,
    decimal LineTotal,
    decimal AllocatedAdditionalCost,
    int MinRemainingShelfDays);

/// <summary>
/// Branch-scoped purchase-order snapshot delivered for offline receiving.
/// </summary>
public sealed record BootstrapPurchaseOrderDto(
    Guid PurchaseOrderId,
    Guid OrganizationId,
    Guid SupplierId,
    Guid BranchId,
    Guid CreatedByEmployeeId,
    string PoNo,
    PurchaseOrderStatus Status,
    DateOnly? ExpectedOn,
    string CurrencyCode,
    decimal Subtotal,
    decimal TaxTotal,
    decimal AdditionalCosts,
    decimal TotalAmount,
    decimal PaidAmount,
    PurchaseOrderPaymentStatus PaymentStatus,
    PurchaseOrderCreatedByType CreatedByType,
    string IdempotencyKey,
    DateTimeOffset? OrderedAt,
    long RowVersion,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    IReadOnlyList<BootstrapPurchaseOrderLineDto> Lines);

/// <summary>
/// Branch sequence and Cloud pull cursor watermarks delivered in <see cref="SyncBootstrapResponse"/>.
/// </summary>
public sealed record SyncBootstrapCursorDto(
    long LastIssuedSequence,
    long LastAppliedSequence,
    string LastAppliedCloudCursor,
    string CloudHighWaterCursor);

/// <summary>
/// Enrolled branch master-data bootstrap snapshot (<c>GET /api/v1/sync/bootstrap</c>).
/// Intentionally excludes stock balances, inventory batches, inventory transactions, and opening balances
/// because BranchLocal owns local stock mutations and pushes them upstream.
/// </summary>
public sealed record SyncBootstrapResponse(
    Guid OrganizationId,
    Guid BranchId,
    OrganizationBootstrapDto Organization,
    BranchBootstrapDto Branch,
    IReadOnlyList<BootstrapEmployeeDto> Employees,
    IReadOnlyList<BootstrapUserAccountDto> Users,
    IReadOnlyList<BootstrapUserBranchAccessDto> UserBranchAccesses,
    IReadOnlyList<BootstrapCategoryDto> Categories,
    IReadOnlyList<BootstrapProductDto> Products,
    IReadOnlyList<BootstrapProductUomDto> ProductUoms,
    IReadOnlyList<BootstrapReorderRuleDto> ReorderRules,
    IReadOnlyList<BootstrapLocationDto> Locations,
    SyncBootstrapCursorDto Cursors,
    IReadOnlyList<BootstrapSupplierDto>? Suppliers = null,
    IReadOnlyList<BootstrapPurchaseOrderDto>? PurchaseOrders = null);

/// <summary>
/// Single Cloud-originated master-data change event returned in <see cref="SyncChangesResponse"/>.
/// </summary>
public sealed record SyncChangeItemDto(
    Guid EventId,
    long EventSequence,
    string EventType,
    string SchemaVersion,
    Guid? BranchId,
    JsonElement Payload,
    DateTimeOffset OccurredAt);

/// <summary>
/// Cursor-paginated incremental Cloud-to-Branch change feed response (<c>GET /api/v1/sync/changes</c>).
/// </summary>
public sealed record SyncChangesResponse(
    Guid OrganizationId,
    Guid BranchId,
    string NextCursor,
    bool HasMore,
    IReadOnlyList<SyncChangeItemDto> Items);

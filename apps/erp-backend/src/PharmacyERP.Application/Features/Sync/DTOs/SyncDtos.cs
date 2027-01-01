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
/// Inventory batch (lot and expiry) snapshot delivered in <see cref="SyncBootstrapResponse"/>
/// so newly activated BranchLocal nodes can sell, return, and track existing branch lots offline.
/// </summary>
public sealed record BootstrapInventoryBatchDto(
    Guid BatchId,
    Guid OrganizationId,
    Guid ProductId,
    string BatchNumber,
    DateOnly? ManufacturedOn,
    DateOnly? ExpiresOn,
    BatchQualityStatus QualityStatus,
    DateTimeOffset UpdatedAt);

/// <summary>
/// Branch-scoped stock balance snapshot delivered in <see cref="SyncBootstrapResponse"/>
/// so newly activated BranchLocal nodes hydrate current Cloud stock balances instead of starting at zero.
/// </summary>
public sealed record BootstrapStockBalanceDto(
    Guid OrganizationId,
    Guid LocationId,
    Guid BatchId,
    decimal OnHandQtyBase,
    decimal AverageUnitCost,
    long RowVersion,
    DateTimeOffset UpdatedAt);

/// <summary>
/// Historical sales order line snapshot delivered in <see cref="SyncBootstrapResponse"/>.
/// </summary>
public sealed record BootstrapSalesOrderLineDto(
    Guid OrderLineId,
    Guid OrganizationId,
    Guid SalesOrderId,
    Guid ProductId,
    Guid ProductUomId,
    decimal EnteredQty,
    decimal ConversionSnapshot,
    decimal QuantityBase,
    decimal UnitPriceSnapshot,
    decimal DiscountAmount,
    decimal TaxRateSnapshot,
    decimal TaxAmountSnapshot,
    decimal LineTotal,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

/// <summary>
/// Branch-scoped historical sales order snapshot delivered in <see cref="SyncBootstrapResponse"/>.
/// </summary>
public sealed record BootstrapSalesOrderDto(
    Guid SalesOrderId,
    Guid OrganizationId,
    Guid BranchId,
    Guid CreatedByEmployeeId,
    string OrderNo,
    OrderChannel Channel,
    SalesOrderStatus OrderStatus,
    string CurrencyCode,
    string IdempotencyKey,
    DateTimeOffset CreatedAt,
    DateTimeOffset? CompletedAt,
    IReadOnlyList<BootstrapSalesOrderLineDto> Lines);

/// <summary>
/// Historical issued sales invoice line snapshot delivered in <see cref="SyncBootstrapResponse"/>.
/// </summary>
public sealed record BootstrapSalesInvoiceLineDto(
    Guid InvoiceLineId,
    Guid OrganizationId,
    Guid InvoiceId,
    Guid SourceOrderLineId,
    Guid ProductId,
    Guid ProductUomId,
    decimal EnteredQty,
    decimal ConversionSnapshot,
    decimal QuantityBase,
    decimal UnitPriceSnapshot,
    decimal DiscountAmount,
    decimal TaxRateSnapshot,
    decimal TaxAmount,
    decimal NetAmount,
    decimal LineTotal,
    decimal UnitCostSnapshot);

/// <summary>
/// Branch-scoped historical sales invoice snapshot delivered in <see cref="SyncBootstrapResponse"/>.
/// </summary>
public sealed record BootstrapSalesInvoiceDto(
    Guid InvoiceId,
    Guid OrganizationId,
    Guid BranchId,
    Guid SalesOrderId,
    string InvoiceNo,
    SalesInvoiceStatus Status,
    string CurrencyCode,
    decimal Subtotal,
    decimal DiscountTotal,
    decimal TaxTotal,
    decimal GrandTotal,
    decimal PaidAmount,
    decimal RefundedAmount,
    SalesPaymentStatus PaymentStatus,
    DateTimeOffset IssuedAt,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    IReadOnlyList<BootstrapSalesInvoiceLineDto> Lines);

/// <summary>
/// Branch-scoped historical sales payment snapshot delivered in <see cref="SyncBootstrapResponse"/>.
/// </summary>
public sealed record BootstrapSalesPaymentDto(
    Guid PaymentId,
    Guid OrganizationId,
    Guid BranchId,
    Guid InvoiceId,
    Guid ReceivedByEmployeeId,
    decimal AmountDue,
    decimal CashTenderedAmount,
    decimal ChangeAmount,
    PaymentMethod Method,
    string IdempotencyKey,
    DateTimeOffset PaidAt,
    string? Note);

/// <summary>
/// Historical sales return line snapshot delivered in <see cref="SyncBootstrapResponse"/>.
/// </summary>
public sealed record BootstrapSalesReturnLineDto(
    Guid ReturnLineId,
    Guid OrganizationId,
    Guid ReturnId,
    Guid InvoiceId,
    Guid BranchId,
    Guid InvoiceLineId,
    Guid ProductId,
    Guid BatchId,
    Guid DestinationLocationId,
    decimal QuantityBase,
    decimal RefundAmount,
    ReturnDisposition Disposition);

/// <summary>
/// Branch-scoped historical sales return snapshot delivered in <see cref="SyncBootstrapResponse"/>.
/// </summary>
public sealed record BootstrapSalesReturnDto(
    Guid ReturnId,
    Guid OrganizationId,
    Guid InvoiceId,
    Guid BranchId,
    Guid ReceivedByEmployeeId,
    Guid? ApprovedByEmployeeId,
    string ReturnNo,
    SalesReturnStatus Status,
    string ReasonCode,
    decimal RefundAmount,
    SalesRefundStatus RefundStatus,
    string IdempotencyKey,
    DateTimeOffset ReceivedAt,
    IReadOnlyList<BootstrapSalesReturnLineDto> Lines);

/// <summary>
/// Branch-scoped historical sales refund snapshot delivered in <see cref="SyncBootstrapResponse"/>.
/// </summary>
public sealed record BootstrapSalesRefundDto(
    Guid RefundId,
    Guid OrganizationId,
    Guid BranchId,
    Guid SalesReturnId,
    Guid InvoiceId,
    Guid ProcessedByEmployeeId,
    decimal Amount,
    PaymentMethod Method,
    string IdempotencyKey,
    DateTimeOffset RefundedAt);

/// <summary>
/// Historical inventory ledger line snapshot delivered in <see cref="SyncBootstrapResponse"/>.
/// </summary>
public sealed record BootstrapInventoryTxnLineDto(
    Guid InventoryTxnLineId,
    Guid OrganizationId,
    Guid InventoryTxnId,
    Guid BranchId,
    Guid ProductId,
    Guid LocationId,
    Guid BatchId,
    Guid ProductUomId,
    decimal EnteredQty,
    decimal ConversionSnapshot,
    decimal QuantityDeltaBase,
    decimal UnitCostBase,
    Guid? SalesOrderLineId,
    Guid? SalesReturnLineId,
    Guid? PurchaseOrderLineId = null,
    Guid? VendorReturnLineId = null);

/// <summary>
/// Branch-scoped historical inventory ledger transaction snapshot delivered in <see cref="SyncBootstrapResponse"/>.
/// </summary>
public sealed record BootstrapInventoryTxnDto(
    Guid InventoryTxnId,
    Guid OrganizationId,
    Guid BranchId,
    string TransactionNo,
    InventoryTransactionType TransactionType,
    InventoryTransactionStatus Status,
    string? ReasonCode,
    string? Note,
    string IdempotencyKey,
    Guid CreatedByEmployeeId,
    Guid? ReversesInventoryTxnId,
    Guid? SalesOrderId,
    Guid? SalesReturnId,
    DateTimeOffset CreatedAt,
    DateTimeOffset? PostedAt,
    IReadOnlyList<BootstrapInventoryTxnLineDto> Lines,
    Guid? PurchaseOrderId = null,
    Guid? VendorReturnId = null,
    string? SupplierInvoiceNo = null);

public sealed record BootstrapSupplierPaymentDto(Guid SupplierPaymentId, Guid OrganizationId, Guid SupplierId, Guid PurchaseOrderId, Guid RecordedByEmployeeId, decimal Amount, string CurrencyCode, PaymentMethod Method, string? PaymentReference, string IdempotencyKey, DateTimeOffset PaidAt, string? Note);
public sealed record BootstrapVendorReturnLineDto(Guid VendorReturnLineId, Guid OrganizationId, Guid VendorReturnId, Guid BranchId, Guid PurchaseOrderLineId, Guid ProductId, Guid BatchId, Guid LocationId, decimal QuantityBase, decimal UnitCostSnapshot, string ReasonCode);
public sealed record BootstrapVendorReturnDto(Guid VendorReturnId, Guid OrganizationId, Guid SupplierId, Guid BranchId, Guid CreatedByEmployeeId, string ReturnNo, VendorReturnStatus Status, string ReasonCode, string? Note, string IdempotencyKey, long RowVersion, DateTimeOffset CreatedAt, DateTimeOffset? PostedAt, IReadOnlyList<BootstrapVendorReturnLineDto> Lines);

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
/// Enrolled branch full bootstrap snapshot (<c>GET /api/v1/sync/bootstrap</c>), delivering master data,
/// branch locations, current branch inventory batches (<c>INVENTORY_BATCH</c>), current branch stock
/// balances (<c>STOCK_BALANCE</c>), complete branch sales/returns/ledger history, and Cloud cursor
/// watermarks so a fresh BranchLocal device can immediately operate offline with full branch history.
/// </summary>
public sealed record SyncBootstrapResponse
{
    [JsonConstructor]
    public SyncBootstrapResponse(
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
        IReadOnlyList<BootstrapInventoryBatchDto>? InventoryBatches = null,
        IReadOnlyList<BootstrapStockBalanceDto>? StockBalances = null,
        IReadOnlyList<BootstrapSalesOrderDto>? SalesOrders = null,
        IReadOnlyList<BootstrapSalesInvoiceDto>? SalesInvoices = null,
        IReadOnlyList<BootstrapSalesPaymentDto>? SalesPayments = null,
        IReadOnlyList<BootstrapSalesReturnDto>? SalesReturns = null,
        IReadOnlyList<BootstrapSalesRefundDto>? SalesRefunds = null,
        IReadOnlyList<BootstrapInventoryTxnDto>? InventoryTxns = null,
        IReadOnlyList<BootstrapSupplierDto>? Suppliers = null,
        IReadOnlyList<BootstrapPurchaseOrderDto>? PurchaseOrders = null,
        IReadOnlyList<BootstrapSupplierPaymentDto>? SupplierPayments = null,
        IReadOnlyList<BootstrapVendorReturnDto>? VendorReturns = null)
    {
        this.OrganizationId = OrganizationId;
        this.BranchId = BranchId;
        this.Organization = Organization;
        this.Branch = Branch;
        this.Employees = Employees;
        this.Users = Users;
        this.UserBranchAccesses = UserBranchAccesses;
        this.Categories = Categories;
        this.Products = Products;
        this.ProductUoms = ProductUoms;
        this.ReorderRules = ReorderRules;
        this.Locations = Locations;
        this.Cursors = Cursors;
        this.InventoryBatches = InventoryBatches ?? Array.Empty<BootstrapInventoryBatchDto>();
        this.StockBalances = StockBalances ?? Array.Empty<BootstrapStockBalanceDto>();
        this.SalesOrders = SalesOrders ?? Array.Empty<BootstrapSalesOrderDto>();
        this.SalesInvoices = SalesInvoices ?? Array.Empty<BootstrapSalesInvoiceDto>();
        this.SalesPayments = SalesPayments ?? Array.Empty<BootstrapSalesPaymentDto>();
        this.SalesReturns = SalesReturns ?? Array.Empty<BootstrapSalesReturnDto>();
        this.SalesRefunds = SalesRefunds ?? Array.Empty<BootstrapSalesRefundDto>();
        this.InventoryTxns = InventoryTxns ?? Array.Empty<BootstrapInventoryTxnDto>();
        this.Suppliers = Suppliers ?? Array.Empty<BootstrapSupplierDto>();
        this.PurchaseOrders = PurchaseOrders ?? Array.Empty<BootstrapPurchaseOrderDto>();
        this.SupplierPayments = SupplierPayments ?? Array.Empty<BootstrapSupplierPaymentDto>();
        this.VendorReturns = VendorReturns ?? Array.Empty<BootstrapVendorReturnDto>();
    }

    public Guid OrganizationId { get; init; }
    public Guid BranchId { get; init; }
    public OrganizationBootstrapDto Organization { get; init; }
    public BranchBootstrapDto Branch { get; init; }
    public IReadOnlyList<BootstrapEmployeeDto> Employees { get; init; }
    public IReadOnlyList<BootstrapUserAccountDto> Users { get; init; }
    public IReadOnlyList<BootstrapUserBranchAccessDto> UserBranchAccesses { get; init; }
    public IReadOnlyList<BootstrapCategoryDto> Categories { get; init; }
    public IReadOnlyList<BootstrapProductDto> Products { get; init; }
    public IReadOnlyList<BootstrapProductUomDto> ProductUoms { get; init; }
    public IReadOnlyList<BootstrapReorderRuleDto> ReorderRules { get; init; }
    public IReadOnlyList<BootstrapLocationDto> Locations { get; init; }
    public SyncBootstrapCursorDto Cursors { get; init; }
    public IReadOnlyList<BootstrapInventoryBatchDto> InventoryBatches { get; init; }
    public IReadOnlyList<BootstrapStockBalanceDto> StockBalances { get; init; }
    public IReadOnlyList<BootstrapSalesOrderDto> SalesOrders { get; init; }
    public IReadOnlyList<BootstrapSalesInvoiceDto> SalesInvoices { get; init; }
    public IReadOnlyList<BootstrapSalesPaymentDto> SalesPayments { get; init; }
    public IReadOnlyList<BootstrapSalesReturnDto> SalesReturns { get; init; }
    public IReadOnlyList<BootstrapSalesRefundDto> SalesRefunds { get; init; }
    public IReadOnlyList<BootstrapInventoryTxnDto> InventoryTxns { get; init; }
    public IReadOnlyList<BootstrapSupplierDto> Suppliers { get; init; }
    public IReadOnlyList<BootstrapPurchaseOrderDto> PurchaseOrders { get; init; }
    public IReadOnlyList<BootstrapSupplierPaymentDto> SupplierPayments { get; init; }
    public IReadOnlyList<BootstrapVendorReturnDto> VendorReturns { get; init; }
}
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

/// <summary>
/// Safe human-readable summary extracted from a raw <c>SYNC_INBOX.payload</c> JSON document
/// without throwing on corrupted or unrecognized payloads.
/// </summary>
public sealed record SyncDocumentSummaryDto(
    string? DocumentNo,
    int LineCount,
    decimal? TotalAmount,
    decimal? TotalQuantityBase,
    bool IsPayloadCorrupt);

/// <summary>
/// Paged item representing a conflicting, failed, or discarded sync inbox operation
/// (<c>GET /api/v1/sync/conflicts</c>).
/// </summary>
public sealed record SyncConflictItemDto(
    Guid OperationId,
    Guid BranchId,
    string BranchCode,
    string BranchName,
    long BranchSequence,
    SyncOperationType? OperationType,
    SyncProcessingStatus ProcessingStatus,
    SyncResultCode? ResultCode,
    DateTimeOffset ReceivedAt,
    bool IsHeadOfLine,
    SyncDocumentSummaryDto DocumentSummary,
    SyncOperationReconciliationState ReconciliationStatus,
    string? LastErrorCode,
    string? LastErrorMessage);

/// <summary>
/// Operator request to quarantine/discard a head-of-line <c>CONFLICT</c> sync operation
/// (<c>POST /api/v1/sync/operations/{operationId}/discard</c>).
/// </summary>
public sealed record DiscardSyncOperationRequest(
    string ReasonCode,
    string Reason,
    bool RequiresReconciliation = true);

/// <summary>
/// Result returned after quarantining a head-of-line conflict operation and advancing the branch cursor.
/// </summary>
public sealed record SyncDiscardOperationResponse(
    Guid OperationId,
    Guid BranchId,
    long BranchSequence,
    SyncProcessingStatus ProcessingStatus,
    SyncResultCode? ResultCode,
    long NewLastAppliedSequence,
    Guid ReconciliationId,
    SyncReconciliationStatus ReconciliationStatus);

/// <summary>
/// Reconciliation audit record created when a conflicting sync operation is discarded
/// (<c>GET /api/v1/sync/reconciliations</c>).
/// </summary>
public sealed record SyncConflictReconciliationDto(
    Guid ReconciliationId,
    Guid OrganizationId,
    Guid BranchId,
    string BranchCode,
    string BranchName,
    Guid OperationId,
    long BranchSequence,
    string? OperationType,
    Guid DiscardedByUserId,
    DateTimeOffset DiscardedAt,
    string DiscardReasonCode,
    string DiscardReasonNote,
    SyncReconciliationStatus ReconciliationStatus,
    string? ResolutionNote,
    Guid? ResolvedByUserId,
    DateTimeOffset? ResolvedAt,
    string ExtractedSummaryJson);

/// <summary>
/// Operator request to resolve a <c>PENDING_REVIEW</c> sync conflict reconciliation record
/// (<c>POST /api/v1/sync/reconciliations/{reconciliationId}/resolve</c>).
/// </summary>
public sealed record ResolveSyncReconciliationRequest(
    SyncReconciliationStatus Status,
    string Note);

/// <summary>
/// Response returned by <c>POST /api/v1/sync/credential/refresh</c> after atomically rotating
/// an enrolled branch's runtime sync credential with a bounded previous-credential grace period.
/// </summary>
public sealed record RefreshBranchCredentialResponse(
    Guid OrganizationId,
    Guid BranchId,
    string RuntimeCredential,
    DateTimeOffset IssuedAt,
    DateTimeOffset CredentialExpiresAt);

/// <summary>
/// Operator request to manually park a head-of-line <c>CONFLICT</c> or <c>FAILED</c> sync inbox
/// operation (<c>POST /api/v1/sync/operations/{operationId}/park</c>) so disjoint subsequent
/// operations can bypass head-of-line blocking while preserving immutable <c>branch_sequence</c>
/// and <c>result_code</c>.
/// </summary>
public sealed record ParkSyncOperationRequest(
    string Reason,
    bool AllowOpaquePark = false);

/// <summary>
/// Result returned after parking a head-of-line sync operation and advancing the branch cursor by +1.
/// </summary>
public sealed record SyncParkOperationResponse(
    Guid OperationId,
    Guid BranchId,
    long BranchSequence,
    SyncProcessingStatus ProcessingStatus,
    SyncResultCode? ResultCode,
    long NewLastAppliedSequence,
    DateTimeOffset ParkedAt,
    bool AutoParked,
    bool IsDependencyOpaque,
    IReadOnlyList<string> DependencyKeys);

/// <summary>
/// Per-operation authoritative Cloud status returned by <c>GET /api/v1/sync/operations/status</c>.
/// </summary>
public sealed record SyncOperationStatusItemDto(
    Guid OperationId,
    long? BranchSequence,
    SyncOperationStatusLookupOutcome Status);

/// <summary>
/// Batch status reconciliation response returned by <c>GET /api/v1/sync/operations/status</c>.
/// </summary>
public sealed record SyncOperationsStatusResponse(
    Guid OrganizationId,
    Guid BranchId,
    IReadOnlyList<SyncOperationStatusItemDto> Operations);

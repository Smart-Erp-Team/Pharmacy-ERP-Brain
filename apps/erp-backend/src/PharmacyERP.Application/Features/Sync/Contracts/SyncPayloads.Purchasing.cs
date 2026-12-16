namespace PharmacyERP.Application.Features.Sync.Contracts;

/// <summary>
/// Self-contained immutable v1 delta fact describing accepted/rejected receiving progress,
/// released landed additional cost, and incoming base unit cost for a single purchase order line.
/// </summary>
public sealed record SyncPurchaseReceiptLineDeltaFactV1(
    Guid PoLineId,
    Guid ProductId,
    Guid ProductUomId,
    decimal AcceptedQtyBase,
    decimal RejectedQtyBase,
    decimal ReleasedAdditionalCost,
    decimal IncomingUnitCostBase,
    Guid? LocationId = null);

/// <summary>
/// Immutable v1 branch-to-cloud sync payload for <see cref="SyncOperationType.RECEIVE_PURCHASE_ORDER"/>,
/// carrying exact line deltas, optional <c>PURCHASE_RECEIPT</c> inventory ledger fact (omitted when all
/// received units were rejected), supplier invoice reference, and audit fact.
/// </summary>
public sealed record ReceivePurchaseOrderSyncPayloadV1(
    Guid PurchaseOrderId,
    Guid OrganizationId,
    Guid BranchId,
    string PoNo,
    PurchaseOrderStatus ResultingStatus,
    DateOnly ReceivedOn,
    DateTimeOffset PostedAt,
    string? SupplierInvoiceNo,
    IReadOnlyList<SyncPurchaseReceiptLineDeltaFactV1> LineDeltas,
    SyncInventoryTxnFactV1? PurchaseReceiptTxn,
    SyncAuditFactDto Audit);

/// <summary>
/// Self-contained immutable v1 delta fact describing the remaining open quantity cancelled on a single
/// purchase order line during <c>cancel-remaining</c> closure.
/// </summary>
public sealed record SyncCancelRemainingLineDeltaFactV1(
    Guid PoLineId,
    decimal CancelledQtyDeltaBase);

/// <summary>
/// Immutable v1 branch-to-cloud sync payload for <see cref="SyncOperationType.CANCEL_REMAINING_PURCHASE_ORDER"/>,
/// carrying exact per-line cancelled quantity deltas, closure reason/note, and audit fact.
/// </summary>
public sealed record CancelRemainingPurchaseOrderSyncPayloadV1(
    Guid PurchaseOrderId,
    Guid OrganizationId,
    Guid BranchId,
    string PoNo,
    string ReasonCode,
    string? Note,
    DateTimeOffset ClosedAt,
    IReadOnlyList<SyncCancelRemainingLineDeltaFactV1> LineDeltas,
    SyncAuditFactDto Audit);

/// <summary>
/// Self-contained immutable v1 fact describing a single posted vendor return line.
/// </summary>
public sealed record SyncVendorReturnLineFactV1(
    Guid VendorReturnLineId,
    Guid PurchaseOrderLineId,
    Guid ProductId,
    Guid BatchId,
    Guid LocationId,
    decimal QuantityBase,
    decimal UnitCostSnapshot,
    string ReasonCode);

/// <summary>
/// Self-contained immutable v1 fact describing a posted vendor return header and all its lines.
/// </summary>
public sealed record SyncVendorReturnFactV1(
    Guid VendorReturnId,
    Guid OrganizationId,
    Guid SupplierId,
    Guid BranchId,
    Guid CreatedByEmployeeId,
    string ReturnNo,
    VendorReturnStatus Status,
    string ReasonCode,
    string? Note,
    string IdempotencyKey,
    DateTimeOffset CreatedAt,
    DateTimeOffset PostedAt,
    IReadOnlyList<SyncVendorReturnLineFactV1> Lines);

/// <summary>
/// Immutable v1 branch-to-cloud sync payload for <see cref="SyncOperationType.POST_VENDOR_RETURN"/>,
/// carrying exact posted vendor return, <c>VENDOR_RETURN_OUT</c> inventory ledger, and audit facts.
/// </summary>
public sealed record PostVendorReturnSyncPayloadV1(
    SyncVendorReturnFactV1 VendorReturn,
    SyncInventoryTxnFactV1 VendorReturnOutTxn,
    SyncAuditFactDto Audit);

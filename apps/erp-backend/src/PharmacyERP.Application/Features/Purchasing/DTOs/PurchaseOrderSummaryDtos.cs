namespace PharmacyERP.Application.Features.Purchasing.DTOs;

public sealed record PurchaseOrderSummaryFilter(Guid? BranchId = null, Guid? SupplierId = null);

public sealed record PurchaseOrderSummaryDto(
    Guid? BranchId,
    Guid? SupplierId,
    int OpenPoCount,
    int PendingApprovalCount,
    int AwaitingReceiptCount,
    int OverdueExpectedCount,
    decimal TotalUnpaidPayableAmount,
    string CurrencyCode);

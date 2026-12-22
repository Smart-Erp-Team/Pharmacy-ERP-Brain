namespace PharmacyERP.Application.Features.Dashboard.DTOs;

/// <summary>
/// Live workspace overview KPIs aggregated for the caller's branch scope in the organization's business time zone.
/// </summary>
public sealed record DashboardOverviewDto(
    ErpRuntimeMode RuntimeMode,
    Guid? BranchId,
    string CurrencyCode,
    DateOnly AsOfBusinessDate,
    int TodaySalesCount,
    decimal TodayGrossSales,
    decimal TodayRefunded,
    decimal TodayNetSales,
    int MonthSalesCount,
    decimal MonthGrossSales,
    decimal MonthRefunded,
    decimal MonthNetSales,
    int OpenDraftOrdersCount,
    int PendingRefundReturnsCount,
    int ActiveProductsCount,
    int LowStockCount,
    int OutOfStockCount,
    int NearExpiryBatchesCount,
    int ExpiredBatchesCount,
    int PendingSyncOutboxCount,
    int PendingSyncReconciliationsCount = 0);

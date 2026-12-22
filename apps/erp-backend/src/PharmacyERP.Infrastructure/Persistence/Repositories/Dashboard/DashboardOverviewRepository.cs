using PharmacyERP.Application.Features.Dashboard.DTOs;
using PharmacyERP.Application.Features.Dashboard.Repositories.Interfaces;

namespace PharmacyERP.Infrastructure.Persistence.Repositories.Dashboard;

/// <summary>
/// Executes flat, tenant-bound EF Core queries to compute live workspace overview KPIs.
/// </summary>
public sealed class DashboardOverviewRepository : IDashboardOverviewRepository
{
    private readonly PharmacyDbContext _context;

    public DashboardOverviewRepository(PharmacyDbContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
    }

    public async Task<DashboardOverviewDto> GetOverviewAsync(
        Guid organizationId,
        Guid? requestedBranchId,
        Guid? responseBranchId,
        IReadOnlyCollection<Guid>? allowedBranchIds,
        ErpRuntimeMode runtimeMode,
        string currencyCode,
        DateOnly asOfBusinessDate,
        DateTimeOffset todayStartUtc,
        DateTimeOffset tomorrowStartUtc,
        DateTimeOffset monthStartUtc,
        DateTimeOffset nextMonthStartUtc,
        CancellationToken ct = default)
    {
        Guid[]? scopedBranchIds = allowedBranchIds?
            .Where(id => id != Guid.Empty)
            .Distinct()
            .ToArray();

        bool hasEmptyBranchScope = scopedBranchIds is { Length: 0 };

        int activeProductsCount = await _context.Products
            .AsNoTracking()
            .CountAsync(product => product.OrganizationId == organizationId && product.IsActive, ct);

        if (hasEmptyBranchScope)
        {
            return new DashboardOverviewDto(
                runtimeMode,
                responseBranchId,
                currencyCode,
                asOfBusinessDate,
                0, 0m, 0m, 0m,
                0, 0m, 0m, 0m,
                0, 0,
                activeProductsCount,
                0, 0, 0, 0, 0);
        }

        IQueryable<SalesInvoice> invoicesQuery = _context.SalesInvoices
            .AsNoTracking()
            .Where(invoice => invoice.OrganizationId == organizationId
                && invoice.IssuedAt >= monthStartUtc
                && invoice.IssuedAt < nextMonthStartUtc);

        IQueryable<SalesRefund> refundsQuery = _context.SalesRefunds
            .AsNoTracking()
            .Where(refund => refund.OrganizationId == organizationId
                && refund.RefundedAt >= monthStartUtc
                && refund.RefundedAt < nextMonthStartUtc);

        IQueryable<SalesOrder> draftOrdersQuery = _context.SalesOrders
            .AsNoTracking()
            .Where(order => order.OrganizationId == organizationId
                && order.OrderStatus == SalesOrderStatus.DRAFT);

        IQueryable<SalesReturn> pendingReturnsQuery = _context.SalesReturns
            .AsNoTracking()
            .Where(salesReturn => salesReturn.OrganizationId == organizationId
                && salesReturn.Status == SalesReturnStatus.POSTED
                && salesReturn.RefundStatus == SalesRefundStatus.NOT_REFUNDED);

        IQueryable<StockBalance> stockBalancesQuery = _context.StockBalances
            .AsNoTracking()
            .Where(balance => balance.OrganizationId == organizationId);

        if (scopedBranchIds is not null)
        {
            invoicesQuery = invoicesQuery.Where(i => scopedBranchIds.Contains(i.BranchId));
            refundsQuery = refundsQuery.Where(r => scopedBranchIds.Contains(r.BranchId));
            draftOrdersQuery = draftOrdersQuery.Where(o => scopedBranchIds.Contains(o.BranchId));
            pendingReturnsQuery = pendingReturnsQuery.Where(sr => scopedBranchIds.Contains(sr.BranchId));
            stockBalancesQuery = stockBalancesQuery.Where(sb => scopedBranchIds.Contains(sb.Location.BranchId));
        }

        if (requestedBranchId.HasValue)
        {
            Guid branchFilter = requestedBranchId.Value;
            invoicesQuery = invoicesQuery.Where(i => i.BranchId == branchFilter);
            refundsQuery = refundsQuery.Where(r => r.BranchId == branchFilter);
            draftOrdersQuery = draftOrdersQuery.Where(o => o.BranchId == branchFilter);
            pendingReturnsQuery = pendingReturnsQuery.Where(sr => sr.BranchId == branchFilter);
            stockBalancesQuery = stockBalancesQuery.Where(sb => sb.Location.BranchId == branchFilter);
        }

        var salesAgg = await invoicesQuery
            .GroupBy(_ => 1)
            .Select(group => new
            {
                MonthSalesCount = group.Count(),
                MonthGrossSales = group.Sum(i => i.GrandTotal),
                TodaySalesCount = group.Count(i => i.IssuedAt >= todayStartUtc && i.IssuedAt < tomorrowStartUtc),
                TodayGrossSales = group.Sum(i => i.IssuedAt >= todayStartUtc && i.IssuedAt < tomorrowStartUtc ? i.GrandTotal : 0m)
            })
            .FirstOrDefaultAsync(ct);

        var refundAgg = await refundsQuery
            .GroupBy(_ => 1)
            .Select(group => new
            {
                MonthRefunded = group.Sum(r => r.Amount),
                TodayRefunded = group.Sum(r => r.RefundedAt >= todayStartUtc && r.RefundedAt < tomorrowStartUtc ? r.Amount : 0m)
            })
            .FirstOrDefaultAsync(ct);

        int openDraftOrdersCount = await draftOrdersQuery.CountAsync(ct);
        int pendingRefundReturnsCount = await pendingReturnsQuery.CountAsync(ct);

        int lowStockCount = await stockBalancesQuery
            .CountAsync(sb =>
                sb.OnHandQtyBase > 0m
                && _context.ProductReorderRules.Any(rule =>
                    rule.OrganizationId == organizationId
                    && rule.BranchId == sb.Location.BranchId
                    && rule.ProductId == sb.Batch.ProductId
                    && rule.IsActive
                    && sb.OnHandQtyBase <= rule.ReorderPointBase), ct);

        int outOfStockCount = await stockBalancesQuery
            .CountAsync(sb => sb.OnHandQtyBase <= 0m, ct);

        int nearExpiryBatchesCount = await stockBalancesQuery
            .Where(sb =>
                sb.OnHandQtyBase > 0m
                && sb.Batch.ExpiresOn != null
                && sb.Batch.ExpiresOn.Value > asOfBusinessDate
                && sb.Batch.ExpiresOn.Value <= asOfBusinessDate.AddDays(
                    sb.Batch.Product.ExpiryAlertDays > 0 ? sb.Batch.Product.ExpiryAlertDays : 30))
            .Select(sb => sb.BatchId)
            .Distinct()
            .CountAsync(ct);

        int expiredBatchesCount = await stockBalancesQuery
            .Where(sb =>
                sb.OnHandQtyBase > 0m
                && sb.Batch.ExpiresOn != null
                && sb.Batch.ExpiresOn.Value <= asOfBusinessDate)
            .Select(sb => sb.BatchId)
            .Distinct()
            .CountAsync(ct);

        int pendingSyncOutboxCount = 0;
        int pendingSyncReconciliationsCount = 0;
        if (runtimeMode == ErpRuntimeMode.BranchLocal)
        {
            IQueryable<SyncOutbox> syncOutboxQuery = _context.SyncOutboxes
                .AsNoTracking()
                .Where(outbox => outbox.OrganizationId == organizationId && outbox.SyncedAt == null);

            if (scopedBranchIds is not null)
            {
                syncOutboxQuery = syncOutboxQuery.Where(outbox => scopedBranchIds.Contains(outbox.BranchId));
            }

            if (requestedBranchId.HasValue)
            {
                Guid branchFilter = requestedBranchId.Value;
                syncOutboxQuery = syncOutboxQuery.Where(outbox => outbox.BranchId == branchFilter);
            }

            pendingSyncOutboxCount = await syncOutboxQuery.CountAsync(ct);
        }
        else if (runtimeMode == ErpRuntimeMode.Cloud)
        {
            IQueryable<SyncConflictReconciliation> reconciliationQuery = _context.SyncConflictReconciliations
                .AsNoTracking()
                .Where(item => item.OrganizationId == organizationId
                    && item.ReconciliationStatus == SyncReconciliationStatus.PENDING_REVIEW);

            if (scopedBranchIds is not null)
            {
                reconciliationQuery = reconciliationQuery.Where(item => scopedBranchIds.Contains(item.BranchId));
            }

            if (requestedBranchId.HasValue)
            {
                Guid branchFilter = requestedBranchId.Value;
                reconciliationQuery = reconciliationQuery.Where(item => item.BranchId == branchFilter);
            }

            pendingSyncReconciliationsCount = await reconciliationQuery.CountAsync(ct);
        }

        decimal todayGrossSales = Math.Round(salesAgg?.TodayGrossSales ?? 0m, 2, MidpointRounding.AwayFromZero);
        decimal todayRefunded = Math.Round(refundAgg?.TodayRefunded ?? 0m, 2, MidpointRounding.AwayFromZero);
        decimal todayNetSales = Math.Round(todayGrossSales - todayRefunded, 2, MidpointRounding.AwayFromZero);

        decimal monthGrossSales = Math.Round(salesAgg?.MonthGrossSales ?? 0m, 2, MidpointRounding.AwayFromZero);
        decimal monthRefunded = Math.Round(refundAgg?.MonthRefunded ?? 0m, 2, MidpointRounding.AwayFromZero);
        decimal monthNetSales = Math.Round(monthGrossSales - monthRefunded, 2, MidpointRounding.AwayFromZero);

        return new DashboardOverviewDto(
            runtimeMode,
            responseBranchId,
            currencyCode,
            asOfBusinessDate,
            salesAgg?.TodaySalesCount ?? 0,
            todayGrossSales,
            todayRefunded,
            todayNetSales,
            salesAgg?.MonthSalesCount ?? 0,
            monthGrossSales,
            monthRefunded,
            monthNetSales,
            openDraftOrdersCount,
            pendingRefundReturnsCount,
            activeProductsCount,
            lowStockCount,
            outOfStockCount,
            nearExpiryBatchesCount,
            expiredBatchesCount,
            pendingSyncOutboxCount,
            pendingSyncReconciliationsCount);
    }
}

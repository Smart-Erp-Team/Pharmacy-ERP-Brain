using PharmacyERP.Application.Features.Sales.DTOs;
using PharmacyERP.Application.Features.Sales.Repositories.Interfaces;

namespace PharmacyERP.Infrastructure.Persistence.Repositories.Sales;

/// <summary>
/// Performs read-only, tenant-scoped sales invoice queries and preserves historical master-data labels.
/// </summary>
public sealed class SalesInvoiceQueryRepository : ISalesInvoiceQueryRepository
{
    private const int MaxPageSize = 200;

    private readonly PharmacyDbContext _context;

    public SalesInvoiceQueryRepository(PharmacyDbContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
    }

    /// <inheritdoc />
    public async Task<PagedResult<SalesInvoiceSummaryDto>> GetPagedAsync(
        Guid organizationId,
        IReadOnlyCollection<Guid>? allowedBranchIds,
        SalesInvoiceQueryFilter filter,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(filter);

        int safePage = Math.Max(filter.Page, 1);
        int safePageSize = Math.Clamp(filter.PageSize, 1, MaxPageSize);
        IQueryable<SalesInvoice> query = BuildFilteredInvoicesQuery(
            organizationId,
            allowedBranchIds,
            filter.BranchId,
            filter.InvoiceNo,
            filter.PaymentStatus,
            filter.FromDate,
            filter.ToDate);

        int totalCount = await query.CountAsync(ct);
        int skip = (int)Math.Min((long)(safePage - 1) * safePageSize, int.MaxValue);
        var items = await query
            .OrderByDescending(invoice => invoice.IssuedAt)
            .ThenByDescending(invoice => invoice.InvoiceId)
            .Skip(skip)
            .Take(safePageSize)
            .Select(invoice => new SalesInvoiceSummaryDto(
                invoice.InvoiceId,
                invoice.BranchId,
                invoice.SalesOrderId,
                invoice.InvoiceNo,
                invoice.Status,
                invoice.CurrencyCode,
                invoice.Subtotal,
                invoice.DiscountTotal,
                invoice.TaxTotal,
                invoice.GrandTotal,
                invoice.PaidAmount,
                invoice.RefundedAmount,
                invoice.PaymentStatus,
                invoice.IssuedAt))
            .ToListAsync(ct);

        return new PagedResult<SalesInvoiceSummaryDto>(items, safePage, safePageSize, totalCount);
    }

    /// <inheritdoc />
    public async Task<SalesInvoicesSummaryDto> GetSummaryAsync(
        Guid organizationId,
        IReadOnlyCollection<Guid>? allowedBranchIds,
        SalesInvoiceSummaryFilter filter,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(filter);

        string currencyCode = await _context.Organizations
            .AsNoTracking()
            .Where(organization => organization.OrganizationId == organizationId)
            .Select(organization => organization.BaseCurrency)
            .FirstOrDefaultAsync(ct) ?? "EGP";

        if (allowedBranchIds is { Count: 0 })
        {
            return new SalesInvoicesSummaryDto(currencyCode, 0, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0, 0, 0m);
        }

        IQueryable<SalesInvoice> invoicesQuery = BuildFilteredInvoicesQuery(
            organizationId,
            allowedBranchIds,
            filter.BranchId,
            filter.InvoiceNo,
            filter.PaymentStatus,
            filter.FromDate,
            filter.ToDate);

        var invoiceAggregates = await invoicesQuery
            .GroupBy(_ => 1)
            .Select(group => new
            {
                InvoiceCount = group.Count(),
                GrossSales = group.Sum(invoice => invoice.GrandTotal),
                TotalSubtotal = group.Sum(invoice => invoice.Subtotal),
                TotalDiscount = group.Sum(invoice => invoice.DiscountTotal),
                TotalTax = group.Sum(invoice => invoice.TaxTotal),
                TotalPaid = group.Sum(invoice => invoice.PaidAmount),
                TotalRefunded = group.Sum(invoice => invoice.RefundedAmount)
            })
            .FirstOrDefaultAsync(ct);

        Guid[]? scopedBranchIds = allowedBranchIds?
            .Where(id => id != Guid.Empty)
            .Distinct()
            .ToArray();

        if (scopedBranchIds is { Length: 0 })
        {
            return new SalesInvoicesSummaryDto(currencyCode, 0, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0, 0, 0m);
        }

        IQueryable<SalesReturn> returnsQuery = _context.SalesReturns
            .AsNoTracking()
            .Where(salesReturn => salesReturn.OrganizationId == organizationId
                && salesReturn.Status == SalesReturnStatus.POSTED);

        if (scopedBranchIds is not null)
        {
            returnsQuery = returnsQuery.Where(salesReturn => scopedBranchIds.Contains(salesReturn.BranchId));
        }

        if (filter.BranchId.HasValue)
        {
            returnsQuery = returnsQuery.Where(salesReturn => salesReturn.BranchId == filter.BranchId.Value);
        }

        if (filter.FromDate.HasValue)
        {
            returnsQuery = returnsQuery.Where(salesReturn => salesReturn.ReceivedAt >= filter.FromDate.Value);
        }

        if (filter.ToDate.HasValue)
        {
            returnsQuery = returnsQuery.Where(salesReturn => salesReturn.ReceivedAt <= filter.ToDate.Value);
        }

        var returnAggregates = await returnsQuery
            .GroupBy(_ => 1)
            .Select(group => new
            {
                ReturnsCount = group.Count(),
                PendingRefundReturnsCount = group.Count(salesReturn => salesReturn.RefundStatus == SalesRefundStatus.NOT_REFUNDED)
            })
            .FirstOrDefaultAsync(ct);

        decimal pendingRefundAmountRaw = 0m;
        if ((returnAggregates?.PendingRefundReturnsCount ?? 0) > 0)
        {
            IQueryable<SalesReturnLine> pendingReturnLinesQuery = _context.SalesReturnLines
                .AsNoTracking()
                .Where(line => line.OrganizationId == organizationId
                    && line.SalesReturn.Status == SalesReturnStatus.POSTED
                    && line.SalesReturn.RefundStatus == SalesRefundStatus.NOT_REFUNDED);

            if (scopedBranchIds is not null)
            {
                pendingReturnLinesQuery = pendingReturnLinesQuery.Where(line => scopedBranchIds.Contains(line.BranchId));
            }

            if (filter.BranchId.HasValue)
            {
                pendingReturnLinesQuery = pendingReturnLinesQuery.Where(line => line.BranchId == filter.BranchId.Value);
            }

            if (filter.FromDate.HasValue)
            {
                pendingReturnLinesQuery = pendingReturnLinesQuery.Where(line => line.SalesReturn.ReceivedAt >= filter.FromDate.Value);
            }

            if (filter.ToDate.HasValue)
            {
                pendingReturnLinesQuery = pendingReturnLinesQuery.Where(line => line.SalesReturn.ReceivedAt <= filter.ToDate.Value);
            }

            // Use explicit stored line refund when populated; otherwise compute the proportional
            // pending refund value from the original invoice line (since issue_cash_refund=false writes 0).
            pendingRefundAmountRaw = await pendingReturnLinesQuery
                .SumAsync(line => (decimal?)(line.RefundAmount > 0m
                    ? line.RefundAmount
                    : line.InvoiceLine.QuantityBase > 0m
                        ? line.InvoiceLine.LineTotal * (line.QuantityBase / line.InvoiceLine.QuantityBase)
                        : 0m), ct) ?? 0m;
        }

        decimal grossSales = Math.Round(invoiceAggregates?.GrossSales ?? 0m, 2, MidpointRounding.AwayFromZero);
        decimal totalSubtotal = Math.Round(invoiceAggregates?.TotalSubtotal ?? 0m, 2, MidpointRounding.AwayFromZero);
        decimal totalDiscount = Math.Round(invoiceAggregates?.TotalDiscount ?? 0m, 2, MidpointRounding.AwayFromZero);
        decimal totalTax = Math.Round(invoiceAggregates?.TotalTax ?? 0m, 2, MidpointRounding.AwayFromZero);
        decimal totalPaid = Math.Round(invoiceAggregates?.TotalPaid ?? 0m, 2, MidpointRounding.AwayFromZero);
        decimal totalRefunded = Math.Round(invoiceAggregates?.TotalRefunded ?? 0m, 2, MidpointRounding.AwayFromZero);
        decimal netSales = Math.Round(totalPaid - totalRefunded, 2, MidpointRounding.AwayFromZero);
        decimal pendingRefundAmount = Math.Round(pendingRefundAmountRaw, 2, MidpointRounding.AwayFromZero);

        return new SalesInvoicesSummaryDto(
            currencyCode,
            invoiceAggregates?.InvoiceCount ?? 0,
            grossSales,
            totalSubtotal,
            totalDiscount,
            totalTax,
            totalPaid,
            totalRefunded,
            netSales,
            returnAggregates?.ReturnsCount ?? 0,
            returnAggregates?.PendingRefundReturnsCount ?? 0,
            pendingRefundAmount);
    }

    private IQueryable<SalesInvoice> BuildFilteredInvoicesQuery(
        Guid organizationId,
        IReadOnlyCollection<Guid>? allowedBranchIds,
        Guid? branchId,
        string? invoiceNo,
        SalesPaymentStatus? paymentStatus,
        DateTimeOffset? fromDate,
        DateTimeOffset? toDate)
    {
        IQueryable<SalesInvoice> query = _context.SalesInvoices
            .AsNoTracking()
            .Where(invoice => invoice.OrganizationId == organizationId);

        if (allowedBranchIds is not null)
        {
            query = allowedBranchIds.Count == 0
                ? query.Where(_ => false)
                : query.Where(invoice => allowedBranchIds.Contains(invoice.BranchId));
        }

        if (branchId.HasValue)
        {
            query = query.Where(invoice => invoice.BranchId == branchId.Value);
        }

        if (paymentStatus.HasValue)
        {
            query = query.Where(invoice => invoice.PaymentStatus == paymentStatus.Value);
        }

        if (fromDate.HasValue)
        {
            query = query.Where(invoice => invoice.IssuedAt >= fromDate.Value);
        }

        if (toDate.HasValue)
        {
            query = query.Where(invoice => invoice.IssuedAt <= toDate.Value);
        }

        string? normalizedSearch = string.IsNullOrWhiteSpace(invoiceNo) ? null : invoiceNo.Trim();
        if (normalizedSearch is not null)
        {
            string lowerInvoiceNo = normalizedSearch.ToLowerInvariant();
            query = query.Where(invoice => invoice.InvoiceNo.ToLower().Contains(lowerInvoiceNo));
        }

        return query;
    }

    /// <inheritdoc />
    public async Task<SalesInvoiceDto?> GetDetailByIdAsync(
        Guid organizationId,
        Guid invoiceId,
        CancellationToken ct = default)
    {
        var invoice = await _context.SalesInvoices
            .AsNoTracking()
            .AsSplitQuery()
            .Include(candidate => candidate.Lines)
            .Include(candidate => candidate.Payments)
            .Include(candidate => candidate.Returns)
                .ThenInclude(salesReturn => salesReturn.Refunds)
            .FirstOrDefaultAsync(
                candidate => candidate.OrganizationId == organizationId && candidate.InvoiceId == invoiceId,
                ct);

        if (invoice is null)
        {
            return null;
        }

        var lines = invoice.Lines.OrderBy(line => line.InvoiceLineId).ToArray();
        var payments = invoice.Payments.OrderBy(payment => payment.PaidAt).ToArray();
        var refunds = invoice.Returns
            .SelectMany(salesReturn => salesReturn.Refunds)
            .OrderBy(refund => refund.RefundedAt)
            .ToArray();

        Guid[] productIds = lines.Select(line => line.ProductId).Distinct().ToArray();
        var products = productIds.Length == 0
            ? new Dictionary<Guid, Product>()
            : await _context.Products
                .AsNoTracking()
                .Where(product => product.OrganizationId == organizationId && productIds.Contains(product.ProductId))
                .ToDictionaryAsync(product => product.ProductId, ct);

        Guid[] productUomIds = lines.Select(line => line.ProductUomId).Distinct().ToArray();
        var productUoms = productUomIds.Length == 0
            ? new List<ProductUom>()
            : await _context.ProductUoms
                .AsNoTracking()
                .Where(uom => uom.OrganizationId == organizationId
                    && productIds.Contains(uom.ProductId)
                    && productUomIds.Contains(uom.ProductUomId))
                .ToListAsync(ct);
        var uomCodes = productUoms.ToDictionary(uom => (uom.ProductId, uom.ProductUomId), uom => uom.UomCode);

        Guid[] employeeIds = payments.Select(payment => payment.ReceivedByEmployeeId)
            .Concat(refunds.Select(refund => refund.ProcessedByEmployeeId))
            .Distinct()
            .ToArray();
        var employees = employeeIds.Length == 0
            ? new Dictionary<Guid, Employee>()
            : await _context.Employees
                .AsNoTracking()
                .Where(employee => employee.OrganizationId == organizationId && employeeIds.Contains(employee.EmployeeId))
                .ToDictionaryAsync(employee => employee.EmployeeId, ct);

        var lineDtos = lines.Select(line => new SalesInvoiceLineDto(
            line.InvoiceLineId,
            line.SourceOrderLineId,
            line.ProductId,
            products.GetValueOrDefault(line.ProductId)?.Sku,
            products.GetValueOrDefault(line.ProductId)?.Name,
            line.ProductUomId,
            uomCodes.GetValueOrDefault((line.ProductId, line.ProductUomId)),
            line.EnteredQty,
            line.ConversionSnapshot,
            line.QuantityBase,
            line.UnitPriceSnapshot,
            line.DiscountAmount,
            line.TaxRateSnapshot,
            line.TaxAmount,
            line.NetAmount,
            line.LineTotal,
            line.UnitCostSnapshot)).ToArray();

        var paymentDtos = payments.Select(payment => new SalesInvoicePaymentSummaryDto(
            payment.PaymentId,
            payment.ReceivedByEmployeeId,
            employees.GetValueOrDefault(payment.ReceivedByEmployeeId)?.FullName,
            payment.AmountDue,
            payment.CashTenderedAmount,
            payment.ChangeAmount,
            payment.Method,
            payment.PaidAt,
            payment.Note)).ToArray();

        var refundDtos = refunds.Select(refund => new SalesInvoiceRefundSummaryDto(
            refund.RefundId,
            refund.SalesReturnId,
            refund.ProcessedByEmployeeId,
            employees.GetValueOrDefault(refund.ProcessedByEmployeeId)?.FullName,
            refund.Amount,
            refund.Method,
            refund.RefundedAt)).ToArray();

        return new SalesInvoiceDto(
            invoice.InvoiceId,
            invoice.OrganizationId,
            invoice.BranchId,
            invoice.SalesOrderId,
            invoice.InvoiceNo,
            invoice.Status,
            invoice.CurrencyCode,
            invoice.Subtotal,
            invoice.DiscountTotal,
            invoice.TaxTotal,
            invoice.GrandTotal,
            invoice.PaidAmount,
            invoice.RefundedAmount,
            invoice.PaymentStatus,
            invoice.IssuedAt,
            lineDtos,
            paymentDtos,
            refundDtos);
    }
}

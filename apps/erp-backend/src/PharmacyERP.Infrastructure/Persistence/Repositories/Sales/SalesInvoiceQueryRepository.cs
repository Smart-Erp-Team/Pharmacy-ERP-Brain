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
        IQueryable<SalesInvoice> query = _context.SalesInvoices
            .AsNoTracking()
            .Where(invoice => invoice.OrganizationId == organizationId);

        if (allowedBranchIds is not null)
        {
            query = allowedBranchIds.Count == 0
                ? query.Where(_ => false)
                : query.Where(invoice => allowedBranchIds.Contains(invoice.BranchId));
        }

        if (filter.BranchId.HasValue)
        {
            query = query.Where(invoice => invoice.BranchId == filter.BranchId.Value);
        }

        if (filter.PaymentStatus.HasValue)
        {
            query = query.Where(invoice => invoice.PaymentStatus == filter.PaymentStatus.Value);
        }

        if (filter.FromDate.HasValue)
        {
            query = query.Where(invoice => invoice.IssuedAt >= filter.FromDate.Value);
        }

        if (filter.ToDate.HasValue)
        {
            query = query.Where(invoice => invoice.IssuedAt <= filter.ToDate.Value);
        }

        string? invoiceNo = string.IsNullOrWhiteSpace(filter.InvoiceNo) ? null : filter.InvoiceNo.Trim();
        if (invoiceNo is not null)
        {
            string normalizedInvoiceNo = invoiceNo.ToLowerInvariant();
            query = query.Where(invoice => invoice.InvoiceNo.ToLower().Contains(normalizedInvoiceNo));
        }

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

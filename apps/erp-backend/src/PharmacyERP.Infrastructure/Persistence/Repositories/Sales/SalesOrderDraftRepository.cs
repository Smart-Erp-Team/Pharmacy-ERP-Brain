using PharmacyERP.Application.Features.Sales.DTOs;
using PharmacyERP.Application.Features.Sales.Repositories.Interfaces;

namespace PharmacyERP.Infrastructure.Persistence.Repositories.Sales;

/// <summary>
/// Stores draft sales orders and reads their historical snapshots without filtering inactive catalog records.
/// </summary>
public sealed class SalesOrderDraftRepository : ISalesOrderDraftRepository
{
    private const int MaxPageSize = 200;

    private readonly PharmacyDbContext _context;

    public SalesOrderDraftRepository(PharmacyDbContext context)
    {
        _context = context;
    }

    /// <inheritdoc />
    public Task AddAsync(SalesOrder order, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(order);
        return _context.SalesOrders.AddAsync(order, ct).AsTask();
    }

    /// <inheritdoc />
    public async Task<SalesOrder?> GetForUpdateWithLinesAsync(
        Guid organizationId,
        Guid salesOrderId,
        CancellationToken ct = default)
    {
        SalesOrder? order;
        if (_context.Database.IsRelational())
        {
            // Serialize draft replacement, cancellation, and checkout on the same tenant-owned order row (GA-037).
            var orders = await _context.SalesOrders
                .FromSqlInterpolated(
                    $"SELECT * FROM sales.\"SALES_ORDER\" WHERE organization_id = {organizationId} AND sales_order_id = {salesOrderId} FOR UPDATE")
                .IgnoreQueryFilters()
                .ToListAsync(ct);
            order = orders.SingleOrDefault();
        }
        else
        {
            order = await _context.SalesOrders
                .FirstOrDefaultAsync(
                    candidate => candidate.OrganizationId == organizationId
                        && candidate.SalesOrderId == salesOrderId,
                    ct);
        }

        if (order is not null)
        {
            await _context.Entry(order).Collection(candidate => candidate.Lines).LoadAsync(ct);
        }

        return order;
    }

    /// <inheritdoc />
    public void RemoveLines(IEnumerable<SalesOrderLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        _context.SalesOrderLines.RemoveRange(lines);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<Guid, string>> GetEmployeeNamesByIdsAsync(
        Guid organizationId,
        IReadOnlyCollection<Guid> employeeIds,
        CancellationToken ct = default)
    {
        if (employeeIds.Count == 0)
        {
            return new Dictionary<Guid, string>();
        }

        return await _context.Employees
            .AsNoTracking()
            .Where(employee => employee.OrganizationId == organizationId && employeeIds.Contains(employee.EmployeeId))
            .ToDictionaryAsync(employee => employee.EmployeeId, employee => employee.FullName, ct);
    }

    /// <inheritdoc />
    public async Task<SalesOrderDto?> GetDetailByIdAsync(
        Guid organizationId,
        Guid salesOrderId,
        CancellationToken ct = default)
    {
        var order = await _context.SalesOrders
            .AsNoTracking()
            .AsSplitQuery()
            .Include(candidate => candidate.Lines)
            .FirstOrDefaultAsync(
                candidate => candidate.OrganizationId == organizationId
                    && candidate.SalesOrderId == salesOrderId,
                ct);

        if (order is null)
        {
            return null;
        }

        var productIds = order.Lines.Select(line => line.ProductId).Distinct().ToArray();
        var employee = await _context.Employees
            .AsNoTracking()
            .FirstOrDefaultAsync(
                candidate => candidate.OrganizationId == organizationId
                    && candidate.EmployeeId == order.CreatedByEmployeeId,
                ct);
        var products = productIds.Length == 0
            ? []
            : await _context.Products
                .AsNoTracking()
                .Where(product => product.OrganizationId == organizationId && productIds.Contains(product.ProductId))
                .ToDictionaryAsync(product => product.ProductId, ct);
        var productUomIds = order.Lines.Select(line => line.ProductUomId).Distinct().ToArray();
        var productUoms = productUomIds.Length == 0
            ? []
            : await _context.ProductUoms
                .AsNoTracking()
                .Where(uom => uom.OrganizationId == organizationId
                    && productIds.Contains(uom.ProductId)
                    && productUomIds.Contains(uom.ProductUomId))
                .ToListAsync(ct);
        var uomCodes = productUoms.ToDictionary(uom => (uom.ProductId, uom.ProductUomId), uom => uom.UomCode);

        var lines = order.Lines
            .OrderBy(line => line.CreatedAt)
            .ThenBy(line => line.OrderLineId)
            .Select(line => new SalesOrderLineDto(
                line.OrderLineId,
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
                line.TaxAmountSnapshot,
                line.LineTotal))
            .ToArray();

        return new SalesOrderDto(
            order.SalesOrderId,
            order.OrganizationId,
            order.BranchId,
            order.CreatedByEmployeeId,
            employee?.FullName,
            order.OrderNo,
            order.Channel,
            order.OrderStatus,
            order.CurrencyCode,
            Math.Round(
                lines.Sum(line => Math.Round(line.EnteredQty * line.UnitPriceSnapshot - line.DiscountAmount, 2, MidpointRounding.AwayFromZero)),
                2,
                MidpointRounding.AwayFromZero),
            lines.Sum(line => line.DiscountAmount),
            lines.Sum(line => line.TaxAmountSnapshot),
            lines.Sum(line => line.LineTotal),
            order.IdempotencyKey,
            order.CreatedAt,
            order.CompletedAt,
            lines);
    }

    /// <inheritdoc />
    public async Task<PagedResult<SalesOrderSummaryDto>> GetPagedAsync(
        Guid organizationId,
        IReadOnlyCollection<Guid>? allowedBranchIds,
        SalesOrderQueryFilter filter,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(filter);

        int safePage = Math.Max(filter.Page, 1);
        int safePageSize = Math.Clamp(filter.PageSize, 1, MaxPageSize);
        IQueryable<SalesOrder> query = _context.SalesOrders
            .AsNoTracking()
            .Where(order => order.OrganizationId == organizationId);

        if (allowedBranchIds is not null)
        {
            if (allowedBranchIds.Count == 0)
            {
                query = query.Where(_ => false);
            }
            else
            {
                query = query.Where(order => allowedBranchIds.Contains(order.BranchId));
            }
        }

        if (filter.BranchId.HasValue)
        {
            query = query.Where(order => order.BranchId == filter.BranchId.Value);
        }

        if (filter.Status.HasValue)
        {
            query = query.Where(order => order.OrderStatus == filter.Status.Value);
        }

        if (filter.FromDate.HasValue)
        {
            query = query.Where(order => order.CreatedAt >= filter.FromDate.Value);
        }

        if (filter.ToDate.HasValue)
        {
            query = query.Where(order => order.CreatedAt <= filter.ToDate.Value);
        }

        int totalCount = await query.CountAsync(ct);
        int skip = (int)Math.Min((long)(safePage - 1) * safePageSize, int.MaxValue);
        var items = await query
            .OrderByDescending(order => order.CreatedAt)
            .ThenByDescending(order => order.SalesOrderId)
            .Skip(skip)
            .Take(safePageSize)
            .Select(order => new SalesOrderSummaryDto(
                order.SalesOrderId,
                order.BranchId,
                order.OrderNo,
                order.Channel,
                order.OrderStatus,
                order.CurrencyCode,
                order.Lines.Sum(line => (decimal?)line.LineTotal) ?? 0m,
                order.Lines.Count,
                order.CreatedByEmployeeId,
                order.CreatedAt,
                order.CompletedAt))
            .ToListAsync(ct);

        return new PagedResult<SalesOrderSummaryDto>(items, safePage, safePageSize, totalCount);
    }
}

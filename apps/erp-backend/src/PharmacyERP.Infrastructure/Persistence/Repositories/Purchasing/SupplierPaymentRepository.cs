using PharmacyERP.Application.Features.Purchasing.DTOs;
using PharmacyERP.Application.Features.Purchasing.Repositories.Interfaces;
using PharmacyERP.Application.Features.Purchasing.Utilities;

namespace PharmacyERP.Infrastructure.Persistence.Repositories.Purchasing;

/// <summary>
/// EF Core repository for Stage 3 supplier payment commands and queries, enforcing pessimistic
/// <c>FOR UPDATE</c> aggregate locking on writes and no-tracking historical lookups on reads.
/// </summary>
public sealed class SupplierPaymentRepository : ISupplierPaymentRepository
{
    private const int DefaultPageSize = 25;
    private const int MaxPageSize = 200;

    private readonly PharmacyDbContext _context;

    public SupplierPaymentRepository(PharmacyDbContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
    }

    /// <inheritdoc />
    public async Task<PurchaseOrder?> GetPurchaseOrderForPaymentUpdateAsync(
        Guid organizationId,
        Guid purchaseOrderId,
        CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty)
        {
            throw new ArgumentException("OrganizationId cannot be empty.", nameof(organizationId));
        }

        if (purchaseOrderId == Guid.Empty)
        {
            throw new ArgumentException("PurchaseOrderId cannot be empty.", nameof(purchaseOrderId));
        }

        PurchaseOrder? purchaseOrder;

        if (_context.Database.IsRelational())
        {
            // Keep FromSqlInterpolated at the top level (no Include/SingleOrDefaultAsync/query filter)
            // so PostgreSQL executes a top-level SELECT ... FOR UPDATE; FORCE RLS enforces tenant isolation.
            var purchaseOrders = await _context.PurchaseOrders
                .FromSqlInterpolated(
                    $@"SELECT *
                       FROM purchasing.""PURCHASE_ORDER""
                       WHERE organization_id = {organizationId}
                         AND purchase_order_id = {purchaseOrderId}
                       FOR UPDATE")
                .IgnoreQueryFilters()
                .ToListAsync(ct);

            purchaseOrder = purchaseOrders.SingleOrDefault();
        }
        else
        {
            purchaseOrder = await _context.PurchaseOrders
                .AsTracking()
                .SingleOrDefaultAsync(
                    candidate => candidate.OrganizationId == organizationId && candidate.PurchaseOrderId == purchaseOrderId,
                    ct);
        }

        if (purchaseOrder is null)
        {
            return null;
        }

        // Load tracked lines in deterministic PoLineId order so EF Core relationship fixup
        // populates purchaseOrder.Lines for PurchaseOrderFinancialCalculator.Compute().
        await _context.PurchaseOrderLines
            .AsTracking()
            .Where(line => line.OrganizationId == organizationId && line.PurchaseOrderId == purchaseOrderId)
            .OrderBy(line => line.PoLineId)
            .ToListAsync(ct);

        return purchaseOrder;
    }

    /// <inheritdoc />
    public async Task<SupplierPaymentPartyLabels?> GetPaymentPartyLabelsAsync(
        Guid organizationId,
        Guid supplierId,
        Guid employeeId,
        CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty)
        {
            throw new ArgumentException("OrganizationId cannot be empty.", nameof(organizationId));
        }

        if (supplierId == Guid.Empty)
        {
            throw new ArgumentException("SupplierId cannot be empty.", nameof(supplierId));
        }

        if (employeeId == Guid.Empty)
        {
            throw new ArgumentException("EmployeeId cannot be empty.", nameof(employeeId));
        }

        // Intentionally omit IsActive filters so deactivated historical suppliers and employees still resolve.
        var supplier = await _context.Suppliers
            .AsNoTracking()
            .Where(candidate => candidate.OrganizationId == organizationId && candidate.SupplierId == supplierId)
            .Select(candidate => new { candidate.SupplierCode, candidate.LegalName })
            .SingleOrDefaultAsync(ct);

        if (supplier is null)
        {
            return null;
        }

        var employee = await _context.Employees
            .AsNoTracking()
            .Where(candidate => candidate.OrganizationId == organizationId && candidate.EmployeeId == employeeId)
            .Select(candidate => new { candidate.FullName })
            .SingleOrDefaultAsync(ct);

        if (employee is null)
        {
            return null;
        }

        return new SupplierPaymentPartyLabels(supplier.SupplierCode, supplier.LegalName, employee.FullName);
    }

    /// <inheritdoc />
    public async Task<SupplierPaymentDto?> GetByIdWithDetailsAsync(
        Guid organizationId,
        Guid supplierPaymentId,
        CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty)
        {
            throw new ArgumentException("OrganizationId cannot be empty.", nameof(organizationId));
        }

        if (supplierPaymentId == Guid.Empty)
        {
            throw new ArgumentException("SupplierPaymentId cannot be empty.", nameof(supplierPaymentId));
        }

        var payment = await _context.SupplierPayments
            .AsNoTracking()
            .AsSplitQuery()
            .Include(candidate => candidate.PurchaseOrder)
                .ThenInclude(purchaseOrder => purchaseOrder.Lines)
            .SingleOrDefaultAsync(
                candidate => candidate.OrganizationId == organizationId && candidate.SupplierPaymentId == supplierPaymentId,
                ct);

        if (payment is null)
        {
            return null;
        }

        // Execute sequential DbContext reads (EF Core DbContext does not support concurrent operations).
        var supplier = await _context.Suppliers
            .AsNoTracking()
            .Where(candidate => candidate.OrganizationId == organizationId && candidate.SupplierId == payment.SupplierId)
            .Select(candidate => new { candidate.SupplierCode, candidate.LegalName })
            .SingleOrDefaultAsync(ct);

        var employee = await _context.Employees
            .AsNoTracking()
            .Where(candidate => candidate.OrganizationId == organizationId && candidate.EmployeeId == payment.RecordedByEmployeeId)
            .Select(candidate => new { candidate.FullName })
            .SingleOrDefaultAsync(ct);

        return MapToDto(
            payment,
            supplier?.SupplierCode ?? string.Empty,
            supplier?.LegalName ?? string.Empty,
            employee?.FullName ?? string.Empty);
    }

    /// <inheritdoc />
    public async Task<PagedResult<SupplierPaymentDto>> GetPagedAsync(
        Guid organizationId,
        SupplierPaymentQueryFilter filter,
        IReadOnlyCollection<Guid>? allowedBranchIds,
        CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty)
        {
            throw new ArgumentException("OrganizationId cannot be empty.", nameof(organizationId));
        }

        ArgumentNullException.ThrowIfNull(filter);

        int safePage = Math.Max(filter.Page, 1);
        int safePageSize = filter.PageSize < 1 ? DefaultPageSize : Math.Min(filter.PageSize, MaxPageSize);

        Guid[]? scopedBranchIds = allowedBranchIds?
            .Where(branchId => branchId != Guid.Empty)
            .Distinct()
            .ToArray();

        if (scopedBranchIds is { Length: 0 })
        {
            return new PagedResult<SupplierPaymentDto>(Array.Empty<SupplierPaymentDto>(), safePage, safePageSize, 0);
        }

        IQueryable<SupplierPayment> query = _context.SupplierPayments
            .AsNoTracking()
            .Where(payment => payment.OrganizationId == organizationId);

        if (scopedBranchIds is not null)
        {
            query = query.Where(payment => scopedBranchIds.Contains(payment.PurchaseOrder.BranchId));
        }

        if (filter.SupplierId.HasValue)
        {
            query = query.Where(payment => payment.SupplierId == filter.SupplierId.Value);
        }

        if (filter.PurchaseOrderId.HasValue)
        {
            query = query.Where(payment => payment.PurchaseOrderId == filter.PurchaseOrderId.Value);
        }

        if (filter.FromDate.HasValue)
        {
            var fromUtc = new DateTimeOffset(filter.FromDate.Value.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
            query = query.Where(payment => payment.PaidAt >= fromUtc);
        }

        if (filter.ToDate.HasValue && filter.ToDate.Value < DateOnly.MaxValue)
        {
            // Exclusive upper bound covers the full UTC calendar day of ToDate without missing sub-second timestamps.
            var toExclusiveUtc = new DateTimeOffset(filter.ToDate.Value.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
            query = query.Where(payment => payment.PaidAt < toExclusiveUtc);
        }

        int totalCount = await query.CountAsync(ct);
        long offset = (long)(safePage - 1) * safePageSize;
        if (totalCount == 0 || offset >= totalCount)
        {
            return new PagedResult<SupplierPaymentDto>(Array.Empty<SupplierPaymentDto>(), safePage, safePageSize, totalCount);
        }

        var payments = await query
            .Include(payment => payment.PurchaseOrder)
                .ThenInclude(purchaseOrder => purchaseOrder.Lines)
            .AsSplitQuery()
            .OrderByDescending(payment => payment.PaidAt)
            .ThenByDescending(payment => payment.SupplierPaymentId)
            .Skip((int)offset)
            .Take(safePageSize)
            .ToListAsync(ct);

        Guid[] supplierIds = payments
            .Select(payment => payment.SupplierId)
            .Distinct()
            .ToArray();

        var suppliersById = supplierIds.Length == 0
            ? new Dictionary<Guid, (string SupplierCode, string LegalName)>()
            : await _context.Suppliers
                .AsNoTracking()
                .Where(supplier => supplier.OrganizationId == organizationId && supplierIds.Contains(supplier.SupplierId))
                .Select(supplier => new { supplier.SupplierId, supplier.SupplierCode, supplier.LegalName })
                .ToDictionaryAsync(
                    supplier => supplier.SupplierId,
                    supplier => (supplier.SupplierCode, supplier.LegalName),
                    ct);

        Guid[] employeeIds = payments
            .Select(payment => payment.RecordedByEmployeeId)
            .Distinct()
            .ToArray();

        var employeesById = employeeIds.Length == 0
            ? new Dictionary<Guid, string>()
            : await _context.Employees
                .AsNoTracking()
                .Where(employee => employee.OrganizationId == organizationId && employeeIds.Contains(employee.EmployeeId))
                .Select(employee => new { employee.EmployeeId, employee.FullName })
                .ToDictionaryAsync(
                    employee => employee.EmployeeId,
                    employee => employee.FullName,
                    ct);

        var items = payments
            .Select(payment =>
            {
                var hasSupplier = suppliersById.TryGetValue(payment.SupplierId, out var supplier);
                var recordedByEmployeeName = employeesById.GetValueOrDefault(payment.RecordedByEmployeeId, string.Empty);

                return MapToDto(
                    payment,
                    hasSupplier ? supplier.SupplierCode : string.Empty,
                    hasSupplier ? supplier.LegalName : string.Empty,
                    recordedByEmployeeName);
            })
            .ToList();

        return new PagedResult<SupplierPaymentDto>(items, safePage, safePageSize, totalCount);
    }

    /// <inheritdoc />
    public async Task AddAsync(SupplierPayment payment, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(payment);
        await _context.SupplierPayments.AddAsync(payment, ct);
    }

    private static SupplierPaymentDto MapToDto(
        SupplierPayment payment,
        string supplierCode,
        string supplierLegalName,
        string recordedByEmployeeName)
    {
        var purchaseOrder = payment.PurchaseOrder;
        var financials = PurchaseOrderFinancialCalculator.Compute(purchaseOrder, 0m);
        decimal poOutstandingAmount = Math.Max(
            0m,
            Math.Round(purchaseOrder.TotalAmount - purchaseOrder.PaidAmount, 2, MidpointRounding.AwayFromZero));

        return new SupplierPaymentDto(
            SupplierPaymentId: payment.SupplierPaymentId,
            OrganizationId: payment.OrganizationId,
            SupplierId: payment.SupplierId,
            SupplierCode: supplierCode,
            SupplierLegalName: supplierLegalName,
            PurchaseOrderId: payment.PurchaseOrderId,
            PoNo: purchaseOrder.PoNo,
            BranchId: purchaseOrder.BranchId,
            RecordedByEmployeeId: payment.RecordedByEmployeeId,
            RecordedByEmployeeName: recordedByEmployeeName,
            Amount: payment.Amount,
            CurrencyCode: payment.CurrencyCode,
            Method: payment.Method,
            PaymentReference: payment.PaymentReference,
            Note: payment.Note,
            PaidAt: payment.PaidAt,
            PoTotalAmount: purchaseOrder.TotalAmount,
            PoEffectivePayableAmount: financials.EffectivePayableAmount,
            PoPaidAmount: purchaseOrder.PaidAmount,
            PoOutstandingAmount: poOutstandingAmount,
            PoEffectiveOutstandingAmount: financials.EffectiveOutstandingAmount,
            PoPaymentStatus: purchaseOrder.PaymentStatus);
    }
}

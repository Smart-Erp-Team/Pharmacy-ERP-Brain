using PharmacyERP.Application.Features.Dashboard.DTOs;

namespace PharmacyERP.Application.Features.Dashboard.Repositories.Interfaces;

/// <summary>
/// Queries live sales, return, catalog, inventory, and outbox KPIs for <c>GET /api/v1/dashboard/overview</c>.
/// </summary>
public interface IDashboardOverviewRepository
{
    Task<DashboardOverviewDto> GetOverviewAsync(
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
        CancellationToken ct = default);
}

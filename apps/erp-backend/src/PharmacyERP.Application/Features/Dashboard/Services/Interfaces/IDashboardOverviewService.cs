using PharmacyERP.Application.Features.Dashboard.DTOs;

namespace PharmacyERP.Application.Features.Dashboard.Services.Interfaces;

/// <summary>
/// Provides live tenant- and branch-scoped KPI summaries for the workspace overview dashboard.
/// </summary>
public interface IDashboardOverviewService
{
    Task<Result<DashboardOverviewDto>> GetOverviewAsync(Guid? branchId = null, CancellationToken ct = default);
}

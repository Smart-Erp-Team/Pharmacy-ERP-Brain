using PharmacyERP.Application.Features.Dashboard.DTOs;
using PharmacyERP.Application.Features.Dashboard.Services.Interfaces;

namespace PharmacyERP.Api.Controllers;

/// <summary>
/// Provides live workspace overview KPIs for authorized operational users across Cloud and BranchLocal runtimes.
/// </summary>
[ApiController]
[Route("api/v1/dashboard")]
public sealed class DashboardController : ControllerBase
{
    private readonly IDashboardOverviewService _dashboardOverviewService;
    private readonly ICurrentUser _currentUser;

    public DashboardController(
        IDashboardOverviewService dashboardOverviewService,
        ICurrentUser currentUser)
    {
        _dashboardOverviewService = dashboardOverviewService;
        _currentUser = currentUser;
    }

    /// <summary>Gets live daily/monthly sales, stock health, expiry, and sync KPIs for the caller's branch scope.</summary>
    [HttpGet("overview")]
    [Authorize(Roles = "Admin,Pharmacist,Cashier")]
    [ProducesResponseType(typeof(DashboardOverviewDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> GetOverview(
        [FromQuery(Name = "branch_id")] Guid? branchId = null,
        CancellationToken ct = default)
    {
        var result = await _dashboardOverviewService.GetOverviewAsync(branchId, ct);
        return ApiResultMapper.ToActionResult(this, result, _currentUser.TraceId);
    }
}

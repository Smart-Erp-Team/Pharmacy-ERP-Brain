using PharmacyERP.Application.Common.Extensions;
using PharmacyERP.Application.Features.Dashboard.DTOs;
using PharmacyERP.Application.Features.Dashboard.Repositories.Interfaces;
using PharmacyERP.Application.Features.Dashboard.Services.Interfaces;

namespace PharmacyERP.Application.Features.Dashboard.Services.Implementations;

/// <summary>
/// Computes live workspace overview KPIs inside a single explicit RLS read transaction using the
/// organization's configured IANA business time zone.
/// </summary>
public sealed class DashboardOverviewService : IDashboardOverviewService
{
    private readonly IDashboardOverviewRepository _dashboardRepo;
    private readonly IOrganizationRepository _organizationRepo;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUser _currentUser;
    private readonly IDateTimeProvider _dateTimeProvider;
    private readonly IRuntimeModeProvider _runtimeModeProvider;

    public DashboardOverviewService(
        IDashboardOverviewRepository dashboardRepo,
        IOrganizationRepository organizationRepo,
        IUnitOfWork unitOfWork,
        ITenantContext tenantContext,
        ICurrentUser currentUser,
        IDateTimeProvider dateTimeProvider,
        IRuntimeModeProvider runtimeModeProvider)
    {
        ArgumentNullException.ThrowIfNull(dashboardRepo);
        ArgumentNullException.ThrowIfNull(organizationRepo);
        ArgumentNullException.ThrowIfNull(unitOfWork);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(currentUser);
        ArgumentNullException.ThrowIfNull(dateTimeProvider);
        ArgumentNullException.ThrowIfNull(runtimeModeProvider);

        _dashboardRepo = dashboardRepo;
        _organizationRepo = organizationRepo;
        _unitOfWork = unitOfWork;
        _tenantContext = tenantContext;
        _currentUser = currentUser;
        _dateTimeProvider = dateTimeProvider;
        _runtimeModeProvider = runtimeModeProvider;
    }

    public async Task<Result<DashboardOverviewDto>> GetOverviewAsync(Guid? branchId = null, CancellationToken ct = default)
    {
        if (!_currentUser.IsAuthenticated
            || !_tenantContext.IsTenantBound
            || !_tenantContext.OrganizationId.HasValue
            || _tenantContext.OrganizationId.Value == Guid.Empty)
        {
            return Result<DashboardOverviewDto>.Failure(ErrorCode.UNAUTHORIZED, ErrorMessages.Unauthorized);
        }

        if (!IsOperationalReader())
        {
            return Result<DashboardOverviewDto>.Failure(ErrorCode.FORBIDDEN, ErrorMessages.Forbidden);
        }

        if (branchId.HasValue && branchId.Value == Guid.Empty)
        {
            return Result<DashboardOverviewDto>.Failure(
                ErrorCode.VALIDATION_ERROR,
                ErrorMessages.ValidationError,
                [new ApiErrorDetailDto("branch_id", "BranchId cannot be empty.")]);
        }

        if (branchId.HasValue && !_currentUser.CanAccessBranch(branchId.Value))
        {
            return Result<DashboardOverviewDto>.Failure(ErrorCode.FORBIDDEN_BRANCH, ErrorMessages.ForbiddenBranch);
        }

        Guid organizationId = _tenantContext.OrganizationId.Value;
        ErpRuntimeMode runtimeMode = _runtimeModeProvider.CurrentMode;
        IReadOnlyCollection<Guid>? allowedBranchIds = _currentUser.GetAllowedOperationalBranchIds();

        if (runtimeMode == ErpRuntimeMode.BranchLocal && allowedBranchIds is null && _runtimeModeProvider.EnrolledBranchId.HasValue)
        {
            allowedBranchIds = [_runtimeModeProvider.EnrolledBranchId.Value];
        }

        Guid? responseBranchId = branchId
            ?? (runtimeMode == ErpRuntimeMode.BranchLocal ? _runtimeModeProvider.EnrolledBranchId : null);

        var ownsTransaction = !_unitOfWork.HasActiveTransaction;
        try
        {
            if (ownsTransaction)
            {
                await _unitOfWork.BeginTransactionAsync(ct);
            }

            var organization = await _organizationRepo.GetByIdAsync(organizationId, ct);
            string currencyCode = string.IsNullOrWhiteSpace(organization?.BaseCurrency) ? "EGP" : organization.BaseCurrency;
            string timeZoneId = string.IsNullOrWhiteSpace(organization?.TimeZoneId) ? "UTC" : organization.TimeZoneId;

            DateOnly businessDate = _dateTimeProvider.GetOrganizationBusinessDate(timeZoneId);
            var (todayStartUtc, tomorrowStartUtc, monthStartUtc, nextMonthStartUtc) = ComputeUtcDateWindows(businessDate, timeZoneId);

            var overview = await _dashboardRepo.GetOverviewAsync(
                organizationId,
                branchId,
                responseBranchId,
                allowedBranchIds,
                runtimeMode,
                currencyCode,
                businessDate,
                todayStartUtc,
                tomorrowStartUtc,
                monthStartUtc,
                nextMonthStartUtc,
                ct);

            return Result<DashboardOverviewDto>.Success(overview);
        }
        finally
        {
            if (ownsTransaction && _unitOfWork.HasActiveTransaction)
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            }
        }
    }

    private bool IsOperationalReader() =>
        string.Equals(_currentUser.Role, UserRole.Admin.ToString(), StringComparison.Ordinal)
        || string.Equals(_currentUser.Role, UserRole.Pharmacist.ToString(), StringComparison.Ordinal)
        || string.Equals(_currentUser.Role, UserRole.Cashier.ToString(), StringComparison.Ordinal);

    private static (DateTimeOffset TodayStartUtc, DateTimeOffset TomorrowStartUtc, DateTimeOffset MonthStartUtc, DateTimeOffset NextMonthStartUtc)
        ComputeUtcDateWindows(DateOnly businessDate, string timeZoneId)
    {
        TimeZoneInfo timeZone;
        try
        {
            timeZone = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
        }
        catch (TimeZoneNotFoundException)
        {
            timeZone = TimeZoneInfo.Utc;
        }

        DateTime todayLocalMidnight = businessDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        DateTime tomorrowLocalMidnight = businessDate.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        DateOnly monthStartDate = new(businessDate.Year, businessDate.Month, 1);
        DateTime monthStartLocalMidnight = monthStartDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        DateTime nextMonthStartLocalMidnight = monthStartDate.AddMonths(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);

        return (
            new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(todayLocalMidnight, timeZone), TimeSpan.Zero),
            new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(tomorrowLocalMidnight, timeZone), TimeSpan.Zero),
            new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(monthStartLocalMidnight, timeZone), TimeSpan.Zero),
            new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(nextMonthStartLocalMidnight, timeZone), TimeSpan.Zero));
    }
}

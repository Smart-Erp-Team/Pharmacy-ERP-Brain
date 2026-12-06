namespace PharmacyERP.Application.Features.Sales.Services.Implementations;

/// <summary>
/// Performs deterministic First-Expired-First-Out (FEFO) batch allocation for POS sales checkout
/// without mutating <see cref="StockBalance"/> entities directly.
/// </summary>
public class FefoAllocationService : IFefoAllocationService
{
    private readonly IFefoAllocationRepository _fefoRepository;
    private readonly IDateTimeProvider _dateTimeProvider;

    public FefoAllocationService(
        IFefoAllocationRepository fefoRepository,
        IDateTimeProvider dateTimeProvider)
    {
        ArgumentNullException.ThrowIfNull(fefoRepository);
        ArgumentNullException.ThrowIfNull(dateTimeProvider);

        _fefoRepository = fefoRepository;
        _dateTimeProvider = dateTimeProvider;
    }

    public async Task<Result<FefoAllocationResult>> AllocateAsync(
        Guid organizationId,
        Guid branchId,
        string organizationTimeZoneId,
        IReadOnlyList<FefoLineDemand> demands,
        CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty)
        {
            throw new ArgumentException("OrganizationId cannot be empty.", nameof(organizationId));
        }

        if (branchId == Guid.Empty)
        {
            throw new ArgumentException("BranchId cannot be empty.", nameof(branchId));
        }

        if (string.IsNullOrWhiteSpace(organizationTimeZoneId))
        {
            throw new ArgumentException("Organization time zone ID is required.", nameof(organizationTimeZoneId));
        }

        ArgumentNullException.ThrowIfNull(demands);

        if (demands.Count == 0)
        {
            return Result<FefoAllocationResult>.Success(
                new FefoAllocationResult(Array.Empty<FefoAllocationSlice>()));
        }

        foreach (var demand in demands)
        {
            ArgumentNullException.ThrowIfNull(demand);

            if (demand.OrderLineId == Guid.Empty)
            {
                throw new ArgumentException("OrderLineId cannot be empty.", nameof(demands));
            }

            if (demand.ProductId == Guid.Empty)
            {
                throw new ArgumentException("ProductId cannot be empty.", nameof(demands));
            }

            if (demand.LineIndex < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(demands), "LineIndex cannot be negative.");
            }

            if (demand.RequiredQtyBase <= 0m)
            {
                throw new ArgumentOutOfRangeException(nameof(demands), "RequiredQtyBase must be greater than zero.");
            }
        }

        // Resolve business date in the organization's IANA timezone so expiry cutoffs respect branch/org midnight.
        DateOnly orgBusinessDate = _dateTimeProvider.GetOrganizationBusinessDate(organizationTimeZoneId);

        var distinctProductIds = demands
            .Select(demand => demand.ProductId)
            .Distinct()
            .ToArray();

        var lockedCandidates = await _fefoRepository.LockEligibleSellableBalancesAsync(
            organizationId,
            branchId,
            distinctProductIds,
            orgBusinessDate,
            ct);

        // Defense-in-depth filter and Blueprint §8.9.3 FEFO ordering:
        // dated batches before non-lot (NULL expiry), then earliest ExpiresOn, then BatchId, then LocationId.
        var eligibleByProduct = lockedCandidates
            .Where(row =>
                row.QualityStatus == BatchQualityStatus.AVAILABLE
                && (!row.ExpiresOn.HasValue || row.ExpiresOn.Value > orgBusinessDate)
                && row.Balance.OnHandQtyBase > 0m)
            .GroupBy(row => row.ProductId)
            .ToDictionary(
                group => group.Key,
                group => group
                    .OrderBy(row => row.ExpiresOn.HasValue ? 0 : 1)
                    .ThenBy(row => row.ExpiresOn ?? DateOnly.MaxValue)
                    .ThenBy(row => row.BatchId)
                    .ThenBy(row => row.LocationId)
                    .ToList());

        // Track remaining unallocated quantity in memory so StockBalance entities stay untouched
        // until the caller posts the inventory transaction and multiple lines sharing a product do not double-allocate.
        var remainingByBalanceKey = new Dictionary<(Guid LocationId, Guid BatchId), decimal>();
        foreach (var productPool in eligibleByProduct.Values)
        {
            foreach (var candidate in productPool)
            {
                remainingByBalanceKey.TryAdd((candidate.LocationId, candidate.BatchId), candidate.Balance.OnHandQtyBase);
            }
        }

        var slices = new List<FefoAllocationSlice>();
        var affectedDetails = new List<ApiErrorDetailDto>();

        // Evaluate all demand lines so callers receive every affected line's shortage in a single 409 response.
        foreach (var demand in demands)
        {
            var remainingRequired = demand.RequiredQtyBase;
            var availableForLine = 0m;

            if (eligibleByProduct.TryGetValue(demand.ProductId, out var candidates))
            {
                foreach (var candidate in candidates)
                {
                    if (remainingRequired <= 0m)
                    {
                        break;
                    }

                    var balanceKey = (candidate.LocationId, candidate.BatchId);
                    if (!remainingByBalanceKey.TryGetValue(balanceKey, out var remainingInBalance) || remainingInBalance <= 0m)
                    {
                        continue;
                    }

                    var allocatedQty = Math.Min(remainingRequired, remainingInBalance);
                    remainingByBalanceKey[balanceKey] = remainingInBalance - allocatedQty;
                    remainingRequired -= allocatedQty;
                    availableForLine += allocatedQty;

                    slices.Add(new FefoAllocationSlice(
                        demand.OrderLineId,
                        demand.ProductId,
                        candidate.LocationId,
                        candidate.BatchId,
                        allocatedQty,
                        candidate.Balance));
                }
            }

            if (remainingRequired > 0m)
            {
                affectedDetails.Add(new ApiErrorDetailDto(
                    $"lines[{demand.LineIndex}].quantity",
                    $"Requested {demand.RequiredQtyBase:0.####} base units for product {demand.ProductId}; only {availableForLine:0.####} eligible sellable base units available."));
            }
        }

        if (affectedDetails.Count > 0)
        {
            return Result<FefoAllocationResult>.Failure(
                ErrorCode.OUT_OF_STOCK,
                "One or more order lines have insufficient eligible sellable stock.",
                affectedDetails);
        }

        return Result<FefoAllocationResult>.Success(new FefoAllocationResult(slices));
    }
}

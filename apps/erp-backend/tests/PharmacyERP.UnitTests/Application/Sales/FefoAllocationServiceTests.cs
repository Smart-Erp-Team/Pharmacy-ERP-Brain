namespace PharmacyERP.UnitTests.Application.Sales;

public sealed class FefoAllocationServiceTests
{
    private readonly Mock<IFefoAllocationRepository> _fefoRepositoryMock = new(MockBehavior.Strict);
    private readonly Mock<IDateTimeProvider> _dateTimeProviderMock = new(MockBehavior.Strict);
    private readonly FefoAllocationService _sut;

    private static readonly Guid OrganizationId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid BranchId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly DateOnly DefaultBusinessDate = new(2026, 6, 15);

    public FefoAllocationServiceTests()
    {
        _dateTimeProviderMock
            .Setup(provider => provider.GetOrganizationBusinessDate("Africa/Cairo"))
            .Returns(DefaultBusinessDate);

        _sut = new FefoAllocationService(_fefoRepositoryMock.Object, _dateTimeProviderMock.Object);
    }

    [Fact]
    public async Task AllocateAsync_SingleBatchExactMatch_AllocatesWithoutMutatingStockBalance()
    {
        var productId = Guid.Parse("30000000-0000-0000-0000-000000000001");
        var locationId = Guid.Parse("40000000-0000-0000-0000-000000000001");
        var batchId = Guid.Parse("50000000-0000-0000-0000-000000000001");
        var orderLineId = Guid.Parse("60000000-0000-0000-0000-000000000001");

        var balance = StockBalance.CreateInitial(OrganizationId, locationId, batchId, 12.5m, 42m, DateTimeOffset.UtcNow);
        var candidate = new LockedFefoCandidateRow(
            balance,
            productId,
            locationId,
            batchId,
            new DateOnly(2026, 12, 31),
            BatchQualityStatus.AVAILABLE);

        _fefoRepositoryMock
            .Setup(repo => repo.LockEligibleSellableBalancesAsync(
                OrganizationId,
                BranchId,
                It.Is<IReadOnlyCollection<Guid>>(ids => ids.Count == 1 && ids.Contains(productId)),
                DefaultBusinessDate,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync([candidate]);

        var result = await _sut.AllocateAsync(
            OrganizationId,
            BranchId,
            "Africa/Cairo",
            [new FefoLineDemand(orderLineId, 0, productId, 12.5m)]);

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);
        var slice = Assert.Single(result.Value.Slices);
        Assert.Equal(orderLineId, slice.OrderLineId);
        Assert.Equal(productId, slice.ProductId);
        Assert.Equal(locationId, slice.LocationId);
        Assert.Equal(batchId, slice.BatchId);
        Assert.Equal(12.5m, slice.AllocatedQtyBase);
        Assert.Same(balance, slice.StockBalance);
        // FEFO allocation plans slices in memory without mutating StockBalance directly.
        Assert.Equal(12.5m, balance.OnHandQtyBase);
    }

    [Fact]
    public async Task AllocateAsync_MultiBatchSplit_OrdersByEarliestExpiryAscending()
    {
        var productId = Guid.Parse("30000000-0000-0000-0000-000000000002");
        var orderLineId = Guid.Parse("60000000-0000-0000-0000-000000000002");
        var loc1 = Guid.Parse("40000000-0000-0000-0000-000000000001");
        var loc2 = Guid.Parse("40000000-0000-0000-0000-000000000002");

        var batchLate = Guid.Parse("50000000-0000-0000-0000-000000000001");
        var batchEarly = Guid.Parse("50000000-0000-0000-0000-000000000002");
        var batchMiddle = Guid.Parse("50000000-0000-0000-0000-000000000003");

        // Repository returns rows in (LocationId, BatchId) lock order, NOT FEFO expiry order.
        var candidateLate = CreateCandidate(productId, loc1, batchLate, new DateOnly(2027, 6, 1), 10m);
        var candidateEarly = CreateCandidate(productId, loc2, batchEarly, new DateOnly(2026, 8, 1), 4m);
        var candidateMiddle = CreateCandidate(productId, loc1, batchMiddle, new DateOnly(2026, 10, 1), 5m);

        _fefoRepositoryMock
            .Setup(repo => repo.LockEligibleSellableBalancesAsync(
                OrganizationId,
                BranchId,
                It.IsAny<IReadOnlyCollection<Guid>>(),
                DefaultBusinessDate,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync([candidateLate, candidateMiddle, candidateEarly]);

        var result = await _sut.AllocateAsync(
            OrganizationId,
            BranchId,
            "Africa/Cairo",
            [new FefoLineDemand(orderLineId, 0, productId, 7m)]);

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);
        Assert.Equal(2, result.Value.Slices.Count);

        Assert.Equal(batchEarly, result.Value.Slices[0].BatchId);
        Assert.Equal(loc2, result.Value.Slices[0].LocationId);
        Assert.Equal(4m, result.Value.Slices[0].AllocatedQtyBase);

        Assert.Equal(batchMiddle, result.Value.Slices[1].BatchId);
        Assert.Equal(loc1, result.Value.Slices[1].LocationId);
        Assert.Equal(3m, result.Value.Slices[1].AllocatedQtyBase);
    }

    [Fact]
    public async Task AllocateAsync_EqualExpiryTieBreak_OrdersByBatchIdAscThenLocationIdAsc()
    {
        var productId = Guid.Parse("30000000-0000-0000-0000-000000000003");
        var orderLineId = Guid.Parse("60000000-0000-0000-0000-000000000003");
        var sharedExpiry = new DateOnly(2026, 9, 15);

        var locLow = Guid.Parse("40000000-0000-0000-0000-000000000001");
        var locHigh = Guid.Parse("40000000-0000-0000-0000-000000000002");
        var batchLow = Guid.Parse("50000000-0000-0000-0000-000000000001");
        var batchHigh = Guid.Parse("50000000-0000-0000-0000-000000000002");

        // BatchLow at LocHigh must still beat BatchHigh at LocLow; BatchLow at LocLow beats BatchLow at LocHigh.
        var cBatchHighLocLow = CreateCandidate(productId, locLow, batchHigh, sharedExpiry, 5m);
        var cBatchLowLocHigh = CreateCandidate(productId, locHigh, batchLow, sharedExpiry, 3m);
        var cBatchLowLocLow = CreateCandidate(productId, locLow, batchLow, sharedExpiry, 2m);

        _fefoRepositoryMock
            .Setup(repo => repo.LockEligibleSellableBalancesAsync(
                OrganizationId,
                BranchId,
                It.IsAny<IReadOnlyCollection<Guid>>(),
                DefaultBusinessDate,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync([cBatchHighLocLow, cBatchLowLocHigh, cBatchLowLocLow]);

        var result = await _sut.AllocateAsync(
            OrganizationId,
            BranchId,
            "Africa/Cairo",
            [new FefoLineDemand(orderLineId, 0, productId, 6m)]);

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);
        Assert.Equal(3, result.Value.Slices.Count);

        Assert.Equal((locLow, batchLow, 2m), (result.Value.Slices[0].LocationId, result.Value.Slices[0].BatchId, result.Value.Slices[0].AllocatedQtyBase));
        Assert.Equal((locHigh, batchLow, 3m), (result.Value.Slices[1].LocationId, result.Value.Slices[1].BatchId, result.Value.Slices[1].AllocatedQtyBase));
        Assert.Equal((locLow, batchHigh, 1m), (result.Value.Slices[2].LocationId, result.Value.Slices[2].BatchId, result.Value.Slices[2].AllocatedQtyBase));
    }

    [Fact]
    public async Task AllocateAsync_NonLotNullExpiryBatch_IsAllocatedStrictlyAfterDatedBatches()
    {
        var productId = Guid.Parse("30000000-0000-0000-0000-000000000004");
        var orderLineId = Guid.Parse("60000000-0000-0000-0000-000000000004");
        var locId = Guid.Parse("40000000-0000-0000-0000-000000000001");

        var nonLotBatchId = Guid.Parse("50000000-0000-0000-0000-000000000001");
        var farFutureDatedBatchId = Guid.Parse("50000000-0000-0000-0000-000000000009");

        var nonLotCandidate = CreateCandidate(productId, locId, nonLotBatchId, null, 10m);
        var datedCandidate = CreateCandidate(productId, locId, farFutureDatedBatchId, new DateOnly(2035, 1, 1), 3m);

        _fefoRepositoryMock
            .Setup(repo => repo.LockEligibleSellableBalancesAsync(
                OrganizationId,
                BranchId,
                It.IsAny<IReadOnlyCollection<Guid>>(),
                DefaultBusinessDate,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync([nonLotCandidate, datedCandidate]);

        var result = await _sut.AllocateAsync(
            OrganizationId,
            BranchId,
            "Africa/Cairo",
            [new FefoLineDemand(orderLineId, 0, productId, 5m)]);

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);
        Assert.Equal(2, result.Value.Slices.Count);

        Assert.Equal(farFutureDatedBatchId, result.Value.Slices[0].BatchId);
        Assert.Equal(3m, result.Value.Slices[0].AllocatedQtyBase);
        Assert.Equal(nonLotBatchId, result.Value.Slices[1].BatchId);
        Assert.Equal(2m, result.Value.Slices[1].AllocatedQtyBase);
    }

    [Fact]
    public async Task AllocateAsync_TimezoneMidnightCrossover_ExcludesBatchesExpiringOnOrBeforeOrgBusinessDate()
    {
        // Simulate 2026-01-14T22:30:00Z: UTC date is 2026-01-14, but Africa/Cairo (UTC+2) is already 2026-01-15.
        var utcInstant = new DateTimeOffset(2026, 1, 14, 22, 30, 0, TimeSpan.Zero);
        var cairoZone = TimeZoneInfo.FindSystemTimeZoneById("Africa/Cairo");
        var cairoBusinessDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(utcInstant.UtcDateTime, cairoZone));
        Assert.Equal(new DateOnly(2026, 1, 15), cairoBusinessDate);

        _dateTimeProviderMock
            .Setup(provider => provider.GetOrganizationBusinessDate("Africa/Cairo"))
            .Returns(cairoBusinessDate);

        var productId = Guid.Parse("30000000-0000-0000-0000-000000000005");
        var orderLineId = Guid.Parse("60000000-0000-0000-0000-000000000005");
        var locId = Guid.Parse("40000000-0000-0000-0000-000000000001");

        // Expires on Cairo's current business date (2026-01-15) -> expired even though UTC is still 2026-01-14!
        var expiredOnCairoDate = CreateCandidate(
            productId,
            locId,
            Guid.Parse("50000000-0000-0000-0000-000000000001"),
            new DateOnly(2026, 1, 15),
            10m);
        var expiredEarlier = CreateCandidate(
            productId,
            locId,
            Guid.Parse("50000000-0000-0000-0000-000000000002"),
            new DateOnly(2026, 1, 14),
            10m);
        var validBatchId = Guid.Parse("50000000-0000-0000-0000-000000000003");
        var validBatch = CreateCandidate(productId, locId, validBatchId, new DateOnly(2026, 1, 16), 4m);

        _fefoRepositoryMock
            .Setup(repo => repo.LockEligibleSellableBalancesAsync(
                OrganizationId,
                BranchId,
                It.IsAny<IReadOnlyCollection<Guid>>(),
                cairoBusinessDate,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync([expiredOnCairoDate, expiredEarlier, validBatch]);

        var result = await _sut.AllocateAsync(
            OrganizationId,
            BranchId,
            "Africa/Cairo",
            [new FefoLineDemand(orderLineId, 0, productId, 4m)]);

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);
        var slice = Assert.Single(result.Value.Slices);
        Assert.Equal(validBatchId, slice.BatchId);
        Assert.Equal(4m, slice.AllocatedQtyBase);
    }

    [Theory]
    [InlineData(BatchQualityStatus.QUARANTINED)]
    [InlineData(BatchQualityStatus.EXPIRED)]
    [InlineData(BatchQualityStatus.RECALLED)]
    public async Task AllocateAsync_NonAvailableBatchQualityStatus_IsExcludedByDefenseInDepthFilter(
        BatchQualityStatus ineligibleStatus)
    {
        var productId = Guid.Parse("30000000-0000-0000-0000-000000000006");
        var orderLineId = Guid.Parse("60000000-0000-0000-0000-000000000006");
        var locId = Guid.Parse("40000000-0000-0000-0000-000000000001");

        var ineligibleCandidate = CreateCandidate(
            productId,
            locId,
            Guid.Parse("50000000-0000-0000-0000-000000000001"),
            new DateOnly(2026, 12, 1),
            10m,
            ineligibleStatus);

        _fefoRepositoryMock
            .Setup(repo => repo.LockEligibleSellableBalancesAsync(
                OrganizationId,
                BranchId,
                It.IsAny<IReadOnlyCollection<Guid>>(),
                DefaultBusinessDate,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync([ineligibleCandidate]);

        var result = await _sut.AllocateAsync(
            OrganizationId,
            BranchId,
            "Africa/Cairo",
            [new FefoLineDemand(orderLineId, 0, productId, 2m)]);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.OUT_OF_STOCK, result.ErrorCode);
        Assert.NotNull(result.ErrorDetails);
        var detail = Assert.Single(result.ErrorDetails);
        Assert.Equal("lines[0].quantity", detail.Field);
        Assert.Equal(
            $"Requested 2 base units for product {productId}; only 0 eligible sellable base units available.",
            detail.Issue);
    }

    [Fact]
    public async Task AllocateAsync_MultipleLinesSharingSameProduct_SharesRemainingPoolWithoutDoubleAllocation()
    {
        var productId = Guid.Parse("30000000-0000-0000-0000-000000000007");
        var line0Id = Guid.Parse("60000000-0000-0000-0000-000000000010");
        var line1Id = Guid.Parse("60000000-0000-0000-0000-000000000011");
        var locId = Guid.Parse("40000000-0000-0000-0000-000000000001");
        var batch1Id = Guid.Parse("50000000-0000-0000-0000-000000000001");
        var batch2Id = Guid.Parse("50000000-0000-0000-0000-000000000002");

        var batch1 = CreateCandidate(productId, locId, batch1Id, new DateOnly(2026, 8, 1), 8m);
        var batch2 = CreateCandidate(productId, locId, batch2Id, new DateOnly(2026, 9, 1), 5m);

        _fefoRepositoryMock
            .Setup(repo => repo.LockEligibleSellableBalancesAsync(
                OrganizationId,
                BranchId,
                It.Is<IReadOnlyCollection<Guid>>(ids => ids.Count == 1 && ids.Contains(productId)),
                DefaultBusinessDate,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync([batch1, batch2]);

        var result = await _sut.AllocateAsync(
            OrganizationId,
            BranchId,
            "Africa/Cairo",
            [
                new FefoLineDemand(line0Id, 0, productId, 6m),
                new FefoLineDemand(line1Id, 1, productId, 5m)
            ]);

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);
        Assert.Equal(3, result.Value.Slices.Count);

        var line0Slices = result.Value.Slices.Where(s => s.OrderLineId == line0Id).ToList();
        var line1Slices = result.Value.Slices.Where(s => s.OrderLineId == line1Id).ToList();

        Assert.Single(line0Slices);
        Assert.Equal(batch1Id, line0Slices[0].BatchId);
        Assert.Equal(6m, line0Slices[0].AllocatedQtyBase);

        Assert.Equal(2, line1Slices.Count);
        Assert.Equal(batch1Id, line1Slices[0].BatchId);
        Assert.Equal(2m, line1Slices[0].AllocatedQtyBase);
        Assert.Equal(batch2Id, line1Slices[1].BatchId);
        Assert.Equal(3m, line1Slices[1].AllocatedQtyBase);

        // Total drawn from batch1 never exceeds its 8m on-hand balance.
        Assert.Equal(8m, result.Value.Slices.Where(s => s.BatchId == batch1Id).Sum(s => s.AllocatedQtyBase));
    }

    [Fact]
    public async Task AllocateAsync_ShortageAcrossMultipleLines_EvaluatesAllLinesAndReturnsAllShortageDetails()
    {
        var productOk = Guid.Parse("30000000-0000-0000-0000-000000000010");
        var productPartial = Guid.Parse("30000000-0000-0000-0000-000000000011");
        var productZero = Guid.Parse("30000000-0000-0000-0000-000000000012");
        var locId = Guid.Parse("40000000-0000-0000-0000-000000000001");

        var candidateOk = CreateCandidate(productOk, locId, Guid.Parse("50000000-0000-0000-0000-000000000001"), new DateOnly(2026, 11, 1), 10m);
        var candidatePartial = CreateCandidate(productPartial, locId, Guid.Parse("50000000-0000-0000-0000-000000000002"), new DateOnly(2026, 11, 1), 3.5m);

        _fefoRepositoryMock
            .Setup(repo => repo.LockEligibleSellableBalancesAsync(
                OrganizationId,
                BranchId,
                It.Is<IReadOnlyCollection<Guid>>(ids => ids.Count == 3),
                DefaultBusinessDate,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync([candidateOk, candidatePartial]);

        var result = await _sut.AllocateAsync(
            OrganizationId,
            BranchId,
            "Africa/Cairo",
            [
                new FefoLineDemand(Guid.Parse("60000000-0000-0000-0000-000000000020"), 0, productOk, 4m),
                new FefoLineDemand(Guid.Parse("60000000-0000-0000-0000-000000000021"), 1, productPartial, 10m),
                new FefoLineDemand(Guid.Parse("60000000-0000-0000-0000-000000000022"), 2, productZero, 2.25m)
            ]);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.OUT_OF_STOCK, result.ErrorCode);
        Assert.Equal("One or more order lines have insufficient eligible sellable stock.", result.ErrorMessage);
        Assert.NotNull(result.ErrorDetails);
        Assert.Equal(2, result.ErrorDetails.Count);

        Assert.Equal("lines[1].quantity", result.ErrorDetails[0].Field);
        Assert.Equal(
            $"Requested 10 base units for product {productPartial}; only 3.5 eligible sellable base units available.",
            result.ErrorDetails[0].Issue);

        Assert.Equal("lines[2].quantity", result.ErrorDetails[1].Field);
        Assert.Equal(
            $"Requested 2.25 base units for product {productZero}; only 0 eligible sellable base units available.",
            result.ErrorDetails[1].Issue);
    }

    [Fact]
    public async Task AllocateAsync_MultipleLinesSharingProductWithInsufficientTotal_ReportsRemainingAvailableForSecondLine()
    {
        var productId = Guid.Parse("30000000-0000-0000-0000-000000000020");
        var locId = Guid.Parse("40000000-0000-0000-0000-000000000001");
        var batch = CreateCandidate(productId, locId, Guid.Parse("50000000-0000-0000-0000-000000000001"), new DateOnly(2026, 12, 1), 8m);

        _fefoRepositoryMock
            .Setup(repo => repo.LockEligibleSellableBalancesAsync(
                OrganizationId,
                BranchId,
                It.IsAny<IReadOnlyCollection<Guid>>(),
                DefaultBusinessDate,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync([batch]);

        var result = await _sut.AllocateAsync(
            OrganizationId,
            BranchId,
            "Africa/Cairo",
            [
                new FefoLineDemand(Guid.Parse("60000000-0000-0000-0000-000000000030"), 0, productId, 6m),
                new FefoLineDemand(Guid.Parse("60000000-0000-0000-0000-000000000031"), 1, productId, 5m)
            ]);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.OUT_OF_STOCK, result.ErrorCode);
        Assert.NotNull(result.ErrorDetails);
        var detail = Assert.Single(result.ErrorDetails);
        Assert.Equal("lines[1].quantity", detail.Field);
        Assert.Equal(
            $"Requested 5 base units for product {productId}; only 2 eligible sellable base units available.",
            detail.Issue);
    }

    [Fact]
    public async Task AllocateAsync_EmptyDemands_ReturnsEmptySlicesWithoutRepositoryCall()
    {
        var result = await _sut.AllocateAsync(
            OrganizationId,
            BranchId,
            "Africa/Cairo",
            Array.Empty<FefoLineDemand>());

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);
        Assert.Empty(result.Value.Slices);
        _fefoRepositoryMock.VerifyNoOtherCalls();
        _dateTimeProviderMock.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task AllocateAsync_InvalidInputs_ThrowsGuardExceptions()
    {
        var validDemand = new FefoLineDemand(Guid.NewGuid(), 0, Guid.NewGuid(), 1m);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            _sut.AllocateAsync(Guid.Empty, BranchId, "Africa/Cairo", [validDemand]));

        await Assert.ThrowsAsync<ArgumentException>(() =>
            _sut.AllocateAsync(OrganizationId, Guid.Empty, "Africa/Cairo", [validDemand]));

        await Assert.ThrowsAsync<ArgumentException>(() =>
            _sut.AllocateAsync(OrganizationId, BranchId, "   ", [validDemand]));

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            _sut.AllocateAsync(OrganizationId, BranchId, "Africa/Cairo", null!));

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            _sut.AllocateAsync(OrganizationId, BranchId, "Africa/Cairo", [null!]));

        await Assert.ThrowsAsync<ArgumentException>(() =>
            _sut.AllocateAsync(OrganizationId, BranchId, "Africa/Cairo", [new FefoLineDemand(Guid.Empty, 0, Guid.NewGuid(), 1m)]));

        await Assert.ThrowsAsync<ArgumentException>(() =>
            _sut.AllocateAsync(OrganizationId, BranchId, "Africa/Cairo", [new FefoLineDemand(Guid.NewGuid(), 0, Guid.Empty, 1m)]));

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            _sut.AllocateAsync(OrganizationId, BranchId, "Africa/Cairo", [new FefoLineDemand(Guid.NewGuid(), -1, Guid.NewGuid(), 1m)]));

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            _sut.AllocateAsync(OrganizationId, BranchId, "Africa/Cairo", [new FefoLineDemand(Guid.NewGuid(), 0, Guid.NewGuid(), 0m)]));

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            _sut.AllocateAsync(OrganizationId, BranchId, "Africa/Cairo", [new FefoLineDemand(Guid.NewGuid(), 0, Guid.NewGuid(), -5m)]));
    }

    private static LockedFefoCandidateRow CreateCandidate(
        Guid productId,
        Guid locationId,
        Guid batchId,
        DateOnly? expiresOn,
        decimal onHandQtyBase,
        BatchQualityStatus qualityStatus = BatchQualityStatus.AVAILABLE)
    {
        var balance = StockBalance.CreateInitial(
            OrganizationId,
            locationId,
            batchId,
            onHandQtyBase,
            10m,
            DateTimeOffset.UtcNow);

        return new LockedFefoCandidateRow(
            balance,
            productId,
            locationId,
            batchId,
            expiresOn,
            qualityStatus);
    }
}

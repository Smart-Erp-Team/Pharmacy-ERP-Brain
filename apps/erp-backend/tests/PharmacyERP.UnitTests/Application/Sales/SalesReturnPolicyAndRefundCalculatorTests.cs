using PharmacyERP.Application.Extensions;

namespace PharmacyERP.UnitTests.Application.Sales;

public sealed class SalesReturnPolicyAndRefundCalculatorTests
{
    private const string CairoTimeZoneId = "Africa/Cairo";

    private static readonly Guid OrganizationId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid BranchId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid OtherBranchId = Guid.Parse("22222222-2222-2222-2222-222222222299");
    private static readonly Guid ReceiverEmployeeId = Guid.Parse("33333333-3333-3333-3333-333333333333");
    private static readonly Guid ApproverEmployeeId = Guid.Parse("44444444-4444-4444-4444-444444444444");
    private static readonly Guid ApproverUserId = Guid.Parse("55555555-5555-5555-5555-555555555555");
    private static readonly DateTimeOffset FixedUtcNow = new(2026, 6, 15, 10, 0, 0, TimeSpan.Zero);

    private readonly Mock<ISalesReturnWriteRepository> _returnWriteRepoMock = new(MockBehavior.Strict);
    private readonly Mock<ICurrentUser> _currentUserMock = new(MockBehavior.Strict);
    private readonly Mock<IRuntimeModeProvider> _runtimeModeMock = new(MockBehavior.Strict);
    private readonly Mock<IDateTimeProvider> _dateTimeProviderMock = new(MockBehavior.Strict);

    public SalesReturnPolicyAndRefundCalculatorTests()
    {
        _currentUserMock.Setup(x => x.CanAccessBranch(BranchId)).Returns(true);
        _runtimeModeMock.SetupGet(x => x.CurrentMode).Returns(ErpRuntimeMode.BranchLocal);
        _runtimeModeMock.SetupGet(x => x.EnrolledBranchId).Returns(BranchId);
    }

    private SalesReturnPolicyEvaluator CreatePolicyEvaluator() =>
        new(
            _returnWriteRepoMock.Object,
            _currentUserMock.Object,
            _runtimeModeMock.Object,
            _dateTimeProviderMock.Object);

    private static SalesReturnAllocationAndRefundCalculator CreateCalculator() => new();

    #region 1. 14-Day Window & Organization IANA Timezone

    [Theory]
    [InlineData(0)]
    [InlineData(14)]
    public async Task EvaluateAsync_Within14DayReturnWindow_Succeeds(int daysElapsed)
    {
        var issuedAt = new DateTimeOffset(2026, 6, 1, 10, 0, 0, TimeSpan.Zero);
        var invoice = CreateSingleLineInvoice(issuedAt: issuedAt);
        var currentBusinessDate = new DateOnly(2026, 6, 1).AddDays(daysElapsed);

        _dateTimeProviderMock
            .Setup(x => x.GetOrganizationBusinessDate(CairoTimeZoneId))
            .Returns(currentBusinessDate);

        var result = await CreatePolicyEvaluator().EvaluateAsync(
            OrganizationId,
            invoice,
            CairoTimeZoneId,
            ReceiverEmployeeId,
            approvedByEmployeeId: null);

        Assert.True(result.IsSuccess);
        _returnWriteRepoMock.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task EvaluateAsync_OnDay15AfterIssuedBusinessDate_Returns422ValidationErrorOnInvoiceId()
    {
        var issuedAt = new DateTimeOffset(2026, 6, 1, 10, 0, 0, TimeSpan.Zero);
        var invoice = CreateSingleLineInvoice(issuedAt: issuedAt);
        var day15 = new DateOnly(2026, 6, 16);

        _dateTimeProviderMock
            .Setup(x => x.GetOrganizationBusinessDate(CairoTimeZoneId))
            .Returns(day15);

        var result = await CreatePolicyEvaluator().EvaluateAsync(
            OrganizationId,
            invoice,
            CairoTimeZoneId,
            ReceiverEmployeeId,
            approvedByEmployeeId: null);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.VALIDATION_ERROR, result.ErrorCode);
        Assert.Equal("Sales return window of 14 days has expired.", result.ErrorMessage);
        Assert.NotNull(result.ErrorDetails);
        var detail = Assert.Single(result.ErrorDetails);
        Assert.Equal("invoice_id", detail.Field);
        Assert.Equal("Sales return window of 14 days has expired.", detail.Issue);
        _returnWriteRepoMock.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task EvaluateAsync_CairoMidnightIssuedAt2230Z_UsesOrgLocalDateForDay14AllowAndDay15Reject()
    {
        // 2026-01-14T22:30:00Z is 2026-01-14 in UTC, but already 2026-01-15 00:30 in Africa/Cairo (UTC+2).
        var issuedAtAfterCairoMidnight = new DateTimeOffset(2026, 1, 14, 22, 30, 0, TimeSpan.Zero);
        var invoice = CreateSingleLineInvoice(issuedAt: issuedAtAfterCairoMidnight);

        // Day 14 from Cairo date 2026-01-15 is 2026-01-29 (would have failed if UTC 2026-01-14 were used).
        _dateTimeProviderMock
            .Setup(x => x.GetOrganizationBusinessDate(CairoTimeZoneId))
            .Returns(new DateOnly(2026, 1, 29));

        var day14CairoResult = await CreatePolicyEvaluator().EvaluateAsync(
            OrganizationId,
            invoice,
            CairoTimeZoneId,
            ReceiverEmployeeId,
            approvedByEmployeeId: null);

        Assert.True(day14CairoResult.IsSuccess);

        // Day 15 from Cairo date 2026-01-15 is 2026-01-30 -> rejected.
        _dateTimeProviderMock
            .Setup(x => x.GetOrganizationBusinessDate(CairoTimeZoneId))
            .Returns(new DateOnly(2026, 1, 30));

        var day15CairoResult = await CreatePolicyEvaluator().EvaluateAsync(
            OrganizationId,
            invoice,
            CairoTimeZoneId,
            ReceiverEmployeeId,
            approvedByEmployeeId: null);

        Assert.False(day15CairoResult.IsSuccess);
        Assert.Equal(ErrorCode.VALIDATION_ERROR, day15CairoResult.ErrorCode);
        Assert.Equal("invoice_id", Assert.Single(day15CairoResult.ErrorDetails!).Field);
    }

    [Fact]
    public async Task EvaluateAsync_CairoMidnightCurrentTime2230Z_FlipsToDay15InCairoWhileUtcIsDay14()
    {
        // Issued at 2026-01-01T21:30:00Z -> Cairo date is 2026-01-01 23:30.
        var issuedAtBeforeCairoMidnight = new DateTimeOffset(2026, 1, 1, 21, 30, 0, TimeSpan.Zero);
        var invoice = CreateSingleLineInvoice(issuedAt: issuedAtBeforeCairoMidnight);

        // Current UTC instant 2026-01-15T22:30:00Z is still 2026-01-15 in UTC, but 2026-01-16 in Africa/Cairo (day 15).
        var cairoTimeZone = TimeZoneInfo.FindSystemTimeZoneById(CairoTimeZoneId);
        var currentUtcInstant = new DateTimeOffset(2026, 1, 15, 22, 30, 0, TimeSpan.Zero);
        var currentCairoDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(currentUtcInstant, cairoTimeZone).Date);
        Assert.Equal(new DateOnly(2026, 1, 16), currentCairoDate);

        _dateTimeProviderMock
            .Setup(x => x.GetOrganizationBusinessDate(CairoTimeZoneId))
            .Returns(currentCairoDate);

        var result = await CreatePolicyEvaluator().EvaluateAsync(
            OrganizationId,
            invoice,
            CairoTimeZoneId,
            ReceiverEmployeeId,
            approvedByEmployeeId: null);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.VALIDATION_ERROR, result.ErrorCode);
        Assert.Equal("invoice_id", Assert.Single(result.ErrorDetails!).Field);
    }

    #endregion

    #region 2. Branch Enforcement

    [Fact]
    public async Task EvaluateAsync_CallerCannotAccessInvoiceBranch_Returns403ForbiddenBranch()
    {
        var invoice = CreateSingleLineInvoice(branchId: OtherBranchId);
        _currentUserMock.Setup(x => x.CanAccessBranch(OtherBranchId)).Returns(false);

        var result = await CreatePolicyEvaluator().EvaluateAsync(
            OrganizationId,
            invoice,
            CairoTimeZoneId,
            ReceiverEmployeeId,
            approvedByEmployeeId: null);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.FORBIDDEN_BRANCH, result.ErrorCode);
        _dateTimeProviderMock.VerifyNoOtherCalls();
        _returnWriteRepoMock.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task EvaluateAsync_BranchLocalWithMismatchedOrNullEnrolledBranch_Returns403ForbiddenBranch()
    {
        var invoice = CreateSingleLineInvoice(branchId: BranchId);
        _runtimeModeMock.SetupGet(x => x.CurrentMode).Returns(ErpRuntimeMode.BranchLocal);
        _runtimeModeMock.SetupGet(x => x.EnrolledBranchId).Returns(OtherBranchId);

        var mismatchedResult = await CreatePolicyEvaluator().EvaluateAsync(
            OrganizationId,
            invoice,
            CairoTimeZoneId,
            ReceiverEmployeeId,
            approvedByEmployeeId: null);

        Assert.False(mismatchedResult.IsSuccess);
        Assert.Equal(ErrorCode.FORBIDDEN_BRANCH, mismatchedResult.ErrorCode);

        _runtimeModeMock.SetupGet(x => x.EnrolledBranchId).Returns((Guid?)null);

        var nullEnrolledResult = await CreatePolicyEvaluator().EvaluateAsync(
            OrganizationId,
            invoice,
            CairoTimeZoneId,
            ReceiverEmployeeId,
            approvedByEmployeeId: null);

        Assert.False(nullEnrolledResult.IsSuccess);
        Assert.Equal(ErrorCode.FORBIDDEN_BRANCH, nullEnrolledResult.ErrorCode);
        _dateTimeProviderMock.VerifyNoOtherCalls();
        _returnWriteRepoMock.VerifyNoOtherCalls();
    }

    #endregion

    #region 3. Distinct Approver Policy

    [Fact]
    public async Task EvaluateAsync_NullApprover_SkipsRepositoryLookupAndSucceeds()
    {
        var invoice = CreateSingleLineInvoice();
        _dateTimeProviderMock
            .Setup(x => x.GetOrganizationBusinessDate(CairoTimeZoneId))
            .Returns(DateOnly.FromDateTime(invoice.IssuedAt.UtcDateTime));

        var result = await CreatePolicyEvaluator().EvaluateAsync(
            OrganizationId,
            invoice,
            CairoTimeZoneId,
            ReceiverEmployeeId,
            approvedByEmployeeId: null);

        Assert.True(result.IsSuccess);
        _returnWriteRepoMock.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task EvaluateAsync_DistinctActiveAdminWithAllBranchScope_Succeeds()
    {
        var invoice = CreateSingleLineInvoice();
        _dateTimeProviderMock
            .Setup(x => x.GetOrganizationBusinessDate(CairoTimeZoneId))
            .Returns(DateOnly.FromDateTime(invoice.IssuedAt.UtcDateTime));

        _returnWriteRepoMock
            .Setup(x => x.GetApproverCandidateAsync(OrganizationId, ApproverEmployeeId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ApproverCandidate(
                ApproverEmployeeId,
                ApproverUserId,
                UserRole.Admin,
                BranchScope.ALL,
                IsEmployeeActive: true,
                IsUserActive: true,
                AssignedBranchIds: new HashSet<Guid>()));

        var result = await CreatePolicyEvaluator().EvaluateAsync(
            OrganizationId,
            invoice,
            CairoTimeZoneId,
            ReceiverEmployeeId,
            ApproverEmployeeId);

        Assert.True(result.IsSuccess);
    }

    [Fact]
    public async Task EvaluateAsync_DistinctActivePharmacistAssignedToInvoiceBranch_Succeeds()
    {
        var invoice = CreateSingleLineInvoice(branchId: BranchId);
        _dateTimeProviderMock
            .Setup(x => x.GetOrganizationBusinessDate(CairoTimeZoneId))
            .Returns(DateOnly.FromDateTime(invoice.IssuedAt.UtcDateTime));

        // Approver's home branch may differ from invoice.BranchId as long as invoice.BranchId is in AssignedBranchIds.
        _returnWriteRepoMock
            .Setup(x => x.GetApproverCandidateAsync(OrganizationId, ApproverEmployeeId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ApproverCandidate(
                ApproverEmployeeId,
                ApproverUserId,
                UserRole.Pharmacist,
                BranchScope.ASSIGNED,
                IsEmployeeActive: true,
                IsUserActive: true,
                AssignedBranchIds: new HashSet<Guid> { BranchId }));

        var result = await CreatePolicyEvaluator().EvaluateAsync(
            OrganizationId,
            invoice,
            CairoTimeZoneId,
            ReceiverEmployeeId,
            ApproverEmployeeId);

        Assert.True(result.IsSuccess);
    }

    [Fact]
    public async Task EvaluateAsync_SelfApproval_Returns422ValidationErrorWithoutQueryingRepository()
    {
        var invoice = CreateSingleLineInvoice();
        _dateTimeProviderMock
            .Setup(x => x.GetOrganizationBusinessDate(CairoTimeZoneId))
            .Returns(DateOnly.FromDateTime(invoice.IssuedAt.UtcDateTime));

        var result = await CreatePolicyEvaluator().EvaluateAsync(
            OrganizationId,
            invoice,
            CairoTimeZoneId,
            ReceiverEmployeeId,
            approvedByEmployeeId: ReceiverEmployeeId);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.VALIDATION_ERROR, result.ErrorCode);
        var detail = Assert.Single(result.ErrorDetails!);
        Assert.Equal("approved_by_employee_id", detail.Field);
        Assert.Equal(
            "The approving employee must differ from the receiving employee; self-approval is forbidden.",
            detail.Issue);
        _returnWriteRepoMock.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task EvaluateAsync_EmptyGuidApprover_Returns422ValidationErrorWithoutQueryingRepository()
    {
        var invoice = CreateSingleLineInvoice();
        _dateTimeProviderMock
            .Setup(x => x.GetOrganizationBusinessDate(CairoTimeZoneId))
            .Returns(DateOnly.FromDateTime(invoice.IssuedAt.UtcDateTime));

        var result = await CreatePolicyEvaluator().EvaluateAsync(
            OrganizationId,
            invoice,
            CairoTimeZoneId,
            ReceiverEmployeeId,
            approvedByEmployeeId: Guid.Empty);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.VALIDATION_ERROR, result.ErrorCode);
        var detail = Assert.Single(result.ErrorDetails!);
        Assert.Equal("approved_by_employee_id", detail.Field);
        _returnWriteRepoMock.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(UserRole.Cashier, BranchScope.ALL, true, true, true)]
    [InlineData(UserRole.Pharmacist, BranchScope.ALL, false, true, true)]
    [InlineData(UserRole.Pharmacist, BranchScope.ALL, true, false, true)]
    [InlineData(UserRole.Pharmacist, BranchScope.ASSIGNED, true, true, false)]
    public async Task EvaluateAsync_IneligibleApprover_Returns403Forbidden(
        UserRole role,
        BranchScope branchScope,
        bool isEmployeeActive,
        bool isUserActive,
        bool includesInvoiceBranch)
    {
        var invoice = CreateSingleLineInvoice(branchId: BranchId);
        _dateTimeProviderMock
            .Setup(x => x.GetOrganizationBusinessDate(CairoTimeZoneId))
            .Returns(DateOnly.FromDateTime(invoice.IssuedAt.UtcDateTime));

        var assignedBranches = includesInvoiceBranch
            ? new HashSet<Guid> { BranchId }
            : new HashSet<Guid> { OtherBranchId };

        _returnWriteRepoMock
            .Setup(x => x.GetApproverCandidateAsync(OrganizationId, ApproverEmployeeId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ApproverCandidate(
                ApproverEmployeeId,
                ApproverUserId,
                role,
                branchScope,
                isEmployeeActive,
                isUserActive,
                assignedBranches));

        var result = await CreatePolicyEvaluator().EvaluateAsync(
            OrganizationId,
            invoice,
            CairoTimeZoneId,
            ReceiverEmployeeId,
            ApproverEmployeeId);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.FORBIDDEN, result.ErrorCode);
    }

    [Fact]
    public async Task EvaluateAsync_MissingApproverInOrganization_Returns403Forbidden()
    {
        var invoice = CreateSingleLineInvoice(branchId: BranchId);
        _dateTimeProviderMock
            .Setup(x => x.GetOrganizationBusinessDate(CairoTimeZoneId))
            .Returns(DateOnly.FromDateTime(invoice.IssuedAt.UtcDateTime));

        _returnWriteRepoMock
            .Setup(x => x.GetApproverCandidateAsync(OrganizationId, ApproverEmployeeId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((ApproverCandidate?)null);

        var result = await CreatePolicyEvaluator().EvaluateAsync(
            OrganizationId,
            invoice,
            CairoTimeZoneId,
            ReceiverEmployeeId,
            ApproverEmployeeId);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.FORBIDDEN, result.ErrorCode);
    }

    #endregion

    #region 4. Partial Refund Cent-Residual Math & Multi-Batch Cost Preservation

    [Theory]
    [InlineData(100.00, 33.33, 33.33, 33.34)]
    [InlineData(10.00, 3.33, 3.33, 3.34)]
    public void Calculate_ThreeSequentialReturnsOf1From3Units_AssignsCentResidualToFinalReturn(
        decimal lineTotal,
        decimal expectedReturn1,
        decimal expectedReturn2,
        decimal expectedReturn3)
    {
        var location = InventoryLocation.CreateDefaultSellable(OrganizationId, BranchId, FixedUtcNow);
        var batchId = Guid.Parse("70000000-0000-0000-0000-000000000001");
        var invoice = CreateSingleLineInvoice(
            enteredQty: 1m,
            conversionSnapshot: 3m,
            unitPriceSnapshot: lineTotal);
        var invoiceLine = invoice.Lines.Single();

        var originalAllocations = new[]
        {
            new SoldAllocationFact(invoiceLine.SourceOrderLineId, invoiceLine.ProductId, location.LocationId, batchId, 3m, 5.25m)
        };
        var locationsById = new Dictionary<Guid, InventoryLocation> { [location.LocationId] = location };
        var defaultsByType = CreateDefaultLocationsMap(location);
        var calculator = CreateCalculator();

        // Return 1 of 3
        var plan1 = calculator.Calculate(
            invoice,
            [new SalesReturnLineRequest(invoiceLine.InvoiceLineId, 1m, ReturnDisposition.RESTOCK)],
            originalAllocations,
            new Dictionary<(Guid, Guid), decimal>(),
            new Dictionary<Guid, (decimal, decimal)>(),
            locationsById,
            defaultsByType,
            issueCashRefund: true);

        Assert.True(plan1.IsSuccess);
        Assert.Equal(expectedReturn1, plan1.Value!.TotalRefundAmount);
        Assert.Equal(expectedReturn1, Assert.Single(plan1.Value.Slices).RefundAmount);

        // Return 2 of 3
        var plan2 = calculator.Calculate(
            invoice,
            [new SalesReturnLineRequest(invoiceLine.InvoiceLineId, 1m, ReturnDisposition.RESTOCK)],
            originalAllocations,
            new Dictionary<(Guid, Guid), decimal> { [(invoiceLine.InvoiceLineId, batchId)] = 1m },
            new Dictionary<Guid, (decimal, decimal)> { [invoiceLine.InvoiceLineId] = (1m, expectedReturn1) },
            locationsById,
            defaultsByType,
            issueCashRefund: true);

        Assert.True(plan2.IsSuccess);
        Assert.Equal(expectedReturn2, plan2.Value!.TotalRefundAmount);

        // Return 3 of 3 (final return absorbs cent residual)
        var plan3 = calculator.Calculate(
            invoice,
            [new SalesReturnLineRequest(invoiceLine.InvoiceLineId, 1m, ReturnDisposition.RESTOCK)],
            originalAllocations,
            new Dictionary<(Guid, Guid), decimal> { [(invoiceLine.InvoiceLineId, batchId)] = 2m },
            new Dictionary<Guid, (decimal, decimal)> { [invoiceLine.InvoiceLineId] = (2m, expectedReturn1 + expectedReturn2) },
            locationsById,
            defaultsByType,
            issueCashRefund: true);

        Assert.True(plan3.IsSuccess);
        Assert.Equal(expectedReturn3, plan3.Value!.TotalRefundAmount);
        Assert.Equal(lineTotal, plan1.Value.TotalRefundAmount + plan2.Value.TotalRefundAmount + plan3.Value.TotalRefundAmount);
    }

    [Fact]
    public void Calculate_MultiBatchSplit_PreservesDistinctUnitCostInOriginalOrderAndSumsSlicesExactlyToLineRefund()
    {
        var location = InventoryLocation.CreateDefaultSellable(OrganizationId, BranchId, FixedUtcNow);
        var batch1 = Guid.Parse("70000000-0000-0000-0000-000000000011");
        var batch2 = Guid.Parse("70000000-0000-0000-0000-000000000012");
        var batch3 = Guid.Parse("70000000-0000-0000-0000-000000000013");

        var invoice = CreateSingleLineInvoice(
            enteredQty: 1m,
            conversionSnapshot: 3m,
            unitPriceSnapshot: 10.00m);
        var invoiceLine = invoice.Lines.Single();

        var originalAllocations = new[]
        {
            new SoldAllocationFact(invoiceLine.SourceOrderLineId, invoiceLine.ProductId, location.LocationId, batch1, 1m, 1.1111m),
            new SoldAllocationFact(invoiceLine.SourceOrderLineId, invoiceLine.ProductId, location.LocationId, batch2, 1m, 2.2222m),
            new SoldAllocationFact(invoiceLine.SourceOrderLineId, invoiceLine.ProductId, location.LocationId, batch3, 1m, 3.3333m)
        };

        var result = CreateCalculator().Calculate(
            invoice,
            [new SalesReturnLineRequest(invoiceLine.InvoiceLineId, 3m, ReturnDisposition.RESTOCK)],
            originalAllocations,
            new Dictionary<(Guid, Guid), decimal>(),
            new Dictionary<Guid, (decimal, decimal)>(),
            new Dictionary<Guid, InventoryLocation> { [location.LocationId] = location },
            CreateDefaultLocationsMap(location),
            issueCashRefund: true);

        Assert.True(result.IsSuccess);
        var plan = result.Value!;
        Assert.Equal(3, plan.Slices.Count);

        Assert.Equal((batch1, 1m, 1.1111m, 3.33m), (plan.Slices[0].BatchId, plan.Slices[0].QuantityBase, plan.Slices[0].UnitCostBase, plan.Slices[0].RefundAmount));
        Assert.Equal((batch2, 1m, 2.2222m, 3.33m), (plan.Slices[1].BatchId, plan.Slices[1].QuantityBase, plan.Slices[1].UnitCostBase, plan.Slices[1].RefundAmount));
        Assert.Equal((batch3, 1m, 3.3333m, 3.34m), (plan.Slices[2].BatchId, plan.Slices[2].QuantityBase, plan.Slices[2].UnitCostBase, plan.Slices[2].RefundAmount));
        Assert.All(plan.Slices, slice => Assert.True(slice.RefundAmount >= 0m));
        Assert.Equal(10.00m, plan.TotalRefundAmount);
        Assert.Equal(10.00m, plan.Slices.Sum(slice => slice.RefundAmount));
    }

    [Fact]
    public void Calculate_TinyLineRefundAcrossUnevenFractionalSlices_NeverProducesNegativeLastSlice()
    {
        var location = InventoryLocation.CreateDefaultSellable(OrganizationId, BranchId, FixedUtcNow);
        var batch1 = Guid.Parse("70000000-0000-0000-0000-000000000021");
        var batch2 = Guid.Parse("70000000-0000-0000-0000-000000000022");
        var batch3 = Guid.Parse("70000000-0000-0000-0000-000000000023");
        var batch4 = Guid.Parse("70000000-0000-0000-0000-000000000024");

        // 0.02 total across [0.5, 0.5, 0.5, 0.1] = 1.6 base units -> raw proportional 0.01 * 3 = 0.03 would overflow without clamp.
        var invoice = CreateSingleLineInvoice(
            enteredQty: 1m,
            conversionSnapshot: 1.6m,
            unitPriceSnapshot: 0.02m);
        var invoiceLine = invoice.Lines.Single();

        var originalAllocations = new[]
        {
            new SoldAllocationFact(invoiceLine.SourceOrderLineId, invoiceLine.ProductId, location.LocationId, batch1, 0.5m, 0.01m),
            new SoldAllocationFact(invoiceLine.SourceOrderLineId, invoiceLine.ProductId, location.LocationId, batch2, 0.5m, 0.01m),
            new SoldAllocationFact(invoiceLine.SourceOrderLineId, invoiceLine.ProductId, location.LocationId, batch3, 0.5m, 0.01m),
            new SoldAllocationFact(invoiceLine.SourceOrderLineId, invoiceLine.ProductId, location.LocationId, batch4, 0.1m, 0.01m)
        };

        var result = CreateCalculator().Calculate(
            invoice,
            [new SalesReturnLineRequest(invoiceLine.InvoiceLineId, 1.6m, ReturnDisposition.RESTOCK)],
            originalAllocations,
            new Dictionary<(Guid, Guid), decimal>(),
            new Dictionary<Guid, (decimal, decimal)>(),
            new Dictionary<Guid, InventoryLocation> { [location.LocationId] = location },
            CreateDefaultLocationsMap(location),
            issueCashRefund: true);

        Assert.True(result.IsSuccess);
        var plan = result.Value!;
        Assert.Equal(4, plan.Slices.Count);
        Assert.All(plan.Slices, slice => Assert.True(slice.RefundAmount >= 0m));
        Assert.Equal(0.02m, plan.TotalRefundAmount);
        Assert.Equal(0.02m, plan.Slices.Sum(slice => slice.RefundAmount));
    }

    [Fact]
    public void Calculate_TotalRefundExceedsRemainingInvoiceRefundableBalance_Returns422ValidationErrorOnInvoiceId()
    {
        var location = InventoryLocation.CreateDefaultSellable(OrganizationId, BranchId, FixedUtcNow);
        var batchId = Guid.Parse("70000000-0000-0000-0000-000000000031");
        var invoice = CreateSingleLineInvoice(
            enteredQty: 2m,
            conversionSnapshot: 1m,
            unitPriceSnapshot: 50.00m); // PaidAmount = 100.00
        var invoiceLine = invoice.Lines.Single();

        // Simulate 60.00 already refunded on the invoice while this line has no prior refund recorded.
        invoice.ApplyRefund(60.00m, FixedUtcNow.AddMinutes(5));

        var result = CreateCalculator().Calculate(
            invoice,
            [new SalesReturnLineRequest(invoiceLine.InvoiceLineId, 2m, ReturnDisposition.RESTOCK)],
            [new SoldAllocationFact(invoiceLine.SourceOrderLineId, invoiceLine.ProductId, location.LocationId, batchId, 2m, 10m)],
            new Dictionary<(Guid, Guid), decimal>(),
            new Dictionary<Guid, (decimal, decimal)>(),
            new Dictionary<Guid, InventoryLocation> { [location.LocationId] = location },
            CreateDefaultLocationsMap(location),
            issueCashRefund: true);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.VALIDATION_ERROR, result.ErrorCode);
        var detail = Assert.Single(result.ErrorDetails!);
        Assert.Equal("invoice_id", detail.Field);
    }

    #endregion

    #region 5. Non-Refund Return (issueCashRefund = false)

    [Fact]
    public void Calculate_IssueCashRefundFalse_SetsZeroRefundAmountsAndCreatesNotRefundedPostedSalesReturn()
    {
        var location = InventoryLocation.CreateDefaultSellable(OrganizationId, BranchId, FixedUtcNow);
        var batch1 = Guid.Parse("70000000-0000-0000-0000-000000000041");
        var batch2 = Guid.Parse("70000000-0000-0000-0000-000000000042");

        var invoice = CreateSingleLineInvoice(
            enteredQty: 2m,
            conversionSnapshot: 1m,
            unitPriceSnapshot: 40.00m);
        var invoiceLine = invoice.Lines.Single();

        // Even if the invoice is already financially fully refunded, a non-cash return still succeeds with 0m.
        invoice.ApplyRefund(80.00m, FixedUtcNow.AddMinutes(5));

        var result = CreateCalculator().Calculate(
            invoice,
            [new SalesReturnLineRequest(invoiceLine.InvoiceLineId, 2m, ReturnDisposition.RESTOCK)],
            [
                new SoldAllocationFact(invoiceLine.SourceOrderLineId, invoiceLine.ProductId, location.LocationId, batch1, 1m, 10m),
                new SoldAllocationFact(invoiceLine.SourceOrderLineId, invoiceLine.ProductId, location.LocationId, batch2, 1m, 12m)
            ],
            new Dictionary<(Guid, Guid), decimal>(),
            new Dictionary<Guid, (decimal, decimal)>(),
            new Dictionary<Guid, InventoryLocation> { [location.LocationId] = location },
            CreateDefaultLocationsMap(location),
            issueCashRefund: false);

        Assert.True(result.IsSuccess);
        var plan = result.Value!;
        Assert.Equal(2, plan.Slices.Count);
        Assert.Equal(0m, plan.TotalRefundAmount);
        Assert.All(plan.Slices, slice => Assert.Equal(0m, slice.RefundAmount));

        var returnId = Guid.NewGuid();
        var domainLines = plan.Slices
            .Select(slice => SalesReturnLine.Create(
                OrganizationId,
                returnId,
                invoice.InvoiceId,
                invoice.BranchId,
                slice.InvoiceLineId,
                slice.ProductId,
                slice.BatchId,
                slice.DestinationLocationId,
                slice.QuantityBase,
                slice.RefundAmount,
                slice.Disposition))
            .ToList();

        var salesReturn = SalesReturn.CreatePosted(
            OrganizationId,
            invoice.InvoiceId,
            invoice.BranchId,
            ReceiverEmployeeId,
            approvedByEmployeeId: null,
            "RET-2026-0001",
            "EXCHANGE_ONLY",
            "idem-non-refund",
            FixedUtcNow,
            domainLines,
            expectedRefundAmount: plan.TotalRefundAmount,
            returnId: returnId);

        Assert.Equal(0m, salesReturn.RefundAmount);
        Assert.Equal(SalesRefundStatus.NOT_REFUNDED, salesReturn.RefundStatus);
    }

    #endregion

    #region 6. Line Validation & Multi-Location Same-Batch Prior Return Deduction

    [Fact]
    public void Calculate_MissingOrDuplicateInvoiceLineId_Returns422WithExactIndexedField()
    {
        var location = InventoryLocation.CreateDefaultSellable(OrganizationId, BranchId, FixedUtcNow);
        var invoice = CreateSingleLineInvoice();
        var validLineId = invoice.Lines.Single().InvoiceLineId;
        var unknownLineId = Guid.Parse("88888888-8888-8888-8888-888888888888");
        var calculator = CreateCalculator();

        var missingResult = calculator.Calculate(
            invoice,
            [new SalesReturnLineRequest(unknownLineId, 1m, ReturnDisposition.RESTOCK)],
            Array.Empty<SoldAllocationFact>(),
            new Dictionary<(Guid, Guid), decimal>(),
            new Dictionary<Guid, (decimal, decimal)>(),
            new Dictionary<Guid, InventoryLocation>(),
            CreateDefaultLocationsMap(location),
            issueCashRefund: true);

        Assert.False(missingResult.IsSuccess);
        Assert.Equal(ErrorCode.VALIDATION_ERROR, missingResult.ErrorCode);
        Assert.Equal("lines[0].invoice_line_id", Assert.Single(missingResult.ErrorDetails!).Field);

        var duplicateResult = calculator.Calculate(
            invoice,
            [
                new SalesReturnLineRequest(validLineId, 1m, ReturnDisposition.RESTOCK),
                new SalesReturnLineRequest(validLineId, 1m, ReturnDisposition.RESTOCK)
            ],
            Array.Empty<SoldAllocationFact>(),
            new Dictionary<(Guid, Guid), decimal>(),
            new Dictionary<Guid, (decimal, decimal)>(),
            new Dictionary<Guid, InventoryLocation>(),
            CreateDefaultLocationsMap(location),
            issueCashRefund: true);

        Assert.False(duplicateResult.IsSuccess);
        Assert.Equal(ErrorCode.VALIDATION_ERROR, duplicateResult.ErrorCode);
        var dupDetail = Assert.Single(duplicateResult.ErrorDetails!);
        Assert.Equal("lines[1].invoice_line_id", dupDetail.Field);
    }

    [Fact]
    public void Calculate_OverReturnAcrossCumulativePriorReturns_Returns422WithRemainingQuantityOnIndexedField()
    {
        var location = InventoryLocation.CreateDefaultSellable(OrganizationId, BranchId, FixedUtcNow);
        var batchId = Guid.Parse("70000000-0000-0000-0000-000000000051");
        var invoice = CreateSingleLineInvoice(enteredQty: 5m, conversionSnapshot: 1m, unitPriceSnapshot: 10m);
        var invoiceLine = invoice.Lines.Single();

        var result = CreateCalculator().Calculate(
            invoice,
            [new SalesReturnLineRequest(invoiceLine.InvoiceLineId, 2.5m, ReturnDisposition.RESTOCK)],
            [new SoldAllocationFact(invoiceLine.SourceOrderLineId, invoiceLine.ProductId, location.LocationId, batchId, 5m, 4m)],
            new Dictionary<(Guid, Guid), decimal> { [(invoiceLine.InvoiceLineId, batchId)] = 3m },
            new Dictionary<Guid, (decimal, decimal)> { [invoiceLine.InvoiceLineId] = (3m, 30m) },
            new Dictionary<Guid, InventoryLocation> { [location.LocationId] = location },
            CreateDefaultLocationsMap(location),
            issueCashRefund: true);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.VALIDATION_ERROR, result.ErrorCode);
        var detail = Assert.Single(result.ErrorDetails!);
        Assert.Equal("lines[0].quantity_base", detail.Field);
        Assert.Contains("2", detail.Issue, StringComparison.Ordinal);
    }

    [Fact]
    public void Calculate_MultiLocationSameBatchPriorReturn_DeductsSequentiallyWithoutDoubleSubtracting()
    {
        var loc1 = InventoryLocation.Create(OrganizationId, BranchId, "SHELF-A", "Shelf A", LocationType.SELLABLE, true, FixedUtcNow);
        var loc2 = InventoryLocation.Create(OrganizationId, BranchId, "SHELF-B", "Shelf B", LocationType.SELLABLE, true, FixedUtcNow);
        var sharedBatchId = Guid.Parse("70000000-0000-0000-0000-000000000061");

        // Sold 5 units of the exact same batch across Loc1 (3 units @ 1.10) then Loc2 (2 units @ 1.20).
        var invoice = CreateSingleLineInvoice(enteredQty: 5m, conversionSnapshot: 1m, unitPriceSnapshot: 20m);
        var invoiceLine = invoice.Lines.Single();

        var originalAllocations = new[]
        {
            new SoldAllocationFact(invoiceLine.SourceOrderLineId, invoiceLine.ProductId, loc1.LocationId, sharedBatchId, 3m, 1.10m),
            new SoldAllocationFact(invoiceLine.SourceOrderLineId, invoiceLine.ProductId, loc2.LocationId, sharedBatchId, 2m, 1.20m)
        };
        var locationsById = new Dictionary<Guid, InventoryLocation>
        {
            [loc1.LocationId] = loc1,
            [loc2.LocationId] = loc2
        };
        var defaultsByType = CreateDefaultLocationsMap(loc1);
        var calculator = CreateCalculator();

        // 2 units already returned -> remaining pool is 1 from Loc1 + 2 from Loc2 = 3 total (not 1 + 0!).
        var successResult = calculator.Calculate(
            invoice,
            [new SalesReturnLineRequest(invoiceLine.InvoiceLineId, 3m, ReturnDisposition.RESTOCK)],
            originalAllocations,
            new Dictionary<(Guid, Guid), decimal> { [(invoiceLine.InvoiceLineId, sharedBatchId)] = 2m },
            new Dictionary<Guid, (decimal, decimal)> { [invoiceLine.InvoiceLineId] = (2m, 40m) },
            locationsById,
            defaultsByType,
            issueCashRefund: true);

        Assert.True(successResult.IsSuccess);
        var slices = successResult.Value!.Slices;
        Assert.Equal(2, slices.Count);
        Assert.Equal((loc1.LocationId, sharedBatchId, 1m, 1.10m), (slices[0].OriginalLocationId, slices[0].BatchId, slices[0].QuantityBase, slices[0].UnitCostBase));
        Assert.Equal((loc2.LocationId, sharedBatchId, 2m, 1.20m), (slices[1].OriginalLocationId, slices[1].BatchId, slices[1].QuantityBase, slices[1].UnitCostBase));

        // 4 units already returned -> completely exhausts Loc1 (3) and consumes 1 from Loc2, leaving 1 at Loc2.
        var exhaustedLoc1Result = calculator.Calculate(
            invoice,
            [new SalesReturnLineRequest(invoiceLine.InvoiceLineId, 1m, ReturnDisposition.RESTOCK)],
            originalAllocations,
            new Dictionary<(Guid, Guid), decimal> { [(invoiceLine.InvoiceLineId, sharedBatchId)] = 4m },
            new Dictionary<Guid, (decimal, decimal)> { [invoiceLine.InvoiceLineId] = (4m, 80m) },
            locationsById,
            defaultsByType,
            issueCashRefund: true);

        Assert.True(exhaustedLoc1Result.IsSuccess);
        var singleSlice = Assert.Single(exhaustedLoc1Result.Value!.Slices);
        Assert.Equal(loc2.LocationId, singleSlice.OriginalLocationId);
        Assert.Equal(1m, singleSlice.QuantityBase);
        Assert.Equal(1.20m, singleSlice.UnitCostBase);

        // Requesting 3.01 when 3 remain fails cleanly.
        var overResult = calculator.Calculate(
            invoice,
            [new SalesReturnLineRequest(invoiceLine.InvoiceLineId, 3.01m, ReturnDisposition.RESTOCK)],
            originalAllocations,
            new Dictionary<(Guid, Guid), decimal> { [(invoiceLine.InvoiceLineId, sharedBatchId)] = 2m },
            new Dictionary<Guid, (decimal, decimal)> { [invoiceLine.InvoiceLineId] = (2m, 40m) },
            locationsById,
            defaultsByType,
            issueCashRefund: true);

        Assert.False(overResult.IsSuccess);
        Assert.Equal(ErrorCode.VALIDATION_ERROR, overResult.ErrorCode);
        Assert.Equal("lines[0].quantity_base", Assert.Single(overResult.ErrorDetails!).Field);
    }

    #endregion

    #region 7. Server-Selected Destination Location & Conflict Guard

    [Fact]
    public void Calculate_DestinationLocationResolution_RoutesRestockQuarantineAndScrapDeterministically()
    {
        var mainSellable = InventoryLocation.CreateDefaultSellable(OrganizationId, BranchId, FixedUtcNow);
        var mainQuarantine = InventoryLocation.CreateDefaultQuarantine(OrganizationId, BranchId, FixedUtcNow);
        var mainScrap = InventoryLocation.CreateDefaultScrap(OrganizationId, BranchId, FixedUtcNow);
        var activeShelf = InventoryLocation.Create(OrganizationId, BranchId, "SHELF-1", "Shelf 1", LocationType.SELLABLE, true, FixedUtcNow);
        var deactivatedShelf = InventoryLocation.Create(OrganizationId, BranchId, "SHELF-OLD", "Old Shelf", LocationType.SELLABLE, true, FixedUtcNow);
        deactivatedShelf.UpdateDetails("Old Shelf", isSellable: true, isActive: false, FixedUtcNow);
        var nonSellableOrigin = InventoryLocation.Create(OrganizationId, BranchId, "SHELF-NOSALE", "Non-Sellable", LocationType.SELLABLE, false, FixedUtcNow);

        var line1Id = Guid.Parse("90000000-0000-0000-0000-000000000001");
        var line2Id = Guid.Parse("90000000-0000-0000-0000-000000000002");
        var line3Id = Guid.Parse("90000000-0000-0000-0000-000000000003");
        var line4Id = Guid.Parse("90000000-0000-0000-0000-000000000004");
        var line5Id = Guid.Parse("90000000-0000-0000-0000-000000000005");

        var invoice = CreateMultiLineInvoice(line1Id, line2Id, line3Id, line4Id, line5Id);
        var invoiceLines = invoice.Lines.ToDictionary(l => l.InvoiceLineId);
        var batchId = Guid.Parse("70000000-0000-0000-0000-000000000071");

        var allocations = new[]
        {
            new SoldAllocationFact(invoiceLines[line1Id].SourceOrderLineId, invoiceLines[line1Id].ProductId, activeShelf.LocationId, batchId, 1m, 5m),
            new SoldAllocationFact(invoiceLines[line2Id].SourceOrderLineId, invoiceLines[line2Id].ProductId, deactivatedShelf.LocationId, batchId, 1m, 5m),
            new SoldAllocationFact(invoiceLines[line3Id].SourceOrderLineId, invoiceLines[line3Id].ProductId, nonSellableOrigin.LocationId, batchId, 1m, 5m),
            new SoldAllocationFact(invoiceLines[line4Id].SourceOrderLineId, invoiceLines[line4Id].ProductId, activeShelf.LocationId, batchId, 1m, 5m),
            new SoldAllocationFact(invoiceLines[line5Id].SourceOrderLineId, invoiceLines[line5Id].ProductId, activeShelf.LocationId, batchId, 1m, 5m)
        };

        var originalLocations = new Dictionary<Guid, InventoryLocation>
        {
            [activeShelf.LocationId] = activeShelf,
            [deactivatedShelf.LocationId] = deactivatedShelf,
            [nonSellableOrigin.LocationId] = nonSellableOrigin
        };
        var defaultsByType = new Dictionary<LocationType, InventoryLocation>
        {
            [LocationType.SELLABLE] = mainSellable,
            [LocationType.QUARANTINE] = mainQuarantine,
            [LocationType.SCRAP] = mainScrap
        };

        var result = CreateCalculator().Calculate(
            invoice,
            [
                new SalesReturnLineRequest(line1Id, 1m, ReturnDisposition.RESTOCK),
                new SalesReturnLineRequest(line2Id, 1m, ReturnDisposition.RESTOCK),
                new SalesReturnLineRequest(line3Id, 1m, ReturnDisposition.RESTOCK),
                new SalesReturnLineRequest(line4Id, 1m, ReturnDisposition.QUARANTINE),
                new SalesReturnLineRequest(line5Id, 1m, ReturnDisposition.SCRAP)
            ],
            allocations,
            new Dictionary<(Guid, Guid), decimal>(),
            new Dictionary<Guid, (decimal, decimal)>(),
            originalLocations,
            defaultsByType,
            issueCashRefund: true);

        Assert.True(result.IsSuccess);
        var slices = result.Value!.Slices;
        Assert.Equal(5, slices.Count);

        Assert.Equal(activeShelf.LocationId, slices[0].DestinationLocationId);
        Assert.Equal(mainSellable.LocationId, slices[1].DestinationLocationId);
        Assert.Equal(mainSellable.LocationId, slices[2].DestinationLocationId);
        Assert.Equal(mainQuarantine.LocationId, slices[3].DestinationLocationId);
        Assert.Equal(mainScrap.LocationId, slices[4].DestinationLocationId);
    }

    [Theory]
    [InlineData(ReturnDisposition.RESTOCK)]
    [InlineData(ReturnDisposition.QUARANTINE)]
    [InlineData(ReturnDisposition.SCRAP)]
    public void Calculate_MissingRequiredActiveDefaultLocation_Returns409ConflictWithoutThrowing(
        ReturnDisposition disposition)
    {
        var inactiveOriginal = InventoryLocation.Create(OrganizationId, BranchId, "SHELF-DEAD", "Dead", LocationType.SELLABLE, true, FixedUtcNow);
        inactiveOriginal.UpdateDetails("Dead", isSellable: true, isActive: false, FixedUtcNow);

        var invoice = CreateSingleLineInvoice();
        var invoiceLine = invoice.Lines.Single();
        var batchId = Guid.Parse("70000000-0000-0000-0000-000000000081");

        var result = CreateCalculator().Calculate(
            invoice,
            [new SalesReturnLineRequest(invoiceLine.InvoiceLineId, 1m, disposition)],
            [new SoldAllocationFact(invoiceLine.SourceOrderLineId, invoiceLine.ProductId, inactiveOriginal.LocationId, batchId, 1m, 5m)],
            new Dictionary<(Guid, Guid), decimal>(),
            new Dictionary<Guid, (decimal, decimal)>(),
            new Dictionary<Guid, InventoryLocation> { [inactiveOriginal.LocationId] = inactiveOriginal },
            new Dictionary<LocationType, InventoryLocation>(),
            issueCashRefund: true);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.CONFLICT, result.ErrorCode);
    }

    #endregion

    #region 8. DI Registration Verification

    [Fact]
    public void AddSalesCheckoutAndReturnsApplicationServices_RegistersReturnPolicyAndCalculatorAsScoped()
    {
        var services = new ServiceCollection();

        services.AddSalesCheckoutAndReturnsApplicationServices();

        var policyDescriptor = Assert.Single(services, d => d.ServiceType == typeof(SalesReturnPolicyEvaluator));
        Assert.Equal(typeof(SalesReturnPolicyEvaluator), policyDescriptor.ImplementationType);
        Assert.Equal(ServiceLifetime.Scoped, policyDescriptor.Lifetime);

        var calculatorDescriptor = Assert.Single(services, d => d.ServiceType == typeof(SalesReturnAllocationAndRefundCalculator));
        Assert.Equal(typeof(SalesReturnAllocationAndRefundCalculator), calculatorDescriptor.ImplementationType);
        Assert.Equal(ServiceLifetime.Scoped, calculatorDescriptor.Lifetime);
    }

    #endregion

    #region Helpers

    private static SalesInvoice CreateSingleLineInvoice(
        Guid? branchId = null,
        DateTimeOffset? issuedAt = null,
        decimal enteredQty = 1m,
        decimal conversionSnapshot = 1m,
        decimal unitPriceSnapshot = 25.00m)
    {
        var invoiceId = Guid.NewGuid();
        var quantityBase = Math.Round(enteredQty * conversionSnapshot, 4, MidpointRounding.AwayFromZero);
        var netAmount = Math.Round(enteredQty * unitPriceSnapshot, 2, MidpointRounding.AwayFromZero);

        var line = SalesInvoiceLine.Create(
            OrganizationId,
            invoiceId,
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            enteredQty,
            conversionSnapshot,
            quantityBase,
            unitPriceSnapshot,
            discountAmount: 0m,
            taxRateSnapshot: 0m,
            netAmount: netAmount,
            taxAmount: 0m,
            lineTotal: netAmount,
            unitCostSnapshot: 5.00m);

        return SalesInvoice.Issue(
            OrganizationId,
            branchId ?? BranchId,
            Guid.NewGuid(),
            "INV-2026-0001",
            "EGP",
            [line],
            issuedAt ?? FixedUtcNow,
            invoiceId: invoiceId);
    }

    private static SalesInvoice CreateMultiLineInvoice(params Guid[] invoiceLineIds)
    {
        var invoiceId = Guid.NewGuid();
        var lines = invoiceLineIds
            .Select(lineId => SalesInvoiceLine.Create(
                OrganizationId,
                invoiceId,
                Guid.NewGuid(),
                Guid.NewGuid(),
                Guid.NewGuid(),
                enteredQty: 1m,
                conversionSnapshot: 1m,
                quantityBase: 1m,
                unitPriceSnapshot: 10m,
                discountAmount: 0m,
                taxRateSnapshot: 0m,
                netAmount: 10m,
                taxAmount: 0m,
                lineTotal: 10m,
                unitCostSnapshot: 5m,
                invoiceLineId: lineId))
            .ToList();

        return SalesInvoice.Issue(
            OrganizationId,
            BranchId,
            Guid.NewGuid(),
            "INV-2026-0002",
            "EGP",
            lines,
            FixedUtcNow,
            invoiceId: invoiceId);
    }

    private static Dictionary<LocationType, InventoryLocation> CreateDefaultLocationsMap(InventoryLocation sellable) =>
        new()
        {
            [LocationType.SELLABLE] = sellable,
            [LocationType.QUARANTINE] = InventoryLocation.CreateDefaultQuarantine(OrganizationId, BranchId, FixedUtcNow),
            [LocationType.SCRAP] = InventoryLocation.CreateDefaultScrap(OrganizationId, BranchId, FixedUtcNow)
        };

    #endregion
}

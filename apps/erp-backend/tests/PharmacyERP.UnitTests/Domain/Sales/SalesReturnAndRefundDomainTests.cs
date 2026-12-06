namespace PharmacyERP.UnitTests.Domain.Sales;

public class SalesReturnAndRefundDomainTests
{
    private readonly Guid _organizationId = Guid.NewGuid();
    private readonly Guid _branchId = Guid.NewGuid();
    private readonly Guid _invoiceId = Guid.NewGuid();
    private readonly Guid _invoiceLineId = Guid.NewGuid();
    private readonly Guid _productId = Guid.NewGuid();
    private readonly Guid _batchId = Guid.NewGuid();
    private readonly Guid _locationId = Guid.NewGuid();
    private readonly Guid _productUomId = Guid.NewGuid();
    private readonly Guid _cashierEmployeeId = Guid.NewGuid();
    private readonly Guid _managerEmployeeId = Guid.NewGuid();
    private readonly DateTimeOffset _now = new(2026, 6, 15, 14, 0, 0, TimeSpan.Zero);

    #region SalesReturn & SalesReturnLine Tests

    [Theory]
    [InlineData(ReturnDisposition.RESTOCK)]
    [InlineData(ReturnDisposition.QUARANTINE)]
    [InlineData(ReturnDisposition.SCRAP)]
    public void SalesReturnLine_Create_AcceptsDefinedDispositionsAndExplicitId(ReturnDisposition disposition)
    {
        var returnId = Guid.NewGuid();
        var explicitReturnLineId = Guid.NewGuid();

        var line = SalesReturnLine.Create(
            organizationId: _organizationId,
            returnId: returnId,
            invoiceId: _invoiceId,
            branchId: _branchId,
            invoiceLineId: _invoiceLineId,
            productId: _productId,
            batchId: _batchId,
            destinationLocationId: _locationId,
            quantityBase: 2.5000m,
            refundAmount: 40.00m,
            disposition: disposition,
            returnLineId: explicitReturnLineId);

        Assert.Equal(explicitReturnLineId, line.ReturnLineId);
        Assert.Equal(disposition, line.Disposition);
        Assert.Equal(2.5000m, line.QuantityBase);
        Assert.Equal(40.00m, line.RefundAmount);
    }

    [Fact]
    public void SalesReturnLine_Create_RejectsInvalidIdsQuantityRefundAndDisposition()
    {
        var returnId = Guid.NewGuid();

        Assert.Throws<ArgumentException>(() =>
            SalesReturnLine.Create(Guid.Empty, returnId, _invoiceId, _branchId, _invoiceLineId, _productId, _batchId, _locationId, 1m, 10m, ReturnDisposition.RESTOCK));
        Assert.Throws<ArgumentException>(() =>
            SalesReturnLine.Create(_organizationId, returnId, _invoiceId, _branchId, _invoiceLineId, _productId, _batchId, Guid.Empty, 1m, 10m, ReturnDisposition.RESTOCK));
        Assert.Throws<ArgumentException>(() =>
            SalesReturnLine.Create(_organizationId, returnId, _invoiceId, _branchId, _invoiceLineId, _productId, _batchId, _locationId, 1m, 10m, ReturnDisposition.RESTOCK, Guid.Empty));

        Assert.Throws<SalesDomainException>(() =>
            SalesReturnLine.Create(_organizationId, returnId, _invoiceId, _branchId, _invoiceLineId, _productId, _batchId, _locationId, 0m, 10m, ReturnDisposition.RESTOCK));
        Assert.Throws<InvalidSalesRefundAmountException>(() =>
            SalesReturnLine.Create(_organizationId, returnId, _invoiceId, _branchId, _invoiceLineId, _productId, _batchId, _locationId, 1m, -0.01m, ReturnDisposition.RESTOCK));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            SalesReturnLine.Create(_organizationId, returnId, _invoiceId, _branchId, _invoiceLineId, _productId, _batchId, _locationId, 1m, 10m, (ReturnDisposition)99));
    }

    [Fact]
    public void SalesReturn_CreatePosted_ReconcilesLineRefundsAndSetsRefundStatus()
    {
        var returnId = Guid.NewGuid();
        var line1 = SalesReturnLine.Create(
            _organizationId, returnId, _invoiceId, _branchId, _invoiceLineId,
            _productId, _batchId, _locationId, 1m, 15.005m, ReturnDisposition.RESTOCK);
        var line2 = SalesReturnLine.Create(
            _organizationId, returnId, _invoiceId, _branchId, Guid.NewGuid(),
            _productId, _batchId, _locationId, 1m, 10.020m, ReturnDisposition.QUARANTINE);

        // Sum = 25.025 -> AwayFromZero rounds to 25.03.
        var postedReturn = SalesReturn.CreatePosted(
            organizationId: _organizationId,
            invoiceId: _invoiceId,
            branchId: _branchId,
            receivedByEmployeeId: _cashierEmployeeId,
            approvedByEmployeeId: _managerEmployeeId,
            returnNo: " RET-2026-0001 ",
            reasonCode: " DAMAGED_PACK ",
            idempotencyKey: " ret-key-1 ",
            receivedAt: _now,
            lines: [line1, line2],
            expectedRefundAmount: 25.03m);

        Assert.Equal(returnId, postedReturn.ReturnId);
        Assert.Equal("RET-2026-0001", postedReturn.ReturnNo);
        Assert.Equal("DAMAGED_PACK", postedReturn.ReasonCode);
        Assert.Equal("ret-key-1", postedReturn.IdempotencyKey);
        Assert.Equal(SalesReturnStatus.POSTED, postedReturn.Status);
        Assert.Equal(25.03m, postedReturn.RefundAmount);
        Assert.Equal(SalesRefundStatus.REFUNDED, postedReturn.RefundStatus);
        Assert.Equal(_managerEmployeeId, postedReturn.ApprovedByEmployeeId);

        // Zero-refund return sets RefundStatus = NOT_REFUNDED.
        var zeroReturnId = Guid.NewGuid();
        var zeroLine = SalesReturnLine.Create(
            _organizationId, zeroReturnId, _invoiceId, _branchId, _invoiceLineId,
            _productId, _batchId, _locationId, 1m, 0m, ReturnDisposition.SCRAP);
        var zeroRefundReturn = SalesReturn.CreatePosted(
            _organizationId, _invoiceId, _branchId, _cashierEmployeeId, null,
            "RET-2026-0002", "ZERO_VALUE_SCRAP", "ret-key-2", _now, [zeroLine], expectedRefundAmount: 0m, returnId: zeroReturnId);

        Assert.Equal(0m, zeroRefundReturn.RefundAmount);
        Assert.Equal(SalesRefundStatus.NOT_REFUNDED, zeroRefundReturn.RefundStatus);
    }

    [Fact]
    public void SalesReturn_CreatePosted_EnforcesSeparationOfDutiesOwnershipAndExpectedRefund()
    {
        var returnId = Guid.NewGuid();
        var validLine = SalesReturnLine.Create(
            _organizationId, returnId, _invoiceId, _branchId, _invoiceLineId,
            _productId, _batchId, _locationId, 1m, 20m, ReturnDisposition.RESTOCK);

        // Self-approval violates separation of duties.
        Assert.Throws<SalesDomainException>(() => SalesReturn.CreatePosted(
            _organizationId, _invoiceId, _branchId, _cashierEmployeeId, _cashierEmployeeId,
            "RET-1", "EXPIRED", "key-1", _now, [validLine], returnId: returnId));

        // Empty Guid approver is rejected.
        Assert.Throws<ArgumentException>(() => SalesReturn.CreatePosted(
            _organizationId, _invoiceId, _branchId, _cashierEmployeeId, Guid.Empty,
            "RET-1", "EXPIRED", "key-1", _now, [validLine], returnId: returnId));

        // Null/empty/null-item lines rejected.
        Assert.Throws<SalesDomainException>(() => SalesReturn.CreatePosted(
            _organizationId, _invoiceId, _branchId, _cashierEmployeeId, null,
            "RET-1", "EXPIRED", "key-1", _now, null!, returnId: returnId));
        Assert.Throws<SalesDomainException>(() => SalesReturn.CreatePosted(
            _organizationId, _invoiceId, _branchId, _cashierEmployeeId, null,
            "RET-1", "EXPIRED", "key-1", _now, [], returnId: returnId));
        Assert.Throws<SalesDomainException>(() => SalesReturn.CreatePosted(
            _organizationId, _invoiceId, _branchId, _cashierEmployeeId, null,
            "RET-1", "EXPIRED", "key-1", _now, [null!], returnId: returnId));

        // Line with mismatched branch / invoice / return / organization is rejected.
        var mismatchedBranchLine = SalesReturnLine.Create(
            _organizationId, returnId, _invoiceId, Guid.NewGuid(), _invoiceLineId,
            _productId, _batchId, _locationId, 1m, 20m, ReturnDisposition.RESTOCK);
        Assert.Throws<SalesDomainException>(() => SalesReturn.CreatePosted(
            _organizationId, _invoiceId, _branchId, _cashierEmployeeId, null,
            "RET-1", "EXPIRED", "key-1", _now, [mismatchedBranchLine], returnId: returnId));

        // Mismatched or negative expected refund amount throws InvalidSalesRefundAmountException.
        Assert.Throws<InvalidSalesRefundAmountException>(() => SalesReturn.CreatePosted(
            _organizationId, _invoiceId, _branchId, _cashierEmployeeId, null,
            "RET-1", "EXPIRED", "key-1", _now, [validLine], expectedRefundAmount: 19.99m, returnId: returnId));
        Assert.Throws<InvalidSalesRefundAmountException>(() => SalesReturn.CreatePosted(
            _organizationId, _invoiceId, _branchId, _cashierEmployeeId, null,
            "RET-1", "EXPIRED", "key-1", _now, [validLine], expectedRefundAmount: -1m, returnId: returnId));
    }

    #endregion

    #region SalesRefund Tests

    [Fact]
    public void SalesRefund_CreateCashRefund_ValidatesPositiveCashPayoutAndExplicitId()
    {
        var returnId = Guid.NewGuid();
        var explicitRefundId = Guid.NewGuid();

        var refund = SalesRefund.CreateCashRefund(
            organizationId: _organizationId,
            branchId: _branchId,
            salesReturnId: returnId,
            invoiceId: _invoiceId,
            processedByEmployeeId: _cashierEmployeeId,
            amount: 25.50m,
            idempotencyKey: "  refund-key-1  ",
            refundedAt: _now,
            refundId: explicitRefundId);

        Assert.Equal(explicitRefundId, refund.RefundId);
        Assert.Equal(25.50m, refund.Amount);
        Assert.Equal(PaymentMethod.CASH, refund.Method);
        Assert.Equal("refund-key-1", refund.IdempotencyKey);
        Assert.Equal(_now, refund.RefundedAt);

        Assert.Throws<SalesDomainException>(() =>
            SalesRefund.CreateCashRefund(_organizationId, _branchId, returnId, _invoiceId, _cashierEmployeeId, 25m, "key", _now, (PaymentMethod)99));
        Assert.Throws<InvalidSalesRefundAmountException>(() =>
            SalesRefund.CreateCashRefund(_organizationId, _branchId, returnId, _invoiceId, _cashierEmployeeId, 0m, "key", _now));
        Assert.Throws<InvalidSalesRefundAmountException>(() =>
            SalesRefund.CreateCashRefund(_organizationId, _branchId, returnId, _invoiceId, _cashierEmployeeId, -5m, "key", _now));
        Assert.Throws<ArgumentException>(() =>
            SalesRefund.CreateCashRefund(_organizationId, _branchId, returnId, _invoiceId, _cashierEmployeeId, 10m, "key", _now, refundId: Guid.Empty));
        Assert.Throws<ArgumentException>(() =>
            SalesRefund.CreateCashRefund(_organizationId, _branchId, returnId, _invoiceId, _cashierEmployeeId, 10m, new string('R', 101), _now));
    }

    #endregion

    #region InventoryTxn & InventoryTxnLine Stage 2 Extensions Tests

    [Fact]
    public void InventoryTxn_Stage2Extensions_SupportExplicitIdsSalesLinksAndPreserveSignRules()
    {
        var explicitTxnId = Guid.NewGuid();
        var explicitLineId = Guid.NewGuid();
        var salesOrderId = Guid.NewGuid();
        var salesOrderLineId = Guid.NewGuid();

        var saleIssueTxn = InventoryTxn.CreateDraft(
            organizationId: _organizationId,
            branchId: _branchId,
            transactionNo: "INV-SALE-001",
            transactionType: InventoryTransactionType.SALE_ISSUE,
            idempotencyKey: "sale-txn-1",
            createdByEmployeeId: _cashierEmployeeId,
            now: _now,
            salesOrderId: salesOrderId,
            inventoryTxnId: explicitTxnId);

        Assert.Equal(explicitTxnId, saleIssueTxn.InventoryTxnId);
        Assert.Equal(salesOrderId, saleIssueTxn.SalesOrderId);

        // 11-parameter overload links SalesOrderLineId and preserves explicit InventoryTxnLineId.
        saleIssueTxn.AddLine(
            productId: _productId,
            locationId: _locationId,
            batchId: _batchId,
            productUomId: _productUomId,
            enteredQty: 2m,
            conversionSnapshot: 1m,
            quantityDeltaBase: -2m,
            unitCostBase: 12.50m,
            salesOrderLineId: salesOrderLineId,
            salesReturnLineId: null,
            inventoryTxnLineId: explicitLineId);

        var addedLine = Assert.Single(saleIssueTxn.Lines);
        Assert.Equal(explicitLineId, addedLine.InventoryTxnLineId);
        Assert.Equal(salesOrderLineId, addedLine.SalesOrderLineId);
        Assert.Null(addedLine.SalesReturnLineId);

        // SALE_ISSUE must reject positive delta.
        Assert.Throws<InvalidTransactionSignOrLineMathException>(() => saleIssueTxn.AddLine(
            _productId, _locationId, _batchId, _productUomId, 2m, 1m, 2m, 12.50m, salesOrderLineId));

        // Explicit Guid.Empty IDs are rejected.
        Assert.Throws<ArgumentException>(() => InventoryTxn.CreateDraft(
            _organizationId, _branchId, "INV-1", InventoryTransactionType.SALE_ISSUE, "k1", _cashierEmployeeId, inventoryTxnId: Guid.Empty));
        Assert.Throws<ArgumentException>(() => InventoryTxn.CreatePosted(
            _organizationId, _branchId, "INV-2", InventoryTransactionType.SALE_ISSUE, "k2", _cashierEmployeeId, inventoryTxnId: Guid.Empty));
        Assert.Throws<ArgumentException>(() => saleIssueTxn.AddLine(
            _productId, _locationId, _batchId, _productUomId, 1m, 1m, -1m, 10m, salesOrderLineId, null, Guid.Empty));

        // SALES_RETURN_IN links SalesReturnLineId and requires positive delta.
        var salesReturnId = Guid.NewGuid();
        var salesReturnLineId = Guid.NewGuid();
        var returnTxnId = Guid.NewGuid();
        var returnTxn = InventoryTxn.CreateDraft(
            _organizationId, _branchId, "INV-RET-001", InventoryTransactionType.SALES_RETURN_IN, "ret-txn-1", _cashierEmployeeId,
            now: _now, salesReturnId: salesReturnId, inventoryTxnId: returnTxnId);

        returnTxn.AddLine(
            _productId, _locationId, _batchId, _productUomId, 1m, 1m, 1m, 12.50m,
            salesOrderLineId: null, salesReturnLineId: salesReturnLineId);

        Assert.Equal(salesReturnLineId, returnTxn.Lines.Single().SalesReturnLineId);
        Assert.Throws<InvalidTransactionSignOrLineMathException>(() => returnTxn.AddLine(
            _productId, _locationId, _batchId, _productUomId, 1m, 1m, -1m, 12.50m,
            salesOrderLineId: null, salesReturnLineId: salesReturnLineId));

        // CreatePosted forwards explicit inventoryTxnId and locks mutations.
        var postedId = Guid.NewGuid();
        var postedTxn = InventoryTxn.CreatePosted(
            _organizationId, _branchId, "INV-POSTED-1", InventoryTransactionType.SALE_ISSUE, "k-posted", _cashierEmployeeId,
            now: _now, inventoryTxnId: postedId);
        Assert.Equal(postedId, postedTxn.InventoryTxnId);
        Assert.Equal(InventoryTransactionStatus.POSTED, postedTxn.Status);
        Assert.Throws<ImmutablePostedTransactionException>(() => postedTxn.AddLine(
            _productId, _locationId, _batchId, _productUomId, 1m, 1m, -1m, 10m, salesOrderLineId));
    }

    [Fact]
    public void InventoryTxn_Stage1Overloads_RemainBackwardsCompatible()
    {
        var txn = InventoryTxn.CreateDraft(
            _organizationId, _branchId, "INV-ADJ-1", InventoryTransactionType.ADJUSTMENT_IN, "adj-key-1", _cashierEmployeeId, _now);

        Assert.NotEqual(Guid.Empty, txn.InventoryTxnId);

        txn.AddLine(_productId, _locationId, _batchId, _productUomId, 3m, 1m, 3m, 5m);
        var line = Assert.Single(txn.Lines);
        Assert.NotEqual(Guid.Empty, line.InventoryTxnLineId);
        Assert.Null(line.SalesOrderLineId);
        Assert.Null(line.SalesReturnLineId);
    }

    #endregion

    #region BranchEnrollment Runtime Credential Tests

    [Fact]
    public void BranchEnrollment_RedeemWithRuntimeCredential_StoresDefensiveCopyAndExpiry()
    {
        var tokenHash = Enumerable.Range(1, 32).Select(value => (byte)value).ToArray();
        var runtimeHash = Enumerable.Range(100, 32).Select(value => (byte)value).ToArray();
        var expectedRuntimeHash = runtimeHash.ToArray();

        var enrollment = BranchEnrollment.Create(_organizationId, _branchId, tokenHash, _now.AddMinutes(30), _now);
        var redeemTime = _now.AddMinutes(5);
        var runtimeExpiry = _now.AddDays(30);

        enrollment.Redeem(redeemTime, runtimeHash, runtimeExpiry);

        // Mutating caller's input buffer and getter's returned copy must not affect stored state.
        runtimeHash[0] = 0;
        var exposedHash = enrollment.RuntimeCredentialHash!;
        exposedHash[1] = 0;

        Assert.Equal(redeemTime, enrollment.UsedAt);
        Assert.Equal(runtimeExpiry, enrollment.RuntimeCredentialExpiresAt);
        Assert.Equal(expectedRuntimeHash, enrollment.RuntimeCredentialHash);

        // Already-used enrollment cannot be redeemed again.
        Assert.Throws<EnrollmentTokenInvalidOrExpiredException>(() =>
            enrollment.Redeem(redeemTime.AddSeconds(1), expectedRuntimeHash, runtimeExpiry));
    }

    [Fact]
    public void BranchEnrollment_RedeemWithInvalidRuntimeCredential_ThrowsWithoutConsumingEnrollment()
    {
        var tokenHash = new byte[32];
        var validRuntimeHash = new byte[32];
        var enrollment = BranchEnrollment.Create(_organizationId, _branchId, tokenHash, _now.AddMinutes(30), _now);
        var redeemTime = _now.AddMinutes(5);

        // Wrong hash length
        Assert.Throws<ArgumentException>(() =>
            enrollment.Redeem(redeemTime, new byte[16], redeemTime.AddDays(1)));
        Assert.Null(enrollment.UsedAt);

        // Missing expiry when hash supplied
        Assert.Throws<ArgumentException>(() =>
            enrollment.Redeem(redeemTime, validRuntimeHash, null));
        Assert.Null(enrollment.UsedAt);

        // Non-future expiry when hash supplied
        Assert.Throws<ArgumentException>(() =>
            enrollment.Redeem(redeemTime, validRuntimeHash, redeemTime));
        Assert.Null(enrollment.UsedAt);

        // Expiry supplied without hash
        Assert.Throws<ArgumentException>(() =>
            enrollment.Redeem(redeemTime, null, redeemTime.AddDays(1)));
        Assert.Null(enrollment.UsedAt);

        // Enrollment remains redeemable after rejected validation attempts.
        enrollment.Redeem(redeemTime);
        Assert.Equal(redeemTime, enrollment.UsedAt);
        Assert.Null(enrollment.RuntimeCredentialHash);
        Assert.Null(enrollment.RuntimeCredentialExpiresAt);
    }

    #endregion
}

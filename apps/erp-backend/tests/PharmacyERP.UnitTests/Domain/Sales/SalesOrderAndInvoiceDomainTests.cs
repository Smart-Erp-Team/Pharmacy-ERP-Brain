namespace PharmacyERP.UnitTests.Domain.Sales;

public class SalesOrderAndInvoiceDomainTests
{
    private readonly Guid _organizationId = Guid.NewGuid();
    private readonly Guid _branchId = Guid.NewGuid();
    private readonly Guid _employeeId = Guid.NewGuid();
    private readonly Guid _productId = Guid.NewGuid();
    private readonly Guid _productUomId = Guid.NewGuid();
    private readonly DateTimeOffset _now = new(2026, 6, 15, 10, 30, 0, TimeSpan.Zero);

    #region SalesOrder Tests

    [Fact]
    public void SalesOrder_CreateDraft_NormalizesTextAndPreservesExplicitIdForSyncReplay()
    {
        var explicitOrderId = Guid.NewGuid();

        var order = SalesOrder.CreateDraft(
            organizationId: _organizationId,
            branchId: _branchId,
            createdByEmployeeId: _employeeId,
            orderNo: "  SO-2026-0001  ",
            channel: OrderChannel.POS,
            currencyCode: " egp ",
            idempotencyKey: "  pos-order-key-1  ",
            createdAt: _now,
            salesOrderId: explicitOrderId);

        Assert.Equal(explicitOrderId, order.SalesOrderId);
        Assert.Equal(_organizationId, order.OrganizationId);
        Assert.Equal(_branchId, order.BranchId);
        Assert.Equal(_employeeId, order.CreatedByEmployeeId);
        Assert.Equal("SO-2026-0001", order.OrderNo);
        Assert.Equal(OrderChannel.POS, order.Channel);
        Assert.Equal(SalesOrderStatus.DRAFT, order.OrderStatus);
        Assert.Equal("EGP", order.CurrencyCode);
        Assert.Equal("pos-order-key-1", order.IdempotencyKey);
        Assert.Equal(_now, order.CreatedAt);
        Assert.Null(order.CompletedAt);
        Assert.Empty(order.Lines);
    }

    [Fact]
    public void SalesOrder_CreateDraft_RejectsInvalidIdsChannelAndStrings()
    {
        Assert.Throws<ArgumentException>(() =>
            SalesOrder.CreateDraft(Guid.Empty, _branchId, _employeeId, "SO-1", OrderChannel.POS, "EGP", "key-1", _now));

        Assert.Throws<ArgumentException>(() =>
            SalesOrder.CreateDraft(_organizationId, Guid.Empty, _employeeId, "SO-1", OrderChannel.POS, "EGP", "key-1", _now));

        Assert.Throws<ArgumentException>(() =>
            SalesOrder.CreateDraft(_organizationId, _branchId, Guid.Empty, "SO-1", OrderChannel.POS, "EGP", "key-1", _now));

        Assert.Throws<ArgumentException>(() =>
            SalesOrder.CreateDraft(_organizationId, _branchId, _employeeId, "SO-1", OrderChannel.POS, "EGP", "key-1", _now, Guid.Empty));

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            SalesOrder.CreateDraft(_organizationId, _branchId, _employeeId, "SO-1", (OrderChannel)99, "EGP", "key-1", _now));

        Assert.Throws<ArgumentException>(() =>
            SalesOrder.CreateDraft(_organizationId, _branchId, _employeeId, "   ", OrderChannel.POS, "EGP", "key-1", _now));

        Assert.Throws<ArgumentException>(() =>
            SalesOrder.CreateDraft(_organizationId, _branchId, _employeeId, new string('A', 41), OrderChannel.POS, "EGP", "key-1", _now));

        Assert.Throws<ArgumentException>(() =>
            SalesOrder.CreateDraft(_organizationId, _branchId, _employeeId, "SO-1", OrderChannel.POS, "EG", "key-1", _now));

        Assert.Throws<ArgumentException>(() =>
            SalesOrder.CreateDraft(_organizationId, _branchId, _employeeId, "SO-1", OrderChannel.POS, "EGP", new string('K', 101), _now));
    }

    [Fact]
    public void SalesOrder_LifecycleTransitions_EnforceDraftLineAndTerminalInvariants()
    {
        var order = SalesOrder.CreateDraft(_organizationId, _branchId, _employeeId, "SO-1", OrderChannel.POS, "EGP", "key-1", _now);

        // Completing a draft with zero lines must fail.
        Assert.Throws<InvalidSalesOrderStateTransitionException>(() => order.MarkCompleted(_now.AddMinutes(1)));

        var firstLine = CreateOrderLine(order.SalesOrderId);
        var secondLine = CreateOrderLine(order.SalesOrderId);

        order.ReplaceLines([firstLine]);
        Assert.Single(order.Lines);

        // Replacing lines on a DRAFT swaps out the previous line set.
        order.ReplaceLines([secondLine]);
        Assert.Single(order.Lines);
        Assert.Equal(secondLine.OrderLineId, order.Lines.Single().OrderLineId);

        var completedAt = _now.AddMinutes(5);
        order.MarkCompleted(completedAt);

        Assert.Equal(SalesOrderStatus.COMPLETED, order.OrderStatus);
        Assert.Equal(completedAt, order.CompletedAt);

        // Terminal COMPLETED state forbids all further mutations.
        Assert.Throws<InvalidSalesOrderStateTransitionException>(() => order.ReplaceLines([firstLine]));
        Assert.Throws<InvalidSalesOrderStateTransitionException>(() => order.MarkCompleted(_now.AddMinutes(6)));
        Assert.Throws<InvalidSalesOrderStateTransitionException>(() => order.Cancel());
    }

    [Fact]
    public void SalesOrder_Cancel_TransitionsDraftToTerminalCancelled()
    {
        var order = SalesOrder.CreateDraft(_organizationId, _branchId, _employeeId, "SO-2", OrderChannel.POS, "EGP", "key-2", _now);
        var line = CreateOrderLine(order.SalesOrderId);

        order.Cancel();

        Assert.Equal(SalesOrderStatus.CANCELLED, order.OrderStatus);
        Assert.Null(order.CompletedAt);
        Assert.Throws<InvalidSalesOrderStateTransitionException>(() => order.ReplaceLines([line]));
        Assert.Throws<InvalidSalesOrderStateTransitionException>(() => order.MarkCompleted(_now.AddMinutes(1)));
        Assert.Throws<InvalidSalesOrderStateTransitionException>(() => order.Cancel());
    }

    [Fact]
    public void SalesOrder_ReplaceLines_RejectsNullEmptyAndMismatchedOwnership()
    {
        var order = SalesOrder.CreateDraft(_organizationId, _branchId, _employeeId, "SO-3", OrderChannel.POS, "EGP", "key-3", _now);
        var differentOrderLine = CreateOrderLine(Guid.NewGuid());
        var differentOrgLine = SalesOrderLine.Create(
            Guid.NewGuid(),
            order.SalesOrderId,
            _productId,
            _productUomId,
            1m,
            1m,
            10m,
            0m,
            0m,
            _now);

        Assert.Throws<ArgumentNullException>(() => order.ReplaceLines(null!));
        Assert.Throws<SalesDomainException>(() => order.ReplaceLines([]));
        Assert.Throws<SalesDomainException>(() => order.ReplaceLines([null!]));
        Assert.Throws<SalesDomainException>(() => order.ReplaceLines([differentOrderLine]));
        Assert.Throws<SalesDomainException>(() => order.ReplaceLines([differentOrgLine]));
    }

    #endregion

    #region SalesOrderLine Tests

    [Fact]
    public void SalesOrderLine_Create_AppliesHalfUpAwayFromZeroRoundingOnQuantityNetAndTax()
    {
        var orderId = Guid.NewGuid();
        var explicitLineId = Guid.NewGuid();
        var updatedAt = _now.AddMinutes(2);

        // Quantity: 1 * 0.00025 = 0.00025 -> AwayFromZero rounds to 0.0003 (ToEven would round to 0.0002).
        // Net: 1 * 10.005 - 0 = 10.005 -> AwayFromZero rounds to 10.01 (ToEven would round to 10.00).
        // Tax: 10.01 * 0.0025 = 0.025025 -> rounds to 0.03.
        var line = SalesOrderLine.Create(
            organizationId: _organizationId,
            salesOrderId: orderId,
            productId: _productId,
            productUomId: _productUomId,
            enteredQty: 1m,
            conversionSnapshot: 0.00025m,
            unitPriceSnapshot: 10.005m,
            discountAmount: 0m,
            taxRateSnapshot: 0.0025m,
            createdAt: _now,
            updatedAt: updatedAt,
            orderLineId: explicitLineId);

        Assert.Equal(explicitLineId, line.OrderLineId);
        Assert.Equal(0.0003m, line.QuantityBase);
        Assert.Equal(0.03m, line.TaxAmountSnapshot);
        Assert.Equal(10.04m, line.LineTotal);
        Assert.Equal(_now, line.CreatedAt);
        Assert.Equal(updatedAt, line.UpdatedAt);

        // Exact half-up check on tax: 10.00 * 0.0025 = 0.025 -> AwayFromZero = 0.03 (ToEven would be 0.02).
        var exactMidpointTaxLine = SalesOrderLine.Create(
            _organizationId,
            orderId,
            _productId,
            _productUomId,
            enteredQty: 1m,
            conversionSnapshot: 1m,
            unitPriceSnapshot: 10.00m,
            discountAmount: 0m,
            taxRateSnapshot: 0.0025m,
            createdAt: _now);

        Assert.Equal(0.03m, exactMidpointTaxLine.TaxAmountSnapshot);
        Assert.Equal(10.03m, exactMidpointTaxLine.LineTotal);
        Assert.Equal(_now, exactMidpointTaxLine.UpdatedAt);
    }

    [Fact]
    public void SalesOrderLine_Create_RejectsInvalidQuantitiesDiscountsTaxesAndEmptyIds()
    {
        var orderId = Guid.NewGuid();

        Assert.Throws<ArgumentException>(() =>
            SalesOrderLine.Create(Guid.Empty, orderId, _productId, _productUomId, 1m, 1m, 10m, 0m, 0m, _now));
        Assert.Throws<ArgumentException>(() =>
            SalesOrderLine.Create(_organizationId, orderId, _productId, _productUomId, 1m, 1m, 10m, 0m, 0m, _now, orderLineId: Guid.Empty));

        // Zero or negative enteredQty / conversionSnapshot
        Assert.Throws<SalesDomainException>(() =>
            SalesOrderLine.Create(_organizationId, orderId, _productId, _productUomId, 0m, 1m, 10m, 0m, 0m, _now));
        Assert.Throws<SalesDomainException>(() =>
            SalesOrderLine.Create(_organizationId, orderId, _productId, _productUomId, 1m, 0m, 10m, 0m, 0m, _now));

        // Sub-precision product rounding to 0.0000 base quantity
        Assert.Throws<SalesDomainException>(() =>
            SalesOrderLine.Create(_organizationId, orderId, _productId, _productUomId, 0.0001m, 0.0001m, 10m, 0m, 0m, _now));

        // Negative price, negative discount, discount exceeding gross, or tax rate out of [0, 1]
        Assert.Throws<SalesDomainException>(() =>
            SalesOrderLine.Create(_organizationId, orderId, _productId, _productUomId, 1m, 1m, -0.01m, 0m, 0m, _now));
        Assert.Throws<SalesDomainException>(() =>
            SalesOrderLine.Create(_organizationId, orderId, _productId, _productUomId, 1m, 1m, 10m, -1m, 0m, _now));
        Assert.Throws<SalesDomainException>(() =>
            SalesOrderLine.Create(_organizationId, orderId, _productId, _productUomId, 1m, 1m, 10m, 10.01m, 0m, _now));
        Assert.Throws<SalesDomainException>(() =>
            SalesOrderLine.Create(_organizationId, orderId, _productId, _productUomId, 1m, 1m, 10m, 0m, -0.01m, _now));
        Assert.Throws<SalesDomainException>(() =>
            SalesOrderLine.Create(_organizationId, orderId, _productId, _productUomId, 1m, 1m, 10m, 0m, 1.0001m, _now));
    }

    #endregion

    #region SalesInvoice & SalesInvoiceLine Tests

    [Fact]
    public void SalesInvoiceLine_Create_ValidatesSnapshotMathAndExposesZeroPublicMutators()
    {
        var invoiceId = Guid.NewGuid();
        var orderLineId = Guid.NewGuid();
        var explicitInvoiceLineId = Guid.NewGuid();

        var validLine = SalesInvoiceLine.Create(
            organizationId: _organizationId,
            invoiceId: invoiceId,
            sourceOrderLineId: orderLineId,
            productId: _productId,
            productUomId: _productUomId,
            enteredQty: 2m,
            conversionSnapshot: 1.5m,
            quantityBase: 3.0000m,
            unitPriceSnapshot: 15.00m,
            discountAmount: 5.00m,
            taxRateSnapshot: 0.14m,
            netAmount: 25.00m,
            taxAmount: 3.50m,
            lineTotal: 28.50m,
            unitCostSnapshot: 7.25m,
            invoiceLineId: explicitInvoiceLineId);

        Assert.Equal(explicitInvoiceLineId, validLine.InvoiceLineId);
        Assert.Equal(7.25m, validLine.UnitCostSnapshot);

        // Wrong QuantityBase
        Assert.Throws<SalesDomainException>(() => SalesInvoiceLine.Create(
            _organizationId, invoiceId, orderLineId, _productId, _productUomId,
            2m, 1.5m, 3.5m, 15m, 5m, 0.14m, 25m, 3.5m, 28.5m, 7.25m));

        // Wrong NetAmount
        Assert.Throws<SalesDomainException>(() => SalesInvoiceLine.Create(
            _organizationId, invoiceId, orderLineId, _productId, _productUomId,
            2m, 1.5m, 3m, 15m, 5m, 0.14m, 24.99m, 3.5m, 28.49m, 7.25m));

        // Wrong TaxAmount
        Assert.Throws<SalesDomainException>(() => SalesInvoiceLine.Create(
            _organizationId, invoiceId, orderLineId, _productId, _productUomId,
            2m, 1.5m, 3m, 15m, 5m, 0.14m, 25m, 3.51m, 28.51m, 7.25m));

        // Wrong LineTotal
        Assert.Throws<SalesDomainException>(() => SalesInvoiceLine.Create(
            _organizationId, invoiceId, orderLineId, _productId, _productUomId,
            2m, 1.5m, 3m, 15m, 5m, 0.14m, 25m, 3.5m, 29.00m, 7.25m));

        // Negative UnitCostSnapshot
        Assert.Throws<SalesDomainException>(() => SalesInvoiceLine.Create(
            _organizationId, invoiceId, orderLineId, _productId, _productUomId,
            2m, 1.5m, 3m, 15m, 5m, 0.14m, 25m, 3.5m, 28.5m, -0.01m));

        // Strictly immutable: no declared public instance methods besides property getters.
        var publicMutators = typeof(SalesInvoiceLine)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(method => !method.IsSpecialName)
            .ToList();
        Assert.Empty(publicMutators);
    }

    [Fact]
    public void SalesInvoice_Issue_ReconcilesMultiLineTotalsAndApplyRefundAdvancesPaymentStatus()
    {
        var invoiceId = Guid.NewGuid();
        var orderId = Guid.NewGuid();
        var line1 = SalesInvoiceLine.Create(
            _organizationId, invoiceId, Guid.NewGuid(), _productId, _productUomId,
            enteredQty: 2m, conversionSnapshot: 1m, quantityBase: 2m,
            unitPriceSnapshot: 50.00m, discountAmount: 10.00m, taxRateSnapshot: 0.14m,
            netAmount: 90.00m, taxAmount: 12.60m, lineTotal: 102.60m, unitCostSnapshot: 30.00m);
        var line2 = SalesInvoiceLine.Create(
            _organizationId, invoiceId, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            enteredQty: 1m, conversionSnapshot: 1m, quantityBase: 1m,
            unitPriceSnapshot: 20.00m, discountAmount: 0m, taxRateSnapshot: 0.00m,
            netAmount: 20.00m, taxAmount: 0.00m, lineTotal: 20.00m, unitCostSnapshot: 10.00m);

        // Omit explicit invoiceId so SalesInvoice.Issue resolves it from the first line.
        var invoice = SalesInvoice.Issue(
            organizationId: _organizationId,
            branchId: _branchId,
            salesOrderId: orderId,
            invoiceNo: " INV-2026-0001 ",
            currencyCode: "egp",
            lines: [line1, line2],
            issuedAt: _now);

        Assert.Equal(invoiceId, invoice.InvoiceId);
        Assert.Equal("INV-2026-0001", invoice.InvoiceNo);
        Assert.Equal("EGP", invoice.CurrencyCode);
        Assert.Equal(SalesInvoiceStatus.ISSUED, invoice.Status);
        Assert.Equal(110.00m, invoice.Subtotal);
        Assert.Equal(10.00m, invoice.DiscountTotal);
        Assert.Equal(12.60m, invoice.TaxTotal);
        Assert.Equal(122.60m, invoice.GrandTotal);
        Assert.Equal(122.60m, invoice.PaidAmount);
        Assert.Equal(0m, invoice.RefundedAmount);
        Assert.Equal(SalesPaymentStatus.PAID, invoice.PaymentStatus);
        Assert.Equal(_now, invoice.CreatedAt);
        Assert.Equal(_now, invoice.UpdatedAt);

        // Partial refund transitions PAID -> PARTIALLY_REFUNDED.
        var firstRefundAt = _now.AddHours(1);
        invoice.ApplyRefund(50.00m, firstRefundAt);
        Assert.Equal(50.00m, invoice.RefundedAmount);
        Assert.Equal(SalesPaymentStatus.PARTIALLY_REFUNDED, invoice.PaymentStatus);
        Assert.Equal(firstRefundAt, invoice.UpdatedAt);

        // Over-refund is rejected without mutating state.
        Assert.Throws<InvalidSalesRefundAmountException>(() => invoice.ApplyRefund(72.61m, _now.AddHours(2)));
        Assert.Throws<InvalidSalesRefundAmountException>(() => invoice.ApplyRefund(0m, _now.AddHours(2)));
        Assert.Throws<InvalidSalesRefundAmountException>(() => invoice.ApplyRefund(-5m, _now.AddHours(2)));
        Assert.Equal(50.00m, invoice.RefundedAmount);
        Assert.Equal(SalesPaymentStatus.PARTIALLY_REFUNDED, invoice.PaymentStatus);

        // Remaining balance exhausts PaidAmount -> REFUNDED.
        var finalRefundAt = _now.AddHours(3);
        invoice.ApplyRefund(72.60m, finalRefundAt);
        Assert.Equal(122.60m, invoice.RefundedAmount);
        Assert.Equal(SalesPaymentStatus.REFUNDED, invoice.PaymentStatus);
        Assert.Equal(finalRefundAt, invoice.UpdatedAt);
    }

    [Fact]
    public void SalesInvoice_Issue_RejectsEmptyNullDuplicateOrMismatchedLines()
    {
        var invoiceId = Guid.NewGuid();
        var orderId = Guid.NewGuid();
        var duplicateOrderLineId = Guid.NewGuid();

        var lineA = SalesInvoiceLine.Create(
            _organizationId, invoiceId, duplicateOrderLineId, _productId, _productUomId,
            1m, 1m, 1m, 10m, 0m, 0m, 10m, 0m, 10m, 5m);
        var lineDuplicate = SalesInvoiceLine.Create(
            _organizationId, invoiceId, duplicateOrderLineId, _productId, _productUomId,
            1m, 1m, 1m, 10m, 0m, 0m, 10m, 0m, 10m, 5m);
        var lineDifferentInvoice = SalesInvoiceLine.Create(
            _organizationId, Guid.NewGuid(), Guid.NewGuid(), _productId, _productUomId,
            1m, 1m, 1m, 10m, 0m, 0m, 10m, 0m, 10m, 5m);
        var lineDifferentOrg = SalesInvoiceLine.Create(
            Guid.NewGuid(), invoiceId, Guid.NewGuid(), _productId, _productUomId,
            1m, 1m, 1m, 10m, 0m, 0m, 10m, 0m, 10m, 5m);

        Assert.Throws<SalesDomainException>(() =>
            SalesInvoice.Issue(_organizationId, _branchId, orderId, "INV-1", "EGP", null!, _now));
        Assert.Throws<SalesDomainException>(() =>
            SalesInvoice.Issue(_organizationId, _branchId, orderId, "INV-1", "EGP", [], _now));
        Assert.Throws<SalesDomainException>(() =>
            SalesInvoice.Issue(_organizationId, _branchId, orderId, "INV-1", "EGP", [null!], _now));
        Assert.Throws<SalesDomainException>(() =>
            SalesInvoice.Issue(_organizationId, _branchId, orderId, "INV-1", "EGP", [lineA, lineDuplicate], _now, invoiceId));
        Assert.Throws<SalesDomainException>(() =>
            SalesInvoice.Issue(_organizationId, _branchId, orderId, "INV-1", "EGP", [lineA, lineDifferentInvoice], _now, invoiceId));
        Assert.Throws<SalesDomainException>(() =>
            SalesInvoice.Issue(_organizationId, _branchId, orderId, "INV-1", "EGP", [lineDifferentOrg], _now, invoiceId));
    }

    #endregion

    #region SalesPayment Tests

    [Fact]
    public void SalesPayment_CreateCashPayment_ComputesHalfUpChangeAndNormalizesNote()
    {
        var invoiceId = Guid.NewGuid();
        var explicitPaymentId = Guid.NewGuid();

        // 10.025 - 10.00 = 0.025 -> AwayFromZero rounds to 0.03 (ToEven would round to 0.02).
        var payment = SalesPayment.CreateCashPayment(
            organizationId: _organizationId,
            branchId: _branchId,
            invoiceId: invoiceId,
            receivedByEmployeeId: _employeeId,
            amountDue: 10.00m,
            cashTenderedAmount: 10.025m,
            idempotencyKey: "  pay-key-1  ",
            paidAt: _now,
            note: "  Paid at register 1  ",
            paymentId: explicitPaymentId);

        Assert.Equal(explicitPaymentId, payment.PaymentId);
        Assert.Equal(0.03m, payment.ChangeAmount);
        Assert.Equal(PaymentMethod.CASH, payment.Method);
        Assert.Equal("pay-key-1", payment.IdempotencyKey);
        Assert.Equal("Paid at register 1", payment.Note);

        var exactCashPayment = SalesPayment.CreateCashPayment(
            _organizationId,
            _branchId,
            invoiceId,
            _employeeId,
            amountDue: 50.00m,
            cashTenderedAmount: 50.00m,
            idempotencyKey: "pay-key-2",
            paidAt: _now,
            note: "   ");

        Assert.Equal(0m, exactCashPayment.ChangeAmount);
        Assert.Null(exactCashPayment.Note);
    }

    [Fact]
    public void SalesPayment_CreateCashPayment_RejectsInvalidMethodUnderpaymentAndOversizedNote()
    {
        var invoiceId = Guid.NewGuid();

        Assert.Throws<SalesDomainException>(() =>
            SalesPayment.CreateCashPayment(_organizationId, _branchId, invoiceId, _employeeId, 10m, 10m, "key", _now, method: (PaymentMethod)99));

        Assert.Throws<InvalidSalesPaymentAmountException>(() =>
            SalesPayment.CreateCashPayment(_organizationId, _branchId, invoiceId, _employeeId, 0m, 10m, "key", _now));

        Assert.Throws<InvalidSalesPaymentAmountException>(() =>
            SalesPayment.CreateCashPayment(_organizationId, _branchId, invoiceId, _employeeId, -1m, 10m, "key", _now));

        Assert.Throws<InvalidSalesPaymentAmountException>(() =>
            SalesPayment.CreateCashPayment(_organizationId, _branchId, invoiceId, _employeeId, 50m, 49.99m, "key", _now));

        Assert.Throws<ArgumentException>(() =>
            SalesPayment.CreateCashPayment(_organizationId, _branchId, invoiceId, _employeeId, 10m, 10m, "key", _now, note: new string('N', 501)));

        Assert.Throws<ArgumentException>(() =>
            SalesPayment.CreateCashPayment(_organizationId, _branchId, invoiceId, _employeeId, 10m, 10m, "key", _now, paymentId: Guid.Empty));
    }

    #endregion

    private SalesOrderLine CreateOrderLine(Guid salesOrderId) =>
        SalesOrderLine.Create(
            organizationId: _organizationId,
            salesOrderId: salesOrderId,
            productId: _productId,
            productUomId: _productUomId,
            enteredQty: 2m,
            conversionSnapshot: 1m,
            unitPriceSnapshot: 25.00m,
            discountAmount: 0m,
            taxRateSnapshot: 0.14m,
            createdAt: _now);
}

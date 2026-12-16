namespace PharmacyERP.UnitTests.Domain;

/// <summary>
/// High-signal domain unit tests for Stage 3 Purchasing enums, exceptions, entities,
/// landed-cost allocation, rounding rules, lifecycle state machines, and InventoryTxn overload.
/// </summary>
public sealed class PurchasingDomainEntitiesTests
{
    private readonly Guid _organizationId = Guid.NewGuid();
    private readonly Guid _supplierId = Guid.NewGuid();
    private readonly Guid _branchId = Guid.NewGuid();
    private readonly Guid _employeeId = Guid.NewGuid();
    private readonly Guid _productId = Guid.NewGuid();
    private readonly Guid _uomId = Guid.NewGuid();
    private readonly Guid _locationId = Guid.NewGuid();
    private readonly Guid _batchId = Guid.NewGuid();
    private readonly DateTimeOffset _now = new(2026, 7, 1, 9, 0, 0, TimeSpan.Zero);

    private static Address CreateSampleAddress() =>
        new("123 Nile Corniche", "Suite 4", "Cairo", "Cairo", "11511", "eg");

    #region 1. Enums & Exceptions

    [Fact]
    public void PurchasingEnums_HaveExactBlueprintNamesAndOneBasedValues()
    {
        AssertEnumContract<PurchaseOrderStatus>(
            ("DRAFT", 1),
            ("APPROVED", 2),
            ("ORDERED", 3),
            ("PARTIALLY_RECEIVED", 4),
            ("RECEIVED", 5),
            ("CLOSED", 6),
            ("CANCELLED", 7));

        AssertEnumContract<PurchaseOrderPaymentStatus>(
            ("UNPAID", 1),
            ("PARTIALLY_PAID", 2),
            ("PAID", 3));

        AssertEnumContract<PurchaseOrderCreatedByType>(
            ("USER", 1),
            ("AI_ASSISTED", 2));

        AssertEnumContract<VendorReturnStatus>(
            ("DRAFT", 1),
            ("POSTED", 2),
            ("CANCELLED", 3));
    }

    [Fact]
    public void PurchasingDomainException_InheritsFromDomainException_AndPreservesInnerException()
    {
        var inner = new InvalidOperationException("Underlying cause");
        var direct = new PurchasingDomainException("Purchasing error");
        var wrapped = new PurchasingDomainException("Wrapped error", inner);

        Assert.IsAssignableFrom<DomainException>(direct);
        Assert.Equal("Purchasing error", direct.Message);
        Assert.Null(direct.InnerException);

        Assert.IsAssignableFrom<DomainException>(wrapped);
        Assert.Equal("Wrapped error", wrapped.Message);
        Assert.Same(inner, wrapped.InnerException);
    }

    public static TheoryData<PurchasingDomainException, Func<string, PurchasingDomainException>> AllPurchasingExceptionSubclasses => new()
    {
        { new SupplierInactiveException(), msg => new SupplierInactiveException(msg) },
        { new DuplicateSupplierCodeException(), msg => new DuplicateSupplierCodeException(msg) },
        { new InvalidPoTransitionException(), msg => new InvalidPoTransitionException(msg) },
        { new OverReceiptException(), msg => new OverReceiptException(msg) },
        { new ExpiredGoodsException(), msg => new ExpiredGoodsException(msg) },
        { new InsufficientRemainingShelfLifeException(), msg => new InsufficientRemainingShelfLifeException(msg) },
        { new BatchProductMismatchException(), msg => new BatchProductMismatchException(msg) },
        { new PaymentExceedsOutstandingException(), msg => new PaymentExceedsOutstandingException(msg) },
        { new SupplierMismatchException(), msg => new SupplierMismatchException(msg) },
        { new VendorReturnExceedsReceivedQuantityException(), msg => new VendorReturnExceedsReceivedQuantityException(msg) },
        { new PurchaseOrderClosedException(), msg => new PurchaseOrderClosedException(msg) }
    };

    [Theory]
    [MemberData(nameof(AllPurchasingExceptionSubclasses))]
    public void PurchasingExceptionSubclasses_AreSealed_InheritProperly_AndSupportDefaultAndCustomMessages(
        PurchasingDomainException defaultInstance,
        Func<string, PurchasingDomainException> customFactory)
    {
        var type = defaultInstance.GetType();
        Assert.True(type.IsSealed, $"{type.Name} must be sealed.");
        Assert.IsAssignableFrom<PurchasingDomainException>(defaultInstance);
        Assert.IsAssignableFrom<DomainException>(defaultInstance);
        Assert.False(string.IsNullOrWhiteSpace(defaultInstance.Message));

        const string customMessage = "Custom purchasing violation.";
        var customInstance = customFactory(customMessage);
        Assert.Equal(customMessage, customInstance.Message);
    }

    #endregion

    #region 2. Supplier

    [Fact]
    public void Supplier_CreateUpdateAndSetActive_NormalizesFieldsAndTracksRowVersion()
    {
        var address = CreateSampleAddress();
        var supplier = Supplier.Create(
            organizationId: _organizationId,
            supplierCode: "  sup-001  ",
            legalName: "  Pharma Distributors SAE  ",
            address: address,
            defaultLeadTimeDays: 5,
            taxRegistrationNumber: "  123-456-789  ",
            contactEmail: "  orders@pharma.example  ",
            phone: "   ",
            isActive: true,
            createdAt: _now);

        Assert.Equal(_organizationId, supplier.OrganizationId);
        Assert.Equal("SUP-001", supplier.SupplierCode);
        Assert.Equal("Pharma Distributors SAE", supplier.LegalName);
        Assert.Equal("123-456-789", supplier.TaxRegistrationNumber);
        Assert.Equal("orders@pharma.example", supplier.ContactEmail);
        Assert.Null(supplier.Phone);
        Assert.Equal(5, supplier.DefaultLeadTimeDays);
        Assert.True(supplier.IsActive);
        Assert.Equal(1L, supplier.RowVersion);
        Assert.Equal(_now, supplier.CreatedAt);
        Assert.Equal(_now, supplier.UpdatedAt);

        // No-op SetActive must not increment RowVersion or UpdatedAt.
        supplier.SetActive(true, _now.AddMinutes(5));
        Assert.Equal(1L, supplier.RowVersion);
        Assert.Equal(_now, supplier.UpdatedAt);

        // Real toggle bumps RowVersion.
        var deactivatedAt = _now.AddMinutes(10);
        supplier.SetActive(false, deactivatedAt);
        Assert.False(supplier.IsActive);
        Assert.Equal(2L, supplier.RowVersion);
        Assert.Equal(deactivatedAt, supplier.UpdatedAt);

        // UpdateDetails updates profile fields and bumps RowVersion.
        var updatedAt = _now.AddHours(1);
        var newAddress = new Address("45 Tahrir St", null, "Giza", null, null, "EG");
        supplier.UpdateDetails("Pharma Distributors Ltd", newAddress, 7, null, "billing@pharma.example", "+20100000000", updatedAt);

        Assert.Equal("Pharma Distributors Ltd", supplier.LegalName);
        Assert.Equal(newAddress, supplier.Address);
        Assert.Equal(7, supplier.DefaultLeadTimeDays);
        Assert.Null(supplier.TaxRegistrationNumber);
        Assert.Equal("billing@pharma.example", supplier.ContactEmail);
        Assert.Equal("+20100000000", supplier.Phone);
        Assert.Equal(3L, supplier.RowVersion);
        Assert.Equal(updatedAt, supplier.UpdatedAt);
        Assert.Equal(_now, supplier.CreatedAt);
    }

    [Fact]
    public void Supplier_Create_RejectsInvalidIdsLengthsAndLeadTime()
    {
        var address = CreateSampleAddress();

        Assert.Throws<ArgumentException>(() =>
            Supplier.Create(Guid.Empty, "SUP-1", "Valid", address));
        Assert.Throws<ArgumentException>(() =>
            Supplier.Create(_organizationId, "SUP-1", "Valid", address, supplierId: Guid.Empty));
        Assert.Throws<ArgumentException>(() =>
            Supplier.Create(_organizationId, "   ", "Valid", address));
        Assert.Throws<ArgumentException>(() =>
            Supplier.Create(_organizationId, new string('S', 31), "Valid", address));
        Assert.Throws<ArgumentException>(() =>
            Supplier.Create(_organizationId, "SUP-1", new string('L', 181), address));
        Assert.Throws<ArgumentNullException>(() =>
            Supplier.Create(_organizationId, "SUP-1", "Valid", null!));
        Assert.Throws<PurchasingDomainException>(() =>
            Supplier.Create(_organizationId, "SUP-1", "Valid", address, defaultLeadTimeDays: -1));
        Assert.Throws<ArgumentException>(() =>
            Supplier.Create(_organizationId, "SUP-1", "Valid", address, taxRegistrationNumber: new string('T', 61)));
        Assert.Throws<ArgumentException>(() =>
            Supplier.Create(_organizationId, "SUP-1", "Valid", address, contactEmail: new string('E', 255)));
        Assert.Throws<ArgumentException>(() =>
            Supplier.Create(_organizationId, "SUP-1", "Valid", address, phone: new string('P', 31)));
    }

    #endregion

    #region 3. PurchaseOrderLine

    [Fact]
    public void PurchaseOrderLine_Create_AppliesAwayFromZeroRoundingForBaseQtyUnitCostLineTotalAndTax()
    {
        var poId = Guid.NewGuid();
        var explicitLineId = Guid.NewGuid();

        // OrderedQtyBase: 1 * 0.00025 = 0.00025 -> AwayFromZero rounds to 0.0003 (ToEven would round to 0.0002).
        // UnitCostBase: 0.0005 / 2 = 0.00025 -> AwayFromZero rounds to 0.0003.
        // Wait: test both via separate lines so each exact midpoint is isolated.
        var line1 = PurchaseOrderLine.Create(
            organizationId: _organizationId,
            purchaseOrderId: poId,
            productId: _productId,
            productUomId: _uomId,
            enteredOrderedQty: 1m,
            conversionSnapshot: 0.00025m,
            unitCostEntered: 10.005m,
            discountAmount: 0m,
            taxRateSnapshot: 0.0025m,
            minRemainingShelfDays: 30,
            poLineId: explicitLineId);

        Assert.Equal(explicitLineId, line1.PoLineId);
        Assert.Equal(0.0003m, line1.OrderedQtyBase);
        // 10.005 / 0.00025 = 40020.0000
        Assert.Equal(40020m, line1.UnitCostBase);
        // LineTotal: 1 * 10.005 = 10.005 -> AwayFromZero = 10.01
        Assert.Equal(10.01m, line1.LineTotal);
        // TaxAmount: 10.01 * 0.0025 = 0.025025 -> AwayFromZero = 0.03
        Assert.Equal(0.03m, line1.TaxAmount);
        Assert.Equal(30, line1.MinRemainingShelfDays);

        // UnitCostBase midpoint: 0.0005 / 2 = 0.00025 -> AwayFromZero = 0.0003
        var line2 = PurchaseOrderLine.Create(
            organizationId: _organizationId,
            purchaseOrderId: poId,
            productId: _productId,
            productUomId: _uomId,
            enteredOrderedQty: 2m,
            conversionSnapshot: 2m,
            unitCostEntered: 0.0005m);

        Assert.Equal(0.0003m, line2.UnitCostBase);
    }

    [Fact]
    public void PurchaseOrderLine_ApplyReceiptAndCancelRemaining_EnforceRemainingAndOverReceiptGuards()
    {
        var line = PurchaseOrderLine.Create(
            _organizationId,
            Guid.NewGuid(),
            _productId,
            _uomId,
            enteredOrderedQty: 10m,
            conversionSnapshot: 1m,
            unitCostEntered: 5m);

        Assert.Equal(10m, line.GetRemainingQtyBase());

        // Rejecting 2 units leaves all 10 units still open for future delivery.
        line.ApplyReceipt(acceptedQtyBase: 4m, rejectedQtyBase: 2m);
        Assert.Equal(4m, line.ReceivedQtyBase);
        Assert.Equal(2m, line.RejectedQtyBase);
        Assert.Equal(6m, line.GetRemainingQtyBase());

        // Attempting to accept 7 when only 6 remain throws OverReceiptException.
        Assert.Throws<OverReceiptException>(() => line.ApplyReceipt(acceptedQtyBase: 7m, rejectedQtyBase: 0m));
        Assert.Throws<PurchasingDomainException>(() => line.ApplyReceipt(acceptedQtyBase: 0m, rejectedQtyBase: 0m));
        Assert.Throws<PurchasingDomainException>(() => line.ApplyReceipt(acceptedQtyBase: -1m, rejectedQtyBase: 1m));

        // Cancelling remaining closes the open 6 units.
        line.CancelRemaining();
        Assert.Equal(6m, line.CancelledQtyBase);
        Assert.Equal(0m, line.GetRemainingQtyBase());

        // Subsequent receipt on fully closed line throws OverReceiptException.
        Assert.Throws<OverReceiptException>(() => line.ApplyReceipt(acceptedQtyBase: 1m, rejectedQtyBase: 0m));
    }

    [Fact]
    public void PurchaseOrderLine_Create_RejectsInvalidQuantitiesCostsTaxRatesAndDiscount()
    {
        var poId = Guid.NewGuid();

        Assert.Throws<PurchasingDomainException>(() =>
            PurchaseOrderLine.Create(_organizationId, poId, _productId, _uomId, 0m, 1m, 10m));
        Assert.Throws<PurchasingDomainException>(() =>
            PurchaseOrderLine.Create(_organizationId, poId, _productId, _uomId, 1m, 0m, 10m));
        Assert.Throws<PurchasingDomainException>(() =>
            PurchaseOrderLine.Create(_organizationId, poId, _productId, _uomId, 1m, 1m, -0.01m));
        Assert.Throws<PurchasingDomainException>(() =>
            PurchaseOrderLine.Create(_organizationId, poId, _productId, _uomId, 1m, 1m, 10m, discountAmount: -1m));
        Assert.Throws<PurchasingDomainException>(() =>
            PurchaseOrderLine.Create(_organizationId, poId, _productId, _uomId, 1m, 1m, 10m, discountAmount: 10.01m));
        Assert.Throws<PurchasingDomainException>(() =>
            PurchaseOrderLine.Create(_organizationId, poId, _productId, _uomId, 1m, 1m, 10m, taxRateSnapshot: 1.0001m));
        Assert.Throws<PurchasingDomainException>(() =>
            PurchaseOrderLine.Create(_organizationId, poId, _productId, _uomId, 1m, 1m, 10m, minRemainingShelfDays: -1));
    }

    #endregion

    #region 4. PurchaseOrder (Totals, Landed Cost Allocation, State Machine, Payments)

    [Fact]
    public void PurchaseOrder_CreateDraft_AllocatesAdditionalCostsInAscendingPoLineIdOrderWithCentResidualOnFinalLine()
    {
        var poId = Guid.NewGuid();
        var lineIdSmallest = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var lineIdMiddle = Guid.Parse("22222222-2222-2222-2222-222222222222");
        var lineIdLargest = Guid.Parse("33333333-3333-3333-3333-333333333333");

        // Supply lines intentionally out of PoLineId order; each has LineTotal = 100.00m, Tax = 14.00m.
        var lineLargest = PurchaseOrderLine.Create(_organizationId, poId, _productId, _uomId, 10m, 1m, 10m, 0m, 0.14m, poLineId: lineIdLargest);
        var lineSmallest = PurchaseOrderLine.Create(_organizationId, poId, _productId, _uomId, 10m, 1m, 10m, 0m, 0.14m, poLineId: lineIdSmallest);
        var lineMiddle = PurchaseOrderLine.Create(_organizationId, poId, _productId, _uomId, 10m, 1m, 10m, 0m, 0.14m, poLineId: lineIdMiddle);

        // AdditionalCosts = 10.00 across 3 equal lines -> 3.33, 3.33, residual 3.34 on lineIdLargest.
        var po = PurchaseOrder.CreateDraft(
            organizationId: _organizationId,
            supplierId: _supplierId,
            branchId: _branchId,
            createdByEmployeeId: _employeeId,
            poNo: "  PO-2026-0001  ",
            currencyCode: " egp ",
            additionalCosts: 10.00m,
            idempotencyKey: "  po-key-1  ",
            lines: [lineLargest, lineSmallest, lineMiddle],
            expectedOn: new DateOnly(2026, 7, 15),
            createdByType: PurchaseOrderCreatedByType.AI_ASSISTED,
            createdAt: _now,
            purchaseOrderId: poId);

        Assert.Equal("PO-2026-0001", po.PoNo);
        Assert.Equal("EGP", po.CurrencyCode);
        Assert.Equal(PurchaseOrderStatus.DRAFT, po.Status);
        Assert.Equal(PurchaseOrderPaymentStatus.UNPAID, po.PaymentStatus);
        Assert.Equal(PurchaseOrderCreatedByType.AI_ASSISTED, po.CreatedByType);
        Assert.Equal(1L, po.RowVersion);
        Assert.Equal(300.00m, po.Subtotal);
        Assert.Equal(42.00m, po.TaxTotal);
        Assert.Equal(10.00m, po.AdditionalCosts);
        Assert.Equal(352.00m, po.TotalAmount);

        Assert.Equal(3.33m, lineSmallest.AllocatedAdditionalCost);
        Assert.Equal(3.33m, lineMiddle.AllocatedAdditionalCost);
        Assert.Equal(3.34m, lineLargest.AllocatedAdditionalCost);
        Assert.Equal(po.AdditionalCosts, po.Lines.Sum(l => l.AllocatedAdditionalCost));
    }

    [Fact]
    public void PurchaseOrder_CreateDraft_ZeroSubtotalAllocatesAdditionalCostsByOrderedQtyBase_AndNeverProducesNegativeResidual()
    {
        var poId = Guid.NewGuid();
        var lineA = PurchaseOrderLine.Create(_organizationId, poId, _productId, _uomId, 1m, 1m, 0m, poLineId: Guid.Parse("10000000-0000-0000-0000-000000000001"));
        var lineB = PurchaseOrderLine.Create(_organizationId, poId, _productId, _uomId, 2m, 1m, 0m, poLineId: Guid.Parse("20000000-0000-0000-0000-000000000002"));

        var poZeroSubtotal = PurchaseOrder.CreateDraft(
            _organizationId, _supplierId, _branchId, _employeeId, "PO-ZERO", "EGP", 10.00m, "key-zero",
            [lineB, lineA], createdAt: _now, purchaseOrderId: poId);

        Assert.Equal(0m, poZeroSubtotal.Subtotal);
        Assert.Equal(10.00m, poZeroSubtotal.TotalAmount);
        // Weight 1/3 -> 3.33 on lineA, residual 6.67 on lineB.
        Assert.Equal(3.33m, lineA.AllocatedAdditionalCost);
        Assert.Equal(6.67m, lineB.AllocatedAdditionalCost);

        // Edge case: 0.03m across 6 equal lines (0.03 * 1/6 = 0.005 -> rounds AwayFromZero to 0.01m).
        // Clamping ensures lines 1..3 take 0.01m each and lines 4..6 take 0.00m without negative residual.
        var po2Id = Guid.NewGuid();
        var sixLines = Enumerable.Range(1, 6)
            .Select(i => PurchaseOrderLine.Create(
                _organizationId, po2Id, _productId, _uomId, 1m, 1m, 10m,
                poLineId: Guid.Parse($"0000000{i}-0000-0000-0000-000000000000")))
            .ToList();

        var poClamped = PurchaseOrder.CreateDraft(
            _organizationId, _supplierId, _branchId, _employeeId, "PO-CLAMP", "EGP", 0.03m, "key-clamp",
            sixLines, createdAt: _now, purchaseOrderId: po2Id);

        Assert.Equal(0.03m, poClamped.Lines.Sum(l => l.AllocatedAdditionalCost));
        Assert.All(poClamped.Lines, l => Assert.True(l.AllocatedAdditionalCost >= 0m));
    }

    [Fact]
    public void PurchaseOrder_LifecycleAndPartialReceiving_EnforceTransitionsAndAtomicLineValidation()
    {
        var poId = Guid.NewGuid();
        var line1 = PurchaseOrderLine.Create(_organizationId, poId, _productId, _uomId, 10m, 1m, 10m);
        var line2 = PurchaseOrderLine.Create(_organizationId, poId, _productId, _uomId, 5m, 1m, 20m);

        var po = PurchaseOrder.CreateDraft(
            _organizationId, _supplierId, _branchId, _employeeId, "PO-LIFE-1", "EGP", 0m, "key-life",
            [line1], createdAt: _now, purchaseOrderId: poId);

        // Update draft header & lines in DRAFT.
        po.UpdateDraftHeaderAndLines(new DateOnly(2026, 8, 1), 15.00m, [line1, line2], _now.AddMinutes(1));
        Assert.Equal(2, po.Lines.Count);
        Assert.Equal(200.00m, po.Subtotal);
        Assert.Equal(215.00m, po.TotalAmount);
        Assert.Equal(2L, po.RowVersion);

        // Cannot receive or mark ordered before Approve.
        Assert.Throws<InvalidPoTransitionException>(() => po.MarkOrdered(_now.AddMinutes(2)));
        Assert.Throws<InvalidPoTransitionException>(() =>
            po.ApplyReceiptProgress(new Dictionary<Guid, (decimal, decimal)> { [line1.PoLineId] = (1m, 0m) }, _now.AddMinutes(2)));

        po.Approve(_now.AddMinutes(2));
        Assert.Equal(PurchaseOrderStatus.APPROVED, po.Status);
        Assert.Equal(3L, po.RowVersion);

        // Cannot update draft header/lines after Approve.
        Assert.Throws<InvalidPoTransitionException>(() =>
            po.UpdateDraftHeaderAndLines(null, 0m, [line1], _now.AddMinutes(3)));

        var orderedAt = _now.AddMinutes(5);
        po.MarkOrdered(orderedAt);
        Assert.Equal(PurchaseOrderStatus.ORDERED, po.Status);
        Assert.Equal(orderedAt, po.OrderedAt);
        Assert.Equal(4L, po.RowVersion);

        // Cannot pre-order cancel once ORDERED.
        Assert.Throws<InvalidPoTransitionException>(() => po.CancelPreOrder(_now.AddMinutes(6)));

        // Atomic receipt validation: if line2 fails OverReceiptException, line1 must remain untouched.
        Assert.Throws<OverReceiptException>(() =>
            po.ApplyReceiptProgress(
                new Dictionary<Guid, (decimal, decimal)>
                {
                    [line1.PoLineId] = (4m, 0m),
                    [line2.PoLineId] = (6m, 0m)
                },
                _now.AddMinutes(7)));
        Assert.Equal(0m, line1.ReceivedQtyBase);
        Assert.Equal(PurchaseOrderStatus.ORDERED, po.Status);

        // Unknown line ID throws PurchasingDomainException.
        Assert.Throws<PurchasingDomainException>(() =>
            po.ApplyReceiptProgress(
                new Dictionary<Guid, (decimal, decimal)> { [Guid.NewGuid()] = (1m, 0m) },
                _now.AddMinutes(7)));

        // Partial receipt transitions ORDERED -> PARTIALLY_RECEIVED.
        po.ApplyReceiptProgress(
            new Dictionary<Guid, (decimal, decimal)>
            {
                [line1.PoLineId] = (10m, 0m),
                [line2.PoLineId] = (2m, 1m)
            },
            _now.AddMinutes(8));
        Assert.Equal(PurchaseOrderStatus.PARTIALLY_RECEIVED, po.Status);
        Assert.Equal(10m, line1.ReceivedQtyBase);
        Assert.Equal(2m, line2.ReceivedQtyBase);
        Assert.Equal(1m, line2.RejectedQtyBase);

        // Final receipt completing remaining 3 units on line2 transitions PARTIALLY_RECEIVED -> RECEIVED.
        po.ApplyReceiptProgress(
            new Dictionary<Guid, (decimal, decimal)> { [line2.PoLineId] = (3m, 0m) },
            _now.AddMinutes(9));
        Assert.Equal(PurchaseOrderStatus.RECEIVED, po.Status);

        // CancelRemaining on RECEIVED (0 remaining) throws InvalidPoTransitionException.
        Assert.Throws<InvalidPoTransitionException>(() => po.CancelRemaining(_now.AddMinutes(10)));
    }

    [Fact]
    public void PurchaseOrder_CancelRemaining_TransitionsToClosedAndBlocksFurtherReceipts()
    {
        var poId = Guid.NewGuid();
        var line = PurchaseOrderLine.Create(_organizationId, poId, _productId, _uomId, 10m, 1m, 10m);
        var po = PurchaseOrder.CreateDraft(
            _organizationId, _supplierId, _branchId, _employeeId, "PO-CLOSE-1", "EGP", 0m, "key-close",
            [line], createdAt: _now, purchaseOrderId: poId);

        po.Approve(_now.AddMinutes(1));
        po.MarkOrdered(_now.AddMinutes(2));
        po.ApplyReceiptProgress(new Dictionary<Guid, (decimal, decimal)> { [line.PoLineId] = (4m, 0m) }, _now.AddMinutes(3));

        po.CancelRemaining(_now.AddMinutes(4));

        Assert.Equal(PurchaseOrderStatus.CLOSED, po.Status);
        Assert.Equal(6m, line.CancelledQtyBase);
        Assert.Equal(0m, line.GetRemainingQtyBase());

        Assert.Throws<PurchaseOrderClosedException>(() =>
            po.ApplyReceiptProgress(new Dictionary<Guid, (decimal, decimal)> { [line.PoLineId] = (1m, 0m) }, _now.AddMinutes(5)));
        Assert.Throws<PurchaseOrderClosedException>(() => po.CancelRemaining(_now.AddMinutes(5)));
    }

    [Fact]
    public void PurchaseOrder_PaymentsAndPreOrderCancel_EnforceBalanceCurrencyAndZeroPaidGuards()
    {
        var poId = Guid.NewGuid();
        var line = PurchaseOrderLine.Create(_organizationId, poId, _productId, _uomId, 10m, 1m, 10m);
        var po = PurchaseOrder.CreateDraft(
            _organizationId, _supplierId, _branchId, _employeeId, "PO-PAY-1", "EGP", 0m, "key-pay",
            [line], createdAt: _now, purchaseOrderId: poId);

        // Cannot record payment in DRAFT.
        Assert.Throws<InvalidPoTransitionException>(() => po.RecordPayment(10m, "EGP", _now));

        // Unpaid DRAFT can be pre-order cancelled.
        var draftToCancel = PurchaseOrder.CreateDraft(
            _organizationId, _supplierId, _branchId, _employeeId, "PO-CXL-1", "EGP", 0m, "key-cxl",
            [PurchaseOrderLine.Create(_organizationId, Guid.NewGuid(), _productId, _uomId, 1m, 1m, 10m)],
            createdAt: _now);
        draftToCancel.CancelPreOrder(_now.AddMinutes(1));
        Assert.Equal(PurchaseOrderStatus.CANCELLED, draftToCancel.Status);
        Assert.Throws<InvalidPoTransitionException>(() => draftToCancel.RecordPayment(5m, "EGP", _now));

        // Approved PO accepts partial and full payments, and blocks pre-order cancellation once paid > 0.
        po.Approve(_now.AddMinutes(1));

        Assert.Throws<PurchasingDomainException>(() => po.RecordPayment(10m, "USD", _now.AddMinutes(2)));
        Assert.Throws<PurchasingDomainException>(() => po.RecordPayment(0.004m, "EGP", _now.AddMinutes(2)));
        Assert.Throws<PaymentExceedsOutstandingException>(() => po.RecordPayment(100.01m, "EGP", _now.AddMinutes(2)));

        po.RecordPayment(40.00m, "egp", _now.AddMinutes(2));
        Assert.Equal(40.00m, po.PaidAmount);
        Assert.Equal(PurchaseOrderPaymentStatus.PARTIALLY_PAID, po.PaymentStatus);

        // Pre-order cancel forbidden when PaidAmount > 0.
        Assert.Throws<InvalidPoTransitionException>(() => po.CancelPreOrder(_now.AddMinutes(3)));

        po.RecordPayment(60.00m, "EGP", _now.AddMinutes(4));
        Assert.Equal(100.00m, po.PaidAmount);
        Assert.Equal(PurchaseOrderPaymentStatus.PAID, po.PaymentStatus);
    }

    #endregion

    #region 5. SupplierPayment

    [Fact]
    public void SupplierPayment_CreateCashPayment_ValidatesMethodCurrencyAmountAndTextLimits()
    {
        var poId = Guid.NewGuid();
        var payment = SupplierPayment.CreateCashPayment(
            organizationId: _organizationId,
            supplierId: _supplierId,
            purchaseOrderId: poId,
            recordedByEmployeeId: _employeeId,
            amount: 125.455m,
            currencyCode: " egp ",
            idempotencyKey: "  sp-key-1  ",
            paidAt: _now,
            paymentReference: "  RCPT-900  ",
            note: "  Paid at counter  ");

        Assert.Equal(125.46m, payment.Amount);
        Assert.Equal("EGP", payment.CurrencyCode);
        Assert.Equal(PaymentMethod.CASH, payment.Method);
        Assert.Equal("sp-key-1", payment.IdempotencyKey);
        Assert.Equal("RCPT-900", payment.PaymentReference);
        Assert.Equal("Paid at counter", payment.Note);

        Assert.Throws<PurchasingDomainException>(() =>
            SupplierPayment.CreateCashPayment(_organizationId, _supplierId, poId, _employeeId, 10m, "EGP", "k1", _now, method: (PaymentMethod)99));
        Assert.Throws<PurchasingDomainException>(() =>
            SupplierPayment.CreateCashPayment(_organizationId, _supplierId, poId, _employeeId, 0.004m, "EGP", "k2", _now));
        Assert.Throws<ArgumentException>(() =>
            SupplierPayment.CreateCashPayment(_organizationId, _supplierId, poId, _employeeId, 10m, "EG1", "k3", _now));
        Assert.Throws<ArgumentException>(() =>
            SupplierPayment.CreateCashPayment(_organizationId, _supplierId, poId, _employeeId, 10m, "EGP", "k4", _now, note: new string('N', 251)));
    }

    #endregion

    #region 6. VendorReturn & VendorReturnLine

    [Fact]
    public void VendorReturn_DraftAddLinePostAndCancel_EnforceOwnershipAndLifecycleInvariants()
    {
        var vrId = Guid.NewGuid();
        var poLineId = Guid.NewGuid();
        var vr = VendorReturn.CreateDraft(
            organizationId: _organizationId,
            supplierId: _supplierId,
            branchId: _branchId,
            createdByEmployeeId: _employeeId,
            returnNo: "  VR-2026-001  ",
            reasonCode: "  DAMAGED_ON_ARRIVAL  ",
            idempotencyKey: "  vr-key-1  ",
            note: "  Broken seal  ",
            createdAt: _now,
            vendorReturnId: vrId);

        Assert.Equal("VR-2026-001", vr.ReturnNo);
        Assert.Equal("DAMAGED_ON_ARRIVAL", vr.ReasonCode);
        Assert.Equal(VendorReturnStatus.DRAFT, vr.Status);
        Assert.Equal(1L, vr.RowVersion);

        // Posting an empty draft is rejected.
        Assert.Throws<PurchasingDomainException>(() => vr.Post(_now.AddMinutes(1)));

        // Mismatched branch/org/return line is rejected.
        var wrongBranchLine = VendorReturnLine.Create(
            _organizationId, vrId, Guid.NewGuid(), poLineId, _productId, _batchId, _locationId, 2m, "DAMAGED");
        Assert.Throws<PurchasingDomainException>(() => vr.AddLine(wrongBranchLine));

        var validLine = VendorReturnLine.Create(
            _organizationId, vrId, _branchId, poLineId, _productId, _batchId, _locationId, 2.55555m, "DAMAGED", 12.34565m);
        Assert.Equal(2.5556m, validLine.QuantityBase);
        Assert.Equal(12.3457m, validLine.UnitCostSnapshot);

        validLine.SetUnitCostSnapshot(15.12345m);
        Assert.Equal(15.1235m, validLine.UnitCostSnapshot);

        vr.AddLine(validLine);
        Assert.Single(vr.Lines);
        Assert.Equal(2L, vr.RowVersion);

        // Duplicate VendorReturnLineId is rejected.
        Assert.Throws<PurchasingDomainException>(() => vr.AddLine(validLine));

        var postedAt = _now.AddMinutes(5);
        vr.Post(postedAt);
        Assert.Equal(VendorReturnStatus.POSTED, vr.Status);
        Assert.Equal(postedAt, vr.PostedAt);
        Assert.Equal(3L, vr.RowVersion);

        // Terminal POSTED rejects further changes.
        Assert.Throws<PurchasingDomainException>(() => vr.AddLine(validLine));
        Assert.Throws<PurchasingDomainException>(() => vr.Cancel());
        Assert.Throws<PurchasingDomainException>(() => vr.Post(_now.AddMinutes(6)));

        // Cancel path on a separate DRAFT.
        var cancelVr = VendorReturn.CreateDraft(_organizationId, _supplierId, _branchId, _employeeId, "VR-2", "EXPIRED", "vr-key-2", createdAt: _now);
        cancelVr.Cancel();
        Assert.Equal(VendorReturnStatus.CANCELLED, cancelVr.Status);
        Assert.Throws<PurchasingDomainException>(() => cancelVr.Post(_now.AddMinutes(1)));
    }

    #endregion

    #region 7. InventoryTxn 13-Param Purchasing Overload

    [Fact]
    public void InventoryTxn_AddLine13ParamOverload_LinksPurchaseOrderLineAndVendorReturnLineAndValidatesSignAndMath()
    {
        var poId = Guid.NewGuid();
        var poLineId = Guid.NewGuid();
        var explicitTxnLineId = Guid.NewGuid();

        var receiptTxn = InventoryTxn.CreateDraft(
            _organizationId,
            _branchId,
            "TXN-RCV-001",
            InventoryTransactionType.PURCHASE_RECEIPT,
            "txn-rcv-key-1",
            _employeeId,
            _now,
            purchaseOrderId: poId);

        receiptTxn.AddLine(
            productId: _productId,
            locationId: _locationId,
            batchId: _batchId,
            productUomId: _uomId,
            enteredQty: 2m,
            conversionSnapshot: 10m,
            quantityDeltaBase: 20m,
            unitCostBase: 4.50m,
            salesOrderLineId: null,
            salesReturnLineId: null,
            purchaseOrderLineId: poLineId,
            vendorReturnLineId: null,
            inventoryTxnLineId: explicitTxnLineId);

        var receiptLine = Assert.Single(receiptTxn.Lines);
        Assert.Equal(explicitTxnLineId, receiptLine.InventoryTxnLineId);
        Assert.Equal(poLineId, receiptLine.PurchaseOrderLineId);
        Assert.Null(receiptLine.VendorReturnLineId);
        Assert.Equal(20m, receiptLine.QuantityDeltaBase);

        // PURCHASE_RECEIPT rejects negative delta on the 13-param overload.
        Assert.Throws<InvalidTransactionSignOrLineMathException>(() =>
            receiptTxn.AddLine(
                _productId, _locationId, _batchId, _uomId,
                2m, 10m, -20m, 4.50m,
                null, null, poLineId, null));

        // VENDOR_RETURN_OUT links vendorReturnLineId and requires negative delta.
        var vrId = Guid.NewGuid();
        var vrLineId = Guid.NewGuid();
        var returnTxn = InventoryTxn.CreateDraft(
            _organizationId,
            _branchId,
            "TXN-VR-001",
            InventoryTransactionType.VENDOR_RETURN_OUT,
            "txn-vr-key-1",
            _employeeId,
            _now,
            vendorReturnId: vrId);

        returnTxn.AddLine(
            productId: _productId,
            locationId: _locationId,
            batchId: _batchId,
            productUomId: _uomId,
            enteredQty: 3m,
            conversionSnapshot: 1m,
            quantityDeltaBase: -3m,
            unitCostBase: 4.50m,
            salesOrderLineId: null,
            salesReturnLineId: null,
            purchaseOrderLineId: poLineId,
            vendorReturnLineId: vrLineId);

        var returnLine = Assert.Single(returnTxn.Lines);
        Assert.Equal(poLineId, returnLine.PurchaseOrderLineId);
        Assert.Equal(vrLineId, returnLine.VendorReturnLineId);
        Assert.Equal(-3m, returnLine.QuantityDeltaBase);

        // VENDOR_RETURN_OUT rejects positive delta.
        Assert.Throws<InvalidTransactionSignOrLineMathException>(() =>
            returnTxn.AddLine(
                _productId, _locationId, _batchId, _uomId,
                3m, 1m, 3m, 4.50m,
                null, null, poLineId, vrLineId));
    }

    [Fact]
    public void InventoryTxn_SupplierInvoiceNo_NormalizesWhitespaceAndEnforcesMaxLength()
    {
        var draftWithInvoice = InventoryTxn.CreateDraft(
            _organizationId, _branchId, "TXN-INV-1", InventoryTransactionType.PURCHASE_RECEIPT,
            "key-inv-1", _employeeId, _now, purchaseOrderId: Guid.NewGuid(), supplierInvoiceNo: "  SUP-9001  ");
        Assert.Equal("SUP-9001", draftWithInvoice.SupplierInvoiceNo);

        var postedWhitespace = InventoryTxn.CreatePosted(
            _organizationId, _branchId, "TXN-INV-2", InventoryTransactionType.PURCHASE_RECEIPT,
            "key-inv-2", _employeeId, _now, purchaseOrderId: Guid.NewGuid(), supplierInvoiceNo: "   ");
        Assert.Null(postedWhitespace.SupplierInvoiceNo);

        Assert.Throws<ArgumentException>(() =>
            InventoryTxn.CreatePosted(
                _organizationId, _branchId, "TXN-INV-3", InventoryTransactionType.PURCHASE_RECEIPT,
                "key-inv-3", _employeeId, _now, purchaseOrderId: Guid.NewGuid(), supplierInvoiceNo: new string('A', 61)));
    }

    #endregion

    #region 8. SupplierProduct & VendorReturn.UpdateDraftHeaderAndLines

    [Fact]
    public void SupplierProduct_CreateUpdateRecordCostAndSetActive_EnforceInvariantsAndRounding()
    {
        var explicitId = Guid.NewGuid();
        var sp = SupplierProduct.Create(
            organizationId: _organizationId,
            supplierId: _supplierId,
            productId: _productId,
            defaultProductUomId: _uomId,
            unitCostEntered: 12.34565m,
            supplierSku: "  SKU-SUP-1  ",
            leadTimeDaysOverride: 4,
            isPreferred: true,
            isActive: true,
            lastPurchasedUnitCost: 11.11115m,
            lastPurchasedAt: _now.AddDays(-2),
            createdAt: _now,
            supplierProductId: explicitId);

        Assert.Equal(explicitId, sp.SupplierProductId);
        Assert.Equal(12.3457m, sp.UnitCostEntered);
        Assert.Equal(11.1112m, sp.LastPurchasedUnitCost);
        Assert.Equal("SKU-SUP-1", sp.SupplierSku);
        Assert.Equal(4, sp.LeadTimeDaysOverride);
        Assert.True(sp.IsPreferred);
        Assert.True(sp.IsActive);
        Assert.Equal(1L, sp.RowVersion);

        // SetActive no-op does not bump RowVersion.
        sp.SetActive(true, _now.AddMinutes(1));
        Assert.Equal(1L, sp.RowVersion);

        sp.SetActive(false, _now.AddMinutes(2));
        Assert.False(sp.IsActive);
        Assert.Equal(2L, sp.RowVersion);

        var newUomId = Guid.NewGuid();
        sp.UpdateCatalogTerms(newUomId, 15.55555m, "   ", null, isPreferred: false, isActive: true, updatedAt: _now.AddMinutes(3));
        Assert.Equal(newUomId, sp.DefaultProductUomId);
        Assert.Equal(15.5556m, sp.UnitCostEntered);
        Assert.Null(sp.SupplierSku);
        Assert.Null(sp.LeadTimeDaysOverride);
        Assert.False(sp.IsPreferred);
        Assert.True(sp.IsActive);
        Assert.Equal(11.1112m, sp.LastPurchasedUnitCost);
        Assert.Equal(3L, sp.RowVersion);

        var purchasedAt = _now.AddHours(1);
        sp.RecordLastPurchasedCost(14.99995m, purchasedAt);
        Assert.Equal(15.0000m, sp.LastPurchasedUnitCost);
        Assert.Equal(purchasedAt, sp.LastPurchasedAt);
        Assert.Equal(purchasedAt, sp.UpdatedAt);
        Assert.Equal(4L, sp.RowVersion);

        // Guard clauses
        Assert.Throws<ArgumentException>(() => SupplierProduct.Create(Guid.Empty, _supplierId, _productId, _uomId, 10m));
        Assert.Throws<ArgumentException>(() => SupplierProduct.Create(_organizationId, _supplierId, _productId, _uomId, 10m, supplierSku: new string('X', 61)));
        Assert.Throws<PurchasingDomainException>(() => SupplierProduct.Create(_organizationId, _supplierId, _productId, _uomId, -0.01m));
        Assert.Throws<PurchasingDomainException>(() => SupplierProduct.Create(_organizationId, _supplierId, _productId, _uomId, 10m, leadTimeDaysOverride: -1));
        Assert.Throws<PurchasingDomainException>(() => SupplierProduct.Create(_organizationId, _supplierId, _productId, _uomId, 10m, lastPurchasedUnitCost: -1m));
        Assert.Throws<PurchasingDomainException>(() => sp.RecordLastPurchasedCost(-1m, purchasedAt));
    }

    [Fact]
    public void VendorReturn_UpdateDraftHeaderAndLines_ReplacesLinesSafelyAndGuardsInvariants()
    {
        var vrId = Guid.NewGuid();
        var poLineId = Guid.NewGuid();
        var vr = VendorReturn.CreateDraft(_organizationId, _supplierId, _branchId, _employeeId, "VR-UPD-1", "DAMAGED", "idem-vr-upd", "Initial note", _now, vrId);
        var line1 = VendorReturnLine.Create(_organizationId, vrId, _branchId, poLineId, _productId, _batchId, _locationId, 2m, "DAMAGED", 10m);
        vr.AddLine(line1);

        var line2 = VendorReturnLine.Create(_organizationId, vrId, _branchId, poLineId, _productId, _batchId, _locationId, 3m, "EXPIRED", 11m);
        vr.UpdateDraftHeaderAndLines("  EXPIRED  ", "   ", vr.Lines.Concat(new[] { line2 }));

        Assert.Equal("EXPIRED", vr.ReasonCode);
        Assert.Null(vr.Note);
        Assert.Equal(2, vr.Lines.Count);
        Assert.Equal(3L, vr.RowVersion);

        // Empty lines, duplicate ID, cross-branch line, or oversized text leave existing lines untouched.
        Assert.Throws<PurchasingDomainException>(() => vr.UpdateDraftHeaderAndLines("DAMAGED", null, Array.Empty<VendorReturnLine>()));
        Assert.Throws<PurchasingDomainException>(() => vr.UpdateDraftHeaderAndLines("DAMAGED", null, new[] { line1, line1 }));
        Assert.Throws<PurchasingDomainException>(() => vr.UpdateDraftHeaderAndLines("DAMAGED", null, new[]
        {
            VendorReturnLine.Create(_organizationId, vrId, Guid.NewGuid(), poLineId, _productId, _batchId, _locationId, 1m, "DAMAGED", 5m)
        }));
        Assert.Throws<ArgumentException>(() => vr.UpdateDraftHeaderAndLines(new string('R', 41), null, new[] { line1 }));
        Assert.Throws<ArgumentException>(() => vr.UpdateDraftHeaderAndLines("DAMAGED", new string('N', 501), new[] { line1 }));
        Assert.Equal(2, vr.Lines.Count);
        Assert.Equal(3L, vr.RowVersion);

        vr.Post(_now.AddMinutes(5));
        Assert.Throws<PurchasingDomainException>(() => vr.UpdateDraftHeaderAndLines("DAMAGED", null, new[] { line1 }));
    }

    #endregion

    private static void AssertEnumContract<TEnum>(params (string Name, int Value)[] expectedMembers)
        where TEnum : struct, Enum
    {
        var actualNames = Enum.GetNames<TEnum>();
        var actualValues = Enum.GetValues<TEnum>();

        Assert.Equal(expectedMembers.Length, actualNames.Length);
        Assert.Equal(expectedMembers.Select(m => m.Name).ToArray(), actualNames);

        for (int index = 0; index < expectedMembers.Length; index++)
        {
            Assert.Equal(expectedMembers[index].Name, actualValues[index].ToString());
            Assert.Equal(expectedMembers[index].Value, Convert.ToInt32(actualValues[index]));
        }
    }
}

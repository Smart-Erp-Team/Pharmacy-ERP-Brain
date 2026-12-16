using System.Globalization;
using PharmacyERP.Application.Features.Purchasing.DTOs;
using PharmacyERP.Application.Features.Purchasing.Validators;

namespace PharmacyERP.UnitTests.Purchasing;

/// <summary>
/// Anti-tautology unit tests verifying <see cref="SupplierPaymentAndCanonicalPurchasingValidators"/>
/// (<c>snake_case</c> error field paths, decimal precision bounds, CASH-only enforcement, and DoS short-circuiting)
/// and live <see cref="PharmacyERP.Api.DependencyInjection.ApiJsonSerializerOptions"/> wire-contract JSON fidelity
/// across all 10 Stage 3 Supplier Payment and Canonical Purchasing DTOs.
/// </summary>
public sealed class SupplierPaymentAndCanonicalValidatorTests
{
    private static readonly JsonSerializerOptions ApiJson = GetApiJsonOptions();

    private static RecordSupplierPaymentRequest CreateValidPaymentRequest(
        decimal amount = 125.50m,
        string currencyCode = "EGP",
        PaymentMethod method = PaymentMethod.CASH,
        string? paymentReference = "RCPT-2026-01",
        string? note = "Cash disbursement",
        string? idempotencyKey = "idem-pay-1") =>
        new(
            SupplierId: Guid.NewGuid(),
            PurchaseOrderId: Guid.NewGuid(),
            Amount: amount,
            CurrencyCode: currencyCode,
            Method: method,
            PaymentReference: paymentReference,
            Note: note,
            IdempotencyKey: idempotencyKey);

    private static CanonicalDraftPurchaseOrderLineRequest CreateValidCanonicalLine(
        decimal quantity = 2.5m,
        Guid? productUomId = null,
        decimal? unitCostEntered = 15.25m,
        decimal discountAmount = 0m,
        int? minRemainingShelfDays = 90) =>
        new(
            ProductId: Guid.NewGuid(),
            Quantity: quantity,
            ProductUomId: productUomId,
            UnitCostEntered: unitCostEntered,
            DiscountAmount: discountAmount,
            MinRemainingShelfDays: minRemainingShelfDays);

    private static CanonicalDraftPurchaseOrderRequest CreateValidCanonicalDraftRequest(
        IReadOnlyList<CanonicalDraftPurchaseOrderLineRequest>? lines = null,
        string sourcePromptId = "prompt-ai-001",
        Guid? branchId = null,
        DateOnly? expectedOn = null,
        decimal additionalCosts = 0m,
        string? idempotencyKey = "idem-canon-po-1") =>
        new(
            RequestId: Guid.NewGuid(),
            SourcePromptId: sourcePromptId,
            SupplierId: Guid.NewGuid(),
            Lines: lines ?? [CreateValidCanonicalLine()],
            BranchId: branchId,
            ExpectedOn: expectedOn,
            AdditionalCosts: additionalCosts,
            IdempotencyKey: idempotencyKey);

    [Fact]
    public void ValidateRecordPayment_ValidBoundaryInputsIncludingTrailingZerosAndMaxLengths_ReturnsNoErrors()
    {
        var minimal = new RecordSupplierPaymentRequest(
            SupplierId: Guid.NewGuid(),
            PurchaseOrderId: Guid.NewGuid(),
            Amount: 0.01m,
            CurrencyCode: "egp",
            Method: PaymentMethod.CASH,
            PaymentReference: null,
            Note: null,
            IdempotencyKey: new string('k', SupplierPaymentAndCanonicalPurchasingValidators.MaxIdempotencyKeyLength));

        var trailingZerosAndMaxText = new RecordSupplierPaymentRequest(
            SupplierId: Guid.NewGuid(),
            PurchaseOrderId: Guid.NewGuid(),
            Amount: 10.5000m,
            CurrencyCode: " usd ",
            Method: PaymentMethod.CASH,
            PaymentReference: new string('r', SupplierPaymentAndCanonicalPurchasingValidators.MaxPaymentReferenceLength),
            Note: new string('n', SupplierPaymentAndCanonicalPurchasingValidators.MaxNoteLength),
            IdempotencyKey: "idem-pay-boundary");

        Assert.Empty(SupplierPaymentAndCanonicalPurchasingValidators.ValidateRecordPayment(minimal));
        Assert.Empty(SupplierPaymentAndCanonicalPurchasingValidators.ValidateRecordPayment(trailingZerosAndMaxText));
    }

    [Fact]
    public void ValidateRecordPayment_NullRequest_ReturnsSingleRequestField()
    {
        var errors = SupplierPaymentAndCanonicalPurchasingValidators.ValidateRecordPayment(null);

        var error = Assert.Single(errors);
        Assert.Equal("request", error.Field);
    }

    [Theory]
    [InlineData("0", false)]
    [InlineData("-15.00", false)]
    [InlineData("0.01", true)]
    [InlineData("10.50", true)]
    [InlineData("10.5000", true)]
    [InlineData("10.123", false)]
    [InlineData("0.001", false)]
    public void ValidateRecordPayment_Amount_EnforcesPositiveAndMaxTwoDecimalPlaces(
        string rawAmount,
        bool expectedValid)
    {
        var request = CreateValidPaymentRequest(amount: decimal.Parse(rawAmount, CultureInfo.InvariantCulture));

        var errors = SupplierPaymentAndCanonicalPurchasingValidators.ValidateRecordPayment(request);

        if (expectedValid)
        {
            Assert.Empty(errors);
        }
        else
        {
            var error = Assert.Single(errors);
            Assert.Equal("amount", error.Field);
        }
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData("EG", false)]
    [InlineData("EGPP", false)]
    [InlineData("EG1", false)]
    [InlineData("123", false)]
    [InlineData("ÄGP", false)]
    [InlineData("EGP", true)]
    [InlineData(" egp ", true)]
    public void ValidateRecordPayment_CurrencyCode_EnforcesThreeAsciiLetters(
        string? currencyCode,
        bool expectedValid)
    {
        var request = CreateValidPaymentRequest(currencyCode: currencyCode!);

        var errors = SupplierPaymentAndCanonicalPurchasingValidators.ValidateRecordPayment(request);

        if (expectedValid)
        {
            Assert.Empty(errors);
        }
        else
        {
            var error = Assert.Single(errors);
            Assert.Equal("currency_code", error.Field);
        }
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData(100, true)]
    [InlineData(101, false)]
    public void ValidateRecordPayment_IdempotencyKey_EnforcesRequiredAndMax100Length(
        object? rawOrLength,
        bool expectedValid)
    {
        var idempotencyKey = rawOrLength switch
        {
            int length => new string('a', length),
            string value => value,
            _ => null
        };

        var request = CreateValidPaymentRequest(idempotencyKey: idempotencyKey);

        var errors = SupplierPaymentAndCanonicalPurchasingValidators.ValidateRecordPayment(request);

        if (expectedValid)
        {
            Assert.Empty(errors);
        }
        else
        {
            var error = Assert.Single(errors);
            Assert.Equal("idempotency_key", error.Field);
        }
    }

    [Fact]
    public void ValidateRecordPayment_InvalidMethodGuidsReferenceAndNote_ReturnsAllExactSnakeCaseFields()
    {
        var request = new RecordSupplierPaymentRequest(
            SupplierId: Guid.Empty,
            PurchaseOrderId: Guid.Empty,
            Amount: -5.123m,
            CurrencyCode: "E1",
            Method: (PaymentMethod)999,
            PaymentReference: new string('r', SupplierPaymentAndCanonicalPurchasingValidators.MaxPaymentReferenceLength + 1),
            Note: new string('n', SupplierPaymentAndCanonicalPurchasingValidators.MaxNoteLength + 1),
            IdempotencyKey: "   ");

        var errors = SupplierPaymentAndCanonicalPurchasingValidators.ValidateRecordPayment(request);

        Assert.Equal(8, errors.Count);
        Assert.Contains(errors, e => e.Field == "supplier_id");
        Assert.Contains(errors, e => e.Field == "purchase_order_id");
        Assert.Contains(errors, e => e.Field == "amount");
        Assert.Contains(errors, e => e.Field == "currency_code");
        Assert.Contains(errors, e => e.Field == "method");
        Assert.Contains(errors, e => e.Field == "payment_reference");
        Assert.Contains(errors, e => e.Field == "note");
        Assert.Contains(errors, e => e.Field == "idempotency_key");
    }

    [Fact]
    public void ValidatePaymentQuery_NullAndValidBounds_EnforceExpectedRules()
    {
        var nullErrors = SupplierPaymentAndCanonicalPurchasingValidators.ValidatePaymentQuery(null);
        Assert.Equal("filter", Assert.Single(nullErrors).Field);

        var defaultFilter = new SupplierPaymentQueryFilter();
        Assert.Equal(1, defaultFilter.Page);
        Assert.Equal(25, defaultFilter.PageSize);
        Assert.Empty(SupplierPaymentAndCanonicalPurchasingValidators.ValidatePaymentQuery(defaultFilter));

        var maxValidFilter = new SupplierPaymentQueryFilter(
            SupplierId: Guid.NewGuid(),
            PurchaseOrderId: Guid.NewGuid(),
            FromDate: new DateOnly(2026, 12, 1),
            ToDate: new DateOnly(2026, 12, 1),
            Page: 1,
            PageSize: SupplierPaymentAndCanonicalPurchasingValidators.MaxPageSize);
        Assert.Empty(SupplierPaymentAndCanonicalPurchasingValidators.ValidatePaymentQuery(maxValidFilter));
    }

    [Fact]
    public void ValidatePaymentQuery_InvalidPaginationGuidsAndInvertedDateRange_ReturnsExactSnakeCaseFields()
    {
        var filter = new SupplierPaymentQueryFilter(
            SupplierId: Guid.Empty,
            PurchaseOrderId: Guid.Empty,
            FromDate: new DateOnly(2026, 12, 10),
            ToDate: new DateOnly(2026, 12, 5),
            Page: 0,
            PageSize: SupplierPaymentAndCanonicalPurchasingValidators.MaxPageSize + 1);

        var errors = SupplierPaymentAndCanonicalPurchasingValidators.ValidatePaymentQuery(filter);

        Assert.Equal(6, errors.Count);
        Assert.Contains(errors, e => e.Field == "supplier_id");
        Assert.Contains(errors, e => e.Field == "purchase_order_id");
        Assert.Contains(errors, e => e.Field == "page");
        Assert.Contains(errors, e => e.Field == "page_size");
        Assert.Contains(errors, e => e.Field == "from_date");
        Assert.Contains(errors, e => e.Field == "to_date");

        var zeroPageSizeErrors = SupplierPaymentAndCanonicalPurchasingValidators.ValidatePaymentQuery(
            new SupplierPaymentQueryFilter(Page: 1, PageSize: 0));
        Assert.Equal("page_size", Assert.Single(zeroPageSizeErrors).Field);
    }

    [Fact]
    public void ValidateCanonicalDraftPurchaseOrder_ValidMax50LinesAndOmittedOptionals_ReturnsNoErrors()
    {
        var lines = new List<CanonicalDraftPurchaseOrderLineRequest>(SupplierPaymentAndCanonicalPurchasingValidators.MaxCanonicalLines)
        {
            new(Guid.NewGuid(), 0.0001m, ProductUomId: null, UnitCostEntered: null, DiscountAmount: 0m, MinRemainingShelfDays: null),
            new(Guid.NewGuid(), 12.345600m, Guid.NewGuid(), 10.123400m, 5.2500m, 0)
        };
        while (lines.Count < SupplierPaymentAndCanonicalPurchasingValidators.MaxCanonicalLines)
        {
            lines.Add(CreateValidCanonicalLine());
        }

        var request = CreateValidCanonicalDraftRequest(
            lines: lines,
            sourcePromptId: new string('p', SupplierPaymentAndCanonicalPurchasingValidators.MaxSourcePromptIdLength),
            branchId: null,
            expectedOn: new DateOnly(2026, 12, 20),
            additionalCosts: 25.5000m,
            idempotencyKey: new string('k', SupplierPaymentAndCanonicalPurchasingValidators.MaxIdempotencyKeyLength));

        var errors = SupplierPaymentAndCanonicalPurchasingValidators.ValidateCanonicalDraftPurchaseOrder(request);

        Assert.Empty(errors);
    }

    [Fact]
    public void ValidateCanonicalDraftPurchaseOrder_NullRequest_ReturnsSingleRequestField()
    {
        var errors = SupplierPaymentAndCanonicalPurchasingValidators.ValidateCanonicalDraftPurchaseOrder(null);

        var error = Assert.Single(errors);
        Assert.Equal("request", error.Field);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData(100, true)]
    [InlineData(101, false)]
    public void ValidateCanonicalDraftPurchaseOrder_SourcePromptId_EnforcesRequiredAndMax100Length(
        object? rawOrLength,
        bool expectedValid)
    {
        var sourcePromptId = rawOrLength switch
        {
            int length => new string('p', length),
            string value => value,
            _ => null!
        };

        var request = CreateValidCanonicalDraftRequest(sourcePromptId: sourcePromptId);

        var errors = SupplierPaymentAndCanonicalPurchasingValidators.ValidateCanonicalDraftPurchaseOrder(request);

        if (expectedValid)
        {
            Assert.Empty(errors);
        }
        else
        {
            var error = Assert.Single(errors);
            Assert.Equal("source_prompt_id", error.Field);
        }
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData(100, true)]
    [InlineData(101, false)]
    public void ValidateCanonicalDraftPurchaseOrder_IdempotencyKey_EnforcesRequiredAndMax100Length(
        object? rawOrLength,
        bool expectedValid)
    {
        var idempotencyKey = rawOrLength switch
        {
            int length => new string('k', length),
            string value => value,
            _ => null
        };

        var request = CreateValidCanonicalDraftRequest(idempotencyKey: idempotencyKey);

        var errors = SupplierPaymentAndCanonicalPurchasingValidators.ValidateCanonicalDraftPurchaseOrder(request);

        if (expectedValid)
        {
            Assert.Empty(errors);
        }
        else
        {
            var error = Assert.Single(errors);
            Assert.Equal("idempotency_key", error.Field);
        }
    }

    [Fact]
    public void ValidateCanonicalDraftPurchaseOrder_NullEmptyAndOversizedLines_ShortCircuitBeforePerLineIteration()
    {
        var nullLines = CreateValidCanonicalDraftRequest() with { Lines = null! };
        Assert.Equal("lines", Assert.Single(
            SupplierPaymentAndCanonicalPurchasingValidators.ValidateCanonicalDraftPurchaseOrder(nullLines)).Field);

        var emptyLines = CreateValidCanonicalDraftRequest(lines: Array.Empty<CanonicalDraftPurchaseOrderLineRequest>());
        Assert.Equal("lines", Assert.Single(
            SupplierPaymentAndCanonicalPurchasingValidators.ValidateCanonicalDraftPurchaseOrder(emptyLines)).Field);

        // Include invalid lines at indices 0 and 1 to prove DoS short-circuiting at >50 lines.
        var oversizedLines = Enumerable.Range(0, SupplierPaymentAndCanonicalPurchasingValidators.MaxCanonicalLines + 1)
            .Select(index => index switch
            {
                0 => null!,
                1 => new CanonicalDraftPurchaseOrderLineRequest(Guid.Empty, 0m, Guid.Empty, -1m, -2m, -3),
                _ => CreateValidCanonicalLine()
            })
            .ToArray();

        var oversizedRequest = CreateValidCanonicalDraftRequest(lines: oversizedLines);
        var errors = SupplierPaymentAndCanonicalPurchasingValidators.ValidateCanonicalDraftPurchaseOrder(oversizedRequest);

        var error = Assert.Single(errors);
        Assert.Equal("lines", error.Field);
    }

    [Fact]
    public void ValidateCanonicalDraftPurchaseOrder_InvalidHeaderAndPerLineFields_ReturnsExactIndexedSnakeCasePaths()
    {
        var request = new CanonicalDraftPurchaseOrderRequest(
            RequestId: Guid.Empty,
            SourcePromptId: "   ",
            SupplierId: Guid.Empty,
            Lines:
            [
                null!,
                new CanonicalDraftPurchaseOrderLineRequest(
                    ProductId: Guid.Empty,
                    Quantity: 0m,
                    ProductUomId: Guid.Empty,
                    UnitCostEntered: -1m,
                    DiscountAmount: -0.50m,
                    MinRemainingShelfDays: -1),
                new CanonicalDraftPurchaseOrderLineRequest(
                    ProductId: Guid.NewGuid(),
                    Quantity: 1.23456m,
                    ProductUomId: Guid.NewGuid(),
                    UnitCostEntered: 2.12345m,
                    DiscountAmount: 1.234m,
                    MinRemainingShelfDays: 0)
            ],
            BranchId: Guid.Empty,
            ExpectedOn: null,
            AdditionalCosts: 3.123m,
            IdempotencyKey: string.Empty);

        var errors = SupplierPaymentAndCanonicalPurchasingValidators.ValidateCanonicalDraftPurchaseOrder(request);

        Assert.Equal(16, errors.Count);
        Assert.Contains(errors, e => e.Field == "request_id");
        Assert.Contains(errors, e => e.Field == "source_prompt_id");
        Assert.Contains(errors, e => e.Field == "supplier_id");
        Assert.Contains(errors, e => e.Field == "branch_id");
        Assert.Contains(errors, e => e.Field == "additional_costs");
        Assert.Contains(errors, e => e.Field == "idempotency_key");
        Assert.Contains(errors, e => e.Field == "lines[0]");
        Assert.Contains(errors, e => e.Field == "lines[1].product_id");
        Assert.Contains(errors, e => e.Field == "lines[1].product_uom_id");
        Assert.Contains(errors, e => e.Field == "lines[1].quantity");
        Assert.Contains(errors, e => e.Field == "lines[1].unit_cost_entered");
        Assert.Contains(errors, e => e.Field == "lines[1].discount_amount");
        Assert.Contains(errors, e => e.Field == "lines[1].min_remaining_shelf_days");
        Assert.Contains(errors, e => e.Field == "lines[2].quantity");
        Assert.Contains(errors, e => e.Field == "lines[2].unit_cost_entered");
        Assert.Contains(errors, e => e.Field == "lines[2].discount_amount");

        var negativeAdditionalCostsErrors = SupplierPaymentAndCanonicalPurchasingValidators.ValidateCanonicalDraftPurchaseOrder(
            CreateValidCanonicalDraftRequest(additionalCosts: -0.01m));
        Assert.Equal("additional_costs", Assert.Single(negativeAdditionalCostsErrors).Field);
    }

    [Fact]
    public void PurchasingAndCanonicalDtos_SerializeStrictlyWithLiveApiOptions_AndExcludePiiFromCanonicalSupplier()
    {
        var now = new DateTimeOffset(2026, 12, 8, 10, 30, 0, TimeSpan.Zero);
        var orgId = Guid.NewGuid();
        var supplierId = Guid.NewGuid();
        var poId = Guid.NewGuid();
        var branchId = Guid.NewGuid();
        var employeeId = Guid.NewGuid();
        var paymentId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var uomId = Guid.NewGuid();
        var requestId = Guid.NewGuid();

        var recordPaymentReq = new RecordSupplierPaymentRequest(
            supplierId, poId, 250.50m, "EGP", PaymentMethod.CASH, "RCPT-1", "Partial settlement", "idem-sp-1");
        var supplierPaymentDto = new SupplierPaymentDto(
            paymentId, orgId, supplierId, "SUP-001", "Pharma Distributors SAE",
            poId, "PO-2026-0001", branchId, employeeId, "Dr. Ahmed",
            250.50m, "EGP", PaymentMethod.CASH, "RCPT-1", "Partial settlement", now,
            1000.00m, 900.00m, 250.50m, 749.50m, 649.50m, PurchaseOrderPaymentStatus.PARTIALLY_PAID);
        var paymentFilter = new SupplierPaymentQueryFilter(
            supplierId, poId, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 8), 1, 25);

        var canonicalSupplierProduct = new CanonicalSupplierProductDto(
            productId, uomId, 45.2500m, 44.0000m, 3, true, true);
        var canonicalSupplier = new CanonicalSupplierDto(
            "canonical.Supplier", "1.0", orgId, supplierId, "SUP-001", "Pharma Distributors SAE",
            5, true, now, [canonicalSupplierProduct]);

        var canonicalPoLine = new CanonicalPurchaseOrderLineDto(
            productId, 100.0000m, 40.0000m, 60.0000m, 4.5250m);
        var canonicalPo = new CanonicalPurchaseOrderDto(
            "canonical.PurchaseOrder", "1.0", orgId, poId, supplierId, branchId,
            PurchaseOrderStatus.PARTIALLY_RECEIVED, "EGP", 1000.00m, 250.50m,
            PurchaseOrderPaymentStatus.PARTIALLY_PAID, [canonicalPoLine], now);

        var canonicalDraftLineReq = new CanonicalDraftPurchaseOrderLineRequest(
            productId, 10.0000m, uomId, 45.2500m, 5.00m, 180);
        var canonicalDraftReq = new CanonicalDraftPurchaseOrderRequest(
            requestId, "prompt-001", supplierId, [canonicalDraftLineReq],
            branchId, new DateOnly(2026, 12, 15), 25.00m, "idem-canon-1");
        var writeResult = new CanonicalWriteResultDto(
            requestId, CanonicalWriteStatuses.Succeeded, poId, "purchase_order", now);
        var canonicalDraftResp = new CanonicalDraftPurchaseOrderResponse(writeResult, canonicalPo);

        var dtoContracts = new (object Instance, string[] ExpectedFields)[]
        {
            (recordPaymentReq, [
                "supplier_id", "purchase_order_id", "amount", "currency_code",
                "method", "payment_reference", "note", "idempotency_key"
            ]),
            (supplierPaymentDto, [
                "supplier_payment_id", "organization_id", "supplier_id", "supplier_code", "supplier_legal_name",
                "purchase_order_id", "po_no", "branch_id", "recorded_by_employee_id", "recorded_by_employee_name",
                "amount", "currency_code", "method", "payment_reference", "note", "paid_at",
                "po_total_amount", "po_effective_payable_amount", "po_paid_amount",
                "po_outstanding_amount", "po_effective_outstanding_amount", "po_payment_status"
            ]),
            (paymentFilter, [
                "supplier_id", "purchase_order_id", "from_date", "to_date", "page", "page_size"
            ]),
            (canonicalSupplierProduct, [
                "product_id", "default_product_uom_id", "unit_cost_entered",
                "last_purchased_unit_cost", "effective_lead_time_days", "is_preferred", "is_active"
            ]),
            (canonicalSupplier, [
                "schema", "version", "organization_id", "id", "supplier_code",
                "legal_name", "default_lead_time_days", "is_active", "updated_at", "products"
            ]),
            (canonicalPoLine, [
                "product_id", "ordered_quantity_base", "received_quantity_base",
                "remaining_quantity_base", "unit_cost_base"
            ]),
            (canonicalPo, [
                "schema", "version", "organization_id", "id", "supplier_id", "branch_id",
                "status", "currency", "total_amount", "paid_amount", "payment_status", "lines", "updated_at"
            ]),
            (canonicalDraftLineReq, [
                "product_id", "quantity", "product_uom_id", "unit_cost_entered",
                "discount_amount", "min_remaining_shelf_days"
            ]),
            (canonicalDraftReq, [
                "request_id", "source_prompt_id", "supplier_id", "lines",
                "branch_id", "expected_on", "additional_costs", "idempotency_key"
            ]),
            (canonicalDraftResp, ["write_result", "purchase_order"])
        };

        Assert.Equal(10, dtoContracts.Length);

        foreach (var (instance, expectedFields) in dtoContracts)
        {
            using var doc = JsonDocument.Parse(JsonSerializer.Serialize(instance, instance.GetType(), ApiJson));
            AssertExactKeys(doc.RootElement, expectedFields);
        }

        // Verify native JSON numbers, exact string enums, and pinned canonical schema/version values.
        using var supplierPaymentDoc = JsonDocument.Parse(JsonSerializer.Serialize(supplierPaymentDto, ApiJson));
        AssertJsonNumber(supplierPaymentDoc.RootElement, "amount", 250.50m);
        AssertJsonNumber(supplierPaymentDoc.RootElement, "po_total_amount", 1000.00m);
        AssertJsonNumber(supplierPaymentDoc.RootElement, "po_effective_payable_amount", 900.00m);
        AssertJsonNumber(supplierPaymentDoc.RootElement, "po_paid_amount", 250.50m);
        AssertJsonNumber(supplierPaymentDoc.RootElement, "po_outstanding_amount", 749.50m);
        AssertJsonNumber(supplierPaymentDoc.RootElement, "po_effective_outstanding_amount", 649.50m);
        Assert.Equal("CASH", supplierPaymentDoc.RootElement.GetProperty("method").GetString());
        Assert.Equal("PARTIALLY_PAID", supplierPaymentDoc.RootElement.GetProperty("po_payment_status").GetString());

        using var canonicalSupplierDoc = JsonDocument.Parse(JsonSerializer.Serialize(canonicalSupplier, ApiJson));
        Assert.Equal("canonical.Supplier", canonicalSupplierDoc.RootElement.GetProperty("schema").GetString());
        Assert.Equal("1.0", canonicalSupplierDoc.RootElement.GetProperty("version").GetString());
        var supplierProductJson = Assert.Single(canonicalSupplierDoc.RootElement.GetProperty("products").EnumerateArray());
        AssertJsonNumber(supplierProductJson, "unit_cost_entered", 45.2500m);
        AssertJsonNumber(supplierProductJson, "last_purchased_unit_cost", 44.0000m);

        // Security invariant: CanonicalSupplierDto must never expose supplier PII or tax contact fields.
        var forbiddenPiiFields = new[]
        {
            "contact_email", "email", "phone", "phone_number",
            "address", "street", "city", "postal_code", "tax_registration_number"
        };
        foreach (var forbidden in forbiddenPiiFields)
        {
            Assert.False(canonicalSupplierDoc.RootElement.TryGetProperty(forbidden, out _));
            Assert.DoesNotContain(typeof(CanonicalSupplierDto).GetProperties(), property =>
                string.Equals(property.Name, forbidden.Replace("_", string.Empty, StringComparison.Ordinal), StringComparison.OrdinalIgnoreCase));
        }

        using var canonicalPoDoc = JsonDocument.Parse(JsonSerializer.Serialize(canonicalPo, ApiJson));
        Assert.Equal("canonical.PurchaseOrder", canonicalPoDoc.RootElement.GetProperty("schema").GetString());
        Assert.Equal("1.0", canonicalPoDoc.RootElement.GetProperty("version").GetString());
        Assert.Equal("PARTIALLY_RECEIVED", canonicalPoDoc.RootElement.GetProperty("status").GetString());
        Assert.Equal("PARTIALLY_PAID", canonicalPoDoc.RootElement.GetProperty("payment_status").GetString());
        AssertJsonNumber(canonicalPoDoc.RootElement, "total_amount", 1000.00m);
        AssertJsonNumber(canonicalPoDoc.RootElement, "paid_amount", 250.50m);
        var poLineJson = Assert.Single(canonicalPoDoc.RootElement.GetProperty("lines").EnumerateArray());
        AssertJsonNumber(poLineJson, "ordered_quantity_base", 100.0000m);
        AssertJsonNumber(poLineJson, "received_quantity_base", 40.0000m);
        AssertJsonNumber(poLineJson, "remaining_quantity_base", 60.0000m);
        AssertJsonNumber(poLineJson, "unit_cost_base", 4.5250m);

        using var canonicalDraftRespDoc = JsonDocument.Parse(JsonSerializer.Serialize(canonicalDraftResp, ApiJson));
        Assert.Equal("succeeded", canonicalDraftRespDoc.RootElement.GetProperty("write_result").GetProperty("status").GetString());
        Assert.Equal("canonical.PurchaseOrder", canonicalDraftRespDoc.RootElement.GetProperty("purchase_order").GetProperty("schema").GetString());

        // Integer enum values must be strictly rejected on deserialization.
        Assert.Throws<JsonException>(() =>
            JsonSerializer.Deserialize<RecordSupplierPaymentRequest>(
                $$"""{"supplier_id":"{{supplierId}}","purchase_order_id":"{{poId}}","amount":50.00,"currency_code":"EGP","method":1}""",
                ApiJson));
        Assert.Throws<JsonException>(() =>
            JsonSerializer.Deserialize<CanonicalPurchaseOrderDto>(
                JsonSerializer.Serialize(canonicalPo, ApiJson).Replace("\"PARTIALLY_RECEIVED\"", "4", StringComparison.Ordinal),
                ApiJson));
        Assert.Throws<JsonException>(() =>
            JsonSerializer.Deserialize<SupplierPaymentDto>(
                JsonSerializer.Serialize(supplierPaymentDto, ApiJson).Replace("\"PARTIALLY_PAID\"", "2", StringComparison.Ordinal),
                ApiJson));

        // Omitted IdempotencyKey and optional defaults deserialize cleanly for header-based idempotency flows.
        var headerOnlyPayment = JsonSerializer.Deserialize<RecordSupplierPaymentRequest>(
            $$"""{"supplier_id":"{{supplierId}}","purchase_order_id":"{{poId}}","amount":75.25,"currency_code":"EGP","method":"CASH"}""",
            ApiJson);
        Assert.NotNull(headerOnlyPayment);
        Assert.Equal(75.25m, headerOnlyPayment.Amount);
        Assert.Null(headerOnlyPayment.PaymentReference);
        Assert.Null(headerOnlyPayment.Note);
        Assert.Null(headerOnlyPayment.IdempotencyKey);

        var headerOnlyCanonicalDraft = JsonSerializer.Deserialize<CanonicalDraftPurchaseOrderRequest>(
            $$"""{"request_id":"{{requestId}}","source_prompt_id":"prompt-002","supplier_id":"{{supplierId}}","lines":[{"product_id":"{{productId}}","quantity":5.0}]}""",
            ApiJson);
        Assert.NotNull(headerOnlyCanonicalDraft);
        Assert.Null(headerOnlyCanonicalDraft.BranchId);
        Assert.Null(headerOnlyCanonicalDraft.ExpectedOn);
        Assert.Equal(0m, headerOnlyCanonicalDraft.AdditionalCosts);
        Assert.Null(headerOnlyCanonicalDraft.IdempotencyKey);
        var deserializedLine = Assert.Single(headerOnlyCanonicalDraft.Lines);
        Assert.Null(deserializedLine.ProductUomId);
        Assert.Null(deserializedLine.UnitCostEntered);
        Assert.Equal(0m, deserializedLine.DiscountAmount);
        Assert.Null(deserializedLine.MinRemainingShelfDays);
    }

    private static JsonSerializerOptions GetApiJsonOptions()
    {
        var field = typeof(PharmacyERP.Api.DependencyInjection).GetField(
            "ApiJsonSerializerOptions", BindingFlags.Static | BindingFlags.NonPublic);
        Assert.NotNull(field);
        var options = Assert.IsType<JsonSerializerOptions>(field.GetValue(null));
        Assert.Equal(JsonNamingPolicy.SnakeCaseLower, options.PropertyNamingPolicy);
        return options;
    }

    private static void AssertExactKeys(JsonElement element, params string[] expectedKeys)
    {
        var actualKeys = element.EnumerateObject().Select(property => property.Name).ToHashSet(StringComparer.Ordinal);
        Assert.True(expectedKeys.ToHashSet(StringComparer.Ordinal).SetEquals(actualKeys));
    }

    private static void AssertJsonNumber(JsonElement element, string propertyName, decimal expectedValue)
    {
        var property = element.GetProperty(propertyName);
        Assert.Equal(JsonValueKind.Number, property.ValueKind);
        Assert.Equal(expectedValue, property.GetDecimal());
    }
}

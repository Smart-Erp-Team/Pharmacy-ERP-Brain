using System.Text.Json.Serialization;

namespace PharmacyERP.UnitTests.Application.Sales;

/// <summary>
/// Anti-tautology unit tests verifying <see cref="SalesOrderValidators"/> (<c>snake_case</c> error field paths,
/// quantity precision, pagination/date-range bounds, and DoS short-circuiting) and wire-contract JSON fidelity
/// of all 14 Stage 2 Sales Draft &amp; Invoice DTOs.
/// </summary>
public sealed class SalesOrderValidatorTests
{
    private static readonly JsonSerializerOptions ApiWireOptions = CreateApiWireOptions();

    private static JsonSerializerOptions CreateApiWireOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
            PropertyNameCaseInsensitive = true
        };
        options.Converters.Add(new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false));
        return options;
    }

    private static SalesOrderLineRequest CreateValidLine(decimal enteredQty = 2.5m) =>
        new(Guid.NewGuid(), Guid.NewGuid(), enteredQty);

    [Fact]
    public void ValidateCreate_ValidRequestWithFourDecimalQuantityAndMaxLines_ReturnsNoErrors()
    {
        var exactFourDecimals = new SalesOrderLineRequest(Guid.NewGuid(), Guid.NewGuid(), 0.0001m);
        var trailingZeroFourDecimals = new SalesOrderLineRequest(Guid.NewGuid(), Guid.NewGuid(), 12.345600m);
        var lines = new List<SalesOrderLineRequest>(SalesOrderValidators.MaxLines)
        {
            exactFourDecimals,
            trailingZeroFourDecimals
        };
        while (lines.Count < SalesOrderValidators.MaxLines)
        {
            lines.Add(CreateValidLine());
        }

        var request = new CreateSalesOrderRequest(
            BranchId: Guid.NewGuid(),
            Lines: lines,
            IdempotencyKey: new string('k', SalesOrderValidators.MaxIdempotencyKeyLength));

        var errors = SalesOrderValidators.ValidateCreate(request);

        Assert.Empty(errors);
    }

    [Fact]
    public void ValidateCreate_NullRequest_ReturnsSingleRequestField()
    {
        var errors = SalesOrderValidators.ValidateCreate(null);

        var error = Assert.Single(errors);
        Assert.Equal("request", error.Field);
    }

    [Fact]
    public void ValidateCreate_EmptyBranchMissingKeyAndEmptyLines_ReturnsExactSnakeCaseFields()
    {
        var request = new CreateSalesOrderRequest(
            BranchId: Guid.Empty,
            Lines: Array.Empty<SalesOrderLineRequest>(),
            IdempotencyKey: "   ");

        var errors = SalesOrderValidators.ValidateCreate(request);

        Assert.Equal(3, errors.Count);
        Assert.Contains(errors, e => e.Field == "branch_id");
        Assert.Contains(errors, e => e.Field == "idempotency_key");
        Assert.Contains(errors, e => e.Field == "lines");
    }

    [Fact]
    public void ValidateCreate_NullLinesAndOversizedLines_ShortCircuitWithLinesField()
    {
        var nullLinesRequest = new CreateSalesOrderRequest(Guid.NewGuid(), null!, "idem-1");
        var nullLinesErrors = SalesOrderValidators.ValidateCreate(nullLinesRequest);
        Assert.Equal("lines", Assert.Single(nullLinesErrors).Field);

        // Include invalid lines beyond the max cap to prove per-line iteration short-circuits at >200 lines.
        var oversizedLines = Enumerable.Range(0, SalesOrderValidators.MaxLines + 1)
            .Select(index => index == 0
                ? new SalesOrderLineRequest(Guid.Empty, Guid.Empty, 0m)
                : CreateValidLine())
            .ToArray();

        var oversizedRequest = new CreateSalesOrderRequest(Guid.NewGuid(), oversizedLines, "idem-2");
        var oversizedErrors = SalesOrderValidators.ValidateCreate(oversizedRequest);

        var error = Assert.Single(oversizedErrors);
        Assert.Equal("lines", error.Field);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData(100, true)]
    [InlineData(101, false)]
    public void ValidateCreate_IdempotencyKeyBounds_EnforceRequiredAndMax100Length(object? rawOrLength, bool expectedValid)
    {
        var idempotencyKey = rawOrLength switch
        {
            int length => new string('a', length),
            string value => value,
            _ => null
        };

        var request = new CreateSalesOrderRequest(
            Guid.NewGuid(),
            [CreateValidLine()],
            idempotencyKey);

        var errors = SalesOrderValidators.ValidateCreate(request);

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
    public void ValidateCreate_InvalidLineFieldsAndOverFourDecimalPlaces_ReturnsExactIndexedSnakeCasePaths()
    {
        var request = new CreateSalesOrderRequest(
            BranchId: Guid.NewGuid(),
            Lines:
            [
                null!,
                new SalesOrderLineRequest(Guid.Empty, Guid.Empty, 0m),
                new SalesOrderLineRequest(Guid.NewGuid(), Guid.NewGuid(), -1.5m),
                new SalesOrderLineRequest(Guid.NewGuid(), Guid.NewGuid(), 1.23456m),
                new SalesOrderLineRequest(Guid.NewGuid(), Guid.NewGuid(), 0.00001m)
            ],
            IdempotencyKey: "idem-lines-1");

        var errors = SalesOrderValidators.ValidateCreate(request);

        Assert.Equal(7, errors.Count);
        Assert.Contains(errors, e => e.Field == "lines[0]");
        Assert.Contains(errors, e => e.Field == "lines[1].product_id");
        Assert.Contains(errors, e => e.Field == "lines[1].product_uom_id");
        Assert.Contains(errors, e => e.Field == "lines[1].entered_qty");
        Assert.Contains(errors, e => e.Field == "lines[2].entered_qty");
        Assert.Contains(errors, e => e.Field == "lines[3].entered_qty");
        Assert.Contains(errors, e => e.Field == "lines[4].entered_qty");
    }

    [Fact]
    public void ValidateReplaceLines_CoversNullValidInvalidAndOversizedInputs()
    {
        var nullErrors = SalesOrderValidators.ValidateReplaceLines(null);
        Assert.Equal("request", Assert.Single(nullErrors).Field);

        var validRequest = new ReplaceSalesOrderLinesRequest(
            [CreateValidLine(3.25m)],
            "idem-replace-1");
        Assert.Empty(SalesOrderValidators.ValidateReplaceLines(validRequest));

        var invalidRequest = new ReplaceSalesOrderLinesRequest(
            [
                null!,
                new SalesOrderLineRequest(Guid.Empty, Guid.Empty, 2.12345m)
            ],
            IdempotencyKey: new string('x', SalesOrderValidators.MaxIdempotencyKeyLength + 1));

        var errors = SalesOrderValidators.ValidateReplaceLines(invalidRequest);

        Assert.Equal(5, errors.Count);
        Assert.Contains(errors, e => e.Field == "idempotency_key");
        Assert.Contains(errors, e => e.Field == "lines[0]");
        Assert.Contains(errors, e => e.Field == "lines[1].product_id");
        Assert.Contains(errors, e => e.Field == "lines[1].product_uom_id");
        Assert.Contains(errors, e => e.Field == "lines[1].entered_qty");

        var oversized = new ReplaceSalesOrderLinesRequest(
            Enumerable.Range(0, SalesOrderValidators.MaxLines + 1).Select(_ => CreateValidLine()).ToArray(),
            "idem-replace-2");
        Assert.Equal("lines", Assert.Single(SalesOrderValidators.ValidateReplaceLines(oversized)).Field);
    }

    [Fact]
    public void ValidateCancel_AllowsOptionalReasonUpTo500Chars_AndRejectsMissingKeyOrOver500Reason()
    {
        var nullErrors = SalesOrderValidators.ValidateCancel(null);
        Assert.Equal("request", Assert.Single(nullErrors).Field);

        Assert.Empty(SalesOrderValidators.ValidateCancel(new CancelSalesOrderRequest(null, "idem-cancel-1")));
        Assert.Empty(SalesOrderValidators.ValidateCancel(new CancelSalesOrderRequest("   ", "idem-cancel-2")));
        Assert.Empty(SalesOrderValidators.ValidateCancel(new CancelSalesOrderRequest(
            new string('r', SalesOrderValidators.MaxReasonLength),
            "idem-cancel-3")));

        var invalidErrors = SalesOrderValidators.ValidateCancel(new CancelSalesOrderRequest(
            Reason: new string('r', SalesOrderValidators.MaxReasonLength + 1),
            IdempotencyKey: string.Empty));

        Assert.Equal(2, invalidErrors.Count);
        Assert.Contains(invalidErrors, e => e.Field == "idempotency_key");
        Assert.Contains(invalidErrors, e => e.Field == "reason");
    }

    [Theory]
    [InlineData(1, 1, true, false, false)]
    [InlineData(1, 25, true, false, false)]
    [InlineData(5, 200, true, false, false)]
    [InlineData(0, 25, false, true, false)]
    [InlineData(-1, 25, false, true, false)]
    [InlineData(1, 0, false, false, true)]
    [InlineData(1, -10, false, false, true)]
    [InlineData(1, 201, false, false, true)]
    [InlineData(0, 201, false, true, true)]
    public void ValidatePagination_EnforcesPositivePageAndPageSizeUpTo200(
        int page,
        int pageSize,
        bool expectedValid,
        bool expectPageError,
        bool expectPageSizeError)
    {
        var errors = SalesOrderValidators.ValidatePagination(page, pageSize);

        if (expectedValid)
        {
            Assert.Empty(errors);
            return;
        }

        Assert.Equal(expectPageError, errors.Any(e => e.Field == "page"));
        Assert.Equal(expectPageSizeError, errors.Any(e => e.Field == "page_size"));
    }

    [Fact]
    public void ValidateDateRange_AllowsValidOrOpenRanges_AndEmitsBothFieldsWhenInverted()
    {
        var day1 = new DateTimeOffset(2026, 6, 1, 8, 0, 0, TimeSpan.Zero);
        var day2 = new DateTimeOffset(2026, 6, 2, 8, 0, 0, TimeSpan.Zero);

        Assert.Empty(SalesOrderValidators.ValidateDateRange(null, null));
        Assert.Empty(SalesOrderValidators.ValidateDateRange(day1, null));
        Assert.Empty(SalesOrderValidators.ValidateDateRange(null, day2));
        Assert.Empty(SalesOrderValidators.ValidateDateRange(day1, day1));
        Assert.Empty(SalesOrderValidators.ValidateDateRange(day1, day2));

        // 10:00 UTC+0 is later than 11:00 UTC+2 (09:00 UTC).
        var laterInstant = new DateTimeOffset(2026, 6, 1, 10, 0, 0, TimeSpan.Zero);
        var earlierInstantWithOffset = new DateTimeOffset(2026, 6, 1, 11, 0, 0, TimeSpan.FromHours(2));

        var invertedErrors = SalesOrderValidators.ValidateDateRange(laterInstant, earlierInstantWithOffset);

        Assert.Equal(2, invertedErrors.Count);
        Assert.Contains(invertedErrors, e => e.Field == "from_date");
        Assert.Contains(invertedErrors, e => e.Field == "to_date");
    }

    [Fact]
    public void AllSalesDtos_SerializeStrictlyAsSnakeCaseWithNativeDecimalNumbersAndStringOnlyEnums()
    {
        var now = new DateTimeOffset(2026, 6, 1, 14, 30, 0, TimeSpan.Zero);
        var orgId = Guid.NewGuid();
        var branchId = Guid.NewGuid();
        var orderId = Guid.NewGuid();
        var orderLineId = Guid.NewGuid();
        var invoiceId = Guid.NewGuid();
        var invoiceLineId = Guid.NewGuid();
        var employeeId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var uomId = Guid.NewGuid();

        var lineReq = new SalesOrderLineRequest(productId, uomId, 2.5m);
        var createReq = new CreateSalesOrderRequest(branchId, [lineReq], "idem-so-1");
        var replaceReq = new ReplaceSalesOrderLinesRequest([lineReq], "idem-rep-1");
        var cancelReq = new CancelSalesOrderRequest("Customer changed mind", "idem-can-1");
        var orderLineDto = new SalesOrderLineDto(
            orderLineId, productId, "SKU-01", "Panadol", uomId, "BOX",
            2.5m, 1.0000m, 2.5000m, 40.00m, 0.00m, 0.14m, 14.00m, 114.00m);
        var orderDto = new SalesOrderDto(
            orderId, orgId, branchId, employeeId, "Dr. Ahmed", "SO-2026-0001",
            OrderChannel.POS, SalesOrderStatus.DRAFT, "EGP",
            100.00m, 0.00m, 14.00m, 114.00m, "idem-so-1", now, null, [orderLineDto]);
        var orderSummaryDto = new SalesOrderSummaryDto(
            orderId, branchId, "SO-2026-0001", OrderChannel.POS, SalesOrderStatus.COMPLETED,
            "EGP", 114.00m, 1, employeeId, now, now);
        var orderFilter = new SalesOrderQueryFilter(branchId, SalesOrderStatus.DRAFT, now.AddDays(-1), now);

        var invoiceLineDto = new SalesInvoiceLineDto(
            invoiceLineId, orderLineId, productId, "SKU-01", "Panadol", uomId, "BOX",
            2.5m, 1.0000m, 2.5000m, 40.00m, 0.00m, 0.14m, 14.00m, 100.00m, 114.00m, 25.00m);
        var paymentSummaryDto = new SalesInvoicePaymentSummaryDto(
            Guid.NewGuid(), employeeId, "Dr. Ahmed", 114.00m, 120.00m, 6.00m, PaymentMethod.CASH, now, "Exact change");
        var refundSummaryDto = new SalesInvoiceRefundSummaryDto(
            Guid.NewGuid(), Guid.NewGuid(), employeeId, "Dr. Sara", 20.00m, PaymentMethod.CASH, now);
        var invoiceDto = new SalesInvoiceDto(
            invoiceId, orgId, branchId, orderId, "INV-2026-0001",
            SalesInvoiceStatus.ISSUED, "EGP", 100.00m, 0.00m, 14.00m, 114.00m, 114.00m, 20.00m,
            SalesPaymentStatus.PARTIALLY_REFUNDED, now, [invoiceLineDto], [paymentSummaryDto], [refundSummaryDto]);
        var invoiceSummaryDto = new SalesInvoiceSummaryDto(
            invoiceId, branchId, orderId, "INV-2026-0001", SalesInvoiceStatus.ISSUED,
            "EGP", 100.00m, 0.00m, 14.00m, 114.00m, 114.00m, 0.00m, SalesPaymentStatus.PAID, now);
        var invoiceFilter = new SalesInvoiceQueryFilter(branchId, "INV-2026", SalesPaymentStatus.PAID, now.AddDays(-7), now);

        var dtoContracts = new (object Instance, string[] ExpectedFields)[]
        {
            (lineReq, ["product_id", "product_uom_id", "entered_qty"]),
            (createReq, ["branch_id", "lines", "idempotency_key"]),
            (replaceReq, ["lines", "idempotency_key"]),
            (cancelReq, ["reason", "idempotency_key"]),
            (orderLineDto, ["order_line_id", "product_id", "product_sku", "product_name", "product_uom_id", "uom_code", "entered_qty", "conversion_snapshot", "quantity_base", "unit_price_snapshot", "discount_amount", "tax_rate_snapshot", "tax_amount_snapshot", "line_total"]),
            (orderDto, ["sales_order_id", "organization_id", "branch_id", "created_by_employee_id", "created_by_employee_name", "order_no", "channel", "order_status", "currency_code", "estimated_subtotal", "estimated_discount_total", "estimated_tax_total", "estimated_grand_total", "idempotency_key", "created_at", "completed_at", "lines"]),
            (orderSummaryDto, ["sales_order_id", "branch_id", "order_no", "channel", "order_status", "currency_code", "estimated_grand_total", "line_count", "created_by_employee_id", "created_at", "completed_at"]),
            (orderFilter, ["branch_id", "status", "from_date", "to_date", "page", "page_size"]),
            (invoiceLineDto, ["invoice_line_id", "source_order_line_id", "product_id", "product_sku", "product_name", "product_uom_id", "uom_code", "entered_qty", "conversion_snapshot", "quantity_base", "unit_price_snapshot", "discount_amount", "tax_rate_snapshot", "tax_amount", "net_amount", "line_total", "unit_cost_snapshot"]),
            (paymentSummaryDto, ["payment_id", "received_by_employee_id", "received_by_employee_name", "amount_due", "cash_tendered_amount", "change_amount", "method", "paid_at", "note"]),
            (refundSummaryDto, ["refund_id", "sales_return_id", "processed_by_employee_id", "processed_by_employee_name", "amount", "method", "refunded_at"]),
            (invoiceDto, ["invoice_id", "organization_id", "branch_id", "sales_order_id", "invoice_no", "status", "currency_code", "subtotal", "discount_total", "tax_total", "grand_total", "paid_amount", "refunded_amount", "payment_status", "issued_at", "lines", "payments", "refunds"]),
            (invoiceSummaryDto, ["invoice_id", "branch_id", "sales_order_id", "invoice_no", "status", "currency_code", "subtotal", "discount_total", "tax_total", "grand_total", "paid_amount", "refunded_amount", "payment_status", "issued_at"]),
            (invoiceFilter, ["branch_id", "invoice_no", "payment_status", "from_date", "to_date", "page", "page_size"])
        };

        Assert.Equal(14, dtoContracts.Length);

        foreach (var (instance, expectedFields) in dtoContracts)
        {
            var json = JsonSerializer.Serialize(instance, instance.GetType(), ApiWireOptions);
            using var doc = JsonDocument.Parse(json);
            var actualPropertyNames = doc.RootElement
                .EnumerateObject()
                .Select(p => p.Name)
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();

            var sortedExpected = expectedFields
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();

            Assert.Equal(sortedExpected, actualPropertyNames);
        }

        // Security invariant: SalesOrderLineRequest must never accept or expose client-supplied pricing/discount/tax fields.
        var lineReqJson = JsonSerializer.Serialize(lineReq, ApiWireOptions);
        using var lineReqDoc = JsonDocument.Parse(lineReqJson);
        Assert.False(lineReqDoc.RootElement.TryGetProperty("unit_price", out _));
        Assert.False(lineReqDoc.RootElement.TryGetProperty("unit_price_snapshot", out _));
        Assert.False(lineReqDoc.RootElement.TryGetProperty("discount_amount", out _));
        Assert.False(lineReqDoc.RootElement.TryGetProperty("tax_rate", out _));
        Assert.False(lineReqDoc.RootElement.TryGetProperty("tax_amount", out _));
        Assert.False(lineReqDoc.RootElement.TryGetProperty("line_total", out _));
        Assert.Equal(JsonValueKind.Number, lineReqDoc.RootElement.GetProperty("entered_qty").ValueKind);

        // Decimals must serialize as native JSON numbers across order and invoice DTOs.
        var orderJson = JsonSerializer.Serialize(orderDto, ApiWireOptions);
        using var orderDoc = JsonDocument.Parse(orderJson);
        Assert.Equal(JsonValueKind.Number, orderDoc.RootElement.GetProperty("estimated_grand_total").ValueKind);
        Assert.Equal("POS", orderDoc.RootElement.GetProperty("channel").GetString());
        Assert.Equal("DRAFT", orderDoc.RootElement.GetProperty("order_status").GetString());

        var invoiceJson = JsonSerializer.Serialize(invoiceDto, ApiWireOptions);
        using var invoiceDoc = JsonDocument.Parse(invoiceJson);
        Assert.Equal(JsonValueKind.Number, invoiceDoc.RootElement.GetProperty("grand_total").ValueKind);
        Assert.Equal("ISSUED", invoiceDoc.RootElement.GetProperty("status").GetString());
        Assert.Equal("PARTIALLY_REFUNDED", invoiceDoc.RootElement.GetProperty("payment_status").GetString());

        var paymentJson = JsonSerializer.Serialize(paymentSummaryDto, ApiWireOptions);
        using var paymentDoc = JsonDocument.Parse(paymentJson);
        Assert.Equal(JsonValueKind.Number, paymentDoc.RootElement.GetProperty("cash_tendered_amount").ValueKind);
        Assert.Equal("CASH", paymentDoc.RootElement.GetProperty("method").GetString());

        // Integer enum values must be strictly rejected on deserialization.
        Assert.Throws<JsonException>(() =>
            JsonSerializer.Deserialize<SalesOrderSummaryDto>(
                JsonSerializer.Serialize(orderSummaryDto, ApiWireOptions).Replace("\"COMPLETED\"", "2", StringComparison.Ordinal),
                ApiWireOptions));
        Assert.Throws<JsonException>(() =>
            JsonSerializer.Deserialize<SalesInvoiceSummaryDto>(
                JsonSerializer.Serialize(invoiceSummaryDto, ApiWireOptions).Replace("\"PAID\"", "1", StringComparison.Ordinal),
                ApiWireOptions));
        Assert.Throws<JsonException>(() =>
            JsonSerializer.Deserialize<SalesInvoicePaymentSummaryDto>(
                paymentJson.Replace("\"CASH\"", "1", StringComparison.Ordinal),
                ApiWireOptions));

        // Optional trailing IdempotencyKey and default pagination values deserialize cleanly when omitted.
        var headerOnlyCreate = JsonSerializer.Deserialize<CreateSalesOrderRequest>(
            $$"""{"branch_id":"{{branchId}}","lines":[{"product_id":"{{productId}}","product_uom_id":"{{uomId}}","entered_qty":1.5}]}""",
            ApiWireOptions);
        Assert.NotNull(headerOnlyCreate);
        Assert.Null(headerOnlyCreate.IdempotencyKey);

        Assert.Equal(1, orderFilter.Page);
        Assert.Equal(25, orderFilter.PageSize);
        Assert.Equal(1, invoiceFilter.Page);
        Assert.Equal(25, invoiceFilter.PageSize);
    }
}

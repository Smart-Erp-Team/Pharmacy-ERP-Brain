using System.Globalization;
using System.Text.Json.Serialization;

namespace PharmacyERP.UnitTests.Application.Sales;

/// <summary>
/// Anti-tautology unit tests verifying <see cref="SalesCheckoutValidators"/> and <see cref="SalesReturnValidators"/>
/// (<c>snake_case</c> error field paths, decimal precision bounds, duplicate-line rejection, and DoS short-circuiting)
/// and wire-contract JSON fidelity of all 9 Stage 2 Checkout &amp; Sales Return DTOs.
/// </summary>
public sealed class SalesCheckoutAndReturnValidatorTests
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

    private static SalesReturnLineRequest CreateValidReturnLine(
        Guid? invoiceLineId = null,
        decimal quantityBase = 1.5m,
        ReturnDisposition disposition = ReturnDisposition.RESTOCK) =>
        new(invoiceLineId ?? Guid.NewGuid(), quantityBase, disposition);

    [Fact]
    public void ValidateComplete_ValidRequestsWithTwoDecimalPlacesTrailingZerosAndMaxNote_ReturnsNoErrors()
    {
        var twoDecimals = new CompleteSalesOrderRequest(
            CashTenderedAmount: 100.25m,
            Method: PaymentMethod.CASH,
            Note: null,
            IdempotencyKey: new string('k', SalesCheckoutValidators.MaxIdempotencyKeyLength));

        var trailingZerosAndMaxNote = new CompleteSalesOrderRequest(
            CashTenderedAmount: 50.2500m,
            Method: PaymentMethod.CASH,
            Note: new string('n', SalesCheckoutValidators.MaxNoteLength),
            IdempotencyKey: "idem-complete-valid-2");

        Assert.Empty(SalesCheckoutValidators.ValidateComplete(twoDecimals));
        Assert.Empty(SalesCheckoutValidators.ValidateComplete(trailingZerosAndMaxNote));
    }

    [Fact]
    public void ValidateComplete_NullRequest_ReturnsSingleRequestField()
    {
        var errors = SalesCheckoutValidators.ValidateComplete(null);

        var error = Assert.Single(errors);
        Assert.Equal("request", error.Field);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData(100, true)]
    [InlineData(101, false)]
    public void ValidateComplete_IdempotencyKeyBounds_EnforceRequiredAndMax100Length(
        object? rawOrLength,
        bool expectedValid)
    {
        var idempotencyKey = rawOrLength switch
        {
            int length => new string('a', length),
            string value => value,
            _ => null
        };

        var request = new CompleteSalesOrderRequest(
            CashTenderedAmount: 25.00m,
            Method: PaymentMethod.CASH,
            Note: null,
            IdempotencyKey: idempotencyKey);

        var errors = SalesCheckoutValidators.ValidateComplete(request);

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

    [Theory]
    [InlineData("0", false)]
    [InlineData("-10.00", false)]
    [InlineData("0.01", true)]
    [InlineData("10.12", true)]
    [InlineData("10.1200", true)]
    [InlineData("10.123", false)]
    [InlineData("0.001", false)]
    public void ValidateComplete_CashTenderedAmount_EnforcesPositiveAndMaxTwoDecimalPlaces(
        string rawAmount,
        bool expectedValid)
    {
        var request = new CompleteSalesOrderRequest(
            CashTenderedAmount: decimal.Parse(rawAmount, CultureInfo.InvariantCulture),
            Method: PaymentMethod.CASH,
            Note: null,
            IdempotencyKey: "idem-amount-check");

        var errors = SalesCheckoutValidators.ValidateComplete(request);

        if (expectedValid)
        {
            Assert.Empty(errors);
        }
        else
        {
            var error = Assert.Single(errors);
            Assert.Equal("cash_tendered_amount", error.Field);
        }
    }

    [Fact]
    public void ValidateComplete_InvalidMethodAmountAndOverlongNote_ReturnsAllExactSnakeCaseFields()
    {
        var request = new CompleteSalesOrderRequest(
            CashTenderedAmount: 10.123m,
            Method: (PaymentMethod)999,
            Note: new string('x', SalesCheckoutValidators.MaxNoteLength + 1),
            IdempotencyKey: "   ");

        var errors = SalesCheckoutValidators.ValidateComplete(request);

        Assert.Equal(4, errors.Count);
        Assert.Contains(errors, e => e.Field == "idempotency_key");
        Assert.Contains(errors, e => e.Field == "method");
        Assert.Contains(errors, e => e.Field == "cash_tendered_amount");
        Assert.Contains(errors, e => e.Field == "note");
    }

    [Fact]
    public void ValidateCreateReturn_ValidRequestWithFourDecimalsAllDispositionsNoRefundAndMaxLines_ReturnsNoErrors()
    {
        var lines = new List<SalesReturnLineRequest>(SalesReturnValidators.MaxLines)
        {
            CreateValidReturnLine(Guid.NewGuid(), 0.0001m, ReturnDisposition.RESTOCK),
            CreateValidReturnLine(Guid.NewGuid(), 12.345600m, ReturnDisposition.QUARANTINE),
            CreateValidReturnLine(Guid.NewGuid(), 2.0000m, ReturnDisposition.SCRAP)
        };
        while (lines.Count < SalesReturnValidators.MaxLines)
        {
            lines.Add(CreateValidReturnLine());
        }

        var request = new CreateSalesReturnRequest(
            InvoiceId: Guid.NewGuid(),
            ReasonCode: new string('R', SalesReturnValidators.MaxReasonCodeLength),
            Lines: lines,
            ApprovedByEmployeeId: Guid.NewGuid(),
            RefundMethod: PaymentMethod.CASH,
            IssueCashRefund: false,
            IdempotencyKey: new string('k', SalesReturnValidators.MaxIdempotencyKeyLength));

        var errors = SalesReturnValidators.ValidateCreate(request);

        Assert.Empty(errors);
    }

    [Fact]
    public void ValidateCreateReturn_NullRequest_ReturnsSingleRequestField()
    {
        var errors = SalesReturnValidators.ValidateCreate(null);

        var error = Assert.Single(errors);
        Assert.Equal("request", error.Field);
    }

    [Fact]
    public void ValidateCreateReturn_InvalidHeaderFields_ReturnsExactSnakeCaseFieldsEvenWhenIssueCashRefundFalse()
    {
        var request = new CreateSalesReturnRequest(
            InvoiceId: Guid.Empty,
            ReasonCode: "   ",
            Lines: [CreateValidReturnLine()],
            ApprovedByEmployeeId: Guid.Empty,
            RefundMethod: (PaymentMethod)999,
            IssueCashRefund: false,
            IdempotencyKey: string.Empty);

        var errors = SalesReturnValidators.ValidateCreate(request);

        Assert.Equal(5, errors.Count);
        Assert.Contains(errors, e => e.Field == "invoice_id");
        Assert.Contains(errors, e => e.Field == "reason_code");
        Assert.Contains(errors, e => e.Field == "idempotency_key");
        Assert.Contains(errors, e => e.Field == "refund_method");
        Assert.Contains(errors, e => e.Field == "approved_by_employee_id");
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData(40, true)]
    [InlineData(41, false)]
    public void ValidateCreateReturn_ReasonCodeBounds_EnforceRequiredAndMax40Length(
        object? rawOrLength,
        bool expectedValid)
    {
        var reasonCode = rawOrLength switch
        {
            int length => new string('R', length),
            string value => value,
            _ => string.Empty
        };

        if (rawOrLength is null)
        {
            reasonCode = null!;
        }

        var request = new CreateSalesReturnRequest(
            InvoiceId: Guid.NewGuid(),
            ReasonCode: reasonCode,
            Lines: [CreateValidReturnLine()],
            ApprovedByEmployeeId: null,
            RefundMethod: PaymentMethod.CASH,
            IssueCashRefund: true,
            IdempotencyKey: "idem-reason-check");

        var errors = SalesReturnValidators.ValidateCreate(request);

        if (expectedValid)
        {
            Assert.Empty(errors);
        }
        else
        {
            var error = Assert.Single(errors);
            Assert.Equal("reason_code", error.Field);
        }
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData(100, true)]
    [InlineData(101, false)]
    public void ValidateCreateReturn_IdempotencyKeyBounds_EnforceRequiredAndMax100Length(
        object? rawOrLength,
        bool expectedValid)
    {
        var idempotencyKey = rawOrLength switch
        {
            int length => new string('a', length),
            string value => value,
            _ => null
        };

        var request = new CreateSalesReturnRequest(
            InvoiceId: Guid.NewGuid(),
            ReasonCode: "DAMAGED",
            Lines: [CreateValidReturnLine()],
            IdempotencyKey: idempotencyKey);

        var errors = SalesReturnValidators.ValidateCreate(request);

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
    public void ValidateCreateReturn_NullEmptyAndOversizedLines_ShortCircuitBeforePerLineIteration()
    {
        var nullLinesRequest = new CreateSalesReturnRequest(
            Guid.NewGuid(),
            "DAMAGED",
            null!,
            IdempotencyKey: "idem-ret-null");
        Assert.Equal("lines", Assert.Single(SalesReturnValidators.ValidateCreate(nullLinesRequest)).Field);

        var emptyLinesRequest = new CreateSalesReturnRequest(
            Guid.NewGuid(),
            "DAMAGED",
            Array.Empty<SalesReturnLineRequest>(),
            IdempotencyKey: "idem-ret-empty");
        Assert.Equal("lines", Assert.Single(SalesReturnValidators.ValidateCreate(emptyLinesRequest)).Field);

        // Include invalid lines at index 0 and 1 (null and invalid fields) to prove DoS short-circuiting at >200 lines.
        var oversizedLines = Enumerable.Range(0, SalesReturnValidators.MaxLines + 1)
            .Select(index => index switch
            {
                0 => null!,
                1 => new SalesReturnLineRequest(Guid.Empty, -5.12345m, (ReturnDisposition)999),
                _ => CreateValidReturnLine()
            })
            .ToArray();

        var oversizedRequest = new CreateSalesReturnRequest(
            Guid.NewGuid(),
            "DAMAGED",
            oversizedLines,
            IdempotencyKey: "idem-ret-oversized");

        var errors = SalesReturnValidators.ValidateCreate(oversizedRequest);

        var error = Assert.Single(errors);
        Assert.Equal("lines", error.Field);
    }

    [Fact]
    public void ValidateCreateReturn_InvalidLineFieldsDuplicatesPrecisionAndDisposition_ReturnsExactIndexedSnakeCasePaths()
    {
        var duplicateInvoiceLineId = Guid.NewGuid();

        var request = new CreateSalesReturnRequest(
            InvoiceId: Guid.NewGuid(),
            ReasonCode: "CUSTOMER_RETURN",
            Lines:
            [
                null!,
                new SalesReturnLineRequest(Guid.Empty, 0m, (ReturnDisposition)999),
                new SalesReturnLineRequest(duplicateInvoiceLineId, 1.0000m, ReturnDisposition.RESTOCK),
                new SalesReturnLineRequest(duplicateInvoiceLineId, -2.5m, ReturnDisposition.QUARANTINE),
                new SalesReturnLineRequest(Guid.NewGuid(), 1.23456m, ReturnDisposition.SCRAP),
                new SalesReturnLineRequest(Guid.NewGuid(), 0.00001m, (ReturnDisposition)0)
            ],
            IdempotencyKey: "idem-ret-lines");

        var errors = SalesReturnValidators.ValidateCreate(request);

        Assert.Equal(9, errors.Count);
        Assert.Contains(errors, e => e.Field == "lines[0]");
        Assert.Contains(errors, e => e.Field == "lines[1].invoice_line_id");
        Assert.Contains(errors, e => e.Field == "lines[1].quantity_base");
        Assert.Contains(errors, e => e.Field == "lines[1].disposition");
        Assert.DoesNotContain(errors, e => e.Field.StartsWith("lines[2]", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.Field == "lines[3].invoice_line_id");
        Assert.Contains(errors, e => e.Field == "lines[3].quantity_base");
        Assert.Contains(errors, e => e.Field == "lines[4].quantity_base");
        Assert.Contains(errors, e => e.Field == "lines[5].quantity_base");
        Assert.Contains(errors, e => e.Field == "lines[5].disposition");
    }

    [Fact]
    public void AllCheckoutAndReturnDtos_SerializeStrictlyAsSnakeCaseWithNativeNumbersStringEnumsAndExcludedClientFields()
    {
        var now = new DateTimeOffset(2026, 6, 1, 15, 45, 0, TimeSpan.Zero);
        var orgId = Guid.NewGuid();
        var branchId = Guid.NewGuid();
        var orderId = Guid.NewGuid();
        var orderLineId = Guid.NewGuid();
        var invoiceId = Guid.NewGuid();
        var invoiceLineId = Guid.NewGuid();
        var employeeId = Guid.NewGuid();
        var approverId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var uomId = Guid.NewGuid();
        var batchId = Guid.NewGuid();
        var locationId = Guid.NewGuid();
        var paymentId = Guid.NewGuid();
        var inventoryTxnId = Guid.NewGuid();
        var returnId = Guid.NewGuid();
        var returnLineId = Guid.NewGuid();
        var refundId = Guid.NewGuid();
        var returnStockTxnId = Guid.NewGuid();
        var scrapOutTxnId = Guid.NewGuid();

        var completeReq = new CompleteSalesOrderRequest(120.00m, PaymentMethod.CASH, "Exact change", "idem-comp-1");
        var paymentDto = new SalesPaymentDto(
            paymentId, orgId, branchId, invoiceId, employeeId,
            114.00m, 120.00m, 6.00m, PaymentMethod.CASH, "idem-comp-1", now, "Exact change");
        var completedLineDto = new CompletedSaleLineDto(
            invoiceLineId, orderLineId, productId, uomId,
            2.5m, 1.0000m, 2.5000m, 40.00m, 0.00m, 0.14m, 14.00m, 100.00m, 114.00m, 25.00m);
        var completeResultDto = new CompleteSalesOrderResultDto(
            orderId, "SO-2026-0001", SalesOrderStatus.COMPLETED, now,
            invoiceId, "INV-2026-0001", SalesInvoiceStatus.ISSUED, SalesPaymentStatus.PAID,
            "EGP", 100.00m, 0.00m, 14.00m, 114.00m, 114.00m, 0.00m, now,
            paymentDto, inventoryTxnId, "TXN-2026-0001", [completedLineDto]);

        var returnLineReq = new SalesReturnLineRequest(invoiceLineId, 1.0000m, ReturnDisposition.RESTOCK);
        var createReturnReq = new CreateSalesReturnRequest(
            invoiceId, "DAMAGED", [returnLineReq], approverId, PaymentMethod.CASH, true, "idem-ret-1");
        var returnLineDto = new SalesReturnLineDto(
            returnLineId, invoiceLineId, productId, batchId, locationId,
            1.0000m, 45.60m, ReturnDisposition.QUARANTINE);
        var refundDto = new SalesRefundDto(
            refundId, returnId, invoiceId, branchId, employeeId,
            45.60m, PaymentMethod.CASH, "idem-ret-1", now);
        var returnDto = new SalesReturnDto(
            returnId, orgId, branchId, invoiceId, "RET-2026-0001",
            SalesReturnStatus.POSTED, "DAMAGED", employeeId, approverId,
            45.60m, SalesRefundStatus.REFUNDED, "idem-ret-1", now,
            returnStockTxnId, scrapOutTxnId, refundDto, [returnLineDto]);

        var dtoContracts = new (object Instance, string[] ExpectedFields)[]
        {
            (completeReq, ["cash_tendered_amount", "method", "note", "idempotency_key"]),
            (paymentDto, ["payment_id", "organization_id", "branch_id", "invoice_id", "received_by_employee_id", "amount_due", "cash_tendered_amount", "change_amount", "method", "idempotency_key", "paid_at", "note"]),
            (completedLineDto, ["invoice_line_id", "source_order_line_id", "product_id", "product_uom_id", "entered_qty", "conversion_snapshot", "quantity_base", "unit_price_snapshot", "discount_amount", "tax_rate_snapshot", "tax_amount", "net_amount", "line_total", "unit_cost_snapshot"]),
            (completeResultDto, ["sales_order_id", "order_no", "order_status", "completed_at", "invoice_id", "invoice_no", "invoice_status", "payment_status", "currency_code", "subtotal", "discount_total", "tax_total", "grand_total", "paid_amount", "refunded_amount", "issued_at", "payment", "inventory_txn_id", "inventory_txn_no", "lines"]),
            (returnLineReq, ["invoice_line_id", "quantity_base", "disposition", "entered_uom_id", "entered_qty"]),
            (createReturnReq, ["invoice_id", "reason_code", "lines", "approved_by_employee_id", "refund_method", "issue_cash_refund", "idempotency_key"]),
            (returnLineDto, ["return_line_id", "invoice_line_id", "product_id", "batch_id", "destination_location_id", "quantity_base", "refund_amount", "disposition"]),
            (refundDto, ["refund_id", "sales_return_id", "invoice_id", "branch_id", "processed_by_employee_id", "amount", "method", "idempotency_key", "refunded_at"]),
            (returnDto, ["return_id", "organization_id", "branch_id", "invoice_id", "return_no", "status", "reason_code", "received_by_employee_id", "approved_by_employee_id", "refund_amount", "refund_status", "idempotency_key", "received_at", "return_stock_txn_id", "scrap_out_txn_id", "refund", "lines"])
        };

        Assert.Equal(9, dtoContracts.Length);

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

        // Security invariants: write request DTOs must never accept client-supplied financials, batches, or locations.
        Assert.DoesNotContain(typeof(CompleteSalesOrderRequest).GetProperties(), p =>
            p.Name is "AmountDue" or "ChangeAmount" or "Subtotal" or "DiscountTotal" or "TaxTotal" or "GrandTotal" or "PaidAmount");
        Assert.DoesNotContain(typeof(SalesReturnLineRequest).GetProperties(), p =>
            p.Name is "BatchId" or "DestinationLocationId" or "RefundAmount");
        Assert.DoesNotContain(typeof(CreateSalesReturnRequest).GetProperties(), p =>
            p.Name is "RefundAmount" or "RefundStatus" or "Status" or "OrganizationId" or "BranchId" or "ReceivedByEmployeeId");

        // Decimals must serialize as native JSON numbers and enums as exact uppercase strings.
        var completeResultJson = JsonSerializer.Serialize(completeResultDto, ApiWireOptions);
        using var completeResultDoc = JsonDocument.Parse(completeResultJson);
        Assert.Equal(JsonValueKind.Number, completeResultDoc.RootElement.GetProperty("grand_total").ValueKind);
        Assert.Equal("COMPLETED", completeResultDoc.RootElement.GetProperty("order_status").GetString());
        Assert.Equal("ISSUED", completeResultDoc.RootElement.GetProperty("invoice_status").GetString());
        Assert.Equal("PAID", completeResultDoc.RootElement.GetProperty("payment_status").GetString());

        var paymentJson = JsonSerializer.Serialize(paymentDto, ApiWireOptions);
        using var paymentDoc = JsonDocument.Parse(paymentJson);
        Assert.Equal(JsonValueKind.Number, paymentDoc.RootElement.GetProperty("cash_tendered_amount").ValueKind);
        Assert.Equal("CASH", paymentDoc.RootElement.GetProperty("method").GetString());

        var returnJson = JsonSerializer.Serialize(returnDto, ApiWireOptions);
        using var returnDoc = JsonDocument.Parse(returnJson);
        Assert.Equal(JsonValueKind.Number, returnDoc.RootElement.GetProperty("refund_amount").ValueKind);
        Assert.Equal("POSTED", returnDoc.RootElement.GetProperty("status").GetString());
        Assert.Equal("REFUNDED", returnDoc.RootElement.GetProperty("refund_status").GetString());

        var returnLineJson = JsonSerializer.Serialize(returnLineDto, ApiWireOptions);
        using var returnLineDoc = JsonDocument.Parse(returnLineJson);
        Assert.Equal(JsonValueKind.Number, returnLineDoc.RootElement.GetProperty("quantity_base").ValueKind);
        Assert.Equal("QUARANTINE", returnLineDoc.RootElement.GetProperty("disposition").GetString());

        // Integer enum values must be strictly rejected on deserialization.
        Assert.Throws<JsonException>(() =>
            JsonSerializer.Deserialize<CompleteSalesOrderRequest>(
                """{"cash_tendered_amount":100.00,"method":1}""",
                ApiWireOptions));
        Assert.Throws<JsonException>(() =>
            JsonSerializer.Deserialize<SalesReturnLineRequest>(
                $$"""{"invoice_line_id":"{{invoiceLineId}}","quantity_base":1.0,"disposition":1}""",
                ApiWireOptions));
        Assert.Throws<JsonException>(() =>
            JsonSerializer.Deserialize<CompleteSalesOrderResultDto>(
                completeResultJson.Replace("\"COMPLETED\"", "2", StringComparison.Ordinal),
                ApiWireOptions));
        Assert.Throws<JsonException>(() =>
            JsonSerializer.Deserialize<SalesReturnDto>(
                returnJson.Replace("\"POSTED\"", "2", StringComparison.Ordinal),
                ApiWireOptions));

        // Optional trailing IdempotencyKey and parameter defaults deserialize cleanly when omitted.
        var headerOnlyComplete = JsonSerializer.Deserialize<CompleteSalesOrderRequest>(
            """{"cash_tendered_amount":120.50}""",
            ApiWireOptions);
        Assert.NotNull(headerOnlyComplete);
        Assert.Equal(120.50m, headerOnlyComplete.CashTenderedAmount);
        Assert.Equal(PaymentMethod.CASH, headerOnlyComplete.Method);
        Assert.Null(headerOnlyComplete.Note);
        Assert.Null(headerOnlyComplete.IdempotencyKey);

        var headerOnlyReturn = JsonSerializer.Deserialize<CreateSalesReturnRequest>(
            $$"""{"invoice_id":"{{invoiceId}}","reason_code":"EXPIRED","lines":[{"invoice_line_id":"{{invoiceLineId}}","quantity_base":1.25,"disposition":"SCRAP"}]}""",
            ApiWireOptions);
        Assert.NotNull(headerOnlyReturn);
        Assert.Equal(invoiceId, headerOnlyReturn.InvoiceId);
        Assert.Equal("EXPIRED", headerOnlyReturn.ReasonCode);
        Assert.Null(headerOnlyReturn.ApprovedByEmployeeId);
        Assert.Equal(PaymentMethod.CASH, headerOnlyReturn.RefundMethod);
        Assert.True(headerOnlyReturn.IssueCashRefund);
        Assert.Null(headerOnlyReturn.IdempotencyKey);
        Assert.Equal(ReturnDisposition.SCRAP, Assert.Single(headerOnlyReturn.Lines).Disposition);
    }
}

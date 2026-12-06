using System.Text.RegularExpressions;

namespace PharmacyERP.UnitTests.Application.Integration;

/// <summary>
/// Anti-tautology serialization and cursor codec tests for AS-02 Stage 2 Canonical DTOs,
/// Sales Return Query DTOs, and <see cref="CanonicalOutboxCursor"/> using the live
/// <c>PharmacyERP.Api.DependencyInjection.ApiJsonSerializerOptions</c>.
/// </summary>
public sealed class Stage2CanonicalDtoSerializationTests
{
    private static readonly Regex UnpaddedBase64UrlRegex = new("^[A-Za-z0-9\\-_]+$", RegexOptions.Compiled);

    private static readonly string[] ForbiddenCanonicalFieldFragments =
    [
        "customer",
        "delivery",
        "reservation",
        "terminal",
        "email",
        "phone",
        "full_name",
        "sales_order_id",
        "idempotency_key"
    ];

    private static readonly JsonSerializerOptions LiveApiJsonOptions = GetLiveApiJsonSerializerOptions();

    // =========================================================================
    // 1. Canonical DTO Wire Serialization & Forbidden Field Guards
    // =========================================================================

    [Fact]
    public void CanonicalSaleDto_SerializesExactSnakeCase_NumericDecimals_StringEnums_AndNoForbiddenFields()
    {
        var organizationId = Guid.NewGuid();
        var invoiceId = Guid.NewGuid();
        var orderId = Guid.NewGuid();
        var branchId = Guid.NewGuid();
        var invoiceLineId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var enteredUomId = Guid.NewGuid();
        var issuedAt = new DateTimeOffset(2026, 12, 2, 10, 15, 30, TimeSpan.Zero);
        var updatedAt = new DateTimeOffset(2026, 12, 2, 10, 16, 0, TimeSpan.Zero);

        var dto = new CanonicalSaleDto(
            OrganizationId: organizationId,
            InvoiceId: invoiceId,
            OrderId: orderId,
            BranchId: branchId,
            InvoiceNo: "INV-2026-0001",
            Status: SalesInvoiceStatus.ISSUED,
            PaymentStatus: SalesPaymentStatus.PARTIALLY_REFUNDED,
            CurrencyCode: "EGP",
            Subtotal: 250.50m,
            DiscountTotal: 10.50m,
            TaxTotal: 33.60m,
            GrandTotal: 273.60m,
            PaidAmount: 273.60m,
            RefundedAmount: 50.00m,
            IssuedAt: issuedAt,
            UpdatedAt: updatedAt,
            Lines:
            [
                new CanonicalSaleLineDto(
                    InvoiceLineId: invoiceLineId,
                    ProductId: productId,
                    BaseUomCode: "TAB",
                    EnteredUomId: enteredUomId,
                    EnteredQty: 2.000000m,
                    ConversionSnapshot: 10.000000m,
                    QuantityBase: 20.000000m,
                    UnitPriceEntered: 125.2500m,
                    UnitPriceBase: 12.5250m,
                    DiscountAmount: 10.50m,
                    TaxRateSnapshot: 0.1400m,
                    TaxAmount: 33.60m,
                    NetAmount: 240.00m,
                    LineTotal: 273.60m,
                    UnitCostBaseSnapshot: 8.1250m)
            ]);

        var json = JsonSerializer.Serialize(dto, LiveApiJsonOptions);
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;

        var expectedRootKeys = new HashSet<string>(StringComparer.Ordinal)
        {
            "organization_id", "invoice_id", "order_id", "branch_id", "invoice_no",
            "status", "payment_status", "currency_code", "subtotal", "discount_total",
            "tax_total", "grand_total", "paid_amount", "refunded_amount", "issued_at",
            "updated_at", "lines", "schema", "version"
        };
        AssertExactObjectKeys(root, expectedRootKeys);
        AssertNoForbiddenKeys(root);

        Assert.Equal("canonical.Sale", root.GetProperty("schema").GetString());
        Assert.Equal("1.0", root.GetProperty("version").GetString());
        Assert.Equal(JsonValueKind.String, root.GetProperty("status").ValueKind);
        Assert.Equal("ISSUED", root.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.String, root.GetProperty("payment_status").ValueKind);
        Assert.Equal("PARTIALLY_REFUNDED", root.GetProperty("payment_status").GetString());

        AssertJsonDecimal(root, "subtotal", 250.50m);
        AssertJsonDecimal(root, "discount_total", 10.50m);
        AssertJsonDecimal(root, "tax_total", 33.60m);
        AssertJsonDecimal(root, "grand_total", 273.60m);
        AssertJsonDecimal(root, "paid_amount", 273.60m);
        AssertJsonDecimal(root, "refunded_amount", 50.00m);

        var line = Assert.Single(root.GetProperty("lines").EnumerateArray());
        var expectedLineKeys = new HashSet<string>(StringComparer.Ordinal)
        {
            "invoice_line_id", "product_id", "base_uom_code", "entered_uom_id",
            "entered_qty", "conversion_snapshot", "quantity_base", "unit_price_entered",
            "unit_price_base", "discount_amount", "tax_rate_snapshot", "tax_amount",
            "net_amount", "line_total", "unit_cost_base_snapshot"
        };
        AssertExactObjectKeys(line, expectedLineKeys);
        AssertNoForbiddenKeys(line);

        AssertJsonDecimal(line, "entered_qty", 2.000000m);
        AssertJsonDecimal(line, "conversion_snapshot", 10.000000m);
        AssertJsonDecimal(line, "quantity_base", 20.000000m);
        AssertJsonDecimal(line, "unit_price_entered", 125.2500m);
        AssertJsonDecimal(line, "unit_price_base", 12.5250m);
        AssertJsonDecimal(line, "tax_rate_snapshot", 0.1400m);
        AssertJsonDecimal(line, "unit_cost_base_snapshot", 8.1250m);

        var roundTripped = JsonSerializer.Deserialize<CanonicalSaleDto>(json, LiveApiJsonOptions);
        Assert.NotNull(roundTripped);
        Assert.Equal(dto.InvoiceId, roundTripped.InvoiceId);
        Assert.Equal(dto.Lines, roundTripped.Lines);
    }

    [Fact]
    public void CanonicalSalesOrderDto_SerializesExactSnakeCase_NumericDecimals_StringEnums_AndNoForbiddenFields()
    {
        var dto = new CanonicalSalesOrderDto(
            OrganizationId: Guid.NewGuid(),
            OrderId: Guid.NewGuid(),
            BranchId: Guid.NewGuid(),
            OrderNo: "ORD-2026-0042",
            Channel: OrderChannel.POS,
            OrderStatus: SalesOrderStatus.COMPLETED,
            CurrencyCode: "EGP",
            CreatedAt: new DateTimeOffset(2026, 12, 2, 9, 0, 0, TimeSpan.Zero),
            CompletedAt: new DateTimeOffset(2026, 12, 2, 9, 2, 15, TimeSpan.Zero),
            Lines:
            [
                new CanonicalSalesOrderLineDto(
                    OrderLineId: Guid.NewGuid(),
                    ProductId: Guid.NewGuid(),
                    BaseUomCode: "BOX",
                    ProductUomId: Guid.NewGuid(),
                    EnteredQty: 3m,
                    ConversionSnapshot: 1m,
                    QuantityBase: 3m,
                    UnitPriceSnapshot: 45.50m,
                    DiscountAmount: 2.50m,
                    TaxRateSnapshot: 0.14m,
                    TaxAmountSnapshot: 18.76m,
                    LineTotal: 152.76m)
            ]);

        var json = JsonSerializer.Serialize(dto, LiveApiJsonOptions);
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;

        var expectedRootKeys = new HashSet<string>(StringComparer.Ordinal)
        {
            "organization_id", "order_id", "branch_id", "order_no", "channel",
            "order_status", "currency_code", "created_at", "completed_at",
            "lines", "schema", "version"
        };
        AssertExactObjectKeys(root, expectedRootKeys);
        AssertNoForbiddenKeys(root);

        Assert.Equal("canonical.SalesOrder", root.GetProperty("schema").GetString());
        Assert.Equal("1.0", root.GetProperty("version").GetString());
        Assert.Equal(JsonValueKind.String, root.GetProperty("channel").ValueKind);
        Assert.Equal("POS", root.GetProperty("channel").GetString());
        Assert.Equal(JsonValueKind.String, root.GetProperty("order_status").ValueKind);
        Assert.Equal("COMPLETED", root.GetProperty("order_status").GetString());

        var line = Assert.Single(root.GetProperty("lines").EnumerateArray());
        var expectedLineKeys = new HashSet<string>(StringComparer.Ordinal)
        {
            "order_line_id", "product_id", "base_uom_code", "product_uom_id",
            "entered_qty", "conversion_snapshot", "quantity_base", "unit_price_snapshot",
            "discount_amount", "tax_rate_snapshot", "tax_amount_snapshot", "line_total"
        };
        AssertExactObjectKeys(line, expectedLineKeys);
        AssertNoForbiddenKeys(line);

        AssertJsonDecimal(line, "unit_price_snapshot", 45.50m);
        AssertJsonDecimal(line, "tax_amount_snapshot", 18.76m);
        AssertJsonDecimal(line, "line_total", 152.76m);

        var roundTripped = JsonSerializer.Deserialize<CanonicalSalesOrderDto>(json, LiveApiJsonOptions);
        Assert.NotNull(roundTripped);
        Assert.Equal(dto.OrderId, roundTripped.OrderId);
        Assert.Equal(dto.Lines, roundTripped.Lines);
    }

    [Fact]
    public void CanonicalSaleReturnDto_SerializesExactSnakeCase_NumericDecimals_StringEnums_AndNoForbiddenFields()
    {
        var dto = new CanonicalSaleReturnDto(
            OrganizationId: Guid.NewGuid(),
            ReturnId: Guid.NewGuid(),
            BranchId: Guid.NewGuid(),
            InvoiceId: Guid.NewGuid(),
            ReturnNo: "RET-2026-0007",
            Status: SalesReturnStatus.POSTED,
            ReasonCode: "CUSTOMER_RETURN",
            RefundAmount: 75.25m,
            RefundStatus: SalesRefundStatus.REFUNDED,
            ReceivedAt: new DateTimeOffset(2026, 12, 2, 11, 0, 0, TimeSpan.Zero),
            UpdatedAt: new DateTimeOffset(2026, 12, 2, 11, 5, 0, TimeSpan.Zero),
            Lines:
            [
                new CanonicalSaleReturnLineDto(
                    ReturnLineId: Guid.NewGuid(),
                    InvoiceLineId: Guid.NewGuid(),
                    ProductId: Guid.NewGuid(),
                    BatchId: Guid.NewGuid(),
                    DestinationLocationId: Guid.NewGuid(),
                    QuantityBase: 5.000000m,
                    RefundAmount: 75.25m,
                    Disposition: ReturnDisposition.RESTOCK)
            ]);

        var json = JsonSerializer.Serialize(dto, LiveApiJsonOptions);
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;

        var expectedRootKeys = new HashSet<string>(StringComparer.Ordinal)
        {
            "organization_id", "return_id", "branch_id", "invoice_id", "return_no",
            "status", "reason_code", "refund_amount", "refund_status", "received_at",
            "updated_at", "lines", "schema", "version"
        };
        AssertExactObjectKeys(root, expectedRootKeys);
        AssertNoForbiddenKeys(root);

        Assert.Equal("canonical.SaleReturn", root.GetProperty("schema").GetString());
        Assert.Equal("1.0", root.GetProperty("version").GetString());
        Assert.Equal(JsonValueKind.String, root.GetProperty("status").ValueKind);
        Assert.Equal("POSTED", root.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.String, root.GetProperty("refund_status").ValueKind);
        Assert.Equal("REFUNDED", root.GetProperty("refund_status").GetString());
        AssertJsonDecimal(root, "refund_amount", 75.25m);

        var line = Assert.Single(root.GetProperty("lines").EnumerateArray());
        var expectedLineKeys = new HashSet<string>(StringComparer.Ordinal)
        {
            "return_line_id", "invoice_line_id", "product_id", "batch_id",
            "destination_location_id", "quantity_base", "refund_amount", "disposition"
        };
        AssertExactObjectKeys(line, expectedLineKeys);
        AssertNoForbiddenKeys(line);

        Assert.Equal(JsonValueKind.String, line.GetProperty("disposition").ValueKind);
        Assert.Equal("RESTOCK", line.GetProperty("disposition").GetString());
        AssertJsonDecimal(line, "quantity_base", 5.000000m);
        AssertJsonDecimal(line, "refund_amount", 75.25m);

        var roundTripped = JsonSerializer.Deserialize<CanonicalSaleReturnDto>(json, LiveApiJsonOptions);
        Assert.NotNull(roundTripped);
        Assert.Equal(dto.ReturnId, roundTripped.ReturnId);
        Assert.Equal(dto.Lines, roundTripped.Lines);
    }

    // =========================================================================
    // 2. SalesReturnQueryDtos Serialization & Defaults
    // =========================================================================

    [Fact]
    public void SalesReturnQueryDtos_EnforcePaginationDefaults_AndSerializeExactSnakeCase()
    {
        var filter = new SalesReturnQueryFilter(null, null, null, null);
        Assert.Equal(1, filter.Page);
        Assert.Equal(25, filter.PageSize);

        var summaryDto = new SalesReturnSummaryDto(
            ReturnId: Guid.NewGuid(),
            BranchId: Guid.NewGuid(),
            InvoiceId: Guid.NewGuid(),
            InvoiceNo: "INV-100",
            ReturnNo: "RET-100",
            Status: SalesReturnStatus.POSTED,
            ReasonCode: "DAMAGED",
            RefundAmount: 42.50m,
            RefundStatus: SalesRefundStatus.NOT_REFUNDED,
            ReceivedByEmployeeId: Guid.NewGuid(),
            ApprovedByEmployeeId: Guid.NewGuid(),
            ReceivedAt: new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));

        var summaryJson = JsonSerializer.Serialize(summaryDto, LiveApiJsonOptions);
        using (var summaryDoc = JsonDocument.Parse(summaryJson))
        {
            var expectedSummaryKeys = new HashSet<string>(StringComparer.Ordinal)
            {
                "return_id", "branch_id", "invoice_id", "invoice_no", "return_no",
                "status", "reason_code", "refund_amount", "refund_status",
                "received_by_employee_id", "approved_by_employee_id", "received_at"
            };
            AssertExactObjectKeys(summaryDoc.RootElement, expectedSummaryKeys);
            Assert.Equal("POSTED", summaryDoc.RootElement.GetProperty("status").GetString());
            Assert.Equal("NOT_REFUNDED", summaryDoc.RootElement.GetProperty("refund_status").GetString());
            AssertJsonDecimal(summaryDoc.RootElement, "refund_amount", 42.50m);
        }

        var detailDto = new SalesReturnDetailDto(
            ReturnId: summaryDto.ReturnId,
            OrganizationId: Guid.NewGuid(),
            BranchId: summaryDto.BranchId,
            InvoiceId: summaryDto.InvoiceId,
            InvoiceNo: summaryDto.InvoiceNo,
            ReturnNo: summaryDto.ReturnNo,
            Status: SalesReturnStatus.POSTED,
            ReasonCode: "DAMAGED",
            ReceivedByEmployeeId: summaryDto.ReceivedByEmployeeId,
            ReceivedByEmployeeName: "Pharmacist Sara",
            ApprovedByEmployeeId: summaryDto.ApprovedByEmployeeId,
            ApprovedByEmployeeName: "Manager Omar",
            RefundAmount: 42.50m,
            RefundStatus: SalesRefundStatus.REFUNDED,
            IdempotencyKey: "ret-idem-001",
            ReceivedAt: summaryDto.ReceivedAt,
            Lines:
            [
                new SalesReturnLineDetailDto(
                    ReturnLineId: Guid.NewGuid(),
                    InvoiceLineId: Guid.NewGuid(),
                    ProductId: Guid.NewGuid(),
                    ProductSku: "SKU-001",
                    ProductName: "Amoxicillin 500mg",
                    BatchId: Guid.NewGuid(),
                    BatchNumber: "BATCH-A1",
                    DestinationLocationId: Guid.NewGuid(),
                    DestinationLocationCode: "QUAR-01",
                    QuantityBase: 4m,
                    RefundAmount: 42.50m,
                    Disposition: ReturnDisposition.QUARANTINE)
            ],
            StockMovements:
            [
                new SalesReturnStockMovementDto(
                    InventoryTxnId: Guid.NewGuid(),
                    TransactionNo: "ITX-2026-0099",
                    TransactionType: InventoryTransactionType.SALES_RETURN_IN,
                    Status: InventoryTransactionStatus.POSTED,
                    PostedAt: new DateTimeOffset(2026, 12, 2, 12, 1, 0, TimeSpan.Zero))
            ],
            Refunds:
            [
                new SalesReturnRefundSummaryDto(
                    RefundId: Guid.NewGuid(),
                    ProcessedByEmployeeId: Guid.NewGuid(),
                    ProcessedByEmployeeName: "Cashier Ali",
                    Amount: 42.50m,
                    Method: PaymentMethod.CASH,
                    RefundedAt: new DateTimeOffset(2026, 12, 2, 12, 2, 0, TimeSpan.Zero))
            ]);

        var detailJson = JsonSerializer.Serialize(detailDto, LiveApiJsonOptions);
        using var detailDoc = JsonDocument.Parse(detailJson);
        var detailRoot = detailDoc.RootElement;

        var expectedDetailKeys = new HashSet<string>(StringComparer.Ordinal)
        {
            "return_id", "organization_id", "branch_id", "invoice_id", "invoice_no",
            "return_no", "status", "reason_code", "received_by_employee_id",
            "received_by_employee_name", "approved_by_employee_id", "approved_by_employee_name",
            "refund_amount", "refund_status", "idempotency_key", "received_at",
            "lines", "stock_movements", "refunds"
        };
        AssertExactObjectKeys(detailRoot, expectedDetailKeys);

        var line = Assert.Single(detailRoot.GetProperty("lines").EnumerateArray());
        AssertExactObjectKeys(line, new HashSet<string>(StringComparer.Ordinal)
        {
            "return_line_id", "invoice_line_id", "product_id", "product_sku",
            "product_name", "batch_id", "batch_number", "destination_location_id",
            "destination_location_code", "quantity_base", "refund_amount", "disposition"
        });
        Assert.Equal("QUARANTINE", line.GetProperty("disposition").GetString());

        var movement = Assert.Single(detailRoot.GetProperty("stock_movements").EnumerateArray());
        AssertExactObjectKeys(movement, new HashSet<string>(StringComparer.Ordinal)
        {
            "inventory_txn_id", "transaction_no", "transaction_type", "status", "posted_at"
        });
        Assert.Equal("SALES_RETURN_IN", movement.GetProperty("transaction_type").GetString());
        Assert.Equal("POSTED", movement.GetProperty("status").GetString());

        var refund = Assert.Single(detailRoot.GetProperty("refunds").EnumerateArray());
        AssertExactObjectKeys(refund, new HashSet<string>(StringComparer.Ordinal)
        {
            "refund_id", "processed_by_employee_id", "processed_by_employee_name",
            "amount", "method", "refunded_at"
        });
        Assert.Equal("CASH", refund.GetProperty("method").GetString());
        AssertJsonDecimal(refund, "amount", 42.50m);

        var roundTrippedDetail = JsonSerializer.Deserialize<SalesReturnDetailDto>(detailJson, LiveApiJsonOptions);
        Assert.NotNull(roundTrippedDetail);
        Assert.Equal(detailDto.ReturnId, roundTrippedDetail.ReturnId);
        Assert.Equal(detailDto.Lines, roundTrippedDetail.Lines);
        Assert.Equal(detailDto.StockMovements, roundTrippedDetail.StockMovements);
        Assert.Equal(detailDto.Refunds, roundTrippedDetail.Refunds);
    }

    // =========================================================================
    // 3. Strict String-Only Enum Deserialization (Reject Integers)
    // =========================================================================

    [Fact]
    public void LiveApiJsonSerializerOptions_RejectsIntegerEnumValues_OnCanonicalAndReturnDtos()
    {
        var saleJsonWithIntEnum = $$"""
            {
              "organization_id": "{{Guid.NewGuid()}}",
              "invoice_id": "{{Guid.NewGuid()}}",
              "order_id": "{{Guid.NewGuid()}}",
              "branch_id": "{{Guid.NewGuid()}}",
              "invoice_no": "INV-1",
              "status": 1,
              "payment_status": "PAID",
              "currency_code": "EGP",
              "subtotal": 10,
              "discount_total": 0,
              "tax_total": 0,
              "grand_total": 10,
              "paid_amount": 10,
              "refunded_amount": 0,
              "issued_at": "2026-12-02T10:00:00Z",
              "updated_at": "2026-12-02T10:00:00Z",
              "lines": []
            }
            """;

        var orderJsonWithIntEnum = $$"""
            {
              "organization_id": "{{Guid.NewGuid()}}",
              "order_id": "{{Guid.NewGuid()}}",
              "branch_id": "{{Guid.NewGuid()}}",
              "order_no": "ORD-1",
              "channel": 1,
              "order_status": "COMPLETED",
              "currency_code": "EGP",
              "created_at": "2026-12-02T10:00:00Z",
              "completed_at": null,
              "lines": []
            }
            """;

        var returnJsonWithIntEnum = $$"""
            {
              "organization_id": "{{Guid.NewGuid()}}",
              "return_id": "{{Guid.NewGuid()}}",
              "branch_id": "{{Guid.NewGuid()}}",
              "invoice_id": "{{Guid.NewGuid()}}",
              "return_no": "RET-1",
              "status": 2,
              "reason_code": "DAMAGED",
              "refund_amount": 10,
              "refund_status": "REFUNDED",
              "received_at": "2026-12-02T10:00:00Z",
              "updated_at": "2026-12-02T10:00:00Z",
              "lines": []
            }
            """;

        var summaryJsonWithIntEnum = $$"""
            {
              "return_id": "{{Guid.NewGuid()}}",
              "branch_id": "{{Guid.NewGuid()}}",
              "invoice_id": "{{Guid.NewGuid()}}",
              "invoice_no": "INV-1",
              "return_no": "RET-1",
              "status": "POSTED",
              "reason_code": "DAMAGED",
              "refund_amount": 10,
              "refund_status": 3,
              "received_by_employee_id": "{{Guid.NewGuid()}}",
              "approved_by_employee_id": null,
              "received_at": "2026-12-02T10:00:00Z"
            }
            """;

        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<CanonicalSaleDto>(saleJsonWithIntEnum, LiveApiJsonOptions));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<CanonicalSalesOrderDto>(orderJsonWithIntEnum, LiveApiJsonOptions));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<CanonicalSaleReturnDto>(returnJsonWithIntEnum, LiveApiJsonOptions));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<SalesReturnSummaryDto>(summaryJsonWithIntEnum, LiveApiJsonOptions));
    }

    // =========================================================================
    // 4. CanonicalOutboxCursor — Round-Trip & Factory Invariants
    // =========================================================================

    [Fact]
    public void CanonicalOutboxCursor_KeysetTimestampAndId_NormalizesUtcAndRoundTrips()
    {
        var nonUtcTimestamp = new DateTimeOffset(2026, 12, 2, 14, 30, 45, 123, TimeSpan.FromHours(2));
        var primaryId = Guid.NewGuid();
        var cursor = CanonicalOutboxCursor.ForKeyset(nonUtcTimestamp, primaryId, highWaterEventSeq: 0);

        var encoded = cursor.Encode();
        Assert.Matches(UnpaddedBase64UrlRegex, encoded);
        Assert.True(encoded.Length <= CanonicalOutboxCursor.MaxCursorLength);

        var decodedOk = CanonicalOutboxCursor.TryDecode(encoded, out var decoded);
        Assert.True(decodedOk);
        Assert.NotNull(decoded);
        Assert.True(decoded.IsKeyset);
        Assert.False(decoded.IsSequence);
        Assert.Equal(CanonicalOutboxCursor.KeysetMode, decoded.Mode);
        Assert.Equal(nonUtcTimestamp.ToUniversalTime(), decoded.Timestamp);
        Assert.Equal(TimeSpan.Zero, decoded.Timestamp!.Value.Offset);
        Assert.Equal(primaryId, decoded.PrimaryId);
        Assert.Null(decoded.SecondaryId);
        Assert.Equal(0L, decoded.HighWaterEventSeq);
        Assert.Null(decoded.EventSequence);
        Assert.Equal(cursor, decoded);
    }

    [Fact]
    public void CanonicalOutboxCursor_CompositeInventoryKeyset_WithoutTimestamp_RoundTrips()
    {
        var productId = Guid.NewGuid();
        var locationId = Guid.NewGuid();
        var cursor = CanonicalOutboxCursor.ForKeyset(
            timestamp: null,
            primaryId: productId,
            highWaterEventSeq: 42_000,
            secondaryId: locationId);

        var encoded = cursor.Encode();
        Assert.Matches(UnpaddedBase64UrlRegex, encoded);
        Assert.True(encoded.Length <= CanonicalOutboxCursor.MaxCursorLength);

        var decodedOk = CanonicalOutboxCursor.TryDecode(encoded, out var decoded);
        Assert.True(decodedOk);
        Assert.NotNull(decoded);
        Assert.True(decoded.IsKeyset);
        Assert.Null(decoded.Timestamp);
        Assert.Equal(productId, decoded.PrimaryId);
        Assert.Equal(locationId, decoded.SecondaryId);
        Assert.Equal(42_000L, decoded.HighWaterEventSeq);
        Assert.Null(decoded.EventSequence);
        Assert.Equal(cursor, decoded);
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(1L)]
    [InlineData(9876543210L)]
    [InlineData(long.MaxValue)]
    public void CanonicalOutboxCursor_SequenceMode_RoundTrips(long sequence)
    {
        var cursor = CanonicalOutboxCursor.ForSequence(sequence);

        var encoded = cursor.Encode();
        Assert.Matches(UnpaddedBase64UrlRegex, encoded);
        Assert.True(encoded.Length <= CanonicalOutboxCursor.MaxCursorLength);

        var decodedOk = CanonicalOutboxCursor.TryDecode(encoded, out var decoded);
        Assert.True(decodedOk);
        Assert.NotNull(decoded);
        Assert.True(decoded.IsSequence);
        Assert.False(decoded.IsKeyset);
        Assert.Equal(CanonicalOutboxCursor.SequenceMode, decoded.Mode);
        Assert.Equal(sequence, decoded.EventSequence);
        Assert.Null(decoded.Timestamp);
        Assert.Null(decoded.PrimaryId);
        Assert.Null(decoded.SecondaryId);
        Assert.Null(decoded.HighWaterEventSeq);
        Assert.Equal(cursor, decoded);
    }

    [Fact]
    public void CanonicalOutboxCursor_FactoryMethods_RejectInvalidArguments()
    {
        var validId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;

        Assert.Throws<ArgumentException>(() => CanonicalOutboxCursor.ForKeyset(now, Guid.Empty, 0));
        Assert.Throws<ArgumentException>(() => CanonicalOutboxCursor.ForKeyset(now, validId, 0, Guid.Empty));
        Assert.Throws<ArgumentException>(() => CanonicalOutboxCursor.ForKeyset(null, validId, 0, null));
        Assert.Throws<ArgumentOutOfRangeException>(() => CanonicalOutboxCursor.ForKeyset(now, validId, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => CanonicalOutboxCursor.ForSequence(-1));
    }

    // =========================================================================
    // 5. CanonicalOutboxCursor — Exhaustive Negative TryDecode Matrix
    // =========================================================================

    [Theory]
    [MemberData(nameof(GetInvalidCursorTokens))]
    public void CanonicalOutboxCursor_TryDecode_RejectsMalformedAndTamperedTokens(string? invalidToken)
    {
        var ok = CanonicalOutboxCursor.TryDecode(invalidToken, out var decoded);

        Assert.False(ok);
        Assert.Null(decoded);
    }

    public static TheoryData<string?> GetInvalidCursorTokens()
    {
        var data = new TheoryData<string?>
        {
            null,
            string.Empty,
            "   ",
            "\t\r\n",
            new string('A', CanonicalOutboxCursor.MaxCursorLength + 1),
            // Invalid length mod 4 == 1
            "A",
            "ABCDE",
            // Standard Base64 '+' / '/' / '=' padding and non-Base64Url characters
            "eyJtIjoic2VxIiwic2VxIjowfQ==",
            "abc+defg",
            "abc/defg",
            "abc defg",
            "abc$defg",
            // Valid Base64Url encoding of non-JSON / non-object JSON
            EncodeRaw("not-json"),
            EncodeRaw("[]"),
            EncodeRaw("\"hello\""),
            EncodeRaw("123"),
            EncodeRaw("true"),
            EncodeRaw("null"),
            EncodeRaw("{\"m\":\"seq\",\"seq\":1"),
            // Duplicate JSON keys
            EncodeRaw("{\"m\":\"seq\",\"m\":\"seq\",\"seq\":1}"),
            EncodeRaw("{\"m\":\"seq\",\"seq\":1,\"seq\":2}"),
            EncodeRaw("{\"m\":\"ks\",\"ts\":\"2026-12-02T10:00:00Z\",\"ts\":\"2026-12-02T10:00:00Z\",\"id\":\"11111111-1111-1111-1111-111111111111\",\"hw\":0}"),
            // Unknown JSON keys
            EncodeRaw("{\"m\":\"seq\",\"seq\":1,\"v\":1}"),
            EncodeRaw("{\"m\":\"ks\",\"ts\":\"2026-12-02T10:00:00Z\",\"id\":\"11111111-1111-1111-1111-111111111111\",\"hw\":0,\"extra\":1}"),
            // Wrong JSON value types
            EncodeRaw("{\"m\":1,\"seq\":1}"),
            EncodeRaw("{\"m\":\"seq\",\"seq\":\"1\"}"),
            EncodeRaw("{\"m\":\"seq\",\"seq\":1.5}"),
            EncodeRaw("{\"m\":\"seq\",\"seq\":true}"),
            EncodeRaw("{\"m\":\"ks\",\"ts\":123,\"id\":\"11111111-1111-1111-1111-111111111111\",\"hw\":0}"),
            EncodeRaw("{\"m\":\"ks\",\"ts\":\"2026-12-02T10:00:00Z\",\"id\":123,\"hw\":0}"),
            EncodeRaw("{\"m\":\"ks\",\"id\":\"11111111-1111-1111-1111-111111111111\",\"id2\":false,\"hw\":0}"),
            EncodeRaw("{\"m\":\"ks\",\"ts\":\"2026-12-02T10:00:00Z\",\"id\":\"11111111-1111-1111-1111-111111111111\",\"hw\":\"0\"}"),
            // Negative sequence / high-water
            EncodeRaw("{\"m\":\"seq\",\"seq\":-1}"),
            EncodeRaw("{\"m\":\"ks\",\"ts\":\"2026-12-02T10:00:00Z\",\"id\":\"11111111-1111-1111-1111-111111111111\",\"hw\":-1}"),
            // Guid.Empty & invalid Guids
            EncodeRaw("{\"m\":\"ks\",\"ts\":\"2026-12-02T10:00:00Z\",\"id\":\"00000000-0000-0000-0000-000000000000\",\"hw\":0}"),
            EncodeRaw("{\"m\":\"ks\",\"id\":\"11111111-1111-1111-1111-111111111111\",\"id2\":\"00000000-0000-0000-0000-000000000000\",\"hw\":0}"),
            EncodeRaw("{\"m\":\"ks\",\"ts\":\"2026-12-02T10:00:00Z\",\"id\":\"not-a-guid\",\"hw\":0}"),
            // Unparseable or naive timestamps
            EncodeRaw("{\"m\":\"ks\",\"ts\":\"\",\"id\":\"11111111-1111-1111-1111-111111111111\",\"hw\":0}"),
            EncodeRaw("{\"m\":\"ks\",\"ts\":\"not-a-timestamp\",\"id\":\"11111111-1111-1111-1111-111111111111\",\"hw\":0}"),
            EncodeRaw("{\"m\":\"ks\",\"ts\":\"2026-12-02\",\"id\":\"11111111-1111-1111-1111-111111111111\",\"hw\":0}"),
            EncodeRaw("{\"m\":\"ks\",\"ts\":\"2026-12-02T12:00:00\",\"id\":\"11111111-1111-1111-1111-111111111111\",\"hw\":0}"),
            // Missing required fields / neither ts nor id2
            EncodeRaw("{\"seq\":1}"),
            EncodeRaw("{\"m\":\"seq\"}"),
            EncodeRaw("{\"m\":\"ks\",\"id\":\"11111111-1111-1111-1111-111111111111\",\"hw\":0}"),
            EncodeRaw("{\"m\":\"ks\",\"ts\":null,\"id\":\"11111111-1111-1111-1111-111111111111\",\"id2\":null,\"hw\":0}"),
            EncodeRaw("{\"m\":\"ks\",\"ts\":\"2026-12-02T10:00:00Z\",\"hw\":0}"),
            EncodeRaw("{\"m\":\"ks\",\"ts\":\"2026-12-02T10:00:00Z\",\"id\":\"11111111-1111-1111-1111-111111111111\"}"),
            // Unknown / wrong-case mode
            EncodeRaw("{\"m\":\"unknown\",\"seq\":1}"),
            EncodeRaw("{\"m\":\"SEQ\",\"seq\":1}"),
            EncodeRaw("{\"m\":\"\",\"seq\":1}"),
            // Cross-mode field mixing
            EncodeRaw("{\"m\":\"ks\",\"ts\":\"2026-12-02T10:00:00Z\",\"id\":\"11111111-1111-1111-1111-111111111111\",\"hw\":0,\"seq\":1}"),
            EncodeRaw("{\"m\":\"seq\",\"seq\":1,\"hw\":0}"),
            EncodeRaw("{\"m\":\"seq\",\"seq\":1,\"id\":\"11111111-1111-1111-1111-111111111111\"}"),
            EncodeRaw("{\"m\":\"seq\",\"seq\":1,\"id2\":\"22222222-2222-2222-2222-222222222222\"}"),
            EncodeRaw("{\"m\":\"seq\",\"seq\":1,\"ts\":\"2026-12-02T10:00:00Z\"}"),
            // Non-canonical Base64Url trailing bits (flipping unused padding bit on a valid 2-mod-4 or 3-mod-4 token)
            CreateNonCanonicalTrailingBitsCursor()
        };

        return data;
    }

    // =========================================================================
    // Helpers
    // =========================================================================

    private static JsonSerializerOptions GetLiveApiJsonSerializerOptions()
    {
        var field = typeof(PharmacyERP.Api.DependencyInjection).GetField(
            "ApiJsonSerializerOptions",
            BindingFlags.Static | BindingFlags.NonPublic);
        Assert.NotNull(field);

        var options = field.GetValue(null) as JsonSerializerOptions;
        Assert.NotNull(options);
        Assert.Equal(JsonNamingPolicy.SnakeCaseLower, options.PropertyNamingPolicy);
        return options;
    }

    private static void AssertExactObjectKeys(JsonElement element, IReadOnlySet<string> expectedKeys)
    {
        Assert.Equal(JsonValueKind.Object, element.ValueKind);
        var actualKeys = element.EnumerateObject().Select(property => property.Name).ToHashSet(StringComparer.Ordinal);
        Assert.Equal(expectedKeys, actualKeys);
    }

    private static void AssertNoForbiddenKeys(JsonElement element)
    {
        foreach (var property in element.EnumerateObject())
        {
            foreach (var forbiddenFragment in ForbiddenCanonicalFieldFragments)
            {
                Assert.DoesNotContain(forbiddenFragment, property.Name, StringComparison.OrdinalIgnoreCase);
            }

            Assert.DoesNotContain("employee", property.Name, StringComparison.OrdinalIgnoreCase);
        }
    }

    private static void AssertJsonDecimal(JsonElement element, string propertyName, decimal expectedValue)
    {
        var property = element.GetProperty(propertyName);
        Assert.Equal(JsonValueKind.Number, property.ValueKind);
        Assert.Equal(expectedValue, property.GetDecimal());
    }

    private static string EncodeRaw(string json)
        => Convert.ToBase64String(Encoding.UTF8.GetBytes(json))
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');

    private static string CreateNonCanonicalTrailingBitsCursor()
    {
        // {"m":"seq","seq":1} is 19 bytes (19 % 3 == 1 => Base64Url length 26, remainder 2 mod 4, 4 unused trailing bits).
        var valid = CanonicalOutboxCursor.ForSequence(1).Encode();
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_";
        var lastChar = valid[^1];
        var index = alphabet.IndexOf(lastChar);
        // Flip the lowest bit (unused in 2-mod-4 Base64Url encoding) so decoding yields identical bytes but non-canonical text.
        var tamperedLastChar = alphabet[index ^ 1];
        return string.Concat(valid.AsSpan(0, valid.Length - 1), tamperedLastChar.ToString());
    }
}

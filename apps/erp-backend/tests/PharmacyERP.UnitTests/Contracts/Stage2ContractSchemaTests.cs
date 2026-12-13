using Microsoft.AspNetCore.Mvc;
using PharmacyERP.Application.Features.Identity.DTOs;

namespace PharmacyERP.UnitTests.Contracts;

/// <summary>
/// AS-08 wire-schema guards for sales, canonical feeds, sync DTOs, and API error envelopes.
/// All JSON assertions use the live API serializer options.
/// </summary>
public sealed class Stage2ContractSchemaTests
{
    private static readonly JsonSerializerOptions ApiJson = GetApiJsonOptions();

    [Fact]
    public void ApiSerializerOptions_AreTheLiveStrictSnakeCaseOptions()
    {
        Assert.Equal(JsonNamingPolicy.SnakeCaseLower, ApiJson.PropertyNamingPolicy);
        Assert.Contains(ApiJson.Converters, converter =>
            converter is System.Text.Json.Serialization.JsonStringEnumConverter);

        var property = Assert.IsType<JsonElement>(JsonSerializer.SerializeToElement(
            new { AmountValue = 12.50m, OrderStatus = SalesOrderStatus.DRAFT }, ApiJson));
        Assert.Equal(JsonValueKind.Number, property.GetProperty("amount_value").ValueKind);
        Assert.Equal("DRAFT", property.GetProperty("order_status").GetString());
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<SalesOrderStatus>("1", ApiJson));
    }

    [Theory]
    [InlineData(typeof(OrderChannel), OrderChannel.POS)]
    [InlineData(typeof(SalesOrderStatus), SalesOrderStatus.DRAFT)]
    [InlineData(typeof(SalesInvoiceStatus), SalesInvoiceStatus.ISSUED)]
    [InlineData(typeof(SalesPaymentStatus), SalesPaymentStatus.PAID)]
    [InlineData(typeof(PaymentMethod), PaymentMethod.CASH)]
    [InlineData(typeof(SalesReturnStatus), SalesReturnStatus.POSTED)]
    [InlineData(typeof(SalesRefundStatus), SalesRefundStatus.REFUNDED)]
    [InlineData(typeof(ReturnDisposition), ReturnDisposition.RESTOCK)]
    [InlineData(typeof(SyncOperationType), SyncOperationType.COMPLETE_SALES_ORDER)]
    [InlineData(typeof(SyncProcessingStatus), SyncProcessingStatus.RECEIVED)]
    [InlineData(typeof(SyncResultCode), SyncResultCode.APPLIED)]
    [InlineData(typeof(SyncDeliveryOutcome), SyncDeliveryOutcome.APPLIED)]
    [InlineData(typeof(ErrorCode), ErrorCode.VALIDATION_ERROR)]
    public void ContractEnums_SerializeAsExactStrings_AndRejectIntegerInput(Type enumType, object enumValue)
    {
        Assert.True(enumType.IsEnum);
        var expected = Enum.GetName(enumType, enumValue);
        Assert.NotNull(expected);

        var json = JsonSerializer.Serialize(enumValue, enumType, ApiJson);
        Assert.Equal(JsonSerializer.Serialize(expected), json);
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize("1", enumType, ApiJson));
    }

    [Fact]
    public void CanonicalSalesDtoSchemas_KeepSnakeCaseNumbersSchemasAndExcludePrivateFields()
    {
        var now = new DateTimeOffset(2026, 12, 4, 8, 30, 0, TimeSpan.Zero);
        var sale = new CanonicalSaleDto(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "INV-08",
            SalesInvoiceStatus.ISSUED, SalesPaymentStatus.PAID, "EGP", 120.25m, 0m, 16.84m,
            137.09m, 137.09m, 0m, now, now,
            [new CanonicalSaleLineDto(Guid.NewGuid(), Guid.NewGuid(), "TAB", Guid.NewGuid(), 2m, 10m,
                20m, 6.0125m, 0.6013m, 0m, 0.14m, 16.84m, 120.25m, 137.09m, 0.3m)]);
        using var saleDoc = JsonDocument.Parse(JsonSerializer.Serialize(sale, ApiJson));
        var saleRoot = saleDoc.RootElement;
        Assert.Equal("canonical.Sale", saleRoot.GetProperty("schema").GetString());
        Assert.Equal("1.0", saleRoot.GetProperty("version").GetString());
        AssertExactKeys(saleRoot, "organization_id", "invoice_id", "order_id", "branch_id", "invoice_no",
            "status", "payment_status", "currency_code", "subtotal", "discount_total", "tax_total",
            "grand_total", "paid_amount", "refunded_amount", "issued_at", "updated_at", "lines", "schema", "version");
        Assert.Equal(JsonValueKind.Number, saleRoot.GetProperty("grand_total").ValueKind);
        Assert.Equal("ISSUED", saleRoot.GetProperty("status").GetString());
        var canonicalSaleLine = Assert.Single(saleRoot.GetProperty("lines").EnumerateArray());
        AssertExactKeys(canonicalSaleLine, "invoice_line_id", "product_id", "base_uom_code", "entered_uom_id",
            "entered_qty", "conversion_snapshot", "quantity_base", "unit_price_entered", "unit_price_base",
            "discount_amount", "tax_rate_snapshot", "tax_amount", "net_amount", "line_total", "unit_cost_base_snapshot");
        AssertJsonNumber(canonicalSaleLine, "unit_price_entered", 6.0125m);
        AssertJsonNumber(canonicalSaleLine, "unit_price_base", 0.6013m);
        AssertJsonNumber(canonicalSaleLine, "unit_cost_base_snapshot", 0.3m);
        AssertNoForbiddenSalesFields(saleRoot);

        var order = new CanonicalSalesOrderDto(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "ORD-08", OrderChannel.POS,
            SalesOrderStatus.DRAFT, "EGP", now, null,
            [new CanonicalSalesOrderLineDto(Guid.NewGuid(), Guid.NewGuid(), "TAB", Guid.NewGuid(), 1m,
                10m, 10m, 10m, 0m, 0.14m, 1.4m, 11.4m)]);
        using var orderDoc = JsonDocument.Parse(JsonSerializer.Serialize(order, ApiJson));
        Assert.Equal("canonical.SalesOrder", orderDoc.RootElement.GetProperty("schema").GetString());
        Assert.Equal("1.0", orderDoc.RootElement.GetProperty("version").GetString());
        AssertExactKeys(orderDoc.RootElement, "organization_id", "order_id", "branch_id", "order_no", "channel",
            "order_status", "currency_code", "created_at", "completed_at", "lines", "schema", "version");
        Assert.Equal("POS", orderDoc.RootElement.GetProperty("channel").GetString());
        Assert.Equal("DRAFT", orderDoc.RootElement.GetProperty("order_status").GetString());
        var canonicalOrderLine = Assert.Single(orderDoc.RootElement.GetProperty("lines").EnumerateArray());
        AssertExactKeys(canonicalOrderLine, "order_line_id", "product_id", "base_uom_code", "product_uom_id", "entered_qty",
            "conversion_snapshot", "quantity_base", "unit_price_snapshot", "discount_amount", "tax_rate_snapshot",
            "tax_amount_snapshot", "line_total");
        AssertJsonNumber(canonicalOrderLine, "unit_price_snapshot", 10m);
        AssertJsonNumber(canonicalOrderLine, "line_total", 11.4m);
        AssertNoForbiddenSalesFields(orderDoc.RootElement);

        var returned = new CanonicalSaleReturnDto(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "RET-08",
            SalesReturnStatus.POSTED, "DAMAGED", 25m, SalesRefundStatus.REFUNDED, now, now,
            [new CanonicalSaleReturnLineDto(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
                Guid.NewGuid(), 1m, 25m, ReturnDisposition.RESTOCK)]);
        using var returnDoc = JsonDocument.Parse(JsonSerializer.Serialize(returned, ApiJson));
        Assert.Equal("canonical.SaleReturn", returnDoc.RootElement.GetProperty("schema").GetString());
        Assert.Equal("1.0", returnDoc.RootElement.GetProperty("version").GetString());
        AssertExactKeys(returnDoc.RootElement, "organization_id", "return_id", "branch_id", "invoice_id", "return_no",
            "status", "reason_code", "refund_amount", "refund_status", "received_at", "updated_at", "lines", "schema", "version");
        Assert.Equal(JsonValueKind.Number, returnDoc.RootElement.GetProperty("refund_amount").ValueKind);
        var canonicalReturnLine = Assert.Single(returnDoc.RootElement.GetProperty("lines").EnumerateArray());
        AssertExactKeys(canonicalReturnLine, "return_line_id", "invoice_line_id", "product_id", "batch_id",
            "destination_location_id", "quantity_base", "refund_amount", "disposition");
        AssertJsonNumber(canonicalReturnLine, "quantity_base", 1m);
        AssertJsonNumber(canonicalReturnLine, "refund_amount", 25m);
        AssertNoForbiddenSalesFields(returnDoc.RootElement);
    }

    [Fact]
    public void SalesRequestAndResponseDtos_UseSnakeCase_NumericDecimals_AndRestrictClientControlledFields()
    {
        var now = new DateTimeOffset(2026, 12, 4, 8, 30, 0, TimeSpan.Zero);
        var organizationId = Guid.NewGuid();
        var branchId = Guid.NewGuid();
        var employeeId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var uomId = Guid.NewGuid();
        var lineId = Guid.NewGuid();
        var invoiceId = Guid.NewGuid();
        var orderId = Guid.NewGuid();
        var returnId = Guid.NewGuid();
        var invoiceLineId = Guid.NewGuid();
        var idempotencyKey = "key-08";

        var createOrder = new CreateSalesOrderRequest(branchId, [new SalesOrderLineRequest(productId, uomId, 2m)], idempotencyKey);
        using var createOrderDoc = JsonDocument.Parse(JsonSerializer.Serialize(createOrder, ApiJson));
        AssertExactKeys(createOrderDoc.RootElement, "branch_id", "lines", "idempotency_key");
        AssertExactKeys(createOrderDoc.RootElement.GetProperty("lines")[0], "product_id", "product_uom_id", "entered_qty");
        AssertJsonNumber(createOrderDoc.RootElement.GetProperty("lines")[0], "entered_qty", 2m);
        AssertNoRequestPricingFields(createOrderDoc.RootElement);

        var replaceLines = new ReplaceSalesOrderLinesRequest([new SalesOrderLineRequest(productId, uomId, 3m)], idempotencyKey);
        using var replaceDoc = JsonDocument.Parse(JsonSerializer.Serialize(replaceLines, ApiJson));
        AssertExactKeys(replaceDoc.RootElement, "lines", "idempotency_key");
        AssertNoRequestPricingFields(replaceDoc.RootElement);

        var cancel = new CancelSalesOrderRequest("customer request", idempotencyKey);
        using var cancelDoc = JsonDocument.Parse(JsonSerializer.Serialize(cancel, ApiJson));
        AssertExactKeys(cancelDoc.RootElement, "reason", "idempotency_key");

        var completeRequest = new CompleteSalesOrderRequest(150m, PaymentMethod.CASH, "cash", idempotencyKey);
        using var completeRequestDoc = JsonDocument.Parse(JsonSerializer.Serialize(completeRequest, ApiJson));
        AssertExactKeys(completeRequestDoc.RootElement, "cash_tendered_amount", "method", "note", "idempotency_key");
        AssertJsonNumber(completeRequestDoc.RootElement, "cash_tendered_amount", 150m);
        Assert.DoesNotContain("grand_total", completeRequestDoc.RootElement.EnumerateObject().Select(property => property.Name));
        Assert.DoesNotContain("change_amount", completeRequestDoc.RootElement.EnumerateObject().Select(property => property.Name));

        var order = new SalesOrderDto(orderId, organizationId, branchId, employeeId, "Alex", "ORD-08", OrderChannel.POS,
            SalesOrderStatus.DRAFT, "EGP", 100m, 0m, 14m, 114m, idempotencyKey, now, null,
            [new SalesOrderLineDto(lineId, productId, "SKU-8", "Product", uomId, "TAB", 2m, 10m, 20m,
                50m, 0m, 0.14m, 14m, 114m)]);
        using var orderDoc = JsonDocument.Parse(JsonSerializer.Serialize(order, ApiJson));
        AssertExactKeys(orderDoc.RootElement, "sales_order_id", "organization_id", "branch_id", "created_by_employee_id",
            "created_by_employee_name", "order_no", "channel", "order_status", "currency_code", "estimated_subtotal",
            "estimated_discount_total", "estimated_tax_total", "estimated_grand_total", "idempotency_key", "created_at",
            "completed_at", "lines");
        AssertJsonNumber(orderDoc.RootElement, "estimated_grand_total", 114m);
        Assert.Equal("DRAFT", orderDoc.RootElement.GetProperty("order_status").GetString());
        AssertJsonNumber(orderDoc.RootElement.GetProperty("lines")[0], "unit_price_snapshot", 50m);

        var payment = new SalesPaymentDto(Guid.NewGuid(), organizationId, branchId, invoiceId, employeeId,
            114m, 150m, 36m, PaymentMethod.CASH, idempotencyKey, now, "cash");
        var completed = new CompleteSalesOrderResultDto(orderId, "ORD-08", SalesOrderStatus.COMPLETED, now,
            invoiceId, "INV-08", SalesInvoiceStatus.ISSUED, SalesPaymentStatus.PAID, "EGP", 100m, 0m,
            14m, 114m, 114m, 0m, now, payment, Guid.NewGuid(), "TXN-08",
            [new CompletedSaleLineDto(lineId, Guid.NewGuid(), productId, uomId, 2m, 10m, 20m, 50m,
                0m, 0.14m, 14m, 100m, 114m, 4m)]);
        using var completeDoc = JsonDocument.Parse(JsonSerializer.Serialize(completed, ApiJson));
        AssertExactKeys(completeDoc.RootElement, "sales_order_id", "order_no", "order_status", "completed_at", "invoice_id",
            "invoice_no", "invoice_status", "payment_status", "currency_code", "subtotal", "discount_total", "tax_total",
            "grand_total", "paid_amount", "refunded_amount", "issued_at", "payment", "inventory_txn_id", "inventory_txn_no", "lines");
        AssertJsonNumber(completeDoc.RootElement, "grand_total", 114m);
        AssertJsonNumber(completeDoc.RootElement.GetProperty("payment"), "cash_tendered_amount", 150m);
        Assert.Equal("CASH", completeDoc.RootElement.GetProperty("payment").GetProperty("method").GetString());

        var invoice = new SalesInvoiceDto(invoiceId, organizationId, branchId, orderId, "INV-08", SalesInvoiceStatus.ISSUED,
            "EGP", 100m, 0m, 14m, 114m, 114m, 0m, SalesPaymentStatus.PAID, now,
            [new SalesInvoiceLineDto(lineId, Guid.NewGuid(), productId, "SKU-8", "Product", uomId, "TAB", 2m,
                10m, 20m, 50m, 0m, 0.14m, 14m, 100m, 114m, 4m)],
            [new SalesInvoicePaymentSummaryDto(Guid.NewGuid(), employeeId, "Alex", 114m, 150m, 36m, PaymentMethod.CASH, now, "cash")],
            [new SalesInvoiceRefundSummaryDto(Guid.NewGuid(), returnId, employeeId, "Alex", 10m, PaymentMethod.CASH, now)]);
        using var invoiceDoc = JsonDocument.Parse(JsonSerializer.Serialize(invoice, ApiJson));
        AssertExactKeys(invoiceDoc.RootElement, "invoice_id", "organization_id", "branch_id", "sales_order_id", "invoice_no",
            "status", "currency_code", "subtotal", "discount_total", "tax_total", "grand_total", "paid_amount", "refunded_amount",
            "payment_status", "issued_at", "lines", "payments", "refunds");
        AssertJsonNumber(invoiceDoc.RootElement, "grand_total", 114m);
        AssertJsonNumber(invoiceDoc.RootElement.GetProperty("lines")[0], "unit_cost_snapshot", 4m);

        var returnRequest = new CreateSalesReturnRequest(invoiceId, "DAMAGED",
            [new SalesReturnLineRequest(invoiceLineId, 1m, ReturnDisposition.QUARANTINE)], employeeId,
            PaymentMethod.CASH, true, idempotencyKey);
        using var returnRequestDoc = JsonDocument.Parse(JsonSerializer.Serialize(returnRequest, ApiJson));
        AssertExactKeys(returnRequestDoc.RootElement, "invoice_id", "reason_code", "lines", "approved_by_employee_id",
            "refund_method", "issue_cash_refund", "idempotency_key");
        AssertExactKeys(returnRequestDoc.RootElement.GetProperty("lines")[0], "invoice_line_id", "quantity_base", "disposition", "entered_uom_id", "entered_qty");
        AssertJsonNumber(returnRequestDoc.RootElement.GetProperty("lines")[0], "quantity_base", 1m);
        foreach (var forbidden in new[] { "batch_id", "destination_location_id", "refund_amount", "refund_id" })
        {
            Assert.DoesNotContain(forbidden, returnRequestDoc.RootElement.GetProperty("lines")[0].EnumerateObject().Select(property => property.Name));
        }

        var refund = new SalesRefundDto(Guid.NewGuid(), returnId, invoiceId, branchId, employeeId, 10m,
            PaymentMethod.CASH, idempotencyKey, now);
        var returned = new SalesReturnDto(returnId, organizationId, branchId, invoiceId, "RET-08", SalesReturnStatus.POSTED,
            "DAMAGED", employeeId, null, 10m, SalesRefundStatus.REFUNDED, idempotencyKey, now, null, null, refund,
            [new SalesReturnLineDto(Guid.NewGuid(), invoiceLineId, productId, Guid.NewGuid(), Guid.NewGuid(), 1m, 10m,
                ReturnDisposition.QUARANTINE)]);
        using var returnDoc = JsonDocument.Parse(JsonSerializer.Serialize(returned, ApiJson));
        AssertExactKeys(returnDoc.RootElement, "return_id", "organization_id", "branch_id", "invoice_id", "return_no", "status",
            "reason_code", "received_by_employee_id", "approved_by_employee_id", "refund_amount", "refund_status", "idempotency_key",
            "received_at", "return_stock_txn_id", "scrap_out_txn_id", "refund", "lines");
        AssertJsonNumber(returnDoc.RootElement, "refund_amount", 10m);
        AssertJsonNumber(returnDoc.RootElement.GetProperty("lines")[0], "quantity_base", 1m);

        var detail = new SalesReturnDetailDto(returnId, organizationId, branchId, invoiceId, "INV-08", "RET-08",
            SalesReturnStatus.POSTED, "DAMAGED", employeeId, "Alex", null, null, 10m, SalesRefundStatus.REFUNDED,
            idempotencyKey, now,
            [new SalesReturnLineDetailDto(Guid.NewGuid(), invoiceLineId, productId, "SKU-8", "Product", Guid.NewGuid(),
                "BATCH-8", Guid.NewGuid(), "Q-1", 1m, 10m, ReturnDisposition.QUARANTINE)],
            [new SalesReturnStockMovementDto(Guid.NewGuid(), "TXN-8", InventoryTransactionType.SALES_RETURN_IN,
                InventoryTransactionStatus.POSTED, now)],
            [new SalesReturnRefundSummaryDto(Guid.NewGuid(), employeeId, "Alex", 10m, PaymentMethod.CASH, now)]);
        using var detailDoc = JsonDocument.Parse(JsonSerializer.Serialize(detail, ApiJson));
        AssertExactKeys(detailDoc.RootElement, "return_id", "organization_id", "branch_id", "invoice_id", "invoice_no", "return_no",
            "status", "reason_code", "received_by_employee_id", "received_by_employee_name", "approved_by_employee_id",
            "approved_by_employee_name", "refund_amount", "refund_status", "idempotency_key", "received_at", "lines",
            "stock_movements", "refunds");
        AssertJsonNumber(detailDoc.RootElement, "refund_amount", 10m);
        AssertJsonNumber(detailDoc.RootElement.GetProperty("lines")[0], "quantity_base", 1m);
        Assert.Equal("SALES_RETURN_IN", detailDoc.RootElement.GetProperty("stock_movements")[0].GetProperty("transaction_type").GetString());

        AssertSalesDecimalFieldsAreNumbers(createOrderDoc.RootElement, replaceDoc.RootElement, cancelDoc.RootElement,
            completeRequestDoc.RootElement, orderDoc.RootElement, completeDoc.RootElement, invoiceDoc.RootElement,
            returnRequestDoc.RootElement, returnDoc.RootElement, detailDoc.RootElement);
    }

    [Fact]
    public void SyncDtos_UseWireNamesExposeSequenceAndHash_AndBootstrapContainsNoStockBalances()
    {
        var now = new DateTimeOffset(2026, 12, 4, 8, 30, 0, TimeSpan.Zero);
        using var payloadDoc = JsonDocument.Parse("{\"quantity\":2}");
        var operation = new SyncOperationItemRequest(Guid.NewGuid(), 7, SyncOperationType.COMPLETE_SALES_ORDER,
            1, new string('a', 64), payloadDoc.RootElement, now);
        using var operationDoc = JsonDocument.Parse(JsonSerializer.Serialize(operation, ApiJson));
        var operationRoot = operationDoc.RootElement;
        Assert.Equal(JsonValueKind.Number, operationRoot.GetProperty("branch_sequence").ValueKind);
        Assert.Equal("COMPLETE_SALES_ORDER", operationRoot.GetProperty("operation_type").GetString());
        Assert.Equal(new string('a', 64), operationRoot.GetProperty("payload_hash").GetString());
        Assert.Contains("created_at", operationRoot.EnumerateObject().Select(property => property.Name));

        var operationId = operation.OperationId;
        var organizationId = Guid.NewGuid();
        var branchId = Guid.NewGuid();
        var batchRequest = new SyncOperationBatchRequest(organizationId, branchId, [operation]);
        using var batchRequestDoc = JsonDocument.Parse(JsonSerializer.Serialize(batchRequest, ApiJson));
        AssertExactKeys(batchRequestDoc.RootElement, "organization_id", "branch_id", "operations");
        var batchOperation = Assert.Single(batchRequestDoc.RootElement.GetProperty("operations").EnumerateArray());
        AssertExactKeys(batchOperation, "operation_id", "branch_sequence", "operation_type", "payload_version",
            "payload_hash", "payload", "created_at");
        Assert.Equal(JsonValueKind.Number, batchOperation.GetProperty("branch_sequence").ValueKind);
        Assert.Equal(new string('a', 64), batchOperation.GetProperty("payload_hash").GetString());

        var batchResponse = new SyncOperationBatchResponse(organizationId, branchId, 7,
            [new SyncOperationResultDto(operationId, 7, SyncDeliveryOutcome.APPLIED, 8, null, null, [])]);
        using var batchResponseDoc = JsonDocument.Parse(JsonSerializer.Serialize(batchResponse, ApiJson));
        AssertExactKeys(batchResponseDoc.RootElement, "organization_id", "branch_id", "highest_contiguous_applied_sequence", "results");
        var result = Assert.Single(batchResponseDoc.RootElement.GetProperty("results").EnumerateArray());
        AssertExactKeys(result, "operation_id", "branch_sequence", "status", "expected_next_sequence", "conflict_code", "message", "details");
        Assert.Equal(JsonValueKind.Number, result.GetProperty("branch_sequence").ValueKind);
        Assert.Equal("APPLIED", result.GetProperty("status").GetString());

        var changes = new SyncChangesResponse(Guid.NewGuid(), Guid.NewGuid(), "next", true,
            [new SyncChangeItemDto(Guid.NewGuid(), 8, "product.updated", "1.0", null,
                payloadDoc.RootElement, now)]);
        using var changesDoc = JsonDocument.Parse(JsonSerializer.Serialize(changes, ApiJson));
        AssertExactKeys(changesDoc.RootElement, "organization_id", "branch_id", "next_cursor", "has_more", "items");
        Assert.True(changesDoc.RootElement.TryGetProperty("next_cursor", out _));
        Assert.Equal(JsonValueKind.Number, changesDoc.RootElement.GetProperty("items")[0].GetProperty("event_sequence").ValueKind);

        var emptyAddress = new AddressDto
        {
            Line1 = "1 Main Street", City = "Cairo", CountryCode = "EG", PostalCode = "11511"
        };
        var bootstrap = new SyncBootstrapResponse(organizationId, branchId,
            new OrganizationBootstrapDto(organizationId, "ORG", "Org", "EGP", "Africa/Cairo", emptyAddress, true, now),
            new BranchBootstrapDto(branchId, organizationId, "B1", "Main", emptyAddress, true, now),
            [], [], [], [], [], [], [], [], new SyncBootstrapCursorDto(0, 0, "local", "cloud"));
        using var bootstrapDoc = JsonDocument.Parse(JsonSerializer.Serialize(bootstrap, ApiJson));
        foreach (var name in new[]
         {
            "employees", "users", "user_branch_accesses", "categories", "products",
            "product_uoms", "reorder_rules", "locations", "inventory_batches", "stock_balances",
            "sales_orders", "sales_invoices", "sales_payments", "sales_returns", "sales_refunds", "inventory_txns",
            "suppliers", "purchase_orders", "supplier_payments", "vendor_returns"
        })
        {
            Assert.Equal(JsonValueKind.Array, bootstrapDoc.RootElement.GetProperty(name).ValueKind);
            Assert.Empty(bootstrapDoc.RootElement.GetProperty(name).EnumerateArray());
        }
        Assert.DoesNotContain(bootstrapDoc.RootElement.EnumerateObject(), property =>
            property.Name.Contains("opening_balance", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void CanonicalCapabilitiesWriteResultAndPagedResult_HaveStableContractFields()
    {
        var capabilities = new CanonicalCapabilitiesDto(2, "BranchLocal", [], []);
        using var capabilityDoc = JsonDocument.Parse(JsonSerializer.Serialize(capabilities, ApiJson));
        Assert.Equal(2, capabilityDoc.RootElement.GetProperty("stage").GetInt32());
        Assert.Equal("BranchLocal", capabilityDoc.RootElement.GetProperty("runtime_mode").GetString());
        Assert.Empty(capabilityDoc.RootElement.GetProperty("supported_reads").EnumerateArray());
        Assert.Empty(capabilityDoc.RootElement.GetProperty("supported_writes").EnumerateArray());

        var cloudCapabilities = new CanonicalCapabilitiesDto(2, "Cloud",
            ["products", "inventory", "sales", "orders", "returns"],
            ["configuration.products", "configuration.reorder-rules"]);
        using var cloudCapabilityDoc = JsonDocument.Parse(JsonSerializer.Serialize(cloudCapabilities, ApiJson));
        Assert.Equal(2, cloudCapabilityDoc.RootElement.GetProperty("stage").GetInt32());
        Assert.Equal("Cloud", cloudCapabilityDoc.RootElement.GetProperty("runtime_mode").GetString());
        Assert.Equal(new[] { "products", "inventory", "sales", "orders", "returns" },
            cloudCapabilityDoc.RootElement.GetProperty("supported_reads").EnumerateArray()
                .Select(value => value.GetString()).ToArray());
        Assert.Equal(new[] { "configuration.products", "configuration.reorder-rules" },
            cloudCapabilityDoc.RootElement.GetProperty("supported_writes").EnumerateArray()
                .Select(value => value.GetString()).ToArray());
        Assert.DoesNotContain(cloudCapabilityDoc.RootElement.GetProperty("supported_writes").EnumerateArray(), value =>
            value.GetString() is "sales" or "orders" or "returns");

        var write = new CanonicalWriteResultDto(Guid.NewGuid(), CanonicalWriteStatuses.Succeeded,
            Guid.NewGuid(), "product", DateTimeOffset.Parse("2026-12-04T08:30:00Z"));
        using var writeDoc = JsonDocument.Parse(JsonSerializer.Serialize(write, ApiJson));
        Assert.Equal("succeeded", writeDoc.RootElement.GetProperty("status").GetString());
        Assert.True(writeDoc.RootElement.TryGetProperty("request_id", out _));
        Assert.True(writeDoc.RootElement.TryGetProperty("target_entity_id", out _));

        var page = new PagedResult<string>(["item"], 1, 25, 1, "cursor-2");
        using var pageDoc = JsonDocument.Parse(JsonSerializer.Serialize(page, ApiJson));
        Assert.Equal(1, pageDoc.RootElement.GetProperty("page").GetInt32());
        Assert.Equal(25, pageDoc.RootElement.GetProperty("page_size").GetInt32());
        Assert.Equal("cursor-2", pageDoc.RootElement.GetProperty("next_cursor").GetString());
        Assert.Equal("item", Assert.Single(pageDoc.RootElement.GetProperty("items").EnumerateArray()).GetString());
    }

    [Fact]
    public void ApiResultMapper_MapsSuccessMissingIdempotencyAndValidationToExactEnvelopes()
    {
        var controller = new TestController();
        var missing = InvokeMapper("ToMissingIdempotencyKeyResult", controller, "trace-08");
        var missingResult = Assert.IsType<ObjectResult>(missing);
        Assert.Equal(400, missingResult.StatusCode);
        var missingJson = JsonSerializer.SerializeToElement(missingResult.Value, ApiJson);
        AssertExactKeys(missingJson, "error");
        AssertExactKeys(missingJson.GetProperty("error"), "code", "message", "details", "trace_id");
        Assert.Equal("MALFORMED_REQUEST", missingJson.GetProperty("error").GetProperty("code").GetString());
        Assert.Equal("trace-08", missingJson.GetProperty("error").GetProperty("trace_id").GetString());
        var missingDetail = Assert.Single(missingJson.GetProperty("error").GetProperty("details").EnumerateArray());
        AssertExactKeys(missingDetail, "field", "issue");
        Assert.Equal("Idempotency-Key", missingDetail.GetProperty("field").GetString());
        Assert.Equal(ErrorMessages.InvalidIdempotencyKey, missingDetail.GetProperty("issue").GetString());

        var details = new[] { new ApiErrorDetailDto("page_size", "Must be between 1 and 200.") };
        var validation = InvokeMapper("ToErrorResult", controller, ErrorCode.VALIDATION_ERROR,
            ErrorMessages.ValidationError, "trace-422", details);
        var validationResult = Assert.IsType<ObjectResult>(validation);
        Assert.Equal(422, validationResult.StatusCode);
        var validationJson = JsonSerializer.SerializeToElement(validationResult.Value, ApiJson);
        AssertExactKeys(validationJson, "error");
        AssertExactKeys(validationJson.GetProperty("error"), "code", "message", "details", "trace_id");
        Assert.Equal("VALIDATION_ERROR", validationJson.GetProperty("error").GetProperty("code").GetString());
        Assert.Equal("trace-422", validationJson.GetProperty("error").GetProperty("trace_id").GetString());
        var validationDetail = Assert.Single(validationJson.GetProperty("error").GetProperty("details").EnumerateArray());
        AssertExactKeys(validationDetail, "field", "issue");
        Assert.Equal("page_size", validationDetail.GetProperty("field").GetString());
        Assert.Equal("Must be between 1 and 200.", validationDetail.GetProperty("issue").GetString());

        var expectedStatuses = new Dictionary<ErrorCode, int>
        {
            [ErrorCode.UNAUTHORIZED] = 401,
            [ErrorCode.FORBIDDEN] = 403,
            [ErrorCode.NOT_FOUND] = 404,
            [ErrorCode.SYNC_CURSOR_EXPIRED] = 409,
            [ErrorCode.OUT_OF_STOCK] = 409,
            [ErrorCode.INVALID_STATE_TRANSITION] = 409,
            [ErrorCode.IDEMPOTENCY_MISMATCH] = 409
        };
        foreach (var (code, expectedStatus) in expectedStatuses)
        {
            var mapped = InvokeMapper("ToErrorResult", controller, code, "mapped error", "trace-status",
                Array.Empty<ApiErrorDetailDto>());
            var mappedResult = Assert.IsType<ObjectResult>(mapped);
            Assert.Equal(expectedStatus, mappedResult.StatusCode);
            var envelope = JsonSerializer.SerializeToElement(mappedResult.Value, ApiJson);
            AssertExactKeys(envelope, "error");
            AssertExactKeys(envelope.GetProperty("error"), "code", "message", "details", "trace_id");
            Assert.Equal(code.ToString(), envelope.GetProperty("error").GetProperty("code").GetString());
            Assert.Equal("trace-status", envelope.GetProperty("error").GetProperty("trace_id").GetString());
        }

        var mapper = typeof(PharmacyERP.Api.DependencyInjection).Assembly.GetType("PharmacyERP.Api.Common.ApiResultMapper");
        Assert.NotNull(mapper);
        var successMethod = mapper.GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Single(method => method.Name == "ToActionResult"
                && method.GetParameters().Select(parameter => parameter.ParameterType)
                    .SequenceEqual([typeof(ControllerBase), typeof(Result), typeof(string)]));
        Assert.NotNull(successMethod);
        var success = Assert.IsAssignableFrom<IActionResult>(successMethod.Invoke(null,
            [controller, Result.Success(), "trace-success"]));
        Assert.IsType<NoContentResult>(success);
    }

    private static IActionResult InvokeMapper(string methodName, params object[] arguments)
    {
        var mapper = typeof(PharmacyERP.Api.DependencyInjection).Assembly.GetType("PharmacyERP.Api.Common.ApiResultMapper");
        Assert.NotNull(mapper);
        var method = mapper.GetMethod(methodName, BindingFlags.Public | BindingFlags.Static);
        Assert.NotNull(method);
        var result = method.Invoke(null, arguments);
        return Assert.IsAssignableFrom<IActionResult>(result);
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

    private static void AssertNoForbiddenSalesFields(JsonElement element)
    {
        var forbiddenFields = new[]
        {
            "customer", "customer_id", "customer_name", "customer_email", "email", "phone", "phone_number",
            "full_name", "address", "delivery", "reservation", "terminal", "employee", "cashier", "idempotency_key",
            "sales_order_id"
        };
        foreach (var property in element.EnumerateObject())
        {
            foreach (var forbidden in forbiddenFields)
            {
                Assert.DoesNotContain(forbidden, property.Name, StringComparison.OrdinalIgnoreCase);
            }

            if (property.Value.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in property.Value.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.Object)
                    {
                        AssertNoForbiddenSalesFields(item);
                    }
                }
            }
        }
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

    private static void AssertNoRequestPricingFields(JsonElement element)
    {
        foreach (var property in element.EnumerateObject())
        {
            foreach (var forbidden in new[] { "unit_price", "price", "discount", "tax", "line_total", "grand_total" })
            {
                Assert.DoesNotContain(forbidden, property.Name, StringComparison.OrdinalIgnoreCase);
            }

            if (property.Value.ValueKind == JsonValueKind.Array)
            {
                foreach (var child in property.Value.EnumerateArray())
                {
                    if (child.ValueKind == JsonValueKind.Object)
                    {
                        AssertNoRequestPricingFields(child);
                    }
                }
            }
        }
    }

    private static void AssertSalesDecimalFieldsAreNumbers(params JsonElement[] roots)
    {
        var decimalFieldNames = new HashSet<string>(StringComparer.Ordinal)
        {
            "entered_qty", "conversion_snapshot", "quantity_base", "unit_price_snapshot", "discount_amount",
            "tax_rate_snapshot", "tax_amount_snapshot", "line_total", "estimated_subtotal", "estimated_discount_total",
            "estimated_tax_total", "estimated_grand_total", "cash_tendered_amount", "amount_due", "change_amount",
            "subtotal", "discount_total", "tax_total", "grand_total", "paid_amount", "refunded_amount",
            "tax_amount", "net_amount", "unit_cost_snapshot", "amount", "refund_amount"
        };
        foreach (var root in roots)
        {
            AssertDecimalFieldsAreNumbers(root, decimalFieldNames);
        }
    }

    private static void AssertDecimalFieldsAreNumbers(JsonElement element, IReadOnlySet<string> decimalFieldNames)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                if (decimalFieldNames.Contains(property.Name) && property.Value.ValueKind != JsonValueKind.Null)
                {
                    Assert.Equal(JsonValueKind.Number, property.Value.ValueKind);
                }

                AssertDecimalFieldsAreNumbers(property.Value, decimalFieldNames);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                AssertDecimalFieldsAreNumbers(item, decimalFieldNames);
            }
        }
    }

    private sealed class TestController : ControllerBase { }
}

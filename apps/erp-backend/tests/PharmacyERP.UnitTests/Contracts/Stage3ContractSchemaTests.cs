using PharmacyERP.Application.Features.Identity.DTOs;
using PharmacyERP.Application.Features.Inventory.DTOs;
using PharmacyERP.Application.Features.Purchasing.DTOs;

namespace PharmacyERP.UnitTests.Contracts;

/// <summary>
/// AH3-05 wire-schema guards for Stage 3 Purchasing, Canonical Purchasing, and Purchasing Sync DTOs.
/// All JSON assertions use the live <see cref="PharmacyERP.Api.DependencyInjection"/> serializer options.
/// </summary>
public sealed class Stage3ContractSchemaTests
{
    private static readonly JsonSerializerOptions ApiJson = GetApiJsonOptions();

    [Theory]
    [InlineData(typeof(PurchaseOrderStatus), PurchaseOrderStatus.DRAFT)]
    [InlineData(typeof(PurchaseOrderStatus), PurchaseOrderStatus.APPROVED)]
    [InlineData(typeof(PurchaseOrderStatus), PurchaseOrderStatus.ORDERED)]
    [InlineData(typeof(PurchaseOrderStatus), PurchaseOrderStatus.PARTIALLY_RECEIVED)]
    [InlineData(typeof(PurchaseOrderStatus), PurchaseOrderStatus.RECEIVED)]
    [InlineData(typeof(PurchaseOrderStatus), PurchaseOrderStatus.CLOSED)]
    [InlineData(typeof(PurchaseOrderStatus), PurchaseOrderStatus.CANCELLED)]
    [InlineData(typeof(PurchaseOrderPaymentStatus), PurchaseOrderPaymentStatus.UNPAID)]
    [InlineData(typeof(PurchaseOrderPaymentStatus), PurchaseOrderPaymentStatus.PARTIALLY_PAID)]
    [InlineData(typeof(PurchaseOrderPaymentStatus), PurchaseOrderPaymentStatus.PAID)]
    [InlineData(typeof(PurchaseOrderCreatedByType), PurchaseOrderCreatedByType.USER)]
    [InlineData(typeof(PurchaseOrderCreatedByType), PurchaseOrderCreatedByType.AI_ASSISTED)]
    [InlineData(typeof(VendorReturnStatus), VendorReturnStatus.DRAFT)]
    [InlineData(typeof(VendorReturnStatus), VendorReturnStatus.POSTED)]
    [InlineData(typeof(VendorReturnStatus), VendorReturnStatus.CANCELLED)]
    [InlineData(typeof(SyncOperationType), SyncOperationType.RECEIVE_PURCHASE_ORDER)]
    [InlineData(typeof(SyncOperationType), SyncOperationType.CANCEL_REMAINING_PURCHASE_ORDER)]
    [InlineData(typeof(SyncOperationType), SyncOperationType.POST_VENDOR_RETURN)]
    [InlineData(typeof(SyncOperationType), SyncOperationType.SETTLE_SALES_RETURN_REFUND)]
    public void Stage3Enums_SerializeAsExactStrings_AndRejectIntegerInput(Type enumType, object enumValue)
    {
        Assert.True(enumType.IsEnum);
        var expected = Enum.GetName(enumType, enumValue);
        Assert.NotNull(expected);

        var json = JsonSerializer.Serialize(enumValue, enumType, ApiJson);
        Assert.Equal(JsonSerializer.Serialize(expected), json);
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize("1", enumType, ApiJson));
    }

    [Fact]
    public void SupplierAndCatalogDtos_UseSnakeCase_NativeNumericDecimals_AndOptionalIdempotencyKey()
    {
        var now = new DateTimeOffset(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);
        var organizationId = Guid.NewGuid();
        var supplierId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var uomId = Guid.NewGuid();
        var supplierProductId = Guid.NewGuid();
        var address = new AddressDto
        {
            Line1 = "45 Industrial Zone",
            Line2 = null,
            City = "Sharqia",
            Region = "10th of Ramadan",
            PostalCode = "44631",
            CountryCode = "EG"
        };

        var createReq = new CreateSupplierRequest(
            "SUP-001", "El-Nasr Pharma", "EG-TRN-123", "trade@elnasr.test", "+201000000000", address, 7, true);
        using var createDoc = JsonDocument.Parse(JsonSerializer.Serialize(createReq, ApiJson));
        AssertExactKeys(createDoc.RootElement, "supplier_code", "legal_name", "tax_registration_number",
            "contact_email", "phone", "address", "default_lead_time_days", "is_active", "idempotency_key");
        Assert.Equal(JsonValueKind.Null, createDoc.RootElement.GetProperty("idempotency_key").ValueKind);

        var patchReq = new SupplierPatchRequest(LegalName: "El-Nasr Trading", DefaultLeadTimeDays: 5, IdempotencyKey: "k-1");
        using var patchDoc = JsonDocument.Parse(JsonSerializer.Serialize(patchReq, ApiJson));
        AssertExactKeys(patchDoc.RootElement, "legal_name", "tax_registration_number", "contact_email",
            "phone", "address", "default_lead_time_days", "idempotency_key");

        var statusReq = new SupplierStatusPatchRequest(false, "k-2");
        using var statusDoc = JsonDocument.Parse(JsonSerializer.Serialize(statusReq, ApiJson));
        AssertExactKeys(statusDoc.RootElement, "is_active", "idempotency_key");

        var supplier = new SupplierDto(
            supplierId, organizationId, "SUP-001", "El-Nasr Pharma", "EG-TRN-123",
            "trade@elnasr.test", "+201000000000", address, 7, true, 1L, now, now);
        using var supplierDoc = JsonDocument.Parse(JsonSerializer.Serialize(supplier, ApiJson));
        AssertExactKeys(supplierDoc.RootElement, "supplier_id", "organization_id", "supplier_code", "legal_name",
            "tax_registration_number", "contact_email", "phone", "address", "default_lead_time_days",
            "is_active", "row_version", "created_at", "updated_at");
        Assert.Equal(JsonValueKind.Number, supplierDoc.RootElement.GetProperty("row_version").ValueKind);

        var upsertReq = new UpsertSupplierProductRequest(uomId, 85.50m, "VND-10", 4, true, true);
        using var upsertDoc = JsonDocument.Parse(JsonSerializer.Serialize(upsertReq, ApiJson));
        AssertExactKeys(upsertDoc.RootElement, "default_product_uom_id", "unit_cost_entered", "supplier_sku",
            "lead_time_days_override", "is_preferred", "is_active", "idempotency_key");
        AssertJsonNumber(upsertDoc.RootElement, "unit_cost_entered", 85.50m);

        var supplierProduct = new SupplierProductDto(
            supplierProductId, organizationId, supplierId, productId, "SKU-1", "Paracetamol", uomId, "BOX",
            100m, 85.50m, 84.00m, now, "VND-10", 4, 4, true, true, 2L, now, now);
        using var supplierProductDoc = JsonDocument.Parse(JsonSerializer.Serialize(supplierProduct, ApiJson));
        AssertExactKeys(supplierProductDoc.RootElement, "supplier_product_id", "organization_id", "supplier_id",
            "product_id", "product_sku", "product_name", "default_product_uom_id", "default_uom_code",
            "conversion_to_base", "unit_cost_entered", "last_purchased_unit_cost", "last_purchased_at",
            "supplier_sku", "lead_time_days_override", "effective_lead_time_days", "is_preferred",
            "is_active", "row_version", "created_at", "updated_at");
        AssertJsonNumber(supplierProductDoc.RootElement, "conversion_to_base", 100m);
        AssertJsonNumber(supplierProductDoc.RootElement, "unit_cost_entered", 85.50m);
        AssertJsonNumber(supplierProductDoc.RootElement, "last_purchased_unit_cost", 84.00m);

        var option = new ProductSupplierOptionDto(
            supplierProductId, supplierId, "SUP-001", "El-Nasr Pharma", true, productId, uomId, "BOX",
            100m, 85.50m, 84.00m, now, 0.855m, "VND-10", 4, true, true);
        using var optionDoc = JsonDocument.Parse(JsonSerializer.Serialize(option, ApiJson));
        AssertExactKeys(optionDoc.RootElement, "supplier_product_id", "supplier_id", "supplier_code",
            "supplier_legal_name", "supplier_is_active", "product_id", "default_product_uom_id",
            "default_uom_code", "conversion_to_base", "unit_cost_entered", "last_purchased_unit_cost",
            "last_purchased_at", "effective_unit_cost_base", "supplier_sku", "effective_lead_time_days",
            "is_preferred", "is_active");
        AssertJsonNumber(optionDoc.RootElement, "effective_unit_cost_base", 0.855m);
    }

    [Fact]
    public void PurchaseOrderAndReceivingDtos_UseSnakeCase_AndNativeNumericDecimals()
    {
        var now = new DateTimeOffset(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);
        var today = new DateOnly(2026, 12, 13);
        var orgId = Guid.NewGuid();
        var branchId = Guid.NewGuid();
        var supplierId = Guid.NewGuid();
        var employeeId = Guid.NewGuid();
        var poId = Guid.NewGuid();
        var poLineId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var uomId = Guid.NewGuid();
        var locationId = Guid.NewGuid();
        var batchId = Guid.NewGuid();
        var txnId = Guid.NewGuid();

        var createPo = new CreatePurchaseOrderRequest(
            supplierId, branchId, "EGP", today.AddDays(5), 120m,
            [new PurchaseOrderLineRequest(productId, uomId, 10m, 85m, 0m, 0.14m, 90)], "po-create-1");
        using var createPoDoc = JsonDocument.Parse(JsonSerializer.Serialize(createPo, ApiJson));
        AssertExactKeys(createPoDoc.RootElement, "supplier_id", "branch_id", "expected_on", "currency_code",
            "additional_costs", "lines", "idempotency_key");
        AssertExactKeys(createPoDoc.RootElement.GetProperty("lines")[0], "product_id", "product_uom_id",
            "entered_ordered_qty", "unit_cost_entered", "discount_amount", "tax_rate_snapshot", "min_remaining_shelf_days");
        AssertJsonNumber(createPoDoc.RootElement, "additional_costs", 120m);
        AssertJsonNumber(createPoDoc.RootElement.GetProperty("lines")[0], "tax_rate_snapshot", 0.14m);

        var poPatch = new PurchaseOrderPatchRequest(today.AddDays(7), 100m, null, "po-patch-1");
        using var poPatchDoc = JsonDocument.Parse(JsonSerializer.Serialize(poPatch, ApiJson));
        AssertExactKeys(poPatchDoc.RootElement, "expected_on", "additional_costs", "lines", "idempotency_key");

        var approveDoc = JsonDocument.Parse(JsonSerializer.Serialize(new ApprovePurchaseOrderRequest("po-app-1"), ApiJson));
        AssertExactKeys(approveDoc.RootElement, "idempotency_key");
        var orderDoc = JsonDocument.Parse(JsonSerializer.Serialize(new OrderPurchaseOrderRequest("po-ord-1"), ApiJson));
        AssertExactKeys(orderDoc.RootElement, "idempotency_key");
        var cancelDoc = JsonDocument.Parse(JsonSerializer.Serialize(new CancelPurchaseOrderRequest("SUPPLIER_DELAY", "No stock", "po-can-1"), ApiJson));
        AssertExactKeys(cancelDoc.RootElement, "reason_code", "note", "idempotency_key");

        var poLine = new PurchaseOrderLineDto(
            poLineId, productId, "SKU-1", "Paracetamol", uomId, "BOX", 10m, 100m, 1000m, 500m, 0m, 0m, 500m,
            85m, 0.85m, 0m, 0.14m, 119m, 850m, 120m, 90, 1.25m, false);
        var poDto = new PurchaseOrderDto(
            poId, orgId, branchId, "Main", supplierId, "SUP-001", "El-Nasr", employeeId, "Dr. Sara", "PO-2026-001",
            PurchaseOrderStatus.PARTIALLY_RECEIVED, today.AddDays(5), "EGP", 850m, 119m, 120m, 1089m, 500m, 589m,
            1089m, 0m, 589m, 0m, false, PurchaseOrderPaymentStatus.PARTIALLY_PAID, PurchaseOrderCreatedByType.USER,
            now, 3L, now, now, [poLine]);
        using var poDtoDoc = JsonDocument.Parse(JsonSerializer.Serialize(poDto, ApiJson));
        AssertExactKeys(poDtoDoc.RootElement, "purchase_order_id", "organization_id", "branch_id", "branch_name",
            "supplier_id", "supplier_code", "supplier_legal_name", "created_by_employee_id", "created_by_employee_name",
            "po_no", "status", "expected_on", "currency_code", "subtotal", "tax_total", "additional_costs",
            "total_amount", "paid_amount", "outstanding_amount", "effective_payable_amount", "returned_goods_amount",
            "effective_outstanding_amount", "overpaid_credit_amount", "is_financially_settled", "payment_status",
            "created_by_type", "ordered_at", "row_version", "created_at", "updated_at", "lines");
        Assert.Equal("PARTIALLY_RECEIVED", poDtoDoc.RootElement.GetProperty("status").GetString());
        Assert.Equal("PARTIALLY_PAID", poDtoDoc.RootElement.GetProperty("payment_status").GetString());
        Assert.Equal("USER", poDtoDoc.RootElement.GetProperty("created_by_type").GetString());
        AssertJsonNumber(poDtoDoc.RootElement, "effective_outstanding_amount", 589m);
        AssertJsonNumber(poDtoDoc.RootElement.GetProperty("lines")[0], "allocated_additional_cost", 120m);

        var poSummaryItem = new PurchaseOrderSummaryItemDto(
            poId, orgId, branchId, "Main", supplierId, "SUP-001", "El-Nasr", "PO-2026-001",
            PurchaseOrderStatus.ORDERED, today, "EGP", 850m, 119m, 120m, 1089m, 0m, 1089m, 1089m, 1089m,
            PurchaseOrderPaymentStatus.UNPAID, PurchaseOrderCreatedByType.AI_ASSISTED, false, now, now, now);
        using var poSummaryItemDoc = JsonDocument.Parse(JsonSerializer.Serialize(poSummaryItem, ApiJson));
        Assert.Equal("AI_ASSISTED", poSummaryItemDoc.RootElement.GetProperty("created_by_type").GetString());
        AssertJsonNumber(poSummaryItemDoc.RootElement, "effective_payable_amount", 1089m);

        var poSummary = new PurchaseOrderSummaryDto(branchId, null, 4, 1, 2, 1, 4500.50m, "EGP");
        using var poSummaryDoc = JsonDocument.Parse(JsonSerializer.Serialize(poSummary, ApiJson));
        AssertExactKeys(poSummaryDoc.RootElement, "branch_id", "supplier_id", "open_po_count",
            "pending_approval_count", "awaiting_receipt_count", "overdue_expected_count",
            "total_unpaid_payable_amount", "currency_code");
        AssertJsonNumber(poSummaryDoc.RootElement, "total_unpaid_payable_amount", 4500.50m);

        var receiveReq = new ReceivePurchaseOrderRequest(
            locationId, today,
            [new ReceiveLineRequest(poLineId, productId, uomId, 5m, 5m, 0m, 500m, 500m, 0m, "BATCH-1", today.AddDays(-30), today.AddDays(365), null, locationId)],
            "SUP-INV-77", "Partial delivery", "rec-1");
        using var receiveReqDoc = JsonDocument.Parse(JsonSerializer.Serialize(receiveReq, ApiJson));
        AssertExactKeys(receiveReqDoc.RootElement, "location_id", "received_on", "lines", "supplier_invoice_no", "note", "idempotency_key");
        AssertExactKeys(receiveReqDoc.RootElement.GetProperty("lines")[0], "po_line_id", "product_id", "product_uom_id",
            "entered_qty", "entered_accepted_qty", "entered_rejected_qty", "received_qty_base", "accepted_qty_base",
            "rejected_qty_base", "batch_number", "manufactured_on", "expires_on", "override_reason", "location_id");

        var receiveResult = new PurchaseReceiptResultDto(
            poId, "PO-2026-001", PurchaseOrderStatus.PARTIALLY_RECEIVED, txnId, "TXN-1", locationId, today, "SUP-INV-77", now, "trace-1",
            [new ReceiveLineDto(poLineId, productId, uomId, locationId, 5m, 5m, 0m, 100m, 500m, 500m, 0m, 500m, 0m, 500m,
                batchId, "BATCH-1", today.AddDays(365), 60m, 0.97m, 0.97m, 1.25m, false)]);
        using var receiveResultDoc = JsonDocument.Parse(JsonSerializer.Serialize(receiveResult, ApiJson));
        AssertExactKeys(receiveResultDoc.RootElement, "purchase_order_id", "po_no", "purchase_order_status", "inventory_txn_id",
            "transaction_no", "location_id", "received_on", "supplier_invoice_no", "posted_at", "trace_id", "lines");
        Assert.Equal("PARTIALLY_RECEIVED", receiveResultDoc.RootElement.GetProperty("purchase_order_status").GetString());
        AssertJsonNumber(receiveResultDoc.RootElement.GetProperty("lines")[0], "new_location_batch_avg_cost", 0.97m);

        var cancelRemReq = new CancelPurchaseOrderRemainingRequest("DISCONTINUED", "Supplier out of stock", "crem-1");
        using var cancelRemReqDoc = JsonDocument.Parse(JsonSerializer.Serialize(cancelRemReq, ApiJson));
        AssertExactKeys(cancelRemReqDoc.RootElement, "reason_code", "note", "idempotency_key");

        var cancelRemRes = new CancelRemainingPurchaseOrderResultDto(
            poId, "PO-2026-001", PurchaseOrderStatus.CLOSED, 500m, "DISCONTINUED", "Supplier out of stock", now, "trace-2");
        using var cancelRemResDoc = JsonDocument.Parse(JsonSerializer.Serialize(cancelRemRes, ApiJson));
        AssertExactKeys(cancelRemResDoc.RootElement, "purchase_order_id", "po_no", "status",
            "total_cancelled_qty_base", "reason_code", "note", "closed_at", "trace_id");
        Assert.Equal("CLOSED", cancelRemResDoc.RootElement.GetProperty("status").GetString());
        AssertJsonNumber(cancelRemResDoc.RootElement, "total_cancelled_qty_base", 500m);
    }

    [Fact]
    public void SupplierPaymentAndVendorReturnDtos_UseSnakeCase_AndNativeNumericDecimals()
    {
        var now = new DateTimeOffset(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);
        var today = new DateOnly(2026, 12, 13);
        var orgId = Guid.NewGuid();
        var branchId = Guid.NewGuid();
        var supplierId = Guid.NewGuid();
        var poId = Guid.NewGuid();
        var poLineId = Guid.NewGuid();
        var employeeId = Guid.NewGuid();
        var paymentId = Guid.NewGuid();
        var vrId = Guid.NewGuid();
        var vrLineId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var batchId = Guid.NewGuid();
        var locationId = Guid.NewGuid();
        var uomId = Guid.NewGuid();
        var txnId = Guid.NewGuid();

        var payReq = new RecordSupplierPaymentRequest(supplierId, poId, 500m, "EGP", PaymentMethod.CASH, "CASH-REC-01", "Installment", "pay-1");
        using var payReqDoc = JsonDocument.Parse(JsonSerializer.Serialize(payReq, ApiJson));
        AssertExactKeys(payReqDoc.RootElement, "supplier_id", "purchase_order_id", "amount", "currency_code",
            "method", "payment_reference", "note", "idempotency_key");
        AssertJsonNumber(payReqDoc.RootElement, "amount", 500m);
        Assert.Equal("CASH", payReqDoc.RootElement.GetProperty("method").GetString());

        var payDto = new SupplierPaymentDto(
            paymentId, orgId, supplierId, "SUP-001", "El-Nasr", poId, "PO-2026-001", branchId, employeeId, "Admin",
            500m, "EGP", PaymentMethod.CASH, "CASH-REC-01", "Installment", now, 1089m, 1089m, 500m, 589m, 589m,
            PurchaseOrderPaymentStatus.PARTIALLY_PAID);
        using var payDtoDoc = JsonDocument.Parse(JsonSerializer.Serialize(payDto, ApiJson));
        AssertExactKeys(payDtoDoc.RootElement, "supplier_payment_id", "organization_id", "supplier_id",
            "supplier_code", "supplier_legal_name", "purchase_order_id", "po_no", "branch_id",
            "recorded_by_employee_id", "recorded_by_employee_name", "amount", "currency_code", "method",
            "payment_reference", "note", "paid_at", "po_total_amount", "po_effective_payable_amount",
            "po_paid_amount", "po_outstanding_amount", "po_effective_outstanding_amount", "po_payment_status");
        Assert.Equal("PARTIALLY_PAID", payDtoDoc.RootElement.GetProperty("po_payment_status").GetString());
        AssertJsonNumber(payDtoDoc.RootElement, "po_effective_outstanding_amount", 589m);

        var vrReq = new CreateVendorReturnRequest(
            supplierId, branchId, [new VendorReturnLineRequest(poLineId, batchId, locationId, 100m, "EXCESS_STOCK")],
            "EXCESS_STOCK", "Return 1 box", "vr-1");
        using var vrReqDoc = JsonDocument.Parse(JsonSerializer.Serialize(vrReq, ApiJson));
        AssertExactKeys(vrReqDoc.RootElement, "supplier_id", "branch_id", "lines", "reason_code", "note", "idempotency_key");
        AssertExactKeys(vrReqDoc.RootElement.GetProperty("lines")[0], "purchase_order_line_id", "batch_id",
            "location_id", "quantity_base", "reason_code");

        var vrPatchDoc = JsonDocument.Parse(JsonSerializer.Serialize(new VendorReturnPatchRequest("DAMAGED", "Update", null, "vr-p-1"), ApiJson));
        AssertExactKeys(vrPatchDoc.RootElement, "reason_code", "note", "lines", "idempotency_key");
        var vrCancelDoc = JsonDocument.Parse(JsonSerializer.Serialize(new CancelVendorReturnRequest("CANCELLED", "Keep stock", "vr-c-1"), ApiJson));
        AssertExactKeys(vrCancelDoc.RootElement, "reason_code", "note", "idempotency_key");
        var vrPostDoc = JsonDocument.Parse(JsonSerializer.Serialize(new PostVendorReturnRequest("vr-post-1"), ApiJson));
        AssertExactKeys(vrPostDoc.RootElement, "idempotency_key");

        var vrSummary = new VendorReturnSummaryDto(
            vrId, orgId, branchId, "Main", supplierId, "SUP-001", "El-Nasr", "VR-2026-001",
            VendorReturnStatus.POSTED, "EXCESS_STOCK", 1, 100m, now, now);
        using var vrSummaryDoc = JsonDocument.Parse(JsonSerializer.Serialize(vrSummary, ApiJson));
        Assert.Equal("POSTED", vrSummaryDoc.RootElement.GetProperty("status").GetString());
        AssertJsonNumber(vrSummaryDoc.RootElement, "total_quantity_base", 100m);

        var txn = new InventoryTxnDto(
            txnId, orgId, branchId, "TXN-VR-1", InventoryTransactionType.VENDOR_RETURN_OUT,
            InventoryTransactionStatus.POSTED, "EXCESS_STOCK", "Return", "vr-post-1", employeeId, null, now,
            [new InventoryTxnLineDto(Guid.NewGuid(), productId, locationId, batchId, "BATCH-1", uomId, 100m, 1m, -100m, 0.97m)]);
        var vrDto = new VendorReturnDto(
            vrId, orgId, branchId, "Main", supplierId, "SUP-001", "El-Nasr", employeeId, "Dr. Sara",
            "VR-2026-001", VendorReturnStatus.POSTED, "EXCESS_STOCK", "Return 1 box", txnId, txn, 2L, now, now,
            [new VendorReturnLineDto(vrLineId, poLineId, productId, "SKU-1", "Paracetamol", batchId, "BATCH-1",
                today.AddDays(180), locationId, "MAIN-SELLABLE", 100m, 0.97m, "EXCESS_STOCK")]);
        using var vrDtoDoc = JsonDocument.Parse(JsonSerializer.Serialize(vrDto, ApiJson));
        AssertExactKeys(vrDtoDoc.RootElement, "vendor_return_id", "organization_id", "branch_id", "branch_name",
            "supplier_id", "supplier_code", "supplier_legal_name", "created_by_employee_id", "created_by_employee_name",
            "return_no", "status", "reason_code", "note", "inventory_txn_id", "inventory_txn", "row_version",
            "created_at", "posted_at", "lines");
        Assert.Equal("VENDOR_RETURN_OUT", vrDtoDoc.RootElement.GetProperty("inventory_txn").GetProperty("transaction_type").GetString());
        AssertJsonNumber(vrDtoDoc.RootElement.GetProperty("lines")[0], "unit_cost_snapshot", 0.97m);
    }

    [Fact]
    public void CanonicalPurchasingDtos_KeepSnakeCaseNumbersSchemas_AndZeroSupplierPii()
    {
        var now = new DateTimeOffset(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);
        var today = new DateOnly(2026, 12, 13);
        var orgId = Guid.NewGuid();
        var supplierId = Guid.NewGuid();
        var branchId = Guid.NewGuid();
        var poId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var uomId = Guid.NewGuid();

        var capabilities = new CanonicalCapabilitiesDto(
            3, "Cloud",
            ["products", "inventory", "sales", "orders", "returns", "suppliers", "purchase-orders"],
            ["configuration.products", "configuration.reorder-rules", "purchase-orders.drafts"]);
        using var capDoc = JsonDocument.Parse(JsonSerializer.Serialize(capabilities, ApiJson));
        Assert.Equal(3, capDoc.RootElement.GetProperty("stage").GetInt32());
        Assert.Equal(7, capDoc.RootElement.GetProperty("supported_reads").GetArrayLength());
        Assert.Equal(3, capDoc.RootElement.GetProperty("supported_writes").GetArrayLength());

        var canonicalSupplier = new CanonicalSupplierDto(
            "canonical.Supplier", "1.0", orgId, supplierId, "SUP-001", "El-Nasr Pharma", 7, true, now,
            [new CanonicalSupplierProductDto(productId, uomId, 85.50m, 84.00m, 4, true, true)]);
        using var supDoc = JsonDocument.Parse(JsonSerializer.Serialize(canonicalSupplier, ApiJson));
        Assert.Equal("canonical.Supplier", supDoc.RootElement.GetProperty("schema").GetString());
        Assert.Equal("1.0", supDoc.RootElement.GetProperty("version").GetString());
        AssertExactKeys(supDoc.RootElement, "schema", "version", "organization_id", "id", "supplier_code",
            "legal_name", "default_lead_time_days", "is_active", "updated_at", "products");
        AssertNoForbiddenSupplierPii(supDoc.RootElement);
        AssertJsonNumber(supDoc.RootElement.GetProperty("products")[0], "unit_cost_entered", 85.50m);

        var canonicalPo = new CanonicalPurchaseOrderDto(
            "canonical.PurchaseOrder", "1.0", orgId, poId, supplierId, branchId,
            PurchaseOrderStatus.DRAFT, "EGP", 1000m, 0m, PurchaseOrderPaymentStatus.UNPAID,
            [new CanonicalPurchaseOrderLineDto(productId, 1000m, 0m, 1000m, 0.85m)], now);
        using var poDoc = JsonDocument.Parse(JsonSerializer.Serialize(canonicalPo, ApiJson));
        Assert.Equal("canonical.PurchaseOrder", poDoc.RootElement.GetProperty("schema").GetString());
        Assert.Equal("1.0", poDoc.RootElement.GetProperty("version").GetString());
        Assert.Equal("DRAFT", poDoc.RootElement.GetProperty("status").GetString());
        Assert.Equal("UNPAID", poDoc.RootElement.GetProperty("payment_status").GetString());
        AssertExactKeys(poDoc.RootElement, "schema", "version", "organization_id", "id", "supplier_id",
            "branch_id", "status", "currency", "total_amount", "paid_amount", "payment_status", "lines", "updated_at");
        AssertNoForbiddenSupplierPii(poDoc.RootElement);
        AssertJsonNumber(poDoc.RootElement.GetProperty("lines")[0], "ordered_quantity_base", 1000m);

        var draftReq = new CanonicalDraftPurchaseOrderRequest(
            Guid.NewGuid(), "prompt-123", supplierId,
            [new CanonicalDraftPurchaseOrderLineRequest(productId, 10m, uomId, 85m, 0m, 90)],
            branchId, today.AddDays(7), 0m, "can-po-1");
        using var draftReqDoc = JsonDocument.Parse(JsonSerializer.Serialize(draftReq, ApiJson));
        AssertExactKeys(draftReqDoc.RootElement, "request_id", "source_prompt_id", "supplier_id", "lines",
            "branch_id", "expected_on", "additional_costs", "idempotency_key");

        var draftRes = new CanonicalDraftPurchaseOrderResponse(
            new CanonicalWriteResultDto(draftReq.RequestId, CanonicalWriteStatuses.Succeeded, poId, "PURCHASE_ORDER", now),
            canonicalPo);
        using var draftResDoc = JsonDocument.Parse(JsonSerializer.Serialize(draftRes, ApiJson));
        AssertExactKeys(draftResDoc.RootElement, "write_result", "purchase_order");
        Assert.Equal("succeeded", draftResDoc.RootElement.GetProperty("write_result").GetProperty("status").GetString());
        AssertNoForbiddenSupplierPii(draftResDoc.RootElement);
    }

    [Fact]
    public void PurchasingSyncPayloadsAndBootstrapDtos_UseSnakeCase_NativeDecimals_AndStringEnums()
    {
        var now = new DateTimeOffset(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);
        var today = new DateOnly(2026, 12, 13);
        var orgId = Guid.NewGuid();
        var branchId = Guid.NewGuid();
        var supplierId = Guid.NewGuid();
        var poId = Guid.NewGuid();
        var poLineId = Guid.NewGuid();
        var vrId = Guid.NewGuid();
        var vrLineId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var uomId = Guid.NewGuid();
        var locationId = Guid.NewGuid();
        var batchId = Guid.NewGuid();
        var employeeId = Guid.NewGuid();

        var audit = new SyncAuditFactDto(Guid.NewGuid(), Guid.NewGuid(), employeeId, AuditActorType.USER,
            "purchasing.po.received", "purchasing", "PURCHASE_ORDER", poId, null, "trace-sync-1", now, null, null);
        var txnLine = new SyncInventoryTxnLineFactV1(Guid.NewGuid(), productId, locationId, batchId, "BATCH-1",
            today.AddDays(-10), today.AddDays(365), uomId, 100m, 1m, 100m, 0.97m, null, null, poLineId, null);
        var txn = new SyncInventoryTxnFactV1(Guid.NewGuid(), orgId, branchId, "TXN-1",
            InventoryTransactionType.PURCHASE_RECEIPT, InventoryTransactionStatus.POSTED, null, "Received",
            "rec-1", employeeId, null, null, null, now, now, [txnLine], poId, null, "SUP-INV-1");

        var receivePayload = new ReceivePurchaseOrderSyncPayloadV1(
            poId, orgId, branchId, "PO-2026-001", PurchaseOrderStatus.RECEIVED, today, now, "SUP-INV-1",
            [new SyncPurchaseReceiptLineDeltaFactV1(poLineId, productId, uomId, 100m, 0m, 12m, 0.97m, locationId)],
            txn, audit);
        using var recDoc = JsonDocument.Parse(JsonSerializer.Serialize(receivePayload, ApiJson));
        Assert.Equal("RECEIVED", recDoc.RootElement.GetProperty("resulting_status").GetString());
        Assert.Equal("SUP-INV-1", recDoc.RootElement.GetProperty("supplier_invoice_no").GetString());
        Assert.Equal(poId.ToString(), recDoc.RootElement.GetProperty("purchase_receipt_txn").GetProperty("purchase_order_id").GetString());
        Assert.Equal(poLineId.ToString(), recDoc.RootElement.GetProperty("purchase_receipt_txn").GetProperty("lines")[0].GetProperty("purchase_order_line_id").GetString());
        AssertJsonNumber(recDoc.RootElement.GetProperty("line_deltas")[0], "incoming_unit_cost_base", 0.97m);

        var cancelRemPayload = new CancelRemainingPurchaseOrderSyncPayloadV1(
            poId, orgId, branchId, "PO-2026-001", "SHORT_SUPPLY", "Closed", now,
            [new SyncCancelRemainingLineDeltaFactV1(poLineId, 50m)], audit);
        using var cancelRemDoc = JsonDocument.Parse(JsonSerializer.Serialize(cancelRemPayload, ApiJson));
        AssertExactKeys(cancelRemDoc.RootElement, "purchase_order_id", "organization_id", "branch_id",
            "po_no", "reason_code", "note", "closed_at", "line_deltas", "audit");
        AssertJsonNumber(cancelRemDoc.RootElement.GetProperty("line_deltas")[0], "cancelled_qty_delta_base", 50m);

        var vrPayload = new PostVendorReturnSyncPayloadV1(
            new SyncVendorReturnFactV1(vrId, orgId, supplierId, branchId, employeeId, "VR-2026-001",
                VendorReturnStatus.POSTED, "EXCESS_STOCK", "Note", "vr-post-1", now, now,
                [new SyncVendorReturnLineFactV1(vrLineId, poLineId, productId, batchId, locationId, 100m, 0.97m, "EXCESS_STOCK")]),
            txn with { TransactionType = InventoryTransactionType.VENDOR_RETURN_OUT, PurchaseOrderId = null, VendorReturnId = vrId },
            audit);
        using var vrPayloadDoc = JsonDocument.Parse(JsonSerializer.Serialize(vrPayload, ApiJson));
        Assert.Equal("POSTED", vrPayloadDoc.RootElement.GetProperty("vendor_return").GetProperty("status").GetString());
        Assert.Equal("VENDOR_RETURN_OUT", vrPayloadDoc.RootElement.GetProperty("vendor_return_out_txn").GetProperty("transaction_type").GetString());

        var refundSettlePayload = new SettleSalesReturnRefundSyncPayloadV1(
            Guid.NewGuid(), Guid.NewGuid(),
            new SyncSalesRefundFactV1(Guid.NewGuid(), orgId, branchId, Guid.NewGuid(), Guid.NewGuid(), employeeId,
                25m, PaymentMethod.CASH, "ref-1", now),
            "Settled later", audit);
        using var refundSettleDoc = JsonDocument.Parse(JsonSerializer.Serialize(refundSettlePayload, ApiJson));
        AssertExactKeys(refundSettleDoc.RootElement, "sales_return_id", "invoice_id", "sales_refund", "note", "audit");
        AssertJsonNumber(refundSettleDoc.RootElement.GetProperty("sales_refund"), "amount", 25m);

        var address = new AddressDto { Line1 = "1 Main St", City = "Cairo", CountryCode = "EG" };
        var bootstrap = new SyncBootstrapResponse(
            orgId, branchId,
            new OrganizationBootstrapDto(orgId, "MEDCARE", "MedCare", "EGP", "Africa/Cairo", address, true, now),
            new BranchBootstrapDto(branchId, orgId, "MED-DT", "Downtown", address, true, now),
            [], [], [], [], [], [], [], [],
            new SyncBootstrapCursorDto(0, 0, "c0", "c1"),
            Suppliers: [new BootstrapSupplierDto(supplierId, orgId, "SUP-001", "El-Nasr", null, null, null, address, 7, true, 1L, now, now)],
            PurchaseOrders: [new BootstrapPurchaseOrderDto(poId, orgId, supplierId, branchId, employeeId, "PO-1",
                PurchaseOrderStatus.ORDERED, today, "EGP", 100m, 14m, 0m, 114m, 0m, PurchaseOrderPaymentStatus.UNPAID,
                PurchaseOrderCreatedByType.USER, "po-1", now, 1L, now, now,
                [new BootstrapPurchaseOrderLineDto(poLineId, orgId, poId, productId, uomId, 10m, 10m, 100m, 0m, 0m, 0m, 10m, 1m, 0m, 0.14m, 14m, 100m, 0m, 90)])],
            SupplierPayments: [new BootstrapSupplierPaymentDto(Guid.NewGuid(), orgId, supplierId, poId, employeeId, 50m, "EGP", PaymentMethod.CASH, null, "pay-1", now, null)],
            VendorReturns: [new BootstrapVendorReturnDto(vrId, orgId, supplierId, branchId, employeeId, "VR-1", VendorReturnStatus.POSTED, "EXCESS_STOCK", null, "vr-1", 1L, now, now,
                [new BootstrapVendorReturnLineDto(vrLineId, orgId, vrId, branchId, poLineId, productId, batchId, locationId, 10m, 1m, "EXCESS_STOCK")])]);

        using var bootstrapDoc = JsonDocument.Parse(JsonSerializer.Serialize(bootstrap, ApiJson));
        Assert.Single(bootstrapDoc.RootElement.GetProperty("suppliers").EnumerateArray());
        Assert.Single(bootstrapDoc.RootElement.GetProperty("purchase_orders").EnumerateArray());
        Assert.Single(bootstrapDoc.RootElement.GetProperty("supplier_payments").EnumerateArray());
        Assert.Single(bootstrapDoc.RootElement.GetProperty("vendor_returns").EnumerateArray());
    }

    [Fact]
    public void Stage3RootFixtures_DeserializeCleanlyIntoLiveDtos_WithExactWireShape()
    {
        var fixturesDir = ResolveRootFixturesDirectory();
        Assert.NotNull(fixturesDir);

        var supplierJson = File.ReadAllText(Path.Combine(fixturesDir, "supplier.json"));
        var supplier = JsonSerializer.Deserialize<SupplierDto>(supplierJson, ApiJson);
        Assert.NotNull(supplier);
        Assert.Equal("SUP-EG-CLX", supplier.SupplierCode);

        var poJson = File.ReadAllText(Path.Combine(fixturesDir, "purchase-order.json"));
        var po = JsonSerializer.Deserialize<PurchaseOrderDto>(poJson, ApiJson);
        Assert.NotNull(po);
        Assert.Equal(PurchaseOrderStatus.PARTIALLY_RECEIVED, po.Status);
        Assert.Equal(2, po.Lines.Count);

        var vrJson = File.ReadAllText(Path.Combine(fixturesDir, "vendor-return.json"));
        var vr = JsonSerializer.Deserialize<VendorReturnDto>(vrJson, ApiJson);
        Assert.NotNull(vr);
        Assert.Equal(VendorReturnStatus.POSTED, vr.Status);
        Assert.NotNull(vr.InventoryTxn);
        Assert.Equal("BATCH-AMOX-2026A", Assert.Single(vr.InventoryTxn.Lines).BatchNumber);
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

    private static void AssertNoForbiddenSupplierPii(JsonElement element)
    {
        var forbiddenFields = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "contact_email",
            "email",
            "phone",
            "address",
            "city",
            "postal_code",
            "tax_registration_number",
            "created_by_employee_id"
        };

        foreach (var property in element.EnumerateObject())
        {
            Assert.False(forbiddenFields.Contains(property.Name), $"Forbidden PII/internal field '{property.Name}' found in canonical payload.");
            if (property.Value.ValueKind == JsonValueKind.Object)
            {
                AssertNoForbiddenSupplierPii(property.Value);
            }
            else if (property.Value.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in property.Value.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.Object)
                    {
                        AssertNoForbiddenSupplierPii(item);
                    }
                }
            }
        }
    }

    private static string? ResolveRootFixturesDirectory()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            if (File.Exists(Path.Combine(current.FullName, "PharmacyERP.sln")))
            {
                var rootFixtures = Path.GetFullPath(Path.Combine(current.FullName, "..", "..", "contracts", "fixtures"));
                return Directory.Exists(rootFixtures) ? rootFixtures : null;
            }

            current = current.Parent;
        }

        return null;
    }
}

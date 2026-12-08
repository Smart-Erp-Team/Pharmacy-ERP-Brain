using PharmacyERP.Application.Features.Inventory.DTOs;
using PharmacyERP.Application.Features.Purchasing.DTOs;
using PharmacyERP.Application.Features.Purchasing.Validators;

namespace PharmacyERP.UnitTests.Purchasing;

/// <summary>
/// High-signal anti-tautology unit tests for <see cref="PurchaseReceivingAndVendorReturnValidators"/>
/// and live <c>PharmacyERP.Api.DependencyInjection.ApiJsonSerializerOptions</c> wire serialization parity
/// across receiving and vendor-return DTOs.
/// </summary>
public sealed class PurchaseReceivingAndVendorReturnValidatorTests
{
    private static readonly JsonSerializerOptions LiveApiJsonOptions = GetLiveApiJsonSerializerOptions();
    private static readonly DateOnly DefaultReceivedOn = new(2026, 12, 8);

    // =========================================================================
    // 1. Purchase Receiving Validation
    // =========================================================================

    [Fact]
    public void ValidateReceive_NullRequest_ReturnsRequestError()
    {
        var errors = PurchaseReceivingAndVendorReturnValidators.ValidateReceive(null);

        var error = Assert.Single(errors);
        Assert.Equal("request", error.Field);
    }

    [Fact]
    public void ValidateReceive_ValidMultiBatchSamePoLineAndBaseEchoes_ReturnsNoErrors()
    {
        var sharedPoLineId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var uomId = Guid.NewGuid();

        var request = new ReceivePurchaseOrderRequest(
            LocationId: Guid.NewGuid(),
            ReceivedOn: DefaultReceivedOn,
            Lines:
            [
                // Duplicate PoLineId in the same receipt is valid for multi-batch / multi-location splits.
                new ReceiveLineRequest(
                    PoLineId: sharedPoLineId,
                    ProductId: productId,
                    ProductUomId: uomId,
                    EnteredQty: 5.2500m,
                    EnteredAcceptedQty: null,
                    EnteredRejectedQty: 1.2500m,
                    ReceivedQtyBase: 52.5000m,
                    AcceptedQtyBase: 40.0000m,
                    RejectedQtyBase: 12.5000m,
                    BatchNumber: "BATCH-01",
                    ManufacturedOn: DefaultReceivedOn,
                    ExpiresOn: DefaultReceivedOn.AddDays(1),
                    OverrideReason: "  Approved short shelf life  ",
                    LocationId: Guid.NewGuid()),
                new ReceiveLineRequest(
                    PoLineId: sharedPoLineId,
                    ProductId: productId,
                    ProductUomId: uomId,
                    EnteredQty: 2m,
                    EnteredAcceptedQty: 2m,
                    EnteredRejectedQty: null,
                    BatchNumber: "BATCH-02",
                    OverrideReason: "   ") // Whitespace-only override_reason is treated as omitted.
            ],
            SupplierInvoiceNo: new string('S', 60),
            Note: new string('N', 500),
            IdempotencyKey: new string('K', 100));

        var errors = PurchaseReceivingAndVendorReturnValidators.ValidateReceive(request);

        Assert.Empty(errors);
    }

    [Fact]
    public void ValidateReceive_HeaderAndLineFieldViolations_EmitExactSnakeCaseFields()
    {
        var request = new ReceivePurchaseOrderRequest(
            LocationId: Guid.Empty,
            ReceivedOn: default,
            Lines:
            [
                new ReceiveLineRequest(
                    PoLineId: Guid.Empty,
                    ProductId: Guid.Empty,
                    ProductUomId: Guid.Empty,
                    EnteredQty: 0m,
                    EnteredAcceptedQty: -1m,
                    EnteredRejectedQty: -0.5m,
                    ReceivedQtyBase: 0m,
                    AcceptedQtyBase: -1m,
                    RejectedQtyBase: -2m,
                    BatchNumber: new string('B', 81),
                    ManufacturedOn: new DateOnly(2026, 12, 9),
                    ExpiresOn: new DateOnly(2026, 12, 9),
                    OverrideReason: " ab ",
                    LocationId: Guid.Empty)
            ],
            SupplierInvoiceNo: new string('I', 61),
            Note: new string('N', 501),
            IdempotencyKey: "   ");

        var errors = PurchaseReceivingAndVendorReturnValidators.ValidateReceive(request);
        var fields = errors.Select(error => error.Field).ToHashSet(StringComparer.Ordinal);

        Assert.Equal(
            new HashSet<string>(StringComparer.Ordinal)
            {
                "location_id",
                "received_on",
                "supplier_invoice_no",
                "note",
                "idempotency_key",
                "lines[0].po_line_id",
                "lines[0].product_id",
                "lines[0].product_uom_id",
                "lines[0].location_id",
                "lines[0].entered_qty",
                "lines[0].entered_accepted_qty",
                "lines[0].entered_rejected_qty",
                "lines[0].received_qty_base",
                "lines[0].accepted_qty_base",
                "lines[0].rejected_qty_base",
                "lines[0].batch_number",
                "lines[0].manufactured_on",
                "lines[0].override_reason"
            },
            fields);
    }

    [Fact]
    public void ValidateReceive_QuantityScaleDefaultingAndParityChecks_EmitExactFieldNames()
    {
        var validId = Guid.NewGuid();
        var request = new ReceivePurchaseOrderRequest(
            LocationId: validId,
            ReceivedOn: DefaultReceivedOn,
            Lines:
            [
                // Line 0: > 4 decimal places on entered_qty, entered_accepted_qty, entered_rejected_qty, and *_qty_base
                new ReceiveLineRequest(
                    PoLineId: validId,
                    ProductId: validId,
                    ProductUomId: validId,
                    EnteredQty: 1.12345m,
                    EnteredAcceptedQty: 1.12345m,
                    EnteredRejectedQty: 0.12345m,
                    ReceivedQtyBase: 10.12345m,
                    AcceptedQtyBase: 5.12345m,
                    RejectedQtyBase: 5.12345m),
                // Line 1: EnteredAcceptedQty omitted while EnteredRejectedQty > EnteredQty -> defaults to negative accepted qty
                new ReceiveLineRequest(
                    PoLineId: validId,
                    ProductId: validId,
                    ProductUomId: validId,
                    EnteredQty: 5m,
                    EnteredAcceptedQty: null,
                    EnteredRejectedQty: 6m),
                // Line 2: All non-negative, but accepted + rejected != entered_qty
                new ReceiveLineRequest(
                    PoLineId: validId,
                    ProductId: validId,
                    ProductUomId: validId,
                    EnteredQty: 10m,
                    EnteredAcceptedQty: 6m,
                    EnteredRejectedQty: 3m),
                // Line 3: AcceptedQtyBase + RejectedQtyBase == 0
                new ReceiveLineRequest(
                    PoLineId: validId,
                    ProductId: validId,
                    ProductUomId: validId,
                    EnteredQty: 2m,
                    AcceptedQtyBase: 0m,
                    RejectedQtyBase: 0m),
                // Line 4: AcceptedQtyBase + RejectedQtyBase != ReceivedQtyBase
                new ReceiveLineRequest(
                    PoLineId: validId,
                    ProductId: validId,
                    ProductUomId: validId,
                    EnteredQty: 2m,
                    ReceivedQtyBase: 20m,
                    AcceptedQtyBase: 15m,
                    RejectedQtyBase: 3m)
            ],
            IdempotencyKey: "idem-scale-parity");

        var errors = PurchaseReceivingAndVendorReturnValidators.ValidateReceive(request);
        var fields = errors.Select(error => error.Field).ToHashSet(StringComparer.Ordinal);

        Assert.Equal(
            new HashSet<string>(StringComparer.Ordinal)
            {
                "lines[0].entered_qty",
                "lines[0].entered_accepted_qty",
                "lines[0].entered_rejected_qty",
                "lines[0].received_qty_base",
                "lines[0].accepted_qty_base",
                "lines[0].rejected_qty_base",
                "lines[1].entered_accepted_qty",
                "lines[2].entered_rejected_qty",
                "lines[3].accepted_qty_base",
                "lines[4].received_qty_base"
            },
            fields);
    }

    [Fact]
    public void ValidateReceive_ManufacturedOnAndOverrideReasonBoundaries_AreEnforcedStrictly()
    {
        var validId = Guid.NewGuid();
        var request = new ReceivePurchaseOrderRequest(
            LocationId: validId,
            ReceivedOn: DefaultReceivedOn,
            Lines:
            [
                // ManufacturedOn > ReceivedOn (even when < ExpiresOn) -> manufactured_on
                new ReceiveLineRequest(
                    PoLineId: validId,
                    ProductId: validId,
                    ProductUomId: validId,
                    EnteredQty: 1m,
                    ManufacturedOn: DefaultReceivedOn.AddDays(1),
                    ExpiresOn: DefaultReceivedOn.AddDays(30)),
                // ManufacturedOn == ExpiresOn -> manufactured_on
                new ReceiveLineRequest(
                    PoLineId: validId,
                    ProductId: validId,
                    ProductUomId: validId,
                    EnteredQty: 1m,
                    ManufacturedOn: DefaultReceivedOn,
                    ExpiresOn: DefaultReceivedOn),
                // OverrideReason trimmed length > 300 -> override_reason
                new ReceiveLineRequest(
                    PoLineId: validId,
                    ProductId: validId,
                    ProductUomId: validId,
                    EnteredQty: 1m,
                    OverrideReason: new string('R', 301)),
                // OverrideReason padded to >300 raw but trimmed == 300 -> valid
                new ReceiveLineRequest(
                    PoLineId: validId,
                    ProductId: validId,
                    ProductUomId: validId,
                    EnteredQty: 1m,
                    OverrideReason: $"  {new string('R', 300)}  ")
            ],
            IdempotencyKey: "idem-dates-override");

        var errors = PurchaseReceivingAndVendorReturnValidators.ValidateReceive(request);
        var fields = errors.Select(error => error.Field).ToList();

        Assert.Equal(
            [
                "lines[0].manufactured_on",
                "lines[1].manufactured_on",
                "lines[2].override_reason"
            ],
            fields);
    }

    [Fact]
    public void ValidateReceive_EmptyOrOversizedLines_ShortCircuitsAndHandlesNullLine()
    {
        var validId = Guid.NewGuid();

        var emptyErrors = PurchaseReceivingAndVendorReturnValidators.ValidateReceive(
            new ReceivePurchaseOrderRequest(validId, DefaultReceivedOn, [], IdempotencyKey: "k1"));
        Assert.Equal("lines", Assert.Single(emptyErrors).Field);

        var oversizedLines = Enumerable.Repeat(
            new ReceiveLineRequest(Guid.Empty, Guid.Empty, Guid.Empty, 0m),
            PurchaseReceivingAndVendorReturnValidators.MaxLines + 1).ToList();
        var oversizedErrors = PurchaseReceivingAndVendorReturnValidators.ValidateReceive(
            new ReceivePurchaseOrderRequest(validId, DefaultReceivedOn, oversizedLines, IdempotencyKey: "k2"));
        Assert.Equal("lines", Assert.Single(oversizedErrors).Field);

        var nullLineErrors = PurchaseReceivingAndVendorReturnValidators.ValidateReceive(
            new ReceivePurchaseOrderRequest(validId, DefaultReceivedOn, [null!], IdempotencyKey: "k3"));
        Assert.Equal("lines[0]", Assert.Single(nullLineErrors).Field);
    }

    // =========================================================================
    // 2. Cancel Remaining Purchase Order Validation
    // =========================================================================

    [Fact]
    public void ValidateCancelRemaining_CoversValidNullAndInvalidFields()
    {
        Assert.Equal("request", Assert.Single(PurchaseReceivingAndVendorReturnValidators.ValidateCancelRemaining(null)).Field);

        var validErrors = PurchaseReceivingAndVendorReturnValidators.ValidateCancelRemaining(
            new CancelPurchaseOrderRemainingRequest("SUPPLIER_SHORTAGE", "Short delivery closed", "idem-cancel-1"));
        Assert.Empty(validErrors);

        var invalidBlank = PurchaseReceivingAndVendorReturnValidators.ValidateCancelRemaining(
            new CancelPurchaseOrderRemainingRequest("  ", new string('N', 501), new string('K', 101)));
        Assert.Equal(
            new HashSet<string>(StringComparer.Ordinal) { "reason_code", "note", "idempotency_key" },
            invalidBlank.Select(error => error.Field).ToHashSet(StringComparer.Ordinal));

        var invalidTooLongReason = PurchaseReceivingAndVendorReturnValidators.ValidateCancelRemaining(
            new CancelPurchaseOrderRemainingRequest(new string('R', 41), IdempotencyKey: "idem-cancel-2"));
        Assert.Equal("reason_code", Assert.Single(invalidTooLongReason).Field);
    }

    // =========================================================================
    // 3. Vendor Return Validation (Create, Patch, Cancel, Post, Query)
    // =========================================================================

    [Fact]
    public void ValidateCreateVendorReturn_ValidAndInvalidCases_EmitExactSnakeCaseFields()
    {
        Assert.Equal("request", Assert.Single(PurchaseReceivingAndVendorReturnValidators.ValidateCreateVendorReturn(null)).Field);

        var validId = Guid.NewGuid();
        var validErrors = PurchaseReceivingAndVendorReturnValidators.ValidateCreateVendorReturn(
            new CreateVendorReturnRequest(
                SupplierId: validId,
                BranchId: validId,
                Lines: [new VendorReturnLineRequest(validId, validId, validId, 2.5000m, "DAMAGED")],
                ReasonCode: "NEAR_EXPIRY",
                Note: "Returning damaged packs",
                IdempotencyKey: "idem-vr-create"));
        Assert.Empty(validErrors);

        var invalidRequest = new CreateVendorReturnRequest(
            SupplierId: Guid.Empty,
            BranchId: Guid.Empty,
            Lines:
            [
                new VendorReturnLineRequest(Guid.Empty, Guid.Empty, Guid.Empty, 0m, "   "),
                new VendorReturnLineRequest(validId, validId, validId, 1.12345m, new string('R', 41))
            ],
            ReasonCode: new string('R', 41),
            Note: new string('N', 501),
            IdempotencyKey: null);

        var errors = PurchaseReceivingAndVendorReturnValidators.ValidateCreateVendorReturn(invalidRequest);
        Assert.Equal(
            new HashSet<string>(StringComparer.Ordinal)
            {
                "supplier_id",
                "branch_id",
                "reason_code",
                "note",
                "idempotency_key",
                "lines[0].purchase_order_line_id",
                "lines[0].batch_id",
                "lines[0].location_id",
                "lines[0].quantity_base",
                "lines[0].reason_code",
                "lines[1].quantity_base",
                "lines[1].reason_code"
            },
            errors.Select(error => error.Field).ToHashSet(StringComparer.Ordinal));

        var oversized = Enumerable.Repeat(
            new VendorReturnLineRequest(Guid.Empty, Guid.Empty, Guid.Empty, 0m, string.Empty),
            PurchaseReceivingAndVendorReturnValidators.MaxLines + 1).ToList();
        var oversizedErrors = PurchaseReceivingAndVendorReturnValidators.ValidateCreateVendorReturn(
            new CreateVendorReturnRequest(validId, validId, oversized, IdempotencyKey: "idem-vr-big"));
        Assert.Equal("lines", Assert.Single(oversizedErrors).Field);
    }

    [Fact]
    public void ValidatePatchVendorReturn_EnforcesOptionalAndBlankReasonRules()
    {
        Assert.Equal("request", Assert.Single(PurchaseReceivingAndVendorReturnValidators.ValidatePatchVendorReturn(null)).Field);

        var validId = Guid.NewGuid();
        Assert.Empty(PurchaseReceivingAndVendorReturnValidators.ValidatePatchVendorReturn(
            new VendorReturnPatchRequest(ReasonCode: null, Note: "Updated note", Lines: null, IdempotencyKey: "idem-patch-1")));

        Assert.Empty(PurchaseReceivingAndVendorReturnValidators.ValidatePatchVendorReturn(
            new VendorReturnPatchRequest(
                ReasonCode: "RECALLED",
                Note: null,
                Lines: [new VendorReturnLineRequest(validId, validId, validId, 1m, "RECALLED")],
                IdempotencyKey: "idem-patch-2")));

        var blankReasonErrors = PurchaseReceivingAndVendorReturnValidators.ValidatePatchVendorReturn(
            new VendorReturnPatchRequest(
                ReasonCode: "   ",
                Note: new string('N', 501),
                Lines: [],
                IdempotencyKey: new string('K', 101)));

        Assert.Equal(
            new HashSet<string>(StringComparer.Ordinal)
            {
                "reason_code",
                "note",
                "idempotency_key",
                "lines"
            },
            blankReasonErrors.Select(error => error.Field).ToHashSet(StringComparer.Ordinal));

        var longReasonErrors = PurchaseReceivingAndVendorReturnValidators.ValidatePatchVendorReturn(
            new VendorReturnPatchRequest(ReasonCode: new string('R', 41), IdempotencyKey: "idem-patch-3"));
        Assert.Equal("reason_code", Assert.Single(longReasonErrors).Field);
    }

    [Fact]
    public void ValidateCancelAndPostVendorReturn_ValidateFieldsCorrectly()
    {
        Assert.Equal("request", Assert.Single(PurchaseReceivingAndVendorReturnValidators.ValidateCancelVendorReturn(null)).Field);
        Assert.Empty(PurchaseReceivingAndVendorReturnValidators.ValidateCancelVendorReturn(
            new CancelVendorReturnRequest("CANCELLED_BY_MGR", "Keep stock", "idem-vr-cancel")));

        var invalidCancel = PurchaseReceivingAndVendorReturnValidators.ValidateCancelVendorReturn(
            new CancelVendorReturnRequest(new string('R', 41), new string('N', 501), ""));
        Assert.Equal(
            new HashSet<string>(StringComparer.Ordinal) { "reason_code", "note", "idempotency_key" },
            invalidCancel.Select(error => error.Field).ToHashSet(StringComparer.Ordinal));

        Assert.Equal("request", Assert.Single(PurchaseReceivingAndVendorReturnValidators.ValidatePostVendorReturn(null)).Field);
        Assert.Empty(PurchaseReceivingAndVendorReturnValidators.ValidatePostVendorReturn(
            new PostVendorReturnRequest("idem-vr-post")));

        var invalidPost = PurchaseReceivingAndVendorReturnValidators.ValidatePostVendorReturn(
            new PostVendorReturnRequest(new string('K', 101)));
        Assert.Equal("idempotency_key", Assert.Single(invalidPost).Field);
    }

    [Fact]
    public void ValidateVendorReturnQuery_PaginationAndDateRange_EnforceDefaultsAndBounds()
    {
        var defaultFilter = new VendorReturnQueryFilter();
        Assert.Equal(1, defaultFilter.Page);
        Assert.Equal(25, defaultFilter.PageSize);
        Assert.Empty(PurchaseReceivingAndVendorReturnValidators.ValidateVendorReturnQuery(defaultFilter));

        Assert.Equal("filter", Assert.Single(PurchaseReceivingAndVendorReturnValidators.ValidateVendorReturnQuery(null)).Field);

        var invalidFilter = new VendorReturnQueryFilter(
            BranchId: Guid.Empty,
            SupplierId: Guid.Empty,
            Status: (VendorReturnStatus)999,
            FromDate: new DateOnly(2026, 12, 10),
            ToDate: new DateOnly(2026, 12, 8),
            Page: 0,
            PageSize: 201);

        var errors = PurchaseReceivingAndVendorReturnValidators.ValidateVendorReturnQuery(invalidFilter);
        Assert.Equal(
            new HashSet<string>(StringComparer.Ordinal)
            {
                "branch_id",
                "supplier_id",
                "status",
                "page",
                "page_size",
                "from_date",
                "to_date"
            },
            errors.Select(error => error.Field).ToHashSet(StringComparer.Ordinal));

        Assert.Single(PurchaseReceivingAndVendorReturnValidators.ValidatePagination(1, 0), error => error.Field == "page_size");
        Assert.Empty(PurchaseReceivingAndVendorReturnValidators.ValidateDateRange(new DateOnly(2026, 12, 8), new DateOnly(2026, 12, 8)));
    }

    // =========================================================================
    // 4. Live ApiJsonSerializerOptions Wire Parity Tests
    // =========================================================================

    [Fact]
    public void ReceivingResultDtos_SerializeExactSnakeCase_NumericDecimals_StringEnums_AndRoundTrip()
    {
        var receiptDto = new PurchaseReceiptResultDto(
            PurchaseOrderId: Guid.NewGuid(),
            PoNo: "PO-2026-0001",
            PurchaseOrderStatus: PurchaseOrderStatus.PARTIALLY_RECEIVED,
            InventoryTxnId: Guid.NewGuid(),
            TransactionNo: "ITX-2026-0100",
            LocationId: Guid.NewGuid(),
            ReceivedOn: DefaultReceivedOn,
            SupplierInvoiceNo: "SUP-INV-99",
            PostedAt: new DateTimeOffset(2026, 12, 8, 14, 30, 0, TimeSpan.Zero),
            TraceId: "trace-123",
            Lines:
            [
                new ReceiveLineDto(
                    PoLineId: Guid.NewGuid(),
                    ProductId: Guid.NewGuid(),
                    ProductUomId: Guid.NewGuid(),
                    LocationId: Guid.NewGuid(),
                    EnteredQty: 10.0000m,
                    EnteredAcceptedQty: 9.0000m,
                    EnteredRejectedQty: 1.0000m,
                    ConversionSnapshot: 12.000000m,
                    ReceivedQtyBase: 120.0000m,
                    AcceptedQtyBase: 108.0000m,
                    RejectedQtyBase: 12.0000m,
                    CumulativeReceivedQtyBase: 108.0000m,
                    CumulativeRejectedQtyBase: 12.0000m,
                    RemainingQtyBase: 60.0000m,
                    BatchId: Guid.NewGuid(),
                    BatchNumber: "BATCH-RCV-1",
                    ExpiresOn: new DateOnly(2028, 6, 30),
                    ReleasedAdditionalCost: 24.50m,
                    IncomingUnitCostBase: 4.7500m,
                    NewLocationBatchAvgCost: 4.6250m,
                    CurrentSellingPriceBase: 4.5000m,
                    IsCostAboveSellingPrice: true)
            ]);

        var receiptJson = JsonSerializer.Serialize(receiptDto, LiveApiJsonOptions);
        using (var doc = JsonDocument.Parse(receiptJson))
        {
            var root = doc.RootElement;
            AssertExactObjectKeys(root, new HashSet<string>(StringComparer.Ordinal)
            {
                "purchase_order_id", "po_no", "purchase_order_status", "inventory_txn_id",
                "transaction_no", "location_id", "received_on", "supplier_invoice_no",
                "posted_at", "trace_id", "lines"
            });
            Assert.Equal("PARTIALLY_RECEIVED", root.GetProperty("purchase_order_status").GetString());

            var line = Assert.Single(root.GetProperty("lines").EnumerateArray());
            AssertExactObjectKeys(line, new HashSet<string>(StringComparer.Ordinal)
            {
                "po_line_id", "product_id", "product_uom_id", "location_id",
                "entered_qty", "entered_accepted_qty", "entered_rejected_qty",
                "conversion_snapshot", "received_qty_base", "accepted_qty_base", "rejected_qty_base",
                "cumulative_received_qty_base", "cumulative_rejected_qty_base", "remaining_qty_base",
                "batch_id", "batch_number", "expires_on", "released_additional_cost",
                "incoming_unit_cost_base", "new_location_batch_avg_cost",
                "current_selling_price_base", "is_cost_above_selling_price"
            });
            AssertJsonDecimal(line, "conversion_snapshot", 12.000000m);
            AssertJsonDecimal(line, "released_additional_cost", 24.50m);
            AssertJsonDecimal(line, "new_location_batch_avg_cost", 4.6250m);
            Assert.True(line.GetProperty("is_cost_above_selling_price").GetBoolean());
        }

        var roundTrippedReceipt = JsonSerializer.Deserialize<PurchaseReceiptResultDto>(receiptJson, LiveApiJsonOptions);
        Assert.NotNull(roundTrippedReceipt);
        Assert.Equal(receiptDto.PurchaseOrderId, roundTrippedReceipt.PurchaseOrderId);
        Assert.Equal(receiptDto.Lines, roundTrippedReceipt.Lines);

        var cancelResult = new CancelRemainingPurchaseOrderResultDto(
            PurchaseOrderId: receiptDto.PurchaseOrderId,
            PoNo: "PO-2026-0001",
            Status: PurchaseOrderStatus.CLOSED,
            TotalCancelledQtyBase: 60.0000m,
            ReasonCode: "SUPPLIER_SHORTAGE",
            Note: "Closed remainder",
            ClosedAt: new DateTimeOffset(2026, 12, 8, 15, 0, 0, TimeSpan.Zero),
            TraceId: "trace-456");

        var cancelJson = JsonSerializer.Serialize(cancelResult, LiveApiJsonOptions);
        using (var cancelDoc = JsonDocument.Parse(cancelJson))
        {
            AssertExactObjectKeys(cancelDoc.RootElement, new HashSet<string>(StringComparer.Ordinal)
            {
                "purchase_order_id", "po_no", "status", "total_cancelled_qty_base",
                "reason_code", "note", "closed_at", "trace_id"
            });
            Assert.Equal("CLOSED", cancelDoc.RootElement.GetProperty("status").GetString());
            AssertJsonDecimal(cancelDoc.RootElement, "total_cancelled_qty_base", 60.0000m);
        }

        var roundTrippedCancel = JsonSerializer.Deserialize<CancelRemainingPurchaseOrderResultDto>(cancelJson, LiveApiJsonOptions);
        Assert.Equal(cancelResult, roundTrippedCancel);
    }

    [Fact]
    public void VendorReturnDtosAndRequests_SerializeExactSnakeCase_NumericDecimals_StringEnums_AndRoundTrip()
    {
        var vrId = Guid.NewGuid();
        var orgId = Guid.NewGuid();
        var branchId = Guid.NewGuid();
        var supplierId = Guid.NewGuid();
        var empId = Guid.NewGuid();
        var txnId = Guid.NewGuid();

        var summaryDto = new VendorReturnSummaryDto(
            VendorReturnId: vrId,
            OrganizationId: orgId,
            BranchId: branchId,
            BranchName: "Main Branch",
            SupplierId: supplierId,
            SupplierCode: "SUP-01",
            SupplierLegalName: "PharmaDist Co.",
            ReturnNo: "VR-2026-0001",
            Status: VendorReturnStatus.DRAFT,
            ReasonCode: "DAMAGED",
            LineCount: 1,
            TotalQuantityBase: 15.5000m,
            CreatedAt: new DateTimeOffset(2026, 12, 8, 10, 0, 0, TimeSpan.Zero),
            PostedAt: null);

        var summaryJson = JsonSerializer.Serialize(summaryDto, LiveApiJsonOptions);
        using (var summaryDoc = JsonDocument.Parse(summaryJson))
        {
            AssertExactObjectKeys(summaryDoc.RootElement, new HashSet<string>(StringComparer.Ordinal)
            {
                "vendor_return_id", "organization_id", "branch_id", "branch_name",
                "supplier_id", "supplier_code", "supplier_legal_name", "return_no",
                "status", "reason_code", "line_count", "total_quantity_base",
                "created_at", "posted_at"
            });
            Assert.Equal("DRAFT", summaryDoc.RootElement.GetProperty("status").GetString());
            AssertJsonDecimal(summaryDoc.RootElement, "total_quantity_base", 15.5000m);
        }

        Assert.Equal(summaryDto, JsonSerializer.Deserialize<VendorReturnSummaryDto>(summaryJson, LiveApiJsonOptions));

        var lineDto = new VendorReturnLineDto(
            VendorReturnLineId: Guid.NewGuid(),
            PurchaseOrderLineId: Guid.NewGuid(),
            ProductId: Guid.NewGuid(),
            ProductSku: "SKU-101",
            ProductName: "Paracetamol 500mg",
            BatchId: Guid.NewGuid(),
            BatchNumber: "BATCH-VR-1",
            ExpiresOn: new DateOnly(2027, 5, 1),
            LocationId: Guid.NewGuid(),
            LocationCode: "MAIN-01",
            QuantityBase: 15.5000m,
            UnitCostSnapshot: 3.2500m,
            ReasonCode: "DAMAGED");

        var txnDto = new InventoryTxnDto(
            InventoryTxnId: txnId,
            OrganizationId: orgId,
            BranchId: branchId,
            TransactionNo: "ITX-2026-0200",
            TransactionType: InventoryTransactionType.VENDOR_RETURN_OUT,
            Status: InventoryTransactionStatus.POSTED,
            ReasonCode: "DAMAGED",
            Note: "Returned to vendor",
            IdempotencyKey: "idem-vr-post",
            CreatedByEmployeeId: empId,
            ReversesInventoryTxnId: null,
            PostedAt: new DateTimeOffset(2026, 12, 8, 11, 0, 0, TimeSpan.Zero),
            Lines: []);

        var vrDto = new VendorReturnDto(
            VendorReturnId: vrId,
            OrganizationId: orgId,
            BranchId: branchId,
            BranchName: "Main Branch",
            SupplierId: supplierId,
            SupplierCode: "SUP-01",
            SupplierLegalName: "PharmaDist Co.",
            CreatedByEmployeeId: empId,
            CreatedByEmployeeName: "Dr. Ahmed",
            ReturnNo: "VR-2026-0001",
            Status: VendorReturnStatus.POSTED,
            ReasonCode: "DAMAGED",
            Note: "Returned to vendor",
            InventoryTxnId: txnId,
            InventoryTxn: txnDto,
            RowVersion: 2L,
            CreatedAt: new DateTimeOffset(2026, 12, 8, 10, 0, 0, TimeSpan.Zero),
            PostedAt: new DateTimeOffset(2026, 12, 8, 11, 0, 0, TimeSpan.Zero),
            Lines: [lineDto]);

        var vrJson = JsonSerializer.Serialize(vrDto, LiveApiJsonOptions);
        using (var vrDoc = JsonDocument.Parse(vrJson))
        {
            AssertExactObjectKeys(vrDoc.RootElement, new HashSet<string>(StringComparer.Ordinal)
            {
                "vendor_return_id", "organization_id", "branch_id", "branch_name",
                "supplier_id", "supplier_code", "supplier_legal_name",
                "created_by_employee_id", "created_by_employee_name",
                "return_no", "status", "reason_code", "note",
                "inventory_txn_id", "inventory_txn", "row_version",
                "created_at", "posted_at", "lines"
            });
            Assert.Equal("POSTED", vrDoc.RootElement.GetProperty("status").GetString());

            var serializedLine = Assert.Single(vrDoc.RootElement.GetProperty("lines").EnumerateArray());
            AssertExactObjectKeys(serializedLine, new HashSet<string>(StringComparer.Ordinal)
            {
                "vendor_return_line_id", "purchase_order_line_id", "product_id",
                "product_sku", "product_name", "batch_id", "batch_number", "expires_on",
                "location_id", "location_code", "quantity_base", "unit_cost_snapshot", "reason_code"
            });
            AssertJsonDecimal(serializedLine, "quantity_base", 15.5000m);
            AssertJsonDecimal(serializedLine, "unit_cost_snapshot", 3.2500m);
        }

        var roundTrippedVr = JsonSerializer.Deserialize<VendorReturnDto>(vrJson, LiveApiJsonOptions);
        Assert.NotNull(roundTrippedVr);
        Assert.Equal(vrDto.VendorReturnId, roundTrippedVr.VendorReturnId);
        Assert.Equal(vrDto.Lines, roundTrippedVr.Lines);
        Assert.Equal(vrDto.RowVersion, roundTrippedVr.RowVersion);

        // Request DTOs round-trip (omitting optional idempotency_key simulates header-only key delivery).
        var receiveReqJson = $$"""
            {
              "location_id": "{{Guid.NewGuid()}}",
              "received_on": "2026-12-08",
              "lines": [
                {
                  "po_line_id": "{{Guid.NewGuid()}}",
                  "product_id": "{{Guid.NewGuid()}}",
                  "product_uom_id": "{{Guid.NewGuid()}}",
                  "entered_qty": 4.5
                }
              ]
            }
            """;
        var receiveReq = JsonSerializer.Deserialize<ReceivePurchaseOrderRequest>(receiveReqJson, LiveApiJsonOptions);
        Assert.NotNull(receiveReq);
        Assert.Null(receiveReq.IdempotencyKey);
        Assert.Equal(4.5m, Assert.Single(receiveReq.Lines).EnteredQty);

        var createVrReq = new CreateVendorReturnRequest(
            supplierId,
            branchId,
            [new VendorReturnLineRequest(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 3.25m, "EXPIRED")]);
        var createVrJson = JsonSerializer.Serialize(createVrReq, LiveApiJsonOptions);
        var roundTrippedCreateVr = JsonSerializer.Deserialize<CreateVendorReturnRequest>(createVrJson, LiveApiJsonOptions);
        Assert.NotNull(roundTrippedCreateVr);
        Assert.Equal(createVrReq.SupplierId, roundTrippedCreateVr.SupplierId);
        Assert.Equal(createVrReq.Lines, roundTrippedCreateVr.Lines);

        var patchVrReq = new VendorReturnPatchRequest(ReasonCode: "DAMAGED");
        Assert.Equal(patchVrReq, JsonSerializer.Deserialize<VendorReturnPatchRequest>(
            JsonSerializer.Serialize(patchVrReq, LiveApiJsonOptions), LiveApiJsonOptions));

        var cancelVrReq = new CancelVendorReturnRequest("MISTAKE", "Draft error");
        Assert.Equal(cancelVrReq, JsonSerializer.Deserialize<CancelVendorReturnRequest>(
            JsonSerializer.Serialize(cancelVrReq, LiveApiJsonOptions), LiveApiJsonOptions));

        var postVrReq = new PostVendorReturnRequest("idem-post");
        Assert.Equal(postVrReq, JsonSerializer.Deserialize<PostVendorReturnRequest>(
            JsonSerializer.Serialize(postVrReq, LiveApiJsonOptions), LiveApiJsonOptions));
    }

    [Fact]
    public void LiveApiJsonSerializerOptions_RejectsIntegerEnumValues_OnReceivingAndVendorReturnDtos()
    {
        var receiptWithIntEnum = $$"""
            {
              "purchase_order_id": "{{Guid.NewGuid()}}",
              "po_no": "PO-1",
              "purchase_order_status": 5,
              "inventory_txn_id": null,
              "transaction_no": null,
              "location_id": "{{Guid.NewGuid()}}",
              "received_on": "2026-12-08",
              "supplier_invoice_no": null,
              "posted_at": "2026-12-08T10:00:00Z",
              "trace_id": "t1",
              "lines": []
            }
            """;

        var cancelWithIntEnum = $$"""
            {
              "purchase_order_id": "{{Guid.NewGuid()}}",
              "po_no": "PO-1",
              "status": 6,
              "total_cancelled_qty_base": 5,
              "reason_code": "SHORT",
              "note": null,
              "closed_at": "2026-12-08T10:00:00Z",
              "trace_id": "t2"
            }
            """;

        var summaryWithIntEnum = $$"""
            {
              "vendor_return_id": "{{Guid.NewGuid()}}",
              "organization_id": "{{Guid.NewGuid()}}",
              "branch_id": "{{Guid.NewGuid()}}",
              "branch_name": "Main",
              "supplier_id": "{{Guid.NewGuid()}}",
              "supplier_code": "S1",
              "supplier_legal_name": "Supplier",
              "return_no": "VR-1",
              "status": 2,
              "reason_code": null,
              "line_count": 1,
              "total_quantity_base": 5,
              "created_at": "2026-12-08T10:00:00Z",
              "posted_at": null
            }
            """;

        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<PurchaseReceiptResultDto>(receiptWithIntEnum, LiveApiJsonOptions));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<CancelRemainingPurchaseOrderResultDto>(cancelWithIntEnum, LiveApiJsonOptions));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<VendorReturnSummaryDto>(summaryWithIntEnum, LiveApiJsonOptions));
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

    private static void AssertJsonDecimal(JsonElement element, string propertyName, decimal expectedValue)
    {
        var property = element.GetProperty(propertyName);
        Assert.Equal(JsonValueKind.Number, property.ValueKind);
        Assert.Equal(expectedValue, property.GetDecimal());
    }
}

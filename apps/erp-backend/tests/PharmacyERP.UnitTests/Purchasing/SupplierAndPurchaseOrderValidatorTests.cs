using System.Reflection;
using System.Text.Json;
using PharmacyERP.Api;
using PharmacyERP.Application.Features.Identity.DTOs;
using PharmacyERP.Application.Features.Purchasing.DTOs;
using PharmacyERP.Application.Features.Purchasing.Validators;

namespace PharmacyERP.UnitTests.Purchasing;

public sealed class SupplierAndPurchaseOrderValidatorTests
{
    private static readonly JsonSerializerOptions ApiJsonOptions = GetApiJsonOptions();

    [Fact]
    public void ValidateCreateSupplier_ReportsExactSnakeCaseFieldsForInvalidInput()
    {
        var request = new CreateSupplierRequest(
            SupplierCode: "   ",
            LegalName: new string('L', 181),
            TaxRegistrationNumber: new string('T', 61),
            ContactEmail: "not-an-email",
            Phone: new string('P', 31),
            Address: new AddressDto { Line1 = " ", City = new string('C', 101), CountryCode = "ÉG" },
            DefaultLeadTimeDays: -1,
            IdempotencyKey: new string('K', 101));

        var fields = SupplierAndPurchaseOrderValidators.ValidateCreateSupplier(request)
            .Select(error => error.Field)
            .ToArray();

        Assert.Equal(
            ["supplier_code", "legal_name", "tax_registration_number", "contact_email", "phone", "address.line1", "address.city", "address.country_code", "default_lead_time_days", "idempotency_key"],
            fields);
    }

    [Fact]
    public void ValidateCreateSupplier_AcceptsTrimmedTextAndValidOptionalFieldsAtLimits()
    {
        var request = new CreateSupplierRequest(
            SupplierCode: "  S-1  ",
            LegalName: "  Supplier Name  ",
            TaxRegistrationNumber: new string('T', 60),
            ContactEmail: "buyer@example.test",
            Phone: new string('P', 30),
            Address: new AddressDto { Line1 = "  1 Main Road  ", City = "  Cairo  ", CountryCode = "EG" },
            DefaultLeadTimeDays: 0,
            IdempotencyKey: new string('K', 100));

        Assert.Empty(SupplierAndPurchaseOrderValidators.ValidateCreateSupplier(request));
    }

    [Fact]
    public void ValidateCreateSupplier_ExplicitNullCountryCodeReturnsFieldErrorWithoutThrowing()
    {
        var address = JsonSerializer.Deserialize<AddressDto>(
            """{"line1":"1 Main Road","city":"Cairo","country_code":null}""",
            ApiJsonOptions) ?? throw new InvalidOperationException("Address JSON did not deserialize.");
        var request = new CreateSupplierRequest(
            "SUP-1", "Supplier", null, null, null, address);

        var error = Assert.Single(SupplierAndPurchaseOrderValidators.ValidateCreateSupplier(request));

        Assert.Equal("address.country_code", error.Field);
    }

    [Fact]
    public void ValidateUpsertSupplierProduct_ReportsSchemaConstraintFields()
    {
        var request = new UpsertSupplierProductRequest(
            Guid.Empty,
            -0.01m,
            SupplierSku: new string('S', 61),
            LeadTimeDaysOverride: -1);

        var fields = SupplierAndPurchaseOrderValidators.ValidateUpsertSupplierProduct(request)
            .Select(error => error.Field)
            .ToArray();

        Assert.Equal(["default_product_uom_id", "unit_cost_entered", "supplier_sku", "lead_time_days_override"], fields);
    }

    [Fact]
    public void ValidateCreatePurchaseOrder_ReportsExactHeaderAndIndexedLineFields()
    {
        var request = new CreatePurchaseOrderRequest(
            Guid.Empty,
            Guid.Empty,
            "1€X",
            AdditionalCosts: -1m,
            Lines:
            [
                new PurchaseOrderLineRequest(
                    Guid.Empty,
                    Guid.Empty,
                    0m,
                    -1m,
                    DiscountAmount: -1m,
                    MinRemainingShelfDays: -1)
            ]);

        var fields = SupplierAndPurchaseOrderValidators.ValidateCreatePurchaseOrder(request)
            .Select(error => error.Field)
            .ToArray();

        Assert.Equal(
            ["supplier_id", "branch_id", "currency_code", "additional_costs", "lines[0].product_id", "lines[0].product_uom_id", "lines[0].entered_ordered_qty", "lines[0].unit_cost_entered", "lines[0].discount_amount", "lines[0].min_remaining_shelf_days"],
            fields);
    }

    [Fact]
    public void ValidateCreatePurchaseOrder_UsesAwayFromZeroCentRoundingForDiscountLimit()
    {
        var valid = new CreatePurchaseOrderRequest(
            Guid.NewGuid(),
            Guid.NewGuid(),
            "EGP",
            Lines: [new PurchaseOrderLineRequest(Guid.NewGuid(), Guid.NewGuid(), 3m, 0.335m, DiscountAmount: 1.01m)]);
        var excessiveDiscount = valid with
        {
            Lines = [new PurchaseOrderLineRequest(Guid.NewGuid(), Guid.NewGuid(), 3m, 0.335m, DiscountAmount: 1.02m)]
        };

        Assert.Empty(SupplierAndPurchaseOrderValidators.ValidateCreatePurchaseOrder(valid));
        var error = Assert.Single(SupplierAndPurchaseOrderValidators.ValidateCreatePurchaseOrder(excessiveDiscount));
        Assert.Equal("lines[0].discount_amount", error.Field);
    }

    [Fact]
    public void ValidatePurchaseOrderPatch_ValidatesLinesOnlyWhenProvidedAndRequiresNonEmptyLines()
    {
        var headerOnly = new PurchaseOrderPatchRequest(ExpectedOn: new DateOnly(2027, 1, 1), AdditionalCosts: 0m);
        var emptyReplacement = new PurchaseOrderPatchRequest(Lines: []);

        Assert.Empty(SupplierAndPurchaseOrderValidators.ValidatePurchaseOrderPatch(headerOnly));
        var error = Assert.Single(SupplierAndPurchaseOrderValidators.ValidatePurchaseOrderPatch(emptyReplacement));
        Assert.Equal("lines", error.Field);
    }

    [Fact]
    public void ValidateQueriesAndCancellation_ReportsExactSnakeCaseFields()
    {
        var query = new PurchaseOrderQueryFilter(
            FromDate: new DateOnly(2027, 2, 1),
            ToDate: new DateOnly(2027, 1, 1),
            Page: 0,
            PageSize: 201);
        var queryFields = SupplierAndPurchaseOrderValidators.ValidatePurchaseOrderQuery(query)
            .Select(error => error.Field)
            .ToArray();
        var cancellation = new CancelPurchaseOrderRequest("  ", new string('N', 501), new string('K', 101));
        var cancellationFields = SupplierAndPurchaseOrderValidators.ValidateCancelPurchaseOrder(cancellation)
            .Select(error => error.Field)
            .ToArray();

        Assert.Equal(["page", "page_size", "from_date"], queryFields);
        Assert.Equal(["reason_code", "note", "idempotency_key"], cancellationFields);
    }

    [Fact]
    public void LiveApiJsonOptions_SerializesSupplierPurchaseOrderAndSummaryWithSnakeCaseNumbersAndStringEnums()
    {
        var supplier = new SupplierDto(
            Guid.NewGuid(), Guid.NewGuid(), "SUP-1", "Supplier", null, null, null,
            new AddressDto { Line1 = "1 Main", City = "Cairo", CountryCode = "EG" },
            7, true, 2, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch);
        var purchaseOrder = new PurchaseOrderDto(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "Main", Guid.NewGuid(), "SUP-1", "Supplier",
            Guid.NewGuid(), "Employee", "PO-1", PurchaseOrderStatus.ORDERED, null, "EGP",
            10.25m, 1.44m, 0.31m, 12m, 0m, 12m, 12m, 0m, 12m, 0m,
            false, PurchaseOrderPaymentStatus.UNPAID, PurchaseOrderCreatedByType.USER, null, 1,
            DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch,
            [new PurchaseOrderLineDto(Guid.NewGuid(), Guid.NewGuid(), "SKU-1", "Product", Guid.NewGuid(), "BOX",
                2m, 10m, 20m, 0m, 0m, 0m, 20m, 5.125m, 0.5125m, 0m, 0.14m, 1.44m, 11.44m, 0.31m, 10,
                4m, true)]);
        var summary = new PurchaseOrderSummaryDto(Guid.NewGuid(), Guid.NewGuid(), 4, 1, 2, 1, 12.31m, "EGP");

        using var supplierJson = JsonDocument.Parse(JsonSerializer.Serialize(supplier, ApiJsonOptions));
        using var orderJson = JsonDocument.Parse(JsonSerializer.Serialize(purchaseOrder, ApiJsonOptions));
        using var summaryJson = JsonDocument.Parse(JsonSerializer.Serialize(summary, ApiJsonOptions));

        Assert.True(supplierJson.RootElement.TryGetProperty("supplier_id", out _));
        Assert.True(supplierJson.RootElement.TryGetProperty("default_lead_time_days", out _));
        Assert.True(supplierJson.RootElement.GetProperty("address").TryGetProperty("country_code", out _));
        Assert.False(supplierJson.RootElement.TryGetProperty("SupplierId", out _));

        var order = orderJson.RootElement;
        Assert.Equal("ORDERED", order.GetProperty("status").GetString());
        Assert.Equal("UNPAID", order.GetProperty("payment_status").GetString());
        Assert.Equal("USER", order.GetProperty("created_by_type").GetString());
        Assert.Equal(JsonValueKind.Number, order.GetProperty("total_amount").ValueKind);
        Assert.Equal(JsonValueKind.Number, order.GetProperty("lines")[0].GetProperty("unit_cost_entered").ValueKind);
        Assert.True(order.TryGetProperty("effective_outstanding_amount", out _));
        Assert.False(order.TryGetProperty("TotalAmount", out _));

        Assert.Equal(JsonValueKind.Number, summaryJson.RootElement.GetProperty("total_unpaid_payable_amount").ValueKind);
        Assert.True(summaryJson.RootElement.TryGetProperty("overdue_expected_count", out _));
    }

    private static JsonSerializerOptions GetApiJsonOptions()
    {
        var field = typeof(DependencyInjection).GetField(
            "ApiJsonSerializerOptions",
            BindingFlags.Static | BindingFlags.NonPublic);
        Assert.NotNull(field);
        var options = field.GetValue(null) as JsonSerializerOptions;
        Assert.NotNull(options);
        return options;
    }
}

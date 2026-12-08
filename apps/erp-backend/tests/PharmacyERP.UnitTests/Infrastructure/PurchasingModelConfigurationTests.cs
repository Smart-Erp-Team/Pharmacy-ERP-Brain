using System.Text.RegularExpressions;
using PharmacyERP.Infrastructure.Persistence.Repositories.Inventory;
using PharmacyERP.Infrastructure.Persistence.Security;
using PharmacyERP.Infrastructure.Persistence.Triggers;

namespace PharmacyERP.UnitTests.Infrastructure;

public class PurchasingModelConfigurationTests
{
    private static readonly Type[] PurchasingEntityTypes =
    {
        typeof(Supplier),
        typeof(SupplierProduct),
        typeof(PurchaseOrder),
        typeof(PurchaseOrderLine),
        typeof(SupplierPayment),
        typeof(VendorReturn),
        typeof(VendorReturnLine)
    };

    private static DbContextOptions<PharmacyDbContext> BuildOptions() =>
        new DbContextOptionsBuilder<PharmacyDbContext>()
            .UseNpgsql("Host=localhost;Database=pharmacy_model_test;Username=test;Password=test")
            .Options;

    private static PharmacyDbContext CreateContext() =>
        new(BuildOptions(), new TenantContext());

    private static IModel BuildDesignTimeModel()
    {
        using var context = CreateContext();
        return context.GetService<IDesignTimeModel>().Model;
    }

    private static IEntityType Entity(IModel model, Type type)
    {
        var entity = model.FindEntityType(type);
        Assert.NotNull(entity);
        return entity;
    }

    private static string[] Names(IEnumerable<IReadOnlyProperty> properties) =>
        properties.Select(property => property.Name).ToArray();

    private static string[] ColumnNames(IEnumerable<IProperty> properties) =>
        properties.Select(property => property.GetColumnName()).ToArray();

    // ---------------------------------------------------------------------
    // Model validation & DbSet exposure
    // ---------------------------------------------------------------------

    [Fact]
    public void FullModel_BuildsAndValidates_AndContainsAllPurchasingEntities()
    {
        using var context = CreateContext();

        var runtimeModel = context.Model;
        var designTimeModel = context.GetService<IDesignTimeModel>().Model;

        foreach (var entityType in PurchasingEntityTypes)
        {
            Assert.NotNull(runtimeModel.FindEntityType(entityType));
            Assert.NotNull(designTimeModel.FindEntityType(entityType));
        }
    }

    [Fact]
    public void DbContext_ExposesAllPurchasingDbSets()
    {
        using var context = CreateContext();

        Assert.Equal(typeof(Supplier), context.Suppliers.EntityType.ClrType);
        Assert.Equal(typeof(SupplierProduct), context.SupplierProducts.EntityType.ClrType);
        Assert.Equal(typeof(PurchaseOrder), context.PurchaseOrders.EntityType.ClrType);
        Assert.Equal(typeof(PurchaseOrderLine), context.PurchaseOrderLines.EntityType.ClrType);
        Assert.Equal(typeof(SupplierPayment), context.SupplierPayments.EntityType.ClrType);
        Assert.Equal(typeof(VendorReturn), context.VendorReturns.EntityType.ClrType);
        Assert.Equal(typeof(VendorReturnLine), context.VendorReturnLines.EntityType.ClrType);
    }

    // ---------------------------------------------------------------------
    // Schemas & table names
    // ---------------------------------------------------------------------

    [Theory]
    [InlineData(typeof(Supplier), "purchasing", "SUPPLIER")]
    [InlineData(typeof(SupplierProduct), "purchasing", "SUPPLIER_PRODUCT")]
    [InlineData(typeof(PurchaseOrder), "purchasing", "PURCHASE_ORDER")]
    [InlineData(typeof(PurchaseOrderLine), "purchasing", "PURCHASE_ORDER_LINE")]
    [InlineData(typeof(SupplierPayment), "purchasing", "SUPPLIER_PAYMENT")]
    [InlineData(typeof(VendorReturn), "purchasing", "VENDOR_RETURN")]
    [InlineData(typeof(VendorReturnLine), "purchasing", "VENDOR_RETURN_LINE")]
    public void PurchasingEntity_MapsToExpectedSchemaAndTable(Type type, string expectedSchema, string expectedTable)
    {
        var entity = Entity(BuildDesignTimeModel(), type);

        Assert.Equal(expectedSchema, entity.GetSchema());
        Assert.Equal(expectedTable, entity.GetTableName());
    }

    // ---------------------------------------------------------------------
    // Primary keys
    // ---------------------------------------------------------------------

    [Theory]
    [InlineData(typeof(Supplier), nameof(Supplier.SupplierId), "supplier_id")]
    [InlineData(typeof(SupplierProduct), nameof(SupplierProduct.SupplierProductId), "supplier_product_id")]
    [InlineData(typeof(PurchaseOrder), nameof(PurchaseOrder.PurchaseOrderId), "purchase_order_id")]
    [InlineData(typeof(PurchaseOrderLine), nameof(PurchaseOrderLine.PoLineId), "po_line_id")]
    [InlineData(typeof(SupplierPayment), nameof(SupplierPayment.SupplierPaymentId), "supplier_payment_id")]
    [InlineData(typeof(VendorReturn), nameof(VendorReturn.VendorReturnId), "vendor_return_id")]
    [InlineData(typeof(VendorReturnLine), nameof(VendorReturnLine.VendorReturnLineId), "vendor_return_line_id")]
    public void PurchasingEntity_HasExpectedPrimaryKeyWithValueGeneratedNever(
        Type type,
        string expectedProperty,
        string expectedColumn)
    {
        var entity = Entity(BuildDesignTimeModel(), type);
        var primaryKey = entity.FindPrimaryKey();

        Assert.NotNull(primaryKey);
        Assert.Equal(new[] { expectedProperty }, Names(primaryKey.Properties));
        Assert.Equal(new[] { expectedColumn }, ColumnNames(primaryKey.Properties));
        Assert.All(primaryKey.Properties, property => Assert.Equal(ValueGenerated.Never, property.ValueGenerated));
    }

    // ---------------------------------------------------------------------
    // Zero shadow properties & strict snake_case columns
    // ---------------------------------------------------------------------

    [Theory]
    [InlineData(typeof(Supplier), 12)]
    [InlineData(typeof(SupplierProduct), 15)]
    [InlineData(typeof(PurchaseOrder), 21)]
    [InlineData(typeof(PurchaseOrderLine), 19)]
    [InlineData(typeof(SupplierPayment), 12)]
    [InlineData(typeof(VendorReturn), 13)]
    [InlineData(typeof(VendorReturnLine), 11)]
    public void PurchasingEntity_HasExactExpectedPropertyCountAndZeroShadowProperties(Type type, int expectedCount)
    {
        var entity = Entity(BuildDesignTimeModel(), type);
        var properties = entity.GetProperties().ToList();

        Assert.Equal(expectedCount, properties.Count);
        Assert.DoesNotContain(properties, property => property.IsShadowProperty());
    }

    [Fact]
    public void AllPurchasingColumns_IncludingSupplierAddress_AreStrictSnakeCase()
    {
        var model = BuildDesignTimeModel();
        var snakeCase = new Regex("^[a-z][a-z0-9]*(_[a-z0-9]+)*$");

        foreach (var type in PurchasingEntityTypes)
        {
            var entity = Entity(model, type);
            foreach (var property in entity.GetProperties())
            {
                var columnName = property.GetColumnName();
                Assert.True(
                    snakeCase.IsMatch(columnName),
                    $"{type.Name}.{property.Name} maps to non-snake_case column '{columnName}'.");
            }

            foreach (var complexProperty in entity.GetComplexProperties())
            {
                foreach (var nestedProperty in complexProperty.ComplexType.GetProperties())
                {
                    var columnName = nestedProperty.GetColumnName();
                    Assert.True(
                        snakeCase.IsMatch(columnName),
                        $"{type.Name}.{complexProperty.Name}.{nestedProperty.Name} maps to non-snake_case column '{columnName}'.");
                }
            }
        }
    }

    // ---------------------------------------------------------------------
    // Columns: names, types, precision, lengths, fixed-length, nullability
    // ---------------------------------------------------------------------

    public static TheoryData<Type, string, string, string, int?, bool, bool> ExpectedColumns => new()
    {
        // Supplier
        { typeof(Supplier), nameof(Supplier.SupplierId), "supplier_id", "uuid", null, false, false },
        { typeof(Supplier), nameof(Supplier.OrganizationId), "organization_id", "uuid", null, false, false },
        { typeof(Supplier), nameof(Supplier.SupplierCode), "supplier_code", "varchar(30)", 30, false, false },
        { typeof(Supplier), nameof(Supplier.LegalName), "legal_name", "varchar(180)", 180, false, false },
        { typeof(Supplier), nameof(Supplier.TaxRegistrationNumber), "tax_registration_number", "varchar(60)", 60, false, true },
        { typeof(Supplier), nameof(Supplier.ContactEmail), "contact_email", "varchar(254)", 254, false, true },
        { typeof(Supplier), nameof(Supplier.Phone), "phone", "varchar(30)", 30, false, true },
        { typeof(Supplier), nameof(Supplier.DefaultLeadTimeDays), "default_lead_time_days", "integer", null, false, false },
        { typeof(Supplier), nameof(Supplier.IsActive), "is_active", "boolean", null, false, false },
        { typeof(Supplier), nameof(Supplier.RowVersion), "row_version", "bigint", null, false, false },
        { typeof(Supplier), nameof(Supplier.CreatedAt), "created_at", "timestamptz", null, false, false },
        { typeof(Supplier), nameof(Supplier.UpdatedAt), "updated_at", "timestamptz", null, false, false },

        // SupplierProduct
        { typeof(SupplierProduct), nameof(SupplierProduct.SupplierProductId), "supplier_product_id", "uuid", null, false, false },
        { typeof(SupplierProduct), nameof(SupplierProduct.OrganizationId), "organization_id", "uuid", null, false, false },
        { typeof(SupplierProduct), nameof(SupplierProduct.SupplierId), "supplier_id", "uuid", null, false, false },
        { typeof(SupplierProduct), nameof(SupplierProduct.ProductId), "product_id", "uuid", null, false, false },
        { typeof(SupplierProduct), nameof(SupplierProduct.DefaultProductUomId), "default_product_uom_id", "uuid", null, false, false },
        { typeof(SupplierProduct), nameof(SupplierProduct.UnitCostEntered), "unit_cost_entered", "numeric(18,4)", null, false, false },
        { typeof(SupplierProduct), nameof(SupplierProduct.LastPurchasedUnitCost), "last_purchased_unit_cost", "numeric(18,4)", null, false, true },
        { typeof(SupplierProduct), nameof(SupplierProduct.LastPurchasedAt), "last_purchased_at", "timestamptz", null, false, true },
        { typeof(SupplierProduct), nameof(SupplierProduct.SupplierSku), "supplier_sku", "varchar(60)", 60, false, true },
        { typeof(SupplierProduct), nameof(SupplierProduct.LeadTimeDaysOverride), "lead_time_days_override", "integer", null, false, true },
        { typeof(SupplierProduct), nameof(SupplierProduct.IsPreferred), "is_preferred", "boolean", null, false, false },
        { typeof(SupplierProduct), nameof(SupplierProduct.IsActive), "is_active", "boolean", null, false, false },
        { typeof(SupplierProduct), nameof(SupplierProduct.RowVersion), "row_version", "bigint", null, false, false },
        { typeof(SupplierProduct), nameof(SupplierProduct.CreatedAt), "created_at", "timestamptz", null, false, false },
        { typeof(SupplierProduct), nameof(SupplierProduct.UpdatedAt), "updated_at", "timestamptz", null, false, false },

        // InventoryTxn receiving metadata
        { typeof(InventoryTxn), nameof(InventoryTxn.SupplierInvoiceNo), "supplier_invoice_no", "varchar(60)", 60, false, true },

        // PurchaseOrder
        { typeof(PurchaseOrder), nameof(PurchaseOrder.PurchaseOrderId), "purchase_order_id", "uuid", null, false, false },
        { typeof(PurchaseOrder), nameof(PurchaseOrder.OrganizationId), "organization_id", "uuid", null, false, false },
        { typeof(PurchaseOrder), nameof(PurchaseOrder.SupplierId), "supplier_id", "uuid", null, false, false },
        { typeof(PurchaseOrder), nameof(PurchaseOrder.BranchId), "branch_id", "uuid", null, false, false },
        { typeof(PurchaseOrder), nameof(PurchaseOrder.CreatedByEmployeeId), "created_by_employee_id", "uuid", null, false, false },
        { typeof(PurchaseOrder), nameof(PurchaseOrder.PoNo), "po_no", "varchar(40)", 40, false, false },
        { typeof(PurchaseOrder), nameof(PurchaseOrder.Status), "status", "varchar(30)", 30, false, false },
        { typeof(PurchaseOrder), nameof(PurchaseOrder.ExpectedOn), "expected_on", "date", null, false, true },
        { typeof(PurchaseOrder), nameof(PurchaseOrder.CurrencyCode), "currency_code", "char(3)", 3, true, false },
        { typeof(PurchaseOrder), nameof(PurchaseOrder.Subtotal), "subtotal", "numeric(18,2)", null, false, false },
        { typeof(PurchaseOrder), nameof(PurchaseOrder.TaxTotal), "tax_total", "numeric(18,2)", null, false, false },
        { typeof(PurchaseOrder), nameof(PurchaseOrder.AdditionalCosts), "additional_costs", "numeric(18,2)", null, false, false },
        { typeof(PurchaseOrder), nameof(PurchaseOrder.TotalAmount), "total_amount", "numeric(18,2)", null, false, false },
        { typeof(PurchaseOrder), nameof(PurchaseOrder.PaidAmount), "paid_amount", "numeric(18,2)", null, false, false },
        { typeof(PurchaseOrder), nameof(PurchaseOrder.PaymentStatus), "payment_status", "varchar(30)", 30, false, false },
        { typeof(PurchaseOrder), nameof(PurchaseOrder.CreatedByType), "created_by_type", "varchar(20)", 20, false, false },
        { typeof(PurchaseOrder), nameof(PurchaseOrder.IdempotencyKey), "idempotency_key", "varchar(100)", 100, false, false },
        { typeof(PurchaseOrder), nameof(PurchaseOrder.OrderedAt), "ordered_at", "timestamptz", null, false, true },
        { typeof(PurchaseOrder), nameof(PurchaseOrder.RowVersion), "row_version", "bigint", null, false, false },
        { typeof(PurchaseOrder), nameof(PurchaseOrder.CreatedAt), "created_at", "timestamptz", null, false, false },
        { typeof(PurchaseOrder), nameof(PurchaseOrder.UpdatedAt), "updated_at", "timestamptz", null, false, false },

        // PurchaseOrderLine
        { typeof(PurchaseOrderLine), nameof(PurchaseOrderLine.PoLineId), "po_line_id", "uuid", null, false, false },
        { typeof(PurchaseOrderLine), nameof(PurchaseOrderLine.OrganizationId), "organization_id", "uuid", null, false, false },
        { typeof(PurchaseOrderLine), nameof(PurchaseOrderLine.PurchaseOrderId), "purchase_order_id", "uuid", null, false, false },
        { typeof(PurchaseOrderLine), nameof(PurchaseOrderLine.ProductId), "product_id", "uuid", null, false, false },
        { typeof(PurchaseOrderLine), nameof(PurchaseOrderLine.ProductUomId), "product_uom_id", "uuid", null, false, false },
        { typeof(PurchaseOrderLine), nameof(PurchaseOrderLine.EnteredOrderedQty), "entered_ordered_qty", "numeric(18,4)", null, false, false },
        { typeof(PurchaseOrderLine), nameof(PurchaseOrderLine.ConversionSnapshot), "conversion_snapshot", "numeric(18,6)", null, false, false },
        { typeof(PurchaseOrderLine), nameof(PurchaseOrderLine.OrderedQtyBase), "ordered_qty_base", "numeric(18,4)", null, false, false },
        { typeof(PurchaseOrderLine), nameof(PurchaseOrderLine.ReceivedQtyBase), "received_qty_base", "numeric(18,4)", null, false, false },
        { typeof(PurchaseOrderLine), nameof(PurchaseOrderLine.RejectedQtyBase), "rejected_qty_base", "numeric(18,4)", null, false, false },
        { typeof(PurchaseOrderLine), nameof(PurchaseOrderLine.CancelledQtyBase), "cancelled_qty_base", "numeric(18,4)", null, false, false },
        { typeof(PurchaseOrderLine), nameof(PurchaseOrderLine.UnitCostEntered), "unit_cost_entered", "numeric(18,4)", null, false, false },
        { typeof(PurchaseOrderLine), nameof(PurchaseOrderLine.UnitCostBase), "unit_cost_base", "numeric(18,4)", null, false, false },
        { typeof(PurchaseOrderLine), nameof(PurchaseOrderLine.DiscountAmount), "discount_amount", "numeric(18,2)", null, false, false },
        { typeof(PurchaseOrderLine), nameof(PurchaseOrderLine.TaxRateSnapshot), "tax_rate_snapshot", "numeric(9,4)", null, false, false },
        { typeof(PurchaseOrderLine), nameof(PurchaseOrderLine.TaxAmount), "tax_amount", "numeric(18,2)", null, false, false },
        { typeof(PurchaseOrderLine), nameof(PurchaseOrderLine.LineTotal), "line_total", "numeric(18,2)", null, false, false },
        { typeof(PurchaseOrderLine), nameof(PurchaseOrderLine.AllocatedAdditionalCost), "allocated_additional_cost", "numeric(18,2)", null, false, false },
        { typeof(PurchaseOrderLine), nameof(PurchaseOrderLine.MinRemainingShelfDays), "min_remaining_shelf_days", "integer", null, false, false },

        // SupplierPayment
        { typeof(SupplierPayment), nameof(SupplierPayment.SupplierPaymentId), "supplier_payment_id", "uuid", null, false, false },
        { typeof(SupplierPayment), nameof(SupplierPayment.OrganizationId), "organization_id", "uuid", null, false, false },
        { typeof(SupplierPayment), nameof(SupplierPayment.SupplierId), "supplier_id", "uuid", null, false, false },
        { typeof(SupplierPayment), nameof(SupplierPayment.PurchaseOrderId), "purchase_order_id", "uuid", null, false, false },
        { typeof(SupplierPayment), nameof(SupplierPayment.RecordedByEmployeeId), "recorded_by_employee_id", "uuid", null, false, false },
        { typeof(SupplierPayment), nameof(SupplierPayment.Amount), "amount", "numeric(18,2)", null, false, false },
        { typeof(SupplierPayment), nameof(SupplierPayment.CurrencyCode), "currency_code", "char(3)", 3, true, false },
        { typeof(SupplierPayment), nameof(SupplierPayment.Method), "method", "varchar(20)", 20, false, false },
        { typeof(SupplierPayment), nameof(SupplierPayment.PaymentReference), "payment_reference", "varchar(100)", 100, false, true },
        { typeof(SupplierPayment), nameof(SupplierPayment.IdempotencyKey), "idempotency_key", "varchar(100)", 100, false, false },
        { typeof(SupplierPayment), nameof(SupplierPayment.PaidAt), "paid_at", "timestamptz", null, false, false },
        { typeof(SupplierPayment), nameof(SupplierPayment.Note), "note", "varchar(250)", 250, false, true },

        // VendorReturn
        { typeof(VendorReturn), nameof(VendorReturn.VendorReturnId), "vendor_return_id", "uuid", null, false, false },
        { typeof(VendorReturn), nameof(VendorReturn.OrganizationId), "organization_id", "uuid", null, false, false },
        { typeof(VendorReturn), nameof(VendorReturn.SupplierId), "supplier_id", "uuid", null, false, false },
        { typeof(VendorReturn), nameof(VendorReturn.BranchId), "branch_id", "uuid", null, false, false },
        { typeof(VendorReturn), nameof(VendorReturn.CreatedByEmployeeId), "created_by_employee_id", "uuid", null, false, false },
        { typeof(VendorReturn), nameof(VendorReturn.ReturnNo), "return_no", "varchar(40)", 40, false, false },
        { typeof(VendorReturn), nameof(VendorReturn.Status), "status", "varchar(20)", 20, false, false },
        { typeof(VendorReturn), nameof(VendorReturn.ReasonCode), "reason_code", "varchar(40)", 40, false, false },
        { typeof(VendorReturn), nameof(VendorReturn.Note), "note", "varchar(500)", 500, false, true },
        { typeof(VendorReturn), nameof(VendorReturn.IdempotencyKey), "idempotency_key", "varchar(100)", 100, false, false },
        { typeof(VendorReturn), nameof(VendorReturn.RowVersion), "row_version", "bigint", null, false, false },
        { typeof(VendorReturn), nameof(VendorReturn.CreatedAt), "created_at", "timestamptz", null, false, false },
        { typeof(VendorReturn), nameof(VendorReturn.PostedAt), "posted_at", "timestamptz", null, false, true },

        // VendorReturnLine
        { typeof(VendorReturnLine), nameof(VendorReturnLine.VendorReturnLineId), "vendor_return_line_id", "uuid", null, false, false },
        { typeof(VendorReturnLine), nameof(VendorReturnLine.OrganizationId), "organization_id", "uuid", null, false, false },
        { typeof(VendorReturnLine), nameof(VendorReturnLine.VendorReturnId), "vendor_return_id", "uuid", null, false, false },
        { typeof(VendorReturnLine), nameof(VendorReturnLine.BranchId), "branch_id", "uuid", null, false, false },
        { typeof(VendorReturnLine), nameof(VendorReturnLine.PurchaseOrderLineId), "purchase_order_line_id", "uuid", null, false, false },
        { typeof(VendorReturnLine), nameof(VendorReturnLine.ProductId), "product_id", "uuid", null, false, false },
        { typeof(VendorReturnLine), nameof(VendorReturnLine.BatchId), "batch_id", "uuid", null, false, false },
        { typeof(VendorReturnLine), nameof(VendorReturnLine.LocationId), "location_id", "uuid", null, false, false },
        { typeof(VendorReturnLine), nameof(VendorReturnLine.QuantityBase), "quantity_base", "numeric(18,4)", null, false, false },
        { typeof(VendorReturnLine), nameof(VendorReturnLine.UnitCostSnapshot), "unit_cost_snapshot", "numeric(18,4)", null, false, false },
        { typeof(VendorReturnLine), nameof(VendorReturnLine.ReasonCode), "reason_code", "varchar(40)", 40, false, false }
    };

    [Theory]
    [MemberData(nameof(ExpectedColumns))]
    public void Column_HasExpectedNameTypeLengthFixedLengthAndNullability(
        Type type,
        string propertyName,
        string columnName,
        string columnType,
        int? maxLength,
        bool isFixedLength,
        bool isNullable)
    {
        var entity = Entity(BuildDesignTimeModel(), type);
        var property = entity.FindProperty(propertyName);

        Assert.NotNull(property);
        Assert.Equal(columnName, property.GetColumnName());
        Assert.Equal(columnType, property.GetColumnType());
        Assert.Equal(maxLength, property.GetMaxLength());
        Assert.Equal(isFixedLength, property.IsFixedLength() ?? false);
        Assert.Equal(isNullable, property.IsNullable);
        Assert.Equal(isNullable, property.IsColumnNullable());
    }

    [Fact]
    public void SupplierAddress_MapsToRequiredComplexPropertyColumns()
    {
        var supplier = Entity(BuildDesignTimeModel(), typeof(Supplier));
        var addressComplex = supplier.FindComplexProperty(nameof(Supplier.Address));

        Assert.NotNull(addressComplex);
        Assert.False(addressComplex.IsNullable);

        var props = addressComplex.ComplexType.GetProperties().ToDictionary(p => p.Name);
        Assert.Equal(6, props.Count);

        Assert.Equal("address_line1", props[nameof(Address.Line1)].GetColumnName());
        Assert.Equal("varchar(200)", props[nameof(Address.Line1)].GetColumnType());
        Assert.False(props[nameof(Address.Line1)].IsNullable);

        Assert.Equal("address_line2", props[nameof(Address.Line2)].GetColumnName());
        Assert.Equal("varchar(200)", props[nameof(Address.Line2)].GetColumnType());
        Assert.True(props[nameof(Address.Line2)].IsNullable);

        Assert.Equal("address_city", props[nameof(Address.City)].GetColumnName());
        Assert.Equal("varchar(100)", props[nameof(Address.City)].GetColumnType());
        Assert.False(props[nameof(Address.City)].IsNullable);

        Assert.Equal("address_region", props[nameof(Address.Region)].GetColumnName());
        Assert.Equal("varchar(100)", props[nameof(Address.Region)].GetColumnType());
        Assert.True(props[nameof(Address.Region)].IsNullable);

        Assert.Equal("address_postal_code", props[nameof(Address.PostalCode)].GetColumnName());
        Assert.Equal("varchar(20)", props[nameof(Address.PostalCode)].GetColumnType());
        Assert.True(props[nameof(Address.PostalCode)].IsNullable);

        Assert.Equal("address_country_code", props[nameof(Address.CountryCode)].GetColumnName());
        Assert.Equal("char(2)", props[nameof(Address.CountryCode)].GetColumnType());
        Assert.False(props[nameof(Address.CountryCode)].IsNullable);
    }

    [Theory]
    [InlineData(typeof(Supplier), nameof(Supplier.RowVersion))]
    [InlineData(typeof(SupplierProduct), nameof(SupplierProduct.RowVersion))]
    [InlineData(typeof(PurchaseOrder), nameof(PurchaseOrder.RowVersion))]
    [InlineData(typeof(VendorReturn), nameof(VendorReturn.RowVersion))]
    public void MutableAggregateRoots_ConfigureRowVersionAsConcurrencyToken(Type type, string propertyName)
    {
        var property = Entity(BuildDesignTimeModel(), type).FindProperty(propertyName);

        Assert.NotNull(property);
        Assert.True(property.IsConcurrencyToken);
    }

    // ---------------------------------------------------------------------
    // Enum string conversions
    // ---------------------------------------------------------------------

    [Theory]
    [InlineData(typeof(PurchaseOrder), nameof(PurchaseOrder.Status))]
    [InlineData(typeof(PurchaseOrder), nameof(PurchaseOrder.PaymentStatus))]
    [InlineData(typeof(PurchaseOrder), nameof(PurchaseOrder.CreatedByType))]
    [InlineData(typeof(SupplierPayment), nameof(SupplierPayment.Method))]
    [InlineData(typeof(VendorReturn), nameof(VendorReturn.Status))]
    public void EnumProperty_ConvertsToStringInPostgreSql(Type type, string propertyName)
    {
        var property = Entity(BuildDesignTimeModel(), type).FindProperty(propertyName);

        Assert.NotNull(property);
        var converter = property.GetTypeMapping().Converter;
        Assert.NotNull(converter);
        Assert.Equal(typeof(string), converter.ProviderClrType);
    }

    // ---------------------------------------------------------------------
    // Composite alternate keys
    // ---------------------------------------------------------------------

    public static TheoryData<Type, string[]> ExpectedAlternateKeys => new()
    {
        { typeof(Supplier), new[] { "OrganizationId", "SupplierId" } },
        { typeof(PurchaseOrder), new[] { "OrganizationId", "PurchaseOrderId" } },
        { typeof(PurchaseOrder), new[] { "OrganizationId", "PurchaseOrderId", "SupplierId" } },
        { typeof(PurchaseOrder), new[] { "OrganizationId", "BranchId", "PurchaseOrderId" } },
        { typeof(PurchaseOrderLine), new[] { "OrganizationId", "PoLineId", "ProductId" } },
        { typeof(PurchaseOrderLine), new[] { "OrganizationId", "PurchaseOrderId", "PoLineId" } },
        { typeof(SupplierPayment), new[] { "OrganizationId", "SupplierPaymentId" } },
        { typeof(VendorReturn), new[] { "OrganizationId", "VendorReturnId", "BranchId" } },
        { typeof(VendorReturn), new[] { "OrganizationId", "BranchId", "VendorReturnId" } },
        { typeof(VendorReturn), new[] { "OrganizationId", "VendorReturnId" } },
        { typeof(VendorReturnLine), new[] { "OrganizationId", "VendorReturnLineId", "ProductId" } },
        { typeof(VendorReturnLine), new[] { "OrganizationId", "VendorReturnLineId", "BranchId", "ProductId", "BatchId", "LocationId" } }
    };

    [Theory]
    [MemberData(nameof(ExpectedAlternateKeys))]
    public void PurchasingEntity_HasExpectedCompositeAlternateKey(Type type, string[] keyProperties)
    {
        var entity = Entity(BuildDesignTimeModel(), type);

        var key = entity.GetKeys()
            .Where(candidate => !candidate.IsPrimaryKey())
            .SingleOrDefault(candidate => Names(candidate.Properties).SequenceEqual(keyProperties));

        Assert.NotNull(key);
    }

    [Theory]
    [InlineData(typeof(Supplier), 1)]
    [InlineData(typeof(SupplierProduct), 0)]
    [InlineData(typeof(PurchaseOrder), 3)]
    [InlineData(typeof(PurchaseOrderLine), 2)]
    [InlineData(typeof(SupplierPayment), 1)]
    [InlineData(typeof(VendorReturn), 3)]
    [InlineData(typeof(VendorReturnLine), 2)]
    public void PurchasingEntity_HasExactAlternateKeyCount(Type type, int expectedCount)
    {
        var entity = Entity(BuildDesignTimeModel(), type);
        Assert.Equal(expectedCount, entity.GetKeys().Count(key => !key.IsPrimaryKey()));
    }

    // ---------------------------------------------------------------------
    // Composite foreign keys & Restrict delete behavior
    // ---------------------------------------------------------------------

    public static TheoryData<Type, Type, string[], string[], bool, string?> ExpectedForeignKeys => new()
    {
        // Supplier
        { typeof(Supplier), typeof(Organization), new[] { "OrganizationId" }, new[] { "OrganizationId" }, true, null },

        // SupplierProduct
        { typeof(SupplierProduct), typeof(Supplier), new[] { "OrganizationId", "SupplierId" }, new[] { "OrganizationId", "SupplierId" }, true, null },
        { typeof(SupplierProduct), typeof(Product), new[] { "OrganizationId", "ProductId" }, new[] { "OrganizationId", "ProductId" }, true, null },
        { typeof(SupplierProduct), typeof(ProductUom), new[] { "OrganizationId", "ProductId", "DefaultProductUomId" }, new[] { "OrganizationId", "ProductId", "ProductUomId" }, true, null },

        // PurchaseOrder
        { typeof(PurchaseOrder), typeof(Supplier), new[] { "OrganizationId", "SupplierId" }, new[] { "OrganizationId", "SupplierId" }, true, null },
        { typeof(PurchaseOrder), typeof(Branch), new[] { "OrganizationId", "BranchId" }, new[] { "OrganizationId", "BranchId" }, true, null },
        { typeof(PurchaseOrder), typeof(Employee), new[] { "OrganizationId", "CreatedByEmployeeId" }, new[] { "OrganizationId", "EmployeeId" }, true, null },

        // PurchaseOrderLine
        { typeof(PurchaseOrderLine), typeof(PurchaseOrder), new[] { "OrganizationId", "PurchaseOrderId" }, new[] { "OrganizationId", "PurchaseOrderId" }, true, nameof(PurchaseOrderLine.PurchaseOrder) },
        { typeof(PurchaseOrderLine), typeof(Product), new[] { "OrganizationId", "ProductId" }, new[] { "OrganizationId", "ProductId" }, true, null },
        { typeof(PurchaseOrderLine), typeof(ProductUom), new[] { "OrganizationId", "ProductId", "ProductUomId" }, new[] { "OrganizationId", "ProductId", "ProductUomId" }, true, null },

        // SupplierPayment
        { typeof(SupplierPayment), typeof(PurchaseOrder), new[] { "OrganizationId", "PurchaseOrderId", "SupplierId" }, new[] { "OrganizationId", "PurchaseOrderId", "SupplierId" }, true, nameof(SupplierPayment.PurchaseOrder) },
        { typeof(SupplierPayment), typeof(Supplier), new[] { "OrganizationId", "SupplierId" }, new[] { "OrganizationId", "SupplierId" }, true, null },
        { typeof(SupplierPayment), typeof(Employee), new[] { "OrganizationId", "RecordedByEmployeeId" }, new[] { "OrganizationId", "EmployeeId" }, true, null },

        // VendorReturn
        { typeof(VendorReturn), typeof(Supplier), new[] { "OrganizationId", "SupplierId" }, new[] { "OrganizationId", "SupplierId" }, true, null },
        { typeof(VendorReturn), typeof(Branch), new[] { "OrganizationId", "BranchId" }, new[] { "OrganizationId", "BranchId" }, true, null },
        { typeof(VendorReturn), typeof(Employee), new[] { "OrganizationId", "CreatedByEmployeeId" }, new[] { "OrganizationId", "EmployeeId" }, true, null },

        // VendorReturnLine
        { typeof(VendorReturnLine), typeof(VendorReturn), new[] { "OrganizationId", "VendorReturnId", "BranchId" }, new[] { "OrganizationId", "VendorReturnId", "BranchId" }, true, nameof(VendorReturnLine.VendorReturn) },
        { typeof(VendorReturnLine), typeof(InventoryLocation), new[] { "OrganizationId", "BranchId", "LocationId" }, new[] { "OrganizationId", "BranchId", "LocationId" }, true, null },
        { typeof(VendorReturnLine), typeof(PurchaseOrderLine), new[] { "OrganizationId", "PurchaseOrderLineId", "ProductId" }, new[] { "OrganizationId", "PoLineId", "ProductId" }, true, null },
        { typeof(VendorReturnLine), typeof(Product), new[] { "OrganizationId", "ProductId" }, new[] { "OrganizationId", "ProductId" }, true, null },
        { typeof(VendorReturnLine), typeof(InventoryBatch), new[] { "OrganizationId", "ProductId", "BatchId" }, new[] { "OrganizationId", "ProductId", "BatchId" }, true, null },

        // Updated InventoryTxn & InventoryTxnLine optional FKs to Purchasing
        { typeof(InventoryTxn), typeof(PurchaseOrder), new[] { "OrganizationId", "BranchId", "PurchaseOrderId" }, new[] { "OrganizationId", "BranchId", "PurchaseOrderId" }, false, null },
        { typeof(InventoryTxn), typeof(VendorReturn), new[] { "OrganizationId", "BranchId", "VendorReturnId" }, new[] { "OrganizationId", "BranchId", "VendorReturnId" }, false, null },
        { typeof(InventoryTxnLine), typeof(PurchaseOrderLine), new[] { "OrganizationId", "PurchaseOrderLineId", "ProductId" }, new[] { "OrganizationId", "PoLineId", "ProductId" }, false, null },
        { typeof(InventoryTxnLine), typeof(VendorReturnLine), new[] { "OrganizationId", "VendorReturnLineId", "BranchId", "ProductId", "BatchId", "LocationId" }, new[] { "OrganizationId", "VendorReturnLineId", "BranchId", "ProductId", "BatchId", "LocationId" }, false, null }
    };

    [Theory]
    [MemberData(nameof(ExpectedForeignKeys))]
    public void PurchasingAndInventoryEntity_HasExpectedCompositeForeignKeyWithRestrictDelete(
        Type dependentType,
        Type principalType,
        string[] dependentProperties,
        string[] principalProperties,
        bool isRequired,
        string? navigationName)
    {
        var entity = Entity(BuildDesignTimeModel(), dependentType);

        var matches = entity.GetForeignKeys()
            .Where(fk =>
                fk.PrincipalEntityType.ClrType == principalType &&
                Names(fk.Properties).SequenceEqual(dependentProperties) &&
                Names(fk.PrincipalKey.Properties).SequenceEqual(principalProperties))
            .ToList();

        var foreignKey = Assert.Single(matches);
        Assert.Equal(DeleteBehavior.Restrict, foreignKey.DeleteBehavior);
        Assert.Equal(isRequired, foreignKey.IsRequired);

        if (principalType != typeof(Organization))
        {
            Assert.False(foreignKey.PrincipalKey.IsPrimaryKey());
        }

        if (navigationName is not null)
        {
            var navigation = entity.FindNavigation(navigationName);
            Assert.NotNull(navigation);
            Assert.Same(foreignKey, navigation.ForeignKey);
        }
    }

    [Theory]
    [InlineData(typeof(Supplier), 1)]
    [InlineData(typeof(SupplierProduct), 3)]
    [InlineData(typeof(PurchaseOrder), 3)]
    [InlineData(typeof(PurchaseOrderLine), 3)]
    [InlineData(typeof(SupplierPayment), 3)]
    [InlineData(typeof(VendorReturn), 3)]
    [InlineData(typeof(VendorReturnLine), 5)]
    [InlineData(typeof(InventoryTxn), 7)]
    [InlineData(typeof(InventoryTxnLine), 8)]
    public void Entity_HasExactForeignKeyCountAndAllRestrict(Type type, int expectedCount)
    {
        var entity = Entity(BuildDesignTimeModel(), type);
        var foreignKeys = entity.GetForeignKeys().ToList();

        Assert.Equal(expectedCount, foreignKeys.Count);
        Assert.All(foreignKeys, fk => Assert.Equal(DeleteBehavior.Restrict, fk.DeleteBehavior));
    }

    // ---------------------------------------------------------------------
    // Indexes (unique, query, named partial filtered)
    // ---------------------------------------------------------------------

    public static TheoryData<Type, string[], bool, string?, string?> ExpectedIndexes => new()
    {
        // Supplier
        { typeof(Supplier), new[] { "OrganizationId", "SupplierCode" }, true, null, null },
        { typeof(Supplier), new[] { "OrganizationId", "TaxRegistrationNumber" }, true, "tax_registration_number IS NOT NULL", null },
        { typeof(Supplier), new[] { "OrganizationId", "IsActive", "LegalName" }, false, null, null },

        // SupplierProduct
        { typeof(SupplierProduct), new[] { "OrganizationId", "SupplierId", "ProductId" }, true, null, null },
        { typeof(SupplierProduct), new[] { "OrganizationId", "ProductId", "IsActive", "IsPreferred" }, false, null, null },

        // PurchaseOrder
        { typeof(PurchaseOrder), new[] { "OrganizationId", "PoNo" }, true, null, null },
        { typeof(PurchaseOrder), new[] { "OrganizationId", "IdempotencyKey" }, true, null, null },
        { typeof(PurchaseOrder), new[] { "OrganizationId", "BranchId", "Status", "CreatedAt" }, false, null, null },
        { typeof(PurchaseOrder), new[] { "OrganizationId", "SupplierId", "Status" }, false, null, null },
        { typeof(PurchaseOrder), new[] { "OrganizationId", "UpdatedAt", "PurchaseOrderId" }, false, null, null },

        // PurchaseOrderLine
        { typeof(PurchaseOrderLine), new[] { "OrganizationId", "ProductId", "ProductUomId" }, false, null, null },

        // SupplierPayment
        { typeof(SupplierPayment), new[] { "OrganizationId", "IdempotencyKey" }, true, null, null },
        { typeof(SupplierPayment), new[] { "OrganizationId", "SupplierId", "PaidAt" }, false, null, null },
        { typeof(SupplierPayment), new[] { "OrganizationId", "PurchaseOrderId", "PaidAt" }, false, null, null },

        // VendorReturn
        { typeof(VendorReturn), new[] { "OrganizationId", "BranchId", "ReturnNo" }, true, null, null },
        { typeof(VendorReturn), new[] { "OrganizationId", "BranchId", "IdempotencyKey" }, true, null, null },
        { typeof(VendorReturn), new[] { "OrganizationId", "BranchId", "Status", "CreatedAt" }, false, null, null },
        { typeof(VendorReturn), new[] { "OrganizationId", "SupplierId", "CreatedAt" }, false, null, null },

        // Updated InventoryTxn: partial unique index on VENDOR_RETURN_OUT only
        { typeof(InventoryTxn), new[] { "OrganizationId", "VendorReturnId" }, true, "transaction_type = 'VENDOR_RETURN_OUT' AND vendor_return_id IS NOT NULL", "IX_INVENTORY_TXN_org_vendor_return_out" }
    };

    [Theory]
    [MemberData(nameof(ExpectedIndexes))]
    public void PurchasingAndInventoryEntity_HasExpectedIndexAndFilter(
        Type type,
        string[] properties,
        bool isUnique,
        string? expectedFilter,
        string? expectedDatabaseName)
    {
        var entity = Entity(BuildDesignTimeModel(), type);

        var matches = entity.GetIndexes()
            .Where(index =>
                Names(index.Properties).SequenceEqual(properties) &&
                index.IsUnique == isUnique &&
                index.GetFilter() == expectedFilter)
            .ToList();

        var index = Assert.Single(matches);

        if (expectedDatabaseName is not null)
        {
            Assert.Equal(expectedDatabaseName, index.GetDatabaseName());
        }
    }

    [Fact]
    public void InventoryTxn_DoesNotEnforceUniqueIndexOnPurchaseOrderId_SoPartialReceiptsAreAllowed()
    {
        var entity = Entity(BuildDesignTimeModel(), typeof(InventoryTxn));
        var uniquePoIndexes = entity.GetIndexes()
            .Where(index => index.IsUnique && index.Properties.Any(p => p.Name == nameof(InventoryTxn.PurchaseOrderId)))
            .ToList();

        Assert.Empty(uniquePoIndexes);
    }

    // ---------------------------------------------------------------------
    // Check constraints
    // ---------------------------------------------------------------------

    public static TheoryData<Type, string, string> ExpectedCheckConstraints => new()
    {
        { typeof(Supplier), "CK_SUPPLIER_default_lead_time_days", "default_lead_time_days >= 0" },
        { typeof(SupplierProduct), "CK_SUPPLIER_PRODUCT_unit_cost_entered", "unit_cost_entered >= 0" },
        { typeof(SupplierProduct), "CK_SUPPLIER_PRODUCT_last_purchased_unit_cost", "last_purchased_unit_cost IS NULL OR last_purchased_unit_cost >= 0" },
        { typeof(SupplierProduct), "CK_SUPPLIER_PRODUCT_lead_time_days_override", "lead_time_days_override IS NULL OR lead_time_days_override >= 0" },

        { typeof(PurchaseOrder), "CK_PURCHASE_ORDER_status", "status IN ('DRAFT', 'APPROVED', 'ORDERED', 'PARTIALLY_RECEIVED', 'RECEIVED', 'CLOSED', 'CANCELLED')" },
        { typeof(PurchaseOrder), "CK_PURCHASE_ORDER_payment_status", "payment_status IN ('UNPAID', 'PARTIALLY_PAID', 'PAID')" },
        { typeof(PurchaseOrder), "CK_PURCHASE_ORDER_created_by_type", "created_by_type IN ('USER', 'AI_ASSISTED')" },
        { typeof(PurchaseOrder), "CK_PURCHASE_ORDER_amounts", "subtotal >= 0 AND tax_total >= 0 AND additional_costs >= 0 AND total_amount >= 0 AND paid_amount >= 0 AND paid_amount <= total_amount" },

        { typeof(PurchaseOrderLine), "CK_PURCHASE_ORDER_LINE_positive_quantities", "entered_ordered_qty > 0 AND conversion_snapshot > 0 AND ordered_qty_base > 0" },
        { typeof(PurchaseOrderLine), "CK_PURCHASE_ORDER_LINE_progress_quantities", "received_qty_base >= 0 AND rejected_qty_base >= 0 AND cancelled_qty_base >= 0 AND received_qty_base + cancelled_qty_base <= ordered_qty_base" },
        { typeof(PurchaseOrderLine), "CK_PURCHASE_ORDER_LINE_nonnegative_amounts", "unit_cost_entered >= 0 AND unit_cost_base >= 0 AND discount_amount >= 0 AND tax_amount >= 0 AND line_total >= 0 AND allocated_additional_cost >= 0" },
        { typeof(PurchaseOrderLine), "CK_PURCHASE_ORDER_LINE_tax_rate_range", "tax_rate_snapshot >= 0 AND tax_rate_snapshot <= 1" },
        { typeof(PurchaseOrderLine), "CK_PURCHASE_ORDER_LINE_min_shelf_days", "min_remaining_shelf_days >= 0" },

        { typeof(SupplierPayment), "CK_SUPPLIER_PAYMENT_amount", "amount > 0" },
        { typeof(SupplierPayment), "CK_SUPPLIER_PAYMENT_method", "method IN ('CASH')" },

        { typeof(VendorReturn), "CK_VENDOR_RETURN_status", "status IN ('DRAFT', 'POSTED', 'CANCELLED')" },

        { typeof(VendorReturnLine), "CK_VENDOR_RETURN_LINE_amounts", "quantity_base > 0 AND unit_cost_snapshot >= 0" }
    };

    [Theory]
    [MemberData(nameof(ExpectedCheckConstraints))]
    public void PurchasingEntity_HasExpectedCheckConstraint(Type type, string constraintName, string expectedSql)
    {
        var entity = Entity(BuildDesignTimeModel(), type);
        var constraint = entity.GetCheckConstraints().SingleOrDefault(item => item.Name == constraintName);

        Assert.NotNull(constraint);
        Assert.Equal(expectedSql, constraint.Sql);
    }

    [Theory]
    [InlineData(typeof(Supplier), 1)]
    [InlineData(typeof(SupplierProduct), 3)]
    [InlineData(typeof(PurchaseOrder), 4)]
    [InlineData(typeof(PurchaseOrderLine), 5)]
    [InlineData(typeof(SupplierPayment), 2)]
    [InlineData(typeof(VendorReturn), 1)]
    [InlineData(typeof(VendorReturnLine), 1)]
    public void PurchasingEntity_HasExactCheckConstraintCount(Type type, int expectedCount)
    {
        var entity = Entity(BuildDesignTimeModel(), type);
        Assert.Equal(expectedCount, entity.GetCheckConstraints().Count());
    }

    // ---------------------------------------------------------------------
    // Tenant global query filter, SQL translation & Security SQL registry
    // ---------------------------------------------------------------------

    [Theory]
    [InlineData(typeof(Supplier))]
    [InlineData(typeof(SupplierProduct))]
    [InlineData(typeof(PurchaseOrder))]
    [InlineData(typeof(PurchaseOrderLine))]
    [InlineData(typeof(SupplierPayment))]
    [InlineData(typeof(VendorReturn))]
    [InlineData(typeof(VendorReturnLine))]
    public void PurchasingEntity_HasDynamicTenantQueryFilter(Type type)
    {
        using var context = CreateContext();
        var entity = Entity(context.Model, type);

        var filters = entity.GetDeclaredQueryFilters();

        Assert.NotEmpty(filters);
        Assert.Contains(filters, filter =>
            filter.Expression is not null &&
            filter.Expression.ToString().Contains("OrganizationId", StringComparison.Ordinal));
    }

    [Fact]
    public void PurchasingDbSetQueries_TranslateWithOrganizationIdPredicate_WhenTenantIsBound()
    {
        var tenantContext = new TenantContext();
        tenantContext.SetTenant(Guid.NewGuid());
        using var context = new PharmacyDbContext(BuildOptions(), tenantContext);

        var queries = new[]
        {
            context.Suppliers.ToQueryString(),
            context.SupplierProducts.ToQueryString(),
            context.PurchaseOrders.ToQueryString(),
            context.PurchaseOrderLines.ToQueryString(),
            context.SupplierPayments.ToQueryString(),
            context.VendorReturns.ToQueryString(),
            context.VendorReturnLines.ToQueryString()
        };

        Assert.All(queries, sql =>
        {
            Assert.True(
                sql.Contains("WHERE", StringComparison.Ordinal) &&
                sql.Contains(".organization_id =", StringComparison.Ordinal),
                $"Expected tenant organization_id filter in SQL:{Environment.NewLine}{sql}");
        });
    }

    [Fact]
    public void SecurityAndTriggerSql_IncludesAllStage3TablesAndConstraints()
    {
        Assert.Equal(7, RlsAndAuditProtectionSql.Stage3TenantBoundTables.Count);
        Assert.Equal(38, RlsAndAuditProtectionSql.TenantBoundTables.Count);

        var stage3RlsSql = RlsAndAuditProtectionSql.GenerateStage3RlsSql();
        foreach (var (_, table) in RlsAndAuditProtectionSql.Stage3TenantBoundTables)
        {
            Assert.Contains($"purchasing.\"{table}\"", stage3RlsSql, StringComparison.Ordinal);
        }

        Assert.Contains("GRANT SELECT, INSERT, UPDATE, DELETE ON purchasing.\"SUPPLIER_PRODUCT\" TO erp_app;", DatabaseRoleSecuritySql.GenerateAppRoleGrantsSql(), StringComparison.Ordinal);

        Assert.Contains("REVOKE UPDATE, DELETE ON purchasing.\"SUPPLIER_PAYMENT\" FROM erp_app;", DatabaseRoleSecuritySql.GenerateAppRoleGrantsSql(), StringComparison.Ordinal);
        Assert.Contains("CREATE SCHEMA IF NOT EXISTS purchasing AUTHORIZATION erp_migrator;", DatabaseRoleSecuritySql.GenerateRoleProvisioningTemplateSql(), StringComparison.Ordinal);

        Assert.Contains("trg_prevent_supplier_payment_mutation", PurchasingImmutabilityAndSourceConstraintSql.CreateFunctionsAndTriggersSql, StringComparison.Ordinal);
        Assert.Contains("trg_prevent_posted_vendor_return_mutation", PurchasingImmutabilityAndSourceConstraintSql.CreateFunctionsAndTriggersSql, StringComparison.Ordinal);
        Assert.Contains("trg_prevent_posted_vendor_return_line_mutation", PurchasingImmutabilityAndSourceConstraintSql.CreateFunctionsAndTriggersSql, StringComparison.Ordinal);
        Assert.Contains("trg_prevent_post_commit_vendor_return_line_insert", PurchasingImmutabilityAndSourceConstraintSql.CreateFunctionsAndTriggersSql, StringComparison.Ordinal);
        Assert.Contains("trg_verify_purchasing_txn_line_source_ownership", PurchasingImmutabilityAndSourceConstraintSql.CreateFunctionsAndTriggersSql, StringComparison.Ordinal);
        Assert.Contains("trg_verify_vendor_return_line_po_ownership", PurchasingImmutabilityAndSourceConstraintSql.CreateFunctionsAndTriggersSql, StringComparison.Ordinal);
    }

    [Fact]
    public void GeneratedCreateScript_ContainsAllPurchasingDdlFragments()
    {
        using var context = CreateContext();
        var script = context.Database.GenerateCreateScript();

        var expectedFragments = new[]
        {
            "CREATE TABLE purchasing.\"SUPPLIER\"",
            "CREATE TABLE purchasing.\"SUPPLIER_PRODUCT\"",
            "CREATE TABLE purchasing.\"PURCHASE_ORDER\"",
            "CREATE TABLE purchasing.\"PURCHASE_ORDER_LINE\"",
            "CREATE TABLE purchasing.\"SUPPLIER_PAYMENT\"",
            "CREATE TABLE purchasing.\"VENDOR_RETURN\"",
            "CREATE TABLE purchasing.\"VENDOR_RETURN_LINE\"",

            "CONSTRAINT \"CK_SUPPLIER_default_lead_time_days\" CHECK (default_lead_time_days >= 0)",
            "CONSTRAINT \"CK_PURCHASE_ORDER_status\" CHECK (status IN ('DRAFT', 'APPROVED', 'ORDERED', 'PARTIALLY_RECEIVED', 'RECEIVED', 'CLOSED', 'CANCELLED'))",
            "CONSTRAINT \"CK_PURCHASE_ORDER_payment_status\" CHECK (payment_status IN ('UNPAID', 'PARTIALLY_PAID', 'PAID'))",
            "CONSTRAINT \"CK_PURCHASE_ORDER_created_by_type\" CHECK (created_by_type IN ('USER', 'AI_ASSISTED'))",
            "CONSTRAINT \"CK_PURCHASE_ORDER_amounts\"",
            "CONSTRAINT \"CK_PURCHASE_ORDER_LINE_progress_quantities\"",
            "CONSTRAINT \"CK_SUPPLIER_PAYMENT_amount\" CHECK (amount > 0)",
            "CONSTRAINT \"CK_SUPPLIER_PAYMENT_method\" CHECK (method IN ('CASH'))",
            "CONSTRAINT \"CK_VENDOR_RETURN_status\" CHECK (status IN ('DRAFT', 'POSTED', 'CANCELLED'))",
            "CONSTRAINT \"CK_VENDOR_RETURN_LINE_amounts\" CHECK (quantity_base > 0 AND unit_cost_snapshot >= 0)",

            "CREATE UNIQUE INDEX \"IX_SUPPLIER_organization_id_tax_registration_number\" ON purchasing.\"SUPPLIER\" (organization_id, tax_registration_number) WHERE tax_registration_number IS NOT NULL",
            "CREATE UNIQUE INDEX \"IX_INVENTORY_TXN_org_vendor_return_out\" ON inventory.\"INVENTORY_TXN\" (organization_id, vendor_return_id) WHERE transaction_type = 'VENDOR_RETURN_OUT' AND vendor_return_id IS NOT NULL",

            "FOREIGN KEY (organization_id, branch_id, purchase_order_id) REFERENCES purchasing.\"PURCHASE_ORDER\" (organization_id, branch_id, purchase_order_id) ON DELETE RESTRICT",
            "FOREIGN KEY (organization_id, branch_id, vendor_return_id) REFERENCES purchasing.\"VENDOR_RETURN\" (organization_id, branch_id, vendor_return_id) ON DELETE RESTRICT",
            "FOREIGN KEY (organization_id, purchase_order_line_id, product_id) REFERENCES purchasing.\"PURCHASE_ORDER_LINE\" (organization_id, po_line_id, product_id) ON DELETE RESTRICT",
            "FOREIGN KEY (organization_id, vendor_return_line_id, branch_id, product_id, batch_id, location_id) REFERENCES purchasing.\"VENDOR_RETURN_LINE\" (organization_id, vendor_return_line_id, branch_id, product_id, batch_id, location_id) ON DELETE RESTRICT"
        };

        foreach (var fragment in expectedFragments)
        {
            Assert.Contains(fragment, script, StringComparison.Ordinal);
        }
    }

    // ---------------------------------------------------------------------
    // ProductInventoryUsageChecker Stage 3 Purchasing guards
    // ---------------------------------------------------------------------

    [Fact]
    public async Task ProductInventoryUsageChecker_GuardsNonCancelledPurchaseOrdersAndVendorReturns_AndIgnoresCancelled()
    {
        var orgId = Guid.NewGuid();
        var branchId = Guid.NewGuid();
        var employeeId = Guid.NewGuid();
        var supplierId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var locationId = Guid.NewGuid();
        var batchId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;

        var tenant = new TenantContext();
        tenant.SetTenant(orgId);

        var options = new DbContextOptionsBuilder<PharmacyDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;

        await using var db = new PharmacyDbContext(options, tenant);
        var product = Product.Create(
            orgId,
            Guid.NewGuid(),
            "SKU-CHK-1",
            null,
            "Check Product",
            null,
            null,
            "TAB",
            0m,
            null,
            false,
            0,
            new[]
            {
                new InitialUomDefinition("TAB", "Tablet", 1m, 10m, true, true, true),
                new InitialUomDefinition("BOX", "Box", 10m, 95m, false, true, true),
                new InitialUomDefinition("CTN", "Carton", 100m, 900m, false, true, true)
            },
            productId);
        var baseUomId = product.Uoms.Single(u => u.UomCode == "TAB").ProductUomId;
        var packUomId = product.Uoms.Single(u => u.UomCode == "BOX").ProductUomId;
        var unusedUomId = product.Uoms.Single(u => u.UomCode == "CTN").ProductUomId;
        db.Products.Add(product);

        // 1. Cancelled PO line must NOT block product or pack UOM deletion/editing.
        var cancelledPoId = Guid.NewGuid();
        var cancelledPoLine = PurchaseOrderLine.Create(orgId, cancelledPoId, productId, packUomId, 1m, 10m, 50m);
        var cancelledPo = PurchaseOrder.CreateDraft(orgId, supplierId, branchId, employeeId, "PO-CAN", "EGP", 0m, "idem-can", new[] { cancelledPoLine }, null, PurchaseOrderCreatedByType.USER, now, cancelledPoId);
        cancelledPo.CancelPreOrder(now);
        db.PurchaseOrders.Add(cancelledPo);

        // 2. Cancelled VendorReturn line must NOT block product or UOM.
        var cancelledVrId = Guid.NewGuid();
        var cancelledVr = VendorReturn.CreateDraft(orgId, supplierId, branchId, employeeId, "VR-CAN", "DAMAGED", "idem-vr-can", null, now, cancelledVrId);
        cancelledVr.AddLine(VendorReturnLine.Create(orgId, cancelledVrId, branchId, cancelledPoLine.PoLineId, productId, batchId, locationId, 1m, "DAMAGED", 5m));
        cancelledVr.Cancel();
        db.VendorReturns.Add(cancelledVr);

        await db.SaveChangesAsync();

        var checker = new ProductInventoryUsageChecker(db);
        Assert.False(await checker.HasAnyStockOrPostedHistoryForProductAsync(orgId, productId));
        Assert.False(await checker.HasAnyStockOrDocumentReferenceForUomAsync(orgId, productId, baseUomId));
        Assert.False(await checker.HasAnyStockOrDocumentReferenceForUomAsync(orgId, productId, packUomId));
        Assert.False(await checker.HasAnyStockOrDocumentReferenceForUomAsync(orgId, productId, unusedUomId));

        // 3. Active DRAFT PO line referencing packUomId blocks product and packUomId, but NOT unusedUomId.
        var activePoId = Guid.NewGuid();
        var activePoLine = PurchaseOrderLine.Create(orgId, activePoId, productId, packUomId, 2m, 10m, 50m);
        var activePo = PurchaseOrder.CreateDraft(orgId, supplierId, branchId, employeeId, "PO-ACT", "EGP", 0m, "idem-act", new[] { activePoLine }, null, PurchaseOrderCreatedByType.USER, now, activePoId);
        db.PurchaseOrders.Add(activePo);
        await db.SaveChangesAsync();

        Assert.True(await checker.HasAnyStockOrPostedHistoryForProductAsync(orgId, productId));
        Assert.True(await checker.HasAnyStockOrDocumentReferenceForUomAsync(orgId, productId, packUomId));
        Assert.False(await checker.HasAnyStockOrDocumentReferenceForUomAsync(orgId, productId, unusedUomId));

        // 4. Cancel active PO so PO check becomes false, then add DRAFT VendorReturnLine -> blocks product & baseUomId & packUomId (source PO line UOM).
        activePo.CancelPreOrder(now);
        var activeVrId = Guid.NewGuid();
        var activeVr = VendorReturn.CreateDraft(orgId, supplierId, branchId, employeeId, "VR-ACT", "EXPIRED", "idem-vr-act", null, now, activeVrId);
        activeVr.AddLine(VendorReturnLine.Create(orgId, activeVrId, branchId, activePoLine.PoLineId, productId, batchId, locationId, 5m, "EXPIRED", 5m));
        db.VendorReturns.Add(activeVr);
        await db.SaveChangesAsync();

        Assert.True(await checker.HasAnyStockOrPostedHistoryForProductAsync(orgId, productId));
        Assert.True(await checker.HasAnyStockOrDocumentReferenceForUomAsync(orgId, productId, baseUomId));
        Assert.True(await checker.HasAnyStockOrDocumentReferenceForUomAsync(orgId, productId, packUomId));
        Assert.False(await checker.HasAnyStockOrDocumentReferenceForUomAsync(orgId, productId, unusedUomId));

        // 5. Cancel active VR, then test SupplierProduct: inactive must NOT block, active blocks product & its DefaultProductUomId only.
        activeVr.Cancel();
        var inactiveSp = SupplierProduct.Create(orgId, supplierId, productId, unusedUomId, 800m, isActive: false, createdAt: now);
        db.SupplierProducts.Add(inactiveSp);
        await db.SaveChangesAsync();

        Assert.False(await checker.HasAnyStockOrPostedHistoryForProductAsync(orgId, productId));
        Assert.False(await checker.HasAnyStockOrDocumentReferenceForUomAsync(orgId, productId, unusedUomId));

        inactiveSp.SetActive(true, now.AddMinutes(1));
        await db.SaveChangesAsync();

        Assert.True(await checker.HasAnyStockOrPostedHistoryForProductAsync(orgId, productId));
        Assert.True(await checker.HasAnyStockOrDocumentReferenceForUomAsync(orgId, productId, unusedUomId));
        Assert.False(await checker.HasAnyStockOrDocumentReferenceForUomAsync(orgId, productId, packUomId));
    }
}

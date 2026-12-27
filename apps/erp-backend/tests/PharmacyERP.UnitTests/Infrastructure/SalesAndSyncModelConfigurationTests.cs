using System.Text.RegularExpressions;
using PharmacyERP.Infrastructure.Persistence.Security;

namespace PharmacyERP.UnitTests.Infrastructure;

public class SalesAndSyncModelConfigurationTests
{
    private static readonly Type[] NewSalesAndSyncEntityTypes =
    {
        typeof(SalesOrder),
        typeof(SalesOrderLine),
        typeof(SalesInvoice),
        typeof(SalesInvoiceLine),
        typeof(SalesPayment),
        typeof(SalesReturn),
        typeof(SalesReturnLine),
        typeof(SalesRefund),
        typeof(SyncOutbox),
        typeof(SyncInbox),
        typeof(SyncBranchCursor)
    };

    private static readonly Type[] UpdatedStage1EntityTypes =
    {
        typeof(InventoryTxn),
        typeof(InventoryTxnLine),
        typeof(BranchEnrollment)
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
    public void FullModel_BuildsAndValidates_AndContainsAllSalesAndSyncEntities()
    {
        using var context = CreateContext();

        var runtimeModel = context.Model;
        var designTimeModel = context.GetService<IDesignTimeModel>().Model;

        foreach (var entityType in NewSalesAndSyncEntityTypes)
        {
            Assert.NotNull(runtimeModel.FindEntityType(entityType));
            Assert.NotNull(designTimeModel.FindEntityType(entityType));
        }
    }

    [Fact]
    public void DbContext_ExposesAllSalesAndSyncDbSets()
    {
        using var context = CreateContext();

        Assert.Equal(typeof(SalesOrder), context.SalesOrders.EntityType.ClrType);
        Assert.Equal(typeof(SalesOrderLine), context.SalesOrderLines.EntityType.ClrType);
        Assert.Equal(typeof(SalesInvoice), context.SalesInvoices.EntityType.ClrType);
        Assert.Equal(typeof(SalesInvoiceLine), context.SalesInvoiceLines.EntityType.ClrType);
        Assert.Equal(typeof(SalesPayment), context.SalesPayments.EntityType.ClrType);
        Assert.Equal(typeof(SalesReturn), context.SalesReturns.EntityType.ClrType);
        Assert.Equal(typeof(SalesReturnLine), context.SalesReturnLines.EntityType.ClrType);
        Assert.Equal(typeof(SalesRefund), context.SalesRefunds.EntityType.ClrType);
        Assert.Equal(typeof(SyncOutbox), context.SyncOutboxes.EntityType.ClrType);
        Assert.Equal(typeof(SyncInbox), context.SyncInboxes.EntityType.ClrType);
        Assert.Equal(typeof(SyncBranchCursor), context.SyncBranchCursors.EntityType.ClrType);
    }

    // ---------------------------------------------------------------------
    // Schemas & table names
    // ---------------------------------------------------------------------

    [Theory]
    [InlineData(typeof(SalesOrder), "sales", "SALES_ORDER")]
    [InlineData(typeof(SalesOrderLine), "sales", "SALES_ORDER_LINE")]
    [InlineData(typeof(SalesInvoice), "sales", "SALES_INVOICE")]
    [InlineData(typeof(SalesInvoiceLine), "sales", "SALES_INVOICE_LINE")]
    [InlineData(typeof(SalesPayment), "sales", "SALES_PAYMENT")]
    [InlineData(typeof(SalesReturn), "sales", "SALES_RETURN")]
    [InlineData(typeof(SalesReturnLine), "sales", "SALES_RETURN_LINE")]
    [InlineData(typeof(SalesRefund), "sales", "SALES_REFUND")]
    [InlineData(typeof(SyncOutbox), "integration", "SYNC_OUTBOX")]
    [InlineData(typeof(SyncInbox), "integration", "SYNC_INBOX")]
    [InlineData(typeof(SyncBranchCursor), "integration", "SYNC_BRANCH_CURSOR")]
    public void SalesAndSyncEntity_MapsToExpectedSchemaAndTable(Type type, string expectedSchema, string expectedTable)
    {
        var entity = Entity(BuildDesignTimeModel(), type);

        Assert.Equal(expectedSchema, entity.GetSchema());
        Assert.Equal(expectedTable, entity.GetTableName());
    }

    // ---------------------------------------------------------------------
    // Primary keys
    // ---------------------------------------------------------------------

    [Theory]
    [InlineData(typeof(SalesOrder), new[] { nameof(SalesOrder.SalesOrderId) }, new[] { "sales_order_id" })]
    [InlineData(typeof(SalesOrderLine), new[] { nameof(SalesOrderLine.OrderLineId) }, new[] { "order_line_id" })]
    [InlineData(typeof(SalesInvoice), new[] { nameof(SalesInvoice.InvoiceId) }, new[] { "invoice_id" })]
    [InlineData(typeof(SalesInvoiceLine), new[] { nameof(SalesInvoiceLine.InvoiceLineId) }, new[] { "invoice_line_id" })]
    [InlineData(typeof(SalesPayment), new[] { nameof(SalesPayment.PaymentId) }, new[] { "payment_id" })]
    [InlineData(typeof(SalesReturn), new[] { nameof(SalesReturn.ReturnId) }, new[] { "return_id" })]
    [InlineData(typeof(SalesReturnLine), new[] { nameof(SalesReturnLine.ReturnLineId) }, new[] { "return_line_id" })]
    [InlineData(typeof(SalesRefund), new[] { nameof(SalesRefund.RefundId) }, new[] { "refund_id" })]
    [InlineData(typeof(SyncOutbox), new[] { nameof(SyncOutbox.OperationId) }, new[] { "operation_id" })]
    [InlineData(typeof(SyncInbox), new[] { nameof(SyncInbox.OperationId) }, new[] { "operation_id" })]
    [InlineData(typeof(SyncBranchCursor), new[] { nameof(SyncBranchCursor.OrganizationId), nameof(SyncBranchCursor.BranchId) }, new[] { "organization_id", "branch_id" })]
    public void SalesAndSyncEntity_HasExpectedPrimaryKeyWithValueGeneratedNever(
        Type type,
        string[] expectedProperties,
        string[] expectedColumns)
    {
        var entity = Entity(BuildDesignTimeModel(), type);
        var primaryKey = entity.FindPrimaryKey();

        Assert.NotNull(primaryKey);
        Assert.Equal(expectedProperties, Names(primaryKey.Properties));
        Assert.Equal(expectedColumns, ColumnNames(primaryKey.Properties));
        Assert.All(primaryKey.Properties, property => Assert.Equal(ValueGenerated.Never, property.ValueGenerated));
    }

    // ---------------------------------------------------------------------
    // Zero shadow properties & snake_case columns
    // ---------------------------------------------------------------------

    [Theory]
    [InlineData(typeof(SalesOrder), 11)]
    [InlineData(typeof(SalesOrderLine), 15)]
    [InlineData(typeof(SalesInvoice), 17)]
    [InlineData(typeof(SalesInvoiceLine), 16)]
    [InlineData(typeof(SalesPayment), 12)]
    [InlineData(typeof(SalesReturn), 13)]
    [InlineData(typeof(SalesReturnLine), 12)]
    [InlineData(typeof(SalesRefund), 10)]
    [InlineData(typeof(SyncOutbox), 14)]
    [InlineData(typeof(SyncInbox), 14)]
    [InlineData(typeof(SyncBranchCursor), 5)]
    [InlineData(typeof(InventoryTxn), 18)]
    [InlineData(typeof(InventoryTxnLine), 16)]
    [InlineData(typeof(BranchEnrollment), 11)]
    public void Entity_HasExactExpectedPropertyCountAndZeroShadowProperties(Type type, int expectedCount)
    {
        var entity = Entity(BuildDesignTimeModel(), type);
        var properties = entity.GetProperties().ToList();

        Assert.Equal(expectedCount, properties.Count);
        Assert.DoesNotContain(properties, property => property.IsShadowProperty());
    }

    [Fact]
    public void AllSalesSyncAndUpdatedStage1Columns_AreStrictSnakeCase()
    {
        var model = BuildDesignTimeModel();
        var snakeCase = new Regex("^[a-z][a-z0-9]*(_[a-z0-9]+)*$");

        foreach (var type in NewSalesAndSyncEntityTypes.Concat(UpdatedStage1EntityTypes))
        {
            foreach (var property in Entity(model, type).GetProperties())
            {
                var columnName = property.GetColumnName();
                Assert.True(
                    snakeCase.IsMatch(columnName),
                    $"{type.Name}.{property.Name} maps to non-snake_case column '{columnName}'.");
            }
        }
    }

    // ---------------------------------------------------------------------
    // Columns: names, types, precision, lengths, fixed-length, nullability
    // ---------------------------------------------------------------------

    public static TheoryData<Type, string, string, string, int?, bool, bool> ExpectedColumns => new()
    {
        // SalesOrder
        { typeof(SalesOrder), nameof(SalesOrder.SalesOrderId), "sales_order_id", "uuid", null, false, false },
        { typeof(SalesOrder), nameof(SalesOrder.OrganizationId), "organization_id", "uuid", null, false, false },
        { typeof(SalesOrder), nameof(SalesOrder.BranchId), "branch_id", "uuid", null, false, false },
        { typeof(SalesOrder), nameof(SalesOrder.CreatedByEmployeeId), "created_by_employee_id", "uuid", null, false, false },
        { typeof(SalesOrder), nameof(SalesOrder.OrderNo), "order_no", "varchar(40)", 40, false, false },
        { typeof(SalesOrder), nameof(SalesOrder.Channel), "channel", "varchar(20)", 20, false, false },
        { typeof(SalesOrder), nameof(SalesOrder.OrderStatus), "order_status", "varchar(20)", 20, false, false },
        { typeof(SalesOrder), nameof(SalesOrder.CurrencyCode), "currency_code", "char(3)", 3, true, false },
        { typeof(SalesOrder), nameof(SalesOrder.IdempotencyKey), "idempotency_key", "varchar(100)", 100, false, false },
        { typeof(SalesOrder), nameof(SalesOrder.CreatedAt), "created_at", "timestamptz", null, false, false },
        { typeof(SalesOrder), nameof(SalesOrder.CompletedAt), "completed_at", "timestamptz", null, false, true },

        // SalesOrderLine
        { typeof(SalesOrderLine), nameof(SalesOrderLine.OrderLineId), "order_line_id", "uuid", null, false, false },
        { typeof(SalesOrderLine), nameof(SalesOrderLine.OrganizationId), "organization_id", "uuid", null, false, false },
        { typeof(SalesOrderLine), nameof(SalesOrderLine.SalesOrderId), "sales_order_id", "uuid", null, false, false },
        { typeof(SalesOrderLine), nameof(SalesOrderLine.ProductId), "product_id", "uuid", null, false, false },
        { typeof(SalesOrderLine), nameof(SalesOrderLine.ProductUomId), "product_uom_id", "uuid", null, false, false },
        { typeof(SalesOrderLine), nameof(SalesOrderLine.EnteredQty), "entered_qty", "numeric(18,4)", null, false, false },
        { typeof(SalesOrderLine), nameof(SalesOrderLine.ConversionSnapshot), "conversion_snapshot", "numeric(18,6)", null, false, false },
        { typeof(SalesOrderLine), nameof(SalesOrderLine.QuantityBase), "quantity_base", "numeric(18,4)", null, false, false },
        { typeof(SalesOrderLine), nameof(SalesOrderLine.UnitPriceSnapshot), "unit_price_snapshot", "numeric(18,4)", null, false, false },
        { typeof(SalesOrderLine), nameof(SalesOrderLine.DiscountAmount), "discount_amount", "numeric(18,2)", null, false, false },
        { typeof(SalesOrderLine), nameof(SalesOrderLine.TaxRateSnapshot), "tax_rate_snapshot", "numeric(9,4)", null, false, false },
        { typeof(SalesOrderLine), nameof(SalesOrderLine.TaxAmountSnapshot), "tax_amount_snapshot", "numeric(18,2)", null, false, false },
        { typeof(SalesOrderLine), nameof(SalesOrderLine.LineTotal), "line_total", "numeric(18,2)", null, false, false },
        { typeof(SalesOrderLine), nameof(SalesOrderLine.CreatedAt), "created_at", "timestamptz", null, false, false },
        { typeof(SalesOrderLine), nameof(SalesOrderLine.UpdatedAt), "updated_at", "timestamptz", null, false, false },

        // SalesInvoice
        { typeof(SalesInvoice), nameof(SalesInvoice.InvoiceId), "invoice_id", "uuid", null, false, false },
        { typeof(SalesInvoice), nameof(SalesInvoice.OrganizationId), "organization_id", "uuid", null, false, false },
        { typeof(SalesInvoice), nameof(SalesInvoice.BranchId), "branch_id", "uuid", null, false, false },
        { typeof(SalesInvoice), nameof(SalesInvoice.SalesOrderId), "sales_order_id", "uuid", null, false, false },
        { typeof(SalesInvoice), nameof(SalesInvoice.InvoiceNo), "invoice_no", "varchar(40)", 40, false, false },
        { typeof(SalesInvoice), nameof(SalesInvoice.Status), "status", "varchar(20)", 20, false, false },
        { typeof(SalesInvoice), nameof(SalesInvoice.CurrencyCode), "currency_code", "char(3)", 3, true, false },
        { typeof(SalesInvoice), nameof(SalesInvoice.Subtotal), "subtotal", "numeric(18,2)", null, false, false },
        { typeof(SalesInvoice), nameof(SalesInvoice.DiscountTotal), "discount_total", "numeric(18,2)", null, false, false },
        { typeof(SalesInvoice), nameof(SalesInvoice.TaxTotal), "tax_total", "numeric(18,2)", null, false, false },
        { typeof(SalesInvoice), nameof(SalesInvoice.GrandTotal), "grand_total", "numeric(18,2)", null, false, false },
        { typeof(SalesInvoice), nameof(SalesInvoice.PaidAmount), "paid_amount", "numeric(18,2)", null, false, false },
        { typeof(SalesInvoice), nameof(SalesInvoice.RefundedAmount), "refunded_amount", "numeric(18,2)", null, false, false },
        { typeof(SalesInvoice), nameof(SalesInvoice.PaymentStatus), "payment_status", "varchar(30)", 30, false, false },
        { typeof(SalesInvoice), nameof(SalesInvoice.IssuedAt), "issued_at", "timestamptz", null, false, false },
        { typeof(SalesInvoice), nameof(SalesInvoice.CreatedAt), "created_at", "timestamptz", null, false, false },
        { typeof(SalesInvoice), nameof(SalesInvoice.UpdatedAt), "updated_at", "timestamptz", null, false, false },

        // SalesInvoiceLine
        { typeof(SalesInvoiceLine), nameof(SalesInvoiceLine.InvoiceLineId), "invoice_line_id", "uuid", null, false, false },
        { typeof(SalesInvoiceLine), nameof(SalesInvoiceLine.OrganizationId), "organization_id", "uuid", null, false, false },
        { typeof(SalesInvoiceLine), nameof(SalesInvoiceLine.InvoiceId), "invoice_id", "uuid", null, false, false },
        { typeof(SalesInvoiceLine), nameof(SalesInvoiceLine.SourceOrderLineId), "source_order_line_id", "uuid", null, false, false },
        { typeof(SalesInvoiceLine), nameof(SalesInvoiceLine.ProductId), "product_id", "uuid", null, false, false },
        { typeof(SalesInvoiceLine), nameof(SalesInvoiceLine.ProductUomId), "product_uom_id", "uuid", null, false, false },
        { typeof(SalesInvoiceLine), nameof(SalesInvoiceLine.EnteredQty), "entered_qty", "numeric(18,4)", null, false, false },
        { typeof(SalesInvoiceLine), nameof(SalesInvoiceLine.ConversionSnapshot), "conversion_snapshot", "numeric(18,6)", null, false, false },
        { typeof(SalesInvoiceLine), nameof(SalesInvoiceLine.QuantityBase), "quantity_base", "numeric(18,4)", null, false, false },
        { typeof(SalesInvoiceLine), nameof(SalesInvoiceLine.UnitPriceSnapshot), "unit_price_snapshot", "numeric(18,4)", null, false, false },
        { typeof(SalesInvoiceLine), nameof(SalesInvoiceLine.DiscountAmount), "discount_amount", "numeric(18,2)", null, false, false },
        { typeof(SalesInvoiceLine), nameof(SalesInvoiceLine.TaxRateSnapshot), "tax_rate_snapshot", "numeric(9,4)", null, false, false },
        { typeof(SalesInvoiceLine), nameof(SalesInvoiceLine.TaxAmount), "tax_amount", "numeric(18,2)", null, false, false },
        { typeof(SalesInvoiceLine), nameof(SalesInvoiceLine.NetAmount), "net_amount", "numeric(18,2)", null, false, false },
        { typeof(SalesInvoiceLine), nameof(SalesInvoiceLine.LineTotal), "line_total", "numeric(18,2)", null, false, false },
        { typeof(SalesInvoiceLine), nameof(SalesInvoiceLine.UnitCostSnapshot), "unit_cost_snapshot", "numeric(18,4)", null, false, false },

        // SalesPayment
        { typeof(SalesPayment), nameof(SalesPayment.PaymentId), "payment_id", "uuid", null, false, false },
        { typeof(SalesPayment), nameof(SalesPayment.OrganizationId), "organization_id", "uuid", null, false, false },
        { typeof(SalesPayment), nameof(SalesPayment.BranchId), "branch_id", "uuid", null, false, false },
        { typeof(SalesPayment), nameof(SalesPayment.InvoiceId), "invoice_id", "uuid", null, false, false },
        { typeof(SalesPayment), nameof(SalesPayment.ReceivedByEmployeeId), "received_by_employee_id", "uuid", null, false, false },
        { typeof(SalesPayment), nameof(SalesPayment.AmountDue), "amount_due", "numeric(18,2)", null, false, false },
        { typeof(SalesPayment), nameof(SalesPayment.CashTenderedAmount), "cash_tendered_amount", "numeric(18,2)", null, false, false },
        { typeof(SalesPayment), nameof(SalesPayment.ChangeAmount), "change_amount", "numeric(18,2)", null, false, false },
        { typeof(SalesPayment), nameof(SalesPayment.Method), "method", "varchar(20)", 20, false, false },
        { typeof(SalesPayment), nameof(SalesPayment.IdempotencyKey), "idempotency_key", "varchar(100)", 100, false, false },
        { typeof(SalesPayment), nameof(SalesPayment.PaidAt), "paid_at", "timestamptz", null, false, false },
        { typeof(SalesPayment), nameof(SalesPayment.Note), "note", "varchar(500)", 500, false, true },

        // SalesReturn
        { typeof(SalesReturn), nameof(SalesReturn.ReturnId), "return_id", "uuid", null, false, false },
        { typeof(SalesReturn), nameof(SalesReturn.OrganizationId), "organization_id", "uuid", null, false, false },
        { typeof(SalesReturn), nameof(SalesReturn.InvoiceId), "invoice_id", "uuid", null, false, false },
        { typeof(SalesReturn), nameof(SalesReturn.BranchId), "branch_id", "uuid", null, false, false },
        { typeof(SalesReturn), nameof(SalesReturn.ReceivedByEmployeeId), "received_by_employee_id", "uuid", null, false, false },
        { typeof(SalesReturn), nameof(SalesReturn.ApprovedByEmployeeId), "approved_by_employee_id", "uuid", null, false, true },
        { typeof(SalesReturn), nameof(SalesReturn.ReturnNo), "return_no", "varchar(40)", 40, false, false },
        { typeof(SalesReturn), nameof(SalesReturn.Status), "status", "varchar(20)", 20, false, false },
        { typeof(SalesReturn), nameof(SalesReturn.ReasonCode), "reason_code", "varchar(40)", 40, false, false },
        { typeof(SalesReturn), nameof(SalesReturn.RefundAmount), "refund_amount", "numeric(18,2)", null, false, false },
        { typeof(SalesReturn), nameof(SalesReturn.RefundStatus), "refund_status", "varchar(30)", 30, false, false },
        { typeof(SalesReturn), nameof(SalesReturn.IdempotencyKey), "idempotency_key", "varchar(100)", 100, false, false },
        { typeof(SalesReturn), nameof(SalesReturn.ReceivedAt), "received_at", "timestamptz", null, false, false },

        // SalesReturnLine
        { typeof(SalesReturnLine), nameof(SalesReturnLine.ReturnLineId), "return_line_id", "uuid", null, false, false },
        { typeof(SalesReturnLine), nameof(SalesReturnLine.OrganizationId), "organization_id", "uuid", null, false, false },
        { typeof(SalesReturnLine), nameof(SalesReturnLine.ReturnId), "return_id", "uuid", null, false, false },
        { typeof(SalesReturnLine), nameof(SalesReturnLine.InvoiceId), "invoice_id", "uuid", null, false, false },
        { typeof(SalesReturnLine), nameof(SalesReturnLine.BranchId), "branch_id", "uuid", null, false, false },
        { typeof(SalesReturnLine), nameof(SalesReturnLine.InvoiceLineId), "invoice_line_id", "uuid", null, false, false },
        { typeof(SalesReturnLine), nameof(SalesReturnLine.ProductId), "product_id", "uuid", null, false, false },
        { typeof(SalesReturnLine), nameof(SalesReturnLine.BatchId), "batch_id", "uuid", null, false, false },
        { typeof(SalesReturnLine), nameof(SalesReturnLine.DestinationLocationId), "destination_location_id", "uuid", null, false, false },
        { typeof(SalesReturnLine), nameof(SalesReturnLine.QuantityBase), "quantity_base", "numeric(18,4)", null, false, false },
        { typeof(SalesReturnLine), nameof(SalesReturnLine.RefundAmount), "refund_amount", "numeric(18,2)", null, false, false },
        { typeof(SalesReturnLine), nameof(SalesReturnLine.Disposition), "disposition", "varchar(20)", 20, false, false },

        // SalesRefund
        { typeof(SalesRefund), nameof(SalesRefund.RefundId), "refund_id", "uuid", null, false, false },
        { typeof(SalesRefund), nameof(SalesRefund.OrganizationId), "organization_id", "uuid", null, false, false },
        { typeof(SalesRefund), nameof(SalesRefund.BranchId), "branch_id", "uuid", null, false, false },
        { typeof(SalesRefund), nameof(SalesRefund.SalesReturnId), "sales_return_id", "uuid", null, false, false },
        { typeof(SalesRefund), nameof(SalesRefund.InvoiceId), "invoice_id", "uuid", null, false, false },
        { typeof(SalesRefund), nameof(SalesRefund.ProcessedByEmployeeId), "processed_by_employee_id", "uuid", null, false, false },
        { typeof(SalesRefund), nameof(SalesRefund.Amount), "amount", "numeric(18,2)", null, false, false },
        { typeof(SalesRefund), nameof(SalesRefund.Method), "method", "varchar(20)", 20, false, false },
        { typeof(SalesRefund), nameof(SalesRefund.IdempotencyKey), "idempotency_key", "varchar(100)", 100, false, false },
        { typeof(SalesRefund), nameof(SalesRefund.RefundedAt), "refunded_at", "timestamptz", null, false, false },

        // SyncOutbox
        { typeof(SyncOutbox), nameof(SyncOutbox.OperationId), "operation_id", "uuid", null, false, false },
        { typeof(SyncOutbox), nameof(SyncOutbox.OrganizationId), "organization_id", "uuid", null, false, false },
        { typeof(SyncOutbox), nameof(SyncOutbox.BranchId), "branch_id", "uuid", null, false, false },
        { typeof(SyncOutbox), nameof(SyncOutbox.OperationType), "operation_type", "varchar(50)", 50, false, false },
        { typeof(SyncOutbox), nameof(SyncOutbox.AggregateId), "aggregate_id", "uuid", null, false, false },
        { typeof(SyncOutbox), nameof(SyncOutbox.BranchSequence), "branch_sequence", "bigint", null, false, false },
        { typeof(SyncOutbox), nameof(SyncOutbox.PayloadVersion), "payload_version", "integer", null, false, false },
        { typeof(SyncOutbox), nameof(SyncOutbox.PayloadHash), "payload_hash", "char(64)", 64, true, false },
        { typeof(SyncOutbox), nameof(SyncOutbox.Payload), "payload", "jsonb", null, false, false },
        { typeof(SyncOutbox), nameof(SyncOutbox.CreatedAt), "created_at", "timestamptz", null, false, false },
        { typeof(SyncOutbox), nameof(SyncOutbox.SyncedAt), "synced_at", "timestamptz", null, false, true },
        { typeof(SyncOutbox), nameof(SyncOutbox.ParkedAt), "parked_at", "timestamptz", null, false, true },
        { typeof(SyncOutbox), nameof(SyncOutbox.RetryCount), "retry_count", "integer", null, false, false },
        { typeof(SyncOutbox), nameof(SyncOutbox.LastError), "last_error", "varchar(500)", 500, false, true },

        // SyncInbox
        { typeof(SyncInbox), nameof(SyncInbox.OperationId), "operation_id", "uuid", null, false, false },
        { typeof(SyncInbox), nameof(SyncInbox.OrganizationId), "organization_id", "uuid", null, false, false },
        { typeof(SyncInbox), nameof(SyncInbox.BranchId), "branch_id", "uuid", null, false, false },
        { typeof(SyncInbox), nameof(SyncInbox.ProcessingStatus), "processing_status", "varchar(30)", 30, false, false },
        { typeof(SyncInbox), nameof(SyncInbox.ReceivedAt), "received_at", "timestamptz", null, false, false },
        { typeof(SyncInbox), nameof(SyncInbox.BranchSequence), "branch_sequence", "bigint", null, false, false },
        { typeof(SyncInbox), nameof(SyncInbox.PayloadVersion), "payload_version", "integer", null, false, false },
        { typeof(SyncInbox), nameof(SyncInbox.PayloadHash), "payload_hash", "char(64)", 64, true, false },
        { typeof(SyncInbox), nameof(SyncInbox.Payload), "payload", "jsonb", null, false, false },
        { typeof(SyncInbox), nameof(SyncInbox.ResultCode), "result_code", "varchar(30)", 30, false, true },
        { typeof(SyncInbox), nameof(SyncInbox.ParkedAt), "parked_at", "timestamptz", null, false, true },
        { typeof(SyncInbox), nameof(SyncInbox.AutoParked), "auto_parked", "boolean", null, false, false },
        { typeof(SyncInbox), nameof(SyncInbox.DependencyKeys), "dependency_keys", "text[]", null, false, false },
        { typeof(SyncInbox), nameof(SyncInbox.IsDependencyOpaque), "is_dependency_opaque", "boolean", null, false, false },

        // SyncBranchCursor
        { typeof(SyncBranchCursor), nameof(SyncBranchCursor.OrganizationId), "organization_id", "uuid", null, false, false },
        { typeof(SyncBranchCursor), nameof(SyncBranchCursor.BranchId), "branch_id", "uuid", null, false, false },
        { typeof(SyncBranchCursor), nameof(SyncBranchCursor.LastIssuedSequence), "last_issued_sequence", "bigint", null, false, false },
        { typeof(SyncBranchCursor), nameof(SyncBranchCursor.LastAppliedSequence), "last_applied_sequence", "bigint", null, false, false },
        { typeof(SyncBranchCursor), nameof(SyncBranchCursor.LastAppliedCloudCursor), "last_applied_cloud_cursor", "varchar(500)", 500, false, false },

        // Updated Stage 1: BranchEnrollment runtime credential + sliding-refresh grace columns
        { typeof(BranchEnrollment), nameof(BranchEnrollment.RuntimeCredentialHash), "runtime_credential_hash", "bytea", null, false, true },
        { typeof(BranchEnrollment), nameof(BranchEnrollment.RuntimeCredentialExpiresAt), "runtime_credential_expires_at", "timestamptz", null, false, true },
        { typeof(BranchEnrollment), nameof(BranchEnrollment.PreviousRuntimeCredentialHash), "previous_runtime_credential_hash", "bytea", null, false, true },
        { typeof(BranchEnrollment), nameof(BranchEnrollment.PreviousRuntimeCredentialExpiresAt), "previous_runtime_credential_expires_at", "timestamptz", null, false, true }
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
    public void SyncColumns_HaveExpectedDatabaseDefaults()
    {
        var model = BuildDesignTimeModel();

        var outbox = Entity(model, typeof(SyncOutbox));
        Assert.Equal(0, outbox.FindProperty(nameof(SyncOutbox.RetryCount))!.GetDefaultValue());

        var cursor = Entity(model, typeof(SyncBranchCursor));
        Assert.Equal(0L, cursor.FindProperty(nameof(SyncBranchCursor.LastIssuedSequence))!.GetDefaultValue());
        Assert.Equal(0L, cursor.FindProperty(nameof(SyncBranchCursor.LastAppliedSequence))!.GetDefaultValue());
        Assert.Equal(string.Empty, cursor.FindProperty(nameof(SyncBranchCursor.LastAppliedCloudCursor))!.GetDefaultValue());
    }

    // ---------------------------------------------------------------------
    // Enum string conversions
    // ---------------------------------------------------------------------

    [Theory]
    [InlineData(typeof(SalesOrder), nameof(SalesOrder.Channel))]
    [InlineData(typeof(SalesOrder), nameof(SalesOrder.OrderStatus))]
    [InlineData(typeof(SalesInvoice), nameof(SalesInvoice.Status))]
    [InlineData(typeof(SalesInvoice), nameof(SalesInvoice.PaymentStatus))]
    [InlineData(typeof(SalesPayment), nameof(SalesPayment.Method))]
    [InlineData(typeof(SalesReturn), nameof(SalesReturn.Status))]
    [InlineData(typeof(SalesReturn), nameof(SalesReturn.RefundStatus))]
    [InlineData(typeof(SalesReturnLine), nameof(SalesReturnLine.Disposition))]
    [InlineData(typeof(SalesRefund), nameof(SalesRefund.Method))]
    [InlineData(typeof(SyncOutbox), nameof(SyncOutbox.OperationType))]
    [InlineData(typeof(SyncInbox), nameof(SyncInbox.ProcessingStatus))]
    [InlineData(typeof(SyncInbox), nameof(SyncInbox.ResultCode))]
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
        { typeof(SalesOrder), new[] { "OrganizationId", "SalesOrderId" } },
        { typeof(SalesOrder), new[] { "OrganizationId", "BranchId", "SalesOrderId" } },
        { typeof(SalesOrderLine), new[] { "OrganizationId", "OrderLineId", "ProductId" } },
        { typeof(SalesInvoice), new[] { "OrganizationId", "InvoiceId" } },
        { typeof(SalesInvoice), new[] { "OrganizationId", "BranchId", "InvoiceId" } },
        { typeof(SalesInvoiceLine), new[] { "OrganizationId", "InvoiceId", "InvoiceLineId", "ProductId" } },
        { typeof(SalesPayment), new[] { "OrganizationId", "PaymentId" } },
        { typeof(SalesReturn), new[] { "OrganizationId", "ReturnId", "BranchId", "InvoiceId" } },
        { typeof(SalesReturn), new[] { "OrganizationId", "BranchId", "ReturnId" } },
        { typeof(SalesReturnLine), new[] { "OrganizationId", "ReturnLineId", "BranchId", "ProductId", "BatchId", "DestinationLocationId" } },
        { typeof(SalesRefund), new[] { "OrganizationId", "RefundId" } }
    };

    [Theory]
    [MemberData(nameof(ExpectedAlternateKeys))]
    public void SalesEntity_HasExpectedCompositeAlternateKey(Type type, string[] keyProperties)
    {
        var entity = Entity(BuildDesignTimeModel(), type);

        var key = entity.GetKeys()
            .Where(candidate => !candidate.IsPrimaryKey())
            .SingleOrDefault(candidate => Names(candidate.Properties).SequenceEqual(keyProperties));

        Assert.NotNull(key);
    }

    [Theory]
    [InlineData(typeof(SalesOrder), 2)]
    [InlineData(typeof(SalesOrderLine), 1)]
    [InlineData(typeof(SalesInvoice), 2)]
    [InlineData(typeof(SalesInvoiceLine), 1)]
    [InlineData(typeof(SalesPayment), 1)]
    [InlineData(typeof(SalesReturn), 2)]
    [InlineData(typeof(SalesReturnLine), 1)]
    [InlineData(typeof(SalesRefund), 1)]
    [InlineData(typeof(SyncOutbox), 0)]
    [InlineData(typeof(SyncInbox), 1)]
    [InlineData(typeof(SyncBranchCursor), 0)]
    public void Entity_HasExactAlternateKeyCount(Type type, int expectedCount)
    {
        var entity = Entity(BuildDesignTimeModel(), type);
        Assert.Equal(expectedCount, entity.GetKeys().Count(key => !key.IsPrimaryKey()));
    }

    // ---------------------------------------------------------------------
    // Composite foreign keys & Restrict delete behavior
    // ---------------------------------------------------------------------

    public static TheoryData<Type, Type, string[], string[], bool, string?> ExpectedForeignKeys => new()
    {
        // SalesOrder
        { typeof(SalesOrder), typeof(Branch), new[] { "OrganizationId", "BranchId" }, new[] { "OrganizationId", "BranchId" }, true, null },
        { typeof(SalesOrder), typeof(Employee), new[] { "OrganizationId", "CreatedByEmployeeId" }, new[] { "OrganizationId", "EmployeeId" }, true, null },

        // SalesOrderLine
        { typeof(SalesOrderLine), typeof(SalesOrder), new[] { "OrganizationId", "SalesOrderId" }, new[] { "OrganizationId", "SalesOrderId" }, true, nameof(SalesOrderLine.SalesOrder) },
        { typeof(SalesOrderLine), typeof(Product), new[] { "OrganizationId", "ProductId" }, new[] { "OrganizationId", "ProductId" }, true, null },
        { typeof(SalesOrderLine), typeof(ProductUom), new[] { "OrganizationId", "ProductId", "ProductUomId" }, new[] { "OrganizationId", "ProductId", "ProductUomId" }, true, null },

        // SalesInvoice
        { typeof(SalesInvoice), typeof(SalesOrder), new[] { "OrganizationId", "BranchId", "SalesOrderId" }, new[] { "OrganizationId", "BranchId", "SalesOrderId" }, true, nameof(SalesInvoice.SalesOrder) },
        { typeof(SalesInvoice), typeof(Branch), new[] { "OrganizationId", "BranchId" }, new[] { "OrganizationId", "BranchId" }, true, null },

        // SalesInvoiceLine
        { typeof(SalesInvoiceLine), typeof(SalesInvoice), new[] { "OrganizationId", "InvoiceId" }, new[] { "OrganizationId", "InvoiceId" }, true, nameof(SalesInvoiceLine.Invoice) },
        { typeof(SalesInvoiceLine), typeof(SalesOrderLine), new[] { "OrganizationId", "SourceOrderLineId", "ProductId" }, new[] { "OrganizationId", "OrderLineId", "ProductId" }, true, null },
        { typeof(SalesInvoiceLine), typeof(ProductUom), new[] { "OrganizationId", "ProductId", "ProductUomId" }, new[] { "OrganizationId", "ProductId", "ProductUomId" }, true, null },

        // SalesPayment
        { typeof(SalesPayment), typeof(SalesInvoice), new[] { "OrganizationId", "BranchId", "InvoiceId" }, new[] { "OrganizationId", "BranchId", "InvoiceId" }, true, nameof(SalesPayment.Invoice) },
        { typeof(SalesPayment), typeof(Employee), new[] { "OrganizationId", "ReceivedByEmployeeId" }, new[] { "OrganizationId", "EmployeeId" }, true, null },

        // SalesReturn
        { typeof(SalesReturn), typeof(SalesInvoice), new[] { "OrganizationId", "BranchId", "InvoiceId" }, new[] { "OrganizationId", "BranchId", "InvoiceId" }, true, nameof(SalesReturn.Invoice) },
        { typeof(SalesReturn), typeof(Employee), new[] { "OrganizationId", "ReceivedByEmployeeId" }, new[] { "OrganizationId", "EmployeeId" }, true, null },
        { typeof(SalesReturn), typeof(Employee), new[] { "OrganizationId", "ApprovedByEmployeeId" }, new[] { "OrganizationId", "EmployeeId" }, false, null },

        // SalesReturnLine
        { typeof(SalesReturnLine), typeof(SalesReturn), new[] { "OrganizationId", "ReturnId", "BranchId", "InvoiceId" }, new[] { "OrganizationId", "ReturnId", "BranchId", "InvoiceId" }, true, nameof(SalesReturnLine.SalesReturn) },
        { typeof(SalesReturnLine), typeof(SalesInvoiceLine), new[] { "OrganizationId", "InvoiceId", "InvoiceLineId", "ProductId" }, new[] { "OrganizationId", "InvoiceId", "InvoiceLineId", "ProductId" }, true, nameof(SalesReturnLine.InvoiceLine) },
        { typeof(SalesReturnLine), typeof(InventoryBatch), new[] { "OrganizationId", "ProductId", "BatchId" }, new[] { "OrganizationId", "ProductId", "BatchId" }, true, null },
        { typeof(SalesReturnLine), typeof(InventoryLocation), new[] { "OrganizationId", "BranchId", "DestinationLocationId" }, new[] { "OrganizationId", "BranchId", "LocationId" }, true, null },

        // SalesRefund (explicitly verifies SalesRefund.Invoice navigation uses composite FK without shadow FK)
        { typeof(SalesRefund), typeof(SalesReturn), new[] { "OrganizationId", "SalesReturnId", "BranchId", "InvoiceId" }, new[] { "OrganizationId", "ReturnId", "BranchId", "InvoiceId" }, true, nameof(SalesRefund.SalesReturn) },
        { typeof(SalesRefund), typeof(SalesInvoice), new[] { "OrganizationId", "BranchId", "InvoiceId" }, new[] { "OrganizationId", "BranchId", "InvoiceId" }, true, nameof(SalesRefund.Invoice) },
        { typeof(SalesRefund), typeof(Employee), new[] { "OrganizationId", "ProcessedByEmployeeId" }, new[] { "OrganizationId", "EmployeeId" }, true, null },

        // Sync entities
        { typeof(SyncOutbox), typeof(Branch), new[] { "OrganizationId", "BranchId" }, new[] { "OrganizationId", "BranchId" }, true, null },
        { typeof(SyncInbox), typeof(Branch), new[] { "OrganizationId", "BranchId" }, new[] { "OrganizationId", "BranchId" }, true, null },
        { typeof(SyncBranchCursor), typeof(Branch), new[] { "OrganizationId", "BranchId" }, new[] { "OrganizationId", "BranchId" }, true, null },

        // Updated Stage 1 inventory ledger FKs to Sales
        { typeof(InventoryTxn), typeof(SalesOrder), new[] { "OrganizationId", "BranchId", "SalesOrderId" }, new[] { "OrganizationId", "BranchId", "SalesOrderId" }, false, null },
        { typeof(InventoryTxn), typeof(SalesReturn), new[] { "OrganizationId", "BranchId", "SalesReturnId" }, new[] { "OrganizationId", "BranchId", "ReturnId" }, false, null },
        { typeof(InventoryTxnLine), typeof(SalesOrderLine), new[] { "OrganizationId", "SalesOrderLineId", "ProductId" }, new[] { "OrganizationId", "OrderLineId", "ProductId" }, false, null },
        { typeof(InventoryTxnLine), typeof(SalesReturnLine), new[] { "OrganizationId", "SalesReturnLineId", "BranchId", "ProductId", "BatchId", "LocationId" }, new[] { "OrganizationId", "ReturnLineId", "BranchId", "ProductId", "BatchId", "DestinationLocationId" }, false, null }
    };

    [Theory]
    [MemberData(nameof(ExpectedForeignKeys))]
    public void Entity_HasExpectedCompositeForeignKeyWithRestrictDelete(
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
        Assert.False(foreignKey.PrincipalKey.IsPrimaryKey());

        if (navigationName is not null)
        {
            var navigation = entity.FindNavigation(navigationName);
            Assert.NotNull(navigation);
            Assert.Same(foreignKey, navigation.ForeignKey);
        }
    }

    [Theory]
    [InlineData(typeof(SalesOrder), 2)]
    [InlineData(typeof(SalesOrderLine), 3)]
    [InlineData(typeof(SalesInvoice), 2)]
    [InlineData(typeof(SalesInvoiceLine), 3)]
    [InlineData(typeof(SalesPayment), 2)]
    [InlineData(typeof(SalesReturn), 3)]
    [InlineData(typeof(SalesReturnLine), 4)]
    [InlineData(typeof(SalesRefund), 3)]
    [InlineData(typeof(SyncOutbox), 1)]
    [InlineData(typeof(SyncInbox), 1)]
    [InlineData(typeof(SyncBranchCursor), 1)]
    [InlineData(typeof(InventoryTxn), 7)]
    [InlineData(typeof(InventoryTxnLine), 8)]
    public void Entity_HasExactForeignKeyCountAndAllRestrict(Type type, int expectedCount)
    {
        var entity = Entity(BuildDesignTimeModel(), type);
        var foreignKeys = entity.GetForeignKeys().ToList();

        Assert.Equal(expectedCount, foreignKeys.Count);
        Assert.All(foreignKeys, fk => Assert.Equal(DeleteBehavior.Restrict, fk.DeleteBehavior));
    }

    [Fact]
    public void SyncBranchCursorForeignKey_IsOneToOneOnCompositePrimaryKey()
    {
        var cursorEntity = Entity(BuildDesignTimeModel(), typeof(SyncBranchCursor));
        var foreignKey = Assert.Single(cursorEntity.GetForeignKeys());

        Assert.True(foreignKey.IsUnique);
        Assert.Equal(typeof(Branch), foreignKey.PrincipalEntityType.ClrType);
    }

    // ---------------------------------------------------------------------
    // Indexes (unique, query, named partial filtered)
    // ---------------------------------------------------------------------

    public static TheoryData<Type, string[], bool, string?, string?> ExpectedIndexes => new()
    {
        // SalesOrder
        { typeof(SalesOrder), new[] { "OrganizationId", "BranchId", "OrderNo" }, true, null, null },
        { typeof(SalesOrder), new[] { "OrganizationId", "BranchId", "IdempotencyKey" }, true, null, null },
        { typeof(SalesOrder), new[] { "OrganizationId", "BranchId", "OrderStatus", "CreatedAt" }, false, null, null },
        { typeof(SalesOrder), new[] { "OrganizationId", "BranchId", "CreatedAt", "SalesOrderId" }, false, null, "IX_SALES_ORDER_org_branch_created_at_order_id" },

        // SalesInvoice
        { typeof(SalesInvoice), new[] { "OrganizationId", "BranchId", "InvoiceNo" }, true, null, null },
        { typeof(SalesInvoice), new[] { "OrganizationId", "SalesOrderId" }, true, null, null },
        { typeof(SalesInvoice), new[] { "OrganizationId", "BranchId", "IssuedAt", "InvoiceId" }, false, null, null },
        { typeof(SalesInvoice), new[] { "OrganizationId", "UpdatedAt", "InvoiceId" }, false, null, null },

        // SalesInvoiceLine
        { typeof(SalesInvoiceLine), new[] { "OrganizationId", "SourceOrderLineId" }, true, null, null },

        // SalesPayment
        { typeof(SalesPayment), new[] { "OrganizationId", "BranchId", "IdempotencyKey" }, true, null, null },
        { typeof(SalesPayment), new[] { "OrganizationId", "InvoiceId", "PaidAt" }, false, null, null },

        // SalesReturn
        { typeof(SalesReturn), new[] { "OrganizationId", "BranchId", "ReturnNo" }, true, null, null },
        { typeof(SalesReturn), new[] { "OrganizationId", "BranchId", "IdempotencyKey" }, true, null, null },
        { typeof(SalesReturn), new[] { "OrganizationId", "BranchId", "ReceivedAt", "ReturnId" }, false, null, null },
        { typeof(SalesReturn), new[] { "OrganizationId", "ReceivedAt", "ReturnId" }, false, null, "IX_SALES_RETURN_org_received_at_return_id" },

        // SalesReturnLine
        { typeof(SalesReturnLine), new[] { "OrganizationId", "InvoiceLineId", "BatchId" }, false, null, null },

        // SalesRefund
        { typeof(SalesRefund), new[] { "OrganizationId", "BranchId", "IdempotencyKey" }, true, null, null },
        { typeof(SalesRefund), new[] { "OrganizationId", "SalesReturnId" }, false, null, null },

        // SyncOutbox
        { typeof(SyncOutbox), new[] { "OrganizationId", "BranchId", "BranchSequence" }, true, null, null },
        { typeof(SyncOutbox), new[] { "OrganizationId", "BranchId", "BranchSequence" }, false, "synced_at IS NULL AND parked_at IS NULL", "IX_SYNC_OUTBOX_pending_org_branch_seq" },

        // SyncInbox
        { typeof(SyncInbox), new[] { "OrganizationId", "BranchId", "BranchSequence" }, true, null, null },
        { typeof(SyncInbox), new[] { "DependencyKeys" }, false, null, "IX_SYNC_INBOX_dependency_keys" },
        { typeof(SyncInbox), new[] { "OrganizationId", "BranchId", "BranchSequence" }, false, "processing_status IN ('CONFLICT', 'PARKED', 'FAILED')", "IX_SYNC_INBOX_org_branch_parked" },

        // Updated Stage 1: InventoryTxn partial unique sales & reversal indexes
        { typeof(InventoryTxn), new[] { "OrganizationId", "SalesOrderId" }, true, "transaction_type = 'SALE_ISSUE' AND sales_order_id IS NOT NULL", "IX_INVENTORY_TXN_org_sales_order_sale_issue" },
        { typeof(InventoryTxn), new[] { "OrganizationId", "SalesReturnId" }, true, "transaction_type = 'SALES_RETURN_IN' AND sales_return_id IS NOT NULL", "IX_INVENTORY_TXN_org_sales_return_in" },
        { typeof(InventoryTxn), new[] { "OrganizationId", "SalesReturnId" }, true, "transaction_type = 'SCRAP_OUT' AND sales_return_id IS NOT NULL", "IX_INVENTORY_TXN_org_sales_return_scrap_out" },
        { typeof(InventoryTxn), new[] { "OrganizationId", "ReversesInventoryTxnId" }, true, "reverses_inventory_txn_id IS NOT NULL AND status <> 'CANCELLED'", "IX_INVENTORY_TXN_org_reverses_txn" },
        { typeof(InventoryTxnLine), new[] { "OrganizationId", "BranchId", "LocationId", "BatchId" }, false, null, "IX_INVENTORY_TXN_LINE_org_branch_loc_batch" },

        // Updated Stage 1: BranchEnrollment runtime credential + previous grace partial unique indexes
        { typeof(BranchEnrollment), new[] { "RuntimeCredentialHash" }, true, "runtime_credential_hash IS NOT NULL", null },
        { typeof(BranchEnrollment), new[] { "PreviousRuntimeCredentialHash" }, true, "previous_runtime_credential_hash IS NOT NULL", "IX_BRANCH_ENROLLMENT_previous_runtime_credential_hash" }
    };

    [Theory]
    [MemberData(nameof(ExpectedIndexes))]
    public void Entity_HasExpectedIndexAndFilter(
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

    // ---------------------------------------------------------------------
    // Check constraints
    // ---------------------------------------------------------------------

    public static TheoryData<Type, string, string> ExpectedCheckConstraints => new()
    {
        { typeof(SalesOrder), "CK_SALES_ORDER_channel", "channel IN ('POS')" },
        { typeof(SalesOrder), "CK_SALES_ORDER_status", "order_status IN ('DRAFT', 'COMPLETED', 'CANCELLED')" },

        { typeof(SalesOrderLine), "CK_SALES_ORDER_LINE_positive_quantities", "entered_qty > 0 AND conversion_snapshot > 0 AND quantity_base > 0" },
        { typeof(SalesOrderLine), "CK_SALES_ORDER_LINE_nonnegative_amounts", "unit_price_snapshot >= 0 AND discount_amount >= 0 AND tax_amount_snapshot >= 0 AND line_total >= 0" },
        { typeof(SalesOrderLine), "CK_SALES_ORDER_LINE_tax_rate_range", "tax_rate_snapshot >= 0 AND tax_rate_snapshot <= 1" },

        { typeof(SalesInvoice), "CK_SALES_INVOICE_status", "status IN ('ISSUED')" },
        { typeof(SalesInvoice), "CK_SALES_INVOICE_payment_status", "payment_status IN ('PAID', 'PARTIALLY_REFUNDED', 'REFUNDED')" },
        { typeof(SalesInvoice), "CK_SALES_INVOICE_amounts", "subtotal >= 0 AND discount_total >= 0 AND tax_total >= 0 AND grand_total >= 0 AND paid_amount >= 0 AND refunded_amount >= 0 AND refunded_amount <= paid_amount" },

        { typeof(SalesInvoiceLine), "CK_SALES_INVOICE_LINE_positive_quantities", "entered_qty > 0 AND conversion_snapshot > 0 AND quantity_base > 0" },
        { typeof(SalesInvoiceLine), "CK_SALES_INVOICE_LINE_nonnegative_amounts", "unit_price_snapshot >= 0 AND discount_amount >= 0 AND tax_amount >= 0 AND net_amount >= 0 AND unit_cost_snapshot >= 0" },
        { typeof(SalesInvoiceLine), "CK_SALES_INVOICE_LINE_tax_rate_range", "tax_rate_snapshot >= 0 AND tax_rate_snapshot <= 1" },
        { typeof(SalesInvoiceLine), "CK_SALES_INVOICE_LINE_total_math", "line_total = net_amount + tax_amount" },

        { typeof(SalesPayment), "CK_SALES_PAYMENT_method", "method IN ('CASH')" },
        { typeof(SalesPayment), "CK_SALES_PAYMENT_amounts", "amount_due > 0 AND cash_tendered_amount >= amount_due AND change_amount = cash_tendered_amount - amount_due" },

        { typeof(SalesReturn), "CK_SALES_RETURN_status", "status IN ('DRAFT', 'POSTED', 'CANCELLED')" },
        { typeof(SalesReturn), "CK_SALES_RETURN_refund_status", "refund_status IN ('NOT_REFUNDED', 'PARTIALLY_REFUNDED', 'REFUNDED')" },
        { typeof(SalesReturn), "CK_SALES_RETURN_refund_amount", "refund_amount >= 0" },
        { typeof(SalesReturn), "CK_SALES_RETURN_distinct_approver", "approved_by_employee_id IS NULL OR approved_by_employee_id <> received_by_employee_id" },

        { typeof(SalesReturnLine), "CK_SALES_RETURN_LINE_disposition", "disposition IN ('RESTOCK', 'QUARANTINE', 'SCRAP')" },
        { typeof(SalesReturnLine), "CK_SALES_RETURN_LINE_amounts", "quantity_base > 0 AND refund_amount >= 0" },

        { typeof(SalesRefund), "CK_SALES_REFUND_method", "method IN ('CASH')" },
        { typeof(SalesRefund), "CK_SALES_REFUND_amount", "amount > 0" },

        { typeof(SyncOutbox), "CK_SYNC_OUTBOX_operation_type", "operation_type IN ('COMPLETE_SALES_ORDER', 'POST_SALES_RETURN', 'POST_INVENTORY_ADJUSTMENT', 'RECEIVE_PURCHASE_ORDER', 'CANCEL_REMAINING_PURCHASE_ORDER', 'POST_VENDOR_RETURN', 'SETTLE_SALES_RETURN_REFUND')" },
        { typeof(SyncOutbox), "CK_SYNC_OUTBOX_sequence_and_retry", "branch_sequence > 0 AND payload_version > 0 AND retry_count >= 0" },
        { typeof(SyncOutbox), "CK_SYNC_OUTBOX_parked_not_synced", "NOT (synced_at IS NOT NULL AND parked_at IS NOT NULL)" },

        { typeof(SyncInbox), "CK_SYNC_INBOX_processing_status", "processing_status IN ('RECEIVED', 'APPLIED', 'CONFLICT', 'FAILED', 'DISCARDED', 'PARKED')" },
        { typeof(SyncInbox), "CK_SYNC_INBOX_result_code", "result_code IS NULL OR result_code IN ('APPLIED', 'CONFLICT', 'FAILED')" },
        { typeof(SyncInbox), "CK_SYNC_INBOX_sequence_and_version", "branch_sequence > 0 AND payload_version > 0" },

        { typeof(BranchEnrollment), "CK_BRANCH_ENROLLMENT_previous_credential_consistency", "(previous_runtime_credential_hash IS NULL) = (previous_runtime_credential_expires_at IS NULL)" },

        { typeof(SyncBranchCursor), "CK_SYNC_BRANCH_CURSOR_nonnegative", "last_issued_sequence >= 0 AND last_applied_sequence >= 0" },

        {
            typeof(InventoryTxn),
            "CK_INVENTORY_TXN_source_links",
            "(transaction_type = 'SALE_ISSUE' AND sales_order_id IS NOT NULL AND sales_return_id IS NULL AND purchase_order_id IS NULL AND vendor_return_id IS NULL) " +
            "OR (transaction_type IN ('SALES_RETURN_IN', 'SCRAP_OUT') AND sales_return_id IS NOT NULL AND sales_order_id IS NULL AND purchase_order_id IS NULL AND vendor_return_id IS NULL) " +
            "OR (transaction_type = 'PURCHASE_RECEIPT' AND purchase_order_id IS NOT NULL AND sales_order_id IS NULL AND sales_return_id IS NULL AND vendor_return_id IS NULL) " +
            "OR (transaction_type = 'VENDOR_RETURN_OUT' AND vendor_return_id IS NOT NULL AND sales_order_id IS NULL AND sales_return_id IS NULL AND purchase_order_id IS NULL) " +
            "OR (transaction_type IN ('OPENING_BALANCE', 'ADJUSTMENT_IN', 'ADJUSTMENT_OUT', 'REVERSAL') AND sales_order_id IS NULL AND sales_return_id IS NULL AND purchase_order_id IS NULL AND vendor_return_id IS NULL)"
        },
        {
            typeof(InventoryTxnLine),
            "CK_INVENTORY_TXN_LINE_single_source_line",
            "((CASE WHEN sales_order_line_id IS NOT NULL THEN 1 ELSE 0 END) + (CASE WHEN sales_return_line_id IS NOT NULL THEN 1 ELSE 0 END) + (CASE WHEN purchase_order_line_id IS NOT NULL THEN 1 ELSE 0 END) + (CASE WHEN vendor_return_line_id IS NOT NULL THEN 1 ELSE 0 END)) <= 1"
        }
    };

    [Theory]
    [MemberData(nameof(ExpectedCheckConstraints))]
    public void Entity_HasExpectedCheckConstraint(Type type, string constraintName, string expectedSql)
    {
        var entity = Entity(BuildDesignTimeModel(), type);
        var constraint = entity.GetCheckConstraints().SingleOrDefault(item => item.Name == constraintName);

        Assert.NotNull(constraint);
        Assert.Equal(expectedSql, constraint.Sql);
    }

    [Theory]
    [InlineData(typeof(SalesOrder), 2)]
    [InlineData(typeof(SalesOrderLine), 3)]
    [InlineData(typeof(SalesInvoice), 3)]
    [InlineData(typeof(SalesInvoiceLine), 4)]
    [InlineData(typeof(SalesPayment), 2)]
    [InlineData(typeof(SalesReturn), 4)]
    [InlineData(typeof(SalesReturnLine), 2)]
    [InlineData(typeof(SalesRefund), 2)]
    [InlineData(typeof(SyncOutbox), 3)]
    [InlineData(typeof(SyncInbox), 3)]
    [InlineData(typeof(SyncBranchCursor), 1)]
    [InlineData(typeof(BranchEnrollment), 1)]
    [InlineData(typeof(InventoryTxn), 3)]
    [InlineData(typeof(InventoryTxnLine), 3)]
    public void Entity_HasExactCheckConstraintCount(Type type, int expectedCount)
    {
        var entity = Entity(BuildDesignTimeModel(), type);
        Assert.Equal(expectedCount, entity.GetCheckConstraints().Count());
    }

    // ---------------------------------------------------------------------
    // Tenant global query filter & SQL translation
    // ---------------------------------------------------------------------

    [Theory]
    [InlineData(typeof(SalesOrder))]
    [InlineData(typeof(SalesOrderLine))]
    [InlineData(typeof(SalesInvoice))]
    [InlineData(typeof(SalesInvoiceLine))]
    [InlineData(typeof(SalesPayment))]
    [InlineData(typeof(SalesReturn))]
    [InlineData(typeof(SalesReturnLine))]
    [InlineData(typeof(SalesRefund))]
    [InlineData(typeof(SyncOutbox))]
    [InlineData(typeof(SyncInbox))]
    [InlineData(typeof(SyncBranchCursor))]
    public void SalesAndSyncEntity_HasDynamicTenantQueryFilter(Type type)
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
    public void SalesAndSyncDbSetQueries_TranslateWithOrganizationIdPredicate_WhenTenantIsBound()
    {
        var tenantContext = new TenantContext();
        tenantContext.SetTenant(Guid.NewGuid());
        using var context = new PharmacyDbContext(BuildOptions(), tenantContext);

        var queries = new[]
        {
            context.SalesOrders.ToQueryString(),
            context.SalesOrderLines.ToQueryString(),
            context.SalesInvoices.ToQueryString(),
            context.SalesInvoiceLines.ToQueryString(),
            context.SalesPayments.ToQueryString(),
            context.SalesReturns.ToQueryString(),
            context.SalesReturnLines.ToQueryString(),
            context.SalesRefunds.ToQueryString(),
            context.SyncOutboxes.ToQueryString(),
            context.SyncInboxes.ToQueryString(),
            context.SyncBranchCursors.ToQueryString()
        };

        Assert.All(queries, sql =>
        {
            Assert.True(
                sql.Contains("WHERE", StringComparison.Ordinal) &&
                sql.Contains(".organization_id =", StringComparison.Ordinal),
                $"Expected tenant organization_id filter in SQL:{Environment.NewLine}{sql}");
        });
    }

    // ---------------------------------------------------------------------
    // DatabaseRoleSecuritySql RLS schema registry & Npgsql DDL smoke check
    // ---------------------------------------------------------------------

    [Fact]
    public void TableRlsStatusCheckSql_IncludesSalesAndPurchasingSchemas()
    {
        Assert.Contains(
            "n.nspname IN ('identity', 'catalog', 'inventory', 'integration', 'sales', 'purchasing')",
            DatabaseRoleSecuritySql.TableRlsStatusCheckSql,
            StringComparison.Ordinal);
    }

    [Fact]
    public void GeneratedCreateScript_ContainsSalesSyncAndUpdatedStage1DdlFragments()
    {
        using var context = CreateContext();
        var script = context.Database.GenerateCreateScript();

        var expectedFragments = new[]
        {
            "CREATE TABLE sales.\"SALES_ORDER\"",
            "CREATE TABLE sales.\"SALES_ORDER_LINE\"",
            "CREATE TABLE sales.\"SALES_INVOICE\"",
            "CREATE TABLE sales.\"SALES_INVOICE_LINE\"",
            "CREATE TABLE sales.\"SALES_PAYMENT\"",
            "CREATE TABLE sales.\"SALES_RETURN\"",
            "CREATE TABLE sales.\"SALES_RETURN_LINE\"",
            "CREATE TABLE sales.\"SALES_REFUND\"",
            "CREATE TABLE integration.\"SYNC_OUTBOX\"",
            "CREATE TABLE integration.\"SYNC_INBOX\"",
            "CREATE TABLE integration.\"SYNC_BRANCH_CURSOR\"",

            "currency_code char(3) NOT NULL",
            "payload_hash char(64) NOT NULL",
            "payload jsonb NOT NULL",
            "conversion_snapshot numeric(18,6) NOT NULL",
            "unit_cost_snapshot numeric(18,4) NOT NULL",
            "tax_rate_snapshot numeric(9,4) NOT NULL",
            "grand_total numeric(18,2) NOT NULL",
            "runtime_credential_hash bytea",
            "runtime_credential_expires_at timestamptz",
            "previous_runtime_credential_hash bytea",
            "previous_runtime_credential_expires_at timestamptz",

            "CONSTRAINT \"CK_SALES_ORDER_channel\" CHECK (channel IN ('POS'))",
            "CONSTRAINT \"CK_SALES_INVOICE_LINE_total_math\" CHECK (line_total = net_amount + tax_amount)",
            "CONSTRAINT \"CK_SALES_RETURN_distinct_approver\" CHECK (approved_by_employee_id IS NULL OR approved_by_employee_id <> received_by_employee_id)",
            "CONSTRAINT \"CK_SYNC_OUTBOX_operation_type\"",
            "CONSTRAINT \"CK_SYNC_OUTBOX_parked_not_synced\"",
            "CONSTRAINT \"CK_SYNC_INBOX_result_code\"",
            "CONSTRAINT \"CK_SYNC_BRANCH_CURSOR_nonnegative\"",
            "CONSTRAINT \"CK_BRANCH_ENROLLMENT_previous_credential_consistency\"",
            "CONSTRAINT \"CK_INVENTORY_TXN_source_links\"",
            "CONSTRAINT \"CK_INVENTORY_TXN_LINE_single_source_line\"",

            "CREATE INDEX \"IX_SYNC_OUTBOX_pending_org_branch_seq\" ON integration.\"SYNC_OUTBOX\" (organization_id, branch_id, branch_sequence) WHERE synced_at IS NULL AND parked_at IS NULL",
            "CREATE INDEX \"IX_SYNC_INBOX_dependency_keys\" ON integration.\"SYNC_INBOX\" USING gin (dependency_keys)",
            "CREATE INDEX \"IX_SYNC_INBOX_org_branch_parked\" ON integration.\"SYNC_INBOX\" (organization_id, branch_id, branch_sequence) WHERE processing_status IN ('CONFLICT', 'PARKED', 'FAILED')",
            "CREATE UNIQUE INDEX \"IX_BRANCH_ENROLLMENT_previous_runtime_credential_hash\" ON identity.\"BRANCH_ENROLLMENT\" (previous_runtime_credential_hash) WHERE previous_runtime_credential_hash IS NOT NULL",
            "CREATE UNIQUE INDEX \"IX_INVENTORY_TXN_org_sales_order_sale_issue\" ON inventory.\"INVENTORY_TXN\" (organization_id, sales_order_id) WHERE transaction_type = 'SALE_ISSUE' AND sales_order_id IS NOT NULL",
            "CREATE UNIQUE INDEX \"IX_INVENTORY_TXN_org_sales_return_in\" ON inventory.\"INVENTORY_TXN\" (organization_id, sales_return_id) WHERE transaction_type = 'SALES_RETURN_IN' AND sales_return_id IS NOT NULL",
            "CREATE UNIQUE INDEX \"IX_INVENTORY_TXN_org_sales_return_scrap_out\" ON inventory.\"INVENTORY_TXN\" (organization_id, sales_return_id) WHERE transaction_type = 'SCRAP_OUT' AND sales_return_id IS NOT NULL",
            "ON identity.\"BRANCH_ENROLLMENT\" (runtime_credential_hash) WHERE runtime_credential_hash IS NOT NULL",

            "FOREIGN KEY (organization_id, branch_id, invoice_id) REFERENCES sales.\"SALES_INVOICE\" (organization_id, branch_id, invoice_id) ON DELETE RESTRICT",
            "FOREIGN KEY (organization_id, branch_id, sales_order_id) REFERENCES sales.\"SALES_ORDER\" (organization_id, branch_id, sales_order_id) ON DELETE RESTRICT",
            "FOREIGN KEY (organization_id, branch_id, sales_return_id) REFERENCES sales.\"SALES_RETURN\" (organization_id, branch_id, return_id) ON DELETE RESTRICT",
            "FOREIGN KEY (organization_id, sales_order_line_id, product_id) REFERENCES sales.\"SALES_ORDER_LINE\" (organization_id, order_line_id, product_id) ON DELETE RESTRICT",
            "FOREIGN KEY (organization_id, sales_return_line_id, branch_id, product_id, batch_id, location_id) REFERENCES sales.\"SALES_RETURN_LINE\" (organization_id, return_line_id, branch_id, product_id, batch_id, destination_location_id) ON DELETE RESTRICT"
        };

        foreach (var fragment in expectedFragments)
        {
            Assert.Contains(fragment, script, StringComparison.Ordinal);
        }
    }
}

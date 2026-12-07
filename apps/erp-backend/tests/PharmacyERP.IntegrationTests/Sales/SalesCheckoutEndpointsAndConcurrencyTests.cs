using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Serialization;
using PharmacyERP.Application.Features.Sales.DTOs;
using PharmacyERP.Domain.Entities.Sales;
using PharmacyERP.IntegrationTests.Api;

namespace PharmacyERP.IntegrationTests.Sales;

/// <summary>
/// Live PostgreSQL HTTP endpoint, idempotency, concurrency, security, and runtime-mode integration tests
/// for <c>POST /api/v1/sales-orders/{id}/complete</c> executed against least-privilege <c>erp_it_app</c>
/// with <c>FORCE ROW LEVEL SECURITY</c> and immutability triggers enabled.
/// </summary>
public sealed class SalesCheckoutEndpointsAndConcurrencyTests : IClassFixture<SalesCheckoutEndpointsFixture>
{
    private static readonly Address TestAddress = new("15 Checkout Ave", null, "Cairo", "Cairo", "11511", "EG");

    private static readonly JsonSerializerOptions WireJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = false,
        Converters = { new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false) }
    };

    private readonly SalesCheckoutEndpointsFixture _fixture;

    public SalesCheckoutEndpointsAndConcurrencyTests(SalesCheckoutEndpointsFixture fixture)
    {
        _fixture = fixture;
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task CompleteOrder_EndToEndBranchLocal_ReturnsSnakeCase200AndPersistsLedgerInvoicePaymentAuditOutboxSyncAndIdempotency()
    {
        var now = DateTimeOffset.UtcNow;
        var orgId = _fixture.BaseFactory.DefaultOrganizationId;
        var branchId = _fixture.BaseFactory.DefaultBranchId;
        var sellableLocationId = _fixture.BaseFactory.DefaultLocationId;

        var cashier = await SeedUserAsync(orgId, branchId, UserRole.Cashier, BranchScope.ASSIGNED, [branchId], "chk-e2e");
        var (product, baseUom, batch, _) = await SeedSellableStockAsync(
            orgId,
            sellableLocationId,
            skuPrefix: "CHK-E2E",
            taxRate: 0.14m,
            unitPrice: 50.00m,
            onHandQtyBase: 10m,
            unitCostBase: 30.00m);

        var order = SalesOrder.CreateDraft(
            orgId,
            branchId,
            cashier.Employee.EmployeeId,
            $"ORD-E2E-{Guid.NewGuid():N}"[..16],
            OrderChannel.POS,
            "EGP",
            $"draft-e2e-{Guid.NewGuid():N}",
            now);
        var orderLine = SalesOrderLine.Create(
            orgId,
            order.SalesOrderId,
            product.ProductId,
            baseUom.ProductUomId,
            enteredQty: 2m,
            conversionSnapshot: 1m,
            unitPriceSnapshot: 50.00m,
            discountAmount: 0m,
            taxRateSnapshot: 0.14m,
            createdAt: now);
        order.ReplaceLines([orderLine]);

        await using (var adminDb = _fixture.CreateAdminDbContext())
        {
            adminDb.SalesOrders.Add(order);
            await adminDb.SaveChangesAsync();
        }

        var idempotencyKey = $"chk-e2e-{Guid.NewGuid():N}";
        var jwt = IssueJwt(_fixture.BranchLocalFactory.Services, cashier.User, [branchId]);

        using var client = _fixture.BranchLocalFactory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/sales-orders/{order.SalesOrderId}/complete");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jwt);
        request.Headers.Add("Idempotency-Key", idempotencyKey);
        request.Content = new StringContent(
            """{"cash_tendered_amount":120.00,"method":"CASH","note":"Front counter cash checkout"}""",
            Encoding.UTF8,
            "application/json");

        using var response = await client.SendAsync(request);
        var rawJson = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var doc = JsonDocument.Parse(rawJson);
        var root = doc.RootElement;

        // Verify strict snake_case response keys, native JSON numbers, and string enum values.
        Assert.Equal(order.SalesOrderId, root.GetProperty("sales_order_id").GetGuid());
        Assert.Equal(order.OrderNo, root.GetProperty("order_no").GetString());
        Assert.Equal("COMPLETED", root.GetProperty("order_status").GetString());
        Assert.Equal(JsonValueKind.String, root.GetProperty("completed_at").ValueKind);
        Assert.Equal("ISSUED", root.GetProperty("invoice_status").GetString());
        Assert.Equal("PAID", root.GetProperty("payment_status").GetString());
        Assert.Equal("EGP", root.GetProperty("currency_code").GetString());

        AssertNativeNumber(root, "subtotal", 100.00m);
        AssertNativeNumber(root, "discount_total", 0.00m);
        AssertNativeNumber(root, "tax_total", 14.00m);
        AssertNativeNumber(root, "grand_total", 114.00m);
        AssertNativeNumber(root, "paid_amount", 114.00m);
        AssertNativeNumber(root, "refunded_amount", 0.00m);

        var paymentElement = root.GetProperty("payment");
        Assert.Equal(JsonValueKind.String, paymentElement.GetProperty("payment_id").ValueKind);
        AssertNativeNumber(paymentElement, "amount_due", 114.00m);
        AssertNativeNumber(paymentElement, "cash_tendered_amount", 120.00m);
        AssertNativeNumber(paymentElement, "change_amount", 6.00m);
        Assert.Equal("CASH", paymentElement.GetProperty("method").GetString());
        Assert.Equal(idempotencyKey, paymentElement.GetProperty("idempotency_key").GetString());
        Assert.Equal("Front counter cash checkout", paymentElement.GetProperty("note").GetString());

        var linesElement = root.GetProperty("lines");
        Assert.Equal(1, linesElement.GetArrayLength());
        var lineElement = linesElement[0];
        Assert.Equal(orderLine.OrderLineId, lineElement.GetProperty("source_order_line_id").GetGuid());
        AssertNativeNumber(lineElement, "quantity_base", 2.0000m);
        AssertNativeNumber(lineElement, "net_amount", 100.00m);
        AssertNativeNumber(lineElement, "tax_amount", 14.00m);
        AssertNativeNumber(lineElement, "line_total", 114.00m);
        AssertNativeNumber(lineElement, "unit_cost_snapshot", 30.0000m);

        var dto = JsonSerializer.Deserialize<CompleteSalesOrderResultDto>(rawJson, WireJsonOptions);
        Assert.NotNull(dto);

        // Verify all tables persisted atomically in PostgreSQL via least-privilege erp_it_app RLS readback and isolation.
        await using (var appConn = new NpgsqlConnection(_fixture.BaseFactory.AppConnectionString))
        {
            await appConn.OpenAsync();

            await using (var tenantTx = await appConn.BeginTransactionAsync())
            {
                await SetTenantConfigAsync(appConn, orgId);

                Assert.Equal(1L, await CountVisibleRowsAsync(appConn, """SELECT COUNT(*) FROM sales."SALES_INVOICE" WHERE invoice_id = @id;""", dto.InvoiceId));
                Assert.Equal(1L, await CountVisibleRowsAsync(appConn, """SELECT COUNT(*) FROM sales."SALES_PAYMENT" WHERE payment_id = @id;""", dto.Payment.PaymentId));
                Assert.Equal(1L, await CountVisibleRowsAsync(appConn, """SELECT COUNT(*) FROM inventory."INVENTORY_TXN" WHERE inventory_txn_id = @id;""", dto.InventoryTxnId));
                Assert.Equal(1L, await CountVisibleRowsAsync(appConn, """SELECT COUNT(*) FROM integration."SYNC_OUTBOX" WHERE aggregate_id = @id AND operation_type = 'COMPLETE_SALES_ORDER';""", order.SalesOrderId));

                await tenantTx.RollbackAsync();
            }

            await using (var otherTenantTx = await appConn.BeginTransactionAsync())
            {
                await SetTenantConfigAsync(appConn, Guid.NewGuid());

                Assert.Equal(0L, await CountVisibleRowsAsync(appConn, """SELECT COUNT(*) FROM sales."SALES_INVOICE" WHERE invoice_id = @id;""", dto.InvoiceId));
                Assert.Equal(0L, await CountVisibleRowsAsync(appConn, """SELECT COUNT(*) FROM sales."SALES_PAYMENT" WHERE payment_id = @id;""", dto.Payment.PaymentId));
                Assert.Equal(0L, await CountVisibleRowsAsync(appConn, """SELECT COUNT(*) FROM inventory."INVENTORY_TXN" WHERE inventory_txn_id = @id;""", dto.InventoryTxnId));
                Assert.Equal(0L, await CountVisibleRowsAsync(appConn, """SELECT COUNT(*) FROM integration."SYNC_OUTBOX" WHERE aggregate_id = @id AND operation_type = 'COMPLETE_SALES_ORDER';""", order.SalesOrderId));

                await otherTenantTx.RollbackAsync();
            }
        }

        await using var verifyDb = _fixture.CreateAdminDbContext();

        var persistedOrder = await verifyDb.SalesOrders.AsNoTracking()
            .SingleAsync(o => o.SalesOrderId == order.SalesOrderId);
        Assert.Equal(SalesOrderStatus.COMPLETED, persistedOrder.OrderStatus);
        Assert.NotNull(persistedOrder.CompletedAt);

        var persistedInvoice = await verifyDb.SalesInvoices.AsNoTracking()
            .Include(i => i.Lines)
            .SingleAsync(i => i.InvoiceId == dto.InvoiceId);
        Assert.Equal(114.00m, persistedInvoice.GrandTotal);
        Assert.Equal(114.00m, persistedInvoice.PaidAmount);
        Assert.Equal(0.00m, persistedInvoice.RefundedAmount);
        Assert.Equal(SalesPaymentStatus.PAID, persistedInvoice.PaymentStatus);
        var persistedInvoiceLine = Assert.Single(persistedInvoice.Lines);
        Assert.Equal(30.0000m, persistedInvoiceLine.UnitCostSnapshot);

        var persistedPayment = await verifyDb.SalesPayments.AsNoTracking()
            .SingleAsync(p => p.PaymentId == dto.Payment.PaymentId);
        Assert.Equal(120.00m, persistedPayment.CashTenderedAmount);
        Assert.Equal(6.00m, persistedPayment.ChangeAmount);
        Assert.Equal(idempotencyKey, persistedPayment.IdempotencyKey);

        var persistedTxn = await verifyDb.InventoryTxns.AsNoTracking()
            .Include(t => t.Lines)
            .SingleAsync(t => t.InventoryTxnId == dto.InventoryTxnId);
        Assert.Equal(InventoryTransactionType.SALE_ISSUE, persistedTxn.TransactionType);
        Assert.Equal(InventoryTransactionStatus.POSTED, persistedTxn.Status);
        Assert.Equal(order.SalesOrderId, persistedTxn.SalesOrderId);
        var persistedTxnLine = Assert.Single(persistedTxn.Lines);
        Assert.Equal(batch.BatchId, persistedTxnLine.BatchId);
        Assert.Equal(-2.0000m, persistedTxnLine.QuantityDeltaBase);
        Assert.Equal(30.0000m, persistedTxnLine.UnitCostBase);
        Assert.Equal(orderLine.OrderLineId, persistedTxnLine.SalesOrderLineId);

        var updatedBalance = await verifyDb.StockBalances.AsNoTracking()
            .SingleAsync(sb => sb.OrganizationId == orgId && sb.LocationId == sellableLocationId && sb.BatchId == batch.BatchId);
        Assert.Equal(8.0000m, updatedBalance.OnHandQtyBase);

        var auditLog = await verifyDb.AuditLogs.AsNoTracking()
            .SingleAsync(a => a.OrganizationId == orgId
                && a.EntitySchema == "sales"
                && a.EntityName == "SALES_ORDER"
                && a.EntityId == order.SalesOrderId
                && a.Action == "COMPLETE");

        var outboxEvent = await verifyDb.OutboxEvents.AsNoTracking()
            .Where(e => e.OrganizationId == orgId && e.EventType == "sales.order.completed")
            .OrderByDescending(e => e.EventSequence)
            .FirstOrDefaultAsync();
        Assert.NotNull(outboxEvent);
        Assert.Contains(dto.InvoiceId.ToString(), outboxEvent.Payload, StringComparison.OrdinalIgnoreCase);

        var syncOutbox = await verifyDb.SyncOutboxes.AsNoTracking()
            .SingleAsync(s => s.OrganizationId == orgId
                && s.BranchId == branchId
                && s.OperationType == SyncOperationType.COMPLETE_SALES_ORDER
                && s.AggregateId == order.SalesOrderId);
        var syncPayload = JsonSerializer.Deserialize<CompleteSalesOrderSyncPayloadV1>(
            syncOutbox.Payload,
            SyncCanonicalJson.SerializerOptions);
        Assert.NotNull(syncPayload);
        Assert.Equal(auditLog.AuditLogId, syncPayload.Audit.AuditLogId);
        Assert.Equal(dto.InvoiceId, syncPayload.SalesInvoice.InvoiceId);
        Assert.Equal(dto.InventoryTxnId, syncPayload.SaleIssueTxn.InventoryTxnId);

        var idempotencyRecord = await verifyDb.IdempotencyRecords.AsNoTracking()
            .SingleAsync(r => r.OrganizationId == orgId
                && r.BranchId == branchId
                && r.OperationScope == "sales.orders.complete"
                && r.IdempotencyKey == idempotencyKey);
        Assert.Equal(64, idempotencyRecord.PayloadHash.Length);
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task CompleteOrder_Idempotency_MissingKeyReturns400_HeaderPrecedence_Replay_AndMismatchReturns409()
    {
        var now = DateTimeOffset.UtcNow;
        var orgId = _fixture.BaseFactory.DefaultOrganizationId;
        var branchId = _fixture.BaseFactory.DefaultBranchId;
        var sellableLocationId = _fixture.BaseFactory.DefaultLocationId;

        var cashier = await SeedUserAsync(orgId, branchId, UserRole.Cashier, BranchScope.ASSIGNED, [branchId], "chk-idem");
        var (product, baseUom, batch, _) = await SeedSellableStockAsync(
            orgId,
            sellableLocationId,
            skuPrefix: "CHK-IDEM",
            taxRate: 0.00m,
            unitPrice: 40.00m,
            onHandQtyBase: 5m,
            unitCostBase: 20.00m);

        var order = SalesOrder.CreateDraft(
            orgId,
            branchId,
            cashier.Employee.EmployeeId,
            $"ORD-IDEM-{Guid.NewGuid():N}"[..16],
            OrderChannel.POS,
            "EGP",
            $"draft-idem-{Guid.NewGuid():N}",
            now);
        order.ReplaceLines([
            SalesOrderLine.Create(orgId, order.SalesOrderId, product.ProductId, baseUom.ProductUomId, 1m, 1m, 40.00m, 0m, 0m, now)
        ]);

        await using (var adminDb = _fixture.CreateAdminDbContext())
        {
            adminDb.SalesOrders.Add(order);
            await adminDb.SaveChangesAsync();
        }

        var jwt = IssueJwt(_fixture.BranchLocalFactory.Services, cashier.User, [branchId]);
        using var client = _fixture.BranchLocalFactory.CreateClient();

        // 1. Missing or whitespace-only Idempotency-Key in both header and body -> 400 MALFORMED_REQUEST.
        using (var missingRequest = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/sales-orders/{order.SalesOrderId}/complete"))
        {
            missingRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jwt);
            missingRequest.Content = new StringContent(
                """{"cash_tendered_amount":50.00,"method":"CASH"}""",
                Encoding.UTF8,
                "application/json");

            using var missingResponse = await client.SendAsync(missingRequest);
            var missingJson = await missingResponse.Content.ReadAsStringAsync();

            Assert.Equal(HttpStatusCode.BadRequest, missingResponse.StatusCode);
            AssertApiErrorEnvelope(missingJson, ErrorCode.MALFORMED_REQUEST, expectedField: "Idempotency-Key");
        }

        using (var blankRequest = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/sales-orders/{order.SalesOrderId}/complete"))
        {
            blankRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jwt);
            blankRequest.Headers.TryAddWithoutValidation("Idempotency-Key", "   ");
            blankRequest.Content = new StringContent(
                """{"cash_tendered_amount":50.00,"method":"CASH","idempotency_key":"   "}""",
                Encoding.UTF8,
                "application/json");

            using var blankResponse = await client.SendAsync(blankRequest);
            var blankJson = await blankResponse.Content.ReadAsStringAsync();

            Assert.Equal(HttpStatusCode.BadRequest, blankResponse.StatusCode);
            AssertApiErrorEnvelope(blankJson, ErrorCode.MALFORMED_REQUEST, expectedField: "Idempotency-Key");
        }

        // 2. Both header and body supply keys -> trimmed header takes precedence.
        var headerKey = $"hdr-key-{Guid.NewGuid():N}";
        var bodyIgnoredKey = $"body-ignored-{Guid.NewGuid():N}";
        var samePayloadJson = $$$"""{"cash_tendered_amount":50.00,"method":"CASH","note":"Header wins","idempotency_key":"{{{bodyIgnoredKey}}}"}""";

        CompleteSalesOrderResultDto firstResult;
        using (var firstRequest = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/sales-orders/{order.SalesOrderId}/complete"))
        {
            firstRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jwt);
            firstRequest.Headers.Add("Idempotency-Key", $"  {headerKey}  ");
            firstRequest.Content = new StringContent(samePayloadJson, Encoding.UTF8, "application/json");

            using var firstResponse = await client.SendAsync(firstRequest);
            var firstJson = await firstResponse.Content.ReadAsStringAsync();

            Assert.Equal(HttpStatusCode.OK, firstResponse.StatusCode);
            firstResult = JsonSerializer.Deserialize<CompleteSalesOrderResultDto>(firstJson, WireJsonOptions)!;
            Assert.NotNull(firstResult);
            Assert.Equal(headerKey, firstResult.Payment.IdempotencyKey);
        }

        // 3. Identical replay returns exact stored response with zero duplicate DB records.
        using (var replayRequest = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/sales-orders/{order.SalesOrderId}/complete"))
        {
            replayRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jwt);
            replayRequest.Headers.Add("Idempotency-Key", headerKey);
            replayRequest.Content = new StringContent(samePayloadJson, Encoding.UTF8, "application/json");

            using var replayResponse = await client.SendAsync(replayRequest);
            var replayJson = await replayResponse.Content.ReadAsStringAsync();

            Assert.Equal(HttpStatusCode.OK, replayResponse.StatusCode);
            var replayResult = JsonSerializer.Deserialize<CompleteSalesOrderResultDto>(replayJson, WireJsonOptions)!;
            Assert.Equal(firstResult.InvoiceId, replayResult.InvoiceId);
            Assert.Equal(firstResult.Payment.PaymentId, replayResult.Payment.PaymentId);
            Assert.Equal(firstResult.InventoryTxnId, replayResult.InventoryTxnId);
        }

        // 4. Same Idempotency-Key with altered cash_tendered_amount -> 409 IDEMPOTENCY_MISMATCH.
        using (var mismatchRequest = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/sales-orders/{order.SalesOrderId}/complete"))
        {
            mismatchRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jwt);
            mismatchRequest.Headers.Add("Idempotency-Key", headerKey);
            mismatchRequest.Content = new StringContent(
                $$$"""{"cash_tendered_amount":60.00,"method":"CASH","note":"Header wins","idempotency_key":"{{{bodyIgnoredKey}}}"}""",
                Encoding.UTF8,
                "application/json");

            using var mismatchResponse = await client.SendAsync(mismatchRequest);
            var mismatchJson = await mismatchResponse.Content.ReadAsStringAsync();

            Assert.Equal(HttpStatusCode.Conflict, mismatchResponse.StatusCode);
            AssertApiErrorEnvelope(mismatchJson, ErrorCode.IDEMPOTENCY_MISMATCH);
        }

        await using var verifyDb = _fixture.CreateAdminDbContext();
        Assert.Equal(1, await verifyDb.SalesInvoices.CountAsync(i => i.SalesOrderId == order.SalesOrderId));
        Assert.Equal(1, await verifyDb.SalesPayments.CountAsync(p => p.InvoiceId == firstResult.InvoiceId));
        Assert.Equal(1, await verifyDb.InventoryTxns.CountAsync(t => t.SalesOrderId == order.SalesOrderId));
        Assert.Equal(1, await verifyDb.SyncOutboxes.CountAsync(s => s.AggregateId == order.SalesOrderId));
        Assert.True(await verifyDb.IdempotencyRecords.AnyAsync(r =>
            r.OrganizationId == orgId && r.OperationScope == "sales.orders.complete" && r.IdempotencyKey == headerKey));
        Assert.False(await verifyDb.IdempotencyRecords.AnyAsync(r =>
            r.OrganizationId == orgId && r.OperationScope == "sales.orders.complete" && r.IdempotencyKey == bodyIgnoredKey));

        var remainingBalance = await verifyDb.StockBalances.AsNoTracking()
            .SingleAsync(sb => sb.OrganizationId == orgId && sb.LocationId == sellableLocationId && sb.BatchId == batch.BatchId);
        Assert.Equal(4.0000m, remainingBalance.OnHandQtyBase);
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task CompleteOrder_ConcurrentHotSku_15ParallelRequestsFor10Units_AllowsExactly10AndRejects5WithOutOfStock()
    {
        var now = DateTimeOffset.UtcNow;
        var orgId = _fixture.BaseFactory.DefaultOrganizationId;
        var branchId = _fixture.BaseFactory.DefaultBranchId;
        var sellableLocationId = _fixture.BaseFactory.DefaultLocationId;

        var cashier = await SeedUserAsync(orgId, branchId, UserRole.Cashier, BranchScope.ASSIGNED, [branchId], "chk-hot");
        var (product, baseUom, batch, _) = await SeedSellableStockAsync(
            orgId,
            sellableLocationId,
            skuPrefix: "CHK-HOT",
            taxRate: 0.00m,
            unitPrice: 20.00m,
            onHandQtyBase: 10m,
            unitCostBase: 12.50m);

        var orders = new List<SalesOrder>(15);
        for (var index = 0; index < 15; index++)
        {
            var order = SalesOrder.CreateDraft(
                orgId,
                branchId,
                cashier.Employee.EmployeeId,
                $"ORD-HOT-{index:00}-{Guid.NewGuid():N}"[..18],
                OrderChannel.POS,
                "EGP",
                $"draft-hot-{index}-{Guid.NewGuid():N}",
                now);
            order.ReplaceLines([
                SalesOrderLine.Create(orgId, order.SalesOrderId, product.ProductId, baseUom.ProductUomId, 1m, 1m, 20.00m, 0m, 0m, now)
            ]);
            orders.Add(order);
        }

        await using (var adminDb = _fixture.CreateAdminDbContext())
        {
            adminDb.SalesOrders.AddRange(orders);
            await adminDb.SaveChangesAsync();
        }

        var jwt = IssueJwt(_fixture.BranchLocalFactory.Services, cashier.User, [branchId]);
        using var client = _fixture.BranchLocalFactory.CreateClient();

        // Synchronize all 15 tasks at a gate so they contend concurrently on PostgreSQL FOR UPDATE locks.
        var startGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tasks = orders.Select(async order =>
        {
            await startGate.Task;

            using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/sales-orders/{order.SalesOrderId}/complete");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jwt);
            request.Headers.Add("Idempotency-Key", $"hot-{order.SalesOrderId:N}");
            request.Content = new StringContent(
                """{"cash_tendered_amount":20.00,"method":"CASH"}""",
                Encoding.UTF8,
                "application/json");

            using var response = await client.SendAsync(request);
            var body = await response.Content.ReadAsStringAsync();
            return (order.SalesOrderId, response.StatusCode, Body: body);
        }).ToArray();

        startGate.SetResult();
        var outcomes = await Task.WhenAll(tasks);

        var succeeded = outcomes.Where(o => o.StatusCode == HttpStatusCode.OK).ToList();
        var rejected = outcomes.Where(o => o.StatusCode == HttpStatusCode.Conflict).ToList();

        Assert.Equal(15, succeeded.Count + rejected.Count);
        Assert.Equal(10, succeeded.Count);
        Assert.Equal(5, rejected.Count);

        foreach (var failure in rejected)
        {
            AssertApiErrorEnvelope(failure.Body, ErrorCode.OUT_OF_STOCK, expectedField: "lines[0].quantity");
        }

        await using var verifyDb = _fixture.CreateAdminDbContext();
        var finalBalance = await verifyDb.StockBalances.AsNoTracking()
            .SingleAsync(sb => sb.OrganizationId == orgId && sb.LocationId == sellableLocationId && sb.BatchId == batch.BatchId);
        Assert.Equal(0.0000m, finalBalance.OnHandQtyBase);

        var orderIds = orders.Select(o => o.SalesOrderId).ToArray();
        var persistedOrders = await verifyDb.SalesOrders.AsNoTracking()
            .Where(o => orderIds.Contains(o.SalesOrderId))
            .ToListAsync();
        Assert.Equal(10, persistedOrders.Count(o => o.OrderStatus == SalesOrderStatus.COMPLETED));
        Assert.Equal(5, persistedOrders.Count(o => o.OrderStatus == SalesOrderStatus.DRAFT));
        Assert.Equal(10, await verifyDb.SalesInvoices.CountAsync(i => orderIds.Contains(i.SalesOrderId)));
        Assert.Equal(10, await verifyDb.InventoryTxns.CountAsync(t => t.SalesOrderId.HasValue && orderIds.Contains(t.SalesOrderId.Value)));
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task CompleteOrder_SecurityAndRuntimeGates_EnforcesCloud404_Role403_Branch403_AndCrossTenantRls404()
    {
        var now = DateTimeOffset.UtcNow;
        var orgAId = _fixture.BaseFactory.DefaultOrganizationId;
        var branch1Id = _fixture.BaseFactory.DefaultBranchId;
        var sellable1Id = _fixture.BaseFactory.DefaultLocationId;

        var cashierBranch1 = await SeedUserAsync(orgAId, branch1Id, UserRole.Cashier, BranchScope.ASSIGNED, [branch1Id], "chk-c1");
        var pharmacistBranch1 = await SeedUserAsync(orgAId, branch1Id, UserRole.Pharmacist, BranchScope.ASSIGNED, [branch1Id], "chk-p1");
        var (productA, baseUomA, _, _) = await SeedSellableStockAsync(
            orgAId,
            sellable1Id,
            skuPrefix: "CHK-SEC",
            taxRate: 0m,
            unitPrice: 25.00m,
            onHandQtyBase: 5m,
            unitCostBase: 10.00m);

        // Seed Branch 2 inside Org A so Cashier assigned only to Branch 1 hits 403 FORBIDDEN_BRANCH.
        var branch2 = Branch.Create(orgAId, $"BR2-{Guid.NewGuid():N}"[..10], "Secondary Branch", TestAddress);
        var orderBranch1 = SalesOrder.CreateDraft(
            orgAId, branch1Id, cashierBranch1.Employee.EmployeeId, $"ORD-SEC1-{Guid.NewGuid():N}"[..16], OrderChannel.POS, "EGP", $"sec1-{Guid.NewGuid():N}", now);
        orderBranch1.ReplaceLines([
            SalesOrderLine.Create(orgAId, orderBranch1.SalesOrderId, productA.ProductId, baseUomA.ProductUomId, 1m, 1m, 25.00m, 0m, 0m, now)
        ]);

        var orderBranch2 = SalesOrder.CreateDraft(
            orgAId, branch2.BranchId, cashierBranch1.Employee.EmployeeId, $"ORD-SEC2-{Guid.NewGuid():N}"[..16], OrderChannel.POS, "EGP", $"sec2-{Guid.NewGuid():N}", now);
        orderBranch2.ReplaceLines([
            SalesOrderLine.Create(orgAId, orderBranch2.SalesOrderId, productA.ProductId, baseUomA.ProductUomId, 1m, 1m, 25.00m, 0m, 0m, now)
        ]);

        // Seed Tenant B with Admin + BranchScope.ALL (bypasses BranchLocal EnrolledBranchId token restriction).
        var orgB = Organization.Create($"ORGB-{Guid.NewGuid():N}"[..10], "Tenant B Org", "EGP", "Africa/Cairo", TestAddress);
        var branchB = Branch.Create(orgB.OrganizationId, $"BRB-{Guid.NewGuid():N}"[..10], "Tenant B Branch", TestAddress);

        await using (var adminDb = _fixture.CreateAdminDbContext())
        {
            adminDb.Branches.Add(branch2);
            adminDb.SalesOrders.AddRange(orderBranch1, orderBranch2);
            adminDb.Organizations.Add(orgB);
            adminDb.OutboxEventCursors.Add(new OutboxEventCursor(orgB.OrganizationId));
            adminDb.Branches.Add(branchB);
            await adminDb.SaveChangesAsync();
        }

        var adminTenantB = await SeedUserAsync(orgB.OrganizationId, branchB.BranchId, UserRole.Admin, BranchScope.ALL, null, "chk-orgb");

        // 1. Cloud runtime rejects BranchLocal POS checkout mutation -> 404 NOT_FOUND.
        var cloudCashierJwt = IssueJwt(_fixture.CloudFactory.Services, cashierBranch1.User, [branch1Id]);
        using (var cloudClient = _fixture.CloudFactory.CreateClient())
        using (var cloudRequest = CreateCheckoutRequest(orderBranch1.SalesOrderId, cloudCashierJwt, $"cloud-{Guid.NewGuid():N}", 25.00m))
        {
            using var cloudResponse = await cloudClient.SendAsync(cloudRequest);
            var cloudJson = await cloudResponse.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.NotFound, cloudResponse.StatusCode);
            AssertApiErrorEnvelope(cloudJson, ErrorCode.NOT_FOUND);
        }

        using var branchLocalClient = _fixture.BranchLocalFactory.CreateClient();

        // 2. Pharmacist assigned only to Branch 1 attempting checkout on Branch 2 order -> 403 FORBIDDEN_BRANCH.
        var pharmacistJwt = IssueJwt(_fixture.BranchLocalFactory.Services, pharmacistBranch1.User, [branch1Id]);
        using (var pharmBranchRequest = CreateCheckoutRequest(orderBranch2.SalesOrderId, pharmacistJwt, $"pharm-br-{Guid.NewGuid():N}", 25.00m))
        {
            using var pharmBranchResponse = await branchLocalClient.SendAsync(pharmBranchRequest);
            var pharmBranchJson = await pharmBranchResponse.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.Forbidden, pharmBranchResponse.StatusCode);
            AssertApiErrorEnvelope(pharmBranchJson, ErrorCode.FORBIDDEN_BRANCH);
        }

        // 3. Cashier assigned only to Branch 1 attempting checkout on Branch 2 order -> 403 FORBIDDEN_BRANCH.
        var cashierJwt = IssueJwt(_fixture.BranchLocalFactory.Services, cashierBranch1.User, [branch1Id]);
        using (var branchRequest = CreateCheckoutRequest(orderBranch2.SalesOrderId, cashierJwt, $"br-{Guid.NewGuid():N}", 25.00m))
        {
            using var branchResponse = await branchLocalClient.SendAsync(branchRequest);
            var branchJson = await branchResponse.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.Forbidden, branchResponse.StatusCode);
            AssertApiErrorEnvelope(branchJson, ErrorCode.FORBIDDEN_BRANCH);
        }

        // 4. Tenant B Admin attempting checkout on Tenant A's order -> 404 NOT_FOUND under FORCE RLS.
        var tenantBJwt = IssueJwt(_fixture.BranchLocalFactory.Services, adminTenantB.User, Array.Empty<Guid>());
        using (var rlsRequest = CreateCheckoutRequest(orderBranch1.SalesOrderId, tenantBJwt, $"rls-{Guid.NewGuid():N}", 25.00m))
        {
            using var rlsResponse = await branchLocalClient.SendAsync(rlsRequest);
            var rlsJson = await rlsResponse.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.NotFound, rlsResponse.StatusCode);
            AssertApiErrorEnvelope(rlsJson, ErrorCode.NOT_FOUND);
        }

        await using (var verifyBeforeDb = _fixture.CreateAdminDbContext())
        {
            var untouchedOrder1 = await verifyBeforeDb.SalesOrders.AsNoTracking().SingleAsync(o => o.SalesOrderId == orderBranch1.SalesOrderId);
            var untouchedOrder2 = await verifyBeforeDb.SalesOrders.AsNoTracking().SingleAsync(o => o.SalesOrderId == orderBranch2.SalesOrderId);
            Assert.Equal(SalesOrderStatus.DRAFT, untouchedOrder1.OrderStatus);
            Assert.Equal(SalesOrderStatus.DRAFT, untouchedOrder2.OrderStatus);
        }

        // 5. Pharmacist assigned to Branch 1 now has full POS sales parity (PosCashierOrAdmin) -> 200 OK.
        using (var pharmOkRequest = CreateCheckoutRequest(orderBranch1.SalesOrderId, pharmacistJwt, $"pharm-ok-{Guid.NewGuid():N}", 25.00m))
        {
            using var pharmOkResponse = await branchLocalClient.SendAsync(pharmOkRequest);
            Assert.Equal(HttpStatusCode.OK, pharmOkResponse.StatusCode);
        }

        await using var verifyAfterDb = _fixture.CreateAdminDbContext();
        var completedOrder1 = await verifyAfterDb.SalesOrders.AsNoTracking().SingleAsync(o => o.SalesOrderId == orderBranch1.SalesOrderId);
        var stillDraftOrder2 = await verifyAfterDb.SalesOrders.AsNoTracking().SingleAsync(o => o.SalesOrderId == orderBranch2.SalesOrderId);
        Assert.Equal(SalesOrderStatus.COMPLETED, completedOrder1.OrderStatus);
        Assert.Equal(SalesOrderStatus.DRAFT, stillDraftOrder2.OrderStatus);
    }

    private static HttpRequestMessage CreateCheckoutRequest(Guid salesOrderId, string jwt, string idempotencyKey, decimal tenderedAmount)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/sales-orders/{salesOrderId}/complete");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jwt);
        request.Headers.Add("Idempotency-Key", idempotencyKey);
        request.Content = new StringContent(
            JsonSerializer.Serialize(new { cash_tendered_amount = tenderedAmount, method = "CASH" }),
            Encoding.UTF8,
            "application/json");
        return request;
    }

    private async Task<(Employee Employee, UserAccount User)> SeedUserAsync(
        Guid organizationId,
        Guid homeBranchId,
        UserRole role,
        BranchScope branchScope,
        IReadOnlyCollection<Guid>? assignedBranchIds,
        string prefix)
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var employee = Employee.Create(
            organizationId,
            homeBranchId,
            $"EMP-{suffix.ToUpperInvariant()}",
            $"Test {role} {suffix}",
            $"{prefix}.{suffix}@pharmacy.test",
            "+201000000200",
            role.ToString(),
            TestAddress,
            new DateOnly(2025, 1, 1));

        var user = UserAccount.Create(
            organizationId,
            employee.EmployeeId,
            $"{prefix}_{suffix}",
            "pbkdf2-sha256$100000$test$hash",
            role,
            branchScope);

        await using var adminDb = _fixture.CreateAdminDbContext();
        adminDb.Employees.Add(employee);
        adminDb.UserAccounts.Add(user);

        if (assignedBranchIds is not null)
        {
            foreach (var branchId in assignedBranchIds.Distinct())
            {
                adminDb.UserBranchAccesses.Add(UserBranchAccess.Create(organizationId, user.UserId, branchId));
            }
        }

        await adminDb.SaveChangesAsync();
        return (employee, user);
    }

    private async Task<(Product Product, ProductUom BaseUom, InventoryBatch Batch, StockBalance Balance)> SeedSellableStockAsync(
        Guid organizationId,
        Guid sellableLocationId,
        string skuPrefix,
        decimal taxRate,
        decimal unitPrice,
        decimal onHandQtyBase,
        decimal unitCostBase)
    {
        var now = DateTimeOffset.UtcNow;
        var suffix = Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var product = Product.Create(
            organizationId,
            _fixture.BaseFactory.DefaultCategoryId,
            $"{skuPrefix}-{suffix}",
            $"BAR-{suffix}",
            $"Product {skuPrefix} {suffix}",
            "Generic",
            "PharmaCorp",
            "BOX",
            taxRate,
            null,
            true,
            30,
            [new InitialUomDefinition("BOX", "Box", 1m, unitPrice, true, true, true)]);
        var baseUom = product.Uoms.Single(u => u.IsBase);

        var batch = InventoryBatch.CreateDatedBatch(
            organizationId,
            product.ProductId,
            $"LOT-{suffix}",
            DateOnly.FromDateTime(now.UtcDateTime.AddYears(2)),
            new DateOnly(2025, 1, 1),
            BatchQualityStatus.AVAILABLE,
            now);

        var balance = StockBalance.CreateInitial(
            organizationId,
            sellableLocationId,
            batch.BatchId,
            onHandQtyBase,
            unitCostBase,
            now);

        await using var adminDb = _fixture.CreateAdminDbContext();
        adminDb.Products.Add(product);
        adminDb.InventoryBatches.Add(batch);
        adminDb.StockBalances.Add(balance);
        await adminDb.SaveChangesAsync();

        return (product, baseUom, batch, balance);
    }

    private static string IssueJwt(IServiceProvider hostServices, UserAccount user, IReadOnlyCollection<Guid> branchIds)
    {
        using var scope = hostServices.CreateScope();
        var tokenGenerator = scope.ServiceProvider.GetRequiredService<IJwtTokenGenerator>();
        return tokenGenerator.GenerateAccessToken(user, branchIds).Token;
    }

    private static async Task SetTenantConfigAsync(NpgsqlConnection connection, Guid organizationId)
    {
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT set_config('app.organization_id', @orgId, true);";
        cmd.Parameters.AddWithValue("orgId", organizationId.ToString());
        await cmd.ExecuteNonQueryAsync();
    }

    private static async Task<long> CountVisibleRowsAsync(NpgsqlConnection connection, string sql, Guid targetId)
    {
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        cmd.Parameters.AddWithValue("id", targetId);
        var result = await cmd.ExecuteScalarAsync();
        return Convert.ToInt64(result);
    }

    private static void AssertNativeNumber(JsonElement parent, string propertyName, decimal expectedValue)
    {
        var property = parent.GetProperty(propertyName);
        Assert.Equal(JsonValueKind.Number, property.ValueKind);
        Assert.Equal(expectedValue, property.GetDecimal());
    }

    private static void AssertApiErrorEnvelope(string rawJson, ErrorCode expectedCode, string? expectedField = null)
    {
        using var doc = JsonDocument.Parse(rawJson);
        var error = doc.RootElement.GetProperty("error");
        Assert.Equal(expectedCode.ToString(), error.GetProperty("code").GetString());
        Assert.False(string.IsNullOrWhiteSpace(error.GetProperty("trace_id").GetString()));

        if (expectedField is not null)
        {
            var details = error.GetProperty("details").EnumerateArray().ToList();
            Assert.Contains(details, d => d.GetProperty("field").GetString() == expectedField);
        }
    }
}

public sealed class SalesCheckoutEndpointsFixture : IAsyncLifetime
{
    public CustomWebApplicationFactory BaseFactory { get; } = new();
    public WebApplicationFactory<PharmacyERP.Api.Program> BranchLocalFactory { get; private set; } = null!;
    public WebApplicationFactory<PharmacyERP.Api.Program> CloudFactory { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        await BaseFactory.InitializeAsync();
        if (string.IsNullOrWhiteSpace(BaseFactory.AdminConnectionString))
        {
            return;
        }

        await SeedMissingDefaultsAsync();

        BranchLocalFactory = BaseFactory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ERP_RUNTIME_MODE", "BranchLocal");
            builder.UseSetting("ENROLLED_BRANCH_ID", BaseFactory.DefaultBranchId.ToString());
        });

        CloudFactory = BaseFactory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ERP_RUNTIME_MODE", "Cloud");
        });
    }

    public PharmacyDbContext CreateAdminDbContext()
    {
        var options = new DbContextOptionsBuilder<PharmacyDbContext>()
            .UseNpgsql(BaseFactory.AdminConnectionString)
            .Options;

        var tenant = new TenantContext();
        tenant.AllowSystemBypass();
        return new PharmacyDbContext(options, tenant);
    }

    private async Task SeedMissingDefaultsAsync()
    {
        var now = DateTimeOffset.UtcNow;
        var orgId = BaseFactory.DefaultOrganizationId;
        var branchId = BaseFactory.DefaultBranchId;

        await using var adminDb = CreateAdminDbContext();

        if (!await adminDb.OutboxEventCursors.AnyAsync(c => c.OrganizationId == orgId))
        {
            adminDb.OutboxEventCursors.Add(new OutboxEventCursor(orgId));
        }

        if (!await adminDb.InventoryLocations.AnyAsync(l =>
                l.OrganizationId == orgId && l.BranchId == branchId && l.LocationType == LocationType.QUARANTINE && l.IsActive))
        {
            adminDb.InventoryLocations.Add(InventoryLocation.CreateDefaultQuarantine(orgId, branchId, now));
        }

        if (!await adminDb.InventoryLocations.AnyAsync(l =>
                l.OrganizationId == orgId && l.BranchId == branchId && l.LocationType == LocationType.SCRAP && l.IsActive))
        {
            adminDb.InventoryLocations.Add(InventoryLocation.CreateDefaultScrap(orgId, branchId, now));
        }

        await adminDb.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        if (CloudFactory is not null)
        {
            await CloudFactory.DisposeAsync();
        }

        if (BranchLocalFactory is not null)
        {
            await BranchLocalFactory.DisposeAsync();
        }

        await ((IAsyncLifetime)BaseFactory).DisposeAsync();
    }
}

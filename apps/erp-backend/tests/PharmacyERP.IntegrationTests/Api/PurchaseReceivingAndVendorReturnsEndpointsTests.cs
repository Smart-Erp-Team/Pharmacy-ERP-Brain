using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Serialization;
using PharmacyERP.Application.Features.Catalog.DTOs;
using PharmacyERP.Application.Features.Purchasing.DTOs;
using PharmacyERP.Infrastructure.Persistence.Interceptors;
using PharmacyERP.Infrastructure.Persistence.UoW;

namespace PharmacyERP.IntegrationTests.Api;

/// <summary>
/// Live PostgreSQL HTTP endpoint, WAC/pro-rata cost, GS1 DataMatrix readiness, shelf-life RBAC,
/// over-receipt concurrency, vendor return lifecycle, deferred source-ownership trigger,
/// immutability trigger, cross-tenant RLS, runtime-mode, and idempotency integration tests
/// for Stage 3 receiving and vendor returns executed against least-privilege <c>erp_it_app</c>
/// with <c>FORCE ROW LEVEL SECURITY</c> active.
/// </summary>
public sealed class PurchaseReceivingAndVendorReturnsEndpointsTests : IClassFixture<PurchaseReceivingAndVendorReturnsEndpointsFixture>
{
    private static readonly Address TestAddress = new("45 El-Tahrir St", null, "Cairo", "Cairo", "11511", "EG");

    private static readonly JsonSerializerOptions WireJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = false,
        Converters = { new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false) }
    };

    private readonly PurchaseReceivingAndVendorReturnsEndpointsFixture _fixture;

    /// <summary>
    /// Initializes a new instance of <see cref="PurchaseReceivingAndVendorReturnsEndpointsTests"/>.
    /// </summary>
    public PurchaseReceivingAndVendorReturnsEndpointsTests(PurchaseReceivingAndVendorReturnsEndpointsFixture fixture)
    {
        _fixture = fixture;
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task ReceivePurchaseOrder_TwoPartialDeliveriesWithBonusMarginAlertAndWacPrecision_UpdatesStockLedgerOutboxAndStatus()
    {
        var orgId = _fixture.BaseFactory.DefaultOrganizationId;
        var branchId = _fixture.BaseFactory.DefaultBranchId;
        var locationId = _fixture.BaseFactory.DefaultLocationId;
        var businessDate = _fixture.GetOrganizationBusinessDate();

        var pharmacist = await SeedUserAsync(orgId, branchId, UserRole.Pharmacist, BranchScope.ASSIGNED, [branchId], "rcv-e2e");
        var supplier = await SeedSupplierAsync(orgId, "RCV-E2E");

        // Selling prices: primary 50.00 (normal margin), bonus 20.00 (0 cost), margin-alert 35.00 (< 42.5000 incoming cost).
        var primaryProduct = await SeedProductAsync(orgId, "RCV-P1", saleUnitPrice: 50.00m, lotTrackingRequired: true);
        var bonusProduct = await SeedProductAsync(orgId, "RCV-B1", saleUnitPrice: 20.00m, lotTrackingRequired: true);
        var marginAlertProduct = await SeedProductAsync(orgId, "RCV-M1", saleUnitPrice: 35.00m, lotTrackingRequired: true);

        // Sort 3 freshly generated line IDs ascending so additionalCosts (10.00) allocates deterministically:
        // line 1 (80.00 / 160.00 = 5.00), line 2 bonus (0.00), line 3 margin-alert (residual 5.00).
        var sortedLineIds = new[] { Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid() }
            .OrderBy(id => id)
            .ToArray();

        var poId = Guid.NewGuid();
        var primaryLine = PurchaseOrderLine.Create(
            orgId,
            poId,
            primaryProduct.Product.ProductId,
            primaryProduct.BaseUom.ProductUomId,
            enteredOrderedQty: 8m,
            conversionSnapshot: 1m,
            unitCostEntered: 10.00m,
            minRemainingShelfDays: 30,
            poLineId: sortedLineIds[0]);

        var bonusLine = PurchaseOrderLine.Create(
            orgId,
            poId,
            bonusProduct.Product.ProductId,
            bonusProduct.BaseUom.ProductUomId,
            enteredOrderedQty: 4m,
            conversionSnapshot: 1m,
            unitCostEntered: 0.00m,
            minRemainingShelfDays: 0,
            poLineId: sortedLineIds[1]);

        var marginAlertLine = PurchaseOrderLine.Create(
            orgId,
            poId,
            marginAlertProduct.Product.ProductId,
            marginAlertProduct.BaseUom.ProductUomId,
            enteredOrderedQty: 2m,
            conversionSnapshot: 1m,
            unitCostEntered: 40.00m,
            minRemainingShelfDays: 0,
            poLineId: sortedLineIds[2]);

        var po = await SeedOrderedPurchaseOrderAsync(
            orgId,
            supplier.SupplierId,
            branchId,
            pharmacist.Employee.EmployeeId,
            poId,
            additionalCosts: 10.00m,
            lines: [primaryLine, bonusLine, marginAlertLine],
            prefix: "PO-E2E");

        var jwt = IssueJwt(_fixture.BranchLocalFactory.Services, pharmacist.User, [branchId]);
        using var client = _fixture.BranchLocalFactory.CreateClient();

        var expiryLotA = businessDate.AddDays(365);
        var expiryLotB = businessDate.AddDays(540);
        var expiryBonus = businessDate.AddDays(400);
        var expiryMargin = businessDate.AddDays(420);
        var mfgDate = businessDate.AddDays(-30);

        // Delivery 1 (partial): 3 of 8 primary -> LOT-A, 4 of 4 bonus -> LOT-BONUS, 2 of 2 margin-alert -> LOT-MARGIN.
        // Primary released cost = Round(5.00 * (3 / 8), 2, AwayFromZero) = 1.88; incoming = 10 + 1.88/3 = 10.626666... -> 10.6267.
        var delivery1Key = $"rcv-d1-{Guid.NewGuid():N}";
        var delivery1Payload = new
        {
            location_id = locationId,
            received_on = businessDate,
            supplier_invoice_no = "SUP-INV-2026-001",
            note = "Partial delivery 1",
            lines = new object[]
            {
                new
                {
                    po_line_id = primaryLine.PoLineId,
                    product_id = primaryProduct.Product.ProductId,
                    product_uom_id = primaryProduct.BaseUom.ProductUomId,
                    entered_qty = 3m,
                    batch_number = "LOT-A",
                    manufactured_on = mfgDate,
                    expires_on = expiryLotA
                },
                new
                {
                    po_line_id = bonusLine.PoLineId,
                    product_id = bonusProduct.Product.ProductId,
                    product_uom_id = bonusProduct.BaseUom.ProductUomId,
                    entered_qty = 4m,
                    batch_number = "LOT-BONUS",
                    manufactured_on = mfgDate,
                    expires_on = expiryBonus
                },
                new
                {
                    po_line_id = marginAlertLine.PoLineId,
                    product_id = marginAlertProduct.Product.ProductId,
                    product_uom_id = marginAlertProduct.BaseUom.ProductUomId,
                    entered_qty = 2m,
                    batch_number = "LOT-MARGIN",
                    manufactured_on = mfgDate,
                    expires_on = expiryMargin
                }
            }
        };

        using var response1 = await SendJsonAsync(
            client,
            HttpMethod.Post,
            $"/api/v1/purchase-orders/{po.PurchaseOrderId}/receive",
            jwt,
            delivery1Payload,
            delivery1Key);
        var rawJson1 = await response1.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response1.StatusCode);

        using (var doc1 = JsonDocument.Parse(rawJson1))
        {
            var root1 = doc1.RootElement;
            Assert.Equal(po.PurchaseOrderId, root1.GetProperty("purchase_order_id").GetGuid());
            Assert.Equal("PARTIALLY_RECEIVED", root1.GetProperty("purchase_order_status").GetString());
            Assert.Equal("SUP-INV-2026-001", root1.GetProperty("supplier_invoice_no").GetString());
            Assert.Equal(JsonValueKind.String, root1.GetProperty("inventory_txn_id").ValueKind);

            var lines1 = root1.GetProperty("lines");
            Assert.Equal(3, lines1.GetArrayLength());

            AssertNativeNumber(lines1[0], "released_additional_cost", 1.88m);
            AssertNativeNumber(lines1[0], "incoming_unit_cost_base", 10.6267m);
            AssertNativeNumber(lines1[0], "new_location_batch_avg_cost", 10.6267m);
            Assert.False(lines1[0].GetProperty("is_cost_above_selling_price").GetBoolean());

            AssertNativeNumber(lines1[1], "released_additional_cost", 0.00m);
            AssertNativeNumber(lines1[1], "incoming_unit_cost_base", 0.0000m);
            AssertNativeNumber(lines1[1], "new_location_batch_avg_cost", 0.0000m);
            Assert.False(lines1[1].GetProperty("is_cost_above_selling_price").GetBoolean());

            AssertNativeNumber(lines1[2], "released_additional_cost", 5.00m);
            AssertNativeNumber(lines1[2], "incoming_unit_cost_base", 42.5000m);
            AssertNativeNumber(lines1[2], "new_location_batch_avg_cost", 42.5000m);
            AssertNativeNumber(lines1[2], "current_selling_price_base", 35.0000m);
            Assert.True(lines1[2].GetProperty("is_cost_above_selling_price").GetBoolean());
        }

        var dto1 = JsonSerializer.Deserialize<PurchaseReceiptResultDto>(rawJson1, WireJsonOptions);
        Assert.NotNull(dto1);
        Assert.NotNull(dto1.InventoryTxnId);

        var expectedLotABatchId = DeterministicBatchIdGenerator.Generate(orgId, primaryProduct.Product.ProductId, "LOT-A", expiryLotA);
        var expectedBonusBatchId = DeterministicBatchIdGenerator.Generate(orgId, bonusProduct.Product.ProductId, "LOT-BONUS", expiryBonus);
        var expectedMarginBatchId = DeterministicBatchIdGenerator.Generate(orgId, marginAlertProduct.Product.ProductId, "LOT-MARGIN", expiryMargin);

        Assert.Equal(expectedLotABatchId, dto1.Lines[0].BatchId);
        Assert.Equal(expectedBonusBatchId, dto1.Lines[1].BatchId);
        Assert.Equal(expectedMarginBatchId, dto1.Lines[2].BatchId);

        // Delivery 2 (completing PO): split remaining 5 units of primary line across LOT-A (3) and LOT-B (2).
        // Sub-line A (3 into LOT-A): cumulative 6/8 * 5.00 = 3.75, delta = 3.75 - 1.88 = 1.87;
        // incoming = 10 + 1.87/3 = 10.623333... (rounded 10.6233), unrounded used in WAC:
        // WAC = (3 * 10.6267 + 3 * (10 + 1.87/3)) / 6 = (31.8801 + 31.87) / 6 = 10.6250166... -> 10.6250.
        // Sub-line B (2 into LOT-B): cumulative 8/8 * 5.00 = 5.00, delta = 5.00 - 3.75 = 1.25; incoming = 10.6250.
        var delivery2Key = $"rcv-d2-{Guid.NewGuid():N}";
        var delivery2Payload = new
        {
            location_id = locationId,
            received_on = businessDate,
            supplier_invoice_no = "SUP-INV-2026-002",
            note = "Final delivery 2",
            lines = new object[]
            {
                new
                {
                    po_line_id = primaryLine.PoLineId,
                    product_id = primaryProduct.Product.ProductId,
                    product_uom_id = primaryProduct.BaseUom.ProductUomId,
                    entered_qty = 3m,
                    batch_number = "LOT-A",
                    manufactured_on = mfgDate,
                    expires_on = expiryLotA
                },
                new
                {
                    po_line_id = primaryLine.PoLineId,
                    product_id = primaryProduct.Product.ProductId,
                    product_uom_id = primaryProduct.BaseUom.ProductUomId,
                    entered_qty = 2m,
                    batch_number = "LOT-B",
                    manufactured_on = mfgDate,
                    expires_on = expiryLotB
                }
            }
        };

        using var response2 = await SendJsonAsync(
            client,
            HttpMethod.Post,
            $"/api/v1/purchase-orders/{po.PurchaseOrderId}/receive",
            jwt,
            delivery2Payload,
            delivery2Key);
        var rawJson2 = await response2.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response2.StatusCode);

        var dto2 = JsonSerializer.Deserialize<PurchaseReceiptResultDto>(rawJson2, WireJsonOptions);
        Assert.NotNull(dto2);
        Assert.Equal(PurchaseOrderStatus.RECEIVED, dto2.PurchaseOrderStatus);
        Assert.Equal("SUP-INV-2026-002", dto2.SupplierInvoiceNo);
        Assert.Equal(2, dto2.Lines.Count);
        Assert.Equal(1.87m, dto2.Lines[0].ReleasedAdditionalCost);
        Assert.Equal(10.6233m, dto2.Lines[0].IncomingUnitCostBase);
        Assert.Equal(10.6250m, dto2.Lines[0].NewLocationBatchAvgCost);
        Assert.Equal(1.25m, dto2.Lines[1].ReleasedAdditionalCost);
        Assert.Equal(10.6250m, dto2.Lines[1].IncomingUnitCostBase);
        Assert.Equal(10.6250m, dto2.Lines[1].NewLocationBatchAvgCost);

        var expectedLotBBatchId = DeterministicBatchIdGenerator.Generate(orgId, primaryProduct.Product.ProductId, "LOT-B", expiryLotB);
        Assert.Equal(expectedLotABatchId, dto2.Lines[0].BatchId);
        Assert.Equal(expectedLotBBatchId, dto2.Lines[1].BatchId);

        // Verify PostgreSQL state: PO status RECEIVED, deterministic batches, ledger rows with supplier_invoice_no,
        // exact 4-decimal WAC stock balances, AuditLog, OutboxEvent, and 2 RECEIVE_PURCHASE_ORDER SYNC_OUTBOX rows.
        await using var verifyDb = _fixture.CreateAdminDbContext();

        var persistedPo = await verifyDb.PurchaseOrders.AsNoTracking()
            .Include(x => x.Lines)
            .SingleAsync(x => x.PurchaseOrderId == po.PurchaseOrderId);
        Assert.Equal(PurchaseOrderStatus.RECEIVED, persistedPo.Status);
        Assert.Equal(8.0000m, persistedPo.Lines.Single(l => l.PoLineId == primaryLine.PoLineId).ReceivedQtyBase);
        Assert.Equal(4.0000m, persistedPo.Lines.Single(l => l.PoLineId == bonusLine.PoLineId).ReceivedQtyBase);
        Assert.Equal(2.0000m, persistedPo.Lines.Single(l => l.PoLineId == marginAlertLine.PoLineId).ReceivedQtyBase);

        var receiptTxns = await verifyDb.InventoryTxns.AsNoTracking()
            .Include(t => t.Lines)
            .Where(t => t.OrganizationId == orgId && t.PurchaseOrderId == po.PurchaseOrderId)
            .OrderBy(t => t.CreatedAt)
            .ToListAsync();
        Assert.Equal(2, receiptTxns.Count);
        Assert.All(receiptTxns, t =>
        {
            Assert.Equal(InventoryTransactionType.PURCHASE_RECEIPT, t.TransactionType);
            Assert.Equal(InventoryTransactionStatus.POSTED, t.Status);
        });
        Assert.Equal("SUP-INV-2026-001", receiptTxns[0].SupplierInvoiceNo);
        Assert.Equal("SUP-INV-2026-002", receiptTxns[1].SupplierInvoiceNo);

        var lotABalance = await verifyDb.StockBalances.AsNoTracking()
            .SingleAsync(sb => sb.OrganizationId == orgId && sb.LocationId == locationId && sb.BatchId == expectedLotABatchId);
        Assert.Equal(6.0000m, lotABalance.OnHandQtyBase);
        Assert.Equal(10.6250m, lotABalance.AverageUnitCost);

        var lotBBalance = await verifyDb.StockBalances.AsNoTracking()
            .SingleAsync(sb => sb.OrganizationId == orgId && sb.LocationId == locationId && sb.BatchId == expectedLotBBatchId);
        Assert.Equal(2.0000m, lotBBalance.OnHandQtyBase);
        Assert.Equal(10.6250m, lotBBalance.AverageUnitCost);

        var bonusBalance = await verifyDb.StockBalances.AsNoTracking()
            .SingleAsync(sb => sb.OrganizationId == orgId && sb.LocationId == locationId && sb.BatchId == expectedBonusBatchId);
        Assert.Equal(4.0000m, bonusBalance.OnHandQtyBase);
        Assert.Equal(0.0000m, bonusBalance.AverageUnitCost);

        var syncOutboxes = await verifyDb.SyncOutboxes.AsNoTracking()
            .Where(s => s.OrganizationId == orgId
                && s.BranchId == branchId
                && s.OperationType == SyncOperationType.RECEIVE_PURCHASE_ORDER
                && s.AggregateId == po.PurchaseOrderId)
            .OrderBy(s => s.CreatedAt)
            .ToListAsync();
        Assert.Equal(2, syncOutboxes.Count);

        var syncPayload1 = JsonSerializer.Deserialize<ReceivePurchaseOrderSyncPayloadV1>(syncOutboxes[0].Payload, SyncCanonicalJson.SerializerOptions);
        var syncPayload2 = JsonSerializer.Deserialize<ReceivePurchaseOrderSyncPayloadV1>(syncOutboxes[1].Payload, SyncCanonicalJson.SerializerOptions);
        Assert.NotNull(syncPayload1);
        Assert.NotNull(syncPayload2);
        Assert.Equal(PurchaseOrderStatus.PARTIALLY_RECEIVED, syncPayload1.ResultingStatus);
        Assert.Equal("SUP-INV-2026-001", syncPayload1.SupplierInvoiceNo);
        Assert.Equal(PurchaseOrderStatus.RECEIVED, syncPayload2.ResultingStatus);
        Assert.Equal("SUP-INV-2026-002", syncPayload2.SupplierInvoiceNo);

        var auditLogs = await verifyDb.AuditLogs.AsNoTracking()
            .Where(a => a.OrganizationId == orgId && a.EntityName == "PURCHASE_ORDER" && a.EntityId == po.PurchaseOrderId && a.Action == "PO_RECEIVED")
            .ToListAsync();
        Assert.Equal(2, auditLogs.Count);
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task ReceivePurchaseOrder_ManufacturedOnValidation_RejectsFutureOrAfterExpiryWith422()
    {
        var orgId = _fixture.BaseFactory.DefaultOrganizationId;
        var branchId = _fixture.BaseFactory.DefaultBranchId;
        var locationId = _fixture.BaseFactory.DefaultLocationId;
        var businessDate = _fixture.GetOrganizationBusinessDate();

        var pharmacist = await SeedUserAsync(orgId, branchId, UserRole.Pharmacist, BranchScope.ASSIGNED, [branchId], "rcv-mfg");
        var supplier = await SeedSupplierAsync(orgId, "RCV-MFG");
        var product = await SeedProductAsync(orgId, "RCV-MFG", saleUnitPrice: 30.00m, lotTrackingRequired: true);

        var poId = Guid.NewGuid();
        var poLine = PurchaseOrderLine.Create(orgId, poId, product.Product.ProductId, product.BaseUom.ProductUomId, 5m, 1m, 15.00m);
        await SeedOrderedPurchaseOrderAsync(orgId, supplier.SupplierId, branchId, pharmacist.Employee.EmployeeId, poId, 0m, [poLine], "PO-MFG");

        var jwt = IssueJwt(_fixture.BranchLocalFactory.Services, pharmacist.User, [branchId]);
        using var client = _fixture.BranchLocalFactory.CreateClient();

        // 1. manufactured_on > received_on -> 422 VALIDATION_ERROR on lines[0].manufactured_on.
        var futureMfgPayload = new
        {
            location_id = locationId,
            received_on = businessDate,
            lines = new[]
            {
                new
                {
                    po_line_id = poLine.PoLineId,
                    product_id = product.Product.ProductId,
                    product_uom_id = product.BaseUom.ProductUomId,
                    entered_qty = 1m,
                    batch_number = "LOT-MFG-1",
                    manufactured_on = businessDate.AddDays(1),
                    expires_on = businessDate.AddDays(180)
                }
            }
        };

        using (var resp1 = await SendJsonAsync(client, HttpMethod.Post, $"/api/v1/purchase-orders/{poId}/receive", jwt, futureMfgPayload, $"mfg1-{Guid.NewGuid():N}"))
        {
            var json1 = await resp1.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.UnprocessableEntity, resp1.StatusCode);
            AssertApiErrorEnvelope(json1, ErrorCode.VALIDATION_ERROR, expectedField: "lines[0].manufactured_on");
        }

        // 2. manufactured_on >= expires_on -> 422 VALIDATION_ERROR on lines[0].manufactured_on.
        var equalExpiryPayload = new
        {
            location_id = locationId,
            received_on = businessDate,
            lines = new[]
            {
                new
                {
                    po_line_id = poLine.PoLineId,
                    product_id = product.Product.ProductId,
                    product_uom_id = product.BaseUom.ProductUomId,
                    entered_qty = 1m,
                    batch_number = "LOT-MFG-2",
                    manufactured_on = businessDate,
                    expires_on = businessDate
                }
            }
        };

        using (var resp2 = await SendJsonAsync(client, HttpMethod.Post, $"/api/v1/purchase-orders/{poId}/receive", jwt, equalExpiryPayload, $"mfg2-{Guid.NewGuid():N}"))
        {
            var json2 = await resp2.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.UnprocessableEntity, resp2.StatusCode);
            AssertApiErrorEnvelope(json2, ErrorCode.VALIDATION_ERROR, expectedField: "lines[0].manufactured_on");
        }
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task ReceivePurchaseOrder_Gs1DataMatrixReadiness_ResolvesUnknownLotFeedsIntoReceiveAndResolvesMatchedBatch()
    {
        var orgId = _fixture.BaseFactory.DefaultOrganizationId;
        var branchId = _fixture.BaseFactory.DefaultBranchId;
        var locationId = _fixture.BaseFactory.DefaultLocationId;
        var businessDate = _fixture.GetOrganizationBusinessDate();

        var pharmacist = await SeedUserAsync(orgId, branchId, UserRole.Pharmacist, BranchScope.ASSIGNED, [branchId], "rcv-gs1");
        var supplier = await SeedSupplierAsync(orgId, "RCV-GS1");

        // Build a unique 13-digit EAN barcode so GS1 AI(01) 14-digit GTIN ("0" + ean13) resolves cleanly.
        var uniqueDigits = Math.Abs(Guid.NewGuid().GetHashCode()).ToString("D10")[..9];
        var ean13 = $"622{uniqueDigits}4";
        var gtin14 = $"0{ean13}";
        var product = await SeedProductAsync(orgId, "RCV-GS1", saleUnitPrice: 45.00m, lotTrackingRequired: true, explicitBarcode: ean13);

        var poId = Guid.NewGuid();
        var poLine = PurchaseOrderLine.Create(orgId, poId, product.Product.ProductId, product.BaseUom.ProductUomId, 5m, 1m, 20.00m);
        await SeedOrderedPurchaseOrderAsync(orgId, supplier.SupplierId, branchId, pharmacist.Employee.EmployeeId, poId, 0m, [poLine], "PO-GS1");

        var expiry = new DateOnly(2028, 6, 30);
        var lotNumber = $"GS1LOT{uniqueDigits[..4]}";
        var gs1Code = $"(01){gtin14}(17)280630(10){lotNumber}(21)SER991";

        var jwt = IssueJwt(_fixture.BranchLocalFactory.Services, pharmacist.User, [branchId]);
        using var client = _fixture.BranchLocalFactory.CreateClient();

        // 1. Scan unknown incoming lot via live GET /api/v1/products/resolve-barcode.
        var resolveUrl = $"/api/v1/products/resolve-barcode?code={Uri.EscapeDataString(gs1Code)}&branch_id={branchId}";
        ResolvedBarcodeDto? preReceiveResolve;
        using (var resolveReq = new HttpRequestMessage(HttpMethod.Get, resolveUrl))
        {
            resolveReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jwt);
            using var resolveResp = await client.SendAsync(resolveReq);
            var resolveJson = await resolveResp.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.OK, resolveResp.StatusCode);

            using var doc = JsonDocument.Parse(resolveJson);
            var root = doc.RootElement;
            Assert.Equal("GS1_DATAMATRIX", root.GetProperty("format").GetString());
            Assert.Equal(lotNumber, root.GetProperty("batch_number").GetString());
            Assert.Equal("2028-06-30", root.GetProperty("expires_on").GetString());
            Assert.Equal(JsonValueKind.Null, root.GetProperty("matched_batch").ValueKind);
            Assert.Equal(product.Product.ProductId, root.GetProperty("product").GetProperty("product_id").GetGuid());

            preReceiveResolve = JsonSerializer.Deserialize<ResolvedBarcodeDto>(resolveJson, WireJsonOptions);
        }

        Assert.NotNull(preReceiveResolve);
        Assert.NotNull(preReceiveResolve.Product);
        Assert.Null(preReceiveResolve.MatchedBatch);

        // 2. Feed resolved product/batch/expiry directly into POST /purchase-orders/{id}/receive.
        var receivePayload = new
        {
            location_id = locationId,
            received_on = businessDate,
            lines = new[]
            {
                new
                {
                    po_line_id = poLine.PoLineId,
                    product_id = preReceiveResolve.Product.ProductId,
                    product_uom_id = product.BaseUom.ProductUomId,
                    entered_qty = 5m,
                    batch_number = preReceiveResolve.BatchNumber,
                    expires_on = preReceiveResolve.ExpiresOn
                }
            }
        };

        PurchaseReceiptResultDto? receiveResult;
        using (var receiveResp = await SendJsonAsync(client, HttpMethod.Post, $"/api/v1/purchase-orders/{poId}/receive", jwt, receivePayload, $"gs1-rcv-{Guid.NewGuid():N}"))
        {
            var receiveJson = await receiveResp.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.OK, receiveResp.StatusCode);
            receiveResult = JsonSerializer.Deserialize<PurchaseReceiptResultDto>(receiveJson, WireJsonOptions);
        }

        Assert.NotNull(receiveResult);
        var createdBatchId = receiveResult.Lines[0].BatchId;
        Assert.NotNull(createdBatchId);
        Assert.Equal(expiry, receiveResult.Lines[0].ExpiresOn);

        // 3. Re-scan same GS1 DataMatrix -> matched_batch is now populated with the newly created batch.
        using (var postResolveReq = new HttpRequestMessage(HttpMethod.Get, resolveUrl))
        {
            postResolveReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jwt);
            using var postResolveResp = await client.SendAsync(postResolveReq);
            var postResolveJson = await postResolveResp.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.OK, postResolveResp.StatusCode);

            var postResolve = JsonSerializer.Deserialize<ResolvedBarcodeDto>(postResolveJson, WireJsonOptions);
            Assert.NotNull(postResolve);
            Assert.NotNull(postResolve.MatchedBatch);
            Assert.Equal(createdBatchId.Value, postResolve.MatchedBatch.BatchId);
            Assert.Equal(lotNumber, postResolve.MatchedBatch.BatchNumber);
            Assert.Equal(expiry, postResolve.MatchedBatch.ExpiresOn);
        }
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task CancelRemainingPurchaseOrder_ClosesPartialPoWritesSyncOutboxAndPreservesPriorWac()
    {
        var orgId = _fixture.BaseFactory.DefaultOrganizationId;
        var branchId = _fixture.BaseFactory.DefaultBranchId;
        var locationId = _fixture.BaseFactory.DefaultLocationId;
        var businessDate = _fixture.GetOrganizationBusinessDate();

        var pharmacist = await SeedUserAsync(orgId, branchId, UserRole.Pharmacist, BranchScope.ASSIGNED, [branchId], "po-cancel");
        var supplier = await SeedSupplierAsync(orgId, "PO-CAN");
        var product = await SeedProductAsync(orgId, "PO-CAN", saleUnitPrice: 40.00m, lotTrackingRequired: true);

        var poId = Guid.NewGuid();
        var poLine = PurchaseOrderLine.Create(orgId, poId, product.Product.ProductId, product.BaseUom.ProductUomId, 10m, 1m, 10.00m);
        var po = await SeedOrderedPurchaseOrderAsync(orgId, supplier.SupplierId, branchId, pharmacist.Employee.EmployeeId, poId, additionalCosts: 10.00m, [poLine], "PO-CAN");

        var jwt = IssueJwt(_fixture.BranchLocalFactory.Services, pharmacist.User, [branchId]);
        using var client = _fixture.BranchLocalFactory.CreateClient();

        // 1. Receive 4 of 10 units -> PO PARTIALLY_RECEIVED; released = 4.00, incoming WAC = 10 + 4/4 = 11.0000.
        var expiry = businessDate.AddDays(365);
        var receivePayload = new
        {
            location_id = locationId,
            received_on = businessDate,
            lines = new[]
            {
                new
                {
                    po_line_id = poLine.PoLineId,
                    product_id = product.Product.ProductId,
                    product_uom_id = product.BaseUom.ProductUomId,
                    entered_qty = 4m,
                    batch_number = "LOT-CAN-1",
                    expires_on = expiry
                }
            }
        };

        using (var rcvResp = await SendJsonAsync(client, HttpMethod.Post, $"/api/v1/purchase-orders/{poId}/receive", jwt, receivePayload, $"can-rcv-{Guid.NewGuid():N}"))
        {
            Assert.Equal(HttpStatusCode.OK, rcvResp.StatusCode);
        }

        var batchId = DeterministicBatchIdGenerator.Generate(orgId, product.Product.ProductId, "LOT-CAN-1", expiry);

        // 2. Cancel remaining 6 units -> 200 OK, status = CLOSED.
        var cancelPayload = new { reason_code = "SUPPLIER_SHORTAGE", note = "Supplier cannot ship remainder" };
        using (var cancelResp = await SendJsonAsync(client, HttpMethod.Post, $"/api/v1/purchase-orders/{poId}/cancel-remaining", jwt, cancelPayload, $"can-rem-{Guid.NewGuid():N}"))
        {
            var cancelJson = await cancelResp.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.OK, cancelResp.StatusCode);

            using var doc = JsonDocument.Parse(cancelJson);
            var root = doc.RootElement;
            Assert.Equal("CLOSED", root.GetProperty("status").GetString());
            AssertNativeNumber(root, "total_cancelled_qty_base", 6.0000m);
            Assert.Equal("SUPPLIER_SHORTAGE", root.GetProperty("reason_code").GetString());
        }

        // 3. Verify DB: PO CLOSED, line CancelledQtyBase == 6, prior StockBalance.AverageUnitCost untouched (11.0000),
        //    and CANCEL_REMAINING_PURCHASE_ORDER persisted in SYNC_OUTBOX.
        await using (var verifyDb = _fixture.CreateAdminDbContext())
        {
            var closedPo = await verifyDb.PurchaseOrders.AsNoTracking()
                .Include(p => p.Lines)
                .SingleAsync(p => p.PurchaseOrderId == poId);
            Assert.Equal(PurchaseOrderStatus.CLOSED, closedPo.Status);
            Assert.Equal(6.0000m, closedPo.Lines.Single().CancelledQtyBase);

            var balance = await verifyDb.StockBalances.AsNoTracking()
                .SingleAsync(sb => sb.OrganizationId == orgId && sb.LocationId == locationId && sb.BatchId == batchId);
            Assert.Equal(4.0000m, balance.OnHandQtyBase);
            Assert.Equal(11.0000m, balance.AverageUnitCost);

            var syncRow = await verifyDb.SyncOutboxes.AsNoTracking()
                .SingleAsync(s => s.OrganizationId == orgId
                    && s.BranchId == branchId
                    && s.OperationType == SyncOperationType.CANCEL_REMAINING_PURCHASE_ORDER
                    && s.AggregateId == poId);
            var syncPayload = JsonSerializer.Deserialize<CancelRemainingPurchaseOrderSyncPayloadV1>(syncRow.Payload, SyncCanonicalJson.SerializerOptions);
            Assert.NotNull(syncPayload);
            Assert.Equal("SUPPLIER_SHORTAGE", syncPayload.ReasonCode);
            var lineDelta = Assert.Single(syncPayload.LineDeltas);
            Assert.Equal(poLine.PoLineId, lineDelta.PoLineId);
            Assert.Equal(6.0000m, lineDelta.CancelledQtyDeltaBase);
        }

        // 4. Subsequent receive or cancel-remaining on CLOSED PO -> 409 INVALID_STATE_TRANSITION.
        using (var postCloseResp = await SendJsonAsync(client, HttpMethod.Post, $"/api/v1/purchase-orders/{poId}/cancel-remaining", jwt, cancelPayload, $"can-again-{Guid.NewGuid():N}"))
        {
            var json = await postCloseResp.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.Conflict, postCloseResp.StatusCode);
            AssertApiErrorEnvelope(json, ErrorCode.INVALID_STATE_TRANSITION);
        }
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task ReceivePurchaseOrder_ShelfLifePolicyAndRbac_EnforcesExpiryOverridesAndCashier403OnAll8EndpointsAndBranch403()
    {
        var orgId = _fixture.BaseFactory.DefaultOrganizationId;
        var branch1Id = _fixture.BaseFactory.DefaultBranchId;
        var location1Id = _fixture.BaseFactory.DefaultLocationId;
        var businessDate = _fixture.GetOrganizationBusinessDate();

        var admin = await SeedUserAsync(orgId, branch1Id, UserRole.Admin, BranchScope.ALL, null, "pol-adm");
        var pharmacistBranch1 = await SeedUserAsync(orgId, branch1Id, UserRole.Pharmacist, BranchScope.ASSIGNED, [branch1Id], "pol-phm");
        var cashierBranch1 = await SeedUserAsync(orgId, branch1Id, UserRole.Cashier, BranchScope.ASSIGNED, [branch1Id], "pol-csh");

        var supplier = await SeedSupplierAsync(orgId, "POL-SUP");
        var product = await SeedProductAsync(orgId, "POL-PRD", saleUnitPrice: 40.00m, lotTrackingRequired: true);

        var poId = Guid.NewGuid();
        var poLine = PurchaseOrderLine.Create(
            orgId,
            poId,
            product.Product.ProductId,
            product.BaseUom.ProductUomId,
            enteredOrderedQty: 10m,
            conversionSnapshot: 1m,
            unitCostEntered: 10.00m,
            minRemainingShelfDays: 60);
        await SeedOrderedPurchaseOrderAsync(orgId, supplier.SupplierId, branch1Id, admin.Employee.EmployeeId, poId, 0m, [poLine], "PO-POL");

        // Seed Branch 2 + PO + VendorReturn to verify 403 FORBIDDEN_BRANCH for branch-scoped Pharmacist.
        var (branch2Id, location2Id) = await SeedExtraBranchAndLocationAsync(orgId, "POL-BR2");
        var poBranch2Id = Guid.NewGuid();
        var poBranch2Line = PurchaseOrderLine.Create(orgId, poBranch2Id, product.Product.ProductId, product.BaseUom.ProductUomId, 5m, 1m, 10.00m);
        await SeedOrderedPurchaseOrderAsync(orgId, supplier.SupplierId, branch2Id, admin.Employee.EmployeeId, poBranch2Id, 0m, [poBranch2Line], "PO-BR2");

        var vrSeedBatch = await SeedBatchAsync(orgId, product.Product.ProductId, "LOT-POL-VR");
        var vrBranch1 = await SeedDraftVendorReturnAsync(orgId, supplier.SupplierId, branch1Id, admin.Employee.EmployeeId, poLine.PoLineId, product.Product.ProductId, vrSeedBatch.BatchId, location1Id, "VR-POL1");
        var vrBranch2 = await SeedDraftVendorReturnAsync(orgId, supplier.SupplierId, branch2Id, admin.Employee.EmployeeId, poBranch2Line.PoLineId, product.Product.ProductId, vrSeedBatch.BatchId, location2Id, "VR-POL2");

        var adminJwt = IssueJwt(_fixture.BranchLocalFactory.Services, admin.User, [branch1Id, branch2Id]);
        var pharmacistJwt = IssueJwt(_fixture.BranchLocalFactory.Services, pharmacistBranch1.User, [branch1Id]);
        var cashierJwt = IssueJwt(_fixture.BranchLocalFactory.Services, cashierBranch1.User, [branch1Id]);

        using var client = _fixture.BranchLocalFactory.CreateClient();

        // 1. Expired lot (expires_on == received_on) -> 422 EXPIRY_POLICY_VIOLATION even for Admin with override_reason.
        var expiredPayload = new
        {
            location_id = location1Id,
            received_on = businessDate,
            lines = new[]
            {
                new
                {
                    po_line_id = poLine.PoLineId,
                    product_id = product.Product.ProductId,
                    product_uom_id = product.BaseUom.ProductUomId,
                    entered_qty = 1m,
                    batch_number = "LOT-EXP",
                    expires_on = businessDate,
                    override_reason = "Emergency override attempt"
                }
            }
        };

        using (var expResp = await SendJsonAsync(client, HttpMethod.Post, $"/api/v1/purchase-orders/{poId}/receive", adminJwt, expiredPayload, $"exp-{Guid.NewGuid():N}"))
        {
            var json = await expResp.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.UnprocessableEntity, expResp.StatusCode);
            AssertApiErrorEnvelope(json, ErrorCode.EXPIRY_POLICY_VIOLATION, expectedField: "lines[0].expires_on");
        }

        // 2. Short shelf-life (< 60 days) WITHOUT override_reason -> 422 EXPIRY_POLICY_VIOLATION.
        var shortExpiry = businessDate.AddDays(30);
        var shortNoOverridePayload = new
        {
            location_id = location1Id,
            received_on = businessDate,
            lines = new[]
            {
                new
                {
                    po_line_id = poLine.PoLineId,
                    product_id = product.Product.ProductId,
                    product_uom_id = product.BaseUom.ProductUomId,
                    entered_qty = 2m,
                    batch_number = "LOT-SHORT",
                    expires_on = shortExpiry
                }
            }
        };

        using (var shortResp = await SendJsonAsync(client, HttpMethod.Post, $"/api/v1/purchase-orders/{poId}/receive", adminJwt, shortNoOverridePayload, $"short-no-{Guid.NewGuid():N}"))
        {
            var json = await shortResp.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.UnprocessableEntity, shortResp.StatusCode);
            AssertApiErrorEnvelope(json, ErrorCode.EXPIRY_POLICY_VIOLATION, expectedField: "lines[0].expires_on");
        }

        // 3. Short shelf-life WITH override_reason: Pharmacist -> 403 FORBIDDEN; Admin -> 200 OK + audit trail records override_reason.
        var shortWithOverridePayload = new
        {
            location_id = location1Id,
            received_on = businessDate,
            lines = new[]
            {
                new
                {
                    po_line_id = poLine.PoLineId,
                    product_id = product.Product.ProductId,
                    product_uom_id = product.BaseUom.ProductUomId,
                    entered_qty = 2m,
                    batch_number = "LOT-SHORT",
                    expires_on = shortExpiry,
                    override_reason = "Approved fast-moving seasonal demand"
                }
            }
        };

        using (var pharmShortResp = await SendJsonAsync(client, HttpMethod.Post, $"/api/v1/purchase-orders/{poId}/receive", pharmacistJwt, shortWithOverridePayload, $"short-phm-{Guid.NewGuid():N}"))
        {
            var json = await pharmShortResp.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.Forbidden, pharmShortResp.StatusCode);
            AssertApiErrorEnvelope(json, ErrorCode.FORBIDDEN, expectedField: "lines[0].override_reason");
        }

        using (var adminShortResp = await SendJsonAsync(client, HttpMethod.Post, $"/api/v1/purchase-orders/{poId}/receive", adminJwt, shortWithOverridePayload, $"short-adm-{Guid.NewGuid():N}"))
        {
            Assert.Equal(HttpStatusCode.OK, adminShortResp.StatusCode);
        }

        await using (var verifyDb = _fixture.CreateAdminDbContext())
        {
            var audit = await verifyDb.AuditLogs.AsNoTracking()
                .SingleAsync(a => a.OrganizationId == orgId && a.EntityName == "PURCHASE_ORDER" && a.EntityId == poId && a.Action == "PO_RECEIVED");
            Assert.NotNull(audit.AfterData);
            Assert.Contains("Approved fast-moving seasonal demand", audit.AfterData, StringComparison.Ordinal);
        }

        // 4. Cashier receives 403 FORBIDDEN on all 8 receiving & vendor return endpoints.
        var cashierCalls = new (HttpMethod Method, string Url, object? Body)[]
        {
            (HttpMethod.Post, $"/api/v1/purchase-orders/{poId}/receive", shortNoOverridePayload),
            (HttpMethod.Post, $"/api/v1/purchase-orders/{poId}/cancel-remaining", new { reason_code = "CLOSE" }),
            (HttpMethod.Get, "/api/v1/vendor-returns", null),
            (HttpMethod.Get, $"/api/v1/vendor-returns/{vrBranch1.VendorReturnId}", null),
            (HttpMethod.Post, "/api/v1/vendor-returns", new { supplier_id = supplier.SupplierId, branch_id = branch1Id, lines = new[] { new { purchase_order_line_id = poLine.PoLineId, batch_id = _fixture.BaseFactory.DefaultBatchId, location_id = location1Id, quantity_base = 1m, reason_code = "DAMAGED" } } }),
            (HttpMethod.Patch, $"/api/v1/vendor-returns/{vrBranch1.VendorReturnId}", new { reason_code = "UPDATED" }),
            (HttpMethod.Post, $"/api/v1/vendor-returns/{vrBranch1.VendorReturnId}/cancel", new { reason_code = "CANCEL" }),
            (HttpMethod.Post, $"/api/v1/vendor-returns/{vrBranch1.VendorReturnId}/post", new { })
        };

        Assert.Equal(8, cashierCalls.Length);
        foreach (var (method, url, body) in cashierCalls)
        {
            using var resp = await SendJsonAsync(client, method, url, cashierJwt, body, body is null ? null : $"csh-{Guid.NewGuid():N}");
            Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
        }

        // 5. Branch-scoped Pharmacist assigned to Branch 1 targeting Branch 2 PO & VendorReturn -> 403 FORBIDDEN_BRANCH.
        using (var branchPoResp = await SendJsonAsync(client, HttpMethod.Post, $"/api/v1/purchase-orders/{poBranch2Id}/receive", pharmacistJwt, shortNoOverridePayload, $"br2-po-{Guid.NewGuid():N}"))
        {
            var json = await branchPoResp.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.Forbidden, branchPoResp.StatusCode);
            AssertApiErrorEnvelope(json, ErrorCode.FORBIDDEN_BRANCH);
        }

        using (var branchVrGetResp = await SendJsonAsync(client, HttpMethod.Get, $"/api/v1/vendor-returns/{vrBranch2.VendorReturnId}", pharmacistJwt))
        {
            var json = await branchVrGetResp.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.Forbidden, branchVrGetResp.StatusCode);
            AssertApiErrorEnvelope(json, ErrorCode.FORBIDDEN_BRANCH);
        }

        using (var branchVrFilterResp = await SendJsonAsync(client, HttpMethod.Get, $"/api/v1/vendor-returns?branch_id={branch2Id}", pharmacistJwt))
        {
            var json = await branchVrFilterResp.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.Forbidden, branchVrFilterResp.StatusCode);
            AssertApiErrorEnvelope(json, ErrorCode.FORBIDDEN_BRANCH);
        }
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task ReceivePurchaseOrder_EightParallelRequests_SerializesWithoutOverReceiptOrServerErrors()
    {
        var orgId = _fixture.BaseFactory.DefaultOrganizationId;
        var branchId = _fixture.BaseFactory.DefaultBranchId;
        var locationId = _fixture.BaseFactory.DefaultLocationId;
        var businessDate = _fixture.GetOrganizationBusinessDate();

        var pharmacist = await SeedUserAsync(orgId, branchId, UserRole.Pharmacist, BranchScope.ASSIGNED, [branchId], "rcv-conc");
        var supplier = await SeedSupplierAsync(orgId, "RCV-CONC");
        var product = await SeedProductAsync(orgId, "RCV-CONC", saleUnitPrice: 25.00m, lotTrackingRequired: true);

        var poId = Guid.NewGuid();
        var poLine = PurchaseOrderLine.Create(orgId, poId, product.Product.ProductId, product.BaseUom.ProductUomId, 100m, 1m, 12.00m);
        await SeedOrderedPurchaseOrderAsync(orgId, supplier.SupplierId, branchId, pharmacist.Employee.EmployeeId, poId, 0m, [poLine], "PO-CONC");

        var jwt = IssueJwt(_fixture.BranchLocalFactory.Services, pharmacist.User, [branchId]);
        using var client = _fixture.BranchLocalFactory.CreateClient();

        var expiry = businessDate.AddDays(365);
        var startGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var tasks = Enumerable.Range(0, 8).Select(async index =>
        {
            await startGate.Task;

            var payload = new
            {
                location_id = locationId,
                received_on = businessDate,
                lines = new[]
                {
                    new
                    {
                        po_line_id = poLine.PoLineId,
                        product_id = product.Product.ProductId,
                        product_uom_id = product.BaseUom.ProductUomId,
                        entered_qty = 40m,
                        batch_number = "LOT-CONC-1",
                        expires_on = expiry
                    }
                }
            };

            using var resp = await SendJsonAsync(
                client,
                HttpMethod.Post,
                $"/api/v1/purchase-orders/{poId}/receive",
                jwt,
                payload,
                $"conc-{index}-{Guid.NewGuid():N}");
            var body = await resp.Content.ReadAsStringAsync();
            return (resp.StatusCode, Body: body);
        }).ToArray();

        startGate.SetResult();
        var results = await Task.WhenAll(tasks);

        var succeeded = results.Where(r => r.StatusCode == HttpStatusCode.OK).ToList();
        var rejected = results.Where(r => r.StatusCode == HttpStatusCode.UnprocessableEntity).ToList();

        Assert.Equal(8, succeeded.Count + rejected.Count);
        Assert.Equal(2, succeeded.Count);
        Assert.Equal(6, rejected.Count);
        Assert.DoesNotContain(results, r => (int)r.StatusCode >= 500);

        foreach (var failure in rejected)
        {
            AssertApiErrorEnvelope(failure.Body, ErrorCode.VALIDATION_ERROR, expectedField: "lines[0].entered_accepted_qty");
        }

        var batchId = DeterministicBatchIdGenerator.Generate(orgId, product.Product.ProductId, "LOT-CONC-1", expiry);

        await using var verifyDb = _fixture.CreateAdminDbContext();
        var persistedPo = await verifyDb.PurchaseOrders.AsNoTracking()
            .Include(p => p.Lines)
            .SingleAsync(p => p.PurchaseOrderId == poId);
        Assert.Equal(PurchaseOrderStatus.PARTIALLY_RECEIVED, persistedPo.Status);
        Assert.Equal(80.0000m, persistedPo.Lines.Single().ReceivedQtyBase);

        var balance = await verifyDb.StockBalances.AsNoTracking()
            .SingleAsync(sb => sb.OrganizationId == orgId && sb.LocationId == locationId && sb.BatchId == batchId);
        Assert.Equal(80.0000m, balance.OnHandQtyBase);
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task VendorReturns_LifecycleImmutabilityGuardsOverReturnAndOutOfStock_EnforcedEndToEnd()
    {
        var orgId = _fixture.BaseFactory.DefaultOrganizationId;
        var branchId = _fixture.BaseFactory.DefaultBranchId;
        var locationId = _fixture.BaseFactory.DefaultLocationId;
        var businessDate = _fixture.GetOrganizationBusinessDate();

        var pharmacist = await SeedUserAsync(orgId, branchId, UserRole.Pharmacist, BranchScope.ASSIGNED, [branchId], "vr-e2e");
        var supplier = await SeedSupplierAsync(orgId, "VR-E2E");
        var product = await SeedProductAsync(orgId, "VR-E2E", saleUnitPrice: 30.00m, lotTrackingRequired: true);

        var poId = Guid.NewGuid();
        var poLine = PurchaseOrderLine.Create(orgId, poId, product.Product.ProductId, product.BaseUom.ProductUomId, 10m, 1m, 15.00m);
        await SeedOrderedPurchaseOrderAsync(orgId, supplier.SupplierId, branchId, pharmacist.Employee.EmployeeId, poId, 0m, [poLine], "PO-VR");

        var jwt = IssueJwt(_fixture.BranchLocalFactory.Services, pharmacist.User, [branchId]);
        using var client = _fixture.BranchLocalFactory.CreateClient();

        var expiry = businessDate.AddDays(365);
        var receivePayload = new
        {
            location_id = locationId,
            received_on = businessDate,
            lines = new[]
            {
                new
                {
                    po_line_id = poLine.PoLineId,
                    product_id = product.Product.ProductId,
                    product_uom_id = product.BaseUom.ProductUomId,
                    entered_qty = 10m,
                    batch_number = "LOT-VR-1",
                    expires_on = expiry
                }
            }
        };

        PurchaseReceiptResultDto? receiptDto;
        using (var rcvResp = await SendJsonAsync(client, HttpMethod.Post, $"/api/v1/purchase-orders/{poId}/receive", jwt, receivePayload, $"vr-rcv-{Guid.NewGuid():N}"))
        {
            var json = await rcvResp.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.OK, rcvResp.StatusCode);
            receiptDto = JsonSerializer.Deserialize<PurchaseReceiptResultDto>(json, WireJsonOptions);
        }

        var batchId = receiptDto!.Lines[0].BatchId!.Value;

        // 1. Over-return exceeding net received qty (11 > 10) -> 422 VALIDATION_ERROR on lines[0].quantity_base.
        var overReturnPayload = new
        {
            supplier_id = supplier.SupplierId,
            branch_id = branchId,
            reason_code = "DAMAGED",
            lines = new[]
            {
                new
                {
                    purchase_order_line_id = poLine.PoLineId,
                    batch_id = batchId,
                    location_id = locationId,
                    quantity_base = 11m,
                    reason_code = "DAMAGED"
                }
            }
        };

        using (var overResp = await SendJsonAsync(client, HttpMethod.Post, "/api/v1/vendor-returns", jwt, overReturnPayload, $"vr-over-{Guid.NewGuid():N}"))
        {
            var json = await overResp.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.UnprocessableEntity, overResp.StatusCode);
            AssertApiErrorEnvelope(json, ErrorCode.VALIDATION_ERROR, expectedField: "lines[0].quantity_base");
        }

        // 2. POST /api/v1/vendor-returns -> 201 Created + Location header.
        var createPayload = new
        {
            supplier_id = supplier.SupplierId,
            branch_id = branchId,
            reason_code = "DAMAGED",
            note = "Initial draft",
            lines = new[]
            {
                new
                {
                    purchase_order_line_id = poLine.PoLineId,
                    batch_id = batchId,
                    location_id = locationId,
                    quantity_base = 2m,
                    reason_code = "DAMAGED"
                }
            }
        };

        VendorReturnDto? createdDto;
        using (var createResp = await SendJsonAsync(client, HttpMethod.Post, "/api/v1/vendor-returns", jwt, createPayload, $"vr-cr-{Guid.NewGuid():N}"))
        {
            var json = await createResp.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
            createdDto = JsonSerializer.Deserialize<VendorReturnDto>(json, WireJsonOptions);
            Assert.NotNull(createdDto);
            Assert.Equal($"/api/v1/vendor-returns/{createdDto.VendorReturnId}", createResp.Headers.Location?.OriginalString);
            Assert.Equal(VendorReturnStatus.DRAFT, createdDto.Status);
        }

        var vrId = createdDto.VendorReturnId;

        // 3. PATCH /api/v1/vendor-returns/{id} on DRAFT -> 200 OK updating header and lines (4 units).
        var patchPayload = new
        {
            reason_code = "NEAR_EXPIRY",
            note = "Updated draft to 4 units",
            lines = new[]
            {
                new
                {
                    purchase_order_line_id = poLine.PoLineId,
                    batch_id = batchId,
                    location_id = locationId,
                    quantity_base = 4m,
                    reason_code = "NEAR_EXPIRY"
                }
            }
        };

        using (var patchResp = await SendJsonAsync(client, HttpMethod.Patch, $"/api/v1/vendor-returns/{vrId}", jwt, patchPayload, $"vr-pat-{Guid.NewGuid():N}"))
        {
            var json = await patchResp.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.OK, patchResp.StatusCode);
            var patchedDto = JsonSerializer.Deserialize<VendorReturnDto>(json, WireJsonOptions);
            Assert.NotNull(patchedDto);
            Assert.Equal("NEAR_EXPIRY", patchedDto.ReasonCode);
            Assert.Equal(4.0000m, Assert.Single(patchedDto.Lines).QuantityBase);
        }

        // 4. Create & cancel a second draft -> CANCELLED, then verify PATCH after CANCELLED -> 409 INVALID_STATE_TRANSITION.
        Guid cancelledVrId;
        using (var c2Resp = await SendJsonAsync(client, HttpMethod.Post, "/api/v1/vendor-returns", jwt, createPayload, $"vr-c2-{Guid.NewGuid():N}"))
        {
            Assert.Equal(HttpStatusCode.Created, c2Resp.StatusCode);
            cancelledVrId = (await c2Resp.Content.ReadFromJsonAsync<VendorReturnDto>(WireJsonOptions))!.VendorReturnId;
        }

        using (var cancelResp = await SendJsonAsync(client, HttpMethod.Post, $"/api/v1/vendor-returns/{cancelledVrId}/cancel", jwt, new { reason_code = "NO_LONGER_NEEDED" }, $"vr-can-{Guid.NewGuid():N}"))
        {
            var json = await cancelResp.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.OK, cancelResp.StatusCode);
            var cancelledDto = JsonSerializer.Deserialize<VendorReturnDto>(json, WireJsonOptions);
            Assert.Equal(VendorReturnStatus.CANCELLED, cancelledDto!.Status);
        }

        using (var patchCancelledResp = await SendJsonAsync(client, HttpMethod.Patch, $"/api/v1/vendor-returns/{cancelledVrId}", jwt, new { note = "Should fail" }, $"vr-pat-can-{Guid.NewGuid():N}"))
        {
            var json = await patchCancelledResp.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.Conflict, patchCancelledResp.StatusCode);
            AssertApiErrorEnvelope(json, ErrorCode.INVALID_STATE_TRANSITION);
        }

        // 5. POST /api/v1/vendor-returns/{id}/post -> 200 OK, VENDOR_RETURN_OUT (-4 @ 15.0000), StockBalance decremented (6),
        //    unchanged AverageUnitCost (15.0000), POST_VENDOR_RETURN in SYNC_OUTBOX.
        VendorReturnDto? postedDto;
        using (var postResp = await SendJsonAsync(client, HttpMethod.Post, $"/api/v1/vendor-returns/{vrId}/post", jwt, new { }, $"vr-post-{Guid.NewGuid():N}"))
        {
            var json = await postResp.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.OK, postResp.StatusCode);
            postedDto = JsonSerializer.Deserialize<VendorReturnDto>(json, WireJsonOptions);
            Assert.NotNull(postedDto);
            Assert.Equal(VendorReturnStatus.POSTED, postedDto.Status);
            Assert.NotNull(postedDto.InventoryTxnId);
        }

        var postedLineId = Assert.Single(postedDto.Lines).VendorReturnLineId;

        // PATCH after POSTED -> 409 INVALID_STATE_TRANSITION.
        using (var patchPostedResp = await SendJsonAsync(client, HttpMethod.Patch, $"/api/v1/vendor-returns/{vrId}", jwt, new { note = "Tamper" }, $"vr-pat-post-{Guid.NewGuid():N}"))
        {
            var json = await patchPostedResp.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.Conflict, patchPostedResp.StatusCode);
            AssertApiErrorEnvelope(json, ErrorCode.INVALID_STATE_TRANSITION);
        }

        await using (var verifyDb = _fixture.CreateAdminDbContext())
        {
            var ledgerTxn = await verifyDb.InventoryTxns.AsNoTracking()
                .Include(t => t.Lines)
                .SingleAsync(t => t.InventoryTxnId == postedDto.InventoryTxnId!.Value);
            Assert.Equal(InventoryTransactionType.VENDOR_RETURN_OUT, ledgerTxn.TransactionType);
            Assert.Equal(InventoryTransactionStatus.POSTED, ledgerTxn.Status);
            var ledgerLine = Assert.Single(ledgerTxn.Lines);
            Assert.Equal(-4.0000m, ledgerLine.QuantityDeltaBase);
            Assert.Equal(15.0000m, ledgerLine.UnitCostBase);
            Assert.Equal(postedLineId, ledgerLine.VendorReturnLineId);

            var balance = await verifyDb.StockBalances.AsNoTracking()
                .SingleAsync(sb => sb.OrganizationId == orgId && sb.LocationId == locationId && sb.BatchId == batchId);
            Assert.Equal(6.0000m, balance.OnHandQtyBase);
            Assert.Equal(15.0000m, balance.AverageUnitCost);

            var syncRow = await verifyDb.SyncOutboxes.AsNoTracking()
                .SingleAsync(s => s.OrganizationId == orgId
                    && s.BranchId == branchId
                    && s.OperationType == SyncOperationType.POST_VENDOR_RETURN
                    && s.AggregateId == vrId);
            var syncPayload = JsonSerializer.Deserialize<PostVendorReturnSyncPayloadV1>(syncRow.Payload, SyncCanonicalJson.SerializerOptions);
            Assert.NotNull(syncPayload);
            Assert.Equal(vrId, syncPayload.VendorReturn.VendorReturnId);
            Assert.Equal(ledgerTxn.InventoryTxnId, syncPayload.VendorReturnOutTxn.InventoryTxnId);
        }

        // 6. PostgreSQL immutability triggers block UPDATE/DELETE on posted VENDOR_RETURN & VENDOR_RETURN_LINE,
        //    and block post-commit INSERT into VENDOR_RETURN_LINE for a posted parent.
        await AssertSqlStateAsync(orgId, "P0001", "UPDATE purchasing.\"VENDOR_RETURN\" SET note = 'tampered' WHERE vendor_return_id = @id;", ("@id", vrId));
        await AssertSqlStateAsync(orgId, "P0001", "DELETE FROM purchasing.\"VENDOR_RETURN\" WHERE vendor_return_id = @id;", ("@id", vrId));
        await AssertSqlStateAsync(orgId, "P0001", "UPDATE purchasing.\"VENDOR_RETURN_LINE\" SET quantity_base = 9.0000 WHERE vendor_return_line_id = @id;", ("@id", postedLineId));
        await AssertSqlStateAsync(orgId, "P0001", "DELETE FROM purchasing.\"VENDOR_RETURN_LINE\" WHERE vendor_return_line_id = @id;", ("@id", postedLineId));
        await AssertSqlStateAsync(
            orgId,
            "P0001",
            @"INSERT INTO purchasing.""VENDOR_RETURN_LINE"" (vendor_return_line_id, organization_id, vendor_return_id, branch_id, purchase_order_line_id, product_id, batch_id, location_id, quantity_base, unit_cost_snapshot, reason_code)
              VALUES (@id, @org, @vr, @branch, @poLine, @prod, @batch, @loc, 1.0000, 15.0000, 'DAMAGED');",
            ("@id", Guid.NewGuid()),
            ("@org", orgId),
            ("@vr", vrId),
            ("@branch", branchId),
            ("@poLine", poLine.PoLineId),
            ("@prod", product.Product.ProductId),
            ("@batch", batchId),
            ("@loc", locationId));

        // 7. Insufficient on-hand qty -> 409 OUT_OF_STOCK:
        //    Create a draft for 5 units (eligible vs remaining net received 10 - 4 = 6), reduce StockBalance to 2, then POST -> 409 OUT_OF_STOCK.
        var oosDraftPayload = new
        {
            supplier_id = supplier.SupplierId,
            branch_id = branchId,
            reason_code = "DAMAGED",
            lines = new[]
            {
                new
                {
                    purchase_order_line_id = poLine.PoLineId,
                    batch_id = batchId,
                    location_id = locationId,
                    quantity_base = 5m,
                    reason_code = "DAMAGED"
                }
            }
        };

        Guid oosVrId;
        using (var oosDraftResp = await SendJsonAsync(client, HttpMethod.Post, "/api/v1/vendor-returns", jwt, oosDraftPayload, $"vr-oos-d-{Guid.NewGuid():N}"))
        {
            Assert.Equal(HttpStatusCode.Created, oosDraftResp.StatusCode);
            oosVrId = (await oosDraftResp.Content.ReadFromJsonAsync<VendorReturnDto>(WireJsonOptions))!.VendorReturnId;
        }

        await using (var adminDb = _fixture.CreateAdminDbContext())
        {
            var sb = await adminDb.StockBalances.SingleAsync(x => x.OrganizationId == orgId && x.LocationId == locationId && x.BatchId == batchId);
            sb.ApplyOutgoingStock(4m, DateTimeOffset.UtcNow);
            await adminDb.SaveChangesAsync();
        }

        using (var oosPostResp = await SendJsonAsync(client, HttpMethod.Post, $"/api/v1/vendor-returns/{oosVrId}/post", jwt, new { }, $"vr-oos-p-{Guid.NewGuid():N}"))
        {
            var json = await oosPostResp.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.Conflict, oosPostResp.StatusCode);
            AssertApiErrorEnvelope(json, ErrorCode.OUT_OF_STOCK);
        }
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task DeferredSourceOwnershipTriggers_RejectMismatchedPoLineAndVendorReturnLineAtCommitViaAppDbContext()
    {
        var orgId = _fixture.BaseFactory.DefaultOrganizationId;
        var branchId = _fixture.BaseFactory.DefaultBranchId;
        var locationId = _fixture.BaseFactory.DefaultLocationId;
        var now = DateTimeOffset.UtcNow;

        var pharmacist = await SeedUserAsync(orgId, branchId, UserRole.Pharmacist, BranchScope.ASSIGNED, [branchId], "dtrig");
        var supplier = await SeedSupplierAsync(orgId, "DTRIG");
        var product = await SeedProductAsync(orgId, "DTRIG", saleUnitPrice: 30.00m, lotTrackingRequired: true);

        var poAId = Guid.NewGuid();
        var poALine = PurchaseOrderLine.Create(orgId, poAId, product.Product.ProductId, product.BaseUom.ProductUomId, 5m, 1m, 10m);
        await SeedOrderedPurchaseOrderAsync(orgId, supplier.SupplierId, branchId, pharmacist.Employee.EmployeeId, poAId, 0m, [poALine], "PO-DTA");

        var poBId = Guid.NewGuid();
        var poBLine = PurchaseOrderLine.Create(orgId, poBId, product.Product.ProductId, product.BaseUom.ProductUomId, 5m, 1m, 10m);
        await SeedOrderedPurchaseOrderAsync(orgId, supplier.SupplierId, branchId, pharmacist.Employee.EmployeeId, poBId, 0m, [poBLine], "PO-DTB");

        var batch = await SeedBatchAsync(orgId, product.Product.ProductId, "LOT-DTRIG");
        var vrA = await SeedDraftVendorReturnAsync(orgId, supplier.SupplierId, branchId, pharmacist.Employee.EmployeeId, poALine.PoLineId, product.Product.ProductId, batch.BatchId, locationId, "VR-DTA");
        var vrB = await SeedDraftVendorReturnAsync(orgId, supplier.SupplierId, branchId, pharmacist.Employee.EmployeeId, poBLine.PoLineId, product.Product.ProductId, batch.BatchId, locationId, "VR-DTB");
        var vrBLineId = vrB.Lines.Single().VendorReturnLineId;

        // 1. PURCHASE_RECEIPT linked to PO A with line referencing PO B's po_line_id:
        //    SaveChangesAsync succeeds (constraint trigger is DEFERRABLE INITIALLY DEFERRED); CommitTransactionAsync throws P0001.
        await using (var db = _fixture.CreateAppDbContext(orgId, out var tenantContext))
        {
            await using var uow = new UnitOfWork(db, tenantContext);
            await uow.BeginTransactionAsync();

            var txn = InventoryTxn.CreateDraft(
                orgId,
                branchId,
                $"TXN-DTA-{Guid.NewGuid():N}"[..16],
                InventoryTransactionType.PURCHASE_RECEIPT,
                $"idem-dta-{Guid.NewGuid():N}",
                pharmacist.Employee.EmployeeId,
                now,
                purchaseOrderId: poAId);
            txn.AddLine(
                product.Product.ProductId,
                locationId,
                batch.BatchId,
                product.BaseUom.ProductUomId,
                1m,
                1m,
                1m,
                10m,
                salesOrderLineId: null,
                salesReturnLineId: null,
                purchaseOrderLineId: poBLine.PoLineId,
                vendorReturnLineId: null);

            db.InventoryTxns.Add(txn);
            await uow.SaveChangesAsync();

            var commitEx = await Assert.ThrowsAsync<PostgresException>(() => uow.CommitTransactionAsync());
            Assert.Equal("P0001", commitEx.SqlState);
        }

        // 2. VENDOR_RETURN_OUT linked to VR A with line referencing VR B's vendor_return_line_id:
        //    SaveChangesAsync succeeds; CommitTransactionAsync throws P0001.
        await using (var db = _fixture.CreateAppDbContext(orgId, out var tenantContext))
        {
            await using var uow = new UnitOfWork(db, tenantContext);
            await uow.BeginTransactionAsync();

            var txn = InventoryTxn.CreateDraft(
                orgId,
                branchId,
                $"TXN-DTB-{Guid.NewGuid():N}"[..16],
                InventoryTransactionType.VENDOR_RETURN_OUT,
                $"idem-dtb-{Guid.NewGuid():N}",
                pharmacist.Employee.EmployeeId,
                now,
                vendorReturnId: vrA.VendorReturnId);
            txn.AddLine(
                product.Product.ProductId,
                locationId,
                batch.BatchId,
                product.BaseUom.ProductUomId,
                1m,
                1m,
                -1m,
                10m,
                salesOrderLineId: null,
                salesReturnLineId: null,
                purchaseOrderLineId: null,
                vendorReturnLineId: vrBLineId);

            db.InventoryTxns.Add(txn);
            await uow.SaveChangesAsync();

            var commitEx = await Assert.ThrowsAsync<PostgresException>(() => uow.CommitTransactionAsync());
            Assert.Equal("P0001", commitEx.SqlState);
        }
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task PurchaseReceivingAndVendorReturns_CloudRuntime_CrossTenantRls_AndIdempotency_Enforced()
    {
        var orgAId = _fixture.BaseFactory.DefaultOrganizationId;
        var branchAId = _fixture.BaseFactory.DefaultBranchId;
        var locationAId = _fixture.BaseFactory.DefaultLocationId;
        var businessDate = _fixture.GetOrganizationBusinessDate();

        var pharmacistA = await SeedUserAsync(orgAId, branchAId, UserRole.Pharmacist, BranchScope.ASSIGNED, [branchAId], "sec-a");
        var supplierA = await SeedSupplierAsync(orgAId, "SEC-A");
        var productA = await SeedProductAsync(orgAId, "SEC-A", saleUnitPrice: 40.00m, lotTrackingRequired: true);

        var poAId = Guid.NewGuid();
        var poALine = PurchaseOrderLine.Create(orgAId, poAId, productA.Product.ProductId, productA.BaseUom.ProductUomId, 10m, 1m, 10m);
        await SeedOrderedPurchaseOrderAsync(orgAId, supplierA.SupplierId, branchAId, pharmacistA.Employee.EmployeeId, poAId, 0m, [poALine], "PO-SECA");

        // Seed Tenant B with Admin + BranchScope.ALL.
        var orgB = Organization.Create($"ORGB-{Guid.NewGuid():N}"[..10], "Tenant B", "EGP", "Africa/Cairo", TestAddress);
        var branchB = Branch.Create(orgB.OrganizationId, $"BRB-{Guid.NewGuid():N}"[..10], "Branch B", TestAddress);
        await using (var adminDb = _fixture.CreateAdminDbContext())
        {
            adminDb.Organizations.Add(orgB);
            adminDb.OutboxEventCursors.Add(new OutboxEventCursor(orgB.OrganizationId));
            adminDb.Branches.Add(branchB);
            await adminDb.SaveChangesAsync();
        }
        var adminB = await SeedUserAsync(orgB.OrganizationId, branchB.BranchId, UserRole.Admin, BranchScope.ALL, null, "sec-b");

        var jwtA = IssueJwt(_fixture.BranchLocalFactory.Services, pharmacistA.User, [branchAId]);
        var jwtACloud = IssueJwt(_fixture.CloudFactory.Services, pharmacistA.User, [branchAId]);
        var jwtB = IssueJwt(_fixture.BranchLocalFactory.Services, adminB.User, Array.Empty<Guid>());

        using var branchClient = _fixture.BranchLocalFactory.CreateClient();
        using var cloudClient = _fixture.CloudFactory.CreateClient();

        var expiry = businessDate.AddDays(365);
        var receivePayload = new
        {
            location_id = locationAId,
            received_on = businessDate,
            lines = new[]
            {
                new
                {
                    po_line_id = poALine.PoLineId,
                    product_id = productA.Product.ProductId,
                    product_uom_id = productA.BaseUom.ProductUomId,
                    entered_qty = 4m,
                    batch_number = "LOT-SECA",
                    expires_on = expiry
                }
            }
        };

        // 1. Idempotency on POST /receive: 400 missing key -> 200 execute -> 200 replay -> 409 IDEMPOTENCY_MISMATCH.
        using (var missingResp = await SendJsonAsync(branchClient, HttpMethod.Post, $"/api/v1/purchase-orders/{poAId}/receive", jwtA, receivePayload))
        {
            var json = await missingResp.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.BadRequest, missingResp.StatusCode);
            AssertApiErrorEnvelope(json, ErrorCode.MALFORMED_REQUEST, expectedField: "Idempotency-Key");
        }

        var receiveKey = $"idem-rcv-{Guid.NewGuid():N}";
        PurchaseReceiptResultDto? firstReceive;
        using (var okResp = await SendJsonAsync(branchClient, HttpMethod.Post, $"/api/v1/purchase-orders/{poAId}/receive", jwtA, receivePayload, receiveKey))
        {
            Assert.Equal(HttpStatusCode.OK, okResp.StatusCode);
            firstReceive = await okResp.Content.ReadFromJsonAsync<PurchaseReceiptResultDto>(WireJsonOptions);
        }

        using (var replayResp = await SendJsonAsync(branchClient, HttpMethod.Post, $"/api/v1/purchase-orders/{poAId}/receive", jwtA, receivePayload, receiveKey))
        {
            Assert.Equal(HttpStatusCode.OK, replayResp.StatusCode);
            var replayed = await replayResp.Content.ReadFromJsonAsync<PurchaseReceiptResultDto>(WireJsonOptions);
            Assert.Equal(firstReceive!.InventoryTxnId, replayed!.InventoryTxnId);
        }

        var mutatedReceivePayload = new
        {
            location_id = locationAId,
            received_on = businessDate,
            lines = new[]
            {
                new
                {
                    po_line_id = poALine.PoLineId,
                    product_id = productA.Product.ProductId,
                    product_uom_id = productA.BaseUom.ProductUomId,
                    entered_qty = 5m,
                    batch_number = "LOT-SECA",
                    expires_on = expiry
                }
            }
        };
        using (var mismatchResp = await SendJsonAsync(branchClient, HttpMethod.Post, $"/api/v1/purchase-orders/{poAId}/receive", jwtA, mutatedReceivePayload, receiveKey))
        {
            var json = await mismatchResp.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.Conflict, mismatchResp.StatusCode);
            AssertApiErrorEnvelope(json, ErrorCode.IDEMPOTENCY_MISMATCH);
        }

        var batchId = firstReceive!.Lines[0].BatchId!.Value;

        // 2. Idempotency on POST /vendor-returns: 400 missing key -> 201 execute -> 201 replay -> 409 IDEMPOTENCY_MISMATCH.
        var createVrPayload = new
        {
            supplier_id = supplierA.SupplierId,
            branch_id = branchAId,
            reason_code = "DAMAGED",
            lines = new[]
            {
                new
                {
                    purchase_order_line_id = poALine.PoLineId,
                    batch_id = batchId,
                    location_id = locationAId,
                    quantity_base = 1m,
                    reason_code = "DAMAGED"
                }
            }
        };

        using (var missingVrResp = await SendJsonAsync(branchClient, HttpMethod.Post, "/api/v1/vendor-returns", jwtA, createVrPayload))
        {
            var json = await missingVrResp.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.BadRequest, missingVrResp.StatusCode);
            AssertApiErrorEnvelope(json, ErrorCode.MALFORMED_REQUEST, expectedField: "Idempotency-Key");
        }

        var createVrKey = $"idem-vr-{Guid.NewGuid():N}";
        VendorReturnDto? createdVr;
        using (var createResp = await SendJsonAsync(branchClient, HttpMethod.Post, "/api/v1/vendor-returns", jwtA, createVrPayload, createVrKey))
        {
            Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
            createdVr = await createResp.Content.ReadFromJsonAsync<VendorReturnDto>(WireJsonOptions);
        }

        using (var replayCreateResp = await SendJsonAsync(branchClient, HttpMethod.Post, "/api/v1/vendor-returns", jwtA, createVrPayload, createVrKey))
        {
            Assert.Equal(HttpStatusCode.Created, replayCreateResp.StatusCode);
            var replayedVr = await replayCreateResp.Content.ReadFromJsonAsync<VendorReturnDto>(WireJsonOptions);
            Assert.Equal(createdVr!.VendorReturnId, replayedVr!.VendorReturnId);
        }

        var mutatedCreateVrPayload = new
        {
            supplier_id = supplierA.SupplierId,
            branch_id = branchAId,
            reason_code = "EXPIRED",
            lines = createVrPayload.lines
        };
        using (var mismatchCreateResp = await SendJsonAsync(branchClient, HttpMethod.Post, "/api/v1/vendor-returns", jwtA, mutatedCreateVrPayload, createVrKey))
        {
            var json = await mismatchCreateResp.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.Conflict, mismatchCreateResp.StatusCode);
            AssertApiErrorEnvelope(json, ErrorCode.IDEMPOTENCY_MISMATCH);
        }

        // 3. Cloud runtime returns 404 NOT_FOUND on receiving & all vendor-return writes, while allowing GET /vendor-returns*.
        var cloudWriteCalls = new (HttpMethod Method, string Url, object Body)[]
        {
            (HttpMethod.Post, $"/api/v1/purchase-orders/{poAId}/receive", receivePayload),
            (HttpMethod.Post, $"/api/v1/purchase-orders/{poAId}/cancel-remaining", new { reason_code = "CLOSE" }),
            (HttpMethod.Post, "/api/v1/vendor-returns", createVrPayload),
            (HttpMethod.Patch, $"/api/v1/vendor-returns/{createdVr!.VendorReturnId}", new { note = "Cloud patch" }),
            (HttpMethod.Post, $"/api/v1/vendor-returns/{createdVr.VendorReturnId}/cancel", new { reason_code = "CANCEL" }),
            (HttpMethod.Post, $"/api/v1/vendor-returns/{createdVr.VendorReturnId}/post", new { })
        };

        foreach (var (method, url, body) in cloudWriteCalls)
        {
            using var resp = await SendJsonAsync(cloudClient, method, url, jwtACloud, body, $"cld-{Guid.NewGuid():N}");
            var json = await resp.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.NotFound, resp.StatusCode);
            AssertApiErrorEnvelope(json, ErrorCode.NOT_FOUND);
        }

        using (var cloudListResp = await SendJsonAsync(cloudClient, HttpMethod.Get, "/api/v1/vendor-returns", jwtACloud))
        {
            Assert.Equal(HttpStatusCode.OK, cloudListResp.StatusCode);
            var listJson = await cloudListResp.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(listJson);
            Assert.True(doc.RootElement.GetProperty("total_count").GetInt32() >= 1);
        }

        using (var cloudGetResp = await SendJsonAsync(cloudClient, HttpMethod.Get, $"/api/v1/vendor-returns/{createdVr.VendorReturnId}", jwtACloud))
        {
            Assert.Equal(HttpStatusCode.OK, cloudGetResp.StatusCode);
        }

        // 4. Cross-tenant FORCE RLS isolation (Tenant B receives 404 on Tenant A single-resource routes & 0 items on list).
        var tenantBNotFoundCalls = new (HttpMethod Method, string Url, object? Body)[]
        {
            (HttpMethod.Post, $"/api/v1/purchase-orders/{poAId}/receive", receivePayload),
            (HttpMethod.Post, $"/api/v1/purchase-orders/{poAId}/cancel-remaining", new { reason_code = "CLOSE" }),
            (HttpMethod.Get, $"/api/v1/vendor-returns/{createdVr.VendorReturnId}", null),
            (HttpMethod.Patch, $"/api/v1/vendor-returns/{createdVr.VendorReturnId}", new { note = "Cross-tenant" }),
            (HttpMethod.Post, $"/api/v1/vendor-returns/{createdVr.VendorReturnId}/cancel", new { reason_code = "CANCEL" }),
            (HttpMethod.Post, $"/api/v1/vendor-returns/{createdVr.VendorReturnId}/post", new { })
        };

        foreach (var (method, url, body) in tenantBNotFoundCalls)
        {
            using var resp = await SendJsonAsync(branchClient, method, url, jwtB, body, body is null ? null : $"rls-{Guid.NewGuid():N}");
            var json = await resp.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.NotFound, resp.StatusCode);
            AssertApiErrorEnvelope(json, ErrorCode.NOT_FOUND);
        }

        using (var tenantBListResp = await SendJsonAsync(branchClient, HttpMethod.Get, "/api/v1/vendor-returns", jwtB))
        {
            Assert.Equal(HttpStatusCode.OK, tenantBListResp.StatusCode);
            var listJson = await tenantBListResp.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(listJson);
            Assert.Equal(0, doc.RootElement.GetProperty("total_count").GetInt32());
            Assert.Equal(0, doc.RootElement.GetProperty("items").GetArrayLength());
        }

        // 5. Idempotency replay & mismatch on PATCH, /cancel, /post, and /cancel-remaining.
        var patchKey = $"idem-pat-{Guid.NewGuid():N}";
        var patchBody = new { note = "Idempotent patch note" };
        using (var p1 = await SendJsonAsync(branchClient, HttpMethod.Patch, $"/api/v1/vendor-returns/{createdVr.VendorReturnId}", jwtA, patchBody, patchKey))
        {
            Assert.Equal(HttpStatusCode.OK, p1.StatusCode);
        }
        using (var pReplay = await SendJsonAsync(branchClient, HttpMethod.Patch, $"/api/v1/vendor-returns/{createdVr.VendorReturnId}", jwtA, patchBody, patchKey))
        {
            Assert.Equal(HttpStatusCode.OK, pReplay.StatusCode);
        }
        using (var pMismatch = await SendJsonAsync(branchClient, HttpMethod.Patch, $"/api/v1/vendor-returns/{createdVr.VendorReturnId}", jwtA, new { note = "Different patch note" }, patchKey))
        {
            var json = await pMismatch.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.Conflict, pMismatch.StatusCode);
            AssertApiErrorEnvelope(json, ErrorCode.IDEMPOTENCY_MISMATCH);
        }

        var postKey = $"idem-post-{Guid.NewGuid():N}";
        using (var vrPost1 = await SendJsonAsync(branchClient, HttpMethod.Post, $"/api/v1/vendor-returns/{createdVr.VendorReturnId}/post", jwtA, new { }, postKey))
        {
            Assert.Equal(HttpStatusCode.OK, vrPost1.StatusCode);
        }
        using (var vrPostReplay = await SendJsonAsync(branchClient, HttpMethod.Post, $"/api/v1/vendor-returns/{createdVr.VendorReturnId}/post", jwtA, new { }, postKey))
        {
            Assert.Equal(HttpStatusCode.OK, vrPostReplay.StatusCode);
        }

        var cancelRemKey = $"idem-cr-{Guid.NewGuid():N}";
        var cancelRemBody = new { reason_code = "END_OF_SEASON" };
        using (var cr1 = await SendJsonAsync(branchClient, HttpMethod.Post, $"/api/v1/purchase-orders/{poAId}/cancel-remaining", jwtA, cancelRemBody, cancelRemKey))
        {
            Assert.Equal(HttpStatusCode.OK, cr1.StatusCode);
        }
        using (var crReplay = await SendJsonAsync(branchClient, HttpMethod.Post, $"/api/v1/purchase-orders/{poAId}/cancel-remaining", jwtA, cancelRemBody, cancelRemKey))
        {
            Assert.Equal(HttpStatusCode.OK, crReplay.StatusCode);
        }
        using (var crMismatch = await SendJsonAsync(branchClient, HttpMethod.Post, $"/api/v1/purchase-orders/{poAId}/cancel-remaining", jwtA, new { reason_code = "OTHER_REASON" }, cancelRemKey))
        {
            var json = await crMismatch.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.Conflict, crMismatch.StatusCode);
            AssertApiErrorEnvelope(json, ErrorCode.IDEMPOTENCY_MISMATCH);
        }
    }

    // ---------------------------------------------------------------------
    // Test Data & HTTP Helpers
    // ---------------------------------------------------------------------

    private static async Task<HttpResponseMessage> SendJsonAsync(
        HttpClient client,
        HttpMethod method,
        string url,
        string jwt,
        object? payload = null,
        string? idempotencyKey = null)
    {
        using var request = new HttpRequestMessage(method, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jwt);

        if (idempotencyKey is not null)
        {
            request.Headers.Add("Idempotency-Key", idempotencyKey);
        }

        if (payload is not null)
        {
            var json = JsonSerializer.Serialize(payload, WireJsonOptions);
            request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        }

        return await client.SendAsync(request);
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
            "+201000000400",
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

    private async Task<Supplier> SeedSupplierAsync(Guid organizationId, string prefix)
    {
        var suffix = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        var supplier = Supplier.Create(
            organizationId,
            $"{prefix}-{suffix}",
            $"Supplier {prefix} {suffix}",
            TestAddress,
            defaultLeadTimeDays: 3,
            taxRegistrationNumber: $"TAX-{suffix}");

        await using var adminDb = _fixture.CreateAdminDbContext();
        adminDb.Suppliers.Add(supplier);
        await adminDb.SaveChangesAsync();
        return supplier;
    }

    private async Task<(Product Product, ProductUom BaseUom)> SeedProductAsync(
        Guid organizationId,
        string prefix,
        decimal saleUnitPrice,
        bool lotTrackingRequired,
        string? explicitBarcode = null)
    {
        var suffix = Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var product = Product.Create(
            organizationId,
            _fixture.BaseFactory.DefaultCategoryId,
            $"{prefix}-{suffix}",
            explicitBarcode ?? $"BAR-{prefix}-{suffix}",
            $"Product {prefix} {suffix}",
            "Generic",
            "PharmaCorp",
            "BOX",
            0m,
            null,
            lotTrackingRequired,
            30,
            [new InitialUomDefinition("BOX", "Box", 1m, saleUnitPrice, true, true, true)]);
        var baseUom = product.Uoms.Single(u => u.IsBase);

        await using var adminDb = _fixture.CreateAdminDbContext();
        adminDb.Products.Add(product);
        await adminDb.SaveChangesAsync();
        return (product, baseUom);
    }

    private async Task<PurchaseOrder> SeedOrderedPurchaseOrderAsync(
        Guid organizationId,
        Guid supplierId,
        Guid branchId,
        Guid employeeId,
        Guid purchaseOrderId,
        decimal additionalCosts,
        IReadOnlyList<PurchaseOrderLine> lines,
        string prefix)
    {
        var now = DateTimeOffset.UtcNow;
        var suffix = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        var po = PurchaseOrder.CreateDraft(
            organizationId,
            supplierId,
            branchId,
            employeeId,
            $"{prefix}-{suffix}",
            "EGP",
            additionalCosts,
            $"idem-po-{suffix}-{Guid.NewGuid():N}",
            lines,
            createdAt: now,
            purchaseOrderId: purchaseOrderId);
        po.Approve(now);
        po.MarkOrdered(now);

        await using var adminDb = _fixture.CreateAdminDbContext();
        adminDb.PurchaseOrders.Add(po);
        await adminDb.SaveChangesAsync();
        return po;
    }

    private async Task<InventoryBatch> SeedBatchAsync(Guid organizationId, Guid productId, string batchPrefix)
    {
        var now = DateTimeOffset.UtcNow;
        var batch = InventoryBatch.CreateDatedBatch(
            organizationId,
            productId,
            $"{batchPrefix}-{Guid.NewGuid():N}"[..16],
            DateOnly.FromDateTime(now.UtcDateTime.AddYears(2)),
            new DateOnly(2025, 1, 1),
            BatchQualityStatus.AVAILABLE,
            now);

        await using var adminDb = _fixture.CreateAdminDbContext();
        adminDb.InventoryBatches.Add(batch);
        await adminDb.SaveChangesAsync();
        return batch;
    }

    private async Task<VendorReturn> SeedDraftVendorReturnAsync(
        Guid organizationId,
        Guid supplierId,
        Guid branchId,
        Guid employeeId,
        Guid poLineId,
        Guid productId,
        Guid batchId,
        Guid locationId,
        string prefix)
    {
        var now = DateTimeOffset.UtcNow;
        var suffix = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        var vr = VendorReturn.CreateDraft(
            organizationId,
            supplierId,
            branchId,
            employeeId,
            $"{prefix}-{suffix}",
            "DAMAGED",
            $"idem-vr-{suffix}-{Guid.NewGuid():N}",
            createdAt: now);
        vr.AddLine(VendorReturnLine.Create(
            organizationId,
            vr.VendorReturnId,
            branchId,
            poLineId,
            productId,
            batchId,
            locationId,
            1m,
            "DAMAGED"));

        await using var adminDb = _fixture.CreateAdminDbContext();
        adminDb.VendorReturns.Add(vr);
        await adminDb.SaveChangesAsync();
        return vr;
    }

    private async Task<(Guid BranchId, Guid LocationId)> SeedExtraBranchAndLocationAsync(Guid organizationId, string prefix)
    {
        var suffix = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        var branch = Branch.Create(organizationId, $"{prefix}-{suffix}", $"Branch {prefix} {suffix}", TestAddress);
        var location = InventoryLocation.CreateDefaultSellable(organizationId, branch.BranchId, DateTimeOffset.UtcNow);

        await using var adminDb = _fixture.CreateAdminDbContext();
        adminDb.Branches.Add(branch);
        adminDb.InventoryLocations.Add(location);
        await adminDb.SaveChangesAsync();
        return (branch.BranchId, location.LocationId);
    }

    private async Task AssertSqlStateAsync(
        Guid organizationId,
        string expectedSqlState,
        string sql,
        params (string Name, object Value)[] parameters)
    {
        await using var conn = new NpgsqlConnection(_fixture.BaseFactory.AppConnectionString);
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();

        await using (var rlsCmd = conn.CreateCommand())
        {
            rlsCmd.CommandText = "SELECT set_config('app.organization_id', @orgId, true);";
            rlsCmd.Parameters.AddWithValue("orgId", organizationId.ToString());
            await rlsCmd.ExecuteNonQueryAsync();
        }

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            cmd.Parameters.AddWithValue(name, value);
        }

        var ex = await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync());
        Assert.Equal(expectedSqlState, ex.SqlState);

        await tx.RollbackAsync();
    }

    private static string IssueJwt(IServiceProvider hostServices, UserAccount user, IReadOnlyCollection<Guid> branchIds)
    {
        using var scope = hostServices.CreateScope();
        var tokenGenerator = scope.ServiceProvider.GetRequiredService<IJwtTokenGenerator>();
        return tokenGenerator.GenerateAccessToken(user, branchIds).Token;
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

/// <summary>
/// Shared integration test fixture provisioning a throwaway PostgreSQL database with both
/// <c>BranchLocal</c> and <c>Cloud</c> <see cref="WebApplicationFactory{TEntryPoint}"/> hosts,
/// plus admin and RLS-enforced <c>erp_it_app</c> <see cref="PharmacyDbContext"/> factories.
/// </summary>
public sealed class PurchaseReceivingAndVendorReturnsEndpointsFixture : IAsyncLifetime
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

    public DateOnly GetOrganizationBusinessDate(string timeZoneId = "Africa/Cairo")
    {
        using var scope = BranchLocalFactory.Services.CreateScope();
        var dateTimeProvider = scope.ServiceProvider.GetRequiredService<IDateTimeProvider>();
        return dateTimeProvider.GetOrganizationBusinessDate(timeZoneId);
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

    public PharmacyDbContext CreateAppDbContext(Guid organizationId, out TenantContext tenantContext)
    {
        var tenant = new TenantContext();
        tenant.SetTenant(organizationId);
        tenantContext = tenant;

        var options = new DbContextOptionsBuilder<PharmacyDbContext>()
            .UseNpgsql(BaseFactory.AppConnectionString)
            .AddInterceptors(new TenantRlsConnectionInterceptor(tenant))
            .Options;

        return new PharmacyDbContext(options, tenant);
    }

    private async Task SeedMissingDefaultsAsync()
    {
        var orgId = BaseFactory.DefaultOrganizationId;

        await using var adminDb = CreateAdminDbContext();
        if (!await adminDb.OutboxEventCursors.AnyAsync(c => c.OrganizationId == orgId))
        {
            adminDb.OutboxEventCursors.Add(new OutboxEventCursor(orgId));
            await adminDb.SaveChangesAsync();
        }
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

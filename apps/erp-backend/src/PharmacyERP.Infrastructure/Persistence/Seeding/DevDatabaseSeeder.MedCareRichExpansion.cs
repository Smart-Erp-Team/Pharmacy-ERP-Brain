namespace PharmacyERP.Infrastructure.Persistence.Seeding;

public sealed partial class DevDatabaseSeeder
{
    private const string MedCareExpansionProductSentinelSku = "MED-CEFT-1000";
    private const string MedCareExpansionOrderSentinelNo = "POS-MED-NC-0004";

    private async Task<bool> IsMedCareRichExpansionAlreadySeededAsync(CancellationToken ct)
    {
        using var scope = _scopeFactory.CreateScope();
        var tenantContext = scope.ServiceProvider.GetRequiredService<ITenantContext>();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var db = scope.ServiceProvider.GetRequiredService<PharmacyDbContext>();

        tenantContext.AllowSystemBypass();
        await unitOfWork.BeginTransactionAsync(ct);
        try
        {
            bool hasProductSentinel = await db.Products
                .AsNoTracking()
                .AnyAsync(p => p.OrganizationId == DevSeedConstants.MedCareOrgId && p.Sku == MedCareExpansionProductSentinelSku, ct);

            bool hasOrderSentinel = await db.SalesOrders
                .AsNoTracking()
                .AnyAsync(o => o.OrganizationId == DevSeedConstants.MedCareOrgId && o.OrderNo == MedCareExpansionOrderSentinelNo, ct);

            return hasProductSentinel && hasOrderSentinel;
        }
        finally
        {
            await unitOfWork.RollbackTransactionAsync(CancellationToken.None);
        }
    }

    /// <summary>
    /// Idempotently expands the flagship <c>MEDCARE</c> tenant across all 3 branches
    /// (<c>MED-DT</c>, <c>MED-MD</c>, <c>MED-NC</c>) with deep categories, 91 total products,
    /// multi-batch FEFO stock, edge cases (low stock, zero stock, inactive products/UOMs,
    /// cold-chain, quarantine/expired), reversible ledger transactions, and rich Stage 2 sales/returns.
    /// </summary>
    private async Task SeedMedCareRichExpansionAsync(CancellationToken ct)
    {
        using var scope = _scopeFactory.CreateScope();
        var tenantContext = scope.ServiceProvider.GetRequiredService<ITenantContext>();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var db = scope.ServiceProvider.GetRequiredService<PharmacyDbContext>();
        var passwordHasher = scope.ServiceProvider.GetRequiredService<IPasswordHasherService>();
        var clock = scope.ServiceProvider.GetRequiredService<IDateTimeProvider>();

        Guid orgId = DevSeedConstants.MedCareOrgId;
        const string orgCode = "MEDCARE";

        tenantContext.SetTenant(orgId);
        await unitOfWork.BeginTransactionAsync(ct);

        try
        {
            var now = clock.UtcNow;
            var today = DateOnly.FromDateTime(now.UtcDateTime);

            var organization = await db.Organizations
                .AsNoTracking()
                .SingleAsync(o => o.OrganizationId == orgId, ct);
            var orgBusinessDate = clock.GetOrganizationBusinessDate(organization.TimeZoneId);

            var branches = await db.Branches
                .AsNoTracking()
                .Where(b => b.OrganizationId == orgId)
                .OrderBy(b => b.BranchCode)
                .ToListAsync(ct);
            var branchesByCode = branches.ToDictionary(b => b.BranchCode, StringComparer.Ordinal);

            // 1. Expand Identity: Nasr City Cashier, Multi-Branch Pharmacist (DT+MD), and Unlinked Technician Employee
            var existingEmployees = await db.Employees
                .AsNoTracking()
                .Where(e => e.OrganizationId == orgId)
                .ToListAsync(ct);
            var employeesByNo = existingEmployees.ToDictionary(e => e.EmployeeNo, StringComparer.Ordinal);

            var existingUsers = await db.UserAccounts
                .AsNoTracking()
                .Where(u => u.OrganizationId == orgId)
                .ToListAsync(ct);
            var usersByEmployeeId = existingUsers.ToDictionary(u => u.EmployeeId);

            var expansionStaff = new (SeedStaffSpec Spec, bool CreateUserAccount)[]
            {
                (
                    new("MED-EMP-011", "Nourhan Tarek", "cashier.nasrcity@medcare.test", "+201001112211", "POS Cashier",
                        DevSeedConstants.MedCareNasrCityBranchId, UserRole.Cashier, BranchScope.ASSIGNED,
                        [DevSeedConstants.MedCareNasrCityBranchId],
                        true, "44 Abbas El-Akkad St", "Cairo", "Cairo", "11765"),
                    true
                ),
                (
                    new("MED-EMP-012", "Dr. Yasmine Mansour", "yasmine.multibranch@medcare.test", "+201001112212", "Relief Clinical Pharmacist",
                        DevSeedConstants.MedCareDowntownBranchId, UserRole.Pharmacist, BranchScope.ASSIGNED,
                        [DevSeedConstants.MedCareDowntownBranchId, DevSeedConstants.MedCareMaadiBranchId],
                        true, "16 Brazil Street, Zamalek", "Cairo", "Cairo", "11211"),
                    true
                ),
                (
                    new("MED-EMP-013", "Khaled Ibrahim", "khaled.clerk@medcare.test", "+201001112213", "Inventory & Cold-Chain Technician",
                        DevSeedConstants.MedCareDowntownBranchId, UserRole.Cashier, BranchScope.ASSIGNED,
                        [DevSeedConstants.MedCareDowntownBranchId],
                        true, "8 El-Bostan St, Downtown", "Cairo", "Cairo", "11511"),
                    false
                )
            };

            foreach (var (s, createUser) in expansionStaff)
            {
                if (!employeesByNo.TryGetValue(s.EmployeeNo, out var emp))
                {
                    var empAddr = new Address(s.Street, null, s.City, s.Region, s.PostalCode, "EG");
                    emp = Employee.Create(
                        orgId,
                        s.PrimaryBranchId,
                        s.EmployeeNo,
                        s.FullName,
                        s.Email,
                        s.Phone,
                        s.JobTitle,
                        empAddr,
                        today.AddDays(-180));
                    var empId = DevSeedConstants.DeterministicGuid($"{orgCode}:employee:{s.EmployeeNo}");
                    SetPrivateProperty(emp, nameof(Employee.EmployeeId), empId);
                    db.Employees.Add(emp);
                    employeesByNo[s.EmployeeNo] = emp;
                }

                if (createUser && !usersByEmployeeId.ContainsKey(emp.EmployeeId))
                {
                    var user = UserAccount.Create(orgId, emp.EmployeeId, s.Email, "pending-hash", s.Role, s.BranchScope);
                    var userId = DevSeedConstants.DeterministicGuid($"{orgCode}:user:{s.Email}");
                    SetPrivateProperty(user, nameof(UserAccount.UserId), userId);
                    user.UpdatePasswordHash(passwordHasher.HashPassword(user, DevSeedConstants.MedCarePassword), now);
                    db.UserAccounts.Add(user);
                    usersByEmployeeId[emp.EmployeeId] = user;

                    if (s.BranchScope == BranchScope.ASSIGNED)
                    {
                        foreach (var assignedBranchId in s.AssignedBranchIds.Distinct())
                        {
                            db.UserBranchAccesses.Add(UserBranchAccess.Create(orgId, userId, assignedBranchId));
                        }
                    }
                }
            }

            await unitOfWork.SaveChangesAsync(ct);

            // 2. Expand Category Hierarchy (14 new -> 25 total, up to 4 levels deep)
            var existingCategories = await db.ProductCategories
                .AsNoTracking()
                .Where(c => c.OrganizationId == orgId)
                .ToListAsync(ct);
            var categoryByCode = existingCategories.ToDictionary(c => c.Code, StringComparer.Ordinal);

            var expansionCategories = BuildMedCareExpansionCategories();
            var pendingCategories = expansionCategories
                .Where(c => !categoryByCode.ContainsKey(c.Code))
                .ToList();

            // Insert topologically by parent availability so depth 1..4 FKs always resolve cleanly.
            while (pendingCategories.Count > 0)
            {
                var readyBatch = pendingCategories
                    .Where(c => c.ParentCode is null || categoryByCode.ContainsKey(c.ParentCode))
                    .ToList();

                if (readyBatch.Count == 0)
                {
                    throw new InvalidOperationException("Cycle or missing parent category detected in MEDCARE expansion categories.");
                }

                foreach (var c in readyBatch)
                {
                    Guid? parentId = c.ParentCode is null ? null : categoryByCode[c.ParentCode].CategoryId;
                    var catId = DevSeedConstants.DeterministicGuid($"{orgCode}:category:{c.Code}");
                    var entity = ProductCategory.Create(orgId, c.Code, c.Name, c.Description, parentId, catId);
                    db.ProductCategories.Add(entity);
                    categoryByCode[c.Code] = entity;
                    pendingCategories.Remove(c);
                }

                await unitOfWork.SaveChangesAsync(ct);
            }

            // 3. Expand Catalog (59 new products -> 91 total) with inactive products, non-sellable/inactive UOMs & Reorder Rules
            var existingProducts = await db.Products
                .AsNoTracking()
                .Include(p => p.Uoms)
                .Where(p => p.OrganizationId == orgId)
                .ToListAsync(ct);

            var productMap = existingProducts.ToDictionary(
                p => p.Sku,
                p => (
                    Product: p,
                    BaseUom: p.Uoms.Single(u => u.IsBase),
                    PreferredEntryUom: p.Uoms
                        .Where(u => u.IsActive && u.IsSellable && !u.IsBase)
                        .OrderByDescending(u => u.ConversionToBase)
                        .FirstOrDefault() ?? p.Uoms.Single(u => u.IsBase),
                    UomsByCode: p.Uoms.ToDictionary(u => u.UomCode, StringComparer.Ordinal)),
                StringComparer.Ordinal);

            var expansionSpecs = BuildMedCareExpansionCatalog();
            var specBySku = expansionSpecs.ToDictionary(s => s.Spec.Sku, StringComparer.Ordinal);
            var existingRuleKeys = (await db.ProductReorderRules
                .AsNoTracking()
                .Where(r => r.OrganizationId == orgId)
                .Select(r => new { r.BranchId, r.ProductId })
                .ToListAsync(ct))
                .Select(r => (r.BranchId, r.ProductId))
                .ToHashSet();

            var newProductsAdded = new List<MedCareExpansionProductSpec>();

            foreach (var entry in expansionSpecs)
            {
                var p = entry.Spec;
                if (productMap.ContainsKey(p.Sku))
                {
                    continue;
                }

                var prodId = DevSeedConstants.DeterministicGuid($"{orgCode}:product:{p.Sku}");
                var barcode = DevSeedConstants.MakeEan13(p.Ean12Prefix);
                var uomDefs = p.Uoms
                    .Select(u => new InitialUomDefinition(
                        u.UomCode,
                        u.DisplayName,
                        u.ConversionToBase,
                        u.SaleUnitPrice,
                        u.IsBase,
                        IsSellable: true,
                        IsPurchasable: true))
                    .ToList();

                var product = Product.Create(
                    organizationId: orgId,
                    categoryId: categoryByCode[p.CategoryCode].CategoryId,
                    sku: p.Sku,
                    barcode: barcode,
                    name: p.Name,
                    genericName: p.GenericName,
                    brandName: p.BrandName,
                    baseUomCode: p.BaseUomCode,
                    taxRate: p.TaxRate,
                    imageUrl: null,
                    lotTrackingRequired: p.LotTrackingRequired,
                    expiryAlertDays: p.ExpiryAlertDays,
                    initialUoms: uomDefs,
                    productId: prodId);

                foreach (var extraUom in entry.ExtraUoms)
                {
                    var addedUom = product.AddUom(
                        extraUom.UomCode,
                        extraUom.DisplayName,
                        extraUom.ConversionToBase,
                        extraUom.SaleUnitPrice,
                        isBase: false,
                        isSellable: extraUom.IsSellable,
                        isPurchasable: extraUom.IsPurchasable);

                    if (!extraUom.IsActive)
                    {
                        addedUom.Deactivate();
                    }
                }

                foreach (var uom in product.Uoms)
                {
                    var uomId = DevSeedConstants.DeterministicGuid($"{orgCode}:uom:{p.Sku}:{uom.UomCode}");
                    SetPrivateProperty(uom, nameof(ProductUom.ProductUomId), uomId);
                }

                if (!entry.IsActive)
                {
                    product.SetActiveState(false);
                }

                db.Products.Add(product);
                newProductsAdded.Add(entry);

                var baseUom = product.Uoms.Single(u => u.IsBase);
                var preferredEntryUom = product.Uoms
                    .Where(u => u.IsActive && u.IsSellable && !u.IsBase)
                    .OrderByDescending(u => u.ConversionToBase)
                    .FirstOrDefault() ?? baseUom;

                productMap[p.Sku] = (
                    product,
                    baseUom,
                    preferredEntryUom,
                    product.Uoms.ToDictionary(u => u.UomCode, StringComparer.Ordinal));

                if (entry.HasReorderRules)
                {
                    decimal sellablePackFactor = product.Uoms
                        .Where(u => u.IsActive && u.IsSellable)
                        .Max(u => u.ConversionToBase);

                    foreach (var b in branches)
                    {
                        if (!existingRuleKeys.Add((b.BranchId, product.ProductId)))
                        {
                            continue;
                        }

                        decimal reorderPoint = sellablePackFactor * (p.IsColdChain ? 6m : 10m);
                        decimal reorderQty = sellablePackFactor * (p.IsColdChain ? 15m : 25m);
                        decimal maxQty = sellablePackFactor * (p.IsColdChain ? 40m : 80m);

                        var ruleId = DevSeedConstants.DeterministicGuid($"{orgCode}:reorder:{b.BranchCode}:{p.Sku}");
                        db.ProductReorderRules.Add(
                            ProductReorderRule.Create(orgId, product.ProductId, b.BranchId, reorderPoint, reorderQty, maxQty, ruleId));
                    }
                }
            }

            await unitOfWork.SaveChangesAsync(ct);

            // 4. Batches: Base batches for new active products + 8 Multi-Batch FEFO flagships + Near-Expiry + Quarantine/Expired
            var existingBatches = await db.InventoryBatches
                .AsNoTracking()
                .Where(b => b.OrganizationId == orgId)
                .ToListAsync(ct);
            var batchesById = existingBatches.ToDictionary(b => b.BatchId);
            var batchesBySkuAndNo = existingBatches.ToDictionary(
                b => (b.ProductId, b.BatchNumber),
                b => b);

            InventoryBatch EnsureDatedBatch(
                Product product,
                string batchNumber,
                DateOnly expiresOn,
                DateOnly manufacturedOn,
                BatchQualityStatus status)
            {
                if (batchesBySkuAndNo.TryGetValue((product.ProductId, batchNumber), out var existing))
                {
                    return existing;
                }

                var batch = InventoryBatch.CreateDatedBatch(orgId, product.ProductId, batchNumber, expiresOn, manufacturedOn, status, now);
                db.InventoryBatches.Add(batch);
                batchesById[batch.BatchId] = batch;
                batchesBySkuAndNo[(product.ProductId, batchNumber)] = batch;
                return batch;
            }

            InventoryBatch EnsureNonLotBatch(Product product)
            {
                if (batchesBySkuAndNo.TryGetValue((product.ProductId, DeterministicBatchIdGenerator.NonLotBatchNumber), out var existing))
                {
                    return existing;
                }

                var batch = InventoryBatch.CreateNonLotSystemBatch(orgId, product.ProductId, now);
                db.InventoryBatches.Add(batch);
                batchesById[batch.BatchId] = batch;
                batchesBySkuAndNo[(product.ProductId, batch.BatchNumber)] = batch;
                return batch;
            }

            var healthyBatchBySku = new Dictionary<string, InventoryBatch>(StringComparer.Ordinal);
            foreach (var prod in existingProducts)
            {
                var baseBatch = existingBatches
                    .Where(b => b.ProductId == prod.ProductId && b.QualityStatus == BatchQualityStatus.AVAILABLE)
                    .OrderByDescending(b => b.ExpiresOn ?? DateOnly.MaxValue)
                    .FirstOrDefault();
                if (baseBatch is not null)
                {
                    healthyBatchBySku[prod.Sku] = baseBatch;
                }
            }

            for (int i = 0; i < newProductsAdded.Count; i++)
            {
                var entry = newProductsAdded[i];
                if (!entry.IsActive)
                {
                    continue;
                }

                var spec = entry.Spec;
                var product = productMap[spec.Sku].Product;

                if (!spec.LotTrackingRequired)
                {
                    healthyBatchBySku[spec.Sku] = EnsureNonLotBatch(product);
                    continue;
                }

                // Keep healthy batches 14..23 months in the future relative to today so they never expire or undercut near-expiry batches.
                var healthyExpiry = today.AddMonths(14 + ((i * 2) % 10));
                var healthyMfg = healthyExpiry.AddYears(-2);
                var healthyNo = $"{orgCode}-LOT-{(2633 + i):D4}";
                healthyBatchBySku[spec.Sku] = EnsureDatedBatch(product, healthyNo, healthyExpiry, healthyMfg, BatchQualityStatus.AVAILABLE);
            }

            // 8 Flagship Multi-Batch FEFO products (3-4 batches each: near 16..24d, mid 4..6m, long 18..22m)
            var fefoFlagshipBatches = new Dictionary<string, List<(InventoryBatch Batch, decimal QtyPerBranchMultiplier)>>(StringComparer.Ordinal);
            var fefoSpecs = new (string Sku, int NearDays, int MidDays, int LongDays, string Prefix)[]
            {
                ("MED-CON-005", 18, 150, 540, "CON"),
                ("MED-LIP-020", 20, 125, 600, "LIP"),
                ("MED-GLU-1000", 22, 180, 660, "GLU"),
                ("MED-NEX-040", 16, 145, 550, "NEX"),
                ("MED-AZI-500", 17, 155, 620, "AZI"),
                ("MED-TRES-100", 19, 130, 560, "TRS"),
                ("MED-OMEP-020", 21, 160, 590, "OMP"),
                ("MED-PAR-500", 24, 175, 700, "PAR")
            };

            foreach (var f in fefoSpecs)
            {
                var product = productMap[f.Sku].Product;
                var nearExp = today.AddDays(f.NearDays);
                var midExp = today.AddDays(f.MidDays);
                var longExp = today.AddDays(f.LongDays);

                var nearBatch = EnsureDatedBatch(product, $"MEDCARE-FEFO-{f.Prefix}-18D", nearExp, nearExp.AddYears(-2), BatchQualityStatus.AVAILABLE);
                var midBatch = EnsureDatedBatch(product, $"MEDCARE-FEFO-{f.Prefix}-5M", midExp, midExp.AddYears(-2), BatchQualityStatus.AVAILABLE);
                var longBatch = EnsureDatedBatch(product, $"MEDCARE-FEFO-{f.Prefix}-18M", longExp, longExp.AddYears(-2), BatchQualityStatus.AVAILABLE);

                fefoFlagshipBatches[f.Sku] =
                [
                    (nearBatch, 1m),
                    (midBatch, 2m),
                    (longBatch, 3m)
                ];
            }

            // Additional Near-Expiry batches (26..54 days) on select high-turnover SKUs
            var extraNearExpiryBatches = new Dictionary<string, InventoryBatch>(StringComparer.Ordinal);
            var extraNearSkus = new (string Sku, int Days, string BatchCode)[]
            {
                ("MED-ZIN-500", 28, "MEDCARE-NEAR-2637"),
                ("MED-CUR-1000", 32, "MEDCARE-NEAR-2639"),
                ("MED-TAV-500", 36, "MEDCARE-NEAR-2640"),
                ("MED-KLC-500", 40, "MEDCARE-NEAR-2641"),
                ("MED-CRES-020", 44, "MEDCARE-NEAR-2645"),
                ("MED-GLIM-002", 31, "MEDCARE-NEAR-2654"),
                ("MED-JARD-025", 47, "MEDCARE-NEAR-2655"),
                ("MED-FORX-010", 39, "MEDCARE-NEAR-2656"),
                ("MED-PAR-PED", 34, "MEDCARE-NEAR-2672"),
                ("MED-TOBR-005", 49, "MEDCARE-NEAR-2681")
            };

            foreach (var n in extraNearSkus)
            {
                var product = productMap[n.Sku].Product;
                var exp = today.AddDays(n.Days);
                extraNearExpiryBatches[n.Sku] = EnsureDatedBatch(product, n.BatchCode, exp, exp.AddYears(-2), BatchQualityStatus.AVAILABLE);
            }

            // Quarantined & Expired batches for MAIN-QUARANTINE across all 3 branches
            var quarantineBatches = new (string Sku, InventoryBatch Batch)[]
            {
                ("MED-AZI-500", EnsureDatedBatch(productMap["MED-AZI-500"].Product, "MEDCARE-QUAR-AZI-26", today.AddDays(90), today.AddDays(-275), BatchQualityStatus.QUARANTINED)),
                ("MED-OMEP-020", EnsureDatedBatch(productMap["MED-OMEP-020"].Product, "MEDCARE-EXP-OMP-25", today.AddDays(-25), today.AddDays(-755), BatchQualityStatus.EXPIRED)),
                ("MED-CEFT-1000", EnsureDatedBatch(productMap["MED-CEFT-1000"].Product, "MEDCARE-QUAR-CEFT-26", today.AddDays(110), today.AddDays(-255), BatchQualityStatus.QUARANTINED)),
                ("MED-CUR-1000", EnsureDatedBatch(productMap["MED-CUR-1000"].Product, "MEDCARE-EXP-CUR-25", today.AddDays(-40), today.AddDays(-770), BatchQualityStatus.EXPIRED)),
                ("MED-NVMX-100", EnsureDatedBatch(productMap["MED-NVMX-100"].Product, "MEDCARE-QUAR-NVMX-26", today.AddDays(75), today.AddDays(-290), BatchQualityStatus.QUARANTINED)),
                ("MED-FUC-015G", EnsureDatedBatch(productMap["MED-FUC-015G"].Product, "MEDCARE-EXP-FUC-25", today.AddDays(-18), today.AddDays(-748), BatchQualityStatus.EXPIRED)),
                ("MED-VITC-1000", EnsureDatedBatch(productMap["MED-VITC-1000"].Product, "MEDCARE-QUAR-VITC-26", today.AddDays(120), today.AddDays(-245), BatchQualityStatus.QUARANTINED))
            };

            await unitOfWork.SaveChangesAsync(ct);

            // 5. Load Locations & Tracked StockBalances, then Seed Expansion Inventory Ledger Transactions
            var allLocations = await db.InventoryLocations
                .AsNoTracking()
                .Where(l => l.OrganizationId == orgId)
                .ToListAsync(ct);
            var locationsByBranch = allLocations
                .GroupBy(l => l.BranchId)
                .ToDictionary(g => g.Key, g => g.ToDictionary(l => l.LocationCode, StringComparer.Ordinal));
            var locationsById = allLocations.ToDictionary(l => l.LocationId);

            var trackedBalances = await db.StockBalances
                .AsTracking()
                .Where(sb => sb.OrganizationId == orgId)
                .ToListAsync(ct);
            var balances = trackedBalances.ToDictionary(sb => (sb.LocationId, sb.BatchId));

            StockBalance GetOrCreateBalance(Guid locationId, Guid batchId, DateTimeOffset ts)
            {
                if (!balances.TryGetValue((locationId, batchId), out var bal))
                {
                    bal = StockBalance.Create(orgId, locationId, batchId, ts);
                    balances[(locationId, batchId)] = bal;
                    db.StockBalances.Add(bal);
                }

                return bal;
            }

            void AddIncomingLine(
                InventoryTxn txn,
                Product product,
                InventoryLocation location,
                InventoryBatch batch,
                ProductUom uom,
                decimal enteredQty,
                decimal unitCostBase,
                DateTimeOffset ts)
            {
                decimal qtyBase = Math.Round(enteredQty * uom.ConversionToBase, 4, MidpointRounding.AwayFromZero);
                var balance = GetOrCreateBalance(location.LocationId, batch.BatchId, ts);
                balance.ApplyIncomingStock(qtyBase, unitCostBase, ts);

                txn.AddLine(
                    productId: product.ProductId,
                    locationId: location.LocationId,
                    batchId: batch.BatchId,
                    productUomId: uom.ProductUomId,
                    enteredQty: enteredQty,
                    conversionSnapshot: uom.ConversionToBase,
                    quantityDeltaBase: qtyBase,
                    unitCostBase: unitCostBase);
            }

            void AddOutgoingLine(
                InventoryTxn txn,
                Product product,
                InventoryLocation location,
                InventoryBatch batch,
                ProductUom uom,
                decimal enteredQty,
                DateTimeOffset ts)
            {
                decimal qtyBase = Math.Round(enteredQty * uom.ConversionToBase, 4, MidpointRounding.AwayFromZero);
                var balance = GetOrCreateBalance(location.LocationId, batch.BatchId, ts);
                decimal outUnitCost = balance.ApplyOutgoingStock(qtyBase, ts);

                txn.AddLine(
                    productId: product.ProductId,
                    locationId: location.LocationId,
                    batchId: batch.BatchId,
                    productUomId: uom.ProductUomId,
                    enteredQty: enteredQty,
                    conversionSnapshot: uom.ConversionToBase,
                    quantityDeltaBase: -qtyBase,
                    unitCostBase: outUnitCost);
            }

            var adminEmp = employeesByNo["MED-EMP-001"];
            var adminUser = usersByEmployeeId[adminEmp.EmployeeId];
            var openingTime2 = now.AddDays(-25);
            var adjustmentTime2 = now.AddDays(-8);
            var reversalTime2 = now.AddDays(-7);
            var stage1DraftTxns = new List<(InventoryTxn Txn, DateTimeOffset PostedAt, Guid ActorUserId, Guid ActorEmployeeId)>();
            var pendingAuditLogs = new List<AuditLog>();
            const string expansionTraceId = "dev-seed-medcare-rich-expansion-2026";

            var branchOrder = new[] { "MED-DT", "MED-MD", "MED-NC" };
            var highStockSkus = new HashSet<string>(StringComparer.Ordinal)
            {
                "MED-PAR-500", "MED-IBU-400", "MED-ORS-SAC", "MED-CET-SYR", "MED-VITC-1000", "MED-ZINC-050"
            };

            InventoryTxn? origAdjForReversal = null;
            var origAdjBatch = healthyBatchBySku["MED-NEX-040"];
            var origAdjProdInfo = productMap["MED-NEX-040"];
            var origAdjUom = origAdjProdInfo.UomsByCode["BOX"];

            for (int bIdx = 0; bIdx < branchOrder.Length; bIdx++)
            {
                string branchCode = branchOrder[bIdx];
                var branch = branchesByCode[branchCode];
                var locs = locationsByBranch[branch.BranchId];
                var mainLoc = locs[DevSeedConstants.MainSellableCode];
                var backroomLoc = locs[DevSeedConstants.BackroomBulkCode];
                var coldLoc = locs[DevSeedConstants.ColdChainCode];
                var quarantineLoc = locs[DevSeedConstants.QuarantineCode];

                var openingTxn = InventoryTxn.CreateDraft(
                    organizationId: orgId,
                    branchId: branch.BranchId,
                    transactionNo: $"OPN-{branchCode}-2026-0002",
                    transactionType: InventoryTransactionType.OPENING_BALANCE,
                    idempotencyKey: $"dev-seed:{orgCode}:{branchCode}:opening-0002",
                    createdByEmployeeId: adminEmp.EmployeeId,
                    now: openingTime2,
                    reasonCode: "CATALOG_EXPANSION_OPENING",
                    note: $"Rich catalog expansion opening stock for {branch.Name}");

                // 5a. Stock new active products across this branch
                for (int i = 0; i < newProductsAdded.Count; i++)
                {
                    var entry = newProductsAdded[i];
                    if (!entry.IsActive)
                    {
                        continue;
                    }

                    var spec = entry.Spec;
                    var (product, baseUom, entryUom, _) = productMap[spec.Sku];
                    var primaryLoc = spec.IsColdChain ? coldLoc : mainLoc;
                    var healthyBatch = healthyBatchBySku[spec.Sku];

                    // Deliberate no-stock-row Out-of-Stock items (with active reorder rule)
                    bool skipBranchOpening =
                        (branchCode == "MED-DT" && spec.Sku == "MED-SUM-050") ||
                        (branchCode == "MED-MD" && spec.Sku == "MED-CEFX-400") ||
                        (branchCode == "MED-NC" && spec.Sku == "MED-BISO-010");
                    if (skipBranchOpening)
                    {
                        continue;
                    }

                    // Deliberate Low-Stock targets (strictly below reorder point)
                    bool isLowStock =
                        (branchCode == "MED-DT" && (spec.Sku == "MED-TRES-100" || spec.Sku == "MED-AZI-500")) ||
                        (branchCode == "MED-MD" && (spec.Sku == "MED-CEFT-1000" || spec.Sku == "MED-OMEP-020")) ||
                        (branchCode == "MED-NC" && (spec.Sku == "MED-GLIM-002" || spec.Sku == "MED-PAR-PED"));

                    // Deliberate Depleted-to-Zero targets
                    bool isZeroDepletionTarget =
                        (branchCode == "MED-DT" && spec.Sku == "MED-MONT-010") ||
                        (branchCode == "MED-MD" && spec.Sku == "MED-SER-050") ||
                        (branchCode == "MED-NC" && spec.Sku == "MED-ATOR-040");

                    decimal mainEnteredQty;
                    ProductUom openingUom = entryUom;

                    if (isLowStock)
                    {
                        // Keep multi-batch low-stock totals well below reorder point (e.g. 1..2 packs total).
                        openingUom = spec.Sku == "MED-TRES-100" || spec.Sku == "MED-CEFT-1000" || spec.Sku == "MED-PAR-PED"
                            ? baseUom
                            : entryUom;
                        mainEnteredQty = 1m;
                    }
                    else if (isZeroDepletionTarget)
                    {
                        mainEnteredQty = 4m;
                    }
                    else if (highStockSkus.Contains(spec.Sku))
                    {
                        mainEnteredQty = 40m + (bIdx * 5m);
                    }
                    else
                    {
                        mainEnteredQty = 14m + ((i + bIdx * 3) % 14);
                    }

                    AddIncomingLine(openingTxn, product, primaryLoc, healthyBatch, openingUom, mainEnteredQty, spec.BaseUnitCost, openingTime2);

                    // Backroom bulk reserve for ~20 non-cold-chain non-low-stock items
                    if (!spec.IsColdChain && !isLowStock && !isZeroDepletionTarget && (highStockSkus.Contains(spec.Sku) || i % 3 == 0))
                    {
                        AddIncomingLine(openingTxn, product, backroomLoc, healthyBatch, entryUom, 15m + (i % 6), spec.BaseUnitCost, openingTime2);
                    }

                    // Stock extra near-expiry batch if configured
                    if (!isLowStock && extraNearExpiryBatches.TryGetValue(spec.Sku, out var extraNearBatch))
                    {
                        AddIncomingLine(openingTxn, product, primaryLoc, extraNearBatch, entryUom, 3m, spec.BaseUnitCost, openingTime2);
                    }
                }

                // 5b. Stock all 8 Multi-Batch FEFO flagship items (3-4 batches per product across all 3 branches)
                foreach (var (sku, fefoBatchList) in fefoFlagshipBatches)
                {
                    var (product, baseUom, entryUom, _) = productMap[sku];
                    var spec = specBySku.TryGetValue(sku, out var expSpec) ? expSpec.Spec : null;
                    decimal baseCost = spec?.BaseUnitCost ?? sku switch
                    {
                        "MED-CON-005" => 2.10m,
                        "MED-LIP-020" => 5.40m,
                        "MED-GLU-1000" => 2.60m,
                        "MED-NEX-040" => 9.80m,
                        _ => 5.00m
                    };
                    bool isCold = spec?.IsColdChain ?? false;
                    var targetLoc = isCold ? coldLoc : mainLoc;

                    bool isLowStockFefo =
                        (branchCode == "MED-DT" && (sku == "MED-TRES-100" || sku == "MED-AZI-500")) ||
                        (branchCode == "MED-MD" && sku == "MED-OMEP-020");

                    for (int idx = 0; idx < fefoBatchList.Count; idx++)
                    {
                        var (batch, mult) = fefoBatchList[idx];
                        if (isLowStockFefo)
                        {
                            // Keep total across all FEFO batches strictly below reorder point (e.g. 1 unit on near + 1 on mid)
                            if (idx == 2)
                            {
                                continue;
                            }

                            AddIncomingLine(openingTxn, product, targetLoc, batch, idx == 0 ? baseUom : entryUom, 1m, baseCost, openingTime2);
                        }
                        else
                        {
                            AddIncomingLine(openingTxn, product, targetLoc, batch, entryUom, 3m * mult, baseCost, openingTime2);
                        }
                    }
                }

                // 5c. Stock Quarantine & Expired batches inside MAIN-QUARANTINE across all 3 branches
                for (int qIdx = 0; qIdx < quarantineBatches.Length; qIdx++)
                {
                    var (qSku, qBatch) = quarantineBatches[qIdx];
                    if ((qIdx + bIdx) % 2 == 0 || qIdx < 2)
                    {
                        var (qProd, qBaseUom, qEntryUom, _) = productMap[qSku];
                        decimal qCost = specBySku[qSku].Spec.BaseUnitCost;
                        AddIncomingLine(openingTxn, qProd, quarantineLoc, qBatch, qEntryUom ?? qBaseUom, 2m, qCost, openingTime2);
                    }
                }

                db.InventoryTxns.Add(openingTxn);
                stage1DraftTxns.Add((openingTxn, openingTime2, adminUser.UserId, adminEmp.EmployeeId));

                // 5d. Zero-Stock Depletion Adjustment per branch (brings target SKU to exact 0 on-hand)
                string zeroSku = branchCode switch
                {
                    "MED-DT" => "MED-MONT-010",
                    "MED-MD" => "MED-SER-050",
                    _ => "MED-ATOR-040"
                };
                var (zeroProd, _, zeroUom, _) = productMap[zeroSku];
                var zeroTxn = InventoryTxn.CreateDraft(
                    organizationId: orgId,
                    branchId: branch.BranchId,
                    transactionNo: $"ADJ-OUT-{branchCode}-2026-0002",
                    transactionType: InventoryTransactionType.ADJUSTMENT_OUT,
                    idempotencyKey: $"dev-seed:{orgCode}:{branchCode}:adj-out-0002",
                    createdByEmployeeId: adminEmp.EmployeeId,
                    now: adjustmentTime2,
                    reasonCode: "RECALL_RETURN_TO_VENDOR",
                    note: $"Depleted {zeroSku} shelf stock to zero for out-of-stock QA testing at {branch.Name}");
                AddOutgoingLine(zeroTxn, zeroProd, mainLoc, healthyBatchBySku[zeroSku], zeroUom, 4m, adjustmentTime2);
                db.InventoryTxns.Add(zeroTxn);
                stage1DraftTxns.Add((zeroTxn, adjustmentTime2, adminUser.UserId, adminEmp.EmployeeId));

                // 5e. Routine surplus restock at DT & MD
                if (branchCode is "MED-DT" or "MED-MD")
                {
                    string restockSku = branchCode == "MED-DT" ? "MED-VITC-1000" : "MED-FUC-015G";
                    var (rProd, _, rUom, _) = productMap[restockSku];
                    decimal rCost = specBySku[restockSku].Spec.BaseUnitCost;
                    var rTxn = InventoryTxn.CreateDraft(
                        organizationId: orgId,
                        branchId: branch.BranchId,
                        transactionNo: $"ADJ-IN-{branchCode}-2026-0002",
                        transactionType: InventoryTransactionType.ADJUSTMENT_IN,
                        idempotencyKey: $"dev-seed:{orgCode}:{branchCode}:adj-in-0002",
                        createdByEmployeeId: adminEmp.EmployeeId,
                        now: adjustmentTime2.AddMinutes(10),
                        reasonCode: "EMERGENCY_TRANSFER_RECEIPT",
                        note: $"Verified inter-branch restock receipt at {branch.Name}");
                    AddIncomingLine(rTxn, rProd, mainLoc, healthyBatchBySku[restockSku], rUom, 3m, rCost, adjustmentTime2.AddMinutes(10));
                    db.InventoryTxns.Add(rTxn);
                    stage1DraftTxns.Add((rTxn, adjustmentTime2.AddMinutes(10), adminUser.UserId, adminEmp.EmployeeId));
                }

                // 5f. Standalone un-reversed reversible adjustments (1 per branch, kept un-reversed for UI REVERSAL QA)
                if (branchCode == "MED-DT")
                {
                    var (revProd, _, revUom, _) = productMap["MED-CUR-1000"];
                    var revReadyDt = InventoryTxn.CreateDraft(
                        organizationId: orgId,
                        branchId: branch.BranchId,
                        transactionNo: "ADJ-REV-READY-DT-0001",
                        transactionType: InventoryTransactionType.ADJUSTMENT_IN,
                        idempotencyKey: "dev-seed:MEDCARE:MED-DT:adj-rev-ready-0001",
                        createdByEmployeeId: adminEmp.EmployeeId,
                        now: adjustmentTime2.AddMinutes(20),
                        reasonCode: "CYCLE_COUNT_SURPLUS",
                        note: "Un-reversed adjustment ready for REVERSAL QA at MedCare Downtown",
                        inventoryTxnId: DevSeedConstants.DeterministicGuid("MEDCARE:inventory-txn:ADJ-REV-READY-DT-0001"));
                    AddIncomingLine(revReadyDt, revProd, mainLoc, healthyBatchBySku["MED-CUR-1000"], revUom, 2m, 6.50m, adjustmentTime2.AddMinutes(20));
                    db.InventoryTxns.Add(revReadyDt);
                    stage1DraftTxns.Add((revReadyDt, adjustmentTime2.AddMinutes(20), adminUser.UserId, adminEmp.EmployeeId));
                }
                else if (branchCode == "MED-MD")
                {
                    var (revProd, _, revUom, _) = productMap["MED-ZIN-500"];
                    var revReadyMd = InventoryTxn.CreateDraft(
                        organizationId: orgId,
                        branchId: branch.BranchId,
                        transactionNo: "ADJ-REV-READY-MD-0001",
                        transactionType: InventoryTransactionType.ADJUSTMENT_IN,
                        idempotencyKey: "dev-seed:MEDCARE:MED-MD:adj-rev-ready-0001",
                        createdByEmployeeId: adminEmp.EmployeeId,
                        now: adjustmentTime2.AddMinutes(20),
                        reasonCode: "CYCLE_COUNT_SURPLUS",
                        note: "Un-reversed adjustment ready for REVERSAL QA at MedCare Maadi",
                        inventoryTxnId: DevSeedConstants.DeterministicGuid("MEDCARE:inventory-txn:ADJ-REV-READY-MD-0001"));
                    AddIncomingLine(revReadyMd, revProd, mainLoc, healthyBatchBySku["MED-ZIN-500"], revUom, 2m, 16.00m, adjustmentTime2.AddMinutes(20));
                    db.InventoryTxns.Add(revReadyMd);
                    stage1DraftTxns.Add((revReadyMd, adjustmentTime2.AddMinutes(20), adminUser.UserId, adminEmp.EmployeeId));
                }
                else
                {
                    var (revProd, _, revUom, _) = productMap["MED-PAR-500"];
                    var revReadyNc = InventoryTxn.CreateDraft(
                        organizationId: orgId,
                        branchId: branch.BranchId,
                        transactionNo: "ADJ-REV-READY-NC-0001",
                        transactionType: InventoryTransactionType.ADJUSTMENT_OUT,
                        idempotencyKey: "dev-seed:MEDCARE:MED-NC:adj-rev-ready-0001",
                        createdByEmployeeId: adminEmp.EmployeeId,
                        now: adjustmentTime2.AddMinutes(20),
                        reasonCode: "DAMAGED_PACKAGING",
                        note: "Un-reversed adjustment ready for REVERSAL QA at MedCare Nasr City",
                        inventoryTxnId: DevSeedConstants.DeterministicGuid("MEDCARE:inventory-txn:ADJ-REV-READY-NC-0001"));
                    AddOutgoingLine(revReadyNc, revProd, mainLoc, healthyBatchBySku["MED-PAR-500"], revUom, 1m, adjustmentTime2.AddMinutes(20));
                    db.InventoryTxns.Add(revReadyNc);
                    stage1DraftTxns.Add((revReadyNc, adjustmentTime2.AddMinutes(20), adminUser.UserId, adminEmp.EmployeeId));
                }

                // 5g. Original transaction of the already-reversed pair at MED-DT
                if (branchCode == "MED-DT")
                {
                    origAdjForReversal = InventoryTxn.CreateDraft(
                        organizationId: orgId,
                        branchId: branch.BranchId,
                        transactionNo: "ADJ-ORIG-DT-0002",
                        transactionType: InventoryTransactionType.ADJUSTMENT_IN,
                        idempotencyKey: "dev-seed:MEDCARE:MED-DT:adj-orig-0002",
                        createdByEmployeeId: adminEmp.EmployeeId,
                        now: adjustmentTime2.AddMinutes(30),
                        reasonCode: "DATA_ENTRY_CORRECTION",
                        note: "Accidental surplus entry subsequently reversed by REV-MED-DT-0001",
                        inventoryTxnId: DevSeedConstants.DeterministicGuid("MEDCARE:inventory-txn:ADJ-ORIG-DT-0002"));
                    AddIncomingLine(origAdjForReversal, origAdjProdInfo.Product, mainLoc, origAdjBatch, origAdjUom, 1m, 9.80m, adjustmentTime2.AddMinutes(30));
                    db.InventoryTxns.Add(origAdjForReversal);
                    stage1DraftTxns.Add((origAdjForReversal, adjustmentTime2.AddMinutes(30), adminUser.UserId, adminEmp.EmployeeId));
                }
            }

            // Persist DRAFT Stage-1-style transactions first, then post them cleanly.
            await unitOfWork.SaveChangesAsync(ct);

            foreach (var (txn, postedAt, actorUserId, actorEmpId) in stage1DraftTxns)
            {
                txn.Post(postedAt);
                pendingAuditLogs.Add(new AuditLog(
                    organizationId: orgId,
                    branchId: txn.BranchId,
                    actorUserId: actorUserId,
                    actorEmployeeId: actorEmpId,
                    actorType: AuditActorType.SYSTEM,
                    action: "POST",
                    entitySchema: "inventory",
                    entityName: "INVENTORY_TXN",
                    entityId: txn.InventoryTxnId,
                    beforeData: null,
                    afterData: JsonSerializer.Serialize(new
                    {
                        txn.TransactionNo,
                        TransactionType = txn.TransactionType.ToString(),
                        Status = txn.Status.ToString(),
                        LineCount = txn.Lines.Count
                    }),
                    traceId: expansionTraceId,
                    createdAt: postedAt));
            }

            await unitOfWork.SaveChangesAsync(ct);

            // Seed the REVERSAL transaction referencing ADJ-ORIG-DT-0002 (now POSTED)
            var dtBranch = branchesByCode["MED-DT"];
            var dtMainLoc = locationsByBranch[dtBranch.BranchId][DevSeedConstants.MainSellableCode];
            var reversalTxn = InventoryTxn.CreateDraft(
                organizationId: orgId,
                branchId: dtBranch.BranchId,
                transactionNo: "REV-MED-DT-0001",
                transactionType: InventoryTransactionType.REVERSAL,
                idempotencyKey: "dev-seed:MEDCARE:MED-DT:rev-0001",
                createdByEmployeeId: adminEmp.EmployeeId,
                now: reversalTime2,
                reasonCode: null,
                note: "Audit-history reversal of ADJ-ORIG-DT-0002",
                reversesInventoryTxnId: origAdjForReversal!.InventoryTxnId,
                inventoryTxnId: DevSeedConstants.DeterministicGuid("MEDCARE:inventory-txn:REV-MED-DT-0001"));
            AddOutgoingLine(reversalTxn, origAdjProdInfo.Product, dtMainLoc, origAdjBatch, origAdjUom, 1m, reversalTime2);
            db.InventoryTxns.Add(reversalTxn);
            await unitOfWork.SaveChangesAsync(ct);

            reversalTxn.Post(reversalTime2);
            pendingAuditLogs.Add(new AuditLog(
                organizationId: orgId,
                branchId: reversalTxn.BranchId,
                actorUserId: adminUser.UserId,
                actorEmployeeId: adminEmp.EmployeeId,
                actorType: AuditActorType.SYSTEM,
                action: "POST",
                entitySchema: "inventory",
                entityName: "INVENTORY_TXN",
                entityId: reversalTxn.InventoryTxnId,
                beforeData: null,
                afterData: JsonSerializer.Serialize(new
                {
                    reversalTxn.TransactionNo,
                    TransactionType = reversalTxn.TransactionType.ToString(),
                    Status = reversalTxn.Status.ToString(),
                    reversalTxn.ReversesInventoryTxnId,
                    LineCount = reversalTxn.Lines.Count
                }),
                traceId: expansionTraceId,
                createdAt: reversalTime2));
            await unitOfWork.SaveChangesAsync(ct);

            // 6. Stage 2 Rich Sales Orders (COMPLETED, DRAFT, CANCELLED), Invoices, Payments, Returns & Refunds across all 3 branches
            var branchSalesBlueprints = BuildMedCareExpansionStage2Blueprints(branchesByCode);

            foreach (var branchBp in branchSalesBlueprints)
            {
                Guid branchId = branchBp.BranchId;
                var branchLocs = locationsByBranch[branchId];
                var branchLocIds = branchLocs.Values.Select(l => l.LocationId).ToHashSet();

                // Track remaining sellable qty per (LocationId, BatchId) within this branch for FEFO planning
                var plannedRemainingByKey = balances
                    .Where(kvp => branchLocIds.Contains(kvp.Key.LocationId))
                    .ToDictionary(kvp => kvp.Key, kvp => kvp.Value.OnHandQtyBase);

                var soldAllocationsByOrderLineId = new Dictionary<Guid, List<(Guid LocationId, Guid BatchId, decimal QtyBase, decimal UnitCostBase)>>();

                List<(Guid LocationId, Guid BatchId, decimal QtyBase, decimal UnitCostBase)> PlanBranchFefoAllocations(
                    Guid productId,
                    decimal requiredQtyBase)
                {
                    var candidates = balances.Values
                        .Where(bal =>
                        {
                            if (!branchLocIds.Contains(bal.LocationId))
                            {
                                return false;
                            }

                            if (!locationsById.TryGetValue(bal.LocationId, out var loc)
                                || !loc.IsActive
                                || !loc.IsSellable
                                || loc.LocationType != LocationType.SELLABLE)
                            {
                                return false;
                            }

                            if (!batchesById.TryGetValue(bal.BatchId, out var batch)
                                || batch.ProductId != productId
                                || batch.QualityStatus != BatchQualityStatus.AVAILABLE
                                || (batch.ExpiresOn.HasValue && batch.ExpiresOn.Value <= orgBusinessDate))
                            {
                                return false;
                            }

                            return plannedRemainingByKey.GetValueOrDefault((bal.LocationId, bal.BatchId), 0m) > 0m;
                        })
                        .OrderBy(bal => batchesById[bal.BatchId].ExpiresOn.HasValue ? 0 : 1)
                        .ThenBy(bal => batchesById[bal.BatchId].ExpiresOn ?? DateOnly.MaxValue)
                        .ThenBy(bal => bal.BatchId)
                        .ThenBy(bal => bal.LocationId)
                        .ToList();

                    decimal remainingNeed = requiredQtyBase;
                    var slices = new List<(Guid LocationId, Guid BatchId, decimal QtyBase, decimal UnitCostBase)>();

                    foreach (var candidate in candidates)
                    {
                        if (remainingNeed <= 0m)
                        {
                            break;
                        }

                        var key = (candidate.LocationId, candidate.BatchId);
                        decimal available = plannedRemainingByKey[key];
                        decimal take = Math.Min(available, remainingNeed);
                        if (take <= 0m)
                        {
                            continue;
                        }

                        plannedRemainingByKey[key] = available - take;
                        remainingNeed -= take;
                        slices.Add((candidate.LocationId, candidate.BatchId, take, candidate.AverageUnitCost));
                    }

                    if (remainingNeed > 0m)
                    {
                        throw new InvalidOperationException(
                            $"Insufficient sellable FEFO stock in MEDCARE branch {branchId} for product {productId}; short by {remainingNeed} base units.");
                    }

                    return slices;
                }

                var invoicesById = new Dictionary<Guid, SalesInvoice>();
                var invoiceLinesById = new Dictionary<Guid, SalesInvoiceLine>();

                // 6a. Completed Orders + Issued Invoices + Cash Payments
                foreach (var spec in branchBp.CompletedOrders)
                {
                    var emp = employeesByNo[spec.EmployeeNo];
                    var user = usersByEmployeeId[emp.EmployeeId];
                    var timestamp = now.Add(spec.TimestampOffset);

                    var order = SalesOrder.CreateDraft(
                        organizationId: orgId,
                        branchId: branchId,
                        createdByEmployeeId: emp.EmployeeId,
                        orderNo: spec.OrderNo,
                        channel: OrderChannel.POS,
                        currencyCode: organization.BaseCurrency,
                        idempotencyKey: spec.OrderIdempotencyKey,
                        createdAt: timestamp,
                        salesOrderId: spec.SalesOrderId);

                    var orderLines = new List<SalesOrderLine>(spec.Lines.Count);
                    var invoiceLines = new List<SalesInvoiceLine>(spec.Lines.Count);

                    foreach (var lineSpec in spec.Lines)
                    {
                        var (product, _, _, uomsByCode) = productMap[lineSpec.Sku];
                        var uom = uomsByCode[lineSpec.UomCode];
                        decimal salePrice = uom.SaleUnitPrice
                            ?? throw new InvalidOperationException($"UOM '{uom.UomCode}' on '{lineSpec.Sku}' has no SaleUnitPrice.");

                        var orderLine = SalesOrderLine.Create(
                            organizationId: orgId,
                            salesOrderId: order.SalesOrderId,
                            productId: product.ProductId,
                            productUomId: uom.ProductUomId,
                            enteredQty: lineSpec.EnteredQty,
                            conversionSnapshot: uom.ConversionToBase,
                            unitPriceSnapshot: salePrice,
                            discountAmount: 0m,
                            taxRateSnapshot: product.TaxRate,
                            createdAt: timestamp,
                            updatedAt: timestamp,
                            orderLineId: lineSpec.OrderLineId);

                        orderLines.Add(orderLine);

                        var allocations = PlanBranchFefoAllocations(product.ProductId, orderLine.QuantityBase);
                        soldAllocationsByOrderLineId[orderLine.OrderLineId] = allocations;

                        decimal totalLineCost = allocations.Sum(slice => slice.QtyBase * slice.UnitCostBase);
                        decimal unitCostSnapshot = Math.Round(totalLineCost / orderLine.QuantityBase, 4, MidpointRounding.AwayFromZero);
                        decimal netAmount = Math.Round(orderLine.EnteredQty * orderLine.UnitPriceSnapshot - orderLine.DiscountAmount, 2, MidpointRounding.AwayFromZero);

                        var invoiceLine = SalesInvoiceLine.Create(
                            organizationId: orgId,
                            invoiceId: spec.InvoiceId,
                            sourceOrderLineId: orderLine.OrderLineId,
                            productId: orderLine.ProductId,
                            productUomId: orderLine.ProductUomId,
                            enteredQty: orderLine.EnteredQty,
                            conversionSnapshot: orderLine.ConversionSnapshot,
                            quantityBase: orderLine.QuantityBase,
                            unitPriceSnapshot: orderLine.UnitPriceSnapshot,
                            discountAmount: orderLine.DiscountAmount,
                            taxRateSnapshot: orderLine.TaxRateSnapshot,
                            netAmount: netAmount,
                            taxAmount: orderLine.TaxAmountSnapshot,
                            lineTotal: orderLine.LineTotal,
                            unitCostSnapshot: unitCostSnapshot,
                            invoiceLineId: lineSpec.InvoiceLineId);

                        invoiceLines.Add(invoiceLine);
                        invoiceLinesById[invoiceLine.InvoiceLineId] = invoiceLine;
                    }

                    order.ReplaceLines(orderLines);
                    order.MarkCompleted(timestamp);

                    var invoice = SalesInvoice.Issue(
                        organizationId: orgId,
                        branchId: branchId,
                        salesOrderId: order.SalesOrderId,
                        invoiceNo: spec.InvoiceNo,
                        currencyCode: organization.BaseCurrency,
                        lines: invoiceLines,
                        issuedAt: timestamp,
                        invoiceId: spec.InvoiceId,
                        createdAt: timestamp,
                        updatedAt: timestamp);

                    var payment = SalesPayment.CreateCashPayment(
                        organizationId: orgId,
                        branchId: branchId,
                        invoiceId: invoice.InvoiceId,
                        receivedByEmployeeId: emp.EmployeeId,
                        amountDue: invoice.GrandTotal,
                        cashTenderedAmount: spec.CashTenderedAmount,
                        idempotencyKey: spec.PaymentIdempotencyKey,
                        paidAt: timestamp,
                        note: spec.Note,
                        method: PaymentMethod.CASH,
                        paymentId: spec.PaymentId);

                    db.SalesOrders.Add(order);
                    db.SalesInvoices.Add(invoice);
                    db.SalesPayments.Add(payment);
                    invoicesById[invoice.InvoiceId] = invoice;

                    pendingAuditLogs.Add(new AuditLog(
                        organizationId: orgId,
                        branchId: branchId,
                        actorUserId: user.UserId,
                        actorEmployeeId: emp.EmployeeId,
                        actorType: AuditActorType.SYSTEM,
                        action: "COMPLETE",
                        entitySchema: "sales",
                        entityName: "SALES_ORDER",
                        entityId: order.SalesOrderId,
                        beforeData: null,
                        afterData: JsonSerializer.Serialize(new
                        {
                            order.OrderNo,
                            OrderStatus = order.OrderStatus.ToString(),
                            invoice.InvoiceNo,
                            invoice.GrandTotal
                        }),
                        traceId: expansionTraceId,
                        createdAt: timestamp));
                }

                // 6b. Open Draft & Cancelled Orders
                foreach (var draftSpec in branchBp.DraftOrders)
                {
                    var emp = employeesByNo[draftSpec.EmployeeNo];
                    var user = usersByEmployeeId[emp.EmployeeId];
                    var timestamp = now.Add(draftSpec.TimestampOffset);

                    var order = SalesOrder.CreateDraft(
                        organizationId: orgId,
                        branchId: branchId,
                        createdByEmployeeId: emp.EmployeeId,
                        orderNo: draftSpec.OrderNo,
                        channel: OrderChannel.POS,
                        currencyCode: organization.BaseCurrency,
                        idempotencyKey: draftSpec.OrderIdempotencyKey,
                        createdAt: timestamp,
                        salesOrderId: draftSpec.SalesOrderId);

                    var lines = draftSpec.Lines.Select(lineSpec =>
                    {
                        var (product, _, _, uomsByCode) = productMap[lineSpec.Sku];
                        var uom = uomsByCode[lineSpec.UomCode];
                        decimal salePrice = uom.SaleUnitPrice
                            ?? throw new InvalidOperationException($"UOM '{uom.UomCode}' on '{lineSpec.Sku}' has no SaleUnitPrice.");

                        return SalesOrderLine.Create(
                            organizationId: orgId,
                            salesOrderId: order.SalesOrderId,
                            productId: product.ProductId,
                            productUomId: uom.ProductUomId,
                            enteredQty: lineSpec.EnteredQty,
                            conversionSnapshot: uom.ConversionToBase,
                            unitPriceSnapshot: salePrice,
                            discountAmount: 0m,
                            taxRateSnapshot: product.TaxRate,
                            createdAt: timestamp,
                            updatedAt: timestamp,
                            orderLineId: lineSpec.OrderLineId);
                    }).ToList();

                    order.ReplaceLines(lines);
                    if (draftSpec.IsCancelled)
                    {
                        order.Cancel();
                    }

                    db.SalesOrders.Add(order);

                    pendingAuditLogs.Add(new AuditLog(
                        organizationId: orgId,
                        branchId: branchId,
                        actorUserId: user.UserId,
                        actorEmployeeId: emp.EmployeeId,
                        actorType: AuditActorType.SYSTEM,
                        action: draftSpec.IsCancelled ? "CANCEL" : "CREATE",
                        entitySchema: "sales",
                        entityName: "SALES_ORDER",
                        entityId: order.SalesOrderId,
                        beforeData: null,
                        afterData: JsonSerializer.Serialize(new
                        {
                            order.OrderNo,
                            OrderStatus = order.OrderStatus.ToString(),
                            EstimatedGrandTotal = lines.Sum(l => l.LineTotal)
                        }),
                        traceId: expansionTraceId,
                        createdAt: timestamp));
                }

                await unitOfWork.SaveChangesAsync(ct);

                // 6c. SalesReturns (covering RESTOCK, QUARANTINE, and SCRAP dispositions) + Refunds
                var returnStockEntriesByReturnId = new Dictionary<Guid, List<(SalesReturnLine ReturnLine, decimal UnitCostBase)>>();

                foreach (var retSpec in branchBp.Returns)
                {
                    var invoice = invoicesById[retSpec.TargetInvoiceId];
                    var receivedBy = employeesByNo[retSpec.ReceivedByEmployeeNo];
                    var approvedBy = employeesByNo[retSpec.ApprovedByEmployeeNo];
                    var receivedByUser = usersByEmployeeId[receivedBy.EmployeeId];
                    var timestamp = now.Add(retSpec.TimestampOffset);

                    var returnLines = new List<SalesReturnLine>();
                    var stockEntries = new List<(SalesReturnLine ReturnLine, decimal UnitCostBase)>();

                    foreach (var retLineSpec in retSpec.Lines)
                    {
                        var invoiceLine = invoiceLinesById[retLineSpec.TargetInvoiceLineId];
                        var origAllocations = soldAllocationsByOrderLineId[invoiceLine.SourceOrderLineId];

                        decimal remainingToReturn = retLineSpec.QuantityBase;
                        decimal totalLineRefund = Math.Round(
                            invoiceLine.LineTotal * (retLineSpec.QuantityBase / invoiceLine.QuantityBase),
                            2,
                            MidpointRounding.AwayFromZero);

                        var plannedSlices = new List<(Guid LocationId, Guid BatchId, decimal QtyBase, decimal UnitCostBase)>();
                        foreach (var alloc in origAllocations)
                        {
                            if (remainingToReturn <= 0m)
                            {
                                break;
                            }

                            decimal take = Math.Min(alloc.QtyBase, remainingToReturn);
                            if (take <= 0m)
                            {
                                continue;
                            }

                            remainingToReturn -= take;
                            plannedSlices.Add((alloc.LocationId, alloc.BatchId, take, alloc.UnitCostBase));
                        }

                        if (remainingToReturn > 0m)
                        {
                            throw new InvalidOperationException(
                                $"Return quantity {retLineSpec.QuantityBase} exceeds sold quantity on invoice line {invoiceLine.InvoiceLineId}.");
                        }

                        decimal allocatedRefundSoFar = 0m;
                        for (int sliceIdx = 0; sliceIdx < plannedSlices.Count; sliceIdx++)
                        {
                            var slice = plannedSlices[sliceIdx];
                            bool isLastSlice = sliceIdx == plannedSlices.Count - 1;
                            decimal sliceRefund = isLastSlice
                                ? totalLineRefund - allocatedRefundSoFar
                                : Math.Round(totalLineRefund * (slice.QtyBase / retLineSpec.QuantityBase), 2, MidpointRounding.AwayFromZero);
                            allocatedRefundSoFar += sliceRefund;

                            Guid destLocationId = retLineSpec.Disposition switch
                            {
                                ReturnDisposition.RESTOCK => slice.LocationId,
                                ReturnDisposition.QUARANTINE => branchLocs[DevSeedConstants.QuarantineCode].LocationId,
                                ReturnDisposition.SCRAP => branchLocs[DevSeedConstants.ScrapCode].LocationId,
                                _ => throw new InvalidOperationException($"Unsupported seed disposition '{retLineSpec.Disposition}'.")
                            };

                            Guid returnLineId = plannedSlices.Count == 1
                                ? retLineSpec.ReturnLineId
                                : DevSeedConstants.DeterministicGuid($"{orgCode}:sales-return-line:{retSpec.ReturnNo}:{retLineSpec.ReturnLineId}:{sliceIdx}");

                            var returnLine = SalesReturnLine.Create(
                                organizationId: orgId,
                                returnId: retSpec.ReturnId,
                                invoiceId: invoice.InvoiceId,
                                branchId: branchId,
                                invoiceLineId: invoiceLine.InvoiceLineId,
                                productId: invoiceLine.ProductId,
                                batchId: slice.BatchId,
                                destinationLocationId: destLocationId,
                                quantityBase: slice.QtyBase,
                                refundAmount: sliceRefund,
                                disposition: retLineSpec.Disposition,
                                returnLineId: returnLineId);

                            returnLines.Add(returnLine);
                            stockEntries.Add((returnLine, slice.UnitCostBase));
                        }
                    }

                    var salesReturn = SalesReturn.CreatePosted(
                        organizationId: orgId,
                        invoiceId: invoice.InvoiceId,
                        branchId: branchId,
                        receivedByEmployeeId: receivedBy.EmployeeId,
                        approvedByEmployeeId: approvedBy.EmployeeId,
                        returnNo: retSpec.ReturnNo,
                        reasonCode: retSpec.ReasonCode,
                        idempotencyKey: retSpec.ReturnIdempotencyKey,
                        receivedAt: timestamp,
                        lines: returnLines,
                        returnId: retSpec.ReturnId);

                    var salesRefund = SalesRefund.CreateCashRefund(
                        organizationId: orgId,
                        branchId: branchId,
                        salesReturnId: salesReturn.ReturnId,
                        invoiceId: invoice.InvoiceId,
                        processedByEmployeeId: receivedBy.EmployeeId,
                        amount: salesReturn.RefundAmount,
                        idempotencyKey: retSpec.RefundIdempotencyKey,
                        refundedAt: timestamp,
                        method: PaymentMethod.CASH,
                        refundId: retSpec.RefundId);

                    invoice.ApplyRefund(salesReturn.RefundAmount, timestamp);

                    db.SalesReturns.Add(salesReturn);
                    db.SalesRefunds.Add(salesRefund);
                    returnStockEntriesByReturnId[salesReturn.ReturnId] = stockEntries;

                    pendingAuditLogs.Add(new AuditLog(
                        organizationId: orgId,
                        branchId: branchId,
                        actorUserId: receivedByUser.UserId,
                        actorEmployeeId: receivedBy.EmployeeId,
                        actorType: AuditActorType.SYSTEM,
                        action: "POST_RETURN",
                        entitySchema: "sales",
                        entityName: "SALES_RETURN",
                        entityId: salesReturn.ReturnId,
                        beforeData: null,
                        afterData: JsonSerializer.Serialize(new
                        {
                            salesReturn.ReturnNo,
                            Status = salesReturn.Status.ToString(),
                            salesReturn.ReasonCode,
                            salesReturn.RefundAmount,
                            InvoicePaymentStatus = invoice.PaymentStatus.ToString()
                        }),
                        traceId: expansionTraceId,
                        createdAt: timestamp));
                }

                await unitOfWork.SaveChangesAsync(ct);

                // 6d. Stage 2 InventoryTxns (SALE_ISSUE, SALES_RETURN_IN, SCRAP_OUT) as DRAFT -> Save -> POSTED
                var stage2DraftTxns = new List<(InventoryTxn Txn, DateTimeOffset PostedAt, Guid ActorUserId, Guid ActorEmployeeId)>();

                foreach (var spec in branchBp.CompletedOrders)
                {
                    var emp = employeesByNo[spec.EmployeeNo];
                    var user = usersByEmployeeId[emp.EmployeeId];
                    var timestamp = now.Add(spec.TimestampOffset);

                    var saleIssueTxn = InventoryTxn.CreateDraft(
                        organizationId: orgId,
                        branchId: branchId,
                        transactionNo: spec.SaleTxnNo,
                        transactionType: InventoryTransactionType.SALE_ISSUE,
                        idempotencyKey: spec.SaleTxnIdempotencyKey,
                        createdByEmployeeId: emp.EmployeeId,
                        now: timestamp,
                        reasonCode: null,
                        note: spec.Note,
                        reversesInventoryTxnId: null,
                        salesOrderId: spec.SalesOrderId,
                        salesReturnId: null,
                        purchaseOrderId: null,
                        vendorReturnId: null,
                        inventoryTxnId: spec.SaleTxnId);

                    foreach (var lineSpec in spec.Lines)
                    {
                        var (product, baseUom, _, _) = productMap[lineSpec.Sku];
                        var slices = soldAllocationsByOrderLineId[lineSpec.OrderLineId];

                        foreach (var slice in slices)
                        {
                            var balance = balances[(slice.LocationId, slice.BatchId)];
                            decimal outCost = balance.ApplyOutgoingStock(slice.QtyBase, timestamp);

                            saleIssueTxn.AddLine(
                                productId: product.ProductId,
                                locationId: slice.LocationId,
                                batchId: slice.BatchId,
                                productUomId: baseUom.ProductUomId,
                                enteredQty: slice.QtyBase,
                                conversionSnapshot: 1m,
                                quantityDeltaBase: -slice.QtyBase,
                                unitCostBase: outCost,
                                salesOrderLineId: lineSpec.OrderLineId);
                        }
                    }

                    db.InventoryTxns.Add(saleIssueTxn);
                    stage2DraftTxns.Add((saleIssueTxn, timestamp, user.UserId, emp.EmployeeId));
                }

                foreach (var retSpec in branchBp.Returns)
                {
                    var emp = employeesByNo[retSpec.ReceivedByEmployeeNo];
                    var user = usersByEmployeeId[emp.EmployeeId];
                    var timestamp = now.Add(retSpec.TimestampOffset);
                    var stockEntries = returnStockEntriesByReturnId[retSpec.ReturnId];

                    var returnInTxn = InventoryTxn.CreateDraft(
                        organizationId: orgId,
                        branchId: branchId,
                        transactionNo: retSpec.ReturnInTxnNo,
                        transactionType: InventoryTransactionType.SALES_RETURN_IN,
                        idempotencyKey: retSpec.ReturnInTxnIdempotencyKey,
                        createdByEmployeeId: emp.EmployeeId,
                        now: timestamp,
                        reasonCode: retSpec.ReasonCode,
                        note: $"Stock return in from {retSpec.ReturnNo}",
                        reversesInventoryTxnId: null,
                        salesOrderId: null,
                        salesReturnId: retSpec.ReturnId,
                        purchaseOrderId: null,
                        vendorReturnId: null,
                        inventoryTxnId: retSpec.ReturnInTxnId);

                    foreach (var (returnLine, unitCostBase) in stockEntries)
                    {
                        var balance = GetOrCreateBalance(returnLine.DestinationLocationId, returnLine.BatchId, timestamp);
                        balance.ApplyIncomingStock(returnLine.QuantityBase, unitCostBase, timestamp);
                        var baseUom = productMap.Values.First(v => v.Product.ProductId == returnLine.ProductId).BaseUom;

                        returnInTxn.AddLine(
                            productId: returnLine.ProductId,
                            locationId: returnLine.DestinationLocationId,
                            batchId: returnLine.BatchId,
                            productUomId: baseUom.ProductUomId,
                            enteredQty: returnLine.QuantityBase,
                            conversionSnapshot: 1m,
                            quantityDeltaBase: returnLine.QuantityBase,
                            unitCostBase: unitCostBase,
                            salesOrderLineId: null,
                            salesReturnLineId: returnLine.ReturnLineId);
                    }

                    db.InventoryTxns.Add(returnInTxn);
                    stage2DraftTxns.Add((returnInTxn, timestamp, user.UserId, emp.EmployeeId));

                    // SCRAP_OUT runs immediately after SALES_RETURN_IN on MAIN-SCRAP for SCRAP disposition lines
                    var scrapEntries = stockEntries
                        .Where(e => e.ReturnLine.Disposition == ReturnDisposition.SCRAP)
                        .ToList();

                    if (scrapEntries.Count > 0)
                    {
                        var scrapOutTxn = InventoryTxn.CreateDraft(
                            organizationId: orgId,
                            branchId: branchId,
                            transactionNo: retSpec.ScrapOutTxnNo!,
                            transactionType: InventoryTransactionType.SCRAP_OUT,
                            idempotencyKey: retSpec.ScrapOutTxnIdempotencyKey!,
                            createdByEmployeeId: emp.EmployeeId,
                            now: timestamp,
                            reasonCode: retSpec.ReasonCode,
                            note: $"Scrap write-off from {retSpec.ReturnNo}",
                            reversesInventoryTxnId: null,
                            salesOrderId: null,
                            salesReturnId: retSpec.ReturnId,
                            purchaseOrderId: null,
                            vendorReturnId: null,
                            inventoryTxnId: retSpec.ScrapOutTxnId);

                        foreach (var (returnLine, _) in scrapEntries)
                        {
                            var scrapBalance = balances[(returnLine.DestinationLocationId, returnLine.BatchId)];
                            decimal scrapCost = scrapBalance.ApplyOutgoingStock(returnLine.QuantityBase, timestamp);
                            var baseUom = productMap.Values.First(v => v.Product.ProductId == returnLine.ProductId).BaseUom;

                            scrapOutTxn.AddLine(
                                productId: returnLine.ProductId,
                                locationId: returnLine.DestinationLocationId,
                                batchId: returnLine.BatchId,
                                productUomId: baseUom.ProductUomId,
                                enteredQty: returnLine.QuantityBase,
                                conversionSnapshot: 1m,
                                quantityDeltaBase: -returnLine.QuantityBase,
                                unitCostBase: scrapCost,
                                salesOrderLineId: null,
                                salesReturnLineId: returnLine.ReturnLineId);
                        }

                        db.InventoryTxns.Add(scrapOutTxn);
                        stage2DraftTxns.Add((scrapOutTxn, timestamp, user.UserId, emp.EmployeeId));
                    }
                }

                await unitOfWork.SaveChangesAsync(ct);

                foreach (var (txn, postedAt, actorUserId, actorEmpId) in stage2DraftTxns)
                {
                    txn.Post(postedAt);
                    pendingAuditLogs.Add(new AuditLog(
                        organizationId: orgId,
                        branchId: txn.BranchId,
                        actorUserId: actorUserId,
                        actorEmployeeId: actorEmpId,
                        actorType: AuditActorType.SYSTEM,
                        action: "POST",
                        entitySchema: "inventory",
                        entityName: "INVENTORY_TXN",
                        entityId: txn.InventoryTxnId,
                        beforeData: null,
                        afterData: JsonSerializer.Serialize(new
                        {
                            txn.TransactionNo,
                            TransactionType = txn.TransactionType.ToString(),
                            Status = txn.Status.ToString(),
                            LineCount = txn.Lines.Count
                        }),
                        traceId: expansionTraceId,
                        createdAt: postedAt));
                }

                await unitOfWork.SaveChangesAsync(ct);
            }

            db.AuditLogs.AddRange(pendingAuditLogs);
            await unitOfWork.SaveChangesAsync(ct);
            await unitOfWork.CommitTransactionAsync(ct);

            _logger.LogInformation(
                "MEDCARE rich expansion completed: +{Staff} staff, +{Products} products, {TotalBalances} stock balances across 3 branches.",
                expansionStaff.Length, newProductsAdded.Count, balances.Count);
        }
        catch
        {
            await unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            throw;
        }
    }

    private static SeedCategorySpec[] BuildMedCareExpansionCategories() =>
    [
        // Level 1 Roots
        new("PED", "Pediatrics & Syrups", "Pediatric oral suspensions, fever syrups, and infant care"),
        new("OPH", "Ophthalmic & ENT", "Sterile ophthalmic solutions, lubricants, and otic drops"),
        new("VIT", "Vitamins & Supplements", "Daily micronutrients, electrolytes, and bone supplements"),

        // Level 2 Subcategories
        new("PED-SYR", "Pediatric Fever & Cough Syrups", "Weight-dosed pediatric oral liquids and antibiotics", "PED"),
        new("OPH-EYE", "Sterile Eye & Ear Drops", "Preservative-free tear substitutes and topical antimicrobials", "OPH"),
        new("VIT-MIN", "Minerals, Bone & Neurotropic Vitamins", "Calcium, zinc, vitamin C, and B-complex therapeutics", "VIT"),
        new("DEV-DIAG", "Blood Glucose & BP Monitors", "Digital home diagnostic and monitoring instruments", "DEV"),

        // Level 3 Subcategories (under RX-ABX, RX-CV, RX-DM)
        new("RX-ABX-PEN", "Penicillins & Beta-Lactams", "Broad-spectrum aminopenicillins and beta-lactamase inhibitors", "RX-ABX"),
        new("RX-ABX-CEPH", "Cephalosporins", "Oral and parenteral cephalosporin antibiotics", "RX-ABX"),
        new("RX-ABX-MAC", "Macrolides & Quinolones", "Azithromycin, clarithromycin, and fluoroquinolone therapies", "RX-ABX"),
        new("RX-CV-HTN", "Antihypertensives & Beta-Blockers", "ACE inhibitors, CCBs, ARBs, and diuretics", "RX-CV"),
        new("RX-DM-INS", "Insulins & Biologics", "Cold-chain injectable insulins and GLP-1 analogues", "RX-DM"),

        // Level 4 Deep Leaf Subcategories
        new("RX-ABX-CEPH-3G", "3rd-Generation Cephalosporins", "Parenteral and oral 3rd-gen cephalosporins (Ceftriaxone, Cefixime)", "RX-ABX-CEPH"),
        new("RX-DM-INS-BASAL", "Basal & Long-Acting Insulins", "Ultra-long-acting basal insulin analogues (2-8C cold chain)", "RX-DM-INS")
    ];

    private sealed record ExtraUomSpec(
        string UomCode,
        string DisplayName,
        decimal ConversionToBase,
        decimal? SaleUnitPrice,
        bool IsSellable,
        bool IsPurchasable,
        bool IsActive);

    private sealed record MedCareExpansionProductSpec(
        SeedProductSpec Spec,
        bool IsActive = true,
        bool HasReorderRules = false,
        ExtraUomSpec[]? ExtraUoms = null)
    {
        public ExtraUomSpec[] ExtraUoms { get; } = ExtraUoms ?? [];
    }

    private static MedCareExpansionProductSpec[] BuildMedCareExpansionCatalog() =>
    [
        // Antibiotics (3-4 level hierarchy) + Non-Sellable & Inactive UOM test case on MED-CEFT-1000
        new(new("MED-CEFT-1000", "622100100033", "RX-ABX-CEPH-3G", "Ceftriaxone 1g IV/IM Vial", "Ceftriaxone Sodium 1000mg", "Sandoz", "VIAL", 0.00m, true, 60, 42.00m, false,
                [new("VIAL", "Single Vial (1g)", 1m, 60.00m, true), new("BOX", "Hospital Box (10 Vials)", 10m, 580.00m, false)]),
            HasReorderRules: true,
            ExtraUoms:
            [
                new("CASE", "Master Case (100 Vials)", 100m, null, IsSellable: false, IsPurchasable: true, IsActive: true),
                new("OLD-PK", "Legacy Pack (5 Vials)", 5m, 285.00m, IsSellable: true, IsPurchasable: false, IsActive: false)
            ]),
        new(new("MED-AZI-500", "622100100034", "RX-ABX-MAC", "Zithromax 500mg Film-Coated Tablets", "Azithromycin Dihydrate 500mg", "Pfizer", "TAB", 0.00m, true, 60, 25.00m, false,
                [new("TAB", "Tablet", 1m, 36.00m, true), new("BOX", "Box (3 Tablets)", 3m, 105.00m, false), new("CASE", "Carton (30 Tablets)", 30m, 1020.00m, false)]),
            HasReorderRules: true),
        new(new("MED-CEFX-400", "622100100035", "RX-ABX-CEPH-3G", "Suprax 400mg Capsules", "Cefixime Trihydrate 400mg", "Hikma", "CAP", 0.00m, true, 60, 22.00m, false,
                [new("CAP", "Capsule", 1m, 32.00m, true), new("BOX", "Box (5 Capsules)", 5m, 155.00m, false)]),
            HasReorderRules: true),
        new(new("MED-CFOT-1000", "622100100036", "RX-ABX-CEPH-3G", "Claforan 1g IV/IM Vial", "Cefotaxime Sodium 1000mg", "Sanofi", "VIAL", 0.00m, true, 60, 38.00m, false,
                [new("VIAL", "Single Vial (1g)", 1m, 55.00m, true), new("BOX", "Box (10 Vials)", 10m, 530.00m, false)])),
        new(new("MED-ZIN-500", "622100100037", "RX-ABX-CEPH", "Zinnat 500mg Tablets", "Cefuroxime Axetil 500mg", "GSK", "TAB", 0.00m, true, 60, 16.00m, false,
                [new("TAB", "Tablet", 1m, 24.00m, true), new("STRIP", "Strip (5 Tablets)", 5m, 116.00m, false), new("BOX", "Box (10 Tablets)", 10m, 228.00m, false)]),
            HasReorderRules: true),
        new(new("MED-AMX-500", "622100100038", "RX-ABX-PEN", "E-Mox 500mg Capsules", "Amoxicillin Trihydrate 500mg", "EIPICO", "CAP", 0.00m, true, 60, 2.10m, false,
                [new("CAP", "Capsule", 1m, 3.20m, true), new("STRIP", "Strip (8 Capsules)", 8m, 24.50m, false), new("BOX", "Box (16 Capsules)", 16m, 48.00m, false)])),
        new(new("MED-CUR-1000", "622100100039", "RX-ABX-PEN", "Curam 1g Tablets", "Amoxicillin 875mg / Clavulanic Acid 125mg", "Sandoz", "TAB", 0.00m, true, 60, 6.50m, false,
                [new("TAB", "Tablet", 1m, 9.50m, true), new("STRIP", "Strip (7 Tablets)", 7m, 64.00m, false), new("BOX", "Box (14 Tablets)", 14m, 126.00m, false)]),
            HasReorderRules: true),
        new(new("MED-TAV-500", "622100100040", "RX-ABX-MAC", "Tavanic 500mg Tablets", "Levofloxacin Hemihydrate 500mg", "Sanofi", "TAB", 0.00m, true, 60, 18.50m, false,
                [new("TAB", "Tablet", 1m, 27.00m, true), new("BOX", "Box (5 Tablets)", 5m, 130.00m, false)])),
        new(new("MED-KLC-500", "622100100041", "RX-ABX-MAC", "Klacid 500mg Film-Coated Tablets", "Clarithromycin 500mg", "Abbott", "TAB", 0.00m, true, 60, 15.00m, false,
                [new("TAB", "Tablet", 1m, 22.00m, true), new("STRIP", "Strip (7 Tablets)", 7m, 148.00m, false), new("BOX", "Box (14 Tablets)", 14m, 290.00m, false)])),
        new(new("MED-CIP-500", "622100100042", "RX-ABX-MAC", "Ciprofar 500mg Tablets", "Ciprofloxacin Hydrochloride 500mg", "Pharco", "TAB", 0.00m, true, 60, 3.40m, false,
                [new("TAB", "Tablet", 1m, 5.00m, true), new("STRIP", "Strip (10 Tablets)", 10m, 48.00m, false), new("BOX", "Box (20 Tablets)", 20m, 94.00m, false)])),

        // Cardiovascular
        new(new("MED-BISO-010", "622100100043", "RX-CV-HTN", "Concor 10mg Tablets", "Bisoprolol Fumarate 10mg", "Merck", "TAB", 0.00m, true, 90, 3.10m, false,
                [new("TAB", "Tablet", 1m, 4.60m, true), new("STRIP", "Strip (10 Tablets)", 10m, 44.00m, false), new("BOX", "Box (30 Tablets)", 30m, 128.00m, false)]),
            HasReorderRules: true),
        new(new("MED-ATOR-040", "622100100044", "RX-CV", "Ator 40mg Tablets", "Atorvastatin Calcium 40mg", "EIPICO", "TAB", 0.00m, true, 90, 4.50m, false,
                [new("TAB", "Tablet", 1m, 6.80m, true), new("STRIP", "Strip (10 Tablets)", 10m, 65.00m, false), new("BOX", "Box (30 Tablets)", 30m, 190.00m, false)]),
            HasReorderRules: true),
        new(new("MED-CRES-020", "622100100045", "RX-CV", "Crestor 20mg Tablets", "Rosuvastatin Calcium 20mg", "AstraZeneca", "TAB", 0.00m, true, 90, 11.50m, false,
                [new("TAB", "Tablet", 1m, 16.50m, true), new("STRIP", "Strip (7 Tablets)", 7m, 112.00m, false), new("BOX", "Box (28 Tablets)", 28m, 440.00m, false)])),
        new(new("MED-EXF-1016", "622100100046", "RX-CV-HTN", "Exforge 10/160mg Tablets", "Amlodipine 10mg / Valsartan 160mg", "Novartis", "TAB", 0.00m, true, 90, 9.20m, false,
                [new("TAB", "Tablet", 1m, 13.50m, true), new("STRIP", "Strip (14 Tablets)", 14m, 184.00m, false), new("BOX", "Box (28 Tablets)", 28m, 360.00m, false)])),
        new(new("MED-COVR-010", "622100100047", "RX-CV-HTN", "Coversyl 10mg Tablets", "Perindopril Arginine 10mg", "Servier", "TAB", 0.00m, true, 90, 7.40m, false,
                [new("TAB", "Tablet", 1m, 10.80m, true), new("BOX", "Bottle (30 Tablets)", 30m, 315.00m, false)])),
        new(new("MED-NORV-005", "622100100048", "RX-CV-HTN", "Norvasc 5mg Tablets", "Amlodipine Besylate 5mg", "Viatris", "TAB", 0.00m, true, 90, 3.80m, false,
                [new("TAB", "Tablet", 1m, 5.50m, true), new("STRIP", "Strip (10 Tablets)", 10m, 53.00m, false), new("BOX", "Box (30 Tablets)", 30m, 155.00m, false)])),
        new(new("MED-ASPR-081", "622100100049", "RX-CV", "Aspocid 75mg Enteric-Coated Tablets", "Acetylsalicylic Acid 75mg", "CID", "TAB", 0.00m, true, 90, 0.45m, false,
                [new("TAB", "Tablet", 1m, 0.75m, true), new("STRIP", "Strip (10 Tablets)", 10m, 7.00m, false), new("BOX", "Box (30 Tablets)", 30m, 20.00m, false)])),
        new(new("MED-LASX-040", "622100100050", "RX-CV-HTN", "Lasix 40mg Tablets", "Furosemide 40mg", "Sanofi", "TAB", 0.00m, true, 90, 1.20m, false,
                [new("TAB", "Tablet", 1m, 1.80m, true), new("STRIP", "Strip (12 Tablets)", 12m, 21.00m, false), new("BOX", "Box (24 Tablets)", 24m, 40.00m, false)])),

        // Diabetes & Cold-Chain Insulins (Level 4)
        new(new("MED-TRES-100", "622100100051", "RX-DM-INS-BASAL", "Tresiba FlexTouch 100 U/mL Pen", "Insulin Degludec 100 Units/mL", "Novo Nordisk", "PEN", 0.00m, true, 90, 210.00m, true,
                [new("PEN", "Pre-Filled Pen (3mL)", 1m, 285.00m, true), new("BOX", "Box (5 Pens)", 5m, 1390.00m, false)]),
            HasReorderRules: true),
        new(new("MED-NVMX-100", "622100100052", "RX-DM-INS", "NovoMix 30 FlexPen 100 U/mL", "Biphasic Insulin Aspart 100 Units/mL", "Novo Nordisk", "PEN", 0.00m, true, 90, 135.00m, true,
                [new("PEN", "Pre-Filled Pen (3mL)", 1m, 185.00m, true), new("BOX", "Box (5 Pens)", 5m, 900.00m, false)]),
            HasReorderRules: true),
        new(new("MED-OZMP-100", "622100100053", "RX-DM-INS", "Ozempic 1mg/dose Pre-Filled Pen", "Semaglutide 1.34mg/mL Solution", "Novo Nordisk", "PEN", 0.00m, true, 90, 1850.00m, true,
                [new("PEN", "Pre-Filled Pen (3mL)", 1m, 2450.00m, true)]),
            HasReorderRules: true),
        new(new("MED-GLIM-002", "622100100054", "RX-DM", "Amaryl 2mg Tablets", "Glimepiride 2mg", "Sanofi", "TAB", 0.00m, true, 90, 2.30m, false,
                [new("TAB", "Tablet", 1m, 3.50m, true), new("STRIP", "Strip (15 Tablets)", 15m, 50.00m, false), new("BOX", "Box (30 Tablets)", 30m, 96.00m, false)]),
            HasReorderRules: true),
        new(new("MED-JARD-025", "622100100055", "RX-DM", "Jardiance 25mg Tablets", "Empagliflozin 25mg", "Boehringer Ingelheim", "TAB", 0.00m, true, 90, 24.00m, false,
                [new("TAB", "Tablet", 1m, 33.00m, true), new("STRIP", "Strip (10 Tablets)", 10m, 320.00m, false), new("BOX", "Box (30 Tablets)", 30m, 940.00m, false)]),
            HasReorderRules: true),
        new(new("MED-FORX-010", "622100100056", "RX-DM", "Forxiga 10mg Tablets", "Dapagliflozin Propanediol 10mg", "AstraZeneca", "TAB", 0.00m, true, 90, 18.00m, false,
                [new("TAB", "Tablet", 1m, 25.00m, true), new("STRIP", "Strip (14 Tablets)", 14m, 340.00m, false), new("BOX", "Box (28 Tablets)", 28m, 670.00m, false)])),

        // GI, CNS & Respiratory
        new(new("MED-OMEP-020", "622100100057", "RX-GI", "Losec 20mg Gastro-Resistant Capsules", "Omeprazole 20mg", "AstraZeneca", "CAP", 0.00m, true, 60, 5.80m, false,
                [new("CAP", "Capsule", 1m, 8.50m, true), new("STRIP", "Strip (7 Capsules)", 7m, 58.00m, false), new("BOX", "Box (14 Capsules)", 14m, 112.00m, false)]),
            HasReorderRules: true),
        new(new("MED-MOVI-SAC", "622100100058", "RX-GI", "Movicol Oral Powder Sachets", "Macrogol 3350 / Electrolytes", "Norgine", "SACHET", 0.00m, true, 60, 9.00m, false,
                [new("SACHET", "Sachet (13.8g)", 1m, 13.50m, true), new("BOX", "Box (20 Sachets)", 20m, 260.00m, false)])),
        new(new("MED-URIV-SAC", "622100100059", "RX-GI", "Urivin Effervescent Granules Sachets", "Piperazine / Colchicine / Khellin", "Amoun", "SACHET", 0.00m, true, 60, 2.20m, false,
                [new("SACHET", "Sachet (5g)", 1m, 3.50m, true), new("BOX", "Box (10 Sachets)", 10m, 33.00m, false)])),
        new(new("MED-MOTI-010", "622100100060", "RX-GI", "Motilium 10mg Tablets", "Domperidone 10mg", "Janssen", "TAB", 0.00m, true, 60, 2.10m, false,
                [new("TAB", "Tablet", 1m, 3.20m, true), new("STRIP", "Strip (10 Tablets)", 10m, 31.00m, false), new("BOX", "Box (30 Tablets)", 30m, 90.00m, false)])),
        new(new("MED-SUM-050", "622100100061", "RX-CNS", "Imigran 50mg Tablets", "Sumatriptan Succinate 50mg", "GSK", "TAB", 0.00m, true, 90, 28.00m, false,
                [new("TAB", "Tablet", 1m, 40.00m, true), new("BOX", "Box (2 Tablets)", 2m, 78.00m, false)]),
            HasReorderRules: true),
        new(new("MED-SER-050", "622100100062", "RX-CNS", "Lustral 50mg Tablets", "Sertraline Hydrochloride 50mg", "Viatris", "TAB", 0.00m, true, 90, 6.80m, false,
                [new("TAB", "Tablet", 1m, 9.80m, true), new("STRIP", "Strip (10 Tablets)", 10m, 95.00m, false), new("BOX", "Box (20 Tablets)", 20m, 186.00m, false)]),
            HasReorderRules: true),
        new(new("MED-MONT-010", "622100100063", "OTC-COLD", "Singulair 10mg Tablets", "Montelukast Sodium 10mg", "MSD", "TAB", 0.00m, true, 90, 7.90m, false,
                [new("TAB", "Tablet", 1m, 11.20m, true), new("STRIP", "Strip (14 Tablets)", 14m, 152.00m, false), new("BOX", "Box (28 Tablets)", 28m, 298.00m, false)]),
            HasReorderRules: true),
        new(new("MED-GAB-300", "622100100064", "RX-CNS", "Neurontin 300mg Capsules", "Gabapentin 300mg", "Viatris", "CAP", 0.00m, true, 90, 5.10m, false,
                [new("CAP", "Capsule", 1m, 7.50m, true), new("STRIP", "Strip (10 Capsules)", 10m, 72.00m, false), new("BOX", "Box (20 Capsules)", 20m, 140.00m, false)])),

        // Fast-Moving OTC & Pain
        new(new("MED-PAR-500", "622100100065", "OTC-PAIN", "Panadol Blue 500mg Tablets", "Paracetamol 500mg", "Haleon", "TAB", 0.00m, true, 60, 1.40m, false,
                [new("TAB", "Tablet", 1m, 2.20m, true), new("STRIP", "Strip (12 Tablets)", 12m, 25.00m, false), new("BOX", "Box (24 Tablets)", 24m, 48.00m, false)]),
            HasReorderRules: true),
        new(new("MED-IBU-400", "622100100066", "OTC-PAIN", "Brufen 400mg Tablets", "Ibuprofen 400mg", "Abbott", "TAB", 0.00m, true, 60, 1.50m, false,
                [new("TAB", "Tablet", 1m, 2.30m, true), new("STRIP", "Strip (10 Tablets)", 10m, 22.00m, false), new("BOX", "Box (30 Tablets)", 30m, 64.00m, false)]),
            HasReorderRules: true),
        new(new("MED-CTFS-050", "622100100067", "OTC-PAIN", "Catafast 50mg Oral Powder Sachets", "Diclofenac Potassium 50mg", "Novartis", "SACHET", 0.00m, true, 60, 3.90m, false,
                [new("SACHET", "Sachet (50mg)", 1m, 5.80m, true), new("BOX", "Box (9 Sachets)", 9m, 50.00m, false)])),
        new(new("MED-VOLT-AMP", "622100100068", "OTC-PAIN", "Voltaren 75mg/3mL IM Ampoules", "Diclofenac Sodium 75mg", "Novartis", "AMP", 0.00m, true, 60, 10.50m, false,
                [new("AMP", "Ampoule (3mL)", 1m, 15.50m, true), new("BOX", "Box (6 Ampoules)", 6m, 90.00m, false)])),
        new(new("MED-PCF-NGT", "622100100069", "OTC-COLD", "Panadol Cold & Flu Night Caplets", "Paracetamol / Chlorpheniramine / Pseudoephedrine", "Haleon", "CAP", 0.00m, true, 60, 2.20m, false,
                [new("CAP", "Caplet", 1m, 3.40m, true), new("STRIP", "Strip (12 Caplets)", 12m, 39.00m, false), new("BOX", "Box (24 Caplets)", 24m, 76.00m, false)])),
        new(new("MED-ORS-SAC", "622100100070", "OTC-COLD", "Rehydran-N Oral Rehydration Sachets", "Sodium Chloride / Potassium Chloride / Dextrose", "CID", "SACHET", 0.00m, true, 60, 1.50m, false,
                [new("SACHET", "Sachet (5.5g)", 1m, 2.40m, true), new("BOX", "Box (10 Sachets)", 10m, 22.00m, false)]),
            HasReorderRules: true),
        new(new("MED-CLAR-010", "622100100071", "OTC-COLD", "Claritine 10mg Tablets", "Loratadine 10mg", "Bayer", "TAB", 0.00m, true, 60, 2.70m, false,
                [new("TAB", "Tablet", 1m, 4.00m, true), new("STRIP", "Strip (10 Tablets)", 10m, 39.00m, false), new("BOX", "Box (20 Tablets)", 20m, 76.00m, false)])),

        // Pediatrics & Syrups (ML / BTL / CASE 3-level UOMs)
        new(new("MED-PAR-PED", "622100100072", "PED-SYR", "Cetal Pediatric Oral Suspension 120mL", "Paracetamol 250mg/5mL", "EIPICO", "ML", 0.00m, true, 60, 0.25m, false,
                [new("ML", "Milliliter (mL)", 1m, 0.40m, true), new("BTL", "Bottle (120mL)", 120m, 45.00m, false), new("CASE", "Case (12 Bottles)", 1440m, 520.00m, false)]),
            HasReorderRules: true),
        new(new("MED-BRF-SYR", "622100100073", "PED-SYR", "Brufen Pediatric Suspension 120mL", "Ibuprofen 100mg/5mL", "Abbott", "ML", 0.00m, true, 60, 0.35m, false,
                [new("ML", "Milliliter (mL)", 1m, 0.55m, true), new("BTL", "Bottle (120mL)", 120m, 62.00m, false), new("CASE", "Case (12 Bottles)", 1440m, 720.00m, false)])),
        new(new("MED-CET-SYR", "622100100074", "PED-SYR", "Zyrtec Oral Syrup 100mL", "Cetirizine 1mg/mL", "UCB", "ML", 0.00m, true, 60, 0.40m, false,
                [new("ML", "Milliliter (mL)", 1m, 0.60m, true), new("BTL", "Bottle (100mL)", 100m, 58.00m, false), new("CASE", "Case (12 Bottles)", 1200m, 675.00m, false)]),
            HasReorderRules: true),
        new(new("MED-AUG-SYR", "622100100075", "PED-SYR", "Augmentin 457mg/5mL Dry Suspension 70mL", "Amoxicillin 400mg / Clavulanic Acid 57mg", "GSK", "BTL", 0.00m, true, 60, 64.00m, false,
                [new("BTL", "Bottle (70mL)", 1m, 92.00m, true), new("CASE", "Case (12 Bottles)", 12m, 1080.00m, false)])),

        // Dermatology
        new(new("MED-FUC-015G", "622100100076", "DERM", "Fucidin 2% Topical Cream 15g", "Fusidic Acid 20mg/g", "LEO Pharma", "TUBE", 0.00m, true, 60, 34.00m, false,
                [new("TUBE", "Tube (15g)", 1m, 50.00m, true), new("BOX", "Box (10 Tubes)", 10m, 485.00m, false)]),
            HasReorderRules: true),
        new(new("MED-KEN-015G", "622100100077", "DERM", "Kenacomb Topical Cream 15g", "Triamcinolone / Neomycin / Gramicidin / Nystatin", "Bristol-Myers Squibb", "TUBE", 0.00m, true, 60, 22.00m, false,
                [new("TUBE", "Tube (15g)", 1m, 34.00m, true), new("BOX", "Box (10 Tubes)", 10m, 330.00m, false)])),
        new(new("MED-DRM-025G", "622100100078", "DERM", "Dermovate 0.05% Cream 25g", "Clobetasol Propionate 0.05%", "GSK", "TUBE", 0.00m, true, 60, 26.00m, false,
                [new("TUBE", "Tube (25g)", 1m, 39.00m, true), new("BOX", "Box (12 Tubes)", 12m, 455.00m, false)])),
        new(new("MED-CRV-454G", "622100100079", "DERM", "CeraVe Moisturizing Cream 454g Tub", "Ceramides 1, 3, 6-II / Hyaluronic Acid", "CeraVe", "JAR", 0.14m, true, 90, 520.00m, false,
                [new("JAR", "Tub (454g)", 1m, 740.00m, true)])),

        // Ophthalmic & ENT
        new(new("MED-SYS-010", "622100100080", "OPH-EYE", "Systane Ultra Lubricant Eye Drops 10mL", "Polyethylene Glycol 400 / Propylene Glycol", "Alcon", "BTL", 0.00m, true, 60, 145.00m, false,
                [new("BTL", "Dropper Bottle (10mL)", 1m, 205.00m, true), new("BOX", "Box (6 Bottles)", 6m, 1200.00m, false)])),
        new(new("MED-TOBR-005", "622100100081", "OPH-EYE", "Tobrex 0.3% Sterile Eye Drops 5mL", "Tobramycin 3mg/mL", "Novartis", "BTL", 0.00m, true, 60, 29.00m, false,
                [new("BTL", "Dropper Bottle (5mL)", 1m, 44.00m, true), new("BOX", "Box (10 Bottles)", 10m, 425.00m, false)])),
        new(new("MED-OTOC-010", "622100100082", "OPH-EYE", "Otocomb Ear Drops 10mL", "Polymyxin B / Neomycin / Hydrocortisone", "GSK", "BTL", 0.00m, true, 60, 18.00m, false,
                [new("BTL", "Dropper Bottle (10mL)", 1m, 28.00m, true)])),

        // Vitamins & Supplements
        new(new("MED-VITC-1000", "622100100083", "VIT-MIN", "Redoxon Vitamin C + Zinc 1000mg", "Ascorbic Acid 1000mg / Zinc 10mg", "Bayer", "TUBE", 0.14m, true, 90, 105.00m, false,
                [new("TUBE", "Tube (15 Tablets)", 1m, 155.00m, true), new("BOX", "Box (6 Tubes)", 6m, 900.00m, false)]),
            HasReorderRules: true),
        new(new("MED-ZINC-050", "622100100084", "VIT-MIN", "Octozinc 25mg Capsules", "Zinc Sulfate Heptahydrate 110mg", "October Pharma", "CAP", 0.14m, true, 90, 1.10m, false,
                [new("CAP", "Capsule", 1m, 1.80m, true), new("STRIP", "Strip (10 Capsules)", 10m, 17.00m, false), new("BOX", "Box (30 Capsules)", 30m, 49.00m, false)]),
            HasReorderRules: true),
        new(new("MED-NEUR-020", "622100100085", "VIT-MIN", "Neurobion Forte Coated Tablets", "Vitamin B1 / Vitamin B6 / Vitamin B12", "P&G Health", "TAB", 0.00m, true, 90, 2.80m, false,
                [new("TAB", "Tablet", 1m, 4.20m, true), new("STRIP", "Strip (10 Tablets)", 10m, 40.00m, false), new("BOX", "Box (20 Tablets)", 20m, 78.00m, false)])),
        new(new("MED-OSTE-030", "622100100086", "VIT-MIN", "Osteocare Original Tablets", "Calcium / Magnesium / Vitamin D3 / Zinc", "Vitabiotics", "TAB", 0.14m, true, 90, 2.50m, false,
                [new("TAB", "Tablet", 1m, 3.80m, true), new("STRIP", "Strip (15 Tablets)", 15m, 55.00m, false), new("BOX", "Box (30 Tablets)", 30m, 105.00m, false)])),

        // Non-Lot Medical Devices (14% VAT)
        new(new("MED-PULSE-OX", "622100100087", "DEV-DIAG", "Beurer PO 30 Fingertip Pulse Oximeter", "SpO2 & Pulse Rate Optical Sensor", "Beurer", "UNIT", 0.14m, false, 0, 1150.00m, false,
                [new("UNIT", "Device Unit", 1m, 1590.00m, true)])),
        new(new("MED-NEB-OMR", "622100100088", "DEV-DIAG", "Omron NE-C28P Compressor Nebulizer", "Aerosol Inhalation Therapy Compressor", "Omron", "UNIT", 0.14m, false, 0, 1680.00m, false,
                [new("UNIT", "Device Unit", 1m, 2290.00m, true)])),
        new(new("MED-THERM-DIG", "622100100089", "DEV-DIAG", "Microlife MT 16F1 Digital Thermometer", "Clinical Fever Thermometer (60-Second)", "Microlife", "UNIT", 0.14m, false, 0, 125.00m, false,
                [new("UNIT", "Device Unit", 1m, 185.00m, true)])),

        // Inactive Products (IsActive = false)
        new(new("MED-DISC-001", "622100100090", "RX-GI", "Zantac 150mg Tablets [Discontinued]", "Ranitidine Hydrochloride 150mg", "GSK", "TAB", 0.00m, true, 60, 1.50m, false,
                [new("TAB", "Tablet", 1m, 2.20m, true), new("BOX", "Box (20 Tablets)", 20m, 42.00m, false)]),
            IsActive: false),
        new(new("MED-DISC-002", "622100100091", "OTC-PAIN", "Vioxx 25mg Tablets [Discontinued]", "Rofecoxib 25mg", "MSD", "TAB", 0.00m, true, 60, 4.00m, false,
                [new("TAB", "Tablet", 1m, 6.00m, true), new("BOX", "Box (14 Tablets)", 14m, 80.00m, false)]),
            IsActive: false)
    ];

    private sealed record SeedStage2ExpansionDraftOrCancelledSpec(
        Guid SalesOrderId,
        string OrderNo,
        string OrderIdempotencyKey,
        string EmployeeNo,
        TimeSpan TimestampOffset,
        bool IsCancelled,
        IReadOnlyList<SeedStage2DraftLineSpec> Lines);

    private sealed record SeedStage2ExpansionReturnSpec(
        Guid ReturnId,
        string ReturnNo,
        string ReturnIdempotencyKey,
        Guid RefundId,
        string RefundIdempotencyKey,
        Guid ReturnInTxnId,
        string ReturnInTxnNo,
        string ReturnInTxnIdempotencyKey,
        Guid? ScrapOutTxnId,
        string? ScrapOutTxnNo,
        string? ScrapOutTxnIdempotencyKey,
        Guid TargetInvoiceId,
        string ReceivedByEmployeeNo,
        string ApprovedByEmployeeNo,
        TimeSpan TimestampOffset,
        string ReasonCode,
        IReadOnlyList<SeedStage2ReturnLineSpec> Lines);

    private sealed record MedCareBranchSalesBlueprint(
        Guid BranchId,
        IReadOnlyList<SeedStage2CompletedOrderSpec> CompletedOrders,
        IReadOnlyList<SeedStage2ExpansionDraftOrCancelledSpec> DraftOrders,
        IReadOnlyList<SeedStage2ExpansionReturnSpec> Returns);

    private static IReadOnlyList<MedCareBranchSalesBlueprint> BuildMedCareExpansionStage2Blueprints(
        IReadOnlyDictionary<string, Branch> branchesByCode)
    {
        static Guid D(string key) => DevSeedConstants.DeterministicGuid(key);

        var dtInv3Id = D("MEDCARE:sales-invoice:INV-MED-DT-0003");
        var dtInv4Id = D("MEDCARE:sales-invoice:INV-MED-DT-0004");
        var dtInv4Line1Id = D("MEDCARE:sales-invoice-line:INV-MED-DT-0004:1");
        var dtInv5Id = D("MEDCARE:sales-invoice:INV-MED-DT-0005");

        var mdInv1Id = D("MEDCARE:sales-invoice:INV-MED-MD-0001");
        var mdInv1Line1Id = D("MEDCARE:sales-invoice-line:INV-MED-MD-0001:1");
        var mdInv2Id = D("MEDCARE:sales-invoice:INV-MED-MD-0002");
        var mdInv3Id = D("MEDCARE:sales-invoice:INV-MED-MD-0003");

        var ncInv1Id = D("MEDCARE:sales-invoice:INV-MED-NC-0001");
        var ncInv1Line1Id = D("MEDCARE:sales-invoice-line:INV-MED-NC-0001:1");
        var ncInv1Line2Id = D("MEDCARE:sales-invoice-line:INV-MED-NC-0001:2");
        var ncInv2Id = D("MEDCARE:sales-invoice:INV-MED-NC-0002");
        var ncInv3Id = D("MEDCARE:sales-invoice:INV-MED-NC-0003");

        return
        [
            // Branch 1: MedCare Downtown (MED-DT)
            new MedCareBranchSalesBlueprint(
                BranchId: branchesByCode["MED-DT"].BranchId,
                CompletedOrders:
                [
                    // >14-day expired return-window test case (-20 days)
                    new(
                        SalesOrderId: D("MEDCARE:sales-order:POS-MED-DT-0004"),
                        OrderNo: "POS-MED-DT-0004",
                        OrderIdempotencyKey: "dev-seed:MEDCARE:MED-DT:pos-0004",
                        InvoiceId: dtInv3Id,
                        InvoiceNo: "INV-MED-DT-0003",
                        PaymentId: D("MEDCARE:sales-payment:INV-MED-DT-0003"),
                        PaymentIdempotencyKey: "dev-seed:MEDCARE:MED-DT:pay-0003",
                        SaleTxnId: D("MEDCARE:inventory-txn:SAL-MED-DT-0003"),
                        SaleTxnNo: "SAL-MED-DT-0003",
                        SaleTxnIdempotencyKey: "dev-seed:MEDCARE:MED-DT:sal-0003",
                        EmployeeNo: "MED-EMP-008",
                        TimestampOffset: TimeSpan.FromDays(-20),
                        CashTenderedAmount: 350.00m,
                        Note: "Historical POS cash sale (>14 days old) for expired return-window QA",
                        Lines:
                        [
                            new(D("MEDCARE:sales-order-line:POS-MED-DT-0004:1"), D("MEDCARE:sales-invoice-line:INV-MED-DT-0003:1"), "MED-CUR-1000", "BOX", 2m),
                            new(D("MEDCARE:sales-order-line:POS-MED-DT-0004:2"), D("MEDCARE:sales-invoice-line:INV-MED-DT-0003:2"), "MED-NEUR-020", "BOX", 1m)
                        ]),
                    // Fully refunded invoice (REFUNDED status via RET-MED-DT-0002 QUARANTINE)
                    new(
                        SalesOrderId: D("MEDCARE:sales-order:POS-MED-DT-0005"),
                        OrderNo: "POS-MED-DT-0005",
                        OrderIdempotencyKey: "dev-seed:MEDCARE:MED-DT:pos-0005",
                        InvoiceId: dtInv4Id,
                        InvoiceNo: "INV-MED-DT-0004",
                        PaymentId: D("MEDCARE:sales-payment:INV-MED-DT-0004"),
                        PaymentIdempotencyKey: "dev-seed:MEDCARE:MED-DT:pay-0004",
                        SaleTxnId: D("MEDCARE:inventory-txn:SAL-MED-DT-0004"),
                        SaleTxnNo: "SAL-MED-DT-0004",
                        SaleTxnIdempotencyKey: "dev-seed:MEDCARE:MED-DT:sal-0004",
                        EmployeeNo: "MED-EMP-008",
                        TimestampOffset: TimeSpan.FromDays(-4),
                        CashTenderedAmount: 500.00m,
                        Note: "POS sale subsequently fully refunded via RET-MED-DT-0002",
                        Lines:
                        [
                            new(D("MEDCARE:sales-order-line:POS-MED-DT-0005:1"), dtInv4Line1Id, "MED-ZIN-500", "BOX", 2m)
                        ]),
                    // Recent PAID Cold-Chain + NON-LOT device
                    new(
                        SalesOrderId: D("MEDCARE:sales-order:POS-MED-DT-0006"),
                        OrderNo: "POS-MED-DT-0006",
                        OrderIdempotencyKey: "dev-seed:MEDCARE:MED-DT:pos-0006",
                        InvoiceId: dtInv5Id,
                        InvoiceNo: "INV-MED-DT-0005",
                        PaymentId: D("MEDCARE:sales-payment:INV-MED-DT-0005"),
                        PaymentIdempotencyKey: "dev-seed:MEDCARE:MED-DT:pay-0005",
                        SaleTxnId: D("MEDCARE:inventory-txn:SAL-MED-DT-0005"),
                        SaleTxnNo: "SAL-MED-DT-0005",
                        SaleTxnIdempotencyKey: "dev-seed:MEDCARE:MED-DT:sal-0005",
                        EmployeeNo: "MED-EMP-008",
                        TimestampOffset: TimeSpan.FromDays(-1),
                        CashTenderedAmount: 2200.00m,
                        Note: "Cold-chain insulin pen + 14% VAT NON-LOT pulse oximeter sale",
                        Lines:
                        [
                            new(D("MEDCARE:sales-order-line:POS-MED-DT-0006:1"), D("MEDCARE:sales-invoice-line:INV-MED-DT-0005:1"), "MED-NVMX-100", "PEN", 2m),
                            new(D("MEDCARE:sales-order-line:POS-MED-DT-0006:2"), D("MEDCARE:sales-invoice-line:INV-MED-DT-0005:2"), "MED-PULSE-OX", "UNIT", 1m)
                        ])
                ],
                DraftOrders:
                [
                    new(
                        SalesOrderId: D("MEDCARE:sales-order:POS-MED-DT-0007"),
                        OrderNo: "POS-MED-DT-0007",
                        OrderIdempotencyKey: "dev-seed:MEDCARE:MED-DT:pos-0007",
                        EmployeeNo: "MED-EMP-008",
                        TimestampOffset: TimeSpan.FromHours(-1),
                        IsCancelled: false,
                        Lines:
                        [
                            new(D("MEDCARE:sales-order-line:POS-MED-DT-0007:1"), "MED-CON-005", "BOX", 1m),
                            new(D("MEDCARE:sales-order-line:POS-MED-DT-0007:2"), "MED-PAR-500", "BOX", 2m)
                        ]),
                    new(
                        SalesOrderId: D("MEDCARE:sales-order:POS-MED-DT-0008"),
                        OrderNo: "POS-MED-DT-0008",
                        OrderIdempotencyKey: "dev-seed:MEDCARE:MED-DT:pos-0008",
                        EmployeeNo: "MED-EMP-008",
                        TimestampOffset: TimeSpan.FromDays(-4),
                        IsCancelled: true,
                        Lines:
                        [
                            new(D("MEDCARE:sales-order-line:POS-MED-DT-0008:1"), "MED-TAV-500", "BOX", 1m)
                        ])
                ],
                Returns:
                [
                    // Full return -> INV-MED-DT-0004 becomes REFUNDED; approved by multi-branch pharmacist MED-EMP-012
                    new(
                        ReturnId: D("MEDCARE:sales-return:RET-MED-DT-0002"),
                        ReturnNo: "RET-MED-DT-0002",
                        ReturnIdempotencyKey: "dev-seed:MEDCARE:MED-DT:ret-0002",
                        RefundId: D("MEDCARE:sales-refund:RET-MED-DT-0002"),
                        RefundIdempotencyKey: "dev-seed:MEDCARE:MED-DT:ref-0002",
                        ReturnInTxnId: D("MEDCARE:inventory-txn:RIN-MED-DT-0002"),
                        ReturnInTxnNo: "RIN-MED-DT-0002",
                        ReturnInTxnIdempotencyKey: "dev-seed:MEDCARE:MED-DT:rin-0002",
                        ScrapOutTxnId: null,
                        ScrapOutTxnNo: null,
                        ScrapOutTxnIdempotencyKey: null,
                        TargetInvoiceId: dtInv4Id,
                        ReceivedByEmployeeNo: "MED-EMP-008",
                        ApprovedByEmployeeNo: "MED-EMP-012",
                        TimestampOffset: TimeSpan.FromDays(-3),
                        ReasonCode: "DAMAGED_PACKAGING",
                        Lines:
                        [
                            new(D("MEDCARE:sales-return-line:RET-MED-DT-0002:1"), dtInv4Line1Id, 20m, ReturnDisposition.QUARANTINE)
                        ])
                ]),

            // Branch 2: MedCare Maadi (MED-MD)
            new MedCareBranchSalesBlueprint(
                BranchId: branchesByCode["MED-MD"].BranchId,
                CompletedOrders:
                [
                    // Partially refunded via SCRAP return RET-MED-MD-0001
                    new(
                        SalesOrderId: D("MEDCARE:sales-order:POS-MED-MD-0001"),
                        OrderNo: "POS-MED-MD-0001",
                        OrderIdempotencyKey: "dev-seed:MEDCARE:MED-MD:pos-0001",
                        InvoiceId: mdInv1Id,
                        InvoiceNo: "INV-MED-MD-0001",
                        PaymentId: D("MEDCARE:sales-payment:INV-MED-MD-0001"),
                        PaymentIdempotencyKey: "dev-seed:MEDCARE:MED-MD:pay-0001",
                        SaleTxnId: D("MEDCARE:inventory-txn:SAL-MED-MD-0001"),
                        SaleTxnNo: "SAL-MED-MD-0001",
                        SaleTxnIdempotencyKey: "dev-seed:MEDCARE:MED-MD:sal-0001",
                        EmployeeNo: "MED-EMP-009",
                        TimestampOffset: TimeSpan.FromDays(-3),
                        CashTenderedAmount: 250.00m,
                        Note: "Maadi POS cash sale with partial SCRAP return",
                        Lines:
                        [
                            new(D("MEDCARE:sales-order-line:POS-MED-MD-0001:1"), mdInv1Line1Id, "MED-PAR-500", "BOX", 3m),
                            new(D("MEDCARE:sales-order-line:POS-MED-MD-0001:2"), D("MEDCARE:sales-invoice-line:INV-MED-MD-0001:2"), "MED-FUC-015G", "TUBE", 2m)
                        ]),
                    new(
                        SalesOrderId: D("MEDCARE:sales-order:POS-MED-MD-0002"),
                        OrderNo: "POS-MED-MD-0002",
                        OrderIdempotencyKey: "dev-seed:MEDCARE:MED-MD:pos-0002",
                        InvoiceId: mdInv2Id,
                        InvoiceNo: "INV-MED-MD-0002",
                        PaymentId: D("MEDCARE:sales-payment:INV-MED-MD-0002"),
                        PaymentIdempotencyKey: "dev-seed:MEDCARE:MED-MD:pay-0002",
                        SaleTxnId: D("MEDCARE:inventory-txn:SAL-MED-MD-0002"),
                        SaleTxnNo: "SAL-MED-MD-0002",
                        SaleTxnIdempotencyKey: "dev-seed:MEDCARE:MED-MD:sal-0002",
                        EmployeeNo: "MED-EMP-009",
                        TimestampOffset: TimeSpan.FromDays(-2),
                        CashTenderedAmount: 900.00m,
                        Note: "Maadi POS cash sale with chronic SGLT2 + NON-LOT digital thermometer",
                        Lines:
                        [
                            new(D("MEDCARE:sales-order-line:POS-MED-MD-0002:1"), D("MEDCARE:sales-invoice-line:INV-MED-MD-0002:1"), "MED-JARD-025", "STRIP", 2m),
                            new(D("MEDCARE:sales-order-line:POS-MED-MD-0002:2"), D("MEDCARE:sales-invoice-line:INV-MED-MD-0002:2"), "MED-THERM-DIG", "UNIT", 1m)
                        ]),
                    new(
                        SalesOrderId: D("MEDCARE:sales-order:POS-MED-MD-0003"),
                        OrderNo: "POS-MED-MD-0003",
                        OrderIdempotencyKey: "dev-seed:MEDCARE:MED-MD:pos-0003",
                        InvoiceId: mdInv3Id,
                        InvoiceNo: "INV-MED-MD-0003",
                        PaymentId: D("MEDCARE:sales-payment:INV-MED-MD-0003"),
                        PaymentIdempotencyKey: "dev-seed:MEDCARE:MED-MD:pay-0003",
                        SaleTxnId: D("MEDCARE:inventory-txn:SAL-MED-MD-0003"),
                        SaleTxnNo: "SAL-MED-MD-0003",
                        SaleTxnIdempotencyKey: "dev-seed:MEDCARE:MED-MD:sal-0003",
                        EmployeeNo: "MED-EMP-009",
                        TimestampOffset: TimeSpan.FromHours(-5),
                        CashTenderedAmount: 500.00m,
                        Note: "Maadi recent POS cash sale ready for partial return QA",
                        Lines:
                        [
                            new(D("MEDCARE:sales-order-line:POS-MED-MD-0003:1"), D("MEDCARE:sales-invoice-line:INV-MED-MD-0003:1"), "MED-IBU-400", "BOX", 2m),
                            new(D("MEDCARE:sales-order-line:POS-MED-MD-0003:2"), D("MEDCARE:sales-invoice-line:INV-MED-MD-0003:2"), "MED-VITC-1000", "TUBE", 2m)
                        ])
                ],
                DraftOrders:
                [
                    new(
                        SalesOrderId: D("MEDCARE:sales-order:POS-MED-MD-0004"),
                        OrderNo: "POS-MED-MD-0004",
                        OrderIdempotencyKey: "dev-seed:MEDCARE:MED-MD:pos-0004",
                        EmployeeNo: "MED-EMP-009",
                        TimestampOffset: TimeSpan.FromHours(-1),
                        IsCancelled: false,
                        Lines:
                        [
                            new(D("MEDCARE:sales-order-line:POS-MED-MD-0004:1"), "MED-LIP-020", "BOX", 1m),
                            new(D("MEDCARE:sales-order-line:POS-MED-MD-0004:2"), "MED-OMEP-020", "BOX", 1m)
                        ]),
                    new(
                        SalesOrderId: D("MEDCARE:sales-order:POS-MED-MD-0005"),
                        OrderNo: "POS-MED-MD-0005",
                        OrderIdempotencyKey: "dev-seed:MEDCARE:MED-MD:pos-0005",
                        EmployeeNo: "MED-EMP-009",
                        TimestampOffset: TimeSpan.FromDays(-3),
                        IsCancelled: true,
                        Lines:
                        [
                            new(D("MEDCARE:sales-order-line:POS-MED-MD-0005:1"), "MED-KLC-500", "BOX", 1m)
                        ])
                ],
                Returns:
                [
                    // SCRAP disposition return -> creates BOTH SALES_RETURN_IN + SCRAP_OUT on MAIN-SCRAP
                    new(
                        ReturnId: D("MEDCARE:sales-return:RET-MED-MD-0001"),
                        ReturnNo: "RET-MED-MD-0001",
                        ReturnIdempotencyKey: "dev-seed:MEDCARE:MED-MD:ret-0001",
                        RefundId: D("MEDCARE:sales-refund:RET-MED-MD-0001"),
                        RefundIdempotencyKey: "dev-seed:MEDCARE:MED-MD:ref-0001",
                        ReturnInTxnId: D("MEDCARE:inventory-txn:RIN-MED-MD-0001"),
                        ReturnInTxnNo: "RIN-MED-MD-0001",
                        ReturnInTxnIdempotencyKey: "dev-seed:MEDCARE:MED-MD:rin-0001",
                        ScrapOutTxnId: D("MEDCARE:inventory-txn:SCR-MED-MD-0001"),
                        ScrapOutTxnNo: "SCR-MED-MD-0001",
                        ScrapOutTxnIdempotencyKey: "dev-seed:MEDCARE:MED-MD:scr-0001",
                        TargetInvoiceId: mdInv1Id,
                        ReceivedByEmployeeNo: "MED-EMP-009",
                        ApprovedByEmployeeNo: "MED-EMP-006",
                        TimestampOffset: TimeSpan.FromDays(-2),
                        ReasonCode: "CONTAMINATED_RETURN",
                        Lines:
                        [
                            new(D("MEDCARE:sales-return-line:RET-MED-MD-0001:1"), mdInv1Line1Id, 24m, ReturnDisposition.SCRAP)
                        ])
                ]),

            // Branch 3: MedCare Nasr City (MED-NC)
            new MedCareBranchSalesBlueprint(
                BranchId: branchesByCode["MED-NC"].BranchId,
                CompletedOrders:
                [
                    // Partially refunded via mixed RESTOCK + QUARANTINE multi-line return RET-MED-NC-0001
                    new(
                        SalesOrderId: D("MEDCARE:sales-order:POS-MED-NC-0001"),
                        OrderNo: "POS-MED-NC-0001",
                        OrderIdempotencyKey: "dev-seed:MEDCARE:MED-NC:pos-0001",
                        InvoiceId: ncInv1Id,
                        InvoiceNo: "INV-MED-NC-0001",
                        PaymentId: D("MEDCARE:sales-payment:INV-MED-NC-0001"),
                        PaymentIdempotencyKey: "dev-seed:MEDCARE:MED-NC:pay-0001",
                        SaleTxnId: D("MEDCARE:inventory-txn:SAL-MED-NC-0001"),
                        SaleTxnNo: "SAL-MED-NC-0001",
                        SaleTxnIdempotencyKey: "dev-seed:MEDCARE:MED-NC:sal-0001",
                        EmployeeNo: "MED-EMP-011",
                        TimestampOffset: TimeSpan.FromDays(-2),
                        CashTenderedAmount: 1500.00m,
                        Note: "Nasr City POS cash sale with mixed RESTOCK + QUARANTINE partial return",
                        Lines:
                        [
                            new(D("MEDCARE:sales-order-line:POS-MED-NC-0001:1"), ncInv1Line1Id, "MED-FORX-010", "BOX", 2m),
                            new(D("MEDCARE:sales-order-line:POS-MED-NC-0001:2"), ncInv1Line2Id, "MED-FUC-015G", "TUBE", 2m)
                        ]),
                    new(
                        SalesOrderId: D("MEDCARE:sales-order:POS-MED-NC-0002"),
                        OrderNo: "POS-MED-NC-0002",
                        OrderIdempotencyKey: "dev-seed:MEDCARE:MED-NC:pos-0002",
                        InvoiceId: ncInv2Id,
                        InvoiceNo: "INV-MED-NC-0002",
                        PaymentId: D("MEDCARE:sales-payment:INV-MED-NC-0002"),
                        PaymentIdempotencyKey: "dev-seed:MEDCARE:MED-NC:pay-0002",
                        SaleTxnId: D("MEDCARE:inventory-txn:SAL-MED-NC-0002"),
                        SaleTxnNo: "SAL-MED-NC-0002",
                        SaleTxnIdempotencyKey: "dev-seed:MEDCARE:MED-NC:sal-0002",
                        EmployeeNo: "MED-EMP-011",
                        TimestampOffset: TimeSpan.FromDays(-1),
                        CashTenderedAmount: 1500.00m,
                        Note: "Nasr City Cold-Chain basal insulin + 14% VAT skincare sale",
                        Lines:
                        [
                            new(D("MEDCARE:sales-order-line:POS-MED-NC-0002:1"), D("MEDCARE:sales-invoice-line:INV-MED-NC-0002:1"), "MED-TRES-100", "PEN", 2m),
                            new(D("MEDCARE:sales-order-line:POS-MED-NC-0002:2"), D("MEDCARE:sales-invoice-line:INV-MED-NC-0002:2"), "MED-CRV-454G", "JAR", 1m)
                        ]),
                    new(
                        SalesOrderId: D("MEDCARE:sales-order:POS-MED-NC-0003"),
                        OrderNo: "POS-MED-NC-0003",
                        OrderIdempotencyKey: "dev-seed:MEDCARE:MED-NC:pos-0003",
                        InvoiceId: ncInv3Id,
                        InvoiceNo: "INV-MED-NC-0003",
                        PaymentId: D("MEDCARE:sales-payment:INV-MED-NC-0003"),
                        PaymentIdempotencyKey: "dev-seed:MEDCARE:MED-NC:pay-0003",
                        SaleTxnId: D("MEDCARE:inventory-txn:SAL-MED-NC-0003"),
                        SaleTxnNo: "SAL-MED-NC-0003",
                        SaleTxnIdempotencyKey: "dev-seed:MEDCARE:MED-NC:sal-0003",
                        EmployeeNo: "MED-EMP-011",
                        TimestampOffset: TimeSpan.FromHours(-4),
                        CashTenderedAmount: 2800.00m,
                        Note: "Nasr City pediatric ML/BTL suspension + NON-LOT nebulizer sale",
                        Lines:
                        [
                            new(D("MEDCARE:sales-order-line:POS-MED-NC-0003:1"), D("MEDCARE:sales-invoice-line:INV-MED-NC-0003:1"), "MED-BRF-SYR", "BTL", 2m),
                            new(D("MEDCARE:sales-order-line:POS-MED-NC-0003:2"), D("MEDCARE:sales-invoice-line:INV-MED-NC-0003:2"), "MED-NEB-OMR", "UNIT", 1m)
                        ])
                ],
                DraftOrders:
                [
                    new(
                        SalesOrderId: D("MEDCARE:sales-order:POS-MED-NC-0004"),
                        OrderNo: "POS-MED-NC-0004",
                        OrderIdempotencyKey: "dev-seed:MEDCARE:MED-NC:pos-0004",
                        EmployeeNo: "MED-EMP-011",
                        TimestampOffset: TimeSpan.FromHours(-1),
                        IsCancelled: false,
                        Lines:
                        [
                            new(D("MEDCARE:sales-order-line:POS-MED-NC-0004:1"), "MED-GLU-1000", "BOX", 1m),
                            new(D("MEDCARE:sales-order-line:POS-MED-NC-0004:2"), "MED-CET-SYR", "BTL", 2m)
                        ]),
                    new(
                        SalesOrderId: D("MEDCARE:sales-order:POS-MED-NC-0005"),
                        OrderNo: "POS-MED-NC-0005",
                        OrderIdempotencyKey: "dev-seed:MEDCARE:MED-NC:pos-0005",
                        EmployeeNo: "MED-EMP-011",
                        TimestampOffset: TimeSpan.FromDays(-2),
                        IsCancelled: true,
                        Lines:
                        [
                            new(D("MEDCARE:sales-order-line:POS-MED-NC-0005:1"), "MED-CRES-020", "BOX", 1m)
                        ])
                ],
                Returns:
                [
                    // Multi-line mixed RESTOCK + QUARANTINE return at Nasr City (MED-EMP-011 received, MED-EMP-007 approved)
                    new(
                        ReturnId: D("MEDCARE:sales-return:RET-MED-NC-0001"),
                        ReturnNo: "RET-MED-NC-0001",
                        ReturnIdempotencyKey: "dev-seed:MEDCARE:MED-NC:ret-0001",
                        RefundId: D("MEDCARE:sales-refund:RET-MED-NC-0001"),
                        RefundIdempotencyKey: "dev-seed:MEDCARE:MED-NC:ref-0001",
                        ReturnInTxnId: D("MEDCARE:inventory-txn:RIN-MED-NC-0001"),
                        ReturnInTxnNo: "RIN-MED-NC-0001",
                        ReturnInTxnIdempotencyKey: "dev-seed:MEDCARE:MED-NC:rin-0001",
                        ScrapOutTxnId: null,
                        ScrapOutTxnNo: null,
                        ScrapOutTxnIdempotencyKey: null,
                        TargetInvoiceId: ncInv1Id,
                        ReceivedByEmployeeNo: "MED-EMP-011",
                        ApprovedByEmployeeNo: "MED-EMP-007",
                        TimestampOffset: TimeSpan.FromDays(-1),
                        ReasonCode: "CUSTOMER_EXCHANGE",
                        Lines:
                        [
                            new(D("MEDCARE:sales-return-line:RET-MED-NC-0001:1"), ncInv1Line1Id, 28m, ReturnDisposition.RESTOCK),
                            new(D("MEDCARE:sales-return-line:RET-MED-NC-0001:2"), ncInv1Line2Id, 1m, ReturnDisposition.QUARANTINE)
                        ])
                ])
        ];
    }
}

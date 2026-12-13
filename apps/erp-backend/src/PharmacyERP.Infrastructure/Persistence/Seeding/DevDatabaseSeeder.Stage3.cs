using PharmacyERP.Application.Features.Purchasing.Utilities;

namespace PharmacyERP.Infrastructure.Persistence.Seeding;

public sealed partial class DevDatabaseSeeder
{
    // Stage 3 Sentinel Codes & Document Numbers (MEDCARE)
    private const string MedCareSup1Code = "SUP-MED-001";
    private const string MedCareSup2Code = "SUP-MED-002";
    private const string MedCareSup3Code = "SUP-MED-003";
    private const string MedCareSup4InactiveCode = "SUP-MED-004";

    private const string MedCarePo1DraftNo = "PO-MED-DT-0001";
    private const string MedCarePo2ApprovedNo = "PO-MED-DT-0002";
    private const string MedCarePo3OrderedUserNo = "PO-MED-DT-0003";
    private const string MedCarePo4OrderedAiNo = "PO-MED-MD-0001";
    private const string MedCarePo5PartialNo = "PO-MED-DT-0004";
    private const string MedCarePo6ReceivedPaidNo = "PO-MED-DT-0005";
    private const string MedCarePo7ReceivedPartialPaidNo = "PO-MED-NC-0001";
    private const string MedCarePo8ClosedNo = "PO-MED-DT-0006";
    private const string MedCarePo9CancelledNo = "PO-MED-DT-0007";

    private const string MedCareVendorReturn1PostedNo = "VR-MED-DT-0001";
    private const string MedCareVendorReturn2DraftNo = "VR-MED-DT-0002";

    // Stage 3 Sentinel Codes & Document Numbers (ALNOUR)
    private const string AlNourSup1Code = "SUP-AN-001";
    private const string AlNourSup2InactiveCode = "SUP-AN-002";

    private const string AlNourPo1OrderedNo = "PO-AN-HEL-0001";
    private const string AlNourPo2ReceivedPaidNo = "PO-AN-HEL-0002";

    /// <summary>
    /// Verifies under an explicit system-bypass transaction whether Stage 3 purchasing seed sentinels
    /// already exist across both <c>MEDCARE</c> and <c>ALNOUR</c>.
    /// </summary>
    private async Task<bool> IsStage3AlreadySeededAsync(CancellationToken ct)
    {
        using var scope = _scopeFactory.CreateScope();
        var tenantContext = scope.ServiceProvider.GetRequiredService<ITenantContext>();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var db = scope.ServiceProvider.GetRequiredService<PharmacyDbContext>();

        // Explicit transaction + system bypass so FORCE RLS permits checking sentinels across tenants safely.
        tenantContext.AllowSystemBypass();
        await unitOfWork.BeginTransactionAsync(ct);
        try
        {
            bool hasMedCarePo = await db.PurchaseOrders
                .AsNoTracking()
                .AnyAsync(po => po.OrganizationId == DevSeedConstants.MedCareOrgId && po.PoNo == MedCarePo1DraftNo, ct);

            bool hasMedCareVendorReturn = await db.VendorReturns
                .AsNoTracking()
                .AnyAsync(vr => vr.OrganizationId == DevSeedConstants.MedCareOrgId && vr.ReturnNo == MedCareVendorReturn1PostedNo, ct);

            bool hasAlNourPo = await db.PurchaseOrders
                .AsNoTracking()
                .AnyAsync(po => po.OrganizationId == DevSeedConstants.AlNourOrgId && po.PoNo == AlNourPo1OrderedNo, ct);

            return hasMedCarePo && hasMedCareVendorReturn && hasAlNourPo;
        }
        finally
        {
            await unitOfWork.RollbackTransactionAsync(CancellationToken.None);
        }
    }

    private async Task<bool> HasStage3TenantSentinelAsync(
        Guid organizationId,
        string poSentinelNo,
        string? vendorReturnSentinelNo,
        CancellationToken ct)
    {
        using var scope = _scopeFactory.CreateScope();
        var tenantContext = scope.ServiceProvider.GetRequiredService<ITenantContext>();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var db = scope.ServiceProvider.GetRequiredService<PharmacyDbContext>();

        tenantContext.SetTenant(organizationId);
        await unitOfWork.BeginTransactionAsync(ct);
        try
        {
            bool hasPo = await db.PurchaseOrders
                .AsNoTracking()
                .AnyAsync(po => po.OrganizationId == organizationId && po.PoNo == poSentinelNo, ct);

            if (!hasPo || string.IsNullOrWhiteSpace(vendorReturnSentinelNo))
            {
                return hasPo;
            }

            return await db.VendorReturns
                .AsNoTracking()
                .AnyAsync(vr => vr.OrganizationId == organizationId && vr.ReturnNo == vendorReturnSentinelNo, ct);
        }
        finally
        {
            await unitOfWork.RollbackTransactionAsync(CancellationToken.None);
        }
    }

    private async Task SeedStage3Async(CancellationToken ct)
    {
        if (!await HasStage3TenantSentinelAsync(DevSeedConstants.MedCareOrgId, MedCarePo1DraftNo, MedCareVendorReturn1PostedNo, ct))
        {
            await SeedStage3MedCareAsync(ct);
        }

        if (!await HasStage3TenantSentinelAsync(DevSeedConstants.AlNourOrgId, AlNourPo1OrderedNo, null, ct))
        {
            await SeedStage3AlNourAsync(ct);
        }
    }

    private async Task SeedStage3MedCareAsync(CancellationToken ct)
    {
        var suppliers = new SeedStage3SupplierSpec[]
        {
            new(
                SupplierCode: MedCareSup1Code,
                LegalName: "Ibnsina Pharma Distribution S.A.E.",
                TaxRegistrationNumber: "EG-TAX-301-884-101",
                ContactEmail: "orders@ibnsina-pharma.test",
                Phone: "+20224015501",
                Address: new Address("Plot 14, Industrial Zone B3", "10th of Ramadan Logistics Hub", "Sharqia", "Sharqia", "44629", "EG"),
                DefaultLeadTimeDays: 2,
                IsActive: true),
            new(
                SupplierCode: MedCareSup2Code,
                LegalName: "Multipharma Egypt Wholesale",
                TaxRegistrationNumber: "EG-TAX-302-771-202",
                ContactEmail: "purchasing@multipharma-egypt.test",
                Phone: "+20226709912",
                Address: new Address("28 Autostrad Road, Nasr City", "Central Distribution Center", "Cairo", "Cairo", "11765", "EG"),
                DefaultLeadTimeDays: 3,
                IsActive: true),
            new(
                SupplierCode: MedCareSup3Code,
                LegalName: "United Company of Pharmacists (UCP)",
                TaxRegistrationNumber: "EG-TAX-303-552-303",
                ContactEmail: "supply@ucp-pharma.test",
                Phone: "+20238204415",
                Address: new Address("19 Industrial Axis, 6th of October", "Cold-Chain & Medical Devices Wing", "Giza", "Giza", "12573", "EG"),
                DefaultLeadTimeDays: 4,
                IsActive: true),
            new(
                SupplierCode: MedCareSup4InactiveCode,
                LegalName: "Delta Legacy Medical Imports",
                TaxRegistrationNumber: "EG-TAX-304-990-404",
                ContactEmail: "archive@deltalegacy.test",
                Phone: "+20225107788",
                Address: new Address("5 Salah Salem Road", "Building 2", "Cairo", "Cairo", "11566", "EG"),
                DefaultLeadTimeDays: 7,
                IsActive: false)
        };

        var supplierProducts = new SeedStage3SupplierProductSpec[]
        {
            new(MedCareSup1Code, "MED-AUG-1000", "BOX", 100.80m, "IBN-AUG-1G-14", 2, IsPreferred: true, IsActive: true),
            new(MedCareSup1Code, "MED-CON-005", "BOX", 63.00m, "IBN-CON-5-30", 2, IsPreferred: true, IsActive: true),
            new(MedCareSup1Code, "MED-LIP-020", "BOX", 162.00m, "IBN-LIP-20-30", 2, IsPreferred: true, IsActive: true),
            new(MedCareSup1Code, "MED-LAN-100P", "BOX", 725.00m, "IBN-LAN-5P", 1, IsPreferred: true, IsActive: true),
            new(MedCareSup1Code, "MED-TRES-100", "BOX", 1050.00m, "IBN-TRS-5P", 1, IsPreferred: true, IsActive: true),
            new(MedCareSup1Code, "MED-NEX-040", "BOX", 137.20m, "IBN-NEX-40-14", 2, IsPreferred: true, IsActive: true),
            new(MedCareSup2Code, "MED-AUG-1000", "BOX", 102.20m, "MLT-AUG-1G", 3, IsPreferred: false, IsActive: true),
            new(MedCareSup2Code, "MED-CON-005", "BOX", 64.50m, "MLT-CON-5", 4, IsPreferred: false, IsActive: true),
            new(MedCareSup2Code, "MED-PAR-500", "BOX", 34.80m, "MLT-PAR-500-24", 3, IsPreferred: true, IsActive: true),
            new(MedCareSup2Code, "MED-BEP-030G", "TUBE", 78.00m, "MLT-BEP-30G", 3, IsPreferred: true, IsActive: true),
            new(MedCareSup3Code, "MED-OMR-M3BP", "UNIT", 2150.00m, "UCP-OMR-M3", 3, IsPreferred: true, IsActive: true),
            new(MedCareSup3Code, "MED-CLX-040S", "BOX", 148.00m, "UCP-CLX-40", 2, IsPreferred: true, IsActive: true),
            new(MedCareSup3Code, "MED-CEFT-1000", "BOX", 420.00m, "UCP-CEFT-1G-10", 3, IsPreferred: true, IsActive: true),
            new(MedCareSup3Code, "MED-PAR-500", "BOX", 35.40m, "UCP-PAR-500-24", 4, IsPreferred: false, IsActive: true),
            new(MedCareSup4InactiveCode, "MED-PLV-075", "BOX", 230.00m, "DLT-PLV-75", 7, IsPreferred: false, IsActive: false)
        };

        var purchaseOrders = new SeedStage3PurchaseOrderSpec[]
        {
            // 1. DRAFT (Downtown low-stock cold-chain replenishment draft)
            new(
                PoNo: MedCarePo1DraftNo,
                SupplierCode: MedCareSup1Code,
                BranchCode: "MED-DT",
                CreatedByEmployeeNo: "MED-EMP-005",
                TargetStatus: PurchaseOrderStatus.DRAFT,
                CreatedByType: PurchaseOrderCreatedByType.USER,
                AdditionalCosts: 50.00m,
                ExpectedOffsetDays: 5,
                CreatedOffsetDays: -1,
                OrderedOffsetDays: null,
                Lines:
                [
                    new("MED-LAN-100P", "BOX", 4m, 725.00m, 0m, 90),
                    new("MED-TRES-100", "BOX", 3m, 1050.00m, 0m, 90)
                ],
                Receipts: [],
                Payments: [],
                ClosedOffsetDays: null),

            // 2. APPROVED (Downtown ready to transmit to supplier)
            new(
                PoNo: MedCarePo2ApprovedNo,
                SupplierCode: MedCareSup2Code,
                BranchCode: "MED-DT",
                CreatedByEmployeeNo: "MED-EMP-002",
                TargetStatus: PurchaseOrderStatus.APPROVED,
                CreatedByType: PurchaseOrderCreatedByType.USER,
                AdditionalCosts: 0.00m,
                ExpectedOffsetDays: 3,
                CreatedOffsetDays: -2,
                OrderedOffsetDays: null,
                Lines:
                [
                    new("MED-AZI-500", "BOX", 10m, 78.00m, 0m, 60),
                    new("MED-PAR-500", "BOX", 15m, 34.80m, 0m, 60)
                ],
                Receipts: [],
                Payments: [],
                ClosedOffsetDays: null),

            // 3. ORDERED USER (Downtown — ready for Frontend QA receiving of low-stock & out-of-stock items)
            new(
                PoNo: MedCarePo3OrderedUserNo,
                SupplierCode: MedCareSup1Code,
                BranchCode: "MED-DT",
                CreatedByEmployeeNo: "MED-EMP-001",
                TargetStatus: PurchaseOrderStatus.ORDERED,
                CreatedByType: PurchaseOrderCreatedByType.USER,
                AdditionalCosts: 40.00m,
                ExpectedOffsetDays: 2,
                CreatedOffsetDays: -3,
                OrderedOffsetDays: -2,
                Lines:
                [
                    new("MED-LAN-100P", "BOX", 5m, 725.00m, 0m, 90),
                    new("MED-MONT-010", "BOX", 6m, 98.00m, 0m, 60),
                    new("MED-AUG-1000", "BOX", 10m, 100.80m, 0m, 60)
                ],
                Receipts: [],
                Payments: [],
                ClosedOffsetDays: null),

            // 4. ORDERED AI_ASSISTED (Maadi — ready for Frontend QA receiving of low-stock & out-of-stock items)
            new(
                PoNo: MedCarePo4OrderedAiNo,
                SupplierCode: MedCareSup3Code,
                BranchCode: "MED-MD",
                CreatedByEmployeeNo: "MED-EMP-003",
                TargetStatus: PurchaseOrderStatus.ORDERED,
                CreatedByType: PurchaseOrderCreatedByType.AI_ASSISTED,
                AdditionalCosts: 25.00m,
                ExpectedOffsetDays: 1,
                CreatedOffsetDays: -2,
                OrderedOffsetDays: -1,
                Lines:
                [
                    new("MED-CEFT-1000", "BOX", 6m, 420.00m, 0m, 60),
                    new("MED-VEN-100I", "INH", 12m, 58.00m, 0m, 90)
                ],
                Receipts: [],
                Payments: [],
                ClosedOffsetDays: null),

            // 5. PARTIALLY_RECEIVED + PARTIALLY_PAID + Overdue expected_on (Downtown normal-stock SKUs)
            new(
                PoNo: MedCarePo5PartialNo,
                SupplierCode: MedCareSup1Code,
                BranchCode: "MED-DT",
                CreatedByEmployeeNo: "MED-EMP-001",
                TargetStatus: PurchaseOrderStatus.PARTIALLY_RECEIVED,
                CreatedByType: PurchaseOrderCreatedByType.USER,
                AdditionalCosts: 60.00m,
                ExpectedOffsetDays: -1,
                CreatedOffsetDays: -7,
                OrderedOffsetDays: -6,
                Lines:
                [
                    new("MED-CON-005", "BOX", 10m, 63.00m, 0m, 60),
                    new("MED-LIP-020", "BOX", 8m, 162.00m, 0m, 60)
                ],
                Receipts:
                [
                    new(
                        TransactionNo: "PRC-MED-DT-0001",
                        SupplierInvoiceNo: "INV-IBN-2026-4401",
                        ReceivedByEmployeeNo: "MED-EMP-005",
                        ReceivedOffsetDays: -3,
                        Note: "Partial delivery #1 from Ibnsina Pharma",
                        Lines:
                        [
                            new(1, DevSeedConstants.MainSellableCode, 180m, 0m, "MEDCARE-PO-CON-2601", 420, -45),
                            new(2, DevSeedConstants.MainSellableCode, 150m, 0m, "MEDCARE-PO-LIP-2601", 450, -40)
                        ])
                ],
                Payments:
                [
                    new(500.00m, "MED-EMP-001", -2, "CASH-IBN-0041", "Partial advance payment on PO-MED-DT-0004")
                ],
                ClosedOffsetDays: null),

            // 6. RECEIVED + PAID (Downtown normal-stock & 14% VAT dermocosmetic; source for POSTED & DRAFT VendorReturns)
            new(
                PoNo: MedCarePo6ReceivedPaidNo,
                SupplierCode: MedCareSup2Code,
                BranchCode: "MED-DT",
                CreatedByEmployeeNo: "MED-EMP-002",
                TargetStatus: PurchaseOrderStatus.RECEIVED,
                CreatedByType: PurchaseOrderCreatedByType.USER,
                AdditionalCosts: 30.00m,
                ExpectedOffsetDays: -4,
                CreatedOffsetDays: -11,
                OrderedOffsetDays: -10,
                Lines:
                [
                    new("MED-AUG-1000", "BOX", 10m, 102.20m, 0m, 60),
                    new("MED-BEP-030G", "TUBE", 12m, 78.00m, 0m, 60)
                ],
                Receipts:
                [
                    new(
                        TransactionNo: "PRC-MED-DT-0002",
                        SupplierInvoiceNo: "INV-MLT-2026-8812",
                        ReceivedByEmployeeNo: "MED-EMP-005",
                        ReceivedOffsetDays: -8,
                        Note: "Full delivery from Multipharma Egypt",
                        Lines:
                        [
                            new(1, DevSeedConstants.MainSellableCode, 140m, 0m, "MEDCARE-PO-AUG-2601", 510, -35),
                            new(2, DevSeedConstants.MainSellableCode, 12m, 0m, "MEDCARE-PO-BEP-2601", 480, -30)
                        ])
                ],
                Payments:
                [
                    // Line 1: 1022.00 + Line 2: 936.00 + 14% VAT 131.04 + Addl 30.00 = 2119.04
                    new(1000.00m, "MED-EMP-002", -7, "CASH-MLT-8812-A", "First installment on PO-MED-DT-0005"),
                    new(1119.04m, "MED-EMP-001", -5, "CASH-MLT-8812-B", "Final settlement on PO-MED-DT-0005")
                ],
                ClosedOffsetDays: null),

            // 7. RECEIVED + PARTIALLY_PAID (Nasr City NON-LOT device + normal OTC)
            new(
                PoNo: MedCarePo7ReceivedPartialPaidNo,
                SupplierCode: MedCareSup3Code,
                BranchCode: "MED-NC",
                CreatedByEmployeeNo: "MED-EMP-004",
                TargetStatus: PurchaseOrderStatus.RECEIVED,
                CreatedByType: PurchaseOrderCreatedByType.USER,
                AdditionalCosts: 100.00m,
                ExpectedOffsetDays: -3,
                CreatedOffsetDays: -9,
                OrderedOffsetDays: -8,
                Lines:
                [
                    new("MED-OMR-M3BP", "UNIT", 2m, 2150.00m, 0m, 0),
                    new("MED-PAR-500", "BOX", 10m, 35.40m, 0m, 60)
                ],
                Receipts:
                [
                    new(
                        TransactionNo: "PRC-MED-NC-0001",
                        SupplierInvoiceNo: "INV-UCP-2026-1099",
                        ReceivedByEmployeeNo: "MED-EMP-007",
                        ReceivedOffsetDays: -6,
                        Note: "Full delivery including NON-LOT Omron monitors at Nasr City",
                        Lines:
                        [
                            new(1, DevSeedConstants.MainSellableCode, 2m, 0m, null, 0, 0),
                            new(2, DevSeedConstants.MainSellableCode, 240m, 0m, "MEDCARE-PO-PAR-2601", 400, -25)
                        ])
                ],
                Payments:
                [
                    // Total = 4300.00 + 602.00 + 354.00 + 100.00 = 5356.00; paid 2000.00 => PARTIALLY_PAID
                    new(2000.00m, "MED-EMP-004", -4, "CASH-UCP-1099-A", "Partial payment on PO-MED-NC-0001")
                ],
                ClosedOffsetDays: null),

            // 8. CLOSED (Downtown cold-chain half-received then CancelRemaining => EffectivePayableAmount < TotalAmount)
            new(
                PoNo: MedCarePo8ClosedNo,
                SupplierCode: MedCareSup3Code,
                BranchCode: "MED-DT",
                CreatedByEmployeeNo: "MED-EMP-001",
                TargetStatus: PurchaseOrderStatus.CLOSED,
                CreatedByType: PurchaseOrderCreatedByType.USER,
                AdditionalCosts: 40.00m,
                ExpectedOffsetDays: -5,
                CreatedOffsetDays: -13,
                OrderedOffsetDays: -12,
                Lines:
                [
                    new("MED-CLX-040S", "BOX", 10m, 148.00m, 0m, 90)
                ],
                Receipts:
                [
                    new(
                        TransactionNo: "PRC-MED-DT-0003",
                        SupplierInvoiceNo: "INV-UCP-2026-2201",
                        ReceivedByEmployeeNo: "MED-EMP-005",
                        ReceivedOffsetDays: -9,
                        Note: "Cold-chain partial receipt prior to closing remaining backorder",
                        Lines:
                        [
                            new(1, DevSeedConstants.ColdChainCode, 10m, 0m, "MEDCARE-PO-CLX-2601", 365, -20)
                        ])
                ],
                Payments:
                [
                    // TotalAmount = 1520.00, EffectivePayableAmount = 760.00, PaidAmount = 500.00
                    new(500.00m, "MED-EMP-001", -6, "CASH-UCP-2201-A", "Partial payment below effective payable on closed PO")
                ],
                ClosedOffsetDays: -8),

            // 9. CANCELLED (Pre-order cancellation with PaidAmount = 0)
            new(
                PoNo: MedCarePo9CancelledNo,
                SupplierCode: MedCareSup2Code,
                BranchCode: "MED-DT",
                CreatedByEmployeeNo: "MED-EMP-005",
                TargetStatus: PurchaseOrderStatus.CANCELLED,
                CreatedByType: PurchaseOrderCreatedByType.USER,
                AdditionalCosts: 0.00m,
                ExpectedOffsetDays: 10,
                CreatedOffsetDays: -4,
                OrderedOffsetDays: null,
                Lines:
                [
                    new("MED-NEX-040", "BOX", 5m, 137.20m, 0m, 60)
                ],
                Receipts: [],
                Payments: [],
                ClosedOffsetDays: null)
        };

        var vendorReturns = new SeedStage3VendorReturnSpec[]
        {
            new(
                ReturnNo: MedCareVendorReturn1PostedNo,
                SupplierCode: MedCareSup2Code,
                BranchCode: "MED-DT",
                CreatedByEmployeeNo: "MED-EMP-005",
                ReasonCode: "NEAR_EXPIRY_AGREEMENT",
                Note: "Returned 1 box (14 tabs) of MED-AUG-1000 under Multipharma supplier rotation agreement",
                PostReturn: true,
                CreatedOffsetDays: -3,
                PostedOffsetDays: -2,
                OutTxnNo: "VRT-MED-DT-0001",
                Lines:
                [
                    new(MedCarePo6ReceivedPaidNo, 1, DevSeedConstants.MainSellableCode, "MEDCARE-PO-AUG-2601", 14m, "NEAR_EXPIRY_AGREEMENT")
                ]),
            new(
                ReturnNo: MedCareVendorReturn2DraftNo,
                SupplierCode: MedCareSup2Code,
                BranchCode: "MED-DT",
                CreatedByEmployeeNo: "MED-EMP-005",
                ReasonCode: "DAMAGED_IN_TRANSIT",
                Note: "Draft return of 2 tubes of MED-BEP-030G awaiting pharmacist posting",
                PostReturn: false,
                CreatedOffsetDays: -1,
                PostedOffsetDays: null,
                OutTxnNo: null,
                Lines:
                [
                    new(MedCarePo6ReceivedPaidNo, 2, DevSeedConstants.MainSellableCode, "MEDCARE-PO-BEP-2601", 2m, "DAMAGED_IN_TRANSIT")
                ])
        };

        await SeedStage3TenantAsync(
            DevSeedConstants.MedCareOrgId,
            "MEDCARE",
            suppliers,
            supplierProducts,
            purchaseOrders,
            vendorReturns,
            ct);
    }

    private async Task SeedStage3AlNourAsync(CancellationToken ct)
    {
        var suppliers = new SeedStage3SupplierSpec[]
        {
            new(
                SupplierCode: AlNourSup1Code,
                LegalName: "Cairo Clinical Pharma Supply",
                TaxRegistrationNumber: "EG-TAX-401-112-501",
                ContactEmail: "orders@cairoclinical-supply.test",
                Phone: "+20224189901",
                Address: new Address("12 El-Nozha Street, Heliopolis", "Clinical Logistics Suite", "Cairo", "Cairo", "11341", "EG"),
                DefaultLeadTimeDays: 2,
                IsActive: true),
            new(
                SupplierCode: AlNourSup2InactiveCode,
                LegalName: "Nile Valley Inactive Distributors",
                TaxRegistrationNumber: "EG-TAX-402-223-502",
                ContactEmail: "archive@nilevalley-dist.test",
                Phone: "+20227901122",
                Address: new Address("7 Corniche El-Nil", "Maadi", "Cairo", "Cairo", "11728", "EG"),
                DefaultLeadTimeDays: 5,
                IsActive: false)
        };

        var supplierProducts = new SeedStage3SupplierProductSpec[]
        {
            new(AlNourSup1Code, "AN-ZIT-500", "BOX", 78.00m, "CCP-ZIT-500-3", 2, IsPreferred: true, IsActive: true),
            new(AlNourSup1Code, "AN-CRS-010", "BOX", 249.20m, "CCP-CRS-10-28", 2, IsPreferred: true, IsActive: true),
            new(AlNourSup2InactiveCode, "AN-AMA-002", "BOX", 64.50m, "NVD-AMA-2-30", 5, IsPreferred: false, IsActive: false)
        };

        var purchaseOrders = new SeedStage3PurchaseOrderSpec[]
        {
            // 1. ORDERED (Al-Nour Heliopolis low-stock AN-CRS-010 ready for QA receiving)
            new(
                PoNo: AlNourPo1OrderedNo,
                SupplierCode: AlNourSup1Code,
                BranchCode: "AN-HEL",
                CreatedByEmployeeNo: "AN-EMP-002",
                TargetStatus: PurchaseOrderStatus.ORDERED,
                CreatedByType: PurchaseOrderCreatedByType.USER,
                AdditionalCosts: 0.00m,
                ExpectedOffsetDays: 2,
                CreatedOffsetDays: -2,
                OrderedOffsetDays: -1,
                Lines:
                [
                    new("AN-CRS-010", "BOX", 5m, 249.20m, 0m, 90)
                ],
                Receipts: [],
                Payments: [],
                ClosedOffsetDays: null),

            // 2. RECEIVED + PAID (Al-Nour Heliopolis normal-stock AN-ZIT-500)
            new(
                PoNo: AlNourPo2ReceivedPaidNo,
                SupplierCode: AlNourSup1Code,
                BranchCode: "AN-HEL",
                CreatedByEmployeeNo: "AN-EMP-001",
                TargetStatus: PurchaseOrderStatus.RECEIVED,
                CreatedByType: PurchaseOrderCreatedByType.USER,
                AdditionalCosts: 15.00m,
                ExpectedOffsetDays: -3,
                CreatedOffsetDays: -7,
                OrderedOffsetDays: -6,
                Lines:
                [
                    new("AN-ZIT-500", "BOX", 6m, 78.00m, 0m, 60)
                ],
                Receipts:
                [
                    new(
                        TransactionNo: "PRC-AN-HEL-0001",
                        SupplierInvoiceNo: "INV-CCP-2026-0915",
                        ReceivedByEmployeeNo: "AN-EMP-002",
                        ReceivedOffsetDays: -4,
                        Note: "Full delivery of Zithromax 500mg at Heliopolis",
                        Lines:
                        [
                            new(1, DevSeedConstants.MainSellableCode, 18m, 0m, "ALNOUR-PO-ZIT-2601", 400, -30)
                        ])
                ],
                Payments:
                [
                    new(483.00m, "AN-EMP-001", -3, "CASH-CCP-0915", "Full cash payment for PO-AN-HEL-0002")
                ],
                ClosedOffsetDays: null)
        };

        await SeedStage3TenantAsync(
            DevSeedConstants.AlNourOrgId,
            "ALNOUR",
            suppliers,
            supplierProducts,
            purchaseOrders,
            [],
            ct);
    }

    private async Task SeedStage3TenantAsync(
        Guid orgId,
        string orgCode,
        IReadOnlyList<SeedStage3SupplierSpec> supplierSpecs,
        IReadOnlyList<SeedStage3SupplierProductSpec> supplierProductSpecs,
        IReadOnlyList<SeedStage3PurchaseOrderSpec> poSpecs,
        IReadOnlyList<SeedStage3VendorReturnSpec> vendorReturnSpecs,
        CancellationToken ct)
    {
        using var scope = _scopeFactory.CreateScope();
        var tenantContext = scope.ServiceProvider.GetRequiredService<ITenantContext>();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var db = scope.ServiceProvider.GetRequiredService<PharmacyDbContext>();
        var clock = scope.ServiceProvider.GetRequiredService<IDateTimeProvider>();

        tenantContext.SetTenant(orgId);
        await unitOfWork.BeginTransactionAsync(ct);

        try
        {
            var now = clock.UtcNow;
            var today = DateOnly.FromDateTime(now.UtcDateTime);
            var traceId = $"dev-seed-{orgCode.ToLowerInvariant()}-stage3-2026";
            var pendingAuditLogs = new List<AuditLog>();

            // 1. Load Stage 1/2 tenant foundation data inside the active RLS-bound transaction.
            var organization = await db.Organizations
                .AsNoTracking()
                .SingleAsync(o => o.OrganizationId == orgId, ct);

            var branchesByCode = await db.Branches
                .AsNoTracking()
                .Where(b => b.OrganizationId == orgId)
                .ToDictionaryAsync(b => b.BranchCode, StringComparer.Ordinal, ct);

            var employeesByNo = await db.Employees
                .AsNoTracking()
                .Where(e => e.OrganizationId == orgId)
                .ToDictionaryAsync(e => e.EmployeeNo, StringComparer.Ordinal, ct);

            var usersByEmployeeId = await db.UserAccounts
                .AsNoTracking()
                .Where(u => u.OrganizationId == orgId)
                .ToDictionaryAsync(u => u.EmployeeId, ct);

            var products = await db.Products
                .AsNoTracking()
                .Include(p => p.Uoms)
                .Where(p => p.OrganizationId == orgId)
                .ToListAsync(ct);

            var productMap = products.ToDictionary(
                p => p.Sku,
                p => (
                    Product: p,
                    BaseUom: p.Uoms.Single(u => u.IsBase),
                    UomsByCode: p.Uoms.ToDictionary(u => u.UomCode, StringComparer.Ordinal)),
                StringComparer.Ordinal);

            var locations = await db.InventoryLocations
                .AsNoTracking()
                .Where(l => l.OrganizationId == orgId)
                .ToListAsync(ct);
            var locationsByBranchAndCode = locations.ToDictionary(l => (l.BranchId, l.LocationCode));

            var existingBatches = await db.InventoryBatches
                .AsNoTracking()
                .Where(b => b.OrganizationId == orgId)
                .ToListAsync(ct);
            var nonLotBatchByProductId = existingBatches
                .Where(b => b.BatchNumber == DeterministicBatchIdGenerator.NonLotBatchNumber)
                .ToDictionary(b => b.ProductId);

            var trackedBalances = await db.StockBalances
                .AsTracking()
                .Where(sb => sb.OrganizationId == orgId)
                .ToListAsync(ct);
            var balancesByKey = trackedBalances.ToDictionary(sb => (sb.LocationId, sb.BatchId));

            // 2. Insert Suppliers & SupplierProducts -> SaveChangesAsync().
            var suppliersByCode = new Dictionary<string, Supplier>(StringComparer.Ordinal);
            foreach (var spec in supplierSpecs)
            {
                var supplierId = DevSeedConstants.DeterministicGuid($"{orgCode}:supplier:{spec.SupplierCode}");
                var supplier = Supplier.Create(
                    organizationId: orgId,
                    supplierCode: spec.SupplierCode,
                    legalName: spec.LegalName,
                    address: spec.Address,
                    defaultLeadTimeDays: spec.DefaultLeadTimeDays,
                    taxRegistrationNumber: spec.TaxRegistrationNumber,
                    contactEmail: spec.ContactEmail,
                    phone: spec.Phone,
                    isActive: spec.IsActive,
                    createdAt: now.AddDays(-30),
                    supplierId: supplierId);

                db.Suppliers.Add(supplier);
                suppliersByCode[spec.SupplierCode] = supplier;
            }

            var supplierProductsByKey = new Dictionary<(string SupplierCode, string Sku), SupplierProduct>();
            foreach (var spSpec in supplierProductSpecs)
            {
                var supplier = suppliersByCode[spSpec.SupplierCode];
                var (product, _, uomsByCode) = productMap[spSpec.Sku];
                var defaultUom = uomsByCode[spSpec.DefaultUomCode];
                var supplierProductId = DevSeedConstants.DeterministicGuid($"{orgCode}:supplier-product:{spSpec.SupplierCode}:{spSpec.Sku}");

                var supplierProduct = SupplierProduct.Create(
                    organizationId: orgId,
                    supplierId: supplier.SupplierId,
                    productId: product.ProductId,
                    defaultProductUomId: defaultUom.ProductUomId,
                    unitCostEntered: spSpec.UnitCostEntered,
                    supplierSku: spSpec.SupplierSku,
                    leadTimeDaysOverride: spSpec.LeadTimeDaysOverride,
                    isPreferred: spSpec.IsPreferred,
                    isActive: spSpec.IsActive,
                    createdAt: now.AddDays(-30),
                    supplierProductId: supplierProductId);

                db.SupplierProducts.Add(supplierProduct);
                supplierProductsByKey[(spSpec.SupplierCode, spSpec.Sku)] = supplierProduct;
            }

            await unitOfWork.SaveChangesAsync(ct);

            // 3. Insert dated InventoryBatches needed for PO receipts -> SaveChangesAsync().
            var receiptBatchesByProductAndNumber = new Dictionary<(Guid ProductId, string BatchNumber), InventoryBatch>();
            foreach (var poSpec in poSpecs)
            {
                foreach (var receiptSpec in poSpec.Receipts)
                {
                    var receivedAt = now.AddDays(receiptSpec.ReceivedOffsetDays);
                    foreach (var lineReceipt in receiptSpec.Lines)
                    {
                        var lineSpec = poSpec.Lines[lineReceipt.LineIndex - 1];
                        var (product, _, _) = productMap[lineSpec.Sku];
                        if (!product.LotTrackingRequired)
                        {
                            continue;
                        }

                        string batchNo = lineReceipt.BatchNumber
                            ?? throw new InvalidOperationException($"Lot-tracked SKU '{lineSpec.Sku}' requires a batch number.");
                        var key = (product.ProductId, batchNo);
                        if (receiptBatchesByProductAndNumber.ContainsKey(key))
                        {
                            continue;
                        }

                        var expiresOn = today.AddDays(lineReceipt.ExpiresOffsetDays);
                        var manufacturedOn = today.AddDays(lineReceipt.ManufacturedOffsetDays);
                        var batch = InventoryBatch.CreateDatedBatch(
                            organizationId: orgId,
                            productId: product.ProductId,
                            batchNumber: batchNo,
                            expiresOn: expiresOn,
                            manufacturedOn: manufacturedOn,
                            qualityStatus: BatchQualityStatus.AVAILABLE,
                            now: receivedAt);

                        db.InventoryBatches.Add(batch);
                        receiptBatchesByProductAndNumber[key] = batch;
                    }
                }
            }

            await unitOfWork.SaveChangesAsync(ct);

            // 4. Insert PurchaseOrders + PurchaseOrderLines across all lifecycle states -> SaveChangesAsync().
            var ordersByPoNo = new Dictionary<string, (PurchaseOrder Order, IReadOnlyList<PurchaseOrderLine> OrderedLines, SeedStage3PurchaseOrderSpec Spec)>(StringComparer.Ordinal);
            foreach (var poSpec in poSpecs)
            {
                var supplier = suppliersByCode[poSpec.SupplierCode];
                var branch = branchesByCode[poSpec.BranchCode];
                var creatorEmp = employeesByNo[poSpec.CreatedByEmployeeNo];
                var creatorUser = usersByEmployeeId[creatorEmp.EmployeeId];
                var createdAt = now.AddDays(poSpec.CreatedOffsetDays);
                var expectedOn = today.AddDays(poSpec.ExpectedOffsetDays);
                var poId = DevSeedConstants.DeterministicGuid($"{orgCode}:purchase-order:{poSpec.PoNo}");

                var poLines = new List<PurchaseOrderLine>(poSpec.Lines.Count);
                for (int i = 0; i < poSpec.Lines.Count; i++)
                {
                    var lineSpec = poSpec.Lines[i];
                    var (product, _, uomsByCode) = productMap[lineSpec.Sku];
                    var uom = uomsByCode[lineSpec.UomCode];
                    var lineId = DevSeedConstants.DeterministicGuid($"{orgCode}:purchase-order-line:{poSpec.PoNo}:{i + 1}");

                    var poLine = PurchaseOrderLine.Create(
                        organizationId: orgId,
                        purchaseOrderId: poId,
                        productId: product.ProductId,
                        productUomId: uom.ProductUomId,
                        enteredOrderedQty: lineSpec.EnteredOrderedQty,
                        conversionSnapshot: uom.ConversionToBase,
                        unitCostEntered: lineSpec.UnitCostEntered,
                        discountAmount: lineSpec.DiscountAmount,
                        taxRateSnapshot: product.TaxRate,
                        minRemainingShelfDays: lineSpec.MinRemainingShelfDays,
                        poLineId: lineId);

                    poLines.Add(poLine);
                }

                var po = PurchaseOrder.CreateDraft(
                    organizationId: orgId,
                    supplierId: supplier.SupplierId,
                    branchId: branch.BranchId,
                    createdByEmployeeId: creatorEmp.EmployeeId,
                    poNo: poSpec.PoNo,
                    currencyCode: organization.BaseCurrency,
                    additionalCosts: poSpec.AdditionalCosts,
                    idempotencyKey: $"dev-seed:{orgCode}:po:{poSpec.PoNo}",
                    lines: poLines,
                    expectedOn: expectedOn,
                    createdByType: poSpec.CreatedByType,
                    createdAt: createdAt,
                    purchaseOrderId: poId);

                switch (poSpec.TargetStatus)
                {
                    case PurchaseOrderStatus.DRAFT:
                        break;

                    case PurchaseOrderStatus.APPROVED:
                        po.Approve(createdAt.AddHours(2));
                        break;

                    case PurchaseOrderStatus.ORDERED:
                    {
                        var orderedAt = now.AddDays(poSpec.OrderedOffsetDays ?? poSpec.CreatedOffsetDays + 1);
                        po.Approve(createdAt.AddHours(2));
                        po.MarkOrdered(orderedAt);
                        break;
                    }

                    case PurchaseOrderStatus.PARTIALLY_RECEIVED:
                    case PurchaseOrderStatus.RECEIVED:
                    case PurchaseOrderStatus.CLOSED:
                    {
                        var orderedAt = now.AddDays(poSpec.OrderedOffsetDays ?? poSpec.CreatedOffsetDays + 1);
                        po.Approve(createdAt.AddHours(2));
                        po.MarkOrdered(orderedAt);

                        foreach (var receiptSpec in poSpec.Receipts)
                        {
                            var receivedAt = now.AddDays(receiptSpec.ReceivedOffsetDays);
                            var deltas = new Dictionary<Guid, (decimal AcceptedQtyBase, decimal RejectedQtyBase)>();
                            foreach (var lineReceipt in receiptSpec.Lines)
                            {
                                var poLine = poLines[lineReceipt.LineIndex - 1];
                                deltas[poLine.PoLineId] = (lineReceipt.AcceptedQtyBase, lineReceipt.RejectedQtyBase);

                                var lineSpec = poSpec.Lines[lineReceipt.LineIndex - 1];
                                if (supplierProductsByKey.TryGetValue((poSpec.SupplierCode, lineSpec.Sku), out var supplierProduct))
                                {
                                    supplierProduct.RecordLastPurchasedCost(poLine.UnitCostEntered, receivedAt);
                                }
                            }

                            po.ApplyReceiptProgress(deltas, receivedAt);
                        }

                        if (poSpec.TargetStatus == PurchaseOrderStatus.CLOSED)
                        {
                            var closedAt = now.AddDays(poSpec.ClosedOffsetDays ?? -1);
                            po.CancelRemaining(closedAt);
                        }

                        break;
                    }

                    case PurchaseOrderStatus.CANCELLED:
                        po.CancelPreOrder(createdAt.AddHours(4));
                        break;

                    default:
                        throw new InvalidOperationException($"Unsupported seed PurchaseOrderStatus '{poSpec.TargetStatus}'.");
                }

                db.PurchaseOrders.Add(po);
                ordersByPoNo[poSpec.PoNo] = (po, poLines, poSpec);

                pendingAuditLogs.Add(new AuditLog(
                    organizationId: orgId,
                    branchId: branch.BranchId,
                    actorUserId: creatorUser.UserId,
                    actorEmployeeId: creatorEmp.EmployeeId,
                    actorType: AuditActorType.SYSTEM,
                    action: $"STAGE3_SEED_{po.Status}",
                    entitySchema: "purchasing",
                    entityName: "PURCHASE_ORDER",
                    entityId: po.PurchaseOrderId,
                    beforeData: null,
                    afterData: JsonSerializer.Serialize(new
                    {
                        po.PoNo,
                        Status = po.Status.ToString(),
                        po.TotalAmount,
                        CreatedByType = po.CreatedByType.ToString()
                    }),
                    traceId: traceId,
                    createdAt: po.UpdatedAt));
            }

            await unitOfWork.SaveChangesAsync(ct);

            // 5. Insert append-only SupplierPayments and update PO PaidAmount / PaymentStatus -> SaveChangesAsync().
            foreach (var poSpec in poSpecs)
            {
                if (poSpec.Payments.Count == 0)
                {
                    continue;
                }

                var (po, _, _) = ordersByPoNo[poSpec.PoNo];
                for (int pIdx = 0; pIdx < poSpec.Payments.Count; pIdx++)
                {
                    var paySpec = poSpec.Payments[pIdx];
                    var recorderEmp = employeesByNo[paySpec.RecordedByEmployeeNo];
                    var recorderUser = usersByEmployeeId[recorderEmp.EmployeeId];
                    var paidAt = now.AddDays(paySpec.PaidOffsetDays);
                    var paymentId = DevSeedConstants.DeterministicGuid($"{orgCode}:supplier-payment:{poSpec.PoNo}:{pIdx + 1}");

                    po.RecordPayment(paySpec.Amount, organization.BaseCurrency, paidAt);

                    var payment = SupplierPayment.CreateCashPayment(
                        organizationId: orgId,
                        supplierId: po.SupplierId,
                        purchaseOrderId: po.PurchaseOrderId,
                        recordedByEmployeeId: recorderEmp.EmployeeId,
                        amount: paySpec.Amount,
                        currencyCode: organization.BaseCurrency,
                        idempotencyKey: $"dev-seed:{orgCode}:sup-pay:{poSpec.PoNo}:{pIdx + 1}",
                        paidAt: paidAt,
                        paymentReference: paySpec.PaymentReference,
                        note: paySpec.Note,
                        method: PaymentMethod.CASH,
                        supplierPaymentId: paymentId);

                    db.SupplierPayments.Add(payment);

                    pendingAuditLogs.Add(new AuditLog(
                        organizationId: orgId,
                        branchId: po.BranchId,
                        actorUserId: recorderUser.UserId,
                        actorEmployeeId: recorderEmp.EmployeeId,
                        actorType: AuditActorType.SYSTEM,
                        action: "SUPPLIER_PAYMENT_RECORDED",
                        entitySchema: "purchasing",
                        entityName: "SUPPLIER_PAYMENT",
                        entityId: payment.SupplierPaymentId,
                        beforeData: null,
                        afterData: JsonSerializer.Serialize(new
                        {
                            po.PoNo,
                            payment.Amount,
                            PoPaidAmount = po.PaidAmount,
                            PaymentStatus = po.PaymentStatus.ToString()
                        }),
                        traceId: traceId,
                        createdAt: paidAt));
                }
            }

            await unitOfWork.SaveChangesAsync(ct);

            // 6. Insert DRAFT PURCHASE_RECEIPT InventoryTxns, DRAFT VendorReturns, and VENDOR_RETURN_OUT InventoryTxns
            //    while updating tracked StockBalances -> SaveChangesAsync() before transitioning to POSTED.
            var draftTxnsToPost = new List<(InventoryTxn Txn, DateTimeOffset PostedAt, Guid ActorUserId, Guid ActorEmployeeId)>();
            var draftVendorReturnsToPost = new List<(VendorReturn Return, DateTimeOffset PostedAt, Guid ActorUserId, Guid ActorEmployeeId)>();

            // 6a. PURCHASE_RECEIPT ledger transactions & StockBalance WAC updates
            foreach (var poSpec in poSpecs)
            {
                if (poSpec.Receipts.Count == 0)
                {
                    continue;
                }

                var (po, poLines, _) = ordersByPoNo[poSpec.PoNo];
                var runningAcceptedByLineId = poLines.ToDictionary(l => l.PoLineId, _ => 0m);

                foreach (var receiptSpec in poSpec.Receipts)
                {
                    var receiverEmp = employeesByNo[receiptSpec.ReceivedByEmployeeNo];
                    var receiverUser = usersByEmployeeId[receiverEmp.EmployeeId];
                    var receivedAt = now.AddDays(receiptSpec.ReceivedOffsetDays);
                    var txnId = DevSeedConstants.DeterministicGuid($"{orgCode}:inventory-txn:{receiptSpec.TransactionNo}");

                    var receiptTxn = InventoryTxn.CreateDraft(
                        organizationId: orgId,
                        branchId: po.BranchId,
                        transactionNo: receiptSpec.TransactionNo,
                        transactionType: InventoryTransactionType.PURCHASE_RECEIPT,
                        idempotencyKey: $"dev-seed:{orgCode}:txn:{receiptSpec.TransactionNo}",
                        createdByEmployeeId: receiverEmp.EmployeeId,
                        now: receivedAt,
                        note: receiptSpec.Note,
                        purchaseOrderId: po.PurchaseOrderId,
                        inventoryTxnId: txnId,
                        supplierInvoiceNo: receiptSpec.SupplierInvoiceNo);

                    foreach (var lineReceipt in receiptSpec.Lines)
                    {
                        var poLine = poLines[lineReceipt.LineIndex - 1];
                        var lineSpec = poSpec.Lines[lineReceipt.LineIndex - 1];
                        var (product, baseUom, _) = productMap[lineSpec.Sku];
                        var location = locationsByBranchAndCode[(po.BranchId, lineReceipt.LocationCode)];

                        var batch = product.LotTrackingRequired
                            ? receiptBatchesByProductAndNumber[(product.ProductId, lineReceipt.BatchNumber!)]
                            : nonLotBatchByProductId[product.ProductId];

                        // Mirror PurchaseReceivingService pro-rata landed cost release & unrounded WAC math.
                        decimal effectiveBillableQty = poLine.OrderedQtyBase;
                        decimal priorAccepted = runningAcceptedByLineId[poLine.PoLineId];
                        decimal priorReleased = effectiveBillableQty > 0m
                            ? Math.Round(poLine.AllocatedAdditionalCost * (priorAccepted / effectiveBillableQty), 2, MidpointRounding.AwayFromZero)
                            : 0m;

                        decimal newAcceptedTotal = priorAccepted + lineReceipt.AcceptedQtyBase;
                        decimal newReleased = newAcceptedTotal >= effectiveBillableQty
                            ? poLine.AllocatedAdditionalCost
                            : Math.Round(poLine.AllocatedAdditionalCost * (newAcceptedTotal / effectiveBillableQty), 2, MidpointRounding.AwayFromZero);

                        decimal releasedAdditionalCost = Math.Round(newReleased - priorReleased, 2, MidpointRounding.AwayFromZero);
                        decimal incomingUnitCostBase = poLine.UnitCostBase + (releasedAdditionalCost / lineReceipt.AcceptedQtyBase);
                        decimal roundedIncomingUnitCostBase = Math.Round(incomingUnitCostBase, 4, MidpointRounding.AwayFromZero);

                        runningAcceptedByLineId[poLine.PoLineId] = newAcceptedTotal;

                        var balanceKey = (location.LocationId, batch.BatchId);
                        if (!balancesByKey.TryGetValue(balanceKey, out var stockBalance))
                        {
                            stockBalance = StockBalance.Create(orgId, location.LocationId, batch.BatchId, receivedAt);
                            balancesByKey[balanceKey] = stockBalance;
                            db.StockBalances.Add(stockBalance);
                        }

                        stockBalance.ApplyIncomingStock(lineReceipt.AcceptedQtyBase, incomingUnitCostBase, receivedAt);

                        var txnLineId = DevSeedConstants.DeterministicGuid($"{orgCode}:inventory-txn-line:{receiptSpec.TransactionNo}:{lineReceipt.LineIndex}");
                        receiptTxn.AddLine(
                            productId: product.ProductId,
                            locationId: location.LocationId,
                            batchId: batch.BatchId,
                            productUomId: baseUom.ProductUomId,
                            enteredQty: lineReceipt.AcceptedQtyBase,
                            conversionSnapshot: 1m,
                            quantityDeltaBase: lineReceipt.AcceptedQtyBase,
                            unitCostBase: roundedIncomingUnitCostBase,
                            salesOrderLineId: null,
                            salesReturnLineId: null,
                            purchaseOrderLineId: poLine.PoLineId,
                            vendorReturnLineId: null,
                            inventoryTxnLineId: txnLineId);
                    }

                    db.InventoryTxns.Add(receiptTxn);
                    draftTxnsToPost.Add((receiptTxn, receivedAt, receiverUser.UserId, receiverEmp.EmployeeId));
                }
            }

            // 6b. VendorReturns (DRAFT + to-be-POSTED) & VENDOR_RETURN_OUT ledger transaction
            foreach (var vrSpec in vendorReturnSpecs)
            {
                var supplier = suppliersByCode[vrSpec.SupplierCode];
                var branch = branchesByCode[vrSpec.BranchCode];
                var creatorEmp = employeesByNo[vrSpec.CreatedByEmployeeNo];
                var creatorUser = usersByEmployeeId[creatorEmp.EmployeeId];
                var createdAt = now.AddDays(vrSpec.CreatedOffsetDays);
                var vrId = DevSeedConstants.DeterministicGuid($"{orgCode}:vendor-return:{vrSpec.ReturnNo}");

                var vendorReturn = VendorReturn.CreateDraft(
                    organizationId: orgId,
                    supplierId: supplier.SupplierId,
                    branchId: branch.BranchId,
                    createdByEmployeeId: creatorEmp.EmployeeId,
                    returnNo: vrSpec.ReturnNo,
                    reasonCode: vrSpec.ReasonCode,
                    idempotencyKey: $"dev-seed:{orgCode}:vr:{vrSpec.ReturnNo}",
                    note: vrSpec.Note,
                    createdAt: createdAt,
                    vendorReturnId: vrId);

                InventoryTxn? outTxn = null;
                DateTimeOffset? postedAt = null;
                if (vrSpec.PostReturn)
                {
                    postedAt = now.AddDays(vrSpec.PostedOffsetDays ?? vrSpec.CreatedOffsetDays);
                    string outTxnNo = vrSpec.OutTxnNo
                        ?? throw new InvalidOperationException($"Posted VendorReturn '{vrSpec.ReturnNo}' requires OutTxnNo.");
                    var outTxnId = DevSeedConstants.DeterministicGuid($"{orgCode}:inventory-txn:{outTxnNo}");

                    outTxn = InventoryTxn.CreateDraft(
                        organizationId: orgId,
                        branchId: branch.BranchId,
                        transactionNo: outTxnNo,
                        transactionType: InventoryTransactionType.VENDOR_RETURN_OUT,
                        idempotencyKey: $"dev-seed:{orgCode}:txn:{outTxnNo}",
                        createdByEmployeeId: creatorEmp.EmployeeId,
                        now: postedAt.Value,
                        reasonCode: vrSpec.ReasonCode,
                        note: vrSpec.Note,
                        vendorReturnId: vendorReturn.VendorReturnId,
                        inventoryTxnId: outTxnId);
                }

                for (int lIdx = 0; lIdx < vrSpec.Lines.Count; lIdx++)
                {
                    var lineSpec = vrSpec.Lines[lIdx];
                    var (_, poLines, poSpec) = ordersByPoNo[lineSpec.SourcePoNo];
                    var poLine = poLines[lineSpec.SourceLineIndex - 1];
                    var poLineSpec = poSpec.Lines[lineSpec.SourceLineIndex - 1];
                    var (product, baseUom, _) = productMap[poLineSpec.Sku];
                    var location = locationsByBranchAndCode[(branch.BranchId, lineSpec.LocationCode)];

                    var batch = product.LotTrackingRequired
                        ? receiptBatchesByProductAndNumber[(product.ProductId, lineSpec.BatchNumber)]
                        : nonLotBatchByProductId[product.ProductId];

                    var vrLineId = DevSeedConstants.DeterministicGuid($"{orgCode}:vendor-return-line:{vrSpec.ReturnNo}:{lIdx + 1}");

                    decimal unitCostSnapshot = 0m;
                    if (vrSpec.PostReturn)
                    {
                        var stockBalance = balancesByKey[(location.LocationId, batch.BatchId)];
                        unitCostSnapshot = stockBalance.ApplyOutgoingStock(lineSpec.QuantityBase, postedAt!.Value);

                        var outTxnLineId = DevSeedConstants.DeterministicGuid($"{orgCode}:inventory-txn-line:{vrSpec.OutTxnNo}:{lIdx + 1}");
                        outTxn!.AddLine(
                            productId: product.ProductId,
                            locationId: location.LocationId,
                            batchId: batch.BatchId,
                            productUomId: baseUom.ProductUomId,
                            enteredQty: lineSpec.QuantityBase,
                            conversionSnapshot: 1m,
                            quantityDeltaBase: -lineSpec.QuantityBase,
                            unitCostBase: unitCostSnapshot,
                            salesOrderLineId: null,
                            salesReturnLineId: null,
                            purchaseOrderLineId: null,
                            vendorReturnLineId: vrLineId,
                            inventoryTxnLineId: outTxnLineId);
                    }

                    var vrLine = VendorReturnLine.Create(
                        organizationId: orgId,
                        vendorReturnId: vendorReturn.VendorReturnId,
                        branchId: branch.BranchId,
                        purchaseOrderLineId: poLine.PoLineId,
                        productId: product.ProductId,
                        batchId: batch.BatchId,
                        locationId: location.LocationId,
                        quantityBase: lineSpec.QuantityBase,
                        reasonCode: lineSpec.ReasonCode,
                        unitCostSnapshot: unitCostSnapshot,
                        vendorReturnLineId: vrLineId);

                    vendorReturn.AddLine(vrLine);
                }

                db.VendorReturns.Add(vendorReturn);
                if (vrSpec.PostReturn && outTxn is not null && postedAt.HasValue)
                {
                    db.InventoryTxns.Add(outTxn);
                    draftTxnsToPost.Add((outTxn, postedAt.Value, creatorUser.UserId, creatorEmp.EmployeeId));
                    draftVendorReturnsToPost.Add((vendorReturn, postedAt.Value, creatorUser.UserId, creatorEmp.EmployeeId));
                }
                else
                {
                    pendingAuditLogs.Add(new AuditLog(
                        organizationId: orgId,
                        branchId: branch.BranchId,
                        actorUserId: creatorUser.UserId,
                        actorEmployeeId: creatorEmp.EmployeeId,
                        actorType: AuditActorType.SYSTEM,
                        action: "VENDOR_RETURN_CREATED",
                        entitySchema: "purchasing",
                        entityName: "VENDOR_RETURN",
                        entityId: vendorReturn.VendorReturnId,
                        beforeData: null,
                        afterData: JsonSerializer.Serialize(new
                        {
                            vendorReturn.ReturnNo,
                            Status = vendorReturn.Status.ToString(),
                            LineCount = vendorReturn.Lines.Count
                        }),
                        traceId: traceId,
                        createdAt: createdAt));
                }
            }

            // CRITICAL: Save all DRAFT InventoryTxns & DRAFT VendorReturns first so PostgreSQL BEFORE/AFTER triggers
            // validate parent DRAFT status and cross-document source ownership cleanly before posting.
            await unitOfWork.SaveChangesAsync(ct);

            // 7. Atomically transition InventoryTxns and posted VendorReturns to POSTED + persist AuditLogs -> Commit.
            foreach (var (txn, postedAt, actorUserId, actorEmployeeId) in draftTxnsToPost)
            {
                txn.Post(postedAt);

                pendingAuditLogs.Add(new AuditLog(
                    organizationId: orgId,
                    branchId: txn.BranchId,
                    actorUserId: actorUserId,
                    actorEmployeeId: actorEmployeeId,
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
                        txn.SupplierInvoiceNo,
                        LineCount = txn.Lines.Count
                    }),
                    traceId: traceId,
                    createdAt: postedAt));
            }

            foreach (var (vr, postedAt, actorUserId, actorEmployeeId) in draftVendorReturnsToPost)
            {
                vr.Post(postedAt);

                pendingAuditLogs.Add(new AuditLog(
                    organizationId: orgId,
                    branchId: vr.BranchId,
                    actorUserId: actorUserId,
                    actorEmployeeId: actorEmployeeId,
                    actorType: AuditActorType.SYSTEM,
                    action: "VENDOR_RETURN_POSTED",
                    entitySchema: "purchasing",
                    entityName: "VENDOR_RETURN",
                    entityId: vr.VendorReturnId,
                    beforeData: null,
                    afterData: JsonSerializer.Serialize(new
                    {
                        vr.ReturnNo,
                        Status = vr.Status.ToString(),
                        LineCount = vr.Lines.Count
                    }),
                    traceId: traceId,
                    createdAt: postedAt));
            }

            db.AuditLogs.AddRange(pendingAuditLogs);

            await unitOfWork.SaveChangesAsync(ct);
            await unitOfWork.CommitTransactionAsync(ct);

            _logger.LogInformation(
                "Seeded Stage 3 purchasing for '{OrgCode}': {Suppliers} suppliers, {SupplierProducts} catalog links, {PurchaseOrders} purchase orders, {VendorReturns} vendor returns, {LedgerTxns} posted ledger transactions.",
                orgCode, supplierSpecs.Count, supplierProductSpecs.Count, poSpecs.Count, vendorReturnSpecs.Count, draftTxnsToPost.Count);
        }
        catch
        {
            await unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            throw;
        }
    }

    private sealed record SeedStage3SupplierSpec(
        string SupplierCode,
        string LegalName,
        string TaxRegistrationNumber,
        string ContactEmail,
        string Phone,
        Address Address,
        int DefaultLeadTimeDays,
        bool IsActive);

    private sealed record SeedStage3SupplierProductSpec(
        string SupplierCode,
        string Sku,
        string DefaultUomCode,
        decimal UnitCostEntered,
        string SupplierSku,
        int LeadTimeDaysOverride,
        bool IsPreferred,
        bool IsActive);

    private sealed record SeedStage3PoLineSpec(
        string Sku,
        string UomCode,
        decimal EnteredOrderedQty,
        decimal UnitCostEntered,
        decimal DiscountAmount,
        int MinRemainingShelfDays);

    private sealed record SeedStage3ReceiptLineSpec(
        int LineIndex,
        string LocationCode,
        decimal AcceptedQtyBase,
        decimal RejectedQtyBase,
        string? BatchNumber,
        int ExpiresOffsetDays,
        int ManufacturedOffsetDays);

    private sealed record SeedStage3ReceiptSpec(
        string TransactionNo,
        string SupplierInvoiceNo,
        string ReceivedByEmployeeNo,
        int ReceivedOffsetDays,
        string Note,
        IReadOnlyList<SeedStage3ReceiptLineSpec> Lines);

    private sealed record SeedStage3PaymentSpec(
        decimal Amount,
        string RecordedByEmployeeNo,
        int PaidOffsetDays,
        string PaymentReference,
        string Note);

    private sealed record SeedStage3PurchaseOrderSpec(
        string PoNo,
        string SupplierCode,
        string BranchCode,
        string CreatedByEmployeeNo,
        PurchaseOrderStatus TargetStatus,
        PurchaseOrderCreatedByType CreatedByType,
        decimal AdditionalCosts,
        int ExpectedOffsetDays,
        int CreatedOffsetDays,
        int? OrderedOffsetDays,
        IReadOnlyList<SeedStage3PoLineSpec> Lines,
        IReadOnlyList<SeedStage3ReceiptSpec> Receipts,
        IReadOnlyList<SeedStage3PaymentSpec> Payments,
        int? ClosedOffsetDays);

    private sealed record SeedStage3VendorReturnLineSpec(
        string SourcePoNo,
        int SourceLineIndex,
        string LocationCode,
        string BatchNumber,
        decimal QuantityBase,
        string ReasonCode);

    private sealed record SeedStage3VendorReturnSpec(
        string ReturnNo,
        string SupplierCode,
        string BranchCode,
        string CreatedByEmployeeNo,
        string ReasonCode,
        string Note,
        bool PostReturn,
        int CreatedOffsetDays,
        int? PostedOffsetDays,
        string? OutTxnNo,
        IReadOnlyList<SeedStage3VendorReturnLineSpec> Lines);
}

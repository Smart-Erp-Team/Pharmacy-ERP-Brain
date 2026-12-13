# PharmacyERP — Frontend Test Data & QA Guide (Development Seed)

This guide documents the realistic, English-only multi-tenant dataset automatically seeded into local `erp_db` by `DevDatabaseSeeder` when running the API in `Development` mode (`DevSeed:Enabled = true` in `appsettings.Development.json`).

> **Idempotency & Determinism:** All Organization IDs, Branch IDs, Location IDs, Product IDs, UOM IDs, Batch IDs, Sales Document IDs, and Enrollment Tokens below are deterministic. Running the API multiple times skips re-seeding cleanly once Stage 1, Stage 2, and the `MEDCARE` rich QA expansion exist. Existing databases with Stage 1 + base Stage 2 automatically backfill the `MEDCARE` expansion on next `Development` boot without duplicating existing records.
>
> **Wire Format (`snake_case` & String-Only Enums):** All Stage 1, Stage 2, and Stage 3 HTTP request/response JSON properties and query parameters strictly use **`snake_case`** (`JsonNamingPolicy.SnakeCaseLower`), and all enums serialize/deserialize as **strings only** (`allowIntegerValues: false`). See [`contracts/README.md`](./contracts/README.md) and [`contracts/openapi.v1.json`](./contracts/openapi.v1.json) for the authoritative contract.

---

## 1. Quick Login Credentials (All 3 Tenants)

**Login Endpoint:** `POST /api/v1/auth/login`

```json
{
  "organization_code": "MEDCARE",
  "username": "admin@medcare.test",
  "password": "MedCare@2026!"
}
```

### Tenant 1 — MedCare Wellness Pharmacies (`MEDCARE`)
- **Organization ID:** `11111111-1111-4111-8111-111111111101`
- **Organization Code:** `MEDCARE`
- **Dataset Size:** 3 Branches · 13 Employees · 12 Users (11 active, 1 disabled) · 25 Hierarchical Categories (4 levels deep) · 91 Products (89 active, 2 inactive; 4 pages at `page_size=25`) · 120 Reorder Rules · 15 Locations (`5` per branch incl. `MAIN-SCRAP`) · 137 Batches · 40 Posted Ledger Transactions · 480+ Stock Balances · 18 Sales Orders (`11` `COMPLETED`, `4` `DRAFT`, `3` `CANCELLED`) · 11 Issued Invoices (`7` `PAID`, `3` `PARTIALLY_REFUNDED`, `1` `REFUNDED`) · 4 Posted Sales Returns (`RESTOCK`, `QUARANTINE`, `SCRAP`)

| Email (`username`) | Password | Role | Branch Scope | Assigned Branch Name | Assigned Branch ID | Employee ID | Active |
| --- | --- | --- | --- | --- | --- | --- | --- |
| `admin@medcare.test` | `MedCare@2026!` | `Admin` | `ALL` | *(All MedCare Branches)* | — | — | `true` |
| `downtown.admin@medcare.test` | `MedCare@2026!` | `Admin` | `ASSIGNED` | MedCare - Downtown Flagship | `11111111-2222-4111-8111-000000000001` | — | `true` |
| `maadi.manager@medcare.test` | `MedCare@2026!` | `Admin` | `ASSIGNED` | MedCare - Maadi Medical Plaza | `11111111-2222-4111-8111-000000000002` | — | `true` |
| `nasrcity.manager@medcare.test` | `MedCare@2026!` | `Admin` | `ASSIGNED` | MedCare - Nasr City Hub | `11111111-2222-4111-8111-000000000003` | — | `true` |
| `sarah.pharm@medcare.test` | `MedCare@2026!` | `Pharmacist` | `ASSIGNED` | MedCare - Downtown Flagship | `11111111-2222-4111-8111-000000000001` | `7a30b62d-7835-b247-89e7-afcd415f84d7` | `true` |
| `omar.pharm@medcare.test` | `MedCare@2026!` | `Pharmacist` | `ASSIGNED` | MedCare - Maadi Medical Plaza | `11111111-2222-4111-8111-000000000002` | `ca3772ba-11fb-b044-a360-9fcb4ab4162f` | `true` |
| `lina.pharm@medcare.test` | `MedCare@2026!` | `Pharmacist` | `ASSIGNED` | MedCare - Nasr City Hub | `11111111-2222-4111-8111-000000000003` | `b598cdb0-f0e9-914d-afc9-c220a61a3684` | `true` |
| `yasmine.multibranch@medcare.test` | `MedCare@2026!` | `Pharmacist` | `ASSIGNED` | **Multi-Branch:** Downtown (`MED-DT`) + Maadi (`MED-MD`) | `...0001`, `...0002` | `682de949-13ea-8441-a378-14073bcc7569` | `true` *(multi-branch & `403` on NC)* |
| `cashier.downtown@medcare.test` | `MedCare@2026!` | `Cashier` | `ASSIGNED` | MedCare - Downtown Flagship | `11111111-2222-4111-8111-000000000001` | `33dc8301-099e-874c-a002-05b7cf3a8b0f` | `true` |
| `cashier.maadi@medcare.test` | `MedCare@2026!` | `Cashier` | `ASSIGNED` | MedCare - Maadi Medical Plaza | `11111111-2222-4111-8111-000000000002` | `ad1e19cd-aad1-d545-ab54-50a85bb2cfde` | `true` |
| `cashier.nasrcity@medcare.test` | `MedCare@2026!` | `Cashier` | `ASSIGNED` | MedCare - Nasr City Hub | `11111111-2222-4111-8111-000000000003` | `d1ce7f75-bfc7-6345-93f6-76373e8b3594` | `true` |
| `inactive.staff@medcare.test` | `MedCare@2026!` | `Pharmacist` | `ASSIGNED` | MedCare - Nasr City Hub | `11111111-2222-4111-8111-000000000003` | — | `false` *(403 test)* |
| *(No UserAccount — Employee Only)* | — | — | — | MedCare - Downtown Flagship (`MED-EMP-013`, Khaled Ibrahim) | `11111111-2222-4111-8111-000000000001` | `eea63df1-8fd9-0d49-8143-4484e2dacbe1` | Employee `true` *(unlinked user test)* |

### Tenant 2 — Al-Nour Clinical Pharmacy Group (`ALNOUR`)
- **Organization ID:** `22222222-2222-4222-8222-222222222202`
- **Organization Code:** `ALNOUR`
- **Dataset Size:** 2 Branches · 3 Users · 7 Categories · 16 Products (40 UOMs) · 16 Reorder Rules · 10 Locations (`5` per branch incl. `MAIN-SCRAP`) · 23 Batches · 11 Posted Ledger Transactions (`8` Stage 1 + `2` `SALE_ISSUE` + `1` `SALES_RETURN_IN`) · 68 Stock Balances · 2 Sales Orders (`COMPLETED`) · 2 Issued Invoices (`1` `PAID`, `1` `PARTIALLY_REFUNDED`) · 1 Posted Sales Return (`QUARANTINE`)

| Email (`username`) | Password | Role | Branch Scope | Assigned Branch Name | Assigned Branch ID | Active |
| --- | --- | --- | --- | --- | --- | --- |
| `admin@alnour.test` | `AlNour@2026!` | `Admin` | `ALL` | *(All Al-Nour Branches)* | — | `true` |
| `pharmacist@alnour.test` | `AlNour@2026!` | `Pharmacist` | `ASSIGNED` | Al-Nour - Heliopolis Medical Center | `22222222-2222-4222-8222-000000000001` | `true` |
| `cashier@alnour.test` | `AlNour@2026!` | `Cashier` | `ASSIGNED` | Al-Nour - Sheikh Zayed Clinic | `22222222-2222-4222-8222-000000000002` | `true` |

### Tenant 3 — GreenLeaf Family Pharmacy (`GREENLEAF`)
- **Organization ID:** `33333333-3333-4333-8333-333333333303`
- **Organization Code:** `GREENLEAF`
- **Dataset Size:** 1 Branch · 2 Users · 4 Categories · 11 Products (16 UOMs) · 8 Reorder Rules · 5 Locations (`MAIN-SELLABLE`, `BACKROOM-BULK`, `COLD-CHAIN`, `MAIN-QUARANTINE`, `MAIN-SCRAP`) · 17 Batches · 5 Posted Ledger Transactions · 27 Stock Balances

| Email (`username`) | Password | Role | Branch Scope | Assigned Branch Name | Assigned Branch ID | Active |
| --- | --- | --- | --- | --- | --- | --- |
| `owner@greenleaf.test` | `GreenLeaf@2026!` | `Admin` | `ALL` | *(All GreenLeaf Branches)* | — | `true` |
| `staff@greenleaf.test` | `GreenLeaf@2026!` | `Pharmacist` | `ASSIGNED` | GreenLeaf - Dokki Central | `33333333-2222-4333-8333-000000000001` | `true` |

---

## 2. Branch Enrollment Tokens, LocalNode Self-Enrollment & `BranchLocal` Runtime Mode

Operational stock, POS, and branch-receiving/vendor-return mutations (`POST /api/v1/inventory/adjustments`, `/api/v1/sales-orders*` writes, `/api/v1/sales-returns`, `/api/v1/sales-returns/{id}/refund`, `POST /api/v1/purchase-orders/{id}/receive`, `POST /api/v1/purchase-orders/{id}/cancel-remaining`, and `/api/v1/vendor-returns*` writes) are permitted **only** when the backend runs in `BranchLocal` mode:
- On **`Cloud`** mode, `RuntimeModeGuardMiddleware` short-circuits `BranchLocal`-only mutations and `/api/v1/local-node/*` **before authentication/authorization** and returns **`404 NOT_FOUND`** (`ApiErrorEnvelopeDto`).
- On **`BranchLocal`** mode:
  - Self-enrollment is supported via `GET /api/v1/local-node/status`, `POST /api/v1/local-node/activate` (redeems a Cloud enrollment token and pulls full-history `GET /api/v1/sync/bootstrap` automatically across 8 collections), `POST /api/v1/local-node/sync-now` (`Admin,Pharmacist`), and `POST /api/v1/local-node/reset` (`AdminOnly`, production-enabled; auto-drains pending `SYNC_OUTBOX`, blocks `409 CONFLICT` with `pending_outbox_count` if unsynced operations remain, and atomically purges all 38 tables via `fn_purge_branch_local_node_data`).
  - `POST /api/v1/inventory/adjustments` is enabled for `Admin` and `Pharmacist` (returning **`201 Created`** + `Location`), while `Cashier` receives **`403 FORBIDDEN`**.
  - POS orders (`/sales-orders*`), sales returns (`/sales-returns`), and deferred refunds (`/sales-returns/{id}/refund`) are enabled for `Cashier`, `Pharmacist`, and `Admin`.
  - Stage 3 receiving (`POST /api/v1/purchase-orders/{id}/receive`, `POST /api/v1/purchase-orders/{id}/cancel-remaining`) and vendor returns (`/api/v1/vendor-returns*` writes) are enabled for `Admin` and `Pharmacist`, while `Cashier` receives **`403 FORBIDDEN`**.
  - Conversely, Cloud-only routes (`/api/v1/organizations`, `/api/v1/canonical/*` except `/capabilities`, `/api/v1/branch-enrollment`, `/api/v1/sync/*`, `POST /api/v1/auth/change-password`, Stage 3 writes on `/suppliers*`, Cloud PO lifecycle `/purchase-orders`, `/purchase-orders/{id}/{approve,order,cancel}`, `POST /supplier-payments`, and Stage 1 writes on `/branches`, `/users`, `/employees`, `/product-categories`, `/products`, `/inventory/locations`, and `*/reorder-rule`) return **`404 NOT_FOUND`** on `BranchLocal`.

### How to Start Dual Demo (`Cloud :5001` + `BranchLocal :5002`) or Manual `BranchLocal`
```powershell
# Recommended: start both Cloud (:5001) and Self-Enrolling BranchLocal (:5002) nodes:
powershell -ExecutionPolicy Bypass -File .\start-dual-demo.ps1

# Or start a static BranchLocal instance (e.g., MedCare Downtown):
$env:ERP_RUNTIME_MODE = "BranchLocal"
$env:ENROLLED_BRANCH_ID = "11111111-2222-4111-8111-000000000001"
dotnet run --project src/PharmacyERP.Api
```

### Seeded Branches, Enrollment Tokens (`POST /api/v1/branch-enrollment`), and Main Location IDs

| Tenant | Branch Code | Branch Name | Branch ID (`ENROLLED_BRANCH_ID`) | Clear-Text One-Time Enrollment Token | `MAIN-SELLABLE` Location ID | `COLD-CHAIN` Location ID | `MAIN-QUARANTINE` Location ID |
| --- | --- | --- | --- | --- | --- | --- | --- |
| `MEDCARE` | `MED-DT` | MedCare - Downtown Flagship | `11111111-2222-4111-8111-000000000001` | `medcare-downtown-enroll-dev-2026` | `694cb9a9-c19d-3c46-be41-a7fc76fcdc9f` | `0381b7b2-23f9-da48-9ef0-e4d7b50851ee` | `f430db48-6608-4c41-a813-28be7a6d4afe` |
| `MEDCARE` | `MED-MD` | MedCare - Maadi Medical Plaza | `11111111-2222-4111-8111-000000000002` | `medcare-maadi-enroll-dev-2026` | `fc333b43-6599-b44e-9763-51606519c44a` | `2453d5e7-69e8-3945-9433-f7b3913a48db` | `13ed043e-4c08-4748-bbe6-75431c7866fd` |
| `MEDCARE` | `MED-NC` | MedCare - Nasr City Hub | `11111111-2222-4111-8111-000000000003` | `medcare-nasrcity-enroll-dev-2026` | `c27648ab-aec2-954d-b395-1527b653ebca` | `dcbb61f4-18a1-eb4a-abfa-138eae22d1a4` | `f49dedf9-7a6e-5a44-a9b1-8e33a78963ce` |
| `ALNOUR` | `AN-HEL` | Al-Nour - Heliopolis Medical Center | `22222222-2222-4222-8222-000000000001` | `alnour-heliopolis-enroll-dev-2026` | `a941e9a6-8346-6d44-a78d-69256b1ce015` | `ff631980-0833-1042-9643-c92aede66ed3` | `a0518471-7ff2-534e-af96-0e4247223e32` |
| `ALNOUR` | `AN-SZ` | Al-Nour - Sheikh Zayed Clinic | `22222222-2222-4222-8222-000000000002` | `alnour-sheikhzayed-enroll-dev-2026` | `1dcf4d6e-8ad1-924c-98fd-f45080b1b26e` | `b70099b8-8a0c-cb45-9059-2fab82c99f13` | `e23305d0-8a47-0d4a-b09b-0e484f5f9362` |
| `GREENLEAF` | `GL-DK` | GreenLeaf - Dokki Central | `33333333-2222-4333-8333-000000000001` | `greenleaf-dokki-enroll-dev-2026` | `2eceb0e6-b281-3f4a-a5c6-777c524be943` | `9d7abcb8-d849-c54d-b4e1-ed4d11a284cf` | `6ad86ebd-424d-0d44-bd9a-5ca828e41d8f` |

*(Each branch also has `BACKROOM-BULK` and `MAIN-SCRAP`. `MEDCARE` `BACKROOM-BULK`: DT `c3637b66-0ba5-9e4c-8b12-66e1fd91ac52`, MD `02906420-6057-ef4b-b1d9-171d906ee7da`, NC `bb94a269-5ea0-3c47-90cb-c164b604a833`. `MEDCARE` `MAIN-SCRAP`: DT `5e956001-6e66-7e40-8d85-aba16639147a`, MD `31176041-ef4a-f94f-8889-58c2d59501e4`, NC `b1de0ba8-8c0b-7040-83eb-79c27f6333b9`. One-time enrollment tokens are valid for 365 days from seed time.)*

---

## 3. Sample Catalog SKUs, EAN-13 Barcodes, UOMs & Batches

> **Barcode Search & GS1 DataMatrix Resolution:**
> - **Dedicated Scanner Endpoint:** `GET /api/v1/products/resolve-barcode?code={rawCode}&branch_id={optionalBranchId}` parses Egyptian **GS1 DataMatrix** (`]d2`/`]C1`/`]E0`/`]Q3` + AI `(01)`/`(17)`/`(10)`/`(21)` including `YYMM00` end-of-month expiry), **`GTIN_14`**, **`EAN_13`**, and **`RAW`**, returning `product` (with `uoms[]`) and `matched_batch` (or `product: null` with parsed fields if unmatched).
> - **Catalog Search:** `GET /api/v1/products?search={barcode_or_sku_or_gs1}` matches `name`, `sku`, `barcode`, `generic_name`, and `brand_name` case-insensitively and automatically extracts `EAN-13`/`GTIN-14` when a GS1 DataMatrix string is pasted or scanned.

### MedCare Wellness Pharmacies (`MEDCARE`) — Key Test Products

| SKU | EAN-13 Barcode | Product Name | Product ID | Lot Tracked | UOMs (`code = factor`, Price EGP, `product_uom_id`) | Test Scenario Highlight |
| --- | --- | --- | --- | --- | --- | --- |
| `MED-AUG-1000` | `6221001000019` | Augmentin 1g Film-Coated Tablets | `6dbdb1a7-c723-da4c-8e0e-b067c18bc710` | `true` | `TAB=1` (10.50, `9d28eb00-b850-564b-a237-ea00d077d047`) · `STRIP=7` (70.00, `b554caea-c8f3-f349-902e-8bc2049041bd`) · `BOX=14` (138.00, `db06a376-50a7-224c-b9c5-4f342c45debb`) | Multi-UOM, internal transfer history (DT), **Low Stock** at Maadi, **Near-Expiry** + **Expired** batch in Quarantine (DT) |
| `MED-PAN-500X` | `6221001000026` | Panadol Extra Advance 500mg | `686a214e-cbab-394b-b9df-8be2d07f6da2` | `true` | `TAB=1` (2.75, `d1e85af3-ab2d-eb4c-8fea-7913e8ccd278`) · `STRIP=8` (21.00, `1b18c116-e103-ef41-827a-2fd4fdd22ffe`) · `BOX=24` (60.00, `5d26d24a-9bda-3848-9ea7-0fa5f786451a`) | High-volume OTC, `ADJUSTMENT_IN` surplus history, **Near-Expiry** batch |
| `MED-CON-005` | `6221001000033` | Concor 5mg Tablets | `ccd9b3db-1890-424f-a04a-c3e4fbd4b60a` | `true` | `TAB=1` (3.20, `4911890b-6082-bb41-a614-a375ca40a859`) · `STRIP=10` (30.00, `46c61545-9249-9447-8211-546934b43063`) · `BOX=30` (87.00, `7c85e68f-3f4e-fc4c-b714-62673cd6f0b8`) | Chronic CV, `ADJUSTMENT_OUT` shrinkage history |
| `MED-LAN-100P` | `6221001000064` | Lantus SoloStar 100 U/mL Pen | `8938d660-a3d6-b744-a978-17249c950c1c` | `true` | `PEN=1` (195.00, `5f1b7926-e180-3e40-9d4d-87b59f90cad5`) · `BOX=5` (950.00, `8c0214c4-82ce-2748-b156-84d89d718e00`) | **Cold Chain (2–8°C)** fridge location, **Low Stock** at Downtown, **Near-Expiry** batch |
| `MED-CAT-050` | `6221001000088` | Cataflam 50mg Tablets | `8b232614-03fd-a841-a4d4-58ab9ec216ed` | `true` | `TAB=1` (3.40) · `STRIP=10` (33.00) · `BOX=20` (64.00) | **Expired** batch in Quarantine Bay at Downtown & Maadi |
| `MED-VEN-100I` | `6221001000101` | Ventolin Evohaler 100mcg | `a6f05eea-f1f7-6746-8741-0e00e818f3ca` | `true` | `INH=1` (82.00, `063dec04-204e-a54a-a695-c936cc9d9c71`) | **Out-of-Stock (`0` on-hand)** at Maadi (depleted via `ADJUSTMENT_OUT`) |
| `MED-CLX-040S` | `6221001000118` | Clexane 40mg/0.4mL Pre-Filled Syringes | `8d319479-b9b0-af42-a6ff-ac704434f55e` | `true` | `SYR=1` (105.00) · `BOX=2` (204.00) | **Cold Chain**, **Low Stock** at Nasr City, **Near-Expiry** batch |
| `MED-PLV-075` | `6221001000149` | Plavix 75mg Tablets | `0516e0a1-8862-e745-ae84-e738d078820d` | `true` | `TAB=1` (11.50) · `STRIP=14` (158.00) · `BOX=28` (310.00) | **Out-of-Stock** (zero stock with active reorder rule) at Nasr City |
| `MED-OMR-M3BP` | `6221001000248` | Omron M3 Comfort Blood Pressure Monitor | `b8f60890-97ab-4c45-a312-e6ea002d2790` | `false` | `UNIT=1` (2890.00, `ea266058-4a12-824c-9a66-6cbfc426360d`) | **Non-Lot Tracked** (`NON-LOT` system batch, `expires_on: null`, 14% VAT) |
| `MED-ACC-STRP` | `6221001000255` | Accu-Chek Instant Blood Glucose Test Strips | `dc3d9bfb-3334-0941-aa88-2c90418ffd20` | `true` | `STRIP=1` (9.00) · `BOX=50` (410.00) | High conversion ratio (`50`), **Near-Expiry** batch, 14% VAT |
| `MED-CEFT-1000` | `6221001000330` | Ceftriaxone 1g IV/IM Vial | `542bdd5a-a162-b84a-b51f-51b0fdcee520` | `true` | `VIAL=1` (60.00, `0fe8e4d8-9433-8949-b67d-f7550dd661ea`) · `BOX=10` (580.00, `5daffe1d-9644-bc4f-b4c1-fe09d22ff3d9`) · `CASE=100` (`IsSellable=false`, `d894f24f-be6f-e44a-9b92-16ad81e8323f`) · `OLD-PK=5` (**`IsActive=false`**, `36fe9fa5-e022-2341-bc28-a44666434317`) | **Non-Sellable UOM (`CASE`) + Inactive UOM (`OLD-PK`)** validation guard, Low Stock at Maadi, Quarantined batch |
| `MED-AZI-500` | `6221001000347` | Zithromax 500mg Film-Coated Tablets | `2106dd27-858f-7444-a079-846b1dd82c91` | `true` | `TAB=1` (36.00, `0e96aec7-13fb-6d4b-96bd-d5e70cacde33`) · `BOX=3` (105.00, `e2b881c4-8968-0c47-abb0-b17968855460`) · `CASE=30` (1020.00, `d8da5bd7-ad95-9b4d-9d66-d06f3e28ca85`) | **4-Batch FEFO + Quarantine**, Low Stock at Downtown |
| `MED-TRES-100` | `6221001000514` | Tresiba FlexTouch 100 U/mL Pen | `fb7e5c73-a93b-5744-9615-87e613dfb383` | `true` | `PEN=1` (285.00, `2f86825d-7a33-1a4a-bd5b-e0a4ebf7a588`) · `BOX=5` (1390.00, `bb3a5398-6718-c146-8d88-c3cad8e0b1fd`) | **Level-4 Category (`RX-DM-INS-BASAL`)**, **Cold Chain**, **3-Batch FEFO**, Low Stock at Downtown |
| `MED-PAR-PED` | `6221001000729` | Cetal Pediatric Oral Suspension 120mL | `d2e9b31f-c0fa-344b-b29a-ce90f04a852f` | `true` | `ML=1` (0.40, `842b6514-edb9-a44b-8012-e8b78d873121`) · `BTL=120` (45.00, `f83ae596-7d9a-934d-bee0-62931ef0a43c`) · `CASE=1440` (520.00, `21f2acc5-cc1a-f748-86a8-2218c2db5aa9`) | **3-Level `ML/BTL/CASE` (`1440` factor)**, Low Stock at Nasr City |
| `MED-PAR-500` | `6221001000651` | Panadol Blue 500mg Tablets | `e5dfba6d-08f9-8346-bdf7-4cfcd9b1f702` | `true` | `TAB=1` (2.20, `4cc64ff1-59cf-aa4c-b8d9-7bd299f2ebba`) · `STRIP=12` (25.00, `e7952eaa-87f6-7d4b-ae52-dbc88d8280ec`) · `BOX=24` (48.00, `6ed9fbd7-c5d9-6a4f-b56e-20c7aa638931`) | **High-Stock OTC + 3-Batch FEFO** |
| `MED-PULSE-OX` | `6221001000873` | Beurer PO 30 Fingertip Pulse Oximeter | `fe65dd7a-39e5-db4b-95a0-3df31441fe25` | `false` | `UNIT=1` (1590.00, `1710a8d8-a2a1-eb4b-944e-516e0a68662a`) | **`NON-LOT`**, 14% VAT (`DEV-DIAG`) |
| `MED-NEB-OMR` | `6221001000880` | Omron NE-C28P Compressor Nebulizer | `85ef625b-3524-1649-9f7a-7377145ceed0` | `false` | `UNIT=1` (2290.00, `a6f3765a-b3fd-a744-a1c3-7a710354272b`) | **`NON-LOT`**, 14% VAT (`DEV-DIAG`) |
| `MED-THERM-DIG` | `6221001000897` | Microlife MT 16F1 Digital Thermometer | `e2f06af0-742e-0242-b830-c3af4ec3f987` | `false` | `UNIT=1` (185.00, `068a7eb7-0d47-cc4a-a803-41f1d3a459c9`) | **`NON-LOT`**, 14% VAT (`DEV-DIAG`) |
| `MED-DISC-001` | `6221001000903` | Zantac 150mg Tablets [Discontinued] | `95812351-1348-514d-ae05-87ca31419618` | `true` | `TAB=1` (2.20) · `BOX=20` (42.00) | **`IsActive = false` (Inactive Product guard)** |
| `MED-DISC-002` | `6221001000910` | Vioxx 25mg Tablets [Discontinued] | `c995a42b-62b6-904b-bf3f-94ac22228771` | `true` | `TAB=1` (6.00) · `BOX=14` (80.00) | **`IsActive = false` (Inactive Product guard)** |

### MedCare QA Cheat Sheets (Categories, Search `GA-028`, FEFO, Stock Edge Cases & Reversible Txns)

#### A. Multi-Level Category Tree (25 Categories, 4 Levels Deep)
- `RX` -> `RX-ABX` -> `RX-ABX-CEPH` -> **`RX-ABX-CEPH-3G`** *(4 levels: `MED-CEFT-1000`, `MED-CEFX-400`, `MED-CFOT-1000`)*
- `RX` -> `RX-ABX` -> `RX-ABX-PEN` / `RX-ABX-MAC` *(3 levels)*
- `RX` -> `RX-CV` -> `RX-CV-HTN` *(3 levels)*
- `RX` -> `RX-DM` -> `RX-DM-INS` -> **`RX-DM-INS-BASAL`** *(4 levels: `MED-TRES-100`)*
- `PED` -> `PED-SYR` · `OPH` -> `OPH-EYE` · `VIT` -> `VIT-MIN` · `DEV` -> `DEV-DIAG` *(2 levels)*

#### B. `GA-028` Brand / Generic / Barcode Search Keywords
- **Generic Name searches:** `"Amoxicillin"`, `"Azithromycin"`, `"Ceftriaxone"`, `"Insulin"`, `"Paracetamol"`, `"Omeprazole"`, `"Atorvastatin"`.
- **Brand / Manufacturer searches:** `"Pfizer"`, `"Sanofi"`, `"Novartis"`, `"GSK"`, `"Novo Nordisk"`, `"AstraZeneca"`, `"Haleon"`, `"Beurer"`, `"Omron"`.
- **Pagination:** `GET /api/v1/products?page=1&page_size=25` returns `89` active products across **4 pages** (`25 + 25 + 25 + 14`); pass `&include_inactive=true` to see all **91** products (`MED-DISC-001`, `MED-DISC-002`).

#### C. FEFO Multi-Batch Flagships (3–4 Batches Each: `~16–24d` -> `~4–6m` -> `~18–22m`)
- `MED-CON-005` (`ccd9b3db-1890-424f-a04a-c3e4fbd4b60a`), `MED-LIP-020` (`42a59bc9-d8be-ae4b-a60b-0d3dd2b55fd6`), `MED-GLU-1000` (`1904a7dc-e5c2-7841-b3b2-43781c3aa3b7`), `MED-NEX-040` (`8440f9a4-cc67-af4f-830c-9c30be0e57cd`), `MED-AZI-500`, `MED-TRES-100` *(Cold Chain)*, `MED-OMEP-020`, `MED-PAR-500`.
- Batch naming pattern: `MEDCARE-FEFO-<PREFIX>-18D` -> `MEDCARE-FEFO-<PREFIX>-5M` -> `MEDCARE-FEFO-<PREFIX>-18M` (plus `MEDCARE-LOT-*` & `MEDCARE-QUAR-*`/`MEDCARE-EXP-*`).

#### D. Stock Edge Cases & Cold-Chain / Quarantine / Non-Lot Matrix
| Scenario | MedCare Downtown (`MED-DT`) | MedCare Maadi (`MED-MD`) | MedCare Nasr City (`MED-NC`) |
| --- | --- | --- | --- |
| **Low Stock** *(below reorder rule)* | `MED-LAN-100P`, `MED-TRES-100`, `MED-AZI-500` | `MED-AUG-1000`, `MED-CEFT-1000`, `MED-OMEP-020` | `MED-CLX-040S`, `MED-GLIM-002`, `MED-PAR-PED` |
| **Out-of-Stock (`0` depleted via `ADJ-OUT`)** | `MED-MONT-010` (`64c2f275-f8df-d540-9c41-f0aa3ec3dbcd`) | `MED-VEN-100I`, `MED-SER-050` (`169a4f07-94b2-9944-8cf5-657a5536292f`) | `MED-ATOR-040` (`d99e615b-9875-714d-bb99-893f3cd979ce`) |
| **Out-of-Stock (no balance row + reorder rule)** | `MED-SUM-050` (`18737952-414b-4f4e-a9ec-98d25cc75ca9`) | `MED-CEFX-400` (`a4fc64f9-5bf9-6044-9c37-8b9a3307e184`) | `MED-PLV-075`, `MED-BISO-010` (`8a062f1b-b307-d14a-9390-900b64eed912`) |
| **High-Stock Fast Moving OTC** | `MED-PAR-500`, `MED-IBU-400`, `MED-ORS-SAC`, `MED-CET-SYR`, `MED-VITC-1000`, `MED-ZINC-050` | *(same 6 across all branches)* | *(same 6 across all branches)* |
| **Cold Chain (`COLD-CHAIN` 2–8°C)** | `MED-LAN-100P`, `MED-CLX-040S`, `MED-TRES-100`, `MED-NVMX-100`, `MED-OZMP-100` | *(same 5 across all branches)* | *(same 5 across all branches)* |
| **Quarantine / Expired (`MAIN-QUARANTINE`)** | `MEDCARE-EXP-2501`, `MEDCARE-EXP-2508`, `MEDCARE-QUAR-AZI-26`, `MEDCARE-EXP-OMP-25`, `MEDCARE-QUAR-CEFT-26`, `MEDCARE-QUAR-NVMX-26`, `MEDCARE-QUAR-VITC-26` | `MEDCARE-EXP-2508`, `MEDCARE-QUAR-AZI-26`, `MEDCARE-EXP-OMP-25`, `MEDCARE-EXP-CUR-25`, `MEDCARE-EXP-FUC-25` | `MEDCARE-QUAR-AZI-26`, `MEDCARE-EXP-OMP-25`, `MEDCARE-QUAR-CEFT-26`, `MEDCARE-QUAR-NVMX-26`, `MEDCARE-QUAR-VITC-26` |

#### E. Standalone Reversible Adjustments (Un-Reversed) & Audit Reversal Pair
| Branch | Transaction No | `inventory_txn_id` | Type | Status | QA Usage |
| --- | --- | --- | --- | --- | --- |
| `MED-DT` | `ADJ-REV-READY-DT-0001` | `909390ce-6540-7142-a187-709b9c6577f1` | `ADJUSTMENT_IN` | Un-reversed (`POSTED`) | Test `REVERSAL` in UI at Downtown |
| `MED-MD` | `ADJ-REV-READY-MD-0001` | `8e465fb4-b49f-8f45-8ad9-95e76dc9acb4` | `ADJUSTMENT_IN` | Un-reversed (`POSTED`) | Test `REVERSAL` in UI at Maadi |
| `MED-NC` | `ADJ-REV-READY-NC-0001` | `738eec14-3f75-344d-9ef8-8ce6cc6086d0` | `ADJUSTMENT_OUT` | Un-reversed (`POSTED`) | Test `REVERSAL` in UI at Nasr City |
| `MED-DT` | `ADJ-ORIG-DT-0002` | `389e5dc9-9c42-f84d-819a-376820382a65` | `ADJUSTMENT_IN` | Already reversed | Paired with `REV-MED-DT-0001` (`fe47149e-8f63-9845-b4ae-6669ec14dca4`) for reversal history & duplicate-reversal `422/409` guard |

### Al-Nour (`ALNOUR`) & GreenLeaf (`GREENLEAF`) — Isolation Verification SKUs

| Tenant | SKU | EAN-13 Barcode | Product Name | Product ID | Lot Tracked |
| --- | --- | --- | --- | --- | --- |
| `ALNOUR` | `AN-ZIT-500` | `6222002000015` | Zithromax 500mg Tablets | `f2a1a641-4687-c946-abe8-6cb5d0008eed` | `true` *(Healthy + Near-Expiry + Expired)* |
| `ALNOUR` | `AN-CRS-010` | `6222002000022` | Crestor 10mg Tablets | `fea26bc6-51ce-a54e-a344-33cf34291234` | `true` *(Low Stock at Heliopolis)* |
| `ALNOUR` | `AN-NOV-100` | `6222002000169` | NovoRapid FlexPen 100 U/mL | `8afaa74d-3594-cf4f-a1f7-9157039fda9d` | `true` *(Cold Chain)* |
| `ALNOUR` | `AN-BRN-IRT` | `6222002000152` | Braun ThermoScan 7 Ear Thermometer | `653f6a61-1b84-1340-a635-82cade1d1479` | `false` (`NON-LOT`) |
| `GREENLEAF` | `GL-CEN-030` | `6223003000011` | Centrum Adults Multivitamin Tablets | `4ac20b46-a752-7441-8f40-173d84dee810` | `true` *(Healthy + Near-Expiry)* |
| `GREENLEAF` | `GL-RDX-100` | `6223003000028` | Redoxon Vitamin C 1000mg Effervescent | `dadc54e2-6351-7645-9af2-ed0070d45194` | `true` *(Low Stock at Dokki)* |
| `GREENLEAF` | `GL-HAN-020` | `6223003000073` | Hansaplast Elastic Fabric Plasters | `a068db0b-823e-934d-b1dc-df3ebaf74172` | `false` (`NON-LOT`) |

### Sample Batch Numbers Ready for Inventory Queries & Adjustments

| Tenant | SKU | Batch Number | Quality Status | Expiry Category |
| --- | --- | --- | --- | --- |
| `MEDCARE` | `MED-AUG-1000` | `MEDCARE-LOT-2601` | `AVAILABLE` | Healthy (long-dated 2027) |
| `MEDCARE` | `MED-AUG-1000` | `MEDCARE-NEAR-2601` | `AVAILABLE` | Near-Expiry (~35 days from seed date) |
| `MEDCARE` | `MED-AUG-1000` | `MEDCARE-EXP-2501` | `EXPIRED` | Expired (stored strictly in `MAIN-QUARANTINE`) |
| `MEDCARE` | `MED-PAN-500X` | `MEDCARE-NEAR-2602` | `AVAILABLE` | Near-Expiry (~42 days from seed date) |
| `MEDCARE` | `MED-LAN-100P` | `MEDCARE-NEAR-2606` | `AVAILABLE` | Near-Expiry (~70 days from seed date, Cold Chain) |
| `MEDCARE` | `MED-CAT-050` | `MEDCARE-EXP-2508` | `EXPIRED` | Expired (stored strictly in `MAIN-QUARANTINE`) |
| `MEDCARE` | `MED-OMR-M3BP` | `NON-LOT` | `AVAILABLE` | Non-Lot (`expires_on: null`) |
| `ALNOUR` | `AN-ZIT-500` | `ALNOUR-NEAR-2601` | `AVAILABLE` | Near-Expiry (~35 days from seed date) |
| `ALNOUR` | `AN-ZIT-500` | `ALNOUR-EXP-2501` | `EXPIRED` | Expired (stored strictly in `MAIN-QUARANTINE`) |

### Copy-Paste Sample Stock Adjustment Payload (`POST /api/v1/inventory/adjustments`)
*(Requires `ERP_RUNTIME_MODE=BranchLocal`, `ENROLLED_BRANCH_ID=11111111-2222-4111-8111-000000000001`, Bearer token from `admin@medcare.test` or `sarah.pharm@medcare.test`, and header `Idempotency-Key: qa-adj-001`. The optional `idempotency_key` JSON body field may be omitted when the `Idempotency-Key` header is sent. Returns **`201 Created`** with base-UOM normalized ledger lines: `product_uom_id` = `TAB` base UOM, `entered_qty: 28`, `conversion_snapshot: 1`, `quantity_delta_base: 28`, `unit_cost_base: 7.2`.)*

```json
{
  "branch_id": "11111111-2222-4111-8111-000000000001",
  "transaction_type": "ADJUSTMENT_IN",
  "reason_code": "MANUAL_RESTOCK_TEST",
  "note": "Frontend QA stock adjustment test (2 Boxes = 28 Tablets)",
  "lines": [
    {
      "product_id": "6dbdb1a7-c723-da4c-8e0e-b067c18bc710",
      "location_id": "694cb9a9-c19d-3c46-be41-a7fc76fcdc9f",
      "product_uom_id": "db06a376-50a7-224c-b9c5-4f342c45debb",
      "batch_number": "MEDCARE-LOT-2601",
      "expires_on": "2027-01-28",
      "entered_qty": 2,
      "unit_cost_entered": 100.80
    }
  ]
}
```

### Copy-Paste Sample Reversal Payload (`POST /api/v1/inventory/adjustments`)
*(Requires `ERP_RUNTIME_MODE=BranchLocal` and header `Idempotency-Key: qa-rev-001`. Note that `REVERSAL` omits both `lines` and `reason_code`.)*

```json
{
  "branch_id": "11111111-2222-4111-8111-000000000001",
  "transaction_type": "REVERSAL",
  "reverses_inventory_txn_id": "<posted_inventory_txn_id>"
}
```

---

## 4. Recommended Frontend QA Test Checklist

1. **Org Admin Login, `/auth/me`, Change Password, 5-Min Lockout & Dashboard Overview**
   - Log in via `POST /api/v1/auth/login` as `admin@medcare.test` (`organization_code: "MEDCARE"`, password `MedCare@2026!`) and confirm `LoginResponse` emits `token_type: "Bearer"`, `issuer`, `audience`, `key_id` (matching `/.well-known/jwks.json`), and `user.runtime_mode` (`"Cloud"` or `"BranchLocal"`).
   - Verify `GET /api/v1/auth/me` returns a flat `CurrentUserDto` with real `username: "admin@medcare.test"`, `role: "Admin"`, `branch_scope: "ALL"` (in `Cloud` mode; `"ASSIGNED"` in `BranchLocal` mode), `branch_ids`, `runtime_mode`, and closed Blueprint §8.5 `scopes` (`["user:admin", "inventory:read", "inventory:write", "sales:read", "sales:write", "return:read", "return:write", "sync:retry"]` on `Cloud` `ALL`; omits `sync:retry` on `BranchLocal`/`ASSIGNED`).
   - Verify **5-minute lockout** (`5` consecutive wrong passwords -> `403 FORBIDDEN` with `Retry-After` header and `error.details[]`: `lockout_end`, `retry_after_seconds`) and **self-service password change** (`POST /api/v1/auth/change-password`, `Cloud`-only, `Idempotency-Key` header/body, rotates `security_stamp`).
   - Verify `GET /api/v1/dashboard/overview` returns live sales, draft, pending refund, low/out-of-stock, and expiry KPIs; `GET /api/v1/sales-invoices/summary` returns financial aggregates; `GET /api/v1/branches` lists all 3 MedCare branches; `GET /api/v1/product-categories` shows the 25-node (4-level) category hierarchy; and `GET /api/v1/products?page_size=25` returns 89 active products across 4 pages (91 with `include_inactive=true`).
   - Verify `GET /api/v1/inventory/transactions?branch_id=11111111-2222-4111-8111-000000000001` shows `OPENING_BALANCE`, `ADJUSTMENT_IN`, `ADJUSTMENT_OUT`, and `REVERSAL` transactions.

2. **Role, Branch-Scope (`403`), Runtime Mode (`404`) & Deactivated Account Enforcement**
   - Attempt login as `inactive.staff@medcare.test` (`MedCare@2026!`) -> confirm `403 FORBIDDEN` (`ApiErrorEnvelopeDto`, `error.code: "FORBIDDEN"`).
   - Log in as `cashier.downtown@medcare.test` (`Cashier`, `ASSIGNED` to Downtown):
     - Confirm `GET /api/v1/branches/11111111-2222-4111-8111-000000000002` (Maadi) returns `403 FORBIDDEN_BRANCH`.
     - Confirm `GET /api/v1/employees`, `GET /api/v1/inventory/transactions?branch_id=11111111-2222-4111-8111-000000000001`, `GET /api/v1/canonical/inventory?branch_id=11111111-2222-4111-8111-000000000001` (on `Cloud`), and `POST /api/v1/products` (on `Cloud`) return **`403 FORBIDDEN`** with standard `ApiErrorEnvelopeDto`.
     - Confirm `POST /api/v1/inventory/adjustments` returns **`404 NOT_FOUND`** when the backend runs in **`Cloud`** mode (runtime-mode guard), and **`403 FORBIDDEN`** when the backend runs in **`BranchLocal`** mode (role guard).
     - Confirm read access to Downtown branches (`GET /api/v1/branches`), paginated stock balances (`GET /api/v1/inventory/balances?branch_id=11111111-2222-4111-8111-000000000001&page=1&page_size=25`), and product summary (`GET /api/v1/inventory/summary?branch_id=11111111-2222-4111-8111-000000000001&product_id=6dbdb1a7-c723-da4c-8e0e-b067c18bc710`) succeeds (`200 OK`).
   - Log in as `sarah.pharm@medcare.test` (`Pharmacist`): confirm `user.scopes` includes `"inventory:write"`, `"sales:read"`, and **`"sales:write"`** (full POS sales superset of `Cashier`), confirm `GET /api/v1/employees` returns **`403 FORBIDDEN`** (`AdminOnly`), and confirm `GET /api/v1/branches`, `GET /api/v1/inventory/transactions?branch_id=11111111-2222-4111-8111-000000000001`, and `GET /api/v1/canonical/inventory?branch_id=11111111-2222-4111-8111-000000000001` (on `Cloud`) succeed (`200 OK`).

3. **Header-Only `Idempotency-Key`, Partial `PATCH` & `REVERSAL` Semantics**
   - Send `POST /api/v1/product-categories` on `Cloud` with header `Idempotency-Key: qa-cat-1` and **no** `idempotency_key` in the JSON body -> confirm **`201 Created`** + `Location` header. Re-send with the same key and different payload -> confirm **`409 IDEMPOTENCY_MISMATCH`**. Omit both header and body -> confirm **`400 MALFORMED_REQUEST`**.
   - Send minimal partial `PATCH` payloads (e.g., `{ "is_active": false }` with `Idempotency-Key` header) on `/api/v1/branches/{id}`, `/api/v1/users/{id}`, `/api/v1/employees/{id}`, and `/api/v1/product-categories/{id}` -> confirm `200 OK` and omitted fields (`address`, `branch_ids`, `parent_category_id`, `description`) are preserved.
   - In `BranchLocal` mode, submit the `REVERSAL` payload above (omitting `lines` and `reason_code`) -> confirm **`201 Created`** with negated ledger lines.

4. **Multi-UOM, `include_inactive` & Barcode Lookup**
   - Search `GET /api/v1/products?search=6221001000019` -> returns `Augmentin 1g Film-Coated Tablets` with 3 sellable UOMs (`TAB=1`, `STRIP=7`, `BOX=14`).
   - Search `GET /api/v1/products?search=6221001000248` -> returns `Omron M3 Comfort Blood Pressure Monitor` with `lot_tracking_required: false` (`NON-LOT` batch).
   - Call `GET /api/v1/products/6dbdb1a7-c723-da4c-8e0e-b067c18bc710/uoms` -> confirm only **active** UOMs return by default (`include_inactive=false`), and pass `?include_inactive=true` to include deactivated UOMs.

5. **Near-Expiry, Expired/Quarantine, Product Summary, Low-Stock & Out-of-Stock Filtering**
   - Query `GET /api/v1/inventory/batches?expiring_before=2027-02-15` (plus optional `&search=MEDCARE-NEAR`) -> confirm near-expiry (`MEDCARE-NEAR-*`) and expired (`MEDCARE-EXP-*`) batches with `expires_on <= 2027-02-15` (inclusive) appear.
   - Query `GET /api/v1/inventory/batches?status=EXPIRED` -> confirm `MEDCARE-EXP-2501` (Augmentin) and `MEDCARE-EXP-2508` (Cataflam) appear and are stocked only inside `MAIN-QUARANTINE`.
   - Query `GET /api/v1/inventory/balances?branch_id=11111111-2222-4111-8111-000000000001&stock_status=LOW_STOCK` (or `OUT_OF_STOCK`, `NEAR_EXPIRY`, `EXPIRED`, `IN_STOCK`, plus `&search=...`) to verify server-side filtering before pagination (`PagedResult<StockBalanceDto>` with `row_version` on each item):
     - **Low-Stock:** `MED-LAN-100P` (Downtown), `MED-AUG-1000` (Maadi), `MED-CLX-040S` (Nasr City).
     - **Out-of-Stock:** `MED-VEN-100I` at Maadi (`0` on-hand), `MED-PLV-075` at Nasr City (no stock row + active reorder rule).
   - Query `GET /api/v1/inventory/summary?branch_id=11111111-2222-4111-8111-000000000001&product_id=6dbdb1a7-c723-da4c-8e0e-b067c18bc710` -> confirm `total_on_hand_qty_base`, `total_available_qty_base`, `weighted_average_unit_cost_base`, and `locations_and_lots[]`.

6. **Cross-Tenant PostgreSQL RLS Isolation Check (`MEDCARE` vs. `ALNOUR`)**
   - Log in as `admin@alnour.test` (`organization_code: "ALNOUR"` / `AlNour@2026!`).
   - Confirm `GET /api/v1/products` returns **only** the 16 `AN-*` products and **never** any `MED-*` or `GL-*` products.
   - Attempt to fetch a MedCare product directly (`GET /api/v1/products/6dbdb1a7-c723-da4c-8e0e-b067c18bc710`) or MedCare branch (`GET /api/v1/branches/11111111-2222-4111-8111-000000000001`) using Al-Nour's token -> confirm `404 NOT_FOUND` (PostgreSQL `FORCE ROW LEVEL SECURITY` completely hides cross-tenant rows).

---

## Stage 2 — POS Sales, Invoices, Cash Payments, Returns & Sync Test Data

> **Independent Stage 2 Upgrade Seeding:** `DevDatabaseSeeder` checks `MEDCARE` for Stage 1 and `POS-MED-DT-0001` for Stage 2 independently. Developers upgrading an existing Stage 1 local `erp_db` automatically receive all Stage 2 sales, returns, FEFO stock deductions, `SYNC_BRANCH_CURSOR` initializations, and `AUDIT_LOG` entries on next `Development` boot without duplicating Stage 1 data.
>
> **Strict `snake_case`, Native Decimals & String-Only Enums:** All Stage 2 JSON payloads and query parameters (`branch_id`, `status`, `from_date`, `to_date`, `invoice_no`, `payment_status`, `invoice_id`, `page`, `page_size`) strictly use `snake_case`, native JSON numbers for decimals (`numeric(18,2)` / `numeric(18,4)`), and exact string enum values (`DRAFT`, `COMPLETED`, `CANCELLED`, `ISSUED`, `PAID`, `PARTIALLY_REFUNDED`, `REFUNDED`, `CASH`, `POSTED`, `RESTOCK`, `QUARANTINE`, `SCRAP`).

### 1. Deterministic Stage 2 Seed Records

#### Tenant 1 — MedCare Wellness Pharmacies (`MEDCARE` — All 3 Branches: `MED-DT`, `MED-MD`, `MED-NC`)

##### 1A. Sales Orders (`COMPLETED`, `DRAFT`, `CANCELLED` — 18 Total)
| Branch | Order No | `sales_order_id` | Status | Total / Est. (EGP) | Key Scenario |
| --- | --- | --- | --- | --- | --- |
| `MED-DT` | `POS-MED-DT-0001` | `1a71b7ce-9e2f-6b49-8b9b-5241d711ffed` | `COMPLETED` | `545.04` | `MED-AUG-1000` (`BOX`, 2) + `MED-BEP-030G` (`TUBE`, 2, 14% VAT); Cashier `MED-EMP-008` |
| `MED-DT` | `POS-MED-DT-0002` | `e6e378f1-9aee-224e-a568-d5801e63b5a6` | `COMPLETED` | `3357.60` | `MED-PAN-500X` (`STRIP`, 3) + `MED-OMR-M3BP` (`NON-LOT`, 1, 14% VAT) |
| `MED-DT` | **`POS-MED-DT-0003`** | **`ea712d63-e95b-8c4a-b010-51dca7561e83`** | **`DRAFT`** | **`537.40`** | Open draft: `MED-ZYR-010` (`BOX`, 1) + `MED-ACC-STRP` (`BOX`, 1) |
| `MED-DT` | `POS-MED-DT-0004` | `78c92aa8-a9e3-774b-80ae-da2bc2366761` | `COMPLETED` | `330.00` | Issued **20 days ago** (`>14d` expired return window test) |
| `MED-DT` | `POS-MED-DT-0005` | `f4d39b08-2910-8942-a664-ddaf64c0ad60` | `COMPLETED` | `456.00` | Fully refunded (`REFUNDED` invoice) via `RET-MED-DT-0002` |
| `MED-DT` | `POS-MED-DT-0006` | `aa55ebd8-4f01-cd40-87d2-8283cdaa96ed` | `COMPLETED` | `2182.60` | Cold-chain `MED-NVMX-100` (`PEN`, 2) + `NON-LOT` `MED-PULSE-OX` (`UNIT`, 1) |
| `MED-DT` | **`POS-MED-DT-0007`** | **`978216c5-99d4-2645-9944-671fd65187aa`** | **`DRAFT`** | **`183.00`** | Open draft (FEFO flagships): `MED-CON-005` (`BOX`, 1) + `MED-PAR-500` (`BOX`, 2) |
| `MED-DT` | `POS-MED-DT-0008` | `797ab7b4-acc9-9440-9a02-cde7162b29be` | `CANCELLED` | `130.00` | Cancelled draft (`MED-TAV-500`, `BOX`, 1) |
| `MED-MD` | `POS-MED-MD-0001` | `5e7250ce-2597-8543-a6c5-eeddd37876a5` | `COMPLETED` | `244.00` | Partial `SCRAP` return (`RET-MED-MD-0001`); Cashier `MED-EMP-009` |
| `MED-MD` | `POS-MED-MD-0002` | `8e682234-b98e-0242-b2ec-73898163e6a8` | `COMPLETED` | `850.90` | `MED-JARD-025` (`STRIP`, 2) + `NON-LOT` `MED-THERM-DIG` (`UNIT`, 1, 14% VAT) |
| `MED-MD` | `POS-MED-MD-0003` | `9c1f2f67-58d4-de4c-8d17-5a6687a7a052` | `COMPLETED` | `481.40` | `MED-IBU-400` (`BOX`, 2) + `MED-VITC-1000` (`TUBE`, 2, 14% VAT) |
| `MED-MD` | **`POS-MED-MD-0004`** | **`be5eb31d-c998-764d-b735-665db33005e6`** | **`DRAFT`** | **`334.00`** | Open draft at Maadi: `MED-LIP-020` (`BOX`, 1) + `MED-OMEP-020` (`BOX`, 1) |
| `MED-MD` | `POS-MED-MD-0005` | `884e5b6d-b646-fb4c-aa63-56b26887f75d` | `CANCELLED` | `290.00` | Cancelled draft (`MED-KLC-500`, `BOX`, 1) |
| `MED-NC` | `POS-MED-NC-0001` | `ab9ef72e-5f04-5f4b-8aca-32c1e28bd35b` | `COMPLETED` | `1440.00` | Mixed `RESTOCK`+`QUARANTINE` return (`RET-MED-NC-0001`); Cashier `MED-EMP-011` |
| `MED-NC` | `POS-MED-NC-0002` | `26deec7b-f979-2541-8f44-34f8b2b848a1` | `COMPLETED` | `1413.60` | Cold-chain `MED-TRES-100` (`PEN`, 2) + `MED-CRV-454G` (`JAR`, 1, 14% VAT) |
| `MED-NC` | `POS-MED-NC-0003` | `5401fe08-2284-5b4b-bc9f-54f89d58786a` | `COMPLETED` | `2734.60` | `MED-BRF-SYR` (`BTL`, 2 = `240 ML`) + `NON-LOT` `MED-NEB-OMR` (`UNIT`, 1, 14% VAT) |
| `MED-NC` | **`POS-MED-NC-0004`** | **`5b4b5468-9885-b448-8690-1e84a07019df`** | **`DRAFT`** | **`224.00`** | Open draft at Nasr City: `MED-GLU-1000` (`BOX`, 1) + `MED-CET-SYR` (`BTL`, 2) |
| `MED-NC` | `POS-MED-NC-0005` | `1d3aba34-1c6c-1145-bd99-d3dd89a79548` | `CANCELLED` | `440.00` | Cancelled draft (`MED-CRES-020`, `BOX`, 1) |

##### 1B. Issued Sales Invoices (11 Total — Returnable `0–5d`, Expired Window `20d`, `REFUNDED`, `PARTIALLY_REFUNDED`)
| Branch | Invoice No | `invoice_id` | Payment Status | Grand / Refunded (EGP) | Invoice Lines (`invoice_line_id: qty_base: line_total`) & QA Purpose |
| --- | --- | --- | --- | --- | --- |
| `MED-DT` | `INV-MED-DT-0001` | `97186b11-459a-344c-be95-190fe90b4e6a` | `PARTIALLY_REFUNDED` | `545.04` / `138.00` | `99fe5fe1-85b5-964a-908d-43ece94d6aad` (`28`: `276.00`, `14` remaining) · `5a846906-abca-b142-a3fb-9b3198e93d25` (`2`: `269.04`) — Returnable |
| `MED-DT` | `INV-MED-DT-0002` | `aec0df98-63ea-4b4a-9e78-e901575406ee` | `PAID` | `3357.60` / `0.00` | `ce688ec7-9b06-6f46-a166-b4c2a07d27e9` (`24`: `63.00`) · `1f9de82b-8c4d-ad40-b3b3-75b79bce17af` (`1`: `3294.60`) — Returnable |
| `MED-DT` | **`INV-MED-DT-0003`** | **`34c4a2ab-ab1d-ac4e-a801-d626a2166e5d`** | `PAID` | `330.00` / `0.00` | `8584431c-a621-6445-9fac-e494895e4e01` (`28`: `252.00`) · `5b1c9613-568c-1444-8334-09da1465c40d` (`20`: `78.00`) — **20 days old (`422` 14-day return window test)** |
| `MED-DT` | **`INV-MED-DT-0004`** | **`6cbd671c-38d8-f943-b654-3b5d2cc8f449`** | **`REFUNDED`** | `456.00` / `456.00` | `9d0debee-3334-9d4f-884c-24a30d3a057d` (`20`: `456.00`) — **Fully refunded (`0` remaining validation test)** |
| `MED-DT` | `INV-MED-DT-0005` | `7bd80934-4c68-c249-909f-f85b9fa2f656` | `PAID` | `2182.60` / `0.00` | `99f66712-0fef-c343-8232-869078c6d866` (`2`: `370.00`) · `b8ad9703-1062-ed43-a92a-15727d01321b` (`1`: `1812.60`) — Returnable (Cold-Chain + Device) |
| `MED-MD` | `INV-MED-MD-0001` | `f1723f6b-2f03-e34b-9f05-c6e4e700c598` | `PARTIALLY_REFUNDED` | `244.00` / `48.00` | `fa714a02-3908-1747-a461-5c23fd8ecb8e` (`72`: `144.00`, `48` remaining) · `692e9b28-1264-214f-bf76-6fe2b6dec060` (`2`: `100.00`) — Returnable |
| `MED-MD` | `INV-MED-MD-0002` | `c16447c0-7f12-cd43-b98d-e5f8df22c9b4` | `PAID` | `850.90` / `0.00` | `562b2923-04ea-0d46-b8d8-16e6a2cf6a92` (`20`: `640.00`) · `ffc69f47-311c-9c47-88d3-2fcb85f504fd` (`1`: `210.90`) — Returnable |
| `MED-MD` | `INV-MED-MD-0003` | `129cc00f-acfa-5741-b388-cf4a141d996f` | `PAID` | `481.40` / `0.00` | `2a8c32cf-2b6f-7e41-b291-b6d563ce11c4` (`60`: `128.00`) · `7e3555b0-00d5-e146-a3f0-693462064889` (`2`: `353.40`) — Returnable |
| `MED-NC` | `INV-MED-NC-0001` | `23af3164-0254-2647-9f72-6d173b36d123` | `PARTIALLY_REFUNDED` | `1440.00` / `720.00` | `22e79748-b980-4f48-b753-a1fa8056e87f` (`56`: `1340.00`, `28` remaining) · `7dfa39b4-86cf-714d-9527-ec8699a391e2` (`2`: `100.00`, `1` remaining) — Returnable |
| `MED-NC` | `INV-MED-NC-0002` | `77c840ea-f07f-734b-a732-717168760e10` | `PAID` | `1413.60` / `0.00` | `deab2ed5-0568-f14a-a16a-9461c19d48fc` (`2`: `570.00`) · `1a8f5cdd-096d-0e47-8911-2010bc9872bf` (`1`: `843.60`) — Returnable |
| `MED-NC` | `INV-MED-NC-0003` | `4f4000e2-b963-ed45-b30c-e694382863b2` | `PAID` | `2734.60` / `0.00` | `4a0b9e5b-214b-2e43-92ac-aaeb3cd4e745` (`240`: `124.00`) · `e16d3b5c-0cab-794c-9c91-abbbf88630c0` (`1`: `2610.60`) — Returnable |

##### 1C. Posted Sales Returns (4 Total — `RESTOCK`, `QUARANTINE`, `SCRAP`) & Matching Approver Pairs
| Branch | Return No | `return_id` | Target Invoice | Refund (EGP) | Disposition & Ledger Txns | Receiver -> Approver (`employee_id`) |
| --- | --- | --- | --- | --- | --- | --- |
| `MED-DT` | `RET-MED-DT-0001` | `02c1b35c-e8df-f44c-8156-76b8f1754824` | `INV-MED-DT-0001` | `138.00` | `RESTOCK` (`14` base `MED-AUG-1000`); `RIN-MED-DT-0001` (`bddbf05e-4fd4-8d49-ab3a-2e84e2cc0db8`) | `MED-EMP-008` (`33dc8301...`) -> `MED-EMP-005` (`7a30b62d...`) |
| `MED-DT` | `RET-MED-DT-0002` | `49199d28-d115-5746-a7be-5226791696d5` | `INV-MED-DT-0004` | `456.00` | `QUARANTINE` (`20` base `MED-ZIN-500`); `RIN-MED-DT-0002` (`6a09948d-892b-0443-9ace-216920b5f1b8`) | `MED-EMP-008` (`33dc8301...`) -> `MED-EMP-012` (`682de949...`) |
| `MED-MD` | `RET-MED-MD-0001` | `0f1a9a80-c49b-da43-8a64-be1832ea2e12` | `INV-MED-MD-0001` | `48.00` | **`SCRAP`** (`24` base `MED-PAR-500` -> `MAIN-SCRAP` net `0`); `RIN-MED-MD-0001` (`c09c7f19...`) + `SCR-MED-MD-0001` (`d56ccb07...`) | `MED-EMP-009` (`ad1e19cd...`) -> `MED-EMP-006` (`ca3772ba...`) |
| `MED-NC` | `RET-MED-NC-0001` | `1ef56fc2-6a2d-6148-9e3c-2e812904ed90` | `INV-MED-NC-0001` | `720.00` | **Mixed `RESTOCK` + `QUARANTINE`** (`28` `MED-FORX-010` + `1` `MED-FUC-015G`); `RIN-MED-NC-0001` (`0e528d30...`) | `MED-EMP-011` (`d1ce7f75...`) -> `MED-EMP-007` (`b598cdb0...`) |

*(Return Approver Pairs for Manual QA: Downtown `MED-EMP-008` -> `7a30b62d-7835-b247-89e7-afcd415f84d7` [Sarah] or `682de949-13ea-8441-a378-14073bcc7569` [Yasmine]; Maadi `MED-EMP-009` -> `ca3772ba-11fb-b044-a360-9fcb4ab4162f` [Omar] or `682de949-13ea-8441-a378-14073bcc7569` [Yasmine]; Nasr City `MED-EMP-011` -> `b598cdb0-f0e9-914d-afc9-c220a61a3684` [Lina]. Passing `682de949-13ea-8441-a378-14073bcc7569` at Nasr City returns `403 FORBIDDEN` because Yasmine is only assigned to `MED-DT` + `MED-MD`.)*

#### Tenant 2 — Al-Nour Clinical Pharmacy Group (`ALNOUR`, Branch `AN-HEL` `22222222-2222-4222-8222-000000000001`)

| Document Type | Document No | Deterministic ID | Status / Payment | Totals (EGP) | Key Details & Actor |
| --- | --- | --- | --- | --- | --- |
| Sales Order | `POS-AN-HEL-0001` | `b977338b-5617-a84f-80bb-2fb5c0c14a49` | `COMPLETED` (`POS`) | `210.00` | `AN-ZIT-500` (`BOX`, 2 = `6` base, 0% tax); `Dr. Mahmoud El-Shazly` (`AN-EMP-001`, `d4ee808f-26c0-2d4d-acbc-cb086816d676`) |
| Sales Invoice | `INV-AN-HEL-0001` | `2eec1009-c99d-d64c-9ab1-21b966374b91` | `ISSUED` · `PARTIALLY_REFUNDED` | `subtotal: 210.00`, `tax_total: 0.00`, `grand_total: 210.00`, `paid_amount: 210.00`, `refunded_amount: 105.00` | Line 1 (`AN-ZIT-500`): `a2d46a41-568f-8841-bb55-5c41a06e4c9c` |
| Cash Payment | — | `047da3fd-c99b-1745-b104-7b85e4ddfae0` | `CASH` | `amount_due: 210.00`, `cash_tendered_amount: 250.00`, `change_amount: 40.00` | Linked to `INV-AN-HEL-0001`; `SALE_ISSUE` txn `SAL-AN-HEL-0001` (`b5488f6e-0f23-d943-b177-1f61ea054254`, FEFO batch `ALNOUR-NEAR-2601`) |
| Sales Return | `RET-AN-HEL-0001` | `ad40cb6b-5ba0-4449-b08b-ce35e2e1654d` | `POSTED` · `REFUNDED` | `refund_amount: 105.00` | Partial return of `3` base units (`1 BOX`) of `AN-ZIT-500` (`85963e6f-dd0a-3c46-a198-02c21e5dc986`), `QUARANTINE` -> `MAIN-QUARANTINE`, `DAMAGED_PACKAGING`; received by `Dr. Salma Mostafa` (`AN-EMP-002`, `4fc34044-556a-634e-b1a6-574fc6844f00`), approved by `AN-EMP-001`; `CASH` refund `6a0388ed-ca90-ee4c-ad36-52e694599147`; `SALES_RETURN_IN` txn `RIN-AN-HEL-0001` (`ef42ff30-7bc6-cf4c-9f11-faf992a36978`) |
| Sales Order | `POS-AN-HEL-0002` | `c1041267-744b-154e-9bd3-2f87723706c7` | `COMPLETED` (`POS`) | `3749.00` | `AN-BRN-IRT` (`NON-LOT`, `UNIT`, 1, 14% VAT) + `AN-FLG-500` (`STRIP`, 2 = `20` base, 0% tax); `AN-EMP-001` |
| Sales Invoice | `INV-AN-HEL-0002` | `7ef437b1-860d-b146-a1c9-0777972241f2` | `ISSUED` · `PAID` | `subtotal: 3294.00`, `tax_total: 455.00`, `grand_total: 3749.00`, `paid_amount: 3749.00`, `refunded_amount: 0.00` | — |
| Cash Payment | — | `9a142b06-67b4-714f-b097-16b664c56cd4` | `CASH` | `amount_due: 3749.00`, `cash_tendered_amount: 3800.00`, `change_amount: 51.00` | Linked to `INV-AN-HEL-0002`; `SALE_ISSUE` txn `SAL-AN-HEL-0002` (`d536ff0b-9ff0-6549-ae7b-efceb9f41bee`) |

*(Note: All 6 seeded branches across `MEDCARE` [3], `ALNOUR` [2], and `GREENLEAF` [1] also have an initial `SYNC_BRANCH_CURSOR` initialized at `last_issued_sequence: 0`, `last_applied_sequence: 0`, `last_applied_cloud_cursor: ""`.)*

---

### 2. Stage 2 Runtime Mode (`BranchLocal` vs `Cloud`), RBAC & Idempotency Rules

- **POS & Return Write Endpoints (`BranchLocal`-only):**
  - `POST /api/v1/sales-orders` -> **`201 Created`** + `Location: /api/v1/sales-orders/{sales_order_id}` (`Cashier`, `Pharmacist`, or `Admin`)
  - `PUT /api/v1/sales-orders/{id}/lines` -> **`200 OK`** (`Cashier`, `Pharmacist`, or `Admin`)
  - `POST /api/v1/sales-orders/{id}/cancel` -> **`200 OK`** (`Cashier`, `Pharmacist`, or `Admin`)
  - `POST /api/v1/sales-orders/{id}/complete` -> **`200 OK`** (`Cashier`, `Pharmacist`, or `Admin`)
  - `POST /api/v1/sales-returns` -> **`201 Created`** + `Location: /api/v1/sales-returns/{return_id}` (`Cashier`, `Pharmacist`, or `Admin`; supports both `quantity_base` and `entered_uom_id` + `entered_qty`)
  - `POST /api/v1/sales-returns/{id}/refund` -> **`200 OK`** (`Cashier`, `Pharmacist`, or `Admin`; settles deferred cash refund on `NOT_REFUNDED` returns)
  - Calling any of these write endpoints when the API is running in **`Cloud`** mode returns **`404 NOT_FOUND`** (`ApiErrorEnvelopeDto`).
  - Calling `POST /api/v1/sales-orders` (or `/lines`, `/cancel`, `/complete`) as `Pharmacist` (`sarah.pharm@medcare.test`) in `BranchLocal` mode succeeds (`201`/`200`) for assigned branches (`403 FORBIDDEN_BRANCH` outside assigned branches).
  - Accessing or mutating a branch outside the caller's `branch_ids` or `ENROLLED_BRANCH_ID` returns **`403 FORBIDDEN_BRANCH`**.
- **Sales Read Endpoints (Available on Both `Cloud` & `BranchLocal` for `Admin`, `Pharmacist`, `Cashier`):**
  - `GET /api/v1/sales-orders?branch_id={branch_id}&status={DRAFT|COMPLETED|CANCELLED}&from_date={iso}&to_date={iso}&page=1&page_size=25`
  - `GET /api/v1/sales-orders/{id}`
  - `GET /api/v1/sales-invoices?branch_id={branch_id}&invoice_no={prefix}&payment_status={PAID|PARTIALLY_REFUNDED|REFUNDED}&from_date={iso}&to_date={iso}&page=1&page_size=25`
  - `GET /api/v1/sales-invoices/{id}`
  - `GET /api/v1/sales-returns?branch_id={branch_id}&invoice_id={invoice_id}&from_date={iso}&to_date={iso}&page=1&page_size=25`
  - `GET /api/v1/sales-returns/eligible-approvers?branch_id={branch_id}`
  - `GET /api/v1/sales-returns/{id}`
  - **Pagination Bounds:** Defaults are `page = 1, page_size = 25`; valid `page_size` range is `1..200` (`page < 1` or `page_size < 1` or `page_size > 200` returns **`422 VALIDATION_ERROR`**).
- **`Idempotency-Key` Rules (Header or Optional Body):**
  - Every `POST`/`PUT` sales mutation accepts `Idempotency-Key` via HTTP header **or** optional trailing `idempotency_key` JSON body field (header takes precedence).
  - Omitting `Idempotency-Key` in **both** the header and JSON body returns **`400 MALFORMED_REQUEST`** (`ApiErrorEnvelopeDto`).
  - Replaying the same `Idempotency-Key` with the exact same payload returns the stored response cleanly without duplicate mutations; reusing the same key with a different payload returns **`409 IDEMPOTENCY_MISMATCH`**.

---

### 3. Step-by-Step POS Checkout & Sales Return QA Flows (`BranchLocal`)

> **Prerequisite:** Start the backend in `BranchLocal` mode bound to MedCare Downtown (`11111111-2222-4111-8111-000000000001`), and log in via `POST /api/v1/auth/login` as `cashier.downtown@medcare.test` (`MedCare@2026!`).

#### Flow A — Complete the Pre-Seeded Open `DRAFT` Order (`POS-MED-DT-0003`)
1. Inspect the seeded draft: `GET /api/v1/sales-orders/ea712d63-e95b-8c4a-b010-51dca7561e83` (`order_status: "DRAFT"`, `estimated_grand_total: 537.40`).
2. Complete checkout via `POST /api/v1/sales-orders/ea712d63-e95b-8c4a-b010-51dca7561e83/complete` with header `Idempotency-Key: qa-complete-draft-0003`:
```json
{
  "cash_tendered_amount": 600.00,
  "method": "CASH",
  "note": "Frontend QA checkout of seeded draft POS-MED-DT-0003"
}
```
3. Verify **`200 OK`** with `order_status: "COMPLETED"`, `invoice_status: "ISSUED"`, `payment_status: "PAID"`, `grand_total: 537.40`, `payment.change_amount: 62.60`, and a posted `SALE_ISSUE` `inventory_txn_id` deducting FEFO stock (`MEDCARE-NEAR-2625` for `MED-ACC-STRP`).

#### Flow B — Create a Brand-New Draft Order, Edit Lines & Complete Checkout
1. Create draft via `POST /api/v1/sales-orders` with header `Idempotency-Key: qa-create-order-001`:
```json
{
  "branch_id": "11111111-2222-4111-8111-000000000001",
  "lines": [
    {
      "product_id": "d6489918-abd1-5d4b-a5ce-675c9af63d3a",
      "product_uom_id": "35f2587c-2a63-f140-a7c6-22c9b7a5fe49",
      "entered_qty": 1
    }
  ]
}
```
   - Confirm **`201 Created`** + `Location: /api/v1/sales-orders/{sales_order_id}` header.
2. Replace lines via `PUT /api/v1/sales-orders/{sales_order_id}/lines` with header `Idempotency-Key: qa-replace-lines-001`:
```json
{
  "lines": [
    {
      "product_id": "d6489918-abd1-5d4b-a5ce-675c9af63d3a",
      "product_uom_id": "35f2587c-2a63-f140-a7c6-22c9b7a5fe49",
      "entered_qty": 1
    },
    {
      "product_id": "dc3d9bfb-3334-0941-aa88-2c90418ffd20",
      "product_uom_id": "3c7569f5-eca2-fd4d-8c61-a924c97bc460",
      "entered_qty": 1
    }
  ]
}
```
3. Complete with `POST /api/v1/sales-orders/{sales_order_id}/complete` (or test cancellation with `POST /api/v1/sales-orders/{sales_order_id}/cancel` and body `{ "reason": "Customer changed mind" }` + `Idempotency-Key` header).

#### Flow C — Sales Return & Distinct Approver Validation (14-Day Return Window)
- **Return Window:** Returns are permitted only within **14 calendar days** of `invoice.issued_at` in the organization's IANA timezone (`Africa/Cairo`). Recent MedCare invoices (`0–5` days old across all 3 branches) and Al-Nour invoices are immediately returnable, while **`INV-MED-DT-0003` (`34c4a2ab-ab1d-ac4e-a801-d626a2166e5d`)** is seeded **20 days ago** specifically to verify **`422 VALIDATION_ERROR`** (`"Sales return window of 14 days has expired."`), and **`INV-MED-DT-0004` (`6cbd671c-38d8-f943-b654-3b5d2cc8f449`)** is **`REFUNDED`** to verify zero-remaining-quantity validation.
- **Distinct Approver Pairs (Separation of Duties):**
  - `MEDCARE` (`MED-DT`): Cashier `cashier.downtown@medcare.test` (`employee_id: 33dc8301-099e-874c-a002-05b7cf3a8b0f`) submits with approver `Dr. Sarah Nabil` (`approved_by_employee_id: 7a30b62d-7835-b247-89e7-afcd415f84d7`). Passing the receiver's own `employee_id` returns **`422 VALIDATION_ERROR`** (`approved_by_employee_id`).
  - `ALNOUR` (`AN-HEL`): Pharmacist `pharmacist@alnour.test` (`employee_id: 4fc34044-556a-634e-b1a6-574fc6844f00`) submits with approver `Dr. Mahmoud El-Shazly` (`approved_by_employee_id: d4ee808f-26c0-2d4d-acbc-cb086816d676`).
- Post the remaining `1` `BOX` (`14` base units) of `MED-AUG-1000` on `INV-MED-DT-0001` via `POST /api/v1/sales-returns` with header `Idempotency-Key: qa-return-med-002` (using unit mode `entered_uom_id` + `entered_qty`, or `quantity_base: 14` in legacy mode; optionally set `"issue_cash_refund": false` to test deferred settlement via `POST /api/v1/sales-returns/{return_id}/refund` with `{ "refund_method": "CASH", "note": "Deferred cash payout" }`):
```json
{
  "invoice_id": "97186b11-459a-344c-be95-190fe90b4e6a",
  "reason_code": "CUSTOMER_EXCHANGE",
  "approved_by_employee_id": "7a30b62d-7835-b247-89e7-afcd415f84d7",
  "refund_method": "CASH",
  "issue_cash_refund": true,
  "lines": [
    {
      "invoice_line_id": "99fe5fe1-85b5-964a-908d-43ece94d6aad",
      "entered_uom_id": "db06a376-50a7-224c-b9c5-4f342c45debb",
      "entered_qty": 1,
      "disposition": "RESTOCK"
    }
  ]
}
```
  - Confirm **`201 Created`** + `Location: /api/v1/sales-returns/{return_id}`, `refund_amount: 138.00` (or `0.00` + `refund_status: "NOT_REFUNDED"` when `issue_cash_refund: false`, then `200 OK` on `POST /api/v1/sales-returns/{return_id}/refund`), and verify `GET /api/v1/sales-invoices/97186b11-459a-344c-be95-190fe90b4e6a` shows `refunded_amount: 276.00` (with `payment_status: "PARTIALLY_REFUNDED"` until Line 2 `MED-BEP-030G` is also returned, at which point `payment_status` becomes `"REFUNDED"`). Attempting to return more than `14` remaining base units on Line 1 returns **`422 VALIDATION_ERROR`**.
  - Fetch eligible approvers dynamically via `GET /api/v1/sales-returns/eligible-approvers?branch_id=11111111-2222-4111-8111-000000000001`.

---

### 4. Stage 2 Canonical Read Feeds & Offline Sync QA Notes (`Cloud`-Only)

- **Canonical Capabilities & Stage 2 Feeds:**
  - `GET /api/v1/canonical/capabilities` (`AllowAnonymous`, enabled on both `Cloud` and `BranchLocal`) emits `"stage": 3` and on `Cloud` lists `"supported_reads": ["products", "inventory", "sales", "orders", "returns", "suppliers", "purchase-orders"]` and `"supported_writes": ["configuration.products", "configuration.reorder-rules", "purchase-orders.drafts"]`.
  - `GET /api/v1/canonical/sales`, `GET /api/v1/canonical/orders`, `GET /api/v1/canonical/returns` (`Cloud`-only; **`404 NOT_FOUND`** on `BranchLocal`):
    - Accessible to `Admin`, `Pharmacist`, and `CanonicalReader` service tokens (`Cashier` receives **`403 FORBIDDEN`**).
    - Query params: `organization_id`, `branch_id`, `from_date`, `to_date`, `updated_since`, `cursor`, `limit` (`1..1000`, default `100`). Passing a mismatched `organization_id` returns **`403 FORBIDDEN`**.
- **Branch Enrollment & `/api/v1/sync/*` (`Cloud`-Only):**
  1. Redeem a seeded one-time enrollment token anonymously via `POST /api/v1/branch-enrollment`:
     ```json
     {
       "token": "medcare-downtown-enroll-dev-2026"
     }
     ```
     Response (`200 OK`) returns `runtime_credential` (used as the `X-Branch-Enrollment-Token` header on `/api/v1/sync/*`), `organization_id`, `branch_id`, `initial_sync_cursor`, and `credential_expiry`.
  2. Call `GET /api/v1/sync/bootstrap?branch_id=11111111-2222-4111-8111-000000000001`, `GET /api/v1/sync/changes?branch_id=11111111-2222-4111-8111-000000000001&limit=100`, or `POST /api/v1/sync/operations` with header `X-Branch-Enrollment-Token: <runtime_credential>`.
  3. **Conflict Retry (`SyncAdminOnly`):** `POST /api/v1/sync/operations/{operationId}/retry` with body `{ "reason": "Operator resolved conflict" }` requires an authenticated `Admin` principal whose token includes the `sync:retry` scope — issued exclusively to org-wide (`branch_scope: "ALL"`) Admins on **`Cloud`** mode (e.g., `admin@medcare.test` or `admin@alnour.test`). Branch-scoped Admins, `Pharmacist`, and `Cashier` receive **`403 FORBIDDEN`**.

---

## Stage 3 — Purchasing, Suppliers, Receiving, Supplier Payments & Vendor Returns Test Data

> **Independent Stage 3 Upgrade Seeding:** `DevDatabaseSeeder` checks Stage 3 purchasing sentinels (`PO-MED-DT-0001`, `VR-MED-DT-0001`, and `PO-AN-HEL-0001`) independently after Stage 1, Stage 2, and the `MEDCARE` rich expansion. Existing databases automatically receive all Stage 3 suppliers, catalog prices, purchase orders, receipts, supplier payments, and vendor returns on next `Development` boot without duplicating prior stages.
>
> **Low-Stock & Out-of-Stock Preservation:** All `PURCHASE_RECEIPT` records in Stage 3 target normal/high-stock SKUs, while **Low-Stock** (`MED-LAN-100P`, `MED-TRES-100`, `MED-AZI-500`, `MED-CEFT-1000`, `AN-CRS-010`) and **Out-of-Stock** (`MED-MONT-010`, `MED-VEN-100I`) SKUs are placed strictly on unreceived **`DRAFT` / `APPROVED` / `ORDERED`** purchase orders so Stage 1/2 stock-status QA scenarios remain intact until Frontend QA receives them.
>
> **Strict `snake_case`, Native Decimals & String-Only Enums:** All Stage 3 payloads and query parameters strictly use `snake_case` and exact string enums (`DRAFT`, `APPROVED`, `ORDERED`, `PARTIALLY_RECEIVED`, `RECEIVED`, `CLOSED`, `CANCELLED`, `UNPAID`, `PARTIALLY_PAID`, `PAID`, `USER`, `AI_ASSISTED`, `CASH`, `POSTED`).

### 1. Deterministic Stage 3 Seed Records

#### 1A. Seeded Suppliers (`MEDCARE`: 4 · `ALNOUR`: 2)
| Tenant | Supplier Code | `supplier_id` | Legal Name | Lead Time | Tax Reg No | Active | Catalog Highlights |
| --- | --- | --- | --- | --- | --- | --- | --- |
| `MEDCARE` | `SUP-MED-001` | `2df994a7-4d8a-364c-92e2-d95fe95ccacb` | Ibnsina Pharma Distribution S.A.E. | `2` d | `EG-TAX-301-884-101` | `true` | Preferred for `MED-AUG-1000`, `MED-CON-005`, `MED-LIP-020`, `MED-LAN-100P`, `MED-TRES-100`, `MED-NEX-040` |
| `MEDCARE` | `SUP-MED-002` | `b1397d1e-d2b7-924e-af74-b3f6c4ca555e` | Multipharma Egypt Wholesale | `3` d | `EG-TAX-302-771-202` | `true` | Preferred for `MED-PAR-500`, `MED-BEP-030G`; **Secondary** for `MED-AUG-1000`, `MED-CON-005` |
| `MEDCARE` | `SUP-MED-003` | `8d8094a2-ab88-474b-808d-8d6ddfd62aff` | United Company of Pharmacists (UCP) | `4` d | `EG-TAX-303-552-303` | `true` | Preferred for `MED-OMR-M3BP` (`NON-LOT`), `MED-CLX-040S`, `MED-CEFT-1000`; Secondary for `MED-PAR-500` |
| `MEDCARE` | `SUP-MED-004` | `e7ef994d-65ed-324d-bbd1-2063d14dd43b` | Delta Legacy Medical Imports | `7` d | `EG-TAX-304-990-404` | **`false`** | Inactive supplier & inactive catalog link (`MED-PLV-075`) for `422` validation QA |
| `ALNOUR` | `SUP-AN-001` | `2040c52f-7181-d04f-8f08-8c21e0f0ea77` | Cairo Clinical Pharma Supply | `2` d | `EG-TAX-401-112-501` | `true` | Preferred for `AN-ZIT-500`, `AN-CRS-010` |
| `ALNOUR` | `SUP-AN-002` | `265ecd56-f69d-824c-ae11-8ca911287c15` | Nile Valley Inactive Distributors | `5` d | `EG-TAX-402-223-502` | **`false`** | Inactive supplier & inactive catalog link (`AN-AMA-002`) |

#### 1B. Seeded Purchase Orders by Lifecycle Status (`MEDCARE`: 9 · `ALNOUR`: 2)
| Tenant | Branch | PO No | `purchase_order_id` | Status | `created_by_type` | `payment_status` (`paid` / `effective_payable` / `total`) | Key Scenario & Lines |
| --- | --- | --- | --- | --- | --- | --- | --- |
| `MEDCARE` | `MED-DT` | `PO-MED-DT-0001` | `1b1cf040-10d2-2e46-a52f-f5012ae2b206` | `DRAFT` | `USER` | `UNPAID` (`0` / `6100.00` / `6100.00`) | Editable draft (`SUP-MED-001`): `MED-LAN-100P` (`4 BOX`), `MED-TRES-100` (`3 BOX`), `additional_costs: 50.00` |
| `MEDCARE` | `MED-DT` | `PO-MED-DT-0002` | `cb555c2b-8f45-5b4f-8ba1-db884d0dee16` | `APPROVED` | `USER` | `UNPAID` (`0` / `1302.00` / `1302.00`) | Approved (`SUP-MED-002`), ready for `POST /order`: `MED-AZI-500` (`10 BOX`), `MED-PAR-500` (`15 BOX`) |
| `MEDCARE` | `MED-DT` | **`PO-MED-DT-0003`** | **`2fd2b952-9dd1-034b-a873-cb67c26cae71`** | **`ORDERED`** | `USER` | `UNPAID` (`0` / `5261.00` / `5261.00`) | **Ready for QA Receive (`BranchLocal`):** Line 1 `MED-LAN-100P` (`369ab5f7-089e-9142-8be7-81be27abd599`), Line 2 `MED-MONT-010` (`a8b5de35-1ada-b04f-b799-b7a3914df59d`), Line 3 `MED-AUG-1000` (`21577082-12b7-2049-844c-0e4b6603e7ee`) |
| `MEDCARE` | `MED-MD` | **`PO-MED-MD-0001`** | **`da12fba1-b488-fa46-870c-e25774f0b441`** | **`ORDERED`** | **`AI_ASSISTED`** | `UNPAID` (`0` / `3241.00` / `3241.00`) | **Ready for Maadi QA Receive:** `MED-CEFT-1000` (`6 BOX`) + `MED-VEN-100I` (`12 INH`) from `SUP-MED-003` |
| `MEDCARE` | `MED-DT` | `PO-MED-DT-0004` | `709df279-5ad9-f144-8fb5-ab052cdc753b` | `PARTIALLY_RECEIVED` | `USER` | `PARTIALLY_PAID` (`500.00` / `1986.00` / `1986.00`) | Overdue `expected_on`; partial receipt `PRC-MED-DT-0001` (`supplier_invoice_no: "INV-IBN-2026-4401"`); `MED-CON-005` (`180/300` base) & `MED-LIP-020` (`150/240` base) |
| `MEDCARE` | `MED-DT` | `PO-MED-DT-0005` | `241d5ffc-3f2b-8d41-8761-5b13573f93a0` | `RECEIVED` | `USER` | **`PAID`** (`2119.04` / `2119.04` / `2119.04`) | Full receipt `PRC-MED-DT-0002` (`"INV-MLT-2026-8812"`), 2 payments; **Source for Vendor Returns** Line 1 `MED-AUG-1000` (`3bdb1c04-68d8-f247-863f-3e2cb45c2a72`), Line 2 `MED-BEP-030G` (`28ee7672-5136-804a-9eba-b52e23df433b`) |
| `MEDCARE` | `MED-NC` | `PO-MED-NC-0001` | `6b3efe99-2ae4-914b-b05c-200c06147f68` | `RECEIVED` | `USER` | **`PARTIALLY_PAID`** (`2000.00` / `5356.00` / `5356.00`) | Full receipt `PRC-MED-NC-0001` (`"INV-UCP-2026-1099"`) incl. `NON-LOT` `MED-OMR-M3BP` (updated WAC); `3356.00` outstanding for payment QA |
| `MEDCARE` | `MED-DT` | **`PO-MED-DT-0006`** | **`0289dfce-bbc2-1348-a42f-ce11de7d2888`** | **`CLOSED`** | `USER` | `PARTIALLY_PAID` (`500.00` / **`760.00`** / `1520.00`) | Half received (`10/20` `MED-CLX-040S` in `COLD-CHAIN` via `PRC-MED-DT-0003`) + remaining cancelled -> proves `paid_amount < effective_payable_amount < total_amount` |
| `MEDCARE` | `MED-DT` | `PO-MED-DT-0007` | `3c2a0a11-9e54-c349-8fa3-bdd63aac3f32` | `CANCELLED` | `USER` | `UNPAID` (`0` / `0` / `686.00`) | Pre-order cancelled PO (`SUP-MED-002`, `MED-NEX-040`), `paid_amount: 0` |
| `ALNOUR` | `AN-HEL` | `PO-AN-HEL-0001` | `137aa059-a9ca-2c40-ae26-8b2a7a99a09c` | `ORDERED` | `USER` | `UNPAID` (`0` / `1246.00` / `1246.00`) | `SUP-AN-001`, `AN-CRS-010` (`5 BOX`), ready for Al-Nour QA receive |
| `ALNOUR` | `AN-HEL` | `PO-AN-HEL-0002` | `5ced6613-fb82-5a4a-badb-cc7917ebef7d` | `RECEIVED` | `USER` | `PAID` (`483.00` / `483.00` / `483.00`) | Full receipt `PRC-AN-HEL-0001` (`"INV-CCP-2026-0915"`), `AN-ZIT-500` (`18` base) |

#### 1C. Seeded Vendor Returns (`MEDCARE` — `MED-DT`)
| Return No | `vendor_return_id` | Status | Source PO Line & Batch | Qty Base | Ledger Txn | QA Purpose |
| --- | --- | --- | --- | --- | --- | --- |
| `VR-MED-DT-0001` | `da92c8e6-0742-4c41-90ca-544a19c743b8` | `POSTED` | `PO-MED-DT-0005` Line 1 (`MED-AUG-1000`, `MEDCARE-PO-AUG-2601`, `MAIN-SELLABLE`) | `14` | `VRT-MED-DT-0001` (`dc6a6351-4aa5-9046-85fc-dcb5e9b844ab`, `-14` base `VENDOR_RETURN_OUT`) | Completed vendor return & ledger traceability |
| **`VR-MED-DT-0002`** | **`99648e06-59a5-8f46-91ce-71093ce76e40`** | **`DRAFT`** | `PO-MED-DT-0005` Line 2 (`MED-BEP-030G`, `MEDCARE-PO-BEP-2601`, `MAIN-SELLABLE`) | `2` | — | Ready for QA `PATCH`, `POST /cancel`, or `POST /post` in `BranchLocal` mode |

---

### 2. Stage 3 RBAC & Runtime Mode Matrix (`Cloud` vs `BranchLocal`)

> **Important (`Cashier` Blocked):** `Cashier` users (`cashier.downtown@medcare.test`, etc.) receive **`403 FORBIDDEN`** on **every** Stage 3 purchasing endpoint (both reads and writes). Only `Admin` and `Pharmacist` (plus `CanonicalReader` on canonical `GET` feeds) have purchasing access.

| Endpoint Group | Runtime Mode | `Admin` | `Pharmacist` | `Cashier` | Wrong Mode Response |
| --- | --- | --- | --- | --- | --- |
| `GET /api/v1/suppliers*`, `/products/{id}/suppliers`, `/purchase-orders*`, `/supplier-payments*`, `/vendor-returns*` | **Both** (`Cloud` & `BranchLocal`) | `200` | `200` *(assigned branches)* | `403 FORBIDDEN` | — |
| `POST/PATCH /api/v1/suppliers*`, `PUT/DELETE /api/v1/suppliers/{id}/products/{productId}` | **`Cloud`-only** | `201` / `200` / `204` | `403 FORBIDDEN` | `403 FORBIDDEN` | `404 NOT_FOUND` on `BranchLocal` |
| `POST /purchase-orders`, `PATCH /purchase-orders/{id}`, `POST /purchase-orders/{id}/cancel`, `POST /purchase-orders/{id}/order` | **`Cloud`-only** | `201` / `200` | `201` / `200` *(assigned branches)* | `403 FORBIDDEN` | `404 NOT_FOUND` on `BranchLocal` |
| `POST /api/v1/purchase-orders/{id}/approve` | **`Cloud`-only** | `200` | **`403 FORBIDDEN`** | `403 FORBIDDEN` | `404 NOT_FOUND` on `BranchLocal` |
| `POST /api/v1/supplier-payments` | **`Cloud`-only** | `201` | **`403 FORBIDDEN`** | `403 FORBIDDEN` | `404 NOT_FOUND` on `BranchLocal` |
| `GET /api/v1/canonical/suppliers`, `GET /api/v1/canonical/purchase-orders` | **`Cloud`-only** | `200` | `200` *(assigned branches)* | `403 FORBIDDEN` | `404 NOT_FOUND` on `BranchLocal` |
| `POST /api/v1/canonical/purchase-orders/drafts` | **`Cloud`-only** | `201` | `201` *(assigned branches)* | `403 FORBIDDEN` | `404 NOT_FOUND` on `BranchLocal` |
| `POST /api/v1/purchase-orders/{id}/receive`, `POST /api/v1/purchase-orders/{id}/cancel-remaining` | **`BranchLocal`-only** | `200` | `200` *(enrolled branch)* | `403 FORBIDDEN` | `404 NOT_FOUND` on `Cloud` |
| `POST /vendor-returns`, `PATCH /vendor-returns/{id}`, `POST /vendor-returns/{id}/cancel`, `POST /vendor-returns/{id}/post` | **`BranchLocal`-only** | `201` / `200` | `201` / `200` *(enrolled branch)* | `403 FORBIDDEN` | `404 NOT_FOUND` on `Cloud` |

*(Note: `GET /api/v1/canonical/capabilities` emits `"stage": 3`, and on `Cloud` adds `"suppliers"`, `"purchase-orders"` to `supported_reads` and `"purchase-orders.drafts"` to `supported_writes`.)*

---

### 3. Copy-Paste Stage 3 Request Payloads (`snake_case`)

*(All Stage 3 `POST`/`PUT`/`PATCH`/`DELETE` endpoints require `Idempotency-Key` via HTTP header `Idempotency-Key: <unique-key>` or optional trailing `idempotency_key` JSON body field; omitting both returns `400 MALFORMED_REQUEST`.)*

#### Flow 1 — Create Draft Purchase Order (`POST /api/v1/purchase-orders`, `Cloud`-only, `Admin` / `Pharmacist`)
```json
{
  "supplier_id": "2df994a7-4d8a-364c-92e2-d95fe95ccacb",
  "branch_id": "11111111-2222-4111-8111-000000000001",
  "currency_code": "EGP",
  "expected_on": "2027-01-15",
  "additional_costs": 25.00,
  "lines": [
    {
      "product_id": "64c2f275-f8df-d540-9c41-f0aa3ec3dbcd",
      "product_uom_id": "e7ce34ef-619a-7044-9384-ab8eadda7f8f",
      "entered_ordered_qty": 4,
      "unit_cost_entered": 98.00,
      "discount_amount": 0.00,
      "min_remaining_shelf_days": 60
    }
  ]
}
```

#### Flow 2 — Approve & Order Purchase Order (`Cloud`-only)
- **Approve (`POST /api/v1/purchase-orders/1b1cf040-10d2-2e46-a52f-f5012ae2b206/approve`, `Admin` only)** with header `Idempotency-Key: qa-po-approve-001`:
```json
{}
```
- **Mark Ordered (`POST /api/v1/purchase-orders/cb555c2b-8f45-5b4f-8ba1-db884d0dee16/order`, `Admin` / `Pharmacist`)** with header `Idempotency-Key: qa-po-order-001`:
```json
{}
```

#### Flow 3 — Receive Ordered Purchase Order (`POST /api/v1/purchase-orders/2fd2b952-9dd1-034b-a873-cb67c26cae71/receive`, `BranchLocal`-only, `Admin` / `Pharmacist`)
*(Ensure `received_on` is `<=` today's business date in `Africa/Cairo` and `expires_on` satisfies `min_remaining_shelf_days` — `90` days for `MED-LAN-100P`, `60` days for `MED-MONT-010` — unless `Admin` supplies `override_reason`. Note `location_id` on Line 1 routes cold-chain insulin to `COLD-CHAIN` while header `location_id` routes Line 2 to `MAIN-SELLABLE`.)*
```json
{
  "location_id": "694cb9a9-c19d-3c46-be41-a7fc76fcdc9f",
  "received_on": "2026-12-13",
  "supplier_invoice_no": "INV-IBN-QA-2026-01",
  "note": "Frontend QA receipt of cold-chain + out-of-stock Singulair",
  "lines": [
    {
      "po_line_id": "369ab5f7-089e-9142-8be7-81be27abd599",
      "product_id": "8938d660-a3d6-b744-a978-17249c950c1c",
      "product_uom_id": "8c0214c4-82ce-2748-b156-84d89d718e00",
      "entered_qty": 2,
      "entered_accepted_qty": 2,
      "entered_rejected_qty": 0,
      "batch_number": "QA-LAN-2026-01",
      "manufactured_on": "2026-10-01",
      "expires_on": "2028-06-30",
      "location_id": "0381b7b2-23f9-da48-9ef0-e4d7b50851ee"
    },
    {
      "po_line_id": "a8b5de35-1ada-b04f-b799-b7a3914df59d",
      "product_id": "64c2f275-f8df-d540-9c41-f0aa3ec3dbcd",
      "product_uom_id": "e7ce34ef-619a-7044-9384-ab8eadda7f8f",
      "entered_qty": 6,
      "entered_accepted_qty": 6,
      "entered_rejected_qty": 0,
      "batch_number": "QA-MONT-2026-01",
      "manufactured_on": "2026-09-15",
      "expires_on": "2028-09-15"
    }
  ]
}
```
*(Optional: test `POST /api/v1/purchase-orders/{id}/cancel-remaining` in `BranchLocal` mode with `{ "reason_code": "SUPPLIER_SHORT_SHIPPED", "note": "Closing backorder" }`.)*

#### Flow 4 — Record Supplier Cash Payment (`POST /api/v1/supplier-payments`, `Cloud`-only, `Admin` only)
*(Settles remaining balance or partial payment against `PO-MED-NC-0001`, which has `3356.00` EGP outstanding.)*
```json
{
  "supplier_id": "8d8094a2-ab88-474b-808d-8d6ddfd62aff",
  "purchase_order_id": "6b3efe99-2ae4-914b-b05c-200c06147f68",
  "amount": 1356.00,
  "currency_code": "EGP",
  "method": "CASH",
  "payment_reference": "CASH-UCP-QA-002",
  "note": "QA partial payment on Nasr City PO-MED-NC-0001"
}
```

#### Flow 5 — Create & Post Vendor Return (`BranchLocal`-only, `Admin` / `Pharmacist`)
*(First look up the `batch_id` of `MEDCARE-PO-BEP-2601` via `GET /api/v1/inventory/batches?search=MEDCARE-PO-BEP-2601` or inspect the seeded draft `GET /api/v1/vendor-returns/99648e06-59a5-8f46-91ce-71093ce76e40` and post it directly via `POST /api/v1/vendor-returns/99648e06-59a5-8f46-91ce-71093ce76e40/post` with body `{}`.)*
- **Create Draft (`POST /api/v1/vendor-returns`):**
```json
{
  "supplier_id": "b1397d1e-d2b7-924e-af74-b3f6c4ca555e",
  "branch_id": "11111111-2222-4111-8111-000000000001",
  "reason_code": "DAMAGED_IN_TRANSIT",
  "note": "QA vendor return draft on received Bepanthen batch",
  "lines": [
    {
      "purchase_order_line_id": "28ee7672-5136-804a-9eba-b52e23df433b",
      "batch_id": "<batch_id_of_MEDCARE-PO-BEP-2601>",
      "location_id": "694cb9a9-c19d-3c46-be41-a7fc76fcdc9f",
      "quantity_base": 1,
      "reason_code": "DAMAGED_IN_TRANSIT"
    }
  ]
}
```
- **Post Draft (`POST /api/v1/vendor-returns/{vendor_return_id}/post`):**
```json
{}
```

#### Flow 6 — Canonical AI-Assisted Draft PO (`POST /api/v1/canonical/purchase-orders/drafts`, `Cloud`-only, `Admin` / `Pharmacist`)
```json
{
  "request_id": "9a1f2c3d-4e5b-4a6c-8d7e-0123456789ab",
  "source_prompt_id": "brain-reorder-qa-001",
  "supplier_id": "2df994a7-4d8a-364c-92e2-d95fe95ccacb",
  "branch_id": "11111111-2222-4111-8111-000000000001",
  "expected_on": "2027-01-20",
  "additional_costs": 0.00,
  "lines": [
    {
      "product_id": "8938d660-a3d6-b744-a978-17249c950c1c",
      "quantity": 3,
      "product_uom_id": "8c0214c4-82ce-2748-b156-84d89d718e00",
      "discount_amount": 0.00,
      "min_remaining_shelf_days": 90
    }
  ]
}
```


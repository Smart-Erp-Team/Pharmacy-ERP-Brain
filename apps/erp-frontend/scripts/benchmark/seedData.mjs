/**
 * High-Scale Deterministic Seed Generator for Task 13 Benchmarks.
 *
 * Generates contract-conformant pharmacy ERP data matching all frontend
 * runtime normalizers without touching production source code:
 *  - 6 branches (4 active, 2 inactive)
 *  - 220 employees + 220 users (Admins, Pharmacists, Cashiers)
 *  - 15 categories (3-level hierarchy)
 *  - 1,200 products (2 UOMs each, GS1-resolvable barcodes)
 *  - 24 storage locations (4 per branch)
 *  - 1,800 stock balance lots across MED-DT & active branches
 *  - 600 sales orders, 400 sales invoices, 150 sales returns
 */

export const ORG_ID = '11111111-1111-4111-8111-111111111101';
export const ORG_CODE = 'MEDCARE';
export const NOW_ISO = '2026-12-22T15:00:00+00:00';
export const TODAY_DAY = '2026-12-22';

export function makeUuid(group, index) {
  const g = String(group).padStart(4, '0');
  const i = String(index).padStart(12, '0');
  return `11111111-${g}-4111-8111-${i}`;
}

export function createHighScaleDataset({ includeXss = false } = {}) {
  const branchSpecs = [
    ['MED-DT', 'MedCare - Downtown Flagship', 'Cairo', true],
    ['MED-ALX', 'MedCare - Alexandria Corniche', 'Alexandria', true],
    ['MED-MD', 'MedCare - Maadi Medical Plaza', 'Cairo', true],
    ['MED-NC', 'MedCare - Nasr City Hub', 'Cairo', true],
    ['MED-OLD', 'MedCare - Old Heliopolis (Closed)', 'Cairo', false],
    ['MED-TMP', 'MedCare - Seasonal Marina (Inactive)', 'Alexandria', false],
  ];

  const branches = branchSpecs.map(([code, name, city, active], idx) => ({
    branch_id: makeUuid(2000, idx + 1),
    organization_id: ORG_ID,
    branch_code: code,
    name,
    address: {
      line1: `${10 + idx} Pharmacy Ave`,
      line2: null,
      city,
      state: undefined,
      region: city,
      postal_code: `1151${idx}`,
      country_code: 'EG',
    },
    is_active: active,
    created_at: NOW_ISO,
    updated_at: NOW_ISO,
  }));

  const primaryBranchId = branches[0].branch_id;
  const secondaryBranchId = branches[1].branch_id;

  const employees = [];
  const users = [];

  for (let i = 1; i <= 220; i += 1) {
    const empId = makeUuid(3000, i);
    const userId = makeUuid(4000, i);
    const isPrimaryAdmin = i === 1;
    const isSecondOrgAdmin = i === 2;
    const isAssignedAdmin = i === 3;
    const isPharmacist = i === 4 || (i > 4 && i % 3 === 0);
    const role =
      isPrimaryAdmin || isSecondOrgAdmin || isAssignedAdmin
        ? 'Admin'
        : isPharmacist
          ? 'Pharmacist'
          : 'Cashier';
    const branchScope =
      isPrimaryAdmin || isSecondOrgAdmin ? 'ALL' : 'ASSIGNED';
    const homeBranch =
      i <= 4 ? primaryBranchId : branches[(i - 1) % 4].branch_id;
    const branchIds =
      branchScope === 'ALL'
        ? []
        : i === 3
          ? [primaryBranchId, secondaryBranchId]
          : [homeBranch];
    const username =
      i === 1
        ? 'admin'
        : i === 2
          ? 'org.admin2'
          : i === 3
            ? 'branch.admin'
            : i === 4
              ? 'pharmacist'
              : i === 5
                ? 'cashier'
                : `staff.${String(i).padStart(3, '0')}`;

    employees.push({
      employee_id: empId,
      organization_id: ORG_ID,
      branch_id: homeBranch,
      employee_no: `EMP-${String(i).padStart(4, '0')}`,
      full_name:
        includeXss && i === 6
          ? '<img src=x onerror=window.__XSS_HIT__=true>Xss Staff'
          : `${role} Member ${i}`,
      email: `${username}@medcare.example`,
      phone: `+20100000${String(i).padStart(4, '0')}`,
      job_title: role,
      address: {
        line1: `${i} Nile Corniche`,
        line2: null,
        city: 'Cairo',
        region: 'Cairo',
        postal_code: '11511',
        country_code: 'EG',
      },
      hired_on: '2025-01-15',
      is_active: i !== 12,
      created_at: NOW_ISO,
      updated_at: NOW_ISO,
    });

    users.push({
      user_id: userId,
      employee_id: empId,
      organization_id: ORG_ID,
      username,
      role,
      branch_scope: branchScope,
      branch_ids: branchIds,
      is_active: i !== 15,
      last_login_at: i <= 20 ? NOW_ISO : null,
      lockout_end: i === 18 ? '2026-12-22T15:30:00+00:00' : null,
      access_failed_count: i === 18 ? 5 : 0,
    });
  }

  // 15 categories across 3 levels
  const categories = [];
  for (let i = 1; i <= 15; i += 1) {
    const parentId =
      i <= 3
        ? null
        : i <= 9
          ? makeUuid(5000, ((i - 4) % 3) + 1)
          : makeUuid(5000, ((i - 10) % 6) + 4);
    categories.push({
      category_id: makeUuid(5000, i),
      organization_id: ORG_ID,
      parent_category_id: parentId,
      code: `CAT-${String(i).padStart(2, '0')}`,
      name: `Category ${i} ${i <= 3 ? 'Root' : i <= 9 ? 'Group' : 'Subgroup'}`,
      description: `Benchmarked pharmacy category ${i}`,
      is_active: i !== 15,
      created_at: NOW_ISO,
      updated_at: NOW_ISO,
    });
  }

  // 1,200 products with 2 UOMs each
  const drugPrefixes = [
    'Augmentin',
    'Panadol',
    'Catafast',
    'Concor',
    'Glucophage',
    'Nexium',
    'Voltaren',
    'Lipitor',
    'Brufen',
    'Amoxil',
    'Zithromax',
    'Antinal',
    'Cipro',
    'Fucidin',
    'Omez',
    'Controloc',
    'Tavanic',
    'Flagyl',
    'Ator',
    'Crestor',
  ];
  const products = [];
  const productById = new Map();
  const barcodeToProduct = new Map();

  for (let i = 1; i <= 1200; i += 1) {
    const productId = makeUuid(6000, i);
    const boxUomId = makeUuid(6100, i);
    const stripUomId = makeUuid(6200, i);
    const prefix = drugPrefixes[(i - 1) % drugPrefixes.length];
    const barcode = `622100${String(i).padStart(7, '0')}`;
    const gtin14 = `0${barcode}`;
    const sku = `SKU-${String(i).padStart(5, '0')}`;
    const boxPrice = Number((25 + (i % 80) * 3.5).toFixed(2));
    const stripPrice = Number((boxPrice / 2).toFixed(2));
    const lotTracked = i % 5 !== 0;

    const product = {
      product_id: productId,
      organization_id: ORG_ID,
      category_id: categories[(i - 1) % 14].category_id,
      sku,
      barcode,
      name:
        includeXss && i === 1
          ? '<img src=x onerror="window.__XSS_HIT__=1">Augmentin XSS'
          : `${prefix} ${50 + (i % 10) * 50}mg #${i}`,
      generic_name:
        includeXss && i === 1
          ? '"><svg onload=window.__XSS_HIT__=2>'
          : `Generic Active ${i}`,
      brand_name: `Brand ${(i % 12) + 1}`,
      base_uom_code: 'TAB',
      tax_rate: i % 3 === 0 ? 14 : 0,
      lot_tracking_required: lotTracked,
      expiry_alert_days: 90,
      is_active: i <= 1160,
      uoms: [
        {
          product_uom_id: boxUomId,
          product_id: productId,
          uom_code: 'TAB',
          display_name: 'Tablet (Base)',
          conversion_to_base: 1,
          sale_unit_price: stripPrice,
          is_base: true,
          is_sellable: true,
          is_purchasable: true,
          is_active: true,
          updated_at: NOW_ISO,
        },
        {
          product_uom_id: stripUomId,
          product_id: productId,
          uom_code: 'BOX',
          display_name: 'Box (20 Tabs)',
          conversion_to_base: 20,
          sale_unit_price: boxPrice,
          is_base: false,
          is_sellable: true,
          is_purchasable: true,
          is_active: true,
          updated_at: NOW_ISO,
        },
      ],
      created_at: NOW_ISO,
      updated_at: NOW_ISO,
    };

    products.push(product);
    productById.set(productId, product);
    barcodeToProduct.set(barcode, product);
    barcodeToProduct.set(gtin14, product);
    barcodeToProduct.set(sku, product);
  }

  // 24 storage locations (4 per branch)
  const locations = [];
  const locTypes = [
    ['MAIN-SELLABLE', 'Main Sellable Shelf', 'SELLABLE', true],
    ['COLD-FRIDGE', 'Cold Chain Fridge', 'SELLABLE', true],
    ['QUARANTINE-01', 'Quarantine Cage', 'QUARANTINE', false],
    ['EXPIRED-BIN', 'Expired Scrap Bin', 'SCRAP', false],
  ];
  let locCounter = 1;
  for (const branch of branches) {
    for (const [code, name, type, sellable] of locTypes) {
      locations.push({
        location_id: makeUuid(7000, locCounter),
        organization_id: ORG_ID,
        branch_id: branch.branch_id,
        location_code: code,
        name,
        location_type: type,
        is_sellable: sellable,
        is_active: true,
        updated_at: NOW_ISO,
      });
      locCounter += 1;
    }
  }

  // 1,800 stock balance lots across primary branch (+ a slice for secondary)
  const balances = [];
  const batches = [];
  const summaryByBranchProduct = new Map();
  const primaryLocs = locations.slice(0, 4);
  const qualityStatuses = [
    'AVAILABLE',
    'AVAILABLE',
    'AVAILABLE',
    'QUARANTINED',
    'EXPIRED',
    'RECALLED',
  ];

  for (let i = 1; i <= 1800; i += 1) {
    const product = products[(i - 1) % 600];
    const loc = primaryLocs[i % 4];
    const batchId = makeUuid(8000, i);
    const quality =
      loc.location_type === 'QUARANTINE'
        ? 'QUARANTINED'
        : loc.location_type === 'SCRAP'
          ? 'EXPIRED'
          : qualityStatuses[i % 6];
    const depleted = i % 7 === 0;
    const onHand = depleted ? 0 : 20 + (i % 180);
    const available = quality === 'AVAILABLE' && loc.is_sellable ? onHand : 0;
    const month = String((i % 12) + 1).padStart(2, '0');
    const year = quality === 'EXPIRED' ? '2025' : i % 4 === 0 ? '2027' : '2028';
    const expiresOn = product.lot_tracking_required
      ? `${year}-${month}-15`
      : null;
    const batchNumber = product.lot_tracking_required
      ? `LOT-${year}${month}-${String(i).padStart(4, '0')}`
      : 'NON-LOT';

    batches.push({
      batch_id: batchId,
      organization_id: ORG_ID,
      product_id: product.product_id,
      batch_number: batchNumber,
      manufactured_on: product.lot_tracking_required ? '2025-01-10' : null,
      expires_on: expiresOn,
      quality_status: quality,
      updated_at: NOW_ISO,
    });

    const bal = {
      organization_id: ORG_ID,
      branch_id: primaryBranchId,
      product_id: product.product_id,
      product_sku: product.sku,
      product_name: product.name,
      base_uom_code: product.base_uom_code,
      location_id: loc.location_id,
      location_code: loc.location_code,
      location_type: loc.location_type,
      is_location_sellable: loc.is_sellable,
      batch_id: batchId,
      batch_number: batchNumber,
      manufactured_on: product.lot_tracking_required ? '2025-01-10' : null,
      expires_on: expiresOn,
      quality_status: quality,
      on_hand_qty_base: onHand,
      available_qty_base: available,
      average_unit_cost: Number((10 + (i % 40) * 1.25).toFixed(4)),
      updated_at: NOW_ISO,
      row_version: 1,
    };
    balances.push(bal);

    const key = `${primaryBranchId}:${product.product_id}`;
    const list = summaryByBranchProduct.get(key) ?? [];
    list.push(bal);
    summaryByBranchProduct.set(key, list);
  }

  // 600 sales orders
  const orders = [];
  for (let i = 1; i <= 600; i += 1) {
    const status =
      i <= 40 ? 'DRAFT' : i % 15 === 0 ? 'CANCELLED' : 'COMPLETED';
    const branchId = i % 5 === 0 ? secondaryBranchId : primaryBranchId;
    orders.push({
      sales_order_id: makeUuid(9000, i),
      branch_id: branchId,
      order_no: `SO-2026-${String(i).padStart(5, '0')}`,
      channel: 'POS',
      order_status: status,
      currency_code: 'EGP',
      estimated_grand_total: Number((45 + (i % 50) * 12.5).toFixed(2)),
      line_count: (i % 4) + 1,
      created_by_employee_id: employees[i % 5].employee_id,
      created_at: NOW_ISO,
      completed_at: status === 'COMPLETED' ? NOW_ISO : null,
    });
  }

  // 400 sales invoices
  const invoices = [];
  for (let i = 1; i <= 400; i += 1) {
    const subtotal = Number((60 + (i % 40) * 15).toFixed(2));
    const tax = Number((subtotal * 0.14).toFixed(2));
    const grand = Number((subtotal + tax).toFixed(2));
    const refunded = i % 10 === 0 ? grand : i % 8 === 0 ? 20 : 0;
    const branchId = i % 5 === 0 ? secondaryBranchId : primaryBranchId;
    invoices.push({
      invoice_id: makeUuid(9100, i),
      branch_id: branchId,
      sales_order_id: orders[i + 40].sales_order_id,
      invoice_no: `INV-2026-${String(i).padStart(5, '0')}`,
      status: 'ISSUED',
      currency_code: 'EGP',
      subtotal,
      discount_total: 0,
      tax_total: tax,
      grand_total: grand,
      paid_amount: grand,
      refunded_amount: refunded,
      payment_status:
        refunded === grand
          ? 'REFUNDED'
          : refunded > 0
            ? 'PARTIALLY_REFUNDED'
            : 'PAID',
      issued_at: NOW_ISO,
    });
  }

  // 150 sales returns
  const returns = [];
  for (let i = 1; i <= 150; i += 1) {
    const inv = invoices[i - 1];
    const refundStatus = i <= 25 ? 'NOT_REFUNDED' : 'REFUNDED';
    returns.push({
      return_id: makeUuid(9200, i),
      branch_id: inv.branch_id,
      invoice_id: inv.invoice_id,
      invoice_no: inv.invoice_no,
      return_no: `RET-2026-${String(i).padStart(5, '0')}`,
      status: 'POSTED',
      reason_code:
        includeXss && i === 1
          ? '<img src=x onerror=window.__XSS_HIT__=3>BAD_RET'
          : 'CUSTOMER_EXCHANGE',
      refund_amount: Number((15 + (i % 10) * 5).toFixed(2)),
      refund_status: refundStatus,
      received_by_employee_id: employees[0].employee_id,
      approved_by_employee_id: employees[3].employee_id,
      received_at: NOW_ISO,
    });
  }

  // 120 inventory ledger transactions
  const transactions = [];
  const txnTypes = [
    'OPENING_BALANCE',
    'ADJUSTMENT_IN',
    'ADJUSTMENT_OUT',
    'SALE_ISSUE',
    'SALES_RETURN_IN',
  ];
  for (let i = 1; i <= 120; i += 1) {
    const prod = products[i % 100];
    const loc = primaryLocs[i % 4];
    const t = txnTypes[i % txnTypes.length];
    transactions.push({
      inventory_txn_id: makeUuid(9300, i),
      organization_id: ORG_ID,
      branch_id: primaryBranchId,
      transaction_no: `TXN-2026-${String(i).padStart(5, '0')}`,
      transaction_type: t,
      status: 'POSTED',
      reason_code: t === 'SALE_ISSUE' ? null : 'INITIAL_COUNT',
      reference_type: t === 'SALE_ISSUE' ? 'SALES_ORDER' : null,
      reference_id: null,
      reverses_inventory_txn_id: null,
      note: includeXss && i === 1 ? '<script>window.__XSS_HIT__=4</script>' : null,
      created_by_employee_id: employees[0].employee_id,
      posted_at: NOW_ISO,
      lines: [
        {
          inventory_txn_line_id: makeUuid(9310, i),
          product_id: prod.product_id,
          location_id: loc.location_id,
          batch_id: batches[i - 1].batch_id,
          product_uom_id: prod.uoms[0].product_uom_id,
          entered_qty: 10,
          qty_delta_base: t === 'ADJUSTMENT_OUT' || t === 'SALE_ISSUE' ? -10 : 10,
          unit_cost: 12.5,
        },
      ],
    });
  }

  return {
    branches,
    primaryBranchId,
    secondaryBranchId,
    employees,
    users,
    categories,
    products,
    productById,
    barcodeToProduct,
    locations,
    batches,
    balances,
    summaryByBranchProduct,
    orders,
    invoices,
    returns,
    transactions,
  };
}

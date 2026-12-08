/** @vitest-environment jsdom */
import { setupServer } from 'msw/node';
import {
  afterAll,
  afterEach,
  beforeAll,
  beforeEach,
  describe,
  expect,
  it,
} from 'vitest';
import { apiClient } from '../lib/api/client';
import {
  listInventoryBalances,
  listInventoryBatches,
} from '../features/inventory/api/inventoryApi';
import type {
  InventoryBatch,
  Product,
  ReorderRule,
  StockBalance,
} from '../types/api';
import {
  inventoryHandlers,
  MOCK_BRANCH_IDS,
  MOCK_LOCATION_IDS,
  ORGANIZATION_ID,
  resetMockInventory,
  seedMockInventoryBalances,
  seedMockInventoryBatches,
} from './inventoryHandlers';

const server = setupServer(...inventoryHandlers);

function utcDateOffset(days: number): string {
  const now = new Date();
  return new Date(
    Date.UTC(now.getUTCFullYear(), now.getUTCMonth(), now.getUTCDate() + days)
  )
    .toISOString()
    .slice(0, 10);
}

function makeUuid(prefix: string, index: number): string {
  return `22222222-${prefix}-4222-8222-${String(index).padStart(12, '0')}`;
}

function makeTestProduct(
  index: number,
  overrides: Partial<Product> = {}
): Product {
  const productId = overrides.product_id ?? makeUuid('1000', index);
  return {
    product_id: productId,
    organization_id: ORGANIZATION_ID,
    category_id: '11111111-5555-4111-8111-000000000001',
    sku: overrides.sku ?? `SKU-TEST-${String(index).padStart(3, '0')}`,
    barcode:
      overrides.barcode !== undefined
        ? overrides.barcode
        : `6229000${String(index).padStart(6, '0')}`,
    name: overrides.name ?? `Test Medicine ${String(index).padStart(3, '0')}`,
    generic_name:
      overrides.generic_name !== undefined
        ? overrides.generic_name
        : 'Paracetamol',
    brand_name:
      overrides.brand_name !== undefined ? overrides.brand_name : 'MedCare',
    base_uom_code: 'TAB',
    tax_rate: 0,
    image_url: null,
    lot_tracking_required: true,
    expiry_alert_days: overrides.expiry_alert_days ?? 30,
    is_active: true,
    uoms: [],
    created_at: '2026-01-01T00:00:00+00:00',
    updated_at: '2026-01-01T00:00:00+00:00',
    ...overrides,
  };
}

function makeTestBatch(
  index: number,
  product: Product,
  overrides: Partial<InventoryBatch> = {}
): InventoryBatch {
  return {
    batch_id: overrides.batch_id ?? makeUuid('2000', index),
    organization_id: ORGANIZATION_ID,
    product_id: product.product_id,
    batch_number:
      overrides.batch_number ?? `LOT-TEST-${String(index).padStart(3, '0')}`,
    manufactured_on: '2026-01-01',
    expires_on:
      overrides.expires_on !== undefined
        ? overrides.expires_on
        : utcDateOffset(365),
    quality_status: overrides.quality_status ?? 'AVAILABLE',
    updated_at: '2026-01-01T00:00:00+00:00',
  };
}

function makeTestBalance(
  product: Product,
  batch: InventoryBatch,
  overrides: Partial<StockBalance> = {}
): StockBalance {
  const onHand = overrides.on_hand_qty_base ?? 100;
  return {
    organization_id: ORGANIZATION_ID,
    branch_id: overrides.branch_id ?? MOCK_BRANCH_IDS.DOWNTOWN,
    product_id: product.product_id,
    product_sku: product.sku,
    product_name: product.name,
    base_uom_code: product.base_uom_code,
    location_id: overrides.location_id ?? MOCK_LOCATION_IDS.MAIN_SELLABLE,
    location_code: 'MAIN-SELLABLE',
    location_type: 'SELLABLE',
    is_location_sellable: true,
    batch_id: batch.batch_id,
    batch_number: batch.batch_number,
    manufactured_on: batch.manufactured_on,
    expires_on: batch.expires_on,
    quality_status: batch.quality_status,
    on_hand_qty_base: onHand,
    available_qty_base:
      overrides.available_qty_base ??
      (batch.quality_status === 'AVAILABLE' ? onHand : 0),
    average_unit_cost: 10,
    updated_at: '2026-01-01T00:00:00+00:00',
    row_version: 1,
  };
}

beforeAll(() => server.listen({ onUnhandledRequest: 'error' }));
beforeEach(() => {
  resetMockInventory();
});
afterEach(() => {
  server.resetHandlers();
});
afterAll(() => server.close());

describe('inventoryHandlers server-side filtering & pagination compaction', () => {
  it('filters balances by search across name, sku, generic_name, brand_name, barcode, and batch_number (case-insensitive)', async () => {
    // 1. Product name
    const byName = await listInventoryBalances({
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
      search: 'panadol extra',
    });
    expect(byName.items.map((b) => b.product_sku)).toEqual(['MED-PAN-500']);

    // 2. SKU
    const bySku = await listInventoryBalances({
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
      search: 'med-vit-d3',
    });
    expect(bySku.items.map((b) => b.product_sku)).toEqual(['MED-VIT-D3']);

    // 3. Generic name
    const byGeneric = await listInventoryBalances({
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
      search: 'CLAVULANIC',
    });
    expect(byGeneric.items).toHaveLength(3);
    expect(byGeneric.items.every((b) => b.product_sku === 'MED-AUG-1000')).toBe(
      true
    );

    // 4. Brand name
    const byBrand = await listInventoryBalances({
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
      search: 'haleon',
    });
    expect(byBrand.items.map((b) => b.product_sku)).toEqual(['MED-PAN-500']);

    // 5. Barcode
    const byBarcode = await listInventoryBalances({
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
      search: '6221001000033',
    });
    expect(byBarcode.items.map((b) => b.product_sku)).toEqual(['MED-VIT-D3']);

    // 6. Batch number
    const byBatch = await listInventoryBalances({
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
      search: 'lot-2602',
    });
    expect(byBatch.items.map((b) => b.batch_number)).toEqual([
      'MEDCARE-LOT-2602',
    ]);
  });

  it('filters balances across all 5 stock_status values, validates invalid stock_status with 422, and combines search + stock_status', async () => {
    const prodHealthy = makeTestProduct(1, {
      name: 'Cefixime 400mg',
      sku: 'SKU-CEF-400',
      generic_name: 'Cefixime',
      brand_name: 'BioPharm',
      barcode: '6220000000001',
      expiry_alert_days: 30,
    });
    const prodLow = makeTestProduct(2, {
      name: 'Cefixime 200mg',
      sku: 'SKU-CEF-200',
      generic_name: 'Cefixime',
      brand_name: 'BioPharm',
      barcode: '6220000000002',
      expiry_alert_days: 30,
    });
    const prodOut = makeTestProduct(3, {
      name: 'Azithromycin 500mg',
      sku: 'SKU-AZI-500',
      generic_name: 'Azithromycin',
      brand_name: 'Pfizer',
      barcode: '6220000000003',
      expiry_alert_days: 30,
    });
    const prodNearCustomAlert = makeTestProduct(4, {
      name: 'Losartan 50mg',
      sku: 'SKU-LOS-50',
      generic_name: 'Losartan',
      brand_name: 'Merck',
      barcode: '6220000000004',
      expiry_alert_days: 45,
    });
    const prodNearDefaultAlert = makeTestProduct(5, {
      name: 'Metformin 850mg',
      sku: 'SKU-MET-850',
      generic_name: 'Metformin',
      brand_name: 'Merck',
      barcode: '6220000000005',
      expiry_alert_days: 0,
    });
    const prodExpired = makeTestProduct(6, {
      name: 'Omeprazole 20mg',
      sku: 'SKU-OME-20',
      generic_name: 'Omeprazole',
      brand_name: 'Astra',
      barcode: '6220000000006',
      expiry_alert_days: 30,
    });

    const batchHealthy = makeTestBatch(1, prodHealthy, {
      batch_number: 'LOT-HEALTHY',
      expires_on: utcDateOffset(180),
    });
    const batchLow = makeTestBatch(2, prodLow, {
      batch_number: 'LOT-LOW',
      expires_on: utcDateOffset(180),
    });
    const batchOut = makeTestBatch(3, prodOut, {
      batch_number: 'LOT-OUT',
      expires_on: utcDateOffset(180),
    });
    // Expiring in 40 days: matches custom expiry_alert_days=45
    const batchNearCustom = makeTestBatch(4, prodNearCustomAlert, {
      batch_number: 'LOT-NEAR-45',
      expires_on: utcDateOffset(40),
    });
    // Expiring in 20 days: matches default 30-day threshold when expiry_alert_days=0
    const batchNearDefault = makeTestBatch(5, prodNearDefaultAlert, {
      batch_number: 'LOT-NEAR-DEFAULT',
      expires_on: utcDateOffset(20),
    });
    const batchExpired = makeTestBatch(6, prodExpired, {
      batch_number: 'LOT-EXPIRED',
      expires_on: utcDateOffset(-5),
      quality_status: 'EXPIRED',
    });

    const lowReorderRule: ReorderRule = {
      reorder_rule_id: makeUuid('8888', 2),
      organization_id: ORGANIZATION_ID,
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
      product_id: prodLow.product_id,
      reorder_point_base: 10,
      reorder_quantity_base: 50,
      max_quantity_base: 200,
      is_active: true,
      updated_at: '2026-01-01T00:00:00+00:00',
    };
    const healthyReorderRule: ReorderRule = {
      reorder_rule_id: makeUuid('8888', 1),
      organization_id: ORGANIZATION_ID,
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
      product_id: prodHealthy.product_id,
      reorder_point_base: 10,
      reorder_quantity_base: 50,
      max_quantity_base: 200,
      is_active: true,
      updated_at: '2026-01-01T00:00:00+00:00',
    };

    seedMockInventoryBalances(
      [
        makeTestBalance(prodHealthy, batchHealthy, { on_hand_qty_base: 100 }),
        makeTestBalance(prodLow, batchLow, { on_hand_qty_base: 8 }),
        makeTestBalance(prodOut, batchOut, { on_hand_qty_base: 0 }),
        makeTestBalance(prodNearCustomAlert, batchNearCustom, {
          on_hand_qty_base: 40,
        }),
        makeTestBalance(prodNearDefaultAlert, batchNearDefault, {
          on_hand_qty_base: 25,
        }),
        makeTestBalance(prodExpired, batchExpired, { on_hand_qty_base: 12 }),
      ],
      {
        products: [
          prodHealthy,
          prodLow,
          prodOut,
          prodNearCustomAlert,
          prodNearDefaultAlert,
          prodExpired,
        ],
        batches: [
          batchHealthy,
          batchLow,
          batchOut,
          batchNearCustom,
          batchNearDefault,
          batchExpired,
        ],
        reorderRules: [lowReorderRule, healthyReorderRule],
      }
    );

    const inStock = await listInventoryBalances({
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
      stock_status: 'IN_STOCK',
    });
    expect(inStock.items.map((b) => b.batch_number)).toEqual([
      'LOT-HEALTHY',
      'LOT-LOW',
      'LOT-NEAR-45',
      'LOT-NEAR-DEFAULT',
      'LOT-EXPIRED',
    ]);

    const lowStock = await listInventoryBalances({
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
      stock_status: 'LOW_STOCK',
    });
    expect(lowStock.items.map((b) => b.batch_number)).toEqual(['LOT-LOW']);

    const outOfStock = await listInventoryBalances({
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
      stock_status: 'OUT_OF_STOCK',
    });
    expect(outOfStock.items.map((b) => b.batch_number)).toEqual(['LOT-OUT']);

    const nearExpiry = await listInventoryBalances({
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
      stock_status: 'NEAR_EXPIRY',
    });
    expect(nearExpiry.items.map((b) => b.batch_number)).toEqual([
      'LOT-NEAR-45',
      'LOT-NEAR-DEFAULT',
    ]);

    const expired = await listInventoryBalances({
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
      stock_status: 'EXPIRED',
    });
    expect(expired.items.map((b) => b.batch_number)).toEqual(['LOT-EXPIRED']);

    // Combined search + stock_status
    const cefiximeLow = await listInventoryBalances({
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
      search: 'cefixime',
      stock_status: 'LOW_STOCK',
    });
    expect(cefiximeLow.items.map((b) => b.batch_number)).toEqual(['LOT-LOW']);
    expect(cefiximeLow.total_count).toBe(1);

    const merckNearExpiry = await listInventoryBalances({
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
      search: 'merck',
      stock_status: 'NEAR_EXPIRY',
    });
    expect(merckNearExpiry.items.map((b) => b.batch_number)).toEqual([
      'LOT-NEAR-45',
      'LOT-NEAR-DEFAULT',
    ]);

    // Invalid stock_status -> 422 VALIDATION_ERROR
    await expect(
      apiClient.get('/inventory/balances', {
        params: {
          branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
          stock_status: 'NOT_A_VALID_STATUS',
        },
      })
    ).rejects.toMatchObject({
      status: 422,
      code: 'VALIDATION_ERROR',
      details: [{ field: 'stock_status', issue: expect.any(String) }],
    });
  });

  it('compacts pagination after server-side balance filtering (30 matching out of 50 -> 25 on Page 1 + 5 on Page 2, total_count=30)', async () => {
    const products: Product[] = [];
    const batches: InventoryBatch[] = [];
    const balances: StockBalance[] = [];
    const reorderRules: ReorderRule[] = [];

    for (let i = 1; i <= 50; i += 1) {
      const isTarget = i <= 30;
      const product = makeTestProduct(i, {
        name: isTarget
          ? `Target Amoxicillin ${String(i).padStart(2, '0')}`
          : `Other Ibuprofen ${String(i).padStart(2, '0')}`,
        sku: `SKU-COMP-${String(i).padStart(2, '0')}`,
        generic_name: isTarget ? 'Amoxicillin' : 'Ibuprofen',
        brand_name: isTarget ? 'TargetBrand' : 'OtherBrand',
      });
      const batch = makeTestBatch(i, product, {
        batch_number: `LOT-COMP-${String(i).padStart(2, '0')}`,
      });
      const balance = makeTestBalance(product, batch, {
        on_hand_qty_base: isTarget ? 5 : 100,
      });
      products.push(product);
      batches.push(batch);
      balances.push(balance);

      if (isTarget) {
        reorderRules.push({
          reorder_rule_id: makeUuid('8888', i),
          organization_id: ORGANIZATION_ID,
          branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
          product_id: product.product_id,
          reorder_point_base: 10,
          reorder_quantity_base: 50,
          max_quantity_base: 200,
          is_active: true,
          updated_at: '2026-01-01T00:00:00+00:00',
        });
      }
    }

    seedMockInventoryBalances(balances, { products, batches, reorderRules });

    const page1 = await listInventoryBalances({
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
      search: 'amoxicillin',
      stock_status: 'LOW_STOCK',
      page: 1,
      page_size: 25,
    });
    expect(page1.items).toHaveLength(25);
    expect(page1.page).toBe(1);
    expect(page1.page_size).toBe(25);
    expect(page1.total_count).toBe(30);
    expect(Math.ceil(page1.total_count / page1.page_size)).toBe(2);
    expect(page1.next_cursor).toBe('2');

    const page2 = await listInventoryBalances({
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
      search: 'amoxicillin',
      stock_status: 'LOW_STOCK',
      page: 2,
      page_size: 25,
    });
    expect(page2.items).toHaveLength(5);
    expect(page2.page).toBe(2);
    expect(page2.page_size).toBe(25);
    expect(page2.total_count).toBe(30);
    expect(Math.ceil(page2.total_count / page2.page_size)).toBe(2);
    expect(page2.next_cursor).toBeNull();
  });

  it('filters batches by search (batch_number, product name, product sku) and compacts pagination (30 matching out of 50 -> 25 + 5)', async () => {
    // Verify seeded MEDCARE batch search by batch_number, product name, and sku
    const byBatchNumber = await listInventoryBatches({
      search: 'medcare-pan',
    });
    expect(byBatchNumber.items.map((b) => b.batch_number)).toEqual([
      'MEDCARE-PAN-01',
    ]);

    const byProductName = await listInventoryBatches({
      search: 'vitamin d3',
    });
    expect(byProductName.items.map((b) => b.batch_number)).toEqual(['NON-LOT']);

    const byProductSku = await listInventoryBatches({
      search: 'med-aug-1000',
    });
    expect(byProductSku.items.map((b) => b.batch_number)).toEqual([
      'MEDCARE-LOT-EXP',
      'MEDCARE-LOT-2602',
      'MEDCARE-LOT-2601',
    ]);

    // Seed 50 batches where 30 match search & verify pagination compaction
    const products: Product[] = [];
    const batches: InventoryBatch[] = [];
    for (let i = 1; i <= 50; i += 1) {
      const isTarget = i <= 30;
      const product = makeTestProduct(i, {
        name: isTarget
          ? `BatchMatch Syrup ${String(i).padStart(2, '0')}`
          : `Unrelated Cream ${String(i).padStart(2, '0')}`,
        sku: isTarget
          ? `SKU-BM-${String(i).padStart(2, '0')}`
          : `SKU-OT-${String(i).padStart(2, '0')}`,
      });
      const batch = makeTestBatch(i, product, {
        batch_number: isTarget
          ? `LOT-MATCH-${String(i).padStart(2, '0')}`
          : `LOT-OTHER-${String(i).padStart(2, '0')}`,
        expires_on: utcDateOffset(100 + i),
      });
      products.push(product);
      batches.push(batch);
    }

    seedMockInventoryBatches(batches, { products });

    const page1 = await listInventoryBatches({
      search: 'lot-match',
      page: 1,
      page_size: 25,
    });
    expect(page1.items).toHaveLength(25);
    expect(page1.total_count).toBe(30);
    expect(Math.ceil(page1.total_count / page1.page_size)).toBe(2);
    expect(page1.next_cursor).toBe('2');

    const page2 = await listInventoryBatches({
      search: 'lot-match',
      page: 2,
      page_size: 25,
    });
    expect(page2.items).toHaveLength(5);
    expect(page2.total_count).toBe(30);
    expect(Math.ceil(page2.total_count / page2.page_size)).toBe(2);
    expect(page2.next_cursor).toBeNull();
  });
});

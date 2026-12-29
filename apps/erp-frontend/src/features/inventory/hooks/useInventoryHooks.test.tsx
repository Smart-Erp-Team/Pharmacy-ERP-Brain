/** @vitest-environment jsdom */
import { createElement, type ReactNode } from 'react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { act, cleanup, renderHook, waitFor } from '@testing-library/react';
import { http, HttpResponse } from 'msw';
import { setupServer } from 'msw/node';
import {
  afterAll,
  afterEach,
  beforeAll,
  beforeEach,
  describe,
  expect,
  it,
  vi,
} from 'vitest';
import inventoryBalanceFixture from '@contracts/fixtures/inventory-balance.json';
import { ApiClientError, apiClient } from '../../../lib/api/client';
import { DASHBOARD_OVERVIEW_QUERY_KEY } from '../../../lib/dashboardCache';
import {
  INVENTORY_BALANCES_KEY,
  INVENTORY_BATCHES_KEY,
  INVENTORY_CACHE_ROOT,
  INVENTORY_SUMMARY_KEY,
  INVENTORY_TRANSACTIONS_KEY,
  LOCAL_NODE_CACHE_ROOT,
  PRODUCT_BARCODES_KEY,
  invalidateInventoryAfterSalesMutation,
} from '../../../lib/inventoryCache';
import {
  INITIAL_BALANCES,
  INITIAL_BATCHES,
  INITIAL_LOCATIONS,
  INITIAL_TRANSACTIONS,
  inventoryHandlers,
  MOCK_BATCH_IDS,
  MOCK_BRANCH_IDS,
  MOCK_EMPLOYEE_IDS,
  MOCK_LOCATION_IDS,
  MOCK_PRODUCT_IDS,
  MOCK_PRODUCT_UOM_IDS,
  MOCK_TRANSACTION_IDS,
  ORGANIZATION_ID,
  resetMockInventory,
} from '../../../mocks/inventoryHandlers';
import type {
  CreateInventoryAdjustmentRequest,
  CreateInventoryLocationRequest,
  InventoryTxn,
} from '../../../types/api';
import {
  createInventoryAdjustment,
  createInventoryLocation,
  getInventorySummary,
  listInventoryBalances,
  listInventoryBatches,
  listInventoryLocations,
  listInventoryTransactions,
  patchInventoryLocation,
} from '../api/inventoryApi';
import { inventoryKeys } from './inventoryKeys';
import { getTxnStatusBadgeVariant } from './useLedgerHistoryState';
import {
  filterSelectableLots,
  formatLotOptionLabel,
  formatRoundedUnitCost,
  pickDefaultOpeningLocation,
  resolveScanAutoFillFromSummary,
} from './adjustmentLotHelpers';
import {
  useCreateInventoryAdjustmentMutation,
  useCreateInventoryLocationMutation,
  usePatchInventoryLocationMutation,
} from './useInventoryMutations';
import {
  useAllInventoryBatchesQuery,
  useAllInventoryLocationsQuery,
  useAllInventoryTransactionsQuery,
  useInventoryBalancesQuery,
  useInventoryBatchesQuery,
  useInventoryLocationsQuery,
  useInventorySummaryQuery,
  useInventoryTransactionsQuery,
  useReversalEligibility,
} from './useInventoryQueries';

const server = setupServer(...inventoryHandlers);

let activeQueryClient: QueryClient | null = null;

function createTestQueryClient(): QueryClient {
  const client = new QueryClient({
    defaultOptions: {
      queries: { retry: false, gcTime: Infinity },
      mutations: { retry: false },
    },
  });
  activeQueryClient = client;
  return client;
}

function createQueryWrapper(queryClient: QueryClient) {
  return function Wrapper({ children }: { children?: ReactNode }) {
    return createElement(
      QueryClientProvider,
      { client: queryClient },
      children
    );
  };
}

beforeAll(() => server.listen({ onUnhandledRequest: 'error' }));
beforeEach(() => {
  resetMockInventory();
});
afterEach(() => {
  server.resetHandlers();
  if (activeQueryClient) {
    activeQueryClient.clear();
    activeQueryClient = null;
  }
  cleanup();
  vi.restoreAllMocks();
});
afterAll(() => server.close());

describe('inventoryHandlers Stage 1 MEDCARE seed invariants', () => {
  it('exposes verbatim inventory-balance.json, DAMAGED location, FEFO/expired/NON-LOT batches, and POSTED ledger history', () => {
    expect(ORGANIZATION_ID).toBe('11111111-1111-4111-8111-111111111101');
    expect(INITIAL_LOCATIONS.map((loc) => loc.location_code)).toEqual([
      'MAIN-SELLABLE',
      'QUAR-01',
      'DMG-01',
      'SCRAP-01',
      'OLD-BIN',
      'ALX-SELL-01',
      'ALX-QUAR-01',
      'ALX-SCRAP-01',
    ]);
    expect(
      INITIAL_LOCATIONS.find(
        (loc) => loc.location_id === MOCK_LOCATION_IDS.DMG_01
      )
    ).toMatchObject({
      location_type: 'DAMAGED',
      is_sellable: false,
      is_active: true,
    });

    expect(INITIAL_BATCHES).toHaveLength(5);
    expect(INITIAL_BATCHES.map((batch) => batch.batch_number)).toEqual([
      'MEDCARE-LOT-2601',
      'MEDCARE-LOT-2602',
      'MEDCARE-LOT-EXP',
      'MEDCARE-PAN-01',
      'NON-LOT',
    ]);

    expect(INITIAL_BALANCES).toHaveLength(6);
    expect(INITIAL_BALANCES[0]).toEqual(inventoryBalanceFixture);

    expect(INITIAL_TRANSACTIONS).toHaveLength(3);
    expect(INITIAL_TRANSACTIONS.every((txn) => txn.status === 'POSTED')).toBe(
      true
    );
    expect(
      INITIAL_TRANSACTIONS.map((txn) => txn.created_by_employee_id)
    ).toEqual([
      MOCK_EMPLOYEE_IDS.EMP_002,
      MOCK_EMPLOYEE_IDS.EMP_001,
      MOCK_EMPLOYEE_IDS.EMP_002,
    ]);
  });
});

describe('inventoryApi and inventoryHandlers Stage 1 integration', () => {
  it('serializes snake_case query params, omits blank strings, encodes location IDs, and wraps malformed wire payloads as INVALID_RESPONSE', async () => {
    const requestedUrls: string[] = [];
    server.use(
      http.get('*/api/v1/inventory/locations', ({ request }) => {
        requestedUrls.push(request.url);
        return HttpResponse.json({
          items: [],
          page: 1,
          page_size: 10,
          total_count: 0,
          next_cursor: null,
        });
      }),
      http.patch('*/api/v1/inventory/locations/:id', ({ request }) => {
        requestedUrls.push(request.url);
        return HttpResponse.json(INITIAL_LOCATIONS[0]);
      }),
      http.get('*/api/v1/inventory/batches', ({ request }) => {
        requestedUrls.push(request.url);
        return HttpResponse.json({
          items: [],
          page: 1,
          page_size: 25,
          total_count: 0,
          next_cursor: null,
        });
      }),
      http.get('*/api/v1/inventory/balances', ({ request }) => {
        requestedUrls.push(request.url);
        return HttpResponse.json({
          items: [],
          page: 1,
          page_size: 25,
          total_count: 0,
          next_cursor: null,
        });
      }),
      http.get('*/api/v1/inventory/summary', ({ request }) => {
        requestedUrls.push(request.url);
        return HttpResponse.json({
          organization_id: ORGANIZATION_ID,
          branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
          product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
          base_uom_code: 'TAB',
          total_on_hand_qty_base: 0,
          total_available_qty_base: 0,
          weighted_average_unit_cost_base: 0,
          locations_and_lots: [],
        });
      }),
      http.get('*/api/v1/inventory/transactions', ({ request }) => {
        requestedUrls.push(request.url);
        return HttpResponse.json({
          items: [],
          page: 2,
          page_size: 15,
          total_count: 0,
          next_cursor: null,
        });
      })
    );

    await listInventoryLocations({
      branch_id: ` ${MOCK_BRANCH_IDS.DOWNTOWN} `,
      is_sellable: true,
      include_inactive: false,
      page: 1,
      page_size: 10,
    });
    await patchInventoryLocation(
      ' loc/1 ',
      { name: 'Updated Shelf' },
      { idempotencyKey: 'patch-loc-key-1' }
    );
    await listInventoryBatches({
      product_id: '   ',
      status: 'AVAILABLE',
      expiring_before: ' ',
      search: '   ',
    });
    await listInventoryBalances({
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
      product_id: ' ',
      location_id: '',
      batch_id: '  ',
      search: '  ',
    });
    await getInventorySummary({
      branch_id: ` ${MOCK_BRANCH_IDS.DOWNTOWN} `,
      product_id: ` ${MOCK_PRODUCT_IDS.AUGMENTIN_1G} `,
    });
    await listInventoryTransactions({
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
      type: 'ADJUSTMENT_IN',
      product_id: '  ',
      from_date: ' ',
      to_date: '',
      page: 2,
      page_size: 15,
    });
    await listInventoryBatches({
      search: '  MEDCARE-LOT  ',
    });
    await listInventoryBalances({
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
      search: '  amoxicillin  ',
      stock_status: 'LOW_STOCK',
    });

    expect(requestedUrls).toHaveLength(8);

    const locUrl = new URL(requestedUrls[0] ?? '');
    expect(locUrl.searchParams.get('branch_id')).toBe(MOCK_BRANCH_IDS.DOWNTOWN);
    expect(locUrl.searchParams.get('is_sellable')).toBe('true');
    expect(locUrl.searchParams.get('include_inactive')).toBe('false');
    expect(locUrl.searchParams.get('page_size')).toBe('10');

    expect(new URL(requestedUrls[1] ?? '').pathname).toBe(
      '/api/v1/inventory/locations/loc%2F1'
    );

    const batchUrl = new URL(requestedUrls[2] ?? '');
    expect(batchUrl.searchParams.get('status')).toBe('AVAILABLE');
    expect(batchUrl.searchParams.has('product_id')).toBe(false);
    expect(batchUrl.searchParams.has('expiring_before')).toBe(false);
    expect(batchUrl.searchParams.has('search')).toBe(false);

    const balUrl = new URL(requestedUrls[3] ?? '');
    expect(balUrl.searchParams.get('branch_id')).toBe(MOCK_BRANCH_IDS.DOWNTOWN);
    expect(balUrl.searchParams.has('product_id')).toBe(false);
    expect(balUrl.searchParams.has('location_id')).toBe(false);
    expect(balUrl.searchParams.has('batch_id')).toBe(false);
    expect(balUrl.searchParams.has('search')).toBe(false);
    expect(balUrl.searchParams.has('stock_status')).toBe(false);

    const summaryUrl = new URL(requestedUrls[4] ?? '');
    expect(summaryUrl.searchParams.get('branch_id')).toBe(
      MOCK_BRANCH_IDS.DOWNTOWN
    );
    expect(summaryUrl.searchParams.get('product_id')).toBe(
      MOCK_PRODUCT_IDS.AUGMENTIN_1G
    );

    const txnUrl = new URL(requestedUrls[5] ?? '');
    expect(txnUrl.searchParams.get('type')).toBe('ADJUSTMENT_IN');
    expect(txnUrl.searchParams.get('page')).toBe('2');
    expect(txnUrl.searchParams.has('from_date')).toBe(false);
    expect(txnUrl.searchParams.has('to_date')).toBe(false);

    const batchSearchUrl = new URL(requestedUrls[6] ?? '');
    expect(batchSearchUrl.searchParams.get('search')).toBe('MEDCARE-LOT');

    const balFilterUrl = new URL(requestedUrls[7] ?? '');
    expect(balFilterUrl.searchParams.get('search')).toBe('amoxicillin');
    expect(balFilterUrl.searchParams.get('stock_status')).toBe('LOW_STOCK');

    // Reject legacy string decimals on wire with INVALID_RESPONSE
    server.use(
      http.get('*/api/v1/inventory/balances', () =>
        HttpResponse.json({
          items: [{ ...inventoryBalanceFixture, on_hand_qty_base: '280.0000' }],
          page: 1,
          page_size: 25,
          total_count: 1,
          next_cursor: null,
        })
      )
    );
    await expect(
      listInventoryBalances({ branch_id: MOCK_BRANCH_IDS.DOWNTOWN })
    ).rejects.toMatchObject({ code: 'INVALID_RESPONSE' });
  });

  it('lists, creates, and patches locations (including DAMAGED), enforces mandatory branch_id & Idempotency-Key, enforces sellability rules, and updates balance availability', async () => {
    await expect(
      listInventoryLocations({ branch_id: '   ' })
    ).rejects.toThrowError('branch_id is required.');
    await expect(listInventoryBalances({ branch_id: '' })).rejects.toThrowError(
      'branch_id is required.'
    );
    await expect(
      listInventoryTransactions({ branch_id: '  ' })
    ).rejects.toThrowError('branch_id is required.');

    await expect(apiClient.get('/inventory/locations')).rejects.toMatchObject({
      status: 422,
      code: 'VALIDATION_ERROR',
      details: [{ field: 'branch_id', issue: expect.any(String) }],
    });

    for (const writeEndpoint of [
      { method: 'POST', url: 'http://localhost/api/v1/inventory/locations' },
      {
        method: 'PATCH',
        url: `http://localhost/api/v1/inventory/locations/${MOCK_LOCATION_IDS.MAIN_SELLABLE}`,
      },
      { method: 'POST', url: 'http://localhost/api/v1/inventory/adjustments' },
    ]) {
      const noIdempotencyRes = await fetch(writeEndpoint.url, {
        method: writeEndpoint.method,
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({}),
      });
      expect(noIdempotencyRes.status).toBe(400);
      const errBody: unknown = await noIdempotencyRes.json();
      expect(errBody).toMatchObject({
        error: { code: 'MALFORMED_REQUEST' },
      });
    }

    const dtActive = await listInventoryLocations({
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
    });
    expect(dtActive.items).toHaveLength(4);
    expect(dtActive.total_count).toBe(4);
    expect(dtActive.items.map((loc) => loc.location_type)).toEqual([
      'SELLABLE',
      'QUARANTINE',
      'DAMAGED',
      'SCRAP',
    ]);

    const dtAll = await listInventoryLocations({
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
      include_inactive: true,
    });
    expect(dtAll.items).toHaveLength(5);
    expect(dtAll.items.some((loc) => loc.location_code === 'OLD-BIN')).toBe(
      true
    );

    const dtSellable = await listInventoryLocations({
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
      is_sellable: true,
    });
    expect(dtSellable.items.map((loc) => loc.location_code)).toEqual([
      'MAIN-SELLABLE',
    ]);

    // Reject non-SELLABLE location marked as is_sellable: true
    await expect(
      createInventoryLocation({
        branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
        location_code: 'DMG-BAD',
        name: 'Invalid Sellable Damaged Bay',
        location_type: 'DAMAGED',
        is_sellable: true,
      })
    ).rejects.toMatchObject({
      status: 422,
      code: 'VALIDATION_ERROR',
      details: [{ field: 'is_sellable', issue: expect.any(String) }],
    });

    const createdDamaged = await createInventoryLocation({
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
      location_code: 'DMG-02',
      name: 'Secondary Damaged Cage',
      location_type: 'DAMAGED',
      is_sellable: false,
    });
    expect(createdDamaged.location_type).toBe('DAMAGED');
    expect(createdDamaged.is_sellable).toBe(false);
    expect(createdDamaged.is_active).toBe(true);

    // Duplicate location_code in same branch -> 409 CONFLICT
    await expect(
      createInventoryLocation({
        branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
        location_code: 'main-sellable',
        name: 'Duplicate Main Shelf',
        location_type: 'SELLABLE',
        is_sellable: true,
      })
    ).rejects.toMatchObject({
      status: 409,
      code: 'CONFLICT',
      details: [{ field: 'location_code', issue: expect.any(String) }],
    });

    // Reject PATCH setting is_sellable: true on DAMAGED location
    await expect(
      patchInventoryLocation(MOCK_LOCATION_IDS.DMG_01, { is_sellable: true })
    ).rejects.toMatchObject({
      status: 422,
      code: 'VALIDATION_ERROR',
      details: [{ field: 'is_sellable', issue: expect.any(String) }],
    });

    // Toggling MAIN-SELLABLE to is_sellable: false sets derived available_qty_base to 0 while keeping location_code immutable
    const rawPatched = await apiClient.patch(
      `/inventory/locations/${MOCK_LOCATION_IDS.MAIN_SELLABLE}`,
      {
        location_code: 'IGNORED-CODE',
        name: 'Downtown Main Shelf (Hold)',
        is_sellable: false,
      }
    );
    expect(rawPatched.data).toMatchObject({
      location_code: 'MAIN-SELLABLE',
      name: 'Downtown Main Shelf (Hold)',
      is_sellable: false,
    });

    const heldSummary = await getInventorySummary({
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
      product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
    });
    expect(heldSummary.total_on_hand_qty_base).toBe(400);
    expect(heldSummary.total_available_qty_base).toBe(0);

    const restored = await patchInventoryLocation(
      MOCK_LOCATION_IDS.MAIN_SELLABLE,
      {
        name: 'Downtown Main Dispensary Shelf',
        is_sellable: true,
        is_active: true,
      }
    );
    expect(restored.is_sellable).toBe(true);
  });

  it('serves org-scoped batches in FEFO order and computes InventorySummary aggregates and error responses', async () => {
    const allBatches = await listInventoryBatches();
    expect(allBatches.items.map((b) => b.batch_number)).toEqual([
      'MEDCARE-LOT-EXP',
      'MEDCARE-LOT-2602',
      'MEDCARE-PAN-01',
      'MEDCARE-LOT-2601',
      'NON-LOT',
    ]);

    const augAvailable = await listInventoryBatches({
      product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
      status: 'AVAILABLE',
    });
    expect(augAvailable.items.map((b) => b.batch_number)).toEqual([
      'MEDCARE-LOT-2602',
      'MEDCARE-LOT-2601',
    ]);

    const expiringSoon = await listInventoryBatches({
      expiring_before: '2026-12-31',
    });
    expect(expiringSoon.items.map((b) => b.batch_number)).toEqual([
      'MEDCARE-LOT-EXP',
      'MEDCARE-LOT-2602',
    ]);

    const summary = await getInventorySummary({
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
      product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
    });
    expect(summary).toMatchObject({
      organization_id: ORGANIZATION_ID,
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
      product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
      base_uom_code: 'TAB',
      total_on_hand_qty_base: 400,
      total_available_qty_base: 350,
      weighted_average_unit_cost_base: 7.13,
    });
    expect(summary.locations_and_lots.map((b) => b.batch_number)).toEqual([
      'MEDCARE-LOT-EXP',
      'MEDCARE-LOT-2602',
      'MEDCARE-LOT-2601',
    ]);

    // Known product with zero stock in Alexandria returns 0s and empty locations_and_lots
    const zeroSummary = await getInventorySummary({
      branch_id: MOCK_BRANCH_IDS.ALEXANDRIA,
      product_id: MOCK_PRODUCT_IDS.PANADOL_EXTRA,
    });
    expect(zeroSummary.total_on_hand_qty_base).toBe(0);
    expect(zeroSummary.weighted_average_unit_cost_base).toBe(0);
    expect(zeroSummary.locations_and_lots).toEqual([]);

    // Missing identifiers fail locally; valid unknown identifiers reach the server.
    await expect(
      getInventorySummary({
        branch_id: '',
        product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
      })
    ).rejects.toThrow('branch_id is required');

    await expect(
      getInventorySummary({
        branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
        product_id: '99999999-9999-4999-8999-999999999999',
      })
    ).rejects.toMatchObject({ status: 404, code: 'NOT_FOUND' });
  });

  it('executes atomic POST /inventory/adjustments for OPENING_BALANCE, ADJUSTMENT_IN (UOM conversion), EXPIRY_POLICY_VIOLATION, ADJUSTMENT_OUT (409 OUT_OF_STOCK), and REVERSAL', async () => {
    // 1. OPENING_BALANCE for a brand-new batch succeeds once, then rejects repeat with 409 INVALID_STATE_TRANSITION
    const openingTxn = await createInventoryAdjustment({
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
      transaction_type: 'OPENING_BALANCE',
      reason_code: 'NEW_LOT_OPENING',
      note: 'Initial count for new Panadol lot',
      reverses_inventory_txn_id: null,
      lines: [
        {
          product_id: MOCK_PRODUCT_IDS.PANADOL_EXTRA,
          product_uom_id: MOCK_PRODUCT_UOM_IDS.PANADOL_BOX,
          location_id: MOCK_LOCATION_IDS.QUAR_01,
          batch_number: 'MEDCARE-PAN-OPEN-01',
          manufactured_on: '2026-06-01',
          expires_on: '2028-06-01',
          entered_qty: 5,
          unit_cost_entered: 48,
        },
      ],
    });
    expect(openingTxn.status).toBe('POSTED');
    expect(openingTxn.lines[0]).toMatchObject({
      product_uom_id: MOCK_PRODUCT_UOM_IDS.PANADOL_TAB,
      batch_number: 'MEDCARE-PAN-OPEN-01',
      entered_qty: 120,
      conversion_snapshot: 1,
      quantity_delta_base: 120,
      unit_cost_base: 2,
    });

    await expect(
      createInventoryAdjustment({
        branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
        transaction_type: 'OPENING_BALANCE',
        reason_code: 'DUPLICATE_OPENING',
        note: null,
        reverses_inventory_txn_id: null,
        lines: [
          {
            product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
            product_uom_id: MOCK_PRODUCT_UOM_IDS.AUGMENTIN_TAB,
            location_id: MOCK_LOCATION_IDS.MAIN_SELLABLE,
            batch_number: 'MEDCARE-LOT-2601',
            manufactured_on: '2026-01-10',
            expires_on: '2027-07-31',
            entered_qty: 10,
            unit_cost_entered: 7.2,
          },
        ],
      })
    ).rejects.toMatchObject({
      status: 409,
      code: 'INVALID_STATE_TRANSITION',
    });

    // 2. Expired batch into sellable location -> 422 EXPIRY_POLICY_VIOLATION
    await expect(
      createInventoryAdjustment({
        branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
        transaction_type: 'ADJUSTMENT_IN',
        reason_code: 'BAD_RECEIVE',
        note: null,
        reverses_inventory_txn_id: null,
        lines: [
          {
            product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
            product_uom_id: MOCK_PRODUCT_UOM_IDS.AUGMENTIN_TAB,
            location_id: MOCK_LOCATION_IDS.MAIN_SELLABLE,
            batch_number: 'MEDCARE-LOT-EXP',
            manufactured_on: null,
            expires_on: '2025-06-01',
            entered_qty: 10,
            unit_cost_entered: 6.5,
          },
        ],
      })
    ).rejects.toMatchObject({
      status: 422,
      code: 'EXPIRY_POLICY_VIOLATION',
    });

    // 3. ADJUSTMENT_IN with Box of 14 UOM (2 boxes @ 112/box -> 28 tabs @ 8.0/tab) + NON-LOT Vitamin D3
    const adjIn = await createInventoryAdjustment({
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
      transaction_type: 'ADJUSTMENT_IN',
      reason_code: 'CYCLE_SURPLUS',
      note: 'Found 2 unopened boxes and 5 Vitamin D3 bottles',
      reverses_inventory_txn_id: null,
      lines: [
        {
          product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
          product_uom_id: MOCK_PRODUCT_UOM_IDS.AUGMENTIN_BOX,
          location_id: MOCK_LOCATION_IDS.MAIN_SELLABLE,
          batch_number: 'MEDCARE-LOT-2601',
          manufactured_on: null,
          expires_on: null,
          entered_qty: 2,
          unit_cost_entered: 112,
        },
        {
          product_id: MOCK_PRODUCT_IDS.VITAMIN_D3,
          product_uom_id: MOCK_PRODUCT_UOM_IDS.VITAMIN_D3_BOTTLE,
          location_id: MOCK_LOCATION_IDS.MAIN_SELLABLE,
          batch_number: null,
          manufactured_on: null,
          expires_on: null,
          entered_qty: 5,
          unit_cost_entered: 65,
        },
      ],
    });
    expect(adjIn.lines[0]).toMatchObject({
      product_uom_id: MOCK_PRODUCT_UOM_IDS.AUGMENTIN_TAB,
      entered_qty: 28,
      conversion_snapshot: 1,
      quantity_delta_base: 28,
      unit_cost_base: 8,
    });
    expect(adjIn.lines[1]).toMatchObject({
      batch_number: 'NON-LOT',
      quantity_delta_base: 5,
    });

    // Balance on MEDCARE-LOT-2601 was 280 @ 7.2 (row_version 3) -> + 28 @ 8.0 = 308 @ 7.2727 (row_version 4)
    const updatedLot2601 = await listInventoryBalances({
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
      location_id: MOCK_LOCATION_IDS.MAIN_SELLABLE,
      batch_id: MOCK_BATCH_IDS.MEDCARE_LOT_2601,
    });
    expect(updatedLot2601.items[0]).toMatchObject({
      on_hand_qty_base: 308,
      available_qty_base: 308,
      average_unit_cost: 7.2727,
      row_version: 4,
    });

    // 4. ADJUSTMENT_OUT exceeding on_hand_qty_base -> 409 OUT_OF_STOCK without mutating state
    await expect(
      createInventoryAdjustment({
        branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
        transaction_type: 'ADJUSTMENT_OUT',
        reason_code: 'SHRINKAGE',
        note: null,
        reverses_inventory_txn_id: null,
        lines: [
          {
            product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
            product_uom_id: MOCK_PRODUCT_UOM_IDS.AUGMENTIN_TAB,
            location_id: MOCK_LOCATION_IDS.MAIN_SELLABLE,
            batch_number: 'MEDCARE-LOT-2601',
            manufactured_on: null,
            expires_on: null,
            entered_qty: 1000,
            unit_cost_entered: null,
          },
        ],
      })
    ).rejects.toMatchObject({
      status: 409,
      code: 'OUT_OF_STOCK',
      details: [{ field: 'lines[0].entered_qty', issue: expect.any(String) }],
    });

    // Valid ADJUSTMENT_OUT subtracts 8 tabs at current average_unit_cost (7.2727) -> 300 on hand, row_version 5
    const adjOut = await createInventoryAdjustment({
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
      transaction_type: 'ADJUSTMENT_OUT',
      reason_code: 'DAMAGED_TABS',
      note: null,
      reverses_inventory_txn_id: null,
      lines: [
        {
          product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
          product_uom_id: MOCK_PRODUCT_UOM_IDS.AUGMENTIN_TAB,
          location_id: MOCK_LOCATION_IDS.MAIN_SELLABLE,
          batch_number: 'MEDCARE-LOT-2601',
          manufactured_on: null,
          expires_on: null,
          entered_qty: 8,
          unit_cost_entered: null,
        },
      ],
    });
    expect(adjOut.lines[0]).toMatchObject({
      quantity_delta_base: -8,
      unit_cost_base: 7.2727,
    });

    // 5. REVERSAL of seeded DOWNTOWN_ADJUSTMENT_IN negates lines and blocks second reversal with 409 INVALID_STATE_TRANSITION
    const reversal = await createInventoryAdjustment({
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
      transaction_type: 'REVERSAL',
      reason_code: 'POSTED_IN_ERROR',
      note: 'Reversing seeded surplus',
      reverses_inventory_txn_id: MOCK_TRANSACTION_IDS.DOWNTOWN_ADJUSTMENT_IN,
      lines: null,
    });
    expect(reversal.status).toBe('POSTED');
    expect(reversal.reverses_inventory_txn_id).toBe(
      MOCK_TRANSACTION_IDS.DOWNTOWN_ADJUSTMENT_IN
    );
    expect(reversal.lines.map((l) => l.quantity_delta_base)).toEqual([
      -48, -70,
    ]);

    await expect(
      createInventoryAdjustment({
        branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
        transaction_type: 'REVERSAL',
        reason_code: 'DOUBLE_REVERSAL',
        note: null,
        reverses_inventory_txn_id: MOCK_TRANSACTION_IDS.DOWNTOWN_ADJUSTMENT_IN,
        lines: null,
      })
    ).rejects.toMatchObject({
      status: 409,
      code: 'INVALID_STATE_TRANSITION',
    });

    const reversalHistory = await listInventoryTransactions({
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
      type: 'REVERSAL',
      from_date: '2026-01-01',
    });
    expect(reversalHistory.items).toHaveLength(1);
    expect(reversalHistory.items[0]?.inventory_txn_id).toBe(
      reversal.inventory_txn_id
    );
  });
});

describe('useInventoryQueries hooks', () => {
  it('guards blank/null/undefined branch_id and product_id via enabled and fetches single-page and all-pages Stage 1 queries', async () => {
    const queryClient = createTestQueryClient();
    const wrapper = createQueryWrapper(queryClient);

    const { result: idleHooks } = renderHook(
      () => ({
        locsBlank: useInventoryLocationsQuery({ branch_id: '   ' }),
        allLocsBlank: useAllInventoryLocationsQuery({ branch_id: '' }),
        batchesDisabled: useInventoryBatchesQuery({}, { enabled: false }),
        allBatchesDisabled: useAllInventoryBatchesQuery({}, { enabled: false }),
        balancesBlank: useInventoryBalancesQuery({ branch_id: '' }),
        summaryNoBranch: useInventorySummaryQuery({
          branch_id: null,
          product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
        }),
        summaryNoProduct: useInventorySummaryQuery({
          branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
          product_id: '  ',
        }),
        txnsBlank: useInventoryTransactionsQuery({ branch_id: ' ' }),
        allTxnsBlank: useAllInventoryTransactionsQuery({
          branch_id: '',
        }),
      }),
      { wrapper }
    );

    expect(idleHooks.current.locsBlank.fetchStatus).toBe('idle');
    expect(idleHooks.current.allLocsBlank.fetchStatus).toBe('idle');
    expect(idleHooks.current.batchesDisabled.fetchStatus).toBe('idle');
    expect(idleHooks.current.allBatchesDisabled.fetchStatus).toBe('idle');
    expect(idleHooks.current.balancesBlank.fetchStatus).toBe('idle');
    expect(idleHooks.current.summaryNoBranch.fetchStatus).toBe('idle');
    expect(idleHooks.current.summaryNoProduct.fetchStatus).toBe('idle');
    expect(idleHooks.current.txnsBlank.fetchStatus).toBe('idle');
    expect(idleHooks.current.allTxnsBlank.fetchStatus).toBe('idle');

    const { result: liveHooks } = renderHook(
      () => ({
        locations: useInventoryLocationsQuery({
          branch_id: ` ${MOCK_BRANCH_IDS.DOWNTOWN} `,
        }),
        allLocations: useAllInventoryLocationsQuery({
          branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
          include_inactive: true,
        }),
        batches: useInventoryBatchesQuery({
          product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
        }),
        allBatches: useAllInventoryBatchesQuery(),
        balances: useInventoryBalancesQuery({
          branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
        }),
        summary: useInventorySummaryQuery({
          branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
          product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
        }),
        transactions: useInventoryTransactionsQuery({
          branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
        }),
        allTransactions: useAllInventoryTransactionsQuery({
          branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
        }),
      }),
      { wrapper }
    );

    await waitFor(() => {
      expect(liveHooks.current.locations.isSuccess).toBe(true);
      expect(liveHooks.current.allLocations.isSuccess).toBe(true);
      expect(liveHooks.current.batches.isSuccess).toBe(true);
      expect(liveHooks.current.allBatches.isSuccess).toBe(true);
      expect(liveHooks.current.balances.isSuccess).toBe(true);
      expect(liveHooks.current.summary.isSuccess).toBe(true);
      expect(liveHooks.current.transactions.isSuccess).toBe(true);
      expect(liveHooks.current.allTransactions.isSuccess).toBe(true);
    });

    expect(liveHooks.current.locations.data?.items).toHaveLength(4);
    expect(liveHooks.current.allLocations.data).toHaveLength(5);
    expect(liveHooks.current.batches.data?.items).toHaveLength(3);
    expect(liveHooks.current.allBatches.data).toHaveLength(5);
    expect(liveHooks.current.balances.data?.items).toHaveLength(5);
    expect(liveHooks.current.summary.data?.total_on_hand_qty_base).toBe(400);
    expect(liveHooks.current.summary.data?.total_available_qty_base).toBe(350);
    expect(liveHooks.current.transactions.data?.items).toHaveLength(2);
    expect(liveHooks.current.allTransactions.data).toHaveLength(2);
  });

  it('keeps placeholder data across same-branch page changes and clears immediately on branch switch for locations and balances queries', async () => {
    const queryClient = createTestQueryClient();
    const wrapper = createQueryWrapper(queryClient);

    let resolveLocPage2!: () => void;
    let resolveBalPage2!: () => void;
    let resolveLocAlx!: () => void;
    let resolveBalAlx!: () => void;
    const locPage2Gate = new Promise<void>((r) => {
      resolveLocPage2 = r;
    });
    const balPage2Gate = new Promise<void>((r) => {
      resolveBalPage2 = r;
    });
    const locAlxGate = new Promise<void>((r) => {
      resolveLocAlx = r;
    });
    const balAlxGate = new Promise<void>((r) => {
      resolveBalAlx = r;
    });

    server.use(
      http.get('*/api/v1/inventory/locations', async ({ request }) => {
        const url = new URL(request.url);
        const branchId = url.searchParams.get('branch_id');
        const page = url.searchParams.get('page') ?? '1';
        if (branchId === MOCK_BRANCH_IDS.ALEXANDRIA) {
          await locAlxGate;
          return undefined;
        }
        if (page === '2') {
          await locPage2Gate;
          return HttpResponse.json({
            items: [INITIAL_LOCATIONS[1]],
            page: 2,
            page_size: 1,
            total_count: 2,
            next_cursor: null,
          });
        }
        return HttpResponse.json({
          items: [INITIAL_LOCATIONS[0]],
          page: 1,
          page_size: 1,
          total_count: 2,
          next_cursor: '2',
        });
      }),
      http.get('*/api/v1/inventory/balances', async ({ request }) => {
        const url = new URL(request.url);
        const branchId = url.searchParams.get('branch_id');
        const page = url.searchParams.get('page') ?? '1';
        if (branchId === MOCK_BRANCH_IDS.ALEXANDRIA) {
          await balAlxGate;
          return undefined;
        }
        if (page === '2') {
          await balPage2Gate;
          return HttpResponse.json({
            items: [INITIAL_BALANCES[1]],
            page: 2,
            page_size: 1,
            total_count: 2,
            next_cursor: null,
          });
        }
        return HttpResponse.json({
          items: [INITIAL_BALANCES[0]],
          page: 1,
          page_size: 1,
          total_count: 2,
          next_cursor: '2',
        });
      })
    );

    const initialProps: { branchId: string; page: number } = {
      branchId: MOCK_BRANCH_IDS.DOWNTOWN,
      page: 1,
    };
    const { result, rerender } = renderHook(
      ({ branchId, page }: { branchId: string; page: number }) => ({
        locations: useInventoryLocationsQuery({
          branch_id: branchId,
          page,
          page_size: 1,
        }),
        balances: useInventoryBalancesQuery({
          branch_id: branchId,
          page,
          page_size: 1,
        }),
      }),
      {
        wrapper,
        initialProps,
      }
    );

    await waitFor(() => {
      expect(result.current.locations.isSuccess).toBe(true);
      expect(result.current.balances.isSuccess).toBe(true);
    });
    expect(result.current.locations.data?.items[0]?.location_code).toBe(
      INITIAL_LOCATIONS[0].location_code
    );
    expect(result.current.balances.data?.items[0]?.batch_number).toBe(
      INITIAL_BALANCES[0].batch_number
    );

    rerender({ branchId: MOCK_BRANCH_IDS.DOWNTOWN, page: 2 });
    expect(result.current.locations.isPlaceholderData).toBe(true);
    expect(result.current.locations.data?.items[0]?.location_code).toBe(
      INITIAL_LOCATIONS[0].location_code
    );
    expect(result.current.balances.isPlaceholderData).toBe(true);
    expect(result.current.balances.data?.items[0]?.batch_number).toBe(
      INITIAL_BALANCES[0].batch_number
    );

    resolveLocPage2();
    resolveBalPage2();
    await waitFor(() => {
      expect(result.current.locations.isPlaceholderData).toBe(false);
      expect(result.current.balances.isPlaceholderData).toBe(false);
    });
    expect(result.current.locations.data?.items[0]?.location_code).toBe(
      INITIAL_LOCATIONS[1].location_code
    );

    rerender({ branchId: MOCK_BRANCH_IDS.ALEXANDRIA, page: 1 });
    expect(result.current.locations.isPlaceholderData).toBe(false);
    expect(result.current.locations.data).toBeUndefined();
    expect(result.current.balances.isPlaceholderData).toBe(false);
    expect(result.current.balances.data).toBeUndefined();

    resolveLocAlx();
    resolveBalAlx();
    await waitFor(() => {
      expect(result.current.locations.isSuccess).toBe(true);
      expect(result.current.balances.isSuccess).toBe(true);
    });
  });
});

describe('useInventoryMutations hooks', () => {
  it('stabilizes Idempotency-Key across retries and re-renders, rotates on payload change, clears on success, and invalidates Stage 1 inventoryKeys', async () => {
    const queryClient = createTestQueryClient();
    const wrapper = createQueryWrapper(queryClient);
    const invalidateSpy = vi.spyOn(queryClient, 'invalidateQueries');

    const keysByOp: {
      createLoc: Array<string | null>;
      patchLoc: Array<string | null>;
      createAdj: Array<string | null>;
    } = {
      createLoc: [],
      patchLoc: [],
      createAdj: [],
    };

    const failOnce: Record<keyof typeof keysByOp, boolean> = {
      createLoc: true,
      patchLoc: true,
      createAdj: true,
    };

    function serverFailure(message: string) {
      return HttpResponse.json(
        {
          error: {
            code: 'INTERNAL_SERVER_ERROR',
            message,
            details: [],
            trace_id: 'tr-500',
          },
        },
        { status: 500 }
      );
    }

    server.use(
      http.post('*/api/v1/inventory/locations', ({ request }) => {
        keysByOp.createLoc.push(request.headers.get('Idempotency-Key'));
        if (failOnce.createLoc) {
          failOnce.createLoc = false;
          return serverFailure('Temporary create location failure');
        }
        return HttpResponse.json(INITIAL_LOCATIONS[0], { status: 201 });
      }),
      http.patch('*/api/v1/inventory/locations/:id', ({ request }) => {
        keysByOp.patchLoc.push(request.headers.get('Idempotency-Key'));
        if (failOnce.patchLoc) {
          failOnce.patchLoc = false;
          return serverFailure('Temporary patch location failure');
        }
        return HttpResponse.json(INITIAL_LOCATIONS[0], { status: 200 });
      }),
      http.post('*/api/v1/inventory/adjustments', ({ request }) => {
        keysByOp.createAdj.push(request.headers.get('Idempotency-Key'));
        if (failOnce.createAdj) {
          failOnce.createAdj = false;
          return serverFailure('Temporary post adjustment failure');
        }
        const savedTxn: InventoryTxn = INITIAL_TRANSACTIONS[0] ?? {
          inventory_txn_id: MOCK_TRANSACTION_IDS.DOWNTOWN_ADJUSTMENT_IN,
          organization_id: ORGANIZATION_ID,
          branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
          transaction_no: 'TXN-2026-000002',
          transaction_type: 'ADJUSTMENT_IN',
          status: 'POSTED',
          reason_code: 'CYCLE_COUNT_SURPLUS',
          note: null,
          idempotency_key: 'idemp-1',
          created_by_employee_id: MOCK_EMPLOYEE_IDS.EMP_001,
          reverses_inventory_txn_id: null,
          posted_at: '2026-11-25T10:30:00+00:00',
          lines: [],
        };
        return HttpResponse.json(savedTxn, { status: 201 });
      })
    );

    // 1. Create Location + verify key stability across rerender()
    const { result: createLocHook, rerender: rerenderCreateLoc } = renderHook(
      () => useCreateInventoryLocationMutation(),
      { wrapper }
    );
    const locPayload: CreateInventoryLocationRequest = {
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
      location_code: 'DT-COLD-01',
      name: 'Downtown Cold Chain Fridge',
      location_type: 'SELLABLE',
      is_sellable: true,
    };

    await act(async () => {
      await expect(
        createLocHook.current.mutateAsync({ payload: locPayload })
      ).rejects.toBeInstanceOf(ApiClientError);
    });
    rerenderCreateLoc();
    await act(async () => {
      await createLocHook.current.mutateAsync({ payload: { ...locPayload } });
    });
    await act(async () => {
      await createLocHook.current.mutateAsync({ payload: locPayload });
    });

    expect(keysByOp.createLoc).toHaveLength(3);
    expect(keysByOp.createLoc[0]).toBe(keysByOp.createLoc[1]);
    expect(keysByOp.createLoc[2]).not.toBe(keysByOp.createLoc[1]);
    expect(invalidateSpy).toHaveBeenCalledWith({
      queryKey: inventoryKeys.locationLists(),
    });

    // 2. Patch Location + rotate after failure when payload changes
    invalidateSpy.mockClear();
    const { result: patchLocHook } = renderHook(
      () => usePatchInventoryLocationMutation(),
      { wrapper }
    );
    await act(async () => {
      await expect(
        patchLocHook.current.mutateAsync({
          locationId: MOCK_LOCATION_IDS.MAIN_SELLABLE,
          payload: { name: 'Main Shelf A' },
        })
      ).rejects.toBeInstanceOf(ApiClientError);
    });
    await act(async () => {
      await patchLocHook.current.mutateAsync({
        locationId: MOCK_LOCATION_IDS.MAIN_SELLABLE,
        payload: { name: 'Main Shelf B' },
      });
    });

    expect(keysByOp.patchLoc).toHaveLength(2);
    expect(keysByOp.patchLoc[1]).not.toBe(keysByOp.patchLoc[0]);
    expect(invalidateSpy).toHaveBeenCalledWith({
      queryKey: inventoryKeys.locationLists(),
    });
    expect(invalidateSpy).toHaveBeenCalledWith({
      queryKey: inventoryKeys.balanceLists(),
    });
    expect(invalidateSpy).toHaveBeenCalledWith({
      queryKey: inventoryKeys.summaries(),
    });

    // 3. Create Adjustment + invalidates balanceLists, batchLists, summaries, transactionLists
    invalidateSpy.mockClear();
    const { result: createAdjHook, rerender: rerenderCreateAdj } = renderHook(
      () => useCreateInventoryAdjustmentMutation(),
      { wrapper }
    );
    const adjPayload: CreateInventoryAdjustmentRequest = {
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
      transaction_type: 'ADJUSTMENT_IN',
      reason_code: 'CYCLE_COUNT',
      note: null,
      reverses_inventory_txn_id: null,
      lines: [
        {
          product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
          product_uom_id: MOCK_PRODUCT_UOM_IDS.AUGMENTIN_TAB,
          location_id: MOCK_LOCATION_IDS.MAIN_SELLABLE,
          batch_number: 'MEDCARE-LOT-2601',
          manufactured_on: null,
          expires_on: null,
          entered_qty: 10,
          unit_cost_entered: 7.2,
        },
      ],
    };

    await act(async () => {
      await expect(
        createAdjHook.current.mutateAsync({ payload: adjPayload })
      ).rejects.toBeInstanceOf(ApiClientError);
    });
    rerenderCreateAdj();
    await act(async () => {
      await createAdjHook.current.mutateAsync({ payload: adjPayload });
    });

    expect(keysByOp.createAdj).toHaveLength(2);
    expect(keysByOp.createAdj[0]).toBe(keysByOp.createAdj[1]);
    expect(invalidateSpy).toHaveBeenCalledWith({
      queryKey: INVENTORY_BALANCES_KEY,
    });
    expect(invalidateSpy).toHaveBeenCalledWith({
      queryKey: INVENTORY_BATCHES_KEY,
    });
    expect(invalidateSpy).toHaveBeenCalledWith({
      queryKey: INVENTORY_SUMMARY_KEY,
    });
    expect(invalidateSpy).toHaveBeenCalledWith({
      queryKey: INVENTORY_TRANSACTIONS_KEY,
    });
    expect(invalidateSpy).toHaveBeenCalledWith({
      queryKey: PRODUCT_BARCODES_KEY,
    });
    expect(invalidateSpy).toHaveBeenCalledWith({
      queryKey: LOCAL_NODE_CACHE_ROOT,
    });
    expect(invalidateSpy).toHaveBeenCalledWith({
      queryKey: DASHBOARD_OVERVIEW_QUERY_KEY,
    });
  });

  it('sends search and stock_status through useInventoryBalancesQuery and useInventoryBatchesQuery and invalidates DASHBOARD_OVERVIEW_QUERY_KEY on adjustment and reversal', async () => {
    const queryClient = createTestQueryClient();
    const wrapper = createQueryWrapper(queryClient);

    const dashboardKey = [
      ...DASHBOARD_OVERVIEW_QUERY_KEY,
      MOCK_BRANCH_IDS.DOWNTOWN,
    ] as const;
    queryClient.setQueryData(dashboardKey, {
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
    });

    const { result } = renderHook(
      () => ({
        filteredBalances: useInventoryBalancesQuery({
          branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
          search: '  Augmentin  ',
          stock_status: 'LOW_STOCK',
        }),
        filteredBatches: useInventoryBatchesQuery({
          search: '  Panadol  ',
        }),
        createAdj: useCreateInventoryAdjustmentMutation(),
      }),
      { wrapper }
    );

    await waitFor(() => {
      expect(result.current.filteredBalances.isSuccess).toBe(true);
      expect(result.current.filteredBatches.isSuccess).toBe(true);
    });

    expect(
      result.current.filteredBalances.data?.items.map(
        (item) => item.batch_number
      )
    ).toEqual(['MEDCARE-LOT-EXP']);
    expect(
      result.current.filteredBatches.data?.items.map(
        (item) => item.batch_number
      )
    ).toEqual(['MEDCARE-PAN-01']);

    const expectedBalKey = inventoryKeys.balanceList({
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
      search: 'Augmentin',
      stock_status: 'LOW_STOCK',
    });
    const expectedBatchKey = inventoryKeys.batchList({
      search: 'Panadol',
    });
    expect(queryClient.getQueryData(expectedBalKey)).toBeDefined();
    expect(queryClient.getQueryData(expectedBatchKey)).toBeDefined();

    await act(async () => {
      await result.current.createAdj.mutateAsync({
        payload: {
          branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
          transaction_type: 'ADJUSTMENT_IN',
          reason_code: 'DASHBOARD_REFRESH_TEST',
          note: null,
          reverses_inventory_txn_id: null,
          lines: [
            {
              product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
              product_uom_id: MOCK_PRODUCT_UOM_IDS.AUGMENTIN_TAB,
              location_id: MOCK_LOCATION_IDS.MAIN_SELLABLE,
              batch_number: 'MEDCARE-LOT-2601',
              manufactured_on: null,
              expires_on: null,
              entered_qty: 5,
              unit_cost_entered: 7.2,
            },
          ],
        },
      });
    });

    expect(queryClient.getQueryState(dashboardKey)?.isInvalidated).toBe(true);

    // Reset cached dashboard state to fresh and verify REVERSAL also invalidates it
    queryClient.setQueryData(dashboardKey, {
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
    });
    expect(queryClient.getQueryState(dashboardKey)?.isInvalidated).toBe(false);

    await act(async () => {
      await result.current.createAdj.mutateAsync({
        payload: {
          branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
          transaction_type: 'REVERSAL',
          reason_code: 'DASHBOARD_REVERSAL_TEST',
          note: null,
          reverses_inventory_txn_id:
            MOCK_TRANSACTION_IDS.DOWNTOWN_ADJUSTMENT_IN,
          lines: null,
        },
      });
    });

    expect(queryClient.getQueryState(dashboardKey)?.isInvalidated).toBe(true);
  });

  it('executes OPENING_BALANCE, ADJUSTMENT_OUT 409 OUT_OF_STOCK, REVERSAL, live summary/balance invalidation, and idempotency replay/mismatch via useCreateInventoryAdjustmentMutation', async () => {
    const queryClient = createTestQueryClient();
    const wrapper = createQueryWrapper(queryClient);

    const { result } = renderHook(
      () => ({
        balances: useInventoryBalancesQuery({
          branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
          location_id: MOCK_LOCATION_IDS.MAIN_SELLABLE,
          batch_id: MOCK_BATCH_IDS.MEDCARE_LOT_2601,
        }),
        summary: useInventorySummaryQuery({
          branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
          product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
        }),
        transactions: useInventoryTransactionsQuery({
          branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
        }),
        createAdj: useCreateInventoryAdjustmentMutation(),
      }),
      { wrapper }
    );

    await waitFor(() => {
      expect(result.current.balances.isSuccess).toBe(true);
      expect(result.current.summary.isSuccess).toBe(true);
      expect(result.current.transactions.isSuccess).toBe(true);
    });
    expect(result.current.balances.data?.items[0]?.on_hand_qty_base).toBe(280);
    expect(result.current.summary.data?.total_on_hand_qty_base).toBe(400);

    // 1. OPENING_BALANCE on new Augmentin batch via mutation hook
    await act(async () => {
      const openingRes = await result.current.createAdj.mutateAsync({
        payload: {
          branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
          transaction_type: 'OPENING_BALANCE',
          reason_code: 'INITIAL_BACKROOM_LOT',
          note: null,
          reverses_inventory_txn_id: null,
          lines: [
            {
              product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
              product_uom_id: MOCK_PRODUCT_UOM_IDS.AUGMENTIN_STRIP,
              location_id: MOCK_LOCATION_IDS.QUAR_01,
              batch_number: 'MEDCARE-LOT-2603',
              manufactured_on: '2026-08-01',
              expires_on: '2028-08-01',
              entered_qty: 10,
              unit_cost_entered: 49,
            },
          ],
        },
      });
      expect(openingRes.transaction_type).toBe('OPENING_BALANCE');
      expect(openingRes.lines[0]?.quantity_delta_base).toBe(70);
      expect(openingRes.lines[0]?.unit_cost_base).toBe(7);
    });

    await waitFor(() => {
      expect(result.current.summary.data?.total_on_hand_qty_base).toBe(470);
    });

    // 2. ADJUSTMENT_OUT 409 OUT_OF_STOCK via mutation hook
    await act(async () => {
      await expect(
        result.current.createAdj.mutateAsync({
          payload: {
            branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
            transaction_type: 'ADJUSTMENT_OUT',
            reason_code: 'EXCESS_SHRINK',
            note: null,
            reverses_inventory_txn_id: null,
            lines: [
              {
                product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
                product_uom_id: MOCK_PRODUCT_UOM_IDS.AUGMENTIN_TAB,
                location_id: MOCK_LOCATION_IDS.MAIN_SELLABLE,
                batch_number: 'MEDCARE-LOT-2601',
                manufactured_on: null,
                expires_on: null,
                entered_qty: 500,
                unit_cost_entered: null,
              },
            ],
          },
        })
      ).rejects.toMatchObject({ status: 409, code: 'OUT_OF_STOCK' });
    });

    // 3. Idempotency replay & 409 IDEMPOTENCY_MISMATCH on ADJUSTMENT_IN
    const replayPayload: CreateInventoryAdjustmentRequest = {
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
      transaction_type: 'ADJUSTMENT_IN',
      reason_code: 'RECOUNT_PLUS',
      note: null,
      reverses_inventory_txn_id: null,
      lines: [
        {
          product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
          product_uom_id: MOCK_PRODUCT_UOM_IDS.AUGMENTIN_TAB,
          location_id: MOCK_LOCATION_IDS.MAIN_SELLABLE,
          batch_number: 'MEDCARE-LOT-2601',
          manufactured_on: null,
          expires_on: null,
          entered_qty: 20,
          unit_cost_entered: 7.2,
        },
      ],
    };

    const explicitKey = 'inventory-replay-key-stage1-001';
    await act(async () => {
      await result.current.createAdj.mutateAsync({
        payload: replayPayload,
        idempotencyKey: explicitKey,
      });
    });

    // Replaying exact same key + payload must NOT double-add stock
    await act(async () => {
      await result.current.createAdj.mutateAsync({
        payload: replayPayload,
        idempotencyKey: explicitKey,
      });
    });

    await waitFor(() => {
      expect(result.current.balances.data?.items[0]?.on_hand_qty_base).toBe(
        300
      );
    });

    await act(async () => {
      await expect(
        result.current.createAdj.mutateAsync({
          payload: { ...replayPayload, reason_code: 'CHANGED_REASON' },
          idempotencyKey: explicitKey,
        })
      ).rejects.toMatchObject({
        status: 409,
        code: 'IDEMPOTENCY_MISMATCH',
      });
    });

    // 4. REVERSAL via mutation hook
    await act(async () => {
      const reversed = await result.current.createAdj.mutateAsync({
        payload: {
          branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
          transaction_type: 'REVERSAL',
          reason_code: 'AUDIT_CORRECTION',
          note: 'Reverse seeded surplus adjustment',
          reverses_inventory_txn_id:
            MOCK_TRANSACTION_IDS.DOWNTOWN_ADJUSTMENT_IN,
          lines: null,
        },
      });
      expect(reversed.transaction_type).toBe('REVERSAL');
      expect(reversed.reverses_inventory_txn_id).toBe(
        MOCK_TRANSACTION_IDS.DOWNTOWN_ADJUSTMENT_IN
      );
    });

    await waitFor(() => {
      expect(result.current.transactions.data?.total_count).toBe(5);
    });
  });
});

describe('inventoryKeys shared cache synchronization', () => {
  it('reuses canonical INVENTORY_*_KEY prefixes and invalidates cached balanceList, summary, and transactionList queries on sales mutations', async () => {
    expect(inventoryKeys.all).toEqual(INVENTORY_CACHE_ROOT);
    expect(inventoryKeys.all).toEqual(['inventory']);
    expect(inventoryKeys.balances()).toEqual(INVENTORY_BALANCES_KEY);
    expect(inventoryKeys.balances()).toEqual(['inventory', 'balances']);
    expect(inventoryKeys.summaries()).toEqual(INVENTORY_SUMMARY_KEY);
    expect(inventoryKeys.summaries()).toEqual(['inventory', 'summary']);
    expect(inventoryKeys.transactions()).toEqual(INVENTORY_TRANSACTIONS_KEY);
    expect(inventoryKeys.transactions()).toEqual(['inventory', 'transactions']);

    const queryClient = createTestQueryClient();

    const balanceListKey = inventoryKeys.balanceList({
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
      page: 1,
      page_size: 25,
    });
    const allBalanceListKey = inventoryKeys.allBalanceList({
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
    });
    const summaryKey = inventoryKeys.summary({
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
      product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
    });
    const transactionListKey = inventoryKeys.transactionList({
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
      page: 1,
      page_size: 25,
    });
    const allTransactionListKey = inventoryKeys.allTransactionList({
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
    });
    const locationListKey = inventoryKeys.locationList({
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
    });
    const batchListKey = inventoryKeys.batchList({
      product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
    });

    queryClient.setQueryData(balanceListKey, {
      items: INITIAL_BALANCES,
      page: 1,
      page_size: 25,
      total_count: INITIAL_BALANCES.length,
      next_cursor: null,
    });
    queryClient.setQueryData(allBalanceListKey, INITIAL_BALANCES);
    queryClient.setQueryData(summaryKey, {
      organization_id: ORGANIZATION_ID,
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
      product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
      base_uom_code: 'TAB',
      total_on_hand_qty_base: 400,
      total_available_qty_base: 350,
      weighted_average_unit_cost_base: 7.13,
      locations_and_lots: [],
    });
    queryClient.setQueryData(transactionListKey, {
      items: INITIAL_TRANSACTIONS,
      page: 1,
      page_size: 25,
      total_count: INITIAL_TRANSACTIONS.length,
      next_cursor: null,
    });
    queryClient.setQueryData(allTransactionListKey, INITIAL_TRANSACTIONS);
    queryClient.setQueryData(locationListKey, {
      items: INITIAL_LOCATIONS,
      page: 1,
      page_size: 25,
      total_count: INITIAL_LOCATIONS.length,
      next_cursor: null,
    });
    queryClient.setQueryData(batchListKey, {
      items: INITIAL_BATCHES,
      page: 1,
      page_size: 25,
      total_count: INITIAL_BATCHES.length,
      next_cursor: null,
    });

    await invalidateInventoryAfterSalesMutation(queryClient);

    expect(queryClient.getQueryState(balanceListKey)?.isInvalidated).toBe(true);
    expect(queryClient.getQueryState(allBalanceListKey)?.isInvalidated).toBe(
      true
    );
    expect(queryClient.getQueryState(summaryKey)?.isInvalidated).toBe(true);
    expect(queryClient.getQueryState(transactionListKey)?.isInvalidated).toBe(
      true
    );
    expect(
      queryClient.getQueryState(allTransactionListKey)?.isInvalidated
    ).toBe(true);

    expect(queryClient.getQueryState(locationListKey)?.isInvalidated).toBe(
      false
    );
    expect(queryClient.getQueryState(batchListKey)?.isInvalidated).toBe(false);
  });
});

describe('branch stock response integrity', () => {
  const branch_id = MOCK_BRANCH_IDS.DOWNTOWN;
  const product_id = MOCK_PRODUCT_IDS.AUGMENTIN_1G;
  const other = MOCK_BRANCH_IDS.ALEXANDRIA;
  const page = (item: unknown) =>
    HttpResponse.json({
      items: [item],
      page: 1,
      page_size: 25,
      total_count: 1,
      next_cursor: null,
    });
  it('rejects balances or locations from a different branch before aggregating', async () => {
    server.use(
      http.get('*/api/v1/inventory/balances', () =>
        page({ ...INITIAL_BALANCES[0], branch_id: other })
      ),
      http.get('*/api/v1/inventory/locations', () =>
        page({ ...INITIAL_LOCATIONS[0], branch_id: other })
      )
    );
    await expect(listInventoryBalances({ branch_id })).rejects.toMatchObject({
      code: 'INVALID_RESPONSE',
    });
    await expect(listInventoryLocations({ branch_id })).rejects.toMatchObject({
      code: 'INVALID_RESPONSE',
    });
  });
  it('rejects an impossible expiry date in the balance feed', async () => {
    server.use(
      http.get('*/api/v1/inventory/balances', () =>
        page({ ...INITIAL_BALANCES[0], expires_on: '2026-02-30' })
      )
    );
    await expect(listInventoryBalances({ branch_id })).rejects.toMatchObject({
      code: 'INVALID_RESPONSE',
    });
  });
  it('rejects another product’s totals and cross-branch summary lines', async () => {
    const original = await getInventorySummary({ branch_id, product_id });
    for (const patch of [
      { product_id: MOCK_PRODUCT_IDS.PANADOL_EXTRA },
      { branch_id: other },
      { locations_and_lots: [{ ...INITIAL_BALANCES[0], branch_id: other }] },
    ]) {
      server.use(
        http.get('*/api/v1/inventory/summary', () =>
          HttpResponse.json({ ...original, ...patch })
        )
      );
      await expect(
        getInventorySummary({ branch_id, product_id })
      ).rejects.toMatchObject({ code: 'INVALID_RESPONSE' });
    }
  });
  it('rejects cross-branch rows returned from listInventoryTransactions', async () => {
    server.use(
      http.get('*/api/v1/inventory/transactions', () =>
        page({ ...INITIAL_TRANSACTIONS[0], branch_id: other })
      )
    );
    await expect(
      listInventoryTransactions({ branch_id })
    ).rejects.toMatchObject({
      code: 'INVALID_RESPONSE',
    });
  });
  it('ignores CANCELLED reversals and handles >10k reversal history without throwing INVALID_RESPONSE', async () => {
    const queryClient = createTestQueryClient();
    const wrapper = createQueryWrapper(queryClient);
    const targetTxn = {
      ...INITIAL_TRANSACTIONS[0],
      branch_id,
      transaction_type: 'ADJUSTMENT_IN' as const,
      status: 'POSTED' as const,
    };
    server.use(
      http.get('*/api/v1/inventory/transactions', ({ request }) => {
        const pageNum = Number(
          new URL(request.url).searchParams.get('page') ?? '1'
        );
        return HttpResponse.json({
          items: [
            {
              ...INITIAL_TRANSACTIONS[0],
              branch_id,
              inventory_txn_id: crypto.randomUUID(),
              transaction_type: 'REVERSAL',
              status: 'CANCELLED',
              reverses_inventory_txn_id: targetTxn.inventory_txn_id,
            },
          ],
          page: pageNum,
          page_size: 200,
          total_count: 10500,
          next_cursor: `page-${pageNum + 1}`,
        });
      })
    );

    const { result } = renderHook(
      () => useReversalEligibility(branch_id, true),
      { wrapper }
    );
    await waitFor(() => expect(result.current.query.isSuccess).toBe(true));
    expect(result.current.isTruncated).toBe(true);
    expect(result.current.reversed.has(targetTxn.inventory_txn_id)).toBe(false);
    expect(result.current.canReverse(targetTxn)).toBe(true);
  });

  it('Task 7 adjustmentLotHelpers: formats lot options, picks MAIN-SELLABLE, filters on-hand > 0, and resolves scan summary auto-fill', () => {
    const downtownLocations = INITIAL_LOCATIONS.filter(
      (loc) => loc.branch_id === MOCK_BRANCH_IDS.DOWNTOWN
    );
    expect(pickDefaultOpeningLocation(downtownLocations)?.location_code).toBe(
      'MAIN-SELLABLE'
    );

    const lot0 = INITIAL_BALANCES[0];
    if (!lot0) {
      throw new Error('Missing seeded balance');
    }
    expect(formatLotOptionLabel(lot0)).toBe(
      `${lot0.batch_number} · ${lot0.location_code} · Exp: 31 Jul 2027 · On-hand: 280`
    );
    expect(
      formatLotOptionLabel({
        ...lot0,
        batch_number: 'NON-LOT',
        expires_on: null,
        on_hand_qty_base: 1250,
      })
    ).toBe(
      `No batch · ${lot0.location_code} · Exp: No expiry · On-hand: 1,250`
    );
    expect(getTxnStatusBadgeVariant('DRAFT')).toBe('neutral');
    expect(getTxnStatusBadgeVariant('POSTED')).toBe('success');
    expect(getTxnStatusBadgeVariant('CANCELLED')).toBe('neutral');
    expect(formatRoundedUnitCost(7.2, 14)).toBe('100.8');
    expect(
      filterSelectableLots(
        [lot0, { ...lot0, batch_id: 'zero-batch', on_hand_qty_base: 0 }],
        'ADJUSTMENT_OUT'
      )
    ).toHaveLength(1);
    expect(
      filterSelectableLots(
        [lot0, { ...lot0, batch_id: 'zero-batch', on_hand_qty_base: 0 }],
        'ADJUSTMENT_IN'
      )
    ).toHaveLength(2);

    const summary = {
      organization_id: ORGANIZATION_ID,
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
      product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
      base_uom_code: 'TAB',
      total_on_hand_qty_base: 280,
      total_available_qty_base: 280,
      weighted_average_unit_cost_base: 7.2,
      locations_and_lots: [lot0],
    };
    expect(
      resolveScanAutoFillFromSummary({
        summary,
        transactionType: 'ADJUSTMENT_IN',
        batchNumber: lot0.batch_number,
        expiresOn: lot0.expires_on ?? '',
        isLotTracked: true,
        locations: downtownLocations,
        conversionToBase: 14,
      })
    ).toEqual({
      locationId: lot0.location_id,
      unitCostEntered: '100.8',
    });
    expect(
      resolveScanAutoFillFromSummary({
        summary,
        transactionType: 'ADJUSTMENT_OUT',
        batchNumber: lot0.batch_number,
        expiresOn: lot0.expires_on ?? '',
        isLotTracked: true,
        locations: downtownLocations,
        conversionToBase: 14,
      })
    ).toEqual({
      locationId: lot0.location_id,
      unitCostEntered: null,
    });
  });
});

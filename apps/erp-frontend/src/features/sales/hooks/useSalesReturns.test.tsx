// @vitest-environment jsdom
import { createElement, type ReactNode } from 'react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { act, cleanup, renderHook, waitFor } from '@testing-library/react';
import { delay, http, HttpResponse } from 'msw';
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
import { ApiClientError } from '../../../lib/api/client';
import { posSessionStorage } from '../../../lib/api/posSessionStorage';
import { localNodeKeys } from '../../../lib/api/useLocalNode';
import { tokenStorage } from '../../../lib/auth/tokenStorage';
import { DASHBOARD_OVERVIEW_QUERY_KEY } from '../../../lib/dashboardCache';
import {
  INVENTORY_BALANCES_KEY,
  INVENTORY_SUMMARY_KEY,
  INVENTORY_TRANSACTIONS_KEY,
} from '../../../lib/inventoryCache';
import {
  handlers,
  resetMockAuth,
  resetMockCapabilities,
  resetMockSales,
  setMockCapabilities,
} from '../../../mocks/handlers';
import { getMockSalesStockBalances } from '../../../mocks/salesHandlers';
import {
  getMockCapabilities,
  MOCK_BRANCH_IDS,
  MOCK_SALES_EMPLOYEE_IDS,
  MOCK_SALES_IDS,
  MOCK_SALES_LOCATION_IDS,
  PHARMACIST_MOCK_USER,
} from '../../../mocks/salesSeed';
import { loginMockSalesUser } from '../../../test/loginMockSalesUser';
import { useAuthStore } from '../../../stores/authStore';
import type { CreateSalesReturnRequest } from '../../../types/api';
import {
  createSalesReturn,
  getSalesReturnById,
  listEligibleReturnApprovers,
  listSalesReturns,
  settleSalesReturnRefund,
} from '../api/salesReturnsApi';
import { salesKeys } from './salesKeys';
import {
  CREATE_SALES_RETURN_OPERATION,
  useCreateSalesReturnMutation,
  useEligibleReturnApproversQuery,
  useSalesReturnQuery,
  useSalesReturnsQuery,
  useSettleSalesReturnRefundMutation,
} from './useSalesReturns';

const server = setupServer(...handlers);

const initialAuthState = useAuthStore.getState();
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

async function setActivePharmacist(
  runtimeMode: 'Cloud' | 'BranchLocal'
): Promise<void> {
  setMockCapabilities({
    stage: 2,
    runtime_mode: runtimeMode,
  });
  const pharmacist = await loginMockSalesUser(PHARMACIST_MOCK_USER.username);
  useAuthStore.setState({
    currentUser: pharmacist,
    organizationCode: 'MEDCARE',
    activeBranchId: MOCK_BRANCH_IDS.DOWNTOWN,
    isAuthenticated: true,
    isInitializing: false,
    initError: null,
  });
}

beforeAll(() => server.listen({ onUnhandledRequest: 'error' }));

beforeEach(async () => {
  resetMockSales();
  resetMockCapabilities();
  resetMockAuth();
  tokenStorage.clearTokens();
  posSessionStorage.clearAllPosSessionStorage();
  window.sessionStorage.clear();
  useAuthStore.setState(initialAuthState, true);
  await loginMockSalesUser(PHARMACIST_MOCK_USER.username);
});

afterEach(() => {
  server.resetHandlers();
  if (activeQueryClient) {
    activeQueryClient.clear();
    activeQueryClient = null;
  }
  posSessionStorage.clearAllPosSessionStorage();
  window.sessionStorage.clear();
  useAuthStore.setState(initialAuthState, true);
  cleanup();
  vi.restoreAllMocks();
});

afterAll(() => server.close());

describe('salesReturnsApi wire contract & DTO separation', () => {
  it('forwards snake_case query filters, trims blanks, encodes return IDs, separates POST vs GET detail DTOs, and wraps malformed payloads as INVALID_RESPONSE', async () => {
    setMockCapabilities({ stage: 2, runtime_mode: 'BranchLocal' });

    const requestedUrls: string[] = [];
    server.use(
      http.get('*/api/v1/sales-returns', ({ request }) => {
        requestedUrls.push(request.url);
        return HttpResponse.json({
          items: [],
          page: 2,
          page_size: 10,
          total_count: 0,
          next_cursor: null,
        });
      }),
      http.get('*/api/v1/sales-returns/:id', ({ request }) => {
        requestedUrls.push(request.url);
        return HttpResponse.json({
          return_id: 'ret/1',
          organization_id: '11111111-1111-4111-8111-111111111101',
          branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
          invoice_id: MOCK_SALES_IDS.INVOICE_DT_PAID,
          invoice_no: 'INV-MED-DT-0002',
          return_no: 'RET-MED-DT-0099',
          status: 'POSTED',
          reason_code: 'CUSTOMER_REQUEST',
          received_by_employee_id: MOCK_SALES_EMPLOYEE_IDS.PHARM_SARAH,
          received_by_employee_name: 'Sarah Nabil',
          approved_by_employee_id: MOCK_SALES_EMPLOYEE_IDS.PHARM_KARIM,
          approved_by_employee_name: 'Karim Hassan',
          refund_amount: 138,
          refund_status: 'REFUNDED',
          idempotency_key: 'test-key-ret-1',
          received_at: '2026-12-01T10:00:00.000Z',
          lines: [],
          stock_movements: [],
          refunds: [],
        });
      })
    );

    await listSalesReturns({
      branch_id: ` ${MOCK_BRANCH_IDS.DOWNTOWN} `,
      invoice_id: ` ${MOCK_SALES_IDS.INVOICE_DT_PAID} `,
      from_date: ' 2026-11-01 ',
      to_date: '   ',
      page: 2,
      page_size: 10,
    });
    await getSalesReturnById(' ret/1 ');

    expect(requestedUrls).toHaveLength(2);
    const listUrl = new URL(requestedUrls[0] ?? '');
    expect(listUrl.searchParams.get('branch_id')).toBe(
      MOCK_BRANCH_IDS.DOWNTOWN
    );
    expect(listUrl.searchParams.get('invoice_id')).toBe(
      MOCK_SALES_IDS.INVOICE_DT_PAID
    );
    expect(listUrl.searchParams.get('from_date')).toBe('2026-11-01T00:00:00Z');
    expect(listUrl.searchParams.has('to_date')).toBe(false);
    expect(listUrl.searchParams.get('page')).toBe('2');
    expect(listUrl.searchParams.get('page_size')).toBe('10');

    expect(new URL(requestedUrls[1] ?? '').pathname).toBe(
      '/api/v1/sales-returns/ret%2F1'
    );

    await expect(getSalesReturnById('   ')).rejects.toThrowError(
      'returnId is required.'
    );

    // Restore default MSW handlers and verify strict split between POST create vs GET detail
    server.resetHandlers();

    const listResult = await listSalesReturns({
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
    });
    expect(listResult.items).toHaveLength(1);
    expect(listResult.items[0]?.return_id).toBe(
      MOCK_SALES_IDS.RETURN_DT_RESTOCK
    );
    expect(listResult.items[0]?.invoice_no).toBe('INV-MED-DT-0001');

    const created = await createSalesReturn(
      {
        invoice_id: MOCK_SALES_IDS.INVOICE_DT_PAID,
        reason_code: 'CUSTOMER_CHANGED_MIND',
        approved_by_employee_id: MOCK_SALES_EMPLOYEE_IDS.PHARM_KARIM,
        lines: [
          {
            invoice_line_id: MOCK_SALES_IDS.INVOICE_LINE_DT_2_AUG,
            quantity_base: 14,
            disposition: 'RESTOCK',
          },
        ],
      },
      { idempotencyKey: 'wire-split-test-key-0001' }
    );

    // POST response is NormalizedSalesReturn (flat txn IDs + nullable single refund)
    expect(created.return_stock_txn_id).toBeTruthy();
    expect(created.scrap_out_txn_id).toBeNull();
    expect(created.refund).toMatchObject({
      sales_return_id: created.return_id,
      amount: 138,
      method: 'CASH',
    });
    expect('stock_movements' in created).toBe(false);
    expect('refunds' in created).toBe(false);

    // GET detail response is NormalizedSalesReturnDetail (enriched names + stock_movements[] + refunds[])
    const detail = await getSalesReturnById(created.return_id);
    expect(detail.return_id).toBe(created.return_id);
    expect(detail.invoice_no).toBe('INV-MED-DT-0002');
    expect(detail.approved_by_employee_name).toBe('Karim Hassan');
    expect(detail.lines[0]).toMatchObject({
      product_sku: 'MED-AUG-1000',
      product_name: 'Augmentin 1g Film-Coated Tablets',
      batch_number: 'MEDCARE-LOT-2602',
      destination_location_code: 'MAIN-SELLABLE',
      disposition: 'RESTOCK',
    });
    expect(detail.stock_movements).toHaveLength(1);
    expect(detail.stock_movements[0]?.transaction_type).toBe('SALES_RETURN_IN');
    expect(detail.refunds).toHaveLength(1);
    expect(detail.refunds[0]?.amount).toBe(138);

    // Reject string decimals / schema mismatches with ApiClientError('INVALID_RESPONSE')
    server.use(
      http.get('*/api/v1/sales-returns', () =>
        HttpResponse.json({
          items: [
            {
              return_id: MOCK_SALES_IDS.RETURN_DT_RESTOCK,
              branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
              invoice_id: MOCK_SALES_IDS.INVOICE_DT_PARTIAL_RETURN,
              invoice_no: 'INV-MED-DT-0001',
              return_no: 'RET-MED-DT-0001',
              status: 'POSTED',
              reason_code: 'BAD_DECIMAL',
              refund_amount: '138.00',
              refund_status: 'REFUNDED',
              received_by_employee_id: MOCK_SALES_EMPLOYEE_IDS.CASHIER_YOUSSEF,
              approved_by_employee_id: null,
              received_at: '2026-12-01T10:00:00.000Z',
            },
          ],
          page: 1,
          page_size: 25,
          total_count: 1,
          next_cursor: null,
        })
      ),
      http.get('*/api/v1/sales-returns/:id', () =>
        HttpResponse.json({ return_id: 'broken' })
      ),
      http.post('*/api/v1/sales-returns', () =>
        HttpResponse.json({ return_id: 'broken' }, { status: 201 })
      )
    );

    await expect(listSalesReturns()).rejects.toMatchObject({
      code: 'INVALID_RESPONSE',
    });
    await expect(
      getSalesReturnById(MOCK_SALES_IDS.RETURN_DT_RESTOCK)
    ).rejects.toMatchObject({
      code: 'INVALID_RESPONSE',
    });
    await expect(
      createSalesReturn(
        {
          invoice_id: MOCK_SALES_IDS.INVOICE_DT_PAID,
          reason_code: 'BAD_RESPONSE',
          lines: [
            {
              invoice_line_id: MOCK_SALES_IDS.INVOICE_LINE_DT_2_VIT,
              quantity_base: 1,
              disposition: 'RESTOCK',
            },
          ],
        },
        { idempotencyKey: 'bad-response-key-0001' }
      )
    ).rejects.toMatchObject({
      code: 'INVALID_RESPONSE',
    });
  });

  it('handles RESTOCK, QUARANTINE with issue_cash_refund: false, and SCRAP (dual SALES_RETURN_IN + SCRAP_OUT with zero scrap ending balance)', async () => {
    setMockCapabilities({ stage: 2, runtime_mode: 'BranchLocal' });

    const beforeSellableAug =
      getMockSalesStockBalances(MOCK_BRANCH_IDS.DOWNTOWN).find(
        (b) =>
          b.location_id === MOCK_SALES_LOCATION_IDS.MAIN_SELLABLE &&
          b.batch_number === 'MEDCARE-LOT-2602'
      )?.on_hand_qty_base ?? 0;

    // 1. RESTOCK (14 tabs of Augmentin -> +14 to MAIN-SELLABLE, cash refund issued)
    const restock = await createSalesReturn(
      {
        invoice_id: MOCK_SALES_IDS.INVOICE_DT_PAID,
        reason_code: 'UNOPENED_BOX',
        lines: [
          {
            invoice_line_id: MOCK_SALES_IDS.INVOICE_LINE_DT_2_AUG,
            quantity_base: 14,
            disposition: 'RESTOCK',
          },
        ],
      },
      { idempotencyKey: 'disp-restock-key-0001' }
    );
    expect(restock.status).toBe('POSTED');
    expect(restock.refund_status).toBe('REFUNDED');
    expect(restock.refund_amount).toBe(138);
    expect(restock.return_stock_txn_id).toBeTruthy();
    expect(restock.scrap_out_txn_id).toBeNull();
    expect(restock.lines[0]?.destination_location_id).toBe(
      MOCK_SALES_LOCATION_IDS.MAIN_SELLABLE
    );

    const afterSellableAug =
      getMockSalesStockBalances(MOCK_BRANCH_IDS.DOWNTOWN).find(
        (b) =>
          b.location_id === MOCK_SALES_LOCATION_IDS.MAIN_SELLABLE &&
          b.batch_number === 'MEDCARE-LOT-2602'
      )?.on_hand_qty_base ?? 0;
    expect(afterSellableAug).toBe(beforeSellableAug + 14);

    // 2. QUARANTINE + issue_cash_refund: false (remaining 14 tabs -> QUAR-01, no refund)
    const quarantineNoRefund = await createSalesReturn(
      {
        invoice_id: MOCK_SALES_IDS.INVOICE_DT_PAID,
        reason_code: 'TEMPERATURE_CHECK',
        issue_cash_refund: false,
        lines: [
          {
            invoice_line_id: MOCK_SALES_IDS.INVOICE_LINE_DT_2_AUG,
            quantity_base: 14,
            disposition: 'QUARANTINE',
          },
        ],
      },
      { idempotencyKey: 'disp-quarantine-no-refund-0001' }
    );
    expect(quarantineNoRefund.refund_status).toBe('NOT_REFUNDED');
    expect(quarantineNoRefund.refund_amount).toBe(0);
    expect(quarantineNoRefund.refund).toBeNull();
    expect(quarantineNoRefund.scrap_out_txn_id).toBeNull();
    expect(quarantineNoRefund.lines[0]).toMatchObject({
      disposition: 'QUARANTINE',
      destination_location_id: MOCK_SALES_LOCATION_IDS.QUAR_01,
      refund_amount: 0,
    });

    const quarantineDetail = await getSalesReturnById(
      quarantineNoRefund.return_id
    );
    expect(quarantineDetail.refunds).toEqual([]);
    expect(
      quarantineDetail.stock_movements.map((m) => m.transaction_type)
    ).toEqual(['SALES_RETURN_IN']);

    const quarBalance = getMockSalesStockBalances(
      MOCK_BRANCH_IDS.DOWNTOWN
    ).find(
      (b) =>
        b.location_id === MOCK_SALES_LOCATION_IDS.QUAR_01 &&
        b.batch_number === 'MEDCARE-LOT-2602'
    );
    expect(quarBalance?.on_hand_qty_base).toBe(14);
    expect(quarBalance?.available_qty_base).toBe(0);

    // 3. SCRAP (1 Vitamin D3 bottle -> dual SALES_RETURN_IN + SCRAP_OUT, 0 ending scrap balance)
    const scrap = await createSalesReturn(
      {
        invoice_id: MOCK_SALES_IDS.INVOICE_DT_PAID,
        reason_code: 'BROKEN_BOTTLE',
        lines: [
          {
            invoice_line_id: MOCK_SALES_IDS.INVOICE_LINE_DT_2_VIT,
            quantity_base: 1,
            disposition: 'SCRAP',
          },
        ],
      },
      { idempotencyKey: 'disp-scrap-key-0001' }
    );
    expect(scrap.return_stock_txn_id).toBeTruthy();
    expect(scrap.scrap_out_txn_id).toBeTruthy();
    expect(scrap.refund_status).toBe('REFUNDED');
    expect(scrap.refund_amount).toBe(136.8);
    expect(scrap.lines[0]).toMatchObject({
      disposition: 'SCRAP',
      destination_location_id: MOCK_SALES_LOCATION_IDS.SCRAP_01,
    });

    const scrapDetail = await getSalesReturnById(scrap.return_id);
    expect(scrapDetail.stock_movements.map((m) => m.transaction_type)).toEqual([
      'SALES_RETURN_IN',
      'SCRAP_OUT',
    ]);
    expect(scrapDetail.refunds).toHaveLength(1);
    expect(scrapDetail.refunds[0]?.amount).toBe(136.8);

    const scrapBalance = getMockSalesStockBalances(
      MOCK_BRANCH_IDS.DOWNTOWN
    ).find((b) => b.location_id === MOCK_SALES_LOCATION_IDS.SCRAP_01);
    expect(scrapBalance?.on_hand_qty_base).toBe(0);
    expect(scrapBalance?.available_qty_base).toBe(0);
  });
});

describe('useSalesReturns hooks — RBAC, runtime gating, idempotency, validation & cache invalidation', () => {
  it('allows Pharmacist (with sales:write and return:write) to post returns on BranchLocal and read detail', async () => {
    await setActivePharmacist('BranchLocal');

    const actor = useAuthStore.getState().currentUser;
    expect(actor?.role).toBe('Pharmacist');
    expect(actor?.scopes).toContain('return:write');
    expect(actor?.scopes).toContain('sales:write');

    const queryClient = createTestQueryClient();
    const wrapper = createQueryWrapper(queryClient);

    const { result: mutationHook } = renderHook(
      () => useCreateSalesReturnMutation(),
      { wrapper }
    );

    const created = await act(async () =>
      mutationHook.current.mutateAsync({
        branchId: MOCK_BRANCH_IDS.DOWNTOWN,
        payload: {
          invoice_id: MOCK_SALES_IDS.INVOICE_DT_PAID,
          reason_code: 'PHARMACIST_RETURN',
          approved_by_employee_id: MOCK_SALES_EMPLOYEE_IDS.PHARM_KARIM,
          lines: [
            {
              invoice_line_id: MOCK_SALES_IDS.INVOICE_LINE_DT_2_VIT,
              quantity_base: 1,
              disposition: 'RESTOCK',
            },
          ],
        },
      })
    );

    expect(created.received_by_employee_id).toBe(
      PHARMACIST_MOCK_USER.employee_id
    );
    expect(created.approved_by_employee_id).toBe(
      MOCK_SALES_EMPLOYEE_IDS.PHARM_KARIM
    );

    const { result: detailHook } = renderHook(
      () => useSalesReturnQuery(created.return_id),
      { wrapper }
    );
    await waitFor(() => expect(detailHook.current.isSuccess).toBe(true));

    expect(detailHook.current.data?.received_by_employee_name).toBe(
      'Sarah Nabil'
    );
    expect(detailHook.current.data?.approved_by_employee_name).toBe(
      'Karim Hassan'
    );
    expect(detailHook.current.data?.stock_movements).toHaveLength(1);
    expect(detailHook.current.data?.refunds).toHaveLength(1);
  });

  it('enforces read parity on Cloud & BranchLocal, blocks Cloud writes with 404 NOT_FOUND, and enforces 403 FORBIDDEN_BRANCH', async () => {
    const queryClient = createTestQueryClient();
    const wrapper = createQueryWrapper(queryClient);

    // 1. Cloud runtime: reads succeed, write fails with 404 NOT_FOUND and clears pending attempt
    setMockCapabilities({ stage: 2, runtime_mode: 'Cloud' });
    await loginMockSalesUser('admin@medcare.test');
    expect(getMockCapabilities().runtime_mode).toBe('Cloud');

    const { result: cloudListHook } = renderHook(() => useSalesReturnsQuery(), {
      wrapper,
    });
    const { result: cloudDetailHook } = renderHook(
      () => useSalesReturnQuery(MOCK_SALES_IDS.RETURN_DT_RESTOCK),
      { wrapper }
    );
    await waitFor(() => expect(cloudListHook.current.isSuccess).toBe(true));
    await waitFor(() => expect(cloudDetailHook.current.isSuccess).toBe(true));
    expect(cloudListHook.current.data?.items).toHaveLength(2);
    expect(cloudDetailHook.current.data?.return_id).toBe(
      MOCK_SALES_IDS.RETURN_DT_RESTOCK
    );

    const { result: cloudMutation } = renderHook(
      () => useCreateSalesReturnMutation(),
      { wrapper }
    );
    await expect(
      act(async () =>
        cloudMutation.current.mutateAsync({
          branchId: MOCK_BRANCH_IDS.DOWNTOWN,
          payload: {
            invoice_id: MOCK_SALES_IDS.INVOICE_DT_PAID,
            reason_code: 'CLOUD_BLOCKED',
            lines: [
              {
                invoice_line_id: MOCK_SALES_IDS.INVOICE_LINE_DT_2_VIT,
                quantity_base: 1,
                disposition: 'RESTOCK',
              },
            ],
          },
        })
      )
    ).rejects.toMatchObject({
      status: 404,
      code: 'NOT_FOUND',
    });

    expect(
      posSessionStorage.getPendingAttempt({
        branchId: MOCK_BRANCH_IDS.DOWNTOWN,
        operation: CREATE_SALES_RETURN_OPERATION,
        entityId: MOCK_SALES_IDS.INVOICE_DT_PAID,
      })
    ).toBeNull();

    // 2. BranchLocal runtime with Downtown-only Pharmacist: Downtown reads succeed, Alexandria reads/writes -> 403 FORBIDDEN_BRANCH
    await setActivePharmacist('BranchLocal');
    queryClient.clear();

    const { result: localListHook } = renderHook(
      () => useSalesReturnsQuery({ branch_id: MOCK_BRANCH_IDS.DOWNTOWN }),
      { wrapper }
    );
    await waitFor(() => expect(localListHook.current.isSuccess).toBe(true));
    expect(localListHook.current.data?.items).toHaveLength(1);

    await expect(
      listSalesReturns({ branch_id: MOCK_BRANCH_IDS.ALEXANDRIA })
    ).rejects.toMatchObject({
      status: 403,
      code: 'FORBIDDEN_BRANCH',
    });

    await expect(
      getSalesReturnById(MOCK_SALES_IDS.RETURN_ALX_SCRAP)
    ).rejects.toMatchObject({
      status: 403,
      code: 'FORBIDDEN_BRANCH',
    });

    const { result: branchMutation } = renderHook(
      () => useCreateSalesReturnMutation(),
      { wrapper }
    );
    await expect(
      act(async () =>
        branchMutation.current.mutateAsync({
          branchId: MOCK_BRANCH_IDS.ALEXANDRIA,
          payload: {
            invoice_id: MOCK_SALES_IDS.INVOICE_ALX_PAID,
            reason_code: 'WRONG_BRANCH',
            lines: [
              {
                invoice_line_id: MOCK_SALES_IDS.INVOICE_LINE_ALX_4_AUG,
                quantity_base: 14,
                disposition: 'RESTOCK',
              },
            ],
          },
        })
      )
    ).rejects.toMatchObject({
      status: 403,
      code: 'FORBIDDEN_BRANCH',
    });

    expect(
      posSessionStorage.getPendingAttempt({
        branchId: MOCK_BRANCH_IDS.ALEXANDRIA,
        operation: CREATE_SALES_RETURN_OPERATION,
        entityId: MOCK_SALES_IDS.INVOICE_ALX_PAID,
      })
    ).toBeNull();
  });

  it('persists Idempotency-Key across network/5xx drops and browser refresh to replay without double-refunding, and surfaces 409 IDEMPOTENCY_MISMATCH', async () => {
    setMockCapabilities({ stage: 2, runtime_mode: 'BranchLocal' });

    const payload: CreateSalesReturnRequest = {
      invoice_id: MOCK_SALES_IDS.INVOICE_DT_PAID,
      reason_code: 'NETWORK_DROP_RECOVERY',
      lines: [
        {
          invoice_line_id: MOCK_SALES_IDS.INVOICE_LINE_DT_2_VIT,
          quantity_base: 1,
          disposition: 'RESTOCK',
        },
      ],
    };

    // Part A: Network error drop preserves pending Idempotency-Key in posSessionStorage
    const seenKeysAttemptA: string[] = [];
    let shouldDropNetwork = true;
    server.use(
      http.post('*/api/v1/sales-returns', ({ request }) => {
        const key = request.headers.get('Idempotency-Key');
        if (key) {
          seenKeysAttemptA.push(key);
        }
        if (shouldDropNetwork) {
          shouldDropNetwork = false;
          return HttpResponse.error();
        }
        return HttpResponse.json(
          {
            error: {
              code: 'INTERNAL_ERROR',
              message: 'Simulated transient 503 outage.',
              details: [],
              trace_id: 'trace-503',
            },
          },
          { status: 503 }
        );
      })
    );

    const clientBeforeRefresh = createTestQueryClient();
    const { result: hookBeforeRefresh, unmount: unmountBeforeRefresh } =
      renderHook(() => useCreateSalesReturnMutation(), {
        wrapper: createQueryWrapper(clientBeforeRefresh),
      });

    // Attempt 1: Network drop -> pending key MUST remain stored
    await expect(
      act(async () =>
        hookBeforeRefresh.current.mutateAsync({
          branchId: MOCK_BRANCH_IDS.DOWNTOWN,
          payload,
        })
      )
    ).rejects.toThrow();

    const pendingAfterNetworkDrop = posSessionStorage.getPendingAttempt({
      branchId: MOCK_BRANCH_IDS.DOWNTOWN,
      operation: CREATE_SALES_RETURN_OPERATION,
      entityId: payload.invoice_id,
      signature: JSON.stringify(payload),
    });
    expect(pendingAfterNetworkDrop).not.toBeNull();
    const stableKey = pendingAfterNetworkDrop?.idempotencyKey ?? '';
    expect(stableKey.length).toBeGreaterThan(0);

    // Attempt 2: 503 outage -> pending key MUST still remain stored with exact same key
    await expect(
      act(async () =>
        hookBeforeRefresh.current.mutateAsync({
          branchId: MOCK_BRANCH_IDS.DOWNTOWN,
          payload,
        })
      )
    ).rejects.toMatchObject({ status: 503 });

    expect(seenKeysAttemptA).toEqual([stableKey, stableKey]);
    expect(
      posSessionStorage.getPendingAttempt({
        branchId: MOCK_BRANCH_IDS.DOWNTOWN,
        operation: CREATE_SALES_RETURN_OPERATION,
        entityId: payload.invoice_id,
        signature: JSON.stringify(payload),
      })?.idempotencyKey
    ).toBe(stableKey);

    // Simulate post-commit drop: server committed attempt with `stableKey`,
    // then user refreshed the browser (unmount + brand-new QueryClient).
    unmountBeforeRefresh();
    clientBeforeRefresh.clear();
    server.resetHandlers();

    const serverCommitted = await createSalesReturn(payload, {
      idempotencyKey: stableKey,
    });

    // After browser refresh: fresh QueryClient & hook retry same payload without explicit key
    const replayedHeaders: string[] = [];
    const onRequestListener = ({ request }: { request: Request }) => {
      if (
        request.method === 'POST' &&
        request.url.includes('/api/v1/sales-returns')
      ) {
        const header = request.headers.get('Idempotency-Key');
        if (header) {
          replayedHeaders.push(header);
        }
      }
    };
    server.events.on('request:start', onRequestListener);

    const clientAfterRefresh = createTestQueryClient();
    const { result: hookAfterRefresh } = renderHook(
      () => useCreateSalesReturnMutation(),
      { wrapper: createQueryWrapper(clientAfterRefresh) }
    );

    for (const override of [undefined, 'different-key']) {
      await expect(
        act(async () =>
          hookAfterRefresh.current.mutateAsync({
            branchId: MOCK_BRANCH_IDS.DOWNTOWN,
            payload: { ...payload, reason_code: 'CHANGED' },
            idempotencyKey: override,
          })
        )
      ).rejects.toThrow(/pending/i);
    }
    expect(replayedHeaders).toEqual([]);
    const replayed = await act(async () =>
      hookAfterRefresh.current.mutateAsync({
        branchId: MOCK_BRANCH_IDS.DOWNTOWN,
        payload,
      })
    );
    server.events.removeListener('request:start', onRequestListener);

    // Exact replay: identical key, identical return_id/return_no, no duplicate return created
    expect(replayedHeaders).toEqual([stableKey]);
    expect(replayed.return_id).toBe(serverCommitted.return_id);
    expect(replayed.return_no).toBe(serverCommitted.return_no);
    expect(replayed.refund_amount).toBe(136.8);

    const returnsForInvoice = await listSalesReturns({
      invoice_id: payload.invoice_id,
    });
    expect(returnsForInvoice.items).toHaveLength(1);

    // Pending attempt is cleared after successful replay
    expect(
      posSessionStorage.getPendingAttempt({
        branchId: MOCK_BRANCH_IDS.DOWNTOWN,
        operation: CREATE_SALES_RETURN_OPERATION,
        entityId: payload.invoice_id,
      })
    ).toBeNull();

    // Part B: Reusing the same Idempotency-Key with a DIFFERENT payload -> 409 IDEMPOTENCY_MISMATCH
    const differentPayload: CreateSalesReturnRequest = {
      ...payload,
      reason_code: 'DIFFERENT_PAYLOAD_REASON',
    };
    await expect(
      act(async () =>
        hookAfterRefresh.current.mutateAsync({
          branchId: MOCK_BRANCH_IDS.DOWNTOWN,
          payload: differentPayload,
          idempotencyKey: stableKey,
        })
      )
    ).rejects.toMatchObject({
      status: 409,
      code: 'IDEMPOTENCY_MISMATCH',
    });
  });

  it('rejects returns outside the 14-day window (422), self-approval (422), and ineligible approvers (403), clearing pending attempts on definitive 4xx', async () => {
    await setActivePharmacist('BranchLocal');
    const queryClient = createTestQueryClient();
    const { result: mutationHook } = renderHook(
      () => useCreateSalesReturnMutation(),
      { wrapper: createQueryWrapper(queryClient) }
    );

    // 1. 14-day return window exceeded -> 422 VALIDATION_ERROR
    try {
      await act(async () =>
        mutationHook.current.mutateAsync({
          branchId: MOCK_BRANCH_IDS.DOWNTOWN,
          payload: {
            invoice_id: MOCK_SALES_IDS.INVOICE_DT_EXPIRED_WINDOW,
            reason_code: 'LATE_RETURN',
            lines: [
              {
                invoice_line_id: MOCK_SALES_IDS.INVOICE_LINE_DT_3_PAN,
                quantity_base: 24,
                disposition: 'RESTOCK',
              },
            ],
          },
        })
      );
      expect.fail('Expected 422 VALIDATION_ERROR for expired 14-day window.');
    } catch (error: unknown) {
      expect(error).toBeInstanceOf(ApiClientError);
      expect(error).toMatchObject({
        status: 422,
        code: 'VALIDATION_ERROR',
      });
      if (error instanceof ApiClientError) {
        expect(error.details).toContainEqual(
          expect.objectContaining({
            field: 'invoice_id',
            issue: 'Sales return window of 14 days has expired.',
          })
        );
      }
    }
    expect(
      posSessionStorage.getPendingAttempt({
        branchId: MOCK_BRANCH_IDS.DOWNTOWN,
        operation: CREATE_SALES_RETURN_OPERATION,
        entityId: MOCK_SALES_IDS.INVOICE_DT_EXPIRED_WINDOW,
      })
    ).toBeNull();

    // 2. Self-approval (approved_by_employee_id === receiver) -> 422 VALIDATION_ERROR
    await expect(
      act(async () =>
        mutationHook.current.mutateAsync({
          branchId: MOCK_BRANCH_IDS.DOWNTOWN,
          payload: {
            invoice_id: MOCK_SALES_IDS.INVOICE_DT_PAID,
            reason_code: 'SELF_APPROVE_CHECK',
            approved_by_employee_id: PHARMACIST_MOCK_USER.employee_id,
            lines: [
              {
                invoice_line_id: MOCK_SALES_IDS.INVOICE_LINE_DT_2_VIT,
                quantity_base: 1,
                disposition: 'RESTOCK',
              },
            ],
          },
        })
      )
    ).rejects.toMatchObject({
      status: 422,
      code: 'VALIDATION_ERROR',
      details: [
        expect.objectContaining({
          field: 'approved_by_employee_id',
        }),
      ],
    });
    expect(
      posSessionStorage.getPendingAttempt({
        branchId: MOCK_BRANCH_IDS.DOWNTOWN,
        operation: CREATE_SALES_RETURN_OPERATION,
        entityId: MOCK_SALES_IDS.INVOICE_DT_PAID,
      })
    ).toBeNull();

    // 3. Ineligible approvers -> 403 FORBIDDEN (Cashier, inactive employee, wrong-branch pharmacist)
    for (const ineligibleApproverId of [
      MOCK_SALES_EMPLOYEE_IDS.CASHIER_YOUSSEF,
      MOCK_SALES_EMPLOYEE_IDS.INACTIVE_SALMA,
      MOCK_SALES_EMPLOYEE_IDS.PHARM_ALX_NADIA,
    ]) {
      await expect(
        act(async () =>
          mutationHook.current.mutateAsync({
            branchId: MOCK_BRANCH_IDS.DOWNTOWN,
            payload: {
              invoice_id: MOCK_SALES_IDS.INVOICE_DT_PAID,
              reason_code: 'INELIGIBLE_APPROVER',
              approved_by_employee_id: ineligibleApproverId,
              lines: [
                {
                  invoice_line_id: MOCK_SALES_IDS.INVOICE_LINE_DT_2_VIT,
                  quantity_base: 1,
                  disposition: 'RESTOCK',
                },
              ],
            },
          })
        )
      ).rejects.toMatchObject({
        status: 403,
        code: 'FORBIDDEN',
      });
      expect(
        posSessionStorage.getPendingAttempt({
          branchId: MOCK_BRANCH_IDS.DOWNTOWN,
          operation: CREATE_SALES_RETURN_OPERATION,
          entityId: MOCK_SALES_IDS.INVOICE_DT_PAID,
        })
      ).toBeNull();
    }
  });

  it('guards disabled/blank return queries and invalidates returns, invoices, and inventory caches after create', async () => {
    setMockCapabilities({ stage: 2, runtime_mode: 'BranchLocal' });

    const queryClient = createTestQueryClient();
    const wrapper = createQueryWrapper(queryClient);

    // 1. Enabled guards prevent firing requests with undefined/blank returnId or enabled: false
    const { result: idleHooks } = renderHook(
      () => ({
        listDisabled: useSalesReturnsQuery({}, { enabled: false }),
        detailUndefined: useSalesReturnQuery(undefined),
        detailBlank: useSalesReturnQuery('   '),
        detailDisabled: useSalesReturnQuery(MOCK_SALES_IDS.RETURN_DT_RESTOCK, {
          enabled: false,
        }),
      }),
      { wrapper }
    );

    expect(idleHooks.current.listDisabled.fetchStatus).toBe('idle');
    expect(idleHooks.current.detailUndefined.fetchStatus).toBe('idle');
    expect(idleHooks.current.detailBlank.fetchStatus).toBe('idle');
    expect(idleHooks.current.detailDisabled.fetchStatus).toBe('idle');

    // 2. Seed return list, invoice list, invoice detail, and inventory caches before mutation
    const targetInvoiceId = MOCK_SALES_IDS.INVOICE_DT_PAID;
    queryClient.setQueryData(salesKeys.returns.list(), {
      items: [],
      page: 1,
      page_size: 25,
      total_count: 0,
      next_cursor: null,
    });
    queryClient.setQueryData(salesKeys.invoices.list(), {
      items: [],
      page: 1,
      page_size: 25,
      total_count: 0,
      next_cursor: null,
    });
    queryClient.setQueryData(salesKeys.invoices.detail(targetInvoiceId), {
      invoice_id: targetInvoiceId,
    });
    queryClient.setQueryData([...INVENTORY_BALANCES_KEY, 'list'], []);
    queryClient.setQueryData([...INVENTORY_SUMMARY_KEY, 'detail'], {});
    queryClient.setQueryData([...INVENTORY_TRANSACTIONS_KEY, 'list'], []);

    const invalidateSpy = vi.spyOn(queryClient, 'invalidateQueries');

    const { result: mutationHook } = renderHook(
      () => useCreateSalesReturnMutation(),
      { wrapper }
    );

    await act(async () =>
      mutationHook.current.mutateAsync({
        branchId: MOCK_BRANCH_IDS.DOWNTOWN,
        payload: {
          invoice_id: targetInvoiceId,
          reason_code: 'CACHE_INVALIDATION_CHECK',
          lines: [
            {
              invoice_line_id: MOCK_SALES_IDS.INVOICE_LINE_DT_2_VIT,
              quantity_base: 1,
              disposition: 'RESTOCK',
            },
          ],
        },
      })
    );

    const invalidatedKeys = invalidateSpy.mock.calls.map(
      (call) => call[0]?.queryKey
    );
    expect(invalidatedKeys).toContainEqual(salesKeys.returns.lists());
    expect(invalidatedKeys).toContainEqual(salesKeys.invoices.lists());
    expect(invalidatedKeys).toContainEqual(salesKeys.invoices.summaries());
    expect(invalidatedKeys).toContainEqual(
      salesKeys.invoices.detail(targetInvoiceId)
    );
    expect(invalidatedKeys).toContainEqual(INVENTORY_BALANCES_KEY);
    expect(invalidatedKeys).toContainEqual(INVENTORY_SUMMARY_KEY);
    expect(invalidatedKeys).toContainEqual(INVENTORY_TRANSACTIONS_KEY);
    expect(invalidatedKeys).toContainEqual(localNodeKeys.all);
    expect(invalidatedKeys).toContainEqual(DASHBOARD_OVERVIEW_QUERY_KEY);

    expect(
      queryClient.getQueryState(salesKeys.returns.list())?.isInvalidated
    ).toBe(true);
    expect(
      queryClient.getQueryState(salesKeys.invoices.list())?.isInvalidated
    ).toBe(true);
    expect(
      queryClient.getQueryState(salesKeys.invoices.detail(targetInvoiceId))
        ?.isInvalidated
    ).toBe(true);
    expect(
      queryClient.getQueryState([...INVENTORY_BALANCES_KEY, 'list'])
        ?.isInvalidated
    ).toBe(true);
    expect(
      queryClient.getQueryState([...INVENTORY_SUMMARY_KEY, 'detail'])
        ?.isInvalidated
    ).toBe(true);
    expect(
      queryClient.getQueryState([...INVENTORY_TRANSACTIONS_KEY, 'list'])
        ?.isInvalidated
    ).toBe(true);
  });

  it('lists eligible return approvers via useEligibleReturnApproversQuery, guards blank branchId, excludes caller, and rejects non-array responses', async () => {
    await setActivePharmacist('BranchLocal');

    await expect(listEligibleReturnApprovers('   ')).rejects.toThrowError(
      'branchId is required.'
    );

    const queryClient = createTestQueryClient();
    const wrapper = createQueryWrapper(queryClient);

    const { result: idleHooks } = renderHook(
      () => ({
        undefinedBranch: useEligibleReturnApproversQuery(undefined),
        blankBranch: useEligibleReturnApproversQuery('   '),
        disabledBranch: useEligibleReturnApproversQuery(
          MOCK_BRANCH_IDS.DOWNTOWN,
          { enabled: false }
        ),
      }),
      { wrapper }
    );
    expect(idleHooks.current.undefinedBranch.fetchStatus).toBe('idle');
    expect(idleHooks.current.blankBranch.fetchStatus).toBe('idle');
    expect(idleHooks.current.disabledBranch.fetchStatus).toBe('idle');

    const { result: approversHook } = renderHook(
      () => useEligibleReturnApproversQuery(MOCK_BRANCH_IDS.DOWNTOWN),
      { wrapper }
    );
    await waitFor(() => expect(approversHook.current.isSuccess).toBe(true));

    const approvers = approversHook.current.data ?? [];
    expect(approvers.length).toBeGreaterThanOrEqual(2);
    // Excludes caller (Sarah Nabil), Cashiers, and inactive employees
    expect(
      approvers.some(
        (item) => item.employee_id === PHARMACIST_MOCK_USER.employee_id
      )
    ).toBe(false);
    expect(
      approvers.every(
        (item) => item.role === 'Admin' || item.role === 'Pharmacist'
      )
    ).toBe(true);
    expect(
      queryClient.getQueryData(
        salesKeys.returns.eligibleApprovers(MOCK_BRANCH_IDS.DOWNTOWN)
      )
    ).toEqual(approvers);

    // Rejects non-array response with INVALID_RESPONSE
    server.use(
      http.get('*/api/v1/sales-returns/eligible-approvers', () =>
        HttpResponse.json({ items: [] })
      )
    );
    await expect(
      listEligibleReturnApprovers(MOCK_BRANCH_IDS.DOWNTOWN)
    ).rejects.toMatchObject({
      code: 'INVALID_RESPONSE',
    });
  });

  it('coalesces simultaneous submissions of one refund and rejects a conflicting body', async () => {
    await setActivePharmacist('BranchLocal');
    const variables = {
      branchId: MOCK_BRANCH_IDS.DOWNTOWN,
      returnId: MOCK_SALES_IDS.RETURN_DT_RESTOCK,
    };
    let requests = 0;
    server.use(
      http.post('*/api/v1/sales-returns/:id/refund', async () => {
        requests++;
        await delay(35);
        return HttpResponse.json(
          {
            error: {
              code: 'INTERNAL_SERVER_ERROR',
              message: 'Temporary',
              details: [],
              trace_id: 'test',
            },
          },
          { status: 503 }
        );
      })
    );
    const { result } = renderHook(() => useSettleSalesReturnRefundMutation(), {
      wrapper: createQueryWrapper(createTestQueryClient()),
    });
    const submit = result.current.mutateAsync;
    await Promise.all([
      expect(submit(variables)).rejects.toMatchObject({ status: 503 }),
      expect(submit(variables)).rejects.toMatchObject({ status: 503 }),
      expect(
        submit({ ...variables, payload: { note: 'Other' } })
      ).rejects.toThrow(/pending/),
    ]);
    expect(requests).toBe(1);
  });

  it('keeps uncertain settlements isolated by branch, return and content until a definitive rejection', async () => {
    await setActivePharmacist('BranchLocal');
    const variables = {
      branchId: MOCK_BRANCH_IDS.DOWNTOWN,
      returnId: MOCK_SALES_IDS.RETURN_DT_RESTOCK,
      payload: { note: 'Counter A' },
    };
    const scope = {
      branchId: variables.branchId,
      entityId: variables.returnId,
      operation: 'sales-returns:settle-refund',
    };
    const keys: string[] = [];
    const replies: [number, string][] = [
      [503, 'INTERNAL_SERVER_ERROR'],
      [403, 'FORBIDDEN_BRANCH'],
      [409, 'IDEMPOTENCY_MISMATCH'],
      [403, 'FORBIDDEN_BRANCH'],
      [404, 'NOT_FOUND'],
      [422, 'VALIDATION_ERROR'],
      [409, 'INVALID_STATE_TRANSITION'],
    ];
    server.use(
      http.post('*/api/v1/sales-returns/:id/refund', ({ request }) => {
        keys.push(request.headers.get('Idempotency-Key') ?? '');
        const [status, code] = replies.shift() ?? [
          500,
          'INTERNAL_SERVER_ERROR',
        ];
        return HttpResponse.json(
          {
            error: {
              code,
              message: 'Settlement failed',
              details: [],
              trace_id: 'retry',
            },
          },
          { status }
        );
      })
    );
    const { result } = renderHook(() => useSettleSalesReturnRefundMutation(), {
      wrapper: createQueryWrapper(createTestQueryClient()),
    });
    const submit = result.current.mutateAsync;
    await expect(submit(variables)).rejects.toMatchObject({ status: 503 });
    const first = posSessionStorage.getPendingAttempt(scope);
    expect(first?.idempotencyKey).toBe(keys[0]);
    expect(keys[0]).toBeTruthy();
    await expect(
      submit({ ...variables, payload: { note: 'Counter B' } })
    ).rejects.toThrow(/pending/);
    await expect(
      submit({ ...variables, idempotencyKey: 'replacement' })
    ).rejects.toThrow(/pending/);
    expect(keys).toHaveLength(1);
    await expect(
      submit({ ...variables, branchId: MOCK_BRANCH_IDS.ALEXANDRIA })
    ).rejects.toMatchObject({ status: 403 });
    expect(keys[1]).not.toBe(keys[0]);
    expect(
      posSessionStorage.getPendingAttempt({
        ...scope,
        branchId: MOCK_BRANCH_IDS.ALEXANDRIA,
      })
    ).toBeNull();
    for (const status of [409, 403, 404, 422]) {
      await expect(submit(variables)).rejects.toMatchObject({ status });
      expect(keys.at(-1)).toBe(keys[0]);
      if (status !== 422)
        expect(posSessionStorage.getPendingAttempt(scope)).toEqual(first);
    }
    expect(posSessionStorage.getPendingAttempt(scope)).toBeNull();
    await expect(submit(variables)).rejects.toMatchObject({ status: 409 });
    expect(keys.at(-1)).not.toBe(keys[0]);
    expect(posSessionStorage.getPendingAttempt(scope)).toBeNull();
  });

  it('settles a deferred refund via useSettleSalesReturnRefundMutation, defaults CASH + Idempotency-Key, and invalidates all 7 cache targets', async () => {
    await setActivePharmacist('BranchLocal');

    await expect(settleSalesReturnRefund('   ')).rejects.toThrowError(
      'returnId is required.'
    );

    // Create a POSTED + NOT_REFUNDED return first
    const pendingReturn = await createSalesReturn(
      {
        invoice_id: MOCK_SALES_IDS.INVOICE_DT_PAID,
        reason_code: 'DEFERRED_REFUND_TEST',
        issue_cash_refund: false,
        lines: [
          {
            invoice_line_id: MOCK_SALES_IDS.INVOICE_LINE_DT_2_VIT,
            quantity_base: 1,
            disposition: 'RESTOCK',
          },
        ],
      },
      { idempotencyKey: 'create-deferred-for-hook-0001' }
    );
    expect(pendingReturn.refund_status).toBe('NOT_REFUNDED');
    expect(pendingReturn.refund).toBeNull();

    const capturedHeaders: string[] = [];
    const capturedBodies: unknown[] = [];
    const listener = async ({ request }: { request: Request }) => {
      if (
        request.method === 'POST' &&
        request.url.includes(
          `/api/v1/sales-returns/${pendingReturn.return_id}/refund`
        )
      ) {
        const key = request.headers.get('Idempotency-Key');
        if (key) {
          capturedHeaders.push(key);
        }
        const raw = await request.clone().text();
        if (raw) {
          capturedBodies.push(JSON.parse(raw));
        }
      }
    };
    server.events.on('request:start', listener);

    const queryClient = createTestQueryClient();
    const wrapper = createQueryWrapper(queryClient);
    const invalidateSpy = vi.spyOn(queryClient, 'invalidateQueries');

    const { result: settleHook } = renderHook(
      () => useSettleSalesReturnRefundMutation(),
      { wrapper }
    );

    const variables = {
      branchId: pendingReturn.branch_id,
      returnId: pendingReturn.return_id,
      invoiceId: MOCK_SALES_IDS.INVOICE_DT_PARTIAL_RETURN,
      payload: { note: 'Customer collected cash later' },
    };
    const [settled, second] = await act(async () =>
      Promise.all([
        settleHook.current.mutateAsync(variables),
        settleHook.current.mutateAsync(variables),
      ])
    );
    expect(second).toEqual(settled);
    expect(
      invalidateSpy.mock.calls.filter(
        ([filters]) => filters?.queryKey === DASHBOARD_OVERVIEW_QUERY_KEY
      )
    ).toHaveLength(1);
    server.events.removeListener('request:start', listener);

    expect(settled.return_id).toBe(pendingReturn.return_id);
    expect(settled.refund_status).toBe('REFUNDED');
    expect(settled.refund_amount).toBe(136.8);
    expect(settled.refund).toMatchObject({
      sales_return_id: pendingReturn.return_id,
      amount: 136.8,
      method: 'CASH',
    });

    expect(capturedHeaders).toHaveLength(1);
    expect((capturedHeaders[0] ?? '').length).toBeGreaterThanOrEqual(16);
    expect(capturedBodies[0]).toMatchObject({
      refund_method: 'CASH',
      note: 'Customer collected cash later',
    });

    const invalidatedKeys = invalidateSpy.mock.calls.map(
      (call) => call[0]?.queryKey
    );
    expect(invalidatedKeys).toContainEqual(salesKeys.returns.lists());
    expect(invalidatedKeys).toContainEqual(
      salesKeys.returns.detail(pendingReturn.return_id)
    );
    expect(invalidatedKeys).toContainEqual(salesKeys.invoices.lists());
    expect(invalidatedKeys).toContainEqual(salesKeys.invoices.summaries());
    expect(invalidatedKeys).toContainEqual(
      salesKeys.invoices.detail(settled.invoice_id)
    );
    expect(invalidatedKeys).toContainEqual(
      salesKeys.invoices.detail(MOCK_SALES_IDS.INVOICE_DT_PARTIAL_RETURN)
    );
    expect(invalidatedKeys).toContainEqual(localNodeKeys.all);
    expect(invalidatedKeys).toContainEqual(DASHBOARD_OVERVIEW_QUERY_KEY);
  });
});

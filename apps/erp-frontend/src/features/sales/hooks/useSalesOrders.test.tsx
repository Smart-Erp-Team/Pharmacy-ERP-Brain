// @vitest-environment jsdom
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
import {
  getMockSalesStockBalances,
  setMockSalesProductPrice,
  setMockSalesStock,
} from '../../../mocks/salesHandlers';
import {
  MOCK_BATCH_IDS,
  MOCK_BRANCH_IDS,
  MOCK_PRODUCT_IDS,
  MOCK_PRODUCT_UOM_IDS,
  MOCK_SALES_IDS,
} from '../../../mocks/salesSeed';
import { loginMockSalesUser } from '../../../test/loginMockSalesUser';
import { useAuthStore } from '../../../stores/authStore';
import type {
  CompleteSalesOrderRequest,
  CreateSalesOrderRequest,
  NormalizedCompleteSalesOrderResult,
  NormalizedSalesOrder,
} from '../../../types/api';
import {
  cancelSalesOrder,
  completeSalesOrder,
  createSalesOrder,
  getSalesOrderById,
  listSalesOrders,
  replaceSalesOrderLines,
} from '../api/salesOrdersApi';
import { salesKeys } from './salesKeys';
import {
  useCancelSalesOrderMutation,
  useCompleteSalesOrderMutation,
  useCreateSalesOrderMutation,
  useReplaceSalesOrderLinesMutation,
  useSalesOrderQuery,
  useSalesOrdersQuery,
} from './useSalesOrders';

const server = setupServer(...handlers);

const initialAuthState = useAuthStore.getState();

let activeQueryClients: QueryClient[] = [];

function createTestQueryClient(): QueryClient {
  const client = new QueryClient({
    defaultOptions: {
      queries: { retry: false, gcTime: Infinity },
      mutations: { retry: false },
    },
  });
  activeQueryClients.push(client);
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

beforeEach(async () => {
  resetMockCapabilities();
  resetMockAuth();
  resetMockSales();
  posSessionStorage.clearAllPosSessionStorage();
  tokenStorage.clearTokens();
  useAuthStore.setState(initialAuthState, true);
  setMockCapabilities({ stage: 2, runtime_mode: 'BranchLocal' });
  await loginMockSalesUser('cashier');
});

afterEach(() => {
  server.events.removeAllListeners();
  server.resetHandlers();
  for (const client of activeQueryClients) {
    client.clear();
  }
  activeQueryClients = [];
  posSessionStorage.clearAllPosSessionStorage();
  tokenStorage.clearTokens();
  useAuthStore.setState(initialAuthState, true);
  resetMockAuth();
  resetMockCapabilities();
  cleanup();
  vi.restoreAllMocks();
});

afterAll(() => server.close());

describe('salesOrdersApi wire contract & normalization', () => {
  it('covers all 6 Sales Orders endpoints with exact method, path, query params, request bodies, headers, and normalized responses', async () => {
    const capturedRequests: Array<{
      method: string;
      url: string;
      idempotencyKey: string | null;
      body: unknown;
    }> = [];

    server.events.on('request:start', async ({ request }) => {
      if (!request.url.includes('/api/v1/sales-orders')) {
        return;
      }
      const cloned = request.clone();
      const text = await cloned.text().catch(() => '');
      let parsedBody: unknown = undefined;
      if (text.trim().length > 0) {
        try {
          parsedBody = JSON.parse(text);
        } catch {
          parsedBody = text;
        }
      }
      capturedRequests.push({
        method: request.method,
        url: request.url,
        idempotencyKey: request.headers.get('Idempotency-Key'),
        body: parsedBody,
      });
    });

    // 1. GET /api/v1/sales-orders with filters & blank-param stripping
    const listed = await listSalesOrders({
      branch_id: ` ${MOCK_BRANCH_IDS.DOWNTOWN} `,
      status: 'DRAFT',
      from_date: '2020-01-01',
      to_date: '2099-12-31',
      page: 1,
      page_size: 10,
    });
    expect(listed.page).toBe(1);
    expect(listed.page_size).toBe(10);
    expect(listed.items.length).toBeGreaterThanOrEqual(1);
    expect(
      listed.items.every(
        (item) =>
          item.branch_id === MOCK_BRANCH_IDS.DOWNTOWN &&
          item.order_status === 'DRAFT'
      )
    ).toBe(true);

    const listReq = capturedRequests[0];
    expect(listReq?.method).toBe('GET');
    const listUrl = new URL(listReq?.url ?? '');
    expect(listUrl.pathname).toBe('/api/v1/sales-orders');
    expect(listUrl.searchParams.get('branch_id')).toBe(
      MOCK_BRANCH_IDS.DOWNTOWN
    );
    expect(listUrl.searchParams.get('status')).toBe('DRAFT');
    expect(listUrl.searchParams.get('from_date')).toBe('2020-01-01T00:00:00Z');
    expect(listUrl.searchParams.get('to_date')).toBe(
      '2099-12-31T23:59:59.999999Z'
    );
    expect(listUrl.searchParams.get('page')).toBe('1');
    expect(listUrl.searchParams.get('page_size')).toBe('10');

    // 2. GET /api/v1/sales-orders/:id
    const fetched = await getSalesOrderById(MOCK_SALES_IDS.ORDER_DT_DRAFT);
    expect(fetched.sales_order_id).toBe(MOCK_SALES_IDS.ORDER_DT_DRAFT);
    expect(fetched.order_status).toBe('DRAFT');
    expect(fetched.lines).toHaveLength(2);
    expect(capturedRequests[1]?.method).toBe('GET');
    expect(new URL(capturedRequests[1]?.url ?? '').pathname).toBe(
      `/api/v1/sales-orders/${MOCK_SALES_IDS.ORDER_DT_DRAFT}`
    );

    // 3. POST /api/v1/sales-orders
    const createPayload: CreateSalesOrderRequest = {
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
      lines: [
        {
          product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
          product_uom_id: MOCK_PRODUCT_UOM_IDS.AUGMENTIN_BOX,
          entered_qty: 1,
        },
      ],
    };
    const created = await createSalesOrder(createPayload, {
      idempotencyKey: 'wire-create-key-0001',
    });
    expect(created.order_status).toBe('DRAFT');
    expect(created.estimated_grand_total).toBe(138);
    expect(created.idempotency_key).toBe('wire-create-key-0001');
    expect(capturedRequests[2]).toMatchObject({
      method: 'POST',
      idempotencyKey: 'wire-create-key-0001',
      body: createPayload,
    });

    // 4. PUT /api/v1/sales-orders/:id/lines
    const replacePayload = {
      lines: [
        {
          product_id: MOCK_PRODUCT_IDS.PANADOL_EXTRA,
          product_uom_id: MOCK_PRODUCT_UOM_IDS.PANADOL_BOX,
          entered_qty: 2,
        },
      ],
    };
    const replaced = await replaceSalesOrderLines(
      created.sales_order_id,
      replacePayload,
      { idempotencyKey: 'wire-replace-key-0001' }
    );
    expect(replaced.sales_order_id).toBe(created.sales_order_id);
    expect(replaced.lines).toHaveLength(1);
    expect(replaced.lines[0]?.product_id).toBe(MOCK_PRODUCT_IDS.PANADOL_EXTRA);
    expect(replaced.estimated_subtotal).toBe(110);
    expect(replaced.estimated_tax_total).toBe(5.5);
    expect(replaced.estimated_grand_total).toBe(115.5);
    expect(capturedRequests[3]).toMatchObject({
      method: 'PUT',
      idempotencyKey: 'wire-replace-key-0001',
      body: replacePayload,
    });
    expect(new URL(capturedRequests[3]?.url ?? '').pathname).toBe(
      `/api/v1/sales-orders/${created.sales_order_id}/lines`
    );

    // 5. POST /api/v1/sales-orders/:id/complete (strictly NormalizedCompleteSalesOrderResult)
    const completePayload: CompleteSalesOrderRequest = {
      cash_tendered_amount: 120,
      method: 'CASH',
      note: 'Paid exact cash + change',
    };
    const completed: NormalizedCompleteSalesOrderResult =
      await completeSalesOrder(created.sales_order_id, completePayload, {
        idempotencyKey: 'wire-complete-key-0001',
      });
    expect(completed.sales_order_id).toBe(created.sales_order_id);
    expect(completed.order_status).toBe('COMPLETED');
    expect(completed.invoice_status).toBe('ISSUED');
    expect(completed.payment_status).toBe('PAID');
    expect(completed.grand_total).toBe(115.5);
    expect(completed.payment.cash_tendered_amount).toBe(120);
    expect(completed.payment.change_amount).toBe(4.5);
    expect(completed.inventory_txn_id).toBeTruthy();
    expect(completed.inventory_txn_no).toBeTruthy();
    expect('payments' in completed).toBe(false);
    expect(capturedRequests[4]).toMatchObject({
      method: 'POST',
      idempotencyKey: 'wire-complete-key-0001',
      body: completePayload,
    });
    expect(new URL(capturedRequests[4]?.url ?? '').pathname).toBe(
      `/api/v1/sales-orders/${created.sales_order_id}/complete`
    );

    // 6. POST /api/v1/sales-orders/:id/cancel (with payload and with omitted payload)
    const cancelled = await cancelSalesOrder(
      MOCK_SALES_IDS.ORDER_DT_DRAFT,
      { reason: 'Customer changed mind' },
      { idempotencyKey: 'wire-cancel-key-0001' }
    );
    expect(cancelled.sales_order_id).toBe(MOCK_SALES_IDS.ORDER_DT_DRAFT);
    expect(cancelled.order_status).toBe('CANCELLED');
    expect(capturedRequests[5]).toMatchObject({
      method: 'POST',
      idempotencyKey: 'wire-cancel-key-0001',
      body: { reason: 'Customer changed mind' },
    });
    expect(new URL(capturedRequests[5]?.url ?? '').pathname).toBe(
      `/api/v1/sales-orders/${MOCK_SALES_IDS.ORDER_DT_DRAFT}/cancel`
    );

    const draftForEmptyCancel = await createSalesOrder(createPayload, {
      idempotencyKey: 'wire-create-for-empty-cancel',
    });
    const cancelledNoBody = await cancelSalesOrder(
      draftForEmptyCancel.sales_order_id,
      undefined,
      { idempotencyKey: 'wire-cancel-key-0002' }
    );
    expect(cancelledNoBody.order_status).toBe('CANCELLED');
  });

  it('encodes orderId, omits blank query filters, guards blank IDs, and converts ContractValidationError to ApiClientError INVALID_RESPONSE', async () => {
    await expect(getSalesOrderById('   ')).rejects.toThrow(
      'orderId is required.'
    );
    await expect(replaceSalesOrderLines(' ', { lines: [] })).rejects.toThrow(
      'orderId is required.'
    );
    await expect(
      completeSalesOrder('', { cash_tendered_amount: 100 })
    ).rejects.toThrow('orderId is required.');
    await expect(cancelSalesOrder('   ')).rejects.toThrow(
      'orderId is required.'
    );

    const seenUrls: string[] = [];
    server.use(
      http.get('*/api/v1/sales-orders', ({ request }) => {
        seenUrls.push(request.url);
        return HttpResponse.json({
          items: [
            {
              sales_order_id: MOCK_SALES_IDS.ORDER_DT_DRAFT,
              branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
              order_no: 'POS-MED-DT-0003',
              channel: 'POS',
              order_status: 'DRAFT',
              currency_code: 'EGP',
              estimated_grand_total: '274.80',
              line_count: 2,
              created_by_employee_id: 'emp-1',
              created_at: '2026-11-30T10:00:00Z',
              completed_at: null,
            },
          ],
          page: 1,
          page_size: 25,
          total_count: 1,
          next_cursor: null,
        });
      }),
      http.get('*/api/v1/sales-orders/:id', ({ request }) => {
        seenUrls.push(request.url);
        return HttpResponse.json({ invalid: true });
      })
    );

    await expect(
      listSalesOrders({ branch_id: '   ', from_date: ' ', to_date: '' })
    ).rejects.toMatchObject({
      code: 'INVALID_RESPONSE',
    });

    const listUrl = new URL(seenUrls[0] ?? '');
    expect(listUrl.searchParams.has('branch_id')).toBe(false);
    expect(listUrl.searchParams.has('from_date')).toBe(false);
    expect(listUrl.searchParams.has('to_date')).toBe(false);

    await expect(getSalesOrderById(' order/42 ')).rejects.toMatchObject({
      code: 'INVALID_RESPONSE',
    });
    expect(new URL(seenUrls[1] ?? '').pathname).toBe(
      '/api/v1/sales-orders/order%2F42'
    );
  });
});

describe('useSalesOrders hooks — queries, contract errors, durable idempotency & cache invalidation', () => {
  it('guards undefined/blank orderId via enabled and fetches list and detail queries through salesKeys', async () => {
    const queryClient = createTestQueryClient();
    const wrapper = createQueryWrapper(queryClient);

    const { result } = renderHook(
      () => ({
        idleUndefined: useSalesOrderQuery(undefined),
        idleBlank: useSalesOrderQuery('   '),
        disabledList: useSalesOrdersQuery({}, { enabled: false }),
        activeList: useSalesOrdersQuery({
          branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
        }),
        activeDetail: useSalesOrderQuery(MOCK_SALES_IDS.ORDER_DT_DRAFT),
      }),
      { wrapper }
    );

    expect(result.current.idleUndefined.fetchStatus).toBe('idle');
    expect(result.current.idleBlank.fetchStatus).toBe('idle');
    expect(result.current.disabledList.fetchStatus).toBe('idle');

    await waitFor(() => {
      expect(result.current.activeList.isSuccess).toBe(true);
      expect(result.current.activeDetail.isSuccess).toBe(true);
    });

    expect(result.current.activeList.data?.items.length).toBeGreaterThan(0);
    expect(result.current.activeDetail.data?.sales_order_id).toBe(
      MOCK_SALES_IDS.ORDER_DT_DRAFT
    );
    expect(
      queryClient.getQueryData(
        salesKeys.orders.detail(MOCK_SALES_IDS.ORDER_DT_DRAFT)
      )
    ).toEqual(result.current.activeDetail.data);
  });

  it('surfaces 409 OUT_OF_STOCK with per-line lines[i].quantity details, 409 INVALID_STATE_TRANSITION, 404 NOT_FOUND on Cloud writes, and 403 FORBIDDEN_BRANCH', async () => {
    const queryClient = createTestQueryClient();
    const wrapper = createQueryWrapper(queryClient);

    // 1. 409 OUT_OF_STOCK with lines[0].quantity details & clears pending attempt
    setMockSalesStock(
      MOCK_BRANCH_IDS.DOWNTOWN,
      MOCK_PRODUCT_IDS.AUGMENTIN_1G,
      MOCK_BATCH_IDS.MEDCARE_LOT_2601,
      0
    );
    setMockSalesStock(
      MOCK_BRANCH_IDS.DOWNTOWN,
      MOCK_PRODUCT_IDS.AUGMENTIN_1G,
      MOCK_BATCH_IDS.MEDCARE_LOT_2602,
      5
    );

    const { result: completeHook } = renderHook(
      () => useCompleteSalesOrderMutation(),
      { wrapper }
    );

    let outOfStockError: unknown = null;
    await act(async () => {
      try {
        await completeHook.current.mutateAsync({
          orderId: MOCK_SALES_IDS.ORDER_DT_DRAFT,
          branchId: MOCK_BRANCH_IDS.DOWNTOWN,
          payload: { cash_tendered_amount: 300, method: 'CASH' },
        });
      } catch (err: unknown) {
        outOfStockError = err;
      }
    });

    expect(outOfStockError).toBeInstanceOf(ApiClientError);
    expect(outOfStockError).toMatchObject({
      status: 409,
      code: 'OUT_OF_STOCK',
      details: [
        {
          field: 'lines[0].quantity',
          issue: expect.stringContaining('Insufficient sellable stock'),
        },
      ],
    });
    expect(
      posSessionStorage.getPendingAttempt({
        branchId: MOCK_BRANCH_IDS.DOWNTOWN,
        operation: 'sales-orders:complete',
        entityId: MOCK_SALES_IDS.ORDER_DT_DRAFT,
      })
    ).toBeNull();

    // 2. 409 INVALID_STATE_TRANSITION on already COMPLETED / CANCELLED orders
    const { result: mutHooks } = renderHook(
      () => ({
        replace: useReplaceSalesOrderLinesMutation(),
        cancel: useCancelSalesOrderMutation(),
        complete: useCompleteSalesOrderMutation(),
      }),
      { wrapper }
    );

    await expect(
      mutHooks.current.replace.mutateAsync({
        orderId: MOCK_SALES_IDS.ORDER_DT_COMPLETED_PAID,
        branchId: MOCK_BRANCH_IDS.DOWNTOWN,
        payload: {
          lines: [
            {
              product_id: MOCK_PRODUCT_IDS.PANADOL_EXTRA,
              product_uom_id: MOCK_PRODUCT_UOM_IDS.PANADOL_BOX,
              entered_qty: 1,
            },
          ],
        },
      })
    ).rejects.toMatchObject({
      status: 409,
      code: 'INVALID_STATE_TRANSITION',
    });

    await expect(
      mutHooks.current.cancel.mutateAsync({
        orderId: MOCK_SALES_IDS.ORDER_DT_CANCELLED,
        branchId: MOCK_BRANCH_IDS.DOWNTOWN,
        payload: { reason: 'Duplicate cancel' },
      })
    ).rejects.toMatchObject({
      status: 409,
      code: 'INVALID_STATE_TRANSITION',
    });

    await expect(
      mutHooks.current.complete.mutateAsync({
        orderId: MOCK_SALES_IDS.ORDER_DT_COMPLETED_PAID,
        branchId: MOCK_BRANCH_IDS.DOWNTOWN,
        payload: { cash_tendered_amount: 600, method: 'CASH' },
      })
    ).rejects.toMatchObject({
      status: 409,
      code: 'INVALID_STATE_TRANSITION',
    });

    // 3. 404 NOT_FOUND on Cloud runtime writes (reads remain allowed)
    setMockCapabilities({ stage: 2, runtime_mode: 'Cloud' });

    const cloudList = await listSalesOrders({
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
    });
    expect(cloudList.items.length).toBeGreaterThan(0);

    await expect(
      createSalesOrder({
        branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
        lines: [
          {
            product_id: MOCK_PRODUCT_IDS.PANADOL_EXTRA,
            product_uom_id: MOCK_PRODUCT_UOM_IDS.PANADOL_BOX,
            entered_qty: 1,
          },
        ],
      })
    ).rejects.toMatchObject({ status: 404, code: 'NOT_FOUND' });

    await expect(
      replaceSalesOrderLines(MOCK_SALES_IDS.ORDER_DT_DRAFT, {
        lines: [
          {
            product_id: MOCK_PRODUCT_IDS.PANADOL_EXTRA,
            product_uom_id: MOCK_PRODUCT_UOM_IDS.PANADOL_BOX,
            entered_qty: 1,
          },
        ],
      })
    ).rejects.toMatchObject({ status: 404, code: 'NOT_FOUND' });

    await expect(
      completeSalesOrder(MOCK_SALES_IDS.ORDER_DT_DRAFT, {
        cash_tendered_amount: 300,
      })
    ).rejects.toMatchObject({ status: 404, code: 'NOT_FOUND' });

    await expect(
      cancelSalesOrder(MOCK_SALES_IDS.ORDER_DT_DRAFT)
    ).rejects.toMatchObject({ status: 404, code: 'NOT_FOUND' });

    // 4. 403 FORBIDDEN_BRANCH when Downtown-assigned Cashier accesses Alexandria
    setMockCapabilities({ stage: 2, runtime_mode: 'BranchLocal' });
    await useAuthStore.getState().login({
      organization_code: 'MEDCARE',
      username: 'cashier',
      password: 'password123',
    });

    await expect(
      listSalesOrders({ branch_id: MOCK_BRANCH_IDS.ALEXANDRIA })
    ).rejects.toMatchObject({ status: 403, code: 'FORBIDDEN_BRANCH' });

    await expect(
      getSalesOrderById(MOCK_SALES_IDS.ORDER_ALX_DRAFT)
    ).rejects.toMatchObject({ status: 403, code: 'FORBIDDEN_BRANCH' });

    await expect(
      createSalesOrder({
        branch_id: MOCK_BRANCH_IDS.ALEXANDRIA,
        lines: [
          {
            product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
            product_uom_id: MOCK_PRODUCT_UOM_IDS.AUGMENTIN_BOX,
            entered_qty: 1,
          },
        ],
      })
    ).rejects.toMatchObject({ status: 403, code: 'FORBIDDEN_BRANCH' });
  });

  it('replays the exact Idempotency-Key across a network drop and simulated page Refresh, then generates a fresh key for a second identical order after completion', async () => {
    const createPayload: CreateSalesOrderRequest = {
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
      lines: [
        {
          product_id: MOCK_PRODUCT_IDS.PANADOL_EXTRA,
          product_uom_id: MOCK_PRODUCT_UOM_IDS.PANADOL_BOX,
          entered_qty: 1,
        },
      ],
    };

    const recordedCreateKeys: string[] = [];
    let dropNextCreate = true;

    server.use(
      http.post('*/api/v1/sales-orders', ({ request }) => {
        const key = request.headers.get('Idempotency-Key') ?? '';
        if (dropNextCreate) {
          recordedCreateKeys.push(key);
          dropNextCreate = false;
          return HttpResponse.error();
        }
        return undefined;
      })
    );

    // Mount 1: first attempt hits a network drop
    const qc1 = createTestQueryClient();
    const mount1 = renderHook(() => useCreateSalesOrderMutation(), {
      wrapper: createQueryWrapper(qc1),
    });

    await expect(
      mount1.result.current.mutateAsync({ payload: createPayload })
    ).rejects.toThrow();

    expect(recordedCreateKeys).toHaveLength(1);
    const pendingAfterDrop = posSessionStorage.getPendingAttempt({
      branchId: MOCK_BRANCH_IDS.DOWNTOWN,
      operation: 'sales-orders:create',
      entityId: null,
      signature: JSON.stringify(createPayload),
    });
    expect(pendingAfterDrop?.idempotencyKey).toBe(recordedCreateKeys[0]);

    // Simulate full browser Refresh: unmount React tree & discard QueryClient,
    // keeping sessionStorage intact.
    mount1.unmount();
    qc1.clear();
    server.resetHandlers();

    server.events.on('request:start', ({ request }) => {
      if (
        request.method === 'POST' &&
        new URL(request.url).pathname === '/api/v1/sales-orders'
      ) {
        recordedCreateKeys.push(request.headers.get('Idempotency-Key') ?? '');
      }
    });

    // Mount 2 (post-Refresh): retry with identical payload reuses the exact pending key
    const qc2 = createTestQueryClient();
    const mount2 = renderHook(() => useCreateSalesOrderMutation(), {
      wrapper: createQueryWrapper(qc2),
    });

    const firstOrder = await mount2.result.current.mutateAsync({
      payload: createPayload,
    });
    expect(recordedCreateKeys).toHaveLength(2);
    expect(recordedCreateKeys[1]).toBe(recordedCreateKeys[0]);
    expect(firstOrder.idempotency_key).toBe(recordedCreateKeys[0]);

    // Pending attempt was cleared on success
    expect(
      posSessionStorage.getPendingAttempt({
        branchId: MOCK_BRANCH_IDS.DOWNTOWN,
        operation: 'sales-orders:create',
        entityId: null,
      })
    ).toBeNull();

    // Starting a SECOND identical order after completion mints a fresh Idempotency-Key
    const secondOrder = await mount2.result.current.mutateAsync({
      payload: createPayload,
    });
    expect(recordedCreateKeys).toHaveLength(3);
    expect(recordedCreateKeys[2]).not.toBe(recordedCreateKeys[0]);
    expect(secondOrder.sales_order_id).not.toBe(firstOrder.sales_order_id);
    expect(secondOrder.idempotency_key).toBe(recordedCreateKeys[2]);
  });

  it('keeps checkout Idempotency-Key pending across 5xx/network drop & Refresh so retry completes once without double-charging', async () => {
    const completePayload: CompleteSalesOrderRequest = {
      cash_tendered_amount: 300,
      method: 'CASH',
      note: 'Cash checkout',
    };

    const recordedCompleteKeys: string[] = [];
    let failWith503 = true;

    server.use(
      http.post('*/api/v1/sales-orders/:id/complete', ({ request }) => {
        if (failWith503) {
          recordedCompleteKeys.push(
            request.headers.get('Idempotency-Key') ?? ''
          );
          failWith503 = false;
          return HttpResponse.json(
            {
              error: {
                code: 'INTERNAL_SERVER_ERROR',
                message: 'Temporary upstream outage.',
                details: [],
                trace_id: 'trace-503-checkout',
              },
            },
            { status: 503 }
          );
        }
        return undefined;
      })
    );

    const qc1 = createTestQueryClient();
    const mount1 = renderHook(() => useCompleteSalesOrderMutation(), {
      wrapper: createQueryWrapper(qc1),
    });

    await expect(
      mount1.result.current.mutateAsync({
        orderId: MOCK_SALES_IDS.ORDER_DT_DRAFT,
        branchId: MOCK_BRANCH_IDS.DOWNTOWN,
        payload: completePayload,
      })
    ).rejects.toMatchObject({ status: 503, code: 'INTERNAL_SERVER_ERROR' });

    expect(recordedCompleteKeys).toHaveLength(1);
    const pendingCheckout = posSessionStorage.getPendingAttempt({
      branchId: MOCK_BRANCH_IDS.DOWNTOWN,
      operation: 'sales-orders:complete',
      entityId: MOCK_SALES_IDS.ORDER_DT_DRAFT,
      signature: JSON.stringify(completePayload),
    });
    expect(pendingCheckout?.idempotencyKey).toBe(recordedCompleteKeys[0]);

    // Simulate Refresh
    mount1.unmount();
    qc1.clear();
    server.resetHandlers();

    const qc2 = createTestQueryClient();
    const mount2 = renderHook(() => useCompleteSalesOrderMutation(), {
      wrapper: createQueryWrapper(qc2),
    });

    const completedResult = await mount2.result.current.mutateAsync({
      orderId: MOCK_SALES_IDS.ORDER_DT_DRAFT,
      branchId: MOCK_BRANCH_IDS.DOWNTOWN,
      payload: completePayload,
    });

    expect(completedResult.payment.idempotency_key).toBe(
      recordedCompleteKeys[0]
    );
    expect(
      posSessionStorage.getPendingAttempt({
        branchId: MOCK_BRANCH_IDS.DOWNTOWN,
        operation: 'sales-orders:complete',
        entityId: MOCK_SALES_IDS.ORDER_DT_DRAFT,
      })
    ).toBeNull();

    // Server-side replay with the exact same key returns identical receipt with zero extra stock deduction
    const stockAfterFirstComplete = getMockSalesStockBalances(
      MOCK_BRANCH_IDS.DOWNTOWN
    );
    const replayedResult = await completeSalesOrder(
      MOCK_SALES_IDS.ORDER_DT_DRAFT,
      completePayload,
      { idempotencyKey: recordedCompleteKeys[0] }
    );
    expect(replayedResult.invoice_id).toBe(completedResult.invoice_id);
    expect(replayedResult.payment.payment_id).toBe(
      completedResult.payment.payment_id
    );
    expect(getMockSalesStockBalances(MOCK_BRANCH_IDS.DOWNTOWN)).toEqual(
      stockAfterFirstComplete
    );
  });

  it('updates order detail cache on create/replace/cancel and invalidates order, invoices.lists, and inventory (balances, summary, transactions) on complete', async () => {
    const queryClient = createTestQueryClient();
    const wrapper = createQueryWrapper(queryClient);

    const invalidateSpy = vi.spyOn(queryClient, 'invalidateQueries');

    // Seed caches so we can also observe `isInvalidated` flags directly
    queryClient.setQueryData(salesKeys.orders.list(), {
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
    queryClient.setQueryData(
      [
        ...INVENTORY_BALANCES_KEY,
        'list',
        { branch_id: MOCK_BRANCH_IDS.DOWNTOWN },
      ],
      { items: [], page: 1, page_size: 25, total_count: 0, next_cursor: null }
    );
    queryClient.setQueryData(
      [
        ...INVENTORY_SUMMARY_KEY,
        {
          branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
          product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
        },
      ],
      { total_available_qty_base: 350 }
    );
    queryClient.setQueryData(
      [
        ...INVENTORY_TRANSACTIONS_KEY,
        'list',
        { branch_id: MOCK_BRANCH_IDS.DOWNTOWN },
      ],
      { items: [], page: 1, page_size: 25, total_count: 0, next_cursor: null }
    );

    const { result } = renderHook(
      () => ({
        create: useCreateSalesOrderMutation(),
        replace: useReplaceSalesOrderLinesMutation(),
        complete: useCompleteSalesOrderMutation(),
        cancel: useCancelSalesOrderMutation(),
      }),
      { wrapper }
    );

    // Create -> populates detail cache & invalidates lists
    const created: NormalizedSalesOrder =
      await result.current.create.mutateAsync({
        payload: {
          branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
          lines: [
            {
              product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
              product_uom_id: MOCK_PRODUCT_UOM_IDS.AUGMENTIN_BOX,
              entered_qty: 1,
            },
          ],
        },
      });
    expect(
      queryClient.getQueryData(salesKeys.orders.detail(created.sales_order_id))
    ).toEqual(created);
    expect(invalidateSpy).toHaveBeenCalledWith({
      queryKey: salesKeys.orders.lists(),
    });
    expect(invalidateSpy).toHaveBeenCalledWith({
      queryKey: DASHBOARD_OVERVIEW_QUERY_KEY,
    });

    // Replace lines -> updates detail cache & invalidates lists
    invalidateSpy.mockClear();
    const replaced = await result.current.replace.mutateAsync({
      orderId: created.sales_order_id,
      branchId: MOCK_BRANCH_IDS.DOWNTOWN,
      payload: {
        lines: [
          {
            product_id: MOCK_PRODUCT_IDS.PANADOL_EXTRA,
            product_uom_id: MOCK_PRODUCT_UOM_IDS.PANADOL_BOX,
            entered_qty: 1,
          },
        ],
      },
    });
    expect(
      queryClient.getQueryData(salesKeys.orders.detail(created.sales_order_id))
    ).toEqual(replaced);
    expect(invalidateSpy).toHaveBeenCalledWith({
      queryKey: salesKeys.orders.lists(),
    });

    // Complete -> invalidates order detail, order lists, invoices lists, and inventory balances/summary/transactions
    invalidateSpy.mockClear();
    await result.current.complete.mutateAsync({
      orderId: created.sales_order_id,
      branchId: MOCK_BRANCH_IDS.DOWNTOWN,
      payload: { cash_tendered_amount: 100, method: 'CASH' },
    });

    const invalidatedKeys = invalidateSpy.mock.calls.map(
      (call) => call[0]?.queryKey
    );
    expect(invalidatedKeys).toContainEqual(
      salesKeys.orders.detail(created.sales_order_id)
    );
    expect(invalidatedKeys).toContainEqual(salesKeys.orders.lists());
    expect(invalidatedKeys).toContainEqual(salesKeys.invoices.lists());
    expect(invalidatedKeys).toContainEqual(salesKeys.invoices.summaries());
    expect(invalidatedKeys).toContainEqual(INVENTORY_BALANCES_KEY);
    expect(invalidatedKeys).toContainEqual(INVENTORY_SUMMARY_KEY);
    expect(invalidatedKeys).toContainEqual(INVENTORY_TRANSACTIONS_KEY);
    expect(invalidatedKeys).toContainEqual(localNodeKeys.all);
    expect(invalidatedKeys).toContainEqual(DASHBOARD_OVERVIEW_QUERY_KEY);

    expect(
      queryClient.getQueryState([
        ...INVENTORY_BALANCES_KEY,
        'list',
        { branch_id: MOCK_BRANCH_IDS.DOWNTOWN },
      ])?.isInvalidated
    ).toBe(true);
    expect(
      queryClient.getQueryState([
        ...INVENTORY_SUMMARY_KEY,
        {
          branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
          product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
        },
      ])?.isInvalidated
    ).toBe(true);
    expect(
      queryClient.getQueryState([
        ...INVENTORY_TRANSACTIONS_KEY,
        'list',
        { branch_id: MOCK_BRANCH_IDS.DOWNTOWN },
      ])?.isInvalidated
    ).toBe(true);

    // Cancel -> updates detail cache & invalidates lists
    invalidateSpy.mockClear();
    const cancelled = await result.current.cancel.mutateAsync({
      orderId: MOCK_SALES_IDS.ORDER_DT_DRAFT,
      branchId: MOCK_BRANCH_IDS.DOWNTOWN,
      payload: { reason: 'Customer walked out' },
    });
    expect(
      queryClient.getQueryData(
        salesKeys.orders.detail(MOCK_SALES_IDS.ORDER_DT_DRAFT)
      )
    ).toEqual(cancelled);
    expect(invalidateSpy).toHaveBeenCalledWith({
      queryKey: DASHBOARD_OVERVIEW_QUERY_KEY,
    });
    expect(invalidateSpy).toHaveBeenCalledWith({
      queryKey: salesKeys.orders.lists(),
    });
  });

  it('First Vertical Slice: Cashier logged in on BranchLocal creates a draft order, reprices via server catalog, and re-opens it via useSalesOrderQuery', async () => {
    setMockCapabilities({ stage: 2, runtime_mode: 'BranchLocal' });

    await useAuthStore.getState().login({
      organization_code: 'MEDCARE',
      username: 'cashier',
      password: 'password123',
    });

    const authState = useAuthStore.getState();
    expect(authState.isAuthenticated).toBe(true);
    expect(authState.currentUser?.role).toBe('Cashier');
    expect(authState.currentUser?.runtime_mode).toBe('BranchLocal');
    expect(authState.activeBranchId).toBe(MOCK_BRANCH_IDS.DOWNTOWN);

    const createClient = createTestQueryClient();
    const { result: writeHooks } = renderHook(
      () => ({
        create: useCreateSalesOrderMutation(),
        replace: useReplaceSalesOrderLinesMutation(),
      }),
      { wrapper: createQueryWrapper(createClient) }
    );

    const created = await writeHooks.current.create.mutateAsync({
      payload: {
        branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
        lines: [
          {
            product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
            product_uom_id: MOCK_PRODUCT_UOM_IDS.AUGMENTIN_BOX,
            entered_qty: 2,
          },
        ],
      },
    });

    expect(created.order_status).toBe('DRAFT');
    expect(created.created_by_employee_id).toBe(
      authState.currentUser?.employee_id
    );
    expect(created.lines[0]).toMatchObject({
      product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
      product_uom_id: MOCK_PRODUCT_UOM_IDS.AUGMENTIN_BOX,
      entered_qty: 2,
      conversion_snapshot: 14,
      quantity_base: 28,
      unit_price_snapshot: 138,
      tax_rate_snapshot: 0,
      line_total: 276,
    });
    expect(created.estimated_grand_total).toBe(276);

    // Server catalog price & tax rate change; replacing lines triggers server-authoritative repricing
    setMockSalesProductPrice(
      MOCK_PRODUCT_IDS.AUGMENTIN_1G,
      MOCK_PRODUCT_UOM_IDS.AUGMENTIN_BOX,
      150,
      0.05
    );

    const repriced = await writeHooks.current.replace.mutateAsync({
      orderId: created.sales_order_id,
      branchId: MOCK_BRANCH_IDS.DOWNTOWN,
      payload: {
        lines: [
          {
            product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
            product_uom_id: MOCK_PRODUCT_UOM_IDS.AUGMENTIN_BOX,
            entered_qty: 2,
          },
        ],
      },
    });

    expect(repriced.estimated_subtotal).toBe(300);
    expect(repriced.estimated_tax_total).toBe(15);
    expect(repriced.estimated_grand_total).toBe(315);

    // Re-open the draft order from a fresh QueryClient via useSalesOrderQuery
    const reopenClient = createTestQueryClient();
    const { result: reopenHook } = renderHook(
      () => useSalesOrderQuery(created.sales_order_id),
      { wrapper: createQueryWrapper(reopenClient) }
    );

    await waitFor(() => {
      expect(reopenHook.current.isSuccess).toBe(true);
    });

    expect(reopenHook.current.data).toMatchObject({
      sales_order_id: created.sales_order_id,
      order_status: 'DRAFT',
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
      estimated_subtotal: 300,
      estimated_tax_total: 15,
      estimated_grand_total: 315,
    });
    expect(reopenHook.current.data?.lines[0]).toMatchObject({
      product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
      product_uom_id: MOCK_PRODUCT_UOM_IDS.AUGMENTIN_BOX,
      unit_price_snapshot: 150,
      tax_rate_snapshot: 0.05,
      tax_amount_snapshot: 15,
      line_total: 315,
    });
  });

  it('preserves a pending checkout Idempotency-Key when a replay receives 409 IDEMPOTENCY_MISMATCH, 403, or 404 (SAL-12)', async () => {
    const queryClient = createTestQueryClient();
    const wrapper = createQueryWrapper(queryClient);
    const completePayload: CompleteSalesOrderRequest = {
      cash_tendered_amount: 300,
      method: 'CASH',
    };
    const scope = {
      branchId: MOCK_BRANCH_IDS.DOWNTOWN,
      operation: 'sales-orders:complete',
      entityId: MOCK_SALES_IDS.ORDER_DT_DRAFT,
      signature: JSON.stringify(completePayload),
    };
    posSessionStorage.setPendingAttempt(scope, 'saved-checkout-replay-key');

    const { result } = renderHook(() => useCompleteSalesOrderMutation(), {
      wrapper,
    });

    for (const [status, code] of [
      [409, 'IDEMPOTENCY_MISMATCH'],
      [403, 'FORBIDDEN_BRANCH'],
      [404, 'NOT_FOUND'],
    ] as const) {
      server.use(
        http.post('*/api/v1/sales-orders/:id/complete', () =>
          HttpResponse.json(
            {
              error: {
                code,
                message: `Replay error ${code}`,
                details: [],
                trace_id: `trace-${code}`,
              },
            },
            { status }
          )
        )
      );
      await expect(
        result.current.mutateAsync({
          orderId: MOCK_SALES_IDS.ORDER_DT_DRAFT,
          branchId: MOCK_BRANCH_IDS.DOWNTOWN,
          payload: completePayload,
        })
      ).rejects.toMatchObject({ status, code });
      expect(posSessionStorage.getPendingAttempt(scope)?.idempotencyKey).toBe(
        'saved-checkout-replay-key'
      );
    }
  });
});

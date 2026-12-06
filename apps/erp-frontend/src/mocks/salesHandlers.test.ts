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
  vi,
} from 'vitest';
import {
  normalizeApiErrorEnvelope,
  normalizeCanonicalCapabilities,
  normalizeCurrentUser,
  normalizeLoginResponse,
} from '../lib/api/normalizers';
import {
  normalizeStockBalance,
  normalizeInventoryTxn,
  normalizeInventorySummary,
} from '../lib/api/catalogInventoryNormalizers';
import { parsePagedResult } from '../lib/api/pagination';
import {
  normalizeCompleteSalesOrderResult,
  normalizeSalesInvoice,
  normalizeSalesInvoiceSummary,
  normalizeSalesOrder,
  normalizeSalesOrderSummary,
  normalizeSalesReturn,
  normalizeSalesReturnDetail,
  normalizeSalesReturnSummary,
} from '../lib/api/salesNormalizers';
import { useAuthStore } from '../stores/authStore';
import {
  CAPABILITIES_SESSION_KEY,
  CASHIER_MOCK_USER,
  handlers,
  resetMockAuth,
  resetMockCapabilities,
  resetMockSales,
  setMockCapabilities,
} from './handlers';
import {
  getMockSalesStockBalances,
  setMockSalesProductPrice,
  setMockSalesStock,
} from './salesHandlers';
import {
  MOCK_BATCH_IDS,
  MOCK_BRANCH_IDS,
  MOCK_LOCATION_IDS,
  MOCK_PRODUCT_IDS,
  MOCK_PRODUCT_UOM_IDS,
  MOCK_SALES_EMPLOYEE_IDS,
  MOCK_SALES_IDS,
} from './salesSeed';

const BASE_URL = 'http://localhost/api/v1';
const server = setupServer(...handlers);

async function apiFetch(
  path: string,
  options: {
    method?: string;
    token?: string;
    idempotencyKey?: string;
    body?: unknown;
  } = {}
): Promise<Response> {
  const headers = new Headers();
  if (options.body !== undefined) {
    headers.set('Content-Type', 'application/json');
  }
  if (options.token) {
    headers.set('Authorization', `Bearer ${options.token}`);
  }
  if (options.idempotencyKey !== undefined) {
    headers.set('Idempotency-Key', options.idempotencyKey);
  }
  return fetch(`${BASE_URL}${path}`, {
    method: options.method ?? 'GET',
    headers,
    body: options.body !== undefined ? JSON.stringify(options.body) : undefined,
  });
}

async function readInventoryLedger(token: string) {
  const path = '/inventory/transactions?branch_id=' + MOCK_BRANCH_IDS.DOWNTOWN;
  const response = await apiFetch(path, { token });
  expect(response.status).toBe(200);
  return parsePagedResult(await response.json(), path, (item) =>
    normalizeInventoryTxn(item)
  ).items;
}

async function readDowntownBalances(token: string) {
  const path = '/inventory/balances?branch_id=' + MOCK_BRANCH_IDS.DOWNTOWN;
  const response = await apiFetch(path, { token });
  expect(response.status).toBe(200);
  return parsePagedResult(await response.json(), path, (item) =>
    normalizeStockBalance(item)
  ).items;
}

async function loginAs(username: string): Promise<{
  accessToken: string;
  refreshToken: string;
  user: ReturnType<typeof normalizeCurrentUser>;
}> {
  const response = await apiFetch('/auth/login', {
    method: 'POST',
    body: {
      organization_code: 'MEDCARE',
      username,
      password: 'password123',
    },
  });
  expect(response.status).toBe(200);
  const parsed = normalizeLoginResponse(await response.json(), '/auth/login');
  return {
    accessToken: parsed.access_token,
    refreshToken: parsed.refresh_token,
    user: parsed.user,
  };
}

beforeAll(() => server.listen({ onUnhandledRequest: 'error' }));

beforeEach(() => {
  resetMockCapabilities();
  resetMockAuth();
  resetMockSales();
  useAuthStore.setState({
    currentUser: null,
    organizationCode: null,
    activeBranchId: null,
    isAuthenticated: false,
    isInitializing: false,
    initError: null,
  });
});

afterEach(() => {
  server.resetHandlers();
  resetMockCapabilities();
  resetMockAuth();
  resetMockSales();
});

afterAll(() => server.close());

describe('MSW /canonical/capabilities & Stage 1/2 Auth Parity', () => {
  it('preserves exact Stage 1 Cloud default for GET /canonical/capabilities', async () => {
    const res = await apiFetch('/canonical/capabilities');
    expect(res.status).toBe(200);
    const caps = normalizeCanonicalCapabilities(await res.json());
    expect(caps).toEqual({
      stage: 1,
      runtime_mode: 'Cloud',
      supported_reads: ['canonical.products', 'canonical.inventory'],
      supported_writes: [
        'canonical.configuration.products',
        'canonical.configuration.reorder_rules',
      ],
    });
  });

  it('switches capabilities across Stage 2 Cloud, BranchLocal, sessionStorage override, and reset', async () => {
    setMockCapabilities({ stage: 2, runtime_mode: 'Cloud' });
    let res = await apiFetch('/canonical/capabilities');
    expect(normalizeCanonicalCapabilities(await res.json())).toEqual({
      stage: 2,
      runtime_mode: 'Cloud',
      supported_reads: [
        'canonical.products',
        'canonical.inventory',
        'canonical.sales',
        'canonical.orders',
        'canonical.returns',
      ],
      supported_writes: [
        'canonical.configuration.products',
        'canonical.configuration.reorder_rules',
      ],
    });

    setMockCapabilities({ stage: 2, runtime_mode: 'BranchLocal' });
    res = await apiFetch('/canonical/capabilities');
    expect(normalizeCanonicalCapabilities(await res.json())).toEqual({
      stage: 2,
      runtime_mode: 'BranchLocal',
      supported_reads: [],
      supported_writes: [],
    });

    resetMockCapabilities();
    sessionStorage.setItem(
      CAPABILITIES_SESSION_KEY,
      JSON.stringify({ stage: 2, runtime_mode: 'Cloud' })
    );
    res = await apiFetch('/canonical/capabilities');
    expect(normalizeCanonicalCapabilities(await res.json()).stage).toBe(2);

    resetMockCapabilities();
    res = await apiFetch('/canonical/capabilities');
    expect(normalizeCanonicalCapabilities(await res.json())).toEqual({
      stage: 1,
      runtime_mode: 'Cloud',
      supported_reads: ['canonical.products', 'canonical.inventory'],
      supported_writes: [
        'canonical.configuration.products',
        'canonical.configuration.reorder_rules',
      ],
    });
  });

  it('supports Cashier login and emits Stage 1 vs Stage 2 scopes and runtime_mode across all 3 roles', async () => {
    // Stage 1 Cloud parity
    const stage1Admin = await loginAs('admin@medcare.test');
    expect(stage1Admin.user.role).toBe('Admin');
    expect(stage1Admin.user.branch_scope).toBe('ALL');
    expect(stage1Admin.user.scopes).toEqual([
      'user:admin',
      'inventory:read',
      'inventory:write',
      'sales:read',
      'sales:write',
    ]);

    const stage1Cashier = await loginAs('cashier');
    expect(stage1Cashier.user.username).toBe(CASHIER_MOCK_USER.username);
    expect(stage1Cashier.user.role).toBe('Cashier');
    expect(stage1Cashier.user.branch_scope).toBe('ASSIGNED');
    expect(stage1Cashier.user.branch_ids).toEqual([MOCK_BRANCH_IDS.DOWNTOWN]);
    expect(stage1Cashier.user.scopes).toEqual([
      'inventory:read',
      'sales:read',
      'sales:write',
    ]);

    // Stage 2 Cloud: return:read, return:write for all 3 roles + sync:retry for Cloud ALL Admin only
    setMockCapabilities({ stage: 2, runtime_mode: 'Cloud' });
    const stage2CloudAdmin = await loginAs('admin@medcare.test');
    expect(stage2CloudAdmin.user.runtime_mode).toBe('Cloud');
    expect(stage2CloudAdmin.user.scopes).toContain('return:read');
    expect(stage2CloudAdmin.user.scopes).toContain('return:write');
    expect(stage2CloudAdmin.user.scopes).toContain('sync:retry');

    const stage2CloudPharm = await loginAs('sarah.pharm@medcare.test');
    expect(stage2CloudPharm.user.scopes).toContain('return:read');
    expect(stage2CloudPharm.user.scopes).toContain('return:write');
    expect(stage2CloudPharm.user.scopes).not.toContain('sync:retry');
    expect(stage2CloudPharm.user.scopes).not.toContain('sales:write');

    // Stage 2 BranchLocal: runtime_mode = BranchLocal, Admin downgraded to ASSIGNED without sync:retry
    setMockCapabilities({ stage: 2, runtime_mode: 'BranchLocal' });
    const stage2LocalAdmin = await loginAs('admin@medcare.test');
    expect(stage2LocalAdmin.user.runtime_mode).toBe('BranchLocal');
    expect(stage2LocalAdmin.user.branch_scope).toBe('ASSIGNED');
    expect(stage2LocalAdmin.user.branch_ids).toEqual([
      MOCK_BRANCH_IDS.DOWNTOWN,
    ]);
    expect(stage2LocalAdmin.user.scopes).toContain('return:read');
    expect(stage2LocalAdmin.user.scopes).toContain('return:write');
    expect(stage2LocalAdmin.user.scopes).not.toContain('sync:retry');

    const meRes = await apiFetch('/auth/me', {
      token: stage2LocalAdmin.accessToken,
    });
    expect(meRes.status).toBe(200);
    expect(normalizeCurrentUser(await meRes.json()).runtime_mode).toBe(
      'BranchLocal'
    );

    resetMockAuth();
    const afterResetMe = await apiFetch('/auth/me', {
      token: stage2LocalAdmin.accessToken,
    });
    expect(afterResetMe.status).toBe(401);
  });
});

describe('Stage 2 Runtime Guard, RBAC & Branch Isolation', () => {
  it('requires the current mock session even if the UI has a signed-in user', async () => {
    setMockCapabilities({ stage: 2, runtime_mode: 'BranchLocal' });
    const endpoint = '/sales-orders';
    expect((await apiFetch(endpoint)).status).toBe(401);
    const cashier = await loginAs('cashier');
    useAuthStore.setState({ currentUser: cashier.user });
    expect((await apiFetch(endpoint)).status).toBe(401);
    expect((await apiFetch(endpoint, { token: 'invalid' })).status).toBe(401);
    expect(
      (await apiFetch(endpoint, { token: cashier.accessToken })).status
    ).toBe(200);
    resetMockAuth();
    const revoked = await apiFetch(endpoint, {
      method: 'POST',
      token: cashier.accessToken,
      body: {},
    });
    expect(revoked.status).toBe(401);
    expect(normalizeApiErrorEnvelope(await revoked.json())?.error.code).toBe(
      'UNAUTHORIZED'
    );
  });

  it('returns 404 NOT_FOUND on all 5 POS write routes when runtime_mode === Cloud', async () => {
    setMockCapabilities({ stage: 2, runtime_mode: 'Cloud' });
    const { accessToken } = await loginAs('cashier');

    const writeRequests = [
      apiFetch('/sales-orders', {
        method: 'POST',
        token: accessToken,
        idempotencyKey: 'cloud-blocked-1',
        body: { branch_id: MOCK_BRANCH_IDS.DOWNTOWN, lines: [] },
      }),
      apiFetch(`/sales-orders/${MOCK_SALES_IDS.ORDER_DT_DRAFT}/lines`, {
        method: 'PUT',
        token: accessToken,
        idempotencyKey: 'cloud-blocked-2',
        body: { lines: [] },
      }),
      apiFetch(`/sales-orders/${MOCK_SALES_IDS.ORDER_DT_DRAFT}/complete`, {
        method: 'POST',
        token: accessToken,
        idempotencyKey: 'cloud-blocked-3',
        body: { cash_tendered_amount: 500 },
      }),
      apiFetch(`/sales-orders/${MOCK_SALES_IDS.ORDER_DT_DRAFT}/cancel`, {
        method: 'POST',
        token: accessToken,
        idempotencyKey: 'cloud-blocked-4',
        body: {},
      }),
      apiFetch('/sales-returns', {
        method: 'POST',
        token: accessToken,
        idempotencyKey: 'cloud-blocked-5',
        body: {
          invoice_id: MOCK_SALES_IDS.INVOICE_DT_PAID,
          reason_code: 'DAMAGED',
          lines: [],
        },
      }),
    ];

    const responses = await Promise.all(writeRequests);
    for (const res of responses) {
      expect(res.status).toBe(404);
      const envelope = normalizeApiErrorEnvelope(await res.json());
      expect(envelope?.error.code).toBe('NOT_FOUND');
    }

    // Reads still succeed in Cloud mode
    const ordersRead = await apiFetch('/sales-orders', { token: accessToken });
    expect(ordersRead.status).toBe(200);
  });

  it('enforces role/scope checks and 403 FORBIDDEN_BRANCH isolation', async () => {
    setMockCapabilities({ stage: 2, runtime_mode: 'BranchLocal' });

    // Invalid token -> 401
    const badAuth = await apiFetch('/sales-orders', { token: 'expired-token' });
    expect(badAuth.status).toBe(401);

    // Pharmacist cannot create/edit/complete/cancel orders (403 FORBIDDEN)
    const pharm = await loginAs('sarah.pharm@medcare.test');
    const pharmCreate = await apiFetch('/sales-orders', {
      method: 'POST',
      token: pharm.accessToken,
      idempotencyKey: 'pharm-order-write',
      body: {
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
    expect(pharmCreate.status).toBe(403);
    expect(
      normalizeApiErrorEnvelope(await pharmCreate.json())?.error.code
    ).toBe('FORBIDDEN');

    // Cashier assigned to Downtown gets 403 FORBIDDEN_BRANCH on Alexandria reads & writes
    const cashier = await loginAs('cashier');
    const alxList = await apiFetch(
      `/sales-orders?branch_id=${MOCK_BRANCH_IDS.ALEXANDRIA}`,
      { token: cashier.accessToken }
    );
    expect(alxList.status).toBe(403);
    expect(normalizeApiErrorEnvelope(await alxList.json())?.error.code).toBe(
      'FORBIDDEN_BRANCH'
    );

    const alxOrderDetail = await apiFetch(
      `/sales-orders/${MOCK_SALES_IDS.ORDER_ALX_DRAFT}`,
      { token: cashier.accessToken }
    );
    expect(alxOrderDetail.status).toBe(403);
    expect(
      normalizeApiErrorEnvelope(await alxOrderDetail.json())?.error.code
    ).toBe('FORBIDDEN_BRANCH');

    const alxInvoiceDetail = await apiFetch(
      `/sales-invoices/${MOCK_SALES_IDS.INVOICE_ALX_PAID}`,
      { token: cashier.accessToken }
    );
    expect(alxInvoiceDetail.status).toBe(403);
    expect(
      normalizeApiErrorEnvelope(await alxInvoiceDetail.json())?.error.code
    ).toBe('FORBIDDEN_BRANCH');

    const alxReturnDetail = await apiFetch(
      `/sales-returns/${MOCK_SALES_IDS.RETURN_ALX_SCRAP}`,
      { token: cashier.accessToken }
    );
    expect(alxReturnDetail.status).toBe(403);
    expect(
      normalizeApiErrorEnvelope(await alxReturnDetail.json())?.error.code
    ).toBe('FORBIDDEN_BRANCH');

    // Stage 1 cashier without return:write gets 403 FORBIDDEN on POST /sales-returns
    setMockCapabilities({ stage: 1, runtime_mode: 'BranchLocal' });
    const stage1Cashier = await loginAs('cashier');
    const deniedReturn = await apiFetch('/sales-returns', {
      method: 'POST',
      token: stage1Cashier.accessToken,
      idempotencyKey: 'no-return-scope',
      body: {
        invoice_id: MOCK_SALES_IDS.INVOICE_DT_PAID,
        reason_code: 'CHANGED_MIND',
        lines: [
          {
            invoice_line_id: MOCK_SALES_IDS.INVOICE_LINE_DT_2_AUG,
            quantity_base: 14,
            disposition: 'RESTOCK',
          },
        ],
      },
    });
    expect(deniedReturn.status).toBe(403);
    expect(
      normalizeApiErrorEnvelope(await deniedReturn.json())?.error.code
    ).toBe('FORBIDDEN');
  });
});

describe('Stage 2 sales history date filters', () => {
  it('includes both ends of the selected UTC day and excludes adjacent days on all three lists', async () => {
    setMockCapabilities({ stage: 2, runtime_mode: 'BranchLocal' });
    const { accessToken: token } = await loginAs('cashier');
    const day = new Date().toISOString().slice(0, 10);
    const start = Date.parse(day + 'T00:00:00Z');
    const next = start + 86400000;
    const records = [];
    vi.useFakeTimers({ toFake: ['Date'] });
    try {
      for (const instant of [start - 1, start, next - 1, next]) {
        vi.setSystemTime(instant);
        const post = async (path: string, body: unknown) => {
          const response = await apiFetch(path, {
            token,
            method: 'POST',
            idempotencyKey: `${instant}-${path}`,
            body,
          });
          expect(response.ok).toBe(true);
          const result: unknown = await response.json();
          return result;
        };
        const order = normalizeSalesOrder(
          await post('/sales-orders', {
            branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
            lines: [
              {
                product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
                product_uom_id: MOCK_PRODUCT_UOM_IDS.AUGMENTIN_BOX,
                entered_qty: 1,
              },
            ],
          })
        );
        const receipt = normalizeCompleteSalesOrderResult(
          await post(`/sales-orders/${order.sales_order_id}/complete`, {
            method: 'CASH',
            cash_tendered_amount: 300,
          })
        );
        const returned = normalizeSalesReturn(
          await post('/sales-returns', {
            invoice_id: MOCK_SALES_IDS.INVOICE_DT_PAID,
            reason_code: 'DAY_BOUNDARY',
            lines: [
              {
                invoice_line_id: MOCK_SALES_IDS.INVOICE_LINE_DT_2_AUG,
                quantity_base: 1,
                disposition: 'RESTOCK',
              },
            ],
          })
        );
        records.push({
          'sales-orders': { sales_order_id: order.sales_order_id },
          'sales-invoices': { invoice_id: receipt.invoice_id },
          'sales-returns': { return_id: returned.return_id },
        });
      }
      for (const endpoint of [
        'sales-orders',
        'sales-invoices',
        'sales-returns',
      ] as const) {
        const query = new URLSearchParams({
          from_date: day + 'T00:00:00Z',
          to_date: day + 'T23:59:59.999999Z',
        });
        const response = await apiFetch(`/${endpoint}?${query}`, { token });
        expect(response.status).toBe(200);
        const body: unknown = await response.json();
        for (const [index, record] of records.entries()) {
          const expected = {
            items: expect.arrayContaining([
              expect.objectContaining(record[endpoint]),
            ]),
          };
          if (index === 1 || index === 2) expect(body).toMatchObject(expected);
          else expect(body).not.toMatchObject(expected);
        }
        expect(
          (await apiFetch(`/${endpoint}?from_date=${day}`, { token })).status
        ).toBe(422);
      }
    } finally {
      vi.useRealTimers();
    }
  });
});


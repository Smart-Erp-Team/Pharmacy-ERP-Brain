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
  normalizeEligibleReturnApprover,
  normalizeSalesInvoice,
  normalizeSalesInvoicesSummary,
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
  resolveMockUserForCapabilities,
  buildCapabilitiesDto,
  readEnvDefaultCapabilities,
  getMockCapabilities,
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
  vi.useRealTimers();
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
      supported_reads: ['products', 'inventory', 'sales', 'orders', 'returns'],
      supported_writes: [
        'configuration.products',
        'configuration.reorder-rules',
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

  it('restricts multi-branch ASSIGNED grants to the enrolled branch on BranchLocal', () => {
    const base = {
      ...CASHIER_MOCK_USER,
      branch_ids: [MOCK_BRANCH_IDS.ALEXANDRIA, MOCK_BRANCH_IDS.DOWNTOWN],
    };
    for (const stage of [2, 3] as const) {
      expect(
        resolveMockUserForCapabilities(
          base,
          buildCapabilitiesDto(stage, 'Cloud')
        ).branch_ids
      ).toEqual(base.branch_ids);
      expect(
        resolveMockUserForCapabilities(
          base,
          buildCapabilitiesDto(stage, 'BranchLocal')
        ).branch_ids
      ).toEqual([MOCK_BRANCH_IDS.DOWNTOWN]);
    }
  });
  it('accepts numeric and text env stage 3 and prioritizes session overrides until reset', () => {
    for (const input of [3, '3'])
      expect(readEnvDefaultCapabilities({ VITE_MSW_STAGE: input }).stage).toBe(
        3
      );
    for (const input of [4, '4', '03', 'bad', null])
      expect(readEnvDefaultCapabilities({ VITE_MSW_STAGE: input }).stage).toBe(
        1
      );
    vi.stubEnv('VITE_MSW_STAGE', '3');
    try {
      expect(getMockCapabilities().stage).toBe(3);
      setMockCapabilities({ stage: 2 });
      expect(getMockCapabilities().stage).toBe(2);
      sessionStorage.setItem(
        CAPABILITIES_SESSION_KEY,
        JSON.stringify({ stage: 1 })
      );
      expect(getMockCapabilities().stage).toBe(1);
      sessionStorage.removeItem(CAPABILITIES_SESSION_KEY);
      expect(getMockCapabilities().stage).toBe(3);
      setMockCapabilities({ stage: 1 });
      resetMockCapabilities();
      expect(getMockCapabilities().stage).toBe(3);
      vi.stubEnv('VITE_MSW_STAGE', '2');
      for (const stage of ['3', 4]) {
        sessionStorage.setItem(
          CAPABILITIES_SESSION_KEY,
          JSON.stringify({ stage })
        );
        expect(getMockCapabilities().stage).toBe(2);
      }
    } finally {
      vi.unstubAllEnvs();
    }
  });
  it.each(['Cloud', 'BranchLocal'] as const)(
    'returns Stage 3 capabilities and preserves operational scopes after refresh on %s',
    async (runtime_mode) => {
      setMockCapabilities({ stage: 3, runtime_mode });
      const cloud = runtime_mode === 'Cloud';
      expect(
        normalizeCanonicalCapabilities(
          await (await apiFetch('/canonical/capabilities')).json()
        )
      ).toEqual({
        stage: 3,
        runtime_mode,
        supported_reads: cloud
          ? [
              'products',
              'inventory',
              'sales',
              'orders',
              'returns',
              'suppliers',
              'purchase-orders',
            ]
          : [],
        supported_writes: cloud
          ? [
              'configuration.products',
              'configuration.reorder-rules',
              'purchase-orders.drafts',
            ]
          : [],
      });
      for (const username of [
        'admin@medcare.test',
        'sarah.pharm@medcare.test',
        'cashier',
      ]) {
        const { user, refreshToken } = await loginAs(username);
        expect(user.scopes).toEqual(
          expect.arrayContaining([
            'sales:read',
            'sales:write',
            'return:read',
            'return:write',
          ])
        );
        expect(user.scopes.includes('sync:retry')).toBe(
          cloud && user.role === 'Admin'
        );
        expect(user.scopes.includes('purchasing:read')).toBe(
          user.role !== 'Cashier'
        );
        expect(user.scopes.includes('purchasing:write')).toBe(
          user.role !== 'Cashier'
        );
        expect(user.scopes.includes('purchasing:admin')).toBe(
          user.role === 'Admin'
        );
        const res = await apiFetch('/auth/refresh', {
          method: 'POST',
          body: { refresh_token: refreshToken },
        });
        expect(
          normalizeLoginResponse(await res.json(), '/auth/refresh').user
        ).toEqual(user);
      }
    }
  );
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

    const stage1Pharm = await loginAs('sarah.pharm@medcare.test');
    expect(stage1Pharm.user.role).toBe('Pharmacist');
    expect(stage1Pharm.user.branch_scope).toBe('ASSIGNED');
    expect(stage1Pharm.user.branch_ids).toEqual([MOCK_BRANCH_IDS.DOWNTOWN]);
    expect(stage1Pharm.user.scopes).toEqual([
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

    // Stage 2 Cloud: sales:write for Pharmacist + return:read, return:write for all 3 roles + sync:retry for Cloud ALL Admin only
    setMockCapabilities({ stage: 2, runtime_mode: 'Cloud' });
    const stage2CloudAdmin = await loginAs('admin@medcare.test');
    expect(stage2CloudAdmin.user.runtime_mode).toBe('Cloud');
    expect(stage2CloudAdmin.user.scopes).toContain('return:read');
    expect(stage2CloudAdmin.user.scopes).toContain('return:write');
    expect(stage2CloudAdmin.user.scopes).toContain('sync:retry');

    const stage2CloudPharm = await loginAs('sarah.pharm@medcare.test');
    expect(stage2CloudPharm.user.scopes).toEqual([
      'inventory:read',
      'inventory:write',
      'sales:read',
      'sales:write',
      'return:read',
      'return:write',
    ]);
    expect(stage2CloudPharm.user.scopes).not.toContain('sync:retry');
    expect(stage2CloudPharm.user.scopes).not.toContain('user:admin');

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

    // Pharmacist is also blocked from POS writes on Cloud (404 NOT_FOUND) while reads succeed
    const cloudPharm = await loginAs('sarah.pharm@medcare.test');
    const pharmCloudWrite = await apiFetch('/sales-orders', {
      method: 'POST',
      token: cloudPharm.accessToken,
      idempotencyKey: 'cloud-pharm-blocked',
      body: { branch_id: MOCK_BRANCH_IDS.DOWNTOWN, lines: [] },
    });
    expect(pharmCloudWrite.status).toBe(404);
    expect(
      normalizeApiErrorEnvelope(await pharmCloudWrite.json())?.error.code
    ).toBe('NOT_FOUND');
    expect(
      (await apiFetch('/sales-orders', { token: cloudPharm.accessToken }))
        .status
    ).toBe(200);
  });

  it('enforces role/scope checks and 403 FORBIDDEN_BRANCH isolation', async () => {
    setMockCapabilities({ stage: 2, runtime_mode: 'BranchLocal' });

    // Invalid token -> 401
    const badAuth = await apiFetch('/sales-orders', { token: 'expired-token' });
    expect(badAuth.status).toBe(401);

    // Pharmacist has full POS write parity on BranchLocal (create, edit lines, cancel, complete)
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
    expect(pharmCreate.status).toBe(201);
    const pharmDraft = normalizeSalesOrder(await pharmCreate.json());

    const pharmEdit = await apiFetch(
      `/sales-orders/${pharmDraft.sales_order_id}/lines`,
      {
        method: 'PUT',
        token: pharm.accessToken,
        idempotencyKey: 'pharm-order-edit',
        body: {
          lines: [
            {
              product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
              product_uom_id: MOCK_PRODUCT_UOM_IDS.AUGMENTIN_BOX,
              entered_qty: 2,
            },
          ],
        },
      }
    );
    expect(pharmEdit.status).toBe(200);

    const pharmCancel = await apiFetch(
      `/sales-orders/${pharmDraft.sales_order_id}/cancel`,
      {
        method: 'POST',
        token: pharm.accessToken,
        idempotencyKey: 'pharm-order-cancel',
        body: { reason: 'Pharmacist cancelled draft' },
      }
    );
    expect(pharmCancel.status).toBe(200);
    expect(normalizeSalesOrder(await pharmCancel.json()).order_status).toBe(
      'CANCELLED'
    );

    const pharmSecondDraftRes = await apiFetch('/sales-orders', {
      method: 'POST',
      token: pharm.accessToken,
      idempotencyKey: 'pharm-order-write-complete',
      body: {
        branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
        lines: [
          {
            product_id: MOCK_PRODUCT_IDS.VITAMIN_D3,
            product_uom_id: MOCK_PRODUCT_UOM_IDS.VITAMIN_D3_BOTTLE,
            entered_qty: 1,
          },
        ],
      },
    });
    expect(pharmSecondDraftRes.status).toBe(201);
    const pharmSecondDraft = normalizeSalesOrder(
      await pharmSecondDraftRes.json()
    );
    const pharmComplete = await apiFetch(
      `/sales-orders/${pharmSecondDraft.sales_order_id}/complete`,
      {
        method: 'POST',
        token: pharm.accessToken,
        idempotencyKey: 'pharm-order-complete',
        body: { method: 'CASH', cash_tendered_amount: 200 },
      }
    );
    expect(pharmComplete.status).toBe(200);
    expect(
      normalizeCompleteSalesOrderResult(await pharmComplete.json()).order_status
    ).toBe('COMPLETED');

    // Pharmacist assigned to Downtown gets 403 FORBIDDEN_BRANCH on Alexandria POS writes
    const pharmAlxCreate = await apiFetch('/sales-orders', {
      method: 'POST',
      token: pharm.accessToken,
      idempotencyKey: 'pharm-alx-forbidden',
      body: {
        branch_id: MOCK_BRANCH_IDS.ALEXANDRIA,
        lines: [
          {
            product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
            product_uom_id: MOCK_PRODUCT_UOM_IDS.AUGMENTIN_BOX,
            entered_qty: 1,
          },
        ],
      },
    });
    expect(pharmAlxCreate.status).toBe(403);
    expect(
      normalizeApiErrorEnvelope(await pharmAlxCreate.json())?.error.code
    ).toBe('FORBIDDEN_BRANCH');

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

describe('Stage 2 POS Orders, Repricing, Idempotency & Atomic FEFO Checkout', () => {
  it('creates draft order with server-authoritative pricing, supports repricing, cancel, and 409 INVALID_STATE_TRANSITION', async () => {
    setMockCapabilities({ stage: 2, runtime_mode: 'BranchLocal' });
    const { accessToken } = await loginAs('cashier');

    const stockBefore = getMockSalesStockBalances(MOCK_BRANCH_IDS.DOWNTOWN);

    const createRes = await apiFetch('/sales-orders', {
      method: 'POST',
      token: accessToken,
      idempotencyKey: 'create-draft-1',
      body: {
        branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
        lines: [
          {
            product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
            product_uom_id: MOCK_PRODUCT_UOM_IDS.AUGMENTIN_BOX,
            entered_qty: 1,
          },
          {
            product_id: MOCK_PRODUCT_IDS.PANADOL_EXTRA,
            product_uom_id: MOCK_PRODUCT_UOM_IDS.PANADOL_BOX,
            entered_qty: 2,
          },
        ],
      },
    });
    expect(createRes.status).toBe(201);
    const created = normalizeSalesOrder(await createRes.json());
    expect(createRes.headers.get('Location')).toBe(
      `/api/v1/sales-orders/${created.sales_order_id}`
    );
    expect(created.order_status).toBe('DRAFT');
    // Augmentin 1*138 (0% tax) + Panadol 2*55=110 (5% tax=5.50) => subtotal 248, tax 5.50, grand 253.50
    expect(created.estimated_subtotal).toBe(248);
    expect(created.estimated_tax_total).toBe(5.5);
    expect(created.estimated_grand_total).toBe(253.5);

    // Server repricing after catalog price changes
    setMockSalesProductPrice(
      MOCK_PRODUCT_IDS.AUGMENTIN_1G,
      MOCK_PRODUCT_UOM_IDS.AUGMENTIN_BOX,
      150
    );
    const updateRes = await apiFetch(
      `/sales-orders/${created.sales_order_id}/lines`,
      {
        method: 'PUT',
        token: accessToken,
        idempotencyKey: 'reprice-draft-1',
        body: {
          lines: [
            {
              product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
              product_uom_id: MOCK_PRODUCT_UOM_IDS.AUGMENTIN_BOX,
              entered_qty: 2,
            },
          ],
        },
      }
    );
    expect(updateRes.status).toBe(200);
    const repriced = normalizeSalesOrder(await updateRes.json());
    expect(repriced.estimated_grand_total).toBe(300);
    expect(repriced.lines).toHaveLength(1);
    expect(repriced.lines[0]?.unit_price_snapshot).toBe(150);

    // Draft create/edit never deducts stock
    expect(getMockSalesStockBalances(MOCK_BRANCH_IDS.DOWNTOWN)).toEqual(
      stockBefore
    );

    const tooLong = await apiFetch(
      `/sales-orders/${created.sales_order_id}/cancel`,
      {
        method: 'POST',
        token: accessToken,
        idempotencyKey: 'cancel-raw-limit',
        body: { reason: 'x'.repeat(500) + ' ' },
      }
    );
    expect(tooLong.status).toBe(422);

    // Cancel draft -> CANCELLED
    const cancelRes = await apiFetch(
      `/sales-orders/${created.sales_order_id}/cancel`,
      {
        method: 'POST',
        token: accessToken,
        idempotencyKey: 'cancel-draft-1',
        body: { reason: 'Walk-in cancelled' },
      }
    );
    expect(cancelRes.status).toBe(200);
    expect(normalizeSalesOrder(await cancelRes.json()).order_status).toBe(
      'CANCELLED'
    );

    // Editing or completing a CANCELLED order with a fresh key -> 409 INVALID_STATE_TRANSITION
    const editCancelled = await apiFetch(
      `/sales-orders/${created.sales_order_id}/lines`,
      {
        method: 'PUT',
        token: accessToken,
        idempotencyKey: 'edit-cancelled-new-key',
        body: {
          lines: [
            {
              product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
              product_uom_id: MOCK_PRODUCT_UOM_IDS.AUGMENTIN_BOX,
              entered_qty: 1,
            },
          ],
        },
      }
    );
    expect(editCancelled.status).toBe(409);
    expect(
      normalizeApiErrorEnvelope(await editCancelled.json())?.error.code
    ).toBe('INVALID_STATE_TRANSITION');
  });

  it('enforces Idempotency-Key missing (400), over-length (422), replay (200/201), and 409 IDEMPOTENCY_MISMATCH', async () => {
    setMockCapabilities({ stage: 2, runtime_mode: 'BranchLocal' });
    const { accessToken } = await loginAs('cashier');

    const payload = {
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
      lines: [
        {
          product_id: MOCK_PRODUCT_IDS.VITAMIN_D3,
          product_uom_id: MOCK_PRODUCT_UOM_IDS.VITAMIN_D3_BOTTLE,
          entered_qty: 1,
        },
      ],
    };

    const missingKey = await apiFetch('/sales-orders', {
      method: 'POST',
      token: accessToken,
      body: payload,
    });
    expect(missingKey.status).toBe(400);
    expect(normalizeApiErrorEnvelope(await missingKey.json())?.error.code).toBe(
      'MALFORMED_REQUEST'
    );

    const tooLongKey = await apiFetch('/sales-orders', {
      method: 'POST',
      token: accessToken,
      idempotencyKey: 'x'.repeat(101),
      body: payload,
    });
    expect(tooLongKey.status).toBe(422);

    const first = await apiFetch('/sales-orders', {
      method: 'POST',
      token: accessToken,
      idempotencyKey: 'idem-order-key',
      body: payload,
    });
    expect(first.status).toBe(201);
    const firstOrder = normalizeSalesOrder(await first.json());

    const replay = await apiFetch('/sales-orders', {
      method: 'POST',
      token: accessToken,
      idempotencyKey: 'idem-order-key',
      body: payload,
    });
    expect(replay.status).toBe(201);
    expect(normalizeSalesOrder(await replay.json())).toEqual(firstOrder);

    const mismatch = await apiFetch('/sales-orders', {
      method: 'POST',
      token: accessToken,
      idempotencyKey: 'idem-order-key',
      body: {
        ...payload,
        lines: [
          {
            product_id: MOCK_PRODUCT_IDS.VITAMIN_D3,
            product_uom_id: MOCK_PRODUCT_UOM_IDS.VITAMIN_D3_BOTTLE,
            entered_qty: 3,
          },
        ],
      },
    });
    expect(mismatch.status).toBe(409);
    expect(normalizeApiErrorEnvelope(await mismatch.json())?.error.code).toBe(
      'IDEMPOTENCY_MISMATCH'
    );
  });

  it('uses a posted inventory adjustment on the next checkout', async () => {
    setMockCapabilities({ stage: 2, runtime_mode: 'BranchLocal' });
    const { accessToken: token } = await loginAs('admin@medcare.test');
    const branchId = MOCK_BRANCH_IDS.DOWNTOWN;
    const productId = MOCK_PRODUCT_IDS.VITAMIN_D3;
    const batchId = MOCK_BATCH_IDS.VITAMIN_D3_NON_LOT;
    setMockSalesStock(branchId, productId, batchId, 0);
    const checkout = () =>
      apiFetch('/sales-orders/' + MOCK_SALES_IDS.ORDER_DT_DRAFT + '/complete', {
        method: 'POST',
        token,
        idempotencyKey: 'checkout-after-delivery',
        body: { method: 'CASH', cash_tendered_amount: 300 },
      });
    expect((await checkout()).status).toBe(409);
    const adjustment = await apiFetch('/inventory/adjustments', {
      method: 'POST',
      token,
      idempotencyKey: 'receive-stock-for-sale',
      body: {
        branch_id: branchId,
        transaction_type: 'ADJUSTMENT_IN',
        reason_code: 'COUNT',
        note: null,
        lines: [
          {
            product_id: productId,
            product_uom_id: MOCK_PRODUCT_UOM_IDS.VITAMIN_D3_BOTTLE,
            location_id: MOCK_LOCATION_IDS.MAIN_SELLABLE,
            entered_qty: 3,
            unit_cost_entered: 65,
          },
        ],
      },
    });
    expect(adjustment.status).toBe(201);
    expect((await checkout()).status).toBe(200);
    const rows = await readDowntownBalances(token);
    expect(
      rows.find(
        (row) =>
          row.batch_id === batchId &&
          row.location_id === MOCK_LOCATION_IDS.MAIN_SELLABLE
      )?.available_qty_base
    ).toBe(2);
  });

  it('validates cash payment, reports all short lines on 409 OUT_OF_STOCK with atomic rollback, and allocates FEFO on checkout', async () => {
    // Keep the seeded LOT-2602 sellable while exercising the 409/422 paths.
    vi.useFakeTimers({ toFake: ['Date'] });
    vi.setSystemTime(new Date('2026-12-14T10:00:00Z'));
    resetMockSales();
    setMockCapabilities({ stage: 2, runtime_mode: 'BranchLocal' });
    const { accessToken } = await loginAs('cashier');

    // Partial payment -> 422 VALIDATION_ERROR on cash_tendered_amount
    const partialPay = await apiFetch(
      `/sales-orders/${MOCK_SALES_IDS.ORDER_DT_DRAFT}/complete`,
      {
        method: 'POST',
        token: accessToken,
        idempotencyKey: 'complete-underpay',
        body: { cash_tendered_amount: 100, method: 'CASH' },
      }
    );
    expect(partialPay.status).toBe(422);
    const partialErr = normalizeApiErrorEnvelope(await partialPay.json());
    expect(partialErr?.error.details[0]?.field).toBe('cash_tendered_amount');

    // Force multi-line shortage on ORDER_DT_DRAFT (line 0: 14 TAB Augmentin, line 1: 1 BOTTLE Vitamin D3)
    setMockSalesStock(
      MOCK_BRANCH_IDS.DOWNTOWN,
      MOCK_PRODUCT_IDS.AUGMENTIN_1G,
      MOCK_BATCH_IDS.MEDCARE_LOT_2601,
      5
    );
    setMockSalesStock(
      MOCK_BRANCH_IDS.DOWNTOWN,
      MOCK_PRODUCT_IDS.AUGMENTIN_1G,
      MOCK_BATCH_IDS.MEDCARE_LOT_2602,
      5
    );
    setMockSalesStock(
      MOCK_BRANCH_IDS.DOWNTOWN,
      MOCK_PRODUCT_IDS.VITAMIN_D3,
      MOCK_BATCH_IDS.VITAMIN_D3_NON_LOT,
      0
    );

    const beforeFailure = await readDowntownBalances(accessToken);
    const ledgerBefore = await readInventoryLedger(accessToken);
    const outOfStockRes = await apiFetch(
      `/sales-orders/${MOCK_SALES_IDS.ORDER_DT_DRAFT}/complete`,
      {
        method: 'POST',
        token: accessToken,
        idempotencyKey: 'complete-oos',
        body: { cash_tendered_amount: 300, method: 'CASH' },
      }
    );
    expect(outOfStockRes.status).toBe(409);
    const oosEnvelope = normalizeApiErrorEnvelope(await outOfStockRes.json());
    expect(oosEnvelope?.error.code).toBe('OUT_OF_STOCK');
    expect(oosEnvelope?.error.details.map((d) => d.field)).toEqual([
      'lines[0].quantity',
      'lines[1].quantity',
    ]);

    expect(await readDowntownBalances(accessToken)).toEqual(beforeFailure);
    expect(await readInventoryLedger(accessToken)).toEqual(ledgerBefore);

    // Order remains DRAFT after failed checkout
    const stillDraftRes = await apiFetch(
      `/sales-orders/${MOCK_SALES_IDS.ORDER_DT_DRAFT}`,
      { token: accessToken }
    );
    expect(normalizeSalesOrder(await stillDraftRes.json()).order_status).toBe(
      'DRAFT'
    );

    // Reset stock and complete checkout -> FEFO consumes LOT_2602 (expires 2026-12-15) before LOT_2601 (2027-07-31)
    resetMockSales();
    const completeRes = await apiFetch(
      `/sales-orders/${MOCK_SALES_IDS.ORDER_DT_DRAFT}/complete`,
      {
        method: 'POST',
        token: accessToken,
        idempotencyKey: 'complete-fefo-ok',
        body: {
          cash_tendered_amount: 300,
          method: 'CASH',
          note: 'Exact receipt test',
        },
      }
    );
    expect(completeRes.status).toBe(200);
    const receipt = normalizeCompleteSalesOrderResult(await completeRes.json());
    expect(receipt.order_status).toBe('COMPLETED');
    expect(receipt.invoice_status).toBe('ISSUED');
    expect(receipt.payment_status).toBe('PAID');
    expect(receipt.grand_total).toBe(274.8);
    expect(receipt.payment.change_amount).toBe(25.2);

    // FEFO check: LOT_2602 dropped from 70 -> 56; LOT_2601 stayed 280
    const balancesAfter = await readDowntownBalances(accessToken);
    const lot2602 = balancesAfter.find(
      (b) => b.batch_id === MOCK_BATCH_IDS.MEDCARE_LOT_2602
    );
    const lot2601 = balancesAfter.find(
      (b) => b.batch_id === MOCK_BATCH_IDS.MEDCARE_LOT_2601
    );
    expect(lot2602?.available_qty_base).toBe(56);
    expect(lot2601?.available_qty_base).toBe(280);

    // Retry with SAME Idempotency-Key & payload replays stored 200 receipt without double-deducting
    const retryRes = await apiFetch(
      `/sales-orders/${MOCK_SALES_IDS.ORDER_DT_DRAFT}/complete`,
      {
        method: 'POST',
        token: accessToken,
        idempotencyKey: 'complete-fefo-ok',
        body: {
          cash_tendered_amount: 300,
          method: 'CASH',
          note: 'Exact receipt test',
        },
      }
    );
    expect(retryRes.status).toBe(200);
    expect(normalizeCompleteSalesOrderResult(await retryRes.json())).toEqual(
      receipt
    );
    const lot2602AfterRetry = getMockSalesStockBalances(
      MOCK_BRANCH_IDS.DOWNTOWN
    ).find((b) => b.batch_id === MOCK_BATCH_IDS.MEDCARE_LOT_2602);
    expect(lot2602AfterRetry?.available_qty_base).toBe(56);

    const issues = (await readInventoryLedger(accessToken)).filter(
      (txn) => txn.inventory_txn_id === receipt.inventory_txn_id
    );
    expect(issues).toHaveLength(1);
    expect(issues[0]).toMatchObject({
      transaction_type: 'SALE_ISSUE',
      transaction_no: receipt.inventory_txn_no,
    });
    expect(issues[0]?.lines.map((line) => line.quantity_delta_base)).toEqual([
      -14, -1,
    ]);
    const summary = await apiFetch(
      '/inventory/summary?branch_id=' +
        MOCK_BRANCH_IDS.DOWNTOWN +
        '&product_id=' +
        MOCK_PRODUCT_IDS.AUGMENTIN_1G,
      { token: accessToken }
    );
    expect(
      normalizeInventorySummary(await summary.json()).locations_and_lots.find(
        (row) => row.batch_id === MOCK_BATCH_IDS.MEDCARE_LOT_2602
      )?.available_qty_base
    ).toBe(56);

    // Issued invoice is immediately retrievable via GET /sales-invoices/:id
    const invoiceRes = await apiFetch(`/sales-invoices/${receipt.invoice_id}`, {
      token: accessToken,
    });
    expect(invoiceRes.status).toBe(200);
    const invoice = normalizeSalesInvoice(await invoiceRes.json());
    expect(invoice.invoice_no).toBe(receipt.invoice_no);
    expect(invoice.payments).toHaveLength(1);
    expect(invoice.payments[0]?.change_amount).toBe(25.2);
  });
});

describe('Stage 2 Lists, Pagination, Historical Invoices & Sales Returns', () => {
  it('supports ERP 1-based pagination, filters, and historical deactivated products across lists', async () => {
    setMockCapabilities({ stage: 2, runtime_mode: 'Cloud' });
    const admin = await loginAs('admin@medcare.test');

    // Out-of-range page/page_size -> 422
    const badPage = await apiFetch('/sales-orders?page=0&page_size=201', {
      token: admin.accessToken,
    });
    expect(badPage.status).toBe(422);
    const badErr = normalizeApiErrorEnvelope(await badPage.json());
    expect(badErr?.error.details.map((d) => d.field)).toEqual([
      'page',
      'page_size',
    ]);

    // Orders list pagination across ALL branches for Cloud Admin
    const page1Res = await apiFetch('/sales-orders?page=1&page_size=2', {
      token: admin.accessToken,
    });
    expect(page1Res.status).toBe(200);
    const page1 = parsePagedResult(
      await page1Res.json(),
      '/sales-orders',
      (item) => normalizeSalesOrderSummary(item, '/sales-orders')
    );
    expect(page1.items).toHaveLength(2);
    expect(page1.total_count).toBeGreaterThanOrEqual(7);
    expect(page1.next_cursor).toBe('2');

    // Filter invoices by invoice_no & payment_status
    const invFilteredRes = await apiFetch(
      '/sales-invoices?invoice_no=INV-MED-DT-0001&payment_status=PARTIALLY_REFUNDED',
      { token: admin.accessToken }
    );
    expect(invFilteredRes.status).toBe(200);
    const invFiltered = parsePagedResult(
      await invFilteredRes.json(),
      '/sales-invoices',
      (item) => normalizeSalesInvoiceSummary(item, '/sales-invoices')
    );
    expect(invFiltered.items).toHaveLength(1);
    expect(invFiltered.items[0]?.invoice_id).toBe(
      MOCK_SALES_IDS.INVOICE_DT_PARTIAL_RETURN
    );

    // Historical invoice preserves deactivated product snapshot
    const histInvRes = await apiFetch(
      `/sales-invoices/${MOCK_SALES_IDS.INVOICE_DT_EXPIRED_WINDOW}`,
      { token: admin.accessToken }
    );
    expect(histInvRes.status).toBe(200);
    const histInv = normalizeSalesInvoice(await histInvRes.json());
    expect(
      histInv.lines.some(
        (line) => line.product_id === MOCK_PRODUCT_IDS.DISCONTINUED_SYRUP
      )
    ).toBe(true);

    // The API rejects incomplete and empty GUIDs and inverted date ranges.
    for (const [query, field] of [
      ['invoice_id=abc', 'invoice_id'],
      ['invoice_id=00000000-0000-0000-0000-000000000000', 'invoice_id'],
      [
        'from_date=2026-12-04T00:00:00Z&to_date=2026-12-03T23:59:59Z',
        'to_date',
      ],
    ] as const) {
      const invalid = await apiFetch('/sales-returns?' + query, {
        token: admin.accessToken,
      });
      expect(invalid.status).toBe(422);
      const error = normalizeApiErrorEnvelope(await invalid.json())?.error;
      expect(error?.code).toBe('VALIDATION_ERROR');
      expect(error?.details[0]?.field).toBe(field);
    }
    // Returns list filtered by invoice_id
    const retListRes = await apiFetch(
      `/sales-returns?invoice_id=${MOCK_SALES_IDS.INVOICE_DT_PARTIAL_RETURN}`,
      { token: admin.accessToken }
    );
    expect(retListRes.status).toBe(200);
    const retList = parsePagedResult(
      await retListRes.json(),
      '/sales-returns',
      (item) => normalizeSalesReturnSummary(item, '/sales-returns')
    );
    expect(retList.items).toHaveLength(1);
    expect(retList.items[0]?.return_id).toBe(MOCK_SALES_IDS.RETURN_DT_RESTOCK);
    const upper = await apiFetch(
      '/sales-returns?invoice_id=' +
        MOCK_SALES_IDS.INVOICE_DT_PARTIAL_RETURN.toUpperCase(),
      { token: admin.accessToken }
    );
    expect(upper.status).toBe(200);
    expect(await upper.json()).toMatchObject({
      items: [{ return_id: MOCK_SALES_IDS.RETURN_DT_RESTOCK }],
    });
  });

  it('enforces 14-day window, distinct approver policy, dispositions (RESTOCK/QUARANTINE/SCRAP), cent-residual refunds, and issue_cash_refund: false', async () => {
    // Keep the seeded LOT-2602 sellable while exercising the 409/422 paths.
    vi.useFakeTimers({ toFake: ['Date'] });
    vi.setSystemTime(new Date('2026-12-14T10:00:00Z'));
    resetMockSales();
    setMockCapabilities({ stage: 2, runtime_mode: 'BranchLocal' });
    const cashier = await loginAs('cashier');

    // 1. Expired 14-day window -> 422 on invoice_id
    const expiredRes = await apiFetch('/sales-returns', {
      method: 'POST',
      token: cashier.accessToken,
      idempotencyKey: 'return-expired-window',
      body: {
        invoice_id: MOCK_SALES_IDS.INVOICE_DT_EXPIRED_WINDOW,
        reason_code: 'LATE_RETURN',
        lines: [
          {
            invoice_line_id: MOCK_SALES_IDS.INVOICE_LINE_DT_3_PAN,
            quantity_base: 1,
            disposition: 'RESTOCK',
          },
        ],
      },
    });
    expect(expiredRes.status).toBe(422);
    expect(
      normalizeApiErrorEnvelope(await expiredRes.json())?.error.details[0]
        ?.field
    ).toBe('invoice_id');

    // 2. Self-approval -> 422 on approved_by_employee_id
    const selfApproveRes = await apiFetch('/sales-returns', {
      method: 'POST',
      token: cashier.accessToken,
      idempotencyKey: 'return-self-approve',
      body: {
        invoice_id: MOCK_SALES_IDS.INVOICE_DT_PAID,
        reason_code: 'CHANGED_MIND',
        approved_by_employee_id: MOCK_SALES_EMPLOYEE_IDS.CASHIER_YOUSSEF,
        lines: [
          {
            invoice_line_id: MOCK_SALES_IDS.INVOICE_LINE_DT_2_AUG,
            quantity_base: 1,
            disposition: 'RESTOCK',
          },
        ],
      },
    });
    expect(selfApproveRes.status).toBe(422);
    expect(
      normalizeApiErrorEnvelope(await selfApproveRes.json())?.error.details[0]
        ?.field
    ).toBe('approved_by_employee_id');

    // 3. Inactive or wrong-branch approver -> 403 FORBIDDEN
    const badApproverRes = await apiFetch('/sales-returns', {
      method: 'POST',
      token: cashier.accessToken,
      idempotencyKey: 'return-bad-approver',
      body: {
        invoice_id: MOCK_SALES_IDS.INVOICE_DT_PAID,
        reason_code: 'CHANGED_MIND',
        approved_by_employee_id: MOCK_SALES_EMPLOYEE_IDS.PHARM_ALX_NADIA,
        lines: [
          {
            invoice_line_id: MOCK_SALES_IDS.INVOICE_LINE_DT_2_AUG,
            quantity_base: 1,
            disposition: 'RESTOCK',
          },
        ],
      },
    });
    expect(badApproverRes.status).toBe(403);
    expect(
      normalizeApiErrorEnvelope(await badApproverRes.json())?.error.code
    ).toBe('FORBIDDEN');

    // 4. SCRAP + QUARANTINE return with distinct active Downtown Pharmacist approver
    //    (1 tab of 28-tab 276.00 line -> 9.86; plus 1 bottle Vitamin D3 -> 136.80)
    const scrapReturnRes = await apiFetch('/sales-returns', {
      method: 'POST',
      token: cashier.accessToken,
      idempotencyKey: 'return-scrap-and-quar',
      body: {
        invoice_id: MOCK_SALES_IDS.INVOICE_DT_PAID,
        reason_code: 'DAMAGED_PACK',
        approved_by_employee_id: MOCK_SALES_EMPLOYEE_IDS.PHARM_SARAH,
        issue_cash_refund: true,
        lines: [
          {
            invoice_line_id: MOCK_SALES_IDS.INVOICE_LINE_DT_2_AUG,
            quantity_base: 1,
            disposition: 'SCRAP',
          },
          {
            invoice_line_id: MOCK_SALES_IDS.INVOICE_LINE_DT_2_VIT,
            quantity_base: 1,
            disposition: 'QUARANTINE',
          },
        ],
      },
    });
    expect(scrapReturnRes.status).toBe(201);
    const createdReturn = normalizeSalesReturn(await scrapReturnRes.json());
    expect(scrapReturnRes.headers.get('Location')).toBe(
      `/api/v1/sales-returns/${createdReturn.return_id}`
    );
    expect(createdReturn.return_stock_txn_id).toBeTruthy();
    expect(createdReturn.scrap_out_txn_id).toBeTruthy();
    expect(createdReturn.refund_status).toBe('REFUNDED');
    expect(createdReturn.refund?.amount).toBe(146.66); // 9.86 + 136.80

    // Verify GET /sales-returns/:id returns distinct SalesReturnDetailDto with stock_movements[] & refunds[]
    const detailRes = await apiFetch(
      `/sales-returns/${createdReturn.return_id}`,
      { token: cashier.accessToken }
    );
    expect(detailRes.status).toBe(200);
    const detail = normalizeSalesReturnDetail(await detailRes.json());
    expect(detail.stock_movements.map((m) => m.transaction_type)).toEqual([
      'SALES_RETURN_IN',
      'SCRAP_OUT',
    ]);
    expect(detail.refunds).toHaveLength(1);
    expect(detail.approved_by_employee_name).toBe('Sarah Nabil');

    // SCRAP location ending on_hand === 0; QUARANTINE has on_hand 1 & available 0
    const ledger = await readInventoryLedger(cashier.accessToken);
    const receiptTxn = ledger.find(
      (txn) => txn.inventory_txn_id === createdReturn.return_stock_txn_id
    );
    const scrapTxn = ledger.find(
      (txn) => txn.inventory_txn_id === createdReturn.scrap_out_txn_id
    );
    expect(receiptTxn?.transaction_type).toBe('SALES_RETURN_IN');
    expect(receiptTxn?.lines.map((line) => line.quantity_delta_base)).toEqual([
      1, 1,
    ]);
    expect(scrapTxn?.transaction_type).toBe('SCRAP_OUT');
    expect(scrapTxn?.lines.map((line) => line.quantity_delta_base)).toEqual([
      -1,
    ]);
    const dtBalances = await readDowntownBalances(cashier.accessToken);
    const scrapRow = dtBalances.find(
      (b) =>
        b.location_id === MOCK_LOCATION_IDS.SCRAP_01 &&
        b.batch_id === MOCK_BATCH_IDS.MEDCARE_LOT_2602
    );
    expect(scrapRow?.on_hand_qty_base).toBe(0);
    const quarRow = dtBalances.find(
      (b) =>
        b.location_id === MOCK_LOCATION_IDS.QUAR_01 &&
        b.batch_id === MOCK_BATCH_IDS.VITAMIN_D3_NON_LOT
    );
    expect(quarRow?.on_hand_qty_base).toBe(1);
    expect(quarRow?.available_qty_base).toBe(0);

    // 5. Return remaining 27 tabs via RESTOCK -> cent residual = 276.00 - 9.86 = 266.14 exact!
    const restockBefore = dtBalances.find(
      (b) =>
        b.location_id === MOCK_LOCATION_IDS.MAIN_SELLABLE &&
        b.batch_id === MOCK_BATCH_IDS.MEDCARE_LOT_2602
    );
    const residualRes = await apiFetch('/sales-returns', {
      method: 'POST',
      token: cashier.accessToken,
      idempotencyKey: 'return-residual-restock',
      body: {
        invoice_id: MOCK_SALES_IDS.INVOICE_DT_PAID,
        reason_code: 'CUSTOMER_RETURN',
        lines: [
          {
            invoice_line_id: MOCK_SALES_IDS.INVOICE_LINE_DT_2_AUG,
            quantity_base: 27,
            disposition: 'RESTOCK',
          },
        ],
      },
    });
    expect(residualRes.status).toBe(201);
    const residualReturn = normalizeSalesReturn(await residualRes.json());
    expect(residualReturn.scrap_out_txn_id).toBeNull();
    expect(residualReturn.refund_amount).toBe(266.14); // 9.86 + 266.14 === 276.00 exact!

    const restockAfter = (await readDowntownBalances(cashier.accessToken)).find(
      (b) =>
        b.location_id === MOCK_LOCATION_IDS.MAIN_SELLABLE &&
        b.batch_id === MOCK_BATCH_IDS.MEDCARE_LOT_2602
    );
    expect(restockAfter?.available_qty_base).toBe(
      (restockBefore?.available_qty_base ?? 0) + 27
    );

    // 6. Over-return on exhausted line -> 422 VALIDATION_ERROR
    const overReturnRes = await apiFetch('/sales-returns', {
      method: 'POST',
      token: cashier.accessToken,
      idempotencyKey: 'return-over-qty',
      body: {
        invoice_id: MOCK_SALES_IDS.INVOICE_DT_PAID,
        reason_code: 'EXTRA',
        lines: [
          {
            invoice_line_id: MOCK_SALES_IDS.INVOICE_LINE_DT_2_AUG,
            quantity_base: 1,
            disposition: 'RESTOCK',
          },
        ],
      },
    });
    expect(overReturnRes.status).toBe(422);
    expect(
      normalizeApiErrorEnvelope(await overReturnRes.json())?.error.details[0]
        ?.field
    ).toBe('lines[0].quantity_base');

    // 7. issue_cash_refund: false (Pharmacist authorized!) -> refund_status NOT_REFUNDED, refund null, invoice unchanged
    const pharm = await loginAs('sarah.pharm@medcare.test');
    const invoiceBeforeNoRefund = normalizeSalesInvoice(
      await (
        await apiFetch(`/sales-invoices/${MOCK_SALES_IDS.INVOICE_DT_PAID}`, {
          token: pharm.accessToken,
        })
      ).json()
    );

    const noRefundRes = await apiFetch('/sales-returns', {
      method: 'POST',
      token: pharm.accessToken,
      idempotencyKey: 'return-no-cash-refund',
      body: {
        invoice_id: MOCK_SALES_IDS.INVOICE_DT_PAID,
        reason_code: 'EXCHANGE_NO_CASH',
        issue_cash_refund: false,
        lines: [
          {
            invoice_line_id: MOCK_SALES_IDS.INVOICE_LINE_DT_2_VIT,
            quantity_base: 1,
            disposition: 'RESTOCK',
          },
        ],
      },
    });
    expect(noRefundRes.status).toBe(201);
    const noRefund = normalizeSalesReturn(await noRefundRes.json());
    expect(noRefund.refund_amount).toBe(0);
    expect(noRefund.refund_status).toBe('NOT_REFUNDED');
    expect(noRefund.refund).toBeNull();
    expect(noRefund.lines[0]?.refund_amount).toBe(0);

    const noRefundDetail = normalizeSalesReturnDetail(
      await (
        await apiFetch(`/sales-returns/${noRefund.return_id}`, {
          token: pharm.accessToken,
        })
      ).json()
    );
    expect(noRefundDetail.refunds).toEqual([]);
    expect(noRefundDetail.stock_movements).toHaveLength(1);

    const invoiceAfterNoRefund = normalizeSalesInvoice(
      await (
        await apiFetch(`/sales-invoices/${MOCK_SALES_IDS.INVOICE_DT_PAID}`, {
          token: pharm.accessToken,
        })
      ).json()
    );
    expect(invoiceAfterNoRefund.refunded_amount).toBe(
      invoiceBeforeNoRefund.refunded_amount
    );
    expect(invoiceAfterNoRefund.payment_status).toBe('PARTIALLY_REFUNDED');
  });

  it('serves GET /sales-returns/eligible-approvers before :id with branch & UUID validation, caller exclusion, and Cloud/BranchLocal parity', async () => {
    setMockCapabilities({ stage: 2, runtime_mode: 'Cloud' });
    const cashier = await loginAs('cashier');

    // Missing / invalid branch_id -> 422 field: 'branch_id'
    const missingRes = await apiFetch('/sales-returns/eligible-approvers', {
      token: cashier.accessToken,
    });
    expect(missingRes.status).toBe(422);
    expect(
      normalizeApiErrorEnvelope(await missingRes.json())?.error.details[0]
        ?.field
    ).toBe('branch_id');

    const badUuidRes = await apiFetch(
      '/sales-returns/eligible-approvers?branch_id=not-a-uuid',
      { token: cashier.accessToken }
    );
    expect(badUuidRes.status).toBe(422);
    expect(
      normalizeApiErrorEnvelope(await badUuidRes.json())?.error.details[0]
        ?.field
    ).toBe('branch_id');

    // Unauthorized branch -> 403 FORBIDDEN_BRANCH
    const forbiddenRes = await apiFetch(
      `/sales-returns/eligible-approvers?branch_id=${MOCK_BRANCH_IDS.ALEXANDRIA}`,
      { token: cashier.accessToken }
    );
    expect(forbiddenRes.status).toBe(403);
    expect(
      normalizeApiErrorEnvelope(await forbiddenRes.json())?.error.code
    ).toBe('FORBIDDEN_BRANCH');

    // Downtown for Cashier -> active Admin + Pharmacists authorized for Downtown
    const cashierListRes = await apiFetch(
      `/sales-returns/eligible-approvers?branch_id=${MOCK_BRANCH_IDS.DOWNTOWN}`,
      { token: cashier.accessToken }
    );
    expect(cashierListRes.status).toBe(200);
    const cashierRaw: unknown = await cashierListRes.json();
    expect(Array.isArray(cashierRaw)).toBe(true);
    const cashierApprovers = Array.isArray(cashierRaw)
      ? cashierRaw.map((item) => normalizeEligibleReturnApprover(item))
      : [];
    expect(cashierApprovers.map((item) => item.employee_id)).toEqual(
      expect.arrayContaining([
        MOCK_SALES_EMPLOYEE_IDS.ADMIN_OMAR,
        MOCK_SALES_EMPLOYEE_IDS.PHARM_MONA,
        MOCK_SALES_EMPLOYEE_IDS.PHARM_KARIM,
        MOCK_SALES_EMPLOYEE_IDS.PHARM_SARAH,
      ])
    );
    expect(
      cashierApprovers.some(
        (item) =>
          item.employee_id === MOCK_SALES_EMPLOYEE_IDS.CASHIER_YOUSSEF ||
          item.employee_id === MOCK_SALES_EMPLOYEE_IDS.INACTIVE_SALMA ||
          item.employee_id === MOCK_SALES_EMPLOYEE_IDS.PHARM_ALX_NADIA
      )
    ).toBe(false);

    // BranchLocal parity for Pharmacist -> excludes Sarah (self)
    setMockCapabilities({ stage: 2, runtime_mode: 'BranchLocal' });
    const pharm = await loginAs('sarah.pharm@medcare.test');
    const pharmListRes = await apiFetch(
      `/sales-returns/eligible-approvers?branch_id=${MOCK_BRANCH_IDS.DOWNTOWN}`,
      { token: pharm.accessToken }
    );
    expect(pharmListRes.status).toBe(200);
    const pharmRaw: unknown = await pharmListRes.json();
    const pharmApprovers = Array.isArray(pharmRaw)
      ? pharmRaw.map((item) => normalizeEligibleReturnApprover(item))
      : [];
    expect(
      pharmApprovers.some(
        (item) => item.employee_id === MOCK_SALES_EMPLOYEE_IDS.PHARM_SARAH
      )
    ).toBe(false);
    expect(pharmApprovers).toHaveLength(3);
  });

  it('serves GET /sales-invoices/summary before :id, settles POST /sales-returns/:id/refund with idempotency & state checks, and updates summary totals', async () => {
    // Cloud blocks POST /sales-returns/:id/refund with 404 NOT_FOUND while summary succeeds
    setMockCapabilities({ stage: 2, runtime_mode: 'Cloud' });
    const cloudAdmin = await loginAs('admin@medcare.test');

    const cloudSummaryRes = await apiFetch('/sales-invoices/summary', {
      token: cloudAdmin.accessToken,
    });
    expect(cloudSummaryRes.status).toBe(200);
    const cloudSummary = normalizeSalesInvoicesSummary(
      await cloudSummaryRes.json()
    );
    expect(cloudSummary.currency_code).toBe('EGP');
    expect(cloudSummary.invoice_count).toBe(5);
    expect(cloudSummary.returns_count).toBe(2);
    expect(cloudSummary.pending_refund_returns_count).toBe(0);
    expect(cloudSummary.pending_refund_amount).toBe(0);
    expect(cloudSummary.net_sales).toBe(
      Number(
        (cloudSummary.gross_sales - cloudSummary.total_refunded).toFixed(2)
      )
    );

    const cloudSettleRes = await apiFetch(
      `/sales-returns/${MOCK_SALES_IDS.RETURN_DT_RESTOCK}/refund`,
      {
        method: 'POST',
        token: cloudAdmin.accessToken,
        idempotencyKey: 'cloud-settle-blocked-0001',
        body: { refund_method: 'CASH' },
      }
    );
    expect(cloudSettleRes.status).toBe(404);
    expect(
      normalizeApiErrorEnvelope(await cloudSettleRes.json())?.error.code
    ).toBe('NOT_FOUND');

    // BranchLocal: create a NOT_REFUNDED return, verify pending summary, then settle
    setMockCapabilities({ stage: 2, runtime_mode: 'BranchLocal' });
    const pharm = await loginAs('sarah.pharm@medcare.test');

    // Unauthorized branch summary -> 403 FORBIDDEN_BRANCH
    const forbiddenSummary = await apiFetch(
      `/sales-invoices/summary?branch_id=${MOCK_BRANCH_IDS.ALEXANDRIA}`,
      { token: pharm.accessToken }
    );
    expect(forbiddenSummary.status).toBe(403);
    expect(
      normalizeApiErrorEnvelope(await forbiddenSummary.json())?.error.code
    ).toBe('FORBIDDEN_BRANCH');

    const summaryBefore = normalizeSalesInvoicesSummary(
      await (
        await apiFetch(
          `/sales-invoices/summary?branch_id=${MOCK_BRANCH_IDS.DOWNTOWN}`,
          { token: pharm.accessToken }
        )
      ).json()
    );
    expect(summaryBefore.pending_refund_returns_count).toBe(0);
    expect(summaryBefore.pending_refund_amount).toBe(0);

    const deferredCreateRes = await apiFetch('/sales-returns', {
      method: 'POST',
      token: pharm.accessToken,
      idempotencyKey: 'deferred-create-for-settle-0001',
      body: {
        invoice_id: MOCK_SALES_IDS.INVOICE_DT_PAID,
        reason_code: 'DEFERRED_CASH_PICKUP',
        issue_cash_refund: false,
        lines: [
          {
            invoice_line_id: MOCK_SALES_IDS.INVOICE_LINE_DT_2_AUG,
            entered_uom_id: MOCK_PRODUCT_UOM_IDS.AUGMENTIN_BOX,
            entered_qty: 1,
            disposition: 'RESTOCK',
          },
        ],
      },
    });
    expect(deferredCreateRes.status).toBe(201);
    const deferredReturn = normalizeSalesReturn(await deferredCreateRes.json());
    expect(deferredReturn.refund_status).toBe('NOT_REFUNDED');
    expect(deferredReturn.refund_amount).toBe(0);
    expect(deferredReturn.lines[0]?.quantity_base).toBe(14);

    // Summary now reflects 1 pending refund return worth 138.00
    const summaryPending = normalizeSalesInvoicesSummary(
      await (
        await apiFetch(
          `/sales-invoices/summary?branch_id=${MOCK_BRANCH_IDS.DOWNTOWN}`,
          { token: pharm.accessToken }
        )
      ).json()
    );
    expect(summaryPending.pending_refund_returns_count).toBe(1);
    expect(summaryPending.pending_refund_amount).toBe(138);
    expect(summaryPending.total_refunded).toBe(summaryBefore.total_refunded);

    // Validation errors on settle: note > 500 and invalid refund_method
    const longNoteRes = await apiFetch(
      `/sales-returns/${deferredReturn.return_id}/refund`,
      {
        method: 'POST',
        token: pharm.accessToken,
        idempotencyKey: 'settle-long-note-0001',
        body: { refund_method: 'CASH', note: 'x'.repeat(501) },
      }
    );
    expect(longNoteRes.status).toBe(422);
    expect(
      normalizeApiErrorEnvelope(await longNoteRes.json())?.error.details[0]
        ?.field
    ).toBe('note');

    const badMethodRes = await apiFetch(
      `/sales-returns/${deferredReturn.return_id}/refund`,
      {
        method: 'POST',
        token: pharm.accessToken,
        idempotencyKey: 'settle-bad-method-0001',
        body: { refund_method: 'CARD' },
      }
    );
    expect(badMethodRes.status).toBe(422);
    expect(
      normalizeApiErrorEnvelope(await badMethodRes.json())?.error.details[0]
        ?.field
    ).toBe('refund_method');

    // Already REFUNDED return -> 409 INVALID_STATE_TRANSITION
    const alreadyRefundedRes = await apiFetch(
      `/sales-returns/${MOCK_SALES_IDS.RETURN_DT_RESTOCK}/refund`,
      {
        method: 'POST',
        token: pharm.accessToken,
        idempotencyKey: 'settle-already-refunded-0001',
        body: { refund_method: 'CASH' },
      }
    );
    expect(alreadyRefundedRes.status).toBe(409);
    expect(
      normalizeApiErrorEnvelope(await alreadyRefundedRes.json())?.error.code
    ).toBe('INVALID_STATE_TRANSITION');

    // Settle the NOT_REFUNDED return -> 200 OK
    const settleKey = 'settle-deferred-return-0001';
    const settlePayload = { refund_method: 'CASH', note: 'Paid at counter' };
    const settleRes = await apiFetch(
      `/sales-returns/${deferredReturn.return_id}/refund`,
      {
        method: 'POST',
        token: pharm.accessToken,
        idempotencyKey: settleKey,
        body: settlePayload,
      }
    );
    expect(settleRes.status).toBe(200);
    const settled = normalizeSalesReturn(await settleRes.json());
    expect(settled.refund_status).toBe('REFUNDED');
    expect(settled.refund_amount).toBe(138);
    expect(settled.refund).toMatchObject({
      sales_return_id: deferredReturn.return_id,
      amount: 138,
      method: 'CASH',
    });

    // Exact replay returns 200 without double-refunding
    const replayRes = await apiFetch(
      `/sales-returns/${deferredReturn.return_id}/refund`,
      {
        method: 'POST',
        token: pharm.accessToken,
        idempotencyKey: settleKey,
        body: settlePayload,
      }
    );
    expect(replayRes.status).toBe(200);
    expect(normalizeSalesReturn(await replayRes.json())).toEqual(settled);

    // Same key with different payload -> 409 IDEMPOTENCY_MISMATCH
    const mismatchRes = await apiFetch(
      `/sales-returns/${deferredReturn.return_id}/refund`,
      {
        method: 'POST',
        token: pharm.accessToken,
        idempotencyKey: settleKey,
        body: { refund_method: 'CASH', note: 'Different note' },
      }
    );
    expect(mismatchRes.status).toBe(409);
    expect(
      normalizeApiErrorEnvelope(await mismatchRes.json())?.error.code
    ).toBe('IDEMPOTENCY_MISMATCH');

    // Different key on now-REFUNDED return -> 409 INVALID_STATE_TRANSITION
    const secondSettleRes = await apiFetch(
      `/sales-returns/${deferredReturn.return_id}/refund`,
      {
        method: 'POST',
        token: pharm.accessToken,
        idempotencyKey: 'settle-deferred-return-0002',
        body: settlePayload,
      }
    );
    expect(secondSettleRes.status).toBe(409);
    expect(
      normalizeApiErrorEnvelope(await secondSettleRes.json())?.error.code
    ).toBe('INVALID_STATE_TRANSITION');

    // Parent invoice & summary updated accurately
    const updatedInvoice = normalizeSalesInvoice(
      await (
        await apiFetch(`/sales-invoices/${MOCK_SALES_IDS.INVOICE_DT_PAID}`, {
          token: pharm.accessToken,
        })
      ).json()
    );
    expect(updatedInvoice.refunded_amount).toBe(138);
    expect(updatedInvoice.payment_status).toBe('PARTIALLY_REFUNDED');
    expect(updatedInvoice.refunds).toHaveLength(1);

    const summaryAfter = normalizeSalesInvoicesSummary(
      await (
        await apiFetch(
          `/sales-invoices/summary?branch_id=${MOCK_BRANCH_IDS.DOWNTOWN}`,
          { token: pharm.accessToken }
        )
      ).json()
    );
    expect(summaryAfter.pending_refund_returns_count).toBe(0);
    expect(summaryAfter.pending_refund_amount).toBe(0);
    expect(summaryAfter.total_refunded).toBe(
      Number((summaryBefore.total_refunded + 138).toFixed(2))
    );
    expect(summaryAfter.net_sales).toBe(
      Number(
        (summaryAfter.gross_sales - summaryAfter.total_refunded).toFixed(2)
      )
    );
  });

  it('validates POST /sales-returns unit mode (entered_uom_id + entered_qty), mutual exclusivity, positive integer qty, foreign UOM, and reason_code max 40', async () => {
    setMockCapabilities({ stage: 2, runtime_mode: 'BranchLocal' });
    const cashier = await loginAs('cashier');

    // Both quantity_base AND entered_uom_id/entered_qty -> 422 on lines[0].quantity_base
    const bothModesRes = await apiFetch('/sales-returns', {
      method: 'POST',
      token: cashier.accessToken,
      idempotencyKey: 'unit-mode-both-0001',
      body: {
        invoice_id: MOCK_SALES_IDS.INVOICE_DT_PAID,
        reason_code: 'BOTH_MODES',
        lines: [
          {
            invoice_line_id: MOCK_SALES_IDS.INVOICE_LINE_DT_2_AUG,
            quantity_base: 14,
            entered_uom_id: MOCK_PRODUCT_UOM_IDS.AUGMENTIN_BOX,
            entered_qty: 1,
            disposition: 'RESTOCK',
          },
        ],
      },
    });
    expect(bothModesRes.status).toBe(422);
    expect(
      normalizeApiErrorEnvelope(await bothModesRes.json())?.error.details[0]
        ?.field
    ).toBe('lines[0].quantity_base');

    // Neither quantity_base nor entered_uom_id/entered_qty -> 422 on lines[0].quantity_base
    const neitherModeRes = await apiFetch('/sales-returns', {
      method: 'POST',
      token: cashier.accessToken,
      idempotencyKey: 'unit-mode-neither-0001',
      body: {
        invoice_id: MOCK_SALES_IDS.INVOICE_DT_PAID,
        reason_code: 'NEITHER_MODE',
        lines: [
          {
            invoice_line_id: MOCK_SALES_IDS.INVOICE_LINE_DT_2_AUG,
            disposition: 'RESTOCK',
          },
        ],
      },
    });
    expect(neitherModeRes.status).toBe(422);
    expect(
      normalizeApiErrorEnvelope(await neitherModeRes.json())?.error.details[0]
        ?.field
    ).toBe('lines[0].quantity_base');

    // Fractional entered_qty -> 422 on lines[0].entered_qty
    const fractionalQtyRes = await apiFetch('/sales-returns', {
      method: 'POST',
      token: cashier.accessToken,
      idempotencyKey: 'unit-mode-fractional-0001',
      body: {
        invoice_id: MOCK_SALES_IDS.INVOICE_DT_PAID,
        reason_code: 'FRACTIONAL_UNIT',
        lines: [
          {
            invoice_line_id: MOCK_SALES_IDS.INVOICE_LINE_DT_2_AUG,
            entered_uom_id: MOCK_PRODUCT_UOM_IDS.AUGMENTIN_BOX,
            entered_qty: 1.5,
            disposition: 'RESTOCK',
          },
        ],
      },
    });
    expect(fractionalQtyRes.status).toBe(422);
    expect(
      normalizeApiErrorEnvelope(await fractionalQtyRes.json())?.error.details[0]
        ?.field
    ).toBe('lines[0].entered_qty');

    // Foreign product UOM -> 422 on lines[0].entered_uom_id
    const foreignUomRes = await apiFetch('/sales-returns', {
      method: 'POST',
      token: cashier.accessToken,
      idempotencyKey: 'unit-mode-foreign-uom-0001',
      body: {
        invoice_id: MOCK_SALES_IDS.INVOICE_DT_PAID,
        reason_code: 'FOREIGN_UOM',
        lines: [
          {
            invoice_line_id: MOCK_SALES_IDS.INVOICE_LINE_DT_2_AUG,
            entered_uom_id: MOCK_PRODUCT_UOM_IDS.PANADOL_BOX,
            entered_qty: 1,
            disposition: 'RESTOCK',
          },
        ],
      },
    });
    expect(foreignUomRes.status).toBe(422);
    expect(
      normalizeApiErrorEnvelope(await foreignUomRes.json())?.error.details[0]
        ?.field
    ).toBe('lines[0].entered_uom_id');

    // reason_code > 40 chars -> 422 on reason_code
    const longReasonRes = await apiFetch('/sales-returns', {
      method: 'POST',
      token: cashier.accessToken,
      idempotencyKey: 'unit-mode-long-reason-0001',
      body: {
        invoice_id: MOCK_SALES_IDS.INVOICE_DT_PAID,
        reason_code: 'R'.repeat(41),
        lines: [
          {
            invoice_line_id: MOCK_SALES_IDS.INVOICE_LINE_DT_2_AUG,
            entered_uom_id: MOCK_PRODUCT_UOM_IDS.AUGMENTIN_BOX,
            entered_qty: 1,
            disposition: 'RESTOCK',
          },
        ],
      },
    });
    expect(longReasonRes.status).toBe(422);
    expect(
      normalizeApiErrorEnvelope(await longReasonRes.json())?.error.details[0]
        ?.field
    ).toBe('reason_code');
  });
});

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
import { normalizeDashboardOverview } from '../lib/api/dashboardNormalizers';
import {
  isPlainRecord,
  normalizeApiErrorEnvelope,
} from '../lib/api/normalizers';
import type { NormalizedApiErrorEnvelope } from '../types/api';
import {
  ADMIN_MOCK_USER,
  CASHIER_MOCK_USER,
  PHARMACIST_MOCK_USER,
  handlers,
  resetMockAuth,
  resetMockCapabilities,
  resetMockDashboard,
  resetMockLocalNode,
  setMockCapabilities,
  setMockDashboardOverviewOverride,
  setMockLocalNodeState,
} from './handlers';
import {
  seedMockInventoryBalances,
  INITIAL_BALANCES,
  resetMockInventory,
} from './inventoryHandlers';
import { MOCK_BRANCH_IDS } from './salesSeed';

const CLOUD_BASE_URL = 'http://localhost:5001/api/v1';
const LOCAL_NODE_BASE_URL = 'http://localhost:5002/api/v1';
const server = setupServer(...handlers);

async function requestJson(
  url: string,
  options: {
    method?: string;
    token?: string;
    body?: unknown;
  } = {}
): Promise<Response> {
  const headers = new Headers();
  if (options.token) {
    headers.set('Authorization', `Bearer ${options.token}`);
  }
  let body: string | undefined;
  if (options.body !== undefined) {
    headers.set('Content-Type', 'application/json');
    body = JSON.stringify(options.body);
  }
  return fetch(url, {
    method: options.method ?? 'GET',
    headers,
    body,
  });
}

async function readErrorEnvelope(
  response: Response
): Promise<NormalizedApiErrorEnvelope> {
  const envelope = normalizeApiErrorEnvelope(await response.json());
  if (!envelope) {
    throw new Error('Expected NormalizedApiErrorEnvelope response.');
  }
  return envelope;
}

async function loginAs(username: string, baseUrl: string): Promise<string> {
  const response = await requestJson(`${baseUrl}/auth/login`, {
    method: 'POST',
    body: {
      organization_code: 'MEDCARE',
      username,
      password: 'password123',
    },
  });
  expect(response.status).toBe(200);
  const payload: unknown = await response.json();
  if (!isPlainRecord(payload) || typeof payload.access_token !== 'string') {
    throw new Error('Expected access_token in login response.');
  }
  return payload.access_token;
}

describe('dashboardHandlers (MSW GET /api/v1/dashboard/overview)', () => {
  beforeAll(() => {
    server.listen({ onUnhandledRequest: 'error' });
  });

  afterAll(() => {
    server.close();
  });

  beforeEach(() => {
    resetMockAuth();
    resetMockCapabilities();
    resetMockLocalNode();
    resetMockDashboard();
    setMockCapabilities({ stage: 2, runtime_mode: 'Cloud' });
  });

  afterEach(() => {
    vi.useRealTimers();
    resetMockInventory();
    server.resetHandlers();
    resetMockAuth();
    resetMockCapabilities();
    resetMockLocalNode();
    resetMockDashboard();
  });

  it('rejects unauthenticated and invalid-token requests with 401 UNAUTHORIZED', async () => {
    const missingToken = await requestJson(
      `${CLOUD_BASE_URL}/dashboard/overview`
    );
    expect(missingToken.status).toBe(401);
    const missingError = await readErrorEnvelope(missingToken);
    expect(missingError.error.code).toBe('UNAUTHORIZED');

    const badToken = await requestJson(`${CLOUD_BASE_URL}/dashboard/overview`, {
      token: 'stale-or-invalid-token',
    });
    expect(badToken.status).toBe(401);
    const badError = await readErrorEnvelope(badToken);
    expect(badError.error.code).toBe('UNAUTHORIZED');
  });

  it('validates branch_id UUID format and rejects malformed values with 422 VALIDATION_ERROR', async () => {
    const token = await loginAs(ADMIN_MOCK_USER.username, CLOUD_BASE_URL);

    const response = await requestJson(
      `${CLOUD_BASE_URL}/dashboard/overview?branch_id=not-a-uuid`,
      { token }
    );
    expect(response.status).toBe(422);
    const envelope = await readErrorEnvelope(response);
    expect(envelope.error.code).toBe('VALIDATION_ERROR');
    expect(envelope.error.details[0]?.field).toBe('branch_id');
  });

  it('returns org-wide and branch-specific deterministic Cloud KPIs for ALL-scope Admin', async () => {
    vi.useFakeTimers({ toFake: ['Date'] });
    vi.setSystemTime(new Date('2026-12-01T12:00:00Z'));
    seedMockInventoryBalances([
      ...INITIAL_BALANCES,
      {
        ...INITIAL_BALANCES[0],
        location_id: crypto.randomUUID(),
        on_hand_qty_base: 0,
        available_qty_base: 0,
      },
    ]);
    const token = await loginAs(ADMIN_MOCK_USER.username, CLOUD_BASE_URL);

    const allResp = await requestJson(`${CLOUD_BASE_URL}/dashboard/overview`, {
      token,
    });
    expect(allResp.status).toBe(200);
    const allOverview = normalizeDashboardOverview(await allResp.json());

    expect(allOverview.runtime_mode).toBe('Cloud');
    expect(allOverview.branch_id).toBeNull();
    expect(allOverview.currency_code).toBe('EGP');
    expect(allOverview.pending_sync_outbox_count).toBe(0);
    expect(allOverview.today_sales_count).toBeGreaterThan(0);
    expect(allOverview.month_sales_count).toBeGreaterThan(0);
    expect(allOverview.open_draft_orders_count).toBeGreaterThan(0);
    expect(allOverview.pending_refund_returns_count).toBeGreaterThan(0);
    expect(allOverview.active_products_count).toBeGreaterThan(0);
    expect(allOverview.low_stock_count).toBeGreaterThan(0);
    expect(allOverview.out_of_stock_count).toBeGreaterThan(0);
    expect(allOverview.near_expiry_batches_count).toBeGreaterThan(0);
    expect(allOverview.expired_batches_count).toBeGreaterThan(0);

    const dtResp = await requestJson(
      `${CLOUD_BASE_URL}/dashboard/overview?branch_id=${MOCK_BRANCH_IDS.DOWNTOWN}`,
      { token }
    );
    expect(dtResp.status).toBe(200);
    const dtOverview = normalizeDashboardOverview(await dtResp.json());

    const alxResp = await requestJson(
      `${CLOUD_BASE_URL}/dashboard/overview?branch_id=${MOCK_BRANCH_IDS.ALEXANDRIA}`,
      { token }
    );
    expect(alxResp.status).toBe(200);
    const alxOverview = normalizeDashboardOverview(await alxResp.json());

    expect(dtOverview.branch_id).toBe(MOCK_BRANCH_IDS.DOWNTOWN);
    expect(alxOverview.branch_id).toBe(MOCK_BRANCH_IDS.ALEXANDRIA);
    expect(dtOverview.today_sales_count + alxOverview.today_sales_count).toBe(
      allOverview.today_sales_count
    );
    expect(dtOverview.low_stock_count + alxOverview.low_stock_count).toBe(
      allOverview.low_stock_count
    );
  });

  it('enforces 403 FORBIDDEN_BRANCH when an assigned-branch user requests an unassigned branch', async () => {
    const pharmacistToken = await loginAs(
      PHARMACIST_MOCK_USER.username,
      CLOUD_BASE_URL
    );

    const allowedResp = await requestJson(
      `${CLOUD_BASE_URL}/dashboard/overview`,
      { token: pharmacistToken }
    );
    expect(allowedResp.status).toBe(200);
    const allowedOverview = normalizeDashboardOverview(
      await allowedResp.json()
    );
    expect(allowedOverview.branch_id).toBe(MOCK_BRANCH_IDS.DOWNTOWN);

    const forbiddenResp = await requestJson(
      `${CLOUD_BASE_URL}/dashboard/overview?branch_id=${MOCK_BRANCH_IDS.ALEXANDRIA}`,
      { token: pharmacistToken }
    );
    expect(forbiddenResp.status).toBe(403);
    const forbiddenEnvelope = await readErrorEnvelope(forbiddenResp);
    expect(forbiddenEnvelope.error.code).toBe('FORBIDDEN_BRANCH');

    const cashierToken = await loginAs(
      CASHIER_MOCK_USER.username,
      CLOUD_BASE_URL
    );
    const cashierForbidden = await requestJson(
      `${CLOUD_BASE_URL}/dashboard/overview?branch_id=${MOCK_BRANCH_IDS.ALEXANDRIA}`,
      { token: cashierToken }
    );
    expect(cashierForbidden.status).toBe(403);
    const cashierEnvelope = await readErrorEnvelope(cashierForbidden);
    expect(cashierEnvelope.error.code).toBe('FORBIDDEN_BRANCH');
  });

  it('reflects BranchLocal runtime, live pending_sync_outbox_count, and enrolled branch enforcement', async () => {
    setMockCapabilities({ stage: 2, runtime_mode: 'BranchLocal' });
    setMockLocalNodeState({ is_enrolled: true, pending_outbox_count: 5 });

    const token = await loginAs(ADMIN_MOCK_USER.username, LOCAL_NODE_BASE_URL);

    const overviewResp = await requestJson(
      `${LOCAL_NODE_BASE_URL}/dashboard/overview`,
      { token }
    );
    expect(overviewResp.status).toBe(200);
    const overview = normalizeDashboardOverview(await overviewResp.json());
    expect(overview.runtime_mode).toBe('BranchLocal');
    expect(overview.branch_id).toBe(MOCK_BRANCH_IDS.DOWNTOWN);
    expect(overview.pending_sync_outbox_count).toBe(5);

    // BranchLocal enforces enrolled-branch scoping even for Admin
    const forbiddenResp = await requestJson(
      `${LOCAL_NODE_BASE_URL}/dashboard/overview?branch_id=${MOCK_BRANCH_IDS.ALEXANDRIA}`,
      { token }
    );
    expect(forbiddenResp.status).toBe(403);
    const forbiddenEnvelope = await readErrorEnvelope(forbiddenResp);
    expect(forbiddenEnvelope.error.code).toBe('FORBIDDEN_BRANCH');

    // Sync Now drains pending outbox count reflected in subsequent dashboard reads
    const syncResp = await requestJson(
      `${LOCAL_NODE_BASE_URL}/local-node/sync-now`,
      { method: 'POST', token }
    );
    expect(syncResp.status).toBe(200);

    const refreshedResp = await requestJson(
      `${LOCAL_NODE_BASE_URL}/dashboard/overview`,
      { token }
    );
    expect(refreshedResp.status).toBe(200);
    const refreshed = normalizeDashboardOverview(await refreshedResp.json());
    expect(refreshed.pending_sync_outbox_count).toBe(0);
  });

  it('supports setMockDashboardOverviewOverride and resetMockDashboard for deterministic test assertions', async () => {
    const token = await loginAs(ADMIN_MOCK_USER.username, CLOUD_BASE_URL);

    setMockDashboardOverviewOverride({
      today_sales_count: 99,
      today_net_sales: 12345.67,
      low_stock_count: 11,
      expired_batches_count: 4,
    });

    const overriddenResp = await requestJson(
      `${CLOUD_BASE_URL}/dashboard/overview`,
      { token }
    );
    expect(overriddenResp.status).toBe(200);
    const overridden = normalizeDashboardOverview(await overriddenResp.json());
    expect(overridden.today_sales_count).toBe(99);
    expect(overridden.today_net_sales).toBe(12345.67);
    expect(overridden.low_stock_count).toBe(11);
    expect(overridden.expired_batches_count).toBe(4);

    resetMockDashboard();

    const resetResp = await requestJson(
      `${CLOUD_BASE_URL}/dashboard/overview`,
      { token }
    );
    expect(resetResp.status).toBe(200);
    const resetOverview = normalizeDashboardOverview(await resetResp.json());
    expect(resetOverview.today_sales_count).not.toBe(99);
    expect(resetOverview.low_stock_count).not.toBe(11);
  });
});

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
import {
  isPlainRecord,
  normalizeApiErrorEnvelope,
} from '../lib/api/normalizers';
import type { NormalizedApiErrorEnvelope } from '../types/api';
import {
  ADMIN_MOCK_USER,
  PHARMACIST_MOCK_USER,
  getMockLocalNodeState,
  handlers,
  resetMockAuth,
  resetMockCapabilities,
  resetMockLocalNode,
  setMockCapabilities,
  setMockLocalNodeState,
} from './handlers';
import { MOCK_BRANCH_IDS, ORGANIZATION_ID } from './salesSeed';

const LOCAL_NODE_BASE_URL = 'http://localhost:5002/api/v1';
const CLOUD_BASE_URL = 'http://localhost:5001/api/v1';
const server = setupServer(...handlers);

async function requestJson(
  url: string,
  options: {
    method?: string;
    token?: string;
    body?: unknown;
    rawBody?: string;
  } = {}
): Promise<Response> {
  const headers = new Headers();
  if (options.token) {
    headers.set('Authorization', `Bearer ${options.token}`);
  }
  let body: string | undefined;
  if (options.rawBody !== undefined) {
    headers.set('Content-Type', 'application/json');
    body = options.rawBody;
  } else if (options.body !== undefined) {
    headers.set('Content-Type', 'application/json');
    body = JSON.stringify(options.body);
  }
  return fetch(url, {
    method: options.method ?? 'GET',
    headers,
    body,
  });
}

async function readJsonObject(
  response: Response
): Promise<Record<string, unknown>> {
  const payload: unknown = await response.json();
  if (!isPlainRecord(payload)) {
    throw new Error('Expected JSON object response.');
  }
  return payload;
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

async function loginAs(username: string): Promise<string> {
  const response = await requestJson(`${LOCAL_NODE_BASE_URL}/auth/login`, {
    method: 'POST',
    body: {
      organization_code: 'MEDCARE',
      username,
      password: 'password123',
    },
  });
  expect(response.status).toBe(200);
  const payload = await readJsonObject(response);
  if (typeof payload.access_token !== 'string') {
    throw new Error('Expected access_token in login response.');
  }
  return payload.access_token;
}

describe('localNodeHandlers (MSW BranchLocal)', () => {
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
    setMockCapabilities({ stage: 2, runtime_mode: 'BranchLocal' });
  });

  afterEach(() => {
    server.resetHandlers();
    resetMockAuth();
    resetMockCapabilities();
    resetMockLocalNode();
  });

  describe('Cloud runtime mode 404 gating', () => {
    it('returns 404 NOT_FOUND for all 4 local-node endpoints in Cloud mode', async () => {
      setMockCapabilities({ stage: 2, runtime_mode: 'Cloud' });

      const endpoints: Array<{ path: string; method: 'GET' | 'POST' }> = [
        { path: '/local-node/status', method: 'GET' },
        { path: '/local-node/activate', method: 'POST' },
        { path: '/local-node/sync-now', method: 'POST' },
        { path: '/local-node/reset', method: 'POST' },
      ];

      for (const endpoint of endpoints) {
        const response = await requestJson(
          `${CLOUD_BASE_URL}${endpoint.path}`,
          {
            method: endpoint.method,
            body: endpoint.method === 'POST' ? {} : undefined,
          }
        );
        expect(response.status).toBe(404);
        const envelope = await readErrorEnvelope(response);
        expect(envelope.error.code).toBe('NOT_FOUND');
      }
    });

    it('treats requests targeting port :5002 as BranchLocal even if capabilities are Cloud', async () => {
      setMockCapabilities({ stage: 2, runtime_mode: 'Cloud' });

      const response = await requestJson(
        `${LOCAL_NODE_BASE_URL}/local-node/status`
      );
      expect(response.status).toBe(200);
      const data = await readJsonObject(response);
      expect(data.runtime_mode).toBe('BranchLocal');
      expect(data.is_enrolled).toBe(true);
    });
  });

  describe('GET /api/v1/local-node/status', () => {
    it('returns 200 OK with MEDCARE Downtown metadata when enrolled', async () => {
      const response = await requestJson(
        `${LOCAL_NODE_BASE_URL}/local-node/status`
      );
      expect(response.status).toBe(200);

      const data = await readJsonObject(response);
      expect(data).toEqual({
        runtime_mode: 'BranchLocal',
        is_enrolled: true,
        organization_id: ORGANIZATION_ID,
        branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
        branch_code: 'MED-DT',
        branch_name: 'MedCare - Downtown Flagship',
        cloud_base_url: 'http://localhost:5001',
        last_bootstrap_at: '2026-12-07T18:00:00+00:00',
        pending_outbox_count: 0,
        credential_expires_at: '2027-01-26T18:00:00+00:00',
        auth_failed: false,
        last_sync_error_code: null,
        last_sync_error_message: null,
        parked_outbox_count: 0,
        conflict_halted: false,
      });
    });

    it('returns null metadata when unenrolled', async () => {
      setMockLocalNodeState({ is_enrolled: false, pending_outbox_count: 3 });

      const response = await requestJson(
        `${LOCAL_NODE_BASE_URL}/local-node/status`
      );
      expect(response.status).toBe(200);

      const data = await readJsonObject(response);
      expect(data).toEqual({
        runtime_mode: 'BranchLocal',
        is_enrolled: false,
        organization_id: null,
        branch_id: null,
        branch_code: null,
        branch_name: null,
        cloud_base_url: null,
        last_bootstrap_at: null,
        pending_outbox_count: 0,
        credential_expires_at: null,
        auth_failed: false,
        last_sync_error_code: null,
        last_sync_error_message: null,
        parked_outbox_count: 0,
        conflict_halted: false,
      });
    });
  });

  describe('POST /api/v1/local-node/activate', () => {
    it('returns 400 MALFORMED_REQUEST when body is not a JSON object', async () => {
      const response = await requestJson(
        `${LOCAL_NODE_BASE_URL}/local-node/activate`,
        {
          method: 'POST',
          rawBody: '["not-an-object"]',
        }
      );
      expect(response.status).toBe(400);
      const envelope = await readErrorEnvelope(response);
      expect(envelope.error.code).toBe('MALFORMED_REQUEST');
    });

    it('returns 422 VALIDATION_ERROR when token is blank or cloud_base_url is invalid', async () => {
      const response = await requestJson(
        `${LOCAL_NODE_BASE_URL}/local-node/activate`,
        {
          method: 'POST',
          body: {
            token: '   ',
            cloud_base_url: 'ftp://invalid-scheme.local',
          },
        }
      );
      expect(response.status).toBe(422);
      const envelope = await readErrorEnvelope(response);
      expect(envelope.error.code).toBe('VALIDATION_ERROR');
      expect(envelope.error.details).toEqual(
        expect.arrayContaining([
          expect.objectContaining({ field: 'token' }),
          expect.objectContaining({ field: 'cloud_base_url' }),
        ])
      );
    });

    it('returns 401 UNAUTHORIZED for invalid, expired, or already-redeemed tokens', async () => {
      for (const badToken of ['invalid-token', 'expired-token']) {
        const response = await requestJson(
          `${LOCAL_NODE_BASE_URL}/local-node/activate`,
          {
            method: 'POST',
            body: { token: badToken },
          }
        );
        expect(response.status).toBe(401);
        const envelope = await readErrorEnvelope(response);
        expect(envelope.error.code).toBe('UNAUTHORIZED');
      }

      const firstOk = await requestJson(
        `${LOCAL_NODE_BASE_URL}/local-node/activate`,
        {
          method: 'POST',
          body: { token: 'enr_one_time_token' },
        }
      );
      expect(firstOk.status).toBe(200);

      const replay = await requestJson(
        `${LOCAL_NODE_BASE_URL}/local-node/activate`,
        {
          method: 'POST',
          body: { token: 'enr_one_time_token' },
        }
      );
      expect(replay.status).toBe(401);
      const replayEnvelope = await readErrorEnvelope(replay);
      expect(replayEnvelope.error.code).toBe('UNAUTHORIZED');
    });

    it('returns 409 CONFLICT when token simulates cloud-unreachable', async () => {
      const response = await requestJson(
        `${LOCAL_NODE_BASE_URL}/local-node/activate`,
        {
          method: 'POST',
          body: { token: 'cloud-unreachable' },
        }
      );
      expect(response.status).toBe(409);
      const envelope = await readErrorEnvelope(response);
      expect(envelope.error.code).toBe('CONFLICT');
    });

    it('returns 200 OK with bootstrap counts and enrolls the node', async () => {
      setMockLocalNodeState({ is_enrolled: false, last_bootstrap_at: null });

      const response = await requestJson(
        `${LOCAL_NODE_BASE_URL}/local-node/activate`,
        {
          method: 'POST',
          body: {
            token: 'enr_valid_downtown_01',
            cloud_base_url: 'https://cloud.medcare.test/',
          },
        }
      );
      expect(response.status).toBe(200);

      const data = await readJsonObject(response);
      expect(data).toMatchObject({
        organization_id: ORGANIZATION_ID,
        organization_code: 'MEDCARE',
        branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
        branch_code: 'MED-DT',
        branch_name: 'MedCare - Downtown Flagship',
        cloud_base_url: 'https://cloud.medcare.test',
        bootstrap_applied: true,
        employees_synced: 13,
        users_synced: 12,
        categories_synced: 25,
        products_synced: 91,
        product_uoms_synced: 210,
        locations_synced: 5,
        reorder_rules_synced: 40,
        inventory_batches_synced: 42,
        stock_balances_synced: 48,
        sales_orders_synced: 20,
        sales_invoices_synced: 13,
        sales_payments_synced: 13,
        sales_returns_synced: 5,
        sales_refunds_synced: 4,
        inventory_txns_synced: 56,
      });
      expect(typeof data.credential_expires_at).toBe('string');
      expect(typeof data.synced_at).toBe('string');

      const state = getMockLocalNodeState();
      expect(state.is_enrolled).toBe(true);
      expect(state.cloud_base_url).toBe('https://cloud.medcare.test');
      expect(state.last_bootstrap_at).toBe(data.synced_at);
    });
  });

  describe('POST /api/v1/local-node/sync-now', () => {
    it('returns 401 UNAUTHORIZED when unauthenticated', async () => {
      const response = await requestJson(
        `${LOCAL_NODE_BASE_URL}/local-node/sync-now`,
        { method: 'POST' }
      );
      expect(response.status).toBe(401);
      const envelope = await readErrorEnvelope(response);
      expect(envelope.error.code).toBe('UNAUTHORIZED');
    });

    it('returns 403 FORBIDDEN for Cashier role', async () => {
      const cashierToken = await loginAs('cashier');
      const response = await requestJson(
        `${LOCAL_NODE_BASE_URL}/local-node/sync-now`,
        {
          method: 'POST',
          token: cashierToken,
        }
      );
      expect(response.status).toBe(403);
      const envelope = await readErrorEnvelope(response);
      expect(envelope.error.code).toBe('FORBIDDEN');
    });

    it('returns 409 CONFLICT when node is not enrolled', async () => {
      setMockLocalNodeState({ is_enrolled: false });
      const adminToken = await loginAs(ADMIN_MOCK_USER.username);

      const response = await requestJson(
        `${LOCAL_NODE_BASE_URL}/local-node/sync-now`,
        {
          method: 'POST',
          token: adminToken,
        }
      );
      expect(response.status).toBe(409);
      const envelope = await readErrorEnvelope(response);
      expect(envelope.error.code).toBe('CONFLICT');
    });

    it('returns 200 OK and drains pending outbox for Admin and Pharmacist', async () => {
      setMockLocalNodeState({ pending_outbox_count: 3 });
      const adminToken = await loginAs(ADMIN_MOCK_USER.username);

      const adminResponse = await requestJson(
        `${LOCAL_NODE_BASE_URL}/local-node/sync-now`,
        {
          method: 'POST',
          token: adminToken,
        }
      );
      expect(adminResponse.status).toBe(200);
      const adminData = await readJsonObject(adminResponse);
      expect(adminData).toEqual({
        executed: true,
        synced_operations_count: 3,
        conflict_halted: false,
        pull_pages_applied: 1,
        bootstrap_applied: false,
        had_transient_failure: false,
        pending_outbox_count: 0,
        auth_failed: false,
        last_sync_error_code: null,
        last_sync_error_message: null,
        parked_outbox_count: 0,
      });

      setMockLocalNodeState({ pending_outbox_count: 2 });
      const pharmacistToken = await loginAs(PHARMACIST_MOCK_USER.username);
      const pharmacistResponse = await requestJson(
        `${LOCAL_NODE_BASE_URL}/local-node/sync-now`,
        {
          method: 'POST',
          token: pharmacistToken,
        }
      );
      expect(pharmacistResponse.status).toBe(200);
      const pharmacistData = await readJsonObject(pharmacistResponse);
      expect(pharmacistData.synced_operations_count).toBe(2);
      expect(pharmacistData.pending_outbox_count).toBe(0);
    });

    it('preserves pending_outbox_count when conflict_halted or had_transient_failure is set', async () => {
      const adminToken = await loginAs(ADMIN_MOCK_USER.username);

      setMockLocalNodeState({
        pending_outbox_count: 4,
        conflict_halted: true,
        had_transient_failure: false,
      });
      const conflictResp = await requestJson(
        `${LOCAL_NODE_BASE_URL}/local-node/sync-now`,
        { method: 'POST', token: adminToken }
      );
      expect(conflictResp.status).toBe(200);
      const conflictData = await readJsonObject(conflictResp);
      expect(conflictData).toEqual({
        executed: true,
        synced_operations_count: 0,
        conflict_halted: true,
        pull_pages_applied: 0,
        bootstrap_applied: false,
        had_transient_failure: false,
        pending_outbox_count: 4,
        auth_failed: false,
        last_sync_error_code: null,
        last_sync_error_message: null,
        parked_outbox_count: 0,
      });

      setMockLocalNodeState({
        pending_outbox_count: 5,
        conflict_halted: false,
        had_transient_failure: true,
      });
      const transientResp = await requestJson(
        `${LOCAL_NODE_BASE_URL}/local-node/sync-now`,
        { method: 'POST', token: adminToken }
      );
      expect(transientResp.status).toBe(200);
      const transientData = await readJsonObject(transientResp);
      expect(transientData).toEqual({
        executed: true,
        synced_operations_count: 0,
        conflict_halted: false,
        pull_pages_applied: 0,
        bootstrap_applied: false,
        had_transient_failure: true,
        pending_outbox_count: 5,
        auth_failed: false,
        last_sync_error_code: null,
        last_sync_error_message: null,
        parked_outbox_count: 0,
      });
    });
  });

  describe('POST /api/v1/local-node/reset', () => {
    it.each([
      ['', 401, 'UNAUTHORIZED'],
      ['cashier', 403, 'FORBIDDEN'],
      [PHARMACIST_MOCK_USER.username, 403, 'FORBIDDEN'],
      [ADMIN_MOCK_USER.username, 403, 'FORBIDDEN_BRANCH'],
    ] as const)(
      'rejects unauthorized reset by %s',
      async (name, status, code) => {
        const token = name ? await loginAs(name) : undefined;
        if (name === ADMIN_MOCK_USER.username)
          setMockLocalNodeState({
            branch_id: '11111111-2222-4111-8111-000000000002',
          });
        const before = getMockLocalNodeState();
        const response = await requestJson(
          LOCAL_NODE_BASE_URL + '/local-node/reset',
          { method: 'POST', token }
        );
        expect(response.status).toBe(status);
        expect((await readErrorEnvelope(response)).error.code).toBe(code);
        expect(getMockLocalNodeState()).toEqual(before);
      }
    );

    it('returns 200 OK and clears enrollment state', async () => {
      const token = await loginAs(ADMIN_MOCK_USER.username);
      setMockLocalNodeState({ pending_outbox_count: 2 });

      const response = await requestJson(
        `${LOCAL_NODE_BASE_URL}/local-node/reset`,
        { method: 'POST', token }
      );
      expect(response.status).toBe(200);

      const data = await readJsonObject(response);
      expect(data).toEqual({
        reset: true,
        local_data_cleared: true,
        synced_operations_count: 2,
        is_enrolled: false,
        message:
          'Local node enrollment state cleared. The node is ready for fresh activation via POST /api/v1/local-node/activate.',
      });

      const statusResp = await requestJson(
        `${LOCAL_NODE_BASE_URL}/local-node/status`
      );
      const statusData = await readJsonObject(statusResp);
      expect(statusData.is_enrolled).toBe(false);
      expect(statusData.organization_id).toBeNull();
      expect(statusData.branch_id).toBeNull();
      expect(statusData.pending_outbox_count).toBe(0);
    });
  });
});

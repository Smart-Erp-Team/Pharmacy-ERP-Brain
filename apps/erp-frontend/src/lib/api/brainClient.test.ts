import axios from 'axios';
import {
  afterAll,
  afterEach,
  beforeAll,
  describe,
  expect,
  it,
  vi,
} from 'vitest';
import { http, HttpResponse } from 'msw';
import { setupServer } from 'msw/node';
import authTokenPair from '@contracts/fixtures/auth-token-pair.json';
import { QueryClient } from '@tanstack/react-query';
import {
  MOCK_BRAIN_IDS,
  MOCK_BRAIN_PROPOSAL_HASHES,
  resetMockBrainState,
} from '../../mocks/brainHandlers';
import { MOCK_BRANCH_IDS } from '../../mocks/branchHandlers';
import { handlers, resetMockAuth } from '../../mocks/handlers';
import { MOCK_PRODUCT_IDS } from '../../mocks/productHandlers';
import { useAuthStore } from '../../stores/authStore';
import type { CurrentUser } from '../../types/api';
import {
  canApproveBrainProposals,
  canReadBrainInsights,
  canReadBrainJobs,
  ROLE_PERMISSIONS,
} from '../auth/permissions';
import {
  registerSessionEndHandler,
  registerSessionUserUpdatedHandler,
} from '../auth/sessionEvents';
import { tokenStorage } from '../auth/tokenStorage';
import {
  BRAIN_CACHE_ROOT,
  PRODUCTS_REORDER_RULES_KEY,
  brainKeys,
  invalidateAfterProposalDecision,
} from '../brainCache';
import { DASHBOARD_OVERVIEW_QUERY_KEY } from '../dashboardCache';
import {
  INVENTORY_BALANCES_KEY,
  INVENTORY_SUMMARY_KEY,
} from '../inventoryCache';
import { queryClient } from '../queryClient';
import {
  createProposalFromRecommendation,
  decideBrainProposal,
  getBrainHealth,
  getBrainProposal,
  getLatestForecast,
  listBrainInsights,
  listBrainJobs,
  listBrainProposals,
  listBrainRecommendations,
} from './brainApi';
import { BrainClientError, brainClient } from './brainClient';
import {
  formatBrainActionErrorCode,
  formatBrainActionResultMessage,
  formatBrainError,
  getBrainSupportRef,
} from './brainErrorFormatting';
import { apiClient, syncApiClientBaseUrl } from './client';
import { IDEMPOTENCY_KEY_HEADER } from './idempotency';

const server = setupServer(...handlers);

const ROTATED_CLOUD_ACCESS_TOKEN = 'rotated_cloud_access_token';
const ROTATED_CLOUD_REFRESH_TOKEN = 'rotated_cloud_refresh_token';

const buildUser = (overrides: Partial<CurrentUser> = {}): CurrentUser => ({
  user_id: '11111111-4444-4111-8111-000000000001',
  employee_id: '11111111-3333-4111-8111-000000000001',
  organization_id: '11111111-1111-4111-8111-111111111101',
  username: 'admin@medcare.test',
  role: 'Admin',
  branch_scope: 'ALL',
  branch_ids: [],
  scopes: [...ROLE_PERMISSIONS.Admin],
  runtime_mode: 'Cloud',
  ...overrides,
});

const brainErrorResponse = (
  status: number,
  code:
    | 'VALIDATION_ERROR'
    | 'NOT_FOUND'
    | 'CONFLICT'
    | 'UNAUTHORIZED'
    | 'FORBIDDEN'
    | 'DEPENDENCY_UNAVAILABLE'
    | 'INTERNAL_ERROR',
  message: string,
  details: Array<{ field?: string; issue: string }> = [],
  traceId = '4bf92f3577b34da6a3ce929d0e0e4736'
) =>
  HttpResponse.json(
    {
      error: {
        code,
        message,
        details,
        trace_id: traceId,
      },
    },
    { status }
  );

beforeAll(() => server.listen({ onUnhandledRequest: 'error' }));

afterEach(() => {
  server.resetHandlers();
  resetMockAuth();
  resetMockBrainState();
  registerSessionEndHandler(null);
  registerSessionUserUpdatedHandler(null);
  tokenStorage.clearAllNodes();
  tokenStorage.resetActiveNode();
  syncApiClientBaseUrl('cloud');
  queryClient.clear();
  vi.unstubAllEnvs();
  vi.restoreAllMocks();
});

afterAll(() => server.close());

describe('brainClient guards, HTML protection, and error sanitization', () => {
  it('synchronously rejects on BranchLocal with BRANCH_LOCAL_BLOCKED and zero HTTP calls', async () => {
    let networkHit = false;
    server.use(
      http.get('*/brain/api/v1/brain/*', () => {
        networkHit = true;
        return HttpResponse.json({ items: [] });
      })
    );

    tokenStorage.setActiveNode('branchLocal');
    tokenStorage.setTokens('local_access', 'local_refresh', 'branchLocal');
    tokenStorage.setTokens('cloud_access', 'cloud_refresh', 'cloud');

    await expect(listBrainInsights()).rejects.toMatchObject({
      name: 'BrainClientError',
      code: 'BRANCH_LOCAL_BLOCKED',
    });

    await expect(getBrainHealth()).rejects.toMatchObject({
      name: 'BrainClientError',
      code: 'BRANCH_LOCAL_BLOCKED',
    });

    expect(networkHit).toBe(false);
  });

  it('synchronously rejects auth routes when Cloud access token is absent, while allowing /health', async () => {
    let insightsHit = false;
    server.use(
      http.get('*/brain/api/v1/brain/insights', () => {
        insightsHit = true;
        return HttpResponse.json({ items: [] });
      })
    );

    tokenStorage.setActiveNode('cloud');
    tokenStorage.clearTokens('cloud');

    await expect(listBrainInsights()).rejects.toMatchObject({
      name: 'BrainClientError',
      code: 'UNAUTHORIZED',
      status: 401,
      details: [{ issue: 'missing_token' }],
    });
    expect(insightsHit).toBe(false);

    const health = await getBrainHealth();
    expect(health.status).toBe('ok');
  });

  it('rejects text/html on both 200 and 503 (/health and business routes) as INVALID_RESPONSE', async () => {
    tokenStorage.setActiveNode('cloud');
    tokenStorage.setTokens('cloud_token', 'cloud_refresh', 'cloud');

    server.use(
      http.get('*/brain/api/v1/brain/insights', () =>
        HttpResponse.html('<!doctype html><html><body>SPA</body></html>', {
          status: 200,
        })
      ),
      http.get('*/brain/api/v1/brain/health', () =>
        HttpResponse.html('<html><body>503 Bad Gateway</body></html>', {
          status: 503,
        })
      )
    );

    await expect(listBrainInsights()).rejects.toMatchObject({
      name: 'BrainClientError',
      code: 'INVALID_RESPONSE',
      status: 200,
    });

    await expect(getBrainHealth()).rejects.toMatchObject({
      name: 'BrainClientError',
      code: 'INVALID_RESPONSE',
      status: 503,
    });
  });

  it('never leaks Authorization headers or AxiosError.config on network or timeout errors', async () => {
    const secretJwt = 'super-secret-cloud-jwt-token-do-not-leak';
    tokenStorage.setActiveNode('cloud');
    tokenStorage.setTokens(secretJwt, 'cloud_refresh', 'cloud');

    server.use(
      http.get('*/brain/api/v1/brain/insights', () => HttpResponse.error())
    );

    let caughtNetwork: unknown;
    try {
      await listBrainInsights();
    } catch (error) {
      caughtNetwork = error;
    }

    expect(caughtNetwork).toBeInstanceOf(BrainClientError);
    expect((caughtNetwork as BrainClientError).code).toBe('NETWORK_ERROR');
    expect('config' in (caughtNetwork as object)).toBe(false);
    expect(JSON.stringify(caughtNetwork)).not.toContain(secretJwt);

    const timeoutSpy = vi
      .spyOn(brainClient.defaults, 'adapter', 'get')
      .mockReturnValue(async (config) => {
        throw new axios.AxiosError(
          'timeout of 8000ms exceeded',
          'ECONNABORTED',
          config
        );
      });

    let caughtTimeout: unknown;
    try {
      await listBrainInsights();
    } catch (error) {
      caughtTimeout = error;
    }
    timeoutSpy.mockRestore();

    expect(caughtTimeout).toBeInstanceOf(BrainClientError);
    expect((caughtTimeout as BrainClientError).code).toBe('TIMEOUT');
    expect('config' in (caughtTimeout as object)).toBe(false);
    expect(JSON.stringify(caughtTimeout)).not.toContain(secretJwt);
  });
});

describe('brainClient 401 refresh behavior and Cloud session safety', () => {
  it('never refreshes or logs out on non-expiry Brain 401s (token_verification_not_configured / unknown_signing_key)', async () => {
    let refreshCalls = 0;
    const sessionEndHandler = vi.fn();
    registerSessionEndHandler(sessionEndHandler);

    tokenStorage.setActiveNode('cloud');
    tokenStorage.setTokens('valid_cloud_token', 'valid_cloud_refresh', 'cloud');

    server.use(
      http.post('*/api/v1/auth/refresh', () => {
        refreshCalls += 1;
        return HttpResponse.json(authTokenPair);
      }),
      http.get('*/brain/api/v1/brain/insights', () =>
        brainErrorResponse(401, 'UNAUTHORIZED', 'Verification not configured', [
          { issue: 'token_verification_not_configured' },
        ])
      ),
      http.get('*/brain/api/v1/brain/proposals', () =>
        brainErrorResponse(401, 'UNAUTHORIZED', 'Unknown signing key', [
          { issue: 'unknown_signing_key' },
        ])
      )
    );

    await expect(listBrainInsights()).rejects.toMatchObject({
      code: 'UNAUTHORIZED',
      status: 401,
      details: [{ issue: 'token_verification_not_configured' }],
    });

    await expect(listBrainProposals()).rejects.toMatchObject({
      code: 'UNAUTHORIZED',
      status: 401,
      details: [{ issue: 'unknown_signing_key' }],
    });

    expect(refreshCalls).toBe(0);
    expect(sessionEndHandler).not.toHaveBeenCalled();
    expect(tokenStorage.getAccessToken('cloud')).toBe('valid_cloud_token');
  });

  it('shares single-flight refreshCloudAccessToken with concurrent ERP 401 and retries Brain once', async () => {
    let refreshCalls = 0;
    let arrived = 0;
    let releaseBoth: () => void = () => undefined;
    const bothArrived = new Promise<void>((resolve) => {
      releaseBoth = resolve;
    });

    tokenStorage.setActiveNode('cloud');
    tokenStorage.setTokens('stale_cloud_token', 'valid_cloud_refresh', 'cloud');

    server.use(
      http.get('*/api/v1/erp-probe', async ({ request }) => {
        if (
          request.headers.get('Authorization') ===
          `Bearer ${ROTATED_CLOUD_ACCESS_TOKEN}`
        ) {
          return HttpResponse.json({ ok: true });
        }
        arrived += 1;
        if (arrived >= 2) releaseBoth();
        await bothArrived;
        return HttpResponse.json(
          {
            error: {
              code: 'UNAUTHORIZED',
              message: 'Expired',
              details: [],
              trace_id: 'erp-401',
            },
          },
          { status: 401 }
        );
      }),
      http.get('*/brain/api/v1/brain/insights', async ({ request }) => {
        if (
          request.headers.get('Authorization') ===
          `Bearer ${ROTATED_CLOUD_ACCESS_TOKEN}`
        ) {
          return HttpResponse.json({ items: [] });
        }
        arrived += 1;
        if (arrived >= 2) releaseBoth();
        await bothArrived;
        return brainErrorResponse(401, 'UNAUTHORIZED', 'Token expired', [
          { issue: 'token_expired' },
        ]);
      }),
      http.post('*/api/v1/auth/refresh', () => {
        refreshCalls += 1;
        return HttpResponse.json({
          ...authTokenPair,
          access_token: ROTATED_CLOUD_ACCESS_TOKEN,
          refresh_token: ROTATED_CLOUD_REFRESH_TOKEN,
        });
      })
    );

    const [erpResult, brainResult] = await Promise.all([
      apiClient.get<{ ok: boolean }>('/erp-probe'),
      listBrainInsights(),
    ]);

    expect(refreshCalls).toBe(1);
    expect(erpResult.data.ok).toBe(true);
    expect(brainResult.items).toEqual([]);
    expect(tokenStorage.getAccessToken('cloud')).toBe(
      ROTATED_CLOUD_ACCESS_TOKEN
    );
  });

  it('does not log out when Brain still returns 401 after a successful refresh', async () => {
    let refreshCalls = 0;
    const sessionEndHandler = vi.fn();
    registerSessionEndHandler(sessionEndHandler);

    tokenStorage.setActiveNode('cloud');
    tokenStorage.setTokens('stale_cloud_token', 'valid_cloud_refresh', 'cloud');

    server.use(
      http.get('*/brain/api/v1/brain/insights', () =>
        brainErrorResponse(401, 'UNAUTHORIZED', 'Still expired', [
          { issue: 'token_expired' },
        ])
      ),
      http.post('*/api/v1/auth/refresh', () => {
        refreshCalls += 1;
        return HttpResponse.json({
          ...authTokenPair,
          access_token: ROTATED_CLOUD_ACCESS_TOKEN,
          refresh_token: ROTATED_CLOUD_REFRESH_TOKEN,
        });
      })
    );

    await expect(listBrainInsights()).rejects.toMatchObject({
      code: 'UNAUTHORIZED',
      status: 401,
    });

    expect(refreshCalls).toBe(1);
    expect(sessionEndHandler).not.toHaveBeenCalled();
    expect(tokenStorage.getAccessToken('cloud')).toBe(
      ROTATED_CLOUD_ACCESS_TOKEN
    );
  });

  it('calls endExpiredCloudSession once when ERP /auth/refresh definitively rejects with 401', async () => {
    let refreshCalls = 0;
    const sessionEndHandler = vi.fn();
    registerSessionEndHandler(sessionEndHandler);

    tokenStorage.setActiveNode('cloud');
    tokenStorage.setTokens(
      'stale_cloud_token',
      'consumed_cloud_refresh',
      'cloud'
    );

    server.use(
      http.get('*/brain/api/v1/brain/insights', () =>
        brainErrorResponse(401, 'UNAUTHORIZED', 'Token expired', [
          { issue: 'token_expired' },
        ])
      ),
      http.post('*/api/v1/auth/refresh', () => {
        refreshCalls += 1;
        return HttpResponse.json(
          {
            error: {
              code: 'UNAUTHORIZED',
              message: 'Refresh token consumed',
              details: [],
              trace_id: 'trace-refresh-401',
            },
          },
          { status: 401 }
        );
      })
    );

    await expect(listBrainInsights()).rejects.toMatchObject({
      code: 'UNAUTHORIZED',
      status: 401,
    });

    expect(refreshCalls).toBe(1);
    expect(sessionEndHandler).toHaveBeenCalledTimes(1);
    expect(sessionEndHandler).toHaveBeenCalledWith('expired', 'cloud');
    expect(tokenStorage.getAccessToken('cloud')).toBeNull();
  });

  it('re-verifies activeNode === cloud after refresh await and cancels without retry if switched to BranchLocal', async () => {
    let brainAttempts = 0;
    const sessionEndHandler = vi.fn();
    registerSessionEndHandler(sessionEndHandler);

    tokenStorage.setActiveNode('cloud');
    tokenStorage.setTokens('stale_cloud_token', 'valid_cloud_refresh', 'cloud');

    server.use(
      http.get('*/brain/api/v1/brain/insights', () => {
        brainAttempts += 1;
        return brainErrorResponse(401, 'UNAUTHORIZED', 'Token expired', [
          { issue: 'token_expired' },
        ]);
      }),
      http.post('*/api/v1/auth/refresh', () => {
        tokenStorage.setActiveNode('branchLocal');
        return HttpResponse.json({
          ...authTokenPair,
          access_token: ROTATED_CLOUD_ACCESS_TOKEN,
          refresh_token: ROTATED_CLOUD_REFRESH_TOKEN,
        });
      })
    );

    await expect(listBrainInsights()).rejects.toSatisfy((err: unknown) =>
      axios.isCancel(err)
    );
    expect(brainAttempts).toBe(1);
    expect(sessionEndHandler).not.toHaveBeenCalled();
  });
});

describe('brainApi endpoints and status guards', () => {
  it('calls all 9 live Brain endpoints cleanly without Idempotency-Key or proposals branch_id', async () => {
    tokenStorage.setActiveNode('cloud');
    tokenStorage.setTokens('cloud_access_token', 'cloud_refresh', 'cloud');

    const observedIdempotencyHeaders: Array<string | null> = [];
    let proposalsSearch = '';

    server.events.on('request:start', ({ request }) => {
      if (request.url.includes('/brain/api/v1/brain/')) {
        observedIdempotencyHeaders.push(
          request.headers.get(IDEMPOTENCY_KEY_HEADER)
        );
        if (request.url.includes('/brain/api/v1/brain/proposals?')) {
          proposalsSearch = new URL(request.url).search;
        }
      }
    });

    const health = await getBrainHealth();
    expect(health.status).toBe('ok');

    const forecast = await getLatestForecast(
      MOCK_PRODUCT_IDS.AUGMENTIN_1G,
      MOCK_BRANCH_IDS.DOWNTOWN
    );
    expect(forecast.points).toHaveLength(7);

    const insights = await listBrainInsights({
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
    });
    expect(insights.items.length).toBeGreaterThan(0);

    const recs = await listBrainRecommendations({
      status: 'active',
      product_id: MOCK_PRODUCT_IDS.PANADOL_EXTRA,
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
    });
    expect(recs.items).toHaveLength(1);

    const existingProposal = await createProposalFromRecommendation(
      MOCK_BRAIN_IDS.REC_PANADOL_DT
    );
    expect(existingProposal.id).toBe(MOCK_BRAIN_IDS.PROPOSAL_PANADOL_DT);

    const proposals = await listBrainProposals({
      status: 'pending',
      limit: 20,
    });
    expect(proposals.items).toHaveLength(1);
    expect(proposalsSearch).not.toContain('branch_id');

    const detail = await getBrainProposal(MOCK_BRAIN_IDS.PROPOSAL_PANADOL_DT);
    expect(detail.id).toBe(MOCK_BRAIN_IDS.PROPOSAL_PANADOL_DT);

    const rejectResult = await decideBrainProposal(
      MOCK_BRAIN_IDS.PROPOSAL_PANADOL_DT,
      {
        decision: 'rejected',
        seen_arguments_sha256: MOCK_BRAIN_PROPOSAL_HASHES.PANADOL_DT,
        reason_code: 'stock_arriving',
      }
    );
    expect(rejectResult).toBeNull();

    const approveResult = await decideBrainProposal(
      MOCK_BRAIN_IDS.PROPOSAL_AUGMENTIN_DT_FAILED,
      {
        decision: 'approved',
        seen_arguments_sha256: MOCK_BRAIN_PROPOSAL_HASHES.AUGMENTIN_DT,
      }
    );
    expect(approveResult?.outcome).toBe('succeeded');

    const jobs = await listBrainJobs();
    expect(jobs.items.length).toBeGreaterThan(0);
    expect(observedIdempotencyHeaders.every((h) => h === null)).toBe(true);
  });

  it('accepts valid 503 health JSON and rejects mismatched decision status codes', async () => {
    tokenStorage.setActiveNode('cloud');
    tokenStorage.setTokens('cloud_access_token', 'cloud_refresh', 'cloud');

    server.use(
      http.get('*/brain/api/v1/brain/health', () =>
        HttpResponse.json(
          {
            status: 'down',
            version: '0.1.0',
            contract_version: '1.4',
            checks: { database: 'down', canonical: 'unknown', llm: 'disabled' },
          },
          { status: 503 }
        )
      )
    );

    const downHealth = await getBrainHealth();
    expect(downHealth.status).toBe('down');

    server.use(
      http.post('*/brain/api/v1/brain/proposals/:id/decision', () =>
        HttpResponse.json({ unexpected: true }, { status: 200 })
      )
    );

    await expect(
      decideBrainProposal(MOCK_BRAIN_IDS.PROPOSAL_PANADOL_DT, {
        decision: 'rejected',
        seen_arguments_sha256: MOCK_BRAIN_PROPOSAL_HASHES.PANADOL_DT,
      })
    ).rejects.toMatchObject({
      code: 'INVALID_RESPONSE',
      status: 200,
    });

    server.use(
      http.post(
        '*/brain/api/v1/brain/proposals/:id/decision',
        () => new HttpResponse(null, { status: 204 })
      )
    );

    await expect(
      decideBrainProposal(MOCK_BRAIN_IDS.PROPOSAL_PANADOL_DT, {
        decision: 'approved',
        seen_arguments_sha256: MOCK_BRAIN_PROPOSAL_HASHES.PANADOL_DT,
      })
    ).rejects.toMatchObject({
      code: 'INVALID_RESPONSE',
      status: 204,
    });
  });
});

describe('brainErrorFormatting, brainCache, authStore purge, and RBAC helpers', () => {
  it('hides supportRef on 4xx, includes short supportRef on 5xx, and sanitizes raw UUIDs', () => {
    const err403 = new BrainClientError(
      {
        code: 'FORBIDDEN',
        message:
          'Denied for branch 11111111-2222-4111-8111-000000000001 in org.',
        details: [],
        trace_id: '00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01',
      },
      403
    );

    expect(getBrainSupportRef(err403)).toBeUndefined();
    const formatted403 = formatBrainError(err403);
    expect(formatted403.supportRef).toBeUndefined();
    expect(formatted403.message).not.toContain(
      '11111111-2222-4111-8111-000000000001'
    );

    const err503 = new BrainClientError(
      {
        code: 'DEPENDENCY_UNAVAILABLE',
        message: 'DB commit failed',
        details: [],
        trace_id: '00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01',
      },
      503
    );

    expect(getBrainSupportRef(err503)).toBe('4bf92f35');
    const approve503 = formatBrainError(err503, { context: 'approve' });
    expect(approve503.supportRef).toBe('4bf92f35');
    expect(approve503.message).toMatch(/Reorder Levels/i);

    const config401 = new BrainClientError(
      {
        code: 'UNAUTHORIZED',
        message: 'not configured',
        details: [{ issue: 'token_verification_not_configured' }],
        trace_id: 'trace-401',
      },
      401
    );
    expect(formatBrainError(config401)).toMatchObject({
      title: 'AI service not configured',
      supportRef: undefined,
      isRetryable: false,
    });

    for (const code of [
      'TIMEOUT',
      'DEPENDENCY_UNAVAILABLE',
      'UNREADABLE_RESPONSE',
      'ATTEMPT_ABANDONED',
      'UNAUTHORIZED',
      'FORBIDDEN_BRANCH',
      'VALIDATION_ERROR',
      'HTTP_5xx',
    ]) {
      expect(formatBrainActionErrorCode(code).length).toBeGreaterThan(15);
    }

    expect(
      formatBrainActionResultMessage({
        proposal_id: MOCK_BRAIN_IDS.PROPOSAL_PANADOL_DT,
        attempt_no: 1,
        outcome: 'succeeded',
        purchase_order_id: null,
        error_code: null,
        completed_at: '2026-12-28T12:00:00Z',
      })
    ).toMatch(/updated in ERP/i);
  });

  it('normalizes brainKeys and invalidates Brain + ERP queries after proposal decision', async () => {
    expect(
      brainKeys.insightList({ branch_id: '  ', severity: undefined })
    ).toEqual(brainKeys.insightList({}));

    const qc = new QueryClient();
    const invalidateSpy = vi.spyOn(qc, 'invalidateQueries');

    await invalidateAfterProposalDecision(qc, {
      branchId: `  ${MOCK_BRANCH_IDS.DOWNTOWN}  `,
      productId: `  ${MOCK_PRODUCT_IDS.PANADOL_EXTRA}  `,
      outcome: 'succeeded',
    });

    const invalidatedKeys = invalidateSpy.mock.calls.map(
      (call) => call[0]?.queryKey
    );
    expect(invalidatedKeys).toContainEqual(brainKeys.proposals());
    expect(invalidatedKeys).toContainEqual(brainKeys.insights());
    expect(invalidatedKeys).toContainEqual(brainKeys.recommendations());
    expect(invalidatedKeys).toContainEqual([
      ...PRODUCTS_REORDER_RULES_KEY,
      MOCK_BRANCH_IDS.DOWNTOWN,
      MOCK_PRODUCT_IDS.PANADOL_EXTRA,
    ]);
    expect(invalidatedKeys).toContainEqual(INVENTORY_BALANCES_KEY);
    expect(invalidatedKeys).toContainEqual(INVENTORY_SUMMARY_KEY);
    expect(invalidatedKeys).toContainEqual(DASHBOARD_OVERVIEW_QUERY_KEY);

    invalidateSpy.mockClear();
    await invalidateAfterProposalDecision(qc, {
      branchId: MOCK_BRANCH_IDS.DOWNTOWN,
      productId: MOCK_PRODUCT_IDS.PANADOL_EXTRA,
      outcome: 'failed',
    });
    const failedKeys = invalidateSpy.mock.calls.map(
      (call) => call[0]?.queryKey
    );
    expect(failedKeys).toContainEqual(brainKeys.proposals());
    expect(failedKeys).not.toContainEqual(INVENTORY_BALANCES_KEY);
  });

  it('purges BRAIN_CACHE_ROOT in authStore.syncCurrentUser when role, branch_scope, branch_ids, or org changes', () => {
    const initialUser = buildUser({
      role: 'Pharmacist',
      branch_scope: 'ASSIGNED',
      branch_ids: [MOCK_BRANCH_IDS.DOWNTOWN, MOCK_BRANCH_IDS.ALEXANDRIA],
    });
    useAuthStore.setState({
      activeNode: 'cloud',
      currentUser: initialUser,
      activeBranchId: MOCK_BRANCH_IDS.DOWNTOWN,
      isAuthenticated: true,
      isInitializing: false,
      isSwitchingNode: false,
    });

    queryClient.setQueryData(brainKeys.insightList(), { items: [] });
    expect(queryClient.getQueryData(brainKeys.insightList())).toBeDefined();

    // Identical access context keeps Brain cache intact
    useAuthStore.getState().syncCurrentUser({
      ...initialUser,
      branch_ids: [MOCK_BRANCH_IDS.ALEXANDRIA, MOCK_BRANCH_IDS.DOWNTOWN],
    });
    expect(queryClient.getQueryData(brainKeys.insightList())).toBeDefined();

    // Removing a branch immediately purges BRAIN_CACHE_ROOT
    useAuthStore.getState().syncCurrentUser({
      ...initialUser,
      branch_ids: [MOCK_BRANCH_IDS.DOWNTOWN],
    });
    expect(queryClient.getQueryData(brainKeys.insightList())).toBeUndefined();
    expect(
      queryClient.getQueriesData({ queryKey: BRAIN_CACHE_ROOT })
    ).toHaveLength(0);
  });

  it('enforces Cloud-only RBAC helpers in permissions.ts', () => {
    const cloudAdmin = buildUser({ role: 'Admin', runtime_mode: 'Cloud' });
    const cloudPharmacist = buildUser({
      role: 'Pharmacist',
      runtime_mode: 'Cloud',
      scopes: [...ROLE_PERMISSIONS.Pharmacist],
    });
    const cloudPharmacistReadOnly = buildUser({
      role: 'Pharmacist',
      runtime_mode: 'Cloud',
      scopes: ['inventory:read', 'sales:read'],
    });
    const cloudCashier = buildUser({
      role: 'Cashier',
      runtime_mode: 'Cloud',
      scopes: [...ROLE_PERMISSIONS.Cashier],
    });
    const localAdmin = buildUser({
      role: 'Admin',
      runtime_mode: 'BranchLocal',
    });

    expect(canReadBrainInsights('Cloud', cloudAdmin)).toBe(true);
    expect(canApproveBrainProposals('Cloud', cloudAdmin)).toBe(true);
    expect(canReadBrainJobs('Cloud', cloudAdmin)).toBe(true);

    expect(canReadBrainInsights('Cloud', cloudPharmacist)).toBe(true);
    expect(canApproveBrainProposals('Cloud', cloudPharmacist)).toBe(true);
    expect(canReadBrainJobs('Cloud', cloudPharmacist)).toBe(false);

    expect(canReadBrainInsights('Cloud', cloudPharmacistReadOnly)).toBe(true);
    expect(canApproveBrainProposals('Cloud', cloudPharmacistReadOnly)).toBe(
      false
    );

    expect(canReadBrainInsights('Cloud', cloudCashier)).toBe(false);
    expect(canApproveBrainProposals('Cloud', cloudCashier)).toBe(false);
    expect(canReadBrainJobs('Cloud', cloudCashier)).toBe(false);

    expect(canReadBrainInsights('BranchLocal', cloudAdmin)).toBe(false);
    expect(canReadBrainInsights('Cloud', localAdmin)).toBe(false);
    expect(canApproveBrainProposals('BranchLocal', localAdmin)).toBe(false);
    expect(canReadBrainJobs('BranchLocal', localAdmin)).toBe(false);
    expect(canReadBrainInsights('Cloud', null)).toBe(false);
  });
});

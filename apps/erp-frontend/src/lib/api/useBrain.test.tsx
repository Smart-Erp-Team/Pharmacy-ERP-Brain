/** @vitest-environment jsdom */
import type { PropsWithChildren } from 'react';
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
import {
  brainHandlers,
  MOCK_BRAIN_IDS,
  MOCK_BRAIN_PROPOSAL_HASHES,
  resetMockBrainState,
} from '../../mocks/brainHandlers';
import { MOCK_BRANCH_IDS } from '../../mocks/branchHandlers';
import {
  MOCK_PRODUCT_IDS,
  productHandlers,
  resetMockCatalog,
} from '../../mocks/productHandlers';
import { ADMIN_MOCK_USER } from '../../mocks/salesSeed';
import { useAuthStore } from '../../stores/authStore';
import type { CurrentUser } from '../../types/api';
import { tokenStorage } from '../auth/tokenStorage';
import { brainKeys, PRODUCTS_REORDER_RULES_KEY } from '../brainCache';
import { DASHBOARD_OVERVIEW_QUERY_KEY } from '../dashboardCache';
import {
  INVENTORY_BALANCES_KEY,
  INVENTORY_SUMMARY_KEY,
} from '../inventoryCache';
import * as brainApi from './brainApi';
import { syncApiClientBaseUrl } from './client';
import {
  useProductLookupQuery,
  useProductsPageLookupQuery,
  useReorderRuleLookupQuery,
} from './catalogLookup';
import {
  findCachedProposalForRecommendation,
  useBrainAccess,
  useBrainForecastQuery,
  useBrainHealthQuery,
  useBrainInsightsQuery,
  useBrainJobsQuery,
  useBrainProposalQuery,
  useBrainProposalsQuery,
  useBrainRecommendationsQuery,
  useDecideProposalMutation,
} from './useBrain';

const server = setupServer(...brainHandlers, ...productHandlers);

function createTestQueryClient(): QueryClient {
  return new QueryClient({
    defaultOptions: {
      queries: { retry: false, gcTime: Infinity },
      mutations: { retry: false },
    },
  });
}

function createWrapper(queryClient: QueryClient) {
  return function Wrapper({ children }: PropsWithChildren) {
    return (
      <QueryClientProvider client={queryClient}>{children}</QueryClientProvider>
    );
  };
}

function buildUser(overrides: Partial<CurrentUser> = {}): CurrentUser {
  return {
    ...ADMIN_MOCK_USER,
    runtime_mode: 'Cloud',
    ...overrides,
  };
}

function seedCloudSession(
  userOverrides: Partial<CurrentUser> = {},
  storeOverrides: Partial<{
    activeNode: 'cloud' | 'branchLocal';
    isAuthenticated: boolean;
    isSwitchingNode: boolean;
  }> = {}
) {
  const activeNode = storeOverrides.activeNode ?? 'cloud';
  tokenStorage.setActiveNode(activeNode);
  tokenStorage.setTokens('cloud_access_token', 'cloud_refresh_token', 'cloud');
  syncApiClientBaseUrl(activeNode);

  useAuthStore.setState({
    activeNode,
    currentUser:
      storeOverrides.isAuthenticated === false
        ? null
        : buildUser(userOverrides),
    organizationCode: 'MEDCARE',
    activeBranchId: MOCK_BRANCH_IDS.DOWNTOWN,
    isAuthenticated: storeOverrides.isAuthenticated ?? true,
    isInitializing: false,
    isSwitchingNode: storeOverrides.isSwitchingNode ?? false,
    initError: null,
  });
}

function setNavigatorOnline(online: boolean): void {
  Object.defineProperty(window.navigator, 'onLine', {
    configurable: true,
    value: online,
  });
  window.dispatchEvent(new Event(online ? 'online' : 'offline'));
}

beforeAll(() => server.listen({ onUnhandledRequest: 'error' }));
afterAll(() => server.close());

beforeEach(() => {
  server.resetHandlers();
  resetMockBrainState();
  resetMockCatalog();
  window.sessionStorage.clear();
  window.localStorage.clear();
  tokenStorage.clearAllNodes();
  setNavigatorOnline(true);
  seedCloudSession();
});

afterEach(() => {
  cleanup();
  setNavigatorOnline(true);
  tokenStorage.clearAllNodes();
  tokenStorage.resetActiveNode();
  syncApiClientBaseUrl('cloud');
  vi.restoreAllMocks();
});

describe('useBrain hooks — quadruple-lock gating & behavior', () => {
  it('fires zero Brain HTTP calls on BranchLocal, isSwitchingNode, offline, unauthenticated, or Cashier', async () => {
    let requestCount = 0;
    server.use(
      http.get('*/brain/api/v1/brain/*', () => {
        requestCount += 1;
        return HttpResponse.json({ items: [] });
      })
    );

    const scenarios: Array<{
      name: string;
      setup: () => void;
    }> = [
      {
        name: 'BranchLocal runtime',
        setup: () =>
          seedCloudSession(
            { runtime_mode: 'BranchLocal' },
            { activeNode: 'branchLocal' }
          ),
      },
      {
        name: 'activeNode branchLocal with Cloud user',
        setup: () => seedCloudSession({}, { activeNode: 'branchLocal' }),
      },
      {
        name: 'isSwitchingNode true',
        setup: () => seedCloudSession({}, { isSwitchingNode: true }),
      },
      {
        name: 'offline browser',
        setup: () => {
          seedCloudSession();
          setNavigatorOnline(false);
        },
      },
      {
        name: 'Cashier on Cloud',
        setup: () =>
          seedCloudSession({
            role: 'Cashier',
            branch_scope: 'ASSIGNED',
            branch_ids: [MOCK_BRANCH_IDS.DOWNTOWN],
            scopes: ['inventory:read', 'sales:read', 'sales:write'],
          }),
      },
      {
        name: 'unauthenticated',
        setup: () => seedCloudSession({}, { isAuthenticated: false }),
      },
    ];

    for (const scenario of scenarios) {
      setNavigatorOnline(true);
      scenario.setup();
      const queryClient = createTestQueryClient();
      const { result, unmount } = renderHook(
        () => ({
          access: useBrainAccess(),
          insights: useBrainInsightsQuery(),
          recs: useBrainRecommendationsQuery(),
          forecast: useBrainForecastQuery(
            MOCK_PRODUCT_IDS.PANADOL_EXTRA,
            MOCK_BRANCH_IDS.DOWNTOWN
          ),
          proposals: useBrainProposalsQuery(),
          proposal: useBrainProposalQuery(MOCK_BRAIN_IDS.PROPOSAL_PANADOL_DT),
          health: useBrainHealthQuery(),
          jobs: useBrainJobsQuery(),
        }),
        { wrapper: createWrapper(queryClient) }
      );

      expect(result.current.access.canReadInsights, scenario.name).toBe(false);
      expect(result.current.access.canApproveProposals, scenario.name).toBe(
        false
      );
      expect(result.current.access.canReadJobs, scenario.name).toBe(false);
      expect(result.current.insights.fetchStatus, scenario.name).toBe('idle');
      expect(result.current.recs.fetchStatus, scenario.name).toBe('idle');
      expect(result.current.forecast.fetchStatus, scenario.name).toBe('idle');
      expect(result.current.proposals.fetchStatus, scenario.name).toBe('idle');
      expect(result.current.proposal.fetchStatus, scenario.name).toBe('idle');
      expect(result.current.health.fetchStatus, scenario.name).toBe('idle');
      expect(result.current.jobs.fetchStatus, scenario.name).toBe('idle');
      unmount();
    }

    expect(requestCount).toBe(0);
  });

  it('strictly gates useBrainHealthQuery and useBrainJobsQuery to Admin and honors enabled=false', async () => {
    let adminRequests = 0;
    server.use(
      http.get('*/brain/api/v1/brain/health', () => {
        adminRequests += 1;
        return HttpResponse.json({
          status: 'ok',
          version: '0.1.0',
          contract_version: '1.4',
          checks: { database: 'ok', canonical: 'unknown', llm: 'disabled' },
        });
      }),
      http.get('*/brain/api/v1/brain/admin/jobs', () => {
        adminRequests += 1;
        return HttpResponse.json({ items: [] });
      })
    );

    // Pharmacist: allowed insights, forbidden health/jobs
    seedCloudSession({
      role: 'Pharmacist',
      branch_scope: 'ASSIGNED',
      branch_ids: [MOCK_BRANCH_IDS.DOWNTOWN],
      scopes: [
        'inventory:read',
        'inventory:write',
        'sales:read',
        'sales:write',
      ],
    });
    const pharmacistClient = createTestQueryClient();
    const pharmacistHook = renderHook(
      () => ({
        access: useBrainAccess(),
        health: useBrainHealthQuery(),
        jobs: useBrainJobsQuery(),
      }),
      { wrapper: createWrapper(pharmacistClient) }
    );
    expect(pharmacistHook.result.current.access.canReadInsights).toBe(true);
    expect(pharmacistHook.result.current.access.canReadJobs).toBe(false);
    expect(adminRequests).toBe(0);
    pharmacistHook.unmount();

    // Admin with enabled: false -> still 0 requests until enabled flips true
    seedCloudSession({ role: 'Admin' });
    const adminClient = createTestQueryClient();
    const adminHook = renderHook(
      ({ expanded }: { expanded: boolean }) => ({
        health: useBrainHealthQuery({ enabled: expanded }),
        jobs: useBrainJobsQuery({ enabled: expanded }),
      }),
      {
        initialProps: { expanded: false },
        wrapper: createWrapper(adminClient),
      }
    );

    expect(adminRequests).toBe(0);

    adminHook.rerender({ expanded: true });
    await waitFor(() => {
      expect(adminHook.result.current.health.isSuccess).toBe(true);
      expect(adminHook.result.current.jobs.isSuccess).toBe(true);
    });
    expect(adminRequests).toBe(2);
  });

  it('forwards AbortSignal on query cancellation and does not retry on 503', async () => {
    let insightsAttempts = 0;
    server.use(
      http.get('*/brain/api/v1/brain/insights', () => {
        insightsAttempts += 1;
        return HttpResponse.json(
          {
            error: {
              code: 'DEPENDENCY_UNAVAILABLE',
              message: 'Brain unavailable',
              details: [],
              trace_id: 'trace-503-retry-check',
            },
          },
          { status: 503 }
        );
      })
    );

    const queryClient = createTestQueryClient();
    const { result } = renderHook(() => useBrainInsightsQuery(), {
      wrapper: createWrapper(queryClient),
    });

    await waitFor(() => expect(result.current.isError).toBe(true));
    expect(insightsAttempts).toBe(1);

    let capturedSignal: AbortSignal | undefined;
    vi.spyOn(brainApi, 'listBrainRecommendations').mockImplementation(
      (_params, signal) => {
        capturedSignal = signal;
        return new Promise((_resolve, reject) => {
          signal?.addEventListener('abort', () => {
            reject(new DOMException('Aborted', 'AbortError'));
          });
        });
      }
    );

    const cancelClient = createTestQueryClient();
    const cancelHook = renderHook(() => useBrainRecommendationsQuery(), {
      wrapper: createWrapper(cancelClient),
    });

    await waitFor(() =>
      expect(cancelHook.result.current.fetchStatus).toBe('fetching')
    );
    expect(capturedSignal).toBeInstanceOf(AbortSignal);
    expect(capturedSignal?.aborted).toBe(false);

    await cancelClient.cancelQueries({
      queryKey: brainKeys.recommendations(),
    });
    expect(capturedSignal?.aborted).toBe(true);
  });

  it('blocks useBrainForecastQuery for unassigned branches on ASSIGNED Pharmacist', () => {
    let forecastRequests = 0;
    server.use(
      http.get('*/brain/api/v1/brain/forecasts/*', () => {
        forecastRequests += 1;
        return HttpResponse.json({});
      })
    );

    seedCloudSession({
      role: 'Pharmacist',
      branch_scope: 'ASSIGNED',
      branch_ids: [MOCK_BRANCH_IDS.DOWNTOWN],
    });

    const queryClient = createTestQueryClient();
    const { result } = renderHook(
      () =>
        useBrainForecastQuery(
          MOCK_PRODUCT_IDS.AUGMENTIN_1G,
          MOCK_BRANCH_IDS.ALEXANDRIA
        ),
      { wrapper: createWrapper(queryClient) }
    );

    expect(result.current.fetchStatus).toBe('idle');
    expect(forecastRequests).toBe(0);
  });

  it('invalidates Brain and ERP caches on succeeded approval and on approve 503 error', async () => {
    const queryClient = createTestQueryClient();
    const invalidateSpy = vi.spyOn(queryClient, 'invalidateQueries');

    const { result } = renderHook(() => useDecideProposalMutation(), {
      wrapper: createWrapper(queryClient),
    });

    await act(async () => {
      await result.current.mutateAsync({
        proposalId: MOCK_BRAIN_IDS.PROPOSAL_PANADOL_DT,
        branchId: MOCK_BRANCH_IDS.DOWNTOWN,
        productId: MOCK_PRODUCT_IDS.PANADOL_EXTRA,
        payload: {
          decision: 'approved',
          seen_arguments_sha256: MOCK_BRAIN_PROPOSAL_HASHES.PANADOL_DT,
        },
      });
    });

    expect(invalidateSpy).toHaveBeenCalledWith({
      queryKey: brainKeys.proposals(),
    });
    expect(invalidateSpy).toHaveBeenCalledWith({
      queryKey: [
        ...PRODUCTS_REORDER_RULES_KEY,
        MOCK_BRANCH_IDS.DOWNTOWN,
        MOCK_PRODUCT_IDS.PANADOL_EXTRA,
      ],
    });
    expect(invalidateSpy).toHaveBeenCalledWith({
      queryKey: INVENTORY_BALANCES_KEY,
    });
    expect(invalidateSpy).toHaveBeenCalledWith({
      queryKey: INVENTORY_SUMMARY_KEY,
    });
    expect(invalidateSpy).toHaveBeenCalledWith({
      queryKey: DASHBOARD_OVERVIEW_QUERY_KEY,
    });

    invalidateSpy.mockClear();
    server.use(
      http.post('*/brain/api/v1/brain/proposals/:id/decision', () =>
        HttpResponse.json(
          {
            error: {
              code: 'DEPENDENCY_UNAVAILABLE',
              message: 'DB commit failed after ERP write',
              details: [],
              trace_id: 'trace-503-approve',
            },
          },
          { status: 503 }
        )
      )
    );

    await act(async () => {
      await expect(
        result.current.mutateAsync({
          proposalId: MOCK_BRAIN_IDS.PROPOSAL_PANADOL_DT,
          branchId: MOCK_BRANCH_IDS.DOWNTOWN,
          productId: MOCK_PRODUCT_IDS.PANADOL_EXTRA,
          payload: {
            decision: 'approved',
            seen_arguments_sha256: MOCK_BRAIN_PROPOSAL_HASHES.PANADOL_DT,
          },
        })
      ).rejects.toThrow();
    });

    expect(invalidateSpy).toHaveBeenCalledWith({
      queryKey: brainKeys.proposals(),
    });
    expect(invalidateSpy).toHaveBeenCalledWith({
      queryKey: PRODUCTS_REORDER_RULES_KEY,
    });
  });

  it('finds cached reusable proposals by recommendation_id and shares ERP product cache keys', async () => {
    const queryClient = createTestQueryClient();
    const { result } = renderHook(
      () => ({
        proposals: useBrainProposalsQuery({ status: 'failed', limit: 50 }),
        product: useProductLookupQuery(MOCK_PRODUCT_IDS.PANADOL_EXTRA),
        page: useProductsPageLookupQuery({ page: 1, page_size: 10 }),
        rule: useReorderRuleLookupQuery(
          MOCK_BRANCH_IDS.DOWNTOWN,
          MOCK_PRODUCT_IDS.PANADOL_EXTRA
        ),
      }),
      { wrapper: createWrapper(queryClient) }
    );

    await waitFor(() => {
      expect(result.current.proposals.isSuccess).toBe(true);
      expect(result.current.product.isSuccess).toBe(true);
      expect(result.current.page.isSuccess).toBe(true);
      expect(result.current.rule.isSuccess).toBe(true);
    });

    const cached = findCachedProposalForRecommendation(
      queryClient,
      MOCK_BRAIN_IDS.REC_AUGMENTIN_DT
    );
    expect(cached?.id).toBe(MOCK_BRAIN_IDS.PROPOSAL_AUGMENTIN_DT_FAILED);

    expect(
      queryClient.getQueryData([
        'products',
        'detail',
        MOCK_PRODUCT_IDS.PANADOL_EXTRA,
      ])
    ).toBeDefined();
    expect(
      queryClient.getQueryData([
        'products',
        'reorder-rule',
        MOCK_BRANCH_IDS.DOWNTOWN,
        MOCK_PRODUCT_IDS.PANADOL_EXTRA,
      ])
    ).toBeDefined();
  });
});

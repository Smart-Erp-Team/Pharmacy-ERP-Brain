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
import { ApiClientError, syncApiClientBaseUrl } from '../../../lib/api/client';
import { useSyncLocalNodeMutation } from '../../../lib/api/useLocalNode';
import { tokenStorage } from '../../../lib/auth/tokenStorage';
import {
  DASHBOARD_OVERVIEW_QUERY_KEY,
  invalidateDashboardOverviewQueries,
} from '../../../lib/dashboardCache';
import { useAuthStore } from '../../../stores/authStore';
import type { NormalizedDashboardOverview } from '../../../types/api';
import { dashboardKeys } from './dashboardKeys';
import { useDashboardOverviewQuery } from './useDashboardOverview';

const server = setupServer();

const BRANCH_DT_ID = '11111111-2222-4111-8111-000000000001';

const SAMPLE_OVERVIEW: NormalizedDashboardOverview = {
  runtime_mode: 'Cloud',
  branch_id: null,
  currency_code: 'EGP',
  as_of_business_date: '2026-12-08',
  today_sales_count: 23,
  today_gross_sales: 6925.5,
  today_refunded: 260.5,
  today_net_sales: 6665.0,
  month_sales_count: 510,
  month_gross_sales: 153130.75,
  month_refunded: 3730.25,
  month_net_sales: 149400.5,
  open_draft_orders_count: 3,
  pending_refund_returns_count: 3,
  active_products_count: 91,
  low_stock_count: 8,
  out_of_stock_count: 3,
  near_expiry_batches_count: 6,
  expired_batches_count: 2,
  pending_sync_outbox_count: 0,
  pending_sync_reconciliations_count: 0,
};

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

beforeAll(() => server.listen({ onUnhandledRequest: 'error' }));
afterAll(() => server.close());

beforeEach(() => {
  server.resetHandlers();
  window.sessionStorage.clear();
  window.localStorage.clear();
  tokenStorage.clearAllNodes();
  tokenStorage.setActiveNode('cloud');
  syncApiClientBaseUrl('cloud');
  useAuthStore.setState({
    activeNode: 'cloud',
    currentUser: null,
    organizationCode: null,
    activeBranchId: null,
    isAuthenticated: false,
    isInitializing: false,
    initError: null,
  });
});

afterEach(() => {
  cleanup();
  tokenStorage.clearAllNodes();
  tokenStorage.resetActiveNode();
  syncApiClientBaseUrl('cloud');
  vi.restoreAllMocks();
});

describe('dashboardKeys', () => {
  it('anchors on DASHBOARD_OVERVIEW_QUERY_KEY and normalizes branch ids', () => {
    expect(dashboardKeys.all).toBe(DASHBOARD_OVERVIEW_QUERY_KEY);
    expect(dashboardKeys.overview()).toEqual(['dashboard', 'overview', 'all']);
    expect(dashboardKeys.overview(null)).toEqual([
      'dashboard',
      'overview',
      'all',
    ]);
    expect(dashboardKeys.overview('   ')).toEqual([
      'dashboard',
      'overview',
      'all',
    ]);
    expect(dashboardKeys.overview(`  ${BRANCH_DT_ID}  `)).toEqual([
      'dashboard',
      'overview',
      BRANCH_DT_ID,
    ]);
  });
});

describe('useDashboardOverviewQuery', () => {
  it('fetches dashboard overview without branch_id when omitted, null, or blank', async () => {
    const observedBranchParams: Array<string | null> = [];

    server.use(
      http.get('*/api/v1/dashboard/overview', ({ request }) => {
        const url = new URL(request.url);
        observedBranchParams.push(url.searchParams.get('branch_id'));
        return HttpResponse.json(SAMPLE_OVERVIEW);
      })
    );

    const queryClient = createTestQueryClient();
    const { result } = renderHook(() => useDashboardOverviewQuery('   '), {
      wrapper: createWrapper(queryClient),
    });

    await waitFor(() => expect(result.current.isSuccess).toBe(true));

    expect(result.current.data).toEqual(SAMPLE_OVERVIEW);
    expect(observedBranchParams).toEqual([null]);
    expect(queryClient.getQueryData(dashboardKeys.overview())).toEqual(
      SAMPLE_OVERVIEW
    );
  });

  it('sends trimmed branch_id query param and caches under branch-specific key', async () => {
    const observedBranchParams: Array<string | null> = [];
    const branchOverview: NormalizedDashboardOverview = {
      ...SAMPLE_OVERVIEW,
      branch_id: BRANCH_DT_ID,
      today_sales_count: 14,
    };

    server.use(
      http.get('*/api/v1/dashboard/overview', ({ request }) => {
        const url = new URL(request.url);
        observedBranchParams.push(url.searchParams.get('branch_id'));
        return HttpResponse.json(branchOverview);
      })
    );

    const queryClient = createTestQueryClient();
    const { result } = renderHook(
      () => useDashboardOverviewQuery(` ${BRANCH_DT_ID} `),
      { wrapper: createWrapper(queryClient) }
    );

    await waitFor(() => expect(result.current.isSuccess).toBe(true));

    expect(observedBranchParams).toEqual([BRANCH_DT_ID]);
    expect(result.current.data).toEqual(branchOverview);
    expect(
      queryClient.getQueryData(dashboardKeys.overview(BRANCH_DT_ID))
    ).toEqual(branchOverview);
  });

  it('keeps another branch’s overview out of the requested branch cache', async () => {
    server.use(
      http.get('*/api/v1/dashboard/overview', () =>
        HttpResponse.json({
          ...SAMPLE_OVERVIEW,
          branch_id: '11111111-2222-4111-8111-000000000002',
        })
      )
    );
    const queryClient = createTestQueryClient();
    const { result } = renderHook(
      () => useDashboardOverviewQuery(BRANCH_DT_ID),
      { wrapper: createWrapper(queryClient) }
    );
    await waitFor(() => expect(result.current.isError).toBe(true));
    expect(result.current.error).toBeInstanceOf(ApiClientError);
    expect(
      queryClient.getQueryData(dashboardKeys.overview(BRANCH_DT_ID))
    ).toBeUndefined();
  });

  it('does not fetch when options.enabled is false', async () => {
    const requestSpy = vi.fn();

    server.use(
      http.get('*/api/v1/dashboard/overview', () => {
        requestSpy();
        return HttpResponse.json(SAMPLE_OVERVIEW);
      })
    );

    const queryClient = createTestQueryClient();
    const { result } = renderHook(
      () => useDashboardOverviewQuery(BRANCH_DT_ID, { enabled: false }),
      { wrapper: createWrapper(queryClient) }
    );

    expect(result.current.fetchStatus).toBe('idle');
    expect(requestSpy).not.toHaveBeenCalled();
  });

  it('normalizes contract validation failures into INVALID_RESPONSE ApiClientError', async () => {
    server.use(
      http.get('*/api/v1/dashboard/overview', () =>
        HttpResponse.json({
          ...SAMPLE_OVERVIEW,
          today_gross_sales: '6925.50',
        })
      )
    );

    const queryClient = createTestQueryClient();
    const { result } = renderHook(() => useDashboardOverviewQuery(), {
      wrapper: createWrapper(queryClient),
    });

    await waitFor(() => expect(result.current.isError).toBe(true));

    expect(result.current.error).toBeInstanceOf(ApiClientError);
    if (result.current.error instanceof ApiClientError) {
      expect(result.current.error.code).toBe('INVALID_RESPONSE');
    }
  });

  it('refetches when invalidateDashboardOverviewQueries is called', async () => {
    let callCount = 0;

    server.use(
      http.get('*/api/v1/dashboard/overview', () => {
        callCount += 1;
        return HttpResponse.json({
          ...SAMPLE_OVERVIEW,
          branch_id: BRANCH_DT_ID,
          today_sales_count: callCount === 1 ? 14 : 15,
        });
      })
    );

    const queryClient = createTestQueryClient();
    const { result } = renderHook(
      () => useDashboardOverviewQuery(BRANCH_DT_ID),
      { wrapper: createWrapper(queryClient) }
    );

    await waitFor(() =>
      expect(result.current.data?.today_sales_count).toBe(14)
    );

    await act(async () => {
      await invalidateDashboardOverviewQueries(queryClient);
    });

    await waitFor(() =>
      expect(result.current.data?.today_sales_count).toBe(15)
    );
    expect(callCount).toBe(2);
  });

  it('invalidates dashboard overview queries when useSyncLocalNodeMutation succeeds', async () => {
    tokenStorage.setActiveNode('branchLocal');
    syncApiClientBaseUrl('branchLocal');
    useAuthStore.setState({ activeNode: 'branchLocal' });

    let pendingOutbox = 3;

    server.use(
      http.get('http://localhost:5002/api/v1/dashboard/overview', () =>
        HttpResponse.json({
          ...SAMPLE_OVERVIEW,
          runtime_mode: 'BranchLocal',
          branch_id: BRANCH_DT_ID,
          pending_sync_outbox_count: pendingOutbox,
        })
      ),
      http.post('http://localhost:5002/api/v1/local-node/sync-now', () => {
        pendingOutbox = 0;
        return HttpResponse.json({
          executed: true,
          synced_operations_count: 3,
          conflict_halted: false,
          pull_pages_applied: 1,
          bootstrap_applied: false,
          had_transient_failure: false,
          pending_outbox_count: 0,
        });
      })
    );

    const queryClient = createTestQueryClient();
    const invalidateSpy = vi.spyOn(queryClient, 'invalidateQueries');

    const { result } = renderHook(
      () => ({
        overview: useDashboardOverviewQuery(BRANCH_DT_ID),
        sync: useSyncLocalNodeMutation(),
      }),
      { wrapper: createWrapper(queryClient) }
    );

    await waitFor(() =>
      expect(result.current.overview.data?.pending_sync_outbox_count).toBe(3)
    );

    await act(async () => {
      await result.current.sync.mutateAsync();
    });

    expect(invalidateSpy).toHaveBeenCalledWith({
      queryKey: DASHBOARD_OVERVIEW_QUERY_KEY,
    });
    await waitFor(() =>
      expect(result.current.overview.data?.pending_sync_outbox_count).toBe(0)
    );
  });
});

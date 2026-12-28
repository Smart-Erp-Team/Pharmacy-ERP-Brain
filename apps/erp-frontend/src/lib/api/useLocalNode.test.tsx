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
import currentUserContextFixture from '@contracts/fixtures/current-user-context.json';
import { queryClient as appClient } from '../queryClient';
import { posSessionStorage } from './posSessionStorage';
import { useAuthStore } from '../../stores/authStore';
import { capabilitiesKeys } from '../auth/capabilities';
import { tokenStorage } from '../auth/tokenStorage';
import { toast } from '../toast';
import { AxiosError } from 'axios';
import { apiClient, syncApiClientBaseUrl } from './client';
import { normalizeCurrentUser } from './normalizers';
import {
  localNodeKeys,
  useActivateLocalNodeMutation,
  useLocalNodeStatusQuery,
  useResetLocalNodeMutation,
  useSyncLocalNodeMutation,
} from './useLocalNode';

const server = setupServer();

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

const ENROLLED_STATUS = {
  runtime_mode: 'BranchLocal' as const,
  is_enrolled: true,
  organization_id: '11111111-1111-4111-8111-111111111101',
  branch_id: '11111111-2222-4111-8111-000000000001',
  branch_code: 'MED-DT',
  branch_name: 'MedCare - Downtown',
  cloud_base_url: 'http://localhost:5001',
  last_bootstrap_at: '2026-12-07T20:00:00Z',
  pending_outbox_count: 2,
  credential_expires_at: null,
  auth_failed: false,
  last_sync_error_code: null,
  last_sync_error_message: null,
  parked_outbox_count: 0,
  conflict_halted: false,
};

beforeAll(() => server.listen());
afterAll(() => server.close());

beforeEach(() => {
  server.resetHandlers();
  window.sessionStorage.clear();
  window.localStorage.clear();
  tokenStorage.clearAllNodes();
  tokenStorage.setActiveNode('branchLocal');
  syncApiClientBaseUrl('branchLocal');
  useAuthStore.setState({
    activeNode: 'branchLocal',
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
  appClient.clear();
  tokenStorage.clearAllNodes();
  tokenStorage.resetActiveNode();
  syncApiClientBaseUrl('cloud');
  vi.restoreAllMocks();
});

describe('useLocalNode hooks', () => {
  it('useLocalNodeStatusQuery fetches and normalizes status keyed by activeNode', async () => {
    server.use(
      http.get('http://localhost:5002/api/v1/local-node/status', () =>
        HttpResponse.json(ENROLLED_STATUS)
      )
    );

    const queryClient = createTestQueryClient();
    const { result } = renderHook(() => useLocalNodeStatusQuery(), {
      wrapper: createWrapper(queryClient),
    });

    await waitFor(() => expect(result.current.isSuccess).toBe(true));

    expect(result.current.data).toEqual(ENROLLED_STATUS);
    expect(
      queryClient.getQueryData(localNodeKeys.status('branchLocal'))
    ).toEqual(ENROLLED_STATUS);
  });

  it('useActivateLocalNodeMutation activates node and invalidates local-node and capabilities queries', async () => {
    const activateResponse = {
      organization_id: '11111111-1111-4111-8111-111111111101',
      organization_code: 'MEDCARE',
      branch_id: '11111111-2222-4111-8111-000000000001',
      branch_code: 'MED-DT',
      branch_name: 'MedCare - Downtown',
      cloud_base_url: 'http://localhost:5001',
      credential_expires_at: '2027-12-07T20:00:00Z',
      bootstrap_applied: true,
      synced_at: '2026-12-07T20:05:00Z',
      employees_synced: 5,
      users_synced: 3,
      categories_synced: 4,
      products_synced: 20,
      product_uoms_synced: 35,
      locations_synced: 2,
      reorder_rules_synced: 10,
      inventory_batches_synced: 42,
      stock_balances_synced: 48,
      sales_orders_synced: 20,
      sales_invoices_synced: 13,
      sales_payments_synced: 13,
      sales_returns_synced: 5,
      sales_refunds_synced: 4,
      inventory_txns_synced: 56,
    };

    server.use(
      http.post('http://localhost:5002/api/v1/local-node/activate', () =>
        HttpResponse.json(activateResponse)
      )
    );

    const queryClient = createTestQueryClient();
    const invalidateSpy = vi.spyOn(queryClient, 'invalidateQueries');

    const { result } = renderHook(() => useActivateLocalNodeMutation(), {
      wrapper: createWrapper(queryClient),
    });

    await act(async () => {
      const response = await result.current.mutateAsync({
        token: 'enroll-token-123',
        cloud_base_url: 'http://localhost:5001',
      });
      expect(response).toEqual(activateResponse);
    });

    expect(invalidateSpy).toHaveBeenCalledWith({ queryKey: localNodeKeys.all });
    expect(invalidateSpy).toHaveBeenCalledWith({
      queryKey: capabilitiesKeys.all,
    });
  });

  it('useSyncLocalNodeMutation triggers sync-now and invalidates local-node queries', async () => {
    const syncResponse = {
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
    };

    server.use(
      http.post('http://localhost:5002/api/v1/local-node/sync-now', () =>
        HttpResponse.json(syncResponse)
      )
    );

    const queryClient = createTestQueryClient();
    const invalidateSpy = vi.spyOn(queryClient, 'invalidateQueries');

    const { result } = renderHook(() => useSyncLocalNodeMutation(), {
      wrapper: createWrapper(queryClient),
    });

    await act(async () => {
      const response = await result.current.mutateAsync();
      expect(response).toEqual(syncResponse);
    });

    expect(invalidateSpy).toHaveBeenCalledWith({ queryKey: localNodeKeys.all });
  });

  it('useResetLocalNodeMutation clears branchLocal tokens, resets branchLocal authStore, preserves cloud tokens, and invalidates queries', async () => {
    const resetResponse = {
      reset: true,
      local_data_cleared: true,
      synced_operations_count: 0,
      is_enrolled: false,
      message: 'Reset completed.',
    };

    server.use(
      http.post('http://localhost:5002/api/v1/local-node/reset', () =>
        HttpResponse.json(resetResponse)
      )
    );

    tokenStorage.setTokens('cloud_access', 'cloud_refresh', 'cloud');
    tokenStorage.setOrganizationCode('MEDCARE', 'cloud');
    tokenStorage.setTokens('local_access', 'local_refresh', 'branchLocal');
    tokenStorage.setOrganizationCode('MEDCARE', 'branchLocal');

    useAuthStore.setState({
      activeNode: 'branchLocal',
      currentUser: {
        ...normalizeCurrentUser(currentUserContextFixture),
        runtime_mode: 'BranchLocal',
      },
      organizationCode: 'MEDCARE',
      activeBranchId: '11111111-2222-4111-8111-000000000001',
      isAuthenticated: true,
      isInitializing: false,
      initError: null,
    });

    const queryClient = appClient;
    queryClient.clear();
    const historyKey = ['invoices', ENROLLED_STATUS.branch_id];
    queryClient.setQueryData(historyKey, ['previous branch']);
    const attempt = {
      branchId: ENROLLED_STATUS.branch_id,
      operation: 'sales.order.complete',
      entityId: 'order',
      signature: 'cash:91.00',
    };
    posSessionStorage.setPendingAttempt(attempt, 'test-pending');
    expect(posSessionStorage.getPendingAttempt(attempt)).toBeTruthy();
    const invalidateSpy = vi.spyOn(queryClient, 'invalidateQueries');

    const { result } = renderHook(() => useResetLocalNodeMutation(), {
      wrapper: createWrapper(queryClient),
    });

    await act(async () => {
      const response = await result.current.mutateAsync();
      expect(response).toEqual(resetResponse);
    });

    expect(queryClient.getQueryData(historyKey)).toBeUndefined();
    expect(posSessionStorage.getPendingAttempt(attempt)).toBeNull();
    // BranchLocal tokens & auth session are cleared
    expect(tokenStorage.getAccessToken('branchLocal')).toBeNull();
    expect(tokenStorage.getRefreshToken('branchLocal')).toBeNull();
    expect(tokenStorage.getOrganizationCode('branchLocal')).toBeNull();
    expect(useAuthStore.getState().isAuthenticated).toBe(false);
    expect(useAuthStore.getState().currentUser).toBeNull();

    expect(
      queryClient.getQueryData(localNodeKeys.status('branchLocal'))
    ).toMatchObject({
      is_enrolled: false,
      branch_id: null,
      pending_outbox_count: 0,
    });
    // Cloud tokens remain isolated and intact
    expect(tokenStorage.getAccessToken('cloud')).toBe('cloud_access');
    expect(tokenStorage.getRefreshToken('cloud')).toBe('cloud_refresh');
    expect(tokenStorage.getOrganizationCode('cloud')).toBe('MEDCARE');

    expect(invalidateSpy).toHaveBeenCalledWith({ queryKey: localNodeKeys.all });
    expect(invalidateSpy).toHaveBeenCalledWith({
      queryKey: capabilitiesKeys.all,
    });
  });
});

it('reconciles a timed-out reset once without replay or loss of the current session', async () => {
  const queryClient = createTestQueryClient();
  const statusKey = localNodeKeys.status('branchLocal');
  const previous = ['inventory', 'branchLocal'];
  queryClient.setQueryData(previous, ['preserved']);
  tokenStorage.setTokens('terminal_access', 'terminal_refresh', 'branchLocal');
  let checks = 0;
  let attempts = 0;
  let budget = 0;
  const interceptor = apiClient.interceptors.request.use((config) => {
    if (config.url === '/local-node/reset') {
      attempts++;
      budget = config.timeout ?? 0;
      throw new AxiosError('Request timed out', 'ECONNABORTED', config);
    }
    return config;
  });
  try {
    server.use(
      http.get('*/api/v1/local-node/status', () => {
        checks++;
        return HttpResponse.json({
          ...ENROLLED_STATUS,
          pending_outbox_count: checks,
        });
      })
    );
    const { result } = renderHook(
      () => ({
        status: useLocalNodeStatusQuery(),
        reset: useResetLocalNodeMutation(),
      }),
      { wrapper: createWrapper(queryClient) }
    );
    await waitFor(() => expect(result.current.status.isSuccess).toBe(true));
    await act(async () => {
      await expect(result.current.reset.mutateAsync()).rejects.toMatchObject({
        code: 'ECONNABORTED',
      });
    });
    expect(attempts).toBe(1);
    expect(budget).toBeGreaterThan(10 * 30000);
    expect(checks).toBe(2);
    expect(queryClient.getQueryData(statusKey)).toMatchObject({
      pending_outbox_count: 2,
    });
    expect(queryClient.getQueryData(previous)).toEqual(['preserved']);
    expect(tokenStorage.getAccessToken('branchLocal')).toBe('terminal_access');
  } finally {
    apiClient.interceptors.request.eject(interceptor);
  }
});

const upload = {
  executed: true,
  synced_operations_count: 2,
  conflict_halted: false,
  pull_pages_applied: 0,
  bootstrap_applied: false,
  had_transient_failure: false,
  pending_outbox_count: 0,
};
it('discards a first status read that started before the outbox was uploaded', async () => {
  const client = createTestQueryClient();
  let finish: (() => void) | undefined;
  const gate = new Promise<void>((resolve) => {
    finish = resolve;
  });
  let reads = 0;
  server.use(
    http.get('*/api/v1/local-node/status', async () => {
      if (++reads === 1) {
        await gate;
        return HttpResponse.json(ENROLLED_STATUS);
      }
      return HttpResponse.json({ ...ENROLLED_STATUS, pending_outbox_count: 0 });
    }),
    http.post('*/api/v1/local-node/sync-now', () => HttpResponse.json(upload))
  );
  const { result } = renderHook(
    () => ({
      status: useLocalNodeStatusQuery(),
      sync: useSyncLocalNodeMutation(),
    }),
    { wrapper: createWrapper(client) }
  );
  await waitFor(() => expect(reads).toBe(1));
  act(() => result.current.sync.mutate());
  try {
    await waitFor(() => expect(reads).toBe(2));
  } finally {
    finish?.();
  }
  await waitFor(() => expect(result.current.sync.isSuccess).toBe(true));
  await waitFor(() =>
    expect(result.current.status.data?.pending_outbox_count).toBe(0)
  );
  expect(reads).toBe(2);
});
it('ignores a completed sync from a previous session on the same terminal', async () => {
  const client = createTestQueryClient();
  const key = localNodeKeys.status('branchLocal');
  const currentUser = normalizeCurrentUser({
    ...currentUserContextFixture,
    runtime_mode: 'BranchLocal',
  });
  useAuthStore.setState({ currentUser, isAuthenticated: true });
  server.use(
    http.post('*/api/v1/local-node/sync-now', () => {
      tokenStorage.clearTokens('branchLocal');
      useAuthStore.setState({ currentUser: { ...currentUser } });
      client.setQueryData(key, ENROLLED_STATUS);
      return HttpResponse.json(upload);
    })
  );
  const { result } = renderHook(() => useSyncLocalNodeMutation(), {
    wrapper: createWrapper(client),
  });
  await act(async () => {
    await result.current.mutateAsync();
  });
  expect(client.getQueryState(key)?.isInvalidated).toBe(false);
});

it('submits once even if the two sync controls fire before the next render', async () => {
  const client = createTestQueryClient();
  let calls = 0;
  server.use(
    http.post('*/api/v1/local-node/sync-now', ({ request }) => {
      calls++;
      expect(request.headers.has('Idempotency-Key')).toBe(false);
      return HttpResponse.json(upload);
    })
  );
  const { result } = renderHook(
    () => [useSyncLocalNodeMutation(), useSyncLocalNodeMutation()],
    { wrapper: createWrapper(client) }
  );
  act(() => {
    result.current[0].syncNow();
    result.current[1].syncNow();
  });
  await waitFor(() => expect(result.current[0].isSuccess).toBe(true));
  expect(calls).toBe(1);
});

it.each([401, 403, 409])(
  'does not report success, retry, or clear pending operations after HTTP %s',
  async (status) => {
    const client = createTestQueryClient();
    const key = localNodeKeys.status('branchLocal');
    client.setQueryData(key, ENROLLED_STATUS);
    let writes = 0;
    server.use(
      http.post('*/api/v1/local-node/sync-now', () => {
        writes++;
        return HttpResponse.json(
          {
            error: {
              code:
                status === 401
                  ? 'UNAUTHORIZED'
                  : status === 403
                    ? 'FORBIDDEN_BRANCH'
                    : 'CONFLICT',
              message: 'Sync rejected',
              details: [],
              trace_id: 'sync-rejected',
            },
          },
          { status }
        );
      })
    );
    const { result } = renderHook(() => useSyncLocalNodeMutation(), {
      wrapper: createWrapper(client),
    });
    await act(async () => {
      await expect(result.current.mutateAsync()).rejects.toMatchObject({
        status,
      });
    });
    expect(writes).toBe(1);
    expect(client.getQueryData(key)).toEqual(ENROLLED_STATUS);
    expect(result.current.isSyncing).toBe(false);
  }
);
it('does not replay a timed out sync and allows a manual retry', async () => {
  const client = createTestQueryClient();
  const key = localNodeKeys.status('branchLocal');
  client.setQueryData(key, ENROLLED_STATUS);
  let attempts = 0;
  const interceptor = apiClient.interceptors.request.use((config) => {
    if (config.url === '/local-node/sync-now' && ++attempts === 1)
      throw new AxiosError('Request timed out', 'ECONNABORTED', config);
    return config;
  });
  try {
    server.use(
      http.post('*/api/v1/local-node/sync-now', () => HttpResponse.json(upload))
    );
    const { result } = renderHook(() => useSyncLocalNodeMutation(), {
      wrapper: createWrapper(client),
    });
    await act(async () => {
      await expect(result.current.mutateAsync()).rejects.toThrow(
        'Request timed out'
      );
    });
    expect(attempts).toBe(1);
    expect(client.getQueryData(key)).toEqual(ENROLLED_STATUS);
    await act(async () => {
      await expect(result.current.mutateAsync()).resolves.toMatchObject(upload);
    });
    expect(attempts).toBe(2);
  } finally {
    apiClient.interceptors.request.eject(interceptor);
  }
});

describe('syncNotice toast severity', () => {
  it.each([
    {
      name: 'conflict_halted returns warning',
      payload: {
        executed: true,
        synced_operations_count: 0,
        conflict_halted: true,
        pull_pages_applied: 0,
        bootstrap_applied: false,
        had_transient_failure: false,
        pending_outbox_count: 2,
      },
      expectedLevel: 'warning' as const,
      expectedMessage:
        'Sync paused due to a conflict. An admin can review it from Sync Issues on Central Office.',
    },
    {
      name: 'had_transient_failure returns warning',
      payload: {
        executed: true,
        synced_operations_count: 0,
        conflict_halted: false,
        pull_pages_applied: 0,
        bootstrap_applied: false,
        had_transient_failure: true,
        pending_outbox_count: 3,
      },
      expectedLevel: 'warning' as const,
      expectedMessage:
        'Cloud temporarily unreachable; pending items remain queued.',
    },
    {
      name: 'not executed returns warning',
      payload: {
        executed: false,
        synced_operations_count: 0,
        conflict_halted: false,
        pull_pages_applied: 0,
        bootstrap_applied: false,
        had_transient_failure: false,
        pending_outbox_count: 4,
      },
      expectedLevel: 'warning' as const,
      expectedMessage: 'Sync did not run. 4 pending.',
    },
    {
      name: 'executed with 0 synced and pending > 0 returns warning (e.g. 401 rejection)',
      payload: {
        executed: true,
        synced_operations_count: 0,
        conflict_halted: false,
        pull_pages_applied: 0,
        bootstrap_applied: false,
        had_transient_failure: false,
        pending_outbox_count: 1,
      },
      expectedLevel: 'warning' as const,
      expectedMessage:
        'Could not sync yet. 1 pending update(s) remain queued. Check connection or terminal sign-in.',
    },
    {
      name: 'executed with partial sync and pending > 0 returns warning',
      payload: {
        executed: true,
        synced_operations_count: 2,
        conflict_halted: false,
        pull_pages_applied: 0,
        bootstrap_applied: false,
        had_transient_failure: false,
        pending_outbox_count: 3,
      },
      expectedLevel: 'warning' as const,
      expectedMessage: 'Synced 2 update(s); 3 still pending.',
    },
    {
      name: 'executed with pending === 0 returns success',
      payload: {
        executed: true,
        synced_operations_count: 2,
        conflict_halted: false,
        pull_pages_applied: 0,
        bootstrap_applied: false,
        had_transient_failure: false,
        pending_outbox_count: 0,
      },
      expectedLevel: 'success' as const,
      expectedMessage: 'Synced 2 operation(s); 0 pending.',
    },
  ])('$name', async ({ payload, expectedLevel, expectedMessage }) => {
    const client = createTestQueryClient();
    const warningSpy = vi
      .spyOn(toast, 'warning')
      .mockImplementation(() => 'warn-id');
    const successSpy = vi
      .spyOn(toast, 'success')
      .mockImplementation(() => 'ok-id');
    server.use(
      http.post('*/api/v1/local-node/sync-now', () =>
        HttpResponse.json(payload)
      )
    );

    const { result } = renderHook(() => useSyncLocalNodeMutation(), {
      wrapper: createWrapper(client),
    });
    act(() => result.current.syncNow());

    await waitFor(() => expect(result.current.isSuccess).toBe(true));
    if (expectedLevel === 'warning') {
      expect(warningSpy).toHaveBeenCalledWith(expectedMessage);
      expect(successSpy).not.toHaveBeenCalled();
    } else {
      expect(successSpy).toHaveBeenCalledWith(expectedMessage);
      expect(warningSpy).not.toHaveBeenCalled();
    }
  });

  it('sanitizes unenrolled 409 CONFLICT and FORBIDDEN_BRANCH toast copy on sync-now failure (CSA-06)', async () => {
    const client = createTestQueryClient();
    const errorSpy = vi
      .spyOn(toast, 'error')
      .mockImplementation(() => 'err-id');
    server.use(
      http.post('*/api/v1/local-node/sync-now', () =>
        HttpResponse.json(
          {
            error: {
              code: 'CONFLICT',
              message:
                'This BranchLocal node is not enrolled yet. Activate it via POST /api/v1/local-node/activate first.',
              details: [],
              trace_id: 'trace-sync-409',
            },
          },
          { status: 409 }
        )
      )
    );

    const { result } = renderHook(() => useSyncLocalNodeMutation(), {
      wrapper: createWrapper(client),
    });
    act(() => result.current.syncNow());

    await waitFor(() => expect(result.current.isError).toBe(true));
    expect(errorSpy).toHaveBeenCalledWith(
      'This terminal is not activated yet. Complete branch activation before syncing.',
      { supportRef: undefined }
    );
  });
});

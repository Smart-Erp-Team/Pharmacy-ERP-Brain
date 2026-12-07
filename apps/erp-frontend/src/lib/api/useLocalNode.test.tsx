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
import { useAuthStore } from '../../stores/authStore';
import { capabilitiesKeys } from '../auth/capabilities';
import { tokenStorage } from '../auth/tokenStorage';
import { syncApiClientBaseUrl } from './client';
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

    const queryClient = createTestQueryClient();
    const invalidateSpy = vi.spyOn(queryClient, 'invalidateQueries');

    const { result } = renderHook(() => useResetLocalNodeMutation(), {
      wrapper: createWrapper(queryClient),
    });

    await act(async () => {
      const response = await result.current.mutateAsync();
      expect(response).toEqual(resetResponse);
    });

    // BranchLocal tokens & auth session are cleared
    expect(tokenStorage.getAccessToken('branchLocal')).toBeNull();
    expect(tokenStorage.getRefreshToken('branchLocal')).toBeNull();
    expect(tokenStorage.getOrganizationCode('branchLocal')).toBeNull();
    expect(useAuthStore.getState().isAuthenticated).toBe(false);
    expect(useAuthStore.getState().currentUser).toBeNull();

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

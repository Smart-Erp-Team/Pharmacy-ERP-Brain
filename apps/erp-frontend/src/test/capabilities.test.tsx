/** @vitest-environment jsdom */
import type { ReactNode } from 'react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { renderHook, waitFor } from '@testing-library/react';
import { http, HttpResponse } from 'msw';
import { setupServer } from 'msw/node';
import {
  afterAll,
  afterEach,
  beforeAll,
  describe,
  expect,
  it,
  vi,
} from 'vitest';
import { ApiClientError } from '../lib/api/client';
import {
  capabilitiesKeys,
  fetchCanonicalCapabilities,
  useCapabilitiesQuery,
} from '../lib/auth/capabilities';
import { handlers } from '../mocks/handlers';

const server = setupServer(...handlers);

function createWrapper(queryClient: QueryClient) {
  return function QueryWrapper({ children }: { children: ReactNode }) {
    return (
      <QueryClientProvider client={queryClient}>{children}</QueryClientProvider>
    );
  };
}

function createTestQueryClient(): QueryClient {
  return new QueryClient({
    defaultOptions: {
      queries: {
        retry: false,
      },
    },
  });
}

beforeAll(() => server.listen());
afterEach(() => server.resetHandlers());
afterAll(() => server.close());

describe('canonical capabilities API and query hook', () => {
  it('exposes the stable canonical capabilities query key factory', () => {
    expect(capabilitiesKeys.all).toEqual(['canonical', 'capabilities']);
  });

  it('fetchCanonicalCapabilities() resolves Stage 1 and Stage 2 payloads', async () => {
    server.use(
      http.get('*/api/v1/canonical/capabilities', () =>
        HttpResponse.json({
          stage: 1,
          runtime_mode: 'Cloud',
          supported_reads: ['canonical.products', 'canonical.inventory'],
          supported_writes: [
            'canonical.configuration.products',
            'canonical.configuration.reorder_rules',
          ],
        })
      )
    );

    const stage1 = await fetchCanonicalCapabilities();
    expect(stage1).toEqual({
      stage: 1,
      runtime_mode: 'Cloud',
      supported_reads: ['canonical.products', 'canonical.inventory'],
      supported_writes: [
        'canonical.configuration.products',
        'canonical.configuration.reorder_rules',
      ],
    });

    server.use(
      http.get('*/api/v1/canonical/capabilities', () =>
        HttpResponse.json({
          stage: 2,
          runtime_mode: 'BranchLocal',
          supported_reads: [],
          supported_writes: [],
        })
      )
    );

    const stage2 = await fetchCanonicalCapabilities();
    expect(stage2).toEqual({
      stage: 2,
      runtime_mode: 'BranchLocal',
      supported_reads: [],
      supported_writes: [],
    });
  });

  it('accepts Stage 3 Cloud from the server', async () => {
    const payload = {
      stage: 3,
      runtime_mode: 'Cloud',
      supported_reads: [
        'products',
        'inventory',
        'sales',
        'orders',
        'returns',
        'suppliers',
        'purchase-orders',
      ],
      supported_writes: [
        'configuration.products',
        'configuration.reorder-rules',
        'purchase-orders.drafts',
      ],
    };
    server.use(
      http.get('*/api/v1/canonical/capabilities', () =>
        HttpResponse.json(payload)
      )
    );
    expect(await fetchCanonicalCapabilities()).toEqual(payload);
  });
  it.each([4, '3'])(
    'wraps invalid stage %j as INVALID_RESPONSE',
    async (stage) => {
      server.use(
        http.get('*/api/v1/canonical/capabilities', () =>
          HttpResponse.json({
            stage,
            runtime_mode: 'Cloud',
            supported_reads: [],
            supported_writes: [],
          })
        )
      );

      let caught: unknown = null;
      try {
        await fetchCanonicalCapabilities();
      } catch (error: unknown) {
        caught = error;
      }

      expect(caught).toBeInstanceOf(ApiClientError);
      if (caught instanceof ApiClientError) {
        expect(caught.code).toBe('INVALID_RESPONSE');
        expect(caught.status).toBe(200);
        expect(caught.message).toContain('/canonical/capabilities');
      }
    }
  );

  it('useCapabilitiesQuery() returns normalized Stage 2 capabilities via TanStack Query', async () => {
    server.use(
      http.get('*/api/v1/canonical/capabilities', () =>
        HttpResponse.json({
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
        })
      )
    );

    const queryClient = createTestQueryClient();
    const { result } = renderHook(() => useCapabilitiesQuery(), {
      wrapper: createWrapper(queryClient),
    });

    await waitFor(() => {
      expect(result.current.isSuccess).toBe(true);
    });

    expect(result.current.data?.stage).toBe(2);
    expect(result.current.data?.runtime_mode).toBe('Cloud');
    expect(result.current.data?.supported_reads).toContain('canonical.sales');
    queryClient.clear();
  });

  it('useCapabilitiesQuery() exposes error state when server fails', async () => {
    server.use(
      http.get('*/api/v1/canonical/capabilities', () =>
        HttpResponse.json(
          {
            error: {
              code: 'INTERNAL_SERVER_ERROR',
              message: 'Capabilities endpoint temporarily unavailable',
              details: [],
              trace_id: 'trace-cap-503',
            },
          },
          { status: 503 }
        )
      )
    );

    const queryClient = createTestQueryClient();
    const { result } = renderHook(() => useCapabilitiesQuery(), {
      wrapper: createWrapper(queryClient),
    });

    await waitFor(() => {
      expect(result.current.isError).toBe(true);
    });

    expect(result.current.error).toBeInstanceOf(ApiClientError);
    expect(result.current.error?.message).toBe(
      'Capabilities endpoint temporarily unavailable'
    );
    queryClient.clear();
  });

  it('does not issue a request when enabled is false', () => {
    const requestSpy = vi.fn();
    server.use(
      http.get('*/api/v1/canonical/capabilities', () => {
        requestSpy();
        return HttpResponse.json({
          stage: 2,
          runtime_mode: 'Cloud',
          supported_reads: [],
          supported_writes: [],
        });
      })
    );

    const queryClient = createTestQueryClient();
    const { result } = renderHook(
      () => useCapabilitiesQuery({ enabled: false }),
      {
        wrapper: createWrapper(queryClient),
      }
    );

    expect(result.current.fetchStatus).toBe('idle');
    expect(requestSpy).not.toHaveBeenCalled();
    queryClient.clear();
  });
});

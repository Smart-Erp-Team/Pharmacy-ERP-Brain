import {
  afterAll,
  afterEach,
  beforeAll,
  describe,
  expect,
  it,
  vi,
} from 'vitest';
import { setupServer } from 'msw/node';
import {
  MutationObserver,
  QueryObserver,
  onlineManager,
} from '@tanstack/react-query';
import axios from 'axios';
import { handlers } from '../mocks/handlers';
import { ApiClientError } from '../lib/api/client';
import { isClientError, queryClient } from '../lib/queryClient';
import { tokenStorage } from '../lib/auth/tokenStorage';
import { useAuthStore } from '../stores/authStore';

const server = setupServer(...handlers);

beforeAll(() => server.listen());
afterEach(() => {
  server.resetHandlers();
  queryClient.clear();
  tokenStorage.clearTokens();
});
afterAll(() => server.close());

const clientError = (status: number) =>
  new ApiClientError(
    { code: 'VALIDATION_ERROR', message: 'invalid request' },
    status
  );

describe('isClientError', () => {
  it('recognizes a 4xx answer', () => {
    expect(isClientError(clientError(400))).toBe(true);
    expect(isClientError(clientError(404))).toBe(true);
    expect(isClientError(clientError(422))).toBe(true);
  });

  it('does not treat a 5xx or a plain error as a client error', () => {
    expect(isClientError(clientError(500))).toBe(false);
    expect(isClientError(new Error('network down'))).toBe(false);
    expect(isClientError(undefined)).toBe(false);
  });
});

describe('queryClient defaults', () => {
  it('never retries a 4xx answer', async () => {
    let attempts = 0;

    const request = queryClient.fetchQuery({
      queryKey: ['test', 'client-error'],
      queryFn: () => {
        attempts += 1;
        throw clientError(422);
      },
      retryDelay: 0,
    });

    await expect(request).rejects.toBeInstanceOf(ApiClientError);
    expect(attempts).toBe(1);
  });

  it('retries a server error', async () => {
    let attempts = 0;

    const request = queryClient.fetchQuery({
      queryKey: ['test', 'server-error'],
      queryFn: () => {
        attempts += 1;
        throw clientError(500);
      },
      retryDelay: 0,
    });

    await expect(request).rejects.toBeInstanceOf(ApiClientError);
    expect(attempts).toBeGreaterThan(1);
  });

  it('never retries INVALID_RESPONSE errors and extracts status from Axios errors', async () => {
    let attempts = 0;

    const invalidResp = queryClient.fetchQuery({
      queryKey: ['test', 'invalid-response'],
      queryFn: () => {
        attempts += 1;
        throw new ApiClientError(
          { code: 'INVALID_RESPONSE', message: 'unexpected HTML' },
          200
        );
      },
      retryDelay: 0,
    });

    await expect(invalidResp).rejects.toMatchObject({
      code: 'INVALID_RESPONSE',
    });
    expect(attempts).toBe(1);

    const axios404 = new axios.AxiosError('Not found', 'ERR_BAD_REQUEST');
    axios404.status = 404;
    expect(isClientError(axios404)).toBe(true);

    const axiosResponse422 = new axios.AxiosError(
      'Validation error',
      'ERR_BAD_REQUEST',
      undefined,
      undefined,
      {
        status: 422,
        statusText: 'Unprocessable Entity',
        headers: {},
        config: { headers: new axios.AxiosHeaders() },
        data: {},
      }
    );
    expect(isClientError(axiosResponse422)).toBe(true);
  });

  it('never retries a mutation', async () => {
    let attempts = 0;

    const observer = new MutationObserver(queryClient, {
      mutationFn: async () => {
        attempts += 1;
        throw new Error('write failed');
      },
    });

    await observer.mutate().catch(() => undefined);
    expect(attempts).toBe(1);
  });
});

describe('session cache cleanup', () => {
  it('empties the cached server data on logout', async () => {
    queryClient.setQueryData(['products', 'list'], [{ product_id: 'p-1' }]);
    expect(queryClient.getQueryData(['products', 'list'])).toBeDefined();

    await useAuthStore.getState().logout();

    expect(queryClient.getQueryData(['products', 'list'])).toBeUndefined();
    expect(useAuthStore.getState().isAuthenticated).toBe(false);
    expect(tokenStorage.getAccessToken()).toBeNull();
  });

  it('empties the cached server data when the session is reset', () => {
    queryClient.setQueryData(
      ['inventory', 'balances'],
      [{ product_id: 'p-2' }]
    );
    expect(queryClient.getQueryData(['inventory', 'balances'])).toBeDefined();

    useAuthStore.getState().resetSession();

    expect(queryClient.getQueryData(['inventory', 'balances'])).toBeUndefined();
    expect(useAuthStore.getState().currentUser).toBeNull();
  });
});

it('keeps local requests live during browser offline events and restores the Cloud policy on switch', async () => {
  const previous = onlineManager.isOnline();
  try {
    tokenStorage.clearAllNodes();
    await useAuthStore.getState().switchNode('branchLocal');
    onlineManager.setOnline(false);
    const data = await queryClient.fetchQuery({
      queryKey: ['offline-local'],
      queryFn: async () => 'local',
    });
    expect(data).toBe('local');
    const mutation = new MutationObserver(queryClient, {
      mutationFn: async () => 'posted',
    });
    expect(await mutation.mutate()).toBe('posted');
    await useAuthStore.getState().switchNode('cloud');
    expect(queryClient.getDefaultOptions().queries?.networkMode).toBe('online');
    expect(queryClient.getDefaultOptions().mutations?.networkMode).toBe(
      'online'
    );
  } finally {
    onlineManager.setOnline(previous);
    await useAuthStore.getState().switchNode('cloud');
  }
});

it('retries a failed local read on reconnect without replaying writes', async () => {
  const previous = onlineManager.isOnline();
  queryClient.mount();
  await useAuthStore.getState().switchNode('branchLocal');
  onlineManager.setOnline(false);
  const read = vi
    .fn()
    .mockRejectedValueOnce(Error('offline'))
    .mockResolvedValue('restored');
  const observer = new QueryObserver(queryClient, {
    queryKey: ['recover-local'],
    queryFn: read,
    retry: false,
  });
  const unsubscribe = observer.subscribe(() => undefined);
  try {
    await vi.waitFor(() =>
      expect(observer.getCurrentResult().isError).toBe(true)
    );
    const write = vi.fn().mockRejectedValue(Error('offline'));
    await expect(
      new MutationObserver(queryClient, { mutationFn: write }).mutate(undefined)
    ).rejects.toThrow('offline');
    onlineManager.setOnline(true);
    await vi.waitFor(() =>
      expect(observer.getCurrentResult().data).toBe('restored')
    );
    expect(read).toHaveBeenCalledTimes(2);
    expect(write).toHaveBeenCalledTimes(1);
  } finally {
    unsubscribe();
    queryClient.unmount();
    onlineManager.setOnline(previous);
    await useAuthStore.getState().switchNode('cloud');
  }
});

it('uses the persisted target when restoring a session without the topbar', async () => {
  try {
    tokenStorage.setActiveNode('branchLocal');
    await useAuthStore.getState().initialize();
    expect(queryClient.getDefaultOptions().mutations?.networkMode).toBe(
      'always'
    );
    tokenStorage.setActiveNode('cloud');
    await useAuthStore.getState().initialize();
    expect(queryClient.getDefaultOptions().queries?.networkMode).toBe('online');
  } finally {
    tokenStorage.resetActiveNode();
    await useAuthStore.getState().initialize();
  }
});

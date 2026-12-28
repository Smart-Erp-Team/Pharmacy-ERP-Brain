/** @vitest-environment jsdom */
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
import authTokenPairFixture from '@contracts/fixtures/auth-token-pair.json';
import { registerSessionEndHandler } from '../auth/sessionEvents';
import { tokenStorage } from '../auth/tokenStorage';
import { ApiClientError, apiClient, syncApiClientBaseUrl } from './client';
import { IDEMPOTENCY_KEY_HEADER } from './idempotency';

const server = setupServer();

beforeAll(() => server.listen());
beforeEach(() => {
  tokenStorage.clearAllNodes();
  tokenStorage.setActiveNode('branchLocal');
  syncApiClientBaseUrl('branchLocal');
  tokenStorage.setTokens('valid-jwt', 'valid-refresh', 'branchLocal');
});
afterEach(() => {
  server.resetHandlers();
  registerSessionEndHandler(null);
  tokenStorage.clearAllNodes();
  tokenStorage.resetActiveNode();
  syncApiClientBaseUrl('cloud');
  vi.restoreAllMocks();
});
afterAll(() => server.close());

describe('apiClient /local-node/reauthorize 401 & idempotency handling (CSA-01)', () => {
  it('does NOT trigger /auth/refresh or endExpiredSession on enrollment-token 401 (without WWW-Authenticate: Bearer) and omits Idempotency-Key', async () => {
    const sessionEndSpy = vi.fn();
    registerSessionEndHandler(sessionEndSpy);
    let refreshCalls = 0;
    let reauthCalls = 0;
    let receivedIdempotencyKey: string | null = 'unset';

    server.use(
      http.post('*/api/v1/auth/refresh', () => {
        refreshCalls += 1;
        return HttpResponse.json(authTokenPairFixture, { status: 200 });
      }),
      http.post('*/api/v1/local-node/reauthorize', ({ request }) => {
        reauthCalls += 1;
        receivedIdempotencyKey = request.headers.get(IDEMPOTENCY_KEY_HEADER);
        return HttpResponse.json(
          {
            error: {
              code: 'UNAUTHORIZED',
              message:
                'The enrollment token is invalid, expired, or has already been used.',
              details: [],
              trace_id: 'trace-reauth-token-401',
            },
          },
          { status: 401 }
        );
      })
    );

    await expect(
      apiClient.post('/local-node/reauthorize', { token: 'expired-code' })
    ).rejects.toMatchObject({
      name: 'ApiClientError',
      status: 401,
      code: 'UNAUTHORIZED',
    } satisfies Partial<ApiClientError>);

    expect(reauthCalls).toBe(1);
    expect(refreshCalls).toBe(0);
    expect(sessionEndSpy).not.toHaveBeenCalled();
    expect(tokenStorage.getAccessToken('branchLocal')).toBe('valid-jwt');
    expect(receivedIdempotencyKey).toBeNull();
  });

  it('refreshes JWT once when /local-node/reauthorize returns 401 WITH WWW-Authenticate: Bearer, and preserves session if retry gets enrollment-token 401', async () => {
    const sessionEndSpy = vi.fn();
    registerSessionEndHandler(sessionEndSpy);
    let refreshCalls = 0;
    let reauthCalls = 0;

    server.use(
      http.post('*/api/v1/auth/refresh', () => {
        refreshCalls += 1;
        return HttpResponse.json(
          {
            ...authTokenPairFixture,
            access_token: 'fresh-jwt',
            refresh_token: 'fresh-refresh',
          },
          { status: 200 }
        );
      }),
      http.post('*/api/v1/local-node/reauthorize', () => {
        reauthCalls += 1;
        if (reauthCalls === 1) {
          return HttpResponse.json(
            {
              error: {
                code: 'UNAUTHORIZED',
                message: 'Authentication is required.',
                details: [],
                trace_id: 'trace-jwt-expired-401',
              },
            },
            { status: 401, headers: { 'WWW-Authenticate': 'Bearer' } }
          );
        }
        return HttpResponse.json(
          {
            error: {
              code: 'UNAUTHORIZED',
              message: 'Invalid enrollment token.',
              details: [],
              trace_id: 'trace-bad-code-401',
            },
          },
          { status: 401 }
        );
      })
    );

    await expect(
      apiClient.post('/local-node/reauthorize', { token: 'bad-code' })
    ).rejects.toMatchObject({
      name: 'ApiClientError',
      status: 401,
      code: 'UNAUTHORIZED',
    } satisfies Partial<ApiClientError>);

    expect(refreshCalls).toBe(1);
    expect(reauthCalls).toBe(2);
    expect(sessionEndSpy).not.toHaveBeenCalled();
    expect(tokenStorage.getAccessToken('branchLocal')).toBe('fresh-jwt');
  });
});

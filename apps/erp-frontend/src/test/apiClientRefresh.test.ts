import { authService } from '../features/auth/api/authService';
import { fetchCanonicalCapabilities } from '../lib/auth/capabilities';
import { buildCapabilitiesDto } from '../mocks/salesSeed';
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
import { setupServer } from 'msw/node';
import { http, HttpResponse } from 'msw';
import authTokenPair from '@contracts/fixtures/auth-token-pair.json';
import { MOCK_BRANCH_IDS, resetMockBranches } from '../mocks/branchHandlers';
import { handlers, resetMockAuth } from '../mocks/handlers';
import {
  ApiClientError,
  apiClient,
  createTraceparent,
  normalizeApiBaseUrl,
  resolveApiBaseUrl,
  syncApiClientBaseUrl,
} from '../lib/api/client';
import { IDEMPOTENCY_KEY_HEADER } from '../lib/api/idempotency';
import {
  registerSessionEndHandler,
  registerSessionUserUpdatedHandler,
} from '../lib/auth/sessionEvents';
import { tokenStorage } from '../lib/auth/tokenStorage';
import type {
  CanonicalCapabilitiesDto,
  ErrorCode,
  NormalizedApiErrorEnvelope,
} from '../types/api';

const TRACEPARENT_PATTERN =
  /^00-(?!0{32})[0-9a-f]{32}-(?!0{16})[0-9a-f]{16}-01$/;

const server = setupServer(...handlers);

const ROTATED_ACCESS_TOKEN = 'rotated_access_token';
const ROTATED_REFRESH_TOKEN = 'rotated_refresh_token';

const errorEnvelope = (
  code: ErrorCode,
  message: string,
  traceId = 'test-trace-id'
): NormalizedApiErrorEnvelope => ({
  error: {
    code,
    message,
    details: [],
    trace_id: traceId,
  },
});

const unauthorized = () =>
  HttpResponse.json(
    errorEnvelope('UNAUTHORIZED', 'access token expired', 'trace-401'),
    { status: 401 }
  );

beforeAll(() => server.listen());
afterEach(() => {
  server.resetHandlers();
  resetMockAuth();
  resetMockBranches();
  registerSessionEndHandler(null);
  registerSessionUserUpdatedHandler(null);
  tokenStorage.clearAllNodes();
  tokenStorage.resetActiveNode();
  syncApiClientBaseUrl('cloud');
  vi.unstubAllEnvs();
  vi.restoreAllMocks();
});
afterAll(() => server.close());

describe('401 refresh interceptor', () => {
  it('keeps the transitional server at Stage 2 and uses exactly the refreshed grants', async () => {
    const capabilities = buildCapabilitiesDto(2, 'Cloud');
    const grants = [
      'inventory:read',
      'inventory:write',
      'sales:read',
      'sales:write',
      'return:read',
      'return:write',
      'purchasing:read',
      'purchasing:write',
    ];
    const user = {
      ...authTokenPair.user,
      role: 'Pharmacist',
      runtime_mode: 'Cloud',
      scopes: grants,
    };
    const updated = {
      ...user,
      scopes: grants.filter((scope) => scope !== 'sales:write'),
    };
    const sessionUpdate = vi.fn();
    registerSessionUserUpdatedHandler(sessionUpdate);
    server.use(
      http.get('*/api/v1/canonical/capabilities', () =>
        HttpResponse.json(capabilities)
      ),
      http.post('*/api/v1/auth/login', () =>
        HttpResponse.json({ ...authTokenPair, user })
      ),
      http.get('*/api/v1/auth/me', unauthorized, { once: true }),
      http.post('*/api/v1/auth/refresh', () =>
        HttpResponse.json({
          ...authTokenPair,
          user: updated,
          access_token: ROTATED_ACCESS_TOKEN,
          refresh_token: ROTATED_REFRESH_TOKEN,
        })
      ),
      http.get('*/api/v1/auth/me', () => HttpResponse.json(updated))
    );
    const login = await authService.login({
      organization_code: 'MEDCARE',
      username: user.username,
      password: 'mock-only',
    });
    expect(login.user.scopes).toEqual(grants);
    expect(await fetchCanonicalCapabilities()).toEqual(capabilities);
    expect((await authService.getCurrentUser()).scopes).toEqual(updated.scopes);
    expect(sessionUpdate).toHaveBeenCalledExactlyOnceWith(updated);
    expect((await fetchCanonicalCapabilities()).stage).toBe(2);
  });
  it('refreshes once for concurrent 401 answers and retries both requests', async () => {
    let refreshCalls = 0;
    let protectedCalls = 0;
    let releaseProtectedCalls: () => void = () => undefined;
    const bothRequestsArrived = new Promise<void>((resolve) => {
      releaseProtectedCalls = resolve;
    });

    server.use(
      http.get('*/api/v1/protected-resource', async ({ request }) => {
        protectedCalls += 1;
        if (protectedCalls >= 2) {
          releaseProtectedCalls();
        }

        // Both requests are in flight before either of them is rejected.
        await bothRequestsArrived;

        const authorization = request.headers.get('Authorization');
        if (authorization === `Bearer ${ROTATED_ACCESS_TOKEN}`) {
          return HttpResponse.json({ ok: true });
        }

        return unauthorized();
      }),
      http.post('*/api/v1/auth/refresh', () => {
        refreshCalls += 1;
        return HttpResponse.json({
          ...authTokenPair,
          access_token: ROTATED_ACCESS_TOKEN,
          refresh_token: ROTATED_REFRESH_TOKEN,
        });
      })
    );

    tokenStorage.setTokens('stale_access_token', 'valid_refresh_token');

    const [first, second] = await Promise.all([
      apiClient.get<{ ok: boolean }>('/protected-resource'),
      apiClient.get<{ ok: boolean }>('/protected-resource'),
    ]);

    expect(refreshCalls).toBe(1);
    expect(first.data.ok).toBe(true);
    expect(second.data.ok).toBe(true);
    expect(tokenStorage.getAccessToken()).toBe(ROTATED_ACCESS_TOKEN);
    expect(tokenStorage.getRefreshToken()).toBe(ROTATED_REFRESH_TOKEN);
  });

  it('rotates the token pair through the mock refresh endpoint', async () => {
    server.use(
      http.get('*/api/v1/protected-resource', async ({ request }) => {
        const authorization = request.headers.get('Authorization');
        if (authorization && authorization !== 'Bearer stale_access_token') {
          return HttpResponse.json({ ok: true });
        }

        return unauthorized();
      })
    );

    const login = await apiClient.post<{ refresh_token: string }>(
      '/auth/login',
      {
        organization_code: 'MEDCARE',
        username: 'sarah.pharm@medcare.test',
        password: 'password123',
      }
    );
    tokenStorage.setTokens('stale_access_token', login.data.refresh_token);

    const response = await apiClient.get<{ ok: boolean }>(
      '/protected-resource'
    );

    expect(response.data.ok).toBe(true);
    expect(tokenStorage.getAccessToken()).not.toBe('stale_access_token');
    expect(tokenStorage.getRefreshToken()).not.toBe(login.data.refresh_token);
  });

  it('ends the session when the refresh is rejected with 401', async () => {
    const sessionEndHandler = vi.fn();
    registerSessionEndHandler(sessionEndHandler);

    server.use(
      http.get('*/api/v1/protected-resource', unauthorized),
      http.post('*/api/v1/auth/refresh', () =>
        HttpResponse.json(
          errorEnvelope(
            'UNAUTHORIZED',
            'refresh token has already been consumed',
            'trace-refresh-401'
          ),
          { status: 401 }
        )
      )
    );

    tokenStorage.setTokens('stale_access_token', 'consumed_refresh_token');

    await expect(apiClient.get('/protected-resource')).rejects.toBeInstanceOf(
      ApiClientError
    );

    expect(sessionEndHandler).toHaveBeenCalledWith('expired', 'cloud');
    expect(tokenStorage.getAccessToken()).toBeNull();
    expect(tokenStorage.getRefreshToken()).toBeNull();
  });

  it('ends the session when the refresh is rejected with 409', async () => {
    const sessionEndHandler = vi.fn();
    registerSessionEndHandler(sessionEndHandler);

    server.use(
      http.get('*/api/v1/protected-resource', unauthorized),
      http.post('*/api/v1/auth/refresh', () =>
        HttpResponse.json(
          errorEnvelope(
            'CONFLICT',
            'refresh token family revoked',
            'trace-refresh-409'
          ),
          { status: 409 }
        )
      )
    );

    tokenStorage.setTokens('stale_access_token', 'revoked_refresh_token');

    await expect(apiClient.get('/protected-resource')).rejects.toBeInstanceOf(
      ApiClientError
    );

    expect(sessionEndHandler).toHaveBeenCalledWith('expired', 'cloud');
    expect(tokenStorage.getAccessToken()).toBeNull();
  });

  it('ends the session when /auth/refresh returns a malformed LoginResponse', async () => {
    const sessionEndHandler = vi.fn();
    registerSessionEndHandler(sessionEndHandler);

    server.use(
      http.get('*/api/v1/protected-resource', unauthorized),
      http.post('*/api/v1/auth/refresh', () =>
        HttpResponse.json({ access_token: 'only-token' }, { status: 200 })
      )
    );

    tokenStorage.setTokens('stale_access_token', 'valid_refresh_token');

    await expect(apiClient.get('/protected-resource')).rejects.toMatchObject({
      name: 'ApiClientError',
      code: 'UNAUTHORIZED',
      status: 401,
    });

    expect(sessionEndHandler).toHaveBeenCalledWith('expired', 'cloud');
    expect(tokenStorage.getAccessToken()).toBeNull();
  });

  it('ends the session when there is no refresh token left', async () => {
    const sessionEndHandler = vi.fn();
    registerSessionEndHandler(sessionEndHandler);

    server.use(http.get('*/api/v1/protected-resource', unauthorized));
    tokenStorage.setTokens('access-only', null);

    await expect(apiClient.get('/protected-resource')).rejects.toBeInstanceOf(
      ApiClientError
    );

    expect(sessionEndHandler).toHaveBeenCalledWith('expired', 'cloud');
  });

  it('never triggers token refresh or session-expired handling on 401 from POST /auth/logout', async () => {
    let refreshCalls = 0;
    const sessionEndHandler = vi.fn();
    registerSessionEndHandler(sessionEndHandler);

    server.use(
      http.post('*/api/v1/auth/logout', unauthorized),
      http.post('*/api/v1/auth/refresh', () => {
        refreshCalls += 1;
        return HttpResponse.json(authTokenPair);
      })
    );

    tokenStorage.setTokens('expired_access', 'valid_refresh');

    await expect(
      apiClient.post('/auth/logout', { refresh_token: 'valid_refresh' })
    ).rejects.toMatchObject({
      status: 401,
      code: 'UNAUTHORIZED',
    });

    expect(refreshCalls).toBe(0);
    expect(sessionEndHandler).not.toHaveBeenCalled();
  });

  it('never lets the refresh endpoint trigger a refresh loop', async () => {
    let refreshCalls = 0;
    const sessionEndHandler = vi.fn();
    registerSessionEndHandler(sessionEndHandler);

    server.use(
      http.post('*/api/v1/auth/refresh', () => {
        refreshCalls += 1;
        return HttpResponse.json(
          errorEnvelope(
            'UNAUTHORIZED',
            'refresh token consumed',
            'trace-refresh-loop'
          ),
          { status: 401 }
        );
      })
    );

    await expect(
      apiClient.post('/auth/refresh', {
        refresh_token: 'consumed_refresh_token',
      })
    ).rejects.toBeInstanceOf(ApiClientError);

    expect(refreshCalls).toBe(1);
    expect(sessionEndHandler).not.toHaveBeenCalled();
  });

  it('rejects a consumed refresh token through the mock server', async () => {
    await expect(
      apiClient.post('/auth/refresh', { refresh_token: 'expired' })
    ).rejects.toMatchObject({
      status: 401,
      code: 'UNAUTHORIZED',
      details: [],
    });
  });

  it('keeps the same Idempotency-Key when a mutating request is retried', async () => {
    const receivedKeys: Array<string | null> = [];

    server.use(
      http.post('*/api/v1/branches', ({ request }) => {
        receivedKeys.push(request.headers.get(IDEMPOTENCY_KEY_HEADER));

        const authorization = request.headers.get('Authorization');
        if (authorization === `Bearer ${ROTATED_ACCESS_TOKEN}`) {
          return HttpResponse.json({ branch_id: 'b-1' }, { status: 201 });
        }

        return unauthorized();
      }),
      http.post('*/api/v1/auth/refresh', () =>
        HttpResponse.json({
          ...authTokenPair,
          access_token: ROTATED_ACCESS_TOKEN,
          refresh_token: ROTATED_REFRESH_TOKEN,
        })
      )
    );

    tokenStorage.setTokens('stale_access_token', 'valid_refresh_token');

    const response = await apiClient.post<{ branch_id: string }>('/branches', {
      branch_code: 'MED-NEW',
      name: 'MedCare - New Branch',
    });

    expect(response.data.branch_id).toBe('b-1');
    expect(receivedKeys).toHaveLength(2);
    expect(receivedKeys[0]).not.toBeNull();
    expect(receivedKeys[0]).toBe(receivedKeys[1]);
  });

  it('does not trigger refresh, endExpiredSession, or Idempotency-Key on 401 from POST /branch-enrollment', async () => {
    let refreshCalls = 0;
    let receivedIdempotencyKey: string | null = 'not-checked';
    const sessionEndHandler = vi.fn();
    registerSessionEndHandler(sessionEndHandler);

    server.use(
      http.post('*/api/v1/branch-enrollment', ({ request }) => {
        receivedIdempotencyKey = request.headers.get(IDEMPOTENCY_KEY_HEADER);
        return HttpResponse.json(
          errorEnvelope(
            'UNAUTHORIZED',
            'Enrollment token is invalid or unrecognized.',
            'trace-enroll-401'
          ),
          { status: 401 }
        );
      }),
      http.post('*/api/v1/auth/refresh', () => {
        refreshCalls += 1;
        return HttpResponse.json(authTokenPair);
      })
    );

    tokenStorage.clearTokens();

    await expect(
      apiClient.post('/branch-enrollment', {
        token: 'bad-token',
      })
    ).rejects.toMatchObject({
      status: 401,
      code: 'UNAUTHORIZED',
      details: [],
    });

    expect(receivedIdempotencyKey).toBeNull();
    expect(refreshCalls).toBe(0);
    expect(sessionEndHandler).not.toHaveBeenCalled();
  });
});

describe('Stage 1 ApiErrorEnvelopeDto normalization and idempotency exemptions', () => {
  it('normalizes 500 INTERNAL_SERVER_ERROR envelopes into ApiClientError', async () => {
    server.use(
      http.get('*/api/v1/branches', () =>
        HttpResponse.json(
          errorEnvelope(
            'INTERNAL_SERVER_ERROR',
            'Unhandled backend failure.',
            'trace-500'
          ),
          { status: 500 }
        )
      )
    );

    await expect(apiClient.get('/branches')).rejects.toMatchObject({
      name: 'ApiClientError',
      code: 'INTERNAL_SERVER_ERROR',
      status: 500,
      details: [],
      trace_id: 'trace-500',
    });
  });

  it('exempts /auth/login, /auth/refresh, /auth/logout, and /branch-enrollment from Idempotency-Key while injecting on other mutations', async () => {
    const capturedHeaders: Record<string, string | null> = {};

    server.use(
      http.post('*/api/v1/auth/login', ({ request }) => {
        capturedHeaders.login = request.headers.get(IDEMPOTENCY_KEY_HEADER);
        return HttpResponse.json(authTokenPair, { status: 200 });
      }),
      http.post('*/api/v1/auth/refresh', ({ request }) => {
        capturedHeaders.refresh = request.headers.get(IDEMPOTENCY_KEY_HEADER);
        return HttpResponse.json(authTokenPair, { status: 200 });
      }),
      http.post('*/api/v1/auth/logout', ({ request }) => {
        capturedHeaders.logout = request.headers.get(IDEMPOTENCY_KEY_HEADER);
        return new HttpResponse(null, { status: 204 });
      }),
      http.post('*/api/v1/branch-enrollment', ({ request }) => {
        capturedHeaders.enrollment = request.headers.get(
          IDEMPOTENCY_KEY_HEADER
        );
        return HttpResponse.json({ branch_id: 'b-1' }, { status: 200 });
      }),
      http.post('*/api/v1/branches', ({ request }) => {
        capturedHeaders.branches = request.headers.get(IDEMPOTENCY_KEY_HEADER);
        return HttpResponse.json({ branch_id: 'b-1' }, { status: 201 });
      })
    );

    await apiClient.post('/auth/login', {
      organization_code: 'MEDCARE',
      username: 'sarah.pharm@medcare.test',
      password: 'password123',
    });
    await apiClient.post('/auth/refresh', {
      refresh_token: authTokenPair.refresh_token,
    });
    await apiClient.post('/auth/logout', {
      refresh_token: authTokenPair.refresh_token,
    });
    await apiClient.post('/branch-enrollment', { token: 'enroll-token' });
    await apiClient.post('/branches', { branch_code: 'MED-2', name: 'Two' });

    expect(capturedHeaders.login).toBeNull();
    expect(capturedHeaders.refresh).toBeNull();
    expect(capturedHeaders.logout).toBeNull();
    expect(capturedHeaders.enrollment).toBeNull();
    expect(capturedHeaders.branches).not.toBeNull();
  });
});

describe('non-JSON / HTML response protection', () => {
  it('rejects a 200 OK HTML fallback response instead of returning raw HTML string', async () => {
    server.use(
      http.get('*/api/v1/employees', () =>
        HttpResponse.html('<!doctype html><html><body>SPA</body></html>')
      )
    );

    await expect(apiClient.get('/employees')).rejects.toMatchObject({
      name: 'ApiClientError',
      code: 'INVALID_RESPONSE',
      status: 200,
    });
  });

  it('rejects a 200 OK non-empty plain text response as INVALID_RESPONSE', async () => {
    server.use(
      http.get('*/api/v1/branches', () => HttpResponse.text('unexpected text'))
    );

    await expect(apiClient.get('/branches')).rejects.toMatchObject({
      name: 'ApiClientError',
      code: 'INVALID_RESPONSE',
      status: 200,
    });
  });

  it('allows 204 No Content empty responses without raising INVALID_RESPONSE', async () => {
    server.use(
      http.post(
        '*/api/v1/users/user-1/revoke-sessions',
        () => new HttpResponse(null, { status: 204 })
      )
    );

    const response = await apiClient.post('/users/user-1/revoke-sessions');
    expect(response.status).toBe(204);
  });
});

describe('Stage 1 auth and canonical mock handlers', () => {
  it('rejects login requests missing organization_code with 422 VALIDATION_ERROR', async () => {
    await expect(
      apiClient.post('/auth/login', {
        organization_code: '',
        username: 'admin@medcare.test',
        password: 'password123',
      })
    ).rejects.toMatchObject({
      status: 422,
      code: 'VALIDATION_ERROR',
    });
  });

  it('rejects invalid credentials with 401 UNAUTHORIZED and details: []', async () => {
    await expect(
      apiClient.post('/auth/login', {
        organization_code: 'MEDCARE',
        username: 'admin@medcare.test',
        password: 'invalid',
      })
    ).rejects.toMatchObject({
      status: 401,
      code: 'UNAUTHORIZED',
      details: [],
    });
  });

  it('tracks rotated refresh tokens so reusing a rotated token fails with 401', async () => {
    const login = await apiClient.post<{ refresh_token: string }>(
      '/auth/login',
      {
        organization_code: 'MEDCARE',
        username: 'sarah.pharm@medcare.test',
        password: 'password123',
      }
    );
    const firstRotation = await apiClient.post<{
      access_token: string;
      refresh_token: string;
    }>('/auth/refresh', {
      refresh_token: login.data.refresh_token,
    });

    expect(firstRotation.data.refresh_token).not.toBe(login.data.refresh_token);

    await expect(
      apiClient.post('/auth/refresh', {
        refresh_token: login.data.refresh_token,
      })
    ).rejects.toMatchObject({
      status: 401,
      code: 'UNAUTHORIZED',
      details: [],
    });

    const secondRotation = await apiClient.post<{
      access_token: string;
      refresh_token: string;
    }>('/auth/refresh', {
      refresh_token: firstRotation.data.refresh_token,
    });
    expect(secondRotation.data.refresh_token).not.toBe(
      firstRotation.data.refresh_token
    );
  });

  it('enforces non-empty refresh_token on POST /auth/logout and serves GET /canonical/capabilities', async () => {
    await expect(
      apiClient.post('/auth/logout', { refresh_token: '' })
    ).rejects.toMatchObject({
      status: 422,
      code: 'VALIDATION_ERROR',
      details: [
        { field: 'refresh_token', issue: 'Refresh token is required.' },
      ],
    });

    const capsResponse = await apiClient.get<CanonicalCapabilitiesDto>(
      '/canonical/capabilities'
    );
    expect(capsResponse.data).toEqual({
      stage: 1,
      runtime_mode: 'Cloud',
      supported_reads: ['canonical.products', 'canonical.inventory'],
      supported_writes: [
        'canonical.configuration.products',
        'canonical.configuration.reorder_rules',
      ],
    });
  });
});

describe('W3C traceparent header injection (Audit #1)', () => {
  it('generates valid W3C traceparent headers and prevents all-zero traceId or spanId', () => {
    expect(createTraceparent()).toMatch(TRACEPARENT_PATTERN);

    const cryptoSpy = vi
      .spyOn(globalThis.crypto, 'getRandomValues')
      .mockImplementation(<T extends ArrayBufferView>(array: T): T => {
        const view = new Uint8Array(
          array.buffer,
          array.byteOffset,
          array.byteLength
        );
        view.fill(0);
        return array;
      });

    const zeroFallbackHeader = createTraceparent();
    expect(zeroFallbackHeader).toMatch(TRACEPARENT_PATTERN);
    expect(zeroFallbackHeader).toBe(
      `00-${'0'.repeat(30)}01-${'0'.repeat(14)}01-01`
    );
    cryptoSpy.mockRestore();
  });

  it('attaches valid traceparent headers on regular apiClient requests and /auth/refresh while preserving explicit caller headers', async () => {
    let regularTraceparent: string | null = null;
    let refreshTraceparent: string | null = null;
    let retryTraceparent: string | null = null;
    let customTraceparentEcho: string | null = null;

    server.use(
      http.get('*/api/v1/protected-trace-test', ({ request }) => {
        const authorization = request.headers.get('Authorization');
        if (authorization === `Bearer ${ROTATED_ACCESS_TOKEN}`) {
          retryTraceparent = request.headers.get('traceparent');
          return HttpResponse.json({ ok: true });
        }
        regularTraceparent = request.headers.get('traceparent');
        return unauthorized();
      }),
      http.post('*/api/v1/auth/refresh', ({ request }) => {
        refreshTraceparent = request.headers.get('traceparent');
        return HttpResponse.json({
          ...authTokenPair,
          access_token: ROTATED_ACCESS_TOKEN,
          refresh_token: ROTATED_REFRESH_TOKEN,
        });
      }),
      http.get('*/api/v1/custom-trace-test', ({ request }) => {
        customTraceparentEcho = request.headers.get('traceparent');
        return HttpResponse.json({ ok: true });
      })
    );

    tokenStorage.setTokens('stale_access_token', 'valid_refresh_token');

    await apiClient.get('/protected-trace-test');
    expect(regularTraceparent).toMatch(TRACEPARENT_PATTERN);
    expect(refreshTraceparent).toMatch(TRACEPARENT_PATTERN);
    expect(retryTraceparent).toMatch(TRACEPARENT_PATTERN);

    const callerHeader =
      '00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01';
    await apiClient.get('/custom-trace-test', {
      headers: { traceparent: callerHeader },
    });
    expect(customTraceparentEcho).toBe(callerHeader);
  });
});

describe('Transient refresh resilience & user sync (Audit #12)', () => {
  it('notifies registerSessionUserUpdatedHandler with normalized user after silent /auth/refresh', async () => {
    const userUpdatedHandler = vi.fn();
    registerSessionUserUpdatedHandler(userUpdatedHandler);

    server.use(
      http.get('*/api/v1/protected-resource', ({ request }) => {
        if (
          request.headers.get('Authorization') ===
          `Bearer ${ROTATED_ACCESS_TOKEN}`
        ) {
          return HttpResponse.json({ ok: true });
        }
        return unauthorized();
      }),
      http.post('*/api/v1/auth/refresh', () =>
        HttpResponse.json({
          ...authTokenPair,
          access_token: ROTATED_ACCESS_TOKEN,
          refresh_token: ROTATED_REFRESH_TOKEN,
        })
      )
    );

    tokenStorage.setTokens('stale_access_token', 'valid_refresh_token');

    await apiClient.get('/protected-resource');

    expect(userUpdatedHandler).toHaveBeenCalledTimes(1);
    expect(userUpdatedHandler).toHaveBeenCalledWith(
      expect.objectContaining({
        username: 'sarah.pharm@medcare.test',
        role: 'Pharmacist',
        branch_scope: 'ASSIGNED',
      })
    );
  });

  it('applies the client timeout to token rotation and retains the session on timeout', async () => {
    const refresh = vi
      .spyOn(axios, 'post')
      .mockRejectedValueOnce(new axios.AxiosError('Timeout', 'ECONNABORTED'));
    server.use(http.get('*/api/v1/protected-resource', unauthorized));
    tokenStorage.setTokens('stale', 'saved');
    await expect(apiClient.get('/protected-resource')).rejects.toThrow();
    expect(refresh).toHaveBeenCalledWith(
      expect.stringContaining('/auth/refresh'),
      { refresh_token: 'saved' },
      expect.objectContaining({ timeout: apiClient.defaults.timeout })
    );
    expect(tokenStorage.getRefreshToken()).toBe('saved');
  });

  it('preserves tokens and does not end session when /auth/refresh fails with a network error', async () => {
    const sessionEndHandler = vi.fn();
    registerSessionEndHandler(sessionEndHandler);

    server.use(
      http.get('*/api/v1/protected-resource', unauthorized),
      http.post('*/api/v1/auth/refresh', () => HttpResponse.error())
    );

    tokenStorage.setTokens('stale_access_token', 'preserved_refresh_token');

    await expect(apiClient.get('/protected-resource')).rejects.toThrow();

    expect(sessionEndHandler).not.toHaveBeenCalled();
    expect(tokenStorage.getAccessToken()).toBe('stale_access_token');
    expect(tokenStorage.getRefreshToken()).toBe('preserved_refresh_token');
  });

  it('preserves tokens and does not end session when /auth/refresh fails with 503', async () => {
    const sessionEndHandler = vi.fn();
    registerSessionEndHandler(sessionEndHandler);

    server.use(
      http.get('*/api/v1/protected-resource', unauthorized),
      http.post('*/api/v1/auth/refresh', () =>
        HttpResponse.json(
          errorEnvelope(
            'INTERNAL_SERVER_ERROR',
            'Auth service temporarily unavailable.',
            'trace-refresh-503'
          ),
          { status: 503 }
        )
      )
    );

    tokenStorage.setTokens('stale_access_token', 'preserved_refresh_token');

    await expect(apiClient.get('/protected-resource')).rejects.toMatchObject({
      name: 'ApiClientError',
      code: 'INTERNAL_SERVER_ERROR',
      status: 503,
      trace_id: 'trace-refresh-503',
    });

    expect(sessionEndHandler).not.toHaveBeenCalled();
    expect(tokenStorage.getAccessToken()).toBe('stale_access_token');
    expect(tokenStorage.getRefreshToken()).toBe('preserved_refresh_token');
  });
});

describe('MSW mandatory Idempotency-Key enforcement on branch mutations (Audit #9)', () => {
  it('returns 400 MALFORMED_REQUEST when calling POST /api/v1/branches/:id/enrollment-tokens via raw axios.post without Idempotency-Key', async () => {
    const baseUrl = apiClient.defaults.baseURL ?? 'http://localhost/api/v1';

    const response = await axios.post<unknown>(
      `${baseUrl}/branches/${MOCK_BRANCH_IDS.DOWNTOWN}/enrollment-tokens`,
      null,
      { validateStatus: () => true }
    );

    expect(response.status).toBe(400);
    expect(response.data).toEqual({
      error: {
        code: 'MALFORMED_REQUEST',
        message: 'The idempotency key is required.',
        details: [
          {
            field: 'Idempotency-Key',
            issue: 'The idempotency key is required.',
          },
        ],
        trace_id: expect.any(String),
      },
    });
  });

  it('replays enrollment tokens and distinguishes repeated from conflicting branch patches', async () => {
    const base =
      apiClient.defaults.baseURL + '/branches/' + MOCK_BRANCH_IDS.DOWNTOWN;
    const config = { headers: { 'Idempotency-Key': 'issue-once' } };
    const [first, replay] = await Promise.all([
      axios.post(base + '/enrollment-tokens', null, config),
      axios.post(base + '/enrollment-tokens', null, config),
    ]);
    expect(replay.status).toBe(201);
    expect(replay.data).toEqual(first.data);
    const patch = { name: 'Renamed', idempotency_key: 'patch-once' };
    const changed = await axios.patch(base, patch);
    const again = await axios.patch(
      base,
      { ...patch, idempotency_key: 'ignored' },
      { headers: { 'Idempotency-Key': 'patch-once' } }
    );
    expect(again.data).toEqual(changed.data);
    await expect(
      axios.patch(base, { ...patch, name: 'Different' })
    ).rejects.toMatchObject({
      response: {
        status: 409,
        data: { error: { code: 'IDEMPOTENCY_MISMATCH' } },
      },
    });
  });

  it('rejects blank or >100-char Idempotency-Key headers on POST /branches and PATCH /branches/:id with the contract status', async () => {
    const baseUrl = apiClient.defaults.baseURL ?? 'http://localhost/api/v1';

    const blankHeaderResponse = await axios.post<unknown>(
      `${baseUrl}/branches`,
      { branch_code: 'MED-TEST', name: 'Test Branch' },
      {
        headers: { 'Idempotency-Key': '   ' },
        validateStatus: () => true,
      }
    );
    expect(blankHeaderResponse.status).toBe(400);

    const oversizedHeaderResponse = await axios.patch<unknown>(
      `${baseUrl}/branches/${MOCK_BRANCH_IDS.DOWNTOWN}`,
      { name: 'Updated Branch' },
      {
        headers: { 'Idempotency-Key': 'k'.repeat(101) },
        validateStatus: () => true,
      }
    );
    expect(oversizedHeaderResponse.status).toBe(422);
  });
});

describe('Dual-node baseURL resolution, local-node transport rules & Retry-After extraction', () => {
  it('normalizeApiBaseUrl appends /api/v1 idempotently and strips trailing slashes', () => {
    expect(normalizeApiBaseUrl('http://localhost:5002')).toBe(
      'http://localhost:5002/api/v1'
    );
    expect(normalizeApiBaseUrl('http://localhost:5002/')).toBe(
      'http://localhost:5002/api/v1'
    );
    expect(normalizeApiBaseUrl('http://localhost:5002/api/v1/')).toBe(
      'http://localhost:5002/api/v1'
    );
    expect(normalizeApiBaseUrl('/api/v1/')).toBe('/api/v1');
    expect(normalizeApiBaseUrl('  ')).toBe('/api/v1');
  });

  it('resolveApiBaseUrl resolves cloud and branchLocal defaults and environment overrides', () => {
    expect(resolveApiBaseUrl('branchLocal')).toBe(
      'http://localhost:5002/api/v1'
    );

    vi.stubEnv('VITE_LOCAL_API_URL', 'http://127.0.0.1:6002/');
    expect(resolveApiBaseUrl('branchLocal')).toBe(
      'http://127.0.0.1:6002/api/v1'
    );

    vi.stubEnv('VITE_CLOUD_API_URL', 'https://cloud.medcare.test');
    expect(resolveApiBaseUrl('cloud')).toBe(
      'https://cloud.medcare.test/api/v1'
    );

    vi.stubEnv('VITE_CLOUD_API_URL', '');
    vi.stubEnv('VITE_API_BASE_URL', 'https://legacy.medcare.test/api/v1/');
    expect(resolveApiBaseUrl('cloud')).toBe(
      'https://legacy.medcare.test/api/v1'
    );

    vi.stubEnv('VITE_API_BASE_URL', '');
    vi.stubEnv('VITE_ENABLE_MSW', 'false');
    expect(resolveApiBaseUrl('cloud')).toBe('http://localhost:5001/api/v1');
  });

  it('routes requests and 401 refresh calls to the active node baseURL while preserving explicit per-request baseURL', async () => {
    let localStatusCalled = false;
    let localRefreshCalled = false;
    let customOverrideCalled = false;

    server.use(
      http.get('http://localhost:5002/api/v1/local-node/status', () => {
        localStatusCalled = true;
        return HttpResponse.json({
          runtime_mode: 'BranchLocal',
          is_enrolled: false,
          organization_id: null,
          branch_id: null,
          branch_code: null,
          branch_name: null,
          cloud_base_url: null,
          last_bootstrap_at: null,
          pending_outbox_count: 0,
        });
      }),
      http.get(
        'http://localhost:5002/api/v1/protected-local',
        ({ request }) => {
          if (
            request.headers.get('Authorization') ===
            `Bearer ${ROTATED_ACCESS_TOKEN}`
          ) {
            return HttpResponse.json({ ok: true });
          }
          return unauthorized();
        }
      ),
      http.post('http://localhost:5002/api/v1/auth/refresh', () => {
        localRefreshCalled = true;
        return HttpResponse.json({
          ...authTokenPair,
          access_token: ROTATED_ACCESS_TOKEN,
          refresh_token: ROTATED_REFRESH_TOKEN,
        });
      }),
      http.get('http://custom.local:7000/api/v1/ping', () => {
        customOverrideCalled = true;
        return HttpResponse.json({ pong: true });
      })
    );

    tokenStorage.setActiveNode('branchLocal');
    tokenStorage.setTokens(
      'stale_local_access',
      'valid_local_refresh',
      'branchLocal'
    );

    await apiClient.get('/local-node/status');
    expect(localStatusCalled).toBe(true);

    const protectedRes = await apiClient.get<{ ok: boolean }>(
      '/protected-local'
    );
    expect(protectedRes.data.ok).toBe(true);
    expect(localRefreshCalled).toBe(true);
    expect(tokenStorage.getAccessToken('branchLocal')).toBe(
      ROTATED_ACCESS_TOKEN
    );
    expect(tokenStorage.getAccessToken('cloud')).toBeNull();

    const customRes = await apiClient.get<{ pong: boolean }>('/ping', {
      baseURL: 'http://custom.local:7000/api/v1',
    });
    expect(customRes.data.pong).toBe(true);
    expect(customOverrideCalled).toBe(true);
  });

  it('bypasses 401 refresh on POST /local-node/activate and exempts local-node endpoints from Idempotency-Key', async () => {
    let refreshCalls = 0;
    const capturedIdempotency: Record<string, string | null> = {};
    const sessionEndHandler = vi.fn();
    registerSessionEndHandler(sessionEndHandler);

    server.use(
      http.post(
        'http://localhost:5002/api/v1/local-node/activate',
        ({ request }) => {
          capturedIdempotency.activate = request.headers.get(
            IDEMPOTENCY_KEY_HEADER
          );
          return HttpResponse.json(
            errorEnvelope(
              'UNAUTHORIZED',
              'Enrollment token is invalid or expired.',
              'trace-activate-401'
            ),
            { status: 401 }
          );
        }
      ),
      http.post(
        'http://localhost:5002/api/v1/local-node/sync-now',
        ({ request }) => {
          capturedIdempotency.syncNow = request.headers.get(
            IDEMPOTENCY_KEY_HEADER
          );
          return HttpResponse.json({
            executed: true,
            synced_operations_count: 0,
            conflict_halted: false,
            pull_pages_applied: 0,
            bootstrap_applied: false,
            had_transient_failure: false,
            pending_outbox_count: 0,
          });
        }
      ),
      http.post(
        'http://localhost:5002/api/v1/local-node/reset',
        ({ request }) => {
          capturedIdempotency.reset = request.headers.get(
            IDEMPOTENCY_KEY_HEADER
          );
          return HttpResponse.json({
            reset: true,
            is_enrolled: false,
            message: 'Reset completed.',
          });
        }
      ),
      http.post('http://localhost:5002/api/v1/auth/refresh', () => {
        refreshCalls += 1;
        return HttpResponse.json(authTokenPair);
      })
    );

    tokenStorage.setActiveNode('branchLocal');

    await expect(
      apiClient.post('/local-node/activate', { token: 'invalid-token' })
    ).rejects.toMatchObject({
      name: 'ApiClientError',
      status: 401,
      code: 'UNAUTHORIZED',
      trace_id: 'trace-activate-401',
    });

    await apiClient.post('/local-node/sync-now');
    await apiClient.post('/local-node/reset');

    expect(refreshCalls).toBe(0);
    expect(sessionEndHandler).not.toHaveBeenCalled();
    expect(capturedIdempotency.activate).toBeNull();
    expect(capturedIdempotency.syncNow).toBeNull();
    expect(capturedIdempotency.reset).toBeNull();
  });

  it('extracts retryAfterSeconds from Retry-After header, retry_after_seconds detail, and lockout_end timestamp', async () => {
    server.use(
      http.post('*/api/v1/auth/login', () =>
        HttpResponse.json(
          errorEnvelope('UNAUTHORIZED', 'Account locked.', 'trace-lock-hdr'),
          {
            status: 429,
            headers: { 'Retry-After': '120' },
          }
        )
      )
    );

    await expect(
      apiClient.post('/auth/login', {
        organization_code: 'MEDCARE',
        username: 'admin@medcare.test',
        password: 'wrong',
      })
    ).rejects.toMatchObject({
      name: 'ApiClientError',
      status: 429,
      retryAfterSeconds: 120,
    });

    server.use(
      http.post('*/api/v1/auth/login', () =>
        HttpResponse.json(
          {
            error: {
              code: 'UNAUTHORIZED',
              message: 'Account temporarily locked.',
              details: [{ field: 'retry_after_seconds', issue: '45' }],
              trace_id: 'trace-lock-detail',
            },
          },
          { status: 401 }
        )
      )
    );

    await expect(
      apiClient.post('/auth/login', {
        organization_code: 'MEDCARE',
        username: 'admin@medcare.test',
        password: 'wrong',
      })
    ).rejects.toMatchObject({
      name: 'ApiClientError',
      status: 401,
      retryAfterSeconds: 45,
    });

    const futureLockoutIso = new Date(Date.now() + 90_000).toISOString();
    server.use(
      http.post('*/api/v1/auth/login', () =>
        HttpResponse.json(
          {
            error: {
              code: 'UNAUTHORIZED',
              message: 'Locked until future timestamp.',
              details: [{ field: 'lockout_end', issue: futureLockoutIso }],
              trace_id: 'trace-lock-iso',
            },
          },
          { status: 401 }
        )
      )
    );

    let capturedError: unknown;
    try {
      await apiClient.post('/auth/login', {
        organization_code: 'MEDCARE',
        username: 'admin@medcare.test',
        password: 'wrong',
      });
    } catch (error: unknown) {
      capturedError = error;
    }

    expect(capturedError).toBeInstanceOf(ApiClientError);
    if (capturedError instanceof ApiClientError) {
      expect(capturedError.retryAfterSeconds).toBeGreaterThanOrEqual(85);
      expect(capturedError.retryAfterSeconds).toBeLessThanOrEqual(92);
    }
  });
});

it('does not expire an anonymous visitor or refresh a guest reset', async () => {
  const end = vi.fn();
  registerSessionEndHandler(end);
  tokenStorage.clearAllNodes();
  const refresh = vi.fn();
  server.use(
    http.post('*/api/v1/local-node/reset', unauthorized),
    http.post('*/api/v1/auth/refresh', () => {
      refresh();
      return unauthorized();
    })
  );
  await expect(apiClient.post('/local-node/reset')).rejects.toMatchObject({
    status: 401,
  });
  expect(end).not.toHaveBeenCalled();
  expect(refresh).not.toHaveBeenCalled();
});

it('does not replay a late local reset 401 against Cloud or end the Cloud session', async () => {
  const ended = vi.fn();
  registerSessionEndHandler(ended);
  tokenStorage.setTokens('cloud-access', 'cloud-refresh', 'cloud');
  tokenStorage.setTokens('local-access', 'local-refresh', 'branchLocal');
  tokenStorage.setActiveNode('branchLocal');
  let resets = 0;
  let refreshes = 0;
  server.use(
    http.post('*/api/v1/local-node/reset', () => {
      resets++;
      tokenStorage.setActiveNode('cloud');
      return unauthorized();
    }),
    http.post('*/api/v1/auth/refresh', () => {
      refreshes++;
      return unauthorized();
    })
  );
  await expect(apiClient.post('/local-node/reset')).rejects.toMatchObject({
    status: 401,
  });
  expect(resets).toBe(1);
  expect(refreshes).toBe(0);
  expect(ended).not.toHaveBeenCalled();
  expect(tokenStorage.getAccessToken('cloud')).toBe('cloud-access');
});
it('ignores rotation completed after a reset cleared the local session', async () => {
  tokenStorage.setActiveNode('branchLocal');
  tokenStorage.setTokens('local-access', 'local-refresh');
  const end = vi.fn();
  registerSessionEndHandler(end);
  server.use(
    http.get('*/api/v1/protected-resource', unauthorized),
    http.post('*/api/v1/auth/refresh', () => {
      tokenStorage.clearTokens('branchLocal');
      return HttpResponse.json(authTokenPair);
    })
  );
  await expect(apiClient.get('/protected-resource')).rejects.toMatchObject({
    response: { status: 401 },
  });
  expect(tokenStorage.getAccessToken('branchLocal')).toBeNull();
  expect(end).not.toHaveBeenCalled();
});
it('ends an expired local session once for simultaneous unauthorized requests', async () => {
  tokenStorage.setActiveNode('branchLocal');
  tokenStorage.setTokens('local-access', 'local-refresh');
  const end = vi.fn();
  registerSessionEndHandler(end);
  server.use(
    http.get('*/api/v1/protected-resource', unauthorized),
    http.post('*/api/v1/auth/refresh', unauthorized)
  );
  const results = await Promise.allSettled([
    apiClient.get('/protected-resource'),
    apiClient.get('/protected-resource'),
  ]);
  expect(results.every((result) => result.status === 'rejected')).toBe(true);
  expect(end).toHaveBeenCalledTimes(1);
});

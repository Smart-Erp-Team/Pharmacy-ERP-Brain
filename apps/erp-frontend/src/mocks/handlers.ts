/**
 * Pharmacy ERP — MSW Request Handlers (Stage 1 + Stage 2 POS)
 *
 * Mock Service Worker endpoints matching Stage 1 + Stage 2 contracts
 * (`contracts/FRONTEND.md` §§2–9).
 *
 * Backward-compatibility invariant:
 *  - Default `GET /api/v1/canonical/capabilities` returns Stage 1 Cloud
 *    (`stage: 1`, `runtime_mode: 'Cloud'`, 2 reads, 2 writes) when no override
 *    (`setMockCapabilities`, `sessionStorage['erp.msw.capabilities']`, or
 *    `VITE_MSW_STAGE`/`VITE_MSW_RUNTIME`) is active.
 */

import { http, HttpResponse } from 'msw';
import authTokenPair from '@contracts/fixtures/auth-token-pair.json';
import type {
  ErrorCode,
  NormalizedApiErrorDetail,
  NormalizedApiErrorEnvelope,
  NormalizedCurrentUser,
} from '../types/api';
import { branchHandlers } from './branchHandlers';
import { employeeHandlers } from './employeeHandlers';
import { inventoryHandlers } from './inventoryHandlers';
import {
  getMockLocalNodeState,
  localNodeHandlers,
  resetMockLocalNode,
  setMockLocalNodeState,
} from './localNodeHandlers';
import { productHandlers } from './productHandlers';
import { resetMockSales, salesHandlers } from './salesHandlers';
import {
  ADMIN_MOCK_USER,
  CAPABILITIES_SESSION_KEY,
  CASHIER_MOCK_USER,
  PHARMACIST_MOCK_USER,
  clearMockAuthSession,
  findBaseMockUserByUsername,
  getMockCapabilities,
  readMockAuthSession,
  resetMockCapabilities,
  resolveMockUserForCapabilities,
  setMockCapabilities,
  writeMockAuthSession,
  type MockCapabilitiesOverride,
} from './salesSeed';
import { userHandlers } from './userHandlers';

export {
  ADMIN_MOCK_USER,
  CAPABILITIES_SESSION_KEY,
  CASHIER_MOCK_USER,
  PHARMACIST_MOCK_USER,
  getMockCapabilities,
  getMockLocalNodeState,
  resetMockCapabilities,
  resetMockLocalNode,
  resetMockSales,
  setMockCapabilities,
  setMockLocalNodeState,
};
export type { MockCapabilitiesOverride };

const INVALID_CREDENTIALS_PASSWORD = 'invalid';

function issueTokens(baseUser: NormalizedCurrentUser) {
  const hydratedUser = resolveMockUserForCapabilities(
    baseUser,
    getMockCapabilities()
  );
  const pair = {
    ...authTokenPair,
    user: hydratedUser,
    access_token: 'mock-access-' + crypto.randomUUID(),
    refresh_token: 'mock-refresh-' + crypto.randomUUID(),
  };
  writeMockAuthSession({
    access_token: pair.access_token,
    refresh_token: pair.refresh_token,
    username: baseUser.username,
  });
  return pair;
}

export function resetMockAuth(): void {
  clearMockAuthSession();
}

const isRecord = (value: unknown): value is Record<string, unknown> =>
  typeof value === 'object' && value !== null && !Array.isArray(value);

const isNonEmptyString = (value: unknown): value is string =>
  typeof value === 'string' && value.trim().length > 0;

const createMockErrorEnvelope = (
  code: ErrorCode,
  message: string,
  traceId: string,
  details: NormalizedApiErrorDetail[] = []
): NormalizedApiErrorEnvelope => ({
  error: {
    code,
    message,
    details,
    trace_id: traceId,
  },
});

export const handlers = [
  // POST /api/v1/auth/login
  http.post('*/api/v1/auth/login', async ({ request }) => {
    const body: unknown = await request.json().catch(() => null);

    if (!isRecord(body)) {
      return HttpResponse.json(
        createMockErrorEnvelope(
          'MALFORMED_REQUEST',
          'Login request body must be a JSON object.',
          'mock-trace-malformed-login'
        ),
        { status: 400 }
      );
    }

    const details: NormalizedApiErrorDetail[] = [];
    if (!isNonEmptyString(body.organization_code)) {
      details.push({
        field: 'organization_code',
        issue: 'Organization code is required.',
      });
    }
    if (!isNonEmptyString(body.username)) {
      details.push({ field: 'username', issue: 'Username is required.' });
    }
    if (typeof body.password !== 'string' || body.password.length === 0) {
      details.push({ field: 'password', issue: 'Password is required.' });
    }

    if (details.length > 0) {
      return HttpResponse.json(
        createMockErrorEnvelope(
          'VALIDATION_ERROR',
          'Login request failed validation.',
          'mock-trace-login-validation',
          details
        ),
        { status: 422 }
      );
    }

    if (body.password === INVALID_CREDENTIALS_PASSWORD) {
      return HttpResponse.json(
        createMockErrorEnvelope(
          'UNAUTHORIZED',
          'Invalid organization code or credentials.',
          'mock-trace-invalid-credentials'
        ),
        { status: 401 }
      );
    }

    const rawUsername = typeof body.username === 'string' ? body.username : '';
    const baseUser = findBaseMockUserByUsername(rawUsername) ?? ADMIN_MOCK_USER;

    return HttpResponse.json(issueTokens(baseUser));
  }),

  // GET /api/v1/auth/me
  http.get('*/api/v1/auth/me', ({ request }) => {
    const session = readMockAuthSession();
    if (
      !session ||
      request.headers.get('Authorization') !== 'Bearer ' + session.access_token
    ) {
      return HttpResponse.json(
        createMockErrorEnvelope(
          'UNAUTHORIZED',
          'Session is no longer valid.',
          'mock-trace-auth-me'
        ),
        { status: 401 }
      );
    }
    return HttpResponse.json(
      resolveMockUserForCapabilities(session.baseUser, getMockCapabilities())
    );
  }),

  // POST /api/v1/auth/refresh
  // Refresh tokens rotate on every use: a consumed token is rejected with 401.
  http.post('*/api/v1/auth/refresh', async ({ request }) => {
    const body: unknown = await request.json().catch(() => null);

    const refreshToken =
      isRecord(body) && isNonEmptyString(body.refresh_token)
        ? body.refresh_token
        : null;

    const session = readMockAuthSession();
    if (!session || session.refresh_token !== refreshToken) {
      return HttpResponse.json(
        createMockErrorEnvelope(
          'UNAUTHORIZED',
          'Refresh token is invalid or has already been consumed.',
          'mock-trace-refresh-rejected'
        ),
        { status: 401 }
      );
    }

    return HttpResponse.json(issueTokens(session.baseUser));
  }),

  // POST /api/v1/auth/logout
  // Stage 1 requires non-empty `refresh_token`; Idempotency-Key is NOT required.
  http.post('*/api/v1/auth/logout', async ({ request }) => {
    const body: unknown = await request.json().catch(() => null);
    const refreshToken =
      isRecord(body) && isNonEmptyString(body.refresh_token)
        ? body.refresh_token
        : null;

    if (!refreshToken) {
      return HttpResponse.json(
        createMockErrorEnvelope(
          'VALIDATION_ERROR',
          'Logout request failed validation.',
          'mock-trace-logout-validation',
          [
            {
              field: 'refresh_token',
              issue: 'Refresh token is required.',
            },
          ]
        ),
        { status: 422 }
      );
    }

    if (readMockAuthSession()?.refresh_token === refreshToken) resetMockAuth();
    return new HttpResponse(null, { status: 204 });
  }),

  // GET /api/v1/canonical/capabilities
  http.get('*/api/v1/canonical/capabilities', () => {
    return HttpResponse.json(getMockCapabilities(), { status: 200 });
  }),

  ...branchHandlers,
  ...employeeHandlers,
  ...inventoryHandlers,
  ...localNodeHandlers,
  ...productHandlers,
  ...salesHandlers,
  ...userHandlers,
];

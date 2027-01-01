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
import {
  IDEMPOTENCY_KEY_HEADER,
  IDEMPOTENCY_KEY_MAX_LENGTH,
} from '../lib/api/idempotency';
import type {
  ErrorCode,
  NormalizedApiErrorDetail,
  NormalizedApiErrorEnvelope,
  NormalizedCurrentUser,
} from '../types/api';
import { brainHandlers, resetMockBrainState } from './brainHandlers';
import { branchHandlers } from './branchHandlers';
import {
  dashboardHandlers,
  resetMockDashboard,
  setMockDashboardOverviewOverride,
} from './dashboardHandlers';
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
  resetMockBrainState,
  resetMockCapabilities,
  resetMockDashboard,
  resetMockLocalNode,
  resetMockSales,
  setMockCapabilities,
  setMockDashboardOverviewOverride,
  setMockLocalNodeState,
};
export type { MockCapabilitiesOverride };

const INVALID_CREDENTIALS_PASSWORD = 'invalid';
const LOCKED_MOCK_USERNAME = 'locked.user';
const WRONG_CURRENT_PASSWORD = 'wrong-password';
const MAX_FAILED_LOGIN_ATTEMPTS = 5;
const LOGIN_LOCKOUT_SECONDS = 300;
const MIN_CHANGE_PASSWORD_LENGTH = 12;

const failedLoginAttempts = new Map<string, number>();
const activeLoginLockouts = new Map<string, number>();
const changePasswordIdempotency = new Map<string, string>();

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
  failedLoginAttempts.clear();
  activeLoginLockouts.clear();
  changePasswordIdempotency.clear();
}

const createMockLockoutResponse = (lockoutSeconds: number, traceId: string) => {
  const remainingSeconds = Math.max(1, Math.ceil(lockoutSeconds));
  const lockoutEndIso = new Date(
    Date.now() + remainingSeconds * 1000
  ).toISOString();

  return HttpResponse.json(
    createMockErrorEnvelope(
      'FORBIDDEN',
      'Account temporarily locked due to too many failed login attempts.',
      traceId,
      [
        { field: 'lockout_end', issue: lockoutEndIso },
        { field: 'retry_after_seconds', issue: String(remainingSeconds) },
      ]
    ),
    {
      status: 403,
      headers: {
        'Retry-After': String(remainingSeconds),
      },
    }
  );
};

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

    const rawUsername = typeof body.username === 'string' ? body.username : '';
    const normalizedUsername = rawUsername.trim().toLowerCase();

    if (normalizedUsername === LOCKED_MOCK_USERNAME) {
      return createMockLockoutResponse(
        LOGIN_LOCKOUT_SECONDS,
        'mock-trace-login-locked-user'
      );
    }

    const activeLockoutEndMs = activeLoginLockouts.get(normalizedUsername);
    if (activeLockoutEndMs !== undefined) {
      const remainingMs = activeLockoutEndMs - Date.now();
      if (remainingMs > 0) {
        return createMockLockoutResponse(
          Math.ceil(remainingMs / 1000),
          'mock-trace-login-lockout-active'
        );
      }
      activeLoginLockouts.delete(normalizedUsername);
      failedLoginAttempts.delete(normalizedUsername);
    }

    if (body.password === INVALID_CREDENTIALS_PASSWORD) {
      const attempts = (failedLoginAttempts.get(normalizedUsername) ?? 0) + 1;
      failedLoginAttempts.set(normalizedUsername, attempts);

      if (attempts >= MAX_FAILED_LOGIN_ATTEMPTS) {
        activeLoginLockouts.set(
          normalizedUsername,
          Date.now() + LOGIN_LOCKOUT_SECONDS * 1000
        );
        return createMockLockoutResponse(
          LOGIN_LOCKOUT_SECONDS,
          'mock-trace-login-lockout-triggered'
        );
      }

      return HttpResponse.json(
        createMockErrorEnvelope(
          'UNAUTHORIZED',
          'Invalid organization code or credentials.',
          'mock-trace-invalid-credentials'
        ),
        { status: 401 }
      );
    }

    failedLoginAttempts.delete(normalizedUsername);
    activeLoginLockouts.delete(normalizedUsername);
    const baseUser = findBaseMockUserByUsername(rawUsername) ?? ADMIN_MOCK_USER;

    return HttpResponse.json(issueTokens(baseUser));
  }),

  // POST /api/v1/auth/change-password
  http.post('*/api/v1/auth/change-password', async ({ request }) => {
    if (getMockCapabilities().runtime_mode === 'BranchLocal') {
      return HttpResponse.json(
        createMockErrorEnvelope(
          'NOT_FOUND',
          'Password changes are only available while connected to Cloud Hub.',
          'mock-trace-change-password-branch-local'
        ),
        { status: 404 }
      );
    }

    const session = readMockAuthSession();
    if (
      !session ||
      request.headers.get('Authorization') !== 'Bearer ' + session.access_token
    ) {
      return HttpResponse.json(
        createMockErrorEnvelope(
          'UNAUTHORIZED',
          'Session is no longer valid.',
          'mock-trace-change-password-unauthorized'
        ),
        { status: 401 }
      );
    }

    const body: unknown = await request.json().catch(() => null);
    if (!isRecord(body)) {
      return HttpResponse.json(
        createMockErrorEnvelope(
          'MALFORMED_REQUEST',
          'Change password request body must be a JSON object.',
          'mock-trace-change-password-malformed'
        ),
        { status: 400 }
      );
    }

    const headerKey = request.headers.get(IDEMPOTENCY_KEY_HEADER)?.trim() ?? '';
    const bodyKey =
      typeof body.idempotency_key === 'string'
        ? body.idempotency_key.trim()
        : '';
    const idempotencyKey = headerKey || bodyKey;

    if (!idempotencyKey) {
      return HttpResponse.json(
        createMockErrorEnvelope(
          'MALFORMED_REQUEST',
          'The idempotency key is required.',
          'mock-trace-change-password-missing-idempotency',
          [
            {
              field: IDEMPOTENCY_KEY_HEADER,
              issue: 'The idempotency key is required.',
            },
          ]
        ),
        { status: 400 }
      );
    }

    if (idempotencyKey.length > IDEMPOTENCY_KEY_MAX_LENGTH) {
      return HttpResponse.json(
        createMockErrorEnvelope(
          'VALIDATION_ERROR',
          'Idempotency key must be at most 100 characters.',
          'mock-trace-change-password-long-idempotency',
          [
            {
              field: 'idempotency_key',
              issue: 'Idempotency key must be at most 100 characters.',
            },
          ]
        ),
        { status: 422 }
      );
    }

    const currentPassword =
      typeof body.current_password === 'string' ? body.current_password : '';
    const newPassword =
      typeof body.new_password === 'string' ? body.new_password : '';

    const payloadSignature = JSON.stringify([currentPassword, newPassword]);
    const existingSignature = changePasswordIdempotency.get(idempotencyKey);
    if (existingSignature !== undefined) {
      if (existingSignature !== payloadSignature) {
        return HttpResponse.json(
          createMockErrorEnvelope(
            'IDEMPOTENCY_MISMATCH',
            'Idempotency key was already used with a different password change request.',
            'mock-trace-change-password-idempotency-mismatch'
          ),
          { status: 409 }
        );
      }
      return new HttpResponse(null, { status: 204 });
    }

    const details: NormalizedApiErrorDetail[] = [];
    if (currentPassword.length === 0) {
      details.push({
        field: 'current_password',
        issue: 'Current password is required.',
      });
    } else if (currentPassword === WRONG_CURRENT_PASSWORD) {
      details.push({
        field: 'current_password',
        issue: 'Current password is incorrect.',
      });
    }

    if (newPassword.length < MIN_CHANGE_PASSWORD_LENGTH) {
      details.push({
        field: 'new_password',
        issue: 'New password must be at least 12 characters.',
      });
    } else if (newPassword === currentPassword) {
      details.push({
        field: 'new_password',
        issue: 'New password must differ from current password.',
      });
    }

    if (details.length > 0) {
      return HttpResponse.json(
        createMockErrorEnvelope(
          'VALIDATION_ERROR',
          'Change password request failed validation.',
          'mock-trace-change-password-validation',
          details
        ),
        { status: 422 }
      );
    }

    changePasswordIdempotency.set(idempotencyKey, payloadSignature);
    return new HttpResponse(null, { status: 204 });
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

  ...brainHandlers,
  ...branchHandlers,
  ...dashboardHandlers,
  ...employeeHandlers,
  ...inventoryHandlers,
  ...localNodeHandlers,
  ...productHandlers,
  ...salesHandlers,
  ...userHandlers,
];

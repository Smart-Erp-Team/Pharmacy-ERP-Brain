import { afterAll, afterEach, beforeAll, describe, expect, it } from 'vitest';
import { http, HttpResponse } from 'msw';
import { setupServer } from 'msw/node';
import {
  handlers,
  resetMockAuth,
  resetMockCapabilities,
  setMockCapabilities,
} from '../mocks/handlers';
import { authService } from '../features/auth/api/authService';
import { ApiClientError } from '../lib/api/client';
import { IDEMPOTENCY_KEY_HEADER } from '../lib/api/idempotency';
import { tokenStorage } from '../lib/auth/tokenStorage';

const server = setupServer(...handlers);

beforeAll(() => server.listen());
afterEach(() => {
  server.resetHandlers();
  resetMockAuth();
  resetMockCapabilities();
  tokenStorage.clearAllNodes();
  tokenStorage.resetActiveNode();
});
afterAll(() => server.close());

describe('authService & MSW integration (Stage 1)', () => {
  it('login() authenticates, returns normalized LoginResponse, and persists tokens + organizationCode', async () => {
    const result = await authService.login({
      organization_code: ' MEDCARE ',
      username: 'sarah.pharm@medcare.test',
      password: 'password123',
    });

    expect(result.access_token).toBeDefined();
    expect(result.token_type).toBe('Bearer');
    expect(result.user.username).toBe('sarah.pharm@medcare.test');
    expect(result.user.role).toBe('Pharmacist');
    expect(tokenStorage.getAccessToken()).toBe(result.access_token);
    expect(tokenStorage.getRefreshToken()).toBe(result.refresh_token);
    expect(tokenStorage.getOrganizationCode()).toBe('MEDCARE');
  });

  it('getCurrentUser() retrieves flat Stage 1 CurrentUserDto fixture', async () => {
    await authService.login({
      organization_code: 'MEDCARE',
      username: 'admin@medcare.test',
      password: 'password123',
    });
    const ctx = await authService.getCurrentUser();

    expect(ctx.username).toBe('admin@medcare.test');
    expect(ctx.role).toBe('Admin');
    expect(ctx.branch_scope).toBe('ALL');
    expect(ctx.runtime_mode).toBe('Cloud');
    expect(ctx.scopes).toContain('user:admin');
  });

  it('logout() omits network call when refresh token is missing and clears storage', async () => {
    let logoutRequests = 0;
    server.use(
      http.post('*/api/v1/auth/logout', () => {
        logoutRequests += 1;
        return new HttpResponse(null, { status: 204 });
      })
    );

    tokenStorage.setTokens('sample_access');
    tokenStorage.setOrganizationCode('MEDCARE');

    await authService.logout();

    expect(logoutRequests).toBe(0);
    expect(tokenStorage.getAccessToken()).toBeNull();
    expect(tokenStorage.getRefreshToken()).toBeNull();
    expect(tokenStorage.getOrganizationCode()).toBeNull();
  });

  it('logout() sends { refresh_token } without Idempotency-Key when refresh token is present and clears storage', async () => {
    let receivedBody: unknown = null;
    let receivedIdempotencyKey: string | null = 'unexpected';

    server.use(
      http.post('*/api/v1/auth/logout', async ({ request }) => {
        receivedIdempotencyKey = request.headers.get(IDEMPOTENCY_KEY_HEADER);
        receivedBody = await request.json();
        return new HttpResponse(null, { status: 204 });
      })
    );

    tokenStorage.setTokens('sample_access', 'sample_refresh');
    tokenStorage.setOrganizationCode('MEDCARE');

    await authService.logout();

    expect(receivedIdempotencyKey).toBeNull();
    expect(receivedBody).toEqual({ refresh_token: 'sample_refresh' });
    expect(tokenStorage.getAccessToken()).toBeNull();
    expect(tokenStorage.getRefreshToken()).toBeNull();
    expect(tokenStorage.getOrganizationCode()).toBeNull();
  });

  it('logout(targetNode) targets and clears only the explicit node even when activeNode differs', async () => {
    let receivedBody: unknown = null;
    server.use(
      http.post('*/api/v1/auth/logout', async ({ request }) => {
        receivedBody = await request.json();
        return new HttpResponse(null, { status: 204 });
      })
    );

    tokenStorage.setTokens('cloud_access', 'cloud_refresh', 'cloud');
    tokenStorage.setTokens('local_access', 'local_refresh', 'branchLocal');
    tokenStorage.setActiveNode('branchLocal');

    await authService.logout('cloud');

    expect(receivedBody).toEqual({ refresh_token: 'cloud_refresh' });
    expect(tokenStorage.getAccessToken('cloud')).toBeNull();
    expect(tokenStorage.getRefreshToken('cloud')).toBeNull();
    expect(tokenStorage.getAccessToken('branchLocal')).toBe('local_access');
    expect(tokenStorage.getRefreshToken('branchLocal')).toBe('local_refresh');
  });

  it('tokenStorage persists per-node tokens + organizationCode to sessionStorage and clears only the targeted node', () => {
    tokenStorage.setTokens('cloud_access_token', 'cloud_refresh_token');
    tokenStorage.setOrganizationCode('MEDCARE');

    expect(tokenStorage.getActiveNode()).toBe('cloud');
    expect(tokenStorage.getAccessToken()).toBe('cloud_access_token');
    expect(tokenStorage.getRefreshToken()).toBe('cloud_refresh_token');
    expect(tokenStorage.getOrganizationCode()).toBe('MEDCARE');

    if (typeof window !== 'undefined' && window.sessionStorage) {
      expect(window.sessionStorage.getItem('erp_cloud_access_token')).toBe(
        'cloud_access_token'
      );
      expect(window.sessionStorage.getItem('erp_cloud_refresh_token')).toBe(
        'cloud_refresh_token'
      );
      expect(window.sessionStorage.getItem('erp_cloud_organization_code')).toBe(
        'MEDCARE'
      );
    }

    tokenStorage.setTokens(
      'local_access_token',
      'local_refresh_token',
      'branchLocal'
    );
    tokenStorage.setOrganizationCode('MEDCARE-LOCAL', 'branchLocal');

    expect(tokenStorage.getAccessToken('branchLocal')).toBe(
      'local_access_token'
    );
    expect(tokenStorage.getRefreshToken('branchLocal')).toBe(
      'local_refresh_token'
    );
    expect(tokenStorage.getOrganizationCode('branchLocal')).toBe(
      'MEDCARE-LOCAL'
    );

    if (typeof window !== 'undefined' && window.sessionStorage) {
      expect(
        window.sessionStorage.getItem('erp_branch_local_access_token')
      ).toBe('local_access_token');
      expect(
        window.sessionStorage.getItem('erp_branch_local_refresh_token')
      ).toBe('local_refresh_token');
      expect(
        window.sessionStorage.getItem('erp_branch_local_organization_code')
      ).toBe('MEDCARE-LOCAL');
    }

    // Clearing cloud leaves branchLocal tokens intact
    tokenStorage.clearTokens('cloud');
    expect(tokenStorage.getAccessToken('cloud')).toBeNull();
    expect(tokenStorage.getRefreshToken('cloud')).toBeNull();
    expect(tokenStorage.getOrganizationCode('cloud')).toBeNull();
    expect(tokenStorage.getAccessToken('branchLocal')).toBe(
      'local_access_token'
    );
    expect(tokenStorage.getRefreshToken('branchLocal')).toBe(
      'local_refresh_token'
    );
    expect(tokenStorage.getOrganizationCode('branchLocal')).toBe(
      'MEDCARE-LOCAL'
    );

    // Switching activeNode reads branchLocal by default and persists active node preference
    tokenStorage.setActiveNode('branchLocal');
    expect(tokenStorage.getActiveNode()).toBe('branchLocal');
    expect(tokenStorage.getAccessToken()).toBe('local_access_token');

    if (typeof window !== 'undefined' && window.localStorage) {
      expect(window.localStorage.getItem('erp_active_node')).toBe(
        'branchLocal'
      );
    }

    tokenStorage.clearAllNodes();
    expect(tokenStorage.getAccessToken('cloud')).toBeNull();
    expect(tokenStorage.getAccessToken('branchLocal')).toBeNull();

    tokenStorage.resetActiveNode();
    expect(tokenStorage.getActiveNode()).toBe('cloud');
  });

  it('falls back to legacy erp_access_token keys for cloud reads and clears legacy keys on clearTokens("cloud")', () => {
    if (typeof window === 'undefined' || !window.sessionStorage) {
      return;
    }

    window.sessionStorage.setItem('erp_access_token', 'legacy_cloud_access');
    window.sessionStorage.setItem('erp_refresh_token', 'legacy_cloud_refresh');
    window.sessionStorage.setItem('erp_organization_code', 'LEGACY_ORG');

    expect(tokenStorage.getAccessToken('cloud')).toBe('legacy_cloud_access');
    expect(tokenStorage.getRefreshToken('cloud')).toBe('legacy_cloud_refresh');
    expect(tokenStorage.getOrganizationCode('cloud')).toBe('LEGACY_ORG');
    // branchLocal never reads legacy cloud keys
    expect(tokenStorage.getAccessToken('branchLocal')).toBeNull();

    tokenStorage.clearTokens('cloud');
    expect(tokenStorage.getAccessToken('cloud')).toBeNull();
    expect(window.sessionStorage.getItem('erp_access_token')).toBeNull();
    expect(window.sessionStorage.getItem('erp_refresh_token')).toBeNull();
    expect(window.sessionStorage.getItem('erp_organization_code')).toBeNull();
  });

  it('changePassword() sends Idempotency-Key and resolves on 204 No Content', async () => {
    let capturedKey: string | null = null;
    server.use(
      http.post('*/api/v1/auth/change-password', ({ request }) => {
        capturedKey = request.headers.get(IDEMPOTENCY_KEY_HEADER);
        return new HttpResponse(null, { status: 204 });
      })
    );

    await authService.login({
      organization_code: 'MEDCARE',
      username: 'admin@medcare.test',
      password: 'CurrentPassword123!',
    });

    await authService.changePassword(
      {
        current_password: 'CurrentPassword123!',
        new_password: 'NewSecurePassword456!',
      },
      { idempotencyKey: 'change-pw-key-001' }
    );

    expect(capturedKey).toBe('change-pw-key-001');
  });

  it('changePassword() enforces idempotency replay/mismatch, 422 validation, and BranchLocal 404 in MSW', async () => {
    await authService.login({
      organization_code: 'MEDCARE',
      username: 'admin@medcare.test',
      password: 'CurrentPassword123!',
    });

    await expect(
      authService.changePassword({
        current_password: 'wrong-password',
        new_password: 'NewSecurePassword456!',
      })
    ).rejects.toMatchObject({
      status: 422,
      code: 'VALIDATION_ERROR',
      details: [
        {
          field: 'current_password',
          issue: 'Current password is incorrect.',
        },
      ],
    });

    await authService.changePassword(
      {
        current_password: 'CurrentPassword123!',
        new_password: 'NewSecurePassword456!',
      },
      { idempotencyKey: 'change-pw-key-002' }
    );

    // Same key with different payload produces 409 IDEMPOTENCY_MISMATCH
    await expect(
      authService.changePassword(
        {
          current_password: 'CurrentPassword123!',
          new_password: 'AnotherPassword789!',
        },
        { idempotencyKey: 'change-pw-key-002' }
      )
    ).rejects.toMatchObject({
      status: 409,
      code: 'IDEMPOTENCY_MISMATCH',
    });

    // BranchLocal returns 404 NOT_FOUND
    setMockCapabilities({ stage: 2, runtime_mode: 'BranchLocal' });
    await expect(
      authService.changePassword({
        current_password: 'CurrentPassword123!',
        new_password: 'ThirdPassword000!',
      })
    ).rejects.toMatchObject({
      status: 404,
      code: 'NOT_FOUND',
    });
  });

  it('login() returns 401 on invalid attempts 1..4 and 403 lockout with Retry-After: 300 on the 5th attempt', async () => {
    for (let attempt = 1; attempt <= 4; attempt += 1) {
      await expect(
        authService.login({
          organization_code: 'MEDCARE',
          username: 'sarah.pharm@medcare.test',
          password: 'invalid',
        })
      ).rejects.toMatchObject({
        status: 401,
        code: 'UNAUTHORIZED',
      });
    }

    let fifthError: unknown = null;
    try {
      await authService.login({
        organization_code: 'MEDCARE',
        username: 'sarah.pharm@medcare.test',
        password: 'invalid',
      });
    } catch (error: unknown) {
      fifthError = error;
    }

    expect(fifthError).toBeInstanceOf(ApiClientError);
    expect(fifthError).toMatchObject({
      status: 403,
      code: 'FORBIDDEN',
      retryAfterSeconds: 300,
    });
  });
});

/** @vitest-environment jsdom */
import {
  afterAll,
  beforeAll,
  beforeEach,
  describe,
  expect,
  it,
  vi,
} from 'vitest';
import { http, HttpResponse } from 'msw';
import { setupServer } from 'msw/node';
import authTokenPairFixture from '@contracts/fixtures/auth-token-pair.json';
import currentUserContextFixture from '@contracts/fixtures/current-user-context.json';
import { registerSessionUserUpdatedHandler } from '../lib/auth/sessionEvents';
import { authService } from '../features/auth/api/authService';
import { handlers, resetMockAuth } from '../mocks/handlers';
import { apiClient, syncApiClientBaseUrl } from '../lib/api/client';
import { IDEMPOTENCY_KEY_HEADER } from '../lib/api/idempotency';
import { normalizeCurrentUser } from '../lib/api/normalizers';
import { posSessionStorage } from '../lib/api/posSessionStorage';
import { tokenStorage } from '../lib/auth/tokenStorage';
import { queryClient } from '../lib/queryClient';
import { useAuthStore } from '../stores/authStore';
import { useCartStore, type CartItem } from '../stores/cartStore';

const server = setupServer(...handlers);

beforeAll(() => server.listen());
afterAll(() => server.close());

beforeEach(() => {
  server.resetHandlers();
  window.sessionStorage.clear();
  window.localStorage.clear();
  resetMockAuth();
  tokenStorage.clearAllNodes();
  tokenStorage.resetActiveNode();
  syncApiClientBaseUrl('cloud');
  queryClient.clear();
  posSessionStorage.clearAllPosSessionStorage();
  useCartStore.setState({
    userId: null,
    branchId: null,
    items: [],
  });
  useAuthStore.setState({
    activeNode: 'cloud',
    currentUser: null,
    organizationCode: null,
    activeBranchId: null,
    isAuthenticated: false,
    isInitializing: true,
    initError: null,
  });
});

describe('authStore (Stage 1)', () => {
  it('initialize() sets isAuthenticated: false and organizationCode: null when no token is present', async () => {
    await useAuthStore.getState().initialize();

    const state = useAuthStore.getState();
    expect(state.isInitializing).toBe(false);
    expect(state.isAuthenticated).toBe(false);
    expect(state.currentUser).toBeNull();
    expect(state.organizationCode).toBeNull();
  });

  it('login() authenticates, fetches flat CurrentUserDto, and persists organizationCode', async () => {
    await useAuthStore.getState().login({
      organization_code: 'MEDCARE',
      username: 'admin@medcare.test',
      password: 'password123',
    });

    const state = useAuthStore.getState();
    expect(state.isInitializing).toBe(false);
    expect(state.isAuthenticated).toBe(true);
    expect(state.organizationCode).toBe('MEDCARE');
    expect(state.activeBranchId).toBeNull();
    expect(state.currentUser).not.toBeNull();
    expect(state.currentUser?.username).toBe('admin@medcare.test');
    expect(state.currentUser?.role).toBe('Admin');
    expect(state.currentUser?.runtime_mode).toBe('Cloud');
    expect(tokenStorage.getAccessToken()).toBeDefined();
    expect(tokenStorage.getOrganizationCode()).toBe('MEDCARE');
  });

  it('initialize() restores session and organizationCode when valid token exists in storage', async () => {
    await authService.login({
      organization_code: 'MEDCARE',
      username: 'admin@medcare.test',
      password: 'password123',
    });

    await useAuthStore.getState().initialize();

    const state = useAuthStore.getState();
    expect(state.isInitializing).toBe(false);
    expect(state.isAuthenticated).toBe(true);
    expect(state.organizationCode).toBe('MEDCARE');
    expect(state.currentUser?.username).toBe('admin@medcare.test');
    expect(state.currentUser?.role).toBe('Admin');
  });

  it('logout() sends { refresh_token } without Idempotency-Key, resets store state, and clears tokens + organizationCode', async () => {
    let receivedBody: unknown = null;
    let receivedIdempotencyKey: string | null = 'unexpected';

    server.use(
      http.post('*/api/v1/auth/logout', async ({ request }) => {
        receivedIdempotencyKey = request.headers.get(IDEMPOTENCY_KEY_HEADER);
        receivedBody = await request.json();
        return new HttpResponse(null, { status: 204 });
      })
    );

    tokenStorage.setTokens('test_token', 'test_refresh_token');
    tokenStorage.setOrganizationCode('MEDCARE');
    useAuthStore.setState({
      currentUser: normalizeCurrentUser(currentUserContextFixture),
      organizationCode: 'MEDCARE',
      isAuthenticated: true,
      isInitializing: false,
    });

    await useAuthStore.getState().logout();

    const state = useAuthStore.getState();
    expect(receivedIdempotencyKey).toBeNull();
    expect(receivedBody).toEqual({ refresh_token: 'test_refresh_token' });
    expect(state.isAuthenticated).toBe(false);
    expect(state.currentUser).toBeNull();
    expect(state.organizationCode).toBeNull();
    expect(state.activeBranchId).toBeNull();
    expect(tokenStorage.getAccessToken()).toBeNull();
    expect(tokenStorage.getRefreshToken()).toBeNull();
    expect(tokenStorage.getOrganizationCode()).toBeNull();
  });

  it('resetSession() clears store state, tokens, and organizationCode without making an API call', () => {
    tokenStorage.setTokens('test_token', 'test_refresh_token');
    tokenStorage.setOrganizationCode('MEDCARE');
    useAuthStore.setState({
      currentUser: normalizeCurrentUser(currentUserContextFixture),
      organizationCode: 'MEDCARE',
      activeBranchId: '11111111-2222-4111-8111-000000000001',
      isAuthenticated: true,
      isInitializing: false,
    });

    useAuthStore.getState().resetSession();

    const state = useAuthStore.getState();
    expect(state.isAuthenticated).toBe(false);
    expect(state.isInitializing).toBe(false);
    expect(state.currentUser).toBeNull();
    expect(state.organizationCode).toBeNull();
    expect(state.activeBranchId).toBeNull();
    expect(tokenStorage.getAccessToken()).toBeNull();
    expect(tokenStorage.getRefreshToken()).toBeNull();
    expect(tokenStorage.getOrganizationCode()).toBeNull();
  });

  it('login() preserves issued tokens and retries hydration after a temporary failure', async () => {
    server.use(
      http.get('*/api/v1/auth/me', () =>
        HttpResponse.json(
          {
            error: {
              code: 'INTERNAL_SERVER_ERROR',
              message: 'User context unavailable',
              details: [],
              trace_id: 'mock-trace-auth-me-500',
            },
          },
          { status: 500 }
        )
      )
    );

    await expect(
      useAuthStore.getState().login({
        organization_code: 'MEDCARE',
        username: 'admin@medcare.test',
        password: 'password123',
      })
    ).rejects.toThrow();

    const state = useAuthStore.getState();
    expect(state.isAuthenticated).toBe(false);
    expect(state.currentUser).toBeNull();
    expect(state.organizationCode).toBeNull();
    expect(tokenStorage.getAccessToken()).toBeTruthy();
    expect(tokenStorage.getRefreshToken()).toBeTruthy();
    expect(tokenStorage.getOrganizationCode()).toBe('MEDCARE');
    expect(state.initError).toBeTruthy();
    server.resetHandlers();
    await useAuthStore.getState().initialize();
    expect(useAuthStore.getState().currentUser?.role).toBe('Admin');
  });

  it('session-bound MSW auth returns Pharmacist from both /auth/login and /auth/me for sarah.pharm@medcare.test and Admin for admin@medcare.test', async () => {
    const pharmLogin = await authService.login({
      organization_code: 'MEDCARE',
      username: 'sarah.pharm@medcare.test',
      password: 'password123',
    });
    expect(pharmLogin.user.username).toBe('sarah.pharm@medcare.test');
    expect(pharmLogin.user.role).toBe('Pharmacist');

    await useAuthStore.getState().initialize();
    const pharmState = useAuthStore.getState();
    expect(pharmState.isAuthenticated).toBe(true);
    expect(pharmState.currentUser?.username).toBe('sarah.pharm@medcare.test');
    expect(pharmState.currentUser?.role).toBe('Pharmacist');
    expect(pharmState.activeBranchId).toBe(
      '11111111-2222-4111-8111-000000000001'
    );

    const adminLogin = await authService.login({
      organization_code: 'MEDCARE',
      username: 'admin@medcare.test',
      password: 'password123',
    });
    expect(adminLogin.user.username).toBe('admin@medcare.test');
    expect(adminLogin.user.role).toBe('Admin');

    await useAuthStore.getState().initialize();
    const adminState = useAuthStore.getState();
    expect(adminState.isAuthenticated).toBe(true);
    expect(adminState.currentUser?.username).toBe('admin@medcare.test');
    expect(adminState.currentUser?.role).toBe('Admin');
    expect(adminState.activeBranchId).toBeNull();
  });

  it('initialize() preserves tokens and sets initError on network error or 503, and clears tokens on 401 or 403', async () => {
    tokenStorage.setTokens('saved_access', 'saved_refresh');
    tokenStorage.setOrganizationCode('MEDCARE');

    server.use(http.get('*/api/v1/auth/me', () => HttpResponse.error()));
    await useAuthStore.getState().initialize();

    let state = useAuthStore.getState();
    expect(state.isInitializing).toBe(false);
    expect(state.isAuthenticated).toBe(false);
    expect(state.initError).toBe(
      'Could not reach the server. Check your connection and try again.'
    );
    expect(tokenStorage.getAccessToken()).toBe('saved_access');
    expect(tokenStorage.getRefreshToken()).toBe('saved_refresh');

    server.use(
      http.get('*/api/v1/auth/me', () =>
        HttpResponse.json(
          {
            error: {
              code: 'INTERNAL_SERVER_ERROR',
              message: 'Gateway 503 outage',
              details: [],
              trace_id: 'trace-me-503',
            },
          },
          { status: 503 }
        )
      )
    );
    await useAuthStore.getState().initialize();

    state = useAuthStore.getState();
    expect(state.isInitializing).toBe(false);
    expect(state.isAuthenticated).toBe(false);
    expect(state.initError).toBe('Gateway 503 outage');
    expect(state.initSupportRef).toBe('trace-me-503');
    expect(tokenStorage.getAccessToken()).toBe('saved_access');
    expect(tokenStorage.getRefreshToken()).toBe('saved_refresh');

    server.use(
      http.get('*/api/v1/auth/me', () =>
        HttpResponse.json(
          {
            error: {
              code: 'FORBIDDEN',
              message: 'Account disabled',
              details: [],
              trace_id: 'trace-me-403',
            },
          },
          { status: 403 }
        )
      )
    );
    await useAuthStore.getState().initialize();

    state = useAuthStore.getState();
    expect(state.isInitializing).toBe(false);
    expect(state.isAuthenticated).toBe(false);
    expect(state.initError).toBeNull();
    expect(state.initSupportRef).toBeUndefined();
    expect(tokenStorage.getAccessToken()).toBeNull();
    expect(tokenStorage.getRefreshToken()).toBeNull();

    tokenStorage.setTokens('expired_access');
    server.use(
      http.get('*/api/v1/auth/me', () =>
        HttpResponse.json(
          {
            error: {
              code: 'UNAUTHORIZED',
              message: 'Invalid token',
              details: [],
              trace_id: 'trace-me-401',
            },
          },
          { status: 401 }
        )
      )
    );
    await useAuthStore.getState().initialize();

    state = useAuthStore.getState();
    expect(state.isInitializing).toBe(false);
    expect(state.isAuthenticated).toBe(false);
    expect(state.initError).toBeNull();
    expect(tokenStorage.getAccessToken()).toBeNull();
  });

  it('syncCurrentUser() updates currentUser and reconciles activeBranchId for ASSIGNED and ALL scopes', () => {
    const branchA = '11111111-2222-4111-8111-000000000001';
    const branchB = '11111111-2222-4111-8111-000000000002';
    const pharmacist = normalizeCurrentUser(authTokenPairFixture.user);
    const admin = normalizeCurrentUser(currentUserContextFixture);

    useAuthStore.setState({
      currentUser: admin,
      activeBranchId: branchB,
      isAuthenticated: true,
      isInitializing: false,
      initError: null,
    });

    // ASSIGNED user without branchB reconciles activeBranchId to branchA (branch_ids[0])
    useAuthStore.getState().syncCurrentUser({
      ...pharmacist,
      branch_scope: 'ASSIGNED',
      branch_ids: [branchA],
    });
    expect(useAuthStore.getState().currentUser?.role).toBe('Pharmacist');
    expect(useAuthStore.getState().activeBranchId).toBe(branchA);

    // ASSIGNED user where activeBranchId IS in branch_ids preserves activeBranchId
    useAuthStore.setState({ activeBranchId: branchB });
    useAuthStore.getState().syncCurrentUser({
      ...pharmacist,
      branch_scope: 'ASSIGNED',
      branch_ids: [branchA, branchB],
    });
    expect(useAuthStore.getState().activeBranchId).toBe(branchB);

    // ALL scope user keeps current activeBranchId as-is
    useAuthStore.getState().syncCurrentUser(admin);
    expect(useAuthStore.getState().currentUser?.role).toBe('Admin');
    expect(useAuthStore.getState().activeBranchId).toBe(branchB);
  });

  it('login() deduplicates concurrent calls so only one POST /api/v1/auth/login and one GET /api/v1/auth/me fire, and clears guard after completion', async () => {
    const creds = {
      organization_code: 'MEDCARE',
      username: 'admin@medcare.test',
      password: 'password123',
    };
    let resolveLogin!: () => void;
    const loginGate = new Promise<void>((resolve) => {
      resolveLogin = resolve;
    });
    let loginCalls = 0;
    let meCalls = 0;

    server.use(
      http.post('*/api/v1/auth/login', async () => {
        loginCalls += 1;
        if (loginCalls === 1) {
          await loginGate;
        }
        return HttpResponse.json({
          ...authTokenPairFixture,
          user: currentUserContextFixture,
        });
      }),
      http.get('*/api/v1/auth/me', () => {
        meCalls += 1;
        return HttpResponse.json(currentUserContextFixture);
      }),
      http.post(
        '*/api/v1/auth/logout',
        () => new HttpResponse(null, { status: 204 })
      )
    );

    const firstCall = useAuthStore.getState().login(creds);
    const secondCall = useAuthStore.getState().login(creds);

    await vi.waitFor(() => expect(loginCalls).toBe(1));
    expect(meCalls).toBe(0);

    resolveLogin();
    await Promise.all([firstCall, secondCall]);

    expect(loginCalls).toBe(1);
    expect(meCalls).toBe(1);
    const state = useAuthStore.getState();
    expect(state.isAuthenticated).toBe(true);
    expect(state.organizationCode).toBe('MEDCARE');
    expect(state.currentUser?.username).toBe('admin@medcare.test');

    // Subsequent login after logout fires a fresh request
    await useAuthStore.getState().logout();
    await useAuthStore.getState().login(creds);
    expect(loginCalls).toBe(2);
    expect(meCalls).toBe(2);
    expect(useAuthStore.getState().isAuthenticated).toBe(true);
  });

  it('login() rejects both concurrent callers on 401 and clears the guard in finally so a subsequent login succeeds', async () => {
    const creds = {
      organization_code: 'MEDCARE',
      username: 'admin@medcare.test',
      password: 'password123',
    };
    let resolveLogin!: () => void;
    const loginGate = new Promise<void>((resolve) => {
      resolveLogin = resolve;
    });
    let loginCalls = 0;

    server.use(
      http.post('*/api/v1/auth/login', async () => {
        loginCalls += 1;
        await loginGate;
        return HttpResponse.json(
          {
            error: {
              code: 'UNAUTHORIZED',
              message: 'Invalid organization code or credentials.',
              details: [],
              trace_id: 'mock-trace-concurrent-401',
            },
          },
          { status: 401 }
        );
      })
    );

    const firstCall = useAuthStore.getState().login(creds);
    const secondCall = useAuthStore.getState().login(creds);
    const settled = Promise.allSettled([firstCall, secondCall]);

    await vi.waitFor(() => expect(loginCalls).toBe(1));
    resolveLogin();

    const [firstResult, secondResult] = await settled;
    expect(firstResult.status).toBe('rejected');
    expect(secondResult.status).toBe('rejected');
    expect(loginCalls).toBe(1);
    expect(useAuthStore.getState().isAuthenticated).toBe(false);

    server.resetHandlers();
    await useAuthStore.getState().login(creds);

    const recoveredState = useAuthStore.getState();
    expect(recoveredState.isAuthenticated).toBe(true);
    expect(recoveredState.currentUser?.username).toBe('admin@medcare.test');
  });

  it('login() rejects both concurrent callers on network error and clears the guard in finally so a subsequent login succeeds', async () => {
    const creds = {
      organization_code: 'MEDCARE',
      username: 'admin@medcare.test',
      password: 'password123',
    };
    let resolveLogin!: () => void;
    const loginGate = new Promise<void>((resolve) => {
      resolveLogin = resolve;
    });
    let loginCalls = 0;

    server.use(
      http.post('*/api/v1/auth/login', async () => {
        loginCalls += 1;
        await loginGate;
        return HttpResponse.error();
      })
    );

    const firstCall = useAuthStore.getState().login(creds);
    const secondCall = useAuthStore.getState().login(creds);
    const settled = Promise.allSettled([firstCall, secondCall]);

    await vi.waitFor(() => expect(loginCalls).toBe(1));
    resolveLogin();

    const [firstResult, secondResult] = await settled;
    expect(firstResult.status).toBe('rejected');
    expect(secondResult.status).toBe('rejected');
    expect(loginCalls).toBe(1);
    expect(useAuthStore.getState().isAuthenticated).toBe(false);

    server.resetHandlers();
    await useAuthStore.getState().login(creds);

    const recoveredState = useAuthStore.getState();
    expect(recoveredState.isAuthenticated).toBe(true);
    expect(recoveredState.currentUser?.username).toBe('admin@medcare.test');
  });
});

describe('authStore (Stage 2 POS session & cart lifecycle)', () => {
  const BRANCH_DT = '11111111-2222-4111-8111-000000000001';
  const BRANCH_NS = '11111111-2222-4111-8111-000000000002';

  const SAMPLE_CART_ITEM: CartItem = {
    productId: '22222222-1111-4111-8111-000000000001',
    productUomId: '33333333-1111-4111-8111-000000000001',
    productName: 'Amoxicillin 500mg',
    uomName: 'Box',
    sku: 'AMX-500',
    quantity: 2,
    unitPrice: 45.5,
  };

  function seedCartAndPendingAttempt(userId: string, branchId: string) {
    useCartStore.getState().setScope(userId, branchId);
    useCartStore.getState().addItem(SAMPLE_CART_ITEM);
    posSessionStorage.setPendingAttempt(
      {
        branchId,
        operation: 'sales.order.complete',
        entityId: 'ord-001',
        signature: 'cash:91.00',
      },
      'idem-stage2-attempt-key'
    );
  }

  it('preserves unsaved cart snapshot and pending idempotency attempt across Refresh', async () => {
    const loginResult = await authService.login({
      organization_code: 'MEDCARE',
      username: 'sarah.pharm@medcare.test',
      password: 'password123',
    });
    const userId = loginResult.user.user_id;

    posSessionStorage.setSessionOwner(userId, loginResult.user.organization_id);
    seedCartAndPendingAttempt(userId, BRANCH_DT);

    // Simulate page refresh wiping in-memory Zustand stores while sessionStorage persists
    useAuthStore.setState({
      currentUser: null,
      organizationCode: null,
      activeBranchId: null,
      isAuthenticated: false,
      isInitializing: true,
      initError: null,
    });
    useCartStore.setState({ userId: null, branchId: null, items: [] });

    await useAuthStore.getState().initialize();

    const authState = useAuthStore.getState();
    expect(authState.isAuthenticated).toBe(true);
    expect(authState.currentUser?.user_id).toBe(userId);
    expect(authState.activeBranchId).toBe(BRANCH_DT);

    expect(useCartStore.getState().hydrateFromSession(userId, BRANCH_DT)).toBe(
      true
    );
    expect(useCartStore.getState().items).toEqual([SAMPLE_CART_ITEM]);
    expect(
      posSessionStorage.getPendingAttempt({
        branchId: BRANCH_DT,
        operation: 'sales.order.complete',
        entityId: 'ord-001',
        signature: 'cash:91.00',
      })?.idempotencyKey
    ).toBe('idem-stage2-attempt-key');
  });

  it('resetSession() clears cart store and all POS sessionStorage entries', () => {
    const admin = normalizeCurrentUser(currentUserContextFixture);
    useAuthStore.setState({
      currentUser: admin,
      organizationCode: 'MEDCARE',
      activeBranchId: BRANCH_DT,
      isAuthenticated: true,
      isInitializing: false,
      initError: null,
    });
    seedCartAndPendingAttempt(admin.user_id, BRANCH_DT);

    useAuthStore.getState().resetSession();

    expect(useCartStore.getState().items).toHaveLength(0);
    expect(useCartStore.getState().userId).toBeNull();
    expect(useCartStore.getState().branchId).toBeNull();
    expect(
      posSessionStorage.readCartSnapshot(admin.user_id, BRANCH_DT)
    ).toBeNull();
    expect(
      posSessionStorage.getPendingAttempt({
        branchId: BRANCH_DT,
        operation: 'sales.order.complete',
        entityId: 'ord-001',
        signature: 'cash:91.00',
      })
    ).toBeNull();
  });

  it('logout() clears cart store and all POS sessionStorage entries', async () => {
    const admin = normalizeCurrentUser(currentUserContextFixture);
    tokenStorage.setTokens('test_token', 'test_refresh_token');
    tokenStorage.setOrganizationCode('MEDCARE');
    useAuthStore.setState({
      currentUser: admin,
      organizationCode: 'MEDCARE',
      activeBranchId: BRANCH_DT,
      isAuthenticated: true,
      isInitializing: false,
      initError: null,
    });
    seedCartAndPendingAttempt(admin.user_id, BRANCH_DT);

    server.use(
      http.post(
        '*/api/v1/auth/logout',
        () => new HttpResponse(null, { status: 204 })
      )
    );

    await useAuthStore.getState().logout();

    expect(useCartStore.getState().items).toHaveLength(0);
    expect(
      posSessionStorage.readCartSnapshot(admin.user_id, BRANCH_DT)
    ).toBeNull();
    expect(
      posSessionStorage.getPendingAttempt({
        branchId: BRANCH_DT,
        operation: 'sales.order.complete',
        entityId: 'ord-001',
        signature: 'cash:91.00',
      })
    ).toBeNull();
  });

  it('setActiveBranch() clears cart and POS sessionStorage only when the active branch actually changes', () => {
    const admin = normalizeCurrentUser(currentUserContextFixture);
    useAuthStore.setState({
      currentUser: admin,
      organizationCode: 'MEDCARE',
      activeBranchId: BRANCH_DT,
      isAuthenticated: true,
      isInitializing: false,
      initError: null,
    });
    seedCartAndPendingAttempt(admin.user_id, BRANCH_DT);

    // Selecting the SAME branch keeps cart and pending attempt intact
    useAuthStore.getState().setActiveBranch(BRANCH_DT);
    expect(useCartStore.getState().items).toHaveLength(1);
    expect(
      posSessionStorage.getPendingAttempt({
        branchId: BRANCH_DT,
        operation: 'sales.order.complete',
        entityId: 'ord-001',
        signature: 'cash:91.00',
      })?.idempotencyKey
    ).toBe('idem-stage2-attempt-key');

    // Switching to a DIFFERENT branch clears cart and POS sessionStorage
    useAuthStore.getState().setActiveBranch(BRANCH_NS);
    expect(useAuthStore.getState().activeBranchId).toBe(BRANCH_NS);
    expect(useCartStore.getState().items).toHaveLength(0);
    expect(
      posSessionStorage.readCartSnapshot(admin.user_id, BRANCH_DT)
    ).toBeNull();
    expect(
      posSessionStorage.getPendingAttempt({
        branchId: BRANCH_DT,
        operation: 'sales.order.complete',
        entityId: 'ord-001',
        signature: 'cash:91.00',
      })
    ).toBeNull();
  });

  it('preserves a scoped unresolved refund across branch selection, then clears it at session end', () => {
    const admin = normalizeCurrentUser(currentUserContextFixture);
    useAuthStore.setState({
      currentUser: admin,
      activeBranchId: BRANCH_DT,
      isAuthenticated: true,
    });
    const scope = {
      branchId: BRANCH_DT,
      operation: 'sales-returns:settle-refund',
      entityId: 'ret-1',
      signature: 'original',
    };
    const attempt = posSessionStorage.setPendingAttempt(
      scope,
      'original-refund-key'
    );
    const { setActiveBranch, resetSession } = useAuthStore.getState();
    setActiveBranch(BRANCH_NS);
    expect(useAuthStore.getState().activeBranchId).toBe(BRANCH_NS);
    expect(
      posSessionStorage.getPendingAttempt({ ...scope, branchId: BRANCH_NS })
    ).toBeNull();
    setActiveBranch(null);
    setActiveBranch(BRANCH_DT);
    expect(posSessionStorage.getPendingAttempt(scope)).toEqual(attempt);
    resetSession();
    expect(posSessionStorage.getPendingAttempt(scope)).toBeNull();
  });

  it('syncCurrentUser() clears cart and POS sessionStorage when reconciling to a different activeBranchId', () => {
    const pharmacist = normalizeCurrentUser(authTokenPairFixture.user);
    useAuthStore.setState({
      currentUser: {
        ...pharmacist,
        branch_scope: 'ASSIGNED',
        branch_ids: [BRANCH_DT, BRANCH_NS],
      },
      organizationCode: 'MEDCARE',
      activeBranchId: BRANCH_NS,
      isAuthenticated: true,
      isInitializing: false,
      initError: null,
    });
    seedCartAndPendingAttempt(pharmacist.user_id, BRANCH_NS);

    // Reconciling where BRANCH_NS is still allowed preserves cart & pending attempt
    useAuthStore.getState().syncCurrentUser({
      ...pharmacist,
      branch_scope: 'ASSIGNED',
      branch_ids: [BRANCH_DT, BRANCH_NS],
    });
    expect(useAuthStore.getState().activeBranchId).toBe(BRANCH_NS);
    expect(useCartStore.getState().items).toHaveLength(1);

    // Reconciling away from BRANCH_NS to BRANCH_DT clears cart & pending attempt
    useAuthStore.getState().syncCurrentUser({
      ...pharmacist,
      branch_scope: 'ASSIGNED',
      branch_ids: [BRANCH_DT],
    });
    expect(useAuthStore.getState().activeBranchId).toBe(BRANCH_DT);
    expect(useCartStore.getState().items).toHaveLength(0);
    expect(
      posSessionStorage.readCartSnapshot(pharmacist.user_id, BRANCH_NS)
    ).toBeNull();
    expect(
      posSessionStorage.getPendingAttempt({
        branchId: BRANCH_NS,
        operation: 'sales.order.complete',
        entityId: 'ord-001',
        signature: 'cash:91.00',
      })
    ).toBeNull();
  });

  it('login() clears previous user POS cart and pending Idempotency-Key attempts', async () => {
    const admin = normalizeCurrentUser(currentUserContextFixture);
    posSessionStorage.setSessionOwner(admin.user_id, admin.organization_id);
    seedCartAndPendingAttempt(admin.user_id, BRANCH_DT);

    await useAuthStore.getState().login({
      organization_code: 'MEDCARE',
      username: 'sarah.pharm@medcare.test',
      password: 'password123',
    });

    expect(useCartStore.getState().items).toHaveLength(0);
    expect(
      posSessionStorage.readCartSnapshot(admin.user_id, BRANCH_DT)
    ).toBeNull();
    expect(
      posSessionStorage.getPendingAttempt({
        branchId: BRANCH_DT,
        operation: 'sales.order.complete',
        entityId: 'ord-001',
        signature: 'cash:91.00',
        userId: admin.user_id,
        organizationId: admin.organization_id,
      })
    ).toBeNull();
  });

  it('resetSession(targetNode) only clears tokens for a non-active node without wiping the active tab session', () => {
    const admin = normalizeCurrentUser(currentUserContextFixture);
    tokenStorage.setTokens('cloud_access', 'cloud_refresh', 'cloud');
    tokenStorage.setTokens('local_access', 'local_refresh', 'branchLocal');
    tokenStorage.setActiveNode('branchLocal');
    useAuthStore.setState({
      activeNode: 'branchLocal',
      currentUser: admin,
      organizationCode: 'MEDCARE',
      activeBranchId: BRANCH_DT,
      isAuthenticated: true,
      isInitializing: false,
    });

    useAuthStore.getState().resetSession('cloud');

    expect(tokenStorage.getAccessToken('cloud')).toBeNull();
    expect(tokenStorage.getAccessToken('branchLocal')).toBe('local_access');
    expect(useAuthStore.getState().isAuthenticated).toBe(true);
    expect(useAuthStore.getState().currentUser?.user_id).toBe(admin.user_id);
  });
});

describe('authStore (Dual-Node switching & isolation)', () => {
  const BRANCH_DT = '11111111-2222-4111-8111-000000000001';

  it('switchNode() clears query cache + POS cart, isolates Cloud vs BranchLocal tokens, and restores target session', async () => {
    const cloudUser = normalizeCurrentUser(currentUserContextFixture);
    const localCashier = {
      ...normalizeCurrentUser(authTokenPairFixture.user),
      username: 'cashier.local@medcare.test',
      role: 'Cashier' as const,
      branch_scope: 'ASSIGNED' as const,
      branch_ids: [BRANCH_DT],
      runtime_mode: 'BranchLocal' as const,
    };

    server.use(
      http.get('http://localhost:5002/api/v1/auth/me', ({ request }) => {
        if (request.headers.get('Authorization') === 'Bearer local_token') {
          return HttpResponse.json(localCashier);
        }
        return HttpResponse.json(
          {
            error: {
              code: 'UNAUTHORIZED',
              message: 'Missing local token',
              details: [],
              trace_id: 'trace-local-401',
            },
          },
          { status: 401 }
        );
      })
    );

    // 1. Authenticate on Cloud and populate QueryClient cache + POS cart
    await useAuthStore.getState().login({
      organization_code: 'MEDCARE',
      username: 'admin@medcare.test',
      password: 'password123',
    });
    const cloudAccess = tokenStorage.getAccessToken('cloud');
    expect(cloudAccess).toBeTruthy();

    queryClient.setQueryData(['branches', 'list'], [{ branch_id: BRANCH_DT }]);
    useCartStore.getState().setScope(cloudUser.user_id, BRANCH_DT);
    useCartStore.getState().addItem({
      productId: '22222222-1111-4111-8111-000000000001',
      productUomId: '33333333-1111-4111-8111-000000000001',
      productName: 'Amoxicillin 500mg',
      uomName: 'Box',
      sku: 'AMX-500',
      quantity: 1,
      unitPrice: 45.5,
    });

    // 2. Switch to branchLocal (no local tokens yet -> cleanly logged out, cloud tokens preserved)
    await useAuthStore.getState().switchNode('branchLocal');

    expect(useAuthStore.getState().activeNode).toBe('branchLocal');
    expect(tokenStorage.getActiveNode()).toBe('branchLocal');
    expect(apiClient.defaults.baseURL).toBe('http://localhost:5002/api/v1');
    expect(useAuthStore.getState().isAuthenticated).toBe(false);
    expect(useAuthStore.getState().currentUser).toBeNull();
    expect(useAuthStore.getState().isInitializing).toBe(false);
    expect(queryClient.getQueryData(['branches', 'list'])).toBeUndefined();
    expect(useCartStore.getState().items).toHaveLength(0);
    expect(tokenStorage.getAccessToken('cloud')).toBe(cloudAccess);

    // 3. Seed branchLocal tokens, switch back to cloud -> restores Cloud Admin session
    tokenStorage.setTokens('local_token', 'local_refresh', 'branchLocal');
    tokenStorage.setOrganizationCode('MEDCARE', 'branchLocal');

    await useAuthStore.getState().switchNode('cloud');
    expect(useAuthStore.getState().activeNode).toBe('cloud');
    expect(useAuthStore.getState().isAuthenticated).toBe(true);
    expect(useAuthStore.getState().currentUser?.username).toBe(
      'admin@medcare.test'
    );
    expect(useAuthStore.getState().currentUser?.runtime_mode).toBe('Cloud');

    // 4. Switch to branchLocal again -> restores BranchLocal Cashier session from isolated tokens
    await useAuthStore.getState().switchNode('branchLocal');
    expect(useAuthStore.getState().activeNode).toBe('branchLocal');
    expect(useAuthStore.getState().isAuthenticated).toBe(true);
    expect(useAuthStore.getState().currentUser?.username).toBe(
      'cashier.local@medcare.test'
    );
    expect(useAuthStore.getState().currentUser?.runtime_mode).toBe(
      'BranchLocal'
    );
    expect(useAuthStore.getState().activeBranchId).toBe(BRANCH_DT);
  });

  it('switchNode() is a safe no-op when switching to the already active node', async () => {
    await useAuthStore.getState().login({
      organization_code: 'MEDCARE',
      username: 'admin@medcare.test',
      password: 'password123',
    });
    queryClient.setQueryData(['keep-me'], 'cached');

    await useAuthStore.getState().switchNode('cloud');

    expect(useAuthStore.getState().activeNode).toBe('cloud');
    expect(useAuthStore.getState().isAuthenticated).toBe(true);
    expect(queryClient.getQueryData(['keep-me'])).toBe('cached');
  });

  it('switchNode() keeps previous node state and query cache intact until target /auth/me resolves', async () => {
    const localUser = {
      ...normalizeCurrentUser(authTokenPairFixture.user),
      username: 'local.atomic@medcare.test',
      runtime_mode: 'BranchLocal' as const,
    };
    let releaseMe!: () => void;
    const meGate = new Promise<void>((resolve) => {
      releaseMe = resolve;
    });
    let meRequested!: () => void;
    const meSeen = new Promise<void>((resolve) => {
      meRequested = resolve;
    });

    server.use(
      http.get('http://localhost:5002/api/v1/auth/me', async () => {
        meRequested();
        await meGate;
        return HttpResponse.json(localUser);
      })
    );

    await useAuthStore.getState().login({
      organization_code: 'MEDCARE',
      username: 'admin@medcare.test',
      password: 'password123',
    });
    tokenStorage.setTokens('local_token', 'local_refresh', 'branchLocal');
    queryClient.setQueryData(['cloud-keep'], 'still-here');

    const switchPromise = useAuthStore.getState().switchNode('branchLocal');
    await meSeen;

    // Mid-switch: previous node & query cache stay intact while isSwitchingNode is true.
    expect(useAuthStore.getState().isSwitchingNode).toBe(true);
    expect(useAuthStore.getState().activeNode).toBe('cloud');
    expect(tokenStorage.getActiveNode()).toBe('cloud');
    expect(queryClient.getQueryData(['cloud-keep'])).toBe('still-here');

    releaseMe();
    await switchPromise;

    // After commit: target node active, previous cache cleared, overlay dismissed.
    expect(useAuthStore.getState().isSwitchingNode).toBe(false);
    expect(useAuthStore.getState().activeNode).toBe('branchLocal');
    expect(tokenStorage.getActiveNode()).toBe('branchLocal');
    expect(useAuthStore.getState().currentUser?.username).toBe(
      'local.atomic@medcare.test'
    );
    expect(queryClient.getQueryData(['cloud-keep'])).toBeUndefined();
  });
});

describe('Stage 2 permission compatibility', () => {
  it.each([false, true])(
    'uses actual scopes on login, restore and refresh (purchasing=%s)',
    async (purchasing) => {
      const legacy = currentUserContextFixture.scopes.filter(
        (scope) => !scope.startsWith('purchasing:')
      );
      const extended = [
        ...legacy,
        'purchasing:read',
        'purchasing:write',
        'purchasing:admin',
      ];
      const user = {
        ...currentUserContextFixture,
        scopes: purchasing ? extended : legacy,
      };
      const rotated = { ...user, scopes: purchasing ? legacy : extended };
      let first = true;
      server.use(
        http.post('*/api/v1/auth/login', () =>
          HttpResponse.json({ ...authTokenPairFixture, user })
        ),
        http.get('*/api/v1/auth/me', () => HttpResponse.json(user)),
        http.post('*/api/v1/auth/refresh', () =>
          HttpResponse.json({ ...authTokenPairFixture, user: rotated })
        ),
        http.get('*/api/v1/canonical/capabilities', () => {
          if (first) {
            first = false;
            return HttpResponse.json(
              {
                error: {
                  code: 'UNAUTHORIZED',
                  message: 'Expired',
                  details: [],
                  trace_id: 'test',
                },
              },
              { status: 401 }
            );
          }
          return HttpResponse.json({ stage: 2 });
        })
      );
      await useAuthStore.getState().login({
        organization_code: 'MEDCARE',
        username: user.username,
        password: 'password123',
      });
      expect(useAuthStore.getState().currentUser?.scopes).toEqual(user.scopes);
      useAuthStore.setState({ currentUser: null, isAuthenticated: false });
      await useAuthStore.getState().initialize();
      expect(useAuthStore.getState().currentUser?.scopes).toEqual(user.scopes);
      registerSessionUserUpdatedHandler(
        useAuthStore.getState().syncCurrentUser
      );
      try {
        expect(
          (await apiClient.get<unknown>('/canonical/capabilities')).data
        ).toEqual({ stage: 2 });
        expect(useAuthStore.getState().currentUser?.scopes).toEqual(
          rotated.scopes
        );
      } finally {
        registerSessionUserUpdatedHandler(null);
      }
    }
  );
});

describe('current user after a local pull', () => {
  const currentUser = normalizeCurrentUser({
    ...currentUserContextFixture,
    runtime_mode: 'BranchLocal',
  });
  beforeEach(() => {
    tokenStorage.setActiveNode('branchLocal');
    syncApiClientBaseUrl('branchLocal');
    useAuthStore.setState({
      currentUser,
      isAuthenticated: true,
      isInitializing: false,
      activeNode: 'branchLocal',
    });
  });
  it('clears obsolete permissions and cached data after an explicit rejection', async () => {
    queryClient.setQueryData(['inventory'], [1]);
    server.use(
      http.get('*/api/v1/auth/me', () =>
        HttpResponse.json(
          {
            error: {
              code: 'FORBIDDEN',
              message: 'Access revoked',
              details: [],
              trace_id: 'revoked',
            },
          },
          { status: 403 }
        )
      )
    );
    await expect(
      useAuthStore.getState().refreshCurrentUser()
    ).rejects.toMatchObject({ status: 403 });
    expect(useAuthStore.getState().isAuthenticated).toBe(false);
    expect(queryClient.getQueryData(['inventory'])).toBeUndefined();
  });
  it('preserves the existing session on a temporary connection failure', async () => {
    server.use(http.get('*/api/v1/auth/me', () => HttpResponse.error()));
    await expect(
      useAuthStore.getState().refreshCurrentUser()
    ).rejects.toBeDefined();
    expect(useAuthStore.getState().currentUser).toBe(currentUser);
    expect(useAuthStore.getState().isAuthenticated).toBe(true);
  });
  it('does not let a late user response replace another session', async () => {
    const next = { ...currentUser, user_id: crypto.randomUUID() };
    server.use(
      http.get('*/api/v1/auth/me', () => {
        useAuthStore.setState({ currentUser: next });
        return HttpResponse.json(currentUser);
      })
    );
    await useAuthStore.getState().refreshCurrentUser();
    expect(useAuthStore.getState().currentUser).toBe(next);
  });
});

it('coalesces simultaneous restoration and ignores a late /auth/me after session reset', async () => {
  tokenStorage.setTokens('saved', 'refresh');
  let release = () => {};
  const held = new Promise<void>((resolve) => {
    release = resolve;
  });
  let requested = () => {};
  const seen = new Promise<void>((resolve) => {
    requested = resolve;
  });
  let calls = 0;
  server.use(
    http.get('*/api/v1/auth/me', async () => {
      calls++;
      requested();
      await held;
      return HttpResponse.json(currentUserContextFixture);
    })
  );
  const first = useAuthStore.getState().initialize();
  const second = useAuthStore.getState().initialize();
  await seen;
  useAuthStore.getState().resetSession();
  release();
  await Promise.all([first, second]);
  expect(useAuthStore.getState().isAuthenticated).toBe(false);
  expect(useAuthStore.getState().currentUser).toBeNull();
  expect(calls).toBe(1);
});

it('discards a pending Cloud login when the runtime changes', async () => {
  tokenStorage.setActiveNode('cloud');
  tokenStorage.clearTokens('cloud');
  tokenStorage.clearTokens('branchLocal');
  let release = () => {};
  const held = new Promise<void>((resolve) => {
    release = resolve;
  });
  let requested = () => {};
  const seen = new Promise<void>((resolve) => {
    requested = resolve;
  });
  server.use(
    http.post('*/api/v1/auth/login', async () => {
      requested();
      await held;
      return HttpResponse.json(authTokenPairFixture);
    })
  );
  const result = useAuthStore
    .getState()
    .login({
      organization_code: 'MEDCARE',
      username: 'admin@medcare.test',
      password: 'irrelevant',
    })
    .catch((error: unknown) => error);
  await seen;
  try {
    await useAuthStore.getState().switchNode('branchLocal');
    release();
    expect(await result).toMatchObject({ code: 'ERR_CANCELED' });
    expect(tokenStorage.getAccessToken('branchLocal')).toBeNull();
    expect(tokenStorage.getAccessToken('cloud')).toBeNull();
    expect(useAuthStore.getState().isAuthenticated).toBe(false);
  } finally {
    release();
    await useAuthStore.getState().switchNode('cloud');
  }
});

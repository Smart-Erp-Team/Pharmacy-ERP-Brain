/** @vitest-environment jsdom */
import { authService } from '../features/auth/api/authService';
import {
  describe,
  it,
  expect,
  beforeAll,
  beforeEach,
  afterEach,
  afterAll,
  vi,
} from 'vitest';
import { act, cleanup, render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { MemoryRouter, Routes, Route } from 'react-router-dom';
import { setupServer } from 'msw/node';
import { renderWithProviders } from './renderWithProviders';
import { ScopeGate } from '../routes/ScopeGate';
import { PATHS } from '../routes/paths';
import { StageGate } from '../routes/StageGate';
import { ProtectedRoute } from '../routes/ProtectedRoute';
import { RoleGate } from '../routes/RoleGate';
import { RootEntryRoute } from '../routes/RootEntryRoute';
import {
  handlers,
  resetMockAuth,
  resetMockCapabilities,
  resetMockLocalNode,
  setMockCapabilities,
  setMockLocalNodeState,
} from '../mocks/handlers';
import { http, HttpResponse } from 'msw';
import { syncApiClientBaseUrl } from '../lib/api/client';
import { tokenStorage } from '../lib/auth/tokenStorage';
import { useAuthStore } from '../stores/authStore';
import { normalizeCurrentUser } from '../lib/api/normalizers';
import currentUserContextFixture from '@contracts/fixtures/current-user-context.json';
import type { CurrentUser } from '../types/api';

const server = setupServer(...handlers);

const normalizedAdminFixture = normalizeCurrentUser(
  currentUserContextFixture,
  '@contracts/fixtures/current-user-context.json'
);

const mockPharmacistUser: CurrentUser = {
  ...normalizedAdminFixture,
  user_id: '11111111-4444-4111-8111-000000000005',
  employee_id: '11111111-3333-4111-8111-000000000005',
  username: 'sarah.pharm@medcare.test',
  role: 'Pharmacist',
  branch_scope: 'ASSIGNED',
  branch_ids: ['11111111-2222-4111-8111-000000000001'],
  scopes: ['inventory:read', 'inventory:write', 'sales:read'],
};

beforeAll(async () => {
  server.listen();
  await Promise.all([
    import('../layouts/AppShell'),
    import('../features/landing/pages/LandingPage'),
  ]);
}, 30_000);
afterAll(() => server.close());

beforeEach(() => {
  vi.spyOn(window, 'scrollTo').mockImplementation(() => undefined);
  server.resetHandlers();
  resetMockAuth();
  resetMockCapabilities();
  resetMockLocalNode();
  tokenStorage.clearAllNodes();
  tokenStorage.resetActiveNode();
  syncApiClientBaseUrl('cloud');
  useAuthStore.setState({
    activeNode: 'cloud',
    currentUser: null,
    organizationCode: null,
    activeBranchId: null,
    isAuthenticated: false,
    isInitializing: false,
    isSwitchingNode: false,
    initError: null,
    initSupportRef: undefined,
  });
});

afterEach(() => {
  vi.mocked(window.scrollTo).mockRestore();
  cleanup();
});

describe('ProtectedRoute', () => {
  it('renders loading spinner while isInitializing is true', () => {
    useAuthStore.setState({ isInitializing: true });

    render(
      <MemoryRouter initialEntries={['/']}>
        <Routes>
          <Route
            path="/"
            element={
              <ProtectedRoute>
                <div>Secret Content</div>
              </ProtectedRoute>
            }
          />
        </Routes>
      </MemoryRouter>
    );

    expect(screen.getByTestId('loading-spinner')).toBeDefined();
    expect(screen.queryByText('Secret Content')).toBeNull();
  });

  it('keeps children mounted without redirecting while isSwitchingNode is true', () => {
    useAuthStore.setState({
      isAuthenticated: false,
      isInitializing: false,
      isSwitchingNode: true,
    });

    render(
      <MemoryRouter initialEntries={['/dashboard']}>
        <Routes>
          <Route path="/login" element={<div>Login Page</div>} />
          <Route
            path="/dashboard"
            element={
              <ProtectedRoute>
                <div>Current Dashboard</div>
              </ProtectedRoute>
            }
          />
        </Routes>
      </MemoryRouter>
    );

    expect(screen.getByText('Current Dashboard')).toBeDefined();
    expect(screen.queryByText('Login Page')).toBeNull();
  });

  it('redirects to /login when unauthenticated', () => {
    useAuthStore.setState({ isAuthenticated: false, isInitializing: false });

    render(
      <MemoryRouter initialEntries={['/dashboard']}>
        <Routes>
          <Route path="/login" element={<div>Login Page</div>} />
          <Route
            path="/dashboard"
            element={
              <ProtectedRoute>
                <div>Secret Dashboard</div>
              </ProtectedRoute>
            }
          />
        </Routes>
      </MemoryRouter>
    );

    expect(screen.getByText('Login Page')).toBeDefined();
    expect(screen.queryByText('Secret Dashboard')).toBeNull();
  });

  it('renders protected content when authenticated', () => {
    useAuthStore.setState({
      currentUser: normalizedAdminFixture,
      organizationCode: 'MEDCARE',
      isAuthenticated: true,
      isInitializing: false,
    });

    render(
      <MemoryRouter initialEntries={['/dashboard']}>
        <Routes>
          <Route
            path="/dashboard"
            element={
              <ProtectedRoute>
                <div>Secret Dashboard</div>
              </ProtectedRoute>
            }
          />
        </Routes>
      </MemoryRouter>
    );

    expect(screen.getByText('Secret Dashboard')).toBeDefined();
  });

  it('renders session-init-error recovery screen on initError and restores session when Retry is clicked', async () => {
    const user = userEvent.setup();
    await authService.login({
      organization_code: 'MEDCARE',
      username: 'admin@medcare.test',
      password: 'password123',
    });
    useAuthStore.setState({
      isAuthenticated: false,
      isInitializing: false,
      initError: 'Gateway 503 temporarily unavailable',
    });

    render(
      <MemoryRouter initialEntries={['/dashboard']}>
        <Routes>
          <Route path="/login" element={<div>Login Page</div>} />
          <Route
            path="/dashboard"
            element={
              <ProtectedRoute>
                <div>Secret Dashboard</div>
              </ProtectedRoute>
            }
          />
        </Routes>
      </MemoryRouter>
    );

    expect(screen.getByTestId('session-init-error')).toBeDefined();
    expect(
      screen.getByText('Gateway 503 temporarily unavailable')
    ).toBeDefined();
    expect(screen.queryByText('Login Page')).toBeNull();

    await user.click(screen.getByRole('button', { name: 'Retry' }));

    await waitFor(() => {
      expect(screen.getByText('Secret Dashboard')).toBeDefined();
    });
    expect(useAuthStore.getState().initError).toBeNull();
  });

  it('clears session and redirects to /login when Sign in again is clicked on session-init-error screen', async () => {
    const user = userEvent.setup();
    tokenStorage.setTokens('preserved_access_token', 'preserved_refresh_token');
    useAuthStore.setState({
      isAuthenticated: false,
      isInitializing: false,
      initError: 'Network error while restoring session',
    });

    render(
      <MemoryRouter initialEntries={['/dashboard']}>
        <Routes>
          <Route path="/login" element={<div>Login Page</div>} />
          <Route
            path="/dashboard"
            element={
              <ProtectedRoute>
                <div>Secret Dashboard</div>
              </ProtectedRoute>
            }
          />
        </Routes>
      </MemoryRouter>
    );

    expect(screen.getByTestId('session-init-error')).toBeDefined();

    await user.click(screen.getByRole('button', { name: 'Sign in again' }));

    await waitFor(() => {
      expect(screen.getByText('Login Page')).toBeDefined();
    });
    expect(tokenStorage.getAccessToken()).toBeNull();
    expect(useAuthStore.getState().initError).toBeNull();
  });
});

describe('RoleGate', () => {
  it('renders children when user role is in allowedRoles', () => {
    useAuthStore.setState({
      currentUser: mockPharmacistUser,
      organizationCode: 'MEDCARE',
      isAuthenticated: true,
      isInitializing: false,
    });

    render(
      <RoleGate allowedRoles={['Pharmacist', 'Admin']}>
        <div>Pharmacist Area</div>
      </RoleGate>
    );

    expect(screen.getByText('Pharmacist Area')).toBeDefined();
    expect(screen.queryByTestId('role-gate-forbidden')).toBeNull();
  });

  it('renders 403 Forbidden fallback when user role is not in allowedRoles', () => {
    useAuthStore.setState({
      currentUser: mockPharmacistUser,
      organizationCode: 'MEDCARE',
      isAuthenticated: true,
      isInitializing: false,
    });

    render(
      <MemoryRouter>
        <RoleGate allowedRoles={['Admin']}>
          <div>Admin Only Area</div>
        </RoleGate>
      </MemoryRouter>
    );

    expect(screen.queryByText('Admin Only Area')).toBeNull();
    expect(screen.getByTestId('role-gate-forbidden')).toBeDefined();
    expect(
      screen
        .getByRole('link', { name: 'Back to overview' })
        .getAttribute('href')
    ).toBe('/');
    expect(screen.getByText(/403 Forbidden/i)).toBeDefined();
  });

  it('renders custom fallback when provided and user lacks permission', () => {
    useAuthStore.setState({
      currentUser: mockPharmacistUser,
      organizationCode: 'MEDCARE',
      isAuthenticated: true,
      isInitializing: false,
    });

    render(
      <RoleGate
        allowedRoles={['Admin']}
        fallback={<div>Custom Forbidden Notice</div>}
      >
        <div>Admin Only Area</div>
      </RoleGate>
    );

    expect(screen.queryByText('Admin Only Area')).toBeNull();
    expect(screen.getByText('Custom Forbidden Notice')).toBeDefined();
  });
});

describe.each(['Admin', 'Pharmacist', 'Cashier'] as const)(
  '%s direct sales access',
  (role) => {
    it.each([1, 2, 3] as const)(
      'applies the minimum stage and refreshed scopes at stage %i',
      async (stage) => {
        setMockCapabilities({ stage, runtime_mode: 'Cloud' });
        const user: CurrentUser = {
          ...normalizedAdminFixture,
          role,
          runtime_mode: 'Cloud',
          scopes: ['sales:read'],
        };
        useAuthStore.setState({ currentUser: user, isAuthenticated: true });
        const { queryClient } = renderWithProviders(
          <ProtectedRoute>
            <StageGate minStage={2}>
              <ScopeGate requiredScopes={['sales:read']}>
                <h1>Sales area</h1>
              </ScopeGate>
            </StageGate>
          </ProtectedRoute>,
          { initialEntries: [PATHS.SALES_ORDERS] }
        );
        if (stage === 1) {
          expect(
            await screen.findByTestId('stage-gate-unavailable')
          ).toBeDefined();
          expect(screen.queryByText('Sales area')).toBeNull();
        } else {
          expect(await screen.findByText('Sales area')).toBeDefined();
          act(() =>
            useAuthStore
              .getState()
              .syncCurrentUser({ ...user, scopes: ['purchasing:read'] })
          );
          expect(
            await screen.findByTestId('role-gate-forbidden')
          ).toBeDefined();
          expect(screen.queryByText('Sales area')).toBeNull();
        }
        queryClient.clear();
      }
    );
  }
);

describe('RootEntryRoute', () => {
  it('renders loading spinner while isInitializing is true', () => {
    useAuthStore.setState({ isInitializing: true, activeNode: 'cloud' });

    renderWithProviders(
      <Routes>
        <Route path="/" element={<RootEntryRoute />}>
          <Route index element={<div>Dashboard Index</div>} />
        </Route>
      </Routes>,
      { initialEntries: ['/'] }
    );

    expect(screen.getByTestId('loading-spinner')).toBeDefined();
    expect(screen.getByText('Loading session...')).toBeDefined();
    expect(screen.queryByText('Dashboard Index')).toBeNull();
  });

  it('renders AppShell and child Dashboard index route when authenticated', async () => {
    useAuthStore.setState({
      activeNode: 'cloud',
      currentUser: normalizedAdminFixture,
      organizationCode: 'MEDCARE',
      isAuthenticated: true,
      isInitializing: false,
    });

    renderWithProviders(
      <Routes>
        <Route path="/" element={<RootEntryRoute />}>
          <Route index element={<h1>Dashboard Index</h1>} />
        </Route>
      </Routes>,
      { initialEntries: ['/'] }
    );

    expect(
      await screen.findByRole('heading', { name: 'Dashboard Index' })
    ).toBeDefined();
    expect(
      screen.getByRole('navigation', { name: 'Workspace navigation' })
    ).toBeDefined();
  });

  it('renders SessionRecovery on initError and navigates to /login when Sign in again is clicked', async () => {
    const user = userEvent.setup();
    tokenStorage.setTokens('stale-access', 'stale-refresh', 'cloud');
    useAuthStore.setState({
      activeNode: 'cloud',
      isAuthenticated: false,
      isInitializing: false,
      initError: 'Gateway 503 unavailable',
    });

    renderWithProviders(
      <Routes>
        <Route path="/" element={<RootEntryRoute />}>
          <Route index element={<div>Dashboard Index</div>} />
        </Route>
        <Route path="/login" element={<h1>Login Screen</h1>} />
      </Routes>,
      { initialEntries: ['/'] }
    );

    expect(screen.getByTestId('session-init-error')).toBeDefined();
    expect(screen.getByText('Gateway 503 unavailable')).toBeDefined();

    await user.click(screen.getByRole('button', { name: 'Sign in again' }));

    expect(
      await screen.findByRole('heading', { name: 'Login Screen' })
    ).toBeDefined();
    expect(tokenStorage.getAccessToken('cloud')).toBeNull();
  });

  it('renders public LandingPage for unauthenticated Cloud visitors with zero API calls', async () => {
    const requested: string[] = [];
    const onRequest = ({ request }: { request: Request }) => {
      requested.push(new URL(request.url).pathname);
    };
    server.events.on('request:start', onRequest);

    try {
      renderWithProviders(
        <Routes>
          <Route path="/" element={<RootEntryRoute />}>
            <Route index element={<div>Dashboard Index</div>} />
          </Route>
        </Routes>,
        { initialEntries: ['/'] }
      );

      expect(
        await screen.findByRole('heading', {
          level: 1,
          name: 'Run every pharmacy branch smoothly — online or offline.',
        })
      ).toBeDefined();
      expect(requested).toEqual([]);
    } finally {
      server.events.removeListener('request:start', onRequest);
    }
  });

  it('routes unauthenticated BranchLocal visitors to /activate-branch, /login, or Wave 1 recovery', async () => {
    setMockCapabilities({ stage: 2, runtime_mode: 'BranchLocal' });
    tokenStorage.setActiveNode('branchLocal');
    syncApiClientBaseUrl('branchLocal');
    useAuthStore.setState({
      activeNode: 'branchLocal',
      isAuthenticated: false,
      isInitializing: false,
    });

    setMockLocalNodeState({ is_enrolled: false });
    renderWithProviders(
      <Routes>
        <Route path="/" element={<RootEntryRoute />} />
        <Route path="/activate-branch" element={<h1>Activate Screen</h1>} />
        <Route path="/login" element={<h1>Login Screen</h1>} />
      </Routes>,
      { initialEntries: ['/'] }
    );
    expect(
      await screen.findByRole('heading', { name: 'Activate Screen' })
    ).toBeDefined();
    cleanup();

    setMockLocalNodeState({ is_enrolled: true });
    renderWithProviders(
      <Routes>
        <Route path="/" element={<RootEntryRoute />} />
        <Route path="/activate-branch" element={<h1>Activate Screen</h1>} />
        <Route path="/login" element={<h1>Login Screen</h1>} />
      </Routes>,
      { initialEntries: ['/'] }
    );
    expect(
      await screen.findByRole('heading', { name: 'Login Screen' })
    ).toBeDefined();
    cleanup();

    server.use(
      http.get('*/api/v1/local-node/status', () => HttpResponse.error())
    );
    renderWithProviders(
      <Routes>
        <Route path="/" element={<RootEntryRoute />} />
      </Routes>,
      { initialEntries: ['/'] }
    );
    expect(
      await screen.findByText('Branch terminal service offline')
    ).toBeDefined();
    expect(screen.getByRole('button', { name: 'Retry' })).toBeDefined();
    expect(
      screen.getByRole('button', { name: 'Switch to Central Office' })
    ).toBeDefined();
  });

  it('renders standalone 404 for unauthenticated wildcard route matches inside RootEntryRoute', () => {
    renderWithProviders(
      <Routes>
        <Route element={<RootEntryRoute />}>
          <Route path="*" element={<h1>Standalone 404</h1>} />
        </Route>
      </Routes>,
      { initialEntries: ['/unknown-nested-path'] }
    );

    expect(screen.getByTestId('not-found')).toBeDefined();
    expect(
      screen.queryByRole('navigation', { name: 'Workspace navigation' })
    ).toBeNull();
  });
});

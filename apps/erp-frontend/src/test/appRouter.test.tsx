/** @vitest-environment jsdom */
import {
  describe,
  onTestFinished,
  vi,
  it,
  expect,
  beforeAll,
  afterAll,
  beforeEach,
  afterEach,
} from 'vitest';
import userEvent from '@testing-library/user-event';
import { setupServer } from 'msw/node';
import { http, HttpResponse } from 'msw';
import {
  act,
  waitFor,
  renderHook,
  cleanup,
  render,
  screen,
  within,
} from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { createMemoryRouter, RouterProvider } from 'react-router-dom';
import { employeesKeys } from '../features/employees/hooks/employeesKeys';
import { usersKeys } from '../features/users/hooks/usersKeys';
import { salesKeys } from '../features/sales/hooks/salesKeys';
import { productsKeys } from '../features/products/hooks/productsKeys';
import { inventoryKeys } from '../features/inventory/hooks/inventoryKeys';
import { dashboardKeys } from '../lib/dashboardCache';
import {
  INITIAL_BALANCES,
  INITIAL_TRANSACTIONS,
  seedMockInventoryBalances,
  resetMockInventory,
} from '../mocks/inventoryHandlers';
import { INITIAL_PRODUCTS } from '../mocks/productHandlers';
import { branchesKeys } from '../features/branches/hooks/branchesKeys';
import { syncApiClientBaseUrl } from '../lib/api/client';
import { normalizeCurrentUser } from '../lib/api/normalizers';
import { tokenStorage } from '../lib/auth/tokenStorage';
import {
  handlers,
  ADMIN_MOCK_USER,
  PHARMACIST_MOCK_USER,
  resetMockBrainState,
  resetMockCapabilities,
  resetMockLocalNode,
  resetMockSales,
  setMockCapabilities,
  setMockLocalNodeState,
} from '../mocks/handlers';
import { loginMockSalesUser } from './loginMockSalesUser';
import {
  useCreateSalesOrderMutation,
  useCancelSalesOrderMutation,
} from '../features/sales/hooks/useSalesOrders';
import {
  MOCK_BRANCH_IDS,
  MOCK_PRODUCT_IDS,
  MOCK_PRODUCT_UOM_IDS,
  MOCK_SALES_IDS,
} from '../mocks/salesSeed';
import {
  PATHS,
  buildSalesInvoiceDetailPath,
  buildSalesOrderDetailPath,
  buildSalesReturnDetailPath,
  resolveRedirectPath,
} from '../routes/paths';
import { routes } from '../routes/router';
import { useAuthStore } from '../stores/authStore';
import currentUserContextFixture from '@contracts/fixtures/current-user-context.json';
import type { BranchDto, CurrentUser } from '../types/api';

const server = setupServer(...handlers);

const MEDCARE_ORG_ID = '11111111-1111-4111-8111-111111111101';
const BRANCH_DT_ID = '11111111-2222-4111-8111-000000000001';
const BRANCH_NS_ID = '11111111-2222-4111-8111-000000000002';

const STAGE1_BRANCHES: BranchDto[] = [
  {
    branch_id: BRANCH_DT_ID,
    organization_id: MEDCARE_ORG_ID,
    branch_code: 'MED-DT',
    name: 'MedCare - Downtown Flagship',
    is_active: true,
    created_at: '2026-01-15T08:00:00+00:00',
    updated_at: '2026-11-25T10:00:00+00:00',
  },
  {
    branch_id: BRANCH_NS_ID,
    organization_id: MEDCARE_ORG_ID,
    branch_code: 'MED-NS',
    name: 'MedCare - Nasr City',
    is_active: true,
    created_at: '2026-01-16T08:00:00+00:00',
    updated_at: '2026-11-25T10:00:00+00:00',
  },
];

const baseAdminUser = normalizeCurrentUser(
  currentUserContextFixture,
  '@contracts/fixtures/current-user-context.json'
);

const buildUser = (overrides: Partial<CurrentUser> = {}): CurrentUser => ({
  ...baseAdminUser,
  role: 'Admin',
  scopes: [
    'user:admin',
    'inventory:read',
    'inventory:write',
    'sales:read',
    'sales:write',
  ],
  runtime_mode: 'Cloud',
  ...overrides,
});

const activeQueryClients: QueryClient[] = [];

const renderRouter = (path: string) => {
  const queryClient = new QueryClient({
    defaultOptions: {
      queries: {
        retry: false,
        staleTime: Infinity,
        gcTime: Infinity,
      },
    },
  });
  activeQueryClients.push(queryClient);

  queryClient.setQueryData<BranchDto[]>(
    branchesKeys.allList({ include_inactive: false }),
    STAGE1_BRANCHES
  );

  const memoryRouter = createMemoryRouter(routes, { initialEntries: [path] });

  const view = render(
    <QueryClientProvider client={queryClient}>
      <RouterProvider router={memoryRouter} />
    </QueryClientProvider>
  );
  return { ...view, queryClient, memoryRouter };
};

const getTopbar = (): HTMLElement => {
  const [topbar] = screen.getAllByRole('banner');
  if (!topbar) {
    throw new Error('Expected Topbar banner element to be rendered');
  }
  return topbar;
};

beforeAll(async () => {
  server.listen();
  await Promise.all([
    import('../layouts/AppShell'),
    import('../features/landing/pages/LandingPage'),
    import('../features/auth/pages/LoginPage'),
    import('../features/auth/pages/ChangePasswordPage'),
    import('../features/dashboard/pages/DashboardPage'),
    import('../features/audit/pages/AuditAndSettingsPage'),
    import('../features/branches/pages/BranchesPage'),
    import('../features/branches/pages/ActivateBranchPage'),
    import('../features/branches/pages/BranchEnrollmentPage'),
    import('../features/employees/pages/EmployeesPage'),
    import('../features/users/pages/UsersPage'),
    import('../features/products/pages/ProductsPage'),
    import('../features/inventory/pages/InventoryPage'),
    import('../features/sales/pages/SalesOrdersPage'),
    import('../features/sales/pages/SalesOrderDetailPage'),
    import('../features/sales/pages/SalesInvoicesPage'),
    import('../features/sales/pages/SalesInvoiceDetailPage'),
    import('../features/sales/pages/SalesReturnsPage'),
    import('../features/sales/pages/SalesReturnDetailPage'),
  ]);
}, 30_000);

beforeEach(() => {
  vi.spyOn(window, 'scrollTo').mockImplementation(() => undefined);
  resetMockBrainState();
  resetMockCapabilities();
  resetMockLocalNode();
  resetMockSales();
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
  });
});

afterEach(() => {
  vi.mocked(window.scrollTo).mockRestore();
  server.resetHandlers();
  resetMockBrainState();
  resetMockCapabilities();
  resetMockLocalNode();
  resetMockSales();
  tokenStorage.clearAllNodes();
  tokenStorage.resetActiveNode();
  syncApiClientBaseUrl('cloud');
  for (const client of activeQueryClients) {
    client.clear();
  }
  activeQueryClients.length = 0;
  cleanup();
});

afterAll(() => server.close());

describe('Application router', () => {
  it('refreshes active Dashboard overview cache on sales order create and cancel while keeping Held orders out of Needs Attention', async () => {
    const branchId = MOCK_BRANCH_IDS.DOWNTOWN;
    setMockCapabilities({ stage: 2, runtime_mode: 'BranchLocal' });
    setMockLocalNodeState({ is_enrolled: true });
    tokenStorage.setActiveNode('branchLocal');
    syncApiClientBaseUrl('branchLocal');
    const currentUser = await loginMockSalesUser('cashier');
    useAuthStore.setState({
      currentUser,
      activeBranchId: branchId,
      organizationCode: 'MEDCARE',
      isAuthenticated: true,
      activeNode: 'branchLocal',
    });
    const { queryClient } = renderRouter(PATHS.HOME);
    const { result } = renderHook(
      () => ({
        create: useCreateSalesOrderMutation(),
        cancel: useCancelSalesOrderMutation(),
      }),
      {
        wrapper: ({ children }) => (
          <QueryClientProvider client={queryClient}>
            {children}
          </QueryClientProvider>
        ),
      }
    );
    await screen.findByText("Today's Sales");
    expect(screen.queryByRole('link', { name: /held orders?/i })).toBeNull();
    const expectCachedDrafts = async (count: number) => {
      await waitFor(() => {
        const entries = queryClient.getQueriesData<{
          open_draft_orders_count?: number;
        }>({ queryKey: ['dashboard', 'overview'] });
        expect(
          entries.some(([, data]) => data?.open_draft_orders_count === count)
        ).toBe(true);
      });
    };
    await expectCachedDrafts(1);
    const created = await act(() =>
      result.current.create.mutateAsync({
        payload: {
          branch_id: branchId,
          lines: [
            {
              product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
              product_uom_id: MOCK_PRODUCT_UOM_IDS.AUGMENTIN_BOX,
              entered_qty: 1,
            },
          ],
        },
      })
    );
    await expectCachedDrafts(2);
    expect(screen.queryByRole('link', { name: /held orders?/i })).toBeNull();
    await act(() =>
      result.current.cancel.mutateAsync({
        branchId,
        orderId: created.sales_order_id,
        payload: { reason: 'Customer left' },
      })
    );
    await expectCachedDrafts(1);
  });

  it('opens an organization screen for an Admin on Cloud and renders shell context', async () => {
    useAuthStore.setState({
      currentUser: buildUser({ runtime_mode: 'Cloud' }),
      organizationCode: 'MEDCARE',
      isAuthenticated: true,
      isInitializing: false,
    });

    renderRouter('/branches');

    expect(
      await screen.findByRole('heading', { name: 'Branches' })
    ).toBeDefined();
    expect(screen.getByText('admin@medcare.test')).toBeDefined();
    expect(
      screen.getByRole('button', { name: /MEDCARE · Central Office/i })
    ).toBeDefined();
    expect(screen.queryByLabelText('Active branch')).toBeNull();
  });

  it('opens employees and user accounts for an Admin on the Cloud runtime', async () => {
    useAuthStore.setState({
      currentUser: buildUser({ runtime_mode: 'Cloud' }),
      organizationCode: 'MEDCARE',
      isAuthenticated: true,
      isInitializing: false,
    });

    renderRouter('/employees');
    expect(
      await screen.findByRole('heading', { name: 'Employees' })
    ).toBeDefined();

    cleanup();
    renderRouter('/users');
    expect(
      await screen.findByRole('heading', { name: 'User Accounts' })
    ).toBeDefined();
  });

  it('opens /branches for Pharmacist and Cashier on both Cloud and BranchLocal while blocking /employees and /users with 403', async () => {
    for (const role of ['Pharmacist', 'Cashier'] as const) {
      for (const runtimeMode of ['Cloud', 'BranchLocal'] as const) {
        useAuthStore.setState({
          currentUser: buildUser({
            username: `${role.toLowerCase()}@medcare.test`,
            role,
            branch_scope: 'ASSIGNED',
            branch_ids: [BRANCH_DT_ID],
            scopes:
              role === 'Pharmacist'
                ? [
                    'inventory:read',
                    'inventory:write',
                    'sales:read',
                    'sales:write',
                  ]
                : ['inventory:read', 'sales:read', 'sales:write'],
            runtime_mode: runtimeMode,
          }),
          organizationCode: 'MEDCARE',
          activeBranchId: BRANCH_DT_ID,
          isAuthenticated: true,
          isInitializing: false,
        });

        renderRouter('/branches');
        expect(
          await screen.findByRole('heading', { name: 'Branches' })
        ).toBeDefined();
        cleanup();

        for (const adminOnlyPath of ['/employees', '/users']) {
          renderRouter(adminOnlyPath);
          expect(
            await screen.findByTestId('role-gate-forbidden')
          ).toBeDefined();
          cleanup();
        }
      }
    }
  });

  it('opens /branches, /employees, and /users in read-only mode for an Admin on BranchLocal', async () => {
    useAuthStore.setState({
      currentUser: buildUser({
        runtime_mode: 'BranchLocal',
        branch_scope: 'ASSIGNED',
        branch_ids: [BRANCH_DT_ID],
      }),
      organizationCode: 'MEDCARE',
      activeBranchId: BRANCH_DT_ID,
      isAuthenticated: true,
      isInitializing: false,
    });

    renderRouter('/branches');
    expect(
      await screen.findByRole('heading', { name: 'Branches' })
    ).toBeDefined();
    expect(
      screen.getByText(
        'Branch changes and enrollment tokens require the Cloud deployment.'
      )
    ).toBeDefined();
    cleanup();

    renderRouter('/employees');
    expect(
      await screen.findByRole('heading', { name: 'Employees' })
    ).toBeDefined();
    expect(
      screen.getByText('Employee changes require the Cloud deployment.')
    ).toBeDefined();
    cleanup();

    renderRouter('/users');
    expect(
      await screen.findByRole('heading', { name: 'User Accounts' })
    ).toBeDefined();
    expect(
      screen.getByText('User account changes require the Cloud deployment.')
    ).toBeDefined();
  });

  it('allows /branches for Admin on Cloud without user:admin while gating /employees and /users on user:admin', async () => {
    useAuthStore.setState({
      currentUser: buildUser({
        role: 'Admin',
        runtime_mode: 'Cloud',
        scopes: ['inventory:read'],
      }),
      organizationCode: 'MEDCARE',
      isAuthenticated: true,
      isInitializing: false,
    });

    renderRouter('/branches');
    expect(
      await screen.findByRole('heading', { name: 'Branches' })
    ).toBeDefined();
    cleanup();

    for (const path of ['/employees', '/users']) {
      renderRouter(path);
      expect(await screen.findByTestId('role-gate-forbidden')).toBeDefined();
      expect(
        screen.getByText('Required permissions: user:admin')
      ).toBeDefined();
      cleanup();
    }
  });

  it('shows the 403 screen when inventory:read scope is missing on /inventory or /products', async () => {
    useAuthStore.setState({
      currentUser: buildUser({
        username: 'cashier@medcare.test',
        role: 'Cashier',
        branch_scope: 'ASSIGNED',
        branch_ids: [BRANCH_DT_ID],
        scopes: ['sales:read', 'sales:write'],
        runtime_mode: 'BranchLocal',
      }),
      organizationCode: 'MEDCARE',
      activeBranchId: BRANCH_DT_ID,
      isAuthenticated: true,
      isInitializing: false,
    });

    for (const path of ['/inventory', '/products']) {
      renderRouter(path);
      expect(await screen.findByTestId('role-gate-forbidden')).toBeDefined();
      expect(
        screen.getByText('Required permissions: inventory:read')
      ).toBeDefined();
      cleanup();
    }
  });

  it('opens /products when inventory:read scope is present for any role on either runtime', async () => {
    useAuthStore.setState({
      currentUser: buildUser({
        username: 'cashier@medcare.test',
        role: 'Cashier',
        branch_scope: 'ASSIGNED',
        branch_ids: [BRANCH_DT_ID],
        scopes: ['inventory:read', 'sales:read', 'sales:write'],
        runtime_mode: 'BranchLocal',
      }),
      organizationCode: 'MEDCARE',
      activeBranchId: BRANCH_DT_ID,
      isAuthenticated: true,
      isInitializing: false,
    });

    renderRouter('/products');

    expect(
      await screen.findByRole('heading', { name: 'Products' })
    ).toBeDefined();
    expect(screen.queryByLabelText('Active branch')).toBeNull();
    expect(useAuthStore.getState().activeBranchId).toBe(BRANCH_DT_ID);
  });

  it('opens the inventory screen for every role on both runtimes', async () => {
    useAuthStore.setState({
      currentUser: buildUser({
        username: 'cashier@medcare.test',
        role: 'Cashier',
        branch_scope: 'ASSIGNED',
        branch_ids: [BRANCH_DT_ID],
        scopes: ['inventory:read', 'sales:read', 'sales:write'],
        runtime_mode: 'BranchLocal',
      }),
      organizationCode: 'MEDCARE',
      activeBranchId: BRANCH_DT_ID,
      isAuthenticated: true,
      isInitializing: false,
    });

    renderRouter('/inventory');

    expect(await screen.findByRole('heading', { name: 'Stock' })).toBeDefined();
    expect(screen.queryByLabelText('Active branch')).toBeNull();
    expect(useAuthStore.getState().activeBranchId).toBe(BRANCH_DT_ID);
  });

  it('opens /branch-enrollment publicly without authentication', async () => {
    renderRouter('/branch-enrollment');

    expect(
      await screen.findByRole('heading', { name: 'Branch Activation' })
    ).toBeDefined();
  });

  it('opens /activate-branch publicly without authentication', async () => {
    renderRouter(PATHS.ACTIVATE_BRANCH);

    expect(
      await screen.findByRole('heading', { name: 'Activate Branch Terminal' })
    ).toBeDefined();
  });

  it('redirects unenrolled BranchLocal visitors from /login to /activate-branch', async () => {
    setMockCapabilities({ stage: 2, runtime_mode: 'BranchLocal' });
    setMockLocalNodeState({ is_enrolled: false });
    tokenStorage.setActiveNode('branchLocal');
    syncApiClientBaseUrl('branchLocal');
    useAuthStore.setState({
      activeNode: 'branchLocal',
      currentUser: null,
      organizationCode: null,
      activeBranchId: null,
      isAuthenticated: false,
      isInitializing: false,
    });

    renderRouter(PATHS.LOGIN);

    expect(
      await screen.findByRole('heading', { name: 'Activate Branch Terminal' })
    ).toBeDefined();
  });

  it('shows the 404 screen for an unknown route', async () => {
    useAuthStore.setState({
      currentUser: buildUser(),
      organizationCode: 'MEDCARE',
      isAuthenticated: true,
      isInitializing: false,
    });

    renderRouter('/does-not-exist');

    expect(await screen.findByTestId('not-found')).toBeDefined();
    expect(
      screen.getByRole('heading', { name: '404 Not Found' })
    ).toBeDefined();
  });

  it('shows standalone 404 for unauthenticated visitors hitting an unknown route without redirecting to /login', async () => {
    useAuthStore.setState({
      currentUser: null,
      organizationCode: null,
      isAuthenticated: false,
      isInitializing: false,
    });

    const { memoryRouter } = renderRouter('/totally-unknown-url');

    expect(await screen.findByTestId('not-found')).toBeDefined();
    expect(memoryRouter.state.location.pathname).toBe('/totally-unknown-url');
    expect(memoryRouter.state.location.state).toBeNull();
    expect(
      screen.queryByRole('navigation', { name: 'Workspace navigation' })
    ).toBeNull();
  });

  it('redirects URL aliases to canonical routes', async () => {
    const cases: readonly { from: string; expected: string }[] = [
      { from: '/home', expected: PATHS.HOME },
      { from: '/dashboard', expected: PATHS.HOME },
      { from: '/overview', expected: PATHS.HOME },
      { from: '/signin', expected: PATHS.LOGIN },
      { from: '/sign-in', expected: PATHS.LOGIN },
      { from: '/enroll', expected: PATHS.BRANCH_ENROLLMENT },
      { from: '/enrollment', expected: PATHS.BRANCH_ENROLLMENT },
      { from: '/activate', expected: PATHS.ACTIVATE_BRANCH },
      { from: '/activate-terminal', expected: PATHS.ACTIVATE_BRANCH },
    ];

    for (const testCase of cases) {
      const { memoryRouter } = renderRouter(testCase.from);
      await waitFor(() => {
        expect(memoryRouter.state.location.pathname).toBe(testCase.expected);
      });
      cleanup();
    }
  });

  it('rejects forbidden, branch-enrollment, and unknown paths in resolveRedirectPath while normalizing trailing slashes', () => {
    expect(resolveRedirectPath({ from: { pathname: '/inventory/' } })).toBe(
      '/inventory'
    );
    expect(resolveRedirectPath({ from: { pathname: '/forbidden' } })).toBe(
      PATHS.HOME
    );
    expect(
      resolveRedirectPath({ from: { pathname: '/branch-enrollment' } })
    ).toBe(PATHS.HOME);
    expect(resolveRedirectPath({ from: { pathname: '/unknown-path' } })).toBe(
      PATHS.HOME
    );
  });

  it('keeps the same AppShell navigation instance mounted when navigating from / to /products', async () => {
    useAuthStore.setState({
      currentUser: buildUser({ runtime_mode: 'Cloud' }),
      organizationCode: 'MEDCARE',
      isAuthenticated: true,
      isInitializing: false,
    });

    const { memoryRouter } = renderRouter(PATHS.HOME);
    const navBefore = await screen.findByRole('navigation', {
      name: 'Workspace navigation',
    });

    await act(async () => {
      await memoryRouter.navigate(PATHS.PRODUCTS);
    });

    const navAfter = await screen.findByRole('navigation', {
      name: 'Workspace navigation',
    });
    expect(navAfter).toBe(navBefore);
  });

  it('sends an unauthenticated visitor on a protected route to login with state.from and returns after sign in', async () => {
    const user = userEvent.setup();
    useAuthStore.setState({
      currentUser: null,
      organizationCode: null,
      activeBranchId: null,
      isAuthenticated: false,
      isInitializing: false,
    });

    const { memoryRouter } = renderRouter(
      '/inventory?stock_status=LOW_STOCK#alerts'
    );

    expect(
      await screen.findByRole('heading', { name: 'Sign in' })
    ).toBeDefined();
    expect(
      screen.queryByRole('heading', {
        name: 'Run every pharmacy branch smoothly — online or offline.',
      })
    ).toBeNull();
    expect(
      screen.getByRole('link', { name: 'Back to home' }).getAttribute('href')
    ).toBe('/');

    await user.type(screen.getByLabelText('Organization code'), 'MEDCARE');
    await user.type(screen.getByLabelText('Username'), 'admin@medcare.test');
    await user.type(screen.getByLabelText('Password'), 'password123');
    await user.click(screen.getByRole('button', { name: 'Sign in' }));

    expect(await screen.findByRole('heading', { name: 'Stock' })).toBeDefined();
    expect(memoryRouter.state.location.pathname).toBe('/inventory');
    expect(memoryRouter.state.location.search).toBe('?stock_status=LOW_STOCK');
    expect(memoryRouter.state.location.hash).toBe('#alerts');
  });

  it('renders public LandingPage at / on Cloud without authenticated or local-node requests', async () => {
    const requestedPaths: string[] = [];
    const observe = ({ request }: { request: Request }) => {
      requestedPaths.push(new URL(request.url).pathname);
    };
    server.events.on('request:start', observe);
    onTestFinished(() =>
      server.events.removeListener('request:start', observe)
    );

    renderRouter(PATHS.HOME);

    expect(
      await screen.findByRole('heading', {
        level: 1,
        name: 'Run every pharmacy branch smoothly — online or offline.',
      })
    ).toBeDefined();
    expect(document.title).toBe('Pharmacy Operations · ForgeERP');
    expect(
      screen.queryByRole('navigation', { name: 'Workspace navigation' })
    ).toBeNull();
    expect(requestedPaths).toEqual([]);
  });

  it('switches from LandingPage to BranchLocal /activate-branch cleanly even when BranchLocal is already enrolled', async () => {
    const user = userEvent.setup();
    setMockCapabilities({ stage: 2, runtime_mode: 'BranchLocal' });
    setMockLocalNodeState({ is_enrolled: true });

    renderRouter(PATHS.HOME);

    const activateButton = await screen.findByRole('button', {
      name: 'Activate Terminal',
    });
    await user.click(activateButton);

    expect(
      await screen.findByRole('heading', { name: 'Activate Branch Terminal' })
    ).toBeDefined();
    expect(screen.queryByRole('heading', { name: 'Sign in' })).toBeNull();
    expect(useAuthStore.getState().activeNode).toBe('branchLocal');
  });

  it('switches from LandingPage to /activate-branch without mounting Dashboard when BranchLocal already has a stored session', async () => {
    const user = userEvent.setup();
    setMockCapabilities({ stage: 2, runtime_mode: 'BranchLocal' });
    setMockLocalNodeState({ is_enrolled: true });
    tokenStorage.setActiveNode('branchLocal');
    syncApiClientBaseUrl('branchLocal');
    await loginMockSalesUser('cashier');
    tokenStorage.setActiveNode('cloud');
    syncApiClientBaseUrl('cloud');
    useAuthStore.setState({
      activeNode: 'cloud',
      currentUser: null,
      organizationCode: null,
      activeBranchId: null,
      isAuthenticated: false,
      isInitializing: false,
    });

    const requestedPaths: string[] = [];
    const observe = ({ request }: { request: Request }) => {
      requestedPaths.push(new URL(request.url).pathname);
    };
    server.events.on('request:start', observe);
    onTestFinished(() =>
      server.events.removeListener('request:start', observe)
    );

    renderRouter(PATHS.HOME);

    await user.click(
      await screen.findByRole('button', { name: 'Activate Terminal' })
    );

    expect(
      await screen.findByRole('heading', { name: 'Activate Branch Terminal' })
    ).toBeDefined();
    expect(requestedPaths).not.toContain('/api/v1/dashboard/overview');
    expect(useAuthStore.getState().activeNode).toBe('branchLocal');
    expect(useAuthStore.getState().isAuthenticated).toBe(true);
  });

  it('bypasses LandingPage at / on BranchLocal for unenrolled, enrolled, and unreachable terminals', async () => {
    setMockCapabilities({ stage: 2, runtime_mode: 'BranchLocal' });
    tokenStorage.setActiveNode('branchLocal');
    syncApiClientBaseUrl('branchLocal');
    useAuthStore.setState({
      activeNode: 'branchLocal',
      currentUser: null,
      isAuthenticated: false,
      isInitializing: false,
    });

    // Unenrolled -> /activate-branch
    setMockLocalNodeState({ is_enrolled: false });
    renderRouter(PATHS.HOME);
    expect(
      await screen.findByRole('heading', { name: 'Activate Branch Terminal' })
    ).toBeDefined();
    expect(
      screen.queryByText('Multi-Branch Pharmacy ERP · Cloud + Offline POS')
    ).toBeNull();
    cleanup();

    // Enrolled -> /login (without Back to home link)
    setMockLocalNodeState({ is_enrolled: true });
    renderRouter(PATHS.HOME);
    expect(
      await screen.findByRole('heading', { name: 'Sign in' })
    ).toBeDefined();
    expect(screen.queryByRole('link', { name: 'Back to home' })).toBeNull();
    expect(
      screen.queryByText('Multi-Branch Pharmacy ERP · Cloud + Offline POS')
    ).toBeNull();
    cleanup();

    // Unreachable -> Wave 1 recovery screen
    server.use(
      http.get('*/api/v1/local-node/status', () => HttpResponse.error())
    );
    renderRouter(PATHS.HOME);
    expect(
      await screen.findByText('Branch terminal service offline')
    ).toBeDefined();
    expect(screen.getByRole('button', { name: 'Retry' })).toBeDefined();
    expect(
      screen.getByRole('button', { name: 'Switch to Central Office' })
    ).toBeDefined();
  });

  it('renders authenticated DashboardPage inside AppShell at / with Home document title', async () => {
    useAuthStore.setState({
      currentUser: buildUser({ runtime_mode: 'Cloud' }),
      organizationCode: 'MEDCARE',
      isAuthenticated: true,
      isInitializing: false,
    });

    renderRouter(PATHS.HOME);

    expect(await screen.findByRole('heading', { name: 'Home' })).toBeDefined();
    expect(document.title).toBe('Home · ForgeERP');
    expect(
      screen.queryByText('Multi-Branch Pharmacy ERP · Cloud + Offline POS')
    ).toBeNull();
  });

  it('renders StageGate unavailable screen (not 403) on direct Stage 2 routes when server reports stage 1 or capabilities fail', async () => {
    useAuthStore.setState({
      currentUser: buildUser({
        runtime_mode: 'Cloud',
        scopes: ['inventory:read', 'sales:read', 'sales:write'],
      }),
      organizationCode: 'MEDCARE',
      isAuthenticated: true,
      isInitializing: false,
    });

    const stage2Paths = [
      PATHS.SALES_ORDERS,
      buildSalesOrderDetailPath(MOCK_SALES_IDS.ORDER_DT_COMPLETED_PARTIAL),
      PATHS.SALES_INVOICES,
      buildSalesInvoiceDetailPath(MOCK_SALES_IDS.INVOICE_DT_PARTIAL_RETURN),
      PATHS.SALES_RETURNS,
      buildSalesReturnDetailPath(MOCK_SALES_IDS.RETURN_DT_RESTOCK),
    ];

    for (const path of stage2Paths) {
      renderRouter(path);
      expect(await screen.findByTestId('stage-gate-unavailable')).toBeDefined();
      expect(screen.queryByTestId('role-gate-forbidden')).toBeNull();
      expect(screen.queryByRole('link', { name: 'Sales Orders' })).toBeNull();
      expect(screen.queryByRole('link', { name: 'Sales Invoices' })).toBeNull();
      expect(screen.queryByRole('link', { name: 'Sales Returns' })).toBeNull();
      cleanup();
    }

    server.use(
      http.get('*/api/v1/canonical/capabilities', () =>
        HttpResponse.json(
          {
            error: {
              code: 'INTERNAL_SERVER_ERROR',
              message: 'Capabilities offline',
              details: [],
              trace_id: 'trace-router-cap-503',
            },
          },
          { status: 503 }
        )
      )
    );

    renderRouter(PATHS.SALES_ORDERS);
    expect(await screen.findByTestId('stage-gate-unavailable')).toBeDefined();
    expect(screen.queryByTestId('role-gate-forbidden')).toBeNull();
    expect(screen.queryByRole('link', { name: 'Sales Orders' })).toBeNull();
  });

  it('renders 403 Forbidden (Required permissions: sales:read) when stage is 2 and sales:read scope is missing', async () => {
    setMockCapabilities({ stage: 2, runtime_mode: 'BranchLocal' });
    useAuthStore.setState({
      currentUser: buildUser({
        username: 'cashier@medcare.test',
        role: 'Cashier',
        branch_scope: 'ASSIGNED',
        branch_ids: [BRANCH_DT_ID],
        scopes: ['inventory:read'],
        runtime_mode: 'BranchLocal',
      }),
      organizationCode: 'MEDCARE',
      activeBranchId: BRANCH_DT_ID,
      isAuthenticated: true,
      isInitializing: false,
    });

    for (const path of [
      PATHS.SALES_ORDERS,
      PATHS.SALES_INVOICES,
      PATHS.SALES_RETURNS,
    ]) {
      renderRouter(path);
      expect(await screen.findByTestId('role-gate-forbidden')).toBeDefined();
      expect(
        screen.getByText('Required permissions: sales:read')
      ).toBeDefined();
      cleanup();
    }
  });

  it.each([2, 3] as const)(
    'opens all 6 local sales routes with sales:read on stage %i',
    async (stage) => {
      setMockCapabilities({ stage, runtime_mode: 'BranchLocal' });
      setMockLocalNodeState({ is_enrolled: true });
      tokenStorage.setActiveNode('branchLocal');
      syncApiClientBaseUrl('branchLocal');
      const currentUser = await loginMockSalesUser('cashier');
      useAuthStore.setState({
        currentUser,
        activeNode: 'branchLocal',
        organizationCode: 'MEDCARE',
        activeBranchId: BRANCH_DT_ID,
        isAuthenticated: true,
        isInitializing: false,
      });

      renderRouter(PATHS.SALES_ORDERS);
      await waitFor(() => expect(document.title).toBe('POS · ForgeERP'));
      expect(await screen.findByRole('heading', { name: 'POS' })).toBeDefined();
      expect(screen.getByRole('link', { name: 'POS' })).toBeDefined();
      expect(
        screen.getByRole('link', { name: 'Sales & Returns' })
      ).toBeDefined();
      cleanup();

      renderRouter(
        buildSalesOrderDetailPath(MOCK_SALES_IDS.ORDER_DT_COMPLETED_PARTIAL)
      );
      expect(
        await screen.findByRole('link', { name: /Back to POS/i })
      ).toBeDefined();
      expect(within(getTopbar()).getByText('POS')).toBeDefined();
      expect(document.title).toBe('Sales Order Details · ForgeERP');
      expect(
        await screen.findByRole('button', { name: 'Copy order number' })
      ).toBeDefined();
      cleanup();

      renderRouter(PATHS.SALES_INVOICES);
      await waitFor(() =>
        expect(document.title).toBe('Sales & Returns · ForgeERP')
      );
      expect(
        await screen.findByRole('heading', { name: 'Sales & Returns' })
      ).toBeDefined();
      cleanup();

      renderRouter(
        buildSalesInvoiceDetailPath(MOCK_SALES_IDS.INVOICE_DT_PARTIAL_RETURN)
      );
      expect(
        await screen.findByRole('link', { name: /Back to invoices/i })
      ).toBeDefined();
      expect(within(getTopbar()).getByText('Sales & Returns')).toBeDefined();
      expect(document.title).toBe('Sales Invoice Details · ForgeERP');
      expect(
        await screen.findByRole('button', { name: 'Copy invoice number' })
      ).toBeDefined();
      cleanup();

      renderRouter(PATHS.SALES_RETURNS);
      await waitFor(() =>
        expect(document.title).toBe('Sales & Returns · ForgeERP')
      );
      expect(
        await screen.findByRole('heading', { name: 'Sales & Returns' })
      ).toBeDefined();
      cleanup();

      renderRouter(
        buildSalesReturnDetailPath(MOCK_SALES_IDS.RETURN_DT_RESTOCK)
      );
      expect(
        await screen.findByRole('link', { name: /Back to returns/i })
      ).toBeDefined();
      expect(within(getTopbar()).getByText('Sales & Returns')).toBeDefined();
      expect(document.title).toBe('Sales Return Details · ForgeERP');
      expect(
        await screen.findByRole('button', { name: 'Copy return number' })
      ).toBeDefined();
    }
  );

  it.each([2, 3] as const)(
    'redirects Cloud /sales-orders to /sales-invoices and renders context-aware back links + Sales & Returns topbar on /sales-orders/:id (stage %i)',
    async (stage) => {
      const user = userEvent.setup();
      setMockCapabilities({ stage, runtime_mode: 'Cloud' });
      const currentUser = await loginMockSalesUser(ADMIN_MOCK_USER.username);
      useAuthStore.setState({
        currentUser: {
          ...currentUser,
          runtime_mode: 'Cloud',
          scopes: ['inventory:read', 'sales:read'],
        },
        organizationCode: 'MEDCARE',
        isAuthenticated: true,
        isInitializing: false,
      });

      const { memoryRouter } = renderRouter(PATHS.SALES_ORDERS);
      expect(
        await screen.findByRole('heading', { name: 'Sales & Returns' })
      ).toBeDefined();
      expect(memoryRouter.state.location.pathname).toBe(PATHS.SALES_INVOICES);
      expect(screen.queryByRole('link', { name: 'POS' })).toBeNull();
      expect(within(getTopbar()).queryByText('POS')).toBeNull();
      expect(within(getTopbar()).getByText('Sales & Returns')).toBeDefined();
      cleanup();

      // Direct visit to COMPLETED order on Cloud: Topbar says Sales & Returns (never POS) & Back goes to /sales-invoices (not ?tab=held)
      renderRouter(
        buildSalesOrderDetailPath(MOCK_SALES_IDS.ORDER_DT_COMPLETED_PARTIAL)
      );
      const backCompleted = await screen.findByRole('link', {
        name: 'Back to Sales & Returns',
      });
      expect(backCompleted.getAttribute('href')).toBe(PATHS.SALES_INVOICES);
      expect(within(getTopbar()).queryByText('POS')).toBeNull();
      expect(within(getTopbar()).getByText('Sales & Returns')).toBeDefined();
      cleanup();

      // Opening source order from SalesInvoiceDetailPage returns to that invoice via Back to Invoice
      renderRouter(
        buildSalesInvoiceDetailPath(MOCK_SALES_IDS.INVOICE_DT_PARTIAL_RETURN)
      );
      await user.click(
        await screen.findByRole('link', { name: 'View source order' })
      );
      const backToInvoice = await screen.findByRole('link', {
        name: 'Back to Invoice',
      });
      expect(backToInvoice.getAttribute('href')).toBe(
        buildSalesInvoiceDetailPath(MOCK_SALES_IDS.INVOICE_DT_PARTIAL_RETURN)
      );
      expect(within(getTopbar()).getByText('Sales & Returns')).toBeDefined();
    }
  );

  it('opens /change-password for Admin, Pharmacist, and Cashier on both Cloud and BranchLocal', async () => {
    for (const role of ['Admin', 'Pharmacist', 'Cashier'] as const) {
      for (const runtimeMode of ['Cloud', 'BranchLocal'] as const) {
        useAuthStore.setState({
          activeNode: runtimeMode === 'BranchLocal' ? 'branchLocal' : 'cloud',
          currentUser: buildUser({
            username: `${role.toLowerCase()}@medcare.test`,
            role,
            branch_scope:
              role === 'Admin' && runtimeMode === 'Cloud' ? 'ALL' : 'ASSIGNED',
            branch_ids:
              role === 'Admin' && runtimeMode === 'Cloud' ? [] : [BRANCH_DT_ID],
            scopes:
              role === 'Admin'
                ? ['user:admin', 'inventory:read']
                : ['inventory:read'],
            runtime_mode: runtimeMode,
          }),
          organizationCode: 'MEDCARE',
          activeBranchId:
            role === 'Admin' && runtimeMode === 'Cloud' ? null : BRANCH_DT_ID,
          isAuthenticated: true,
          isInitializing: false,
        });

        setMockCapabilities({ stage: 2, runtime_mode: runtimeMode });
        renderRouter(PATHS.CHANGE_PASSWORD);
        expect(
          Boolean(screen.queryByRole('link', { name: 'Change password' }))
        ).toBe(runtimeMode === 'Cloud');

        expect(
          await screen.findByRole('heading', { name: 'Change Password' })
        ).toBeDefined();
        if (runtimeMode === 'BranchLocal') {
          expect(
            screen.getByText(
              'Password changes must be performed while connected to Cloud Hub (and will sync automatically to this branch).'
            )
          ).toBeDefined();
          expect(screen.queryByLabelText('Current password')).toBeNull();
        } else {
          expect(screen.getByLabelText('Current password')).toBeDefined();
        }

        cleanup();
      }
    }
  });
});

it.each(['Retry', 'Switch to Central Office'])(
  'gates local startup and recovers with %s',
  async (action) => {
    const user = userEvent.setup();
    tokenStorage.setActiveNode('branchLocal');
    syncApiClientBaseUrl('branchLocal');
    useAuthStore.setState({ activeNode: 'branchLocal' });
    let calls = 0;
    server.use(
      http.get('*/api/v1/local-node/status', () => {
        calls++;
        if (calls === 1) return HttpResponse.error();
        return HttpResponse.json({
          runtime_mode: 'BranchLocal',
          is_enrolled: false,
          branch_id: null,
          branch_name: null,
          branch_code: null,
          last_bootstrap_at: null,
          organization_id: null,
          cloud_base_url: null,
          pending_outbox_count: 0,
        });
      })
    );
    renderRouter(PATHS.LOGIN);
    expect(screen.getByText(/Connecting to branch terminal/)).toBeDefined();
    expect(
      await screen.findByText('Branch terminal service offline')
    ).toBeDefined();
    expect(screen.queryByRole('heading', { name: 'Sign in' })).toBeNull();
    await user.click(screen.getByRole('button', { name: action }));
    expect(
      await screen.findByRole('heading', {
        name: action === 'Retry' ? 'Activate Branch Terminal' : 'Sign in',
      })
    ).toBeDefined();
    if (action !== 'Retry') expect(calls).toBe(1);
  }
);
async function getStatusPill(pending: number): Promise<HTMLElement> {
  const pattern =
    pending > 0
      ? new RegExp(`MedCare - Downtown Flagship · ${pending} pending`, 'i')
      : /MedCare - Downtown Flagship · Synced/i;
  return screen.findByRole('button', { name: pattern });
}
async function clickPopoverSyncNow(
  user: ReturnType<typeof userEvent.setup>,
  pending: number
) {
  const pill = await getStatusPill(pending);
  if (pill.getAttribute('aria-expanded') !== 'true') {
    await user.click(pill);
  }
  const btn = await within(getTopbar()).findByRole('button', {
    name: 'Sync Now',
  });
  await user.click(btn);
}
async function startSyncedWorkspace(path: string, pending = 0) {
  setMockCapabilities({ stage: 2, runtime_mode: 'BranchLocal' });
  setMockLocalNodeState({ is_enrolled: true, pending_outbox_count: pending });
  tokenStorage.setActiveNode('branchLocal');
  syncApiClientBaseUrl('branchLocal');
  const currentUser = await loginMockSalesUser(ADMIN_MOCK_USER.username);
  useAuthStore.setState({
    currentUser,
    activeBranchId: BRANCH_DT_ID,
    organizationCode: 'MEDCARE',
    isAuthenticated: true,
    activeNode: 'branchLocal',
  });
  const view = renderRouter(path);
  await getStatusPill(pending);
  return { ...view, currentUser };
}

describe('BranchLocal Sync Now', () => {
  it.each([
    { kind: 'pull', pull: 1, bootstrap: false, uploaded: 0 },
    { kind: 'bootstrap', pull: 0, bootstrap: true, uploaded: 0 },
    { kind: 'upload', pull: 0, bootstrap: false, uploaded: 2 },
    { kind: 'unchanged', pull: 0, bootstrap: false, uploaded: 0 },
  ])(
    'refreshes active branch reads and stale pages after $kind',
    async ({ kind, pull, bootstrap, uploaded }) => {
      const user = userEvent.setup();
      const reads: string[] = [];
      const listener = ({ request }: { request: Request }) => {
        if (request.method === 'GET') reads.push(new URL(request.url).pathname);
      };
      server.events.on('request:start', listener);
      onTestFinished(() =>
        server.events.removeListener('request:start', listener)
      );
      const { queryClient } = await startSyncedWorkspace(
        PATHS.INVENTORY,
        uploaded
      );
      await screen.findByText('Augmentin 1g Film-Coated Tablets');
      const product = MOCK_PRODUCT_IDS.PANADOL_EXTRA;
      const inactive = [
        productsKeys.detail(product),
        productsKeys.uoms(product),
        productsKeys.reorderRule(BRANCH_DT_ID, product),
        productsKeys.categoryLists(),
        inventoryKeys.summary({ branch_id: BRANCH_DT_ID, product_id: product }),
        inventoryKeys.transactionList({ branch_id: BRANCH_DT_ID, page: 3 }),
        inventoryKeys.batchLists(),
        salesKeys.invoices.lists(),
        salesKeys.returns.lists(),
        salesKeys.orders.lists(),
        branchesKeys.detail(BRANCH_DT_ID),
        employeesKeys.lists(),
        usersKeys.lists(),
      ];
      for (const key of inactive) queryClient.setQueryData(key, []);
      const dashboard = dashboardKeys.overview(BRANCH_DT_ID);
      queryClient.setQueryData(dashboard, []);
      server.use(
        http.post('*/api/v1/local-node/sync-now', () => {
          setMockLocalNodeState({ pending_outbox_count: 0 });
          return HttpResponse.json({
            executed: true,
            synced_operations_count: uploaded,
            pull_pages_applied: pull,
            bootstrap_applied: bootstrap,
            conflict_halted: false,
            had_transient_failure: false,
            pending_outbox_count: 0,
          });
        })
      );
      await waitFor(() => expect(queryClient.isFetching()).toBe(0));
      reads.length = 0;
      await clickPopoverSyncNow(user, uploaded);
      await waitFor(() => expect(queryClient.isMutating()).toBe(0));
      const hits = (path: string) =>
        reads.filter((value) => value.endsWith(path)).length;
      expect(hits('/local-node/status')).toBe(1);
      expect(hits('/auth/me')).toBe(pull || bootstrap ? 1 : 0);
      expect(hits('/inventory/balances')).toBe(kind === 'unchanged' ? 0 : 1);
      // StockAlertSummaryBar keeps dashboard overview active on /inventory, so sync refetches it immediately.
      expect(
        hits('/dashboard/overview') === 1 ||
          Boolean(queryClient.getQueryState(dashboard)?.isInvalidated)
      ).toBe(true);
      for (const key of inactive)
        expect(
          queryClient.getQueryState(key)?.isInvalidated,
          JSON.stringify(key)
        ).toBe(kind !== 'unchanged');
      expect(await getStatusPill(0)).toBeDefined();
    }
  );

  it('refreshes visible balances and the active ledger after sync without navigating away', async () => {
    const user = userEvent.setup();
    onTestFinished(() => {
      resetMockInventory();
    });
    const { queryClient } = await startSyncedWorkspace(PATHS.INVENTORY);
    await screen.findByText('400');
    let syncCount = 0;
    server.use(
      http.post('*/api/v1/local-node/sync-now', () => {
        syncCount++;
        seedMockInventoryBalances(
          INITIAL_BALANCES.map((b, idx) =>
            idx === 0
              ? {
                  ...b,
                  on_hand_qty_base: b.on_hand_qty_base + 17,
                  available_qty_base: b.available_qty_base + 17,
                }
              : b
          )
        );
        return HttpResponse.json({
          executed: true,
          synced_operations_count: 0,
          pull_pages_applied: 1,
          bootstrap_applied: false,
          conflict_halted: false,
          had_transient_failure: false,
          pending_outbox_count: 0,
        });
      }),
      http.get('*/api/v1/inventory/transactions', ({ request }) => {
        if (syncCount < 2) return undefined;
        return HttpResponse.json({
          items: [
            {
              ...INITIAL_TRANSACTIONS[0],
              inventory_txn_id: crypto.randomUUID(),
              transaction_no: 'TXN-2026-000099',
            },
            ...INITIAL_TRANSACTIONS.filter(
              (tx) => tx.branch_id === BRANCH_DT_ID
            ),
          ],
          page: 1,
          page_size: Number(
            new URL(request.url).searchParams.get('page_size') ?? 25
          ),
          total_count:
            1 +
            INITIAL_TRANSACTIONS.filter((tx) => tx.branch_id === BRANCH_DT_ID)
              .length,
          next_cursor: null,
        });
      })
    );
    await clickPopoverSyncNow(user, 0);
    await screen.findByText('417');
    await waitFor(() => expect(queryClient.isMutating()).toBe(0));
    await user.click(screen.getByRole('tab', { name: 'Adjust Stock' }));
    await user.click(
      screen.getByRole('button', { name: 'View Stock History' })
    );
    await screen.findByText('TXN-2026-000002');
    expect(screen.queryByText('TXN-2026-000099')).toBeNull();
    await clickPopoverSyncNow(user, 0);
    await screen.findByText('TXN-2026-000099');
    expect(syncCount).toBe(2);
  });

  it('refreshes the alert rule for an open lot and replaces stale data with retry on failure', async () => {
    vi.useFakeTimers({ toFake: ['Date'] });
    vi.setSystemTime(new Date('2026-12-01T12:00:00Z'));
    onTestFinished(() => {
      vi.useRealTimers();
    });
    const user = userEvent.setup();
    const { queryClient } = await startSyncedWorkspace(PATHS.INVENTORY);
    const product = INITIAL_PRODUCTS.find(
      (p) => p.product_id === MOCK_PRODUCT_IDS.AUGMENTIN_1G
    );
    if (!product) throw new Error('Missing Augmentin fixture');
    await user.click(
      await screen.findByRole('button', {
        name: /Toggle batch breakdown for Augmentin/,
      })
    );
    await within(screen.getAllByRole('table')[1]).findByText('Expiring soon');
    let ruleReads = 0;
    server.use(
      http.get('*/api/v1/products', () => {
        ruleReads++;
        if (ruleReads === 1) return HttpResponse.error();
        const items = INITIAL_PRODUCTS.map((item) =>
          item.product_id === product.product_id
            ? { ...item, expiry_alert_days: 1 }
            : item
        );
        return HttpResponse.json({
          items,
          page: 1,
          page_size: 200,
          total_count: items.length,
          next_cursor: null,
        });
      })
    );
    await clickPopoverSyncNow(user, 0);
    const retry = await screen.findByRole('button', {
      name: 'Retry expiry alert rule',
    });
    expect(
      within(screen.getAllByRole('table')[1]).queryByText('Expiring soon')
    ).toBeNull();
    expect(screen.getByText('MEDCARE-LOT-2602')).toBeDefined();
    await user.click(retry);
    await waitFor(() => expect(queryClient.isFetching()).toBe(0));
    await waitFor(() =>
      expect(
        screen.queryByRole('button', { name: 'Retry expiry alert rule' })
      ).toBeNull()
    );
    expect(ruleReads).toBe(2);
    expect(
      within(screen.getAllByRole('table')[1]).queryByText('Expiring soon')
    ).toBeNull();
    expect(screen.getByText('MEDCARE-LOT-2602')).toBeDefined();
  });

  it('updates a price and current permissions from the sync without a reload', async () => {
    const user = userEvent.setup();
    const { currentUser } = await startSyncedWorkspace(PATHS.PRODUCTS);
    await screen.findByText('EGP 2.50');
    expect(currentUser.scopes).toContain('return:write');
    let pulled = false;
    server.use(
      http.post('*/api/v1/local-node/sync-now', () => {
        pulled = true;
        return HttpResponse.json({
          executed: true,
          synced_operations_count: 0,
          pull_pages_applied: 1,
          bootstrap_applied: false,
          conflict_halted: false,
          had_transient_failure: false,
          pending_outbox_count: 0,
        });
      }),
      http.get('*/api/v1/auth/me', () =>
        pulled
          ? HttpResponse.json({
              ...currentUser,
              scopes: currentUser.scopes.filter(
                (scope) => scope !== 'return:write'
              ),
            })
          : undefined
      ),
      http.get('*/api/v1/products', ({ request }) => {
        if (!pulled) return undefined;
        const products = INITIAL_PRODUCTS.map((p) =>
          p.product_id !== MOCK_PRODUCT_IDS.PANADOL_EXTRA
            ? p
            : {
                ...p,
                uoms: p.uoms.map((u) =>
                  u.is_base ? { ...u, sale_unit_price: 7.25 } : u
                ),
              }
        );
        return HttpResponse.json({
          items: products,
          page: 1,
          page_size: Number(new URL(request.url).searchParams.get('page_size')),
          total_count: products.length,
          next_cursor: null,
        });
      })
    );
    await clickPopoverSyncNow(user, 0);
    expect(await screen.findByText('EGP 7.25')).toBeDefined();
    expect(screen.queryByText('EGP 2.50')).toBeNull();
    expect(useAuthStore.getState().currentUser?.scopes).not.toContain(
      'return:write'
    );
    expect(useAuthStore.getState().activeBranchId).toBe(BRANCH_DT_ID);
  });

  it('keeps the three purchase operations queued on failure and retries through sync-now only', async () => {
    const user = userEvent.setup();
    const outbox = [
      'RECEIVE_PURCHASE_ORDER',
      'CANCEL_REMAINING_PURCHASE_ORDER',
      'POST_VENDOR_RETURN',
    ];
    const { queryClient } = await startSyncedWorkspace(
      PATHS.HOME,
      outbox.length
    );
    const pill = await getStatusPill(outbox.length);
    await user.click(pill);
    const button = await within(getTopbar()).findByRole('button', {
      name: 'Sync Now',
    });
    expect(
      within(screen.getByRole('main')).queryByRole('button', {
        name: 'Sync Now',
      })
    ).toBeNull();
    const posts: string[] = [];
    const observe = ({ request }: { request: Request }) => {
      if (request.method === 'POST') posts.push(new URL(request.url).pathname);
    };
    server.events.on('request:start', observe);
    onTestFinished(() =>
      server.events.removeListener('request:start', observe)
    );
    let complete: (() => void) | undefined;
    const gate = new Promise<void>((resolve) => {
      complete = resolve;
    });
    setMockLocalNodeState({ had_transient_failure: true });
    server.use(
      http.post(
        '*/api/v1/local-node/sync-now',
        async () => {
          await gate;
          return undefined;
        },
        { once: true }
      )
    );
    await user.click(button);
    try {
      await waitFor(() =>
        expect(button.getAttribute('aria-busy')).toBe('true')
      );
      await user.click(button);
    } finally {
      complete?.();
    }
    await waitFor(() => expect(queryClient.isMutating()).toBe(0));
    expect(posts).toEqual(['/api/v1/local-node/sync-now']);
    expect(await getStatusPill(3)).toBeDefined();
    setMockLocalNodeState({ had_transient_failure: false });
    await user.click(button);
    await getStatusPill(0);
    expect(posts).toEqual([
      '/api/v1/local-node/sync-now',
      '/api/v1/local-node/sync-now',
    ]);
  });

  it('wires Cloud Dashboard Smart Stock Alerts audit link and Inventory AI risk indicators via router', async () => {
    setMockCapabilities({ stage: 2, runtime_mode: 'Cloud' });
    const currentUser = await loginMockSalesUser(ADMIN_MOCK_USER.username);
    useAuthStore.setState({
      currentUser,
      activeBranchId: null,
      organizationCode: 'MEDCARE',
      isAuthenticated: true,
      activeNode: 'cloud',
    });

    const dash = renderRouter(PATHS.HOME);
    expect(await screen.findByText('Smart Stock Alerts')).toBeDefined();
    expect(
      (
        await screen.findByRole('link', { name: /Pending Approvals/i })
      ).getAttribute('href')
    ).toBe(`${PATHS.AI}?tab=approvals`);
    dash.unmount();

    renderRouter(PATHS.INVENTORY);
    expect(await screen.findByText(/AI stock alerts:/i)).toBeDefined();
  });

  it('routes /ai and redirects /audit?tab=ai for Cloud Admin and Pharmacist while blocking Cashier (403) and BranchLocal', async () => {
    setMockCapabilities({ stage: 2, runtime_mode: 'Cloud' });
    const adminUser = await loginMockSalesUser(ADMIN_MOCK_USER.username);
    useAuthStore.setState({
      currentUser: adminUser,
      activeBranchId: null,
      organizationCode: 'MEDCARE',
      isAuthenticated: true,
      activeNode: 'cloud',
    });

    const adminView = renderRouter(PATHS.AI);
    expect(
      await screen.findByRole('heading', { name: 'AI Insights' })
    ).toBeDefined();
    expect(screen.getByRole('tab', { name: 'Smart Alerts' })).toBeDefined();
    expect(
      screen.getByRole('tab', { name: 'Pending Approvals' })
    ).toBeDefined();
    expect(screen.getByRole('tab', { name: 'Demand Forecasts' })).toBeDefined();
    expect(
      screen.getByRole('button', { name: /AI Sync & Job Health/i })
    ).toBeDefined();
    adminView.unmount();

    const redirectView = renderRouter(`${PATHS.AUDIT}?tab=ai`);
    expect(
      await screen.findByRole('heading', { name: 'AI Insights' })
    ).toBeDefined();
    redirectView.unmount();

    const pharmUser = await loginMockSalesUser(PHARMACIST_MOCK_USER.username);
    useAuthStore.setState({
      currentUser: pharmUser,
      activeBranchId: MOCK_BRANCH_IDS.DOWNTOWN,
      organizationCode: 'MEDCARE',
      isAuthenticated: true,
      activeNode: 'cloud',
    });
    const pharmView = renderRouter(PATHS.AI);
    expect(
      await screen.findByRole('heading', { name: 'AI Insights' })
    ).toBeDefined();
    expect(
      screen.queryByRole('button', { name: /AI Sync & Job Health/i })
    ).toBeNull();
    pharmView.unmount();

    // Cashier on Cloud -> 403
    useAuthStore.setState({
      currentUser: buildUser({
        username: 'cashier@medcare.test',
        role: 'Cashier',
        branch_scope: 'ASSIGNED',
        branch_ids: [BRANCH_DT_ID],
        scopes: ['inventory:read', 'sales:read', 'sales:write'],
        runtime_mode: 'Cloud',
      }),
      activeBranchId: BRANCH_DT_ID,
      organizationCode: 'MEDCARE',
      isAuthenticated: true,
      activeNode: 'cloud',
    });
    const cashierView = renderRouter(PATHS.AI);
    expect(await screen.findByTestId('role-gate-forbidden')).toBeDefined();
    cashierView.unmount();

    // Admin on BranchLocal -> blocked by RuntimeGate
    setMockCapabilities({ stage: 2, runtime_mode: 'BranchLocal' });
    setMockLocalNodeState({ is_enrolled: true });
    tokenStorage.setActiveNode('branchLocal');
    syncApiClientBaseUrl('branchLocal');
    useAuthStore.setState({
      currentUser: buildUser({
        role: 'Admin',
        runtime_mode: 'BranchLocal',
        branch_scope: 'ASSIGNED',
        branch_ids: [BRANCH_DT_ID],
      }),
      activeBranchId: BRANCH_DT_ID,
      organizationCode: 'MEDCARE',
      isAuthenticated: true,
      activeNode: 'branchLocal',
    });
    renderRouter(PATHS.AI);
    expect(await screen.findByTestId('role-gate-forbidden')).toBeDefined();
  });
});

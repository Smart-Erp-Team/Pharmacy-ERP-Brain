/** @vitest-environment jsdom */
import {
  describe,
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
  renderHook,
  cleanup,
  render,
  screen,
  within,
} from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { createMemoryRouter, RouterProvider } from 'react-router-dom';
import { branchesKeys } from '../features/branches/hooks/branchesKeys';
import { syncApiClientBaseUrl } from '../lib/api/client';
import { normalizeCurrentUser } from '../lib/api/normalizers';
import { tokenStorage } from '../lib/auth/tokenStorage';
import {
  handlers,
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
  return { ...view, queryClient };
};

const getTopbar = (): HTMLElement => {
  const [topbar] = screen.getAllByRole('banner');
  if (!topbar) {
    throw new Error('Expected Topbar banner element to be rendered');
  }
  return topbar;
};

beforeAll(() => server.listen());

beforeEach(() => {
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
  server.resetHandlers();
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
  it('refreshes the active Dashboard draft counter immediately on create and cancel', async () => {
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
    const expectDrafts = async (count: string) => {
      const tile = await screen.findByRole('link', {
        name: /Open Draft Orders/i,
      });
      expect(await within(tile).findByText(count)).toBeDefined();
    };
    await expectDrafts('1');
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
    await expectDrafts('2');
    await act(() =>
      result.current.cancel.mutateAsync({
        branchId,
        orderId: created.sales_order_id,
        payload: { reason: 'Customer left' },
      })
    );
    await expectDrafts('1');
  });

  it('opens an organization screen for an Admin on Cloud and renders shell context', () => {
    useAuthStore.setState({
      currentUser: buildUser({ runtime_mode: 'Cloud' }),
      organizationCode: 'MEDCARE',
      isAuthenticated: true,
      isInitializing: false,
    });

    renderRouter('/branches');

    expect(screen.getByRole('heading', { name: 'Branches' })).toBeDefined();
    expect(screen.getByText('admin@medcare.test')).toBeDefined();
    expect(screen.getByText('MEDCARE')).toBeDefined();
    expect(
      screen.getByRole('option', {
        name: 'MED-DT — MedCare - Downtown Flagship',
      })
    ).toBeDefined();
  });

  it('opens employees and user accounts for an Admin on the Cloud runtime', () => {
    useAuthStore.setState({
      currentUser: buildUser({ runtime_mode: 'Cloud' }),
      organizationCode: 'MEDCARE',
      isAuthenticated: true,
      isInitializing: false,
    });

    renderRouter('/employees');
    expect(screen.getByRole('heading', { name: 'Employees' })).toBeDefined();

    cleanup();
    renderRouter('/users');
    expect(
      screen.getByRole('heading', { name: 'User Accounts' })
    ).toBeDefined();
  });

  it('opens /branches for Pharmacist and Cashier on both Cloud and BranchLocal while blocking /employees and /users with 403', () => {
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
        expect(screen.getByRole('heading', { name: 'Branches' })).toBeDefined();
        cleanup();

        for (const adminOnlyPath of ['/employees', '/users']) {
          renderRouter(adminOnlyPath);
          expect(screen.getByTestId('role-gate-forbidden')).toBeDefined();
          cleanup();
        }
      }
    }
  });

  it('opens /branches, /employees, and /users in read-only mode for an Admin on BranchLocal', () => {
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
    expect(screen.getByRole('heading', { name: 'Branches' })).toBeDefined();
    expect(
      screen.getByText(
        'Branch changes and enrollment tokens require the Cloud deployment.'
      )
    ).toBeDefined();
    cleanup();

    renderRouter('/employees');
    expect(screen.getByRole('heading', { name: 'Employees' })).toBeDefined();
    expect(
      screen.getByText('Employee changes require the Cloud deployment.')
    ).toBeDefined();
    cleanup();

    renderRouter('/users');
    expect(
      screen.getByRole('heading', { name: 'User Accounts' })
    ).toBeDefined();
    expect(
      screen.getByText('User account changes require the Cloud deployment.')
    ).toBeDefined();
  });

  it('allows /branches for Admin on Cloud without user:admin while gating /employees and /users on user:admin', () => {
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
    expect(screen.getByRole('heading', { name: 'Branches' })).toBeDefined();
    cleanup();

    for (const path of ['/employees', '/users']) {
      renderRouter(path);
      expect(screen.getByTestId('role-gate-forbidden')).toBeDefined();
      expect(
        screen.getByText('Required permissions: user:admin')
      ).toBeDefined();
      cleanup();
    }
  });

  it('shows the 403 screen when inventory:read scope is missing on /inventory or /products', () => {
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
      expect(screen.getByTestId('role-gate-forbidden')).toBeDefined();
      expect(
        screen.getByText('Required permissions: inventory:read')
      ).toBeDefined();
      cleanup();
    }
  });

  it('opens /products when inventory:read scope is present for any role on either runtime', () => {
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

    expect(screen.getByRole('heading', { name: 'Products' })).toBeDefined();
    expect(
      screen.getByText('MED-DT — MedCare - Downtown Flagship')
    ).toBeDefined();
  });

  it('opens the inventory screen for every role on both runtimes', () => {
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

    expect(screen.getByRole('heading', { name: 'Inventory' })).toBeDefined();
    expect(
      screen.getByText('MED-DT — MedCare - Downtown Flagship')
    ).toBeDefined();
  });

  it('opens /branch-enrollment publicly without authentication', () => {
    renderRouter('/branch-enrollment');

    expect(
      screen.getByRole('heading', { name: 'Branch Enrollment' })
    ).toBeDefined();
  });

  it('opens /activate-branch publicly without authentication', () => {
    renderRouter(PATHS.ACTIVATE_BRANCH);

    expect(
      screen.getByRole('heading', { name: 'Activate Branch Terminal' })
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

  it('shows the 404 screen for an unknown route', () => {
    useAuthStore.setState({
      currentUser: buildUser(),
      organizationCode: 'MEDCARE',
      isAuthenticated: true,
      isInitializing: false,
    });

    renderRouter('/does-not-exist');

    expect(screen.getByTestId('not-found')).toBeDefined();
    expect(
      screen.getByRole('heading', { name: '404 Not Found' })
    ).toBeDefined();
  });

  it('sends an unauthenticated visitor to the login screen', () => {
    useAuthStore.setState({
      currentUser: null,
      organizationCode: null,
      activeBranchId: null,
      isAuthenticated: false,
      isInitializing: false,
    });

    renderRouter('/inventory');

    expect(screen.getByRole('heading', { name: 'Sign in' })).toBeDefined();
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

  it('opens all 6 Stage 2 list and detail routes when stage is 2 with sales:read, showing Stage 2 sidebar links and contextual Topbar labels', async () => {
    setMockCapabilities({ stage: 2, runtime_mode: 'BranchLocal' });
    useAuthStore.setState({
      currentUser: buildUser({
        username: 'cashier@medcare.test',
        role: 'Cashier',
        branch_scope: 'ASSIGNED',
        branch_ids: [BRANCH_DT_ID],
        scopes: [
          'inventory:read',
          'sales:read',
          'sales:write',
          'return:read',
          'return:write',
        ],
        runtime_mode: 'BranchLocal',
      }),
      organizationCode: 'MEDCARE',
      activeBranchId: BRANCH_DT_ID,
      isAuthenticated: true,
      isInitializing: false,
    });

    renderRouter(PATHS.SALES_ORDERS);
    expect(
      await screen.findByRole('heading', { name: 'Sales Orders' })
    ).toBeDefined();
    expect(screen.getByRole('link', { name: 'Sales Orders' })).toBeDefined();
    expect(screen.getByRole('link', { name: 'Sales Invoices' })).toBeDefined();
    expect(screen.getByRole('link', { name: 'Sales Returns' })).toBeDefined();
    cleanup();

    renderRouter(
      buildSalesOrderDetailPath(MOCK_SALES_IDS.ORDER_DT_COMPLETED_PARTIAL)
    );
    expect(
      await screen.findByRole('link', { name: /Back to Sales Orders/i })
    ).toBeDefined();
    expect(within(getTopbar()).getByText('Sales Orders')).toBeDefined();
    cleanup();

    renderRouter(PATHS.SALES_INVOICES);
    expect(
      await screen.findByRole('heading', { name: 'Sales Invoices' })
    ).toBeDefined();
    cleanup();

    renderRouter(
      buildSalesInvoiceDetailPath(MOCK_SALES_IDS.INVOICE_DT_PARTIAL_RETURN)
    );
    expect(
      await screen.findByRole('link', { name: /Back to invoices/i })
    ).toBeDefined();
    expect(within(getTopbar()).getByText('Sales Invoices')).toBeDefined();
    cleanup();

    renderRouter(PATHS.SALES_RETURNS);
    expect(
      await screen.findByRole('heading', { name: 'Sales Returns' })
    ).toBeDefined();
    cleanup();

    renderRouter(buildSalesReturnDetailPath(MOCK_SALES_IDS.RETURN_DT_RESTOCK));
    expect(
      await screen.findByRole('link', { name: /Back to returns/i })
    ).toBeDefined();
    expect(within(getTopbar()).getByText('Sales Returns')).toBeDefined();
  });

  it('opens Stage 2 routes in read-only mode on Cloud runtime when stage is 2', async () => {
    setMockCapabilities({ stage: 2, runtime_mode: 'Cloud' });
    useAuthStore.setState({
      currentUser: buildUser({
        runtime_mode: 'Cloud',
        scopes: ['inventory:read', 'sales:read'],
      }),
      organizationCode: 'MEDCARE',
      isAuthenticated: true,
      isInitializing: false,
    });

    renderRouter(PATHS.SALES_ORDERS);
    expect(
      await screen.findByRole('heading', { name: 'Sales Orders' })
    ).toBeDefined();
    expect(screen.getByRole('link', { name: 'Sales Orders' })).toBeDefined();
    expect(screen.getByRole('link', { name: 'Sales Invoices' })).toBeDefined();
    expect(screen.getByRole('link', { name: 'Sales Returns' })).toBeDefined();
  });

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

it.each(['Retry', 'Switch to Cloud Hub'])(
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
    expect(screen.getByText(/Checking BranchLocal/)).toBeDefined();
    expect(
      await screen.findByText('Cannot reach BranchLocal service')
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

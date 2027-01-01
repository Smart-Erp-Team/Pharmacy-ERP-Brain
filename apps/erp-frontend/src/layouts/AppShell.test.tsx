/** @vitest-environment jsdom */
import {
  describe,
  vi,
  it,
  expect,
  beforeEach,
  afterEach,
  beforeAll,
  afterAll,
} from 'vitest';
import { setupServer } from 'msw/node';
import { http, HttpResponse } from 'msw';
import {
  act,
  cleanup,
  fireEvent,
  render,
  screen,
  within,
} from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { toast } from '../lib/toast';
import { ToastHost } from '../components/ui/ToastHost';
import { branchesKeys } from '../features/branches/hooks/branchesKeys';
import { tokenStorage } from '../lib/auth/tokenStorage';
import {
  ADMIN_MOCK_USER,
  handlers,
  PHARMACIST_MOCK_USER,
  resetMockAuth,
  resetMockCapabilities,
  resetMockLocalNode,
  setMockCapabilities,
  setMockLocalNodeState,
} from '../mocks/handlers';
import {
  PATHS,
  buildSalesInvoiceDetailPath,
  buildSalesOrderDetailPath,
  buildSalesReturnDetailPath,
} from '../routes/paths';
import { useAuthStore } from '../stores/authStore';
import { AppShell } from './AppShell';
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

const buildUser = (overrides: Partial<CurrentUser> = {}): CurrentUser => ({
  user_id: '11111111-4444-4111-8111-000000000001',
  employee_id: '11111111-3333-4111-8111-000000000001',
  organization_id: MEDCARE_ORG_ID,
  username: 'admin@medcare.test',
  role: 'Admin',
  branch_scope: 'ALL',
  branch_ids: [],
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

interface RenderShellOptions {
  seedBranches?: BranchDto[];
  initialPath?: string;
}

const activeQueryClients: QueryClient[] = [];

const renderShell = ({
  seedBranches = STAGE1_BRANCHES,
  initialPath = PATHS.HOME,
}: RenderShellOptions = {}) => {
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

  if (seedBranches.length > 0) {
    queryClient.setQueryData<BranchDto[]>(
      branchesKeys.allList({ include_inactive: false }),
      seedBranches
    );
  }

  return render(
    <QueryClientProvider client={queryClient}>
      <MemoryRouter initialEntries={[initialPath]}>
        <Routes>
          <Route
            path={PATHS.ACTIVATE_BRANCH}
            element={<div>Activation Target</div>}
          />
          <Route path={PATHS.LOGIN} element={<div>Login Target</div>} />
          <Route element={<AppShell />}>
            <Route path={PATHS.HOME} element={<div>Overview Content</div>} />
            <Route
              path={PATHS.CHANGE_PASSWORD}
              element={<div>Change Password Target</div>}
            />
            <Route
              path={PATHS.SALES_ORDERS}
              element={<div>Sales Orders List</div>}
            />
            <Route
              path={PATHS.SALES_ORDER_DETAIL}
              element={<div>Sales Order Detail</div>}
            />
            <Route
              path={PATHS.SALES_INVOICES}
              element={<div>Sales Invoices List</div>}
            />
            <Route
              path={PATHS.SALES_INVOICE_DETAIL}
              element={<div>Sales Invoice Detail</div>}
            />
            <Route
              path={PATHS.SALES_RETURNS}
              element={<div>Sales Returns List</div>}
            />
            <Route
              path={PATHS.SALES_RETURN_DETAIL}
              element={<div>Sales Return Detail</div>}
            />
          </Route>
        </Routes>
      </MemoryRouter>
      <ToastHost />
    </QueryClientProvider>
  );
};

function getBranchSelect(): HTMLSelectElement {
  const element = screen.getByLabelText('Active branch');
  if (!(element instanceof HTMLSelectElement)) {
    throw new Error(
      'Expected Active branch control to be an HTMLSelectElement'
    );
  }
  return element;
}

beforeAll(() => server.listen());
afterEach(() => {
  vi.unstubAllEnvs();
  vi.restoreAllMocks();
  window.localStorage.removeItem('erp_sidebar_collapsed');
  server.resetHandlers();
  resetMockAuth();
  resetMockCapabilities();
  resetMockLocalNode();
  toast.dismiss();
  tokenStorage.clearAllNodes();
  tokenStorage.resetActiveNode();
  for (const client of activeQueryClients) {
    client.clear();
  }
  activeQueryClients.length = 0;
  cleanup();
});
afterAll(() => server.close());

beforeEach(() => {
  vi.spyOn(window, 'scrollTo').mockImplementation(() => undefined);
  resetMockAuth();
  resetMockCapabilities();
  resetMockLocalNode();
  tokenStorage.clearAllNodes();
  tokenStorage.resetActiveNode();
  useAuthStore.setState({
    activeNode: 'cloud',
    currentUser: null,
    organizationCode: null,
    activeBranchId: null,
    isAuthenticated: false,
    isInitializing: false,
  });
});

describe('AppShell', () => {
  it('shows the flat username in Sidebar and organizationCode + Central Office in Topbar', () => {
    useAuthStore.setState({
      currentUser: buildUser(),
      organizationCode: 'MEDCARE',
      isAuthenticated: true,
      isInitializing: false,
    });

    renderShell();

    expect(screen.getByText('admin@medcare.test')).toBeDefined();
    expect(
      screen.getByRole('button', { name: /MEDCARE · Central Office/i })
    ).toBeDefined();
    expect(
      within(screen.getByRole('complementary')).queryByText('Cloud')
    ).toBeNull();
  });

  it('shows the organization screens to an Admin on the Cloud runtime without Branch Enrollment', () => {
    useAuthStore.setState({
      currentUser: buildUser(),
      organizationCode: 'MEDCARE',
      isAuthenticated: true,
      isInitializing: false,
    });

    renderShell();

    expect(screen.getByRole('link', { name: 'AI Insights' })).toBeDefined();
    expect(screen.getByRole('link', { name: 'Team & Branches' })).toBeDefined();
    expect(
      screen.getByRole('link', { name: 'Audit & Settings' })
    ).toBeDefined();
    expect(
      screen.queryByRole('link', { name: 'Branch Enrollment' })
    ).toBeNull();
    expect(screen.getByRole('link', { name: 'Medicines' })).toBeDefined();
    expect(screen.getByRole('link', { name: 'Stock' })).toBeDefined();
  });

  it('hides Management links from Pharmacist on Cloud', () => {
    useAuthStore.setState({
      currentUser: buildUser({
        user_id: '11111111-4444-4111-8111-000000000005',
        employee_id: '11111111-3333-4111-8111-000000000005',
        username: 'sarah.pharm@medcare.test',
        role: 'Pharmacist',
        branch_scope: 'ASSIGNED',
        branch_ids: [BRANCH_DT_ID],
        scopes: ['inventory:read', 'inventory:write', 'sales:read'],
      }),
      organizationCode: 'MEDCARE',
      activeBranchId: BRANCH_DT_ID,
      isAuthenticated: true,
      isInitializing: false,
    });

    renderShell();

    expect(screen.getByText('sarah.pharm@medcare.test')).toBeDefined();
    expect(screen.queryByRole('link', { name: 'Branches' })).toBeNull();
    expect(screen.queryByRole('link', { name: 'Employees' })).toBeNull();
    expect(screen.queryByRole('link', { name: 'User Accounts' })).toBeNull();
    expect(
      screen.queryByRole('link', { name: 'Branch Enrollment' })
    ).toBeNull();
    expect(screen.getByRole('link', { name: 'AI Insights' })).toBeDefined();
    expect(screen.getByRole('link', { name: 'Medicines' })).toBeDefined();
  });

  it('hides Management links on BranchLocal while keeping Stock and Medicines for Admin', () => {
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

    renderShell();

    expect(
      screen.queryByRole('link', { name: 'Branch Enrollment' })
    ).toBeNull();
    expect(screen.queryByRole('link', { name: 'AI Insights' })).toBeNull();
    expect(screen.queryByRole('link', { name: 'Branches' })).toBeNull();
    expect(screen.queryByRole('link', { name: 'Employees' })).toBeNull();
    expect(screen.queryByRole('link', { name: 'User Accounts' })).toBeNull();
    expect(screen.getByRole('link', { name: 'Medicines' })).toBeDefined();
    expect(screen.getByRole('link', { name: 'Stock' })).toBeDefined();
  });

  it('logs the operator out from the sidebar and clears organizationCode', async () => {
    const user = userEvent.setup();
    useAuthStore.setState({
      currentUser: buildUser(),
      organizationCode: 'MEDCARE',
      isAuthenticated: true,
      isInitializing: false,
    });

    renderShell();

    await user.click(screen.getByRole('button', { name: 'Logout' }));

    expect(useAuthStore.getState().isAuthenticated).toBe(false);
    expect(useAuthStore.getState().currentUser).toBeNull();
    expect(useAuthStore.getState().organizationCode).toBeNull();
  });

  it('displays branch_code — name and lets an ALL-scope Admin switch branches from Topbar', async () => {
    const user = userEvent.setup();
    useAuthStore.setState({
      currentUser: buildUser(),
      organizationCode: 'MEDCARE',
      activeBranchId: null,
      isAuthenticated: true,
      isInitializing: false,
    });

    renderShell();

    const selector = getBranchSelect();
    expect(selector.value).toBe('');
    expect(Array.from(selector.options).map((option) => option.text)).toEqual([
      'All branches',
      'MED-DT — MedCare - Downtown Flagship',
      'MED-NS — MedCare - Nasr City',
    ]);

    await user.selectOptions(selector, BRANCH_NS_ID);
    expect(useAuthStore.getState().activeBranchId).toBe(BRANCH_NS_ID);
  });

  it('shows branch_code — name in a fixed branch badge for single-branch Pharmacist and Cashier', () => {
    for (const role of ['Pharmacist', 'Cashier'] as const) {
      useAuthStore.setState({
        currentUser: buildUser({
          username:
            role === 'Pharmacist'
              ? 'sarah.pharm@medcare.test'
              : 'cashier@medcare.test',
          role,
          branch_scope: 'ASSIGNED',
          branch_ids: [BRANCH_DT_ID],
          scopes:
            role === 'Pharmacist'
              ? ['inventory:read', 'inventory:write', 'sales:read']
              : ['inventory:read', 'sales:read', 'sales:write'],
        }),
        organizationCode: 'MEDCARE',
        activeBranchId: BRANCH_DT_ID,
        isAuthenticated: true,
        isInitializing: false,
      });

      renderShell();

      expect(screen.queryByLabelText('Active branch')).toBeNull();
      expect(
        screen.getByText('MED-DT — MedCare - Downtown Flagship')
      ).toBeDefined();

      cleanup();
    }
  });

  it('lets a multi-branch Pharmacist or Cashier switch among assigned branches with branch_code — name labels', async () => {
    const user = userEvent.setup();
    useAuthStore.setState({
      currentUser: buildUser({
        username: 'cashier@medcare.test',
        role: 'Cashier',
        branch_scope: 'ASSIGNED',
        branch_ids: [BRANCH_DT_ID, BRANCH_NS_ID],
        scopes: ['inventory:read', 'sales:read', 'sales:write'],
      }),
      organizationCode: 'MEDCARE',
      activeBranchId: BRANCH_DT_ID,
      isAuthenticated: true,
      isInitializing: false,
    });

    renderShell();

    const selector = getBranchSelect();
    expect(Array.from(selector.options).map((option) => option.text)).toEqual([
      'MED-DT — MedCare - Downtown Flagship',
      'MED-NS — MedCare - Nasr City',
    ]);

    await user.selectOptions(selector, BRANCH_NS_ID);
    expect(useAuthStore.getState().activeBranchId).toBe(BRANCH_NS_ID);
  });

  it('restricts an Admin with ASSIGNED scope to their assigned branch_ids', () => {
    useAuthStore.setState({
      currentUser: buildUser({
        role: 'Admin',
        branch_scope: 'ASSIGNED',
        branch_ids: [BRANCH_DT_ID, BRANCH_NS_ID],
      }),
      organizationCode: 'MEDCARE',
      activeBranchId: BRANCH_DT_ID,
      isAuthenticated: true,
      isInitializing: false,
    });

    renderShell();

    const selector = getBranchSelect();
    expect(Array.from(selector.options).map((option) => option.value)).toEqual([
      BRANCH_DT_ID,
      BRANCH_NS_ID,
    ]);
  });

  it('shows Branches unavailable when GET /branches fails for an ALL-scope Admin', async () => {
    server.use(
      http.get('*/api/v1/branches', () =>
        HttpResponse.json(
          {
            error: {
              code: 'INTERNAL_SERVER_ERROR',
              message: 'Boom',
              trace_id: 'trace-branches-500',
            },
          },
          { status: 500 }
        )
      )
    );

    useAuthStore.setState({
      currentUser: buildUser(),
      organizationCode: 'MEDCARE',
      activeBranchId: null,
      isAuthenticated: true,
      isInitializing: false,
    });

    renderShell({ seedBranches: [] });

    expect(await screen.findByText('Branches unavailable')).toBeDefined();
    expect(
      within(screen.getByRole('banner')).queryByText('All branches')
    ).toBeNull();
    expect(screen.queryByLabelText('Active branch')).toBeNull();
  });

  it('clears a stale activeBranchId if it is no longer returned as active', () => {
    useAuthStore.setState({
      currentUser: buildUser(),
      organizationCode: 'MEDCARE',
      activeBranchId: '99999999-9999-4999-8999-999999999999',
      isAuthenticated: true,
      isInitializing: false,
    });

    renderShell();

    const selector = getBranchSelect();
    expect(selector.value).toBe('');
    expect(useAuthStore.getState().activeBranchId).toBeNull();
  });

  it('hides Stage 2 sales links in Sidebar when capabilities report stage 1 or fail', async () => {
    useAuthStore.setState({
      currentUser: buildUser(),
      organizationCode: 'MEDCARE',
      isAuthenticated: true,
      isInitializing: false,
    });

    renderShell();

    expect(screen.getByRole('link', { name: 'Medicines' })).toBeDefined();
    expect(screen.queryByRole('link', { name: 'POS' })).toBeNull();
    expect(screen.queryByRole('link', { name: 'Sales Invoices' })).toBeNull();
    expect(screen.queryByRole('link', { name: 'Sales Returns' })).toBeNull();

    cleanup();

    server.use(
      http.get('*/api/v1/canonical/capabilities', () =>
        HttpResponse.json(
          {
            error: {
              code: 'INTERNAL_SERVER_ERROR',
              message: 'Capabilities unavailable',
              details: [],
              trace_id: 'trace-shell-cap-500',
            },
          },
          { status: 500 }
        )
      )
    );

    renderShell();
    expect(
      await screen.findByRole('link', { name: 'Medicines' })
    ).toBeDefined();
    expect(screen.queryByRole('link', { name: 'POS' })).toBeNull();
    expect(screen.queryByRole('link', { name: 'Sales Invoices' })).toBeNull();
    expect(screen.queryByRole('link', { name: 'Sales Returns' })).toBeNull();
  });

  it('shows Stage 2 sales links in Sidebar when capabilities report stage 2 and user has sales:read across Cloud and BranchLocal', async () => {
    for (const runtimeMode of ['Cloud', 'BranchLocal'] as const) {
      setMockCapabilities({ stage: 2, runtime_mode: runtimeMode });
      const activeNode = runtimeMode === 'Cloud' ? 'cloud' : 'branchLocal';
      tokenStorage.setActiveNode(activeNode);
      useAuthStore.setState({
        activeNode,
        currentUser: buildUser({
          runtime_mode: runtimeMode,
          branch_scope: runtimeMode === 'Cloud' ? 'ALL' : 'ASSIGNED',
          branch_ids: runtimeMode === 'Cloud' ? [] : [BRANCH_DT_ID],
          scopes: ['inventory:read', 'sales:read'],
        }),
        organizationCode: 'MEDCARE',
        activeBranchId: runtimeMode === 'Cloud' ? null : BRANCH_DT_ID,
        isAuthenticated: true,
        isInitializing: false,
      });

      renderShell();

      expect(
        await screen.findByRole('link', { name: 'Sales & Returns' })
      ).toBeDefined();
      if (runtimeMode === 'BranchLocal') {
        expect(screen.getByRole('link', { name: 'POS' })).toBeDefined();
      } else {
        expect(screen.queryByRole('link', { name: 'POS' })).toBeNull();
      }
      expect(screen.queryByText(/Stage [123]/)).toBeNull();
      cleanup();
    }

    setMockCapabilities({ stage: 2, runtime_mode: 'BranchLocal' });
    useAuthStore.setState({
      activeNode: 'branchLocal',
      currentUser: buildUser({
        runtime_mode: 'BranchLocal',
        branch_scope: 'ASSIGNED',
        branch_ids: [BRANCH_DT_ID],
        scopes: ['inventory:read'],
      }),
      organizationCode: 'MEDCARE',
      activeBranchId: BRANCH_DT_ID,
      isAuthenticated: true,
      isInitializing: false,
    });

    renderShell();
    expect(
      await screen.findByRole('link', { name: 'Medicines' })
    ).toBeDefined();
    expect(screen.queryByRole('link', { name: 'POS' })).toBeNull();
    expect(screen.queryByRole('link', { name: 'Sales Invoices' })).toBeNull();
    expect(screen.queryByRole('link', { name: 'Sales Returns' })).toBeNull();
  });

  it('shows contextual section titles in Topbar on Stage 2 detail sub-paths instead of Workspace', () => {
    useAuthStore.setState({
      currentUser: buildUser(),
      organizationCode: 'MEDCARE',
      isAuthenticated: true,
      isInitializing: false,
    });

    const cases: readonly { path: string; expectedLabel: string }[] = [
      {
        path: buildSalesOrderDetailPath('order-123'),
        expectedLabel: 'Sales & Returns',
      },
      {
        path: buildSalesInvoiceDetailPath('invoice-456'),
        expectedLabel: 'Sales & Returns',
      },
      {
        path: buildSalesReturnDetailPath('return-789'),
        expectedLabel: 'Sales & Returns',
      },
    ];

    for (const testCase of cases) {
      renderShell({ initialPath: testCase.path });
      const banner = screen.getByRole('banner');
      expect(within(banner).getByText(testCase.expectedLabel)).toBeDefined();
      expect(within(banner).queryByText('Workspace')).toBeNull();
      cleanup();
    }
  });

  it.each([2, 3] as const)(
    'renders calm Central Office pill without dev Stage %i badge',
    async (stage) => {
      setMockCapabilities({ stage, runtime_mode: 'Cloud' });
      useAuthStore.setState({
        activeNode: 'cloud',
        currentUser: buildUser({ runtime_mode: 'Cloud' }),
        organizationCode: 'MEDCARE',
        isAuthenticated: true,
        isInitializing: false,
      });

      renderShell();

      const banner = screen.getByRole('banner');
      expect(
        await within(banner).findByRole('button', {
          name: /MEDCARE · Central Office/i,
        })
      ).toBeDefined();
      expect(within(banner).queryByText('Stage ' + stage)).toBeNull();
    }
  );

  it('renders BranchLocal status pill with pending count and allows Sync Now inside popover for Admin and Pharmacist', async () => {
    const user = userEvent.setup();
    setMockCapabilities({ stage: 2, runtime_mode: 'BranchLocal' });
    setMockLocalNodeState({ pending_outbox_count: 3 });
    tokenStorage.setActiveNode('branchLocal');
    await useAuthStore.getState().login({
      organization_code: 'MEDCARE',
      username: ADMIN_MOCK_USER.username,
      password: 'password123',
    });

    renderShell();

    const banner = screen.getByRole('banner');
    const pill = await within(banner).findByRole('button', {
      name: /MedCare - Downtown Flagship · 3 pending/i,
    });
    await user.click(pill);
    await user.click(within(banner).getByRole('button', { name: 'Sync Now' }));
    expect(
      await screen.findByText('Synced 3 operation(s); 0 pending.')
    ).toBeDefined();
    expect(
      await within(banner).findByRole('button', {
        name: /MedCare - Downtown Flagship · Synced/i,
      })
    ).toBeDefined();

    cleanup();
    toast.dismiss();

    setMockLocalNodeState({
      pending_outbox_count: 2,
      conflict_halted: true,
      had_transient_failure: false,
    });
    await useAuthStore.getState().login({
      organization_code: 'MEDCARE',
      username: PHARMACIST_MOCK_USER.username,
      password: 'password123',
    });

    renderShell();

    const pharmBanner = screen.getByRole('banner');
    await user.click(
      await within(pharmBanner).findByRole('button', {
        name: /MedCare - Downtown Flagship · 2 pending/i,
      })
    );
    expect(
      screen.queryByRole('button', { name: 'Terminal Settings' })
    ).toBeNull();
    await user.click(
      await within(pharmBanner).findByRole('button', { name: 'Sync Now' })
    );
    expect(
      await screen.findByText(
        'Sync paused due to a conflict. An admin can review it from Sync Issues on Central Office.'
      )
    ).toBeDefined();

    cleanup();
    toast.dismiss();

    setMockLocalNodeState({
      pending_outbox_count: 2,
      conflict_halted: false,
      had_transient_failure: true,
    });

    renderShell();

    const retryBanner = screen.getByRole('banner');
    await user.click(
      await within(retryBanner).findByRole('button', {
        name: /MedCare - Downtown Flagship · 2 pending/i,
      })
    );
    await user.click(
      await within(retryBanner).findByRole('button', { name: 'Sync Now' })
    );
    expect(
      await screen.findByText(
        'Cloud temporarily unreachable; pending items remain queued.'
      )
    ).toBeDefined();
  });

  it('hides Sync Now button for Cashier on BranchLocal', async () => {
    const user = userEvent.setup();
    setMockCapabilities({ stage: 2, runtime_mode: 'BranchLocal' });
    setMockLocalNodeState({ pending_outbox_count: 3 });
    tokenStorage.setActiveNode('branchLocal');
    useAuthStore.setState({
      activeNode: 'branchLocal',
      currentUser: buildUser({
        username: 'cashier@medcare.test',
        role: 'Cashier',
        runtime_mode: 'BranchLocal',
        branch_scope: 'ASSIGNED',
        branch_ids: [BRANCH_DT_ID],
        scopes: ['inventory:read', 'sales:read', 'sales:write'],
      }),
      organizationCode: 'MEDCARE',
      activeBranchId: BRANCH_DT_ID,
      isAuthenticated: true,
      isInitializing: false,
    });

    renderShell();

    const banner = screen.getByRole('banner');
    const pill = await within(banner).findByRole('button', {
      name: /MedCare - Downtown Flagship · 3 pending/i,
    });
    await user.click(pill);
    expect(
      screen.queryByRole('button', { name: 'Terminal Settings' })
    ).toBeNull();
    expect(
      within(banner).queryByRole('button', { name: 'Sync Now' })
    ).toBeNull();
  });

  it('switches active node cleanly via Topbar status popover', async () => {
    const user = userEvent.setup();
    useAuthStore.setState({
      activeNode: 'cloud',
      currentUser: buildUser({ runtime_mode: 'Cloud' }),
      organizationCode: 'MEDCARE',
      isAuthenticated: true,
      isInitializing: false,
    });

    renderShell();

    const banner = screen.getByRole('banner');
    await user.click(
      within(banner).getByRole('button', {
        name: /MEDCARE · Central Office/i,
      })
    );
    await user.click(
      within(banner).getByRole('button', { name: 'Switch to Branch Terminal' })
    );

    expect(useAuthStore.getState().activeNode).toBe('branchLocal');
    expect(await screen.findByText('Login Target')).toBeDefined();
    expect(screen.queryByRole('navigation')).toBeNull();
    expect(screen.queryByRole('banner')).toBeNull();
  });

  it('shows Change password link in Sidebar for every authenticated role and navigates to /change-password', async () => {
    const user = userEvent.setup();
    for (const role of ['Admin', 'Pharmacist', 'Cashier'] as const) {
      useAuthStore.setState({
        currentUser: buildUser({
          role,
          username: `${role.toLowerCase()}@medcare.test`,
          branch_scope: role === 'Admin' ? 'ALL' : 'ASSIGNED',
          branch_ids: role === 'Admin' ? [] : [BRANCH_DT_ID],
          scopes: role === 'Admin' ? ['user:admin'] : ['inventory:read'],
        }),
        organizationCode: 'MEDCARE',
        activeBranchId: role === 'Admin' ? null : BRANCH_DT_ID,
        isAuthenticated: true,
        isInitializing: false,
      });

      renderShell();

      const changePasswordLink = screen.getByRole('link', {
        name: 'Change password',
      });
      expect(changePasswordLink.getAttribute('href')).toBe(
        PATHS.CHANGE_PASSWORD
      );

      await user.click(changePasswordLink);
      expect(await screen.findByText('Change Password Target')).toBeDefined();
      cleanup();
    }
  });

  it('renders BranchContextControl on branch-scoped sales and inventory routes', () => {
    useAuthStore.setState({
      currentUser: buildUser(),
      organizationCode: 'MEDCARE',
      activeBranchId: null,
      isAuthenticated: true,
      isInitializing: false,
    });

    const paths = [PATHS.HOME, PATHS.SALES_INVOICES, PATHS.SALES_RETURNS];

    for (const path of paths) {
      renderShell({ initialPath: path });
      expect(screen.getByLabelText('Active branch')).toBeDefined();
      cleanup();
    }
  });
});

async function openSettings() {
  const user = userEvent.setup();
  setMockCapabilities({ stage: 2, runtime_mode: 'BranchLocal' });
  tokenStorage.setActiveNode('branchLocal');
  await useAuthStore.getState().login({
    organization_code: 'MEDCARE',
    username: ADMIN_MOCK_USER.username,
    password: 'password123',
  });
  renderShell();
  const pill = await screen.findByRole('button', {
    name: /MedCare - Downtown Flagship ·/i,
  });
  await user.click(pill);
  await user.click(
    await screen.findByRole('button', { name: 'Terminal Settings' })
  );
  const confirm = screen.getByRole('button', {
    name: 'Sync & Unlink Terminal',
  });
  expect(confirm.hasAttribute('disabled')).toBe(true);
  const input = screen.getByLabelText(/Type branch code/);
  await user.type(input, 'MED');
  expect(confirm.hasAttribute('disabled')).toBe(true);
  await user.type(input, '-DT');
  return { user, confirm };
}
it.each([true, false])(
  'retains data for pending purchases and retries after conflict=%s',
  async (conflict) => {
    setMockLocalNodeState({
      pending_outbox_count: ['purchase-order', 'sales-invoice'].length,
      conflict_halted: conflict,
      had_transient_failure: !conflict,
    });
    const { user, confirm } = await openSettings();
    await user.click(confirm);
    expect(await screen.findByText(/2 unsynced offline/)).toBeDefined();
    expect(screen.getByRole('dialog')).toBeDefined();
    expect(useAuthStore.getState().isAuthenticated).toBe(true);
    expect(tokenStorage.getAccessToken('branchLocal')).toBeTruthy();
    setMockLocalNodeState({
      conflict_halted: false,
      had_transient_failure: false,
    });
    await user.click(
      screen.getByRole('button', { name: 'Retry Sync & Reset' })
    );
    expect(await screen.findByText('Activation Target')).toBeDefined();
    expect(useAuthStore.getState().isAuthenticated).toBe(false);
    expect(
      await screen.findByText('Synced 2 operation(s) and unlinked terminal.')
    ).toBeDefined();
  }
);
it.each([true, false])(
  'handles zero pending operations with static binding=%s',
  async (staticEnrollment) => {
    setMockLocalNodeState({ staticEnrollment, pending_outbox_count: 0 });
    const { user, confirm } = await openSettings();
    await user.click(confirm);
    expect(await screen.findByText('Activation Target')).toBeDefined();
    expect(
      await screen.findByText(
        staticEnrollment
          ? /Static enrollment remains/
          : /Local branch data cleared and terminal unlinked/
      )
    ).toBeDefined();
    expect(tokenStorage.getAccessToken('branchLocal')).toBeNull();
  }
);
it('locks the dialog, sends one authorized empty request and checks status after a lost response', async () => {
  let release = () => {};
  const pending = new Promise<void>((resolve) => {
    release = resolve;
  });
  let calls = 0;
  let verified = false;
  const { user, confirm } = await openSettings();
  server.use(
    http.post('*/api/v1/local-node/reset', async ({ request }) => {
      calls++;
      verified =
        request.headers.get('Authorization') ===
          'Bearer ' + tokenStorage.getAccessToken('branchLocal') &&
        (await request.text()) === '';
      await pending;
      return HttpResponse.error();
    })
  );
  await user.dblClick(confirm);
  await user.keyboard('{Escape}');
  expect(screen.getByRole('dialog')).toBeDefined();
  expect(
    screen
      .getByRole('button', { name: 'Close dialog' })
      .hasAttribute('disabled')
  ).toBe(true);
  release();
  expect(await screen.findByText(/Outcome uncertain/)).toBeDefined();
  expect(verified).toBe(true);
  expect(calls).toBe(1);
  expect(useAuthStore.getState().isAuthenticated).toBe(true);
});

it('hides settings from an Admin assigned to a different branch', async () => {
  const user = userEvent.setup();
  setMockCapabilities({ stage: 2, runtime_mode: 'BranchLocal' });
  tokenStorage.setActiveNode('branchLocal');
  useAuthStore.setState({
    activeNode: 'branchLocal',
    currentUser: buildUser({
      role: 'Admin',
      runtime_mode: 'BranchLocal',
      branch_scope: 'ASSIGNED',
      branch_ids: [BRANCH_NS_ID],
    }),
    isAuthenticated: true,
    isInitializing: false,
  });
  renderShell();
  const pill = await screen.findByRole('button', {
    name: /Branch Terminal · Synced/i,
  });
  await user.click(pill);
  expect(screen.queryByRole('button', { name: 'Sync Now' })).toBeNull();
  expect(
    screen.queryByRole('button', { name: 'Terminal Settings' })
  ).toBeNull();
});

it.each([
  [403, 'FORBIDDEN_BRANCH', 'Branch access denied'],
  [403, 'FORBIDDEN', 'Admin access required'],
  [404, 'NOT_FOUND', 'Unavailable on Central Office'],
] as const)('preserves session on %s %s', async (status, code, title) => {
  const { user, confirm } = await openSettings();
  server.use(
    http.post('*/api/v1/local-node/reset', () =>
      HttpResponse.json(
        { error: { code, message: 'Rejected', details: [], trace_id: 'test' } },
        { status }
      )
    )
  );
  await user.click(confirm);
  expect(await screen.findByText(title)).toBeDefined();
  expect(
    screen
      .getByRole('button', { name: 'Retry Sync & Reset' })
      .hasAttribute('disabled')
  ).toBe(true);
  expect(useAuthStore.getState().isAuthenticated).toBe(true);
});
it('verifies the bound code again when opening settings and fails closed if it disappears', async () => {
  const user = userEvent.setup();
  setMockCapabilities({ stage: 2, runtime_mode: 'BranchLocal' });
  tokenStorage.setActiveNode('branchLocal');
  await useAuthStore.getState().login({
    organization_code: 'MEDCARE',
    username: ADMIN_MOCK_USER.username,
    password: 'password123',
  });
  renderShell();
  const pill = await screen.findByRole('button', {
    name: /MedCare - Downtown Flagship ·/i,
  });
  await user.click(pill);
  const open = await screen.findByRole('button', { name: 'Terminal Settings' });
  setMockLocalNodeState({ branch_code: '' });
  await user.click(open);
  expect(await screen.findByText(/Branch code unavailable/)).toBeDefined();
  expect(
    screen
      .getByRole('button', { name: 'Sync & Unlink Terminal' })
      .hasAttribute('disabled')
  ).toBe(true);
  await user.keyboard('{Escape}');
  expect(screen.queryByRole('dialog')).toBeNull();
});
it('does not sign out or report success for incomplete clearance', async () => {
  const { user, confirm } = await openSettings();
  server.use(
    http.post('*/api/v1/local-node/reset', () =>
      HttpResponse.json({
        reset: true,
        local_data_cleared: false,
        synced_operations_count: 0,
        is_enrolled: true,
        message: 'Data still present',
      })
    )
  );
  await user.click(confirm);
  expect(await screen.findByText(/Data still present/)).toBeDefined();
  expect(useAuthStore.getState().isAuthenticated).toBe(true);
  expect(screen.queryByText('Activation Target')).toBeNull();
});

it('keeps accessible links, keyboard control, scroll reset and preference across remount', async () => {
  const scroll = vi.mocked(window.scrollTo);
  const user = userEvent.setup();
  useAuthStore.setState({ currentUser: buildUser(), isAuthenticated: true });
  renderShell();
  const toggle = screen.getByRole('button', { name: 'Collapse sidebar' });
  expect(toggle.getAttribute('aria-expanded')).toBe('true');
  expect(screen.getByText('AD')).toBeDefined();
  expect(window.localStorage.getItem('erp_sidebar_collapsed')).toBeNull();
  getBranchSelect().focus();
  await user.keyboard('{Control>}b{/Control}');
  expect(toggle.getAttribute('aria-expanded')).toBe('true');
  toggle.focus();
  await user.keyboard('{Control>}b{/Control}');
  expect(toggle.getAttribute('aria-expanded')).toBe('false');
  expect(window.localStorage.getItem('erp_sidebar_collapsed')).toBe('true');
  cleanup();
  renderShell();
  expect(screen.getByRole('button', { name: 'Expand sidebar' })).toBeDefined();
  const rail = screen.getByRole('complementary');
  expect(
    within(rail)
      .getByRole('link', { name: 'Home' })
      .getAttribute('aria-current')
  ).toBe('page');
  expect(within(rail).getByRole('button', { name: 'Logout' }).title).toBe(
    'Logout'
  );
  const link = within(rail).getByRole('link', { name: 'Change password' });
  expect(link.title).toBe('Change password');
  await user.click(screen.getByRole('button', { name: 'Expand sidebar' }));
  expect(window.localStorage.getItem('erp_sidebar_collapsed')).toBe('false');
  scroll.mockClear();
  await user.click(link);
  expect(screen.queryByLabelText('Active branch')).toBeNull();
  expect(scroll).toHaveBeenCalledWith({ top: 0, behavior: 'instant' });
});
it('remains usable if preference storage is denied', async () => {
  const user = userEvent.setup();
  vi.spyOn(Storage.prototype, 'getItem').mockImplementation(() => {
    throw Error('blocked');
  });
  vi.spyOn(Storage.prototype, 'setItem').mockImplementation(() => {
    throw Error('blocked');
  });
  renderShell();
  await user.click(screen.getByRole('button', { name: 'Collapse sidebar' }));
  expect(screen.getByRole('button', { name: 'Expand sidebar' })).toBeDefined();
});
it.each(['Admin', 'Pharmacist', 'Cashier'] as const)(
  'refreshes %s navigation without mounting the branch selector on sales routes',
  async (role) => {
    const user = userEvent.setup();
    vi.stubEnv('DEV', false);
    tokenStorage.setActiveNode('branchLocal');
    setMockCapabilities({ stage: 3, runtime_mode: 'BranchLocal' });
    setMockLocalNodeState({ pending_outbox_count: 3 });
    const currentUser = buildUser({
      role,
      branch_scope: 'ASSIGNED',
      branch_ids: [BRANCH_DT_ID],
      runtime_mode: 'BranchLocal',
      scopes: ['inventory:read', 'sales:read'],
    });
    useAuthStore.setState({
      currentUser,
      activeNode: 'branchLocal',
      activeBranchId: BRANCH_DT_ID,
      isAuthenticated: true,
    });
    renderShell({ initialPath: PATHS.SALES_ORDERS, seedBranches: [] });
    expect(await screen.findByRole('link', { name: 'POS' })).toBeDefined();
    const pill = await screen.findByRole('button', {
      name: /MedCare - Downtown Flagship · 3 pending/i,
    });
    expect(screen.queryByText(/Stage [123]/)).toBeNull();
    expect(screen.queryByRole('link', { name: 'Change password' })).toBeNull();
    expect(screen.queryByLabelText('Active branch')).toBeNull();
    await user.click(pill);
    expect(Boolean(screen.queryByRole('button', { name: 'Sync Now' }))).toBe(
      role !== 'Cashier'
    );
    expect(
      Boolean(screen.queryByRole('button', { name: 'Terminal Settings' }))
    ).toBe(role === 'Admin');
    act(() =>
      useAuthStore.getState().syncCurrentUser({
        ...currentUser,
        scopes: ['purchasing:read'],
        branch_ids: [BRANCH_NS_ID],
      })
    );
    expect(screen.queryByRole('link', { name: 'POS' })).toBeNull();
    expect(
      screen.queryByRole('link', { name: /purchas|supplier/i })
    ).toBeNull();
    expect(screen.queryByRole('button', { name: 'Sync Now' })).toBeNull();
    expect(
      screen.queryByRole('button', { name: 'Terminal Settings' })
    ).toBeNull();
  }
);

it('discards an open terminal dialog when access is revoked and then restored', async () => {
  const { user } = await openSettings();
  const { currentUser, syncCurrentUser } = useAuthStore.getState();
  if (!currentUser) throw Error('Expected a local session');
  act(() => syncCurrentUser({ ...currentUser, role: 'Cashier' }));
  expect(screen.queryByRole('dialog')).toBeNull();
  act(() => syncCurrentUser(currentUser));
  expect(screen.queryByRole('dialog')).toBeNull();
  await user.click(
    screen.getByRole('button', { name: /MedCare - Downtown Flagship ·/i })
  );
  expect(
    screen.getByRole('button', { name: 'Terminal Settings' })
  ).toBeDefined();
});

it('keeps the terminal code when the status has no branch name', async () => {
  tokenStorage.setActiveNode('branchLocal');
  setMockCapabilities({ stage: 2, runtime_mode: 'BranchLocal' });
  setMockLocalNodeState({ branch_name: '' });
  useAuthStore.setState({
    activeNode: 'branchLocal',
    currentUser: buildUser({
      branch_scope: 'ASSIGNED',
      branch_ids: [BRANCH_DT_ID],
      runtime_mode: 'BranchLocal',
    }),
    isAuthenticated: true,
    activeBranchId: BRANCH_DT_ID,
  });
  renderShell();
  expect(
    await screen.findByRole('button', { name: /MED-DT · Synced/i })
  ).toBeDefined();
});

it('supports the physical Ctrl+B key on Arabic keyboards and ignores repeats and dialogs', () => {
  useAuthStore.setState({ currentUser: buildUser(), isAuthenticated: true });
  renderShell();
  const key = { key: 'لا', code: 'KeyB', ctrlKey: true };
  const toggle = screen.getByRole('button', { name: 'Collapse sidebar' });
  fireEvent.keyDown(toggle, key);
  expect(toggle.getAttribute('aria-expanded')).toBe('false');
  fireEvent.keyDown(toggle, { ...key, repeat: true });
  fireEvent.keyDown(toggle, { ...key, altKey: true });
  expect(toggle.getAttribute('aria-expanded')).toBe('false');
  const dialog = render(
    <div role="dialog">
      <button>Action</button>
    </div>
  );
  fireEvent.keyDown(screen.getByRole('button', { name: 'Action' }), {
    key: 'b',
    ctrlKey: true,
  });
  expect(toggle.getAttribute('aria-expanded')).toBe('false');
  dialog.unmount();
});

it('locks workspace actions while a logout request is pending', async () => {
  const user = userEvent.setup();
  useAuthStore.setState({ currentUser: buildUser(), isAuthenticated: true });
  tokenStorage.setTokens('test-access', 'test-refresh');
  const requests = vi.fn();
  let release = () => {};
  const hold = new Promise<void>((resolve) => {
    release = resolve;
  });
  server.use(
    http.post('*/api/v1/auth/logout', async () => {
      requests();
      await hold;
      return new HttpResponse(null, { status: 204 });
    })
  );
  renderShell();
  const button = screen.getByRole('button', { name: 'Logout' });
  try {
    await user.dblClick(button);
    await vi.waitFor(() => expect(requests).toHaveBeenCalledTimes(1));
    expect(screen.getByText('Signing out…')).toBeDefined();
    expect(button.closest('[inert]')).not.toBeNull();
    expect(
      screen
        .getByRole('button', { name: /Workspace · Central Office/i })
        .closest('[inert]')
    ).not.toBeNull();
  } finally {
    await act(async () => {
      release();
      await vi.waitFor(() =>
        expect(useAuthStore.getState().isAuthenticated).toBe(false)
      );
    });
  }
});

it('keeps Switching workspace overlay visible when switching BranchLocal to Cloud until Cloud shell queries settle', async () => {
  const user = userEvent.setup();
  let releaseBranches!: () => void;
  const branchesGate = new Promise<void>((resolve) => {
    releaseBranches = resolve;
  });
  let branchesRequested!: () => void;
  const branchesSeen = new Promise<void>((resolve) => {
    branchesRequested = resolve;
  });

  setMockCapabilities({ stage: 2, runtime_mode: 'Cloud' });
  tokenStorage.setTokens('local-token', 'local-refresh', 'branchLocal');
  tokenStorage.setTokens('cloud-token', 'cloud-refresh', 'cloud');
  tokenStorage.setOrganizationCode('MEDCARE', 'branchLocal');
  tokenStorage.setOrganizationCode('MEDCARE', 'cloud');
  tokenStorage.setActiveNode('branchLocal');

  useAuthStore.setState({
    activeNode: 'branchLocal',
    currentUser: buildUser({
      runtime_mode: 'BranchLocal',
      branch_scope: 'ASSIGNED',
      branch_ids: [BRANCH_DT_ID],
    }),
    organizationCode: 'MEDCARE',
    activeBranchId: BRANCH_DT_ID,
    isAuthenticated: true,
    isInitializing: false,
    isSwitchingNode: false,
  });

  server.use(
    http.get('*/api/v1/auth/me', () =>
      HttpResponse.json(
        buildUser({
          runtime_mode: 'Cloud',
          branch_scope: 'ALL',
          branch_ids: [],
        })
      )
    ),
    http.get('*/api/v1/branches', async () => {
      branchesRequested();
      await branchesGate;
      const address = {
        line1: '10 Tahrir Square',
        line2: null,
        city: 'Cairo',
        region: 'Cairo',
        postal_code: '11511',
        country_code: 'EG',
      };
      return HttpResponse.json({
        items: STAGE1_BRANCHES.map((branch) => ({ ...branch, address })),
        page: 1,
        page_size: 100,
        total_count: STAGE1_BRANCHES.length,
        next_cursor: null,
      });
    })
  );

  renderShell({ seedBranches: [] });

  await user.click(
    await screen.findByRole('button', {
      name: /Branch Terminal · Offline/i,
    })
  );
  await user.click(
    screen.getByRole('button', { name: 'Switch to Central Office' })
  );
  await branchesSeen;

  // Auth already switched to Cloud, but overlay MUST stay up until Cloud queries finish.
  expect(useAuthStore.getState().activeNode).toBe('cloud');
  expect(useAuthStore.getState().isSwitchingNode).toBe(false);
  expect(screen.getByText('Switching workspace...')).toBeDefined();

  releaseBranches();

  await vi.waitFor(() => {
    expect(screen.queryByText('Switching workspace...')).toBeNull();
  });
  expect(
    screen.getByRole('button', { name: /MEDCARE · Central Office/i })
  ).toBeDefined();
  expect(screen.getByLabelText('Active branch')).toBeDefined();
});

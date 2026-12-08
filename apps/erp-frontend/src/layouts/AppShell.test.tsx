/** @vitest-environment jsdom */
import {
  describe,
  it,
  expect,
  beforeEach,
  afterEach,
  beforeAll,
  afterAll,
} from 'vitest';
import { setupServer } from 'msw/node';
import { http, HttpResponse } from 'msw';
import { cleanup, render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { toast } from 'react-toastify';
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
  it('shows the flat username in Sidebar and organizationCode + runtime_mode in Topbar', () => {
    useAuthStore.setState({
      currentUser: buildUser(),
      organizationCode: 'MEDCARE',
      isAuthenticated: true,
      isInitializing: false,
    });

    renderShell();

    expect(screen.getByText('admin@medcare.test')).toBeDefined();
    expect(screen.getAllByText('Cloud').length).toBeGreaterThan(0);
    expect(screen.getByText('MEDCARE')).toBeDefined();
  });

  it('shows the organization screens to an Admin on the Cloud runtime without Branch Enrollment', () => {
    useAuthStore.setState({
      currentUser: buildUser(),
      organizationCode: 'MEDCARE',
      isAuthenticated: true,
      isInitializing: false,
    });

    renderShell();

    expect(screen.getByRole('link', { name: 'Branches' })).toBeDefined();
    expect(screen.getByRole('link', { name: 'Employees' })).toBeDefined();
    expect(screen.getByRole('link', { name: 'User Accounts' })).toBeDefined();
    expect(
      screen.queryByRole('link', { name: 'Branch Enrollment' })
    ).toBeNull();
    expect(screen.getByRole('link', { name: 'Products' })).toBeDefined();
    expect(screen.getByRole('link', { name: 'Inventory' })).toBeDefined();
  });

  it('shows Branches to Pharmacist on Cloud while hiding Employees, User Accounts, and Branch Enrollment', () => {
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
    expect(screen.getByRole('link', { name: 'Branches' })).toBeDefined();
    expect(screen.queryByRole('link', { name: 'Employees' })).toBeNull();
    expect(screen.queryByRole('link', { name: 'User Accounts' })).toBeNull();
    expect(
      screen.queryByRole('link', { name: 'Branch Enrollment' })
    ).toBeNull();
    expect(screen.getByRole('link', { name: 'Products' })).toBeDefined();
  });

  it('hides Cloud-only Branch Enrollment on BranchLocal while keeping readable organization screens for Admin', () => {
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
    expect(screen.getByRole('link', { name: 'Branches' })).toBeDefined();
    expect(screen.getByRole('link', { name: 'Employees' })).toBeDefined();
    expect(screen.getByRole('link', { name: 'User Accounts' })).toBeDefined();
    expect(screen.getByRole('link', { name: 'Products' })).toBeDefined();
    expect(screen.getByRole('link', { name: 'Inventory' })).toBeDefined();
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

    expect(screen.getByRole('link', { name: 'Products' })).toBeDefined();
    expect(screen.queryByRole('link', { name: 'Sales Orders' })).toBeNull();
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
    expect(await screen.findByRole('link', { name: 'Products' })).toBeDefined();
    expect(screen.queryByRole('link', { name: 'Sales Orders' })).toBeNull();
    expect(screen.queryByRole('link', { name: 'Sales Invoices' })).toBeNull();
    expect(screen.queryByRole('link', { name: 'Sales Returns' })).toBeNull();
  });

  it('shows Stage 2 sales links in Sidebar when capabilities report stage 2 and user has sales:read across Cloud and BranchLocal', async () => {
    for (const runtimeMode of ['Cloud', 'BranchLocal'] as const) {
      setMockCapabilities({ stage: 2, runtime_mode: runtimeMode });
      useAuthStore.setState({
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
        await screen.findByRole('link', { name: 'Sales Orders' })
      ).toBeDefined();
      expect(
        screen.getByRole('link', { name: 'Sales Invoices' })
      ).toBeDefined();
      expect(screen.getByRole('link', { name: 'Sales Returns' })).toBeDefined();
      cleanup();
    }

    setMockCapabilities({ stage: 2, runtime_mode: 'BranchLocal' });
    useAuthStore.setState({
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
    expect(screen.getByRole('link', { name: 'Products' })).toBeDefined();
    expect(screen.queryByRole('link', { name: 'Sales Orders' })).toBeNull();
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
        expectedLabel: 'Sales Orders',
      },
      {
        path: buildSalesInvoiceDetailPath('invoice-456'),
        expectedLabel: 'Sales Invoices',
      },
      {
        path: buildSalesReturnDetailPath('return-789'),
        expectedLabel: 'Sales Returns',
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

  it('renders Cloud Hub badge on Cloud and Stage 2 badge when capabilities report stage 2', async () => {
    setMockCapabilities({ stage: 2, runtime_mode: 'Cloud' });
    useAuthStore.setState({
      activeNode: 'cloud',
      currentUser: buildUser({ runtime_mode: 'Cloud' }),
      organizationCode: 'MEDCARE',
      isAuthenticated: true,
      isInitializing: false,
    });

    renderShell();

    const banner = screen.getByRole('banner');
    expect(within(banner).getByText('Cloud Hub')).toBeDefined();
    expect(await within(banner).findByText('Stage 2')).toBeDefined();
  });

  it('renders BranchLocal branch badge + Pending Sync count and allows Sync Now for Admin and Pharmacist', async () => {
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
    expect(
      await within(banner).findByText(
        'BranchLocal: MED-DT - MedCare - Downtown Flagship'
      )
    ).toBeDefined();
    expect(await within(banner).findByText('Pending Sync: 3')).toBeDefined();

    await user.click(within(banner).getByRole('button', { name: 'Sync Now' }));
    expect(
      await screen.findByText('Synced 3 operation(s); 0 pending.')
    ).toBeDefined();
    expect(await within(banner).findByText('Pending Sync: 0')).toBeDefined();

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
      await within(pharmBanner).findByRole('button', { name: 'Sync Now' })
    );
    expect(
      await screen.findByText(
        'Sync halted on conflict; resolve head-of-line operation from Cloud Sync Admin.'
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
      await within(retryBanner).findByRole('button', { name: 'Sync Now' })
    );
    expect(
      await screen.findByText(
        'Cloud temporarily unreachable; pending items remain queued.'
      )
    ).toBeDefined();
  });

  it('hides Sync Now button for Cashier on BranchLocal', async () => {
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
    expect(
      await within(banner).findByText(
        'BranchLocal: MED-DT - MedCare - Downtown Flagship'
      )
    ).toBeDefined();
    expect(
      within(banner).queryByRole('button', { name: 'Sync Now' })
    ).toBeNull();
  });

  it('switches active node cleanly via Topbar Switch Node button', async () => {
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
      within(banner).getByRole('button', { name: 'Switch to BranchLocal' })
    );

    expect(useAuthStore.getState().activeNode).toBe('branchLocal');
    expect(await screen.findByText('Login Target')).toBeDefined();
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
});

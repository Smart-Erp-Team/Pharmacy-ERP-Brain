/** @vitest-environment jsdom */
import { cleanup, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { setupServer } from 'msw/node';
import {
  afterAll,
  afterEach,
  beforeAll,
  beforeEach,
  describe,
  expect,
  it,
} from 'vitest';
import {
  MOCK_BRANCH_IDS,
  resetMockBranches,
} from '../../../mocks/branchHandlers';
import { resetMockEmployees } from '../../../mocks/employeeHandlers';
import { handlers, setMockCapabilities } from '../../../mocks/handlers';
import { ORGANIZATION_ID, resetMockUsers } from '../../../mocks/userHandlers';
import { useAuthStore } from '../../../stores/authStore';
import { renderWithProviders } from '../../../test/renderWithProviders';
import type { NormalizedCurrentUser } from '../../../types/api';
import { TeamAndBranchesPage } from './TeamAndBranchesPage';

const server = setupServer(...handlers);

beforeAll(() => server.listen());
afterAll(() => server.close());
afterEach(() => {
  cleanup();
  server.resetHandlers();
});

const ADMIN_USER: NormalizedCurrentUser = {
  user_id: 'u-admin',
  employee_id: 'e-admin',
  organization_id: ORGANIZATION_ID,
  username: 'admin@medcare.test',
  role: 'Admin',
  branch_scope: 'ALL',
  branch_ids: [],
  scopes: ['user:admin', 'inventory:read', 'inventory:write'],
  runtime_mode: 'Cloud',
};

const CASHIER_USER: NormalizedCurrentUser = {
  user_id: 'u-cashier',
  employee_id: 'e-cashier',
  organization_id: ORGANIZATION_ID,
  username: 'cashier@medcare.test',
  role: 'Cashier',
  branch_scope: 'ASSIGNED',
  branch_ids: ['branch-1'],
  scopes: ['inventory:read', 'sales:read', 'sales:write'],
  runtime_mode: 'Cloud',
};

describe('TeamAndBranchesPage', () => {
  beforeEach(() => {
    resetMockBranches();
    resetMockEmployees();
    resetMockUsers();
    setMockCapabilities({ stage: 2, runtime_mode: 'Cloud' });
  });

  it('switches between Employees, Login Accounts, and Branches and opens wizard from ?action=add-staff', async () => {
    const user = userEvent.setup();
    useAuthStore.setState({
      activeNode: 'cloud',
      currentUser: ADMIN_USER,
      isAuthenticated: true,
      isInitializing: false,
    });

    renderWithProviders(<TeamAndBranchesPage />, {
      initialEntries: ['/team?action=add-staff'],
    });

    expect(
      await screen.findByRole('heading', { name: 'Add staff member' })
    ).toBeDefined();
    await user.click(screen.getByRole('button', { name: 'Cancel' }));
    expect(
      screen.getByRole('button', { name: 'Add Staff Member' })
    ).toBeDefined();

    // Linked employees show a muted "Has login" badge instead of clickable "Create Login"
    const hasLoginPills = await screen.findAllByText('Has login');
    expect(hasLoginPills.length).toBeGreaterThanOrEqual(1);

    await user.click(screen.getByRole('tab', { name: 'Login Accounts' }));
    expect(await screen.findByText('admin@medcare.test')).toBeDefined();
    expect(
      screen.getByRole('button', { name: 'Add Staff Member' })
    ).toBeDefined();

    await user.click(screen.getByRole('tab', { name: 'Branches' }));
    const addBranchButton = await screen.findByRole('button', {
      name: 'Add branch',
    });
    expect(addBranchButton).toBeDefined();
    expect(
      screen.queryByRole('button', { name: 'Add Staff Member' })
    ).toBeNull();

    // Deactivating a branch on the embedded Branches tab renders exactly one confirm dialog (TA-01)
    const dtRow = (
      await screen.findByText('MedCare - Downtown Flagship')
    ).closest('tr');
    if (!dtRow) throw new Error('Expected Downtown branch row');
    await user.click(screen.getAllByRole('button', { name: 'Deactivate' })[0]);
    expect(screen.getAllByRole('dialog')).toHaveLength(1);
    await user.click(screen.getByRole('button', { name: 'Cancel' }));
    expect(screen.queryByRole('dialog')).toBeNull();

    // Clicking PageHeading Add branch opens the BranchFormModal (TA-15)
    await user.click(addBranchButton);
    expect(screen.getAllByRole('dialog')).toHaveLength(1);
    await user.click(screen.getByRole('button', { name: 'Cancel' }));
  });

  it('does not trigger forbidden employee or user requests for Cashier', async () => {
    let forbiddenCalls = 0;
    server.use(
      http.get('*/api/v1/employees', () => {
        forbiddenCalls += 1;
        return HttpResponse.json({}, { status: 403 });
      }),
      http.get('*/api/v1/users', () => {
        forbiddenCalls += 1;
        return HttpResponse.json({}, { status: 403 });
      })
    );
    useAuthStore.setState({
      activeNode: 'cloud',
      currentUser: CASHIER_USER,
      isAuthenticated: true,
      isInitializing: false,
    });

    renderWithProviders(<TeamAndBranchesPage />, {
      initialEntries: ['/team?action=add-staff'],
    });

    expect(await screen.findByText('Team & Branches')).toBeDefined();
    expect(screen.queryByRole('tab', { name: 'Staff & Access' })).toBeNull();
    expect(
      screen.queryByRole('button', { name: 'Add Staff Member' })
    ).toBeNull();
    expect(forbiddenCalls).toBe(0);
  });

  it('scopes GET /users by assigned branch_id for ASSIGNED Admins and never fires unscoped GET /users (IDN-05)', async () => {
    const unscopedCalls: string[] = [];
    const scopedBranchIds: string[] = [];

    server.events.on('request:start', ({ request }) => {
      const url = new URL(request.url);
      if (url.pathname.endsWith('/api/v1/users')) {
        const branchId = url.searchParams.get('branch_id');
        if (!branchId) {
          unscopedCalls.push(request.url);
        } else {
          scopedBranchIds.push(branchId);
        }
      }
    });

    useAuthStore.setState({
      activeNode: 'cloud',
      currentUser: {
        ...ADMIN_USER,
        branch_scope: 'ASSIGNED',
        branch_ids: [MOCK_BRANCH_IDS.DOWNTOWN],
      },
      isAuthenticated: true,
      isInitializing: false,
    });

    renderWithProviders(<TeamAndBranchesPage />, {
      initialEntries: ['/team?tab=staff&subtab=employees'],
    });

    expect((await screen.findAllByText('Has login')).length).toBeGreaterThan(0);
    expect(unscopedCalls).toHaveLength(0);
    expect(scopedBranchIds).toContain(MOCK_BRANCH_IDS.DOWNTOWN);
  });
});

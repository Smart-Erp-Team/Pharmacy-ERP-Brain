/** @vitest-environment jsdom */
import { cleanup, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { setupServer } from 'msw/node';
import {
  afterAll,
  afterEach,
  beforeAll,
  beforeEach,
  describe,
  expect,
  it,
  vi,
} from 'vitest';
import { renderWithProviders } from '../test/renderWithProviders';
import { useAuthStore } from '../stores/authStore';
import {
  handlers,
  resetMockLocalNode,
  setMockCapabilities,
  setMockLocalNodeState,
} from '../mocks/handlers';
import type { NormalizedCurrentUser } from '../types/api';
import { WorkspaceStatusPopover } from './WorkspaceStatusPopover';

const server = setupServer(...handlers);

beforeAll(() => server.listen());
afterAll(() => server.close());
afterEach(() => {
  cleanup();
  server.resetHandlers();
});

const MOCK_ADMIN: NormalizedCurrentUser = {
  user_id: 'u-admin',
  employee_id: 'e-admin',
  organization_id: 'org-1',
  username: 'admin',
  role: 'Admin',
  branch_scope: 'ALL',
  branch_ids: [],
  scopes: [
    'user:admin',
    'inventory:read',
    'sales:read',
    'sales:write',
    'sync:retry',
  ],
  runtime_mode: 'Cloud',
};

const MOCK_CASHIER_LOCAL: NormalizedCurrentUser = {
  user_id: 'u-cashier',
  employee_id: 'e-cashier',
  organization_id: 'org-1',
  username: 'cashier',
  role: 'Cashier',
  branch_scope: 'ASSIGNED',
  branch_ids: ['branch-1'],
  scopes: ['inventory:read', 'sales:read', 'sales:write'],
  runtime_mode: 'BranchLocal',
};

describe('WorkspaceStatusPopover', () => {
  beforeEach(() => {
    resetMockLocalNode();
    vi.restoreAllMocks();
    useAuthStore.setState({
      activeNode: 'cloud',
      currentUser: null,
      organizationCode: null,
      activeBranchId: null,
      isAuthenticated: false,
      isInitializing: false,
      isSwitchingNode: false,
      initError: null,
    });
  });

  it('shows Central Office status pill and admin actions on Cloud', async () => {
    const user = userEvent.setup();
    setMockCapabilities({ stage: 2, runtime_mode: 'Cloud' });
    useAuthStore.setState({
      activeNode: 'cloud',
      currentUser: MOCK_ADMIN,
      organizationCode: 'MEDCARE',
      isAuthenticated: true,
    });

    renderWithProviders(<WorkspaceStatusPopover />);

    const trigger = await screen.findByRole('button', {
      name: /MEDCARE · Central Office/i,
    });
    expect(trigger).toBeDefined();

    await user.click(trigger);
    expect(
      screen.getByRole('button', { name: /Review Sync Issues/i })
    ).toBeDefined();
    expect(
      screen.getByRole('button', { name: 'Switch to Branch Terminal' })
    ).toBeDefined();

    await user.keyboard('{Escape}');
    expect(
      screen.queryByRole('dialog', { name: /Workspace status and actions/i })
    ).toBeNull();
    expect(document.activeElement).toBe(trigger);
  });

  it('hides Sync Now, Terminal Settings, and Switch to Central Office from Cashier on BranchLocal', async () => {
    const user = userEvent.setup();
    setMockCapabilities({ stage: 2, runtime_mode: 'BranchLocal' });
    setMockLocalNodeState({
      is_enrolled: true,
      organization_id: 'org-1',
      branch_id: 'branch-1',
      branch_name: 'Nasr City',
      branch_code: 'NC-01',
      pending_outbox_count: 2,
    });
    useAuthStore.setState({
      activeNode: 'branchLocal',
      currentUser: MOCK_CASHIER_LOCAL,
      organizationCode: 'MEDCARE',
      activeBranchId: 'branch-1',
      isAuthenticated: true,
    });

    renderWithProviders(<WorkspaceStatusPopover />);

    const trigger = await screen.findByRole('button', {
      name: /Nasr City · 2 pending/i,
    });
    await user.click(trigger);

    expect(
      screen.getByText(/2 updates waiting to sync with Central Office/i)
    ).toBeDefined();
    expect(screen.queryByRole('button', { name: 'Sync Now' })).toBeNull();
    expect(
      screen.queryByRole('button', { name: 'Terminal Settings' })
    ).toBeNull();
    expect(
      screen.queryByRole('button', { name: 'Switch to Central Office' })
    ).toBeNull();
  });

  it('surfaces auth_failed warning + Re-authorize CTA and parked_outbox_count notice cleanly', async () => {
    const user = userEvent.setup();
    setMockCapabilities({ stage: 2, runtime_mode: 'BranchLocal' });
    setMockLocalNodeState({
      is_enrolled: true,
      organization_id: 'org-1',
      branch_id: 'branch-1',
      branch_name: 'Nasr City',
      branch_code: 'NC-01',
      pending_outbox_count: 1,
      parked_outbox_count: 2,
      auth_failed: true,
    });
    useAuthStore.setState({
      activeNode: 'branchLocal',
      currentUser: { ...MOCK_ADMIN, runtime_mode: 'BranchLocal' },
      organizationCode: 'MEDCARE',
      activeBranchId: 'branch-1',
      isAuthenticated: true,
    });

    const { unmount } = renderWithProviders(<WorkspaceStatusPopover />);
    const trigger = await screen.findByRole('button', {
      name: /Nasr City · Re-auth needed/i,
    });
    await user.click(trigger);

    expect(
      screen.getByText(
        /Terminal sync authorization expired\. Re-authorize this terminal with a new activation code\./i
      )
    ).toBeDefined();
    expect(
      screen.getByText(/2 parked awaiting Central Office review/i)
    ).toBeDefined();
    expect(
      screen.getByRole('button', { name: 'Re-authorize Terminal' })
    ).toBeDefined();
    unmount();

    // Healthy auth with parked_outbox_count > 0 surfaces parked count alongside pending
    setMockLocalNodeState({
      auth_failed: false,
      pending_outbox_count: 1,
      parked_outbox_count: 2,
    });
    renderWithProviders(<WorkspaceStatusPopover />);
    const parkedTrigger = await screen.findByRole('button', {
      name: /Nasr City · 1 pending · 2 parked/i,
    });
    await user.click(parkedTrigger);
    expect(
      screen.getByText(/2 parked awaiting Central Office review/i)
    ).toBeDefined();
  });
});

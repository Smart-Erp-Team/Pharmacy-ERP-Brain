/** @vitest-environment jsdom */
import { cleanup, screen, waitFor } from '@testing-library/react';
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
} from 'vitest';
import { syncApiClientBaseUrl } from '../lib/api/client';
import { tokenStorage } from '../lib/auth/tokenStorage';
import {
  ADMIN_MOCK_USER,
  handlers,
  resetMockAuth,
  resetMockCapabilities,
  setMockCapabilities,
} from '../mocks/handlers';
import {
  resetMockLocalNode,
  setMockSyncConflicts,
} from '../mocks/localNodeHandlers';
import { useAuthStore } from '../stores/authStore';
import { renderWithProviders } from '../test/renderWithProviders';
import { NodeRuntimeControl } from './NodeRuntimeControl';

const server = setupServer(...handlers);

beforeAll(() => server.listen());
beforeEach(() => {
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
    initError: null,
  });
});
afterEach(() => {
  cleanup();
  server.resetHandlers();
  resetMockAuth();
  resetMockCapabilities();
  resetMockLocalNode();
  tokenStorage.clearAllNodes();
  tokenStorage.resetActiveNode();
  syncApiClientBaseUrl('cloud');
});
afterAll(() => server.close());

describe('NodeRuntimeControl', () => {
  it('shows Sync Conflicts with live count badge for Cloud Org Admin and retries auto-selected conflict', async () => {
    const user = userEvent.setup();
    setMockCapabilities({ stage: 2, runtime_mode: 'Cloud' });
    setMockSyncConflicts([
      {
        operation_id: '11111111-1111-4111-8111-111111111111',
        branch_id: 'bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb',
        branch_code: 'MED-DT',
        branch_name: 'MedCare - Downtown Flagship',
        branch_sequence: 42,
        operation_type: 'COMPLETE_SALES_ORDER',
        processing_status: 'CONFLICT',
        result_code: 'CONFLICT',
        received_at: '2026-12-20T10:00:00+00:00',
        is_head_of_line: true,
        document_summary: {
          document_no: 'INV-2026-0042',
          line_count: 2,
          total_amount: 185.5,
          total_quantity_base: 4,
          is_payload_corrupt: false,
        },
        reconciliation_status: 'NONE',
        last_error_code: 'OUT_OF_STOCK',
        last_error_message: 'Insufficient batch balance for item.',
      },
    ]);
    await useAuthStore.getState().login({
      organization_code: 'MEDCARE',
      username: ADMIN_MOCK_USER.username,
      password: 'CurrentPassword123!',
    });
    useAuthStore.setState((state) => ({
      currentUser: state.currentUser
        ? {
            ...state.currentUser,
            scopes: Array.from(
              new Set([...state.currentUser.scopes, 'sync:retry' as const])
            ),
          }
        : null,
    }));

    renderWithProviders(<NodeRuntimeControl />, { initialEntries: ['/'] });

    expect(
      await screen.findByLabelText('1 active sync conflicts')
    ).toBeDefined();

    await user.click(screen.getByRole('button', { name: 'Sync Conflicts' }));
    expect(screen.getByRole('dialog')).toBeDefined();
    expect(await screen.findByText('INV-2026-0042')).toBeDefined();

    await user.selectOptions(
      screen.getByLabelText('Retry reason'),
      'Stock or batch issue resolved in Central Office'
    );
    const retryButtons = screen.getAllByRole('button', {
      name: 'Retry Operation',
    });
    await user.click(retryButtons[retryButtons.length - 1]);

    expect(await screen.findByText('Retry outcome')).toBeDefined();
    expect(await screen.findByText('Applied')).toBeDefined();
    expect(
      screen.getByText(
        'Conflicted operation reprocessed and applied successfully.'
      )
    ).toBeDefined();

    await user.click(screen.getByRole('button', { name: 'Close' }));
    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull());
  });

  it('hides Sync Conflicts for users without sync:retry scope', () => {
    useAuthStore.setState({
      activeNode: 'cloud',
      isAuthenticated: true,
      currentUser: {
        ...ADMIN_MOCK_USER,
        runtime_mode: 'Cloud',
        branch_scope: 'ASSIGNED',
        scopes: ['user:admin', 'inventory:read', 'sales:read'],
      },
    });

    renderWithProviders(<NodeRuntimeControl />, { initialEntries: ['/'] });

    expect(screen.queryByRole('button', { name: 'Sync Conflicts' })).toBeNull();
  });
});

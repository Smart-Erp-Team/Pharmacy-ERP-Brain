/** @vitest-environment jsdom */
import { cleanup, screen, waitFor } from '@testing-library/react';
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
  vi,
} from 'vitest';
import { syncApiClientBaseUrl } from '../lib/api/client';
import { tokenStorage } from '../lib/auth/tokenStorage';
import { toast } from '../lib/toast';
import {
  ADMIN_MOCK_USER,
  handlers,
  resetMockAuth,
  resetMockCapabilities,
  resetMockLocalNode,
  setMockCapabilities,
  setMockLocalNodeState,
} from '../mocks/handlers';
import { MOCK_BRANCH_IDS } from '../mocks/salesSeed';
import { useAuthStore } from '../stores/authStore';
import { loginMockSalesUser } from '../test/loginMockSalesUser';
import { renderWithProviders } from '../test/renderWithProviders';
import type { LocalNodeStatus } from '../types/api';
import { TerminalSettings } from './TerminalSettings';

const server = setupServer(...handlers);

const BASE_STATUS: LocalNodeStatus = {
  runtime_mode: 'BranchLocal',
  is_enrolled: true,
  organization_id: ADMIN_MOCK_USER.organization_id,
  branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
  branch_code: 'MED-DT',
  branch_name: 'MedCare - Downtown Flagship',
  cloud_base_url: 'http://localhost:5001',
  last_bootstrap_at: '2026-12-20T10:00:00+00:00',
  pending_outbox_count: 2,
  credential_expires_at: '2027-01-20T10:00:00+00:00',
  auth_failed: false,
  last_sync_error_code: null,
  last_sync_error_message: null,
  parked_outbox_count: 0,
  conflict_halted: false,
};

async function signInBranchLocalAdmin(): Promise<void> {
  setMockCapabilities({ stage: 2, runtime_mode: 'BranchLocal' });
  tokenStorage.setActiveNode('branchLocal');
  syncApiClientBaseUrl('branchLocal');
  const user = await loginMockSalesUser(ADMIN_MOCK_USER.username);
  useAuthStore.setState({
    activeNode: 'branchLocal',
    currentUser: user,
    organizationCode: 'MEDCARE',
    activeBranchId: MOCK_BRANCH_IDS.DOWNTOWN,
    isAuthenticated: true,
    isInitializing: false,
  });
}

beforeAll(() => server.listen());
beforeEach(() => {
  resetMockAuth();
  resetMockCapabilities();
  resetMockLocalNode();
  tokenStorage.clearAllNodes();
  tokenStorage.resetActiveNode();
  syncApiClientBaseUrl('cloud');
});
afterEach(() => {
  cleanup();
  server.resetHandlers();
  vi.restoreAllMocks();
});
afterAll(() => server.close());

describe('TerminalSettings — Re-authorize & Hardened Reset Diagnostics', () => {
  it('shows credential expiry, keeps cloud_base_url pinned, handles 409/422 errors, and re-authorizes cleanly', async () => {
    const user = userEvent.setup();
    const successSpy = vi.spyOn(toast, 'success');
    await signInBranchLocalAdmin();
    setMockLocalNodeState({
      is_enrolled: true,
      pending_outbox_count: 2,
      auth_failed: true,
      last_sync_error_code: 'SYNC_AUTH_FAILED',
      last_sync_error_message: 'Sync credential was revoked.',
      credential_expires_at: '2026-12-25T10:00:00+00:00',
    });

    renderWithProviders(
      <TerminalSettings
        status={{
          ...BASE_STATUS,
          auth_failed: true,
          last_sync_error_message: 'Sync credential was revoked.',
          credential_expires_at: '2026-12-25T10:00:00+00:00',
        }}
        onClose={() => {}}
        onSync={() => {}}
        syncing={false}
      />
    );

    expect(await screen.findByText('Sync credential expires')).toBeDefined();
    expect(
      screen.getAllByText('http://localhost:5001').length
    ).toBeGreaterThanOrEqual(2);
    expect(
      screen.getByText(
        /keeps all local sales, stock, and queued updates intact/i
      )
    ).toBeDefined();
    expect(screen.getByText('Re-authorize before resetting')).toBeDefined();
    expect(
      screen
        .getByRole('button', { name: 'Sync & Unlink Terminal' })
        .hasAttribute('disabled')
    ).toBe(true);

    // 409 CONFLICT (wrong branch token)
    const tokenInput = screen.getByLabelText('New activation code');
    await user.type(tokenInput, 'wrong-branch-token');
    await user.click(
      screen.getByRole('button', { name: 'Re-authorize Terminal' })
    );
    expect(
      await screen.findByText('Activation code belongs to another branch')
    ).toBeDefined();

    // 422 VALIDATION_ERROR field mapping
    server.use(
      http.post(
        '*/api/v1/local-node/reauthorize',
        () =>
          HttpResponse.json(
            {
              error: {
                code: 'VALIDATION_ERROR',
                message: 'Re-authorization details invalid.',
                trace_id: 'trace-reauth-422',
                details: [
                  {
                    field: 'token',
                    issue: 'Activation code format is invalid.',
                  },
                ],
              },
            },
            { status: 422 }
          ),
        { once: true }
      )
    );
    await user.clear(tokenInput);
    await user.type(tokenInput, 'bad-format');
    await user.click(
      screen.getByRole('button', { name: 'Re-authorize Terminal' })
    );
    expect(
      await screen.findByText('Activation code format is invalid.')
    ).toBeDefined();

    // Success clears auth_failed and shows success toast
    await user.clear(tokenInput);
    await user.type(tokenInput, 'enr_reauth_valid_001');
    await user.click(
      screen.getByRole('button', { name: 'Re-authorize Terminal' })
    );
    await waitFor(() => {
      expect(successSpy).toHaveBeenCalledWith(
        expect.stringContaining('Terminal re-authorized')
      );
    });
  });

  it('distinguishes parked_outbox_count > 0 and conflict_halted in Reset diagnostics', async () => {
    await signInBranchLocalAdmin();
    setMockLocalNodeState({
      is_enrolled: true,
      pending_outbox_count: 1,
      parked_outbox_count: 3,
      auth_failed: false,
      conflict_halted: false,
    });

    const { unmount } = renderWithProviders(
      <TerminalSettings
        status={{ ...BASE_STATUS, parked_outbox_count: 3 }}
        onClose={() => {}}
        onSync={() => {}}
        syncing={false}
      />
    );

    expect(
      await screen.findByText('Reset blocked by parked updates')
    ).toBeDefined();
    expect(
      screen.getByText(
        /3 parked updates must be retried or discarded from Central Office/i
      )
    ).toBeDefined();
    unmount();

    setMockLocalNodeState({
      is_enrolled: true,
      pending_outbox_count: 1,
      parked_outbox_count: 0,
      auth_failed: false,
      conflict_halted: true,
    });

    renderWithProviders(
      <TerminalSettings
        status={{ ...BASE_STATUS, conflict_halted: true }}
        onClose={() => {}}
        onSync={() => {}}
        syncing={false}
      />
    );

    expect(
      await screen.findByText('Reset blocked by sync conflict')
    ).toBeDefined();
  });
});

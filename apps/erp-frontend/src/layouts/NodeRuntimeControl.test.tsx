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
import { useAuthStore } from '../stores/authStore';
import { renderWithProviders } from '../test/renderWithProviders';
import { NodeRuntimeControl } from './NodeRuntimeControl';

const server = setupServer(...handlers);

beforeAll(() => server.listen());
beforeEach(() => {
  resetMockAuth();
  resetMockCapabilities();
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
  tokenStorage.clearAllNodes();
  tokenStorage.resetActiveNode();
  syncApiClientBaseUrl('cloud');
});
afterAll(() => server.close());

describe('NodeRuntimeControl', () => {
  it('shows Retry Sync Conflict only for Cloud Org Admin with sync:retry scope and submits retry', async () => {
    const user = userEvent.setup();
    setMockCapabilities({ stage: 2, runtime_mode: 'Cloud' });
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

    await user.click(
      screen.getByRole('button', { name: 'Retry Sync Conflict' })
    );
    expect(screen.getByRole('dialog')).toBeDefined();

    await user.type(
      screen.getByLabelText('Operation ID (UUID)'),
      '11111111-1111-4111-8111-111111111111'
    );
    await user.type(
      screen.getByLabelText('Retry reason'),
      'Catalog issue resolved on Cloud'
    );
    await user.click(screen.getByRole('button', { name: 'Retry Operation' }));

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

  it('hides Retry Sync Conflict for users without sync:retry scope', () => {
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

    expect(
      screen.queryByRole('button', { name: 'Retry Sync Conflict' })
    ).toBeNull();
  });
});

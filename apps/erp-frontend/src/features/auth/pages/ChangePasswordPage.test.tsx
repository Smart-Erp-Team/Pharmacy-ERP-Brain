/** @vitest-environment jsdom */
import {
  afterAll,
  afterEach,
  beforeAll,
  beforeEach,
  describe,
  expect,
  it,
} from 'vitest';
import { http, HttpResponse } from 'msw';
import { setupServer } from 'msw/node';
import { cleanup, render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { toast } from '../../../lib/toast';
import { ToastHost } from '../../../components/ui/ToastHost';
import { syncApiClientBaseUrl } from '../../../lib/api/client';
import { tokenStorage } from '../../../lib/auth/tokenStorage';
import {
  ADMIN_MOCK_USER,
  handlers,
  resetMockAuth,
  resetMockCapabilities,
  setMockCapabilities,
} from '../../../mocks/handlers';
import { useAuthStore } from '../../../stores/authStore';
import { ChangePasswordPage } from './ChangePasswordPage';

const server = setupServer(...handlers);

const renderChangePasswordPage = () => {
  const queryClient = new QueryClient({
    defaultOptions: {
      queries: { retry: false },
      mutations: { retry: false },
    },
  });

  return render(
    <QueryClientProvider client={queryClient}>
      <MemoryRouter initialEntries={['/change-password']}>
        <Routes>
          <Route
            path="/change-password"
            element={<ChangePasswordPage loginPath="/login" />}
          />
          <Route path="/login" element={<div>Login Screen</div>} />
        </Routes>
      </MemoryRouter>
      <ToastHost />
    </QueryClientProvider>
  );
};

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
  toast.dismiss();
  tokenStorage.clearAllNodes();
  tokenStorage.resetActiveNode();
  syncApiClientBaseUrl('cloud');
});

afterAll(() => server.close());

describe('ChangePasswordPage', () => {
  it('updates password on Cloud (204), clears session tokens, redirects to /login, and shows toast', async () => {
    const user = userEvent.setup();
    await useAuthStore.getState().login({
      organization_code: 'MEDCARE',
      username: ADMIN_MOCK_USER.username,
      password: 'CurrentPassword123!',
    });

    expect(tokenStorage.getAccessToken()).not.toBeNull();
    renderChangePasswordPage();

    await user.type(
      screen.getByLabelText('Current password'),
      'CurrentPassword123!'
    );
    await user.type(
      screen.getByLabelText('New password'),
      'UpdatedPassword456!'
    );
    await user.type(
      screen.getByLabelText('Confirm new password'),
      'UpdatedPassword456!'
    );
    await user.click(screen.getByRole('button', { name: 'Update password' }));

    expect(await screen.findByText('Login Screen')).toBeDefined();
    expect(
      await screen.findByText(
        'Password changed successfully. Please sign in with your new password.'
      )
    ).toBeDefined();
    expect(tokenStorage.getAccessToken()).toBeNull();
    expect(tokenStorage.getRefreshToken()).toBeNull();
    expect(useAuthStore.getState().isAuthenticated).toBe(false);
    expect(useAuthStore.getState().currentUser).toBeNull();
  });

  it('maps 422 field errors onto current_password and new_password inputs', async () => {
    const user = userEvent.setup();
    await useAuthStore.getState().login({
      organization_code: 'MEDCARE',
      username: ADMIN_MOCK_USER.username,
      password: 'CurrentPassword123!',
    });

    renderChangePasswordPage();

    await user.type(
      screen.getByLabelText('Current password'),
      'wrong-password'
    );
    await user.type(
      screen.getByLabelText('New password'),
      'ValidNewPassword123!'
    );
    await user.type(
      screen.getByLabelText('Confirm new password'),
      'ValidNewPassword123!'
    );
    await user.click(screen.getByRole('button', { name: 'Update password' }));

    expect(
      await screen.findByText('Current password is incorrect.')
    ).toBeDefined();
    expect(screen.queryByText('Login Screen')).toBeNull();

    server.use(
      http.post('*/api/v1/auth/change-password', () =>
        HttpResponse.json(
          {
            error: {
              code: 'VALIDATION_ERROR',
              message: 'Validation failed.',
              details: [
                {
                  field: 'new_password',
                  issue: 'New password was used recently.',
                },
              ],
              trace_id: 'trace-change-pw-422',
            },
          },
          { status: 422 }
        )
      )
    );

    await user.clear(screen.getByLabelText('Current password'));
    await user.type(
      screen.getByLabelText('Current password'),
      'CurrentPassword123!'
    );
    await user.click(screen.getByRole('button', { name: 'Update password' }));

    expect(
      await screen.findByText('New password was used recently.')
    ).toBeDefined();
  });

  it('shows inline error alert on 409 IDEMPOTENCY_MISMATCH', async () => {
    const user = userEvent.setup();
    await useAuthStore.getState().login({
      organization_code: 'MEDCARE',
      username: ADMIN_MOCK_USER.username,
      password: 'CurrentPassword123!',
    });

    server.use(
      http.post('*/api/v1/auth/change-password', () =>
        HttpResponse.json(
          {
            error: {
              code: 'IDEMPOTENCY_MISMATCH',
              message:
                'Idempotency key was already used with a different payload.',
              details: [],
              trace_id: 'trace-change-pw-409',
            },
          },
          { status: 409 }
        )
      )
    );

    renderChangePasswordPage();

    await user.type(
      screen.getByLabelText('Current password'),
      'CurrentPassword123!'
    );
    await user.type(
      screen.getByLabelText('New password'),
      'UpdatedPassword456!'
    );
    await user.type(
      screen.getByLabelText('Confirm new password'),
      'UpdatedPassword456!'
    );
    await user.click(screen.getByRole('button', { name: 'Update password' }));

    expect(await screen.findByText('Conflicting submission')).toBeDefined();
    expect(
      await screen.findByText(
        /conflicted with a previous submission\. Review your changes and try again\./i
      )
    ).toBeDefined();
    expect(useAuthStore.getState().isAuthenticated).toBe(true);
  });

  it('hides the form on BranchLocal, shows the Cloud Hub notice, and switches to Cloud Hub', async () => {
    const user = userEvent.setup();
    setMockCapabilities({ stage: 2, runtime_mode: 'BranchLocal' });
    tokenStorage.setActiveNode('branchLocal');
    syncApiClientBaseUrl('branchLocal');
    useAuthStore.setState({
      activeNode: 'branchLocal',
      currentUser: {
        ...ADMIN_MOCK_USER,
        runtime_mode: 'BranchLocal',
      },
      organizationCode: 'MEDCARE',
      isAuthenticated: true,
      isInitializing: false,
    });

    renderChangePasswordPage();

    expect(screen.queryByLabelText('Current password')).toBeNull();
    expect(
      screen.getByText(
        'Password changes must be performed while connected to Central Office (and will sync automatically to this branch).'
      )
    ).toBeDefined();

    await user.click(
      screen.getByRole('button', { name: 'Switch to Central Office' })
    );

    await waitFor(() =>
      expect(useAuthStore.getState().activeNode).toBe('cloud')
    );
    expect(await screen.findByText('Login Screen')).toBeDefined();
  });

  it('stays on /change-password after switching to Central Office when Cloud already has an active session', async () => {
    const user = userEvent.setup();
    tokenStorage.setActiveNode('cloud');
    syncApiClientBaseUrl('cloud');
    await useAuthStore.getState().login({
      organization_code: 'MEDCARE',
      username: ADMIN_MOCK_USER.username,
      password: 'CurrentPassword123!',
    });

    setMockCapabilities({ stage: 2, runtime_mode: 'BranchLocal' });
    tokenStorage.setActiveNode('branchLocal');
    syncApiClientBaseUrl('branchLocal');
    useAuthStore.setState({
      activeNode: 'branchLocal',
      currentUser: {
        ...ADMIN_MOCK_USER,
        runtime_mode: 'BranchLocal',
      },
      organizationCode: 'MEDCARE',
      isAuthenticated: true,
      isInitializing: false,
    });

    renderChangePasswordPage();

    // Cloud Hub itself reports Cloud runtime when switched back.
    setMockCapabilities({ stage: 2, runtime_mode: 'Cloud' });
    await user.click(
      screen.getByRole('button', { name: 'Switch to Central Office' })
    );

    expect(await screen.findByLabelText('Current password')).toBeDefined();
    expect(screen.queryByText('Login Screen')).toBeNull();
    expect(useAuthStore.getState().activeNode).toBe('cloud');
    expect(useAuthStore.getState().isAuthenticated).toBe(true);
  });
});

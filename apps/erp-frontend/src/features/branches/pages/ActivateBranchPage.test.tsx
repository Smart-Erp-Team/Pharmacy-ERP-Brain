/** @vitest-environment jsdom */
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
import { setupServer } from 'msw/node';
import { http, HttpResponse } from 'msw';
import { cleanup, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { Route, Routes } from 'react-router-dom';
import { syncApiClientBaseUrl } from '../../../lib/api/client';
import { registerSessionEndHandler } from '../../../lib/auth/sessionEvents';
import { tokenStorage } from '../../../lib/auth/tokenStorage';
import {
  handlers,
  resetMockCapabilities,
  resetMockLocalNode,
  setMockLocalNodeState,
} from '../../../mocks/handlers';
import { useAuthStore } from '../../../stores/authStore';
import { renderWithProviders } from '../../../test/renderWithProviders';
import type { ApiNodeTarget } from '../../../types/ui';
import { ActivateBranchPage } from './ActivateBranchPage';

const server = setupServer(...handlers);

function setNodeMode(node: ApiNodeTarget) {
  tokenStorage.setActiveNode(node);
  syncApiClientBaseUrl(node);
  useAuthStore.setState({
    activeNode: node,
    currentUser: null,
    organizationCode: null,
    activeBranchId: null,
    isAuthenticated: false,
    isInitializing: false,
    initError: null,
  });
}

beforeAll(() => server.listen());

beforeEach(() => {
  tokenStorage.clearTokens('cloud');
  tokenStorage.clearTokens('branchLocal');
  resetMockCapabilities();
  resetMockLocalNode();
  setNodeMode('branchLocal');
});

afterEach(() => {
  server.resetHandlers();
  registerSessionEndHandler(null);
  tokenStorage.clearTokens('cloud');
  tokenStorage.clearTokens('branchLocal');
  setNodeMode('cloud');
  cleanup();
  vi.restoreAllMocks();
});

afterAll(() => server.close());

describe('ActivateBranchPage', () => {
  it('renders activation form when unenrolled and shows bootstrap summary + sign-in link on success', async () => {
    const user = userEvent.setup();
    setMockLocalNodeState({
      is_enrolled: false,
      last_bootstrap_at: null,
      pending_outbox_count: 0,
    });

    renderWithProviders(
      <ActivateBranchPage loginPath="/login" homePath="/" />,
      {
        initialEntries: [
          {
            pathname: '/activate-branch',
            state: { allowEnrolledStatusView: true },
          },
        ],
      }
    );

    const tokenInput = await screen.findByLabelText('Device activation code');
    await user.click(
      screen.getByRole('button', { name: 'Advanced server address' })
    );
    const urlInput = screen.getByLabelText('Server address (optional)');

    await user.type(tokenInput, 'enr_live_fresh_001');
    await user.type(urlInput, 'http://localhost:5001');
    await user.click(
      screen.getByRole('button', { name: 'Activate & Start Sync' })
    );

    expect(await screen.findByText('Branch Terminal activated')).toBeDefined();
    expect(
      screen.getByText(
        /Synced 91 medicines · 42 stock batches · 12 staff accounts/i
      )
    ).toBeDefined();
    expect(screen.getByText('MEDCARE')).toBeDefined();
    expect(
      screen.getAllByText('MED-DT — MedCare - Downtown Flagship').length
    ).toBeGreaterThan(0);
    expect(screen.getByText('http://localhost:5001')).toBeDefined();

    await user.click(screen.getByText('Show technical sync summary'));
    for (const [name, count] of Object.entries({
      Employees: 13,
      Locations: 5,
      'Inventory batches': 42,
      'Stock balances': 48,
      'Sales orders': 20,
      'Sales invoices': 13,
      Payments: 13,
      Returns: 5,
      Refunds: 4,
      'Inventory transactions': 56,
    }))
      expect(screen.getByText(name).nextElementSibling?.textContent).toBe(
        String(count)
      );
    expect(screen.getByText('12')).toBeDefined();
    expect(screen.getByText('25')).toBeDefined();
    expect(screen.getByText('91')).toBeDefined();
    expect(screen.getByText('210')).toBeDefined();

    expect(screen.getByText('40')).toBeDefined();

    const signInLink = screen.getByRole('link', {
      name: 'Continue to sign in',
    });
    expect(signInLink.getAttribute('href')).toBe('/login');
  });

  it('validates blank token and invalid URL, and maps 401, 409 (with Retry), and 422 server field errors', async () => {
    const user = userEvent.setup();
    const sessionEndHandler = vi.fn();
    registerSessionEndHandler(sessionEndHandler);
    setMockLocalNodeState({
      is_enrolled: false,
      last_bootstrap_at: null,
      pending_outbox_count: 0,
    });

    renderWithProviders(
      <ActivateBranchPage loginPath="/login" homePath="/" />,
      {
        initialEntries: [
          {
            pathname: '/activate-branch',
            state: { allowEnrolledStatusView: true },
          },
        ],
      }
    );

    const submitButton = await screen.findByRole('button', {
      name: 'Activate & Start Sync',
    });

    // Client-side validation: blank token + invalid URL
    await user.click(
      screen.getByRole('button', { name: 'Advanced server address' })
    );
    await user.type(
      screen.getByLabelText('Server address (optional)'),
      'ftp://invalid-url'
    );
    await user.click(submitButton);
    expect(
      await screen.findByText('Device activation code is required')
    ).toBeDefined();
    expect(
      screen.getByText('Server address must be a valid http:// or https:// URL')
    ).toBeDefined();

    // 401 UNAUTHORIZED (invalid-token)
    await user.clear(screen.getByLabelText('Server address (optional)'));
    await user.type(
      screen.getByLabelText('Device activation code'),
      'invalid-token'
    );
    await user.click(submitButton);
    expect(
      await screen.findByText('Invalid or expired activation code')
    ).toBeDefined();
    expect(sessionEndHandler).not.toHaveBeenCalled();

    // 409 CONFLICT (cloud-unreachable) with diagnostic message + Retry button
    await user.clear(screen.getByLabelText('Device activation code'));
    await user.type(
      screen.getByLabelText('Device activation code'),
      'cloud-unreachable'
    );
    await user.click(submitButton);
    expect(
      await screen.findByText('Could not reach Central Office')
    ).toBeDefined();
    expect(
      screen.getByText(/Unable to reach Cloud API to redeem enrollment token/i)
    ).toBeDefined();
    expect(screen.getByRole('button', { name: 'Retry' })).toBeDefined();

    // Retry after Cloud becomes reachable succeeds
    let retryAttempted = false;
    server.use(
      http.post('*/api/v1/local-node/activate', () => {
        retryAttempted = true;
        return HttpResponse.json(
          {
            error: {
              code: 'VALIDATION_ERROR',
              message: 'Activation request failed validation.',
              trace_id: 'trace-422-server',
              details: [
                {
                  field: 'token',
                  issue: 'Token format rejected by local node.',
                },
                {
                  field: 'cloud_base_url',
                  issue: 'Cloud host is not allowlisted.',
                },
              ],
            },
          },
          { status: 422 }
        );
      })
    );

    await user.click(screen.getByRole('button', { name: 'Retry' }));
    expect(
      await screen.findByText('Token format rejected by local node.')
    ).toBeDefined();
    expect(screen.getByText('Cloud host is not allowlisted.')).toBeDefined();
    expect(retryAttempted).toBe(true);
  });

  it('shows bound branch summary when already enrolled without public reset controls', async () => {
    setMockLocalNodeState({
      is_enrolled: true,
      branch_code: 'MED-DT',
      branch_name: 'MedCare - Downtown Flagship',
      pending_outbox_count: 3,
      last_bootstrap_at: '2026-12-07T18:00:00+00:00',
    });

    renderWithProviders(
      <ActivateBranchPage loginPath="/login" homePath="/" />,
      {
        initialEntries: [
          {
            pathname: '/activate-branch',
            state: { allowEnrolledStatusView: true },
          },
        ],
      }
    );

    expect(
      await screen.findByText('Branch Terminal already activated')
    ).toBeDefined();
    expect(
      screen.getAllByText('MED-DT — MedCare - Downtown Flagship').length
    ).toBeGreaterThan(0);
    expect(
      screen.getByText('Pending updates').nextElementSibling?.textContent
    ).toBe('3');
    expect(
      screen
        .getByRole('link', { name: 'Continue to sign in' })
        .getAttribute('href')
    ).toBe('/login');

    expect(screen.queryByRole('button', { name: /reset|unlink/i })).toBeNull();
    expect(screen.getByText('Branch Terminal Settings')).toBeDefined();
  });

  it('redirects direct visits to /activate-branch when BranchLocal is already enrolled', async () => {
    setMockLocalNodeState({
      is_enrolled: true,
      branch_code: 'MED-DT',
      branch_name: 'MedCare - Downtown Flagship',
    });

    renderWithProviders(
      <Routes>
        <Route
          path="/activate-branch"
          element={<ActivateBranchPage loginPath="/login" homePath="/" />}
        />
        <Route path="/login" element={<div>Login Screen</div>} />
        <Route path="/" element={<div>Home Screen</div>} />
      </Routes>,
      { initialEntries: ['/activate-branch'] }
    );

    expect(await screen.findByText('Login Screen')).toBeDefined();
  });

  it('keeps /activate-branch open for in-place re-authorization when enrolled with auth_failed=true', async () => {
    setMockLocalNodeState({
      is_enrolled: true,
      branch_code: 'MED-DT',
      branch_name: 'MedCare - Downtown Flagship',
      pending_outbox_count: 4,
      auth_failed: true,
    });

    renderWithProviders(
      <Routes>
        <Route
          path="/activate-branch"
          element={<ActivateBranchPage loginPath="/login" homePath="/" />}
        />
        <Route path="/login" element={<div>Login Screen</div>} />
        <Route path="/" element={<div>Home Screen</div>} />
      </Routes>,
      { initialEntries: ['/activate-branch'] }
    );

    expect(
      await screen.findByText('Terminal sync authorization expired')
    ).toBeDefined();
    expect(
      screen.getByText(
        /keeps all local sales, stock, and queued updates intact/i
      )
    ).toBeDefined();
    expect(screen.getByText('http://localhost:5001')).toBeDefined();
    expect(screen.queryByText('Login Screen')).toBeNull();
    expect(
      screen.getByRole('link', { name: 'Sign in as Admin' })
    ).toBeDefined();
  });

  it('keeps the success card visible after activation even while statusQuery refetches stale unenrolled data', async () => {
    const user = userEvent.setup();
    setMockLocalNodeState({
      is_enrolled: false,
      last_bootstrap_at: null,
      pending_outbox_count: 0,
    });

    server.use(
      http.get('*/api/v1/local-node/status', () =>
        HttpResponse.json({
          runtime_mode: 'BranchLocal',
          is_enrolled: false,
          organization_id: null,
          branch_id: null,
          branch_code: null,
          branch_name: null,
          cloud_base_url: 'http://localhost:5001',
          last_bootstrap_at: null,
          pending_outbox_count: 0,
        })
      )
    );

    renderWithProviders(<ActivateBranchPage loginPath="/login" homePath="/" />);

    await user.type(
      await screen.findByLabelText('Device activation code'),
      'enr_live_fresh_001'
    );
    await user.click(
      screen.getByRole('button', { name: 'Activate & Start Sync' })
    );

    expect(await screen.findByText('Branch Terminal activated')).toBeDefined();
    expect(screen.queryByLabelText('Device activation code')).toBeNull();
  });

  it('shows informational notice in Cloud mode, switches to BranchLocal, and navigates to login when switching back to Cloud Hub', async () => {
    const user = userEvent.setup();
    setNodeMode('cloud');
    setMockLocalNodeState({
      is_enrolled: false,
      last_bootstrap_at: null,
      pending_outbox_count: 0,
    });

    renderWithProviders(
      <Routes>
        <Route
          path="/activate-branch"
          element={<ActivateBranchPage loginPath="/login" homePath="/" />}
        />
        <Route path="/login" element={<div>Login Screen</div>} />
      </Routes>,
      { initialEntries: ['/activate-branch'] }
    );

    expect(
      screen.getByText('Switch to Branch Terminal to activate')
    ).toBeDefined();
    await user.click(
      screen.getByRole('button', { name: 'Switch to Branch Terminal' })
    );

    expect(
      await screen.findByLabelText('Device activation code')
    ).toBeDefined();

    await user.click(screen.getByRole('button', { name: 'Central Office' }));
    await waitFor(() => {
      expect(screen.getByText('Login Screen')).toBeDefined();
    });
  });

  it('shows status error alert with Retry button and recovers on retry', async () => {
    const user = userEvent.setup();
    let shouldFail = true;
    setMockLocalNodeState({
      is_enrolled: false,
      last_bootstrap_at: null,
      pending_outbox_count: 0,
    });

    server.use(
      http.get('*/api/v1/local-node/status', () => {
        if (shouldFail) {
          return HttpResponse.json(
            {
              error: {
                code: 'INTERNAL_SERVER_ERROR',
                message: 'Local node starting up',
                details: [],
                trace_id: 'trace-status-500',
              },
            },
            { status: 500 }
          );
        }
        return HttpResponse.json({
          runtime_mode: 'BranchLocal',
          is_enrolled: false,
          organization_id: null,
          branch_id: null,
          branch_code: null,
          branch_name: null,
          cloud_base_url: 'http://localhost:5001',
          last_bootstrap_at: null,
          pending_outbox_count: 0,
        });
      })
    );

    renderWithProviders(
      <ActivateBranchPage loginPath="/login" homePath="/" />,
      {
        initialEntries: [
          {
            pathname: '/activate-branch',
            state: { allowEnrolledStatusView: true },
          },
        ],
      }
    );

    expect(await screen.findByText('Local node starting up')).toBeDefined();
    shouldFail = false;

    await user.click(screen.getByRole('button', { name: 'Retry' }));
    await user.click(
      await screen.findByRole('button', {
        name: 'Advanced server address',
      })
    );
    const urlInput = await screen.findByLabelText('Server address (optional)');
    if (!(urlInput instanceof HTMLInputElement)) {
      throw new Error('Expected Server address input');
    }
    expect(urlInput.value).toBe('http://localhost:5001');
  });

  it('maps 409 CONFLICT for already-initialized terminal to non-retryable guidance', async () => {
    const user = userEvent.setup();
    setMockLocalNodeState({
      is_enrolled: false,
      last_bootstrap_at: null,
      pending_outbox_count: 0,
    });

    server.use(
      http.post('*/api/v1/local-node/activate', () =>
        HttpResponse.json(
          {
            error: {
              code: 'CONFLICT',
              message:
                'This BranchLocal terminal is already enrolled or initialized with local branch data. Use /local-node/reauthorize for the same branch or reset as Admin.',
              details: [],
              trace_id: 'trace-409-initialized',
            },
          },
          { status: 409 }
        )
      )
    );

    renderWithProviders(
      <ActivateBranchPage loginPath="/login" homePath="/" />,
      {
        initialEntries: [
          {
            pathname: '/activate-branch',
            state: { allowEnrolledStatusView: true },
          },
        ],
      }
    );

    await user.type(
      await screen.findByLabelText('Device activation code'),
      'enr_live_fresh_001'
    );
    await user.click(
      screen.getByRole('button', { name: 'Activate & Start Sync' })
    );

    expect(
      await screen.findByText('Terminal already initialized')
    ).toBeDefined();
    expect(
      screen.getByText(
        /already enrolled or initialized with local branch data/i
      )
    ).toBeDefined();
    expect(screen.queryByRole('button', { name: 'Retry' })).toBeNull();
  });
});

it('prevents switching runtime and duplicate submissions during full-history activation', async () => {
  const user = userEvent.setup();
  setMockLocalNodeState({ is_enrolled: false });
  let release = () => {};
  const pending = new Promise<void>((resolve) => {
    release = resolve;
  });
  let calls = 0;
  server.use(
    http.post('*/api/v1/local-node/activate', async () => {
      calls++;
      await pending;
      return HttpResponse.json(
        {
          error: {
            code: 'CONFLICT',
            message: 'Retry activation',
            details: [],
            trace_id: 'test',
          },
        },
        { status: 409 }
      );
    })
  );
  renderWithProviders(<ActivateBranchPage loginPath="/login" homePath="/" />);
  await user.type(
    await screen.findByLabelText('Device activation code'),
    'msw-activation'
  );
  await user.dblClick(
    screen.getByRole('button', { name: 'Activate & Start Sync' })
  );
  try {
    const cloud = screen.getByRole('button', { name: 'Central Office' });
    expect(cloud.hasAttribute('disabled')).toBe(true);
    await user.click(cloud);
    expect(tokenStorage.getActiveNode()).toBe('branchLocal');
    expect(calls).toBe(1);
  } finally {
    release();
  }
  expect(await screen.findByRole('button', { name: 'Retry' })).toBeDefined();
});

it('hides Retry and shows Branch terminal required on runtime-mode 404 from /local-node/status (CSA-04)', async () => {
  server.use(
    http.get('*/api/v1/local-node/status', () =>
      HttpResponse.json(
        {
          error: {
            code: 'NOT_FOUND',
            message:
              'Local node status is only available on BranchLocal runtimes.',
            details: [],
            trace_id: 'trace-status-404',
          },
        },
        { status: 404 }
      )
    )
  );

  renderWithProviders(<ActivateBranchPage loginPath="/login" homePath="/" />);

  expect(await screen.findByText('Branch terminal required')).toBeDefined();
  expect(screen.queryByRole('button', { name: 'Retry' })).toBeNull();
});

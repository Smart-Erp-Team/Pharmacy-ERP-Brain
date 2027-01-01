/** @vitest-environment jsdom */
import {
  describe,
  it,
  expect,
  beforeAll,
  afterAll,
  beforeEach,
  afterEach,
  vi,
} from 'vitest';
import { setupServer } from 'msw/node';
import { http, HttpResponse } from 'msw';
import { cleanup, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import currentUserContextFixture from '@contracts/fixtures/current-user-context.json';
import { Route, Routes } from 'react-router-dom';
import { syncApiClientBaseUrl } from '../../../lib/api/client';
import { normalizeCurrentUser } from '../../../lib/api/normalizers';
import { registerSessionEndHandler } from '../../../lib/auth/sessionEvents';
import { tokenStorage } from '../../../lib/auth/tokenStorage';
import {
  MOCK_BRANCH_IDS,
  MOCK_VALID_ENROLLMENT_TOKEN,
  resetMockBranches,
} from '../../../mocks/branchHandlers';
import {
  handlers,
  resetMockLocalNode,
  setMockLocalNodeState,
} from '../../../mocks/handlers';
import { useAuthStore } from '../../../stores/authStore';
import { renderWithProviders } from '../../../test/renderWithProviders';
import type { CurrentUser } from '../../../types/api';
import { BranchEnrollmentPage } from './BranchEnrollmentPage';

const server = setupServer(...handlers);

const baseAdminUser = normalizeCurrentUser(
  currentUserContextFixture,
  '@contracts/fixtures/current-user-context.json'
);

const buildUser = (overrides: Partial<CurrentUser> = {}): CurrentUser => ({
  ...baseAdminUser,
  ...overrides,
});

beforeAll(() => server.listen());

beforeEach(() => {
  resetMockBranches();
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
  });
});

afterEach(() => {
  server.resetHandlers();
  registerSessionEndHandler(null);
  tokenStorage.clearAllNodes();
  tokenStorage.resetActiveNode();
  syncApiClientBaseUrl('cloud');
  cleanup();
});

afterAll(() => server.close());

describe('BranchEnrollmentPage', () => {
  it('allows normal usage and shows sign-in link when unauthenticated', () => {
    renderWithProviders(
      <BranchEnrollmentPage homePath="/" loginPath="/login" />
    );

    expect(
      screen.getByRole('link', { name: 'Go to sign in' }).getAttribute('href')
    ).toBe('/login');
    expect(
      screen.queryByRole('link', { name: 'Back to workspace' })
    ).toBeNull();
    expect(screen.queryByText('Wrong mode')).toBeNull();
    expect(
      screen
        .getByRole('button', { name: 'Activate Branch Terminal' })
        .hasAttribute('disabled')
    ).toBe(false);
  });

  it('allows normal usage without a warning on Cloud runtime', () => {
    useAuthStore.setState({
      currentUser: buildUser({ runtime_mode: 'Cloud' }),
      organizationCode: 'MEDCARE',
      isAuthenticated: true,
      isInitializing: false,
    });

    renderWithProviders(
      <BranchEnrollmentPage homePath="/" loginPath="/login" />
    );

    expect(
      screen
        .getByRole('link', { name: 'Back to workspace' })
        .getAttribute('href')
    ).toBe('/');
    expect(screen.queryByRole('link', { name: 'Go to sign in' })).toBeNull();
    expect(screen.queryByText('Wrong mode')).toBeNull();
    expect(
      screen
        .getByRole('button', { name: 'Activate Branch Terminal' })
        .hasAttribute('disabled')
    ).toBe(false);
  });

  it('redirects away when authenticated on BranchLocal', async () => {
    useAuthStore.setState({
      activeNode: 'branchLocal',
      currentUser: buildUser({
        runtime_mode: 'BranchLocal',
        branch_scope: 'ASSIGNED',
        branch_ids: [MOCK_BRANCH_IDS.DOWNTOWN],
      }),
      organizationCode: 'MEDCARE',
      activeBranchId: MOCK_BRANCH_IDS.DOWNTOWN,
      isAuthenticated: true,
      isInitializing: false,
    });

    renderWithProviders(
      <Routes>
        <Route
          path="/branch-enrollment"
          element={<BranchEnrollmentPage homePath="/" loginPath="/login" />}
        />
        <Route path="/" element={<div>Workspace Home</div>} />
      </Routes>,
      { initialEntries: ['/branch-enrollment'] }
    );

    expect(await screen.findByText('Workspace Home')).toBeDefined();
  });

  it('disables form with Cloud switch action when unauthenticated on unenrolled BranchLocal and redirects when enrolled', async () => {
    tokenStorage.setActiveNode('branchLocal');
    syncApiClientBaseUrl('branchLocal');
    setMockLocalNodeState({ is_enrolled: false });
    useAuthStore.setState({
      activeNode: 'branchLocal',
      isAuthenticated: false,
      isInitializing: false,
    });

    renderWithProviders(
      <Routes>
        <Route
          path="/branch-enrollment"
          element={<BranchEnrollmentPage homePath="/" loginPath="/login" />}
        />
        <Route path="/login" element={<div>Login Screen</div>} />
      </Routes>,
      { initialEntries: ['/branch-enrollment'] }
    );

    expect(await screen.findByText('Wrong mode')).toBeDefined();
    expect(
      screen.getByRole('button', { name: 'Switch to Central Office' })
    ).toBeDefined();
    expect(
      screen
        .getByRole('button', { name: 'Activate Branch Terminal' })
        .hasAttribute('disabled')
    ).toBe(true);
    cleanup();

    setMockLocalNodeState({ is_enrolled: true });
    renderWithProviders(
      <Routes>
        <Route
          path="/branch-enrollment"
          element={<BranchEnrollmentPage homePath="/" loginPath="/login" />}
        />
        <Route path="/login" element={<div>Login Screen</div>} />
      </Routes>,
      { initialEntries: ['/branch-enrollment'] }
    );

    expect(await screen.findByText('Login Screen')).toBeDefined();
  });

  it('validates empty input, maps 401 UNAUTHORIZED tokens, and displays Stage 1 RedeemEnrollment details on success', async () => {
    const user = userEvent.setup();
    renderWithProviders(
      <BranchEnrollmentPage homePath="/" loginPath="/login" />
    );

    await user.click(
      screen.getByRole('button', { name: 'Activate Branch Terminal' })
    );
    expect(
      await screen.findByText('Device activation code is required')
    ).toBeDefined();

    await user.type(
      screen.getByLabelText('Device activation code'),
      'expired-token'
    );
    await user.click(
      screen.getByRole('button', { name: 'Activate Branch Terminal' })
    );
    expect(
      await screen.findByText('Invalid or expired activation code')
    ).toBeDefined();

    await user.clear(screen.getByLabelText('Device activation code'));
    await user.type(
      screen.getByLabelText('Device activation code'),
      'invalid-token'
    );
    await user.click(
      screen.getByRole('button', { name: 'Activate Branch Terminal' })
    );
    expect(
      await screen.findByText('Invalid or expired activation code')
    ).toBeDefined();

    await user.clear(screen.getByLabelText('Device activation code'));
    await user.type(
      screen.getByLabelText('Device activation code'),
      MOCK_VALID_ENROLLMENT_TOKEN
    );
    await user.click(
      screen.getByRole('button', { name: 'Activate Branch Terminal' })
    );

    expect(await screen.findByText('Branch Terminal activated')).toBeDefined();
    const expectedCredential = `rc_live_branch_device_credential_${MOCK_BRANCH_IDS.DOWNTOWN}`;
    expect(screen.queryByText(expectedCredential)).toBeNull();
    const showKeyBtn = screen.getByRole('button', {
      name: 'Show terminal access key',
    });
    expect(showKeyBtn.getAttribute('title')).toBe('Show terminal access key');
    await user.click(showKeyBtn);
    expect(screen.getByText(expectedCredential)).toBeDefined();
    expect(
      screen.getByRole('button', { name: 'Copy Terminal access key' })
    ).toBeDefined();
    expect(screen.getByText('Access key expiry')).toBeDefined();
    await user.click(screen.getByText('Show technical details'));
    expect(
      screen.getByText(currentUserContextFixture.organization_id)
    ).toBeDefined();
    expect(
      screen.getAllByText(MOCK_BRANCH_IDS.DOWNTOWN).length
    ).toBeGreaterThan(0);
    expect(screen.getByText('Sync start point')).toBeDefined();
    expect(screen.getByText('0')).toBeDefined();
    expect(
      screen
        .getByRole('link', { name: 'Continue to sign in' })
        .getAttribute('href')
    ).toBe('/login');
    expect(screen.queryByRole('link', { name: 'Go to sign in' })).toBeNull();

    // Single-use token: second redemption attempt is rejected with 401
    await user.click(
      screen.getByRole('button', { name: 'Activate another code' })
    );
    await user.type(
      screen.getByLabelText('Device activation code'),
      MOCK_VALID_ENROLLMENT_TOKEN
    );
    await user.click(
      screen.getByRole('button', { name: 'Activate Branch Terminal' })
    );
    expect(
      await screen.findByText('Invalid or expired activation code')
    ).toBeDefined();
  });

  it('does not trigger session-end handler on 401 and omits Idempotency-Key header', async () => {
    const user = userEvent.setup();
    const sessionEndHandler = vi.fn();
    registerSessionEndHandler(sessionEndHandler);

    const seenKeys: Array<string | null> = [];
    let attempt = 0;

    server.use(
      http.post('*/api/v1/branch-enrollment', ({ request }) => {
        attempt += 1;
        seenKeys.push(request.headers.get('Idempotency-Key'));

        if (attempt === 1) {
          return HttpResponse.json(
            {
              error: {
                code: 'UNAUTHORIZED',
                message: 'Enrollment token invalid',
                details: [],
                trace_id: 'trace-enr-401',
              },
            },
            { status: 401 }
          );
        }

        if (attempt === 2) {
          return HttpResponse.json(
            {
              error: {
                code: 'INTERNAL_SERVER_ERROR',
                message: 'Transient server error',
                details: [],
                trace_id: 'trace-enr-500',
              },
            },
            { status: 500 }
          );
        }

        return HttpResponse.json({
          organization_id: currentUserContextFixture.organization_id,
          branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
          runtime_credential: 'rc_live_retry_ok',
          initial_sync_cursor: 42,
          credential_expiry: '2030-01-01T00:00:00Z',
        });
      })
    );

    renderWithProviders(
      <BranchEnrollmentPage homePath="/" loginPath="/login" />
    );

    await user.type(
      screen.getByLabelText('Device activation code'),
      'tok_first'
    );
    await user.click(
      screen.getByRole('button', { name: 'Activate Branch Terminal' })
    );
    expect(
      await screen.findByText('Invalid or expired activation code')
    ).toBeDefined();
    expect(sessionEndHandler).not.toHaveBeenCalled();

    await user.clear(screen.getByLabelText('Device activation code'));
    await user.type(
      screen.getByLabelText('Device activation code'),
      'tok_retry'
    );
    await user.click(
      screen.getByRole('button', { name: 'Activate Branch Terminal' })
    );
    expect(await screen.findByText(/Transient server error/)).toBeDefined();

    await user.click(
      screen.getByRole('button', { name: 'Activate Branch Terminal' })
    );
    expect(await screen.findByText('Branch Terminal activated')).toBeDefined();
    expect(screen.getByText('42')).toBeDefined();

    expect(seenKeys).toEqual([null, null, null]);
  });
});

/** @vitest-environment jsdom */
import { cleanup, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { setupServer } from 'msw/node';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render } from '@testing-library/react';
import {
  afterAll,
  afterEach,
  beforeAll,
  beforeEach,
  describe,
  expect,
  it,
  onTestFinished,
} from 'vitest';
import { resetMockBrainState } from '../../../mocks/brainHandlers';
import { resetMockBranches } from '../../../mocks/branchHandlers';
import {
  ADMIN_MOCK_USER,
  handlers,
  resetMockAuth,
  setMockCapabilities,
} from '../../../mocks/handlers';
import { syncApiClientBaseUrl } from '../../../lib/api/client';
import { tokenStorage } from '../../../lib/auth/tokenStorage';
import { useAuthStore } from '../../../stores/authStore';
import { renderWithProviders } from '../../../test/renderWithProviders';
import type { NormalizedCurrentUser } from '../../../types/api';
import { AuditAndSettingsPage } from './AuditAndSettingsPage';

const server = setupServer(...handlers);

beforeAll(() => server.listen());
afterAll(() => server.close());
afterEach(() => {
  cleanup();
  server.resetHandlers();
});

const ORG_ADMIN: NormalizedCurrentUser = {
  user_id: 'u-admin',
  employee_id: 'e-admin',
  organization_id: 'org-1',
  username: 'admin@medcare.test',
  role: 'Admin',
  branch_scope: 'ALL',
  branch_ids: [],
  scopes: [
    'user:admin',
    'inventory:read',
    'inventory:write',
    'sales:read',
    'sync:retry',
  ],
  runtime_mode: 'Cloud',
};

const PHARMACIST: NormalizedCurrentUser = {
  user_id: 'u-pharm',
  employee_id: 'e-pharm',
  organization_id: 'org-1',
  username: 'pharm@medcare.test',
  role: 'Pharmacist',
  branch_scope: 'ASSIGNED',
  branch_ids: ['branch-1'],
  scopes: ['inventory:read', 'inventory:write', 'sales:read'],
  runtime_mode: 'Cloud',
};

describe('AuditAndSettingsPage', () => {
  beforeEach(() => {
    resetMockAuth();
    resetMockBranches();
    resetMockBrainState();
    tokenStorage.clearAllNodes();
    tokenStorage.resetActiveNode();
    syncApiClientBaseUrl('cloud');
    setMockCapabilities({ stage: 2, runtime_mode: 'Cloud' });
  });

  it('shows 4 focused tabs for Cloud Org Admin (without duplicate AI tab) and defaults to batches', async () => {
    const user = userEvent.setup();
    let batchCalls = 0;
    const brainPaths: string[] = [];
    const observe = ({ request }: { request: Request }) => {
      const pathname = new URL(request.url).pathname;
      if (pathname.startsWith('/brain/api/v1/brain/')) {
        brainPaths.push(pathname);
      }
    };
    server.events.on('request:start', observe);
    onTestFinished(() =>
      server.events.removeListener('request:start', observe)
    );
    server.use(
      http.get('*/api/v1/inventory/batches', () => {
        batchCalls += 1;
        return HttpResponse.json({
          items: [],
          page: 1,
          page_size: 20,
          total_count: 0,
        });
      })
    );
    useAuthStore.setState({ activeNode: 'cloud' });
    await useAuthStore.getState().login({
      organization_code: 'MEDCARE',
      username: ADMIN_MOCK_USER.username,
      password: 'password123',
    });
    useAuthStore.setState({
      activeNode: 'cloud',
      currentUser: ORG_ADMIN,
      isAuthenticated: true,
      isInitializing: false,
    });

    renderWithProviders(<AuditAndSettingsPage />, {
      initialEntries: ['/audit'],
    });

    expect(
      await screen.findByText('All Branches — Expiry & Recall Registry')
    ).toBeDefined();
    expect(
      screen
        .getByRole('tab', { name: 'Batch Expiry & Recall Audit' })
        .getAttribute('aria-selected')
    ).toBe('true');
    expect(brainPaths).toEqual([]);
    cleanup();
    batchCalls = 0;

    renderWithProviders(<AuditAndSettingsPage />, {
      initialEntries: ['/audit?tab=sync'],
    });

    expect(
      await screen.findByRole('tab', { name: 'Sync Issues & Reviews' })
    ).toBeDefined();
    expect(
      screen.getByRole('tab', { name: 'Batch Expiry & Recall Audit' })
    ).toBeDefined();
    expect(
      screen.getByRole('tab', { name: 'Stock Movement Log' })
    ).toBeDefined();
    expect(screen.getByRole('tab', { name: 'Shelf Locations' })).toBeDefined();
    expect(
      screen.queryByRole('tab', { name: 'AI Alerts & Approvals' })
    ).toBeNull();
    expect(batchCalls).toBe(0);
    expect(brainPaths).toEqual([]);

    await user.click(screen.getByRole('tab', { name: 'Stock Movement Log' }));
    expect(
      await screen.findByText(
        /To reverse an entry, open Stock History on the Branch Terminal/i
      )
    ).toBeDefined();
    expect(batchCalls).toBe(0);
    expect(brainPaths).toEqual([]);
  });

  it('redirects legacy /audit?tab=ai deep-links cleanly to /ai', async () => {
    useAuthStore.setState({
      activeNode: 'cloud',
      currentUser: ORG_ADMIN,
      isAuthenticated: true,
      isInitializing: false,
    });
    const queryClient = new QueryClient({
      defaultOptions: { queries: { retry: false } },
    });

    render(
      <QueryClientProvider client={queryClient}>
        <MemoryRouter initialEntries={['/audit?tab=ai']}>
          <Routes>
            <Route
              path="/audit"
              element={<AuditAndSettingsPage aiPath="/ai" />}
            />
            <Route path="/ai" element={<div>AI Insights Destination</div>} />
          </Routes>
        </MemoryRouter>
      </QueryClientProvider>
    );

    expect(await screen.findByText('AI Insights Destination')).toBeDefined();
    queryClient.clear();
  });

  it('defaults omitted ?tab to batches and renders 2 tabs (batches, ledger) for Cloud Pharmacist without unauthorized tabs', async () => {
    let syncCalls = 0;
    server.use(
      http.get('*/api/v1/sync/conflicts', () => {
        syncCalls += 1;
        return HttpResponse.json({
          items: [],
          page: 1,
          page_size: 10,
          total_count: 0,
        });
      })
    );
    useAuthStore.setState({
      activeNode: 'cloud',
      currentUser: PHARMACIST,
      isAuthenticated: true,
      isInitializing: false,
    });

    renderWithProviders(<AuditAndSettingsPage />, {
      initialEntries: ['/audit?tab=sync'],
    });

    expect(
      await screen.findByText('All Branches — Expiry & Recall Registry')
    ).toBeDefined();
    expect(
      screen.queryByRole('tab', { name: 'Sync Issues & Reviews' })
    ).toBeNull();
    expect(screen.queryByRole('tab', { name: 'Shelf Locations' })).toBeNull();
    expect(
      screen.queryByRole('tab', { name: 'AI Alerts & Approvals' })
    ).toBeNull();
    expect(
      screen.getByRole('tab', { name: 'Batch Expiry & Recall Audit' })
    ).toBeDefined();
    expect(
      screen.getByRole('tab', { name: 'Stock Movement Log' })
    ).toBeDefined();
    expect(syncCalls).toBe(0);
  });

  it('renders ErrorAlert with supportRef when branches fail to load on ledger tab (CSA-16)', async () => {
    server.use(
      http.get('*/api/v1/branches', () =>
        HttpResponse.json(
          {
            error: {
              code: 'INTERNAL_SERVER_ERROR',
              message: 'Branch directory temporarily unavailable.',
              details: [],
              trace_id: 'trace-audit-branches-500',
            },
          },
          { status: 500 }
        )
      )
    );
    useAuthStore.setState({
      activeNode: 'cloud',
      currentUser: ORG_ADMIN,
      isAuthenticated: true,
      isInitializing: false,
    });

    renderWithProviders(<AuditAndSettingsPage />, {
      initialEntries: ['/audit?tab=ledger'],
    });

    expect(await screen.findByText('Unable to load branches')).toBeDefined();
    expect(
      screen.getByText('Branch directory temporarily unavailable.')
    ).toBeDefined();
    expect(screen.getByRole('button', { name: 'Retry' })).toBeDefined();
  });

  it('renders a disabled Branch select placeholder while branches are loading to prevent CLS (TA-17)', async () => {
    let releaseBranches: (() => void) | undefined;
    const branchesGate = new Promise<void>((resolve) => {
      releaseBranches = resolve;
    });
    server.use(
      http.get('*/api/v1/branches', async () => {
        await branchesGate;
        return HttpResponse.json({
          items: [],
          page: 1,
          page_size: 200,
          total_count: 0,
          next_cursor: null,
        });
      })
    );
    useAuthStore.setState({
      activeNode: 'cloud',
      currentUser: ORG_ADMIN,
      isAuthenticated: true,
      isInitializing: false,
    });

    renderWithProviders(<AuditAndSettingsPage />, {
      initialEntries: ['/audit?tab=ledger'],
    });

    const branchSelect = screen.getByLabelText('Branch');
    expect(branchSelect.hasAttribute('disabled')).toBe(true);
    expect(screen.getByText('Loading branches...')).toBeDefined();
    releaseBranches?.();
  });
});

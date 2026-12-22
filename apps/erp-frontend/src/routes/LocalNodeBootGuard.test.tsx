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
import { cleanup, screen } from '@testing-library/react';
import { http, HttpResponse } from 'msw';
import { setupServer } from 'msw/node';
import { useAuthStore } from '../stores/authStore';
import { renderWithProviders } from '../test/renderWithProviders';
import { LocalNodeBootGuard } from './LocalNodeBootGuard';

const server = setupServer();

beforeAll(() => server.listen());
beforeEach(() => {
  useAuthStore.setState({
    activeNode: 'branchLocal',
    isAuthenticated: false,
    isInitializing: false,
    isSwitchingNode: false,
    currentUser: null,
  });
});
afterEach(() => {
  server.resetHandlers();
  useAuthStore.setState({
    activeNode: 'cloud',
    isAuthenticated: false,
    isInitializing: false,
    isSwitchingNode: false,
    currentUser: null,
  });
  cleanup();
});
afterAll(() => server.close());

describe('LocalNodeBootGuard (PERF-002)', () => {
  it('keeps children mounted while status is pending for an authenticated BranchLocal session', async () => {
    server.use(
      http.get('*/api/v1/local-node/status', async () => {
        await new Promise(() => {
          // keep pending
        });
        return HttpResponse.json({});
      })
    );

    useAuthStore.setState({
      activeNode: 'branchLocal',
      isAuthenticated: true,
      currentUser: {
        user_id: '11111111-4444-4111-8111-000000000001',
        employee_id: '11111111-3333-4111-8111-000000000001',
        organization_id: '11111111-1111-4111-8111-000000000001',
        username: 'admin@medcare.test',
        role: 'Admin',
        branch_scope: 'ALL',
        branch_ids: [],
        scopes: ['inventory:read'],
        runtime_mode: 'BranchLocal',
      },
    });

    renderWithProviders(
      <LocalNodeBootGuard>
        <div>Persistent AppShell</div>
      </LocalNodeBootGuard>
    );

    expect(screen.getByText('Persistent AppShell')).toBeDefined();
    expect(screen.queryByText(/Checking BranchLocal node status/i)).toBeNull();
  });

  it('shows SessionLoading while status is pending for an unauthenticated BranchLocal boot', () => {
    server.use(
      http.get('*/api/v1/local-node/status', async () => {
        await new Promise(() => {
          // keep pending
        });
        return HttpResponse.json({});
      })
    );

    renderWithProviders(
      <LocalNodeBootGuard>
        <div>Protected Content</div>
      </LocalNodeBootGuard>
    );

    expect(screen.getByText(/Checking BranchLocal node status/i)).toBeDefined();
    expect(screen.queryByText('Protected Content')).toBeNull();
  });

  it('keeps children mounted immediately without loading flash or redirect while isSwitchingNode is true', () => {
    useAuthStore.setState({
      activeNode: 'branchLocal',
      isAuthenticated: false,
      isSwitchingNode: true,
    });

    renderWithProviders(
      <LocalNodeBootGuard>
        <div>Current Workspace</div>
      </LocalNodeBootGuard>
    );

    expect(screen.getByText('Current Workspace')).toBeDefined();
    expect(screen.queryByText(/Checking BranchLocal node status/i)).toBeNull();
  });
});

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
import { resetMockBranches } from '../../../mocks/branchHandlers';
import { handlers, setMockCapabilities } from '../../../mocks/handlers';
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
    resetMockBranches();
    setMockCapabilities({ stage: 2, runtime_mode: 'Cloud' });
  });

  it('shows all 4 tabs for Cloud Org Admin and mounts only the active tab panel', async () => {
    const user = userEvent.setup();
    let batchCalls = 0;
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
    useAuthStore.setState({
      activeNode: 'cloud',
      currentUser: ORG_ADMIN,
      isAuthenticated: true,
      isInitializing: false,
    });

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
    expect(batchCalls).toBe(0);

    await user.click(screen.getByRole('tab', { name: 'Stock Movement Log' }));
    expect(
      await screen.findByText(
        /To reverse an entry, open Stock History on the Branch Terminal/i
      )
    ).toBeDefined();
    expect(batchCalls).toBe(0);
  });

  it('falls back unauthorized ?tab=sync to Batch Expiry & Recall Audit for Pharmacist', async () => {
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
});

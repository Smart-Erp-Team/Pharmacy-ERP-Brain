/** @vitest-environment jsdom */
import { formatCurrencyAmount } from '../../../lib/formatCurrencyAmount';
import { cleanup, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { setupServer } from 'msw/node';
import { toast } from '../../../lib/toast';
import {
  afterAll,
  afterEach,
  beforeAll,
  beforeEach,
  describe,
  expect,
  it,
} from 'vitest';
import { syncApiClientBaseUrl } from '../../../lib/api/client';
import { tokenStorage } from '../../../lib/auth/tokenStorage';
import {
  ADMIN_MOCK_USER,
  CASHIER_MOCK_USER,
  handlers,
  PHARMACIST_MOCK_USER,
  resetMockAuth,
  resetMockCapabilities,
  resetMockDashboard,
  resetMockLocalNode,
  setMockCapabilities,
  setMockDashboardOverviewOverride,
  setMockLocalNodeState,
} from '../../../mocks/handlers';
import { MOCK_BRANCH_IDS } from '../../../mocks/salesSeed';
import { PATHS } from '../../../routes/paths';
import { useAuthStore } from '../../../stores/authStore';
import { renderWithProviders } from '../../../test/renderWithProviders';
import type { NormalizedDashboardOverview } from '../../../types/api';
import { DashboardPage } from './DashboardPage';

const server = setupServer(...handlers);

const DASHBOARD_PATH_PROPS = {
  inventoryPath: PATHS.INVENTORY,
  salesOrdersPath: PATHS.SALES_ORDERS,
  salesReturnsPath: PATHS.SALES_RETURNS,
  salesInvoicesPath: PATHS.SALES_INVOICES,
  productsPath: PATHS.PRODUCTS,
} as const;

const activeQueryClients: Array<{ clear: () => void }> = [];

function renderDashboard() {
  const result = renderWithProviders(
    <DashboardPage {...DASHBOARD_PATH_PROPS} />
  );
  activeQueryClients.push(result.queryClient);
  return result;
}

async function loginAs(
  username: string,
  node: 'cloud' | 'branchLocal' = 'cloud'
) {
  tokenStorage.setActiveNode(node);
  syncApiClientBaseUrl(node);
  useAuthStore.setState({ activeNode: node });
  await useAuthStore.getState().login({
    organization_code: 'MEDCARE',
    username,
    password: 'password123',
  });
}

beforeAll(() => server.listen({ onUnhandledRequest: 'error' }));
afterAll(() => server.close());

beforeEach(() => {
  server.resetHandlers();
  resetMockAuth();
  resetMockCapabilities();
  resetMockDashboard();
  resetMockLocalNode();
  toast.dismiss();
  window.sessionStorage.clear();
  window.localStorage.clear();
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
  server.resetHandlers();
  resetMockAuth();
  resetMockCapabilities();
  resetMockDashboard();
  resetMockLocalNode();
  toast.dismiss();
  tokenStorage.clearAllNodes();
  tokenStorage.resetActiveNode();
  syncApiClientBaseUrl('cloud');
  for (const client of activeQueryClients) {
    client.clear();
  }
  activeQueryClients.length = 0;
  cleanup();
});

describe('DashboardPage', () => {
  it('renders live Cloud org-wide KPI values, hides Pending Sync Outbox, and removes the placeholder notice', async () => {
    setMockCapabilities({ stage: 2, runtime_mode: 'Cloud' });
    await loginAs(ADMIN_MOCK_USER.username, 'cloud');

    renderDashboard();

    expect(await screen.findByText('EGP 6,665.00')).toBeDefined();
    expect(screen.getByText('EGP 149,400.50')).toBeDefined();
    expect(screen.getByText('23 invoices')).toBeDefined();
    expect(screen.getByText('510 invoices')).toBeDefined();
    expect(
      screen.getByText('Gross EGP 6,925.50 · Refunded EGP 260.50')
    ).toBeDefined();
    expect(
      screen.getByText('Gross EGP 153,130.75 · Refunded EGP 3,730.25')
    ).toBeDefined();

    expect(screen.getByText('All Branches')).toBeDefined();
    expect(screen.getByText(/^As of \d{4}-\d{2}-\d{2}$/)).toBeDefined();
    expect(screen.queryByText('Cloud')).toBeNull();

    expect(screen.queryByText('Awaiting connected data')).toBeNull();
    expect(screen.queryByText('Pending Sync Outbox')).toBeNull();
    expect(screen.queryByRole('button', { name: 'Sync Now' })).toBeNull();
  });

  it('scopes dashboard KPIs to the active branch and refetches on Refresh click', async () => {
    const user = userEvent.setup();
    setMockCapabilities({ stage: 2, runtime_mode: 'Cloud' });
    await loginAs(ADMIN_MOCK_USER.username, 'cloud');
    useAuthStore.setState({ activeBranchId: MOCK_BRANCH_IDS.DOWNTOWN });

    renderDashboard();

    expect(await screen.findByText('EGP 4,120.50')).toBeDefined();
    expect(screen.getByText(/Downtown|DT/i)).toBeDefined();
    expect(screen.getByText('14 invoices')).toBeDefined();

    setMockDashboardOverviewOverride({
      today_net_sales: 5250.0,
      today_sales_count: 18,
    });

    await user.click(screen.getByRole('button', { name: 'Refresh' }));

    expect(await screen.findByText('EGP 5,250.00')).toBeDefined();
    expect(screen.getByText('18 invoices')).toBeDefined();
  });

  it('renders all 6 operational & stock-alert deep links plus Active Catalog Products link', async () => {
    setMockCapabilities({ stage: 2, runtime_mode: 'Cloud' });
    await loginAs(ADMIN_MOCK_USER.username, 'cloud');

    setMockDashboardOverviewOverride({
      active_products_count: 91,
      low_stock_count: 8,
      out_of_stock_count: 3,
      near_expiry_batches_count: 6,
      expired_batches_count: 2,
    });
    renderDashboard();

    await screen.findByText('EGP 6,665.00');

    const lowStockLink = screen.getByRole('link', { name: /Low Stock/i });
    expect(lowStockLink.getAttribute('href')).toBe(
      `${PATHS.INVENTORY}?stock_status=LOW_STOCK`
    );
    expect(within(lowStockLink).getByText('8')).toBeDefined();

    const outOfStockLink = screen.getByRole('link', { name: /Out of Stock/i });
    expect(outOfStockLink.getAttribute('href')).toBe(
      `${PATHS.INVENTORY}?stock_status=OUT_OF_STOCK`
    );
    expect(within(outOfStockLink).getByText('3')).toBeDefined();

    const nearExpiryLink = screen.getByRole('link', { name: /Near Expiry/i });
    expect(nearExpiryLink.getAttribute('href')).toBe(
      `${PATHS.INVENTORY}?stock_status=NEAR_EXPIRY`
    );
    expect(within(nearExpiryLink).getByText('6')).toBeDefined();

    const expiredLink = screen.getByRole('link', { name: /Expired Batches/i });
    expect(expiredLink.getAttribute('href')).toBe(
      `${PATHS.INVENTORY}?stock_status=EXPIRED`
    );
    expect(within(expiredLink).getByText('2')).toBeDefined();

    const draftOrdersLink = screen.getByRole('link', {
      name: /Open Draft Orders/i,
    });
    expect(draftOrdersLink.getAttribute('href')).toBe(
      `${PATHS.SALES_ORDERS}?status=DRAFT`
    );
    // One seeded draft per branch in the sales dataset.
    expect(within(draftOrdersLink).getByText('2')).toBeDefined();

    const pendingRefundsLink = screen.getByRole('link', {
      name: /Pending Refunds/i,
    });
    expect(pendingRefundsLink.getAttribute('href')).toBe(
      `${PATHS.SALES_RETURNS}?refund_status=NOT_REFUNDED`
    );
    expect(within(pendingRefundsLink).getByText('3')).toBeDefined();

    const activeProductsLink = screen.getByRole('link', {
      name: /Active Catalog Products/i,
    });
    expect(activeProductsLink.getAttribute('href')).toBe(PATHS.PRODUCTS);
    expect(within(activeProductsLink).getByText('91')).toBeDefined();
  });

  it('omits the products link when inventory:read scope is absent', async () => {
    setMockCapabilities({ stage: 2, runtime_mode: 'Cloud' });
    await loginAs(ADMIN_MOCK_USER.username, 'cloud');
    const currentUser = useAuthStore.getState().currentUser;
    if (currentUser) {
      useAuthStore.setState({
        currentUser: {
          ...currentUser,
          scopes: ['sales:read'],
        },
      });
    }

    renderDashboard();

    await screen.findByText('EGP 6,665.00');
    expect(screen.getByText('Active Catalog Products')).toBeDefined();
    expect(
      screen.queryByRole('link', { name: /Active Catalog Products/i })
    ).toBeNull();
  });

  it('shows BranchLocal Pending Sync Outbox with Sync Now for Admin and refreshes after sync', async () => {
    const user = userEvent.setup();
    setMockCapabilities({ stage: 2, runtime_mode: 'BranchLocal' });
    setMockLocalNodeState({ pending_outbox_count: 4 });
    await loginAs(ADMIN_MOCK_USER.username, 'branchLocal');
    useAuthStore.setState({ activeBranchId: MOCK_BRANCH_IDS.DOWNTOWN });

    let syncCalls = 0;
    server.use(
      http.post('http://localhost:5002/api/v1/local-node/sync-now', () => {
        syncCalls += 1;
        setMockLocalNodeState({ pending_outbox_count: 0 });
        return HttpResponse.json({
          executed: true,
          synced_operations_count: 4,
          conflict_halted: false,
          pull_pages_applied: 1,
          bootstrap_applied: false,
          had_transient_failure: false,
          pending_outbox_count: 0,
        });
      })
    );

    renderDashboard();

    expect(await screen.findByText('Pending Sync Outbox')).toBeDefined();
    expect(screen.queryByText('BranchLocal')).toBeNull();
    expect(screen.getByText('Queued')).toBeDefined();

    await user.click(await screen.findByRole('button', { name: 'Sync Now' }));

    expect(syncCalls).toBe(1);
    expect(
      await screen.findByText('Synced 4 operation(s); 0 pending.')
    ).toBeDefined();
    expect(await screen.findByText('Up to date')).toBeDefined();
  });

  it('allows Pharmacist to trigger Sync Now on BranchLocal and surfaces warning/error toasts', async () => {
    const user = userEvent.setup();
    setMockCapabilities({ stage: 2, runtime_mode: 'BranchLocal' });
    setMockLocalNodeState({
      pending_outbox_count: 2,
      conflict_halted: true,
      had_transient_failure: false,
    });
    await loginAs(PHARMACIST_MOCK_USER.username, 'branchLocal');

    renderDashboard();

    const syncButton = await screen.findByRole('button', { name: 'Sync Now' });
    await user.click(syncButton);

    expect(
      await screen.findByText(
        'Sync paused due to a conflict. An admin can review it from Sync Issues on Central Office.'
      )
    ).toBeDefined();

    toast.dismiss();
    server.use(
      http.post('http://localhost:5002/api/v1/local-node/sync-now', () =>
        HttpResponse.json(
          {
            error: {
              code: 'INTERNAL_SERVER_ERROR',
              message: 'Local sync engine unavailable.',
              details: [],
              trace_id: 'trace-dashboard-sync-500',
            },
          },
          { status: 500 }
        )
      )
    );

    await user.click(screen.getByRole('button', { name: 'Sync Now' }));
    expect(
      await screen.findByText('Local sync engine unavailable.')
    ).toBeDefined();
  });

  it('shows BranchLocal Pending Sync Outbox count read-only without Sync Now for Cashier', async () => {
    setMockCapabilities({ stage: 2, runtime_mode: 'BranchLocal' });
    setMockLocalNodeState({ pending_outbox_count: 5 });
    await loginAs(CASHIER_MOCK_USER.username, 'branchLocal');

    renderDashboard();

    expect(await screen.findByText('Pending Sync Outbox')).toBeDefined();
    expect(screen.getByText('Queued')).toBeDefined();
    expect(
      screen.getByText('Queued local operations waiting to sync (read-only).')
    ).toBeDefined();
    expect(screen.queryByRole('button', { name: 'Sync Now' })).toBeNull();
  });

  it('renders error alert without fabricated zeros and recovers on Retry', async () => {
    const user = userEvent.setup();
    setMockCapabilities({ stage: 2, runtime_mode: 'Cloud' });
    await loginAs(ADMIN_MOCK_USER.username, 'cloud');

    let attempt = 0;
    server.use(
      http.get('*/api/v1/dashboard/overview', () => {
        attempt += 1;
        if (attempt === 1) {
          return HttpResponse.json(
            {
              error: {
                code: 'INTERNAL_SERVER_ERROR',
                message: 'Dashboard metrics service temporarily offline.',
                details: [],
                trace_id: 'trace-dashboard-503',
              },
            },
            { status: 503 }
          );
        }

        const recovered: NormalizedDashboardOverview = {
          runtime_mode: 'Cloud',
          branch_id: null,
          currency_code: 'EGP',
          as_of_business_date: '2026-12-08',
          today_sales_count: 10,
          today_gross_sales: 1200,
          today_refunded: 50,
          today_net_sales: 1150,
          month_sales_count: 100,
          month_gross_sales: 25000,
          month_refunded: 500,
          month_net_sales: 24500,
          open_draft_orders_count: 1,
          pending_refund_returns_count: 0,
          active_products_count: 45,
          low_stock_count: 2,
          out_of_stock_count: 0,
          near_expiry_batches_count: 1,
          expired_batches_count: 0,
          pending_sync_outbox_count: 0,
          pending_sync_reconciliations_count: 0,
        };
        return HttpResponse.json(recovered, { status: 200 });
      })
    );

    renderDashboard();

    expect(
      await screen.findByText('Could not load workspace overview')
    ).toBeDefined();
    expect(
      screen.getByText('Dashboard metrics service temporarily offline.')
    ).toBeDefined();
    expect(screen.queryByText('Sales Today')).toBeNull();

    await user.click(screen.getByRole('button', { name: 'Retry' }));

    expect(await screen.findByText('EGP 1,150.00')).toBeDefined();
    expect(screen.getByText('EGP 24,500.00')).toBeDefined();
    expect(screen.queryByText('Could not load workspace overview')).toBeNull();
  });

  it('suppresses initial skeleton before 150ms, renders aria-busy skeleton on slow loads, and resolves cleanly', async () => {
    setMockCapabilities({ stage: 2, runtime_mode: 'Cloud' });
    await loginAs(ADMIN_MOCK_USER.username, 'cloud');

    let releaseOverview: () => void = () => undefined;
    const gate = new Promise<void>((resolve) => {
      releaseOverview = resolve;
    });

    server.use(
      http.get('*/api/v1/dashboard/overview', async () => {
        await gate;
        const payload: NormalizedDashboardOverview = {
          runtime_mode: 'Cloud',
          branch_id: null,
          currency_code: 'EGP',
          as_of_business_date: '2026-12-08',
          today_sales_count: 7,
          today_gross_sales: 900,
          today_refunded: 0,
          today_net_sales: 900,
          month_sales_count: 80,
          month_gross_sales: 18000,
          month_refunded: 200,
          month_net_sales: 17800,
          open_draft_orders_count: 0,
          pending_refund_returns_count: 0,
          active_products_count: 50,
          low_stock_count: 1,
          out_of_stock_count: 0,
          near_expiry_batches_count: 0,
          expired_batches_count: 0,
          pending_sync_outbox_count: 0,
          pending_sync_reconciliations_count: 0,
        };
        return HttpResponse.json(payload, { status: 200 });
      })
    );

    renderDashboard();

    // Suppressed immediately on mount (< 150ms)
    expect(
      screen.queryByRole('status', { name: 'Loading workspace overview' })
    ).toBeNull();

    // Appears once the 150ms delayed-loading threshold elapses
    const skeleton = await screen.findByRole('status', {
      name: 'Loading workspace overview',
    });
    expect(skeleton.getAttribute('aria-busy')).toBe('true');

    // Release the pending request and verify skeleton clears
    releaseOverview();

    expect(await screen.findByText('EGP 900.00')).toBeDefined();
    expect(
      screen.queryByRole('status', { name: 'Loading workspace overview' })
    ).toBeNull();
  });
});

it('refuses to offer sync for a terminal belonging to another organization', async () => {
  setMockCapabilities({ stage: 2, runtime_mode: 'BranchLocal' });
  setMockLocalNodeState({
    organization_id: '22222222-1111-4111-8111-111111111101',
  });
  await loginAs(ADMIN_MOCK_USER.username, 'branchLocal');
  renderDashboard();
  await screen.findByText(
    'Queued local operations waiting to sync (read-only).'
  );
  expect(screen.queryByRole('button', { name: 'Sync Now' })).toBeNull();
});
it('warns when sync did not run even if the HTTP result was 200', async () => {
  setMockCapabilities({ stage: 2, runtime_mode: 'BranchLocal' });
  setMockLocalNodeState({ pending_outbox_count: 2 });
  await loginAs(ADMIN_MOCK_USER.username, 'branchLocal');
  server.use(
    http.post('*/api/v1/local-node/sync-now', () =>
      HttpResponse.json({
        executed: false,
        synced_operations_count: 0,
        conflict_halted: false,
        pull_pages_applied: 0,
        bootstrap_applied: false,
        had_transient_failure: false,
        pending_outbox_count: 2,
      })
    )
  );
  renderDashboard();
  await userEvent
    .setup()
    .click(await screen.findByRole('button', { name: 'Sync Now' }));
  await screen.findByText('Sync did not run. 2 pending.');
  expect(screen.getByText('Queued')).toBeDefined();
});

it('groups money, respects the sign, and keeps unit-price precision independent of totals', () => {
  expect(formatCurrencyAmount(16154.06, 'EGP')).toBe('EGP 16,154.06');
  expect(formatCurrencyAmount(-16154.06, 'EGP')).toBe('-EGP 16,154.06');
  expect(formatCurrencyAmount(-0, 'EGP')).toBe('EGP 0.00');
  expect(formatCurrencyAmount(1.2575, 'EGP')).toBe('EGP 1.26');
  expect(formatCurrencyAmount(1.2575, 'EGP', 'unit')).toBe('EGP 1.2575');
  expect(formatCurrencyAmount(null, 'EGP')).toBe('Unavailable');
});

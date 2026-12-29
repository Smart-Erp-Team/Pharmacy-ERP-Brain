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
  resetMockAuth,
  resetMockBrainState,
  resetMockCapabilities,
  resetMockDashboard,
  resetMockLocalNode,
  setMockCapabilities,
  setMockDashboardOverviewOverride,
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
  employeesPath: PATHS.EMPLOYEES,
  auditPath: PATHS.AUDIT,
  aiPath: PATHS.AI,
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
  resetMockBrainState();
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
  resetMockBrainState();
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
  it('renders calm 4 hero cards on Cloud, hides Pending Sync Outbox, and shows formatted local business date', async () => {
    setMockCapabilities({ stage: 2, runtime_mode: 'Cloud' });
    await loginAs(ADMIN_MOCK_USER.username, 'cloud');

    renderDashboard();

    expect(await screen.findByText('EGP 6,665.00')).toBeDefined();
    expect(screen.getByText('EGP 149,400.50')).toBeDefined();
    expect(screen.getByText("Today's Sales")).toBeDefined();
    expect(screen.getByText("This Month's Sales")).toBeDefined();
    expect(screen.getByText('Stock to Reorder')).toBeDefined();
    expect(screen.getByText('Expiry Watch')).toBeDefined();
    expect(screen.getByText('23 invoices')).toBeDefined();
    expect(screen.getByText('510 invoices')).toBeDefined();

    expect(screen.getByText('All Branches')).toBeDefined();
    expect(screen.getByText(/^[A-Z][a-z]{2} \d{1,2}, \d{4}$/)).toBeDefined();
    expect(screen.queryByText('Pending Sync Outbox')).toBeNull();
    expect(screen.queryByRole('button', { name: 'Sync Now' })).toBeNull();
    expect(
      screen.getByRole('link', { name: /Add Medicine/i }).getAttribute('href')
    ).toBe(`${PATHS.PRODUCTS}?action=create`);
    expect(
      screen.getByRole('link', { name: /View Stock/i }).getAttribute('href')
    ).toBe(PATHS.INVENTORY);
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

  it('links Stock to Reorder and Expiry Watch pills, omits Held orders from Needs Attention, and surfaces urgent refunds, sync issues, and AI approvals', async () => {
    setMockCapabilities({ stage: 2, runtime_mode: 'Cloud' });
    await loginAs(ADMIN_MOCK_USER.username, 'cloud');

    setMockDashboardOverviewOverride({
      low_stock_count: 8,
      out_of_stock_count: 3,
      near_expiry_batches_count: 6,
      expired_batches_count: 2,
      open_draft_orders_count: 5,
      pending_refund_returns_count: 2,
      pending_sync_reconciliations_count: 1,
    });
    renderDashboard();

    await screen.findByText('EGP 6,665.00');

    const lowStockLink = screen.getByRole('link', { name: /Low stock/i });
    expect(lowStockLink.getAttribute('href')).toBe(
      `${PATHS.INVENTORY}?stock_status=LOW_STOCK`
    );
    expect(within(lowStockLink).getByText('8')).toBeDefined();

    const outOfStockLink = screen.getByRole('link', { name: /Out of stock/i });
    expect(outOfStockLink.getAttribute('href')).toBe(
      `${PATHS.INVENTORY}?stock_status=OUT_OF_STOCK`
    );
    expect(within(outOfStockLink).getByText('3')).toBeDefined();

    const nearExpiryLink = screen.getByRole('link', { name: /Expiring soon/i });
    expect(nearExpiryLink.getAttribute('href')).toBe(
      `${PATHS.INVENTORY}?stock_status=NEAR_EXPIRY`
    );
    expect(within(nearExpiryLink).getByText('6')).toBeDefined();

    const expiredLink = screen.getByRole('link', { name: /Expired/i });
    expect(expiredLink.getAttribute('href')).toBe(
      `${PATHS.INVENTORY}?stock_status=EXPIRED`
    );
    expect(within(expiredLink).getByText('2')).toBeDefined();

    expect(screen.getByText('Needs Attention')).toBeDefined();
    expect(screen.queryByText(/held orders?/i)).toBeNull();
    const refundsLink = screen.getByRole('link', { name: /pending refunds?/i });
    expect(refundsLink.getAttribute('href')).toBe(
      `${PATHS.SALES_RETURNS}?refund_status=NOT_REFUNDED`
    );
    const syncLink = screen.getByRole('link', {
      name: /blocked sync update/i,
    });
    expect(syncLink.getAttribute('href')).toBe(`${PATHS.AUDIT}?tab=sync`);
    const aiApprovalsLink = await screen.findByRole('link', {
      name: /pending AI approval/i,
    });
    expect(aiApprovalsLink.getAttribute('href')).toBe(
      `${PATHS.AI}?tab=approvals`
    );
  });

  it('hides Needs Attention strip when urgent items are zero even if held orders exist', async () => {
    setMockCapabilities({ stage: 2, runtime_mode: 'Cloud' });
    await loginAs(ADMIN_MOCK_USER.username, 'cloud');
    server.use(
      http.get('*/brain/api/v1/brain/proposals', () =>
        HttpResponse.json({ items: [] })
      )
    );
    setMockDashboardOverviewOverride({
      open_draft_orders_count: 4,
      pending_refund_returns_count: 0,
      pending_sync_reconciliations_count: 0,
    });

    renderDashboard();

    await screen.findByText('EGP 6,665.00');
    expect(screen.queryByText('Needs Attention')).toBeNull();
  });

  it('hides This Month Sales and Add Stock (without inventory:write) for Cashiers on BranchLocal', async () => {
    setMockCapabilities({ stage: 2, runtime_mode: 'BranchLocal' });
    await loginAs(CASHIER_MOCK_USER.username, 'branchLocal');

    renderDashboard();

    await screen.findByText("Today's Sales");
    expect(screen.queryByText("This Month's Sales")).toBeNull();
    expect(screen.queryByText('Pending Sync Outbox')).toBeNull();
    expect(screen.queryByRole('link', { name: /Add Stock/i })).toBeNull();
    expect(
      screen.getByRole('link', { name: /Open POS/i }).getAttribute('href')
    ).toBe(PATHS.SALES_ORDERS);
  });

  it('shows and persists dismissal of TrialQuickStartCard per organization when catalog is empty', async () => {
    const user = userEvent.setup();
    setMockCapabilities({ stage: 2, runtime_mode: 'Cloud' });
    await loginAs(ADMIN_MOCK_USER.username, 'cloud');
    setMockDashboardOverviewOverride({
      active_products_count: 0,
      month_sales_count: 0,
    });

    const { unmount } = renderDashboard();

    expect(await screen.findByText('Quick start checklist')).toBeDefined();
    await user.click(screen.getByRole('button', { name: 'Dismiss' }));
    expect(screen.queryByText('Quick start checklist')).toBeNull();

    unmount();
    renderDashboard();
    await screen.findByText("Today's Sales");
    expect(screen.queryByText('Quick start checklist')).toBeNull();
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
    expect(screen.queryByText("Today's Sales")).toBeNull();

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

    expect(
      screen.queryByRole('status', { name: 'Loading workspace overview' })
    ).toBeNull();

    const skeleton = await screen.findByRole('status', {
      name: 'Loading workspace overview',
    });
    expect(skeleton.getAttribute('aria-busy')).toBe('true');

    releaseOverview();

    expect(await screen.findByText('EGP 900.00')).toBeDefined();
    expect(
      screen.queryByRole('status', { name: 'Loading workspace overview' })
    ).toBeNull();
  });

  it('shows Branch access restricted without Retry on 403 FORBIDDEN_BRANCH and appends 422 details without Retry (CAT-11)', async () => {
    setMockCapabilities({ stage: 2, runtime_mode: 'Cloud' });
    await loginAs(ADMIN_MOCK_USER.username, 'cloud');

    server.use(
      http.get('*/api/v1/dashboard/overview', () =>
        HttpResponse.json(
          {
            error: {
              code: 'FORBIDDEN_BRANCH',
              message: 'You are not authorized to access this branch.',
              details: [],
              trace_id: 'trace-dash-403-branch',
            },
          },
          { status: 403 }
        )
      )
    );

    const { unmount } = renderDashboard();

    expect(await screen.findByText('Branch access restricted')).toBeDefined();
    expect(screen.queryByRole('button', { name: 'Retry' })).toBeNull();
    expect(screen.queryByText(/Support ref:/)).toBeNull();

    unmount();
    server.use(
      http.get('*/api/v1/dashboard/overview', () =>
        HttpResponse.json(
          {
            error: {
              code: 'VALIDATION_ERROR',
              message: 'One or more validation errors occurred.',
              details: [
                { field: 'branch_id', issue: 'BranchId cannot be empty.' },
              ],
              trace_id: 'trace-dash-422',
            },
          },
          { status: 422 }
        )
      )
    );

    renderDashboard();

    expect(await screen.findByText(/BranchId cannot be empty\./)).toBeDefined();
    expect(screen.queryByRole('button', { name: 'Retry' })).toBeNull();
  });
});

it('groups money, respects the sign, and keeps unit-price precision independent of totals', () => {
  expect(formatCurrencyAmount(16154.06, 'EGP')).toBe('EGP 16,154.06');
  expect(formatCurrencyAmount(-16154.06, 'EGP')).toBe('-EGP 16,154.06');
  expect(formatCurrencyAmount(-0, 'EGP')).toBe('EGP 0.00');
  expect(formatCurrencyAmount(1.2575, 'EGP')).toBe('EGP 1.26');
  expect(formatCurrencyAmount(1.2575, 'EGP', 'unit')).toBe('EGP 1.2575');
  expect(formatCurrencyAmount(null, 'EGP')).toBe('Unavailable');
});

/** @vitest-environment jsdom */
import { cleanup, screen, waitFor, within } from '@testing-library/react';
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
import { syncApiClientBaseUrl } from '../../../lib/api/client';
import type { BrainInsight } from '../../../lib/api/brainSchemas';
import { tokenStorage } from '../../../lib/auth/tokenStorage';
import {
  MOCK_BRAIN_IDS,
  resetMockBrainState,
} from '../../../mocks/brainHandlers';
import {
  ADMIN_MOCK_USER,
  CASHIER_MOCK_USER,
  handlers,
  resetMockAuth,
  resetMockCapabilities,
  resetMockDashboard,
  setMockCapabilities,
} from '../../../mocks/handlers';
import {
  MOCK_BRANCH_IDS,
  resetMockInventory,
} from '../../../mocks/inventoryHandlers';
import {
  MOCK_PRODUCT_IDS,
  resetMockCatalog,
} from '../../../mocks/productHandlers';
import { PATHS } from '../../../routes/paths';
import { useAuthStore } from '../../../stores/authStore';
import { renderWithProviders } from '../../../test/renderWithProviders';
import { StockBalancesTab } from './StockBalancesTab';

const server = setupServer(...handlers);
const activeQueryClients: Array<{ clear: () => void }> = [];

function renderStockTab(branchId: string = MOCK_BRANCH_IDS.DOWNTOWN) {
  const result = renderWithProviders(
    <StockBalancesTab
      branchId={branchId}
      branchName="MedCare - Downtown Flagship (MED-DT)"
      productsPath={PATHS.PRODUCTS}
    />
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
  resetMockCatalog();
  resetMockInventory();
  resetMockBrainState();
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
  resetMockCatalog();
  resetMockInventory();
  resetMockBrainState();
  tokenStorage.clearAllNodes();
  tokenStorage.resetActiveNode();
  syncApiClientBaseUrl('cloud');
  for (const client of activeQueryClients) {
    client.clear();
  }
  activeQueryClients.length = 0;
  vi.restoreAllMocks();
  cleanup();
});

describe('StockBalancesTab AI Risk Indicators', () => {
  it('issues a single branch-scoped insights query, renders O(1) risk badges and risk strip, and opens ReorderProposalModal from expanded detail', async () => {
    const user = userEvent.setup();
    setMockCapabilities({ stage: 2, runtime_mode: 'Cloud' });
    await loginAs(ADMIN_MOCK_USER.username, 'cloud');

    const brainRequests: URL[] = [];
    const listener = ({ request }: { request: Request }) => {
      const url = new URL(request.url);
      if (url.pathname.includes('/brain/')) {
        brainRequests.push(url);
      }
    };
    server.events.on('request:start', listener);

    renderStockTab(MOCK_BRANCH_IDS.DOWNTOWN);

    expect(await screen.findByText('Panadol Extra 500mg')).toBeDefined();
    expect(await screen.findByText('~3 days left')).toBeDefined();
    expect(screen.getByText('~2 days left')).toBeDefined();
    expect(screen.getByText('AI stock alerts: 2 urgent')).toBeDefined();

    // Exactly ONE branch-scoped Brain insights query on render (zero N+1)
    expect(brainRequests).toHaveLength(1);
    expect(brainRequests[0]?.pathname).toContain(
      '/brain/api/v1/brain/insights'
    );
    expect(brainRequests[0]?.searchParams.get('branch_id')).toBe(
      MOCK_BRANCH_IDS.DOWNTOWN
    );

    // Collapsible risk strip expands cleanly
    await user.click(
      screen.getByRole('button', { name: /Show details \(2\)/i })
    );
    expect(screen.getByRole('button', { name: 'Hide details' })).toBeDefined();

    // Expand Panadol Extra row to see AI detail & review button
    await user.click(
      screen.getByRole('button', {
        name: 'Toggle batch breakdown for Panadol Extra 500mg',
      })
    );

    const reviewBtn = await screen.findByRole('button', {
      name: 'Review Reorder Suggestion',
    });
    const forecastLink = screen.getByRole('link', {
      name: /View Demand Forecast/i,
    });
    expect(forecastLink.getAttribute('href')).toBe(
      `${PATHS.PRODUCTS}?productId=${MOCK_PRODUCT_IDS.PANADOL_EXTRA}&tab=forecast&branchId=${MOCK_BRANCH_IDS.DOWNTOWN}`
    );

    await user.click(reviewBtn);
    const dialog = await screen.findByRole('dialog');
    expect(
      within(dialog).getByText('Review Suggested Reorder Rule')
    ).toBeDefined();

    server.events.removeListener('request:start', listener);
  });

  it('picks highest severity insight per product and formats unusual_demand as Sales spike', async () => {
    setMockCapabilities({ stage: 2, runtime_mode: 'Cloud' });
    await loginAs(ADMIN_MOCK_USER.username, 'cloud');

    const spikeInsight: BrainInsight = {
      id: MOCK_BRAIN_IDS.INSIGHT_VITAMIN_ALX,
      insight_type: 'unusual_demand',
      entity_type: 'product',
      entity_id: MOCK_PRODUCT_IDS.VITAMIN_D3,
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
      severity: 'medium',
      confidence: 0.72,
      generated_at: new Date().toISOString(),
      data_as_of: new Date().toISOString(),
      freshness: 'fresh',
      metrics: {
        available: null,
        demand_per_day: null,
        days_of_cover: null,
        lead_time_days: null,
      },
      factors: [],
      explanation: { text: 'High unusual demand.', source: 'template' },
      recommendation: null,
      unavailable_reasons: [],
      sources: {
        rule_version: 'risk-rules-v1',
        forecast_id: null,
        model_version: null,
        anomaly_event_id: 'b5000000-0000-4000-8000-000000000001',
      },
    };
    const lowStockInsight: BrainInsight = {
      ...spikeInsight,
      id: 'b2000000-0000-4000-8000-000000000099',
      insight_type: 'stockout_risk',
      severity: 'low',
      metrics: {
        available: 100,
        demand_per_day: 10,
        days_of_cover: 10,
        lead_time_days: 3,
      },
      explanation: { text: 'Lower priority.', source: 'template' },
    };

    server.use(
      http.get('*/brain/api/v1/brain/insights', () =>
        HttpResponse.json({ items: [lowStockInsight, spikeInsight] })
      )
    );

    renderStockTab(MOCK_BRANCH_IDS.DOWNTOWN);

    expect(await screen.findByText('Vitamin D3 5000 IU')).toBeDefined();
    expect(await screen.findByText('Sales spike')).toBeDefined();
    expect(screen.queryByText('~10 days left')).toBeNull();
  });

  it('makes zero Brain calls and hides AI badges/strip on BranchLocal or for Cashier', async () => {
    const brainUrls: string[] = [];
    const listener = ({ request }: { request: Request }) => {
      if (request.url.includes('/brain/')) {
        brainUrls.push(request.url);
      }
    };
    server.events.on('request:start', listener);

    setMockCapabilities({ stage: 2, runtime_mode: 'Cloud' });
    await loginAs(CASHIER_MOCK_USER.username, 'cloud');
    const first = renderStockTab(MOCK_BRANCH_IDS.DOWNTOWN);
    expect(await screen.findByText('Panadol Extra 500mg')).toBeDefined();
    expect(screen.queryByText(/AI stock alerts/i)).toBeNull();
    expect(screen.queryByText('~3 days left')).toBeNull();
    first.unmount();

    setMockCapabilities({ stage: 2, runtime_mode: 'BranchLocal' });
    await loginAs(ADMIN_MOCK_USER.username, 'branchLocal');
    renderStockTab(MOCK_BRANCH_IDS.DOWNTOWN);
    expect(await screen.findByText('Panadol Extra 500mg')).toBeDefined();
    await waitFor(() => {
      expect(screen.queryByText(/AI stock alerts/i)).toBeNull();
    });
    expect(screen.queryByText('~3 days left')).toBeNull();

    server.events.removeListener('request:start', listener);
    expect(brainUrls).toHaveLength(0);
  });
});

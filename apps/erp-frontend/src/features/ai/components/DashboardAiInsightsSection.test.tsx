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
import type {
  BrainInsight,
  BrainUpsertReorderRuleProposal,
} from '../../../lib/api/brainSchemas';
import { tokenStorage } from '../../../lib/auth/tokenStorage';
import {
  MOCK_BRAIN_IDS,
  MOCK_BRAIN_PROPOSAL_HASHES,
  resetMockBrainState,
} from '../../../mocks/brainHandlers';
import { MOCK_BRANCH_IDS } from '../../../mocks/branchHandlers';
import {
  ADMIN_MOCK_USER,
  CASHIER_MOCK_USER,
  handlers,
  resetMockAuth,
  resetMockCapabilities,
  setMockCapabilities,
} from '../../../mocks/handlers';
import { MOCK_PRODUCT_IDS } from '../../../mocks/productHandlers';
import { PATHS } from '../../../routes/paths';
import { useAuthStore } from '../../../stores/authStore';
import { renderWithProviders } from '../../../test/renderWithProviders';
import { DashboardAiInsightsSection } from './DashboardAiInsightsSection';

const server = setupServer(...handlers);
const activeQueryClients: Array<{ clear: () => void }> = [];

function renderSection(activeBranchId: string | null = null) {
  const result = renderWithProviders(
    <DashboardAiInsightsSection
      activeBranchId={activeBranchId}
      productsPath={PATHS.PRODUCTS}
      aiPath={PATHS.AI}
      auditPath={PATHS.AUDIT}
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

function makeExtraInsight(index: number, branchId: string): BrainInsight {
  return {
    id: `b2000000-0000-4000-8000-0000000000${String(10 + index)}`,
    insight_type: 'stockout_risk',
    entity_type: 'product',
    entity_id: MOCK_PRODUCT_IDS.PANADOL_EXTRA,
    branch_id: branchId,
    severity: 'medium',
    confidence: 0.78,
    generated_at: new Date().toISOString(),
    data_as_of: new Date().toISOString(),
    freshness: 'fresh',
    metrics: {
      available: 20,
      demand_per_day: 5,
      days_of_cover: 4,
      lead_time_days: 3,
    },
    factors: [],
    explanation: {
      text: `Alert ${index} stockout warning`,
      source: 'template',
    },
    recommendation: null,
    unavailable_reasons: [],
    sources: {
      rule_version: 'risk-rules-v1',
      forecast_id: null,
      model_version: null,
      anomaly_event_id: null,
    },
  };
}

beforeAll(() => server.listen({ onUnhandledRequest: 'error' }));
afterAll(() => server.close());

beforeEach(() => {
  server.resetHandlers();
  resetMockAuth();
  resetMockCapabilities();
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

describe('DashboardAiInsightsSection', () => {
  it('renders top 3 alerts, resolves medicine & branch names, keeps Low Stock Forecast non-link, and links to Demand Forecast & Audit AI tab', async () => {
    setMockCapabilities({ stage: 2, runtime_mode: 'Cloud' });
    await loginAs(ADMIN_MOCK_USER.username, 'cloud');

    server.use(
      http.get('*/brain/api/v1/brain/insights', () =>
        HttpResponse.json({
          items: [
            makeExtraInsight(1, MOCK_BRANCH_IDS.DOWNTOWN),
            makeExtraInsight(2, MOCK_BRANCH_IDS.DOWNTOWN),
            makeExtraInsight(3, MOCK_BRANCH_IDS.ALEXANDRIA),
            makeExtraInsight(4, MOCK_BRANCH_IDS.ALEXANDRIA),
            makeExtraInsight(5, MOCK_BRANCH_IDS.ALEXANDRIA),
          ],
        })
      )
    );

    renderSection(null);

    expect(await screen.findByText('Smart Stock Alerts')).toBeDefined();
    await waitFor(() => {
      expect(screen.getAllByRole('article')).toHaveLength(3);
    });
    expect(await screen.findAllByText('Panadol Extra 500mg')).toHaveLength(3);
    expect(
      (await screen.findAllByText(/MED-DT — MedCare - Downtown Flagship/))
        .length
    ).toBeGreaterThanOrEqual(1);
    expect(
      screen.getAllByText('Low Stock Forecast').length
    ).toBeGreaterThanOrEqual(1);
    expect(screen.queryByRole('link', { name: /Low stock/i })).toBeNull();

    const forecastLinks = screen.getAllByRole('link', {
      name: /View Demand Forecast/i,
    });
    expect(forecastLinks[0]?.getAttribute('href')).toBe(
      `${PATHS.PRODUCTS}?productId=${MOCK_PRODUCT_IDS.PANADOL_EXTRA}&tab=forecast&branchId=${MOCK_BRANCH_IDS.DOWNTOWN}`
    );

    const pendingLink = await screen.findByRole('link', {
      name: /Pending Approvals \(1\)/i,
    });
    expect(pendingLink.getAttribute('href')).toBe(`${PATHS.AI}?tab=approvals`);
    expect(
      screen.getByRole('link', { name: /AI Insights/i }).getAttribute('href')
    ).toBe(PATHS.AI);
  });

  it('requests proposals with limit=200, displays 200+ when saturated, and filters pending count by active branch', async () => {
    setMockCapabilities({ stage: 2, runtime_mode: 'Cloud' });
    await loginAs(ADMIN_MOCK_USER.username, 'cloud');

    let capturedLimit: string | null = null;
    const makePendingProposal = (
      idx: number,
      branchId: string
    ): BrainUpsertReorderRuleProposal => ({
      id: `b4000000-0000-4000-8000-${String(idx).padStart(12, '0')}`,
      tool_name: 'upsert_reorder_rule',
      tool_version: '1.0',
      arguments: {
        branch_id: branchId,
        product_id: MOCK_PRODUCT_IDS.PANADOL_EXTRA,
        reorder_point_base: 72,
        reorder_quantity_base: 168,
        max_quantity_base: null,
      },
      arguments_sha256: MOCK_BRAIN_PROPOSAL_HASHES.PANADOL_DT,
      proposed_by: 'rules',
      reason: 'Raise reorder point.',
      recommendation_id: MOCK_BRAIN_IDS.REC_PANADOL_DT,
      risk_assessment_id: null,
      idempotency_key: `b4000000-0000-4000-8000-${String(idx).padStart(12, '0')}`,
      status: 'pending',
      created_at: new Date().toISOString(),
      expires_at: new Date(Date.now() + 86_400_000).toISOString(),
    });

    const saturatedItems = Array.from({ length: 200 }, (_, index) =>
      makePendingProposal(
        index + 1,
        index < 2 ? MOCK_BRANCH_IDS.ALEXANDRIA : MOCK_BRANCH_IDS.DOWNTOWN
      )
    );

    server.use(
      http.get('*/brain/api/v1/brain/proposals', ({ request }) => {
        capturedLimit = new URL(request.url).searchParams.get('limit');
        return HttpResponse.json({ items: saturatedItems });
      })
    );

    const { unmount } = renderSection(null);
    expect(
      await screen.findByRole('link', { name: /Pending Approvals \(200\+\)/i })
    ).toBeDefined();
    expect(capturedLimit).toBe('200');

    unmount();
    renderSection(MOCK_BRANCH_IDS.ALEXANDRIA);
    expect(
      await screen.findByRole('link', { name: /Pending Approvals \(2\+\)/i })
    ).toBeDefined();
  });

  it('opens ReorderProposalModal from Review Suggested Reorder Level and handles unusual_demand terse copy', async () => {
    const user = userEvent.setup();
    setMockCapabilities({ stage: 2, runtime_mode: 'Cloud' });
    await loginAs(ADMIN_MOCK_USER.username, 'cloud');

    renderSection(null);

    expect(
      await screen.findByText('Unusual sales spike detected for this medicine.')
    ).toBeDefined();

    const reviewButtons = await screen.findAllByRole('button', {
      name: 'Review Suggested Reorder Level',
    });
    await user.click(reviewButtons[0]);

    const dialog = await screen.findByRole('dialog');
    expect(
      within(dialog).getByText('Review Suggested Reorder Rule')
    ).toBeDefined();
    expect(
      await within(dialog).findByRole('button', {
        name: /Approve & Update ERP/i,
      })
    ).toBeDefined();
  });

  it('renders a CLS-safe calm empty card when no alerts are active', async () => {
    setMockCapabilities({ stage: 2, runtime_mode: 'Cloud' });
    await loginAs(ADMIN_MOCK_USER.username, 'cloud');

    server.use(
      http.get('*/brain/api/v1/brain/insights', () =>
        HttpResponse.json({ items: [] })
      ),
      http.get('*/brain/api/v1/brain/proposals', () =>
        HttpResponse.json({ items: [] })
      )
    );

    renderSection(null);

    expect(
      await screen.findByText(
        'All clear — no stockout warnings or unusual demand right now.'
      )
    ).toBeDefined();
    expect(
      screen.queryByRole('link', { name: /Pending Approvals/i })
    ).toBeNull();
  });

  it('shows calm degraded alert on 503 and recovers cleanly on Retry', async () => {
    const user = userEvent.setup();
    setMockCapabilities({ stage: 2, runtime_mode: 'Cloud' });
    await loginAs(ADMIN_MOCK_USER.username, 'cloud');

    let attempt = 0;
    server.use(
      http.get('*/brain/api/v1/brain/insights', () => {
        attempt += 1;
        if (attempt === 1) {
          return HttpResponse.json(
            {
              error: {
                code: 'DEPENDENCY_UNAVAILABLE',
                message: 'Brain database unavailable.',
                details: [],
                trace_id: 'trace-dash-brain-503',
              },
            },
            { status: 503 }
          );
        }
        return HttpResponse.json({ items: [] });
      })
    );

    renderSection(null);

    expect(
      await screen.findByText('AI service temporarily unavailable')
    ).toBeDefined();

    await user.click(screen.getByRole('button', { name: 'Retry' }));

    expect(
      await screen.findByText(
        'All clear — no stockout warnings or unusual demand right now.'
      )
    ).toBeDefined();
  });

  it('renders nothing and fires zero Brain calls for Cashier or BranchLocal', async () => {
    const brainUrls: string[] = [];
    const listener = ({ request }: { request: Request }) => {
      if (request.url.includes('/brain/')) {
        brainUrls.push(request.url);
      }
    };
    server.events.on('request:start', listener);

    setMockCapabilities({ stage: 2, runtime_mode: 'Cloud' });
    await loginAs(CASHIER_MOCK_USER.username, 'cloud');
    const first = renderSection(null);
    expect(screen.queryByText('Smart Stock Alerts')).toBeNull();
    first.unmount();

    setMockCapabilities({ stage: 2, runtime_mode: 'BranchLocal' });
    await loginAs(ADMIN_MOCK_USER.username, 'branchLocal');
    renderSection(MOCK_BRANCH_IDS.DOWNTOWN);
    expect(screen.queryByText('Smart Stock Alerts')).toBeNull();

    server.events.removeListener('request:start', listener);
    expect(brainUrls).toHaveLength(0);
  });
});

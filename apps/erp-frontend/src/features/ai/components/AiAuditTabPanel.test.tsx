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
} from 'vitest';
import type {
  BrainInsight,
  BrainProposalStatus,
  BrainUpsertReorderRuleProposal,
} from '../../../lib/api/brainSchemas';
import { syncApiClientBaseUrl } from '../../../lib/api/client';
import { tokenStorage } from '../../../lib/auth/tokenStorage';
import {
  MOCK_BRAIN_PROPOSAL_HASHES,
  resetMockBrainState,
} from '../../../mocks/brainHandlers';
import {
  MOCK_BRANCH_IDS,
  resetMockBranches,
} from '../../../mocks/branchHandlers';
import {
  ADMIN_MOCK_USER,
  PHARMACIST_MOCK_USER,
  handlers,
  resetMockAuth,
  resetMockCapabilities,
  setMockCapabilities,
} from '../../../mocks/handlers';
import { MOCK_PRODUCT_IDS } from '../../../mocks/productHandlers';
import { PATHS } from '../../../routes/paths';
import { useAuthStore } from '../../../stores/authStore';
import { renderWithProviders } from '../../../test/renderWithProviders';
import type { Branch } from '../../../types/api';
import { AiAuditTabPanel } from './AiAuditTabPanel';

const server = setupServer(...handlers);
const activeQueryClients: Array<{ clear: () => void }> = [];

const TEST_BRANCHES: readonly Branch[] = [
  {
    branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
    organization_id: '11111111-1111-4111-8111-111111111101',
    branch_code: 'MED-DT',
    name: 'MedCare - Downtown Flagship',
    address: {
      line1: '12 Talaat Harb St',
      line2: null,
      city: 'Cairo',
      region: 'Cairo',
      postal_code: '11511',
      country_code: 'EG',
    },
    is_active: true,
    created_at: '2026-01-15T08:00:00Z',
    updated_at: '2026-11-25T10:00:00Z',
  },
  {
    branch_id: MOCK_BRANCH_IDS.ALEXANDRIA,
    organization_id: '11111111-1111-4111-8111-111111111101',
    branch_code: 'MED-ALX',
    name: 'MedCare - Alexandria Corniche',
    address: {
      line1: '45 Corniche Rd',
      line2: null,
      city: 'Alexandria',
      region: 'Alexandria',
      postal_code: '21500',
      country_code: 'EG',
    },
    is_active: true,
    created_at: '2026-01-16T08:00:00Z',
    updated_at: '2026-11-25T10:00:00Z',
  },
];

function renderPanel(branches: readonly Branch[] = TEST_BRANCHES) {
  const result = renderWithProviders(
    <AiAuditTabPanel branches={branches} productsPath={PATHS.PRODUCTS} />
  );
  activeQueryClients.push(result.queryClient);
  return result;
}

async function loginAs(username: string) {
  tokenStorage.setActiveNode('cloud');
  syncApiClientBaseUrl('cloud');
  useAuthStore.setState({ activeNode: 'cloud' });
  await useAuthStore.getState().login({
    organization_code: 'MEDCARE',
    username,
    password: 'password123',
  });
}

function makeProposal(
  index: number,
  overrides: Partial<BrainUpsertReorderRuleProposal> = {}
): BrainUpsertReorderRuleProposal {
  const id = `b4000000-0000-4000-8000-${String(100 + index).padStart(12, '0')}`;
  return {
    id,
    tool_name: 'upsert_reorder_rule',
    tool_version: '1.0',
    arguments: {
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
      product_id: MOCK_PRODUCT_IDS.PANADOL_EXTRA,
      reorder_point_base: 50 + index,
      reorder_quantity_base: 100 + index,
      max_quantity_base: null,
    },
    arguments_sha256: MOCK_BRAIN_PROPOSAL_HASHES.PANADOL_DT,
    proposed_by: 'rules',
    reason: `Proposal note #${index}`,
    recommendation_id: null,
    risk_assessment_id: null,
    idempotency_key: id,
    status: 'pending',
    created_at: '2026-12-29T10:00:00Z',
    expires_at: '2026-12-30T10:00:00Z',
    ...overrides,
  };
}

function makeInsight(
  index: number,
  overrides: Partial<BrainInsight> = {}
): BrainInsight {
  return {
    id: `b2000000-0000-4000-8000-${String(100 + index).padStart(12, '0')}`,
    insight_type: 'stockout_risk',
    entity_type: 'product',
    entity_id: MOCK_PRODUCT_IDS.PANADOL_EXTRA,
    branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
    severity: 'high',
    confidence: 0.85,
    generated_at: '2026-12-29T10:00:00Z',
    data_as_of: '2026-12-29T09:45:00Z',
    freshness: 'fresh',
    metrics: {
      available: 20,
      demand_per_day: 8,
      days_of_cover: 2.5,
      lead_time_days: 3,
    },
    factors: [],
    explanation: {
      text: `Alert explanation #${index}`,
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
    ...overrides,
  };
}

beforeAll(() => server.listen({ onUnhandledRequest: 'error' }));
afterAll(() => server.close());

beforeEach(() => {
  resetMockAuth();
  resetMockBranches();
  resetMockBrainState();
  resetMockCapabilities();
  setMockCapabilities({ stage: 2, runtime_mode: 'Cloud' });
  tokenStorage.clearAllNodes();
  tokenStorage.resetActiveNode();
  syncApiClientBaseUrl('cloud');
  useAuthStore.setState({
    activeNode: 'cloud',
    currentUser: null,
    isAuthenticated: false,
    isInitializing: false,
    isSwitchingNode: false,
  });
});

afterEach(() => {
  server.resetHandlers();
  for (const client of activeQueryClients) {
    client.clear();
  }
  activeQueryClients.length = 0;
  cleanup();
});

describe('AiAuditTabPanel', () => {
  it('supports all 8 proposal statuses, defaults to All branches, filters by branch client-side, and avoids N+1 product lookups', async () => {
    const user = userEvent.setup();
    await loginAs(ADMIN_MOCK_USER.username);

    const requestedStatuses: string[] = [];
    const sawBranchParamOnProposals: boolean[] = [];
    const singleProductLookups: string[] = [];

    server.events.on('request:start', ({ request }) => {
      const url = new URL(request.url);
      if (url.pathname === '/brain/api/v1/brain/proposals') {
        requestedStatuses.push(url.searchParams.get('status') ?? '');
        sawBranchParamOnProposals.push(url.searchParams.has('branch_id'));
      }
      if (/^\/api\/v1\/products\/[^/]+$/.test(url.pathname)) {
        singleProductLookups.push(url.pathname);
      }
    });

    server.use(
      http.get('*/brain/api/v1/brain/proposals', ({ request }) => {
        const status = new URL(request.url).searchParams.get('status');
        if (status === 'pending') {
          return HttpResponse.json({
            items: [
              makeProposal(1, {
                arguments: {
                  branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
                  product_id: MOCK_PRODUCT_IDS.PANADOL_EXTRA,
                  reorder_point_base: 72,
                  reorder_quantity_base: 168,
                  max_quantity_base: null,
                },
                reason: 'Downtown Panadol suggestion',
              }),
              makeProposal(2, {
                arguments: {
                  branch_id: MOCK_BRANCH_IDS.ALEXANDRIA,
                  product_id: MOCK_PRODUCT_IDS.VITAMIN_D3,
                  reorder_point_base: 30,
                  reorder_quantity_base: 90,
                  max_quantity_base: 200,
                },
                reason: 'Alexandria Vitamin D3 suggestion',
              }),
            ],
          });
        }
        return HttpResponse.json({ items: [] });
      })
    );

    renderPanel();

    expect(
      await screen.findByText('Downtown Panadol suggestion')
    ).toBeDefined();
    expect(screen.getByText('Alexandria Vitamin D3 suggestion')).toBeDefined();

    const statusSelect = screen.getByLabelText('Approval status');
    if (!(statusSelect instanceof HTMLSelectElement)) {
      throw new Error('Expected Approval status select element');
    }
    const optionValues = Array.from(statusSelect.options).map((o) => o.value);
    const expectedStatuses: readonly BrainProposalStatus[] = [
      'pending',
      'executing',
      'approved',
      'succeeded',
      'failed',
      'rejected',
      'expired',
      'cancelled',
    ];
    expect(optionValues).toEqual(expectedStatuses);

    const branchSelect = screen.getByLabelText('Branch');
    if (!(branchSelect instanceof HTMLSelectElement)) {
      throw new Error('Expected Branch select element');
    }
    expect(branchSelect.value).toBe('');
    await user.selectOptions(branchSelect, MOCK_BRANCH_IDS.ALEXANDRIA);

    expect(screen.queryByText('Downtown Panadol suggestion')).toBeNull();
    expect(screen.getByText('Alexandria Vitamin D3 suggestion')).toBeDefined();

    await user.selectOptions(statusSelect, 'executing');
    expect(await screen.findByText('No in progress suggestions')).toBeDefined();

    await user.selectOptions(statusSelect, 'succeeded');
    expect(await screen.findByText('No applied suggestions')).toBeDefined();

    expect(requestedStatuses).toContain('pending');
    expect(requestedStatuses).toContain('executing');
    expect(requestedStatuses).toContain('succeeded');
    expect(sawBranchParamOnProposals.every((v) => !v)).toBe(true);
    expect(singleProductLookups).toEqual([]);
  });

  it('paginates proposals 10 per page and opens ReorderProposalModal to approve', async () => {
    const user = userEvent.setup();
    await loginAs(ADMIN_MOCK_USER.username);

    const twelveProposals = Array.from({ length: 12 }, (_, idx) =>
      makeProposal(idx + 1, { reason: `Paged proposal #${idx + 1}` })
    );

    server.use(
      http.get('*/brain/api/v1/brain/proposals', () =>
        HttpResponse.json({ items: twelveProposals })
      )
    );

    renderPanel();

    expect(await screen.findByText('Paged proposal #1')).toBeDefined();
    expect(screen.getByText('Showing 1–10 of 12')).toBeDefined();
    expect(screen.queryByText('Paged proposal #11')).toBeNull();

    await user.click(screen.getByRole('button', { name: 'Next page' }));
    expect(await screen.findByText('Paged proposal #11')).toBeDefined();
    expect(screen.getByText('Showing 11–12 of 12')).toBeDefined();

    const [firstReviewBtn] = screen.getAllByRole('button', {
      name: 'Review & Approve',
    });
    if (!firstReviewBtn) {
      throw new Error('Expected Review & Approve button');
    }
    await user.click(firstReviewBtn);
    const dialog = await screen.findByRole('dialog');
    expect(
      within(dialog).getByText('Review Suggested Reorder Rule')
    ).toBeDefined();
    expect(within(dialog).getByText('Paged proposal #11')).toBeDefined();
  });

  it('filters All Alerts by severity and branch, paginates 10/page, and flags stale alerts', async () => {
    const user = userEvent.setup();
    await loginAs(ADMIN_MOCK_USER.username);

    const insightRequests: string[] = [];
    const twelveInsights = Array.from({ length: 12 }, (_, idx) =>
      makeInsight(idx + 1, {
        freshness: idx === 0 ? 'stale' : 'fresh',
        unavailable_reasons: idx === 0 ? ['DATA_STALE'] : [],
        metrics: {
          available: 10,
          demand_per_day: 5,
          days_of_cover: null,
          lead_time_days: 3,
        },
        explanation: {
          text: `Stale-aware alert #${idx + 1}`,
          source: 'template',
        },
      })
    );

    server.use(
      http.get('*/brain/api/v1/brain/insights', ({ request }) => {
        insightRequests.push(new URL(request.url).search);
        const url = new URL(request.url);
        const severity = url.searchParams.get('severity');
        if (severity === 'low') {
          return HttpResponse.json({ items: [] });
        }
        return HttpResponse.json({ items: twelveInsights });
      })
    );

    renderPanel();

    await user.click(screen.getByRole('tab', { name: 'All Alerts' }));

    expect(await screen.findByText('Stale-aware alert #1')).toBeDefined();
    expect(screen.getByText('Showing 1–10 of 12')).toBeDefined();
    expect(
      screen.getByText(/Some alerts reflect older sales data/i)
    ).toBeDefined();

    await user.click(screen.getByRole('button', { name: 'Next page' }));
    expect(await screen.findByText('Stale-aware alert #11')).toBeDefined();

    await user.selectOptions(screen.getByLabelText('Alert priority'), 'low');
    expect(
      await screen.findByText('All clear — no active AI alerts')
    ).toBeDefined();
    expect(insightRequests.some((q) => q.includes('severity=low'))).toBe(true);
    await user.click(screen.getByRole('button', { name: 'Clear filters' }));
    expect(await screen.findByText('Stale-aware alert #1')).toBeDefined();
  });

  it('fetches Admin Job Health lazily only on expand, shows PARTIAL/failures/empty jobs, and hides card for Pharmacist', async () => {
    const user = userEvent.setup();
    await loginAs(ADMIN_MOCK_USER.username);

    let healthCalls = 0;
    let jobCalls = 0;

    server.use(
      http.get('*/brain/api/v1/brain/health', () => {
        healthCalls += 1;
        return HttpResponse.json({
          status: 'ok',
          version: '0.1.0',
          contract_version: '1.4',
          checks: {
            database: 'ok',
            canonical: 'unknown',
            llm: 'disabled',
          },
        });
      }),
      http.get('*/brain/api/v1/brain/admin/jobs', () => {
        jobCalls += 1;
        if (jobCalls === 1) {
          return HttpResponse.json({
            items: [
              {
                job: 'sales_poll',
                last_status: 'succeeded',
                last_started_at: '2026-12-29T09:00:00Z',
                last_finished_at: '2026-12-29T09:01:00Z',
                last_error_code: 'PARTIAL',
                consecutive_failures: 0,
              },
              {
                job: 'forecast_inference',
                last_status: 'failed',
                last_started_at: '2026-12-29T08:00:00Z',
                last_finished_at: '2026-12-29T08:02:00Z',
                last_error_code: 'DB_ERROR',
                consecutive_failures: 2,
              },
            ],
          });
        }
        return HttpResponse.json({ items: [] });
      })
    );

    const view = renderPanel();
    expect(await screen.findByLabelText('Approval status')).toBeDefined();

    // ZERO calls to health/jobs before Admin expands the card
    expect(healthCalls).toBe(0);
    expect(jobCalls).toBe(0);

    await user.click(
      screen.getByRole('button', { name: /AI Sync & Job Health/i })
    );

    expect(await screen.findByText('AI Service: Online')).toBeDefined();
    expect(screen.getByText('Database connected')).toBeDefined();
    expect(screen.getByText('Template explanations active')).toBeDefined();
    expect(screen.getByText('Sales Sync')).toBeDefined();
    expect(screen.getByText('Completed with warnings')).toBeDefined();
    expect(screen.getByText('Demand Forecasts')).toBeDefined();
    expect(screen.getByText('2 consecutive failures')).toBeDefined();
    expect(healthCalls).toBe(1);
    expect(jobCalls).toBe(1);

    await user.click(screen.getByRole('button', { name: 'Refresh' }));
    expect(
      await screen.findByText('No background jobs have run yet.')
    ).toBeDefined();
    await waitFor(() => expect(jobCalls).toBe(2));

    // Pharmacist: card is completely hidden and fires zero calls
    view.unmount();
    cleanup();
    healthCalls = 0;
    jobCalls = 0;
    await loginAs(PHARMACIST_MOCK_USER.username);
    renderPanel();

    expect(await screen.findByLabelText('Approval status')).toBeDefined();
    expect(
      screen.queryByRole('button', { name: /AI Sync & Job Health/i })
    ).toBeNull();
    expect(healthCalls).toBe(0);
    expect(jobCalls).toBe(0);
  });
});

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
import { syncApiClientBaseUrl } from '../../../lib/api/client';
import { tokenStorage } from '../../../lib/auth/tokenStorage';
import { resetMockBrainState } from '../../../mocks/brainHandlers';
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
import {
  MOCK_PRODUCT_IDS,
  resetMockCatalog,
} from '../../../mocks/productHandlers';
import { PATHS } from '../../../routes/paths';
import { useAuthStore } from '../../../stores/authStore';
import { renderWithProviders } from '../../../test/renderWithProviders';
import { AiInsightsPage } from './AiInsightsPage';

const server = setupServer(...handlers);
const activeQueryClients: Array<{ clear: () => void }> = [];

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

function renderAiPage(initialEntry = '/ai') {
  const result = renderWithProviders(
    <AiInsightsPage productsPath={PATHS.PRODUCTS} />,
    { initialEntries: [initialEntry] }
  );
  activeQueryClients.push(result.queryClient);
  return result;
}

beforeAll(() => server.listen({ onUnhandledRequest: 'error' }));
afterAll(() => server.close());

beforeEach(() => {
  resetMockAuth();
  resetMockBranches();
  resetMockCatalog();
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

describe('AiInsightsPage', () => {
  it('renders 3-tab AI hub (Smart Alerts, Pending Approvals, Demand Forecasts), interactive Forecast Explorer, and Admin-only Job Health', async () => {
    const user = userEvent.setup();
    await loginAs(ADMIN_MOCK_USER.username);

    renderAiPage('/ai');

    expect(
      await screen.findByRole('heading', { name: 'AI Insights' })
    ).toBeDefined();
    expect(
      screen
        .getByRole('tab', { name: 'Smart Alerts' })
        .getAttribute('aria-selected')
    ).toBe('true');
    expect(
      screen.getByRole('tab', { name: 'Pending Approvals' })
    ).toBeDefined();
    expect(screen.getByRole('tab', { name: 'Demand Forecasts' })).toBeDefined();
    expect(
      screen.getByRole('button', { name: /AI Sync & Job Health/i })
    ).toBeDefined();

    // Switch to Pending Approvals tab and open ReorderProposalModal
    await user.click(screen.getByRole('tab', { name: 'Pending Approvals' }));
    expect(await screen.findByLabelText('Approval status')).toBeDefined();
    const reviewBtn = await screen.findByRole('button', {
      name: 'Review & Approve',
    });
    await user.click(reviewBtn);
    const dialog = await screen.findByRole('dialog');
    expect(
      within(dialog).getByText('Review Suggested Reorder Rule')
    ).toBeDefined();
    await user.click(within(dialog).getByRole('button', { name: 'Close' }));

    // Switch to Demand Forecasts explorer tab, search medicine, and inspect chart
    await user.click(screen.getByRole('tab', { name: 'Demand Forecasts' }));
    expect(
      await screen.findByLabelText('Forecast branch', {}, { timeout: 5000 })
    ).toBeDefined();
    const searchInput = await screen.findByLabelText('Find medicine');

    await user.type(searchInput, 'Panadol');
    const panadolOption = await screen.findByRole('option', {
      name: /Panadol Extra 500mg/i,
    });
    await user.click(panadolOption);

    await waitFor(() => {
      expect(
        screen.getByText(/Expected daily demand for Panadol/i)
      ).toBeDefined();
    });
    const detailsLink = screen.getByRole('link', {
      name: /Open medicine details/i,
    });
    expect(detailsLink.getAttribute('href')).toContain(
      `productId=${MOCK_PRODUCT_IDS.PANADOL_EXTRA}`
    );
    expect(detailsLink.getAttribute('href')).toContain(
      `branchId=${MOCK_BRANCH_IDS.DOWNTOWN}`
    );
  }, 15_000);

  it('hides Admin Job Health for Pharmacist and handles 404 forecast gracefully', async () => {
    await loginAs(PHARMACIST_MOCK_USER.username);

    server.use(
      http.get('*/brain/api/v1/brain/forecasts/:productId', () =>
        HttpResponse.json(
          {
            error: {
              code: 'NOT_FOUND',
              message: 'No forecast available yet.',
              details: [],
              trace_id: 'trace-ai-404',
            },
          },
          { status: 404 }
        )
      )
    );

    renderAiPage('/ai?tab=forecasts');

    expect(
      await screen.findByText(
        'No forecast available yet',
        {},
        { timeout: 5000 }
      )
    ).toBeDefined();
    expect(
      screen.queryByRole('button', { name: /AI Sync & Job Health/i })
    ).toBeNull();
  }, 15_000);
});

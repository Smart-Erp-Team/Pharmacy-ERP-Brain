// @vitest-environment jsdom
import { cleanup, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { setupServer } from 'msw/node';
import { Route, Routes } from 'react-router-dom';
import {
  afterAll,
  afterEach,
  beforeAll,
  beforeEach,
  describe,
  expect,
  it,
} from 'vitest';
import { posSessionStorage } from '../../../lib/api/posSessionStorage';
import { tokenStorage } from '../../../lib/auth/tokenStorage';
import { resetMockBranches } from '../../../mocks/branchHandlers';
import {
  handlers,
  resetMockAuth,
  resetMockCapabilities,
  resetMockSales,
  setMockCapabilities,
} from '../../../mocks/handlers';
import { ADMIN_MOCK_USER, MOCK_BRANCH_IDS } from '../../../mocks/salesSeed';
import { useAuthStore } from '../../../stores/authStore';
import { loginMockSalesUser } from '../../../test/loginMockSalesUser';
import { renderWithProviders } from '../../../test/renderWithProviders';
import { SalesHubPage } from './SalesHubPage';

const server = setupServer(...handlers);
const initialAuthState = useAuthStore.getState();

beforeAll(() => server.listen({ onUnhandledRequest: 'error' }));

beforeEach(() => {
  resetMockCapabilities();
  resetMockAuth();
  resetMockBranches();
  resetMockSales();
  posSessionStorage.clearAllPosSessionStorage();
  tokenStorage.clearTokens();
  useAuthStore.setState(initialAuthState, true);
});

afterEach(() => {
  server.resetHandlers();
  posSessionStorage.clearAllPosSessionStorage();
  tokenStorage.clearTokens();
  useAuthStore.setState(initialAuthState, true);
  cleanup();
});

afterAll(() => server.close());

async function renderHub(
  initialEntry = '/sales-invoices',
  runtime: 'Cloud' | 'BranchLocal' = 'Cloud'
) {
  setMockCapabilities({ stage: 2, runtime_mode: runtime });
  const user = await loginMockSalesUser(ADMIN_MOCK_USER.username);
  useAuthStore.setState({
    currentUser: user,
    organizationCode: 'MEDCARE',
    activeBranchId: runtime === 'BranchLocal' ? MOCK_BRANCH_IDS.DOWNTOWN : null,
    isAuthenticated: true,
    isInitializing: false,
    initError: null,
  });
  return renderWithProviders(
    <Routes>
      <Route
        path="/sales-invoices"
        element={
          <SalesHubPage
            defaultTab="completed"
            ordersPath="/sales-orders"
            invoicesPath="/sales-invoices"
            returnsPath="/sales-returns"
            buildOrderDetailPath={(id) => `/sales-orders/${id}`}
            buildInvoiceDetailPath={(id) => `/sales-invoices/${id}`}
            buildReturnDetailPath={(id) => `/sales-returns/${id}`}
          />
        }
      />
      <Route
        path="/sales-returns"
        element={
          <SalesHubPage
            defaultTab="returns"
            ordersPath="/sales-orders"
            invoicesPath="/sales-invoices"
            returnsPath="/sales-returns"
            buildOrderDetailPath={(id) => `/sales-orders/${id}`}
            buildInvoiceDetailPath={(id) => `/sales-invoices/${id}`}
            buildReturnDetailPath={(id) => `/sales-returns/${id}`}
          />
        }
      />
    </Routes>,
    { initialEntries: [initialEntry] }
  );
}

describe('SalesHubPage', () => {
  it('renders Completed Sales, switches to Held & Cancelled with server toggle, and switches to Returns & Refunds', async () => {
    const user = userEvent.setup();
    await renderHub('/sales-invoices', 'Cloud');

    expect(
      await screen.findByRole('heading', { name: 'Sales & Returns' })
    ).toBeDefined();
    expect(screen.getByText('Total Sales')).toBeDefined();
    expect(
      screen.getByText(
        'View-only in Central Office. Create sales and returns from a Branch Terminal.'
      )
    ).toBeDefined();

    await user.click(screen.getByRole('tab', { name: 'Held & Cancelled' }));
    expect(
      await screen.findByRole('heading', { name: 'Held & Cancelled Sales' })
    ).toBeDefined();
    expect(screen.getByRole('button', { name: 'Held' })).toBeDefined();
    const heldOrderLink = (
      await screen.findAllByRole('link', { name: /^POS-/ })
    )[0];
    expect(heldOrderLink?.getAttribute('href')).toMatch(/^\/sales-orders\//);
    expect(
      screen.getAllByRole('link', { name: 'View details' }).length
    ).toBeGreaterThanOrEqual(1);
    await user.click(screen.getByRole('button', { name: 'Cancelled' }));
    expect(
      screen
        .getByRole('button', { name: 'Cancelled' })
        .getAttribute('aria-pressed')
    ).toBe('true');

    await user.click(screen.getByRole('tab', { name: 'Returns & Refunds' }));
    expect(await screen.findByText('Returns history')).toBeDefined();
    expect(
      (await screen.findAllByRole('link', { name: 'View details' })).length
    ).toBeGreaterThanOrEqual(1);
  });

  it('opens directly on Returns & Refunds when navigated to /sales-returns', async () => {
    await renderHub('/sales-returns', 'Cloud');
    expect(await screen.findByText('Returns history')).toBeDefined();
  });
});

// @vitest-environment jsdom
import { cleanup, screen, waitFor } from '@testing-library/react';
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
import { posSessionStorage } from '../../../../lib/api/posSessionStorage';
import { tokenStorage } from '../../../../lib/auth/tokenStorage';
import { resetMockBranches } from '../../../../mocks/branchHandlers';
import {
  handlers,
  resetMockAuth,
  resetMockCapabilities,
  resetMockSales,
  setMockCapabilities,
} from '../../../../mocks/handlers';
import { resetMockCatalog } from '../../../../mocks/productHandlers';
import {
  CASHIER_MOCK_USER,
  MOCK_BRANCH_IDS,
} from '../../../../mocks/salesSeed';
import { useAuthStore } from '../../../../stores/authStore';
import { useCartStore } from '../../../../stores/cartStore';
import { loginMockSalesUser } from '../../../../test/loginMockSalesUser';
import { renderWithProviders } from '../../../../test/renderWithProviders';
import { QuickPosWorkspace } from './QuickPosWorkspace';

const server = setupServer(...handlers);
const initialAuthState = useAuthStore.getState();
const initialCartState = useCartStore.getState();

beforeAll(() => server.listen({ onUnhandledRequest: 'error' }));

beforeEach(() => {
  resetMockCapabilities();
  resetMockAuth();
  resetMockBranches();
  resetMockCatalog();
  resetMockSales();
  posSessionStorage.clearAllPosSessionStorage();
  tokenStorage.clearTokens();
  useAuthStore.setState(initialAuthState, true);
  useCartStore.setState(initialCartState, true);
});

afterEach(() => {
  server.resetHandlers();
  posSessionStorage.clearAllPosSessionStorage();
  tokenStorage.clearTokens();
  useAuthStore.setState(initialAuthState, true);
  useCartStore.setState(initialCartState, true);
  cleanup();
});

afterAll(() => server.close());

async function renderQuickPos() {
  setMockCapabilities({ stage: 2, runtime_mode: 'BranchLocal' });
  const user = await loginMockSalesUser(CASHIER_MOCK_USER.username);
  useAuthStore.setState({
    currentUser: user,
    organizationCode: 'MEDCARE',
    activeBranchId: MOCK_BRANCH_IDS.DOWNTOWN,
    isAuthenticated: true,
    isInitializing: false,
    initError: null,
  });
  return renderWithProviders(
    <Routes>
      <Route
        path="/sales-orders"
        element={
          <QuickPosWorkspace
            userId={user.user_id}
            organizationId={user.organization_id}
            branchId={MOCK_BRANCH_IDS.DOWNTOWN}
            isBranchActive
            buildInvoiceDetailPath={(id) => `/sales-invoices/${id}`}
          />
        }
      />
      <Route path="/sales-invoices/:id" element={<div>Invoice Detail</div>} />
    </Routes>,
    { initialEntries: ['/sales-orders'] }
  );
}

describe('QuickPosWorkspace', () => {
  it('adds a medicine directly to the cart and completes Pay & Print with pre-filled exact cash', async () => {
    const user = userEvent.setup();
    await renderQuickPos();

    const addButtons = await screen.findAllByRole('button', { name: 'Add' });
    await user.click(addButtons[0]);

    expect(
      await screen.findByRole('list', { name: 'Active sale items' })
    ).toBeDefined();
    const incBtn = screen.getByRole('button', {
      name: /Increase quantity for/i,
    });
    expect(incBtn.getAttribute('title')).toBe(
      incBtn.getAttribute('aria-label')
    );
    expect(incBtn.className).toContain('h-9');

    await user.click(screen.getByRole('button', { name: /Pay & Print/i }));
    const receivedInput = await screen.findByLabelText(/Amount Received/i);
    expect(receivedInput.getAttribute('inputmode')).toBe('decimal');
    expect(Number((receivedInput as HTMLInputElement).value)).toBeGreaterThan(
      0
    );

    await user.click(
      screen.getByRole('button', { name: /Complete Cash Checkout/i })
    );

    expect(await screen.findByTestId('checkout-receipt-view')).toBeDefined();
    const newSaleBtn = screen.getByRole('button', {
      name: /New Sale \(Enter\)/i,
    });
    const viewInvoiceLink = screen.getByRole('link', { name: /View Invoice/i });
    expect(newSaleBtn.className).toContain('bg-primary');
    expect(viewInvoiceLink.className).not.toContain('bg-primary');

    await user.click(newSaleBtn);
    await waitFor(() => {
      expect(screen.queryByTestId('checkout-receipt-view')).toBeNull();
    });
    expect(screen.getByText('Cart is empty')).toBeDefined();
  });

  it('holds the current sale and lists it in Held Sales drawer', async () => {
    const user = userEvent.setup();
    await renderQuickPos();

    const addButtons = await screen.findAllByRole('button', { name: 'Add' });
    await user.click(addButtons[0]);

    await user.click(screen.getByRole('button', { name: /Hold Sale/i }));
    await waitFor(() => {
      expect(screen.getByText('Cart is empty')).toBeDefined();
    });

    await user.click(screen.getByRole('button', { name: /Held Sales/i }));
    expect(
      await screen.findByRole('heading', { name: 'Held Sales' })
    ).toBeDefined();
  });
});

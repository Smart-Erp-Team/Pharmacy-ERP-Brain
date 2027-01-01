// @vitest-environment jsdom
import { cleanup, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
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
  vi,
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
import {
  ADMIN_MOCK_USER,
  createInitialSalesDataset,
  MOCK_BRANCH_IDS,
  MOCK_SALES_IDS,
} from '../../../mocks/salesSeed';
import { useAuthStore } from '../../../stores/authStore';
import { loginMockSalesUser } from '../../../test/loginMockSalesUser';
import { renderWithProviders } from '../../../test/renderWithProviders';
import type { PermissionScope } from '../../../types/api';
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
  vi.restoreAllMocks();
  server.resetHandlers();
  posSessionStorage.clearAllPosSessionStorage();
  tokenStorage.clearTokens();
  useAuthStore.setState(initialAuthState, true);
  cleanup();
});

afterAll(() => server.close());

async function renderHub(
  initialEntry = '/sales-invoices',
  runtime: 'Cloud' | 'BranchLocal' = 'Cloud',
  scopesOverride?: readonly PermissionScope[]
) {
  setMockCapabilities({ stage: 2, runtime_mode: runtime });
  const user = await loginMockSalesUser(ADMIN_MOCK_USER.username);
  useAuthStore.setState({
    currentUser: scopesOverride
      ? {
          ...user,
          scopes: [...scopesOverride],
        }
      : user,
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
  it('omits Actions column and keeps direct blue ID links across all 3 tabs on Cloud view-only', async () => {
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

    const invoiceLink = await screen.findByRole('link', {
      name: 'INV-MED-DT-0001',
    });
    expect(invoiceLink.getAttribute('href')).toBe(
      `/sales-invoices/${MOCK_SALES_IDS.INVOICE_DT_PARTIAL_RETURN}`
    );
    expect(screen.queryByRole('columnheader', { name: 'Actions' })).toBeNull();
    expect(screen.queryByRole('button', { name: 'Return' })).toBeNull();
    expect(screen.queryByRole('button', { name: /^View$/i })).toBeNull();

    await user.click(screen.getByRole('tab', { name: 'Held & Cancelled' }));
    expect(
      await screen.findByRole('heading', { name: 'Held & Cancelled Sales' })
    ).toBeDefined();
    expect(screen.getByRole('button', { name: 'Held' })).toBeDefined();
    const heldOrderLink = (
      await screen.findAllByRole('link', { name: /^POS-/ })
    )[0];
    expect(heldOrderLink?.getAttribute('href')).toMatch(/^\/sales-orders\//);
    expect(screen.queryByRole('columnheader', { name: 'Actions' })).toBeNull();
    expect(screen.queryByRole('link', { name: 'Resume' })).toBeNull();

    await user.click(screen.getByRole('button', { name: 'Cancelled' }));
    expect(
      screen
        .getByRole('button', { name: 'Cancelled' })
        .getAttribute('aria-pressed')
    ).toBe('true');
    expect(screen.queryByRole('columnheader', { name: 'Actions' })).toBeNull();

    await user.click(screen.getByRole('tab', { name: 'Returns & Refunds' }));
    expect(await screen.findByText('Returns history')).toBeDefined();
    const returnLink = await screen.findByRole('link', {
      name: 'RET-MED-DT-0001',
    });
    expect(returnLink.getAttribute('href')).toBe(
      `/sales-returns/${MOCK_SALES_IDS.RETURN_DT_RESTOCK}`
    );
    expect(screen.queryByRole('columnheader', { name: 'Actions' })).toBeNull();
    expect(screen.queryByRole('link', { name: 'View details' })).toBeNull();
  });

  it('renders direct Return buttons (active vs disabled for refunded) and Resume links on BranchLocal', async () => {
    const user = userEvent.setup();
    const baseDataset = createInitialSalesDataset();
    const refundedDtInvoice = baseDataset.invoices.find(
      (item) => item.invoice_id === MOCK_SALES_IDS.INVOICE_DT_PAID
    );
    if (!refundedDtInvoice) throw new Error('Missing paid DT fixture');

    server.use(
      http.get('*/api/v1/sales-invoices', () => {
        const paid = baseDataset.invoices.find(
          (item) => item.invoice_id === MOCK_SALES_IDS.INVOICE_DT_PARTIAL_RETURN
        );
        if (!paid) throw new Error('Missing partial return fixture');
        return HttpResponse.json({
          items: [
            paid,
            {
              ...refundedDtInvoice,
              invoice_id: '99999999-aaaa-4111-8111-000000000099',
              invoice_no: 'INV-MED-DT-REFUNDED',
              payment_status: 'REFUNDED',
              refunded_amount: refundedDtInvoice.paid_amount,
            },
          ],
          page: 1,
          page_size: 25,
          total_count: 2,
          next_cursor: null,
        });
      })
    );

    await renderHub('/sales-invoices', 'BranchLocal');

    expect(
      await screen.findByRole('columnheader', { name: 'Actions' })
    ).toBeDefined();

    const activeRow = (await screen.findByText('INV-MED-DT-0001')).closest(
      'tr'
    );
    const refundedRow = (
      await screen.findByText('INV-MED-DT-REFUNDED')
    ).closest('tr');
    if (!activeRow || !refundedRow) {
      throw new Error('Expected both invoice rows');
    }

    const activeReturnBtn = within(activeRow).getByRole('button', {
      name: 'Return',
    });
    expect(activeReturnBtn.hasAttribute('disabled')).toBe(false);

    const disabledReturnBtn = within(refundedRow).getByRole('button', {
      name: 'Return',
    });
    expect(disabledReturnBtn.hasAttribute('disabled')).toBe(true);
    expect(disabledReturnBtn.parentElement?.getAttribute('title')).toBe(
      'Already fully refunded'
    );

    // Held & Cancelled on BranchLocal shows Resume only on Held sub-view
    await user.click(screen.getByRole('tab', { name: 'Held & Cancelled' }));
    expect(
      await screen.findByRole('columnheader', { name: 'Actions' })
    ).toBeDefined();
    const resumeLink = (
      await screen.findAllByRole('link', { name: 'Resume' })
    )[0];
    expect(resumeLink?.getAttribute('href')).toMatch(
      /^\/sales-orders\?resume=/
    );
    expect(resumeLink?.className).not.toContain('bg-primary');
    expect(
      screen.getByRole('button', { name: 'Held' }).className
    ).not.toContain('bg-primary');

    await user.click(screen.getByRole('button', { name: 'Cancelled' }));
    expect(screen.queryByRole('columnheader', { name: 'Actions' })).toBeNull();
    expect(screen.queryByRole('link', { name: 'Resume' })).toBeNull();

    // Direct Return click opens the Returns & Refunds creation flow in 1 click
    await user.click(screen.getByRole('tab', { name: 'Completed Sales' }));
    const rowAgain = (await screen.findByText('INV-MED-DT-0001')).closest('tr');
    if (!rowAgain) throw new Error('Expected INV-MED-DT-0001 row');
    await user.click(within(rowAgain).getByRole('button', { name: 'Return' }));
    expect(await screen.findByLabelText(/Return reason/i)).toBeDefined();
  });

  it('omits Actions column on Completed Sales when user lacks return:write on BranchLocal', async () => {
    await renderHub('/sales-invoices', 'BranchLocal', [
      'inventory:read',
      'sales:read',
      'sales:write',
    ]);

    expect(await screen.findByText('INV-MED-DT-0001')).toBeDefined();
    expect(screen.queryByRole('columnheader', { name: 'Actions' })).toBeNull();
    expect(screen.queryByRole('button', { name: 'Return' })).toBeNull();
  });

  it('opens directly on Returns & Refunds when navigated to /sales-returns', async () => {
    await renderHub('/sales-returns', 'Cloud');
    expect(await screen.findByText('Returns history')).toBeDefined();
  });
});

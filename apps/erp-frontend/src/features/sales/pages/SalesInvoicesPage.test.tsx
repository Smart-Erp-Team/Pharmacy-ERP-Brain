// @vitest-environment jsdom
import { getTodayLocalIsoDate } from '../../../lib/dateUtils';
import type { ReactElement } from 'react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import {
  act,
  cleanup,
  render,
  screen,
  waitFor,
  within,
} from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { setupServer } from 'msw/node';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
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
import { tokenStorage } from '../../../lib/auth/tokenStorage';
import {
  handlers,
  resetMockAuth,
  resetMockCapabilities,
  resetMockSales,
  setMockCapabilities,
} from '../../../mocks/handlers';
import {
  createInitialSalesDataset,
  MOCK_BRANCH_IDS,
  MOCK_SALES_IDS,
} from '../../../mocks/salesSeed';
import { useAuthStore } from '../../../stores/authStore';
import type {
  NormalizedSalesInvoiceSummary,
  PagedResult,
} from '../../../types/api';
import { authService } from '../../auth/api/authService';
import { SalesInvoiceDetailPage } from './SalesInvoiceDetailPage';
import { SalesInvoicesPage } from './SalesInvoicesPage';

const server = setupServer(...handlers);

let activeQueryClient: QueryClient | null = null;

function createTestQueryClient(): QueryClient {
  const client = new QueryClient({
    defaultOptions: {
      queries: { retry: false, gcTime: Infinity },
      mutations: { retry: false },
    },
  });
  activeQueryClient = client;
  return client;
}

function renderInvoicesRoute(
  ui: ReactElement,
  initialEntry = '/sales-invoices'
) {
  const queryClient = createTestQueryClient();
  return render(
    <QueryClientProvider client={queryClient}>
      <MemoryRouter initialEntries={[initialEntry]}>
        <Routes>
          <Route path="/sales-invoices" element={ui} />
          <Route
            path="/sales-invoices/:id"
            element={
              <SalesInvoiceDetailPage
                invoicesPath="/sales-invoices"
                returnsPath="/sales-returns"
                buildOrderDetailPath={(id) => `/sales-orders/${id}`}
              />
            }
          />
        </Routes>
      </MemoryRouter>
    </QueryClientProvider>
  );
}

function formatUtcDaysAgo(daysAgo: number): string {
  const date = new Date();
  date.setUTCDate(date.getUTCDate() - daysAgo);
  return date.toISOString().slice(0, 10);
}

async function signInAs(username: string): Promise<void> {
  const loginRes = await authService.login({
    organization_code: 'MEDCARE',
    username,
    password: 'password123',
  });
  useAuthStore.setState({
    currentUser: loginRes.user,
    organizationCode: 'MEDCARE',
    activeBranchId:
      loginRes.user.branch_scope === 'ALL'
        ? null
        : (loginRes.user.branch_ids[0] ?? null),
    isAuthenticated: true,
    isInitializing: false,
    initError: null,
  });
}

beforeAll(() => server.listen({ onUnhandledRequest: 'error' }));

beforeEach(() => {
  resetMockCapabilities();
  resetMockAuth();
  resetMockSales();
  tokenStorage.clearTokens();
  useAuthStore.setState({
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
  tokenStorage.clearTokens();
  if (activeQueryClient) {
    activeQueryClient.clear();
    activeQueryClient = null;
  }
  cleanup();
  vi.restoreAllMocks();
});

afterAll(() => server.close());

describe('SalesInvoicesPage & SalesInvoiceDetailPage', () => {
  it('never falls back to all invoices when ASSIGNED loses its last branch', async () => {
    setMockCapabilities({ stage: 3, runtime_mode: 'Cloud' });
    await signInAs('admin@medcare.test');
    const current = useAuthStore.getState().currentUser;
    if (!current) throw new Error('Missing user');
    renderInvoicesRoute(
      <SalesInvoicesPage
        invoicesPath="/sales-invoices"
        buildInvoiceDetailPath={(id) => '/sales-invoices/' + id}
        returnsPath="/sales-returns"
      />
    );
    await screen.findByText('INV-MED-DT-0002');
    act(() =>
      useAuthStore.getState().syncCurrentUser({
        ...current,
        branch_scope: 'ASSIGNED',
        branch_ids: [],
      })
    );
    expect(screen.queryByText('INV-MED-DT-0002')).toBeNull();
    expect(screen.getByText('Access denied')).toBeTruthy();
  });
  it('scopes the Cloud history selector to assigned branches without changing the terminal', async () => {
    const user = userEvent.setup();
    setMockCapabilities({ stage: 3, runtime_mode: 'Cloud' });
    await signInAs('admin@medcare.test');
    const current = useAuthStore.getState().currentUser;
    if (!current) throw new Error('Missing test user');
    useAuthStore.setState({
      currentUser: {
        ...current,
        branch_scope: 'ASSIGNED',
        branch_ids: [MOCK_BRANCH_IDS.DOWNTOWN, MOCK_BRANCH_IDS.ALEXANDRIA],
        scopes: current.scopes.filter((scope) => scope !== 'sync:retry'),
      },
      activeBranchId: MOCK_BRANCH_IDS.DOWNTOWN,
    });
    renderInvoicesRoute(
      <SalesInvoicesPage
        invoicesPath="/sales-invoices"
        buildInvoiceDetailPath={(id) => '/sales-invoices/' + id}
        returnsPath="/sales-returns"
      />
    );
    expect(await screen.findByText('INV-MED-DT-0002')).toBeDefined();
    const select = screen.getByLabelText('Branch');
    await waitFor(() => expect(select).toHaveProperty('length', 2));
    expect(select).toHaveProperty('value', MOCK_BRANCH_IDS.DOWNTOWN);
    expect(screen.queryByText('INV-MED-ALX-0001')).toBeNull();
    await user.selectOptions(select, MOCK_BRANCH_IDS.ALEXANDRIA);
    expect(await screen.findByText('INV-MED-ALX-0001')).toBeDefined();
    expect(screen.queryByText('INV-MED-DT-0002')).toBeNull();
    expect(useAuthStore.getState().activeBranchId).toBe(
      MOCK_BRANCH_IDS.DOWNTOWN
    );
  });
  it('resets custom date mode and restores the initial history branch', async () => {
    const user = userEvent.setup();
    setMockCapabilities({ stage: 2, runtime_mode: 'Cloud' });
    await signInAs('admin@medcare.test');
    useAuthStore.setState({ activeBranchId: MOCK_BRANCH_IDS.DOWNTOWN });
    renderInvoicesRoute(
      <SalesInvoicesPage
        invoicesPath="/sales-invoices"
        buildInvoiceDetailPath={(id) => '/sales-invoices/' + id}
        returnsPath="/sales-returns"
      />
    );
    await screen.findByText('INV-MED-DT-0002');
    expect(screen.queryByRole('button', { name: 'Clear filters' })).toBeNull();
    await user.click(screen.getByRole('button', { name: 'Custom Date Range' }));
    await user.click(screen.getByRole('button', { name: 'Clear filters' }));
    expect(
      screen
        .getByRole('button', { name: 'All Time' })
        .getAttribute('aria-pressed')
    ).toBe('true');
    const select = screen.getByLabelText('Branch');
    await user.selectOptions(select, '');
    await screen.findByText('INV-MED-ALX-0001');
    await user.click(screen.getByRole('button', { name: 'Clear filters' }));
    expect(select).toHaveProperty('value', MOCK_BRANCH_IDS.DOWNTOWN);
    await waitFor(() =>
      expect(screen.queryByText('INV-MED-ALX-0001')).toBeNull()
    );
  });
  it('supports list filters (invoice_no, branch_id, payment_status, date range), clear filters, and empty/error retry states on Cloud', async () => {
    const user = userEvent.setup();
    setMockCapabilities({ stage: 2, runtime_mode: 'Cloud' });
    await signInAs('admin@medcare.test');

    renderInvoicesRoute(
      <SalesInvoicesPage
        invoicesPath="/sales-invoices"
        buildInvoiceDetailPath={(id) => `/sales-invoices/${id}`}
        returnsPath="/sales-returns"
      />
    );

    expect(await screen.findByText('INV-MED-DT-0001')).toBeTruthy();
    expect(screen.getByText('INV-MED-ALX-0001')).toBeTruthy();
    expect(
      screen.getByRole('link', { name: 'INV-MED-DT-0001' }).getAttribute('href')
    ).toBe(`/sales-invoices/${MOCK_SALES_IDS.INVOICE_DT_PARTIAL_RETURN}`);
    const actionBtn = screen.getByRole('button', {
      name: 'Actions for invoice INV-MED-DT-0001',
    });
    expect(actionBtn.textContent?.trim()).toBe('View');
    await user.click(actionBtn);
    expect(
      screen
        .getByRole('menuitem', { name: 'View Full Details' })
        .getAttribute('href')
    ).toBe(`/sales-invoices/${MOCK_SALES_IDS.INVOICE_DT_PARTIAL_RETURN}`);
    await user.keyboard('{Escape}');

    const invoiceInput = screen.getByLabelText(/invoice number/i);
    await user.type(invoiceInput, 'INV-MED-DT-0001');

    await waitFor(() => {
      expect(screen.queryByText('INV-MED-ALX-0001')).toBeNull();
      expect(screen.getByText('INV-MED-DT-0001')).toBeTruthy();
    });

    await user.click(screen.getByRole('button', { name: /clear filters/i }));
    await waitFor(() => {
      expect(screen.getByText('INV-MED-ALX-0001')).toBeTruthy();
    });

    const branchSelect = screen.getByLabelText(/^branch$/i);
    await user.selectOptions(branchSelect, MOCK_BRANCH_IDS.ALEXANDRIA);
    await waitFor(() => {
      expect(screen.queryByText('INV-MED-DT-0001')).toBeNull();
    });
    expect(screen.getByText('INV-MED-ALX-0001')).toBeTruthy();
    expect(screen.getByText('INV-MED-ALX-0002')).toBeTruthy();

    const statusSelect = screen.getByLabelText(/payment status/i);
    await user.selectOptions(statusSelect, 'REFUNDED');
    await waitFor(() => {
      expect(screen.queryByText('INV-MED-ALX-0001')).toBeNull();
    });
    expect(screen.getByText('INV-MED-ALX-0002')).toBeTruthy();

    await user.click(screen.getByRole('button', { name: /clear filters/i }));
    await waitFor(() => {
      expect(screen.getByText('INV-MED-DT-0003')).toBeTruthy();
    });

    const fromDateInput = screen.getByLabelText(/from date/i);
    const toDateInput = screen.getByLabelText(/to date/i);
    expect(fromDateInput).toHaveProperty('max', getTodayLocalIsoDate());
    expect(toDateInput).toHaveProperty('max', getTodayLocalIsoDate());
    await user.type(fromDateInput, formatUtcDaysAgo(10));
    expect(toDateInput).toHaveProperty('min', formatUtcDaysAgo(10));
    await user.type(toDateInput, formatUtcDaysAgo(11));
    expect(toDateInput).toHaveProperty('value', '');
    await user.type(toDateInput, formatUtcDaysAgo(2));
    expect(fromDateInput).toHaveProperty('max', formatUtcDaysAgo(2));
    await user.clear(toDateInput);
    await user.type(toDateInput, formatUtcDaysAgo(0));

    await waitFor(() => {
      expect(screen.queryByText('INV-MED-DT-0003')).toBeNull();
    });
    expect(screen.getByText('INV-MED-DT-0001')).toBeTruthy();

    await user.type(invoiceInput, 'NON-EXISTENT-999');
    expect(await screen.findByText(/no matching sales invoices/i)).toBeTruthy();

    const clearButtons = screen.getAllByRole('button', {
      name: /clear filters/i,
    });
    expect(clearButtons.length).toBeGreaterThanOrEqual(2);
    await user.click(clearButtons[1]);
    expect(await screen.findByText('INV-MED-DT-0003')).toBeTruthy();

    server.use(
      http.get(
        '*/api/v1/sales-invoices',
        () =>
          HttpResponse.json(
            {
              error: {
                code: 'INTERNAL_SERVER_ERROR',
                message: 'Temporary invoice register outage.',
                details: [],
                trace_id: 'trace-inv-500',
              },
            },
            { status: 500 }
          ),
        { once: true }
      )
    );

    await user.selectOptions(statusSelect, 'PAID');
    expect(
      await screen.findByText(/temporary invoice register outage/i)
    ).toBeTruthy();

    await user.click(screen.getByRole('button', { name: /retry/i }));
    expect(await screen.findByText('INV-MED-DT-0002')).toBeTruthy();
  });

  it('navigates to page 2 with ERP 1-based pagination and resets to page 1 when filters change', async () => {
    const user = userEvent.setup();
    setMockCapabilities({ stage: 2, runtime_mode: 'Cloud' });
    await signInAs('admin@medcare.test');

    const requestedPages: number[] = [];
    server.use(
      http.get('*/api/v1/sales-invoices', ({ request }) => {
        const url = new URL(request.url);
        const page = Number(url.searchParams.get('page') ?? '1');
        requestedPages.push(page);

        const items: NormalizedSalesInvoiceSummary[] =
          page === 2
            ? [
                {
                  invoice_id: '99999999-aaaa-4111-8111-000000000026',
                  branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
                  sales_order_id: MOCK_SALES_IDS.ORDER_DT_COMPLETED_PAID,
                  invoice_no: 'INV-PAGE2-0026',
                  status: 'ISSUED',
                  currency_code: 'EGP',
                  subtotal: 120,
                  discount_total: 0,
                  tax_total: 0,
                  grand_total: 120,
                  paid_amount: 120,
                  refunded_amount: 0,
                  payment_status: 'PAID',
                  issued_at: '2026-11-30T10:00:00Z',
                },
              ]
            : [
                {
                  invoice_id: '99999999-aaaa-4111-8111-000000000001',
                  branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
                  sales_order_id: MOCK_SALES_IDS.ORDER_DT_COMPLETED_PAID,
                  invoice_no: 'INV-PAGE1-0001',
                  status: 'ISSUED',
                  currency_code: 'EGP',
                  subtotal: 200,
                  discount_total: 0,
                  tax_total: 0,
                  grand_total: 200,
                  paid_amount: 200,
                  refunded_amount: 0,
                  payment_status: 'PAID',
                  issued_at: '2026-12-01T10:00:00Z',
                },
              ];

        const payload: PagedResult<NormalizedSalesInvoiceSummary> = {
          items,
          page,
          page_size: 25,
          total_count: 26,
          next_cursor: page === 1 ? '2' : null,
        };

        return HttpResponse.json(payload, { status: 200 });
      })
    );

    renderInvoicesRoute(
      <SalesInvoicesPage
        invoicesPath="/sales-invoices"
        buildInvoiceDetailPath={(id) => `/sales-invoices/${id}`}
        returnsPath="/sales-returns"
      />
    );

    expect(await screen.findByText('INV-PAGE1-0001')).toBeTruthy();
    expect(screen.getByText('Page 1')).toBeTruthy();

    await user.click(screen.getByRole('button', { name: /next page/i }));

    expect(await screen.findByText('INV-PAGE2-0026')).toBeTruthy();
    expect(screen.getByText('Page 2')).toBeTruthy();
    expect(requestedPages).toContain(2);

    await user.selectOptions(screen.getByLabelText(/payment status/i), 'PAID');
    expect(await screen.findByText('INV-PAGE1-0001')).toBeTruthy();
    expect(screen.getByText('Page 1')).toBeTruthy();
  });

  it('displays historical snapshot values without fetching catalog and renders payments & refunds breakdown', async () => {
    const user = userEvent.setup();
    setMockCapabilities({ stage: 2, runtime_mode: 'Cloud' });
    await signInAs('admin@medcare.test');

    let catalogProductsFetched = false;
    server.use(
      http.get('*/api/v1/products*', () => {
        catalogProductsFetched = true;
        return HttpResponse.json({
          items: [],
          page: 1,
          page_size: 25,
          total_count: 0,
          next_cursor: null,
        });
      })
    );

    renderInvoicesRoute(
      <SalesInvoicesPage
        invoicesPath="/sales-invoices"
        buildInvoiceDetailPath={(id) => `/sales-invoices/${id}`}
        returnsPath="/sales-returns"
      />,
      `/sales-invoices/${MOCK_SALES_IDS.INVOICE_DT_PARTIAL_RETURN}`
    );

    expect(
      await screen.findByRole('heading', { name: 'INV-MED-DT-0001' })
    ).toBeTruthy();

    expect(
      screen.getAllByText('Augmentin 1g Film-Coated Tablets').length
    ).toBeGreaterThanOrEqual(1);
    expect(screen.getByText('MED-AUG-1000')).toBeTruthy();
    expect(screen.getByText('2 BOX')).toBeTruthy();
    expect(
      screen.getAllByText('Panadol Extra 500mg').length
    ).toBeGreaterThanOrEqual(1);
    const print = vi.spyOn(window, 'print').mockImplementation(() => {});
    await user.click(screen.getByRole('button', { name: 'Print Invoice' }));
    expect(print).toHaveBeenCalledTimes(1);
    const thermal = screen.getByTestId('thermal-receipt');
    expect(within(thermal).getByText('SALES INVOICE')).toBeTruthy();
    expect(within(thermal).getByText('GRAND TOTAL')).toBeTruthy();
    expect(within(thermal).getByText('Thank you for your visit')).toBeTruthy();
    await user.click(
      screen.getByRole('button', { name: 'Copy invoice number' })
    );
    expect(await navigator.clipboard.readText()).toBe('INV-MED-DT-0001');
    expect(screen.queryByText(MOCK_SALES_IDS.RETURN_DT_RESTOCK)).toBeNull();
    expect(screen.getAllByText('EGP 57.75').length).toBeGreaterThanOrEqual(1);

    expect(screen.getByText('EGP 195.75')).toBeTruthy();
    expect(screen.getByText('Full cash POS checkout')).toBeTruthy();
    expect(screen.getByText('EGP 400.00')).toBeTruthy();
    expect(screen.getAllByText('EGP 66.25').length).toBeGreaterThanOrEqual(1);
    expect(screen.getAllByText('Youssef Adel').length).toBeGreaterThanOrEqual(
      2
    );
    expect(
      (
        await screen.findByRole('link', {
          name: 'RET-MED-DT-0001',
        })
      ).getAttribute('href')
    ).toBe(`/sales-returns/${MOCK_SALES_IDS.RETURN_DT_RESTOCK}`);
    expect(
      screen
        .getByRole('link', { name: /view source order/i })
        .getAttribute('href')
    ).toBe(`/sales-orders/${MOCK_SALES_IDS.ORDER_DT_COMPLETED_PARTIAL}`);
    expect(screen.queryByRole('link', { name: /create return/i })).toBeNull();

    await user.click(screen.getByRole('link', { name: /back to invoices/i }));
    expect(
      await screen.findByRole('heading', { name: 'Sales Invoices' })
    ).toBeTruthy();

    cleanup();

    renderInvoicesRoute(
      <SalesInvoicesPage
        invoicesPath="/sales-invoices"
        buildInvoiceDetailPath={(id) => `/sales-invoices/${id}`}
        returnsPath="/sales-returns"
      />,
      `/sales-invoices/${MOCK_SALES_IDS.INVOICE_DT_EXPIRED_WINDOW}`
    );

    expect(
      await screen.findByRole('heading', { name: 'INV-MED-DT-0003' })
    ).toBeTruthy();
    expect(
      screen.getAllByText('Discontinued Cough Syrup').length
    ).toBeGreaterThanOrEqual(1);
    expect(screen.getByText('MED-OLD-01')).toBeTruthy();
    expect(screen.getByText('1 BOTTLE')).toBeTruthy();
    expect(screen.getAllByText('EGP 45.00').length).toBeGreaterThanOrEqual(2);
    expect(screen.getByText(/no refunds recorded/i)).toBeTruthy();
    expect(catalogProductsFetched).toBe(false);
  });

  it('hides cached invoice details and return actions if the authorized branch changes', async () => {
    setMockCapabilities({ stage: 3, runtime_mode: 'BranchLocal' });
    await signInAs('pharmacist');
    renderInvoicesRoute(
      <div />,
      '/sales-invoices/' + MOCK_SALES_IDS.INVOICE_DT_PAID
    );
    await screen.findByRole('link', { name: 'Create Return' });
    const current = useAuthStore.getState().currentUser;
    if (!current) throw new Error('Missing user');
    act(() =>
      useAuthStore.setState({
        currentUser: { ...current, branch_ids: [MOCK_BRANCH_IDS.ALEXANDRIA] },
        activeBranchId: MOCK_BRANCH_IDS.ALEXANDRIA,
      })
    );
    expect(screen.queryByRole('link', { name: 'Create Return' })).toBeNull();
    expect(screen.queryByText(/INV-MED-DT-0002/)).toBeNull();
    expect(screen.getByText('Access denied')).toBeTruthy();
  });
  it('resolves a historical invoice from an inactive branch without making that branch selectable for sales', async () => {
    setMockCapabilities({ stage: 3, runtime_mode: 'Cloud' });
    await signInAs('admin@medcare.test');
    const invoice = createInitialSalesDataset().invoices.find(
      (x) => x.invoice_id === MOCK_SALES_IDS.INVOICE_DT_PAID
    );
    if (!invoice) throw new Error('Missing invoice');
    const calls: string[] = [];
    server.use(
      http.get('*/api/v1/sales-invoices/:id', () =>
        HttpResponse.json({ ...invoice, branch_id: MOCK_BRANCH_IDS.GIZA })
      ),
      http.get('*/api/v1/branches', ({ request }) => {
        calls.push(
          new URL(request.url).searchParams.get('include_inactive') ?? 'false'
        );
      })
    );
    renderInvoicesRoute(<div />, '/sales-invoices/' + invoice.invoice_id);
    expect(
      (await screen.findAllByText(/MED-GZ — MedCare - Giza Storage/)).length
    ).toBeGreaterThan(0);
    expect(calls).toEqual(['false', 'true']);
  });
  it('loads a cold Stage 3 ASSIGNED invoice link without a shell, labels its branch once and leaves historical eligibility to the server', async () => {
    setMockCapabilities({ stage: 3, runtime_mode: 'BranchLocal' });
    await signInAs('pharmacist');
    const requests: string[] = [];
    server.use(
      http.get('*/api/v1/branches', ({ request }) => {
        requests.push(request.url);
      })
    );
    renderInvoicesRoute(
      <div />,
      '/sales-invoices/' + MOCK_SALES_IDS.INVOICE_DT_EXPIRED_WINDOW
    );
    expect(
      await screen.findByText('Outside 14-day return window')
    ).toBeTruthy();
    expect(
      (await screen.findAllByText(/MED-DT — MedCare - Downtown Flagship/))
        .length
    ).toBeGreaterThan(0);
    expect(requests).toHaveLength(1);
    expect(screen.queryByRole('link', { name: 'Create Return' })).toBeNull();
  });
  it('shows Create Return link on BranchLocal with return:write and hides it on Cloud or without return:write', async () => {
    setMockCapabilities({ stage: 2, runtime_mode: 'BranchLocal' });
    await signInAs('pharmacist');

    renderInvoicesRoute(
      <SalesInvoicesPage
        invoicesPath="/sales-invoices"
        buildInvoiceDetailPath={(id) => `/sales-invoices/${id}`}
        returnsPath="/sales-returns"
      />,
      `/sales-invoices/${MOCK_SALES_IDS.INVOICE_DT_PAID}`
    );

    expect(
      await screen.findByRole('heading', { name: 'INV-MED-DT-0002' })
    ).toBeTruthy();
    const createReturnLink = screen.getByRole('link', {
      name: /create return/i,
    });
    expect(createReturnLink.getAttribute('href')).toBe(
      `/sales-returns?invoiceId=${encodeURIComponent(MOCK_SALES_IDS.INVOICE_DT_PAID)}`
    );

    cleanup();

    // Missing return:write on BranchLocal hides Create Return
    useAuthStore.setState((prev) => ({
      ...prev,
      currentUser: prev.currentUser
        ? {
            ...prev.currentUser,
            scopes: ['inventory:read', 'sales:read'],
          }
        : null,
    }));

    renderInvoicesRoute(
      <SalesInvoicesPage
        invoicesPath="/sales-invoices"
        buildInvoiceDetailPath={(id) => `/sales-invoices/${id}`}
        returnsPath="/sales-returns"
      />,
      `/sales-invoices/${MOCK_SALES_IDS.INVOICE_DT_PAID}`
    );

    expect(
      await screen.findByRole('heading', { name: 'INV-MED-DT-0002' })
    ).toBeTruthy();
    expect(screen.queryByRole('link', { name: /create return/i })).toBeNull();

    cleanup();

    // Cloud runtime hides Create Return even when return:write is present
    setMockCapabilities({ stage: 2, runtime_mode: 'Cloud' });
    await signInAs('pharmacist');

    renderInvoicesRoute(
      <SalesInvoicesPage
        invoicesPath="/sales-invoices"
        buildInvoiceDetailPath={(id) => `/sales-invoices/${id}`}
        returnsPath="/sales-returns"
      />,
      `/sales-invoices/${MOCK_SALES_IDS.INVOICE_DT_PAID}`
    );

    expect(
      await screen.findByRole('heading', { name: 'INV-MED-DT-0002' })
    ).toBeTruthy();
    expect(screen.queryByRole('link', { name: /create return/i })).toBeNull();
  });

  it('renders 403 FORBIDDEN_BRANCH and 404 NOT_FOUND error views cleanly', async () => {
    setMockCapabilities({ stage: 2, runtime_mode: 'Cloud' });
    await signInAs('cashier');

    renderInvoicesRoute(
      <SalesInvoicesPage
        invoicesPath="/sales-invoices"
        buildInvoiceDetailPath={(id) => `/sales-invoices/${id}`}
        returnsPath="/sales-returns"
      />,
      `/sales-invoices/${MOCK_SALES_IDS.INVOICE_ALX_PAID}`
    );

    expect(await screen.findByTestId('invoice-forbidden-error')).toBeTruthy();
    expect(
      screen.getByText(
        /Access restricted — you do not have permission for this branch\./i
      )
    ).toBeTruthy();
    expect(
      screen
        .getByRole('link', { name: /back to invoices/i })
        .getAttribute('href')
    ).toBe('/sales-invoices');

    cleanup();

    renderInvoicesRoute(
      <SalesInvoicesPage
        invoicesPath="/sales-invoices"
        buildInvoiceDetailPath={(id) => `/sales-invoices/${id}`}
        returnsPath="/sales-returns"
      />,
      '/sales-invoices/22222222-aaaa-4111-8111-999999999999'
    );

    expect(await screen.findByTestId('invoice-not-found-error')).toBeTruthy();
    expect(screen.getByText(/Invoice not found/i)).toBeTruthy();
    expect(
      screen
        .getByRole('link', { name: /back to invoices/i })
        .getAttribute('href')
    ).toBe('/sales-invoices');
  });

  it('debounces invoice number typing, avoids premature page-1 reset from page 2, and resets immediately on clear / Clear filters', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true });
    try {
      const user = userEvent.setup({ delay: null });
      setMockCapabilities({ stage: 2, runtime_mode: 'Cloud' });
      await signInAs('admin@medcare.test');

      const recordedRequests: Array<{
        page: string | null;
        invoiceNo: string | null;
      }> = [];
      server.use(
        http.get('*/api/v1/sales-invoices', ({ request }) => {
          const url = new URL(request.url);
          const pageParam = url.searchParams.get('page');
          const invoiceNoParam = url.searchParams.get('invoice_no');
          recordedRequests.push({ page: pageParam, invoiceNo: invoiceNoParam });

          if (pageParam === '2' && !invoiceNoParam) {
            const page2Payload: PagedResult<NormalizedSalesInvoiceSummary> = {
              items: [
                {
                  invoice_id: '99999999-aaaa-4111-8111-000000000026',
                  branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
                  sales_order_id: MOCK_SALES_IDS.ORDER_DT_COMPLETED_PAID,
                  invoice_no: 'INV-PAGE2-0026',
                  status: 'ISSUED',
                  currency_code: 'EGP',
                  subtotal: 120,
                  discount_total: 0,
                  tax_total: 0,
                  grand_total: 120,
                  paid_amount: 120,
                  refunded_amount: 0,
                  payment_status: 'PAID',
                  issued_at: '2026-11-30T10:00:00Z',
                },
              ],
              page: 2,
              page_size: 25,
              total_count: 26,
              next_cursor: null,
            };
            return HttpResponse.json(page2Payload, { status: 200 });
          }

          if (!invoiceNoParam) {
            const page1Payload: PagedResult<NormalizedSalesInvoiceSummary> = {
              items: [
                {
                  invoice_id: '99999999-aaaa-4111-8111-000000000001',
                  branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
                  sales_order_id: MOCK_SALES_IDS.ORDER_DT_COMPLETED_PAID,
                  invoice_no: 'INV-MED-DT-0001',
                  status: 'ISSUED',
                  currency_code: 'EGP',
                  subtotal: 200,
                  discount_total: 0,
                  tax_total: 0,
                  grand_total: 200,
                  paid_amount: 200,
                  refunded_amount: 0,
                  payment_status: 'PAID',
                  issued_at: '2026-12-01T10:00:00Z',
                },
              ],
              page: 1,
              page_size: 25,
              total_count: 26,
              next_cursor: '2',
            };
            return HttpResponse.json(page1Payload, { status: 200 });
          }

          return undefined;
        })
      );

      renderInvoicesRoute(
        <SalesInvoicesPage
          invoicesPath="/sales-invoices"
          buildInvoiceDetailPath={(id) => `/sales-invoices/${id}`}
          returnsPath="/sales-returns"
        />
      );

      expect(await screen.findByText('INV-MED-DT-0001')).toBeTruthy();

      // Navigate to page 2 first
      await user.click(screen.getByRole('button', { name: /next page/i }));
      expect(await screen.findByText('INV-PAGE2-0026')).toBeTruthy();
      expect(screen.getByText('Page 2')).toBeTruthy();

      const invoiceInput = screen.getByLabelText(/invoice number/i);
      recordedRequests.length = 0;

      // Rapidly type invoice number prefix from page 2 -> zero premature page=1 or per-keystroke requests
      await user.type(invoiceInput, 'INV-MED-DT-0001');
      expect(recordedRequests).toEqual([]);

      await act(async () => {
        await vi.advanceTimersByTimeAsync(350);
      });
      await waitFor(() => {
        expect(recordedRequests).toEqual([
          { page: '1', invoiceNo: 'INV-MED-DT-0001' },
        ]);
        expect(screen.getByText('INV-MED-DT-0001')).toBeTruthy();
        expect(screen.getByText('Page 1')).toBeTruthy();
      });

      // Clearing input resets immediately without waiting for debounce
      recordedRequests.length = 0;
      await user.clear(invoiceInput);
      await waitFor(() => {
        expect(recordedRequests).toEqual([{ page: '1', invoiceNo: null }]);
      });

      // Type another prefix, wait for debounce, then click Clear filters -> resets immediately
      recordedRequests.length = 0;
      await user.type(invoiceInput, 'INV-MED-ALX');
      expect(recordedRequests).toEqual([]);

      await act(async () => {
        await vi.advanceTimersByTimeAsync(350);
      });
      await waitFor(() => {
        expect(recordedRequests).toEqual([
          { page: '1', invoiceNo: 'INV-MED-ALX' },
        ]);
      });

      recordedRequests.length = 0;
      await user.click(screen.getByRole('button', { name: /clear filters/i }));
      await waitFor(() => {
        expect(recordedRequests).toEqual([{ page: '1', invoiceNo: null }]);
      });
    } finally {
      vi.useRealTimers();
    }
  });

  it('keeps previous rows without skeleton flash during same-branch search, but clears immediately when switching branches', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true });
    try {
      const user = userEvent.setup({
        advanceTimers: (ms) => vi.advanceTimersByTime(ms),
      });
      setMockCapabilities({ stage: 2, runtime_mode: 'Cloud' });
      await signInAs('admin@medcare.test');

      let releaseSearch: (() => void) | null = null;
      let releaseBranchSwitch: (() => void) | null = null;
      let sawSearchGate = false;
      let sawBranchGate = false;

      server.use(
        http.get('*/api/v1/sales-invoices', async ({ request }) => {
          const url = new URL(request.url);
          const invoiceNo = url.searchParams.get('invoice_no');
          const branchId = url.searchParams.get('branch_id');
          if (invoiceNo === 'INV-PENDING') {
            sawSearchGate = true;
            await new Promise<void>((resolve) => {
              releaseSearch = resolve;
            });
            return HttpResponse.json({
              items: [],
              page: 1,
              page_size: 25,
              total_count: 0,
              next_cursor: null,
            });
          }
          if (branchId === MOCK_BRANCH_IDS.ALEXANDRIA && !invoiceNo) {
            sawBranchGate = true;
            await new Promise<void>((resolve) => {
              releaseBranchSwitch = resolve;
            });
            return undefined;
          }
          return undefined;
        })
      );

      renderInvoicesRoute(
        <SalesInvoicesPage
          invoicesPath="/sales-invoices"
          buildInvoiceDetailPath={(id) => `/sales-invoices/${id}`}
          returnsPath="/sales-returns"
        />
      );

      expect(await screen.findByText('INV-MED-DT-0001')).toBeTruthy();

      // Same-branch invoice search keeps previous Downtown rows mounted (no skeleton flash)
      const invoiceInput = screen.getByLabelText(/invoice number/i);
      await user.type(invoiceInput, 'INV-PENDING');
      await act(async () => {
        await vi.advanceTimersByTimeAsync(310);
      });
      await waitFor(() => {
        expect(sawSearchGate).toBe(true);
      });
      expect(screen.getByText('INV-MED-DT-0001')).toBeTruthy();
      expect(
        screen.queryByRole('status', { name: 'Loading sales invoices' })
      ).toBeNull();

      await act(async () => {
        releaseSearch?.();
      });
      expect(
        await screen.findByText(/no matching sales invoices/i)
      ).toBeTruthy();

      // Clear search to restore Downtown invoices, then switch branch to Alexandria
      await user.clear(invoiceInput);
      expect(await screen.findByText('INV-MED-DT-0001')).toBeTruthy();

      await user.selectOptions(
        screen.getByLabelText(/^branch$/i),
        MOCK_BRANCH_IDS.ALEXANDRIA
      );
      await waitFor(() => {
        expect(sawBranchGate).toBe(true);
      });

      // Switching branches MUST NOT leak Downtown invoices under Alexandria, and suppresses <150ms skeleton flash
      expect(screen.queryByText('INV-MED-DT-0001')).toBeNull();
      expect(
        screen.queryByRole('status', { name: 'Loading sales invoices' })
      ).toBeNull();

      await act(async () => {
        await vi.advanceTimersByTimeAsync(150);
      });
      expect(
        screen.getByRole('status', { name: 'Loading sales invoices' })
      ).toBeTruthy();

      await act(async () => {
        releaseBranchSwitch?.();
      });
      expect(await screen.findByText('INV-MED-ALX-0001')).toBeTruthy();
    } finally {
      vi.useRealTimers();
    }
  });

  it('suppresses 0ms initial skeleton flash on fast invoice loads and hides pagination while pending', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true });
    try {
      setMockCapabilities({ stage: 2, runtime_mode: 'Cloud' });
      await signInAs('admin@medcare.test');

      let sawGate = false;
      let releaseGate: (() => void) | null = null;
      server.use(
        http.get('*/api/v1/sales-invoices', async () => {
          if (!sawGate) {
            sawGate = true;
            await new Promise<void>((resolve) => {
              releaseGate = resolve;
            });
          }
          return undefined;
        })
      );

      renderInvoicesRoute(
        <SalesInvoicesPage
          invoicesPath="/sales-invoices"
          buildInvoiceDetailPath={(id) => `/sales-invoices/${id}`}
          returnsPath="/sales-returns"
        />
      );

      await waitFor(() => {
        expect(sawGate).toBe(true);
      });
      await act(async () => {
        await vi.advanceTimersByTimeAsync(50);
      });
      expect(
        screen.queryByRole('status', { name: 'Loading sales invoices' })
      ).toBeNull();
      expect(screen.queryByRole('button', { name: /next page/i })).toBeNull();

      await act(async () => {
        releaseGate?.();
      });
      expect(await screen.findByText('INV-MED-DT-0001')).toBeTruthy();
    } finally {
      vi.useRealTimers();
    }
  });

  it('renders SalesInvoicesSummaryBar KPIs, syncs filters & Quick Date Presets to both list and summary, and handles summary error/retry', async () => {
    const user = userEvent.setup();
    setMockCapabilities({ stage: 2, runtime_mode: 'Cloud' });
    await signInAs('admin@medcare.test');

    const summaryRequests: Array<URLSearchParams> = [];
    const listRequests: Array<URLSearchParams> = [];

    server.use(
      http.get('*/api/v1/sales-invoices/summary', ({ request }) => {
        summaryRequests.push(new URL(request.url).searchParams);
        return undefined;
      }),
      http.get('*/api/v1/sales-invoices', ({ request }) => {
        listRequests.push(new URL(request.url).searchParams);
        return undefined;
      })
    );

    renderInvoicesRoute(
      <SalesInvoicesPage
        invoicesPath="/sales-invoices"
        buildInvoiceDetailPath={(id) => `/sales-invoices/${id}`}
        returnsPath="/sales-returns"
      />
    );

    expect(await screen.findByText('INV-MED-DT-0001')).toBeTruthy();
    expect(
      await screen.findByLabelText('Sales financial summary')
    ).toBeTruthy();
    expect(screen.getByText('Total Sales')).toBeTruthy();
    expect(screen.getByText('Net Sales')).toBeTruthy();
    expect(screen.getAllByText('Refunded').length).toBeGreaterThanOrEqual(1);
    expect(screen.getByText('Pending Refunds')).toBeTruthy();

    // Default active preset is All Time; summary never sends pagination params
    expect(
      screen
        .getByRole('button', { name: 'All Time' })
        .getAttribute('aria-pressed')
    ).toBe('true');
    expect(summaryRequests.length).toBeGreaterThanOrEqual(1);
    const initialSummaryParams = summaryRequests[summaryRequests.length - 1];
    expect(initialSummaryParams?.get('page')).toBeNull();
    expect(initialSummaryParams?.get('page_size')).toBeNull();

    // Quick preset "Today" updates date inputs and sends identical from_date/to_date to list & summary
    summaryRequests.length = 0;
    listRequests.length = 0;
    await user.click(screen.getByRole('button', { name: 'Today' }));
    expect(
      screen.getByRole('button', { name: 'Today' }).getAttribute('aria-pressed')
    ).toBe('true');

    const todayStr = formatUtcDaysAgo(0);
    await waitFor(() => {
      const lastSummary = summaryRequests[summaryRequests.length - 1];
      const lastList = listRequests[listRequests.length - 1];
      expect(lastSummary?.get('from_date')).toBe(`${todayStr}T00:00:00Z`);
      expect(lastSummary?.get('to_date')).toBe(`${todayStr}T23:59:59.999999Z`);
      expect(lastList?.get('from_date')).toBe(lastSummary?.get('from_date'));
      expect(lastList?.get('to_date')).toBe(lastSummary?.get('to_date'));
    });

    // Quick presets "This Week" and "This Month" activate properly
    await user.click(screen.getByRole('button', { name: 'This Week' }));
    expect(
      screen
        .getByRole('button', { name: 'This Week' })
        .getAttribute('aria-pressed')
    ).toBe('true');

    await user.click(screen.getByRole('button', { name: 'This Month' }));
    expect(
      screen
        .getByRole('button', { name: 'This Month' })
        .getAttribute('aria-pressed')
    ).toBe('true');

    // Manual date change switches active indicator to Custom Date Range
    const fromDateInput = screen.getByLabelText(/from date/i);
    await user.clear(fromDateInput);
    await user.type(fromDateInput, formatUtcDaysAgo(5));
    expect(
      screen
        .getByRole('button', { name: 'Custom Date Range' })
        .getAttribute('aria-pressed')
    ).toBe('true');

    // Clicking All Time clears dates and restores All Time indicator
    await user.click(screen.getByRole('button', { name: 'All Time' }));
    expect(
      screen
        .getByRole('button', { name: 'All Time' })
        .getAttribute('aria-pressed')
    ).toBe('true');

    // Summary error state + Retry recovery
    server.use(
      http.get(
        '*/api/v1/sales-invoices/summary',
        () =>
          HttpResponse.json(
            {
              error: {
                code: 'INTERNAL_SERVER_ERROR',
                message: 'Summary aggregation unavailable.',
                details: [],
                trace_id: 'trace-sum-500',
              },
            },
            { status: 500 }
          ),
        { once: true }
      )
    );

    await user.selectOptions(
      screen.getByLabelText(/payment status/i),
      'PARTIALLY_REFUNDED'
    );
    expect(
      await screen.findByText(/summary aggregation unavailable/i)
    ).toBeTruthy();

    await user.click(screen.getByRole('button', { name: /retry/i }));
    expect(
      await screen.findByLabelText('Sales financial summary')
    ).toBeTruthy();
  });

  it('hides Create Return and shows Fully refunded badge when payment_status is REFUNDED', async () => {
    setMockCapabilities({ stage: 2, runtime_mode: 'BranchLocal' });
    await signInAs('pharmacist@medcare.test');
    const baseInvoice = createInitialSalesDataset().invoices.find(
      (item) => item.invoice_id === MOCK_SALES_IDS.INVOICE_DT_PAID
    );
    if (!baseInvoice) throw new Error('Missing INVOICE_DT_PAID fixture');

    server.use(
      http.get('*/api/v1/sales-invoices/:id', () =>
        HttpResponse.json({
          ...baseInvoice,
          payment_status: 'REFUNDED',
          refunded_amount: baseInvoice.paid_amount,
        })
      )
    );

    renderInvoicesRoute(
      <SalesInvoicesPage
        invoicesPath="/sales-invoices"
        returnsPath="/sales-returns"
        buildInvoiceDetailPath={(id) => `/sales-invoices/${id}`}
      />,
      `/sales-invoices/${MOCK_SALES_IDS.INVOICE_DT_PAID}`
    );

    expect(
      (await screen.findAllByText('Refunded')).length
    ).toBeGreaterThanOrEqual(1);
    expect(screen.queryByRole('link', { name: /Create Return/i })).toBeNull();
  });
});

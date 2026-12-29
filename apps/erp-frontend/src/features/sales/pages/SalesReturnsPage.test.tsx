// @vitest-environment jsdom
import { getTodayLocalIsoDate } from '../../../lib/dateUtils';
import { act, cleanup, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { getResponse, http, HttpResponse } from 'msw';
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
  MOCK_SALES_EMPLOYEE_IDS,
  MOCK_SALES_IDS,
  PHARMACIST_MOCK_USER,
} from '../../../mocks/salesSeed';
import { loginMockSalesUser } from '../../../test/loginMockSalesUser';
import { useAuthStore } from '../../../stores/authStore';
import { renderWithProviders } from '../../../test/renderWithProviders';
import type { CurrentUser, ErpRuntimeMode } from '../../../types/api';
import {
  createSalesReturn,
  getSalesReturnById,
  listSalesReturns,
} from '../api/salesReturnsApi';
import { SalesReturnDetailPage } from './SalesReturnDetailPage';
import { SalesReturnsPage } from './SalesReturnsPage';

const server = setupServer(...handlers);
const initialAuthState = useAuthStore.getState();

const ROUTE_PROPS = {
  returnsPath: '/sales-returns',
  buildReturnDetailPath: (id: string) =>
    `/sales-returns/${encodeURIComponent(id)}`,
  invoicesPath: '/sales-invoices',
  buildInvoiceDetailPath: (id: string) =>
    `/sales-invoices/${encodeURIComponent(id)}`,
};

async function signInMockUser(
  baseUser: CurrentUser,
  runtimeMode: ErpRuntimeMode,
  activeBranchId: string | null = MOCK_BRANCH_IDS.DOWNTOWN
): Promise<CurrentUser> {
  setMockCapabilities({
    stage: 2,
    runtime_mode: runtimeMode,
  });
  const resolved = await loginMockSalesUser(baseUser.username);
  useAuthStore.setState({
    currentUser: resolved,
    organizationCode: 'MEDCARE',
    activeBranchId,
    isAuthenticated: true,
    isInitializing: false,
    initError: null,
  });
  return resolved;
}

function switchEnrolledBranch(branchId: string) {
  const current = useAuthStore.getState().currentUser;
  if (!current) throw new Error('Missing user');
  act(() =>
    useAuthStore
      .getState()
      .syncCurrentUser({ ...current, branch_ids: [branchId] })
  );
}
function renderSalesReturnsApp(initialEntries: string[]) {
  return renderWithProviders(
    <Routes>
      <Route
        path="/sales-returns"
        element={<SalesReturnsPage {...ROUTE_PROPS} />}
      />
      <Route
        path="/sales-returns/:id"
        element={
          <SalesReturnDetailPage
            returnsPath={ROUTE_PROPS.returnsPath}
            buildInvoiceDetailPath={ROUTE_PROPS.buildInvoiceDetailPath}
          />
        }
      />
      <Route
        path="/sales-invoices/:id"
        element={<div>Invoice Detail Destination</div>}
      />
    </Routes>,
    { initialEntries }
  );
}

beforeAll(() => server.listen({ onUnhandledRequest: 'error' }));

beforeEach(() => {
  resetMockSales();
  resetMockBranches();
  resetMockCapabilities();
  resetMockAuth();
  tokenStorage.clearTokens();
  posSessionStorage.clearAllPosSessionStorage();
  window.sessionStorage.clear();
  useAuthStore.setState(initialAuthState, true);
});

afterEach(() => {
  server.resetHandlers();
  posSessionStorage.clearAllPosSessionStorage();
  window.sessionStorage.clear();
  useAuthStore.setState(initialAuthState, true);
  cleanup();
  vi.restoreAllMocks();
});

afterAll(() => server.close());

describe('SalesReturnsPage & SalesReturnDetailPage', () => {
  it('scopes the Cloud history selector to assigned branches without changing the terminal', async () => {
    const user = userEvent.setup();
    await signInMockUser(ADMIN_MOCK_USER, 'Cloud');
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
    renderSalesReturnsApp(['/sales-returns']);
    expect(await screen.findByText('RET-MED-DT-0001')).toBeDefined();
    const select = screen.getByLabelText('Filter by branch');
    await waitFor(() => expect(select).toHaveProperty('length', 2));
    expect(select).toHaveProperty('value', MOCK_BRANCH_IDS.DOWNTOWN);
    expect(screen.queryByText('RET-MED-ALX-0001')).toBeNull();
    await user.selectOptions(select, MOCK_BRANCH_IDS.ALEXANDRIA);
    expect(await screen.findByText('RET-MED-ALX-0001')).toBeDefined();
    expect(screen.queryByText('RET-MED-DT-0001')).toBeNull();
    expect(useAuthStore.getState().activeBranchId).toBe(
      MOCK_BRANCH_IDS.DOWNTOWN
    );
  });
  it('closes access to an already loaded invoice on switching the enrolled branch', async () => {
    const current = await signInMockUser(PHARMACIST_MOCK_USER, 'BranchLocal');
    renderSalesReturnsApp([
      '/sales-returns?invoiceId=' + MOCK_SALES_IDS.INVOICE_DT_PAID,
    ]);
    expect(await screen.findByLabelText(/Return reason/i)).toBeTruthy();
    act(() =>
      useAuthStore.setState({
        currentUser: { ...current, branch_ids: [MOCK_BRANCH_IDS.ALEXANDRIA] },
        activeBranchId: MOCK_BRANCH_IDS.ALEXANDRIA,
      })
    );
    expect(screen.queryByLabelText(/Return reason/i)).toBeNull();
    expect(
      screen.queryByRole('button', { name: /Post sales return/i })
    ).toBeNull();
    expect(
      screen.getByRole('button', { name: /Choose another invoice/i })
    ).toBeTruthy();
  });

  it('removes return details when the current branch grant is revoked', async () => {
    const current = await signInMockUser(ADMIN_MOCK_USER, 'Cloud', null);
    renderSalesReturnsApp([
      '/sales-returns/' + MOCK_SALES_IDS.RETURN_ALX_SCRAP,
    ]);
    await screen.findByRole('heading', { name: 'RET-MED-ALX-0001' });
    act(() =>
      useAuthStore.getState().syncCurrentUser({
        ...current,
        branch_scope: 'ASSIGNED',
        branch_ids: [MOCK_BRANCH_IDS.DOWNTOWN],
      })
    );
    expect(screen.queryByText('RET-MED-ALX-0001')).toBeNull();
    expect(screen.getByText('Access restricted')).toBeTruthy();
  });

  it('shows a compact branch reference when the directory is unavailable without losing the invoice link', async () => {
    await signInMockUser(ADMIN_MOCK_USER, 'Cloud');
    server.use(http.get('*/api/v1/branches', () => HttpResponse.error()));
    renderSalesReturnsApp([
      '/sales-returns/' + MOCK_SALES_IDS.RETURN_DT_RESTOCK,
    ]);
    await screen.findByRole('heading', { name: /RET-MED-DT-/i });
    expect(
      screen.getAllByText('Branch ' + MOCK_BRANCH_IDS.DOWNTOWN.slice(0, 8))
        .length
    ).toBeGreaterThanOrEqual(1);
    expect(screen.queryByText(MOCK_BRANCH_IDS.DOWNTOWN)).toBeNull();
    expect(
      screen.getByRole('link', { name: 'INV-MED-DT-0001' }).getAttribute('href')
    ).toBe('/sales-invoices/' + MOCK_SALES_IDS.INVOICE_DT_PARTIAL_RETURN);
    cleanup();
    renderSalesReturnsApp(['/sales-returns']);
    const row = (await screen.findByText('RET-MED-DT-0001')).closest('tr');
    if (!row) throw new Error('Missing sales return row');
    expect(
      within(row).getByText('Branch ' + MOCK_BRANCH_IDS.DOWNTOWN.slice(0, 8))
    ).toBeDefined();
    expect(within(row).queryByText(MOCK_BRANCH_IDS.DOWNTOWN)).toBeNull();
  });
  it('allows Pharmacist (with sales:write and return:write) to create a partial return in unit mode from ?invoiceId without calling /employees, then navigates to detail view', async () => {
    const user = userEvent.setup();
    const pharmacist = await signInMockUser(
      PHARMACIST_MOCK_USER,
      'BranchLocal'
    );
    expect(pharmacist.scopes).toContain('return:write');
    expect(pharmacist.scopes).toContain('sales:write');

    const requestedUrls: string[] = [];
    const listener = ({ request }: { request: Request }) => {
      requestedUrls.push(request.url);
    };
    server.events.on('request:start', listener);

    renderSalesReturnsApp([
      `/sales-returns?invoiceId=${MOCK_SALES_IDS.INVOICE_DT_PAID}`,
    ]);

    const reasonSelect = await screen.findByLabelText(/Return reason/i);
    expect(screen.getByText(/INV-MED-DT-0002/)).toBeDefined();
    expect(
      screen.getByText(/Sold: 2 BOX \(28 (?:TAB|base units)\)/i)
    ).toBeDefined();

    await waitFor(() => {
      expect(document.activeElement).toBe(reasonSelect);
    });

    await user.selectOptions(reasonSelect, 'OTHER');
    await user.type(screen.getByLabelText(/Custom reason/i), 'PATIENT_PARTIAL');

    // Keep Line 1 (1 BOX = 14 base units) selected, uncheck Line 2 (Vitamin D3)
    const line2 = screen.getByRole('group', { name: 'Return line 2' });
    await user.click(within(line2).getByRole('checkbox'));

    expect(
      screen
        .getByRole('switch', { name: /Issue cash refund/i })
        .getAttribute('aria-checked')
    ).toBe('true');
    await user.click(
      screen.getByRole('button', { name: /Post sales return/i })
    );

    expect(
      await screen.findByRole('heading', { name: /RET-MED-DT-/i })
    ).toBeDefined();
    expect(
      screen.getAllByText('Patient Partial').length
    ).toBeGreaterThanOrEqual(1);
    expect(screen.getAllByText('14 base units').length).toBeGreaterThanOrEqual(
      1
    );
    expect(screen.getByText('Return to Shelf')).toBeDefined();
    await user.click(screen.getByText('Stock movement details'));
    expect(screen.getByText('Customer Return')).toBeDefined();
    expect(screen.getAllByText('EGP 138.00').length).toBeGreaterThanOrEqual(1);
    expect(
      screen.getByRole('link', { name: 'INV-MED-DT-0002' }).getAttribute('href')
    ).toBe(`/sales-invoices/${MOCK_SALES_IDS.INVOICE_DT_PAID}`);

    server.events.removeListener('request:start', listener);
    expect(requestedUrls.some((url) => url.includes('/employees'))).toBe(false);
  });

  it('resumes a committed return after a lost reply and refresh with exactly one cash refund', async () => {
    const user = userEvent.setup();
    await signInMockUser(PHARMACIST_MOCK_USER, 'BranchLocal');
    const invoiceId = MOCK_SALES_IDS.INVOICE_DT_PAID;
    const path = [`/sales-returns?invoiceId=${invoiceId}`];
    const attempts: { key: string | null; body: string }[] = [];
    server.use(
      http.post('*/api/v1/sales-returns', async ({ request }) => {
        attempts.push({
          key: request.headers.get('Idempotency-Key'),
          body: await request.clone().text(),
        });
        if (attempts.length === 1) {
          const committed = await getResponse(handlers, request.clone());
          if (!committed?.ok) throw new Error('Return did not commit');
          return HttpResponse.error();
        }
      })
    );
    const first = renderSalesReturnsApp(path);
    const reasonSelect = await screen.findByLabelText(/Return reason/i);
    await user.selectOptions(reasonSelect, 'CUSTOMER_EXCHANGE');
    const line2 = screen.getByRole('group', { name: 'Return line 2' });
    await user.click(within(line2).getByRole('checkbox'));
    await user.click(
      screen.getByRole('button', { name: /Post sales return/i })
    );
    await screen.findByText('Pending sales return');
    const committed = await listSalesReturns({ invoice_id: invoiceId });
    expect(committed.items).toHaveLength(1);
    first.unmount();
    first.queryClient.clear();
    renderSalesReturnsApp(path);
    const retry = await screen.findByRole('button', {
      name: /Retry original return/i,
    });
    expect(
      screen.queryByRole('button', { name: /Post sales return/i })
    ).toBeNull();
    expect(attempts).toHaveLength(1);
    await user.click(retry);
    await screen.findByRole('heading', { name: /RET-MED-DT-/i });
    expect(attempts[0]?.key).toBeTruthy();
    expect(attempts).toEqual([attempts[0], attempts[0]]);
    const after = await listSalesReturns({ invoice_id: invoiceId });
    expect(after.items).toEqual(committed.items);
    const detail = await getSalesReturnById(after.items[0].return_id);
    expect(detail.refunds).toHaveLength(1);
    const id = detail.refunds[0].refund_id;
    expect(screen.getByTitle(id).textContent).toBe(
      '#' + id.slice(0, 8).toUpperCase()
    );
    expect(screen.queryByText(id)).toBeNull();
    await user.click(screen.getByRole('button', { name: 'Copy refund ID' }));
    expect(await navigator.clipboard.readText()).toBe(id);
    const print = vi.spyOn(window, 'print').mockImplementation(() => {});
    await user.click(screen.getByRole('button', { name: 'Print Return' }));
    expect(print).toHaveBeenCalledTimes(1);
    const thermal = screen.getByTestId('thermal-receipt');
    expect(within(thermal).getByText('SALES RETURN RECEIPT')).toBeTruthy();
    expect(within(thermal).getByText('TOTAL REFUND')).toBeTruthy();
    expect(within(thermal).getByText('Thank you for your visit')).toBeTruthy();
    await user.click(
      screen.getByRole('button', { name: 'Copy return number' })
    );
    expect(await navigator.clipboard.readText()).toBe(detail.return_no);
    expect(detail.stock_movements).toHaveLength(1);
  });

  it('supports RESTOCK and SCRAP dispositions and renders SALES_RETURN_IN + SCRAP_OUT movements on the detail page', async () => {
    const user = userEvent.setup();
    await signInMockUser(PHARMACIST_MOCK_USER, 'BranchLocal');

    renderSalesReturnsApp([
      `/sales-returns?invoiceId=${MOCK_SALES_IDS.INVOICE_DT_PAID}`,
    ]);

    const reasonSelect = await screen.findByLabelText(/Return reason/i);
    await user.selectOptions(reasonSelect, 'DAMAGED_PACKAGING');

    // Line 1: Augmentin -> 1 BOX RESTOCK
    const line1 = screen.getByRole('group', { name: 'Return line 1' });
    await user.selectOptions(
      within(line1).getByLabelText(/Disposition/i),
      'RESTOCK'
    );

    // Line 2: Vitamin D3 -> 1 BOTTLE SCRAP
    const line2 = screen.getByRole('group', { name: 'Return line 2' });
    await user.selectOptions(
      within(line2).getByLabelText(/Disposition/i),
      'SCRAP'
    );

    await user.click(
      screen.getByRole('button', { name: /Post sales return/i })
    );

    expect(
      await screen.findByRole('heading', { name: /RET-MED-DT-/i })
    ).toBeDefined();
    expect(screen.getByText('Return to Shelf')).toBeDefined();
    expect(screen.getByText('Damaged / Dispose')).toBeDefined();
    await user.click(screen.getByText('Stock movement details'));
    expect(screen.getByText('Customer Return')).toBeDefined();
    expect(screen.getByText('Disposed')).toBeDefined();
    expect(screen.getByText(/Disposed stock entry/i)).toBeDefined();
    expect(screen.getByText('Cash')).toBeDefined();
  });

  it('handles issue_cash_refund: false in both the create form and detail view', async () => {
    const user = userEvent.setup();
    await signInMockUser(PHARMACIST_MOCK_USER, 'BranchLocal');

    renderSalesReturnsApp([
      `/sales-returns?invoiceId=${MOCK_SALES_IDS.INVOICE_DT_PAID}`,
    ]);

    const reasonSelect = await screen.findByLabelText(/Return reason/i);
    await user.selectOptions(reasonSelect, 'OTHER');
    await user.type(
      screen.getByLabelText(/Custom reason/i),
      'NO_REFUND_QUARANTINE'
    );

    const line1 = screen.getByRole('group', { name: 'Return line 1' });
    await user.selectOptions(
      within(line1).getByLabelText(/Disposition/i),
      'QUARANTINE'
    );
    const line2 = screen.getByRole('group', { name: 'Return line 2' });
    await user.click(within(line2).getByRole('checkbox'));

    const refundToggle = screen.getByRole('switch', {
      name: /Issue cash refund/i,
    });
    expect(refundToggle.getAttribute('aria-checked')).toBe('true');
    await user.click(refundToggle);
    expect(refundToggle.getAttribute('aria-checked')).toBe('false');
    expect(screen.getByText('Cash refund will stay pending')).toBeDefined();

    await user.click(
      screen.getByRole('button', { name: /Post sales return/i })
    );

    expect(
      await screen.findByRole('heading', { name: /RET-MED-DT-/i })
    ).toBeDefined();
    expect(screen.getAllByText('Pending Refund').length).toBeGreaterThanOrEqual(
      1
    );
    expect(screen.getByText('No cash refund issued')).toBeDefined();
    expect(screen.getByText('Customer Return')).toBeDefined();
  });

  it('maps over-return validation, server 403 approver errors, and 14-day window alert', async () => {
    const user = userEvent.setup();
    await signInMockUser(PHARMACIST_MOCK_USER, 'BranchLocal');

    // 1. Over-returning remaining qty on INVOICE_DT_PARTIAL_RETURN -> inline quantity error
    renderSalesReturnsApp([
      `/sales-returns?invoiceId=${MOCK_SALES_IDS.INVOICE_DT_PARTIAL_RETURN}`,
    ]);

    const reasonSelect = await screen.findByLabelText(/Return reason/i);
    await user.selectOptions(reasonSelect, 'CUSTOMER_EXCHANGE');
    const line1 = screen.getByRole('group', { name: 'Return line 1' });
    const qtyInput = within(line1).getByLabelText(/Return quantity/i);
    await user.clear(qtyInput);
    await user.type(qtyInput, '2');
    await user.click(
      screen.getByRole('button', { name: /Post sales return/i })
    );

    expect(
      await screen.findByText(/exceeds remaining returnable quantity \(14\)/i)
    ).toBeDefined();

    // 2. Server 403 approver rejection maps onto approved_by_employee_id + top-level alert
    server.use(
      http.post(
        '*/api/v1/sales-returns',
        () =>
          HttpResponse.json(
            {
              error: {
                code: 'FORBIDDEN',
                message:
                  'Approver must be an active Admin or Pharmacist authorized for this branch.',
                details: [
                  {
                    field: 'approved_by_employee_id',
                    issue:
                      'Approver must be an active Admin or Pharmacist authorized for the invoice branch.',
                  },
                ],
                trace_id: 'trace-approver-403',
              },
            },
            { status: 403 }
          ),
        { once: true }
      )
    );
    await user.clear(qtyInput);
    await user.type(qtyInput, '1');
    await user.click(
      screen.getByRole('button', { name: /Post sales return/i })
    );

    expect(
      await screen.findByText(
        /Approver must be an active Admin or Pharmacist authorized for the invoice branch/i
      )
    ).toBeDefined();

    cleanup();

    // 3. Expired 14-day return window -> blocked client-side with warning alert
    renderSalesReturnsApp([
      `/sales-returns?invoiceId=${MOCK_SALES_IDS.INVOICE_DT_EXPIRED_WINDOW}`,
    ]);

    expect(
      (await screen.findAllByText(/Outside 14-day return window/i)).length
    ).toBeGreaterThanOrEqual(1);
    expect(
      screen.getByRole('button', { name: /Post sales return/i })
    ).toHaveProperty('disabled', true);
  });

  it('uses inclusive Cairo midnight, debounces invoice_no, clears empty results and warns without blocking older invoices', async () => {
    vi.useFakeTimers({ toFake: ['Date'] });
    vi.setSystemTime(new Date('2026-12-13T22:00:00.000Z'));
    try {
      // Seed relative invoice dates against the same clock as the return window.
      resetMockSales();
      const user = userEvent.setup();
      await signInMockUser(PHARMACIST_MOCK_USER, 'BranchLocal');
      const requests: URLSearchParams[] = [];
      server.use(
        http.get('*/api/v1/sales-invoices', ({ request }) => {
          requests.push(new URL(request.url).searchParams);
        })
      );
      renderSalesReturnsApp(['/sales-returns']);
      await user.click(
        await screen.findByRole('button', { name: /New sales return/i })
      );
      const picker = within(
        screen.getByRole('region', { name: 'Branch invoices' })
      );
      await picker.findByText('INV-MED-DT-0002');
      expect(requests.map((params) => params.get('from_date'))).toEqual([
        '2026-11-29T22:00:00.000Z',
      ]);
      expect(picker.queryByText('INV-MED-DT-0003')).toBeNull();
      const input = picker.getByLabelText('Invoice number');
      await user.type(input, 'dt-0003');
      expect(
        picker.queryByRole('link', { name: 'INV-MED-DT-0002' })
      ).toBeNull();
      await picker.findByText('No invoices found for this branch');
      expect(requests.map((params) => params.get('invoice_no'))).toEqual([
        null,
        'dt-0003',
      ]);
      const toggle = picker.getByRole('switch', { name: /Last 14 days/i });
      expect(toggle.getAttribute('aria-checked')).toBe('true');
      await user.click(toggle);
      const row = await picker.findByRole('row', { name: /INV-MED-DT-0003/ });
      expect(requests.at(-1)?.has('from_date')).toBe(false);
      expect(
        within(row).getByText('Outside 14-day return window')
      ).toBeTruthy();
      expect(
        within(row).getByRole('button', { name: 'Select invoice' })
      ).toHaveProperty('disabled', true);
      await user.clear(input);
      await picker.findByText('INV-MED-DT-0002');
      expect(requests.at(-1)?.has('invoice_no')).toBe(false);
    } finally {
      vi.useRealTimers();
    }
  });
  it('shows the 13th and 14th days as in-window and warns one millisecond before the cutoff even if the dashboard fails', async () => {
    vi.useFakeTimers({ toFake: ['Date'] });
    vi.setSystemTime(new Date('2026-07-14T21:00:00Z'));
    try {
      const user = userEvent.setup();
      await signInMockUser(PHARMACIST_MOCK_USER, 'BranchLocal');
      const invoice = createInitialSalesDataset().invoices.find(
        (i) => i.invoice_id === MOCK_SALES_IDS.INVOICE_DT_PAID
      );
      if (!invoice) throw Error('missing source invoice');
      const items = [
        '2026-07-01T21:00:00Z',
        '2026-06-30T21:00:00Z',
        '2026-06-30T20:59:59.999Z',
      ].map((issued_at, index) => ({
        ...invoice,
        invoice_id: crypto.randomUUID(),
        issued_at,
        invoice_no: 'DAY-' + (13 + index),
      }));
      server.use(
        http.get('*/api/v1/dashboard/overview', () => HttpResponse.error()),
        http.get('*/api/v1/sales-invoices', ({ request }) => {
          const from = new URL(request.url).searchParams.get('from_date');
          const rows = items.filter(
            (item) => !from || Date.parse(item.issued_at) >= Date.parse(from)
          );
          return HttpResponse.json({
            items: rows,
            page: 1,
            page_size: 25,
            total_count: rows.length,
            next_cursor: null,
          });
        })
      );
      renderSalesReturnsApp(['/sales-returns']);
      await user.click(
        await screen.findByRole('button', { name: /New sales return/i })
      );
      await screen.findByText('DAY-14');
      expect(screen.getByText('DAY-13')).toBeTruthy();
      expect(screen.queryByText('DAY-15')).toBeNull();
      await user.click(screen.getByRole('switch', { name: /Last 14 days/i }));
      await screen.findByText('DAY-15');
      expect(screen.getAllByText('Outside 14-day return window')).toHaveLength(
        1
      );
      expect(
        screen.getByRole('row', { name: /DAY-15.*Outside 14-day/ })
      ).toBeTruthy();
    } finally {
      vi.useRealTimers();
    }
  });
  it('allows picking an active branch invoice when opened without ?invoiceId', async () => {
    const user = userEvent.setup();
    await signInMockUser(PHARMACIST_MOCK_USER, 'BranchLocal');

    renderSalesReturnsApp(['/sales-returns']);

    expect(await screen.findByText('RET-MED-DT-0001')).toBeDefined();
    await user.click(screen.getByRole('button', { name: /New sales return/i }));

    expect(await screen.findByText('INV-MED-DT-0002')).toBeDefined();
    const invoiceRow = screen.getByText('INV-MED-DT-0002').closest('tr');
    if (!invoiceRow) {
      throw new Error('Expected invoice row for INV-MED-DT-0002');
    }
    await user.click(
      within(invoiceRow).getByRole('button', { name: /Select invoice/i })
    );

    expect(await screen.findByLabelText(/Return reason/i)).toBeDefined();
    expect(
      screen.getByText(/Sold: 2 BOX \(28 (?:TAB|base units)\)/i)
    ).toBeDefined();
  });

  it('pages through branch invoices, resets on branch change and starts a return for invoice 26', async () => {
    const user = userEvent.setup();
    await signInMockUser(ADMIN_MOCK_USER, 'BranchLocal');
    const invoices = createInitialSalesDataset().invoices;
    const downtown = invoices.find(
      (item) => item.invoice_id === MOCK_SALES_IDS.INVOICE_DT_PAID
    );
    const alex = invoices.find(
      (item) => item.branch_id === MOCK_BRANCH_IDS.ALEXANDRIA
    );
    if (!downtown || !alex) throw new Error('Missing branch invoice fixtures');
    const downtownInvoices = [
      ...Array.from({ length: 25 }, (_, index) => ({
        ...downtown,
        invoice_id: crypto.randomUUID(),
        invoice_no: `INV-NEW-${index + 1}`,
      })),
      downtown,
    ];
    const requests: string[] = [];
    server.use(
      http.get('*/api/v1/sales-invoices', ({ request }) => {
        const query = new URL(request.url).searchParams;
        const branch = query.get('branch_id');
        const page = Number(query.get('page'));
        const size = Number(query.get('page_size'));
        requests.push(`${branch}/${page}/${size}`);
        const term = query.get('invoice_no') ?? '';
        const rows = downtownInvoices
          .concat(alex)
          .filter(
            (item) =>
              item.branch_id === branch && item.invoice_no.includes(term)
          );
        return HttpResponse.json({
          items: rows.slice((page - 1) * size, page * size),
          page,
          page_size: size,
          total_count: rows.length,
          next_cursor: null,
        });
      })
    );
    renderSalesReturnsApp(['/sales-returns']);
    await user.click(
      await screen.findByRole('button', { name: /New sales return/i })
    );
    const picker = () =>
      within(screen.getByRole('region', { name: 'Branch invoices' }));
    await screen.findByText('INV-NEW-25');
    expect(picker().queryByText(downtown.invoice_no)).toBeNull();
    await user.click(picker().getByRole('button', { name: 'Next page' }));
    await screen.findByRole('row', { name: new RegExp(downtown.invoice_no) });
    expect(picker().getByRole('button', { name: 'Next page' })).toHaveProperty(
      'disabled',
      true
    );
    await user.click(picker().getByRole('button', { name: 'Previous page' }));
    await screen.findByText('INV-NEW-25');
    await user.click(picker().getByRole('button', { name: 'Next page' }));
    await screen.findByText('Page 2');
    const search = picker().getByLabelText('Invoice number');
    await user.type(search, 'NEW-23');
    await waitFor(() =>
      expect(picker().queryByText(downtown.invoice_no)).toBeNull()
    );
    expect(await picker().findByText('INV-NEW-23')).toBeTruthy();
    expect(requests.at(-1)).toBe(downtown.branch_id + '/1/25');
    await user.clear(search);
    await picker().findByText('INV-NEW-25');
    await user.click(picker().getByRole('button', { name: 'Next page' }));
    await screen.findByText('Page 2');
    await user.click(picker().getByRole('switch', { name: /Last 14 days/i }));
    await picker().findByText('INV-NEW-25');
    expect(requests.at(-1)).toBe(downtown.branch_id + '/1/25');
    await user.click(picker().getByRole('button', { name: 'Next page' }));
    await screen.findByText('Page 2');
    switchEnrolledBranch(alex.branch_id);
    await screen.findByRole('row', {
      name: new RegExp(alex.invoice_no + '.*Select invoice'),
    });
    expect(picker().queryByText(downtown.invoice_no)).toBeNull();
    expect(requests).toContain(`${alex.branch_id}/1/25`);
    expect(requests).not.toContain(`${alex.branch_id}/2/25`);
    switchEnrolledBranch(downtown.branch_id);
    await screen.findByText('INV-NEW-25');
    await user.click(picker().getByRole('button', { name: 'Next page' }));
    const row = await screen.findByRole('row', {
      name: new RegExp(downtown.invoice_no),
    });
    await user.click(
      within(row).getByRole('button', { name: /Select invoice/i })
    );
    expect(await screen.findByLabelText(/Return reason/i)).toBeDefined();
    expect(
      screen.getByText(/Sold: 2 BOX \(28 (?:TAB|base units)\)/i)
    ).toBeDefined();
    expect(requests).toContain(`${downtown.branch_id}/2/25`);
  });

  it('hides the create form on Cloud while showing read-only history, branch filter (ALL), detail link, and 1-based pagination', async () => {
    const user = userEvent.setup();
    await signInMockUser(ADMIN_MOCK_USER, 'Cloud', null);

    renderSalesReturnsApp([
      `/sales-returns?invoiceId=${MOCK_SALES_IDS.INVOICE_DT_PAID}`,
    ]);

    expect(await screen.findByText('RET-MED-DT-0001')).toBeDefined();
    expect(screen.getByText('RET-MED-ALX-0001')).toBeDefined();
    expect(screen.getByText('View-only mode')).toBeDefined();
    expect(screen.queryByText(/BranchLocal|return:write/i)).toBeNull();
    expect(
      screen.queryByRole('button', { name: /New sales return/i })
    ).toBeNull();
    expect(screen.queryByLabelText(/Reason code/i)).toBeNull();

    // Branch filter loaded via useAllBranchesQuery for ALL scope
    const branchSelect = screen.getByLabelText(/Filter by branch/i);
    await waitFor(() => {
      expect(
        within(branchSelect).getByRole('option', { name: /MED-ALX/i })
      ).toBeDefined();
    });
    await user.selectOptions(branchSelect, MOCK_BRANCH_IDS.ALEXANDRIA);

    await waitFor(() => {
      expect(screen.queryByText('RET-MED-DT-0001')).toBeNull();
    });
    expect(screen.getByText('RET-MED-ALX-0001')).toBeDefined();

    // Navigate to seeded SCRAP return detail on Cloud
    await user.click(screen.getByRole('link', { name: 'RET-MED-ALX-0001' }));
    expect(
      await screen.findByRole('heading', { name: 'RET-MED-ALX-0001' })
    ).toBeDefined();
    expect(screen.getByText('Customer Return')).toBeDefined();
    expect(screen.getByText('Disposed')).toBeDefined();
    expect(screen.getAllByText('Omar Khaled').length).toBeGreaterThanOrEqual(2);

    cleanup();

    // Verify 1-based Pagination moves from Page 1 to Page 2
    const seenPages: Array<string | null> = [];
    server.use(
      http.get('*/api/v1/sales-returns', ({ request }) => {
        const pageParam = new URL(request.url).searchParams.get('page');
        seenPages.push(pageParam);
        const pageNum = pageParam === '2' ? 2 : 1;
        return HttpResponse.json({
          items: [
            {
              return_id:
                pageNum === 1
                  ? MOCK_SALES_IDS.RETURN_DT_RESTOCK
                  : MOCK_SALES_IDS.RETURN_ALX_SCRAP,
              branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
              invoice_id: MOCK_SALES_IDS.INVOICE_DT_PARTIAL_RETURN,
              invoice_no: 'INV-MED-DT-0001',
              return_no: pageNum === 1 ? 'RET-PAGE-0001' : 'RET-PAGE-0002',
              status: 'POSTED',
              reason_code: 'PAGINATION_TEST',
              refund_amount: 100,
              refund_status: 'REFUNDED',
              received_by_employee_id: MOCK_SALES_EMPLOYEE_IDS.ADMIN_OMAR,
              approved_by_employee_id: null,
              received_at: '2026-12-01T10:00:00.000Z',
            },
          ],
          page: pageNum,
          page_size: 25,
          total_count: 26,
          next_cursor: pageNum === 1 ? '2' : null,
        });
      })
    );

    renderSalesReturnsApp(['/sales-returns']);
    expect(await screen.findByText('RET-PAGE-0001')).toBeDefined();
    expect(screen.getByText('Showing 1–25 of 26')).toBeDefined();

    await user.click(screen.getByRole('button', { name: /Next page/i }));
    expect(await screen.findByText('RET-PAGE-0002')).toBeDefined();
    expect(screen.getByText('Page 2')).toBeDefined();
    expect(seenPages).toContain('2');
    const branch = screen.getByLabelText('Filter by branch');
    await user.selectOptions(branch, MOCK_BRANCH_IDS.DOWNTOWN);
    await screen.findByText('RET-PAGE-0001');
    await user.selectOptions(branch, '');
    expect(screen.queryByText('Page 2')).toBeNull();
    expect(await screen.findByText('RET-PAGE-0001')).toBeTruthy();
  });

  it('renders FORBIDDEN_BRANCH and NOT_FOUND errors without Retry on SalesReturnDetailPage', async () => {
    await signInMockUser(PHARMACIST_MOCK_USER, 'BranchLocal');

    // Downtown-only Pharmacist opening an Alexandria return -> 403 FORBIDDEN_BRANCH
    renderSalesReturnsApp([
      `/sales-returns/${MOCK_SALES_IDS.RETURN_ALX_SCRAP}`,
    ]);
    expect(
      await screen.findByText(/not authorized to access this branch/i)
    ).toBeDefined();
    expect(screen.queryByRole('button', { name: /Retry/i })).toBeNull();
    expect(
      screen
        .getByRole('link', { name: /Back to returns/i })
        .getAttribute('href')
    ).toBe('/sales-returns');

    cleanup();

    // Missing return -> 404 NOT_FOUND
    renderSalesReturnsApp([
      '/sales-returns/22222222-eeee-4111-8111-999999999999',
    ]);
    expect(await screen.findByText(/Sales return not found/i)).toBeDefined();
    expect(screen.queryByRole('button', { name: /Retry/i })).toBeNull();
  });

  it('suppresses 0ms skeleton flash for fast ReturnInvoicePicker & returns history loads, shows delayed skeleton >=150ms, and keeps rows stable across same-branch pages', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true });
    try {
      const user = userEvent.setup({
        advanceTimers: (ms) => vi.advanceTimersByTime(ms),
      });
      await signInMockUser(ADMIN_MOCK_USER, 'BranchLocal');

      const dataset = createInitialSalesDataset();
      const downtown = dataset.invoices.find(
        (item) => item.invoice_id === MOCK_SALES_IDS.INVOICE_DT_PAID
      );
      const alex = dataset.invoices.find(
        (item) => item.branch_id === MOCK_BRANCH_IDS.ALEXANDRIA
      );
      if (!downtown || !alex) {
        throw new Error('Missing branch invoice fixtures');
      }

      const pagedDowntown = [
        ...Array.from({ length: 25 }, (_, index) => ({
          ...downtown,
          invoice_id: `99999999-1111-4111-8111-000000000${String(index + 1).padStart(3, '0')}`,
          invoice_no: `INV-FAST-${index + 1}`,
        })),
        downtown,
      ];

      let returnsCalls = 0;
      let releaseReturnsGate: (() => void) | null = null;
      let sawReturnsGate = false;

      let pickerMode: 'fast' | 'slow-branch' | 'slow-page2' = 'fast';
      let releaseFastPicker: (() => void) | null = null;
      let sawFastPicker = false;
      let releaseSlowBranch: (() => void) | null = null;
      let sawSlowBranch = false;
      let releasePage2: (() => void) | null = null;
      let sawPage2 = false;

      server.use(
        http.get('*/api/v1/sales-returns', async () => {
          returnsCalls += 1;
          if (returnsCalls === 1) {
            sawReturnsGate = true;
            await new Promise<void>((resolve) => {
              releaseReturnsGate = resolve;
            });
          }
          return undefined;
        }),
        http.get('*/api/v1/sales-invoices', async ({ request }) => {
          const query = new URL(request.url).searchParams;
          const branchId = query.get('branch_id');
          const page = Number(query.get('page') ?? '1');
          const size = Number(query.get('page_size') ?? '25');

          if (pickerMode === 'fast' && page === 1 && !sawFastPicker) {
            sawFastPicker = true;
            await new Promise<void>((resolve) => {
              releaseFastPicker = resolve;
            });
          } else if (
            pickerMode === 'slow-branch' &&
            branchId === MOCK_BRANCH_IDS.ALEXANDRIA
          ) {
            sawSlowBranch = true;
            await new Promise<void>((resolve) => {
              releaseSlowBranch = resolve;
            });
            return HttpResponse.json({
              items: [alex],
              page: 1,
              page_size: size,
              total_count: 1,
              next_cursor: null,
            });
          } else if (pickerMode === 'slow-page2' && page === 2) {
            sawPage2 = true;
            await new Promise<void>((resolve) => {
              releasePage2 = resolve;
            });
          }

          if (branchId === MOCK_BRANCH_IDS.DOWNTOWN) {
            return HttpResponse.json({
              items: pagedDowntown.slice((page - 1) * size, page * size),
              page,
              page_size: size,
              total_count: pagedDowntown.length,
              next_cursor: page === 1 ? '2' : null,
            });
          }
          return undefined;
        })
      );

      renderSalesReturnsApp(['/sales-returns']);

      // Returns history delayed skeleton: hidden <150ms, visible >=150ms, pagination hidden while pending
      await waitFor(() => {
        expect(sawReturnsGate).toBe(true);
      });
      expect(
        screen.queryByRole('status', { name: 'Loading sales returns' })
      ).toBeNull();
      expect(screen.queryByRole('button', { name: /Next page/i })).toBeNull();

      await act(async () => {
        await vi.advanceTimersByTimeAsync(150);
      });
      expect(
        screen.getByRole('status', { name: 'Loading sales returns' })
      ).toBeTruthy();

      await act(async () => {
        releaseReturnsGate?.();
      });
      expect(await screen.findByText('RET-MED-DT-0001')).toBeDefined();

      // Open ReturnInvoicePicker: fast load (<150ms) shows NO Loading branch invoices skeleton flash
      await user.click(
        screen.getByRole('button', { name: /New sales return/i })
      );
      await waitFor(() => {
        expect(sawFastPicker).toBe(true);
      });
      await act(async () => {
        await vi.advanceTimersByTimeAsync(50);
      });
      expect(
        screen.queryByRole('status', { name: 'Loading branch invoices' })
      ).toBeNull();

      await act(async () => {
        releaseFastPicker?.();
      });
      expect(await screen.findByText('INV-FAST-1')).toBeDefined();

      // Same-branch page 2 keeps page 1 rows stable without Skeleton even after >=150ms
      pickerMode = 'slow-page2';
      const pickerRegion = () =>
        within(screen.getByRole('region', { name: 'Branch invoices' }));
      await user.click(
        pickerRegion().getByRole('button', { name: 'Next page' })
      );
      await waitFor(() => {
        expect(sawPage2).toBe(true);
      });
      await act(async () => {
        await vi.advanceTimersByTimeAsync(160);
      });
      expect(pickerRegion().getByText('INV-FAST-1')).toBeDefined();
      expect(
        screen.queryByRole('status', { name: 'Loading branch invoices' })
      ).toBeNull();

      await act(async () => {
        releasePage2?.();
      });
      expect(
        await pickerRegion().findByText(downtown.invoice_no)
      ).toBeDefined();

      // Slow branch switch (>=150ms): no skeleton at 0ms, Loading branch invoices skeleton at >=150ms
      pickerMode = 'slow-branch';
      switchEnrolledBranch(MOCK_BRANCH_IDS.ALEXANDRIA);
      await waitFor(() => {
        expect(sawSlowBranch).toBe(true);
      });
      expect(
        screen.queryByRole('status', { name: 'Loading branch invoices' })
      ).toBeNull();

      await act(async () => {
        await vi.advanceTimersByTimeAsync(150);
      });
      expect(
        screen.getByRole('status', { name: 'Loading branch invoices' })
      ).toBeTruthy();

      await act(async () => {
        releaseSlowBranch?.();
      });
      const updatedRegion = await screen.findByRole('region', {
        name: 'Branch invoices',
      });
      expect(within(updatedRegion).getByText('INV-MED-ALX-0001')).toBeDefined();
    } finally {
      vi.useRealTimers();
    }
  });

  it('debounces prefix/substring search client-side on page_size 200 and sends only valid UUIDs as invoice_id', async () => {
    const user = userEvent.setup();
    await signInMockUser(ADMIN_MOCK_USER, 'Cloud', null);
    const seen: Array<{ invoiceId: string | null; pageSize: string | null }> =
      [];
    server.use(
      http.get('*/api/v1/sales-returns', ({ request }) => {
        const params = new URL(request.url).searchParams;
        seen.push({
          invoiceId: params.get('invoice_id'),
          pageSize: params.get('page_size'),
        });
        return undefined;
      })
    );
    renderSalesReturnsApp(['/sales-returns']);
    const filter = await screen.findByLabelText('Search returns');
    expect(
      screen.getByPlaceholderText('Search by return or invoice number...')
    ).toBeDefined();
    await waitFor(() => expect(seen.length).toBeGreaterThanOrEqual(1));
    expect(seen.at(-1)?.invoiceId).toBeNull();

    // Non-UUID text never hits invoice_id (avoiding 422), uses page_size=200
    seen.length = 0;
    await user.type(filter, 'RET-');
    expect(filter.getAttribute('aria-invalid')).toBeNull();
    await waitFor(() =>
      expect(seen.some((entry) => entry.pageSize === '200')).toBe(true)
    );
    expect(seen.every((entry) => entry.invoiceId === null)).toBe(true);
    // Debounced: typing 4 chars does not fire 4 separate requests
    expect(seen.length).toBeLessThanOrEqual(2);

    // Valid invoice UUID passes invoice_id with default page_size (25)
    seen.length = 0;
    const id = MOCK_SALES_IDS.INVOICE_DT_PAID;
    await user.clear(filter);
    await user.type(filter, id);
    await waitFor(() =>
      expect(seen.some((e) => e.invoiceId === id)).toBe(true)
    );
    const uuidReq = seen.find((e) => e.invoiceId === id);
    expect(uuidReq?.pageSize).toBe('25');
    expect(screen.getByText(/Search filters the table only/i)).toBeDefined();

    await user.click(screen.getByRole('button', { name: 'Clear search' }));
    expect(document.activeElement).toBe(filter);
    expect(filter).toHaveProperty('value', '');
    await waitFor(() => expect(seen.at(-1)?.invoiceId).toBeNull());
  });

  it('renders SalesReturnsSummaryBar, updated heading copy, and Quick Date Presets synced with returns history & summary', async () => {
    const user = userEvent.setup();
    await signInMockUser(ADMIN_MOCK_USER, 'Cloud', null);

    const summaryRequests: Array<URLSearchParams> = [];
    const returnsRequests: Array<URLSearchParams> = [];

    server.use(
      http.get('*/api/v1/sales-invoices/summary', ({ request }) => {
        summaryRequests.push(new URL(request.url).searchParams);
        return undefined;
      }),
      http.get('*/api/v1/sales-returns', ({ request }) => {
        returnsRequests.push(new URL(request.url).searchParams);
        return undefined;
      })
    );

    renderSalesReturnsApp(['/sales-returns']);

    expect(
      await screen.findByText(
        /by product unit, assign stock dispositions, and settle or inspect cash refunds\./i
      )
    ).toBeDefined();
    expect(await screen.findByLabelText('Sales returns summary')).toBeDefined();
    expect(screen.getByText('Returns Count')).toBeDefined();
    expect(screen.getByText('Total Refunded')).toBeDefined();
    expect(screen.getByText('Pending Refund Returns')).toBeDefined();
    expect(screen.getByText('Pending Refund Amount')).toBeDefined();

    await user.click(screen.getByRole('button', { name: 'Custom Date Range' }));
    await user.click(screen.getByRole('button', { name: 'Clear filters' }));
    expect(
      screen
        .getByRole('button', { name: 'All Time' })
        .getAttribute('aria-pressed')
    ).toBe('true');
    // Quick preset Today syncs identical from_date/to_date to both /sales-returns and /sales-invoices/summary
    summaryRequests.length = 0;
    returnsRequests.length = 0;
    await user.click(screen.getByRole('button', { name: 'Today' }));

    await waitFor(() => {
      const lastSummary = summaryRequests[summaryRequests.length - 1];
      const lastReturns = returnsRequests[returnsRequests.length - 1];
      expect(lastSummary?.get('from_date')).toBeTruthy();
      expect(lastReturns?.get('from_date')).toBe(lastSummary?.get('from_date'));
      expect(lastReturns?.get('to_date')).toBe(lastSummary?.get('to_date'));
    });

    // Manual date edit switches preset indicator to Custom Date Range
    const fromInput = screen.getByLabelText(/^From date$/i);
    expect(screen.getByLabelText(/^To date$/i)).toHaveProperty(
      'max',
      getTodayLocalIsoDate()
    );
    await user.clear(fromInput);
    await user.type(fromInput, '2026-12-01');
    expect(
      screen
        .getByRole('button', { name: 'Custom Date Range' })
        .getAttribute('aria-pressed')
    ).toBe('true');

    // Summary error & Retry
    server.use(
      http.get(
        '*/api/v1/sales-invoices/summary',
        () =>
          HttpResponse.json(
            {
              error: {
                code: 'INTERNAL_SERVER_ERROR',
                message: 'Returns KPI summary failed.',
                details: [],
                trace_id: 'trace-ret-sum-500',
              },
            },
            { status: 500 }
          ),
        { once: true }
      )
    );
    await user.click(screen.getByRole('button', { name: 'All Time' }));
    expect(
      await screen.findByText(/Returns KPI summary failed/i)
    ).toBeDefined();
    await user.click(screen.getByRole('button', { name: /Retry/i }));
    expect(await screen.findByLabelText('Sales returns summary')).toBeDefined();
  });

  it('settles deferred cash refund on BranchLocal from both list row and detail page, and disables with tooltip on Cloud', async () => {
    const user = userEvent.setup();
    await signInMockUser(PHARMACIST_MOCK_USER, 'BranchLocal');

    // Seed two NOT_REFUNDED returns via API so settlement tests stay decoupled from create form markup
    const deferredForList = await createSalesReturn(
      {
        invoice_id: MOCK_SALES_IDS.INVOICE_DT_PAID,
        reason_code: 'DEFERRED_LIST',
        issue_cash_refund: false,
        lines: [
          {
            invoice_line_id: MOCK_SALES_IDS.INVOICE_LINE_DT_2_AUG,
            quantity_base: 7,
            disposition: 'RESTOCK',
          },
        ],
      },
      { idempotencyKey: `settle-list-${crypto.randomUUID()}` }
    );

    const deferredForDetail = await createSalesReturn(
      {
        invoice_id: MOCK_SALES_IDS.INVOICE_DT_PAID,
        reason_code: 'DEFERRED_DETAIL',
        issue_cash_refund: false,
        lines: [
          {
            invoice_line_id: MOCK_SALES_IDS.INVOICE_LINE_DT_2_VIT,
            quantity_base: 1,
            disposition: 'QUARANTINE',
          },
        ],
      },
      { idempotencyKey: `settle-detail-${crypto.randomUUID()}` }
    );

    // 1. Settle from list row on BranchLocal
    renderSalesReturnsApp(['/sales-returns']);
    const listRow = (
      await screen.findByText(deferredForList.return_no)
    ).closest('tr');
    if (!listRow) {
      throw new Error('Expected row for deferred list return');
    }
    expect(within(listRow).getByText('Pending Refund')).toBeDefined();

    // Already refunded return RET-MED-DT-0001 must NOT render Settle Cash Refund
    const refundedRow = screen.getByText('RET-MED-DT-0001').closest('tr');
    if (!refundedRow) {
      throw new Error('Expected row for RET-MED-DT-0001');
    }
    expect(
      within(refundedRow).queryByRole('button', {
        name: /Settle Cash Refund/i,
      })
    ).toBeNull();

    await user.click(
      within(listRow).getByRole('button', { name: /Settle Cash Refund/i })
    );
    expect(await screen.findByRole('dialog')).toBeDefined();
    await user.type(
      screen.getByLabelText(/Note \(optional\)/i),
      'Settled from list'
    );
    await user.click(screen.getByRole('button', { name: /Pay Cash Refund/i }));

    await waitFor(() => {
      expect(screen.queryByRole('dialog')).toBeNull();
      expect(within(listRow).getByText('Refunded')).toBeDefined();
    });

    cleanup();

    // 2. Cloud runtime hides Settle Cash Refund completely on list row & detail page
    await signInMockUser(ADMIN_MOCK_USER, 'Cloud', null);
    renderSalesReturnsApp(['/sales-returns']);

    const cloudRow = (
      await screen.findByText(deferredForDetail.return_no)
    ).closest('tr');
    if (!cloudRow) {
      throw new Error('Expected row for deferred detail return on Cloud');
    }
    expect(
      within(cloudRow).queryByRole('button', {
        name: /Settle Cash Refund/i,
      })
    ).toBeNull();

    // Navigate to detail page on Cloud -> Settle Cash Refund is hidden
    await user.click(
      within(cloudRow).getByRole('link', { name: deferredForDetail.return_no })
    );
    expect(
      await screen.findByRole('heading', { name: deferredForDetail.return_no })
    ).toBeDefined();
    expect(
      screen.queryByRole('button', {
        name: /Settle Cash Refund/i,
      })
    ).toBeNull();

    cleanup();

    // 3. BranchLocal detail page settles deferred cash refund cleanly
    await signInMockUser(PHARMACIST_MOCK_USER, 'BranchLocal');
    renderSalesReturnsApp([`/sales-returns/${deferredForDetail.return_id}`]);

    expect(
      await screen.findByRole('heading', { name: deferredForDetail.return_no })
    ).toBeDefined();
    const detailButtons = screen.getAllByRole('button', {
      name: /Settle Cash Refund/i,
    });
    expect(detailButtons).toHaveLength(1);
    await user.click(detailButtons[0]);

    expect(await screen.findByRole('dialog')).toBeDefined();
    await user.click(screen.getByRole('button', { name: /Pay Cash Refund/i }));

    await waitFor(() => {
      expect(screen.queryByRole('dialog')).toBeNull();
      expect(screen.getAllByText('Refunded').length).toBeGreaterThanOrEqual(2);
    });
    expect(screen.getByText('Cash')).toBeDefined();
    expect(
      screen.queryByRole('button', { name: /Settle Cash Refund/i })
    ).toBeNull();
  });
});

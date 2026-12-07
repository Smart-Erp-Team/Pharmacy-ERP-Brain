// @vitest-environment jsdom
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
import { getSalesReturnById, listSalesReturns } from '../api/salesReturnsApi';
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
  it('allows Pharmacist (return:write without sales:write) to create a partial return in quantity_base from ?invoiceId without calling /employees, then navigates to detail view', async () => {
    const user = userEvent.setup();
    const pharmacist = await signInMockUser(
      PHARMACIST_MOCK_USER,
      'BranchLocal'
    );
    expect(pharmacist.scopes).toContain('return:write');
    expect(pharmacist.scopes).not.toContain('sales:write');

    const requestedUrls: string[] = [];
    const listener = ({ request }: { request: Request }) => {
      requestedUrls.push(request.url);
    };
    server.events.on('request:start', listener);

    renderSalesReturnsApp([
      `/sales-returns?invoiceId=${MOCK_SALES_IDS.INVOICE_DT_PAID}`,
    ]);

    const reasonInput = await screen.findByLabelText(/Reason code/i);
    expect(screen.getByText(/INV-MED-DT-0002/)).toBeDefined();
    expect(screen.getByText(/^Sold: 2 BOX \(28 base units\)/i)).toBeDefined();

    await waitFor(() => {
      expect(document.activeElement).toBe(reasonInput);
    });

    await user.type(reasonInput, 'PATIENT_PARTIAL');
    const qtyInput = screen.getByLabelText(/Quantity \(base units\)/i);
    await user.type(qtyInput, '14');
    await user.click(
      screen.getByRole('button', { name: /Post sales return/i })
    );

    expect(
      await screen.findByRole('heading', { name: /RET-MED-DT-/i })
    ).toBeDefined();
    expect(screen.getByText('PATIENT_PARTIAL')).toBeDefined();
    expect(screen.getByText('14 base units')).toBeDefined();
    expect(screen.getByText('RESTOCK')).toBeDefined();
    expect(screen.getByText('SALES_RETURN_IN')).toBeDefined();
    expect(screen.getAllByText('138.00').length).toBeGreaterThanOrEqual(1);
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
    await user.type(
      await screen.findByLabelText(/Reason code/i),
      'RETURN_RECOVERY'
    );
    await user.type(screen.getByLabelText(/Quantity \(base units\)/i), '7');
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
    expect(detail.stock_movements).toHaveLength(1);
  });

  it('supports RESTOCK, QUARANTINE, and SCRAP dispositions and renders SALES_RETURN_IN + SCRAP_OUT movements on the detail page', async () => {
    const user = userEvent.setup();
    await signInMockUser(PHARMACIST_MOCK_USER, 'BranchLocal');

    renderSalesReturnsApp([
      `/sales-returns?invoiceId=${MOCK_SALES_IDS.INVOICE_DT_PAID}`,
    ]);

    const reasonInput = await screen.findByLabelText(/Reason code/i);
    await user.type(reasonInput, 'MIXED_DISPOSITIONS');

    // Line 1: Augmentin -> 7 base units RESTOCK
    const line1 = screen.getByRole('group', { name: 'Return line 1' });
    await user.type(
      within(line1).getByLabelText(/Quantity \(base units\)/i),
      '7'
    );
    await user.selectOptions(
      within(line1).getByLabelText(/Disposition/i),
      'RESTOCK'
    );

    // Line 2: Vitamin D3 -> 1 base unit QUARANTINE
    await user.click(screen.getByRole('button', { name: /Add return line/i }));
    const line2 = screen.getByRole('group', { name: 'Return line 2' });
    await user.type(
      within(line2).getByLabelText(/Quantity \(base units\)/i),
      '1'
    );
    await user.selectOptions(
      within(line2).getByLabelText(/Disposition/i),
      'QUARANTINE'
    );

    // Line 3: Vitamin D3 -> 1 base unit SCRAP
    await user.click(screen.getByRole('button', { name: /Add return line/i }));
    const line3 = screen.getByRole('group', { name: 'Return line 3' });
    await user.selectOptions(
      within(line3).getByLabelText(/Invoice line/i),
      MOCK_SALES_IDS.INVOICE_LINE_DT_2_VIT
    );
    await user.type(
      within(line3).getByLabelText(/Quantity \(base units\)/i),
      '1'
    );
    await user.selectOptions(
      within(line3).getByLabelText(/Disposition/i),
      'SCRAP'
    );

    await user.click(
      screen.getByRole('button', { name: /Post sales return/i })
    );

    expect(
      await screen.findByRole('heading', { name: /RET-MED-DT-/i })
    ).toBeDefined();
    expect(screen.getByText('RESTOCK')).toBeDefined();
    expect(screen.getByText('QUARANTINE')).toBeDefined();
    expect(screen.getByText('SCRAP')).toBeDefined();
    expect(screen.getByText('SALES_RETURN_IN')).toBeDefined();
    expect(screen.getByText('SCRAP_OUT')).toBeDefined();
    expect(screen.getByText(/Dual scrap ledger posting/i)).toBeDefined();
    expect(screen.getByText('CASH')).toBeDefined();
  });

  it('handles issue_cash_refund: false in both the create form and detail view', async () => {
    const user = userEvent.setup();
    await signInMockUser(PHARMACIST_MOCK_USER, 'BranchLocal');

    renderSalesReturnsApp([
      `/sales-returns?invoiceId=${MOCK_SALES_IDS.INVOICE_DT_PAID}`,
    ]);

    const reasonInput = await screen.findByLabelText(/Reason code/i);
    await user.type(reasonInput, 'NO_REFUND_QUARANTINE');
    await user.type(screen.getByLabelText(/Quantity \(base units\)/i), '14');
    await user.selectOptions(
      screen.getByLabelText(/Disposition/i),
      'QUARANTINE'
    );

    const refundToggle = screen.getByRole('switch', {
      name: /Issue cash refund/i,
    });
    expect(refundToggle.getAttribute('aria-checked')).toBe('true');
    await user.click(refundToggle);
    expect(refundToggle.getAttribute('aria-checked')).toBe('false');
    expect(screen.getByText('No cash refund will be issued')).toBeDefined();

    await user.click(
      screen.getByRole('button', { name: /Post sales return/i })
    );

    expect(
      await screen.findByRole('heading', { name: /RET-MED-DT-/i })
    ).toBeDefined();
    expect(screen.getAllByText('NOT_REFUNDED').length).toBeGreaterThanOrEqual(
      1
    );
    expect(screen.getByText('No cash refund issued')).toBeDefined();
    expect(screen.getByText('SALES_RETURN_IN')).toBeDefined();
  });

  it('maps server 422 field errors (lines[0].quantity_base), 14-day window alert, and 403 approver errors', async () => {
    const user = userEvent.setup();
    await signInMockUser(PHARMACIST_MOCK_USER, 'BranchLocal');

    // 1. Over-returning remaining qty on INVOICE_DT_PARTIAL_RETURN -> lines[0].quantity_base inline error
    renderSalesReturnsApp([
      `/sales-returns?invoiceId=${MOCK_SALES_IDS.INVOICE_DT_PARTIAL_RETURN}`,
    ]);

    await user.type(
      await screen.findByLabelText(/Reason code/i),
      'OVER_RETURN_CHECK'
    );
    await user.type(screen.getByLabelText(/Quantity \(base units\)/i), '20');
    await user.click(
      screen.getByRole('button', { name: /Post sales return/i })
    );

    expect(
      await screen.findByText(/exceeds remaining returnable quantity \(14\)/i)
    ).toBeDefined();

    // 2. Ineligible approver -> 403 maps onto approved_by_employee_id + top-level alert
    await user.clear(screen.getByLabelText(/Quantity \(base units\)/i));
    await user.type(screen.getByLabelText(/Quantity \(base units\)/i), '14');
    await user.type(
      screen.getByLabelText(/Approved by employee ID/i),
      MOCK_SALES_EMPLOYEE_IDS.INACTIVE_SALMA
    );
    await user.click(
      screen.getByRole('button', { name: /Post sales return/i })
    );

    expect(
      await screen.findByText(
        /Approver must be an active Admin or Pharmacist authorized for the invoice branch/i
      )
    ).toBeDefined();

    cleanup();

    // 3. Expired 14-day return window -> top-level danger alert
    renderSalesReturnsApp([
      `/sales-returns?invoiceId=${MOCK_SALES_IDS.INVOICE_DT_EXPIRED_WINDOW}`,
    ]);

    await user.type(
      await screen.findByLabelText(/Reason code/i),
      'LATE_RETURN'
    );
    await user.type(screen.getByLabelText(/Quantity \(base units\)/i), '1');
    await user.click(
      screen.getByRole('button', { name: /Post sales return/i })
    );

    expect(
      await screen.findByText(/outside the 14-day return window/i)
    ).toBeDefined();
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

    expect(await screen.findByLabelText(/Reason code/i)).toBeDefined();
    expect(screen.getByText(/^Sold: 2 BOX \(28 base units\)/i)).toBeDefined();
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
        const rows = downtownInvoices
          .concat(alex)
          .filter((item) => item.branch_id === branch);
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
    act(() => useAuthStore.setState({ activeBranchId: alex.branch_id }));
    await screen.findByRole('row', {
      name: new RegExp(alex.invoice_no + '.*Select invoice'),
    });
    expect(picker().queryByText(downtown.invoice_no)).toBeNull();
    expect(requests).toContain(`${alex.branch_id}/1/25`);
    expect(requests).not.toContain(`${alex.branch_id}/2/25`);
    act(() => useAuthStore.setState({ activeBranchId: downtown.branch_id }));
    await screen.findByText('INV-NEW-25');
    await user.click(picker().getByRole('button', { name: 'Next page' }));
    const row = await screen.findByRole('row', {
      name: new RegExp(downtown.invoice_no),
    });
    await user.click(
      within(row).getByRole('button', { name: /Select invoice/i })
    );
    expect(await screen.findByLabelText(/Reason code/i)).toBeDefined();
    expect(screen.getByText(/^Sold: 2 BOX \(28 base units\)/i)).toBeDefined();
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
    expect(screen.getByText('Read-only mode')).toBeDefined();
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
    expect(screen.getByText('SALES_RETURN_IN')).toBeDefined();
    expect(screen.getByText('SCRAP_OUT')).toBeDefined();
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
  });

  it('renders FORBIDDEN_BRANCH and NOT_FOUND errors with retry on SalesReturnDetailPage', async () => {
    await signInMockUser(PHARMACIST_MOCK_USER, 'BranchLocal');

    // Downtown-only Pharmacist opening an Alexandria return -> 403 FORBIDDEN_BRANCH
    renderSalesReturnsApp([
      `/sales-returns/${MOCK_SALES_IDS.RETURN_ALX_SCRAP}`,
    ]);
    expect(
      await screen.findByText(/not authorized to access this branch/i)
    ).toBeDefined();
    expect(screen.getByRole('button', { name: /Retry/i })).toBeDefined();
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
    expect(await screen.findByText(/Record not found/i)).toBeDefined();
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
      act(() =>
        useAuthStore.setState({ activeBranchId: MOCK_BRANCH_IDS.ALEXANDRIA })
      );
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
});

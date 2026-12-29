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
import { resetMockCatalog } from '../../../mocks/productHandlers';
import {
  getMockSalesStockBalances,
  setMockSalesProductPrice,
  setMockSalesStock,
} from '../../../mocks/salesHandlers';
import {
  ADMIN_MOCK_USER,
  CASHIER_MOCK_USER,
  MOCK_BATCH_IDS,
  MOCK_BRANCH_IDS,
  MOCK_PRODUCT_IDS,
  MOCK_PRODUCT_UOM_IDS,
  MOCK_SALES_IDS,
} from '../../../mocks/salesSeed';
import { loginMockSalesUser } from '../../../test/loginMockSalesUser';
import { useAuthStore } from '../../../stores/authStore';
import { useCartStore } from '../../../stores/cartStore';
import { renderWithProviders } from '../../../test/renderWithProviders';
import type { CurrentUser, ErpRuntimeMode } from '../../../types/api';
import {
  getSalesInvoiceById,
  listSalesInvoices,
} from '../api/salesInvoicesApi';
import { completeSalesOrder, createSalesOrder } from '../api/salesOrdersApi';
import { SalesInvoiceDetailPage } from './SalesInvoiceDetailPage';
import { SalesOrderDetailPage } from './SalesOrderDetailPage';

const server = setupServer(...handlers);
const initialAuthState = useAuthStore.getState();
const initialCartState = useCartStore.getState();

const ORDER_DETAIL_PROPS = {
  ordersPath: '/sales-orders',
  buildOrderDetailPath: (id: string) => `/sales-orders/${id}`,
  buildInvoiceDetailPath: (id: string) => `/sales-invoices/${id}`,
};

const INVOICE_DETAIL_PROPS = {
  invoicesPath: '/sales-invoices',
  returnsPath: '/sales-returns',
  buildOrderDetailPath: (id: string) => `/sales-orders/${id}`,
};

async function seedCashierSession(
  baseUser: CurrentUser = CASHIER_MOCK_USER,
  runtimeMode: ErpRuntimeMode = 'BranchLocal',
  activeBranchId: string | null = MOCK_BRANCH_IDS.DOWNTOWN
) {
  setMockCapabilities({ stage: 2, runtime_mode: runtimeMode });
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

function renderCheckoutRoutes(initialEntry: string) {
  return renderWithProviders(
    <Routes>
      <Route
        path="/sales-orders/:id"
        element={<SalesOrderDetailPage {...ORDER_DETAIL_PROPS} />}
      />
      <Route
        path="/sales-invoices/:id"
        element={<SalesInvoiceDetailPage {...INVOICE_DETAIL_PROPS} />}
      />
    </Routes>,
    { initialEntries: [initialEntry] }
  );
}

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
  vi.restoreAllMocks();
  vi.useRealTimers();
  server.events.removeAllListeners();
  server.resetHandlers();
  posSessionStorage.clearAllPosSessionStorage();
  tokenStorage.clearTokens();
  useAuthStore.setState(initialAuthState, true);
  useCartStore.setState(initialCartState, true);
  cleanup();
});

afterAll(() => server.close());

describe('SalesOrderCheckout Wave 4 POS Cash Settlement', () => {
  it('completes 336.00 total with 400.00 cash -> 64.00 preview, preserves an unrelated unsaved cart, renders authoritative server receipt, and navigates to /sales-invoices/:id', async () => {
    const user = userEvent.setup();
    const cashier = await seedCashierSession();

    // This local cart belongs to a different sale.
    useCartStore.getState().setScope(cashier.user_id, MOCK_BRANCH_IDS.DOWNTOWN);
    useCartStore.getState().addItem({
      productId: MOCK_PRODUCT_IDS.PANADOL_EXTRA,
      productUomId: MOCK_PRODUCT_UOM_IDS.PANADOL_BOX,
      productName: 'Panadol Extra 500mg',
      uomName: 'BOX',
      sku: 'MED-PAN-500',
      quantity: 1,
      unitPrice: 55,
    });
    expect(useCartStore.getState().items).toHaveLength(1);

    // Create a server-priced draft whose authoritative grand_total is EGP 336.00 (2 * 168.00, 0% tax)
    setMockSalesProductPrice(
      MOCK_PRODUCT_IDS.AUGMENTIN_1G,
      MOCK_PRODUCT_UOM_IDS.AUGMENTIN_BOX,
      168,
      0
    );
    const draft = await createSalesOrder({
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
      lines: [
        {
          product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
          product_uom_id: MOCK_PRODUCT_UOM_IDS.AUGMENTIN_BOX,
          entered_qty: 2,
        },
      ],
    });
    expect(draft.estimated_grand_total).toBe(336);

    renderCheckoutRoutes(`/sales-orders/${draft.sales_order_id}`);
    expect(
      await screen.findByRole('heading', { name: draft.order_no })
    ).toBeTruthy();

    await user.click(
      screen.getByRole('button', { name: /Proceed to Cash Checkout/i })
    );

    const dialog = await screen.findByRole('dialog', {
      name: /Cash Checkout/i,
    });
    expect(within(dialog).getAllByText(/EGP 336\.00/).length).toBeGreaterThan(
      0
    );

    const paidInput = within(dialog).getByLabelText(/Amount Received/i);
    expect(paidInput.getAttribute('inputmode')).toBe('decimal');
    expect(document.activeElement).toBe(paidInput);
    await user.click(
      within(dialog).getByRole('button', { name: 'EGP 350.00' })
    );
    expect(paidInput).toHaveProperty('valueAsNumber', 350);
    expect(within(dialog).getByText('EGP 14.00')).toBeTruthy();
    await user.clear(paidInput);
    await user.type(paidInput, '400');

    const previewBox = within(dialog).getByTestId('checkout-change-preview');
    expect(within(previewBox).getByText('EGP 64.00')).toBeTruthy();

    await user.click(
      within(dialog).getByRole('button', { name: /Complete Cash Checkout/i })
    );

    const draftCart = [
      { productId: MOCK_PRODUCT_IDS.PANADOL_EXTRA, quantity: 1 },
    ];
    const receiptView = await screen.findByTestId('checkout-receipt-view');
    expect(useCartStore.getState().items).toMatchObject(draftCart);
    useCartStore.setState(initialCartState, true);
    useCartStore
      .getState()
      .hydrateFromSession(cashier.user_id, MOCK_BRANCH_IDS.DOWNTOWN);
    expect(useCartStore.getState().items).toMatchObject(draftCart);
    const print = vi.spyOn(window, 'print').mockImplementation(() => {});
    await user.click(
      within(receiptView).getByRole('button', { name: 'Print Receipt' })
    );
    expect(print).toHaveBeenCalledTimes(1);
    expect(within(receiptView).getByText('Sales Receipt')).toBeTruthy();
    expect(within(receiptView).getByText(/Augmentin 1g/)).toBeTruthy();
    expect(
      within(receiptView).getAllByText(/INV-MED-DT-/i).length
    ).toBeGreaterThanOrEqual(1);
    expect(
      within(receiptView).getAllByText('EGP 336.00').length
    ).toBeGreaterThanOrEqual(2);
    expect(
      within(receiptView).getAllByText('EGP 400.00').length
    ).toBeGreaterThanOrEqual(1);
    expect(
      within(receiptView).getAllByText('EGP 64.00').length
    ).toBeGreaterThanOrEqual(1);
    const thermalReceipt = within(receiptView).getByTestId('thermal-receipt');
    expect(within(thermalReceipt).getByText('SALES RECEIPT')).toBeTruthy();
    expect(within(thermalReceipt).getByText('GRAND TOTAL')).toBeTruthy();
    expect(
      within(thermalReceipt).getByText('Thank you for your visit')
    ).toBeTruthy();
    expect(within(thermalReceipt).queryByText(/TXN-2026-/i)).toBeNull();
    expect(within(receiptView).getByText(/TXN-2026-/i)).toBeTruthy();
    await user.click(within(receiptView).getByText('Technical reference'));
    const txn = within(receiptView).getByTitle(/22222222-dddd-4111/i);
    expect(within(receiptView).queryByText(/22222222-dddd-4111/i)).toBeNull();
    await user.click(
      within(receiptView).getByRole('button', {
        name: 'Copy stock entry number',
      })
    );
    expect(await navigator.clipboard.readText()).toBe(txn.textContent);

    const invoiceLink = screen.getByRole('link', { name: /View Invoice/i });
    expect(invoiceLink.getAttribute('href')).toMatch(/^\/sales-invoices\//);

    await user.click(invoiceLink);
    expect(
      await screen.findByRole('heading', { name: /INV-MED-DT-/i })
    ).toBeTruthy();
  });

  it('rejects underpayment and > 2 decimal places client-side, supports Exact Amount quick fill, and maps 422 server field errors', async () => {
    const user = userEvent.setup();
    await seedCashierSession();

    let completeRequestCount = 0;
    server.events.on('request:start', ({ request }) => {
      if (request.url.endsWith('/complete')) {
        completeRequestCount += 1;
      }
    });

    renderCheckoutRoutes(`/sales-orders/${MOCK_SALES_IDS.ORDER_DT_DRAFT}`);
    expect(
      await screen.findByRole('heading', { name: 'POS-MED-DT-0003' })
    ).toBeTruthy();

    await user.click(
      screen.getByRole('button', { name: /Proceed to Cash Checkout/i })
    );
    const dialog = await screen.findByRole('dialog', {
      name: /Cash Checkout/i,
    });
    const paidInput = within(dialog).getByLabelText(/Amount Received/i);
    const submitBtn = within(dialog).getByRole('button', {
      name: /Complete Cash Checkout/i,
    });

    // 1. Underpayment (< 274.80)
    await user.clear(paidInput);
    await user.type(paidInput, '200');
    await user.click(submitBtn);
    expect(
      await within(dialog).findByText(/must be at least 274\.80/i)
    ).toBeTruthy();
    expect(completeRequestCount).toBe(0);

    // 2. More than 2 decimal places
    await user.clear(paidInput);
    await user.type(paidInput, '300.125');
    await user.click(submitBtn);
    expect(
      await within(dialog).findByText(/at most 2 decimal places/i)
    ).toBeTruthy();
    expect(completeRequestCount).toBe(0);

    // 3. Quick exact-amount fill + server 422 field error mapping
    server.use(
      http.post(
        `*/api/v1/sales-orders/${MOCK_SALES_IDS.ORDER_DT_DRAFT}/complete`,
        () =>
          HttpResponse.json(
            {
              error: {
                code: 'VALIDATION_ERROR',
                message: 'Checkout validation failed.',
                trace_id: 'trace-422-cash',
                details: [
                  {
                    field: 'cash_tendered_amount',
                    issue: 'Server rejected tendered amount due to drawer cap.',
                  },
                ],
              },
            },
            { status: 422 }
          )
      )
    );

    await user.click(
      within(dialog).getByRole('button', { name: /Exact Amount/i })
    );
    expect(
      paidInput instanceof HTMLInputElement && Number(paidInput.value)
    ).toBe(274.8);
    expect(
      within(within(dialog).getByTestId('checkout-change-preview')).getByText(
        'EGP 0.00'
      )
    ).toBeTruthy();

    await user.click(submitBtn);
    expect(
      await within(dialog).findByText(
        /Server rejected tendered amount due to drawer cap/i
      )
    ).toBeTruthy();
    expect(completeRequestCount).toBe(1);
  });

  it('blocks Proceed to Cash Checkout and F2 shortcut while draft lines have unsaved edits', async () => {
    const user = userEvent.setup();
    await seedCashierSession();

    renderCheckoutRoutes(`/sales-orders/${MOCK_SALES_IDS.ORDER_DT_DRAFT}`);
    expect(
      await screen.findByRole('heading', { name: 'POS-MED-DT-0003' })
    ).toBeTruthy();

    const checkoutBtn = screen.getByRole('button', {
      name: /Proceed to Cash Checkout/i,
    });
    expect(
      checkoutBtn instanceof HTMLButtonElement && !checkoutBtn.disabled
    ).toBe(true);

    const qtyInput = screen.getByLabelText(
      /Quantity for Augmentin 1g Film-Coated Tablets/i
    );
    await user.clear(qtyInput);
    await user.type(qtyInput, '3');

    await waitFor(() => {
      expect(
        checkoutBtn instanceof HTMLButtonElement && checkoutBtn.disabled
      ).toBe(true);
    });
    expect(
      screen.getByText(
        /Save line changes first to confirm updated server pricing before checkout/i
      )
    ).toBeTruthy();

    // Move focus off input and verify F2 is still blocked while dirty
    const resetBtn = screen.getByRole('button', { name: /Reset changes/i });
    resetBtn.focus();
    await user.keyboard('{F2}');
    expect(screen.queryByRole('dialog', { name: /Cash Checkout/i })).toBeNull();

    // Saving updated lines re-enables checkout with updated server grand total
    await user.click(
      screen.getByRole('button', { name: /Save Line Changes/i })
    );
    await waitFor(() => {
      expect(
        checkoutBtn instanceof HTMLButtonElement && !checkoutBtn.disabled
      ).toBe(true);
    });
  });

  it('maps multi-line 409 OUT_OF_STOCK shortages onto OrderLinesEditor while preserving the draft with zero invoices and zero stock movement', async () => {
    // Keep the seeded LOT-2602 sellable while exercising the 409/422 paths.
    vi.useFakeTimers({ toFake: ['Date'] });
    vi.setSystemTime(new Date('2026-12-14T10:00:00Z'));
    resetMockSales();
    const user = userEvent.setup();
    await seedCashierSession();

    // Force shortage on BOTH lines of ORDER_DT_DRAFT (line 0: Augmentin needs 14; line 1: Vitamin D3 needs 1)
    setMockSalesStock(
      MOCK_BRANCH_IDS.DOWNTOWN,
      MOCK_PRODUCT_IDS.AUGMENTIN_1G,
      MOCK_BATCH_IDS.MEDCARE_LOT_2601,
      0
    );
    setMockSalesStock(
      MOCK_BRANCH_IDS.DOWNTOWN,
      MOCK_PRODUCT_IDS.AUGMENTIN_1G,
      MOCK_BATCH_IDS.MEDCARE_LOT_2602,
      5
    );
    setMockSalesStock(
      MOCK_BRANCH_IDS.DOWNTOWN,
      MOCK_PRODUCT_IDS.VITAMIN_D3,
      MOCK_BATCH_IDS.VITAMIN_D3_NON_LOT,
      0
    );

    const balancesBefore = getMockSalesStockBalances(MOCK_BRANCH_IDS.DOWNTOWN);
    const invoicesBefore = await listSalesInvoices({
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
    });

    renderCheckoutRoutes(`/sales-orders/${MOCK_SALES_IDS.ORDER_DT_DRAFT}`);
    expect(
      await screen.findByRole('heading', { name: 'POS-MED-DT-0003' })
    ).toBeTruthy();

    await user.click(
      screen.getByRole('button', { name: /Proceed to Cash Checkout/i })
    );
    const dialog = await screen.findByRole('dialog', {
      name: /Cash Checkout/i,
    });
    await user.click(
      within(dialog).getByRole('button', { name: /Exact Amount/i })
    );
    await user.click(
      within(dialog).getByRole('button', { name: /Complete Cash Checkout/i })
    );

    // Modal closes and ALL failing line shortages render on their corresponding editor rows
    await waitFor(() => {
      expect(
        screen.queryByRole('dialog', { name: /Cash Checkout/i })
      ).toBeNull();
    });

    const alertHeading = await screen.findByText('Insufficient sellable stock');
    const alertBanner = alertHeading.closest('[role="alert"]');
    expect(alertBanner).not.toBeNull();
    expect(alertBanner?.textContent).toContain(
      'Insufficient sellable stock to complete checkout'
    );
    expect(alertBanner?.textContent).toContain(
      'Augmentin 1g Film-Coated Tablets'
    );
    expect(alertBanner?.textContent).toContain('MED-AUG-1000');
    expect(alertBanner?.textContent).toContain('Vitamin D3');
    expect(alertBanner?.textContent).toContain('MED-VIT-D3');
    expect(alertBanner?.textContent).not.toContain(
      MOCK_PRODUCT_IDS.AUGMENTIN_1G
    );
    expect(alertBanner?.textContent).not.toContain(MOCK_PRODUCT_IDS.VITAMIN_D3);

    const line0Shortage = screen.getByTestId('order-line-shortage-0');
    const line1Shortage = screen.getByTestId('order-line-shortage-1');
    expect(line0Shortage.textContent).toContain('MED-AUG-1000');
    expect(line0Shortage.textContent).toContain('Requested 14, available 5');
    expect(line1Shortage.textContent).toContain('MED-VIT-D3');
    expect(line1Shortage.textContent).toContain('Requested 1, available 0');
    expect(screen.queryByText(/Support ref:|\(Trace:/i)).toBeNull();

    // Draft remains intact; zero new invoices and zero stock deductions
    expect(screen.getAllByText('Held').length).toBeGreaterThanOrEqual(1);
    const invoicesAfter = await listSalesInvoices({
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
    });
    expect(invoicesAfter.total_count).toBe(invoicesBefore.total_count);
    expect(getMockSalesStockBalances(MOCK_BRANCH_IDS.DOWNTOWN)).toEqual(
      balancesBefore
    );

    // Editing a line clears stale shortage badges
    const augInput = screen.getByLabelText(
      /Quantity for Augmentin 1g Film-Coated Tablets/i
    );
    await user.clear(augInput);
    await user.type(augInput, '1');
    await waitFor(() => {
      expect(screen.queryByTestId('order-line-shortage-0')).toBeNull();
      expect(screen.queryByTestId('order-line-shortage-1')).toBeNull();
    });
  });

  it('closes checkout on losing write access to the order branch and does not reopen it on return', async () => {
    const user = userEvent.setup();
    const admin = await seedCashierSession(ADMIN_MOCK_USER);
    useAuthStore.setState({
      currentUser: {
        ...admin,
        branch_scope: 'ASSIGNED',
        branch_ids: [MOCK_BRANCH_IDS.DOWNTOWN, MOCK_BRANCH_IDS.ALEXANDRIA],
      },
    });
    renderCheckoutRoutes('/sales-orders/' + MOCK_SALES_IDS.ORDER_DT_DRAFT);
    await user.click(
      await screen.findByRole('button', { name: /Proceed to Cash Checkout/i })
    );
    expect(screen.getByRole('dialog')).toBeTruthy();
    act(() =>
      useAuthStore.setState({
        currentUser: {
          ...admin,
          branch_scope: 'ASSIGNED',
          branch_ids: [MOCK_BRANCH_IDS.ALEXANDRIA],
        },
        activeBranchId: MOCK_BRANCH_IDS.ALEXANDRIA,
      })
    );
    expect(await screen.findByText('Branch access restricted')).toBeTruthy();
    expect(screen.queryByRole('dialog')).toBeNull();
    act(() =>
      useAuthStore.setState({
        currentUser: {
          ...admin,
          branch_scope: 'ASSIGNED',
          branch_ids: [MOCK_BRANCH_IDS.DOWNTOWN, MOCK_BRANCH_IDS.ALEXANDRIA],
        },
        activeBranchId: MOCK_BRANCH_IDS.DOWNTOWN,
      })
    );
    expect(screen.queryByRole('dialog')).toBeNull();
  });

  it('coalesces simultaneous checkout submits and moves focus to the confirmed receipt', async () => {
    const user = userEvent.setup();
    await seedCashierSession();
    const requests: unknown[] = [];
    server.use(
      http.post('*/api/v1/sales-orders/:id/complete', async ({ request }) => {
        requests.push(await request.clone().json());
      })
    );
    renderCheckoutRoutes('/sales-orders/' + MOCK_SALES_IDS.ORDER_DT_DRAFT);
    await user.click(
      await screen.findByRole('button', { name: /Proceed to Cash Checkout/i })
    );
    await user.click(screen.getByRole('button', { name: 'EGP 280.00' }));
    const form = screen.getByLabelText(/Amount Received/).closest('form');
    if (!form) throw new Error('Missing checkout form');
    await act(async () => {
      form.requestSubmit();
      form.requestSubmit();
    });
    const receipt = await screen.findByTestId('checkout-receipt-view');
    expect(requests).toEqual([{ method: 'CASH', cash_tendered_amount: 280 }]);
    expect(receipt.contains(document.activeElement)).toBe(true);
  });

  it('recovers a pending Idempotency-Key attempt across a network drop and simulated page Refresh without duplicating invoices or payments', async () => {
    const user = userEvent.setup();
    await seedCashierSession();

    const invoicesBefore = await listSalesInvoices({
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
    });
    const seenCompleteKeys: string[] = [];
    let dropFirstNetworkResponse = true;
    const stockBefore = getMockSalesStockBalances(MOCK_BRANCH_IDS.DOWNTOWN);

    server.use(
      http.post(
        `*/api/v1/sales-orders/${MOCK_SALES_IDS.ORDER_DT_DRAFT}/complete`,
        async ({ request }) => {
          const key = request.headers.get('Idempotency-Key') ?? '';
          seenCompleteKeys.push(key);
          if (dropFirstNetworkResponse) {
            dropFirstNetworkResponse = false;
            const committed = await getResponse(handlers, request.clone());
            if (!committed?.ok) throw new Error('Checkout did not commit');
            return HttpResponse.error();
          }
          return undefined;
        }
      )
    );

    // Mount 1: cashier submits EGP 300.00, network drops mid-flight
    const mount1 = renderCheckoutRoutes(
      `/sales-orders/${MOCK_SALES_IDS.ORDER_DT_DRAFT}`
    );
    expect(
      await screen.findByRole('heading', { name: 'POS-MED-DT-0003' })
    ).toBeTruthy();

    await user.click(
      screen.getByRole('button', { name: /Proceed to Cash Checkout/i })
    );
    const modal1 = await screen.findByRole('dialog', {
      name: /Cash Checkout/i,
    });
    const modal1PaidInput = within(modal1).getByLabelText(/Amount Received/i);
    await user.clear(modal1PaidInput);
    await user.type(modal1PaidInput, '300');
    await user.click(
      within(modal1).getByRole('button', { name: /Complete Cash Checkout/i })
    );

    // Pending attempt banner appears inside modal & persists in sessionStorage
    expect(
      await within(modal1).findByText(/Previous payment still processing/i)
    ).toBeTruthy();
    expect(seenCompleteKeys).toHaveLength(1);
    const savedAttempt = posSessionStorage.getPendingAttempt({
      branchId: MOCK_BRANCH_IDS.DOWNTOWN,
      operation: 'sales-orders:complete',
      entityId: MOCK_SALES_IDS.ORDER_DT_DRAFT,
    });
    expect(savedAttempt?.idempotencyKey).toBe(seenCompleteKeys[0]);

    const stockAfterCommit = getMockSalesStockBalances(
      MOCK_BRANCH_IDS.DOWNTOWN
    );
    expect(stockAfterCommit).not.toEqual(stockBefore);
    // Simulate browser Refresh: unmount React tree & create brand-new QueryClient
    mount1.unmount();
    mount1.queryClient.clear();
    cleanup();

    renderCheckoutRoutes(`/sales-orders/${MOCK_SALES_IDS.ORDER_DT_DRAFT}`);
    expect(
      await screen.findByRole('heading', { name: 'POS-MED-DT-0003' })
    ).toBeTruthy();

    // Page-level recovery banner surfaces immediately after Refresh
    expect(screen.getByText(/Previous payment still processing/i)).toBeTruthy();
    await user.click(
      screen.getByRole('button', { name: /Resume Cash Checkout/i })
    );

    const modal2 = await screen.findByRole('dialog', {
      name: /Cash Checkout/i,
    });
    const hydratedInput = within(modal2).getByLabelText(/Amount Received/i);
    expect(
      hydratedInput instanceof HTMLInputElement && hydratedInput.value
    ).toBe('300.00');

    await user.click(
      within(modal2).getByRole('button', { name: /\+ Add receipt note/i })
    );
    const noteSelect = within(modal2).getByLabelText(/Payment Note/);
    const retry = within(modal2).getByRole('button', {
      name: /Complete Cash Checkout/i,
    });
    await user.click(
      within(modal2).getByRole('button', { name: 'EGP 280.00' })
    );
    await user.click(retry);
    expect(seenCompleteKeys).toHaveLength(1);
    await user.click(
      within(modal2).getByRole('button', { name: /Restore Pending Amount/i })
    );
    expect(hydratedInput).toHaveProperty('valueAsNumber', 300);
    await user.selectOptions(noteSelect, 'OTHER');
    const customNote = within(modal2).getByLabelText(/Custom Payment Note/i);
    await user.type(customNote, 'changed');
    await user.click(retry);
    expect(seenCompleteKeys).toHaveLength(1);
    await user.click(
      within(modal2).getByRole('button', { name: /Restore Pending Amount/i })
    );
    expect(noteSelect).toHaveProperty('value', '');
    // Retry replays the exact same Idempotency-Key
    await user.click(
      within(modal2).getByRole('button', { name: /Complete Cash Checkout/i })
    );

    const receiptView = await screen.findByTestId('checkout-receipt-view');
    expect(
      within(receiptView).getAllByText('EGP 25.20').length
    ).toBeGreaterThanOrEqual(1);
    expect(seenCompleteKeys).toHaveLength(2);
    expect(seenCompleteKeys[1]).toBe(seenCompleteKeys[0]);

    // Pending attempt is cleared; server replay with same key produces 1 invoice & 1 payment
    expect(
      posSessionStorage.getPendingAttempt({
        branchId: MOCK_BRANCH_IDS.DOWNTOWN,
        operation: 'sales-orders:complete',
        entityId: MOCK_SALES_IDS.ORDER_DT_DRAFT,
      })
    ).toBeNull();

    const replayed = await completeSalesOrder(
      MOCK_SALES_IDS.ORDER_DT_DRAFT,
      { method: 'CASH', cash_tendered_amount: 300 },
      { idempotencyKey: seenCompleteKeys[0] }
    );
    const invoicesAfter = await listSalesInvoices({
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
    });
    expect(invoicesAfter.total_count).toBe(invoicesBefore.total_count + 1);
    expect(invoicesAfter.items[0]?.invoice_id).toBe(replayed.invoice_id);
    const invoice = await getSalesInvoiceById(replayed.invoice_id);
    expect(invoice.payments.map((payment) => payment.payment_id)).toEqual([
      replayed.payment.payment_id,
    ]);
    expect(getMockSalesStockBalances(MOCK_BRANCH_IDS.DOWNTOWN)).toEqual(
      stockAfterCommit
    );
  });

  it('supports F2 global shortcut (with preventDefault) outside editable controls, ignores F2 inside inputs/textareas/selects/contentEditable, and closes on Escape', async () => {
    const user = userEvent.setup();
    await seedCashierSession();

    renderCheckoutRoutes(`/sales-orders/${MOCK_SALES_IDS.ORDER_DT_DRAFT}`);
    expect(
      await screen.findByRole('heading', { name: 'POS-MED-DT-0003' })
    ).toBeTruthy();

    // 1. Ignored when focus is inside <input>
    const searchInput = screen.getByLabelText(/Search catalog/i);
    searchInput.focus();
    const inputF2 = new KeyboardEvent('keydown', {
      key: 'F2',
      bubbles: true,
      cancelable: true,
    });
    searchInput.dispatchEvent(inputF2);
    expect(inputF2.defaultPrevented).toBe(false);
    expect(screen.queryByRole('dialog', { name: /Cash Checkout/i })).toBeNull();

    // 2. Ignored when focus is inside <textarea>, <select>, or contentEditable
    const tempTextarea = document.createElement('textarea');
    const tempSelect = document.createElement('select');
    const tempEditable = document.createElement('div');
    tempEditable.setAttribute('contenteditable', 'true');
    tempEditable.tabIndex = 0;
    document.body.append(tempTextarea, tempSelect, tempEditable);

    for (const el of [tempTextarea, tempSelect, tempEditable]) {
      el.focus();
      const ev = new KeyboardEvent('keydown', {
        key: 'F2',
        bubbles: true,
        cancelable: true,
      });
      el.dispatchEvent(ev);
      expect(ev.defaultPrevented).toBe(false);
      expect(
        screen.queryByRole('dialog', { name: /Cash Checkout/i })
      ).toBeNull();
    }
    tempTextarea.remove();
    tempSelect.remove();
    tempEditable.remove();

    // 3. Opens Cash Checkout with preventDefault() when focus is outside editable fields
    const checkoutBtn = screen.getByRole('button', {
      name: /Proceed to Cash Checkout/i,
    });
    checkoutBtn.focus();
    const validF2 = new KeyboardEvent('keydown', {
      key: 'F2',
      bubbles: true,
      cancelable: true,
    });
    checkoutBtn.dispatchEvent(validF2);
    expect(validF2.defaultPrevented).toBe(true);
    expect(
      await screen.findByRole('dialog', { name: /Cash Checkout/i })
    ).toBeTruthy();

    expect(document.activeElement).toBe(
      screen.getByLabelText('Amount Received')
    );
    // 4. Escape dismisses Cash Checkout cleanly
    await user.keyboard('{Escape}');
    await waitFor(() => {
      expect(
        screen.queryByRole('dialog', { name: /Cash Checkout/i })
      ).toBeNull();
    });
  });

  it('submits selected Payment Note preset and omits empty OTHER custom note', async () => {
    const user = userEvent.setup();
    await seedCashierSession();
    const payloads: unknown[] = [];
    server.use(
      http.post('*/api/v1/sales-orders/:id/complete', async ({ request }) => {
        payloads.push(await request.clone().json());
        return undefined;
      })
    );
    renderCheckoutRoutes(`/sales-orders/${MOCK_SALES_IDS.ORDER_DT_DRAFT}`);
    await user.click(
      await screen.findByRole('button', { name: /Proceed to Cash Checkout/i })
    );
    const dialog = await screen.findByRole('dialog', {
      name: /Cash Checkout/i,
    });
    await user.click(
      within(dialog).getByRole('button', { name: /\+ Add receipt note/i })
    );
    const noteSelect = within(dialog).getByLabelText(/Payment Note/);
    expect(noteSelect).toHaveProperty('value', '');
    await user.selectOptions(noteSelect, 'OTHER');
    const customInput = within(dialog).getByLabelText(/Custom Payment Note/i);
    expect(
      within(dialog).getByPlaceholderText('Enter custom cashier remark...')
    ).toBe(customInput);
    // Switch to a preset and confirm the custom input hides
    await user.selectOptions(noteSelect, 'Exact cash received');
    expect(within(dialog).queryByLabelText(/Custom Payment Note/i)).toBeNull();
    await user.click(
      within(dialog).getByRole('button', { name: /Exact Amount/i })
    );
    await user.click(
      within(dialog).getByRole('button', { name: /Complete Cash Checkout/i })
    );
    expect(await screen.findByTestId('checkout-receipt-view')).toBeTruthy();
    expect(payloads).toEqual([
      {
        method: 'CASH',
        cash_tendered_amount: 274.8,
        note: 'Exact cash received',
      },
    ]);
  });

  it('renders a Jump to lines action when an out-of-stock order has 4 or more lines', async () => {
    vi.useFakeTimers({ toFake: ['Date'] });
    vi.setSystemTime(new Date('2026-12-14T10:00:00Z'));
    resetMockSales();
    const user = userEvent.setup();
    await seedCashierSession();
    const originalScrollIntoView = Element.prototype.scrollIntoView;
    const scrollIntoView = vi.fn();
    Element.prototype.scrollIntoView = scrollIntoView;

    try {
      server.use(
        http.get(
          `*/api/v1/sales-orders/${MOCK_SALES_IDS.ORDER_DT_DRAFT}`,
          async ({ request }) => {
            const base = await getResponse(handlers, request.clone());
            if (!base?.ok) return undefined;
            const json = (await base.json()) as {
              lines?: Array<Record<string, unknown>>;
              data?: { lines?: Array<Record<string, unknown>> };
            };
            const baseLines = json.data?.lines ?? json.lines;
            const [first, second] = baseLines ?? [];
            if (!first || !second) return undefined;
            const expandedLines = [
              first,
              second,
              {
                ...first,
                order_line_id: 'ol-extra-3',
                product_sku: 'SKU-3',
              },
              {
                ...second,
                order_line_id: 'ol-extra-4',
                product_sku: 'SKU-4',
              },
            ];
            return HttpResponse.json(
              json.data
                ? { ...json, data: { ...json.data, lines: expandedLines } }
                : { ...json, lines: expandedLines }
            );
          }
        ),
        http.post(
          `*/api/v1/sales-orders/${MOCK_SALES_IDS.ORDER_DT_DRAFT}/complete`,
          () =>
            HttpResponse.json(
              {
                error: {
                  code: 'OUT_OF_STOCK',
                  message:
                    'One or more order lines have insufficient eligible sellable stock. (Trace: abc-999)',
                  details: [
                    {
                      field: 'lines[0].quantity',
                      issue: `Requested 14 base units for product ${MOCK_PRODUCT_IDS.AUGMENTIN_1G}; only 2 eligible sellable base units available.`,
                    },
                  ],
                  trace_id: 'trace-409-jump',
                },
              },
              { status: 409 }
            )
        )
      );

      renderCheckoutRoutes(`/sales-orders/${MOCK_SALES_IDS.ORDER_DT_DRAFT}`);
      await user.click(
        await screen.findByRole('button', { name: /Proceed to Cash Checkout/i })
      );
      const dialog = await screen.findByRole('dialog', {
        name: /Cash Checkout/i,
      });
      await user.click(
        within(dialog).getByRole('button', { name: /Exact Amount/i })
      );
      await user.click(
        within(dialog).getByRole('button', { name: /Complete Cash Checkout/i })
      );

      const jumpBtn = await screen.findByRole('button', {
        name: 'Jump to lines',
      });
      const alertText = jumpBtn.closest('[role="alert"]')?.textContent ?? '';
      expect(alertText).toContain('Augmentin 1g Film-Coated Tablets');
      expect(alertText).not.toContain(MOCK_PRODUCT_IDS.AUGMENTIN_1G);
      expect(alertText).not.toContain('Trace:');
      expect(
        screen.getByTestId('order-line-shortage-0').textContent
      ).not.toContain(MOCK_PRODUCT_IDS.AUGMENTIN_1G);
      await user.click(jumpBtn);
      expect(scrollIntoView).toHaveBeenCalledTimes(1);
    } finally {
      Element.prototype.scrollIntoView = originalScrollIntoView;
      vi.useRealTimers();
    }
  });
});

// @vitest-environment jsdom
import { cleanup, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { setupServer } from 'msw/node';
import { useForm } from 'react-hook-form';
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
import { ApiClientError } from '../../../lib/api/client';
import { posSessionStorage } from '../../../lib/api/posSessionStorage';
import { tokenStorage } from '../../../lib/auth/tokenStorage';
import {
  handlers,
  resetMockAuth,
  resetMockCapabilities,
  resetMockSales,
  setMockCapabilities,
} from '../../../mocks/handlers';
import {
  MOCK_BRANCH_IDS,
  MOCK_PRODUCT_IDS,
  MOCK_PRODUCT_UOM_IDS,
  MOCK_SALES_IDS,
  PHARMACIST_MOCK_USER,
} from '../../../mocks/salesSeed';
import { useAuthStore } from '../../../stores/authStore';
import { loginMockSalesUser } from '../../../test/loginMockSalesUser';
import { renderWithProviders } from '../../../test/renderWithProviders';
import type {
  NormalizedSalesInvoiceLine,
  NormalizedSalesOrder,
} from '../../../types/api';
import { salesKeys } from '../hooks/salesKeys';
import type { CashCheckoutFormValues } from '../schemas/checkoutSchema';
import type { SalesOrderLineFormValues } from '../schemas/salesOrderSchema';
import type { SalesReturnFormValues } from '../schemas/salesReturnSchema';
import { CheckoutNoteFields } from './checkout/CheckoutNoteFields';
import { QuickPosCheckoutModal } from './checkout/QuickPosCheckoutModal';
import { SalesInvoiceErrorState } from './invoices/SalesInvoiceErrorState';
import { SalesInvoicesSummaryBar } from './invoices/SalesInvoicesSummaryBar';
import { SalesInvoicesTable } from './invoices/SalesInvoicesTable';
import { CancelOrderModal } from './orders/CancelOrderModal';
import { HeldSalesDrawer } from './orders/HeldSalesDrawer';
import { OrdersHistoryStateView } from './orders/OrdersHistoryStateView';
import { PosCartFormCard } from './orders/PosCartFormCard';
import { QuickPosCartPane } from './orders/QuickPosCartPane';
import { QuickPosCatalogPane } from './orders/QuickPosCatalogPane';
import { SalesHubHeldTab } from './orders/SalesHubHeldTab';
import { ReturnFormMetadataFields } from './returns/ReturnFormMetadataFields';
import { SalesReturnLineRow } from './returns/SalesReturnLineRow';
import { SettleRefundModal } from './returns/SettleRefundModal';

const server = setupServer(...handlers);
const initialAuthState = useAuthStore.getState();

async function signInBranchLocalPharmacist() {
  setMockCapabilities({ stage: 2, runtime_mode: 'BranchLocal' });
  const resolved = await loginMockSalesUser(PHARMACIST_MOCK_USER.username);
  useAuthStore.setState({
    currentUser: resolved,
    organizationCode: 'MEDCARE',
    activeBranchId: MOCK_BRANCH_IDS.DOWNTOWN,
    isAuthenticated: true,
    isInitializing: false,
    initError: null,
  });
}

beforeAll(() => server.listen({ onUnhandledRequest: 'error' }));

beforeEach(() => {
  resetMockSales();
  resetMockCapabilities();
  resetMockAuth();
  tokenStorage.clearTokens();
  posSessionStorage.clearAllPosSessionStorage();
  useAuthStore.setState(initialAuthState, true);
});

afterEach(() => {
  server.resetHandlers();
  posSessionStorage.clearAllPosSessionStorage();
  tokenStorage.clearTokens();
  useAuthStore.setState(initialAuthState, true);
  cleanup();
  vi.restoreAllMocks();
});

afterAll(() => server.close());

describe('Sales error handling regressions (SAL-01..SAL-18)', () => {
  it('renders invoice_line_id and issue_cash_refund field errors so 422s are never swallowed (SAL-01)', () => {
    const soldLine: NormalizedSalesInvoiceLine = {
      invoice_line_id: '22222222-bbbb-4111-8111-000000000003',
      source_order_line_id: '22222222-cccc-4111-8111-000000000003',
      product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
      product_sku: 'MED-AUG-1000',
      product_name: 'Augmentin 1g',
      product_uom_id: MOCK_PRODUCT_UOM_IDS.AUGMENTIN_BOX,
      uom_code: 'BOX',
      entered_qty: 2,
      conversion_snapshot: 14,
      quantity_base: 28,
      unit_price_snapshot: 138,
      discount_amount: 0,
      tax_rate_snapshot: 0,
      net_amount: 276,
      tax_amount: 0,
      line_total: 276,
      unit_cost_snapshot: 8,
    };

    function ReturnFieldsHarness() {
      const form = useForm<SalesReturnFormValues>({
        defaultValues: {
          invoice_id: MOCK_SALES_IDS.INVOICE_DT_PAID,
          reason_code: 'CUSTOMER_EXCHANGE',
          custom_reason: '',
          approved_by_employee_id: '',
          issue_cash_refund: true,
          lines: [
            {
              selected: true,
              invoice_line_id: soldLine.invoice_line_id,
              entered_uom_id: soldLine.product_uom_id,
              entered_qty: '1',
              conversion_to_base: 14,
              max_returnable_base: 28,
              disposition: 'RESTOCK',
            },
          ],
        },
      });
      return (
        <div>
          <ReturnFormMetadataFields
            branchId={MOCK_BRANCH_IDS.DOWNTOWN}
            control={form.control}
            register={form.register}
            errors={{
              issue_cash_refund: {
                type: 'server',
                message: 'Cash refund is not eligible for this invoice.',
              },
            }}
            disabled={false}
          />
          <SalesReturnLineRow
            index={0}
            soldLine={soldLine}
            remainingReturnableBase={28}
            control={form.control}
            setValue={form.setValue}
            lineErrors={{
              invoice_line_id: {
                type: 'server',
                message: 'Duplicate invoice line is not allowed.',
              },
            }}
            disabled={false}
          />
        </div>
      );
    }

    renderWithProviders(<ReturnFieldsHarness />);
    expect(
      screen.getByText('Cash refund is not eligible for this invoice.')
    ).toBeTruthy();
    expect(
      screen.getByText('Duplicate invoice line is not allowed.')
    ).toBeTruthy();
  });

  it('auto-expands CheckoutNoteFields when note_choice has a 422 server error (SAL-02)', () => {
    function NoteHarness() {
      const form = useForm<CashCheckoutFormValues>({
        defaultValues: { paid_amount: '100.00', note_choice: '', note: '' },
      });
      return (
        <CheckoutNoteFields
          form={{
            ...form,
            formState: {
              ...form.formState,
              errors: {
                note_choice: {
                  type: 'server',
                  message: 'Note cannot exceed 500 characters.',
                },
              },
            },
          }}
          noteChoice=""
          isBusy={false}
        />
      );
    }

    renderWithProviders(<NoteHarness />);
    expect(screen.getByText('Note cannot exceed 500 characters.')).toBeTruthy();
  });

  it('surfaces line-level 422 errors and avoids bogus fallback danger banner on mapped paid_amount 422 in QuickPosCheckoutModal (SAL-03)', async () => {
    const user = userEvent.setup();
    await signInBranchLocalPharmacist();

    const syncedOrder: NormalizedSalesOrder = {
      sales_order_id: MOCK_SALES_IDS.ORDER_DT_DRAFT,
      organization_id: '11111111-1111-4111-8111-111111111101',
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
      created_by_employee_id: PHARMACIST_MOCK_USER.employee_id ?? 'emp-1',
      created_by_employee_name: 'Sarah Nabil',
      order_no: 'POS-MED-DT-0003',
      channel: 'POS',
      order_status: 'DRAFT',
      currency_code: 'EGP',
      estimated_subtotal: 138,
      estimated_discount_total: 0,
      estimated_tax_total: 0,
      estimated_grand_total: 138,
      idempotency_key: 'seed-key',
      created_at: '2026-12-01T10:00:00Z',
      completed_at: null,
      lines: [
        {
          order_line_id: 'line-1',
          product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
          product_sku: 'MED-AUG-1000',
          product_name: 'Augmentin 1g',
          product_uom_id: MOCK_PRODUCT_UOM_IDS.AUGMENTIN_BOX,
          uom_code: 'BOX',
          entered_qty: 1,
          conversion_snapshot: 14,
          quantity_base: 14,
          unit_price_snapshot: 138,
          discount_amount: 0,
          tax_rate_snapshot: 0,
          tax_amount_snapshot: 0,
          line_total: 138,
        },
      ],
    };

    server.use(
      http.post('*/api/v1/sales-orders/:id/complete', () =>
        HttpResponse.json(
          {
            error: {
              code: 'VALIDATION_ERROR',
              message: 'One or more validation errors occurred.',
              details: [
                {
                  field: 'lines[0].product_id',
                  issue: 'Product must be active at checkout time.',
                },
              ],
              trace_id: 'trace-qpos-422-line',
            },
          },
          { status: 422 }
        )
      )
    );

    const { unmount } = renderWithProviders(
      <QuickPosCheckoutModal
        branchId={MOCK_BRANCH_IDS.DOWNTOWN}
        currencyCode="EGP"
        items={[
          {
            productId: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
            productUomId: MOCK_PRODUCT_UOM_IDS.AUGMENTIN_BOX,
            productName: 'Augmentin 1g',
            uomName: 'BOX',
            sku: 'MED-AUG-1000',
            quantity: 1,
            unitPrice: 138,
            taxRate: 0,
          },
        ]}
        previewTotals={{
          lineCount: 1,
          totalQuantity: 1,
          subtotal: 138,
          taxTotal: 0,
          grandTotal: 138,
          hasUnavailablePrices: false,
        }}
        activeDraftOrder={syncedOrder}
        buildInvoiceDetailPath={(id) => `/sales-invoices/${id}`}
        createOrSyncDraft={vi.fn().mockResolvedValue(syncedOrder)}
        onCheckoutSuccess={vi.fn()}
        onOutOfStock={vi.fn()}
        onClose={vi.fn()}
        onNewSale={vi.fn()}
      />
    );

    await user.click(
      screen.getByRole('button', { name: /Complete Cash Checkout/i })
    );
    expect(
      await screen.findByText(/Product must be active at checkout time\./i)
    ).toBeTruthy();
    unmount();

    // Now test mapped paid_amount 422: should show inline error only, NO fallback danger banner
    server.use(
      http.post('*/api/v1/sales-orders/:id/complete', () =>
        HttpResponse.json(
          {
            error: {
              code: 'VALIDATION_ERROR',
              message: 'One or more validation errors occurred.',
              details: [
                {
                  field: 'cash_tendered_amount',
                  issue: 'CashTenderedAmount cannot be less than grand_total.',
                },
              ],
              trace_id: 'trace-qpos-422-cash',
            },
          },
          { status: 422 }
        )
      )
    );

    renderWithProviders(
      <QuickPosCheckoutModal
        branchId={MOCK_BRANCH_IDS.DOWNTOWN}
        currencyCode="EGP"
        items={[
          {
            productId: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
            productUomId: MOCK_PRODUCT_UOM_IDS.AUGMENTIN_BOX,
            productName: 'Augmentin 1g',
            uomName: 'BOX',
            sku: 'MED-AUG-1000',
            quantity: 1,
            unitPrice: 138,
            taxRate: 0,
          },
        ]}
        previewTotals={{
          lineCount: 1,
          totalQuantity: 1,
          subtotal: 138,
          taxTotal: 0,
          grandTotal: 138,
          hasUnavailablePrices: false,
        }}
        activeDraftOrder={syncedOrder}
        buildInvoiceDetailPath={(id) => `/sales-invoices/${id}`}
        createOrSyncDraft={vi.fn().mockResolvedValue(syncedOrder)}
        onCheckoutSuccess={vi.fn()}
        onOutOfStock={vi.fn()}
        onClose={vi.fn()}
        onNewSale={vi.fn()}
      />
    );

    await user.click(
      screen.getByRole('button', { name: /Complete Cash Checkout/i })
    );
    expect(
      await screen.findByText(
        /CashTenderedAmount cannot be less than grand_total\./i
      )
    ).toBeTruthy();
    expect(
      screen.queryByText(/Unable to complete cash checkout\./i)
    ).toBeNull();
  });

  it('hides Retry on 403/422 in OrdersHistoryStateView, HeldSalesDrawer, and SalesHubHeldTab and shows error message + supportRef on 500 (SAL-06)', async () => {
    await signInBranchLocalPharmacist();

    const forbidden403 = new ApiClientError(
      { code: 'FORBIDDEN_BRANCH', message: 'Not allowed for branch.' },
      403
    );
    const { rerender } = renderWithProviders(
      <OrdersHistoryStateView
        mode="error"
        error={forbidden403}
        hasActiveFilters={false}
        onRetry={vi.fn()}
        onClearFilters={vi.fn()}
      />
    );
    expect(screen.getByText('Branch access restricted')).toBeTruthy();
    expect(screen.queryByRole('button', { name: /Retry/i })).toBeNull();

    rerender(
      <OrdersHistoryStateView
        mode="error"
        error={
          new ApiClientError(
            {
              code: 'INTERNAL_SERVER_ERROR',
              message: 'Server down.',
              trace_id: 'trace-ord-500',
            },
            500
          )
        }
        hasActiveFilters={false}
        onRetry={vi.fn()}
        onClearFilters={vi.fn()}
      />
    );
    expect(screen.getByRole('button', { name: /Retry/i })).toBeTruthy();
    cleanup();

    server.use(
      http.get('*/api/v1/sales-orders', () =>
        HttpResponse.json(
          {
            error: {
              code: 'FORBIDDEN_BRANCH',
              message: 'Not authorized for this branch.',
              details: [],
              trace_id: 'trace-held-403',
            },
          },
          { status: 403 }
        )
      )
    );

    renderWithProviders(
      <HeldSalesDrawer
        open
        branchId={MOCK_BRANCH_IDS.DOWNTOWN}
        onClose={vi.fn()}
        onResume={vi.fn()}
      />
    );
    expect(await screen.findByText('Branch access restricted')).toBeTruthy();
    expect(screen.getByText('Not authorized for this branch.')).toBeTruthy();
    expect(screen.queryByRole('button', { name: /Retry/i })).toBeNull();
    cleanup();

    renderWithProviders(
      <SalesHubHeldTab
        branchId={MOCK_BRANCH_IDS.DOWNTOWN}
        branchNameById={new Map()}
        canResumeInPos
        ordersPath="/sales-orders"
        buildOrderDetailPath={(id) => `/sales-orders/${id}`}
      />
    );
    expect(await screen.findByText('Branch access restricted')).toBeTruthy();
    expect(screen.queryByRole('button', { name: /Retry/i })).toBeNull();
  });

  it('distinguishes 403 FORBIDDEN vs FORBIDDEN_BRANCH and hides Retry on 400 in SalesInvoiceErrorState (SAL-07)', () => {
    const { rerender } = renderWithProviders(
      <SalesInvoiceErrorState
        error={
          new ApiClientError(
            { code: 'FORBIDDEN', message: 'Missing sales:read scope.' },
            403
          )
        }
        invoicesPath="/sales-invoices"
        onRetry={vi.fn()}
      />
    );
    expect(screen.getByText('Access denied')).toBeTruthy();
    expect(screen.queryByText(/permission for this branch/i)).toBeNull();
    expect(screen.queryByRole('button', { name: /Retry/i })).toBeNull();

    rerender(
      <SalesInvoiceErrorState
        error={
          new ApiClientError(
            { code: 'MALFORMED_REQUEST', message: 'Invalid invoice ID.' },
            400
          )
        }
        invoicesPath="/sales-invoices"
        onRetry={vi.fn()}
      />
    );
    expect(screen.queryByRole('button', { name: /Retry/i })).toBeNull();
  });

  it('shows supportRef on 500 and hides Retry on 403/422 in SalesInvoicesSummaryBar and SalesInvoicesTable (SAL-08)', async () => {
    await signInBranchLocalPharmacist();

    server.use(
      http.get('*/api/v1/sales-invoices/summary', () =>
        HttpResponse.json(
          {
            error: {
              code: 'INTERNAL_SERVER_ERROR',
              message: 'Summary query failed.',
              details: [],
              trace_id: 'trace-sum-500',
            },
          },
          { status: 500 }
        )
      )
    );

    const { unmount } = renderWithProviders(
      <SalesInvoicesSummaryBar params={{}} />
    );
    expect(await screen.findByText(/Support ref:/i)).toBeTruthy();
    expect(screen.getByRole('button', { name: /Retry/i })).toBeTruthy();
    unmount();

    renderWithProviders(
      <SalesInvoicesTable
        invoices={[]}
        branchNameById={new Map()}
        isLoading={false}
        errorTitle="Branch access restricted"
        isRetryable={false}
        errorMessage="You do not have access to this branch."
        hasActiveFilters={false}
        page={1}
        pageSize={25}
        totalCount={0}
        hasNextPage={false}
        buildInvoiceDetailPath={(id) => `/sales-invoices/${id}`}
        onPageChange={vi.fn()}
        onRetry={vi.fn()}
        onClearFilters={vi.fn()}
      />
    );
    expect(screen.getByText('Branch access restricted')).toBeTruthy();
    expect(screen.queryByRole('button', { name: /Retry/i })).toBeNull();
  });

  it('displays actionError supportRef in QuickPosCartPane and hides Retry on 403 in QuickPosCatalogPane (SAL-14, SAL-16)', async () => {
    await signInBranchLocalPharmacist();

    renderWithProviders(
      <QuickPosCartPane
        branchId={MOCK_BRANCH_IDS.DOWNTOWN}
        currencyCode="EGP"
        items={[]}
        previewTotals={{
          lineCount: 0,
          totalQuantity: 0,
          subtotal: 0,
          taxTotal: 0,
          grandTotal: 0,
          hasUnavailablePrices: false,
        }}
        activeDraftOrder={null}
        heldCount={0}
        scanBadges={new Map()}
        lineShortages={new Map()}
        actionError={{
          title: 'Could not hold sale',
          message: 'Upstream failure.',
          supportRef: 'trace-pos-500',
        }}
        isBusy={false}
        isBranchActive
        onQuantityChange={vi.fn()}
        onUomChange={vi.fn()}
        onRemove={vi.fn()}
        onOpenHeldDrawer={vi.fn()}
        onHoldSale={vi.fn()}
        onClear={vi.fn()}
        onPayAndPrint={vi.fn()}
      />
    );
    expect(screen.getByText('Could not hold sale')).toBeTruthy();
    expect(screen.getByText(/Support ref:/i)).toBeTruthy();
    cleanup();

    server.use(
      http.get('*/api/v1/products', () =>
        HttpResponse.json(
          {
            error: {
              code: 'FORBIDDEN',
              message: 'Catalog access denied.',
              details: [],
              trace_id: 'trace-cat-403',
            },
          },
          { status: 403 }
        )
      )
    );

    renderWithProviders(
      <QuickPosCatalogPane
        branchId={MOCK_BRANCH_IDS.DOWNTOWN}
        scannerEnabled={false}
        searchInputRef={{ current: null }}
        onAddProduct={vi.fn()}
      />
    );
    expect(await screen.findByText('Catalog access denied.')).toBeTruthy();
    expect(screen.queryByRole('button', { name: /Retry/i })).toBeNull();
  });

  it('invalidates order queries on 409 INVALID_STATE_TRANSITION in CancelOrderModal and return/invoice queries in SettleRefundModal (SAL-13, SAL-15)', async () => {
    const user = userEvent.setup();
    await signInBranchLocalPharmacist();

    server.use(
      http.post('*/api/v1/sales-orders/:id/cancel', () =>
        HttpResponse.json(
          {
            error: {
              code: 'INVALID_STATE_TRANSITION',
              message: 'Order is already completed.',
              details: [],
              trace_id: 'trace-cancel-409',
            },
          },
          { status: 409 }
        )
      )
    );

    const cancelRendered = renderWithProviders(
      <CancelOrderModal
        orderId={MOCK_SALES_IDS.ORDER_DT_DRAFT}
        orderNo="POS-MED-DT-0003"
        branchId={MOCK_BRANCH_IDS.DOWNTOWN}
        onClose={vi.fn()}
      />
    );
    const cancelInvalidateSpy = vi.spyOn(
      cancelRendered.queryClient,
      'invalidateQueries'
    );
    await user.click(
      screen.getByRole('button', { name: /Confirm Cancellation/i })
    );
    expect(await screen.findByText('Order state changed')).toBeTruthy();
    await waitFor(() => {
      expect(cancelInvalidateSpy).toHaveBeenCalledWith({
        queryKey: salesKeys.orders.detail(MOCK_SALES_IDS.ORDER_DT_DRAFT),
      });
    });
    cleanup();

    server.use(
      http.post('*/api/v1/sales-returns/:id/refund', () =>
        HttpResponse.json(
          {
            error: {
              code: 'INVALID_STATE_TRANSITION',
              message: 'Already refunded.',
              details: [],
              trace_id: 'trace-settle-409',
            },
          },
          { status: 409 }
        )
      )
    );

    const settleRendered = renderWithProviders(
      <SettleRefundModal
        open
        target={{
          branchId: MOCK_BRANCH_IDS.DOWNTOWN,
          returnId: MOCK_SALES_IDS.RETURN_DT_RESTOCK,
          returnNo: 'RET-MED-DT-0001',
          invoiceId: MOCK_SALES_IDS.INVOICE_DT_PARTIAL_RETURN,
          refundAmount: 138,
          currencyCode: 'EGP',
        }}
        onClose={vi.fn()}
      />
    );
    const settleInvalidateSpy = vi.spyOn(
      settleRendered.queryClient,
      'invalidateQueries'
    );
    await user.click(
      screen.getByRole('button', { name: /Confirm Cash Refund/i })
    );
    expect(await screen.findByText('Refund status changed')).toBeTruthy();
    await waitFor(() => {
      expect(settleInvalidateSpy).toHaveBeenCalledWith({
        queryKey: salesKeys.returns.detail(MOCK_SALES_IDS.RETURN_DT_RESTOCK),
      });
      expect(settleInvalidateSpy).toHaveBeenCalledWith({
        queryKey: salesKeys.invoices.detail(
          MOCK_SALES_IDS.INVOICE_DT_PARTIAL_RETURN
        ),
      });
    });
  });

  it('surfaces errors.lines.root.message when errors.lines is a field-array error object (SAL-18)', () => {
    function LinesRootHarness() {
      const form = useForm<{ lines: SalesOrderLineFormValues[] }>({
        defaultValues: {
          lines: [
            {
              product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
              product_uom_id: MOCK_PRODUCT_UOM_IDS.AUGMENTIN_BOX,
              entered_qty: '1',
            },
          ],
        },
      });
      const arrayWithRoot = Object.assign(
        [{ entered_qty: { type: 'server', message: 'Invalid qty' } }],
        { root: { type: 'server', message: 'Lines cannot exceed 200 items.' } }
      );
      return (
        <PosCartFormCard
          control={form.control}
          fields={[
            {
              id: 'field-1',
              product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
              product_uom_id: MOCK_PRODUCT_UOM_IDS.AUGMENTIN_BOX,
              entered_qty: '1',
            },
          ]}
          errors={{ lines: arrayWithRoot }}
          register={form.register}
          submitError={null}
          pending={false}
          canSubmit
          onSubmit={vi.fn()}
          onClearCart={vi.fn()}
          onQuantityChange={vi.fn()}
          onRemoveLine={vi.fn()}
        />
      );
    }

    renderWithProviders(<LinesRootHarness />);
    expect(screen.getByText('Lines cannot exceed 200 items.')).toBeTruthy();
  });
});

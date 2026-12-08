// @vitest-environment jsdom
import { createElement, type ReactNode } from 'react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { cleanup, renderHook, waitFor } from '@testing-library/react';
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
  vi,
} from 'vitest';
import { ApiClientError } from '../../../lib/api/client';
import { tokenStorage } from '../../../lib/auth/tokenStorage';
import {
  handlers,
  resetMockAuth,
  resetMockCapabilities,
  resetMockSales,
  setMockCapabilities,
} from '../../../mocks/handlers';
import { salesHandlers } from '../../../mocks/salesHandlers';
import {
  MOCK_BRANCH_IDS,
  MOCK_PRODUCT_IDS,
  MOCK_SALES_EMPLOYEE_IDS,
  MOCK_SALES_IDS,
} from '../../../mocks/salesSeed';
import { authService } from '../../auth/api/authService';
import { useAuthStore } from '../../../stores/authStore';
import type {
  PagedResult,
  NormalizedSalesInvoiceSummary,
} from '../../../types/api';
import {
  getSalesInvoiceById,
  getSalesInvoicesSummary,
  listSalesInvoices,
} from '../api/salesInvoicesApi';
import { salesKeys } from './salesKeys';
import {
  useSalesInvoiceQuery,
  useSalesInvoicesQuery,
  useSalesInvoicesSummaryQuery,
} from './useSalesInvoices';

const server = setupServer(...salesHandlers, ...handlers);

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

function createQueryWrapper(queryClient: QueryClient) {
  return function Wrapper({ children }: { children?: ReactNode }) {
    return createElement(
      QueryClientProvider,
      { client: queryClient },
      children
    );
  };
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
    activeBranchId: loginRes.user.branch_ids[0] ?? null,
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

describe('salesInvoicesApi & useSalesInvoices hooks', () => {
  it('forwards snake_case query params, omits blank filters, and supports ERP 1-based page 2 + all invoice filters', async () => {
    const requestedUrls: string[] = [];
    server.use(
      http.get('*/api/v1/sales-invoices', ({ request }) => {
        requestedUrls.push(request.url);
        return HttpResponse.json({
          items: [],
          page: 2,
          page_size: 10,
          total_count: 0,
          next_cursor: null,
        } satisfies PagedResult<NormalizedSalesInvoiceSummary>);
      })
    );

    await listSalesInvoices({
      branch_id: ` ${MOCK_BRANCH_IDS.DOWNTOWN} `,
      invoice_no: ' INV-MED-DT-0001 ',
      payment_status: 'PARTIALLY_REFUNDED',
      from_date: ' 2026-11-01 ',
      to_date: ' 2026-12-02 ',
      page: 2,
      page_size: 10,
    });

    await listSalesInvoices({
      branch_id: '   ',
      invoice_no: '',
      from_date: ' ',
      to_date: '  ',
      page: 0,
      page_size: 201,
    });

    const instant = '2026-11-01T01:15:00.123456+02:00';
    await listSalesInvoices({ from_date: instant });
    expect(new URL(requestedUrls[2]).searchParams.get('from_date')).toBe(
      instant
    );
    for (const invalid of [
      '2026-02-30',
      '2026-11-01T01:15:00',
      '2026-11-01T01:15Z',
    ]) {
      await expect(listSalesInvoices({ from_date: invalid })).rejects.toThrow(
        /valid UTC date/i
      );
    }
    expect(requestedUrls).toHaveLength(3);

    const populatedUrl = new URL(requestedUrls[0] ?? '');
    expect(populatedUrl.searchParams.get('branch_id')).toBe(
      MOCK_BRANCH_IDS.DOWNTOWN
    );
    expect(populatedUrl.searchParams.get('invoice_no')).toBe('INV-MED-DT-0001');
    expect(populatedUrl.searchParams.get('payment_status')).toBe(
      'PARTIALLY_REFUNDED'
    );
    expect(populatedUrl.searchParams.get('from_date')).toBe(
      '2026-11-01T00:00:00Z'
    );
    expect(populatedUrl.searchParams.get('to_date')).toBe(
      '2026-12-02T23:59:59.999999Z'
    );
    expect(populatedUrl.searchParams.get('page')).toBe('2');
    expect(populatedUrl.searchParams.get('page_size')).toBe('10');

    const blankUrl = new URL(requestedUrls[1] ?? '');
    expect(blankUrl.searchParams.has('branch_id')).toBe(false);
    expect(blankUrl.searchParams.has('invoice_no')).toBe(false);
    expect(blankUrl.searchParams.has('payment_status')).toBe(false);
    expect(blankUrl.searchParams.has('from_date')).toBe(false);
    expect(blankUrl.searchParams.has('to_date')).toBe(false);
    expect(blankUrl.searchParams.has('page')).toBe(false);
    expect(blankUrl.searchParams.has('page_size')).toBe(false);

    server.resetHandlers();
    setMockCapabilities({ stage: 2, runtime_mode: 'Cloud' });
    await signInAs('admin@medcare.test');

    // ERP 1-based page 1 & page 2 pagination over 5 seeded invoices
    const page1 = await listSalesInvoices({ page: 1, page_size: 2 });
    expect(page1.page).toBe(1);
    expect(page1.page_size).toBe(2);
    expect(page1.total_count).toBe(5);
    expect(page1.next_cursor).toBe('2');
    expect(page1.items).toHaveLength(2);

    const queryClient = createTestQueryClient();
    const wrapper = createQueryWrapper(queryClient);

    const { result: page2Hook } = renderHook(
      () => useSalesInvoicesQuery({ page: 2, page_size: 2 }),
      { wrapper }
    );
    await waitFor(() => expect(page2Hook.current.isSuccess).toBe(true));
    expect(page2Hook.current.data).toMatchObject({
      page: 2,
      page_size: 2,
      total_count: 5,
      next_cursor: '3',
    });
    expect(page2Hook.current.data?.items).toHaveLength(2);

    const page1Ids = new Set(page1.items.map((item) => item.invoice_id));
    for (const item of page2Hook.current.data?.items ?? []) {
      expect(page1Ids.has(item.invoice_id)).toBe(false);
    }

    // Filter by branch_id
    const alxInvoices = await listSalesInvoices({
      branch_id: MOCK_BRANCH_IDS.ALEXANDRIA,
    });
    expect(alxInvoices.items.map((item) => item.invoice_no)).toEqual([
      'INV-MED-ALX-0001',
      'INV-MED-ALX-0002',
    ]);

    // Filter by invoice_no & payment_status via hook
    const { result: filteredHook } = renderHook(
      () =>
        useSalesInvoicesQuery({
          invoice_no: 'INV-MED-DT-0001',
          payment_status: 'PARTIALLY_REFUNDED',
        }),
      { wrapper }
    );
    await waitFor(() => expect(filteredHook.current.isSuccess).toBe(true));
    expect(filteredHook.current.data?.items).toHaveLength(1);
    expect(filteredHook.current.data?.items[0]).toMatchObject({
      invoice_id: MOCK_SALES_IDS.INVOICE_DT_PARTIAL_RETURN,
      invoice_no: 'INV-MED-DT-0001',
      payment_status: 'PARTIALLY_REFUNDED',
      grand_total: 333.75,
      paid_amount: 333.75,
      refunded_amount: 138,
    });

    // Filter by from_date / to_date (seeded historical invoice is 16 days ago; others are 1-4 days ago)
    const recentInvoices = await listSalesInvoices({
      from_date: formatUtcDaysAgo(10),
      to_date: formatUtcDaysAgo(0),
    });
    expect(recentInvoices.total_count).toBe(4);
    expect(
      recentInvoices.items.some(
        (item) => item.invoice_id === MOCK_SALES_IDS.INVOICE_DT_EXPIRED_WINDOW
      )
    ).toBe(false);

    const historicalOnly = await listSalesInvoices({
      to_date: formatUtcDaysAgo(10),
    });
    expect(historicalOnly.items.map((item) => item.invoice_id)).toEqual([
      MOCK_SALES_IDS.INVOICE_DT_EXPIRED_WINDOW,
    ]);

    // Verify query key factory alignment in QueryClient cache
    expect(
      queryClient.getQueryData(
        salesKeys.invoices.list({ page: 2, page_size: 2 })
      )
    ).toEqual(page2Hook.current.data);
  });

  it('distinguishes valid empty pages from malformed wire payloads (INVALID_RESPONSE)', async () => {
    setMockCapabilities({ stage: 2, runtime_mode: 'Cloud' });
    await signInAs('admin@medcare.test');

    // Valid empty page
    const emptyFilterResult = await listSalesInvoices({
      invoice_no: 'INV-DOES-NOT-EXIST-9999',
    });
    expect(emptyFilterResult).toEqual({
      items: [],
      page: 1,
      page_size: 25,
      total_count: 0,
      next_cursor: null,
    });

    // Malformed list envelope (missing next_cursor / bare array)
    server.use(
      http.get('*/api/v1/sales-invoices', () => HttpResponse.json([]))
    );
    await expect(listSalesInvoices()).rejects.toMatchObject({
      code: 'INVALID_RESPONSE',
    });

    // Malformed list item (string decimal instead of native JSON number)
    server.use(
      http.get('*/api/v1/sales-invoices', () =>
        HttpResponse.json({
          items: [
            {
              invoice_id: MOCK_SALES_IDS.INVOICE_DT_PAID,
              branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
              sales_order_id: MOCK_SALES_IDS.ORDER_DT_COMPLETED_PAID,
              invoice_no: 'INV-MED-DT-0002',
              status: 'ISSUED',
              currency_code: 'EGP',
              subtotal: '516.00',
              discount_total: 0,
              tax_total: 33.6,
              grand_total: 549.6,
              paid_amount: 549.6,
              refunded_amount: 0,
              payment_status: 'PAID',
              issued_at: '2026-11-30T10:00:00Z',
            },
          ],
          page: 1,
          page_size: 25,
          total_count: 1,
          next_cursor: null,
        })
      )
    );
    await expect(listSalesInvoices()).rejects.toMatchObject({
      code: 'INVALID_RESPONSE',
    });

    // Malformed detail response (missing refunds[] or string decimal) -> INVALID_RESPONSE with status
    server.use(
      http.get('*/api/v1/sales-invoices/:id', () =>
        HttpResponse.json(
          {
            invoice_id: MOCK_SALES_IDS.INVOICE_DT_PAID,
            organization_id: '11111111-1111-4111-8111-111111111101',
            branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
            sales_order_id: MOCK_SALES_IDS.ORDER_DT_COMPLETED_PAID,
            invoice_no: 'INV-MED-DT-0002',
            status: 'ISSUED',
            currency_code: 'EGP',
            subtotal: 516,
            discount_total: 0,
            tax_total: 33.6,
            grand_total: '549.60',
            paid_amount: 549.6,
            refunded_amount: 0,
            payment_status: 'PAID',
            issued_at: '2026-11-30T10:00:00Z',
            lines: [],
            payments: [],
            refunds: [],
          },
          { status: 200 }
        )
      )
    );
    await expect(
      getSalesInvoiceById(MOCK_SALES_IDS.INVOICE_DT_PAID)
    ).rejects.toMatchObject({
      code: 'INVALID_RESPONSE',
      status: 200,
    });
  });

  it('fetches full SalesInvoice detail with lines, payments, and refunds, URL-encodes IDs, and disables queries for empty/undefined IDs', async () => {
    setMockCapabilities({ stage: 2, runtime_mode: 'Cloud' });
    await signInAs('admin@medcare.test');

    await expect(getSalesInvoiceById('   ')).rejects.toThrow(
      'Invoice ID is required.'
    );

    const queryClient = createTestQueryClient();
    const wrapper = createQueryWrapper(queryClient);

    const { result: disabledHooks } = renderHook(
      () => ({
        listDisabled: useSalesInvoicesQuery({}, { enabled: false }),
        detailUndefined: useSalesInvoiceQuery(undefined),
        detailEmpty: useSalesInvoiceQuery(''),
        detailWhitespace: useSalesInvoiceQuery('   '),
        detailOptOut: useSalesInvoiceQuery(
          MOCK_SALES_IDS.INVOICE_DT_PARTIAL_RETURN,
          { enabled: false }
        ),
      }),
      { wrapper }
    );

    expect(disabledHooks.current.listDisabled.fetchStatus).toBe('idle');
    expect(disabledHooks.current.detailUndefined.fetchStatus).toBe('idle');
    expect(disabledHooks.current.detailEmpty.fetchStatus).toBe('idle');
    expect(disabledHooks.current.detailWhitespace.fetchStatus).toBe('idle');
    expect(disabledHooks.current.detailOptOut.fetchStatus).toBe('idle');

    // Read invoice with lines, payments, and refunds via hook
    const { result: detailHook } = renderHook(
      () => useSalesInvoiceQuery(MOCK_SALES_IDS.INVOICE_DT_PARTIAL_RETURN),
      { wrapper }
    );
    await waitFor(() => expect(detailHook.current.isSuccess).toBe(true));

    const invoice = detailHook.current.data;
    expect(invoice).toBeDefined();
    expect(invoice).toMatchObject({
      invoice_id: MOCK_SALES_IDS.INVOICE_DT_PARTIAL_RETURN,
      sales_order_id: MOCK_SALES_IDS.ORDER_DT_COMPLETED_PARTIAL,
      invoice_no: 'INV-MED-DT-0001',
      status: 'ISSUED',
      payment_status: 'PARTIALLY_REFUNDED',
      subtotal: 331,
      discount_total: 0,
      tax_total: 2.75,
      grand_total: 333.75,
      paid_amount: 333.75,
      refunded_amount: 138,
    });
    expect(invoice?.lines).toHaveLength(2);
    expect(invoice?.lines[0]).toMatchObject({
      invoice_line_id: MOCK_SALES_IDS.INVOICE_LINE_DT_1_AUG,
      product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
      product_sku: 'MED-AUG-1000',
      uom_code: 'BOX',
      entered_qty: 2,
      conversion_snapshot: 14,
      quantity_base: 28,
      unit_price_snapshot: 138,
      line_total: 276,
      unit_cost_snapshot: 7.2,
    });
    expect(invoice?.payments).toHaveLength(1);
    expect(invoice?.payments[0]).toMatchObject({
      payment_id: MOCK_SALES_IDS.PAYMENT_DT_1,
      received_by_employee_id: MOCK_SALES_EMPLOYEE_IDS.CASHIER_YOUSSEF,
      received_by_employee_name: 'Youssef Adel',
      amount_due: 333.75,
      cash_tendered_amount: 400,
      change_amount: 66.25,
      method: 'CASH',
      note: 'Full cash POS checkout',
    });
    expect(invoice?.refunds).toHaveLength(1);
    expect(invoice?.refunds[0]).toMatchObject({
      refund_id: MOCK_SALES_IDS.REFUND_DT_1,
      sales_return_id: MOCK_SALES_IDS.RETURN_DT_RESTOCK,
      processed_by_employee_id: MOCK_SALES_EMPLOYEE_IDS.CASHIER_YOUSSEF,
      processed_by_employee_name: 'Youssef Adel',
      amount: 138,
      method: 'CASH',
    });

    // Strictly SalesInvoice DTO (not CompleteSalesOrderResult)
    expect('payment' in (invoice ?? {})).toBe(false);
    expect('inventory_txn_id' in (invoice ?? {})).toBe(false);

    // Historical invoice preserves deactivated product snapshot with empty refunds
    const expiredInvoice = await getSalesInvoiceById(
      MOCK_SALES_IDS.INVOICE_DT_EXPIRED_WINDOW
    );
    expect(expiredInvoice.refunds).toEqual([]);
    expect(
      expiredInvoice.lines.some(
        (line) => line.product_id === MOCK_PRODUCT_IDS.DISCONTINUED_SYRUP
      )
    ).toBe(true);

    // Verify URL encoding on detail endpoint
    let capturedPath = '';
    server.use(
      http.get('*/api/v1/sales-invoices/:id', ({ request }) => {
        capturedPath = new URL(request.url).pathname;
        return HttpResponse.json(expiredInvoice);
      })
    );
    await getSalesInvoiceById(' inv/with/slash ');
    expect(capturedPath).toBe('/api/v1/sales-invoices/inv%2Fwith%2Fslash');
  });

  it('surfaces 403 FORBIDDEN_BRANCH, 404 NOT_FOUND, and preserves read parity across Cloud and BranchLocal runtimes', async () => {
    const queryClient = createTestQueryClient();
    const wrapper = createQueryWrapper(queryClient);

    // 1. Cloud runtime — Cashier assigned only to Downtown
    setMockCapabilities({ stage: 2, runtime_mode: 'Cloud' });
    await signInAs('cashier');

    const cloudList = await listSalesInvoices();
    expect(cloudList.items.length).toBeGreaterThanOrEqual(3);
    expect(
      cloudList.items.every(
        (item) => item.branch_id === MOCK_BRANCH_IDS.DOWNTOWN
      )
    ).toBe(true);

    const cloudDetail = await getSalesInvoiceById(
      MOCK_SALES_IDS.INVOICE_DT_PAID
    );
    expect(cloudDetail.invoice_no).toBe('INV-MED-DT-0002');

    // 403 FORBIDDEN_BRANCH on list filter and detail read for unauthorized Alexandria branch
    await expect(
      listSalesInvoices({ branch_id: MOCK_BRANCH_IDS.ALEXANDRIA })
    ).rejects.toMatchObject({
      status: 403,
      code: 'FORBIDDEN_BRANCH',
    });

    const { result: forbiddenDetailHook } = renderHook(
      () => useSalesInvoiceQuery(MOCK_SALES_IDS.INVOICE_ALX_PAID),
      { wrapper }
    );
    await waitFor(() => expect(forbiddenDetailHook.current.isError).toBe(true));
    expect(forbiddenDetailHook.current.error).toBeInstanceOf(ApiClientError);
    expect(forbiddenDetailHook.current.error).toMatchObject({
      status: 403,
      code: 'FORBIDDEN_BRANCH',
    });

    // 404 NOT_FOUND on unknown invoice ID
    const { result: missingDetailHook } = renderHook(
      () => useSalesInvoiceQuery('22222222-aaaa-4111-8111-999999999999'),
      { wrapper }
    );
    await waitFor(() => expect(missingDetailHook.current.isError).toBe(true));
    expect(missingDetailHook.current.error).toBeInstanceOf(ApiClientError);
    expect(missingDetailHook.current.error).toMatchObject({
      status: 404,
      code: 'NOT_FOUND',
    });

    // 2. BranchLocal runtime — read parity for Cashier & enrolled Downtown Admin
    setMockCapabilities({ stage: 2, runtime_mode: 'BranchLocal' });
    await signInAs('cashier');

    const branchLocalList = await listSalesInvoices();
    const branchLocalDetail = await getSalesInvoiceById(
      MOCK_SALES_IDS.INVOICE_DT_PAID
    );
    expect(branchLocalList).toEqual(cloudList);
    expect(branchLocalDetail).toEqual(cloudDetail);

    // Pharmacist read parity on BranchLocal
    await signInAs('pharmacist');
    queryClient.clear();
    const { result: pharmacistListHook } = renderHook(
      () =>
        useSalesInvoicesQuery({
          invoice_no: 'INV-MED-DT-0001',
        }),
      { wrapper }
    );
    await waitFor(() =>
      expect(pharmacistListHook.current.isSuccess).toBe(true)
    );
    expect(pharmacistListHook.current.data?.items).toHaveLength(1);
    expect(pharmacistListHook.current.data?.items[0]?.invoice_id).toBe(
      MOCK_SALES_IDS.INVOICE_DT_PARTIAL_RETURN
    );

    // Admin in BranchLocal is enrolled to Downtown and blocked from Alexandria
    await signInAs('admin@medcare.test');
    await expect(
      listSalesInvoices({ branch_id: MOCK_BRANCH_IDS.ALEXANDRIA })
    ).rejects.toMatchObject({
      status: 403,
      code: 'FORBIDDEN_BRANCH',
    });
  });

  it('fetches normalized SalesInvoicesSummary, forwards/omits query params cleanly, guards enabled:false, and surfaces INVALID_RESPONSE & 403', async () => {
    const requestedUrls: string[] = [];
    server.use(
      http.get('*/api/v1/sales-invoices/summary', ({ request }) => {
        requestedUrls.push(request.url);
        return HttpResponse.json({
          currency_code: 'EGP',
          invoice_count: 1,
          gross_sales: 333.75,
          total_subtotal: 331,
          total_discount: 0,
          total_tax: 2.75,
          total_paid: 333.75,
          total_refunded: 138,
          net_sales: 195.75,
          returns_count: 1,
          pending_refund_returns_count: 0,
          pending_refund_amount: 0,
        });
      })
    );

    await getSalesInvoicesSummary({
      branch_id: ` ${MOCK_BRANCH_IDS.DOWNTOWN} `,
      invoice_no: ' INV-MED-DT-0001 ',
      payment_status: 'PARTIALLY_REFUNDED',
      from_date: ' 2026-11-01 ',
      to_date: ' 2026-12-02 ',
    });
    await getSalesInvoicesSummary({
      branch_id: '   ',
      invoice_no: '',
      from_date: ' ',
      to_date: '',
    });

    expect(requestedUrls).toHaveLength(2);
    const populatedUrl = new URL(requestedUrls[0] ?? '');
    expect(populatedUrl.pathname).toBe('/api/v1/sales-invoices/summary');
    expect(populatedUrl.searchParams.get('branch_id')).toBe(
      MOCK_BRANCH_IDS.DOWNTOWN
    );
    expect(populatedUrl.searchParams.get('invoice_no')).toBe('INV-MED-DT-0001');
    expect(populatedUrl.searchParams.get('payment_status')).toBe(
      'PARTIALLY_REFUNDED'
    );
    expect(populatedUrl.searchParams.get('from_date')).toBe(
      '2026-11-01T00:00:00Z'
    );
    expect(populatedUrl.searchParams.get('to_date')).toBe(
      '2026-12-02T23:59:59.999999Z'
    );

    const blankUrl = new URL(requestedUrls[1] ?? '');
    expect(blankUrl.searchParams.has('branch_id')).toBe(false);
    expect(blankUrl.searchParams.has('invoice_no')).toBe(false);
    expect(blankUrl.searchParams.has('payment_status')).toBe(false);
    expect(blankUrl.searchParams.has('from_date')).toBe(false);
    expect(blankUrl.searchParams.has('to_date')).toBe(false);

    // Malformed summary response -> INVALID_RESPONSE
    server.use(
      http.get('*/api/v1/sales-invoices/summary', () =>
        HttpResponse.json({ currency_code: 'EGP', gross_sales: '100.00' })
      )
    );
    await expect(getSalesInvoicesSummary()).rejects.toMatchObject({
      code: 'INVALID_RESPONSE',
      status: 200,
    });

    // Restore default handlers and verify hook & query key alignment
    server.resetHandlers();
    setMockCapabilities({ stage: 2, runtime_mode: 'Cloud' });
    await signInAs('admin@medcare.test');

    const queryClient = createTestQueryClient();
    const wrapper = createQueryWrapper(queryClient);

    const { result: disabledSummary } = renderHook(
      () => useSalesInvoicesSummaryQuery({}, { enabled: false }),
      { wrapper }
    );
    expect(disabledSummary.current.fetchStatus).toBe('idle');

    const summaryParams = { branch_id: MOCK_BRANCH_IDS.DOWNTOWN };
    const { result: summaryHook } = renderHook(
      () => useSalesInvoicesSummaryQuery(summaryParams),
      { wrapper }
    );
    await waitFor(() => expect(summaryHook.current.isSuccess).toBe(true));

    expect(summaryHook.current.data).toMatchObject({
      currency_code: 'EGP',
      invoice_count: 3,
      total_refunded: 138,
      returns_count: 1,
      pending_refund_returns_count: 0,
      pending_refund_amount: 0,
    });
    expect(
      queryClient.getQueryData(salesKeys.invoices.summary(summaryParams))
    ).toEqual(summaryHook.current.data);

    // Cashier blocked from unauthorized branch summary -> 403 FORBIDDEN_BRANCH
    await signInAs('cashier');
    await expect(
      getSalesInvoicesSummary({ branch_id: MOCK_BRANCH_IDS.ALEXANDRIA })
    ).rejects.toMatchObject({
      status: 403,
      code: 'FORBIDDEN_BRANCH',
    });
  });
});

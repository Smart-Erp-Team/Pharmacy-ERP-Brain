// @vitest-environment jsdom
import { getTodayLocalIsoDate } from '../../../lib/dateUtils';
import { act, cleanup, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { setupServer } from 'msw/node';
import { Route, Routes } from 'react-router-dom';
import { toast } from '../../../lib/toast';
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
  INITIAL_PRODUCTS,
  resetMockCatalog,
} from '../../../mocks/productHandlers';
import { setMockSalesProductPrice } from '../../../mocks/salesHandlers';
import {
  ADMIN_MOCK_USER,
  CASHIER_MOCK_USER,
  createInitialSalesDataset,
  MOCK_BRANCH_IDS,
  MOCK_PRODUCT_IDS,
  MOCK_PRODUCT_UOM_IDS,
  MOCK_SALES_IDS,
  PHARMACIST_MOCK_USER,
} from '../../../mocks/salesSeed';
import { loginMockSalesUser } from '../../../test/loginMockSalesUser';
import { useAuthStore } from '../../../stores/authStore';
import { useCartStore } from '../../../stores/cartStore';
import { renderWithProviders } from '../../../test/renderWithProviders';
import type {
  CurrentUser,
  ErpRuntimeMode,
  ProductUom,
} from '../../../types/api';
import { SalesOrderDetailPage } from './SalesOrderDetailPage';
import { SalesOrdersPage } from './SalesOrdersPage';

const server = setupServer(...handlers);
const initialAuthState = useAuthStore.getState();
const initialCartState = useCartStore.getState();

const ORDERS_PROPS = {
  ordersPath: '/sales-orders',
  buildOrderDetailPath: (id: string) => `/sales-orders/${id}`,
  buildInvoiceDetailPath: (id: string) => `/sales-invoices/${id}`,
};

async function seedUserSession(
  baseUser: CurrentUser,
  runtimeMode: ErpRuntimeMode,
  activeBranchId: string | null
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

function renderSalesRoutes(initialEntry = '/sales-orders') {
  return renderWithProviders(
    <Routes>
      <Route
        path="/sales-orders"
        element={<SalesOrdersPage {...ORDERS_PROPS} />}
      />
      <Route
        path="/sales-orders/:id"
        element={<SalesOrderDetailPage {...ORDERS_PROPS} />}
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
  toast.dismiss();
  server.resetHandlers();
  posSessionStorage.clearAllPosSessionStorage();
  tokenStorage.clearTokens();
  useAuthStore.setState(initialAuthState, true);
  useCartStore.setState(initialCartState, true);
  cleanup();
});

afterAll(() => server.close());

describe('SalesOrdersPage & SalesOrderDetailPage', () => {
  it('drops cached order data when its branch is removed from a refreshed session', async () => {
    await seedUserSession(ADMIN_MOCK_USER, 'Cloud', null);
    renderSalesRoutes('/sales-orders/' + MOCK_SALES_IDS.ORDER_DT_DRAFT);
    await screen.findByRole('heading', { name: /POS-MED-DT-0003/ });
    const current = useAuthStore.getState().currentUser;
    if (!current) throw new Error('Missing user');
    act(() =>
      useAuthStore.getState().syncCurrentUser({
        ...current,
        branch_scope: 'ASSIGNED',
        branch_ids: [MOCK_BRANCH_IDS.ALEXANDRIA],
      })
    );
    expect(screen.queryByText(/POS-MED-DT-0003/)).toBeNull();
    expect(
      within(screen.getByRole('alert')).getByText('Branch access restricted')
    ).toBeTruthy();
  });
  it('scopes the Cloud history selector to assigned branches without changing the terminal', async () => {
    const user = userEvent.setup();
    await seedUserSession(ADMIN_MOCK_USER, 'Cloud', MOCK_BRANCH_IDS.DOWNTOWN);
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
    renderSalesRoutes();
    expect(await screen.findByText('POS-MED-DT-0003')).toBeDefined();
    const select = screen.getByLabelText('Branch');
    await waitFor(() => expect(select).toHaveProperty('length', 2));
    expect(select).toHaveProperty('value', MOCK_BRANCH_IDS.DOWNTOWN);
    expect(screen.queryByText('POS-MED-ALX-0001')).toBeNull();
    await user.selectOptions(select, MOCK_BRANCH_IDS.ALEXANDRIA);
    expect(await screen.findByText('POS-MED-ALX-0001')).toBeDefined();
    expect(screen.queryByText('POS-MED-DT-0003')).toBeNull();
    expect(useAuthStore.getState().activeBranchId).toBe(
      MOCK_BRANCH_IDS.DOWNTOWN
    );
  });
  it('restores the initial history branch when All branches is explicitly selected', async () => {
    const user = userEvent.setup();
    await seedUserSession(ADMIN_MOCK_USER, 'Cloud', MOCK_BRANCH_IDS.DOWNTOWN);
    renderSalesRoutes();
    await screen.findByText('POS-MED-DT-0003');
    const select = screen.getByLabelText('Branch');
    await waitFor(() =>
      expect(select).toHaveProperty('value', MOCK_BRANCH_IDS.DOWNTOWN)
    );
    await user.selectOptions(select, '');
    await screen.findByText('POS-MED-ALX-0001');
    await user.click(screen.getByRole('button', { name: 'Clear filters' }));
    expect(select).toHaveProperty('value', MOCK_BRANCH_IDS.DOWNTOWN);
    await waitFor(() =>
      expect(screen.queryByText('POS-MED-ALX-0001')).toBeNull()
    );
    expect(screen.queryByRole('button', { name: 'Clear filters' })).toBeNull();
  });
  it('enforces Cloud read-only mode, grants BranchLocal Pharmacist POS write controls, and shows read-only notice when sales:write is missing', async () => {
    await seedUserSession(ADMIN_MOCK_USER, 'Cloud', null);
    renderSalesRoutes();

    expect(await screen.findByText(/Read-only sales orders/i)).toBeTruthy();
    expect(
      screen.getByText(/only available on BranchLocal terminals/i)
    ).toBeTruthy();
    expect(screen.queryByRole('tab', { name: /New Draft/i })).toBeNull();
    expect(screen.queryByRole('button', { name: /New Draft/i })).toBeNull();
    expect(await screen.findByText('POS-MED-DT-0003')).toBeTruthy();

    cleanup();

    // Pharmacist on BranchLocal has sales:write and full POS write parity
    const pharmacist = await seedUserSession(
      PHARMACIST_MOCK_USER,
      'BranchLocal',
      MOCK_BRANCH_IDS.DOWNTOWN
    );
    expect(pharmacist.scopes).toContain('sales:write');
    renderSalesRoutes();
    expect(await screen.findByText('POS-MED-DT-0003')).toBeTruthy();
    expect(screen.queryByText(/Read-only sales orders/i)).toBeNull();
    expect(screen.queryByText(/sales:write is required/i)).toBeNull();
    expect(screen.getByRole('button', { name: /^New Draft$/i })).toBeTruthy();
    expect(
      screen.getByRole('tab', { name: /New Draft \/ POS Cart/i })
    ).toBeTruthy();

    cleanup();

    // Pharmacist on BranchLocal also gets full draft edit/checkout/cancel controls on detail route
    renderSalesRoutes(`/sales-orders/${MOCK_SALES_IDS.ORDER_DT_DRAFT}`);
    expect(
      await screen.findByRole('heading', { name: 'POS-MED-DT-0003' })
    ).toBeTruthy();
    expect(screen.queryByText(/Draft is read-only/i)).toBeNull();
    expect(
      screen.getByRole('button', { name: /Save Line Changes/i })
    ).toBeTruthy();
    expect(
      screen.getByRole('button', { name: /Proceed to Cash Checkout/i })
    ).toBeTruthy();
    expect(screen.getByRole('button', { name: /Cancel Draft/i })).toBeTruthy();

    cleanup();

    // Dedicated check: an actor on BranchLocal genuinely lacking sales:write sees read-only notice
    useAuthStore.setState({
      currentUser: {
        ...pharmacist,
        scopes: ['inventory:read', 'inventory:write', 'sales:read'],
      },
      organizationCode: 'MEDCARE',
      activeBranchId: MOCK_BRANCH_IDS.DOWNTOWN,
      isAuthenticated: true,
      isInitializing: false,
      initError: null,
    });
    renderSalesRoutes();
    expect(await screen.findByText(/Read-only sales orders/i)).toBeTruthy();
    expect(screen.getByText(/sales:write is required/i)).toBeTruthy();
    expect(screen.queryByRole('tab', { name: /New Draft/i })).toBeNull();
    expect(screen.queryByRole('button', { name: /New Draft/i })).toBeNull();
  });

  it('supports loading skeleton, error retry, Orders History filters, empty state, and 1-based pagination', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true });
    try {
      const user = userEvent.setup({
        advanceTimers: (ms) => vi.advanceTimersByTime(ms),
      });
      await seedUserSession(ADMIN_MOCK_USER, 'Cloud', null);

      let failFirst = true;
      let sawFirstGate = false;
      let releaseFirstGate: (() => void) | null = null;
      server.use(
        http.get('*/api/v1/sales-orders', async () => {
          if (failFirst) {
            failFirst = false;
            sawFirstGate = true;
            await new Promise<void>((resolve) => {
              releaseFirstGate = resolve;
            });
            return HttpResponse.json(
              {
                error: {
                  code: 'INTERNAL_SERVER_ERROR',
                  message: 'Temporary orders outage',
                  details: [],
                  trace_id: 'trace-list-500',
                },
              },
              { status: 500 }
            );
          }
          return undefined;
        })
      );

      renderSalesRoutes();
      await waitFor(() => {
        expect(sawFirstGate).toBe(true);
      });
      expect(screen.queryByLabelText(/Loading orders/i)).toBeNull();

      await act(async () => {
        await vi.advanceTimersByTimeAsync(150);
      });
      expect(screen.getByLabelText(/Loading orders/i)).toBeTruthy();

      await act(async () => {
        releaseFirstGate?.();
      });
      expect(await screen.findByText(/Temporary orders outage/i)).toBeTruthy();
      expect(
        screen.getByText('trace-list-500').parentElement?.textContent
      ).toBe('Support ref: trace-list-500');

      await user.click(screen.getByRole('button', { name: /Retry/i }));
      expect(await screen.findByText('POS-MED-DT-0003')).toBeTruthy();

      // Filter by status = DRAFT
      await user.selectOptions(screen.getByLabelText(/^Status$/i), 'DRAFT');
      await waitFor(() => {
        expect(screen.queryByText('POS-MED-DT-0001')).toBeNull();
      });
      expect(screen.getByText('POS-MED-DT-0003')).toBeTruthy();

      // Future dates cannot be used to generate an empty history request.
      const from = screen.getByLabelText(/From date/i);
      expect(from).toHaveProperty('max', getTodayLocalIsoDate());
      await user.type(from, '2099-01-01');
      expect(from).toHaveProperty('value', '');
      expect(screen.getByText('POS-MED-DT-0003')).toBeTruthy();
      // A valid historical end date still reaches the empty state.
      await user.type(screen.getByLabelText(/To date/i), '2000-01-01');
      expect(await screen.findByText(/No sales orders found/i)).toBeTruthy();
      const clearButtons = screen.getAllByRole('button', {
        name: /Clear filters/i,
      });
      expect(clearButtons.length).toBeGreaterThanOrEqual(1);
      await user.click(clearButtons[0]!);
      expect(await screen.findByText('POS-MED-DT-0001')).toBeTruthy();

      // Verify 1-based pagination page 1 -> page 2
      server.use(
        http.get('*/api/v1/sales-orders', ({ request }) => {
          const page = Number(
            new URL(request.url).searchParams.get('page') ?? '1'
          );
          return HttpResponse.json({
            items: [
              {
                sales_order_id: `22222222-9999-4111-8111-00000000090${page}`,
                branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
                order_no: `POS-MED-DT-PAGE-${page}`,
                channel: 'POS',
                order_status: 'DRAFT',
                currency_code: 'EGP',
                estimated_grand_total: 100,
                line_count: 1,
                created_by_employee_id: 'emp-1',
                created_at: '2026-11-30T10:00:00Z',
                completed_at: null,
              },
            ],
            page,
            page_size: 25,
            total_count: 30,
            next_cursor: page === 1 ? '2' : null,
          });
        })
      );

      await user.selectOptions(
        screen.getByLabelText(/^Branch$/i),
        MOCK_BRANCH_IDS.DOWNTOWN
      );
      expect(await screen.findByText('POS-MED-DT-PAGE-1')).toBeTruthy();
      await user.click(screen.getByRole('button', { name: /Next page/i }));
      expect(await screen.findByText('POS-MED-DT-PAGE-2')).toBeTruthy();
    } finally {
      vi.useRealTimers();
    }
  });

  it('creates a BranchLocal Cashier draft with strict sellable UOM filtering, persists cart across refresh, clears cart on save, and opens detail route', async () => {
    const user = userEvent.setup();
    await seedUserSession(
      CASHIER_MOCK_USER,
      'BranchLocal',
      MOCK_BRANCH_IDS.DOWNTOWN
    );

    const mixedUoms: ProductUom[] = [
      {
        product_uom_id: MOCK_PRODUCT_UOM_IDS.AUGMENTIN_BOX,
        product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
        uom_code: 'BOX',
        display_name: 'Box of 14',
        conversion_to_base: 14,
        sale_unit_price: 138,
        is_base: false,
        is_sellable: true,
        is_purchasable: true,
        is_active: true,
        updated_at: '2026-11-25T10:00:00+00:00',
      },
      {
        product_uom_id: 'uom-non-sellable',
        product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
        uom_code: 'CASE',
        display_name: 'Wholesale Case',
        conversion_to_base: 140,
        sale_unit_price: 1200,
        is_base: false,
        is_sellable: false,
        is_purchasable: true,
        is_active: true,
        updated_at: '2026-11-25T10:00:00+00:00',
      },
      {
        product_uom_id: 'uom-null-price',
        product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
        uom_code: 'TAB',
        display_name: 'Unpriced Tablet',
        conversion_to_base: 1,
        sale_unit_price: null,
        is_base: true,
        is_sellable: true,
        is_purchasable: false,
        is_active: true,
        updated_at: '2026-11-25T10:00:00+00:00',
      },
      {
        product_uom_id: 'uom-inactive',
        product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
        uom_code: 'OLD',
        display_name: 'Archived Pack',
        conversion_to_base: 7,
        sale_unit_price: 65,
        is_base: false,
        is_sellable: true,
        is_purchasable: false,
        is_active: false,
        updated_at: '2026-11-25T10:00:00+00:00',
      },
    ];

    server.use(
      http.get('*/api/v1/products', ({ request }) => {
        const search =
          new URL(request.url).searchParams
            .get('search')
            ?.trim()
            .toLowerCase() ?? '';
        const activeItems = INITIAL_PRODUCTS.filter((p) => {
          if (!p.is_active) return false;
          if (!search) return true;
          return (
            p.name.toLowerCase().includes(search) ||
            p.sku.toLowerCase().includes(search) ||
            (p.barcode ?? '').toLowerCase().includes(search)
          );
        }).map((item) =>
          item.product_id === MOCK_PRODUCT_IDS.AUGMENTIN_1G
            ? { ...item, uoms: [] }
            : item
        );
        return HttpResponse.json({
          items: activeItems,
          page: 1,
          page_size: 20,
          total_count: activeItems.length,
          next_cursor: null,
        });
      }),
      http.get(`*/api/v1/products/${MOCK_PRODUCT_IDS.AUGMENTIN_1G}/uoms`, () =>
        HttpResponse.json(mixedUoms)
      )
    );

    const firstMount = renderSalesRoutes();
    await user.click(
      await screen.findByRole('tab', { name: /New Draft \/ POS Cart/i })
    );

    await user.type(screen.getByLabelText(/Search catalog/i), 'MED-AUG-1000');
    await waitFor(() => {
      const list = screen.getByRole('list', { name: /Catalog products/i });
      expect(within(list).queryByText(/Panadol Extra 500mg/i)).toBeNull();
      expect(
        within(list).getByText(/Augmentin 1g Film-Coated Tablets/i)
      ).toBeTruthy();
    });
    const catalogList = screen.getByRole('list', {
      name: /Catalog products/i,
    });
    await user.click(
      within(catalogList).getByRole('button', { name: /^Select$/i })
    );

    // ONLY active sellable UOM with non-null sale_unit_price is listed
    const uomSelect = await screen.findByLabelText(
      /Sellable unit for Augmentin/i
    );
    const optionTexts = within(uomSelect)
      .getAllByRole('option')
      .map((opt) => opt.textContent ?? '');
    expect(optionTexts).toHaveLength(1);
    expect(optionTexts[0]).toContain('Box of 14 (BOX)');
    expect(optionTexts[0]).not.toContain('EGP');
    expect(optionTexts.join(' ')).not.toContain('Wholesale Case');
    expect(optionTexts.join(' ')).not.toContain('Unpriced Tablet');
    expect(optionTexts.join(' ')).not.toContain('Archived Pack');

    const qtyInput = screen.getByLabelText(
      /^Quantity for Augmentin 1g Film-Coated Tablets$/i
    );
    await user.clear(qtyInput);
    await user.type(qtyInput, '2');
    await user.click(screen.getByRole('button', { name: /\+ Add/i }));
    expect(useCartStore.getState().items).toHaveLength(1);

    expect(screen.getAllByText(/EGP 276\.00/).length).toBeGreaterThan(0);

    // Simulate browser refresh: reset in-memory Zustand state (keeping sessionStorage) and remount
    firstMount.unmount();
    useCartStore.setState(initialCartState, true);

    renderSalesRoutes();
    await user.click(
      await screen.findByRole('tab', { name: /New Draft \/ POS Cart/i })
    );

    const hydratedInput = await screen.findByLabelText(
      /Quantity for Augmentin 1g Film-Coated Tablets/i
    );
    expect(hydratedInput instanceof HTMLInputElement).toBe(true);
    if (hydratedInput instanceof HTMLInputElement) {
      expect(hydratedInput.value).toBe('2');
    }

    let releaseSave = () => {};
    const saveGate = new Promise<void>((resolve) => {
      releaseSave = resolve;
    });
    server.use(
      http.post('*/api/v1/sales-orders', async () => {
        await saveGate;
      })
    );
    // Save Draft -> locks cart controls until the server confirms.
    await user.click(screen.getByRole('button', { name: /Save Draft/i }));
    try {
      expect(hydratedInput.matches(':disabled')).toBe(true);
      expect(
        screen.getByLabelText(/Search catalog/i).matches(':disabled')
      ).toBe(true);
      expect(
        screen
          .getByRole('button', { name: /Remove Augmentin/i })
          .matches(':disabled')
      ).toBe(true);
    } finally {
      releaseSave();
    }

    expect(
      await screen.findByRole('heading', { name: /POS-MED-DT-/i })
    ).toBeTruthy();
    expect(useCartStore.getState().items).toHaveLength(0);
    await user.click(screen.getByRole('button', { name: 'Copy order number' }));
    expect(await navigator.clipboard.readText()).toMatch(/^POS-MED-DT-/);
    expect(screen.getAllByText(/EGP 276\.00/).length).toBeGreaterThanOrEqual(1);
  });

  it('uses the saved draft currency for catalog previews and line prices', async () => {
    const user = userEvent.setup();
    await seedUserSession(
      CASHIER_MOCK_USER,
      'BranchLocal',
      MOCK_BRANCH_IDS.DOWNTOWN
    );
    const orderId = MOCK_SALES_IDS.ORDER_DT_DRAFT;
    const draft = createInitialSalesDataset().orders.find(
      (order) => order.sales_order_id === orderId
    );
    if (!draft) throw new Error('Expected the seeded draft');
    server.use(
      http.get(`*/api/v1/sales-orders/${orderId}`, () =>
        HttpResponse.json({ ...draft, currency_code: 'SAR' })
      )
    );
    renderSalesRoutes(`/sales-orders/${orderId}`);
    await screen.findByRole('heading', { name: draft.order_no });
    expect(screen.getAllByText('SAR 138.00').length).toBeGreaterThan(0);
    await user.type(screen.getByLabelText(/Search catalog/i), 'MED-AUG-1000');
    await waitFor(() => {
      const list = screen.getByRole('list', { name: /Catalog products/i });
      expect(within(list).queryByText(/Panadol Extra 500mg/i)).toBeNull();
    });
    const list = screen.getByRole('list', { name: /Catalog products/i });
    await user.click(within(list).getByRole('button', { name: /^Select$/i }));
    const units = await screen.findByLabelText(/Sellable unit for Augmentin/i);
    expect(
      within(units).getByRole('option', { name: /Box of 14.*SAR 138\.00/i })
    ).toBeTruthy();
    expect(screen.queryByText(/EGP/)).toBeNull();
  });

  it('isolates POS cart and order history when switching active branch', async () => {
    const user = userEvent.setup();
    const resolved = await seedUserSession(
      ADMIN_MOCK_USER,
      'BranchLocal',
      MOCK_BRANCH_IDS.DOWNTOWN
    );
    useAuthStore.setState({
      currentUser: {
        ...resolved,
        branch_scope: 'ASSIGNED',
        branch_ids: [MOCK_BRANCH_IDS.DOWNTOWN],
      },
      activeBranchId: MOCK_BRANCH_IDS.DOWNTOWN,
    });

    renderSalesRoutes();
    expect(await screen.findByText('POS-MED-DT-0003')).toBeTruthy();
    expect(screen.queryByText('POS-MED-ALX-0002')).toBeNull();

    await user.click(
      screen.getByRole('tab', { name: /New Draft \/ POS Cart/i })
    );
    const catalogList = await screen.findByRole('list', {
      name: /Catalog products/i,
    });
    const selectButtons = within(catalogList).getAllByRole('button', {
      name: /^Select$/i,
    });
    expect(selectButtons.length).toBeGreaterThan(0);
    await user.click(selectButtons[0]!);
    await user.click(await screen.findByRole('button', { name: /\+ Add/i }));
    expect(useCartStore.getState().items).toHaveLength(1);

    // Switch active branch grant -> cart clears & history switches cleanly without stale Downtown rows
    act(() => {
      useAuthStore.setState({
        currentUser: {
          ...resolved,
          branch_scope: 'ASSIGNED',
          branch_ids: [MOCK_BRANCH_IDS.ALEXANDRIA],
        },
        activeBranchId: MOCK_BRANCH_IDS.ALEXANDRIA,
      });
    });

    await waitFor(() => {
      expect(useCartStore.getState().items).toHaveLength(0);
      expect(screen.getByText(/POS cart is empty/i)).toBeTruthy();
    });

    await user.click(screen.getByRole('tab', { name: /Orders History/i }));
    expect(await screen.findByText('Branch access restricted')).toBeTruthy();
    expect(screen.queryByText('POS-MED-ALX-0002')).toBeNull();
    expect(screen.queryByText('POS-MED-DT-0003')).toBeNull();
  });

  it('uses enrolled BranchLocal node branch for ALL-scope Admin with null activeBranchId', async () => {
    const user = userEvent.setup();
    await seedUserSession(ADMIN_MOCK_USER, 'BranchLocal', null);
    renderSalesRoutes();
    await user.click(
      await screen.findByRole('tab', { name: /New Draft \/ POS Cart/i })
    );
    expect(
      await screen.findByText(/Active branch: MedCare - Downtown Flagship/i)
    ).toBeTruthy();
    const list = await screen.findByRole('list', { name: /Catalog products/i });
    const selectButtons = within(list).getAllByRole('button', {
      name: /^Select$/i,
    });
    await user.click(selectButtons[0]!);
    await user.click(await screen.findByRole('button', { name: /\+ Add/i }));
    await user.click(screen.getByRole('button', { name: /Save Draft/i }));
    expect(
      await screen.findByRole('heading', { name: /POS-MED-DT-/i })
    ).toBeTruthy();
    expect(
      screen.getByRole('button', { name: /Proceed to Cash Checkout/i })
    ).toBeTruthy();
  });

  it('prevents duplicate cancellation requests and shows a preset 422 reason issue in the banner', async () => {
    const user = userEvent.setup();
    await seedUserSession(
      CASHIER_MOCK_USER,
      'BranchLocal',
      MOCK_BRANCH_IDS.DOWNTOWN
    );
    let count = 0;
    server.use(
      http.post('*/api/v1/sales-orders/:id/cancel', () => {
        count++;
        return HttpResponse.json(
          {
            error: {
              code: 'VALIDATION_ERROR',
              message: 'Validation failed.',
              details: [{ field: 'reason', issue: 'Select another reason.' }],
              trace_id: 'mock-preset',
            },
          },
          { status: 422 }
        );
      })
    );
    renderSalesRoutes('/sales-orders/' + MOCK_SALES_IDS.ORDER_DT_DRAFT);
    await user.click(
      await screen.findByRole('button', { name: /Cancel Draft/i })
    );
    const choice = screen.getByLabelText('Cancellation reason (optional)');
    await user.selectOptions(choice, 'Item out of stock');
    const form = choice.closest('form');
    if (!form) throw new Error('Missing cancellation form');
    await act(async () => {
      form.requestSubmit();
      form.requestSubmit();
    });
    expect(await screen.findByText('Cancellation failed')).toBeTruthy();
    expect(count).toBe(1);
    expect(screen.getByText('Select another reason.')).toBeTruthy();
    await user.selectOptions(choice, 'OTHER');
    expect(screen.queryByText('Cancellation failed')).toBeNull();
  });

  it('submits an empty cancellation with an idempotency header and no hidden reason after Escape', async () => {
    const user = userEvent.setup();
    await seedUserSession(
      CASHIER_MOCK_USER,
      'BranchLocal',
      MOCK_BRANCH_IDS.DOWNTOWN
    );
    const bodies: unknown[] = [];
    server.use(
      http.post('*/api/v1/sales-orders/:id/cancel', async ({ request }) => {
        bodies.push({
          body: await request.clone().json(),
          key: request.headers.get('Idempotency-Key'),
        });
      })
    );
    renderSalesRoutes('/sales-orders/' + MOCK_SALES_IDS.ORDER_DT_DRAFT);
    const cancel = await screen.findByRole('button', { name: /Cancel Draft/i });
    await user.click(cancel);
    await user.selectOptions(
      screen.getByLabelText('Cancellation reason (optional)'),
      'OTHER'
    );
    await user.type(
      screen.getByLabelText('Specify cancellation reason'),
      'Discard'
    );
    await user.keyboard('{Escape}');
    await user.click(cancel);
    await user.click(
      screen.getByRole('button', { name: 'Confirm Cancellation' })
    );
    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull());
    expect(bodies).toEqual([{ body: {}, key: expect.stringMatching(/.+/) }]);
  });
  it('edits a draft order, highlights server repricing deltas, enables Wave 4 checkout CTA when clean, and cancels via modal with Escape support', async () => {
    const user = userEvent.setup();
    await seedUserSession(
      CASHIER_MOCK_USER,
      'BranchLocal',
      MOCK_BRANCH_IDS.DOWNTOWN
    );

    renderSalesRoutes(`/sales-orders/${MOCK_SALES_IDS.ORDER_DT_DRAFT}`);

    expect(
      await screen.findByRole('heading', { name: 'POS-MED-DT-0003' })
    ).toBeTruthy();

    const checkoutBtn = screen.getByRole('button', {
      name: /Proceed to Cash Checkout/i,
    });
    expect(checkoutBtn instanceof HTMLButtonElement).toBe(true);
    if (checkoutBtn instanceof HTMLButtonElement) {
      expect(checkoutBtn.disabled).toBe(false);
    }

    // Change server price before saving updated line quantity
    setMockSalesProductPrice(
      MOCK_PRODUCT_IDS.AUGMENTIN_1G,
      MOCK_PRODUCT_UOM_IDS.AUGMENTIN_BOX,
      155.0
    );

    const augQtyInput = screen.getByLabelText(
      /Quantity for Augmentin 1g Film-Coated Tablets/i
    );
    await user.clear(augQtyInput);
    await user.type(augQtyInput, '2');

    await user.click(
      screen.getByRole('button', { name: /Save Line Changes/i })
    );

    expect(await screen.findByText(/Server repricing detected/i)).toBeTruthy();
    expect(screen.getByText(/EGP 138\.00/)).toBeTruthy();
    expect(screen.getAllByText(/EGP 155\.00/).length).toBeGreaterThanOrEqual(1);

    // Open Cancel Draft modal and verify Escape dismisses it cleanly
    await user.click(screen.getByRole('button', { name: /Cancel Draft/i }));
    expect(
      screen.getByRole('dialog', { name: /Cancel POS-MED-DT-0003\?/i })
    ).toBeTruthy();
    await user.keyboard('{Escape}');
    await waitFor(() => {
      expect(screen.queryByRole('dialog')).toBeNull();
    });

    // Re-open Cancel Draft modal, enter reason, and confirm cancellation
    await user.click(screen.getByRole('button', { name: /Cancel Draft/i }));
    const choice = screen.getByLabelText('Cancellation reason (optional)');
    expect(choice).toHaveProperty('value', '');
    await user.selectOptions(choice, 'OTHER');
    const reason = screen.getByLabelText('Specify cancellation reason');
    expect(reason).toHaveProperty('maxLength', 500);
    await user.type(reason, '   ');
    await user.click(
      screen.getByRole('button', { name: /Confirm Cancellation/i })
    );
    expect(
      await screen.findByText('Please enter a cancellation reason.')
    ).toBeTruthy();
    await user.type(reason, 'Customer cancelled request ');
    expect(screen.getByText('30/500')).toBeTruthy();
    const payloads: unknown[] = [];
    server.use(
      http.post('*/api/v1/sales-orders/:id/cancel', async ({ request }) => {
        payloads.push(await request.clone().json());
        if (payloads.length === 1)
          return HttpResponse.json(
            {
              error: {
                code: 'VALIDATION_ERROR',
                message: 'Check input',
                details: [{ field: 'reason', issue: 'Provide more detail.' }],
                trace_id: 'mock-reason',
              },
            },
            { status: 422 }
          );
      })
    );
    await user.click(
      screen.getByRole('button', { name: /Confirm Cancellation/i })
    );
    expect(await screen.findByText('Provide more detail.')).toBeTruthy();
    expect(reason).toHaveProperty('value', '   Customer cancelled request ');
    expect(payloads).toEqual([{ reason: 'Customer cancelled request' }]);
    await user.selectOptions(choice, 'Duplicate draft order');
    expect(screen.queryByLabelText('Specify cancellation reason')).toBeNull();
    await user.click(
      screen.getByRole('button', { name: /Confirm Cancellation/i })
    );

    await waitFor(() => {
      expect(screen.queryByRole('dialog')).toBeNull();
    });
    expect(payloads).toEqual([
      { reason: 'Customer cancelled request' },
      { reason: 'Duplicate draft order' },
    ]);
    expect(screen.getAllByText('Cancelled').length).toBeGreaterThanOrEqual(1);
    expect(
      screen.queryByRole('button', { name: /Save Line Changes/i })
    ).toBeNull();
  });

  it('locks draft lines during save and preserves the submitted values after failure', async () => {
    const user = userEvent.setup();
    await seedUserSession(
      CASHIER_MOCK_USER,
      'BranchLocal',
      MOCK_BRANCH_IDS.DOWNTOWN
    );
    let releaseSave = () => {};
    const saveGate = new Promise<void>((resolve) => {
      releaseSave = resolve;
    });
    server.use(
      http.put(
        '*/api/v1/sales-orders/:id/lines',
        async () => {
          await saveGate;
          return HttpResponse.error();
        },
        { once: true }
      )
    );
    renderSalesRoutes(`/sales-orders/${MOCK_SALES_IDS.ORDER_DT_DRAFT}`);
    const qty = await screen.findByLabelText(/Quantity for Augmentin/i);
    await user.clear(qty);
    await user.type(qty, '3');
    const save = screen.getByRole('button', { name: /Save Line Changes/i });
    await user.click(save);
    try {
      expect(qty.matches(':disabled')).toBe(true);
      expect(
        screen.getByLabelText(/Search catalog/i).matches(':disabled')
      ).toBe(true);
      expect(
        screen
          .getByRole('button', { name: /Remove Augmentin/i })
          .matches(':disabled')
      ).toBe(true);
    } finally {
      releaseSave();
    }
    await screen.findByText(/Could not update draft lines/i);
    expect(qty.matches(':disabled')).toBe(false);
    expect(screen.getByDisplayValue('3')).toBe(qty);
    await user.clear(qty);
    await user.type(qty, '4');
    await user.click(save);
    await waitFor(() =>
      expect(
        screen
          .getByRole('button', { name: /Proceed to Cash Checkout/i })
          .matches(':disabled')
      ).toBe(false)
    );
    expect(screen.getByDisplayValue('4')).toBeTruthy();
    expect(screen.queryByText(/Server repricing detected/i)).toBeNull();
  });

  it('maps 403 FORBIDDEN_BRANCH, 404 NOT_FOUND, 409 INVALID_STATE_TRANSITION, and 422 VALIDATION_ERROR cleanly', async () => {
    const user = userEvent.setup();
    await seedUserSession(
      CASHIER_MOCK_USER,
      'BranchLocal',
      MOCK_BRANCH_IDS.DOWNTOWN
    );

    // 403 FORBIDDEN_BRANCH
    renderSalesRoutes(`/sales-orders/${MOCK_SALES_IDS.ORDER_ALX_DRAFT}`);
    expect(await screen.findByText(/Branch access restricted/i)).toBeTruthy();
    cleanup();

    // 404 NOT_FOUND
    renderSalesRoutes('/sales-orders/99999999-9999-4111-8111-999999999999');
    expect(await screen.findByText(/Sales order not found/i)).toBeTruthy();
    cleanup();

    // 422 VALIDATION_ERROR field mapping + 409 INVALID_STATE_TRANSITION banner on replace lines
    let responseMode: '422' | '409' = '422';
    server.use(
      http.put(
        `*/api/v1/sales-orders/${MOCK_SALES_IDS.ORDER_DT_DRAFT}/lines`,
        () => {
          if (responseMode === '422') {
            return HttpResponse.json(
              {
                error: {
                  code: 'VALIDATION_ERROR',
                  message: 'Line validation failed.',
                  trace_id: 'trace-edit-422',
                  details: [
                    {
                      field: 'lines[0].entered_qty',
                      issue: 'Entered quantity exceeds allowed lot limit.',
                    },
                  ],
                },
              },
              { status: 422 }
            );
          }
          return HttpResponse.json(
            {
              error: {
                code: 'INVALID_STATE_TRANSITION',
                message: 'Order was already completed on another terminal.',
                trace_id: 'trace-edit-409',
                details: [],
              },
            },
            { status: 409 }
          );
        }
      )
    );

    renderSalesRoutes(`/sales-orders/${MOCK_SALES_IDS.ORDER_DT_DRAFT}`);
    const qtyInput = await screen.findByLabelText(
      /Quantity for Augmentin 1g Film-Coated Tablets/i
    );
    await user.clear(qtyInput);
    await user.type(qtyInput, '3');
    await user.click(
      screen.getByRole('button', { name: /Save Line Changes/i })
    );

    expect(
      await screen.findByText(/Entered quantity exceeds allowed lot limit/i)
    ).toBeTruthy();

    responseMode = '409';
    await user.click(
      screen.getByRole('button', { name: /Save Line Changes/i })
    );
    expect(
      await screen.findByText(
        /Order was already completed on another terminal\./i
      )
    ).toBeTruthy();
    expect(screen.queryByText(/trace-edit-409|Support ref:/i)).toBeNull();
  });

  it('debounces catalog search typing, flushes immediately on Enter/Search without duplicates, and resets immediately on clear', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true });
    try {
      const user = userEvent.setup({ delay: null });
      await seedUserSession(
        CASHIER_MOCK_USER,
        'BranchLocal',
        MOCK_BRANCH_IDS.DOWNTOWN
      );

      const requestedSearches: Array<string | null> = [];
      server.use(
        http.get('*/api/v1/products', ({ request }) => {
          requestedSearches.push(
            new URL(request.url).searchParams.get('search')
          );
          return undefined;
        })
      );

      renderSalesRoutes();
      await user.click(
        await screen.findByRole('tab', { name: /New Draft \/ POS Cart/i })
      );
      await screen.findByText(/Panadol Extra 500mg/i);

      const searchInput = screen.getByLabelText(/Search catalog/i);
      requestedSearches.length = 0;

      // (a) Rapidly typing a product word fires only ONE request after debounce
      await user.type(searchInput, 'Augmentin');
      expect(requestedSearches).toEqual([]);

      await act(async () => {
        await vi.advanceTimersByTimeAsync(350);
      });
      await waitFor(() => {
        expect(requestedSearches).toEqual(['Augmentin']);
        expect(screen.queryByText(/Panadol Extra 500mg/i)).toBeNull();
        expect(
          screen.getByText(/Augmentin 1g Film-Coated Tablets/i)
        ).toBeTruthy();
      });

      // (c) Clearing search resets immediately without waiting for debounce
      requestedSearches.length = 0;
      await user.clear(searchInput);
      await waitFor(() => {
        expect(requestedSearches).toEqual([null]);
        expect(screen.getByText(/Panadol Extra 500mg/i)).toBeTruthy();
      });

      // (b1) Pressing Enter flushes immediately (0ms) and does not duplicate at 300ms
      requestedSearches.length = 0;
      await user.type(searchInput, 'Panadol');
      expect(requestedSearches).toEqual([]);

      await user.keyboard('{Enter}');
      await waitFor(() => {
        expect(requestedSearches).toEqual(['Panadol']);
        expect(
          screen.queryByText(/Augmentin 1g Film-Coated Tablets/i)
        ).toBeNull();
        expect(screen.getByText(/Panadol Extra 500mg/i)).toBeTruthy();
      });

      await act(async () => {
        await vi.advanceTimersByTimeAsync(400);
      });
      expect(requestedSearches).toEqual(['Panadol']);

      // Clear and verify (b2) clicking Search button flushes immediately without duplicate
      await user.clear(searchInput);
      await waitFor(() => {
        expect(
          screen.getByText(/Augmentin 1g Film-Coated Tablets/i)
        ).toBeTruthy();
      });

      requestedSearches.length = 0;
      await user.type(searchInput, 'Vitamin');
      expect(requestedSearches).toEqual([]);

      await user.click(screen.getByRole('button', { name: /^Search$/i }));
      await waitFor(() => {
        expect(requestedSearches).toEqual(['Vitamin']);
        expect(screen.queryByText(/Panadol Extra 500mg/i)).toBeNull();
        expect(screen.getByText(/Vitamin D3 5000 IU/i)).toBeTruthy();
      });

      await act(async () => {
        await vi.advanceTimersByTimeAsync(400);
      });
      expect(requestedSearches).toEqual(['Vitamin']);
    } finally {
      vi.useRealTimers();
    }
  });

  it('suppresses 0ms skeleton flash on fast catalog/UOM loads, shows delayed skeleton >=150ms, and never shows previous product UOMs when switching products', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true });
    try {
      const user = userEvent.setup({
        advanceTimers: (ms) => vi.advanceTimersByTime(ms),
      });
      await seedUserSession(
        CASHIER_MOCK_USER,
        'BranchLocal',
        MOCK_BRANCH_IDS.DOWNTOWN
      );

      let sawCatalogGate = false;
      let releaseCatalogGate: (() => void) | null = null;
      let sawAugmentinUoms = false;
      let releaseAugmentinUoms: (() => void) | null = null;
      let sawPanadolUoms = false;
      let releasePanadolUoms: (() => void) | null = null;

      server.use(
        http.get('*/api/v1/products', async () => {
          if (!sawCatalogGate) {
            sawCatalogGate = true;
            await new Promise<void>((resolve) => {
              releaseCatalogGate = resolve;
            });
          }
          const activeItems = INITIAL_PRODUCTS.filter((p) => p.is_active).map(
            (item) => ({ ...item, uoms: [] })
          );
          return HttpResponse.json({
            items: activeItems,
            page: 1,
            page_size: 20,
            total_count: activeItems.length,
            next_cursor: null,
          });
        }),
        http.get(
          `*/api/v1/products/${MOCK_PRODUCT_IDS.AUGMENTIN_1G}/uoms`,
          async () => {
            sawAugmentinUoms = true;
            await new Promise<void>((resolve) => {
              releaseAugmentinUoms = resolve;
            });
            return HttpResponse.json([
              {
                product_uom_id: MOCK_PRODUCT_UOM_IDS.AUGMENTIN_BOX,
                product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
                uom_code: 'BOX',
                display_name: 'Box of 14',
                conversion_to_base: 14,
                sale_unit_price: 138,
                is_base: false,
                is_sellable: true,
                is_purchasable: true,
                is_active: true,
                updated_at: '2026-11-25T10:00:00+00:00',
              },
            ]);
          }
        ),
        http.get(
          `*/api/v1/products/${MOCK_PRODUCT_IDS.PANADOL_EXTRA}/uoms`,
          async () => {
            sawPanadolUoms = true;
            await new Promise<void>((resolve) => {
              releasePanadolUoms = resolve;
            });
            return HttpResponse.json([
              {
                product_uom_id: MOCK_PRODUCT_UOM_IDS.PANADOL_BOX,
                product_id: MOCK_PRODUCT_IDS.PANADOL_EXTRA,
                uom_code: 'BOX',
                display_name: 'Panadol Box 24',
                conversion_to_base: 24,
                sale_unit_price: 45,
                is_base: false,
                is_sellable: true,
                is_purchasable: true,
                is_active: true,
                updated_at: '2026-11-25T10:00:00+00:00',
              },
            ]);
          }
        )
      );

      renderSalesRoutes();
      await user.click(
        await screen.findByRole('tab', { name: /New Draft \/ POS Cart/i })
      );

      // Catalog fast response (<150ms) never flashes Loading catalog skeleton
      await waitFor(() => {
        expect(sawCatalogGate).toBe(true);
      });
      await act(async () => {
        await vi.advanceTimersByTimeAsync(50);
      });
      expect(screen.queryByLabelText(/Loading catalog/i)).toBeNull();
      await act(async () => {
        releaseCatalogGate?.();
      });

      const catalogList = await screen.findByRole('list', {
        name: /Catalog products/i,
      });
      const augmentinItem = within(catalogList)
        .getByText(/Augmentin 1g Film-Coated Tablets/i)
        .closest('li');
      const panadolItem = within(catalogList)
        .getByText(/Panadol Extra 500mg/i)
        .closest('li');
      if (!augmentinItem || !panadolItem) {
        throw new Error('Expected Augmentin and Panadol catalog items');
      }

      // Fast /uoms (<150ms) on Augmentin shows NO Skeleton flash
      await user.click(
        within(augmentinItem).getByRole('button', { name: /^Select$/i })
      );
      await waitFor(() => {
        expect(sawAugmentinUoms).toBe(true);
      });
      await act(async () => {
        await vi.advanceTimersByTimeAsync(50);
      });
      expect(
        screen.queryByRole('status', { name: 'Loading product units' })
      ).toBeNull();
      await act(async () => {
        releaseAugmentinUoms?.();
      });
      const augmentinSelect = await screen.findByLabelText(
        /Sellable unit for Augmentin 1g Film-Coated Tablets/i
      );
      expect(augmentinSelect.textContent).toContain('Box of 14 (BOX)');

      // Stage Panadol alongside Augmentin; Panadol's /uoms is delayed (>=150ms):
      // 1) Panadol's row never displays Augmentin's UOMs
      // 2) No skeleton before 150ms; Loading product units skeleton appears at >=150ms
      await user.click(
        within(panadolItem).getByRole('button', { name: /^Select$/i })
      );
      await waitFor(() => {
        expect(sawPanadolUoms).toBe(true);
      });
      expect(
        screen.queryByRole('status', { name: 'Loading product units' })
      ).toBeNull();

      await act(async () => {
        await vi.advanceTimersByTimeAsync(150);
      });
      expect(
        screen.getByRole('status', { name: 'Loading product units' })
      ).toBeTruthy();

      await act(async () => {
        releasePanadolUoms?.();
      });
      const panadolSelect = await screen.findByLabelText(
        /Sellable unit for Panadol Extra 500mg/i
      );
      expect(panadolSelect.textContent).toContain('Panadol Box 24 (BOX)');
      expect(panadolSelect.textContent).not.toContain('Box of 14');
      expect(
        screen.getByLabelText(
          /Sellable unit for Augmentin 1g Film-Coated Tablets/i
        ).textContent
      ).toContain('Box of 14 (BOX)');
    } finally {
      vi.useRealTimers();
    }
  });

  it('supports multi-select staging queue with BOX default, auto-clear & refocus, inline Clear button, and always-on GS1 DataMatrix burst scan', async () => {
    const user = userEvent.setup();
    await seedUserSession(
      CASHIER_MOCK_USER,
      'BranchLocal',
      MOCK_BRANCH_IDS.DOWNTOWN
    );

    const resolvedQueries: Array<{
      code: string | null;
      branchId: string | null;
    }> = [];
    server.use(
      http.get('*/api/v1/products/resolve-barcode', async ({ request }) => {
        const url = new URL(request.url);
        resolvedQueries.push({
          code: url.searchParams.get('code'),
          branchId: url.searchParams.get('branch_id'),
        });
        return undefined;
      })
    );

    renderSalesRoutes();
    await user.click(
      await screen.findByRole('tab', { name: /New Draft \/ POS Cart/i })
    );

    const searchInput = screen.getByLabelText(/Search catalog/i);
    expect(searchInput.getAttribute('data-barcode-input')).toBe('true');

    // Inline x Clear button appears when typing and refocuses input on click
    await user.type(searchInput, 'Augmentin');
    expect(
      screen.getAllByRole('button', { name: 'Clear search' })
    ).toHaveLength(1);
    const clearSearchBtn = screen.getByRole('button', {
      name: /Clear search/i,
    });
    await user.click(clearSearchBtn);
    expect(searchInput instanceof HTMLInputElement && searchInput.value).toBe(
      ''
    );
    expect(document.activeElement).toBe(searchInput);

    // Search and select Augmentin -> enqueued with smart default BOX (not TAB), search auto-cleared & refocused
    await user.type(searchInput, 'MED-AUG-1000');
    await waitFor(() => {
      const list = screen.getByRole('list', { name: /Catalog products/i });
      expect(within(list).queryByText(/Panadol Extra 500mg/i)).toBeNull();
    });
    const list = screen.getByRole('list', { name: /Catalog products/i });
    await user.click(within(list).getByRole('button', { name: /^Select$/i }));

    expect(searchInput instanceof HTMLInputElement && searchInput.value).toBe(
      ''
    );
    expect(document.activeElement).toBe(searchInput);
    expect(
      screen.getByRole('heading', { name: /Selected Drugs Queue/i })
    ).toBeTruthy();

    const augSelect = screen.getByLabelText(
      /Sellable unit for Augmentin 1g Film-Coated Tablets/i
    );
    expect(augSelect instanceof HTMLSelectElement && augSelect.value).toBe(
      MOCK_PRODUCT_UOM_IDS.AUGMENTIN_BOX
    );

    // Re-selecting Augmentin increments qty to 2 without duplicating row
    await user.click(
      within(
        screen
          .getByRole('list', { name: /Catalog products/i })
          .querySelectorAll('li')[0]!
      ).getByRole('button', { name: /^Select$/i })
    );
    const augQty = screen.getByLabelText(
      /^Quantity for Augmentin 1g Film-Coated Tablets$/i
    );
    expect(augQty instanceof HTMLInputElement && augQty.value).toBe('2');

    // Always-on GS1 DataMatrix burst scan (< 50ms + Enter) enqueues Panadol with GS1 badge & BOX UOM
    const panadolGs1 =
      ']c117280200010622100100002610MEDCARE-PAN-01\u001D21SN-LEAP';
    vi.useFakeTimers({ shouldAdvanceTime: true });
    try {
      act(() => {
        for (let i = 0; i < panadolGs1.length; i += 1) {
          if (i > 0) vi.advanceTimersByTime(10);
          searchInput.dispatchEvent(
            new KeyboardEvent('keydown', {
              key: panadolGs1[i],
              bubbles: true,
              cancelable: true,
            })
          );
        }
        vi.advanceTimersByTime(10);
        searchInput.dispatchEvent(
          new KeyboardEvent('keydown', {
            key: 'Enter',
            bubbles: true,
            cancelable: true,
          })
        );
      });
    } finally {
      vi.useRealTimers();
    }

    expect(
      await screen.findByText(/GS1 · Lot MEDCARE-PAN-01 · Exp 2027-03-31/i)
    ).toBeTruthy();
    expect(resolvedQueries[0]).toEqual({
      code: panadolGs1.replace(']c1', ']C1'),
      branchId: MOCK_BRANCH_IDS.DOWNTOWN,
    });
    expect(searchInput instanceof HTMLInputElement && searchInput.value).toBe(
      ''
    );
    expect(document.activeElement).toBe(searchInput);

    // Unmatched barcode scan shows warning toast WITHOUT clearing staged items
    const unknownBurst = ']d20199999999999999';
    vi.useFakeTimers({ shouldAdvanceTime: true });
    try {
      act(() => {
        for (let i = 0; i < unknownBurst.length; i += 1) {
          if (i > 0) vi.advanceTimersByTime(10);
          window.dispatchEvent(
            new KeyboardEvent('keydown', {
              key: unknownBurst[i],
              bubbles: true,
              cancelable: true,
            })
          );
        }
        vi.advanceTimersByTime(10);
        window.dispatchEvent(
          new KeyboardEvent('keydown', {
            key: 'Enter',
            bubbles: true,
            cancelable: true,
          })
        );
      });
    } finally {
      vi.useRealTimers();
    }

    expect(
      await screen.findByText(/No active product matched scanned barcode/i)
    ).toBeTruthy();
    expect(
      screen.getByLabelText(/^Quantity for Augmentin 1g Film-Coated Tablets$/i)
    ).toBeTruthy();
    expect(
      screen.getByLabelText(/^Quantity for Panadol Extra 500mg$/i)
    ).toBeTruthy();

    // Add All to Order commits both products to POS cart and clears staging queue
    await user.click(screen.getByRole('button', { name: /Add All to Order/i }));
    expect(
      screen.queryByRole('heading', { name: /Selected Drugs Queue/i })
    ).toBeNull();
    expect(useCartStore.getState().items).toHaveLength(2);
    expect(useCartStore.getState().items[0]).toMatchObject({
      productId: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
      productUomId: MOCK_PRODUCT_UOM_IDS.AUGMENTIN_BOX,
      quantity: 2,
    });
    expect(useCartStore.getState().items[1]).toMatchObject({
      productId: MOCK_PRODUCT_IDS.PANADOL_EXTRA,
      productUomId: MOCK_PRODUCT_UOM_IDS.PANADOL_BOX,
      quantity: 1,
    });
  });

  it('shows estimated VAT preview, supports Create & Checkout fast path (?checkout=1), and debounced Search order #', async () => {
    const user = userEvent.setup();
    await seedUserSession(
      CASHIER_MOCK_USER,
      'BranchLocal',
      MOCK_BRANCH_IDS.DOWNTOWN
    );

    // 1. Debounced Search order # filters client-side with page_size=200
    const observedListQueries: Array<{ pageSize: string | null }> = [];
    server.use(
      http.get('*/api/v1/sales-orders', ({ request }) => {
        const url = new URL(request.url);
        observedListQueries.push({
          pageSize: url.searchParams.get('page_size'),
        });
        return HttpResponse.json({
          items: [
            {
              sales_order_id: MOCK_SALES_IDS.ORDER_DT_DRAFT,
              branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
              order_no: 'SO-2026-MATCH',
              channel: 'POS',
              order_status: 'DRAFT',
              currency_code: 'EGP',
              estimated_grand_total: 100,
              line_count: 1,
              created_by_employee_id: ADMIN_MOCK_USER.employee_id,
              created_at: '2026-12-01T10:00:00Z',
              completed_at: null,
            },
            {
              sales_order_id: '22222222-8888-4111-8111-000000000099',
              branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
              order_no: 'SO-2026-OTHER',
              channel: 'POS',
              order_status: 'COMPLETED',
              currency_code: 'EGP',
              estimated_grand_total: 50,
              line_count: 1,
              created_by_employee_id: ADMIN_MOCK_USER.employee_id,
              created_at: '2026-12-01T11:00:00Z',
              completed_at: '2026-12-01T11:05:00Z',
            },
          ],
          page: 1,
          page_size: Number(url.searchParams.get('page_size') ?? '25'),
          total_count: 2,
          next_cursor: null,
        });
      })
    );

    renderSalesRoutes('/sales-orders');
    expect(await screen.findByText('SO-2026-MATCH')).toBeTruthy();
    expect(screen.getByText('SO-2026-OTHER')).toBeTruthy();

    await user.type(screen.getByLabelText('Search order #'), 'MATCH');
    await waitFor(() => {
      expect(observedListQueries.some((q) => q.pageSize === '200')).toBe(true);
      expect(screen.queryByText('SO-2026-OTHER')).toBeNull();
    });
    expect(screen.getByText('SO-2026-MATCH')).toBeTruthy();

    // 2. Cart VAT preview + Create & Checkout auto-opens CashCheckoutModal
    server.resetHandlers();
    useCartStore.setState({
      userId: useAuthStore.getState().currentUser?.user_id ?? null,
      branchId: MOCK_BRANCH_IDS.DOWNTOWN,
      items: [
        {
          productId: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
          productUomId: MOCK_PRODUCT_UOM_IDS.AUGMENTIN_BOX,
          productName: 'Augmentin 1g Film-Coated Tablets',
          uomName: 'BOX',
          sku: 'AUG-1G',
          quantity: 1,
          unitPrice: 100,
          taxRate: 0.14,
        },
      ],
    });
    posSessionStorage.writeCartSnapshot(
      useAuthStore.getState().currentUser?.user_id ?? '',
      MOCK_BRANCH_IDS.DOWNTOWN,
      useCartStore.getState().items
    );

    await user.click(screen.getByRole('button', { name: 'New Draft' }));
    expect(await screen.findByText('Estimated Tax')).toBeTruthy();
    expect(await screen.findByText('EGP 14.00')).toBeTruthy();
    expect(await screen.findByText('EGP 114.00')).toBeTruthy();

    await user.click(
      screen.getByRole('button', { name: /Create & Checkout/i })
    );
    expect(
      await screen.findByRole('dialog', { name: /Cash Checkout/i })
    ).toBeTruthy();
  });
});

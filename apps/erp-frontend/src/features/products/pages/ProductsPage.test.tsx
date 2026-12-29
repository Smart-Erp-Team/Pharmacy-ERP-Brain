/** @vitest-environment jsdom */
import { useNavigate, useLocation } from 'react-router-dom';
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
import { setupServer } from 'msw/node';
import { http, HttpResponse } from 'msw';
import { act, cleanup, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { DEFAULT_DEBOUNCE_DELAY_MS } from '../../../hooks/useDebouncedValue';
import { DEFAULT_LOADING_DELAY_MS } from '../../../hooks/useDelayedLoading';
import {
  brainHandlers,
  resetMockBrainState,
} from '../../../mocks/brainHandlers';
import {
  branchHandlers,
  MOCK_BRANCH_IDS,
  resetMockBranches,
} from '../../../mocks/branchHandlers';
import { tokenStorage } from '../../../lib/auth/tokenStorage';
import {
  INITIAL_CATEGORIES,
  INITIAL_PRODUCTS,
  ORGANIZATION_ID,
  productHandlers,
  resetMockCatalog,
} from '../../../mocks/productHandlers';
import { useAuthStore } from '../../../stores/authStore';
import { renderWithProviders } from '../../../test/renderWithProviders';
import type { CurrentUser } from '../../../types/api';
import { ProductsPage } from './ProductsPage';

const AUGMENTIN = INITIAL_PRODUCTS[0];
const server = setupServer(
  ...branchHandlers,
  ...productHandlers,
  ...brainHandlers
);

function requireInput(element: HTMLElement): HTMLInputElement {
  if (!(element instanceof HTMLInputElement)) {
    throw new Error('Expected HTMLInputElement');
  }
  return element;
}

function buildAuthUser(overrides: Partial<CurrentUser> = {}): CurrentUser {
  return {
    user_id: '11111111-4444-4111-8111-000000000001',
    employee_id: '11111111-3333-4111-8111-000000000001',
    organization_id: ORGANIZATION_ID,
    username: 'admin@medcare.test',
    role: 'Admin',
    branch_scope: 'ALL',
    branch_ids: [],
    scopes: [
      'user:admin',
      'inventory:read',
      'inventory:write',
      'sales:read',
      'sales:write',
    ],
    runtime_mode: 'Cloud',
    ...overrides,
  };
}

function seedAuth(
  overrides: Partial<CurrentUser> = {},
  activeBranchId: string | null = MOCK_BRANCH_IDS.DOWNTOWN
) {
  useAuthStore.setState({
    currentUser: buildAuthUser(overrides),
    organizationCode: 'MEDCARE',
    activeBranchId,
    isAuthenticated: true,
    isInitializing: false,
  });
}

describe('ProductsPage integration', () => {
  beforeAll(() => {
    server.listen({ onUnhandledRequest: 'error' });
  });

  afterAll(() => {
    server.close();
  });

  beforeEach(() => {
    resetMockCatalog();
    resetMockBranches();
    resetMockBrainState();
    tokenStorage.clearAllNodes();
    seedAuth();
  });

  afterEach(() => {
    vi.useRealTimers();
    server.resetHandlers();
    cleanup();
    useAuthStore.setState({
      currentUser: null,
      organizationCode: null,
      activeBranchId: null,
      isAuthenticated: false,
      isInitializing: false,
    });
  });

  it('preserves filters, page and unrelated query parameters on browser Back', async () => {
    const user = userEvent.setup();
    function HistoryControls() {
      const navigate = useNavigate();
      const location = useLocation();
      return (
        <>
          <button onClick={() => navigate(-1)}>Browser Back</button>
          <output data-testid="query">{location.search}</output>
          <ProductsPage />
        </>
      );
    }
    server.use(
      http.get('*/api/v1/products', ({ request }) => {
        const page = Number(new URL(request.url).searchParams.get('page'));
        return HttpResponse.json({
          items: [INITIAL_PRODUCTS[page - 1]],
          page,
          page_size: 25,
          total_count: 26,
          next_cursor: page === 1 ? '2' : null,
        });
      })
    );
    renderWithProviders(<HistoryControls />, {
      initialEntries: ['/products?keep=yes'],
    });
    await screen.findByRole('button', { name: AUGMENTIN.name });
    await user.click(
      within(
        screen.getByRole('group', { name: 'Product status filter' })
      ).getByRole('button', { name: 'All' })
    );
    await waitFor(() =>
      expect(
        screen
          .getByRole('button', { name: 'Next page' })
          .hasAttribute('disabled')
      ).toBe(false)
    );
    await user.click(screen.getByRole('button', { name: 'Next page' }));
    const product = INITIAL_PRODUCTS[1];
    await user.click(await screen.findByRole('button', { name: product.name }));
    await screen.findByRole('heading', { name: product.name });
    expect(screen.getByTestId('query').textContent).toBe(
      '?keep=yes&productId=' + product.product_id
    );
    await user.click(screen.getByRole('button', { name: 'Browser Back' }));
    await screen.findByRole('button', { name: product.name });
    expect(screen.getByTestId('query').textContent).toBe('?keep=yes');
    expect(screen.getByText('Page 2')).toBeDefined();
    expect(
      within(screen.getByRole('group', { name: 'Product status filter' }))
        .getByRole('button', { name: 'All' })
        .getAttribute('aria-pressed')
    ).toBe('true');
  });
  it('reads uppercase product links once and never requests the hidden list', async () => {
    const calls: string[] = [];
    server.use(
      http.get('*/api/v1/products/:id', ({ params }) => {
        calls.push(String(params.id));
        return undefined;
      }),
      http.get('*/api/v1/products', () => {
        calls.push('list');
        return undefined;
      })
    );
    renderWithProviders(<ProductsPage />, {
      initialEntries: [
        '/products?productId=' + AUGMENTIN.product_id.toUpperCase(),
      ],
    });
    await screen.findByRole('heading', { name: AUGMENTIN.name });
    expect(calls).toEqual([AUGMENTIN.product_id]);
  });
  it('does not restore another account’s search from a product history entry', async () => {
    const user = userEvent.setup();
    renderWithProviders(<ProductsPage />, {
      initialEntries: [
        {
          pathname: '/products',
          search: '?productId=' + AUGMENTIN.product_id,
          state: {
            catalog: {
              scope: 'different-user',
              searchTerm: 'private',
              page: 7,
              includeInactive: true,
            },
          },
        },
      ],
    });
    await screen.findByRole('heading', { name: AUGMENTIN.name });
    await user.click(screen.getByRole('button', { name: /back to products/i }));
    expect(await screen.findByLabelText('Search products')).toHaveProperty(
      'value',
      ''
    );
    expect(
      within(screen.getByRole('group', { name: 'Product status filter' }))
        .getByRole('button', { name: 'Active' })
        .getAttribute('aria-pressed')
    ).toBe('true');
  });
  it('closes the edit form on browser Back even when the product page stays mounted', async () => {
    const user = userEvent.setup();
    function History() {
      const navigate = useNavigate();
      return (
        <>
          <button data-testid="back" onClick={() => navigate(-1)}>
            Back
          </button>
          <ProductsPage />
        </>
      );
    }
    renderWithProviders(<History />, {
      initialEntries: [
        '/products',
        '/products?productId=' + AUGMENTIN.product_id,
      ],
    });
    await user.click(
      await screen.findByRole('button', { name: 'Edit product' })
    );
    expect(screen.getByRole('dialog')).toBeDefined();
    act(() => screen.getByTestId('back').click());
    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull());
    await screen.findByRole('heading', { name: 'Products' });
  });
  it('opens an inactive product from a cold URL outside the active list and copies its SKU', async () => {
    const user = userEvent.setup();
    const product = INITIAL_PRODUCTS[3];
    renderWithProviders(<ProductsPage />, {
      initialEntries: ['/products?productId=' + product.product_id],
    });
    expect(
      await screen.findByRole('heading', { name: product.name })
    ).toBeDefined();
    await user.click(screen.getByRole('button', { name: 'Copy SKU' }));
    expect(await navigator.clipboard.readText()).toBe(product.sku);
    await user.click(screen.getByRole('button', { name: /Back to products/i }));
    expect(
      await screen.findByRole('button', { name: AUGMENTIN.name })
    ).toBeDefined();
    expect(screen.queryByRole('button', { name: product.name })).toBeNull();
  });
  it.each([
    '',
    'bad-id',
    AUGMENTIN.product_id + '&productId=' + INITIAL_PRODUCTS[1].product_id,
    '00000000-0000-0000-0000-000000000000',
  ])(
    'rejects invalid product links without fetching details (%s)',
    async (id) => {
      const requested = vi.fn();
      server.use(
        http.get('*/api/v1/products/:productId', () => {
          requested();
          return HttpResponse.error();
        })
      );
      const user = userEvent.setup();
      renderWithProviders(<ProductsPage />, {
        initialEntries: ['/products?productId=' + id],
      });
      expect(screen.getByText('Invalid medicine link.')).toBeDefined();
      await user.click(
        screen.getByRole('button', { name: /Back to products/i })
      );
      await screen.findByRole('button', { name: AUGMENTIN.name });
      expect(requested).not.toHaveBeenCalled();
    }
  );
  it('loads the MEDCARE catalog list and tree, navigates to Product Details, edits from details, and returns to list', async () => {
    const user = userEvent.setup();
    renderWithProviders(<ProductsPage />);

    expect(
      await screen.findByRole('heading', { name: 'Products' })
    ).toBeDefined();

    const productButton = await screen.findByRole('button', {
      name: AUGMENTIN.name,
    });
    expect(productButton).toBeDefined();
    expect(
      screen.getByRole('button', { name: 'Panadol Extra 500mg' })
    ).toBeDefined();
    expect(
      screen.getByRole('button', { name: 'Vitamin D3 5000 IU' })
    ).toBeDefined();
    const categoryList = screen.getByRole('list', {
      name: 'Product categories',
    });
    expect(within(categoryList).getByText('Antibiotics')).toBeDefined();
    expect(within(categoryList).getByText('Analgesics')).toBeDefined();

    await user.click(productButton);

    expect(
      await screen.findByRole('heading', { name: AUGMENTIN.name })
    ).toBeDefined();
    expect(
      screen.getByRole('button', { name: /Back to products/i })
    ).toBeDefined();
    expect(screen.getByText('Tax rate')).toBeDefined();

    await user.click(screen.getByRole('button', { name: /Edit product/i }));
    const dialog = await screen.findByRole('dialog');
    const nameInput = within(dialog).getByLabelText('Product name');
    await user.clear(nameInput);
    await user.type(nameInput, 'Augmentin 1g Tablets Updated');
    await user.click(
      within(dialog).getByRole('button', { name: /Save changes/i })
    );

    await waitFor(() => {
      expect(screen.queryByRole('dialog')).toBeNull();
    });

    expect(
      await screen.findByRole('heading', {
        name: 'Augmentin 1g Tablets Updated',
      })
    ).toBeDefined();

    await user.click(screen.getByRole('button', { name: /Back to products/i }));

    expect(
      await screen.findByRole('button', {
        name: 'Augmentin 1g Tablets Updated',
      })
    ).toBeDefined();
  });

  it('navigates all 4 Product Details tabs and mutates UOM and MED-DT branch reorder settings', async () => {
    const user = userEvent.setup();
    renderWithProviders(<ProductsPage />);

    await user.click(
      await screen.findByRole('button', { name: AUGMENTIN.name })
    );

    await user.click(screen.getByRole('tab', { name: 'Units & Pricing' }));
    expect(await screen.findByText('Strip of 7')).toBeDefined();
    expect(screen.getByText('Box of 14')).toBeDefined();

    await user.click(screen.getByRole('button', { name: /Add unit/i }));
    const uomDialog = await screen.findByRole('dialog');
    await user.type(within(uomDialog).getByLabelText('Unit code'), 'CARTON');
    await user.type(
      within(uomDialog).getByLabelText('Conversion factor'),
      '140'
    );
    await user.type(
      within(uomDialog).getByLabelText('Display name'),
      'Carton of 140'
    );
    await user.click(
      within(uomDialog).getByRole('switch', { name: 'Sellable' })
    );
    await user.type(
      within(uomDialog).getByLabelText('Sale unit price (EGP)'),
      '1350.00'
    );
    await user.click(
      within(uomDialog).getByRole('button', { name: /Add unit/i })
    );

    expect(await screen.findByText('Carton of 140')).toBeDefined();

    await user.click(screen.getByRole('tab', { name: 'Reorder Levels' }));
    const maxInput = requireInput(
      await screen.findByLabelText('Maximum stock quantity')
    );
    await waitFor(() => {
      expect(maxInput.value).toBe('500');
    });
    await user.clear(maxInput);
    await user.type(maxInput, '650');
    await user.click(
      screen.getByRole('button', { name: /Save reorder rule/i })
    );

    expect(
      await screen.findByText(`Reorder rule saved for ${AUGMENTIN.name}`)
    ).toBeDefined();

    expect(
      screen.queryByRole('tab', { name: 'AI Demand Forecast' })
    ).toBeNull();
  });

  it('opens Quick Add Medicine modal from ?action=create when authorized and strips action param', async () => {
    function QueryWatcher() {
      const location = useLocation();
      return (
        <>
          <output data-testid="search">{location.search}</output>
          <ProductsPage />
        </>
      );
    }

    renderWithProviders(<QueryWatcher />, {
      initialEntries: ['/products?action=create&keep=1'],
    });

    expect(
      await screen.findByRole('dialog', { name: /Add medicine/i })
    ).toBeDefined();
    await waitFor(() => {
      expect(screen.getByTestId('search').textContent).toBe('?keep=1');
    });

    cleanup();

    seedAuth({
      role: 'Cashier',
      scopes: ['inventory:read', 'sales:read'],
      runtime_mode: 'Cloud',
    });
    renderWithProviders(<QueryWatcher />, {
      initialEntries: ['/products?action=create&keep=1'],
    });

    await screen.findByRole('button', { name: AUGMENTIN.name });
    expect(screen.queryByRole('dialog')).toBeNull();
    await waitFor(() => {
      expect(screen.getByTestId('search').textContent).toBe('?keep=1');
    });
  });

  it('creates a new category and a new product from the list screen', async () => {
    const user = userEvent.setup();
    renderWithProviders(<ProductsPage />);

    await screen.findByRole('button', { name: AUGMENTIN.name });

    await user.click(screen.getByRole('button', { name: /Add category/i }));
    const catDialog = await screen.findByRole('dialog');
    await user.type(
      within(catDialog).getByLabelText('Category code'),
      'CAT-SUP'
    );
    await user.type(
      within(catDialog).getByLabelText('Category name'),
      'Supplements'
    );
    await user.click(
      within(catDialog).getByRole('button', { name: /Create category/i })
    );

    await waitFor(() => {
      expect(screen.queryByRole('dialog')).toBeNull();
    });
    const categoryList = screen.getByRole('list', {
      name: 'Product categories',
    });
    expect(within(categoryList).getByText('Supplements')).toBeDefined();

    await user.click(screen.getByRole('button', { name: /Add product/i }));
    const prodDialog = await screen.findByRole('dialog');
    await user.selectOptions(
      within(prodDialog).getByLabelText('Category'),
      INITIAL_CATEGORIES[2].category_id
    );
    await user.type(
      within(prodDialog).getByLabelText('Medicine Name'),
      'Brufen 400mg Tablets'
    );
    const skuInput = requireInput(
      within(prodDialog).getByLabelText('Item Code (SKU)')
    );
    expect(skuInput.value).toBe('BRUFEN-400MG-TABLETS');
    await user.clear(skuInput);
    await user.type(skuInput, 'MED-IBP-400');
    await user.type(
      within(prodDialog).getByLabelText('Selling Price (EGP)'),
      '2.50'
    );
    await user.click(
      within(prodDialog).getByRole('button', { name: /Add medicine/i })
    );

    await waitFor(() => {
      expect(screen.queryByRole('dialog')).toBeNull();
    });
    expect(
      await screen.findByRole('button', { name: 'Brufen 400mg Tablets' })
    ).toBeDefined();
  });

  it('creates a 2-UOM (TAB + BOX) product through MSW using top-down smaller units drawer', async () => {
    const user = userEvent.setup();
    renderWithProviders(<ProductsPage />);

    await screen.findByRole('button', { name: AUGMENTIN.name });

    await user.click(screen.getByRole('button', { name: /Add product/i }));
    const dialog = await screen.findByRole('dialog');

    await user.selectOptions(
      within(dialog).getByLabelText('Category'),
      INITIAL_CATEGORIES[2].category_id
    );
    await user.type(
      within(dialog).getByLabelText('Medicine Name'),
      'Ibuprofen 200mg Pack'
    );
    const skuInput = within(dialog).getByLabelText('Item Code (SKU)');
    await user.clear(skuInput);
    await user.type(skuInput, 'MED-2UOM-24');
    await user.type(
      within(dialog).getByLabelText('Selling Price (EGP)'),
      '45.00'
    );
    await user.click(
      within(dialog).getByRole('button', { name: /Sell in Smaller Units\?/i })
    );
    await user.click(
      within(dialog).getByRole('checkbox', {
        name: 'Also sell by Tablet / Piece',
      })
    );
    await user.type(within(dialog).getByLabelText('Tablets in 1 Box'), '24');
    await user.type(
      within(dialog).getByLabelText('Tablet Price (EGP)'),
      '2.00'
    );
    expect(
      within(dialog).getAllByText('1 Box = 24 Tablets').length
    ).toBeGreaterThan(0);
    await user.click(
      within(dialog).getByRole('button', { name: /Add medicine/i })
    );

    await waitFor(() => {
      expect(screen.queryByRole('dialog')).toBeNull();
    });

    const createdButton = await screen.findByRole('button', {
      name: 'Ibuprofen 200mg Pack',
    });
    await user.click(createdButton);
    await user.click(screen.getByRole('tab', { name: 'Units & Pricing' }));
    expect(await screen.findByText('Tablet')).toBeDefined();
    expect(screen.getByText('Box')).toBeDefined();
  });

  it('enforces single read-only banner on BranchLocal and allows Cashier read-only Branch Reorder Settings on Cloud', async () => {
    const user = userEvent.setup();
    seedAuth({ runtime_mode: 'BranchLocal' });
    renderWithProviders(<ProductsPage />);

    const notices = await screen.findAllByText(
      /Catalog changes can only be made from Central Office\./i
    );
    expect(notices).toHaveLength(1);
    expect(screen.queryByRole('button', { name: /Add product/i })).toBeNull();
    expect(screen.queryByRole('button', { name: /Add category/i })).toBeNull();

    await user.click(
      await screen.findByRole('button', { name: AUGMENTIN.name })
    );
    expect(screen.queryByRole('button', { name: /Edit product/i })).toBeNull();
    await user.click(screen.getByRole('tab', { name: 'Units & Pricing' }));
    expect(
      await screen.findByText(
        /Unit changes can only be made from Central Office\./i
      )
    ).toBeDefined();

    cleanup();
    seedAuth(
      {
        role: 'Cashier',
        scopes: ['inventory:read', 'sales:read', 'sales:write'],
        runtime_mode: 'Cloud',
        branch_scope: 'ASSIGNED',
        branch_ids: [MOCK_BRANCH_IDS.DOWNTOWN],
      },
      MOCK_BRANCH_IDS.DOWNTOWN
    );
    renderWithProviders(<ProductsPage />);

    await user.click(
      await screen.findByRole('button', { name: AUGMENTIN.name })
    );
    expect(screen.queryByRole('button', { name: /Edit product/i })).toBeNull();

    await user.click(screen.getByRole('tab', { name: 'Reorder Levels' }));
    await waitFor(() => {
      expect(requireInput(screen.getByLabelText('Reorder point')).value).toBe(
        '50'
      );
    });
    expect(requireInput(screen.getByLabelText('Reorder point')).disabled).toBe(
      true
    );
    expect(
      screen.queryByRole('button', { name: /Save reorder rule/i })
    ).toBeNull();
  });

  it('debounces rapid multi-character search from page 2 into a single page-1 request and resets immediately when cleared', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true });
    const user = userEvent.setup({
      advanceTimers: vi.advanceTimersByTime,
    });
    const requests: Array<{
      page: string | null;
      search: string | null;
    }> = [];

    server.use(
      http.get('*/api/v1/products', ({ request }) => {
        const url = new URL(request.url);
        const pageParam = url.searchParams.get('page');
        const searchParam = url.searchParams.get('search');
        requests.push({ page: pageParam, search: searchParam });

        if (searchParam) {
          const normalized = searchParam.trim().toLowerCase();
          const matched = INITIAL_PRODUCTS.filter(
            (product) =>
              product.is_active &&
              product.name.toLowerCase().includes(normalized)
          );
          return HttpResponse.json({
            items: matched,
            page: 1,
            page_size: 25,
            total_count: matched.length,
            next_cursor: null,
          });
        }

        const pageNumber = Number(pageParam ?? '1');
        if (pageNumber === 2) {
          return HttpResponse.json({
            items: [INITIAL_PRODUCTS[2]],
            page: 2,
            page_size: 25,
            total_count: 30,
            next_cursor: null,
          });
        }

        return HttpResponse.json({
          items: [INITIAL_PRODUCTS[0]],
          page: 1,
          page_size: 25,
          total_count: 30,
          next_cursor: '2',
        });
      })
    );

    renderWithProviders(<ProductsPage />);

    expect(
      await screen.findByRole('button', { name: AUGMENTIN.name })
    ).toBeDefined();
    expect(screen.getByText('Page 1')).toBeDefined();
    expect(requests).toEqual([{ page: '1', search: null }]);

    await user.click(screen.getByRole('button', { name: 'Next page' }));
    expect(
      await screen.findByRole('button', { name: 'Vitamin D3 5000 IU' })
    ).toBeDefined();
    expect(screen.getByText('Page 2')).toBeDefined();
    expect(requests).toEqual([
      { page: '1', search: null },
      { page: '2', search: null },
    ]);

    const searchInput = requireInput(screen.getByLabelText('Search products'));
    await user.type(searchInput, 'Panadol');

    expect(searchInput.value).toBe('Panadol');
    expect(requests).toHaveLength(2);
    expect(screen.getByText('Page 2')).toBeDefined();

    await act(async () => {
      await vi.advanceTimersByTimeAsync(DEFAULT_DEBOUNCE_DELAY_MS);
    });

    expect(
      await screen.findByRole('button', { name: 'Panadol Extra 500mg' })
    ).toBeDefined();
    expect(screen.getByText('Page 1')).toBeDefined();
    expect(requests).toEqual([
      { page: '1', search: null },
      { page: '2', search: null },
      { page: '1', search: 'Panadol' },
    ]);

    const beforeClearMs = Date.now();
    await user.clear(searchInput);

    expect(searchInput.value).toBe('');
    expect(
      await screen.findByRole('button', { name: AUGMENTIN.name })
    ).toBeDefined();
    expect(Date.now() - beforeClearMs).toBeLessThan(DEFAULT_DEBOUNCE_DELAY_MS);
    expect(screen.getByText('Page 1')).toBeDefined();
    expect(requests).toEqual([
      { page: '1', search: null },
      { page: '2', search: null },
      { page: '1', search: 'Panadol' },
      { page: '1', search: null },
    ]);
  });

  it('suppresses initial products loading skeleton for fast responses (<150ms) and reveals it once loading exceeds 150ms', async () => {
    vi.useFakeTimers({ toFake: ['setTimeout', 'clearTimeout'] });

    // 1) Fast response (<150ms): no Skeleton, no EmptyState, no Pagination flash
    let resolveFast: (() => void) | undefined;
    const fastGate = new Promise<void>((resolve) => {
      resolveFast = resolve;
    });
    server.use(
      http.get('*/api/v1/products', async () => {
        await fastGate;
        return undefined;
      })
    );

    renderWithProviders(<ProductsPage />);
    expect(
      screen.queryByRole('status', { name: 'Loading products' })
    ).toBeNull();
    expect(screen.queryByText(/No products/i)).toBeNull();
    expect(screen.queryByText(/Page 1/i)).toBeNull();

    await act(async () => {
      await vi.advanceTimersByTimeAsync(DEFAULT_LOADING_DELAY_MS - 10);
    });
    expect(
      screen.queryByRole('status', { name: 'Loading products' })
    ).toBeNull();

    resolveFast?.();
    vi.useRealTimers();
    expect(
      await screen.findByRole('button', { name: AUGMENTIN.name })
    ).toBeDefined();
    expect(
      screen.queryByRole('status', { name: 'Loading products' })
    ).toBeNull();

    cleanup();
    server.resetHandlers();

    // 2) Slow response (>=150ms): shows accessible skeleton after 150ms
    vi.useFakeTimers({ toFake: ['setTimeout', 'clearTimeout'] });
    let resolveSlow: (() => void) | undefined;
    const slowGate = new Promise<void>((resolve) => {
      resolveSlow = resolve;
    });
    server.use(
      http.get('*/api/v1/products', async () => {
        await slowGate;
        return undefined;
      })
    );

    renderWithProviders(<ProductsPage />);
    expect(
      screen.queryByRole('status', { name: 'Loading products' })
    ).toBeNull();

    await act(async () => {
      await vi.advanceTimersByTimeAsync(DEFAULT_LOADING_DELAY_MS);
    });
    const loadingRegion = screen.getByRole('status', {
      name: 'Loading products',
    });
    expect(loadingRegion.getAttribute('aria-busy')).toBe('true');

    resolveSlow?.();
    vi.useRealTimers();
    expect(
      await screen.findByRole('button', { name: AUGMENTIN.name })
    ).toBeDefined();
  });

  it('deep-links to Demand Forecast tab with branchId and clears productId, tab, and branchId on Back', async () => {
    const user = userEvent.setup();
    tokenStorage.setActiveNode('cloud');
    tokenStorage.setTokens('cloud_token', 'cloud_refresh', 'cloud');
    useAuthStore.setState({ activeNode: 'cloud' });

    function DeepLinkHarness() {
      const location = useLocation();
      return (
        <>
          <output data-testid="search-query">{location.search}</output>
          <ProductsPage />
        </>
      );
    }

    renderWithProviders(<DeepLinkHarness />, {
      initialEntries: [
        `/products?keep=yes&productId=${AUGMENTIN.product_id}&tab=forecast&branchId=${MOCK_BRANCH_IDS.ALEXANDRIA}`,
      ],
    });

    expect(
      await screen.findByRole('heading', { name: AUGMENTIN.name })
    ).toBeDefined();
    expect(
      await screen.findByText('Medium confidence', {}, { timeout: 5000 })
    ).toBeDefined();
    const branchEl = screen.getByLabelText('Branch');
    if (!(branchEl instanceof HTMLSelectElement)) {
      throw new Error('Expected HTMLSelectElement');
    }
    expect(branchEl.value).toBe(MOCK_BRANCH_IDS.ALEXANDRIA);

    await user.click(screen.getByRole('button', { name: /Back to products/i }));
    expect(
      await screen.findByRole('button', { name: AUGMENTIN.name })
    ).toBeDefined();
    expect(screen.getByTestId('search-query').textContent).toBe('?keep=yes');
  });
});

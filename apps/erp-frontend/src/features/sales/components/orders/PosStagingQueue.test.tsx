// @vitest-environment jsdom
import { cleanup, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { setupServer } from 'msw/node';
import { toast } from '../../../../lib/toast';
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
import { tokenStorage } from '../../../../lib/auth/tokenStorage';
import { resetMockBranches } from '../../../../mocks/branchHandlers';
import {
  handlers,
  resetMockAuth,
  resetMockCapabilities,
  resetMockSales,
  setMockCapabilities,
} from '../../../../mocks/handlers';
import {
  INITIAL_PRODUCTS,
  MOCK_BRANCH_IDS,
  MOCK_PRODUCT_IDS,
  MOCK_PRODUCT_UOM_IDS,
  resetMockCatalog,
} from '../../../../mocks/productHandlers';
import { CASHIER_MOCK_USER } from '../../../../mocks/salesSeed';
import { useAuthStore } from '../../../../stores/authStore';
import { loginMockSalesUser } from '../../../../test/loginMockSalesUser';
import { renderWithProviders } from '../../../../test/renderWithProviders';
import {
  isBarcodeLikeQuery,
  normalizeScanCode,
  mergeStagedCatalogLines,
  type PosStagedQueueItem,
  type PosStagingQueueActions,
} from '../../hooks/usePosStagingQueue';
import { CatalogProductPicker } from './CatalogProductPicker';
import { PosStagingQueue } from './PosStagingQueue';

const server = setupServer(...handlers);
const initialAuthState = useAuthStore.getState();

function createNoopActions(): PosStagingQueueActions {
  return {
    syncRowUoms: vi.fn(),
    setRowUom: vi.fn(),
    setRowQuantityInput: vi.fn(),
    commitRowQuantityBlur: vi.fn(),
    stepRowQuantity: vi.fn(),
    removeRow: vi.fn(),
    removeRows: vi.fn(),
    clearQueue: vi.fn(),
  };
}

function getMockProduct(productId: string) {
  const found = INITIAL_PRODUCTS.find((p) => p.product_id === productId);
  if (!found) {
    throw new Error(`Missing mock product ${productId}`);
  }
  return found;
}

beforeAll(() => server.listen({ onUnhandledRequest: 'error' }));

beforeEach(() => {
  resetMockCapabilities();
  resetMockAuth();
  resetMockBranches();
  resetMockCatalog();
  resetMockSales();
  tokenStorage.clearTokens();
  useAuthStore.setState(initialAuthState, true);
});

afterEach(() => {
  toast.dismiss();
  server.resetHandlers();
  tokenStorage.clearTokens();
  useAuthStore.setState(initialAuthState, true);
  cleanup();
});

afterAll(() => server.close());

describe('PosStagingQueue & CatalogProductPicker Wave 6B-1', () => {
  it('uses page_size 25 with explicit Pagination controls in CatalogProductPicker', async () => {
    const user = userEvent.setup();
    const observedParams: Array<{
      page: string | null;
      pageSize: string | null;
    }> = [];
    const sampleProducts = Array.from({ length: 26 }, (_, idx) => ({
      ...getMockProduct(MOCK_PRODUCT_IDS.AUGMENTIN_1G),
      product_id: `22222222-9999-4111-8111-${String(idx + 1).padStart(12, '0')}`,
      name: `Catalog Item ${String(idx + 1).padStart(2, '0')}`,
      sku: `CAT-${String(idx + 1).padStart(2, '0')}`,
      is_active: true,
    }));
    server.use(
      http.get('*/api/v1/products', ({ request }) => {
        const url = new URL(request.url);
        const page = Number(url.searchParams.get('page') ?? '1');
        const pageSize = Number(url.searchParams.get('page_size') ?? '25');
        observedParams.push({
          page: url.searchParams.get('page'),
          pageSize: url.searchParams.get('page_size'),
        });
        const start = (page - 1) * pageSize;
        return HttpResponse.json({
          items: sampleProducts.slice(start, start + pageSize),
          page,
          page_size: pageSize,
          total_count: sampleProducts.length,
          next_cursor: page * pageSize < sampleProducts.length ? 'p2' : null,
        });
      })
    );
    renderWithProviders(<CatalogProductPicker onAddLine={vi.fn()} />);
    expect(await screen.findByText('Catalog Item 25')).toBeTruthy();
    expect(screen.getByText('Showing 1–25 of 26')).toBeTruthy();
    expect(observedParams[0]).toEqual({ page: '1', pageSize: '25' });
    await user.click(screen.getByRole('button', { name: 'Next page' }));
    expect(await screen.findByText('Catalog Item 26')).toBeTruthy();
    expect(screen.getByText('Showing 26–26 of 26')).toBeTruthy();
  });

  it('merges duplicate product_id + product_uom_id rows when clicking Add All to Order and clears the queue', async () => {
    const user = userEvent.setup();
    const augmentin = getMockProduct(MOCK_PRODUCT_IDS.AUGMENTIN_1G);
    const panadol = getMockProduct(MOCK_PRODUCT_IDS.PANADOL_EXTRA);
    const actions = createNoopActions();
    const onAddLine = vi.fn();

    const items: readonly PosStagedQueueItem[] = [
      {
        queueItemId: 'row-aug-1',
        product: augmentin,
        sellableUoms: augmentin.uoms,
        selectedUomId: MOCK_PRODUCT_UOM_IDS.AUGMENTIN_BOX,
        quantity: 2,
        quantityInput: '2',
        scanMetadata: null,
      },
      {
        queueItemId: 'row-aug-2',
        product: augmentin,
        sellableUoms: augmentin.uoms,
        selectedUomId: MOCK_PRODUCT_UOM_IDS.AUGMENTIN_BOX,
        quantity: 3,
        quantityInput: '3',
        scanMetadata: null,
      },
      {
        queueItemId: 'row-pan-1',
        product: panadol,
        sellableUoms: panadol.uoms,
        selectedUomId: MOCK_PRODUCT_UOM_IDS.PANADOL_BOX,
        quantity: 1,
        quantityInput: '1',
        scanMetadata: null,
      },
    ];

    expect(mergeStagedCatalogLines(items)).toHaveLength(2);

    renderWithProviders(
      <PosStagingQueue items={items} actions={actions} onAddLine={onAddLine} />
    );

    expect(screen.getByText('3 items')).toBeTruthy();
    expect(screen.queryByText(/EGP/)).toBeNull();

    await user.click(screen.getByRole('button', { name: /Add All to Order/i }));

    expect(onAddLine).toHaveBeenCalledTimes(2);
    expect(onAddLine).toHaveBeenNthCalledWith(
      1,
      expect.objectContaining({
        productId: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
        productUomId: MOCK_PRODUCT_UOM_IDS.AUGMENTIN_BOX,
        quantity: 5,
      })
    );
    expect(onAddLine).toHaveBeenNthCalledWith(
      2,
      expect.objectContaining({
        productId: MOCK_PRODUCT_IDS.PANADOL_EXTRA,
        productUomId: MOCK_PRODUCT_UOM_IDS.PANADOL_BOX,
        quantity: 1,
      })
    );
    expect(actions.clearQueue).toHaveBeenCalledTimes(1);
  });

  it('commits only valid rows on Add All and preserves invalid rows', async () => {
    const user = userEvent.setup();
    const augmentin = getMockProduct(MOCK_PRODUCT_IDS.AUGMENTIN_1G);
    const panadol = getMockProduct(MOCK_PRODUCT_IDS.PANADOL_EXTRA);
    const actions = createNoopActions();
    const onAddLine = vi.fn();

    const items: readonly PosStagedQueueItem[] = [
      {
        queueItemId: 'row-valid',
        product: augmentin,
        sellableUoms: augmentin.uoms,
        selectedUomId: MOCK_PRODUCT_UOM_IDS.AUGMENTIN_BOX,
        quantity: 1,
        quantityInput: '1.5',
        scanMetadata: null,
      },
      {
        queueItemId: 'row-invalid',
        product: panadol,
        sellableUoms: panadol.uoms,
        selectedUomId: MOCK_PRODUCT_UOM_IDS.PANADOL_BOX,
        quantity: 1,
        quantityInput: '',
        scanMetadata: null,
      },
    ];

    renderWithProviders(
      <PosStagingQueue items={items} actions={actions} onAddLine={onAddLine} />
    );
    await user.click(screen.getByRole('button', { name: /Add All to Order/i }));
    expect(onAddLine).toHaveBeenCalledTimes(1);
    expect(onAddLine).toHaveBeenCalledWith(
      expect.objectContaining({ quantity: 1.5 })
    );
    expect(actions.clearQueue).not.toHaveBeenCalled();
    expect(actions.removeRows).toHaveBeenCalledWith(['row-valid']);
  });

  it('supports quantity steppers, unit/total currency preview, per-row + Add, × remove, and Clear in CatalogProductPicker', async () => {
    const user = userEvent.setup();
    setMockCapabilities({ stage: 2, runtime_mode: 'BranchLocal' });
    const resolved = await loginMockSalesUser(CASHIER_MOCK_USER.username);
    useAuthStore.setState({
      currentUser: resolved,
      organizationCode: 'MEDCARE',
      activeBranchId: MOCK_BRANCH_IDS.DOWNTOWN,
      isAuthenticated: true,
      isInitializing: false,
      initError: null,
    });

    const onAddLine = vi.fn();
    renderWithProviders(
      <CatalogProductPicker currencyCode="SAR" onAddLine={onAddLine} />
    );

    const catalogList = await screen.findByRole('list', {
      name: /Catalog products/i,
    });
    const augmentinLi = within(catalogList)
      .getByText(/Augmentin 1g Film-Coated Tablets/i)
      .closest('li');
    const panadolLi = within(catalogList)
      .getByText(/Panadol Extra 500mg/i)
      .closest('li');
    if (!augmentinLi || !panadolLi) {
      throw new Error('Expected Augmentin and Panadol rows');
    }

    await user.click(
      within(augmentinLi).getByRole('button', { name: /^Select$/i })
    );
    await user.click(
      within(panadolLi).getByRole('button', { name: /^Select$/i })
    );

    // Smart default is BOX (SAR 138.00 for Augmentin, SAR 55.00 for Panadol)
    const augUom = screen.getByLabelText(
      /Sellable unit for Augmentin 1g Film-Coated Tablets/i
    );
    expect(augUom instanceof HTMLSelectElement && augUom.value).toBe(
      MOCK_PRODUCT_UOM_IDS.AUGMENTIN_BOX
    );

    // Stepper + increments Augmentin from 1 -> 2 (Est: SAR 276.00)
    await user.click(
      screen.getByRole('button', {
        name: /Increase quantity for Augmentin 1g Film-Coated Tablets/i,
      })
    );
    expect(screen.getByText('Est: SAR 276.00')).toBeTruthy();

    // Stepper - decrements back to 1 -> disabled at 1
    const decBtn = screen.getByRole('button', {
      name: /Decrease quantity for Augmentin 1g Film-Coated Tablets/i,
    });
    await user.click(decBtn);
    expect(decBtn instanceof HTMLButtonElement && decBtn.disabled).toBe(true);
    expect(screen.getByText('Est: SAR 138.00')).toBeTruthy();

    // Per-row + Add commits only Augmentin and removes it from queue
    const queueList = screen.getByRole('list', {
      name: /Selected drugs queue/i,
    });
    const augQueueLi = within(queueList)
      .getByText(/^Augmentin 1g Film-Coated Tablets$/i)
      .closest('li');
    if (!augQueueLi) {
      throw new Error('Expected Augmentin in staging queue');
    }
    await user.click(
      within(augQueueLi).getByRole('button', { name: /\+ Add/i })
    );

    expect(onAddLine).toHaveBeenCalledTimes(1);
    expect(onAddLine).toHaveBeenCalledWith(
      expect.objectContaining({
        productId: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
        productUomId: MOCK_PRODUCT_UOM_IDS.AUGMENTIN_BOX,
        quantity: 1,
      })
    );
    expect(
      screen.queryByLabelText(
        /^Quantity for Augmentin 1g Film-Coated Tablets$/i
      )
    ).toBeNull();
    expect(
      screen.getByLabelText(/^Quantity for Panadol Extra 500mg$/i)
    ).toBeTruthy();

    // Remove Panadol via × button with accessible label
    await user.click(
      screen.getByRole('button', {
        name: /Remove Panadol Extra 500mg from queue/i,
      })
    );
    expect(
      screen.queryByRole('heading', { name: /Selected Drugs Queue/i })
    ).toBeNull();

    // Stage Panadol again and clear with Clear button
    await user.click(
      within(panadolLi).getByRole('button', { name: /^Select$/i })
    );
    expect(
      screen.getByRole('heading', { name: /Selected Drugs Queue/i })
    ).toBeTruthy();
    await user.click(screen.getByRole('button', { name: /^Clear$/i }));
    expect(
      screen.queryByRole('heading', { name: /Selected Drugs Queue/i })
    ).toBeNull();
  });

  it.each([
    [']D2', ']d2'],
    [']d2', ']d2'],
    [']c1', ']C1'],
    [']C1', ']C1'],
    [']e0', ']E0'],
    [']E0', ']E0'],
    [']q3', ']Q3'],
    [']Q3', ']Q3'],
  ])(
    'canonicalizes only %s, keeping FNC1 and mixed case data',
    (input, prefix) => {
      const body = '010622100100001910aBc\u001D21Q3d2';
      expect(isBarcodeLikeQuery(input + body)).toBe(true);
      expect(normalizeScanCode(input + body)).toBe(prefix + body);
      expect(normalizeScanCode('Medicine ]d2')).toBe('Medicine ]d2');
    }
  );
  it.each([
    ['261213', true],
    ['261214', true],
    ['261215', false],
  ] as const)(
    'checks pack expiry %s at Cairo midnight and preserves the earliest expiry',
    async (expiry, expired) => {
      vi.useFakeTimers({ toFake: ['Date'] });
      vi.setSystemTime(new Date('2026-12-13T22:00:00Z'));
      try {
        const user = userEvent.setup();
        setMockCapabilities({ stage: 3, runtime_mode: 'BranchLocal' });
        const currentUser = await loginMockSalesUser(
          CASHIER_MOCK_USER.username
        );
        useAuthStore.setState({
          currentUser,
          activeBranchId: MOCK_BRANCH_IDS.DOWNTOWN,
          isAuthenticated: true,
          isInitializing: false,
        });
        const codes: string[] = [];
        server.use(
          http.get('*/api/v1/products/resolve-barcode', ({ request }) => {
            codes.push(new URL(request.url).searchParams.get('code') ?? '');
          })
        );
        renderWithProviders(<CatalogProductPicker onAddLine={vi.fn()} />);
        const input = await screen.findByLabelText(/Search catalog/i);
        const body =
          '010622100100001917' + expiry + '10MEDCARE-LOT-2601\u001D21sEr';
        await user.click(input);
        await user.paste(']q3' + body);
        await user.keyboard('{Enter}');
        const badge = await screen.findByText(/Exp \d{2} Dec 2026/);
        expect(codes).toEqual([']Q3' + body]);
        expect(badge.textContent?.includes('Expired pack')).toBe(expired);
        await user.paste(']e0' + body.replace(expiry, '271201'));
        await user.keyboard('{Enter}');
        await waitFor(() =>
          expect(
            screen.getByLabelText(/^Quantity for Augmentin/i)
          ).toHaveProperty('value', '2')
        );
        expect(codes).toEqual([
          ']Q3' + body,
          ']E0' + body.replace(expiry, '271201'),
        ]);
        expect(
          screen
            .getByText(/Exp \d{2} Dec 2026/)
            .textContent?.includes('Expired pack')
        ).toBe(expired);
      } finally {
        vi.useRealTimers();
      }
    }
  );
  it('keeps the expired pack warning visible without a sellable unit', () => {
    const product = getMockProduct(MOCK_PRODUCT_IDS.AUGMENTIN_1G);
    renderWithProviders(
      <PosStagingQueue
        actions={createNoopActions()}
        onAddLine={vi.fn()}
        items={[
          {
            product,
            queueItemId: 'unavailable',
            selectedUomId: '',
            sellableUoms: [],
            quantity: 1,
            quantityInput: '1',
            scanMetadata: {
              format: 'GS1_DATAMATRIX',
              batchNumber: 'badLot',
              expiresOn: '2020-01-01',
            },
          },
        ]}
      />
    );
    expect(screen.getByText('No sellable units available')).toBeTruthy();
    expect(screen.getByText(/Expired pack.*Exp 01 Jan 2020/)).toBeTruthy();
  });

  it('keeps a fast text query in the focused catalog field out of the scanner', async () => {
    const user = userEvent.setup();
    const codes: string[] = [];
    server.use(
      http.get('*/api/v1/products/resolve-barcode', ({ request }) => {
        codes.push(request.url);
      })
    );
    renderWithProviders(<CatalogProductPicker onAddLine={vi.fn()} />);
    const input = screen.getByLabelText('Search catalog');
    await user.type(input, 'Augmentin{Enter}');
    expect(input).toHaveProperty('value', 'Augmentin');
    expect(codes).toEqual([]);
  });

  it('resolves manual Enter barcode inputs while flushing regular text searches, and handles unmatched Enter barcodes with warning toast', async () => {
    const user = userEvent.setup();
    setMockCapabilities({ stage: 2, runtime_mode: 'BranchLocal' });
    const resolved = await loginMockSalesUser(CASHIER_MOCK_USER.username);
    useAuthStore.setState({
      currentUser: resolved,
      organizationCode: 'MEDCARE',
      activeBranchId: MOCK_BRANCH_IDS.DOWNTOWN,
      isAuthenticated: true,
      isInitializing: false,
      initError: null,
    });

    expect(isBarcodeLikeQuery(']d20106221001000019')).toBe(true);
    expect(isBarcodeLikeQuery('(01)06221001000019')).toBe(true);
    expect(isBarcodeLikeQuery('6221001000019')).toBe(true);
    expect(isBarcodeLikeQuery('Panadol')).toBe(false);

    const resolvedCodes: string[] = [];
    const searches: string[] = [];
    server.use(
      http.get('*/api/v1/products', ({ request }) => {
        const search = new URL(request.url).searchParams.get('search');
        if (search) searches.push(search);
      }),
      http.get('*/api/v1/products/resolve-barcode', ({ request }) => {
        resolvedCodes.push(new URL(request.url).searchParams.get('code') ?? '');
        return undefined;
      })
    );

    renderWithProviders(<CatalogProductPicker onAddLine={vi.fn()} />);
    const searchInput = await screen.findByLabelText(/Search catalog/i);

    // Manual Enter with 13-digit EAN barcode resolves and stages Augmentin
    await user.type(searchInput, '6221001000019');
    // Numeric SKU suggestions still work before explicit barcode resolution.
    await waitFor(() => expect(searches).toContain('6221001000019'));
    expect(resolvedCodes).toEqual([]);
    await user.keyboard('{Enter}');

    await waitFor(() => {
      expect(resolvedCodes).toEqual(['6221001000019']);
    });
    expect(
      await screen.findByLabelText(
        /^Quantity for Augmentin 1g Film-Coated Tablets$/i
      )
    ).toBeTruthy();

    // Unmatched manual barcode warns without clearing existing staged Augmentin
    await user.type(searchInput, '(01)06229999999999');
    await user.keyboard('{Enter}');

    expect(
      await screen.findByText(/No active product matched scanned barcode/i)
    ).toBeTruthy();
    expect(
      screen.getByLabelText(/^Quantity for Augmentin 1g Film-Coated Tablets$/i)
    ).toBeTruthy();

    // Invalid barcode HTTP error also keeps queue intact
    server.use(
      http.get('*/api/v1/products/resolve-barcode', () =>
        HttpResponse.json(
          {
            error: {
              code: 'INTERNAL_SERVER_ERROR',
              message: 'Scanner lookup temporarily unavailable.',
              details: [],
              trace_id: 'trace-barcode-500',
            },
          },
          { status: 500 }
        )
      )
    );
    await user.type(searchInput, '6221001000026');
    await user.keyboard('{Enter}');
    expect(
      await screen.findByText(/Scanner lookup temporarily unavailable/i)
    ).toBeTruthy();
    expect(
      screen.getByLabelText(/^Quantity for Augmentin 1g Film-Coated Tablets$/i)
    ).toBeTruthy();
  });

  it('shows live branch stock availability badge and proactive shortage warning on staging rows', async () => {
    const user = userEvent.setup();
    const resolved = await loginMockSalesUser(CASHIER_MOCK_USER.username);
    useAuthStore.setState({
      currentUser: resolved,
      organizationCode: 'MEDCARE',
      activeBranchId: MOCK_BRANCH_IDS.DOWNTOWN,
      isAuthenticated: true,
      isInitializing: false,
      initError: null,
    });
    server.use(
      http.get('*/api/v1/inventory/summary', ({ request }) => {
        const url = new URL(request.url);
        const productId = url.searchParams.get('product_id') ?? '';
        const available = productId === MOCK_PRODUCT_IDS.PANADOL_EXTRA ? 0 : 12;
        return HttpResponse.json({
          organization_id: '11111111-1111-4111-8111-000000000001',
          branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
          product_id: productId,
          base_uom_code: 'TAB',
          total_on_hand_qty_base: available,
          total_reserved_qty_base: 0,
          total_available_qty_base: available,
          weighted_average_unit_cost_base: 2.5,
          locations_and_lots: [],
        });
      })
    );

    const inStockItem: PosStagedQueueItem = {
      queueItemId: 'row-in-stock',
      product: getMockProduct(MOCK_PRODUCT_IDS.AUGMENTIN_1G),
      sellableUoms: [
        {
          product_uom_id: MOCK_PRODUCT_UOM_IDS.AUGMENTIN_BOX,
          product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
          uom_code: 'BOX',
          display_name: 'Box',
          conversion_to_base: 10,
          sale_unit_price: 100,
          is_base: false,
          is_sellable: true,
          is_purchasable: true,
          is_active: true,
          updated_at: '2026-12-01T00:00:00Z',
        },
      ],
      selectedUomId: MOCK_PRODUCT_UOM_IDS.AUGMENTIN_BOX,
      quantity: 1,
      quantityInput: '1',
      scanMetadata: null,
    };

    const outOfStockItem: PosStagedQueueItem = {
      ...inStockItem,
      queueItemId: 'row-oos',
      product: getMockProduct(MOCK_PRODUCT_IDS.PANADOL_EXTRA),
      selectedUomId: MOCK_PRODUCT_UOM_IDS.PANADOL_BOX,
      sellableUoms: [
        {
          ...inStockItem.sellableUoms[0],
          product_uom_id: MOCK_PRODUCT_UOM_IDS.PANADOL_BOX,
          product_id: MOCK_PRODUCT_IDS.PANADOL_EXTRA,
          conversion_to_base: 2,
        },
      ],
    };

    const actions = createNoopActions();
    const { rerender } = renderWithProviders(
      <PosStagingQueue
        items={[inStockItem, outOfStockItem]}
        branchId={MOCK_BRANCH_IDS.DOWNTOWN}
        actions={actions}
        onAddLine={vi.fn()}
      />
    );

    expect(await screen.findByText('12 TAB in stock')).toBeTruthy();
    expect(await screen.findByText('Out of stock')).toBeTruthy();
    expect(
      await screen.findByText(/No sellable stock available in this branch/i)
    ).toBeTruthy();

    rerender(
      <PosStagingQueue
        items={[{ ...inStockItem, quantity: 2, quantityInput: '2' }]}
        branchId={MOCK_BRANCH_IDS.DOWNTOWN}
        actions={actions}
        onAddLine={vi.fn()}
      />
    );
    expect(
      await screen.findByText(
        /Requested 20 TAB exceeds available branch stock \(12 TAB\)\./i
      )
    ).toBeTruthy();
    expect(user).toBeDefined();
  });
});

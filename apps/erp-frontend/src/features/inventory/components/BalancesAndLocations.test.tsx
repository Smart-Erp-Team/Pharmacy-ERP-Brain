/** @vitest-environment jsdom */
import { formatUnitCost } from '../schemas/inventoryAdjustmentSchema';
import { useState } from 'react';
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
import { MemoryRouter, useLocation } from 'react-router-dom';
import {
  onTestFinished,
  afterAll,
  afterEach,
  beforeAll,
  beforeEach,
  describe,
  expect,
  it,
  vi,
} from 'vitest';
import currentUserFixture from '@contracts/fixtures/current-user-context.json';
import inventoryBalanceFixture from '@contracts/fixtures/inventory-balance.json';
import { resetMockBranches } from '../../../mocks/branchHandlers';
import {
  INITIAL_BALANCES,
  INITIAL_LOCATIONS,
  MOCK_BRANCH_IDS,
  MOCK_LOCATION_IDS,
  ORGANIZATION_ID,
  resetMockInventory,
  seedMockInventoryBalances,
} from '../../../mocks/inventoryHandlers';
import {
  appendMockProducts,
  resetMockCatalog,
} from '../../../mocks/productHandlers';
import {
  resetMockCapabilities,
  setMockCapabilities,
} from '../../../mocks/salesSeed';
import {
  handlers,
  ADMIN_MOCK_USER,
  resetMockAuth,
  resetMockBrainState,
  resetMockDashboard,
  setMockDashboardOverviewOverride,
} from '../../../mocks/handlers';
import { loginMockSalesUser } from '../../../test/loginMockSalesUser';
import { tokenStorage } from '../../../lib/auth/tokenStorage';
import { useAuthStore } from '../../../stores/authStore';
import type {
  CurrentUser,
  InventoryBatch,
  InventoryLocation,
  PermissionScope,
  Product,
  ReorderRule,
  Role,
  RuntimeMode,
  StockBalance,
} from '../../../types/api';
import {
  isBalanceExpired,
  isBatchExpired,
  localDateOffset,
  useInventoryBranchState,
} from '../hooks/useInventoryBranchState';
import {
  createInventoryLocation,
  getInventorySummary,
  patchInventoryLocation,
} from '../api/inventoryApi';
import { apiClient } from '../../../lib/api/client';
import { InventoryBranchBar } from './InventoryBranchBar';
import { BatchAuditTab } from './BatchAuditTab';
import { StockBalancesTab } from './StockBalancesTab';
import { StockOverviewTab } from './StockOverviewTab';
import { StorageLocationsTab } from './StorageLocationsTab';

const DOWNTOWN_BRANCH_ID = MOCK_BRANCH_IDS.DOWNTOWN;
const server = setupServer(...handlers);

let activeQueryClient: QueryClient | null = null;

function createTestQueryClient(): QueryClient {
  const client = new QueryClient({
    defaultOptions: {
      queries: { retry: false },
      mutations: { retry: false },
    },
  });
  activeQueryClient = client;
  return client;
}

function setAuthUser(options: {
  role: Role;
  scopes: PermissionScope[];
  runtimeMode: RuntimeMode;
  branchScope?: 'ALL' | 'ASSIGNED';
  branchIds?: string[];
}) {
  const user: CurrentUser = {
    user_id: currentUserFixture.user_id,
    employee_id: currentUserFixture.employee_id,
    organization_id: currentUserFixture.organization_id,
    username: currentUserFixture.username,
    role: options.role,
    branch_scope: options.branchScope ?? 'ALL',
    branch_ids: options.branchIds ?? [],
    scopes: options.scopes,
    runtime_mode: options.runtimeMode,
  };
  useAuthStore.setState({
    currentUser: user,
    activeBranchId: DOWNTOWN_BRANCH_ID,
    isAuthenticated: true,
    isInitializing: false,
  });
}

function renderWithProviders(
  ui: React.ReactElement,
  initialEntries: string[] = ['/']
) {
  const client = createTestQueryClient();
  return render(
    <QueryClientProvider client={client}>
      <MemoryRouter initialEntries={initialEntries}>{ui}</MemoryRouter>
    </QueryClientProvider>
  );
}

function LocationSearchProbe() {
  const location = useLocation();
  return <output data-testid="location-search">{location.search}</output>;
}

function BranchSelectorHarness() {
  const state = useInventoryBranchState();
  return (
    <div>
      <InventoryBranchBar
        branchId={state.branchId}
        branchOptions={state.branchOptions}
        isLoading={state.isBranchesLoading}
        error={state.branchesError}
        onSelectBranch={state.onSelectBranch}
        onRetry={state.onRetryBranches}
      />
      <p data-testid="active-branch-name">{state.branchName}</p>
    </div>
  );
}

beforeAll(() => server.listen());
beforeEach(async () => {
  resetMockAuth();
  resetMockBrainState();
  resetMockDashboard();
  setMockCapabilities({ stage: 2, runtime_mode: 'Cloud' });
  await loginMockSalesUser(ADMIN_MOCK_USER.username);
  resetMockBranches();
  resetMockCatalog();
  resetMockInventory();
  setAuthUser({
    role: 'Admin',
    scopes: ['inventory:read', 'inventory:write'],
    runtimeMode: 'Cloud',
  });
});
afterEach(() => {
  resetMockAuth();
  resetMockBrainState();
  resetMockCapabilities();
  resetMockDashboard();
  tokenStorage.clearAllNodes();
  server.resetHandlers();
  if (activeQueryClient) {
    activeQueryClient.clear();
    activeQueryClient = null;
  }
  useAuthStore.setState({
    currentUser: null,
    activeBranchId: null,
    isAuthenticated: false,
    isInitializing: false,
  });
  cleanup();
  vi.restoreAllMocks();
});
afterAll(() => server.close());

describe('InventoryBranchBar & useInventoryBranchState', () => {
  it('validates summary IDs before sending a request and trims both valid IDs', async () => {
    const get = vi.spyOn(apiClient, 'get');
    const ids = {
      branch_id: DOWNTOWN_BRANCH_ID,
      product_id: INITIAL_BALANCES[0].product_id,
    };
    await expect(
      getInventorySummary({ ...ids, branch_id: '' })
    ).rejects.toThrow('branch_id is required');
    await expect(
      getInventorySummary({ ...ids, product_id: '   ' })
    ).rejects.toThrow('product_id is required');
    expect(get).not.toHaveBeenCalled();
    await getInventorySummary({
      branch_id: ' ' + ids.branch_id,
      product_id: ids.product_id + ' ',
    });
    expect(get).toHaveBeenCalledWith('/inventory/summary', { params: ids });
  });

  it('loads active MEDCARE branches with branch_code (MED-DT, MED-ALX) and switches active branch', async () => {
    const user = userEvent.setup();
    renderWithProviders(<BranchSelectorHarness />);

    const branchSelect = await screen.findByLabelText('Branch');
    expect(branchSelect).toBeInstanceOf(HTMLSelectElement);
    if (!(branchSelect instanceof HTMLSelectElement)) return;

    const optionLabels = Array.from(branchSelect.options).map((o) => o.text);
    expect(optionLabels).toEqual([
      'MedCare - Downtown Flagship (MED-DT)',
      'MedCare - Alexandria Corniche (MED-ALX)',
    ]);
    expect(screen.getByTestId('active-branch-name').textContent).toBe(
      'MedCare - Downtown Flagship (MED-DT)'
    );

    await user.selectOptions(branchSelect, MOCK_BRANCH_IDS.ALEXANDRIA);
    expect(screen.getByTestId('active-branch-name').textContent).toBe(
      'MedCare - Alexandria Corniche (MED-ALX)'
    );
  });
});

function makeStockRows(count: number) {
  const products: Product[] = [];
  const batches: InventoryBatch[] = [];
  const balances: StockBalance[] = [];
  const reorderRules: ReorderRule[] = [];

  for (let i = 1; i <= count; i += 1) {
    const isTarget = i <= 30;
    const isLowStock = i <= 40;
    const productId = `33333333-1000-4333-8333-${String(i).padStart(12, '0')}`;
    const batchId = `33333333-2000-4333-8333-${String(i).padStart(12, '0')}`;
    const product: Product = {
      product_id: productId,
      organization_id: ORGANIZATION_ID,
      category_id: '11111111-5555-4111-8111-000000000001',
      sku: `SKU-UI-${String(i).padStart(2, '0')}`,
      barcode: `6228000${String(i).padStart(6, '0')}`,
      name: isTarget
        ? `Amoxicillin Comp ${String(i).padStart(2, '0')}`
        : `Ibuprofen Other ${String(i).padStart(2, '0')}`,
      generic_name: isTarget ? 'Amoxicillin' : 'Ibuprofen',
      brand_name: isTarget ? 'TargetBrand' : 'OtherBrand',
      base_uom_code: 'TAB',
      tax_rate: 0,
      lot_tracking_required: true,
      expiry_alert_days: 30,
      is_active: true,
      uoms: [],
      created_at: '2026-01-01T00:00:00+00:00',
      updated_at: '2026-01-01T00:00:00+00:00',
    };
    const batch: InventoryBatch = {
      batch_id: batchId,
      organization_id: ORGANIZATION_ID,
      product_id: productId,
      batch_number: `LOT-UI-${String(i).padStart(2, '0')}`,
      manufactured_on: '2026-01-01',
      expires_on: '2028-01-01',
      quality_status: 'AVAILABLE',
      updated_at: '2026-01-01T00:00:00+00:00',
    };
    const onHand = isLowStock ? 5 : 100;
    const balance: StockBalance = {
      organization_id: ORGANIZATION_ID,
      branch_id: DOWNTOWN_BRANCH_ID,
      product_id: productId,
      product_sku: product.sku,
      product_name: product.name,
      base_uom_code: 'TAB',
      location_id: MOCK_LOCATION_IDS.MAIN_SELLABLE,
      location_code: 'MAIN-SELLABLE',
      location_type: 'SELLABLE',
      is_location_sellable: true,
      batch_id: batchId,
      batch_number: batch.batch_number,
      manufactured_on: batch.manufactured_on,
      expires_on: batch.expires_on,
      quality_status: 'AVAILABLE',
      on_hand_qty_base: onHand,
      available_qty_base: onHand,
      average_unit_cost: 10,
      updated_at: '2026-01-01T00:00:00+00:00',
      row_version: 1,
    };
    products.push(product);
    batches.push(batch);
    balances.push(balance);
    if (isLowStock) {
      reorderRules.push({
        reorder_rule_id: `33333333-8888-4333-8333-${String(i).padStart(12, '0')}`,
        organization_id: ORGANIZATION_ID,
        branch_id: DOWNTOWN_BRANCH_ID,
        product_id: productId,
        reorder_point_base: 10,
        reorder_quantity_base: 50,
        max_quantity_base: 200,
        is_active: true,
        updated_at: '2026-01-01T00:00:00+00:00',
      });
    }
  }

  return { products, balances, batches, reorderRules };
}

function freezeMedcareDate() {
  vi.useFakeTimers({ toFake: ['Date'] });
  vi.setSystemTime(new Date('2026-12-01T12:00:00Z'));
  onTestFinished(() => {
    vi.useRealTimers();
  });
}

describe('StockOverviewTab', () => {
  it.each(['Overview', 'Balances'])(
    'measures cold requests for %s on a large branch',
    async (view) => {
      freezeMedcareDate();
      const { products, balances, batches, reorderRules } = makeStockRows(201);
      const extra = {
        ...balances[200],
        location_id: MOCK_LOCATION_IDS.QUAR_01,
        location_code: 'QUAR-01',
        location_type: 'QUARANTINE' as const,
        is_location_sellable: false,
        available_qty_base: 0,
      };
      balances.push(extra);
      appendMockProducts(products);
      seedMockInventoryBalances(balances, { products, batches, reorderRules });
      const urls: URL[] = [];
      const record = ({ request }: { request: Request }) =>
        urls.push(new URL(request.url));
      server.events.on('request:start', record);
      onTestFinished(() =>
        server.events.removeListener('request:start', record)
      );
      const details = () =>
        urls.filter((u) => /\/products\/[^/]+$/.test(u.pathname)).length;
      const summary = () =>
        urls.filter((u) => u.pathname.endsWith('/inventory/summary')).length;
      const overview = view === 'Overview';
      const user = userEvent.setup();
      renderWithProviders(
        overview ? (
          <StockOverviewTab
            branchId={DOWNTOWN_BRANCH_ID}
            branchName="Downtown"
          />
        ) : (
          <StockBalancesTab branchId={DOWNTOWN_BRANCH_ID} />
        )
      );
      await screen.findByText('Showing 1–25 of 202');
      await waitFor(() => expect(activeQueryClient?.isFetching()).toBe(0), {
        timeout: 15000,
      });
      expect(urls).toHaveLength(overview ? 6 : 5);
      expect(details()).toBe(0);
      expect(summary()).toBe(0);
      if (overview) {
        expect(screen.getByText('40')).toBeDefined();
        expect(screen.getByText('Partial balance view')).toBeDefined();
        expect(
          urls
            .filter((url) => url.pathname.endsWith('/inventory/balances'))
            .map((url) => url.searchParams.get('stock_status'))
            .sort()
        ).toEqual(['EXPIRED', 'NEAR_EXPIRY', null]);
        expect(
          urls.some((url) => url.pathname.endsWith('/inventory/batches'))
        ).toBe(false);
      }
      if (!overview) {
        await user.click(
          screen.getByRole('button', {
            name: /Toggle batch breakdown for Amoxicillin Comp 01/,
          })
        );
        await screen.findByText('Branch Totals');
        await screen.findByText('Total On-Hand');
        expect(screen.getByText('Total Available')).toBeDefined();
        expect(screen.getByText('Weighted Avg Cost')).toBeDefined();
        // Hydrated from 1 cached 200-product page -> zero N+1 GET /products/:id calls
        expect(details()).toBe(0);
        expect(summary()).toBe(1);
        expect(
          urls.filter((u) => u.pathname.endsWith('/products')).length
        ).toBe(1);
        expect(urls).toHaveLength(8);
      }
    },
    25000
  );

  it('counts positive lots once across locations and filters zero-stock rows out of flagged alerts', async () => {
    vi.useFakeTimers({ toFake: ['Date'] });
    vi.setSystemTime(new Date('2026-11-30T22:30:00Z')); // Dec 1 in Cairo
    onTestFinished(() => {
      vi.useRealTimers();
    });
    const { products, balances, batches, reorderRules } = makeStockRows(205);
    const setLot = (
      index: number,
      date: string,
      quality: InventoryBatch['quality_status'],
      qty: number
    ) => {
      Object.assign(batches[index], {
        expires_on: date,
        quality_status: quality,
      });
      Object.assign(balances[index], {
        expires_on: date,
        quality_status: quality,
        on_hand_qty_base: qty,
        available_qty_base: 0,
      });
    };
    setLot(200, '2026-12-01', 'AVAILABLE', 0);
    setLot(201, '2026-12-01', 'AVAILABLE', 2);
    setLot(202, '2026-12-31', 'AVAILABLE', 7);
    products[202].expiry_alert_days = 0;
    setLot(203, '2027-01-01', 'QUARANTINED', 1);
    setLot(204, '2027-01-01', 'RECALLED', 2);
    balances.push({
      ...balances[202],
      location_id: MOCK_LOCATION_IDS.QUAR_01,
      location_code: 'QUAR-01',
      location_type: 'QUARANTINE',
      is_location_sellable: false,
    });
    seedMockInventoryBalances(balances, { products, batches, reorderRules });
    appendMockProducts(products);
    const user = userEvent.setup();
    renderWithProviders(
      <StockOverviewTab branchId={DOWNTOWN_BRANCH_ID} branchName="Downtown" />
    );
    await screen.findByText('Business date 2026-12-01');
    // Zero-stock expired lot (LOT-UI-201, on_hand=0) is excluded from flagged alerts; LOT-UI-202 (qty=2) is shown.
    expect(screen.queryByText('LOT-UI-201')).toBeNull();
    expect(await screen.findByText('LOT-UI-202')).toBeDefined();
    expect(screen.getAllByText('LOT-UI-203')).toHaveLength(2);
    for (const [label, count] of [
      ['Low stock', '40'],
      ['Out of stock', '1'],
      ['Near expiry', '1'],
      ['Expired batches', '1'],
    ] as const) {
      const card = screen.getByText(label).parentElement?.parentElement;
      if (!card) throw new Error(label);
      expect(within(card).getByText(count)).toBeDefined();
    }
    for (let p = 1; p <= 8; p++) {
      await user.click(screen.getByRole('button', { name: 'Next page' }));
      await screen.findByText(
        'Showing ' +
          (p * 25 + 1) +
          '–' +
          Math.min(206, (p + 1) * 25) +
          ' of 206'
      );
    }
    expect(await screen.findByText('QUARANTINED')).toBeDefined();
    expect(screen.getByText('RECALLED')).toBeDefined();
    expect(screen.getAllByText('LOT-UI-203')).toHaveLength(2);
  });
  it('uses the organization business date and defaults a zero expiry rule to 30 days only on expansion', async () => {
    const { products, balances, batches } = makeStockRows(1);
    products[0].expiry_alert_days = 0;
    const rows = ['2026-12-01', '2026-12-31', '2027-01-01'].map(
      (expires_on, index) => ({
        ...balances[0],
        batch_id: crypto.randomUUID(),
        batch_number: 'Boundary ' + index,
        expires_on,
      })
    );
    appendMockProducts(products);
    seedMockInventoryBalances(rows, {
      products,
      batches: rows.map((row) => ({
        ...batches[0],
        batch_id: row.batch_id,
        batch_number: row.batch_number,
        expires_on: row.expires_on,
      })),
    });
    setMockDashboardOverviewOverride({ as_of_business_date: '2026-12-01' });
    renderWithProviders(<StockBalancesTab branchId={DOWNTOWN_BRANCH_ID} />);
    await userEvent
      .setup()
      .click(
        await screen.findByRole('button', { name: /Toggle batch breakdown/ })
      );
    expect(
      await within(screen.getAllByRole('table')[1]).findByText('Expiring soon')
    ).toBeDefined();
    const lot = (index: number) =>
      screen.getByText('Boundary ' + index).closest('tr')?.textContent;
    expect(lot(0)).toContain('Expired');
    expect(lot(1)).toContain('Expiring soon');
    expect(lot(2)).not.toMatch(/Expired|Expiring soon/);
  });
  it('avoids Stage 2 reads on Stage 1 while keeping stock visible', async () => {
    setMockCapabilities({ stage: 1, runtime_mode: 'Cloud' });
    const requests: URL[] = [];
    const record = ({ request }: { request: Request }) =>
      requests.push(new URL(request.url));
    server.events.on('request:start', record);
    onTestFinished(() => server.events.removeListener('request:start', record));
    renderWithProviders(
      <StockOverviewTab branchId={DOWNTOWN_BRANCH_ID} branchName="Downtown" />
    );
    await screen.findByText('MEDCARE-LOT-EXP');
    expect(screen.getByText(/current page/i)).toBeDefined();
    expect(
      requests.some(
        (url) =>
          url.pathname.endsWith('/dashboard/overview') ||
          url.searchParams.has('stock_status')
      )
    ).toBe(false);
  });

  it('renders computed MEDCARE KPIs, explicit Unavailable Brain telemetry, and flagged lots', async () => {
    freezeMedcareDate();
    renderWithProviders(
      <StockOverviewTab
        branchId={DOWNTOWN_BRANCH_ID}
        branchName="MedCare - Downtown Flagship (MED-DT)"
      />
    );

    await waitFor(() => {
      expect(screen.getByText('890')).toBeDefined();
    });

    expect(screen.getByText('Brain Telemetry — Unavailable')).toBeDefined();
    expect(await screen.findByText('MEDCARE-LOT-EXP')).toBeDefined();
    expect(screen.getByText('MEDCARE-LOT-2602')).toBeDefined();
    expect(screen.getByText('DMG-01')).toBeDefined();
    expect(screen.getByText('Expired')).toBeDefined();
    expect(await screen.findByText('Expiring soon')).toBeDefined();
  });

  it('shows Unavailable and retries cleanly when balances or locations fail', async () => {
    const user = userEvent.setup();
    let failBalancesOnce = true;
    server.use(
      http.get('*/api/v1/inventory/balances', () => {
        if (failBalancesOnce) {
          failBalancesOnce = false;
          return HttpResponse.json(
            { error: { code: 'INTERNAL_SERVER_ERROR', message: 'Boom' } },
            { status: 500 }
          );
        }
        return undefined;
      })
    );

    const { unmount } = renderWithProviders(
      <StockOverviewTab
        branchId={DOWNTOWN_BRANCH_ID}
        branchName="MedCare - Downtown Flagship (MED-DT)"
      />
    );

    await waitFor(() => {
      expect(
        screen.getByText('Could not load inventory overview')
      ).toBeDefined();
    });
    expect(screen.getAllByText('Unavailable').length).toBeGreaterThanOrEqual(2);

    await user.click(screen.getByRole('button', { name: 'Retry' }));
    await waitFor(() => {
      expect(screen.getByText('890')).toBeDefined();
    });
    unmount();

    server.resetHandlers();
    let failLocationsOnce = true;
    server.use(
      http.get('*/api/v1/inventory/locations', () => {
        if (failLocationsOnce) {
          failLocationsOnce = false;
          return HttpResponse.json(
            {
              error: {
                code: 'INTERNAL_SERVER_ERROR',
                message: 'Locations down',
              },
            },
            { status: 500 }
          );
        }
        return undefined;
      })
    );

    renderWithProviders(
      <StockOverviewTab
        branchId={DOWNTOWN_BRANCH_ID}
        branchName="MedCare - Downtown Flagship (MED-DT)"
      />
    );

    await waitFor(() => {
      expect(
        screen.getByText('Could not load inventory overview')
      ).toBeDefined();
    });
    await user.click(screen.getByRole('button', { name: 'Retry' }));
    await waitFor(() => {
      expect(screen.getByText('MEDCARE-LOT-EXP')).toBeDefined();
    });
  });
});

describe('StockBalancesTab', () => {
  it('renders MEDCARE balances, FEFO order (LOT-EXP, LOT-2602 before LOT-2601), DAMAGED, NON-LOT, and zero Reserved', async () => {
    freezeMedcareDate();
    const user = userEvent.setup();
    renderWithProviders(<StockBalancesTab branchId={DOWNTOWN_BRANCH_ID} />);

    await waitFor(() => {
      expect(
        screen.getByText('Augmentin 1g Film-Coated Tablets')
      ).toBeDefined();
      expect(screen.getByText('Panadol Extra 500mg')).toBeDefined();
      expect(screen.getByText('Vitamin D3 5000 IU')).toBeDefined();
    });

    expect(screen.queryByText(/Reserved/i)).toBeNull();
    expect(screen.getByText('MED-AUG-1000')).toBeDefined();
    expect(screen.getByText('MED-PAN-500')).toBeDefined();
    expect(screen.getByText('MED-VIT-D3')).toBeDefined();
    expect(screen.getByText('400')).toBeDefined();
    expect(screen.getByText('350')).toBeDefined();
    expect(screen.getByText('EGP 7.13')).toBeDefined();

    const statusSelect = screen.getByLabelText('Status');
    expect(statusSelect).toBeInstanceOf(HTMLSelectElement);
    if (statusSelect instanceof HTMLSelectElement) {
      const optionValues = Array.from(statusSelect.options).map((o) => o.value);
      expect(optionValues).toEqual([
        '',
        'IN_STOCK',
        'LOW_STOCK',
        'OUT_OF_STOCK',
        'NEAR_EXPIRY',
        'EXPIRED',
      ]);
    }

    const expandAug = screen.getByRole('button', {
      name: 'Toggle batch breakdown for Augmentin 1g Film-Coated Tablets',
    });
    expect(expandAug.getAttribute('aria-expanded')).toBe('false');
    await user.click(expandAug);
    expect(expandAug.getAttribute('aria-expanded')).toBe('true');

    const batchCells = screen
      .getAllByText(/^MEDCARE-LOT-/)
      .map((node) => node.textContent);
    expect(batchCells).toEqual([
      'MEDCARE-LOT-EXP',
      'MEDCARE-LOT-2602',
      'MEDCARE-LOT-2601',
    ]);
    expect(screen.getByText('DMG-01')).toBeDefined();
    const batchTable = within(screen.getAllByRole('table')[1]);
    expect(await batchTable.findByText('Expiring soon')).toBeDefined();
    const expiredBadges = batchTable.getAllByText('Expired');
    expect(expiredBadges.length).toBeGreaterThanOrEqual(1);
    expect(screen.queryByText('v3')).toBeNull();
    expect(expiredBadges[0]?.closest('tr')?.className).toContain(
      'bg-danger-soft/40'
    );
    expect(
      batchTable.getByText('Expiring soon').closest('tr')?.className
    ).toContain('bg-warning-soft/40');

    const expandVitD = screen.getByRole('button', {
      name: 'Toggle batch breakdown for Vitamin D3 5000 IU',
    });
    await user.click(expandVitD);
    expect(screen.getAllByText('No batch').length).toBeGreaterThanOrEqual(1);
    expect(screen.getAllByText('—').length).toBeGreaterThanOrEqual(2);
  });

  it('filters on the server by debounced search, Storage location, Stock Status (with URL sync), and clears filters without rendering a current-page banner', async () => {
    const user = userEvent.setup();
    renderWithProviders(
      <>
        <LocationSearchProbe />
        <StockBalancesTab branchId={DOWNTOWN_BRANCH_ID} />
      </>
    );

    await waitFor(() => {
      expect(
        screen.getByText('Augmentin 1g Film-Coated Tablets')
      ).toBeDefined();
    });
    expect(screen.queryByText(/filter the current page/i)).toBeNull();

    await user.type(screen.getByLabelText('Search medicines'), '6221001000019');
    await waitFor(() => {
      expect(screen.queryByText('Panadol Extra 500mg')).toBeNull();
    });
    expect(screen.getByText('Augmentin 1g Film-Coated Tablets')).toBeDefined();

    await user.click(screen.getByRole('button', { name: 'Clear filters' }));
    expect(await screen.findByText('Panadol Extra 500mg')).toBeDefined();

    await user.selectOptions(
      screen.getByLabelText('Storage location'),
      MOCK_LOCATION_IDS.DMG_01
    );
    await waitFor(() => {
      expect(screen.queryByText('Panadol Extra 500mg')).toBeNull();
    });
    expect(screen.getByText('Augmentin 1g Film-Coated Tablets')).toBeDefined();

    await user.click(screen.getByRole('button', { name: 'Clear filters' }));
    expect(await screen.findByText('Panadol Extra 500mg')).toBeDefined();

    await user.selectOptions(screen.getByLabelText('Status'), 'EXPIRED');
    await waitFor(() => {
      expect(screen.queryByText('Panadol Extra 500mg')).toBeNull();
    });
    expect(screen.getByText('Augmentin 1g Film-Coated Tablets')).toBeDefined();
    expect(screen.getByTestId('location-search').textContent).toBe(
      '?stock_status=EXPIRED'
    );

    await user.click(screen.getByRole('button', { name: 'Clear filters' }));
    await waitFor(() => {
      expect(screen.getByTestId('location-search').textContent).toBe('');
      expect(screen.getByText('Panadol Extra 500mg')).toBeDefined();
    });
  });

  it('breaks equal expiry ties by batch_id ascending rather than batch_number', async () => {
    const user = userEvent.setup();
    const batchIdFirst = '00000000-0000-4000-8000-000000000001';
    const batchIdSecond = '00000000-0000-4000-8000-000000000002';

    server.use(
      http.get('*/api/v1/inventory/balances', () =>
        HttpResponse.json({
          items: [
            {
              ...INITIAL_BALANCES[0],
              batch_id: batchIdSecond,
              batch_number: 'LOT-AAA',
              expires_on: '2027-06-01',
              on_hand_qty_base: 10,
              available_qty_base: 10,
            },
            {
              ...INITIAL_BALANCES[0],
              batch_id: batchIdFirst,
              batch_number: 'LOT-ZZZ',
              expires_on: '2027-06-01',
              on_hand_qty_base: 20,
              available_qty_base: 20,
            },
          ],
          page: 1,
          page_size: 200,
          total_count: 2,
          next_cursor: null,
        })
      )
    );

    renderWithProviders(<StockBalancesTab branchId={DOWNTOWN_BRANCH_ID} />);
    await waitFor(() => {
      expect(
        screen.getByText('Augmentin 1g Film-Coated Tablets')
      ).toBeDefined();
    });

    await user.click(
      screen.getByRole('button', {
        name: 'Toggle batch breakdown for Augmentin 1g Film-Coated Tablets',
      })
    );

    const lotCells = screen
      .getAllByText(/^LOT-/)
      .map((node) => node.textContent);
    expect(lotCells).toEqual(['LOT-ZZZ', 'LOT-AAA']);
  });

  it('surfaces an error on bare array or /products failure and retries cleanly', async () => {
    freezeMedcareDate();
    const user = userEvent.setup();
    server.use(
      http.get('*/api/v1/inventory/balances', () =>
        HttpResponse.json([inventoryBalanceFixture])
      )
    );

    const { unmount } = renderWithProviders(
      <StockBalancesTab branchId={DOWNTOWN_BRANCH_ID} />
    );

    await waitFor(() => {
      expect(screen.getByText('Could not load stock balances')).toBeDefined();
    });
    expect(screen.queryByText('No matching stock balances')).toBeNull();
    unmount();

    server.resetHandlers();
    let failProductsOnce = true;
    let directoryReads = 0;
    server.use(
      http.get('*/api/v1/products', () => {
        directoryReads++;
        return HttpResponse.json({
          items: [],
          page: 1,
          page_size: 200,
          total_count: 10001,
          next_cursor: null,
        });
      }),
      http.get('*/api/v1/products/:id', () => {
        if (failProductsOnce) {
          failProductsOnce = false;
          return HttpResponse.json(
            {
              error: {
                code: 'INTERNAL_SERVER_ERROR',
                message: 'Catalog down',
              },
            },
            { status: 500 }
          );
        }
        return undefined;
      })
    );

    renderWithProviders(<StockBalancesTab branchId={DOWNTOWN_BRANCH_ID} />);
    const expand = await screen.findByRole('button', {
      name: /Toggle batch breakdown for Augmentin/,
    });
    expect(failProductsOnce).toBe(true);
    await user.click(expand);
    const retry = await screen.findByRole('button', {
      name: 'Retry expiry alert rule',
    });
    expect(screen.getByText('Augmentin 1g Film-Coated Tablets')).toBeDefined();
    expect(screen.getByText('MEDCARE-LOT-2602')).toBeDefined();
    await user.click(retry);
    await within(screen.getAllByRole('table')[1]).findByText('Expiring soon');
    expect(screen.queryByText('Retry expiry alert rule')).toBeNull();
    // Single cached catalog page read; falls back to /products/:id when missing from page 1
    expect(directoryReads).toBe(1);
  });

  it('paginates multi-page PagedResult responses on the server and filters by Storage location', async () => {
    const user = userEvent.setup();
    const seenUrls: string[] = [];
    const summaryCalls: URL[] = [];
    let release = () => {};
    const pending = new Promise<void>((resolve) => {
      release = resolve;
    });
    server.use(
      http.get(
        '*/api/v1/inventory/summary',
        async () => {
          await pending;
          return HttpResponse.json(
            {
              error: {
                code: 'INTERNAL_SERVER_ERROR',
                message: 'Unavailable',
                trace_id: 'inventory-branch-500',
              },
            },
            { status: 500 }
          );
        },
        { once: true }
      ),
      http.get('*/api/v1/inventory/summary', ({ request }) => {
        summaryCalls.push(new URL(request.url));
        const { organization_id, branch_id, product_id, base_uom_code } =
          INITIAL_BALANCES[0];
        return HttpResponse.json({
          organization_id,
          branch_id,
          product_id,
          base_uom_code,
          total_on_hand_qty_base: 20,
          total_available_qty_base: 20,
          weighted_average_unit_cost_base: 3,
          locations_and_lots: [],
        });
      }),
      http.get('*/api/v1/inventory/balances', ({ request }) => {
        seenUrls.push(request.url);
        const url = new URL(request.url);
        const page = url.searchParams.get('page') ?? '1';
        const locationId = url.searchParams.get('location_id') ?? '';
        if (locationId === MOCK_LOCATION_IDS.QUAR_01) {
          return HttpResponse.json({
            items: [
              {
                ...INITIAL_BALANCES[0],
                location_id: MOCK_LOCATION_IDS.QUAR_01,
                location_code: 'QUAR-01',
                location_type: 'QUARANTINE',
                is_location_sellable: false,
                on_hand_qty_base: 12,
                available_qty_base: 0,
              },
            ],
            page: 1,
            page_size: 25,
            total_count: 1,
            next_cursor: null,
          });
        }
        if (page === '2') {
          return HttpResponse.json({
            items: [
              {
                ...INITIAL_BALANCES[0],
                location_id: MOCK_LOCATION_IDS.QUAR_01,
                location_code: 'QUAR-01',
                on_hand_qty_base: 12,
                available_qty_base: 12,
              },
            ],
            page: 2,
            page_size: 1,
            total_count: 2,
            next_cursor: null,
          });
        }
        return HttpResponse.json({
          items: [
            {
              ...INITIAL_BALANCES[0],
              on_hand_qty_base: 8,
              available_qty_base: 8,
            },
          ],
          page: 1,
          page_size: 1,
          total_count: 2,
          next_cursor: null,
        });
      })
    );

    renderWithProviders(<StockBalancesTab branchId={DOWNTOWN_BRANCH_ID} />);
    await waitFor(() => {
      expect(screen.getAllByText('8').length).toBeGreaterThanOrEqual(2);
    });
    expect(
      seenUrls.map((raw) => new URL(raw).searchParams.get('page'))
    ).toEqual(['1']);

    expect(summaryCalls).toHaveLength(0);
    await user.click(
      screen.getByRole('button', { name: /Toggle batch breakdown/ })
    );
    await screen.findByRole('status', { name: 'Loading branch totals' });
    release();
    const retryTotals = await screen.findByRole('button', {
      name: 'Retry branch totals',
    });
    expect(screen.getByText(/Support ref:/i)).toBeDefined();
    await user.click(retryTotals);
    expect(await screen.findByText('EGP 3.00')).toBeDefined();
    expect(
      (await screen.findByText('Total On-Hand')).nextElementSibling?.textContent
    ).toContain('20');
    expect(summaryCalls[0]?.searchParams.get('branch_id')).toBe(
      DOWNTOWN_BRANCH_ID
    );
    expect(summaryCalls[0]?.searchParams.get('product_id')).toBe(
      INITIAL_BALANCES[0].product_id
    );
    await user.click(screen.getByRole('button', { name: 'Next page' }));
    await waitFor(() => {
      expect(screen.getAllByText('12').length).toBeGreaterThanOrEqual(2);
    });
    expect(
      seenUrls.map((raw) => new URL(raw).searchParams.get('page'))
    ).toEqual(['1', '2']);

    // Expanded state resets on page change; re-expand to verify branch totals stay consistent
    await user.click(
      screen.getByRole('button', { name: /Toggle batch breakdown/ })
    );
    expect(
      (await screen.findByText('Total On-Hand')).nextElementSibling?.textContent
    ).toContain('20');
    expect(
      within(screen.getAllByRole('rowgroup')[0]).getByRole('columnheader', {
        name: 'On-hand',
      })
    ).toBeDefined();
    await user.selectOptions(
      screen.getByLabelText('Storage location'),
      MOCK_LOCATION_IDS.QUAR_01
    );
    await waitFor(() => {
      const latestUrl = new URL(seenUrls[seenUrls.length - 1] ?? '');
      expect(latestUrl.searchParams.get('location_id')).toBe(
        MOCK_LOCATION_IDS.QUAR_01
      );
      expect(latestUrl.searchParams.get('page')).toBe('1');
    });
  });

  it('flags same-day expiry (expires_on === today) without marking future zero-availability lots Expired across KPI cards, Overview, and Balances', async () => {
    vi.useFakeTimers({ toFake: ['Date'] });
    vi.setSystemTime(new Date(2026, 10, 27, 12));
    onTestFinished(() => {
      vi.useRealTimers();
    });
    const user = userEvent.setup();
    const today = localDateOffset(0);
    const tomorrow = localDateOffset(1);

    // Direct predicate checks
    expect(
      isBatchExpired(
        {
          batch_number: 'LOT-TODAY',
          expires_on: today,
          quality_status: 'AVAILABLE',
        },
        today
      )
    ).toBe(true);
    expect(
      isBatchExpired(
        {
          batch_number: 'NON-LOT',
          expires_on: today,
          quality_status: 'AVAILABLE',
        },
        today
      )
    ).toBe(false);

    const sellableZeroAvailableBalance = {
      ...INITIAL_BALANCES[0],
      batch_id: '11111111-aaaa-4111-8111-000000000099',
      batch_number: 'LOT-TZ-SYNC',
      expires_on: tomorrow,
      quality_status: 'AVAILABLE' as const,
      location_type: 'SELLABLE' as const,
      is_location_sellable: true,
      on_hand_qty_base: 40,
      available_qty_base: 0,
    };
    expect(
      isBalanceExpired(sellableZeroAvailableBalance, tomorrow, today)
    ).toBe(false);
    expect(
      isBalanceExpired(
        { ...sellableZeroAvailableBalance, is_location_sellable: false },
        tomorrow,
        today
      )
    ).toBe(false);

    const sameDayBalance = {
      ...INITIAL_BALANCES[0],
      batch_id: '11111111-aaaa-4111-8111-000000000098',
      batch_number: 'LOT-SAME-DAY',
      expires_on: today,
      quality_status: 'AVAILABLE' as const,
      location_type: 'SELLABLE' as const,
      is_location_sellable: true,
      on_hand_qty_base: 25,
      available_qty_base: 0,
    };

    server.use(
      http.get('*/api/v1/inventory/balances', ({ request }) => {
        const stockStatus = new URL(request.url).searchParams.get(
          'stock_status'
        );
        const items =
          stockStatus === 'EXPIRED'
            ? [sameDayBalance]
            : stockStatus === 'NEAR_EXPIRY'
              ? [sellableZeroAvailableBalance]
              : [sameDayBalance, sellableZeroAvailableBalance];
        return HttpResponse.json({
          items,
          page: 1,
          page_size: 25,
          total_count: items.length,
          next_cursor: null,
        });
      })
    );

    const { unmount } = renderWithProviders(
      <StockOverviewTab
        branchId={DOWNTOWN_BRANCH_ID}
        branchName="MedCare - Downtown Flagship (MED-DT)"
      />
    );

    await waitFor(() => {
      expect(screen.getByText('LOT-SAME-DAY')).toBeDefined();
      expect(screen.getByText('LOT-TZ-SYNC')).toBeDefined();
    });
    expect(screen.getByText(/Held or expired lots/).textContent).toContain('1');
    expect(screen.getAllByText('Expired')).toHaveLength(1);
    unmount();

    renderWithProviders(<StockBalancesTab branchId={DOWNTOWN_BRANCH_ID} />);
    await waitFor(() => {
      expect(
        screen.getByText('Augmentin 1g Film-Coated Tablets')
      ).toBeDefined();
    });

    await user.click(
      screen.getByRole('button', {
        name: 'Toggle batch breakdown for Augmentin 1g Film-Coated Tablets',
      })
    );
    expect(screen.getByText('LOT-SAME-DAY')).toBeDefined();
    expect(screen.getByText('LOT-TZ-SYNC')).toBeDefined();
    await waitFor(() =>
      expect(
        within(screen.getAllByRole('table')[1]).getAllByText('Expired')
      ).toHaveLength(1)
    );

    await user.selectOptions(screen.getByLabelText('Status'), 'EXPIRED');
    await waitFor(() => {
      expect(screen.queryByText('LOT-TZ-SYNC')).toBeNull();
    });
    // Expanded state resets on filter change; re-expand to verify filtered batch
    await user.click(
      screen.getByRole('button', {
        name: 'Toggle batch breakdown for Augmentin 1g Film-Coated Tablets',
      })
    );
    expect(screen.getByText('LOT-SAME-DAY')).toBeDefined();
    expect(screen.queryByText('LOT-TZ-SYNC')).toBeNull();
  });

  it('debounces search by 300ms, resets page to 1 when filtering from page 2 without firing stale page=2 queries, and omits the current-page banner', async () => {
    const user = userEvent.setup();
    const balanceRequests: Array<{
      page: string | null;
      search: string | null;
      stockStatus: string | null;
    }> = [];

    server.use(
      http.get('*/api/v1/inventory/balances', ({ request }) => {
        const url = new URL(request.url);
        const page = url.searchParams.get('page');
        const search = url.searchParams.get('search');
        const stockStatus = url.searchParams.get('stock_status');
        balanceRequests.push({ page, search, stockStatus });

        if (search) {
          return HttpResponse.json({
            items: [INITIAL_BALANCES[3]],
            page: Number(page ?? '1'),
            page_size: 25,
            total_count: 1,
            next_cursor: null,
          });
        }

        if (page === '2') {
          return HttpResponse.json({
            items: [INITIAL_BALANCES[3]],
            page: 2,
            page_size: 1,
            total_count: 2,
            next_cursor: null,
          });
        }

        return HttpResponse.json({
          items: [INITIAL_BALANCES[0]],
          page: 1,
          page_size: 1,
          total_count: 2,
          next_cursor: '2',
        });
      })
    );

    renderWithProviders(<StockBalancesTab branchId={DOWNTOWN_BRANCH_ID} />);
    await screen.findByText('Augmentin 1g Film-Coated Tablets');
    expect(screen.queryByText(/filter the current page/i)).toBeNull();

    await user.click(screen.getByRole('button', { name: 'Next page' }));
    await screen.findByText('Panadol Extra 500mg');
    expect(screen.queryByText(/filter the current page/i)).toBeNull();

    const searchInput = screen.getByLabelText('Search medicines');
    const requestCountBeforeTyping = balanceRequests.length;
    await user.type(searchInput, 'panadol');

    // Immediately after typing (before 300ms debounce), no search request has fired.
    expect(
      balanceRequests
        .slice(requestCountBeforeTyping)
        .some((req) => req.search !== null)
    ).toBe(false);

    await waitFor(() => {
      expect(
        balanceRequests.some(
          (req) => req.search === 'panadol' && req.page === '1'
        )
      ).toBe(true);
    });
    expect(
      balanceRequests.some(
        (req) => req.search === 'panadol' && req.page === '2'
      )
    ).toBe(false);
    expect(screen.getByText('Page 1')).toBeDefined();
  });

  it('compacts pagination after server-side filtering using seedMockInventoryBalances (30 matching out of 50 -> 25 on Page 1 + 5 on Page 2)', async () => {
    const user = userEvent.setup();
    const { products, balances, batches, reorderRules } = makeStockRows(50);
    appendMockProducts(products);
    seedMockInventoryBalances(balances, { products, batches, reorderRules });

    renderWithProviders(<StockBalancesTab branchId={DOWNTOWN_BRANCH_ID} />);
    await screen.findByText('Showing 1–25 of 50');

    await user.type(screen.getByLabelText('Search medicines'), 'amoxicillin');
    await user.selectOptions(screen.getByLabelText('Status'), 'LOW_STOCK');

    await waitFor(() => {
      expect(screen.getByText('Showing 1–25 of 30')).toBeDefined();
    });
    expect(screen.queryByText(/filter the current page/i)).toBeNull();
    const page1Rows = screen.getAllByRole('button', {
      name: /Toggle batch breakdown for Amoxicillin Comp/,
    });
    expect(page1Rows).toHaveLength(25);
    expect(
      screen.getByRole('button', { name: 'Next page' }).hasAttribute('disabled')
    ).toBe(false);

    await user.click(screen.getByRole('button', { name: 'Next page' }));
    await waitFor(() => {
      expect(screen.getByText('Showing 26–30 of 30')).toBeDefined();
    });
    const page2Rows = screen.getAllByRole('button', {
      name: /Toggle batch breakdown for Amoxicillin Comp/,
    });
    expect(page2Rows).toHaveLength(5);
    expect(
      screen.getByRole('button', { name: 'Next page' }).hasAttribute('disabled')
    ).toBe(true);
  });

  it('renders 10,001 balance rows cleanly with server pagination and bounded overview notice without INVALID_RESPONSE', async () => {
    const page1Items = Array.from({ length: 25 }, (_, index) => ({
      ...INITIAL_BALANCES[0],
      batch_id: `11111111-aaaa-4111-8111-${String(index + 1).padStart(12, '0')}`,
      batch_number: `LOT-10K-${String(index + 1).padStart(3, '0')}`,
      on_hand_qty_base: 10,
      available_qty_base: 10,
    }));

    server.use(
      http.get('*/api/v1/inventory/balances', ({ request }) => {
        const url = new URL(request.url);
        const pageSize = Number(url.searchParams.get('page_size') ?? '25');
        return HttpResponse.json({
          items: url.searchParams.has('stock_status') ? [] : page1Items,
          page: 1,
          page_size: pageSize,
          total_count: url.searchParams.has('stock_status') ? 0 : 10001,
          next_cursor: url.searchParams.has('stock_status') ? null : 'page-2',
        });
      })
    );

    const { unmount } = renderWithProviders(
      <StockBalancesTab branchId={DOWNTOWN_BRANCH_ID} />
    );

    await waitFor(() => {
      expect(screen.getByText('Showing 1–25 of 10001')).toBeDefined();
    });
    expect(screen.queryByText('Could not load stock balances')).toBeNull();
    const nextButton = screen.getByRole('button', { name: 'Next page' });
    expect(nextButton.hasAttribute('disabled')).toBe(false);
    unmount();

    renderWithProviders(
      <StockOverviewTab
        branchId={DOWNTOWN_BRANCH_ID}
        branchName="MedCare - Downtown Flagship (MED-DT)"
      />
    );

    await waitFor(() => {
      expect(screen.getByText('Partial balance view')).toBeDefined();
    });
    expect(screen.getByText('Showing 1–25 of 10001')).toBeDefined();
    expect(screen.queryByText('Could not load inventory overview')).toBeNull();
  });

  it('keeps prior rows mounted without Skeleton flash and disables Pagination while paging or filtering within the same branch, then clears rows immediately on branch switch', async () => {
    const user = userEvent.setup();
    let resolvePage2!: () => void;
    let resolveFilter!: () => void;
    let resolveAlexandria!: () => void;
    let page2Requested = false;
    let filterRequested = false;
    let alexandriaRequested = false;
    let alexandriaLocation: string | null = null;

    const page2Promise = new Promise<void>((resolve) => {
      resolvePage2 = resolve;
    });
    const filterPromise = new Promise<void>((resolve) => {
      resolveFilter = resolve;
    });
    const alexandriaPromise = new Promise<void>((resolve) => {
      resolveAlexandria = resolve;
    });

    const augBalance = INITIAL_BALANCES[0];
    const panadolBalance = INITIAL_BALANCES.find(
      (b) => b.product_sku === 'MED-PAN-500'
    );
    const vitDBalance = INITIAL_BALANCES.find(
      (b) => b.product_sku === 'MED-VIT-D3'
    );
    const alxBalance = INITIAL_BALANCES.find(
      (b) => b.branch_id === MOCK_BRANCH_IDS.ALEXANDRIA
    );
    if (!panadolBalance || !vitDBalance || !alxBalance) {
      throw new Error('Expected seeded MEDCARE balances');
    }

    server.use(
      http.get('*/api/v1/inventory/balances', async ({ request }) => {
        const url = new URL(request.url);
        const branchId = url.searchParams.get('branch_id');
        const page = url.searchParams.get('page') ?? '1';
        const locationId = url.searchParams.get('location_id') ?? '';

        if (branchId === MOCK_BRANCH_IDS.ALEXANDRIA) {
          alexandriaRequested = true;
          alexandriaLocation = locationId;
          await alexandriaPromise;
          return HttpResponse.json({
            items: [alxBalance],
            page: 1,
            page_size: 25,
            total_count: 1,
            next_cursor: null,
          });
        }

        if (locationId === MOCK_LOCATION_IDS.QUAR_01) {
          filterRequested = true;
          await filterPromise;
          return HttpResponse.json({
            items: [
              {
                ...vitDBalance,
                location_id: MOCK_LOCATION_IDS.QUAR_01,
                location_code: 'QUAR-01',
                location_type: 'QUARANTINE',
              },
            ],
            page: 1,
            page_size: 25,
            total_count: 1,
            next_cursor: null,
          });
        }

        if (page === '2') {
          page2Requested = true;
          await page2Promise;
          return HttpResponse.json({
            items: [panadolBalance],
            page: 2,
            page_size: 1,
            total_count: 2,
            next_cursor: null,
          });
        }

        return HttpResponse.json({
          items: [augBalance],
          page: 1,
          page_size: 1,
          total_count: 2,
          next_cursor: '2',
        });
      })
    );

    function BalancesBranchHarness() {
      const [activeBranch, setActiveBranch] =
        useState<string>(DOWNTOWN_BRANCH_ID);
      return (
        <div>
          <button
            type="button"
            onClick={() => setActiveBranch(MOCK_BRANCH_IDS.ALEXANDRIA)}
          >
            Switch to Alexandria
          </button>
          <StockBalancesTab branchId={activeBranch} />
        </div>
      );
    }

    renderWithProviders(<BalancesBranchHarness />);

    expect(
      await screen.findByText('Augmentin 1g Film-Coated Tablets')
    ).toBeDefined();

    await user.click(screen.getByRole('button', { name: 'Next page' }));
    await waitFor(() => {
      expect(page2Requested).toBe(true);
    });

    expect(screen.getByText('Augmentin 1g Film-Coated Tablets')).toBeDefined();
    expect(
      screen.queryByRole('status', { name: 'Loading stock balances' })
    ).toBeNull();
    expect(
      screen.getByRole('button', { name: 'Next page' }).hasAttribute('disabled')
    ).toBe(true);
    expect(
      screen
        .getByRole('button', { name: 'Previous page' })
        .hasAttribute('disabled')
    ).toBe(true);

    resolvePage2();
    expect(await screen.findByText('Panadol Extra 500mg')).toBeDefined();
    expect(
      screen
        .getByRole('button', { name: 'Previous page' })
        .hasAttribute('disabled')
    ).toBe(false);

    await user.selectOptions(
      screen.getByLabelText('Storage location'),
      MOCK_LOCATION_IDS.QUAR_01
    );
    await waitFor(() => {
      expect(filterRequested).toBe(true);
    });

    expect(screen.getByText('Panadol Extra 500mg')).toBeDefined();
    expect(
      screen.queryByRole('status', { name: 'Loading stock balances' })
    ).toBeNull();
    expect(
      screen
        .getByRole('button', { name: 'Previous page' })
        .hasAttribute('disabled')
    ).toBe(true);
    expect(
      screen.getByRole('button', { name: 'Next page' }).hasAttribute('disabled')
    ).toBe(true);

    resolveFilter();
    expect(await screen.findByText('Vitamin D3 5000 IU')).toBeDefined();

    await user.click(
      screen.getByRole('button', { name: 'Switch to Alexandria' })
    );
    await waitFor(() => {
      expect(alexandriaRequested).toBe(true);
    });

    expect(screen.queryByText('Vitamin D3 5000 IU')).toBeNull();
    expect(screen.queryByText('Panadol Extra 500mg')).toBeNull();

    expect(alexandriaLocation).toBe('');
    resolveAlexandria();
    expect(
      await screen.findByText('Augmentin 1g Film-Coated Tablets')
    ).toBeDefined();
  });

  it('suppresses initial Skeleton on fast load (<150ms) and renders accessible Skeleton on slow load (>=150ms)', async () => {
    onTestFinished(() => {
      vi.useRealTimers();
    });

    let resolveFast!: () => void;
    const fastPromise = new Promise<void>((resolve) => {
      resolveFast = resolve;
    });
    server.use(
      http.get('*/api/v1/inventory/balances', async () => {
        await fastPromise;
        return HttpResponse.json({
          items: [INITIAL_BALANCES[0]],
          page: 1,
          page_size: 25,
          total_count: 1,
          next_cursor: null,
        });
      })
    );

    vi.useFakeTimers();
    const fastView = renderWithProviders(
      <StockBalancesTab branchId={DOWNTOWN_BRANCH_ID} />
    );
    expect(screen.queryByRole('status')).toBeNull();

    act(() => {
      vi.advanceTimersByTime(100);
    });
    expect(screen.queryByRole('status')).toBeNull();

    vi.useRealTimers();
    resolveFast();
    expect(
      await screen.findByText('Augmentin 1g Film-Coated Tablets')
    ).toBeDefined();
    expect(screen.queryByRole('status')).toBeNull();
    fastView.unmount();

    let resolveSlow!: () => void;
    const slowPromise = new Promise<void>((resolve) => {
      resolveSlow = resolve;
    });
    server.use(
      http.get('*/api/v1/inventory/balances', async () => {
        await slowPromise;
        return HttpResponse.json({
          items: [INITIAL_BALANCES[0]],
          page: 1,
          page_size: 25,
          total_count: 1,
          next_cursor: null,
        });
      })
    );

    vi.useFakeTimers();
    renderWithProviders(<StockBalancesTab branchId={DOWNTOWN_BRANCH_ID} />);
    expect(screen.queryByRole('status')).toBeNull();

    act(() => {
      vi.advanceTimersByTime(149);
    });
    expect(screen.queryByRole('status')).toBeNull();

    act(() => {
      vi.advanceTimersByTime(1);
    });
    const status = screen.getByRole('status', {
      name: 'Loading stock balances',
    });
    expect(status.getAttribute('aria-busy')).toBe('true');

    vi.useRealTimers();
    resolveSlow();
    expect(
      await screen.findByText('Augmentin 1g Film-Coated Tablets')
    ).toBeDefined();
    expect(
      screen.queryByRole('status', { name: 'Loading stock balances' })
    ).toBeNull();
  });
});

describe('StorageLocationsTab', () => {
  it('filters by is_sellable and include_inactive, creates a DAMAGED location (is_sellable locked false), enforces immutable location_type on edit, and toggles active', async () => {
    const user = userEvent.setup();
    renderWithProviders(<StorageLocationsTab branchId={DOWNTOWN_BRANCH_ID} />);

    await waitFor(() => {
      expect(screen.getByText('MAIN-SELLABLE')).toBeDefined();
      expect(screen.getByText('QUAR-01')).toBeDefined();
      expect(screen.getByText('DMG-01')).toBeDefined();
      expect(screen.getByText('SCRAP-01')).toBeDefined();
    });
    expect(screen.queryByText('OLD-BIN')).toBeNull();

    await user.selectOptions(
      screen.getByLabelText('Sellable filter'),
      'SELLABLE'
    );
    await waitFor(() => {
      expect(screen.getByText('MAIN-SELLABLE')).toBeDefined();
      expect(screen.queryByText('DMG-01')).toBeNull();
    });

    await user.selectOptions(
      screen.getByLabelText('Sellable filter'),
      'NON_SELLABLE'
    );
    await waitFor(() => {
      expect(screen.getByText('DMG-01')).toBeDefined();
      expect(screen.queryByText('MAIN-SELLABLE')).toBeNull();
    });

    await user.selectOptions(screen.getByLabelText('Sellable filter'), 'ALL');
    await user.click(screen.getByRole('switch', { name: 'Include inactive' }));
    await waitFor(() => {
      expect(screen.getByText('OLD-BIN')).toBeDefined();
    });
    await user.click(screen.getByRole('switch', { name: 'Include inactive' }));
    await waitFor(() => {
      expect(screen.queryByText('OLD-BIN')).toBeNull();
    });

    await user.click(screen.getByRole('button', { name: 'Add Location' }));
    const dialog = screen.getByRole('dialog');
    expect(
      within(dialog).queryByRole('switch', { name: 'Active location' })
    ).toBeNull();

    await user.type(
      within(dialog).getByLabelText('Location code'),
      'MAIN-SELLABLE'
    );
    await user.type(
      within(dialog).getByLabelText('Location name'),
      'Duplicate Shelf'
    );
    await user.click(
      within(dialog).getByRole('button', { name: 'Create location' })
    );

    await waitFor(() => {
      expect(within(dialog).getByText('Could not save location')).toBeDefined();
    });

    await user.clear(within(dialog).getByLabelText('Location code'));
    await user.type(within(dialog).getByLabelText('Location code'), 'DMG-02');
    await user.clear(within(dialog).getByLabelText('Location name'));
    await user.type(
      within(dialog).getByLabelText('Location name'),
      'Secondary Damaged Bay'
    );
    await user.selectOptions(
      within(dialog).getByLabelText('Location type'),
      'DAMAGED'
    );

    const sellableSwitch = within(dialog).getByRole('switch', {
      name: 'Sellable location',
    });
    expect(sellableSwitch.getAttribute('aria-checked')).toBe('false');
    expect(sellableSwitch).toBeInstanceOf(HTMLButtonElement);
    if (sellableSwitch instanceof HTMLButtonElement) {
      expect(sellableSwitch.disabled).toBe(true);
    }

    await user.click(
      within(dialog).getByRole('button', { name: 'Create location' })
    );

    await waitFor(() => {
      expect(screen.queryByRole('dialog')).toBeNull();
      expect(screen.getByText('DMG-02')).toBeDefined();
    });

    const dmgRow = screen.getByText('DMG-02').closest('tr');
    expect(dmgRow).not.toBeNull();
    if (!dmgRow) return;
    await user.click(within(dmgRow).getByRole('button', { name: 'Edit' }));

    const editDialog = screen.getByRole('dialog');
    expect(within(editDialog).queryByLabelText('Location type')).toBeNull();
    expect(within(editDialog).getByText('Damaged Area')).toBeDefined();
    expect(within(editDialog).getAllByText('Read-only')).toHaveLength(2);

    const editSellable = within(editDialog).getByRole('switch', {
      name: 'Sellable location',
    });
    expect(editSellable.getAttribute('aria-checked')).toBe('false');
    if (editSellable instanceof HTMLButtonElement) {
      expect(editSellable.disabled).toBe(true);
    }

    const saveButton = within(editDialog).getByRole('button', {
      name: 'Save changes',
    });
    expect(saveButton).toBeInstanceOf(HTMLButtonElement);
    if (saveButton instanceof HTMLButtonElement) {
      expect(saveButton.disabled).toBe(true);
    }

    const nameInput = within(editDialog).getByLabelText('Location name');
    await user.clear(nameInput);
    await user.type(nameInput, 'Secondary Damaged Bay Updated');
    if (saveButton instanceof HTMLButtonElement) {
      expect(saveButton.disabled).toBe(false);
    }
    await user.click(saveButton);

    await waitFor(() => {
      expect(screen.queryByRole('dialog')).toBeNull();
      expect(screen.getByText('Secondary Damaged Bay Updated')).toBeDefined();
    });

    await user.click(
      screen.getByRole('switch', { name: 'Toggle DMG-02 active' })
    );
    await waitFor(() => {
      expect(screen.queryByText('DMG-02')).toBeNull();
    });
  });

  it('supports Stage 1 server-side PagedResult pagination', async () => {
    const user = userEvent.setup();
    const generatedLocations: InventoryLocation[] = Array.from(
      { length: 22 },
      (_, index) => ({
        ...INITIAL_LOCATIONS[0],
        location_id: `11111111-9999-4111-8111-${String(index + 1).padStart(12, '0')}`,
        location_code: `BIN-${String(index + 1).padStart(2, '0')}`,
        name: `Shelf Bin ${index + 1}`,
      })
    );

    server.use(
      http.get('*/api/v1/inventory/locations', ({ request }) => {
        const url = new URL(request.url);
        const page = Number(url.searchParams.get('page') ?? '1');
        const pageSize = Number(url.searchParams.get('page_size') ?? '20');
        const start = (page - 1) * pageSize;
        const items = generatedLocations.slice(start, start + pageSize);
        return HttpResponse.json({
          items,
          page,
          page_size: pageSize,
          total_count: generatedLocations.length,
          next_cursor:
            page * pageSize < generatedLocations.length
              ? String(page + 1)
              : null,
        });
      })
    );

    renderWithProviders(<StorageLocationsTab branchId={DOWNTOWN_BRANCH_ID} />);

    await waitFor(() => {
      expect(screen.getByText('BIN-01')).toBeDefined();
      expect(screen.getByText('Showing 1–20 of 22')).toBeDefined();
    });

    await user.click(screen.getByRole('button', { name: 'Next page' }));
    await waitFor(() => {
      expect(screen.getByText('BIN-21')).toBeDefined();
      expect(screen.getByText('BIN-22')).toBeDefined();
      expect(screen.getByText('Showing 21–22 of 22')).toBeDefined();
    });

    await user.click(screen.getByRole('button', { name: 'Previous page' }));
    await waitFor(() => {
      expect(screen.getByText('BIN-01')).toBeDefined();
      expect(screen.getByText('Showing 1–20 of 22')).toBeDefined();
    });
  });

  it('enforces GA-018 Cloud-only location writes for Pharmacist and keeps Cashier read-only on both runtimes', async () => {
    setAuthUser({
      role: 'Pharmacist',
      scopes: ['inventory:read', 'inventory:write'],
      runtimeMode: 'Cloud',
    });
    const cloudView = renderWithProviders(
      <StorageLocationsTab branchId={DOWNTOWN_BRANCH_ID} />
    );
    await waitFor(() => {
      expect(screen.getByText('MAIN-SELLABLE')).toBeDefined();
    });
    expect(screen.getByRole('button', { name: 'Add Location' })).toBeDefined();
    expect(
      screen.getAllByRole('button', { name: 'Edit' }).length
    ).toBeGreaterThan(0);
    cloudView.unmount();

    setAuthUser({
      role: 'Pharmacist',
      scopes: ['inventory:read', 'inventory:write'],
      runtimeMode: 'BranchLocal',
    });
    const branchLocalView = renderWithProviders(
      <StorageLocationsTab branchId={DOWNTOWN_BRANCH_ID} />
    );
    await waitFor(() => {
      expect(screen.getByText('MAIN-SELLABLE')).toBeDefined();
    });
    expect(screen.getByText('Managed at Central Office')).toBeDefined();
    expect(
      screen.getByText(
        'Storage locations are managed from Central Office and synced automatically.'
      )
    ).toBeDefined();
    expect(screen.queryByRole('button', { name: 'Add Location' })).toBeNull();
    expect(screen.queryByRole('button', { name: 'Edit' })).toBeNull();
    expect(
      screen.queryByRole('switch', { name: /Toggle .* active/i })
    ).toBeNull();
    branchLocalView.unmount();

    for (const runtimeMode of ['Cloud', 'BranchLocal'] as const) {
      setAuthUser({
        role: 'Cashier',
        scopes: ['inventory:read'],
        runtimeMode,
      });
      const { unmount } = renderWithProviders(
        <StorageLocationsTab branchId={DOWNTOWN_BRANCH_ID} />
      );
      await waitFor(() => {
        expect(screen.getByText('MAIN-SELLABLE')).toBeDefined();
      });
      expect(screen.getByText('Read-only access')).toBeDefined();
      expect(screen.queryByRole('button', { name: 'Add Location' })).toBeNull();
      expect(screen.queryByRole('button', { name: 'Edit' })).toBeNull();
      unmount();
    }
  });

  it('rejects POST and PATCH /inventory/locations with 404 NOT_FOUND in BranchLocal MSW runtime (GA-018)', async () => {
    setMockCapabilities({ runtime_mode: 'BranchLocal' });
    try {
      await expect(
        createInventoryLocation({
          branch_id: DOWNTOWN_BRANCH_ID,
          location_code: 'BL-TEST',
          name: 'BranchLocal Blocked',
          location_type: 'SELLABLE',
        })
      ).rejects.toMatchObject({ status: 404, code: 'NOT_FOUND' });

      await expect(
        patchInventoryLocation(MOCK_LOCATION_IDS.MAIN_SELLABLE, {
          name: 'BranchLocal Blocked Patch',
        })
      ).rejects.toMatchObject({ status: 404, code: 'NOT_FOUND' });
    } finally {
      resetMockCapabilities();
    }
  });

  it('keeps prior rows mounted without Skeleton flash and disables Pagination while paging or filtering within the same branch, then clears rows immediately on branch switch', async () => {
    const user = userEvent.setup();
    let resolvePage2!: () => void;
    let resolveFilter!: () => void;
    let resolveAlexandria!: () => void;
    let page2Requested = false;
    let filterRequested = false;
    let alexandriaRequested = false;

    const page2Promise = new Promise<void>((resolve) => {
      resolvePage2 = resolve;
    });
    const filterPromise = new Promise<void>((resolve) => {
      resolveFilter = resolve;
    });
    const alexandriaPromise = new Promise<void>((resolve) => {
      resolveAlexandria = resolve;
    });

    const generatedLocations: InventoryLocation[] = Array.from(
      { length: 22 },
      (_, index) => ({
        ...INITIAL_LOCATIONS[0],
        location_id: `11111111-8888-4111-8111-${String(index + 1).padStart(12, '0')}`,
        location_code: `BIN-${String(index + 1).padStart(2, '0')}`,
        name: `Shelf Bin ${index + 1}`,
      })
    );
    const alxLocation = INITIAL_LOCATIONS.find(
      (loc) => loc.branch_id === MOCK_BRANCH_IDS.ALEXANDRIA
    );
    if (!alxLocation) {
      throw new Error('Expected seeded Alexandria location');
    }

    server.use(
      http.get('*/api/v1/inventory/locations', async ({ request }) => {
        const url = new URL(request.url);
        const branchId = url.searchParams.get('branch_id');
        const page = Number(url.searchParams.get('page') ?? '1');
        const isSellable = url.searchParams.get('is_sellable');

        if (branchId === MOCK_BRANCH_IDS.ALEXANDRIA) {
          alexandriaRequested = true;
          await alexandriaPromise;
          return HttpResponse.json({
            items: [alxLocation],
            page: 1,
            page_size: 20,
            total_count: 1,
            next_cursor: null,
          });
        }

        if (isSellable === 'true') {
          filterRequested = true;
          await filterPromise;
          return HttpResponse.json({
            items: [INITIAL_LOCATIONS[0]],
            page: 1,
            page_size: 20,
            total_count: 1,
            next_cursor: null,
          });
        }

        if (page === 2) {
          page2Requested = true;
          await page2Promise;
          return HttpResponse.json({
            items: generatedLocations.slice(20, 22),
            page: 2,
            page_size: 20,
            total_count: 22,
            next_cursor: null,
          });
        }

        return HttpResponse.json({
          items: generatedLocations.slice(0, 20),
          page: 1,
          page_size: 20,
          total_count: 22,
          next_cursor: '2',
        });
      })
    );

    function LocationsBranchHarness() {
      const [activeBranch, setActiveBranch] =
        useState<string>(DOWNTOWN_BRANCH_ID);
      return (
        <div>
          <button
            type="button"
            onClick={() => setActiveBranch(MOCK_BRANCH_IDS.ALEXANDRIA)}
          >
            Switch to Alexandria
          </button>
          <StorageLocationsTab branchId={activeBranch} />
        </div>
      );
    }

    renderWithProviders(<LocationsBranchHarness />);

    expect(await screen.findByText('BIN-01')).toBeDefined();

    await user.click(screen.getByRole('button', { name: 'Next page' }));
    await waitFor(() => {
      expect(page2Requested).toBe(true);
    });

    expect(screen.getByText('BIN-01')).toBeDefined();
    expect(
      screen.queryByRole('status', { name: 'Loading storage locations' })
    ).toBeNull();
    expect(
      screen.getByRole('button', { name: 'Next page' }).hasAttribute('disabled')
    ).toBe(true);
    expect(
      screen
        .getByRole('button', { name: 'Previous page' })
        .hasAttribute('disabled')
    ).toBe(true);

    resolvePage2();
    expect(await screen.findByText('BIN-21')).toBeDefined();
    expect(
      screen
        .getByRole('button', { name: 'Previous page' })
        .hasAttribute('disabled')
    ).toBe(false);

    await user.selectOptions(
      screen.getByLabelText('Sellable filter'),
      'SELLABLE'
    );
    await waitFor(() => {
      expect(filterRequested).toBe(true);
    });

    expect(screen.getByText('BIN-21')).toBeDefined();
    expect(
      screen.queryByRole('status', { name: 'Loading storage locations' })
    ).toBeNull();
    expect(
      screen
        .getByRole('button', { name: 'Previous page' })
        .hasAttribute('disabled')
    ).toBe(true);
    expect(
      screen.getByRole('button', { name: 'Next page' }).hasAttribute('disabled')
    ).toBe(true);

    resolveFilter();
    expect(await screen.findByText('MAIN-SELLABLE')).toBeDefined();

    await user.click(
      screen.getByRole('button', { name: 'Switch to Alexandria' })
    );
    await waitFor(() => {
      expect(alexandriaRequested).toBe(true);
    });

    expect(screen.queryByText('MAIN-SELLABLE')).toBeNull();
    expect(screen.queryByText('BIN-21')).toBeNull();

    resolveAlexandria();
    expect(await screen.findByText('ALX-SELL-01')).toBeDefined();
  });

  it('suppresses initial Skeleton on fast load (<150ms) and renders accessible Skeleton on slow load (>=150ms)', async () => {
    onTestFinished(() => {
      vi.useRealTimers();
    });

    let resolveFast!: () => void;
    const fastPromise = new Promise<void>((resolve) => {
      resolveFast = resolve;
    });
    server.use(
      http.get('*/api/v1/inventory/locations', async () => {
        await fastPromise;
        return HttpResponse.json({
          items: [INITIAL_LOCATIONS[0]],
          page: 1,
          page_size: 20,
          total_count: 1,
          next_cursor: null,
        });
      })
    );

    vi.useFakeTimers();
    const fastView = renderWithProviders(
      <StorageLocationsTab branchId={DOWNTOWN_BRANCH_ID} />
    );
    expect(screen.queryByRole('status')).toBeNull();

    act(() => {
      vi.advanceTimersByTime(100);
    });
    expect(screen.queryByRole('status')).toBeNull();

    vi.useRealTimers();
    resolveFast();
    expect(await screen.findByText('MAIN-SELLABLE')).toBeDefined();
    expect(screen.queryByRole('status')).toBeNull();
    fastView.unmount();

    let resolveSlow!: () => void;
    const slowPromise = new Promise<void>((resolve) => {
      resolveSlow = resolve;
    });
    server.use(
      http.get('*/api/v1/inventory/locations', async () => {
        await slowPromise;
        return HttpResponse.json({
          items: [INITIAL_LOCATIONS[0]],
          page: 1,
          page_size: 20,
          total_count: 1,
          next_cursor: null,
        });
      })
    );

    vi.useFakeTimers();
    renderWithProviders(<StorageLocationsTab branchId={DOWNTOWN_BRANCH_ID} />);
    expect(screen.queryByRole('status')).toBeNull();

    act(() => {
      vi.advanceTimersByTime(149);
    });
    expect(screen.queryByRole('status')).toBeNull();

    act(() => {
      vi.advanceTimersByTime(1);
    });
    const status = screen.getByRole('status', {
      name: 'Loading storage locations',
    });
    expect(status.getAttribute('aria-busy')).toBe('true');

    vi.useRealTimers();
    resolveSlow();
    expect(await screen.findByText('MAIN-SELLABLE')).toBeDefined();
    expect(
      screen.queryByRole('status', { name: 'Loading storage locations' })
    ).toBeNull();
  });
});

it('displays cost at 2–4 decimals without treating missing values as zero', () => {
  expect(formatUnitCost(78)).toBe('EGP 78.00');
  expect(formatUnitCost(1.2575)).toBe('EGP 1.2575');
  expect(formatUnitCost(0)).toBe('EGP 0.00');
  expect(formatUnitCost(null)).toBe('Unavailable');
});

describe('StockBalancesTab GS1 DataMatrix search', () => {
  it('extracts EAN-13 from pasted GS1 DataMatrix payload before querying balances', async () => {
    const user = userEvent.setup();
    setAuthUser({
      role: 'Admin',
      scopes: ['inventory:read', 'inventory:write'],
      runtimeMode: 'Cloud',
    });
    const capturedSearches: Array<string | null> = [];
    server.use(
      http.get('*/api/v1/inventory/balances', ({ request }) => {
        const url = new URL(request.url);
        capturedSearches.push(url.searchParams.get('search'));
        return HttpResponse.json({
          items: [],
          page: 1,
          page_size: 25,
          total_count: 0,
          next_cursor: null,
        });
      })
    );

    renderWithProviders(<StockBalancesTab branchId={DOWNTOWN_BRANCH_ID} />);
    const searchInput = await screen.findByLabelText('Search medicines');
    await user.click(searchInput);
    await user.paste(
      '(01)06221001000019(17)271231(10)MEDCARE-LOT-2601(21)SER1001'
    );

    await waitFor(() => {
      expect(capturedSearches).toContain('6221001000019');
    });
    expect(searchInput).toHaveProperty('value', '6221001000019');
  });

  it('filters BatchAuditTab by quality status and future expiring_before without max attribute', async () => {
    const user = userEvent.setup();
    setAuthUser({
      role: 'Pharmacist',
      scopes: ['inventory:read'],
      runtimeMode: 'Cloud',
    });
    const observedBatchQueries: Array<{
      status: string | null;
      expiringBefore: string | null;
    }> = [];
    server.use(
      http.get('*/api/v1/inventory/batches', ({ request }) => {
        const url = new URL(request.url);
        observedBatchQueries.push({
          status: url.searchParams.get('status'),
          expiringBefore: url.searchParams.get('expiring_before'),
        });
        return HttpResponse.json({
          items: [
            {
              batch_id: '11111111-aaaa-4111-8111-000000000099',
              organization_id: ORGANIZATION_ID,
              product_id: '11111111-5555-4111-8111-000000000001',
              batch_number: 'QUAR-LOT-99',
              manufactured_on: '2026-01-01',
              expires_on: '2028-06-30',
              quality_status: 'QUARANTINED',
              updated_at: '2026-12-01T10:00:00Z',
            },
          ],
          page: 1,
          page_size: 25,
          total_count: 1,
          next_cursor: null,
        });
      })
    );

    renderWithProviders(<BatchAuditTab />);
    expect(await screen.findByText('QUAR-LOT-99')).toBeDefined();

    const expiringInput = screen.getByLabelText('Expiring before');
    expect(expiringInput.getAttribute('max')).toBeNull();

    await user.selectOptions(
      screen.getByLabelText('Batch quality'),
      'QUARANTINED'
    );
    await user.type(expiringInput, '2028-12-31');

    await waitFor(() => {
      expect(
        observedBatchQueries.some(
          (q) => q.status === 'QUARANTINED' && q.expiringBefore === '2028-12-31'
        )
      ).toBe(true);
    });
  });

  it('updates StockBalancesTab search when receiving a USB barcode scanner burst', async () => {
    setAuthUser({
      role: 'Admin',
      scopes: ['inventory:read', 'inventory:write'],
      runtimeMode: 'Cloud',
    });
    renderWithProviders(<StockBalancesTab branchId={DOWNTOWN_BRANCH_ID} />);
    const searchInput = await screen.findByLabelText('Search medicines');

    vi.useFakeTimers();
    try {
      for (const ch of '6221001000019') {
        act(() => {
          window.dispatchEvent(
            new KeyboardEvent('keydown', { key: ch, bubbles: true })
          );
          vi.advanceTimersByTime(10);
        });
      }
      act(() => {
        window.dispatchEvent(
          new KeyboardEvent('keydown', { key: 'Enter', bubbles: true })
        );
      });
    } finally {
      vi.useRealTimers();
    }

    expect(searchInput).toHaveProperty('value', '6221001000019');
  });
});

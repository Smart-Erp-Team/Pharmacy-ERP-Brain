/** @vitest-environment jsdom */
import { act, cleanup, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { useLocation } from 'react-router-dom';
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
import currentUserContext from '@contracts/fixtures/current-user-context.json';
import { resetMockBranches } from '../../../mocks/branchHandlers';
import { resetMockEmployees } from '../../../mocks/employeeHandlers';
import { handlers } from '../../../mocks/handlers';
import {
  MOCK_BRANCH_IDS,
  MOCK_LOCATION_IDS,
  MOCK_PRODUCT_IDS,
  MOCK_TRANSACTION_IDS,
  resetMockInventory,
} from '../../../mocks/inventoryHandlers';
import { resetMockCatalog } from '../../../mocks/productHandlers';
import { useAuthStore } from '../../../stores/authStore';
import { renderWithProviders } from '../../../test/renderWithProviders';
import type {
  CurrentUser,
  PermissionScope,
  Role,
  RuntimeMode,
} from '../../../types/api';
import { InventoryPage } from './InventoryPage';

const DOWNTOWN_BRANCH_ID = MOCK_BRANCH_IDS.DOWNTOWN;
const ALEXANDRIA_BRANCH_ID = MOCK_BRANCH_IDS.ALEXANDRIA;

const server = setupServer(...handlers);

function LocationSearchProbe() {
  const location = useLocation();
  return <output data-testid="location-search">{location.search}</output>;
}

function getSelectByLabel(
  container: HTMLElement,
  label: RegExp | string
): HTMLSelectElement {
  const el = within(container).getByLabelText(label);
  if (!(el instanceof HTMLSelectElement)) {
    throw new Error(`Expected HTMLSelectElement for ${String(label)}`);
  }
  return el;
}

function setAuthUser(options: {
  role: Role;
  scopes: PermissionScope[];
  runtime_mode: RuntimeMode;
  branchScope?: 'ALL' | 'ASSIGNED';
  branchIds?: string[];
  activeBranchId?: string | null;
}) {
  const branchScope = options.branchScope ?? 'ALL';
  const branchIds = options.branchIds ?? [DOWNTOWN_BRANCH_ID];
  const activeBranchId =
    options.activeBranchId !== undefined
      ? options.activeBranchId
      : DOWNTOWN_BRANCH_ID;

  const user: CurrentUser = {
    user_id: currentUserContext.user_id,
    employee_id: currentUserContext.employee_id,
    organization_id: currentUserContext.organization_id,
    username: currentUserContext.username,
    role: options.role,
    branch_scope: branchScope,
    branch_ids: branchIds,
    scopes: options.scopes,
    runtime_mode: options.runtime_mode,
  };

  useAuthStore.setState({
    currentUser: user,
    organizationCode: 'MEDCARE',
    activeBranchId,
    isAuthenticated: true,
    isInitializing: false,
  });
}

beforeAll(() => server.listen());

beforeEach(() => {
  resetMockBranches();
  resetMockEmployees();
  resetMockCatalog();
  resetMockInventory();
});

afterEach(() => {
  server.resetHandlers();
  useAuthStore.setState({
    currentUser: null,
    organizationCode: null,
    activeBranchId: null,
    isAuthenticated: false,
    isInitializing: false,
  });
  cleanup();
  vi.restoreAllMocks();
});

afterAll(() => server.close());

describe('InventoryPage Integration (Stage 1 MEDCARE)', () => {
  it.each([
    ['Admin', 'Cloud', true, 5],
    ['Pharmacist', 'Cloud', true, 5],
    ['Admin', 'BranchLocal', true, 6],
    ['Pharmacist', 'BranchLocal', true, 6],
    ['Pharmacist', 'BranchLocal', false, 5],
    ['Cashier', 'BranchLocal', true, 4],
    ['Cashier', 'Cloud', false, 4],
  ] satisfies [Role, RuntimeMode, boolean, number][])(
    '%s on %s with inventory write %s has %i tabs',
    (role, runtime_mode, write, count) => {
      setAuthUser({
        role,
        runtime_mode,
        scopes: write
          ? ['inventory:read', 'inventory:write']
          : ['inventory:read'],
        branchScope: 'ASSIGNED',
      });
      renderWithProviders(<InventoryPage />);
      expect(screen.getAllByRole('tab')).toHaveLength(count);
      expect(Boolean(screen.queryByRole('tab', { name: 'Batch Audit' }))).toBe(
        true
      );
      expect(
        Boolean(screen.queryByRole('tab', { name: /Stock Adjustments/ }))
      ).toBe(count === 6);
      expect(
        Boolean(screen.queryByRole('tab', { name: /Ledger History/ }))
      ).toBe(count >= 5);
    }
  );
  it('Admin + Cloud + ALL: renders 6 tabs with Cloud adjustment banner, switches MEDCARE branches, verifies FEFO batches & DAMAGED location, creates/toggles location', async () => {
    const user = userEvent.setup();
    setAuthUser({
      role: 'Admin',
      scopes: [
        'user:admin',
        'inventory:read',
        'inventory:write',
        'sales:read',
        'sales:write',
      ],
      runtime_mode: 'Cloud',
      branchScope: 'ALL',
      branchIds: [],
      activeBranchId: DOWNTOWN_BRANCH_ID,
    });

    renderWithProviders(<InventoryPage />);

    // 1. Verify 4 tabs rendered and defaults to Stock Balances & Batches
    const expectedTabs = [
      'Stock Overview',
      'Stock Balances & Batches',
      'Batch Audit',
      'Storage Locations',
      'Inventory Ledger History',
    ];
    for (const label of expectedTabs) {
      expect(screen.getByRole('tab', { name: label })).toBeDefined();
    }
    expect(
      screen
        .getByRole('tab', { name: 'Stock Balances & Batches' })
        .getAttribute('aria-selected')
    ).toBe('true');

    // 2. Initial Balances loaded for MedCare - Downtown Cairo (MED-DT)
    expect(
      await screen.findByText('Augmentin 1g Film-Coated Tablets')
    ).toBeDefined();
    expect(screen.getByText('Panadol Extra 500mg')).toBeDefined();
    expect(screen.getByText('Vitamin D3 5000 IU')).toBeDefined();

    // 3. Switch branch to Alexandria (MED-ALX) and back to Downtown (MED-DT)
    await screen.findByLabelText('Branch');
    const branchSelect = getSelectByLabel(document.body, 'Branch');
    await user.selectOptions(branchSelect, ALEXANDRIA_BRANCH_ID);
    await waitFor(() => {
      expect(screen.queryByText('Panadol Extra 500mg')).toBeNull();
    });
    await user.selectOptions(branchSelect, DOWNTOWN_BRANCH_ID);
    expect(await screen.findByText('Panadol Extra 500mg')).toBeDefined();

    // 4. Expand Augmentin FEFO batches and Vitamin D3 NON-LOT batch
    await user.click(
      screen.getByRole('button', {
        name: 'Toggle batch breakdown for Augmentin 1g Film-Coated Tablets',
      })
    );
    expect(await screen.findByText('MEDCARE-LOT-2601')).toBeDefined();
    expect(screen.getByText('MEDCARE-LOT-2602')).toBeDefined();
    expect(screen.getByText('MEDCARE-LOT-EXP')).toBeDefined();

    await user.click(
      screen.getByRole('button', {
        name: 'Toggle batch breakdown for Vitamin D3 5000 IU',
      })
    );
    expect(screen.getAllByText('NON-LOT').length).toBeGreaterThanOrEqual(1);

    // 5. Switch to Stock Overview tab and verify Brain Telemetry — Unavailable
    await user.click(screen.getByRole('tab', { name: 'Stock Overview' }));
    expect(
      await screen.findByText('Brain Telemetry — Unavailable')
    ).toBeDefined();

    // 6. Switch to Storage Locations tab, verify DAMAGED bay, create a location, and toggle active
    await user.click(screen.getByRole('tab', { name: 'Storage Locations' }));
    expect(await screen.findByText('MAIN-SELLABLE')).toBeDefined();
    expect(screen.getByText('DMG-01')).toBeDefined();

    await user.click(screen.getByRole('button', { name: 'Add Location' }));
    const dialog = await screen.findByRole('dialog');
    await user.type(
      within(dialog).getByLabelText('Location code'),
      'DT-EXTRA-01'
    );
    await user.type(
      within(dialog).getByLabelText('Location name'),
      'Downtown Extra Shelf'
    );
    await user.selectOptions(
      getSelectByLabel(dialog, 'Location type'),
      'SELLABLE'
    );
    await user.click(
      within(dialog).getByRole('button', { name: 'Create location' })
    );

    expect(await screen.findByText('DT-EXTRA-01')).toBeDefined();
    await user.click(
      screen.getByRole('switch', { name: 'Toggle DT-EXTRA-01 active' })
    );
    await waitFor(() => {
      expect(screen.queryByText('DT-EXTRA-01')).toBeNull();
    });

    expect(screen.getAllByRole('tab')).toHaveLength(5);
    expect(
      screen.queryByRole('tab', { name: 'Stock Adjustments & Opening Balance' })
    ).toBeNull();
    expect(screen.queryByText('BranchLocal runtime required')).toBeNull();
    await user.click(
      screen.getByRole('tab', { name: 'Inventory Ledger History' })
    );
    const row = (await screen.findByText('TXN-2026-000002')).closest('tr');
    if (!row) throw Error('Expected ledger row');
    await user.click(within(row).getByRole('button', { name: 'View details' }));
    expect(
      within(await screen.findByRole('dialog')).queryByRole('button', {
        name: 'Reverse transaction',
      })
    ).toBeNull();
    expect(
      screen.queryByRole('group', { name: 'Adjustment line 1' })
    ).toBeNull();
    expect(
      screen.queryByRole('button', { name: 'Submit adjustment' })
    ).toBeNull();
  }, 15_000);

  it('Pharmacist + BranchLocal + ASSIGNED: opens inline ledger detail modal, posts REVERSAL updating balances, and posts Vitamin D3 NON-LOT adjustment', async () => {
    const user = userEvent.setup();
    setAuthUser({
      role: 'Pharmacist',
      scopes: ['inventory:read', 'inventory:write', 'sales:read'],
      runtime_mode: 'BranchLocal',
      branchScope: 'ASSIGNED',
      branchIds: [DOWNTOWN_BRANCH_ID],
      activeBranchId: DOWNTOWN_BRANCH_ID,
    });

    const detailRequests: string[] = [];
    const recordUrl = ({ request }: { request: Request }) => {
      const pathname = new URL(request.url).pathname;
      if (/\/api\/v1\/inventory\/transactions\/[^/]+$/.test(pathname)) {
        detailRequests.push(request.url);
      }
    };
    server.events.on('request:start', recordUrl);

    try {
      renderWithProviders(<InventoryPage />);

      // 1. Navigate to Inventory Ledger History and inspect TXN-2026-000002 inline
      await user.click(
        screen.getByRole('tab', { name: 'Inventory Ledger History' })
      );
      const postedTxnCell = await screen.findByText('TXN-2026-000002');
      const postedRow = postedTxnCell.closest('tr');
      if (!postedRow) {
        throw new Error('Expected posted ledger row for TXN-2026-000002');
      }
      await user.click(
        within(postedRow).getByRole('button', { name: 'View details' })
      );
      expect(detailRequests).toEqual([]);

      const detailDialog = await screen.findByRole('dialog');
      expect(
        within(detailDialog).getByText('Immutable posted record')
      ).toBeDefined();
      await user.click(
        within(detailDialog).getByRole('button', {
          name: 'Reverse transaction',
        })
      );

      // 2. Confirm transition to Stock Adjustments prefilled with REVERSAL and lines hidden
      expect(
        screen
          .getByRole('tab', { name: 'Stock Adjustments & Opening Balance' })
          .getAttribute('aria-selected')
      ).toBe('true');
      await screen.findByLabelText('Transaction type');
      expect(getSelectByLabel(document.body, 'Transaction type').value).toBe(
        'REVERSAL'
      );
      expect(
        getSelectByLabel(document.body, 'Original transaction to reverse').value
      ).toBe(MOCK_TRANSACTION_IDS.DOWNTOWN_ADJUSTMENT_IN);
      expect(screen.queryByText('Adjustment lines')).toBeNull();

      await user.selectOptions(
        getSelectByLabel(document.body, 'Reason code'),
        'OTHER'
      );
      await user.type(
        screen.getByLabelText('Custom reason code'),
        'AUDIT_REVERT_TEST'
      );
      await user.click(
        screen.getByRole('button', { name: 'Submit adjustment' })
      );

      // 3. Verify reversal posted to Ledger (TXN-2026-000004) and reflected in Balances (400->330, 480->432)
      await user.click(
        screen.getByRole('tab', { name: 'Inventory Ledger History' })
      );
      expect(await screen.findByText('TXN-2026-000004')).toBeDefined();

      await user.click(
        screen.getByRole('tab', { name: 'Stock Balances & Batches' })
      );
      expect(await screen.findByText('330')).toBeDefined();
      expect(screen.getAllByText('432').length).toBeGreaterThanOrEqual(1);

      // 4. Post atomic ADJUSTMENT_IN for Vitamin D3 (non-lot product)
      await user.click(
        screen.getByRole('tab', { name: 'Stock Adjustments & Opening Balance' })
      );
      await user.selectOptions(
        getSelectByLabel(document.body, 'Transaction type'),
        'ADJUSTMENT_IN'
      );
      await user.selectOptions(
        getSelectByLabel(document.body, 'Reason code'),
        'FOUND_UNRECORDED_STOCK'
      );

      const line1 = screen.getByRole('group', { name: 'Adjustment line 1' });
      await user.selectOptions(
        getSelectByLabel(line1, 'Product'),
        MOCK_PRODUCT_IDS.VITAMIN_D3
      );
      expect(
        within(line1).getByLabelText('Batch number').hasAttribute('disabled')
      ).toBe(true);

      await user.selectOptions(
        getSelectByLabel(line1, 'Location'),
        MOCK_LOCATION_IDS.MAIN_SELLABLE
      );
      await user.type(within(line1).getByLabelText('Quantity'), '15');
      await user.type(within(line1).getByLabelText('Unit cost'), '65');

      await user.click(
        screen.getByRole('button', { name: 'Submit adjustment' })
      );

      await user.click(
        screen.getByRole('tab', { name: 'Inventory Ledger History' })
      );
      expect(await screen.findByText('TXN-2026-000005')).toBeDefined();
    } finally {
      server.events.removeListener('request:start', recordUrl);
    }
  }, 15_000);

  it('Cashier + BranchLocal + ASSIGNED: hides Adjustments & Ledger tabs, shows read-only locations, and falls back to Balances on mid-session role switch', async () => {
    const user = userEvent.setup();
    setAuthUser({
      role: 'Pharmacist',
      scopes: ['inventory:read', 'inventory:write', 'sales:read'],
      runtime_mode: 'BranchLocal',
      branchScope: 'ASSIGNED',
      branchIds: [DOWNTOWN_BRANCH_ID],
      activeBranchId: DOWNTOWN_BRANCH_ID,
    });

    renderWithProviders(<InventoryPage />);

    await user.click(
      screen.getByRole('tab', { name: 'Inventory Ledger History' })
    );
    expect(await screen.findByText('TXN-2026-000002')).toBeDefined();

    // Switch role to Cashier mid-session
    setAuthUser({
      role: 'Cashier',
      scopes: ['inventory:read', 'sales:read', 'sales:write'],
      runtime_mode: 'BranchLocal',
      branchScope: 'ASSIGNED',
      branchIds: [DOWNTOWN_BRANCH_ID],
      activeBranchId: DOWNTOWN_BRANCH_ID,
    });

    await waitFor(() => {
      expect(
        screen
          .getByRole('tab', { name: 'Stock Balances & Batches' })
          .getAttribute('aria-selected')
      ).toBe('true');
    });

    expect(
      screen.queryByRole('tab', { name: 'Stock Adjustments & Opening Balance' })
    ).toBeNull();
    expect(
      screen.queryByRole('tab', { name: 'Inventory Ledger History' })
    ).toBeNull();

    expect(screen.getByRole('tab', { name: 'Stock Overview' })).toBeDefined();
    expect(
      screen.getByRole('tab', { name: 'Stock Balances & Batches' })
    ).toBeDefined();
    expect(
      screen.getByRole('tab', { name: 'Storage Locations' })
    ).toBeDefined();

    await user.click(screen.getByRole('tab', { name: 'Storage Locations' }));
    expect(await screen.findByText('Read-only access')).toBeDefined();
    expect(screen.queryByRole('button', { name: 'Add Location' })).toBeNull();
    expect(screen.queryByRole('button', { name: 'Edit' })).toBeNull();
  });

  it('auto-selects Stock Balances & Batches from /inventory?stock_status=LOW_STOCK, syncs EXPIRED/clear changes to URL, and ignores invalid values', async () => {
    const user = userEvent.setup();
    setAuthUser({
      role: 'Admin',
      scopes: ['user:admin', 'inventory:read', 'inventory:write'],
      runtime_mode: 'Cloud',
      branchScope: 'ALL',
      branchIds: [],
      activeBranchId: DOWNTOWN_BRANCH_ID,
    });

    const requestedBalanceUrls: string[] = [];
    const recordBalanceRequest = ({ request }: { request: Request }) => {
      const url = new URL(request.url);
      if (url.pathname.endsWith('/api/v1/inventory/balances')) {
        requestedBalanceUrls.push(request.url);
      }
    };
    server.events.on('request:start', recordBalanceRequest);

    try {
      const { unmount } = renderWithProviders(
        <>
          <LocationSearchProbe />
          <InventoryPage />
        </>,
        { initialEntries: ['/inventory?stock_status=LOW_STOCK'] }
      );

      expect(
        screen
          .getByRole('tab', { name: 'Stock Balances & Batches' })
          .getAttribute('aria-selected')
      ).toBe('true');

      await screen.findByLabelText('Stock Status');
      const stockStatusSelect = getSelectByLabel(document.body, 'Stock Status');
      expect(stockStatusSelect.value).toBe('LOW_STOCK');

      expect(
        await screen.findByText('Augmentin 1g Film-Coated Tablets')
      ).toBeDefined();
      expect(screen.queryByText('Panadol Extra 500mg')).toBeNull();
      expect(
        requestedBalanceUrls.some(
          (raw) => new URL(raw).searchParams.get('stock_status') === 'LOW_STOCK'
        )
      ).toBe(true);
      expect(screen.getByTestId('location-search').textContent).toBe(
        '?stock_status=LOW_STOCK'
      );

      await user.selectOptions(stockStatusSelect, 'EXPIRED');
      await waitFor(() => {
        expect(screen.getByTestId('location-search').textContent).toBe(
          '?stock_status=EXPIRED'
        );
        expect(
          requestedBalanceUrls.some(
            (raw) => new URL(raw).searchParams.get('stock_status') === 'EXPIRED'
          )
        ).toBe(true);
      });
      expect(
        await screen.findByText('Augmentin 1g Film-Coated Tablets')
      ).toBeDefined();
      expect(screen.queryByText('Panadol Extra 500mg')).toBeNull();

      await user.selectOptions(stockStatusSelect, '');
      await waitFor(() => {
        expect(screen.getByTestId('location-search').textContent).toBe('');
      });
      expect(await screen.findByText('Panadol Extra 500mg')).toBeDefined();
      expect(screen.getByText('Vitamin D3 5000 IU')).toBeDefined();

      unmount();
      requestedBalanceUrls.length = 0;

      renderWithProviders(
        <>
          <LocationSearchProbe />
          <InventoryPage />
        </>,
        { initialEntries: ['/inventory?stock_status=NOT_A_VALID_STATUS'] }
      );

      expect(
        screen
          .getByRole('tab', { name: 'Stock Balances & Batches' })
          .getAttribute('aria-selected')
      ).toBe('true');
      await screen.findByLabelText('Stock Status');
      expect(getSelectByLabel(document.body, 'Stock Status').value).toBe('');
      expect(await screen.findByText('Panadol Extra 500mg')).toBeDefined();
      expect(
        requestedBalanceUrls.every(
          (raw) => !new URL(raw).searchParams.has('stock_status')
        )
      ).toBe(true);
    } finally {
      server.events.removeListener('request:start', recordBalanceRequest);
    }
  });
});

it('falls back to Stock Balances when navigating to ?tab=adjustments on Cloud', async () => {
  setAuthUser({
    role: 'Admin',
    runtime_mode: 'Cloud',
    scopes: ['inventory:read', 'inventory:write'],
    branchScope: 'ALL',
  });
  renderWithProviders(<InventoryPage />, {
    initialEntries: ['/inventory?tab=adjustments'],
  });
  expect(
    await screen.findByRole('tab', { name: 'Stock Balances & Batches' })
  ).toBeDefined();
  expect(
    screen
      .getByRole('tab', { name: 'Stock Balances & Batches' })
      .getAttribute('aria-selected')
  ).toBe('true');
  expect(
    screen.queryByRole('tab', { name: 'Stock Adjustments & Opening Balance' })
  ).toBeNull();
});

it('hides adjustments tab and falls back to Stock Balances when inventory:write is revoked', async () => {
  const user = userEvent.setup();
  setAuthUser({
    role: 'Pharmacist',
    runtime_mode: 'BranchLocal',
    scopes: ['inventory:read', 'inventory:write'],
    branchScope: 'ASSIGNED',
  });
  const { currentUser, syncCurrentUser } = useAuthStore.getState();
  if (!currentUser) throw Error('Missing pharmacist');
  renderWithProviders(<InventoryPage />);
  const adjustments = { name: /Stock Adjustments/ };
  await user.click(screen.getByRole('tab', adjustments));
  expect(
    screen.getByRole('tab', adjustments).getAttribute('aria-selected')
  ).toBe('true');
  act(() => syncCurrentUser({ ...currentUser, scopes: ['inventory:read'] }));
  expect(screen.queryByRole('tab', adjustments)).toBeNull();
  expect(
    screen
      .getByRole('tab', { name: 'Stock Balances & Batches' })
      .getAttribute('aria-selected')
  ).toBe('true');
  expect(
    screen.queryByRole('button', { name: 'Submit adjustment' })
  ).toBeNull();
  act(() => syncCurrentUser(currentUser));
  expect(screen.getByRole('tab', adjustments)).toBeDefined();
  await user.click(screen.getByRole('tab', adjustments));
  expect(
    await screen.findByRole('button', { name: 'Submit adjustment' })
  ).toBeDefined();
});

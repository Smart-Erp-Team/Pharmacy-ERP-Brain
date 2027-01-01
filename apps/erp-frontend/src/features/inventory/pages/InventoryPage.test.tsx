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

async function pickMedicine(
  user: ReturnType<typeof userEvent.setup>,
  container: HTMLElement,
  query: string,
  optionLabel: RegExp | string
) {
  const input = within(container).getByRole('combobox', { name: 'Medicine' });
  await user.click(input);
  if (query) {
    await user.clear(input);
    await user.type(input, query);
  }
  const option = await within(container).findByRole('option', {
    name: optionLabel,
  });
  await user.click(option);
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

describe('InventoryPage Integration (Task 3 — 2 Daily Tabs)', () => {
  it.each([
    ['Admin', 'Cloud', true, 0],
    ['Pharmacist', 'Cloud', true, 0],
    ['Admin', 'BranchLocal', true, 2],
    ['Pharmacist', 'BranchLocal', true, 2],
    ['Pharmacist', 'BranchLocal', false, 0],
    ['Cashier', 'BranchLocal', true, 0],
    ['Cashier', 'Cloud', false, 0],
  ] satisfies [Role, RuntimeMode, boolean, number][])(
    '%s on %s with inventory write %s shows %i daily tabs',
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
      expect(screen.queryAllByRole('tab')).toHaveLength(count);
      expect(screen.queryByRole('tab', { name: 'Stock Overview' })).toBeNull();
      expect(Boolean(screen.queryByRole('tab', { name: 'Adjust Stock' }))).toBe(
        count === 2
      );
    }
  );

  it('keeps ?tab=batches, ?tab=locations, and ?tab=ledger accessible without bouncing back to Stock & Batches', async () => {
    setAuthUser({
      role: 'Admin',
      scopes: ['user:admin', 'inventory:read', 'inventory:write'],
      runtime_mode: 'Cloud',
      branchScope: 'ALL',
      branchIds: [],
      activeBranchId: DOWNTOWN_BRANCH_ID,
    });

    const batchesView = renderWithProviders(<InventoryPage />, {
      initialEntries: ['/inventory?tab=batches'],
    });
    expect(
      await screen.findByText('Batch Expiry & Recall Audit')
    ).toBeDefined();
    expect(
      screen.getByRole('button', { name: /Back to Stock & Batches/i })
    ).toBeDefined();
    batchesView.unmount();

    const locationsView = renderWithProviders(<InventoryPage />, {
      initialEntries: ['/inventory?tab=locations'],
    });
    expect(await screen.findByText('MAIN-SELLABLE')).toBeDefined();
    expect(screen.getByText('DMG-01')).toBeDefined();
    locationsView.unmount();

    const ledgerView = renderWithProviders(<InventoryPage />, {
      initialEntries: ['/inventory?tab=ledger'],
    });
    expect(await screen.findByText('TXN-2026-000002')).toBeDefined();
    ledgerView.unmount();
  });

  it('switches branches, expands earliest-expiry-first batches, and shows humanized No batch pill', async () => {
    const user = userEvent.setup();
    setAuthUser({
      role: 'Admin',
      scopes: ['user:admin', 'inventory:read', 'inventory:write'],
      runtime_mode: 'Cloud',
      branchScope: 'ALL',
      branchIds: [],
      activeBranchId: DOWNTOWN_BRANCH_ID,
    });

    renderWithProviders(<InventoryPage />);

    expect(
      await screen.findByText('Augmentin 1g Film-Coated Tablets')
    ).toBeDefined();
    expect(screen.getByText('Panadol Extra 500mg')).toBeDefined();
    expect(screen.getByText('Vitamin D3 5000 IU')).toBeDefined();

    await screen.findByLabelText('Branch');
    const branchSelect = getSelectByLabel(document.body, 'Branch');
    await user.selectOptions(branchSelect, ALEXANDRIA_BRANCH_ID);
    await waitFor(() => {
      expect(screen.queryByText('Panadol Extra 500mg')).toBeNull();
    });
    await user.selectOptions(branchSelect, DOWNTOWN_BRANCH_ID);
    expect(await screen.findByText('Panadol Extra 500mg')).toBeDefined();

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
    expect(screen.getAllByText('No batch').length).toBeGreaterThanOrEqual(1);
  });

  it('Pharmacist + BranchLocal: opens View Stock History, launches Undo Entry reversal, posts Vitamin D3 non-lot adjustment with hidden batch fields', async () => {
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

    await user.click(screen.getByRole('tab', { name: 'Adjust Stock' }));
    expect(
      screen
        .getByRole('tab', { name: 'Adjust Stock' })
        .getAttribute('aria-selected')
    ).toBe('true');
    // Note field is collapsed by default behind "+ Add note"
    expect(screen.queryByLabelText('Note (optional)')).toBeNull();
    await user.click(screen.getByRole('button', { name: 'Add note' }));
    expect(screen.getByLabelText('Note (optional)')).toBeDefined();
    await user.click(screen.getByRole('button', { name: 'Hide note' }));
    expect(screen.queryByLabelText('Note (optional)')).toBeNull();

    await user.click(
      screen.getByRole('button', { name: 'View Stock History' })
    );
    const postedTxnCell = await screen.findByText('TXN-2026-000002');
    const postedRow = postedTxnCell.closest('tr');
    if (!postedRow) {
      throw new Error('Expected posted ledger row for TXN-2026-000002');
    }
    await user.click(
      within(postedRow).getByRole('button', { name: 'TXN-2026-000002' })
    );

    const detailDialog = await screen.findByRole('dialog');
    expect(
      within(detailDialog).getByText('Completed stock entry')
    ).toBeDefined();
    await user.click(
      within(detailDialog).getByRole('button', { name: 'Undo Entry' })
    );

    expect(
      screen
        .getByRole('tab', { name: 'Adjust Stock' })
        .getAttribute('aria-selected')
    ).toBe('true');
    expect(getSelectByLabel(document.body, 'Entry to undo').value).toBe(
      MOCK_TRANSACTION_IDS.DOWNTOWN_ADJUSTMENT_IN
    );
    expect(screen.queryByText('Items')).toBeNull();

    await user.selectOptions(
      getSelectByLabel(document.body, 'Reason'),
      'OTHER'
    );
    await user.type(
      screen.getByLabelText('Custom reason'),
      'AUDIT_REVERT_TEST'
    );
    await user.click(screen.getByRole('button', { name: 'Undo stock entry' }));

    expect(await screen.findByText('Add Stock')).toBeDefined();

    // Verify ledger & balances updated
    await user.click(
      screen.getByRole('button', { name: 'View Stock History' })
    );
    expect(await screen.findByText('TXN-2026-000004')).toBeDefined();

    await user.click(screen.getByRole('tab', { name: 'Stock & Batches' }));
    expect(await screen.findByText('330')).toBeDefined();
    expect(screen.getAllByText('432').length).toBeGreaterThanOrEqual(1);

    // Post non-lot Vitamin D3 adjustment via searchable picker
    await user.click(screen.getByRole('tab', { name: 'Adjust Stock' }));
    await user.selectOptions(
      getSelectByLabel(document.body, 'Reason'),
      'FOUND_UNRECORDED_STOCK'
    );

    const line1 = screen.getByRole('group', { name: 'Adjustment line 1' });
    await pickMedicine(user, line1, 'Vitamin D3', /Vitamin D3 5000 IU/);
    expect(within(line1).queryByLabelText('Batch number')).toBeNull();
    expect(within(line1).queryByLabelText('Expiry date')).toBeNull();
    expect(
      within(line1).getByText(
        'No batch or expiry tracking needed for this medicine.'
      )
    ).toBeDefined();

    await user.type(within(line1).getByLabelText('Quantity'), '15');
    await user.type(within(line1).getByLabelText('Unit cost (EGP)'), '65');

    await user.click(screen.getByRole('button', { name: 'Save Stock Update' }));
    await user.click(
      screen.getByRole('button', { name: 'View Stock History' })
    );
    expect(await screen.findByText('TXN-2026-000005')).toBeDefined();
  }, 15_000);

  it('auto-selects Stock & Batches from /inventory?stock_status=LOW_STOCK, syncs EXPIRED/clear changes to URL, and ignores invalid values', async () => {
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

      await screen.findByLabelText('Status');
      const stockStatusSelect = getSelectByLabel(document.body, 'Status');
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
      });

      await user.selectOptions(stockStatusSelect, '');
      await waitFor(() => {
        expect(screen.getByTestId('location-search').textContent).toBe('');
      });

      unmount();
      requestedBalanceUrls.length = 0;

      renderWithProviders(
        <>
          <LocationSearchProbe />
          <InventoryPage />
        </>,
        { initialEntries: ['/inventory?stock_status=NOT_A_VALID_STATUS'] }
      );

      await screen.findByLabelText('Status');
      expect(getSelectByLabel(document.body, 'Status').value).toBe('');
      expect(
        requestedBalanceUrls.every(
          (raw) => !new URL(raw).searchParams.has('stock_status')
        )
      ).toBe(true);
    } finally {
      server.events.removeListener('request:start', recordBalanceRequest);
    }
  });

  it('falls back to Stock & Batches when navigating to ?tab=adjustments on Cloud', async () => {
    setAuthUser({
      role: 'Admin',
      runtime_mode: 'Cloud',
      scopes: ['inventory:read', 'inventory:write'],
      branchScope: 'ALL',
    });
    renderWithProviders(<InventoryPage />, {
      initialEntries: ['/inventory?tab=adjustments'],
    });
    expect(await screen.findByText('Stock & Batches')).toBeDefined();
    expect(screen.queryByRole('tab', { name: 'Adjust Stock' })).toBeNull();
  });

  it('hides Adjust Stock tab and falls back when inventory:write is revoked', async () => {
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
    await user.click(screen.getByRole('tab', { name: 'Adjust Stock' }));
    expect(
      screen
        .getByRole('tab', { name: 'Adjust Stock' })
        .getAttribute('aria-selected')
    ).toBe('true');
    // Note field is collapsed by default behind "+ Add note"
    expect(screen.queryByLabelText('Note (optional)')).toBeNull();
    await user.click(screen.getByRole('button', { name: 'Add note' }));
    expect(screen.getByLabelText('Note (optional)')).toBeDefined();
    await user.click(screen.getByRole('button', { name: 'Hide note' }));
    expect(screen.queryByLabelText('Note (optional)')).toBeNull();
    act(() => syncCurrentUser({ ...currentUser, scopes: ['inventory:read'] }));
    expect(screen.queryByRole('tab', { name: 'Adjust Stock' })).toBeNull();
    expect(
      screen.queryByRole('button', { name: 'Save Stock Update' })
    ).toBeNull();
    act(() => syncCurrentUser(currentUser));
    expect(screen.getByRole('tab', { name: 'Adjust Stock' })).toBeDefined();
  });
});

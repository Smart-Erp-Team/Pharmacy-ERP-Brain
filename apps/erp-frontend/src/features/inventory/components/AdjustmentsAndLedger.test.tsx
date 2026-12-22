/** @vitest-environment jsdom */
import { getTodayLocalIsoDate } from '../../../lib/dateUtils';
import { useState } from 'react';
import { act, cleanup, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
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
  onTestFinished,
  vi,
} from 'vitest';
import { toast } from '../../../lib/toast';
import currentUserContext from '@contracts/fixtures/current-user-context.json';
import { tokenStorage } from '../../../lib/auth/tokenStorage';
import { resetMockBranches } from '../../../mocks/branchHandlers';
import { resetMockEmployees } from '../../../mocks/employeeHandlers';
import { handlers } from '../../../mocks/handlers';
import {
  MOCK_BRANCH_IDS,
  INITIAL_TRANSACTIONS,
  MOCK_LOCATION_IDS,
  MOCK_PRODUCT_IDS,
  MOCK_PRODUCT_UOM_IDS,
  MOCK_TRANSACTION_IDS,
  resetMockInventory,
} from '../../../mocks/inventoryHandlers';
import { resetMockCatalog } from '../../../mocks/productHandlers';
import { useAuthStore } from '../../../stores/authStore';
import { renderWithProviders } from '../../../test/renderWithProviders';
import type {
  CurrentUser,
  InventoryTxn,
  PermissionScope,
  Role,
  RuntimeMode,
} from '../../../types/api';
import { LedgerHistoryTab } from './LedgerHistoryTab';
import { StockAdjustmentsTab } from './StockAdjustmentsTab';

const DOWNTOWN_BRANCH_ID = MOCK_BRANCH_IDS.DOWNTOWN;
const MOCK_BARCODE_TOKEN = 'mock-access-inv-adjustments-barcode-test';

const server = setupServer(...handlers);

function emitBarcodeBurst(target: EventTarget, payload: string): void {
  for (const ch of payload) {
    target.dispatchEvent(
      new KeyboardEvent('keydown', {
        key: ch,
        bubbles: true,
        cancelable: true,
      })
    );
  }
  target.dispatchEvent(
    new KeyboardEvent('keydown', {
      key: 'Enter',
      bubbles: true,
      cancelable: true,
    })
  );
}

interface SeedAuthOverrides {
  role?: Role;
  branch_scope?: 'ALL' | 'ASSIGNED';
  branch_ids?: string[];
  scopes?: PermissionScope[];
  runtime_mode?: RuntimeMode;
}

function buildAuthUser(overrides: SeedAuthOverrides = {}): CurrentUser {
  const role = overrides.role ?? 'Admin';
  const branch_scope = overrides.branch_scope ?? 'ALL';
  const branch_ids = overrides.branch_ids ?? [];
  const scopes: PermissionScope[] = overrides.scopes ?? [
    'user:admin',
    'inventory:read',
    'inventory:write',
    'sales:read',
    'sales:write',
  ];
  const runtime_mode = overrides.runtime_mode ?? 'BranchLocal';

  return {
    user_id: currentUserContext.user_id,
    employee_id: currentUserContext.employee_id,
    organization_id: currentUserContext.organization_id,
    username: currentUserContext.username,
    role,
    branch_scope,
    branch_ids,
    scopes,
    runtime_mode,
  };
}

function seedAuth(
  overrides: SeedAuthOverrides = {},
  activeBranchId: string | null = DOWNTOWN_BRANCH_ID
) {
  sessionStorage.setItem(
    'erp.msw.auth-session',
    JSON.stringify({
      access_token: MOCK_BARCODE_TOKEN,
      refresh_token: 'mock-refresh-inv-adjustments-barcode-test',
      username: 'admin@medcare.test',
    })
  );
  tokenStorage.setTokens(
    MOCK_BARCODE_TOKEN,
    'mock-refresh-inv-adjustments-barcode-test',
    'cloud'
  );
  tokenStorage.setTokens(
    MOCK_BARCODE_TOKEN,
    'mock-refresh-inv-adjustments-barcode-test',
    'branchLocal'
  );
  useAuthStore.setState({
    currentUser: buildAuthUser(overrides),
    organizationCode: 'MEDCARE',
    activeBranchId,
    isAuthenticated: true,
    isInitializing: false,
  });
}

function getInput(
  container: HTMLElement,
  label: RegExp | string
): HTMLInputElement {
  const el = within(container).getByLabelText(label);
  if (!(el instanceof HTMLInputElement)) {
    throw new Error(`Expected HTMLInputElement for ${String(label)}`);
  }
  return el;
}

function getSelect(
  container: HTMLElement,
  label: RegExp | string
): HTMLSelectElement {
  const el = within(container).getByLabelText(label);
  if (!(el instanceof HTMLSelectElement)) {
    throw new Error(`Expected HTMLSelectElement for ${String(label)}`);
  }
  return el;
}

function getAdjustmentsFormSection(): HTMLElement {
  const heading = screen.getByRole('heading', {
    name: 'Stock Adjustments & Opening Balance',
  });
  const section = heading.closest('section');
  if (!section) {
    throw new Error('Expected Stock Adjustments & Opening Balance card');
  }
  return section;
}

function getLedgerSection(): HTMLElement {
  const heading = screen.getByRole('heading', {
    name: 'Inventory Ledger History',
  });
  const section = heading.closest('section');
  if (!section) {
    throw new Error('Expected Inventory Ledger History card');
  }
  return section;
}

function CombinedInventoryHarness({ branchId }: { branchId: string }) {
  const [activeView, setActiveView] = useState<'adjustments' | 'ledger'>(
    'ledger'
  );
  const [reversalTxn, setReversalTxn] = useState<InventoryTxn | null>(null);

  return (
    <div>
      <div role="tablist" aria-label="Test inventory views">
        <button type="button" onClick={() => setActiveView('adjustments')}>
          Adjustments View
        </button>
        <button type="button" onClick={() => setActiveView('ledger')}>
          Ledger View
        </button>
      </div>
      {activeView === 'adjustments' ? (
        <StockAdjustmentsTab
          branchId={branchId}
          initialReversalTxn={reversalTxn}
          onClearReversal={() => setReversalTxn(null)}
        />
      ) : (
        <LedgerHistoryTab
          branchId={branchId}
          onRequestReversal={(txn) => {
            setReversalTxn(txn);
            setActiveView('adjustments');
          }}
        />
      )}
    </div>
  );
}

beforeAll(() => server.listen());

beforeEach(() => {
  resetMockBranches();
  resetMockEmployees();
  resetMockCatalog();
  resetMockInventory();
  seedAuth();
});

afterEach(() => {
  server.resetHandlers();
  tokenStorage.clearAllNodes();
  sessionStorage.removeItem('erp.msw.auth-session');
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

describe('StockAdjustmentsTab and LedgerHistoryTab (Stage 1 MEDCARE)', () => {
  it.each([
    {
      name: 'Cashier',
      auth: {
        role: 'Cashier',
        branch_scope: 'ASSIGNED',
        branch_ids: [DOWNTOWN_BRANCH_ID],
        scopes: ['inventory:read', 'sales:read', 'sales:write'],
        runtime_mode: 'BranchLocal',
      },
    },
    {
      name: 'Pharmacist outside assigned branches',
      auth: {
        role: 'Pharmacist',
        branch_scope: 'ASSIGNED',
        branch_ids: [crypto.randomUUID()],
        scopes: ['inventory:read', 'inventory:write'],
      },
    },
  ] satisfies { name: string; auth: SeedAuthOverrides }[])(
    'blocks $name on both tabs with Access restricted and zero network calls',
    async ({ auth }) => {
      seedAuth(auth);
      const requestedUrls: string[] = [];
      const recordUrl = ({ request }: { request: Request }) => {
        requestedUrls.push(request.url);
      };
      server.events.on('request:start', recordUrl);

      try {
        renderWithProviders(
          <>
            <StockAdjustmentsTab branchId={DOWNTOWN_BRANCH_ID} />
            <LedgerHistoryTab branchId={DOWNTOWN_BRANCH_ID} />
          </>
        );

        expect(screen.getAllByText('Access restricted')).toHaveLength(2);
        await waitFor(() => {
          expect(requestedUrls).toEqual([]);
        });
      } finally {
        server.events.removeListener('request:start', recordUrl);
      }
    }
  );

  it('replaces the adjustment form with BranchLocal banner & Switch to BranchLocal CTA for Admin on Cloud while Ledger resolves Omar Khaled & Mona Adel and opens inline detail modal with zero GET /transactions/:id calls', async () => {
    const user = userEvent.setup();
    const originalSwitchNode = useAuthStore.getState().switchNode;
    const switchNodeMock = vi.fn().mockResolvedValue(undefined);
    onTestFinished(() => {
      useAuthStore.setState({ switchNode: originalSwitchNode });
    });
    useAuthStore.setState({ switchNode: switchNodeMock });

    seedAuth({
      role: 'Admin',
      scopes: ['user:admin', 'inventory:read', 'inventory:write'],
      runtime_mode: 'Cloud',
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
      renderWithProviders(
        <>
          <StockAdjustmentsTab branchId={DOWNTOWN_BRANCH_ID} />
          <LedgerHistoryTab branchId={DOWNTOWN_BRANCH_ID} />
        </>
      );

      expect(
        await screen.findByText('BranchLocal runtime required')
      ).toBeDefined();
      expect(
        screen.getByText(
          'Stock adjustments & opening balances can only be posted on a BranchLocal node.'
        )
      ).toBeDefined();
      expect(
        screen.queryByRole('button', { name: 'Submit adjustment' })
      ).toBeNull();
      expect(screen.queryByText('Draft adjustments')).toBeNull();

      const adjSection = getAdjustmentsFormSection();
      expect(
        within(adjSection).queryByLabelText('Transaction type')
      ).toBeNull();
      expect(within(adjSection).queryByLabelText('Reason code')).toBeNull();

      await user.click(
        within(adjSection).getByRole('button', {
          name: 'Switch to BranchLocal',
        })
      );
      expect(switchNodeMock).toHaveBeenCalledTimes(1);
      expect(switchNodeMock).toHaveBeenCalledWith('branchLocal');

      const ledgerSection = getLedgerSection();
      expect(
        await within(ledgerSection).findByText('TXN-2026-000002')
      ).toBeDefined();
      expect(within(ledgerSection).getByText('TXN-2026-000001')).toBeDefined();
      expect(await within(ledgerSection).findByText('Mona Adel')).toBeDefined();
      expect(within(ledgerSection).getByText('Omar Khaled')).toBeDefined();

      const postedRow = within(ledgerSection)
        .getByText('TXN-2026-000002')
        .closest('tr');
      if (!postedRow) {
        throw new Error('Expected posted ledger row');
      }
      await user.click(
        within(postedRow).getByRole('button', { name: 'View details' })
      );

      const dialog = await screen.findByRole('dialog');
      expect(within(dialog).getByText('Immutable posted record')).toBeDefined();
      expect(within(dialog).getByText('MEDCARE-PAN-01')).toBeDefined();
      expect(within(dialog).getByText('+48')).toBeDefined();
      expect(within(dialog).getByText('+70')).toBeDefined();
      expect(
        within(dialog).queryByRole('button', { name: 'Reverse transaction' })
      ).toBeNull();
      expect(detailRequests).toEqual([]);
    } finally {
      server.events.removeListener('request:start', recordUrl);
    }
  });

  it('never calls GET /employees for Pharmacist on BranchLocal and falls back to Employee <uuid8>', async () => {
    const employeeRequests: string[] = [];
    server.use(
      http.get('*/api/v1/employees', ({ request }) => {
        employeeRequests.push(request.url);
        return HttpResponse.json(
          {
            error: {
              code: 'FORBIDDEN',
              message: 'Forbidden',
              details: [],
              trace_id: 'trace-forbidden-emp',
            },
          },
          { status: 403 }
        );
      })
    );

    seedAuth({
      role: 'Pharmacist',
      branch_scope: 'ASSIGNED',
      branch_ids: [DOWNTOWN_BRANCH_ID],
      scopes: ['inventory:read', 'inventory:write', 'sales:read'],
      runtime_mode: 'BranchLocal',
    });

    renderWithProviders(<LedgerHistoryTab branchId={DOWNTOWN_BRANCH_ID} />);

    expect(await screen.findByText('TXN-2026-000002')).toBeDefined();
    expect(screen.getAllByText('Employee 11111111').length).toBeGreaterThan(0);
    expect(employeeRequests).toHaveLength(0);
  });

  it('posts atomic immediate OPENING_BALANCE (with non-lot Vitamin D3 + multi-line Box UOM) and ADJUSTMENT_IN on BranchLocal', async () => {
    const user = userEvent.setup();
    renderWithProviders(
      <>
        <StockAdjustmentsTab branchId={DOWNTOWN_BRANCH_ID} />
        <LedgerHistoryTab branchId={DOWNTOWN_BRANCH_ID} />
      </>
    );

    const adjSection = getAdjustmentsFormSection();
    const ledgerSection = getLedgerSection();
    await within(adjSection).findByLabelText('Adjustment line 1');

    const removeLine1 = within(adjSection).getByRole('button', {
      name: 'Remove line 1',
    });
    expect(removeLine1.hasAttribute('disabled')).toBe(true);

    // 1. Atomic OPENING_BALANCE with Line 1 = Vitamin D3 (non-lot) in QUAR-01 and Line 2 = Augmentin Box UOM
    await user.selectOptions(
      getSelect(adjSection, 'Transaction type'),
      'OPENING_BALANCE'
    );
    await user.selectOptions(
      getSelect(adjSection, 'Reason code'),
      'INITIAL_COUNT'
    );

    const line1 = within(adjSection).getByRole('group', {
      name: 'Adjustment line 1',
    });
    await user.selectOptions(
      getSelect(line1, 'Product'),
      MOCK_PRODUCT_IDS.VITAMIN_D3
    );

    expect(getSelect(line1, 'Unit of measure').value).toBe(
      MOCK_PRODUCT_UOM_IDS.VITAMIN_D3_BOTTLE
    );
    expect(getInput(line1, 'Batch number').hasAttribute('disabled')).toBe(true);
    expect(getInput(line1, 'Expiry date').hasAttribute('disabled')).toBe(true);
    expect(
      within(line1).getByText('Non-lot product (automatic NON-LOT batch)')
    ).toBeDefined();

    await user.selectOptions(
      getSelect(line1, 'Location'),
      MOCK_LOCATION_IDS.QUAR_01
    );
    await user.type(getInput(line1, 'Quantity'), '25');
    await user.type(getInput(line1, 'Unit cost'), '64');

    // Add second line, test remove, then re-add
    await user.click(
      within(adjSection).getByRole('button', { name: 'Add line' })
    );
    expect(
      within(adjSection).getByRole('group', { name: 'Adjustment line 2' })
    ).toBeDefined();
    expect(removeLine1.hasAttribute('disabled')).toBe(false);

    await user.click(
      within(adjSection).getByRole('button', { name: 'Remove line 2' })
    );
    expect(
      within(adjSection).queryByRole('group', { name: 'Adjustment line 2' })
    ).toBeNull();

    await user.click(
      within(adjSection).getByRole('button', { name: 'Add line' })
    );
    const line2 = within(adjSection).getByRole('group', {
      name: 'Adjustment line 2',
    });
    await user.selectOptions(
      getSelect(line2, 'Product'),
      MOCK_PRODUCT_IDS.AUGMENTIN_1G
    );
    await user.selectOptions(
      getSelect(line2, 'Unit of measure'),
      MOCK_PRODUCT_UOM_IDS.AUGMENTIN_BOX
    );
    await user.selectOptions(
      getSelect(line2, 'Location'),
      MOCK_LOCATION_IDS.MAIN_SELLABLE
    );
    await user.type(getInput(line2, 'Batch number'), 'MEDCARE-LOT-2801');
    expect(getInput(line2, 'Manufactured date').max).toBe(
      getTodayLocalIsoDate()
    );
    expect(getInput(line2, 'Expiry date').max).toBe('');
    await user.type(getInput(line2, 'Manufactured date'), '2026-06-01');
    await user.type(getInput(line2, 'Expiry date'), '2028-05-31');
    await user.type(getInput(line2, 'Quantity'), '2');
    await user.type(getInput(line2, 'Unit cost'), '100.8');

    await user.click(
      within(adjSection).getByRole('button', { name: 'Submit adjustment' })
    );

    expect(
      await within(ledgerSection).findByText('TXN-2026-000004')
    ).toBeDefined();

    // 2. Atomic ADJUSTMENT_IN for Panadol Extra using Box of 24 UOM
    await user.selectOptions(
      getSelect(adjSection, 'Transaction type'),
      'ADJUSTMENT_IN'
    );
    await user.selectOptions(
      getSelect(adjSection, 'Reason code'),
      'CYCLE_COUNT_SURPLUS'
    );

    const nextLine1 = within(adjSection).getByRole('group', {
      name: 'Adjustment line 1',
    });
    await user.selectOptions(
      getSelect(nextLine1, 'Product'),
      MOCK_PRODUCT_IDS.PANADOL_EXTRA
    );
    await user.selectOptions(
      getSelect(nextLine1, 'Unit of measure'),
      MOCK_PRODUCT_UOM_IDS.PANADOL_BOX
    );
    await user.selectOptions(
      getSelect(nextLine1, 'Location'),
      MOCK_LOCATION_IDS.MAIN_SELLABLE
    );
    await user.type(getInput(nextLine1, 'Batch number'), 'MEDCARE-PAN-01');
    await user.type(getInput(nextLine1, 'Expiry date'), '2027-03-31');
    await user.type(getInput(nextLine1, 'Quantity'), '2');
    await user.type(getInput(nextLine1, 'Unit cost'), '36');

    await user.click(
      within(adjSection).getByRole('button', { name: 'Submit adjustment' })
    );

    expect(
      await within(ledgerSection).findByText('TXN-2026-000005')
    ).toBeDefined();
  }, 15_000);

  it('enforces client-side lot_tracking_required validation on ADJUSTMENT_IN before hitting the API and succeeds once batch_number and expires_on are provided', async () => {
    const user = userEvent.setup();
    const postAdjustmentCalls: string[] = [];
    const recordPost = ({ request }: { request: Request }) => {
      if (
        request.method.toUpperCase() === 'POST' &&
        new URL(request.url).pathname.endsWith('/api/v1/inventory/adjustments')
      ) {
        postAdjustmentCalls.push(request.url);
      }
    };
    server.events.on('request:start', recordPost);

    try {
      renderWithProviders(
        <>
          <StockAdjustmentsTab branchId={DOWNTOWN_BRANCH_ID} />
          <LedgerHistoryTab branchId={DOWNTOWN_BRANCH_ID} />
        </>
      );

      const adjSection = getAdjustmentsFormSection();
      const ledgerSection = getLedgerSection();
      const line1 = await within(adjSection).findByRole('group', {
        name: 'Adjustment line 1',
      });

      await user.selectOptions(getSelect(adjSection, 'Reason code'), 'OTHER');
      await user.type(
        getInput(adjSection, 'Custom reason code'),
        'LOT_REQUIRED_TEST'
      );
      await user.selectOptions(
        getSelect(line1, 'Product'),
        MOCK_PRODUCT_IDS.AUGMENTIN_1G
      );
      expect(
        within(line1).getByText(
          'Required for lot-tracked product (cannot be NON-LOT)'
        )
      ).toBeDefined();
      expect(
        within(line1).getByText('Required for lot-tracked product')
      ).toBeDefined();

      await user.selectOptions(
        getSelect(line1, 'Location'),
        MOCK_LOCATION_IDS.MAIN_SELLABLE
      );
      await user.type(getInput(line1, 'Quantity'), '10');
      await user.type(getInput(line1, 'Unit cost'), '7.2');

      // 1. Missing batch_number and expires_on fails client-side without hitting API
      await user.click(
        within(adjSection).getByRole('button', { name: 'Submit adjustment' })
      );
      expect(
        await within(line1).findByText(
          'Batch number is required for lot-tracked products'
        )
      ).toBeDefined();
      expect(
        within(line1).getByText(
          'Expiry date is required for lot-tracked products'
        )
      ).toBeDefined();
      expect(postAdjustmentCalls).toHaveLength(0);

      // 2. Reserved NON-LOT batch_number is also rejected client-side
      await user.type(getInput(line1, 'Batch number'), 'non-lot');
      await user.click(
        within(adjSection).getByRole('button', { name: 'Submit adjustment' })
      );
      expect(
        await within(line1).findByText(
          /NON-LOT is reserved and cannot be used for lot-tracked products/i
        )
      ).toBeDefined();
      expect(postAdjustmentCalls).toHaveLength(0);

      // 3. Providing valid batch_number and expires_on passes validation and posts
      const batchInput = getInput(line1, 'Batch number');
      await user.clear(batchInput);
      await user.type(batchInput, 'MEDCARE-LOT-2601');
      await user.type(getInput(line1, 'Expiry date'), '2027-07-31');

      await user.click(
        within(adjSection).getByRole('button', { name: 'Submit adjustment' })
      );

      expect(
        await within(ledgerSection).findByText('TXN-2026-000004')
      ).toBeDefined();
      expect(postAdjustmentCalls).toHaveLength(1);
    } finally {
      server.events.removeListener('request:start', recordPost);
    }
  }, 15_000);

  it('hides/clears unit_cost_entered on ADJUSTMENT_OUT and maps 409 OUT_OF_STOCK and 422 EXPIRY_POLICY_VIOLATION inline', async () => {
    const user = userEvent.setup();
    renderWithProviders(<StockAdjustmentsTab branchId={DOWNTOWN_BRANCH_ID} />);

    const line1 = await screen.findByRole('group', {
      name: 'Adjustment line 1',
    });

    // 1. Test 422 EXPIRY_POLICY_VIOLATION when placing expired MEDCARE-LOT-EXP into sellable MAIN-SELLABLE
    await user.selectOptions(getSelect(document.body, 'Reason code'), 'OTHER');
    await user.type(
      screen.getByLabelText('Custom reason code'),
      'EXPIRED_CHECK'
    );
    await user.selectOptions(
      getSelect(line1, 'Product'),
      MOCK_PRODUCT_IDS.AUGMENTIN_1G
    );
    await user.selectOptions(
      getSelect(line1, 'Location'),
      MOCK_LOCATION_IDS.MAIN_SELLABLE
    );
    await user.type(getInput(line1, 'Batch number'), 'MEDCARE-LOT-EXP');
    await user.type(getInput(line1, 'Expiry date'), '2025-06-01');
    await user.type(getInput(line1, 'Quantity'), '5');
    await user.type(getInput(line1, 'Unit cost'), '7.2');

    await user.click(screen.getByRole('button', { name: 'Submit adjustment' }));

    expect(
      await within(line1).findByText(
        /Batch "MEDCARE-LOT-EXP" is expired and cannot enter a sellable location\./i
      )
    ).toBeDefined();
    expect(getInput(line1, 'Expiry date').getAttribute('aria-invalid')).toBe(
      'true'
    );
    expect(
      screen.queryByText(/mock-trace-inventory-expiry-policy|Support ref:/i)
    ).toBeNull();

    // 2. Switch to ADJUSTMENT_OUT -> hides and clears Unit cost
    await user.selectOptions(
      screen.getByLabelText('Transaction type'),
      'ADJUSTMENT_OUT'
    );
    expect(within(line1).queryByLabelText('Unit cost')).toBeNull();

    // Switch back briefly to confirm Unit cost was cleared to empty string, then back to ADJUSTMENT_OUT
    await user.selectOptions(
      screen.getByLabelText('Transaction type'),
      'ADJUSTMENT_IN'
    );
    expect(getInput(line1, 'Unit cost').value).toBe('');
    await user.selectOptions(
      screen.getByLabelText('Transaction type'),
      'ADJUSTMENT_OUT'
    );

    const batchInput = getInput(line1, 'Batch number');
    await user.clear(batchInput);
    await user.type(batchInput, 'MEDCARE-LOT-2601');
    const expInput = getInput(line1, 'Expiry date');
    await user.clear(expInput);
    await user.type(expInput, '2027-07-31');
    const qtyInput = getInput(line1, 'Quantity');
    await user.clear(qtyInput);
    await user.type(qtyInput, '9999');

    await user.click(screen.getByRole('button', { name: 'Submit adjustment' }));

    expect(
      await within(line1).findByText(/Available on-hand quantity is 280\./i)
    ).toBeDefined();
    expect(getInput(line1, 'Quantity').getAttribute('aria-invalid')).toBe(
      'true'
    );
    expect(
      screen.queryByText(/mock-trace-inventory-out-of-stock|Support ref:/i)
    ).toBeNull();
  });

  it('keeps a read-only pharmacist out of reversal lookups and actions on both tabs', async () => {
    const user = userEvent.setup();
    seedAuth({ role: 'Pharmacist', scopes: ['inventory:read'] });
    const reversalChecks: string[] = [];
    server.use(
      http.get('*/api/v1/inventory/transactions', ({ request }) => {
        if (new URL(request.url).searchParams.get('type') === 'REVERSAL')
          reversalChecks.push(request.url);
        return undefined;
      })
    );
    renderWithProviders(
      <CombinedInventoryHarness branchId={DOWNTOWN_BRANCH_ID} />
    );
    const row = (await screen.findByText('TXN-2026-000001')).closest('tr');
    if (!row) throw new Error('Missing opening balance');
    await user.click(within(row).getByRole('button', { name: 'View details' }));
    const dialog = within(await screen.findByRole('dialog'));
    expect(
      dialog.queryByRole('button', { name: 'Reverse transaction' })
    ).toBeNull();
    await user.click(dialog.getByRole('button', { name: 'Close' }));
    await user.click(screen.getByRole('button', { name: 'Adjustments View' }));
    await screen.findByLabelText('Transaction type');
    expect(getSelect(document.body, 'Transaction type').disabled).toBe(true);
    expect(reversalChecks).toEqual([]);
  });

  it('fails closed on unavailable reversal history and lets the operator return to ordinary adjustments', async () => {
    const user = userEvent.setup();
    server.use(
      http.get('*/api/v1/inventory/transactions', ({ request }) => {
        if (new URL(request.url).searchParams.get('type') !== 'REVERSAL')
          return undefined;
        return HttpResponse.json(
          {
            error: {
              code: 'INTERNAL_SERVER_ERROR',
              message: 'History unavailable',
              details: [],
              trace_id: 'failed',
            },
          },
          { status: 503 }
        );
      })
    );
    renderWithProviders(<StockAdjustmentsTab branchId={DOWNTOWN_BRANCH_ID} />);
    await user.selectOptions(
      await screen.findByLabelText('Transaction type'),
      'REVERSAL'
    );
    await screen.findByText(/History unavailable/);
    expect(
      screen.queryByRole('button', { name: 'Submit adjustment' })
    ).toBeNull();
    await user.click(
      screen.getByRole('button', { name: 'Back to adjustments' })
    );
    expect(getSelect(document.body, 'Transaction type').value).toBe(
      'ADJUSTMENT_IN'
    );
    expect(screen.queryByText(/History unavailable/)).toBeNull();
  });

  it('loads only recent targets and filtered reversal pages on demand, then refreshes both on a 409 race', async () => {
    const user = userEvent.setup();
    const original = INITIAL_TRANSACTIONS[0];
    if (!original) throw new Error('Missing adjustment fixture');
    const calls: string[] = [];
    let conflict = false;
    server.use(
      http.get('*/api/v1/inventory/transactions', ({ request }) => {
        const params = new URL(request.url).searchParams;
        const type = params.get('type');
        calls.push(type ?? 'recent');
        if (type && type !== 'REVERSAL') {
          const matched = type === original.transaction_type ? [original] : [];
          return HttpResponse.json({
            items: matched,
            page: 1,
            page_size: 100,
            total_count: matched.length,
            next_cursor: null,
          });
        }
        if (!type) return undefined;
        const items = conflict
          ? [
              {
                ...original,
                transaction_type: 'REVERSAL',
                inventory_txn_id: crypto.randomUUID(),
                reverses_inventory_txn_id: original.inventory_txn_id,
              },
            ]
          : [];
        return HttpResponse.json({
          items,
          page: 1,
          page_size: 200,
          total_count: items.length,
          next_cursor: null,
        });
      }),
      http.post('*/api/v1/inventory/adjustments', () => {
        conflict = true;
        return HttpResponse.json(
          {
            error: {
              code: 'INVALID_STATE_TRANSITION',
              message: 'Another user already reversed this entry.',
              details: [],
              trace_id: 'race',
            },
          },
          { status: 409 }
        );
      })
    );
    renderWithProviders(<StockAdjustmentsTab branchId={DOWNTOWN_BRANCH_ID} />);
    const type = await screen.findByLabelText('Transaction type');
    expect(getSelect(document.body, 'Transaction type').value).toBe(
      'ADJUSTMENT_IN'
    );
    await user.selectOptions(type, 'ADJUSTMENT_OUT');
    expect(calls).toEqual([]);
    await user.selectOptions(type, 'REVERSAL');
    const label = 'Original transaction to reverse';
    await user.selectOptions(
      await screen.findByLabelText(label),
      original.inventory_txn_id
    );
    expect(calls.sort()).toEqual([
      'ADJUSTMENT_IN',
      'ADJUSTMENT_OUT',
      'OPENING_BALANCE',
      'REVERSAL',
    ]);
    await user.click(screen.getByRole('button', { name: 'Submit adjustment' }));
    await screen.findByText('Adjustment submission failed');
    expect(
      within(getAdjustmentsFormSection()).getByText(
        /Another user already reversed/
      )
    ).toBeDefined();
    expect(calls.sort()).toEqual([
      'ADJUSTMENT_IN',
      'ADJUSTMENT_IN',
      'ADJUSTMENT_OUT',
      'ADJUSTMENT_OUT',
      'OPENING_BALANCE',
      'OPENING_BALANCE',
      'REVERSAL',
      'REVERSAL',
    ]);
    const select = getSelect(document.body, label);
    expect(select.value).toBe('');
    expect(Array.from(select.options, (o) => o.value)).not.toContain(
      original.inventory_txn_id
    );
  });

  it('restricts both entry points to posted manual movements, including off-page reversal references', async () => {
    const user = userEvent.setup();
    const seed = INITIAL_TRANSACTIONS[0];
    function entry(
      transaction_type: InventoryTxn['transaction_type'],
      status: InventoryTxn['status'] = 'POSTED'
    ): InventoryTxn {
      if (!seed) throw new Error('Missing adjustment fixture');
      return {
        ...seed,
        transaction_type,
        status,
        inventory_txn_id: crypto.randomUUID(),
        transaction_no: transaction_type + '-' + status,
      };
    }
    const allowed = [
      entry('OPENING_BALANCE'),
      entry('ADJUSTMENT_IN'),
      entry('ADJUSTMENT_OUT'),
    ];
    const reversed = {
      ...entry('ADJUSTMENT_OUT'),
      transaction_no: 'Earlier adjustment',
    };
    const blocked = [
      entry('SALE_ISSUE'),
      entry('SALES_RETURN_IN'),
      entry('SCRAP_OUT'),
      entry('PURCHASE_RECEIPT'),
      entry('VENDOR_RETURN_OUT'),
      entry('REVERSAL'),
      entry('OPENING_BALANCE', 'DRAFT'),
      entry('ADJUSTMENT_IN', 'CANCELLED'),
      reversed,
    ];
    const rows = [...allowed, ...blocked];
    const history = [
      ...rows,
      ...Array.from({ length: 45 }, (_, index) => ({
        ...entry('SALE_ISSUE'),
        transaction_no: 'Sale ' + index,
      })),
      ...Array.from({ length: 200 }, (_, index) => ({
        ...entry('REVERSAL'),
        transaction_no: 'Other reversal ' + index,
        reverses_inventory_txn_id: crypto.randomUUID(),
      })),
      {
        ...entry('REVERSAL'),
        reverses_inventory_txn_id: reversed.inventory_txn_id,
      },
    ];
    const sizes: number[] = [];
    const reversalPages: number[] = [];
    server.use(
      http.get('*/api/v1/inventory/transactions', ({ request }) => {
        const params = new URL(request.url).searchParams;
        const page_size = Number(params.get('page_size')),
          page = Number(params.get('page'));
        const type = params.get('type');
        const source = history.filter(
          (txn) => !type || txn.transaction_type === type
        );
        sizes.push(page_size);
        if (type === 'REVERSAL') reversalPages.push(page);
        return HttpResponse.json({
          items: source.slice((page - 1) * page_size, page * page_size),
          page,
          page_size,
          total_count: source.length,
          next_cursor: null,
        });
      })
    );
    renderWithProviders(
      <CombinedInventoryHarness branchId={DOWNTOWN_BRANCH_ID} />
    );
    await screen.findByText(reversed.transaction_no);
    for (const txn of rows) {
      const row = screen.getByText(txn.transaction_no).closest('tr');
      if (!row) throw new Error('Missing ' + txn.transaction_no);
      await user.click(
        within(row).getByRole('button', { name: 'View details' })
      );
      const dialog = within(await screen.findByRole('dialog'));
      const action = { name: 'Reverse transaction' };
      if (allowed.includes(txn))
        expect(await dialog.findByRole('button', action)).toBeDefined();
      else {
        if (txn === reversed) await dialog.findByText(/already been reversed/);
        expect(dialog.queryByRole('button', action)).toBeNull();
        if (txn.transaction_type === 'SALE_ISSUE')
          expect(dialog.getByText(/Sales Returns/)).toBeDefined();
      }
      await user.click(dialog.getByRole('button', { name: 'Close' }));
    }
    await user.click(screen.getByRole('button', { name: 'Adjustments View' }));
    await user.selectOptions(
      await screen.findByLabelText('Transaction type'),
      'REVERSAL'
    );
    await screen.findByLabelText('Original transaction to reverse');
    const select = getSelect(document.body, 'Original transaction to reverse');
    expect(reversalPages).toContain(2);
    expect(document.activeElement).toBe(select);
    expect(Array.from(select.options, (o) => o.value)).toEqual([
      '',
      ...allowed.map((txn) => txn.inventory_txn_id),
    ]);
    expect(sizes).toContain(100);
  }, 15000);

  it('filters ledger history, paginates server pages, handles error/retry, and executes inline Detail -> Reverse transaction -> REVERSAL post flow', async () => {
    const user = userEvent.setup();
    let failFirstLedgerLoad = true;
    const ledgerEnds: string[] = [];
    server.use(
      http.get('*/api/v1/inventory/transactions', ({ request }) => {
        const end = new URL(request.url).searchParams.get('to_date');
        if (end) ledgerEnds.push(end);
        if (failFirstLedgerLoad) {
          failFirstLedgerLoad = false;
          return HttpResponse.json(
            {
              error: {
                code: 'INTERNAL_SERVER_ERROR',
                message: 'Ledger temporarily unavailable',
                details: [],
                trace_id: 'trace-ledger-500',
              },
            },
            { status: 500 }
          );
        }
        return undefined;
      })
    );

    renderWithProviders(
      <CombinedInventoryHarness branchId={DOWNTOWN_BRANCH_ID} />
    );

    expect(
      await screen.findByText(/Ledger temporarily unavailable/i)
    ).toBeDefined();
    expect(
      screen.getByText('trace-ledger-500').parentElement?.textContent
    ).toBe('Support ref: trace-ledger-500');
    await user.click(screen.getByRole('button', { name: 'Retry' }));

    expect(await screen.findByText('TXN-2026-000002')).toBeDefined();
    expect(screen.getByText('TXN-2026-000001')).toBeDefined();
    expect(screen.getByText('Showing 1–2 of 2')).toBeDefined();

    // Filter by OPENING_BALANCE -> hides TXN-2026-000002
    await user.selectOptions(
      getSelect(document.body, 'Transaction type'),
      'OPENING_BALANCE'
    );
    await waitFor(() => {
      expect(screen.queryByText('TXN-2026-000002')).toBeNull();
    });
    expect(screen.getByText('TXN-2026-000001')).toBeDefined();

    const to = screen.getByLabelText('To date');
    await user.type(to, '2026-11-24');
    await waitFor(() =>
      expect(ledgerEnds).toContain('2026-11-24T23:59:59.999999Z')
    );
    expect(screen.getByLabelText('From date')).toHaveProperty(
      'max',
      '2026-11-24'
    );
    await user.clear(to);
    // Filter by date window with no matches -> empty state + Clear filters recovery
    expect(screen.getByLabelText('From date')).toHaveProperty(
      'max',
      getTodayLocalIsoDate()
    );
    await user.type(screen.getByLabelText('From date'), '2026-11-24');
    expect(screen.getByLabelText('To date')).toHaveProperty(
      'min',
      '2026-11-24'
    );
    expect(
      await screen.findByText('No matching ledger transactions')
    ).toBeDefined();
    await user.click(
      screen.getAllByRole('button', { name: 'Clear filters' })[0]
    );
    expect(await screen.findByText('TXN-2026-000002')).toBeDefined();

    // Open inline detail modal for TXN-2026-000002 and click Reverse transaction
    const postedRow = screen.getByText('TXN-2026-000002').closest('tr');
    if (!postedRow) {
      throw new Error('Expected posted row');
    }
    await user.click(
      within(postedRow).getByRole('button', { name: 'View details' })
    );

    const dialog = await screen.findByRole('dialog');
    expect(within(dialog).getByText('+48')).toBeDefined();
    expect(within(dialog).getByText('+70')).toBeDefined();

    await user.click(
      await within(dialog).findByRole('button', { name: 'Reverse transaction' })
    );

    // Switched to StockAdjustmentsTab with REVERSAL selected and lines hidden
    await screen.findByLabelText('Transaction type');
    expect(getSelect(document.body, 'Transaction type').value).toBe('REVERSAL');
    expect(
      getSelect(document.body, 'Original transaction to reverse').value
    ).toBe(MOCK_TRANSACTION_IDS.DOWNTOWN_ADJUSTMENT_IN);
    expect(screen.queryByText('Adjustment lines')).toBeNull();

    await user.selectOptions(
      getSelect(document.body, 'Reason code'),
      'AUDIT_CORRECTION'
    );
    await user.click(screen.getByRole('button', { name: 'Submit adjustment' }));

    // Switch back to Ledger View and inspect the posted REVERSAL transaction
    await user.click(screen.getByRole('button', { name: 'Ledger View' }));
    expect(await screen.findByText('TXN-2026-000004')).toBeDefined();

    const reversalRow = screen.getByText('TXN-2026-000004').closest('tr');
    if (!reversalRow) {
      throw new Error('Expected reversal row');
    }
    await user.click(
      within(reversalRow).getByRole('button', { name: 'View details' })
    );
    const reversalDialog = await screen.findByRole('dialog');
    expect(within(reversalDialog).getByText('-48')).toBeDefined();
    expect(within(reversalDialog).getByText('-70')).toBeDefined();
    // Cannot reverse a REVERSAL transaction
    expect(
      within(reversalDialog).queryByRole('button', {
        name: 'Reverse transaction',
      })
    ).toBeNull();
  }, 15_000);

  it('suppresses initial Skeleton on fast load (<150ms), renders accessible Skeleton on slow load (>=150ms), and clears prior branch rows immediately on branch switch', async () => {
    onTestFinished(() => {
      vi.useRealTimers();
    });

    let resolveFast!: () => void;
    const fastPromise = new Promise<void>((resolve) => {
      resolveFast = resolve;
    });
    server.use(
      http.get('*/api/v1/inventory/transactions', async () => {
        await fastPromise;
        return undefined;
      })
    );

    vi.useFakeTimers();
    const fastView = renderWithProviders(
      <LedgerHistoryTab branchId={DOWNTOWN_BRANCH_ID} />
    );
    expect(screen.queryByRole('status')).toBeNull();

    act(() => {
      vi.advanceTimersByTime(100);
    });
    expect(screen.queryByRole('status')).toBeNull();

    vi.useRealTimers();
    resolveFast();
    expect(await screen.findByText('TXN-2026-000002')).toBeDefined();
    expect(screen.queryByRole('status')).toBeNull();
    fastView.unmount();

    server.resetHandlers();
    let resolveSlow!: () => void;
    const slowPromise = new Promise<void>((resolve) => {
      resolveSlow = resolve;
    });
    server.use(
      http.get('*/api/v1/inventory/transactions', async () => {
        await slowPromise;
        return undefined;
      })
    );

    vi.useFakeTimers();
    const slowView = renderWithProviders(
      <LedgerHistoryTab branchId={DOWNTOWN_BRANCH_ID} />
    );
    expect(screen.queryByRole('status')).toBeNull();

    act(() => {
      vi.advanceTimersByTime(149);
    });
    expect(screen.queryByRole('status')).toBeNull();

    act(() => {
      vi.advanceTimersByTime(1);
    });
    const status = screen.getByRole('status', {
      name: 'Loading ledger history',
    });
    expect(status.getAttribute('aria-busy')).toBe('true');

    vi.useRealTimers();
    resolveSlow();
    expect(await screen.findByText('TXN-2026-000002')).toBeDefined();
    expect(
      screen.queryByRole('status', { name: 'Loading ledger history' })
    ).toBeNull();
    slowView.unmount();

    server.resetHandlers();
    const user = userEvent.setup();
    let resolveAlexandria!: () => void;
    let alexandriaRequested = false;
    const alexandriaPromise = new Promise<void>((resolve) => {
      resolveAlexandria = resolve;
    });
    server.use(
      http.get('*/api/v1/inventory/transactions', async ({ request }) => {
        const branchId = new URL(request.url).searchParams.get('branch_id');
        if (branchId === MOCK_BRANCH_IDS.ALEXANDRIA) {
          alexandriaRequested = true;
          await alexandriaPromise;
        }
        return undefined;
      })
    );

    function LedgerBranchHarness() {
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
          <LedgerHistoryTab branchId={activeBranch} />
        </div>
      );
    }

    renderWithProviders(<LedgerBranchHarness />);
    expect(await screen.findByText('TXN-2026-000002')).toBeDefined();

    await user.click(
      screen.getByRole('button', { name: 'Switch to Alexandria' })
    );
    await waitFor(() => {
      expect(alexandriaRequested).toBe(true);
    });

    expect(screen.queryByText('TXN-2026-000002')).toBeNull();
    resolveAlexandria();
    expect(await screen.findByText('TXN-2026-000003')).toBeDefined();
  });

  it('auto-fills line 1 from a global GS1 DataMatrix burst (matched batch), appends line 2 on a second scan (new batch), and supports manual barcode submit for non-lot products', async () => {
    const user = userEvent.setup();
    renderWithProviders(<StockAdjustmentsTab branchId={DOWNTOWN_BRANCH_ID} />);

    const adjSection = getAdjustmentsFormSection();
    const line1 = await within(adjSection).findByRole('group', {
      name: 'Adjustment line 1',
    });
    expect(within(adjSection).getByText('GS1 Scanner Ready')).toBeDefined();

    // 1. Global GS1 DataMatrix burst for Augmentin 1g matching existing batch MEDCARE-LOT-2601
    act(() => {
      emitBarcodeBurst(
        window,
        ']d201062210010000191727120010MEDCARE-LOT-2601\u001D21SN-9901'
      );
    });

    expect(
      await within(adjSection).findByText(
        'Matched existing batch MEDCARE-LOT-2601 (AVAILABLE, expires 2027-07-31) for Augmentin 1g Film-Coated Tablets.'
      )
    ).toBeDefined();
    expect(getSelect(line1, 'Product').value).toBe(
      MOCK_PRODUCT_IDS.AUGMENTIN_1G
    );
    expect(getSelect(line1, 'Unit of measure').value).toBe(
      MOCK_PRODUCT_UOM_IDS.AUGMENTIN_BOX
    );
    expect(getInput(line1, 'Batch number').value).toBe('MEDCARE-LOT-2601');
    expect(getInput(line1, 'Expiry date').value).toBe('2027-12-31');

    // 2. Second GS1 DataMatrix burst when line 1 already has a product -> appends line 2 automatically with "New batch" hint
    act(() => {
      emitBarcodeBurst(
        window,
        ']d201062210010000261727120010PAN-NEW-2712\u001D21SN-9902'
      );
    });

    expect(
      await within(adjSection).findByText(
        'New batch PAN-NEW-2712 (expires 2027-12-31) for Panadol Extra 500mg — will be created when posted.'
      )
    ).toBeDefined();
    const line2 = await within(adjSection).findByRole('group', {
      name: 'Adjustment line 2',
    });
    expect(getSelect(line2, 'Product').value).toBe(
      MOCK_PRODUCT_IDS.PANADOL_EXTRA
    );
    expect(getSelect(line2, 'Unit of measure').value).toBe(
      MOCK_PRODUCT_UOM_IDS.PANADOL_BOX
    );
    expect(getInput(line2, 'Batch number').value).toBe('PAN-NEW-2712');
    expect(getInput(line2, 'Expiry date').value).toBe('2027-12-31');

    // 3. Manual barcode input + Scan / Resolve for non-lot Vitamin D3 clears batch/expiry and appends line 3
    const barcodeInput = getInput(adjSection, 'Barcode / GS1 DataMatrix');
    expect(barcodeInput.getAttribute('data-barcode-input')).toBe('true');
    await user.type(barcodeInput, 'ABC');
    await user.click(
      within(adjSection).getByRole('button', { name: 'Clear barcode' })
    );
    expect(document.activeElement).toBe(barcodeInput);
    expect(barcodeInput.value).toBe('');
    await user.type(barcodeInput, '6221001000033');
    await user.click(
      within(adjSection).getByRole('button', { name: 'Scan / Resolve' })
    );

    expect(
      await within(adjSection).findByText(
        'Selected Vitamin D3 5000 IU (BOTTLE) from scanned barcode.'
      )
    ).toBeDefined();
    const line3 = await within(adjSection).findByRole('group', {
      name: 'Adjustment line 3',
    });
    expect(getSelect(line3, 'Product').value).toBe(MOCK_PRODUCT_IDS.VITAMIN_D3);
    expect(getSelect(line3, 'Unit of measure').value).toBe(
      MOCK_PRODUCT_UOM_IDS.VITAMIN_D3_BOTTLE
    );
    expect(getInput(line3, 'Batch number').value).toBe('');
    expect(getInput(line3, 'Expiry date').value).toBe('');
    expect(barcodeInput.value).toBe('');

    // Dismiss feedback status banner
    await user.click(
      within(adjSection).getByRole('button', { name: 'Dismiss scan status' })
    );
    expect(
      within(adjSection).queryByText(
        'Selected Vitamin D3 5000 IU (BOTTLE) from scanned barcode.'
      )
    ).toBeNull();
  });

  it('shows only inline GS1 feedback on unmatched barcode without mutating existing lines', async () => {
    const warnSpy = vi
      .spyOn(toast, 'warning')
      .mockImplementation(() => 'toast-1');
    renderWithProviders(<StockAdjustmentsTab branchId={DOWNTOWN_BRANCH_ID} />);

    const adjSection = getAdjustmentsFormSection();
    const line1 = await within(adjSection).findByRole('group', {
      name: 'Adjustment line 1',
    });

    // Populate line 1 first
    act(() => {
      emitBarcodeBurst(
        window,
        ']d201062210010000191727120010MEDCARE-LOT-2601\u001D21SN-KEEP'
      );
    });
    expect(
      await within(adjSection).findByText(/Matched existing batch/i)
    ).toBeDefined();

    // Scan unknown GS1 DataMatrix -> warning toast + inline warning with parsed batch/expiry, zero line mutations
    act(() => {
      emitBarcodeBurst(
        window,
        ']d201062299999999991727120010GHOST-LOT-99\u001D21SN-UNKNOWN'
      );
    });

    expect(
      await within(adjSection).findByText(
        'No catalog product matched the scanned barcode (parsed GS1 EAN-13 6229999999999, batch GHOST-LOT-99, expires 2027-12-31). Add this product under Products (on Cloud) first.'
      )
    ).toBeDefined();
    expect(warnSpy).not.toHaveBeenCalled();
    expect(
      within(adjSection).queryByRole('group', { name: 'Adjustment line 2' })
    ).toBeNull();
    expect(getSelect(line1, 'Product').value).toBe(
      MOCK_PRODUCT_IDS.AUGMENTIN_1G
    );
    expect(getInput(line1, 'Batch number').value).toBe('MEDCARE-LOT-2601');
  });

  it('never fires barcode resolution on Cloud runtime or in REVERSAL mode', async () => {
    const user = userEvent.setup();
    const barcodeRequests: string[] = [];
    const recordBarcodeRequest = ({ request }: { request: Request }) => {
      if (
        new URL(request.url).pathname.endsWith(
          '/api/v1/products/resolve-barcode'
        )
      ) {
        barcodeRequests.push(request.url);
      }
    };
    server.events.on('request:start', recordBarcodeRequest);

    try {
      // 1. Cloud runtime -> scanner disabled & scan bar hidden
      seedAuth({
        role: 'Admin',
        scopes: ['user:admin', 'inventory:read', 'inventory:write'],
        runtime_mode: 'Cloud',
      });
      const cloudView = renderWithProviders(
        <StockAdjustmentsTab branchId={DOWNTOWN_BRANCH_ID} />
      );
      expect(
        await screen.findByText('BranchLocal runtime required')
      ).toBeDefined();
      expect(screen.queryByText('GS1 Scanner Ready')).toBeNull();

      act(() => {
        emitBarcodeBurst(
          window,
          ']d201062210010000191727120010MEDCARE-LOT-2601\u001D21SN-CLOUD'
        );
      });
      await waitFor(() => {
        expect(barcodeRequests).toHaveLength(0);
      });
      cloudView.unmount();

      // 2. BranchLocal in REVERSAL mode -> scanner disabled & scan bar hidden
      seedAuth({
        role: 'Admin',
        scopes: ['user:admin', 'inventory:read', 'inventory:write'],
        runtime_mode: 'BranchLocal',
      });
      renderWithProviders(
        <StockAdjustmentsTab branchId={DOWNTOWN_BRANCH_ID} />
      );

      const adjSection = getAdjustmentsFormSection();
      await within(adjSection).findByText('GS1 Scanner Ready');

      await user.selectOptions(
        getSelect(adjSection, 'Transaction type'),
        'REVERSAL'
      );
      expect(within(adjSection).queryByText('GS1 Scanner Ready')).toBeNull();

      act(() => {
        emitBarcodeBurst(
          window,
          ']d201062210010000191727120010MEDCARE-LOT-2601\u001D21SN-REV'
        );
      });
      await waitFor(() => {
        expect(barcodeRequests).toHaveLength(0);
      });
    } finally {
      server.events.removeListener('request:start', recordBarcodeRequest);
    }
  });

  it('filters Reason code presets by Transaction type, resets invalid selection on switch, and submits custom OTHER text (never literal OTHER)', async () => {
    const user = userEvent.setup();
    const submittedBodies: unknown[] = [];
    server.use(
      http.post('*/api/v1/inventory/adjustments', async ({ request }) => {
        submittedBodies.push(await request.json());
        return undefined;
      })
    );

    renderWithProviders(<StockAdjustmentsTab branchId={DOWNTOWN_BRANCH_ID} />);
    const adjSection = getAdjustmentsFormSection();
    await within(adjSection).findByRole('group', {
      name: 'Adjustment line 1',
    });

    const typeSelect = getSelect(adjSection, 'Transaction type');
    const reasonSelect = getSelect(adjSection, 'Reason code');

    await user.selectOptions(reasonSelect, 'CYCLE_COUNT_SURPLUS');
    expect(reasonSelect.value).toBe('CYCLE_COUNT_SURPLUS');

    // Switching to ADJUSTMENT_OUT resets invalid ADJUSTMENT_IN preset
    await user.selectOptions(typeSelect, 'ADJUSTMENT_OUT');
    expect(reasonSelect.value).toBe('');
    expect(
      Array.from(reasonSelect.options, (option) => option.value)
    ).toContain('DAMAGED_IN_STORE');
    expect(
      Array.from(reasonSelect.options, (option) => option.value)
    ).not.toContain('CYCLE_COUNT_SURPLUS');

    // Select OTHER -> reveals Custom reason code input, submits trimmed text
    await user.selectOptions(reasonSelect, 'OTHER');
    const customInput = getInput(adjSection, 'Custom reason code');
    await user.type(customInput, '  PHARMACY_AUDIT_01  ');

    await user.selectOptions(typeSelect, 'ADJUSTMENT_IN');
    const line1 = within(adjSection).getByRole('group', {
      name: 'Adjustment line 1',
    });
    await user.selectOptions(
      getSelect(line1, 'Product'),
      MOCK_PRODUCT_IDS.VITAMIN_D3
    );
    await user.selectOptions(
      getSelect(line1, 'Location'),
      MOCK_LOCATION_IDS.MAIN_SELLABLE
    );
    await user.type(getInput(line1, 'Quantity'), '3');
    await user.type(getInput(line1, 'Unit cost'), '65');
    await user.click(
      within(adjSection).getByRole('button', { name: 'Submit adjustment' })
    );

    await waitFor(() => {
      expect(submittedBodies).toHaveLength(1);
    });
    expect(submittedBodies[0]).toMatchObject({
      reason_code: 'PHARMACY_AUDIT_01',
    });
  });

  it('auto-fills MAIN-SELLABLE on OPENING_BALANCE scan, linear matched_batch dates, and summary location/cost on ADJUSTMENT_IN', async () => {
    const user = userEvent.setup();
    renderWithProviders(<StockAdjustmentsTab branchId={DOWNTOWN_BRANCH_ID} />);

    const adjSection = getAdjustmentsFormSection();
    const line1 = await within(adjSection).findByRole('group', {
      name: 'Adjustment line 1',
    });

    // 1. OPENING_BALANCE scan auto-selects MAIN-SELLABLE + manufactured_on from matched_batch
    await user.selectOptions(
      getSelect(adjSection, 'Transaction type'),
      'OPENING_BALANCE'
    );
    act(() => {
      emitBarcodeBurst(
        window,
        ']d201062210010000191727120010MEDCARE-LOT-2601\u001D21SN-OPEN'
      );
    });

    await waitFor(() => {
      expect(getSelect(line1, 'Location').value).toBe(
        MOCK_LOCATION_IDS.MAIN_SELLABLE
      );
    });
    expect(getInput(line1, 'Manufactured date').value).toBe('2026-01-10');
    expect(getInput(line1, 'Batch number').value).toBe('MEDCARE-LOT-2601');

    // 2. ADJUSTMENT_IN linear EAN-13 scan auto-fills unit cost scaled by BOX conversion
    await user.click(
      within(adjSection).getByRole('button', { name: 'Reset form' })
    );
    await user.selectOptions(
      getSelect(adjSection, 'Transaction type'),
      'ADJUSTMENT_IN'
    );
    const barcodeInput = getInput(adjSection, 'Barcode / GS1 DataMatrix');
    await user.type(barcodeInput, '6221001000026');
    await user.click(
      within(adjSection).getByRole('button', { name: 'Scan / Resolve' })
    );

    const refreshedLine1 = await within(adjSection).findByRole('group', {
      name: 'Adjustment line 1',
    });
    await waitFor(() => {
      expect(getSelect(refreshedLine1, 'Product').value).toBe(
        MOCK_PRODUCT_IDS.PANADOL_EXTRA
      );
      expect(getInput(refreshedLine1, 'Unit cost').value).toBe('36');
    });
  });

  it('auto-selects single stocked lot on ADJUSTMENT_OUT, warns when exceeding on-hand balance, and lets ADJUSTMENT_IN pick existing lot or new batch', async () => {
    const user = userEvent.setup();
    renderWithProviders(<StockAdjustmentsTab branchId={DOWNTOWN_BRANCH_ID} />);

    const adjSection = getAdjustmentsFormSection();
    const line1 = await within(adjSection).findByRole('group', {
      name: 'Adjustment line 1',
    });

    // 1. ADJUSTMENT_OUT with Panadol (1 stocked lot: 480 TAB) auto-selects it
    await user.selectOptions(
      getSelect(adjSection, 'Transaction type'),
      'ADJUSTMENT_OUT'
    );
    await user.selectOptions(
      getSelect(line1, 'Product'),
      MOCK_PRODUCT_IDS.PANADOL_EXTRA
    );

    await within(line1).findByLabelText('Existing batch / lot');
    await waitFor(() => {
      expect(getSelect(line1, 'Existing batch / lot').value).toBe(
        `${MOCK_LOCATION_IDS.MAIN_SELLABLE}::11111111-aaaa-4111-8111-000000000004`
      );
    });
    expect(getInput(line1, 'Batch number').value).toBe('MEDCARE-PAN-01');
    expect(getInput(line1, 'Manufactured date').value).toBe('2026-03-01');
    expect(getInput(line1, 'Expiry date').value).toBe('2027-03-31');
    expect(within(line1).queryByLabelText('Unit cost')).toBeNull();

    // Enter qty in BOX (24 TAB/box): 25 boxes = 600 TAB > 480 TAB on-hand -> inline warning
    await user.type(getInput(line1, 'Quantity'), '25');
    expect(
      await within(line1).findByText('Quantity exceeds lot on-hand balance')
    ).toBeDefined();

    // 2. Switch to ADJUSTMENT_IN -> includes "New batch (enter manually)" & pre-fills unit cost on lot select
    await user.selectOptions(
      getSelect(adjSection, 'Transaction type'),
      'ADJUSTMENT_IN'
    );
    await user.selectOptions(
      getSelect(line1, 'Product'),
      MOCK_PRODUCT_IDS.AUGMENTIN_1G
    );

    await within(line1).findByLabelText('Existing batch / lot');
    const inLotSelect = getSelect(line1, 'Existing batch / lot');
    await waitFor(() => {
      expect(inLotSelect.options.length).toBeGreaterThan(1);
    });
    expect(inLotSelect.options[0]?.textContent).toBe(
      'New batch (enter manually)'
    );

    await user.selectOptions(
      inLotSelect,
      `${MOCK_LOCATION_IDS.MAIN_SELLABLE}::7a8b9c0d-1e2f-5a3b-8c4d-5e6f7a8b9c0d`
    );
    expect(getInput(line1, 'Batch number').value).toBe('MEDCARE-LOT-2601');
    expect(getInput(line1, 'Manufactured date').value).toBe('2026-01-10');
    expect(getInput(line1, 'Expiry date').value).toBe('2027-07-31');
    expect(getInput(line1, 'Unit cost').value).toBe('100.8');

    // Switching to REVERSAL hides lot picker cleanly
    await user.selectOptions(
      getSelect(adjSection, 'Transaction type'),
      'REVERSAL'
    );
    expect(
      within(adjSection).queryByLabelText('Existing batch / lot')
    ).toBeNull();
  });
});

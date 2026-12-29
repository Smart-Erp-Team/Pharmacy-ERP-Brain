/** @vitest-environment jsdom */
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
import { cleanup, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import {
  brainHandlers,
  resetMockBrainState,
} from '../../../mocks/brainHandlers';
import {
  branchHandlers,
  MOCK_BRANCH_IDS,
  resetMockBranches,
} from '../../../mocks/branchHandlers';
import {
  INITIAL_CATEGORIES,
  INITIAL_PRODUCTS,
  MOCK_PRODUCT_IDS,
  ORGANIZATION_ID,
  productHandlers,
  resetMockCatalog,
  MOCK_PRODUCT_UOM_IDS,
  setMockCatalogReferences,
} from '../../../mocks/productHandlers';
import { useAuthStore } from '../../../stores/authStore';
import { renderWithProviders } from '../../../test/renderWithProviders';
import type { CurrentUser, Product } from '../../../types/api';
import { BranchReorderTab } from './BranchReorderTab';
import { EditProductModal } from './EditProductModal';
import { ProductDetailsView } from './ProductDetailsView';

const AUGMENTIN = INITIAL_PRODUCTS[0];
const PANADOL = INITIAL_PRODUCTS[1];
const VITAMIN_D3 = INITIAL_PRODUCTS[2];
const DISCONTINUED = INITIAL_PRODUCTS[3];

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

function requireSelect(element: HTMLElement): HTMLSelectElement {
  if (!(element instanceof HTMLSelectElement)) {
    throw new Error('Expected HTMLSelectElement');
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
  activeBranchId: string | null = null
) {
  useAuthStore.setState({
    currentUser: buildAuthUser(overrides),
    organizationCode: 'MEDCARE',
    activeBranchId,
    isAuthenticated: true,
    isInitializing: false,
  });
}

beforeAll(() => server.listen());

beforeEach(() => {
  resetMockBranches();
  resetMockCatalog();
  resetMockBrainState();
  seedAuth();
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

describe('ProductDetailsView', () => {
  it('handles loading skeleton, error retry, initialProduct fallback, header actions, and ProductInfoTab fields including Unavailable states', async () => {
    const user = userEvent.setup();
    const onBack = vi.fn();
    const onEditProduct = vi.fn();

    let failDetail = true;
    let resolvePending: (() => void) | undefined;
    const gate = new Promise<void>((resolve) => {
      resolvePending = resolve;
    });

    server.use(
      http.get('*/api/v1/products/:productId', async () => {
        if (failDetail) {
          await gate;
          return HttpResponse.json(
            {
              error: {
                code: 'INTERNAL_SERVER_ERROR',
                message: 'Temporary catalog outage',
                details: [],
                trace_id: 'trace-prod-500',
              },
            },
            { status: 500 }
          );
        }
        return undefined;
      })
    );

    renderWithProviders(
      <ProductDetailsView
        productId={AUGMENTIN.product_id}
        categories={INITIAL_CATEGORIES}
        onBack={onBack}
        onEditProduct={onEditProduct}
      />
    );

    expect(
      screen.getByRole('status', { name: 'Loading product details' })
    ).toBeDefined();
    await user.click(screen.getByRole('button', { name: 'Back to products' }));
    expect(onBack).toHaveBeenCalledTimes(1);

    resolvePending?.();
    expect(await screen.findByText(/Temporary catalog outage/i)).toBeDefined();
    expect(screen.getByText('trace-prod-500').parentElement?.textContent).toBe(
      'Support ref: trace-prod-500'
    );

    failDetail = false;
    await user.click(screen.getByRole('button', { name: 'Retry' }));

    expect(
      await screen.findByRole('heading', {
        name: 'Augmentin 1g Film-Coated Tablets',
      })
    ).toBeDefined();
    expect(screen.getAllByText('MED-AUG-1000')).toHaveLength(2);
    expect(screen.getByText('Active')).toBeDefined();
    expect(screen.getAllByText('Penicillins').length).toBeGreaterThan(0);

    await user.click(screen.getByRole('button', { name: 'Edit product' }));
    expect(onEditProduct).toHaveBeenCalledWith(
      expect.objectContaining({ product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G })
    );

    // Product Information fields (Augmentin: tax_rate 0, base price 10.5 -> EGP 10.50, lot_tracking true, 90 days)
    expect(screen.getByText('EGP 10.50')).toBeDefined();
    expect(screen.getByText('0%')).toBeDefined();
    expect(screen.queryByText('(0)')).toBeNull();
    expect(screen.getByText('Required')).toBeDefined();
    expect(screen.getByText('90 days')).toBeDefined();
    expect(screen.getByText('6221001000019')).toBeDefined();
    expect(
      screen.getByText('Amoxicillin 875mg + Clavulanic Acid 125mg')
    ).toBeDefined();
    expect(screen.getByText('GSK')).toBeDefined();

    cleanup();

    // Verify Vitamin D3 fractional tax_rate (0.14 -> 14%), non-lot tracking, and EGP 120.00 base price
    renderWithProviders(
      <ProductDetailsView
        productId={VITAMIN_D3.product_id}
        initialProduct={VITAMIN_D3}
        categories={INITIAL_CATEGORIES}
        onBack={onBack}
      />
    );
    expect(
      screen.getByRole('heading', { name: 'Vitamin D3 5000 IU' })
    ).toBeDefined();
    expect(screen.getByText('14%')).toBeDefined();
    expect(screen.queryByText('(0.14)')).toBeNull();
    expect(screen.getByText('EGP 120.00')).toBeDefined();
    expect(screen.getByText('Not required')).toBeDefined();
    expect(screen.getByText('30 days')).toBeDefined();

    cleanup();

    // Verify initialProduct fallback while query is still pending + explicit Unavailable for null optional fields & 0 days
    const sparseProduct: Product = {
      ...DISCONTINUED,
      category_id: 'missing-category-id',
      barcode: null,
      generic_name: null,
      brand_name: '',
      tax_rate: 0,
      expiry_alert_days: 0,
      uoms: [],
      created_at: '',
      updated_at: '',
    };

    server.use(
      http.get('*/api/v1/products/:productId', async () => {
        await new Promise(() => undefined);
      })
    );

    renderWithProviders(
      <ProductDetailsView
        productId={sparseProduct.product_id}
        initialProduct={sparseProduct}
        categories={INITIAL_CATEGORIES}
        onBack={onBack}
      />
    );

    expect(
      screen.getByRole('heading', { name: 'Discontinued Cough Syrup' })
    ).toBeDefined();
    expect(screen.getAllByText('Category unavailable')).toHaveLength(2);
    expect(screen.getByText('0%')).toBeDefined();
    expect(screen.getByText('0 days')).toBeDefined();
    expect(screen.getAllByText('Unavailable')).toHaveLength(6);
    expect(screen.queryByRole('button', { name: 'Edit product' })).toBeNull();
  });

  it.each([403, 404])(
    'removes stale product actions on a %i detail response',
    async (status) => {
      server.use(
        http.get('*/api/v1/products/:productId', () =>
          HttpResponse.json(
            {
              error: {
                code: status === 403 ? 'FORBIDDEN' : 'NOT_FOUND',
                message: 'Product no longer available.',
                trace_id: 'not-for-display',
                details: [],
              },
            },
            { status }
          )
        )
      );
      renderWithProviders(
        <ProductDetailsView
          productId={AUGMENTIN.product_id}
          initialProduct={AUGMENTIN}
          categories={INITIAL_CATEGORIES}
          onBack={() => undefined}
          onEditProduct={vi.fn()}
        />
      );
      await screen.findByText(
        status === 403 ? 'Access denied' : 'Product not found'
      );
      expect(screen.queryByText(AUGMENTIN.name)).toBeNull();
      expect(screen.queryByRole('button', { name: 'Edit product' })).toBeNull();
      expect(screen.queryByRole('button', { name: 'Retry' })).toBeNull();
      expect(screen.queryByText(/Support ref:/)).toBeNull();
    }
  );
  it('keeps a rejected conversion and saves after the supplier link is inactive', async () => {
    const user = userEvent.setup();
    const ref = {
      productId: PANADOL.product_id,
      uomId: MOCK_PRODUCT_UOM_IDS.PANADOL_BOX,
    };
    setMockCatalogReferences([{ ...ref, kind: 'supplier-link', active: true }]);
    renderWithProviders(
      <ProductDetailsView
        productId={PANADOL.product_id}
        initialProduct={PANADOL}
        categories={INITIAL_CATEGORIES}
        onBack={() => undefined}
      />
    );
    await user.click(screen.getByRole('tab', { name: 'Units & Pricing' }));
    const row = (await screen.findByText('Box of 24')).closest('tr');
    if (!row) throw Error('Missing UOM row');
    await user.click(within(row).getByRole('button', { name: 'Edit' }));
    const dialog = within(screen.getByRole('dialog'));
    expect(dialog.getByText(/supplier order use/i)).toBeDefined();
    const input = requireInput(dialog.getByLabelText('Conversion factor'));
    await user.clear(input);
    await user.type(input, '36');
    const save = dialog.getByRole('button', { name: 'Save changes' });
    await user.click(save);
    expect(
      await dialog.findByText(
        /Catalog usage prevents.*sales.*purchase orders.*vendor returns.*supplier catalog links/i
      )
    ).toBeDefined();
    expect(input.value).toBe('36');
    expect(screen.queryByText('UOM "BOX" updated')).toBeNull();
    setMockCatalogReferences([
      { ...ref, kind: 'supplier-link', active: false },
    ]);
    await user.click(save);
    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull());
    expect(await screen.findByText('36')).toBeDefined();
    expect(screen.getAllByText('UOM "BOX" updated')).toHaveLength(1);
  });
  it('manages UOMs & Pricing: include_inactive toggle, base toggle disabled, add/edit validation, 409 errors, and BranchLocal read-only gating', async () => {
    const user = userEvent.setup();

    const { rerender } = renderWithProviders(
      <ProductDetailsView
        productId={AUGMENTIN.product_id}
        initialProduct={AUGMENTIN}
        categories={INITIAL_CATEGORIES}
        onBack={() => undefined}
      />
    );

    await user.click(screen.getByRole('tab', { name: 'Units & Pricing' }));

    // Augmentin seeded UOMs: TAB (1, EGP 10.50), STRIP (7, EGP 70.00), BOX (14, EGP 138.00)
    expect(await screen.findByText('Strip of 7')).toBeDefined();
    expect(screen.getByText('Box of 14')).toBeDefined();
    const tabRow = screen.getByText('Tablet').closest('tr');
    if (!tabRow) throw new Error('Expected Tablet row');
    expect(within(tabRow).getByText('Base unit')).toBeDefined();
    expect(within(tabRow).getByText('EGP 10.50')).toBeDefined();
    expect(screen.getByText('EGP 70.00')).toBeDefined();
    expect(screen.getByText('EGP 138.00')).toBeDefined();
    expect(screen.queryByRole('button', { name: /delete/i })).toBeNull();

    const baseToggle = screen.getByRole('switch', {
      name: 'Toggle status for TAB',
    });
    expect(baseToggle.hasAttribute('disabled')).toBe(true);

    // Soft-toggle STRIP inactive via PATCH; remains visible via include_inactive=true
    const stripToggle = screen.getByRole('switch', {
      name: 'Toggle status for STRIP',
    });
    expect(stripToggle.getAttribute('aria-checked')).toBe('true');
    await user.click(stripToggle);
    await waitFor(() => {
      expect(stripToggle.getAttribute('aria-checked')).toBe('false');
    });

    // Add sellable UOM -> validates price required when sellable, handles 409 duplicate code, then succeeds
    await user.click(screen.getByRole('button', { name: 'Add unit' }));
    const addDialog = screen.getByRole('dialog');
    expect(
      within(addDialog).getByText(/Additional unit \(non-base\)/i)
    ).toBeDefined();

    await user.click(
      within(addDialog).getByRole('button', { name: 'Add unit' })
    );
    expect(
      await within(addDialog).findByText('UOM code is required')
    ).toBeDefined();
    expect(
      within(addDialog).getByText('Display name is required')
    ).toBeDefined();
    expect(within(addDialog).getByText('Pack size is required')).toBeDefined();

    await user.type(within(addDialog).getByLabelText('Unit code'), 'BOX');
    await user.type(
      within(addDialog).getByLabelText('Display name'),
      'Duplicate Box'
    );
    await user.type(
      within(addDialog).getByLabelText('Conversion factor'),
      '14'
    );
    await user.click(
      within(addDialog).getByRole('switch', { name: 'Sellable' })
    );
    await user.click(
      within(addDialog).getByRole('button', { name: 'Add unit' })
    );
    expect(
      await within(addDialog).findByText(
        'Sale unit price is required when UOM is sellable'
      )
    ).toBeDefined();

    await user.type(
      within(addDialog).getByLabelText('Sale unit price (EGP)'),
      '1350'
    );
    await user.click(
      within(addDialog).getByRole('button', { name: 'Add unit' })
    );
    expect(
      await within(addDialog).findByText(
        /UOM code "BOX" already exists for this product/i
      )
    ).toBeDefined();

    const codeInput = within(addDialog).getByLabelText('Unit code');
    await user.clear(codeInput);
    await user.type(codeInput, 'CARTON');
    const nameInput = within(addDialog).getByLabelText('Display name');
    await user.clear(nameInput);
    await user.type(nameInput, 'Carton of 140');
    const factorInput = within(addDialog).getByLabelText('Conversion factor');
    await user.clear(factorInput);
    await user.type(factorInput, '140');
    await user.click(
      within(addDialog).getByRole('switch', { name: 'Purchasable' })
    );
    await user.click(
      within(addDialog).getByRole('button', { name: 'Add unit' })
    );

    await waitFor(() => {
      expect(screen.queryByRole('dialog')).toBeNull();
    });
    expect(await screen.findByText('Carton of 140')).toBeDefined();
    expect(screen.getByText('EGP 1,350.00')).toBeDefined();

    // Edit UOM: enforces !isDirty, keeps UOM code read-only, unlocks conversion_to_base for non-base UOM, and surfaces 409 errors
    const boxRow = screen.getByText('Box of 14').closest('tr');
    if (!boxRow) throw new Error('Expected Box of 14 row');
    await user.click(within(boxRow).getByRole('button', { name: 'Edit' }));

    const editDialog = screen.getByRole('dialog');
    expect(
      within(editDialog).getByText(
        /This unit may be locked after inventory, sales, or supplier order use/i
      )
    ).toBeDefined();
    expect(within(editDialog).queryByLabelText('Unit code')).toBeNull();
    const editConversionInput = requireInput(
      within(editDialog).getByLabelText('Conversion factor')
    );
    expect(editConversionInput.disabled).toBe(false);
    expect(editConversionInput.value).toBe('14');
    expect(within(editDialog).getByText('Factor: 14')).toBeDefined();

    const saveBtn = within(editDialog).getByRole('button', {
      name: 'Save changes',
    });
    expect(saveBtn.hasAttribute('disabled')).toBe(true);

    // Changing conversion_to_base on Augmentin (has history) -> 409 inline on conversion_to_base + alert
    await user.clear(editConversionInput);
    await user.type(editConversionInput, '28');
    expect(saveBtn.hasAttribute('disabled')).toBe(false);
    await user.click(saveBtn);

    expect(
      await within(editDialog).findByText(
        /Conversion factor is immutable once stock or posted document history exists/i
      )
    ).toBeDefined();
    expect(
      within(editDialog)
        .getByText(
          'Cannot change conversion factor while stock or posted ledger history exists.'
        )
        .getAttribute('role')
    ).toBe('alert');

    // A linked purchase can lock an existing UOM independently of stock.
    const conflict = 'This unit is referenced by a purchase document.';
    server.use(
      http.patch(
        '*/api/v1/products/:productId/uoms/:uomId',
        () =>
          HttpResponse.json(
            {
              error: {
                code: 'CONFLICT',
                message: conflict,
                trace_id: 'trace-linked-unit',
                details: [
                  {
                    field: 'conversion_to_base',
                    issue: 'Keep the original conversion factor.',
                  },
                ],
              },
            },
            { status: 409 }
          ),
        { once: true }
      )
    );
    await user.click(saveBtn);
    expect(await within(editDialog).findByText(conflict)).toBeDefined();
    expect(screen.getAllByText(conflict)).toHaveLength(1);
    expect(
      within(editDialog)
        .getByText('Keep the original conversion factor.')
        .getAttribute('role')
    ).toBe('alert');
    expect(editConversionInput.value).toBe('28');
    expect(screen.queryByText(/trace-linked-unit|Support ref:/i)).toBeNull();

    // Restore factor to 14 and test custom 409 error on is_active, then retry save successfully
    await user.clear(editConversionInput);
    await user.type(editConversionInput, '14');

    server.use(
      http.patch(
        '*/api/v1/products/:productId/uoms/:uomId',
        () =>
          HttpResponse.json(
            {
              error: {
                code: 'CONFLICT',
                message: 'UOM update conflicted with posted stock.',
                trace_id: 'trace-uom-409',
                details: [
                  {
                    field: 'is_active',
                    issue: 'Cannot modify status during stock count.',
                  },
                ],
              },
            },
            { status: 409 }
          ),
        { once: true }
      )
    );

    const editName = within(editDialog).getByLabelText('Display name');
    await user.clear(editName);
    await user.type(editName, 'Box of 14 Updated');
    expect(saveBtn.hasAttribute('disabled')).toBe(false);
    await user.click(saveBtn);

    expect(
      await within(editDialog).findByText(
        /UOM update conflicted with posted stock\./i
      )
    ).toBeDefined();
    expect(screen.queryByText(/trace-uom-409|Support ref:/i)).toBeNull();
    expect(
      within(editDialog).getByText('Cannot modify status during stock count.')
    ).toBeDefined();

    await user.click(saveBtn);
    await waitFor(() => {
      expect(screen.queryByRole('dialog')).toBeNull();
    });
    expect(await screen.findByText('Box of 14 Updated')).toBeDefined();

    // BranchLocal hides Add UOM & Edit buttons, disables toggles, and displays Cloud deployment notice
    seedAuth({ runtime_mode: 'BranchLocal' });
    rerender(
      <ProductDetailsView
        productId={AUGMENTIN.product_id}
        initialProduct={AUGMENTIN}
        categories={INITIAL_CATEGORIES}
        onBack={() => undefined}
      />
    );

    expect(
      screen.getByText('Unit changes can only be made from Central Office.')
    ).toBeDefined();
    expect(screen.queryByRole('button', { name: 'Add unit' })).toBeNull();
    expect(screen.queryByRole('button', { name: 'Edit' })).toBeNull();
    expect(
      screen
        .getByRole('switch', { name: 'Toggle status for BOX' })
        .hasAttribute('disabled')
    ).toBe(true);
  }, 15_000);

  it('shows Branch Reorder Settings read-only for Cashier, allows Admin PUT on Cloud with native numbers, and locks BranchLocal', async () => {
    const user = userEvent.setup();

    // 1. Cashier with inventory:read CAN view Branch Reorder Settings read-only
    seedAuth(
      {
        role: 'Cashier',
        branch_scope: 'ASSIGNED',
        branch_ids: [MOCK_BRANCH_IDS.DOWNTOWN],
        scopes: ['inventory:read', 'sales:read', 'sales:write'],
        runtime_mode: 'Cloud',
      },
      MOCK_BRANCH_IDS.DOWNTOWN
    );
    const { rerender } = renderWithProviders(
      <ProductDetailsView
        productId={AUGMENTIN.product_id}
        initialProduct={AUGMENTIN}
        categories={INITIAL_CATEGORIES}
        onBack={() => undefined}
        onEditProduct={() => undefined}
      />
    );

    expect(screen.queryByRole('button', { name: 'Edit product' })).toBeNull();
    await user.click(screen.getByRole('tab', { name: 'Reorder Levels' }));

    const cashierBranchSelect = requireSelect(
      await screen.findByLabelText('Branch')
    );
    expect(cashierBranchSelect.value).toBe(MOCK_BRANCH_IDS.DOWNTOWN);
    expect(
      screen.getByRole('option', {
        name: 'MED-DT — MedCare - Downtown Flagship',
      })
    ).toBeDefined();

    await waitFor(() => {
      expect(requireInput(screen.getByLabelText('Reorder point')).value).toBe(
        '50'
      );
    });
    expect(requireInput(screen.getByLabelText('Reorder quantity')).value).toBe(
      '200'
    );
    expect(
      requireInput(screen.getByLabelText('Maximum stock quantity')).value
    ).toBe('500');
    expect(requireInput(screen.getByLabelText('Reorder point')).disabled).toBe(
      true
    );
    expect(
      screen
        .getByRole('switch', { name: 'Active reorder rule' })
        .hasAttribute('disabled')
    ).toBe(true);
    expect(
      screen.queryByRole('button', { name: 'Save reorder rule' })
    ).toBeNull();
    expect(
      screen.getByText(/Read-only access — editing reorder levels/i)
    ).toBeDefined();

    // 2. Admin on Cloud with activeBranchId=Alexandria defaults to MED-ALX (unconfigured rule)
    seedAuth({}, MOCK_BRANCH_IDS.ALEXANDRIA);
    rerender(
      <ProductDetailsView
        productId={AUGMENTIN.product_id}
        initialProduct={AUGMENTIN}
        categories={INITIAL_CATEGORIES}
        onBack={() => undefined}
        onEditProduct={() => undefined}
      />
    );

    const branchSelect = requireSelect(await screen.findByLabelText('Branch'));
    await waitFor(() => {
      expect(
        screen.queryByRole('option', {
          name: 'MED-ALX — MedCare - Alexandria Corniche',
        })
      ).not.toBeNull();
    });
    await user.selectOptions(branchSelect, MOCK_BRANCH_IDS.ALEXANDRIA);
    expect(branchSelect.value).toBe(MOCK_BRANCH_IDS.ALEXANDRIA);
    expect(screen.getByText('Base unit: TAB')).toBeDefined();
    expect(
      await screen.findByText('No reorder rule configured yet for this branch')
    ).toBeDefined();

    // Validation: max_quantity_base >= reorder_point_base
    await user.type(screen.getByLabelText('Reorder point'), '200');
    await user.type(screen.getByLabelText('Reorder quantity'), '100');
    await user.type(screen.getByLabelText('Maximum stock quantity'), '150');
    await user.click(screen.getByRole('button', { name: 'Save reorder rule' }));

    expect(
      await screen.findByText(
        'Maximum stock quantity must be greater than or equal to reorder point'
      )
    ).toBeDefined();

    const maxInput = screen.getByLabelText('Maximum stock quantity');
    await user.clear(maxInput);
    await user.type(maxInput, '600');
    await user.click(screen.getByRole('button', { name: 'Save reorder rule' }));

    await waitFor(() => {
      expect(
        screen.queryByText('No reorder rule configured yet for this branch')
      ).toBeNull();
    });
    expect(
      screen
        .getByRole('button', { name: 'Save reorder rule' })
        .hasAttribute('disabled')
    ).toBe(true);

    // Switch to Downtown (MED-DT) -> loads seeded rule (50 / 200 / 500)
    await user.selectOptions(branchSelect, MOCK_BRANCH_IDS.DOWNTOWN);
    await waitFor(() => {
      expect(requireInput(screen.getByLabelText('Reorder point')).value).toBe(
        '50'
      );
    });
    expect(requireInput(screen.getByLabelText('Reorder quantity')).value).toBe(
      '200'
    );
    expect(
      requireInput(screen.getByLabelText('Maximum stock quantity')).value
    ).toBe('500');

    // Switch to BranchLocal -> read-only mode
    seedAuth({ runtime_mode: 'BranchLocal' }, MOCK_BRANCH_IDS.DOWNTOWN);
    rerender(
      <ProductDetailsView
        productId={AUGMENTIN.product_id}
        initialProduct={AUGMENTIN}
        categories={INITIAL_CATEGORIES}
        onBack={() => undefined}
        onEditProduct={() => undefined}
      />
    );

    expect(
      screen.getByText('Reorder levels can only be edited from Central Office.')
    ).toBeDefined();
    expect(
      screen.queryByRole('button', { name: 'Save reorder rule' })
    ).toBeNull();
    expect(requireInput(screen.getByLabelText('Reorder point')).disabled).toBe(
      true
    );
    expect(
      screen
        .getByRole('switch', { name: 'Active reorder rule' })
        .hasAttribute('disabled')
    ).toBe(true);

    // Losing inventory:read scope hides Branch Reorder Settings and falls back safely
    seedAuth({ role: 'Cashier', scopes: ['sales:read'] });
    rerender(
      <ProductDetailsView
        productId={AUGMENTIN.product_id}
        initialProduct={AUGMENTIN}
        categories={INITIAL_CATEGORIES}
        onBack={() => undefined}
      />
    );
    expect(
      screen.queryByRole('tab', { name: 'Branch Reorder Settings' })
    ).toBeNull();
    expect(screen.queryByRole('tab', { name: 'Reorder Levels' })).toBeNull();
    expect(
      screen.getByRole('heading', { name: 'Product Information' })
    ).toBeDefined();
  });

  it('allows Pharmacist with assigned branch to load MED-DT and save reorder rules via PUT', async () => {
    const user = userEvent.setup();

    seedAuth(
      {
        role: 'Pharmacist',
        branch_scope: 'ASSIGNED',
        branch_ids: [MOCK_BRANCH_IDS.DOWNTOWN],
        scopes: ['inventory:read', 'inventory:write', 'sales:read'],
        runtime_mode: 'Cloud',
      },
      MOCK_BRANCH_IDS.DOWNTOWN
    );

    renderWithProviders(
      <ProductDetailsView
        productId={AUGMENTIN.product_id}
        initialProduct={AUGMENTIN}
        categories={INITIAL_CATEGORIES}
        onBack={() => undefined}
      />
    );

    await user.click(screen.getByRole('tab', { name: 'Reorder Levels' }));

    await waitFor(() => {
      expect(requireInput(screen.getByLabelText('Reorder point')).value).toBe(
        '50'
      );
    });
    expect(
      screen.getByRole('option', {
        name: 'MED-DT — MedCare - Downtown Flagship',
      })
    ).toBeDefined();
    expect(
      screen.queryByRole('option', {
        name: 'MED-ALX — MedCare - Alexandria Corniche',
      })
    ).toBeNull();

    const pointInput = requireInput(screen.getByLabelText('Reorder point'));
    await user.clear(pointInput);
    await user.type(pointInput, '75');
    await user.click(screen.getByRole('button', { name: 'Save reorder rule' }));

    await waitFor(() => {
      expect(pointInput.value).toBe('75');
    });
  });

  it('shows the Demand Forecast tab for Cloud Admin and Pharmacist and hides it for Cashier and BranchLocal', () => {
    const adminRender = renderWithProviders(
      <ProductDetailsView
        productId={AUGMENTIN.product_id}
        initialProduct={AUGMENTIN}
        categories={INITIAL_CATEGORIES}
        onBack={() => undefined}
      />
    );

    expect(screen.getByRole('tab', { name: 'Demand Forecast' })).toBeDefined();
    expect(
      screen.getByRole('tab', { name: 'Product Information' })
    ).toBeDefined();
    expect(screen.getByRole('tab', { name: 'Units & Pricing' })).toBeDefined();
    expect(screen.getByRole('tab', { name: 'Reorder Levels' })).toBeDefined();
    adminRender.unmount();

    seedAuth({
      role: 'Pharmacist',
      branch_scope: 'ASSIGNED',
      branch_ids: [MOCK_BRANCH_IDS.DOWNTOWN],
      scopes: ['inventory:read', 'inventory:write'],
      runtime_mode: 'Cloud',
    });
    const pharmacistRender = renderWithProviders(
      <ProductDetailsView
        productId={AUGMENTIN.product_id}
        initialProduct={AUGMENTIN}
        categories={INITIAL_CATEGORIES}
        onBack={() => undefined}
      />
    );
    expect(screen.getByRole('tab', { name: 'Demand Forecast' })).toBeDefined();
    pharmacistRender.unmount();

    seedAuth({
      role: 'Cashier',
      branch_scope: 'ASSIGNED',
      branch_ids: [MOCK_BRANCH_IDS.DOWNTOWN],
      scopes: ['inventory:read', 'sales:read', 'sales:write'],
      runtime_mode: 'Cloud',
    });
    const cashierRender = renderWithProviders(
      <ProductDetailsView
        productId={AUGMENTIN.product_id}
        initialProduct={AUGMENTIN}
        categories={INITIAL_CATEGORIES}
        onBack={() => undefined}
      />
    );
    expect(screen.queryByRole('tab', { name: 'Demand Forecast' })).toBeNull();
    cashierRender.unmount();

    seedAuth({
      role: 'Admin',
      runtime_mode: 'BranchLocal',
    });
    renderWithProviders(
      <ProductDetailsView
        productId={AUGMENTIN.product_id}
        initialProduct={AUGMENTIN}
        categories={INITIAL_CATEGORIES}
        onBack={() => undefined}
      />
    );
    expect(screen.queryByRole('tab', { name: 'Demand Forecast' })).toBeNull();
  });

  it('handles UOM query retry, base UOM edit restrictions, and BranchReorder error retry + 422 mapping', async () => {
    const user = userEvent.setup();
    let failUoms = true;
    let failBranches = true;
    let failReorder = true;

    server.use(
      http.get('*/api/v1/products/:productId/uoms', () => {
        if (failUoms) {
          return HttpResponse.json(
            {
              error: {
                code: 'INTERNAL_SERVER_ERROR',
                message: 'UOM fetch error',
                details: [],
                trace_id: 'tr-uom-500',
              },
            },
            { status: 500 }
          );
        }
        return undefined;
      }),
      http.get('*/api/v1/branches', () => {
        if (failBranches) {
          return HttpResponse.json(
            {
              error: {
                code: 'INTERNAL_SERVER_ERROR',
                message: 'Branches down',
                details: [],
                trace_id: 'tr-br-500',
              },
            },
            { status: 500 }
          );
        }
        return undefined;
      }),
      http.get(
        '*/api/v1/branches/:branchId/products/:productId/reorder-rule',
        () => {
          if (failReorder) {
            return HttpResponse.json(
              {
                error: {
                  code: 'INTERNAL_SERVER_ERROR',
                  message: 'Reorder service busy',
                  details: [],
                  trace_id: 'tr-reo-500',
                },
              },
              { status: 500 }
            );
          }
          return undefined;
        }
      )
    );

    renderWithProviders(
      <ProductDetailsView
        productId={PANADOL.product_id}
        initialProduct={PANADOL}
        categories={INITIAL_CATEGORIES}
        onBack={() => undefined}
      />
    );

    await user.click(screen.getByRole('tab', { name: 'Units & Pricing' }));
    expect(await screen.findByText(/UOM fetch error/i)).toBeDefined();
    expect(screen.getByText('tr-uom-500').parentElement?.textContent).toBe(
      'Support ref: tr-uom-500'
    );
    failUoms = false;
    await user.click(screen.getByRole('button', { name: 'Retry' }));
    expect(await screen.findByText('Box of 24')).toBeDefined();

    // Base UOM edit keeps Conversion factor locked to 1 and Active UOM toggle disabled, and enforces price when Sellable is ON
    const baseRow = screen.getByText('Tablet').closest('tr');
    if (!baseRow) throw new Error('Expected Tablet row');
    await user.click(within(baseRow).getByRole('button', { name: 'Edit' }));
    const editBaseDialog = screen.getByRole('dialog');
    const baseConversionInput = requireInput(
      within(editBaseDialog).getByLabelText('Conversion factor')
    );
    expect(baseConversionInput.disabled).toBe(true);
    expect(baseConversionInput.value).toBe('1');
    expect(
      within(editBaseDialog)
        .getByRole('switch', { name: 'Active unit' })
        .hasAttribute('disabled')
    ).toBe(true);
    const priceInput = within(editBaseDialog).getByLabelText(
      'Sale unit price (EGP)'
    );
    await user.clear(priceInput);
    await user.click(
      within(editBaseDialog).getByRole('button', { name: 'Save changes' })
    );
    expect(
      await within(editBaseDialog).findByText(
        'Sale unit price is required when UOM is sellable'
      )
    ).toBeDefined();
    await user.click(
      within(editBaseDialog).getByRole('button', { name: 'Cancel' })
    );

    // Branch Reorder error + Retry for both branches and reorder-rule, plus 422 field error
    await user.click(screen.getByRole('tab', { name: 'Reorder Levels' }));
    expect(await screen.findByText(/Branches down/i)).toBeDefined();
    expect(screen.getByText('tr-br-500').parentElement?.textContent).toBe(
      'Support ref: tr-br-500'
    );
    failBranches = false;
    await user.click(screen.getByRole('button', { name: 'Retry' }));

    expect(await screen.findByText(/Reorder service busy/i)).toBeDefined();
    expect(screen.getByText('tr-reo-500').parentElement?.textContent).toBe(
      'Support ref: tr-reo-500'
    );
    failReorder = false;
    await user.click(screen.getByRole('button', { name: 'Retry' }));

    expect(
      await screen.findByText('No reorder rule configured yet for this branch')
    ).toBeDefined();

    server.use(
      http.put(
        '*/api/v1/branches/:branchId/products/:productId/reorder-rule',
        () =>
          HttpResponse.json(
            {
              error: {
                code: 'VALIDATION_ERROR',
                message: 'Invalid threshold',
                trace_id: 'tr-reo-422',
                details: [
                  {
                    field: 'reorder_point_base',
                    issue: 'Reorder point rejected by branch policy',
                  },
                ],
              },
            },
            { status: 422 }
          ),
        { once: true }
      )
    );

    await user.type(screen.getByLabelText('Reorder point'), '25');
    await user.type(screen.getByLabelText('Reorder quantity'), '50');
    await user.click(screen.getByRole('button', { name: 'Save reorder rule' }));
    expect(
      await screen.findByText('Reorder point rejected by branch policy')
    ).toBeDefined();
  });

  it('renders EmptyState for blank productId and warning Alert on background refresh failure with initialProduct', async () => {
    const user = userEvent.setup();

    renderWithProviders(
      <ProductDetailsView
        productId=""
        categories={INITIAL_CATEGORIES}
        onBack={() => undefined}
      />
    );

    expect(screen.getByText('Product unavailable')).toBeDefined();
    expect(
      screen.queryByRole('status', { name: 'Loading product details' })
    ).toBeNull();

    cleanup();

    let failRefresh = true;
    server.use(
      http.get('*/api/v1/products/:productId', () => {
        if (failRefresh) {
          return HttpResponse.json(
            {
              error: {
                code: 'INTERNAL_SERVER_ERROR',
                message: 'Temporary refresh failure',
                details: [],
                trace_id: 'trace-bg-500',
              },
            },
            { status: 500 }
          );
        }
        return HttpResponse.json(
          { ...AUGMENTIN, name: 'Augmentin 1g Refreshed' },
          { status: 200 }
        );
      })
    );

    renderWithProviders(
      <ProductDetailsView
        productId={AUGMENTIN.product_id}
        initialProduct={AUGMENTIN}
        categories={INITIAL_CATEGORIES}
        onBack={() => undefined}
      />
    );

    expect(
      screen.getByRole('heading', { name: 'Augmentin 1g Film-Coated Tablets' })
    ).toBeDefined();
    expect(await screen.findByText('Could not refresh product')).toBeDefined();
    expect(screen.getByText(/Temporary refresh failure/i)).toBeDefined();
    expect(screen.getByText('trace-bg-500').parentElement?.textContent).toBe(
      'Support ref: trace-bg-500'
    );

    failRefresh = false;
    await user.click(screen.getByRole('button', { name: 'Retry' }));
    expect(
      await screen.findByRole('heading', { name: 'Augmentin 1g Refreshed' })
    ).toBeDefined();
    expect(screen.queryByText('Could not refresh product')).toBeNull();
  });

  it('covers UOM modal edge cases: hasBaseUom=false, clearing price when Sellable toggled off, toggle errors, numeric price formatting, and auto-close on BranchLocal', async () => {
    const user = userEvent.setup();
    const noBaseProduct: Product = { ...PANADOL, uoms: [] };

    server.use(
      http.get('*/api/v1/products/:productId/uoms', () =>
        HttpResponse.json([], { status: 200 })
      )
    );

    const { rerender } = renderWithProviders(
      <ProductDetailsView
        productId={noBaseProduct.product_id}
        initialProduct={noBaseProduct}
        categories={INITIAL_CATEGORIES}
        onBack={() => undefined}
      />
    );

    await user.click(screen.getByRole('tab', { name: 'Units & Pricing' }));
    expect(await screen.findByText('No units of measure found')).toBeDefined();

    await user.click(screen.getAllByRole('button', { name: 'Add unit' })[0]);
    const createDialog = screen.getByRole('dialog');
    const baseToggle = within(createDialog).getByRole('switch', {
      name: 'Base unit',
    });
    const factorField = requireInput(
      within(createDialog).getByLabelText('Conversion factor')
    );

    await user.click(baseToggle);
    expect(factorField.value).toBe('1');
    expect(factorField.disabled).toBe(true);
    await user.click(baseToggle);
    expect(factorField.disabled).toBe(false);

    // 422 errors targeting boolean toggle fields must render inline instead of being swallowed
    server.use(
      http.post(
        '*/api/v1/products/:productId/uoms',
        () =>
          HttpResponse.json(
            {
              error: {
                code: 'VALIDATION_ERROR',
                message: 'Invalid flags',
                trace_id: 'tr-uom-flags',
                details: [
                  { field: 'is_sellable', issue: 'Sellable flag blocked' },
                  {
                    field: 'is_purchasable',
                    issue: 'Purchasable flag blocked',
                  },
                ],
              },
            },
            { status: 422 }
          ),
        { once: true }
      )
    );

    await user.type(within(createDialog).getByLabelText('Unit code'), 'TAB');
    await user.type(factorField, '1');
    await user.type(
      within(createDialog).getByLabelText('Display name'),
      'Tablet'
    );
    await user.click(
      within(createDialog).getByRole('button', { name: 'Add unit' })
    );
    expect(
      await within(createDialog).findByText('Sellable flag blocked')
    ).toBeDefined();
    expect(
      within(createDialog).getByText('Purchasable flag blocked')
    ).toBeDefined();

    // Switching runtime to BranchLocal while modal is open must immediately close it
    seedAuth({ runtime_mode: 'BranchLocal' });
    rerender(
      <ProductDetailsView
        productId={noBaseProduct.product_id}
        initialProduct={noBaseProduct}
        categories={INITIAL_CATEGORIES}
        onBack={() => undefined}
      />
    );
    expect(screen.queryByRole('dialog')).toBeNull();

    cleanup();

    // Reset to Cloud with numeric 0, 0.5, and null prices, and test Sellable OFF clears sale_unit_price
    seedAuth({ runtime_mode: 'Cloud' });
    server.resetHandlers();
    server.use(
      http.get(
        '*/api/v1/products/:productId/uoms',
        () =>
          HttpResponse.json(
            [
              ...PANADOL.uoms,
              {
                product_uom_id: '11111111-7777-4111-8111-000000000090',
                product_id: PANADOL.product_id,
                uom_code: 'SAMPLE',
                display_name: 'Free Sample',
                conversion_to_base: 1,
                sale_unit_price: 0,
                is_base: false,
                is_sellable: true,
                is_purchasable: false,
                is_active: true,
                updated_at: '2026-11-25T10:00:00+00:00',
              },
              {
                product_uom_id: '11111111-7777-4111-8111-000000000091',
                product_id: PANADOL.product_id,
                uom_code: 'DROP',
                display_name: 'Single Drop',
                conversion_to_base: 0.5,
                sale_unit_price: 0.5,
                is_base: false,
                is_sellable: true,
                is_purchasable: false,
                is_active: true,
                updated_at: '2026-11-25T10:00:00+00:00',
              },
              {
                product_uom_id: '11111111-7777-4111-8111-000000000092',
                product_id: PANADOL.product_id,
                uom_code: 'BULK',
                display_name: 'Bulk Drum',
                conversion_to_base: 100,
                sale_unit_price: null,
                is_base: false,
                is_sellable: false,
                is_purchasable: false,
                is_active: true,
                updated_at: '2026-11-25T10:00:00+00:00',
              },
            ],
            { status: 200 }
          ),
        { once: true }
      )
    );

    renderWithProviders(
      <ProductDetailsView
        productId={PANADOL.product_id}
        initialProduct={PANADOL}
        categories={INITIAL_CATEGORIES}
        onBack={() => undefined}
      />
    );
    await user.click(screen.getByRole('tab', { name: 'Units & Pricing' }));
    expect(await screen.findByText('EGP 0.00')).toBeDefined();
    expect(screen.getByText('EGP 0.50')).toBeDefined();
    const bulkRow = screen.getByText('Bulk Drum').closest('tr');
    if (!bulkRow) throw new Error('Expected Bulk Drum row');
    expect(
      within(bulkRow).getByText('Not sellable or purchasable')
    ).toBeDefined();
    expect(within(bulkRow).getByText('Unavailable')).toBeDefined();

    const boxRow = screen.getByText('Box of 24').closest('tr');
    if (!boxRow) throw new Error('Expected Box of 24 row');
    await user.click(within(boxRow).getByRole('button', { name: 'Edit' }));

    let capturedUomPatch: unknown = null;
    server.use(
      http.patch(
        '*/api/v1/products/:productId/uoms/:uomId',
        async ({ request }) => {
          capturedUomPatch = await request.clone().json();
          return undefined;
        }
      )
    );

    const editDialog = screen.getByRole('dialog');
    const conversionInput = requireInput(
      within(editDialog).getByLabelText('Conversion factor')
    );
    expect(conversionInput.disabled).toBe(false);
    expect(conversionInput.value).toBe('24');
    await user.clear(conversionInput);
    await user.type(conversionInput, '30');

    const priceInput = requireInput(
      within(editDialog).getByLabelText('Sale unit price (EGP)')
    );
    expect(priceInput.value).toBe('55');
    await user.click(
      within(editDialog).getByRole('switch', { name: 'Sellable' })
    );
    expect(priceInput.disabled).toBe(true);
    expect(priceInput.value).toBe('');
    await user.click(
      within(editDialog).getByRole('button', { name: 'Save changes' })
    );
    await waitFor(() => {
      expect(screen.queryByRole('dialog')).toBeNull();
    });
    expect(capturedUomPatch).toMatchObject({
      conversion_to_base: 30,
      is_sellable: false,
      sale_unit_price: null,
    });
    const updatedBoxRow = screen.getByText('Box of 24').closest('tr');
    if (!updatedBoxRow) throw new Error('Expected updated Box of 24 row');
    expect(within(updatedBoxRow).getByText('30')).toBeDefined();
  });

  it('guards direct BranchReorderTab mount without inventory:read and clears max_quantity_base to null + is_active=false with native numbers on PUT', async () => {
    const user = userEvent.setup();
    let branchCalls = 0;
    let reorderGetCalls = 0;
    let capturedPut: unknown = null;

    server.use(
      http.get('*/api/v1/branches', () => {
        branchCalls += 1;
        return undefined;
      }),
      http.get(
        '*/api/v1/branches/:branchId/products/:productId/reorder-rule',
        () => {
          reorderGetCalls += 1;
          return undefined;
        }
      ),
      http.put(
        '*/api/v1/branches/:branchId/products/:productId/reorder-rule',
        async ({ request }) => {
          capturedPut = await request.clone().json();
          return undefined;
        }
      )
    );

    seedAuth({ role: 'Cashier', scopes: ['sales:read'] });
    renderWithProviders(<BranchReorderTab product={AUGMENTIN} />);
    expect(screen.getByText('Access restricted')).toBeDefined();
    expect(branchCalls).toBe(0);
    expect(reorderGetCalls).toBe(0);

    cleanup();

    seedAuth({}, MOCK_BRANCH_IDS.DOWNTOWN);
    renderWithProviders(<BranchReorderTab product={AUGMENTIN} />);

    const maxInput = requireInput(
      await screen.findByLabelText('Maximum stock quantity')
    );
    await waitFor(() => {
      expect(maxInput.value).toBe('500');
    });

    await user.clear(maxInput);
    const activeSwitch = screen.getByRole('switch', {
      name: 'Active reorder rule',
    });
    await user.click(activeSwitch);
    await user.click(screen.getByRole('button', { name: 'Save reorder rule' }));

    await waitFor(() => {
      expect(capturedPut).toEqual({
        reorder_point_base: 50,
        reorder_quantity_base: 200,
        max_quantity_base: null,
        is_active: false,
      });
    });
    await waitFor(() => {
      expect(
        screen
          .getByRole('button', { name: 'Save reorder rule' })
          .hasAttribute('disabled')
      ).toBe(true);
    });
  });

  it('rejects duplicate UOM codes case-insensitively and hints reactivation for inactive UOMs', async () => {
    const user = userEvent.setup();
    const inactivePackUom = {
      ...AUGMENTIN.uoms[0],
      product_uom_id: '99999999-9999-4999-8999-000000000099',
      uom_code: 'PACK',
      display_name: 'Old Pack',
      conversion_to_base: 10,
      sale_unit_price: 50,
      is_base: false,
      is_active: false,
    };

    server.use(
      http.get('*/api/v1/products/:productId/uoms', () =>
        HttpResponse.json([...AUGMENTIN.uoms, inactivePackUom])
      )
    );

    renderWithProviders(
      <ProductDetailsView
        productId={AUGMENTIN.product_id}
        initialProduct={AUGMENTIN}
        categories={INITIAL_CATEGORIES}
        onBack={() => undefined}
      />
    );

    await user.click(screen.getByRole('tab', { name: 'Units & Pricing' }));
    await screen.findByText('Old Pack');

    await user.click(screen.getByRole('button', { name: 'Add unit' }));
    const dialog = within(await screen.findByRole('dialog'));
    const codeInput = dialog.getByLabelText('Unit code');
    await user.type(codeInput, 'tab');
    await user.type(dialog.getByLabelText('Display name'), 'Duplicate Tab');
    await user.type(dialog.getByLabelText('Conversion factor'), '1');
    await user.type(dialog.getByLabelText('Sale unit price (EGP)'), '10');
    await user.click(dialog.getByRole('button', { name: 'Add unit' }));

    expect(
      await dialog.findByText('UOM code "TAB" already exists for this product.')
    ).toBeDefined();

    await user.clear(codeInput);
    await user.type(codeInput, 'pack');
    await user.click(dialog.getByRole('button', { name: 'Add unit' }));

    expect(
      await dialog.findByText(
        'UOM code "PACK" already exists as inactive. Edit and reactivate it instead.'
      )
    ).toBeDefined();
  });

  it('omits Image URL from Product Information and preserves lot_tracking_required lock during Edit GS1 resolution', async () => {
    const user = userEvent.setup();
    server.use(
      http.get('*/api/v1/products/resolve-barcode', ({ request }) => {
        const url = new URL(request.url);
        return HttpResponse.json({
          raw_code: url.searchParams.get('code') ?? '',
          format: 'GS1_DATAMATRIX',
          gtin14: '06221001000019',
          ean13: '6221001000019',
          batch_number: 'MEDCARE-LOT-2601',
          expires_on: '2027-12-31',
          serial_number: 'SER1001',
          product: AUGMENTIN,
          matched_batch: null,
        });
      })
    );
    renderWithProviders(
      <>
        <ProductDetailsView
          productId={VITAMIN_D3.product_id}
          initialProduct={VITAMIN_D3}
          categories={INITIAL_CATEGORIES}
          onBack={() => undefined}
          onEditProduct={() => undefined}
        />
        <EditProductModal
          open
          product={VITAMIN_D3}
          categories={INITIAL_CATEGORIES}
          onClose={() => undefined}
        />
      </>
    );

    expect(screen.queryByText('Image URL')).toBeNull();

    const dialog = within(await screen.findByRole('dialog'));
    expect(dialog.queryByLabelText(/image url/i)).toBeNull();

    const barcodeInput = dialog.getByLabelText('Barcode (optional)');
    await user.clear(barcodeInput);
    await user.type(
      barcodeInput,
      '(01)06221001000019(17)271231(10)MEDCARE-LOT-2601(21)SER1001'
    );
    await user.click(dialog.getByRole('button', { name: 'Look up' }));

    expect(await dialog.findByText('Barcode already in use')).toBeDefined();
    expect(barcodeInput).toHaveProperty('value', '6221001000019');

    const lotToggle = dialog.getByRole('switch', {
      name: /lot tracking required/i,
    });
    expect(lotToggle.getAttribute('aria-checked')).toBe('false');
  });

  it('shows View stock deep-link pointing to /inventory?search=<sku> and live branch stock pill on BranchReorderTab', async () => {
    const user = userEvent.setup();
    server.use(
      http.get('*/api/v1/inventory/summary', ({ request }) => {
        const url = new URL(request.url);
        return HttpResponse.json({
          organization_id: ORGANIZATION_ID,
          branch_id:
            url.searchParams.get('branch_id') ?? MOCK_BRANCH_IDS.DOWNTOWN,
          product_id: AUGMENTIN.product_id,
          base_uom_code: AUGMENTIN.base_uom_code,
          total_on_hand_qty_base: 45,
          total_reserved_qty_base: 5,
          total_available_qty_base: 40,
          weighted_average_unit_cost_base: 3.5,
          locations_and_lots: [],
        });
      })
    );

    renderWithProviders(
      <ProductDetailsView
        productId={AUGMENTIN.product_id}
        initialProduct={AUGMENTIN}
        categories={INITIAL_CATEGORIES}
        inventoryPath="/inventory"
        onBack={() => undefined}
      />
    );

    const viewStockLink = await screen.findByRole('link', {
      name: /View stock/i,
    });
    expect(viewStockLink.getAttribute('href')).toBe(
      `/inventory?search=${encodeURIComponent(AUGMENTIN.sku)}`
    );

    await user.click(screen.getByRole('tab', { name: /Reorder Levels/i }));
    expect(
      await screen.findByText(
        new RegExp(
          `Current branch stock: On-hand 45 · Available 40 ${AUGMENTIN.base_uom_code}`
        )
      )
    ).toBeDefined();
  });
});

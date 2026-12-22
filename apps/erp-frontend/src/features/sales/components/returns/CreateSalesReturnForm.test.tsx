// @vitest-environment jsdom
import { cleanup, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { setupServer } from 'msw/node';
import { Route, Routes } from 'react-router-dom';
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
import { posSessionStorage } from '../../../../lib/api/posSessionStorage';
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
  createInitialSalesDataset,
  MOCK_BRANCH_IDS,
  MOCK_PRODUCT_IDS,
  MOCK_PRODUCT_UOM_IDS,
  MOCK_SALES_EMPLOYEE_IDS,
  MOCK_SALES_IDS,
  PHARMACIST_MOCK_USER,
} from '../../../../mocks/salesSeed';
import { useAuthStore } from '../../../../stores/authStore';
import { loginMockSalesUser } from '../../../../test/loginMockSalesUser';
import { renderWithProviders } from '../../../../test/renderWithProviders';
import type { NormalizedSalesInvoice, ProductUom } from '../../../../types/api';
import { CreateSalesReturnForm } from './CreateSalesReturnForm';

const server = setupServer(...handlers);
const initialAuthState = useAuthStore.getState();

function getPaidDowntownInvoice(): NormalizedSalesInvoice {
  const invoice = createInitialSalesDataset().invoices.find(
    (item) => item.invoice_id === MOCK_SALES_IDS.INVOICE_DT_PAID
  );
  if (!invoice) {
    throw new Error('Missing INVOICE_DT_PAID fixture');
  }
  return invoice;
}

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

function renderForm(
  invoice: NormalizedSalesInvoice = getPaidDowntownInvoice()
) {
  return renderWithProviders(
    <Routes>
      <Route
        path="/"
        element={
          <CreateSalesReturnForm
            invoice={invoice}
            buildReturnDetailPath={(id) => `/sales-returns/${id}`}
            buildInvoiceDetailPath={(id) => `/sales-invoices/${id}`}
            onChangeInvoice={vi.fn()}
            onCancel={vi.fn()}
          />
        }
      />
      <Route
        path="/sales-returns/:id"
        element={<div>Created Return Detail</div>}
      />
    </Routes>,
    { initialEntries: ['/'] }
  );
}

beforeAll(() => server.listen({ onUnhandledRequest: 'error' }));

beforeEach(async () => {
  resetMockSales();
  resetMockBranches();
  resetMockCapabilities();
  resetMockAuth();
  tokenStorage.clearTokens();
  posSessionStorage.clearAllPosSessionStorage();
  window.sessionStorage.clear();
  useAuthStore.setState(initialAuthState, true);
  await signInBranchLocalPharmacist();
});

afterEach(() => {
  server.resetHandlers();
  posSessionStorage.clearAllPosSessionStorage();
  window.sessionStorage.clear();
  useAuthStore.setState(initialAuthState, true);
  cleanup();
  vi.restoreAllMocks();
});

afterAll(() => server.close());

describe('CreateSalesReturnForm', () => {
  it('covers eligible approvers loading, error with retry, empty state, and searchable select/clear/Escape', async () => {
    const user = userEvent.setup();

    // 1. Error -> Retry -> Empty state
    let failFirst = true;
    server.use(
      http.get('*/api/v1/sales-returns/eligible-approvers', () => {
        if (failFirst) {
          failFirst = false;
          return HttpResponse.json(
            {
              error: {
                code: 'INTERNAL_SERVER_ERROR',
                message: 'Approvers directory unavailable.',
                details: [],
                trace_id: 'trace-approvers-500',
              },
            },
            { status: 500 }
          );
        }
        return HttpResponse.json([]);
      })
    );

    const firstRender = renderForm();
    expect(
      await screen.findByText(/Loading eligible approvers.../i)
    ).toBeDefined();
    expect(
      await screen.findByText(/Approvers directory unavailable/i)
    ).toBeDefined();
    await user.click(screen.getByRole('button', { name: 'Retry' }));
    expect(
      await screen.findByText(
        'No other eligible approvers found for this branch'
      )
    ).toBeDefined();

    firstRender.unmount();
    firstRender.queryClient.clear();
    cleanup();
    server.resetHandlers();

    // 2. Populated searchable combobox + Escape close + select + clear
    renderForm();
    const combobox = await screen.findByRole('combobox', {
      name: /Approved by/i,
    });
    await user.click(combobox);
    expect(
      screen.getByRole('option', { name: /Karim Hassan \(Pharmacist ·/i })
    ).toBeDefined();
    expect(
      screen.getByRole('option', { name: /Omar Khaled \(Admin ·/i })
    ).toBeDefined();

    await user.type(combobox, 'Karim');
    expect(screen.queryByRole('option', { name: /Omar Khaled/i })).toBeNull();

    await user.keyboard('{Escape}');
    expect(screen.queryByRole('listbox')).toBeNull();

    await user.click(combobox);
    await user.click(
      screen.getByRole('option', { name: /Karim Hassan \(Pharmacist ·/i })
    );
    expect((combobox as HTMLInputElement).value).toContain('Karim Hassan');

    await user.click(screen.getByRole('button', { name: 'Clear approver' }));
    expect((combobox as HTMLInputElement).value).toBe('');
  });

  it('handles curated Return reason dropdown, OTHER 40-char counter, and custom validation', async () => {
    const user = userEvent.setup();
    renderForm();

    const reasonSelect = await screen.findByLabelText(/Return reason/i);
    await user.selectOptions(reasonSelect, 'OTHER');

    const customInput = screen.getByLabelText(/Custom reason/i);
    expect(screen.getByText('0/40')).toBeDefined();

    await user.click(
      screen.getByRole('button', { name: /Post sales return/i })
    );
    expect(
      await screen.findByText(/Custom reason is required \(1–40 characters\)/i)
    ).toBeDefined();

    await user.type(customInput, 'Seal broken on arrival');
    expect(screen.getByText('22/40')).toBeDefined();
    expect((customInput as HTMLInputElement).maxLength).toBe(40);
  });

  it('toggles Select All / Deselect All with indeterminate state, disables unchecked rows, and submits strict unit-mode payload omitting quantity_base', async () => {
    const user = userEvent.setup();
    const capturedBodies: unknown[] = [];
    server.use(
      http.post('*/api/v1/sales-returns', async ({ request }) => {
        capturedBodies.push(await request.clone().json());
        return HttpResponse.json(
          {
            return_id: '22222222-cccc-4111-8111-000000000099',
            organization_id: '11111111-1111-4111-8111-111111111101',
            branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
            invoice_id: MOCK_SALES_IDS.INVOICE_DT_PAID,
            return_no: 'RET-MED-DT-0099',
            status: 'POSTED',
            reason_code: 'CUSTOMER_EXCHANGE',
            received_by_employee_id: PHARMACIST_MOCK_USER.employee_id,
            approved_by_employee_id: MOCK_SALES_EMPLOYEE_IDS.PHARM_KARIM,
            refund_amount: 138,
            refund_status: 'REFUNDED',
            idempotency_key: 'test-key',
            received_at: '2026-12-08T08:00:00Z',
            return_stock_txn_id: '22222222-dddd-4111-8111-000000000001',
            scrap_out_txn_id: null,
            refund: null,
            lines: [],
          },
          { status: 201 }
        );
      })
    );

    renderForm();

    const selectAll = (await screen.findByRole('checkbox', {
      name: /deselect all|select all/i,
    })) as HTMLInputElement;
    expect(selectAll.checked).toBe(true);
    expect(selectAll.indeterminate).toBe(false);

    const line1Group = screen.getByRole('group', { name: 'Return line 1' });
    const line2Group = screen.getByRole('group', { name: 'Return line 2' });

    // Unit defaults to sold BOX (not TAB) and renders live conversion preview
    const line1Uom = within(line1Group).getByLabelText(
      /Return unit/i
    ) as HTMLSelectElement;
    await waitFor(() => {
      expect(line1Uom.value).toBe(MOCK_PRODUCT_UOM_IDS.AUGMENTIN_BOX);
    });
    expect(
      await screen.findByText(
        'Sold: 2 BOX (28 TAB) · Returning: 1 BOX (= 14 TAB)'
      )
    ).toBeDefined();

    // Switching to STRIP updates live conversion preview
    await user.selectOptions(line1Uom, MOCK_PRODUCT_UOM_IDS.AUGMENTIN_STRIP);
    expect(
      screen.getByText('Sold: 2 BOX (28 TAB) · Returning: 1 STRIP (= 7 TAB)')
    ).toBeDefined();

    // Uncheck line 1 -> indeterminate header checkbox + disabled controls on line 1
    const line1Check = within(line1Group).getByRole('checkbox');
    await user.click(line1Check);
    expect(selectAll.checked).toBe(false);
    expect(selectAll.indeterminate).toBe(true);
    expect(
      (within(line1Group).getByLabelText(/Return unit/i) as HTMLSelectElement)
        .disabled
    ).toBe(true);
    expect(
      (
        within(line1Group).getByLabelText(
          /Return quantity/i
        ) as HTMLInputElement
      ).disabled
    ).toBe(true);
    expect(
      (within(line1Group).getByLabelText(/Disposition/i) as HTMLSelectElement)
        .disabled
    ).toBe(true);

    // Uncheck line 2 -> none selected -> validation error on submit
    const line2Check = within(line2Group).getByRole('checkbox');
    await user.click(line2Check);
    expect(selectAll.checked).toBe(false);
    expect(selectAll.indeterminate).toBe(false);

    await user.selectOptions(
      screen.getByLabelText(/Return reason/i),
      'CUSTOMER_EXCHANGE'
    );
    await user.click(
      screen.getByRole('button', { name: /Post sales return/i })
    );
    expect(
      await screen.findByText('Select at least one return line')
    ).toBeDefined();

    // Select all then uncheck line 2 so only line 1 submits in unit mode
    await user.click(selectAll);
    expect(selectAll.checked).toBe(true);
    await user.click(line2Check);

    const combobox = await screen.findByRole('combobox', {
      name: /Approved by/i,
    });
    await user.click(combobox);
    await user.click(
      screen.getByRole('option', { name: /Karim Hassan \(Pharmacist ·/i })
    );

    await user.click(
      screen.getByRole('button', { name: /Post sales return/i })
    );

    expect(await screen.findByText('Created Return Detail')).toBeDefined();
    expect(capturedBodies).toHaveLength(1);
    const body = capturedBodies[0] as {
      reason_code: string;
      approved_by_employee_id: string | null;
      lines: Array<Record<string, unknown>>;
    };
    expect(body.reason_code).toBe('CUSTOMER_EXCHANGE');
    expect(body.approved_by_employee_id).toBe(
      MOCK_SALES_EMPLOYEE_IDS.PHARM_KARIM
    );
    expect(body.lines).toEqual([
      {
        invoice_line_id: MOCK_SALES_IDS.INVOICE_LINE_DT_2_AUG,
        entered_uom_id: MOCK_PRODUCT_UOM_IDS.AUGMENTIN_STRIP,
        entered_qty: 1,
        disposition: 'RESTOCK',
      },
    ]);
    expect('quantity_base' in (body.lines[0] ?? {})).toBe(false);
  });

  it('retains inactive sold UOM while filtering other inactive UOMs, and picks largest fitting UOM when partially returned', async () => {
    const invoice = getPaidDowntownInvoice();
    // Simulate prior return of 21 TAB leaving 7 TAB (< 14 TAB BOX conversion)
    server.use(
      http.get('*/api/v1/sales-returns', () =>
        HttpResponse.json({
          items: [
            {
              return_id: '22222222-cccc-4111-8111-000000000055',
              branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
              invoice_id: invoice.invoice_id,
              invoice_no: invoice.invoice_no,
              return_no: 'RET-PRIOR-1',
              status: 'POSTED',
              reason_code: 'CUSTOMER_EXCHANGE',
              refund_amount: 100,
              refund_status: 'REFUNDED',
              received_by_employee_id: PHARMACIST_MOCK_USER.employee_id,
              approved_by_employee_id: null,
              received_at: '2026-12-07T10:00:00Z',
            },
          ],
          page: 1,
          page_size: 100,
          total_count: 1,
          next_cursor: null,
        })
      ),
      http.get(
        '*/api/v1/sales-returns/22222222-cccc-4111-8111-000000000055',
        () =>
          HttpResponse.json({
            return_id: '22222222-cccc-4111-8111-000000000055',
            organization_id: invoice.organization_id,
            branch_id: invoice.branch_id,
            invoice_id: invoice.invoice_id,
            invoice_no: invoice.invoice_no,
            return_no: 'RET-PRIOR-1',
            status: 'POSTED',
            reason_code: 'CUSTOMER_EXCHANGE',
            received_by_employee_id: PHARMACIST_MOCK_USER.employee_id,
            received_by_employee_name: 'Sarah Nabil',
            approved_by_employee_id: null,
            approved_by_employee_name: null,
            refund_amount: 100,
            refund_status: 'REFUNDED',
            idempotency_key: 'prior-key',
            received_at: '2026-12-07T10:00:00Z',
            lines: [
              {
                return_line_id: '22222222-eeee-4111-8111-000000000001',
                invoice_line_id: MOCK_SALES_IDS.INVOICE_LINE_DT_2_AUG,
                product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
                product_sku: 'MED-AUG-1000',
                product_name: 'Augmentin 1g Film-Coated Tablets',
                batch_id: '11111111-0000-4111-8111-000000000001',
                batch_number: 'LOT-1',
                destination_location_id: '11111111-0000-4111-8111-000000000002',
                destination_location_code: 'MAIN-SELLABLE',
                quantity_base: 21,
                refund_amount: 100,
                disposition: 'RESTOCK',
              },
            ],
            stock_movements: [],
            refunds: [],
          })
      ),
      http.get(
        `*/api/v1/products/${MOCK_PRODUCT_IDS.AUGMENTIN_1G}/uoms`,
        () => {
          const uoms: ProductUom[] = [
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
              is_active: false, // Inactive sold UOM MUST be retained!
              updated_at: '2026-12-01T00:00:00Z',
            },
            {
              product_uom_id: MOCK_PRODUCT_UOM_IDS.AUGMENTIN_STRIP,
              product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
              uom_code: 'STRIP',
              display_name: 'Strip of 7',
              conversion_to_base: 7,
              sale_unit_price: 70,
              is_base: false,
              is_sellable: true,
              is_purchasable: false,
              is_active: true,
              updated_at: '2026-12-01T00:00:00Z',
            },
            {
              product_uom_id: MOCK_PRODUCT_UOM_IDS.AUGMENTIN_TAB,
              product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
              uom_code: 'TAB',
              display_name: 'Tablet',
              conversion_to_base: 1,
              sale_unit_price: 10.5,
              is_base: true,
              is_sellable: true,
              is_purchasable: false,
              is_active: true,
              updated_at: '2026-12-01T00:00:00Z',
            },
            {
              product_uom_id: '99999999-9999-4111-8111-000000000099',
              product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
              uom_code: 'CARTON',
              display_name: 'Carton of 140',
              conversion_to_base: 140,
              sale_unit_price: 1300,
              is_base: false,
              is_sellable: true,
              is_purchasable: true,
              is_active: false, // Inactive non-sold UOM MUST be filtered out!
              updated_at: '2026-12-01T00:00:00Z',
            },
          ];
          return HttpResponse.json(uoms);
        }
      )
    );

    renderForm(invoice);

    const line1Group = await screen.findByRole('group', {
      name: 'Return line 1',
    });
    const line1Uom = within(line1Group).getByLabelText(
      /Return unit/i
    ) as HTMLSelectElement;

    // Largest allowed UOM <= 7 remaining base units is STRIP (7)
    await waitFor(() => {
      expect(line1Uom.value).toBe(MOCK_PRODUCT_UOM_IDS.AUGMENTIN_STRIP);
    });
    expect(
      screen.getByText(
        'Sold: 2 BOX (28 TAB) · Remaining: 7 TAB · Returning: 1 STRIP (= 7 TAB)'
      )
    ).toBeDefined();

    // Inactive sold BOX retained; inactive CARTON filtered out
    expect(
      within(line1Uom).getByRole('option', {
        name: /BOX \(14 TAB\) · Inactive/i,
      })
    ).toBeDefined();
    expect(
      within(line1Uom).queryByRole('option', { name: /CARTON/i })
    ).toBeNull();
  });

  it('remaps 422 server field errors onto filtered line indices and active custom reason input', async () => {
    const user = userEvent.setup();
    server.use(
      http.post('*/api/v1/sales-returns', () =>
        HttpResponse.json(
          {
            error: {
              code: 'VALIDATION_ERROR',
              message: 'Validation failed.',
              details: [
                {
                  field: 'reason_code',
                  issue: 'Custom reason rejected by policy.',
                },
                {
                  field: 'approved_by_employee_id',
                  issue: 'Approver requires higher clearance.',
                },
                {
                  field: 'lines[0].entered_qty',
                  issue: 'Only 1 bottle eligible for return.',
                },
              ],
              trace_id: 'trace-422-remap',
            },
          },
          { status: 422 }
        )
      )
    );

    renderForm();

    // Choose OTHER custom reason
    await user.selectOptions(
      await screen.findByLabelText(/Return reason/i),
      'OTHER'
    );
    await user.type(screen.getByLabelText(/Custom reason/i), 'Custom test');

    // Uncheck line 1 so line 2 becomes submitted index 0
    const line1Group = screen.getByRole('group', { name: 'Return line 1' });
    const line2Group = screen.getByRole('group', { name: 'Return line 2' });
    await user.click(within(line1Group).getByRole('checkbox'));

    await user.click(
      screen.getByRole('button', { name: /Post sales return/i })
    );

    expect(
      await screen.findByText('Custom reason rejected by policy.')
    ).toBeDefined();
    expect(
      screen.getByText('Approver requires higher clearance.')
    ).toBeDefined();
    expect(
      within(line2Group).getByText('Only 1 bottle eligible for return.')
    ).toBeDefined();
    expect(
      within(line1Group).queryByText('Only 1 bottle eligible for return.')
    ).toBeNull();
  });

  it('shows live Estimated refund total bar and blocks submit while prior returns load', async () => {
    const user = userEvent.setup();
    let releaseReturns: () => void = () => undefined;
    const returnsDeferred = new Promise<void>((resolve) => {
      releaseReturns = resolve;
    });
    server.use(
      http.get('*/api/v1/sales-returns', async () => {
        await returnsDeferred;
        return HttpResponse.json({
          items: [],
          page: 1,
          page_size: 200,
          total_count: 0,
          next_cursor: null,
        });
      })
    );

    const invoice = getPaidDowntownInvoice();
    renderForm(invoice);

    expect(await screen.findByText('Checking prior returns...')).toBeDefined();
    expect(
      screen
        .getByRole('button', { name: /Post sales return/i })
        .hasAttribute('disabled')
    ).toBe(true);
    expect(screen.getByText('Estimated refund total')).toBeDefined();

    releaseReturns();
    await waitFor(() => {
      expect(
        screen
          .getByRole('button', { name: /Post sales return/i })
          .hasAttribute('disabled')
      ).toBe(false);
    });

    const line1Group = screen.getByRole('group', { name: 'Return line 1' });
    await user.click(within(line1Group).getByRole('checkbox'));
    expect(
      screen.getByText(/Proportional estimate across 1 selected line/i)
    ).toBeDefined();
  });
});

/** @vitest-environment jsdom */
import {
  afterAll,
  afterEach,
  beforeAll,
  beforeEach,
  describe,
  expect,
  it,
} from 'vitest';
import { cleanup, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { setupServer } from 'msw/node';
import { MOCK_BRANCH_IDS } from '../../../../mocks/branchHandlers';
import {
  productHandlers,
  resetMockCatalog,
} from '../../../../mocks/productHandlers';
import { resetMockSales, salesHandlers } from '../../../../mocks/salesHandlers';
import {
  inventoryHandlers,
  resetMockInventory,
} from '../../../../mocks/inventoryHandlers';
import { useAuthStore } from '../../../../stores/authStore';
import { useCartStore } from '../../../../stores/cartStore';
import { renderWithProviders } from '../../../../test/renderWithProviders';
import { PosCartPanel } from './PosCartPanel';

const USER_ID = '11111111-4444-4111-8111-000000000001';
const BRANCH_ID = MOCK_BRANCH_IDS.DOWNTOWN;

const server = setupServer(
  ...productHandlers,
  ...inventoryHandlers,
  ...salesHandlers
);

beforeAll(() => server.listen());
beforeEach(() => {
  resetMockCatalog();
  resetMockInventory();
  resetMockSales();
  useCartStore.getState().setScope(USER_ID, BRANCH_ID);
  useCartStore.getState().clearCart();
  useCartStore.getState().addItem({
    productId: '11111111-6666-4111-8111-000000000001',
    productUomId: '11111111-7777-4111-8111-000000000002',
    productName: 'Augmentin 1g Tablet',
    uomName: 'BOX',
    sku: 'AUG-1G-TAB',
    quantity: 1,
    unitPrice: 120,
    taxRate: 0.14,
  });
  useAuthStore.setState({
    activeNode: 'branchLocal',
    isAuthenticated: true,
    isInitializing: false,
    activeBranchId: BRANCH_ID,
    currentUser: {
      user_id: USER_ID,
      employee_id: '11111111-3333-4111-8111-000000000001',
      organization_id: '11111111-1111-4111-8111-000000000001',
      username: 'admin@medcare.test',
      role: 'Admin',
      branch_scope: 'ALL',
      branch_ids: [],
      scopes: ['inventory:read', 'sales:read', 'sales:write'],
      runtime_mode: 'BranchLocal',
    },
  });
});
afterEach(() => {
  server.resetHandlers();
  useCartStore.getState().clearCart();
  useCartStore.getState().setScope(null, null);
  useAuthStore.setState({
    currentUser: null,
    isAuthenticated: false,
    activeBranchId: null,
  });
  cleanup();
});
afterAll(() => server.close());

describe('PosCartPanel double-submit guard (CONC-001)', () => {
  it('sends exactly one POST /sales-orders when Save Draft is double-clicked synchronously', async () => {
    const user = userEvent.setup();
    let postCount = 0;
    let releasePost: (() => void) | undefined;
    const postGate = new Promise<void>((resolve) => {
      releasePost = resolve;
    });

    server.use(
      http.post('*/api/v1/sales-orders', async ({ request }) => {
        postCount += 1;
        await postGate;
        return HttpResponse.json(
          {
            sales_order_id: '11111111-aaaa-4111-8111-000000000099',
            order_no: 'SO-2026-0099',
            organization_id: '11111111-1111-4111-8111-000000000001',
            branch_id: BRANCH_ID,
            channel: 'POS',
            order_status: 'DRAFT',
            created_by_employee_id: '11111111-3333-4111-8111-000000000001',
            created_by_employee_name: 'Omar Khaled',
            currency_code: 'EGP',
            estimated_subtotal: 120,
            estimated_discount_total: 0,
            estimated_tax_total: 16.8,
            estimated_grand_total: 136.8,
            idempotency_key:
              request.headers.get('idempotency-key') ??
              'test-idempotency-key-123456',
            lines: [],
            created_at: '2026-12-22T12:00:00Z',
            completed_at: null,
          },
          { status: 201 }
        );
      })
    );

    renderWithProviders(
      <PosCartPanel
        userId={USER_ID}
        branchId={BRANCH_ID}
        branchLabel="MED-DT"
        currencyCode="EGP"
        buildOrderDetailPath={(id) => `/sales-orders/${id}`}
      />
    );

    const saveDraft = await screen.findByRole('button', {
      name: /save draft/i,
    });
    await waitFor(() => expect(saveDraft.hasAttribute('disabled')).toBe(false));

    // Fire two rapid clicks before React flushes disabled state
    await Promise.all([user.click(saveDraft), user.click(saveDraft)]);
    await waitFor(() => expect(postCount).toBe(1));

    releasePost?.();
    await waitFor(() => expect(useCartStore.getState().items).toHaveLength(0));
    expect(postCount).toBe(1);
  });
});

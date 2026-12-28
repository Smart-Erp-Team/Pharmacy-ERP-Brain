/** @vitest-environment jsdom */
import { cleanup, screen } from '@testing-library/react';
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
  vi,
} from 'vitest';
import { syncApiClientBaseUrl } from '../../../lib/api/client';
import { tokenStorage } from '../../../lib/auth/tokenStorage';
import { toast } from '../../../lib/toast';
import {
  ADMIN_MOCK_USER,
  handlers,
  resetMockAuth,
  resetMockCapabilities,
  setMockCapabilities,
} from '../../../mocks/handlers';
import { MOCK_BRANCH_IDS } from '../../../mocks/salesSeed';
const TEST_PRODUCT_ID = '11111111-4444-4111-8111-000000000001';
import { useAuthStore } from '../../../stores/authStore';
import { renderWithProviders } from '../../../test/renderWithProviders';
import type { InventoryTxn } from '../../../types/api';
import { AdjustmentExistingLotPicker } from './AdjustmentExistingLotPicker';
import { AdjustmentProductPicker } from './AdjustmentProductPicker';
import { BatchAuditTab } from './BatchAuditTab';
import { LedgerTxnDetailModal } from './LedgerTxnDetailModal';
import { StockAdjustmentsTab } from './StockAdjustmentsTab';

const server = setupServer(...handlers);

beforeAll(() => server.listen({ onUnhandledRequest: 'error' }));
afterAll(() => server.close());

beforeEach(async () => {
  server.resetHandlers();
  resetMockAuth();
  resetMockCapabilities();
  toast.dismiss();
  tokenStorage.clearAllNodes();
  tokenStorage.resetActiveNode();
  syncApiClientBaseUrl('branchLocal');
  setMockCapabilities({ stage: 2, runtime_mode: 'BranchLocal' });
  useAuthStore.setState({ activeNode: 'branchLocal' });
  await useAuthStore.getState().login({
    organization_code: 'MEDCARE',
    username: ADMIN_MOCK_USER.username,
    password: 'password123',
  });
});

afterEach(() => {
  server.resetHandlers();
  toast.dismiss();
  cleanup();
  vi.restoreAllMocks();
});

describe('Inventory Error Handling Regressions (CAT-10, CAT-12, CAT-13)', () => {
  it('surfaces 422 barcode details in StockAdjustmentsTab scan bar (CAT-10)', async () => {
    const user = userEvent.setup();
    server.use(
      http.get('*/api/v1/products/resolve-barcode', () =>
        HttpResponse.json(
          {
            error: {
              code: 'VALIDATION_ERROR',
              message: 'One or more validation errors occurred.',
              details: [
                {
                  field: 'code',
                  issue: 'Barcode code cannot exceed 300 characters.',
                },
              ],
              trace_id: 'tr-scan-422',
            },
          },
          { status: 422 }
        )
      )
    );

    renderWithProviders(
      <StockAdjustmentsTab branchId={MOCK_BRANCH_IDS.DOWNTOWN} />
    );

    const barcodeInput = await screen.findByLabelText('Barcode');
    await user.type(barcodeInput, 'OVERLONG-CODE');
    await user.click(screen.getByRole('button', { name: 'Look up' }));

    expect(
      await screen.findByText(/Barcode code cannot exceed 300 characters\./)
    ).toBeDefined();
  });

  it('shows warning alert with supportRef and gated Retry in BatchAuditTab when products lookup fails (CAT-13)', async () => {
    server.use(
      http.get('*/api/v1/products', () =>
        HttpResponse.json(
          {
            error: {
              code: 'INTERNAL_SERVER_ERROR',
              message: 'Catalog service down.',
              details: [],
              trace_id:
                '00-1234abcd000000000000000000000000-1122334455667788-01',
            },
          },
          { status: 500 }
        )
      )
    );

    const { unmount } = renderWithProviders(<BatchAuditTab />);

    expect(
      await screen.findByText('Product details unavailable')
    ).toBeDefined();
    expect(screen.getByText('1234abcd')).toBeDefined();
    expect(screen.getByRole('button', { name: 'Retry' })).toBeDefined();

    unmount();

    server.use(
      http.get('*/api/v1/products', () =>
        HttpResponse.json(
          {
            error: {
              code: 'FORBIDDEN',
              message: 'Permission denied.',
              details: [],
              trace_id: 'tr-prod-403',
            },
          },
          { status: 403 }
        )
      )
    );

    renderWithProviders(<BatchAuditTab />);

    expect(await screen.findByText('Access denied')).toBeDefined();
    expect(screen.queryByRole('button', { name: 'Retry' })).toBeNull();
  });

  it('renders supportRef on 5xx and hides Retry on 403 in AdjustmentExistingLotPicker, AdjustmentProductPicker, and LedgerTxnDetailModal (CAT-12)', async () => {
    const user = userEvent.setup();

    server.use(
      http.get('*/api/v1/inventory/summary', () =>
        HttpResponse.json(
          {
            error: {
              code: 'INTERNAL_SERVER_ERROR',
              message: 'Summary query failed.',
              details: [],
              trace_id:
                '00-aabbccdd000000000000000000000000-1122334455667788-01',
            },
          },
          { status: 500 }
        )
      )
    );

    const { unmount: unmountLot } = renderWithProviders(
      <AdjustmentExistingLotPicker
        branchId={MOCK_BRANCH_IDS.DOWNTOWN}
        productId={TEST_PRODUCT_ID}
        product={undefined}
        uomId=""
        locationId=""
        batchNumber=""
        manufacturedOn=""
        expiresOn=""
        enteredQty=""
        transactionType="ADJUSTMENT_OUT"
        disabled={false}
        onSelectLot={vi.fn()}
      />
    );

    expect(await screen.findByText('Summary query failed.')).toBeDefined();
    expect(screen.getByText('aabbccdd')).toBeDefined();
    expect(screen.getByRole('button', { name: 'Retry' })).toBeDefined();
    unmountLot();

    server.use(
      http.get('*/api/v1/products', () =>
        HttpResponse.json(
          {
            error: {
              code: 'INTERNAL_SERVER_ERROR',
              message: 'Catalog lookup error.',
              details: [],
              trace_id:
                '00-55667788000000000000000000000000-1122334455667788-01',
            },
          },
          { status: 500 }
        )
      )
    );

    const { unmount: unmountPicker } = renderWithProviders(
      <AdjustmentProductPicker
        selectedProduct={undefined}
        disabled={false}
        onSelectProduct={vi.fn()}
      />
    );

    await user.click(screen.getByRole('combobox', { name: 'Medicine' }));
    expect(await screen.findByText('Catalog lookup error.')).toBeDefined();
    expect(screen.getByText('55667788')).toBeDefined();
    expect(screen.getByRole('button', { name: 'Retry' })).toBeDefined();
    unmountPicker();

    const sampleTxn: InventoryTxn = {
      inventory_txn_id: '7d9503b8-1001-4ca5-8a0b-cd4040620002',
      organization_id: '11111111-1111-4111-8111-111111111101',
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
      transaction_no: 'ADJ-2026-0001',
      transaction_type: 'ADJUSTMENT_IN',
      status: 'POSTED',
      reason_code: 'FOUND_UNRECORDED_STOCK',
      note: null,
      idempotency_key: 'idem-1',
      created_by_employee_id: 'emp-1',
      reverses_inventory_txn_id: null,
      posted_at: '2026-12-01T10:00:00Z',
      lines: [],
    };

    server.use(
      http.get('*/api/v1/inventory/transactions', () =>
        HttpResponse.json(
          {
            error: {
              code: 'FORBIDDEN_BRANCH',
              message: 'No branch access.',
              details: [],
              trace_id: 'tr-rev-403',
            },
          },
          { status: 403 }
        )
      )
    );

    renderWithProviders(
      <LedgerTxnDetailModal
        open
        txn={sampleTxn}
        canWriteAdjustments
        lookups={{
          getProductLabel: () => 'Panadol',
          getLocationLabel: () => 'Main',
          getEmployeeLabel: () => 'Admin',
          getUomLabel: () => 'BOX',
        }}
        onClose={vi.fn()}
        onReverseTransaction={vi.fn()}
      />
    );

    expect(await screen.findByText('Branch access restricted')).toBeDefined();
    expect(screen.queryByRole('button', { name: 'Retry check' })).toBeNull();
  });
});

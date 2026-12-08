// @vitest-environment jsdom
import { cleanup, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { setupServer } from 'msw/node';
import { toast } from 'react-toastify';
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
import {
  handlers,
  resetMockAuth,
  resetMockCapabilities,
  resetMockSales,
  setMockCapabilities,
} from '../../../../mocks/handlers';
import {
  MOCK_BRANCH_IDS,
  MOCK_SALES_IDS,
  PHARMACIST_MOCK_USER,
} from '../../../../mocks/salesSeed';
import { useAuthStore } from '../../../../stores/authStore';
import { loginMockSalesUser } from '../../../../test/loginMockSalesUser';
import { renderWithProviders } from '../../../../test/renderWithProviders';
import { createSalesReturn } from '../../api/salesReturnsApi';
import { resolveSalesDatePresetRange } from '../invoices/salesDatePresets';
import { SettleRefundModal } from './SettleRefundModal';

const server = setupServer(...handlers);
const initialAuthState = useAuthStore.getState();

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

async function createDeferredReturn() {
  return createSalesReturn(
    {
      invoice_id: MOCK_SALES_IDS.INVOICE_DT_PAID,
      reason_code: 'DEFERRED_CASH_TEST',
      issue_cash_refund: false,
      lines: [
        {
          invoice_line_id: MOCK_SALES_IDS.INVOICE_LINE_DT_2_AUG,
          quantity_base: 14,
          disposition: 'RESTOCK',
        },
      ],
    },
    { idempotencyKey: `seed-deferred-${crypto.randomUUID()}` }
  );
}

beforeAll(() => server.listen({ onUnhandledRequest: 'error' }));

beforeEach(() => {
  resetMockSales();
  resetMockCapabilities();
  resetMockAuth();
  tokenStorage.clearTokens();
  useAuthStore.setState(initialAuthState, true);
});

afterEach(() => {
  server.resetHandlers();
  tokenStorage.clearTokens();
  useAuthStore.setState(initialAuthState, true);
  cleanup();
  vi.restoreAllMocks();
});

afterAll(() => server.close());

describe('resolveSalesDatePresetRange', () => {
  it('computes UTC Today, Monday-start This Week (including Sunday), This Month, and All Time', () => {
    const wednesday = new Date('2026-12-09T14:30:00.000Z');
    expect(resolveSalesDatePresetRange('TODAY', wednesday)).toEqual({
      fromDate: '2026-12-09',
      toDate: '2026-12-09',
    });
    expect(resolveSalesDatePresetRange('THIS_WEEK', wednesday)).toEqual({
      fromDate: '2026-12-07',
      toDate: '2026-12-09',
    });
    expect(resolveSalesDatePresetRange('THIS_MONTH', wednesday)).toEqual({
      fromDate: '2026-12-01',
      toDate: '2026-12-09',
    });
    expect(resolveSalesDatePresetRange('ALL_TIME', wednesday)).toEqual({
      fromDate: '',
      toDate: '',
    });

    const sunday = new Date('2026-12-13T08:00:00.000Z');
    expect(resolveSalesDatePresetRange('THIS_WEEK', sunday)).toEqual({
      fromDate: '2026-12-07',
      toDate: '2026-12-13',
    });
  });
});

describe('SettleRefundModal', () => {
  it('displays return details, tracks live N/500 note counter, guards double submit, and fires success toast', async () => {
    const user = userEvent.setup();
    const toastSpy = vi.spyOn(toast, 'success');
    await signInBranchLocalPharmacist();
    const created = await createDeferredReturn();

    const gate: { release: (() => void) | null } = { release: null };
    let requestBody: unknown = null;
    server.use(
      http.post('*/api/v1/sales-returns/:id/refund', async ({ request }) => {
        requestBody = await request.clone().json();
        await new Promise<void>((resolve) => {
          gate.release = resolve;
        });
        return undefined;
      })
    );

    const onClose = vi.fn();
    renderWithProviders(
      <SettleRefundModal
        open
        target={{
          returnId: created.return_id,
          returnNo: created.return_no,
          invoiceId: created.invoice_id,
          refundAmount: 138,
          currencyCode: 'EGP',
        }}
        onClose={onClose}
      />
    );

    expect(screen.getByText(created.return_no)).toBeTruthy();
    expect(screen.getByText('CASH')).toBeTruthy();
    expect(screen.getByText('138.00 EGP')).toBeTruthy();
    expect(screen.getByText('0/500')).toBeTruthy();

    const noteInput = screen.getByLabelText(/Settlement note/i);
    await user.type(noteInput, 'Paid at desk 2');
    expect(screen.getByText('14/500')).toBeTruthy();

    const submitBtn = screen.getByRole('button', {
      name: /Confirm Cash Refund/i,
    });
    await user.click(submitBtn);

    await waitFor(() => {
      expect(submitBtn.hasAttribute('disabled')).toBe(true);
    });
    expect(requestBody).toEqual({
      refund_method: 'CASH',
      note: 'Paid at desk 2',
    });

    gate.release?.();

    await waitFor(() => {
      expect(onClose).toHaveBeenCalledTimes(1);
    });
    expect(toastSpy).toHaveBeenCalledWith(
      expect.stringContaining(`Cash refund settled for ${created.return_no}`)
    );
  });

  it('maps 422 field=note errors via setError and resets errors on close', async () => {
    const user = userEvent.setup();
    await signInBranchLocalPharmacist();
    const created = await createDeferredReturn();

    server.use(
      http.post('*/api/v1/sales-returns/:id/refund', () =>
        HttpResponse.json(
          {
            error: {
              code: 'VALIDATION_ERROR',
              message: 'Deferred refund settlement validation failed.',
              details: [
                {
                  field: 'note',
                  issue: 'Note contains unsupported control characters.',
                },
              ],
              trace_id: 'trace-refund-422',
            },
          },
          { status: 422 }
        )
      )
    );

    const onClose = vi.fn();
    const { rerender } = renderWithProviders(
      <SettleRefundModal
        open
        target={{
          returnId: created.return_id,
          returnNo: created.return_no,
          invoiceId: created.invoice_id,
          refundAmount: 0,
          currencyCode: 'EGP',
        }}
        onClose={onClose}
      />
    );

    expect(screen.getByText(/Calculated at settlement \(EGP\)/i)).toBeTruthy();
    await user.type(screen.getByLabelText(/Settlement note/i), 'Bad note');
    await user.click(
      screen.getByRole('button', { name: /Confirm Cash Refund/i })
    );

    expect(
      await screen.findByText(/Note contains unsupported control characters/i)
    ).toBeTruthy();

    await user.click(screen.getByRole('button', { name: /Cancel/i }));
    expect(onClose).toHaveBeenCalledTimes(1);

    rerender(
      <SettleRefundModal
        open
        target={{
          returnId: created.return_id,
          returnNo: created.return_no,
          invoiceId: created.invoice_id,
          refundAmount: 0,
          currencyCode: 'EGP',
        }}
        onClose={onClose}
      />
    );
    expect(
      screen.queryByText(/Note contains unsupported control characters/i)
    ).toBeNull();
    expect(screen.getByText('0/500')).toBeTruthy();
  });

  it('displays 409 INVALID_STATE_TRANSITION with trace_id in Alert', async () => {
    const user = userEvent.setup();
    await signInBranchLocalPharmacist();

    server.use(
      http.post('*/api/v1/sales-returns/:id/refund', () =>
        HttpResponse.json(
          {
            error: {
              code: 'INVALID_STATE_TRANSITION',
              message:
                'Deferred refund settlement is only allowed for POSTED returns with NOT_REFUNDED status.',
              details: [],
              trace_id: 'trace-refund-409',
            },
          },
          { status: 409 }
        )
      )
    );

    renderWithProviders(
      <SettleRefundModal
        open
        target={{
          returnId: MOCK_SALES_IDS.RETURN_DT_RESTOCK,
          returnNo: 'RET-MED-DT-0001',
          invoiceId: MOCK_SALES_IDS.INVOICE_DT_PARTIAL_RETURN,
          refundAmount: 138,
          currencyCode: 'EGP',
        }}
        onClose={vi.fn()}
      />
    );

    await user.click(
      screen.getByRole('button', { name: /Confirm Cash Refund/i })
    );

    expect(
      await screen.findByText(/only allowed for POSTED returns/i)
    ).toBeTruthy();
    expect(screen.getByText(/trace-refund-409/i)).toBeTruthy();
  });
});

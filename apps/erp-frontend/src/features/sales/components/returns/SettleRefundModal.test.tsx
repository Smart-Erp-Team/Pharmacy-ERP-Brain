// @vitest-environment jsdom
import { cleanup, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { AxiosError } from 'axios';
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
import { apiClient } from '../../../../lib/api/client';
import { posSessionStorage } from '../../../../lib/api/posSessionStorage';
import { refundAttemptScope } from '../../hooks/useSalesReturns';
import { buildSettleTargetFromDetail } from '../../schemas/settleRefundSchema';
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
import {
  getSalesReturnById,
  createSalesReturn,
} from '../../api/salesReturnsApi';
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
  posSessionStorage.clearAllPosSessionStorage();
  tokenStorage.clearTokens();
  useAuthStore.setState(initialAuthState, true);
  cleanup();
  vi.restoreAllMocks();
});

afterAll(() => server.close());

describe('resolveSalesDatePresetRange', () => {
  it('caps quick presets at the device date across UTC week and month rollovers', () => {
    // Monday in UTC, still Sunday on the device.
    const now = new Date('2026-06-01T00:30:00Z');
    vi.spyOn(now, 'getFullYear').mockReturnValue(2026);
    vi.spyOn(now, 'getMonth').mockReturnValue(4);
    vi.spyOn(now, 'getDate').mockReturnValue(31);
    for (const [preset, fromDate] of [
      ['TODAY', '2026-05-31'],
      ['THIS_WEEK', '2026-05-25'],
      ['THIS_MONTH', '2026-05-01'],
    ] as const) {
      expect(resolveSalesDatePresetRange(preset, now)).toEqual({
        fromDate,
        toDate: '2026-05-31',
      });
    }
  });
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
          branchId: MOCK_BRANCH_IDS.DOWNTOWN,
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
    expect(screen.getByText('Cash')).toBeTruthy();
    expect(screen.getByText('EGP 138.00')).toBeTruthy();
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

  it.each([
    'timeout',
    'unexpected 202',
    'missing receipt',
    'unrelated receipt',
  ])(
    'recovers a committed disbursement after %s and a modal remount',
    async (failure) => {
      await signInBranchLocalPharmacist();
      const created = await createDeferredReturn();
      const target = buildSettleTargetFromDetail(created);
      const scope = refundAttemptScope(created.branch_id, created.return_id);
      const keys: string[] = [];
      const interceptor = apiClient.interceptors.response.use((response) => {
        if (response.config.url?.endsWith('/refund')) {
          keys.push(
            String(response.config.headers.get('Idempotency-Key') ?? '')
          );
          if (keys.length === 1) {
            if (failure === 'timeout')
              throw new AxiosError(
                'Response timeout after commit',
                'ECONNABORTED'
              );
            if (failure === 'unexpected 202')
              return { ...response, status: 202 };
            const data: unknown = response.data;
            if (
              !data ||
              typeof data !== 'object' ||
              !('refund' in data) ||
              !data.refund ||
              typeof data.refund !== 'object'
            )
              throw new Error('Expected a refund');
            const refund =
              failure === 'missing receipt'
                ? null
                : { ...data.refund, idempotency_key: 'another-attempt' };
            return { ...response, data: { ...data, refund } };
          }
        }
        return response;
      });
      try {
        const user = userEvent.setup();
        const onClose = vi.fn();
        const modal = (
          <SettleRefundModal open target={target} onClose={onClose} />
        );
        const first = renderWithProviders(modal);
        await user.type(screen.getByLabelText(/Settlement note/i), 'Desk 2');
        const submit = () =>
          user.click(
            screen.getByRole('button', { name: 'Confirm Cash Refund' })
          );
        await submit();
        await screen.findByText('Settlement unconfirmed');
        await waitFor(() =>
          expect(document.activeElement).toBe(
            screen.getByLabelText('Settlement note (optional)')
          )
        );
        expect(onClose).not.toHaveBeenCalled();
        const committed = await getSalesReturnById(created.return_id);
        expect(committed.refunds).toHaveLength(1);
        expect(keys[0]).toBeTruthy();
        expect(posSessionStorage.getPendingAttempt(scope)?.idempotencyKey).toBe(
          keys[0]
        );
        first.unmount();
        renderWithProviders(modal);
        expect(
          screen.getByDisplayValue('Desk 2').hasAttribute('readonly')
        ).toBe(true);
        await submit();
        await waitFor(() => expect(onClose).toHaveBeenCalledTimes(1));
        expect(keys).toEqual([keys[0], keys[0]]);
        expect((await getSalesReturnById(created.return_id)).refunds).toEqual(
          committed.refunds
        );
        expect(posSessionStorage.getPendingAttempt(scope)).toBeNull();
      } finally {
        apiClient.interceptors.response.eject(interceptor);
      }
    }
  );

  it.each(['{', '{}'])(
    'does not replace unreadable refund recovery data (%s)',
    async (raw) => {
      await signInBranchLocalPharmacist();
      const target = buildSettleTargetFromDetail(await createDeferredReturn());
      const scope = refundAttemptScope(target.branchId, target.returnId);
      posSessionStorage.setPendingAttempt(
        { ...scope, signature: 'original' },
        'saved-refund-key'
      );
      const key = Object.keys(sessionStorage).find((k) =>
        k.endsWith(target.returnId)
      );
      if (!key) throw new Error('Expected a stored refund attempt');
      sessionStorage.setItem(key, raw);
      const post = vi.spyOn(apiClient, 'post');
      const user = userEvent.setup();
      renderWithProviders(
        <SettleRefundModal open target={target} onClose={vi.fn()} />
      );
      await user.click(
        screen.getByRole('button', { name: 'Confirm Cash Refund' })
      );
      await screen.findByText(/verify the existing refund/i);
      expect(post).not.toHaveBeenCalled();
      expect(sessionStorage.getItem(key)).toBe(raw);
    }
  );

  it('does not send money when the attempt cannot be saved for recovery', async () => {
    await signInBranchLocalPharmacist();
    const target = buildSettleTargetFromDetail(await createDeferredReturn());
    const post = vi.spyOn(apiClient, 'post');
    const onClose = vi.fn();
    const user = userEvent.setup();
    renderWithProviders(
      <SettleRefundModal open target={target} onClose={onClose} />
    );
    const write = vi
      .spyOn(Storage.prototype, 'setItem')
      .mockImplementation(() => {
        throw new DOMException('Full', 'QuotaExceededError');
      });
    await user.click(
      screen.getByRole('button', { name: 'Confirm Cash Refund' })
    );
    await screen.findByText(/cannot save the refund attempt/i);
    expect(post).not.toHaveBeenCalled();
    expect(onClose).not.toHaveBeenCalled();
    write.mockRestore();
    await user.click(
      screen.getByRole('button', { name: 'Confirm Cash Refund' })
    );
    await waitFor(() => expect(onClose).toHaveBeenCalledTimes(1));
    expect(post).toHaveBeenCalledTimes(1);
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
          branchId: MOCK_BRANCH_IDS.DOWNTOWN,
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
          branchId: MOCK_BRANCH_IDS.DOWNTOWN,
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

  it('displays 409 INVALID_STATE_TRANSITION without a trace in Alert', async () => {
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
          branchId: MOCK_BRANCH_IDS.DOWNTOWN,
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
    expect(screen.queryByText(/trace-refund-409|Support ref:/i)).toBeNull();
  });
});

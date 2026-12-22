// @vitest-environment jsdom
import { describe, expect, it, vi } from 'vitest';
import { ApiClientError } from '../../../lib/api/client';
import type { PosPendingAttemptRecord } from '../../../lib/api/posSessionStorage';
import {
  extractCheckoutLineIndex,
  mapCheckoutApiError,
  mapCheckoutFormField,
} from './checkoutErrorMapper';
import {
  quickCashAmounts,
  resolvePendingCheckout,
  calculateChangePreview,
  createCashCheckoutSchema,
  doesPayloadMatchPendingAttempt,
  hasAtMostTwoDecimals,
  isEditableKeyboardTarget,
  parsePendingCheckoutSignature,
  parseValidTwoDecimalCash,
  toCompleteSalesOrderPayload,
} from './checkoutSchema';

describe('checkoutSchema & cent-rounding helpers', () => {
  it('computes 2dp cent-rounded UI change previews without IEEE-754 drift', () => {
    expect(calculateChangePreview(400, 336)).toBe(64);
    expect(calculateChangePreview(336, 336)).toBe(0);
    expect(calculateChangePreview(100, 33.33)).toBe(66.67);
    expect(calculateChangePreview(10.05, 9.95)).toBe(0.1);
    expect(calculateChangePreview(Number.NaN, 336)).toBe(0);
    expect(parseValidTwoDecimalCash('131072.02')).toBe(131072.02);
    expect(parseValidTwoDecimalCash('900719925474099.99')).toBeNull();
    expect(hasAtMostTwoDecimals(400.25)).toBe(true);
    expect(hasAtMostTwoDecimals(400.125)).toBe(false);
    expect(parseValidTwoDecimalCash('400.5')).toBe(400.5);
    expect(parseValidTwoDecimalCash('400.100')).toBeNull();
  });

  it('validates full CASH settlement (>= grandTotal, positive, <= 2 decimals) and builds strict CompleteSalesOrderRequest payloads', () => {
    const schema = createCashCheckoutSchema(336);

    const validOverpaid = schema.safeParse({ paid_amount: '400', note: '' });
    expect(validOverpaid.success).toBe(true);
    if (validOverpaid.success) {
      expect(toCompleteSalesOrderPayload(validOverpaid.data)).toEqual({
        method: 'CASH',
        cash_tendered_amount: 400,
      });
    }

    const validExactWithNote = schema.safeParse({
      paid_amount: ' 336.00 ',
      note: '  Exact cash at counter  ',
    });
    expect(validExactWithNote.success).toBe(true);
    if (validExactWithNote.success) {
      expect(toCompleteSalesOrderPayload(validExactWithNote.data)).toEqual({
        method: 'CASH',
        cash_tendered_amount: 336,
        note: 'Exact cash at counter',
      });
    }

    // Rejects underpayment (< grandTotal)
    expect(
      schema.safeParse({ paid_amount: '900719925474099.99', note: '' }).success
    ).toBe(false);
    const underpaid = schema.safeParse({ paid_amount: '335.99', note: '' });
    expect(underpaid.success).toBe(false);
    if (!underpaid.success) {
      expect(underpaid.error.issues[0]?.message).toMatch(/at least 336\.00/i);
    }

    // Rejects > 2 decimal places (including trailing third decimal digit)
    const threeDecimals = schema.safeParse({
      paid_amount: '400.125',
      note: '',
    });
    expect(threeDecimals.success).toBe(false);
    if (!threeDecimals.success) {
      expect(threeDecimals.error.issues[0]?.message).toMatch(
        /at most 2 decimal places/i
      );
    }

    const trailingZeroThirdDecimal = schema.safeParse({
      paid_amount: '400.100',
      note: '',
    });
    expect(trailingZeroThirdDecimal.success).toBe(false);

    // Rejects empty, zero, negative, and non-numeric strings
    expect(schema.safeParse({ paid_amount: '', note: '' }).success).toBe(false);
    expect(schema.safeParse({ paid_amount: '0', note: '' }).success).toBe(
      false
    );
    expect(schema.safeParse({ paid_amount: '-400', note: '' }).success).toBe(
      false
    );
    expect(schema.safeParse({ paid_amount: 'abc', note: '' }).success).toBe(
      false
    );
  });

  it('parses pending Idempotency-Key attempt signatures and matches payloads across key orderings', () => {
    const record: PosPendingAttemptRecord = {
      idempotencyKey: 'pending-checkout-key-0001',
      signature: JSON.stringify({ cash_tendered_amount: 400, method: 'CASH' }),
      branchId: 'branch-1',
      operation: 'sales-orders:complete',
      entityId: 'order-1',
      createdAt: '2026-12-02T10:00:00Z',
    };

    expect(parsePendingCheckoutSignature(record.signature)).toEqual({
      method: 'CASH',
      cash_tendered_amount: 400,
    });
    expect(
      doesPayloadMatchPendingAttempt(
        { method: 'CASH', cash_tendered_amount: 400 },
        record
      )
    ).toBe(true);
    expect(
      doesPayloadMatchPendingAttempt(
        { method: 'CASH', cash_tendered_amount: 350 },
        record
      )
    ).toBe(false);
    expect(parsePendingCheckoutSignature('not-json')).toBeNull();
    expect(
      parsePendingCheckoutSignature(JSON.stringify({ cash_tendered_amount: 0 }))
    ).toBeNull();
  });

  it('identifies editable DOM targets so F2 ignores inputs, textareas, selects, and contentEditable', () => {
    const input = document.createElement('input');
    const textarea = document.createElement('textarea');
    const select = document.createElement('select');
    const editableDiv = document.createElement('div');
    editableDiv.setAttribute('contenteditable', 'true');
    const nestedSpan = document.createElement('span');
    editableDiv.appendChild(nestedSpan);
    const button = document.createElement('button');

    expect(isEditableKeyboardTarget(input)).toBe(true);
    expect(isEditableKeyboardTarget(textarea)).toBe(true);
    expect(isEditableKeyboardTarget(select)).toBe(true);
    expect(isEditableKeyboardTarget(editableDiv)).toBe(true);
    expect(isEditableKeyboardTarget(nestedSpan)).toBe(true);
    expect(isEditableKeyboardTarget(button)).toBe(false);
    expect(isEditableKeyboardTarget(null)).toBe(false);
  });
});

describe('checkoutErrorMapper', () => {
  it('parses ALL 409 OUT_OF_STOCK lines[i].* details into lineErrors and triggers order refetch', () => {
    expect(extractCheckoutLineIndex('lines[0].quantity')).toBe(0);
    expect(extractCheckoutLineIndex('lines[2].entered_qty')).toBe(2);
    expect(extractCheckoutLineIndex('lines.1.quantity')).toBe(1);
    expect(extractCheckoutLineIndex('cash_tendered_amount')).toBeNull();

    const outOfStockError = new ApiClientError(
      {
        code: 'OUT_OF_STOCK',
        message: 'Insufficient sellable stock to complete checkout.',
        trace_id: 'trace-oos-409',
        details: [
          {
            field: 'lines[0].quantity',
            issue: 'Requested 14, available 5 for MED-AUG-1000.',
          },
          {
            field: 'lines[1].quantity',
            issue: 'Requested 2, available 0 for MED-VIT-D3.',
          },
        ],
      },
      409
    );

    const mapped = mapCheckoutApiError(outOfStockError);
    expect(mapped.isOutOfStock).toBe(true);
    expect(mapped.shouldRefetchOrder).toBe(true);
    expect(mapped.lineErrors.size).toBe(2);
    expect(mapped.lineErrors.get(0)).toContain('MED-AUG-1000');
    expect(mapped.lineErrors.get(1)).toContain('MED-VIT-D3');
    expect(mapped.bannerMessage).toBe(
      'Insufficient sellable stock to complete checkout.'
    );
    expect(mapped.supportRef).toBeUndefined();
  });

  it('maps 422 field errors (cash_tendered_amount / paid_amount), 409 INVALID_STATE_TRANSITION, 403, 404, and 5xx/network errors', () => {
    expect(mapCheckoutFormField('cash_tendered_amount')).toBe('paid_amount');
    expect(mapCheckoutFormField('paid_amount')).toBe('paid_amount');
    expect(mapCheckoutFormField('note')).toBe('note');

    const setError = vi.fn();
    const validation422 = new ApiClientError(
      {
        code: 'VALIDATION_ERROR',
        message: 'Checkout validation failed.',
        trace_id: 'trace-422',
        details: [
          {
            field: 'cash_tendered_amount',
            issue: 'Full cash payment is required.',
          },
        ],
      },
      422
    );

    const mapped422 = mapCheckoutApiError(validation422, setError);
    expect(setError).toHaveBeenCalledWith('paid_amount', {
      type: 'server',
      message: 'Full cash payment is required.',
    });
    expect(mapped422.bannerMessage).toBeNull();

    const invalidState409 = new ApiClientError(
      {
        code: 'INVALID_STATE_TRANSITION',
        message: 'Cannot complete a CANCELLED sales order.',
        trace_id: 'trace-state-409',
        details: [],
      },
      409
    );
    const mapped409 = mapCheckoutApiError(invalidState409);
    expect(mapped409.bannerTitle).toBe('Order state changed');
    expect(mapped409.shouldRefetchOrder).toBe(true);
    expect(mapped409.bannerMessage).toBe(
      'Cannot complete a CANCELLED sales order.'
    );

    const forbidden403 = new ApiClientError(
      {
        code: 'FORBIDDEN_BRANCH',
        message: 'Not authorized for branch.',
        trace_id: 'trace-403',
        details: [],
      },
      403
    );
    expect(mapCheckoutApiError(forbidden403).bannerTitle).toBe(
      'Branch access restricted'
    );

    const notFound404 = new ApiClientError(
      {
        code: 'NOT_FOUND',
        message: 'Order not found.',
        trace_id: 'trace-404',
        details: [],
      },
      404
    );
    expect(mapCheckoutApiError(notFound404).bannerTitle).toBe(
      'Sales order not available for checkout'
    );

    const server500 = new ApiClientError(
      {
        code: 'INTERNAL_SERVER_ERROR',
        message: 'Database timeout.',
        trace_id: 'trace-500-xyz',
        details: [],
      },
      500
    );
    expect(mapCheckoutApiError(server500).supportRef).toBe('trace-500-xyz');
    expect(mapCheckoutApiError(server500).bannerMessage).toBe(
      'Database timeout.'
    );

    const networkErr = mapCheckoutApiError(new Error('Network Error'));
    expect(networkErr.bannerTitle).toBe('Network or connection error');
    expect(networkErr.bannerMessage).toBe('Network Error');
  });
});

it('keeps a semantically matching replay key and rejects an unreadable pending payment', () => {
  const payload = {
    method: 'CASH',
    cash_tendered_amount: 300,
    note: 'original',
  } as const;
  const pending: PosPendingAttemptRecord = {
    branchId: 'branch',
    operation: 'sales-orders:complete',
    entityId: 'order',
    createdAt: '2026-12-16T12:00:00Z',
    idempotencyKey: 'existing',
    signature: JSON.stringify({
      note: 'original',
      method: 'CASH',
      cash_tendered_amount: 300,
    }),
  };
  expect(resolvePendingCheckout(payload, pending)).toEqual({
    explicitKey: 'existing',
  });
  expect(
    resolvePendingCheckout(payload, { ...pending, signature: 'broken' })
      .conflict?.message
  ).toMatch(/cannot be read/);
  expect(resolvePendingCheckout(payload, null)).toEqual({});
});

it('generates up to four unique higher EGP tender amounts, never a default 500 note', () => {
  expect(quickCashAmounts(9.99, 'EGP')).toEqual([10, 20, 50, 100]);
  expect(quickCashAmounts(10, 'EGP')).toEqual([20, 50, 100, 200]);
  expect(quickCashAmounts(20, 'EGP')).toEqual([30, 50, 100, 200]);
  expect(quickCashAmounts(49.99, 'EGP')).toEqual([50, 100, 200]);
  expect(quickCashAmounts(100, 'EGP')).toEqual([110, 200]);
  expect(quickCashAmounts(200, 'EGP')).toEqual([210]);
  expect(quickCashAmounts(336, 'EGP')).toEqual([340]);
  expect(quickCashAmounts(20, 'SAR')).toEqual([30, 50, 100, 200]);
  expect(quickCashAmounts(20, '   ')).toEqual([]);
  for (const value of [0, -1, NaN, Infinity])
    expect(quickCashAmounts(value, 'EGP')).toEqual([]);
});

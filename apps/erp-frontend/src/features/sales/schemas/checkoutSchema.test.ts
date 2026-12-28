// @vitest-environment jsdom
import { describe, expect, it, vi } from 'vitest';
import { ApiClientError } from '../../../lib/api/client';
import {
  posSessionStorage,
  type PosPendingAttemptRecord,
} from '../../../lib/api/posSessionStorage';
import {
  buildCheckoutShortageEntries,
  extractCheckoutLineIndex,
  mapCheckoutApiError,
  mapCheckoutFormField,
  sanitizeLineShortageIssue,
} from './checkoutErrorMapper';
import { applySalesOrderLinesApiError } from './salesOrderErrorMapper';
import {
  CHECKOUT_NOTE_OTHER,
  CHECKOUT_NOTE_PRESETS,
  buildDefaultCheckoutFormValues,
  clearExplicitAttemptIfDefinitiveError,
  noteToCheckoutFormFields,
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

    const validOverpaid = schema.safeParse({
      paid_amount: '400',
      note_choice: '',
      note: '',
    });
    expect(validOverpaid.success).toBe(true);
    if (validOverpaid.success) {
      expect(toCompleteSalesOrderPayload(validOverpaid.data)).toEqual({
        method: 'CASH',
        cash_tendered_amount: 400,
      });
    }

    const validExactWithPreset = schema.safeParse({
      paid_amount: '336.00',
      note_choice: CHECKOUT_NOTE_PRESETS[0],
      note: 'ignored custom text',
    });
    expect(validExactWithPreset.success).toBe(true);
    if (validExactWithPreset.success) {
      expect(toCompleteSalesOrderPayload(validExactWithPreset.data)).toEqual({
        method: 'CASH',
        cash_tendered_amount: 336,
        note: 'Exact cash received',
      });
    }

    const validExactWithNote = schema.safeParse({
      paid_amount: ' 336.00 ',
      note_choice: CHECKOUT_NOTE_OTHER,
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

    // OTHER with blank custom remark omits note (never submits literal "OTHER")
    const validOtherBlank = schema.safeParse({
      paid_amount: '336.00',
      note_choice: CHECKOUT_NOTE_OTHER,
      note: '   ',
    });
    expect(validOtherBlank.success).toBe(true);
    if (validOtherBlank.success) {
      expect(toCompleteSalesOrderPayload(validOtherBlank.data)).toEqual({
        method: 'CASH',
        cash_tendered_amount: 336,
      });
    }

    expect(noteToCheckoutFormFields(undefined)).toEqual({
      note_choice: '',
      note: '',
    });
    expect(noteToCheckoutFormFields('Exact cash received')).toEqual({
      note_choice: 'Exact cash received',
      note: '',
    });
    expect(noteToCheckoutFormFields('Custom cashier remark')).toEqual({
      note_choice: CHECKOUT_NOTE_OTHER,
      note: 'Custom cashier remark',
    });
    expect(
      buildDefaultCheckoutFormValues({
        idempotencyKey: 'k',
        signature: JSON.stringify({
          method: 'CASH',
          cash_tendered_amount: 336,
          note: 'Home delivery cash collection',
        }),
        branchId: 'b1',
        operation: 'sales-orders:complete',
        entityId: 'o1',
        createdAt: '2026-12-22T10:00:00Z',
      })
    ).toEqual({
      paid_amount: '336.00',
      note_choice: 'Home delivery cash collection',
      note: '',
    });
    expect(buildDefaultCheckoutFormValues(null, 336)).toEqual({
      paid_amount: '336.00',
      note_choice: '',
      note: '',
    });

    // Rejects underpayment (< grandTotal)
    expect(
      schema.safeParse({
        paid_amount: '900719925474099.99',
        note_choice: '',
        note: '',
      }).success
    ).toBe(false);
    const underpaid = schema.safeParse({
      paid_amount: '335.99',
      note_choice: '',
      note: '',
    });
    expect(underpaid.success).toBe(false);
    if (!underpaid.success) {
      expect(underpaid.error.issues[0]?.message).toMatch(/at least 336\.00/i);
    }

    // Rejects > 2 decimal places (including trailing third decimal digit)
    const threeDecimals = schema.safeParse({
      paid_amount: '400.125',
      note_choice: '',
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
      note_choice: '',
      note: '',
    });
    expect(trailingZeroThirdDecimal.success).toBe(false);

    // Rejects empty, zero, negative, and non-numeric strings
    expect(
      schema.safeParse({ paid_amount: '', note_choice: '', note: '' }).success
    ).toBe(false);
    expect(
      schema.safeParse({ paid_amount: '0', note_choice: '', note: '' }).success
    ).toBe(false);
    expect(
      schema.safeParse({ paid_amount: '-400', note_choice: '', note: '' })
        .success
    ).toBe(false);
    expect(
      schema.safeParse({ paid_amount: 'abc', note_choice: '', note: '' })
        .success
    ).toBe(false);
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
    expect(mapCheckoutFormField('note', false)).toBe('note_choice');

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

  it('strips raw product UUIDs and trace markers from backend OUT_OF_STOCK line shortages', () => {
    const productUuid = '11111111-2222-3333-4444-555555555555';
    const orderLines = [
      {
        order_line_id: 'ol-1',
        product_id: productUuid,
        product_sku: 'MED-AUG-1000',
        product_name: 'Augmentin 1g',
        product_uom_id: 'uom-1',
        uom_code: 'BOX',
        entered_qty: 1,
        conversion_snapshot: 14,
        quantity_base: 14,
        unit_price_snapshot: 100,
        discount_amount: 0,
        tax_rate_snapshot: 0,
        tax_amount_snapshot: 0,
        line_total: 100,
      },
    ];
    const sanitized = sanitizeLineShortageIssue(
      `Requested 14 base units for product ${productUuid}; only 5 eligible sellable base units available. (Trace: abc-123)`,
      orderLines[0],
      0
    );
    expect(sanitized).toBe(
      'Requested 14, available 5 base units for Augmentin 1g (MED-AUG-1000).'
    );
    expect(sanitized).not.toContain(productUuid);
    expect(sanitized).not.toContain('Trace:');

    const entries = buildCheckoutShortageEntries(
      new Map([[0, sanitized]]),
      orderLines
    );
    expect(entries).toEqual([
      {
        index: 0,
        label: 'Augmentin 1g (MED-AUG-1000)',
        detail:
          'Requested 14, available 5 base units for Augmentin 1g (MED-AUG-1000).',
      },
    ]);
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

it('suggests realistic Egyptian wallet tender amounts without awkward stacked small bills', () => {
  expect(quickCashAmounts(5)).toEqual([10, 20, 50, 100]);
  expect(quickCashAmounts(12)).toEqual([20, 50, 100, 200]);
  expect(quickCashAmounts(17)).toEqual([20, 50, 100, 200]);
  expect(quickCashAmounts(20)).toEqual([50, 100, 200]);
  expect(quickCashAmounts(28)).toEqual([30, 50, 100, 200]);
  expect(quickCashAmounts(30)).toEqual([50, 100, 200]);
  expect(quickCashAmounts(38)).toEqual([50, 100, 200]);
  expect(quickCashAmounts(43)).toEqual([50, 100, 200]);
  expect(quickCashAmounts(50)).toEqual([100, 200]);
  expect(quickCashAmounts(65)).toEqual([70, 100, 200]);
  expect(quickCashAmounts(88)).toEqual([100, 200]);
  expect(quickCashAmounts(100)).toEqual([200]);
  expect(quickCashAmounts(128)).toEqual([130, 150, 200]);
  expect(quickCashAmounts(138)).toEqual([150, 200]);
  expect(quickCashAmounts(150)).toEqual([200]);
  expect(quickCashAmounts(185)).toEqual([200]);
  expect(quickCashAmounts(200)).toEqual([]);
  expect(quickCashAmounts(215)).toEqual([220, 250, 300, 400]);
  expect(quickCashAmounts(228)).toEqual([230, 250, 300, 400]);
  expect(quickCashAmounts(250)).toEqual([300, 400]);
  expect(quickCashAmounts(300)).toEqual([400]);
  expect(quickCashAmounts(400)).toEqual([]);
  expect(quickCashAmounts(9.99, 'EGP')).toEqual([10, 20, 50, 100]);
  expect(quickCashAmounts(49.99, 'EGP')).toEqual([50, 100, 200]);
  expect(quickCashAmounts(336, 'EGP')).toEqual([350, 400]);
  expect(quickCashAmounts(20, '   ')).toEqual([]);
  for (const value of [0, -1, NaN, Infinity])
    expect(quickCashAmounts(value, 'EGP')).toEqual([]);
});

it('surfaces unmapped error.details[].issue strings in salesOrderErrorMapper and checkoutErrorMapper', () => {
  const err = new ApiClientError(
    {
      code: 'VALIDATION_ERROR',
      message: 'One or more validation errors occurred.',
      details: [
        { field: 'branch_id', issue: 'Branch is currently suspended.' },
        { field: '', issue: 'Terminal shift is closed.' },
      ],
      trace_id: 'trace-unmapped-422',
    },
    422
  );

  const checkoutMapped = mapCheckoutApiError(err, vi.fn());
  expect(checkoutMapped.bannerMessage).toContain(
    'Branch is currently suspended.'
  );
  expect(checkoutMapped.bannerMessage).toContain('Terminal shift is closed.');

  const linesMessage = applySalesOrderLinesApiError(err, vi.fn());
  expect(linesMessage).toContain('Branch is currently suspended.');
  expect(linesMessage).toContain('Terminal shift is closed.');
});

it('handles Cloud runtime-mode 404, IDEMPOTENCY_MISMATCH title, and replay attempt preservation (SAL-11, SAL-12)', () => {
  const runtime404 = new ApiClientError(
    {
      code: 'NOT_FOUND',
      message:
        'Branch-local inventory and sales mutations are forbidden on the Cloud runtime.',
    },
    404
  );
  const mappedRuntime = mapCheckoutApiError(runtime404);
  expect(mappedRuntime.bannerTitle).toBe('Branch terminal required');
  expect(mappedRuntime.bannerMessage).toMatch(
    /Branch Terminal \(BranchLocal\)/i
  );
  expect(mappedRuntime.bannerMessage).not.toMatch(/Cloud runtime/i);

  const idempotency409 = new ApiClientError(
    {
      code: 'IDEMPOTENCY_MISMATCH',
      message: 'Idempotency key mismatch.',
    },
    409
  );
  const mappedMismatch = mapCheckoutApiError(idempotency409);
  expect(mappedMismatch.bannerTitle).toBe('Payment details changed');
  expect(mappedMismatch.bannerMessage).toMatch(/Restore the original amount/i);

  const scope = {
    branchId: 'branch-1',
    operation: 'sales-orders:complete',
    entityId: 'order-1',
  };
  posSessionStorage.clearAllPosSessionStorage();
  posSessionStorage.setPendingAttempt(
    { ...scope, signature: '{"method":"CASH","cash_tendered_amount":100}' },
    'replay-key-1'
  );

  // Replay 403, 404, and 409 IDEMPOTENCY_MISMATCH must NOT clear the stored attempt
  clearExplicitAttemptIfDefinitiveError(scope, 'replay-key-1', idempotency409);
  clearExplicitAttemptIfDefinitiveError(scope, 'replay-key-1', runtime404);
  clearExplicitAttemptIfDefinitiveError(
    scope,
    'replay-key-1',
    new ApiClientError({ code: 'FORBIDDEN', message: 'Forbidden.' }, 403)
  );
  expect(posSessionStorage.getPendingAttempt(scope)?.idempotencyKey).toBe(
    'replay-key-1'
  );

  // Definitive 409 OUT_OF_STOCK clears it
  clearExplicitAttemptIfDefinitiveError(
    scope,
    'replay-key-1',
    new ApiClientError({ code: 'OUT_OF_STOCK', message: 'Shortage.' }, 409)
  );
  expect(posSessionStorage.getPendingAttempt(scope)).toBeNull();
});

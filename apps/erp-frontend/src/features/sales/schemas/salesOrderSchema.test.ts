// @vitest-environment jsdom
import { describe, expect, it, vi } from 'vitest';
import type { UseFormSetError } from 'react-hook-form';
import { ApiClientError } from '../../../lib/api/client';
import type { ProductUom, SalesOrder } from '../../../types/api';
import {
  applyCancelOrderApiError,
  applySalesOrderLinesApiError,
  formatSalesOrderMutationErrorFeedback,
  formatSalesOrderQueryError,
} from './salesOrderErrorMapper';
import {
  CANCEL_REASON_MAX_LENGTH,
  MAX_ORDER_LINES,
  CANCEL_ORDER_REASON_OPTIONS,
  cancelSalesOrderFormSchema,
  computeRepricingDiffs,
  filterSellableProductUoms,
  formatCurrencyAmount,
  parsePositiveNumber,
  salesOrderLinesFormSchema,
  toCancelSalesOrderPayload,
  toCreateSalesOrderPayload,
  toReplaceSalesOrderLinesPayload,
  type CancelSalesOrderFormValues,
  type SalesOrderLineFormValues,
  type SalesOrderLinesFormValues,
} from './salesOrderSchema';

function makeValidLine(index = 0): SalesOrderLineFormValues {
  return {
    product_id: `11111111-6666-4111-8111-${String(index + 1).padStart(12, '0')}`,
    product_uom_id: `11111111-7777-4111-8111-${String(index + 1).padStart(12, '0')}`,
    entered_qty: '2',
    product_name: `Product ${index + 1}`,
    product_sku: `SKU-${index + 1}`,
    uom_code: 'BOX',
    unit_price_preview: 50,
  };
}

function makeOrderSnapshot(overrides: Partial<SalesOrder> = {}): SalesOrder {
  return {
    sales_order_id: '22222222-9999-4111-8111-000000000003',
    organization_id: '11111111-1111-4111-8111-111111111101',
    branch_id: '11111111-2222-4111-8111-000000000001',
    created_by_employee_id: '11111111-3333-4111-8111-000000000008',
    created_by_employee_name: 'Youssef Adel',
    order_no: 'POS-MED-DT-0003',
    channel: 'POS',
    order_status: 'DRAFT',
    currency_code: 'EGP',
    estimated_subtotal: 138,
    estimated_discount_total: 0,
    estimated_tax_total: 0,
    estimated_grand_total: 138,
    idempotency_key: 'seed-key',
    created_at: '2026-11-30T10:00:00Z',
    completed_at: null,
    lines: [
      {
        order_line_id: 'line-1',
        product_id: 'prod-1',
        product_sku: 'SKU-1',
        product_name: 'Augmentin 1g',
        product_uom_id: 'uom-box',
        uom_code: 'BOX',
        entered_qty: 1,
        conversion_snapshot: 14,
        quantity_base: 14,
        unit_price_snapshot: 138,
        discount_amount: 0,
        tax_rate_snapshot: 0,
        tax_amount_snapshot: 0,
        line_total: 138,
      },
    ],
    ...overrides,
  };
}

describe('salesOrderSchema', () => {
  it('filters product UOMs strictly to is_active && is_sellable && sale_unit_price !== null', () => {
    const baseUom: ProductUom = {
      product_uom_id: 'uom-valid',
      product_id: 'prod-1',
      uom_code: 'BOX',
      display_name: 'Box of 14',
      conversion_to_base: 14,
      sale_unit_price: 138,
      is_base: false,
      is_sellable: true,
      is_purchasable: true,
      is_active: true,
      updated_at: '2026-11-25T10:00:00+00:00',
    };

    const uoms: ProductUom[] = [
      baseUom,
      {
        ...baseUom,
        product_uom_id: 'uom-inactive',
        uom_code: 'OLD',
        is_active: false,
      },
      {
        ...baseUom,
        product_uom_id: 'uom-non-sellable',
        uom_code: 'CASE',
        is_sellable: false,
      },
      {
        ...baseUom,
        product_uom_id: 'uom-null-price',
        uom_code: 'TAB',
        sale_unit_price: null,
      },
      {
        ...baseUom,
        product_uom_id: 'uom-zero-price-valid',
        uom_code: 'SAMPLE',
        sale_unit_price: 0,
      },
    ];

    const sellable = filterSellableProductUoms(uoms);
    expect(sellable.map((u) => u.product_uom_id)).toEqual([
      'uom-valid',
      'uom-zero-price-valid',
    ]);
  });

  it('enforces 1-200 order line bounds and positive numeric entered_qty', () => {
    // 0 lines rejected
    expect(salesOrderLinesFormSchema.safeParse({ lines: [] }).success).toBe(
      false
    );

    // 1 line accepted
    expect(
      salesOrderLinesFormSchema.safeParse({ lines: [makeValidLine(0)] }).success
    ).toBe(true);

    // 200 lines accepted
    const maxLines = Array.from({ length: MAX_ORDER_LINES }, (_, idx) =>
      makeValidLine(idx)
    );
    expect(
      salesOrderLinesFormSchema.safeParse({ lines: maxLines }).success
    ).toBe(true);

    // 201 lines rejected
    const overMaxLines = [...maxLines, makeValidLine(200)];
    expect(
      salesOrderLinesFormSchema.safeParse({ lines: overMaxLines }).success
    ).toBe(false);

    // Invalid quantities rejected
    for (const invalidQty of ['', '0', '-1', '-0', 'abc', '1e3']) {
      const result = salesOrderLinesFormSchema.safeParse({
        lines: [{ ...makeValidLine(0), entered_qty: invalidQty }],
      });
      expect(result.success).toBe(false);
    }

    // Positive decimal accepted
    expect(parsePositiveNumber('1.5')).toBe(1.5);
    expect(parsePositiveNumber('0')).toBeNull();
    expect(formatCurrencyAmount(null)).toBe('Unavailable');
  });

  it('serializes CreateSalesOrderRequest and ReplaceSalesOrderLinesRequest with native JSON numbers', () => {
    const formValues: SalesOrderLinesFormValues = {
      lines: [
        { ...makeValidLine(0), entered_qty: '2.5' },
        { ...makeValidLine(1), entered_qty: '3' },
      ],
    };

    const createPayload = toCreateSalesOrderPayload(' branch-1 ', formValues);
    expect(createPayload).toEqual({
      branch_id: 'branch-1',
      lines: [
        {
          product_id: formValues.lines[0]?.product_id,
          product_uom_id: formValues.lines[0]?.product_uom_id,
          entered_qty: 2.5,
        },
        {
          product_id: formValues.lines[1]?.product_id,
          product_uom_id: formValues.lines[1]?.product_uom_id,
          entered_qty: 3,
        },
      ],
    });
    expect(typeof createPayload.lines[0]?.entered_qty).toBe('number');

    const replacePayload = toReplaceSalesOrderLinesPayload(formValues);
    expect(replacePayload.lines).toHaveLength(2);
    expect(replacePayload.lines[1]?.entered_qty).toBe(3);
  });

  it('omits an empty choice, whitelists six reasons and trims only custom input', () => {
    const defaults = { reason_choice: '', custom_reason: '' };
    expect(
      toCancelSalesOrderPayload(cancelSalesOrderFormSchema.parse(defaults))
    ).toEqual({});
    const choices = [
      'Customer changed mind',
      'Customer left before checkout',
      'Duplicate draft order',
      'Item out of stock',
      'Price or coverage discrepancy',
      'Wrong product or unit selected',
    ];
    expect(CANCEL_ORDER_REASON_OPTIONS.map((o) => o.value)).toEqual([
      '',
      ...choices,
      'OTHER',
    ]);
    for (const reason of choices)
      expect(
        toCancelSalesOrderPayload(
          cancelSalesOrderFormSchema.parse({
            reason_choice: reason,
            custom_reason: 'ignored',
          })
        )
      ).toEqual({ reason });
    const custom = {
      reason_choice: 'OTHER',
      custom_reason: '  Customer left  ',
    };
    expect(
      toCancelSalesOrderPayload(cancelSalesOrderFormSchema.parse(custom))
    ).toEqual({ reason: 'Customer left' });
    expect(
      cancelSalesOrderFormSchema.safeParse({
        ...custom,
        reason_choice: 'INVALID',
      }).success
    ).toBe(false);
    expect(
      cancelSalesOrderFormSchema.safeParse({
        ...custom,
        custom_reason: 'x'.repeat(CANCEL_REASON_MAX_LENGTH),
      }).success
    ).toBe(true);
    for (const custom_reason of [
      '',
      '   ',
      'x'.repeat(CANCEL_REASON_MAX_LENGTH + 1),
    ])
      expect(
        cancelSalesOrderFormSchema.safeParse({ ...custom, custom_reason })
          .success
      ).toBe(false);
  });

  it('formats estimates without a guessed currency and uses the supplied order currency', () => {
    expect(formatCurrencyAmount(100)).toBe('100.00');
    expect(formatCurrencyAmount(100, 'SAR')).toBe('SAR 100.00');
    expect(formatCurrencyAmount(null, 'SAR')).toBe('Unavailable');
  });

  it('ignores quantity and line composition changes and detects a changed tax rate', () => {
    const previous = makeOrderSnapshot();
    const [line] = previous.lines;
    const updated = makeOrderSnapshot({
      estimated_grand_total: 276,
      lines: [{ ...line, entered_qty: 2, quantity_base: 28, line_total: 276 }],
    });
    expect(computeRepricingDiffs(previous, updated).hasChanges).toBe(false);
    const added = {
      ...line,
      product_id: 'new-product',
      order_line_id: 'new-line',
    };
    const expanded = makeOrderSnapshot({
      estimated_grand_total: 276,
      lines: [line, added],
    });
    expect(computeRepricingDiffs(previous, expanded).hasChanges).toBe(false);
    expect(computeRepricingDiffs(expanded, previous).hasChanges).toBe(false);
    const taxed = makeOrderSnapshot({
      estimated_grand_total: 157.32,
      lines: [
        {
          ...line,
          tax_rate_snapshot: 0.14,
          tax_amount_snapshot: 19.32,
          line_total: 157.32,
        },
      ],
    });
    expect(computeRepricingDiffs(previous, taxed).lineDeltas).toHaveLength(1);
  });

  it('computes repricing diffs when server unit prices change', () => {
    const previous = makeOrderSnapshot();
    const unchanged = makeOrderSnapshot();
    expect(computeRepricingDiffs(previous, unchanged).hasChanges).toBe(false);

    const repriced = makeOrderSnapshot({
      estimated_subtotal: 152,
      estimated_grand_total: 152,
      lines: [
        {
          ...previous.lines[0]!,
          unit_price_snapshot: 152,
          line_total: 152,
        },
      ],
    });

    const diff = computeRepricingDiffs(previous, repriced);
    expect(diff.hasChanges).toBe(true);
    expect(diff.previousGrandTotal).toBe(138);
    expect(diff.updatedGrandTotal).toBe(152);
    expect(diff.grandTotalDelta).toBe(14);
    expect(diff.lineDeltas).toHaveLength(1);
    expect(diff.lineDeltas[0]).toMatchObject({
      previousUnitPrice: 138,
      updatedUnitPrice: 152,
    });
  });
});

describe('salesOrderErrorMapper', () => {
  it('maps 422 VALIDATION_ERROR details to RHF line fields and surfaces banners for 409/403/404', () => {
    const setLinesError = vi.fn<UseFormSetError<SalesOrderLinesFormValues>>();

    const validationErr = new ApiClientError(
      {
        code: 'VALIDATION_ERROR',
        message: 'Order validation failed.',
        trace_id: 'trace-422',
        details: [
          {
            field: 'lines[0].entered_qty',
            issue: 'Quantity must be positive.',
          },
          {
            field: 'lines[1].product_uom_id',
            issue: 'Product UOM is not sellable.',
          },
        ],
      },
      422
    );

    const validationBanner = applySalesOrderLinesApiError(
      validationErr,
      setLinesError
    );
    expect(validationBanner).toBeNull();
    expect(setLinesError).toHaveBeenCalledWith('lines.0.entered_qty', {
      type: 'server',
      message: 'Quantity must be positive.',
    });
    expect(setLinesError).toHaveBeenCalledWith('lines.1.product_uom_id', {
      type: 'server',
      message: 'Product UOM is not sellable.',
    });

    const conflictErr = new ApiClientError(
      {
        code: 'INVALID_STATE_TRANSITION',
        message: 'Cannot replace lines on a COMPLETED sales order.',
        trace_id: 'trace-409',
      },
      409
    );
    expect(applySalesOrderLinesApiError(conflictErr, setLinesError)).toContain(
      'Cannot replace lines on a COMPLETED sales order.'
    );

    const setCancelError = vi.fn<UseFormSetError<CancelSalesOrderFormValues>>();
    const cancelValidation = new ApiClientError(
      {
        code: 'VALIDATION_ERROR',
        message: 'Invalid reason.',
        details: [{ field: 'reason', issue: 'Reason too long.' }],
      },
      422
    );
    expect(
      applyCancelOrderApiError(cancelValidation, setCancelError, true)
    ).toBeNull();
    expect(setCancelError).toHaveBeenCalledWith('custom_reason', {
      type: 'server',
      message: 'Reason too long.',
    });

    expect(
      applyCancelOrderApiError(cancelValidation, setCancelError, false)
    ).toBe('Reason too long.');
    expect(setCancelError).toHaveBeenCalledTimes(1);
    const forbidden = formatSalesOrderQueryError(
      new ApiClientError(
        {
          code: 'FORBIDDEN_BRANCH',
          message: 'Not allowed for branch.',
          trace_id: 'trace-403',
        },
        403
      )
    );
    expect(forbidden).toEqual({
      title: 'Branch access restricted',
      message: 'Not allowed for branch.',
      retryable: false,
    });

    const notFound = formatSalesOrderQueryError(
      new ApiClientError(
        {
          code: 'NOT_FOUND',
          message: 'Sales order was not found.',
          trace_id: 'trace-404',
        },
        404
      )
    );
    expect(notFound).toEqual({
      title: 'Sales order not found',
      message: 'Sales order was not found.',
      retryable: false,
    });
  });

  it('distinguishes FORBIDDEN vs FORBIDDEN_BRANCH, marks 400/409/422 non-retryable, surfaces 422 details, and translates runtime-mode 404 (SAL-05, SAL-11)', () => {
    const roleForbidden = formatSalesOrderQueryError(
      new ApiClientError(
        {
          code: 'FORBIDDEN',
          message: 'You do not have the required permissions.',
          trace_id: 'trace-role-403',
        },
        403
      )
    );
    expect(roleForbidden).toEqual({
      title: 'Access denied',
      message: 'You do not have the required permissions.',
      retryable: false,
    });

    const malformed = formatSalesOrderQueryError(
      new ApiClientError(
        {
          code: 'MALFORMED_REQUEST',
          message: 'Malformed JSON request payload.',
        },
        400
      )
    );
    expect(malformed.retryable).toBe(false);
    expect(malformed.title).toBe('Invalid request');

    const validation422 = formatSalesOrderQueryError(
      new ApiClientError(
        {
          code: 'VALIDATION_ERROR',
          message: 'One or more validation errors occurred.',
          details: [
            {
              field: 'from_date',
              issue: 'FromDate cannot be later than ToDate.',
            },
          ],
        },
        422
      )
    );
    expect(validation422.retryable).toBe(false);
    expect(validation422.message).toContain(
      'FromDate cannot be later than ToDate.'
    );

    const idempotency409 = formatSalesOrderQueryError(
      new ApiClientError(
        {
          code: 'IDEMPOTENCY_MISMATCH',
          message: 'Idempotency key mismatch.',
        },
        409
      )
    );
    expect(idempotency409.retryable).toBe(false);
    expect(idempotency409.title).toBe('Conflicting submission');

    const runtime404 = new ApiClientError(
      {
        code: 'NOT_FOUND',
        message:
          'Branch-local inventory and sales mutations are forbidden on the Cloud runtime.',
      },
      404
    );
    const setLinesError = vi.fn<UseFormSetError<SalesOrderLinesFormValues>>();
    const runtimeMessage = applySalesOrderLinesApiError(
      runtime404,
      setLinesError
    );
    expect(runtimeMessage).toMatch(/Branch Terminal \(BranchLocal\)/i);
    expect(runtimeMessage).not.toMatch(/Cloud runtime/i);
    const runtimeFeedback = formatSalesOrderMutationErrorFeedback(
      runtime404,
      runtimeMessage,
      'Could not save draft'
    );
    expect(runtimeFeedback?.title).toBe('Branch terminal required');
  });
});

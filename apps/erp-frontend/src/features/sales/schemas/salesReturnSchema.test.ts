// @vitest-environment jsdom
import { describe, expect, it, vi } from 'vitest';
import type { UseFormSetError } from 'react-hook-form';
import { ApiClientError } from '../../../lib/api/client';
import { SalesReturnAttemptConflictError } from '../hooks/useSalesReturns';
import {
  applySalesReturnFormApiError,
  collectSelectedLineIndices,
  describeSalesReturnQueryError,
  formatSalesReturnQueryError,
  mapSalesReturnErrorField,
  mapSalesReturnFormApiError,
  sanitizeSalesReturnIssue,
} from './salesReturnErrorMapper';
import {
  applySettleRefundApiError,
  mapSettleRefundApiError,
  type SettleRefundFormValues,
} from './settleRefundSchema';
import {
  MAX_RETURN_LINES,
  parsePendingReturn,
  parsePositiveBaseQuantity,
  parsePositiveIntegerQuantity,
  REASON_CODE_MAX_LENGTH,
  RETURN_REASON_OPTIONS,
  salesReturnFormSchema,
  toCreateSalesReturnPayload,
  type SalesReturnFormValues,
} from './salesReturnSchema';

const INVOICE_UUID = '22222222-aaaa-4111-8111-000000000002';
const LINE_UUID_1 = '22222222-bbbb-4111-8111-000000000003';
const LINE_UUID_2 = '22222222-bbbb-4111-8111-000000000004';
const UOM_BOX_UUID = 'db06a376-50a7-224c-b9c5-4f342c45debb';
const UOM_BOTTLE_UUID = '11111111-7777-4111-8111-000000000003';
const APPROVER_UUID = '11111111-3333-4111-8111-000000000003';

function buildValidFormValues(
  overrides: Partial<SalesReturnFormValues> = {}
): SalesReturnFormValues {
  return {
    invoice_id: INVOICE_UUID,
    reason_code: 'CUSTOMER_EXCHANGE',
    custom_reason: '',
    approved_by_employee_id: '',
    issue_cash_refund: true,
    lines: [
      {
        selected: true,
        invoice_line_id: LINE_UUID_1,
        entered_uom_id: UOM_BOX_UUID,
        entered_qty: '1',
        conversion_to_base: 14,
        max_returnable_base: 28,
        disposition: 'RESTOCK',
      },
    ],
    ...overrides,
  };
}

describe('salesReturnSchema', () => {
  it('parses positive integer quantities and legacy decimal base quantities cleanly', () => {
    expect(parsePositiveIntegerQuantity('1')).toBe(1);
    expect(parsePositiveIntegerQuantity(' 14 ')).toBe(14);
    expect(parsePositiveIntegerQuantity('0')).toBeNull();
    expect(parsePositiveIntegerQuantity('-2')).toBeNull();
    expect(parsePositiveIntegerQuantity('1.5')).toBeNull();
    expect(parsePositiveIntegerQuantity('abc')).toBeNull();
    expect(parsePositiveIntegerQuantity('')).toBeNull();

    expect(parsePositiveBaseQuantity('14')).toBe(14);
    expect(parsePositiveBaseQuantity('0.5')).toBe(0.5);
    expect(parsePositiveBaseQuantity('0')).toBeNull();
  });

  it('exports the 7 curated RETURN_REASON_OPTIONS and validates OTHER custom reason 1..40 trimmed chars', () => {
    expect(RETURN_REASON_OPTIONS.map((o) => o.value)).toEqual([
      'CUSTOMER_EXCHANGE',
      'PATIENT_CHANGED_MIND',
      'DAMAGED_PACKAGING',
      'WRONG_ITEM_DISPENSED',
      'EXPIRY_CONCERN',
      'SIDE_EFFECT',
      'OTHER',
    ]);

    expect(
      salesReturnFormSchema.safeParse(buildValidFormValues({ reason_code: '' }))
        .success
    ).toBe(false);

    expect(
      salesReturnFormSchema.safeParse(
        buildValidFormValues({ reason_code: 'OTHER', custom_reason: '   ' })
      ).success
    ).toBe(false);

    expect(
      salesReturnFormSchema.safeParse(
        buildValidFormValues({
          reason_code: 'OTHER',
          custom_reason: 'X'.repeat(REASON_CODE_MAX_LENGTH + 1),
        })
      ).success
    ).toBe(false);

    expect(
      salesReturnFormSchema.safeParse(
        buildValidFormValues({
          reason_code: 'OTHER',
          custom_reason: `  ${'X'.repeat(REASON_CODE_MAX_LENGTH)}  `,
        })
      ).success
    ).toBe(true);
  });

  it('validates selected lines, ignores unchecked lines, enforces max_returnable_base, and rejects > MAX_RETURN_LINES', () => {
    expect(
      salesReturnFormSchema.safeParse(
        buildValidFormValues({
          lines: [
            {
              selected: false,
              invoice_line_id: LINE_UUID_1,
              entered_uom_id: '',
              entered_qty: '',
              conversion_to_base: 14,
              max_returnable_base: 28,
              disposition: 'RESTOCK',
            },
          ],
        })
      ).success
    ).toBe(false);

    // Unchecked invalid row is skipped when another row is selected and valid
    expect(
      salesReturnFormSchema.safeParse(
        buildValidFormValues({
          lines: [
            {
              selected: false,
              invoice_line_id: LINE_UUID_1,
              entered_uom_id: '',
              entered_qty: '0',
              conversion_to_base: 14,
              max_returnable_base: 0,
              disposition: 'RESTOCK',
            },
            {
              selected: true,
              invoice_line_id: LINE_UUID_2,
              entered_uom_id: UOM_BOTTLE_UUID,
              entered_qty: '2',
              conversion_to_base: 1,
              max_returnable_base: 2,
              disposition: 'QUARANTINE',
            },
          ],
        })
      ).success
    ).toBe(true);

    // Rejects computed base > max_returnable_base (2 * 14 = 28 > 14)
    expect(
      salesReturnFormSchema.safeParse(
        buildValidFormValues({
          lines: [
            {
              selected: true,
              invoice_line_id: LINE_UUID_1,
              entered_uom_id: UOM_BOX_UUID,
              entered_qty: '2',
              conversion_to_base: 14,
              max_returnable_base: 14,
              disposition: 'RESTOCK',
            },
          ],
        })
      ).success
    ).toBe(false);

    // Allows fractional entered_qty up to 4 decimal places, rejects > 4 decimal places
    expect(
      salesReturnFormSchema.safeParse(
        buildValidFormValues({
          lines: [
            {
              selected: true,
              invoice_line_id: LINE_UUID_1,
              entered_uom_id: UOM_BOX_UUID,
              entered_qty: '1.5',
              conversion_to_base: 14,
              max_returnable_base: 28,
              disposition: 'RESTOCK',
            },
          ],
        })
      ).success
    ).toBe(true);
    expect(
      salesReturnFormSchema.safeParse(
        buildValidFormValues({
          lines: [
            {
              selected: true,
              invoice_line_id: LINE_UUID_1,
              entered_uom_id: UOM_BOX_UUID,
              entered_qty: '1.12345',
              conversion_to_base: 14,
              max_returnable_base: 28,
              disposition: 'RESTOCK',
            },
          ],
        })
      ).success
    ).toBe(false);

    const tooManyLines = Array.from({ length: MAX_RETURN_LINES + 1 }, () => ({
      selected: true,
      invoice_line_id: LINE_UUID_1,
      entered_uom_id: UOM_BOX_UUID,
      entered_qty: '1',
      conversion_to_base: 1,
      max_returnable_base: 10,
      disposition: 'RESTOCK' as const,
    }));
    expect(
      salesReturnFormSchema.safeParse(
        buildValidFormValues({ lines: tooManyLines })
      ).success
    ).toBe(false);
  });

  it('converts form values into strict unit-mode CreateSalesReturnRequest omitting quantity_base and unchecked lines', () => {
    const payload = toCreateSalesReturnPayload(
      buildValidFormValues({
        reason_code: 'OTHER',
        custom_reason: '  Damaged blister pack  ',
        approved_by_employee_id: '   ',
        issue_cash_refund: false,
        lines: [
          {
            selected: false,
            invoice_line_id: LINE_UUID_1,
            entered_uom_id: UOM_BOX_UUID,
            entered_qty: '1',
            conversion_to_base: 14,
            max_returnable_base: 28,
            disposition: 'RESTOCK',
          },
          {
            selected: true,
            invoice_line_id: LINE_UUID_2,
            entered_uom_id: UOM_BOTTLE_UUID,
            entered_qty: '2',
            conversion_to_base: 1,
            max_returnable_base: 2,
            disposition: 'SCRAP',
          },
        ],
      })
    );

    expect(payload).toEqual({
      invoice_id: INVOICE_UUID,
      reason_code: 'Damaged blister pack',
      lines: [
        {
          invoice_line_id: LINE_UUID_2,
          entered_uom_id: UOM_BOTTLE_UUID,
          entered_qty: 2,
          disposition: 'SCRAP',
        },
      ],
      approved_by_employee_id: null,
      refund_method: 'CASH',
      issue_cash_refund: false,
    });
    expect('quantity_base' in (payload.lines[0] ?? {})).toBe(false);
    expect('batch_id' in (payload.lines[0] ?? {})).toBe(false);
    expect('destination_location_id' in (payload.lines[0] ?? {})).toBe(false);

    const withApprover = toCreateSalesReturnPayload(
      buildValidFormValues({ approved_by_employee_id: ` ${APPROVER_UUID} ` })
    );
    expect(withApprover.approved_by_employee_id).toBe(APPROVER_UUID);
  });

  it('parses both unit-mode and legacy pending return signatures', () => {
    const unitJson = JSON.stringify({
      invoice_id: INVOICE_UUID,
      reason_code: 'CUSTOMER_EXCHANGE',
      lines: [
        {
          invoice_line_id: LINE_UUID_1,
          entered_uom_id: UOM_BOX_UUID,
          entered_qty: 1,
          disposition: 'RESTOCK',
        },
      ],
      approved_by_employee_id: null,
      refund_method: 'CASH',
      issue_cash_refund: true,
    });
    expect(parsePendingReturn(unitJson, INVOICE_UUID)).not.toBeNull();
    expect(parsePendingReturn(unitJson, LINE_UUID_1)).toBeNull();

    const legacyJson = JSON.stringify({
      invoice_id: INVOICE_UUID,
      reason_code: 'DAMAGED_PACKAGING',
      lines: [
        {
          invoice_line_id: LINE_UUID_1,
          quantity_base: 14,
          disposition: 'SCRAP',
        },
      ],
    });
    expect(parsePendingReturn(legacyJson, INVOICE_UUID)).not.toBeNull();
  });
});

describe('salesReturnErrorMapper', () => {
  it('maps unit-mode line fields, remaps skipped unchecked lines, and routes reason_code to custom_reason when OTHER', () => {
    expect(
      mapSalesReturnErrorField('reason_code', {
        reasonChoice: 'CUSTOMER_EXCHANGE',
      })
    ).toBe('reason_code');
    expect(
      mapSalesReturnErrorField('reason_code', { reasonChoice: 'OTHER' })
    ).toBe('custom_reason');
    expect(mapSalesReturnErrorField('approved_by_employee_id')).toBe(
      'approved_by_employee_id'
    );

    const selectedLineIndices = collectSelectedLineIndices([
      { selected: false },
      { selected: true },
      { selected: true },
    ]);
    expect(selectedLineIndices).toEqual([1, 2]);

    expect(
      mapSalesReturnErrorField('lines[0].entered_qty', { selectedLineIndices })
    ).toBe('lines.1.entered_qty');
    expect(
      mapSalesReturnErrorField('lines[0].entered_uom_id', {
        selectedLineIndices,
      })
    ).toBe('lines.1.entered_uom_id');
    expect(
      mapSalesReturnErrorField('lines[1].quantity_base', {
        selectedLineIndices,
      })
    ).toBe('lines.2.entered_qty');
    expect(
      mapSalesReturnErrorField('lines.1.disposition', { selectedLineIndices })
    ).toBe('lines.2.disposition');
    expect(mapSalesReturnErrorField('invoice_id')).toBeNull();
  });

  it('maps 422 field errors onto remapped inputs and surfaces non-field errors in top-level alert', () => {
    const setError = vi.fn<UseFormSetError<SalesReturnFormValues>>();

    const fieldOnlyError = new ApiClientError(
      {
        code: 'VALIDATION_ERROR',
        message: 'Sales return validation failed.',
        trace_id: 'trace-val-1',
        details: [
          {
            field: 'reason_code',
            issue: 'Reason code must be at most 40 characters.',
          },
          {
            field: 'lines[0].quantity_base',
            issue:
              'Return quantity (28) exceeds remaining returnable quantity (14).',
          },
          {
            field: 'lines[0].entered_uom_id',
            issue: 'Entered UOM must belong to the invoice line product.',
          },
        ],
      },
      422
    );

    const banner1 = applySalesReturnFormApiError(fieldOnlyError, setError, {
      selectedLineIndices: [1],
      reasonChoice: 'OTHER',
    });
    expect(banner1).toBeNull();
    expect(setError).toHaveBeenCalledWith('custom_reason', {
      type: 'server',
      message: 'Reason code must be at most 40 characters.',
    });
    expect(setError).toHaveBeenCalledWith('lines.1.entered_qty', {
      type: 'server',
      message:
        'Return quantity (28) exceeds remaining returnable quantity (14).',
    });
    expect(setError).toHaveBeenCalledWith('lines.1.entered_uom_id', {
      type: 'server',
      message: 'Entered UOM must belong to the invoice line product.',
    });

    setError.mockClear();

    const expiredWindowError = new ApiClientError(
      {
        code: 'VALIDATION_ERROR',
        message: 'Sales return validation failed.',
        trace_id: 'trace-window-14',
        details: [
          {
            field: 'invoice_id',
            issue: 'Invoice is outside the 14-day return window.',
          },
        ],
      },
      422
    );

    const banner2 = applySalesReturnFormApiError(expiredWindowError, setError);
    expect(setError).not.toHaveBeenCalled();
    expect(banner2).toContain('Invoice is outside the 14-day return window.');
    expect(banner2).not.toContain('trace-window-14');
  });

  it('formats query errors distinctly for FORBIDDEN_BRANCH and NOT_FOUND', () => {
    const branchErr = new ApiClientError(
      {
        code: 'FORBIDDEN_BRANCH',
        message: 'Branch mismatch.',
        trace_id: 'trace-fb',
      },
      403
    );
    expect(formatSalesReturnQueryError(branchErr, 'Fallback')).toContain(
      'not authorized to access this branch'
    );

    const notFoundErr = new ApiClientError(
      { code: 'NOT_FOUND', message: 'Sales return was not found.' },
      404
    );
    expect(formatSalesReturnQueryError(notFoundErr, 'Fallback')).toContain(
      'Record not found.'
    );
    const expirySetError = vi.fn<UseFormSetError<SalesReturnFormValues>>();
    const expiryBanner = applySalesReturnFormApiError(
      new ApiClientError(
        {
          code: 'EXPIRY_POLICY_VIOLATION',
          message: 'Batch is expired.',
          details: [
            { field: 'lines[0].disposition', issue: 'Cannot restock.' },
          ],
        },
        422
      ),
      expirySetError
    );
    expect(expiryBanner).toContain('Batch is expired.');
    expect(expirySetError).toHaveBeenCalledWith('lines.0.disposition', {
      type: 'server',
      message:
        'Batch is expired/recalled — choose Quarantine or Scrap. Cannot restock.',
    });
  });

  it('sanitizes raw UUIDs, handles bannerOnly pending replays, runtime-mode 404, distinct titles, and structured query errors (SAL-04, SAL-09, SAL-10, SAL-11, SAL-13, SAL-17)', () => {
    // SAL-10: strip raw UUIDs from quantity_base and invoice_line_id issues
    const rawQtyIssue = `Requested return quantity 5 exceeds remaining returnable quantity 2 for invoice line ${LINE_UUID_1}.`;
    expect(sanitizeSalesReturnIssue(rawQtyIssue)).toBe(
      'Requested return quantity 5 exceeds remaining returnable quantity 2 for this invoice line.'
    );
    expect(sanitizeSalesReturnIssue(rawQtyIssue)).not.toContain(LINE_UUID_1);

    const rawLineMismatch = `Invoice line ${LINE_UUID_1} does not belong to invoice ${INVOICE_UUID}.`;
    const cleanedMismatch = sanitizeSalesReturnIssue(rawLineMismatch);
    expect(cleanedMismatch).not.toContain(LINE_UUID_1);
    expect(cleanedMismatch).not.toContain(INVOICE_UUID);

    // SAL-04: bannerOnly mode puts field details into banner without setError on unmounted form
    const unmountedSetError = vi.fn<UseFormSetError<SalesReturnFormValues>>();
    const pendingFeedback = mapSalesReturnFormApiError(
      new ApiClientError(
        {
          code: 'VALIDATION_ERROR',
          message: 'One or more validation errors occurred.',
          details: [{ field: 'lines[0].quantity_base', issue: rawQtyIssue }],
        },
        422
      ),
      unmountedSetError,
      { bannerOnly: true }
    );
    expect(unmountedSetError).not.toHaveBeenCalled();
    expect(pendingFeedback?.message).toContain(
      'Requested return quantity 5 exceeds remaining returnable quantity 2 for this invoice line.'
    );

    // SAL-11 & SAL-17: distinct titles for runtime-mode 404, FORBIDDEN_BRANCH, FORBIDDEN, CONFLICT, EXPIRY_POLICY_VIOLATION
    const runtimeErr = new ApiClientError(
      {
        code: 'NOT_FOUND',
        message:
          'Branch-local inventory and sales mutations are forbidden on the Cloud runtime.',
      },
      404
    );
    const runtimeFeedback = mapSalesReturnFormApiError(
      runtimeErr,
      unmountedSetError
    );
    expect(runtimeFeedback?.title).toBe('Branch terminal required');
    expect(runtimeFeedback?.message).toMatch(
      /Branch Terminal \(BranchLocal\)/i
    );

    expect(
      mapSalesReturnFormApiError(
        new ApiClientError(
          { code: 'EXPIRY_POLICY_VIOLATION', message: 'Expired batch.' },
          422
        ),
        unmountedSetError
      )?.title
    ).toBe('Batch cannot be restocked');

    expect(
      mapSalesReturnFormApiError(
        new ApiClientError(
          { code: 'CONFLICT', message: 'Missing quarantine location.' },
          409
        ),
        unmountedSetError
      )?.title
    ).toBe('Branch configuration conflict');

    // SAL-13: local conflict errors are preserved (never rewritten as connection drop)
    const localConflict = new SalesReturnAttemptConflictError(
      'Resolve the pending refund before submitting another.'
    );
    const settleSetError = vi.fn<UseFormSetError<SettleRefundFormValues>>();
    expect(applySalesReturnFormApiError(localConflict, unmountedSetError)).toBe(
      'Resolve the pending refund before submitting another.'
    );
    expect(applySettleRefundApiError(localConflict, settleSetError)).toBe(
      'Resolve the pending refund before submitting another.'
    );
    expect(mapSettleRefundApiError(localConflict, settleSetError)?.title).toBe(
      'Pending refund conflict'
    );
    expect(mapSettleRefundApiError(runtimeErr, settleSetError)?.title).toBe(
      'Branch terminal required'
    );
    expect(
      mapSettleRefundApiError(
        new ApiClientError(
          { code: 'INVALID_STATE_TRANSITION', message: 'Already refunded.' },
          409
        ),
        settleSetError
      )?.title
    ).toBe('Refund status changed');

    // SAL-09: describeSalesReturnQueryError separates FORBIDDEN vs FORBIDDEN_BRANCH, resource label, 422 details, and retryable
    const invoiceBranchErr = describeSalesReturnQueryError(
      new ApiClientError(
        { code: 'FORBIDDEN_BRANCH', message: 'Branch mismatch.' },
        403
      ),
      {
        fallbackTitle: 'Could not load invoice',
        fallbackMessage: 'Fallback',
        resourceLabel: 'sales invoices',
      }
    );
    expect(invoiceBranchErr.title).toBe('Branch access restricted');
    expect(invoiceBranchErr.message).toContain('sales invoices');
    expect(invoiceBranchErr.message).not.toContain('sales return records');
    expect(invoiceBranchErr.isRetryable).toBe(false);

    const role403 = describeSalesReturnQueryError(
      new ApiClientError(
        { code: 'FORBIDDEN', message: 'Insufficient role.' },
        403
      ),
      { fallbackTitle: 'Could not load', fallbackMessage: 'Fallback' }
    );
    expect(role403.title).toBe('Access denied');
    expect(role403.isRetryable).toBe(false);

    const query422 = describeSalesReturnQueryError(
      new ApiClientError(
        {
          code: 'VALIDATION_ERROR',
          message: 'Validation failed.',
          details: [{ field: 'to_date', issue: 'ToDate must be >= FromDate.' }],
        },
        422
      ),
      { fallbackTitle: 'Could not load returns', fallbackMessage: 'Fallback' }
    );
    expect(query422.isRetryable).toBe(false);
    expect(query422.message).toContain('ToDate must be >= FromDate.');

    const query500 = describeSalesReturnQueryError(
      new ApiClientError(
        {
          code: 'INTERNAL_SERVER_ERROR',
          message: 'DB failure.',
          trace_id: 'trace-ret-500',
        },
        500
      ),
      { fallbackTitle: 'Could not load returns', fallbackMessage: 'Fallback' }
    );
    expect(query500.isRetryable).toBe(true);
    expect(query500.supportRef).toBe('trace-ret-500');
  });
});

// @vitest-environment jsdom
import { describe, expect, it, vi } from 'vitest';
import type { UseFormSetError } from 'react-hook-form';
import { ApiClientError } from '../../../lib/api/client';
import {
  applySalesReturnFormApiError,
  formatSalesReturnQueryError,
  mapSalesReturnErrorField,
} from './salesReturnErrorMapper';
import {
  MAX_RETURN_LINES,
  parsePositiveBaseQuantity,
  REASON_CODE_MAX_LENGTH,
  salesReturnFormSchema,
  toCreateSalesReturnPayload,
  type SalesReturnFormValues,
} from './salesReturnSchema';

const INVOICE_UUID = '22222222-aaaa-4111-8111-000000000002';
const LINE_UUID_1 = '22222222-bbbb-4111-8111-000000000003';
const LINE_UUID_2 = '22222222-bbbb-4111-8111-000000000004';
const APPROVER_UUID = '11111111-3333-4111-8111-000000000003';

function buildValidFormValues(
  overrides: Partial<SalesReturnFormValues> = {}
): SalesReturnFormValues {
  return {
    invoice_id: INVOICE_UUID,
    reason_code: 'CUSTOMER_RETURN',
    approved_by_employee_id: '',
    issue_cash_refund: true,
    lines: [
      {
        invoice_line_id: LINE_UUID_1,
        quantity_base: '14',
        disposition: 'RESTOCK',
      },
    ],
    ...overrides,
  };
}

describe('salesReturnSchema', () => {
  it('parses strictly positive finite decimal base quantities and rejects invalid values', () => {
    expect(parsePositiveBaseQuantity('14')).toBe(14);
    expect(parsePositiveBaseQuantity(' 0.5 ')).toBe(0.5);
    expect(parsePositiveBaseQuantity('.25')).toBe(0.25);

    expect(parsePositiveBaseQuantity('')).toBeNull();
    expect(parsePositiveBaseQuantity('   ')).toBeNull();
    expect(parsePositiveBaseQuantity('0')).toBeNull();
    expect(parsePositiveBaseQuantity('-0')).toBeNull();
    expect(parsePositiveBaseQuantity('-5')).toBeNull();
    expect(parsePositiveBaseQuantity('1e3')).toBeNull();
    expect(parsePositiveBaseQuantity('abc')).toBeNull();
  });

  it('accepts valid sales return values across all three dispositions and optional approver', () => {
    const valid = buildValidFormValues({
      approved_by_employee_id: APPROVER_UUID,
      issue_cash_refund: false,
      lines: [
        {
          invoice_line_id: LINE_UUID_1,
          quantity_base: '7',
          disposition: 'RESTOCK',
        },
        {
          invoice_line_id: LINE_UUID_1,
          quantity_base: '7',
          disposition: 'QUARANTINE',
        },
        {
          invoice_line_id: LINE_UUID_2,
          quantity_base: '1',
          disposition: 'SCRAP',
        },
      ],
    });

    const parsed = salesReturnFormSchema.safeParse(valid);
    expect(parsed.success).toBe(true);
  });

  it('rejects missing or overlong reason_code, invalid approver UUID, invalid quantity_base, and out-of-range line counts', () => {
    expect(
      salesReturnFormSchema.safeParse(
        buildValidFormValues({ reason_code: '   ' })
      ).success
    ).toBe(false);

    expect(
      salesReturnFormSchema.safeParse(
        buildValidFormValues({
          reason_code: 'X'.repeat(REASON_CODE_MAX_LENGTH + 1),
        })
      ).success
    ).toBe(false);

    expect(
      salesReturnFormSchema.safeParse(
        buildValidFormValues({ approved_by_employee_id: 'not-a-uuid' })
      ).success
    ).toBe(false);

    expect(
      salesReturnFormSchema.safeParse(buildValidFormValues({ lines: [] }))
        .success
    ).toBe(false);

    expect(
      salesReturnFormSchema.safeParse(
        buildValidFormValues({
          lines: [
            {
              invoice_line_id: LINE_UUID_1,
              quantity_base: '0',
              disposition: 'RESTOCK',
            },
          ],
        })
      ).success
    ).toBe(false);

    const tooManyLines = Array.from({ length: MAX_RETURN_LINES + 1 }, () => ({
      invoice_line_id: LINE_UUID_1,
      quantity_base: '1',
      disposition: 'RESTOCK' as const,
    }));
    expect(
      salesReturnFormSchema.safeParse(
        buildValidFormValues({ lines: tooManyLines })
      ).success
    ).toBe(false);
  });

  it('converts form values into a strict CreateSalesReturnRequest payload without batch_id or destination_location_id', () => {
    const withoutApprover = toCreateSalesReturnPayload(
      buildValidFormValues({
        reason_code: '  DAMAGED_SEAL  ',
        approved_by_employee_id: '   ',
        issue_cash_refund: false,
        lines: [
          {
            invoice_line_id: LINE_UUID_1,
            quantity_base: '14.5',
            disposition: 'SCRAP',
          },
        ],
      })
    );

    expect(withoutApprover).toEqual({
      invoice_id: INVOICE_UUID,
      reason_code: 'DAMAGED_SEAL',
      lines: [
        {
          invoice_line_id: LINE_UUID_1,
          quantity_base: 14.5,
          disposition: 'SCRAP',
        },
      ],
      refund_method: 'CASH',
      issue_cash_refund: false,
    });
    expect('approved_by_employee_id' in withoutApprover).toBe(false);
    expect('batch_id' in (withoutApprover.lines[0] ?? {})).toBe(false);
    expect('destination_location_id' in (withoutApprover.lines[0] ?? {})).toBe(
      false
    );

    const withApprover = toCreateSalesReturnPayload(
      buildValidFormValues({ approved_by_employee_id: ` ${APPROVER_UUID} ` })
    );
    expect(withApprover.approved_by_employee_id).toBe(APPROVER_UUID);
  });
});

describe('salesReturnErrorMapper', () => {
  it('maps bracketed and dotted backend error fields to RHF paths', () => {
    expect(mapSalesReturnErrorField('reason_code')).toBe('reason_code');
    expect(mapSalesReturnErrorField('approved_by_employee_id')).toBe(
      'approved_by_employee_id'
    );
    expect(mapSalesReturnErrorField('lines[0].quantity_base')).toBe(
      'lines.0.quantity_base'
    );
    expect(mapSalesReturnErrorField('lines.2.disposition')).toBe(
      'lines.2.disposition'
    );
    expect(mapSalesReturnErrorField('lines[1].invoice_line_id')).toBe(
      'lines.1.invoice_line_id'
    );
    expect(mapSalesReturnErrorField('invoice_id')).toBeNull();
    expect(mapSalesReturnErrorField('unknown_field')).toBeNull();
  });

  it('maps 422 field errors onto inputs and surfaces non-field errors like the 14-day window in a top-level alert', () => {
    const setError = vi.fn<UseFormSetError<SalesReturnFormValues>>();

    const fieldOnlyError = new ApiClientError(
      {
        code: 'VALIDATION_ERROR',
        message: 'Sales return validation failed.',
        trace_id: 'trace-val-1',
        details: [
          {
            field: 'lines[0].quantity_base',
            issue:
              'Return quantity (20) exceeds remaining returnable quantity (14).',
          },
          {
            field: 'lines[0].disposition',
            issue: 'Disposition must be RESTOCK, QUARANTINE, or SCRAP.',
          },
        ],
      },
      422
    );

    const banner1 = applySalesReturnFormApiError(fieldOnlyError, setError);
    expect(banner1).toBeNull();
    expect(setError).toHaveBeenCalledWith('lines.0.quantity_base', {
      type: 'server',
      message:
        'Return quantity (20) exceeds remaining returnable quantity (14).',
    });
    expect(setError).toHaveBeenCalledWith('lines.0.disposition', {
      type: 'server',
      message: 'Disposition must be RESTOCK, QUARANTINE, or SCRAP.',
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
    expect(banner2).toContain('trace-window-14');
  });

  it('maps 403 approver errors to both field and banner, and surfaces 409/network failures', () => {
    const setError = vi.fn<UseFormSetError<SalesReturnFormValues>>();

    const approverError = new ApiClientError(
      {
        code: 'FORBIDDEN',
        message: 'Approver must be an active Admin or Pharmacist.',
        trace_id: 'trace-403',
        details: [
          {
            field: 'approved_by_employee_id',
            issue: 'Approver is inactive or unauthorized for this branch.',
          },
        ],
      },
      403
    );

    const banner403 = applySalesReturnFormApiError(approverError, setError);
    expect(setError).toHaveBeenCalledWith('approved_by_employee_id', {
      type: 'server',
      message: 'Approver is inactive or unauthorized for this branch.',
    });
    expect(banner403).toContain(
      'Approver must be an active Admin or Pharmacist.'
    );
    expect(banner403).toContain('trace-403');

    const conflictError = new ApiClientError(
      {
        code: 'CONFLICT',
        message: 'No active SCRAP destination location configured for branch.',
        trace_id: 'trace-409',
        details: [],
      },
      409
    );
    expect(applySalesReturnFormApiError(conflictError, setError)).toContain(
      'No active SCRAP destination location configured for branch.'
    );

    expect(
      applySalesReturnFormApiError(new Error('Network down'), setError)
    ).toContain('idempotency key is preserved');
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
    expect(formatSalesReturnQueryError(new Error('boom'), 'Fallback')).toBe(
      'Fallback'
    );
  });
});

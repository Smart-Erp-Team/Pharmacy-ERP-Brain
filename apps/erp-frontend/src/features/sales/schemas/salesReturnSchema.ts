import { z } from 'zod';
import { SALES_RETURN_DISPOSITIONS } from '../../../lib/api/salesNormalizers';
import type {
  CreateSalesReturnRequest,
  NormalizedSalesInvoice,
  NormalizedSalesInvoiceLine,
  ReturnDisposition,
  SalesReturnLineRequest,
} from '../../../types/api';

export const MAX_RETURN_LINES = 200;
export const REASON_CODE_MAX_LENGTH = 40;

const POSITIVE_DECIMAL_PATTERN = /^(?:\d+(?:\.\d{1,4})?|\.\d{1,4})$/;
const POSITIVE_INTEGER_PATTERN = /^[1-9]\d*$/;
const UUID_SCHEMA = z.guid();
// The list query binds a Guid and rejects Guid.Empty, regardless of UUID version.
export const returnInvoiceFilterSchema = UUID_SCHEMA.refine(
  (id) => id !== '00000000-0000-0000-0000-000000000000'
);

export interface ReturnReasonOption {
  readonly value:
    | 'CUSTOMER_EXCHANGE'
    | 'PATIENT_CHANGED_MIND'
    | 'DAMAGED_PACKAGING'
    | 'WRONG_ITEM_DISPENSED'
    | 'EXPIRY_CONCERN'
    | 'SIDE_EFFECT'
    | 'OTHER';
  readonly label: string;
}

export const RETURN_REASON_OPTIONS: readonly ReturnReasonOption[] = [
  { value: 'CUSTOMER_EXCHANGE', label: 'Customer Exchange' },
  { value: 'PATIENT_CHANGED_MIND', label: 'Patient Changed Mind' },
  { value: 'DAMAGED_PACKAGING', label: 'Damaged Packaging' },
  { value: 'WRONG_ITEM_DISPENSED', label: 'Wrong Item Dispensed' },
  { value: 'EXPIRY_CONCERN', label: 'Expiry Concern' },
  { value: 'SIDE_EFFECT', label: 'Patient Side Effect' },
  { value: 'OTHER', label: 'Other (Custom Reason)' },
] as const;

export interface DispositionOption {
  readonly value: ReturnDisposition;
  readonly label: string;
  readonly description: string;
}

export const RETURN_DISPOSITION_OPTIONS: readonly DispositionOption[] = [
  {
    value: 'RESTOCK',
    label: 'Return to shelf (Sellable)',
    description: 'Returns items to sellable branch stock at the original cost.',
  },
  {
    value: 'QUARANTINE',
    label: 'Hold for inspection (Quarantine)',
    description:
      'Holds items aside for inspection; does not add to sellable stock.',
  },
  {
    value: 'SCRAP',
    label: 'Damaged / Dispose',
    description:
      'Records returned items as damaged and removes them from shelf stock.',
  },
] as const;

export const RETURN_DISPOSITION_DESCRIPTIONS: Readonly<
  Record<ReturnDisposition, string>
> = {
  RESTOCK: RETURN_DISPOSITION_OPTIONS[0].description,
  QUARANTINE: RETURN_DISPOSITION_OPTIONS[1].description,
  SCRAP: RETURN_DISPOSITION_OPTIONS[2].description,
};

export function roundQuantity(value: number, decimals = 4): number {
  if (value === 0 || !Number.isFinite(value)) {
    return 0;
  }
  const factor = 10 ** decimals;
  const rounded = Math.round((value + Number.EPSILON) * factor) / factor;
  return Object.is(rounded, -0) ? 0 : rounded;
}

/**
 * Parses a strictly positive integer string (`1`, `2`, `14`).
 */
export function parsePositiveIntegerQuantity(value: string): number | null {
  const trimmed = value.trim();
  if (!POSITIVE_INTEGER_PATTERN.test(trimmed)) {
    return null;
  }

  const parsed = Number(trimmed);
  if (!Number.isSafeInteger(parsed) || parsed <= 0) {
    return null;
  }

  return parsed;
}

/**
 * Parses a positive finite decimal input string into a native JavaScript number.
 * Rejects empty strings, zero, negative numbers, `-0`, `NaN`, and `Infinity`.
 */
export function parsePositiveBaseQuantity(value: string): number | null {
  const trimmed = value.trim();
  if (!POSITIVE_DECIMAL_PATTERN.test(trimmed)) {
    return null;
  }

  const parsed = Number(trimmed);
  if (!Number.isFinite(parsed) || parsed <= 0) {
    return null;
  }

  return parsed;
}

export const salesReturnLineSchema = z.object({
  selected: z.boolean(),
  invoice_line_id: z
    .string()
    .trim()
    .min(1, 'Invoice line is required')
    .pipe(z.guid('Invoice line ID must be a valid UUID')),
  entered_uom_id: z.string().trim(),
  entered_qty: z.string().trim(),
  conversion_to_base: z.number().finite().positive(),
  max_returnable_base: z.number().finite().nonnegative(),
  disposition: z.enum(SALES_RETURN_DISPOSITIONS),
});

export type SalesReturnLineFormValues = z.infer<typeof salesReturnLineSchema>;

export const salesReturnFormSchema = z
  .object({
    invoice_id: z
      .string()
      .trim()
      .min(1, 'Invoice is required')
      .pipe(z.guid('Invoice ID must be a valid UUID')),
    reason_code: z.string().trim(),
    custom_reason: z.string(),
    approved_by_employee_id: z.string().trim(),
    issue_cash_refund: z.boolean(),
    lines: z.array(salesReturnLineSchema),
  })
  .superRefine((values, ctx) => {
    const reasonChoice = values.reason_code.trim();
    if (!reasonChoice) {
      ctx.addIssue({
        code: z.ZodIssueCode.custom,
        path: ['reason_code'],
        message: 'Return reason is required',
      });
    } else if (reasonChoice === 'OTHER') {
      const trimmedCustom = values.custom_reason.trim();
      if (!trimmedCustom) {
        ctx.addIssue({
          code: z.ZodIssueCode.custom,
          path: ['custom_reason'],
          message: 'Custom reason is required (1–40 characters)',
        });
      } else if (trimmedCustom.length > REASON_CODE_MAX_LENGTH) {
        ctx.addIssue({
          code: z.ZodIssueCode.custom,
          path: ['custom_reason'],
          message: `Custom reason must be at most ${REASON_CODE_MAX_LENGTH} characters`,
        });
      }
    } else if (reasonChoice.length > REASON_CODE_MAX_LENGTH) {
      ctx.addIssue({
        code: z.ZodIssueCode.custom,
        path: ['reason_code'],
        message: `Reason code must be at most ${REASON_CODE_MAX_LENGTH} characters`,
      });
    }

    const approver = values.approved_by_employee_id.trim();
    if (approver.length > 0 && !UUID_SCHEMA.safeParse(approver).success) {
      ctx.addIssue({
        code: z.ZodIssueCode.custom,
        path: ['approved_by_employee_id'],
        message: 'Approver employee ID must be a valid UUID',
      });
    }

    const selectedLines = values.lines.filter((line) => line.selected);
    if (selectedLines.length === 0) {
      ctx.addIssue({
        code: z.ZodIssueCode.custom,
        path: ['lines'],
        message: 'Select at least one return line',
      });
    } else if (selectedLines.length > MAX_RETURN_LINES) {
      ctx.addIssue({
        code: z.ZodIssueCode.custom,
        path: ['lines'],
        message: `A sales return can include at most ${MAX_RETURN_LINES} lines`,
      });
    }

    values.lines.forEach((line, index) => {
      if (!line.selected) {
        return;
      }

      if (
        !line.entered_uom_id ||
        !UUID_SCHEMA.safeParse(line.entered_uom_id).success
      ) {
        ctx.addIssue({
          code: z.ZodIssueCode.custom,
          path: ['lines', index, 'entered_uom_id'],
          message: 'Return unit is required',
        });
      }

      if (!line.entered_qty) {
        ctx.addIssue({
          code: z.ZodIssueCode.custom,
          path: ['lines', index, 'entered_qty'],
          message: 'Return quantity is required',
        });
        return;
      }

      const parsedQty = parsePositiveBaseQuantity(line.entered_qty);
      if (parsedQty === null) {
        ctx.addIssue({
          code: z.ZodIssueCode.custom,
          path: ['lines', index, 'entered_qty'],
          message:
            'Return quantity must be greater than 0 (up to 4 decimal places)',
        });
        return;
      }

      if (line.max_returnable_base <= 0) {
        ctx.addIssue({
          code: z.ZodIssueCode.custom,
          path: ['lines', index, 'entered_qty'],
          message: 'No remaining returnable quantity on this line',
        });
        return;
      }

      const computedBase = roundQuantity(parsedQty * line.conversion_to_base);
      if (computedBase > line.max_returnable_base + 1e-9) {
        ctx.addIssue({
          code: z.ZodIssueCode.custom,
          path: ['lines', index, 'entered_qty'],
          message: `Returning ${computedBase} base units exceeds remaining returnable quantity (${line.max_returnable_base})`,
        });
      }
    });
  });

export type SalesReturnFormValues = z.infer<typeof salesReturnFormSchema>;

const storedUnitReturnLine = z
  .object({
    invoice_line_id: UUID_SCHEMA,
    entered_uom_id: UUID_SCHEMA,
    entered_qty: z.number().finite().positive(),
    disposition: z.enum(SALES_RETURN_DISPOSITIONS),
  })
  .strict();

const storedLegacyReturnLine = z
  .object({
    invoice_line_id: UUID_SCHEMA,
    quantity_base: z.number().finite().positive(),
    disposition: z.enum(SALES_RETURN_DISPOSITIONS),
  })
  .strict();

const storedReturnRequest = z
  .object({
    invoice_id: UUID_SCHEMA,
    reason_code: z.string().min(1),
    lines: z
      .array(z.union([storedUnitReturnLine, storedLegacyReturnLine]))
      .min(1),
    approved_by_employee_id: UUID_SCHEMA.nullish(),
    refund_method: z.literal('CASH').optional(),
    issue_cash_refund: z.boolean().optional(),
    idempotency_key: z.string().nullish(),
  })
  .strict();

function isStoredReturnRequest(
  value: unknown
): value is CreateSalesReturnRequest {
  return storedReturnRequest.safeParse(value).success;
}

export function parsePendingReturn(
  signature: string,
  invoiceId: string
): CreateSalesReturnRequest | null {
  try {
    const value: unknown = JSON.parse(signature);
    // Keep the original field order and omitted fields for an exact replay.
    return isStoredReturnRequest(value) && value.invoice_id === invoiceId
      ? value
      : null;
  } catch {
    return null;
  }
}

export function createDefaultSalesReturnLine(
  invoiceLine: NormalizedSalesInvoiceLine,
  maxReturnableBase = invoiceLine.quantity_base
): SalesReturnLineFormValues {
  const conversion =
    invoiceLine.conversion_snapshot > 0 ? invoiceLine.conversion_snapshot : 1;
  const maxBase = Math.max(0, roundQuantity(maxReturnableBase));
  const isReturnable = maxBase > 0;

  return {
    selected: isReturnable,
    invoice_line_id: invoiceLine.invoice_line_id,
    entered_uom_id: invoiceLine.product_uom_id,
    entered_qty: isReturnable ? '1' : '',
    conversion_to_base: conversion,
    max_returnable_base: maxBase,
    disposition: 'RESTOCK',
  };
}

export function createDefaultSalesReturnFormValues(
  invoice: NormalizedSalesInvoice,
  canIssueCashRefund = Math.round(
    (invoice.paid_amount - invoice.refunded_amount) * 100
  ) /
    100 >
    0
): SalesReturnFormValues {
  return {
    invoice_id: invoice.invoice_id,
    reason_code: '',
    custom_reason: '',
    approved_by_employee_id: '',
    issue_cash_refund: canIssueCashRefund,
    lines: invoice.lines.map((line) => createDefaultSalesReturnLine(line)),
  };
}

/**
 * Converts validated form values into the strict OpenAPI `CreateSalesReturnRequest`
 * payload (`additionalProperties: false`). Emits unit-mode lines (`entered_uom_id`
 * + `entered_qty`) and strictly omits `quantity_base`, `batch_id`, and
 * `destination_location_id`.
 */
export function toCreateSalesReturnPayload(
  values: SalesReturnFormValues
): CreateSalesReturnRequest {
  const approvedBy = values.approved_by_employee_id.trim();
  const reasonChoice = values.reason_code.trim();
  const resolvedReason =
    reasonChoice === 'OTHER' ? values.custom_reason.trim() : reasonChoice;

  const lines: SalesReturnLineRequest[] = values.lines
    .filter((line) => line.selected)
    .map((line) => ({
      invoice_line_id: line.invoice_line_id.trim(),
      entered_uom_id: line.entered_uom_id.trim(),
      entered_qty: parsePositiveBaseQuantity(line.entered_qty) ?? 0,
      disposition: line.disposition,
    }));

  return {
    invoice_id: values.invoice_id.trim(),
    reason_code: resolvedReason,
    lines,
    approved_by_employee_id: approvedBy.length > 0 ? approvedBy : null,
    refund_method: 'CASH',
    issue_cash_refund: values.issue_cash_refund,
  };
}

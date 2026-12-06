import { z } from 'zod';
import { SALES_RETURN_DISPOSITIONS } from '../../../lib/api/salesNormalizers';
import type {
  CreateSalesReturnRequest,
  NormalizedSalesInvoice,
  ReturnDisposition,
  SalesReturnLineRequest,
} from '../../../types/api';

export const MAX_RETURN_LINES = 200;
export const REASON_CODE_MAX_LENGTH = 40;

const POSITIVE_DECIMAL_PATTERN = /^(?:\d+(?:\.\d+)?|\.\d+)$/;
const UUID_SCHEMA = z.string().uuid();

export interface DispositionOption {
  readonly value: ReturnDisposition;
  readonly label: string;
  readonly description: string;
}

export const RETURN_DISPOSITION_OPTIONS: readonly DispositionOption[] = [
  {
    value: 'RESTOCK',
    label: 'RESTOCK — Return to sellable inventory',
    description:
      'Returns units to sellable branch inventory at the original sale cost.',
  },
  {
    value: 'QUARANTINE',
    label: 'QUARANTINE — Hold in non-sellable quarantine',
    description:
      'Receives units into quarantine; does not increase sellable availability.',
  },
  {
    value: 'SCRAP',
    label: 'SCRAP — Damaged / scrap (SALES_RETURN_IN + SCRAP_OUT)',
    description:
      'Records SALES_RETURN_IN followed immediately by SCRAP_OUT (ending scrap balance 0).',
  },
] as const;

export const RETURN_DISPOSITION_DESCRIPTIONS: Readonly<
  Record<ReturnDisposition, string>
> = {
  RESTOCK: RETURN_DISPOSITION_OPTIONS[0].description,
  QUARANTINE: RETURN_DISPOSITION_OPTIONS[1].description,
  SCRAP: RETURN_DISPOSITION_OPTIONS[2].description,
};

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

export const salesReturnLineSchema = z
  .object({
    invoice_line_id: z
      .string()
      .trim()
      .min(1, 'Invoice line is required')
      .uuid('Invoice line ID must be a valid UUID'),
    quantity_base: z.string().trim(),
    disposition: z.enum(SALES_RETURN_DISPOSITIONS),
  })
  .superRefine((line, ctx) => {
    if (!line.quantity_base) {
      ctx.addIssue({
        code: z.ZodIssueCode.custom,
        path: ['quantity_base'],
        message: 'Return quantity (base units) is required',
      });
      return;
    }

    if (parsePositiveBaseQuantity(line.quantity_base) === null) {
      ctx.addIssue({
        code: z.ZodIssueCode.custom,
        path: ['quantity_base'],
        message: 'Return quantity must be a number greater than 0',
      });
    }
  });

export type SalesReturnLineFormValues = z.infer<typeof salesReturnLineSchema>;

export const salesReturnFormSchema = z
  .object({
    invoice_id: z
      .string()
      .trim()
      .min(1, 'Invoice is required')
      .uuid('Invoice ID must be a valid UUID'),
    reason_code: z
      .string()
      .trim()
      .min(1, 'Reason code is required')
      .max(
        REASON_CODE_MAX_LENGTH,
        `Reason code must be at most ${REASON_CODE_MAX_LENGTH} characters`
      ),
    approved_by_employee_id: z.string().trim(),
    issue_cash_refund: z.boolean(),
    lines: z
      .array(salesReturnLineSchema)
      .min(1, 'At least one return line is required')
      .max(
        MAX_RETURN_LINES,
        `A sales return can include at most ${MAX_RETURN_LINES} lines`
      ),
  })
  .superRefine((values, ctx) => {
    const approver = values.approved_by_employee_id.trim();
    if (approver.length > 0 && !UUID_SCHEMA.safeParse(approver).success) {
      ctx.addIssue({
        code: z.ZodIssueCode.custom,
        path: ['approved_by_employee_id'],
        message: 'Approver employee ID must be a valid UUID',
      });
    }
  });

export type SalesReturnFormValues = z.infer<typeof salesReturnFormSchema>;

const storedReturnRequest = z
  .object({
    invoice_id: UUID_SCHEMA,
    reason_code: z.string().min(1),
    lines: z
      .array(
        z
          .object({
            invoice_line_id: UUID_SCHEMA,
            quantity_base: z.number().finite().positive(),
            disposition: z.enum(SALES_RETURN_DISPOSITIONS),
          })
          .strict()
      )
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
  invoiceLineId = ''
): SalesReturnLineFormValues {
  return {
    invoice_line_id: invoiceLineId,
    quantity_base: '',
    disposition: 'RESTOCK',
  };
}

export function createDefaultSalesReturnFormValues(
  invoice: NormalizedSalesInvoice
): SalesReturnFormValues {
  const firstLineId = invoice.lines[0]?.invoice_line_id ?? '';
  return {
    invoice_id: invoice.invoice_id,
    reason_code: '',
    approved_by_employee_id: '',
    issue_cash_refund: true,
    lines: firstLineId ? [createDefaultSalesReturnLine(firstLineId)] : [],
  };
}

/**
 * Converts validated form values into the strict OpenAPI `CreateSalesReturnRequest`
 * payload (`additionalProperties: false`). Never sends `batch_id` or
 * `destination_location_id` — the backend selects both authoritatively.
 */
export function toCreateSalesReturnPayload(
  values: SalesReturnFormValues
): CreateSalesReturnRequest {
  const approvedBy = values.approved_by_employee_id.trim();

  const lines: SalesReturnLineRequest[] = values.lines.map((line) => ({
    invoice_line_id: line.invoice_line_id.trim(),
    quantity_base: parsePositiveBaseQuantity(line.quantity_base) ?? 0,
    disposition: line.disposition,
  }));

  return {
    invoice_id: values.invoice_id.trim(),
    reason_code: values.reason_code.trim(),
    lines,
    ...(approvedBy.length > 0 ? { approved_by_employee_id: approvedBy } : {}),
    refund_method: 'CASH',
    issue_cash_refund: values.issue_cash_refund,
  };
}

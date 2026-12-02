import { z } from 'zod';
import { ApiClientError } from '../../../lib/api/client';
import {
  posSessionStorage,
  type PosPendingAttemptRecord,
  type PosPendingAttemptScope,
} from '../../../lib/api/posSessionStorage';
import type { CompleteSalesOrderRequest, SalesOrder } from '../../../types/api';
import {
  computeRepricingDiffs,
  findMatchingOrderLineIndex,
  toOrderLineFormValue,
  type PickedCatalogLineInput,
  type RepricingSummary,
  type SalesOrderLineFormValues,
  type SalesOrderLinesFormValues,
} from './salesOrderSchema';

export const CHECKOUT_OPERATION = 'sales-orders:complete' as const;
export const CHECKOUT_NOTE_MAX_LENGTH = 500;

const UNSIGNED_DECIMAL_PATTERN = /^(?:\d+(?:\.\d+)?|\.\d+)$/;
const MORE_THAN_TWO_DECIMALS_PATTERN = /\.\d{3,}$/;

function isPlainRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value);
}

/**
 * Checks that a finite number has at most 2 decimal places (integer cents).
 */
export function hasAtMostTwoDecimals(value: number): boolean {
  if (!Number.isFinite(value)) {
    return false;
  }
  return Math.abs(value * 100 - Math.round(value * 100)) < 1e-9;
}

/**
 * Parses a positive finite numeric string into a JS `number`.
 * Rejects empty strings, non-decimals, zero, negative numbers, `NaN`, and `Infinity`.
 */
export function parseCashAmount(raw: string): number | null {
  const trimmed = raw.trim();
  if (!UNSIGNED_DECIMAL_PATTERN.test(trimmed)) {
    return null;
  }
  const parsed = Number(trimmed);
  if (!Number.isFinite(parsed) || parsed <= 0) {
    return null;
  }
  return parsed;
}

/**
 * Parses a positive finite cash input string that also has at most 2 decimal places.
 */
export function parseValidTwoDecimalCash(raw: string): number | null {
  const trimmed = raw.trim();
  if (MORE_THAN_TWO_DECIMALS_PATTERN.test(trimmed)) {
    return null;
  }
  const parsed = parseCashAmount(trimmed);
  if (parsed === null || !hasAtMostTwoDecimals(parsed)) {
    return null;
  }
  return Math.round(parsed * 100) / 100;
}

/**
 * Pure cent-rounding helper strictly for UI change preview (`STAGE-2-FRONTEND-PLAN.md §2`).
 * Authoritative invoice, tendered, and change figures after commit come from the server response.
 */
export function calculateChangePreview(
  paidAmount: number,
  grandTotal: number
): number {
  if (!Number.isFinite(paidAmount) || !Number.isFinite(grandTotal)) {
    return 0;
  }
  const rounded = Math.round((paidAmount - grandTotal) * 100) / 100;
  return Object.is(rounded, -0) ? 0 : rounded;
}

/**
 * Builds the full-cash POS checkout Zod schema parameterized by the draft order's
 * server-computed `estimated_grand_total`.
 */
export function createCashCheckoutSchema(grandTotal: number) {
  const minimumDue =
    Number.isFinite(grandTotal) && grandTotal > 0
      ? Math.round(grandTotal * 100) / 100
      : 0;

  return z.object({
    paid_amount: z
      .string()
      .trim()
      .min(1, 'Paid amount is required')
      .superRefine((raw, ctx) => {
        if (!UNSIGNED_DECIMAL_PATTERN.test(raw)) {
          ctx.addIssue({
            code: z.ZodIssueCode.custom,
            message: 'Paid amount must be a valid positive number',
          });
          return;
        }

        const parsed = Number(raw);
        if (!Number.isFinite(parsed) || parsed <= 0) {
          ctx.addIssue({
            code: z.ZodIssueCode.custom,
            message: 'Paid amount must be greater than 0',
          });
          return;
        }

        if (
          MORE_THAN_TWO_DECIMALS_PATTERN.test(raw) ||
          !hasAtMostTwoDecimals(parsed)
        ) {
          ctx.addIssue({
            code: z.ZodIssueCode.custom,
            message: 'Paid amount may have at most 2 decimal places',
          });
          return;
        }

        if (Math.round(parsed * 100) < Math.round(minimumDue * 100)) {
          ctx.addIssue({
            code: z.ZodIssueCode.custom,
            message: `Paid amount must be at least ${minimumDue.toFixed(2)} for full cash settlement`,
          });
        }
      }),
    note: z
      .string()
      .trim()
      .max(
        CHECKOUT_NOTE_MAX_LENGTH,
        `Note must be at most ${CHECKOUT_NOTE_MAX_LENGTH} characters`
      ),
  });
}

export type CashCheckoutFormValues = z.infer<
  ReturnType<typeof createCashCheckoutSchema>
>;

/**
 * Converts validated checkout form values into a strict `CompleteSalesOrderRequest`
 * (`{ method: 'CASH', cash_tendered_amount, note? }`) matching `/contracts/schemas/sales.json`.
 */
export function toCompleteSalesOrderPayload(
  values: CashCheckoutFormValues
): CompleteSalesOrderRequest {
  const cashTenderedAmount = parseValidTwoDecimalCash(values.paid_amount);
  if (cashTenderedAmount === null) {
    throw new Error('Paid amount must be a valid positive 2-decimal number.');
  }

  const trimmedNote = values.note.trim();
  return trimmedNote.length > 0
    ? {
        method: 'CASH',
        cash_tendered_amount: cashTenderedAmount,
        note: trimmedNote,
      }
    : {
        method: 'CASH',
        cash_tendered_amount: cashTenderedAmount,
      };
}

/**
 * Safely parses a stored `CompleteSalesOrderRequest` signature from a pending
 * `posSessionStorage` attempt record so interrupted checkouts pre-fill cleanly.
 */
export function parsePendingCheckoutSignature(
  signature: string
): CompleteSalesOrderRequest | null {
  const trimmed = signature.trim();
  if (!trimmed) {
    return null;
  }

  let parsed: unknown;
  try {
    parsed = JSON.parse(trimmed);
  } catch {
    return null;
  }

  if (!isPlainRecord(parsed)) {
    return null;
  }

  const rawCash = parsed.cash_tendered_amount;
  if (
    typeof rawCash !== 'number' ||
    !Number.isFinite(rawCash) ||
    rawCash <= 0 ||
    !hasAtMostTwoDecimals(rawCash)
  ) {
    return null;
  }

  if (parsed.method !== undefined && parsed.method !== 'CASH') {
    return null;
  }

  let note: string | undefined;
  if (typeof parsed.note === 'string' && parsed.note.trim().length > 0) {
    note = parsed.note.trim();
  } else if (parsed.note !== undefined && parsed.note !== null) {
    return null;
  }

  const normalizedCash = Math.round(rawCash * 100) / 100;
  return note !== undefined
    ? { method: 'CASH', cash_tendered_amount: normalizedCash, note }
    : { method: 'CASH', cash_tendered_amount: normalizedCash };
}

/**
 * Checks whether a candidate `CompleteSalesOrderRequest` semantically matches
 * a stored pending attempt (independent of JSON property ordering).
 */
export function doesPayloadMatchPendingAttempt(
  payload: CompleteSalesOrderRequest,
  attempt: PosPendingAttemptRecord | null
): boolean {
  if (!attempt) {
    return false;
  }
  const parsed = parsePendingCheckoutSignature(attempt.signature);
  if (!parsed) {
    return false;
  }
  const sameAmount =
    Math.round(payload.cash_tendered_amount * 100) ===
    Math.round(parsed.cash_tendered_amount * 100);
  const payloadNote = payload.note?.trim() || null;
  const parsedNote = parsed.note?.trim() || null;
  return sameAmount && payloadNote === parsedNote;
}

/**
 * Scoping guard for global POS hotkeys (`DESIGN.md §4`): ignores function keys
 * while focus is inside `<input>`, `<textarea>`, `<select>`, or `contentEditable`.
 */
export function isEditableKeyboardTarget(target: EventTarget | null): boolean {
  if (!(target instanceof HTMLElement)) {
    return false;
  }
  const tagName = target.tagName;
  if (tagName === 'INPUT' || tagName === 'TEXTAREA' || tagName === 'SELECT') {
    return true;
  }
  return (
    target.isContentEditable ||
    target.contentEditable === 'true' ||
    target.getAttribute('contenteditable') === 'true' ||
    target.closest('[contenteditable="true"]') !== null
  );
}

/**
 * Evaluates repricing deltas after saving updated draft lines, returning `null`
 * when no pricing or grand-total changes occurred.
 */
export function evaluateSavedDraftRepricing(
  previousOrder: SalesOrder,
  updatedOrder: SalesOrder,
  submittedValues: SalesOrderLinesFormValues
): RepricingSummary | null {
  const previewMap = new Map<string, number | null>(
    submittedValues.lines.map((line) => [
      `${line.product_id}:${line.product_uom_id}`,
      line.unit_price_preview ?? null,
    ])
  );
  const diff = computeRepricingDiffs(previousOrder, updatedOrder, previewMap);
  return diff.hasChanges ? diff : null;
}

/**
 * Merges or appends a picked catalog item into an existing draft line array.
 */
export function upsertPickedOrderLine(
  watchedLines: readonly SalesOrderLineFormValues[],
  picked: PickedCatalogLineInput,
  update: (index: number, value: SalesOrderLineFormValues) => void,
  append: (value: SalesOrderLineFormValues) => void
): void {
  const idx = findMatchingOrderLineIndex(
    watchedLines,
    picked.productId,
    picked.productUomId
  );
  if (idx >= 0) {
    update(idx, toOrderLineFormValue(picked, watchedLines[idx]));
  } else {
    append(toOrderLineFormValue(picked));
  }
}

const DEFINITIVE_NON_RETRYABLE_STATUSES = new Set([400, 403, 404, 409, 422]);

/**
 * Resolves an explicit Idempotency-Key override ONLY when a pending attempt
 * matches semantically (`cash_tendered_amount` + `note`) with a different JSON key order.
 */
export function resolveExplicitPendingCheckoutKey(
  scope: Omit<PosPendingAttemptScope, 'signature'>,
  payload: CompleteSalesOrderRequest
): string | undefined {
  const current = posSessionStorage.getPendingAttempt(scope);
  if (
    current &&
    doesPayloadMatchPendingAttempt(payload, current) &&
    JSON.stringify(payload) !== current.signature
  ) {
    return current.idempotencyKey;
  }
  return undefined;
}

export function clearExplicitAttemptIfDefinitiveError(
  scope: Omit<PosPendingAttemptScope, 'signature'>,
  explicitKey: string | undefined,
  error: unknown
): void {
  if (
    explicitKey &&
    error instanceof ApiClientError &&
    error.status !== undefined &&
    DEFINITIVE_NON_RETRYABLE_STATUSES.has(error.status)
  ) {
    posSessionStorage.clearPendingAttempt(scope);
  }
}

export function buildDefaultCheckoutFormValues(
  pendingAttempt: PosPendingAttemptRecord | null
): CashCheckoutFormValues {
  const parsed = pendingAttempt
    ? parsePendingCheckoutSignature(pendingAttempt.signature)
    : null;
  return {
    paid_amount: parsed ? parsed.cash_tendered_amount.toFixed(2) : '',
    note: parsed?.note ?? '',
  };
}

export function buildCheckoutAttemptScope(order: SalesOrder) {
  return {
    branchId: order.branch_id,
    operation: CHECKOUT_OPERATION,
    entityId: order.sales_order_id,
  };
}

export const EMPTY_LINE_SHORTAGES: ReadonlyMap<number, string> = new Map();

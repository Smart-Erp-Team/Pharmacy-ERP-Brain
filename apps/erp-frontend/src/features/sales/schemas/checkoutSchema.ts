import { hasAtMostTwoDecimals } from '../../../lib/formatCurrencyAmount';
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
export const CHECKOUT_NOTE_OTHER = 'OTHER' as const;

export const CHECKOUT_NOTE_PRESETS = [
  'Exact cash received',
  'Large bill / change given',
  'Customer split / mixed settlement',
  'Home delivery cash collection',
  'Corporate / insurance co-pay',
] as const;

export const CHECKOUT_NOTE_OPTIONS = [
  { value: '', label: 'None (No note)' },
  ...CHECKOUT_NOTE_PRESETS.map((value) => ({ value, label: value })),
  { value: CHECKOUT_NOTE_OTHER, label: 'Other (Custom note...)' },
] as const;

export const EGYPT_BANKNOTES = [5, 10, 20, 50, 100, 200] as const;
const EGYPT_CASH_ANCHORS = [10, 20, 50, 100, 150, 200] as const;

export function quickCashAmounts(
  grandTotal: number,
  currency: string = 'EGP'
): number[] {
  if (!currency.trim() || !Number.isFinite(grandTotal)) return [];
  const totalCents = Math.round(grandTotal * 100);
  if (totalCents <= 0) return [];

  const base = Math.floor(totalCents / 20000) * 200;
  const remCents = totalCents - base * 100;
  if (remCents === 0) return [];
  const rem = remCents / 100;

  const candidates = new Set<number>();
  for (const anchor of EGYPT_CASH_ANCHORS) {
    if (anchor === 150 && rem <= 100) continue;
    if (anchor > rem) {
      candidates.add(anchor);
    }
  }

  // Include at most one nearest 10-EGP round-up when strictly > 10 EGP below the next milestone.
  const nextTen = Math.ceil(remCents / 1000) * 10;
  if (rem > 10 && nextTen > rem && !candidates.has(nextTen)) {
    const nextMilestone = EGYPT_CASH_ANCHORS.find(
      (anchor) => anchor > nextTen && (anchor !== 150 || rem > 100)
    );
    if (nextMilestone !== undefined && nextMilestone - nextTen > 10) {
      candidates.add(nextTen);
    }
  }

  return [...candidates]
    .map((amount) => base + amount)
    .sort((a, b) => a - b)
    .slice(0, 4);
}

const UNSIGNED_DECIMAL_PATTERN = /^(?:\d+(?:\.\d+)?|\.\d+)$/;
const MORE_THAN_TWO_DECIMALS_PATTERN = /\.\d{3,}$/;

function isPlainRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value);
}

export { hasAtMostTwoDecimals };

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
  // Number() can round a long decimal string before we validate its cents.
  const [whole = '', fraction = ''] = trimmed.split('.');
  const digits = (whole + fraction.padEnd(2, '0')).replace(/^0+/, '');
  return String(Math.round(parsed * 100)) === digits ? parsed : null;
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
  const isPositiveTotal = Number.isFinite(grandTotal) && grandTotal > 0;
  const minimumDue = isPositiveTotal ? Math.round(grandTotal * 100) / 100 : 0;

  return z.object({
    paid_amount: z
      .string()
      .trim()
      .min(1, 'Paid amount is required')
      .superRefine((raw, ctx) => {
        if (!isPositiveTotal) {
          ctx.addIssue({
            code: z.ZodIssueCode.custom,
            message: 'Order total must be greater than zero to check out',
          });
          return;
        }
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

        if (parseValidTwoDecimalCash(raw) === null) {
          ctx.addIssue({
            code: z.ZodIssueCode.custom,
            message: MORE_THAN_TWO_DECIMALS_PATTERN.test(raw)
              ? 'Paid amount may have at most 2 decimal places'
              : 'Paid amount is too large to represent exactly in cents',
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
    note_choice: z
      .string()
      .refine(
        (value) =>
          CHECKOUT_NOTE_OPTIONS.some((option) => option.value === value),
        'Select a payment note option.'
      ),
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
 * Resolves the effective payment note from the preset dropdown and optional
 * custom text input. Never returns the sentinel `'OTHER'` value.
 */
export function resolveCheckoutNote(
  values: Pick<CashCheckoutFormValues, 'note_choice' | 'note'>
): string {
  if (values.note_choice === CHECKOUT_NOTE_OTHER) {
    return values.note.trim();
  }
  return values.note_choice.trim();
}

export function noteToCheckoutFormFields(note: string | null | undefined): {
  note_choice: string;
  note: string;
} {
  const trimmed = note?.trim() ?? '';
  if (!trimmed) {
    return { note_choice: '', note: '' };
  }
  if (CHECKOUT_NOTE_PRESETS.some((preset) => preset === trimmed)) {
    return { note_choice: trimmed, note: '' };
  }
  return { note_choice: CHECKOUT_NOTE_OTHER, note: trimmed };
}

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

  const trimmedNote = resolveCheckoutNote(values);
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
 * when unit prices and tax rates match their baselines.
 */
export function evaluateSavedDraftRepricing(
  previousOrder: SalesOrder,
  updatedOrder: SalesOrder,
  submittedValues: SalesOrderLinesFormValues
): RepricingSummary | null {
  const diff = computeRepricingDiffs(
    previousOrder,
    updatedOrder,
    submittedValues.lines
  );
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

// Changed cash or note must never overwrite a pending replay key. For matching
// JSON the existing mutation manages the key, including cleanup on success.
export function resolvePendingCheckout(
  payload: CompleteSalesOrderRequest,
  pending: PosPendingAttemptRecord | null
) {
  if (!pending) return {};
  if (doesPayloadMatchPendingAttempt(payload, pending)) {
    return {
      explicitKey:
        JSON.stringify(payload) === pending.signature
          ? undefined
          : pending.idempotencyKey,
    };
  }
  return {
    conflict: {
      title: 'Pending payment changed',
      message: parsePendingCheckoutSignature(pending.signature)
        ? 'Restore the original amount and note before retrying this checkout.'
        : 'This pending payment cannot be read. Verify the invoice before attempting another payment.',
    },
  };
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
    error.status !== 403 &&
    error.status !== 404 &&
    error.code !== 'IDEMPOTENCY_MISMATCH' &&
    DEFINITIVE_NON_RETRYABLE_STATUSES.has(error.status)
  ) {
    posSessionStorage.clearPendingAttempt(scope);
  }
}

export function buildDefaultCheckoutFormValues(
  pendingAttempt: PosPendingAttemptRecord | null,
  grandTotal?: number
): CashCheckoutFormValues {
  const parsed = pendingAttempt
    ? parsePendingCheckoutSignature(pendingAttempt.signature)
    : null;
  const noteFields = noteToCheckoutFormFields(parsed?.note);
  const prefillAmount = parsed
    ? parsed.cash_tendered_amount.toFixed(2)
    : typeof grandTotal === 'number' &&
        Number.isFinite(grandTotal) &&
        grandTotal > 0
      ? grandTotal.toFixed(2)
      : '';
  return {
    paid_amount: prefillAmount,
    ...noteFields,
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

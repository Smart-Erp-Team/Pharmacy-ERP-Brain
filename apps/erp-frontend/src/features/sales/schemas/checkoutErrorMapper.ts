import axios from 'axios';
import {
  formatApiErrorText,
  formatFriendlyApiErrorMessage,
  formatRuntimeModeMismatchMessage,
  formatTransportErrorMessage,
  getRuntimeModeMismatchKind,
  getServerSupportTraceId,
  isTechnicalProtocolField,
  normalizeWireFieldPath,
} from '../../../lib/api/errorFormatting';
import type { Path, UseFormSetError } from 'react-hook-form';
import { ApiClientError } from '../../../lib/api/client';
import type { SalesOrderLine } from '../../../types/api';
import type { CashCheckoutFormValues } from './checkoutSchema';

const CHECKOUT_LINE_FIELD_PATTERN =
  /^lines(?:\[(\d+)\]|\.(\d+))(?:$|\.[a-z_]+)$/;
const UUID_GLOBAL_PATTERN =
  /\b[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}\b/gi;
const BACKEND_SHORTAGE_PATTERN =
  /requested\s+([\d.]+)\s+base units(?:\s+for\s+product\s+[^\s;.,]+)?[;,]?\s*only\s+([\d.]+)\s+eligible sellable base units available\.?/i;
const PRODUCT_UUID_PHRASE_PATTERN =
  /\bfor\s+product\s+[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}\b/gi;

export interface CheckoutShortageEntry {
  readonly index: number;
  readonly label: string;
  readonly detail: string;
}

export interface MapCheckoutApiErrorOptions {
  readonly orderLines?: readonly SalesOrderLine[];
  readonly useCustomNoteField?: boolean;
}

export function formatOrderLineLabel(
  line: SalesOrderLine | undefined,
  lineIndex: number
): string {
  const name = line?.product_name?.trim();
  const sku = line?.product_sku?.trim();
  if (name && sku) return `${name} (${sku})`;
  if (name) return name;
  if (sku) return sku;
  return `Line ${lineIndex + 1}`;
}

/**
 * Strips raw trace markers and product UUIDs from a line shortage message,
 * converting backend FEFO shortage strings into readable product-level copy.
 */
export function sanitizeLineShortageIssue(
  rawIssue: string,
  line: SalesOrderLine | undefined,
  lineIndex: number
): string {
  const cleaned = formatApiErrorText(rawIssue, 'Insufficient sellable stock.');
  const label = formatOrderLineLabel(line, lineIndex);
  const backendMatch = BACKEND_SHORTAGE_PATTERN.exec(cleaned);
  if (backendMatch) {
    const requested = backendMatch[1] ?? '';
    const available = backendMatch[2] ?? '';
    return `Requested ${requested}, available ${available} base units for ${label}.`;
  }
  const hasProductUuidPhrase = PRODUCT_UUID_PHRASE_PATTERN.test(cleaned);
  PRODUCT_UUID_PHRASE_PATTERN.lastIndex = 0;
  let replaced = cleaned;
  if (hasProductUuidPhrase) {
    replaced = replaced.replace(PRODUCT_UUID_PHRASE_PATTERN, `for ${label}`);
  }
  replaced = replaced.replace(UUID_GLOBAL_PATTERN, label);
  return replaced;
}

export function sanitizeLineShortageMap(
  shortages: ReadonlyMap<number, string>,
  orderLines: readonly SalesOrderLine[]
): Map<number, string> {
  const sanitized = new Map<number, string>();
  for (const [index, issue] of shortages.entries()) {
    sanitized.set(
      index,
      sanitizeLineShortageIssue(issue, orderLines[index], index)
    );
  }
  return sanitized;
}

export function buildCheckoutShortageEntries(
  shortages: ReadonlyMap<number, string>,
  orderLines: readonly SalesOrderLine[]
): CheckoutShortageEntry[] {
  return Array.from(shortages.entries())
    .sort(([left], [right]) => left - right)
    .map(([index, rawIssue]) => ({
      index,
      label: formatOrderLineLabel(orderLines[index], index),
      detail: sanitizeLineShortageIssue(rawIssue, orderLines[index], index),
    }));
}

/**
 * Extracts the zero-based order line index from backend error detail paths
 * such as `lines[0].quantity`, `lines[2].entered_qty`, `lines.1.quantity`, or `lines[0]`.
 */
export function extractCheckoutLineIndex(field: string): number | null {
  const match = CHECKOUT_LINE_FIELD_PATTERN.exec(field.trim());
  if (!match) {
    return null;
  }
  const rawIndex = match[1] ?? match[2] ?? '';
  const parsed = Number.parseInt(rawIndex, 10);
  return Number.isInteger(parsed) && parsed >= 0 ? parsed : null;
}

/**
 * Maps wire-level `CompleteSalesOrderRequest` field names (`cash_tendered_amount`,
 * `paid_amount`, `note`) onto `CashCheckoutFormValues` paths.
 */
export function mapCheckoutFormField(
  field: string,
  useCustomNoteField = true
): Path<CashCheckoutFormValues> | null {
  const trimmed = field.trim();
  if (trimmed === 'cash_tendered_amount' || trimmed === 'paid_amount') {
    return 'paid_amount';
  }
  if (trimmed === 'note') {
    return useCustomNoteField ? 'note' : 'note_choice';
  }
  return null;
}

export interface MappedCheckoutError {
  readonly supportRef?: string;
  readonly bannerTitle: string;
  readonly bannerMessage: string | null;
  readonly lineErrors: Map<number, string>;
  readonly isOutOfStock: boolean;
  readonly shouldRefetchOrder: boolean;
}

/**
 * Maps `POST /api/v1/sales-orders/{id}/complete` errors into:
 * - `lineErrors: Map<number, string>` for every `409 OUT_OF_STOCK` `lines[i].*` shortage
 * - RHF field errors (`paid_amount` / `note`) on `422 VALIDATION_ERROR`
 * - Structured banner alerts for `409 INVALID_STATE_TRANSITION`, `409 IDEMPOTENCY_MISMATCH`,
 *   `403`, `404`, `5xx`, and network failures (preserving `trace_id` when available).
 */
export function mapCheckoutApiError(
  error: unknown,
  setError?: UseFormSetError<CashCheckoutFormValues>,
  fallbackMessage = 'Unable to complete cash checkout. Please retry.',
  options?: MapCheckoutApiErrorOptions
): MappedCheckoutError {
  const lineErrors = new Map<number, string>();

  if (!(error instanceof ApiClientError)) {
    const message = axios.isAxiosError(error)
      ? formatTransportErrorMessage(error, fallbackMessage)
      : error instanceof Error && error.message.trim().length > 0
        ? error.message
        : fallbackMessage;
    return {
      bannerTitle: 'Network or connection error',
      bannerMessage: message,
      lineErrors,
      isOutOfStock: false,
      shouldRefetchOrder: false,
    };
  }

  const runtimeMismatch = getRuntimeModeMismatchKind(error);
  if (runtimeMismatch) {
    return {
      bannerTitle:
        runtimeMismatch === 'cloud-only'
          ? 'Central Office required'
          : 'Branch terminal required',
      bannerMessage: formatRuntimeModeMismatchMessage(runtimeMismatch),
      lineErrors,
      isOutOfStock: false,
      shouldRefetchOrder: false,
    };
  }

  let mappedFormField = false;
  const unmappedIssues: string[] = [];

  for (const detail of error.details) {
    const field = normalizeWireFieldPath(detail.field);
    const issue = formatApiErrorText(detail.issue);
    if (!field) {
      unmappedIssues.push(detail.issue);
      continue;
    }

    if (isTechnicalProtocolField(field)) {
      continue;
    }

    const lineIndex = extractCheckoutLineIndex(field);
    if (lineIndex !== null) {
      const sanitizedIssue = options?.orderLines
        ? sanitizeLineShortageIssue(
            issue,
            options.orderLines[lineIndex],
            lineIndex
          )
        : issue;
      const existing = lineErrors.get(lineIndex);
      lineErrors.set(
        lineIndex,
        existing ? `${existing} ${sanitizedIssue}` : sanitizedIssue
      );
      continue;
    }

    const formPath = mapCheckoutFormField(
      field,
      options?.useCustomNoteField ?? true
    );
    if (formPath && setError) {
      setError(formPath, { type: 'server', message: issue });
      mappedFormField = true;
    } else if (formPath) {
      mappedFormField = true;
    } else {
      unmappedIssues.push(detail.issue);
    }
  }

  const hasUnmappedDetail = unmappedIssues.length > 0;
  const bannerMessage = formatFriendlyApiErrorMessage(
    error,
    fallbackMessage,
    unmappedIssues
  );

  if (error.code === 'OUT_OF_STOCK') {
    return {
      bannerTitle: 'Insufficient sellable stock',
      bannerMessage,
      lineErrors,
      isOutOfStock: true,
      shouldRefetchOrder: true,
    };
  }

  if (error.code === 'INVALID_STATE_TRANSITION') {
    return {
      bannerTitle: 'Order state changed',
      bannerMessage,
      lineErrors,
      isOutOfStock: false,
      shouldRefetchOrder: true,
    };
  }

  if (error.code === 'IDEMPOTENCY_MISMATCH') {
    return {
      bannerTitle: 'Payment details changed',
      bannerMessage:
        'A previous payment attempt used different details. Restore the original amount and note or verify the invoice before retrying.',
      lineErrors,
      isOutOfStock: false,
      shouldRefetchOrder: false,
    };
  }

  if (error.code === 'FORBIDDEN_BRANCH' || error.status === 403) {
    return {
      bannerTitle:
        error.code === 'FORBIDDEN_BRANCH'
          ? 'Branch access restricted'
          : 'Checkout not permitted',
      bannerMessage,
      lineErrors,
      isOutOfStock: false,
      shouldRefetchOrder: false,
    };
  }

  if (error.code === 'NOT_FOUND' || error.status === 404) {
    return {
      bannerTitle: 'Sales order not available for checkout',
      bannerMessage,
      lineErrors,
      isOutOfStock: false,
      shouldRefetchOrder: false,
    };
  }

  if (
    (error.code === 'VALIDATION_ERROR' || error.status === 422) &&
    mappedFormField &&
    !hasUnmappedDetail &&
    lineErrors.size === 0
  ) {
    return {
      bannerTitle: 'Checkout validation failed',
      bannerMessage: null,
      lineErrors,
      isOutOfStock: false,
      shouldRefetchOrder: false,
    };
  }

  return {
    supportRef: getServerSupportTraceId(error),
    bannerTitle: 'Unable to complete cash checkout',
    bannerMessage,
    lineErrors,
    isOutOfStock: false,
    shouldRefetchOrder: error.status === 409,
  };
}

import type { Path, UseFormSetError } from 'react-hook-form';
import { ApiClientError } from '../../../lib/api/client';
import type { CashCheckoutFormValues } from './checkoutSchema';

const CHECKOUT_LINE_FIELD_PATTERN =
  /^lines(?:\[(\d+)\]|\.(\d+))(?:$|\.[a-z_]+)$/;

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
  field: string
): Path<CashCheckoutFormValues> | null {
  const trimmed = field.trim();
  if (trimmed === 'cash_tendered_amount' || trimmed === 'paid_amount') {
    return 'paid_amount';
  }
  if (trimmed === 'note') {
    return 'note';
  }
  return null;
}

function formatMessageWithTrace(error: ApiClientError): string {
  const traceSuffix =
    error.trace_id && error.trace_id.trim().length > 0
      ? ` (Trace: ${error.trace_id.trim()})`
      : '';
  return `${error.message}${traceSuffix}`;
}

export interface MappedCheckoutError {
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
  fallbackMessage = 'Unable to complete cash checkout. Please retry.'
): MappedCheckoutError {
  const lineErrors = new Map<number, string>();

  if (!(error instanceof ApiClientError)) {
    const message =
      error instanceof Error && error.message.trim().length > 0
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

  let mappedFormField = false;
  let hasUnmappedDetail = false;

  for (const detail of error.details) {
    const field = detail.field.trim();
    if (!field) {
      hasUnmappedDetail = true;
      continue;
    }

    const lineIndex = extractCheckoutLineIndex(field);
    if (lineIndex !== null) {
      const existing = lineErrors.get(lineIndex);
      lineErrors.set(
        lineIndex,
        existing ? `${existing} ${detail.issue}` : detail.issue
      );
      continue;
    }

    const formPath = mapCheckoutFormField(field);
    if (formPath && setError) {
      setError(formPath, { type: 'server', message: detail.issue });
      mappedFormField = true;
    } else if (formPath) {
      mappedFormField = true;
    } else {
      hasUnmappedDetail = true;
    }
  }

  const withTrace = formatMessageWithTrace(error);

  if (error.code === 'OUT_OF_STOCK') {
    return {
      bannerTitle: 'Insufficient sellable stock',
      bannerMessage: withTrace,
      lineErrors,
      isOutOfStock: true,
      shouldRefetchOrder: true,
    };
  }

  if (error.code === 'INVALID_STATE_TRANSITION') {
    return {
      bannerTitle: 'Order state changed',
      bannerMessage: withTrace,
      lineErrors,
      isOutOfStock: false,
      shouldRefetchOrder: true,
    };
  }

  if (error.code === 'IDEMPOTENCY_MISMATCH') {
    return {
      bannerTitle: 'Idempotency key conflict',
      bannerMessage: withTrace,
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
      bannerMessage: withTrace,
      lineErrors,
      isOutOfStock: false,
      shouldRefetchOrder: false,
    };
  }

  if (error.code === 'NOT_FOUND' || error.status === 404) {
    return {
      bannerTitle: 'Sales order not available for checkout',
      bannerMessage: withTrace,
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
    bannerTitle: 'Unable to complete cash checkout',
    bannerMessage: withTrace,
    lineErrors,
    isOutOfStock: false,
    shouldRefetchOrder: error.status === 409,
  };
}

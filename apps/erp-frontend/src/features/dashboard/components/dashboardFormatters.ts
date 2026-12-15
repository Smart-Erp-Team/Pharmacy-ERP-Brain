import { formatApiErrorMessage } from '../../../lib/api/errorFormatting';
import { ApiClientError } from '../../../lib/api/client';

export type InventoryAlertStatus =
  'LOW_STOCK' | 'OUT_OF_STOCK' | 'NEAR_EXPIRY' | 'EXPIRED';

const CURRENCY_FORMATTER = new Intl.NumberFormat('en-US', {
  minimumFractionDigits: 2,
  maximumFractionDigits: 2,
});

const INTEGER_FORMATTER = new Intl.NumberFormat('en-US', {
  maximumFractionDigits: 0,
});

/**
 * Formats a numeric currency amount supplied by `GET /api/v1/dashboard/overview`
 * with the server-provided `currency_code`. Never substitutes invalid values with `0`.
 */
export function formatDashboardCurrency(
  value: number,
  currencyCode: string
): string {
  if (!Number.isFinite(value)) {
    return 'Unavailable';
  }
  const normalizedCode = currencyCode.trim();
  const formatted = CURRENCY_FORMATTER.format(Math.abs(value));
  const prefix = value < 0 ? '-' : '';
  return normalizedCode
    ? `${prefix}${normalizedCode} ${formatted}`
    : `${prefix}${formatted}`;
}

/**
 * Formats a non-negative integer count supplied by the dashboard overview API.
 * Never substitutes invalid values with `0`.
 */
export function formatDashboardCount(value: number): string {
  if (!Number.isFinite(value)) {
    return 'Unavailable';
  }
  return INTEGER_FORMATTER.format(value);
}

/**
 * Formats an invoice count label with proper singular/plural agreement.
 */
export function formatInvoiceCount(count: number): string {
  const formatted = formatDashboardCount(count);
  if (formatted === 'Unavailable') {
    return formatted;
  }
  return `${formatted} ${count === 1 ? 'invoice' : 'invoices'}`;
}

/**
 * Builds an Inventory stock-status deep link strictly from the `inventoryPath`
 * prop passed down from `routes/router.tsx` (never hardcoded).
 */
export function buildInventoryStatusPath(
  inventoryPath: string,
  stockStatus: InventoryAlertStatus
): string {
  return `${inventoryPath}?stock_status=${stockStatus}`;
}

/**
 * Safely extracts a user-facing error message from an unknown thrown value.
 */
export function extractDashboardErrorMessage(
  error: unknown,
  fallback: string
): string {
  if (error instanceof ApiClientError) {
    return formatApiErrorMessage(error, fallback);
  }
  if (error instanceof Error && error.message.trim()) {
    return error.message;
  }
  return fallback;
}

import { formatFriendlyApiErrorMessage } from '../../../lib/api/errorFormatting';

export type InventoryAlertStatus =
  'LOW_STOCK' | 'OUT_OF_STOCK' | 'NEAR_EXPIRY' | 'EXPIRED';

const INTEGER_FORMATTER = new Intl.NumberFormat('en-US', {
  maximumFractionDigits: 0,
});

const BUSINESS_DATE_FORMATTER = new Intl.DateTimeFormat('en-US', {
  month: 'short',
  day: 'numeric',
  year: 'numeric',
});

export { formatCurrencyAmount as formatDashboardCurrency } from '../../../lib/formatCurrencyAmount';

/**
 * Parses a `YYYY-MM-DD` business date strictly in local calendar time
 * (never `new Date('YYYY-MM-DD')` which shifts a day back in negative-UTC zones).
 */
export function parseLocalBusinessDate(
  isoDate: string | null | undefined
): Date | null {
  const trimmed = isoDate?.trim() ?? '';
  const match = /^(\d{4})-(\d{2})-(\d{2})$/.exec(trimmed);
  if (!match) {
    return null;
  }
  const year = Number(match[1]);
  const month = Number(match[2]);
  const day = Number(match[3]);
  const date = new Date(year, month - 1, day);
  if (
    date.getFullYear() !== year ||
    date.getMonth() !== month - 1 ||
    date.getDate() !== day
  ) {
    return null;
  }
  return date;
}

/**
 * Formats a `YYYY-MM-DD` business date for display using local calendar parsing.
 */
export function formatBusinessDateLabel(
  isoDate: string | null | undefined
): string {
  const parsed = parseLocalBusinessDate(isoDate);
  if (!parsed) {
    return isoDate?.trim() || 'Unavailable';
  }
  return BUSINESS_DATE_FORMATTER.format(parsed);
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
  return formatFriendlyApiErrorMessage(error, fallback);
}

const money = new Intl.NumberFormat('en-US', {
  minimumFractionDigits: 2,
  maximumFractionDigits: 2,
});
const unitPrice = new Intl.NumberFormat('en-US', {
  minimumFractionDigits: 2,
  maximumFractionDigits: 4,
});
const quantityFormatter = new Intl.NumberFormat('en-US', {
  minimumFractionDigits: 0,
  maximumFractionDigits: 4,
});
const numericFormatterCache = new Map<string, Intl.NumberFormat>([
  ['2:2', money],
  ['2:4', unitPrice],
  ['0:4', quantityFormatter],
]);

export interface FormatNumericDisplayOptions {
  minDecimals?: number;
  maxDecimals?: number;
  fallback?: string;
}

function getCachedNumericFormatter(
  minDecimals: number,
  maxDecimals: number
): Intl.NumberFormat {
  const key = `${minDecimals}:${maxDecimals}`;
  let formatter = numericFormatterCache.get(key);
  if (!formatter) {
    formatter = new Intl.NumberFormat('en-US', {
      minimumFractionDigits: minDecimals,
      maximumFractionDigits: maxDecimals,
    });
    numericFormatterCache.set(key, formatter);
  }
  return formatter;
}

/**
 * Formats a finite number using cached `Intl.NumberFormat` instances.
 * Null, undefined, `NaN`, and non-finite numbers return `fallback` ('Unavailable').
 */
export function formatNumericDisplay(
  value: number | null | undefined,
  options: FormatNumericDisplayOptions = {}
): string {
  const fallback = options.fallback ?? 'Unavailable';
  if (value === null || value === undefined || !Number.isFinite(value)) {
    return fallback;
  }
  const rawMax = options.maxDecimals ?? 4;
  const maxDecimals = Math.min(Math.max(Math.floor(rawMax), 0), 20);
  const rawMin = options.minDecimals ?? 0;
  const minDecimals = Math.min(Math.max(Math.floor(rawMin), 0), maxDecimals);
  const normalized = Object.is(value, -0) ? 0 : value;
  return getCachedNumericFormatter(minDecimals, maxDecimals).format(normalized);
}

/** Formats a quantity (0–4 decimal places) using a shared module-level formatter. */
export function formatQuantity(
  value: number | null | undefined,
  fallback = 'Unavailable'
): string {
  return formatNumericDisplay(value, {
    minDecimals: 0,
    maxDecimals: 4,
    fallback,
  });
}

export interface BranchLabelInput {
  readonly branch_code?: string | null;
  readonly name?: string | null;
  readonly branch_id?: string | null;
}

/** Standardizes branch display labels across the ERP as `"CODE — Name"`. */
export function formatBranchLabel(
  branch: BranchLabelInput | null | undefined,
  fallback = 'Unavailable'
): string {
  if (!branch) {
    return fallback;
  }
  const code = branch.branch_code?.trim() ?? '';
  const name = branch.name?.trim() ?? '';
  if (code && name) {
    return `${code} — ${name}`;
  }
  if (name) {
    return name;
  }
  if (code) {
    return code;
  }
  const id = branch.branch_id?.trim() ?? '';
  return id ? `Branch ${id.slice(0, 8)}` : fallback;
}

// Keep unit prices precise. Document amounts are displayed to the cent.
export function formatCurrencyAmount(
  value: number | null | undefined,
  currencyCode?: string | null,
  precision: 'amount' | 'unit' = 'amount'
): string {
  if (typeof value !== 'number' || !Number.isFinite(value))
    return 'Unavailable';
  const code = currencyCode?.trim();
  const formatted = (precision === 'unit' ? unitPrice : money).format(
    Math.abs(value)
  );
  const sign = value < 0 && formatted !== '0.00' ? '-' : '';
  return sign + (code ? code + ' ' : '') + formatted;
}

// Comparing fractional cents against a fixed epsilon rejects valid amounts
// at larger magnitudes. Require an exact round-trip through safe integer cents.
export function hasAtMostTwoDecimals(value: number): boolean {
  const cents = Math.round(value * 100);
  return Number.isSafeInteger(cents) && cents / 100 === value;
}

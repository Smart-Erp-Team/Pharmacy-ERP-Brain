import { formatNumericDisplay } from '../../../lib/formatCurrencyAmount';

export const NON_NEGATIVE_DECIMAL_PATTERN = /^(?:\d+(?:\.\d+)?|\.\d+)$/;
export const SIGNED_DECIMAL_PATTERN = /^-?(?:\d+(?:\.\d+)?|\.\d+)$/;

export const CONVERSION_FACTOR_MIN = 0.000001;
export const CONVERSION_FACTOR_MAX_INT = 999_999_999_999;
export const CONVERSION_FACTOR_MAX_INT_DIGITS = 12;
export const CONVERSION_FACTOR_MAX_DECIMALS = 6;
export const CONVERSION_FACTOR_MAX_LABEL = '999999999999.999999';

export const MONEY_OR_QTY_MAX_INT_DIGITS = 14;
export const MONEY_OR_QTY_MAX_DECIMALS = 4;
export const MONEY_OR_QTY_MAX_LABEL = '99999999999999.9999';

export const TAX_PERCENT_MAX_DECIMALS = 2;

export function parseSignedDecimal(value: string): number | null {
  const trimmed = value.trim();
  if (!SIGNED_DECIMAL_PATTERN.test(trimmed)) {
    return null;
  }
  const parsed = Number(trimmed);
  return Number.isFinite(parsed) ? parsed : null;
}

export function parseNonNegativeDecimal(value: string): number | null {
  const trimmed = value.trim();
  if (!NON_NEGATIVE_DECIMAL_PATTERN.test(trimmed)) {
    return null;
  }
  const parsed = Number(trimmed);
  return Number.isFinite(parsed) && parsed >= 0 ? parsed : null;
}

/**
 * Counts significant fractional digits on a raw decimal input string.
 */
export function countDecimalPlaces(raw: string): number {
  const trimmed = raw.trim();
  const dotIndex = trimmed.indexOf('.');
  if (dotIndex === -1) {
    return 0;
  }
  return trimmed.length - dotIndex - 1;
}

/**
 * Returns true when the unsigned integer part of a raw decimal string exceeds
 * PostgreSQL NUMERIC(precision, scale) integer digit capacity without
 * relying on lossy IEEE-754 floating-point comparisons.
 */
export function exceedsMaxIntegerDigits(
  raw: string,
  maxIntDigits: number
): boolean {
  const trimmed = raw.trim().replace(/^-/, '');
  const dotIndex = trimmed.indexOf('.');
  const rawIntPart = dotIndex === -1 ? trimmed : trimmed.slice(0, dotIndex);
  const significantIntPart = rawIntPart.replace(/^0+/, '');
  return significantIntPart.length > maxIntDigits;
}

/**
 * Formats a conversion factor cleanly for form inputs without commas,
 * IEEE-754 float noise, or scientific notation (up to 6 decimal places).
 */
export function formatConversionFactor(value: number): string {
  if (!Number.isFinite(value)) {
    return '—';
  }
  const normalized = Object.is(value, -0) ? 0 : value;
  return normalized
    .toFixed(CONVERSION_FACTOR_MAX_DECIMALS)
    .replace(/\.?0+$/, '');
}

/**
 * Formats a conversion factor for UI display using `formatNumericDisplay`
 * (locale grouping, up to 6 decimal places).
 */
export function formatConversionFactorDisplay(value: number): string {
  return formatNumericDisplay(value, {
    maxDecimals: CONVERSION_FACTOR_MAX_DECIMALS,
    fallback: '—',
  });
}

/**
 * Pharmacy ERP — Shared Reorder Unit Equivalent Formatter
 *
 * Extracted from `features/products/schemas/productUnitMath.ts` (and
 * re-exported there for backwards compatibility) so `features/ai` and
 * `features/products` format base-to-pack reorder equivalents without any
 * cross-feature imports (`STRUCTURE.md §5`).
 */

import type { Product } from '../../types/api';
import { formatNumericDisplay } from '../formatCurrencyAmount';

const NON_NEGATIVE_DECIMAL_PATTERN = /^(?:\d+(?:\.\d+)?|\.\d+)$/;

function parseNonNegativeQty(rawQty: string | number): number | null {
  if (typeof rawQty === 'number') {
    return Number.isFinite(rawQty) && rawQty >= 0 ? rawQty : null;
  }
  const trimmed = rawQty.trim();
  if (!NON_NEGATIVE_DECIMAL_PATTERN.test(trimmed)) {
    return null;
  }
  const parsed = Number(trimmed);
  return Number.isFinite(parsed) && parsed >= 0 ? parsed : null;
}

export function pluralizeUnitLabel(name: string, count: number): string {
  const trimmed = name.trim() || 'Unit';
  if (count === 1) {
    return trimmed;
  }
  if (/[sxz]$|(?:sh|ch)$/i.test(trimmed)) {
    return `${trimmed}es`;
  }
  if (/[^aeiou]y$/i.test(trimmed)) {
    return `${trimmed.slice(0, -1)}ies`;
  }
  return `${trimmed}s`;
}

function formatCompactDecimal(value: number): string {
  return formatNumericDisplay(value, { maxDecimals: 2 });
}

export function resolveBaseUnitName(
  product: Pick<Product, 'base_uom_code' | 'uoms'>
): string {
  const baseUom =
    product.uoms.find((uom) => uom.is_base && uom.is_active) ??
    product.uoms.find((uom) => uom.is_base) ??
    product.uoms.find((uom) => uom.uom_code === product.base_uom_code);
  return (baseUom?.display_name ?? product.base_uom_code).trim().toLowerCase();
}

/**
 * Computes a human-readable equivalent for reorder thresholds using the
 * largest active packaging unit (`conversion_to_base > 1`) already on `product`.
 */
export function formatReorderEquivalent(
  rawQty: string | number,
  product: Pick<Product, 'base_uom_code' | 'uoms'>
): string | null {
  const qty = parseNonNegativeQty(rawQty);
  if (qty === null) {
    return null;
  }

  const packagingUnits = product.uoms
    .filter((uom) => uom.is_active && uom.conversion_to_base > 1)
    .slice()
    .sort((a, b) => b.conversion_to_base - a.conversion_to_base);

  const largest = packagingUnits[0];
  if (!largest) {
    return null;
  }

  const baseName = resolveBaseUnitName(product);
  const largestName = largest.display_name.trim().toLowerCase();
  const packCount = qty / largest.conversion_to_base;

  return `${formatCompactDecimal(qty)} ${pluralizeUnitLabel(baseName, qty)} (= ${formatCompactDecimal(packCount)} ${pluralizeUnitLabel(largestName, packCount)})`;
}

/**
 * Formats a reorder threshold quantity in base units, appending the largest
 * pack equivalent when `product` has an active packaging UOM.
 */
export function formatReorderBaseDisplay(
  qty: number,
  product?: Pick<Product, 'base_uom_code' | 'uoms'> | null
): string {
  if (!Number.isFinite(qty)) {
    return 'Unavailable';
  }
  if (!product) {
    return `${formatCompactDecimal(qty)} ${pluralizeUnitLabel('unit', qty)}`;
  }

  const withPack = formatReorderEquivalent(qty, product);
  if (withPack) {
    return withPack;
  }

  const baseName = resolveBaseUnitName(product);
  return `${formatCompactDecimal(qty)} ${pluralizeUnitLabel(baseName, qty)}`;
}

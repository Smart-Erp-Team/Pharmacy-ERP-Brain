import { normalizeCatalogBarcodeInput } from '../../../lib/barcode/gs1Parser';
import type { Product } from '../../../types/api';
import {
  CONVERSION_FACTOR_MAX_INT,
  parseNonNegativeDecimal,
} from './catalogDecimalUtils';

export interface MainUnitPreset {
  readonly code: string;
  readonly name: string;
}

export const MAIN_UNIT_PRESETS: readonly MainUnitPreset[] = [
  { code: 'BOX', name: 'Box' },
  { code: 'BTL', name: 'Bottle' },
  { code: 'TUBE', name: 'Tube' },
  { code: 'PACK', name: 'Pack' },
  { code: 'PC', name: 'Piece' },
] as const;

export const MAIN_UNIT_SELECT_OPTIONS = MAIN_UNIT_PRESETS.map((preset) => ({
  value: preset.code,
  label: preset.name,
}));

export function resolveMainUnitPresetName(code: string): string {
  const normalized = code.trim().toUpperCase();
  return (
    MAIN_UNIT_PRESETS.find((preset) => preset.code === normalized)?.name ??
    'Box'
  );
}

/**
 * Generates an uppercase SKU suggestion (<= 40 chars) from a medicine name.
 * Falls back to `MED-<barcodeSuffix>` for non-ASCII / Arabic names.
 */
export function suggestSkuFromName(name: string, barcode?: string): string {
  const trimmedName = name.trim();
  const normalizedBarcode = normalizeCatalogBarcodeInput(barcode ?? '')
    .replace(/[^a-zA-Z0-9]/g, '')
    .toUpperCase();
  const barcodeSuffix =
    normalizedBarcode.length >= 4
      ? normalizedBarcode.slice(-8)
      : normalizedBarcode;

  if (!trimmedName) {
    return '';
  }

  const asciiTokens = trimmedName
    .replace(/[^a-zA-Z0-9]+/g, ' ')
    .trim()
    .split(/\s+/)
    .filter((token) => token.length > 0)
    .map((token) => token.toUpperCase());

  if (asciiTokens.length === 0) {
    return (barcodeSuffix ? `MED-${barcodeSuffix}` : 'MED-NEW').slice(0, 40);
  }

  const joined = asciiTokens.join('-');
  if (joined.length <= 40) {
    return joined;
  }
  return joined.slice(0, 40).replace(/-+$/, '');
}

export function parseWholeCountAtLeastTwo(raw: string): number | null {
  const trimmed = raw.trim();
  if (!/^\d+$/.test(trimmed)) {
    return null;
  }
  const parsed = Number(trimmed);
  if (
    !Number.isSafeInteger(parsed) ||
    parsed < 2 ||
    parsed > CONVERSION_FACTOR_MAX_INT
  ) {
    return null;
  }
  return parsed;
}

export function wouldMultiplyOverflowMaxInt(a: number, b: number): boolean {
  if (a <= 0 || b <= 0) {
    return false;
  }
  return a > Math.floor(CONVERSION_FACTOR_MAX_INT / b);
}

function pluralizeUnitLabel(name: string, count: number): string {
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

export interface UnitHierarchyPreviewInput {
  readonly mainName: string;
  readonly hasStrip: boolean;
  readonly stripsPerMain: string;
  readonly stripName: string;
  readonly hasTablet: boolean;
  readonly tabletsPerParent: string;
  readonly tabletName: string;
}

export interface UnitHierarchyFactors {
  readonly caseKind: 'A' | 'B' | 'C' | 'D';
  readonly mainFactor: number | null;
  readonly stripFactor: number | null;
  readonly tabletFactor: number | null;
  readonly baseKey: 'main_uom' | 'strip_uom' | 'tablet_uom';
  readonly overflows: boolean;
}

export function computeTopDownUnitFactors(input: {
  readonly hasStrip: boolean;
  readonly stripsPerMain: string;
  readonly hasTablet: boolean;
  readonly tabletsPerParent: string;
}): UnitHierarchyFactors {
  const { hasStrip, stripsPerMain, hasTablet, tabletsPerParent } = input;

  if (!hasStrip && !hasTablet) {
    return {
      caseKind: 'A',
      mainFactor: 1,
      stripFactor: null,
      tabletFactor: null,
      baseKey: 'main_uom',
      overflows: false,
    };
  }

  if (hasStrip && !hasTablet) {
    const strips = parseWholeCountAtLeastTwo(stripsPerMain);
    return {
      caseKind: 'B',
      mainFactor: strips,
      stripFactor: 1,
      tabletFactor: null,
      baseKey: 'strip_uom',
      overflows: false,
    };
  }

  if (!hasStrip && hasTablet) {
    const tablets = parseWholeCountAtLeastTwo(tabletsPerParent);
    return {
      caseKind: 'C',
      mainFactor: tablets,
      stripFactor: null,
      tabletFactor: 1,
      baseKey: 'tablet_uom',
      overflows: false,
    };
  }

  const strips = parseWholeCountAtLeastTwo(stripsPerMain);
  const tabletsPerStrip = parseWholeCountAtLeastTwo(tabletsPerParent);
  const overflows =
    strips !== null &&
    tabletsPerStrip !== null &&
    wouldMultiplyOverflowMaxInt(strips, tabletsPerStrip);

  return {
    caseKind: 'D',
    mainFactor:
      strips !== null && tabletsPerStrip !== null && !overflows
        ? strips * tabletsPerStrip
        : null,
    stripFactor: tabletsPerStrip,
    tabletFactor: 1,
    baseKey: 'tablet_uom',
    overflows,
  };
}

export function formatUnitHierarchyPreview(
  input: UnitHierarchyPreviewInput
): string {
  const mainLabel = input.mainName.trim() || 'Box';
  const stripLabel = input.stripName.trim() || 'Strip';
  const tabletLabel = input.tabletName.trim() || 'Tablet';
  const factors = computeTopDownUnitFactors(input);

  if (factors.caseKind === 'A') {
    return `1 ${mainLabel}`;
  }

  if (factors.caseKind === 'B') {
    if (factors.mainFactor === null) {
      return `1 ${mainLabel} = ? ${pluralizeUnitLabel(stripLabel, 2)}`;
    }
    return `1 ${mainLabel} = ${factors.mainFactor} ${pluralizeUnitLabel(stripLabel, factors.mainFactor)}`;
  }

  if (factors.caseKind === 'C') {
    if (factors.mainFactor === null) {
      return `1 ${mainLabel} = ? ${pluralizeUnitLabel(tabletLabel, 2)}`;
    }
    return `1 ${mainLabel} = ${factors.mainFactor} ${pluralizeUnitLabel(tabletLabel, factors.mainFactor)}`;
  }

  if (factors.overflows) {
    return `1 ${mainLabel} exceeds the maximum supported pack size.`;
  }

  const strips = parseWholeCountAtLeastTwo(input.stripsPerMain);
  const totalTablets = factors.mainFactor;
  if (strips === null || totalTablets === null) {
    return `1 ${mainLabel} = ${strips ?? '?'} ${pluralizeUnitLabel(stripLabel, strips ?? 2)} = ? ${pluralizeUnitLabel(tabletLabel, 2)}`;
  }

  return `1 ${mainLabel} = ${strips} ${pluralizeUnitLabel(stripLabel, strips)} = ${totalTablets} ${pluralizeUnitLabel(tabletLabel, totalTablets)}`;
}

function formatCompactDecimal(value: number): string {
  return value.toFixed(2).replace(/\.?0+$/, '');
}

/**
 * Computes a human-readable equivalent for reorder thresholds using the
 * largest active packaging unit (conversion_to_base > 1) already on `product`.
 */
export function formatReorderEquivalent(
  rawQty: string,
  product: Pick<Product, 'base_uom_code' | 'uoms'>
): string | null {
  const qty = parseNonNegativeDecimal(rawQty);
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

  const baseUom =
    product.uoms.find((uom) => uom.is_base && uom.is_active) ??
    product.uoms.find((uom) => uom.is_base) ??
    product.uoms.find((uom) => uom.uom_code === product.base_uom_code);
  const baseName = (baseUom?.display_name ?? product.base_uom_code)
    .trim()
    .toLowerCase();
  const largestName = largest.display_name.trim().toLowerCase();
  const packCount = qty / largest.conversion_to_base;

  return `${formatCompactDecimal(qty)} ${pluralizeUnitLabel(baseName, qty)} (= ${formatCompactDecimal(packCount)} ${pluralizeUnitLabel(largestName, packCount)})`;
}

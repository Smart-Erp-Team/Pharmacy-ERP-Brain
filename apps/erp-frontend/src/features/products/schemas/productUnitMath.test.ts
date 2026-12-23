import { describe, expect, it } from 'vitest';
import type { Product } from '../../../types/api';
import { CONVERSION_FACTOR_MAX_INT } from './catalogDecimalUtils';
import {
  computeTopDownUnitFactors,
  formatReorderEquivalent,
  formatUnitHierarchyPreview,
  parseWholeCountAtLeastTwo,
  resolveMainUnitPresetName,
  suggestSkuFromName,
  wouldMultiplyOverflowMaxInt,
} from './productUnitMath';

describe('productUnitMath', () => {
  it('resolves main unit preset names cleanly', () => {
    expect(resolveMainUnitPresetName('BOX')).toBe('Box');
    expect(resolveMainUnitPresetName('btl')).toBe('Bottle');
    expect(resolveMainUnitPresetName('TUBE')).toBe('Tube');
    expect(resolveMainUnitPresetName('PACK')).toBe('Pack');
    expect(resolveMainUnitPresetName('PC')).toBe('Piece');
    expect(resolveMainUnitPresetName('OTHER')).toBe('Box');
  });

  it('auto-suggests uppercase SKU <= 40 chars and falls back to MED-<barcodeSuffix> for Arabic names', () => {
    expect(suggestSkuFromName('Panadol Extra 500mg')).toBe(
      'PANADOL-EXTRA-500MG'
    );
    expect(suggestSkuFromName('')).toBe('');
    const longName = 'Amoxicillin Clavulanic Acid Film Coated Tablets 1000mg';
    const suggestedLong = suggestSkuFromName(longName);
    expect(suggestedLong.length).toBeLessThanOrEqual(40);
    expect(suggestedLong.endsWith('-')).toBe(false);

    expect(suggestSkuFromName('بنادول اكسترا', '6221001000019')).toBe(
      'MED-01000019'
    );
    expect(
      suggestSkuFromName(
        'بنادول اكسترا',
        '(01)06221001000019(17)271231(10)LOT1'
      )
    ).toBe('MED-01000019');
    expect(suggestSkuFromName('بنادول اكسترا', '')).toBe('MED-NEW');
  });

  it('parses whole counts >= 2 and guards Case D multiplication overflow', () => {
    expect(parseWholeCountAtLeastTwo('2')).toBe(2);
    expect(parseWholeCountAtLeastTwo('24')).toBe(24);
    expect(parseWholeCountAtLeastTwo('1')).toBeNull();
    expect(parseWholeCountAtLeastTwo('0')).toBeNull();
    expect(parseWholeCountAtLeastTwo('2.5')).toBeNull();
    expect(parseWholeCountAtLeastTwo('-5')).toBeNull();
    expect(parseWholeCountAtLeastTwo('')).toBeNull();

    expect(wouldMultiplyOverflowMaxInt(10, 20)).toBe(false);
    expect(wouldMultiplyOverflowMaxInt(CONVERSION_FACTOR_MAX_INT, 2)).toBe(
      true
    );
    expect(wouldMultiplyOverflowMaxInt(1_000_000, 1_000_000)).toBe(true);
    expect(wouldMultiplyOverflowMaxInt(1_000_000, 999_999)).toBe(false);
  });

  it('computes Cases A, B, C, and D top-down factors and previews accurately', () => {
    expect(
      computeTopDownUnitFactors({
        hasStrip: false,
        stripsPerMain: '',
        hasTablet: false,
        tabletsPerParent: '',
      })
    ).toEqual({
      caseKind: 'A',
      mainFactor: 1,
      stripFactor: null,
      tabletFactor: null,
      baseKey: 'main_uom',
      overflows: false,
    });
    expect(
      formatUnitHierarchyPreview({
        mainName: 'Box',
        hasStrip: false,
        stripsPerMain: '',
        stripName: 'Strip',
        hasTablet: false,
        tabletsPerParent: '',
        tabletName: 'Tablet',
      })
    ).toBe('1 Box');

    expect(
      computeTopDownUnitFactors({
        hasStrip: true,
        stripsPerMain: '3',
        hasTablet: false,
        tabletsPerParent: '',
      })
    ).toEqual({
      caseKind: 'B',
      mainFactor: 3,
      stripFactor: 1,
      tabletFactor: null,
      baseKey: 'strip_uom',
      overflows: false,
    });
    expect(
      formatUnitHierarchyPreview({
        mainName: 'Box',
        hasStrip: true,
        stripsPerMain: '3',
        stripName: 'Strip',
        hasTablet: false,
        tabletsPerParent: '',
        tabletName: 'Tablet',
      })
    ).toBe('1 Box = 3 Strips');

    expect(
      computeTopDownUnitFactors({
        hasStrip: false,
        stripsPerMain: '',
        hasTablet: true,
        tabletsPerParent: '24',
      })
    ).toEqual({
      caseKind: 'C',
      mainFactor: 24,
      stripFactor: null,
      tabletFactor: 1,
      baseKey: 'tablet_uom',
      overflows: false,
    });
    expect(
      formatUnitHierarchyPreview({
        mainName: 'Box',
        hasStrip: false,
        stripsPerMain: '',
        stripName: 'Strip',
        hasTablet: true,
        tabletsPerParent: '24',
        tabletName: 'Tablet',
      })
    ).toBe('1 Box = 24 Tablets');

    expect(
      computeTopDownUnitFactors({
        hasStrip: true,
        stripsPerMain: '2',
        hasTablet: true,
        tabletsPerParent: '10',
      })
    ).toEqual({
      caseKind: 'D',
      mainFactor: 20,
      stripFactor: 10,
      tabletFactor: 1,
      baseKey: 'tablet_uom',
      overflows: false,
    });
    expect(
      formatUnitHierarchyPreview({
        mainName: 'Box',
        hasStrip: true,
        stripsPerMain: '2',
        stripName: 'Strip',
        hasTablet: true,
        tabletsPerParent: '10',
        tabletName: 'Tablet',
      })
    ).toBe('1 Box = 2 Strips = 20 Tablets');

    const overflow = computeTopDownUnitFactors({
      hasStrip: true,
      stripsPerMain: '1000000',
      hasTablet: true,
      tabletsPerParent: '1000000',
    });
    expect(overflow.overflows).toBe(true);
    expect(overflow.mainFactor).toBeNull();
  });

  it('formats reorder equivalents using the largest active packaging unit', () => {
    const product: Pick<Product, 'base_uom_code' | 'uoms'> = {
      base_uom_code: 'TAB',
      uoms: [
        {
          product_uom_id: 'u1',
          product_id: 'p1',
          uom_code: 'TAB',
          display_name: 'Tablet',
          conversion_to_base: 1,
          sale_unit_price: 2,
          is_base: true,
          is_sellable: true,
          is_purchasable: false,
          is_active: true,
          updated_at: '2026-01-01T00:00:00Z',
        },
        {
          product_uom_id: 'u2',
          product_id: 'p1',
          uom_code: 'STRIP',
          display_name: 'Strip',
          conversion_to_base: 10,
          sale_unit_price: 20,
          is_base: false,
          is_sellable: true,
          is_purchasable: false,
          is_active: true,
          updated_at: '2026-01-01T00:00:00Z',
        },
        {
          product_uom_id: 'u3',
          product_id: 'p1',
          uom_code: 'BOX',
          display_name: 'Box',
          conversion_to_base: 20,
          sale_unit_price: 38,
          is_base: false,
          is_sellable: true,
          is_purchasable: true,
          is_active: true,
          updated_at: '2026-01-01T00:00:00Z',
        },
        {
          product_uom_id: 'u4',
          product_id: 'p1',
          uom_code: 'CTN',
          display_name: 'Carton',
          conversion_to_base: 200,
          sale_unit_price: null,
          is_base: false,
          is_sellable: false,
          is_purchasable: true,
          is_active: false,
          updated_at: '2026-01-01T00:00:00Z',
        },
      ],
    };

    expect(formatReorderEquivalent('150', product)).toBe(
      '150 tablets (= 7.5 boxes)'
    );
    expect(formatReorderEquivalent('', product)).toBeNull();
    expect(formatReorderEquivalent('abc', product)).toBeNull();
    expect(formatReorderEquivalent('-10', product)).toBeNull();
    expect(
      formatReorderEquivalent('150', {
        base_uom_code: 'BOX',
        uoms: [product.uoms[0]],
      })
    ).toBeNull();
  });
});

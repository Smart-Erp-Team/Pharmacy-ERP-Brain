import { describe, expect, it } from 'vitest';
import type { ProductUom } from '../types/api';
import { pickDefaultSellableUom, pickDefaultStockUom } from './uomSelection';

function createUom(overrides: Partial<ProductUom> = {}): ProductUom {
  return {
    product_uom_id: 'uom-default',
    product_id: 'prod-1',
    uom_code: 'TAB',
    display_name: 'Tablet',
    conversion_to_base: 1,
    sale_unit_price: 5,
    is_base: false,
    is_sellable: true,
    is_purchasable: false,
    is_active: true,
    updated_at: '2026-11-25T10:00:00+00:00',
    ...overrides,
  };
}

describe('pickDefaultSellableUom', () => {
  it('returns null for an empty UOM list', () => {
    expect(pickDefaultSellableUom([])).toBeNull();
  });

  it('prefers active sellable BOX over TAB and STRIP regardless of order or casing', () => {
    const tab = createUom({
      product_uom_id: 'uom-tab',
      uom_code: 'TAB',
      is_base: true,
    });
    const strip = createUom({
      product_uom_id: 'uom-strip',
      uom_code: 'STRIP',
      conversion_to_base: 7,
    });
    const box = createUom({
      product_uom_id: 'uom-box',
      uom_code: ' box ',
      conversion_to_base: 14,
    });

    expect(pickDefaultSellableUom([tab, strip, box])).toBe(box);
  });

  it('prefers primary pack units (PACK, BTL, PEN, INH, SYR, VIAL) over STRIP and TAB in priority order', () => {
    const tab = createUom({
      product_uom_id: 'uom-tab',
      uom_code: 'TAB',
      is_base: true,
    });
    const strip = createUom({
      product_uom_id: 'uom-strip',
      uom_code: 'STRIP',
      conversion_to_base: 10,
    });
    const vial = createUom({
      product_uom_id: 'uom-vial',
      uom_code: 'VIAL',
      conversion_to_base: 1,
    });
    const btl = createUom({
      product_uom_id: 'uom-btl',
      uom_code: 'BTL',
      conversion_to_base: 100,
    });
    const pack = createUom({
      product_uom_id: 'uom-pack',
      uom_code: 'PACK',
      conversion_to_base: 20,
    });

    expect(pickDefaultSellableUom([tab, strip, vial, btl])).toBe(btl);
    expect(pickDefaultSellableUom([tab, btl, pack])).toBe(pack);
    expect(pickDefaultSellableUom([tab, strip, vial])).toBe(vial);
  });

  it('prefers STRIP over TAB when no BOX or primary pack unit is available', () => {
    const tab = createUom({
      product_uom_id: 'uom-tab',
      uom_code: 'TAB',
      is_base: true,
    });
    const strip = createUom({
      product_uom_id: 'uom-strip',
      uom_code: 'STRIP',
      conversion_to_base: 10,
    });

    expect(pickDefaultSellableUom([tab, strip])).toBe(strip);
  });

  it('falls back when BOX is inactive or non-sellable', () => {
    const tab = createUom({
      product_uom_id: 'uom-tab',
      uom_code: 'TAB',
      is_base: true,
    });
    const inactiveBox = createUom({
      product_uom_id: 'uom-box-inactive',
      uom_code: 'BOX',
      is_active: false,
      is_sellable: true,
      conversion_to_base: 20,
    });
    const nonSellableBox = createUom({
      product_uom_id: 'uom-box-non-sellable',
      uom_code: 'BOX',
      is_active: true,
      is_sellable: false,
      conversion_to_base: 20,
    });
    const strip = createUom({
      product_uom_id: 'uom-strip',
      uom_code: 'STRIP',
      conversion_to_base: 10,
    });

    expect(
      pickDefaultSellableUom([tab, inactiveBox, nonSellableBox, strip])
    ).toBe(strip);
  });

  it('prefers an active sellable non-base UOM over base TAB before falling back to base', () => {
    const tab = createUom({
      product_uom_id: 'uom-tab',
      uom_code: 'TAB',
      is_base: true,
    });
    const bottle = createUom({
      product_uom_id: 'uom-bottle',
      uom_code: 'BOTTLE',
      is_base: false,
      conversion_to_base: 60,
    });

    expect(pickDefaultSellableUom([tab, bottle])).toBe(bottle);
    expect(pickDefaultSellableUom([tab])).toBe(tab);
  });

  it('falls back to active base UOM, then first active UOM, then first UOM when none are sellable', () => {
    const inactive = createUom({
      product_uom_id: 'uom-inactive',
      uom_code: 'BOX',
      is_active: false,
      is_sellable: false,
    });
    const activeNonBase = createUom({
      product_uom_id: 'uom-carton',
      uom_code: 'CARTON',
      is_base: false,
      is_sellable: false,
      is_active: true,
    });
    const activeBase = createUom({
      product_uom_id: 'uom-base',
      uom_code: 'TAB',
      is_base: true,
      is_sellable: false,
      is_active: true,
    });

    expect(pickDefaultSellableUom([inactive, activeNonBase, activeBase])).toBe(
      activeBase
    );
    expect(pickDefaultSellableUom([inactive, activeNonBase])).toBe(
      activeNonBase
    );
    expect(pickDefaultSellableUom([inactive])).toBe(inactive);
  });
});

describe('pickDefaultStockUom', () => {
  it('returns null for an empty UOM list', () => {
    expect(pickDefaultStockUom([])).toBeNull();
  });

  it('prefers active purchasable BOX and pack units over non-purchasable sellable units', () => {
    const tab = createUom({
      product_uom_id: 'uom-tab',
      uom_code: 'TAB',
      is_base: true,
      is_sellable: true,
      is_purchasable: false,
    });
    const sellableBox = createUom({
      product_uom_id: 'uom-box-sell',
      uom_code: 'BOX',
      is_sellable: true,
      is_purchasable: false,
    });
    const purchasablePack = createUom({
      product_uom_id: 'uom-pack-buy',
      uom_code: 'PACK',
      is_sellable: false,
      is_purchasable: true,
      sale_unit_price: null,
    });
    const purchasableBox = createUom({
      product_uom_id: 'uom-box-buy',
      uom_code: 'BOX',
      is_sellable: true,
      is_purchasable: true,
    });

    expect(pickDefaultStockUom([tab, sellableBox, purchasablePack])).toBe(
      purchasablePack
    );
    expect(pickDefaultStockUom([tab, purchasablePack, purchasableBox])).toBe(
      purchasableBox
    );
  });

  it('prefers active sellable BOX over non-pack purchasable UOM and falls back to pickDefaultSellableUom', () => {
    const tab = createUom({
      product_uom_id: 'uom-tab',
      uom_code: 'TAB',
      is_base: true,
      is_sellable: true,
      is_purchasable: false,
    });
    const sellableBox = createUom({
      product_uom_id: 'uom-box',
      uom_code: 'BOX',
      is_sellable: true,
      is_purchasable: false,
      conversion_to_base: 24,
    });
    const purchasableCarton = createUom({
      product_uom_id: 'uom-carton',
      uom_code: 'CARTON',
      is_base: false,
      is_sellable: false,
      is_purchasable: true,
      sale_unit_price: null,
      conversion_to_base: 240,
    });
    const strip = createUom({
      product_uom_id: 'uom-strip',
      uom_code: 'STRIP',
      is_sellable: true,
      is_purchasable: false,
      conversion_to_base: 10,
    });

    expect(pickDefaultStockUom([tab, purchasableCarton, sellableBox])).toBe(
      sellableBox
    );
    expect(pickDefaultStockUom([tab, purchasableCarton, strip])).toBe(
      purchasableCarton
    );
    expect(pickDefaultStockUom([tab, strip])).toBe(strip);
  });
});

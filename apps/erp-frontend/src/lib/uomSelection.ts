import type { ProductUom } from '../types/api';

const PRIMARY_PACK_UOM_CODES = [
  'PACK',
  'BTL',
  'PEN',
  'INH',
  'SYR',
  'VIAL',
] as const;

function normalizeUomCode(uom: ProductUom): string {
  return uom.uom_code.trim().toUpperCase();
}

function findByCode(
  uoms: readonly ProductUom[],
  code: string
): ProductUom | undefined {
  return uoms.find((uom) => normalizeUomCode(uom) === code);
}

function findPrimaryPackUnit(
  uoms: readonly ProductUom[]
): ProductUom | undefined {
  for (const code of PRIMARY_PACK_UOM_CODES) {
    const match = findByCode(uoms, code);
    if (match) {
      return match;
    }
  }
  return undefined;
}

/**
 * Picks the default sellable UOM for POS / cashier workflows so dispensing
 * defaults to full packs/boxes rather than single tablets.
 *
 * Priority order:
 * 1. Active & sellable `BOX`
 * 2. Active & sellable primary pack units: `PACK`, `BTL`, `PEN`, `INH`, `SYR`, `VIAL`
 * 3. Active & sellable `STRIP`
 * 4. First active & sellable non-base UOM, then first active & sellable UOM
 * 5. Active base UOM -> first active UOM -> `uoms[0] ?? null`
 */
export function pickDefaultSellableUom(
  uoms: readonly ProductUom[]
): ProductUom | null {
  if (uoms.length === 0) {
    return null;
  }

  const activeSellable = uoms.filter((uom) => uom.is_active && uom.is_sellable);

  const sellableBox = findByCode(activeSellable, 'BOX');
  if (sellableBox) {
    return sellableBox;
  }

  const sellablePrimaryPack = findPrimaryPackUnit(activeSellable);
  if (sellablePrimaryPack) {
    return sellablePrimaryPack;
  }

  const sellableStrip = findByCode(activeSellable, 'STRIP');
  if (sellableStrip) {
    return sellableStrip;
  }

  const sellableNonBase = activeSellable.find((uom) => !uom.is_base);
  if (sellableNonBase) {
    return sellableNonBase;
  }

  const firstActiveSellable = activeSellable[0];
  if (firstActiveSellable) {
    return firstActiveSellable;
  }

  const activeBase = uoms.find((uom) => uom.is_active && uom.is_base);
  if (activeBase) {
    return activeBase;
  }

  const firstActive = uoms.find((uom) => uom.is_active);
  if (firstActive) {
    return firstActive;
  }

  return uoms[0] ?? null;
}

/**
 * Picks the default UOM for Inventory Adjustments & stock receiving workflows.
 *
 * Priority order:
 * 1. Active & purchasable `BOX`
 * 2. Active & purchasable primary pack units (`PACK`, `BTL`, `PEN`, `INH`, `SYR`, `VIAL`)
 * 3. Active & sellable `BOX`
 * 4. First active & purchasable non-base UOM
 * 5. Falls back to `pickDefaultSellableUom(uoms)`
 */
export function pickDefaultStockUom(
  uoms: readonly ProductUom[]
): ProductUom | null {
  if (uoms.length === 0) {
    return null;
  }

  const activePurchasable = uoms.filter(
    (uom) => uom.is_active && uom.is_purchasable
  );

  const purchasableBox = findByCode(activePurchasable, 'BOX');
  if (purchasableBox) {
    return purchasableBox;
  }

  const purchasablePrimaryPack = findPrimaryPackUnit(activePurchasable);
  if (purchasablePrimaryPack) {
    return purchasablePrimaryPack;
  }

  const sellableBox = uoms.find(
    (uom) => uom.is_active && uom.is_sellable && normalizeUomCode(uom) === 'BOX'
  );
  if (sellableBox) {
    return sellableBox;
  }

  const purchasableNonBase = activePurchasable.find((uom) => !uom.is_base);
  if (purchasableNonBase) {
    return purchasableNonBase;
  }

  return pickDefaultSellableUom(uoms);
}

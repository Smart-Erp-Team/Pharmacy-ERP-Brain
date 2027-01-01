import { formatIsoDate } from '../../../lib/dateUtils';
import { formatQuantity } from '../../../lib/formatCurrencyAmount';
import type {
  AdjustmentsTxnType,
  InventoryLocation,
  InventorySummary,
  StockBalance,
} from '../../../types/api';

export function buildLotOptionKey(
  lot: Pick<StockBalance, 'location_id' | 'batch_id'>
): string {
  return `${lot.location_id}::${lot.batch_id}`;
}

export function formatLotOptionLabel(lot: StockBalance): string {
  const isNonLot = lot.batch_number.trim().toUpperCase() === 'NON-LOT';
  const batchLabel = isNonLot ? 'No batch' : lot.batch_number;
  const expLabel =
    !isNonLot && lot.expires_on
      ? formatIsoDate(lot.expires_on, 'No expiry')
      : 'No expiry';
  return `${batchLabel} · ${lot.location_code} · Exp: ${expLabel} · On-hand: ${formatQuantity(lot.on_hand_qty_base)}`;
}

export function roundTo4Decimals(value: number): number {
  if (value === 0 || !Number.isFinite(value)) {
    return 0;
  }
  const sign = value < 0 ? -1 : 1;
  const rounded =
    sign * (Math.round((Math.abs(value) + Number.EPSILON) * 10_000) / 10_000);
  return Object.is(rounded, -0) ? 0 : rounded;
}

export function formatRoundedUnitCost(
  averageUnitCostBase: number,
  conversionToBase: number
): string {
  const scaled = roundTo4Decimals(averageUnitCostBase * conversionToBase);
  return String(scaled);
}

export function pickDefaultOpeningLocation(
  locations: readonly InventoryLocation[]
): InventoryLocation | null {
  const activeSellable = locations.filter(
    (loc) => loc.is_active && loc.is_sellable
  );
  const mainSellable = activeSellable.find(
    (loc) => loc.location_code.trim().toUpperCase() === 'MAIN-SELLABLE'
  );
  if (mainSellable) {
    return mainSellable;
  }
  if (activeSellable.length === 1) {
    return activeSellable[0] ?? null;
  }
  return null;
}

export function filterSelectableLots(
  lots: readonly StockBalance[],
  transactionType: AdjustmentsTxnType
): StockBalance[] {
  if (transactionType === 'ADJUSTMENT_OUT') {
    return lots.filter((lot) => lot.on_hand_qty_base > 0);
  }
  return [...lots];
}

export function findMatchingLot(params: {
  lots: readonly StockBalance[];
  locationId: string;
  batchNumber: string;
  expiresOn: string;
  isNonLot: boolean;
}): StockBalance | undefined {
  const locId = params.locationId.trim();
  if (!locId) {
    return undefined;
  }

  const normalizedBatch = params.isNonLot
    ? 'NON-LOT'
    : params.batchNumber.trim().toUpperCase();
  if (!normalizedBatch) {
    return undefined;
  }

  const matching = params.lots.filter(
    (lot) =>
      lot.location_id === locId &&
      lot.batch_number.trim().toUpperCase() === normalizedBatch
  );
  if (matching.length <= 1) {
    return matching[0];
  }

  const exp = params.expiresOn.trim();
  if (exp) {
    const exactExpiry = matching.find((lot) => (lot.expires_on ?? '') === exp);
    if (exactExpiry) {
      return exactExpiry;
    }
  }
  return matching[0];
}

export function resolveScanAutoFillFromSummary(params: {
  summary: InventorySummary;
  transactionType: AdjustmentsTxnType;
  batchNumber: string;
  expiresOn: string;
  isLotTracked: boolean;
  locations: readonly InventoryLocation[];
  conversionToBase: number;
}): {
  locationId: string | null;
  unitCostEntered: string | null;
} {
  const {
    summary,
    transactionType,
    batchNumber,
    expiresOn,
    isLotTracked,
    locations,
    conversionToBase,
  } = params;

  const eligibleLots = filterSelectableLots(
    summary.locations_and_lots,
    transactionType
  );
  const activeLocationIds = new Set(
    locations.filter((loc) => loc.is_active).map((loc) => loc.location_id)
  );
  const targetBatch = isLotTracked
    ? batchNumber.trim().toUpperCase()
    : 'NON-LOT';

  let matchingLots: StockBalance[] = [];
  if (targetBatch) {
    const byBatch = eligibleLots.filter(
      (lot) => lot.batch_number.trim().toUpperCase() === targetBatch
    );
    const exp = expiresOn.trim();
    const byExpiry =
      exp && byBatch.length > 1
        ? byBatch.filter((lot) => (lot.expires_on ?? '') === exp)
        : [];
    matchingLots = byExpiry.length > 0 ? byExpiry : byBatch;
  } else if (transactionType === 'ADJUSTMENT_OUT') {
    matchingLots = eligibleLots;
  }

  const distinctLocationIds = Array.from(
    new Set(
      matchingLots
        .map((lot) => lot.location_id)
        .filter(
          (id) => activeLocationIds.size === 0 || activeLocationIds.has(id)
        )
    )
  );
  const locationId =
    distinctLocationIds.length === 1 ? (distinctLocationIds[0] ?? null) : null;

  let unitCostEntered: string | null = null;
  if (transactionType === 'ADJUSTMENT_IN') {
    const selectedLot =
      (locationId
        ? matchingLots.find((lot) => lot.location_id === locationId)
        : undefined) ?? matchingLots[0];
    if (selectedLot && Number.isFinite(selectedLot.average_unit_cost)) {
      unitCostEntered = formatRoundedUnitCost(
        selectedLot.average_unit_cost,
        conversionToBase
      );
    } else if (
      summary.locations_and_lots.length > 0 &&
      Number.isFinite(summary.weighted_average_unit_cost_base) &&
      summary.weighted_average_unit_cost_base > 0
    ) {
      unitCostEntered = formatRoundedUnitCost(
        summary.weighted_average_unit_cost_base,
        conversionToBase
      );
    }
  }

  return { locationId, unitCostEntered };
}

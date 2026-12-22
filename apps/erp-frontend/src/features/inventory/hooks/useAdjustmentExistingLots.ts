import { useEffect, useMemo, useRef } from 'react';
import type { SelectOption } from '../../../components/ui/Select';
import type { Product } from '../../../features/products';
import type { AdjustmentsTxnType, StockBalance } from '../../../types/api';
import { parseFiniteNumber } from '../schemas/inventoryAdjustmentSchema';
import {
  buildLotOptionKey,
  filterSelectableLots,
  findMatchingLot,
  formatLotOptionLabel,
  roundTo4Decimals,
} from './adjustmentLotHelpers';
import { useInventorySummaryQuery } from './useInventoryQueries';

export interface UseAdjustmentExistingLotsOptions {
  branchId: string;
  productId: string;
  product: Product | undefined;
  uomId: string;
  locationId: string;
  batchNumber: string;
  manufacturedOn: string;
  expiresOn: string;
  enteredQty: string;
  transactionType: AdjustmentsTxnType;
  disabled: boolean;
  onSelectLot: (lot: StockBalance | null, isAutoSelect?: boolean) => void;
}

export function useAdjustmentExistingLots({
  branchId,
  productId,
  product,
  uomId,
  locationId,
  batchNumber,
  manufacturedOn,
  expiresOn,
  enteredQty,
  transactionType,
  disabled,
  onSelectLot,
}: UseAdjustmentExistingLotsOptions) {
  const isEnabled =
    (transactionType === 'ADJUSTMENT_OUT' ||
      transactionType === 'ADJUSTMENT_IN') &&
    Boolean(branchId.trim()) &&
    Boolean(productId.trim());

  const summaryQuery = useInventorySummaryQuery(
    { branch_id: branchId, product_id: productId },
    { enabled: isEnabled }
  );

  const isNonLot = product?.lot_tracking_required === false;
  const allLots = useMemo(
    () => summaryQuery.data?.locations_and_lots ?? [],
    [summaryQuery.data?.locations_and_lots]
  );
  const selectableLots = useMemo(
    () => filterSelectableLots(allLots, transactionType),
    [allLots, transactionType]
  );

  const selectedLot = useMemo(
    () =>
      findMatchingLot({
        lots: allLots,
        locationId,
        batchNumber,
        expiresOn,
        isNonLot,
      }),
    [allLots, locationId, batchNumber, expiresOn, isNonLot]
  );

  const selectedValue = useMemo(() => {
    if (!selectedLot) {
      return '';
    }
    const key = buildLotOptionKey(selectedLot);
    return selectableLots.some((lot) => buildLotOptionKey(lot) === key)
      ? key
      : '';
  }, [selectedLot, selectableLots]);

  const autoSelectedForRef = useRef<string | null>(null);
  const scopeKey = `${transactionType}|${branchId}|${productId}`;

  useEffect(() => {
    if (!isEnabled || transactionType !== 'ADJUSTMENT_OUT') {
      autoSelectedForRef.current = null;
      return;
    }
    if (
      disabled ||
      !summaryQuery.isSuccess ||
      selectableLots.length !== 1 ||
      autoSelectedForRef.current === scopeKey
    ) {
      return;
    }
    const fieldsEmpty =
      !locationId.trim() &&
      !batchNumber.trim() &&
      !manufacturedOn.trim() &&
      !expiresOn.trim();
    const onlyLot = selectableLots[0];
    if (fieldsEmpty && onlyLot) {
      autoSelectedForRef.current = scopeKey;
      onSelectLot(onlyLot, true);
    }
  }, [
    isEnabled,
    transactionType,
    disabled,
    summaryQuery.isSuccess,
    selectableLots,
    scopeKey,
    locationId,
    batchNumber,
    manufacturedOn,
    expiresOn,
    onSelectLot,
  ]);

  const options: SelectOption[] = useMemo(
    () => [
      {
        value: '',
        label:
          transactionType === 'ADJUSTMENT_IN'
            ? 'New batch (enter manually)'
            : selectableLots.length > 0
              ? 'Select existing batch / lot...'
              : summaryQuery.isLoading
                ? 'Loading stocked lots...'
                : 'No stocked lots available',
      },
      ...selectableLots.map((lot) => ({
        value: buildLotOptionKey(lot),
        label: formatLotOptionLabel(lot),
      })),
    ],
    [selectableLots, summaryQuery.isLoading, transactionType]
  );

  const selectedUom = product?.uoms.find((u) => u.product_uom_id === uomId);
  const parsedQty = parseFiniteNumber(enteredQty);
  const requestedBase =
    parsedQty !== null && parsedQty > 0
      ? roundTo4Decimals(parsedQty * (selectedUom?.conversion_to_base ?? 1))
      : null;
  const exceedsOnHand =
    transactionType === 'ADJUSTMENT_OUT' &&
    selectedLot !== undefined &&
    requestedBase !== null &&
    requestedBase > selectedLot.on_hand_qty_base + 1e-9;

  const handleLotChange = (nextKey: string) => {
    if (!nextKey) {
      onSelectLot(null);
      return;
    }
    const matched = selectableLots.find(
      (lot) => buildLotOptionKey(lot) === nextKey
    );
    onSelectLot(matched ?? null);
  };

  return {
    isEnabled,
    summaryQuery,
    options,
    selectedValue,
    selectedLot,
    requestedBase,
    exceedsOnHand,
    baseUom: product?.base_uom_code ?? selectedLot?.base_uom_code ?? '',
    handleLotChange,
  };
}

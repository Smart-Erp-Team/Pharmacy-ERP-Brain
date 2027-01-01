import { useMemo } from 'react';
import { useWatch, type Control } from 'react-hook-form';
import { getTodayLocalIsoDate } from '../../../lib/dateUtils';
import type { Product } from '../../../features/products';
import type { AdjustmentsTxnType, InventoryLocation } from '../../../types/api';
import type { InventoryAdjustmentFormValues } from '../schemas/inventoryAdjustmentSchema';
import {
  buildLineLocationOptions,
  buildLineUomOptions,
} from './useAdjustmentForm';

export function useAdjustmentLineState(params: {
  readonly index: number;
  readonly transactionType: AdjustmentsTxnType;
  readonly productsById: ReadonlyMap<string, Product>;
  readonly locations: readonly InventoryLocation[];
  readonly control: Control<InventoryAdjustmentFormValues>;
}) {
  const { index, transactionType, productsById, locations, control } = params;
  const [
    productId,
    uomId,
    locationId,
    batchNumber,
    manufacturedOn,
    expiresOn,
    enteredQty,
  ] = useWatch({
    control,
    name: [
      `lines.${index}.product_id`,
      `lines.${index}.product_uom_id`,
      `lines.${index}.location_id`,
      `lines.${index}.batch_number`,
      `lines.${index}.manufactured_on`,
      `lines.${index}.expires_on`,
      `lines.${index}.entered_qty`,
    ],
  });

  const selectedProduct = productId ? productsById.get(productId) : undefined;
  const isInbound =
    transactionType === 'OPENING_BALANCE' ||
    transactionType === 'ADJUSTMENT_IN';
  const uomOptions = useMemo(
    () => buildLineUomOptions(selectedProduct?.uoms ?? [], productId, uomId),
    [selectedProduct?.uoms, productId, uomId]
  );
  const locationOptions = useMemo(
    () => buildLineLocationOptions(locations, locationId),
    [locations, locationId]
  );

  return {
    productId,
    uomId,
    locationId,
    batchNumber,
    manufacturedOn,
    expiresOn,
    enteredQty,
    selectedProduct,
    isInbound,
    uomOptions,
    locationOptions,
    todayIso: getTodayLocalIsoDate(),
  };
}

import { useMemo } from 'react';
import { Trash2 } from 'lucide-react';
import { useWatch, type Control, type FieldErrors } from 'react-hook-form';
import { Button } from '../../../components/ui/Button';
import { getTodayLocalIsoDate } from '../../../lib/dateUtils';
import type { Product } from '../../../features/products';
import type {
  AdjustmentsTxnType,
  InventoryLocation,
  StockBalance,
} from '../../../types/api';
import {
  buildLineLocationOptions,
  buildLineUomOptions,
} from '../hooks/useAdjustmentForm';
import type {
  InventoryAdjustmentFormValues,
  InventoryAdjustmentLineFormValues,
} from '../schemas/inventoryAdjustmentSchema';
import { AdjustmentExistingLotPicker } from './AdjustmentExistingLotPicker';
import { AdjustmentLineBaseFields } from './AdjustmentLineBaseFields';
import { AdjustmentLineLotFields } from './AdjustmentLineLotFields';
import { AdjustmentLineQtyCostFields } from './AdjustmentLineQtyCostFields';

export interface AdjustmentLineRowProps {
  branchId: string;
  index: number;
  totalLines: number;
  transactionType: AdjustmentsTxnType;
  disabled: boolean;
  productsById: ReadonlyMap<string, Product>;
  locations: readonly InventoryLocation[];
  control: Control<InventoryAdjustmentFormValues>;
  lineErrors?: FieldErrors<InventoryAdjustmentLineFormValues>;
  onProductChange: (index: number, product: Product | null) => void;
  onSelectLot: (
    index: number,
    lot: StockBalance | null,
    isAutoSelect?: boolean
  ) => void;
  onRemove: (index: number) => void;
}

export function AdjustmentLineRow(props: AdjustmentLineRowProps) {
  const { index, totalLines, transactionType, disabled, control, lineErrors } =
    props;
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

  const selectedProduct = productId
    ? props.productsById.get(productId)
    : undefined;
  const isInbound =
    transactionType === 'OPENING_BALANCE' ||
    transactionType === 'ADJUSTMENT_IN';
  const uomOptions = useMemo(
    () => buildLineUomOptions(selectedProduct?.uoms ?? [], productId, uomId),
    [selectedProduct?.uoms, productId, uomId]
  );
  const locationOptions = useMemo(
    () => buildLineLocationOptions(props.locations, locationId),
    [props.locations, locationId]
  );
  const todayIso = getTodayLocalIsoDate();

  return (
    <div
      role="group"
      aria-label={`Adjustment line ${index + 1}`}
      className="border-border bg-background/50 flex flex-col gap-3 rounded-md border p-4"
    >
      <div className="flex items-center justify-between gap-2">
        <span className="text-body text-text font-semibold">
          Line {index + 1}
        </span>
        <Button
          type="button"
          variant="ghost"
          size="xs"
          disabled={disabled || totalLines <= 1}
          aria-label={`Remove line ${index + 1}`}
          className="text-danger! hover:bg-danger-soft! hover:text-danger!"
          leadingIcon={<Trash2 className="h-3.5 w-3.5" aria-hidden="true" />}
          onClick={() => props.onRemove(index)}
        >
          Remove
        </Button>
      </div>
      <AdjustmentLineBaseFields
        index={index}
        productId={productId}
        selectedProduct={selectedProduct}
        uomOptions={uomOptions}
        locationOptions={locationOptions}
        disabled={disabled}
        control={control}
        lineErrors={lineErrors}
        onProductChange={(next) => props.onProductChange(index, next)}
      />
      <AdjustmentExistingLotPicker
        branchId={props.branchId}
        productId={productId}
        product={selectedProduct}
        uomId={uomId}
        locationId={locationId}
        batchNumber={batchNumber}
        manufacturedOn={manufacturedOn}
        expiresOn={expiresOn}
        enteredQty={enteredQty}
        transactionType={transactionType}
        disabled={disabled}
        onSelectLot={(lot, isAuto) => props.onSelectLot(index, lot, isAuto)}
      />
      <AdjustmentLineLotFields
        index={index}
        isNonLot={selectedProduct?.lot_tracking_required === false}
        isLotTracked={selectedProduct?.lot_tracking_required === true}
        isInbound={isInbound}
        manufacturedOn={manufacturedOn}
        todayIso={todayIso}
        disabled={disabled}
        control={control}
        lineErrors={lineErrors}
      />
      <AdjustmentLineQtyCostFields
        index={index}
        isInbound={isInbound}
        selectedProduct={selectedProduct}
        expiresOn={expiresOn}
        todayIso={todayIso}
        disabled={disabled}
        control={control}
        lineErrors={lineErrors}
      />
    </div>
  );
}

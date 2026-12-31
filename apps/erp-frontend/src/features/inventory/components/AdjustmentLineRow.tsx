import { Trash2 } from 'lucide-react';
import type { Control, FieldErrors } from 'react-hook-form';
import { Button } from '../../../components/ui/Button';
import type { Product } from '../../../features/products';
import type {
  AdjustmentsTxnType,
  InventoryLocation,
  StockBalance,
} from '../../../types/api';
import { useAdjustmentLineState } from '../hooks/useAdjustmentLineState';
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
  const line = useAdjustmentLineState({
    index,
    transactionType,
    productsById: props.productsById,
    locations: props.locations,
    control,
  });

  return (
    <div
      role="group"
      aria-label={`Adjustment line ${index + 1}`}
      className="border-border bg-background/40 flex flex-col gap-3.5 rounded-lg border p-4"
    >
      <div className="flex items-center justify-between gap-2">
        <span className="text-body-sm text-text font-semibold tabular-nums">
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
        productId={line.productId}
        selectedProduct={line.selectedProduct}
        uomOptions={line.uomOptions}
        locationOptions={line.locationOptions}
        disabled={disabled}
        control={control}
        lineErrors={lineErrors}
        onProductChange={(next) => props.onProductChange(index, next)}
      />
      <AdjustmentExistingLotPicker
        branchId={props.branchId}
        productId={line.productId}
        product={line.selectedProduct}
        uomId={line.uomId}
        locationId={line.locationId}
        batchNumber={line.batchNumber}
        manufacturedOn={line.manufacturedOn}
        expiresOn={line.expiresOn}
        enteredQty={line.enteredQty}
        transactionType={transactionType}
        disabled={disabled}
        onSelectLot={(lot, isAuto) => props.onSelectLot(index, lot, isAuto)}
      />
      <AdjustmentLineLotFields
        index={index}
        isNonLot={line.selectedProduct?.lot_tracking_required === false}
        isLotTracked={line.selectedProduct?.lot_tracking_required === true}
        isInbound={line.isInbound}
        manufacturedOn={line.manufacturedOn}
        todayIso={line.todayIso}
        disabled={disabled}
        control={control}
        lineErrors={lineErrors}
      />
      <AdjustmentLineQtyCostFields
        index={index}
        isInbound={line.isInbound}
        selectedProduct={line.selectedProduct}
        expiresOn={line.expiresOn}
        todayIso={line.todayIso}
        disabled={disabled}
        control={control}
        lineErrors={lineErrors}
      />
    </div>
  );
}

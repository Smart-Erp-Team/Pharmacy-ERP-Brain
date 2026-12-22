import { useMemo } from 'react';
import { Trash2 } from 'lucide-react';
import { useWatch, type Control, type FieldErrors } from 'react-hook-form';
import { Alert } from '../../../components/ui/Alert';
import { Button } from '../../../components/ui/Button';
import { getTodayLocalIsoDate } from '../../../lib/dateUtils';
import type { Product } from '../../../features/products';
import type {
  AdjustmentsTxnType,
  InventoryLocation,
  StockBalance,
} from '../../../types/api';
import { buildAdjustmentLineFieldConfigs } from '../hooks/useAdjustmentForm';
import {
  isValidIsoDate,
  type InventoryAdjustmentFormValues,
  type InventoryAdjustmentLineFormValues,
} from '../schemas/inventoryAdjustmentSchema';
import { AdjustmentExistingLotPicker } from './AdjustmentExistingLotPicker';
import { AdjustmentLineFieldGrid } from './AdjustmentLineFieldGrid';

export interface AdjustmentLineRowProps {
  branchId: string;
  index: number;
  totalLines: number;
  transactionType: AdjustmentsTxnType;
  disabled: boolean;
  products: readonly Product[];
  locations: readonly InventoryLocation[];
  control: Control<InventoryAdjustmentFormValues>;
  lineErrors?: FieldErrors<InventoryAdjustmentLineFormValues>;
  onProductChange: (index: number, productId: string) => void;
  onSelectLot: (
    index: number,
    lot: StockBalance | null,
    isAutoSelect?: boolean
  ) => void;
  onRemove: (index: number) => void;
}

export function AdjustmentLineRow({
  branchId,
  index,
  totalLines,
  transactionType,
  disabled,
  products,
  locations,
  control,
  lineErrors,
  onProductChange,
  onSelectLot,
  onRemove,
}: AdjustmentLineRowProps) {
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
  const selectedProduct = products.find((p) => p.product_id === productId);
  const configs = useMemo(
    () =>
      buildAdjustmentLineFieldConfigs({
        index,
        transactionType,
        disabled,
        products,
        locations,
        productId,
        uomId,
        locationId,
        lineErrors,
        onProductChange,
      }),
    [
      index,
      transactionType,
      disabled,
      products,
      locations,
      productId,
      uomId,
      locationId,
      lineErrors,
      onProductChange,
    ]
  );
  const todayIso = getTodayLocalIsoDate();
  const isExpiredInbound =
    (transactionType === 'OPENING_BALANCE' ||
      transactionType === 'ADJUSTMENT_IN') &&
    expiresOn.trim().length > 0 &&
    isValidIsoDate(expiresOn) &&
    expiresOn.trim() <= todayIso;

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
          disabled={disabled || totalLines <= 1}
          aria-label={`Remove line ${index + 1}`}
          leadingIcon={<Trash2 className="h-4 w-4" aria-hidden="true" />}
          onClick={() => onRemove(index)}
        >
          Remove
        </Button>
      </div>
      <AdjustmentLineFieldGrid
        control={control}
        selectFields={configs.selectFields}
        inputFields={configs.inputFields}
        todayIso={todayIso}
      />
      <AdjustmentExistingLotPicker
        branchId={branchId}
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
        onSelectLot={(lot, isAutoSelect) =>
          onSelectLot(index, lot, isAutoSelect)
        }
      />
      {isExpiredInbound ? (
        <Alert variant="warning">
          This batch expiry date ({expiresOn.trim()}) is today or in the past.
          Confirm before posting expired stock.
        </Alert>
      ) : null}
    </div>
  );
}

import { useMemo, useState } from 'react';
import { Trash2 } from 'lucide-react';
import {
  Controller,
  useWatch,
  type Control,
  type FieldErrors,
} from 'react-hook-form';
import { Alert } from '../../../components/ui/Alert';
import { Button } from '../../../components/ui/Button';
import { Input } from '../../../components/ui/Input';
import { Select } from '../../../components/ui/Select';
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
import {
  isValidIsoDate,
  type InventoryAdjustmentFormValues,
  type InventoryAdjustmentLineFormValues,
} from '../schemas/inventoryAdjustmentSchema';
import { AdjustmentExistingLotPicker } from './AdjustmentExistingLotPicker';
import { AdjustmentProductPicker } from './AdjustmentProductPicker';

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

export function AdjustmentLineRow({
  branchId,
  index,
  totalLines,
  transactionType,
  disabled,
  productsById,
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
  const [showManufactureDate, setShowManufactureDate] = useState(false);

  const selectedProduct = productId ? productsById.get(productId) : undefined;
  const isNonLot = selectedProduct?.lot_tracking_required === false;
  const isLotTracked = selectedProduct?.lot_tracking_required === true;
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

  const todayIso = getTodayLocalIsoDate();
  const isExpiredInbound =
    isInbound &&
    expiresOn.trim().length > 0 &&
    isValidIsoDate(expiresOn) &&
    expiresOn.trim() <= todayIso;

  const isMfgExpanded =
    !isInbound ||
    showManufactureDate ||
    manufacturedOn.trim().length > 0 ||
    Boolean(lineErrors?.manufactured_on?.message);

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

      <div className="grid grid-cols-1 gap-3 md:grid-cols-2 lg:grid-cols-3">
        <AdjustmentProductPicker
          selectedProduct={selectedProduct}
          disabled={disabled}
          error={lineErrors?.product_id?.message}
          onSelectProduct={(nextProduct) => onProductChange(index, nextProduct)}
        />
        <Controller
          name={`lines.${index}.product_uom_id`}
          control={control}
          render={({ field }) => (
            <Select
              label="Unit"
              name={field.name}
              options={uomOptions}
              value={field.value}
              onBlur={field.onBlur}
              onChange={(event) => field.onChange(event.target.value)}
              disabled={disabled || !productId}
              error={lineErrors?.product_uom_id?.message}
            />
          )}
        />
        <Controller
          name={`lines.${index}.location_id`}
          control={control}
          render={({ field }) => (
            <Select
              label="Shelf / Location"
              name={field.name}
              options={locationOptions}
              value={field.value}
              onBlur={field.onBlur}
              onChange={(event) => field.onChange(event.target.value)}
              disabled={disabled}
              error={lineErrors?.location_id?.message}
            />
          )}
        />
      </div>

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

      {isNonLot ? (
        <div className="flex flex-col gap-1.5">
          <p className="text-caption text-text-muted">
            No batch or expiry tracking needed for this medicine.
          </p>
          {lineErrors?.batch_number?.message ||
          lineErrors?.expires_on?.message ||
          lineErrors?.manufactured_on?.message ? (
            <Alert variant="danger">
              {[
                lineErrors.batch_number?.message,
                lineErrors.expires_on?.message,
                lineErrors.manufactured_on?.message,
              ]
                .filter(Boolean)
                .join(' ')}
            </Alert>
          ) : null}
        </div>
      ) : (
        <div className="flex flex-col gap-2">
          <div className="grid grid-cols-1 gap-3 md:grid-cols-2 lg:grid-cols-3">
            <Controller
              name={`lines.${index}.batch_number`}
              control={control}
              render={({ field }) => (
                <Input
                  label="Batch number"
                  name={field.name}
                  type="text"
                  maxLength={80}
                  placeholder="e.g. LOT-2601"
                  required={isLotTracked}
                  value={field.value}
                  onBlur={field.onBlur}
                  onChange={(event) => field.onChange(event.target.value)}
                  disabled={disabled}
                  error={lineErrors?.batch_number?.message}
                />
              )}
            />
            <Controller
              name={`lines.${index}.expires_on`}
              control={control}
              render={({ field }) => (
                <Input
                  label="Expiry date"
                  name={field.name}
                  type="date"
                  required={isLotTracked}
                  value={field.value}
                  onBlur={field.onBlur}
                  onChange={(event) => field.onChange(event.target.value)}
                  disabled={disabled}
                  error={lineErrors?.expires_on?.message}
                />
              )}
            />
            {isMfgExpanded ? (
              <Controller
                name={`lines.${index}.manufactured_on`}
                control={control}
                render={({ field }) => (
                  <Input
                    label="Manufacture date"
                    name={field.name}
                    type="date"
                    max={todayIso}
                    value={field.value}
                    onBlur={field.onBlur}
                    onChange={(event) => field.onChange(event.target.value)}
                    disabled={disabled}
                    error={lineErrors?.manufactured_on?.message}
                  />
                )}
              />
            ) : (
              <div className="flex items-end pb-1">
                <Button
                  type="button"
                  variant="ghost"
                  size="sm"
                  disabled={disabled}
                  onClick={() => setShowManufactureDate(true)}
                >
                  + Add manufacture date
                </Button>
              </div>
            )}
          </div>
        </div>
      )}

      <div className="grid grid-cols-1 gap-3 md:grid-cols-2 lg:grid-cols-3">
        <Controller
          name={`lines.${index}.entered_qty`}
          control={control}
          render={({ field }) => (
            <Input
              label="Quantity"
              name={field.name}
              type="text"
              inputMode="decimal"
              placeholder="e.g. 10"
              required
              value={field.value}
              onBlur={field.onBlur}
              onChange={(event) => field.onChange(event.target.value)}
              disabled={disabled}
              hint={
                selectedProduct
                  ? `Base unit: ${selectedProduct.base_uom_code}`
                  : undefined
              }
              error={lineErrors?.entered_qty?.message}
            />
          )}
        />
        {isInbound ? (
          <Controller
            name={`lines.${index}.unit_cost_entered`}
            control={control}
            render={({ field }) => (
              <Input
                label="Unit cost"
                name={field.name}
                type="text"
                inputMode="decimal"
                placeholder="0.00"
                required
                value={field.value}
                onBlur={field.onBlur}
                onChange={(event) => field.onChange(event.target.value)}
                disabled={disabled}
                hint="Cost per unit you are adding"
                error={lineErrors?.unit_cost_entered?.message}
              />
            )}
          />
        ) : null}
      </div>

      {isExpiredInbound ? (
        <Alert variant="warning">
          This batch expiry date ({expiresOn.trim()}) is today or in the past.
          Confirm before saving expired stock.
        </Alert>
      ) : null}
    </div>
  );
}

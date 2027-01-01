import { Controller, type Control, type FieldErrors } from 'react-hook-form';
import { Alert } from '../../../components/ui/Alert';
import { Input } from '../../../components/ui/Input';
import { formatIsoDate } from '../../../lib/dateUtils';
import type { Product } from '../../../features/products';
import {
  isValidIsoDate,
  type InventoryAdjustmentFormValues,
  type InventoryAdjustmentLineFormValues,
} from '../schemas/inventoryAdjustmentSchema';

export interface AdjustmentLineQtyCostFieldsProps {
  readonly index: number;
  readonly isInbound: boolean;
  readonly selectedProduct: Product | undefined;
  readonly expiresOn: string;
  readonly todayIso: string;
  readonly disabled: boolean;
  readonly control: Control<InventoryAdjustmentFormValues>;
  readonly lineErrors?: FieldErrors<InventoryAdjustmentLineFormValues>;
}

export function AdjustmentLineQtyCostFields({
  index,
  isInbound,
  selectedProduct,
  expiresOn,
  todayIso,
  disabled,
  control,
  lineErrors,
}: AdjustmentLineQtyCostFieldsProps) {
  const isExpiredInbound =
    isInbound &&
    expiresOn.trim().length > 0 &&
    isValidIsoDate(expiresOn) &&
    expiresOn.trim() <= todayIso;

  return (
    <>
      <div className="grid grid-cols-1 gap-3 md:grid-cols-2 lg:grid-cols-3">
        <Controller
          name={`lines.${index}.entered_qty`}
          control={control}
          render={({ field }) => (
            <Input
              required
              label="Quantity"
              name={field.name}
              type="text"
              inputMode="decimal"
              placeholder="e.g. 10"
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
                required
                label="Unit cost (EGP)"
                name={field.name}
                type="text"
                inputMode="decimal"
                placeholder="0.00"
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
          This batch expiry date (
          {formatIsoDate(expiresOn.trim(), expiresOn.trim())}) is today or in
          the past. Confirm before saving expired stock.
        </Alert>
      ) : null}
    </>
  );
}

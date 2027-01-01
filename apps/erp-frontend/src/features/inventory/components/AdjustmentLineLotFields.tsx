import { useState } from 'react';
import { Controller, type Control, type FieldErrors } from 'react-hook-form';
import { Alert } from '../../../components/ui/Alert';
import { Button } from '../../../components/ui/Button';
import { Input } from '../../../components/ui/Input';
import type {
  InventoryAdjustmentFormValues,
  InventoryAdjustmentLineFormValues,
} from '../schemas/inventoryAdjustmentSchema';

export interface AdjustmentLineLotFieldsProps {
  readonly index: number;
  readonly isNonLot: boolean;
  readonly isLotTracked: boolean;
  readonly isInbound: boolean;
  readonly manufacturedOn: string;
  readonly todayIso: string;
  readonly disabled: boolean;
  readonly control: Control<InventoryAdjustmentFormValues>;
  readonly lineErrors?: FieldErrors<InventoryAdjustmentLineFormValues>;
}

export function AdjustmentLineLotFields({
  index,
  isNonLot,
  isLotTracked,
  isInbound,
  manufacturedOn,
  todayIso,
  disabled,
  control,
  lineErrors,
}: AdjustmentLineLotFieldsProps) {
  const [showManufactureDate, setShowManufactureDate] = useState(false);

  if (isNonLot) {
    return (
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
    );
  }

  const isMfgExpanded =
    !isInbound ||
    showManufactureDate ||
    manufacturedOn.trim().length > 0 ||
    Boolean(lineErrors?.manufactured_on?.message);

  return (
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
        <div className="flex items-end pb-0.5">
          <Button
            type="button"
            variant="ghost"
            size="md"
            disabled={disabled}
            onClick={() => setShowManufactureDate(true)}
          >
            + Add manufacture date
          </Button>
        </div>
      )}
    </div>
  );
}

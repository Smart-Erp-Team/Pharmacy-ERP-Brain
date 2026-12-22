import {
  Controller,
  type Control,
  type FieldErrors,
  type UseFormSetValue,
} from 'react-hook-form';
import { Input } from '../../../../components/ui/Input';
import { Select, type SelectOption } from '../../../../components/ui/Select';
import type { ProductUom } from '../../../products';
import type { ReturnDisposition } from '../../../../types/api';
import {
  RETURN_DISPOSITION_DESCRIPTIONS,
  RETURN_DISPOSITION_OPTIONS,
  type SalesReturnFormValues,
  type SalesReturnLineFormValues,
} from '../../schemas/salesReturnSchema';

export interface ReturnLineControlsGridProps {
  index: number;
  control: Control<SalesReturnFormValues>;
  setValue: UseFormSetValue<SalesReturnFormValues>;
  allowedUoms: readonly ProductUom[];
  uomOptions: readonly SelectOption[];
  uomsUnavailable: boolean;
  activeDisposition: ReturnDisposition;
  isSelected: boolean;
  controlsDisabled: boolean;
  lineErrors?: FieldErrors<SalesReturnLineFormValues>;
}

const DISPOSITION_OPTIONS: readonly SelectOption[] =
  RETURN_DISPOSITION_OPTIONS.map(({ value, label }) => ({ value, label }));

export function ReturnLineControlsGrid({
  index,
  control,
  setValue,
  allowedUoms,
  uomOptions,
  uomsUnavailable,
  activeDisposition,
  isSelected,
  controlsDisabled,
  lineErrors,
}: ReturnLineControlsGridProps) {
  return (
    <div className="grid grid-cols-1 gap-3 md:grid-cols-3">
      <Controller
        control={control}
        name={`lines.${index}.entered_uom_id`}
        render={({ field }) => (
          <Select
            label="Return unit"
            name={field.name}
            options={uomOptions}
            value={field.value}
            disabled={controlsDisabled}
            onBlur={field.onBlur}
            onChange={(event) => {
              const nextUomId = event.target.value;
              field.onChange(nextUomId);
              const chosen = allowedUoms.find(
                (uom) => uom.product_uom_id === nextUomId
              );
              if (chosen) {
                setValue(
                  `lines.${index}.conversion_to_base`,
                  chosen.conversion_to_base,
                  { shouldValidate: true }
                );
              }
            }}
            hint={
              uomsUnavailable
                ? 'Using sold unit (catalog lookup unavailable).'
                : undefined
            }
            error={lineErrors?.entered_uom_id?.message}
          />
        )}
      />
      <Controller
        control={control}
        name={`lines.${index}.entered_qty`}
        render={({ field }) => (
          <Input
            label="Return quantity"
            type="number"
            inputMode="decimal"
            step="any"
            min="0.0001"
            placeholder="e.g. 1 or 0.5"
            required={isSelected}
            disabled={controlsDisabled}
            error={lineErrors?.entered_qty?.message}
            {...field}
          />
        )}
      />
      <Controller
        control={control}
        name={`lines.${index}.disposition`}
        render={({ field }) => (
          <Select
            label="Disposition"
            name={field.name}
            options={DISPOSITION_OPTIONS}
            value={field.value}
            disabled={controlsDisabled}
            onBlur={field.onBlur}
            onChange={(event) => field.onChange(event.target.value)}
            hint={RETURN_DISPOSITION_DESCRIPTIONS[activeDisposition]}
            error={lineErrors?.disposition?.message}
          />
        )}
      />
    </div>
  );
}

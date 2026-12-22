import { Controller, type Control } from 'react-hook-form';
import { Input } from '../../../components/ui/Input';
import { Select } from '../../../components/ui/Select';
import type { buildAdjustmentLineFieldConfigs } from '../hooks/useAdjustmentForm';
import type { InventoryAdjustmentFormValues } from '../schemas/inventoryAdjustmentSchema';

type LineFieldConfigs = ReturnType<typeof buildAdjustmentLineFieldConfigs>;

export interface AdjustmentLineFieldGridProps {
  control: Control<InventoryAdjustmentFormValues>;
  selectFields: LineFieldConfigs['selectFields'];
  inputFields: LineFieldConfigs['inputFields'];
  todayIso: string;
}

export function AdjustmentLineFieldGrid({
  control,
  selectFields,
  inputFields,
  todayIso,
}: AdjustmentLineFieldGridProps) {
  return (
    <div className="grid grid-cols-1 gap-3 md:grid-cols-2 lg:grid-cols-3">
      {selectFields.map((item) => (
        <Controller
          key={item.name}
          name={item.name}
          control={control}
          render={({ field }) => (
            <Select
              label={item.label}
              name={field.name}
              options={item.options}
              value={field.value}
              onBlur={field.onBlur}
              onChange={(e) =>
                item.onValueChange
                  ? item.onValueChange(e.target.value)
                  : field.onChange(e.target.value)
              }
              disabled={item.isDisabled}
              hint={item.hint}
              error={item.error}
            />
          )}
        />
      ))}
      {inputFields.map((item) => (
        <Controller
          key={item.name}
          name={item.name}
          control={control}
          render={({ field }) => (
            <Input
              label={item.label}
              name={field.name}
              type={item.type}
              max={
                item.name.endsWith('.manufactured_on') ? todayIso : undefined
              }
              inputMode={item.inputMode}
              maxLength={item.maxLength}
              placeholder={item.placeholder}
              required={item.isRequired}
              value={field.value}
              onBlur={field.onBlur}
              onChange={(e) => field.onChange(e.target.value)}
              disabled={item.isDisabled}
              hint={item.hint}
              error={item.error}
            />
          )}
        />
      ))}
    </div>
  );
}

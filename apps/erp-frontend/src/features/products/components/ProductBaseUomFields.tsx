import {
  Controller,
  useWatch,
  type Control,
  type FieldErrors,
  type UseFormRegister,
} from 'react-hook-form';
import { Input } from '../../../components/ui/Input';
import { Toggle } from '../../../components/ui/Toggle';

export interface LegacyBaseUomFieldsValues {
  sold_in_sub_units: boolean;
  base_uom: {
    uom_code: string;
    display_name: string;
    is_sellable: boolean;
    is_purchasable: boolean;
    sale_unit_price: string;
  };
}

export interface ProductBaseUomFieldsProps {
  disabled: boolean;
  soldInSubUnits: boolean;
  register: UseFormRegister<LegacyBaseUomFieldsValues>;
  control: Control<LegacyBaseUomFieldsValues>;
  errors: FieldErrors<LegacyBaseUomFieldsValues>['base_uom'];
  soldInSubUnitsError?: string;
  onSubUnitsToggle: (nextSoldInSubUnits: boolean) => void;
  onSellableChange: (nextSellable: boolean) => void;
}

export function ProductBaseUomFields({
  disabled,
  soldInSubUnits,
  register,
  control,
  errors,
  soldInSubUnitsError,
  onSubUnitsToggle,
  onSellableChange,
}: ProductBaseUomFieldsProps) {
  const isSellable = useWatch({
    control,
    name: 'base_uom.is_sellable',
  });

  return (
    <fieldset className="border-border bg-background/50 flex flex-col gap-3 rounded-md border p-4">
      <legend className="text-card-title text-text px-1">
        Base unit of measure
      </legend>
      <p className="text-body-sm text-text-muted -mt-1">
        {soldInSubUnits
          ? 'Smallest selling unit (equals 1).'
          : 'Single-unit medicine (equals 1).'}
      </p>

      <div className="flex flex-col gap-1">
        <Toggle
          label="Sold in smaller sub-units (Strip / Tablet)?"
          description="Enable when a box contains smaller strips or tablets for unit-level sales."
          checked={soldInSubUnits}
          onChange={onSubUnitsToggle}
          disabled={disabled}
        />
        {soldInSubUnitsError ? (
          <p role="alert" className="text-body-sm text-danger font-medium">
            {soldInSubUnitsError}
          </p>
        ) : null}
      </div>

      <div className="grid grid-cols-1 gap-4 sm:grid-cols-2">
        <Input
          label="Base unit code"
          placeholder={soldInSubUnits ? 'TAB' : 'BOX'}
          hint={
            soldInSubUnits
              ? 'Base unit (e.g. TAB, STRIP, CAPS) equals 1.'
              : undefined
          }
          maxLength={20}
          disabled={disabled}
          error={errors?.uom_code?.message}
          {...register('base_uom.uom_code')}
        />
        <Input
          label="Display name"
          placeholder={soldInSubUnits ? 'Tablet' : 'Box'}
          maxLength={50}
          disabled={disabled}
          error={errors?.display_name?.message}
          {...register('base_uom.display_name')}
        />
      </div>

      <div className="flex flex-col gap-3">
        <div className="flex flex-col gap-1">
          <Toggle
            label="Sellable"
            description="Allow selling this unit at POS."
            checked={isSellable}
            onChange={onSellableChange}
            disabled={disabled}
          />
          {errors?.is_sellable?.message ? (
            <p role="alert" className="text-body-sm text-danger font-medium">
              {errors.is_sellable.message}
            </p>
          ) : null}
        </div>

        <div className="flex flex-col gap-1">
          <Controller
            name="base_uom.is_purchasable"
            control={control}
            render={({ field }) => (
              <Toggle
                label="Purchasable"
                description="Allow ordering this unit from suppliers."
                checked={field.value}
                onChange={field.onChange}
                disabled={disabled}
              />
            )}
          />
          {errors?.is_purchasable?.message ? (
            <p role="alert" className="text-body-sm text-danger font-medium">
              {errors.is_purchasable.message}
            </p>
          ) : null}
        </div>
      </div>

      <Input
        type="text"
        inputMode="decimal"
        label="Selling price"
        placeholder="0.00"
        disabled={disabled || !isSellable}
        hint={
          isSellable
            ? 'Required selling price for this unit (0 or higher).'
            : 'Disabled while not sold at POS.'
        }
        error={errors?.sale_unit_price?.message}
        {...register('base_uom.sale_unit_price')}
      />
    </fieldset>
  );
}

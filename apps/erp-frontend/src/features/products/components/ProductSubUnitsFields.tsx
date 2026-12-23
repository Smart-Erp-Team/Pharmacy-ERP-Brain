import {
  Controller,
  useWatch,
  type Control,
  type FieldErrors,
  type UseFormRegister,
} from 'react-hook-form';
import { Input } from '../../../components/ui/Input';
import { Toggle } from '../../../components/ui/Toggle';

export interface LegacySubUnitFieldsValues {
  include_strip: boolean;
  strip_uom: {
    uom_code: string;
    display_name: string;
    conversion_to_base: string;
    is_sellable: boolean;
    is_purchasable: boolean;
    sale_unit_price: string;
  };
  box_uom: {
    uom_code: string;
    display_name: string;
    conversion_to_base: string;
    is_sellable: boolean;
    is_purchasable: boolean;
    sale_unit_price: string;
  };
}

export interface ProductSubUnitsFieldsProps {
  disabled: boolean;
  register: UseFormRegister<LegacySubUnitFieldsValues>;
  control: Control<LegacySubUnitFieldsValues>;
  errors: FieldErrors<LegacySubUnitFieldsValues>;
  onIncludeStripChange: (nextIncludeStrip: boolean) => void;
  onSubUnitSellableChange: (
    uomKey: 'strip_uom' | 'box_uom',
    nextSellable: boolean
  ) => void;
}

const SUB_UNIT_KEYS = ['strip_uom', 'box_uom'] as const;

export function ProductSubUnitsFields({
  disabled,
  register,
  control,
  errors,
  onIncludeStripChange,
  onSubUnitSellableChange,
}: ProductSubUnitsFieldsProps) {
  const includeStrip = useWatch({ control, name: 'include_strip' });
  const isStripSellable = useWatch({ control, name: 'strip_uom.is_sellable' });
  const isBoxSellable = useWatch({ control, name: 'box_uom.is_sellable' });
  const visibleKeys = includeStrip ? SUB_UNIT_KEYS : (['box_uom'] as const);

  return (
    <div className="flex flex-col gap-3">
      <div className="border-border bg-background/50 flex flex-col gap-1.5 rounded-md border p-4">
        <Toggle
          label="Include middle strip unit?"
          description="Enable if boxes contain inner strips (e.g. Tablet -> Strip -> Box)."
          checked={includeStrip}
          onChange={onIncludeStripChange}
          disabled={disabled}
        />
        {errors.include_strip?.message ? (
          <p role="alert" className="text-body-sm text-danger font-medium">
            {errors.include_strip.message}
          </p>
        ) : null}
      </div>

      {visibleKeys.map((key) => {
        const isStrip = key === 'strip_uom';
        const prefix = isStrip ? 'Strip' : 'Box';
        const isSellable = isStrip ? isStripSellable : isBoxSellable;
        const unitErrors = errors[key];
        return (
          <fieldset
            key={key}
            className="border-border bg-background/50 flex flex-col gap-3 rounded-md border p-4"
          >
            <legend className="text-card-title text-text px-1">
              {isStrip ? 'Middle strip unit' : 'Top-level box unit'}
            </legend>
            <div className="grid grid-cols-1 gap-4 sm:grid-cols-2">
              <Input
                label={`${prefix} unit code`}
                placeholder={isStrip ? 'STRIP' : 'BOX'}
                maxLength={20}
                disabled={disabled}
                error={unitErrors?.uom_code?.message}
                {...register(`${key}.uom_code`)}
              />
              <Input
                label={`${prefix} display name`}
                placeholder={prefix}
                maxLength={50}
                disabled={disabled}
                error={unitErrors?.display_name?.message}
                {...register(`${key}.display_name`)}
              />
              <Input
                type="text"
                inputMode="numeric"
                label={
                  isStrip ? 'Base units per strip' : 'Total base units per box'
                }
                placeholder={isStrip ? '10' : '20'}
                hint={
                  isStrip
                    ? 'Whole number of 2 or more.'
                    : 'Whole number of 2 or more.'
                }
                disabled={disabled}
                error={unitErrors?.conversion_to_base?.message}
                {...register(`${key}.conversion_to_base`)}
              />
              <Input
                type="text"
                inputMode="decimal"
                label={`${prefix} selling price`}
                placeholder="0.00"
                disabled={disabled || !isSellable}
                hint={
                  isSellable
                    ? 'Required selling price (0 or higher).'
                    : 'Disabled while not sold at POS.'
                }
                error={unitErrors?.sale_unit_price?.message}
                {...register(`${key}.sale_unit_price`)}
              />
            </div>
            <Toggle
              label={`${prefix} sellable`}
              description={`Allow selling ${isStrip ? 'individual strips' : 'full boxes'} at POS.`}
              checked={isSellable}
              onChange={(next) => onSubUnitSellableChange(key, next)}
              disabled={disabled}
            />
            <Controller
              name={`${key}.is_purchasable`}
              control={control}
              render={({ field }) => (
                <Toggle
                  label={`${prefix} purchasable`}
                  description={`Allow ordering ${isStrip ? 'strips' : 'full boxes'} from suppliers.`}
                  checked={field.value}
                  onChange={field.onChange}
                  disabled={disabled}
                />
              )}
            />
          </fieldset>
        );
      })}
    </div>
  );
}

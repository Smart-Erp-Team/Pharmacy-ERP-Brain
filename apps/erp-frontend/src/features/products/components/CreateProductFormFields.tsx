import {
  Controller,
  type Control,
  type FieldErrors,
  type UseFormRegister,
} from 'react-hook-form';
import { Toggle } from '../../../components/ui/Toggle';
import type { ProductCategory } from '../../../types/api';
import type { CreateProductFormValues } from '../schemas/productSchema';
import { CreateProductCoreFields } from './CreateProductCoreFields';
import type { ProductBarcodeControllerState } from './ProductBarcodeField';
import { ProductMoreDetailsDrawer } from './ProductMoreDetailsDrawer';
import { ProductSubUnitsDrawer } from './ProductSubUnitsDrawer';

export interface CreateProductFormFieldsProps {
  categories: readonly ProductCategory[];
  disabled: boolean;
  register: UseFormRegister<CreateProductFormValues>;
  control: Control<CreateProductFormValues>;
  errors: FieldErrors<CreateProductFormValues>;
  barcodeField: ProductBarcodeControllerState;
  onNameChange: (nextName: string) => void;
  onSkuManualEdit: () => void;
  onMainUnitChange: (nextCode: string) => void;
  onHasStripToggle: (next: boolean) => void;
  onHasTabletToggle: (next: boolean) => void;
  onSellableForUnit: (
    uomKey: 'main_uom' | 'strip_uom' | 'tablet_uom',
    nextSellable: boolean
  ) => void;
}

export function CreateProductFormFields(props: CreateProductFormFieldsProps) {
  const { disabled, register, control, errors } = props;

  return (
    <>
      <CreateProductCoreFields
        categories={props.categories}
        disabled={disabled}
        register={register}
        control={control}
        errors={errors}
        barcodeField={props.barcodeField}
        onNameChange={props.onNameChange}
        onSkuManualEdit={props.onSkuManualEdit}
        onMainUnitChange={props.onMainUnitChange}
      />

      <div className="flex flex-col gap-1">
        <Controller
          name="lot_tracking_required"
          control={control}
          render={({ field }) => (
            <Toggle
              label="Track batch & expiry dates"
              description="Recommended for medicines. Turn off for non-expiring items."
              checked={field.value}
              onChange={field.onChange}
              disabled={disabled}
            />
          )}
        />
        {errors.lot_tracking_required?.message ? (
          <p role="alert" className="text-body-sm text-danger font-medium">
            {errors.lot_tracking_required.message}
          </p>
        ) : null}
      </div>

      <ProductSubUnitsDrawer
        disabled={disabled}
        register={register}
        control={control}
        errors={errors}
        onHasStripToggle={props.onHasStripToggle}
        onHasTabletToggle={props.onHasTabletToggle}
        onSellableChange={(uomKey, next) =>
          props.onSellableForUnit(uomKey, next)
        }
      />

      <ProductMoreDetailsDrawer
        disabled={disabled}
        register={register}
        control={control}
        errors={errors}
        onMainSellableChange={(next) =>
          props.onSellableForUnit('main_uom', next)
        }
      />
    </>
  );
}

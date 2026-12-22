import { useMemo } from 'react';
import {
  Controller,
  useWatch,
  type Control,
  type FieldErrors,
  type UseFormRegister,
} from 'react-hook-form';
import { Input } from '../../../components/ui/Input';
import { Select } from '../../../components/ui/Select';
import { Toggle } from '../../../components/ui/Toggle';
import type { ProductCategory } from '../../../types/api';
import {
  buildProductCategoryOptions,
  EDIT_PRODUCT_TEXT_FIELDS,
} from '../hooks/useProductsPageState';
import type { CreateProductFormValues } from '../schemas/productSchema';
import {
  ProductBarcodeField,
  type ProductBarcodeControllerState,
} from './ProductBarcodeField';
import { ProductBaseUomFields } from './ProductBaseUomFields';
import { ProductSubUnitsFields } from './ProductSubUnitsFields';

export interface CreateProductFormFieldsProps {
  categories: readonly ProductCategory[];
  disabled: boolean;
  register: UseFormRegister<CreateProductFormValues>;
  control: Control<CreateProductFormValues>;
  errors: FieldErrors<CreateProductFormValues>;
  barcodeField: ProductBarcodeControllerState;
  onSellableChange: (nextSellable: boolean) => void;
  onSubUnitsToggle: (nextSoldInSubUnits: boolean) => void;
  onIncludeStripToggle: (nextIncludeStrip: boolean) => void;
  onSubUnitSellableChange: (
    uomKey: 'strip_uom' | 'box_uom',
    nextSellable: boolean
  ) => void;
}

export function CreateProductFormFields({
  categories,
  disabled,
  register,
  control,
  errors,
  barcodeField,
  onSellableChange,
  onSubUnitsToggle,
  onIncludeStripToggle,
  onSubUnitSellableChange,
}: CreateProductFormFieldsProps) {
  const soldInSubUnits = useWatch({ control, name: 'sold_in_sub_units' });
  const categoryOptions = useMemo(
    () =>
      buildProductCategoryOptions(categories, {
        emptyLabel: 'Select a category',
      }),
    [categories]
  );

  return (
    <>
      <div className="grid grid-cols-1 gap-4 sm:grid-cols-2">
        <Select
          label="Category"
          options={categoryOptions}
          disabled={disabled}
          error={errors.category_id?.message}
          {...register('category_id')}
        />
        <Input
          label="SKU"
          placeholder="ANA-PCM-500-TAB"
          maxLength={40}
          disabled={disabled}
          error={errors.sku?.message}
          {...register('sku')}
        />
        <Controller
          name="barcode"
          control={control}
          render={({ field }) => (
            <ProductBarcodeField
              name={field.name}
              value={field.value}
              disabled={disabled}
              error={errors.barcode?.message}
              barcodeField={barcodeField}
              onChange={field.onChange}
              onBlur={field.onBlur}
            />
          )}
        />
        {EDIT_PRODUCT_TEXT_FIELDS.map((field) => (
          <Input
            key={field.name}
            type={field.type}
            inputMode={'inputMode' in field ? field.inputMode : undefined}
            label={field.label}
            placeholder={field.placeholder}
            maxLength={'maxLength' in field ? field.maxLength : undefined}
            hint={'hint' in field ? field.hint : undefined}
            disabled={disabled}
            error={errors[field.name]?.message}
            {...register(field.name)}
          />
        ))}
      </div>
      <div className="flex flex-col gap-1.5">
        <Controller
          name="lot_tracking_required"
          control={control}
          render={({ field }) => (
            <Toggle
              label="Lot tracking required"
              description="Require batch numbers and expiry dates on stock movements."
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
      <ProductBaseUomFields
        disabled={disabled}
        soldInSubUnits={soldInSubUnits}
        register={register}
        control={control}
        errors={errors.base_uom}
        soldInSubUnitsError={errors.sold_in_sub_units?.message}
        onSubUnitsToggle={onSubUnitsToggle}
        onSellableChange={onSellableChange}
      />
      {soldInSubUnits ? (
        <ProductSubUnitsFields
          disabled={disabled}
          register={register}
          control={control}
          errors={errors}
          onIncludeStripChange={onIncludeStripToggle}
          onSubUnitSellableChange={onSubUnitSellableChange}
        />
      ) : null}
    </>
  );
}

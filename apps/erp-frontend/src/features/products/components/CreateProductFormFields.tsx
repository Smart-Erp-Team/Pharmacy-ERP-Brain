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
import { buildProductCategoryOptions } from '../hooks/useProductsPageState';
import type { CreateProductFormValues } from '../schemas/productSchema';
import { MAIN_UNIT_SELECT_OPTIONS } from '../schemas/productUnitMath';
import {
  ProductBarcodeField,
  type ProductBarcodeControllerState,
} from './ProductBarcodeField';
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

export function CreateProductFormFields({
  categories,
  disabled,
  register,
  control,
  errors,
  barcodeField,
  onNameChange,
  onSkuManualEdit,
  onMainUnitChange,
  onHasStripToggle,
  onHasTabletToggle,
  onSellableForUnit,
}: CreateProductFormFieldsProps) {
  const mainSellable = useWatch({ control, name: 'main_uom.is_sellable' });
  const mainCode = useWatch({ control, name: 'main_uom.uom_code' });
  const categoryOptions = useMemo(
    () =>
      buildProductCategoryOptions(categories, {
        emptyLabel: 'Select a category',
      }),
    [categories]
  );

  const nameReg = register('name');
  const skuReg = register('sku');

  return (
    <>
      <div className="grid grid-cols-1 gap-4 sm:grid-cols-2">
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
        <Input
          label="Medicine Name"
          placeholder="Panadol 500mg Tablets"
          maxLength={180}
          disabled={disabled}
          error={errors.name?.message}
          {...nameReg}
          onChange={(e) => {
            void nameReg.onChange(e);
            onNameChange(e.target.value);
          }}
        />
        <Select
          label="Category"
          options={categoryOptions}
          disabled={disabled}
          error={errors.category_id?.message}
          {...register('category_id')}
        />
        <Input
          type="text"
          inputMode="decimal"
          label="Selling Price (EGP)"
          placeholder={mainSellable ? '0.00' : 'Not sold at POS'}
          disabled={disabled || !mainSellable}
          error={errors.main_uom?.sale_unit_price?.message}
          {...register('main_uom.sale_unit_price')}
        />
        <Select
          label="Main Unit"
          options={MAIN_UNIT_SELECT_OPTIONS}
          value={mainCode}
          disabled={disabled}
          error={errors.main_uom?.uom_code?.message}
          onChange={(e) => onMainUnitChange(e.target.value)}
        />
        <div className="sm:col-span-2">
          <Input
            label="Item Code (SKU)"
            placeholder="Auto-filled from medicine name"
            maxLength={40}
            disabled={disabled}
            error={errors.sku?.message}
            {...skuReg}
            onChange={(e) => {
              onSkuManualEdit();
              void skuReg.onChange(e);
            }}
          />
        </div>
      </div>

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
        onHasStripToggle={onHasStripToggle}
        onHasTabletToggle={onHasTabletToggle}
        onSellableChange={(uomKey, next) => onSellableForUnit(uomKey, next)}
      />

      <ProductMoreDetailsDrawer
        disabled={disabled}
        register={register}
        control={control}
        errors={errors}
        onMainSellableChange={(next) => onSellableForUnit('main_uom', next)}
      />
    </>
  );
}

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
import type { ProductCategory } from '../../../types/api';
import { buildProductCategoryOptions } from '../hooks/useProductsPageState';
import type { CreateProductFormValues } from '../schemas/productSchema';
import { MAIN_UNIT_SELECT_OPTIONS } from '../schemas/productUnitMath';
import {
  ProductBarcodeField,
  type ProductBarcodeControllerState,
} from './ProductBarcodeField';

export interface CreateProductCoreFieldsProps {
  readonly categories: readonly ProductCategory[];
  readonly disabled: boolean;
  readonly register: UseFormRegister<CreateProductFormValues>;
  readonly control: Control<CreateProductFormValues>;
  readonly errors: FieldErrors<CreateProductFormValues>;
  readonly barcodeField: ProductBarcodeControllerState;
  readonly onNameChange: (nextName: string) => void;
  readonly onSkuManualEdit: () => void;
  readonly onMainUnitChange: (nextCode: string) => void;
}

export function CreateProductCoreFields({
  categories,
  disabled,
  register,
  control,
  errors,
  barcodeField,
  onNameChange,
  onSkuManualEdit,
  onMainUnitChange,
}: CreateProductCoreFieldsProps) {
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
    <div className="grid grid-cols-1 gap-4 sm:grid-cols-2">
      <Controller
        name="barcode"
        control={control}
        render={({ field }) => (
          <ProductBarcodeField
            autoFocus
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
        required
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
        required
        label="Category"
        options={categoryOptions}
        disabled={disabled}
        error={errors.category_id?.message}
        {...register('category_id')}
      />
      <Input
        required={mainSellable}
        type="text"
        inputMode="decimal"
        label="Selling Price (EGP)"
        placeholder={mainSellable ? '0.00' : 'Not sold at POS'}
        disabled={disabled || !mainSellable}
        error={errors.main_uom?.sale_unit_price?.message}
        {...register('main_uom.sale_unit_price')}
      />
      <Select
        required
        label="Main Unit"
        options={MAIN_UNIT_SELECT_OPTIONS}
        value={mainCode}
        disabled={disabled}
        error={errors.main_uom?.uom_code?.message}
        onChange={(e) => onMainUnitChange(e.target.value)}
      />
      <div className="sm:col-span-2">
        <Input
          required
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
  );
}

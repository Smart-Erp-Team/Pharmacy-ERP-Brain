import { useMemo } from 'react';
import {
  Controller,
  type Control,
  type FieldErrors,
  type UseFormRegister,
} from 'react-hook-form';
import { Input } from '../../../components/ui/Input';
import { Select } from '../../../components/ui/Select';
import { Toggle } from '../../../components/ui/Toggle';
import type { ProductCategory, ProductUom } from '../../../types/api';
import {
  buildEligibleBaseUomOptions,
  buildProductCategoryOptions,
  EDIT_PRODUCT_TEXT_FIELDS,
  EDIT_PRODUCT_TOGGLE_FIELDS,
} from '../hooks/useProductForms';
import type { EditProductFormValues } from '../schemas/productSchema';
import {
  ProductBarcodeField,
  type ProductBarcodeControllerState,
} from './ProductBarcodeField';

export interface EditProductFormFieldsProps {
  currentCategoryId: string;
  currentBaseUomCode: string;
  productUoms: readonly ProductUom[];
  categories: readonly ProductCategory[];
  disabled: boolean;
  register: UseFormRegister<EditProductFormValues>;
  control: Control<EditProductFormValues>;
  errors: FieldErrors<EditProductFormValues>;
  barcodeField: ProductBarcodeControllerState;
}

export function EditProductFormFields(props: EditProductFormFieldsProps) {
  const {
    currentCategoryId,
    currentBaseUomCode,
    productUoms,
    categories,
    disabled,
    register,
    control,
    errors,
    barcodeField,
  } = props;
  const categoryOptions = useMemo(
    () =>
      buildProductCategoryOptions(categories, {
        emptyLabel: 'Select a category',
        currentCategoryId,
      }),
    [categories, currentCategoryId]
  );
  const baseUomOptions = useMemo(
    () => buildEligibleBaseUomOptions(productUoms, currentBaseUomCode),
    [productUoms, currentBaseUomCode]
  );
  const isBaseUomLocked = baseUomOptions.length <= 1;

  return (
    <>
      <div className="grid grid-cols-1 gap-4 sm:grid-cols-2">
        <Input
          label="SKU"
          placeholder="ANA-PCM-500-TAB"
          maxLength={40}
          hint="Must remain unique across products."
          disabled={disabled}
          error={errors.sku?.message}
          {...register('sku')}
        />
        <Select
          label="Base UOM"
          options={baseUomOptions}
          hint={
            isBaseUomLocked
              ? 'Only one active 1:1 unit is eligible. Add another active 1:1 UOM under UOMs & Pricing to change the base unit.'
              : 'The server may lock the base UOM and lot tracking for inventory or sales history, non-cancelled purchase orders or vendor returns, or active supplier catalog links.'
          }
          disabled={disabled || isBaseUomLocked}
          error={errors.base_uom_code?.message}
          {...register('base_uom_code')}
        />
        <Select
          label="Category"
          options={categoryOptions}
          disabled={disabled}
          error={errors.category_id?.message}
          {...register('category_id')}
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
      {EDIT_PRODUCT_TOGGLE_FIELDS.map((item) => {
        const fieldError = errors[item.name]?.message;
        return (
          <div key={item.name} className="flex flex-col gap-1.5">
            <Controller
              name={item.name}
              control={control}
              render={({ field }) => (
                <Toggle
                  label={item.label}
                  description={item.description}
                  checked={field.value}
                  onChange={field.onChange}
                  disabled={disabled}
                />
              )}
            />
            {fieldError ? (
              <p role="alert" className="text-body-sm text-danger font-medium">
                {fieldError}
              </p>
            ) : null}
          </div>
        );
      })}
    </>
  );
}

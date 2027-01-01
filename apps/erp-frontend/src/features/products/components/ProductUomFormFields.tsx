import type { FieldErrors, UseFormRegister } from 'react-hook-form';
import { Alert } from '../../../components/ui/Alert';
import { Badge } from '../../../components/ui/Badge';
import { Input } from '../../../components/ui/Input';
import { Toggle } from '../../../components/ui/Toggle';
import type { ProductUom } from '../../../types/api';
import type { UomBoolField, UomFormValues } from '../hooks/useProductUomForm';
import { formatConversionFactorDisplay } from '../schemas/catalogDecimalUtils';

export interface ProductUomFormFieldsProps {
  uom: ProductUom | null;
  hasBaseUom: boolean;
  isPending: boolean;
  isBase: boolean;
  isSellable: boolean;
  isPurchasable: boolean;
  isActive: boolean;
  errors: FieldErrors<UomFormValues>;
  register: UseFormRegister<UomFormValues>;
  onToggleBool: (field: UomBoolField, next: boolean) => void;
}

export function ProductUomFormFields(p: ProductUomFormFieldsProps) {
  const { uom, hasBaseUom, isPending, isBase, isSellable, errors, register } =
    p;
  const isEdit = uom !== null;
  const isConversionDisabled = isPending || (isEdit ? uom.is_base : isBase);
  const conversionField = (
    <Input
      required={!isConversionDisabled}
      data-autofocus={isEdit && !uom.is_base ? true : undefined}
      label="Conversion factor"
      type="text"
      inputMode="decimal"
      placeholder="10"
      hint="Base unit is fixed at 1. This unit may be locked after inventory, sales, or supplier order use."
      disabled={isConversionDisabled}
      error={errors.conversion_to_base?.message}
      {...register('conversion_to_base')}
    />
  );

  const toggleField = (
    name: UomBoolField,
    label: string,
    checked: boolean,
    disabled: boolean,
    description?: string
  ) => (
    <div key={name} className="flex flex-col gap-1">
      <Toggle
        label={label}
        description={description}
        checked={checked}
        disabled={disabled}
        onChange={(v) => p.onToggleBool(name, v)}
      />
      {errors[name]?.message && (
        <p role="alert" className="text-body-sm text-danger font-medium">
          {errors[name].message}
        </p>
      )}
    </div>
  );

  return (
    <>
      {uom ? (
        <>
          <div className="border-border bg-background flex flex-wrap items-center justify-between gap-2 rounded-md border px-3 py-2">
            <div className="flex items-center gap-2">
              <Badge className="font-mono">{uom.uom_code}</Badge>
              <Badge variant={uom.is_base ? 'info' : 'neutral'}>
                {uom.is_base ? 'Base unit' : 'Additional unit'}
              </Badge>
            </div>
            <span className="text-body-sm text-text-secondary font-mono tabular-nums">
              Factor: {formatConversionFactorDisplay(uom.conversion_to_base)}
            </span>
          </div>
          <Alert variant="info">
            {uom.is_base
              ? 'Base unit conversion factor is fixed at 1 and cannot be deactivated.'
              : 'Unit code and base unit status cannot be changed here.'}
          </Alert>
        </>
      ) : hasBaseUom ? (
        <Alert variant="info">
          Additional unit (non-base). Product already defines a base unit.
        </Alert>
      ) : (
        toggleField('is_base', 'Base unit', isBase, isPending)
      )}
      {isEdit ? (
        conversionField
      ) : (
        <div className="grid grid-cols-1 gap-4 sm:grid-cols-2">
          <Input
            required
            data-autofocus
            label="Unit code"
            placeholder="STRIP"
            maxLength={20}
            disabled={isPending}
            error={errors.uom_code?.message}
            {...register('uom_code')}
          />
          {conversionField}
        </div>
      )}
      <div className="grid grid-cols-1 gap-4 sm:grid-cols-2">
        <Input
          required
          data-autofocus={isEdit && uom.is_base ? true : undefined}
          label="Display name"
          placeholder="Strip of 10"
          maxLength={50}
          disabled={isPending}
          error={errors.display_name?.message}
          {...register('display_name')}
        />
        <Input
          required={isSellable}
          label="Sale unit price (EGP)"
          type="text"
          inputMode="decimal"
          placeholder={isSellable ? '12.50' : 'Not sellable'}
          disabled={isPending || !isSellable}
          error={errors.sale_unit_price?.message}
          {...register('sale_unit_price')}
        />
      </div>
      {toggleField('is_sellable', 'Sellable', isSellable, isPending)}
      {toggleField('is_purchasable', 'Purchasable', p.isPurchasable, isPending)}
      {uom &&
        toggleField(
          'is_active',
          'Active unit',
          p.isActive,
          isPending || uom.is_base,
          uom.is_base
            ? 'Base unit cannot be deactivated.'
            : 'Deactivate instead of deleting historical units.'
        )}
    </>
  );
}

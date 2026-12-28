import { useState } from 'react';
import { ChevronDown } from 'lucide-react';
import {
  Controller,
  useWatch,
  type Control,
  type FieldErrors,
  type UseFormRegister,
} from 'react-hook-form';
import { Input } from '../../../components/ui/Input';
import { Toggle } from '../../../components/ui/Toggle';
import type { CreateProductFormValues } from '../schemas/productSchema';

export interface ProductMoreDetailsDrawerProps {
  disabled: boolean;
  register: UseFormRegister<CreateProductFormValues>;
  control: Control<CreateProductFormValues>;
  errors: FieldErrors<CreateProductFormValues>;
  onMainSellableChange: (next: boolean) => void;
}

export function ProductMoreDetailsDrawer({
  disabled,
  register,
  control,
  errors,
  onMainSellableChange,
}: ProductMoreDetailsDrawerProps) {
  const [userExpanded, setUserExpanded] = useState(false);
  const mainSellable = useWatch({ control, name: 'main_uom.is_sellable' });
  const hasErrors = Boolean(
    errors.generic_name ||
    errors.brand_name ||
    errors.tax_percent ||
    errors.expiry_alert_days ||
    errors.main_uom?.is_sellable ||
    errors.main_uom?.is_purchasable
  );
  const isOpen = userExpanded || hasErrors;

  return (
    <div className="border-border bg-background/40 rounded-md border">
      <button
        type="button"
        aria-expanded={isOpen}
        onClick={() => setUserExpanded((prev) => !prev)}
        className="text-text hover:bg-background/70 focus-visible:ring-primary/40 flex w-full cursor-pointer items-center justify-between gap-2 rounded-md px-4 py-3 text-left font-semibold focus-visible:ring-2 focus-visible:outline-none"
      >
        <span className="text-card-title">More Details</span>
        <span className="text-body-sm text-text-muted flex items-center gap-1.5 font-normal">
          Generic name, brand, tax, expiry alert
          <ChevronDown
            className={`h-4 w-4 transition-transform ${isOpen ? 'rotate-180' : ''}`}
            aria-hidden="true"
          />
        </span>
      </button>

      {isOpen ? (
        <div className="border-border flex flex-col gap-4 border-t px-4 py-3">
          <div className="grid grid-cols-1 gap-4 sm:grid-cols-2">
            <Input
              label="Generic name (optional)"
              placeholder="Paracetamol 500mg"
              maxLength={180}
              disabled={disabled}
              error={errors.generic_name?.message}
              {...register('generic_name')}
            />
            <Input
              label="Brand name (optional)"
              placeholder="Panadol"
              maxLength={180}
              disabled={disabled}
              error={errors.brand_name?.message}
              {...register('brand_name')}
            />
            <Input
              type="text"
              inputMode="decimal"
              label="Tax rate (%)"
              placeholder="0"
              hint="Percentage 0–100 (e.g. 14 for 14% VAT)"
              disabled={disabled}
              error={errors.tax_percent?.message}
              {...register('tax_percent')}
            />
            <Input
              type="text"
              inputMode="numeric"
              label="Expiry alert days"
              placeholder="30"
              hint="Warn this many days before expiry (0–3650)"
              disabled={disabled}
              error={errors.expiry_alert_days?.message}
              {...register('expiry_alert_days')}
            />
          </div>

          <div className="border-border flex flex-col gap-3 border-t pt-3">
            <p className="text-body-sm text-text-muted font-medium">
              Main unit options
            </p>
            <div className="flex flex-col gap-1">
              <Toggle
                label="Sellable"
                description="Allow selling this main unit at POS."
                checked={mainSellable}
                disabled={disabled}
                onChange={onMainSellableChange}
              />
              {errors.main_uom?.is_sellable?.message ? (
                <p
                  role="alert"
                  className="text-body-sm text-danger font-medium"
                >
                  {errors.main_uom.is_sellable.message}
                </p>
              ) : null}
            </div>
            <div className="flex flex-col gap-1">
              <Controller
                name="main_uom.is_purchasable"
                control={control}
                render={({ field }) => (
                  <Toggle
                    label="Purchasable"
                    description="Allow ordering this main unit from suppliers."
                    checked={field.value}
                    disabled={disabled}
                    onChange={field.onChange}
                  />
                )}
              />
              {errors.main_uom?.is_purchasable?.message ? (
                <p
                  role="alert"
                  className="text-body-sm text-danger font-medium"
                >
                  {errors.main_uom.is_purchasable.message}
                </p>
              ) : null}
            </div>
          </div>
        </div>
      ) : null}
    </div>
  );
}

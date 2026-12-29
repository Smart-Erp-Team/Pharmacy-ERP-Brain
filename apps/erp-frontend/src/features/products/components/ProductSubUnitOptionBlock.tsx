import type { UseFormRegisterReturn } from 'react-hook-form';
import { Input } from '../../../components/ui/Input';
import { Toggle } from '../../../components/ui/Toggle';

export interface ProductSubUnitOptionBlockProps {
  checkboxLabel: string;
  checked: boolean;
  disabled: boolean;
  onToggleChecked: (next: boolean) => void;
  countLabel: string;
  countPlaceholder: string;
  countError?: string;
  countRegistration: UseFormRegisterReturn;
  priceLabel: string;
  priceError?: string;
  priceRegistration: UseFormRegisterReturn;
  sellableLabel: string;
  sellableError?: string;
  isSellable: boolean;
  onToggleSellable: (next: boolean) => void;
}

export function ProductSubUnitOptionBlock({
  checkboxLabel,
  checked,
  disabled,
  onToggleChecked,
  countLabel,
  countPlaceholder,
  countError,
  countRegistration,
  priceLabel,
  priceError,
  priceRegistration,
  sellableLabel,
  sellableError,
  isSellable,
  onToggleSellable,
}: ProductSubUnitOptionBlockProps) {
  return (
    <div className="flex flex-col gap-3">
      <label className="text-body text-text flex cursor-pointer items-center gap-2 font-medium">
        <input
          type="checkbox"
          className="accent-primary focus-visible:ring-primary/40 h-4 w-4 rounded-sm focus-visible:ring-2 focus-visible:ring-offset-2 focus-visible:outline-none"
          checked={checked}
          disabled={disabled}
          onChange={(e) => onToggleChecked(e.target.checked)}
        />
        {checkboxLabel}
      </label>
      {checked ? (
        <div className="grid grid-cols-1 gap-3 pl-6 sm:grid-cols-2">
          <Input
            required
            type="text"
            inputMode="numeric"
            label={countLabel}
            placeholder={countPlaceholder}
            disabled={disabled}
            error={countError}
            {...countRegistration}
          />
          <Input
            required={isSellable}
            type="text"
            inputMode="decimal"
            label={priceLabel}
            placeholder={isSellable ? '0.00' : 'Not sold at POS'}
            disabled={disabled || !isSellable}
            error={priceError}
            {...priceRegistration}
          />
          <div className="flex flex-col gap-1 sm:col-span-2">
            <Toggle
              size="sm"
              label={sellableLabel}
              checked={isSellable}
              disabled={disabled}
              onChange={onToggleSellable}
            />
            {sellableError ? (
              <p role="alert" className="text-body-sm text-danger font-medium">
                {sellableError}
              </p>
            ) : null}
          </div>
        </div>
      ) : null}
    </div>
  );
}

import type { ComponentPropsWithRef } from 'react';
import { Badge } from '../../../components/ui/Badge';
import { Input } from '../../../components/ui/Input';
import { Select } from '../../../components/ui/Select';
import { Toggle } from '../../../components/ui/Toggle';
import { getLocationTypeLabel } from '../../../lib/formatters/enumLabels';
import type { LocationType } from '../../../types/api';
import {
  isSellableAllowedForLocationType,
  LOCATION_TYPES,
} from '../schemas/inventoryLocationSchema';

const LOCATION_TYPE_OPTIONS = LOCATION_TYPES.map((t) => ({
  value: t,
  label: getLocationTypeLabel(t),
}));

export interface LocationFormFieldErrors {
  location_code?: string;
  name?: string;
  location_type?: string;
  is_sellable?: string;
  is_active?: string;
}

export interface LocationFormFieldsProps {
  isEdit: boolean;
  locationCode?: string;
  locationType: LocationType;
  codeInputProps?: ComponentPropsWithRef<'input'>;
  nameInputProps: ComponentPropsWithRef<'input'>;
  locationTypeSelectProps?: ComponentPropsWithRef<'select'>;
  isSellable: boolean;
  onIsSellableChange: (checked: boolean) => void;
  isActive?: boolean;
  onIsActiveChange?: (checked: boolean) => void;
  errors: LocationFormFieldErrors;
  disabled: boolean;
}

export function LocationFormFields(p: LocationFormFieldsProps) {
  const { isEdit, locationCode, locationType, isSellable, errors, disabled } =
    p;
  const isActive = p.isActive ?? true;
  const canBeSellable = isSellableAllowedForLocationType(locationType);
  const sellableDescription = canBeSellable
    ? 'Allow stock in this location to count toward sellable availability.'
    : 'Locked to non-sellable for quarantine, damaged, and scrap locations.';

  return (
    <div className="flex flex-col gap-4">
      {isEdit ? (
        <div className="border-border bg-background/50 grid grid-cols-1 gap-3 rounded-md border px-3.5 py-3 sm:grid-cols-2">
          <div className="flex items-center justify-between gap-2">
            <div>
              <p className="text-micro text-text-muted font-semibold tracking-wider uppercase">
                Location code
              </p>
              <p className="text-body text-text mt-0.5 font-mono font-semibold">
                {locationCode ?? 'Unavailable'}
              </p>
            </div>
            <Badge variant="neutral">Read-only</Badge>
          </div>
          <div className="flex items-center justify-between gap-2">
            <div>
              <p className="text-micro text-text-muted font-semibold tracking-wider uppercase">
                Location type
              </p>
              <p className="text-body text-text mt-0.5 font-semibold">
                {getLocationTypeLabel(locationType)}
              </p>
            </div>
            <Badge variant="neutral">Read-only</Badge>
          </div>
        </div>
      ) : (
        <Input
          required
          data-autofocus
          label="Location code"
          placeholder="e.g. SHELF-01"
          maxLength={30}
          disabled={disabled}
          error={errors.location_code}
          {...p.codeInputProps}
        />
      )}
      <Input
        required
        data-autofocus={isEdit || undefined}
        label="Location name"
        placeholder="e.g. Main Pharmacy Shelf"
        maxLength={100}
        disabled={disabled}
        error={errors.name}
        {...p.nameInputProps}
      />
      {!isEdit ? (
        <Select
          required
          label="Location type"
          options={LOCATION_TYPE_OPTIONS}
          disabled={disabled}
          error={errors.location_type}
          hint="Only Sellable Shelf locations can be marked as sellable. Quarantine, damaged, and scrap locations are locked non-sellable."
          {...p.locationTypeSelectProps}
        />
      ) : null}
      <div className="flex flex-col gap-1.5">
        <Toggle
          label="Sellable location"
          description={sellableDescription}
          checked={canBeSellable ? isSellable : false}
          onChange={p.onIsSellableChange}
          disabled={disabled || !canBeSellable}
        />
        {errors.is_sellable ? (
          <p role="alert" className="text-body-sm text-danger font-medium">
            {errors.is_sellable}
          </p>
        ) : null}
      </div>
      {isEdit && p.onIsActiveChange ? (
        <div className="flex flex-col gap-1.5">
          <Toggle
            label="Active location"
            description="Inactive locations cannot be used for new sellable stock availability."
            checked={isActive}
            onChange={p.onIsActiveChange}
            disabled={disabled}
          />
          {errors.is_active ? (
            <p role="alert" className="text-body-sm text-danger font-medium">
              {errors.is_active}
            </p>
          ) : null}
        </div>
      ) : null}
    </div>
  );
}

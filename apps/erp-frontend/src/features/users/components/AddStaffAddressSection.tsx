import { ChevronDown, ChevronRight } from 'lucide-react';
import { useState } from 'react';
import type { UseFormReturn } from 'react-hook-form';
import { AddressFields } from '../../../components/ui/AddressFields';
import type { Branch } from '../../../features/branches';
import { addressDtoToFormValues } from '../../../lib/schemas/addressSchema';
import type { StaffProfileStepValues } from '../schemas/staffWizardSchema';

export interface AddStaffAddressSectionProps {
  readonly form: UseFormReturn<StaffProfileStepValues>;
  readonly selectedBranch: Branch | undefined;
  readonly useBranchAddress: boolean;
  readonly onUseBranchAddressChange: (checked: boolean) => void;
  readonly disabled: boolean;
}

export function AddStaffAddressSection({
  form,
  selectedBranch,
  useBranchAddress,
  onUseBranchAddressChange,
  disabled,
}: AddStaffAddressSectionProps) {
  const [addressOpen, setAddressOpen] = useState(false);
  const { errors } = form.formState;
  const expanded = addressOpen || Boolean(errors.address);
  const isCheckboxDisabled = disabled || !selectedBranch;

  const handleToggleBranchAddress = (checked: boolean) => {
    onUseBranchAddressChange(checked);
    if (checked && selectedBranch) {
      form.setValue('address', addressDtoToFormValues(selectedBranch.address), {
        shouldDirty: true,
        shouldValidate: true,
      });
    }
  };

  return (
    <div className="border-border rounded-md border p-3">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <button
          type="button"
          aria-expanded={expanded}
          onClick={() => setAddressOpen((prev) => !prev)}
          className="text-body-sm text-text hover:text-primary focus-visible:ring-primary/40 inline-flex cursor-pointer items-center gap-1.5 rounded-sm font-semibold focus-visible:ring-2 focus-visible:outline-none"
        >
          {expanded ? (
            <ChevronDown className="h-4 w-4" aria-hidden="true" />
          ) : (
            <ChevronRight className="h-4 w-4" aria-hidden="true" />
          )}
          Address details
        </button>
        <label
          className={`text-body-sm text-text-secondary inline-flex items-center gap-2 select-none ${
            isCheckboxDisabled
              ? 'cursor-not-allowed opacity-60'
              : 'cursor-pointer'
          }`}
        >
          <input
            type="checkbox"
            checked={useBranchAddress}
            disabled={isCheckboxDisabled}
            className="border-border-strong accent-primary focus-visible:ring-primary/40 h-4 w-4 cursor-pointer rounded-xs focus-visible:ring-2 focus-visible:ring-offset-1 focus-visible:outline-none disabled:cursor-not-allowed"
            onChange={(event) =>
              handleToggleBranchAddress(event.target.checked)
            }
          />
          Use branch address
        </label>
      </div>
      {expanded ? (
        <div className="mt-3">
          <AddressFields
            registrations={{
              line1: form.register('address.line1'),
              line2: form.register('address.line2'),
              city: form.register('address.city'),
              region: form.register('address.region'),
              postal_code: form.register('address.postal_code'),
              country_code: form.register('address.country_code'),
            }}
            errors={errors.address}
            disabled={disabled}
          />
        </div>
      ) : null}
    </div>
  );
}

import { useState } from 'react';
import { Controller, type UseFormReturn, useWatch } from 'react-hook-form';
import { Input } from '../../../components/ui/Input';
import { Select } from '../../../components/ui/Select';
import { Toggle } from '../../../components/ui/Toggle';
import type { Branch } from '../../../features/branches';
import { isUserRole } from '../../../lib/api/normalizers';
import { getTodayLocalIsoDate } from '../../../lib/dateUtils';
import { formatBranchLabel } from '../../../lib/formatCurrencyAmount';
import { addressDtoToFormValues } from '../../../lib/schemas/addressSchema';
import {
  getDefaultJobTitleForRole,
  type StaffProfileStepValues,
} from '../schemas/staffWizardSchema';
import { USER_ROLES } from '../schemas/userSchema';
import { AddStaffAddressSection } from './AddStaffAddressSection';

export interface AddStaffProfileStepProps {
  readonly form: UseFormReturn<StaffProfileStepValues>;
  readonly branches: readonly Branch[];
  readonly isOrgAdmin: boolean;
  readonly allowedBranchIds: readonly string[];
  readonly disabled: boolean;
  readonly jobTitleEdited: boolean;
  readonly onJobTitleEdited: () => void;
}

export function AddStaffProfileStep({
  form,
  branches,
  isOrgAdmin,
  allowedBranchIds,
  disabled,
  jobTitleEdited,
  onJobTitleEdited,
}: AddStaffProfileStepProps) {
  const [useBranchAddress, setUseBranchAddress] = useState(false);
  const selectedBranchId = useWatch({
    control: form.control,
    name: 'branch_id',
  });
  const allowedSet = isOrgAdmin ? null : new Set(allowedBranchIds);
  const activeBranches = branches.filter(
    (b) => b.is_active && (allowedSet === null || allowedSet.has(b.branch_id))
  );
  const selectedBranch = activeBranches.find(
    (b) => b.branch_id === selectedBranchId
  );
  const roleOptions = (
    isOrgAdmin ? USER_ROLES : USER_ROLES.filter((r) => r !== 'Admin')
  ).map((role) => ({ value: role, label: role }));
  const branchOptions = [
    ...(activeBranches.length > 1
      ? [{ value: '', label: 'Select branch' }]
      : []),
    ...activeBranches.map((b) => ({
      value: b.branch_id,
      label: formatBranchLabel(b),
    })),
  ];
  const { errors } = form.formState;

  return (
    <div className="flex flex-col gap-4">
      <div className="grid grid-cols-1 gap-4 sm:grid-cols-2">
        <Input
          label="Full name"
          placeholder="e.g. Sara Hassan"
          maxLength={150}
          required
          data-autofocus=""
          disabled={disabled}
          error={errors.full_name?.message}
          {...form.register('full_name')}
        />
        <Controller
          control={form.control}
          name="role"
          render={({ field }) => (
            <Select
              label="Role"
              options={roleOptions}
              value={field.value}
              required
              disabled={disabled}
              error={errors.role?.message}
              onChange={(event) => {
                if (!isUserRole(event.target.value)) return;
                field.onChange(event.target.value);
                if (!jobTitleEdited) {
                  form.setValue(
                    'job_title',
                    getDefaultJobTitleForRole(event.target.value),
                    {
                      shouldDirty: true,
                    }
                  );
                }
              }}
            />
          )}
        />
        <Input
          label="Job title"
          placeholder="e.g. Pharmacist"
          maxLength={80}
          required
          disabled={disabled}
          error={errors.job_title?.message}
          {...form.register('job_title', {
            onChange: () => onJobTitleEdited(),
          })}
        />
        <Select
          label="Primary branch"
          options={branchOptions}
          required
          disabled={disabled || activeBranches.length === 0}
          error={errors.branch_id?.message}
          {...form.register('branch_id', {
            onChange: (event: React.ChangeEvent<HTMLSelectElement>) => {
              const next = activeBranches.find(
                (b) => b.branch_id === event.target.value
              );
              if (useBranchAddress && next) {
                form.setValue('address', addressDtoToFormValues(next.address), {
                  shouldDirty: true,
                  shouldValidate: true,
                });
              }
            },
          })}
        />
        <Input
          label="Employee number"
          placeholder="e.g. EMP-1001"
          maxLength={30}
          required
          disabled={disabled}
          error={errors.employee_no?.message}
          {...form.register('employee_no')}
        />
        <Input
          type="date"
          label="Hire date"
          required
          max={getTodayLocalIsoDate()}
          disabled={disabled}
          error={errors.hired_on?.message}
          {...form.register('hired_on')}
        />
        <Input
          type="tel"
          label="Phone (optional)"
          maxLength={30}
          disabled={disabled}
          error={errors.phone?.message}
          {...form.register('phone')}
        />
        <Input
          type="email"
          label="Email (optional)"
          maxLength={254}
          disabled={disabled}
          error={errors.email?.message}
          {...form.register('email')}
        />
      </div>
      <AddStaffAddressSection
        form={form}
        selectedBranch={selectedBranch}
        useBranchAddress={useBranchAddress}
        onUseBranchAddressChange={setUseBranchAddress}
        disabled={disabled}
      />
      <Controller
        control={form.control}
        name="setup_login"
        render={({ field }) => (
          <Toggle
            label="Set up login access now"
            description="Create a username and password for this staff member in the next step."
            checked={field.value}
            disabled={disabled}
            onChange={field.onChange}
          />
        )}
      />
    </div>
  );
}

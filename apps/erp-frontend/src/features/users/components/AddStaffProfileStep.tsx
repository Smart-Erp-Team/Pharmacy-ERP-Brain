import { Controller, type UseFormReturn } from 'react-hook-form';
import { Input } from '../../../components/ui/Input';
import { Select } from '../../../components/ui/Select';
import { Toggle } from '../../../components/ui/Toggle';
import type { Branch } from '../../../features/branches';
import { getTodayLocalIsoDate } from '../../../lib/dateUtils';
import { useAddStaffProfileStep } from '../hooks/useAddStaffProfileStep';
import type { StaffProfileStepValues } from '../schemas/staffWizardSchema';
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
  const state = useAddStaffProfileStep({
    form,
    branches,
    isOrgAdmin,
    allowedBranchIds,
    jobTitleEdited,
  });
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
              options={state.roleOptions}
              value={field.value}
              required
              disabled={disabled}
              error={errors.role?.message}
              onChange={(event) =>
                state.handleRoleChange(event.target.value, field.onChange)
              }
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
          options={state.branchOptions}
          required
          disabled={disabled || state.activeBranches.length === 0}
          error={errors.branch_id?.message}
          {...form.register('branch_id', {
            onChange: (event: React.ChangeEvent<HTMLSelectElement>) =>
              state.handleBranchChange(event.target.value),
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
        selectedBranch={state.selectedBranch}
        useBranchAddress={state.useBranchAddress}
        onUseBranchAddressChange={state.setUseBranchAddress}
        disabled={disabled}
      />
      <div className="border-border border-t pt-4">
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
    </div>
  );
}

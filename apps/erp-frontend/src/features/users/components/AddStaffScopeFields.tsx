import { type UseFormReturn } from 'react-hook-form';
import { Select } from '../../../components/ui/Select';
import type { Branch } from '../../../features/branches';
import { isBranchScope } from '../../../lib/api/normalizers';
import type { BranchScope } from '../../../types/api';
import type { StaffLoginStepValues } from '../schemas/staffWizardSchema';
import { ensureRequiredBranchId } from '../schemas/userSchema';
import { BranchAccessSelector } from './BranchAccessSelector';

const SCOPE_OPTIONS = [
  { value: 'ALL', label: 'All branches' },
  { value: 'ASSIGNED', label: 'Selected branches only' },
] as const;

export interface AddStaffScopeFieldsProps {
  readonly form: UseFormReturn<StaffLoginStepValues>;
  readonly homeBranchId: string;
  readonly branchScope: BranchScope;
  readonly branchIds: readonly string[];
  readonly branches: readonly Branch[];
  readonly isOrgAdmin: boolean;
  readonly allowedBranchIds: readonly string[];
  readonly disabled: boolean;
}

export function AddStaffScopeFields({
  form,
  homeBranchId,
  branchScope,
  branchIds,
  branches,
  isOrgAdmin,
  allowedBranchIds,
  disabled,
}: AddStaffScopeFieldsProps) {
  const handleToggleBranch = (branchId: string) => {
    if (branchId === homeBranchId) return;
    const next = branchIds.includes(branchId)
      ? branchIds.filter((id) => id !== branchId)
      : [...branchIds, branchId];
    form.setValue('branch_ids', ensureRequiredBranchId(next, homeBranchId), {
      shouldDirty: true,
      shouldValidate: true,
    });
  };

  return (
    <div className="border-border flex flex-col gap-3 border-t pt-4">
      <Select
        label="Branch access"
        options={SCOPE_OPTIONS}
        value={branchScope}
        disabled={disabled}
        error={form.formState.errors.branch_scope?.message}
        onChange={(event) => {
          if (!isBranchScope(event.target.value)) return;
          form.setValue('branch_scope', event.target.value, {
            shouldDirty: true,
            shouldValidate: true,
          });
          form.setValue(
            'branch_ids',
            event.target.value === 'ASSIGNED' ? [homeBranchId] : [],
            { shouldDirty: true }
          );
        }}
      />
      {branchScope === 'ASSIGNED' ? (
        <BranchAccessSelector
          branches={branches}
          selectedBranchIds={branchIds}
          allowedBranchIds={isOrgAdmin ? undefined : allowedBranchIds}
          lockedBranchIds={[homeBranchId]}
          isLoading={false}
          isError={false}
          disabled={disabled}
          error={form.formState.errors.branch_ids?.message}
          onToggleBranch={handleToggleBranch}
        />
      ) : null}
    </div>
  );
}

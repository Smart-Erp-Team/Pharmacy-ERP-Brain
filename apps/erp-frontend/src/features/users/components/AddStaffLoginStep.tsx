import { type UseFormReturn, useWatch } from 'react-hook-form';
import { Alert } from '../../../components/ui/Alert';
import { Button } from '../../../components/ui/Button';
import { Input } from '../../../components/ui/Input';
import { Select } from '../../../components/ui/Select';
import type { Branch } from '../../../features/branches';
import { isBranchScope } from '../../../lib/api/normalizers';
import { formatBranchLabel } from '../../../lib/formatCurrencyAmount';
import type { StaffLoginStepValues } from '../schemas/staffWizardSchema';
import {
  ensureRequiredBranchId,
  MAX_USERNAME_LENGTH,
} from '../schemas/userSchema';
import { AddStaffPasswordField } from './AddStaffPasswordField';
import { BranchAccessSelector } from './BranchAccessSelector';

export interface StaffLoginTarget {
  readonly employee_id: string;
  readonly branch_id: string;
  readonly full_name: string;
  readonly employee_no: string;
}

export interface AddStaffLoginStepProps {
  readonly form: UseFormReturn<StaffLoginStepValues>;
  readonly target: StaffLoginTarget;
  readonly branches: readonly Branch[];
  readonly isOrgAdmin: boolean;
  readonly allowedBranchIds: readonly string[];
  readonly disabled: boolean;
  readonly employeeJustCreated?: boolean;
  readonly alreadyLinkedError: boolean;
  readonly onGoToLoginAccounts?: () => void;
}

const SCOPE_OPTIONS = [
  { value: 'ALL', label: 'All branches' },
  { value: 'ASSIGNED', label: 'Selected branches only' },
] as const;

export function AddStaffLoginStep({
  form,
  target,
  branches,
  isOrgAdmin,
  allowedBranchIds,
  disabled,
  employeeJustCreated = false,
  alreadyLinkedError,
  onGoToLoginAccounts,
}: AddStaffLoginStepProps) {
  const [role, branchScope, branchIds] = useWatch({
    control: form.control,
    name: ['role', 'branch_scope', 'branch_ids'],
  });
  const showScopePicker = isOrgAdmin && role === 'Admin';
  const homeBranch = branches.find((b) => b.branch_id === target.branch_id);

  const handleToggleBranch = (branchId: string) => {
    if (branchId === target.branch_id) return;
    const next = branchIds.includes(branchId)
      ? branchIds.filter((id) => id !== branchId)
      : [...branchIds, branchId];
    form.setValue(
      'branch_ids',
      ensureRequiredBranchId(next, target.branch_id),
      {
        shouldDirty: true,
        shouldValidate: true,
      }
    );
  };

  return (
    <div className="flex flex-col gap-4">
      {employeeJustCreated ? (
        <Alert variant="info" title="Employee profile saved">
          {target.full_name} has been added to the staff directory. Create their
          login now, or choose Finish later to set it up anytime.
        </Alert>
      ) : null}
      <div className="border-border bg-background rounded-md border p-3">
        <p className="text-body-sm text-text font-semibold">
          {target.full_name}{' '}
          <span className="text-text-muted font-mono font-normal">
            ({target.employee_no})
          </span>
        </p>
        <p className="text-caption text-text-secondary mt-0.5">
          Home branch:{' '}
          {homeBranch ? formatBranchLabel(homeBranch) : 'Assigned branch'} ·
          Role: {role}
        </p>
      </div>
      {alreadyLinkedError ? (
        <Alert variant="warning" title="Already has a login account">
          <div className="flex flex-wrap items-center justify-between gap-2">
            <span>This employee already has a login account.</span>
            {onGoToLoginAccounts ? (
              <Button
                type="button"
                variant="secondary"
                size="sm"
                onClick={onGoToLoginAccounts}
              >
                Go to Login Accounts
              </Button>
            ) : null}
          </div>
        </Alert>
      ) : null}
      <Input
        label="Username"
        placeholder="e.g. sara.hassan"
        maxLength={MAX_USERNAME_LENGTH}
        autoComplete="off"
        required
        data-autofocus=""
        disabled={disabled}
        error={form.formState.errors.username?.message}
        {...form.register('username')}
      />
      <AddStaffPasswordField form={form} disabled={disabled} />
      {showScopePicker ? (
        <>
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
                event.target.value === 'ASSIGNED' ? [target.branch_id] : [],
                {
                  shouldDirty: true,
                }
              );
            }}
          />
          {branchScope === 'ASSIGNED' ? (
            <BranchAccessSelector
              branches={branches}
              selectedBranchIds={branchIds}
              allowedBranchIds={isOrgAdmin ? undefined : allowedBranchIds}
              lockedBranchIds={[target.branch_id]}
              isLoading={false}
              isError={false}
              disabled={disabled}
              error={form.formState.errors.branch_ids?.message}
              onToggleBranch={handleToggleBranch}
            />
          ) : null}
        </>
      ) : null}
    </div>
  );
}

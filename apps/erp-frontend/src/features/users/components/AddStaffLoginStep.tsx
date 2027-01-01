import { type UseFormReturn, useWatch } from 'react-hook-form';
import { Alert } from '../../../components/ui/Alert';
import { Badge } from '../../../components/ui/Badge';
import { Button } from '../../../components/ui/Button';
import { Input } from '../../../components/ui/Input';
import type { Branch } from '../../../features/branches';
import { formatBranchLabel } from '../../../lib/formatCurrencyAmount';
import type { StaffLoginStepValues } from '../schemas/staffWizardSchema';
import { MAX_USERNAME_LENGTH } from '../schemas/userSchema';
import { AddStaffPasswordField } from './AddStaffPasswordField';
import { AddStaffScopeFields } from './AddStaffScopeFields';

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

  return (
    <div className="flex flex-col gap-4">
      {employeeJustCreated ? (
        <Alert variant="info" title="Employee profile saved">
          {target.full_name} has been added to the staff directory. Create their
          login now, or choose Finish later to set it up anytime.
        </Alert>
      ) : null}
      <div className="border-border bg-background/60 flex flex-wrap items-center justify-between gap-2 rounded-md border px-3.5 py-2.5">
        <div>
          <p className="text-body-sm text-text font-semibold">
            {target.full_name}{' '}
            <span className="text-text-muted font-mono font-normal tabular-nums">
              ({target.employee_no})
            </span>
          </p>
          <p className="text-caption text-text-secondary mt-0.5">
            Home branch:{' '}
            {homeBranch ? formatBranchLabel(homeBranch) : 'Assigned branch'}
          </p>
        </div>
        <Badge variant={role === 'Admin' ? 'info' : 'neutral'}>{role}</Badge>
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
        <AddStaffScopeFields
          form={form}
          homeBranchId={target.branch_id}
          branchScope={branchScope}
          branchIds={branchIds}
          branches={branches}
          isOrgAdmin={isOrgAdmin}
          allowedBranchIds={allowedBranchIds}
          disabled={disabled}
        />
      ) : null}
    </div>
  );
}

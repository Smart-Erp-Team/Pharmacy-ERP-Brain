import { Alert } from '../../../components/ui/Alert';
import type { Branch } from '../../../features/branches';
import type { Employee } from '../../../features/employees';
import { useCreateUserForm } from '../hooks/useCreateUserForm';
import type { DirectoryQueryStatus } from '../hooks/useUsersPageState';
import { CreateUserIdentityFields } from './CreateUserIdentityFields';
import { UserFormFields } from './UserFormFields';
import { UserFormModalShell } from './UserFormModalShell';

export interface CreateUserFormModalProps {
  eligibleEmployees: readonly Employee[];
  employeesDirectory: DirectoryQueryStatus;
  branches: readonly Branch[];
  branchesDirectory: DirectoryQueryStatus;
  isOrgAdmin: boolean;
  allowedBranchIds: readonly string[];
  onAddNewStaff?: () => void;
  onClose: () => void;
}

export function CreateUserFormModal({
  eligibleEmployees,
  employeesDirectory,
  branches,
  branchesDirectory,
  isOrgAdmin,
  allowedBranchIds,
  onAddNewStaff,
  onClose,
}: CreateUserFormModalProps) {
  const state = useCreateUserForm({
    eligibleEmployees,
    employeesDirectory,
    branches,
    isOrgAdmin,
    onClose,
  });
  const { errors } = state.form.formState;

  return (
    <UserFormModalShell
      formId={state.formId}
      eyebrow="New user account"
      title="Create user account"
      submitLabel="Create user"
      errorTitle="Could not create user account"
      submitError={state.submitError}
      isPending={state.isPending}
      isSubmitDisabled={state.isPending || state.isBlocked}
      employeesDirectory={employeesDirectory}
      branchesDirectory={branchesDirectory}
      onClose={() => !state.isPending && onClose()}
      onSubmit={state.onSubmit}
    >
      {!isOrgAdmin ? (
        <p className="text-body-sm text-text-secondary border-border bg-background/60 rounded-md border px-3.5 py-2">
          Employees in your assigned branches
        </p>
      ) : null}
      {state.hasInactiveHomeBranch ? (
        <Alert variant="warning" title="Inactive home branch">
          This employee&apos;s home branch is inactive. Reactivate the branch or
          transfer the employee first.
        </Alert>
      ) : null}
      <CreateUserIdentityFields
        eligibleEmployees={eligibleEmployees}
        employeesDirectory={employeesDirectory}
        hasNoEligibleEmployees={state.hasNoEligibleEmployees}
        disabled={state.isPending}
        register={state.form.register}
        errors={errors}
        onAddNewStaff={
          onAddNewStaff
            ? () => {
                onClose();
                onAddNewStaff();
              }
            : undefined
        }
      />
      <div className="border-border flex flex-col gap-4 border-t pt-4">
        <UserFormFields
          role={state.role}
          branchScope={state.branchScope}
          branchIds={state.branchIds}
          branches={branches}
          branchesDirectory={branchesDirectory}
          disabled={state.isPending}
          isOrgAdmin={isOrgAdmin}
          allowedBranchIds={allowedBranchIds}
          lockedBranchIds={state.lockedBranchIds}
          roleError={errors.role?.message}
          branchScopeError={errors.branch_scope?.message}
          branchIdsError={errors.branch_ids?.message}
          onAccessChange={state.handleAccessChange}
        />
      </div>
    </UserFormModalShell>
  );
}

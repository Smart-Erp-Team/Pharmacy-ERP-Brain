import type { Branch } from '../../../features/branches';
import type { User } from '../../../types/api';
import { useEditUserForm } from '../hooks/useEditUserForm';
import type {
  DirectoryQueryStatus,
  EmployeeDisplay,
} from '../hooks/useUsersPageState';
import { EditUserFormFields } from './EditUserFormFields';
import { UserFormModalShell } from './UserFormModalShell';

export interface EditUserFormModalProps {
  user: User;
  employeeDisplay: EmployeeDisplay;
  branches: readonly Branch[];
  branchesDirectory: DirectoryQueryStatus;
  isOrgAdmin: boolean;
  allowedBranchIds: readonly string[];
  onClose: () => void;
}

export function EditUserFormModal({
  user,
  employeeDisplay,
  branches,
  branchesDirectory,
  isOrgAdmin,
  allowedBranchIds,
  onClose,
}: EditUserFormModalProps) {
  const state = useEditUserForm({
    user,
    employeeDisplay,
    branches,
    isOrgAdmin,
    allowedBranchIds,
    onClose,
  });

  return (
    <UserFormModalShell
      formId={state.formId}
      eyebrow="User account"
      title={`Edit ${user.username}`}
      submitLabel="Save changes"
      errorTitle="Could not update user account"
      submitError={state.submitError}
      isPending={state.isPending}
      isSubmitDisabled={state.disabled}
      branchesDirectory={branchesDirectory}
      onClose={() => {
        if (!state.isPending) onClose();
      }}
      onSubmit={state.onSubmit}
    >
      <EditUserFormFields
        employeeDisplay={employeeDisplay}
        lockedBranchIds={
          state.assigned && state.home ? [state.home] : undefined
        }
        missingHome={state.missingHome}
        hasInactiveExtraBranch={state.hasInactiveExtraBranch}
        username={user.username}
        values={state.currentValues}
        isSelf={state.isSelf}
        isProtectedOrgAdmin={state.isProtectedOrgAdmin && user.is_active}
        isEmployeeInactive={employeeDisplay.isInactive === true}
        isOrgAdmin={isOrgAdmin}
        allowedBranchIds={allowedBranchIds}
        branches={branches}
        branchesDirectory={branchesDirectory}
        disabled={state.isPending}
        errors={state.form.formState.errors}
        onAccessChange={state.handleAccessChange}
        onStatusChange={state.handleStatusChange}
      />
    </UserFormModalShell>
  );
}

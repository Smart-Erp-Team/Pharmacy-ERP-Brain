import type { FieldErrors } from 'react-hook-form';
import { Alert } from '../../../components/ui/Alert';
import type { Branch } from '../../../features/branches';
import type {
  DirectoryQueryStatus,
  EmployeeDisplay,
} from '../hooks/useUsersPageState';
import type { EditUserFormValues } from '../schemas/userSchema';
import { EditUserIdentityFields } from './EditUserIdentityFields';
import { EditUserStatusField } from './EditUserStatusField';
import { UserFormFields, type UserAccessPatch } from './UserFormFields';

export interface EditUserFormFieldsProps {
  employeeDisplay: EmployeeDisplay;
  lockedBranchIds?: readonly string[];
  missingHome: boolean;
  hasInactiveExtraBranch?: boolean;
  username: string;
  values: EditUserFormValues;
  isSelf: boolean;
  isProtectedOrgAdmin?: boolean;
  isEmployeeInactive?: boolean;
  isOrgAdmin: boolean;
  allowedBranchIds: readonly string[];
  branches: readonly Branch[];
  branchesDirectory: DirectoryQueryStatus;
  disabled: boolean;
  errors: FieldErrors<EditUserFormValues>;
  onAccessChange: (patch: UserAccessPatch) => void;
  onStatusChange: (nextActive: boolean) => void;
}

export function EditUserFormFields({
  employeeDisplay,
  lockedBranchIds,
  missingHome,
  hasInactiveExtraBranch = false,
  username,
  values,
  isSelf,
  isProtectedOrgAdmin = false,
  isEmployeeInactive = false,
  isOrgAdmin,
  allowedBranchIds,
  branches,
  branchesDirectory,
  disabled,
  errors,
  onAccessChange,
  onStatusChange,
}: EditUserFormFieldsProps) {
  return (
    <>
      {isSelf ? (
        <Alert variant="info" title="Self-account protection">
          You cannot change your own role, branch scope, or active status.
        </Alert>
      ) : null}
      <EditUserIdentityFields
        employeeDisplay={employeeDisplay}
        username={username}
      />
      <div className="border-border flex flex-col gap-4 border-t pt-4">
        <UserFormFields
          autoFocusRole={!isSelf}
          lockedBranchIds={lockedBranchIds}
          role={values.role}
          branchScope={values.branch_scope}
          branchIds={values.branch_ids}
          branches={branches}
          branchesDirectory={branchesDirectory}
          disabled={disabled || isSelf}
          isOrgAdmin={isOrgAdmin}
          allowedBranchIds={allowedBranchIds}
          lockRoleAndScope={isSelf}
          roleError={errors.role?.message}
          branchScopeError={errors.branch_scope?.message}
          branchIdsError={
            missingHome
              ? 'Employee home branch must be active and within your access before saving.'
              : hasInactiveExtraBranch
                ? 'Uncheck inactive branch assignments before saving.'
                : errors.branch_ids?.message
          }
          onAccessChange={onAccessChange}
        />
      </div>
      <div className="border-border border-t pt-4">
        <EditUserStatusField
          isActive={values.is_active}
          disabled={disabled || isSelf || isProtectedOrgAdmin}
          isProtectedOrgAdmin={isProtectedOrgAdmin}
          isEmployeeInactive={isEmployeeInactive}
          error={errors.is_active?.message}
          onChange={onStatusChange}
        />
      </div>
    </>
  );
}

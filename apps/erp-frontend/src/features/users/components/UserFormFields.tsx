import {
  USER_ROLES,
  isBranchScope,
  isUserRole,
} from '../../../lib/api/normalizers';
import { Select } from '../../../components/ui/Select';
import type { Branch } from '../../../features/branches';
import type { BranchScope, UserRole } from '../../../types/api';
import type { DirectoryQueryStatus } from '../hooks/useUsersPageState';
import { BranchAccessSelector } from './BranchAccessSelector';

export interface UserAccessPatch {
  role?: UserRole;
  branch_scope?: BranchScope;
  branch_ids?: string[];
}

export interface UserFormFieldsProps {
  role: UserRole;
  branchScope: BranchScope;
  branchIds: readonly string[];
  branches: readonly Branch[];
  branchesDirectory: DirectoryQueryStatus;
  disabled: boolean;
  isOrgAdmin?: boolean;
  allowedBranchIds?: readonly string[];
  lockedBranchIds?: readonly string[];
  lockRoleAndScope?: boolean;
  autoFocusRole?: boolean;
  roleError?: string;
  branchScopeError?: string;
  branchIdsError?: string;
  onAccessChange: (patch: UserAccessPatch) => void;
}

const ROLE_OPTIONS = USER_ROLES.map((role) => ({ value: role, label: role }));
const ASSIGNED_ADMIN_ROLE_OPTIONS = USER_ROLES.filter(
  (role) => role !== 'Admin'
).map((role) => ({ value: role, label: role }));

const ADMIN_SCOPE_OPTIONS = [
  { value: 'ALL', label: 'All organization branches' },
  { value: 'ASSIGNED', label: 'Selected branches' },
] as const;

const RESTRICTED_SCOPE_OPTIONS = [
  { value: 'ASSIGNED', label: 'Selected branches' },
] as const;

export function UserFormFields({
  role,
  branchScope,
  branchIds,
  branches,
  branchesDirectory,
  disabled,
  isOrgAdmin = true,
  allowedBranchIds,
  lockedBranchIds,
  lockRoleAndScope = false,
  autoFocusRole = false,
  roleError,
  branchScopeError,
  branchIdsError,
  onAccessChange,
}: UserFormFieldsProps) {
  const isAdmin = role === 'Admin';
  const roleOptions = isOrgAdmin ? ROLE_OPTIONS : ASSIGNED_ADMIN_ROLE_OPTIONS;
  const scopeOptions =
    isOrgAdmin && isAdmin ? ADMIN_SCOPE_OPTIONS : RESTRICTED_SCOPE_OPTIONS;
  const roleAndScopeDisabled = disabled || lockRoleAndScope;
  const scopeDisabled = roleAndScopeDisabled || !isOrgAdmin;

  const handleToggleBranch = (branchId: string) => {
    if (lockedBranchIds?.includes(branchId)) return;
    const nextIds = branchIds.includes(branchId)
      ? branchIds.filter((id) => id !== branchId)
      : [...branchIds, branchId];
    onAccessChange({ branch_ids: nextIds });
  };

  return (
    <>
      <div className="grid grid-cols-1 gap-4 sm:grid-cols-[2fr_3fr]">
        <Select
          label="Role"
          options={roleOptions}
          value={role}
          data-autofocus={autoFocusRole ? '' : undefined}
          disabled={roleAndScopeDisabled}
          error={roleError}
          onChange={(event) => {
            if (isUserRole(event.target.value)) {
              if (!isOrgAdmin && event.target.value === 'Admin') {
                return;
              }
              const forcedScope =
                event.target.value !== 'Admin' && branchScope === 'ALL'
                  ? 'ASSIGNED'
                  : undefined;
              onAccessChange({
                role: event.target.value,
                ...(forcedScope ? { branch_scope: forcedScope } : {}),
              });
            }
          }}
        />
        <Select
          label="Branch scope"
          options={scopeOptions}
          value={branchScope}
          disabled={scopeDisabled}
          hint={
            !isOrgAdmin
              ? 'Assigned branch administrators can only grant Selected branches access.'
              : isAdmin
                ? undefined
                : 'Non-Admin accounts are restricted to Selected branches access.'
          }
          error={branchScopeError}
          onChange={(event) => {
            if (isBranchScope(event.target.value)) {
              if (!isOrgAdmin && event.target.value === 'ALL') {
                return;
              }
              onAccessChange({ branch_scope: event.target.value });
            }
          }}
        />
      </div>

      {branchScope === 'ASSIGNED' ? (
        <BranchAccessSelector
          branches={branches}
          selectedBranchIds={branchIds}
          allowedBranchIds={isOrgAdmin ? undefined : allowedBranchIds}
          lockedBranchIds={lockedBranchIds}
          isLoading={branchesDirectory.isLoading}
          isError={branchesDirectory.isError}
          disabled={disabled}
          error={branchIdsError}
          onToggleBranch={handleToggleBranch}
        />
      ) : null}
    </>
  );
}

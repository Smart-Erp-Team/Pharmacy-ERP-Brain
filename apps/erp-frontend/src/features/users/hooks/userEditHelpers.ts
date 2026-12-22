import type { SetValueConfig } from 'react-hook-form';
import type { BranchScope, User, UserRole } from '../../../types/api';
import {
  ensureRequiredBranchId,
  normalizeBranchIds,
  type EditUserFormValues,
} from '../schemas/userSchema';

export function isProtectedOrgAdminAccount(
  user: Pick<User, 'role' | 'branch_scope'>
): boolean {
  return user.role === 'Admin' && user.branch_scope === 'ALL';
}

export function resolveEffectiveEditValues(
  values: Partial<EditUserFormValues>,
  user: User,
  isSelf: boolean
): EditUserFormValues {
  const isProtectedOrgAdmin = isProtectedOrgAdminAccount(user);
  return {
    role: isSelf ? user.role : (values.role ?? user.role),
    branch_scope: isSelf
      ? user.branch_scope
      : (values.branch_scope ?? user.branch_scope),
    branch_ids: values.branch_ids ?? user.branch_ids,
    is_active:
      isSelf || (isProtectedOrgAdmin && user.is_active)
        ? user.is_active
        : (values.is_active ?? user.is_active),
  };
}

export function hasEffectiveEditChanges(
  values: EditUserFormValues,
  user: User
): boolean {
  if (
    values.role !== user.role ||
    values.branch_scope !== user.branch_scope ||
    values.is_active !== user.is_active
  ) {
    return true;
  }
  const left =
    values.branch_scope === 'ALL'
      ? []
      : [...normalizeBranchIds(values.branch_ids)].sort();
  const right =
    user.branch_scope === 'ALL'
      ? []
      : [...normalizeBranchIds(user.branch_ids)].sort();
  return (
    left.length !== right.length || left.some((id, idx) => id !== right[idx])
  );
}

export interface UserAccessFormAdapter {
  setValue(name: 'branch_ids', value: string[], options: SetValueConfig): void;
  setValue(name: 'role', value: UserRole, options: SetValueConfig): void;
  setValue(
    name: 'branch_scope',
    value: BranchScope,
    options: SetValueConfig
  ): void;
  trigger(name: 'role' | 'branch_scope' | 'branch_ids'): Promise<boolean>;
  clearErrors(name: 'branch_scope' | 'branch_ids'): void;
}

export interface UserAccessPatchInput {
  role?: UserRole;
  branch_scope?: BranchScope;
  branch_ids?: string[];
}

export function applyUserAccessPatch(
  form: UserAccessFormAdapter,
  patch: UserAccessPatchInput,
  currentScope: BranchScope,
  isOrgAdmin: boolean,
  homeBranchId: string | null
): void {
  if (patch.role && (isOrgAdmin || patch.role !== 'Admin')) {
    form.setValue('role', patch.role, { shouldDirty: true });
    void form.trigger('role');
  }

  const canSetScope =
    patch.branch_scope && (isOrgAdmin || patch.branch_scope !== 'ALL');
  const nextScope = canSetScope ? patch.branch_scope : currentScope;

  if (canSetScope && patch.branch_scope) {
    form.setValue('branch_scope', patch.branch_scope, { shouldDirty: true });
    form.clearErrors('branch_scope');
    if (patch.branch_scope === 'ALL') {
      form.clearErrors('branch_ids');
      form.setValue('branch_ids', [], { shouldDirty: true });
    } else if (currentScope === 'ALL' && !patch.branch_ids) {
      form.setValue('branch_ids', homeBranchId ? [homeBranchId] : [], {
        shouldDirty: true,
      });
    }
    void form.trigger('branch_scope');
  }

  if (patch.branch_ids) {
    const guarded =
      nextScope === 'ASSIGNED'
        ? ensureRequiredBranchId(patch.branch_ids, homeBranchId)
        : [];
    form.setValue('branch_ids', guarded, {
      shouldDirty: true,
      shouldTouch: true,
    });
    void form.trigger('branch_ids');
  }
}

export interface UserBranchIssueState {
  missingHome: boolean;
  hasInactiveExtraBranch: boolean;
}

export function getEditBranchIssues(
  values: Pick<EditUserFormValues, 'branch_scope' | 'branch_ids'>,
  homeBranchId: string | undefined,
  branches: readonly {
    readonly branch_id: string;
    readonly is_active: boolean;
  }[],
  isOrgAdmin: boolean,
  allowedBranchIds: readonly string[]
): UserBranchIssueState {
  const assigned = values.branch_scope === 'ASSIGNED';
  if (!assigned) {
    return { missingHome: false, hasInactiveExtraBranch: false };
  }
  const missingHome =
    !homeBranchId ||
    !branches.some((b) => b.branch_id === homeBranchId && b.is_active) ||
    (!isOrgAdmin && !allowedBranchIds.includes(homeBranchId));
  const hasInactiveExtraBranch = values.branch_ids.some((id) => {
    if (id === homeBranchId) return false;
    const matched = branches.find((b) => b.branch_id === id);
    return matched !== undefined && !matched.is_active;
  });
  return { missingHome, hasInactiveExtraBranch };
}

export interface UserRowActionGuard {
  toggleDisabled: boolean;
  toggleTitle?: string;
  editDisabled: boolean;
  editTitle?: string;
  resetDisabled: boolean;
  resetTitle?: string;
  revokeDisabled: boolean;
  revokeTitle?: string;
}

export function getUserRowActionGuard(
  user: Pick<User, 'role' | 'branch_scope' | 'is_active'>,
  options: {
    isSelf: boolean;
    canManage: boolean;
    hasInactiveBranch: boolean;
    isToggling: boolean;
  }
): UserRowActionGuard {
  const { isSelf, canManage, hasInactiveBranch, isToggling } = options;
  const isProtectedActiveOrgAdmin =
    isProtectedOrgAdminAccount(user) && user.is_active;
  const scopeTitle = canManage
    ? undefined
    : 'Restricted by your branch administration scope';

  return {
    toggleDisabled:
      isToggling ||
      isSelf ||
      !canManage ||
      isProtectedActiveOrgAdmin ||
      hasInactiveBranch,
    toggleTitle: !canManage
      ? scopeTitle
      : isSelf
        ? 'You cannot change your own active status.'
        : isProtectedActiveOrgAdmin
          ? 'Organization-wide Admin accounts cannot be deactivated.'
          : hasInactiveBranch
            ? 'Open Edit to resolve inactive branch assignment before toggling status'
            : undefined,
    editDisabled: !canManage || (isSelf && user.branch_scope === 'ALL'),
    editTitle: !canManage
      ? scopeTitle
      : isSelf && user.branch_scope === 'ALL'
        ? 'Organization-wide Admin accounts cannot edit their own account here.'
        : undefined,
    resetDisabled: !canManage || isSelf,
    resetTitle: !canManage
      ? scopeTitle
      : isSelf
        ? 'Use Change Password to update your own password.'
        : undefined,
    revokeDisabled: !canManage || isSelf,
    revokeTitle: !canManage
      ? scopeTitle
      : isSelf
        ? 'Use Sign out to end your current session.'
        : undefined,
  };
}

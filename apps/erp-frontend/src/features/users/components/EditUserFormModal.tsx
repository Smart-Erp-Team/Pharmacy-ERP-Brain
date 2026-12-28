import { type ErrorFeedback } from '../../../lib/api/errorFormatting';
import { useId, useState, useEffect } from 'react';
import { zodResolver } from '@hookform/resolvers/zod';
import { useForm, useWatch } from 'react-hook-form';
import { toast } from '../../../lib/toast';
import type { Branch } from '../../../features/branches';
import { useAuth } from '../../../hooks/useAuth';
import type { User } from '../../../types/api';
import { usePatchUserMutation } from '../hooks/useUsers';
import {
  applyUserAccessPatch,
  getEditBranchIssues,
  hasEffectiveEditChanges,
  isProtectedOrgAdminAccount,
  resolveEffectiveEditValues,
} from '../hooks/userEditHelpers';
import {
  type DirectoryQueryStatus,
  type EmployeeDisplay,
} from '../hooks/useUsersPageState';
import {
  applyEditUserFormApiError,
  buildUserFormErrorFeedback,
} from '../schemas/userErrorMapper';
import {
  ensureRequiredBranchId,
  createEditUserFormSchema,
  toUserPatchPayload,
  userDtoToEditFormValues,
  type EditUserFormValues,
} from '../schemas/userSchema';
import { EditUserFormFields } from './EditUserFormFields';
import { type UserAccessPatch } from './UserFormFields';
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
  const formId = useId();
  const { currentUser } = useAuth();
  const isSelf = currentUser?.user_id === user.user_id;
  const isProtectedOrgAdmin = isProtectedOrgAdminAccount(user);
  const patchMutation = usePatchUserMutation();
  const [submitError, setSubmitError] = useState<ErrorFeedback | null>(null);
  const form = useForm<EditUserFormValues>({
    resolver: zodResolver(createEditUserFormSchema()),
    mode: 'onTouched',
    defaultValues: userDtoToEditFormValues(user),
  });
  const watched = useWatch({ control: form.control });
  const currentValues = resolveEffectiveEditValues(watched, user, isSelf);
  const isPending = patchMutation.isPending;
  const home = employeeDisplay.homeBranchId;
  const assigned = currentValues.branch_scope === 'ASSIGNED';
  const { missingHome, hasInactiveExtraBranch } = getEditBranchIssues(
    currentValues,
    home,
    branches,
    isOrgAdmin,
    allowedBranchIds
  );
  useEffect(() => {
    if (!assigned || !home || missingHome) return;
    const ids = form.getValues('branch_ids');
    if (!ids.includes(home)) {
      form.setValue('branch_ids', ensureRequiredBranchId(ids, home), {
        shouldDirty: true,
      });
      form.clearErrors('branch_ids');
    }
  }, [assigned, home, missingHome, form]);
  const handleAccessChange = (patch: UserAccessPatch) => {
    if (isSelf) return;
    applyUserAccessPatch(
      form,
      patch,
      currentValues.branch_scope,
      isOrgAdmin,
      home ?? null
    );
  };
  const canSave = !isSelf && hasEffectiveEditChanges(currentValues, user);
  const disabled =
    isPending || missingHome || hasInactiveExtraBranch || !canSave;
  const onSubmit = form.handleSubmit(async (values) => {
    if (disabled) return;
    setSubmitError(null);
    try {
      await patchMutation.mutateAsync({
        userId: user.user_id,
        payload: toUserPatchPayload(values, user, home),
      });
      toast.success(`User account "${user.username}" updated`);
      onClose();
    } catch (error) {
      const formError = applyEditUserFormApiError(error, form.setError, {
        branchScope: values.branch_scope,
      });
      setSubmitError(
        buildUserFormErrorFeedback(
          error,
          formError,
          'Could not update user account'
        )
      );
    }
  });

  return (
    <UserFormModalShell
      formId={formId}
      eyebrow="User account"
      title={`Edit ${user.username}`}
      submitLabel="Save changes"
      errorTitle="Could not update user account"
      submitError={submitError}
      isPending={isPending}
      isSubmitDisabled={disabled}
      branchesDirectory={branchesDirectory}
      onClose={() => {
        if (!isPending) onClose();
      }}
      onSubmit={onSubmit}
    >
      <EditUserFormFields
        employeeDisplay={employeeDisplay}
        lockedBranchIds={assigned && home ? [home] : undefined}
        missingHome={missingHome}
        hasInactiveExtraBranch={hasInactiveExtraBranch}
        username={user.username}
        values={currentValues}
        isSelf={isSelf}
        isProtectedOrgAdmin={isProtectedOrgAdmin && user.is_active}
        isEmployeeInactive={employeeDisplay.isInactive === true}
        isOrgAdmin={isOrgAdmin}
        allowedBranchIds={allowedBranchIds}
        branches={branches}
        branchesDirectory={branchesDirectory}
        disabled={isPending}
        errors={form.formState.errors}
        onAccessChange={handleAccessChange}
        onStatusChange={(nextActive) => {
          if (isSelf || (isProtectedOrgAdmin && user.is_active && !nextActive))
            return;
          form.setValue('is_active', nextActive, {
            shouldDirty: true,
            shouldValidate: true,
          });
          form.clearErrors('is_active');
        }}
      />
    </UserFormModalShell>
  );
}

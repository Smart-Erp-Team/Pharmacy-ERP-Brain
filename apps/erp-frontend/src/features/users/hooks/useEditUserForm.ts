import { zodResolver } from '@hookform/resolvers/zod';
import { useEffect, useId, useState } from 'react';
import { useForm, useWatch } from 'react-hook-form';
import type { Branch } from '../../../features/branches';
import { useAuth } from '../../../hooks/useAuth';
import type { ErrorFeedback } from '../../../lib/api/errorFormatting';
import { toast } from '../../../lib/toast';
import type { User } from '../../../types/api';
import { usePatchUserMutation } from './useUsers';
import type { EmployeeDisplay } from './useUsersPageState';
import {
  applyUserAccessPatch,
  getEditBranchIssues,
  hasEffectiveEditChanges,
  isProtectedOrgAdminAccount,
  resolveEffectiveEditValues,
} from './userEditHelpers';
import {
  applyEditUserFormApiError,
  buildUserFormErrorFeedback,
} from '../schemas/userErrorMapper';
import {
  createEditUserFormSchema,
  ensureRequiredBranchId,
  toUserPatchPayload,
  userDtoToEditFormValues,
  type EditUserFormValues,
} from '../schemas/userSchema';
import type { UserAccessPatch } from '../components/UserFormFields';

export function useEditUserForm({
  user,
  employeeDisplay,
  branches,
  isOrgAdmin,
  allowedBranchIds,
  onClose,
}: {
  user: User;
  employeeDisplay: EmployeeDisplay;
  branches: readonly Branch[];
  isOrgAdmin: boolean;
  allowedBranchIds: readonly string[];
  onClose: () => void;
}) {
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

  const handleStatusChange = (nextActive: boolean) => {
    if (isSelf || (isProtectedOrgAdmin && user.is_active && !nextActive))
      return;
    form.setValue('is_active', nextActive, {
      shouldDirty: true,
      shouldValidate: true,
    });
    form.clearErrors('is_active');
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

  return {
    formId,
    form,
    isSelf,
    isProtectedOrgAdmin,
    currentValues,
    isPending,
    assigned,
    home,
    missingHome,
    hasInactiveExtraBranch,
    disabled,
    submitError,
    handleAccessChange,
    handleStatusChange,
    onSubmit,
  };
}

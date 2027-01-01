import { zodResolver } from '@hookform/resolvers/zod';
import { useEffect, useId, useRef, useState } from 'react';
import { useForm, useWatch } from 'react-hook-form';
import type { Branch } from '../../../features/branches';
import type { Employee } from '../../../features/employees';
import type { ErrorFeedback } from '../../../lib/api/errorFormatting';
import { toast } from '../../../lib/toast';
import { useCreateUserMutation } from './useUsers';
import type { DirectoryQueryStatus } from './useUsersPageState';
import { applyUserAccessPatch } from './userEditHelpers';
import {
  applyCreateUserFormApiError,
  buildUserFormErrorFeedback,
} from '../schemas/userErrorMapper';
import {
  areBranchIdListsEqual,
  createUserFormSchema,
  DEFAULT_CREATE_USER_FORM_VALUES,
  toCreateUserPayload,
  type CreateUserFormValues,
} from '../schemas/userSchema';
import type { UserAccessPatch } from '../components/UserFormFields';

export function useCreateUserForm({
  eligibleEmployees,
  employeesDirectory,
  branches,
  isOrgAdmin,
  onClose,
}: {
  eligibleEmployees: readonly Employee[];
  employeesDirectory: DirectoryQueryStatus;
  branches: readonly Branch[];
  isOrgAdmin: boolean;
  onClose: () => void;
}) {
  const formId = useId();
  const createMutation = useCreateUserMutation();
  const [submitError, setSubmitError] = useState<ErrorFeedback | null>(null);
  const form = useForm<CreateUserFormValues>({
    resolver: zodResolver(createUserFormSchema),
    mode: 'onTouched',
    defaultValues: DEFAULT_CREATE_USER_FORM_VALUES,
  });
  const [employeeId, role, branchScope, branchIds] = useWatch({
    control: form.control,
    name: ['employee_id', 'role', 'branch_scope', 'branch_ids'],
  });
  const homeBranchId =
    eligibleEmployees.find((e) => e.employee_id === employeeId)?.branch_id ??
    null;
  const hasInactiveHomeBranch =
    branchScope === 'ASSIGNED' &&
    branches.some((b) => b.branch_id === homeBranchId && !b.is_active);
  const prevEmployeeIdRef = useRef<string>(employeeId);

  useEffect(() => {
    if (prevEmployeeIdRef.current === employeeId) return;
    prevEmployeeIdRef.current = employeeId;
    const nextIds =
      branchScope === 'ASSIGNED' && homeBranchId ? [homeBranchId] : [];
    if (!areBranchIdListsEqual(form.getValues('branch_ids'), nextIds)) {
      form.setValue('branch_ids', nextIds, { shouldDirty: true });
      if (nextIds.length > 0) form.clearErrors('branch_ids');
    }
  }, [branchScope, employeeId, homeBranchId, form]);

  const { isPending } = createMutation;
  const isDirReady =
    !employeesDirectory.isLoading && !employeesDirectory.isError;
  const hasNoEligibleEmployees = isDirReady && eligibleEmployees.length === 0;
  const isBlocked =
    !isDirReady || hasNoEligibleEmployees || hasInactiveHomeBranch;
  const lockedBranchIds =
    branchScope === 'ASSIGNED' && homeBranchId ? [homeBranchId] : undefined;

  const onSubmit = form.handleSubmit(async (values) => {
    if (isPending || isBlocked) return;
    setSubmitError(null);
    try {
      await createMutation.mutateAsync({
        payload: toCreateUserPayload(values, homeBranchId),
      });
      toast.success(`User account "${values.username.trim()}" created`);
      onClose();
    } catch (error) {
      const formError = applyCreateUserFormApiError(error, form.setError, {
        branchScope: values.branch_scope,
      });
      setSubmitError(
        buildUserFormErrorFeedback(
          error,
          formError,
          'Could not create user account',
          'Employee not found'
        )
      );
    }
  });

  const handleAccessChange = (patch: UserAccessPatch) =>
    applyUserAccessPatch(form, patch, branchScope, isOrgAdmin, homeBranchId);

  return {
    formId,
    form,
    role,
    branchScope,
    branchIds,
    hasInactiveHomeBranch,
    hasNoEligibleEmployees,
    lockedBranchIds,
    isPending,
    isBlocked,
    submitError,
    onSubmit,
    handleAccessChange,
  };
}

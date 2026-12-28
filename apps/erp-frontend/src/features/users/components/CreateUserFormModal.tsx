import { type ErrorFeedback } from '../../../lib/api/errorFormatting';
import { useEffect, useId, useRef, useState } from 'react';
import { zodResolver } from '@hookform/resolvers/zod';
import { useForm, useWatch } from 'react-hook-form';
import { toast } from '../../../lib/toast';
import type { Branch } from '../../../features/branches';
import type { Employee } from '../../../features/employees';
import { useCreateUserMutation } from '../hooks/useUsers';
import type { DirectoryQueryStatus } from '../hooks/useUsersPageState';
import {
  applyCreateUserFormApiError,
  buildUserFormErrorFeedback,
} from '../schemas/userErrorMapper';
import { applyUserAccessPatch } from '../hooks/userEditHelpers';
import {
  areBranchIdListsEqual,
  createUserFormSchema,
  DEFAULT_CREATE_USER_FORM_VALUES,
  toCreateUserPayload,
  type CreateUserFormValues,
} from '../schemas/userSchema';
import { Alert } from '../../../components/ui/Alert';
import { CreateUserIdentityFields } from './CreateUserIdentityFields';
import { UserFormFields, type UserAccessPatch } from './UserFormFields';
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
  const { errors } = form.formState;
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
  return (
    <UserFormModalShell
      formId={formId}
      eyebrow="New user account"
      title="Create user account"
      submitLabel="Create user"
      errorTitle="Could not create user account"
      submitError={submitError}
      isPending={isPending}
      isSubmitDisabled={isPending || isBlocked}
      employeesDirectory={employeesDirectory}
      branchesDirectory={branchesDirectory}
      onClose={() => !isPending && onClose()}
      onSubmit={onSubmit}
    >
      {!isOrgAdmin && (
        <p className="text-body-sm text-text-secondary border-border bg-background rounded-md border px-3 py-2">
          Employees in your assigned branches
        </p>
      )}
      {hasInactiveHomeBranch ? (
        <Alert variant="warning" title="Inactive home branch">
          This employee&apos;s home branch is inactive. Reactivate the branch or
          transfer the employee first.
        </Alert>
      ) : null}
      <CreateUserIdentityFields
        eligibleEmployees={eligibleEmployees}
        employeesDirectory={employeesDirectory}
        hasNoEligibleEmployees={hasNoEligibleEmployees}
        disabled={isPending}
        register={form.register}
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
      <UserFormFields
        role={role}
        branchScope={branchScope}
        branchIds={branchIds}
        branches={branches}
        branchesDirectory={branchesDirectory}
        disabled={isPending}
        isOrgAdmin={isOrgAdmin}
        allowedBranchIds={allowedBranchIds}
        lockedBranchIds={lockedBranchIds}
        roleError={errors.role?.message}
        branchScopeError={errors.branch_scope?.message}
        branchIdsError={errors.branch_ids?.message}
        onAccessChange={(patch: UserAccessPatch) =>
          applyUserAccessPatch(
            form,
            patch,
            branchScope,
            isOrgAdmin,
            homeBranchId
          )
        }
      />
    </UserFormModalShell>
  );
}

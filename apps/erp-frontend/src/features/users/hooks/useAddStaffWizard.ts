import { zodResolver } from '@hookform/resolvers/zod';
import { useQueryClient } from '@tanstack/react-query';
import { useEffect, useRef, useState } from 'react';
import { useForm, useWatch } from 'react-hook-form';
import type { Branch } from '../../../features/branches';
import {
  useCreateEmployeeMutation,
  type Employee,
} from '../../../features/employees';
import { ApiClientError } from '../../../lib/api/client';
import { type ErrorFeedback } from '../../../lib/api/errorFormatting';
import { toAddressDto } from '../../../lib/schemas/addressSchema';
import { toast } from '../../../lib/toast';
import type { UserRole } from '../../../types/api';
import { useCreateUserMutation } from './useUsers';
import { usersKeys } from './usersKeys';
import {
  applyStaffLoginApiError,
  applyStaffProfileApiError,
  buildDefaultStaffProfileValues,
  isEmployeeAlreadyLinkedConflict,
  staffLoginStepSchema,
  staffProfileStepSchema,
  type StaffLoginStepValues,
  type StaffProfileStepValues,
} from '../schemas/staffWizardSchema';
import { buildUserFormErrorFeedback } from '../schemas/userErrorMapper';
import { ensureRequiredBranchId } from '../schemas/userSchema';
import type { StaffLoginTarget } from '../components/AddStaffLoginStep';

export interface UseAddStaffWizardOptions {
  readonly branches: readonly Branch[];
  readonly isOrgAdmin: boolean;
  readonly allowedBranchIds: readonly string[];
  readonly initialEmployee: Employee | null;
  readonly onEmployeeAlreadyLinked?: (employeeId: string) => void;
  readonly onClose: () => void;
}

export function useAddStaffWizard({
  branches,
  isOrgAdmin,
  allowedBranchIds,
  initialEmployee,
  onEmployeeAlreadyLinked,
  onClose,
}: UseAddStaffWizardOptions) {
  const queryClient = useQueryClient();
  const createEmployee = useCreateEmployeeMutation();
  const createUser = useCreateUserMutation();
  const submittingRef = useRef(false);
  const [jobTitleEdited, setJobTitleEdited] = useState(false);
  const [createdTarget, setCreatedTarget] = useState<StaffLoginTarget | null>(
    initialEmployee
      ? {
          employee_id: initialEmployee.employee_id,
          branch_id: initialEmployee.branch_id,
          full_name: initialEmployee.full_name,
          employee_no: initialEmployee.employee_no,
        }
      : null
  );
  const [step, setStep] = useState<1 | 2>(initialEmployee ? 2 : 1);
  const [submitError, setSubmitError] = useState<ErrorFeedback | null>(null);
  const [alreadyLinkedError, setAlreadyLinkedError] = useState(false);

  const allowedSet = isOrgAdmin ? null : new Set(allowedBranchIds);
  const activeBranches = branches.filter(
    (b) => b.is_active && (allowedSet === null || allowedSet.has(b.branch_id))
  );
  const singleBranchId =
    activeBranches.length === 1 ? (activeBranches[0]?.branch_id ?? '') : '';

  const profileForm = useForm<StaffProfileStepValues>({
    resolver: zodResolver(staffProfileStepSchema),
    mode: 'onTouched',
    defaultValues: buildDefaultStaffProfileValues(singleBranchId),
  });
  const loginForm = useForm<StaffLoginStepValues>({
    resolver: zodResolver(staffLoginStepSchema),
    mode: 'onTouched',
    defaultValues: {
      username: '',
      password: '',
      role: 'Pharmacist',
      branch_scope: 'ASSIGNED',
      branch_ids: initialEmployee ? [initialEmployee.branch_id] : [],
    },
  });

  useEffect(() => {
    if (singleBranchId && !profileForm.getValues('branch_id')) {
      profileForm.setValue('branch_id', singleBranchId, { shouldDirty: false });
    }
  }, [profileForm, singleBranchId]);

  const setupLogin = useWatch({
    control: profileForm.control,
    name: 'setup_login',
  });
  const isBusy = createEmployee.isPending || createUser.isPending;

  const onProfileSubmit = async (values: StaffProfileStepValues) => {
    if (submittingRef.current || isBusy || createdTarget) return;
    submittingRef.current = true;
    setSubmitError(null);
    try {
      const created = await createEmployee.mutateAsync({
        payload: {
          branch_id: values.branch_id.trim(),
          employee_no: values.employee_no.trim(),
          full_name: values.full_name.trim(),
          job_title: values.job_title.trim(),
          email: values.email.trim() || null,
          phone: values.phone.trim() || null,
          hired_on: values.hired_on.trim(),
          address: toAddressDto(values.address),
        },
      });
      if (!values.setup_login) {
        toast.success(`${created.full_name} added to staff directory`);
        onClose();
        return;
      }
      const nextRole: UserRole =
        !isOrgAdmin && values.role === 'Admin' ? 'Pharmacist' : values.role;
      setCreatedTarget({
        employee_id: created.employee_id,
        branch_id: created.branch_id,
        full_name: created.full_name,
        employee_no: created.employee_no,
      });
      loginForm.reset({
        username: '',
        password: '',
        role: nextRole,
        branch_scope: 'ASSIGNED',
        branch_ids: [created.branch_id],
      });
      setStep(2);
    } catch (error) {
      const msg = applyStaffProfileApiError(error, profileForm.setError);
      setSubmitError(
        buildUserFormErrorFeedback(
          error,
          msg,
          'Could not save staff profile',
          'Branch not found'
        )
      );
    } finally {
      submittingRef.current = false;
    }
  };

  const onLoginSubmit = async (values: StaffLoginStepValues) => {
    if (submittingRef.current || isBusy || !createdTarget) return;
    submittingRef.current = true;
    setSubmitError(null);
    setAlreadyLinkedError(false);
    const showScopePicker = isOrgAdmin && values.role === 'Admin';
    const effectiveBranchScope = showScopePicker
      ? values.branch_scope
      : 'ASSIGNED';
    try {
      await createUser.mutateAsync({
        payload: {
          employee_id: createdTarget.employee_id,
          username: values.username.trim(),
          password: values.password,
          role: values.role,
          branch_scope: effectiveBranchScope,
          branch_ids:
            effectiveBranchScope === 'ALL'
              ? []
              : ensureRequiredBranchId(
                  values.branch_ids,
                  createdTarget.branch_id
                ),
        },
      });
      toast.success(`Login created for ${createdTarget.full_name}`);
      onClose();
    } catch (error) {
      if (error instanceof ApiClientError && error.code === 'CONFLICT') {
        if (isEmployeeAlreadyLinkedConflict(error.message)) {
          setAlreadyLinkedError(true);
          onEmployeeAlreadyLinked?.(createdTarget.employee_id);
          void queryClient.invalidateQueries({ queryKey: usersKeys.lists() });
          return;
        }
        if (/username/i.test(error.message)) {
          loginForm.setError('username', {
            type: 'server',
            message: 'That username is already taken — please choose another.',
          });
          return;
        }
      }
      const msg = applyStaffLoginApiError(error, loginForm.setError, {
        showScopePicker,
        branchScope: effectiveBranchScope,
      });
      setSubmitError(
        buildUserFormErrorFeedback(
          error,
          msg,
          'Could not create login account',
          'Employee not found'
        )
      );
    } finally {
      submittingRef.current = false;
    }
  };

  const handleClose = () => {
    if (isBusy) return;
    if (step === 2 && createdTarget && !initialEmployee) {
      toast.info(
        `${createdTarget.full_name} was saved to the staff directory. You can set up their login later from Employees.`
      );
    }
    onClose();
  };

  return {
    profileForm,
    loginForm,
    jobTitleEdited,
    onJobTitleEdited: () => setJobTitleEdited(true),
    createdTarget,
    isStep2: step === 2 && createdTarget !== null,
    employeeJustCreated:
      step === 2 && createdTarget !== null && !initialEmployee,
    setupLogin,
    isBusy,
    submitError,
    alreadyLinkedError,
    handleClose,
    onProfileSubmit,
    onLoginSubmit,
  };
}

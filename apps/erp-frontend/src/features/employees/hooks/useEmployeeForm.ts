import { type ErrorFeedback } from '../../../lib/api/errorFormatting';
import type { UseFormRegister } from 'react-hook-form';
import { useQueryClient } from '@tanstack/react-query';
import { useId, useState } from 'react';
import { zodResolver } from '@hookform/resolvers/zod';
import { useForm } from 'react-hook-form';
import { toast } from '../../../lib/toast';
import type { SelectOption } from '../../../components/ui/Select';
import type { Branch } from '../../../features/branches';
import { useAuth } from '../../../hooks/useAuth';
import {
  getProtectedOrgAdminEmployeeIds,
  useProtectedOrgAdminEmployeeIdsQuery,
} from '../../../lib/usersCache';
import type { AddressDto, Employee } from '../../../types/api';
import { buildEmployeeFormErrorFeedback } from '../schemas/employeeErrorMapper';
import {
  createEmployeeFormSchema,
  DEFAULT_EMPLOYEE_FORM_VALUES,
  employeeDtoToFormValues,
  employeeFormSchema,
  toEmployeeCreatePayload,
  toUpdateEmployeePayload,
  type EmployeeFormValues,
} from '../schemas/employeeSchema';
import {
  useCreateEmployeeMutation,
  useUpdateEmployeeMutation,
} from './useEmployees';

export function buildEmployeeBranchOptions(
  branches: readonly Branch[],
  isBranchesLoading: boolean,
  isBranchesError: boolean,
  isEdit: boolean,
  currentBranchId: string,
  canAccessBranch: (branchId: string) => boolean = () => true
): SelectOption[] {
  if (isBranchesError) {
    return [
      {
        value: isEdit ? currentBranchId : '',
        label: 'Branch unavailable',
      },
    ];
  }
  if (isBranchesLoading) {
    return [
      {
        value: isEdit ? currentBranchId : '',
        label: isEdit ? 'Loading branch...' : 'Loading branches...',
      },
    ];
  }

  const activeAccessible = branches
    .filter((branch) => branch.is_active && canAccessBranch(branch.branch_id))
    .map((branch) => ({
      value: branch.branch_id,
      label: `${branch.branch_code} — ${branch.name}`,
    }));

  if (isEdit) {
    const alreadyListed = activeAccessible.some(
      (option) => option.value === currentBranchId
    );
    if (alreadyListed) {
      return activeAccessible;
    }
    const currentBranch = branches.find(
      (branch) => branch.branch_id === currentBranchId
    );
    return [
      {
        value: currentBranchId,
        label: currentBranch
          ? `${currentBranch.branch_code} — ${currentBranch.name}`
          : 'Branch unavailable',
      },
      ...activeAccessible,
    ];
  }

  return [{ value: '', label: 'Select home branch' }, ...activeAccessible];
}

export function buildEmployeeAddressRegistrations(
  register: UseFormRegister<EmployeeFormValues>
) {
  const fields: Record<
    keyof AddressDto,
    ReturnType<UseFormRegister<EmployeeFormValues>>
  > = {
    line1: register('address.line1'),
    line2: register('address.line2'),
    city: register('address.city'),
    region: register('address.region'),
    postal_code: register('address.postal_code'),
    country_code: register('address.country_code'),
  };
  return fields;
}

export interface UseEmployeeFormOptions {
  employee: Employee | null;
  branches: readonly Branch[];
  isBranchesLoading: boolean;
  isBranchesError: boolean;
  onClose: () => void;
}

export function useEmployeeForm({
  employee,
  branches,
  isBranchesLoading,
  isBranchesError,
  onClose,
}: UseEmployeeFormOptions) {
  const isEdit = employee !== null;
  const queryClient = useQueryClient();
  const { currentUser, runtime, branchScope, can, canAccessBranch } = useAuth();
  const currentEmployeeId = currentUser?.employee_id?.toLowerCase() ?? null;
  const orgAdminsQuery = useProtectedOrgAdminEmployeeIdsQuery({
    enabled: runtime === 'Cloud' && can('user:admin') && branchScope === 'ALL',
  });
  const protectedOrgAdminIds = new Set(
    getProtectedOrgAdminEmployeeIds(queryClient)
  );
  if (orgAdminsQuery.data) {
    for (const id of orgAdminsQuery.data) {
      protectedOrgAdminIds.add(id);
    }
  }
  const protectionReason =
    employee && employee.is_active
      ? currentEmployeeId &&
        employee.employee_id.toLowerCase() === currentEmployeeId
        ? 'You cannot deactivate your own employee record.'
        : protectedOrgAdminIds.has(employee.employee_id.toLowerCase())
          ? 'Employees linked to active organization-wide Admin accounts cannot be deactivated.'
          : null
      : null;
  const canEditBranch = isEdit && runtime === 'Cloud';
  const branchOptions = buildEmployeeBranchOptions(
    branches,
    isBranchesLoading,
    isBranchesError,
    isEdit,
    employee?.branch_id ?? '',
    canAccessBranch
  );
  const isBranchDisabled =
    isBranchesLoading || isBranchesError || (isEdit && !canEditBranch);
  const formId = useId();
  const createMutation = useCreateEmployeeMutation();
  const updateMutation = useUpdateEmployeeMutation();
  const isPending = createMutation.isPending || updateMutation.isPending;
  const [submitError, setSubmitError] = useState<ErrorFeedback | null>(null);
  const [pendingDeactivateValues, setPendingDeactivateValues] =
    useState<EmployeeFormValues | null>(null);

  const form = useForm<EmployeeFormValues>({
    resolver: zodResolver(
      isEdit ? employeeFormSchema : createEmployeeFormSchema
    ),
    mode: 'onTouched',
    defaultValues: employee
      ? employeeDtoToFormValues(employee)
      : DEFAULT_EMPLOYEE_FORM_VALUES,
  });

  const handleClose = () => {
    if (!isPending) {
      onClose();
    }
  };

  const executeUpdate = async (values: EmployeeFormValues) => {
    if (!employee || isPending) {
      return;
    }

    setSubmitError(null);
    try {
      await updateMutation.mutateAsync({
        employeeId: employee.employee_id,
        payload: toUpdateEmployeePayload(values, employee),
      });
      if (!employee.is_active && values.is_active) {
        toast.success(
          `Employee "${values.full_name.trim()}" reactivated. Linked login account is not automatically re-enabled — re-enable it in Login Accounts.`
        );
      } else {
        toast.success(`Employee "${values.full_name.trim()}" updated`);
      }
      onClose();
    } catch (error) {
      const feedback = buildEmployeeFormErrorFeedback(error, form.setError, {
        isEdit: true,
        isDeactivating: employee.is_active && !values.is_active,
      });
      if (feedback) {
        setSubmitError(feedback);
      } else {
        setPendingDeactivateValues(null);
      }
    }
  };

  const handleFormSubmit = form.handleSubmit(async (values) => {
    if (isPending || (isEdit && !form.formState.isDirty)) {
      return;
    }

    if (employee) {
      if (employee.is_active && !values.is_active) {
        if (protectionReason) {
          return;
        }
        setSubmitError(null);
        setPendingDeactivateValues(values);
        return;
      }
      await executeUpdate(values);
      return;
    }

    setSubmitError(null);
    try {
      await createMutation.mutateAsync({
        payload: toEmployeeCreatePayload(values),
      });
      toast.success(`Employee "${values.full_name.trim()}" created`);
      onClose();
    } catch (error) {
      const feedback = buildEmployeeFormErrorFeedback(error, form.setError, {
        isEdit: false,
      });
      if (feedback) {
        setSubmitError(feedback);
      }
    }
  });

  const confirmDeactivate = async () => {
    if (pendingDeactivateValues) {
      await executeUpdate(pendingDeactivateValues);
    }
  };

  const cancelDeactivate = () => {
    if (!isPending) {
      setPendingDeactivateValues(null);
      setSubmitError(null);
    }
  };

  return {
    isEdit,
    canEditBranch,
    branchOptions,
    isBranchDisabled,
    protectionReason,
    formId,
    isPending,
    submitError,
    isConfirmingDeactivate: pendingDeactivateValues !== null,
    register: form.register,
    control: form.control,
    errors: form.formState.errors,
    isDirty: form.formState.isDirty,
    handleClose,
    handleFormSubmit,
    confirmDeactivate,
    cancelDeactivate,
  };
}

import { zodResolver } from '@hookform/resolvers/zod';
import { useId, useState } from 'react';
import { useForm } from 'react-hook-form';
import { useAuth } from '../../../hooks/useAuth';
import {
  errorFeedback,
  getApiErrorTitle,
  type ErrorFeedback,
} from '../../../lib/api/errorFormatting';
import { toast } from '../../../lib/toast';
import type { Branch } from '../../../types/api';
import { useCreateBranchMutation, usePatchBranchMutation } from './useBranches';
import { applyBranchFormApiError } from '../schemas/branchErrorMapper';
import {
  branchDtoToFormValues,
  branchFormSchema,
  DEFAULT_BRANCH_FORM_VALUES,
  toBranchCreatePayload,
  toBranchPatchPayload,
  type BranchFormValues,
} from '../schemas/branchSchema';

export function useBranchForm({
  branch,
  canToggleStatus,
  onClose,
}: {
  branch: Branch | null;
  canToggleStatus: boolean;
  onClose: () => void;
}) {
  const isEdit = branch !== null;
  const formId = useId();
  const { activeBranchId, setActiveBranch } = useAuth();
  const createMutation = useCreateBranchMutation();
  const patchMutation = usePatchBranchMutation();
  const isPending = createMutation.isPending || patchMutation.isPending;
  const [submitError, setSubmitError] = useState<ErrorFeedback | null>(null);
  const {
    register,
    control,
    handleSubmit,
    setError,
    formState: { errors, isDirty },
  } = useForm<BranchFormValues>({
    resolver: zodResolver(branchFormSchema),
    mode: 'onTouched',
    defaultValues: branch
      ? branchDtoToFormValues(branch)
      : DEFAULT_BRANCH_FORM_VALUES,
  });

  const handleClose = () => {
    if (!isPending) onClose();
  };

  const onSubmit = handleSubmit(async (values) => {
    if (isPending || (isEdit && !isDirty)) return;
    setSubmitError(null);
    try {
      if (branch) {
        await patchMutation.mutateAsync({
          branchId: branch.branch_id,
          payload: toBranchPatchPayload(values, canToggleStatus),
        });
        if (
          canToggleStatus &&
          !values.is_active &&
          activeBranchId === branch.branch_id
        ) {
          setActiveBranch(null);
        }
        toast.success(`Branch "${values.name.trim()}" updated`);
      } else {
        await createMutation.mutateAsync({
          payload: toBranchCreatePayload(values),
        });
        toast.success(`Branch "${values.name.trim()}" created`);
      }
      onClose();
    } catch (error) {
      const formError = applyBranchFormApiError(error, setError);
      if (formError) {
        setSubmitError({
          ...errorFeedback(error, formError),
          title: getApiErrorTitle(error, 'Could not save branch'),
        });
      }
    }
  });

  return {
    isEdit,
    formId,
    isPending,
    isDirty,
    submitError,
    register,
    control,
    errors,
    handleClose,
    onSubmit,
  };
}

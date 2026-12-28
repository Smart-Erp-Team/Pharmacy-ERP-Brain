import { ErrorAlert } from '../../../components/ui/ErrorAlert';
import {
  type ErrorFeedback,
  errorFeedback,
  getApiErrorTitle,
} from '../../../lib/api/errorFormatting';
import { useId, useState } from 'react';
import { zodResolver } from '@hookform/resolvers/zod';
import { useForm } from 'react-hook-form';
import { toast } from '../../../lib/toast';
import { useAuth } from '../../../hooks/useAuth';
import { Alert } from '../../../components/ui/Alert';
import { Button } from '../../../components/ui/Button';
import { Modal } from '../../../components/ui/Modal';
import type { Branch } from '../../../types/api';
import {
  useCreateBranchMutation,
  usePatchBranchMutation,
} from '../hooks/useBranches';
import { applyBranchFormApiError } from '../schemas/branchErrorMapper';
import {
  branchDtoToFormValues,
  branchFormSchema,
  DEFAULT_BRANCH_FORM_VALUES,
  toBranchCreatePayload,
  toBranchPatchPayload,
  type BranchFormValues,
} from '../schemas/branchSchema';
import { BranchFormFields } from './BranchFormFields';

export interface BranchFormModalProps {
  open: boolean;
  branch: Branch | null;
  canToggleStatus?: boolean;
  onClose: () => void;
}

function BranchFormModalContent({
  branch,
  canToggleStatus = true,
  onClose,
}: Omit<BranchFormModalProps, 'open'>) {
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

  const onSubmit = async (values: BranchFormValues) => {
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
        )
          setActiveBranch(null);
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
  };

  return (
    <Modal
      size="lg"
      open
      closeDisabled={isPending}
      onClose={handleClose}
      eyebrow={isEdit ? 'Branch directory' : 'New branch'}
      title={isEdit ? `Edit ${branch.name}` : 'Add branch'}
      footer={
        <>
          <Button
            variant="secondary"
            onClick={handleClose}
            disabled={isPending}
          >
            Cancel
          </Button>
          <Button
            type="submit"
            form={formId}
            disabled={isPending || (isEdit && !isDirty)}
            isLoading={isPending}
          >
            {isEdit ? 'Save changes' : 'Create branch'}
          </Button>
        </>
      }
    >
      <form
        id={formId}
        onSubmit={handleSubmit(onSubmit)}
        className="flex flex-col gap-4"
        noValidate
      >
        <ErrorAlert
          title={submitError?.title ?? 'Could not save branch'}
          error={submitError}
        />

        {!isEdit ? (
          <Alert variant="info">
            Automatically sets up default shelf and storage areas for this
            branch.
          </Alert>
        ) : null}

        <BranchFormFields
          isEdit={isEdit}
          canToggleStatus={canToggleStatus}
          disabled={isPending}
          register={register}
          control={control}
          errors={errors}
        />
      </form>
    </Modal>
  );
}

export function BranchFormModal({ open, ...props }: BranchFormModalProps) {
  if (!open) return null;
  return (
    <BranchFormModalContent key={props.branch?.branch_id ?? 'new'} {...props} />
  );
}

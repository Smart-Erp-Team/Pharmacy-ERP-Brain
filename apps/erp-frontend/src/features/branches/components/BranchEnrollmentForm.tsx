import { useState } from 'react';
import { zodResolver } from '@hookform/resolvers/zod';
import { KeyRound } from 'lucide-react';
import { useForm } from 'react-hook-form';
import { toast } from '../../../lib/toast';
import { Alert } from '../../../components/ui/Alert';
import { Button } from '../../../components/ui/Button';
import { Input } from '../../../components/ui/Input';
import type { RedeemEnrollment } from '../../../types/api';
import { useRedeemBranchEnrollmentMutation } from '../hooks/useBranches';
import {
  applyBranchEnrollmentApiError,
  type BranchEnrollmentErrorState,
} from '../schemas/branchErrorMapper';
import {
  branchEnrollmentSchema,
  toRedeemBranchEnrollmentPayload,
  type BranchEnrollmentFormValues,
} from '../schemas/branchSchema';

export interface BranchEnrollmentFormProps {
  disabled?: boolean;
  onEnrolled: (result: RedeemEnrollment) => void;
}

export function BranchEnrollmentForm({
  disabled = false,
  onEnrolled,
}: BranchEnrollmentFormProps) {
  const redeemMutation = useRedeemBranchEnrollmentMutation();
  const [errorState, setErrorState] =
    useState<BranchEnrollmentErrorState | null>(null);

  const {
    register,
    handleSubmit,
    setError,
    formState: { errors },
  } = useForm<BranchEnrollmentFormValues>({
    resolver: zodResolver(branchEnrollmentSchema),
    mode: 'onTouched',
    defaultValues: { token: '' },
  });

  const isBusy = redeemMutation.isPending;

  const onSubmit = async (values: BranchEnrollmentFormValues) => {
    if (isBusy || disabled) {
      return;
    }

    setErrorState(null);
    try {
      const result = await redeemMutation.mutateAsync({
        payload: toRedeemBranchEnrollmentPayload(values),
      });
      toast.success('Branch Terminal activated successfully');
      onEnrolled(result);
    } catch (error: unknown) {
      setErrorState(applyBranchEnrollmentApiError(error, setError));
    }
  };

  return (
    <form
      onSubmit={handleSubmit(onSubmit)}
      className="flex flex-col gap-4"
      noValidate
    >
      {errorState ? (
        <Alert
          variant="danger"
          title={errorState.title}
          supportRef={errorState.supportRef}
        >
          {errorState.message}
        </Alert>
      ) : null}

      {isBusy ? (
        <Alert variant="info" title="Activating Branch Terminal">
          Validating your activation code and preparing this device...
        </Alert>
      ) : null}

      <Input
        label="Device activation code"
        placeholder="Paste one-time device activation code"
        required
        leadingIcon={<KeyRound className="h-4 w-4" aria-hidden="true" />}
        disabled={disabled || isBusy}
        error={errors.token?.message}
        {...register('token')}
      />

      <Button
        type="submit"
        variant="primary"
        fullWidth
        disabled={disabled || isBusy}
        isLoading={isBusy}
      >
        {isBusy ? 'Activating Branch Terminal...' : 'Activate Branch Terminal'}
      </Button>
    </form>
  );
}

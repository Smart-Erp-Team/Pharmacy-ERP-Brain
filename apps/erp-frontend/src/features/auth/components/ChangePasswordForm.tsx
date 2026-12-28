import {
  type ErrorFeedback,
  errorFeedback,
  getApiErrorTitle,
} from '../../../lib/api/errorFormatting';
import { zodResolver } from '@hookform/resolvers/zod';
import { KeyRound, Lock } from 'lucide-react';
import { useRef, useState, type FormEvent } from 'react';
import { useForm } from 'react-hook-form';
import { Alert } from '../../../components/ui/Alert';
import { Button } from '../../../components/ui/Button';
import { Input } from '../../../components/ui/Input';
import { useChangePassword } from '../hooks/useChangePassword';
import {
  applyChangePasswordServerErrors,
  changePasswordSchema,
  toChangePasswordPayload,
  type ChangePasswordFormValues,
} from '../schemas/changePasswordSchema';

export interface ChangePasswordFormProps {
  onSuccess: () => void;
}

export function ChangePasswordForm({ onSuccess }: ChangePasswordFormProps) {
  const changePasswordMutation = useChangePassword();
  const submittingRef = useRef(false);
  const [formError, setFormError] = useState<ErrorFeedback | null>(null);

  const {
    register,
    handleSubmit,
    setError,
    formState: { errors, isSubmitting },
  } = useForm<ChangePasswordFormValues>({
    resolver: zodResolver(changePasswordSchema),
    mode: 'onTouched',
    defaultValues: {
      current_password: '',
      new_password: '',
      confirm_password: '',
    },
  });

  const isBusy = isSubmitting || changePasswordMutation.isPending;

  const onSubmit = async (values: ChangePasswordFormValues) => {
    if (submittingRef.current || changePasswordMutation.isPending) {
      return;
    }

    submittingRef.current = true;
    setFormError(null);

    try {
      await changePasswordMutation.mutateAsync({
        payload: toChangePasswordPayload(values),
      });
      onSuccess();
    } catch (error: unknown) {
      submittingRef.current = false;
      const message = applyChangePasswordServerErrors(error, setError);
      const feedback = errorFeedback(error, message);
      setFormError(
        feedback
          ? {
              ...feedback,
              title: getApiErrorTitle(error, 'Unable to update password'),
            }
          : null
      );
    }
  };

  const handleFormSubmit = (event: FormEvent<HTMLFormElement>) => {
    if (submittingRef.current || isBusy) {
      event.preventDefault();
      return;
    }
    void handleSubmit(onSubmit)(event);
  };

  return (
    <form
      className="flex flex-col gap-4"
      onSubmit={handleFormSubmit}
      noValidate
    >
      {formError ? (
        <Alert
          supportRef={formError.supportRef}
          variant="danger"
          title={formError.title ?? 'Unable to update password'}
        >
          {formError.message}
        </Alert>
      ) : null}

      <Input
        label="Current password"
        type="password"
        placeholder="Enter your current password"
        autoComplete="current-password"
        disabled={isBusy}
        leadingIcon={<Lock className="h-4 w-4" aria-hidden="true" />}
        error={errors.current_password?.message}
        {...register('current_password')}
      />

      <Input
        label="New password"
        type="password"
        placeholder="At least 12 characters"
        autoComplete="new-password"
        disabled={isBusy}
        hint="Must be at least 12 characters and different from your current password."
        leadingIcon={<KeyRound className="h-4 w-4" aria-hidden="true" />}
        error={errors.new_password?.message}
        {...register('new_password')}
      />

      <Input
        label="Confirm new password"
        type="password"
        placeholder="Re-enter your new password"
        autoComplete="new-password"
        disabled={isBusy}
        leadingIcon={<KeyRound className="h-4 w-4" aria-hidden="true" />}
        error={errors.confirm_password?.message}
        {...register('confirm_password')}
      />

      <div className="flex justify-end pt-1">
        <Button type="submit" isLoading={isBusy} disabled={isBusy}>
          {isBusy ? 'Updating password…' : 'Update password'}
        </Button>
      </div>
    </form>
  );
}

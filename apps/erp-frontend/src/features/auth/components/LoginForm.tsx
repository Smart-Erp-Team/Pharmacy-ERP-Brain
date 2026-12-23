import { Building2, Lock, User } from 'lucide-react';
import { Alert } from '../../../components/ui/Alert';
import { Button } from '../../../components/ui/Button';
import { Input } from '../../../components/ui/Input';
import { useLoginForm } from '../hooks/useLoginForm';

interface LoginFormProps {
  onSuccess: () => void;
  cooldownMs?: number;
}

export function LoginForm({ onSuccess, cooldownMs }: LoginFormProps) {
  const {
    register,
    hasPrefilledOrgCode,
    errors,
    isBusy,
    isSubmitDisabled,
    isSameRejectedCredentials,
    isAccountLocked,
    formattedLockoutCountdown,
    submitLabel,
    handleFormSubmit,
  } = useLoginForm({ onSuccess, cooldownMs });

  return (
    <form
      className="flex flex-col gap-4"
      onSubmit={handleFormSubmit}
      noValidate
    >
      {isAccountLocked ? (
        <Alert variant="warning" role="alert">
          Account temporarily locked after 5 failed attempts. Try again in{' '}
          <span aria-live="off">{formattedLockoutCountdown}</span>.
        </Alert>
      ) : null}
      <Input
        label="Organization code"
        placeholder="Enter organization code"
        autoComplete="organization"
        autoFocus={!hasPrefilledOrgCode}
        disabled={isBusy}
        leadingIcon={<Building2 className="h-4 w-4" aria-hidden="true" />}
        error={errors.organization_code?.message}
        {...register('organization_code')}
      />
      <Input
        label="Username"
        placeholder="Enter username"
        autoComplete="username"
        autoFocus={hasPrefilledOrgCode}
        disabled={isBusy}
        leadingIcon={<User className="h-4 w-4" aria-hidden="true" />}
        error={errors.username?.message}
        {...register('username')}
      />
      <Input
        label="Password"
        type="password"
        placeholder="Enter your password"
        autoComplete="current-password"
        disabled={isBusy}
        leadingIcon={<Lock className="h-4 w-4" aria-hidden="true" />}
        error={errors.password?.message}
        {...register('password')}
      />
      <Button
        type="submit"
        fullWidth
        isLoading={isBusy}
        disabled={isSubmitDisabled}
      >
        {submitLabel}
      </Button>
      {isSameRejectedCredentials ? (
        <p
          role="status"
          className="text-caption text-text-secondary text-center"
        >
          Update your credentials before trying again.
        </p>
      ) : null}
      <p className="text-caption text-text-muted text-center leading-relaxed">
        Forgot your password? Contact your pharmacy administrator to reset your
        account.
      </p>
    </form>
  );
}

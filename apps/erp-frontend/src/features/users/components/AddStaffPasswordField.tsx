import { Eye, EyeOff, KeyRound } from 'lucide-react';
import { useId, useState } from 'react';
import type { UseFormReturn } from 'react-hook-form';
import { useWatch } from 'react-hook-form';
import { Button } from '../../../components/ui/Button';
import { CopyButton } from '../../../components/ui/CopyButton';
import { Input } from '../../../components/ui/Input';
import {
  generateStrongPassword,
  type StaffLoginStepValues,
} from '../schemas/staffWizardSchema';
import { MIN_PASSWORD_LENGTH } from '../schemas/userSchema';

export interface AddStaffPasswordFieldProps {
  readonly form: UseFormReturn<StaffLoginStepValues>;
  readonly disabled: boolean;
}

export function AddStaffPasswordField({
  form,
  disabled,
}: AddStaffPasswordFieldProps) {
  const inputId = useId();
  const errorId = `${inputId}-error`;
  const [showPassword, setShowPassword] = useState(false);
  const password = useWatch({ control: form.control, name: 'password' });
  const passwordError = form.formState.errors.password?.message;
  const toggleLabel = showPassword ? 'Hide password' : 'Show password';

  const handleGenerate = () => {
    const generated = generateStrongPassword(16);
    form.setValue('password', generated, {
      shouldDirty: true,
      shouldValidate: true,
    });
    setShowPassword(true);
  };

  return (
    <div className="flex flex-col gap-2">
      <div className="flex flex-col gap-1.5">
        <div className="flex items-center gap-0.5">
          <label
            htmlFor={inputId}
            className="text-body-sm text-text font-medium"
          >
            Password
          </label>
          <span
            aria-hidden="true"
            className="text-body-sm text-danger font-semibold"
          >
            *
          </span>
        </div>
        <div className="flex flex-wrap items-center gap-2">
          <div className="min-w-[220px] flex-1">
            <Input
              id={inputId}
              type={showPassword ? 'text' : 'password'}
              showPasswordToggle={false}
              required
              placeholder={`Minimum ${MIN_PASSWORD_LENGTH} characters`}
              autoComplete="new-password"
              disabled={disabled}
              aria-invalid={passwordError ? true : undefined}
              aria-describedby={passwordError ? errorId : undefined}
              className={passwordError ? 'border-danger' : ''}
              {...form.register('password')}
            />
          </div>
          <Button
            type="button"
            variant="secondary"
            size="icon-md"
            disabled={disabled}
            aria-label={toggleLabel}
            title={toggleLabel}
            aria-pressed={showPassword}
            onClick={() => setShowPassword((prev) => !prev)}
            leadingIcon={
              showPassword ? (
                <EyeOff className="h-4 w-4" aria-hidden="true" />
              ) : (
                <Eye className="h-4 w-4" aria-hidden="true" />
              )
            }
          />
          <CopyButton
            value={password}
            label="Generated password"
            disabled={!password}
          />
        </div>
        {passwordError ? (
          <p
            id={errorId}
            role="alert"
            className="text-body-sm text-danger font-medium"
          >
            {passwordError}
          </p>
        ) : null}
      </div>
      <div>
        <Button
          type="button"
          variant="secondary"
          size="sm"
          disabled={disabled}
          leadingIcon={<KeyRound className="h-3.5 w-3.5" aria-hidden="true" />}
          onClick={handleGenerate}
        >
          Generate strong password
        </Button>
      </div>
    </div>
  );
}
